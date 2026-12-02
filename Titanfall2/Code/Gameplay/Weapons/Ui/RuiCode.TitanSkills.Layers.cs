internal static partial class Titanfall2RuiCode
{
	static void TitanSmartCore( Titanfall2RuiState s )
	{
		if ( s.F( 112 ) == 0f ) return;
		var locked = s.B( 44 );
		var color = locked ? 100 : 88;
		TitanSkillColor( s, 160, color, false, false, 0.75f );
		TitanSkillColor( s, 176, color, false, false, locked ? 0.75f : 0f );
		var zoom = s.B( 120 ) ? 0f : s.F( 116 ) * 200f;
		float Left( float pixels ) => 0.5f - (pixels + zoom) / CrosshairCanvasWidth;
		float Right( float pixels ) => 0.5f + (pixels + zoom) / CrosshairCanvasWidth;
		s.F( 124, Left( 340 ), Right( 340 ), Left( 500 ), Right( 500 ) );
		s.F( 140, Right( 430 ), Left( 340 ), Right( 340 ), Left( 430 ) );
		const string folder = "rui/hud/smart_core/";
		s.Image( 156, folder + "smart_ammo_bracket" );
		s.Image( 192, folder + "smart_ammo_bracket_corner" );
		s.Image( 196, folder + "smart_ammo_bracket_corner_mirror" );
		s.Image( 200, folder + "smart_ammo_lock_image" );
		s.Image( 204, folder + "smart_ammo_measure" );
		s.Image( 208, folder + "smart_ammo_skull" );
		s.Size( 3, 320, 104 );
		s.Size( 4, 320, 104 );
		s.Size( 5, 256, 256 );
		s.Size( 6, 256, 256 );
		s.Size( 7, 56, 304 );
		s.Size( 8, 56, 304 );
		s.Size( 9, 24, 376 );
		s.Size( 10, 72, 72 );
		s.Measure( 11, 462 );
		s.Measure( 12, 480 );
		s.Size( 13, 256, 256 );
		s.Size( 14, 256, 256 );
		s.Size( 15, 24, 376 );
	}

	static void TitanIonEnergy( Titanfall2RuiState s )
	{
		var maximum = s.F( 48 );
		if ( maximum == 0f ) throw new System.IO.InvalidDataException( "ion_energy_bar requires nonzero energyMax." );
		var energy = s.F( 52 ) / maximum;
		var neededFlash = Math.Clamp( (s.F( 60 ) + 0.5f - s.Time) * 2f, 0f, 1f );
		var criticalFlash = Math.Clamp( (s.F( 64 ) + 1f - s.Time) * 2f, 0f, 1f );
		s.F( 68, criticalFlash, neededFlash, 1f - neededFlash );
		const string folder = "rui/hud/ion_energy_meter/";
		s.Image( 80, folder + "ion_bar_bg_straight" );
		s.Image( 84, folder + "ion_bar_straight_flash" );
		s.F( 88, 1f - Math.Clamp( energy + 0.02f, 0f, 1f ), 1f - s.F( 56 ) );
		s.Image( 96, folder + "ion_bar_straight" );
		s.F( 100, 1f - energy );
		for ( var i = 3; i <= 6; i++ ) s.Size( i, 272, 320 );
	}
}
