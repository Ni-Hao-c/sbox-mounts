internal readonly record struct Titanfall2HudTrackerTarget( GameObject Target, int MarkCount, double StartTime = 0d );

public sealed partial class Titanfall2TitanKit
{
	// Only the driving host owns the complete mark tables. Reading the HUD never changes a lock.
	internal void FillHudTrackerTargets( List<Titanfall2HudTrackerTarget> output )
	{
		output.Clear();
		if ( !Networking.IsHost || IsProxy || Kit != Chassis.Tone ) return;

		var now = Time.Now;
		foreach ( var (npc, marks) in _trackers )
		{
			if ( !IsHudTrackable( npc ) ) continue;
			var count = marks.ActiveCount( now );
			if ( count > 0 ) output.Add( new( npc.GameObject, count ) );
		}

		if ( !Actor.AttackPlayers || Actor.Friendly ) return;
		foreach ( var (player, marks) in _playerTrackers )
		{
			if ( !player.IsValid() || !player.Active ) continue;
			var count = marks.ActiveCount( now );
			if ( count > 0 ) output.Add( new( player.GameObject, count ) );
		}
	}

	bool IsHudTrackable( Titanfall2Npc npc ) => npc.IsValid() && npc.Active && !npc.Dead && Actor.IsHostileToFaction( npc.Faction );
}
