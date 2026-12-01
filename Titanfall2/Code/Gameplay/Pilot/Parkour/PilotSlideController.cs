/// <summary>
/// Owns Pilot slide initiation, boost cooldown, slope-projected friction, and visual blend factor.
/// </summary>
internal sealed class Titanfall2PilotSlideController
{
	internal bool IsActive { get; private set; }
	internal Vector3 Direction { get; private set; }
	internal float Blend { get; set; }
	internal bool HasActiveBoost { get; private set; }
	internal float BoostDelta { get; private set; }
	internal float ElapsedSinceStart => _sinceStart;

	TimeSince _sinceStart = 10f;

	internal void Reset()
	{
		IsActive = false;
		Direction = Vector3.Zero;
		Blend = 0f;
		HasActiveBoost = false;
		BoostDelta = 0f;
	}

	internal void ConsumeBoost()
	{
		HasActiveBoost = false;
		BoostDelta = 0f;
	}

	internal void Start( Titanfall2PilotMoveMode host )
	{
		var settings = host.Settings;
		var body = host.Controller.Body;
		var canBoost = _sinceStart > settings.SlideBoostCooldown;
		var support = host.Controller.IsOnGround ? host.Controller.GroundVelocity : Vector3.Zero;
		var relative = host.UnprojectFromGroundPlane( body.Velocity - support );
		var priorSpeed = relative.WithZ( 0 ).Length;
		var (nextVel, boosted) = Titanfall2PilotParkourRules.ApplySlideBoost( relative, canBoost, settings );
		// Retail 0x18020af70 records the active boost flag whenever off cooldown and stores the actual speed delta.
		HasActiveBoost = canBoost;
		BoostDelta = boosted ? MathF.Max( 0f, nextVel.WithZ( 0 ).Length - priorSpeed ) : 0f;
		// Retail starts the cooldown on every successful slide entry, including unboosted landings.
		_sinceStart = 0f;
		body.Velocity = host.Controller.IsOnGround ? host.ProjectToGroundPlane( nextVel ) : nextVel + support;
		IsActive = true;
		host.OnSlideStarted();
		host.ClearDuckBuffer();
		Direction = nextVel.WithZ( 0 ).LengthSquared > 1f ? nextVel.WithZ( 0 ).Normal : host.EyeForwardFlat();
		if ( boosted )
		{
			host.Parkour?.TriggerThrusterBurst( 1.0f );
			host.Parkour?.PlayMovementSound( settings.SoundSlideBoost1P, settings.SoundSlideBoost3P );
		}
		host.Parkour?.PlayMovementSound( settings.SoundSlideStart1P );
	}

	internal void End( Titanfall2PilotMoveMode host, bool playStopSound )
	{
		if ( !IsActive ) return;
		IsActive = false;
		HasActiveBoost = false;
		BoostDelta = 0f;
		if ( playStopSound ) host.Parkour?.PlayMovementSound( host.Settings.SoundSlideStop1P );
	}

	internal bool StepVelocity( Titanfall2PilotMoveMode host, Rigidbody body, bool grounded, bool duckHeld, float dt )
	{
		if ( !IsActive ) return false;
		if ( !grounded )
		{
			End( host, playStopSound: false );
			return false;
		}

		var wantsStop = !duckHeld;
		// Retail supplies a general movement wish-speed limit here. Keep the host's limit and input magnitude separate.
		var wishMagnitude = host.WishDir.Length;
		var maxWishSpeed = wishMagnitude > 0.0001f
			? host.Controller.WishVelocity.WithZ( 0 ).Length / wishMagnitude : host.Settings.CrouchSpeed;
		var relative = host.UnprojectFromGroundPlane( body.Velocity - host.Controller.GroundVelocity );
		var (nextVel, keepSliding) = Titanfall2PilotParkourRules.StepSlideVelocity(
			relative, host.Controller.GroundNormal, host.WishDir, wantsStop, host.Settings, dt, maxWishSpeed );
		body.Velocity = host.ProjectToGroundPlane( nextVel );
		if ( nextVel.WithZ( 0 ).LengthSquared > 1f )
			Direction = nextVel.WithZ( 0 ).Normal;
		if ( !keepSliding )
			End( host, playStopSound: true );
		return true;
	}

	internal void UpdateBlend( float dt )
	{
		var target = IsActive ? 1f : 0f;
		Blend = MathX.Lerp( Blend, target, Math.Clamp( dt * (IsActive ? 14f : 10f), 0f, 1f ), true );
	}
}
