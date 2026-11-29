/// <summary>
/// Owns Pilot wallhang attachment, slip-warning vertical drift, and detachment.
/// </summary>
internal sealed class Titanfall2PilotWallhangController
{
	const float MinFloorClearance = 8f;
	// Retail client.dll 0x180865E42 registers wallrun_allowed_wall_dist_wallhang = 18.
	// The active-hang branch of 0x18020E7E0 passes this value to 0x18020E2B0.
	const float AttachedHandReach = 18f;

	Titanfall2PilotWallAdhesion.Contact _contact;

	internal bool IsActive { get; private set; }
	internal Vector3 WallNormal { get; private set; }
	internal float WallSide { get; private set; }
	internal float Elapsed { get; private set; }
	internal Vector3 HugVelocity { get; private set; }

	internal void Reset()
	{
		IsActive = false;
		WallNormal = Vector3.Zero;
		WallSide = 0f;
		Elapsed = 0f;
		HugVelocity = Vector3.Zero;
		_contact = default;
	}

	internal bool TryStart( Titanfall2PilotMoveMode host )
	{
		// Retail pilot_mp wallrunAdsType = "ADS": mid-air ADS stays free; require explicit S + ADS to wallhang.
		if ( !host.WantsWallhang || host.RawInput.x >= -0.25f ) return false;
		var settings = host.Settings;
		var body = host.Controller.Body;

		// Require separation from floor so ADSing next to a wall while standing/walking never clings.
		if ( body.Velocity.z <= 40f )
		{
			var floorProbe = host.TracePilotHull( host.WorldPosition + Vector3.Up * 2f, host.WorldPosition - Vector3.Up * MinFloorClearance );
			if ( floorProbe.Hit && !floorProbe.StartedSolid && floorProbe.Normal.z >= Titanfall2PilotParkourRules.WalkableNormalZ )
				return false;
		}

		var eyeForward = host.EyeForwardFlat();
		var eyeRight = Vector3.Cross( eyeForward, Vector3.Up ).Normal;
		var probeDist = host.BodyHalfWidth + settings.WallrunAllowedWallDist;
		var chest = host.WorldPosition + Vector3.Up * (host.Controller.CurrentHeight * 0.55f);

		ReadOnlySpan<Vector3> probeDirs =
		[
			eyeForward,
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
			var hit = host.TraceWallRay( chest, chest + dir * probeDist );
			if ( !Titanfall2PilotWallAdhesion.TryGetContact( hit, 0f, probeDist, out var contact ) ) continue;
			if ( host.IsSameWallBlocked( hit.Normal ) ) continue;
			if ( !found || hit.Distance < best.Distance )
			{
				best = hit;
				entryContact = contact;
				found = true;
			}
		}

		if ( !found ) return false;
		Start( host, entryContact, fromWallrun: false );
		return true;
	}

	internal void Start( Titanfall2PilotMoveMode host, Titanfall2PilotWallAdhesion.Contact contact, bool fromWallrun )
	{
		host.Slide.End( host, playStopSound: false );
		if ( fromWallrun )
			host.Wallrun.ClearForWallhangTransition();
		else
			host.Parkour?.StartWallrunJetSound();

		IsActive = true;
		_contact = contact;
		WallNormal = contact.FlatNormal;
		WallSide = Titanfall2PilotParkourRules.WallSide( host.EyeForwardFlat(), WallNormal );
		Elapsed = 0f;
		HugVelocity = Vector3.Zero;
		host.OnWallAttached();
		host.Controller.Body.Velocity = Vector3.Zero;
		host.Controller.PreventGrounding( 0.15f );
		host.Parkour?.TriggerThrusterBurst( 0.85f );
		if ( !fromWallrun ) host.Parkour?.PlayWallContactSound( host.Settings.SoundWallhangStart, fallback: host.Settings.SoundWallrunImpact );
		host.SyncParkourState();
	}

	internal void StepVelocity( Titanfall2PilotMoveMode host, Rigidbody body )
	{
		var slipZ = Titanfall2PilotParkourRules.ComputeWallhangVerticalVelocity( Elapsed, host.Settings.WallhangTimeLimit );
		var slip = Vector3.Up * slipZ;
		var dt = Math.Clamp( Time.Delta, 0.0001f, 0.05f );
		body.Velocity = slip + Titanfall2PilotWallAdhesion.SweepCorrection( host, slip, HugVelocity, dt );
	}

	internal void UpdateAttachment( Titanfall2PilotMoveMode host, float dt )
	{
		var settings = host.Settings;
		Elapsed += dt;
		HugVelocity = Vector3.Zero;

		// AllowGrounding is deliberately false while clinging. Probe feet so a
		// short wall/slide-down ends attachment before the engine can report a landing.
		if ( host.Controller.Body.Velocity.z <= 0f )
		{
			var floor = host.TracePilotHull( host.WorldPosition + Vector3.Up * 2f, host.WorldPosition - Vector3.Up * MinFloorClearance );
			if ( floor.Hit && !floor.StartedSolid && floor.Normal.z >= Titanfall2PilotParkourRules.WalkableNormalZ )
			{
				End( host, playDetachSound: false );
				return;
			}
		}

		if ( !host.WantsWallhang )
		{
			Detach( host, pushAway: false );
			return;
		}

		if ( host.Controller.UseInputControls && Input.Down( host.Controller.DuckButton ) )
		{
			Detach( host, pushAway: true );
			return;
		}

		if ( Elapsed >= settings.WallhangTimeLimit )
		{
			Detach( host, pushAway: true );
			return;
		}

		var chest = host.WorldPosition + Vector3.Up * (host.Controller.CurrentHeight * 0.55f);
		// Retain the wider verified hand reach only for an already attached wallhang, never for acquisition.
		var probeDist = host.BodyHalfWidth + AttachedHandReach;
		if ( !TryProbeAttachedWall( host, chest, probeDist, out var contact ) )
		{
			Detach( host, pushAway: false );
			return;
		}

		_contact = contact;
		WallNormal = contact.FlatNormal;
		WallSide = Titanfall2PilotParkourRules.WallSide( host.EyeForwardFlat(), WallNormal );

		// Preserve the prior hang trim gain, deadzone and cap; measure perpendicular plane distance
		// so an oblique ray does not inflate the inward correction. StepVelocity sweeps the result.
		var wallDistance = Vector3.Dot( (chest - contact.Point).WithZ( 0 ), WallNormal );
		var desiredDist = host.BodyHalfWidth + 1.5f;
		var error = wallDistance - desiredDist;
		if ( MathF.Abs( error ) > 0.5f && MathF.Abs( error ) < 18f )
			HugVelocity = -WallNormal * Math.Clamp( error * 10f, -120f, 120f );
	}

	bool TryProbeAttachedWall( Titanfall2PilotMoveMode host, Vector3 chest, float maxDistance,
		out Titanfall2PilotWallAdhesion.Contact contact )
	{
		var hit = host.TraceWallRay( chest, chest - WallNormal * maxDistance );
		if ( Titanfall2PilotWallAdhesion.TryGetContact( hit, 0f, maxDistance, out contact )
			&& Vector3.Dot( WallNormal, contact.FlatNormal ) >= host.Settings.WallrunAngleChangeMinCos ) return true;

		// Hanging has no lateral motor; recover on either side without introducing input-driven motion.
		var tangent = Titanfall2PilotParkourRules.WallTangent( WallNormal, host.EyeForwardFlat() );
		return Titanfall2PilotWallAdhesion.TryProbeAround( host, chest, _contact, WallNormal, tangent, maxDistance, out contact, bothDirections: true );
	}

	internal void Detach( Titanfall2PilotMoveMode host, bool pushAway )
	{
		var wallNormal = WallNormal;
		host.RecordPreviousWall( wallNormal );
		End( host, playDetachSound: true );
		host.SetWallRepel( 0.18f );
		if ( pushAway )
			host.Controller.Body.Velocity += wallNormal * host.Settings.WallrunFallAwaySpeed;
	}

	internal void End( Titanfall2PilotMoveMode host, bool playDetachSound )
	{
		if ( !IsActive ) return;
		IsActive = false;
		Elapsed = 0f;
		HugVelocity = Vector3.Zero;
		_contact = default;
		host.Parkour?.StopWallrunJetSound();
		if ( playDetachSound )
			host.Parkour?.PlayWallContactSound( host.Settings.SoundWallhangFall, detach: true );
	}
}
