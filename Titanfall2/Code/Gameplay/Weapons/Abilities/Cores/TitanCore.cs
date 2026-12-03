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
		&& Actor.TitanCanAct && !Actor.IsInTermination && Actor.Seat is not { IsTransitioning: true }
		&& !(Kit == Chassis.Legion && Actor.Reloading)
		&& Charge >= 1 && !IsActive && !IsCharging;
	public string Name => Titanfall2TitanChassisCatalog.Get( Kit ).CoreName;
	public float Duration => CoreDuration( Kit );
	public bool BlocksPrimary => (IsActive || IsCharging) && Titanfall2TitanChassisCatalog.Get( Kit ).CoreBlocksPrimary;
	public bool UnlimitedAmmo => IsActive && Titanfall2TitanChassisCatalog.Get( Kit ).CoreUnlimitedAmmo;
	public bool SwordCoreActive => IsActive && Kit == Chassis.Ronin;
	public bool FlightCoreActive => (IsActive || IsCharging) && Kit == Chassis.Northstar;
	public bool ArcRoundsActive => Kit == Chassis.Monarch && UpgradeLevel > 0 && HasXo16;
	public int MagazineCapacity => Math.Clamp( (Actor?.MagazineSize ?? 1) + (ArcRoundsActive ? 10 : 0), 1, 260 );
	public float ReloadMultiplier => ArcRoundsActive && UpgradeLevel >= 2 ? 0.75f : 1;
	public float PrimaryDamageMultiplier => ArcRoundsActive && UpgradeLevel >= 3 ? 1.25f
		: UnlimitedAmmo && Kit == Chassis.Legion ? 1.2f : 1f;
	bool HasXo16 => Actor?.GunModelPath?.Contains( "/titan_xo16", StringComparison.OrdinalIgnoreCase ) == true;
	bool HostReady => Networking.IsHost && !IsProxy && Active && Actor is { Active: true, IsTitan: true, Dead: false, CanFight: true } && Actor.TitanCanAct && !Actor.IsInTermination && Actor.Seat is not { IsTransitioning: true } && Supported;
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
	internal bool SmartCoreLocked => UnlimitedAmmo && _smartTarget.IsValid();
	[Sync( SyncFlags.FromHost )] internal int SmartCoreKills { get; private set; }
	int _observedKillSerial;
	readonly Dictionary<GameObject, float> _smartLockTimes = new();
	int _smartTargetCursor;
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
	Titanfall2Npc _salvoStickyTarget;
	float _salvoElapsed;
	int _salvoBursts;
	Titanfall2TitanAbilityData _flightCoreData;
	float _flightElapsed;
	int _flightRockets;
	TimeUntil _flightRocketCooldown;
	internal bool HudCoreFiring => IsActive && (Kit == Chassis.Tone ? _salvoBursts > 0 && _salvoElapsed < 20f / 12f
		: Kit == Chassis.Northstar && _flightRockets > 0 && _flightRocketCooldown > 0);
	bool _smokeGrantedThisCycle;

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
		// Retail _titan_health.gnut:919-960: incoming damage also charges the victim Titan's core (~40% of outgoing rate).
		if ( victim is { IsTitan: true, Dead: false } && acceptedDamage > 0f
			&& victim.GetComponent<Titanfall2TitanCore>() is { IsValid: true, HostReady: true, IsActive: false, IsCharging: false } victimCore )
		{
			victimCore.Charge = AddCharge( victimCore.Charge, DamageCharge( acceptedDamage, availableHealth, victimCore.DamageForFullCore * 2.5f ) );
		}
		var source = Titanfall2HostDamage.Consume( victim, damage );
		if ( source is not { IsTitan: true, Dead: false } || source == victim || !source.IsHostileToFaction( victim.Faction ) ) return;
		var core = source.GetComponent<Titanfall2TitanCore>();
		if ( !core.IsValid() || !core.HostReady || core.IsActive || core.IsCharging ) return;
		core.Charge = AddCharge( core.Charge, DamageCharge( acceptedDamage, availableHealth, core.DamageForFullCore ) );
	}

	/// <summary>Credits core charge when a Titan damages an enemy Player pilot.</summary>
	internal static void CreditPilotDamage( Titanfall2Npc source, in DamageInfo damage, float appliedDamage )
	{
		if ( !Networking.IsHost || source is not { IsTitan: true, Dead: false } || damage is null
			|| damage.Tags.Has( "titan-core" ) || damage.Tags.Has( "titan-self-destruct" ) || appliedDamage <= 0f ) return;
		var core = source.GetComponent<Titanfall2TitanCore>();
		if ( !core.IsValid() || !core.HostReady || core.IsActive || core.IsCharging ) return;
		// Retail _codecallbacks.gnut:419-420: damaging/killing enemy pilots awards up to 6% core per 100 HP pilot.
		var gain = Math.Clamp( appliedDamage / 100f, 0f, 1f ) * 0.06f;
		core.Charge = AddCharge( core.Charge, gain );
	}

	/// <summary>Credits retail DoomInflicted (+10% attacker) / DoomEntered (+5% victim) core bonuses.</summary>
	internal static void CreditDoomEvent( Titanfall2Npc victim, GameObject attackerObj )
	{
		if ( !Networking.IsHost || !victim.IsValid() || !victim.IsTitan ) return;
		if ( victim.GetComponent<Titanfall2TitanCore>() is { IsValid: true, HostReady: true, IsActive: false, IsCharging: false } victimCore )
			victimCore.Charge = AddCharge( victimCore.Charge, 0.05f );
		var attackerTitan = attackerObj?.GetComponentInParent<Titanfall2Npc>();
		if ( attackerTitan.IsValid() && attackerTitan != victim && attackerTitan.IsTitan && !attackerTitan.Dead
			&& attackerTitan.IsHostileToFaction( victim.Faction )
			&& attackerTitan.GetComponent<Titanfall2TitanCore>() is { IsValid: true, HostReady: true, IsActive: false, IsCharging: false } attackerCore )
			attackerCore.Charge = AddCharge( attackerCore.Charge, 0.10f );
	}

	internal void CancelPendingSwordSwing()
	{
		if ( !Networking.IsHost || IsProxy ) return;
		_swingPending = false;
	}

	/// <summary>Update the host's aim while the cockpit moves; malformed or remote origins are rejected.</summary>
	public void SetAim( Ray aim )
	{
		if ( HostReady && ValidAim( aim ) ) _aim = new Ray( Eye, aim.Forward.Normal );
	}

	bool ValidAim( Ray aim ) => aim.Position.IsFinite && aim.Forward.IsFinite
		&& aim.Forward.LengthSquared is > 0.25f and < 4 && aim.Position.Distance( Eye ) < 180;

	internal void ApplyOvercoreFloor()
	{
		if ( !Networking.IsHost || IsProxy || !Active || !Supported ) return;
		Charge = MathF.Max( Charge, 0.20f );
	}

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
		_smokeGrantedThisCycle = false;
		SetAim( aim );
		_attacker = attacker.IsValid() ? attacker : Actor.GameObject;
		_runningKit = Kit;
		ChargeupRemaining = CoreChargeup( Kit );
		_committed = true;
		if ( BlocksPrimary ) Actor.CancelTitanReload();
		Actor.GetComponent<Titanfall2TitanKit>()?.CancelTransientActions();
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
			if ( previous < 3 && UpgradeLevel >= 3
				&& Actor.GetComponent<Titanfall2TitanKit>() is { MonarchTier3: Titanfall2MonarchTier3.SuperiorChassis } )
			{
				Actor.MaxHealth += 5000f;
				if ( !Actor.IsDoomed ) Actor.Health = MathF.Min( Actor.MaxHealth, Actor.Health + 5000f );
			}
			ApplyPrimaryPresentation();
		}
		else if ( Kit == Chassis.Legion )
		{
			SmartCoreKills = 0;
			_observedKillSerial = Actor.HitMarkerKillSerial;
			Actor.PrepareSmartCore( MagazineCapacity );
		}
		else if ( Kit == Chassis.Ronin ) Actor.GetComponent<Titanfall2TitanKit>()?.RefreshAllDashes();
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
			if ( UnlimitedAmmo && Kit == Chassis.Legion && HasPilot )
			{
				var kills = Actor.HitMarkerKillSerial - _observedKillSerial;
				if ( kills > 0 ) SmartCoreKills += kills;
				_observedKillSerial = Actor.HitMarkerKillSerial;
			}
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
			if ( Kit == Chassis.Northstar && !HasPilot )
			{
				_flightElapsed += Time.Delta;
				// Retail Flight Core: AI auto-fires 12 rockets/sec during active flight (max 60); piloted Northstars fire manually via attack1.
				while ( _flightRockets < 60 && _flightElapsed >= _flightRockets / 12f )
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
			if ( !IsActive ) CancelActive( naturalEnd: true );
			return;
		}
		// Retail MP sh_titan_soul.gnut:112-120: no passive time-based core build; core is earned from combat & objectives.
		if ( !_smokeGrantedThisCycle && Charge >= 0.20f )
		{
			_smokeGrantedThisCycle = true;
			Actor.GetComponent<Titanfall2TitanKit>()?.GrantSmokeCharge();
		}
		// AI activation is arbitrated by TitanKit; this component only advances accepted cores.
	}

	void CancelActive( bool naturalEnd = false )
	{
		var endedKit = _runningKit;
		var wasActive = IsActive || naturalEnd;
		ActiveRemaining = 0;
		ChargeupRemaining = 0;
		_committed = false;
		_swingPending = false;
		_smartTarget = null;
		_smartLockTimes.Clear();
		_smartTargetCursor = 0;
		_attacker = null;
		if ( naturalEnd && wasActive && endedKit is Chassis.Ronin or Chassis.Legion )
			PlayCoreDeactivatedRpc( endedKit );
		if ( naturalEnd && wasActive && Actor.IsValid() && Actor.GetComponent<Titanfall2TitanKit>() is { HasOvercore: true } )
			ApplyOvercoreFloor();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayCoreDeactivatedRpc( Chassis kit )
	{
		if ( !Actor.IsValid() ) return;
		var (owner, world) = kit switch
		{
			Chassis.Ronin => ("Titan_Ronin_Sword_Core_Deactivated_1P", "Titan_Ronin_Sword_Core_Deactivated_3P"),
			Chassis.Legion => ("Titan_Legion_Smart_Core_Deactivated_1P", "Titan_Legion_Smart_Core_Deactivated_3P"),
			_ => ((string)null, (string)null)
		};
		PlayCoreSound( owner, world, Eye );
	}

	internal void CancelForTitanLife()
	{
		if ( !Networking.IsHost || IsProxy ) return;
		CancelActive();
		ClearLaserAudio();
		_salvoMissiles.Clear();
		_salvoStickyTarget = null;
		ClearVisuals();
	}

	Vector3 SalvoAimPoint()
	{
		var direction = _aim.Forward.IsFinite && _aim.Forward.LengthSquared > 0.25f ? _aim.Forward.Normal : Actor.WorldRotation.Forward;
		var traceOrigin = Actor.Seat?.GetOccupant() is { IsValid: true } && _aim.Position.IsFinite ? _aim.Position : Eye;
		// Retail mp_titancore_salvo_core.nut:380,414-431: sticky heavy-armor guidance while aim stays within ~15 deg (dot >= 0.965).
		if ( _salvoStickyTarget.IsValid() && !_salvoStickyTarget.Dead && _salvoStickyTarget.IsTitan
			&& Actor.IsHostileToFaction( _salvoStickyTarget.Faction )
			&& !_salvoStickyTarget.GameObject.Tags.Has( Titanfall2PhaseDimension.PhasedTag ) )
		{
			var stickyCenter = _salvoStickyTarget.WorldPosition + Vector3.Up * (_salvoStickyTarget.BodyHeight * 0.55f);
			var toSticky = stickyCenter - traceOrigin;
			var stickyDist = toSticky.Length;
			if ( stickyDist > 1f && stickyDist <= 6000f && Vector3.Dot( direction, toSticky / stickyDist ) >= 0.965f )
				return stickyCenter;
		}
		_salvoStickyTarget = null;
		var sight = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( traceOrigin, traceOrigin + direction * 6000 )
			.UseHitPosition().IgnoreGameObjectHierarchy( Actor.GameObject ).WithoutTags( "trigger", "projectile" ), Titanfall2TraceMask.Grenade );
		if ( sight.Hit && !sight.StartedSolid
			&& sight.GameObject?.GetComponentInParent<Titanfall2Npc>() is { IsValid: true, IsTitan: true, Dead: false } hitTitan
			&& Actor.IsHostileToFaction( hitTitan.Faction ) )
		{
			_salvoStickyTarget = hitTitan;
			return hitTitan.WorldPosition + Vector3.Up * (hitTitan.BodyHeight * 0.55f);
		}
		return sight.Hit && !sight.StartedSolid ? sight.HitPosition : sight.EndPosition;
	}

	Vector3 ResolveCorePodOrigin( Vector3 forward, Vector3 side, float sign, float verticalOffset, float lateralOffset )
	{
		if ( !Application.IsHeadless && !Application.IsDedicatedServer
			&& Actor.Seat is { IsValid: true, LocalPilot: { ThirdPerson: false } pilot } )
		{
			var eyePose = pilot.EyeTransform;
			var eyePos = _aim.Position.IsFinite ? _aim.Position : eyePose.Position;
			Vector3 candidate;
			if ( Actor.Seat.CockpitView is { IsValid: true } cockpit
				&& cockpit.TryGetFirstPersonOffhandMuzzle( eyePose, out var podPos, out _, alternate: sign < 0f ) )
			{
				candidate = podPos;
			}
			else
			{
				var local = sign < 0f ? Titanfall2TitanMuzzleRules.FallbackLeftPodOffset : Titanfall2TitanMuzzleRules.FallbackRightPodOffset;
				candidate = Titanfall2TitanMuzzleRules.ComputeFallbackFirstPersonMuzzle( eyePose, local );
			}

			var clearance = Titanfall2CollisionQueries.Run(
				Scene.Trace.Ray( eyePos, candidate ).Radius( 4f )
					.IgnoreGameObjectHierarchy( Actor.GameObject ).WithoutTags( "trigger", "projectile" ),
				Titanfall2TraceMask.Grenade );
			return Titanfall2TitanMuzzleRules.ResolveClearedMuzzleOrigin(
				eyePos,
				candidate,
				Titanfall2TitanMuzzleRules.MaxFirstPersonMuzzleDistance,
				clearance.Hit,
				clearance.StartedSolid,
				clearance.EndPosition,
				clearance.Normal );
		}

		return Eye + side * (sign * lateralOffset) + Vector3.Up * verticalOffset;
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
		var baseSettings = _salvoData.MountedProjectile( Actor.MountIdent ) with
		{
			Lifetime = 10,
			DoomFatality = true,
			FlightSound = _salvoData.Projectile.FlightSound ?? "Weapon_Sidwinder_Projectile"
		};
		for ( var i = 0; i < 3; i++ )
		{
			var origin = ResolveCorePodOrigin( direction, side, sign, verticalOffset: 0f, lateralOffset: 8f );
			var vertScale = Random.Shared.NextSingle() * 1.2f + 0.3f;
			var vertBias = i == 0 ? 0f : i == 1 ? 0.5f : -0.5f;
			var forward = (direction + side * (sign * 0.25f) + Vector3.Up * (vertBias * vertScale * 0.45f)).Normal;
			var speedScale = 0.8f + Random.Shared.NextSingle() * 0.3f;
			var settings = baseSettings with { Speed = baseSettings.Speed * speedScale };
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
		var origin = ResolveCorePodOrigin( dir, side, sign, verticalOffset: 12f, lateralOffset: 26f );
		var aimForward = _aim.Forward.IsFinite && _aim.Forward.LengthSquared > 0.25f ? _aim.Forward.Normal : dir;
		var converged = Titanfall2TitanMuzzleRules.ResolveConvergedDirection( aimForward, origin, targetPoint );
		var lateral = 0.25f + Random.Shared.NextSingle() * 0.20f;
		var vertical = -0.25f + Random.Shared.NextSingle() * 0.80f;
		var launchDir = (converged + side * (sign * lateral * 0.35f) + Vector3.Up * (vertical * 0.22f)).Normal;
		var settings = _flightCoreData.MountedProjectile( Actor.MountIdent ) with
		{
			Lifetime = 10f,
			SplashInnerRadius = MathF.Max( _flightCoreData.Projectile.SplashInnerRadius, _flightCoreData.Projectile.SplashRadius > 0f ? _flightCoreData.Projectile.SplashRadius : 150f ),
			DoomFatality = true,
			Behavior = Titanfall2ProjectileBehavior.HomingTitan
		};
		var projectile = Titanfall2Projectile.Launch( Scene, new Ray( origin, launchDir ), settings,
			_flightCoreData.Damage, _flightCoreData.TitanDamage, _attacker, Actor.GameObject, Actor.GameObject );
		if ( !projectile.IsValid() ) return;
		projectile.IsCoreProjectile = true;
		projectile.DesignateHomingPoint( targetPoint );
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
			Speed = 2000f,
			GravityScale = 0f,
			Radius = 4f,
			Lifetime = 10f,
			SplashDamage = 55f,
			SplashTitanDamage = 300f,
			SplashRadius = 150f,
			SplashInnerRadius = 150f,
			DoomFatality = true,
			TrailEffect = Titanfall2TitanSkillEffects.FlightTrail,
			TrailAttachment = "exhaust",
			ImpactTable = "exp_rocket_titan_rocket_launcher",
			MountIdent = mountIdent ?? "titanfall2",
			Tint = new Color( 1f, 0.55f, 0.14f ),
			Behavior = Titanfall2ProjectileBehavior.HomingTitan
		},
		Damage: 300f,
		TitanDamage: 300f,
		Range: 6000f,
		Shots: 1,
		Interval: 1f / 12f,
		Sound: "weapon_titan_flightcore_rocket_fire_3p",
		Tracer: null );

	/// <summary>Primary attack during Sword Core (delayed sword sweep) or Flight Core (manual rocket fire).</summary>
	public bool TryPrimaryAttack( Ray aim, GameObject attacker )
	{
		if ( !HostReady || !ValidAim( aim ) ) return false;
		if ( Kit == Chassis.Northstar && IsActive )
		{
			if ( _flightRockets >= 60 || _flightRocketCooldown > 0 ) return false;
			SetAim( aim );
			_attacker = attacker.IsValid() ? attacker : Actor.GameObject;
			_flightRocketCooldown = 1f / 12f;
			LaunchFlightCoreRocket();
			_flightRockets++;
			return true;
		}
		if ( !SwordCoreActive || _swingPending || _swingCooldown > 0 ) return false;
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
		// Retail melee_titan_sword (super_charged): 325u reach, wide cleave hitting all visible hostile actors in the arc.
		var hits = Titanfall2CollisionQueries.RunAll( Scene.Trace.Ray( Eye, Eye + _swingDirection * 325f ).Radius( 48f )
			.UseHitboxes().UseHitPosition().IgnoreGameObjectHierarchy( Actor.GameObject ).WithoutTags( "trigger", "projectile" ), Titanfall2TraceMask.ShotHull );
		var hitVictims = new HashSet<GameObject>();
		var impactShown = false;
		foreach ( var hit in hits.OrderBy( h => h.HitPosition.Distance( Eye ) ) )
		{
			if ( !hit.Hit || hit.StartedSolid || !hit.GameObject.IsValid() ) continue;
			var npc = hit.GameObject.GetComponentInParent<Titanfall2Npc>();
			var player = hit.GameObject.GetComponentInParent<PlayerController>();
			var root = npc?.GameObject ?? player?.GameObject ?? hit.GameObject;
			if ( root == Actor.GameObject || !hitVictims.Add( root ) ) continue;
			var damageable = root.GetComponentInParent<Component.IDamageable>();
			if ( damageable is null )
			{
				if ( !impactShown )
				{
					PlayImpact( new BaseCombatWeapon.ShotEffect( hit.HitPosition, true, hit.Normal, hit.GameObject, hit.Surface ), "titan_sword" );
					impactShown = true;
				}
				break;
			}
			if ( !IsHostileObject( root ) ) continue;
			var wasDead = npc is { Dead: true };
			var tags = new TagSet(); tags.Add( "melee" ); tags.Add( "titan-core" );
			Titanfall2HostDamage.ShootBullet( hit, 2200, 100, _swingAttacker, Actor.GameObject, tags );
			// Retail mp_titancore_shift_core.nut:31-45: Highlander extends Sword Core by +8s per Titan kill.
			if ( !wasDead && npc is { IsTitan: true, Dead: true }
				&& Actor.GetComponent<Titanfall2TitanKit>() is { HasHighlander: true } )
				ActiveRemaining += 8f;
			if ( npc is { IsTitan: true } )
				npc.ApplyTitanKnockback( _swingDirection * 100f + Vector3.Up * 60f );
			if ( !impactShown )
			{
				PlayImpact( new BaseCombatWeapon.ShotEffect( hit.HitPosition, true, hit.Normal, hit.GameObject, hit.Surface ), "titan_sword" );
				impactShown = true;
			}
		}
	}

	void PulseLaser()
	{
		var direction = _aim.Forward.IsFinite && _aim.Forward.LengthSquared > 0.25f ? _aim.Forward.Normal : Actor.WorldRotation.Forward;
		var hit = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( Eye, Eye + direction * 6000 ).Radius( 18 )
			.UseHitboxes().UseHitPosition().IgnoreGameObjectHierarchy( Actor.GameObject ).WithoutTags( "trigger", "projectile" ), Titanfall2TraceMask.Shot );
		var intercepted = Titanfall2TitanDefense.TryInterceptHitscan( Scene, ref hit, _attacker, Actor.GameObject,
			new Titanfall2DefenseShot( 325, 325, 0, Range: 6000, Refire: false, VortexDrain: 0.01f ) );
		BeamEnd = hit.EndPosition;
		if ( !hit.Hit || hit.StartedSolid ) return;
		Component directVictim = null;
		if ( !intercepted && IsHostileObject( hit.GameObject ) )
		{
			directVictim = hit.GameObject?.GetComponentInParent<Component.IDamageable>() as Component;
			var tags = new TagSet(); tags.Add( "bullet" ); tags.Add( "titan-core" ); tags.Add( Titanfall2TitanLifeRules.DoomFatalityTag );
			Titanfall2HostDamage.ShootBullet( hit, 325, 0, _attacker, Actor.GameObject, tags );
		}
		// Retail mp_titancore_laser_cannon.txt:107-108,151: 100u splash explosion (325 dmg), once per entity per pulse.
		if ( !intercepted )
		{
			var splashOrigin = hit.HitPosition + (hit.Normal.LengthSquared > 0.25f ? hit.Normal * 4f : -direction * 4f);
			var splashed = new HashSet<Component>();
			if ( directVictim is not null ) splashed.Add( directVictim );
			foreach ( var obj in Scene.FindInPhysics( new Sphere( splashOrigin, 100f ) ) )
			{
				if ( obj.GetComponentInParent<Component.IDamageable>() is not Component receiver || !splashed.Add( receiver ) ) continue;
				if ( !IsHostileObject( receiver.GameObject ) ) continue;
				var info = new DamageInfo( 325f, _attacker, Actor.GameObject ) { Origin = splashOrigin, Position = receiver.WorldPosition };
				info.Tags.Add( "explosion" ); info.Tags.Add( "titan-core" ); info.Tags.Add( Titanfall2TitanLifeRules.DoomFatalityTag );
				Titanfall2HostDamage.Deal( (Component.IDamageable)receiver, info );
			}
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
	public Ray AssistAim( Ray aim ) => AssistAim( aim, out _ );

	public Ray AssistAim( Ray aim, out bool locked )
	{
		locked = false;
		if ( !HostReady || !UnlimitedAmmo || !ValidAim( aim ) ) return aim;
		// Retail mp_titanweapon_predator_cannon.txt:413-446,507-518:
		// 60 deg cone (cos 60 = 0.5), strict 3000u max range, up to 6 targets, 0.5s lock-on, multi-point LOS for half-covered Titans.
		const float smartCoreMinDot = 0.5f;
		const float lockDuration = 0.5f;
		const int maxSmartTargets = 6;
		if ( _smartScan <= 0 )
		{
			const float scanInterval = 0.08f;
			_smartScan = scanInterval;
			var candidates = new List<(GameObject Obj, float Dot, Vector3 AimPoint)>();
			void Consider( GameObject obj )
			{
				if ( CanAssist( obj, aim, smartCoreMinDot, out var dot, out var aimPoint ) )
					candidates.Add( (obj, dot, aimPoint) );
			}
			foreach ( var npc in Scene.GetAllComponents<Titanfall2Npc>() ) Consider( npc.GameObject );
			if ( Actor.AttackPlayers && !Actor.Friendly )
				foreach ( var player in Scene.GetAllComponents<PlayerController>() ) Consider( player.GameObject );

			var visibleSet = new HashSet<GameObject>();
			foreach ( var c in candidates.OrderByDescending( c => c.Dot ).Take( maxSmartTargets ) )
			{
				visibleSet.Add( c.Obj );
				_smartLockTimes[c.Obj] = MathF.Min( lockDuration, _smartLockTimes.GetValueOrDefault( c.Obj ) + scanInterval );
			}
			foreach ( var stale in _smartLockTimes.Keys.Where( k => !k.IsValid() || !visibleSet.Contains( k ) ).ToArray() )
				_smartLockTimes.Remove( stale );

			var lockedTargets = candidates
				.Where( c => _smartLockTimes.TryGetValue( c.Obj, out var t ) && t >= lockDuration )
				.OrderByDescending( c => c.Dot )
				.Take( maxSmartTargets )
				.ToList();
			if ( lockedTargets.Count > 0 )
			{
				var pick = lockedTargets[_smartTargetCursor % lockedTargets.Count];
				_smartTargetCursor = (_smartTargetCursor + 1) % lockedTargets.Count;
				_smartTarget = pick.Obj;
			}
			else
			{
				_smartTarget = null;
			}
		}
		if ( _smartTarget.IsValid() && _smartLockTimes.TryGetValue( _smartTarget, out var lockTime ) && lockTime >= lockDuration
			&& CanAssist( _smartTarget, aim, smartCoreMinDot, out _, out var targetPoint ) )
		{
			locked = true;
			return new Ray( aim.Position, (targetPoint - aim.Position).Normal );
		}
		return aim;
	}

	bool CanAssist( GameObject obj, Ray aim, float minDot, out float dot, out Vector3 aimPoint )
	{
		dot = -1;
		aimPoint = Vector3.Zero;
		if ( !IsHostileObject( obj ) ) return false;
		var bounds = obj.GetBounds();
		var center = bounds.Center;
		var delta = center - aim.Position;
		// Retail strict 3000u Smart Core range cap.
		if ( delta.LengthSquared < 1 || delta.Length > 3000f ) return false;
		dot = Vector3.Dot( aim.Forward.Normal, delta.Normal );
		if ( dot < minDot ) return false;

		// Check center first, then multi-point probes (head/left/right/lower) so half-covered Titans still lock.
		var ext = bounds.Extents;
		var right = Vector3.Cross( delta.Normal, Vector3.Up );
		right = right.LengthSquared > 0.01f ? right.Normal : Vector3.Right;
		Vector3[] probes =
		[
			center,
			center + Vector3.Up * (ext.z * 0.65f),
			center - Vector3.Up * (ext.z * 0.45f),
			center + right * (ext.x * 0.65f),
			center - right * (ext.x * 0.65f)
		];
		foreach ( var probe in probes )
		{
			var trace = Titanfall2CollisionQueries.Run(
				Scene.Trace.Ray( aim.Position, probe )
					.IgnoreGameObjectHierarchy( Actor.GameObject )
					.WithoutTags( "trigger", "projectile" ),
				Titanfall2TraceMask.Shot );
			if ( !trace.StartedSolid && (!trace.Hit || trace.GameObject == obj || obj.IsDescendant( trace.GameObject )) )
			{
				aimPoint = probe;
				return true;
			}
		}
		return false;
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
				// The cockpit excludes the actor hierarchy, not the world-space beam.
				_beamVisual = new GameObject( Scene, false, "TF2 Laser Core" );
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
		if ( Actor.Seat is { IsValid: true, LocalPilot: { ThirdPerson: false } pilot, CockpitView: { IsValid: true } cockpit }
			&& cockpit.TryGetFirstPersonOffhandMuzzle( pilot.EyeTransform, out var fpOrigin, out _ ) )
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
		var wall = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( WorldPosition + Vector3.Up * 64, end + Vector3.Up * 64 ).Radius( 8 )
			.IgnoreGameObjectHierarchy( Actor.GameObject ).WithoutTags( "trigger", "projectile", "npc", "player" ), Titanfall2TraceMask.Grenade );
		var ground = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( end + Vector3.Up * 80, end - Vector3.Up * 260 )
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
		// Retail mp_titancore_flame_wave.nut:154: Flame Core destroys enemy Gun Shields and Particle Walls in its path.
		Titanfall2TitanDefense.DamageGunShieldsInBlast( Scene, WorldPosition, 180f, 4500f, _attacker, Actor.GameObject );
		// Retail mp_titancore_flame_wave.nut:10,221-226: 180u ground radius, 110u height cap (hovering Northstars/high Pilots clear it), DF_DOOM_FATALITY.
		foreach ( var obj in Scene.FindInPhysics( new Sphere( WorldPosition, 180f ) ) )
		{
			if ( obj.GetComponentInParent<IDamageable>() is not Component receiver || _receivers.Contains( receiver ) || receiver.GameObject == Actor.GameObject ) continue;
			var npc = receiver.GameObject.GetComponentInParent<Titanfall2Npc>();
			if ( npc.IsValid() && (npc.Dead || !Actor.IsHostileToFaction( npc.Faction )) ) continue;
			if ( receiver.GameObject.GetComponentInParent<PlayerController>() is not null && (!Actor.AttackPlayers || Actor.Friendly) ) continue;
			var point = receiver.GameObject.GetBounds().Center;
			var originDeltaZ = receiver.WorldPosition.z - ground.EndPosition.z;
			var centerDeltaZ = point.z - ground.EndPosition.z;
			if ( originDeltaZ > 110f && centerDeltaZ > 110f ) continue;
			var cover = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( WorldPosition + Vector3.Up * 48, point )
				.IgnoreGameObjectHierarchy( Actor.GameObject ).WithoutTags( "trigger", "projectile" ), Titanfall2TraceMask.Grenade );
			if ( cover.StartedSolid || cover.Hit && cover.GameObject?.GetComponentInParent<IDamageable>() != receiver ) continue;
			_receivers.Add( receiver );
			var damage = new DamageInfo( npc is { IsTitan: true } ? 4500 : 300, _attacker, Actor.GameObject ) { Origin = WorldPosition, Position = point };
			damage.Tags.Add( "burn" ); damage.Tags.Add( "explosion" ); damage.Tags.Add( "titan-core" ); damage.Tags.Add( Titanfall2TitanLifeRules.DoomFatalityTag );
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
