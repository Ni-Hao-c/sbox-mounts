/// <summary>Retail client 0x1801F1BD0 keyboard jump grace. This is a discrete direction press, not mouse steering.</summary>
internal static class Titanfall2PilotJumpSteeringRules
{
	internal const float FullStrengthUntil = .2f;
	internal const float ExpiresAfter = .5f;
	internal const float Strength = .7f;
	internal const float MaxSprintFraction = .7f;
	internal const int Forward = 8, Backward = 16, Left = 512, Right = 1024;
	internal const int DirectionMask = Forward | Backward | Left | Right;

	internal static int PressedDirections( int current, int previous ) => current & ~previous & DirectionMask;
	internal static Vector3 DigitalWish( int buttons, Rotation eyes )
	{
		var ahead = ((buttons & Forward) != 0 ? 1f : 0f) - ((buttons & Backward) != 0 ? 1f : 0f);
		var left = ((buttons & Left) != 0 ? 1f : 0f) - ((buttons & Right) != 0 ? 1f : 0f);
		var flatEyes = Rotation.FromYaw( eyes.Yaw() );
		return (flatEyes.Forward * ahead + flatEyes.Left * left).Normal;
	}
	internal static float Alpha( float sinceJump ) => sinceJump < 0f || sinceJump >= ExpiresAfter ? 0f
		: Strength * Math.Clamp( (ExpiresAfter - sinceJump) / (ExpiresAfter - FullStrengthUntil), 0f, 1f );

	internal static Vector3 Redirect( Vector3 velocity, Vector3 digitalWish, float sinceJump, float sprintSpeed, bool newlyPressed )
	{
		var alpha = Alpha( sinceJump );
		if ( !newlyPressed || alpha <= 0f || digitalWish.WithZ( 0 ).LengthSquared < .0001f ) return velocity;
		var flat = velocity.WithZ( 0 );
		var speed = flat.Length;
		if ( speed <= .0001f ) return velocity;
		var blended = flat / speed + (digitalWish.WithZ( 0 ).Normal - flat / speed) * alpha;
		// Native intentionally avoids renormalization at the near-opposite cancellation singularity.
		var candidate = blended.Length > .01f ? blended.Normal * speed : blended;
		var change = candidate - flat;
		var limit = MathF.Max( 0f, sprintSpeed ) * MaxSprintFraction;
		if ( change.Length > limit ) change = change.Normal * limit;
		return (flat + change).WithZ( velocity.z );
	}
}
