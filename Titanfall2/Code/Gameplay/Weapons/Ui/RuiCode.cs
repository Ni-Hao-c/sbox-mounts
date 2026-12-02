/// <summary>
/// Ported retail Titanfall 2 RUI update functions (from r2/paks/Win64/ui(11).dll).
/// Each function populates a Titanfall2RuiState data block from bound arguments and elapsed time.
/// </summary>
internal static partial class Titanfall2RuiCode
{
	internal static bool Has( string name ) => Find( name ) is not null;

	internal static Action<Titanfall2RuiState> Find( string name ) => name?.ToLowerInvariant() switch
	{
		"crosshair_40mm" => Tone40mm,
		"crosshair_40mm_burst" => Tone40mmBurst,
		"crosshair_ion" => IonSplitter,
		"crosshair_leadwall" => RoninLeadwall,
		"crosshair_scorch" => ScorchThermite,
		"crosshair_titan_sniper" => NorthstarRailgun,
		"crosshair_plus" => MonarchPlus,
		"crosshair_tri" => MonarchTri,
		"crosshair_titan_predator_close_range" => PredatorClose,
		"crosshair_titan_predator_long_range" => PredatorLong,
		"crosshair_titan_predator_power_shot_close" => PredatorPowerShotClose,
		"crosshair_titan_predator_power_shot_long" => PredatorPowerShotLong,
		"r101_ammo_counter" => R101,
		"kraber_ammo_counter" => s => Rounds( s, new( 0x28, 0x2c, 0x34, 0x70, -1, 0x3c, 0x40, 0x50, 0x68, 0x64, 0x6c, 0x38, 0x74, 0x78, 0x80, 0x60 ),
				Blue, Orange, Red, true, 3.984375f, (7, 6.984375f), "models/weapons/attachments/50cal_bullet_C_Black", "models/weapons/attachments/50cal_bullet_C" ),
		"rspn101_dmr_ammo_counter" => s => Rounds( s, new( 0x28, 0x2c, 0x34, 0x70, -1, 0x3c, 0x40, 0x50, 0x68, 0x64, 0x6c, 0x38, 0x74, 0x78, 0x80, 0x60 ),
				Blue, Orange, Red, true, 5.984375f, (10, 9.984375f), "models/weapons/attachments/50cal_bullet_C_Black", "models/weapons/attachments/50cal_bullet_C" ),
		"mastiff_ammo_counter" => s => Rounds( s, new( 0x38, 0x3c, 0x44, 0x80, 0x84, 0x4c, 0x50, 0x60, 0x78, 0x7c, 0x74, 0x48, 0x88, 0x8c, 0x94, 0x70 ),
				Blue, Orange, Red, true, 3.984375f, (6, 5.984375f), "rui/noise_uniform", "models/weapons/attachments/Shotgun_Shell_C" ),
		"w1128_ammo_counter" => s => Rounds( s, new( 0x38, 0x3c, 0x44, 0x80, 0x84, 0x4c, 0x50, 0x60, 0x78, 0x7c, 0x74, 0x48, 0x88, 0x8c, 0x94, 0x70 ),
				Blue, new( 0.577582598f, 0.215861f, 0, 1 ), new( 0.577582598f, 0, 0, 1 ), true, 5.984375f, (10, 9.984375f), "rui/noise_uniform", "models/weapons/attachments/Shotgun_Shell_C" ),
		"r97_ammo_counter" => s => Magazines( s, new( 0x50, 0x54, 0x58, 0x88, 0x60, 0x70, 0x9c, 0x90, 0x84, 0x8c, 0x98, 0xa0, 0x80 ), 0.25f,
				"models/weapons/attachments/50cal_bullet_Tinyist" ),
		"spitfire_ammo_counter" => s => Magazines( s, new( 0x64, 0x68, 0x6c, 0x7c, 0x80, 0x90, 0xb0, 0xa4, 0x78, 0xa0, 0xac, 0xb4, 0x74 ), 0.2f,
				"models/weapons/attachments/50cal_bullet_C" ),
		"alternator_ammo_counter" => Alternator,
		"re45_ammo_counter" => Re45,
		"p2011_ammo_counter" => P2011,
		"car_smg_ammo_counter_small" => CarSmall,
		"car_smg_ammo_counter" => Car,
		"volt_ammo_counter" => Volt,
		"doubletake_ammo_counter" => DoubleTake,
		"b3wing_ammo_counter" => Wingman,
		"hemlok_esaw_ammo_counter" => Devotion,
		"mk6_ammo_counter" => Mk6,
		"g2a4_ammo_counter" => G2,
		"hemlok_bfr_ammo_counter" => Hemlok,
		"r101_sights" => R101Sights,
		"alternator_reticle" => s => Dot( s, 0x38, 0x1c, 0x30, "models/weapons/attachments/cqb_dot_front_col", 0x34, "rui/noise_uniform",
				new Vector3( 1.5f, 0.1f, 0.1f ) * 6, 0x20, 1 ),
		"diamond_reticle_rear" => s => Dot( s, 0x38, 0x1c, 0x30, "models/weapons/attachments/diamond_reticle_rear", 0x34, "rui/noise_multires",
				new Vector3( 4, 0.15f, 0.15f ), 0x20, 0.05f ),
		"spitfire_crosshair" => s => Dot( s, 0x40, 0x24, 0x28, "models/weapons/attachments/cqb_dot_front_col", 0x2c, "rui/noise_multires",
				new Vector3( 0.25f, 1, 1.5f ) * 4, 0x30, 1 ),
		"sa3_crosshair" => s => Dot( s, 0x40, 0x24, 0x28, "models/weapons/attachments/cqb_dot_front_col", 0x2c, "rui/noise_multires",
				new Vector3( 4, 0.15f, 0.15f ) * 9, 0x30, 9 * 0.025f * s.F( 0x24 ) ),
		"g2a4_sights" => G2Sights,
		"vinson_sights" => FlatlineSights,
		"mastiff_horseshoe" => MastiffSights,
		"p2011_green_sights" => s =>
			{
				var vis = s.F( 0x10 );
				s.Image( 0x14, "models/weapons/attachments/pistol_reticle_dot" );
				s.F( 0x20, 0, 10 * vis, 0, vis, 10 * vis, 10 * vis, 10 * vis, vis );
			},
		"re45_diopter" => s =>
			{
				var vis = s.F( 0x28 );
				s.F( 0x54, s.Random() );
				s.Image( 0x2c, "models/weapons/attachments/pistol_reticle_dot_ring" );
				s.Image( 0x50, "rui/noise_uniform" );
				s.F( 0x30, 10 * vis, 0, 0, 0.05f * vis );
				s.Image( 0x58, "models/weapons/attachments/holo_reflex_reticle_front_col" );
				s.F( 0x40, 10 * vis, 0, 0, vis );
			},
		"volt_sights" => VoltSights,
		"r97_reticle" => R97Sights,
		"vinson_bar" => FlatlineBar,
		"aog_multi_reticles" => AogSights,
		"doubletake_reticle_doublev" => DoubleTakeSights,
		"aog_ammo_counter" => Aog,
		"aog_ammo_counter_lstar" => Aog,
		"w1128_upper_ammo_counter" => W1128Upper,
		"sa3_ammo_counter" => s => Rounds( s, new( 0x34, 0x38, -1, 0x7c, 0x80, 0x48, 0x50, 0x60, 0x74, 0x78, 0x70, 0x44, 0x84, 0x88, 0x90, 0x4c ),
				Blue, Orange, Red, false, -1, null, "rui/noise_uniform", "models/weapons/attachments/Shotgun_Shell_C" ),
		"lstar_screens" => LStar,
		"tracker_reticle" => s =>
		{
			var vis = s.F( 0x40 ) * 1.25f;
			s.F( 0x4c, s.Random() );
			var glow = Glow( s );
			var alpha = s.F( 0x40 ) * 0.025f;
			s.Image( 0x44, "models/weapons/attachments/double_take_tracker_reticle" );
			s.Image( 0x48, "rui/noise_uniform" );
			s.F( 0x50, 3 * glow * 4 * vis, 3 * glow * 0.15f * vis, 3 * glow * 0.15f * vis, 3 * alpha * vis );
			s.Image( 0x60, "models/weapons/attachments/double_take_milspec_visible" );
			s.Image( 0x64, "models/weapons/attachments/double_take_milspec" );
		},
		var key => FindTitanSkill( key ),
	};

	static float Fraction( Titanfall2RuiState s, int ammo, int clip ) => s.I( ammo ) / Math.Max( (float)s.I( clip ), 1 );
	static float Flash( Titanfall2RuiState s ) => Math.Max( 0, 1 - (1 - Titanfall2RuiState.Frac( s.Time * 2 )) * 4 ) * 2;
	static float Bleed( Titanfall2RuiState s ) => Math.Max( 0, 1 - (1 - Titanfall2RuiState.Frac( s.Time * 200 )) * 0.2f );
	static float Glow( Titanfall2RuiState s ) => s.Random() * 0.396172404f + 0.603827536f;
	static float Wave( float turns ) => MathF.Sin( turns * MathF.Tau );
	static float Remap( float x, float a, float b, float c, float d ) => c + (d - c) * Math.Clamp( b == a ? 0 : (x - a) / (b - a), 0, 1 );

	static readonly Vector4 Blue = new( 0.242281452f, 0.830771f, 0.99999994f, 1 ),
		Orange = new( 0.99999994f, 0.215861f, 0.0512694195f, 1 ),
		Red = new( 0.99999994f, 0.064803f, 0.0512694195f, 1 );

	readonly record struct RoundSlots( int Ammo, int Clip, int Vis, int Fraction, int Random, int Level, int Color, int Panel, int Count,
		int Back, int Front, int FrontAlpha, int Bleed, int Scroll, int Warning, int WarningAlpha );

	static void Rounds( Titanfall2RuiState s, RoundSlots o, Vector4 high, Vector4 mid, Vector4 low, bool flashes, float count, (int Clip, float Count)? special,
		string back, string front )
	{
		var fraction = Fraction( s, o.Ammo, o.Clip );
		s.F( o.Fraction, fraction );
		if ( o.Random >= 0 ) s.F( o.Random, s.Random() );
		float warning = 2;
		Vector4 color;
		if ( fraction > 0.33f )
		{
			warning = 0;
			var midState = fraction < 0.6f;
			s.F( o.Level, midState ? 3f : 1f );
			color = midState ? mid : high;
		}
		else
		{
			s.F( o.Level, 4f );
			color = low;
			if ( flashes )
			{
				var spike = Math.Max( 0, 1 - (1 - Titanfall2RuiState.Frac( s.Time * 2 )) * 4 );
				warning = 1 - Math.Min( 2 - spike * 2, 1 );
			}
		}
		s.F( o.Color, color.x, color.y, color.z, color.w );
		var bleed = Bleed( s );
		s.F( o.Scroll, s.Time * 10 );
		if ( count >= 0 ) s.F( o.Count, special is { } sp && s.I( o.Clip ) == sp.Clip ? sp.Count : count );
		else s.F( o.Count, s.I( o.Clip ) - 0.015625f );
		s.Image( o.Back, back );
		s.Image( o.Front, front );
		var level = s.F( o.Level );
		s.F( o.FrontAlpha, level * 0.25f );
		s.Image( o.Bleed, "models/weapons/attachments/hemlok_panel_bleed" );
		s.F( o.Scroll + 4, s.F( o.Scroll ) + 1 );
		var flicker = s.Random() * 0.15f;
		s.F( o.Panel, bleed * color.x * flicker, bleed * color.y * flicker, bleed * color.z * flicker, bleed * color.w * flicker );
		s.Image( o.Warning, "models/weapons/attachments/whiteMult" );
		s.F( o.WarningAlpha, warning * 0.5f * level * (o.Vis >= 0 ? s.F( o.Vis ) : 1) );
	}

	readonly record struct MagazineSlots( int Ammo, int Clip, int Clips, int Fraction, int Color, int Panel, int Magazines, int Scroll,
		int Round, int Bleed, int Magazine, int Warning, int WarningAlpha );

	static void Magazines( Titanfall2RuiState s, MagazineSlots o, float low, string round )
	{
		var fraction = Fraction( s, o.Ammo, o.Clip );
		s.F( o.Fraction, fraction );
		float level, warning = 0;
		Vector4 color;
		if ( fraction > low ) (level, color) = fraction >= 0.6f ? (1f, Blue) : (2f, Orange);
		else
		{
			(level, color) = (3f, Red);
			var spike = Math.Max( 0, 1 - (1 - Titanfall2RuiState.Frac( s.Time * 1.66666663f )) * 3.33333325f );
			warning = 1 - Math.Min( 2 - spike * 2, 1 );
		}
		s.F( o.Color, color.x, color.y, color.z, color.w );
		s.F( o.Magazines, s.I( o.Clips ) * 0.113537118f );
		var bleed = Bleed( s );
		s.F( o.Scroll, s.Time * 10 );
		s.Image( o.Round, round );
		s.Image( o.Bleed, "models/weapons/attachments/hemlok_panel_bleed" );
		s.F( o.Scroll + 4, s.F( o.Scroll ) + 1 );
		var flicker = s.Random() * 0.15f;
		s.F( o.Panel, bleed * color.x * flicker, bleed * color.y * flicker, bleed * color.z * flicker, bleed * color.w * flicker );
		s.Image( o.Magazine, "models/weapons/attachments/ammo_counter_mag_col" );
		s.Image( o.Warning, "models/weapons/attachments/whiteMult" );
		s.F( o.WarningAlpha, warning * 0.5f * level );
	}

	static void Alternator( Titanfall2RuiState s )
	{
		s.F( 0x38, s.Time * 10 );
		var bleed = Bleed( s );
		var fraction = Fraction( s, 0x1c, 0x20 );
		s.F( 0x54, fraction );
		var (level, color) = fraction <= 0.3f ? (3f, new Vector3( 0.99999994f, 0.0648030266f, 0.0512694195f ))
			: fraction < 0.7f ? (2f, new Vector3( 0.99999994f, 0.215860754f, 0.0512694195f )) : (1f, new Vector3( 0.242281452f, 0.830770671f, 0.99999994f ));
		s.Image( 0x34, "models/weapons/attachments/hemlok_panel_bleed" );
		s.F( 0x3c, s.F( 0x38 ) + 1 );
		var flicker = s.Random() * 0.15f;
		s.F( 0x40, 3 * flicker, 0, 0, bleed * flicker );
		s.Image( 0x50, "white" );
		s.F( 0x28, 4 * color.x * level, 4 * color.y * level, 4 * color.z * level );
	}

	static void Re45( Titanfall2RuiState s )
	{
		var fraction = Fraction( s, 0x3c, 0x40 );
		float level, warning = 2;
		Vector4 color;
		if ( fraction > 0.33f )
		{
			warning = 0;
			(level, color) = fraction >= 0.51f ? (1f, Blue) : (2f, new Vector4( 0.577582598f, 0.215861f, 0, 1 ));
		}
		else
		{
			(level, color) = (3f, new Vector4( 0.577582598f, 0, 0, 1 ));
			var spike = Math.Max( 0, 1 - (1 - Titanfall2RuiState.Frac( s.Time * 2 )) * 4 );
			warning = 1 - Math.Min( 2 - spike * 2, 1 );
		}
		s.F( 0x70, color.x, color.y, color.z, color.w );
		s.F( 0x9c, s.Time * 10 );
		var bleed = Bleed( s );
		s.Image( 0x6c, "models/weapons/attachments/white_solid" );
		s.Image( 0x90, "models/weapons/attachments/pulse_lmg_ammo_lines" );
		s.F( 0x94, 1 - fraction + 0.01f );
		s.F( 0x64, bleed * 0.85f );
		s.Image( 0x98, "models/weapons/attachments/hemlok_panel_bleed" );
		s.F( 0xa0, s.F( 0x9c ) + 1 );
		var flicker = s.Random() * 0.15f;
		s.F( 0x80, bleed * color.x * flicker, bleed * color.y * flicker, bleed * color.z * flicker, bleed * color.w * flicker );
		s.Image( 0xa4, "models/weapons/attachments/whiteMult" );
		s.F( 0x68, warning * 0.15f * level );
	}

	static void P2011( Titanfall2RuiState s )
	{
		s.F( 0x80, 0f );
		var fraction = Fraction( s, 0x4c, 0x50 );
		float flash = 0;
		Vector4 color = new( 0.05f, 0.06f, 0.06f, 1 );
		if ( fraction != 0 )
		{
			if ( fraction <= 0.33f )
			{
				color = new( 0.577582598f, 0, 0, 1 );
				var spike = Flash( s );
				s.F( 0x80, Math.Min( 2 - spike, 1 ) );
				flash = Math.Min( spike, 1 ) * 6;
			}
			else color = fraction >= 0.51f ? Blue : new Vector4( 0.577582598f, 0.215861f, 0, 1 );
		}
		s.F( 0x70, color.x, color.y, color.z, color.w );
		s.F( 0xb8, s.Time * 10 );
		var bleed = Bleed( s );
		s.F( 0xac, s.I( 0x50 ) == 16 ? 0.65f : 0.5f );
		s.F( 0x84, flash * 2 );
		s.Text( 0xa0, s.I( 0x4c ).ToString() );
		s.Image( 0x8c, "models/weapons/attachments/white_solid" );
		s.Image( 0xa8, "models/weapons/attachments/pulse_lmg_ammo_lines" );
		s.F( 0xb0, 1 - fraction + 0.01f );
		s.F( 0x88, bleed * 0.85f );
		s.Image( 0xb4, "models/weapons/attachments/hemlok_panel_bleed" );
		s.F( 0xbc, s.F( 0xb8 ) + 1 );
		var flicker = s.Random() * 0.15f;
		s.F( 0x90, bleed * color.x * flicker, bleed * color.y * flicker, bleed * color.z * flicker, bleed * color.w * flicker );
		s.Measure( 5, 0 );
	}

	static void CarSmall( Titanfall2RuiState s )
	{
		var fraction = Fraction( s, 0x38, 0x3c );
		s.F( 0x8c, fraction );
		var (level, color) = fraction <= 0.33f ? (3f, new Vector3( 0.99999994f, 0.0648030266f, 0.0512694195f ))
			: fraction < 0.6f ? (2f, new Vector3( 0.99999994f, 0.215860754f, 0.0512694195f )) : (1f, new Vector3( 0.242281452f, 0.830770671f, 0.99999994f ));
		var vis = s.F( 0x44 );
		var hip = 1 - vis;
		s.F( 0x80, s.Random() );
		s.Image( 0x48, "models/weapons/attachments/holo_reflex_reticle_front_col" );
		s.Image( 0x4c, "rui/noise_multires" );
		s.F( 0x50, vis, vis, 3 * vis, vis );
		s.Image( 0x84, "models/weapons/attachments/hcog_reticle_field_emitter_col" );
		s.F( 0x60, 2 * vis, 6 * vis, 11 * vis, 0.5f * vis );
		s.Image( 0x88, "models/weapons/attachments/whiteMult" );
		s.F( 0x70, 2 * color.x * level * hip, 2 * color.y * level * hip, 2 * color.z * level * hip, hip );
	}

	static (float Level, Vector4 Color, float Pulse, float Blink) CountState( Titanfall2RuiState s, float fraction )
	{
		if ( fraction > 0.33f ) return fraction < 0.6f ? (2, Orange, 0, 0) : (1, Blue, 0, 0);
		var spike = Flash( s );
		return (3, Red, Math.Min( spike, 1 ) * 6, Math.Min( 2 - spike, 1 ));
	}

	static void Car( Titanfall2RuiState s )
	{
		s.Text( 0x58, s.I( 0x24 ).ToString() );
		var fraction = Fraction( s, 0x24, 0x28 );
		var (level, color, pulse, blink) = CountState( s, fraction );
		s.F( 0x34, level );
		s.F( 0x38, blink );
		s.F( 0x40, color.x, color.y, color.z, color.w );
		s.F( 0x3c, pulse * 2 );
		var bleed = Bleed( s );
		s.Image( 0x60, "models/weapons/attachments/hemlok_panel_bleed" );
		s.F( 0x64, s.Time * 10 * 0.25f );
		s.F( 0x68, s.F( 0x64 ) + 1 );
		s.F( 0x50, s.Random() * bleed * 0.05f );
		s.Image( 0x6c, "models/weapons/attachments/whiteMult" );
		s.F( 0x54, (fraction > 0.33f ? 0 : 1 - blink) * 0.5f * level );
		s.Measure( 6, 0 );
	}

	static void Volt( Titanfall2RuiState s )
	{
		s.Text( 0x70, s.I( 0x3c ).ToString() );
		s.F( 0x90, s.Random() );
		s.F( 0x7c, s.Time * 10 );
		var bleed = Bleed( s );
		var fraction = Fraction( s, 0x3c, 0x40 );
		var (level, color, pulse, blink) = CountState( s, fraction );
		s.F( 0x44, level );
		s.F( 0x48, blink );
		s.F( 0x50, color.x, color.y, color.z, color.w );
		s.F( 0x4c, pulse * 2 );
		s.Image( 0x78, "models/weapons/attachments/hemlok_panel_bleed" );
		s.F( 0x80, s.F( 0x7c ) + 1 );
		var flicker = s.Random() * 0.15f;
		s.F( 0x60, 0, 3 * flicker, 3 * flicker, bleed * 0.5f * flicker );
		s.Image( 0x84, "models/weapons/attachments/bright_reticle_field_emitter_col" );
		s.Image( 0x88, "rui/noise_multires" );
		s.F( 0x8c, fraction * 0.4f );
		s.Measure( 5, 0 );
	}

	static void DoubleTake( Titanfall2RuiState s )
	{
		var fraction = Fraction( s, 0x24, 0x28 );
		s.Text( 0x58, (s.I( 0x24 ) / 2).ToString() );
		var (level, color, pulse, blink) = CountState( s, fraction );
		s.F( 0x34, level );
		s.F( 0x38, blink );
		s.F( 0x40, color.x, color.y, color.z, color.w );
		s.F( 0x3c, blink * 0.5f );
		s.F( 0x50, pulse * 2 );
		s.Image( 0x60, "models/weapons/attachments/whiteMult" );
		s.F( 0x54, (fraction > 0.33f ? 0 : 1 - blink) * 0.5f * level );
		s.Measure( 3, 0 );
		s.Measure( 4, 0x12 );
	}

	static void Wingman( Titanfall2RuiState s )
	{
		s.F( 0x44, 0f );
		var fraction = Fraction( s, 0x20, 0x24 );
		float pulse = 0;
		Vector4 color = new( 0.05f, 0.06f, 0.06f, 1 );
		if ( fraction != 0 )
		{
			if ( fraction <= 0.33f )
			{
				color = new( 0.577582598f, 0, 0, 1 );
				var spike = Flash( s );
				s.F( 0x44, Math.Min( 2 - spike, 1 ) );
				pulse = Math.Min( spike, 1 ) * 6;
			}
			else color = fraction >= 0.51f ? Blue : new Vector4( 0.577582598f, 0.215861f, 0, 1 );
		}
		s.F( 0x50, color.x, color.y, color.z, color.w );
		s.F( 0x48, pulse * 2 );
		s.Text( 0x60, s.I( 0x20 ).ToString() );
		s.Measure( 3, 0 );
	}

	static void Devotion( Titanfall2RuiState s )
	{
		var fraction = Fraction( s, 0xa0, 0xa4 );
		s.F( 0xdc, fraction );
		s.Text( 0xd0, s.I( 0xa0 ).ToString() );
		float pulse = 0;
		Vector3 color;
		if ( fraction > 0.25f )
			color = fraction >= 0.5f ? new( 0.242281452f, 0.830770671f, 0.99999994f ) : new( 0.577582598f, 0.215860754f, 0 );
		else
		{
			pulse = Math.Min( Flash( s ), 1 ) * 6;
			color = new( 0.577582598f, 0, 0 );
		}
		var bright = s.F( 0xac ) != 0 ? 0.75f : 1.2f;
		s.F( 0xb0, 1.5f * color.x, 1.5f * color.y, 1.5f * color.z, pulse * 2 );
		s.Image( 0xcc, "white" );
		s.Image( 0xd8, "models/weapons/attachments/scanlines" );
		s.F( 0xc0, bright * color.x, bright * color.y, bright * color.z );
		s.Measure( 17, 0 );
	}

	static void Mk6( Titanfall2RuiState s )
	{
		s.Text( 0xb8, s.I( 0x68 ).ToString() );
		var fraction = Fraction( s, 0x68, 0x6c );
		s.F( 0xc8, fraction );
		var (level, color, pulse, blink) = CountState( s, fraction );
		s.F( 0x84, blink );
		s.F( 0x90, color.x, color.y, color.z, color.w );
		s.F( 0xe0, s.I( 0x70 ) * 0.113537118f );
		s.F( 0xd4, s.Time * 10 );
		var bleed = Bleed( s );
		s.Image( 0xb4, "models/weapons/attachments/whiteMult" );
		s.F( 0x78, level * color.x, level * color.y, level * color.z );
		s.F( 0x8c, pulse * 2 );
		s.F( 0x88, blink * 0.5f );
		s.Image( 0xc0, "models/weapons/attachments/50cal_bullet" );
		s.Image( 0xc4, "models/weapons/attachments/50cal_bullet_C" );
		s.F( 0xcc, fraction * 2 );
		s.Image( 0xd0, "models/weapons/attachments/hemlok_panel_bleed" );
		s.F( 0xd8, s.F( 0xd4 ) + 1 );
		var flicker = s.Random() * 0.15f;
		s.F( 0xa0, bleed * color.x * flicker, bleed * color.y * flicker, bleed * color.z * flicker, bleed * color.w * flicker );
		s.Image( 0xdc, "models/weapons/attachments/ammo_counter_mag_col" );
		s.F( 0xb0, (fraction > 0.33f ? 0 : 1 - blink) * 0.5f );
		s.Measure( 12, 0x54 );
	}

	static void G2( Titanfall2RuiState s )
	{
		s.Text( 0x140, s.I( 0x5c ).ToString() );
		var fraction = Fraction( s, 0x5c, 0x60 );
		s.F( 0x150, fraction );
		float level, warning = 0;
		Vector4 color;
		if ( fraction > 0.3f ) (level, color) = fraction >= 0.51f ? (1f, Blue) : (2f, Orange);
		else
		{
			(level, color) = (3f, Red);
			var spike = Math.Max( 0, 1 - (1 - Titanfall2RuiState.Frac( s.Time * 2 )) * 4 );
			warning = 1 - Math.Min( 2 - spike * 2, 1 );
		}
		s.F( 0x120, color.x, color.y, color.z, color.w );
		var vis = s.F( 0x58 );
		var hip = 1 - vis;
		s.F( 0x84, hip );
		s.F( 0x15c, s.I( 0x64 ) * 0.113537118f );
		s.Image( 0xfc, "models/weapons/attachments/whiteMult" );
		s.F( 0x6c, hip );
		s.F( 0xa0, hip * 0.05f );
		s.F( 0x68, -vis );
		s.F( 0xd0, 0, 3 * hip, 0, 0.1f * hip );
		s.F( 0x94, 0.22f - vis );
		s.F( 0xe0, 0, 0, 6 * hip, 0.04f * hip );
		s.F( 0xc0, 0.75f * hip, 0.75f * hip, 0.75f * hip, hip );
		s.F( 0x98, 0.2f - vis );
		s.F( 0x9c, 0.21f - vis );
		s.Image( 0x148, "models/weapons/attachments/50cal_bullet" );
		s.F( 0xa4, hip * 0.5f );
		s.F( 0x70, 0.12109375f - vis, 0.27734375f - vis, 0.31640625f - vis, 0.47265625f - vis );
		s.Image( 0x14c, "models/weapons/attachments/50cal_bullet_C" );
		s.F( 0xa8, 2 * color.x, 2 * color.y, 2 * color.z );
		s.F( 0x154, fraction * 2 );
		s.F( 0xb4, 4 * color.x, 4 * color.y, 4 * color.z );
		s.Image( 0x158, "models/weapons/attachments/ammo_counter_mag_col" );
		s.F( 0xf0, hip * 0.65f );
		s.F( 0x80, 0.078125f - vis );
		s.F( 0x100, hip, hip, hip, 0.5f * hip );
		s.F( 0x110, color.x * hip, color.y * hip, color.z * hip, warning * 2 * level * hip );
		s.Image( 0x160, "models/weapons/attachments/50cal_bullet_Tiny_Black" );
		s.F( 0x88, hip + 0.25f, hip + 0.5f );
		s.Image( 0x164, "models/weapons/attachments/50cal_bullet_Tiny" );
		s.F( 0xf4, vis * 1.5f, vis * 3 );
		s.F( 0x90, hip + 1 );
		s.F( 0x130, 1.5f * color.x * vis, 1.5f * color.y * vis, 1.5f * color.z * vis, warning * level * vis );
		s.Measure( 16, 0x54 );
		s.Measure( 17, 0x66 );
		s.Measure( 18, 0x78 );
	}

	static void Hemlok( Titanfall2RuiState s )
	{
		var fraction = Fraction( s, 0x94, 0x98 );
		s.F( 0x138, fraction );
		s.Text( 0xc8, s.I( 0x94 ).ToString() );
		float level, pulse = 0, blink = 0, warning = 0;
		Vector4 color;
		if ( fraction > 0.33f ) (level, color) = fraction >= 0.5f ? (1f, Blue) : (2f, new Vector4( 0.577582598f, 0.215861f, 0, 1 ));
		else
		{
			(level, color) = (3f, new Vector4( 0.577582598f, 0, 0, 1 ));
			var spike = Flash( s );
			pulse = Math.Min( spike, 1 ) * 6;
			blink = Math.Min( 2 - spike, 1 );
			warning = 1 - blink;
		}
		s.F( 0xd0, color.x, color.y, color.z, color.w );
		s.F( 0x124, s.I( 0x9c ) * 0.125f );
		var bleed = Bleed( s );
		s.F( 0x128, bleed );
		s.F( 0x150, s.Time * 10 );
		s.F( 0xa4, 1.5f * color.x, 1.5f * color.y, 1.5f * color.z, blink * 0.577582598f );
		s.F( 0xb4, pulse * 2 );
		s.Image( 0x120, "models/weapons/attachments/ammo_counter_mag_col" );
		s.Image( 0x12c, "models/weapons/attachments/hemlok_twisty" );
		s.F( 0xe0, bleed * color.x * 0.85f, bleed * color.y * 0.85f, bleed * color.z * 0.85f, bleed * color.w * 0.85f );
		s.F( 0xa0, s.Time / (fraction + 0.1f) );
		s.Image( 0x130, "models/weapons/attachments/hemlok_ammo_backer" );
		s.F( 0xf0, 0.45f * color.x, 0.45f * color.y, 0.45f * color.z, 0.45f * color.w );
		s.Image( 0x134, "models/weapons/attachments/hemlok_ammo_count" );
		s.F( 0xb8, level * color.x, level * color.y, level * color.z );
		s.Image( 0x13c, "models/weapons/attachments/hemlok_3x_burst" );
		s.Image( 0x140, "models/weapons/attachments/hemlok_star_burst" );
		s.F( 0x100, bleed * color.x * 0.75f, bleed * color.y * 0.75f, bleed * color.z * 0.75f, bleed * color.w * 0.75f );
		s.Image( 0x144, "models/weapons/attachments/hemlok_travel_bar" );
		s.F( 0x148, fraction * 1.1f );
		s.Image( 0x14c, "models/weapons/attachments/hemlok_panel_bleed" );
		s.F( 0x154, s.F( 0x150 ) + 1 );
		var flicker = s.Random() * 0.15f;
		s.F( 0xc4, warning * 0.5f );
		s.F( 0x110, bleed * color.x * flicker, bleed * color.y * flicker, bleed * color.z * flicker, bleed * color.w * flicker );
		s.Measure( 15, 0 );
	}

	static void Dot( Titanfall2RuiState s, int random, int vis, int imageAt, string image, int noiseAt, string noise, Vector3 color, int colorAt, float alpha )
	{
		s.F( random, s.Random() );
		var glow = Glow( s );
		var zoom = s.F( vis );
		s.Image( imageAt, image );
		s.Image( noiseAt, noise );
		s.F( colorAt, glow * color.x * zoom, glow * color.y * zoom, glow * color.z * zoom, alpha * zoom );
	}

	static void R101Sights( Titanfall2RuiState s )
	{
		s.F( 0x68, s.Random() );
		s.F( 0x6c, s.Random() );
		s.F( 0x70, s.Random() );
		var glow = Glow( s );
		var vis = s.F( 0x28 );
		var (r, g, b, a) = (glow * 4, glow * 0.15f, glow * 0.15f, vis * 0.025f);
		s.Image( 0x2c, "models/weapons/attachments/hcog_reticle_front_col_trans" );
		s.F( 0x30, 5 * vis, vis, vis, vis );
		s.Image( 0x60, "models/weapons/attachments/diamond_reticle_front" );
		s.Image( 0x64, "rui/noise_uniform" );
		s.F( 0x40, 4 * r, 4 * g, 4 * b, 4 * a );
		s.Image( 0x74, "models/weapons/attachments/diamond_reticle_mid" );
		s.Image( 0x78, "rui/noise_multires" );
		s.F( 0x50, r * vis, g * vis, b * vis, 0.15f * vis );
	}

	static void G2Sights( Titanfall2RuiState s )
	{
		var vis = s.F( 0x20 );
		s.F( 0x60, s.Random() );
		s.Image( 0x24, "models/weapons/attachments/hcog_reticle_field_emitter_col" );
		s.F( 0x30, 5 * vis, 0.1f * vis, 0.1f * vis, vis );
		s.Image( 0x28, "models/weapons/attachments/cqb_dot_front_col" );
		s.Image( 0x2c, "rui/noise_uniform" );
		s.F( 0x40, 8 * vis, 0.05f * vis, 0.05f * vis, vis );
		s.Image( 0x64, "rui/noise_multires" );
		s.Image( 0x68, "models/weapons/attachments/g2a4_sight" );
		s.F( 0x50, 10 * vis, 0.25f * vis, 0.25f * vis, vis );
	}

	static void FlatlineSights( Titanfall2RuiState s )
	{
		var vis = s.F( 0x20 );
		s.F( 0x2c, s.Random() );
		s.Image( 0x24, "models/weapons/attachments/vinson_reticle_rear_col" );
		s.Image( 0x28, "rui/noise_uniform" );
		s.F( 0x30, 8 * vis, 2 * vis, 2 * vis, vis );
		s.Image( 0x60, "models/weapons/attachments/vinson_reticle_front_col" );
		s.F( 0x40, vis, 3 * vis, 10 * vis, 0.5f * vis );
		s.Image( 0x64, "models/weapons/attachments/vinson_reticle_emitter_col" );
		s.F( 0x50, vis, 2 * vis, 5 * vis, vis );
	}

	static void MastiffSights( Titanfall2RuiState s )
	{
		s.F( 0x2c, s.Random() );
		var glow = Glow( s );
		var vis = s.F( 0x20 );
		var alpha = vis * 0.025f;
		if ( vis < 0.35f ) vis = 0;
		s.Image( 0x24, "models/weapons/attachments/cqb_reticle_rear_col" );
		s.Image( 0x28, "rui/noise_multires" );
		s.F( 0x30, 3.5f * glow * 4 * vis, 3.5f * glow * 0.15f * vis, 3.5f * glow * 0.15f * vis, 3.5f * alpha * vis );
		s.Image( 0x50, "models/weapons/attachments/horseshoe_accentl" );
		s.F( 0x40, 3 * vis, 0, 0, vis );
	}

	static Vector3 StateColor( float fraction ) => fraction <= 0.33f ? new( 0.99999994f, 0.0648030266f, 0.0512694195f )
		: fraction < 0.6f ? new( 0.99999994f, 0.215860754f, 0.0512694195f ) : new( 0.242281452f, 0.830770671f, 0.99999994f );

	static void VoltSights( Titanfall2RuiState s )
	{
		var vis = s.F( 0x44 );
		s.F( 0x70, s.Random() );
		var fraction = Fraction( s, 0x3c, 0x40 );
		s.F( 0x78, fraction );
		var color = StateColor( fraction );
		s.Image( 0x48, "models/weapons/attachments/cqb_dot_front_col" );
		s.Image( 0x4c, "rui/noise_multires" );
		s.F( 0x50, 0.1f * vis, 5 * vis, 5 * vis, vis );
		s.Image( 0x74, "white" );
		s.F( 0x60, 2 * color.x * vis, 2 * color.y * vis, 2 * color.z * vis, vis );
	}

	static void R97Sights( Titanfall2RuiState s )
	{
		s.F( 0x3c, s.Random() );
		var glow = Glow( s );
		var vis = s.F( 0x2c );
		s.Image( 0x34, "models/weapons/attachments/holo_reflex_reticle_front_col" );
		s.Image( 0x38, "rui/noise_uniform" );
		s.F( 0x40, 5 * vis, 0.1f * vis, 0.1f * vis, vis );
		s.Image( 0x60, "models/weapons/attachments/hcog_reticle_field_emitter_col" );
		s.F( 0x50, 2 * glow * 4 * vis, 2 * glow * 0.15f * vis, 2 * glow * 0.15f * vis, 2 * vis * 0.025f * vis );
	}

	static void FlatlineBar( Titanfall2RuiState s )
	{
		var fraction = Fraction( s, 0x10, 0x14 );
		s.F( 0x2c, fraction );
		var level = s.F( 0x18 ) == 1 ? 2f : 6f;
		var color = StateColor( fraction );
		s.Image( 0x28, "models/weapons/attachments/bright_reticle_field_emitter_col" );
		s.F( 0x1c, level * color.x, level * color.y, level * color.z );
	}

	static void AogSights( Titanfall2RuiState s )
	{
		s.F( 0x84, s.Random() );
		var glow = Glow( s );
		var vis = s.F( 0x30 );
		var alpha = vis * 0.025f;
		var fraction = Fraction( s, 0x28, 0x2c );
		s.F( 0x8c, fraction );
		var color = StateColor( fraction );
		s.Image( 0x38, "models/weapons/attachments/aog_reticle_windage" );
		s.F( 0x40, 40 * vis, vis, vis, vis );
		s.Image( 0x3c, "models/weapons/attachments/hcog_reticle_field_emitter_col" );
		s.Image( 0x80, "rui/noise_uniform" );
		s.F( 0x50, 2 * glow * 4 * vis, 2 * glow * 0.15f * vis, 2 * glow * 0.15f * vis, 2 * alpha * vis );
		s.Image( 0x88, "models/weapons/attachments/whiteMult" );
		s.F( 0x60, color.x * vis, color.y * vis, color.z * vis, vis );
		s.Image( 0x90, "models/weapons/attachments/aog_reticle_dot" );
		s.F( 0x70, 3 * vis, 0.1f * vis, 0.1f * vis, vis );
	}

	static void DoubleTakeSights( Titanfall2RuiState s )
	{
		var vis = s.F( 0x24 );
		s.F( 0x3c, s.Random() );
		var glow = Glow( s );
		var alpha = vis * 0.025f;
		var (r, g, b) = (glow * 4, glow * 0.15f, glow * 0.15f);
		s.Image( 0x34, "models/weapons/attachments/hcog_reticle_field_emitter_col" );
		s.Image( 0x38, "rui/noise_uniform" );
		s.F( 0x40, 2 * r * vis, 2 * g * vis, 2 * b * vis, 2 * alpha * vis );
		s.Image( 0x60, "models/weapons/attachments/double_take_reticle_trans" );
		s.Image( 0x64, "models/weapons/attachments/double_take_reticle" );
		s.F( 0x50, 0.3f * r * vis, 0.3f * g * vis, 0.3f * b * vis, vis );
	}

	static void LStar( Titanfall2RuiState s )
	{
		var t = s.Time;
		var flicker = 1 - s.Random() * 0.2f;
		var jitter = (s.Random() * 0.2f + 1) * 2;
		var ammoFrac = s.F( 0x68 );
		var heat = Math.Clamp( 1 - ammoFrac, 0, 1 );
		heat = (3 - heat * 2) * heat * heat;
		var glow = heat * 3 + 0.3f;
		if ( ammoFrac < 0.5f )
			glow += Math.Max( 0, 1 - (1 - Titanfall2RuiState.Frac( t * 2 )) * 2 ) * (1 - ammoFrac * 2) * 4;
		var level = heat / 0.9f * 0.45f + 0.05f;
		Vector3 color;
		if ( heat <= 0.9f )
		{
			if ( heat <= 0.3f )
			{
				var u = heat / 0.3f;
				color = new( 0.950293362f * u + 0.0497065559f, -0.0469311476f * u + 0.35639891f, -0.803914845f * u + 0.806950092f );
			}
			else
			{
				var u = (heat - 0.3f) / 0.599999964f;
				color = new( 0.99999994f, -0.293471366f * u + 0.309467763f, -0.00303526991f * u + 0.00303526991f );
			}
		}
		else
		{
			level = (heat - 0.9f) / 0.100000016f * 4.5f + 0.5f;
			color = new( 0.99999994f, 0.0159963872f, 0 );
		}
		s.F( 0xe0, 15f, 1f );
		var status = "";
		s.F( 0xcc, 0.0476541482f, 0.154733881f, 0.354184359f );
		s.F( 0xbc, jitter, jitter, jitter );
		var shots = s.I( 0x64 );
		s.F( 0xdc, 1f );
		s.F( 0xfc, 45f, 1f );
		var amped = s.I( 0x78 ) != 0;
		var firing = s.I( 0x6c ) != 0;
		var cooling = s.I( 0x70 ) != 0;
		var inRange = shots >= 0 && shots < s.I( 0x5c );
		var busy = false;
		string text;
		var shake = Vector3.Zero;
		float brightness = 0.1f;
		if ( shots < 1 )
		{
			if ( !amped )
			{
				text = "#LSTAR_READY";
				s.F( 0xfc, 22f );
			}
			else
			{
				text = "Override()\n:: ldw  r2,Amped\n:: ldh  [CNR-ZCH]\n:: call  _unlock";
				brightness = 0.045f;
				s.F( 0x100, 0f );
				s.F( 0xfc, Wave( t * 80 * 0.159154937f + 0.25f ) * 0.03f + 8.5f );
			}
		}
		else
		{
			text = shots.ToString( "000" );
			shake = new( 5, 0, 0 );
			if ( s.I( 0x60 ) < shots )
			{
				shake = Vector3.Zero;
				brightness = 1;
				if ( shots <= s.I( 0x60 ) * 2 )
				{
					brightness = Wave( t * 8 * 0.159154937f + 0.25f ) * 0.15f + 0.85f;
					shake = new( 1, 1, 0 );
				}
			}
			else brightness = Wave( t * 8 * 0.159154937f + 0.25f ) * 0.475f + 0.525f;
		}
		if ( !amped )
		{
			if ( !cooling )
			{
				if ( !firing && heat > 0 )
				{
					status = "#LSTAR_COOLING";
					var pulse = (Wave( t * 10 * 0.159154937f + 0.25f ) * 0.5f + 0.5f) * 0.9f + 0.1f;
					s.F( 0xdc, pulse * Remap( heat, 0, 0.1f, 0, 1 ) );
				}
				busy = firing;
			}
			else busy = true;
		}
		else
		{
			status = "#LSTAR_AMPED";
			s.F( 0xbc, 14.999999f, 2.81729221f, 0.216657758f );
			s.F( 0xe4, 0f );
			s.F( 0xe0, Wave( t * 80 * 0.159154937f + 0.25f ) * 0.12f + 22 );
			s.F( 0xcc, 0f, 0f, 0f );
			s.F( 0xdc, 1f );
			busy = cooling || firing;
		}
		if ( heat <= 0.9f || inRange )
		{
			if ( heat > 0.3f && shots < 0 )
			{
				text = "#LSTAR_CAUTION";
				s.F( 0xfc, 25f, 1f );
				shake = Vector3.Zero;
				brightness = busy ? 1 : Math.Clamp( (heat - 0.3f) / 0.599999964f / 0.5f, 0, 1 );
			}
		}
		else
		{
			text = "#LSTAR_DANGER";
			s.F( 0xfc, 45f, 1f );
			shake = Vector3.Zero;
			var danger = (heat - 0.9f) / 0.100000016f;
			brightness = busy ? 1 : Math.Clamp( danger, 0, 1 );
			if ( firing )
			{
				var wobble = Wave( t * 20 * 0.159154937f + 0.25f ) * 0.25f * -10;
				var scale = busy ? 1 : Remap( danger, 0, 0.5f, 0, 1 );
				shake = new Vector3( wobble, wobble, wobble ) * scale;
			}
		}
		if ( s.I( 0x74 ) != 0 )
		{
			status = "";
			text = "#LSTAR_ERRBRK";
			shake = Vector3.Zero;
			s.F( 0xfc, 30f, 1f );
			color *= Math.Max( 0, 1 - (1 - Titanfall2RuiState.Frac( t * 2.22222233f )) * 5 );
			brightness = 0.25f;
		}
		if ( shots == 0 )
		{
			s.F( 0xfc, 45f, 1f );
			text = "000";
			shake = Vector3.Zero;
			status = "#LSTAR_DEPLETE";
			var since = Math.Clamp( 0.9f - (t - s.F( 0x7c )), 0, 1 );
			var fade = (2 - since) * since * 2;
			var blink = Math.Max( 0, 1 - (1 - Titanfall2RuiState.Frac( t * 2.22222233f )) * 5 );
			brightness = fade * 0.35f + 0.15f;
			s.F( 0xdc, fade * 0.75f );
			s.F( 0xcc, 0f, 0f, 0f );
			color = new Vector3( 0.2f, 0.2f, 0 ) * blink;
			heat = 1;
		}
		s.Image( 0x104, "models/weapons/attachments/whiteMult" );
		s.F( 0x8c, 0.5f * level * color.x, 0.5f * level * color.y, 0.5f * level * color.z );
		s.F( 0x98, glow * color.x, glow * color.y, glow * color.z );
		s.F( 0x80, 1 - (heat * 1.25f + 0.1f) );
		s.F( 0xa4, level * color.x, level * color.y, level * color.z );
		var shimmer = s.Random() * 0.2f + 0.9f;
		s.F( 0xb0, shimmer * glow * color.x, shimmer * glow * color.y, shimmer * glow * color.z );
		s.F( 0x84, 0.85f - (heat * 0.9f + 0.1f) * 0.700000048f );
		s.F( 0xc8, flicker * s.F( 0xdc ) );
		s.F( 0xd8, s.Random() * s.F( 0xdc ) );
		s.Text( 0x108, s.Localize( status ) );
		s.F( 0xe8, shake.x + jitter, shake.y + jitter, shake.z + jitter );
		s.F( 0xf4, flicker * brightness );
		s.F( 0xf8, s.Random() * 1.2f * brightness );
		s.Text( 0x110, s.Localize( text ) );
		s.Image( 0x118, "rui/noise_multires" );
		s.F( 0x88, s.Random() * 360 );
		s.Measure( 9, 0xd2 );
		s.Measure( 10, 0xe4 );
	}

	static void Aog( Titanfall2RuiState s )
	{
		var fraction = Fraction( s, 0xc, 0x10 );
		s.F( 0x30, fraction );
		var color = fraction <= 0.33f ? new Vector3( 2.99999976f, 0.194409072f, 0.153808266f )
			: fraction < 0.6f ? new Vector3( 0.99999994f, 0.215860754f, 0.0512694195f ) : new Vector3( 0.242281452f, 0.830770671f, 0.99999994f );
		var vis = s.F( 0x18 ) != 1 ? s.F( 0x18 ) + 0.1f : 1;
		s.Image( 0x2c, "models/weapons/attachments/whiteMult" );
		s.F( 0x1c, 5 * color.x, 5 * color.y, 5 * color.z, vis * 0.65f );
	}

	static void W1128Upper( Titanfall2RuiState s )
	{
		var fraction = Fraction( s, 0x10, 0x14 );
		var (level, color) = fraction <= 0.33f ? (3f, new Vector3( 0.577582598f, 0, 0 ))
			: fraction < 0.5f ? (2f, new Vector3( 0.577582598f, 0.215860754f, 0 )) : (1f, new Vector3( 0.242281452f, 0.830770671f, 0.99999994f ));
		s.Image( 0x30, "white" );
		s.F( 0x34, fraction * 1.1f );
		s.F( 0x20, level * color.x, level * color.y, level * color.z, s.F( 0x1c ) * 0.85f );
	}

	static void R101( Titanfall2RuiState s )
	{
		s.Text( 0x98, s.I( 0x38 ).ToString() );
		var fraction = Fraction( s, 0x38, 0x3c );
		s.F( 0xb0, fraction );
		float level, flash = 0;
		if ( fraction > 0.33f )
		{
			level = 1;
			s.F( 0x4c, 0f );
			if ( fraction < 0.6f )
			{
				level = 2;
				s.F( 0x60, 0.99999994f, 0.215861f, 0.0512694195f, 1f );
			}
			else s.F( 0x60, 0.242281452f, 0.830771f, 0.99999994f, 1f );
		}
		else
		{
			level = 3;
			s.F( 0x60, 0.99999994f, 0.064803f, 0.0512694195f, 1f );
			var spike = Flash( s );
			s.F( 0x4c, Math.Min( 2 - spike, 1 ) );
			flash = Math.Min( spike, 1 ) * 6;
		}
		var frame = Math.Clamp( MathF.Floor( s.Random( 0, s.Random() * 21 ) ), 1, 16 );
		var dim = s.F( 0x44 ) > 0 ? s.F( 0x44 ) * 0.65f : 1;
		var (r, g, b) = (s.F( 0x60 ), s.F( 0x64 ), s.F( 0x68 ));
		s.F( 0x70, flash * 0.5f );
		s.F( 0x50, 3 * r * dim, 3 * g * dim, 3 * b * dim, level * dim );
		s.Image( 0x94, "white" );
		s.F( 0x80, 1.5f * r * dim, 1.5f * g * dim, 1.5f * b * dim, dim );
		s.Image( 0xb4, "models/weapons/attachments/lastimosa_logo" );
		s.F( 0x74, 0.21f * r, 0.21f * g, 0.21f * b );
		s.F( 0x90, 1 - level );
		s.Image( 0xb8, "models/weapons/attachments/lastimosa_logo_anim" );
		s.F( 0xbc, frame / 16 + 0.0005f );
		s.F( 0xc0, frame / 16 + 0.0625f );
		s.F( 0xa0, level * r * dim, level * g * dim, level * b * dim, 0.1f * dim );
		s.F( 0x48, 0.485f - frame * 128 / 256 );
		s.Measure( 3, 0 );
		s.Size( 4, 128, 128 );
		s.Size( 5, 2048, 128 );
	}
}
