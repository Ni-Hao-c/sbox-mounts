public sealed partial class Titanfall2Weapon
{
	[Property] public Titanfall2ReloadProfile ReloadProfile { get; set; }
	[Sync( SyncFlags.FromHost )] int RetailReloadSerial { get; set; }
	[Sync( SyncFlags.FromHost )] bool RetailReloadActive { get; set; }
	[Sync( SyncFlags.FromHost )] bool RetailReloadStartedEmpty { get; set; }
	[Sync( SyncFlags.FromHost )] bool RetailReloadSegmented { get; set; }
	[Sync( SyncFlags.FromHost )] float RetailReloadDuration { get; set; }
	[Sync( SyncFlags.FromHost )] float RetailReloadLoopDuration { get; set; }
	[Sync( SyncFlags.FromHost )] float RetailReloadEndDuration { get; set; }
	[Sync( SyncFlags.FromHost )] double RetailReloadStartedAt { get; set; }
	[Sync( SyncFlags.FromHost )] int RetailReloadMilestone { get; set; }
	Titanfall2ReloadSnapshot RetailReload
	{
		get => new()
		{
			Serial = RetailReloadSerial,
			Active = RetailReloadActive,
			StartedEmpty = RetailReloadStartedEmpty,
			Segmented = RetailReloadSegmented,
			Duration = RetailReloadDuration,
			LoopDuration = RetailReloadLoopDuration,
			EndDuration = RetailReloadEndDuration,
			StartedAt = RetailReloadStartedAt,
			Milestone = RetailReloadMilestone
		};
		set
		{
			RetailReloadSerial = value.Serial;
			RetailReloadActive = value.Active;
			RetailReloadStartedEmpty = value.StartedEmpty;
			RetailReloadSegmented = value.Segmented;
			RetailReloadDuration = value.Duration;
			RetailReloadLoopDuration = value.LoopDuration;
			RetailReloadEndDuration = value.EndDuration;
			RetailReloadStartedAt = value.StartedAt;
			RetailReloadMilestone = value.Milestone;
		}
	}
	int _presentedReloadSerial;
	[Sync( SyncFlags.FromHost )] public int SavedHeatReloadMilestone { get; private set; }
	[Sync( SyncFlags.FromHost )] public int SavedReloadMilestone { get; private set; }
	bool _savedReloadWasEmpty;
	double _fullReloadStartedAt;
	int _reloadFilledSerial;

	/// <summary>Captured before the host starts reloading; magazine replication cannot change the selected animation.</summary>
	public bool ReloadStartedEmpty => RetailReload.StartedEmpty;
	public bool ReloadIsSegmented => RetailReload.Serial != 0 ? RetailReload.Segmented : ReloadProfile.Segmented;
	public float ReloadDuration => RetailReload.Serial != 0 ? RetailReload.Duration : ReloadTime;
	public float ReloadLoopDuration => RetailReload.Serial != 0 && RetailReload.LoopDuration > 0
		? RetailReload.LoopDuration : ReloadProfile.LoopDurationFor( ReloadTime );
	public float ReloadEndDuration => RetailReload.Serial != 0 && RetailReload.EndDuration > 0
		? RetailReload.EndDuration : ReloadProfile.EndDurationFor( ReloadStartedEmpty, 0.55f );
	public float ReloadElapsed => RetailReload.ElapsedAt( Time.NowDouble );
	public int ReloadSerial => RetailReload.Serial;
	public int ReloadMilestone => RetailReload.Milestone;

	public override bool CanReload() => !UsesOrdnance && !UsesRetailCharge && (!HeatProfile.Valid || Clip1 == 0)
		&& Active && IsHeld && IsActive && base.CanReload();

	public override void Reload()
	{
		// Base's OwnerOnly ReloadHost RPC calls this virtual method on the host.
		// Do not select from a client's potentially stale magazine or start a local timer.
		if ( !Networking.IsHost ) { base.Reload(); return; }
		if ( !CanReload() ) return;
		InterruptRechamber();
		ReloadMechanics();
		var startedEmpty = Clip1 <= 0;
		var duration = ReloadProfile.DurationFor( startedEmpty, ReloadTime );
		var segmented = ReloadProfile.Enabled && ReloadProfile.Segmented && !HeatProfile.Valid;
		var loopDuration = segmented ? ReloadProfile.LoopDurationFor( duration ) : 0f;
		var endDuration = segmented ? ReloadProfile.EndDurationFor( startedEmpty, 0.55f ) : 0f;

		var milestone = 0;
		if ( HeatProfile.Valid )
			milestone = SavedHeatReloadMilestone;
		else if ( !segmented && SavedReloadMilestone > 0 && _savedReloadWasEmpty == startedEmpty )
			milestone = SavedReloadMilestone;

		var stage = !segmented ? ReloadStage( startedEmpty, milestone ) : default;
		if ( !HeatProfile.Valid && milestone > 0 && stage.FillCycle <= 0f )
		{
			milestone = 0;
			stage = !segmented ? ReloadStage( startedEmpty, 0 ) : default;
		}

		if ( HeatProfile.Valid && startedEmpty )
		{
			if ( milestone == 0 ) _fullReloadStartedAt = Time.NowDouble;
			var late = LateDurationFor( startedEmpty: true, milestone, duration );
			duration = Titanfall2HeatReloadData.EffectiveDuration( duration, late, _fullReloadStartedAt, Time.NowDouble, milestone );
			if ( duration <= 0 ) return;
			CanCancelReload = false;
		}
		else if ( !segmented && milestone > 0 )
		{
			var late = LateDurationFor( startedEmpty, milestone, duration );
			if ( Titanfall2ReloadProfile.ValidDuration( late ) ) duration = late;
		}

		RetailReload = new()
		{
			Serial = RetailReload.Serial == int.MaxValue ? 1 : RetailReload.Serial + 1,
			Active = true, StartedEmpty = startedEmpty, Segmented = segmented,
			Duration = duration, LoopDuration = loopDuration, EndDuration = endDuration,
			StartedAt = Time.NowDouble, Milestone = milestone
		};
		// The official reload loop reads IncrementalReloading, ReloadStartTime and ReloadTime
		// after IsReloading is set. For segmented weapons (Softball, Mastiff), each iteration
		// loads one round and invokes OnReloadInserted -> OnIncrementalReload.
		IncrementalReloading = segmented;
		if ( segmented )
		{
			var seg = ReloadProfile.SegmentedEvents;
			var enterLoop = duration * (seg.EnterLoopCycle > 0f ? seg.EnterLoopCycle : 1f);
			ReloadStartTime = seg.HasLoopEvents ? enterLoop + loopDuration * seg.AddAmmoCycle : duration;
			ReloadTime = loopDuration;
			CanCancelReload = true;
		}
		else
		{
			ReloadStartTime = 0f;
			// Event-driven reloads grant ammo at AE_WPN_FILLAMMO and become fire-ready at
			// AE_WPN_READYTOFIRE; the viewmodel keeps playing the full authored clip duration.
			ReloadTime = duration * (stage.ReadyCycle > 0 ? stage.ReadyCycle : 1f);
		}
		base.Reload();
		if ( IsReloading )
		{
			if ( HeatProfile.Valid && milestone == 0 ) PlayHeatBurnout();
			TickRetailReload();
		}
	}

	float LateDurationFor( bool startedEmpty, int milestone, float fallback )
	{
		if ( milestone <= 0 ) return fallback;
		var durations = startedEmpty ? ReloadProfile.EmptyLateSeconds : ReloadProfile.NormalLateSeconds;
		return durations is not null && milestone <= durations.Length && Titanfall2ReloadProfile.ValidDuration( durations[milestone - 1] )
			? durations[milestone - 1] : fallback;
	}

	Titanfall2HeatReloadStage ReloadStage( bool startedEmpty, int milestone )
	{
		var stages = startedEmpty ? ReloadProfile.EmptyStages : ReloadProfile.NormalStages;
		return stages?.FirstOrDefault( x => x.Milestone == milestone ) ?? default;
	}

	void TickRetailReload()
	{
		if ( !Networking.IsHost || !IsReloading || !RetailReload.Active ) return;

		if ( RetailReload.Segmented )
		{
			if ( ReloadProfile.SegmentedEvents.HasLoopEvents )
				CanCancelReload = !Titanfall2HeatReloadData.IsSegmentedFireLocked(
					ReloadProfile.SegmentedEvents, ReloadElapsed, RetailReload.Duration, RetailReload.LoopDuration );
			return;
		}

		if ( _reloadFilledSerial == RetailReload.Serial ) return;
		var stage = ReloadStage( RetailReload.StartedEmpty, RetailReload.Milestone );
		if ( stage.FillCycle <= 0f ) return;

		var elapsed = ReloadElapsed;
		foreach ( var item in stage.Events ?? [] )
		{
			if ( elapsed < item.Cycle * RetailReload.Duration ) continue;
			if ( HeatProfile.Valid ) SavedHeatReloadMilestone = item.Milestone;
			else { SavedReloadMilestone = item.Milestone; _savedReloadWasEmpty = RetailReload.StartedEmpty; }
		}

		if ( elapsed < stage.FillCycle * RetailReload.Duration ) return;
		Clip1 = ClipMaxSize;
		SavedHeatReloadMilestone = 0;
		SavedReloadMilestone = 0;
		_reloadFilledSerial = RetailReload.Serial;
	}

	public override void CancelReload()
	{
		if ( Networking.IsHost ) TickRetailReload();
		// IsReloading=false invokes OnReloadFinished synchronously even on cancel.
		// Revoke completion eligibility before the base changes that property.
		if ( Networking.IsHost && RetailReload.Active ) RetailReload = RetailReload with { Active = false };
		base.CancelReload();
	}

	protected override void OnReloadStarted()
	{
		if ( !ReloadProfile.Enabled ) { base.OnReloadStarted(); return; }
		TryPresentRetailReload();
	}

	void TryPresentRetailReload()
	{
		// IsReloading and this atomic snapshot may arrive in either order. A snapshot
		// becomes inactive at completion, so a new reload cannot replay the previous one.
		if ( !IsReloading || !RetailReload.Active || RetailReload.Serial == 0 || _presentedReloadSerial == RetailReload.Serial ) return;
		if ( !WeaponModel.IsValid() ) return;
		_presentedReloadSerial = RetailReload.Serial;
		base.OnReloadStarted();
	}

	/// <summary>Call after base.OnUpdate: presentation waits for both the host state and the weapon model.</summary>
	internal void TickRetailReloadPresentation()
	{
		TickRetailReload();
		if ( Networking.IsHost && IsReloading && (!IsHeld || !IsActive) ) CancelReload();
		if ( ReloadProfile.Enabled ) TryPresentRetailReload();
	}

	protected override void OnReloadFinished()
	{
		FinishReloadRechamber();
		// A frame may cross both FILL and READY before our model-event tick.
		// Base has already filled the clip in that case; do not retain a stale
		// milestone that would block regeneration or resume the next reload.
		if ( Networking.IsHost && Clip1 >= ClipMaxSize )
		{
			SavedHeatReloadMilestone = 0;
			SavedReloadMilestone = 0;
			_reloadFilledSerial = RetailReload.Serial;
		}
		if ( Networking.IsHost && RetailReload.Active ) RetailReload = RetailReload with { Active = false };
		base.OnReloadFinished();
	}

	protected override void OnDisabled()
	{
		InterruptRechamber();
		DisableMechanics();
		StopChargePresentation();
		StopHeatPresentation();
		// Holstering already calls the engine's CancelReload. Disabling the component
		// must also cancel its pending task so re-enabling cannot complete an old reload.
		CancelReload();
		DestroyWeaponHud();
		base.OnDisabled();
	}
}
