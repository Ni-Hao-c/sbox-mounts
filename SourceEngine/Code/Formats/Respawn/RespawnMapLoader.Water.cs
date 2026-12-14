using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Source1;

partial class RespawnMapLoader
{
	private const float WaterFlatNormalZ = 0.99f;
	private const float WaterMaxTriangleDz = 0.5f;
	private const float WaterMaxComponentDz = 1.0f;
	private const float WaterMinArea = 150_000f;
	private const float WaterMinExtent = 200f;
	private const float WaterOceanArea = 20_000_000f;
	private const float WaterFastPassFill = 0.92f;
	private const float WaterMinObbFill = 0.40f;
	private const float WaterMaxOceanDryFlood = 0.015f;
	private const float WaterMaxPoolDryFlood = 0.03f;
	private const float WaterMaxPoolDryDepth = 16f;
	private const float WaterDualLayerMaxDz = 4.0f;
	private const float WaterDualLayerMinOverlap = 0.80f;
	private const int WaterMaxBodiesPerMap = 4;
	private const int WaterFloodGridResolution = 24;

	private static readonly string[] NonPlanarWaterTokens = ["frozen", "rapid", "whtwsh", "foam", "puddle", "decal", "whirlpool"];

	private readonly record struct WaterTriangle( Vector3 A, Vector3 B, Vector3 C, int MeshIndex, int TriIndex, string MaterialName, bool IsSlime );
	private readonly record struct SolidWorldTriangle( Vector3 A, Vector3 B, Vector3 C, float MinX, float MaxX, float MinY, float MaxY );

	private sealed class FlatWaterBodyPlan
	{
		public Vector2 Center { get; set; }
		public float SurfaceZ { get; set; }
		public float Width { get; set; }
		public float Length { get; set; }
		public float YawDegrees { get; set; }
		public float Area { get; set; }
		public float MedianDepth { get; set; }
		public float MaxDepth { get; set; }
		public bool IsOcean { get; set; }
		public bool IsSlimeOrRed { get; set; }
		public HashSet<(int MeshIndex, int TriIndex)> SuppressedTriangles { get; } = [];
	}

	private static bool IsFlatWaterCandidateMaterial( string materialName )
	{
		if ( string.IsNullOrEmpty( materialName ) )
			return false;
		foreach ( var token in NonPlanarWaterTokens )
		{
			if ( materialName.Contains( token, StringComparison.OrdinalIgnoreCase ) )
				return false;
		}
		return true;
	}

	/// <summary>
	/// Identifies safe flat world water basins (oceans, rectangular channels, pools) that can be replaced
	/// by native <see cref="WaterBody"/> without overflowing onto dry terrain.
	/// </summary>
	private static (List<FlatWaterBodyPlan> Plans, HashSet<(int MeshIndex, int TriIndex)> Suppressed) PlanFlatWaterBodies(
		List<WaterTriangle> waterTriangles,
		List<SolidWorldTriangle> solidTriangles )
	{
		if ( waterTriangles.Count == 0 )
			return ([], []);

		// Split horizontal upward-facing triangles into connected components by 1u-quantized vertices and Z band.
		var flatIndices = new List<int>( waterTriangles.Count );
		var parent = new int[waterTriangles.Count];
		for ( var i = 0; i < parent.Length; i++ )
			parent[i] = i;

		int Find( int x )
		{
			var root = x;
			while ( parent[root] != root ) root = parent[root];
			while ( parent[x] != root ) { var next = parent[x]; parent[x] = root; x = next; }
			return root;
		}

		void Union( int a, int b )
		{
			var ra = Find( a );
			var rb = Find( b );
			if ( ra != rb ) parent[rb] = ra;
		}

		var vertexOwners = new Dictionary<(int X, int Y, int Z), int>();
		void ConnectVertex( int triIdx, Vector3 p )
		{
			var key = ((int)MathF.Round( p.x ), (int)MathF.Round( p.y ), (int)MathF.Round( p.z ));
			if ( vertexOwners.TryGetValue( key, out var prev ) )
				Union( triIdx, prev );
			else
				vertexOwners.Add( key, triIdx );
		}

		for ( var i = 0; i < waterTriangles.Count; i++ )
		{
			var tri = waterTriangles[i];
			var minZ = MathF.Min( tri.A.z, MathF.Min( tri.B.z, tri.C.z ) );
			var maxZ = MathF.Max( tri.A.z, MathF.Max( tri.B.z, tri.C.z ) );
			if ( maxZ - minZ > WaterMaxTriangleDz )
				continue;
			var normal = Vector3.Cross( tri.B - tri.A, tri.C - tri.A ).Normal;
			if ( MathF.Abs( normal.z ) < WaterFlatNormalZ )
				continue;
			flatIndices.Add( i );
			ConnectVertex( i, tri.A );
			ConnectVertex( i, tri.B );
			ConnectVertex( i, tri.C );
		}

		if ( flatIndices.Count == 0 )
			return ([], []);

		var components = new Dictionary<int, List<int>>();
		foreach ( var idx in flatIndices )
		{
			var root = Find( idx );
			if ( !components.TryGetValue( root, out var list ) )
				components[root] = list = [];
			list.Add( idx );
		}

		var accepted = new List<FlatWaterBodyPlan>();
		foreach ( var comp in components.Values )
		{
			var plan = EvaluateWaterComponent( comp, waterTriangles, solidTriangles );
			if ( plan is not null )
				accepted.Add( plan );
		}

		if ( accepted.Count == 0 )
			return ([], []);

		var merged = MergeDualLayerPlans( accepted );
		var selected = merged.OrderByDescending( p => p.Area ).Take( WaterMaxBodiesPerMap ).ToList();
		var suppressed = new HashSet<(int MeshIndex, int TriIndex)>();
		foreach ( var plan in selected )
			suppressed.UnionWith( plan.SuppressedTriangles );
		return (selected, suppressed);
	}

	private static FlatWaterBodyPlan EvaluateWaterComponent(
		List<int> triIndices,
		List<WaterTriangle> waterTriangles,
		List<SolidWorldTriangle> solidTriangles )
	{
		var minZ = float.PositiveInfinity;
		var maxZ = float.NegativeInfinity;
		var waterArea = 0f;
		var points2D = new List<Vector2>( triIndices.Count * 3 );
		var isSlimeOrRed = false;
		var compTris = new List<WaterTriangle>( triIndices.Count );

		foreach ( var idx in triIndices )
		{
			var t = waterTriangles[idx];
			compTris.Add( t );
			minZ = MathF.Min( minZ, MathF.Min( t.A.z, MathF.Min( t.B.z, t.C.z ) ) );
			maxZ = MathF.Max( maxZ, MathF.Max( t.A.z, MathF.Max( t.B.z, t.C.z ) ) );
			points2D.Add( new Vector2( t.A.x, t.A.y ) );
			points2D.Add( new Vector2( t.B.x, t.B.y ) );
			points2D.Add( new Vector2( t.C.x, t.C.y ) );
			var cross = (t.B.x - t.A.x) * (t.C.y - t.A.y) - (t.B.y - t.A.y) * (t.C.x - t.A.x);
			waterArea += 0.5f * MathF.Abs( cross );
			if ( t.IsSlime || t.MaterialName.Contains( "red_water", StringComparison.OrdinalIgnoreCase ) )
				isSlimeOrRed = true;
		}

		if ( maxZ - minZ > WaterMaxComponentDz || waterArea < WaterMinArea )
			return null;

		var (center, width, length, yawDeg) = ComputeMinimumAreaObb( points2D );
		if ( MathF.Min( width, length ) < WaterMinExtent )
			return null;

		var obbArea = width * length;
		var fillRatio = obbArea > 1f ? Math.Clamp( waterArea / obbArea, 0f, 1f ) : 0f;
		if ( fillRatio < WaterMinObbFill )
			return null;

		var surfaceZ = maxZ;
		var isOcean = waterArea >= WaterOceanArea;
		var (dryFloodRatio, worstDryBelow, medDepth, maxDepth) = SampleObbTerrain(
			center, width, length, yawDeg, surfaceZ, compTris, solidTriangles );

		if ( fillRatio < WaterFastPassFill )
		{
			var allowedFlood = isOcean ? WaterMaxOceanDryFlood : WaterMaxPoolDryFlood;
			if ( dryFloodRatio > allowedFlood )
				return null;
			if ( !isOcean && worstDryBelow > WaterMaxPoolDryDepth )
				return null;
		}

		var plan = new FlatWaterBodyPlan
		{
			Center = center,
			SurfaceZ = surfaceZ,
			Width = width,
			Length = length,
			YawDegrees = yawDeg,
			Area = waterArea,
			MedianDepth = medDepth,
			MaxDepth = maxDepth,
			IsOcean = isOcean,
			IsSlimeOrRed = isSlimeOrRed
		};
		foreach ( var t in compTris )
			plan.SuppressedTriangles.Add( (t.MeshIndex, t.TriIndex) );
		return plan;
	}

	private static (float DryFloodRatio, float WorstDryBelow, float MedianDepth, float MaxDepth) SampleObbTerrain(
		Vector2 center,
		float width,
		float length,
		float yawDeg,
		float surfaceZ,
		List<WaterTriangle> waterTris,
		List<SolidWorldTriangle> solidTris )
	{
		var rad = yawDeg * (MathF.PI / 180f);
		var axisX = new Vector2( MathF.Cos( rad ), MathF.Sin( rad ) );
		var axisY = new Vector2( -axisX.y, axisX.x );
		var halfW = width * 0.5f;
		var halfL = length * 0.5f;

		// Compute conservative world XY bounds for this OBB to pre-filter solid triangles.
		var extX = MathF.Abs( axisX.x ) * halfW + MathF.Abs( axisY.x ) * halfL;
		var extY = MathF.Abs( axisX.y ) * halfW + MathF.Abs( axisY.y ) * halfL;
		var boxMinX = center.x - extX;
		var boxMaxX = center.x + extX;
		var boxMinY = center.y - extY;
		var boxMaxY = center.y + extY;

		var localSolids = new List<SolidWorldTriangle>();
		foreach ( var s in solidTris )
		{
			if ( s.MaxX < boxMinX || s.MinX > boxMaxX || s.MaxY < boxMinY || s.MinY > boxMaxY )
				continue;
			localSolids.Add( s );
		}

		var drySamples = 0;
		var floodedDry = 0;
		var worstDryBelow = 0f;
		var depths = new List<float>();
		const int n = WaterFloodGridResolution;
		for ( var gx = 0; gx < n; gx++ )
		{
			var u = ((gx + 0.5f) / n - 0.5f) * width;
			for ( var gy = 0; gy < n; gy++ )
			{
				var v = ((gy + 0.5f) / n - 0.5f) * length;
				var p = center + axisX * u + axisY * v;
				var inWater = PointInAnyWaterTriangle( p, waterTris );
				var hasSurfaceBelow = TrySampleHighestTerrainBelow( p, surfaceZ + 32f, localSolids, out var highestZ );
				if ( inWater )
				{
					if ( hasSurfaceBelow && highestZ <= surfaceZ )
						depths.Add( surfaceZ - highestZ );
					continue;
				}
				drySamples++;
				if ( hasSurfaceBelow && highestZ < surfaceZ - 2f )
				{
					floodedDry++;
					worstDryBelow = MathF.Max( worstDryBelow, surfaceZ - highestZ );
				}
			}
		}

		var totalSamples = n * n;
		var dryFloodRatio = drySamples > 0 ? (float)floodedDry / totalSamples : 0f;
		depths.Sort();
		var medDepth = depths.Count > 0 ? depths[depths.Count / 2] : 32f;
		var maxDepth = depths.Count > 0 ? depths[^1] : 64f;
		return (dryFloodRatio, worstDryBelow, medDepth, maxDepth);
	}

	private static bool PointInAnyWaterTriangle( Vector2 p, List<WaterTriangle> tris )
	{
		foreach ( var t in tris )
		{
			if ( PointInTriangle2D( p, t.A, t.B, t.C, out _, out _, out _ ) )
				return true;
		}
		return false;
	}

	private static bool TrySampleHighestTerrainBelow( Vector2 p, float ceilingZ, List<SolidWorldTriangle> tris, out float highestZ )
	{
		highestZ = float.NegativeInfinity;
		var found = false;
		foreach ( var t in tris )
		{
			if ( p.x < t.MinX || p.x > t.MaxX || p.y < t.MinY || p.y > t.MaxY )
				continue;
			if ( !PointInTriangle2D( p, t.A, t.B, t.C, out var w0, out var w1, out var w2 ) )
				continue;
			var z = w0 * t.A.z + w1 * t.B.z + w2 * t.C.z;
			if ( z > ceilingZ )
				continue;
			if ( !found || z > highestZ )
			{
				highestZ = z;
				found = true;
			}
		}
		return found;
	}

	private static bool PointInTriangle2D( Vector2 p, Vector3 a, Vector3 b, Vector3 c, out float w0, out float w1, out float w2 )
	{
		var v0x = b.x - a.x; var v0y = b.y - a.y;
		var v1x = c.x - a.x; var v1y = c.y - a.y;
		var v2x = p.x - a.x; var v2y = p.y - a.y;
		var denom = v0x * v1y - v1x * v0y;
		if ( MathF.Abs( denom ) < 1e-6f )
		{
			w0 = w1 = w2 = 0f;
			return false;
		}
		var inv = 1f / denom;
		w1 = (v2x * v1y - v1x * v2y) * inv;
		w2 = (v0x * v2y - v2x * v0y) * inv;
		w0 = 1f - w1 - w2;
		return w0 >= -1e-4f && w1 >= -1e-4f && w2 >= -1e-4f;
	}

	private static List<FlatWaterBodyPlan> MergeDualLayerPlans( List<FlatWaterBodyPlan> plans )
	{
		var result = new List<FlatWaterBodyPlan>();
		foreach ( var plan in plans.OrderByDescending( p => p.SurfaceZ ) )
		{
			FlatWaterBodyPlan duplicate = null;
			foreach ( var existing in result )
			{
				if ( MathF.Abs( existing.SurfaceZ - plan.SurfaceZ ) > WaterDualLayerMaxDz )
					continue;
				if ( ApproxAabbOverlapRatio( existing, plan ) >= WaterDualLayerMinOverlap )
				{
					duplicate = existing;
					break;
				}
			}
			if ( duplicate is not null )
			{
				duplicate.SuppressedTriangles.UnionWith( plan.SuppressedTriangles );
				duplicate.IsSlimeOrRed |= plan.IsSlimeOrRed;
				continue;
			}
			result.Add( plan );
		}
		return result;
	}

	private static float ApproxAabbOverlapRatio( FlatWaterBodyPlan a, FlatWaterBodyPlan b )
	{
		static (Vector2 Min, Vector2 Max) BoundsOf( FlatWaterBodyPlan p )
		{
			var rad = p.YawDegrees * (MathF.PI / 180f);
			var c = MathF.Abs( MathF.Cos( rad ) );
			var s = MathF.Abs( MathF.Sin( rad ) );
			var ex = (c * p.Width + s * p.Length) * 0.5f;
			var ey = (s * p.Width + c * p.Length) * 0.5f;
			return (p.Center - new Vector2( ex, ey ), p.Center + new Vector2( ex, ey ));
		}
		var (aMin, aMax) = BoundsOf( a );
		var (bMin, bMax) = BoundsOf( b );
		var ix = MathF.Max( 0f, MathF.Min( aMax.x, bMax.x ) - MathF.Max( aMin.x, bMin.x ) );
		var iy = MathF.Max( 0f, MathF.Min( aMax.y, bMax.y ) - MathF.Max( aMin.y, bMin.y ) );
		var inter = ix * iy;
		var minArea = MathF.Min( (aMax.x - aMin.x) * (aMax.y - aMin.y), (bMax.x - bMin.x) * (bMax.y - bMin.y) );
		return minArea > 1f ? inter / minArea : 0f;
	}

	private static (Vector2 Center, float Width, float Length, float YawDegrees) ComputeMinimumAreaObb( List<Vector2> points )
	{
		var minX = float.PositiveInfinity; var maxX = float.NegativeInfinity;
		var minY = float.PositiveInfinity; var maxY = float.NegativeInfinity;
		foreach ( var p in points )
		{
			if ( p.x < minX ) minX = p.x; if ( p.x > maxX ) maxX = p.x;
			if ( p.y < minY ) minY = p.y; if ( p.y > maxY ) maxY = p.y;
		}
		var aabbCenter = new Vector2( (minX + maxX) * 0.5f, (minY + maxY) * 0.5f );
		var aabbW = maxX - minX;
		var aabbL = maxY - minY;
		var aabbArea = aabbW * aabbL;

		var hull = ComputeConvexHull2D( points );
		if ( hull.Count < 3 )
			return (aabbCenter, aabbW, aabbL, 0f);

		var bestArea = aabbArea;
		var bestCenter = aabbCenter;
		var bestW = aabbW;
		var bestL = aabbL;
		var bestYaw = 0f;

		for ( var i = 0; i < hull.Count; i++ )
		{
			var edge = hull[(i + 1) % hull.Count] - hull[i];
			var edgeLen = edge.Length;
			if ( edgeLen < 1e-4f )
				continue;
			var ux = edge / edgeLen;
			var uy = new Vector2( -ux.y, ux.x );
			var minU = float.PositiveInfinity; var maxU = float.NegativeInfinity;
			var minV = float.PositiveInfinity; var maxV = float.NegativeInfinity;
			foreach ( var p in hull )
			{
				var u = p.x * ux.x + p.y * ux.y;
				var v = p.x * uy.x + p.y * uy.y;
				if ( u < minU ) minU = u; if ( u > maxU ) maxU = u;
				if ( v < minV ) minV = v; if ( v > maxV ) maxV = v;
			}
			var w = maxU - minU;
			var l = maxV - minV;
			var area = w * l;
			if ( area < bestArea )
			{
				bestArea = area;
				bestW = w;
				bestL = l;
				bestCenter = ux * ((minU + maxU) * 0.5f) + uy * ((minV + maxV) * 0.5f);
				bestYaw = MathF.Atan2( ux.y, ux.x ) * (180f / MathF.PI);
			}
		}

		// Snap near-axis-aligned or negligible OBB improvements back to clean axis-aligned WaterBody.
		var mod90 = MathF.Abs( bestYaw % 90f );
		if ( bestArea >= aabbArea * 0.95f || mod90 < 2f || MathF.Abs( mod90 - 90f ) < 2f )
			return (aabbCenter, aabbW, aabbL, 0f);

		return (bestCenter, bestW, bestL, bestYaw);
	}

	private static List<Vector2> ComputeConvexHull2D( List<Vector2> points )
	{
		var sorted = points.OrderBy( p => p.x ).ThenBy( p => p.y ).ToList();
		var lower = new List<Vector2>();
		static float Cross( Vector2 o, Vector2 a, Vector2 b ) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
		foreach ( var p in sorted )
		{
			while ( lower.Count >= 2 && Cross( lower[^2], lower[^1], p ) <= 0f )
				lower.RemoveAt( lower.Count - 1 );
			lower.Add( p );
		}
		var upper = new List<Vector2>();
		for ( var i = sorted.Count - 1; i >= 0; i-- )
		{
			var p = sorted[i];
			while ( upper.Count >= 2 && Cross( upper[^2], upper[^1], p ) <= 0f )
				upper.RemoveAt( upper.Count - 1 );
			upper.Add( p );
		}
		lower.RemoveAt( lower.Count - 1 );
		upper.RemoveAt( upper.Count - 1 );
		lower.AddRange( upper );
		return lower;
	}

	private void BuildFlatWaterBodies( GameObject world, List<FlatWaterBodyPlan> plans )
	{
		for ( var i = 0; i < plans.Count; i++ )
		{
			var plan = plans[i];
			var go = new GameObject( true, plan.IsOcean ? "ocean" : $"water_body_{i}" )
			{
				Parent = world,
				LocalPosition = new Vector3( plan.Center.x, plan.Center.y, plan.SurfaceZ ),
				LocalRotation = plan.YawDegrees != 0f ? Rotation.FromYaw( plan.YawDegrees ) : Rotation.Identity
			};
			var water = go.AddComponent<WaterBody>( false );
			water.Ocean = false;
			water.Size = new Vector2( plan.Width, plan.Length );
			water.Depth = plan.IsOcean ? 512f : Math.Clamp( plan.MaxDepth + 32f, 32f, 512f );
			water.Material = CreateWaterBodyMaterial( plan );
			var enableWaves = plan.IsOcean || plan.MedianDepth >= 24f;
			water.Waves = enableWaves;
			if ( enableWaves )
			{
				water.WaveHeight = MathF.Min( plan.IsOcean ? 4f : 2.5f, MathF.Max( 1f, plan.MedianDepth * 0.18f ) );
				water.WaveLength = plan.IsOcean ? 512f : 256f;
				water.WaveWidth = plan.IsOcean ? 512f : 256f;
				water.WaveSteepness = 0.25f;
				water.WaveSpeed = 0.75f;
			}
			water.Reflections = WaterBody.ReflectionType.ScreenSpace;
			water.ReflectionEnvironment = WaterBody.EnvironmentMode.Sky;
			water.Enabled = true;
		}
	}

	private static Material CreateWaterBodyMaterial( FlatWaterBodyPlan plan )
	{
		if ( plan.IsOcean )
			return Material.Load( "materials/water/blue.water.vmat" );
		if ( plan.IsSlimeOrRed )
		{
			var redWater = Material.Load( "materials/water/dark.water.vmat" )?.CreateCopy();
			if ( redWater is not null )
			{
				redWater.Set( "SurfaceColor", new Vector3( 0.18f, 0.035f, 0.02f ) );
				redWater.Set( "WaterFogColor", new Vector3( 0.16f, 0.03f, 0.015f ) );
				redWater.Set( "Opacity", 0.72f );
				redWater.Set( "g_fRoughness", 0.04f );
				redWater.Set( "DetailScale", 240f );
				redWater.Set( "DetailStrength", 0.35f );
				return redWater;
			}
		}
		return Material.Load( "materials/water/clear.water.vmat" ) ?? Material.Load( "materials/water/blue.water.vmat" );
	}

	private static void AttachNativeWaterSurface( GameObject target, ModelRenderer renderer, float surfaceHeight, float clipHeight )
	{
		target.Tags.Add( "r2_water" );
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		var surface = target.AddComponent<R2.RespawnWaterSurface>( false );
		surface.Renderer = renderer;
		surface.SurfaceHeight = surfaceHeight;
		surface.ClipHeight = clipHeight;
		surface.Enabled = true;
	}
}