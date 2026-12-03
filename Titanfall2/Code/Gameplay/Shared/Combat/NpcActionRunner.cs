using Titanfall2.Formats;

/// <summary>How an action's host commit timing was resolved against authored MDL53 sequence data.</summary>
internal enum Titanfall2ActionCommitSource
{
	None,
	AnimationEvent,
	ActivityEndFallback,
	TimingFallback
}

/// <summary>Lifecycle phase of a host-authoritative NPC action.</summary>
internal enum Titanfall2ActionPhase
{
	Idle,
	Prepare,
	Active,
	Recover
}

/// <summary>
/// Unified host action runner: resolves MDL53 event timing with explicit fallbacks,
/// guarantees at-most-once commit, and drops pending callbacks cleanly on cancellation.
/// </summary>
internal sealed class Titanfall2NpcActionRunner
{
	internal readonly record struct ResolvedTiming(
		float Prepare,
		float Recover,
		float VisualDelay,
		float VisualDuration,
		Titanfall2ActionCommitSource Source,
		Titanfall2Mdl53Reader.EventInfo Event );

	Func<Titanfall2Mdl53Reader.EventInfo, bool> _onCommit;
	Titanfall2Mdl53Reader.EventInfo _commitEvent;

	internal Titanfall2ActionPhase Phase { get; private set; }
	internal int Serial { get; private set; }
	internal float Elapsed { get; private set; }
	internal float PrepareSeconds { get; private set; }
	internal float RecoverySeconds { get; private set; }
	internal float VisualDelay { get; private set; }
	internal float VisualDuration { get; private set; }
	internal bool Committed { get; private set; }
	internal Titanfall2ActionCommitSource CommitSource { get; private set; }

	internal bool Busy => Phase != Titanfall2ActionPhase.Idle;
	internal bool PendingCommit => Busy && !Committed;
	internal bool RecoveryFinished => Phase == Titanfall2ActionPhase.Recover && Elapsed >= RecoverySeconds;

	internal static ResolvedTiming ResolveTiming(
		float prepareFallback,
		float recoveryFallback,
		Titanfall2Mdl53Reader.EventInfo[] events = null,
		float clipDuration = 0f,
		float prepareClipDuration = 0f,
		float recoverClipDuration = 0f,
		Func<Titanfall2Mdl53Reader.EventInfo, bool> eventFilter = null,
		bool allowActivityEndFallback = false )
	{
		var safePrepare = float.IsFinite( prepareFallback ) ? MathF.Max( 0f, prepareFallback ) : 0f;
		var safeRecovery = float.IsFinite( recoveryFallback ) ? MathF.Max( 0f, recoveryFallback ) : 0f;
		var safePrepareClip = float.IsFinite( prepareClipDuration ) ? MathF.Max( 0f, prepareClipDuration ) : 0f;
		var safeRecoverClip = float.IsFinite( recoverClipDuration ) ? MathF.Max( 0f, recoverClipDuration ) : 0f;
		var validClip = float.IsFinite( clipDuration ) && clipDuration > 0f;

		if ( validClip && events is not null && eventFilter is not null )
		{
			var matched = events.FirstOrDefault( e =>
				eventFilter( e ) && float.IsFinite( e.Cycle ) && e.Cycle is >= 0f and <= 1f );
			if ( matched is not null )
			{
				var contact = clipDuration * matched.Cycle;
				var minPrepare = MathF.Max( safePrepare, safePrepareClip + contact );
				var delay = MathF.Max( 0f, minPrepare - contact );
				var recover = MathF.Max( safeRecovery, clipDuration - contact ) + safeRecoverClip;
				return new( delay + contact, recover, delay, clipDuration, Titanfall2ActionCommitSource.AnimationEvent, matched );
			}
		}

		if ( allowActivityEndFallback && validClip )
		{
			var delay = MathF.Max( 0f, MathF.Max( safePrepare - clipDuration, safePrepareClip ) );
			var recover = MathF.Max( safeRecovery, safeRecoverClip );
			return new( delay + clipDuration, recover, delay, clipDuration, Titanfall2ActionCommitSource.ActivityEndFallback, null );
		}

		return new( safePrepare, safeRecovery, 0f, safePrepare + safeRecovery, Titanfall2ActionCommitSource.TimingFallback, null );
	}

	internal bool Start(
		float prepareFallback,
		float recoveryFallback,
		Titanfall2Mdl53Reader.EventInfo[] events = null,
		float clipDuration = 0f,
		float prepareClipDuration = 0f,
		float recoverClipDuration = 0f,
		Func<Titanfall2Mdl53Reader.EventInfo, bool> eventFilter = null,
		bool allowActivityEndFallback = false,
		Func<Titanfall2Mdl53Reader.EventInfo, bool> onCommit = null )
	{
		if ( Busy || !float.IsFinite( prepareFallback ) || !float.IsFinite( recoveryFallback ) ) return false;

		var timing = ResolveTiming( prepareFallback, recoveryFallback, events, clipDuration,
			prepareClipDuration, recoverClipDuration, eventFilter, allowActivityEndFallback );

		PrepareSeconds = timing.Prepare;
		RecoverySeconds = timing.Recover;
		VisualDelay = timing.VisualDelay;
		VisualDuration = timing.VisualDuration;
		CommitSource = timing.Source;
		_commitEvent = timing.Event;
		_onCommit = onCommit;
		Elapsed = 0f;
		Committed = false;
		Phase = Titanfall2ActionPhase.Prepare;
		Serial++;
		return true;
	}

	/// <summary>
	/// Advances the host clock. Returns true on the single frame the action commits.
	/// When <paramref name="autoRecover"/> is true, transitions to Recover immediately after commit
	/// and returns to Idle once RecoverySeconds elapses.
	/// </summary>
	internal bool Advance( float seconds, bool autoRecover = false )
	{
		if ( !Busy || !float.IsFinite( seconds ) || seconds < 0f ) return false;

		Elapsed += seconds;

		if ( !Committed && Elapsed >= PrepareSeconds )
		{
			var overshoot = Elapsed - PrepareSeconds;
			Committed = true;
			Phase = Titanfall2ActionPhase.Active;
			var callback = _onCommit;
			var evt = _commitEvent;
			_onCommit = null;
			_commitEvent = null;
			callback?.Invoke( evt );

			if ( autoRecover && Phase == Titanfall2ActionPhase.Active )
			{
				if ( RecoverySeconds <= 0f || overshoot >= RecoverySeconds )
					Finish();
				else
				{
					Phase = Titanfall2ActionPhase.Recover;
					Elapsed = overshoot;
				}
			}

			return true;
		}

		if ( autoRecover && Phase == Titanfall2ActionPhase.Recover && Elapsed >= RecoverySeconds )
			Finish();

		return false;
	}

	internal void EnterRecover()
	{
		if ( !Busy ) return;
		Phase = Titanfall2ActionPhase.Recover;
		Elapsed = 0f;
	}

	internal void Cancel()
	{
		Finish();
	}

	void Finish()
	{
		Phase = Titanfall2ActionPhase.Idle;
		Elapsed = 0f;
		Committed = false;
		CommitSource = Titanfall2ActionCommitSource.None;
		_onCommit = null;
		_commitEvent = null;
	}
}
