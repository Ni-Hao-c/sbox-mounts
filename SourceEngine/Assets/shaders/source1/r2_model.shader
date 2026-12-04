// HEADER: Description = "Titanfall 2 (RTech) material: Specular-Gloss PBR, Detail/Layered, baked lightmap & real-time lights";

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
#include "sbox/common_features.slangh"
Feature( F_ALPHA_TEST, 0..1, "Rendering" );
Feature( F_TRANSLUCENT, 0..1, "Rendering" );
Feature( F_R2_ALPHA_BLEND, 0..1, "Rendering" );
Feature( F_NO_DEPTH_TEST, 0..1, "Rendering" );
Feature( F_R2_DECAL, 0..1, "Rendering" );

FeatureRule( Allow1( F_ALPHA_TEST, F_TRANSLUCENT ), "Alpha test and translucent are mutually exclusive" );
FeatureRule( Requires1( F_ADDITIVE_BLEND, F_TRANSLUCENT ), "Additive requires translucent" );
FeatureRule( Requires1( F_R2_ALPHA_BLEND, F_TRANSLUCENT ), "Alpha blend requires translucent" );
FeatureRule( Allow1( F_ADDITIVE_BLEND, F_R2_ALPHA_BLEND ), "Additive and straight alpha blend are mutually exclusive" );
FeatureRule( Requires1( F_NO_DEPTH_TEST, F_TRANSLUCENT ), "No-depth-test overlays require translucent" );
FeatureRule( Allow1( F_NO_DEPTH_TEST, F_ADDITIVE_BLEND ), "No-depth-test overlays use premultiplied blend" );
FeatureRule( Allow1( F_NO_DEPTH_TEST, F_R2_ALPHA_BLEND ), "No-depth-test overlays use premultiplied blend" );

#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
	float4 vColor : COLOR0 < Semantic( Color ); >;
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float2 vR2LightmapUv : TEXCOORD16;
	float4 vR2VertexColor : TEXCOORD17;
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput o = ProcessVertex( v );
	o.vR2VertexColor = float4( SrgbGammaToLinear( v.vColor.rgb ), v.vColor.a );
	o.vR2LightmapUv = v.vTexCoord2;
	return FinalizeVertex( o );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
StaticCombo( S_RENDER_BACKFACES, F_RENDER_BACKFACES, Sys( ALL ) );
StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
StaticCombo( S_ADDITIVE_BLEND, F_ADDITIVE_BLEND, Sys( ALL ) );
StaticCombo( S_R2_ALPHA_BLEND, F_R2_ALPHA_BLEND, Sys( ALL ) );
StaticCombo( S_NO_DEPTH_TEST, F_NO_DEPTH_TEST, Sys( ALL ) );

DynamicComboRule( Allow1( S_ALPHA_TEST, S_TRANSLUCENT ) );
DynamicComboRule( Requires1( S_ADDITIVE_BLEND, S_TRANSLUCENT ) );
DynamicComboRule( Requires1( S_R2_ALPHA_BLEND, S_TRANSLUCENT ) );
DynamicComboRule( Allow1( S_ADDITIVE_BLEND, S_R2_ALPHA_BLEND ) );
DynamicComboRule( Requires1( S_NO_DEPTH_TEST, S_TRANSLUCENT ) );
DynamicComboRule( Allow1( S_NO_DEPTH_TEST, S_ADDITIVE_BLEND ) );
DynamicComboRule( Allow1( S_NO_DEPTH_TEST, S_R2_ALPHA_BLEND ) );

#define BLEND_MODE_ALREADY_SET
#if S_NO_DEPTH_TEST
	#define DEPTH_STATE_ALREADY_SET
#endif
#include "sbox/pixel.slangh"

BoolAttribute( renderbackfaces, F_RENDER_BACKFACES != 0 );
RenderState( DepthBias, F_R2_DECAL ? 250 : 0 );
RenderState( SlopeScaleDepthBias, F_R2_DECAL ? 0.5 : 0 );
RenderState( DepthBiasClamp, F_R2_DECAL ? 0.0005 : 0 );

#if S_MODE_DEPTH
	RenderState( BlendEnable, false );
#elif S_ADDITIVE_BLEND
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, ONE );
	RenderState( DstBlend, ONE );
	RenderState( DepthWriteEnable, false );
#elif S_R2_ALPHA_BLEND
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, SRC_ALPHA );
	RenderState( DstBlend, INV_SRC_ALPHA );
	RenderState( DepthWriteEnable, false );
#elif S_TRANSLUCENT
	// Premultiplied, as Respawn's translucent materials blend (ONE, INV_SRC_ALPHA).
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, ONE );
	RenderState( DstBlend, INV_SRC_ALPHA );
	RenderState( DepthWriteEnable, false );
#endif

#if S_ALPHA_TEST && !S_TRANSLUCENT
	RenderState( AlphaToCoverageEnable, true );
#endif

// Drawn over whatever is in front, as the guns' RUI screens are (see AmmoCounter).
#if S_NO_DEPTH_TEST
	RenderState( DepthEnable, false );
	RenderState( DepthWriteEnable, false );
#endif

SamplerState g_sSampler < Filter( Anisotropic ); AddressU( WRAP ); AddressV( WRAP ); >;

CreateInputTexture2D( Color, Srgb, 8, "None", "_col", ",0/,0/0", Default4( 1.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

// BC5 tangent-space normal: X in red, Y in green (DirectX convention, or tangent slopes for uber shaders)
CreateInputTexture2D( Normal, Linear, 8, "None", "_nml", ",0/,0/0", Default4( 0.5, 0.5, 1.0, 1.0 ) );
Texture2D g_tNormal < Channel( RGBA, Box( Normal ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( Gloss, Linear, 8, "None", "_gls", ",0/,0/0", Default4( 0.3, 0.3, 0.3, 1.0 ) );
Texture2D g_tGloss < Channel( RGBA, Box( Gloss ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( Specular, Srgb, 8, "None", "_spc", ",0/,0/0", Default4( 0.04, 0.04, 0.04, 1.0 ) );
Texture2D g_tSpecular < Channel( RGBA, Box( Specular ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

CreateInputTexture2D( Occlusion, Linear, 8, "None", "_ao", ",0/,0/0", Default4( 1.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tOcclusion < Channel( RGBA, Box( Occlusion ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( Cavity, Linear, 8, "None", "_cav", ",0/,0/0", Default4( 1.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tCavity < Channel( RGBA, Box( Cavity ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( Emissive, Srgb, 8, "None", "_ilm", ",0/,0/0", Default4( 0.0, 0.0, 0.0, 1.0 ) );
Texture2D g_tEmissive < Channel( RGBA, Box( Emissive ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

CreateInputTexture2D( Opacity, Linear, 8, "None", "_opa", ",0/,0/0", Default4( 1.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tOpacity < Channel( RGBA, Box( Opacity ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( Detail, Linear, 8, "None", "_det", ",0/,0/0", Default4( 0.5, 0.5, 0.5, 1.0 ) );
Texture2D g_tDetail < Channel( RGBA, Box( Detail ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( DetailNormal, Linear, 8, "None", "_dtn", ",0/,0/0", Default4( 0.5, 0.5, 1.0, 1.0 ) );
Texture2D g_tDetailNormal < Channel( RGBA, Box( DetailNormal ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( Color2, Srgb, 8, "None", "_col2", ",0/,0/0", Default4( 1.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tColor2 < Channel( RGBA, Box( Color2 ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

CreateInputTexture2D( Normal2, Linear, 8, "None", "_nml2", ",0/,0/0", Default4( 0.5, 0.5, 1.0, 1.0 ) );
Texture2D g_tNormal2 < Channel( RGBA, Box( Normal2 ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( Gloss2, Linear, 8, "None", "_gls2", ",0/,0/0", Default4( 0.3, 0.3, 0.3, 1.0 ) );
Texture2D g_tGloss2 < Channel( RGBA, Box( Gloss2 ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( Specular2, Srgb, 8, "None", "_spc2", ",0/,0/0", Default4( 0.04, 0.04, 0.04, 1.0 ) );
Texture2D g_tSpecular2 < Channel( RGBA, Box( Specular2 ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

CreateInputTexture2D( LayerBlend, Linear, 8, "None", "_msk", ",0/,0/0", Default4( 0.0, 0.0, 0.0, 1.0 ) );
Texture2D g_tLayerBlend < Channel( RGBA, Box( LayerBlend ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

// Baked sky lightmap (rBSP lump 0x62): colour with an RGBM-style scale in alpha, and a world-space dominant
// direction whose length is its strength. Decoded as the game's world shaders do.
SamplerState g_sLightmapSampler < Filter( Bilinear ); AddressU( CLAMP ); AddressV( CLAMP ); >;
CreateInputTexture2D( LightmapColor, Linear, 8, "None", "_lm", ",0/,0/0", Default4( 0.0, 0.0, 0.0, 0.0 ) );
Texture2D g_tLightmapColor < Channel( RGBA, Box( LightmapColor ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
CreateInputTexture2D( LightmapDirection, Linear, 8, "None", "_lmd", ",0/,0/0", Default4( 0.5, 0.5, 0.5, 0.0 ) );
Texture2D g_tLightmapDirection < Channel( RGBA, Box( LightmapDirection ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
float3 g_vSkyLightColor < Default3( 0.0, 0.0, 0.0 ); >;
float g_flLightmapScale < Default( 1.0 ); Range( 0.0, 16.0 ); >;

// Real-time lights baked into the lightmap (rBSP lumps 0x69, 0x7A, 0x36): each texel lists up to four world lights
// with their baked visibility, lit per pixel as the game's world shaders light their HardwareLight records. The sun
// stays s&box's shadowed directional light, as it is the game's shadow-mapped sun.
Texture2D g_tR2RealTimeLightIds < Attribute( "R2RealTimeLightIds" ); SrgbRead( false ); >;
Texture2D g_tR2RealTimeLightVisibility < Attribute( "R2RealTimeLightVisibility" ); SrgbRead( false ); >;
Texture2D g_tR2WorldLights < Attribute( "R2WorldLights" ); SrgbRead( false ); >;

float g_flUseColorAlpha < Default( 0.0 ); Range( 0.0, 1.0 ); >;

// Surface & shading flags
float g_flR2Layered < Default( 0.0 ); >;
float g_flR2Lightmap < Default( 0.0 ); >;
float g_flR2SpecularWorkflow < Default( 1.0 ); >;
float g_flR2NormalSlope < Default( 0.0 ); >;
float g_flR2NormalSlope2 < Default( 0.0 ); >;
float g_flR2DetailBlend < Default( 0.0 ); >;
float g_flR2DetailNormal < Default( 0.0 ); >;
float g_flR2DetailNormalSlope < Default( 0.0 ); >;
float g_flR2LayerBlendRamp < Default( 0.0 ); >;
float g_flR2HasVertexColor < Default( 0.0 ); >;
float g_flR2UseVertexColor < Default( 0.0 ); >;
float g_flR2UseVertexAlpha < Default( 0.0 ); >;

// The material's CBufUberStatic, used as its shader set's features say (RespawnAssets.ApplyShaderFeatures).
float g_flR2Unlit < Default( 0.0 ); >;
float g_flR2Hidden < Default( 0.0 ); >;                            // atmosphere effect cards, left out (RespawnAssets.IsEffectCard)
float4 g_vR2AlbedoTint < Default4( 1.0, 1.0, 1.0, 1.0 ); >;        // c_albedoTint, c_opacity
float4 g_vR2EmissiveTint < Default4( 1.0, 1.0, 1.0, 1.0 ); >;      // c_emissiveTint, c_useAlphaModulateEmissive
float4 g_vR2AlphaEdgeFade < Default4( 0.0, 1.0, 1.0, 0.0 ); >;     // exponent, inner, outer, enabled
float3 g_vR2AlphaDistanceFade < Default3( 0.0, 1.0, 0.0 ); >;      // scale, bias, enabled
float4 g_vR2UvRotScale < Default4( 1.0, 0.0, 0.0, 1.0 ); >;        // c_uv1RotScaleX, c_uv1RotScaleY
float3 g_vR2UvTranslate < Default3( 0.0, 0.0, 0.0 ); >;            // c_uv1Translate, 1 when it's a scroll rate

float3 R2DecodeNormal( float2 rg, float slope )
{
	// Retail uber shaders decode BC5 RG as tangent slopes rather than unit-sphere XY.
	if ( slope > 0.5 )
		return float3( rg * 2.867661 - 1.439453, 1.0 );
	float2 xy = rg * 2.0 - 1.0;
	return float3( xy, sqrt( saturate( 1.0 - dot( xy, xy ) ) ) );
}

float R2FaceSign( PixelInput i )
{
	#if S_RENDER_BACKFACES
		return i.face ? 1.0 : -1.0;
	#else
		return 1.0;
	#endif
}

float3 R2DiffuseFresnel( CombinerInput combiner, float3 directionToLight )
{
	if ( g_flR2SpecularWorkflow < 0.5 )
		return float3( 1.0, 1.0, 1.0 );
	float3 view = CalculatePositionToCameraDirWs( combiner.vPositionWs );
	float3 sum = view + directionToLight;
	float3 halfDir = sum * rsqrt( max( dot( sum, sum ), 1e-6 ) );
	float edge = pow( 1.0 - saturate( dot( view, halfDir ) ), 5.0 );
	return ( 1.0 - combiner.vSpecularColor ) * ( 1.0 - edge );
}

void R2ComputeDirectLighting( inout LightingTerms_t lighting, CombinerInput combiner )
{
	lighting.vDiffuse = 0;
	lighting.vSpecular = 0;
	lighting.vTransmissive = 0;
	float3 receiverNormal = ShadowReceiverNormal( combiner );
	if ( g_DirectionalLightEnabled )
	{
		PrepareSunShadow( combiner, receiverNormal, false );
		ComputeDirectionalLight( combiner, receiverNormal, lighting.vDiffuse.rgb, lighting.vSpecular.rgb, lighting.vTransmissive.rgb );
		lighting.vDiffuse.rgb *= R2DiffuseFresnel( combiner, -g_DirectionalLightDirection.xyz );
	}
	ComputeExtraSuns( combiner, receiverNormal, false, lighting.vDiffuse.rgb, lighting.vSpecular.rgb, lighting.vTransmissive.rgb );
	if ( DirectionalLightDebug > 0 && g_DirectionalLightCascadeCount > 0 )
		lighting.vDiffuse.rgb += DirectionalLightShadow::GetDebugColor( combiner.vPositionWs );

	[branch]
	if ( NumDynamicLights == 0 )
		return;

	ClusterRange range = Cluster::Query( ClusterItemType_Light, combiner.vPositionSs );
	if ( !WaveActiveAnyTrue( range.Count > 0 ) )
		return;

	uint nFeatures = Cluster::WaveFeatures( range ) & ( LightModulators::Active() ? ClusterFeature_LightModulators : 0 );
	ClusterForEach( range )
	{
		BinnedLight data = DynamicLightConstantByIndex( range.Item );
		float3 diffuse = 0, specular = 0, transmissive = 0;
		ComputeDirectLightingForLight( combiner, receiverNormal, data, diffuse, specular, transmissive, false, nFeatures != 0 );
		float3 ray = data.GetPosition() - combiner.vPositionWs;
		float3 direction = data.Type == LightType::LightTypeDirectional
			? data.GetDirection()
			: ray * rsqrt( max( dot( ray, ray ), 1e-6 ) );
		lighting.vDiffuse.rgb += diffuse * R2DiffuseFresnel( combiner, direction );
		lighting.vSpecular.rgb += specular;
		lighting.vTransmissive.rgb += transmissive;
	}
}

// The game's sky term: a dominant sky direction whose length is how much sky is seen.
float SkyVisibility( float3 normal, float3 direction )
{
	float strength2 = dot( direction, direction );
	float facing = dot( normal, direction );
	return saturate( ( max( strength2, facing ) + facing ) * sqrt( strength2 ) * 0.5 );
}

// One world light reaching a point: diffuse + specular via engine BRDF terms, using Respawn's HardwareLight
// falloff window and spot cone.
void R2AddWorldLight( inout LightingTerms_t lighting, CombinerInput combiner, uint index, float visibility )
{
	if ( visibility <= 0.0 )
		return;
	float4 position = g_tR2WorldLights.Load( int3( 0, index, 0 ) );
	float4 color = g_tR2WorldLights.Load( int3( 1, index, 0 ) );
	uint kind = (uint)color.w;
	if ( kind & 4 )
		return;
	float4 spot = g_tR2WorldLights.Load( int3( 2, index, 0 ) );
	float4 attenuation = g_tR2WorldLights.Load( int3( 3, index, 0 ) );
	float3 toLight = position.xyz - combiner.vPositionWs;
	float distance2 = dot( toLight, toLight );
	float3 l = toLight * rsqrt( max( distance2, 1e-6 ) );
	float falloff;
	if ( kind & 1 )
	{
		float window = max( 1.0 - ( attenuation.w * distance2 ) * ( attenuation.w * distance2 ), 0.0 );
		falloff = window * window / ( distance2 + 1.0 );
	}
	else
	{
		float x2 = saturate( max( distance2 * position.w * position.w, attenuation.w ) );
		falloff = 1.0 + attenuation.y * sqrt( x2 ) + attenuation.z * x2;
	}
	if ( kind & 2 )
	{
		float cone = saturate( spot.w + dot( spot.xyz, l ) );
		falloff *= lerp( cone, cone * cone, attenuation.x );
	}
	float scale = max( falloff, 0.0 ) * saturate( visibility ) * g_flLightmapScale;
	if ( scale <= 0.0 )
		return;

	float3 view = CalculatePositionToCameraDirWs( combiner.vPositionWs );
	float3 diffuse = 0, specular = 0, transmissive = 0;
	ComputeDiffuseAndSpecularTerms( diffuse, specular, transmissive, true, true, false,
		combiner, l, view, ( 1.0 - combiner.vRoughness.xy ) * 0.8 + 0.6,
		ClampToPositive( dot( combiner.vNormalWs, l ) ) );
	float3 radiance = color.rgb * scale;
	lighting.vDiffuse.rgb += diffuse * radiance * R2DiffuseFresnel( combiner, l );
	lighting.vSpecular.rgb += specular * radiance;
}

// The world shader's real-time light loop over a texel's (up to) four lights, resolved to world light indices when the
// map loads (65535 for none), each scaled by its baked visibility.
void R2AddRealTimeLights( inout LightingTerms_t lighting, CombinerInput combiner, float2 lightmapUv )
{
	uint width, height;
	g_tR2RealTimeLightIds.GetDimensions( width, height );
	if ( width <= 1 )
		return; // a page without real-time lights keeps the default texture
	int2 texel = clamp( int2( lightmapUv * float2( width, height ) ), int2( 0, 0 ), int2( width, height ) - 1 );
	uint4 indices = (uint4)round( g_tR2RealTimeLightIds.Load( int3( texel, 0 ) ) * 65535.0 );
	float4 visibility = g_tR2RealTimeLightVisibility.SampleLevel( g_sLightmapSampler, lightmapUv, 0 );
	[unroll]
	for ( int slot = 0; slot < 4; slot++ )
	{
		if ( indices[slot] != 65535 )
			R2AddWorldLight( lighting, combiner, indices[slot], visibility[slot] );
	}
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	if ( g_flR2Hidden > 0.5 )
		discard;

	// The material's UV transform, scrolling with time for "Uv1at" shaders; the emissive texture keeps the mesh's UVs.
	float2 meshUv = i.vTextureCoords.xy;
	float2 uv = float2( dot( meshUv, g_vR2UvRotScale.xy ), dot( meshUv, g_vR2UvRotScale.zw ) )
		+ g_vR2UvTranslate.xy * ( g_vR2UvTranslate.z > 0.5 ? g_flTime : 1.0 );

	float4 color = Tex2DS( g_tColor, g_sSampler, uv );
	float3 normalTs = R2DecodeNormal( Tex2DS( g_tNormal, g_sSampler, uv ).rg, g_flR2NormalSlope );
	float gloss = Tex2DS( g_tGloss, g_sSampler, uv ).r;
	float layerWeight = 0.0;

	[branch] if ( g_flR2Layered > 0.5 )
	{
		float mask = Tex2DS( g_tLayerBlend, g_sSampler, meshUv ).r;
		float layerAlpha = g_flR2HasVertexColor > 0.5 ? i.vR2VertexColor.a : 0.0;
		layerWeight = saturate( ( g_flR2LayerBlendRamp + 1.0 ) * layerAlpha
			+ g_flR2LayerBlendRamp * ( mask - 1.0 ) );
		float3 normal2Ts = R2DecodeNormal( Tex2DS( g_tNormal2, g_sSampler, uv ).rg, g_flR2NormalSlope2 );
		normalTs = lerp( normalTs, normal2Ts, layerWeight );
		gloss = lerp( gloss, Tex2DS( g_tGloss2, g_sSampler, uv ).r, layerWeight );
	}

	[branch] if ( g_flR2DetailNormal > 0.5 )
	{
		float3 detailNormal = R2DecodeNormal( Tex2DS( g_tDetailNormal, g_sSampler, uv ).rg, g_flR2DetailNormalSlope );
		normalTs.xy += detailNormal.xy;
	}

	float opacity = ( g_flUseColorAlpha > 0.5 ? color.a : 1.0 ) * Tex2DS( g_tOpacity, g_sSampler, uv ).r * g_vR2AlbedoTint.a;
	if ( g_flR2UseVertexAlpha > 0.5 && g_flR2HasVertexColor > 0.5 )
		opacity *= i.vR2VertexColor.a;

	// The uber shaders' alpha fades: by how edge-on the surface is seen, and by distance from the camera.
	float3 positionWithOffsetWs = i.vPositionWithOffsetWs.xyz;
	float3 worldPosition = positionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz;
	float3 fromCamera = worldPosition - g_vCameraPositionWs;
	float cameraDistance = length( fromCamera );
	if ( g_vR2AlphaEdgeFade.w > 0.5 )
	{
		float edge = max( 1.0 - abs( dot( normalize( i.vNormalWs ), fromCamera / max( cameraDistance, 1e-4 ) ) ), 0.0 );
		opacity *= max( lerp( g_vR2AlphaEdgeFade.y, g_vR2AlphaEdgeFade.z, pow( edge, g_vR2AlphaEdgeFade.x ) ), 0.0 );
	}
	if ( g_vR2AlphaDistanceFade.z > 0.5 )
		opacity *= saturate( cameraDistance * g_vR2AlphaDistanceFade.x + g_vR2AlphaDistanceFade.y );

	float faceSign = R2FaceSign( i );
	float3 geometricNormalWs = normalize( i.vNormalWs ) * faceSign;
	float3 normalWs = TransformNormal( normalize( normalTs ), i.vNormalWs, i.vTangentUWs, i.vTangentVWs ) * faceSign;
	float roughness = saturate( 1.0 - gloss );

	Material m = Material::Init();
	m.Normal = normalWs;
	m.Roughness = roughness;
	m.Opacity = opacity;
	m.TextureCoords = uv;
	m.WorldPositionWithOffset = positionWithOffsetWs;
	m.WorldPosition = worldPosition;
	m.ScreenPosition = i.vPositionSs;
	m.GeometricNormal = geometricNormalWs;
	AdjustAlphaToCoverage( m );

	if ( DepthNormals::WantsDepthNormals() )
		return DepthNormals::Output( m.Normal, m.Roughness, m.Opacity );

	[branch] if ( g_flR2Layered > 0.5 )
		color.rgb = lerp( color.rgb, Tex2DS( g_tColor2, g_sSampler, uv ).rgb, layerWeight );

	[branch] if ( g_flR2DetailBlend > 0.0 )
	{
		// Retail uberDet maps are linear data; byte 128 is neutral multiplier 1.0.
		float3 detail = saturate( Tex2DS( g_tDetail, g_sSampler, uv ).rgb - ( 0.5 / 255.0 ) ) * 2.0;
		color.rgb *= lerp( float3( 1.0, 1.0, 1.0 ), detail, saturate( g_flR2DetailBlend ) );
	}

	color.rgb *= g_vR2AlbedoTint.rgb;
	if ( g_flR2UseVertexColor > 0.5 && g_flR2HasVertexColor > 0.5 )
		color.rgb *= i.vR2VertexColor.rgb;

	float3 emissive = Tex2DS( g_tEmissive, g_sSampler, meshUv ).rgb * g_vR2EmissiveTint.rgb;
	// Emissive unaffected by alpha unless the material asks for it (c_useAlphaModulateEmissive).
	float emissiveAlpha = g_vR2EmissiveTint.w > 0.5 ? m.Opacity : 1.0;

	#if S_ADDITIVE_BLEND
		// Godrays, glows and atmosphere cards: unlit, added to the frame, faded by the fog in front of them.
		float transmittance = g_bFogEnabled ? Fog::Transmittance( worldPosition, i.vPositionSs.xy ) : 1.0;
		return float4( ( color.rgb * m.Opacity + emissive * emissiveAlpha ) * transmittance, 1.0 );
	#endif

	if ( g_flR2Unlit > 0.5 )
	{
		// Unlit uber shaders (sky domes, vista, RUI and cloud cards): albedo and emissive as they are, fogged.
		float3 unlit = g_bFogEnabled ? Fog::Apply( worldPosition, i.vPositionSs.xy, color.rgb ) : color.rgb;
		#if S_R2_ALPHA_BLEND
			return float4( unlit + emissive, m.Opacity );
		#elif S_TRANSLUCENT
			return float4( unlit * m.Opacity + emissive * emissiveAlpha, m.Opacity );
		#elif S_ALPHA_TEST
			return float4( unlit + emissive, m.Opacity );
		#else
			return float4( unlit + emissive, 1.0 );
		#endif
	}

	float3 specular = Tex2DS( g_tSpecular, g_sSampler, uv ).rgb;
	[branch] if ( g_flR2Layered > 0.5 )
		specular = lerp( specular, Tex2DS( g_tSpecular2, g_sSampler, uv ).rgb, layerWeight );

	float occlusion = Tex2DS( g_tOcclusion, g_sSampler, uv ).r;
	float cavity = Tex2DS( g_tCavity, g_sSampler, uv ).r;

	m.Albedo = color.rgb;
	m.Metalness = saturate( max( specular.r, max( specular.g, specular.b ) ) );
	m.AmbientOcclusion = occlusion;
	m.Emission = emissive * emissiveAlpha;
	m.Transmission = 0;
	Decals::Apply( m.WorldPosition, m );

	CombinerInput combiner = ShadingModelStandard::MaterialToCombinerInput( m );
	if ( g_flR2SpecularWorkflow > 0.5 )
	{
		combiner.vDiffuseColor = m.Albedo;
		combiner.vSpecularColor = saturate( specular );
	}

	LightingTerms_t lighting = InitLightingTerms();
	R2ComputeDirectLighting( lighting, combiner );
	[branch] if ( g_flR2Lightmap > 0.5 )
		R2AddRealTimeLights( lighting, combiner, i.vR2LightmapUv );
	CalculateIndirectLighting( lighting, combiner );

	[branch] if ( g_flR2Lightmap > 0.5 )
	{
		float4 baked = Tex2DS( g_tLightmapColor, g_sLightmapSampler, i.vR2LightmapUv );
		float3 direction = Tex2DS( g_tLightmapDirection, g_sLightmapSampler, i.vR2LightmapUv ).rgb * 2.007874 - 1.0;
		float3 indirect = max( baked.rgb * ( baked.a * 3.984375 + 0.015625 ) * saturate( dot( m.Normal, geometricNormalWs ) )
			+ g_vSkyLightColor * SkyVisibility( m.Normal, direction ), 0.0 ) * g_flLightmapScale;
		// Replace diffuse fill only; keep dynamic sunlight, real-time light specular and probe reflections.
		lighting.vIndirectDiffuse.rgb = indirect;
	}

	float3 diffuseAo = CalculateDiffuseAmbientOcclusion( combiner, lighting );
	float3 specularAo = CalculateSpecularAmbientOcclusion( combiner, lighting );
	float3 diffuse = ( lighting.vDiffuse.rgb * lerp( 1.0, diffuseAo, combiner.flAmbientOcclusionDirectDiffuse )
		+ lighting.vIndirectDiffuse.rgb * diffuseAo ) * combiner.vDiffuseColor.rgb + combiner.vEmissive.rgb;
	// Retail uberAoCav multiplies both direct and environment specular by cavity independently of diffuse AO.
	float3 reflection = ( lighting.vSpecular.rgb * lerp( 1.0, specularAo, combiner.flAmbientOcclusionDirectSpecular )
		+ lighting.vIndirectSpecular.rgb * specularAo ) * cavity;

	float4 shaded = float4( diffuse + reflection, m.Opacity );
	if ( g_bWireframeMode )
		return g_vWireframeColor;
	if ( ToolsVis::WantsToolsVis() )
		return ShadingModelStandard::DoToolsVis( shaded, m, lighting );
	if ( g_bFogEnabled )
		shaded.rgb = Fog::Apply( m.WorldPosition, m.ScreenPosition.xy, shaded.rgb );
	#if S_TRANSLUCENT && !S_R2_ALPHA_BLEND
		shaded.rgb *= shaded.a;
	#endif
	return shaded;
}
#endif
