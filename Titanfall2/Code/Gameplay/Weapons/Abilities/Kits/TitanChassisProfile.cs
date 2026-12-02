using Chassis = Titanfall2TitanKit.Chassis;

/// <summary>
/// Unified declarative profile for a Titan chassis, replacing scattered switches across
/// TitanKit, TitanCore, TitanSeat, TitanCockpitView, TitanCockpitHud, and TitanWeaponAbilityData.
/// </summary>
internal sealed record Titanfall2TitanChassisProfile
{
	public Chassis Kit { get; init; }
	public int MaxDashCharges { get; init; } = 1;
	public float DashRechargeSeconds { get; init; } = 6f;
	public bool HoldDefense { get; init; }
	public string OffenseName { get; init; } = "Rocket Salvo";
	public float OffenseCooldownSeconds { get; init; } = 12f;
	public string DefenseName { get; init; } = "Energy Siphon";
	public float DefenseCooldownSeconds { get; init; } = 16f;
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
			DashRechargeSeconds = 6f,
			OffenseName = "Rocket Salvo",
			OffenseCooldownSeconds = 7f,
			DefenseName = "Energy Siphon",
			DefenseCooldownSeconds = 13f,
			UtilityName = "Rearm",
			UtilityCooldownSeconds = 17.65f,
			MeleeSwingSound = "tone_melee_1p",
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
			DashRechargeSeconds = 6f,
			HoldDefense = true,
			OffenseName = "Laser Shot",
			OffenseCooldownSeconds = 0.5f,
			DefenseName = "Vortex Shield",
			DefenseCooldownSeconds = 1f,
			UtilityName = "Laser Tripwire",
			UtilityCooldownSeconds = 10f,
			MeleeSwingSound = "tone_melee_1p",
			CockpitModel = MediumCockpitModel,
			ArmsModel = "models/weapons/arms/pov_titan_medium_ajax.mdl",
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
			DashRechargeSeconds = 10f,
			OffenseName = "Power Shot",
			OffenseCooldownSeconds = 9f,
			DefenseName = "Gun Shield",
			DefenseCooldownSeconds = 8f,
			UtilityName = "Close-Range",
			UtilityCooldownSeconds = 2f,
			MeleeSwingSound = "scorch_melee",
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
			DashRechargeSeconds = 6f,
			OffenseName = "Tracker Rockets",
			OffenseCooldownSeconds = 1.1f,
			DefenseName = "Particle Wall",
			DefenseCooldownSeconds = 14f,
			UtilityName = "Sonar Lock",
			UtilityCooldownSeconds = 15f,
			MeleeSwingSound = "tone_melee_1p",
			CockpitModel = MediumCockpitModel,
			ArmsModel = "models/weapons/arms/pov_titan_medium_wraith.mdl",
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
			DashRechargeSeconds = 10f,
			HoldDefense = true,
			OffenseName = "Firewall",
			OffenseCooldownSeconds = 11f,
			DefenseName = "Thermal Shield",
			DefenseCooldownSeconds = 1f,
			UtilityName = "Incendiary Trap",
			UtilityCooldownSeconds = 15f,
			MeleeSwingSound = "scorch_melee",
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
			CoreChargeup = 0.85f,
			CoreBlocksPrimary = true
		},
		[Chassis.Northstar] = new()
		{
			Kit = Chassis.Northstar,
			MaxDashCharges = 2,
			DashRechargeSeconds = 5f,
			OffenseName = "Cluster Missile",
			OffenseCooldownSeconds = 10f,
			DefenseName = "Tether Trap",
			DefenseCooldownSeconds = 20.1f,
			UtilityName = "VTOL Hover",
			UtilityCooldownSeconds = 12.75f,
			MeleeSwingSound = "ronin_melee",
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
			CoreChargeup = 1.0f,
			CoreBlocksPrimary = true
		},
		[Chassis.Ronin] = new()
		{
			Kit = Chassis.Ronin,
			MaxDashCharges = 2,
			DashRechargeSeconds = 5f,
			HoldDefense = true,
			OffenseName = "Arc Wave",
			OffenseCooldownSeconds = 11f,
			DefenseName = "Sword Block",
			DefenseCooldownSeconds = 1f,
			UtilityName = "Phase Dash",
			UtilityCooldownSeconds = 13.5f,
			MeleeName = "Broad Sword",
			MeleeSwingSound = "ronin_sword_melee_1p",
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
		if ( !Titanfall2RetailScriptReader.TryReadJsonOverlay<List<ChassisPatch>>( snapshot, OverlayFile, out var entries ) || entries.Count == 0 )
		{
			_active = Defaults;
			return;
		}
		var merged = new Dictionary<Chassis, Titanfall2TitanChassisProfile>( Defaults );
		foreach ( var entry in entries )
		{
			if ( entry is null || entry.Kit == Chassis.None ) continue;
			merged[entry.Kit] = entry.ApplyTo( Defaults.GetValueOrDefault( entry.Kit, DefaultProfile ) );
		}
		_active = merged;
	}

	sealed record ChassisPatch(
		Chassis Kit, int? MaxDashCharges, float? DashRechargeSeconds, bool? HoldDefense,
		string OffenseName, float? OffenseCooldownSeconds, string DefenseName, float? DefenseCooldownSeconds,
		string UtilityName, float? UtilityCooldownSeconds, string MeleeName, string MeleeSwingSound,
		string CockpitModel, string ArmsModel, string OffenseArt, string DefenseArt, string UtilityArt,
		string CoreArt, string OffenseScript, string DefenseScript, float? OffenseFallbackSpeed,
		Titanfall2ProjectileBehavior? OffenseBehavior, string CoreName, bool? CoreSupported,
		float? CoreBuildSeconds, float? CoreDuration, float? CoreChargeup, bool? CoreBlocksPrimary, bool? CoreUnlimitedAmmo )
	{
		internal Titanfall2TitanChassisProfile ApplyTo( Titanfall2TitanChassisProfile baseline ) => baseline with
		{
			Kit = Kit,
			MaxDashCharges = MaxDashCharges ?? baseline.MaxDashCharges,
			DashRechargeSeconds = PositiveOrBaseline( DashRechargeSeconds, baseline.DashRechargeSeconds ),
			HoldDefense = HoldDefense ?? baseline.HoldDefense,
			OffenseName = OffenseName ?? baseline.OffenseName,
			OffenseCooldownSeconds = PositiveOrBaseline( OffenseCooldownSeconds, baseline.OffenseCooldownSeconds ),
			DefenseName = DefenseName ?? baseline.DefenseName,
			DefenseCooldownSeconds = PositiveOrBaseline( DefenseCooldownSeconds, baseline.DefenseCooldownSeconds ),
			UtilityName = string.IsNullOrWhiteSpace( UtilityName ) ? baseline.UtilityName : UtilityName,
			UtilityCooldownSeconds = PositiveOrBaseline( UtilityCooldownSeconds, baseline.UtilityCooldownSeconds ),
			MeleeName = MeleeName ?? baseline.MeleeName,
			MeleeSwingSound = string.IsNullOrWhiteSpace( MeleeSwingSound ) ? baseline.MeleeSwingSound : MeleeSwingSound,
			CockpitModel = CockpitModel ?? baseline.CockpitModel,
			ArmsModel = ArmsModel ?? baseline.ArmsModel,
			OffenseArt = OffenseArt ?? baseline.OffenseArt,
			DefenseArt = DefenseArt ?? baseline.DefenseArt,
			UtilityArt = UtilityArt ?? baseline.UtilityArt,
			CoreArt = CoreArt ?? baseline.CoreArt,
			OffenseScript = OffenseScript ?? baseline.OffenseScript,
			DefenseScript = DefenseScript ?? baseline.DefenseScript,
			OffenseFallbackSpeed = OffenseFallbackSpeed ?? baseline.OffenseFallbackSpeed,
			OffenseBehavior = OffenseBehavior ?? baseline.OffenseBehavior,
			CoreName = CoreName ?? baseline.CoreName,
			CoreSupported = CoreSupported ?? baseline.CoreSupported,
			CoreBuildSeconds = CoreBuildSeconds ?? baseline.CoreBuildSeconds,
			CoreDuration = CoreDuration ?? baseline.CoreDuration,
			CoreChargeup = CoreChargeup ?? baseline.CoreChargeup,
			CoreBlocksPrimary = CoreBlocksPrimary ?? baseline.CoreBlocksPrimary,
			CoreUnlimitedAmmo = CoreUnlimitedAmmo ?? baseline.CoreUnlimitedAmmo
		};

		static float PositiveOrBaseline( float? value, float baseline ) => value is > 0f ? value.Value : baseline;
	}

	internal static void Reset() => _active = Defaults;

	internal static Titanfall2TitanChassisProfile Get( Chassis kit ) =>
		_active.TryGetValue( kit, out var profile ) ? profile : DefaultProfile;
}
