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
		// retail's following 0x1801FC150 is window_hint assistance, not a generic collision sweep.
		return Titanfall2PilotJumpSteeringRules.Redirect( velocity, wish, elapsed, Settings.SprintSpeed, true );
	}
}
