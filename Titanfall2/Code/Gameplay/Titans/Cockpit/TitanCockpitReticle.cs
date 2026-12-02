internal enum Titanfall2TitanReticleShape { Generic, Xo16, Splitter, Tracker, Thermite, Railgun, Leadwall, Predator }

internal readonly record struct Titanfall2TitanReticleProfile( Titanfall2TitanReticleShape Shape, float HostileRange );

internal static class Titanfall2TitanReticleRules
{
	// Shapes and friend/foe ranges from the primary scripts' RUI_CrosshairData and red_crosshair_range.
	// The retail RUI VM isn't available here: these select native analogues, not RUI programs.
	internal static Titanfall2TitanReticleProfile Resolve( string script, string model )
	{
		var fromScript = ResolveName( script );
		return fromScript.Shape != Titanfall2TitanReticleShape.Generic ? fromScript : ResolveName( model );
	}

	static Titanfall2TitanReticleProfile ResolveName( string name ) => name?.ToLowerInvariant() switch
	{
		{ } n when n.Contains( "xo16_vanguard" ) => new( Titanfall2TitanReticleShape.Xo16, 1800f ),
		{ } n when n.Contains( "xo16" ) => new( Titanfall2TitanReticleShape.Xo16, 1200f ),
		{ } n when n.Contains( "particle_accelerator" ) => new( Titanfall2TitanReticleShape.Splitter, 1000f ),
		{ } n when n.Contains( "40mm" ) => new( Titanfall2TitanReticleShape.Tracker, 1500f ),
		{ } n when n.Contains( "meteor" ) || n.Contains( "thermite_launcher" ) => new( Titanfall2TitanReticleShape.Thermite, 3000f ),
		{ } n when n.Contains( "sniper" ) => new( Titanfall2TitanReticleShape.Railgun, 10000f ),
		{ } n when n.Contains( "leadwall" ) || n.Contains( "triple_threat" ) => new( Titanfall2TitanReticleShape.Leadwall, 600f ),
		{ } n when n.Contains( "predator" ) => new( Titanfall2TitanReticleShape.Predator, 1200f ),
		_ => new( Titanfall2TitanReticleShape.Generic, 1200f )
	};

	// Power Shot owns the Predator reticle while ordinary primary fire is locked.
	internal static bool Blocked( bool coreBlocksPrimary, bool primaryLocked, bool powerShot ) =>
		coreBlocksPrimary || (primaryLocked && !powerShot);

	internal static Vector2 Gaps( Titanfall2TitanReticleShape shape, float cone, float zoom, float kick, bool longRange )
	{
		zoom = Unit( zoom );
		kick = Math.Clamp( float.IsFinite( kick ) ? kick : 0f, 0f, 10f );
		// This is readable UI bloom, not a pixel-accurate dispersion circle. The mechanical cone is
		// already ADS-adjusted. Leadwall fires a separate scripted pattern with a tighter horizontal ADS.
		var bloom = Math.Clamp( float.IsFinite( cone ) ? cone * 2.5f : 0f, 0f, 22f );
		return shape switch
		{
			Titanfall2TitanReticleShape.Leadwall => new( float.Lerp( 29f, 15f, zoom ) + kick, 8f + kick * 0.35f ),
			Titanfall2TitanReticleShape.Railgun => new( 12f + bloom + kick, float.Lerp( 14f, 23f, zoom ) + kick ),
			Titanfall2TitanReticleShape.Predator when longRange => new( 11f + bloom * 0.6f + kick, 14f + bloom * 0.5f + kick ),
			Titanfall2TitanReticleShape.Predator => new( 20f + bloom + kick, 14f + bloom * 0.65f + kick ),
			Titanfall2TitanReticleShape.Thermite => new( 13f + bloom + kick, 10f + kick ),
			Titanfall2TitanReticleShape.Tracker => new( 16f + bloom + kick, 10f + bloom * 0.5f + kick ),
			Titanfall2TitanReticleShape.Splitter => new( float.Lerp( 14f, 22f, zoom ) + bloom + kick, 12f + bloom * 0.6f + kick ),
			_ => new( 8f + bloom + kick, 8f + bloom + kick )
		};
	}

	internal static bool ShowHostileColor( bool hostile, float distance, float range ) => hostile && distance >= 0f && distance <= range;

	static float Unit( float value ) => float.IsFinite( value ) ? Math.Clamp( value, 0f, 1f ) : 0f;
}
