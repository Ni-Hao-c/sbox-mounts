/// <summary>
/// TryPlayerMove-style static convex hull sweep-and-slide adapter for Titanfall2PilotMoveMode.
/// Resolves static world/brush/prop sliding geometrically with zero Rubikon wall bounce or seam snag,
/// while automatically yielding to Rubikon whenever a dynamic body is encountered along the sweep.
/// </summary>
internal sealed class Titanfall2PilotStaticMoveController
{
	const float DynamicCheckPadding = 2f;

	bool _hasStaticMove;
	Vector3 _startPos;
	Vector3 _targetPos;
	Vector3 _targetVel;
	bool _hasAirWallHit;
	SceneTraceResult _airWallHit;

	internal bool LastStepUsedStaticMove { get; private set; }

	internal void Reset()
	{
		_hasStaticMove = false;
		LastStepUsedStaticMove = false;
		_hasAirWallHit = false;
		_airWallHit = default;
	}

	internal bool TryConsumeAirWallHit( out SceneTraceResult hit )
	{
		if ( !_hasAirWallHit )
		{
			hit = default;
			return false;
		}

		hit = _airWallHit;
		_hasAirWallHit = false;
		_airWallHit = default;
		return true;
	}

	internal void Prepare( Titanfall2PilotMoveMode host, float dt )
	{
		_hasStaticMove = false;
		_hasAirWallHit = false;
		_airWallHit = default;

		var controller = host.Controller;
		var body = controller.Body;
		if ( host.IsProxy || !body.IsValid() || !body.MotionEnabled || body.Gravity || dt <= 0f )
			return;
		if ( host.Mantle.IsActive || host.Wallhang.IsActive || host.IsZiplining || host.IsHovering || host.IsGrapplingActive )
			return;
		if ( controller.IsOnGround && controller.GroundIsDynamic )
			return;

		var startPos = body.WorldPosition;
		var vel = body.Velocity;
		if ( !vel.IsFinite || vel.LengthSquared < 0.0001f )
			return;

		var grounded = controller.IsOnGround && !host.Wallrun.IsActive;
		var groundNormal = controller.GroundNormal;
		var pos = startPos;
		var primalVel = vel;
		var timeLeft = MathF.Min( dt, 0.05f );
		Span<Vector3> planes = stackalloc Vector3[Titanfall2PilotStaticMoveRules.MaxClipPlanes];
		var planeCount = 0;
		var movedFraction = 0f;

		for ( var bump = 0; bump < Titanfall2PilotStaticMoveRules.MaxBumps; bump++ )
		{
			if ( vel.LengthSquared < 0.0001f || timeLeft <= 0.00001f )
				break;

			var end = pos + vel * timeLeft;
			if ( HasDynamicObstacle( host, pos, end ) )
				return;

			var hit = host.TraceStaticMoveHull( pos, end, includeGroundClearance: grounded );
			if ( hit.StartedSolid )
			{
				var nudge = hit.Normal.LengthSquared > 0.25f
					? hit.Normal.Normal * Titanfall2PilotStaticMoveRules.SolidNudgeDistance
					: Vector3.Up * Titanfall2PilotStaticMoveRules.SolidNudgeDistance;
				var retry = host.TraceStaticMoveHull( pos + nudge, end + nudge, includeGroundClearance: grounded );
				if ( retry.StartedSolid )
					return;
				pos += nudge;
				end += nudge;
				hit = retry;
			}

			if ( hit.Hit && !IsStaticSurface( hit ) )
				return;

			movedFraction += hit.Fraction;
			if ( hit.Fraction > 0f )
			{
				pos = hit.EndPosition;
				planeCount = 0;
			}

			if ( !hit.Hit )
				break;

			if ( !grounded && !host.Wallrun.IsActive && !_hasAirWallHit && Titanfall2PilotMoveMode.IsRunnableWallHit( hit ) )
			{
				_hasAirWallHit = true;
				_airWallHit = hit;
			}

			var impactNormal = Titanfall2PilotStaticMoveRules.NormalizeImpactNormal( hit.Normal, groundNormal, grounded );
			var separation = hit.Fraction <= 0f
				? Titanfall2PilotStaticMoveRules.SolidNudgeDistance
				: Titanfall2PilotStaticMoveRules.SurfaceStandoff;
			var separated = pos + impactNormal * separation;
			if ( !host.TraceStaticMoveHull( separated, separated, includeGroundClearance: grounded ).StartedSolid )
				pos = separated;

			timeLeft -= timeLeft * hit.Fraction;

			var duplicate = false;
			for ( var i = 0; i < planeCount; i++ )
			{
				if ( Vector3.Dot( planes[i], impactNormal ) > Titanfall2PilotStaticMoveRules.DuplicatePlaneDot )
				{
					duplicate = true;
					break;
				}
			}

			if ( !duplicate )
			{
				if ( planeCount >= Titanfall2PilotStaticMoveRules.MaxClipPlanes )
				{
					vel = Vector3.Zero;
					break;
				}
				planes[planeCount++] = impactNormal;
			}

			vel = Titanfall2PilotStaticMoveRules.SolveSlideVelocity( primalVel, vel, planes[..planeCount] );
			if ( vel.LengthSquared < 0.0001f )
				break;
		}

		if ( movedFraction <= 0f )
			vel = Vector3.Zero;

		if ( HasDynamicObstacle( host, startPos, pos ) )
			return;

		_hasStaticMove = true;
		_startPos = startPos;
		_targetPos = pos;
		_targetVel = vel;
	}

	internal void Finish( Titanfall2PilotMoveMode host )
	{
		LastStepUsedStaticMove = false;
		if ( !_hasStaticMove ) return;
		_hasStaticMove = false;

		var body = host.Controller.Body;
		if ( !body.IsValid() || !body.MotionEnabled ) return;
		if ( HasDynamicObstacle( host, _startPos, body.WorldPosition ) || HasDynamicObstacle( host, _startPos, _targetPos ) )
			return;

		body.WorldPosition = _targetPos;
		host.WorldPosition = _targetPos;
		body.Velocity = _targetVel;
		LastStepUsedStaticMove = true;
	}

	static bool IsStaticSurface( in SceneTraceResult hit )
	{
		var body = hit.Body;
		return body is { IsValid: true, BodyType: PhysicsBodyType.Static } && body.Velocity.LengthSquared < 0.01f;
	}

	static bool HasDynamicObstacle( Titanfall2PilotMoveMode host, Vector3 from, Vector3 to )
	{
		var half = host.BodyHalfWidth + DynamicCheckPadding;
		var height = Math.Clamp( host.Controller.CurrentHeight, 28f, 96f );
		var box = new BBox( new Vector3( -half, -half, -DynamicCheckPadding ), new Vector3( half, half, height + DynamicCheckPadding ) );
		var query = host.Scene.Trace.Box( box, from, to )
			.IgnoreGameObjectHierarchy( host.GameObject )
			.WithoutTags( "trigger", "projectile", "player" );
		foreach ( var hit in query.RunAll() )
		{
			if ( !hit.Hit ) continue;
			if ( !IsStaticSurface( hit ) )
				return true;
		}
		return false;
	}
}
