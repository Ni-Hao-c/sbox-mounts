/// <summary>
/// Owns Pilot ledge-mantle detection, smooth interpolation, vault-jump cancel, and completion boost.
/// </summary>
internal sealed class Titanfall2PilotMantleController
{
	internal bool IsActive { get; private set; }
	internal Vector3 WallNormal { get; private set; }
	internal bool IsLedgeHang { get; private set; }
	internal bool IsHigh => IsActive && _high;
	internal string PoseRole => IsLedgeHang ? "hang" : _high ? !_waitCompleted ? _grabRole : _pullRole : _pullRole;
	internal float PoseProgress => IsLedgeHang ? HangCycle : !_high ? Progress : !_waitCompleted
		? Math.Clamp( _elapsed / MathF.Max( _grabDuration, 0.001f ), 0f, 1f ) * _grabPoseEnd
		: Math.Clamp( (_elapsed - _grabDuration) / (_duration - _grabDuration), 0f, 1f );
	internal float HangCycle => (_hangElapsed / _hangLoopDuration) % 1f;
	internal float Progress => IsActive && _duration > 0.01f ? Math.Clamp( _elapsed / _duration, 0f, 1f ) : 0f;

	Vector3 _start;
	Vector3 _end, _hang;
	bool _high, _waitCompleted;
	string _grabRole, _pullRole;
	float _grabDuration, _grabPoseEnd, _hangElapsed;
	float _hangLoopDuration = Titanfall2PilotParkourRules.MantleHangLoopDuration;
	float _duration;
	float _elapsed;
	TimeUntil _cooldownUntil;
	Titanfall2PilotTraversalPresentation _presentation;
	Titanfall2PilotTraversalClip _grabClip;
	Titanfall2PilotTraversalClip _pullClip;

	internal void Reset()
	{
		StopPresentation();
		IsActive = IsLedgeHang = _high = _waitCompleted = false;
		WallNormal = Vector3.Zero;
		_start = Vector3.Zero;
		_end = _hang = Vector3.Zero;
		_duration = 0f;
		_elapsed = _grabDuration = _hangElapsed = 0f;
		_grabRole = _pullRole = null;
		_grabClip = _pullClip = null;
	}

	internal bool TryStart( Titanfall2PilotMoveMode host )
	{
		if ( IsActive || _cooldownUntil > 0f || host.Slide.IsActive ) return false;
		var eyeForward = host.EyeForwardFlat();
		// Require pushing toward the ledge or actively pressing jump against it.
		var pushingForward = host.WishDir.LengthSquared > 0.01f && Vector3.Dot( host.WishDir, eyeForward ) > 0.35f;
		if ( !pushingForward && !host.HasJumpBuffered ) return false;

		var halfWidth = host.BodyHalfWidth;
		var reach = halfWidth + 18f;
		var wallProbeOrigin = host.WorldPosition + Vector3.Up * 38f;
		var wallHit = host.TraceWallRay( wallProbeOrigin, wallProbeOrigin + eyeForward * reach );
		if ( !wallHit.Hit && !wallHit.StartedSolid )
		{
			wallProbeOrigin = host.WorldPosition + Vector3.Up * 22f;
			wallHit = host.TraceWallRay( wallProbeOrigin, wallProbeOrigin + eyeForward * reach );
		}
		if ( !wallHit.Hit || wallHit.StartedSolid || wallHit.Normal.z >= Titanfall2PilotParkourRules.WalkableNormalZ || Titanfall2PilotMoveMode.IsNoClimb( wallHit ) )
			return false;

		// Must be facing reasonably into the ledge wall.
		var wallNormalFlat = wallHit.Normal.WithZ( 0 );
		if ( wallNormalFlat.LengthSquared < 0.01f || Vector3.Dot( eyeForward, -wallNormalFlat.Normal ) < 0.55f )
			return false;

		// Probe downward onto the ledge top from above head height down to waist height.
		var ledgePointXY = wallHit.HitPosition - wallNormalFlat.Normal * (halfWidth + 6f);
		var topStart = new Vector3( ledgePointXY.x, ledgePointXY.y, host.WorldPosition.z + 92f );
		var topEnd = new Vector3( ledgePointXY.x, ledgePointXY.y, host.WorldPosition.z + 22f );
		var ledgeHit = host.TraceWallRay( topStart, topEnd );
		if ( !ledgeHit.Hit || ledgeHit.StartedSolid || ledgeHit.Normal.z < Titanfall2PilotParkourRules.WalkableNormalZ || Titanfall2PilotMoveMode.IsNoClimb( ledgeHit ) )
			return false;

		var climbHeight = ledgeHit.HitPosition.z - host.WorldPosition.z;
		if ( climbHeight < 22f || climbHeight > 88f ) return false;

		// Verify standing headroom at the destination so we never mantle into a solid ceiling.
		var destPos = new Vector3( ledgePointXY.x, ledgePointXY.y, ledgeHit.HitPosition.z + 2f );
		var hullCheck = host.TracePilotHull( destPos, destPos );
		if ( hullCheck.StartedSolid || hullCheck.Hit ) return false;
		// Endpoint clearance alone misses overhangs. Sweep the complete curved path
		// before taking control, and sweep again while moving for dynamic obstacles.
		var start = host.WorldPosition;
		var high = Titanfall2PilotParkourRules.RequiresMantleHang( climbHeight );
		var hang = start.WithZ( MathF.Max( start.z, ledgeHit.HitPosition.z - Titanfall2PilotParkourRules.MantleHangReach ) );
		var crouched = host.Controller.IsDucking;
		var grabRole = crouched ? "tall_crouch" : "tall";
		var pullRole = high ? (crouched ? "high_crouch" : "high") : Titanfall2PilotTraversalPresentation.SelectRole( climbHeight, crouched );
		var grabDuration = high && hang.z > start.z ? Titanfall2PilotParkourRules.MantleGrabDuration : 0f;
		var grabPoseEnd = Titanfall2PilotParkourRules.MantleGrabEnd;
		Titanfall2PilotTraversalPresentation.TryGetAuthoredClip( host, grabRole, out var grabClip );
		Titanfall2PilotTraversalPresentation.TryGetAuthoredClip( host, pullRole, out var pullClip );
		if ( grabDuration > 0f && grabClip is not null
			&& grabClip.HandContactFrame is > 0 and var contact && contact < grabClip.FrameCount && grabClip.FrameRate > 0f )
		{
			grabDuration = contact / grabClip.FrameRate;
			grabPoseEnd = contact / (grabClip.FrameCount - 1f);
		}
		var pullDuration = pullClip is not null && float.IsFinite( pullClip.Duration ) && pullClip.Duration > 0f
			? pullClip.Duration : Titanfall2PilotParkourRules.ComputeMantleDuration( climbHeight );
		var duration = grabDuration + pullDuration;
		var grabEnd = grabDuration / duration;
		var previous = start;
		for ( var i = 1; i <= 24; ++i )
		{
			var next = SampleMantlePoint( start, hang, destPos, i / 24f, grabEnd, grabPoseEnd, grabClip, pullClip );
			var trace = host.TracePilotHull( previous, next );
			if ( trace.StartedSolid || trace.Hit ) return false;
			previous = next;
		}

		host.Wallrun.End( host );
		host.Wallhang.End( host, playDetachSound: false );
		host.Slide.End( host, playStopSound: false );
		IsActive = true;
		_start = start;
		_hang = hang;
		_high = high;
		_end = destPos;
		WallNormal = wallNormalFlat.Normal;
		_duration = duration;
		_grabDuration = grabDuration;
		_elapsed = _hangElapsed = 0f;
		_grabPoseEnd = grabPoseEnd;
		_hangLoopDuration = RetailDuration( host, "hang", Titanfall2PilotParkourRules.MantleHangLoopDuration );
		_grabRole = grabRole;
		_pullRole = pullRole;
		_grabClip = grabClip;
		_pullClip = pullClip;
		var immediatePull = _high && _grabDuration == 0f && Titanfall2PilotParkourRules.AcceptMantlePull( host.RawInput.x );
		IsLedgeHang = _high && _grabDuration == 0f && !immediatePull;
		_waitCompleted = immediatePull;
		_presentation = Titanfall2PilotTraversalPresentation.Begin( host, climbHeight );
		host.OnMantleStarted();
		host.Controller.Body.Velocity = Vector3.Zero;
		host.Controller.PreventGrounding( _duration + 0.05f );
		if ( !_high ) host.Parkour?.PlayWarmedMantleSound( host, host.Settings.SoundMantleMedium, host.Settings.SoundMantle3P );
		else if ( immediatePull ) host.Parkour?.PlayWarmedMantleSound( host, host.Settings.SoundMantleLow, host.Settings.SoundMantle3P );
		else if ( !IsLedgeHang ) host.Parkour?.PlayWarmedMantleSound( host, "mantle_extralow", host.Settings.SoundMantle3P );
		else host.Parkour?.PlayWarmedMantleSound( host, "mantle_idle" );
		host.SyncParkourState();
		return true;
	}

	internal bool TryVaultCancel( Titanfall2PilotMoveMode host, Rigidbody body )
	{
		if ( !host.HasJumpBuffered || _duration <= 0f || (_high ? !IsLedgeHang : Progress < 0.25f) )
			return false;

		var settings = host.Settings;
		host.ConsumeJumpBuffer();
		var fromHang = IsLedgeHang;
		var dir = fromHang ? WallNormal : host.EyeForwardFlat();
		Reset();
		_cooldownUntil = host.Settings.TraversalCooldown;
		host.ResetAirJumpAfterVault();
		host.ApplyPilotJump( dir * MathF.Max( settings.SprintSpeed, 280f )
			+ Vector3.Up * Titanfall2PilotParkourRules.JumpSpeedForHeight( settings.JumpHeight, settings.WorldGravity ), 0.15f );
		host.Parkour?.TriggerThrusterBurst( 0.9f );
		host.Parkour?.PlayJumpJetBurst();
		host.SyncParkourState();
		return true;
	}

	internal void Step( Titanfall2PilotMoveMode host, float dt )
	{
		var body = host.Controller.Body;
		var oldProgress = Progress;
		var holdPhase = _grabDuration / _duration;
		var stepDt = MathF.Max( dt, 0f );
		if ( IsLedgeHang )
		{
			// Raw forward input is intentional: camera yaw can look up to 90 deg left/right while holding.
			var ledge = host.TraceWallRay( _end + Vector3.Up * 5f, _end - Vector3.Up * 6f );
			if ( host.RawInput.x < -0.5f || !ledge.Hit || ledge.StartedSolid
				|| ledge.Normal.z < Titanfall2PilotParkourRules.WalkableNormalZ || Titanfall2PilotMoveMode.IsNoClimb( ledge )
				|| MathF.Abs( ledge.HitPosition.z - (_end.z - 2f) ) > 2f )
			{
				Abort( host );
				return;
			}
			if ( !Titanfall2PilotParkourRules.AcceptMantlePull( host.RawInput.x ) )
			{
				_hangElapsed += stepDt;
				body.Velocity = Vector3.Zero;
				return;
			}
			IsLedgeHang = false;
			_waitCompleted = true;
			host.Parkour?.PlayWarmedMantleSound( host, host.Settings.SoundMantleLow, host.Settings.SoundMantle3P );
			host.Controller.PreventGrounding( _duration * (1f - holdPhase) + 0.05f );
		}

		var rawNextElapsed = _elapsed + stepDt;
		if ( _high && !_waitCompleted && rawNextElapsed >= _grabDuration
			&& Titanfall2PilotParkourRules.AcceptMantlePull( host.RawInput.x ) )
		{
			// Holding W across the grab-to-pull boundary transitions straight into pull-up without pausing in hang.
			_waitCompleted = true;
			host.Parkour?.PlayWarmedMantleSound( host, host.Settings.SoundMantleLow, host.Settings.SoundMantle3P );
			host.Controller.PreventGrounding( MathF.Max( _duration - rawNextElapsed, 0f ) + 0.05f );
		}

		var cap = _high && !_waitCompleted ? holdPhase : 1f;
		var nextElapsed = MathF.Min( rawNextElapsed, _duration * cap );
		var progress = nextElapsed >= _duration * cap ? cap : nextElapsed / _duration;
		var steps = Math.Clamp( (int)MathF.Ceiling( (progress - oldProgress) * 24f ), 1, 24 );
		var previous = host.WorldPosition;
		for ( var i = 1; i <= steps; ++i )
		{
			var sample = float.Lerp( oldProgress, progress, i / (float)steps );
			var next = SampleMantlePoint( _start, _hang, _end, sample, holdPhase, _grabPoseEnd, _grabClip, _pullClip );
			var trace = host.TracePilotHull( previous, next );
			if ( trace.StartedSolid || trace.Hit ) { Abort( host ); return; }
			body.WorldPosition = next;
			host.WorldPosition = next;
			previous = next;
		}
		_elapsed = nextElapsed;
		body.Velocity = Vector3.Zero;

		if ( _high && !_waitCompleted && progress >= holdPhase )
		{
			IsLedgeHang = true;
			host.Parkour?.PlayWarmedMantleSound( host, "mantle_idle" );
			return;
		}
		if ( progress < 1f ) return;

		if ( _high ) host.Parkour?.PlayWarmedMantleSound( host, host.Settings.SoundLandDefault, mixGain: 0.48f );
		var forward = (_end - _start).WithZ( 0 );
		Reset();
		_cooldownUntil = host.Settings.TraversalCooldown;
		host.OnMantleCompleted();
		if ( forward.LengthSquared > 0.01f ) body.Velocity = forward.Normal * MathF.Min( host.Settings.SprintSpeed, 210f );
	}

	void Abort( Titanfall2PilotMoveMode host )
	{
		var away = WallNormal;
		Reset();
		_cooldownUntil = host.Settings.TraversalCooldown;
		host.Controller.PreventGrounding( 0.05f );
		host.Controller.Body.Velocity = away * 36f;
		host.SyncParkourState();
	}

	static Vector3 SampleMantlePoint( Vector3 start, Vector3 hang, Vector3 end, float progress, float grabEnd,
		float grabPoseEnd, Titanfall2PilotTraversalClip grabClip, Titanfall2PilotTraversalClip pullClip )
	{
		if ( grabEnd > 0f && progress < grabEnd )
		{
			var localT = Math.Clamp( progress / grabEnd, 0f, 1f );
			if ( grabClip is { HasRootMotion: true } )
			{
				var poseT = localT * Math.Clamp( grabPoseEnd, 0.01f, 1f );
				var endOffset = grabClip.SampleRootOffset( Math.Clamp( grabPoseEnd, 0.01f, 1f ) );
				return Titanfall2PilotParkourRules.SampleRootDrivenMantlePosition(
					start, hang, grabClip.SampleRootOffset( poseT ), endOffset, localT );
			}
			return Titanfall2PilotParkourRules.SampleMantlePath( start, hang, end, progress, grabEnd );
		}

		var pullT = grabEnd > 0f && grabEnd < 1f ? Math.Clamp( (progress - grabEnd) / (1f - grabEnd), 0f, 1f ) : Math.Clamp( progress, 0f, 1f );
		var pullStart = grabEnd > 0f ? hang : start;
		if ( pullClip is { HasRootMotion: true } )
		{
			return Titanfall2PilotParkourRules.SampleRootDrivenMantlePosition(
				pullStart, end, pullClip.SampleRootOffset( pullT ), pullClip.TotalRootOffset, pullT );
		}
		return Titanfall2PilotParkourRules.SampleMantlePath( start, hang, end, progress, grabEnd );
	}

	static float RetailDuration( Titanfall2PilotMoveMode host, string role, float fallback ) =>
		Titanfall2PilotTraversalPresentation.TryGetAuthoredClip( host, role, out var clip ) && float.IsFinite( clip.Duration ) && clip.Duration > 0f
			? clip.Duration : fallback;

	void StopPresentation()
	{
		if ( _presentation.IsValid() ) _presentation.Stop();
		_presentation = null;
	}
}
