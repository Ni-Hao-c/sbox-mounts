using System.Buffers.Binary;
using System.Text;

/// <summary>
/// A compiled Titanfall 2 RUI asset (ui v30) read from a ui*.rpak archive:
/// canvas size, initial data block, named arguments, transform ops, rotations,
/// styles, and text/image render jobs.
/// </summary>
internal sealed class Titanfall2RuiAsset
{
	internal readonly record struct Transform( int Kind, ushort[] Words );
	internal readonly record struct Rotation( int Transform, ushort Turns, ushort PivotX, ushort PivotY, int BeforeTransform );
	internal readonly record struct Job( int Type, int Offset, ushort[] Words );

	internal string Name { get; init; }
	internal string Source { get; init; }
	internal Vector2 Size { get; init; }
	internal int DataSize { get; init; }
	internal int DeclaredJobs { get; init; }
	internal byte[] Defaults { get; init; }
	internal IReadOnlyDictionary<string, (int Offset, int Type)> Args { get; init; }
	/// <summary>Indexed by transform; indices 0..2 are the root canvas.</summary>
	internal Transform?[] Transforms { get; init; }
	internal Rotation[] Rotations { get; init; }
	internal ushort[][] Styles { get; init; }
	internal Job[] Jobs { get; init; }
}

internal static class RpakRuiAssetReader
{
	const int HeaderSize = 0x68;
	const int StyleByteSize = 52;
	const int StyleWordCount = 26;
	const int MaxSlotCount = 1024;
	const int MaxTransformCount = 1024;
	const int MaxStyleCount = 512;
	const int MaxJobCount = 512;
	const int MaxOpsBytes = 8192;
	const int MaxJobBytes = 8192;

	internal static bool TryRead( RpakArchive archive, RpakAsset asset, out Titanfall2RuiAsset rui, out string error )
	{
		rui = null;
		error = null;
		try
		{
			if ( asset.Type != "ui" || asset.Version != 30 )
			{
				error = "Asset is not a ui v30 RUI asset.";
				return false;
			}
			if ( !archive.TryReadAsset( asset, out var data, out error ) ) return false;
			var header = data.Header;
			if ( header is null || header.Length < HeaderSize )
			{
				error = "Truncated ui v30 header.";
				return false;
			}

			RpakPagePointer Pointer( int offset ) => new(
				BinaryPrimitives.ReadInt32LittleEndian( header.AsSpan( offset, 4 ) ),
				BinaryPrimitives.ReadInt32LittleEndian( header.AsSpan( offset + 4, 4 ) ) );

			if ( !TryReadNullTerminatedAscii( archive, Pointer( 0 ), out var rawName ) )
			{
				error = "Invalid RUI asset name.";
				return false;
			}

			var canvas = new Vector2(
				BinaryPrimitives.ReadSingleLittleEndian( header.AsSpan( 0x18, 4 ) ),
				BinaryPrimitives.ReadSingleLittleEndian( header.AsSpan( 0x1C, 4 ) ) );
			if ( !float.IsFinite( canvas.x ) || !float.IsFinite( canvas.y ) || canvas.x < 1 || canvas.y < 1 || canvas.x > 4096 || canvas.y > 4096 )
			{
				error = "Invalid RUI canvas size.";
				return false;
			}

			var slots = U16( header, 0x40 );
			var dataSize = U16( header, 0x44 );
			var defaultsSize = U16( header, 0x46 );
			var styleCount = U16( header, 0x48 );
			var transformCount = U16( header, 0x4A );
			var jobCount = U16( header, 0x4C );

			if ( slots > MaxSlotCount
				|| styleCount > MaxStyleCount || transformCount > MaxTransformCount || jobCount > MaxJobCount )
			{
				error = "RUI table counts exceed bounds.";
				return false;
			}

			byte[] defaults = [];
			if ( defaultsSize > 0 && !archive.TryReadPagePointer( Pointer( 0x08 ), defaultsSize, out defaults, out error ) )
				return false;

			var args = new Dictionary<string, (int Offset, int Type)>( StringComparer.OrdinalIgnoreCase );
			if ( slots > 0 )
			{
				var argNamesPtr = Pointer( 0x28 );
				if ( archive.TryReadPagePointer( Pointer( 0x38 ), slots * 8, out var argTable, out _ ) )
				{
					for ( var i = 0; i < slots; i++ )
					{
						var slot = argTable.AsSpan( i * 8, 8 );
						int type = BinaryPrimitives.ReadUInt16LittleEndian( slot );
						int offset = BinaryPrimitives.ReadUInt16LittleEndian( slot[2..] );
						if ( type == 0 && offset == 0 ) continue;
						int nameOff = BinaryPrimitives.ReadUInt16LittleEndian( slot[4..] );
						if ( argNamesPtr.Index >= 0 && TryReadNullTerminatedAscii( archive, argNamesPtr with { Offset = argNamesPtr.Offset + nameOff }, out var argName ) )
							args.TryAdd( argName, (offset, type) );
					}
				}
			}

			var transforms = new Titanfall2RuiAsset.Transform?[transformCount];
			var rotations = new List<Titanfall2RuiAsset.Rotation>();
			var opsPtr = Pointer( 0x10 );
			var stylesPtr = Pointer( 0x50 );
			var opsLength = opsPtr.Index == stylesPtr.Index && stylesPtr.Offset > opsPtr.Offset
				? Math.Min( MaxOpsBytes, stylesPtr.Offset - opsPtr.Offset )
				: 2048;
			if ( opsLength >= 2 && TryReadPagePrefix( archive, opsPtr, opsLength, out var ops ) )
			{
				for ( int at = 0, next = 3; at + 2 <= ops.Length; )
				{
					int op = ops[at];
					int count = ops[at + 1];
					at += 2;
					// Rotation batches reference existing transforms, including after the final allocation.
					if ( next >= transformCount && op != 0xB ) break;
					var words = op switch { 4 or 6 => 5, 7 => 10, 0xB => 4, _ => -1 };
					if ( words < 0 || count == 0 || at + count * words * 2 > ops.Length ) break;
					for ( var i = 0; i < count; i++, at += words * 2 )
					{
						var entry = new ushort[words];
						for ( var w = 0; w < words; w++ )
							entry[w] = BinaryPrimitives.ReadUInt16LittleEndian( ops.AsSpan( at + w * 2, 2 ) );
						if ( op == 0xB ) rotations.Add( new( entry[0], entry[1], entry[2], entry[3], next ) );
						else if ( next < transformCount ) transforms[next++] = new( op == 7 ? 7 : 4, entry );
					}
				}
			}

			var styles = new ushort[styleCount][];
			if ( styleCount > 0 )
			{
				if ( !archive.TryReadPagePointer( stylesPtr, styleCount * StyleByteSize, out var styleBytes, out error ) )
					return false;
				for ( var i = 0; i < styleCount; i++ )
				{
					styles[i] = new ushort[StyleWordCount];
					for ( var w = 0; w < StyleWordCount; w++ )
						styles[i][w] = BinaryPrimitives.ReadUInt16LittleEndian( styleBytes.AsSpan( i * StyleByteSize + w * 2, 2 ) );
				}
			}

			var jobs = new List<Titanfall2RuiAsset.Job>( jobCount );
			if ( jobCount > 0 )
			{
				var maxJobBytes = Math.Min( MaxJobBytes, Math.Max( 42, jobCount * 42 ) );
				if ( TryReadPagePrefix( archive, Pointer( 0x58 ), maxJobBytes, out var jobBytes ) )
				{
					for ( int i = 0, at = 0; i < jobCount && at + 2 <= jobBytes.Length; i++ )
					{
						int type = BinaryPrimitives.ReadUInt16LittleEndian( jobBytes.AsSpan( at, 2 ) );
						var size = type switch { 0 => 18, 1 => 42, 2 => 26, _ => 0 };
						if ( size == 0 || at + size > jobBytes.Length ) break;
						var words = new ushort[size / 2];
						for ( var w = 0; w < words.Length; w++ )
							words[w] = BinaryPrimitives.ReadUInt16LittleEndian( jobBytes.AsSpan( at + w * 2, 2 ) );
						jobs.Add( new( type, at, words ) );
						at += size;
					}
				}
			}

			rui = new Titanfall2RuiAsset
			{
				Name = rawName,
				Source = archive.FilePath,
				Size = canvas,
				DataSize = dataSize,
				DeclaredJobs = jobCount,
				Defaults = defaults,
				Args = args,
				Transforms = transforms,
				Rotations = rotations.ToArray(),
				Styles = styles,
				Jobs = jobs.ToArray()
			};
			return true;
		}
		catch ( Exception exception )
		{
			rui = null;
			error = exception.Message;
			return false;
		}
	}

	static bool TryReadNullTerminatedAscii( RpakArchive archive, RpakPagePointer pointer, out string value )
	{
		value = null;
		if ( !TryReadPagePrefix( archive, pointer, 128, out var bytes ) ) return false;
		var end = Array.IndexOf( bytes, (byte)0 );
		if ( end <= 0 || bytes.AsSpan( 0, end ).ContainsAnyExceptInRange( (byte)32, (byte)126 ) ) return false;
		value = Encoding.ASCII.GetString( bytes, 0, end );
		return true;
	}

	static bool TryReadPagePrefix( RpakArchive archive, RpakPagePointer pointer, int maxLength, out byte[] bytes )
	{
		bytes = null;
		if ( pointer.Index < 0 || pointer.Offset < 0 || maxLength <= 0 ) return false;
		if ( archive.TryReadPagePointer( pointer, maxLength, out bytes, out _ ) ) return true;
		// When the requested cap reaches past the end of the page, shrink to what remains.
		for ( var size = maxLength / 2; size >= 4; size /= 2 )
		{
			if ( archive.TryReadPagePointer( pointer, size, out bytes, out _ ) ) return true;
		}
		return false;
	}

	static ushort U16( byte[] bytes, int offset ) => BinaryPrimitives.ReadUInt16LittleEndian( bytes.AsSpan( offset, 2 ) );
}
