internal static class Titanfall2PilotZiplineRules
{
	internal const float HandHeight = 64f;
	internal const float UseDistance = 96f;
	internal static bool IsValidSegment( Vector3 start, Vector3 end ) =>
		float.IsFinite( start.x ) && float.IsFinite( start.y ) && float.IsFinite( start.z )
		&& float.IsFinite( end.x ) && float.IsFinite( end.y ) && float.IsFinite( end.z )
		&& (end - start).Length >= 32f && (end - start).Length <= 32768f;

	internal static float ClosestFraction( Vector3 point, Vector3 start, Vector3 end )
	{
		var line = end - start;
		return line.LengthSquared <= 0.001f ? 0f : Math.Clamp( Vector3.Dot( point - start, line ) / line.LengthSquared, 0f, 1f );
	}

	internal static int ChooseDirection( Vector3 start, Vector3 end, Vector3 forward, float fraction ) =>
		fraction < 0.02f ? 1 : fraction > 0.98f ? -1 : Vector3.Dot( end - start, forward ) >= 0f ? 1 : -1;

	internal static float Advance( float fraction, int direction, float speed, float length, float dt ) =>
		Math.Clamp( fraction + Math.Sign( direction ) * MathF.Max( 0f, speed ) * MathF.Max( 0f, dt ) / MathF.Max( 1f, length ), 0f, 1f );

	internal static Vector3 RiderPosition( Vector3 start, Vector3 end, float fraction ) =>
		start + (end - start) * Math.Clamp( fraction, 0f, 1f ) - Vector3.Up * HandHeight;

	internal static bool CanReach( Vector3 eye, Vector3 start, Vector3 end ) =>
		IsValidSegment( start, end ) && eye.Distance( start + (end - start) * ClosestFraction( eye, start, end ) ) <= UseDistance;
}
