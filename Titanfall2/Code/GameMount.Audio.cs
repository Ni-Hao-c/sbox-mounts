using Titanfall2;

public partial class Titanfall2Mount
{
	readonly Dictionary<string, ITitanfall2AssetSource> _soundFileSources = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, MilesSoundAsset> _milesSoundAssets = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, SoundFile> _soundFileCache = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, double> _soundFailureRetryAfter = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Task<AsyncDecodedSound>> _pendingExactSounds = new( StringComparer.OrdinalIgnoreCase );
	readonly object _soundCacheLock = new();

	sealed class AsyncDecodedSound
	{
		internal bool Wav;
		internal byte[] Bytes;
		internal uint Rate;
		internal ushort Channels;
		internal string NativeName;
		internal long ReadTicks, DecodeTicks;
		internal string Error;
	}
	int _failedSoundLookups;
	MilesBankArchive _milesArchive;
	// Sorted bank records, filled by MountMilesSounds together with _milesSoundAssets.
	// TryFindMilesAsset binary searches this instead of scanning the whole table.
	MilesSoundAsset[] _milesSoundOrdered;
	ITitanfall2AssetSource _soundscapeScriptSource;
	Dictionary<string, string> _soundscapeLoops;
	// Sound-load instrumentation. The map audio stage decodes every soundscape loop up
	// front, so the "ready" log reports where that time went: bank lookup, BCF read,
	// native decode or SoundFile creation.
	long _soundLookupTicks;
	long _soundReadTicks;
	long _soundDecodeTicks;
	long _soundCreateTicks;
	long _soundPcmBytes;
	int _soundLoadCount;

	void ClearAudioTables()
	{
		lock ( _soundCacheLock )
		{
			_soundFileCache.Clear();
			_soundFailureRetryAfter.Clear();
			_pendingExactSounds.Clear();
		}
		_milesSoundAssets.Clear();
		_soundFileSources.Clear();
		_milesArchive = null;
		_milesSoundOrdered = null;
		_soundscapeScriptSource = null;
		_soundscapeLoops = null;
		System.Threading.Interlocked.Exchange( ref _soundLookupTicks, 0 );
		System.Threading.Interlocked.Exchange( ref _soundReadTicks, 0 );
		System.Threading.Interlocked.Exchange( ref _soundDecodeTicks, 0 );
		System.Threading.Interlocked.Exchange( ref _soundCreateTicks, 0 );
		System.Threading.Interlocked.Exchange( ref _soundPcmBytes, 0 );
		System.Threading.Interlocked.Exchange( ref _soundLoadCount, 0 );
		System.Threading.Interlocked.Exchange( ref _failedSoundLookups, 0 );
	}

	/// <summary>
	/// Resolves a map-authored sound name to a playable <see cref="SoundFile"/>.
	/// Names come from <c>ambient_generic.soundName</c> and soundscape <c>playlooping</c>
	/// entries, so both the BCF bank (<c>sound/&lt;name&gt;</c>) and loose <c>.wav</c> entries
	/// are searched. Files are cached per loop flag because looping is baked into the sound file.
	/// </summary>
	internal bool TryGetSoundFile( string soundName, bool loop, out SoundFile soundFile, out string error, bool exact = false, bool mono = false )
	{
		soundFile = null;
		error = null;

		try
		{
			if ( string.IsNullOrWhiteSpace( soundName ) )
			{
				error = "empty sound name";
				return false;
			}

			var key = NormalizeSoundKey( soundName );
			// Exact gameplay leaves must never reuse a map resolver's fuzzy result
			// (or its failure backoff), even when the requested name is identical.
			var cacheKey = (exact ? "exact|" : "") + key + (loop ? "|loop" : "") + (mono ? "|mono" : "");
			lock ( _soundCacheLock )
			{
				if ( _soundFileCache.TryGetValue( cacheKey, out soundFile ) ) return true;
				// A missing/failed sound used to be cached as a permanent null, so one
				// transient Miles decode failure silenced it for the whole mount. Retry
				// after the same backoff the model loader uses.
				if ( _soundFailureRetryAfter.TryGetValue( cacheKey, out var retryAt )
					&& Titanfall2Log.ElapsedSeconds < retryAt )
				{
					error = $"sound '{soundName}' is unavailable";
					return false;
				}
			}

			var created = LoadSoundFile( key, loop, exact, mono, out error );
			lock ( _soundCacheLock )
			{
				if ( created is not null )
				{
					_soundFileCache[cacheKey] = created;
					_soundFailureRetryAfter.Remove( cacheKey );
				}
				else
				{
					_soundFailureRetryAfter[cacheKey] = Titanfall2Log.ElapsedSeconds + ModelLoader.FailureRetrySeconds;
				}
			}
			soundFile = created;
			return created is not null;
		}
		catch ( Exception exception )
		{
			error = exception.Message;
			return false;
		}
	}

	/// <summary>
	/// Non-blocking exact sound lookup for gameplay emitters: returns immediately if cached,
	/// otherwise decodes on a background worker and publishes the SoundFile on the main thread
	/// once ready (so cold unprewarmed events never stall the main thread).
	/// </summary>
	internal bool TryGetCachedOrQueueExactSound( string soundName, bool loop, bool mono, out SoundFile soundFile, out bool pending )
	{
		soundFile = null;
		pending = false;
		if ( string.IsNullOrWhiteSpace( soundName ) ) return false;

		var key = NormalizeSoundKey( soundName );
		var cacheKey = "exact|" + key + (loop ? "|loop" : "") + (mono ? "|mono" : "");
		Task<AsyncDecodedSound> task;
		lock ( _soundCacheLock )
		{
			if ( _soundFileCache.TryGetValue( cacheKey, out soundFile ) ) return true;
			if ( _soundFailureRetryAfter.TryGetValue( cacheKey, out var retryAt )
				&& Titanfall2Log.ElapsedSeconds < retryAt ) return false;
			_pendingExactSounds.TryGetValue( cacheKey, out task );
		}

		if ( task is null )
		{
			var nativeName = $"titanfall2/{_contentFingerprint ?? "unversioned"}/exact/{(loop ? "loop" : "oneshot")}{(mono ? "/mono" : "")}/{key}.vsnd";
			ITitanfall2AssetSource wavSource = null;
			var archive = _milesArchive;
			MilesSoundAsset asset = null;
			if ( _contentSnapshot?.TryGet( key + ".wav", out var replacement ) == true
				&& replacement.SourceId.StartsWith( "northstar:", StringComparison.Ordinal ) )
			{
				wavSource = _contentSnapshot.GetSource( replacement.Path );
			}
			else if ( archive is not null && _milesSoundAssets.TryGetValue( key, out var bankAsset ) )
			{
				asset = bankAsset;
			}
			else if ( _soundFileSources.TryGetValue( key + ".wav", out var looseSource ) )
			{
				wavSource = looseSource;
			}
			else
			{
				lock ( _soundCacheLock )
					_soundFailureRetryAfter[cacheKey] = Titanfall2Log.ElapsedSeconds + ModelLoader.FailureRetrySeconds;
				return false;
			}

			var capturedArchive = archive;
			var capturedAsset = asset;
			var capturedWav = wavSource;
			var capturedMono = mono;
			task = Titanfall2Workers.Run( () => DecodeExactBackground( capturedArchive, capturedAsset, capturedWav, nativeName, capturedMono ) );
			lock ( _soundCacheLock )
			{
				if ( _soundFileCache.TryGetValue( cacheKey, out soundFile ) ) return true;
				if ( !_pendingExactSounds.TryGetValue( cacheKey, out var existing ) )
					_pendingExactSounds[cacheKey] = task;
				else
					task = existing;
			}
		}

		if ( !task.IsCompleted )
		{
			pending = true;
			return false;
		}

		lock ( _soundCacheLock )
		{
			_pendingExactSounds.Remove( cacheKey );
			if ( _soundFileCache.TryGetValue( cacheKey, out soundFile ) ) return true;
		}

		var decoded = task.IsCompletedSuccessfully ? task.Result : null;
		SoundFile created = null;
		if ( decoded is { Error: null, Bytes: not null } )
		{
			var started = System.Diagnostics.Stopwatch.GetTimestamp();
			created = decoded.Wav
				? SoundFile.FromWav( decoded.NativeName, decoded.Bytes, new SoundFile.LoadOptions { Loop = loop } )
				: SoundFile.FromPcm( decoded.NativeName, decoded.Bytes, new SoundFile.PcmOptions
				{
					Channels = decoded.Channels,
					Rate = decoded.Rate,
					Bits = 16,
					Loop = loop
				} );
			System.Threading.Interlocked.Add( ref _soundCreateTicks, System.Diagnostics.Stopwatch.GetTimestamp() - started );
			if ( created is not null )
			{
				System.Threading.Interlocked.Add( ref _soundReadTicks, decoded.ReadTicks );
				System.Threading.Interlocked.Add( ref _soundDecodeTicks, decoded.DecodeTicks );
				System.Threading.Interlocked.Add( ref _soundPcmBytes, decoded.Bytes.Length );
				System.Threading.Interlocked.Increment( ref _soundLoadCount );
			}
		}

		lock ( _soundCacheLock )
		{
			if ( created is not null )
			{
				_soundFileCache[cacheKey] = created;
				_soundFailureRetryAfter.Remove( cacheKey );
			}
			else
			{
				_soundFailureRetryAfter[cacheKey] = Titanfall2Log.ElapsedSeconds + ModelLoader.FailureRetrySeconds;
			}
		}

		soundFile = created;
		return created is not null;
	}

	static AsyncDecodedSound DecodeExactBackground( MilesBankArchive archive, MilesSoundAsset asset, ITitanfall2AssetSource wavSource, string nativeName, bool mono )
	{
		var result = new AsyncDecodedSound { NativeName = nativeName };
		try
		{
			if ( wavSource is not null )
			{
				var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
				if ( !wavSource.TryReadAllBytes( out var wav, out var wavError ) ) { result.Error = wavError; return result; }
				result.ReadTicks = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
				result.Wav = true;
				result.Bytes = wav;
				return result;
			}
			if ( archive is null || asset is null ) { result.Error = "Missing Miles source"; return result; }
			var tRead = System.Diagnostics.Stopwatch.GetTimestamp();
			if ( !archive.TryReadBcf( asset, out var bcf, out var readError ) ) { result.Error = readError; return result; }
			result.ReadTicks = System.Diagnostics.Stopwatch.GetTimestamp() - tRead;
			var tDecode = System.Diagnostics.Stopwatch.GetTimestamp();
			if ( !archive.TryDecode( bcf, out var pcm, out var rate, out var channels, out var decodeError ) ) { result.Error = decodeError; return result; }
			if ( mono && channels > 1 ) { pcm = DownmixPcm16ToMono( pcm, channels ); channels = 1; }
			result.DecodeTicks = System.Diagnostics.Stopwatch.GetTimestamp() - tDecode;
			result.Bytes = pcm;
			result.Rate = rate;
			result.Channels = channels;
			return result;
		}
		catch ( Exception exception )
		{
			result.Error = exception.Message;
			return result;
		}
	}

	static byte[] DownmixPcm16ToMono( byte[] pcm, ushort channels )
	{
		if ( channels <= 1 || pcm is null ) return pcm;
		var frames = pcm.Length / (channels * 2);
		var mono = new byte[frames * 2];
		for ( var i = 0; i < frames; i++ )
		{
			var sum = 0;
			var frameOffset = i * channels * 2;
			for ( var c = 0; c < channels; c++ )
				sum += System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian( pcm.AsSpan( frameOffset + c * 2, 2 ) );
			var avg = Math.Clamp( sum / channels, short.MinValue, short.MaxValue );
			System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian( mono.AsSpan( i * 2, 2 ), (short)avg );
		}
		return mono;
	}

	SoundFile LoadSoundFile( string key, bool loop, bool exact, bool mono, out string error )
	{
		error = null;
		// SoundFile also caches globally by filename, normalizing WAV/PCM names
		// to .vsnd. Distinct mount dictionaries alone cannot isolate lookup mode
		// or baked loop flags; pass that identity through to the engine cache.
		var nativeName = $"titanfall2/{_contentFingerprint ?? "unversioned"}/{(exact ? "exact" : "map")}/{(loop ? "loop" : "oneshot")}{(mono ? "/mono" : "")}/{key}.vsnd";

		var started = System.Diagnostics.Stopwatch.GetTimestamp();
		// The out argument has to be declared up front: the compiler cannot prove it is assigned
		// when the lookup result is carried through a bool local instead of an if condition.
		MilesSoundAsset asset = default;
		// Explicit Mod file replacement wins before bank/event lookup. A broken winner
		// fails here, rather than playing the original and hiding a failed override.
		if ( _contentSnapshot?.TryGet( key + ".wav", out var replacement ) == true
			&& replacement.SourceId.StartsWith( "northstar:", StringComparison.Ordinal ) )
		{
			var replacementSource = _contentSnapshot.GetSource( replacement.Path );
			if ( !replacementSource.TryReadAllBytes( out var wav, out error ) ) return null;
			var replacementSound = SoundFile.FromWav( nativeName, wav, new SoundFile.LoadOptions { Loop = loop } );
			if ( replacementSound is null ) error = "Mod SoundFile.FromWav returned null";
			return replacementSound;
		}
		var inBank = _milesArchive is not null && (exact
			? _milesSoundAssets.TryGetValue( key, out asset )
			: TryFindMilesAsset( key, out asset ));
		System.Threading.Interlocked.Add( ref _soundLookupTicks, System.Diagnostics.Stopwatch.GetTimestamp() - started );
		if ( inBank )
		{
			started = System.Diagnostics.Stopwatch.GetTimestamp();
			var read = _milesArchive.TryReadBcf( asset, out var bcf, out var readError );
			System.Threading.Interlocked.Add( ref _soundReadTicks, System.Diagnostics.Stopwatch.GetTimestamp() - started );
			if ( !read )
			{
				error = readError;
			}
			else
			{
				started = System.Diagnostics.Stopwatch.GetTimestamp();
				var decoded = _milesArchive.TryDecode( bcf, out var pcm, out var rate, out var channels, out var decodeError );
				System.Threading.Interlocked.Add( ref _soundDecodeTicks, System.Diagnostics.Stopwatch.GetTimestamp() - started );
				if ( !decoded )
				{
					error = decodeError;
				}
				else
				{
					if ( mono && channels > 1 ) { pcm = DownmixPcm16ToMono( pcm, channels ); channels = 1; }
					started = System.Diagnostics.Stopwatch.GetTimestamp();
					var sound = SoundFile.FromPcm( nativeName, pcm, new SoundFile.PcmOptions
					{
						Channels = channels,
						Rate = rate,
						Bits = 16,
						Loop = loop
					} );
					System.Threading.Interlocked.Add( ref _soundCreateTicks, System.Diagnostics.Stopwatch.GetTimestamp() - started );
					if ( sound is not null )
					{
						System.Threading.Interlocked.Add( ref _soundPcmBytes, pcm.Length );
						System.Threading.Interlocked.Increment( ref _soundLoadCount );
						return sound;
					}
					error = "SoundFile.FromPcm returned null";
				}
			}
		}

		if ( _soundFileSources.TryGetValue( key + ".wav", out var source ) )
		{
			if ( !source.TryReadAllBytes( out var data, out var wavError ) )
			{
				error = wavError;
			}
			else
			{
				var sound = SoundFile.FromWav( nativeName, data, new SoundFile.LoadOptions { Loop = loop } );
				if ( sound is not null ) return sound;
				error = "SoundFile.FromWav returned null";
			}
		}

		error ??= $"sound '{key}' was not found";
		if ( System.Threading.Interlocked.Increment( ref _failedSoundLookups ) <= 4 )
		{
			var tail = StripSoundPrefix( key );
			var samples = _milesSoundAssets.Keys
				.Where( existing => existing.Contains( tail, StringComparison.OrdinalIgnoreCase ) )
				.Take( 4 );
			Titanfall2Log.Warning( $"Titanfall 2 sound lookup missed '{key}' "
				+ $"({_milesSoundAssets.Count} bank entries / {_soundFileSources.Count} loose wav entries; "
				+ $"bank keys containing '{tail}': {string.Join( " | ", samples )})." );
		}
		return null;
	}

	/// <summary>
	/// Finds the bank record for a sound name. Entity names are flat while the bank can store
	/// them under a path, so an exact lookup is followed by a suffixed variant match.
	/// <para>
	/// <paramref name="key"/> always comes from <c>NormalizeSoundKey</c>, so it carries
	/// the "sound/" prefix every bank name has.
	/// </para>
	/// </summary>
	bool TryFindMilesAsset( string key, out MilesSoundAsset asset )
	{
		if ( _milesSoundAssets.TryGetValue( key, out asset ) ) return true;

		var bareKey = StripSoundPrefix( key );

		// 1: exact bare name. The dictionary lookup above already is that match: every bank
		//    name is stored as "sound/<path>" (MilesBankArchive.TryNormalizeName), so a
		//    stripped bank name equals bareKey only when the full name equals key. The table
		//    wide scan that used to repeat this lookup could never hit.

		// 2: authored logical name resolved to a bank variant. Map soundscapes reference
		//    "amb_x_INT_SmallRoom" while the bank stores channel/format variants such as
		//    "amb_x_int_smallroom_6ch_v1_lp". Prefer the shortest variant so the generic
		//    loop wins over special-purpose ones. The records are sorted by resource name, so
		//    a binary search finds the run sharing the "<key>_" prefix and only that run is
		//    scanned. Candidates still arrive in table order, so ties resolve as before.
		MilesSoundAsset best = null;
		string bestKey = null;
		var ordered = _milesSoundOrdered;
		if ( ordered is not null )
		{
			var low = 0;
			var high = ordered.Length - 1;
			var first = -1;
			while ( low <= high )
			{
				var middle = (low + high) >> 1;
				if ( StringComparer.OrdinalIgnoreCase.Compare( ordered[middle].ResourceName, key ) < 0 )
				{
					low = middle + 1;
				}
				else
				{
					first = middle;
					high = middle - 1;
				}
			}

			if ( first >= 0 )
			{
				for ( var index = first; index < ordered.Length; index++ )
				{
					var name = ordered[index].ResourceName;
					if ( !name.StartsWith( key, StringComparison.OrdinalIgnoreCase ) ) break;
					if ( name.Length <= key.Length || name[key.Length] != '_' ) continue;
					if ( bestKey is not null && name.Length >= bestKey.Length ) continue;
					best = ordered[index];
					bestKey = name;
				}
			}
		}

		if ( best is not null )
		{
			asset = best;
			return true;
		}

		// 3: the bank's string table contains authored sound event names ("amb_x_INT_SmallRoom",
		//    "amb_angelcity_emitter_dockwater_02") that are not source records. The sources are
		//    channel/format variants ("..._6ch_v1_lp", "amb_emit_..._1ch_02"), so fall back to a
		//    token score: equal tokens count fully, tokens sharing a 4 character stem
		//    ("emitter"/"emit") count partially, and numbers must match exactly.
		var queryTokens = Tokenize( bareKey );
		if ( queryTokens.Length > 0 )
		{
			var isWeaponQuery = queryTokens[0] == "wpn";
			var wants3p = queryTokens.Contains( "3p" );
			var bestScore = 0.55;
			foreach ( var pair in _milesSoundAssets )
			{
				var bare = StripSoundPrefix( pair.Key );
				if ( isWeaponQuery && bare.StartsWith( "diag_", StringComparison.OrdinalIgnoreCase ) ) continue;
				var candidateTokens = Tokenize( bare );
				var score = ScoreTokens( queryTokens, candidateTokens );
				if ( isWeaponQuery && !wants3p && candidateTokens.Contains( "1p" ) ) score += 0.04;
				if ( score < bestScore ) continue;
				if ( score == bestScore && bestKey is not null && bare.Length >= bestKey.Length ) continue;
				bestScore = score;
				bestKey = bare;
				best = pair.Value;
			}

			if ( best is not null )
			{
				if ( Titanfall2Log.VerboseLogging )
					Titanfall2Log.Info( $"Titanfall 2 sound '{key}' resolved to bank source '{bestKey}' (score {bestScore:0.00})." );
				asset = best;
				return true;
			}
		}

		asset = null;
		return false;
	}

	static string[] Tokenize( string value )
	{
		var raw = value.ToLowerInvariant().Split( ['_', '-', '.', '/', ' '], StringSplitOptions.RemoveEmptyEntries );
		for ( var i = 0; i < raw.Length; i++ )
		{
			if ( raw[i] == "weapon" ) raw[i] = "wpn";
			else if ( raw[i] == "reloadempty" ) raw[i] = "emptyreload";
		}
		return raw;
	}

	static double ScoreTokens( string[] query, string[] candidate )
	{
		if ( query.Length == 0 || candidate.Length == 0 ) return 0;

		double score = 0;
		foreach ( var token in query )
		{
			var best = 0.0;
			foreach ( var other in candidate )
			{
				if ( token == other )
				{
					best = 1.0;
					break;
				}

				if ( token.Length >= 4 && other.Length >= 4
					&& string.CompareOrdinal( token, 0, other, 0, 4 ) == 0 )
				{
					best = Math.Max( best, 0.8 );
				}
			}

			score += best;
		}

		return score / query.Length;
	}

	static string StripSoundPrefix( string path )
		=> path.StartsWith( "sound/", StringComparison.OrdinalIgnoreCase ) ? path["sound/".Length..] : path;

	/// <summary>Maps a <c>trigger_soundscape.play_event</c> soundscape name to its looping sound.</summary>
	internal int MilesSoundCount => _milesSoundAssets.Count;
	internal int WavSoundCount => _soundFileSources.Count;

	/// <summary>Where the time of the sound files loaded through this mount went.</summary>
	internal readonly record struct SoundLoadStatistics(
		int Sounds,
		long LookupTicks,
		long ReadTicks,
		long DecodeTicks,
		long CreateTicks,
		long PcmBytes )
	{
		public double LookupMilliseconds => TicksToMilliseconds( LookupTicks );
		public double ReadMilliseconds => TicksToMilliseconds( ReadTicks );
		public double DecodeMilliseconds => TicksToMilliseconds( DecodeTicks );
		public double CreateMilliseconds => TicksToMilliseconds( CreateTicks );
		static double TicksToMilliseconds( long ticks ) => ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
	}

	internal SoundLoadStatistics SoundLoads => new(
		_soundLoadCount,
		_soundLookupTicks,
		_soundReadTicks,
		_soundDecodeTicks,
		_soundCreateTicks,
		_soundPcmBytes );

	internal bool TryGetSoundscapeLoop( string soundscapeName, out string soundName )
	{
		soundName = null;
		if ( string.IsNullOrWhiteSpace( soundscapeName ) ) return false;

		EnsureSoundscapeLoops();
		return _soundscapeLoops.TryGetValue( soundscapeName.Trim(), out soundName )
			&& !string.IsNullOrWhiteSpace( soundName );
	}

	/// <summary>Returns the loop of a soundscape, falling back to the soundscape name itself.</summary>
	internal string ResolveSoundscapeLoop( string soundscapeName )
		=> TryGetSoundscapeLoop( soundscapeName, out var soundName ) ? soundName : soundscapeName;

	void EnsureSoundscapeLoops()
	{
		if ( _soundscapeLoops is not null ) return;

		_soundscapeLoops = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		if ( _soundscapeScriptSource is null ) return;
		if ( !_soundscapeScriptSource.TryReadAllBytes( out var bytes, out var readError ) )
		{
			Titanfall2Log.Warning( $"Unable to read the Titanfall 2 soundscape script: {readError}" );
			return;
		}

		foreach ( var pair in Titanfall2SoundscapeScript.Parse( System.Text.Encoding.UTF8.GetString( bytes ) ) )
			_soundscapeLoops[pair.Key] = pair.Value;
	}

	static string NormalizeSoundKey( string name )
	{
		var normalized = name.Replace( '\\', '/' ).Trim().Trim( '/' ).Trim( '"' );
		foreach ( var extension in new[] { ".vsnd", ".wav" } )
		{
			if ( normalized.EndsWith( extension, StringComparison.OrdinalIgnoreCase ) )
				normalized = normalized[..^extension.Length];
		}

		return normalized.StartsWith( "sound/", StringComparison.OrdinalIgnoreCase )
			? normalized
			: "sound/" + normalized;
	}

	// Project compilation and the package manager register addon types and commands.

	void MountMilesSounds( MountContext context, HashSet<string> registered )
	{
		var entries = _contentSnapshot.Winners.Where( entry => entry.Kind == "miles" ).ToArray();
		if ( entries.Length == 0 ) return;
		var archive = entries[0].Bank;
		_milesArchive = archive;
		_milesSoundOrdered = entries.Select( entry => entry.Sound ).ToArray();
		var sounds = 0;
		foreach ( var asset in _milesSoundOrdered )
		{
			_milesSoundAssets[asset.ResourceName] = asset;
			if ( !registered.Add( asset.ResourceName + ".vsnd" ) ) continue;
			context.Add( ResourceType.Sound, asset.ResourceName, new MilesSoundLoader( archive, asset ) );
			sounds++;
		}
		Log.Info( $"Titanfall 2 Miles bank mounted: {sounds} BCF sounds (localized language index {archive.PreferredLanguage})." );
	}
}
