using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

internal enum ProcessedCacheReadStatus
{
	Hit,
	Missing,
	Corrupt,
	Disabled,
	Unavailable
}

/// <summary>
/// Disposable derived data, never engine/GPU objects. Source fingerprints and the
/// converter assembly ID invalidate old output; incomplete/corrupt files fall back
/// to the original importer. Each file is compressed and validated on read.
/// </summary>
static class Titanfall2ProcessedCache
{
	const uint Magic = 0x43463254; // T2FC
	const int Version = 1;
	static readonly object TrimLock = new();
	// Per-session access times feed Trim()'s LRU. One touch per file is enough,
	// and it keeps a map load from issuing thousands of metadata writes.
	static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> Touched = new( StringComparer.OrdinalIgnoreCase );
	static readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> WriteGates = new( StringComparer.OrdinalIgnoreCase );
	static readonly object InFlightBuildsLock = new();
	static readonly Dictionary<string, Task> InFlightBuilds = new( StringComparer.OrdinalIgnoreCase );
	internal static readonly JsonSerializerOptions JsonOptions = new()
	{
		IncludeFields = true,
		IgnoreReadOnlyProperties = true,
		// Imported BSP metadata can contain non-finite lighting-origin values.
		// Preserve them losslessly; validating probe coordinates is a separate
		// concern and must not prevent the entire map's cache from being written.
		NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
	};
	static long _mapHits, _mapMisses, _modelHits, _modelMisses, _textureHits, _textureMisses, _materialHits, _materialMisses, _writes, _rejected, _writeFailures;
	static int _rejectionWarnings;

	internal static string Root => Titanfall2Storage.Normalize( Path.Combine( Titanfall2Storage.DataRoot, "cache/titanfall2/processed" ) );

	internal static string Key( string identity ) => Convert.ToHexString( SHA256.HashData( Encoding.UTF8.GetBytes( Titanfall2Storage.StableIdentity( identity ) ) ) );
	internal static string GetPath( string kind, string identity ) => Path.Combine( Root, $"{kind}-{Key( identity )}.t2cache" );

	internal static bool IsValid( string kind, string identity ) => TryRead( kind, identity, reader => reader.BaseStream.CopyTo( Stream.Null ) );

	internal static bool TryRead( string kind, string identity, Action<CacheReader> read ) =>
		Read( kind, identity, read ) == ProcessedCacheReadStatus.Hit;

	internal static ProcessedCacheReadStatus Read( string kind, string identity, Action<CacheReader> read )
	{
		var status = ProcessedCacheReadStatus.Disabled;
		if ( Titanfall2StreamingSettings.ProcessedCache )
		{
			if ( !Titanfall2Storage.HasWritableDataRoot )
			{
				RecordReadStatistic( kind, false );
				return ProcessedCacheReadStatus.Unavailable;
			}
			string path = null;
			try
			{
				path = GetPath( kind, identity );
				if ( !Titanfall2Storage.FileExists( path ) )
				{
					status = ProcessedCacheReadStatus.Missing;
				}
				else
				{
					using var file = Titanfall2Storage.OpenRead( path );
					using var header = new BinaryReader( file, Encoding.UTF8, leaveOpen: true );
					if ( header.ReadUInt32() != Magic || header.ReadInt32() != Version
						|| !header.ReadBytes( 32 ).AsSpan().SequenceEqual( Convert.FromHexString( Key( identity ) ) ) )
						throw new InvalidDataException( "Cache header mismatch." );
					using var compressed = new GZipStream( file, CompressionMode.Decompress );
					using var reader = new CacheReader( compressed );
					read( reader );
					// Read through the gzip footer as well, validating the CRC/truncation.
					if ( compressed.ReadByte() != -1 ) throw new InvalidDataException( "Trailing cache data." );
					status = ProcessedCacheReadStatus.Hit;
				}
			}
			catch ( Exception error )
			{
				status = ProcessedCacheReadStatus.Corrupt;
				Interlocked.Increment( ref _rejected );
				if ( Interlocked.Increment( ref _rejectionWarnings ) <= 4 )
					Titanfall2Log.Warning( $"Titanfall 2 processed cache rejected ({kind}): {error.Message}" );
			}
			if ( status == ProcessedCacheReadStatus.Hit && Touched.TryAdd( path, 0 ) )
			{
				try { Titanfall2Storage.Touch( path ); } catch ( Exception ) { }
			}
		}

		RecordReadStatistic( kind, status == ProcessedCacheReadStatus.Hit );
		return status;
	}

	/// <summary>
	/// Coalesces concurrent expensive parse/build work for the same cache key so only one
	/// producer executes at a time. The entry is evicted on completion so failures never poison retries.
	/// </summary>
	internal static Task<T> GetOrCreateAsync<T>( string kind, string identity, Func<Task<T>> build )
	{
		ArgumentNullException.ThrowIfNull( build );
		var key = $"{kind}:{Key( identity )}";
		TaskCompletionSource<T> completion;
		lock ( InFlightBuildsLock )
		{
			if ( InFlightBuilds.TryGetValue( key, out var existing ) )
				return (Task<T>)existing;
			completion = new TaskCompletionSource<T>( TaskCreationOptions.RunContinuationsAsynchronously );
			InFlightBuilds[key] = completion.Task;
		}

		_ = RunBuildAsync( key, completion, build );
		return completion.Task;
	}

	static async Task RunBuildAsync<T>( string key, TaskCompletionSource<T> completion, Func<Task<T>> build )
	{
		try
		{
			var result = await build();
			EvictInFlight( key, completion.Task );
			completion.TrySetResult( result );
		}
		catch ( OperationCanceledException error )
		{
			EvictInFlight( key, completion.Task );
			completion.TrySetCanceled( error.CancellationToken );
		}
		catch ( Exception error )
		{
			EvictInFlight( key, completion.Task );
			completion.TrySetException( error );
		}
	}

	static void EvictInFlight( string key, Task expected )
	{
		lock ( InFlightBuildsLock )
		{
			if ( InFlightBuilds.TryGetValue( key, out var current ) && ReferenceEquals( current, expected ) )
				InFlightBuilds.Remove( key );
		}
	}

	static void RecordReadStatistic( string kind, bool hit )
	{
		if ( kind == "map" )
		{
			if ( hit ) Interlocked.Increment( ref _mapHits ); else Interlocked.Increment( ref _mapMisses );
		}
		else if ( kind == "model" )
		{
			if ( hit ) Interlocked.Increment( ref _modelHits ); else Interlocked.Increment( ref _modelMisses );
		}
		else if ( kind == "texture" )
		{
			if ( hit ) Interlocked.Increment( ref _textureHits ); else Interlocked.Increment( ref _textureMisses );
		}
		else if ( kind == "material" )
		{
			if ( hit ) Interlocked.Increment( ref _materialHits ); else Interlocked.Increment( ref _materialMisses );
		}
	}

	/// <summary>
	/// Compresses one derived payload and publishes it through the writable data filesystem. Returns false when caching is
	/// disabled or the write failed; callers must keep using the freshly computed result either way.
	/// </summary>
	internal static bool Write( string kind, string identity, Action<BinaryWriter> write )
	{
		if ( !Titanfall2StreamingSettings.ProcessedCache ) return false;
		string temporary = null;
		var gate = WriteGates.GetOrAdd( $"{kind}:{Key( identity )}", static _ => new object() );
		try
		{
			lock ( gate )
			{
			var path = GetPath( kind, identity );
			if ( IsValid( kind, identity ) ) return true;
			Titanfall2Storage.CreateDirectory( Root );
			temporary = path + $".{Guid.NewGuid():N}.tmp";
			using ( var file = Titanfall2Storage.OpenWrite( temporary ) )
			{
				using var header = new BinaryWriter( file, Encoding.UTF8, leaveOpen: true );
				header.Write( Magic ); header.Write( Version ); header.Write( Convert.FromHexString( Key( identity ) ) );
				using var compressed = new GZipStream( file, CompressionLevel.Fastest, leaveOpen: true );
				using var writer = new BinaryWriter( compressed, Encoding.UTF8, leaveOpen: true );
				write( writer );
			}
			Titanfall2Storage.Publish( temporary, path );
			temporary = null;
			if ( Interlocked.Increment( ref _writes ) % 64 == 1 || kind == "map" ) Trim();
			return true;
			}
		}
		catch ( Exception exception )
		{
			if ( Interlocked.Increment( ref _writeFailures ) <= 2 )
				Titanfall2Log.Warning( $"Titanfall 2 derived cache unavailable; using original importer: {exception.Message}" );
			return false;
		}
		finally
		{
			if ( temporary is not null ) { try { Titanfall2Storage.Delete( temporary ); } catch ( IOException ) { } }
		}
	}

	static void Trim()
	{
		lock ( TrimLock )
		{
			var root = Root;
			var files = new Titanfall2DirectoryInfo( root ).GetFiles( "*.t2cache", false )
				.OrderByDescending( file => file.AccessedAt ).ToArray();
			var kept = 0L;
			var budget = (long)Titanfall2StreamingSettings.ProcessedCacheBudgetMb * 1024 * 1024;
			foreach ( var file in files )
			{
				kept += file.Length;
				if ( kept <= budget ) continue;
				// Only our flat derived-cache directory is eligible for eviction.
				if ( !string.Equals( file.DirectoryName, root, StringComparison.OrdinalIgnoreCase ) ) continue;
				try { file.Delete(); } catch ( IOException ) { }
			}
		}
	}

	internal static void WriteString( BinaryWriter writer, string value )
	{
		var bytes = Encoding.UTF8.GetBytes( value ?? string.Empty );
		writer.Write( bytes.Length ); writer.Write( bytes );
	}
	internal static void WriteArray<T>( BinaryWriter writer, T[] values ) where T : unmanaged
	{
		writer.Write( values.Length ); writer.Write( Titanfall2Binary.WriteArray( values ) );
	}
	internal static void WriteJson<T>( BinaryWriter writer, T value ) =>
		WriteArray( writer, JsonSerializer.SerializeToUtf8Bytes( value, JsonOptions ) );

	internal static CacheStatistics GetStatistics() => new(
		Interlocked.Read( ref _mapHits ), Interlocked.Read( ref _mapMisses ),
		Interlocked.Read( ref _modelHits ), Interlocked.Read( ref _modelMisses ),
		Interlocked.Read( ref _textureHits ), Interlocked.Read( ref _textureMisses ),
		Interlocked.Read( ref _materialHits ), Interlocked.Read( ref _materialMisses ),
		Interlocked.Read( ref _writes ), Interlocked.Read( ref _rejected ), Interlocked.Read( ref _writeFailures ) );
	internal readonly record struct CacheStatistics( long MapHits, long MapMisses, long ModelHits, long ModelMisses,
		long TextureHits, long TextureMisses, long MaterialHits, long MaterialMisses, long Writes, long Rejected, long WriteFailures );

	internal sealed class CacheReader( Stream stream ) : BinaryReader( stream, Encoding.UTF8, leaveOpen: true )
	{
		long _remaining = 768L * 1024 * 1024;
		internal int Count( int maximum )
		{
			var count = ReadInt32();
			if ( count < 0 || count > maximum ) throw new InvalidDataException( "Cache count outside supported range." );
			return count;
		}
		internal T[] Array<T>( int maximum = 16_000_000 ) where T : unmanaged => Blittable<T>( maximum );
		// Exact managed element size: Marshal.SizeOf would over-count bool fields, and the budget
		// below has to bound the bytes the next allocation actually asks for.
		internal T[] Blittable<T>( int maximum ) where T : unmanaged
		{
			var count = Count( maximum );
			var bytes = (long)count * System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
			_remaining -= bytes;
			if ( _remaining < 0 ) throw new InvalidDataException( "Cache allocation budget exceeded." );
			var raw = new byte[checked((int)bytes)];
			BaseStream.ReadExactly( raw );
			return Titanfall2Binary.ReadArray<T>( raw );
		}
		internal string Text() => Text( 16384 );
		internal string Text( int maximum ) => Encoding.UTF8.GetString( Blittable<byte>( maximum ) );
		internal T Json<T>() => JsonSerializer.Deserialize<T>( Array<byte>( 64 * 1024 * 1024 ), JsonOptions )
			?? throw new InvalidDataException( "Missing cache metadata." );
	}
}

public partial class Titanfall2Mount
{
	string _contentFingerprint;
	internal string ContentFingerprint => _contentFingerprint ??= BuildContentFingerprint();
	string BuildContentFingerprint()
	{
		var identity = new StringBuilder( Titanfall2BuildIdentity.VersionId.ToString() );
		identity.Append( _root ).Append( _contentSnapshot?.Revision );
		try
		{
			if ( !string.IsNullOrEmpty( _root ) )
			{
				foreach ( var folder in new[] { Path.Combine( _root, "vpk" ), Path.Combine( _root, "r2", "paks", "Win64" ) } )
					foreach ( var path in Titanfall2Storage.Files( folder ).Where( path =>
						path.EndsWith( ".vpk", StringComparison.OrdinalIgnoreCase ) || path.EndsWith( ".rpak", StringComparison.OrdinalIgnoreCase )
						|| path.EndsWith( ".starpak", StringComparison.OrdinalIgnoreCase ) ).Order( StringComparer.OrdinalIgnoreCase ) )
					{
						var info = new Titanfall2FileInfo( path );
						identity.Append( Titanfall2Storage.Normalize( path ) ).Append( ':' ).Append( info.Length ).Append( ':' ).Append( info.Revision ).Append( '\n' );
					}
			}
		}
		catch ( IOException ) { identity.Append( Guid.NewGuid() ); }
		catch ( UnauthorizedAccessException ) { identity.Append( Guid.NewGuid() ); }
		return Titanfall2ProcessedCache.Key( identity.ToString() );
	}
}
