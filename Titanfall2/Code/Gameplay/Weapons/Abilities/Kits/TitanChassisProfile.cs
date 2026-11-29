using Chassis = Titanfall2TitanKit.Chassis;

/// <summary>
/// Unified declarative profile for a Titan chassis, replacing scattered switches across
/// TitanKit, TitanCore, TitanSeat, TitanCockpitView, TitanCockpitHud, and TitanWeaponAbilityData.
/// </summary>
internal sealed record Titanfall2TitanChassisProfile
{
	public Chassis Kit { get; init; }
	public int MaxDashCharges { get; init; } = 1;
	public float DashRechargeSeconds { get; init; } = 5f;
	public bool HoldDefense { get; init; }
	public string OffenseName { get; init; } = "Rocket Salvo";
	public string DefenseName { get; init; } = "Energy Siphon";
	public string UtilityName { get; init; } = "Tactical";
	public float UtilityCooldownSeconds { get; init; } = 12f;
	public string MeleeName { get; init; } = "Titan Melee";
	public string MeleeSwingSound { get; init; } = "atlas_melee_swing_fast";
	public string CockpitModel { get; init; }
	public string ArmsModel { get; init; }
	public string OffenseArt { get; init; }
	public string DefenseArt { get; init; }
	public string UtilityArt { get; init; }
	public string CoreArt { get; init; }
	public string OffenseScript { get; init; }
	public string DefenseScript { get; init; }
	public float OffenseFallbackSpeed { get; init; } = 2200f;
	public Titanfall2ProjectileBehavior OffenseBehavior { get; init; } = Titanfall2ProjectileBehavior.Standard;
	public string CoreName { get; init; } = "Core Unavailable";
	public bool CoreSupported { get; init; }
	public float CoreBuildSeconds { get; init; } = 150f;
	public float CoreDuration { get; init; }
	public float CoreChargeup { get; init; }
	public bool CoreBlocksPrimary { get; init; }
	public bool CoreUnlimitedAmmo { get; init; }
}

internal static class Titanfall2TitanChassisCatalog
{
	const string OverlayFile = "titans.chassis.json";
	const string LightCockpitModel = "models/weapons/arms/pov_titan_light_cockpit.mdl";
	const string MediumCockpitModel = "models/weapons/arms/pov_titan_medium_cockpit.mdl";
	const string HeavyCockpitModel = "models/weapons/arms/pov_titan_heavy_cockpit.mdl";

	static readonly Titanfall2TitanChassisProfile DefaultProfile = new();

	static readonly Dictionary<Chassis, Titanfall2TitanChassisProfile> Defaults = new()
	{
		[Chassis.Monarch] = new()
		{
			Kit = Chassis.Monarch,
			MaxDashCharges = 1,
			DashRechargeSeconds = 5f,
			OffenseName = "Rocket Salvo",
			DefenseName = "Energy Siphon",
			UtilityName = "Rearm",
			UtilityCooldownSeconds = 17f,
			MeleeSwingSound = "atlas_melee_swing_fast",
			CockpitModel = MediumCockpitModel,
			ArmsModel = "models/weapons/arms/pov_titan_medium_vanguard.mdl",
			OffenseArt = "rui/titan_loadout/ordnance/multilock_rockets",
			DefenseArt = "rui/titan_loadout/defensive/titan_defensive_energy_siphon",
			UtilityArt = "rui/titan_loadout/tactical/titan_tactical_rearm",
			CoreArt = "rui/titan_loadout/core/titan_core_vanguard",
			OffenseScript = "mp_titanweapon_salvo_rockets",
			DefenseScript = "mp_titanweapon_stun_laser",
			OffenseFallbackSpeed = 2200f,
			CoreName = "Upgrade Core",
			CoreSupported = true,
			CoreBuildSeconds = 100f,
			CoreDuration = 0.5f,
			CoreChargeup = 0f
		},
		[Chassis.Ion] = new()
		{
			Kit = Chassis.Ion,
			MaxDashCharges = 1,
			DashRechargeSeconds = 5f,
			HoldDefense = true,
			OffenseName = "Laser Shot",
			DefenseName = "Vortex Guard",
			UtilityName = "Laser Tripwire",
			UtilityCooldownSeconds = 10f,
			MeleeSwingSound = "atlas_melee_swing_fast",
			CockpitModel = MediumCockpitModel,
			ArmsModel = "models/weapons/arms/pov_titan_medium_wraith.mdl",
			OffenseArt = "rui/titan_loadout/ordnance/laser_shot",
			DefenseArt = "rui/titan_loadout/defensive/titan_defensive_vortex",
			UtilityArt = "rui/titan_loadout/tactical/titan_tactical_laser_trip",
			CoreArt = "rui/titan_loadout/core/titan_core_laser",
			OffenseScript = "mp_titanweapon_laser_lite",
			OffenseFallbackSpeed = 2200f,
			CoreName = "Laser Core",
			CoreSupported = true,
			CoreBuildSeconds = 150f,
			CoreDuration = 3.5f,
			CoreChargeup = 1.1f,
			CoreBlocksPrimary = true
		},
		[Chassis.Legion] = new()
		{
			Kit = Chassis.Legion,
			MaxDashCharges = 1,
			DashRechargeSeconds = 8f,
			OffenseName = "Power Shot",
			DefenseName = "Gun Shield",
			UtilityName = "Close-Range",
			UtilityCooldownSeconds = 1.0f,
			MeleeSwingSound = "ogre_melee_swing_fast",
			CockpitModel = HeavyCockpitModel,
			ArmsModel = "models/weapons/arms/pov_titan_heavy_deadbolt.mdl",
			OffenseArt = "rui/titan_loadout/ordnance/concussive_shot_short",
			DefenseArt = "rui/titan_loadout/defensive/titan_defensive_gun_shield",
			UtilityArt = "rui/titan_loadout/tactical/titan_tactical_ammo_swap",
			CoreArt = "rui/titan_loadout/core/titan_core_smart",
			CoreName = "Smart Core",
			CoreSupported = true,
			CoreBuildSeconds = 150f,
			CoreDuration = 12f,
			CoreChargeup = 0f,
			CoreUnlimitedAmmo = true
		},
		[Chassis.Tone] = new()
		{
			Kit = Chassis.Tone,
			MaxDashCharges = 1,
			DashRechargeSeconds = 5f,
			OffenseName = "Tracker Rockets",
			DefenseName = "Particle Guard",
			UtilityName = "Sonar Lock",
			UtilityCooldownSeconds = 14f,
			MeleeSwingSound = "atlas_melee_swing_fast",
			CockpitModel = MediumCockpitModel,
			ArmsModel = "models/weapons/arms/pov_titan_medium_ajax.mdl",
			OffenseArt = "rui/titan_loadout/ordnance/tracking_rockets",
			DefenseArt = "rui/titan_loadout/defensive/titan_defensive_particle_wall",
			UtilityArt = "rui/titan_loadout/tactical/titan_tactical_sonar_pulse",
			CoreArt = "rui/titan_loadout/core/titan_core_salvo",
			OffenseScript = "mp_titanweapon_tracker_rockets",
			OffenseFallbackSpeed = 1800f,
			OffenseBehavior = Titanfall2ProjectileBehavior.HomingTitan,
			CoreName = "Salvo Core",
			CoreSupported = true,
			CoreBuildSeconds = 150f,
			CoreDuration = 2f,
			CoreChargeup = 0.5f,
			CoreBlocksPrimary = true
		},
		[Chassis.Scorch] = new()
		{
			Kit = Chassis.Scorch,
			MaxDashCharges = 1,
			DashRechargeSeconds = 8f,
			HoldDefense = true,
			OffenseName = "Firewall",
			DefenseName = "Thermal Shield",
			UtilityName = "Incendiary Trap",
			UtilityCooldownSeconds = 10f,
			MeleeSwingSound = "ogre_melee_swing_fast",
			CockpitModel = HeavyCockpitModel,
			ArmsModel = "models/weapons/arms/pov_titan_heavy_ogre.mdl",
			OffenseArt = "rui/titan_loadout/ordnance/flame_wall",
			DefenseArt = "rui/titan_loadout/defensive/titan_defensive_heat_shield",
			UtilityArt = "rui/titan_loadout/tactical/titan_tactical_gas_canister",
			CoreArt = "rui/titan_loadout/core/titan_core_flame_wave",
			CoreName = "Flame Core",
			CoreSupported = true,
			CoreBuildSeconds = 150f,
			CoreDuration = 0.5f,
			CoreChargeup = 0.75f,
			CoreBlocksPrimary = true
		},
		[Chassis.Northstar] = new()
		{
			Kit = Chassis.Northstar,
			MaxDashCharges = 2,
			DashRechargeSeconds = 5f,
			OffenseName = "Cluster Missile",
			DefenseName = "Tether Trap",
			UtilityName = "VTOL Hover",
			UtilityCooldownSeconds = 10f,
			MeleeSwingSound = "stryder_melee_swing_fast",
			CockpitModel = LightCockpitModel,
			ArmsModel = "models/weapons/arms/pov_titan_light_raptor.mdl",
			OffenseArt = "rui/titan_loadout/ordnance/cluster_missile",
			DefenseArt = "rui/titan_loadout/ordnance/tether",
			UtilityArt = "rui/titan_loadout/tactical/titan_tactical_hover",
			CoreArt = "rui/titan_loadout/core/titan_core_flight",
			OffenseScript = "mp_titanweapon_dumbfire_rockets",
			OffenseFallbackSpeed = 3500f,
			OffenseBehavior = Titanfall2ProjectileBehavior.ClusterBurst,
			CoreName = "Flight Core",
			CoreSupported = true,
			CoreBuildSeconds = 150f,
			CoreDuration = 6f,
			CoreChargeup = 0.4f,
			CoreBlocksPrimary = true
		},
		[Chassis.Ronin] = new()
		{
			Kit = Chassis.Ronin,
			MaxDashCharges = 2,
			DashRechargeSeconds = 5f,
			HoldDefense = true,
			OffenseName = "Arc Wave",
			DefenseName = "Sword Block",
			UtilityName = "Phase Dash",
			UtilityCooldownSeconds = 12.5f,
			MeleeName = "Broad Sword",
			MeleeSwingSound = "stryder_melee_swing_fast",
			CockpitModel = LightCockpitModel,
			ArmsModel = "models/weapons/arms/pov_titan_light_locust.mdl",
			OffenseArt = "rui/titan_loadout/ordnance/arc_wave",
			DefenseArt = "rui/titan_loadout/defensive/titan_defensive_sword_block",
			UtilityArt = "rui/titan_loadout/tactical/titan_tactical_phase_dash",
			CoreArt = "rui/titan_loadout/core/titan_core_sword",
			CoreName = "Sword Core",
			CoreSupported = true,
			CoreBuildSeconds = 120f,
			CoreDuration = 12f,
			CoreChargeup = 0.75f,
			CoreBlocksPrimary = true
		}
	};

	static Dictionary<Chassis, Titanfall2TitanChassisProfile> _active = Defaults;

	internal static void Reload( Titanfall2ContentSnapshot snapshot )
	{
		if ( !Titanfall2RetailScriptReader.TryReadJsonOverlay<List<Titanfall2TitanChassisProfile>>( snapshot, OverlayFile, out var entries ) || entries.Count == 0 )
		{
			_active = Defaults;
			return;
		}
		var merged = new Dictionary<Chassis, Titanfall2TitanChassisProfile>( Defaults );
		foreach ( var entry in entries )
		{
			if ( entry is null || entry.Kit == Chassis.None ) continue;
			merged[entry.Kit] = Defaults.TryGetValue( entry.Kit, out var baseline ) ? MergeWithDefault( baseline, entry ) : entry;
		}
		_active = merged;
	}

	static Titanfall2TitanChassisProfile MergeWithDefault( Titanfall2TitanChassisProfile baseline, Titanfall2TitanChassisProfile overlay ) =>
		overlay with
		{
			DashRechargeSeconds = overlay.DashRechargeSeconds > 0f && overlay.DashRechargeSeconds != DefaultProfile.DashRechargeSeconds
				? overlay.DashRechargeSeconds : baseline.DashRechargeSeconds,
			HoldDefense = overlay.HoldDefense || baseline.HoldDefense,
			UtilityName = overlay.UtilityName != DefaultProfile.UtilityName && !string.IsNullOrWhiteSpace( overlay.UtilityName )
				? overlay.UtilityName : baseline.UtilityName,
			UtilityCooldownSeconds = overlay.UtilityCooldownSeconds > 0f && overlay.UtilityCooldownSeconds != DefaultProfile.UtilityCooldownSeconds
				? overlay.UtilityCooldownSeconds : baseline.UtilityCooldownSeconds,
			MeleeSwingSound = overlay.MeleeSwingSound != DefaultProfile.MeleeSwingSound && !string.IsNullOrWhiteSpace( overlay.MeleeSwingSound )
				? overlay.MeleeSwingSound : baseline.MeleeSwingSound,
			CockpitModel = overlay.CockpitModel ?? baseline.CockpitModel,
			ArmsModel = overlay.ArmsModel ?? baseline.ArmsModel,
			OffenseArt = overlay.OffenseArt ?? baseline.OffenseArt,
			DefenseArt = overlay.DefenseArt ?? baseline.DefenseArt,
			UtilityArt = overlay.UtilityArt ?? baseline.UtilityArt,
			CoreArt = overlay.CoreArt ?? baseline.CoreArt,
			OffenseScript = overlay.OffenseScript ?? baseline.OffenseScript,
			DefenseScript = overlay.DefenseScript ?? baseline.DefenseScript
		};

	internal static void Reset() => _active = Defaults;

	internal static Titanfall2TitanChassisProfile Get( Chassis kit ) =>
		_active.TryGetValue( kit, out var profile ) ? profile : DefaultProfile;
}
