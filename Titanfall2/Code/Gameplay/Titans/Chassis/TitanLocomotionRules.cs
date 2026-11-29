using Chassis = Titanfall2TitanKit.Chassis;

internal readonly record struct Titanfall2TitanGait( float Speed, float Acceleration, float Deceleration );

internal readonly record struct Titanfall2TitanLocomotionProfile( Titanfall2TitanGait Walk, Titanfall2TitanGait Sprint, Titanfall2TitanGait Crouch )
{
	// Retail players/mp/titan_{atlas,ogre,stryder,buddy}.set. Preserve the mount's
	// configured standing drive speed; use retail ratios for the other gaits and rates.
	internal static Titanfall2TitanLocomotionProfile For( Chassis chassis, bool buddy = false ) => (chassis, buddy) switch
	{
		(_, true) => new( new( 280, 900, 1500 ), new( 420, 120, 400 ), new( 150, 200, 500 ) ),
		(Chassis.Legion or Chassis.Scorch, _) => new( new( 210, 380, 1200 ), new( 310, 180, 600 ), new( 112, 150, 375 ) ),
		(Chassis.Ronin or Chassis.Northstar, _) => new( new( 270, 1000, 1800 ), new( 400, 150, 600 ), new( 187, 250, 625 ) ),
		_ => new( new( 250, 900, 1500 ), new( 380, 120, 700 ), new( 150, 200, 500 ) )
	};

	internal Titanfall2TitanGait Gait( bool crouched, bool sprinting ) => crouched ? Crouch : sprinting ? Sprint : Walk;
}

internal static class Titanfall2TitanStanceRules
{
	internal const float RetailCrouchHullScale = 140f / 235f;
	internal const float RetailCrouchEyeDrop = 185f - 125f;
	internal const float RetailSprintEyeDrop = 25f;
	internal const float MoveHullLift = 4f;

	internal static bool IsFreeDefenseBinding( string action, string crouch, string sprint ) =>
		!string.IsNullOrWhiteSpace( action ) && !string.Equals( action, crouch, StringComparison.OrdinalIgnoreCase )
		&& !string.Equals( action, sprint, StringComparison.OrdinalIgnoreCase );

	internal static bool ResolveCrouch( bool crouched, bool wantsCrouch, bool canEnterCrouch, bool canStand ) =>
		crouched ? wantsCrouch || !canStand : wantsCrouch && canEnterCrouch;

	internal static bool WantsSprint( Vector3 input, bool held, bool blocked ) =>
		held && !blocked && input.IsFinite && input.x >= 0.7f && input.x >= MathF.Abs( input.y );

	internal static bool ReachedWalkPace( Vector3 velocity, Vector3 direction, float walkSpeed ) =>
		Vector3.Dot( velocity, direction ) >= walkSpeed - 0.5f;

	internal static Vector3 StepVelocity( Vector3 current, Vector3 desired, Titanfall2TitanGait gait, float rateScale, float dt )
	{
		var delta = desired - current;
		var accelerating = Vector3.Dot( current, delta ) >= 0;
		var step = (accelerating ? gait.Acceleration : gait.Deceleration) * rateScale * dt;
		return delta.LengthSquared <= step * step ? desired : current + delta.Normal * step;
	}

	internal static float StepAmount( float current, bool active, float seconds, float dt ) => active
		? MathF.Min( 1, current + dt / seconds ) : MathF.Max( 0, current - dt / seconds );
}
