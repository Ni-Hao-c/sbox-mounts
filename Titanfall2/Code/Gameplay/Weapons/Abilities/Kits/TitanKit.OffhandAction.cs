public enum Titanfall2TitanOffhandPhase { Idle, Deploy, Fire, Recover }

internal readonly record struct Titanfall2TitanOffhandState(
	Titanfall2TitanOffhandPhase Phase, double PhaseStartedAt, float PhaseSeconds )
{
	internal bool Active => Phase != Titanfall2TitanOffhandPhase.Idle;

	internal Titanfall2TitanOffhandState Advance( double now, bool volleyPending, float holsterSeconds )
	{
		if ( Phase == Titanfall2TitanOffhandPhase.Deploy )
			return now - PhaseStartedAt < PhaseSeconds ? this : new( Titanfall2TitanOffhandPhase.Fire, now, 0 );
		if ( Phase == Titanfall2TitanOffhandPhase.Fire )
			return volleyPending ? this : new( Titanfall2TitanOffhandPhase.Recover, now, holsterSeconds );
		if ( Phase == Titanfall2TitanOffhandPhase.Recover && now - PhaseStartedAt >= PhaseSeconds ) return default;
		return this;
	}
}

public sealed partial class Titanfall2TitanKit
{
	[Sync( SyncFlags.FromHost )] public Titanfall2TitanOffhandPhase OffhandPhase { get; private set; }
	[Sync( SyncFlags.FromHost )] public Titanfall2TitanAiAction OffhandAction { get; private set; }
	[Sync( SyncFlags.FromHost )] public int OffhandActionSerial { get; private set; }
	[Sync( SyncFlags.FromHost )] public double OffhandPhaseStartedAt { get; private set; }
	[Sync( SyncFlags.FromHost )] public float OffhandPhaseSeconds { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool OffhandKeepsPrimaryInHand { get; private set; }
	[Sync( SyncFlags.FromHost )] public int OffhandShotSerial { get; private set; }
	[Sync( SyncFlags.FromHost )] public double OffhandLastShotAt { get; private set; } = -1;
	[Sync( SyncFlags.FromHost )] public bool OffhandAlternateMuzzle { get; private set; }

	Titanfall2TitanOffhandState _offhandState;
	float _offhandHolsterSeconds;
	GameObject _offhandPilot;
	Chassis _offhandKit;

	void BeginOffhandAction( Titanfall2TitanAiAction action, Titanfall2TitanAbilityData data, bool volley )
	{
		_offhandHolsterSeconds = data.HolsterSeconds;
		_offhandPilot = Actor.Seat?.GetOccupant()?.GameObject;
		_offhandKit = Kit;
		OffhandAction = action;
		OffhandActionSerial++;
		OffhandKeepsPrimaryInHand = data.KeepsPrimaryInHand;
		OffhandLastShotAt = -1;
		// Charge and AI prepare already own deployment. Only an unprepared volley deploys here.
		var deploy = volley && !_aiCommitting ? data.DeploySeconds : 0;
		_offhandState = volley
			? new( deploy > 0 ? Titanfall2TitanOffhandPhase.Deploy : Titanfall2TitanOffhandPhase.Fire, Time.NowDouble, deploy )
			: new( Titanfall2TitanOffhandPhase.Recover, Time.NowDouble, data.HolsterSeconds );
		if ( volley ) _volleyStep = deploy;
		else RecordOffhandShot( alternate: false );
		PublishOffhandAction();
	}

	void RecordOffhandShot( bool alternate )
	{
		OffhandShotSerial++;
		OffhandLastShotAt = Time.NowDouble;
		OffhandAlternateMuzzle = alternate;
	}

	void TickOffhandAction()
	{
		if ( !_offhandState.Active ) return;
		var pilot = Actor.Seat?.GetOccupant()?.GameObject;
		if ( !Ready || Actor.IsTraversing || Actor.IsInTermination || Kit != _offhandKit
			|| pilot != _offhandPilot || (_offhandPilot is not null && !_offhandPilot.IsValid()) )
		{
			CancelOffhandAction();
			return;
		}
		_offhandState = _offhandState.Advance( Time.NowDouble, _rockets > 0, _offhandHolsterSeconds );
		PublishOffhandAction();
	}

	void PublishOffhandAction()
	{
		OffhandPhase = _offhandState.Phase;
		OffhandPhaseStartedAt = _offhandState.PhaseStartedAt;
		OffhandPhaseSeconds = _offhandState.PhaseSeconds;
		if ( !_offhandState.Active ) OffhandAction = Titanfall2TitanAiAction.None;
	}

	void CancelOffhandAction()
	{
		if ( _offhandState.Active && OffhandAction == Titanfall2TitanAiAction.Offense )
		{
			_rockets = 0;
			_volleyTargets.Clear();
			_volleyTarget = null;
		}
		_offhandState = default;
		_offhandPilot = null;
		PublishOffhandAction();
	}
}
