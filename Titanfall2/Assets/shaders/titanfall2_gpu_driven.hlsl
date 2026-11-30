#ifndef TITANFALL2_GPU_DRIVEN_HLSL
#define TITANFALL2_GPU_DRIVEN_HLSL

#include "sbox/gpu_driven.slangh"

// Borealis geometry-record semantic ids (Borealis.Source2.Shaders.VertexSemantic * 16 + index).
static const uint T2_SEMANTIC_POSITION     = 0;
static const uint T2_SEMANTIC_BLENDINDICES = 32;
static const uint T2_SEMANTIC_TEXCOORD0    = 80;
static const uint T2_SEMANTIC_TEXCOORD9    = 89;
static const uint T2_SEMANTIC_COLOR0       = 144;

// Depth-only clip position for GPU-driven PassModule stages. Borealis leaves $Globals unbound when
// GpuDriven is true (ShaderStage.Describe), so GPU-driven VS must not touch ProcessVertex/$Globals.
float4 T2FetchDepthPositionPs( uint nGeometry, uint nVertex, uint nInstanceTransformId )
{
	float3 vPositionOs = asfloat( BorealisGpuDrivenFetch( nGeometry, T2_SEMANTIC_POSITION, nVertex, true ).xyz );
	uint nBoneIndex = BorealisGpuDrivenFetch( nGeometry, T2_SEMANTIC_BLENDINDICES, nVertex, false ).x;
	float3x4 matObjectToWorld = GetTransformMatrix( nInstanceTransformId, nBoneIndex );
	float3 vPositionWs = mul( matObjectToWorld, float4( vPositionOs, 1.0 ) );
	return Position3WsToPs( vPositionWs );
}

#endif
