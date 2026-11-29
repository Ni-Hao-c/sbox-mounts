using Chassis = Titanfall2TitanKit.Chassis;

/// <summary>Host-owned core charge and retail chassis cores, reusable on a Titan prefab.</summary>
[Title( "Titanfall 2 Titan Core" ), Group( "Titanfall 2" )]
public sealed class Titanfall2TitanCore : Component
{
	[Property] public Titanfall2Npc Actor { get; set; }
	[Property] public bool UseAi { get; set; } = true;
	/// <summary>Adaptation balance setting. Passive build time follows the retail core scripts.</summary>
	[Property] public float DamageForFullCore { get; set; } = 10000;
	[Sync( SyncFlags.FromHost )] public float Charge { get; private set; }
	[Sync( SyncFlags.FromHost )] public float ActiveRemaining { get; private set; }
	[Sync( SyncFlags.FromHost )] public float ChargeupRemaining { get; private set; }
	[Sync( SyncFlags.FromHost )] public int UpgradeLevel { get; private set; }
	[Sync( SyncFlags.FromHost )] Vector3 BeamEnd { get; set; }
	public Chassis Kit => Actor.IsValid() ? Actor.GetComponent<Titanfall2TitanKit>( true )?.Kit ?? Chassis.None : Chassis.None;
	public bool Supported => Supports( Kit );
	public bool IsActive => ActiveRemaining > 0;
	public bool IsCharging => ChargeupRemaining > 0;
	public bool CanActivate => Active && Supported && Actor is { Active: true, IsTitan: true, Dead: false, CanFight: true }
		&& Actor.TitanCanAct && !Actor.IsInTermination && Actor.Seat is not { IsEmbarking: true } && Charge >= 1 && !IsActive && !IsCharging;
	public string Name => Titanfall2TitanChassisCatalog.Get( Kit ).CoreName;
	public float Duration => CoreDuration( Kit );
	public bool BlocksPrimary => (IsActive || IsCharging) && Titanfall2TitanChassisCatalog.Get( Kit ).CoreBlocksPrimary;
	public bool UnlimitedAmmo => IsActive && Titanfall2TitanChassisCatalog.Get( Kit ).CoreUnlimitedAmmo;
	public bool SwordCoreActive => IsActive && Kit == Chassis.Ronin;
	public bool FlightCoreActive => (IsActive || IsCharging) && Kit == Chassis.Northstar;
	public bool ArcRoundsActive => Kit == Chassis.Monarch && UpgradeLevel > 0 && HasXo16;
	public int MagazineCapacity => Math.Clamp( (Actor?.MagazineSize ?? 1) + (ArcRoundsActive ? 10 : 0), 1, 260 );
	public float ReloadMultiplier => ArcRoundsActive && UpgradeLevel >= 2 ? 0.75f : 1;
	public float PrimaryDamageMultiplier => ArcRoundsActive && UpgradeLevel >= 3 ? 1.25f : 1;
	bool HasXo16 => Actor?.GunModelPath?.Contains( "/titan_xo16", StringComparison.OrdinalIgnoreCase ) == true;
	bool HostReady => Networking.IsHost && !IsProxy && Active && Actor is { Active: true, IsTitan: true, Dead: false, CanFight: true } && Actor.TitanCanAct && !Actor.IsInTermination && Actor.Seat is not { IsEmbarking: true } && Supported;
	bool HasPilot => Actor.Seat is { IsOccupied: true } or { IsEmbarking: true };
	Vector3 Eye => Actor.WorldPosition + Vector3.Up * (Actor.BodyHeight * 0.79f);
	Ray _aim;
	GameObject _attacker;
	Chassis _runningKit;
	bool _committed;
	TimeUntil _pulse;
	TimeUntil _swingCooldown;
	TimeUntil _swingContact;
	bool _swingPending;
	Vector3 _swingDirection;
	GameObject _swingAttacker;
	TimeUntil _smartScan;
	GameObject _smartTarget;
	TimeSince _lastPrimaryShot;
	float _accelerator;
	GameObject _beamVisual;
	string _beamEffect;
	Titanfall2SoundEventEmitter _laserAudio;
	bool _laserFirstPerson;
	GameObject _swordVisual;
	BoneCollection.Bone _swordBone;
	Transform _swordBindInverse;
	bool _triedSword;
	bool _swordVisualIsCore;
	Titanfall2TitanAbilityData _salvoData;
	readonly List<Titanfall2Projectile> _salvoMissiles = [];
	float _salvoElapsed;
	int _salvoBursts;
	Titanfall2TitanAbilityData _flightCoreData;
	float _flightElapsed;
	int _flightRockets;

	internal static bool Supports( Chassis kit ) => Titanfall2TitanChassisCatalog.Get( kit ).CoreSupported;
	internal static float BuildSeconds( Chassis kit ) => Titanfall2TitanChassisCatalog.Get( kit ).CoreBuildSeconds;
	internal static float CoreDuration( Chassis kit ) => Titanfall2TitanChassisCatalog.Get( kit ).CoreDuration;
	internal static float CoreChargeup( Chassis kit ) => Titanfall2TitanChassisCatalog.Get( kit ).CoreChargeup;
	internal static float AddCharge( float current, float gain )
	{
		current = float.IsFinite( current ) ? Math.Clamp( current, 0, 1 ) : 0;
		return !float.IsFinite( gain ) || gain <= 0 ? current : Math.Clamp( current + gain, 0, 1 );
	}
	internal static float DamageCharge( float damage, float availableHealth, float threshold ) =>
		!float.IsFinite( damage ) || damage <= 0 || !float.IsFinite( availableHealth ) || availableHealth <= 0
			|| !float.IsFinite( threshold ) || threshold <= 0 ? 0 : MathF.Min( damage, availableHealth ) / MathF.Max( 100, threshold );

	/// <summary>Only a host can grant charge. Core-generated damage cannot charge the next core.</summary>
	internal static void CreditDamage( Titanfall2Npc victim, in DamageInfo damage, float acceptedDamage, float availableHealth )
	{
		if ( !Networking.IsHost || victim is null || damage is null || damage.Tags.Has( "titan-core" ) || damage.Tags.Has( "titan-self-destruct" ) ) return;
		var source = Titanfall2HostDamage.Consume( victim, damage );
		if ( source is not { IsTitan: true, Dead: false } || source == victim || !source.IsHostileToFaction( victim.Faction ) ) return;
		var core = source.GetComponent<Titanfall2TitanCore>();
		if ( !core.IsValid() || !core.HostReady || core.IsActive || core.IsCharging ) return;
		core.Charge = AddCharge( core.Charge, DamageCharge( acceptedDamage, availableHealth, core.DamageForFullCore ) );
	}

	/// <summary>Update the host's aim while the cockpit moves; malformed or remote origins are rejected.</summary>
	public void SetAim( Ray aim )
	{
		if ( HostReady && ValidAim( aim ) ) _aim = new Ray( Eye, aim.Forward.Normal );
	}

	bool ValidAim( Ray aim ) => aim.Position.IsFinite && aim.Forward.IsFinite
		&& aim.Forward.LengthSquared is > 0.25f and < 4 && aim.Position.Distance( Eye ) < 180;

	internal void GrantTerminationCharge( float bonus )
	{
		if ( !HostReady || IsActive || IsCharging || !float.IsFinite( bonus ) || bonus <= 0 ) return;
		Charge = AddCharge( Charge, bonus );
	}

	/// <summary>Resupply is allowed even when the chassis' autonomous weapons are disabled.</summary>
	internal void GrantBatteryCharge()
	{
		if ( !Networking.IsHost || IsProxy || !Active || !Supported
			|| Actor is not { Active: true, IsTitan: true, TitanCanAct: true, IsInTermination: false } ) return;
		Charge = AddCharge( Charge, Titanfall2RodeoRules.BatteryCore );
	}

	/// <summary>Consume a full core once, retaining its aim throughout the charge animation.</summary>
	public bool TryActivate( Ray aim, GameObject attacker )
	{
		if ( !HostReady || !CanActivate || !ValidAim( aim )
			|| Actor.GetComponent<Titanfall2TitanKit>() is { } kit && !kit.CanActivateCore ) return false;
		if ( Kit == Chassis.Tone )
		{
			_salvoData = (Sandbox.Mounting.Directory.Get( Actor.MountIdent ?? "titanfall2" ) as Titanfall2Mount)?.GetSalvoCoreOrdnance();
			if ( _salvoData is null ) return false;
		}
		else if ( Kit == Chassis.Northstar )
		{
			_flightCoreData = (Sandbox.Mounting.Directory.Get( Actor.MountIdent ?? "titanfall2" ) as Titanfall2Mount)?.GetFlightCoreOrdnance()
				?? DefaultFlightCoreOrdnance( Actor.MountIdent );
			Actor.Seat?.BeginFlightCoreHover();
		}
		Charge = 0;
		SetAim( aim );
		_attacker = attacker.IsValid() ? attacker : Actor.GameObject;
		_runningKit = Kit;
		ChargeupRemaining = CoreChargeup( Kit );
		_committed = true;
		if ( BlocksPrimary ) Actor.CancelTitanReload();
		PlayActivation( charging: IsCharging );
		if ( !IsCharging ) BeginActive();
		return true;
	}

	void BeginActive()
	{
		_committed = false;
		ActiveRemaining = Duration;
		if ( BlocksPrimary ) Actor.CancelTitanReload();
		_pulse = 0;
		if ( Kit == Chassis.Monarch )
		{
			var previous = UpgradeLevel;
			UpgradeLevel = Math.Min( 3, UpgradeLevel + 1 );
			Actor.RestoreTitanShield( Actor.MaxShield );
			if ( previous == 0 && ArcRoundsActive ) Actor.AddCoreMagazineRounds( 10, MagazineCapacity );
			ApplyPrimaryPresentation();
		}
		else if ( Kit == Chassis.Legion ) Actor.PrepareSmartCore( MagazineCapacity );
		else if ( Kit == Chassis.Tone ) { _salvoElapsed = 0; _salvoBursts = 0; }
		else if ( Kit == Chassis.Northstar ) { _flightElapsed = 0; _flightRockets = 0; }
		else if ( Kit == Chassis.Scorch ) Titanfall2FlameCoreWave.Launch( Actor, _aim.Forward, _attacker );
		else if ( Kit == Chassis.Ion ) { _pulse = 0.1f; PulseLaser(); }
		// Sword, Flight, and Scorch lane waves own their post-charge cues separately.
		if ( Kit is not (Chassis.Ronin or Chassis.Northstar or Chassis.Scorch) && CoreChargeup( Kit ) > 0 ) PlayActivation( charging: false );
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && !IsProxy ) TickHost();
		UpdateLaserAudio();
		UpdateVisuals();
	}

	void TickHost()
	{
		if ( !HostReady || (_committed || IsActive) && _runningKit != Kit ) { CancelActive(); return; }
		if ( _lastPrimaryShot > 0.2f ) _accelerator = MathF.Max( 0, _accelerator - Time.Delta / 2.15f );
		if ( !HasPilot && Actor.CombatTarget is { } target && target.IsValid() && Actor.HasLineOfSight( target ) )
			_aim = new Ray( Eye, (target.GetBounds().Center - Eye).Normal );
		UpdateSalvoGuidance();
		if ( IsCharging )
		{
			ChargeupRemaining = MathF.Max( 0, ChargeupRemaining - Time.Delta );
			if ( !IsCharging && _committed ) BeginActive();
			return;
		}
		if ( IsActive )
		{
			if ( Kit == Chassis.Ion && _pulse <= 0 ) { _pulse = 0.1f; PulseLaser(); }
			if ( Kit == Chassis.Tone )
			{
				_salvoElapsed += Time.Delta;
				while ( _salvoBursts < 20 && _salvoElapsed >= _salvoBursts / 12f )
				{
					LaunchSalvoBurst();
					_salvoBursts++;
				}
			}
			if ( Kit == Chassis.Northstar )
			{
				_flightElapsed += Time.Delta;
				// The kit owns AI flight movement, including safe landing and navigation restoration.
				while ( _flightRockets < 60 && _flightElapsed >= _flightRockets * 0.1f )
				{
					LaunchFlightCoreRocket();
					_flightRockets++;
				}
			}
			if ( SwordCoreActive )
			{
				if ( _swingPending && _swingContact <= 0 ) FinishSwordSwing();
			}
			ActiveRemaining = MathF.Max( 0, ActiveRemaining - Time.Delta );
			if ( !IsActive ) CancelActive();
			return;
		}
		Charge = AddCharge( Charge, Time.Delta / BuildSeconds( Kit ) );
		// AI activation is arbitrated by TitanKit; this component only advances accepted cores.
	}

	void CancelActive()
	{
		ActiveRemaining = 0;
		ChargeupRemaining = 0;
		_committed = false;
		_swingPending = false;
		_smartTarget = null;
		_attacker = null;
	}

	internal void CancelForTitanLife()
	{
		if ( !Networking.IsHost || IsProxy ) return;
		CancelActive();
		ClearLaserAudio();
		_salvoMissiles.Clear();
		ClearVisuals();
	}

	Vector3 SalvoAimPoint()
	{
		var direction = _aim.Forward.IsFinite && _aim.Forward.LengthSquared > 0.25f ? _aim.Forward.Normal : Actor.WorldRotation.Forward;
		var sight = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( Eye, Eye + direction * 6000 )
			.UseHitPosition().IgnoreGameObjectHierarchy( Actor.GameObject ).WithoutTags( "trigger", "projectile" ), Titanfall2TraceMask.Grenade );
		return sight.Hit && !sight.StartedSolid ? sight.HitPosition : sight.EndPosition;
	}

	void UpdateSalvoGuidance()
	{
		if ( _salvoMissiles.Count == 0 ) return;
		_salvoMissiles.RemoveAll( missile => !missile.IsValid() );
		if ( _salvoMissiles.Count == 0 ) return;
		var point = SalvoAimPoint();
		foreach ( var missile in _salvoMissiles ) missile.DesignateHomingPoint( point );
	}

	void LaunchSalvoBurst()
	{
		if ( _salvoData is null ) return;
		var point = SalvoAimPoint();
		var direction = (point - Eye).Normal;
		var side = Vector3.Cross( direction, Vector3.Up ).Normal;
		var sign = (_salvoBursts & 1) == 0 ? 1 : -1;
		var settings = _salvoData.MountedProjectile( Actor.MountIdent ) with { Lifetime = 10 };
		for ( var i = 0; i < 3; i++ )
		{
			var origin = Eye + side * (sign * 8);
			var forward = (direction + side * (sign * 0.25f) + Vector3.Up * ((i - 1) * 0.25f)).Normal;
			var projectile = Titanfall2Projectile.Launch( Scene, new Ray( origin, forward ), settings,
				_salvoData.Damage, _salvoData.TitanDamage, _attacker, Actor.GameObject, Actor.GameObject );
			if ( !projectile.IsValid() ) continue;
			projectile.IsCoreProjectile = true;
			projectile.DesignateHomingPoint( point );
			_salvoMissiles.Add( projectile );
		}
		PlayCorePodPulseRpc( Titanfall2TitanOffhandKind.ToneSalvoCore, sign < 0 );
	}

	void LaunchFlightCoreRocket()
	{
		if ( _flightCoreData is null ) return;
		var targetPoint = SalvoAimPoint();
		var dir = (targetPoint - Eye).Normal;
		var side = Vector3.Cross( dir, Vector3.Up );
		side = side.LengthSquared > 0.01f ? side.Normal : Actor.WorldRotation.Right;
		var sign = (_flightRockets & 1) == 0 ? 1f : -1f;
		var origin = Eye + side * (sign * 26f) + Vector3.Up * 12f;
		var spread = dir.WithAimCone( 1.9f, 1.9f );
		var settings = _flightCoreData.MountedProjectile( Actor.MountIdent ) with { Lifetime = 8f };
		var projectile = Titanfall2Projectile.Launch( Scene, new Ray( origin, spread ), settings,
			_flightCoreData.Damage, _flightCoreData.TitanDamage, _attacker, Actor.GameObject, Actor.GameObject );
		if ( !projectile.IsValid() ) return;
		projectile.IsCoreProjectile = true;
		PlayFlightRocketLaunch( origin );
		PlayCorePodPulseRpc( Titanfall2TitanOffhandKind.NorthstarFlightCore, sign < 0 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayCorePodPulseRpc( Titanfall2TitanOffhandKind kind, bool alternate )
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer || !Actor.IsValid() ) return;
		if ( Actor.Seat is { IsValid: true, LocalPilot: { ThirdPerson: false }, CockpitView: { IsValid: true } cockpit } )
			cockpit.PulseOffhandMuzzle( kind, alternate );
	}


	static Titanfall2TitanAbilityData DefaultFlightCoreOrdnance( string mountIdent ) => new(
		new Titanfall2ProjectileSettings
		{
			Speed = 1850f,
			GravityScale = 0.05f,
			Radius = 4f,
			Lifetime = 8f,
			SplashDamage = 65f,
			SplashTitanDamage = 260f,
			SplashRadius = 180f,
			TrailEffect = Titanfall2TitanSkillEffects.FlightTrail,
			TrailAttachment = "exhaust",
			ImpactTable = "exp_rocket_titan_rocket_launcher",
			MountIdent = mountIdent ?? "titanfall2",
			Tint = new Color( 1f, 0.55f, 0.14f ),
			Behavior = Titanfall2ProjectileBehavior.Standard
		},
		Damage: 300f,
		TitanDamage: 300f,
		Range: 6000f,
		Shots: 1,
		Interval: 0.1f,
		Sound: "weapon_titan_flightcore_rocket_fire_3p",
		Tracer: null );

	/// <summary>Primary attack is a delayed, cover-respecting sword sweep during Sword Core.</summary>
	public bool TryPrimaryAttack( Ray aim, GameObject attacker )
	{
		if ( !HostReady || !SwordCoreActive || !ValidAim( aim ) || _swingPending || _swingCooldown > 0 ) return false;
		SetAim( aim );
		_swingDirection = aim.Forward.Normal;
		_swingAttacker = attacker.IsValid() ? attacker : Actor.GameObject;
		Actor.NotifyShotFired();
		_swingPending = true;
		_swingContact = 0.25f;
		var aiProfile = !HasPilot ? (Sandbox.Mounting.Directory.Get( Actor.MountIdent ?? "titanfall2" ) as Titanfall2Mount)
			?.GetTitanAiProfile( Kit, Actor.AiMode, swordCore: true ) : null;
		_swingCooldown = aiProfile is null ? 0.9f : MathF.Max( 0.35f, aiProfile.MeleeInterval );
		PlaySwordSwing();
		return true;
	}

	void FinishSwordSwing()
	{
		_swingPending = false;
		var hit = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( Eye, Eye + _swingDirection * 325 ).Radius( 20 )
			.UseHitboxes().UseHitPosition().IgnoreGameObjectHierarchy( Actor.GameObject ).WithoutTags( "trigger", "projectile" ), Titanfall2TraceMask.ShotHull );
		if ( !hit.Hit || hit.StartedSolid ) return;
		if ( IsHostileObject( hit.GameObject ) )
		{
			var tags = new TagSet(); tags.Add( "melee" ); tags.Add( "titan-core" );
			Titanfall2HostDamage.ShootBullet( hit, 2200, 100, _swingAttacker, Actor.GameObject, tags );
		}
		PlayImpact( new BaseCombatWeapon.ShotEffect( hit.EndPosition, true, hit.Normal, hit.GameObject, hit.Surface ), "titan_sword" );
	}

	void PulseLaser()
	{
		var direction = _aim.Forward.IsFinite && _aim.Forward.LengthSquared > 0.25f ? _aim.Forward.Normal : Actor.WorldRotation.Forward;
		var hit = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( Eye, Eye + direction * 6000 ).Radius( 18 )
			.UseHitboxes().UseHitPosition().IgnoreGameObjectHierarchy( Actor.GameObject ).WithoutTags( "trigger", "projectile" ), Titanfall2TraceMask.Shot );
		var intercepted = Titanfall2TitanDefense.TryInterceptHitscan( Scene, ref hit, _attacker, Actor.GameObject,
			new Titanfall2DefenseShot( 325, 325, 0, Range: 6000, Refire: false ) );
		BeamEnd = hit.EndPosition;
		if ( !hit.Hit || hit.StartedSolid ) return;
		if ( !intercepted && IsHostileObject( hit.GameObject ) )
		{
			var tags = new TagSet(); tags.Add( "bullet" ); tags.Add( "titan-core" );
			Titanfall2HostDamage.ShootBullet( hit, 325, 0, _attacker, Actor.GameObject, tags );
		}
		PlayImpact( new BaseCombatWeapon.ShotEffect( hit.EndPosition, true, hit.Normal, hit.GameObject, hit.Surface ), "laser_core" );
	}

	bool IsHostileObject( GameObject obj )
	{
		if ( !obj.IsValid() ) return false;
		if ( obj.GetComponentInParent<Titanfall2Npc>() is { } npc ) return npc != Actor && !npc.Dead && Actor.IsHostileToFaction( npc.Faction );
		return Actor.AttackPlayers && !Actor.Friendly && obj.GetComponentInParent<PlayerController>() is not null;
	}

	/// <summary>Assist only within the original aim cone, with a fresh cover check for every shot.</summary>
	public Ray AssistAim( Ray aim )
	{
		if ( !HostReady || !UnlimitedAmmo || !ValidAim( aim ) ) return aim;
		if ( _smartScan <= 0 )
		{
			_smartScan = 0.1f;
			_smartTarget = null;
			var best = 0.94f;
			foreach ( var npc in Scene.GetAllComponents<Titanfall2Npc>() ) Select( npc.GameObject );
			if ( Actor.AttackPlayers && !Actor.Friendly ) foreach ( var player in Scene.GetAllComponents<PlayerController>() ) Select( player.GameObject );
			void Select( GameObject obj )
			{
				if ( !CanAssist( obj, aim, out var dot ) || dot <= best ) return;
				_smartTarget = obj; best = dot;
			}
		}
		return CanAssist( _smartTarget, aim, out _ ) ? new Ray( aim.Position, (_smartTarget.GetBounds().Center - aim.Position).Normal ) : aim;
	}

	bool CanAssist( GameObject obj, Ray aim, out float dot )
	{
		dot = -1;
		if ( !IsHostileObject( obj ) ) return false;
		var delta = obj.GetBounds().Center - aim.Position;
		if ( delta.LengthSquared < 1 || delta.Length > Actor.AttackRange ) return false;
		dot = Vector3.Dot( aim.Forward.Normal, delta.Normal );
		return dot >= 0.94f && Actor.HasLineOfSight( obj );
	}

	public float PrimaryInterval( float nominal ) => ArcRoundsActive && UpgradeLevel >= 3 ? 1f / (8 + _accelerator * 10) : nominal;
	public void NotifyPrimaryFired()
	{
		if ( !HostReady ) return;
		if ( !ArcRoundsActive || UpgradeLevel < 3 ) { _accelerator = 0; _lastPrimaryShot = 0; return; }
		var since = (float)_lastPrimaryShot;
		var continuous = since >= 0 && since <= 0.2f ? since : 0;
		_accelerator = Math.Clamp( _accelerator + continuous / 3, 0, 1 );
		_lastPrimaryShot = 0;
	}

	/// <summary>Apply permanent XO-16 Arc Rounds after an armament change, without modifying base ballistics.</summary>
	public void ApplyPrimaryPresentation()
	{
		if ( !HostReady || !ArcRoundsActive ) return;
		Actor.WeaponPresentation = Actor.WeaponPresentation with
		{
			MuzzleView = "wpn_muzzleflash_xo_elec_FP", MuzzleWorld = "wpn_muzzleflash_xo_elec",
			TracerView = "P_wpn_tracer_xo16_elec", TracerWorld = "P_wpn_tracer_xo16_elec", ImpactTable = "titan_bullet_elec"
		};
	}

	bool IsLocalPilot => Actor.Seat?.LocalPilot.IsValid() == true;

	void PlayCoreSound( string owner, string world, Vector3 position )
	{
		if ( owner is not null && IsLocalPilot )
			Titanfall2GameplayVisuals.PlayViewSound( Scene, Actor.MountIdent, owner, position );
		else if ( world is not null )
			Titanfall2GameplayVisuals.PlayFireSound( Scene, Actor.MountIdent, world, position );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayActivation( bool charging )
	{
		if ( !Actor.IsValid() ) return;
		(string owner, string world) = Kit switch
		{
			Chassis.Ion => charging ? ("Titan_Core_Laser_ChargeUp_1P", "Titan_Core_Laser_ChargeUp_3P")
				: ("Titan_Core_Laser_FireStart_1P", "Titan_Core_Laser_FireStart_3P"),
			Chassis.Legion => ("Titan_Legion_Smart_Core_Activated_1P", "Titan_Legion_Smart_Core_Activated_3P"),
			Chassis.Monarch => ("Titan_Monarch_Smart_Core_Activated_1P", "Titan_Monarch_Smart_Core_Activated_3P"),
			Chassis.Ronin => ("Titan_Ronin_Sword_Core_Activated_1P", "Titan_Ronin_Sword_Core_Activated_3P"),
			Chassis.Northstar => ("titan_core_flight_liftoff_1p", "titan_core_flight_liftoff_3p"),
			Chassis.Tone => charging ? ("weapon_coreability_salvo_fire_chargeup_1p", "weapon_coreability_salvo_chargeup_3p")
				: ("weapon_coreability_salvo_fire_1p", "weapon_coreability_salvo_fire_3P"),
			Chassis.Scorch => charging ? ("flamewave_start_1p", "flamewave_start_3p") : (null, "flamewave_blast_middle"),
			_ => (null, null)
		};
		PlayCoreSound( owner, world, Eye );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayFlightRocketLaunch( Vector3 origin )
	{
		if ( !Actor.IsValid() ) return;
		PlayCoreSound( "weapon_titan_flightcore_rocket_fire_1p", "weapon_titan_flightcore_rocket_fire_3p", origin );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySwordSwing()
	{
		if ( !Actor.IsValid() ) return;
		Actor.CueCoreMelee();
		PlayCoreSound( "ronin_sword_melee_1p", "ronin_sword_melee_3p", Eye );
	}

	void UpdateLaserAudio()
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer ) return;
		var canPresent = Actor is { Active: true, Dead: false, TitanCanAct: true, IsInTermination: false } && Kit == Chassis.Ion;
		if ( !canPresent || !IsActive )
		{
			if ( !_laserAudio.IsValid() ) return;
			ClearLaserAudio();
			if ( canPresent ) PlayCoreSound( "Titan_Core_Laser_FireStop_1P", "Titan_Core_Laser_FireStop_3P", Eye );
			return;
		}

		var firstPerson = IsLocalPilot;
		if ( _laserAudio.IsValid() && _laserFirstPerson == firstPerson ) return;
		ClearLaserAudio();
		_laserFirstPerson = firstPerson;
		var go = new GameObject( Actor.GameObject, true, "TF2 Laser Core audio" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_laserAudio = go.AddComponent<Titanfall2SoundEventEmitter>();
		_laserAudio.Play( Actor.MountIdent, firstPerson ? "Titan_Core_Laser_FireBeam_1P" : "Titan_Core_Laser_FireBeam_3P",
			firstPerson, Eye, sustain: true );
	}

	void ClearLaserAudio()
	{
		if ( _laserAudio.IsValid() )
		{
			_laserAudio.StopSustain();
			_laserAudio.GameObject.Destroy();
		}
		_laserAudio = null;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayImpact( BaseCombatWeapon.ShotEffect hit, string table ) =>
		Titanfall2CombatEffects.Impact( Scene, hit, Actor?.MountIdent, table );

	void UpdateVisuals()
	{
		if ( Application.IsDedicatedServer || Application.IsHeadless ) return;
		if ( Actor is not { Dead: false } ) { ClearVisuals(); return; }
		var beam = Kit == Chassis.Ion && (IsActive || IsCharging);
		if ( !beam ) { if ( _beamVisual.IsValid() ) _beamVisual.Destroy(); _beamEffect = null; }
		else
		{
			var effect = IsCharging ? "P_handlaser_charge" : "P_wpn_lasercannon";
			if ( _beamVisual.IsValid() && _beamEffect != effect ) _beamVisual.Destroy();
			if ( !_beamVisual.IsValid() )
			{
				_beamEffect = effect;
				_beamVisual = new GameObject( Actor.GameObject, false, "TF2 Laser Core" );
				_beamVisual.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
				_beamVisual.AddComponent<Titanfall2ParticleControlPoints>();
				var retail = _beamVisual.AddComponent<Titanfall2PlasmaFlight>(); retail.MountIdent = Actor.MountIdent; retail.EffectName = effect;
				_beamVisual.Enabled = true;
			}
			var beamOrigin = ResolveLaserCoreOrigin();
			_beamVisual.WorldPosition = beamOrigin;
			var end = BeamEnd.IsFinite && BeamEnd.Distance( beamOrigin ) > 1 ? BeamEnd : beamOrigin + Actor.WorldRotation.Forward * 6000;
			_beamVisual.WorldRotation = Rotation.LookAt( end - beamOrigin );
			var points = _beamVisual.GetComponent<Titanfall2ParticleControlPoints>(); points.SetControlPoint( 0, beamOrigin ); points.SetControlPoint( 1, end );
		}
		var kit = Actor.GetComponent<Titanfall2TitanKit>();
		var phasing = kit is { IsPhasing: true };
		var arcWave = Kit == Chassis.Ronin && kit is { RoninArcWavePresenting: true };
		var swordBlock = Kit == Chassis.Ronin && kit is { RoninBlocking: true, GuardRemaining: > 0f };
		if ( !SwordCoreActive && !arcWave && !swordBlock )
		{
			if ( _swordVisual.IsValid() ) _swordVisual.Destroy();
			_swordBone = null; _triedSword = false;
			Actor.ShowCorePrimaryWeapon( !beam && !phasing );
			return;
		}
		if ( _triedSword && _swordVisualIsCore != SwordCoreActive )
		{
			if ( _swordVisual.IsValid() ) _swordVisual.Destroy();
			_swordBone = null; _triedSword = false;
		}
		if ( !_swordVisual.IsValid() && !_triedSword )
		{
			if ( !Actor.Renderer.IsValid() || Actor.Renderer.Model is not { IsError: false } ) return;
			_triedSword = true;
			_swordVisualIsCore = SwordCoreActive;
			var model = Titanfall2GameplayVisuals.GetModel( $"mount://{Actor.MountIdent ?? "titanfall2"}/models/weapons/titan_sword/w_titan_sword.mdl.visual.vmdl" );
			if ( model is not { IsError: false } ) return;
			var hand = Actor.Renderer.GetAttachmentObject( "PROPGUN" );
			foreach ( var root in model.Bones.AllBones )
			{
				if ( root.Parent is not null || Actor.Renderer.Model.Bones.GetBone( root.Name ) is not { } shared ) continue;
				if ( !root.Name.Contains( "gun", StringComparison.OrdinalIgnoreCase ) && !root.Name.Contains( "prophand", StringComparison.OrdinalIgnoreCase ) ) continue;
				_swordBone = shared; _swordBindInverse = root.LocalTransform.ToLocal( global::Transform.Zero ); break;
			}
			if ( _swordBone is null && !hand.IsValid() ) return;
			_swordVisual = new GameObject( Actor.GameObject, true, SwordCoreActive ? "TF2 Sword Core" : "TF2 Arc Wave Sword" );
			_swordVisual.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			_swordVisual.AddComponent<ModelRenderer>().Model = model;
			if ( hand.IsValid() ) _swordVisual.WorldTransform = hand.WorldTransform;
			if ( SwordCoreActive ) Titanfall2TitanSkillEffects.AddParticle( _swordVisual, Actor.MountIdent, "P_xo_sword_core_hld" );
		}
		if ( _swordVisual.IsValid() && _swordVisual.Enabled == phasing ) _swordVisual.Enabled = !phasing;
		Actor.ShowCorePrimaryWeapon( !_swordVisual.IsValid() && !phasing );
		UpdateSwordPose();
	}

	void UpdateSwordPose()
	{
		if ( _swordVisual.IsValid() && _swordBone is not null && Actor.Renderer.IsValid() && Actor.Renderer.TryGetBoneTransform( _swordBone, out var pose ) )
			_swordVisual.WorldTransform = pose.ToWorld( _swordBindInverse );
		else if ( _swordVisual.IsValid() && Actor.Renderer?.GetAttachmentObject( "PROPGUN" ) is { } mount && mount.IsValid() )
			_swordVisual.WorldTransform = mount.WorldTransform;
	}
	protected override void OnPreRender() => UpdateSwordPose();
	void ClearVisuals()
	{
		if ( _beamVisual.IsValid() ) _beamVisual.Destroy();
		if ( _swordVisual.IsValid() ) _swordVisual.Destroy();
		if ( Actor is { Dead: false } ) Actor.ShowCorePrimaryWeapon( true );
		_swordBone = null; _triedSword = false; _beamEffect = null;
	}

	Vector3 ResolveLaserCoreOrigin()
	{
		if ( Actor.Seat is { IsValid: true, LocalPilot: { ThirdPerson: false }, CockpitView: { IsValid: true } cockpit }
			&& cockpit.TryGetFirstPersonOffhandMuzzle( out var fpOrigin, out _ ) )
			return fpOrigin;
		if ( Actor.Renderer.IsValid()
			&& (Actor.Renderer.GetAttachment( "exp_torso_front" ) ?? Actor.Renderer.GetAttachment( "muzzle_flash" )) is { } chest
			&& chest.Position.IsFinite )
			return chest.Position;
		return Eye;
	}
	protected override void OnDisabled()
	{
		if ( Networking.IsHost && !IsProxy ) CancelActive();
		_salvoMissiles.Clear();
		ClearLaserAudio();
		ClearVisuals();
	}
	protected override void OnDestroy()
	{
		ClearLaserAudio();
		ClearVisuals();
	}
}

/// <summary>Three parallel ground waves share one receiver set, so overlapping lanes cannot multiply core damage.</summary>
[Hide]
public sealed class Titanfall2FlameCoreWave : Component
{
	[Property] public Titanfall2Npc Actor { get; set; }
	GameObject _attacker;
	HashSet<Component> _receivers = [];
	[Property] public string MountIdent { get; set; } = "titanfall2";
	float _distance;
	float _nextRow;
	int _lane;

	internal static void Launch( Titanfall2Npc actor, Vector3 direction, GameObject attacker )
	{
		if ( !Networking.IsHost || actor is not { Dead: false } || !direction.IsFinite ) return;
		var forward = direction.WithZ( 0 );
		forward = forward.LengthSquared > 0.01f ? forward.Normal : actor.WorldRotation.Forward;
		var side = Vector3.Cross( forward, Vector3.Up ).Normal;
		var receivers = new HashSet<Component>();
		for ( var lane = -1; lane <= 1; lane++ )
		{
			var position = actor.WorldPosition + side * (lane * Titanfall2TitanSkillEffects.FlameCoreLaneWidth) + Vector3.Up * 12;
			var path = Titanfall2CollisionQueries.Run( actor.Scene.Trace.Ray( actor.WorldPosition + Vector3.Up * 32, position + Vector3.Up * 20 )
				.IgnoreGameObjectHierarchy( actor.GameObject ).WithoutTags( "trigger", "projectile", "npc", "player" ), Titanfall2TraceMask.Grenade );
			if ( path.Hit || path.StartedSolid ) continue;
			var go = new GameObject( actor.Scene, false, "TF2 Flame Core Wave" );
			go.Flags |= GameObjectFlags.NotSaved; go.Tags.Add( "projectile" );
			go.WorldPosition = position; go.WorldRotation = Rotation.LookAt( forward );
			var wave = go.AddComponent<Titanfall2FlameCoreWave>();
			wave.Actor = actor; wave._attacker = attacker; wave._receivers = receivers;
			wave.MountIdent = actor.MountIdent; wave._lane = lane;
			if ( Networking.IsActive ) go.NetworkSpawn( true, null ); else go.Enabled = true;
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || IsProxy ) return;
		if ( Actor is not { Dead: false } || _distance >= 1800 ) { GameObject.Destroy(); return; }
		var travel = MathF.Min( 1200 * Time.Delta, 1800 - _distance );
		var end = WorldPosition + WorldRotation.Forward * travel;
		var wall = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( WorldPosition + Vector3.Up * 20, end + Vector3.Up * 20 ).Radius( 8 )
			.IgnoreGameObjectHierarchy( Actor.GameObject ).WithoutTags( "trigger", "projectile", "npc", "player" ), Titanfall2TraceMask.Grenade );
		var ground = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( end + Vector3.Up * 48, end - Vector3.Up * 110 )
			.IgnoreGameObjectHierarchy( Actor.GameObject ).WithoutTags( "trigger", "projectile", "npc", "player" ), Titanfall2TraceMask.Grenade );
		if ( wall.Hit || wall.StartedSolid || !ground.Hit || ground.StartedSolid || ground.Normal.z < 0.5f ) { GameObject.Destroy(); return; }
		WorldPosition = ground.EndPosition + Vector3.Up * 12;
		if ( _nextRow <= _distance + travel )
		{
			PresentRow( ground.EndPosition, WorldRotation, _lane, _nextRow == 0f );
			_nextRow = _distance + travel + Titanfall2TitanSkillEffects.FlameCoreRowSpacing;
		}
		_distance += travel;
		Titanfall2GasCanister.IgniteInRadius( Scene, WorldPosition, 240f, _attacker );
		foreach ( var obj in Scene.FindInPhysics( new Sphere( WorldPosition + Vector3.Up * 100, 128 ) ) )
		{
			if ( obj.GetComponentInParent<IDamageable>() is not Component receiver || _receivers.Contains( receiver ) || receiver.GameObject == Actor.GameObject ) continue;
			var npc = receiver.GameObject.GetComponentInParent<Titanfall2Npc>();
			if ( npc.IsValid() && (npc.Dead || !Actor.IsHostileToFaction( npc.Faction )) ) continue;
			if ( receiver.GameObject.GetComponentInParent<PlayerController>() is not null && (!Actor.AttackPlayers || Actor.Friendly) ) continue;
			var point = receiver.GameObject.GetBounds().Center;
			var cover = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( WorldPosition + Vector3.Up * 60, point )
				.IgnoreGameObjectHierarchy( Actor.GameObject ).WithoutTags( "trigger", "projectile" ), Titanfall2TraceMask.Grenade );
			if ( cover.StartedSolid || cover.Hit && cover.GameObject?.GetComponentInParent<IDamageable>() != receiver ) continue;
			_receivers.Add( receiver );
			var damage = new DamageInfo( npc is { IsTitan: true } ? 4500 : 300, _attacker, Actor.GameObject ) { Origin = WorldPosition, Position = point };
			damage.Tags.Add( "burn" ); damage.Tags.Add( "explosion" ); damage.Tags.Add( "titan-core" );
			Titanfall2HostDamage.Deal( (IDamageable)receiver, damage );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentRow( Vector3 origin, Rotation rotation, int lane, bool first )
	{
		// Bound each row piece to its accepted lane. A blocked lane can't draw across the obstacle.
		var offset = rotation.Right * (Titanfall2TitanSkillEffects.FlameCoreLaneWidth * 0.5f);
		Titanfall2TitanSkillEffects.At( Scene, MountIdent, Titanfall2TitanSkillEffects.FlameCore,
			origin - offset, rotation, 3f, origin + offset );
		if ( first ) Titanfall2GameplayVisuals.PlayFireSound( Scene, MountIdent, Titanfall2TitanSkillEffects.FlameCoreLaneSound( lane ), origin );
	}
}
