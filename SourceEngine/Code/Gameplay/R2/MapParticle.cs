using System;

namespace Source1.R2;

/// <summary>
/// Spawns a mounted Titanfall 2 PCF particle system placed by a map's <c>info_particle_system</c> entity.
/// Deferred to <see cref="OnStart"/> so map load stays fast and dedicated/headless servers skip all particle work.
/// </summary>
[Title( "Titanfall 2 Map Particle" )]
[Category( "Source 1" )]
public sealed class MapParticle : Component
{
	private const float WarmupStepSeconds = 1f / 30f;
	private const float MaxWarmupSeconds = 30f;
	private const float DefaultDrawDistance = 100000f;
	private const float CullCheckIntervalSeconds = 0.25f;
	private const float CullHysteresisUnits = 256f;
	private const float AmbientCameraFadeNear = 4f;
	private const float AmbientCameraFadeFar = 24f;

	[Property] public string EffectName { get; set; }
	[Property] public bool HasControlPoint1 { get; set; }
	[Property] public Vector3 ControlPoint1 { get; set; }
	[Property] public float WarmupTime { get; set; }
	[Property] public bool WarmupAndPause { get; set; }

	private GameObject _instance;
	private float _drawDistance = DefaultDrawDistance;
	private TimeSince _lastCullCheck;

	protected override void OnStart()
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer )
			return;
		if ( string.IsNullOrWhiteSpace( EffectName ) )
			return;
		if ( MountedEffects.Prefab( EffectName, "r2" ) is not { } prefab )
			return;

		var effect = prefab.Clone( new CloneConfig
		{
			Parent = GameObject,
			Transform = global::Transform.Zero,
			StartEnabled = false
		} );
		effect.NetworkMode = NetworkMode.Never;
		effect.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;

		// Ambient map particles persist with the level instead of self-destructing during quiet windows.
		foreach ( var temporary in effect.GetComponents<TemporaryEffect>( true ) )
			temporary.Destroy();

		foreach ( var sprite in effect.GetComponentsInChildren<ParticleSpriteRenderer>( true ) )
		{
			if ( sprite.CameraFadeFar <= 0f )
			{
				sprite.CameraFadeNear = AmbientCameraFadeNear;
				sprite.CameraFadeFar = AmbientCameraFadeFar;
			}
		}

		if ( HasControlPoint1 )
		{
			foreach ( var travel in effect.GetComponentsInChildren<SourceParticleTravel>( true ) )
				travel.SetEndPoint( ControlPoint1 );
		}

		_drawDistance = ResolveDrawDistance( effect );
		effect.Enabled = true;
		_instance = effect;

		var warmup = Math.Clamp( WarmupTime, 0f, MaxWarmupSeconds );
		if ( warmup > 0f )
		{
			foreach ( var particleEffect in effect.GetComponentsInChildren<ParticleEffect>( true ) )
			{
				for ( var remaining = warmup; remaining > 0f; remaining -= WarmupStepSeconds )
					particleEffect.Step( MathF.Min( remaining, WarmupStepSeconds ) );
			}
		}

		if ( WarmupAndPause )
		{
			foreach ( var emitter in effect.GetComponentsInChildren<ParticleEmitter>( true ) )
				emitter.Enabled = false;
			foreach ( var particleEffect in effect.GetComponentsInChildren<ParticleEffect>( true ) )
				particleEffect.Paused = true;
		}

		UpdateDrawDistanceVisibility();
	}

	protected override void OnUpdate()
	{
		if ( !_instance.IsValid() || _drawDistance >= DefaultDrawDistance || _lastCullCheck < CullCheckIntervalSeconds )
			return;

		_lastCullCheck = 0;
		UpdateDrawDistanceVisibility();
	}

	protected override void OnDestroy()
	{
		if ( _instance.IsValid() )
			_instance.Destroy();
		_instance = null;
	}

	private void UpdateDrawDistanceVisibility()
	{
		if ( !_instance.IsValid() || _drawDistance >= DefaultDrawDistance || !Scene.Camera.IsValid() )
			return;

		var limit = _instance.Enabled ? _drawDistance + CullHysteresisUnits : _drawDistance;
		var visible = Scene.Camera.WorldPosition.DistanceSquared( WorldPosition ) <= limit * limit;
		if ( _instance.Enabled != visible )
			_instance.Enabled = visible;
	}

	private static float ResolveDrawDistance( GameObject effect )
	{
		var maxDistance = 0f;
		var hasLimitedDistance = false;

		foreach ( var fade in effect.GetComponentsInChildren<SourceParticleRespawnFade>( true ) )
		{
			if ( fade.MaxDrawDistance > 0f && fade.MaxDrawDistance < DefaultDrawDistance )
			{
				maxDistance = MathF.Max( maxDistance, fade.MaxDrawDistance );
				hasLimitedDistance = true;
			}
		}

		return hasLimitedDistance ? maxDistance : DefaultDrawDistance;
	}
}
