public partial class Titanfall2Mount
{
	Dictionary<string, Titanfall2WeaponUiLayout> _weaponUiLayouts;
	Dictionary<string, Titanfall2RuiAsset> _ruiAssets;
	string _weaponUiRevision;

	internal string ContentRevision => _contentSnapshot?.Revision;

	internal bool TryReadSnapshotFile( string path, out byte[] bytes )
	{
		bytes = null;
		if ( _contentSnapshot is null || !_contentSnapshot.TryGet( path, out var entry ) ) return false;
		var source = _contentSnapshot.GetSource( entry.Path );
		return source is not null && source.TryReadAllBytes( out bytes, out _ );
	}

	internal void ClearWeaponUiLayouts()
	{
		_weaponUiLayouts = null;
		_ruiAssets = null;
		_weaponUiRevision = null;
	}

	internal Titanfall2WeaponUiLayout GetWeaponUiLayout( string name )
	{
		if ( _contentSnapshot is null || string.IsNullOrWhiteSpace( name ) ) return null;
		if ( _weaponUiRevision != _contentSnapshot.Revision ) { ClearWeaponUiLayouts(); _weaponUiRevision = _contentSnapshot.Revision; }
		if ( _weaponUiLayouts?.GetValueOrDefault( name ) is { } cached ) return cached;
		return Titanfall2WeaponUiCatalog.TryGet( name, out var known ) ? known : null;
	}

	internal Titanfall2RuiAsset GetRuiAsset( string name )
	{
		if ( _contentSnapshot is null || string.IsNullOrWhiteSpace( name ) ) return null;
		if ( _weaponUiRevision != _contentSnapshot.Revision ) { ClearWeaponUiLayouts(); _weaponUiRevision = _contentSnapshot.Revision; }
		var key = NormalizeRuiAssetKey( name );
		return _ruiAssets?.GetValueOrDefault( key );
	}

	static string NormalizeRuiAssetKey( string name )
	{
		var trimmed = name.Trim().Replace( '\\', '/' );
		return trimmed.StartsWith( "ui/", StringComparison.OrdinalIgnoreCase ) ? trimmed[3..] : trimmed;
	}

	static (Titanfall2WeaponUiLayout Layout, Titanfall2RuiAsset Rui) ReadWeaponUiPackage( Titanfall2ContentSnapshot snapshot, string name, System.Threading.CancellationToken cancellation )
	{
		var ruiKey = NormalizeRuiAssetKey( name );
		var fullName = "ui/" + ruiKey;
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

	static Titanfall2WeaponUiLayout ReadWeaponUiLayout( Titanfall2ContentSnapshot snapshot, string name, System.Threading.CancellationToken cancellation ) =>
		ReadWeaponUiPackage( snapshot, name, cancellation ).Layout;

	void PublishWeaponUiLayout( Titanfall2WeaponUiLayout layout, Titanfall2RuiAsset rui = null )
	{
		if ( _weaponUiRevision != _contentSnapshot.Revision ) { ClearWeaponUiLayouts(); _weaponUiRevision = _contentSnapshot.Revision; }
		if ( layout is not null )
		{
			_weaponUiLayouts ??= new( StringComparer.OrdinalIgnoreCase );
			_weaponUiLayouts[layout.Name] = layout;
		}
		if ( rui is not null )
		{
			_ruiAssets ??= new( StringComparer.OrdinalIgnoreCase );
			_ruiAssets[NormalizeRuiAssetKey( rui.Name )] = rui;
		}
	}
}
