internal static class Titanfall2RuiRadial
{
	const int RadialImageJob = 2;
	const int RadialFlags = 0x2000;
	const float FullTurn = 360f;
	const float TopInPainterDegrees = -90f;

	// ui_ps (a84403b56d2e69e3) evaluates radius and two angular half-planes in 2*UV-1 space.
	// The shields use its white, unfeathered annulus specialization; other materials need their own shader path.
	internal static bool Supports( Titanfall2RuiState state, Titanfall2RuiAsset.Job job )
	{
		var w = job.Words;
		if ( job.Type != RadialImageJob || w.Length != 13 || w[11] != RadialFlags || state.ImageAt( w[2] ) != "white" ) return false;
		if ( !FullUnitRect( state, w, 3 ) || !FullUnitRect( state, w, 7 ) ) return false;
		var styleId = w[12] & 0xff;
		if ( styleId >= state.Asset.Styles.Length ) return false;
		var style = state.Asset.Styles[styleId];
		if ( style[0] != RadialImageJob ) return false;

		var transparentInterior = state.F( style[12] ) == 0;
		var ordinaryAlpha = state.F( style[13] ) == 1 && state.F( style[14] ) == 0;
		var circle = state.F( style[18] ) == 1 && state.F( style[19] ) == 1;
		var hardOuterEdge = state.F( style[21] ) == 0;
		return transparentInterior && ordinaryAlpha && circle && hardOuterEdge;
	}

	static bool FullUnitRect( Titanfall2RuiState state, ushort[] words, int index ) =>
		state.F( words[index] ) == 0 && state.F( words[index + 1] ) == 0
		&& state.F( words[index + 2] ) == 1 && state.F( words[index + 3] ) == 1;

	internal readonly record struct Band( float InnerRadius, float OuterRadius, float Start, float Sweep );

	internal static Band ResolveBand( float diameter, float widthFraction, float startTurns, float endTurns )
	{
		var radius = diameter * 0.5f;
		var width = Math.Clamp( widthFraction, 0f, 1f );
		var sweep = Math.Clamp( (endTurns - startTurns) * FullTurn, 0f, FullTurn );
		return new( radius * (1f - width), radius, startTurns * FullTurn + TopInPainterDegrees, sweep );
	}

	internal static void Draw( Painter painter, Titanfall2RuiState state, Titanfall2RuiAsset.Job job, Rect rect )
	{
		if ( rect.Width <= 0 || rect.Height <= 0 ) return;
		var style = state.Asset.Styles[job.Words[12] & 0xff];
		var band = ResolveBand( rect.Width, state.F( style[20] ), state.F( style[16] ), state.F( style[17] ) );
		var inside = Tint( 1 );
		var outside = Tint( 5 );

		using var scope = painter.Scope();
		painter.Stroke = Stroke.None;
		painter.Translate( rect.Center );
		painter.Scale( new Vector2( 1f, rect.Height / rect.Width ) );
		Sector( painter, band, band.Start + band.Sweep, FullTurn - band.Sweep, outside );
		Sector( painter, band, band.Start, band.Sweep, inside );

		Color Tint( int i ) => Titanfall2RuiRenderer.Linear( state.F( style[i] ), state.F( style[i + 1] ),
			state.F( style[i + 2] ), state.F( style[i + 3] ) );

	}

	static void Sector( Painter painter, Band band, float start, float sweep, Color tint )
	{
		if ( tint.a <= 0 || sweep <= 0 ) return;
		painter.Fill = Fill.Solid( tint );
		painter.Ring( Vector2.Zero, band.InnerRadius, band.OuterRadius, start, sweep );
	}
}
