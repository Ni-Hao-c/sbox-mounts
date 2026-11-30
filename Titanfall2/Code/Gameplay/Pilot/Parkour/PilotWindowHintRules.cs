/// <summary>
/// Pure trajectory-adjustment rules for retail window_hint_* assistance (0x1801fc150).
/// Computes a bounded velocity nudge toward a detected window opening without teleporting origin.
/// </summary>
internal static class Titanfall2PilotWindowHintRules
{
	// Retail client.dll convar defaults (0x1808667f0..0x1808668f0).
	internal const float LookaheadTime = 0.8f;
	internal const float MaxHorzVelChangeDot = 0.966f;
	internal const float MaxVelChangeUp = 80f;
	internal const float MaxVelChangeDown = 150f;
	internal const float MinHorzVel = 100f;
	internal const float MinDistance = 20f;
	internal const float MaxProbeDistance = 260f;

	/// <summary>
	/// Computes a bounded ballistic velocity adjustment that guides a jumping pilot through
	/// <paramref name="openingCenter"/> within retail lookahead and delta-v limits.
	/// </summary>
	internal static bool TryComputeAdjustedVelocity( Vector3 origin, Vector3 velocity, Vector3 openingCenter,
		Vector3 eyeForward, float gravity, out Vector3 adjusted )
	{
		adjusted = velocity;
		if ( !origin.IsFinite || !velocity.IsFinite || !openingCenter.IsFinite || gravity <= 0f )
			return false;

		var deltaXY = (openingCenter - origin).WithZ( 0f );
		var distXY = deltaXY.Length;
		if ( distXY < MinDistance || distXY > MaxProbeDistance )
			return false;

		var targetDir = deltaXY / distXY;
		var flatVel = velocity.WithZ( 0f );
		var horzSpeed = flatVel.Length;

		// Require either existing velocity or look direction to align within the retail ~15° cone.
		var refDir = horzSpeed >= MinHorzVel
			? flatVel / horzSpeed
			: eyeForward.WithZ( 0f ).LengthSquared > 0.0001f ? eyeForward.WithZ( 0f ).Normal : Vector3.Zero;
		if ( refDir.LengthSquared < 0.5f || Vector3.Dot( refDir, targetDir ) < MaxHorzVelChangeDot )
			return false;

		var targetHorzSpeed = MathF.Max( horzSpeed, MinHorzVel );
		var timeToOpening = distXY / targetHorzSpeed;
		if ( timeToOpening < 0.04f || timeToOpening > LookaheadTime )
			return false;

		var deltaZ = openingCenter.z - origin.z;
		var requiredZ = (deltaZ + 0.5f * gravity * timeToOpening * timeToOpening) / timeToOpening;
		var deltaVz = requiredZ - velocity.z;
		if ( deltaVz > MaxVelChangeUp || deltaVz < -MaxVelChangeDown )
			return false;

		adjusted = targetDir * targetHorzSpeed + Vector3.Up * requiredZ;
		return true;
	}
}
