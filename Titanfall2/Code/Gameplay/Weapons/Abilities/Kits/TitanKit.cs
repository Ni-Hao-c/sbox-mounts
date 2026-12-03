/// <summary>Reusable, serialized Titan kit. All activation and damage decisions are host-owned.</summary>
[Title( "Titanfall 2 Titan Kit" ), Group( "Titanfall 2" )]
public sealed partial class Titanfall2TitanKit : Component
{
	public enum Chassis { None, Monarch, Ion, Legion, Tone, Scorch, Northstar, Ronin }
	[Property] public Titanfall2Npc Actor { get; set; }
	[Property] public Chassis Kit { get; set; }
	[Property] public bool UseAi { get; set; } = true;
	[Property] public float OffenseCooldown { get; set; } = 12;
	[Property] public float DefenseCooldown { get; set; } = 16;
	[Property] public float SmokeCooldown { get; set; } = 20;
	[Property] public float TitanMeleeCooldown { get; set; } = 0.8f;
	[Sync( SyncFlags.FromHost )] double OffenseReadyAt { get; set; }
	[Sync( SyncFlags.FromHost )] double DefenseReadyAt { get; set; }
	[Sync( SyncFlags.FromHost )] double SmokeReadyAt { get; set; }
	[Sync( SyncFlags.FromHost )] double MeleeReadyAt { get; set; }
	[Sync( SyncFlags.FromHost )] double MeleeActionReadyAt { get; set; }
	public float OffenseRemaining { get => RemainingFrom( OffenseReadyAt ); private set => OffenseReadyAt = DeadlineFor( value ); }
	public float DefenseRemaining { get => RemainingFrom( DefenseReadyAt ); private set => DefenseReadyAt = DeadlineFor( value ); }
	public float SmokeRemaining { get => RemainingFrom( SmokeReadyAt ); private set => SmokeReadyAt = DeadlineFor( value ); }
	// Retail sv_earn_meter.gnut:463-496: Titans spawn with 0 smoke charges and earn the 1st at 20% core.
	[Sync( SyncFlags.FromHost )] public int SmokeCharges { get; private set; } = 0;
	public const int MaxSmokeCharges = 5;
	public float MeleeRemaining { get => RemainingFrom( MeleeReadyAt ); private set => MeleeReadyAt = DeadlineFor( value ); }
	public float MeleeActionRemaining { get => RemainingFrom( MeleeActionReadyAt ); private set => MeleeActionReadyAt = DeadlineFor( value ); }
	static float RemainingFrom( double readyAt ) => readyAt > 0d ? MathF.Max( 0f, (float)(readyAt - Time.NowDouble) ) : 0f;
	static double DeadlineFor( float seconds ) => float.IsFinite( seconds ) && seconds > 0f ? Time.NowDouble + seconds : 0d;
	public string LastMeleeFailure { get; private set; }
	[Sync( SyncFlags.FromHost )] public float GuardRemaining { get; private set; }
	[Sync( SyncFlags.FromHost )] public float DashRemaining { get; private set; }
	[Sync( SyncFlags.FromHost )] public int DashCharges { get; private set; } = 1;
	[Sync( SyncFlags.FromHost )] public float DashRechargeProgress { get; private set; } = 1f;
	[Sync( SyncFlags.FromHost )] public string PlayerBurstActionRole { get; private set; }
	[Sync( SyncFlags.FromHost )] public double PlayerBurstActionStartedAt { get; private set; }
	[Sync( SyncFlags.FromHost )] public float PlayerBurstActionDuration { get; private set; }
	[Sync( SyncFlags.FromHost )] public int PlayerBurstActionSerial { get; private set; }

	internal void CuePlayerBurstAction( string role, float duration )
	{
		if ( !Networking.IsHost || IsProxy || AiAutonomous || string.IsNullOrEmpty( role ) || duration <= 0.05f ) return;
		PlayerBurstActionRole = role;
		PlayerBurstActionStartedAt = Time.NowDouble;
		PlayerBurstActionDuration = duration;
		PlayerBurstActionSerial = PlayerBurstActionSerial == int.MaxValue ? 1 : PlayerBurstActionSerial + 1;
	}

	internal void ClearPlayerBurstAction()
	{
		if ( !Networking.IsHost || IsProxy ) return;
		PlayerBurstActionRole = null;
		PlayerBurstActionDuration = 0f;
	}

	internal bool TrySamplePlayerBurstAction( double now, out string role, out float cycle, out int serial )
	{
		role = PlayerBurstActionRole;
		serial = PlayerBurstActionSerial;
		cycle = 0f;
		if ( string.IsNullOrEmpty( role ) || PlayerBurstActionDuration <= 0.05f ) return false;
		var elapsed = now - PlayerBurstActionStartedAt;
		if ( elapsed < 0 || elapsed >= PlayerBurstActionDuration ) return false;
		cycle = Math.Clamp( (float)(elapsed / PlayerBurstActionDuration), 0f, 1f );
		return true;
	}
	public int MaxDashCharges => (Actor?.ModelPath?.Contains( "/buddy/", StringComparison.OrdinalIgnoreCase ) == true
		? 2 : MaxDashChargesForChassis( Kit )) + (HasTurboEngine ? 1 : 0);
	internal static int MaxDashChargesForChassis( Chassis kit ) => Titanfall2TitanChassisCatalog.Get( kit ).MaxDashCharges;
	Chassis _initializedDashKit = (Chassis)(-1);
	float _dashChargeTimer;
	float _dashRegenDelay;
	bool _meleeActive;
	float _meleeWindupRemaining;
	float _meleeActiveRemaining;
	Ray _meleeAim;
	GameObject _meleeAttacker;
	HashSet<GameObject> _meleeHitVictims;
	bool _meleeHitAnyTitan;
	bool _meleeLanded;
	bool _meleeKilledAny;
	internal bool IsMeleeAttackActive => _meleeActive;
	float DashRegenDelaySeconds => Kit is Chassis.Scorch or Chassis.Legion ? 0.3f : 0.2f;
	public string OffenseName => Titanfall2TitanChassisCatalog.Get( Kit ).OffenseName;
	public string DefenseName => Titanfall2TitanChassisCatalog.Get( Kit ).DefenseName;
	public string SmokeName => "Electric Smoke";
	public string MeleeName => Titanfall2TitanChassisCatalog.Get( Kit ).MeleeName;
	// Retail melee_titan_punch.txt:42 (0.8s) vs melee_titan_sword.txt:29,37 (1.2s normal, 0.9s Sword Core).
	public float CurrentMeleeCooldown => Kit == Chassis.Ronin
		? (Actor.IsValid() && Actor.GetComponent<Titanfall2TitanCore>() is { SwordCoreActive: true } ? 0.9f : 1.2f)
		: Math.Clamp( TitanMeleeCooldown, 0.4f, 5f );
	float EffectiveOffenseCooldown => MathF.Abs( OffenseCooldown - 12f ) < 0.01f
		? Titanfall2TitanChassisCatalog.Get( Kit ).OffenseCooldownSeconds
		: Math.Clamp( OffenseCooldown, 0.5f, 120f );
	float EffectiveDefenseCooldown => MathF.Abs( DefenseCooldown - 16f ) < 0.01f
		? Titanfall2TitanChassisCatalog.Get( Kit ).DefenseCooldownSeconds
		: Math.Clamp( DefenseCooldown, 1f, 120f );
	int _rockets;
	TimeUntil _volleyStep;
	TimeUntil _aiStep;
	TimeUntil _heatStep;
	Ray _volleyAim;
	GameObject _volleyAttacker;
	bool Ready => Networking.IsHost && !IsProxy && Actor is { IsTitan: true, CanFight: true, TitanCanAct: true }
		&& !Actor.IsInTermination && Actor.Seat is not { IsTransitioning: true } && Kit != Chassis.None;

	internal void GrantSmokeCharge()
	{
		if ( !Networking.IsHost || IsProxy ) return;
		SmokeCharges = Math.Min( MaxSmokeCharges, SmokeCharges + 1 );
	}

	protected override void OnUpdate()
	{
		UpdateDefensePresentation();
		UpdateChargePresentation();
		UpdatePhaseVisual();
		if ( Networking.IsHost && !IsProxy ) TickRearm();
		UpdateRearmPresentation();
		UpdateUtilityPresentation();
		if ( !Networking.IsHost || IsProxy ) return;
		EnsurePassiveKitInitialized();
		EnsureDashInitialized();
		if ( !Ready ) { CancelAiActions( "actor-unavailable" ); CancelTransientActions(); _rockets = 0; GuardRemaining = 0; ClearUtilityState(); ClearDefenseVolume(); ClearTrackers(); return; }
		TickChargeSafety();
		TickOffhandAction();
		TickAiMotion();
		TickAiSession();
		TickTrackers();
		TickTitanMelee();
		TickUtility();
		var heldGuard = (Kit == Chassis.Ion && _ionVortexHeld && _ionPilot.IsValid())
			|| (Kit is Chassis.Scorch or Chassis.Ronin && _holdDefenseHeld && _holdDefensePilot.IsValid());
		if ( !heldGuard ) GuardRemaining = MathF.Max( 0, GuardRemaining - Time.Delta );
		TickIonEnergy();
		TickPrimaryAds();
		TickDefenseVolume();
		TickDashCharges();
		if ( _rockets > 0 && _volleyStep <= 0 )
		{
			_volleyStep = _volleyData?.Interval ?? 0.12f;
			_rockets--;
			LaunchOrdnance( CurrentVolleyAim(), _volleyAttacker );
			if ( _rockets == 0 ) TickOffhandAction();
		}
		if ( GuardRemaining > 0 && Kit == Chassis.Scorch && _heatStep <= 0 )
		{
			// Retail mp_titanweapon_heat_shield.nut:265-294,329-337: 0.1s tick, 175u from front muzzle, 70 deg half-angle (cos 70 = 0.342) around 3D aim, 200 Titan / 25 Pilot (2000 / 250 DPS).
			_heatStep = 0.1f;
			var heatAim = DefenseAim();
			var heatDir = heatAim.Forward.LengthSquared > 0.25f ? heatAim.Forward.Normal : Actor.WorldRotation.Forward;
			var heatOrigin = DefenseTransform.Position;
			Titanfall2GasCanister.IgniteInRadius( Scene, heatOrigin, 220f, Actor.GameObject );
			var burned = new HashSet<Component>();
			var rodeoRider = Actor.GetComponent<Titanfall2TitanRodeo>()?.Rider?.GameObject;
			foreach ( var obj in Scene.FindInPhysics( new Sphere( heatOrigin, 175f ) ) )
			{
				if ( obj.GetComponentInParent<Component.IDamageable>() is not Component receiver || !burned.Add( receiver ) ) continue;
				if ( receiver.GameObject == Actor.GameObject || receiver.GameObject == rodeoRider ) continue;
				var npc = receiver.GameObject.GetComponentInParent<Titanfall2Npc>();
				var player = receiver.GameObject.GetComponentInParent<PlayerController>();
				if ( npc.IsValid() && (npc.Dead || !Actor.IsHostileToFaction( npc.Faction )) ) continue;
				if ( player.IsValid() && (!Actor.AttackPlayers || Actor.Friendly) ) continue;
				if ( !npc.IsValid() && !player.IsValid() ) continue;
				var targetPoint = receiver.GameObject.GetBounds().Center;
				var delta = targetPoint - Eye;
				if ( delta.LengthSquared > 1f && Vector3.Dot( heatDir, delta.Normal ) < 0.342f ) continue;
				if ( !Actor.HasLineOfSight( receiver.GameObject ) ) continue;
				var damage = new DamageInfo( npc is { IsTitan: true } ? 200f : 25f, Actor.GameObject, GameObject ) { Origin = heatOrigin, Position = targetPoint };
				damage.Tags.Add( "burn" );
				Titanfall2HostDamage.Deal( (Component.IDamageable)receiver, damage );
			}
		}
		if ( !UseAi || Actor.Seat is { IsOccupied: true } or { IsEmbarking: true } || _aiStep > 0 ) return;
		_aiStep = 0.35f;
		TickAiAbilities();
	}

	void EnsureDashInitialized()
	{
		if ( _initializedDashKit == Kit ) return;
		_initializedDashKit = Kit;
		DashCharges = MaxDashCharges;
		_dashChargeTimer = 0f;
		DashRemaining = 0f;
		DashRechargeProgress = 1f;
	}

	void TickDashCharges()
	{
		var max = MaxDashCharges;
		if ( DashCharges >= max )
		{
			DashCharges = max;
			_dashChargeTimer = 0f;
			DashRemaining = 0f;
			DashRechargeProgress = 1f;
			return;
		}

		if ( _dashRegenDelay > 0f )
		{
			_dashRegenDelay = MathF.Max( 0f, _dashRegenDelay - Time.Delta );
			DashRemaining = DashCharges > 0 ? 0f : _dashChargeTimer + _dashRegenDelay;
			return;
		}
		var recharge = MathF.Max( 0.5f, DashRechargeSeconds );
		if ( _dashChargeTimer <= 0f ) _dashChargeTimer = recharge;
		_dashChargeTimer = MathF.Max( 0f, _dashChargeTimer - Time.Delta );
		if ( _dashChargeTimer <= 0f )
		{
			DashCharges = Math.Min( max, DashCharges + 1 );
			_dashChargeTimer = DashCharges < max ? recharge : 0f;
		}
		DashRemaining = DashCharges > 0 ? 0f : _dashChargeTimer;
		DashRechargeProgress = DashCharges >= max ? 1f : Math.Clamp( 1f - _dashChargeTimer / recharge, 0f, 1f );
	}

	internal void RefreshAllDashes()
	{
		if ( !Networking.IsHost ) return;
		DashCharges = MaxDashCharges;
		_dashChargeTimer = 0f;
		_dashRegenDelay = 0f;
		DashRemaining = 0f;
		DashRechargeProgress = 1f;
	}


	Vector3 Eye => Actor.WorldPosition + Vector3.Up * (Actor.BodyHeight * 0.79f);
	bool ValidAim( Ray aim ) => aim.Position.IsFinite && aim.Forward.IsFinite && aim.Forward.LengthSquared is > 0.25f and < 4f
		&& aim.Position.Distance( Eye ) < 180;

	/// <summary>Activate ordnance from the cockpit or a host controller; returns false during cooldown.</summary>
	public bool TryOffense( Ray aim, GameObject attacker )
	{
		LastOffenseFailure = null;
		var committingArcWave = _aiCommitting && Kit == Chassis.Ronin && RoninArcWavePresenting;
		var actionLocks = committingArcWave ? EvaluateActionLocks( roninArcWavePresenting: false ) : ActionLocks;
		if ( !Ready || actionLocks.BlocksOffense || !ValidAim( aim ) || !CanActivateOffhand( Titanfall2TitanAiAction.Offense ) ) { LastOffenseFailure = "机体无法使用攻击技能"; return false; }
		if ( OffenseRemaining > 0 || _rockets > 0 ) { LastOffenseFailure = "攻击技能冷却中"; return false; }
		var data = AbilityData();
		if ( data is null && (Titanfall2TitanAbilityData.ScriptFor( Kit ) is not null || Kit is Chassis.Monarch or Chassis.Ion) )
		{
			LastOffenseFailure = "缺少原版技能武器配置";
			return false;
		}
		if ( Kit == Chassis.Ronin && !_aiCommitting ) return RequestRoninOffense( aim, attacker );
		if ( Kit == Chassis.Legion && !Actor.TryConsumeTitanAbilityRounds( 1 ) )
		{ LastOffenseFailure = "主武器换弹或弹药不足"; return false; }
		if ( Kit == Chassis.Tone )
		{
			var locks = FindTrackerLocks( aim );
			if ( locks.Count == 0 ) { LastOffenseFailure = "40mm 命中同一目标三次后锁定"; return false; }
			_volleyTargets.Clear();
			var shotsPerTarget = Math.Clamp( data?.Shots ?? 6, 1, 8 );
			foreach ( var locked in locks )
			{
				for ( var s = 0; s < shotsPerTarget && _volleyTargets.Count < 24; s++ )
					_volleyTargets.Enqueue( locked );
				if ( locked.GetComponent<Titanfall2Npc>() is { } lockedNpc ) _trackers.Remove( lockedNpc );
				if ( locked.GetComponent<PlayerController>() is { } lockedPlayer ) _playerTrackers.Remove( lockedPlayer );
			}
			_volleyTarget = locks[0].GetComponent<Titanfall2Npc>();
			ShowTrackedTarget( _trackers.Keys.FirstOrDefault() );
		}
		if ( Kit == Chassis.Ion )
		{
			if ( DefenseVolumeActive || Actor.GetComponent<Titanfall2TitanCore>() is { BlocksPrimary: true } )
			{ LastOffenseFailure = "涡旋护盾或核心正在使用"; return false; }
			var ion = IonData();
			var npcProfile = AiAutonomous ? AiProfile : null;
			var cost = npcProfile?.Offense is { Available: true } offense
				? (int)offense.Number( "shared_energy_cost", ion?.LaserCost ?? 550 ) : ion?.LaserCost ?? 550;
			if ( ion is null || !_ionEnergy.Spend( cost, npcProfile?.SharedEnergyRegenDelay ?? Titanfall2IonEnergy.RegenDelay ) )
			{
				if ( ion is not null ) NoteEnergyShortfall( cost );
				LastOffenseFailure = "共享能量不足";
				return false;
			}
			SharedEnergy = _ionEnergy.Count;
			OffenseRemaining = ion.LaserRecovery;
		}
		else OffenseRemaining = EffectiveOffenseCooldown;
		if ( Kit != Chassis.Monarch ) PresentAcceptedOffenseFire( attacker );
		if ( Kit == Chassis.Legion ) { CuePlayerBurstAction( "ai_legion_offense", 0.85f ); FireLegionPowerShot( aim, attacker ); }
		else if ( Kit == Chassis.Ion )
		{
			Actor.CancelTitanReload();
			BeginOffhandAction( Titanfall2TitanAiAction.Offense, data, volley: false );
			CuePlayerBurstAction( "ai_ion_offense", 0.55f );
			Beam( aim, attacker, siphon: false, data );
		}
		else if ( Kit == Chassis.Ronin ) Titanfall2GroundWave.Launch( Actor, aim.Forward, attacker, flame: false );
		else
		{
			if ( Kit == Chassis.Scorch ) CuePlayerBurstAction( "ai_scorch_offense", 0.95f );
			_volleyData = data;
			_volleyAim = aim;
			_volleyAttacker = attacker;
			_rockets = Kit == Chassis.Tone ? _volleyTargets.Count : data?.Shots ?? 1;
			_volleyStep = 0;
			if ( Kit == Chassis.Monarch )
			{
				Actor.CancelTitanReload();
				BeginOffhandAction( Titanfall2TitanAiAction.Offense, data, volley: true );
			}
		}
		return true;
	}

	/// <summary>Activate a chassis defense. Siphon restores shield only after hitting a hostile.</summary>
	public bool TryDefense( Ray aim, GameObject attacker )
	{
		if ( !Ready || ActionLocks.BlocksDefense || !ValidAim( aim ) || !CanActivateOffhand( Titanfall2TitanAiAction.Defense ) ) return false;
		// AI uses a bounded tactical hold. The cockpit supplies hold/release separately.
		if ( Kit == Chassis.Ion ) return !DefenseVolumeActive && TryStartIonVortex( aim );
		if ( Kit == Chassis.Scorch )
		{
			if ( DefenseVolumeActive || ThermalShieldMeter < ThermalMinRaiseMeter ) return false;
			ThermalShieldMeter = MathF.Max( 0f, ThermalShieldMeter - ThermalActivationCost );
			_thermalRechargeDelay = ThermalRechargeDelay;
			BeginDefenseVolume();
			return true;
		}
		if ( DefenseRemaining > 0 ) return false;
		if ( Kit == Chassis.Northstar )
		{
			var owner = Actor.Seat?.GetOccupant()?.GameObject ?? Actor.GameObject;
			if ( !Titanfall2TetherTrap.Launch( Actor, aim, owner ).IsValid() ) return false;
			DefenseRemaining = Titanfall2TetherRules.RecoverySeconds;
			return true;
		}
		if ( Kit == Chassis.Tone )
		{
			if ( !Titanfall2ParticleWall.Deploy( Actor, aim ).IsValid() ) return false;
			DefenseRemaining = EffectiveDefenseCooldown;
			return true;
		}
		var defenseData = Kit == Chassis.Monarch ? AbilityData( defense: true ) : null;
		if ( Kit == Chassis.Monarch && defenseData is null ) return false;
		DefenseRemaining = EffectiveDefenseCooldown;
		if ( Kit == Chassis.Monarch )
		{
			Actor.CancelTitanReload();
			BeginOffhandAction( Titanfall2TitanAiAction.Defense, defenseData, volley: false );
			CuePlayerBurstAction( "ai_monarch_defense", defenseData.HolsterSeconds );
			PlayUtilitySoundRpc( "siphon", Eye );
			Beam( aim, attacker, siphon: true, defenseData );
		}
		else if ( Kit is Chassis.Ion or Chassis.Legion ) BeginDefenseVolume();
		else
		{
			GuardRemaining = Kit == Chassis.Ronin ? 3 : 5;
			if ( Kit == Chassis.Ronin ) RoninBlocking = true;
		}
		return true;
	}

	public bool TryDash()
	{
		EnsureDashInitialized();
		if ( !Ready || DashCharges <= 0 || Actor.Seat is not { IsOccupied: true } ) return false;
		// Retail: VTOL Hover, Flight Core, and Laser Core disable Titan dashing.
		var core = Actor.GetComponent<Titanfall2TitanCore>();
		if ( IsHovering || core is { FlightCoreActive: true } || (core is { BlocksPrimary: true } && Kit == Chassis.Ion) )
			return false;
		return ConsumeDashCharge();
	}

	/// <summary>Slot 3 countermeasure: deploys an anti-pilot/area Electric Smoke cloud using core-earned inventory charges (max 5).</summary>
	public bool TryElectricSmoke( GameObject attacker )
	{
		if ( !Ready || IsPhasing || SmokeRemaining > 0 || SmokeCharges <= 0 || !CanActivateOffhand( Titanfall2TitanAiAction.Smoke ) ) return false;
		SmokeCharges = Math.Max( 0, SmokeCharges - 1 );
		// Brief deploy lockout; next charge is earned at 20% core (max 5).
		SmokeRemaining = 1.5f;
		var flatForward = Actor.WorldRotation.Forward.WithZ( 0f );
		flatForward = flatForward.LengthSquared > 0.01f ? flatForward.Normal : Vector3.Forward;
		var baseOrigin = Actor.WorldPosition + Vector3.Up * (Actor.BodyHeight * 0.42f);
		// Retail mp_titanability_smoke.nut:103-120: 240u forward base (falling back to Titan origin if obstructed).
		var probe = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( baseOrigin, baseOrigin + flatForward * 240f )
			.IgnoreGameObjectHierarchy( Actor.GameObject ).WithoutTags( "trigger", "projectile" ), Titanfall2TraceMask.Grenade );
		var origin = probe.Hit || probe.StartedSolid ? baseOrigin : baseOrigin + flatForward * 240f;
		var smokeSettings = new Titanfall2ProjectileSettings
		{
			Speed = 1f,
			SplashRadius = 375f,
			SplashInnerRadius = 320f,
			HazardSeconds = 6.5f,
			HazardEffect = "P_wpn_smk_electric",
			DamageOwner = false,
			MountIdent = Actor.MountIdent ?? "titanfall2",
			Tint = new Color( 0.45f, 0.75f, 1f ),
			Behavior = Titanfall2ProjectileBehavior.ElectricSmoke
		};
		// Retail mp_titanability_smoke.nut:95-96: 45 Pilot DPS (11.25 / 0.25s) and 450 Titan DPS.
		Titanfall2AreaHazard.Spawn( Scene, origin, smokeSettings, 11.25f, 450f,
			attacker.IsValid() ? attacker : Actor.GameObject, GameObject, Actor.GameObject );
		PlayTitanSlotSoundRpc( "smoke", origin );
		return true;
	}

	/// <summary>Slot 4 close-quarters strike: initiates Titan-vs-Titan Termination on a Doomed enemy Titan, else heavy punch/sword cleave.</summary>
	public bool TryTitanMelee( Ray aim, GameObject attacker )
	{
		LastMeleeFailure = null;
		if ( !Ready ) return RejectMelee( Actor is { CanFight: false } ? "机体战斗已禁用" : "机体当前无法近战" );
		if ( !CanActivateOffhand( Titanfall2TitanAiAction.Melee ) ) return RejectMelee( "动作未完成" );
		if ( Actor.IsInTermination ) return RejectMelee( "处决进行中" );
		if ( ActionLocks.BlocksMelee ) return RejectMelee( "当前动作期间无法近战" );
		if ( MeleeRemaining > 0 ) return RejectMelee( $"泰坦近战冷却中 · {MeleeRemaining:0.0}s" );
		if ( !ValidAim( aim ) ) return RejectMelee( "近战瞄准位置异常" );
		var core = Actor.GetComponent<Titanfall2TitanCore>();
		// Retail cancel tech: meleeing while holding Ion Laser Shot or Monarch Energy Siphon cancels the charge cleanly.
		if ( ActiveCharge is Titanfall2TitanChargeKind.IonLaserShot or Titanfall2TitanChargeKind.MonarchEnergySiphon )
			CancelCharge();
		var swordCore = core is { SwordCoreActive: true };
		if ( swordCore )
		{
			// Retail mp_titancore_shift_core.nut:157-164: Sword Core replaces primary & melee with a single shared sword swing.
			if ( !core.TryPrimaryAttack( aim, attacker ) ) return RejectMelee( "剑核心挥砍冷却中" );
			Actor.CancelTitanReload();
			MeleeRemaining = CurrentMeleeCooldown;
			return true;
		}

		// Retail Titanfall 2 rule: meleeing a Doomed enemy Titan within melee reach & vertical tolerance initiates Termination,
		// except during Sword Core (sh_melee.gnut:220-221) or on the same frame the victim became Doomed.
		var doomedTarget = FindDoomedTerminationTarget( aim );
		if ( doomedTarget.IsValid() && Time.NowDouble - doomedTarget.TitanLife.ChangedAt >= 0.05
			&& Titanfall2TitanTermination.TryStart( Actor, doomedTarget, attacker, aim ) )
		{
			Actor.CancelTitanReload();
			MeleeRemaining = CurrentMeleeCooldown;
			return true;
		}

		Actor.CancelTitanReload();
		MeleeRemaining = CurrentMeleeCooldown;
		MeleeActionRemaining = Titanfall2TitanActionRules.MeleeActionDuration( Kit );
		var isRonin = Kit == Chassis.Ronin;

		PlayTitanSlotSoundRpc( isRonin ? "sword_swing" : "punch_swing", Eye );

		// Retail sh_melee_titan.gnut:17-28,79-176,341-344: windup + active sweep window enabling Melee Pinning
		// (faster 0.15s punch pins Ronin's slower 0.25s broadsword before its active frames).
		_meleeActive = true;
		_meleeWindupRemaining = isRonin ? 0.25f : 0.15f;
		_meleeActiveRemaining = isRonin ? 0.20f : 0.15f;
		_meleeAim = aim;
		_meleeAttacker = attacker;
		_meleeHitVictims = new HashSet<GameObject>();
		_meleeHitAnyTitan = false;
		_meleeLanded = false;
		_meleeKilledAny = false;
		return true;
	}

	internal void CancelActiveMelee()
	{
		if ( !Networking.IsHost || IsProxy ) return;
		_meleeActive = false;
		_meleeWindupRemaining = 0f;
		_meleeActiveRemaining = 0f;
		_meleeHitVictims = null;
	}

	void TickTitanMelee()
	{
		if ( !_meleeActive ) return;
		if ( !Ready || Actor.IsInTermination )
		{
			CancelActiveMelee();
			return;
		}
		if ( _meleeWindupRemaining > 0f )
		{
			_meleeWindupRemaining = MathF.Max( 0f, _meleeWindupRemaining - Time.Delta );
			if ( _meleeWindupRemaining > 0f ) return;
		}

		var isRonin = Kit == Chassis.Ronin;
		var reach = isRonin ? 325f : 280f;
		var radius = isRonin ? 56f : 44f;
		var titanDamage = isRonin ? 800f : 500f;
		var pilotDamage = isRonin ? 800f : 500f;
		var knockbackSpeed = isRonin ? 400f : 510f;
		var forward = Actor.Seat?.GetOccupant() is { IsValid: true } pilot
			? pilot.EyeTransform.ForwardRay.Forward.Normal
			: _meleeAim.Forward.LengthSquared > 0.25f ? _meleeAim.Forward.Normal : Actor.WorldRotation.Forward;
		var attacker = _meleeAttacker;
		var hitVictims = _meleeHitVictims ??= new HashSet<GameObject>();

		var hits = Titanfall2CollisionQueries.RunAll( Scene.Trace.Ray( Eye, Eye + forward * reach )
			.Radius( radius )
			.UseHitboxes()
			.UseHitPosition()
			.IgnoreGameObjectHierarchy( Actor.GameObject )
			.WithoutTags( "trigger", "projectile" ), Titanfall2TraceMask.ShotHull );

		var hitTitanThisStep = false;
		var landedThisStep = false;
		var killedThisStep = false;
		var impactPoint = Eye + forward * (reach * 0.7f);
		var impactNormal = -forward;
		GameObject impactTarget = null;

		foreach ( var hit in hits.OrderBy( hit => hit.HitPosition.Distance( Eye ) ) )
		{
			if ( !hit.Hit || hit.StartedSolid || !hit.GameObject.IsValid() ) continue;
			var npc = hit.GameObject.GetComponentInParent<Titanfall2Npc>();
			var player = hit.GameObject.GetComponentInParent<PlayerController>();
			var victimRoot = npc?.GameObject ?? player?.GameObject ?? hit.GameObject;
			if ( victimRoot == Actor.GameObject || victimRoot == attacker || !hitVictims.Add( victimRoot ) ) continue;
			if ( npc.IsValid() && (!Actor.IsHostileToFaction( npc.Faction ) || npc.Dead) ) continue;

			// Termination on contact if the target became/is Doomed and eligible.
			if ( npc is { IsTitan: true, IsDoomed: true, Dead: false }
				&& Time.NowDouble - npc.TitanLife.ChangedAt >= 0.05
				&& Titanfall2TitanTermination.TryStart( Actor, npc, attacker, new Ray( Eye, forward ) ) )
			{
				CancelActiveMelee();
				return;
			}

			var damageable = victimRoot.GetComponentInParent<Component.IDamageable>();
			if ( damageable is null && victimRoot.GetComponentInParent<Rigidbody>() is null )
			{
				if ( !_meleeLanded && !landedThisStep )
				{
					landedThisStep = true;
					impactPoint = hit.HitPosition;
					impactNormal = hit.Normal.LengthSquared > 0.25f ? hit.Normal : -forward;
					impactTarget = victimRoot;
				}
				break;
			}
			if ( damageable is not null )
			{
				var wasDead = npc is { Dead: true };
				var dmg = npc is { IsTitan: true } ? titanDamage : pilotDamage;
				var info = new DamageInfo( dmg, attacker.IsValid() ? attacker : Actor.GameObject, GameObject )
				{
					Origin = Eye,
					Position = hit.HitPosition
				};
				info.Tags.Add( "melee" );
				Titanfall2HostDamage.Deal( damageable, info );
				landedThisStep = true;
				impactPoint = hit.HitPosition;
				impactNormal = hit.Normal.LengthSquared > 0.25f ? hit.Normal : -forward;
				impactTarget = victimRoot;
				if ( !wasDead && npc is { Dead: true } ) killedThisStep = true;
				if ( npc is { IsTitan: true } )
				{
					hitTitanThisStep = true;
					// Retail Melee Pinning (sh_melee_titan.gnut:341-344): cancel victim's active melee swing on contact.
					npc.GetComponent<Titanfall2TitanKit>()?.CancelActiveMelee();
					npc.GetComponent<Titanfall2TitanCore>()?.CancelPendingSwordSwing();
					var pushDir = forward.WithZ( 0f ).LengthSquared > 0.01f ? forward.WithZ( 0f ).Normal : Actor.WorldRotation.Forward.WithZ( 0f ).Normal;
					var minKnockback = MathF.Max( knockbackSpeed * 0.85f, knockbackSpeed );
					npc.ApplyTitanKnockback( pushDir * minKnockback + Vector3.Up * 100f );
				}
			}

			if ( npc is not { IsTitan: true } && victimRoot.GetComponentInParent<Rigidbody>() is { IsValid: true, Enabled: true } body )
			{
				body.Velocity += forward * 560f + Vector3.Up * 180f;
				if ( !_meleeLanded && !landedThisStep )
				{
					landedThisStep = true;
					impactPoint = hit.HitPosition;
					impactNormal = hit.Normal.LengthSquared > 0.25f ? hit.Normal : -forward;
					impactTarget = victimRoot;
				}
			}
		}

		if ( hitTitanThisStep && !_meleeHitAnyTitan )
		{
			_meleeHitAnyTitan = true;
			Actor.ApplyTitanKnockback( -forward.WithZ( 0f ).Normal * (knockbackSpeed * 0.35f) );
		}

		if ( landedThisStep )
		{
			_meleeLanded = true;
			if ( killedThisStep ) _meleeKilledAny = true;
			Actor.NotifyHitMarker( _meleeKilledAny );
			PlayTitanSlotSoundRpc( "melee_hit", impactPoint );
			PlayTitanMeleeImpactRpc( impactPoint, impactNormal, impactTarget, isRonin );
		}

		_meleeActiveRemaining -= Time.Delta;
		if ( _meleeActiveRemaining <= 0f )
			CancelActiveMelee();
	}

	bool RejectMelee( string reason )
	{
		LastMeleeFailure = reason;
		return false;
	}

	Titanfall2Npc FindDoomedTerminationTarget( Ray aim )
	{
		if ( !Scene.IsValid() || !Actor.IsValid() ) return null;
		var fwd = aim.Forward.WithZ( 0 );
		if ( fwd.LengthSquared < 0.01f ) fwd = Actor.WorldRotation.Forward.WithZ( 0 );
		fwd = fwd.Normal;
		var maxRange = Kit == Chassis.Ronin ? 325f : 280f;

		Titanfall2Npc best = null;
		var bestScore = float.NegativeInfinity;
		foreach ( var npc in Scene.GetAllComponents<Titanfall2Npc>() )
		{
			if ( !npc.IsValid() || npc == Actor || !npc.IsTitan || !npc.IsDoomed || npc.Dead || npc.IsInTermination ) continue;
			if ( npc.IsTraversing || npc.GameObject.Tags.Has( Titanfall2PhaseDimension.PhasedTag ) || npc.Seat is { IsTransitioning: true } ) continue;
			if ( !Actor.IsHostileToFaction( npc.Faction ) ) continue;
			if ( MathF.Abs( npc.WorldPosition.z - Actor.WorldPosition.z ) >= Titanfall2TitanTerminationRules.MaxVerticalDelta ) continue;

			var delta = (npc.WorldPosition - Actor.WorldPosition).WithZ( 0 );
			var dist = delta.Length;
			if ( dist > maxRange ) continue;
			var dot = dist > 0.01f ? Vector3.Dot( fwd, delta / dist ) : 1f;
			if ( dot < Titanfall2TitanTerminationRules.MinForwardDot ) continue;
			if ( !Actor.HasLineOfSight( npc.GameObject ) ) continue;

			var score = dot * 2f - dist / maxRange;
			if ( score > bestScore )
			{
				bestScore = score;
				best = npc;
			}
		}
		return best;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayTitanSlotSoundRpc( string kind, Vector3 point )
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer || !Actor.IsValid() ) return;
		var localFirstPerson = Actor.Seat is { IsValid: true, LocalPilot: { ThirdPerson: false }, CockpitView.IsValid: true };
		if ( kind is "sword_swing" or "punch_swing" )
		{
			Actor.CueCoreMelee();
			if ( localFirstPerson && Actor.Seat.CockpitView is { IsValid: true } cockpit
				&& Actor.GetComponent<Titanfall2TitanCore>() is not { SwordCoreActive: true } )
			{
				var meleeKind = Titanfall2TitanOffhandCatalog.MeleeBurstKind( Kit );
				cockpit.TriggerOffhandBurst( meleeKind, Titanfall2TitanActionRules.MeleeActionDuration( Kit ), fireBurstFx: false );
			}
		}
		var sound = kind switch
		{
			"sword_swing" => localFirstPerson ? "ronin_sword_melee_1p" : "ronin_sword_melee_3p",
			"punch_swing" => Titanfall2TitanChassisCatalog.Get( Kit ).MeleeSwingSound,
			"melee_hit" => "titan_melee_hit",
			"smoke" => localFirstPerson ? "titan_offhand_electricsmoke_deploy_1P" : "titan_offhand_electricsmoke_deploy_3P",
			_ => null
		};
		if ( !string.IsNullOrWhiteSpace( sound ) )
		{
			if ( localFirstPerson && kind is "sword_swing" or "punch_swing" or "smoke" )
				Titanfall2GameplayVisuals.PlayViewSound( Scene, Actor.MountIdent, sound, point );
			else
				Titanfall2GameplayVisuals.PlayFireSound( Scene, Actor.MountIdent, sound, point );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayTitanMeleeImpactRpc( Vector3 point, Vector3 normal, GameObject hitObject, bool sword )
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer || !Actor.IsValid() ) return;
		var shot = new BaseCombatWeapon.ShotEffect( point, true, normal, hitObject, null );
		Titanfall2CombatEffects.Impact( Scene, shot, Actor.MountIdent, sword ? "titan_sword" : "melee_titan" );
	}

	public float DashRechargeSeconds => Kit == Chassis.Ronin && Actor.IsValid()
		&& Actor.GetComponent<Titanfall2TitanCore>() is { SwordCoreActive: true } ? (5f / 6.5f)
		: Titanfall2TitanChassisCatalog.Get( Kit ).DashRechargeSeconds;

	internal float GuardDamage( in DamageInfo damage )
	{
		if ( PhaseRemaining > 0 || Actor is { IsInTermination: true } ) return 0f;
		// These shields now intercept at a world-space volume before actor damage.
		// Damage arriving here (blast, melee, side/back hits) is not retroactively blocked.
		if ( Kit is Chassis.Ion or Chassis.Legion ) return damage.Damage;
		if ( GuardRemaining <= 0 || Actor is not { Dead: false } ) return damage.Damage;
		if ( damage.Tags.Has( "melee" ) || damage.Tags.Has( "rodeo-battery-removal" ) ) return damage.Damage;
		var toOrigin = damage.Origin - Eye;
		var forward = toOrigin.LengthSquared > 0.01f ? Vector3.Dot( Actor.WorldRotation.Forward, toOrigin.Normal ) : 1f;
		if ( Kit == Chassis.Ronin )
		{
			// Retail mp_titanability_basic_block.nut:199-214,279-285: blocks ALL non-melee/rodeo damage in 300-deg cone (cos 150 = -0.866).
			if ( forward < -0.866f ) return damage.Damage;
			PresentRoninBlockImpact( damage );
			if ( Actor.GetComponent<Titanfall2TitanCore>() is { SwordCoreActive: true } ) return damage.Damage * 0.15f;
			return damage.Damage * 0.3f;
		}
		if ( !damage.Tags.Has( "bullet" ) && !damage.Tags.Has( "projectile" )
			&& damage.Weapon?.GetComponent<BaseCombatWeapon>() is null ) return damage.Damage;
		return damage.Damage * GuardMultiplier( Kit, forward );
	}

	internal static float GuardMultiplier( Chassis kit, float forwardDot ) => kit == Chassis.Ronin ? 0.3f
		: forwardDot < 0.25f ? 1 : kit == Chassis.Scorch ? 0 : 1;

	void Beam( Ray aim, GameObject attacker, bool siphon, Titanfall2TitanAbilityData data )
	{
		var range = MathF.Max( data?.Range ?? 6000f, 6000f );
		var hit = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( aim.Position, aim.Position + aim.Forward.Normal * range ).UseHitboxes().UseHitPosition()
			.IgnoreGameObjectHierarchy( Actor.GameObject ).WithoutTags( "trigger", "projectile" ), Titanfall2TraceMask.Shot );
		var directPilot = data?.Damage ?? (siphon ? 20f : 300f);
		var directTitan = data?.TitanDamage ?? (siphon ? 100f : 1200f);
		var intercepted = Titanfall2TitanDefense.TryInterceptHitscan( Scene, ref hit, attacker, GameObject,
			new Titanfall2DefenseShot( directPilot, directTitan, siphon ? 0f : 5000f,
				Range: range, Refire: Kit == Chassis.Legion ) );
		var hitReceivers = new HashSet<Component>();
		var siphonGranted = false;
		if ( !intercepted && hit.Hit )
		{
			var enemy = hit.GameObject?.GetComponentInParent<Titanfall2Npc>();
			var player = hit.GameObject?.GetComponentInParent<PlayerController>();
			var hostile = enemy.IsValid() ? Actor.IsHostileToFaction( enemy.Faction )
				: player is not null && Actor.AttackPlayers && !Actor.Friendly;
			if ( hostile )
			{
				var crit = siphon ? 1f : Titanfall2HostDamage.ResolveCritMultiplier( hit, 1.5f );
				var damage = (enemy is { IsTitan: true } ? directTitan : directPilot) * crit;
				var tags = new TagSet(); tags.Add( "bullet" );
				if ( siphon ) tags.Add( "shock" );
				var before = enemy.IsValid() ? enemy.Health + enemy.Shield : 0f;
				Titanfall2HostDamage.ShootBullet( hit, damage, siphon ? 0f : 5000f, attacker, GameObject, tags );
				if ( hit.GameObject?.GetComponentInParent<Component.IDamageable>() is Component receiver )
					hitReceivers.Add( receiver );
				if ( siphon && (!enemy.IsValid() || enemy.Health + enemy.Shield < before) )
				{
					var heavyGrant = enemy is { IsTitan: true } || enemy?.ModelPath?.Contains( "/super_spectre/", StringComparison.OrdinalIgnoreCase ) == true;
					Actor.RestoreTitanShield( heavyGrant ? 750f : 250f );
					siphonGranted = true;
					enemy?.GetComponent<Titanfall2TitanKit>()?.ApplySiphonSlow( 2.5f );
					if ( player.IsValid() ) Titanfall2EmpStatus.ApplyFromHost( player, 0.65f, Actor.MountIdent );
				}
			}

			// Retail terminal splash: Laser Shot 30u (300 Pilot / 1200 Titan), Energy Siphon 50u (20 Pilot / 100 Titan + slow/shield).
			var splashRadius = siphon ? 50f : 30f;
			var splashOrigin = hit.HitPosition + (hit.Normal.LengthSquared > 0.25f ? hit.Normal * 3f : -aim.Forward.Normal * 3f);
			foreach ( var obj in Scene.FindInPhysics( new Sphere( splashOrigin, splashRadius ) ) )
			{
				if ( obj.GetComponentInParent<Component.IDamageable>() is not Component receiver || !hitReceivers.Add( receiver ) ) continue;
				if ( receiver.GameObject == Actor.GameObject ) continue;
				var npc = receiver.GameObject.GetComponentInParent<Titanfall2Npc>();
				var splashPlayer = receiver.GameObject.GetComponentInParent<PlayerController>();
				if ( npc.IsValid() && (npc.Dead || !Actor.IsHostileToFaction( npc.Faction )) ) continue;
				if ( splashPlayer.IsValid() && (!Actor.AttackPlayers || Actor.Friendly) ) continue;
				if ( !npc.IsValid() && !splashPlayer.IsValid() ) continue;
				var dmg = npc is { IsTitan: true } ? (siphon ? 100f : 1200f) : (siphon ? 20f : 300f);
				var info = new DamageInfo( dmg, attacker, GameObject ) { Origin = splashOrigin, Position = receiver.WorldPosition };
				info.Tags.Add( "explosion" );
				if ( siphon ) info.Tags.Add( "shock" );
				Titanfall2HostDamage.Deal( (Component.IDamageable)receiver, info );
				if ( siphon )
				{
					if ( !siphonGranted )
					{
						var heavyGrant = npc is { IsTitan: true } || npc?.ModelPath?.Contains( "/super_spectre/", StringComparison.OrdinalIgnoreCase ) == true;
						Actor.RestoreTitanShield( heavyGrant ? 750f : 250f );
						siphonGranted = true;
					}
					npc?.GetComponent<Titanfall2TitanKit>()?.ApplySiphonSlow( 2.5f );
					if ( splashPlayer.IsValid() ) Titanfall2EmpStatus.ApplyFromHost( splashPlayer, 0.65f, Actor.MountIdent );
				}
			}
		}
		PlayBeam( aim.Position, new BaseCombatWeapon.ShotEffect( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, hit.Surface ), siphon );
	}

	void FireLegionPowerShot( Ray aim, GameObject attacker )
	{
		var source = attacker.IsValid() ? attacker : Actor.GameObject;
		if ( !LegionLongRangeMode )
		{
			// Retail Close-Range Power Shot (mp_titanweapon_predator_cannon.txt:520-540, .nut:166):
			// 16-pellet 10-degree cone up to 1600u; each target is checked independently so a shield on center
			// does not swallow unshielded targets in the cone, and Vortex captures multi-pellet shotgun damage.
			const float range = 1600f;
			const float minConeDot = 0.9848f; // cos(10 deg)
			var forward = aim.Forward.Normal;
			var hitVictims = new HashSet<GameObject>();

			var centerHit = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( aim.Position, aim.Position + forward * range )
				.UseHitboxes().UseHitPosition().IgnoreGameObjectHierarchy( Actor.GameObject ).WithoutTags( "trigger", "projectile" ),
				Titanfall2TraceMask.Shot );
			Titanfall2TitanDefense.TryInterceptHitscan( Scene, ref centerHit, source, GameObject,
				new Titanfall2DefenseShot( 200f, 1600f, 500f, Range: range, Refire: true, IsShotgunPellet: true ) );

			foreach ( var obj in Scene.FindInPhysics( new Sphere( aim.Position, range ) ) )
			{
				var npc = obj.GetComponentInParent<Titanfall2Npc>();
				var player = obj.GetComponentInParent<PlayerController>();
				var root = npc?.GameObject ?? player?.GameObject;
				if ( !root.IsValid() || root == Actor.GameObject || !hitVictims.Add( root ) ) continue;
				var hostile = npc.IsValid() ? (!npc.Dead && Actor.IsHostileToFaction( npc.Faction ))
					: player is not null && Actor.AttackPlayers && !Actor.Friendly;
				if ( !hostile ) continue;
				var targetPoint = root.GetBounds().Center;
				var delta = targetPoint - aim.Position;
				var dist = delta.Length;
				if ( dist < 1f || dist > range ) continue;
				var dir = delta / dist;
				if ( Vector3.Dot( forward, dir ) < minConeDot ) continue;
				var rayHit = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( aim.Position, aim.Position + dir * (dist + 24f) )
					.UseHitboxes().UseHitPosition().IgnoreGameObjectHierarchy( Actor.GameObject ).WithoutTags( "trigger", "projectile" ),
					Titanfall2TraceMask.Shot );
				if ( Titanfall2TitanDefense.TryInterceptHitscan( Scene, ref rayHit, source, GameObject,
					new Titanfall2DefenseShot( 200f, 1600f, 500f, Range: range, Refire: true, IsShotgunPellet: true ) ) ) continue;
				if ( !rayHit.Hit || (rayHit.GameObject?.GetComponentInParent<Titanfall2Npc>()?.GameObject ?? rayHit.GameObject?.GetComponentInParent<PlayerController>()?.GameObject) != root ) continue;
				var pilotDmg = dist <= 800f ? 200f : float.Lerp( 200f, 50f, Math.Clamp( (dist - 800f) / 800f, 0f, 1f ) );
				var crit = Titanfall2HostDamage.ResolveCritMultiplier( rayHit, 1.5f );
				var dmg = (npc is { IsTitan: true } ? 2000f : pilotDmg) * crit;
				var tags = new TagSet(); tags.Add( "bullet" );
				Titanfall2HostDamage.ShootBullet( rayHit, dmg, 500f, source, GameObject, tags );
				if ( npc is { IsTitan: true } )
				{
					var pushScale = Math.Clamp( 1f - dist / 1200f, 0.25f, 1f );
					npc.ApplyTitanKnockback( dir * (500f * pushScale) + Vector3.Up * 80f );
				}
				else if ( root.GetComponentInParent<Rigidbody>() is { IsValid: true, Enabled: true } body )
				{
					body.Velocity += dir * 480f + Vector3.Up * 120f;
				}
			}
			for ( var i = 0; i < 6; i++ )
			{
				var spreadDir = forward.WithAimCone( 6.5f, 4.5f );
				var visualHit = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( aim.Position, aim.Position + spreadDir * range )
					.IgnoreGameObjectHierarchy( Actor.GameObject ).WithoutTags( "trigger", "projectile" ), Titanfall2TraceMask.Shot );
				PlayBeam( aim.Position, new BaseCombatWeapon.ShotEffect( visualHit.EndPosition, visualHit.Hit, visualHit.Normal, visualHit.GameObject, visualHit.Surface ), siphon: false );
			}
			return;
		}

		// Retail Long-Range Power Shot (mp_titanweapon_predator_cannon.txt:598-637):
		// Piercing rail shot (500u depth), 2000 Titan / 200 Pilot direct (1.5x crit), 1800 Titan / 200 Pilot splash in 150u (50u inner).
		const float longRange = 6000f;
		var lrForward = aim.Forward.Normal;
		var worldStop = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( aim.Position, aim.Position + lrForward * longRange )
			.UseHitPosition().IgnoreGameObjectHierarchy( Actor.GameObject ).WithoutTags( "trigger", "projectile", "npc", "player" ),
			Titanfall2TraceMask.Shot );
		var stopDist = worldStop.Hit ? aim.Position.Distance( worldStop.HitPosition ) : longRange;
		var endPos = aim.Position + lrForward * stopDist;

		var shieldTrace = worldStop;
		shieldTrace.StartPosition = aim.Position;
		shieldTrace.EndPosition = endPos;
		shieldTrace.HitPosition = endPos;
		shieldTrace.Direction = lrForward;
		var blocked = Titanfall2TitanDefense.TryInterceptHitscan( Scene, ref shieldTrace, source, GameObject,
			new Titanfall2DefenseShot( 200f, 2000f, 0f, Range: longRange, Refire: true ) );
		if ( blocked )
		{
			PlayBeam( aim.Position, new BaseCombatWeapon.ShotEffect( shieldTrace.EndPosition, true, shieldTrace.Normal, shieldTrace.GameObject, shieldTrace.Surface ), siphon: false );
			return;
		}

		var pierced = new HashSet<GameObject>();
		var firstHitDist = float.PositiveInfinity;
		var lastHitPoint = endPos;
		var hitAnyHostile = false;
		foreach ( var hit in Scene.Trace.Ray( aim.Position, endPos ).Radius( 12f ).UseHitboxes().UseHitPosition()
			.IgnoreGameObjectHierarchy( Actor.GameObject ).WithoutTags( "trigger", "projectile" ).RunAll()
			.OrderBy( h => h.HitPosition.Distance( aim.Position ) ) )
		{
			if ( !hit.Hit || !hit.GameObject.IsValid() ) continue;
			var dist = hit.HitPosition.Distance( aim.Position );
			if ( dist - firstHitDist > 500f ) break;
			var enemy = hit.GameObject.GetComponentInParent<Titanfall2Npc>();
			var player = hit.GameObject.GetComponentInParent<PlayerController>();
			var root = enemy?.GameObject ?? player?.GameObject;
			if ( !root.IsValid() || !pierced.Add( root ) ) continue;
			var hostile = enemy.IsValid() ? Actor.IsHostileToFaction( enemy.Faction )
				: player is not null && Actor.AttackPlayers && !Actor.Friendly;
			if ( !hostile ) continue;
			if ( float.IsPositiveInfinity( firstHitDist ) ) firstHitDist = dist;
			lastHitPoint = hit.HitPosition;
			hitAnyHostile = true;
			var crit = Titanfall2HostDamage.ResolveCritMultiplier( hit, 1.5f );
			var dmg = (enemy is { IsTitan: true } ? 2000f : 200f) * crit;
			var tags = new TagSet(); tags.Add( "bullet" );
			Titanfall2HostDamage.ShootBullet( hit, dmg, 120f, source, GameObject, tags );
		}

		// Terminal blast splash around actual impact point (150u outer, 50u inner, 1800 Titan / 200 Pilot).
		var splashOrigin = hitAnyHostile ? lastHitPoint : endPos;
		if ( hitAnyHostile || worldStop.Hit )
		{
			var splashHit = new HashSet<Component>();
			foreach ( var obj in Scene.FindInPhysics( new Sphere( splashOrigin, 150f ) ) )
			{
				if ( obj.GetComponentInParent<Component.IDamageable>() is not Component receiver || !splashHit.Add( receiver ) ) continue;
				var enemy = receiver.GameObject.GetComponentInParent<Titanfall2Npc>();
				var player = receiver.GameObject.GetComponentInParent<PlayerController>();
				var root = enemy?.GameObject ?? player?.GameObject ?? receiver.GameObject;
				if ( pierced.Contains( root ) ) continue;
				if ( enemy.IsValid() && (enemy.Dead || (enemy != Actor && !Actor.IsHostileToFaction( enemy.Faction ))) ) continue;
				if ( player.IsValid() && (!Actor.AttackPlayers || Actor.Friendly) ) continue;
				var dist = root.GetBounds().Center.Distance( splashOrigin );
				var falloff = Titanfall2Projectile.ComputeSplashFalloff( dist, 50f, 150f );
				if ( falloff <= 0.001f ) continue;
				var info = new DamageInfo( (enemy is { IsTitan: true } ? 1800f : 200f) * falloff, source, GameObject ) { Origin = splashOrigin, Position = root.WorldPosition };
				info.Tags.Add( "explosion" ); info.Tags.Add( "blast" );
				Titanfall2HostDamage.Deal( (Component.IDamageable)receiver, info );
			}
		}

		PlayBeam( aim.Position, new BaseCombatWeapon.ShotEffect( endPos, worldStop.Hit, worldStop.Normal, worldStop.GameObject, worldStop.Surface ), siphon: false );
	}

	Ray CurrentVolleyAim()
	{
		if ( Actor.Seat?.GetOccupant() is { IsValid: true } pilot )
			return pilot.EyeTransform.ForwardRay;
		return _volleyAim;
	}

	void LaunchOrdnance( Ray aim, GameObject attacker )
	{
		if ( Kit == Chassis.Scorch )
		{
			Titanfall2GroundWave.Launch( Actor, aim.Forward, attacker, flame: true );
			return;
		}
		if ( _volleyData is null ) return;
		var alternatePod = (_rockets & 1) == 0;
		var origin = ResolveShoulderPodOrigin( aim, alternatePod, _volleyData.Projectile.Radius );
		GameObject toneTarget = null;
		if ( Kit == Chassis.Tone )
		{
			while ( _volleyTargets.Count > 0 && !toneTarget.IsValid() )
			{
				var candidate = _volleyTargets.Dequeue();
				if ( !candidate.IsValid() ) continue;
				if ( candidate.GetComponent<Titanfall2Npc>() is { } candidateNpc && (candidateNpc.Dead || !Actor.IsHostileToFaction( candidateNpc.Faction )) )
					continue;
				toneTarget = candidate;
			}
			if ( !toneTarget.IsValid() ) { _rockets = 0; return; }
		}
		var settings = _volleyData.MountedProjectile( Actor.MountIdent );
		if ( Kit is Chassis.Monarch or Chassis.Tone )
			settings.FlightSound ??= Titanfall2OffensePresentation.MonarchRocketFlight;
		if ( Kit == Chassis.Northstar )
			settings = settings with { DamageOwner = true, SplashInnerRadius = MathF.Max( settings.SplashInnerRadius, 150f ) };

		// Retail Tone launches along live player view (allowing curving over cover/shields) before homing onto locked targets.
		Vector3 launchDir;
		if ( Kit == Chassis.Tone )
		{
			launchDir = aim.Forward.LengthSquared > 0.25f ? aim.Forward.Normal : (toneTarget.GetBounds().Center - origin).Normal;
		}
		else
		{
			var target = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( aim.Position, aim.Position + aim.Forward.Normal * 5000 )
				.IgnoreGameObjectHierarchy( Actor.GameObject ).WithoutTags( "trigger", "projectile" ), Titanfall2TraceMask.Grenade ).EndPosition;
			launchDir = Titanfall2TitanMuzzleRules.ResolveConvergedDirection( aim.Forward, origin, target );
			if ( Kit == Chassis.Monarch )
				launchDir = launchDir.WithAimCone( 2.2f, 2.2f );
		}
		var projectile = Titanfall2Projectile.Launch( Scene, new Ray( origin, launchDir ), settings,
			_volleyData.Damage, _volleyData.TitanDamage, attacker, GameObject, Actor.GameObject );
		if ( !projectile.IsValid() ) return;
		if ( Kit == Chassis.Monarch )
		{
			if ( OffhandLastShotAt < 0 ) PresentAcceptedOffenseFire( attacker );
			RecordOffhandShot( alternatePod );
		}
		if ( Kit == Chassis.Tone ) projectile.DesignateHomingTarget( toneTarget );
		if ( Kit == Chassis.Northstar ) PresentClusterMuzzle();
		if ( Kit == Chassis.Tone ) PresentOffhandVolleyPulseRpc( Kit, alternatePod );
	}

	Vector3 ResolveShoulderPodOrigin( Ray aim, bool alternate, float clearanceRadius )
	{
		if ( !Application.IsHeadless && !Application.IsDedicatedServer
			&& Actor.Seat is { IsValid: true, LocalPilot: { ThirdPerson: false } pilot } )
		{
			var eyePose = pilot.EyeTransform;
			var eyePos = aim.Position.IsFinite ? aim.Position : eyePose.Position;
			Vector3 candidate;
			if ( Actor.Seat.CockpitView is { IsValid: true } cockpit
				&& cockpit.TryGetFirstPersonOffhandMuzzle( eyePose, out var podPos, out _, alternate ) )
			{
				candidate = podPos;
			}
			else
			{
				var fallbackOffset = alternate && Kit is Chassis.Tone
					? Titanfall2TitanMuzzleRules.FallbackLeftPodOffset
					: Titanfall2TitanMuzzleRules.FallbackRightPodOffset;
				candidate = Titanfall2TitanMuzzleRules.ComputeFallbackFirstPersonMuzzle( eyePose, fallbackOffset );
			}

			var trace = Scene.Trace.Ray( eyePos, candidate )
				.IgnoreGameObjectHierarchy( Actor.GameObject )
				.WithoutTags( "trigger", "projectile" );
			if ( clearanceRadius > 0.01f ) trace = trace.Radius( Math.Clamp( clearanceRadius, 0f, 12f ) );
			var clearance = Titanfall2CollisionQueries.Run( trace, Titanfall2TraceMask.Grenade );
			return Titanfall2TitanMuzzleRules.ResolveClearedMuzzleOrigin(
				eyePos,
				candidate,
				Titanfall2TitanMuzzleRules.MaxFirstPersonMuzzleDistance,
				clearance.Hit,
				clearance.StartedSolid,
				clearance.EndPosition,
				clearance.Normal );
		}

		if ( Actor.Renderer.IsValid()
			&& (Actor.Renderer.GetAttachment( "muzzle_flash_2" ) ?? Actor.Renderer.GetAttachment( "muzzle_flash" )) is { } shoulder
			&& shoulder.Position.IsFinite )
			return shoulder.Position;
		return Eye;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayBeam( Vector3 start, BaseCombatWeapon.ShotEffect shot, bool siphon )
	{
		var visualStart = ResolveBeamVisualStart( start, siphon );
		var color = siphon ? new Color( 0.25f, 0.65f, 1f ) : new Color( 1f, 0.2f, 0.08f );
		var data = AbilityData( siphon );
		var tracer = data?.Tracer ?? (Kit == Chassis.Legion ? Actor.WeaponPresentation.TracerWorld : null);
		if ( !string.IsNullOrEmpty( tracer ) && (shot.HitPosition - visualStart).LengthSquared > 1 )
		{
			var beam = new GameObject( Scene, false, tracer );
			beam.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			beam.WorldPosition = visualStart;
			beam.WorldRotation = Rotation.LookAt( shot.HitPosition - visualStart );
			var control = beam.AddComponent<Titanfall2ParticleControlPoints>();
			control.SetControlPoint( 0, visualStart ); control.SetControlPoint( 1, shot.HitPosition );
			var retail = beam.AddComponent<Titanfall2PlasmaFlight>();
			retail.MountIdent = Actor.MountIdent; retail.EffectName = tracer;
			var cleanup = beam.AddComponent<TemporaryEffect>(); cleanup.DestroyAfterSeconds = 1.5f; cleanup.WaitForChildEffects = false;
			beam.Enabled = true;
		}
		var impact = data?.Projectile.ImpactTable ?? (Kit == Chassis.Legion ? Actor.WeaponPresentation.ImpactTable : null);
		Titanfall2CombatEffects.Impact( Scene, shot, Actor.MountIdent, impact ?? "default", data?.Projectile.SplashRadius ?? 0, color );
	}

	Vector3 ResolveBeamVisualStart( Vector3 fallbackStart, bool siphon )
	{
		if ( !Actor.IsValid() ) return fallbackStart;
		if ( Actor.Seat is { IsValid: true, LocalPilot: { ThirdPerson: false } pilot, CockpitView: { IsValid: true } cockpit } )
		{
			var eyePose = pilot.EyeTransform;
			if ( Kit == Chassis.Legion && cockpit.TryGetFirstPersonPrimaryMuzzle( Actor, eyePose, out var fpMuzzle, out _ ) )
				return fpMuzzle;
			if ( (siphon || Kit == Chassis.Ion) && cockpit.TryGetFirstPersonOffhandMuzzle( eyePose, out var podOrigin, out _ ) )
				return podOrigin;
			if ( (siphon || Kit == Chassis.Ion) && Scene.Camera is { IsValid: true } cam )
				return cam.WorldPosition + cam.WorldRotation * new Vector3( 46f, 24f, 16f );
		}
		else if ( Kit == Chassis.Legion && Actor.PrimaryMuzzlePosition.IsFinite )
		{
			return Actor.PrimaryMuzzlePosition;
		}
		else if ( (siphon || Kit == Chassis.Ion) && Actor.Renderer.IsValid()
			&& (Actor.Renderer.GetAttachment( "muzzle_flash" ) ?? Actor.Renderer.GetAttachment( "muzzle_flash_2" )) is { } shoulder
			&& shoulder.Position.IsFinite )
		{
			return shoulder.Position;
		}
		return fallbackStart;
	}

	protected override void OnEnabled() => Titanfall2SceneRegistry<Titanfall2TitanKit>.Register( this );

	protected override void OnDisabled()
	{
		Titanfall2SceneRegistry<Titanfall2TitanKit>.Unregister( this );
		ClearDefensePresentation();
		ClearChargePresentation();
		ClearHoverPresentation();
		ReleaseRoninPhaseCamera();
		if ( Actor.IsValid() && Actor.Renderer.IsValid() ) Actor.Renderer.RenderOptions.Game = true;
		if ( Actor.IsValid() ) Titanfall2PhaseDimension.MarkRealspace( Actor.GameObject, inRealspace: true );
		if ( Networking.IsHost && !IsProxy ) { CancelAiActions( "disabled" ); CancelTransientActions(); ClearPlayerBurstAction(); _rockets = 0; GuardRemaining = 0; ClearUtilityState(); ClearDefenseVolume(); ClearTrackers(); }
	}

	protected override void OnDestroy() { Titanfall2SceneRegistry<Titanfall2TitanKit>.Unregister( this ); CancelAiActions( "destroyed" ); ClearDefensePresentation(); ClearChargePresentation(); ClearHoverPresentation(); ReleaseRoninPhaseCamera(); }
}
