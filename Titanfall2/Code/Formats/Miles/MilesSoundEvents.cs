using System.Buffers.Binary;
using System.Text;

// Miles v13: bank +0x60 is the exact event-name index, +0x68 the action data,
// +0x70 strings, +0x78 controller curves, +0x80 source-selection trees.
// Verified against retail mileswin64.dll (event lookup 0x180026A70,
// action walking 0x180021150, source selection 0x180027FC0).
// Keep only the index in memory; read and cache requested definitions on demand.
sealed class MilesSoundEventCatalog
{
	readonly Func<Stream> _open;
	readonly long _length;
	readonly string _bankName;
	readonly int _actions, _strings, _curves, _nodes, _nodeEnd;
	readonly Dictionary<string, int> _index = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, (MilesSoundEvent Event, string Error)> _cache = new( StringComparer.OrdinalIgnoreCase );

	internal MilesSoundEventCatalog( byte[] bank, Func<Stream> open, string bankName = "general" )
	{
		_open = open;
		_length = bank.Length;
		_bankName = bankName;
		int Offset( int at )
		{
			var value = BinaryPrimitives.ReadUInt64LittleEndian( bank.AsSpan( at, 8 ) );
			if ( value > (ulong)bank.Length ) throw new InvalidDataException( "Miles event table is outside the bank." );
			return (int)value;
		}
		var index = Offset( 0x60 );
		_actions = Offset( 0x68 ); _strings = Offset( 0x70 ); _curves = Offset( 0x78 );
		_nodes = Offset( 0x80 ); _nodeEnd = Offset( 0x88 );
		var count = BinaryPrimitives.ReadUInt32LittleEndian( bank.AsSpan( 0xa8, 4 ) );
		if ( index < 0xc0 || _actions < index || _strings < _actions || _curves < _strings
			|| _nodes < _curves || _nodeEnd < _nodes || count > 100_000 || count * 8 != _actions - index )
			throw new InvalidDataException( "Invalid Miles v13 event tables." );
		for ( var i = 0; i < count; i++ )
		{
			var row = index + i * 8;
			var nameOffset = BinaryPrimitives.ReadUInt32LittleEndian( bank.AsSpan( row, 4 ) );
			var actionOffset = BinaryPrimitives.ReadUInt32LittleEndian( bank.AsSpan( row + 4, 4 ) );
			if ( nameOffset >= _curves - _strings || actionOffset >= _strings - _actions )
				throw new InvalidDataException( "Miles event index exceeds its table." );
			var start = _strings + (int)nameOffset;
			var end = Array.IndexOf( bank, (byte)0, start, Math.Min( 1024, _curves - start ) );
			if ( end < 0 ) throw new InvalidDataException( "Unterminated Miles event name." );
			_index[Encoding.UTF8.GetString( bank, start, end - start )] = _actions + (int)actionOffset;
		}
	}

	internal bool TryGet( string name, out MilesSoundEvent result, out string error )
	{
		result = null; error = null;
		if ( string.IsNullOrWhiteSpace( name ) ) return false;
		lock ( _cache )
		{
			if ( _cache.TryGetValue( name, out var cached ) ) { result = cached.Event; error = cached.Error; return result is not null; }
			if ( !_index.ContainsKey( name ) ) { error = "exact event not found"; return false; }
			try
			{
				using var stream = _open();
				var reader = new Reader( this, stream );
				var layers = new List<MilesSoundLayer>();
				var actions = new List<MilesSoundAction>();
				var path = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
				Append( name, 0 );
				result = new( name, layers.ToArray(), actions.ToArray() );
				void Append( string eventName, int depth )
				{
					if ( depth >= 16 || !path.Add( eventName ) ) throw new InvalidDataException( "Cyclic or excessively deep Miles event reference." );
					try
					{
						if ( !_index.TryGetValue( eventName, out var address ) ) throw new InvalidDataException( "Exact referenced Miles event not found: " + eventName );
						for ( var i = 0; i < 64; i++ )
						{
							var header = reader.Bytes( address, 4, _actions, _strings );
							var type = header[0] & 15;
							var size = type == 10 ? 4 : header[1] * 4;
							if ( size < 4 ) throw new InvalidDataException( "Zero-sized Miles action." );
							var data = reader.Bytes( address, size, _actions, _strings );
							if ( type == 8 && size == 12 && U32( data, 4 ) == 0 )
							{
								// Retail Heavy impacts use this exact same-bank event action:
								// Default -> Concrete, Grass -> Dirt, Mud/Sand -> own layer + Dirt.
								// Reject other routing/settings rather than approximating them.
								var reference = reader.String( U32( data, 8 ) );
								var prefix = "/" + _bankName + "/";
								if ( !reference.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) )
									throw new InvalidDataException( "Unsupported cross-bank Miles event reference." );
								Append( reference[prefix.Length..], depth + 1 );
							}
							else if ( type == 2 )
							{
								if ( actions.Count >= 256 ) throw new InvalidDataException( "Miles event action limit exceeded." );
								actions.Add( reader.StopAction( data ) );
							}
							else
							{
								// Do not partially play an event with unknown commands.
								if ( type != 0 || size < 140 ) throw new InvalidDataException( $"Unsupported Miles action {type}." );
								if ( actions.Count >= 256 ) throw new InvalidDataException( "Miles event action limit exceeded." );
								var flags = U32( data, 136 );
								MilesSoundValue Value( int offset, uint flag ) => (flags & flag) != 0
									? new( 0, reader.Curve( U32( data, offset ) ) ) : new( F32( data, offset ), null );
								var pitchRatio = F32( data, 28 ) is > 0 and var pr ? pr : 1f;
								var distBase = F32( data, 32 ) is > 0 and var db ? db : 1f;
								var distMul = (flags & 0x200) != 0 || F32( data, 104 ) <= 0 ? 1f : F32( data, 104 );
								var layer = new MilesSoundLayer( reader.Choice( U32( data, 60 ) ), Value( 92, 1 ), Value( 88, 4 ),
									Value( 84, 32 ), reader.Curve( U32( data, 40 ) ), F32( data, 24 ), F32( data, 8 ),
									F32( data, 12 ), F32( data, 16 ), U16( data, 56 ), F32( data, 4 ),
									pitchRatio, distBase * distMul, Value( 108, 8 ), reader.VolumeEnvelope( data ), Value( 112, 16 ) );
								layers.Add( layer );
								actions.Add( new MilesSoundPlayAction( _bankName, eventName, layer ) );
							}
							address += size;
							if ( (header[0] & 16) != 0 ) return;
						}
						throw new InvalidDataException( "Unterminated Miles event action list." );
					}
					finally { path.Remove( eventName ); }
				}
			}
			catch ( Exception exception ) { error = exception.Message; }
			_cache[name] = (result, error);
			return result is not null;
		}
	}

	static uint U32( byte[] data, int at ) => BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( at, 4 ) );
	static ushort U16( byte[] data, int at ) => BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( at, 2 ) );
	static float F32( byte[] data, int at )
	{
		var value = BitConverter.Int32BitsToSingle( (int)U32( data, at ) );
		if ( !float.IsFinite( value ) ) throw new InvalidDataException( "Non-finite Miles sound setting." );
		return value;
	}

	sealed class Reader( MilesSoundEventCatalog owner, Stream stream )
	{
		readonly Dictionary<uint, MilesSoundCurve> _curves = [];
		int _visited;
		internal byte[] Bytes( long address, int count, int begin, int end )
		{
			if ( count < 0 || address < begin || address > end - count || address > owner._length - count )
				throw new InvalidDataException( "Miles sound definition exceeds its table." );
			var bytes = new byte[count];
			stream.Position = address; stream.ReadExactly( bytes );
			return bytes;
		}
		internal string String( uint offset )
		{
			var at = owner._strings + (long)offset;
			var data = Bytes( at, (int)Math.Min( 1024, owner._curves - at ), owner._strings, owner._curves );
			var end = Array.IndexOf( data, (byte)0 );
			if ( end < 0 ) throw new InvalidDataException( "Unterminated Miles source name." );
			return Encoding.UTF8.GetString( data, 0, end );
		}
		internal MilesSoundStopAction StopAction( byte[] action )
		{
			const uint ExactEventName = 0x40;
			if ( action.Length != 24 || U16( action, 2 ) != 0 || U32( action, 8 ) != ExactEventName
				|| U32( action, 12 ) != 0 || U32( action, 20 ) != 0 )
				throw new InvalidDataException( "Unsupported Miles action 2 routing or operation." );
			var target = String( U32( action, 4 ) );
			var prefix = owner._bankName + "/";
			if ( !target.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) || target.Length == prefix.Length
				|| target[prefix.Length..].Contains( '/' ) || target.Any( char.IsControl ) )
				throw new InvalidDataException( "Unsupported Miles action 2 event target: " + target );
			var fade = F32( action, 16 );
			if ( fade < 0 && fade != -1f ) throw new InvalidDataException( "Invalid Miles action 2 fade time." );
			// 0x18002B4C0 routes exact bank/event; 0x18002B0D0 uses the target fade for -1.
			return new( owner._bankName, target[prefix.Length..], fade == -1f ? null : fade );
		}
		internal MilesSoundEnvelope VolumeEnvelope( byte[] action )
		{
			var offset = U32( action, 36 );
			if ( offset == uint.MaxValue ) return null;
			var clock = (MilesSoundEnvelopeClock)action[126];
			if ( clock is not (MilesSoundEnvelopeClock.SampleFraction or MilesSoundEnvelopeClock.ElapsedSeconds) )
				throw new InvalidDataException( $"Unsupported Miles volume envelope clock {action[126]}." );
			// Retail voice update 0x18001C381: +125 stops strictly after the final point.
			return new( Curve( offset, requiresController: false ), clock, action[125] != 0 );
		}
		internal MilesSoundCurve Curve( uint offset, bool requiresController = true )
		{
			if ( offset == uint.MaxValue ) return null;
			if ( _curves.TryGetValue( offset, out var curve ) )
			{
				if ( requiresController && curve.Controller is null ) throw new InvalidDataException( "Miles controller curve has no controller." );
				return curve;
			}
			var at = owner._curves + (long)offset;
			var header = Bytes( at, 8, owner._curves, owner._nodes );
			var count = header[0];
			if ( count is < 2 or > 64 ) throw new InvalidDataException( "Invalid Miles controller point count." );
			var data = Bytes( at, 8 + count * 4 + count * 20, owner._curves, owner._nodes );
			var points = Enumerable.Range( 0, count ).Select( i => F32( data, 8 + i * 4 ) ).ToArray();
			if ( points.Zip( points.Skip( 1 ), (a, b) => b < a ).Any( bad => bad ) )
				throw new InvalidDataException( "Unordered Miles controller points." );
			var segments = Enumerable.Range( 0, count ).Select( i => {
				var row = 8 + count * 4 + i * 20;
				return new MilesSoundCurve.Segment( F32( data, row ), F32( data, row + 4 ), F32( data, row + 8 ), F32( data, row + 12 ), data[row + 16], data[row + 17], data[row + 18] );
			} ).ToArray();
			var controllerOffset = U32( header, 4 );
			if ( requiresController && controllerOffset == uint.MaxValue ) throw new InvalidDataException( "Miles controller curve has no controller." );
			var controller = controllerOffset == uint.MaxValue ? null : String( controllerOffset );
			return _curves[offset] = new( controller, points, segments );
		}
		internal MilesSoundChoice Choice( uint baseOffset, uint offset = 0, int depth = 0 )
		{
			if ( depth >= 16 || ++_visited > 2048 ) throw new InvalidDataException( "Miles source tree limit exceeded." );
			var at = owner._nodes + (long)baseOffset + offset;
			var header = Bytes( at, 8, owner._nodes, owner._nodeEnd );
			if ( header[0] == 1 )
			{
				var data = Bytes( at, 40, owner._nodes, owner._nodeEnd );
				if ( data[4] != 0 || data[5] != 0 || data[6] != 0 || U32( data, 36 ) != uint.MaxValue )
					throw new InvalidDataException( "Unsupported Miles source cropping or name controller." );
				var name = String( U32( data, 32 ) );
				if ( string.IsNullOrWhiteSpace( name ) || name.Contains( ':' ) || name.Contains( ".." ) || name.Any( char.IsControl ) )
					throw new InvalidDataException( "Invalid Miles event source name." );
				return new( "sound/" + name.TrimStart( '/' ).Replace( '\\', '/' ), data[1], 0, [] );
			}
			if ( header[0] != 0 || header[3] == 0 ) throw new InvalidDataException( $"Unsupported Miles source node {header[0]}." );
			var children = Bytes( at + 8, header[3] * 4, owner._nodes, owner._nodeEnd );
			return new( null, header[1], header[2] & 15,
				Enumerable.Range( 0, header[3] ).Select( i => Choice( baseOffset, U32( children, i * 4 ), depth + 1 ) ).ToArray() );
		}
	}
}

sealed record MilesSoundEvent( string Name, MilesSoundLayer[] Layers, MilesSoundAction[] Actions = null );
abstract record MilesSoundAction;
sealed record MilesSoundPlayAction( string Bank, string EventName, MilesSoundLayer Layer ) : MilesSoundAction;
sealed record MilesSoundStopAction( string Bank, string EventName, float? FadeOutMilliseconds ) : MilesSoundAction;
sealed record MilesSoundLayer( MilesSoundChoice Choice, MilesSoundValue Volume, MilesSoundValue Pitch,
	MilesSoundValue Delay, MilesSoundCurve Distance, float Gain, float VolumeRandom, float PitchRandom, float DelayRandom,
	int Repeats, float Priority, float PitchRatio = 1f, float DistanceScale = 1f, MilesSoundValue FadeIn = default,
	MilesSoundEnvelope VolumeEnvelope = null, MilesSoundValue FadeOut = default );
enum MilesSoundEnvelopeClock { SampleFraction, ElapsedSeconds }
sealed record MilesSoundEnvelope( MilesSoundCurve Curve, MilesSoundEnvelopeClock Clock, bool StopAtEnd );
readonly record struct MilesSoundValue( float Constant, MilesSoundCurve Curve )
{
	internal float Evaluate( MilesSoundContext context ) => Curve?.Evaluate( context.Value( Curve.Controller ) ) ?? Constant;
	internal float Evaluate( MilesSoundContext context, float min, float max ) => Curve?.Evaluate( context.Value( Curve.Controller ), min, max ) ?? Constant;
}
readonly record struct MilesSoundContext( float Distance, float AmmoClipPercent )
{
	// Direction/occlusion routing remains a dry, on-axis approximation. Never use a
	// guessed event or sample when an environmental controller is unavailable.
	internal float Value( string name ) => name switch
	{
		"AutoDistance" or "ManualDistance" => Distance,
		"AmmoClipPct" => AmmoClipPercent,
		_ => 0
	};
}
sealed record MilesSoundChoice( string Source, int Weight, int Mode, MilesSoundChoice[] Children )
{
	internal IEnumerable<string> Sources => Source is not null ? [Source] : Children.SelectMany( child => child.Sources );
}

sealed record MilesSoundCurve( string Controller, float[] Points, MilesSoundCurve.Segment[] Segments )
{
	internal readonly record struct Segment( float Start, float End, float A, float B, int Shape, byte Before = 0, byte After = 0 );
	internal float Evaluate( float value ) => Evaluate( value, Segments[0].Start, Segments[^1].End );
	internal float Evaluate( float value, float min, float max )
	{
		if ( value < Points[0] ) return Outside( Segments[0].Before, Segments[0].Start, min, max );
		if ( value == Points[0] ) return Segments[0].Start;
		if ( value > Points[^1] ) return Outside( Segments[^1].After, Segments[^1].End, min, max );
		if ( value == Points[^1] ) return Segments[^1].End;
		static float Outside( byte mode, float own, float lo, float hi ) => mode switch { 1 => lo, 2 => hi, _ => own };
		var i = 0;
		while ( i < Points.Length - 2 && value > Points[i + 1] ) i++;
		var s = Segments[i];
		var width = Points[i + 1] - Points[i];
		if ( width < 0.0000024f || s.Shape == 2 ) return s.Start;
		var t = Math.Clamp( (value - Points[i]) / width, 0, 1 );
		if ( s.Shape == 1 )
		{
			var m0 = MathF.Tan( s.A ) * width;
			var m1 = MathF.Tan( s.B ) * width;
			return (2*t*t*t - 3*t*t + 1) * s.Start + (t*t*t - 2*t*t + t) * m0
				+ (-2*t*t*t + 3*t*t) * s.End + (t*t*t - t*t) * m1;
		}
		if ( s.Shape != 0 )
		{
			var ranged = s.A != 0 || s.B != 0;
			t = Shape( s.Shape, ranged ? s.A + (s.B - s.A) * t : t );
			if ( ranged )
			{
				var start = Shape( s.Shape, s.A ); var end = Shape( s.Shape, s.B );
				t = MathF.Abs( end - start ) > 0.000001f ? (t - start) / (end - start) : 0;
			}
		}
		return s.Start + (s.End - s.Start) * t;
	}
	static float Shape( int kind, float t )
	{
		var reverse = (kind & 16) != 0;
		if ( reverse ) t = 1 - t;
		t = (kind & 15) switch
		{
			3 => t * t, 6 => t * t * t,
			4 => ((t <= 0.0001f ? -96f : MathF.Log( t ) * 14.476483f) + 96f) / 96f,
			5 => ((t <= 0.0001f ? -96f : 20 * MathF.Log10( t )) + 96f) / 96f,
			_ => t
		};
		t = Math.Clamp( t, 0, 1 );
		return reverse ? 1 - t : t;
	}
}
