using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using Sandbox.UI;

/// <summary>
/// Runtime state for one compiled Titanfall 2 RUI instance: its asset, mutable data block
/// (initialized from Defaults), per-transform sizes, image/string tables, and elapsed time.
/// </summary>
internal sealed class Titanfall2RuiState
{
	internal readonly Titanfall2RuiAsset Asset;
	internal readonly Titanfall2Mount Mount;
	internal readonly byte[] Data;
	internal readonly Vector2[] Sizes;
	readonly List<string> _images = [];
	readonly Dictionary<int, string> _strings = new();
	internal float Time;
	internal Vector2 ProjectedPosition;
	internal Vector3 ViewOrigin;
	internal string OffhandLabel;
	internal readonly Titanfall2RuiRenderer.Placed[] Placed;
	internal readonly HashSet<string> ReadyImages = new( StringComparer.OrdinalIgnoreCase );

	static Dictionary<string, string> _english;
	static string _englishRevision;

	internal Titanfall2RuiState( Titanfall2RuiAsset asset, Titanfall2Mount mount )
	{
		Asset = asset;
		Mount = mount;
		Data = new byte[Math.Max( asset.DataSize, asset.Defaults.Length )];
		asset.Defaults.CopyTo( Data, 0 );
		Sizes = new Vector2[asset.Transforms.Length];
		Placed = new Titanfall2RuiRenderer.Placed[asset.Transforms.Length];
	}

	internal float F( int at ) =>
		at >= 0 && at + 4 <= Data.Length ? BinaryPrimitives.ReadSingleLittleEndian( Data.AsSpan( at, 4 ) ) : 0f;

	internal void F( int at, float value )
	{
		if ( at >= 0 && at + 4 <= Data.Length )
			BinaryPrimitives.WriteSingleLittleEndian( Data.AsSpan( at, 4 ), value );
	}

	internal int I( int at ) =>
		at >= 0 && at + 4 <= Data.Length ? BinaryPrimitives.ReadInt32LittleEndian( Data.AsSpan( at, 4 ) ) : 0;

	internal void I( int at, int value )
	{
		if ( at >= 0 && at + 4 <= Data.Length )
			BinaryPrimitives.WriteInt32LittleEndian( Data.AsSpan( at, 4 ), value );
	}

	internal bool B( int at ) => at >= 0 && at < Data.Length && Data[at] != 0;

	internal void F( int at, params float[] values )
	{
		for ( var i = 0; i < values.Length; i++ )
			F( at + i * 4, values[i] );
	}

	internal void Arg( string name, float value )
	{
		if ( !Asset.Args.TryGetValue( name, out var arg ) ) return;
		// 4 = int, 3 = bool, 5 = float.
		if ( arg.Type == 4 ) I( arg.Offset, (int)value );
		else if ( arg.Type == 3 ) { if ( arg.Offset >= 0 && arg.Offset < Data.Length ) Data[arg.Offset] = (byte)(value != 0 ? 1 : 0); }
		else F( arg.Offset, value );
	}

	internal void Image( int at, string name )
	{
		var index = _images.IndexOf( name );
		if ( index < 0 ) { _images.Add( name ); index = _images.Count - 1; }
		I( at, index + 1 );
	}

	// The native image job returns immediately for a 0xffffffff primary image handle.
	internal bool HasNullImageHandle( int at ) => I( at ) == -1;

	internal string ImageAt( int at ) =>
		I( at ) is var i and > 0 && i <= _images.Count ? _images[i - 1] : null;

	internal void Text( int at, string text )
	{
		text ??= "";
		var handle = at + 1;
		_strings[handle] = text;
		I( at, handle );
		PrimaryText = text;
	}

	internal string TextAt( int at ) => _strings.GetValueOrDefault( I( at ) ) ?? "";

	internal string PrimaryText { get; private set; }

	internal void Size( int transform, float width, float height )
	{
		if ( transform >= 0 && transform < Sizes.Length )
			Sizes[transform] = new( width, height );
	}

	internal void Measure( int transform, int jobOffset )
	{
		if ( transform < 0 || transform >= Sizes.Length ) return;
		foreach ( var job in Asset.Jobs )
		{
			if ( job.Offset == jobOffset && job.Type == 0 )
			{
				Sizes[transform] = Titanfall2RuiText.Measure( this, job );
				return;
			}
		}
	}

	internal string Localize( string text )
	{
		if ( string.IsNullOrEmpty( text ) || text[0] != '#' ) return text ?? "";
		var rev = Mount?.ContentRevision;
		if ( _english is null || _englishRevision != rev )
		{
			var english = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			if ( Mount is not null && Mount.TryReadSnapshotFile( "resource/r1_english.txt", out var bytes ) )
			{
				var content = DecodeLocalizationText( bytes );
				foreach ( Match m in Regex.Matches( content, "\"([^\"]+)\"\\s+\"([^\"]*)\"" ) )
					english.TryAdd( m.Groups[1].Value, m.Groups[2].Value );
			}
			_english = english;
			_englishRevision = rev;
		}
		return _english.TryGetValue( text[1..], out var value ) ? value : text[1..];
	}

	static string DecodeLocalizationText( byte[] bytes )
	{
		if ( bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE )
			return Encoding.Unicode.GetString( bytes, 2, bytes.Length - 2 );
		if ( bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF )
			return Encoding.UTF8.GetString( bytes, 3, bytes.Length - 3 );
		return Encoding.Unicode.GetString( bytes );
	}

	internal float Random() => System.Random.Shared.NextSingle();
	internal float Random( float min, float max ) => min + System.Random.Shared.NextSingle() * (max - min);
	internal static float Frac( float x ) => x - MathF.Floor( x );
}

/// <summary>
/// Evaluates a Titanfall2RuiState's transforms, rotations, image jobs, and SDF text jobs
/// into a Sandbox.UI.Painter targeting either a linear HDR RenderTarget or the sRGB HUD.
/// </summary>
internal static class Titanfall2RuiRenderer
{
	internal readonly record struct Placed( Rect Rect, float Turns )
	{
		internal Vector2 Point( Vector2 anchor ) => Rect.Position + Rotate( anchor * Rect.Size, Turns );

		internal Placed Turn( float turns, Vector2 pivot ) =>
			new( new Rect( Point( pivot ) - Rotate( pivot * Rect.Size, Turns + turns ), Rect.Size ), Turns + turns );
	}

	static Vector2 Rotate( Vector2 point, float turns )
	{
		if ( turns == 0 ) return point;
		var angle = turns * MathF.Tau;
		var sin = MathF.Sin( angle );
		var cos = MathF.Cos( angle );
		return new( cos * point.x - sin * point.y, sin * point.x + cos * point.y );
	}

	static bool _linear;
	internal static float PixelScale { get; private set; } = 1f;

	internal static void Place( Titanfall2RuiState state )
	{
		var asset = state.Asset;
		var rects = state.Placed;
		var canvas = new Placed( new Rect( Vector2.Zero, asset.Size ), 0 );
		var rotation = 0;
		for ( var t = 0; t <= rects.Length; t++ )
		{
			while ( rotation < asset.Rotations.Length && asset.Rotations[rotation].BeforeTransform == t )
			{
				var r = asset.Rotations[rotation++];
				if ( r.Transform < t ) rects[r.Transform] = rects[r.Transform].Turn( state.F( r.Turns ), new( state.F( r.PivotX ), state.F( r.PivotY ) ) );
			}
			if ( t == rects.Length ) break;
			if ( asset.Transforms[t] is not { } tf ) { rects[t] = canvas; continue; }
			var w = tf.Words;
			var parent = w[0] < t ? rects[w[0]] : canvas;
			var anchor = parent.Point( new( state.F( w[1] ), state.F( w[2] ) ) );
			if ( tf.Kind == 7 )
			{
				var other = w[3] < t ? rects[w[3]] : canvas;
				var end = other.Point( new( state.F( w[4] ), state.F( w[5] ) ) );
				var min = Vector2.Min( anchor, end );
				rects[t] = new( new Rect( min, Vector2.Max( anchor, end ) - min ), 0 );
				continue;
			}
			var size = state.Sizes[t];
			var align = new Vector2( state.F( w[3] ), state.F( w[4] ) ) * size;
			rects[t] = new( new Rect( anchor - Rotate( align, parent.Turns ), size ), parent.Turns );
		}
	}

	internal static void Draw( Painter painter, Titanfall2RuiState state, Rect target, bool linear = false )
	{
		_linear = linear;
		var asset = state.Asset;
		var scale = target.Size / asset.Size;
		PixelScale = Math.Max( scale.x, scale.y );
		Place( state );
		var rects = state.Placed;

		using var scope = painter.Scope();
		painter.Translate( target.Position );
		painter.Scale( scale );

		foreach ( var job in asset.Jobs )
		{
			if ( rects.Length == 0 ) break;
			var placed = rects[Math.Min( job.Words[1], rects.Length - 1 )];
			using var jobScope = painter.Scope();
			if ( placed.Turns != 0 )
			{
				painter.Translate( placed.Rect.Position );
				painter.Rotate( placed.Turns * 360f );
				painter.Translate( -placed.Rect.Position );
			}
			switch ( job.Type )
			{
				case 0: Titanfall2RuiText.Draw( painter, state, job, placed.Rect ); break;
				case 1: DrawImage( painter, state, job, placed.Rect ); break;
				case 2:
					if ( Titanfall2RuiRadial.Supports( state, job ) ) Titanfall2RuiRadial.Draw( painter, state, job, placed.Rect );
					break;
			}
		}
	}

	internal static bool TryCheckArtwork( Titanfall2RuiState state, out string error )
	{
		var asset = state.Asset;
		error = null;
		if ( asset.Jobs.Length != asset.DeclaredJobs )
			error = $"decoded {asset.Jobs.Length} of {asset.DeclaredJobs} draw jobs";
		foreach ( var job in asset.Jobs )
		{
			if ( error is not null ) break;
			var transform = job.Words[1];
			if ( transform >= asset.Transforms.Length || (transform >= 3 && !asset.Transforms[transform].HasValue) )
			{
				error = $"job {job.Offset}: missing transform {transform}";
				break;
			}
			if ( job.Type == 0 )
			{
				if ( !Titanfall2RuiText.TryCheckFont( state, job, out error ) ) break;
				continue;
			}
			if ( job.Type == 2 && !Titanfall2RuiRadial.Supports( state, job ) )
			{
				error = $"job {job.Offset}: unsupported radial style or image";
				break;
			}
			var imageSlot = job.Words[2];
			// Scorch alternates four real arcs and four authored invalid-image handles.
			if ( state.HasNullImageHandle( imageSlot ) ) continue;
			var image = state.ImageAt( imageSlot );
			if ( image == "white" || state.ReadyImages.Contains( image ) ) continue;
			if ( image is null || state.Mount is null || !state.Mount.TryGetUiAtlasImageTexture( image, true, out _ ) )
			{
				error = $"job {job.Offset}: missing atlas image {image ?? "(unbound)"}";
				break;
			}
			state.ReadyImages.Add( image );
		}
		return error is null;
	}

	static void DrawImage( Painter painter, Titanfall2RuiState state, Titanfall2RuiAsset.Job job, Rect rect )
	{
		var w = job.Words;
		if ( state.ImageAt( w[2] ) is not { } name ) return;
		var styleIdx = w[^1] & 0xff;
		var style = styleIdx < state.Asset.Styles.Length ? state.Asset.Styles[styleIdx] : null;
		var color = style is null ? Color.White : Linear( state.F( style[1] ), state.F( style[2] ), state.F( style[3] ), state.F( style[4] ) );
		if ( color.a <= 0.002f ) return;
		var crop0 = new Vector2( state.F( w[4] ), state.F( w[5] ) );
		var crop1 = new Vector2( state.F( w[6] ), state.F( w[7] ) );
		var uv0 = new Vector2( state.F( w[8] ), state.F( w[9] ) );
		var uv1 = new Vector2( state.F( w[10] ), state.F( w[11] ) );
		var drawn = new Rect( rect.Position + crop0 * rect.Size, (crop1 - crop0) * rect.Size );
		var a = Vector2.Lerp( uv0, uv1, crop0 );
		var b = Vector2.Lerp( uv0, uv1, crop1 );
		// Smart Core's HUD style emits RGB with zero output alpha. Painter's Lighten
		// uses source-alpha + one; retain texel/tint alpha as the source contribution.
		if ( !_linear && style is not null && state.F( style[13] ) == 0f ) painter.BlendMode = BlendMode.Lighten;
		Titanfall2RuiImages.Draw( painter, state.Mount, name, drawn, a, b, color );
	}

	internal static Color LinearToSrgb( Color linear )
	{
		static float Encode( float x ) => x <= 0.0031308f ? Math.Max( x, 0 ) * 12.92f : 1.055f * MathF.Pow( x, 1f / 2.4f ) - 0.055f;
		return new Color( Encode( linear.r ), Encode( linear.g ), Encode( linear.b ), Math.Clamp( linear.a, 0, 1 ) );
	}

	internal static Color Linear( float r, float g, float b, float a )
	{
		if ( _linear ) return new Color( Math.Max( r, 0 ), Math.Max( g, 0 ), Math.Max( b, 0 ), Math.Clamp( a, 0, 1 ) );
		return LinearToSrgb( new Color( r, g, b, a ) );
	}
}

internal static class Titanfall2RuiImages
{
	internal static void Draw( Painter painter, Titanfall2Mount mount, string name, Rect rect, Vector2 uv0, Vector2 uv1, Color color )
	{
		if ( rect.Width <= 0 || rect.Height <= 0 ) return;
		if ( name.Equals( "white", StringComparison.OrdinalIgnoreCase ) )
		{
			Quad( painter, rect, null, default, default, color );
			return;
		}
		if ( mount is null || !mount.TryGetUiAtlasImageTexture( name, restoreCanvas: true, out var texture ) )
			return;

		var span = uv1 - uv0;
		Vector2 At( Vector2 uv ) => rect.Position + new Vector2(
			MathF.Abs( span.x ) < 1e-6f ? 0 : (uv.x - uv0.x) / span.x,
			MathF.Abs( span.y ) < 1e-6f ? 0 : (uv.y - uv0.y) / span.y ) * rect.Size;

		var min = Vector2.Min( uv0, uv1 );
		var max = Vector2.Max( uv0, uv1 );
		var mirror = new Vector2( span.x < 0 ? -1 : 1, span.y < 0 ? -1 : 1 );

		for ( var cy = MathF.Floor( min.y ); cy < max.y && cy < min.y + 64; cy++ )
		{
			for ( var cx = MathF.Floor( min.x ); cx < max.x && cx < min.x + 64; cx++ )
			{
				var cell = new Vector2( cx, cy );
				var lo = Vector2.Max( min, cell );
				var hi = Vector2.Min( max, cell + Vector2.One );
				if ( lo.x >= hi.x || lo.y >= hi.y ) continue;
				var p0 = At( lo );
				var p1 = At( hi );
				var drawn = new Rect( Vector2.Min( p0, p1 ), Vector2.Max( p0, p1 ) - Vector2.Min( p0, p1 ) );
				Quad( painter, drawn, texture, lo - cell, hi - cell, color, mirror );
			}
		}
	}

	static void Quad( Painter painter, Rect rect, Texture texture, Vector2 a0, Vector2 a1, Color color, Vector2? mirror = null )
	{
		using var scope = painter.Scope();
		if ( mirror is { } m && m != Vector2.One )
		{
			var center = rect.Center;
			painter.Translate( center );
			painter.Scale( m );
			painter.Translate( -center );
		}
		painter.Stroke = Stroke.None;
		if ( texture is null )
		{
			painter.Fill = Fill.Solid( color );
			painter.Rect( rect );
			return;
		}
		var uvSpan = a1 - a0;
		if ( MathF.Abs( uvSpan.x ) < 1e-6f || MathF.Abs( uvSpan.y ) < 1e-6f ) return;
		var size = rect.Size / uvSpan;
		painter.Fill = Fill.Image( texture, color, Length.Pixels( size.x ), Length.Pixels( size.y ),
			Length.Pixels( -a0.x * size.x ), Length.Pixels( -a0.y * size.y ) );
		painter.Rect( rect );
	}
}

internal static class Titanfall2RuiText
{
	static (Titanfall2WeaponFont Font, float Size, float Stretch, Color Color) Style( Titanfall2RuiState state, Titanfall2RuiAsset.Job job )
	{
		var styleIdx = job.Words[2] & 0xff;
		if ( styleIdx >= state.Asset.Styles.Length ) return default;
		var style = state.Asset.Styles[styleIdx];
		if ( style.Length <= 21 || style[0] != 0 ) return default;
		if ( state.Mount is null || !state.Mount.TryGetWeaponFont( style[15], out var font, out _ ) ) return default;
		var size = state.F( style[20] );
		var stretch = state.F( style[21] ) is var k and > 0 ? k : 1f;
		var color = Titanfall2RuiRenderer.Linear( state.F( style[1] ), state.F( style[2] ), state.F( style[3] ), state.F( style[4] ) );
		return (font, size, stretch, color);
	}

	internal static bool TryCheckFont( Titanfall2RuiState state, Titanfall2RuiAsset.Job job, out string error )
	{
		error = null;
		var index = job.Words[2] & 0xff;
		if ( index >= state.Asset.Styles.Length || state.Asset.Styles[index][0] != 0 )
		{
			error = $"job {job.Offset}: missing text style {index}";
			return false;
		}
		var style = state.Asset.Styles[index];
		var text = state.TextAt( job.Words[4] );
		if ( string.IsNullOrEmpty( text ) || state.F( style[4] ) <= 0.002f ) return true;
		if ( state.Mount is null || !state.Mount.TryGetWeaponFont( style[15], out var font, out _ ) )
		{
			error = $"job {job.Offset}: missing font {style[15]}";
			return false;
		}
		foreach ( var c in text )
		{
			if ( font.Data.TryFindGlyph( c, out _ ) ) continue;
			error = $"job {job.Offset}: font {style[15]} has no glyph U+{(int)c:X4}";
			return false;
		}
		return true;
	}

	internal static Vector2 Measure( Titanfall2RuiState state, Titanfall2RuiAsset.Job job )
	{
		var (font, size, stretch, _) = Style( state, job );
		if ( font is null || size <= 0 ) return default;
		var width = 0f;
		foreach ( var c in state.TextAt( job.Words[4] ) )
		{
			if ( font.Data.TryFindGlyph( c, out var glyph ) )
				width += glyph.Advance * size * stretch;
		}
		return new Vector2( width, (font.Ascent + font.Descent) * size );
	}

	internal static void Draw( Painter painter, Titanfall2RuiState state, Titanfall2RuiAsset.Job job, Rect rect )
	{
		var (font, size, stretch, color) = Style( state, job );
		if ( font is null || size <= 0 || color.a <= 0.002f ) return;
		var pen = rect.Left;
		var baseline = rect.Top + font.Ascent * size;
		var drawnEm = size * Titanfall2RuiRenderer.PixelScale;
		foreach ( var c in state.TextAt( job.Words[4] ) )
		{
			if ( !font.TryGetOrBakeRuiGlyph( c, drawnEm, out var glyph ) ) continue;
			if ( glyph.Texture is { IsValid: true } texture )
			{
				var box = glyph.Bounds;
				painter.Texture( texture, new Rect( pen + box.Left * size * stretch, baseline + box.Top * size,
					box.Width * size * stretch, box.Height * size ), color );
			}
			pen += glyph.Advance * size * stretch;
		}
	}
}
