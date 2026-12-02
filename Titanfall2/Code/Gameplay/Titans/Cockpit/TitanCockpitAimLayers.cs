using Chassis = Titanfall2TitanKit.Chassis;
using Offhand = Titanfall2TitanOffhandKind;

internal enum Titanfall2AimOwner { Primary, Ability, Core, Overlay }

internal readonly record struct Titanfall2CockpitAimLayer( Titanfall2AimOwner Owner, string Script = null,
	string Ui = null, bool LongRange = false, bool PowerShot = false, bool ToneBurst = false, GameObject Target = null, int Marks = 0, double StartTime = 0d );

internal static class Titanfall2CockpitAimLayers
{
	const string ToneTracker = "ui/tone_tracker_hud";
	const string IonEnergy = "ui/ion_energy_bar";
	const string SmartCore = "ui/smart_core";
	const string SalvoCore = "mp_titancore_salvo_core";
	const string FlightRockets = "mp_titanweapon_flightcore_rockets";
	const string Rearm = "mp_titanability_rearm";
	const string Vortex = "mp_titanweapon_vortex_shield_ion";
	const string ThermalShield = "mp_titanweapon_heat_shield";

	static (string MountIdent, string Revision, string Script, bool Uses) _sharedEnergyCache;

	static bool UsesSharedEnergy( Titanfall2Npc actor )
	{
		var script = actor.AiWeaponScript;
		if ( string.IsNullOrWhiteSpace( script ) ) return false;
		var ident = actor.MountIdent ?? "titanfall2";
		if ( Sandbox.Mounting.Directory.Get( ident ) is not Titanfall2Mount mount ) return false;
		var revision = mount.ContentRevision;
		if ( _sharedEnergyCache.MountIdent == ident && _sharedEnergyCache.Revision == revision
			&& string.Equals( _sharedEnergyCache.Script, script, StringComparison.OrdinalIgnoreCase ) )
			return _sharedEnergyCache.Uses;
		var uses = mount.GetNpcWeaponAiProfile( script ).UseCheck == Titanfall2NpcAbilityUseCheck.SharedEnergy;
		_sharedEnergyCache = (ident, revision, script, uses);
		return uses;
	}

	internal static IEnumerable<Titanfall2CockpitAimLayer> PrewarmLayers( Chassis chassis )
	{
		if ( chassis is Chassis.Monarch or Chassis.Ion or Chassis.Tone or Chassis.Northstar )
			yield return new( Titanfall2AimOwner.Ability, Titanfall2TitanAbilityData.ScriptFor( chassis ) );
		switch ( chassis )
		{
			case Chassis.Monarch:
				yield return new( Titanfall2AimOwner.Ability, Titanfall2TitanAbilityData.ScriptFor( chassis, defense: true ) );
				yield return new( Titanfall2AimOwner.Ability, Rearm );
				break;
			case Chassis.Ion:
				yield return new( Titanfall2AimOwner.Ability, Vortex );
				yield return new( Titanfall2AimOwner.Overlay, Ui: IonEnergy );
				break;
			case Chassis.Legion: yield return new( Titanfall2AimOwner.Overlay, Ui: SmartCore ); break;
			case Chassis.Scorch: yield return new( Titanfall2AimOwner.Ability, ThermalShield ); break;
			case Chassis.Northstar: yield return new( Titanfall2AimOwner.Core, FlightRockets ); break;
			case Chassis.Tone:
				yield return new( Titanfall2AimOwner.Core, SalvoCore );
				yield return new( Titanfall2AimOwner.Overlay, Ui: ToneTracker );
				break;
		}
	}

	internal readonly record struct State( string Primary, Chassis Kit )
	{
		internal bool CoreActive { get; init; }
		internal bool CoreOwnsPrimary { get; init; }
		internal bool Holstered { get; init; }
		internal bool DefenseActive { get; init; }
		internal bool Rearming { get; init; }
		internal bool LongRange { get; init; }
		internal bool SwappingAmmo { get; init; }
		internal bool ShowsIonEnergy { get; init; }
		internal bool VolleyActive { get; init; }
		internal string OffenseScript { get; init; }
		internal string DefenseScript { get; init; }
		internal Titanfall2TitanChargeKind Charge { get; init; }
		internal Offhand PresentedBurst { get; init; }
	}

	internal static void ResolveAimLayers( Titanfall2Npc actor, Titanfall2TitanKit kit, Titanfall2TitanCore core,
		List<Titanfall2CockpitAimLayer> output, IReadOnlyList<Titanfall2HudTrackerTarget> visibleTrackerTargets = null )
	{
		output.Clear();
		var seat = actor?.Seat;
		if ( actor is not { Active: true, TitanCanAct: true, IsInTermination: false } || seat is not { IsValid: true, IsTransitioning: false }
			|| seat.LocalPilot is not { Active: true, IsProxy: false, ThirdPerson: false } ) return;

		var chassis = kit?.Kit ?? Chassis.None;
		var offhand = seat.CockpitView is { IsValid: true } cockpit ? cockpit.PresentedAimBurst : Offhand.None;
		var holstered = kit is { MeleeActionRemaining: > 0f } || kit is { RoninArcWavePresenting: true }
			|| kit is { RoninBlocking: true } || kit is { IsPhasing: true };
		var state = new State( actor.AiWeaponScript, chassis )
		{
			CoreActive = core is { IsActive: true }, CoreOwnsPrimary = core is { BlocksPrimary: true },
			Holstered = holstered, DefenseActive = kit is { DefenseVolumeActive: true }, Rearming = kit is { IsRearmActive: true },
			LongRange = kit is { LegionLongRangeMode: true }, SwappingAmmo = kit is { IsLegionAmmoSwapping: true },
			Charge = kit?.ActiveCharge ?? Titanfall2TitanChargeKind.None, PresentedBurst = offhand, VolleyActive = kit is { FiringAimVolley: true },
			OffenseScript = Titanfall2TitanAbilityData.ScriptFor( chassis ), DefenseScript = Titanfall2TitanAbilityData.ScriptFor( chassis, defense: true ),
			ShowsIonEnergy = chassis == Chassis.Ion && UsesSharedEnergy( actor )
		};
		AppendLayers( state, output );
		if ( chassis != Chassis.Tone || visibleTrackerTargets is null ) return;
		for ( var i = 0; i < visibleTrackerTargets.Count; i++ )
		{
			var marker = visibleTrackerTargets[i];
			output.Add( new( Titanfall2AimOwner.Overlay, Ui: ToneTracker, Target: marker.Target, Marks: marker.MarkCount, StartTime: marker.StartTime ) );
		}
	}

	internal static void AppendLayers( in State state, List<Titanfall2CockpitAimLayer> output )
	{
		var center = Center( state );
		if ( center.HasValue ) output.Add( center.Value );
		if ( state.ShowsIonEnergy ) output.Add( new( Titanfall2AimOwner.Overlay, Ui: IonEnergy ) );
		if ( state.Kit == Chassis.Legion && state.CoreActive ) output.Add( new( Titanfall2AimOwner.Overlay, Ui: SmartCore ) );
	}

	static Titanfall2CockpitAimLayer? Center( in State s )
	{
		if ( s.Holstered ) return null;
		if ( s.CoreOwnsPrimary )
		{
			return s.Kit switch
			{
				Chassis.Tone => new( Titanfall2AimOwner.Core, SalvoCore ),
				Chassis.Northstar when s.CoreActive => new( Titanfall2AimOwner.Core, FlightRockets ),
				_ => null // Laser, Flame and Sword Core have no authored center RUI.
			};
		}
		if ( s.Rearming ) return new( Titanfall2AimOwner.Ability, Rearm );
		if ( s.DefenseActive && s.Kit == Chassis.Ion ) return new( Titanfall2AimOwner.Ability, Vortex );
		if ( s.DefenseActive && s.Kit == Chassis.Scorch ) return new( Titanfall2AimOwner.Ability, ThermalShield );
		if ( s.Charge == Titanfall2TitanChargeKind.IonLaserShot ) return new( Titanfall2AimOwner.Ability, s.OffenseScript );
		if ( s.Charge == Titanfall2TitanChargeKind.MonarchEnergySiphon ) return new( Titanfall2AimOwner.Ability, s.DefenseScript );
		if ( s.VolleyActive && s.Kit is Chassis.Monarch or Chassis.Tone or Chassis.Northstar ) return new( Titanfall2AimOwner.Ability, s.OffenseScript );
		if ( s.PresentedBurst == Offhand.MonarchEnergySiphon ) return new( Titanfall2AimOwner.Ability, s.DefenseScript );
		if ( s.PresentedBurst is Offhand.MonarchRocketSalvo or Offhand.ToneTrackerRockets or Offhand.NorthstarClusterMissile or Offhand.IonLaserShot )
			return new( Titanfall2AimOwner.Ability, s.OffenseScript );
		if ( s.SwappingAmmo ) return null;

		// The gun shield, hover, smoke and instant deployables don't replace the firing weapon.
		return new( Titanfall2AimOwner.Primary, s.Primary, LongRange: s.LongRange, PowerShot: s.Charge == Titanfall2TitanChargeKind.LegionPowerShot );
	}
}

public sealed partial class Titanfall2TitanCockpitView
{
	// The presentation clock starts only on a confirmed ability cue. Never infer an active offhand from cooldown.
	internal Titanfall2TitanOffhandKind PresentedAimBurst => _burstUntil > 0 ? _burstKind : Titanfall2TitanOffhandKind.None;
}

public sealed partial class Titanfall2TitanKit
{
	internal bool FiringAimVolley => _rockets > 0;
}
