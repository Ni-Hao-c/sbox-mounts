using System;
using System.Collections.Generic;
using NumericsVector3 = System.Numerics.Vector3;
using Titanfall2;

/// <summary>
/// Packs retail Titanfall 2 light-probe bricks into s&amp;box native <see cref="LightProbeVolume"/>
/// volume textures so dynamic actors, weapons, and physics props receive zero-C#-overhead GPU lighting.
/// </summary>
internal static class Titanfall2NativeLightProbeBaker
{
	internal const int BrickSize = 2048;
	internal const int CellsPerAxis = 8;
	internal const int ProbesPerBrick = CellsPerAxis * CellsPerAxis * CellsPerAxis;
	const int MaxAtlasDepth = 2048;
	const int PointLightType = 1;
	const int SpotLightType = 2;
	const uint WindowedFalloffFlag = 0x20;

	// Source ambient cube order: +X, -X, +Y, -Y, +Z, -Z.
	static readonly NumericsVector3[] CubeAxes =
	[
		new( 1, 0, 0 ), new( -1, 0, 0 ),
		new( 0, 1, 0 ), new( 0, -1, 0 ),
		new( 0, 0, 1 ), new( 0, 0, -1 )
	];

	// s&box LightProbeVolume expects Hammer face ordering (+X, +Y, +Z, -X, -Y, -Z).
	static readonly int[] HammerSides = [0, 2, 4, 1, 3, 5];

	internal readonly record struct BrickCoord( int X, int Y, int Z );

	internal static BrickCoord[] CollectBricks( ReadOnlySpan<NumericsVector3> origins, NumericsVector3 worldMins, NumericsVector3 worldMaxs )
	{
		var hasWorldBounds = worldMaxs.X > worldMins.X && worldMaxs.Y > worldMins.Y && worldMaxs.Z > worldMins.Z;
		const float Margin = 256f;
		var bricks = new HashSet<BrickCoord>();
		for ( var i = 0; i < origins.Length; i++ )
		{
			var p = origins[i];
			if ( !float.IsFinite( p.X ) || !float.IsFinite( p.Y ) || !float.IsFinite( p.Z ) ) continue;
			if ( hasWorldBounds && (p.X < worldMins.X - Margin || p.X > worldMaxs.X + Margin
				|| p.Y < worldMins.Y - Margin || p.Y > worldMaxs.Y + Margin
				|| p.Z < worldMins.Z - Margin || p.Z > worldMaxs.Z + Margin) )
				continue;

			bricks.Add( new BrickCoord(
				(int)MathF.Floor( p.X / BrickSize ),
				(int)MathF.Floor( p.Y / BrickSize ),
				(int)MathF.Floor( p.Z / BrickSize ) ) );
		}
		return bricks.ToArray();
	}

	internal static void EvaluateProbeCube( Titanfall2LightProbe probe, NumericsVector3 position,
		NumericsVector3 skyColor, IReadOnlyList<Titanfall2WorldLight> worldLights, Span<NumericsVector3> cube )
	{
		cube.Clear();
		if ( probe is null ) return;

		var skyDirection = new NumericsVector3(
			probe.SkyDirectionSunVisibility.X,
			probe.SkyDirectionSunVisibility.Y,
			probe.SkyDirectionSunVisibility.Z );
		for ( var face = 0; face < 6; face++ )
		{
			var normal = CubeAxes[face];
			var bounce = probe.Evaluate( normal );
			var sky = skyColor * SkyVisibility( normal, skyDirection );
			cube[face] = bounce + sky;
		}

		if ( worldLights is null || worldLights.Count == 0 ) return;
		ReadOnlySpan<ushort> indices = [probe.LightIndex0, probe.LightIndex1, probe.LightIndex2, probe.LightIndex3];
		var packedWeights = probe.PackedLightWeights;
		for ( var slot = 0; slot < 4; slot++ )
		{
			var weightByte = (byte)((packedWeights >> (slot * 8)) & 0xFF);
			if ( weightByte == 0 ) continue;
			var lightIndex = indices[slot];
			if ( lightIndex >= worldLights.Count ) continue;
			var light = worldLights[lightIndex];
			if ( light.Type is not (PointLightType or SpotLightType) ) continue;

			var color = EvaluateLight( light, position, out var direction ) * (weightByte / 255f);
			if ( color.LengthSquared() <= 0f ) continue;
			for ( var face = 0; face < 6; face++ )
			{
				var ndotl = MathF.Max( 0f, NumericsVector3.Dot( CubeAxes[face], direction ) );
				if ( ndotl > 0f ) cube[face] += color * ndotl;
			}
		}
	}

	internal static void PackBrick( Titanfall2LightProbeLookup lookup, BrickCoord brick,
		NumericsVector3 skyColor, IReadOnlyList<Titanfall2WorldLight> worldLights,
		Span<byte> ambient, Span<byte> indices, Span<byte> scalars )
	{
		indices.Fill( 255 );
		scalars.Clear();

		var mins = new NumericsVector3( brick.X * BrickSize, brick.Y * BrickSize, brick.Z * BrickSize );
		var step = BrickSize / (float)CellsPerAxis;
		Span<NumericsVector3> cube = stackalloc NumericsVector3[6];

		for ( var z = 0; z < CellsPerAxis; z++ )
		{
			for ( var y = 0; y < CellsPerAxis; y++ )
			{
				for ( var x = 0; x < CellsPerAxis; x++ )
				{
					var probeIndex = x + CellsPerAxis * (y + CellsPerAxis * z);
					var position = new NumericsVector3(
						mins.X + (x + 0.5f) * step,
						mins.Y + (y + 0.5f) * step,
						mins.Z + (z + 0.5f) * step );
					var probe = lookup.Find( position );
					EvaluateProbeCube( probe, position, skyColor, worldLights, cube );

					for ( var layer = 0; layer < 6; layer++ )
					{
						var faceColor = cube[HammerSides[layer]];
						var offset = (layer * ProbesPerBrick + probeIndex) * 8;
						WriteHalf( ambient, offset, faceColor.X );
						WriteHalf( ambient, offset + 2, faceColor.Y );
						WriteHalf( ambient, offset + 4, faceColor.Z );
						WriteHalf( ambient, offset + 6, 1f );
					}

					// Directional sun is indexed light 0; sun visibility > 0 opens the cascade gate.
					var sunVisible = probe is null || probe.SkyDirectionSunVisibility.W > 0f;
					indices[probeIndex * 4] = 0;
					WriteHalf( scalars, probeIndex * 8, sunVisible ? 1f : 0f );
				}
			}
		}
	}

	internal static int MaxBricksPerAtlas => MaxAtlasDepth / (CellsPerAxis * 6);

	static float SkyVisibility( NumericsVector3 normal, NumericsVector3 direction )
	{
		var strength2 = direction.LengthSquared();
		if ( strength2 <= 1e-6f ) return 0f;
		var facing = NumericsVector3.Dot( normal, direction );
		return Math.Clamp( (MathF.Max( strength2, facing ) + facing) * MathF.Sqrt( strength2 ) * 0.5f, 0f, 1f );
	}

	static NumericsVector3 EvaluateLight( Titanfall2WorldLight light, NumericsVector3 position, out NumericsVector3 direction )
	{
		var toLight = light.Origin - position;
		var distance2 = toLight.LengthSquared();
		var radius = light.Radius;
		if ( radius <= 0f || distance2 >= radius * radius || distance2 <= 1e-6f || !float.IsFinite( distance2 ) )
		{
			direction = NumericsVector3.UnitZ;
			return NumericsVector3.Zero;
		}
		var distance = MathF.Sqrt( distance2 );
		direction = toLight / distance;

		float falloff;
		if ( (light.Flags & WindowedFalloffFlag) != 0 )
		{
			var normalized2 = distance2 / (radius * radius);
			var window = MathF.Max( 1f - normalized2 * normalized2, 0f );
			falloff = window * window / (distance2 + 1f);
		}
		else
		{
			// Retail polynomial coefficients already encode the falloff curve (not reciprocal Source 1 terms).
			var clampedDistance = MathF.Sqrt( MathF.Max( distance2, 1f ) );
			falloff = MathF.Max( 0f, 1f + light.LinearAttenuation * clampedDistance + light.QuadraticAttenuation * clampedDistance * clampedDistance );
		}

		if ( light.Type == SpotLightType )
		{
			var span = MathF.Max( light.InnerConeCosine - light.OuterConeCosine, 1e-4f );
			var cosAngle = NumericsVector3.Dot( -light.Direction, direction );
			var cone = Math.Clamp( (cosAngle - light.OuterConeCosine) / span, 0f, 1f );
			var exp = Math.Clamp( light.ConeExponent - 1f, 0f, 1f );
			falloff *= cone + (cone * cone - cone) * exp;
		}

		return light.Intensity * MathF.Max( falloff, 0f );
	}

	static void WriteHalf( Span<byte> destination, int offset, float value )
	{
		var clamped = float.IsFinite( value ) ? Math.Clamp( value, 0f, 65504f ) : 0f;
		BitConverter.TryWriteBytes( destination.Slice( offset, 2 ), (Half)clamped );
	}
}

partial class MapLoader
{
	void BuildNativeLightProbeVolumes( Titanfall2BspReader.ParsedBsp parsed, Color skyColor )
	{
		if ( Application.IsDedicatedServer || Application.IsHeadless ) return;
		if ( parsed.LightProbes is not { ReferenceCount: > 0 } lookup ) return;

		var origins = lookup.GetReferenceOrigins();
		var bricks = Titanfall2NativeLightProbeBaker.CollectBricks( origins, parsed.World.Mins, parsed.World.Maxs );
		if ( bricks.Length == 0 ) return;

		var root = new GameObject( false, "titanfall2_light_probe_volumes" );
		var sky = new NumericsVector3( MathF.Max( 0f, skyColor.r ), MathF.Max( 0f, skyColor.g ), MathF.Max( 0f, skyColor.b ) );
		var maxBatch = Math.Max( 1, Titanfall2NativeLightProbeBaker.MaxBricksPerAtlas );
		const int cells = Titanfall2NativeLightProbeBaker.CellsPerAxis;
		const int probesPerBrick = Titanfall2NativeLightProbeBaker.ProbesPerBrick;
		const float halfBrick = Titanfall2NativeLightProbeBaker.BrickSize * 0.5f;

		var atlasIndex = 0;
		for ( var batchStart = 0; batchStart < bricks.Length; batchStart += maxBatch )
		{
			var batchCount = Math.Min( maxBatch, bricks.Length - batchStart );
			var totalDepth = batchCount * cells;
			var totalProbes = batchCount * probesPerBrick;
			var ambient = new byte[totalProbes * 48];
			var indices = new byte[totalProbes * 4];
			var scalars = new byte[totalProbes * 8];
			var volumes = new LightProbeVolume[batchCount];

			for ( var i = 0; i < batchCount; i++ )
			{
				var brick = bricks[batchStart + i];
				Titanfall2NativeLightProbeBaker.PackBrick(
					lookup,
					brick,
					sky,
					parsed.WorldLights,
					ambient.AsSpan( i * probesPerBrick * 48, probesPerBrick * 48 ),
					indices.AsSpan( i * probesPerBrick * 4, probesPerBrick * 4 ),
					scalars.AsSpan( i * probesPerBrick * 8, probesPerBrick * 8 ) );

				var center = new Vector3(
					brick.X * Titanfall2NativeLightProbeBaker.BrickSize + halfBrick,
					brick.Y * Titanfall2NativeLightProbeBaker.BrickSize + halfBrick,
					brick.Z * Titanfall2NativeLightProbeBaker.BrickSize + halfBrick );
				var go = new GameObject( false, $"light_probe_volume_{brick.X}_{brick.Y}_{brick.Z}" )
				{
					Parent = root,
					WorldPosition = center
				};
				var volume = go.AddComponent<LightProbeVolume>();
				volume.Bounds = new BBox( new Vector3( -halfBrick ), new Vector3( halfBrick ) );
				volumes[i] = volume;
			}

			var prefix = $"titanfall2/{Host.Ident}/{Path}/probes/atlas_{atlasIndex++}";
			var lightTexture = Texture.CreateVolume( cells, cells, totalDepth * 6, ImageFormat.RGBA16161616F )
				.WithName( prefix + "_ambient" ).WithStaticUsage().WithData( ambient ).Finish();
			var indexTexture = Texture.CreateVolume( cells, cells, totalDepth, ImageFormat.RGBA8888 )
				.WithName( prefix + "_indices" ).WithStaticUsage().WithData( indices ).Finish();
			var scalarTexture = Texture.CreateVolume( cells, cells, totalDepth, ImageFormat.RGBA16161616F )
				.WithName( prefix + "_scalars" ).WithStaticUsage().WithData( scalars ).Finish();

			for ( var i = 0; i < batchCount; i++ )
			{
				var volume = volumes[i];
				volume.Texture = lightTexture;
				volume.IndicesTexture = indexTexture;
				volume.ScalarsTexture = scalarTexture;
				volume.AtlasZOffset = (float)(i * cells) / totalDepth;
				volume.AtlasZScale = (float)cells / totalDepth;
				volume.GameObject.Enabled = true;
			}
		}

		root.Enabled = true;
		Log.Info( $"Titanfall 2 native light probe volumes: {bricks.Length} brick(s) across {atlasIndex} volume atlas(es) ({Path})." );
	}
}
