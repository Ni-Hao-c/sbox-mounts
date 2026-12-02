internal readonly record struct Titanfall2TrackerSight( double StartTime, double NextCheck, bool Direct )
{
	const double CheckInterval = 0.1;

	internal static Titanfall2TrackerSight Acquired( double now ) => new( now, now, false );
	internal bool NeedsCheck( double now ) => now >= NextCheck;
	internal Titanfall2TrackerSight Checked( double now, bool direct ) => new( StartTime, now + CheckInterval, direct );
	internal bool IsVisible( bool sonar ) => Direct || sonar;
}

public sealed partial class Titanfall2TitanCockpitHud
{
	const int TrackerTracesPerUpdate = 4;
	readonly List<Titanfall2HudTrackerTarget> _markedTargets = new();
	readonly List<Titanfall2HudTrackerTarget> _visibleTrackerTargets = new();
	readonly Dictionary<GameObject, Titanfall2TrackerSight> _trackerSight = new();
	readonly HashSet<GameObject> _currentlyMarked = new();
	readonly List<GameObject> _expiredTargets = new();
	Titanfall2TitanKit _sightKit;
	int _nextSightTarget;
	double _sightTick = double.NegativeInfinity;

	void ResetTrackerSight( Titanfall2TitanKit kit = null )
	{
		_sightKit = kit;
		_trackerSight.Clear();
		_currentlyMarked.Clear();
		_markedTargets.Clear();
		_visibleTrackerTargets.Clear();
		_expiredTargets.Clear();
		_nextSightTarget = 0;
		_sightTick = double.NegativeInfinity;
	}

	IReadOnlyList<Titanfall2HudTrackerTarget> GetVisibleTrackerTargets( Titanfall2Npc actor, Titanfall2TitanKit kit )
	{
		if ( _sightKit != kit ) ResetTrackerSight( kit );
		var now = Time.NowDouble;
		if ( _sightTick == now ) return _visibleTrackerTargets;
		_sightTick = now;
		_visibleTrackerTargets.Clear();
		if ( kit is not { Kit: Titanfall2TitanKit.Chassis.Tone } ) return _visibleTrackerTargets;

		kit.FillHudTrackerTargets( _markedTargets );
		UpdateMarkedLifetimes( now );
		var cam = Scene.Camera;
		if ( _markedTargets.Count == 0 || !cam.IsValid() || !Seat.LocalPilot.IsValid() ) return _visibleTrackerTargets;
		var sonar = Scene.GetSystem<Titanfall2SonarRegistry>();
		RefreshTrackerSight( actor, cam, now );
		foreach ( var marker in _markedTargets )
		{
			var sight = _trackerSight[marker.Target];
			if ( sight.IsVisible( sonar?.IsRevealed( marker.Target ) == true ) )
				_visibleTrackerTargets.Add( marker with { StartTime = sight.StartTime } );
		}
		return _visibleTrackerTargets;
	}

	void UpdateMarkedLifetimes( double now )
	{
		_currentlyMarked.Clear();
		foreach ( var marker in _markedTargets )
		{
			_currentlyMarked.Add( marker.Target );
			_trackerSight.TryAdd( marker.Target, Titanfall2TrackerSight.Acquired( now ) );
		}
		_expiredTargets.Clear();
		foreach ( var target in _trackerSight.Keys )
			if ( !_currentlyMarked.Contains( target ) ) _expiredTargets.Add( target );
		foreach ( var target in _expiredTargets ) _trackerSight.Remove( target );
	}

	void RefreshTrackerSight( Titanfall2Npc actor, CameraComponent cam, double now )
	{
		var count = _markedTargets.Count;
		_nextSightTarget %= count;
		var traced = 0;
		for ( var visited = 0; visited < count && traced < TrackerTracesPerUpdate; visited++ )
		{
			var target = _markedTargets[_nextSightTarget].Target;
			_nextSightTarget = (_nextSightTarget + 1) % count;
			var sight = _trackerSight[target];
			if ( !sight.NeedsCheck( now ) ) continue;
			var hit = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( cam.WorldPosition, Titanfall2Npc.AimAtInternal( target ) )
				.IgnoreGameObjectHierarchy( actor.GameObject ).IgnoreGameObjectHierarchy( Seat.LocalPilot.GameObject )
				.WithoutTags( "trigger", "projectile" ), Titanfall2TraceMask.Shot );
			var direct = !hit.StartedSolid && (!hit.Hit || hit.GameObject == target || hit.GameObject?.IsDescendant( target ) == true);
			_trackerSight[target] = sight.Checked( now, direct );
			traced++;
		}
	}
}
