using System;
using System.Text.Json;

namespace Source1;

partial class RespawnAssets
{
	// Retail pak indices, including common at slot zero, remain stable for shader sets, UI and the disk cache.
	private readonly List<string> _modPaks = [];

	private string PakPath( int index ) => index < _paks.Count ? _paks[index] : _modPaks[index - _paks.Count];

	private string StarPakPath( int index, string headerPath )
	{
		if ( index < _paks.Count )
			return $"{_gameDirectory}/{headerPath}";

		// Northstar installs the declared stream as a sibling of its RPak, even for a paks/Win64/... header path.
		var name = Path.GetFileName( headerPath );
		if ( !name.EndsWith( ".starpak", StringComparison.OrdinalIgnoreCase ) || name.Contains( ':' ) )
			throw new InvalidDataException( $"{PakPath( index )}: invalid StarPak name '{headerPath}'." );
		var path = PakPath( index );
		return path[..(path.LastIndexOf( '/' ) + 1)] + name;
	}

	private void IndexModPaks( IReadOnlyList<string> modRoots )
	{
		if ( modRoots.Count == 0 ) return;

		var rules = modRoots.SelectMany( ReadModPakRules ).ToArray();
		var loaded = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var path in _paks )
		{
			var family = PakNamePattern.Match( Path.GetFileName( path ) ).Groups["family"].Value;
			if ( family.Equals( "common", StringComparison.OrdinalIgnoreCase ) || family.Equals( "ui", StringComparison.OrdinalIgnoreCase ) )
				loaded.Add( family + ".rpak" );
		}

		// A retail map may be indexed for browsing without being loaded. Only global requests can trigger Postload.
		var requested = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var active = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		bool changed;
		do
		{
			changed = false;
			foreach ( var rule in rules )
			{
				if ( !rule.Preload && (rule.After is null || !loaded.Contains( rule.After )) ) continue;
				if ( !requested.Add( rule.Path ) ) continue;
				if ( !_fileSystem.FileExists( rule.Path ) )
				{
					Log.Warning( $"Northstar global RPak declared but missing: {rule.Path}" );
					continue;
				}
				active.Add( rule.Path );
				loaded.Add( Path.GetFileName( rule.Path ) );
				changed = true;
			}
		} while ( changed );

		foreach ( var rule in rules.Where( r => active.Contains( r.Path ) ) )
		{
			var index = _paks.Count + _modPaks.Count;
			RPakFile pak;
			try { pak = new RPakFile( _fileSystem, rule.Path ); }
			catch ( Exception e ) when ( IsPakReadError( e ) )
			{
				throw new InvalidDataException( $"{rule.Path}: could not index Northstar RPak: {e.Message}", e );
			}
			_modPaks.Add( rule.Path );
			foreach ( var asset in pak.Assets )
			{
				if ( asset.Type == Matl || asset.Type == Txtr )
					_assets.TryAdd( asset.Guid, (index, asset) );
			}
		}
	}

	private static bool IsPakReadError( Exception e ) => e is IOException or InvalidDataException or ArgumentOutOfRangeException or IndexOutOfRangeException or NotSupportedException;

	private readonly record struct ModPakRule( string Path, bool Preload, string After );

	private IEnumerable<ModPakRule> ReadModPakRules( string root )
	{
		var directory = $"{root}/paks";
		var manifest = $"{directory}/rpak.json";
		if ( !_fileSystem.FileExists( manifest ) ) return [];

		using var stream = _fileSystem.OpenRead( manifest );
		try
		{
			using var document = JsonDocument.Parse( stream, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip } );
			var rules = new Dictionary<string, ModPakRule>( StringComparer.OrdinalIgnoreCase );
			foreach ( var section in document.RootElement.EnumerateObject() )
			{
				if ( section.Name is not ("Preload" or "Postload") ) continue;
				foreach ( var item in section.Value.EnumerateObject() )
				{
					var name = item.Name;
					if ( name.IndexOfAny( ['/', '\\', ':'] ) >= 0 || !name.EndsWith( ".rpak", StringComparison.OrdinalIgnoreCase ) )
						throw new InvalidDataException( $"{manifest}: invalid RPak filename '{name}'." );
					var rule = rules.GetValueOrDefault( name, new ModPakRule( $"{directory}/{name}", false, null ) );
					rules[name] = section.Name == "Preload" ? rule with { Preload = item.Value.GetBoolean() } : rule with { After = item.Value.GetString() };
				}
			}
			return rules.Values.OrderBy( r => r.Path, StringComparer.OrdinalIgnoreCase ).ToArray();
		}
		catch ( Exception e ) when ( e is JsonException or InvalidOperationException )
		{
			throw new InvalidDataException( $"{manifest}: invalid Northstar RPak rules: {e.Message}", e );
		}
	}
}
