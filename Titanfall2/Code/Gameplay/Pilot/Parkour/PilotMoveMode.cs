using Sandbox.Movement;

/// <summary>
/// Active Sandbox MoveMode implementing Titanfall 2 Pilot parkour via composed state controllers:
/// Wallrun, Wallhang, Mantle, Slide, and Third-Person Citizen Pose.
/// Yields cleanly to SitMoveMode (Titans/chairs), NoclipMoveMode, and swimming.
/// </summary>
[Title( "Titanfall 2 Pilot MoveMode" ), Group( "Titanfall 2" )]
public sealed partial class Titanfall2PilotMoveMode : MoveMode
{
	const int ActivePriority = 40;
	// Native stance defaults; retail Pilot stand/crouch/sprint do not override them.
	const float GroundAccel = 2500f;
	const float GroundDecel = 1500f;
	const float JumpBufferSeconds = 0.13f;

	[Property] public Titanfall2PilotParkour Parkour { get; set; }

	internal Titanfall2PilotSettings Settings => Parkour.IsValid() ? Parkour.Settings : Titanfall2PilotSettings.RetailDefault;
	// PlayerController.BodyRadius is the full box width / capsule diameter; half-width is BodyRadius * 0.5f.
	internal float BodyHalfWidth => Math.Clamp( Controller.BodyRadius * 0.5f, 6f, 24f );
	internal float PilotHullHalfWidth => MathF.Max( 4f, BodyHalfWidth - 0.5f );

	// Composed movement state controllers.
	internal readonly Titanfall2PilotWallrunController Wallrun = new();
	internal readonly Titanfall2PilotWallhangController Wallhang = new();
	internal readonly Titanfall2PilotMantleController Mantle = new();
	internal readonly Titanfall2PilotSlideController Slide = new();
	internal readonly Titanfall2PilotStaticMoveController StaticMove = new();
	readonly Titanfall2PilotThirdPersonPoseController _thirdPersonPose = new();

	// Saved host hull geometry so Pilot mode applies retail 32x32 / 72u / 47u / 60u / 32u and restores cleanly.
	bool _hasSavedHostHull;
	bool _pilotHullApplied;
	float _savedBodyRadius;
	float _savedBodyHeight;
	float _savedDuckedHeight;
	float _savedEyeDistanceFromTop;
	float? _savedDuckedEyeDistanceFromTop;

	// Buffered frame-edge inputs so physics ticks never miss a tap.
	TimeSince _sinceJumpPressed = 10f;
	TimeSince _sinceDuckPressed = 10f;
	bool _jumpBuffered;
	bool _duckBuffered;
	bool _wasGrounded;
	float _peakFallSpeed, _freefallDownTime;
	bool _jetUsedThisAirtime, _freefallPlayed;

	// Jump & Double Jump coordination with PlayerController.InputJump.
	int _doubleJumpsRemaining = 1;
	TimeSince _sinceGrounded = 10f;
	bool _canCoyoteJump;
	bool _engineGroundJumpFired;
	bool _engineJumpWasSliding;
	bool _engineJumpSlideBoosted;
	float _engineJumpSlideBoostDelta;
	float _engineJumpSlideElapsed;
	bool _engineJumpFullyDucked;
	bool _engineJumpIsSkipping;
	Vector3 _engineJumpGroundNormal = Vector3.Up;
	bool _engineJumpWasWall;
	Vector3 _beforeEngineJumpVelocity;
	bool _applyingPilotJump;
	bool _jumpHeld;

	// Retail 0x1801F5500 m_duckState, 0x180200200 skip_time landing timestamp, and 0x180202090 walk-off wallrun guard.
	Titanfall2PilotDuckState _duckState;
	double _lastLandTime = double.NegativeInfinity;
	double _lastWalkOffTime = double.NegativeInfinity;

	// Shared wall cooldown / same-wall memory across Wallrun & Wallhang.
	TimeUntil _wallRepelUntil;
	bool _hasPreviousWall;
	Vector3 _prevWallNormal;
	Vector3 _prevWallPos;

	// Cached wish input for current fixed step.
	Vector3 _rawInput;
	Vector3 _wishDir;
	bool _wantsSprint;
	Vector3 _wallhangEyeTangent;
	float _wallhangEyeTime;

	internal Vector3 RawInput => _rawInput;
	internal Vector3 WishDir => _wishDir;
	internal bool HasJumpBuffered => _jumpBuffered;

	public override int Score( PlayerController controller )
	{
		if ( !Enabled || !controller.IsValid() ) return -100;
		Parkour ??= GetComponent<Titanfall2PilotParkour>();
		if ( Parkour is not { Equipped: true } ) return -100;
		if ( controller.IsSwimming ) return -100;
		if ( GetComponentInParent<ISitTarget>( false ) is not null ) return -100;
		return ActivePriority;
	}

	internal bool IsGrapplingActive => Parkour.IsValid() && Parkour.Tactical is { IsValid: true, IsGrappling: true };
	internal bool HasWallhangKit => GetComponent<Titanfall2PilotWallhangKit>() is { Equipped: true };
	internal bool WantsWallhang => HasWallhangKit && Controller.IsValid() && Controller.UseInputControls && Input.Down( "attack2" )
		&& !(Parkour.IsValid() && Parkour.YieldedToSandbox);
	public override bool AllowGrounding => !Wallrun.IsActive && !Wallhang.IsActive && !Mantle.IsActive && !IsGrapplingActive && !IsZiplining;
	public override bool AllowFalling => !Wallrun.IsActive && !Wallhang.IsActive && !Mantle.IsActive && !IsZiplining && !IsHovering;
	protected override bool SmoothInput => false;

	/// <summary>Required by PlayerController.CategorizeGround; base MoveMode returns false for every surface.</summary>
	public override bool IsStandableSurface( in SceneTraceResult result ) =>
		result.Normal.z >= Titanfall2PilotParkourRules.WalkableNormalZ;

	public override void OnModeBegin()
	{
		TryApplyPilotHullDimensions();
		ResetJumpSteering();
		_doubleJumpsRemaining = 1;
		_wasGrounded = Controller?.IsOnGround ?? false;
		ResetFreefallAudioGate();
		_canCoyoteJump = _wasGrounded;
		_engineGroundJumpFired = false;
		_engineJumpWasSliding = false;
		_engineJumpFullyDucked = false;
		_engineJumpIsSkipping = false;
		_engineJumpGroundNormal = Vector3.Up;
		_engineJumpWasWall = false;
		_duckState.Reset( Controller?.IsDucking ?? false );
		_lastLandTime = double.NegativeInfinity;
		_lastWalkOffTime = double.NegativeInfinity;
		_jumpHeld = Controller.UseInputControls && Input.Down( "jump" );
		ConsumeJumpBuffer();
		_rawInput = Vector3.Zero;
		_wallhangEyeTangent = Vector3.Zero;
		_wallhangEyeTime = 0f;
		Wallrun.Reset();
		Wallhang.Reset();
		Mantle.Reset();
		Slide.Reset();
		StaticMove.Reset();
		_thirdPersonPose.Reset();
		SyncParkourState();
	}

	public override void OnModeEnd( MoveMode next )
	{
		RestoreHostHullDimensions();
		ResetJumpSteering();
		ResetAdditionalMovement();
		_wallhangEyeTangent = Vector3.Zero;
		_wallhangEyeTime = 0f;
		Wallrun.End( this );
		Wallhang.End( this, playDetachSound: false );
		Slide.End( this, playStopSound: false );
		Mantle.Reset();
		StaticMove.Reset();
		_engineGroundJumpFired = false;
		_duckState.Reset();
		_lastLandTime = double.NegativeInfinity;
		_lastWalkOffTime = double.NegativeInfinity;
		_thirdPersonPose.Reset();
		Parkour?.ResetThirdPersonBodyVisual();
		SyncParkourState();
	}

	protected override void OnDisabled() => RestoreHostHullDimensions();

	protected override void OnDestroy() => RestoreHostHullDimensions();

	void TryApplyPilotHullDimensions()
	{
		if ( IsProxy || !Controller.IsValid() ) return;
		if ( !_hasSavedHostHull )
		{
			_savedBodyRadius = Controller.BodyRadius;
			_savedBodyHeight = Controller.BodyHeight;
			_savedDuckedHeight = Controller.DuckedHeight;
			_savedEyeDistanceFromTop = Controller.EyeDistanceFromTop;
			_savedDuckedEyeDistanceFromTop = Controller.DuckedEyeDistanceFromTop;
			_hasSavedHostHull = true;
		}

		if ( _pilotHullApplied ) return;

		var settings = Settings;
		var targetWidth = Math.Clamp( settings.HullWidth, 16f, 48f );
		var targetStandHeight = Math.Clamp( settings.StandHeight, 48f, 96f );
		var targetCrouchHeight = Math.Clamp( settings.CrouchHeight, 28f, targetStandHeight - 8f );
		var targetStandEyeFromTop = Math.Clamp( targetStandHeight - settings.StandViewHeight, 4f, 24f );
		var targetCrouchEyeFromTop = Math.Clamp( targetCrouchHeight - settings.CrouchViewHeight, 4f, 24f );

		var expandingWidth = targetWidth > Controller.BodyRadius + 0.1f;
		var expandingHeight = Controller.IsDucking
			? targetCrouchHeight > Controller.DuckedHeight + 0.1f
			: targetStandHeight > Controller.BodyHeight + 0.1f;
		if ( expandingWidth || expandingHeight )
		{
			var checkHalfWidth = MathF.Max( 4f, targetWidth * 0.5f - 0.25f );
			var checkHeight = MathF.Max( 24f, (Controller.IsDucking ? targetCrouchHeight : targetStandHeight) - 0.25f );
			var clearance = TraceBoxHull( WorldPosition, WorldPosition, checkHalfWidth, checkHeight );
			if ( clearance.StartedSolid || clearance.Hit ) return;
		}

		Controller.BodyRadius = targetWidth;
		Controller.BodyHeight = targetStandHeight;
		Controller.DuckedHeight = targetCrouchHeight;
		Controller.EyeDistanceFromTop = targetStandEyeFromTop;
		Controller.DuckedEyeDistanceFromTop = targetCrouchEyeFromTop;
		_pilotHullApplied = true;
	}

	void RestoreHostHullDimensions()
	{
		if ( !_hasSavedHostHull || !Controller.IsValid() ) return;
		Controller.BodyRadius = _savedBodyRadius;
		Controller.BodyHeight = _savedBodyHeight;
		Controller.DuckedHeight = _savedDuckedHeight;
		Controller.EyeDistanceFromTop = _savedEyeDistanceFromTop;
		Controller.DuckedEyeDistanceFromTop = _savedDuckedEyeDistanceFromTop;
		_hasSavedHostHull = false;
		_pilotHullApplied = false;
	}

	protected override void OnUpdate()
	{
		if ( IsProxy || !Controller.IsValid() || Controller.Mode != this || !Controller.UseInputControls ) return;
		ClampMantleEyeAngles();
		CaptureJumpInput();
		CaptureJumpSteeringInput();
		if ( Input.Pressed( Controller.DuckButton ) )
		{
			_duckBuffered = true;
			_sinceDuckPressed = 0f;
		}
	}

	internal void ClampMantleEyeAngles()
	{
		if ( IsProxy || !Controller.IsValid() || !Mantle.IsActive || Mantle.WallNormal.WithZ( 0 ).LengthSquared < 0.01f ) return;
		var angles = Controller.EyeAngles;
		var clamped = Titanfall2PilotParkourRules.ClampMantleViewYaw( angles.yaw, Mantle.WallNormal );
		if ( MathF.Abs( Angles.NormalizeAngle( clamped - angles.yaw ) ) > 0.001f )
			Controller.EyeAngles = angles.WithYaw( clamped );
	}

	void CaptureJumpInput()
	{
		if ( !Controller.UseInputControls ) return;
		var down = Input.Down( "jump" );
		if ( Input.Pressed( "jump" ) && !_jumpHeld )
		{
			_jumpBuffered = true;
			_sinceJumpPressed = 0f;
		}
		_jumpHeld = down;
	}

	public override void UpdateRigidBody( Rigidbody body )
	{
		if ( !body.IsValid() ) return;
		var dynamicSupport = Controller.IsOnGround && Controller.GroundIsDynamic;
		// Apply retail 600 u/s^2 gravity explicitly in AddVelocity for exact TF2 jump arcs,
		// wallrun gravity ramping, and zero-gravity ledge mantles; keep native gravity on dynamic bodies.
		body.Gravity = dynamicSupport;
		body.LinearDamping = 0f;
		body.AngularDamping = 1f;
		if ( Controller.FeetCollider.IsValid() && !dynamicSupport )
			Controller.FeetCollider.Friction = 0f;
	}

	public override Vector3 UpdateMove( Rotation eyes, Vector3 input )
	{
		var settings = Settings;
		var flatInput = input.WithZ( 0 );
		if ( flatInput.LengthSquared > 1f ) flatInput = flatInput.Normal;
		_rawInput = flatInput;

		var eyeFlat = Rotation.FromYaw( eyes.Yaw() );
		var worldWish = (eyeFlat * flatInput).WithZ( 0 );
		_wishDir = worldWish;

		var duckHeld = Controller.UseInputControls && Input.Down( Controller.DuckButton );
		var weaponModifier = GetComponent<BaseInventoryComponent>()?.ActiveItem as ITitanfall2WeaponMovementModifier;
		var weaponBlocksSprint = weaponModifier is { BlocksSprint: true };
		var weaponMoveScale = weaponModifier is not null ? Math.Clamp( weaponModifier.MoveSpeedScale, 0.2f, 1f ) : 1f;

		// The Jump Kit owns forward sprint intent; never alter the host controller RunByDefault setting.
		_wantsSprint = Titanfall2PilotParkourRules.WantsEquippedSprint( flatInput, duckHeld || Controller.IsDucking,
			Slide.IsActive || Mantle.IsActive || Wallhang.IsActive || IsZiplining || weaponBlocksSprint );

		var tactical = Parkour.IsValid() ? Parkour.Tactical : GetComponent<Titanfall2PilotTactical>();
		var emp = GetComponent<Titanfall2EmpStatus>();
		var empScale = emp is { IsValid: true } ? emp.MoveSpeedScale : 1f;
		var speedScale = (tactical is { IsValid: true } ? tactical.SpeedMultiplier : 1f) * empScale * weaponMoveScale;
		var wallScale = (tactical is { IsValid: true } ? tactical.WallrunSpeedMultiplier : 1f) * empScale;

		var targetSpeed = Wallrun.IsActive ? settings.WallrunMaxSpeedHorizontal * wallScale
			: Slide.IsActive ? MathF.Max( settings.SlideStopSpeed * speedScale, Controller.Velocity.WithZ( 0 ).Length )
			: Controller.IsDucking ? settings.CrouchSpeed * speedScale
			: _wantsSprint ? settings.SprintSpeed * speedScale
			: settings.WalkSpeed * speedScale;

		return worldWish * targetSpeed;
	}

	const float MaxMotionSubstepSeconds = 0.05f;

	/// <summary>
	/// PlayerController runs AddVelocity() -> BeginStep() -> PrePhysicsStep() -> physics -> PostPhysicsStep().
	/// Consume an attached wall jump before detachment, as in retail, then update current-tick movement state.
	/// </summary>
	public override void AddVelocity()
	{
		if ( !Controller.IsValid() || !Controller.Body.IsValid() ) return;
		var body = Controller.Body;
		var settings = Settings;
		var totalDt = MathF.Max( Time.Delta, 0.0001f );
		CaptureJumpInput();
		BeginJumpSteeringStep();
		if ( _jumpBuffered && _sinceJumpPressed > JumpBufferSeconds ) _jumpBuffered = false;

		if ( StepZiplineMovement( totalDt ) ) return;

		if ( _engineGroundJumpFired )
		{
			_engineGroundJumpFired = false;
			if ( _engineJumpWasWall && (Wallrun.IsActive || Wallhang.IsActive) )
			{
				body.Velocity = _beforeEngineJumpVelocity;
				ExecuteWallkick();
				return;
			}
			var jumpDt = MathF.Min( totalDt, MaxMotionSubstepSeconds );
			var preJump = _beforeEngineJumpVelocity.WithZ( _beforeEngineJumpVelocity.z - settings.Gravity * jumpDt * 0.5f );
			var jumped = _engineJumpWasSliding
				? Titanfall2PilotParkourRules.ComputeSlideJumpVelocity( preJump,
					_engineJumpSlideBoosted, _engineJumpSlideBoostDelta, _engineJumpSlideElapsed, settings,
					_engineJumpFullyDucked, _engineJumpIsSkipping, _engineJumpGroundNormal )
				: Titanfall2PilotParkourRules.ComputeGroundJumpVelocity( preJump, _engineJumpGroundNormal,
					settings.JumpHeight, _engineJumpIsSkipping, settings );
			RecordJumpForSteering();
			body.Velocity = FinishJumpTickVelocity( jumped, settings, jumpDt );
			_wasGrounded = false;
			_lastWalkOffTime = double.NegativeInfinity;
			Controller.PreventGrounding( 0.15f );
			RecordJetUse();
			Parkour?.NotifyMovementEvent( Titanfall2PilotMovementEventKind.Jump );
			Parkour?.PlayMovementSound( "human_jump_default" );
			Parkour?.PlayJumpJetBurst();
			SyncParkourState();
			return;
		}

		// Retail 0x1801f93c0 dispatches jump before 0x18020e7e0 can expire/drop the wall.
		if ( _jumpBuffered && !IsGrapplingActive && (Wallrun.IsActive || Wallhang.IsActive) )
		{
			ConsumeJumpBuffer();
			ExecuteWallkick();
			return;
		}

		// Grapple owns movement while pulling; nearby ledges must not start a second motor.
		if ( IsGrapplingActive )
		{
			Wallrun.End( this );
			Wallhang.End( this, playDetachSound: false );
			if ( Mantle.IsActive ) Mantle.Reset();
			Slide.End( this, playStopSound: false );
		}

		// Consume the full physics delta in bounded sub-steps so low tick rates (<20Hz) do not under-integrate.
		var remaining = totalDt;
		while ( remaining > 0.00001f )
		{
			var dt = MathF.Min( remaining, MaxMotionSubstepSeconds );
			remaining -= dt;
			if ( StepMotionSubstep( body, settings, dt ) )
				break;
		}
	}

	bool StepMotionSubstep( Rigidbody body, in Titanfall2PilotSettings settings, float dt )
	{
		UpdateParkourState( dt );
		ClampMantleEyeAngles();
		UpdateWallhangEyeAlignment( dt );
		if ( StepHoverMovement( dt ) ) return false;

		// Active Pilot Grapple drives sling/reel velocity; Jump or Crouch detaches with vertical pop.
		var tactical = Parkour.IsValid() ? Parkour.Tactical : GetComponent<Titanfall2PilotTactical>();
		if ( tactical is { IsValid: true, IsGrappling: true } && TryStepGrapple( tactical, body, settings, dt ) )
			return false;

		if ( Mantle.IsActive )
		{
			if ( !Mantle.TryVaultCancel( this, body ) )
				body.Velocity = Vector3.Zero;
			return true;
		}

		if ( Wallhang.IsActive )
		{
			if ( _jumpBuffered ) { ConsumeJumpBuffer(); ExecuteWallkick(); return true; }
			Wallhang.StepVelocity( this, body );
			return false;
		}

		if ( Wallrun.IsActive )
		{
			if ( _jumpBuffered ) { ConsumeJumpBuffer(); ExecuteWallkick(); return true; }
			Wallrun.StepVelocity( this, body, tactical, dt );
			return false;
		}

		var grounded = Controller.IsOnGround;
		var duckHeld = Controller.UseInputControls && Input.Down( Controller.DuckButton );

		if ( _jumpBuffered && TryExecuteBufferedJump( body, settings, grounded, dt ) )
			return true;

		if ( Slide.StepVelocity( this, body, grounded, duckHeld, dt ) )
			return false;

		if ( grounded )
		{
			StepGroundVelocity( body, dt );
		}
		else
		{
			body.Velocity = Titanfall2PilotParkourRules.StepAirVelocity(
				body.Velocity, _wishDir, settings.AirSpeed, settings.AirAcceleration, settings.Gravity, dt, ApplyJumpSteering );
		}
		return false;
	}

	public override void PrePhysicsStep()
	{
		if ( !Controller.IsValid() || Mantle.IsActive || Wallhang.IsActive || IsGrapplingActive || IsZiplining || IsHovering ) return;
		if ( Wallrun.IsActive )
		{
			Wallrun.TryGlideObstacle( this );
			StaticMove.Prepare( this, Time.Delta );
			return;
		}
		if ( Controller.IsOnGround )
			TrySteppingUp( Settings.StepHeight );
		StaticMove.Prepare( this, Time.Delta );
	}

	public override void PostPhysicsStep()
	{
		if ( !Controller.IsValid() || Mantle.IsActive || Wallhang.IsActive || IsZiplining ) return;
		StaticMove.Finish( this );
		if ( Wallrun.IsActive )
			Wallrun.StickToWall( this );
		else if ( !IsGrapplingActive && Controller.IsOnGround )
			StickToGround( Settings.StepHeight );
		SyncParkourState();
	}

	public override void OnJump()
	{
		if ( _applyingPilotJump ) return;
		var settings = Settings;
		var isGrounded = Controller.IsValid() && Controller.IsOnGround;
		// InputJump can fire immediately after CategorizeGround, before our landing-state update runs.
		// Replenish the airborne jump here and run landing slide acquisition so a landing-frame slide-hop
		// receives retail slide entry/boost instead of falling back to an ordinary standing jump.
		if ( isGrounded )
		{
			if ( !_wasGrounded )
			{
				_lastLandTime = Time.NowDouble;
				var duckHeld = Controller.UseInputControls && Input.Down( Controller.DuckButton );
				if ( duckHeld && !Slide.IsActive )
				{
					var landingRelative = UnprojectFromGroundPlane( Controller.Body.Velocity - Controller.GroundVelocity );
					if ( Titanfall2PilotParkourRules.CanStartSlide( landingRelative, EyeForwardFlat(), _wishDir, isLanding: true, settings ) )
						Slide.Start( this );
				}
			}
			GetComponent<Titanfall2PilotHoverKit>()?.ResetMotor( resetEnergy: true );
			_doubleJumpsRemaining = 1;
			_hasPreviousWall = false;
			_peakFallSpeed = 0f;
		}
		_lastWalkOffTime = double.NegativeInfinity;
		_engineGroundJumpFired = true;
		_engineJumpWasSliding = Slide.IsActive;
		_engineJumpSlideBoosted = Slide.HasActiveBoost;
		_engineJumpSlideBoostDelta = Slide.BoostDelta;
		_engineJumpSlideElapsed = Slide.ElapsedSinceStart;
		_engineJumpFullyDucked = _duckState.IsFullyDucked;
		_engineJumpIsSkipping = isGrounded && (Time.NowDouble - _lastLandTime) < Titanfall2PilotParkourRules.SkipTime;
		_engineJumpGroundNormal = isGrounded ? Controller.GroundNormal : Vector3.Up;
		_engineJumpWasWall = Wallrun.IsActive || Wallhang.IsActive;
		_beforeEngineJumpVelocity = isGrounded
			? UnprojectFromGroundPlane( Controller.Body.Velocity - Controller.GroundVelocity ) + Controller.GroundVelocity
			: Controller.Body.Velocity;
		_jumpHeld = true; // The host and frame/fixed input paths must share this press.
		Slide.End( this, playStopSound: false );
		ConsumeJumpBuffer();
		_canCoyoteJump = false;
	}

	Vector3 FinishJumpTickVelocity( Vector3 velocity, in Titanfall2PilotSettings settings, float dt )
	{
		var v = Titanfall2PilotParkourRules.ApplyAirAcceleration(
			velocity, _wishDir, settings.AirSpeed, settings.AirAcceleration, dt );
		v = ApplyWindowHint( ApplyJumpSteering( v ) );
		return v.WithZ( v.z - settings.Gravity * dt * 0.5f );
	}

	internal void ApplyPilotJump( Vector3 velocity, float preventGrounding,
		Titanfall2PilotMovementEventKind movementEvent = Titanfall2PilotMovementEventKind.Jump, float dt = 0f )
	{
		// Public Jump consumes the host's coyote allowance. Guard its OnJump callback, then
		// restore our exact velocity so host jump boost/clamping cannot change retail momentum.
		var stepDt = dt > 0f ? dt : Math.Clamp( Time.Delta, 0.0001f, MaxMotionSubstepSeconds );
		_applyingPilotJump = true;
		try { Controller.Jump( Vector3.Up ); }
		finally { _applyingPilotJump = false; }
		Controller.Body.Velocity = velocity;
		RecordJumpForSteering();
		Controller.Body.Velocity = FinishJumpTickVelocity( velocity, Settings, stepDt );
		_wasGrounded = false;
		_canCoyoteJump = false;
		_lastWalkOffTime = double.NegativeInfinity;
		// Jump's generic 0.2s lock must not override this Pilot action's own landing window.
		Controller.RestoreGrounding();
		Controller.PreventGrounding( preventGrounding );
		Controller.OnJumped();
		RecordJetUse();
		GetComponent<Titanfall2PilotHoverKit>()?.ResetAirtime();
		Parkour?.NotifyMovementEvent( movementEvent );
	}

	protected override void OnRotateRenderBody( SkinnedModelRenderer renderer )
	{
		if ( !renderer.IsValid() || !Controller.IsValid() ) return;
		_thirdPersonPose.RotateRenderBody( this, renderer, base.OnRotateRenderBody );
	}

	protected override void OnUpdateAnimatorVelocity( SkinnedModelRenderer renderer )
	{
		base.OnUpdateAnimatorVelocity( renderer );
		if ( !renderer.IsValid() || !Controller.IsValid() ) return;
		Titanfall2PilotThirdPersonPoseController.UpdateAnimatorVelocity( this, renderer, SetAnimatorParameter );
	}

	protected override void OnUpdateAnimatorState( SkinnedModelRenderer renderer )
	{
		base.OnUpdateAnimatorState( renderer );
		if ( !renderer.IsValid() || !Controller.IsValid() ) return;
		_thirdPersonPose.UpdateAnimatorState( this, renderer, SetAnimatorParameter, SetAnimatorParameter, SetAnimatorParameter );
	}

	bool TryStepGrapple( Titanfall2PilotTactical tactical, Rigidbody body, in Titanfall2PilotSettings settings, float dt )
	{
		if ( _jumpBuffered || _duckBuffered )
		{
			var isJump = _jumpBuffered;
			ConsumeJumpBuffer();
			_duckBuffered = false;
			tactical.DetachGrapple( impactJump: isJump );
			if ( isJump )
			{
				RecordJetUse();
				Parkour?.NotifyMovementEvent( Titanfall2PilotMovementEventKind.Jump );
				Parkour?.PlayJumpJetBurst();
			}
			SyncParkourState();
			return true;
		}

		if ( !tactical.StepGrappleMovement( body, _wishDir, Controller.EyeTransform.Forward, settings.Gravity, dt ) )
			return false;

		SyncParkourState();
		return true;
	}

	bool TryExecuteBufferedJump( Rigidbody body, in Titanfall2PilotSettings settings, bool grounded, float dt )
	{
		var canGroundJump = grounded || (_canCoyoteJump && _sinceGrounded <= settings.JumpGracePeriod);
		if ( Slide.IsActive && canGroundJump )
		{
			ConsumeJumpBuffer();
			_canCoyoteJump = false;
			var isSkipping = grounded && (Time.NowDouble - _lastLandTime) < Titanfall2PilotParkourRules.SkipTime;
			var groundNormal = grounded ? Controller.GroundNormal : Vector3.Up;
			var baseVel = grounded
				? UnprojectFromGroundPlane( body.Velocity - Controller.GroundVelocity ) + Controller.GroundVelocity
				: body.Velocity;
			baseVel.z -= settings.Gravity * dt * 0.5f;
			var hop = Titanfall2PilotParkourRules.ComputeSlideJumpVelocity(
				baseVel, Slide.HasActiveBoost, Slide.BoostDelta, Slide.ElapsedSinceStart, settings,
				_duckState.IsFullyDucked, isSkipping, groundNormal );
			Slide.ConsumeBoost();
			Slide.End( this, playStopSound: false );
			ApplyPilotJump( hop, 0.15f, dt: dt );
			Parkour?.PlayMovementSound( "human_jump_default" );
			Parkour?.PlayJumpJetBurst();
			SyncParkourState();
			return true;
		}

		if ( canGroundJump )
		{
			ConsumeJumpBuffer();
			_canCoyoteJump = false;
			var isSkipping = grounded && (Time.NowDouble - _lastLandTime) < Titanfall2PilotParkourRules.SkipTime;
			var groundNormal = grounded ? Controller.GroundNormal : Vector3.Up;
			var baseVel = grounded
				? UnprojectFromGroundPlane( body.Velocity - Controller.GroundVelocity ) + Controller.GroundVelocity
				: body.Velocity;
			baseVel.z -= settings.Gravity * dt * 0.5f;
			var jumped = Titanfall2PilotParkourRules.ComputeGroundJumpVelocity(
				baseVel, groundNormal, settings.JumpHeight, isSkipping, settings );
			ApplyPilotJump( jumped, 0.15f, dt: dt );
			_sinceGrounded = settings.JumpGracePeriod + 1f;
			Parkour?.PlayMovementSound( "human_jump_default" );
			Parkour?.PlayJumpJetBurst();
			SyncParkourState();
			return true;
		}

		if ( _doubleJumpsRemaining > 0 )
		{
			ConsumeJumpBuffer();
			_doubleJumpsRemaining--;
			_canCoyoteJump = false;
			var preVel = body.Velocity.WithZ( body.Velocity.z - settings.Gravity * dt * 0.5f );
			ApplyPilotJump( Titanfall2PilotParkourRules.ComputeDoubleJumpVelocity( preVel, _wishDir, settings ), 0.12f,
				Titanfall2PilotMovementEventKind.DoubleJump, dt );
			Parkour?.TriggerThrusterBurst( 1.2f );
			Parkour?.PlayJumpJetBurst( doubleJump: true );
			SyncParkourState();
			return true;
		}

		return false;
	}

	void UpdateParkourState( float dt )
	{
		if ( !_pilotHullApplied )
			TryApplyPilotHullDimensions();

		var settings = Settings;
		if ( _jumpBuffered && _sinceJumpPressed > JumpBufferSeconds ) _jumpBuffered = false;
		if ( _duckBuffered && _sinceDuckPressed > JumpBufferSeconds ) _duckBuffered = false;

		var grounded = Controller.IsOnGround && !Wallrun.IsActive && !Wallhang.IsActive && !Mantle.IsActive && !IsGrapplingActive;
		var duckHeld = Controller.UseInputControls && Input.Down( Controller.DuckButton );
		var forcedSlideDuck = Slide.IsActive
			&& Controller.Body.Velocity.WithZ( 0 ).LengthSquared > settings.SlideMaxStopSpeed * settings.SlideMaxStopSpeed;
		_duckState.Step( duckHeld || forcedSlideDuck, Slide.IsActive, dt );

		if ( grounded && !_wasGrounded )
		{
			_lastLandTime = Time.NowDouble;
			_lastWalkOffTime = double.NegativeInfinity;
			Parkour?.NotifyMovementEvent( Titanfall2PilotMovementEventKind.Land );
			_doubleJumpsRemaining = 1;
			_canCoyoteJump = true;
			_hasPreviousWall = false;
			if ( _peakFallSpeed > 220f )
			{
				Parkour?.TriggerLandingDip( _peakFallSpeed );
				Parkour?.PlayMovementSound(
					_peakFallSpeed > 420f ? settings.SoundGroundImpact : settings.SoundLandDefault,
					fallbackEvent: settings.SoundLandDefault );
			}
			_peakFallSpeed = 0f;

			var landingRelative = UnprojectFromGroundPlane( Controller.Body.Velocity - Controller.GroundVelocity );
			if ( duckHeld && !Slide.IsActive && Titanfall2PilotParkourRules.CanStartSlide(
				landingRelative, EyeForwardFlat(), _wishDir, isLanding: true, settings ) )
				Slide.Start( this );
		}
		else if ( !grounded && _wasGrounded )
		{
			// Stepped off a ledge without jumping (jumps clear _wasGrounded and _lastWalkOffTime).
			_lastWalkOffTime = Time.NowDouble;
		}

		if ( grounded )
		{
			_sinceGrounded = 0f;
			_canCoyoteJump = true;
			_peakFallSpeed = 0f;
		}
		else if ( -Controller.Body.Velocity.z > _peakFallSpeed )
		{
			_peakFallSpeed = -Controller.Body.Velocity.z;
		}
		_wasGrounded = grounded;
		UpdateFreefallAudioGate( grounded, dt );

		if ( Slide.IsActive )
		{
			Controller.UpdateDucking( true );
		}
		else if ( grounded && (_duckBuffered || duckHeld) )
		{
			var groundRelative = UnprojectFromGroundPlane( Controller.Body.Velocity - Controller.GroundVelocity );
			if ( Titanfall2PilotParkourRules.CanStartSlide( groundRelative, EyeForwardFlat(), _wishDir, isLanding: false, settings ) )
			{
				Slide.Start( this );
				Controller.UpdateDucking( true );
			}
		}

		// Compatibility cushion for hosts without Sandbox's separable fall-damage component.
		if ( Parkour is not { HasFallDamageProtection: true } && !grounded && !Wallrun.IsActive && !Wallhang.IsActive && !Mantle.IsActive
			&& Controller.Body.Velocity.z < -Titanfall2PilotParkourRules.FallCushionTriggerSpeed )
		{
			var dropDist = MathF.Abs( Controller.Body.Velocity.z ) * dt + 14f;
			var groundProbe = TracePilotHull( WorldPosition + Vector3.Up * 2f, WorldPosition - Vector3.Up * dropDist );
			if ( groundProbe.Hit && !groundProbe.StartedSolid && groundProbe.Normal.z >= Titanfall2PilotParkourRules.WalkableNormalZ )
			{
				var v = Controller.Body.Velocity;
				Controller.Body.Velocity = v.WithZ( Titanfall2PilotParkourRules.CushionFallSpeed( v.z ) );
			}
		}

		// State transitions: Mantle -> Wallhang -> Wallrun -> Ground/Air.
		// Same-wall repel is enforced per wall plane in IsSameWallBlocked, allowing instant dual-wall kicks.
		if ( Mantle.IsActive )
		{
			Wallrun.ClearPrediction();
			Mantle.Step( this, dt );
		}
		else if ( Wallhang.IsActive )
		{
			Wallrun.ClearPrediction();
			Wallhang.UpdateAttachment( this, dt );
		}
		else if ( Wallrun.IsActive )
		{
			Wallrun.ClearPrediction();
			Wallrun.UpdateAttachment( this, dt );
		}
		else if ( !grounded && !IsGrapplingActive )
		{
			if ( !Mantle.TryStart( this ) && !Wallhang.TryStart( this ) )
			{
				if ( Wallrun.TryStart( this ) )
					Wallrun.ClearPrediction();
				else
					Wallrun.UpdateTiltPrediction( this );
			}
			else
			{
				Wallrun.ClearPrediction();
			}
		}
		else
		{
			Wallrun.ClearPrediction();
		}

		Slide.UpdateBlend( dt );
		SyncParkourState();
	}

	internal void RecordJetUse()
	{
		_jetUsedThisAirtime = true;
		_freefallDownTime = 0f;
	}

	void ResetFreefallAudioGate()
	{
		_jetUsedThisAirtime = _freefallPlayed = false;
		_freefallDownTime = 0f;
	}

	void UpdateFreefallAudioGate( bool grounded, float dt )
	{
		if ( grounded ) { ResetFreefallAudioGate(); return; }
		if ( _jetUsedThisAirtime || _freefallPlayed || Parkour is not { IsValid: true, Equipped: true }
			|| Application.IsHeadless || Application.IsDedicatedServer || Controller.IsSwimming ) return;
		if ( Wallrun.IsActive || Wallhang.IsActive || Mantle.IsActive || IsGrapplingActive || IsZiplining || IsHovering
			|| Controller.Body.Velocity.z >= 0f ) { _freefallDownTime = 0f; return; }
		_freefallDownTime += MathF.Max( 0f, dt );
		var clearToHeight = false;
		if ( _freefallDownTime <= Titanfall2PilotParkourRules.FreefallSoundAutoplay )
		{
			var floor = TracePilotHull( WorldPosition, WorldPosition - Vector3.Up * Titanfall2PilotParkourRules.FreefallSoundHeight );
			clearToHeight = !floor.StartedSolid && !floor.Hit;
		}
		if ( Titanfall2PilotParkourRules.ShouldPlayFreefallSound( _jetUsedThisAirtime, _freefallPlayed, _freefallDownTime, clearToHeight ) )
			_freefallPlayed = Parkour.PlayFreefallJetSound( this );
	}

	void UpdateWallhangEyeAlignment( float dt )
	{
		if ( !Wallhang.IsActive || IsProxy )
		{
			_wallhangEyeTangent = Vector3.Zero;
			_wallhangEyeTime = 0f;
			return;
		}
		var angles = Controller.EyeAngles;
		var previous = _wallhangEyeTangent;
		var tangent = Titanfall2PilotParkourRules.MantleWallFacing( Wallhang.WallNormal, Rotation.FromYaw( angles.yaw ).Forward, previous );
		if ( tangent.LengthSquared < 0.5f ) return;
		_wallhangEyeTangent = tangent;
		var yaw = Rotation.LookAt( tangent ).Yaw();
		if ( previous.LengthSquared < 0.5f ) _wallhangEyeTime = MathF.Max( 0f, Settings.TraversalViewLerpInDuration );
		if ( _wallhangEyeTime > 0f || previous.LengthSquared < 0.5f )
		{
			angles.yaw += Angles.NormalizeAngle( yaw - angles.yaw ) * Math.Clamp( dt / MathF.Max( _wallhangEyeTime, dt ), 0f, 1f );
			_wallhangEyeTime = MathF.Max( 0f, _wallhangEyeTime - dt );
		}
		else
		{
			// Once caught, preserve free aim relative to the corner's changing tangent.
			angles.yaw += Angles.NormalizeAngle( yaw - Rotation.LookAt( previous ).Yaw() );
		}
		angles.yaw = Angles.NormalizeAngle( angles.yaw );
		Controller.EyeAngles = angles;
	}

	internal Vector3 ProjectToGroundPlane( Vector3 velocity )
	{
		if ( Controller.GroundIsDynamic ) return velocity + Controller.GroundVelocity;
		return Titanfall2PilotParkourRules.ProjectVelocityToGroundPlane( velocity, Controller.GroundNormal ) + Controller.GroundVelocity;
	}

	internal Vector3 UnprojectFromGroundPlane( Vector3 relativeVelocity )
	{
		if ( !Controller.IsOnGround || Controller.GroundIsDynamic ) return relativeVelocity;
		return Titanfall2PilotParkourRules.UnprojectVelocityFromGroundPlane( relativeVelocity, Controller.GroundNormal );
	}

	void StepGroundVelocity( Rigidbody body, float dt )
	{
		var relative = UnprojectFromGroundPlane( body.Velocity - Controller.GroundVelocity );
		var next = Titanfall2PilotParkourRules.StepGroundVelocity( relative, Controller.WishVelocity, GroundAccel, GroundDecel, dt );
		body.Velocity = ProjectToGroundPlane( next );
	}

	void ExecuteWallkick()
	{
		var settings = Settings;
		var dt = Math.Clamp( Time.Delta, 0.0001f, MaxMotionSubstepSeconds );
		var wasHanging = Wallhang.IsActive;
		var wallNormal = Wallhang.IsActive ? Wallhang.WallNormal : Wallrun.WallNormal;
		RecordPreviousWall( wallNormal );
		if ( Wallhang.IsActive ) Wallhang.End( this, playDetachSound: false );
		else Wallrun.End( this );

		_doubleJumpsRemaining = 1;
		_canCoyoteJump = false;
		_wallRepelUntil = settings.WallrunRepelTime;
		var kickBaseVelocity = wasHanging
			? Controller.Body.Velocity
			: Titanfall2PilotParkourRules.StripOutwardWallVelocity( Controller.Body.Velocity, wallNormal );
		kickBaseVelocity.z -= settings.Gravity * dt * 0.5f;
		ApplyPilotJump( Titanfall2PilotParkourRules.ComputeWallkickVelocity(
			kickBaseVelocity, wallNormal, _wishDir, Controller.EyeTransform.Forward, settings, wasHanging ), 0.16f,
			Titanfall2PilotMovementEventKind.WallJump, dt );
		Parkour?.TriggerThrusterBurst( 1.25f );
		Parkour?.PlayJumpJetBurst();
		SyncParkourState();
	}

	internal void BreakWallrunForMelee()
	{
		if ( !Wallrun.IsActive && !Wallhang.IsActive ) return;
		var wallNormal = Wallhang.IsActive ? Wallhang.WallNormal : Wallrun.WallNormal;
		RecordPreviousWall( wallNormal );
		if ( Wallhang.IsActive ) Wallhang.End( this, playDetachSound: false );
		else Wallrun.End( this );
		_wallRepelUntil = 0.22f;
		SyncParkourState();
	}

	// Internal controller hooks & thin reflection-compatible forwarders for Validation/PilotParkour.cs.
	bool TryStartWallrun() => Wallrun.TryStart( this );
	void StartSlide() => Slide.Start( this );
	void EndSlide( bool playStopSound ) => Slide.End( this, playStopSound );
	bool TryStartMantle() => Mantle.TryStart( this );

	internal bool IsWallrunBlockedByWalkOff =>
		(Time.NowDouble - _lastWalkOffTime) < Titanfall2PilotParkourRules.WalkOffWallrunBlockTime;
	internal void OnSlideStarted() => _duckState.OnSlideStarted();
	internal void OnWallAttached() { _doubleJumpsRemaining = 1; _canCoyoteJump = false; RecordJetUse(); }
	internal void OnMantleStarted()
	{
		_jumpBuffered = false;
		_canCoyoteJump = false;
		Parkour?.StopWallrunJetSound();
	}
	internal void OnMantleCompleted() { _doubleJumpsRemaining = 1; _hasPreviousWall = false; }
	internal void ResetAirJumpAfterVault() { _doubleJumpsRemaining = 1; }
	internal void ClearDuckBuffer() => _duckBuffered = false;
	internal void SetWallRepel( float seconds ) => _wallRepelUntil = seconds;
	internal bool IsSameWallBlocked( Vector3 normal ) =>
		Titanfall2PilotParkourRules.IsSameWallBlocked(
			_hasPreviousWall, _prevWallNormal, _prevWallPos, normal, WorldPosition, Settings,
			sameWallRepelActive: _wallRepelUntil > 0f );

	internal void RecordPreviousWall( Vector3 normal )
	{
		_hasPreviousWall = true;
		_prevWallNormal = normal;
		_prevWallPos = WorldPosition;
	}

	internal void ConsumeJumpBuffer()
	{
		_jumpBuffered = false;
		_sinceJumpPressed = 10f;
	}

	internal Vector3 EyeForwardFlat()
	{
		var fwd = Controller.EyeTransform.Forward.WithZ( 0 );
		return fwd.LengthSquared > 0.0001f ? fwd.Normal : WorldRotation.Forward.WithZ( 0 ).Normal;
	}

	internal SceneTraceResult TraceWallRay( Vector3 start, Vector3 end ) =>
		Titanfall2CollisionQueries.Run( Scene.Trace.Ray( start, end )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "projectile", "player" ), Titanfall2TraceMask.PlayerSolid );

	internal SceneTraceResult TraceWallSphere( Vector3 start, Vector3 end, float radius ) =>
		Titanfall2CollisionQueries.Run( Scene.Trace.Sphere( radius, start, end )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "projectile", "player" ), Titanfall2TraceMask.PlayerSolid );

	internal SceneTraceResult TraceWallBox( Vector3 start, Vector3 end, float halfWidth, float halfHeight )
	{
		var box = new BBox( new Vector3( -halfWidth, -halfWidth, -halfHeight ), new Vector3( halfWidth, halfWidth, halfHeight ) );
		return Titanfall2CollisionQueries.Run( Scene.Trace.Box( box, start, end )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "projectile", "player" ), Titanfall2TraceMask.PlayerSolid );
	}

	internal SceneTraceResult TracePilotHull( Vector3 start, Vector3 end ) =>
		TraceBoxHull( start, end, PilotHullHalfWidth, Math.Clamp( Controller.CurrentHeight - 2f, 28f, 96f ) );

	internal SceneTraceResult TracePhysicalHull( Vector3 start, Vector3 end ) =>
		TraceBoxHull( start, end, BodyHalfWidth, Math.Clamp( Controller.CurrentHeight, 28f, 96f ) );

	internal SceneTraceResult TraceStaticMoveHull( Vector3 start, Vector3 end, bool includeGroundClearance )
	{
		var height = Math.Clamp( Controller.CurrentHeight, 28f, 96f );
		var minZ = includeGroundClearance ? Titanfall2PilotStaticMoveRules.GroundClearance : 0f;
		var box = new BBox( new Vector3( -BodyHalfWidth, -BodyHalfWidth, minZ ), new Vector3( BodyHalfWidth, BodyHalfWidth, height ) );
		var phased = Parkour.IsValid() && Parkour.Tactical is { IsValid: true, IsPhaseActive: true };
		var query = Scene.Trace.Box( box, start, end ).IgnoreGameObjectHierarchy( GameObject );
		query = phased
			? query.WithoutTags( "trigger", "projectile", "player", "npc", "titan", Titanfall2PhaseDimension.RealspaceTag )
			: query.WithoutTags( "trigger", "projectile", "player" );
		return Titanfall2CollisionQueries.Run( query, Titanfall2TraceMask.PlayerSolid );
	}

	SceneTraceResult TraceBoxHull( Vector3 start, Vector3 end, float halfWidth, float height )
	{
		var box = new BBox( new Vector3( -halfWidth, -halfWidth, 0f ), new Vector3( halfWidth, halfWidth, height ) );
		var phased = Parkour.IsValid() && Parkour.Tactical is { IsValid: true, IsPhaseActive: true };
		var query = Scene.Trace.Box( box, start, end ).IgnoreGameObjectHierarchy( GameObject );
		query = phased
			? query.WithoutTags( "trigger", "projectile", "player", "npc", "titan", Titanfall2PhaseDimension.RealspaceTag )
			: query.WithoutTags( "trigger", "projectile", "player" );
		return Titanfall2CollisionQueries.Run( query, Titanfall2TraceMask.PlayerSolid );
	}

	internal static bool IsRunnableWallHit( in SceneTraceResult hit ) =>
		hit.Hit && !hit.StartedSolid && Titanfall2PilotParkourRules.IsValidWallNormal( hit.Normal ) && !IsNoClimb( hit );

	internal static bool IsNoClimb( in SceneTraceResult hit )
	{
		if ( hit.GameObject.IsValid() && hit.GameObject.Tags.Has( Titanfall2CollisionQueries.NoWallrunTag ) )
			return true;
		var source = hit.Collider?.Components.Get<Titanfall2CollisionSource>();
		return source is { HasEffectiveContents: true } && (source.EffectiveContents & (uint)Titanfall2Contents.NoClimb) != 0;
	}

	internal void SyncParkourState()
	{
		if ( !Parkour.IsValid() || !Controller.IsValid() ) return;
		var flatSpeed = Controller.Body.IsValid() ? Controller.Body.Velocity.WithZ( 0 ).Length : 0f;
		Parkour.IsWallrunning = Wallrun.IsActive;
		Parkour.IsWallhanging = Wallhang.IsActive;
		Parkour.WallrunSide = Wallrun.IsActive ? Wallrun.WallSide : Wallhang.IsActive ? Wallhang.WallSide : 0f;
		Parkour.WallNormal = Wallrun.IsActive ? Wallrun.WallNormal : Wallhang.IsActive ? Wallhang.WallNormal : Mantle.IsActive ? Mantle.WallNormal : Vector3.Zero;
		Parkour.IsSliding = Slide.IsActive;
		Parkour.SlideBlend = Slide.Blend;
		Parkour.SlideDirection = Slide.IsActive ? Slide.Direction : Parkour.SlideDirection;
		Parkour.IsMantling = Mantle.IsActive;
		Parkour.IsLedgeHanging = Mantle.IsLedgeHang;
		Parkour.MantleProgress = Mantle.Progress;
		Parkour.IsSprinting = _wantsSprint && Controller.IsOnGround && flatSpeed > Settings.WalkSpeed + 15f;
		Parkour.IsAirborne = !Controller.IsOnGround && !Wallrun.IsActive && !Wallhang.IsActive && !Mantle.IsActive;
		Parkour.HorizontalSpeed = flatSpeed;
		Parkour.DoubleJumpsRemaining = _doubleJumpsRemaining;
	}
}
