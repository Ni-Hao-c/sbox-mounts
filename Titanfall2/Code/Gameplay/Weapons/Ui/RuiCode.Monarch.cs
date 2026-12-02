internal static partial class Titanfall2RuiCode
{
	const float CrosshairCanvasWidth = 1920f;
	const float CrosshairCanvasHeight = 1080f;

	// ui(11).dll exports 210 and 230 write normalized anchors into the matching RPAK data blocks.
	static void MonarchPlus( Titanfall2RuiState s )
	{
		var spread = s.F( 0x0c ) * (CrosshairCanvasHeight / 2);
		var spreadX = spread / CrosshairCanvasWidth;
		var spreadY = spread / CrosshairCanvasHeight;
		var moveX = s.F( 0x2c );
		var moveY = s.F( 0x30 );

		void Anchor( int offset, int x, int y, float dx, float dy )
		{
			s.F( offset, x / CrosshairCanvasWidth + dx + moveX );
			s.F( offset + 4, y / CrosshairCanvasHeight + dy + moveY );
		}

		Anchor( 0x38, 956, 508, 0, -spreadY );
		Anchor( 0x40, 964, 532, 0, -spreadY );
		Anchor( 0x48, 958, 510, 0, -spreadY );
		Anchor( 0x50, 962, 530, 0, -spreadY );
		Anchor( 0x58, 956, 572, 0, spreadY );
		Anchor( 0x60, 964, 548, 0, spreadY );
		Anchor( 0x68, 958, 570, 0, spreadY );
		Anchor( 0x70, 962, 550, 0, spreadY );
		Anchor( 0x78, 928, 536, -spreadX, 0 );
		Anchor( 0x80, 952, 544, -spreadX, 0 );
		Anchor( 0x88, 930, 538, -spreadX, 0 );
		Anchor( 0x90, 950, 542, -spreadX, 0 );
		Anchor( 0x98, 992, 536, spreadX, 0 );
		Anchor( 0xa0, 968, 544, spreadX, 0 );
		Anchor( 0xa8, 990, 538, spreadX, 0 );
		Anchor( 0xb0, 970, 542, spreadX, 0 );
		s.Image( 0xb8, "white" );
		MonarchColor( s, 0x10, 0x34, 0xc0 );
	}

	static void MonarchTri( Titanfall2RuiState s )
	{
		var spread = s.F( 0x1c ) * (CrosshairCanvasHeight / 2);
		var spreadY = spread / CrosshairCanvasHeight;
		var sideX = spread / CrosshairCanvasWidth * 0.66f;
		var sideY = spreadY * 0.66f;

		s.F( 0x4c, s.F( 0x44 ) + 0.5f );
		s.F( 0x50, s.F( 0x48 ) + 0.5f );
		s.F( 0x54, 522 / CrosshairCanvasHeight - spreadY );
		s.F( 0x58, 520 / CrosshairCanvasHeight - spreadY );
		s.F( 0x5c, 924 / CrosshairCanvasWidth - sideX );
		s.F( 0x60, 547 / CrosshairCanvasHeight + sideY );
		s.F( 0x64, 922 / CrosshairCanvasWidth - sideX );
		s.F( 0x68, 548 / CrosshairCanvasHeight + sideY );
		s.F( 0x6c, 996 / CrosshairCanvasWidth + sideX );
		s.F( 0x70, 998 / CrosshairCanvasWidth + sideX );

		var alpha = MonarchColor( s, 0x20, 0x40, 0x80 );
		s.F( 0x74, s.B( 0x3c ) ? 0f : alpha );
		s.Image( 0x78, "white" );
		s.Size( 3, CrosshairCanvasWidth, CrosshairCanvasHeight );
		s.Size( 4, 8, 8 );
		s.Size( 5, 4, 4 );
		s.Size( 6, 8, 24 );
		s.Size( 7, 4, 20 );
		s.Size( 8, 24, 8 );
		s.Size( 9, 20, 4 );
		s.Size( 10, 24, 8 );
		s.Size( 11, 20, 4 );
	}

	static float MonarchColor( Titanfall2RuiState s, int ads, int ampedFlag, int output )
	{
		var dimmed = s.B( ads + 4 ) || s.B( ads + 8 );
		var alpha = 0.75f - s.F( ads ) - (dimmed ? 0.55f : 0f);
		var rgb = new Vector3( s.F( ads + 16 ), s.F( ads + 20 ), s.F( ads + 24 ) );
		var isGrappleInRange = s.B( ads + 12 );
		if ( isGrappleInRange )
		{
			rgb = new( 0.30498627f, 0.95598316f, 0.5775826f );
			alpha = 1f;
		}
		else if ( s.B( ampedFlag ) )
		{
			rgb = new( 0.9647059f, 0.5254902f, 0.15686275f );
		}

		s.F( output, rgb.x );
		s.F( output + 4, rgb.y );
		s.F( output + 8, rgb.z );
		s.F( output + 12, alpha );
		return alpha;
	}
}
