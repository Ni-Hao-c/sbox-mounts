internal static partial class Titanfall2RuiCode
{
	// Retail creates each target's RUI before publishing its first nonzero mark count.
	internal static void BeginToneTracker( Titanfall2RuiState state ) => ToneRecordMarks( state, 0 );

	// ui(11) tone_tracker_hud: one persistent state per tracked target.
	static void TitanToneTracker( Titanfall2RuiState s )
	{
		if ( !s.B( 68 ) ) return;
		var count = s.I( 44 );
		var locked = count == 3;
		s.F( 112, 1f, locked ? 0f : 1f, locked ? 0f : 1f, 0.75f );
		ToneRecordMarks( s, count );

		var showOffhand = locked && s.Time - s.F( 72 ) > 10f;
		var prompt = showOffhand ? 0.91311133f : 0f;
		s.F( 144, prompt, prompt, prompt, showOffhand ? 1f : 0f );
		s.F( 96, s.ProjectedPosition.x, s.ProjectedPosition.y );

		// Anchor projection includes the vertical offset; perspective size uses the target origin alone.
		var origin = new Vector3( s.F( 48 ), s.F( 52 ), s.F( 56 ) );
		var far = MathF.ReciprocalEstimate( 4000f );
		var near = MathF.ReciprocalEstimate( 800f );
		var inverseDistance = MathF.ReciprocalEstimate( s.ViewOrigin.Distance( origin ) );
		var t = Math.Clamp( (inverseDistance - far) / (near - far), 0f, 1f );
		var size = s.F( 60 ) + t * (s.F( 64 ) - s.F( 60 ));
		ToneMark( s, size, timestamp: 84, alpha: 104, transform: 3 );
		ToneMark( s, size, timestamp: 88, alpha: 108, transform: 5 );
		ToneMark( s, size, timestamp: 92, alpha: 128, transform: 6 );
		s.Image( 132, "rui/hud/tone_tracker_hud/tone_tracker_1marks" );
		s.Text( 136, s.OffhandLabel );
		s.Measure( 4, 126 );
	}

	static void ToneRecordMarks( Titanfall2RuiState s, int count )
	{
		const int previousCount = 80;
		const float unset = -1e30f;
		var previous = s.I( previousCount );
		if ( previous != -1 && previous < count )
		{
			const float stagger = 0.05f;
			var delay = 0f;
			if ( previous < 1 && count >= 1 ) s.F( 84, s.Time );
			if ( previous < 2 && count >= 2 )
			{
				if ( s.Time - s.F( 84 ) < stagger ) delay = stagger;
				s.F( 88, s.Time + delay );
			}
			if ( previous < 3 && count >= 3 )
			{
				if ( s.Time - s.F( 88 ) < stagger ) delay += stagger;
				s.F( 92, s.Time + delay );
			}
		}
		else if ( previous > count )
		{
			if ( count < 1 ) s.F( 84, unset );
			if ( count < 2 ) s.F( 88, unset );
			if ( count < 3 ) s.F( 92, unset );
		}
		s.I( previousCount, count );
	}

	static void ToneMark( Titanfall2RuiState s, float size, int timestamp, int alpha, int transform )
	{
		const float unset = -1e30f, duration = 0.175f;
		var scale = 1f;
		var opacity = 0f;
		var start = s.F( timestamp );
		if ( start != unset && s.Time >= start )
		{
			var elapsed = s.Time - start;
			scale = 18f + Math.Clamp( elapsed / duration, 0f, 1f ) * (1f - 18f);
			opacity = 0.2f + Math.Clamp( elapsed * elapsed / duration, 0f, 1f ) * (0.7f - 0.2f);
		}
		s.F( alpha, opacity );
		s.Size( transform, size * scale, size * scale );
	}
}
