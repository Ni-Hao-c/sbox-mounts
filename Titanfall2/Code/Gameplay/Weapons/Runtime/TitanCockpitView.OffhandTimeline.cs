public sealed partial class Titanfall2TitanCockpitView
{
	bool _authoritativeOffhandActive;
	int _authoritativeOffhandSerial = -1;
	int _authoritativeShotSerial;
	Titanfall2TitanOffhandPhase _authoritativeOffhandPhase;
	string _authoritativeDrawClip, _authoritativeFireClip, _authoritativeHolsterClip;
	float _authoritativeFireSeconds, _authoritativeHolsterSeconds;

	bool UpdateAuthoritativeOffhand( Titanfall2Npc actor, Titanfall2TitanKit kit )
	{
		var kind = Titanfall2OffhandTimeline.Kind( kit.Kit, kit.OffhandAction, kit.OffhandPhase );
		if ( kind == Titanfall2TitanOffhandKind.None )
		{
			if ( _authoritativeOffhandActive ) ClearOffhandVisual();
			return false;
		}

		var phaseElapsed = (float)Math.Max( 0, Time.NowDouble - kit.OffhandPhaseStartedAt );
		if ( kit.OffhandPhase == Titanfall2TitanOffhandPhase.Recover && phaseElapsed >= kit.OffhandPhaseSeconds )
		{
			if ( _authoritativeOffhandActive ) ClearOffhandVisual();
			return true;
		}
		if ( kind != _offhandKind || !_offhandRig.IsValid )
		{
			if ( !TryCreateOffhandVisual( actor, kind, sustained: false ) ) return true;
		}
		if ( _authoritativeOffhandSerial != kit.OffhandActionSerial )
		{
			_authoritativeOffhandSerial = kit.OffhandActionSerial;
			_authoritativeDrawClip = Titanfall2TitanOffhandCatalog.PickClip( _offhandClips, _offhandProfile.DrawClips );
			_authoritativeFireClip = Titanfall2TitanOffhandCatalog.PickClip( _offhandClips, _offhandProfile.FireClips );
			_authoritativeHolsterClip = Titanfall2TitanOffhandCatalog.PickClip( _offhandClips, _offhandProfile.HolsterClips );
			_authoritativeFireSeconds = OffhandClipDuration( _authoritativeFireClip );
			_authoritativeHolsterSeconds = OffhandClipDuration( _authoritativeHolsterClip );
			ClearOffhandSustainedFx();
		}
		if ( _authoritativeOffhandPhase != kit.OffhandPhase ) ClearOffhandSustainedFx();
		_authoritativeOffhandActive = true;
		_authoritativeOffhandPhase = kit.OffhandPhase;
		_offhandIsSustained = false;
		_offhandSustainedFxBuilt = true;
		if ( _burstKind == kind ) _burstKind = Titanfall2TitanOffhandKind.None;

		var shotElapsed = kit.OffhandLastShotAt < 0 ? -1f : (float)Math.Max( 0, Time.NowDouble - kit.OffhandLastShotAt );
		var sample = Titanfall2OffhandTimeline.Sample( kit.OffhandPhase, phaseElapsed, kit.OffhandPhaseSeconds,
			shotElapsed, _authoritativeFireSeconds, _authoritativeHolsterSeconds, kind == Titanfall2TitanOffhandKind.MonarchRocketSalvo );
		var clip = sample.Phase switch
		{
			Titanfall2OffhandClipPhase.Draw => _authoritativeDrawClip,
			Titanfall2OffhandClipPhase.Fire => _authoritativeFireClip,
			Titanfall2OffhandClipPhase.Holster => _authoritativeHolsterClip,
			_ => null
		};
		if ( clip is null )
		{
			ClearOffhandVisual();
			return true;
		}
		_offhandPhase = kit.OffhandPhase == Titanfall2TitanOffhandPhase.Recover ? OffhandPhase.Holstering
			: kit.OffhandPhase == Titanfall2TitanOffhandPhase.Deploy ? OffhandPhase.Drawing : OffhandPhase.Active;
		_offhandRig.SeekClip( clip, sample.Fraction );
		if ( _authoritativeShotSerial != kit.OffhandShotSerial )
		{
			_authoritativeShotSerial = kit.OffhandShotSerial;
			if ( shotElapsed >= 0 && shotElapsed < _authoritativeFireSeconds )
			{
				_pendingOffhandBurstFx = true;
				_pendingOffhandAlternate = kit.OffhandAlternateMuzzle;
				_pendingOffhandCustomFx = null;
			}
		}
		return true;
	}

	float OffhandClipDuration( string clip )
	{
		if ( clip is null ) return 0;
		_offhandRig.Renderer.Sequence.Name = clip;
		return _offhandRig.Renderer.Sequence.Duration;
	}

	void ResetAuthoritativeOffhand()
	{
		_authoritativeOffhandActive = false;
		_authoritativeOffhandSerial = -1;
		_authoritativeOffhandPhase = Titanfall2TitanOffhandPhase.Idle;
	}
}
