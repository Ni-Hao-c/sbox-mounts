/// <summary>Bounded continuation of an existing wall contact, not a wall acquisition or movement motor.</summary>
internal static class Titanfall2PilotWallAdhesion
{
	// s&box PlayerController's trace separation. Numerical boundary tolerance only, not a grab range.
	const float TraceSeparation = 0.03125f;
	const float DirectionEpsilon = 0.00001f; // Unit-vector dot roundoff only.

	internal readonly record struct Contact( Collider Collider, PhysicsBody Body, Vector3 Point, Vector3 Normal )
	{
		internal Vector3 FlatNormal => Normal.WithZ( 0 ).Normal;
		internal bool HasSupport => Collider.IsValid() || Body.IsValid();

		internal bool IsSameSupport( in Contact other ) => Collider.IsValid() || other.Collider.IsValid()
			? Collider.IsValid() && Collider == other.Collider
			: Body.IsValid() && Body == other.Body;
	}

	internal static bool TryGetContact( in SceneTraceResult hit, float radius, float maxDistance, out Contact contact )
	{
		contact = default;
		if ( !Titanfall2PilotMoveMode.IsRunnableWallHit( hit ) ) return false;
		var normal = hit.Normal.Normal;
		// A sphere trace ends at the sphere center. A ray has radius zero.
		var point = hit.EndPosition - normal * radius;
		var offset = hit.StartPosition - point;
		var distance = offset.Length;
		if ( !(distance > TraceSeparation && distance <= maxDistance) || !(Vector3.Dot( offset, normal ) > 0f) ) return false;
		contact = new( hit.Collider, hit.Body, point, normal );
		return contact.HasSupport;
	}

	internal static bool IsLocalConvexTurn( Vector3 previousNormal, Vector3 candidateNormal, Vector3 delta, Vector3 travel,
		float minCos, float maxDistance )
	{
		var angle = Vector3.Dot( previousNormal, candidateNormal );
		var deltaSq = delta.LengthSquared;
		if ( !(angle >= minCos && angle < 1f) || !(deltaSq <= maxDistance * maxDistance) ) return false;
		var previousPlane = Vector3.Dot( delta, previousNormal );
		var nextPlane = Vector3.Dot( -delta, candidateNormal );
		// Both samples must be on or behind the other's outward plane, with positive evidence of a bend.
		if ( previousPlane > TraceSeparation || nextPlane > TraceSeparation
			|| MathF.Min( previousPlane, nextPlane ) >= -TraceSeparation ) return false;
		return travel.LengthSquared < 0.5f || Vector3.Dot( candidateNormal, travel ) > 0f;
	}

	internal static bool IsSameContactColumn( in Contact previous, in Contact candidate ) =>
		(candidate.Point - previous.Point).WithZ( 0 ).LengthSquared <= TraceSeparation * TraceSeparation
		&& Vector3.Dot( previous.FlatNormal, candidate.FlatNormal ) >= 1f - DirectionEpsilon;

	internal static bool HasLocalBridge( Titanfall2PilotMoveMode host, in Contact previous, in Contact candidate, float maxDistance )
	{
		if ( !previous.IsSameSupport( candidate ) ) return false;
		var delta = candidate.Point - previous.Point;
		if ( delta.WithZ( 0 ).LengthSquared > maxDistance * maxDistance ) return false;
		var outward = (previous.Normal + candidate.Normal).Normal;
		if ( outward.LengthSquared < 0.5f ) return false;
		// s&box adapter: the midpoint of a convex chord is inside or on the same support.
		// A second sample here rejects hopping across empty seams on compound/world colliders.
		var middle = candidate.Point - delta * 0.5f;
		var hit = host.TraceWallRay( middle + outward * (maxDistance - TraceSeparation), middle - outward * TraceSeparation );
		return TryGetContact( hit, 0f, maxDistance, out var bridge ) && candidate.IsSameSupport( bridge )
			&& Vector3.Dot( bridge.Normal, outward ) >= host.Settings.WallrunAngleChangeMinCos
			&& Vector3.Dot( bridge.Point - previous.Point, previous.Normal ) <= TraceSeparation
			&& Vector3.Dot( bridge.Point - candidate.Point, candidate.Normal ) <= TraceSeparation;
	}

	internal static bool TryProbeAround( Titanfall2PilotMoveMode host, Vector3 origin, in Contact previous,
		Vector3 wallNormal, Vector3 travel, float maxDistance, out Contact candidate, bool bothDirections = false )
	{
		candidate = default;
		if ( !previous.HasSupport || travel.LengthSquared < 0.5f || !(maxDistance > TraceSeparation) ) return false;
		// Native 0x18020E2B0 uses a shaped proximity cast, not these rays. This limited ray fallback
		// adapts s&box's wall contacts when the straight side probe misses a curved/faceted exterior.
		// Probe toward the last witness, then one trailing diagonal at the native angle limit.
		var oldNormal = previous.FlatNormal;
		var tangent = Titanfall2PilotParkourRules.WallTangent( oldNormal, travel );
		var minCos = host.Settings.WallrunAngleChangeMinCos;
		var sideSin = MathF.Sqrt( MathF.Max( 0f, 1f - minCos * minCos ) );
		var witnessOffset = (previous.Point - origin).WithZ( 0 );
		ReadOnlySpan<Vector3> directions =
		[
			witnessOffset.LengthSquared <= maxDistance * maxDistance ? witnessOffset.Normal : Vector3.Zero,
			-oldNormal * minCos - tangent * sideSin,
			bothDirections ? -oldNormal * minCos + tangent * sideSin : Vector3.Zero
		];
		foreach ( var direction in directions )
		{
			if ( direction.LengthSquared < 0.5f || Vector3.Dot( direction, -oldNormal ) + DirectionEpsilon < minCos ) continue;
			var hit = host.TraceWallRay( origin, origin + direction * maxDistance );
			if ( !TryGetContact( hit, 0f, maxDistance, out var next ) || !previous.IsSameSupport( next ) ) continue;
			if ( Vector3.Dot( wallNormal, next.Normal ) < minCos ) continue;
			if ( !IsLocalConvexTurn( previous.Normal, next.Normal, next.Point - previous.Point,
				bothDirections ? Vector3.Zero : tangent, minCos, maxDistance )
				|| !HasLocalBridge( host, previous, next, maxDistance ) ) continue;
			candidate = next;
			return true;
		}
		return false;
	}

	internal static Vector3 SweepCorrection( Titanfall2PilotMoveMode host, Vector3 baseVelocity, Vector3 correction, float dt )
	{
		if ( !(dt > 0f) || correction.LengthSquared <= 0f ) return Vector3.Zero;
		var start = host.WorldPosition;
		var sweep = host.TracePilotHull( start, start + (baseVelocity + correction) * dt );
		// Physics still owns the base movement. Never teleport or add correction through a blocker.
		return sweep.Hit || sweep.StartedSolid ? Vector3.Zero : correction;
	}
}
