using Titanfall2.Formats;
using Chassis = Titanfall2TitanKit.Chassis;

public enum Titanfall2TitanAiAction { None, Offense, Defense, Utility, Smoke, Melee, Core, VortexRelease }
public enum Titanfall2TitanAiPhase { Idle, Prepare, Active, Recover }

/// <summary>Titan AI action clock backed by <see cref="Titanfall2NpcActionRunner"/>.</summary>
internal sealed class Titanfall2TitanAiActionClock
{
	readonly Titanfall2NpcActionRunner _runner = new();

	internal Titanfall2TitanAiAction Action { get; private set; }
	internal Titanfall2TitanAiPhase Phase => _runner.Phase switch
	{
		Titanfall2ActionPhase.Prepare => Titanfall2TitanAiPhase.Prepare,
		Titanfall2ActionPhase.Active => Titanfall2TitanAiPhase.Active,
		Titanfall2ActionPhase.Recover => Titanfall2TitanAiPhase.Recover,
		_ => Titanfall2TitanAiPhase.Idle
	};
	internal int Serial => _runner.Serial;
	internal float Elapsed => _runner.Elapsed;
	internal float PrepareSeconds => _runner.PrepareSeconds;
	internal float RecoverySeconds => _runner.RecoverySeconds;
	internal float VisualDelay => _runner.VisualDelay;
	internal float VisualDuration => _runner.VisualDuration;
	internal Titanfall2ActionCommitSource CommitSource => _runner.CommitSource;
	internal bool Committed => _runner.Committed;
	internal bool Busy => Action != Titanfall2TitanAiAction.None && _runner.Busy;

	internal bool Start( Titanfall2TitanAiAction action, float prepare, float recovery )
	{
		if ( action == Titanfall2TitanAiAction.None || !_runner.Start( prepare, recovery ) ) return false;
		Action = action;
		return true;
	}

	internal bool StartWithClip(
		Titanfall2TitanAiAction action,
		float prepare,
		float recovery,
		Titanfall2Mdl53Reader.EventInfo[] events,
		float clipDuration,
		float prepareClipDuration,
		float recoverClipDuration,
		Func<Titanfall2Mdl53Reader.EventInfo, bool> eventFilter,
		bool allowActivityEndFallback )
	{
		if ( action == Titanfall2TitanAiAction.None ) return false;
		if ( !_runner.Start( prepare, recovery, events, clipDuration, prepareClipDuration, recoverClipDuration,
			eventFilter, allowActivityEndFallback ) )
			return false;
		Action = action;
		return true;
	}

	internal bool Advance( float seconds ) => Busy && _runner.Advance( seconds );
	internal void Recover() { if ( Busy ) _runner.EnterRecover(); }
	internal bool RecoveryFinished => Busy && _runner.RecoveryFinished;
	internal void Cancel() { Action = Titanfall2TitanAiAction.None; _runner.Cancel(); }
}

internal static class Titanfall2TitanAiRules
{
	internal static bool IsWeaponFireEvent( string name ) => name is "AE_NPC_WEAPON_DIRECTED_FIRE" or "AE_NPC_WEAPON_FIRE";
	internal readonly record struct Timing( float Prepare, float Recover, float VisualDelay, float VisualDuration );
	internal static Timing EventTiming( float prepare, float recovery, float duration, float cycle )
	{
		if ( !float.IsFinite( duration ) || duration <= 0 || !float.IsFinite( cycle ) || cycle is < 0 or > 1 )
			return new( prepare, recovery, 0, prepare + recovery );
		var resolved = Titanfall2NpcActionRunner.ResolveTiming(
			prepare, recovery,
			events: [new Titanfall2Mdl53Reader.EventInfo { Name = "AE_NPC_WEAPON_FIRE", Cycle = cycle }],
			clipDuration: duration,
			eventFilter: _ => true );
		return new( resolved.Prepare, resolved.Recover, resolved.VisualDelay, resolved.VisualDuration );
	}
	internal static bool CoreHasBenefit( Chassis kit, int upgradeLevel, float shieldFraction, float distance,
		float targetHealth, bool targetHeavy, bool groundClear )
	{
		if ( !float.IsFinite( distance ) || distance < 0 || targetHealth <= 0 ) return false;
		return kit switch
		{
			Chassis.Monarch => upgradeLevel < 3 || shieldFraction < 0.8f,
			Chassis.Ronin => targetHeavy && distance < 750,
			Chassis.Scorch => groundClear && distance < 1300 && targetHeavy,
			Chassis.Northstar => targetHeavy && distance is > 400 and < 4500,
			Chassis.Ion or Chassis.Tone or Chassis.Legion => targetHeavy && targetHealth > 700 && distance < 4500,
			_ => false
		};
	}
	internal static bool RearmHasBenefit( float offense, float defense, int dashes, int maxDashes )
		=> offense > 2 && defense > 2 || dashes < maxDashes;
	internal static bool ShouldReleaseVortex( float elapsed, float maximum, int energy, int reserve, int captured,
		bool underFire, bool visible ) => elapsed >= maximum || energy <= reserve
		|| elapsed >= 0.4f && captured > 0 && visible && !underFire;
	internal static float PreferredRange( Chassis kit, bool swordCore, bool evasive, float configured )
		=> swordCore && kit == Chassis.Ronin ? 100f : configured * (evasive ? 1.25f : 1f);
	internal static bool BlocksPrimary( Titanfall2TitanAiAction action, Titanfall2TitanAiPhase phase, Chassis kit = Chassis.None )
	{
		if ( phase == Titanfall2TitanAiPhase.Idle ) return false;
		if ( action == Titanfall2TitanAiAction.Defense )
			return kit is Chassis.Monarch or Chassis.Ion or Chassis.Scorch or Chassis.Ronin;
		if ( action == Titanfall2TitanAiAction.Utility && kit == Chassis.Northstar ) return false;
		return action is Titanfall2TitanAiAction.Offense or Titanfall2TitanAiAction.Melee
			or Titanfall2TitanAiAction.Utility or Titanfall2TitanAiAction.VortexRelease;
	}
}
