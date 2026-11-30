using Chassis = Titanfall2TitanKit.Chassis;

internal enum Titanfall2TitanOffhandKind
{
	None,
	IonVortex,
	ScorchThermalShield,
	RoninSwordBlock,
	IonLaserCore,
	ScorchFlameCore,
	ToneSalvoCore,
	NorthstarFlightCore,
	MonarchRocketSalvo,
	MonarchEnergySiphon,
	IonLaserShot,
	ToneTrackerRockets,
	ToneSonarPulse,
	ScorchFirewall,
	NorthstarClusterMissile,
	NorthstarTetherTrap,
	TitanPunch,
	RoninSwordMelee
}

/// <summary>
/// Declarative retail first-person offhand viewmodel profile for Titan abilities,
/// defenses, cores, and melee, derived from retail scripts/weapons/mp_titan*.txt and melee_titan_*.txt.
/// </summary>
internal sealed record Titanfall2TitanOffhandProfile(
	Titanfall2TitanOffhandKind Kind,
	string ViewModelPath,
	bool HolsterPrimary,
	bool AttachChassisArms,
	string[] DrawClips,
	string[] ActiveClips,
	string[] FireClips,
	string[] HolsterClips,
	string PrimaryAttachment,
	string SecondaryAttachment = null,
	string[] ChargeAttachments = null,
	string SustainedEffectFp = null,
	string BurstEffectFp = null,
	bool SustainedUsesChargeColor = false,
	bool ContinuousHold = false,
	bool CycleFireClips = false );

internal static class Titanfall2TitanOffhandCatalog
{
	internal const string ParticleWallEffect = "P_xo_shield_wall";

	static readonly Dictionary<Titanfall2TitanOffhandKind, Titanfall2TitanOffhandProfile> Profiles = new()
	{
		[Titanfall2TitanOffhandKind.IonVortex] = new(
			Titanfall2TitanOffhandKind.IonVortex,
			"models/weapons/titan_vortex_blocker/atpov_vortexblocker.mdl",
			HolsterPrimary: false,
			AttachChassisArms: true,
			// idle_seq/charge_seq/attack_seq in atpov_vortexblocker.mdl are STUDIO_DELTA (0x15/0x16)
			// and draw_seq lowers the hand; use the non-delta pullout/hold/release sequences.
			DrawClips: ["toss_prep_pullout_seq", "reload_seq", "vortex_start_seq"],
			ActiveClips: ["sprint_seq", "ads_in_seq", "vortex_idle_seq"],
			FireClips: ["melee_seq", "holster_seq", "vortex_throw_seq"],
			HolsterClips: ["holster_seq", "vortex_end_seq"],
			PrimaryAttachment: "vortex_center",
			SustainedEffectFp: "wpn_vortex_chargingCP_titan_FP",
			BurstEffectFp: "wpn_muzzleflash_vortex_titan_CP_FP",
			SustainedUsesChargeColor: true,
			ContinuousHold: true ),

		[Titanfall2TitanOffhandKind.ScorchThermalShield] = new(
			Titanfall2TitanOffhandKind.ScorchThermalShield,
			"models/weapons/titan_vortex_blocker/atpov_vortexblocker_scorch.mdl",
			HolsterPrimary: false,
			AttachChassisArms: true,
			DrawClips: ["toss_prep_pullout_seq", "reload_seq", "vortex_start_seq"],
			ActiveClips: ["sprint_seq", "ads_in_seq", "vortex_idle_seq"],
			FireClips: ["melee_seq", "holster_seq"],
			HolsterClips: ["holster_seq", "vortex_end_seq"],
			PrimaryAttachment: "muzzle_flash",
			SustainedEffectFp: "P_wpn_HeatShield_FP",
			SustainedUsesChargeColor: false,
			ContinuousHold: true ),

		[Titanfall2TitanOffhandKind.RoninSwordBlock] = new(
			Titanfall2TitanOffhandKind.RoninSwordBlock,
			"models/weapons/titan_sword/atpov_titan_sword_block.mdl",
			HolsterPrimary: true,
			AttachChassisArms: true,
			DrawClips: ["draw_seq"],
			ActiveClips: ["idle_seq", "idle_seq_autoplay"],
			FireClips: ["attack_seq"],
			HolsterClips: ["holster_seq"],
			PrimaryAttachment: "sword_edge",
			ContinuousHold: true ),

		[Titanfall2TitanOffhandKind.IonLaserCore] = new(
			Titanfall2TitanOffhandKind.IonLaserCore,
			"models/weapons/empty_handed/atpov_laser_cannon.mdl",
			HolsterPrimary: true,
			AttachChassisArms: true,
			DrawClips: ["draw_seq", "charge_seq"],
			ActiveClips: ["attack_seq", "idle_seq", "charge_seq"],
			FireClips: ["attack_seq"],
			HolsterClips: ["holster_seq"],
			PrimaryAttachment: "muzzle_flash",
			ChargeAttachments: ["muzzle_flash", "laser_canon_1", "laser_canon_2", "laser_canon_3", "laser_canon_4"],
			SustainedEffectFp: "P_wpn_lasercannon_aim",
			BurstEffectFp: "P_handlaser_charge",
			ContinuousHold: true ),

		[Titanfall2TitanOffhandKind.ScorchFlameCore] = new(
			Titanfall2TitanOffhandKind.ScorchFlameCore,
			"models/weapons/empty_handed/atpov_emptyhand_flamewave.mdl",
			HolsterPrimary: false,
			AttachChassisArms: true,
			DrawClips: ["draw_seq"],
			ActiveClips: ["attack_seq", "idle_seq"],
			FireClips: ["attack_seq"],
			HolsterClips: ["holster_seq"],
			PrimaryAttachment: "muzzle_flash",
			ContinuousHold: true ),

		[Titanfall2TitanOffhandKind.ToneSalvoCore] = new(
			Titanfall2TitanOffhandKind.ToneSalvoCore,
			"models/weapons/titan_bt_rocket_pod/atpov_titan_bt_rocket_pod_core.mdl",
			HolsterPrimary: true,
			AttachChassisArms: false,
			DrawClips: ["draw_seq"],
			ActiveClips: ["idle_seq", "attack_seq"],
			FireClips: ["attack_seq"],
			HolsterClips: ["holster_seq"],
			PrimaryAttachment: "muzzle_flash",
			SecondaryAttachment: "muzzle_flash_r",
			BurstEffectFp: "wpn_mflash_xo_rocket_shoulder_FP",
			ContinuousHold: true ),

		[Titanfall2TitanOffhandKind.NorthstarFlightCore] = new(
			Titanfall2TitanOffhandKind.NorthstarFlightCore,
			"models/weapons/titan_raptor_rocket_pod/atpov_titan_raptor_rocket_pod_core.mdl",
			HolsterPrimary: true,
			AttachChassisArms: false,
			DrawClips: ["draw_seq"],
			ActiveClips: ["idle_seq", "attack_seq"],
			FireClips: ["attack_seq"],
			HolsterClips: ["holster_seq"],
			PrimaryAttachment: "muzzle_flash_2",
			SecondaryAttachment: "muzzle_flash",
			BurstEffectFp: "wpn_mflash_xo_rocket_shoulder_FP",
			ContinuousHold: true ),

		[Titanfall2TitanOffhandKind.MonarchRocketSalvo] = new(
			Titanfall2TitanOffhandKind.MonarchRocketSalvo,
			"models/weapons/titan_bt_rocket_pod/atpov_titan_bt_rocket_pod_right.mdl",
			HolsterPrimary: false,
			AttachChassisArms: false,
			DrawClips: ["draw_seq"],
			ActiveClips: ["attack_seq", "idle_seq"],
			FireClips: ["attack_seq"],
			HolsterClips: ["holster_seq"],
			PrimaryAttachment: "muzzle_flash",
			BurstEffectFp: "wpn_mflash_xo_rocket_shoulder_FP" ),

		[Titanfall2TitanOffhandKind.MonarchEnergySiphon] = new(
			Titanfall2TitanOffhandKind.MonarchEnergySiphon,
			"models/weapons/titan_bt_rocket_pod/atpov_titan_bt_laser_pod.mdl",
			HolsterPrimary: false,
			AttachChassisArms: false,
			DrawClips: ["draw_seq"],
			ActiveClips: ["charge_seq", "idle_seq"],
			FireClips: ["attack_seq"],
			HolsterClips: ["holster_seq"],
			PrimaryAttachment: "muzzle_flash",
			SustainedEffectFp: "P_wpn_monarch_charge_v1",
			BurstEffectFp: "P_wpn_monarch_mflash_v1" ),

		[Titanfall2TitanOffhandKind.IonLaserShot] = new(
			Titanfall2TitanOffhandKind.IonLaserShot,
			"models/weapons/titan_bt_rocket_pod/atpov_titan_bt_laser_pod.mdl",
			HolsterPrimary: false,
			AttachChassisArms: false,
			DrawClips: ["draw_seq"],
			ActiveClips: ["charge_seq", "idle_seq"],
			FireClips: ["attack_seq"],
			HolsterClips: ["holster_seq"],
			PrimaryAttachment: "muzzle_flash",
			SustainedEffectFp: "P_handlaser_charge",
			BurstEffectFp: "P_handlaser_charge" ),

		[Titanfall2TitanOffhandKind.ToneTrackerRockets] = new(
			Titanfall2TitanOffhandKind.ToneTrackerRockets,
			"models/weapons/titan_bt_rocket_pod/atpov_titan_bt_rocket_pod_right.mdl",
			HolsterPrimary: false,
			AttachChassisArms: false,
			DrawClips: ["draw_seq"],
			ActiveClips: ["attack_seq", "idle_seq"],
			FireClips: ["attack_seq"],
			HolsterClips: ["holster_seq"],
			PrimaryAttachment: "muzzle_flash",
			BurstEffectFp: "P_wpn_muzzleflash_smr_FP" ),

		[Titanfall2TitanOffhandKind.ToneSonarPulse] = new(
			Titanfall2TitanOffhandKind.ToneSonarPulse,
			"models/weapons/titan_bt_rocket_pod/atpov_titan_bt_rocket_pod.mdl",
			HolsterPrimary: false,
			AttachChassisArms: false,
			DrawClips: ["draw_seq"],
			ActiveClips: ["attack_seq", "idle_seq"],
			FireClips: ["attack_seq"],
			HolsterClips: ["holster_seq"],
			PrimaryAttachment: "muzzle_flash",
			BurstEffectFp: "P_wpn_muzzleflash_smr_FP" ),

		[Titanfall2TitanOffhandKind.ScorchFirewall] = new(
			Titanfall2TitanOffhandKind.ScorchFirewall,
			"models/weapons/empty_handed/atpov_emptyhand_flamewall.mdl",
			HolsterPrimary: false,
			AttachChassisArms: true,
			DrawClips: ["draw_seq"],
			ActiveClips: ["attack_seq", "idle_seq"],
			FireClips: ["attack_seq"],
			HolsterClips: ["holster_seq"],
			PrimaryAttachment: "muzzle_flash" ),

		[Titanfall2TitanOffhandKind.NorthstarClusterMissile] = new(
			Titanfall2TitanOffhandKind.NorthstarClusterMissile,
			"models/weapons/titan_raptor_rocket_pod/atpov_titan_raptor_rocket_pod_right.mdl",
			HolsterPrimary: false,
			AttachChassisArms: false,
			DrawClips: ["draw_seq"],
			ActiveClips: ["attack_seq", "idle_seq"],
			FireClips: ["attack_seq"],
			HolsterClips: ["holster_seq"],
			PrimaryAttachment: "muzzle_flash_2",
			BurstEffectFp: "P_wpn_muzzleflash_smr_FP" ),

		[Titanfall2TitanOffhandKind.NorthstarTetherTrap] = new(
			Titanfall2TitanOffhandKind.NorthstarTetherTrap,
			"models/weapons/titan_vortex_blocker/atpov_vortexblocker.mdl",
			HolsterPrimary: false,
			AttachChassisArms: true,
			DrawClips: ["toss_prep_pullout_seq", "reload_seq"],
			ActiveClips: ["toss_seq", "sprint_seq"],
			FireClips: ["melee_seq", "toss_seq"],
			HolsterClips: ["holster_seq"],
			PrimaryAttachment: "muzzle_flash",
			BurstEffectFp: "P_wpn_muzzleflash_smr_FP" ),

		[Titanfall2TitanOffhandKind.TitanPunch] = new(
			Titanfall2TitanOffhandKind.TitanPunch,
			"models/weapons/empty_handed/atpov_emptyhand.mdl",
			HolsterPrimary: false,
			AttachChassisArms: true,
			DrawClips: [],
			ActiveClips: ["melee_seq", "melee_dash_seq"],
			FireClips: ["melee_seq", "melee_dash_seq"],
			HolsterClips: [],
			PrimaryAttachment: "FX_HAND_R",
			CycleFireClips: true ),

		[Titanfall2TitanOffhandKind.RoninSwordMelee] = new(
			Titanfall2TitanOffhandKind.RoninSwordMelee,
			"models/weapons/titan_sword/atpov_titan_sword.mdl",
			HolsterPrimary: true,
			AttachChassisArms: true,
			DrawClips: [],
			ActiveClips: ["sword_melee_seq1", "sword_melee_seq2", "sword_melee_seq3"],
			FireClips: ["sword_melee_seq1", "sword_melee_seq2", "sword_melee_seq3"],
			HolsterClips: ["holster_seq"],
			PrimaryAttachment: "sword_edge",
			CycleFireClips: true )
	};

	internal static IReadOnlyCollection<Titanfall2TitanOffhandProfile> All => Profiles.Values;

	internal static Titanfall2TitanOffhandProfile Get( Titanfall2TitanOffhandKind kind ) =>
		Profiles.GetValueOrDefault( kind );

	internal static string PickClip( IReadOnlySet<string> available, params string[] candidates )
	{
		if ( available is null || candidates is null ) return null;
		foreach ( var candidate in candidates )
		{
			if ( !string.IsNullOrEmpty( candidate ) && available.Contains( candidate ) )
				return candidate;
		}
		return null;
	}

	internal static Titanfall2TitanOffhandKind ActiveSustainedKind( Chassis kit, bool guardActive, bool roninBlocking, bool coreChargingOrActive )
	{
		if ( coreChargingOrActive )
		{
			var coreKind = kit switch
			{
				Chassis.Ion => Titanfall2TitanOffhandKind.IonLaserCore,
				Chassis.Scorch => Titanfall2TitanOffhandKind.ScorchFlameCore,
				Chassis.Tone => Titanfall2TitanOffhandKind.ToneSalvoCore,
				Chassis.Northstar => Titanfall2TitanOffhandKind.NorthstarFlightCore,
				_ => Titanfall2TitanOffhandKind.None
			};
			if ( coreKind != Titanfall2TitanOffhandKind.None ) return coreKind;
		}
		if ( !guardActive ) return Titanfall2TitanOffhandKind.None;
		return kit switch
		{
			Chassis.Ion => Titanfall2TitanOffhandKind.IonVortex,
			Chassis.Scorch => Titanfall2TitanOffhandKind.ScorchThermalShield,
			Chassis.Ronin when roninBlocking => Titanfall2TitanOffhandKind.RoninSwordBlock,
			_ => Titanfall2TitanOffhandKind.None
		};
	}

	internal static Titanfall2TitanOffhandKind OffenseBurstKind( Chassis kit ) => kit switch
	{
		Chassis.Monarch => Titanfall2TitanOffhandKind.MonarchRocketSalvo,
		Chassis.Ion => Titanfall2TitanOffhandKind.IonLaserShot,
		Chassis.Tone => Titanfall2TitanOffhandKind.ToneTrackerRockets,
		Chassis.Scorch => Titanfall2TitanOffhandKind.ScorchFirewall,
		Chassis.Northstar => Titanfall2TitanOffhandKind.NorthstarClusterMissile,
		_ => Titanfall2TitanOffhandKind.None
	};

	internal static Titanfall2TitanOffhandKind MeleeBurstKind( Chassis kit ) => kit switch
	{
		Chassis.None => Titanfall2TitanOffhandKind.None,
		Chassis.Ronin => Titanfall2TitanOffhandKind.RoninSwordMelee,
		_ => Titanfall2TitanOffhandKind.TitanPunch
	};

	internal static IEnumerable<Titanfall2WeaponPrewarmItem> Dependencies( string ident, Chassis chassis )
	{
		var kinds = chassis switch
		{
			Chassis.Monarch => new[] { Titanfall2TitanOffhandKind.MonarchRocketSalvo, Titanfall2TitanOffhandKind.MonarchEnergySiphon },
			Chassis.Ion => [Titanfall2TitanOffhandKind.IonVortex, Titanfall2TitanOffhandKind.IonLaserShot, Titanfall2TitanOffhandKind.IonLaserCore],
			Chassis.Tone => [Titanfall2TitanOffhandKind.ToneTrackerRockets, Titanfall2TitanOffhandKind.ToneSonarPulse, Titanfall2TitanOffhandKind.ToneSalvoCore],
			Chassis.Scorch => [Titanfall2TitanOffhandKind.ScorchThermalShield, Titanfall2TitanOffhandKind.ScorchFirewall, Titanfall2TitanOffhandKind.ScorchFlameCore],
			Chassis.Northstar => [Titanfall2TitanOffhandKind.NorthstarClusterMissile, Titanfall2TitanOffhandKind.NorthstarTetherTrap, Titanfall2TitanOffhandKind.NorthstarFlightCore],
			Chassis.Ronin => [Titanfall2TitanOffhandKind.RoninSwordBlock],
			_ => Array.Empty<Titanfall2TitanOffhandKind>()
		};
		var meleeKind = MeleeBurstKind( chassis );
		if ( meleeKind != Titanfall2TitanOffhandKind.None ) kinds = [.. kinds, meleeKind];
		var seenModels = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var seenParticles = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var kind in kinds )
		{
			if ( Get( kind ) is not { } profile ) continue;
			if ( seenModels.Add( profile.ViewModelPath ) )
				yield return new( Titanfall2WeaponPrewarmKind.Model, $"mount://{ident}/{profile.ViewModelPath}.vmdl" );
			if ( !string.IsNullOrEmpty( profile.SustainedEffectFp ) && seenParticles.Add( profile.SustainedEffectFp ) )
				yield return new( Titanfall2WeaponPrewarmKind.Particle, profile.SustainedEffectFp );
			if ( !string.IsNullOrEmpty( profile.BurstEffectFp ) && seenParticles.Add( profile.BurstEffectFp ) )
				yield return new( Titanfall2WeaponPrewarmKind.Particle, profile.BurstEffectFp );
		}
		if ( chassis == Chassis.Tone && seenParticles.Add( ParticleWallEffect ) )
			yield return new( Titanfall2WeaponPrewarmKind.Particle, ParticleWallEffect );
	}
}
