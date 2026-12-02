internal static partial class Titanfall2RuiCode
{
	// ui(11).dll exports 224–227; byte offsets belong to each matching RPAK layout.
	static void PredatorClose( Titanfall2RuiState s ) =>
		PredatorArcs( s, 0.75f, 26, team: 48, move: 60, positions: 72, image: 88, color: 96 );

	static void PredatorPowerShotClose( Titanfall2RuiState s ) =>
		PredatorArcs( s, 1f, 36, team: 44, move: 56, positions: 64, image: 96, color: 80 );

	static void PredatorArcs( Titanfall2RuiState s, float spreadScale, int size, int team, int move, int positions, int image, int color )
	{
		var spread = s.F( 24 ) * (CrosshairCanvasHeight / 2);
		var x = spread / CrosshairCanvasWidth * spreadScale;
		var y = spread / CrosshairCanvasHeight * spreadScale;
		var moveX = s.F( move );
		var moveY = s.F( move + 4 );
		s.F( positions, 0.5f - x + moveX );
		s.F( positions + 4, 0.5f + y + moveY );
		s.F( positions + 8, 0.5f + x + moveX );
		s.F( positions + 12, 0.5f - y + moveY );

		PredatorTeamColor( s, team, color, PredatorAlpha( s, 36 ) );
		s.Image( image, "rui/hud/crosshairs/crosshair_arc" );
		for ( var transform = 3; transform <= 6; transform++ ) s.Size( transform, size, size );
	}

	static void PredatorLong( Titanfall2RuiState s )
	{
		var spread = s.F( 12 ) * (CrosshairCanvasHeight / 2);
		var spreadX = spread / CrosshairCanvasWidth;
		var spreadY = spread / CrosshairCanvasHeight;
		var moveX = s.F( 40 );
		var moveY = s.F( 44 );

		void Anchor( int offset, int x, int y, float dx, float dy )
		{
			s.F( offset, x / CrosshairCanvasWidth + dx + moveX );
			s.F( offset + 4, y / CrosshairCanvasHeight + dy + moveY );
		}

		Anchor( 48, 956, 508, 0, -spreadY );
		Anchor( 56, 964, 532, 0, -spreadY );
		Anchor( 64, 958, 510, 0, -spreadY );
		Anchor( 72, 962, 530, 0, -spreadY );
		Anchor( 80, 956, 572, 0, spreadY );
		Anchor( 88, 964, 548, 0, spreadY );
		Anchor( 96, 958, 570, 0, spreadY );
		Anchor( 104, 962, 550, 0, spreadY );
		Anchor( 112, 928, 536, -spreadX, 0 );
		Anchor( 120, 952, 544, -spreadX, 0 );
		Anchor( 128, 930, 538, -spreadX, 0 );
		Anchor( 136, 950, 542, -spreadX, 0 );
		Anchor( 144, 992, 536, spreadX, 0 );
		Anchor( 152, 968, 544, spreadX, 0 );
		Anchor( 160, 990, 538, spreadX, 0 );
		Anchor( 168, 970, 542, spreadX, 0 );
		s.Image( 192, "white" );
		PredatorTeamColor( s, 28, 176, PredatorAlpha( s, 20 ) );
	}

	static void PredatorPowerShotLong( Titanfall2RuiState s )
	{
		var fraction = s.F( 20 );
		var moveX = s.F( 52 );
		var moveY = s.F( 56 );
		var x = 0.046875f - fraction * 0.025f;
		var y = 0.055555556f - fraction * 0.05f;
		s.F( 68, 0.5f - x + moveX );
		s.F( 72, 0.5f + moveY );
		s.F( 76, 0.5f + x + moveX );
		s.F( 80, 0.5f + moveX );
		s.F( 84, 0.5f + y + moveY );

		var alpha = PredatorAlpha( s, 28 );
		s.F( 88, alpha );
		if ( s.B( 36 ) ) s.F( 96, 0.30498627f, 0.95598316f, 0.5775826f, 1f );
		else if ( s.B( 60 ) ) s.F( 96, 0.9647059f, 0.5254902f, 0.15686275f, alpha );
		else PredatorTeamColor( s, 40, 96, alpha );

		s.Image( 92, "rui/hud/crosshairs/crosshair_rect" );
		s.Image( 112, "rui/hud/crosshairs/crosshair_small_rect" );
		for ( var transform = 3; transform <= 5; transform++ ) s.Size( transform, 144, 144 );
	}

	static float PredatorAlpha( Titanfall2RuiState s, int sprint ) =>
		0.75f - (s.B( sprint ) || s.B( sprint + 4 ) ? 0.55f : 0f);

	static void PredatorTeamColor( Titanfall2RuiState s, int team, int output, float alpha )
	{
		s.F( output, s.F( team ) );
		s.F( output + 4, s.F( team + 4 ) );
		s.F( output + 8, s.F( team + 8 ) );
		s.F( output + 12, alpha );
	}
}
