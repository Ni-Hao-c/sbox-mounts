internal static partial class Titanfall2RuiCode
{
	// Byte offsets and transform indices follow each retail UI v30 descriptor.
	const string TitanHudImages = "rui/hud/crosshairs/";

	static float TitanPrimaryAlpha( Titanfall2RuiState s, int sprint ) =>
		0.75f - (s.B( sprint ) || s.B( sprint + 4 ) ? 0.55f : 0f);

	static void TitanPrimaryColor( Titanfall2RuiState s, int grapple, int amped, int output, float alpha )
	{
		if ( s.B( grapple ) ) s.F( output, 0.30498627f, 0.95598316f, 0.5775826f, 1f );
		else if ( s.B( amped ) ) s.F( output, 0.9647059f, 0.5254902f, 0.15686275f, alpha );
		else s.F( output, s.F( grapple + 4 ), s.F( grapple + 8 ), s.F( grapple + 12 ), alpha );
	}

	static void IonSplitter( Titanfall2RuiState s )
	{
		var spread = s.F( 24 ) * (CrosshairCanvasHeight / 2);
		var ads = s.F( 28 );
		var x = spread / CrosshairCanvasWidth * 0.75f + ads * 0.02f;
		var y = spread / CrosshairCanvasHeight * 0.75f + ads * 0.005f;
		var cx = s.F( 60 ) + 0.5f;
		var cy = s.F( 64 ) + 0.5f;
		s.F( 72, cx - x, cy + y, cx + x, cy - y, cy + y );
		s.Image( 92, TitanHudImages + "crosshair_arc" );
		TitanPrimaryColor( s, 44, 68, 96, TitanPrimaryAlpha( s, 36 ) );
		for ( var i = 3; i <= 6; i++ ) s.Size( i, 24, 24 );
	}

	static void RoninLeadwall( Titanfall2RuiState s )
	{
		s.F( 60, s.F( 48 ) + 0.5f, s.F( 52 ) + 0.5f );
		s.Image( 68, TitanHudImages + "titan_triple_threat_horizontal" );
		TitanPrimaryColor( s, 32, 56, 80, TitanPrimaryAlpha( s, 24 ) );
		s.Size( 3, 128f - s.F( 20 ) * 8f, 64 );
	}

	static void ScorchThermite( Titanfall2RuiState s )
	{
		var spread = s.F( 20 ) * (CrosshairCanvasHeight / 2);
		var ads = s.F( 24 );
		var turns = ads * 0.25f;
		s.F( 68, s.F( 56 ) + 0.5f, s.F( 60 ) + 0.5f, 0.5f - ads * 20f, 0.5f + ads * 20f );
		s.F( 84, turns, turns + 0.25f, turns + 0.5f, turns + 0.75f );
		s.Image( 100, TitanHudImages + "crosshair_arc" );
		TitanPrimaryColor( s, 40, 64, 112, (1f - ads) * TitanPrimaryAlpha( s, 32 ) );
		for ( var i = 3; i <= 7; i++ ) s.Size( i, 1, 1 );
		for ( var pivot = 8; pivot <= 17; pivot += 3 )
		{
			s.Size( pivot, spread, spread );
			s.Size( pivot + 1, 32, 32 );
			s.Size( pivot + 2, 32, 32 );
		}
	}

	static void Tone40mm( Titanfall2RuiState s )
	{
		TitanPrimaryColor( s, 44, 68, 96, TitanPrimaryAlpha( s, 36 ) );
		ToneSight( s, spreadOffset: 24, movementOffset: 60, anchor: 72, image: 112 );
	}

	static void ToneSight( Titanfall2RuiState s, int spreadOffset, int movementOffset, int anchor, int image )
	{
		var spread = s.F( spreadOffset ) * (CrosshairCanvasHeight / 2);
		var x = spread / CrosshairCanvasWidth * 0.75f;
		var y = spread / CrosshairCanvasHeight * 0.75f;
		var cx = 0.5f + s.F( movementOffset );
		var cy = 0.5f + s.F( movementOffset + 4 );
		s.F( anchor, cx, cy, cx - x, cy + y, cx + x, cy - y );
		s.Image( image, TitanHudImages + "crosshair_cross_sides2" );
		s.Image( image + 4, TitanHudImages + "crosshair_arc" );
		s.Size( 3, 256, 128 );
		for ( var i = 4; i <= 7; i++ ) s.Size( i, 26, 26 );
	}

	static void Tone40mmBurst( Titanfall2RuiState s )
	{
		TitanPrimaryColor( s, 52, 76, 112, TitanPrimaryAlpha( s, 44 ) );
		ToneSight( s, spreadOffset: 32, movementOffset: 68, anchor: 88, image: 144 );
		var charge = s.F( 80 );
		var ammo = s.I( 84 );
		var first = ammo < 1 ? 0f : Math.Clamp( charge / 0.025f, 0f, 1f );
		var second = ammo < 2 ? 0f : Remap( charge, 1f / 3, 2f / 3, 0, 1 );
		var third = ammo < 3 ? 0f : Remap( charge, 2f / 3, 1, 0, 1 );
		var opacity = s.F( 124 ) * s.F( 36 );
		s.F( 128, opacity, opacity * first * 1.2f, opacity * (second == 1 ? 1 : 0.5f) * 1.2f, opacity * (third == 1 ? 1 : 0.5f) * 1.2f );
		s.Image( 152, TitanHudImages + "crosshair_bullet" );
		s.F( 156, 1f - first, 1f - second, 1f - third );
		for ( var i = 8; i <= 13; i++ ) s.Size( i, 15, 40 );
	}

	static void NorthstarRailgun( Titanfall2RuiState s )
	{
		var charge = s.F( 72 );
		var stage = (int)MathF.Floor( charge * 5f ) + 1;
		var full = stage >= 6;
		var alpha = TitanPrimaryAlpha( s, 36 );
		s.F( 132, alpha );
		TitanPrimaryColor( s, 44, 68, 144, alpha );
		s.F( 160, 1f - stage * (1f / 6) );
		NorthstarMeterColor( s, charge, stage );
		if ( full ) s.F( 104, 1f + s.Random() * 0.5f, 0, 0 );
		else s.F( 104, 0.2f, 0.2f, 0.2f );
		s.F( 116, (full ? 1f : 0.25f) * alpha );

		var ads = s.F( 28 );
		var squeeze = MathF.Min( charge, 1f ) * 0.01f + (full ? 0.001f : 0f);
		var x = 0.046875f - (ads * 0.015f + squeeze);
		var y = ads * 0.04f + squeeze;
		var cx = s.F( 60 ) + 0.5f;
		var cy = s.F( 64 ) + 0.5f;
		s.F( 80, cx - x, cy, cx + x, cx, cy + 0.07962963f - y, cy + 0.055555556f - y );
		s.Image( 136, "white" );
		s.Image( 140, "rui/hud/charge_rifle/charge_rifle_meter" );
		s.Image( 164, TitanHudImages + "crosshair_rect" );
		s.Image( 168, TitanHudImages + "crosshair_small_rect" );
		s.Size( 3, 160, 160 );
		s.Size( 4, 160, 160 );
		s.Size( 5, 11, 22 );
		s.Size( 6, 22, 22 );
		for ( var i = 7; i <= 10; i++ ) s.Size( i, i % 2 == 0 ? 22 : 11, 55 );
		s.Size( 11, 160, 160 );
	}

	static void NorthstarMeterColor( Titanfall2RuiState s, float charge, int stage )
	{
		const float threshold = 1f / 6;
		if ( stage >= 6 ) { s.F( 120, 1, 1, 0 ); return; }
		if ( stage == 1 )
		{
			var grey = 0.2f + 0.5f * (charge / threshold);
			s.F( 120, grey, grey, grey );
			return;
		}
		var ratio = (charge - threshold) / (1f - threshold);
		var gb = 0.7f + 0.1f * ratio;
		s.F( 120, 0.7f + 0.3f * ratio, gb, gb );
	}
}
