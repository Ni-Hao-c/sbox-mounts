using System.Globalization;

internal sealed record Titanfall2TitanCrosshairEntry( string Ui, float BaseSpread, IReadOnlyDictionary<string, string> Args );

internal sealed record Titanfall2TitanCrosshairData( IReadOnlyDictionary<int, Titanfall2TitanCrosshairEntry> Entries,
	IReadOnlyList<Titanfall2TitanCrosshairEntry> BaseLayers, IReadOnlyList<Titanfall2TitanCrosshairEntry> LongLayers,
	IReadOnlyList<Titanfall2TitanCrosshairEntry> ClosePowerLayers, IReadOnlyList<Titanfall2TitanCrosshairEntry> LongPowerLayers,
	IReadOnlyList<Titanfall2TitanCrosshairEntry> BurstLayers )
{
	internal IReadOnlyList<Titanfall2TitanCrosshairEntry> SelectActive( bool longRange, bool powerShot, bool toneBurst ) =>
		(longRange, powerShot, toneBurst) switch
		{
			(true, true, _) => LongPowerLayers,
			(false, true, _) => ClosePowerLayers,
			(true, false, _) => LongLayers,
			(false, false, true) => BurstLayers,
			_ => BaseLayers
		};

	internal Titanfall2TitanCrosshairEntry Primary => BaseLayers.FirstOrDefault();
	internal Titanfall2TitanCrosshairEntry ClosePowerShot => ClosePowerLayers.FirstOrDefault();
	internal Titanfall2TitanCrosshairEntry Select( bool longRange, bool powerShot ) => SelectActive( longRange, powerShot, false ).FirstOrDefault();
}

public partial class Titanfall2Mount
{
	internal Titanfall2TitanCrosshairData ReadTitanCrosshair( string scriptName )
	{
		var snapshot = _contentSnapshot;
		return Titanfall2WeaponData.ReadTitanCrosshair( scriptName, path => Titanfall2RetailScriptReader.ReadSnapshotText( snapshot, path ) );
	}
}

internal sealed partial record Titanfall2WeaponData
{
	const string PredatorCrosshairScript = "mp_titanweapon_predator_cannon";
	const string ToneCrosshairScript = "mp_titanweapon_sticky_40mm";
	const string CrosshairIndex = "rui_crosshair_index";
	const string ActiveCrosshairCount = "active_crosshair_count";

	static string CrosshairScriptStem( string name )
	{
		var stem = name?.Replace( '\\', '/' ).ToLowerInvariant();
		if ( stem is null ) return null;
		if ( stem.StartsWith( Folder, StringComparison.Ordinal ) ) stem = stem[Folder.Length..];
		return stem.EndsWith( ".txt", StringComparison.Ordinal ) ? stem[..^4] : stem;
	}

	internal static bool SupportsTitanCrosshair( string scriptName )
	{
		var stem = CrosshairScriptStem( scriptName );
		if ( string.IsNullOrEmpty( stem ) || !stem.All( c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' ) ) return false;
		return stem.StartsWith( "mp_titanweapon_", StringComparison.Ordinal ) || stem.StartsWith( "mp_titanability_", StringComparison.Ordinal )
			|| stem.StartsWith( "mp_titancore_", StringComparison.Ordinal ) || stem.StartsWith( "melee_titan_", StringComparison.Ordinal );
	}

	internal static Titanfall2TitanCrosshairData ReadTitanCrosshair( string scriptName, Func<string, string> read )
	{
		var stem = CrosshairScriptStem( scriptName );
		if ( !SupportsTitanCrosshair( scriptName ) ) throw new InvalidDataException( $"Unsupported Titan crosshair script: {scriptName}" );
		var path = $"{Folder}{stem}.txt";
		var root = ReadFile( path, read, new( StringComparer.OrdinalIgnoreCase ) );
		var mods = ReadMods( root );
		root.Blocks.TryGetValue( "MP_BASE", out var mp );
		var definitions = new Block();
		if ( root.Blocks.TryGetValue( "RUI_CrosshairData", out var common ) ) definitions.Merge( common );
		if ( mp is not null && mp.Blocks.TryGetValue( "RUI_CrosshairData", out var multiplayer ) ) definitions.Merge( multiplayer );
		var entries = ReadTitanCrosshairEntries( definitions, path );

		string Value( string key, Block mod )
		{
			var value = root.Values.GetValueOrDefault( key );
			if ( mp is not null && mp.Values.TryGetValue( key, out var overrideValue ) && !overrideValue.Equals( "<KEEP_DEFAULT>", StringComparison.OrdinalIgnoreCase ) ) value = overrideValue;
			if ( mod is not null && mod.Values.TryGetValue( key, out var modifier ) && !modifier.Equals( "<KEEP_DEFAULT>", StringComparison.OrdinalIgnoreCase ) )
				return ApplyModValue( value, modifier, $"{path}/{key}" );
			return value;
		}

		IReadOnlyList<Titanfall2TitanCrosshairEntry> Select( string mode = null )
		{
			Block mod = null;
			if ( mode is not null && !mods.Blocks.TryGetValue( mode, out mod ) ) throw new InvalidDataException( $"{path}: missing Mods/{mode}." );
			var countText = Value( ActiveCrosshairCount, mod );
			var indexText = Value( CrosshairIndex, mod );
			var count = entries.Count == 0 ? 0 : 1;
			var index = 0;
			if ( countText is not null && !int.TryParse( countText, NumberStyles.None, CultureInfo.InvariantCulture, out count ) )
				throw new InvalidDataException( $"{path}: invalid {ActiveCrosshairCount} '{countText}'." );
			if ( indexText is not null && !int.TryParse( indexText, NumberStyles.None, CultureInfo.InvariantCulture, out index ) )
				throw new InvalidDataException( $"{path}: invalid {CrosshairIndex} '{indexText}'." );
			if ( count == 0 ) return [];
			if ( index == int.MaxValue || !entries.ContainsKey( index + 1 ) )
				throw new InvalidDataException( $"{path} ({mode ?? "base"}): {CrosshairIndex} '{index}' has no authored entry." );

			// Engine indices start at zero. BT's XO-16 requests two slots but only authors Crosshair_1.
			return entries.Where( pair => pair.Key > index && pair.Key - index <= count ).OrderBy( pair => pair.Key ).Select( pair => pair.Value ).ToArray();
		}

		var primary = Select();
		if ( stem is PredatorCrosshairScript or "mp_titanweapon_predator_cannon_siege" )
			return new( entries, primary, Select( "LongRangeAmmo" ), Select( "CloseRangePowerShot" ), Select( "LongRangePowerShot" ), primary );
		var burst = stem == ToneCrosshairScript ? Select( "pas_tone_burst" ) : primary;
		return new( entries, primary, primary, primary, primary, burst );
	}

	static Dictionary<int, Titanfall2TitanCrosshairEntry> ReadTitanCrosshairEntries( Block definitions, string path )
	{
		const string prefix = "Crosshair_";
		var entries = new Dictionary<int, Titanfall2TitanCrosshairEntry>();
		definitions.Blocks.TryGetValue( "DefaultArgs", out var defaults );
		foreach ( var (name, block) in definitions.Blocks )
		{
			if ( !name.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( !int.TryParse( name[prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var slot ) || slot < 1 || entries.ContainsKey( slot ) )
				throw new InvalidDataException( $"{path}: invalid or duplicate slot {name}." );
			if ( !block.Values.TryGetValue( "ui", out var ui ) || string.IsNullOrWhiteSpace( ui ) ) throw new InvalidDataException( $"{path}: missing {name}/ui." );
			var spread = 0f;
			if ( block.Values.TryGetValue( "base_spread", out var text ) && (!float.TryParse( text, NumberStyles.Float, CultureInfo.InvariantCulture, out spread ) || !float.IsFinite( spread )) )
				throw new InvalidDataException( $"{path}: invalid {name}/base_spread '{text}'." );
			var args = defaults is null ? new( StringComparer.OrdinalIgnoreCase ) : new Dictionary<string, string>( defaults.Values, StringComparer.OrdinalIgnoreCase );
			if ( block.Blocks.TryGetValue( "Args", out var local ) )
				foreach ( var (key, source) in local.Values ) args[key] = source;
			entries.Add( slot, new( ui, spread, args ) );
		}
		return entries;
	}
}
