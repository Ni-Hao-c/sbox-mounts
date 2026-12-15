// HEADER: Description = "Titanfall 2 (RTech) material: _col albedo, _nml BC5 normal, _gls gloss, _spc specular colour, _ao, _cav, _ilm emissive, _opa opacity";

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
#include "sbox/common_features.slangh"
Feature( F_ALPHA_TEST, 0..1, "Rendering" );
Feature( F_TRANSLUCENT, 0..1, "Rendering" );
Feature( F_ADDITIVE, 0..1, "Rendering" );
Feature( F_DOUBLE_SIDED, 0..1, "Rendering" );
Feature( F_LIGHTMAP, 0..1, "Lighting" );
Feature( F_NO_DEPTH_TEST, 0..1, "Rendering" );
Feature( F_R2_DECAL, 0..1, "Rendering" );
Feature( F_R2_VERTEX_COLOR, 0..1, "Rendering" );
Feature( F_R2_HIDDEN, 0..1, "Rendering" );

#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
	float4 vR2VertexColor : COLOR0 < Semantic( Color ); >;
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float2 vR2LightmapUv : TEXCOORD16;
	float4 vR2VertexColor : COLOR0;
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"

float g_flR2SkyProjectionNear < Attribute( "R2SkyProjectionNear" ); Default( 0.0 ); >;

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput o = ProcessVertex( v );
	o.vR2LightmapUv = v.vTexCoord2;
	o.vR2VertexColor = v.vR2VertexColor;
	o = FinalizeVertex( o );
	if ( g_flR2SkyProjectionNear > 0.0 && o.vPositionPs.w > 0.0 )
		o.vPositionPs.z = min( g_flR2SkyProjectionNear, o.vPositionPs.w * ( 1.0 - g_flR2SkyProjectionNear ) );
	return o;
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
// Declare S_TRANSLUCENT / S_ADDITIVE before pixel.slangh so sbox/pixel_states.slangh emits
// BoolAttribute( translucent, true ) (enabling Flags.IsTranslucent and the translucent render pass).
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
StaticCombo( S_ADDITIVE, F_ADDITIVE, Sys( ALL ) );
#define DEPTH_STATE_ALREADY_SET
#define BLEND_MODE_ALREADY_SET
#include "sbox/pixel.slangh"

StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
StaticCombo( S_DOUBLE_SIDED, F_DOUBLE_SIDED, Sys( ALL ) );
StaticCombo( S_LIGHTMAP, F_LIGHTMAP, Sys( ALL ) );
StaticCombo( S_NO_DEPTH_TEST, F_NO_DEPTH_TEST, Sys( ALL ) );
StaticCombo( S_R2_VERTEX_COLOR, F_R2_VERTEX_COLOR, Sys( ALL ) );
StaticCombo( S_R2_HIDDEN, F_R2_HIDDEN, Sys( ALL ) );

ComboRule( Requires0( S_ALPHA_TEST, S_TRANSLUCENT ) );
ComboRule( Requires0( S_ALPHA_TEST, S_ADDITIVE ) );
ComboRule( Requires0( S_TRANSLUCENT, S_ADDITIVE ) );
ComboRule( Requires0( S_R2_HIDDEN, S_ALPHA_TEST ) );
ComboRule( Requires0( S_R2_HIDDEN, S_LIGHTMAP ) );

// Drawn over whatever is in front, as the guns' RUI screens are (see AmmoCounter).
#if S_NO_DEPTH_TEST
	RenderState( DepthEnable, false );
#else
	RenderState( DepthEnable, true );
#endif
RenderState( DepthFunc, GREATER_EQUAL );
#if S_TRANSLUCENT || S_ADDITIVE
	RenderState( DepthWriteEnable, false );
#else
	RenderState( DepthWriteEnable, true );
#endif

#if S_MODE_DEPTH
	RenderState( BlendEnable, false );
#elif S_ADDITIVE
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, ONE );
	RenderState( DstBlend, ONE );
#elif S_TRANSLUCENT
	// Premultiplied, as Respawn's translucent materials blend (ONE, INV_SRC_ALPHA).
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, ONE );
	RenderState( DstBlend, INV_SRC_ALPHA );
#endif

#if S_ADDITIVE && !S_TRANSLUCENT
	BoolAttribute( translucent, true );
#endif
#if S_TRANSLUCENT || S_ADDITIVE || S_R2_HIDDEN
	BoolAttribute( DoNotCastShadows, true );
#endif

#if S_DOUBLE_SIDED
	RenderState( CullMode, NONE );
	BoolAttribute( renderbackfaces, true );
#endif

// Decals lie on the surfaces they mark; Respawn biases their depth so they win, as Source's decals are (see lightmappedgeneric).
RenderState( DepthBias, F_R2_DECAL ? 250 : 0 );
RenderState( SlopeScaleDepthBias, F_R2_DECAL ? 0.5 : 0 );
RenderState( DepthBiasClamp, F_R2_DECAL ? 0.0005 : 0 );

SamplerState g_sSampler < Filter( Anisotropic ); MaxAniso( 4 ); AddressU( WRAP ); AddressV( WRAP ); >;
SamplerState g_sAuxSampler < Filter( Bilinear ); AddressU( WRAP ); AddressV( WRAP ); >;

CreateInputTexture2D( Color, Srgb, 8, "None", "_col", ",0/,0/0", Default4( 1.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

// BC5 tangent-space normal: X in red, Y in green (DirectX convention, as in Source)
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

CreateInputTexture2D( EmissiveMultiply, Srgb, 8, "None", "_ilm2", ",0/,0/0", Default4( 1.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tEmissiveMultiply < Channel( RGBA, Box( EmissiveMultiply ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

CreateInputTexture2D( Opacity, Linear, 8, "None", "_opa", ",0/,0/0", Default4( 1.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tOpacity < Channel( RGBA, Box( Opacity ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( LayerBlend, Linear, 8, "None", "_bm", ",0/,0/0", Default4( 0.0, 0.0, 0.0, 1.0 ) );
Texture2D g_tLayerBlend < Channel( RGBA, Box( LayerBlend ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( Color2, Srgb, 8, "None", "_col2", ",0/,0/0", Default4( 1.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tColor2 < Channel( RGBA, Box( Color2 ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

CreateInputTexture2D( Normal2, Linear, 8, "None", "_nml2", ",0/,0/0", Default4( 0.5, 0.5, 1.0, 1.0 ) );
Texture2D g_tNormal2 < Channel( RGBA, Box( Normal2 ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( Gloss2, Linear, 8, "None", "_gls2", ",0/,0/0", Default4( 0.3, 0.3, 0.3, 1.0 ) );
Texture2D g_tGloss2 < Channel( RGBA, Box( Gloss2 ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( Specular2, Srgb, 8, "None", "_spc2", ",0/,0/0", Default4( 0.04, 0.04, 0.04, 1.0 ) );
Texture2D g_tSpecular2 < Channel( RGBA, Box( Specular2 ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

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

// The game's sky term: a dominant sky direction whose length is how much sky is seen.
float SkyVisibility( float3 normal, float3 direction )
{
	float strength2 = dot( direction, direction );
	float facing = dot( normal, direction );
	return saturate( ( max( strength2, facing ) + facing ) * sqrt( strength2 ) * 0.5 );
}

// One world light reaching a point, diffuse: the world and model shaders' HardwareLight evaluation. Its falloff is its radius window (1 + linear x +
// quadratic xÂ², x its distance over its radius) or, flagged, inverse-square windowed to its radius; spots ramp
// linearly across their cone, squared by their exponent. Diffuse only: specular stays with s&box's lights.
float3 WorldLight( uint index, float3 positionWs, float3 normal )
{
	float4 position = g_tR2WorldLights.Load( int3( 0, index, 0 ) );
	float4 color = g_tR2WorldLights.Load( int3( 1, index, 0 ) );
	uint kind = (uint)color.w;
	if ( kind & 4 )
		return 0;
	float4 spot = g_tR2WorldLights.Load( int3( 2, index, 0 ) );
	float4 attenuation = g_tR2WorldLights.Load( int3( 3, index, 0 ) );
	float3 toLight = position.xyz - positionWs;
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
	return color.rgb * max( falloff, 0.0 ) * saturate( dot( normal, l ) );
}

// The world shader's real-time light loop over a texel's (up to) four lights, resolved to world light indices when the
// map loads (65535 for none), each scaled by its baked visibility.
float3 RealTimeLights( float3 positionWs, float3 normal, float2 lightmapUv )
{
	uint width, height;
	g_tR2RealTimeLightIds.GetDimensions( width, height );
	if ( width <= 1 )
		return 0; // a page without real-time lights keeps the default texture
	int2 texel = int2( lightmapUv * float2( width, height ) );
	uint4 indices = (uint4)round( g_tR2RealTimeLightIds.Load( int3( texel, 0 ) ) * 65535.0 );
	float4 visibility = g_tR2RealTimeLightVisibility.SampleLevel( g_sLightmapSampler, lightmapUv, 0 );
	float3 total = 0;
	[unroll]
	for ( int slot = 0; slot < 4; slot++ )
	{
		if ( indices[slot] != 65535 )
			total += WorldLight( indices[slot], positionWs, normal ) * visibility[slot];
	}
	return total;
}

// Retail FogUnion piecewise height density and directional sun-cone inscattering (unbound = neutral).
cbuffer R2HeightFogConstants
{
	float4 g_vR2FogDensity;      // bottomDensity, topDensity, top-bottom, opacity
	float4 g_vR2FogColor;        // rgb, -distOffset
	float4 g_vR2FogDirectional;  // rgb, cos(halfAngle)
	float4 g_vR2FogDirection;    // xyz (toward sun), 1 / (1 - cos(halfAngle))
	float4 g_vR2FogHeight;       // zBottom, zTop, 1 / (zTop - zBottom), 0
};

float4 R2ComputeHeightFog( float3 position, float3 cameraPosition )
{
	if ( g_vR2FogDensity.w <= 0.0 )
		return float4( 0.0, 0.0, 0.0, 0.0 );
	float3 delta = position - cameraPosition;
	float distanceToCamera = length( delta );
	float3 direction = delta / max( distanceToCamera, 0.00001 );
	float cone = saturate( ( dot( g_vR2FogDirection.xyz, direction ) - g_vR2FogDirectional.w ) * g_vR2FogDirection.w );
	float3 color = g_vR2FogColor.rgb + g_vR2FogDirectional.rgb * ( cone * cone );
	float distanceInFog = max( distanceToCamera + g_vR2FogColor.w, 0.00001 );
	float low = min( position.z, cameraPosition.z );
	float high = max( position.z, cameraPosition.z );
	float heightDelta = high - low;
	float inverseDelta = rcp( max( heightDelta, 0.00001 ) );
	float startDensity = g_vR2FogDensity.x + g_vR2FogDensity.z * saturate( ( low - g_vR2FogHeight.x ) * g_vR2FogHeight.z );
	float endDensity = g_vR2FogDensity.x + g_vR2FogDensity.z * saturate( ( high - g_vR2FogHeight.x ) * g_vR2FogHeight.z );
	float2 fractions = saturate( ( g_vR2FogHeight.xy - low ) * inverseDelta );
	float bottomLength = distanceInFog * fractions.x;
	float transitionLength = distanceInFog * fractions.y - bottomLength;
	float topLength = distanceInFog * ( 1.0 - fractions.y );
	float opticalDepth = g_vR2FogDensity.x * bottomLength + g_vR2FogDensity.y * topLength
		+ ( startDensity + endDensity ) * 0.5 * transitionLength;
	return float4( color, ( 1.0 - exp2( -max( opticalDepth, 0.0 ) ) ) * g_vR2FogDensity.w );
}

float3 R2ApplyHeightFog( float3 color, float3 position, bool additive = false )
{
	float4 fog = R2ComputeHeightFog( position, g_vCameraPositionWs );
	return lerp( color, additive ? float3( 0.0, 0.0, 0.0 ) : fog.rgb, fog.a );
}

// Specular-gloss shading for Titanfall 2 surfaces: preserves authored _spc F0 on dielectrics (instead of forcing 0.04),
// multiplies reflections by _cav (cavity), and swaps in the baked lightmap diffuse when S_LIGHTMAP is enabled.
float4 ShadeR2( PixelInput i, Material m, float3 specular, float cavity, float3 indirect, float emissiveAlpha )
{
	m.WorldPositionWithOffset = i.vPositionWithOffsetWs;
	m.WorldPosition = i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz;
	m.ScreenPosition = i.vPositionSs;
	m.GeometricNormal = i.vNormalWs.xyz;
	#if ( S_RENDER_BACKFACES ) || S_DOUBLE_SIDED
		m.GeometricNormal *= i.face ? 1.0f : -1.0f;
	#endif
	#if !( S_RENDER_BACKFACES ) && !S_DOUBLE_SIDED && !defined( SBOX_TURNS_BACK_FACES )
		if ( !i.face )
		{
			m.GeometricNormal = -m.GeometricNormal;
			if ( dot( m.Normal, m.GeometricNormal ) < 0.0 ) m.Normal = -m.Normal;
		}
	#endif

	#if !S_ALPHA_TEST
		#ifdef SBOX_PASS_SLANGH
			if ( !DepthNormals::WantsDepthNormals() )
		#endif
		Decals::Apply( m.WorldPosition, m );
	#endif
	AdjustAlphaToCoverage( m );
	if ( DepthNormals::WantsDepthNormals() )
		return DepthNormals::Output( m.Normal, m.Roughness, m.Opacity );
	#ifdef FORWARD_NORMALS_KEEP
		ForwardNormalsKeep( m.Normal, m.Roughness );
	#endif

	LightingTerms_t lighting = InitLightingTerms();
	CombinerInput f = ShadingModelStandard::MaterialToCombinerInput( m );
	f.vDiffuseColor = m.Albedo;
	f.vSpecularColor = saturate( specular );
	ComputeDirectLighting( lighting, f );
	CalculateIndirectLighting( lighting, f );
	#if S_LIGHTMAP
		lighting.vIndirectDiffuse = indirect;
	#endif

	float3 diffuseAO = CalculateDiffuseAmbientOcclusion( f, lighting );
	lighting.vIndirectDiffuse *= diffuseAO;
	lighting.vDiffuse *= lerp( 1.0, diffuseAO, f.flAmbientOcclusionDirectDiffuse );
	float3 specularAO = CalculateSpecularAmbientOcclusion( f, lighting );
	lighting.vIndirectSpecular *= specularAO * cavity;
	lighting.vSpecular *= lerp( 1.0, specularAO, f.flAmbientOcclusionDirectSpecular ) * cavity;
	float3 diffuse = ( lighting.vDiffuse + lighting.vIndirectDiffuse ) * f.vDiffuseColor;
	float3 spec = lighting.vSpecular + lighting.vIndirectSpecular;
	#if S_TRANSLUCENT
		float3 emitted = f.vEmissive * emissiveAlpha;
		if ( g_bWireframeMode )
			return g_vWireframeColor;
		if ( ToolsVis::WantsToolsVis() )
		{
			float4 visColor = float4( diffuse * m.Opacity + emitted + spec, m.Opacity );
			return ShadingModelStandard::DoToolsVis( visColor, m, lighting );
		}
		// Premultiplied (ONE, INV_SRC_ALPHA): diffuse and its fog inscattering scale by opacity,
		// while emissive (modulated by emissiveAlpha) and glass/screen specular only attenuate by fog transmittance.
		if ( g_vR2FogDensity.w > 0.0 )
		{
			float4 fog = R2ComputeHeightFog( m.WorldPosition, g_vCameraPositionWs );
			float transmittance = 1.0 - fog.a;
			diffuse = lerp( diffuse, fog.rgb, fog.a ) * m.Opacity;
			emitted *= transmittance;
			spec *= transmittance;
		}
		else if ( g_bFogEnabled )
		{
			diffuse = Fog::Apply( m.WorldPosition, m.ScreenPosition.xy, diffuse ) * m.Opacity;
			float transmittance = Fog::Transmittance( m.WorldPosition, m.ScreenPosition.xy );
			emitted *= transmittance;
			spec *= transmittance;
		}
		else
		{
			diffuse *= m.Opacity;
		}
		return float4( diffuse + emitted + spec, m.Opacity );
	#else
		float4 color = float4( diffuse + f.vEmissive + spec, m.Opacity );

		if ( g_bWireframeMode )
			return g_vWireframeColor;
		if ( ToolsVis::WantsToolsVis() )
			return ShadingModelStandard::DoToolsVis( color, m, lighting );
		if ( g_vR2FogDensity.w > 0.0 )
			color.rgb = R2ApplyHeightFog( color.rgb, m.WorldPosition, false );
		else if ( g_bFogEnabled )
			color.rgb = Fog::Apply( m.WorldPosition, m.ScreenPosition.xy, color.rgb );
		return color;
	#endif
}

float g_flUseColorAlpha < Default( 0.0 ); Range( 0.0, 1.0 ); >;
float g_flR2AlphaReference < Default( 0.5 ); Range( 0.0, 1.0 ); >;

// The material's CBufUberStatic, used as its shader set's features say (RespawnAssets.ApplyShaderFeatures).
float g_flR2Unlit < Default( 0.0 ); >;
float4 g_vR2AlbedoTint < Default4( 1.0, 1.0, 1.0, 1.0 ); >;        // c_albedoTint, c_opacity
float4 g_vR2EmissiveTint < Default4( 1.0, 1.0, 1.0, 1.0 ); >;      // c_emissiveTint, c_useAlphaModulateEmissive
float4 g_vR2AlphaEdgeFade < Default4( 0.0, 1.0, 1.0, 0.0 ); >;     // exponent, inner, outer, enabled
float3 g_vR2AlphaDistanceFade < Default3( 0.0, 1.0, 0.0 ); >;      // scale, bias, enabled
float4 g_vR2UvRotScale < Default4( 1.0, 0.0, 0.0, 1.0 ); >;        // c_uv1RotScaleX, c_uv1RotScaleY
float3 g_vR2UvTranslate < Default3( 0.0, 0.0, 0.0 ); >;            // c_uv1Translate, 1 when it's a scroll rate
float4 g_vR2Uv2RotScale < Default4( 1.0, 0.0, 0.0, 1.0 ); >;       // c_uv2RotScaleX, c_uv2RotScaleY
float3 g_vR2Uv2Translate < Default3( 0.0, 0.0, 0.0 ); >;           // c_uv2Translate, 1 when it's a scroll rate
float4 g_vR2Uv3RotScale < Default4( 1.0, 0.0, 0.0, 1.0 ); >;       // c_uv3RotScaleX, c_uv3RotScaleY
float3 g_vR2Uv3Translate < Default3( 0.0, 0.0, 0.0 ); >;           // c_uv3Translate, 1 when it's a scroll rate
float4 g_vR2SurfaceUvChannels < Default4( -1.0, -1.0, -1.0, -1.0 ); >; // color, normal, gloss, specular
float4 g_vR2AuxUvChannels < Default4( -1.0, -1.0, -1.0, -1.0 ); >;     // occlusion, cavity, emissive, opacity
float g_flR2EmissiveMultiply < Default( 0.0 ); >;
float g_flR2EmissiveMultiplyUvChannel < Default( -1.0 ); >;
float g_flR2Layered < Default( 0.0 ); >;
float g_flR2LayeredOpacity < Default( 0.0 ); >;
float g_flR2LayerBlendRamp < Default( 0.0 ); >;
float g_flR2VertexTint < Default( 0.0 ); >;
float g_flR2VertexAlpha < Default( 0.0 ); >;
float g_flR2HasUvTransform < Default( 1.0 ); >;
float g_flR2HasNormal < Default( 1.0 ); >;
float g_flR2HasGloss < Default( 1.0 ); >;
float g_flR2HasSpecular < Default( 1.0 ); >;
float g_flR2HasOpacity < Default( 1.0 ); >;
float g_flR2HasEmissive < Default( 1.0 ); >;
float g_flR2HasOcclusion < Default( 1.0 ); >;
float g_flR2HasCavity < Default( 1.0 ); >;
float g_flR2HasRealTimeLights < Default( 1.0 ); >;

float2 R2TransformUv( float2 meshUv, float4 rotScale, float3 translate )
{
	return float2( dot( meshUv, rotScale.xy ), dot( meshUv, rotScale.zw ) )
		+ translate.xy * ( translate.z > 0.5 ? g_flTime : 1.0 );
}

float2 R2SampleUv( float2 meshUv, float2 fallbackUv, float channel )
{
	if ( g_flR2HasUvTransform < 0.5 )
		return meshUv;
	if ( channel < -0.5 )
		return fallbackUv;
	if ( channel < 0.5 )
		return meshUv;
	if ( channel < 1.5 )
		return R2TransformUv( meshUv, g_vR2UvRotScale, g_vR2UvTranslate );
	if ( channel < 2.5 )
		return R2TransformUv( meshUv, g_vR2Uv2RotScale, g_vR2Uv2Translate );
	return R2TransformUv( meshUv, g_vR2Uv3RotScale, g_vR2Uv3Translate );
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
#if S_R2_HIDDEN || ( S_MODE_DEPTH && ( S_TRANSLUCENT || S_ADDITIVE ) )
	discard;
	return float4( 0.0, 0.0, 0.0, 0.0 );
#else
	// Per-texture UV selectors (UV<n><digits> in the shader set name): UV0 is the mesh UV, UV1..3 are independent transforms.
	float2 meshUv = i.vTextureCoords.xy;
	float2 uv = g_flR2HasUvTransform > 0.5 ? R2TransformUv( meshUv, g_vR2UvRotScale, g_vR2UvTranslate ) : meshUv;

	#if S_MODE_DEPTH && !S_ALPHA_TEST
		if ( DepthNormals::WantsDepthNormals() )
		{
			#if defined( SBOX_PASS_SLANGH )
				return DepthNormals::Output( float3( 0.0, 0.0, 1.0 ), 1.0, 1.0 );
			#else
				float2 xy = Tex2DS( g_tNormal, g_sSampler, R2SampleUv( meshUv, uv, g_vR2SurfaceUvChannels.y ) ).rg * 2.0 - 1.0;
				float gloss = Tex2DS( g_tGloss, g_sSampler, R2SampleUv( meshUv, uv, g_vR2SurfaceUvChannels.z ) ).r;
				float3 normal = TransformNormal( float3( xy, sqrt( saturate( 1.0 - dot( xy, xy ) ) ) ), i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
				return DepthNormals::Output( normal, saturate( 1.0 - gloss ), 1.0 );
			#endif
		}
		return float4( 0.0, 0.0, 0.0, 1.0 );
	#endif

	// World meshes populate COLOR0 from rBSP vertex colors; props using SkinnedVertex lack COLOR0.
	#if S_LIGHTMAP || S_R2_VERTEX_COLOR
		float4 vertexColor = i.vR2VertexColor;
	#else
		float4 vertexColor = float4( 1.0, 1.0, 1.0, 0.0 );
	#endif

	// Evaluate opacity and alpha-test clip before sampling PBR and lightmap textures.
	float2 colorUv = R2SampleUv( meshUv, uv, g_vR2SurfaceUvChannels.x );
	float4 color = float4( 1.0, 1.0, 1.0, 1.0 );
	bool colorSampled = false;
	float opacity = g_vR2AlbedoTint.a;
	// Match the forward pass's anisotropic sampler in S_MODE_DEPTH so alpha-tested
	// foliage produces identical depth-prepass and color-pass clip masks (no sky speckles).
	if ( g_flR2HasOpacity > 0.5 )
		opacity *= Tex2DS( g_tOpacity, g_sSampler, R2SampleUv( meshUv, uv, g_vR2AuxUvChannels.w ) ).r;
	if ( g_flUseColorAlpha > 0.5 )
	{
		#if S_MODE_DEPTH
			opacity *= Tex2DS( g_tColor, g_sSampler, colorUv ).a;
		#else
			color = Tex2DS( g_tColor, g_sSampler, colorUv );
			colorSampled = true;
			opacity *= color.a;
		#endif
	}
	#if S_LIGHTMAP || S_R2_VERTEX_COLOR
		if ( g_flR2VertexAlpha > 0.5 )
			opacity *= vertexColor.a;
	#endif
	float layerWeight = 0.0;
	bool layerWeightEvaluated = false;
	if ( g_flR2LayeredOpacity > 0.5 )
	{
		float layerMask = Tex2DS( g_tLayerBlend, g_sSampler, uv ).r;
		layerWeight = saturate( ( g_flR2LayerBlendRamp + 1.0 ) * vertexColor.a + g_flR2LayerBlendRamp * ( layerMask - 1.0 ) );
		layerWeightEvaluated = true;
		opacity *= 1.0 - layerWeight;
	}

	// The uber shaders' alpha fades: by how edge-on the surface is seen, and by distance from the camera.
	float3 positionWs = i.vPositionWithOffsetWs.xyz;
	float3 worldPosition = positionWs + g_vHighPrecisionLightingOffsetWs.xyz;
	if ( g_vR2AlphaEdgeFade.w > 0.5 || g_vR2AlphaDistanceFade.z > 0.5 )
	{
		float3 fromCamera = worldPosition - g_vCameraPositionWs;
		float cameraDistance = length( fromCamera );
		if ( g_vR2AlphaEdgeFade.w > 0.5 )
		{
			float edge = max( 1.0 - abs( dot( normalize( i.vNormalWs ), fromCamera / max( cameraDistance, 1e-4 ) ) ), 0.0 );
			opacity *= max( lerp( g_vR2AlphaEdgeFade.y, g_vR2AlphaEdgeFade.z, pow( edge, g_vR2AlphaEdgeFade.x ) ), 0.0 );
		}
		if ( g_vR2AlphaDistanceFade.z > 0.5 )
			opacity *= saturate( cameraDistance * g_vR2AlphaDistanceFade.x + g_vR2AlphaDistanceFade.y );
	}

	#if S_ALPHA_TEST
		clip( opacity - g_flR2AlphaReference );
	#endif

	#if S_MODE_DEPTH
		if ( DepthNormals::WantsDepthNormals() )
		{
			Material dm = Material::Init();
			dm.Opacity = opacity;
			dm.TextureCoords = colorUv;
			AdjustAlphaToCoverage( dm );
			#if defined( SBOX_PASS_SLANGH )
				return DepthNormals::Output( float3( 0.0, 0.0, 1.0 ), 1.0, dm.Opacity );
			#else
				float2 xy = Tex2DS( g_tNormal, g_sSampler, R2SampleUv( meshUv, uv, g_vR2SurfaceUvChannels.y ) ).rg * 2.0 - 1.0;
				float gloss = Tex2DS( g_tGloss, g_sSampler, R2SampleUv( meshUv, uv, g_vR2SurfaceUvChannels.z ) ).r;
				dm.Normal = TransformNormal( float3( xy, sqrt( saturate( 1.0 - dot( xy, xy ) ) ) ), i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
				dm.Roughness = saturate( 1.0 - gloss );
				return DepthNormals::Output( dm.Normal, dm.Roughness, dm.Opacity );
			#endif
		}
		return float4( 0.0, 0.0, 0.0, opacity );
	#endif

	if ( !colorSampled )
		color = Tex2DS( g_tColor, g_sSampler, colorUv );
	if ( g_flR2Layered > 0.5 && !layerWeightEvaluated )
	{
		float layerMask = Tex2DS( g_tLayerBlend, g_sSampler, uv ).r;
		layerWeight = saturate( ( g_flR2LayerBlendRamp + 1.0 ) * vertexColor.a + g_flR2LayerBlendRamp * ( layerMask - 1.0 ) );
	}
	float3 emissive = 0.0;
	if ( g_flR2HasEmissive > 0.5 )
	{
		emissive = Tex2DS( g_tEmissive, g_sSampler, R2SampleUv( meshUv, uv, g_vR2AuxUvChannels.z ) ).rgb
			* g_vR2EmissiveTint.rgb;
		if ( g_flR2EmissiveMultiply > 0.5 )
			emissive *= Tex2DS( g_tEmissiveMultiply, g_sSampler, R2SampleUv( meshUv, uv, g_flR2EmissiveMultiplyUvChannel ) ).rgb;
	}

	// Emissive unaffected by alpha unless the material asks for it (c_useAlphaModulateEmissive).
	float emissiveAlpha = g_vR2EmissiveTint.w > 0.5 ? opacity : 1.0;

	#if S_ADDITIVE
		color.rgb *= g_vR2AlbedoTint.rgb;
		if ( g_flR2VertexTint > 0.5 )
			color.rgb *= SrgbGammaToLinear( vertexColor.rgb );
		// Godrays, glows and atmosphere cards: unlit, added to the frame, faded by the fog in front of them.
		float3 addColor = color.rgb * opacity + emissive * emissiveAlpha;
		if ( g_vR2FogDensity.w > 0.0 )
			addColor = R2ApplyHeightFog( addColor, worldPosition, true );
		else if ( g_bFogEnabled )
			addColor *= Fog::Transmittance( positionWs, i.vPositionSs.xy );
		return float4( addColor, 1.0 );
	#endif

	if ( g_flR2Unlit > 0.5 )
	{
		if ( g_flR2Layered > 0.5 )
			color.rgb = lerp( color.rgb, Tex2DS( g_tColor2, g_sSampler, uv ).rgb, layerWeight );
		color.rgb *= g_vR2AlbedoTint.rgb;
		if ( g_flR2VertexTint > 0.5 )
			color.rgb *= SrgbGammaToLinear( vertexColor.rgb );
		// Unlit uber shaders (sky domes, vista and cloud cards): albedo and emissive as they are, fogged, premultiplied.
		float3 unlit = color.rgb;
		if ( g_vR2FogDensity.w > 0.0 )
			unlit = R2ApplyHeightFog( unlit, worldPosition, false );
		else if ( g_bFogEnabled )
			unlit = Fog::Apply( positionWs, i.vPositionSs.xy, unlit );
		#if S_TRANSLUCENT
			return float4( unlit * opacity + emissive * emissiveAlpha, opacity );
		#else
			return float4( unlit + emissive, 1.0 );
		#endif
	}

	float2 xy = g_flR2HasNormal > 0.5 ? Tex2DS( g_tNormal, g_sSampler, R2SampleUv( meshUv, uv, g_vR2SurfaceUvChannels.y ) ).rg * 2.0 - 1.0 : float2( 0.0, 0.0 );
	float gloss = g_flR2HasGloss > 0.5 ? Tex2DS( g_tGloss, g_sAuxSampler, R2SampleUv( meshUv, uv, g_vR2SurfaceUvChannels.z ) ).r : 0.3;
	float3 specular = g_flR2HasSpecular > 0.5 ? Tex2DS( g_tSpecular, g_sAuxSampler, R2SampleUv( meshUv, uv, g_vR2SurfaceUvChannels.w ) ).rgb : float3( 0.04, 0.04, 0.04 );
	bool hasNormal = g_flR2HasNormal > 0.5;
	if ( g_flR2Layered > 0.5 )
	{
		float3 color2 = Tex2DS( g_tColor2, g_sSampler, uv ).rgb;
		float2 xy2 = Tex2DS( g_tNormal2, g_sSampler, uv ).rg * 2.0 - 1.0;
		float gloss2 = Tex2DS( g_tGloss2, g_sAuxSampler, uv ).r;
		float3 specular2 = Tex2DS( g_tSpecular2, g_sAuxSampler, uv ).rgb;
		color.rgb = lerp( color.rgb, color2, layerWeight );
		xy = lerp( xy, xy2, layerWeight );
		gloss = lerp( gloss, gloss2, layerWeight );
		specular = lerp( specular, specular2, layerWeight );
		hasNormal = true;
	}
	color.rgb *= g_vR2AlbedoTint.rgb;
	if ( g_flR2VertexTint > 0.5 )
		color.rgb *= SrgbGammaToLinear( vertexColor.rgb );
	float occlusion = g_flR2HasOcclusion > 0.5 ? Tex2DS( g_tOcclusion, g_sAuxSampler, R2SampleUv( meshUv, uv, g_vR2AuxUvChannels.x ) ).r : 1.0;
	float cavity = g_flR2HasCavity > 0.5 ? Tex2DS( g_tCavity, g_sAuxSampler, R2SampleUv( meshUv, uv, g_vR2AuxUvChannels.y ) ).r : 1.0;
	Material m = Material::Init();
	m.Albedo = color.rgb;
	m.Normal = hasNormal
		? TransformNormal( float3( xy, sqrt( saturate( 1.0 - dot( xy, xy ) ) ) ), i.vNormalWs, i.vTangentUWs, i.vTangentVWs )
		: normalize( i.vNormalWs );
	#if S_DOUBLE_SIDED
		if ( !i.face )
			m.Normal = -m.Normal;
	#endif
	m.Roughness = saturate( 1.0 - gloss );
	m.Metalness = saturate( max( specular.r, max( specular.g, specular.b ) ) );
	m.AmbientOcclusion = occlusion;
	m.Emission = emissive;

	float3 indirect = 0.0;
	#if S_LIGHTMAP
		float4 baked = Tex2DS( g_tLightmapColor, g_sLightmapSampler, i.vR2LightmapUv );
		float3 direction = Tex2DS( g_tLightmapDirection, g_sLightmapSampler, i.vR2LightmapUv ).rgb * 2.007874 - 1.0;
		indirect = ( baked.rgb * ( baked.a * 3.984375 + 0.015625 ) * saturate( dot( m.Normal, normalize( i.vNormalWs ) ) )
			+ g_vSkyLightColor * SkyVisibility( m.Normal, direction ) ) * g_flLightmapScale;
		if ( g_flR2HasRealTimeLights > 0.5 )
		{
			float3 lightingWs = positionWs + g_vHighPrecisionLightingOffsetWs.xyz;
			m.Emission += m.Albedo * RealTimeLights( lightingWs, m.Normal, i.vR2LightmapUv ) * g_flLightmapScale;
		}
	#endif
	m.Opacity = opacity;
	m.Transmission = 0;
	m.TextureCoords = colorUv;

	return ShadeR2( i, m, specular, cavity, indirect, emissiveAlpha );
#endif
}
#endif
