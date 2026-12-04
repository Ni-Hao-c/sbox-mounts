using System;

namespace Source1;

/// <summary>
/// Applies Respawn SpriteCard screen-size fade (<c>$startfadesize</c>/<c>$endfadesize</c>) and
/// PCF <c>Visibility Proxy</c> distance/angle attenuation so large atmospheric fog cards fade cleanly.
/// </summary>
[Category( "Source 1" )]
public sealed class SourceParticleRespawnFade : ParticleController
{
	[Property] public bool HasSizeFade { get; set; }
	[Property] public float StartFadeSize { get; set; } = 10f;
	[Property] public float EndFadeSize { get; set; } = 20f;

	[Property] public bool HasVisibility { get; set; }
	[Property] public float VisibilityDistanceMin { get; set; }
	[Property] public float VisibilityDistanceMax { get; set; }
	[Property] public float VisibilityDotMin { get; set; }
	[Property] public float VisibilityDotMax { get; set; }
	[Property] public bool CullBackFacing { get; set; }
	[Property] public float VisibilityAlphaScaleMax { get; set; } = 1f;

	[Property] public bool HasAlternateAlpha { get; set; }
	[Property] public Curve AlternateAlpha { get; set; }

	[Property] public float MaxDrawDistance { get; set; } = 100000f;

	private readonly Dictionary<Particle, (float Alpha, Color Color)> _saved = new();

	protected override void OnBeforeStep( float delta ) => RestoreSaved();

	protected override void OnAfterStep( float delta ) => ApplyFade();

	protected override void OnUpdate()
	{
		// Paused effects (e.g. warmup_and_pause atmospheric fog cards) do not invoke OnBeforeStep/OnAfterStep.
		if ( ParticleEffect is not { IsValid: true, Paused: true } )
			return;

		RestoreSaved();
		ApplyFade();
	}

	protected override void OnParticleDestroyed( Particle particle ) => _saved.Remove( particle );

	protected override void OnDisabled()
	{
		RestoreSaved();
		base.OnDisabled();
	}

	private void RestoreSaved()
	{
		if ( _saved.Count == 0 )
			return;

		foreach ( var (particle, state) in _saved )
		{
			particle.Alpha = state.Alpha;
			particle.Color = state.Color;
		}
		_saved.Clear();
	}

	private void ApplyFade()
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer || !Scene.Camera.IsValid() )
			return;

		if ( !HasSizeFade && !HasVisibility && !HasAlternateAlpha )
			return;

		var cameraPosition = Scene.Camera.WorldPosition;
		var visibilityAlpha = HasVisibility ? EvaluateVisibility( cameraPosition ) * VisibilityAlphaScaleMax : 1f;
		var scaleX = MathF.Abs( WorldScale.x );

		foreach ( var particle in ParticleEffect.Particles )
		{
			var alphaScale = visibilityAlpha;
			if ( HasAlternateAlpha )
				alphaScale *= Math.Clamp( AlternateAlpha.Evaluate( particle.LifeDelta ), 0f, 1f );

			var screenFade = 1f;
			if ( HasSizeFade )
			{
				// Particle.Size.x stores full sprite diameter; Source SpriteCard compares radius to distance * fadeSize.
				var radius = MathF.Abs( particle.Size.x ) * scaleX * 0.5f;
				var distance = particle.Position.Distance( cameraPosition );
				screenFade = EvaluateSizeFade( radius, distance, StartFadeSize, EndFadeSize );
				alphaScale *= screenFade;
			}

			if ( screenFade >= 1f && alphaScale >= 1f )
				continue;

			_saved[particle] = (particle.Alpha, particle.Color);
			if ( screenFade < 1f )
			{
				particle.Color = new Color(
					particle.Color.r * screenFade,
					particle.Color.g * screenFade,
					particle.Color.b * screenFade,
					particle.Color.a );
			}
			if ( alphaScale < 1f )
				particle.Alpha *= alphaScale;
		}
	}

	private float EvaluateVisibility( Vector3 cameraPosition )
	{
		var direction = WorldPosition - cameraPosition;
		var factor = 1f;

		if ( VisibilityDistanceMin != VisibilityDistanceMax )
			factor *= RemapClamped( direction.Length, VisibilityDistanceMin, VisibilityDistanceMax, 0f, 1f );

		var dot = Vector3.Dot( direction.Normal, WorldRotation.Forward );
		if ( CullBackFacing && dot >= 0f )
			return 0f;

		if ( VisibilityDotMin != VisibilityDotMax )
			factor *= RemapClamped( dot, VisibilityDotMin, VisibilityDotMax, 0f, 1f );

		return factor;
	}

	private static float EvaluateSizeFade( float radius, float distance, float start, float end ) =>
		radius <= start * distance ? 1f
		: distance <= 0f || end <= start ? 0f
		: Math.Clamp( (end * distance - radius) / ((end - start) * distance), 0f, 1f );

	private static float RemapClamped( float value, float inputMin, float inputMax, float outputMin, float outputMax )
	{
		var span = inputMax - inputMin;
		if ( MathF.Abs( span ) < 0.00001f )
			return outputMin;
		var t = Math.Clamp( (value - inputMin) / span, 0f, 1f );
		return float.Lerp( outputMin, outputMax, t );
	}
}
