public sealed partial class Titanfall2PilotMoveMode
{
	Titanfall2PilotZipline _zipline;
	Titanfall2PilotZiplineRider _ziplineRider;
	int _ziplineSession = -1;
	float _ziplineFraction;
	int _ziplineDirection = 1;
	bool _ziplineAcquired;
	bool _ziplineActive;
	internal bool IsZiplining => _ziplineActive && _zipline.IsValid() && _zipline.IsUsable;
	internal bool IsHovering => GetComponent<Titanfall2PilotHoverKit>() is { Equipped: true, IsHovering: true };

	internal bool StepZiplineMovement( float dt )
	{
		if ( IsProxy || !Controller.IsValid() || !Controller.Body.IsValid() ) return false;
		// A positional motor must divide by the same delta the physics world will integrate.
		// Using the acceleration adapter's .05s cap here overshoots at slower physics rates.
		dt = MathF.Max( .0001f, Time.Delta );
		_ziplineRider = GetComponent<Titanfall2PilotZiplineRider>();
		if ( _ziplineRider is not { IsValid: true, Active: true } || !_ziplineRider.Line.IsValid()
			|| !_ziplineRider.Line.IsUsable || IsGrapplingActive || Parkour is not { Equipped: true } )
		{
			if ( _ziplineActive ) EndZipline( false );
			return false;
		}
		if ( _ziplineSession != _ziplineRider.Session )
		{
			_ziplineSession = _ziplineRider.Session;
			_zipline = _ziplineRider.Line;
			if ( !Titanfall2PilotZiplineRules.CanReach( Controller.EyeTransform.Position, _zipline.WorldStart, _zipline.WorldEnd ) )
			{
				_ziplineRider.Detach( _ziplineSession );
				_zipline = null;
				return false;
			}
			_ziplineFraction = Titanfall2PilotZiplineRules.ClosestFraction( Controller.EyeTransform.Position, _zipline.WorldStart, _zipline.WorldEnd );
			_ziplineDirection = Titanfall2PilotZiplineRules.ChooseDirection( _zipline.WorldStart, _zipline.WorldEnd, Controller.EyeTransform.Forward, _ziplineFraction );
			_ziplineAcquired = false; _ziplineActive = true;
			Wallrun.End( this ); Wallhang.End( this, playDetachSound: false ); Mantle.Reset(); Slide.End( this, playStopSound: false );
			GetComponent<Titanfall2PilotHoverKit>()?.ResetMotor();
			_engineGroundJumpFired = false;
			_canCoyoteJump = false;
			_doubleJumpsRemaining = 1;
		}
		// Remember the consumed host session locally, so delayed RPC delivery cannot remount after a jump.
		if ( !_ziplineActive ) return false;
		if ( _jumpBuffered || _duckBuffered || (Controller.UseInputControls && Input.Down( Controller.DuckButton )) )
		{
			var jumped = _jumpBuffered;
			ConsumeJumpBuffer(); _duckBuffered = false;
			EndZipline( jumped );
			SyncParkourState();
			return true;
		}
		var start = _zipline.WorldStart; var end = _zipline.WorldEnd;
		if ( !Titanfall2PilotZiplineRules.IsValidSegment( start, end ) ) { EndZipline( false ); return false; }
		// Reconcile progress with resolved physics instead of advancing a clock past collisions.
		if ( _ziplineAcquired ) _ziplineFraction = Titanfall2PilotZiplineRules.ClosestFraction(
			WorldPosition + Vector3.Up * Titanfall2PilotZiplineRules.HandHeight, start, end );
		var nearest = start + (end - start) * Titanfall2PilotZiplineRules.ClosestFraction( WorldPosition + Vector3.Up * Titanfall2PilotZiplineRules.HandHeight, start, end );
		if ( (WorldPosition + Vector3.Up * Titanfall2PilotZiplineRules.HandHeight).Distance( nearest ) > MathF.Max( 32f, _zipline.AutoDetachDistance ) )
		{
			EndZipline( false ); return false;
		}
		if ( _ziplineAcquired && ((_ziplineDirection > 0 && _ziplineFraction >= 1f) || (_ziplineDirection < 0 && _ziplineFraction <= 0f)) )
		{
			EndZipline( false ); return false;
		}
		var fraction = _ziplineAcquired
			? Titanfall2PilotZiplineRules.Advance( _ziplineFraction, _ziplineDirection, Settings.ZiplineSpeed, (end - start).Length, dt )
			: _ziplineFraction;
		var desired = Titanfall2PilotZiplineRules.RiderPosition( start, end, fraction );
		var offset = desired - WorldPosition;
		// Acquiring a rope is a swept physical approach; never teleport through a ceiling/wall to its rail.
		var maxStep = MathF.Max( 1f, Settings.ZiplineSpeed * dt );
		if ( offset.Length > maxStep ) desired = WorldPosition + offset.Normal * maxStep;
		var hit = TracePilotHull( WorldPosition, desired );
		if ( hit.StartedSolid || hit.Hit )
		{
			EndZipline( false );
			// The ordinary motor resumes next step; do not keep driving into the obstacle this tick.
			Controller.Body.Velocity = Vector3.Zero;
			return true;
		}
		_ziplineFraction = fraction;
		if ( !_ziplineAcquired && offset.Length <= maxStep ) _ziplineAcquired = true;
		Controller.Body.Velocity = (desired - WorldPosition) / MathF.Max( .0001f, dt );
		Controller.PreventGrounding( .1f );
		_ziplineRider.IsRiding = true;
		SyncParkourState();
		return true;
	}

	void EndZipline( bool jumped )
	{
		_ziplineActive = false;
		if ( _ziplineRider.IsValid() ) _ziplineRider.Detach( _ziplineSession );
		_zipline = null;
		if ( !Controller.IsValid() || !Controller.Body.IsValid() ) return;
		Controller.RestoreGrounding();
		_wallRepelUntil = .2f;
		if ( jumped )
		{
			var velocity = Controller.Body.Velocity;
			ApplyPilotJump( velocity.WithZ( MathF.Max( velocity.z,
				Titanfall2PilotParkourRules.JumpSpeedForHeight( Settings.JumpHeight, Settings.WorldGravity ) ) ), .15f );
			Parkour?.PlayJumpJetBurst();
		}
	}

	internal bool StepHoverMovement( float dt )
	{
		var kit = GetComponent<Titanfall2PilotHoverKit>();
		if ( kit is not { IsValid: true, Active: true } ) return false;
		var conflict = IsZiplining || IsGrapplingActive || Mantle.IsActive || Wallrun.IsActive || Wallhang.IsActive || Slide.IsActive
			|| Parkour is not { Equipped: true } || Parkour.YieldedToSandbox || Controller.IsSwimming;
		var active = kit.Step( Controller, conflict, _jumpBuffered, _wishDir, Settings, dt );
		if ( active ) { RecordJetUse(); Parkour?.StopFreefallJetSound(); SyncParkourState(); }
		return active;
	}

	internal void ResetAdditionalMovement()
	{
		if ( _ziplineActive ) EndZipline( false );
		GetComponent<Titanfall2PilotHoverKit>()?.ResetMotor();
	}
}
