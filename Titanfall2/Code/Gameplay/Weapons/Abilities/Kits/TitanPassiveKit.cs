/// <summary>Retail universal Titan passive kits (sh_loadouts_common.gnut / titan_*.set).</summary>
public enum Titanfall2UniversalTitanKit
{
	None,
	Overcore,
	TurboEngine,
	CounterReady,
	StealthAutoEject,
	NuclearEject
}

/// <summary>Retail chassis-specific Titan kits.</summary>
public enum Titanfall2ChassisTitanKit
{
	None,
	IonEntangledEnergy,
	IonGrandCannon,
	ToneReinforcedParticleWall,
	TonePulseEcho,
	ScorchTemperedPlating,
	ScorchWildfireLauncher,
	LegionBulwark,
	LegionHiddenCompartment,
	NorthstarViperThrusters,
	NorthstarTwinTraps,
	RoninHighlander,
	RoninThunderstorm,
	MonarchEnergyThief
}

/// <summary>Retail Monarch Upgrade Core Tier 1/2/3 selectable branches (mp_titancore_upgrade.nut).</summary>
public enum Titanfall2MonarchTier1 { ArcRounds, MissileRacks, EnergyTransfer }
public enum Titanfall2MonarchTier2 { RearmAndReload, Maelstrom, EnergyField }
public enum Titanfall2MonarchTier3 { MultiTargetMissiles, SuperiorChassis, Xo16Accelerator }

public sealed partial class Titanfall2TitanKit
{
	[Property] public Titanfall2UniversalTitanKit UniversalKit { get; set; } = Titanfall2UniversalTitanKit.None;
	[Property] public Titanfall2ChassisTitanKit ChassisKit { get; set; } = Titanfall2ChassisTitanKit.None;
	[Property] public Titanfall2MonarchTier1 MonarchTier1 { get; set; } = Titanfall2MonarchTier1.ArcRounds;
	[Property] public Titanfall2MonarchTier2 MonarchTier2 { get; set; } = Titanfall2MonarchTier2.RearmAndReload;
	[Property] public Titanfall2MonarchTier3 MonarchTier3 { get; set; } = Titanfall2MonarchTier3.Xo16Accelerator;

	bool _passiveInitialized;

	internal bool HasOvercore => UniversalKit == Titanfall2UniversalTitanKit.Overcore;
	internal bool HasTurboEngine => UniversalKit == Titanfall2UniversalTitanKit.TurboEngine;
	internal bool HasCounterReady => UniversalKit == Titanfall2UniversalTitanKit.CounterReady;
	internal bool HasStealthAutoEject => UniversalKit == Titanfall2UniversalTitanKit.StealthAutoEject;
	internal bool HasNuclearEject => UniversalKit == Titanfall2UniversalTitanKit.NuclearEject;
	internal bool HasTemperedPlating => Kit == Chassis.Scorch && ChassisKit == Titanfall2ChassisTitanKit.ScorchTemperedPlating;
	internal bool HasViperThrusters => Kit == Chassis.Northstar && ChassisKit == Titanfall2ChassisTitanKit.NorthstarViperThrusters;
	internal bool HasHighlander => Kit == Chassis.Ronin && ChassisKit == Titanfall2ChassisTitanKit.RoninHighlander;
	internal bool HasMonarchEnergyThief => Kit == Chassis.Monarch && ChassisKit is Titanfall2ChassisTitanKit.None or Titanfall2ChassisTitanKit.MonarchEnergyThief;
	internal bool HasSuperiorChassis => Kit == Chassis.Monarch && MonarchTier3 == Titanfall2MonarchTier3.SuperiorChassis
		&& Actor.IsValid() && Actor.GetComponent<Titanfall2TitanCore>() is { UpgradeLevel: >= 3 };

	void EnsurePassiveKitInitialized()
	{
		if ( _passiveInitialized || !Networking.IsHost || IsProxy ) return;
		_passiveInitialized = true;
		if ( HasCounterReady ) GrantSmokeCharge();
		if ( HasOvercore ) Actor?.GetComponent<Titanfall2TitanCore>()?.ApplyOvercoreFloor();
	}
}
