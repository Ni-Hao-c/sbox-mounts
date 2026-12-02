internal static class Titanfall2PhaseDashRules
{
	// mp_titanability_phase_dash.nut supplies an impulse; the mount retains its existing gravity and gait braking.
	internal const float InitialSpeed = 1000f;
	internal const float InitialLift = 200f;
	internal static float VerticalStep( float velocity, float dt ) => velocity * dt - 0.5f * Titanfall2TitanDriveRules.Gravity * dt * dt;
}

public sealed partial class Titanfall2TitanSeat
{
	[Property] public string CrouchAction { get; set; } = "duck";
	[Property] public string SprintAction { get; set; } = "run";
	[Sync( SyncFlags.FromHost )] public bool IsCrouched { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool IsSprinting { get; private set; }
	/// <summary>Smoothed cockpit posture, from fully standing (0) to crouched (1).</summary>
	public float CrouchAmount { get; private set; }
	/// <summary>Smoothed cockpit sprint presentation, independent of the movement multiplier.</summary>
	public float SprintAmount { get; private set; }
	public string EffectiveDefenseAction => Titanfall2TitanStanceRules.IsFreeDefenseBinding( DefenseAction, CrouchAction, SprintAction ) ? DefenseAction : null;
	public string EffectiveDefenseAltAction => Titanfall2TitanStanceRules.IsFreeDefenseBinding( DefenseAltAction, CrouchAction, SprintAction ) ? DefenseAltAction : null;

	bool _driveCrouchHeld;
	bool _driveSprintHeld;
	bool _driveAdsHeld;
	bool _driveInputCaptured;
	bool _driveInputYielded;
	bool _driveGrounded;
	bool _appliedCrouchCollider;
	Vector3 _drivePlanarVelocity;
	BoxCollider _driveCollider;
	Vector3 _standingColliderScale;
	Vector3 _standingColliderCenter;

	float StandingDriveSpeed => DriveSpeed > 1 ? DriveSpeed : Actor.IsValid() ? MathF.Max( 120f, Actor.MoveSpeed ) : 180f;
	Titanfall2TitanLocomotionProfile DriveProfile( Titanfall2TitanKit kit ) => Titanfall2TitanLocomotionProfile.For(
		kit?.Kit ?? Titanfall2TitanKit.Chassis.None,
		Actor.IsValid() && Actor.ModelPath?.Contains( "/titan_buddy.mdl", StringComparison.OrdinalIgnoreCase ) == true );

	internal float NominalGaitSpeed
	{
		get
		{
			if ( !IsCrouched && !IsSprinting || !Actor.IsValid() ) return StandingDriveSpeed;
			var profile = DriveProfile( Actor.GetComponent<Titanfall2TitanKit>() );
			return StandingDriveSpeed * profile.Gait( IsCrouched, IsSprinting ).Speed / profile.Walk.Speed;
		}
	}

	public override Transform CalculateEyeTransform( PlayerController controller )
	{
		var eye = base.CalculateEyeTransform( controller );
		var chassisRotation = Titanfall2TitanDriveRules.ResolveCameraChassisRotation(
			WorldRotation,
			Scene?.IsFixedUpdate == true,
			_hasTurnTarget,
			_turnStartRotation,
			_turnTargetRotation,
			Time.NowDouble,
			_turnInterpEndTime );
		eye.Rotation = chassisRotation * controller.EyeAngles.ToRotation();
		// Same eye origin for the existing cockpit, camera and targeting ray; no second camera offset needed.
		var crouchDrop = Titanfall2TitanStanceRules.RetailCrouchEyeDrop * ActorDriveHeightScale();
		var sprintDrop = Titanfall2TitanStanceRules.RetailSprintEyeDrop * SprintAmount;
		eye.Position -= Vector3.Up * MathX.Lerp( sprintDrop, crouchDrop, CrouchAmount );
		return eye;
	}

	float ActorDriveHeightScale() => Actor.IsValid() ? MathF.Max( 24, Actor.BodyHeight - 2 ) / 235f : 1f;

	BBox DriveHull( bool crouched )
	{
		var radius = MathF.Max( 4, Actor.BodyRadius - 2 );
		var height = MathF.Max( 24, Actor.BodyHeight - 2 );
		if ( crouched ) height *= Titanfall2TitanStanceRules.RetailCrouchHullScale;
		return new( new Vector3( -radius, -radius, 0 ), new Vector3( radius, radius, height ) );
	}

	bool HasStandingClearance()
	{
		var standing = DriveHull( false );
		var crouched = DriveHull( true );
		// Overlap just the additional headroom, not the floor-contacting foot of the box.
		var origin = WorldPosition + Vector3.Up * Titanfall2TitanStanceRules.MoveHullLift;
		// Include the real collider footprint if it is a little wider than the movement skin.
		var margin = _driveCollider.IsValid() ? MathF.Max( 0, MathF.Max( _standingColliderScale.x, _standingColliderScale.y ) * 0.5f - standing.Maxs.x ) : 0;
		var extents = new Vector3( margin, margin, 0 );
		var headroom = new BBox( standing.Mins.WithZ( crouched.Maxs.z - Titanfall2TitanStanceRules.MoveHullLift ) - extents, standing.Maxs + extents );
		var hit = TraceHull( headroom, origin, origin, DrivingMask );
		return !hit.StartedSolid && !hit.Hit;
	}

	void SetDriveCrouched( bool crouched )
	{
		if ( IsCrouched != crouched ) IsCrouched = crouched;
		SyncDriveColliderStance( IsCrouched );
	}

	void SyncDriveColliderStance( bool crouched )
	{
		if ( _appliedCrouchCollider == crouched ) return;
		if ( crouched )
		{
			if ( !Actor.IsValid() ) return;
			// The normal actor prefab has a root BoxCollider for external queries/damage.
			// Keep its bottom fixed, and do not mutate the actor's authored BodyHeight or nav settings.
			_driveCollider = Actor.GetComponent<BoxCollider>();
			if ( !_driveCollider.IsValid() ) return;
			_standingColliderScale = _driveCollider.Scale;
			_standingColliderCenter = _driveCollider.Center;
			var height = _standingColliderScale.z * Titanfall2TitanStanceRules.RetailCrouchHullScale;
			_driveCollider.Scale = _standingColliderScale.WithZ( height );
			_driveCollider.Center = _standingColliderCenter - Vector3.Up * ((_standingColliderScale.z - height) * 0.5f);
			_appliedCrouchCollider = true;
		}
		else
		{
			if ( _driveCollider.IsValid() )
			{
				_driveCollider.Scale = _standingColliderScale;
				_driveCollider.Center = _standingColliderCenter;
			}
			_driveCollider = null;
			_appliedCrouchCollider = false;
		}
	}

	bool TryStandForInteraction()
	{
		if ( !IsCrouched ) return true;
		if ( !HasStandingClearance() ) return false;
		SetDriveCrouched( false );
		CrouchAmount = 0;
		return true;
	}

	internal void ApplyKnockbackImpulse( Vector3 impulse )
	{
		if ( !Networking.IsHost || IsProxy || !impulse.IsFinite ) return;
		_drivePlanarVelocity += impulse.WithZ( 0f );
		if ( impulse.z > 0f ) _verticalVelocity = MathF.Max( _verticalVelocity, impulse.z );
	}

	void StopDriveLocomotion( bool releaseStance )
	{
		IsDriving = false;
		DriveVelocity = Vector3.Zero;
		IsSprinting = false;
		SprintAmount = 0;
		_driveGrounded = false;
		_drivePlanarVelocity = Vector3.Zero;
		_hasTurnTarget = false;
		_driveCrouchHeld = _driveSprintHeld = _driveAdsHeld = _driveInputCaptured = _driveInputYielded = false;
		if ( !releaseStance ) return;
		// On emergency detaches, never grow the surviving chassis through a low roof.
		if ( IsCrouched && (!Actor.IsValid() || Actor.Dead || HasStandingClearance()) ) SetDriveCrouched( false );
		CrouchAmount = IsCrouched ? 1f : 0f;
	}

	void BeginPhaseDash( PlayerController pilot )
	{
		var input = Input.AnalogMove.WithZ( 0 );
		var direction = input.LengthSquared > 0.01f ? input.Normal : Vector3.Forward;
		_dashDirection = Rotation.FromYaw( pilot.EyeTransform.Rotation.Yaw() ) * direction;
		_drivePlanarVelocity = _dashDirection * Titanfall2PhaseDashRules.InitialSpeed;
		_verticalVelocity = Titanfall2PhaseDashRules.InitialLift;
		_dashTime = 0;
		_driveGrounded = false;
		_phaseDashActive = true;
	}

	void TickDriveLocomotion( PlayerController pilot, Titanfall2TitanKit kit )
	{
		var dt = Time.Delta;
		var core = Actor.GetComponent<Titanfall2TitanCore>();
		var hovering = kit is { IsHovering: true } || core is { FlightCoreActive: true };
		var dashing = _phaseDashActive || _dashTime > 0;
		var yielded = _driveInputYielded;
		var captured = _driveInputCaptured;
		var input = yielded ? Vector3.Zero : Input.AnalogMove.WithZ( 0 );
		if ( !input.IsFinite || input.LengthSquared < 0.01f ) input = Vector3.Zero;
		var crouchHeld = yielded ? IsCrouched
			: captured ? _driveCrouchHeld : !string.IsNullOrWhiteSpace( CrouchAction ) && Input.Down( CrouchAction );
		var sprintHeld = !yielded && (captured ? _driveSprintHeld : !string.IsNullOrWhiteSpace( SprintAction ) && Input.Down( SprintAction ));
		var adsHeld = !yielded && (captured ? _driveAdsHeld : Input.Down( "attack2" ));
		var firing = !yielded && Input.Down( "attack1" );
		var groundGaitAllowed = _driveGrounded && !dashing && !hovering && kit is not { IsPhasing: true };
		var canStand = !IsCrouched || (!crouchHeld && HasStandingClearance());
		SetDriveCrouched( Titanfall2TitanStanceRules.ResolveCrouch( IsCrouched, crouchHeld, groundGaitAllowed, canStand ) );
		CrouchAmount = Titanfall2TitanStanceRules.StepAmount( CrouchAmount, IsCrouched, 0.22f, dt );

		var eyeYaw = Rotation.FromYaw( pilot.EyeTransform.Rotation.Yaw() );
		var sprintBlocked = !groundGaitAllowed || IsCrouched || adsHeld || firing || Actor.Reloading
			|| kit is { PrimaryZoomFraction: > 0.1f } or { BlocksTitanPrimary: true }
			|| core is { BlocksPrimary: true, SwordCoreActive: false };
		var wantsSprint = Titanfall2TitanStanceRules.WantsSprint( input, sprintHeld, sprintBlocked );
		var sprint = false;
		if ( _phaseDashActive )
		{
			var moved = TryDrive( _drivePlanarVelocity * dt );
			_drivePlanarVelocity = moved ? DriveVelocity.WithZ( 0 ) : Vector3.Zero;
			// Phase grants an impulse, not a timed dash. Landing returns the remaining momentum to normal gait braking.
			if ( _driveGrounded ) _phaseDashActive = false;
		}
		else if ( dashing )
		{
			_drivePlanarVelocity = Vector3.Zero;
			var chassis = kit?.Kit ?? Titanfall2TitanKit.Chassis.None;
			var dashSpeed = Titanfall2TitanDriveRules.ChassisDashSpeed( chassis );
			if ( !TryDrive( _dashDirection * (dashSpeed * dt) ) ) _dashTime = 0;
		}
		else
		{
			_phaseDashActive = false;
			var profile = DriveProfile( kit );
			var scale = StandingDriveSpeed / profile.Walk.Speed;
			var multiplier = kit.IsValid() ? kit.CurrentMoveSpeedMultiplier : 1;
			var direction = (eyeYaw * input).Normal;
			var throttle = MathF.Min( 1, input.Length );
			var walkSpeed = StandingDriveSpeed * multiplier;
			// Set off at the normal gait's acceleration, then build the extra sprint speed.
			sprint = wantsSprint && Titanfall2TitanStanceRules.ReachedWalkPace( _drivePlanarVelocity, direction, walkSpeed );
			var gait = profile.Gait( IsCrouched, sprint );
			var desiredSpeed = gait.Speed * scale * multiplier * throttle;
			// Retail mp_titanability_hover.nut:40,63,133 & mp_titancore_flight_core.nut:29,118: cap horizontal speed (higher with Viper Thrusters).
			var viper = kit is { HasViperThrusters: true };
			if ( core is { FlightCoreActive: true } ) desiredSpeed = MathF.Min( desiredSpeed, viper ? 280f : 200f );
			else if ( kit is { IsHovering: true } ) desiredSpeed = MathF.Min( desiredSpeed, viper ? 320f : 250f );
			var desired = yielded ? Vector3.Zero : direction * desiredSpeed;
			var rates = !IsCrouched && !sprint && _drivePlanarVelocity.Length > walkSpeed + 1 ? profile.Sprint : gait;
			var velocity = Titanfall2TitanStanceRules.StepVelocity( _drivePlanarVelocity, desired, rates, scale, dt );
			TryDrive( velocity * dt );
			_drivePlanarVelocity = DriveVelocity.WithZ( 0 );
		}
		IsSprinting = sprint && _driveGrounded && Vector3.Dot( DriveVelocity, eyeYaw.Forward ) > 8;
		SprintAmount = Titanfall2TitanStanceRules.StepAmount( SprintAmount, IsSprinting, IsSprinting ? 1f : 0.3f, dt );
	}
}
