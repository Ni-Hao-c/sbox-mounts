float g_flT2CockpitProjectionScale < Attribute( "T2CockpitProjectionScale" ); Default( 1 ); >;

PixelInput FinalizeTitanfall2CockpitProjection( PixelInput vertex )
{
	vertex = FinalizeVertex( vertex );
	// Only cockpit renderers override this; preserve eye-space depth and world lighting.
	vertex.vPositionPs.xy *= g_flT2CockpitProjectionScale;
	return vertex;
}
