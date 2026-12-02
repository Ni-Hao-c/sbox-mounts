using Titanfall2;

/// <summary>Runtime mount for the locally installed Steam version of Titanfall 2.</summary>
public partial class Titanfall2Mount : BaseGameMount
{
	const long AppId = 1237970;

	string _root;
	int _mountGeneration;
	volatile Titanfall2MountSession _session;
	internal int MountGeneration => _mountGeneration;
	internal Titanfall2MountSession CurrentSession => _session;
	internal bool IsCurrentMountGeneration( int generation ) => generation == _mountGeneration;

	readonly System.Collections.Concurrent.ConcurrentDictionary<string, ITitanfall2AssetSource> _modelSources = new( StringComparer.OrdinalIgnoreCase );
	readonly List<Titanfall2BrushModelSource> _brushModelSources = new();

	public override string Ident => "titanfall2";
	public override string Title => "Titanfall 2";
	public override long? SteamAppId => AppId;

	Titanfall2MountSession BeginMountSession()
	{
		var generation = System.Threading.Interlocked.Increment( ref _mountGeneration );
		var next = new Titanfall2MountSession( generation );
		var previous = System.Threading.Interlocked.Exchange( ref _session, next );
		previous?.Dispose();
		return next;
	}

	void EndMountSession()
	{
		System.Threading.Interlocked.Increment( ref _mountGeneration );
		var previous = System.Threading.Interlocked.Exchange( ref _session, null );
		previous?.Dispose();
	}

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) ) return;

		var fileSystem = context.GetFileSystem( AppId );
		if ( fileSystem is null || !fileSystem.DirectoryExists( "r2/paks/Win64" ) || !fileSystem.DirectoryExists( "vpk" ) ) return;
		_root = Titanfall2Storage.Register( fileSystem, "steam:1237970" );

		IsInstalled = true;
	}

	protected override Task Mount( MountContext context )
	{
		var timer = Titanfall2Options.GetBool( "SBOX_TITANFALL2_LOAD_TIMINGS", false )
			? System.Diagnostics.Stopwatch.StartNew() : null;
		BeginMountSession();
		Titanfall2GraphicsSettings.Connect();
		ResetMapSceneLeases();
		_contentFingerprint = null;
		var registered = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var profile = Titanfall2Options.Get( "SBOX_TITANFALL2_NORTHSTAR_PROFILE" );
		if ( profile is null && Titanfall2Storage.DirectoryExists( Path.Combine( _root, "R2Northstar" ) ) ) profile = "R2Northstar";
		if ( !string.IsNullOrWhiteSpace( profile ) ) profile = Titanfall2Storage.Normalize( Path.Combine( _root, profile ) );
		var discoveryStart = timer?.Elapsed.TotalMilliseconds ?? 0;
		var snapshot = Titanfall2ContentDiscovery.Build( _root, string.IsNullOrWhiteSpace( profile ) ? null : profile,
			Titanfall2Options.Get( "SBOX_TITANFALL2_NORTHSTAR_MAP" ) );
		var discoveryEnd = timer?.Elapsed.TotalMilliseconds ?? 0;
		if ( _sessionContentRevision is not null && _sessionContentRevision != snapshot.Revision )
			throw new InvalidOperationException( "Titanfall 2 content changed; restart the engine to apply a new Northstar profile or source revision." );
		_sessionContentRevision = snapshot.Revision;
		ClearRegistrationTables();
		_contentSnapshot = snapshot;
		_contentFingerprint = Titanfall2ProcessedCache.Key( $"{Titanfall2BuildIdentity.VersionId}|{snapshot.Revision}" );
		MountContentResources( context, registered, snapshot );
		RegisterSkyMaterial( context, registered );
		var registrationEnd = timer?.Elapsed.TotalMilliseconds ?? 0;
		MountMilesSounds( context, registered );
		var audioEnd = timer?.Elapsed.TotalMilliseconds ?? 0;
		Log.Info( $"Titanfall 2 content snapshot {_contentSnapshot.Revision}: {_contentSnapshot.Entries.Count} entries, {_contentSnapshot.Winners.Count} winners." );
		foreach ( var diagnostic in _contentSnapshot.Diagnostics ) Log.Warning( diagnostic );
		IsMounted = true;
		if ( timer is not null )
		{
			Log.Info( $"Titanfall 2 mount timings (ms): total={timer.Elapsed.TotalMilliseconds:F2}, setup={discoveryStart:F2}, "
				+ $"discovery={discoveryEnd - discoveryStart:F2}, registration={registrationEnd - discoveryEnd:F2}, audio={audioEnd - registrationEnd:F2}." );
		}
		return Task.CompletedTask;
	}

	/// <summary>
	/// Drops every registration table the asset layers fill. The tables used to be cleared inside
	/// the two resource-mounting functions; hoisting them here keeps one reset point for all
	/// layers and is behaviour-neutral, because those functions only read files before their old
	/// clear point.
	/// </summary>
	void ClearRegistrationTables()
	{
		_surfaceCatalog = null;
		_modelSources.Clear();
		ResetParticleCatalog();
		ClearMaterialTables();
	}

	/// <summary>
	/// Wraps retail's cubemap (which ships without a Source 2 sky material) in the native sky
	/// shader so both the main view and the 3D skybox use mounted art. Runs after the VPK layer
	/// because it inspects that layer's texture table.
	/// </summary>
	void RegisterSkyMaterial( MountContext context, HashSet<string> registered )
	{
		if ( _legacyTextureSources.ContainsKey( "skies/skycube" ) && registered.Add( "skies/skycube.vmat" ) )
			context.Add( ResourceType.Material, "skies/skycube", new Titanfall2SkyMaterialLoader() );
	}

	protected override void Shutdown()
	{
		EndMountSession();
		ClearUiAtlasCache();
		ResetWeaponFonts();
		_mapPreviewImages.Clear();
		_mapPreviewNames.Clear();
		_gameplayCache.Reset();
		_surfaceCatalog = null;
		Titanfall2GraphicsSettings.Disconnect();
		ResetMapSceneLeases();
		_contentSnapshot = null;
		_contentFingerprint = null;
		ReleaseMountCaches();
		ReleaseMapImports();
		foreach ( var source in _brushModelSources ) source.Dispose();
		_brushModelSources.Clear();
		ResetParticleCatalog();
		_modelSources.Clear();
		ClearMaterialTables();
		MaterialLoader.ShutdownSharedResources();
		StarPakIndex.Clear();
		ClearAudioTables();
	}

	void ReleaseMountCaches()
	{
		ResetWeaponPrewarm();
		var (particleSheets, particleTextures) = ReleaseLegacyParticleCaches();
		var rpakCache = RpakArchive.GetCacheStatistics();
		RpakArchive.ClearStrongBufferCache();
		Log.Info( $"Titanfall 2 mount caches released: {particleSheets} particle sheets/{particleTextures} textures, "
			+ $"{rpakCache.StrongBuffers} RPAK buffers/{rpakCache.StrongBufferBytes / (1024.0 * 1024.0):0.0} MB." );
	}

	static bool IsDepotVpkPath( string path )
	{
		if ( string.IsNullOrWhiteSpace( path ) ) return false;
		var normalized = path.Replace( '\\', '/' ).Trim().TrimStart( '/' );
		return normalized.Equals( "depot", StringComparison.OrdinalIgnoreCase )
			|| normalized.StartsWith( "depot/", StringComparison.OrdinalIgnoreCase );
	}

	static bool TryGetEntityMapName( string path, string suffix, out string mapName )
	{
		mapName = null;
		if ( string.IsNullOrWhiteSpace( path ) || !path.EndsWith( suffix + ".ent", StringComparison.OrdinalIgnoreCase ) )
			return false;

		var fileName = Path.GetFileNameWithoutExtension( path );
		if ( string.IsNullOrWhiteSpace( fileName ) || !fileName.EndsWith( suffix, StringComparison.OrdinalIgnoreCase ) )
			return false;

		mapName = fileName[..^suffix.Length];
		return !string.IsNullOrWhiteSpace( mapName );
	}

	internal static int GetPatchRank( string path )
	{
		var match = System.Text.RegularExpressions.Regex.Match( Path.GetFileNameWithoutExtension( path ), @"\((\d\d)\)$" );
		return match.Success && int.TryParse( match.Groups[1].Value, out var rank ) ? rank : 0;
	}

	internal bool TryGetModelSource( string modelPath, out ITitanfall2AssetSource source ) =>
		_modelSources.TryGetValue( NormalizeModelSourcePath( modelPath ), out source );

	readonly record struct MountedAssetSource( RpakArchive Archive, RpakAsset Asset );
}
