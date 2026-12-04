using System;
using Sandbox.Rendering;

namespace Source1;

/// <summary>
/// Projects a Source/Respawn <c>Emit Decal</c> particle renderer onto nearby world geometry via native <see cref="Decal"/>.
/// </summary>
[Category( "Source 1" )]
public sealed class SourceParticleDecalEmitter : ParticleController
{
	private const float MinScale = 0.05f;
	private const float MaxScale = 16f;
	private const float DefaultEmissionDistance = 64f;

	private static readonly Dictionary<string, DecalDefinition> FallbackCache = new( StringComparer.OrdinalIgnoreCase );
	private static readonly string[] IgnoredTags = ["trigger", "player", "playercontroller", "npc", "debris", "ragdoll", "weapon"];

	[Property] public string MountName { get; set; } = "r2";
	[Property] public string[] Materials { get; set; } = [];
	[Property] public float EmissionDistance { get; set; } = DefaultEmissionDistance;
	[Property] public bool RandomizeOrientation { get; set; } = true;

	private DecalDefinition[] _resolved;

	protected override void OnParticleCreated( Particle particle )
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer || Materials is null || Materials.Length == 0 )
			return;

		_resolved ??= ResolveDecals();
		if ( _resolved.Length == 0 )
			return;

		var direction = particle.Velocity.LengthSquared > 0.0001f ? particle.Velocity.Normal : -WorldRotation.Up;
		var distance = MathF.Max( EmissionDistance, 1f );
		var hit = Scene.Trace.Ray( particle.Position, particle.Position + direction * distance )
			.WithoutTags( IgnoredTags )
			.Run();

		if ( !hit.Hit || !hit.GameObject.IsValid() )
			return;

		var definition = _resolved.Length == 1 ? _resolved[0] : _resolved[Game.Random.Int( 0, _resolved.Length - 1 )];
		var normal = hit.Normal.LengthSquared > 0.0001f ? hit.Normal.Normal : -direction;
		var up = MathF.Abs( normal.z ) > 0.99f ? Vector3.Forward : Vector3.Up;

		var mark = new GameObject( true, "particle_decal" )
		{
			Parent = hit.GameObject,
			WorldPosition = hit.HitPosition,
			WorldRotation = Rotation.LookAt( -normal, up ),
			NetworkMode = NetworkMode.Never
		};
		mark.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;

		// Source particle radius acts as the decal size multiplier; Particle.StartScale is stored as full diameter.
		var scale = Math.Clamp( particle.StartScale * 0.5f, MinScale, MaxScale );
		if ( MathF.Abs( scale - 1f ) > 0.01f )
			mark.WorldScale = scale;

		mark.AddComponent<TemporaryEffect>();
		var decal = mark.AddComponent<Decal>( false );
		decal.Decals = [definition];
		decal.Transient = true;
		decal.SortLayer = 1;
		decal.Rotation = RandomizeOrientation ? Game.Random.Float( 0f, 360f ) : 0f;
		decal.Enabled = true;
	}

	private DecalDefinition[] ResolveDecals()
	{
		if ( Sandbox.Mounting.Directory.Get( MountName ) is not SourceGameMount mount )
			return [];

		var definitions = new List<DecalDefinition>( Materials.Length );
		foreach ( var rawPath in Materials )
		{
			if ( string.IsNullOrWhiteSpace( rawPath ) )
				continue;

			var normalized = VmtFile.NormalizePath( rawPath, ".vmt" );
			var definition = TryLoadDecal( mount, normalized );
			if ( definition is not null )
				definitions.Add( definition );
		}

		return definitions.ToArray();
	}

	private DecalDefinition TryLoadDecal( SourceGameMount mount, string normalizedPath )
	{
		if ( mount.HasDecalMaterial( normalizedPath ) )
		{
			try
			{
				return mount.GetDecal( normalizedPath );
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
			{
				Log.Trace( $"{MountName}: particle decal '{normalizedPath}' could not be loaded: {e.Message}" );
				return null;
			}
		}

		var cacheKey = $"{MountName}:{normalizedPath}";
		lock ( FallbackCache )
		{
			if ( FallbackCache.TryGetValue( cacheKey, out var cached ) )
			{
				if ( cached is null || cached.ColorTexture is { IsValid: true, IsError: false } )
					return cached;
				FallbackCache.Remove( cacheKey );
			}
		}

		DecalDefinition created = null;
		try
		{
			var vmt = mount.GetSourceMaterial( normalizedPath ).Source;
			var parameters = new VmtParameters( VmtFile.SelectParameters( vmt ), normalizedPath );
			var baseTexturePath = parameters.String( "$basetexture" );
			if ( !string.IsNullOrWhiteSpace( baseTexturePath ) )
			{
				var sourceTexture = mount.GetSourceTexture( baseTexturePath );
				var color = sourceTexture.GetFrame( 0 );
				if ( color is not null && color.IsValid && !color.IsError )
				{
					var scale = parameters.Float( "$decalscale", 1f );
					if ( scale <= 0f || !float.IsFinite( scale ) )
						scale = 1f;

					var tint = parameters.Vector( "$color", Vector3.One ) * parameters.Vector( "$color2", Vector3.One );
					var linearTint = new Color(
						SourceDecalPixels.Linear( tint.x ),
						SourceDecalPixels.Linear( tint.y ),
						SourceDecalPixels.Linear( tint.z ),
						Math.Clamp( parameters.Float( "$alpha", 1f ), 0f, 1f ) );

					created = new DecalDefinition
					{
						ColorTexture = color,
						Width = color.Width * scale,
						Height = color.Height * scale,
						Tint = linearTint,
						FilterMode = (sourceTexture.Header.Flags & VtfFlags.POINTSAMPLE) != 0 ? FilterMode.Point
							: (sourceTexture.Header.Flags & VtfFlags.TRILINEAR) != 0 ? FilterMode.Trilinear
							: FilterMode.Anisotropic
					};
				}
			}
		}
		catch ( Exception e ) when ( e is FileNotFoundException or IOException or InvalidDataException or NotSupportedException )
		{
			Log.Trace( $"{MountName}: fallback particle decal '{normalizedPath}' could not be loaded: {e.Message}" );
		}

		lock ( FallbackCache )
		{
			FallbackCache[cacheKey] = created;
		}
		return created;
	}
}
