using System;
using System.Runtime.InteropServices;

namespace Source1;

partial class RespawnMapLoader
{
	private const int MaxUnsimplifiedHullVertices = 44;

	private readonly List<PhysicsGroupDescription> _worldPhysics = [];

	private static bool NeedsClipRules( uint contents )
	{
		var channels = MapClipRules.Classify( contents );
		return MapClipRules.IsClip( channels ) || (channels == MapClipRules.Channels.None && (contents & BspContents.TitanClip) != 0);
	}

	// Non-solid, non-titanclip, non-fluid CM groups (e.g. BlockLos foliage sight volumes: 13,930 hulls on mp_homestead)
	// participate in no engine collision or fluid queries and add multi-millisecond Physics.NativeStep broadphase cost.
	private static bool HasActiveCollisionGroup( uint contents ) =>
		MapClipRules.Classify( contents ) != MapClipRules.Channels.None
		|| (contents & (BspContents.TitanClip | BspContents.FluidMask)) != 0;

	private void BuildWorldCollision( RespawnBsp bsp, GameObject world, IReadOnlyDictionary<uint, RespawnWorldCollision.Group> groups )
	{
		if ( groups.Keys.Any( NeedsClipRules ) )
			world.GetOrAddComponent<MapClipRules>();

		var textureNames = bsp.TextureNames();
		var surfaceCache = new Dictionary<int, Surface>();
		Surface ResolveTexDataSurface( int texData )
		{
			if ( surfaceCache.TryGetValue( texData, out var cached ) ) return cached;
			var name = texData >= 0 && texData < textureNames.Length ? textureNames[texData] : null;
			var surfaceProp = name is null ? null : ResolveSurfaceProp( name );
			return surfaceCache[texData] = Host.GetSurface( surfaceProp ?? "default", path );
		}

		foreach ( var (contents, group) in groups )
		{
			if ( contents == 0 || !HasActiveCollisionGroup( contents ) ) continue;
			if ( group.BrushHulls.Count == 0 && group.TricollTriangles.Count == 0 ) continue;
			var resourceName = $"source1/{Host.Ident}/{path}/world_cm_{contents:x8}.vphys";
			_worldPhysics.Add( AddWorldCollisionGroup( world, resourceName, contents, group, ResolveTexDataSurface ) );
		}
	}

	private string ResolveSurfaceProp( string materialName )
	{
		if ( Mount.Assets?.GetMaterialSurfaceProp( materialName ) is { Length: > 0 } rpakProp )
			return rpakProp;

		var vmtPath = VmtFile.NormalizePath( materialName, ".vmt" );
		if ( Host.GetContentPath( vmtPath, "" ) is null )
			return null;

		try
		{
			var vmt = VmtFile.Load( vmtPath, p => Host.OpenContentFile( p ), null,
				diagnostic => Log.Trace( $"{diagnostic.Path}:{diagnostic.Line}: {diagnostic.Message}" ) );
			var parameters = new VmtParameters( vmt.Parameters, vmtPath );
			var prop = parameters.String( "$surfaceprop" );
			return string.IsNullOrWhiteSpace( prop ) ? null : prop;
		}
		catch ( Exception e ) when ( e is FileNotFoundException or InvalidDataException or NotSupportedException )
		{
			Log.Trace( $"{path}: surface properties could not be read from '{vmtPath}': {e.Message}" );
			return null;
		}
	}

	private PhysicsGroupDescription AddWorldCollisionGroup( GameObject world, string resourceName, uint contents,
		RespawnWorldCollision.Group group, Func<int, Surface> resolveSurface )
	{
		var channels = MapClipRules.Classify( contents );
		var isTitanClip = (contents & BspContents.TitanClip) != 0;
		var isSolid = channels != MapClipRules.Channels.None || isTitanClip;
		var isFluid = !isSolid && (contents & BspContents.FluidMask) != 0;
		var isSlime = (contents & BspContents.Slime) != 0;

		PhysicsGroupDescription physics;
		Surface fluidSurface = null;
		if ( !isSolid )
		{
			// Trigger-only groups (fluids and non-blocking volumes) need neither Mass nor per-face surface lookup.
			var triggerSurface = isFluid ? (fluidSurface = Host.GetSurface( isSlime ? "slime" : "water", path )) : Host.GetSurface( "default", path );
			var body = new PhysicsBodyBuilder { Surface = triggerSurface };
			foreach ( var hull in group.BrushHulls ) AddBrushHull( body, hull.Vertices );
			if ( group.TricollTriangles.Count > 0 )
				AddTricollMesh( body, group.TricollTriangles, new byte[group.TricollTexData.Count] );
			physics = PhysicsGroupDescription.Create( resourceName, [body], [triggerSurface] );
		}
		else
		{
			var bodies = new Dictionary<Surface, PhysicsBodyBuilder>();
			var surfaces = new List<Surface>();
			var surfaceIndices = new Dictionary<Surface, byte>();

			byte GetMaterial( Surface surface )
			{
				if ( surfaceIndices.TryGetValue( surface, out var index ) )
					return index;
				if ( surfaces.Count >= 256 )
					throw new NotSupportedException( $"{path}: world collision exceeds the native 256-surface material table." );
				index = (byte)surfaces.Count;
				surfaceIndices.Add( surface, index );
				surfaces.Add( surface );
				return index;
			}

			PhysicsBodyBuilder GetBody( Surface surface )
			{
				if ( !bodies.TryGetValue( surface, out var body ) )
				{
					body = new PhysicsBodyBuilder { Mass = 1000, Surface = surface };
					bodies.Add( surface, body );
					GetMaterial( surface );
				}
				return body;
			}

			foreach ( var hull in group.BrushHulls )
				AddBrushHull( GetBody( resolveSurface( hull.TexData ) ), hull.Vertices );

			if ( group.TricollTriangles.Count > 0 )
			{
				var materials = new byte[group.TricollTexData.Count];
				for ( var i = 0; i < materials.Length; i++ )
					materials[i] = GetMaterial( resolveSurface( group.TricollTexData[i] ) );
				AddTricollMesh( GetBody( surfaces[materials[0]] ), group.TricollTriangles, materials );
			}

			physics = PhysicsGroupDescription.Create( resourceName, [.. bodies.Values], surfaces );
		}

		var tag = $"r2_contents_{contents:x8}";
		var child = new GameObject( false, tag ) { Parent = world, IsStatic = true };
		child.Tags.Add( tag );
		var collider = child.AddComponent<PhysicsCollider>();
		collider.Static = true;
		collider.Physics = physics;
		ClassifyCollision( child, collider, contents, channels, fluidSurface, isSlime );
		child.Enabled = true;
		return physics;
	}

	private static void AddBrushHull( PhysicsBodyBuilder body, Vector3[] vertices )
	{
		// A triangulated convex has at most 6V-12 half-edges; native hulls allow 256.
		// IVR retains authored points instead of expanding the hull or dropping it.
		PhysicsBodyBuilder.HullSimplify? simplify = vertices.Length > MaxUnsimplifiedHullVertices
			? new PhysicsBodyBuilder.HullSimplify { Method = PhysicsBodyBuilder.SimplifyMethod.IVR }
			: null;
		body.AddHull( vertices, simplify: simplify );
	}

	private static void AddTricollMesh( PhysicsBodyBuilder body, List<Vector3> triangles, byte[] materials )
	{
		var vertices = new List<Vector3>();
		var vertexIndices = new Dictionary<Vector3, uint>();
		var indices = new uint[triangles.Count];
		for ( var i = 0; i < triangles.Count; i++ )
		{
			var point = triangles[i];
			if ( !vertexIndices.TryGetValue( point, out var index ) )
			{
				index = (uint)vertices.Count;
				vertexIndices.Add( point, index );
				vertices.Add( point );
			}
			indices[i] = index;
		}

		body.AddMesh( CollectionsMarshal.AsSpan( vertices ), indices, materials );
	}

	private static void AddRespawnTags( GameObject child, uint contents )
	{
		if ( (contents & BspContents.NoGrapple) != 0 ) child.Tags.Add( "r2_nograpple" );
		if ( (contents & BspContents.NoClimb) != 0 ) child.Tags.Add( "r2_nowallrun" );
		if ( (contents & BspContents.BlockLos) != 0 ) child.Tags.Add( "r2_blocklos" );
		if ( (contents & BspContents.OperatorClip) != 0 ) child.Tags.Add( "r2_operatorclip" );
	}

	private void ClassifyCollision( GameObject child, PhysicsCollider collider, uint contents,
		MapClipRules.Channels channels, Surface fluidSurface, bool isSlime )
	{
		AddRespawnTags( child, contents );
		var isTitanClip = (contents & BspContents.TitanClip) != 0;

		if ( channels == MapClipRules.AllChannels )
		{
			child.Tags.Add( "world" );
			if ( BspFile.IsWindowOnly( (int)contents ) ) child.Tags.Add( "source1_window" );
			return;
		}
		if ( MapClipRules.IsClip( channels ) )
		{
			// IgnoreTraces would also hide the clip from the player controller's hull sweeps.
			child.Tags.Add( MapClipRules.ClipTag( channels ) );
			child.Tags.Add( "passaudio" );
			// Non-player clips use IsTrigger so they do not exhaust TagExclude[8]; queries opt in via HitTriggers().
			if ( (channels & MapClipRules.Channels.Player) == 0 )
				collider.IsTrigger = true;
			return;
		}
		if ( isTitanClip )
		{
			child.Tags.Add( MapClipRules.TitanClip );
			child.Tags.Add( "passaudio" );
			collider.IsTrigger = true;
			return;
		}

		collider.IsTrigger = true;
		child.Tags.Add( "trigger" );
		if ( fluidSurface is null ) return;

		collider.Surface = fluidSurface;
		child.Tags.Add( "water" );
		if ( isSlime ) child.Tags.Add( "slime" );
		child.AddComponent<WaterImpact>().Mount = Host.Ident;
	}
}
