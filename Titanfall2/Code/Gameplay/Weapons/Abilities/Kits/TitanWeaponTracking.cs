/// <summary>One target's tracker marks. Multiplayer retail marks expire after fifteen seconds.</summary>
internal readonly record struct Titanfall2TrackerState( float FirstExpiry, float SecondExpiry, float ThirdExpiry )
{
	internal const float Lifetime = 15;
	internal int ActiveCount( float now ) => !float.IsFinite( now ) ? 0
		: (FirstExpiry > now ? 1 : 0) + (SecondExpiry > now ? 1 : 0) + (ThirdExpiry > now ? 1 : 0);
	internal float Remaining( float now ) => ActiveCount( now ) == 0 ? 0
		: (FirstExpiry > now ? FirstExpiry : SecondExpiry > now ? SecondExpiry : ThirdExpiry) - now;
	internal Titanfall2TrackerState Add( float now )
	{
		if ( !float.IsFinite( now ) || ActiveCount( now ) == 3 ) return this;
		var first = FirstExpiry > now ? FirstExpiry : SecondExpiry > now ? SecondExpiry : ThirdExpiry > now ? ThirdExpiry : 0;
		var second = FirstExpiry > now ? SecondExpiry > now ? SecondExpiry : ThirdExpiry > now ? ThirdExpiry : 0
			: SecondExpiry > now && ThirdExpiry > now ? ThirdExpiry : 0;
		return first <= 0 ? new( now + Lifetime, 0, 0 ) : second <= 0
			? new( first, now + Lifetime, 0 ) : new( first, second, now + Lifetime );
	}
}

public sealed partial class Titanfall2TitanKit
{
	[Sync( SyncFlags.FromHost )] public GameObject TrackedTarget { get; private set; }
	[Sync( SyncFlags.FromHost )] public int TrackerMarks { get; private set; }
	[Sync( SyncFlags.FromHost )] public float TrackerRemaining { get; private set; }
	public bool HasTrackerLock => TrackerMarks == 3 && TrackerRemaining > 0 && TrackedTarget.IsValid();
	public string LastOffenseFailure { get; private set; }
	readonly Dictionary<Titanfall2Npc, Titanfall2TrackerState> _trackers = new();
	readonly Dictionary<PlayerController, Titanfall2TrackerState> _playerTrackers = new();
	readonly Queue<GameObject> _volleyTargets = new();
	Titanfall2Npc _volleyTarget;
	Titanfall2TitanAbilityData _volleyData;

	/// <summary>Call after the target accepted a 40mm hit, including shield damage and splash.</summary>
	internal void RegisterWeaponHit( Titanfall2Npc target, in DamageInfo damage )
	{
		if ( !Ready || Kit != Chassis.Tone || !target.IsValid() || target == Actor || target.Dead
			|| !Actor.IsHostileToFaction( target.Faction ) || damage.Weapon != Actor.GameObject
			|| !damage.Tags.Has( "titan_40mm" ) ) return;
		if ( !_trackers.ContainsKey( target ) && _trackers.Count >= 64 ) return;
		var next = _trackers.GetValueOrDefault( target ).Add( Time.Now );
		_trackers[target] = next;
		ShowTrackedTarget( target );
	}

	internal void RegisterPlayerTrackerMark( PlayerController player )
	{
		if ( !Ready || Kit != Chassis.Tone || !player.IsValid() || !Actor.AttackPlayers || Actor.Friendly ) return;
		if ( !_playerTrackers.ContainsKey( player ) && _playerTrackers.Count >= 32 ) return;
		_playerTrackers[player] = _playerTrackers.GetValueOrDefault( player ).Add( Time.Now );
	}

	void TickTrackers()
	{
		foreach ( var (target, marks) in _trackers.ToArray() )
			if ( !target.IsValid() || target.Dead || !Actor.IsHostileToFaction( target.Faction ) || marks.ActiveCount( Time.Now ) == 0 )
				_trackers.Remove( target );
		foreach ( var (player, marks) in _playerTrackers.ToArray() )
			if ( !player.IsValid() || !player.Active || marks.ActiveCount( Time.Now ) == 0 )
				_playerTrackers.Remove( player );
		var shown = TrackedTarget?.GetComponent<Titanfall2Npc>();
		if ( !shown.IsValid() || !_trackers.ContainsKey( shown ) ) shown = _trackers.Keys.FirstOrDefault();
		ShowTrackedTarget( shown );
	}

	void ShowTrackedTarget( Titanfall2Npc target )
	{
		var marks = target.IsValid() ? _trackers.GetValueOrDefault( target ) : default;
		TrackedTarget = marks.ActiveCount( Time.Now ) > 0 ? target.GameObject : null;
		TrackerMarks = marks.ActiveCount( Time.Now );
		TrackerRemaining = marks.Remaining( Time.Now );
	}

	internal void ClearTrackerOnTarget( Titanfall2Npc victim )
	{
		if ( !victim.IsValid() || !_trackers.Remove( victim ) ) return;
		if ( TrackedTarget == victim.GameObject )
			ShowTrackedTarget( _trackers.Keys.FirstOrDefault() );
	}

	// Retail mp_titanweapon_tracker_rockets.txt:210,234: smart_ammo_tracked_targets_check_visibility 0, search_distance 15000, multi-target burst.
	List<GameObject> FindTrackerLocks( Ray aim )
	{
		const float maxRangeSq = 15000f * 15000f;
		var locked = new List<(GameObject Target, float Score)>();
		foreach ( var (target, marks) in _trackers )
		{
			if ( !target.IsValid() || target.Dead || marks.ActiveCount( Time.Now ) < 3
				|| !Actor.IsHostileToFaction( target.Faction ) ) continue;
			var delta = target.WorldPosition + Vector3.Up * (target.BodyHeight * 0.55f) - aim.Position;
			if ( delta.LengthSquared > maxRangeSq ) continue;
			locked.Add( (target.GameObject, Vector3.Dot( aim.Forward.Normal, delta.Normal )) );
		}
		if ( Actor.AttackPlayers && !Actor.Friendly )
		{
			foreach ( var (player, marks) in _playerTrackers )
			{
				if ( !player.IsValid() || !player.Active || marks.ActiveCount( Time.Now ) < 3 ) continue;
				var delta = player.WorldPosition + Vector3.Up * 36f - aim.Position;
				if ( delta.LengthSquared > maxRangeSq ) continue;
				locked.Add( (player.GameObject, Vector3.Dot( aim.Forward.Normal, delta.Normal )) );
			}
		}
		locked.Sort( ( a, b ) => b.Score.CompareTo( a.Score ) );
		return locked.Select( item => item.Target ).ToList();
	}

	Titanfall2Npc FindTrackerLock( Ray aim ) =>
		FindTrackerLocks( aim ).Select( obj => obj.GetComponent<Titanfall2Npc>() ).FirstOrDefault( npc => npc.IsValid() );

	void ClearTrackers()
	{
		_trackers.Clear();
		_playerTrackers.Clear();
		_volleyTargets.Clear();
		TrackedTarget = null;
		TrackerMarks = 0;
		TrackerRemaining = 0;
		_volleyTarget = null;
		_volleyData = null;
	}

	Titanfall2TitanAbilityData AbilityData( bool defense = false ) =>
		(Sandbox.Mounting.Directory.Get( Actor.MountIdent ?? "titanfall2" ) as Titanfall2Mount)?.GetTitanAbility( Kit, defense );
}
