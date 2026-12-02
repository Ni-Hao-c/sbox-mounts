internal enum Titanfall2HudRuiStatus { Loading, Ready, Missing }

internal sealed class Titanfall2WeaponUiCache
{
	// Retail UI v30 assets retain their GUID across base and patch archives.
	static readonly Dictionary<string, ulong> HudRuiGuids = new( StringComparer.OrdinalIgnoreCase )
	{
		["ui/crosshair_40mm"] = 0x344bd155b5b5ecc2,
		["ui/crosshair_40mm_burst"] = 0x48c94ce87635eb7d,
		["ui/crosshair_circle2"] = 0x9d97535e0d9439f6,
		["ui/crosshair_circle2_small"] = 0x2650f66467e09f49,
		["ui/crosshair_flight_core"] = 0x8b4aaa174cf335f0,
		["ui/crosshair_heat_shield"] = 0x452ae7abad5ee649,
		["ui/crosshair_ion"] = 0xd42cf48c1cfc5047,
		["ui/crosshair_leadwall"] = 0xb34e1b9e4a0ab80d,
		["ui/crosshair_lstar"] = 0xddb81ca71333cd0b,
		["ui/crosshair_plus"] = 0xac946cddf739acb0,
		["ui/crosshair_rearm"] = 0x15c418939ee1b75b,
		["ui/crosshair_scorch"] = 0x8525f8ec89bc5583,
		["ui/crosshair_titan_predator_close_range"] = 0x61ea1298d7b67137,
		["ui/crosshair_titan_predator_long_range"] = 0x7aeb90d6848a8e85,
		["ui/crosshair_titan_predator_power_shot_close"] = 0x48f339e8853d277d,
		["ui/crosshair_titan_predator_power_shot_long"] = 0x046fa669b4208464,
		["ui/crosshair_titan_sniper"] = 0xd61b8c220c79ab2a,
		["ui/crosshair_tracker_rockets"] = 0x7434d2a3ce139680,
		["ui/crosshair_tri"] = 0xbe067bc49f47cc98,
		["ui/crosshair_vortex"] = 0xd622eeb2524035cb,
		["ui/ion_energy_bar"] = 0xb7a6a0f77091f940,
		["ui/smart_core"] = 0xcac35d9902c8b5b7,
		["ui/tone_tracker_hud"] = 0x8124dd4d411c241d
	};

	readonly Dictionary<string, Titanfall2WeaponPrewarmRequest> _hudRuiRequests = new( StringComparer.OrdinalIgnoreCase );
	Dictionary<string, Titanfall2WeaponUiLayout> _layouts;
	Dictionary<string, Titanfall2RuiAsset> _ruiAssets;
	string _revision;

	internal static bool TryGetHudRuiGuid( string fullName, out ulong guid ) => HudRuiGuids.TryGetValue( fullName, out guid );

	internal static string NormalizeRuiAssetKey( string name )
	{
		var trimmed = name.Trim().Replace( '\\', '/' );
		return trimmed.StartsWith( "ui/", StringComparison.OrdinalIgnoreCase ) ? trimmed[3..] : trimmed;
	}

	internal void Reset()
	{
		_hudRuiRequests.Clear();
		_layouts = null;
		_ruiAssets = null;
		_revision = null;
	}

	internal void ClearRequests() => _hudRuiRequests.Clear();

	void SyncRevision( string revision )
	{
		if ( _revision == revision ) return;
		Reset();
		_revision = revision;
	}

	internal Titanfall2WeaponUiLayout GetLayout( string revision, string name )
	{
		if ( revision is null || string.IsNullOrWhiteSpace( name ) ) return null;
		SyncRevision( revision );
		if ( _layouts?.GetValueOrDefault( name ) is { } cached ) return cached;
		return Titanfall2WeaponUiCatalog.TryGet( name, out var known ) ? known : null;
	}

	internal Titanfall2RuiAsset GetRui( string revision, string name )
	{
		if ( revision is null || string.IsNullOrWhiteSpace( name ) ) return null;
		SyncRevision( revision );
		return _ruiAssets?.GetValueOrDefault( NormalizeRuiAssetKey( name ) );
	}

	internal void Publish( string revision, Titanfall2WeaponUiLayout layout, Titanfall2RuiAsset rui = null )
	{
		SyncRevision( revision );
		if ( layout is not null )
		{
			_layouts ??= new( StringComparer.OrdinalIgnoreCase );
			_layouts[layout.Name] = layout;
		}
		if ( rui is not null )
		{
			_ruiAssets ??= new( StringComparer.OrdinalIgnoreCase );
			_ruiAssets[NormalizeRuiAssetKey( rui.Name )] = rui;
		}
	}

	internal Titanfall2HudRuiStatus RequestHudRui( Titanfall2Mount mount, string uiName, out Titanfall2RuiAsset asset, out string error )
	{
		asset = null;
		error = null;
		var revision = mount.ContentRevision;
		if ( !mount.IsMounted || revision is null )
		{
			error = "Weapon UI content is not mounted.";
			return Titanfall2HudRuiStatus.Missing;
		}
		if ( uiName is null || !HudRuiGuids.ContainsKey( uiName ) )
		{
			error = $"Unsupported HUD RUI: {uiName}";
			return Titanfall2HudRuiStatus.Missing;
		}

		SyncRevision( revision );
		if ( !_hudRuiRequests.TryGetValue( uiName, out var request ) || request.Cancelled )
		{
			request = mount.QueueWeaponPrewarm( [new( Titanfall2WeaponPrewarmKind.WeaponUi, uiName, Variant: revision )] );
			if ( request.Requested == 0 )
			{
				// A saturated coordinator rejected admission, not the descriptor. Retry next frame.
				error = request.Errors.FirstOrDefault() ?? "Weapon prewarm queue is full.";
				mount.PumpWeaponPrewarm();
				return Titanfall2HudRuiStatus.Loading;
			}
			_hudRuiRequests[uiName] = request;
		}

		if ( !request.Finished && !request.Cancelled )
		{
			mount.PumpWeaponPrewarm();
			if ( !request.Finished ) return Titanfall2HudRuiStatus.Loading;
		}

		// Text styles enqueue font dependencies when the descriptor is published.
		if ( !request.Cancelled && request.Failed == 0 )
		{
			asset = GetRui( revision, uiName );
			if ( asset is not null ) return Titanfall2HudRuiStatus.Ready;
		}
		error = request.Errors.FirstOrDefault() ?? $"Compiled HUD RUI unavailable: {uiName}";
		return Titanfall2HudRuiStatus.Missing;
	}
}

public partial class Titanfall2Mount
{
	internal string ContentRevision => _contentSnapshot?.Revision;

	internal bool TryReadSnapshotFile( string path, out byte[] bytes )
	{
		bytes = null;
		if ( _contentSnapshot is null || !_contentSnapshot.TryGet( path, out var entry ) ) return false;
		var source = _contentSnapshot.GetSource( entry.Path );
		return source is not null && source.TryReadAllBytes( out bytes, out _ );
	}

	internal Titanfall2WeaponUiLayout GetWeaponUiLayout( string name ) =>
		_gameplayCache.WeaponUi.GetLayout( ContentRevision, name );

	internal Titanfall2RuiAsset GetRuiAsset( string name ) =>
		_gameplayCache.WeaponUi.GetRui( ContentRevision, name );

	internal Titanfall2HudRuiStatus RequestHudRui( string uiName, out Titanfall2RuiAsset asset, out string error ) =>
		_gameplayCache.WeaponUi.RequestHudRui( this, uiName, out asset, out error );

	internal static (Titanfall2WeaponUiLayout Layout, Titanfall2RuiAsset Rui) ReadWeaponUiPackage( Titanfall2ContentSnapshot snapshot, string name, System.Threading.CancellationToken cancellation )
	{
		var ruiKey = Titanfall2WeaponUiCache.NormalizeRuiAssetKey( name );
		var fullName = "ui/" + ruiKey;
		if ( Titanfall2WeaponUiCache.TryGetHudRuiGuid( fullName, out var guid ) )
			return (null, ReadHudRui( snapshot, ruiKey, guid, cancellation ));

		Titanfall2WeaponUiLayout layout = Titanfall2WeaponUiCatalog.TryGet( fullName, out var catalogLayout ) ? catalogLayout : null;
		Titanfall2RuiAsset rui = null;
		ulong? matchedGuid = null;
		foreach ( var entry in snapshot.Entries.Where( x => x.Kind == "ui" && x.Archive is not null ) )
		{
			cancellation.ThrowIfCancellationRequested();
			if ( matchedGuid.HasValue && entry.Asset.Guid != matchedGuid.Value ) continue;
			if ( !RpakWeaponUiLayoutReader.TryReadName( entry.Archive, entry.Asset, out var candidate )
				|| !string.Equals( candidate, fullName, StringComparison.OrdinalIgnoreCase ) ) continue;
			matchedGuid = entry.Asset.Guid;
			if ( rui is null && RpakRuiAssetReader.TryRead( entry.Archive, entry.Asset, out var parsedRui, out _ ) )
				rui = parsedRui;
			if ( layout is null && RpakWeaponUiLayoutReader.TryRead( entry.Archive, entry.Asset, out var parsedLayout ) )
				layout = parsedLayout;
			if ( rui is not null && layout is not null ) break;
		}
		return (layout, rui);
	}

	static Titanfall2RuiAsset ReadHudRui( Titanfall2ContentSnapshot snapshot, string name, ulong guid, System.Threading.CancellationToken cancellation )
	{
		if ( !snapshot.TryGetNative( "ui", guid, out var first ) )
			throw new InvalidDataException( $"Compiled HUD RUI not indexed: ui/{name} ({guid:x16})" );

		string diagnostic = null;
		// A patch can index this GUID but omit unchanged pages. Try candidates in mount order.
		foreach ( var entry in snapshot.Explain( first.Path, "ui" ) )
		{
			cancellation.ThrowIfCancellationRequested();
			if ( entry.Asset.Guid != guid ) continue;
			if ( !RpakRuiAssetReader.TryRead( entry.Archive, entry.Asset, out var parsed, out var reason ) )
			{
				diagnostic = $"{entry.SourceId}: {reason}";
				continue;
			}
			if ( string.Equals( parsed.Name, name, StringComparison.OrdinalIgnoreCase ) ) return parsed;
			diagnostic = $"{entry.SourceId}: unexpected descriptor {parsed.Name}";
		}
		throw new InvalidDataException( $"Cannot read compiled HUD RUI ui/{name} ({guid:x16}): {diagnostic}" );
	}

	static Titanfall2WeaponUiLayout ReadWeaponUiLayout( Titanfall2ContentSnapshot snapshot, string name, System.Threading.CancellationToken cancellation ) =>
		ReadWeaponUiPackage( snapshot, name, cancellation ).Layout;

	void PublishWeaponUiLayout( Titanfall2WeaponUiLayout layout, Titanfall2RuiAsset rui = null ) =>
		_gameplayCache.WeaponUi.Publish( ContentRevision, layout, rui );
}
