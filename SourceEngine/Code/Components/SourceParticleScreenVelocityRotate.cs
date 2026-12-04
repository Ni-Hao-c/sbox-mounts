using System;

namespace Source1;

/// <summary>
/// Aligns each sprite's screen-space roll with its projected velocity (<c>render_screen_velocity_rotate</c>).
/// </summary>
[Category( "Source 1" )]
public sealed class SourceParticleScreenVelocityRotate : ParticleController
{
	[Property] public float ForwardAngle { get; set; }
	[Property] public float RotateRate { get; set; }

	private Vector3 _cameraRight;
	private Vector3 _cameraUp;
	private bool _hasCamera;
	private float _delta;

	protected override void OnBeforeStep( float delta )
	{
		_delta = delta;
		if ( Application.IsHeadless || Application.IsDedicatedServer || Scene?.Camera is not { } camera )
		{
			_hasCamera = false;
			return;
		}

		var rotation = camera.WorldRotation;
		_cameraRight = rotation.Right;
		_cameraUp = rotation.Up;
		_hasCamera = true;
	}

	protected override void OnParticleStep( Particle particle, float life )
	{
		if ( !_hasCamera )
			return;

		var velocity = particle.Velocity;
		var vx = Vector3.Dot( velocity, _cameraRight );
		var vy = Vector3.Dot( velocity, _cameraUp );
		if ( vx * vx + vy * vy < 0.0001f )
			return;

		var targetRoll = MathF.Atan2( vy, vx ).RadianToDegree() + ForwardAngle;
		if ( RotateRate > 0f && _delta > 0f )
		{
			var maxStep = RotateRate * _delta;
			var diff = MathF.IEEERemainder( targetRoll - particle.Angles.roll, 360f );
			targetRoll = particle.Angles.roll + Math.Clamp( diff, -maxStep, maxStep );
		}

		particle.StartAngles.roll = targetRoll;
		particle.Angles.roll = targetRoll;
	}
}
