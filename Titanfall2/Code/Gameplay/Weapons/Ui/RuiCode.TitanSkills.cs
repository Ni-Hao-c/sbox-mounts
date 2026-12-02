internal static partial class Titanfall2RuiCode
{
	// UI v30 layouts; offsets are the matching retail ui(11) update functions' data slots.
	internal static Action<Titanfall2RuiState> FindTitanSkill( string name ) => name switch
	{
		"crosshair_rearm" => TitanRearm,
		"crosshair_flight_core" => s => TitanRocketTriangles( s, true ),
		"crosshair_tracker_rockets" => s => TitanRocketTriangles( s, false ),
		"crosshair_circle2" => s => TitanSkillCircle( s, 48 ),
		"crosshair_circle2_small" => s => TitanSkillCircle( s, 32 ),
		"crosshair_vortex" => s => TitanShield( s, s.F( 72 ) ),
		"crosshair_heat_shield" => s => TitanShield( s, 1f - s.F( 72 ) ),
		"crosshair_lstar" => TitanShoulderRockets,
		"smart_core" => TitanSmartCore,
		"ion_energy_bar" => TitanIonEnergy,
		"tone_tracker_hud" => TitanToneTracker,
		_ => null
	};

	static void TitanSkillColor( Titanfall2RuiState s, int output, int team, bool grapple, bool amped, float alpha )
	{
		if ( grapple ) s.F( output, 0.30498627f, 0.95598316f, 0.5775826f, 1f );
		else if ( amped ) s.F( output, 0.9647059f, 0.5254902f, 0.15686275f, alpha );
		else s.F( output, s.F( team ), s.F( team + 4 ), s.F( team + 8 ), alpha );
	}

	static void TitanSkillCircle( Titanfall2RuiState s, float diameter )
	{
		var alpha = s.B( 32 ) || s.B( 36 ) ? 0.41250002f : 0.75f;
		var aim = s.F( 20 );
		s.F( 76, alpha );
		TitanSkillColor( s, 80, 44, s.B( 40 ), s.B( 64 ), (1f - aim) * alpha );
		s.Image( 96, "rui/hud/crosshairs/crosshair_circle" );
		s.F( 68, s.F( 56 ) + 0.5f, s.F( 60 ) + 0.5f );
		var size = diameter - aim * 16f;
		s.Size( 3, size, size );
	}

	static void TitanShoulderRockets( Titanfall2RuiState s )
	{
		var spread = s.F( 24 ) * 540f;
		var x = spread / CrosshairCanvasWidth;
		var y = spread / CrosshairCanvasHeight;
		var moveX = s.F( 60 );
		var moveY = s.F( 64 );
		s.F( 72, 0.5f - x + moveX, 0.5f + y + moveY, 0.5f + x + moveX, 0.5f - y + moveY );
		var fade = s.B( 36 ) || s.B( 40 ) ? 0.55f : 0f;
		TitanSkillColor( s, 96, 48, s.B( 44 ), s.B( 68 ), 0.75f - s.F( 28 ) - fade );
		s.Image( 88, "rui/hud/crosshairs/crosshair_arc" );
		for ( var i = 3; i <= 6; i++ ) s.Size( i, 20f, 20f );
	}

	static void TitanRocketTriangles( Titanfall2RuiState s, bool flight )
	{
		var fade = s.B( 44 ) || s.B( 48 ) ? 0.55f : 0f;
		TitanSkillColor( s, 96, 56, s.B( 52 ), s.B( 76 ), 0.75f - fade );
		var x = s.F( 32 ) * 540f / CrosshairCanvasWidth;
		s.F( 80, 0.5f + x + s.F( 68 ), 0.5f + s.F( 72 ) );
		var image = flight ? "rui/hud/crosshairs/crosshair_triangle_afterburner" : "rui/hud/crosshairs/crosshair_triangle";
		s.Image( 88, image );
		s.Image( 92, image + "_shadow" );
		var first = flight ? 8 : 9;
		var last = flight ? 19 : 23;
		for ( var i = 3; i < first; i++ ) s.Size( i, 1f, 1f );
		var anchor = flight ? 200f - 50f * s.F( 36 ) : 140f;
		var triangle = flight ? 64f : 32f;
		for ( var i = first; i <= last; i += 3 )
		{
			s.Size( i, anchor, anchor );
			s.Size( i + 1, triangle, triangle );
			s.Size( i + 2, triangle, triangle );
		}
	}

	static void TitanShield( Titanfall2RuiState s, float fraction )
	{
		var fade = s.B( 36 ) || s.B( 40 ) ? 0.55f : 0f;
		TitanSkillColor( s, 112, 48, false, s.B( 68 ), 0.75f - fade );
		var arc = fraction * 0.16f;
		s.F( 80, 0.5f + s.F( 60 ), 0.5f + s.F( 64 ), -arc, arc );
		s.F( 96, 0.33f - arc, 0.33f + arc, 0.66f - arc, 0.66f + fraction * 0.17f );
		s.Image( 128, "white" );
		for ( var i = 3; i <= 5; i++ ) s.Size( i, 102f, 102f );
		for ( var i = 6; i <= 8; i++ ) s.Size( i, 100f, 100f );
	}

	static void TitanRearm( Titanfall2RuiState s )
	{
		var progress = s.F( 88 );
		s.F( 96, progress > 0f ? 0.8f : 0f );
		s.Image( 100, "rui/menu/common/loadout_button_medium_bg" );
		s.Image( 104, "white" );
		s.Text( 112, s.Localize( "#WPN_TITANABILITY_REARM_PROGRESS_BAR" ) );
		s.Size( 3, 240f, 34f );
		s.Size( 4, 228f, 8f );
		s.Size( 5, progress * 216f, 5f );
		s.Measure( 6, 126 );
	}
}
