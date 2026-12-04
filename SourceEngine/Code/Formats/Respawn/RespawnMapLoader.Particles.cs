using System;
using System.Globalization;
using Source1.R2;

namespace Source1;

partial class RespawnMapLoader
{
	private const float MaxParticleWarmupSeconds = 30f;

	private void BuildParticles( List<Dictionary<string, string>> entities, GameObject world, Func<Vector3, bool> keep )
	{
		var brushParents = new Dictionary<string, Dictionary<string, string>>( StringComparer.OrdinalIgnoreCase );
		var namedPoints = new Dictionary<string, Vector3>( StringComparer.OrdinalIgnoreCase );

		foreach ( var entity in entities )
		{
			if ( entity.TryGetValue( "model", out var model ) && model.StartsWith( '*' ) )
				brushParents.TryAdd( model, entity );
		}

		foreach ( var entity in entities )
		{
			if ( entity.TryGetValue( "targetname", out var targetName )
				&& !string.IsNullOrWhiteSpace( targetName )
				&& TryResolveEntityTransform( entity, brushParents, 0, out var transform ) )
			{
				namedPoints.TryAdd( targetName.Trim(), transform.Position );
			}
		}

		GameObject container = null;
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

		foreach ( var entity in entities )
		{
			var classname = entity.GetValueOrDefault( "classname" );
			if ( !string.Equals( classname, "info_particle_system", StringComparison.OrdinalIgnoreCase ) )
				continue;

			if ( entity.TryGetValue( "start_active", out var startActive ) && IsEntityFlagFalse( startActive ) )
				continue;

			var inSkybox = IsEntityFlagTrue( entity.GetValueOrDefault( "in_skybox" ) );
			if ( inSkybox && !skybox )
				continue;

			var effectName = entity.GetValueOrDefault( "effect_name" )?.Trim();
			if ( string.IsNullOrWhiteSpace( effectName ) )
				continue;

			var prefabPath = $"mount://{Host.Ident}/particles/{Uri.EscapeDataString( effectName.ToLowerInvariant() )}.prefab";
			if ( Host.GetByPath( prefabPath ) is null )
				continue;

			if ( !TryResolveEntityTransform( entity, brushParents, 0, out var transform ) )
				continue;

			if ( !keep( transform.Position ) )
				continue;

			// Suppress identical duplicates that appear in both the BSP entity lump and external .ent partitions.
			var dedupeKey = $"{effectName}|{entity.GetValueOrDefault( "origin" )}|{entity.GetValueOrDefault( "angles" )}|{entity.GetValueOrDefault( "targetname" )}";
			if ( !seen.Add( dedupeKey ) )
				continue;

			container ??= new GameObject( true, "particles" ) { Parent = world };

			var go = new GameObject( true, entity.GetValueOrDefault( "targetname" ) ?? effectName )
			{
				Parent = container,
				WorldPosition = transform.Position,
				WorldRotation = transform.Rotation
			};

			var particle = go.AddComponent<MapParticle>();
			particle.EffectName = effectName;

			if ( entity.TryGetValue( "cpoint1", out var cp1Name )
				&& !string.IsNullOrWhiteSpace( cp1Name )
				&& namedPoints.TryGetValue( cp1Name.Trim(), out var cp1Position ) )
			{
				particle.HasControlPoint1 = true;
				particle.ControlPoint1 = cp1Position;
			}

			if ( float.TryParse( entity.GetValueOrDefault( "warmup_time" ), NumberStyles.Float, CultureInfo.InvariantCulture, out var warmup )
				&& float.IsFinite( warmup )
				&& warmup > 0f )
			{
				particle.WarmupTime = Math.Clamp( warmup, 0f, MaxParticleWarmupSeconds );
			}

			particle.WarmupAndPause = IsEntityFlagTrue( entity.GetValueOrDefault( "warmup_and_pause" ) );
		}
	}

	private static bool TryResolveEntityTransform(
		Dictionary<string, string> entity,
		Dictionary<string, Dictionary<string, string>> brushParents,
		int depth,
		out Transform transform )
	{
		transform = Transform.Zero;
		if ( depth > 16 || !entity.TryGetValue( "origin", out var originText ) )
			return false;

		var position = ParseVector( originText );
		var angles = ParseVector( entity.GetValueOrDefault( "angles" ) );
		transform = new Transform( position, new Angles( angles.x, angles.y, angles.z ).ToRotation() );

		if ( !entity.TryGetValue( "parentBrushModel", out var parentModel ) || string.IsNullOrWhiteSpace( parentModel ) )
			return true;

		if ( !brushParents.TryGetValue( parentModel.Trim(), out var parentEntity )
			|| !TryResolveEntityTransform( parentEntity, brushParents, depth + 1, out var parentTransform ) )
		{
			return false;
		}

		transform = parentTransform.ToWorld( transform );
		return true;
	}

	private static bool IsEntityFlagTrue( string value ) =>
		value?.Trim() is { } text
		&& (text == "1" || text.Equals( "true", StringComparison.OrdinalIgnoreCase ));

	private static bool IsEntityFlagFalse( string value ) =>
		value?.Trim() is { } text
		&& (text == "0" || text.Equals( "false", StringComparison.OrdinalIgnoreCase ));
}
