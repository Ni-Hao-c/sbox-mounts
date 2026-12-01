/// <summary>
/// Owns Pilot wallrun attachment, retail-faithful wall-plane propulsion, tight proximity probing,
/// angular curvature limiting (wallrun_rotateMaxRate), and lateral trim-obstacle gliding.
/// </summary>
internal sealed class Titanfall2PilotWallrunController
{
	const float FootstepInterval = 0.22f;
	const float MinEntrySpeed = 95f;
	const float MinFloorClearance = 8f;
	const float GapGraceSeconds = 0.035f;
	const float MaxTrimStepOut = 10f;
	const float ProbeRadius = 2.5f;
	const float WallStickStandoff = 0.25f;
	const float WallHugClearance = 0.15f;
	const float RetailWaistProbeHeight = 16f;
	const float RetailTopEdgeProbeHeight = 32f;
	const float SphereEdgeNormalMinCos = 0.995f;
	const float EntryPredictSeconds = 0.06f;

	internal bool IsActive { get; private set; }
	internal Vector3 WallNormal { get; private set; }
	internal Vector3 TravelDir { get; private set; }
	internal Vector3 HugVelocity { get; private set; }
	internal float WallSide { get; private set; }
	internal float Elapsed { get; private set; }

	float _pushAwayTime;
	bool _pushingAway;
	float _lostTime;
	bool _missingUpperWall;
	bool _glidedThisStep;
	Titanfall2PilotWallAdhesion.Contact _contact;
	TimeSince _sinceFootstep = 10f;

	internal void Reset()
	{
		IsActive = false;
		WallNormal = Vector3.Zero;
		TravelDir = Vector3.Zero;
		HugVelocity = Vector3.Zero;
		WallSide = 0f;
		Elapsed = 0f;
		_pushAwayTime = 0f;
		_pushingAway = false;
		_lostTime = 0f;
		_missingUpperWall = false;
		_glidedThisStep = false;
		_contact = default;
	}

	internal bool TryStart( Titanfall2PilotMoveMode host )
	{
		var settings = host.Settings;
		var body = host.Controller.Body;
		var flatVel = body.Velocity.WithZ( 0 );
		var refDir = flatVel.Length >= 40f ? flatVel : (host.WishDir.LengthSquared > 0.01f ? host.WishDir * settings.WalkSpeed : Vector3.Zero);
		if ( flatVel.Length < MinEntrySpeed && refDir.Length < MinEntrySpeed ) return false;

		// Require separation from floor when descending/flat so normal walking beside a wall never attaches.
		if ( body.Velocity.z <= 40f )
		{
			var floorProbe = host.TracePilotHull( host.WorldPosition + Vector3.Up * 2f, host.WorldPosition - Vector3.Up * MinFloorClearance );
			if ( floorProbe.Hit && !floorProbe.StartedSolid && floorProbe.Normal.z >= Titanfall2PilotParkourRules.WalkableNormalZ )
				return false;
		}

		var eyeForward = host.EyeForwardFlat();
		var eyeRight = Vector3.Cross( eyeForward, Vector3.Up ).Normal;
		var wallDistLimit = settings.WallrunAllowedWallDist;
		var hullStart = host.WorldPosition;

		// Probe sides and 45-degree forward diagonals with the full Pilot hull (never grab walls behind the pilot).
		ReadOnlySpan<Vector3> probeDirs =
		[
			eyeRight,
			-eyeRight,
			(eyeForward + eyeRight).Normal,
			(eyeForward - eyeRight).Normal
		];

		SceneTraceResult best = default;
		var found = false;
		Titanfall2PilotWallAdhesion.Contact entryContact = default;
		foreach ( var dir in probeDirs )
		{
			var hit = host.TracePilotHull( hullStart, hullStart + dir * wallDistLimit );
			if ( !TryAcceptEntryHit( host, hit, flatVel, eyeForward, out var contact ) ) continue;
			if ( !found || hit.Distance < best.Distance )
			{
				best = hit;
				entryContact = contact;
				found = true;
			}
		}

		// Retail 0x18020E7E0 airborne predictive hull sweep along upcoming ballistic arc.
		if ( !found && flatVel.LengthSquared >= 1600f )
		{
			var predictedEnd = hullStart + body.Velocity * EntryPredictSeconds
				- Vector3.Up * (0.5f * settings.Gravity * EntryPredictSeconds * EntryPredictSeconds);
			var predictedHit = host.TracePilotHull( hullStart, predictedEnd );
			if ( TryAcceptEntryHit( host, predictedHit, flatVel, eyeForward, out var predictedContact ) )
			{
				best = predictedHit;
				entryContact = predictedContact;
				found = true;
			}
		}

		if ( !found ) return false;

		host.Slide.End( host, playStopSound: false );
		IsActive = true;
		WallNormal = entryContact.Normal;
		_contact = entryContact;
		TravelDir = Titanfall2PilotParkourRules.WallTangent( WallNormal, flatVel.LengthSquared > 900f ? flatVel : eyeForward );
		HugVelocity = Vector3.Zero;
		WallSide = Titanfall2PilotParkourRules.WallSide( TravelDir, WallNormal );
		Elapsed = 0f;
		_pushAwayTime = 0f;
		_pushingAway = false;
		_lostTime = 0f;
		_missingUpperWall = false;
		_glidedThisStep = false;
		_sinceFootstep = 0f;
		host.OnWallAttached();

		// Retail starts this tick's first half-gravity in air, before the wall-attachment transition.
		var entryVelocity = body.Velocity;
		entryVelocity.z -= settings.Gravity * Math.Clamp( Time.Delta, 0.0001f, 0.05f ) * 0.5f;
		var startVel = Titanfall2PilotParkourRules.ComputeWallrunStartVelocity( entryVelocity, WallNormal, settings );
		body.Velocity = startVel;
		host.Controller.PreventGrounding( 0.15f );
		host.Parkour?.TriggerThrusterBurst( 1.0f );
		host.Parkour?.StartWallrunJetSound();
		host.Parkour?.PlayWallContactSound( settings.SoundWallrunImpact );
		host.SyncParkourState();
		return true;
	}

	internal void StepVelocity( Titanfall2PilotMoveMode host, Rigidbody body, Titanfall2PilotTactical tactical, float dt )
	{
		var settings = host.Settings;
		var stimScale = tactical is { IsValid: true } ? tactical.WallrunSpeedMultiplier : 1f;
		var empScale = host.GetComponent<Titanfall2EmpStatus>() is { IsValid: true } emp ? emp.MoveSpeedScale : 1f;
		var speedScale = stimScale * empScale;
		var wallSettings = MathF.Abs( speedScale - 1f ) > 0.001f
			? settings with { WallrunMaxSpeedHorizontal = settings.WallrunMaxSpeedHorizontal * speedScale }
			: settings;

		var next = Titanfall2PilotParkourRules.StepWallrunVelocity(
			body.Velocity, WallNormal, host.RawInput, host.Controller.EyeTransform.Rotation, Elapsed, wallSettings, dt );
		if ( _missingUpperWall )
			next = Titanfall2PilotParkourRules.ClampWallrunTopEdgeVelocity( next, settings.Gravity, dt );
		body.Velocity = next + HugVelocity;
		if ( next.WithZ( 0 ).LengthSquared > 1f )
			TravelDir = Titanfall2PilotParkourRules.WallTangent( WallNormal, next );
		WallSide = Titanfall2PilotParkourRules.WallSide( TravelDir, WallNormal );
	}

	internal void UpdateAttachment( Titanfall2PilotMoveMode host, float dt )
	{
		var settings = host.Settings;
		Elapsed += dt;
		HugVelocity = Vector3.Zero;
		_glidedThisStep = false;

		// Retail pilot_mp wallrunAdsType = "ADS": right-click aims freely while wallrunning.
		// Holding Back (S) + ADS deliberately brakes into Wallhang.
		if ( host.WantsWallhang && host.RawInput.x < -0.25f )
		{
			host.Wallhang.Start( host, _contact, fromWallrun: true );
			return;
		}

		// Crouch immediately drops cleanly off the wall.
		if ( host.Controller.UseInputControls && Input.Down( host.Controller.DuckButton ) )
		{
			Detach( host, pushAway: true );
			return;
		}

		// Retail 0x18020e7e0: pushing away from wall (looking away + W or strafing away) detaches after 0.05s.
		if ( Titanfall2PilotParkourRules.IsPushingAwayFromWall( host.WishDir, WallNormal ) )
		{
			// Native timestamps the first sample, then compares elapsed strictly > duration.
			_pushAwayTime = Titanfall2PilotParkourRules.AdvanceWallPushAwayTime( _pushAwayTime, _pushingAway, dt );
			_pushingAway = true;
			if ( _pushAwayTime > settings.WallrunPushAwayFallOffTime )
			{
				Detach( host, pushAway: true );
				return;
			}
		}
		else
		{
			_pushAwayTime = 0f;
			_pushingAway = false;
		}

		// Retail 0x18020e7e0: hard detach once wallrun_timeLimit (1.75s) elapses.
		if ( Elapsed >= settings.WallrunTimeLimit )
		{
			Detach( host, pushAway: true );
			return;
		}

		// Check floor contact below feet to transition cleanly back to ground.
		if ( host.Controller.Body.Velocity.z <= 10f )
		{
			var floorHit = host.TracePilotHull( host.WorldPosition + Vector3.Up * 2f, host.WorldPosition - Vector3.Up * 6f );
			if ( floorHit.Hit && !floorHit.StartedSolid && floorHit.Normal.z >= Titanfall2PilotParkourRules.WalkableNormalZ )
			{
				End( host );
				return;
			}
		}

		// Only the contact query gains a bounded s&box fallback. Keep retail range, rotation,
		// push-away and the existing lost-wall timeout; no inward velocity is added to wallrun.
		var maxWallDist = host.BodyHalfWidth + settings.WallrunAllowedWallDist;
		if ( !TryProbeAttachedWall( host, maxWallDist, out var contact, out var wallDist ) )
		{
			_missingUpperWall = false;
			_lostTime += dt;
			if ( _lostTime >= GapGraceSeconds )
			{
				Detach( host, pushAway: true );
				return;
			}
		}
		else
		{
			_lostTime = 0f;
			_contact = contact;
			WallNormal = Titanfall2PilotParkourRules.RotateWallNormal( WallNormal, contact.Normal, settings.WallrunRotateMaxRate, dt );
			TravelDir = Titanfall2PilotParkourRules.WallTangent( WallNormal, TravelDir );
			WallSide = Titanfall2PilotParkourRules.WallSide( TravelDir, WallNormal );

			// Retail 0x18020E7E0: when ascending and no wall remains at origin.z + 32, bleed upward speed.
			_missingUpperWall = host.Controller.Body.Velocity.z > 0f
				&& !HasWallAtHeight( host, RetailTopEdgeProbeHeight, maxWallDist );

			// Keep outward trim below StickToWall's standoff so the two never oscillate on flat walls.
			var minStandoff = host.BodyHalfWidth + WallHugClearance;
			if ( wallDist < minStandoff )
				HugVelocity = WallNormal * Math.Clamp( (minStandoff - wallDist) * 14f, 0f, 80f );
		}

		// Periodic wallrun footsteps while moving along the wall.
		if ( _sinceFootstep >= FootstepInterval && host.Controller.Body.Velocity.WithZ( 0 ).Length > 120f )
		{
			_sinceFootstep = 0f;
			host.Parkour?.PlayMovementSound( settings.SoundWallrunFootstep );
		}
	}

	/// <summary>
	/// Retail 0x1801F3160 StayOnWall: after physics integration, sweep the Pilot hull along -WallNormal
	/// up to StepHeight and snap flush to the wall while preserving positive physical collider clearance.
	/// </summary>
	internal void StickToWall( Titanfall2PilotMoveMode host )
	{
		if ( !IsActive || _pushingAway || _lostTime > 0f || _glidedThisStep || WallNormal.LengthSquared < 0.5f ) return;
		var body = host.Controller.Body;
		if ( !body.IsValid() ) return;

		var settings = host.Settings;
		var normal = WallNormal.Normal;
		if ( Vector3.Dot( body.Velocity, normal ) > 1f ) return;

		var start = host.WorldPosition;
		var stickRange = MathF.Max( settings.StepHeight, settings.WallrunAllowedWallDist );
		var hit = host.TracePilotHull( start, start - normal * stickRange );
		if ( !Titanfall2PilotMoveMode.IsRunnableWallHit( hit ) ) return;

		// TracePilotHull is inset relative to the physical collider; compensate so we never press into wall edges.
		var hullInset = MathF.Max( 0f, host.BodyHalfWidth - host.PilotHullHalfWidth );
		var pull = Titanfall2PilotParkourRules.ComputeWallStickPullDistance(
			hit.Distance, hit.Fraction, hit.StartedSolid, normal, hit.Normal, body.Velocity, settings, hullInset + WallStickStandoff );
		if ( pull <= 0f ) return;

		var target = start - normal * pull;
		body.WorldPosition = target;
		host.WorldPosition = target;
		if ( TryMakeHullContact( hit, out var contact ) )
			_contact = contact;
	}

	internal void TryGlideObstacle( Titanfall2PilotMoveMode host )
	{
		if ( TravelDir.LengthSquared < 0.5f || WallNormal.LengthSquared < 0.5f ) return;
		var speed = host.Controller.Body.Velocity.WithZ( 0 ).Length;
		if ( speed < 60f ) return;

		var dt = Math.Clamp( Time.Delta, 0.008f, 0.035f );
		var lookAhead = Math.Clamp( speed * dt + 8f, 10f, 24f );
		var forwardHit = host.TracePilotHull( host.WorldPosition, host.WorldPosition + TravelDir * lookAhead );
		if ( !forwardHit.Hit || forwardHit.StartedSolid ) return;
		if ( Vector3.Dot( forwardHit.Normal.WithZ( 0 ), TravelDir ) > -0.25f ) return;

		ReadOnlySpan<float> stepOuts = [4f, 8f, MaxTrimStepOut];
		foreach ( var step in stepOuts )
		{
			var shifted = host.WorldPosition + WallNormal * step;
			var sideCheck = host.TracePilotHull( host.WorldPosition, shifted );
			if ( sideCheck.Hit || sideCheck.StartedSolid ) continue;

			var clearCheck = host.TracePilotHull( shifted, shifted + TravelDir * lookAhead );
			if ( !clearCheck.Hit && !clearCheck.StartedSolid || clearCheck.Fraction > forwardHit.Fraction + 0.35f )
			{
				host.Controller.Body.WorldPosition = shifted;
				host.WorldPosition = shifted;
				_glidedThisStep = true;
				return;
			}
		}
	}

	internal void Detach( Titanfall2PilotMoveMode host, bool pushAway )
	{
		if ( !IsActive ) return;
		var wallNormal = WallNormal;
		host.RecordPreviousWall( wallNormal );
		End( host );
		host.SetWallRepel( host.Settings.WallrunRepelTime );
		if ( pushAway )
			host.Controller.Body.Velocity += wallNormal * host.Settings.WallrunFallAwaySpeed;
	}

	internal void End( Titanfall2PilotMoveMode host )
	{
		if ( !IsActive ) return;
		IsActive = false;
		TravelDir = Vector3.Zero;
		HugVelocity = Vector3.Zero;
		Elapsed = 0f;
		_pushAwayTime = 0f;
		_pushingAway = false;
		_lostTime = 0f;
		_missingUpperWall = false;
		_glidedThisStep = false;
		_contact = default;
		host.Parkour?.StopWallrunJetSound();
	}

	internal void ClearForWallhangTransition()
	{
		IsActive = false;
		Elapsed = 0f;
		_pushAwayTime = 0f;
		_pushingAway = false;
		_lostTime = 0f;
		_missingUpperWall = false;
		_glidedThisStep = false;
		TravelDir = Vector3.Zero;
		HugVelocity = Vector3.Zero;
		_contact = default;
	}

	bool HasWallAtHeight( Titanfall2PilotMoveMode host, float heightOffset, float maxWallDist )
	{
		var origin = host.WorldPosition + Vector3.Up * heightOffset;
		var hit = host.TraceWallRay( origin, origin - WallNormal * maxWallDist );
		return Titanfall2PilotWallAdhesion.TryGetContact( hit, 0f, maxWallDist, out var candidate )
			&& Vector3.Dot( WallNormal, candidate.Normal ) >= host.Settings.WallrunAngleChangeMinCos;
	}

	bool TryProbeAttachedWall( Titanfall2PilotMoveMode host, float maxWallDist,
		out Titanfall2PilotWallAdhesion.Contact contact, out float wallDistance )
	{
		contact = default;
		wallDistance = maxWallDist;
		var minCos = host.Settings.WallrunAngleChangeMinCos;
		var h = host.Controller.CurrentHeight;
		var chest = host.WorldPosition + Vector3.Up * (h * 0.58f);
		var waist = host.WorldPosition + Vector3.Up * MathF.Min( RetailWaistProbeHeight, h * 0.35f );
		ReadOnlySpan<Vector3> origins = [chest, waist];

		// Prefer center rays so sharp 90-deg wall ends cannot produce fake beveled normals.
		var found = false;
		foreach ( var origin in origins )
		{
			var hit = host.TraceWallRay( origin, origin - WallNormal * maxWallDist );
			if ( !Titanfall2PilotWallAdhesion.TryGetContact( hit, 0f, maxWallDist, out var candidate ) ) continue;
			if ( Vector3.Dot( WallNormal, candidate.Normal ) < minCos || hit.Distance > wallDistance ) continue;
			wallDistance = hit.Distance;
			contact = candidate;
			found = true;
		}

		if ( found ) return true;

		// Sphere fallback bridges narrow trim seams on coplanar walls without turning around sharp edges.
		var traceDist = MathF.Max( 1f, maxWallDist - ProbeRadius );
		foreach ( var origin in origins )
		{
			var hit = host.TraceWallSphere( origin, origin - WallNormal * traceDist, ProbeRadius );
			if ( !Titanfall2PilotWallAdhesion.TryGetContact( hit, ProbeRadius, maxWallDist, out var candidate ) ) continue;
			var distance = hit.Distance + ProbeRadius;
			if ( Vector3.Dot( WallNormal, candidate.Normal ) < SphereEdgeNormalMinCos || distance > wallDistance ) continue;
			wallDistance = distance;
			contact = candidate;
			found = true;
		}

		if ( found ) return true;

		// Only a verified local turn of the same support can substitute a missed probe.
		return !_pushingAway
			&& Titanfall2PilotWallAdhesion.TryProbeAround( host, chest, _contact, WallNormal, TravelDir, maxWallDist, out contact );
	}

	static bool TryAcceptEntryHit( Titanfall2PilotMoveMode host, in SceneTraceResult hit, Vector3 flatVel, Vector3 eyeForward,
		out Titanfall2PilotWallAdhesion.Contact contact )
	{
		contact = default;
		if ( !TryMakeHullContact( hit, out var candidate ) ) return false;
		if ( host.IsSameWallBlocked( candidate.Normal ) ) return false;

		var candidateNormal = candidate.Normal;
		if ( Titanfall2PilotParkourRules.IsPushingAwayFromWall( host.WishDir, candidateNormal ) ) return false;

		var outwardVel = Vector3.Dot( flatVel, candidateNormal );
		var pushingIntoWall = host.WishDir.LengthSquared > 0.01f && Vector3.Dot( host.WishDir, candidateNormal ) < -0.25f;
		if ( outwardVel > 25f && !pushingIntoWall ) return false;

		var tangent = Titanfall2PilotParkourRules.WallTangent( candidateNormal, flatVel.LengthSquared > 900f ? flatVel : eyeForward );
		var velAlong = flatVel.LengthSquared > 900f ? Vector3.Dot( flatVel.Normal, tangent ) : 0f;
		var eyeAlong = Vector3.Dot( eyeForward, tangent );
		if ( velAlong < 0.1f && eyeAlong < 0.2f ) return false;

		contact = candidate;
		return true;
	}

	static bool TryMakeHullContact( in SceneTraceResult hit, out Titanfall2PilotWallAdhesion.Contact contact )
	{
		contact = default;
		if ( !Titanfall2PilotMoveMode.IsRunnableWallHit( hit ) ) return false;
		if ( hit.Normal.LengthSquared < 0.01f ) return false;
		contact = new( hit.Collider, hit.Body, hit.HitPosition, hit.Normal.Normal );
		return contact.HasSupport;
	}
}
