public sealed partial class Titanfall2PilotViewModel
{
	internal const string WallEnter = "pilot_fp_wall_enter";
	internal const string WallExit = "pilot_fp_wall_exit";
	internal const string WallAdsIn = "pilot_wall_ads_pose";
	internal const string WallAdsOut = "pilot_wall_ads_out_pose";
	internal const string OneHandedAdsIdle = "pilot_fp_onehanded_idle_ads";
	internal const string WallFire = "pilot_fp_wall_fire";
	internal const string WallFireAds = "pilot_fp_wall_fire_ads";
	internal const string JumpTransition = "pilot_fp_jump";
	internal const string LandTransition = "pilot_fp_land";
	internal static string WallRole( string role ) => role + "_wall";
	internal static string MovementAdsRole( string role ) => role + "_ads";
	internal static bool IsMovementTransition( string role ) => role is JumpTransition or LandTransition
		|| role is "pilot_fp_jump_crouch" or "pilot_fp_land_crouch"
		|| role is "pilot_fp_jump_ads" or "pilot_fp_land_ads" or "pilot_fp_jump_crouch_ads" or "pilot_fp_land_crouch_ads";
	internal static bool IsWallAction( string role ) => role is WallEnter or WallExit
		|| role?.EndsWith( "_wall", StringComparison.Ordinal ) == true;
	internal static bool IsFireAction( string role ) => role is Fire or SlideFire or WallFire or WallFireAds;
	bool _reloadWall;
	bool _wallRequested;
	Titanfall2PilotMovementEventCursor _movementEvents;
	string _movementAction;
	float _movementEventCursor;
	bool _traversalPresentation;
	readonly List<(Renderer Renderer, bool Game, bool Overlay)> _traversalRenderers = [];
	internal string PresentationMovementAction => _movementAction;
	internal float PresentationMovementCycle => _animation?.MovementCycle ?? 0f;

	internal void SetMovementState( in Titanfall2PilotViewPoseState pose )
	{
		_wallRequested = (pose.IsWallrunning || pose.IsWallhanging) && !pose.IsSliding;
		_animation?.SetWallPose( _wallRequested );
		if ( !_movementEvents.TryConsume( pose.MovementEventSerial, pose.MovementEventTime, Time.NowDouble, out var elapsed )
			|| _traversalPresentation ) return;
		var role = pose.MovementEvent switch
		{
			Titanfall2PilotMovementEventKind.Land => LandTransition,
			Titanfall2PilotMovementEventKind.Jump or Titanfall2PilotMovementEventKind.DoubleJump or Titanfall2PilotMovementEventKind.WallJump => JumpTransition,
			_ => null
		};
		if ( role is null ) return;
		var crouching = _owner.IsValid() && _owner.Owner.IsValid() ? _owner.Owner.IsDucking : _crouching;
		if ( crouching && _clips.Contains( StanceRole( role, false ) ) ) role = StanceRole( role, false );
		if ( !_clips.Contains( role ) ) return;
		if ( _animation is not null )
		{
			DispatchMovementEvents();
			if ( !_animation.PlayMovement( role, MathF.Max( 0, elapsed ) ) ) return;
			_movementAction = role;
			_movementEventCursor = elapsed > 0 ? _animation.MovementCycle : -0.001f;
			DispatchMovementEvents();
		}
		else if ( IsRestOrRaise )
		{
			var selected = _zoom >= 0.5f && _clips.Contains( MovementAdsRole( role ) ) ? MovementAdsRole( role ) : role;
			Play( selected, elapsed: MathF.Max( 0, elapsed ) );
		}
	}

	void ResetMovementPresentation()
	{
		var state = _owner.IsValid() && _owner.Owner.IsValid()
			? _owner.Owner.GameObject.GetComponent<ITitanfall2PilotParkourState>()?.ViewPoseState ?? default : default;
		_movementEvents.Reset( state.MovementEventSerial );
		_wallRequested = state.IsWallrunning || state.IsWallhanging;
		_movementAction = null;
		_animation?.StopMovement();
		_animation?.SetWallPose( _wallRequested );
	}

	void DispatchMovementEvents()
	{
		if ( _animation is null || _movementAction is null ) return;
		var cycle = _animation.MovementCycle;
		if ( _eventsByClip.TryGetValue( _movementAction, out var events ) )
			foreach ( var evt in events )
				if ( evt.Cycle > _movementEventCursor && evt.Cycle <= cycle ) ExecuteEvent( evt );
		_movementEventCursor = cycle;
		if ( cycle >= 1f ) _movementAction = null;
	}

	/// <summary>The independent retail traversal rig temporarily owns the hands; restore only our renderer settings.</summary>
	internal void SetTraversalPresentation( bool active )
	{
		if ( active == _traversalPresentation ) return;
		_traversalPresentation = active;
		if ( active )
		{
			_animation?.StopMovement(); _movementAction = null;
			foreach ( var renderer in GameObject.GetComponentsInChildren<Renderer>( true ) )
			{
				_traversalRenderers.Add( (renderer, renderer.RenderOptions.Game, renderer.RenderOptions.Overlay) );
				renderer.RenderOptions.Game = false; renderer.RenderOptions.Overlay = false;
			}
		}
		else
		{
			foreach ( var entry in _traversalRenderers )
				if ( entry.Renderer.IsValid() ) { entry.Renderer.RenderOptions.Game = entry.Game; entry.Renderer.RenderOptions.Overlay = entry.Overlay; }
			_traversalRenderers.Clear();
		}
	}
}

/// <summary>Consume each movement publication once, including stale events, so changing weapons cannot replay it.</summary>
internal struct Titanfall2PilotMovementEventCursor
{
	int _serial;
	internal void Reset( int serial ) => _serial = serial;
	internal bool TryConsume( int serial, double published, double now, out float elapsed )
	{
		elapsed = 0;
		if ( serial == _serial ) return false;
		_serial = serial;
		var age = now - published;
		if ( !double.IsFinite( age ) || age is < -0.1 or > 0.35 ) return false;
		elapsed = (float)Math.Max( 0, age );
		return true;
	}
}
