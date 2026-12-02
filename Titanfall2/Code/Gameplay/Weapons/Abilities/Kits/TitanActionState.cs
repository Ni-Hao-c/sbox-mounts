using Chassis = Titanfall2TitanKit.Chassis;

/// <summary>
/// Unified primary-weapon and viewmodel arbitration locks produced by active Titan offhands,
/// melee swings, sustained defenses, phase transitions, and cores across all chassis.
/// </summary>
internal readonly record struct Titanfall2TitanActionLocks(
	bool BlocksPrimaryFire,
	bool BlocksPrimaryReload,
	bool BlocksPrimaryAds,
	bool HolstersPrimaryViewModel,
	bool BlocksOffense,
	bool BlocksDefense,
	bool BlocksUtility,
	bool BlocksMelee );

/// <summary>
/// Pure deterministic arbitration rules matching retail Titanfall 2 offhand/melee/core action locks.
/// </summary>
internal static class Titanfall2TitanActionRules
{
	internal const float PunchActionSeconds = 0.72f;
	internal const float SwordMeleeActionSeconds = 0.85f;

	internal static float MeleeActionDuration( Chassis kit ) =>
		kit == Chassis.Ronin ? SwordMeleeActionSeconds : PunchActionSeconds;

	internal static Titanfall2TitanActionLocks Evaluate(
		Chassis kit,
		bool ionVortexActive,
		float ionZoomFraction,
		bool defenseVolumeActive,
		bool roninBlocking,
		bool isPhasing,
		bool roninArcWavePresenting,
		bool isLegionPowerShotCharging,
		bool isAimZoomCharging,
		bool isMonarchRearmActive,
		bool isMeleeActionActive,
		bool coreBlocksPrimary,
		bool swordCoreActive,
		bool isLegionAmmoSwapping = false,
		bool isFiniteOffhandActive = false,
		bool offhandKeepsPrimaryInHand = true,
		bool aiBlocksPrimary = false )
	{
		var blockingCore = coreBlocksPrimary && !swordCoreActive;
		var ionZoomTransition = kit == Chassis.Ion && ionZoomFraction is > 0f and < 1f;
		var ionShield = kit == Chassis.Ion && ionVortexActive;
		var scorchShield = kit == Chassis.Scorch && defenseVolumeActive;
		var legionShield = kit == Chassis.Legion && defenseVolumeActive;
		var legionSwap = kit == Chassis.Legion && isLegionAmmoSwapping;
		var roninLock = kit == Chassis.Ronin && (roninBlocking || isPhasing || roninArcWavePresenting);
		var monarchRearm = kit == Chassis.Monarch && isMonarchRearmActive;

		var blocksFire = aiBlocksPrimary || isFiniteOffhandActive || blockingCore
			|| ionShield
			|| ionZoomTransition
			|| scorchShield
			|| legionSwap
			|| roninLock
			|| isLegionPowerShotCharging
			|| isAimZoomCharging
			|| monarchRearm
			|| isMeleeActionActive;

		var blocksReload = blocksFire;

		var blocksAds = isFiniteOffhandActive || blockingCore
			|| ionShield
			|| scorchShield
			|| roninLock
			|| isAimZoomCharging
			|| monarchRearm
			|| isMeleeActionActive;

		var holstersPrimary = (isFiniteOffhandActive && !offhandKeepsPrimaryInHand) || isMeleeActionActive
			|| (kit == Chassis.Ronin && (roninBlocking || roninArcWavePresenting));

		var blocksOffense = isFiniteOffhandActive || blockingCore
			|| isPhasing
			|| ionShield
			|| scorchShield
			|| legionSwap
			|| monarchRearm
			|| isMeleeActionActive
			|| (kit == Chassis.Ronin && (roninBlocking || roninArcWavePresenting));

		// Retail Ronin tech: Sword Block remains usable during Phase Dash and Sword Core.
		var blocksDefense = isFiniteOffhandActive || blockingCore
			|| (isPhasing && kit != Chassis.Ronin)
			|| monarchRearm
			|| isMeleeActionActive
			|| (kit == Chassis.Ronin && roninArcWavePresenting);

		var blocksUtility = isFiniteOffhandActive || blockingCore
			|| isPhasing
			|| ionShield
			|| scorchShield
			|| legionSwap
			|| monarchRearm
			|| isMeleeActionActive;

		// Retail cancel tech: Ion Laser Shot / Monarch Energy Siphon hold-charge does not block melee.
		var blocksMelee = isFiniteOffhandActive || blockingCore
			|| isPhasing
			|| isLegionPowerShotCharging
			|| legionShield
			|| legionSwap
			|| ionShield
			|| scorchShield
			|| monarchRearm
			|| (kit == Chassis.Ronin && (roninBlocking || roninArcWavePresenting));

		return new Titanfall2TitanActionLocks(
			blocksFire,
			blocksReload,
			blocksAds,
			holstersPrimary,
			blocksOffense,
			blocksDefense,
			blocksUtility,
			blocksMelee );
	}
}
