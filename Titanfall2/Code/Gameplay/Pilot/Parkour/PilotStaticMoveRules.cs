/// <summary>
/// Pure Source/Quake TryPlayerMove geometric clip-plane math for static convex-hull sweep-and-slide.
/// Keeps static wall/slope/corner sliding bounce-free and unit-testable without a Scene.
/// </summary>
internal static class Titanfall2PilotStaticMoveRules
{
	internal const int MaxBumps = 4;
	internal const int MaxClipPlanes = 5;
	internal const float SurfaceStandoff = 0.03125f;
	internal const float SolidNudgeDistance = 0.0625f;
	internal const float GroundClearance = 1f;
	internal const float DuplicatePlaneDot = 0.999f;

	/// <summary>
	/// Projects velocity onto the plane defined by <paramref name="normal"/>, removing any inward component
	/// without adding bounce or altering tangential speed.
	/// </summary>
	internal static Vector3 ClipVelocity( Vector3 velocity, Vector3 normal )
	{
		if ( normal.LengthSquared < 0.0001f ) return velocity;
		var n = normal.Normal;
		var backoff = Vector3.Dot( velocity, n );
		if ( backoff < 0f )
			velocity -= n * backoff;
		var residual = Vector3.Dot( velocity, n );
		if ( residual < 0f )
			velocity -= n * residual;
		return velocity;
	}

	/// <summary>
	/// Projects overhanging ceiling normals horizontally while grounded so moving beneath an angled
	/// overhang slides laterally instead of jamming downward into the floor.
	/// </summary>
	internal static Vector3 NormalizeImpactNormal( Vector3 hitNormal, Vector3 groundNormal, bool grounded )
	{
		if ( hitNormal.LengthSquared < 0.0001f ) return Vector3.Up;
		var n = hitNormal.Normal;
		if ( !grounded || n.z >= -0.001f || groundNormal.LengthSquared < 0.5f ) return n;
		var g = groundNormal.Normal;
		var projected = n - g * Vector3.Dot( n, g );
		return projected.LengthSquared > 0.0001f ? projected.Normal : n;
	}

	/// <summary>
	/// Solves sliding velocity against accumulated static collision planes (up to 2-plane crease slide,
	/// zeroing in 3-plane corners or when clipped velocity would reverse against <paramref name="primalVelocity"/>).
	/// </summary>
	internal static Vector3 SolveSlideVelocity( Vector3 primalVelocity, Vector3 currentVelocity, ReadOnlySpan<Vector3> planes )
	{
		if ( planes.Length == 0 ) return currentVelocity;

		if ( planes.Length == 1 )
		{
			var single = ClipVelocity( currentVelocity, planes[0] );
			return Vector3.Dot( single, primalVelocity ) <= 0f ? Vector3.Zero : single;
		}

		for ( var i = 0; i < planes.Length; i++ )
		{
			var candidate = ClipVelocity( currentVelocity, planes[i] );
			var valid = true;
			for ( var j = 0; j < planes.Length; j++ )
			{
				if ( i != j && Vector3.Dot( candidate, planes[j] ) < -0.001f )
				{
					valid = false;
					break;
				}
			}

			if ( valid )
				return Vector3.Dot( candidate, primalVelocity ) <= 0f ? Vector3.Zero : candidate;
		}

		if ( planes.Length == 2 )
		{
			var crease = Vector3.Cross( planes[0], planes[1] );
			if ( crease.LengthSquared > 0.0001f )
			{
				var dir = crease.Normal;
				var alongCrease = dir * Vector3.Dot( currentVelocity, dir );
				return Vector3.Dot( alongCrease, primalVelocity ) <= 0f ? Vector3.Zero : alongCrease;
			}
		}

		return Vector3.Zero;
	}
}
