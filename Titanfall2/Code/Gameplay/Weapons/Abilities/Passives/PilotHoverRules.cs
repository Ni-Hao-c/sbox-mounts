/// <summary>Explicit s&box Hover adapter; retail exposes tuning, but native hover integration is not a script.</summary>
internal static class Titanfall2PilotHoverRules
{
	internal static bool CanActivate( bool equipped, bool airborne, bool aiming, bool conflict, float energy, bool exhausted ) =>
		equipped && airborne && aiming && !conflict && energy > 0f && !exhausted;

	internal static float ConsumeEnergy( float energy, float meterRate, float elapsed ) =>
		Math.Clamp( energy - MathF.Max( 0f, meterRate ) * MathF.Max( 0f, elapsed ), 0f, 1f );

	internal static Vector3 StepVelocity( Vector3 velocity, Vector3 wish, float airSpeed,
		float strafeScale, float horizontalTightness, float verticalTightness, float elapsed )
	{
		var dt = MathF.Max( 0f, elapsed );
		var target = wish.WithZ( 0 ) * airSpeed * MathF.Max( 0f, strafeScale );
		// Treat the authored tightness values as response time constants. This is an adapter,
		// not a claim that the retail native hover integrator has been reverse engineered.
		var horizontal = 1f - MathF.Exp( -dt / MathF.Max( 0.001f, horizontalTightness ) );
		var vertical = MathF.Exp( -dt / MathF.Max( 0.001f, verticalTightness ) );
		return (velocity.WithZ( 0 ) + (target - velocity.WithZ( 0 )) * horizontal).WithZ( velocity.z * vertical );
	}
}
