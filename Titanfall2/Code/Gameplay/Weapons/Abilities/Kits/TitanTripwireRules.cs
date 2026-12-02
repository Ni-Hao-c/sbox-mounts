internal static class Titanfall2TripwireRules
{
	internal const float FlightRadius = 6f;
	internal const float ColliderRadius = 18f;
	internal const float PlantNormalZ = 0.7f;
	internal const int MaxBounces = 6;
	const float CenterThrowPower = 900f;
	const float SideThrowPower = 1200f;
	const float MinimumDownwardDirection = -0.2f;
	const float ThrowPitchOffset = -8f;
	const float MaximumPowerPitch = 80f;

	internal static Vector3 LaunchVelocity( Vector3 aimDirection, int side )
	{
		var right = Vector3.Cross( aimDirection, Vector3.Up );
		var direction = aimDirection.WithZ( MathF.Min( aimDirection.z, MinimumDownwardDirection ) ) + right * side;
		var angles = Rotation.LookAt( direction ).Angles();
		angles.pitch += ThrowPitchOffset;
		var power = side == 0 ? CenterThrowPower : SideThrowPower;
		if ( angles.pitch < MaximumPowerPitch )
			power *= 1f + 2f * Math.Clamp( angles.pitch / MaximumPowerPitch, 0f, 1f );
		return angles.Forward * power;
	}

	internal static bool CanPlant( bool startedSolid, bool hitActor, bool hitMovablePhysics, float normalZ ) =>
		!startedSolid && !hitActor && !hitMovablePhysics && normalZ >= PlantNormalZ;
}
