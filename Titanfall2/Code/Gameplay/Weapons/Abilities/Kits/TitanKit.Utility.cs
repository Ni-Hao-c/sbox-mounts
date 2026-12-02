/// <summary>Deterministic primary-weapon ADS zoom, FOV, and movement-scale rules for piloted Titans.</summary>
internal static class Titanfall2TitanAdsRules
{
	internal const float DefaultZoomSeconds = 0.2f;
	internal const float MinCockpitAdsFov = 42f;
	internal const float MaxCockpitAdsFov = 78f;

	internal static float StepZoom( float current, bool aiming, in Titanfall2SpreadProfile spread, float deltaTime )
	{
		if ( !float.IsFinite( current ) ) current = 0f;
		if ( !float.IsFinite( deltaTime ) || deltaTime <= 0f ) return Math.Clamp( current, 0f, 1f );
		if ( spread.Enabled ) return spread.AdvanceZoom( Math.Clamp( current, 0f, 1f ), aiming, deltaTime );
		var step = deltaTime / DefaultZoomSeconds;
		return aiming ? MathF.Min( 1f, current + step ) : MathF.Max( 0f, current - step );
	}

	internal static float ResolveCockpitAdsFov( float weaponAdsFov, Titanfall2TitanKit.Chassis kit, bool legionLongRange )
	{
		if ( kit == Titanfall2TitanKit.Chassis.Legion )
			return legionLongRange ? 46f : 72f;
		var raw = float.IsFinite( weaponAdsFov ) && weaponAdsFov > 0f ? weaponAdsFov : 55f;
		return Math.Clamp( raw, MinCockpitAdsFov, MaxCockpitAdsFov );
	}

	internal static float ComputeMoveSpeedScale( float weaponAdsMoveScale, float zoomFraction )
	{
		var clampedZoom = float.IsFinite( zoomFraction ) ? Math.Clamp( zoomFraction, 0f, 1f ) : 0f;
		if ( clampedZoom <= 0f ) return 1f;
		var clampedScale = float.IsFinite( weaponAdsMoveScale ) ? Math.Clamp( weaponAdsMoveScale, 0.2f, 1f ) : 1f;
		return float.Lerp( 1f, clampedScale, clampedZoom );
	}
}

/// <summary>
/// Slot 3 chassis-specific Utility/Tactical abilities for all 7 retail Titans:
/// Monarch Rearm, Ion Laser Tripwire, Legion Mode Switch, Tone Sonar Lock,
/// Scorch Incendiary Trap, Northstar VTOL Hover, and Ronin Phase Dash.
/// </summary>
public sealed partial class Titanfall2TitanKit
{
	float _legionSwapRemaining;
	internal bool IsLegionAmmoSwapping => Kit == Chassis.Legion && _legionSwapRemaining > 0f;
	const int IonTripwireEnergyCost = 350;
	const float SonarRadius = 1250f;
	const float NorthstarHoverDuration = 3.0f;
	const float RoninPhaseDuration = 1.0f;
	const float ThermalDrainPerSecond = 0.25f;
	const float ThermalRechargePerSecond = 0.125f;
	const float ThermalRechargeDelay = 1.0f;
	const float ThermalActivationCost = 0.05f;
	const float ThermalMinRaiseMeter = 0.20f;
	public const int MaxScorchCanisterCharges = 2;

	[Sync( SyncFlags.FromHost )] public float UtilityRemaining { get; private set; }
	[Sync( SyncFlags.FromHost )] public int CanisterCharges { get; private set; } = MaxScorchCanisterCharges;
	[Sync( SyncFlags.FromHost )] public float HoverRemaining { get; private set; }
	[Sync( SyncFlags.FromHost )] public float PhaseRemaining { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool LegionLongRangeMode { get; private set; }
	[Sync( SyncFlags.FromHost )] public float ThermalShieldMeter { get; private set; } = 1f;
	[Sync( SyncFlags.FromHost )] public bool RoninBlocking { get; private set; }
	[Sync( SyncFlags.FromHost )] public float SiphonSlowRemaining { get; private set; }
	[Sync( SyncFlags.FromHost )] public float ArcSlowRemaining { get; private set; }
	[Sync( SyncFlags.FromHost )] public float PrimaryAdsFraction { get; private set; }
	public float PrimaryZoomFraction => Kit == Chassis.Ion ? IonZoomFraction : PrimaryAdsFraction;
	public string LastUtilityFailure { get; private set; }

	bool _holdDefenseHeld;
	GameObject _holdDefensePilot;
	bool _primaryAdsHeld;
	GameObject _primaryAdsPilot;
	float _thermalRechargeDelay;
	float _canisterRechargeTimer;
	bool _wasPhasingHost;
	bool _wasPhasingVisual;
	CameraComponent _roninPhaseCamera;

	public string UtilityName => Kit == Chassis.Legion
		? (LegionLongRangeMode ? "Long-Range" : "Close-Range")
		: Titanfall2TitanChassisCatalog.Get( Kit ).UtilityName;

	public float UtilityCooldownSeconds => Titanfall2TitanChassisCatalog.Get( Kit ).UtilityCooldownSeconds;

	public bool CanUseUtility => Ready
		&& (Kit == Chassis.Scorch ? CanisterCharges > 0 && UtilityRemaining <= 0 : UtilityRemaining <= 0)
		&& (Kit != Chassis.Ion || SharedEnergy >= IonTripwireEnergyCost)
		&& (Kit != Chassis.Monarch || !RearmCharging && CanRefreshRearmResources);

	public bool IsHovering => HoverRemaining > 0;
	public bool IsPhasing => PhaseRemaining > 0;
	public float CurrentMoveSpeedMultiplier
	{
		get
		{
			var core = Actor.IsValid() ? Actor.GetComponent<Titanfall2TitanCore>() : null;
			var statusScale = 1f;
			if ( SiphonSlowRemaining > 0f ) statusScale *= 0.70f;
			if ( ArcSlowRemaining > 0f ) statusScale *= 0.50f;
			if ( core is { IsActive: true } && Kit == Chassis.Ion ) statusScale *= 0.75f;
			else if ( core is { IsCharging: true } && Kit == Chassis.Ion ) statusScale *= 0.75f;
			else if ( core is { IsCharging: true } && Kit == Chassis.Scorch ) statusScale *= 0.40f;
			else if ( core is { IsCharging: true } && Kit == Chassis.Tone ) statusScale *= 0.30f;
			return statusScale
				* Titanfall2TitanAdsRules.ComputeMoveSpeedScale( Actor.IsValid() ? Actor.AdsMoveSpeedScale : 1f, PrimaryZoomFraction );
		}
	}

	public float CurrentTurnRateMultiplier
	{
		get
		{
			var core = Actor.IsValid() ? Actor.GetComponent<Titanfall2TitanCore>() : null;
			var scale = 1f;
			if ( SiphonSlowRemaining > 0f ) scale *= 0.80f;
			if ( ArcSlowRemaining > 0f ) scale *= 0.60f;
			if ( core is { IsActive: true } && Kit == Chassis.Ion ) scale *= 0.25f;
			return scale;
		}
	}

	bool CanPrimaryAds => Ready && !ActionLocks.BlocksPrimaryAds && !Actor.Reloading;

	/// <summary>Host cockpit primary-weapon ADS input for non-Ion Titans (Ion owns ADS in TitanIon.cs).</summary>
	internal void SetPrimaryAdsInput( PlayerController pilot, bool ads )
	{
		if ( Kit == Chassis.Ion || !Ready || !pilot.IsValid() || pilot.IsProxy || Actor.Seat?.GetOccupant() != pilot ) return;
		if ( _primaryAdsPilot != pilot.GameObject ) ClearPrimaryAdsInput();
		_primaryAdsPilot = pilot.GameObject;
		_primaryAdsHeld = ads;
	}

	internal void ClearPrimaryAdsInput()
	{
		if ( !Networking.IsHost || IsProxy ) return;
		_primaryAdsPilot = null;
		_primaryAdsHeld = false;
		PrimaryAdsFraction = 0f;
		ClearChassisPrimaryAds();
	}

	void TickPrimaryAds()
	{
		if ( Kit == Chassis.Ion )
		{
			PrimaryAdsFraction = 0f;
			ClearChassisPrimaryAds();
			return;
		}
		var pilot = Actor.Seat?.GetOccupant()?.GameObject;
		if ( _primaryAdsPilot is not null && (!_primaryAdsPilot.IsValid() || _primaryAdsPilot != pilot) )
			ClearPrimaryAdsInput();
		// Retail mp_titanability_gun_shield.nut & mp_titanability_power_shot.nut: Gun Shield and Power Shot force ADS spin-up.
		var forcedAds = Kit == Chassis.Legion && (DefenseVolumeActive || IsLegionPowerShotCharging);
		var aiming = (forcedAds || _primaryAdsHeld) && pilot.IsValid() && CanPrimaryAds;
		PrimaryAdsFraction = Titanfall2TitanAdsRules.StepZoom( PrimaryAdsFraction, aiming, Actor.SpreadProfile, Time.Delta );
		TickChassisPrimaryAds();
	}

	internal void ApplySiphonSlow( float durationSeconds )
	{
		if ( !Networking.IsHost || !float.IsFinite( durationSeconds ) || durationSeconds <= 0f ) return;
		SiphonSlowRemaining = MathF.Max( SiphonSlowRemaining, Math.Clamp( durationSeconds, 0.2f, 4f ) );
	}

	internal void ApplyArcSlow( float durationSeconds )
	{
		if ( !Networking.IsHost || !float.IsFinite( durationSeconds ) || durationSeconds <= 0f ) return;
		ArcSlowRemaining = MathF.Max( ArcSlowRemaining, Math.Clamp( durationSeconds, 0.2f, 4f ) );
	}

	/// <summary>Host cockpit hold input for Scorch Thermal Shield and Ronin Sword Block.</summary>
	internal void SetHoldDefenseInput( PlayerController pilot, Ray aim, bool held )
	{
		if ( !Ready || !pilot.IsValid() || pilot.IsProxy || Actor.Seat?.GetOccupant() != pilot ) return;
		if ( Kit is not (Chassis.Scorch or Chassis.Ronin) ) return;
		_holdDefensePilot = pilot.GameObject;
		_holdDefenseHeld = held;

		if ( Kit == Chassis.Ronin )
		{
			// Retail Ronin tech: holding Sword Block during Phase Dash braces against Titan exit-overlap recoil.
			RoninBlocking = held && !ActionLocks.BlocksDefense;
			if ( RoninBlocking ) Actor.CancelTitanReload();
			GuardRemaining = RoninBlocking ? 0.25f : 0f;
			return;
		}

		// Retail mp_titanweapon_heat_shield.nut: requires >= 20% meter to raise, deducts 5% activation cost.
		var canKeep = DefenseVolumeActive ? ThermalShieldMeter > 0f : ThermalShieldMeter >= ThermalMinRaiseMeter;
		if ( held && canKeep && !ActionLocks.BlocksDefense )
		{
			if ( !DefenseVolumeActive )
			{
				ThermalShieldMeter = MathF.Max( 0f, ThermalShieldMeter - ThermalActivationCost );
				_thermalRechargeDelay = ThermalRechargeDelay;
				BeginDefenseVolume();
			}
			GuardRemaining = 0.25f;
		}
		else if ( DefenseVolumeActive )
		{
			ClearDefenseVolume();
			GuardRemaining = 0f;
		}
	}

	internal void ClearHoldDefenseInput()
	{
		if ( !Networking.IsHost || IsProxy ) return;
		_holdDefensePilot = null;
		_holdDefenseHeld = false;
		RoninBlocking = false;
		if ( Kit == Chassis.Scorch && DefenseVolumeActive )
		{
			ClearDefenseVolume();
			GuardRemaining = 0f;
		}
		else if ( Kit == Chassis.Ronin )
		{
			GuardRemaining = 0f;
		}
	}

	void TickUtility()
	{
		var dt = Time.Delta;
		UtilityRemaining = MathF.Max( 0f, UtilityRemaining - dt );
		HoverRemaining = MathF.Max( 0f, HoverRemaining - dt );
		SiphonSlowRemaining = MathF.Max( 0f, SiphonSlowRemaining - dt );
		ArcSlowRemaining = MathF.Max( 0f, ArcSlowRemaining - dt );

		if ( Kit == Chassis.Scorch )
		{
			if ( CanisterCharges < MaxScorchCanisterCharges )
			{
				var recharge = MathF.Max( 1f, UtilityCooldownSeconds );
				if ( _canisterRechargeTimer <= 0f ) _canisterRechargeTimer = recharge;
				_canisterRechargeTimer = MathF.Max( 0f, _canisterRechargeTimer - dt );
				if ( _canisterRechargeTimer <= 0f )
				{
					CanisterCharges = Math.Min( MaxScorchCanisterCharges, CanisterCharges + 1 );
					_canisterRechargeTimer = CanisterCharges < MaxScorchCanisterCharges ? recharge : 0f;
				}
			}
			else _canisterRechargeTimer = 0f;
		}

		if ( PhaseRemaining > 0f )
		{
			_wasPhasingHost = true;
			PhaseRemaining = MathF.Max( 0f, PhaseRemaining - dt );
			if ( PhaseRemaining <= 0f )
			{
				_wasPhasingHost = false;
				ResolveRoninPhaseExitHost();
			}
		}
		else if ( _wasPhasingHost )
		{
			_wasPhasingHost = false;
			ResolveRoninPhaseExitHost();
		}

		if ( _legionSwapRemaining > 0f )
		{
			_legionSwapRemaining = MathF.Max( 0f, _legionSwapRemaining - dt );
			if ( _legionSwapRemaining <= 0f )
				LegionLongRangeMode = !LegionLongRangeMode;
		}
		var pilotObj = Actor.Seat?.GetOccupant()?.GameObject;
		if ( _holdDefensePilot is not null && (!_holdDefensePilot.IsValid() || _holdDefensePilot != pilotObj) )
			ClearHoldDefenseInput();

		if ( Kit == Chassis.Scorch )
		{
			if ( DefenseVolumeActive )
			{
				ThermalShieldMeter = MathF.Max( 0f, ThermalShieldMeter - ThermalDrainPerSecond * dt );
				_thermalRechargeDelay = ThermalRechargeDelay;
				if ( _holdDefenseHeld && _holdDefensePilot.IsValid() ) GuardRemaining = ThermalShieldMeter > 0f ? 0.25f : 0f;
				else if ( ThermalShieldMeter <= 0f ) GuardRemaining = 0f;
				if ( ThermalShieldMeter <= 0f ) ClearDefenseVolume();
			}
			else if ( !DefenseVolumeActive )
			{
				if ( _thermalRechargeDelay > 0f ) _thermalRechargeDelay = MathF.Max( 0f, _thermalRechargeDelay - dt );
				else ThermalShieldMeter = MathF.Min( 1f, ThermalShieldMeter + ThermalRechargePerSecond * dt );
			}
		}
		else if ( Kit == Chassis.Ronin && RoninBlocking )
		{
			if ( Actor.Seat is not { IsOccupied: true } && GuardRemaining > 0f )
			{
				// AI owns a bounded block; it uses the same blocking state as cockpit holds.
			}
			else if ( !_holdDefenseHeld || !_holdDefensePilot.IsValid() )
			{
				RoninBlocking = false;
				GuardRemaining = 0f;
			}
			else
			{
				GuardRemaining = 0.25f;
			}
		}
	}

	void ClearUtilityState()
	{
		ClearRearm();
		CancelCharge();
		_legionSwapRemaining = 0f;
		HoverRemaining = 0f;
		PhaseRemaining = 0f;
		SiphonSlowRemaining = 0f;
		ArcSlowRemaining = 0f;
		RoninBlocking = false;
		_holdDefenseHeld = false;
		_holdDefensePilot = null;
		_wasPhasingHost = false;
	}

	void UpdatePhaseVisual()
	{
		var phasing = IsPhasing;
		var localPiloted = Actor.IsValid() && Actor.Seat?.LocalPilot is not null;
		Titanfall2PhaseDimension.SetCameraPhaseIsolation( Scene, ref _roninPhaseCamera, active: phasing && localPiloted );
		Titanfall2PhaseDimension.UpdateRoninPresentation( Actor, phasing );

		if ( phasing == _wasPhasingVisual ) return;
		_wasPhasingVisual = phasing;
		if ( !Actor.IsValid() ) return;
		Titanfall2PhaseDimension.MarkRealspace( Actor.GameObject, inRealspace: !phasing );
		if ( Actor.Renderer.IsValid() ) Actor.Renderer.RenderOptions.Game = !phasing;
		Actor.ShowCorePrimaryWeapon( !phasing );
	}

	void ReleaseRoninPhaseCamera()
	{
		Titanfall2PhaseDimension.SetCameraPhaseIsolation( Scene, ref _roninPhaseCamera, active: false );
		Titanfall2PhaseDimension.UpdateRoninPresentation( Actor, false );
	}

	void ResolveRoninPhaseExitHost()
	{
		if ( !Networking.IsHost || !Actor.IsValid() || !Scene.IsValid() ) return;
		Titanfall2PhaseDimension.MarkRealspace( Actor.GameObject, inRealspace: true );
		Titanfall2PhaseDimension.ResolveRoninExitHost( Actor, this );
		SpawnRoninPhaseRiftRpc( Actor.WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void SpawnRoninPhaseRiftRpc( Vector3 origin )
	{
		if ( !Actor.IsValid() ) return;
		Titanfall2TitanSkillEffects.At( Scene, Actor.MountIdent, Titanfall2TitanSkillEffects.Phase, origin, Actor.WorldRotation, 2f );
	}

	/// <summary>Activates the chassis-specific Slot 3 Utility/Tactical ability on the host.</summary>
	public bool TryUtility( Ray aim, GameObject attacker )
	{
		LastUtilityFailure = null;
		if ( !Ready || ActionLocks.BlocksUtility || !ValidAim( aim ) || !CanActivateOffhand( Titanfall2TitanAiAction.Utility ) ) { LastUtilityFailure = "机体无法使用辅助技能"; return false; }
		if ( UtilityRemaining > 0 ) { LastUtilityFailure = "辅助技能冷却中"; return false; }
		if ( Kit == Chassis.Northstar && AiAutonomous && !HasAiFlightClearance() )
		{ LastUtilityFailure = "悬浮起落空间不足"; return false; }

		var source = attacker.IsValid() ? attacker : Actor.GameObject;
		switch ( Kit )
		{
			case Chassis.Monarch:
				return TryStartRearm();

			case Chassis.Ion:
				if ( !_ionEnergy.Spend( IonTripwireEnergyCost, AiAutonomous ? AiProfile?.SharedEnergyRegenDelay ?? Titanfall2IonEnergy.RegenDelay : Titanfall2IonEnergy.RegenDelay ) )
				{
					NoteEnergyShortfall( IonTripwireEnergyCost );
					LastUtilityFailure = "共享能量不足";
					return false;
				}
				SharedEnergy = _ionEnergy.Count;
				UtilityRemaining = UtilityCooldownSeconds;
				DeployIonTripwire( aim, source );
				PlayUtilitySoundRpc( "tripwire", Eye );
				return true;

			case Chassis.Legion:
				if ( Actor.Reloading || IsLegionPowerShotCharging || IsLegionAmmoSwapping ) { LastUtilityFailure = "换弹、蓄力或模式切换期间无法切换模式"; return false; }
				// Retail mp_titanability_ammo_swap.nut:133,158-199: 0.70s swap animation locks fire/melee/power-shot until complete.
				_legionSwapRemaining = 0.70f;
				UtilityRemaining = UtilityCooldownSeconds;
				CuePlayerBurstAction( "ai_legion_utility", 0.70f );
				PlayUtilitySoundRpc( !LegionLongRangeMode ? "mode_long" : "mode_short", Eye );
				return true;

			case Chassis.Tone:
				UtilityRemaining = UtilityCooldownSeconds;
				CuePlayerBurstAction( "ai_tone_utility", 0.65f );
				TriggerToneSonarPulse( aim );
				PlayUtilitySoundRpc( "sonar", Eye );
				return true;

			case Chassis.Scorch:
				if ( CanisterCharges <= 0 ) { LastUtilityFailure = "毒气罐充能中"; return false; }
				CanisterCharges = Math.Max( 0, CanisterCharges - 1 );
				UtilityRemaining = 0.25f;
				LaunchScorchCanister( aim, source );
				PlayUtilitySoundRpc( "canister", Eye );
				return true;

			case Chassis.Northstar:
				UtilityRemaining = UtilityCooldownSeconds;
				HoverRemaining = NorthstarHoverDuration;
				PlayUtilitySoundRpc( "hover_start", Eye );
				return true;

			case Chassis.Ronin:
				// Retail offhand_instant: Phase Dash preserves Leadwall reload and cleanses EMP/siphon slows.
				UtilityRemaining = UtilityCooldownSeconds;
				PhaseRemaining = RoninPhaseDuration;
				SiphonSlowRemaining = 0f;
				ArcSlowRemaining = 0f;
				Actor.GetComponent<Titanfall2EmpStatus>()?.CleanseHost();
				Actor.Seat?.GetOccupant()?.GetComponent<Titanfall2EmpStatus>()?.CleanseHost();
				Titanfall2PhaseDimension.EnsurePhysicsRules( Scene );
				Titanfall2PhaseDimension.MarkRealspace( Actor.GameObject, inRealspace: false );
				Titanfall2PhaseDimension.CleanseStuckProjectiles( Scene, Actor.GameObject );
				// Retail Ronin Phase Dash cleanses enemy tether traps and Tone tracker locks.
				foreach ( var trap in Scene.GetAllComponents<Titanfall2TetherTrap>().ToArray() )
					if ( trap.IsValid() && trap.Attached && trap.Target == Actor ) trap.Release();
				foreach ( var enemyKit in Scene.GetAllComponents<Titanfall2TitanKit>() )
					if ( enemyKit.IsValid() && enemyKit != this ) enemyKit.ClearTrackerOnTarget( Actor );
				SpawnRoninPhaseRiftRpc( Actor.WorldPosition );
				return true;

			default:
				return false;
		}
	}

	void DeployIonTripwire( Ray aim, GameObject attacker )
	{
		// Retail mp_titanability_laser_trip.nut: throws 3 destructible pylons (left/center/right, max 9 per Ion)
		// linked by OBB laser tripwires that detonate together (400u flat blast, 200 Pilot / 1500 Titan).
		var existing = Scene.GetAllComponents<Titanfall2IonTripwire>()
			.Where( m => m.IsValid() && m.OwnerTitan == Actor )
			.OrderBy( m => m.CreatedAt )
			.ToList();
		while ( existing.Count > 6 )
		{
			existing[0].GameObject.Destroy();
			existing.RemoveAt( 0 );
		}

		var group = new List<Titanfall2IonTripwire>( 3 );
		var origin = ResolvePilotedUtilityOrigin( aim, new Vector3( 46f, 0f, -14f ) );
		using var scope = Scene.Push();
		for ( var side = -1; side <= 1; side++ )
		{
			var velocity = Titanfall2TripwireRules.LaunchVelocity( aim.Forward.Normal, side );
			var go = new GameObject( false, "TF2 Ion Laser Tripwire" )
			{
				WorldPosition = origin,
				WorldRotation = Rotation.FromYaw( Rotation.LookAt( velocity ).Yaw() )
			};
			go.Flags |= GameObjectFlags.NotSaved;
			var mine = go.AddComponent<Titanfall2IonTripwire>();
			mine.OwnerTitan = Actor;
			mine.Attacker = attacker;
			mine.Weapon = GameObject;
			mine.MountIdent = Actor.MountIdent ?? "titanfall2";
			mine.Velocity = velocity;
			mine.Group = group;
			group.Add( mine );
			if ( Networking.IsActive ) go.NetworkSpawn( true, null );
			else go.Enabled = true;
		}
	}

	void TriggerToneSonarPulse( Ray aim )
	{
		// Retail mp_titanability_sonar_pulse.nut:53-74: physical gravity-arcing sonar projectile capturable/reflectable by Vortex Shield.
		var origin = ResolvePilotedUtilityOrigin( aim, new Vector3( 46f, 18f, -10f ) );
		var dir = aim.Forward.LengthSquared > 0.25f ? aim.Forward.Normal : Actor.WorldRotation.Forward;
		using var scope = Scene.Push();
		var go = new GameObject( false, "TF2 Tone Sonar Projectile" ) { WorldPosition = origin, WorldRotation = Rotation.LookAt( dir ) };
		go.Flags |= GameObjectFlags.NotSaved;
		go.Tags.Add( "projectile" );
		var sonar = go.AddComponent<Titanfall2ToneSonarProjectile>();
		sonar.OwnerKit = this;
		sonar.OwnerTitan = Actor;
		sonar.Velocity = dir * 2200f;
		if ( Networking.IsActive ) go.NetworkSpawn( true, null );
		else go.Enabled = true;
	}

	internal void DetonateToneSonarPulse( Vector3 center )
	{
		if ( !Networking.IsHost || IsProxy || !Scene.IsValid() || !Actor.IsValid() ) return;
		var sonarRegistry = Scene.GetSystem<Titanfall2SonarRegistry>();

		foreach ( var npc in Scene.GetAllComponents<Titanfall2Npc>().ToArray() )
		{
			if ( !npc.IsValid() || npc == Actor || npc.Dead || !Actor.IsHostileToFaction( npc.Faction ) ) continue;
			if ( npc.WorldPosition.Distance( center ) > SonarRadius ) continue;
			sonarRegistry?.Reveal( npc.GameObject, 5.0f );
			if ( !_trackers.ContainsKey( npc ) && _trackers.Count >= 64 ) continue;
			_trackers[npc] = _trackers.GetValueOrDefault( npc ).Add( Time.Now );
			ShowTrackedTarget( npc );
		}
		if ( Actor.AttackPlayers && !Actor.Friendly )
		{
			foreach ( var player in Scene.GetAllComponents<PlayerController>().ToArray() )
			{
				if ( !player.IsValid() || !player.Active || player.WorldPosition.Distance( center ) > SonarRadius ) continue;
				sonarRegistry?.Reveal( player.GameObject, 5.0f );
				RegisterPlayerTrackerMark( player );
			}
		}

		SpawnSonarVisualRpc( center );
	}

	Vector3 ResolvePilotedUtilityOrigin( Ray aim, Vector3 localOffset )
	{
		if ( !Application.IsHeadless && !Application.IsDedicatedServer
			&& Actor.Seat is { IsValid: true, LocalPilot: { ThirdPerson: false } pilot } )
		{
			var eyePose = pilot.EyeTransform;
			var eyePos = aim.Position.IsFinite ? aim.Position : eyePose.Position;
			var candidate = Titanfall2TitanMuzzleRules.ComputeFallbackFirstPersonMuzzle( eyePose, localOffset );
			var clearance = Titanfall2CollisionQueries.Run(
				Scene.Trace.Ray( eyePos, candidate ).Radius( 4f )
					.IgnoreGameObjectHierarchy( Actor.GameObject ).WithoutTags( "trigger", "projectile" ),
				Titanfall2TraceMask.Grenade );
			return Titanfall2TitanMuzzleRules.ResolveClearedMuzzleOrigin(
				eyePos, candidate, Titanfall2TitanMuzzleRules.MaxFirstPersonMuzzleDistance,
				clearance.Hit, clearance.StartedSolid, clearance.EndPosition, clearance.Normal );
		}
		var forward = aim.Forward.LengthSquared > 0.01f ? aim.Forward.Normal : Actor.WorldRotation.Forward;
		return Eye + forward * 32f;
	}

	void LaunchScorchCanister( Ray aim, GameObject attacker )
	{
		Titanfall2GasCanister.Launch( Actor, aim, attacker );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void SpawnSonarVisualRpc( Vector3 center )
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer || !Actor.IsValid() || !Scene.IsValid() ) return;
		PlayUtilityCue( "sonar_hit", center );
		var go = new GameObject( Scene, false, "Tone Sonar Pulse" ) { WorldPosition = center };
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		// Retail sh_sonar.gnut CP1 carries duration and scale, not an endpoint.
		var points = go.AddComponent<Titanfall2ParticleControlPoints>();
		points.SetControlPoint( 1, new Vector3( SonarRadius / 700f, SonarRadius / 192f, 0 ) );
		if ( Sandbox.Mounting.Directory.Get( Actor.MountIdent ?? "titanfall2" ) is not Titanfall2Mount mount
			|| !mount.TryPrepareWeaponParticle( Titanfall2UtilityPresentation.SonarPulse, out var definition )
			|| !Titanfall2ParticleFactory.TryCreate( go, mount, definition, out _, out _ ) )
			Titanfall2CombatEffects.Burst( go, new Color( 1f, 0.55f, 0.18f ), 24, 90, 26, 1.0f );
		var cleanup = go.AddComponent<TemporaryEffect>();
		cleanup.DestroyAfterSeconds = 2.0f;
		cleanup.WaitForChildEffects = false;
		go.Enabled = true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayUtilitySoundRpc( string kind, Vector3 point )
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer || !Actor.IsValid() ) return;
		PlayUtilityCue( kind, point );
		if ( Actor.Seat is { IsValid: true, LocalPilot: { ThirdPerson: false }, CockpitView: { IsValid: true } cockpit } )
		{
			if ( kind == "sonar" ) cockpit.TriggerOffhandBurst( Titanfall2TitanOffhandKind.ToneSonarPulse, 0.75f );
		}
	}

}

/// <summary>Thrown destructible laser pylon deployed in linked 3-pylon groups by Ion's Laser Tripwire.</summary>
[Hide]
public sealed class Titanfall2IonTripwire : Component, Component.IDamageable
{
	const float ArmDelay = 1.0f;
	const float TriggerHalfWidth = 36f;
	const float BlastRadius = 400f;
	const float Lifetime = 12f;
	const float MaxHealth = 300f;
	const float EmitterHeight = 45f;
	const string ClipClosedIdle = "trip_wire_closed_idle";
	const string ClipOpen = "trip_wire_closed_to_open";
	const string ClipOpenIdle = "trip_wire_open_idle";

	[Property] public Titanfall2Npc OwnerTitan { get; set; }
	[Property] public GameObject Attacker { get; set; }
	[Property] public GameObject Weapon { get; set; }
	[Property] public string MountIdent { get; set; } = "titanfall2";

	internal Vector3 Velocity;
	internal List<Titanfall2IonTripwire> Group;
	internal double CreatedAt { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool Planted { get; private set; }

	float _health = MaxHealth;
	TimeUntil _armed;
	TimeUntil _expiry;
	bool _detonated;
	int _bounceCount;
	GameObject _plantSurface;
	Transform _plantSurfaceLocal;
	SkinnedModelRenderer _pylonRenderer;
	bool _pylonIdleStarted;
	bool _pylonOpened;
	bool _pylonOpenIdle;
	TimeUntil _pylonOpenEnds;
	LineRenderer _beamLine;
	GameObject _beamObject;

	protected override void OnStart()
	{
		CreatedAt = Time.NowDouble;
		_armed = ArmDelay;
		_expiry = Lifetime;
		GameObject.Tags.Add( "projectile" );
		var collider = GameObject.AddComponent<SphereCollider>();
		collider.Radius = Titanfall2TripwireRules.ColliderRadius;
		if ( Application.IsHeadless || Application.IsDedicatedServer ) return;
		var visual = new GameObject( GameObject, false, "TF2 Ion Tripwire Pylon" );
		visual.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		visual.LocalTransform = global::Transform.Zero;
		// titan_trip_wire.mdl bindpose is Maya Y-up; its authored sequences (trip_wire_*) rotate
		// ja_c_propGun into Source Z-up and unfold the tripod legs upon planting.
		var model = Titanfall2GameplayVisuals.GetModel( $"mount://{MountIdent}/{Titanfall2UtilityPresentation.TripwireModel}.vmdl" );
		if ( model is not null && !model.IsError )
		{
			_pylonRenderer = visual.AddComponent<SkinnedModelRenderer>();
			_pylonRenderer.Model = model;
			_pylonRenderer.UseAnimGraph = false;
			_pylonRenderer.Sequence.Blending = false;
		}
		var particle = visual.AddComponent<Titanfall2PlasmaFlight>();
		particle.MountIdent = MountIdent;
		particle.EffectName = Titanfall2UtilityPresentation.TripwireBase;
		visual.Enabled = true;
		SyncPylonAnimation();
		var light = GameObject.AddComponent<PointLight>();
		light.LightColor = new Color( 1f, 0.25f, 0.15f ) * 2.5f;
		light.Radius = 120f;
		light.Shadows = false;
	}

	void SyncPylonAnimation()
	{
		if ( !_pylonRenderer.IsValid() || !_pylonRenderer.SceneModel.IsValid() ) return;
		if ( Planted )
		{
			if ( !_pylonOpened )
			{
				_pylonOpened = true;
				_pylonIdleStarted = true;
				_pylonRenderer.Sequence.Name = ClipOpen;
				_pylonRenderer.Sequence.Looping = false;
				_pylonRenderer.Sequence.Time = 0f;
				_pylonRenderer.Sequence.PlaybackRate = 1f;
				_pylonOpenEnds = MathF.Max( 0.25f, _pylonRenderer.Sequence.Duration );
			}
			else if ( !_pylonOpenIdle && _pylonOpenEnds <= 0f )
			{
				_pylonOpenIdle = true;
				_pylonRenderer.Sequence.Name = ClipOpenIdle;
				_pylonRenderer.Sequence.Looping = true;
				_pylonRenderer.Sequence.Time = 0f;
				_pylonRenderer.Sequence.PlaybackRate = 1f;
			}
			return;
		}
		if ( _pylonIdleStarted ) return;
		_pylonIdleStarted = true;
		_pylonRenderer.Sequence.Name = ClipClosedIdle;
		_pylonRenderer.Sequence.Looping = true;
		_pylonRenderer.Sequence.Time = 0f;
		_pylonRenderer.Sequence.PlaybackRate = 1f;
	}

	public void OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || IsProxy || _detonated || damage is null || !float.IsFinite( damage.Damage ) || damage.Damage <= 0f ) return;
		if ( OwnerTitan.IsValid() && damage.Attacker == OwnerTitan.GameObject ) return;
		_health -= damage.Damage;
		if ( _health <= 0f ) DetonateGroup();
	}

	bool HasBeamLineOfSight( Titanfall2IonTripwire neighbor )
	{
		if ( !neighbor.IsValid() || !neighbor.Planted ) return false;
		var a = WorldPosition + WorldRotation.Up * EmitterHeight;
		var b = neighbor.WorldPosition + neighbor.WorldRotation.Up * EmitterHeight;
		var trace = Titanfall2CollisionQueries.Run(
			Scene.Trace.Ray( a, b )
				.IgnoreGameObjectHierarchy( GameObject )
				.IgnoreGameObjectHierarchy( neighbor.GameObject )
				.WithoutTags( "trigger", "projectile", "player", "npc" ),
			Titanfall2TraceMask.Solid );
		return !trace.Hit && !trace.StartedSolid;
	}

	protected override void OnUpdate()
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer ) return;
		SyncPylonAnimation();
		if ( !Planted || Group is null ) return;
		var index = Group.IndexOf( this );
		if ( index < 0 || index + 1 >= Group.Count ) return;
		var neighbor = Group[index + 1];
		if ( !neighbor.IsValid() || !neighbor.Planted ) return;
		if ( !HasBeamLineOfSight( neighbor ) )
		{
			if ( _beamObject.IsValid() ) _beamObject.Enabled = false;
			return;
		}
		if ( !_beamObject.IsValid() )
		{
			_beamObject = new GameObject( GameObject, false, "TF2 Ion Tripwire Beam" );
			_beamObject.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			_beamLine = _beamObject.AddComponent<LineRenderer>();
			_beamLine.UseVectorPoints = true;
			_beamLine.Width = 5f;
			_beamLine.Color = new Color( 1f, 0.22f, 0.12f, 0.95f );
			_beamLine.Additive = true;
			_beamLine.CastShadows = false;
			_beamObject.Enabled = true;
		}
		else if ( !_beamObject.Enabled )
		{
			_beamObject.Enabled = true;
		}
		_beamLine.VectorPoints = [WorldPosition + WorldRotation.Up * EmitterHeight, neighbor.WorldPosition + neighbor.WorldRotation.Up * EmitterHeight];
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || IsProxy || _detonated ) return;
		if ( !Planted )
		{
			StepFlight();
			return;
		}
		if ( _plantSurface.IsValid() ) WorldTransform = _plantSurface.WorldTransform.ToWorld( _plantSurfaceLocal );
		if ( _expiry <= 0 ) { Detonate(); return; }
		if ( _armed > 0 || !OwnerTitan.IsValid() ) return;

		// Check both pylon proximity and linked tripwire laser segment (only when LOS is clear) against hostile NPCs and Players.
		Titanfall2IonTripwire neighbor = null;
		if ( Group is not null )
		{
			var idx = Group.IndexOf( this );
			if ( idx >= 0 && idx + 1 < Group.Count && Group[idx + 1] is { IsValid: true, Planted: true } next && HasBeamLineOfSight( next ) )
				neighbor = next;
		}
		var segA = WorldPosition + WorldRotation.Up * EmitterHeight;
		var segB = neighbor.IsValid() ? neighbor.WorldPosition + neighbor.WorldRotation.Up * EmitterHeight : segA;

		foreach ( var npc in Scene.GetAllComponents<Titanfall2Npc>() )
		{
			if ( !npc.IsValid() || npc == OwnerTitan || npc.Dead || !OwnerTitan.IsHostileToFaction( npc.Faction ) ) continue;
			var center = npc.WorldPosition + Vector3.Up * MathF.Min( npc.BodyHeight * 0.5f, 48f );
			if ( DistanceToSegment( center, segA, segB ) <= TriggerHalfWidth + npc.BodyRadius )
			{
				DetonateGroup();
				return;
			}
		}
		if ( OwnerTitan.AttackPlayers && !OwnerTitan.Friendly )
		{
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			{
				if ( !player.IsValid() || !player.Active ) continue;
				var center = player.WorldPosition + Vector3.Up * 36f;
				if ( DistanceToSegment( center, segA, segB ) <= TriggerHalfWidth + player.BodyRadius )
				{
					DetonateGroup();
					return;
				}
			}
		}
	}

	void StepFlight()
	{
		var dt = Time.Delta;
		var gravity = Vector3.Down * 1600f;
		var start = WorldPosition;
		var end = start + Velocity * dt + gravity * (0.5f * dt * dt);
		var trace = Scene.Trace.Ray( start, end ).Radius( Titanfall2TripwireRules.FlightRadius )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "projectile" );
		if ( OwnerTitan.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( OwnerTitan.GameObject );
		if ( Group is not null )
			foreach ( var sibling in Group )
				if ( sibling.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( sibling.GameObject );
		var hit = Titanfall2CollisionQueries.Run( trace, Titanfall2TraceMask.Grenade );
		if ( !hit.StartedSolid && Titanfall2TitanDefense.TryFind( Scene, start, hit.EndPosition, Titanfall2TripwireRules.FlightRadius, Attacker, out _, out var shieldPoint, out var shieldNormal ) )
		{
			WorldPosition = shieldPoint + shieldNormal * 8f;
			Velocity = -Velocity * 0.25f;
			return;
		}
		Velocity += gravity * dt;
		if ( !hit.Hit && !hit.StartedSolid ) { WorldPosition = end; return; }
		// An embedded projectile has no valid planting contact; never turn it into a stacked mine.
		if ( hit.StartedSolid ) { GameObject.Destroy(); return; }
		WorldPosition = hit.EndPosition + hit.Normal * Titanfall2TripwireRules.FlightRadius;
		var hitActor = hit.GameObject?.GetComponentInParent<Component.IDamageable>() is not null
			|| hit.GameObject?.GetComponentInParent<PlayerController>() is not null;
		var movablePhysics = hit.GameObject?.GetComponentInParent<Rigidbody>() is { MotionEnabled: true };
		if ( !Titanfall2TripwireRules.CanPlant( hit.StartedSolid, hitActor, movablePhysics, hit.Normal.z ) )
		{
			if ( _bounceCount++ >= Titanfall2TripwireRules.MaxBounces ) { GameObject.Destroy(); return; }
			Velocity = Titanfall2Projectile.BounceVelocity( Velocity, hit.Normal );
			return;
		}
		WorldRotation = Titanfall2TetherRules.AlignUpToSurface( hit.Normal, WorldRotation );
		Velocity = Vector3.Zero;
		Planted = true;
		GameObject.Tags.Remove( "projectile" );
		_plantSurface = hit.GameObject;
		if ( _plantSurface.IsValid() ) _plantSurfaceLocal = _plantSurface.WorldTransform.ToLocal( WorldTransform );
		_armed = ArmDelay;
		_expiry = Lifetime;
	}

	static float DistanceToSegment( Vector3 point, Vector3 a, Vector3 b )
	{
		var ab = b - a;
		var lenSq = ab.LengthSquared;
		if ( lenSq <= 0.001f ) return point.Distance( a );
		var t = Math.Clamp( Vector3.Dot( point - a, ab ) / lenSq, 0f, 1f );
		return point.Distance( a + ab * t );
	}

	void DetonateGroup()
	{
		if ( Group is { Count: > 0 } )
		{
			// Retail mp_titanability_laser_trip.nut:123-124,285-307: all 3 pylons share a single damage inflictor
			// so each victim takes at most one 1500/200 blast across the linked detonation.
			var damaged = new HashSet<GameObject>();
			foreach ( var member in Group.ToArray() )
				if ( member.IsValid() ) member.Detonate( damaged );
			return;
		}
		Detonate();
	}

	void Detonate( HashSet<GameObject> damaged = null )
	{
		if ( _detonated ) return;
		_detonated = true;

		var attacker = Attacker.IsValid() ? Attacker : OwnerTitan?.GameObject;
		var weapon = Weapon.IsValid() ? Weapon : GameObject;
		// Retail mp_titanability_laser_trip.nut: flat 400u blast (no falloff), 200 Pilot / 1500 Titan, DF_ELECTRICAL.
		foreach ( var npc in Scene.GetAllComponents<Titanfall2Npc>().ToArray() )
		{
			if ( !npc.IsValid() || npc == OwnerTitan || npc.Dead ) continue;
			if ( OwnerTitan.IsValid() && !OwnerTitan.IsHostileToFaction( npc.Faction ) ) continue;
			if ( npc.WorldPosition.Distance( WorldPosition ) > BlastRadius ) continue;
			if ( damaged is not null && !damaged.Add( npc.GameObject ) ) continue;
			var dmg = npc.IsTitan ? 1500f : 200f;
			var info = new DamageInfo( dmg, attacker, weapon ) { Origin = WorldPosition, Position = npc.WorldPosition + Vector3.Up * 36f };
			info.Tags.Add( "explosion" ); info.Tags.Add( "shock" );
			Titanfall2HostDamage.Deal( (Component.IDamageable)npc, info );
		}
		if ( OwnerTitan.IsValid() && OwnerTitan.AttackPlayers && !OwnerTitan.Friendly )
		{
			foreach ( var player in Scene.GetAllComponents<PlayerController>().ToArray() )
			{
				if ( !player.IsValid() || !player.Active || player.WorldPosition.Distance( WorldPosition ) > BlastRadius ) continue;
				if ( damaged is not null && !damaged.Add( player.GameObject ) ) continue;
				if ( player.GameObject.GetComponentInParent<Component.IDamageable>() is not { } damageable ) continue;
				var info = new DamageInfo( 200f, attacker, weapon ) { Origin = WorldPosition, Position = player.WorldPosition + Vector3.Up * 36f };
				info.Tags.Add( "explosion" ); info.Tags.Add( "shock" );
				Titanfall2HostDamage.Deal( damageable, info );
			}
		}

		PlayBlastRpc();
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayBlastRpc()
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer || !Scene.IsValid() ) return;
		var go = new GameObject( Scene, false, "Ion Tripwire Blast" ) { WorldPosition = WorldPosition };
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.WorldRotation = Rotation.LookAt( Vector3.Up );
		if ( !Titanfall2RetailWeaponEffects.Spawn( go, MountIdent, Titanfall2UtilityPresentation.TripwireBlast, firstPerson: false, lifetime: 2 ) )
			Titanfall2CombatEffects.Burst( go, new Color( 1f, 0.3f, 0.15f ), 36, 180, 28, 0.9f, smoke: true );
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 2.1f;
		go.Enabled = true;
		Titanfall2GameplayVisuals.PlayFireSound( Scene, MountIdent, Titanfall2UtilityPresentation.TripwireDestroyed, WorldPosition );
	}
}

/// <summary>
/// Physical gravity-arcing Tone Sonar Lock projectile (retail mp_titanability_sonar_pulse.nut:53-74),
/// capturable and reflectable by Ion Vortex Shield before triggering its sonar reveal pulse on impact.
/// </summary>
[Hide]
public sealed class Titanfall2ToneSonarProjectile : Component
{
	internal Titanfall2TitanKit OwnerKit;
	internal Titanfall2Npc OwnerTitan;
	internal Vector3 Velocity;
	float _lifetime = 5f;
	bool _done;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || IsProxy || _done ) return;
		var dt = Time.Delta;
		_lifetime -= dt;
		if ( _lifetime <= 0f || !OwnerKit.IsValid() || !OwnerTitan.IsValid() )
		{
			_done = true;
			GameObject.Destroy();
			return;
		}
		var gravity = Vector3.Down * 600f;
		var start = WorldPosition;
		var end = start + Velocity * dt + gravity * (0.5f * dt * dt);
		var trace = Scene.Trace.Ray( start, end ).Radius( 4f )
			.IgnoreGameObjectHierarchy( OwnerTitan.GameObject )
			.WithoutTags( "trigger", "projectile" );
		var hit = Titanfall2CollisionQueries.Run( trace, Titanfall2TraceMask.Grenade );
		var payload = new Titanfall2CapturedProjectile(
			new Titanfall2ProjectileSettings { Speed = 2200f, GravityScale = 0.75f, Radius = 4f, Lifetime = 4f, Tint = new Color( 1f, 0.45f, 0.1f ) },
			0f, 0f, default, false, _lifetime );
		if ( !hit.StartedSolid && Titanfall2TitanDefense.TryInterceptProjectile( Scene, start, hit.EndPosition, 4f,
			OwnerTitan.GameObject, OwnerKit.GameObject, payload, start, out _, out _ ) )
		{
			_done = true;
			GameObject.Destroy();
			return;
		}
		if ( hit.Hit || hit.StartedSolid )
		{
			_done = true;
			OwnerKit.DetonateToneSonarPulse( hit.EndPosition );
			GameObject.Destroy();
			return;
		}
		WorldPosition = end;
		Velocity += gravity * dt;
		if ( Velocity.LengthSquared > 1f ) WorldRotation = Rotation.LookAt( Velocity );
	}
}
