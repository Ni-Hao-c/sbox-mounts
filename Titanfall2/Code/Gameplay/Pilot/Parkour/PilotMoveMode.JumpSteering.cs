public sealed partial class Titanfall2PilotMoveMode
{
	double _jumpSteeringTime = double.NegativeInfinity;
	int _jumpSteeringButtons;
	bool _jumpSteeringPendingPress;
	bool _jumpSteeringStepPress;

	int ReadJumpSteeringButtons()
	{
		if ( !Controller.IsValid() || !Controller.UseInputControls ) return 0;
		return (Input.Down( "forward" ) ? Titanfall2PilotJumpSteeringRules.Forward : 0)
			| (Input.Down( "backward" ) ? Titanfall2PilotJumpSteeringRules.Backward : 0)
			| (Input.Down( "left" ) ? Titanfall2PilotJumpSteeringRules.Left : 0)
			| (Input.Down( "right" ) ? Titanfall2PilotJumpSteeringRules.Right : 0);
	}

	internal void ResetJumpSteering()
	{
		_jumpSteeringTime = double.NegativeInfinity;
		_jumpSteeringButtons = ReadJumpSteeringButtons();
		_jumpSteeringPendingPress = false;
		_jumpSteeringStepPress = false;
	}

	internal void CaptureJumpSteeringInput()
	{
		if ( IsProxy ) return;
		var buttons = ReadJumpSteeringButtons();
		_jumpSteeringPendingPress |= Titanfall2PilotJumpSteeringRules.PressedDirections( buttons, _jumpSteeringButtons ) != 0;
		_jumpSteeringButtons = buttons;
	}

	internal void BeginJumpSteeringStep()
	{
		CaptureJumpSteeringInput();
		_jumpSteeringStepPress = _jumpSteeringPendingPress;
		_jumpSteeringPendingPress = false;
	}

	// Native 0x180200200 writes player+11156 on its common success path, including superjump
	// and wallkick. A failed/held third jump must never restart this interval.
	internal void RecordJumpForSteering() => _jumpSteeringTime = Time.NowDouble;

	internal Vector3 ApplyJumpSteering( Vector3 velocity )
	{
		var pressed = _jumpSteeringStepPress;
		_jumpSteeringStepPress = false;
		if ( !pressed || IsProxy || !Controller.IsValid() || !Controller.UseInputControls ) return velocity;
		var elapsed = (float)(Time.NowDouble - _jumpSteeringTime);
		var wish = Titanfall2PilotJumpSteeringRules.DigitalWish( _jumpSteeringButtons, Controller.EyeTransform.Rotation );
		// Only velocity changes here. The existing Rigidbody collision motor still resolves movement;
		// retail's following 0x1801FC150 is window_hint assistance, applied on jump dispatch.
		return Titanfall2PilotJumpSteeringRules.Redirect( velocity, wish, elapsed, Settings.SprintSpeed, true );
	}

	/// <summary>
	/// Probes for a passable window opening immediately ahead on jump dispatch and applies
	/// a bounded retail window_hint_* velocity adjustment if the trajectory nearly clips the frame.
	/// </summary>
	internal Vector3 ApplyWindowHint( Vector3 velocity )
	{
		if ( IsProxy || !Controller.IsValid() || !Controller.UseInputControls ) return velocity;
		var eyeFlat = EyeForwardFlat();
		var flatVel = velocity.WithZ( 0f );
		var horzSpeed = flatVel.Length;
		var probeDir = horzSpeed >= Titanfall2PilotWindowHintRules.MinHorzVel ? flatVel / horzSpeed : eyeFlat;
		if ( probeDir.LengthSquared < 0.5f ) return velocity;

		var probeDist = Math.Clamp( MathF.Max( horzSpeed, Titanfall2PilotWindowHintRules.MinHorzVel )
			* Titanfall2PilotWindowHintRules.LookaheadTime, 64f, Titanfall2PilotWindowHintRules.MaxProbeDistance );
		var origin = WorldPosition;
		var probeStart = origin + Vector3.Up * 36f;
		var frameHit = TraceWallRay( probeStart, probeStart + probeDir * probeDist );
		if ( !frameHit.Hit || frameHit.StartedSolid || MathF.Abs( frameHit.Normal.z ) > 0.35f )
			return velocity;

		var wallNormal = frameHit.Normal.WithZ( 0f );
		if ( wallNormal.LengthSquared < 0.25f ) return velocity;
		wallNormal = wallNormal.Normal;
		var wallRight = Vector3.Cross( Vector3.Up, wallNormal ).Normal;

		// Search candidate opening centers slightly above/below/beside the clipped frame edge.
		ReadOnlySpan<float> zOffsets = [20f, 36f, -16f, 0f];
		ReadOnlySpan<float> sideOffsets = [0f, 18f, -18f];
		foreach ( var dz in zOffsets )
		{
			foreach ( var ds in sideOffsets )
			{
				if ( dz == 0f && ds == 0f ) continue;
				var candidateOrigin = new Vector3(
					frameHit.HitPosition.x + wallRight.x * ds + wallNormal.x * (BodyHalfWidth + 4f),
					frameHit.HitPosition.y + wallRight.y * ds + wallNormal.y * (BodyHalfWidth + 4f),
					frameHit.HitPosition.z - 36f + dz );
				var throughTarget = candidateOrigin - wallNormal * (BodyHalfWidth * 2f + 28f);
				var passTrace = TracePilotHull( candidateOrigin, throughTarget );
				if ( passTrace.StartedSolid || passTrace.Hit ) continue;

				// Confirm this is a framed window opening (both solid sill below and lintel above).
				var midPass = (candidateOrigin + throughTarget) * 0.5f;
				var hasSill = TraceWallRay( midPass + Vector3.Up * 8f, midPass - Vector3.Up * 28f ).Hit;
				var hasLintel = TraceWallRay( midPass + Vector3.Up * (Settings.CrouchHeight + 4f), midPass + Vector3.Up * (Settings.StandHeight + 28f) ).Hit;
				if ( !hasSill || !hasLintel ) continue;

				if ( Titanfall2PilotWindowHintRules.TryComputeAdjustedVelocity(
					origin, velocity, throughTarget, eyeFlat, Settings.Gravity, out var adjusted ) )
				{
					return adjusted;
				}
			}
		}

		return velocity;
	}
}
