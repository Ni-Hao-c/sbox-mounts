using Sandbox.Npcs;
using Sandbox.UI;

/// <summary>
/// Retail Titanfall 2 dynamic RUI weapon crosshairs drawn on a 1920x1080 virtual canvas
/// scaled by screen height, using mounted HUD atlas images (rui/hud/crosshairs/*) and
/// outlined quads driven by retail spread, ADS/sprint/reload alpha, and team color.
/// </summary>
internal static class Titanfall2RuiCrosshair
{
	internal readonly record struct Args(
		float Spread,
		float Aim,
		bool Sprinting,
		bool Reloading,
		bool Firing,
		Color Team,
		bool Locked = false,
		float Charge = 0f );

	internal static readonly Color Neutral = Color.FromBytes( 250, 250, 250 );
	internal static readonly Color Ally = Color.FromBytes( 87, 151, 219 );
	internal static readonly Color Enemy = Color.FromBytes( 225, 10, 10 );
	static readonly Color SmartCore = Srgb( 0.39f, 0.78f, 1f );

	internal static float AdjustedSpread( float degrees, CameraComponent camera )
	{
		if ( !float.IsFinite( degrees ) ) degrees = 0f;
		if ( !camera.IsValid() ) return MathF.Tan( Math.Max( degrees, 0f ).DegreeToRadian() );
		var tangent = MathF.Tan( (camera.FieldOfView * 0.5f).DegreeToRadian() );
		var screenHeight = MathF.Max( 1f, camera.ScreenRect.Height );
		var screenWidth = MathF.Max( 1f, camera.ScreenRect.Width );
		var vertical = camera.FovAxis == CameraComponent.Axis.Horizontal ? tangent * screenHeight / screenWidth : tangent;
		return MathF.Tan( Math.Max( degrees, 0f ).DegreeToRadian() ) / MathF.Max( 0.01f, MathF.Min( vertical * 4f / 3f, 1f ) );
	}

	internal static Color TeamColor( Scene scene, Ray view, GameObject owner, float enemyRange )
	{
		if ( !scene.IsValid() || !owner.IsValid() ) return Neutral;
		var tr = scene.Trace.Ray( view, 32768f )
			.IgnoreGameObjectHierarchy( owner )
			.WithoutTags( "trigger", "ragdoll" )
			.Run();
		if ( !tr.Hit || tr.GameObject?.Components.GetInAncestorsOrSelf<BaseNpc>() is not { } npc || npc.Health <= 0 )
			return Neutral;
		return npc.GetDisposition( owner ) switch
		{
			Disposition.Friendly => Ally,
			Disposition.Hostile or Disposition.Fearful when tr.Distance < enemyRange => Enemy,
			_ => Neutral,
		};
	}

	internal static bool HasWingmanArtwork( string mountIdent )
	{
		if ( Sandbox.Mounting.Directory.Get( mountIdent ?? "titanfall2" ) is not Titanfall2Mount mount || !mount.IsMounted )
			return false;
		return mount.TryGetUiAtlasImageTexture( "rui/hud/crosshairs/crosshair_arc", true, out _ )
			&& mount.TryGetUiAtlasImageTexture( "rui/hud/crosshairs/crosshair_dot", true, out _ );
	}

	internal static float ComputeAlpha( in Args a ) =>
		Math.Clamp( 0.75f - a.Aim - (a.Sprinting || a.Reloading ? 0.55f : 0f), 0f, 1f );

	internal static void Draw( Painter painter, string mountIdent, Vector2 center, Vector2 screenSize, string ui, Titanfall2CrosshairStyle style, in Args a )
	{
		var mount = Sandbox.Mounting.Directory.Get( mountIdent ?? "titanfall2" ) as Titanfall2Mount;
		var scale = Math.Clamp( screenSize.y / 1080f, 0.5f, 2.5f );
		var c = new Canvas( mount, center - new Vector2( 960f, 540f ) * scale, scale );
		var alpha = ComputeAlpha( a );
		var color = a.Team.WithAlpha( alpha );
		var black = Color.Black.WithAlpha( alpha );
		var s = Math.Clamp( a.Spread * 540f, 0f, 420f );

		var key = !string.IsNullOrWhiteSpace( ui )
			? ui.Replace( "ui/crosshair_", "", StringComparison.OrdinalIgnoreCase ).ToLowerInvariant()
			: StyleToKey( style );

		switch ( key )
		{
			case "tri":
			{
				var dot = a.Firing ? Color.Transparent : color;
				var dotOutline = a.Firing ? Color.Transparent : black;
				c.Quad( painter, new( 960, 542 ), new( 0.5f, 1 ), new( 8, 8 ), dotOutline );
				c.Quad( painter, new( 960, 540 ), new( 0.5f, 1 ), new( 4, 4 ), dot );
				c.Quad( painter, new( 960, 522 - s ), new( 0.5f, 1 ), new( 8, 24 ), black );
				c.Quad( painter, new( 960, 520 - s ), new( 0.5f, 1 ), new( 4, 20 ), color );
				var side = 0.66f * s;
				c.Quad( painter, new( 924 - side, 547 + side ), new( 1, 0.5f ), new( 24, 8 ), black, -0.075f, new( 1, 0.5f ) );
				c.Quad( painter, new( 922 - side, 548 + side ), new( 1, 0.5f ), new( 20, 4 ), color, -0.075f, new( 1, 0.5f ) );
				c.Quad( painter, new( 996 + side, 547 + side ), new( 0, 0.5f ), new( 24, 8 ), black, 0.075f, new( 0, 0.5f ) );
				c.Quad( painter, new( 998 + side, 548 + side ), new( 0, 0.5f ), new( 20, 4 ), color, 0.075f, new( 0, 0.5f ) );
				break;
			}
			case "plus":
				c.Box( painter, new( 956, 508 - s ), new( 964, 532 - s ), black );
				c.Box( painter, new( 958, 510 - s ), new( 962, 530 - s ), color );
				c.Box( painter, new( 956, 548 + s ), new( 964, 572 + s ), black );
				c.Box( painter, new( 958, 550 + s ), new( 962, 570 + s ), color );
				c.Box( painter, new( 928 - s, 536 ), new( 952 - s, 544 ), black );
				c.Box( painter, new( 930 - s, 538 ), new( 950 - s, 542 ), color );
				c.Box( painter, new( 968 + s, 536 ), new( 992 + s, 544 ), black );
				c.Box( painter, new( 970 + s, 538 ), new( 990 + s, 542 ), color );
				break;
			case "alternator":
				c.Quad( painter, new( 960 - s, 540 ), new( 0.5f ), new( 24, 24 ), color, 0.125f, image: "rui/hud/crosshairs/crosshair_corner" );
				c.Quad( painter, new( 960 + s, 540 ), new( 0.5f ), new( 24, 24 ), color, 0.625f, image: "rui/hud/crosshairs/crosshair_corner" );
				c.Quad( painter, new( 960, 540 ), new( 0.5f ), new( 8, 8 ), color, image: "rui/hud/crosshairs/crosshair_dot" );
				break;
			case "shotgun":
				Arcs( painter, c, s, 32, color );
				break;
			case "lstar":
				Arcs( painter, c, s, 20, color );
				break;
			case "wingman":
				Arcs( painter, c, s, 32, color );
				c.Quad( painter, new( 960, 540 ), new( 0.5f ), new( 8, 8 ), color, image: "rui/hud/crosshairs/crosshair_dot" );
				break;
			case "wingman_n":
				c.Quad( painter, new( 960, 540 ), new( 0.5f ), new( 6, 6 ), black );
				c.Quad( painter, new( 960, 540 ), new( 0.5f ), new( 3, 3 ), color );
				break;
			case "mozambique":
				foreach ( var at in (ReadOnlySpan<Vector2>)[new( 960, 540 ), new( 938, 554 ), new( 982, 554 )] )
				{
					c.Quad( painter, at, new( 0.5f ), new( 8, 8 ), black );
					c.Quad( painter, at, new( 0.5f ), new( 4, 4 ), color );
				}
				break;
			case "mastiff":
				c.Quad( painter, new( 960, 540 ), new( 0.5f ), new( 256, 128 ), color, image: "rui/hud/crosshairs/crosshair_cross_sides" );
				break;
			case "smart_pistol":
			{
				const string corner = "rui/hud/crosshairs/smart_ammo_corner";
				var core = a.Locked ? Enemy : SmartCore;
				c.Quad( painter, new( 780, 370 ), new( 0.5f ), new( 160, 160 ), core, image: corner );
				c.Quad( painter, new( 1140, 370 ), new( 0.5f ), new( 160, 160 ), core, image: corner, mirror: new( -1, 1 ) );
				c.Quad( painter, new( 780, 710 ), new( 0.5f ), new( 160, 160 ), core, image: corner, mirror: new( 1, -1 ) );
				c.Quad( painter, new( 1140, 710 ), new( 0.5f ), new( 160, 160 ), core, 0.5f, image: corner );
				c.Quad( painter, new( 730, 540 ), new( 0.5f ), new( 16, 256 ), core, 0.5f, image: "rui/hud/smart_core/smart_ammo_measure" );
				c.Quad( painter, new( 1190, 540 ), new( 0.5f ), new( 16, 256 ), core, image: "rui/hud/smart_core/smart_ammo_measure" );
				break;
			}
			case "circle2":
				Arcs( painter, c, MathF.Max( s, 14f ), 24, color );
				c.Quad( painter, new( 960, 540 ), new( 0.5f ), new( 8, 8 ), color, image: "rui/hud/crosshairs/crosshair_dot" );
				break;
			case "charge_rifle":
			{
				var gap = MathF.Max( s, 20f );
				c.Quad( painter, new( 960 - gap, 540 ), new( 0.5f ), new( 24, 24 ), color, 0.125f, image: "rui/hud/crosshairs/crosshair_corner" );
				c.Quad( painter, new( 960 + gap, 540 ), new( 0.5f ), new( 24, 24 ), color, 0.625f, image: "rui/hud/crosshairs/crosshair_corner" );
				c.Quad( painter, new( 960, 540 ), new( 0.5f ), new( 8, 8 ), color, image: "rui/hud/crosshairs/crosshair_dot" );
				if ( a.Charge > 0.01f )
				{
					var chargeColor = a.Charge >= 0.85f ? Enemy : SmartCore;
					var h = 36f * Math.Clamp( a.Charge, 0f, 1f );
					c.Box( painter, new( 960 - gap - 14, 558 - h ), new( 960 - gap - 10, 558 ), chargeColor.WithAlpha( alpha ) );
					c.Box( painter, new( 960 + gap + 10, 558 - h ), new( 960 + gap + 14, 558 ), chargeColor.WithAlpha( alpha ) );
				}
				break;
			}
			case "smr":
			{
				var half = MathF.Max( s, 18f );
				c.Quad( painter, new( 960 - half, 540 - half ), new( 0.5f ), new( 20, 20 ), color, 0f, image: "rui/hud/crosshairs/crosshair_corner" );
				c.Quad( painter, new( 960 + half, 540 - half ), new( 0.5f ), new( 20, 20 ), color, 0.25f, image: "rui/hud/crosshairs/crosshair_corner" );
				c.Quad( painter, new( 960 + half, 540 + half ), new( 0.5f ), new( 20, 20 ), color, 0.5f, image: "rui/hud/crosshairs/crosshair_corner" );
				c.Quad( painter, new( 960 - half, 540 + half ), new( 0.5f ), new( 20, 20 ), color, 0.75f, image: "rui/hud/crosshairs/crosshair_corner" );
				c.Quad( painter, new( 960, 540 ), new( 0.5f ), new( 8, 8 ), color, image: "rui/hud/crosshairs/crosshair_dot" );
				break;
			}
			case "grenade_launcher":
			case "grenade_launcher2":
			{
				var gap = MathF.Max( s * 0.7f, 14f );
				c.Box( painter, new( 960 - gap - 18, 536 ), new( 960 - gap + 2, 544 ), black );
				c.Box( painter, new( 960 - gap - 16, 538 ), new( 960 - gap, 542 ), color );
				c.Box( painter, new( 960 + gap - 2, 536 ), new( 960 + gap + 18, 544 ), black );
				c.Box( painter, new( 960 + gap, 538 ), new( 960 + gap + 16, 542 ), color );
				c.Quad( painter, new( 960, 540 ), new( 0.5f ), new( 8, 8 ), color, image: "rui/hud/crosshairs/crosshair_dot" );
				var rungs = key == "grenade_launcher2" ? 4 : 3;
				for ( var r = 1; r <= rungs; r++ )
				{
					var w = 36f - r * 6f;
					var y = 540f + r * 20f;
					c.Box( painter, new( 960 - w * 0.5f - 2, y - 3 ), new( 960 + w * 0.5f + 2, y + 3 ), black );
					c.Box( painter, new( 960 - w * 0.5f, y - 1.5f ), new( 960 + w * 0.5f, y + 1.5f ), color );
				}
				break;
			}
			case "ordnance":
				Arcs( painter, c, 18f, 24, color );
				c.Quad( painter, new( 960, 540 ), new( 0.5f ), new( 8, 8 ), color, image: "rui/hud/crosshairs/crosshair_dot" );
				break;
			case "sniper_amped":
				// Retail sniper hipfire crosshair shows corners only while amped.
				break;
		}
	}

	static string StyleToKey( Titanfall2CrosshairStyle style ) => style switch
	{
		Titanfall2CrosshairStyle.Plus => "plus",
		Titanfall2CrosshairStyle.Alternator => "alternator",
		Titanfall2CrosshairStyle.Sniper => "sniper_amped",
		Titanfall2CrosshairStyle.ChargeRifle => "charge_rifle",
		Titanfall2CrosshairStyle.Shotgun => "shotgun",
		Titanfall2CrosshairStyle.Mastiff => "mastiff",
		Titanfall2CrosshairStyle.Mozambique => "mozambique",
		Titanfall2CrosshairStyle.Wingman => "wingman",
		Titanfall2CrosshairStyle.WingmanElite => "wingman_n",
		Titanfall2CrosshairStyle.SmartPistol => "smart_pistol",
		Titanfall2CrosshairStyle.Circle => "circle2",
		Titanfall2CrosshairStyle.LStar => "lstar",
		Titanfall2CrosshairStyle.Smr => "smr",
		Titanfall2CrosshairStyle.GrenadeLauncher => "grenade_launcher",
		Titanfall2CrosshairStyle.GrenadeLauncherArc => "grenade_launcher2",
		Titanfall2CrosshairStyle.Ordnance => "ordnance",
		_ => "tri"
	};

	static void Arcs( Painter painter, in Canvas c, float s, float size, Color color )
	{
		const string arc = "rui/hud/crosshairs/crosshair_arc";
		c.Quad( painter, new( 960 - s, 540 + s ), new( 0.5f ), new( size, size ), color, image: arc );
		c.Quad( painter, new( 960 + s, 540 - s ), new( 0.5f ), new( size, size ), color, 0.5f, image: arc );
		c.Quad( painter, new( 960 - s, 540 - s ), new( 0.5f ), new( size, size ), color, 0.25f, image: arc );
		c.Quad( painter, new( 960 + s, 540 + s ), new( 0.5f ), new( size, size ), color, 0.75f, image: arc );
	}

	readonly record struct Canvas( Titanfall2Mount Mount, Vector2 Origin, float Scale )
	{
		public void Quad( Painter painter, Vector2 at, Vector2 align, Vector2 size, Color color, float turns = 0, Vector2? pivot = null,
			string image = null, Vector2? mirror = null )
		{
			if ( color.a <= 0.003f ) return;
			Texture texture = null;
			if ( image is not null && (Mount is null || !Mount.TryGetUiAtlasImageTexture( image, true, out texture )) ) return;
			var pixels = size * Scale;
			var p = pivot ?? new Vector2( 0.5f );
			using var scope = painter.Scope();
			painter.Translate( Origin + at * Scale - align * pixels + p * pixels );
			if ( turns != 0 ) painter.Rotate( turns * 360f );
			if ( mirror is { } m ) painter.Scale( m );
			var rect = new Rect( -p * pixels, pixels );
			if ( texture is not null )
			{
				painter.Texture( texture, rect, color );
				return;
			}
			painter.Stroke = Stroke.None;
			painter.Fill = Fill.Solid( color );
			painter.Rect( rect );
		}

		public void Box( Painter painter, Vector2 min, Vector2 max, Color color ) =>
			Quad( painter, min, Vector2.Zero, max - min, color, pivot: Vector2.Zero );
	}

	static Color Srgb( float r, float g, float b )
	{
		static float Encode( float x ) => x <= 0.0031308f ? x * 12.92f : 1.055f * MathF.Pow( x, 1f / 2.4f ) - 0.055f;
		return new Color( Encode( r ), Encode( g ), Encode( b ) );
	}
}
