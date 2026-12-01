using Chassis = Titanfall2TitanKit.Chassis;

/// <summary>Authored PCF and Miles names for local Titan skill presentation.</summary>
internal static class Titanfall2TitanSkillEffects
{
	internal const string ArcWave = "P_arcwave_exp";
	internal const string ArcTravel = "arcwave_tail_3p";
	internal const string Phase = "P_phase_shift_main_XO";
	internal const string Firewall = "P_wpn_meteor_wall";
	internal const string FirewallTravel = "flamewall_flame_start";
	internal const string FlameCore = "P_wpn_meteor_waveCP";
	internal const string MeteorImpact = "P_wpn_meteor_exp";
	internal const string MeteorTrail = "P_wpn_meteor_exp_trail";
	internal const string CanisterVent = "P_meteor_Trap_start";
	internal const string CanisterGas = "P_meteor_trap_gas";
	internal const string CanisterIgnition = "P_meteor_trap_center";
	internal const string CanisterLand = "incendiary_trap_land";
	internal const string CanisterHiss = "incendiary_trap_gas";
	internal const string CanisterGasStop = "incendiary_trap_gas_stop";
	internal const string CanisterExplosion = "incendiary_trap_explode";
	internal const string WallHit = "P_impact_xo_shield_cp";
	internal const string ClusterMuzzle = "P_wpn_muzzleflash_smr";
	internal const string FlightTrail = "P_FlightCore_trail";
	internal const float FirewallPatchSeconds = 3.5f; // Match the existing hazard, not a balance change.
	internal const float ArcSegmentSpacing = 112f;
	internal const float FlameCoreRowSpacing = 144f;
	internal const float FlameCoreLaneWidth = 128f;

	internal static string FlameCoreLaneSound( int lane ) => lane switch
	{
		< 0 => "flamewave_blast_left",
		> 0 => "flamewave_blast_right",
		_ => "flamewave_blast_middle"
	};

	internal static string PowerShotMuzzle( bool longRange, bool firstPerson = false ) => (longRange, firstPerson) switch
	{
		(true, true) => "P_muzzleflash_predator_PS_FP_ALT",
		(false, true) => "P_muzzleflash_predator_PS_FP",
		(true, false) => "P_muzzleflash_predator_PS_ALT",
		(false, false) => "P_muzzleflash_predator_PS"
	};

	internal static IEnumerable<Titanfall2WeaponPrewarmItem> Dependencies( Chassis chassis )
	{
		string[] particles = chassis switch
		{
			Chassis.Scorch => [Firewall, FlameCore, MeteorImpact, MeteorTrail, CanisterVent, CanisterGas, CanisterIgnition],
			Chassis.Ronin => [ArcWave, Phase],
			Chassis.Legion => [PowerShotMuzzle( false ), PowerShotMuzzle( true ),
				PowerShotMuzzle( false, firstPerson: true ), PowerShotMuzzle( true, firstPerson: true )],
			Chassis.Northstar => [ClusterMuzzle, FlightTrail],
			Chassis.Tone => [WallHit],
			_ => []
		};
		foreach ( var name in particles ) yield return new( Titanfall2WeaponPrewarmKind.Particle, name );

		string[] events = chassis switch
		{
			Chassis.Scorch => [FirewallTravel, FlameCoreLaneSound( -1 ), FlameCoreLaneSound( 0 ), FlameCoreLaneSound( 1 ),
				CanisterLand, CanisterHiss, CanisterGasStop, CanisterExplosion],
			Chassis.Ronin => [ArcTravel],
			_ => []
		};
		foreach ( var name in events ) yield return new( Titanfall2WeaponPrewarmKind.Event, name, Loop: name == ArcTravel );
	}

	// Detached, time-bounded world effects: the host owns the sampled positions, but never simulates these particles.
	internal static void At( Scene scene, string mount, string effect, Vector3 origin, Rotation rotation,
		float seconds, Vector3? cp1 = null )
	{
		if ( Application.IsDedicatedServer || Application.IsHeadless || !scene.IsValid() || !origin.IsFinite
			|| (cp1 is { } point && !point.IsFinite) ) return;
		var go = new GameObject( scene, false, effect ) { WorldPosition = origin, WorldRotation = rotation };
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		if ( cp1 is { } end ) go.AddComponent<Titanfall2ParticleControlPoints>().SetControlPoint( 1, end );
		AddParticle( go, mount, effect );
		var fade = go.AddComponent<Titanfall2TimedEffectCleanup>();
		fade.StopAfterSeconds = seconds;
		fade.FadeOutSeconds = 1.5f;
		go.Enabled = true;
	}

	internal static void StopEmittersForFadeOut( GameObject root )
	{
		if ( !root.IsValid() ) return;
		foreach ( var emitter in root.GetComponentsInChildren<ParticleEmitter>( true ) )
			emitter.Enabled = false;
		// Respawn authors thermite/core PCF particles with 1-hour lifetimes (>600s)
		// expecting entity kill; clamp those so short flame tongues can fade out cleanly.
		foreach ( var effect in root.GetComponentsInChildren<ParticleEffect>( true ) )
		{
			if ( effect.Lifetime.Evaluate( 0.5f, 0.5f ) > 600f )
				effect.Lifetime = 0.001f;
		}
	}

	internal static void AddParticle( GameObject parent, string mount, string effect )
	{
		var particle = parent.AddComponent<Titanfall2PlasmaFlight>();
		particle.MountIdent = mount;
		particle.EffectName = effect;
	}
}

/// <summary>Stops particle emission at duration end and lets existing flame tongues fade out before destroying.</summary>
[Hide]
public sealed class Titanfall2TimedEffectCleanup : Component
{
	[Property] public float StopAfterSeconds { get; set; } = 3f;
	[Property] public float FadeOutSeconds { get; set; } = 1.5f;

	TimeSince _elapsed;
	bool _stopped;

	protected override void OnStart() => _elapsed = 0;

	protected override void OnUpdate()
	{
		if ( !_stopped && _elapsed >= StopAfterSeconds )
		{
			_stopped = true;
			Titanfall2TitanSkillEffects.StopEmittersForFadeOut( GameObject );
		}
		if ( _stopped && _elapsed >= StopAfterSeconds + FadeOutSeconds )
			GameObject.Destroy();
	}
}
