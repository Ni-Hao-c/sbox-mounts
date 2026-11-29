/// <summary>Retail scripted homing-rate ramp; the shared projectile still owns collision and damage.</summary>
[Hide]
public sealed class Titanfall2MortarMissile : Component
{
	Titanfall2Projectile _projectile;
	GameObject _target;
	Vector3 _targetOffset;
	float _travelTime, _maximumTurn, _turnRate;
	double _startedAt, _nextParameterUpdate;

	internal void Initialize( Titanfall2Projectile projectile, GameObject target, Vector3 offset )
	{
		_projectile = projectile; _target = target; _targetOffset = offset; _startedAt = Time.NowDouble;
		// The retail callback derives the ramp from target origin before applying its
		// random missile target offset, and keeps the target entity moving underneath it.
		var distance = projectile.WorldPosition.Distance( target.WorldPosition );
		_travelTime = Math.Clamp( distance / 7000 * 5, 0.001f, 5 );
		_maximumTurn = MathF.Max( 1, 400 + (distance - 2500) / 4500 * -200 );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || IsProxy || !_projectile.IsValid() || !_target.IsValid() ) return;
		if ( Time.NowDouble >= _nextParameterUpdate )
		{
			var fraction = Math.Clamp( (float)(Time.NowDouble - _startedAt) / _travelTime, 0, 1 );
			_turnRate = float.Lerp( 10, _maximumTurn, fraction * fraction );
			_nextParameterUpdate = Time.NowDouble + 0.25;
		}
		var degrees = _turnRate * Time.Delta;
		var delta = _target.WorldPosition + _targetOffset - _projectile.WorldPosition;
		if ( delta.LengthSquared < 1 || _projectile.Velocity.LengthSquared < 1 ) return;
		var current = Rotation.LookAt( _projectile.Velocity );
		var desired = Rotation.LookAt( delta );
		var rotation = Rotation.Slerp( current, desired, Math.Clamp( degrees / MathF.Max( current.Distance( desired ), 0.001f ), 0, 1 ) );
		_projectile.SetHostVelocity( rotation.Forward * _projectile.Velocity.Length );
	}
}
