// HEADER: Description = "Titanfall 2 (RTech) liquid water: authored _col albedo, scrolling BC5 normals, depth absorption, refraction, Fresnel reflection and sun specular";

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
#include "sbox/common_features.slangh"
Feature( F_TRANSLUCENT, 0..1, "Rendering" );
Feature( F_RENDER_BACKFACES, 0..1, "Rendering" );
Feature( F_SOURCE_VERTEX_ALPHA, 0..1, "Source 1" );

#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
	float4 vColor : COLOR0 < Semantic( Color ); >;
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float4 vColor : COLOR0;
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"
[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput o = ProcessVertex( v );
	o.vColor = v.vColor;
	return FinalizeVertex( o );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
StaticCombo( S_RENDER_BACKFACES, F_RENDER_BACKFACES, Sys( ALL ) );
StaticCombo( S_SOURCE_VERTEX_ALPHA, F_SOURCE_VERTEX_ALPHA, Sys( ALL ) );
#include "sbox/pixel.slangh"
#include "sbox/classes/depth.slangh"

RenderState( DepthEnable, true );
RenderState( DepthFunc, GREATER_EQUAL );
RenderState( DepthWriteEnable, false );
RenderState( BlendEnable, true );
RenderState( SrcBlend, ONE );
RenderState( DstBlend, INV_SRC_ALPHA );
#if S_RENDER_BACKFACES
	RenderState( CullMode, NONE );
#endif

SamplerState g_sNormal < Attribute( "g_tNormalSampler" ); Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
SamplerState g_sNormal2 < Attribute( "g_tNormal2Sampler" ); Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
SamplerState g_sSourceTint < Attribute( "g_tSourceTintSampler" ); Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
SamplerState g_sSourceClamp < Filter( TRILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;
Texture2D g_tSourceScene < Attribute( "FrameBufferCopyTexture" ); SrgbRead( false ); >;

CreateInputTexture2D( SourceNormal, Linear, 8, "None", "_normal", "Source 1", Default4( 0.5, 0.5, 1.0, 1.0 ) );
CreateInputTexture2D( SourceNormal2, Linear, 8, "None", "_normal", "Source 1", Default4( 0.5, 0.5, 1.0, 1.0 ) );
CreateInputTexture2D( SourceTint, Srgb, 8, "None", "_color", "Source 1", Default4( 1.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tNormal < Channel( RGBA, Box( SourceNormal ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
Texture2D g_tNormal2 < Channel( RGBA, Box( SourceNormal2 ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
Texture2D g_tSourceTint < Channel( RGBA, Box( SourceTint ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

float3 g_vSourceNormalTransformU < Default3( 1, 0, 0 ); >;
float3 g_vSourceNormalTransformV < Default3( 0, 1, 0 ); >;
float3 g_vSourceNormalScroll < Default3( 0, 0, 1 ); >;
float4 g_vSourceNormalLayerScroll < Default4( 0, 0, 0, 0 ); >;
float3 g_vSourceRefractTint < Default3( 1, 1, 1 ); >;
float3 g_vSourceReflectTint < Default3( 1, 1, 1 ); >;
float3 g_vSourceFogColor < Default3( 0, 0, 0 ); >;
float g_flSourceAlpha < Default( 1 ); >;
float g_flSourceRefractAmount < Default( 0.02 ); >;
float g_flSourceReflectAmount < Default( 1 ); >;
float g_flSourceBlur < Default( 0 ); >;
float g_flSourceHasNormal2 < Default( 0 ); >;
float g_flSourceHasTint < Default( 0 ); >;
float g_flSourceSceneReflection < Default( 0 ); >;
float g_flSourceEnvAlphaMask < Default( 0 ); >;
float g_flSourceFresnel < Default( 1 ); >;
float g_flSourceNormalReconstructZ < Default( 0 ); >;
float g_flSourceWaterAbsorption < Default( 0 ); >;

static const float WATER_ROUGHNESS = 0.02;
static const float WATER_SPECULAR_F0 = 0.02037;

float2 WaterUv( float2 rawUv )
{
	float3 coordinate = float3( rawUv, 1.0 );
	float2 transformed = float2( dot( coordinate, g_vSourceNormalTransformU ), dot( coordinate, g_vSourceNormalTransformV ) );
	float2 offset = g_vSourceNormalScroll.xy * g_flTime;
	offset += offset < 0 ? 1 - trunc( offset ) : 0;
	return transformed + frac( offset ) * g_vSourceNormalScroll.z;
}

float3 DecodeSurfaceNormal( float3 encoded )
{
	if ( g_flSourceNormalReconstructZ > 0.5 )
	{
		// BC5 stores X/Y in R/G; negate Y so +Y is up in the tangent frame, as in r2_model.
		float2 xy = encoded.rg * 2.0 - 1.0;
		return float3( xy.x, -xy.y, sqrt( saturate( 1.0 - dot( xy, xy ) ) ) );
	}
	return encoded * 2.0 - 1.0;
}

float3 SampleWaterNormal( float2 uv, out float4 firstSample )
{
	firstSample = g_tNormal.Sample( g_sNormal, uv + g_vSourceNormalLayerScroll.xy * g_flTime );
	float3 tangentNormal = normalize( DecodeSurfaceNormal( firstSample.xyz ) );
	if ( g_flSourceHasNormal2 > 0.5 )
	{
		float3 second = DecodeSurfaceNormal( g_tNormal2.Sample( g_sNormal2, uv + g_vSourceNormalLayerScroll.zw * g_flTime ).xyz );
		tangentNormal = normalize( float3( tangentNormal.xy + second.xy, tangentNormal.z * second.z ) );
	}
	return tangentNormal;
}

float4 SampleScene( float2 position )
{
	float2 uv = saturate( CalculateViewportUv( position ) ) * g_vFrameBufferCopyInvSizeAndUvScale.zw;
	return float4( g_tSourceScene.SampleLevel( g_sSourceClamp, uv, 0 ).rgb, 1.0 );
}

float WaterSceneDepth( float2 position )
{
	position = clamp( position, 0, 1 / g_vInvViewportSize - 1 );
	return Depth::Linearize( Depth::GetNormalized( position ), position );
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	#if S_MODE_DEPTH
		return float4( 0.0, 0.0, 0.0, 1.0 );
	#else
		float2 uv = WaterUv( i.vTextureCoords.xy );
		float4 normalSample = 0;
		float3 normalTs = SampleWaterNormal( uv, normalSample );
		float3 normalWs = Vec3TsToWsNormalized( normalTs, normalize( i.vNormalWs ), normalize( i.vTangentUWs ), normalize( i.vTangentVWs ) );
		float alpha = saturate( g_flSourceAlpha );
		#if S_SOURCE_VERTEX_ALPHA
			alpha *= saturate( i.vColor.a );
		#endif
		float3 positionWs = i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz;
		float3 perturbation = Vector3WsToVs( normalTs.x * i.vTangentUWs + normalTs.y * i.vTangentVWs );
		float2 offset = float2( perturbation.x, -perturbation.y ) * g_flSourceRefractAmount * alpha;
		float2 distortedPosition = i.vPositionSs.xy + offset / g_vInvViewportSize;
		float surfaceDepth = Depth::Linearize( Depth::Normalize( i.vPositionSs.z ), i.vPositionSs.xy );
		if ( WaterSceneDepth( distortedPosition ) < surfaceDepth )
			distortedPosition = i.vPositionSs.xy;
		float3 scene = SampleScene( distortedPosition ).rgb;
		float3 tint = g_vSourceRefractTint;
		if ( g_flSourceBlur > 0.0 )
		{
			float blur = min( g_flSourceBlur, 8.0 );
			scene = ( scene * 2.0 + SampleScene( distortedPosition + float2( blur, 0 ) ).rgb + SampleScene( distortedPosition - float2( blur, 0 ) ).rgb
				+ SampleScene( distortedPosition + float2( 0, blur ) ).rgb + SampleScene( distortedPosition - float2( 0, blur ) ).rgb ) / 6.0;
		}
		if ( g_flSourceHasTint > 0.5 )
			tint *= g_tSourceTint.Sample( g_sSourceTint, uv ).rgb;
		float3 color = scene * tint;
		float3 sunSpecular = 0;
		if ( g_flSourceWaterAbsorption > 0.0 )
		{
			float rawDepth = max( WaterSceneDepth( distortedPosition ) - surfaceDepth, 0.0 );
			float absorption = 1.0 - exp( -rawDepth * g_flSourceWaterAbsorption );
			// The authored albedo is the water body; depth only blends how much of the bed shows through.
			float3 waterAlbedo = g_flSourceHasTint > 0.5 ? tint : g_vSourceFogColor;
			float3 shallowTint = lerp( float3( 1, 1, 1 ), waterAlbedo, 0.35 );
			Material waterMaterial = Material::Init( i );
			waterMaterial.WorldPositionWithOffset = i.vPositionWithOffsetWs;
			waterMaterial.WorldPosition = positionWs;
			waterMaterial.ScreenPosition = i.vPositionSs;
			waterMaterial.GeometricNormal = normalize( i.vNormalWs );
			waterMaterial.Normal = normalWs;
			waterMaterial.Roughness = WATER_ROUGHNESS;
			waterMaterial.Albedo = waterAlbedo;
			waterMaterial.Metalness = 0;
			waterMaterial.AmbientOcclusion = 1;
			CombinerInput waterInput = ShadingModelStandard::MaterialToCombinerInput( waterMaterial );
			waterInput.vSpecularColor = float3( WATER_SPECULAR_F0, WATER_SPECULAR_F0, WATER_SPECULAR_F0 );
			LightingTerms_t waterLighting = InitLightingTerms();
			ComputeDirectLighting( waterLighting, waterInput );
			float3 litWater = waterAlbedo * ( 0.45 + waterLighting.vDiffuse );
			color = lerp( scene * shallowTint, litWater, saturate( 0.18 + 0.77 * absorption ) );
			sunSpecular = waterLighting.vSpecular;
			#if !S_SOURCE_VERTEX_ALPHA
				alpha *= saturate( rawDepth * 0.5 );
			#endif
		}
		if ( g_bFogEnabled )
			color += Fog::Apply( positionWs, i.vPositionSs.xy, float3( 0, 0, 0 ) ) * ( 1 - tint );
		if ( g_flSourceSceneReflection > 0.5 )
		{
			float3 view = normalize( g_vCameraPositionWs.xyz - positionWs );
			float fresnel = lerp( 1.0, 0.02 + 0.98 * pow( 1.0 - saturate( dot( view, normalWs ) ), 5.0 ), g_flSourceFresnel );
			float3 reflection = EnvMap::From( positionWs, i.vPositionSs, normalWs, float2( WATER_ROUGHNESS, WATER_ROUGHNESS ) );
			if ( g_flSourceWaterAbsorption > 0.0 )
			{
				float4 screen = DynamicReflections::Sample( i.vPositionSs.xy - g_vViewportOffset, sqrt( WATER_ROUGHNESS ) );
				reflection = lerp( reflection, screen.rgb, saturate( screen.a ) );
			}
			if ( g_bFogEnabled )
				reflection = Fog::Apply( positionWs, i.vPositionSs.xy, reflection );
			reflection *= g_vSourceReflectTint;
			float reflectionMask = lerp( 1.0, normalSample.a, g_flSourceEnvAlphaMask );
			color = lerp( color, reflection, saturate( fresnel * g_flSourceReflectAmount * reflectionMask ) ) + sunSpecular;
		}
		return float4( color * alpha, alpha );
	#endif
}
#endif