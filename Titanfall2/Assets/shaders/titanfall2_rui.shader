HEADER
{
	Description = "Titanfall 2 diegetic RUI surface shader (unlit, premultiplied translucent, no depth test)";
}

FEATURES
{
	#include "common/features.hlsl"
}

MODES
{
	Forward();
}

COMMON
{
	#define S_TRANSLUCENT 1
	#define S_RENDER_BACKFACES 1
	#include "common/shared.hlsl"
}

struct VertexInput
{
	#include "common/vertexinput.hlsl"
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
};

VS
{
	#include "common/vertex.hlsl"

	PixelInput MainVs( VertexInput v )
	{
		PixelInput o = ProcessVertex( v );
		return FinalizeVertex( o );
	}
}

PS
{
	#include "common/pixel.hlsl"

	CreateInputTexture2D( RuiTarget, Linear, 8, "None", "_rui", ",0/,0/0", Default4( 0.0, 0.0, 0.0, 0.0 ) );
	Texture2D g_tRui < Channel( RGBA, Box( RuiTarget ), Linear ); OutputFormat( RGBA16161616F ); SrgbRead( false ); >;
	SamplerState g_sRui < Filter( BILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;

	float g_flRuiOpacity < Default( 1.0 ); >;

	RenderState( BlendEnable, true );
	RenderState( SrcBlend, ONE );
	RenderState( DstBlend, INV_SRC_ALPHA );
	RenderState( BlendOp, ADD );
	RenderState( DepthEnable, false );
	RenderState( DepthWriteEnable, false );
	RenderState( CullMode, NONE );

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float4 sample = g_tRui.Sample( g_sRui, i.vTextureCoords.xy );
		return sample * saturate( g_flRuiOpacity );
	}
}
