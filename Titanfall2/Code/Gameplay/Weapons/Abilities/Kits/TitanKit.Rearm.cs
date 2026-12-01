public sealed partial class Titanfall2TitanKit
{
	// The manual gameplay and presentation timelines share a host timestamp, not an animation callback.
	[Sync( SyncFlags.FromHost )] double RearmPresentedAt { get; set; } = -1;
	bool _rearmCommitPending;
	PlayerController _rearmPilot;
	int? _rearmSeatSerial;

	internal bool RearmCharging => Networking.IsHost && !IsProxy
		? _rearmCommitPending
		: RearmPresentedAt >= 0 && RearmVisualElapsed < Titanfall2RearmPresentation.RetractAt;
	internal bool IsRearmActive => RearmCharging
		|| (RearmPresentedAt >= 0 && RearmVisualElapsed < Titanfall2RearmPresentation.PovEnd);
	bool CanRefreshRearmResources => OffenseRemaining > 0f || DefenseRemaining > 0f || DashCharges < MaxDashCharges;

	bool IsRearmActorAvailable() => Kit == Chassis.Monarch
		&& Actor is { IsValid: true, Active: true, TitanCanAct: true, IsInTermination: false, IsTraversing: false }
		&& Actor.Seat is not { IsTransitioning: true };

	bool TryStartRearm()
	{
		if ( !IsRearmActorAvailable() ) { LastUtilityFailure = "机体无法重整"; return false; }
		if ( _rearmCommitPending ) { LastUtilityFailure = "重整蓄力中"; return false; }
		// Retail mp_titanability_rearm.nut:55-56: forbid Rearm while rocket salvo burst is still firing.
		if ( _rockets > 0 ) { LastUtilityFailure = "导弹齐射进行中"; return false; }
		if ( !CanRefreshRearmResources ) { LastUtilityFailure = "副手和推进资源均已就绪"; return false; }

		// The autonomous action director has already completed its own prepare phase.
		if ( _aiCommitting ) { CommitRearm(); return true; }

		var seat = Actor.Seat;
		CancelCharge();
		_rearmPilot = seat?.GetOccupant();
		_rearmSeatSerial = seat?.SeatSerial;
		_rearmCommitPending = true;
		RearmPresentedAt = Time.NowDouble;
		return true;
	}

	void TickRearm()
	{
		if ( RearmPresentedAt < 0 ) return;
		if ( !Ready || !IsRearmActorAvailable()
			|| _rearmSeatSerial != Actor.Seat?.SeatSerial || _rearmPilot != Actor.Seat?.GetOccupant()
			|| (_rearmPilot is not null && (!Titanfall2PilotBattery.IsPilotAlive( _rearmPilot )
				|| !Titanfall2TitanSeat.HasPilotCombatState( _rearmPilot ))) )
		{
			ClearRearm();
			return;
		}

		var elapsed = RearmVisualElapsed;
		var rapid = Actor.GetComponent<Titanfall2TitanCore>() is { UpgradeLevel: >= 2 };
		var retractAt = rapid ? Titanfall2RearmPresentation.RetractAt * 0.70f : Titanfall2RearmPresentation.RetractAt;
		if ( _rearmCommitPending && elapsed >= retractAt ) CommitRearm();
		if ( elapsed >= Titanfall2RearmPresentation.WorldEnd ) ClearRearm();
	}

	void CommitRearm()
	{
		_rearmCommitPending = false;
		// Rearm refills the two offhands and dash resource, never XO-16 ammo, reload, or fire cadence.
		OffenseRemaining = 0f;
		DefenseRemaining = 0f;
		RefreshAllDashes();
		var rapid = Actor.GetComponent<Titanfall2TitanCore>() is { UpgradeLevel: >= 2 };
		UtilityRemaining = rapid ? UtilityCooldownSeconds * 0.70f : UtilityCooldownSeconds;
	}

	void ClearRearm()
	{
		_rearmCommitPending = false;
		_rearmPilot = null;
		_rearmSeatSerial = null;
		RearmPresentedAt = -1;
	}
}
