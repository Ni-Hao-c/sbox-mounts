using Sandbox.Animation;
using Titanfall2.Formats;

internal static class Titanfall2GruntPresentationRules
{
	internal static (bool Backward, float Yaw) MovementYaw( Vector3 velocity, bool wasBackward )
	{
		if ( !float.IsFinite( velocity.x ) || !float.IsFinite( velocity.y ) || velocity.WithZ( 0 ).LengthSquared < 1 ) return (wasBackward, 0);
		var yaw = MathF.Atan2( velocity.y, velocity.x ) * (180f / MathF.PI);
		var backward = MathF.Abs( yaw ) > (wasBackward ? 85 : 95);
		var relative = backward ? yaw - MathF.CopySign( 180, yaw ) : yaw;
		return (backward, Math.Clamp( relative, -90, 90 ));
	}

	internal static string TurnRole( float delta ) => !float.IsFinite( delta ) || MathF.Abs( delta ) < 45 ? null
		: delta >= 135 ? ModelLoader.GruntTurnBackLeft : delta <= -135 ? ModelLoader.GruntTurnBackRight
		: delta > 0 ? ModelLoader.GruntTurnLeft : ModelLoader.GruntTurnRight;

	internal static bool IsFootContact( string name ) => name is "AE_FOOTSTEP_L" or "AE_FOOTSTEP_R" or "AE_GROUND_CONTACT_L" or "AE_GROUND_CONTACT_R";

	internal static void VisitEvents( Titanfall2Mdl53Reader.EventInfo[] events, double from, double to, bool loop,
		Action<Titanfall2Mdl53Reader.EventInfo> visit )
	{
		if ( !double.IsFinite( from ) || !double.IsFinite( to ) || to <= from ) return;
		if ( !loop ) to = Math.Min( to, 1 );
		// Only inspect the latest cycle interval after a gap; never replay minutes of audio.
		from = Math.Max( from, to - 1 );
		var endLoop = loop ? Math.Floor( to ) : 0;
		var startLoop = loop ? Math.Max( 0, Math.Floor( from ) ) : 0;
		for ( var pass = 0; pass < 2 && startLoop + pass <= endLoop; ++pass )
			foreach ( var evt in events )
			{
				var occurrence = startLoop + pass + evt.Cycle;
				if ( evt.Cycle is >= 0 and <= 1 && occurrence > from && occurrence <= to ) visit( evt );
			}
	}
}

internal sealed partial class Titanfall2ActorAnimationPlayer
{
	const string ForwardYaw = "pete_move_yaw", BackwardYaw = "pete_move_yaw_backward";
	readonly record struct MovementSamples( Titanfall2ActorAnimationData.MovementGrid Data, Clip[] Cells );
	readonly Dictionary<string, MovementSamples> _movement = new( StringComparer.Ordinal );
	readonly Dictionary<string, Titanfall2Mdl53Reader.EventInfo[]> _presentationEvents = new( StringComparer.Ordinal );
	GraphBuilder.Node _forwardYawNode, _backwardYawNode;
	Titanfall2GruntRig _gruntRig;
	bool _movingBackward, _bodyEventStart;
	float _forwardYaw, _backwardYaw;
	double _presentedBodyCycle;
	internal bool HasMovementGrid => _movement.Count == 4;
	internal float GruntGripWeight => _gruntRig?.GripWeight ?? 0;
	internal int GruntGroundContacts => _gruntRig?.GroundContacts ?? 0;
	internal event Action<Titanfall2Mdl53Reader.EventInfo> PresentationEvent;

	void InitializeGruntDepth( Titanfall2ActorAnimationData data, GraphBuilder builder )
	{
		try
		{
			foreach ( var grid in data.Movement ?? [] )
			{
				if ( grid.Role is not (ModelLoader.WalkForwardRole or ModelLoader.WalkBackwardRole or ModelLoader.RunForwardRole or ModelLoader.RunBackwardRole)
					|| !Has( grid.Role ) || grid.Cells.Length != 3 || !grid.Keys.SequenceEqual( new float[] { -90, 0, 90 } ) ) continue;
				var cells = grid.Cells.Select( path => Clip.Load( path ) ).ToArray();
				if ( cells.Any( c => c is null || c.IsAdditive || !float.IsFinite( c.Duration ) || c.Duration <= 0 ) ) continue;
				_movement.TryAdd( grid.Role, new( grid, cells ) );
			}
		}
		catch ( Exception e )
		{
			_movement.Clear();
			Titanfall2Log.Warning( $"TF2 Grunt movement fell back to directional clips: {e.Message}" );
		}
		if ( HasMovementGrid )
		{
			_forwardYawNode = builder.FloatParameter( ForwardYaw, -90, 90 );
			_backwardYawNode = builder.FloatParameter( BackwardYaw, -90, 90 );
			foreach ( var (role, samples) in _movement ) RegisterEvents( role, samples.Data.Events );
		}
		else _movement.Clear();
		foreach ( var (role, metadata) in _metadata )
			if ( ModelLoader.IsGruntTurnRole( role ) ) RegisterEvents( role, metadata.Sequence?.Events );
		_gruntRig = new( _renderer.Model, builder );
	}

	void RegisterEvents( string role, Titanfall2Mdl53Reader.EventInfo[] events ) => _presentationEvents[role] = (events ?? [])
		.Where( e => e.Cycle is >= 0 and <= 1 && (Titanfall2GruntPresentationRules.IsFootContact( e.Name )
			|| e.Name == "AE_CL_PLAYSOUND_HUMAN" && e.Options == "grunt_mvmt_fol_gear_run") )
		.OrderBy( e => e.Cycle ).DistinctBy( e => (e.Cycle, e.Name, e.Options) ).ToArray();

	GraphBuilder.Node SampleBody( GraphBuilder builder, string role, GraphBuilder.Node time )
	{
		if ( !_movement.TryGetValue( role, out var grid ) ) return builder.TimeControlledClip( _clips[role], time, new() { SampleRootMotion = false } );
		var backward = role is ModelLoader.WalkBackwardRole or ModelLoader.RunBackwardRole;
		var blend = builder.BlendSpace( backward ? _backwardYawNode : _forwardYawNode, looping: false );
		for ( var i = 0; i < grid.Cells.Length; ++i )
			blend.Add( grid.Data.Keys[i], builder.TimeControlledClip( grid.Cells[i], time, new() { SampleRootMotion = false } ) );
		return blend;
	}

	internal bool TrySelectMovement( Vector3 velocity, bool running, out string role, out float speed )
	{
		role = null;
		speed = 0;
		if ( !HasMovementGrid ) return false;
		var (backward, yaw) = Titanfall2GruntPresentationRules.MovementYaw( velocity, _movingBackward );
		_movingBackward = backward;
		// Leave the outgoing hemisphere's angle intact until it stops contributing to the fade.
		if ( backward ) _backwardYaw = yaw; else _forwardYaw = yaw;
		role = backward ? (running ? ModelLoader.RunBackwardRole : ModelLoader.WalkBackwardRole)
			: (running ? ModelLoader.RunForwardRole : ModelLoader.WalkForwardRole);
		speed = _movement[role].Data.Speed;
		return true;
	}

	void DispatchPresentationEvents( double from, double to, Titanfall2Npc npc )
	{
		if ( _body.Clip is null || !_presentationEvents.TryGetValue( _body.Clip, out var events ) || (npc is null && PresentationEvent is null) ) return;
		Titanfall2GruntPresentationRules.VisitEvents( events, from, to, _body.Loop, evt =>
		{
			PresentationEvent?.Invoke( evt );
			if ( npc is not null ) Titanfall2GruntRig.PlayContact( npc, _renderer, evt );
		} );
	}
}
