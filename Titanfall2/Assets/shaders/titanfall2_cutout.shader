// T2_MATERIAL_DECLARATIONS: ordinary and GPU-table paths share the same shading functions.
// HEADER: Description = "Titanfall 2 alpha-tested PBR shader";

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );

#include "sbox/common_features.slangh"
Feature( F_T2_PROP_AGGREGATE, 0..1, "Static prop aggregate material and probe table" );
Feature( F_T2_FAST_NORMAL, 0..1, "Equivalent tangent-frame normalization" );

StaticCombo( S_T2_PROP_AGGREGATE, F_T2_PROP_AGGREGATE, Sys( ALL ) );
#define D_T2_MATERIAL_TABLE S_T2_PROP_AGGREGATE
#if S_T2_PROP_AGGREGATE
#define T2_MATERIAL_BUFFER_PROP 1
#endif
#define S_TRANSLUCENT 0
#define S_ALPHA_TEST 1
#define S_RENDER_BACKFACES 1

#include "sbox/shared.slangh"
#include "sbox/procedural.slangh"

#define CUSTOM_MATERIAL_INPUTS

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
	float4 vColor : COLOR0 < Semantic( Color ); >;
	uint nT2InstanceIndex : SV_InstanceID;
#if S_T2_PROP_AGGREGATE
	float2 vT2PropIds : TEXCOORD9;
#endif
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float4 vProbeTint : COLOR1;
	nointerpolation uint nT2ProbeInstance : TEXCOORD12;
	nointerpolation uint nT2MaterialId : TEXCOORD13;
};

struct GpuDrivenCutoutDepthInput
{
	float4 vPositionPs : SV_Position;
	float2 vTexCoord : TEXCOORD0;
	float flVertexAlpha : TEXCOORD1;
	nointerpolation uint nT2MaterialId : TEXCOORD2;
	nointerpolation uint2 vIds : BOREALIS_VERTEX;
};

#if ( PROGRAM == VFX_PROGRAM_VS )
	#include "sbox/vertex.slangh"

	// Borealis leaves $Globals unbound on GPU-driven PassModules, so only depth/shadow/ID alpha-clip
	// runs GPU-driven (using T2PropMaterials alone); Forward stays classic so $Globals binds.
	GpuDrivenVariant( S_MODE_DEPTH && S_T2_PROP_AGGREGATE && !D_CS_VERTEX_ANIMATION && !D_BAKED_LIGHTING_FROM_LIGHTMAP );

	PixelInput CutoutVertex( VertexInput v )
	{
		PixelInput i = ProcessVertex( v );
		i.vVertexColor *= float4( SrgbGammaToLinear( v.vColor.rgb ), v.vColor.a );
#if S_T2_PROP_AGGREGATE
		i.vProbeTint = float4( 1, 1, 1, 1 );
		i.nT2MaterialId = (uint)(v.vT2PropIds.x + 0.5);
		i.nT2ProbeInstance = (uint)(v.vT2PropIds.y + 0.5);
#else
		i.vProbeTint = GetExtraPerInstanceShaderData( v.nInstanceTransformID ).vTint;
		i.nT2ProbeInstance = v.nT2InstanceIndex;
		i.nT2MaterialId = 0;
#endif
		return FinalizeVertex( i );
	}

#if ( BOREALIS_GPU_DRIVEN )
	#include "titanfall2_gpu_driven.hlsl"

	[shader( "vertex" )] GpuDrivenCutoutDepthInput MainVs( uint nVertex : SV_VulkanVertexID, uint nInstance : SV_VulkanInstanceID )
	{
		uint2 vInstance = BorealisGpuDrivenInstance( nInstance );
		uint4 vDraw = BorealisGpuDrivenDraw( vInstance.y );
		float4 vColor = asfloat( BorealisGpuDrivenFetch( vDraw.x, T2_SEMANTIC_COLOR0, nVertex, true ) );
		float2 vPropIds = asfloat( BorealisGpuDrivenFetch( vDraw.x, T2_SEMANTIC_TEXCOORD9, nVertex, true ).xy );
		ExtraShaderData_t extra = GetExtraPerInstanceShaderData( vInstance.x );

		GpuDrivenCutoutDepthInput o;
		o.vPositionPs = T2FetchDepthPositionPs( vDraw.x, nVertex, vInstance.x );
		o.vTexCoord = asfloat( BorealisGpuDrivenFetch( vDraw.x, T2_SEMANTIC_TEXCOORD0, nVertex, true ).xy );
		o.flVertexAlpha = extra.vTint.a * vColor.a;
		o.nT2MaterialId = (uint)(vPropIds.x + 0.5);
		o.vIds = BorealisGpuDrivenIds( nInstance, nVertex );
		return o;
	}
#else
	[shader( "vertex" )] PixelInput MainVs( VertexInput v ) { return CutoutVertex( v ); }
#endif
#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
	StaticCombo( S_T2_FAST_NORMAL, F_T2_FAST_NORMAL, Sys( ALL ) );
	DynamicCombo( D_T2_SIMPLE_SURFACE, 0..1, Sys( ALL ) );
	#include "sbox/pixel.slangh"
	#include "titanfall2_gpu_material_table.hlsl"

	GpuDrivenVariant( S_MODE_DEPTH && S_T2_PROP_AGGREGATE );

	CreateInputTexture2D( Albedo, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1.00, 1.00, 1.00, 1.00 ) );
	CreateInputTexture2D( Normal, Linear, 8, "None", "_normal", ",0/,0/0", Default4( 0.50, 0.50, 1.00, 1.00 ) );
	CreateInputTexture2D( Gloss, Linear, 8, "None", "_gloss", ",0/,0/0", Default4( 0.00, 0.00, 0.00, 1.00 ) );
	CreateInputTexture2D( Specular, Linear, 8, "None", "_specular", ",0/,0/0", Default4( 0.00, 0.00, 0.00, 1.00 ) );
	CreateInputTexture2D( AO, Linear, 8, "None", "_ao", ",0/,0/0", Default4( 1.00, 1.00, 1.00, 1.00 ) );
	CreateInputTexture2D( Opacity, Linear, 8, "None", "_opacity", ",0/,0/0", Default4( 1.00, 1.00, 1.00, 1.00 ) );
	CreateInputTexture2D( Emissive, Srgb, 8, "None", "_emissive", ",0/,0/0", Default4( 0.00, 0.00, 0.00, 1.00 ) );

#if !D_T2_MATERIAL_TABLE
Texture2D g_tAlbedo < Channel( RGBA, Box( Albedo ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
#endif

#if !D_T2_MATERIAL_TABLE
Texture2D g_tNormal < Channel( RGBA, Box( Normal ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
#endif

#if !D_T2_MATERIAL_TABLE
Texture2D g_tGloss < Channel( RGBA, Box( Gloss ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
#endif

#if !D_T2_MATERIAL_TABLE
Texture2D g_tSpecular < Channel( RGBA, Box( Specular ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
#endif

#if !D_T2_MATERIAL_TABLE
Texture2D g_tAO < Channel( RGBA, Box( AO ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
#endif

#if !D_T2_MATERIAL_TABLE
Texture2D g_tOpacity < Channel( RGBA, Box( Opacity ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
#endif

#if !D_T2_MATERIAL_TABLE
Texture2D g_tEmissive < Channel( RGBA, Box( Emissive ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
#endif
	// Optional Titanfall 2 MATL layers. Kept inline because mount shader include roots are isolated.
	CreateInputTexture2D( Detail, Linear, 8, "None", "_detail", ",0/,0/0", Default4( 0.50, 0.50, 0.50, 1.00 ) );
	CreateInputTexture2D( Distortion, Linear, 8, "None", "_distortion", ",0/,0/0", Default4( 0.50, 0.50, 0.00, 1.00 ) );

#if !D_T2_MATERIAL_TABLE
Texture2D g_tDetail < Channel( RGBA, Box( Detail ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
#endif

#if !D_T2_MATERIAL_TABLE
Texture2D g_tDistortion < Channel( RGBA, Box( Distortion ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
#endif
	CreateInputTextureCube( Environment, Srgb, 8, "None", "_cube", "Reflection", Default4( 0, 0, 0, 1 ) );
	CreateTextureCube( g_tEnvironment ) < Channel( RGBA, Box( Environment ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;

#if !D_T2_MATERIAL_TABLE
float g_flT2GlossScale < Default( 1.0 ); >;
#endif

#if !D_T2_MATERIAL_TABLE
float4 g_vT2SpecularTint < Default4( 1.0, 1.0, 1.0, 1.0 ); >;
#endif

#if !D_T2_MATERIAL_TABLE
float g_flT2EmissiveStrength < Default( 1.0 ); >;
#endif

#if !D_T2_MATERIAL_TABLE
float g_flT2DetailBlend < Default( 0.0 ); >;
#endif

#if !D_T2_MATERIAL_TABLE
float4 g_vT2UvDistortion < Default4( 0.0, 0.0, 0.0, 0.0 ); >;
#endif

#if !D_T2_MATERIAL_TABLE
float g_flT2DistortionUvChannel < Default( -1.0 ); >;
#endif

#if !D_T2_MATERIAL_TABLE
float g_flT2HasEnvironment < Default( 0.0 ); >;
#endif

#if !D_T2_MATERIAL_TABLE
float g_flT2EnvironmentIntensity < Default( 1.0 ); >;
#endif

#if !D_T2_MATERIAL_TABLE
float g_flT2FresnelStrength < Default( 0.0 ); >;
#endif
	#include "titanfall2_optional_surface.hlsl"
	float T2Roughness( float gloss ) { return 1.0 - saturate( gloss * max( 0.0, g_flT2GlossScale ) ); }
	float T2Metalness( float3 specular ) { float3 tinted = specular * g_vT2SpecularTint.rgb; return saturate( max( tinted.r, max( tinted.g, tinted.b ) ) * g_vT2SpecularTint.a ); }
	float3 T2Environment( float3 worldPosition, float3 worldNormal, float roughness )
	{
		if ( g_flT2HasEnvironment < 0.5 ) return float3( 0.0, 0.0, 0.0 );
		float3 viewDirection = normalize( g_vCameraPositionWs - worldPosition );
		float3 reflectionDirection = reflect( -viewDirection, normalize( worldNormal ) );
		float fresnel = pow( 1.0 - saturate( dot( normalize( worldNormal ), viewDirection ) ), 5.0 );
		float strength = g_flT2EnvironmentIntensity * lerp( 0.04, 1.0, max( fresnel, saturate( g_flT2FresnelStrength ) ) );
		return g_tEnvironment.SampleLevel( g_sAniso, reflectionDirection, saturate( roughness ) * 5.0 ).rgb * strength;
	}

#if !D_T2_MATERIAL_TABLE
float4 g_vT2Uv1RotScale < Default4( 1.0, 0.0, 0.0, 1.0 ); >;
#endif

#if !D_T2_MATERIAL_TABLE
float4 g_vT2Uv1Translate < Default4( 0.0, 0.0, 0.0, 0.0 ); >;
#endif

#if !D_T2_MATERIAL_TABLE
float4 g_vT2AlbedoTint < Default4( 1.0, 1.0, 1.0, 1.0 ); >;
#endif

#if !D_T2_MATERIAL_TABLE
float4 g_vT2EmissiveTint < Default4( 1.0, 1.0, 1.0, 1.0 ); >;
#endif

#if !D_T2_MATERIAL_TABLE
float g_flT2MaterialOpacity < Default( 1.0 ); >;
#endif

#if !D_T2_MATERIAL_TABLE
float g_flT2AlphaTestReference < Default( 0.5 ); >;
#endif
	float2 T2Uv1( float2 uv )
	{
		float2 transformed = float2( dot( uv, g_vT2Uv1RotScale.xy ), dot( uv, g_vT2Uv1RotScale.zw ) );
		return transformed + g_vT2Uv1Translate.xy * lerp( 1.0, g_flTime, saturate( g_vT2Uv1Translate.z ) );
	}

#if !D_T2_MATERIAL_TABLE
float g_flUseVertexColor < Default( 0.0 ); >;
#endif

#if !D_T2_MATERIAL_TABLE
float g_flUseVertexAlpha < Default( 0.0 ); >;
#endif
	#define T2_HAS_PROBE_INDEX
	#include "titanfall2_surface.hlsl"

	// Retail Uvd1 programs (models/foliage/grass_*_animated) read uvDistortionTexture
	// through its own UV selector, usually UV2 scrolled by c_uv2Translate * c_gameTime,
	// and add ( rg * 2 - 1 ) * c_uvDistortionIntensity * ( uv1RotScaleX.x, uv1RotScaleY.y )
	// to UV1. That scrolling warp is the grass sway; the vertex program does not move.
	float2 T2DistortedUv( float2 rawUv )
	{
		float2 uv = T2Uv1( rawUv );
		#if D_T2_SIMPLE_SURFACE
			return uv;
		#else
		[branch] if ( all( g_vT2UvDistortion.xy == float2( 0, 0 ) ) ) return uv;
		if ( g_flT2DistortionUvChannel < -0.5 ) return T2ApplyDistortion( uv );
		float2 distortionUv = T2SurfaceUv( rawUv, uv, g_flT2DistortionUvChannel );
		float2 vector = Tex2DS( g_tDistortion, g_sAniso, distortionUv ).rg * 2.0 - 1.0;
		return uv + vector * g_vT2UvDistortion.xy * g_vT2Uv1RotScale.xw;
		#endif
	}

	Material BuildTitanfall2Material( PixelInput i, out float opacity, out float3 specularColor )
	{
		float2 uv = T2DistortedUv( i.vTextureCoords.xy );
		float4 albedo; float gloss; float3 specular; float3 surfaceNormal;
		T2ReadSurface( i, uv, albedo, gloss, specular, surfaceNormal );
		specularColor = specular * g_vT2SpecularTint.rgb;
		float2 rawUv = i.vTextureCoords.xy;
#if D_T2_MATERIAL_TABLE
		float ao = 1.0;
		[branch] if ( (g_nT2TextureMask & 4) != 0 )
			ao = Tex2DS( g_tAO, g_sAniso, T2SurfaceUv( rawUv, uv, g_vT2AuxUvChannels.z ) ).r;
		float opacityMap = 1.0;
		[branch] if ( (g_nT2TextureMask & 16) != 0 )
			opacityMap = Tex2DS( g_tOpacity, g_sAniso, T2SurfaceUv( rawUv, uv, g_vT2AuxUvChannels.x ) ).r;
#else
		float ao = Tex2DS( g_tAO, g_sAniso, T2SurfaceUv( rawUv, uv, g_vT2AuxUvChannels.z ) ).r;
		float opacityMap = Tex2DS( g_tOpacity, g_sAniso, T2SurfaceUv( rawUv, uv, g_vT2AuxUvChannels.x ) ).r;
#endif
		float3 emissive = T2ReadEmissive( rawUv, uv );
		float3 vertexTint = lerp( float3( 1, 1, 1 ), i.vVertexColor.rgb, saturate( g_flUseVertexColor ) );
		float vertexAlpha = lerp( 1.0, i.vVertexColor.a, saturate( g_flUseVertexAlpha ) );
		opacity = albedo.a * opacityMap * vertexAlpha * g_flT2MaterialOpacity;

		Material m = Material::Init();
		m.Albedo = T2ApplyDetail( albedo.rgb, uv, g_flT2SpecularWorkflow ) * g_vT2AlbedoTint.rgb * vertexTint * i.vProbeTint.rgb;
		m.Normal = surfaceNormal;
		m.Roughness = T2Roughness( gloss );
		m.Metalness = T2Metalness( specular );
		m.AmbientOcclusion = ao;
		m.TintMask = 1.0;
		m.Opacity = opacity;
		m.Emission = emissive * g_vT2EmissiveTint.rgb * vertexTint * g_flT2EmissiveStrength * i.vProbeTint.rgb;
		m.Emission += T2Environment( i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz, m.Normal, m.Roughness );
		m.Transmission = 0.0;
		m.TextureCoords = uv;
		return m;
	}

	float4 CutoutPixel( PixelInput i )
	{
#if D_T2_MATERIAL_TABLE
		g_nT2GpuMaterialId = i.nT2MaterialId;
#endif
		if ( DepthNormals::WantsDepthNormals() )
		{
			float2 rawUv = i.vTextureCoords.xy;
			float2 uv = T2DistortedUv( rawUv );
			float gloss;
			float3 normal;
			// Keep derivatives before clip, including along cutout edges.
			T2ReadDepthSurface( i, uv, gloss, normal );
			float alpha = Tex2DS( g_tAlbedo, g_sAniso, T2SurfaceUv( rawUv, uv, g_vT2SurfaceUvChannels.x ) ).a;
#if D_T2_MATERIAL_TABLE
			float opacity = 1.0;
			[branch] if ( (g_nT2TextureMask & 16) != 0 )
				opacity = Tex2DS( g_tOpacity, g_sAniso, T2SurfaceUv( rawUv, uv, g_vT2AuxUvChannels.x ) ).r;
#else
			float opacity = Tex2DS( g_tOpacity, g_sAniso, T2SurfaceUv( rawUv, uv, g_vT2AuxUvChannels.x ) ).r;
#endif
			float vertexAlpha = lerp( 1.0, i.vVertexColor.a, saturate( g_flUseVertexAlpha ) );
			clip( alpha * opacity * vertexAlpha * g_flT2MaterialOpacity - g_flT2AlphaTestReference );
			Material depth = Material::Init();
			depth.Normal = normal;
			depth.Roughness = T2Roughness( gloss );
			depth.Opacity = 1.0;
			depth.TextureCoords = uv;
			return T2DepthNormals( i, depth );
		}
		float opacity;
		float3 specularColor;
		Material m = BuildTitanfall2Material( i, opacity, specularColor );
		clip( opacity - g_flT2AlphaTestReference );
		m.Opacity = 1.0;
		return T2ShadeSurface( i, m, specularColor );
	}

#if ( BOREALIS_GPU_DRIVEN )
	struct GpuDrivenCutoutDepthTargets
	{
		float4 vColor : SV_Target0;
		uint2 vId : SV_Target1;
	};

	[shader( "pixel" )] GpuDrivenCutoutDepthTargets MainPs( GpuDrivenCutoutDepthInput i )
	{
		g_nT2GpuMaterialId = i.nT2MaterialId;
		float2 rawUv = i.vTexCoord;
		float2 uv = T2DistortedUv( rawUv );
		float alpha = Tex2DS( g_tAlbedo, g_sAniso, T2SurfaceUv( rawUv, uv, g_vT2SurfaceUvChannels.x ) ).a;
		float opacity = 1.0;
		[branch] if ( (g_nT2TextureMask & 16) != 0 )
			opacity = Tex2DS( g_tOpacity, g_sAniso, T2SurfaceUv( rawUv, uv, g_vT2AuxUvChannels.x ) ).r;
		float vertexAlpha = lerp( 1.0, i.flVertexAlpha, saturate( g_flUseVertexAlpha ) );
		clip( alpha * opacity * vertexAlpha * g_flT2MaterialOpacity - g_flT2AlphaTestReference );

		GpuDrivenCutoutDepthTargets o;
		o.vColor = float4( 0.5, 0.5, 1.0, 1.0 );
		o.vId = uint2( i.vIds.x + 1, i.vIds.y );
		return o;
	}
#else
	[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0 { return CutoutPixel( i ); }
#endif
#endif // PS
