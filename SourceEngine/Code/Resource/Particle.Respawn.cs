using System;

namespace Source1;

internal sealed partial class SourceParticlePrefabLoader
{
	private bool ShouldSkipChild( PcfFile.Element child ) =>
		Host?.Ident == "r2" && (child.Boolean( "mute" ) || child.Boolean( "end cap effect" ));

	sealed partial class SystemImport
	{
		private const float DefaultDrawDistance = 100000f;

		private bool TryRespawnOperator( PcfFile.Element op )
		{
			if ( loader.Host?.Ident != "r2" )
				return false;

			var name = Name( op );
			if ( name.Equals( "Alpha Fade In Simple", StringComparison.OrdinalIgnoreCase )
				|| name.Equals( "Alpha Fade Out Simple", StringComparison.OrdinalIgnoreCase ) )
			{
				var fadeOut = name.Equals( "Alpha Fade Out Simple", StringComparison.OrdinalIgnoreCase );
				var key = fadeOut ? "proportional fade out time" : "proportional fade in time";
				var duration = Math.Clamp( op.Number( key, 0.25f ), 0f, 1f );
				var fade = AlphaOperator<SourceParticleAlphaFade>();
				fade.FadeOut = fadeOut;
				fade.Offset = 0f;
				fade.Duration = new( duration, duration );
				fade.Edge = 0f;
				fade.Proportional = true;
				fade.Ease = false;
				fade.Bias = 0.5f;
				return true;
			}

			return false;
		}

		private bool TryRespawnGraphScalar( PcfFile.Element op, int field, float[][] points )
		{
			if ( loader.Host?.Ident != "r2" || field != AlternateAlphaField || points.Length == 0 )
				return false;

			if ( (int)op.Number( "output op" ) is not (1 or 3) || !op.Boolean( "graph time is in lifespans", true ) )
				return false;

			var usesAlternateAlpha = Ops( "renderers" ).Any( r =>
				Name( r ) is "render_animated_sprites" or "render_sprite_trail"
				&& r.Boolean( "post-multiply alpha with alpha alternate" ) );
			if ( !usesAlternateAlpha )
				return false;

			var min = op.Number( "output minimum" );
			var max = op.Number( "output maximum", 1f );
			float Evaluate( float life )
			{
				var after = Array.FindIndex( points, p => p[0] >= life );
				var graph = after switch
				{
					< 0 => points[^1][1],
					0 => points[0][1],
					_ => float.Lerp( points[after - 1][1], points[after][1],
						(life - points[after - 1][0]) / MathF.Max( points[after][0] - points[after - 1][0], 0.0001f ) )
				};
				return Math.Clamp( float.Lerp( min, max, graph ), 0f, 1f );
			}

			// Apply alternate alpha as a post-multiplier so primary alpha operators and radius alpha remain active.
			var fade = root.GetOrAddComponent<SourceParticleRespawnFade>();
			if ( fade.HasAlternateAlpha )
			{
				var previous = fade.AlternateAlpha;
				fade.AlternateAlpha = SourceParticleMath.Sample( life => previous.Evaluate( life ) * Evaluate( life ) );
			}
			else
			{
				fade.HasAlternateAlpha = true;
				fade.AlternateAlpha = SourceParticleMath.Sample( Evaluate );
			}
			return true;
		}

		private bool TryRespawnRenderer( PcfFile.Element op )
		{
			if ( loader.Host?.Ident != "r2" )
				return false;

			var name = Name( op );
			if ( name.Equals( "Emit Decal", StringComparison.OrdinalIgnoreCase ) )
			{
				EmitDecalRenderer( op );
				return true;
			}

			if ( name.Equals( "render_screen_velocity_rotate", StringComparison.OrdinalIgnoreCase ) )
			{
				ScreenVelocityRotateRenderer( op );
				return true;
			}

			return false;
		}

		private void ConfigureRespawnSpriteRenderer( PcfFile.Element op, VmtParameters parameters, ParticleSpriteRenderer renderer )
		{
			if ( loader.Host?.Ident != "r2" )
				return;

			var hasStartFade = !string.IsNullOrWhiteSpace( parameters.String( "$startfadesize" ) );
			var hasEndFade = !string.IsNullOrWhiteSpace( parameters.String( "$endfadesize" ) );
			var startFadeSize = parameters.Float( "$startfadesize", 10f );
			var endFadeSize = parameters.Float( "$endfadesize", 20f );
			var hasSizeFade = (hasStartFade || hasEndFade)
				&& float.IsFinite( startFadeSize )
				&& float.IsFinite( endFadeSize )
				&& startFadeSize >= 0f
				&& endFadeSize > startFadeSize;

			var distMin = op.Number( "Visibility input distance minimum" );
			var distMax = op.Number( "Visibility input distance maximum" );
			var dotMin = op.Number( "Visibility input dot minimum" );
			var dotMax = op.Number( "Visibility input dot maximum" );
			var cullBackFacing = (int)op.Number( "cull system when CP normal faces away from camera", -1 ) >= 0;
			var alphaScaleMax = Math.Clamp( op.Number( "Visibility Alpha Scale maximum", 1f ), 0f, 1f );
			var hasVisibility = distMin != distMax || dotMin != dotMax || cullBackFacing || alphaScaleMax < 1f;

			// Apply static Visibility Radius Scale directly when min/max agree (common on TF2 atmospheric fog cards).
			var radiusMin = op.Number( "Visibility Radius Scale minimum", 1f );
			var radiusMax = op.Number( "Visibility Radius Scale maximum", 1f );
			if ( radiusMin > 0f && MathF.Abs( radiusMin - radiusMax ) < 0.001f && MathF.Abs( radiusMin - 1f ) > 0.001f )
				effect.InitialScale = Scaled( effect.InitialScale, radiusMin );

			var maxDrawDistance = Math.Clamp( system.Number( "maximum draw distance", DefaultDrawDistance ), 0f, DefaultDrawDistance );
			if ( !hasSizeFade && !hasVisibility && maxDrawDistance >= DefaultDrawDistance )
				return;

			var fade = root.GetOrAddComponent<SourceParticleRespawnFade>();
			fade.HasSizeFade = hasSizeFade;
			fade.StartFadeSize = startFadeSize;
			fade.EndFadeSize = endFadeSize;
			fade.HasVisibility = hasVisibility;
			fade.VisibilityDistanceMin = distMin;
			fade.VisibilityDistanceMax = distMax;
			fade.VisibilityDotMin = dotMin;
			fade.VisibilityDotMax = dotMax;
			fade.CullBackFacing = cullBackFacing;
			fade.VisibilityAlphaScaleMax = alphaScaleMax;
			fade.MaxDrawDistance = maxDrawDistance;
		}

		private void EmitDecalRenderer( PcfFile.Element op )
		{
			var materials = new List<string>( 4 );
			for ( var i = 0; i < 4; i++ )
			{
				var path = op.Text( $"material {i}" ).Trim();
				if ( path.Length > 0 )
					materials.Add( path );
			}

			if ( materials.Count == 0 )
			{
				Skip( op, "no decal materials" );
				return;
			}

			var emitter = root.AddComponent<SourceParticleDecalEmitter>();
			emitter.MountName = loader.Host.Ident;
			emitter.Materials = materials.ToArray();
			emitter.EmissionDistance = MathF.Max( 1f, op.Number( "emission distance", 64f ) );
			emitter.RandomizeOrientation = op.Boolean( "randomize orientation", true );
		}

		private void ScreenVelocityRotateRenderer( PcfFile.Element op )
		{
			var rotator = root.AddComponent<SourceParticleScreenVelocityRotate>();
			rotator.ForwardAngle = op.Number( "forward_angle" );
			rotator.RotateRate = op.Number( "rotate_rate(dps)" );
		}
	}
}
