using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Source1;

/// <summary>
/// Materials and textures from Titanfall 2's RPaks. Models and maps name materials; the RPaks hold them by GUID.
/// </summary>
internal sealed partial class RespawnAssets
{
	private static readonly uint Matl = RPakFile.FourCC( "matl" );
	private static readonly uint Txtr = RPakFile.FourCC( "txtr" );
	private static readonly uint Shds = RPakFile.FourCC( "shds" );
	private static readonly string[] MaterialSuffixes = ["_skn", "_fix", "_wld", "_gen", "_rgd"];

	private readonly BaseFileSystem _fileSystem;
	private readonly string _gameDirectory;
	private readonly List<string> _paks = [];
	private readonly Dictionary<ulong, (int Pak, RPakFile.Asset Asset)> _assets = [];
	private readonly ConcurrentDictionary<string, Material> _materials = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<string, bool> _effectCards = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<string, bool> _waterMaterials = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<string, bool> _vcolaWaterMaterials = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<string, bool> _slimeMaterials = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Whether a material is an atmosphere effect card: the unlit, distance-faded godrays, dust and haze sheets
	/// (shader sets "uberUnlit...Adf..."). They're left out of maps; they don't hold up outside the game's renderer.
	/// </summary>
	public bool IsEffectCard( Material material ) => material?.Name is { } name && _effectCards.ContainsKey( name );

	/// <summary>Whether a material was routed to the shared water/refract shader.</summary>
	public bool IsWaterMaterial( Material material ) => material?.Name is { } name && _waterMaterials.ContainsKey( name );

	public bool IsSlimeMaterial( string materialName ) =>
		materialName is not null && _slimeMaterials.ContainsKey( NormalizeName( materialName ) );
	private readonly ConcurrentDictionary<ulong, Texture> _textures = new();
	private readonly ConcurrentDictionary<int, Lazy<PakData>> _extracted = new();
	private readonly object _timingLock = new();
	/// <summary>Paks decompressed so far and the time it took, for build timings.</summary>
	internal static int PakLoads;
	internal static double PakSeconds;

	private static readonly Regex PakNamePattern = new( @"^(?<family>.+?)(\((?<patch>\d+)\))?\.rpak$", RegexOptions.IgnoreCase );

	public int AssetCount => _assets.Count;
	public IReadOnlyList<string> Paks => _paks;

	/// <param name="fileSystem">The installation.</param>
	/// <param name="gameDirectory">The "r2" folder in it.</param>
	public RespawnAssets( BaseFileSystem fileSystem, string gameDirectory )
	{
		_fileSystem = fileSystem;
		_gameDirectory = gameDirectory;
		var directory = $"{gameDirectory}/paks/Win64";
		if ( !fileSystem.DirectoryExists( directory ) )
			return;

		// The game loads the newest pak of each family; patched ones rebuild their older pages from the chain below them.
		var families = new Dictionary<string, (int Patch, string Path)>( StringComparer.OrdinalIgnoreCase );
		foreach ( var name in fileSystem.FindFile( directory, "*.rpak" ) )
		{
			var path = $"{directory}/{name}";
			var match = PakNamePattern.Match( Path.GetFileName( path ) );
			if ( !match.Success )
				continue;
			var patch = match.Groups["patch"].Success ? int.Parse( match.Groups["patch"].Value ) : 0;
			var family = match.Groups["family"].Value;
			if ( !families.TryGetValue( family, out var current ) || current.Patch < patch )
				families[family] = (patch, path);
		}
		_paks.AddRange( families
			.OrderBy( f => !f.Key.Equals( "common", StringComparison.OrdinalIgnoreCase ) )
			.ThenBy( f => f.Key.EndsWith( "_loadscreen", StringComparison.OrdinalIgnoreCase ) )
			.ThenBy( f => f.Key, StringComparer.OrdinalIgnoreCase )
			.Select( f => f.Value.Path ) );

		var indexed = ReadIndexCache() ?? BuildIndex();
		for ( var i = 0; i < indexed.Length; i++ )
			foreach ( var asset in indexed[i] )
				_assets.TryAdd( asset.Guid, (i, asset) );
	}

	private RPakFile.Asset[][] BuildIndex()
	{
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var indexed = new RPakFile.Asset[_paks.Count][];
		for ( var i = 0; i < _paks.Count; i++ )
		{
			try
			{
				indexed[i] = new RPakFile( _fileSystem, _paks[i] ).Assets.Where( a => a.Type == Matl || a.Type == Txtr ).ToArray();
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
			{
				Log.Warning( $"{_paks[i]}: RPak was not indexed: {e.Message}" );
				indexed[i] = [];
			}
		}
		Log.Info( $"Titanfall 2: indexed {_paks.Count} RPaks in {timer.Elapsed.TotalSeconds:0.0}s" );
		WriteIndexCache( indexed );
		return indexed;
	}

	private const int CacheVersion = 2;
	private const string CachePath = "sbox-mounts/r2-rpak-index.bin";

	private (string Path, long Length) Signature( string path ) => (Path.GetFileName( path ), _fileSystem.FileSize( path ));

	private RPakFile.Asset[][] ReadIndexCache()
	{
		try
		{
			if ( FileSystem.Data is not { } data || !data.FileExists( CachePath ) )
				return null;
			using var reader = new BinaryReader( data.OpenRead( CachePath ) );
			if ( reader.ReadInt32() != CacheVersion || reader.ReadInt32() != _paks.Count )
				return null;
			var indexed = new RPakFile.Asset[_paks.Count][];
			for ( var i = 0; i < _paks.Count; i++ )
			{
				if ( (reader.ReadString(), reader.ReadInt64()) != Signature( _paks[i] ) )
					return null;
				indexed[i] = new RPakFile.Asset[reader.ReadInt32()];
				for ( var j = 0; j < indexed[i].Length; j++ )
					indexed[i][j] = new RPakFile.Asset( reader.ReadUInt64(), reader.ReadUInt32(), reader.ReadInt32(),
						new RPakFile.PagePtr( reader.ReadInt32(), reader.ReadInt32() ), new RPakFile.PagePtr( reader.ReadInt32(), reader.ReadInt32() ),
						reader.ReadInt64(), reader.ReadInt32() );
			}
			return indexed;
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException )
		{
			return null;
		}
	}

	private void WriteIndexCache( RPakFile.Asset[][] indexed )
	{
		try
		{
			if ( FileSystem.Data is not { } data )
				return;
			data.CreateDirectory( "sbox-mounts" );
			using ( var writer = new BinaryWriter( data.OpenWrite( CachePath ) ) )
			{
				writer.Write( CacheVersion );
				writer.Write( _paks.Count );
				for ( var i = 0; i < _paks.Count; i++ )
				{
					var (name, length) = Signature( _paks[i] );
					writer.Write( name );
					writer.Write( length );
					writer.Write( indexed[i].Length );
					foreach ( var a in indexed[i] )
					{
						writer.Write( a.Guid );
						writer.Write( a.Type );
						writer.Write( a.Version );
						writer.Write( a.Header.Index );
						writer.Write( a.Header.Offset );
						writer.Write( a.Cpu.Index );
						writer.Write( a.Cpu.Offset );
						writer.Write( a.StarpakOffset );
						writer.Write( a.HeaderSize );
					}
				}
			}
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException )
		{
			Log.Trace( $"RPak index cache was not written: {e.Message}" );
		}
	}

	/// <summary>
	/// What materials and textures need from one pak, copied out so the decompressed pak (hundreds of MB, and its whole
	/// patch chain for a patched one) can go: material headers and texture lists, texture headers, names and permanent mips.
	/// </summary>
	private sealed class PakData
	{
		public string[] StarPaks;
		public readonly Dictionary<ulong, byte[]> MaterialHeaders = [];
		public readonly Dictionary<ulong, ulong[]> MaterialTextures = [];
		public readonly Dictionary<ulong, byte[]> MaterialConstants = [];
		public readonly Dictionary<ulong, string> MaterialSurfaceProps = [];
		public readonly Dictionary<ulong, string> ShaderSetNames = [];
		public readonly Dictionary<ulong, (byte[] Header, string Name, byte[] Mips)> Textures = [];
		public readonly Dictionary<string, UiImage> UiImages = new( StringComparer.OrdinalIgnoreCase );
		public readonly Dictionary<string, RuiAsset> Ruis = new( StringComparer.OrdinalIgnoreCase );
		public RuiFont[] Fonts;
	}

	private const int MaterialHeaderSize = 0xD0;
	/// <summary>The size of the game shaders' CBufUberStatic, the per-material constants.</summary>
	private const int UberStaticSize = 0xE0;

	/// <summary>A material's CBufUberStatic bytes, or null.</summary>
	public byte[] GetMaterialConstants( ulong guid ) => Extract( _assets[guid].Pak ).MaterialConstants?.GetValueOrDefault( guid );

	/// <summary>
	/// The name of a material's shader set (the material header's pointer at 0x90), e.g. "uberUnlitVcoltVcolaAdfAefAddNoCocNoTsaaSamp2_fix".
	/// Respawn names them after their features, so this is how a material says it's unlit, fades, scrolls or cuts out.
	/// </summary>
	public string GetShaderSetName( ulong material )
	{
		// Shader sets aren't indexed: they ship in the material's own pak or in common (the first pak).
		var pak = _assets[material].Pak;
		var set = BinaryPrimitives.ReadUInt64LittleEndian( Extract( pak ).MaterialHeaders[material].AsSpan( 0x90 ) );
		return Extract( pak ).ShaderSetNames?.GetValueOrDefault( set ) ?? (pak != 0 && _paks.Count > 0 ? Extract( 0 ).ShaderSetNames?.GetValueOrDefault( set ) : null);
	}
	private const int TextureHeaderSize = 56;

	/// <summary>Decompresses a pak once per session and keeps only its material and texture data.</summary>
	private PakData Extract( int index ) => _extracted.GetOrAdd( index, i => new Lazy<PakData>( () => Load( i ) ) ).Value;

	private PakData Load( int index )
	{
		{
			var timer = System.Diagnostics.Stopwatch.StartNew();
			var pak = new RPakFile( _fileSystem, _paks[index] );
			var data = new PakData { StarPaks = pak.StarPaks };
			foreach ( var asset in pak.Assets )
			{
				if ( asset.Type == Matl )
				{
					data.MaterialHeaders[asset.Guid] = pak.Read( asset.Header, MaterialHeaderSize ).ToArray();
					if ( pak.ReadString( pak.ReadPointer( asset.Header, 0x20 ) ) is { Length: > 0 } surfaceProp )
						data.MaterialSurfaceProps[asset.Guid] = surfaceProp;
					// The header points to the texture GUIDs at 0x98 and to a second list at 0xA0 that follows them, which bounds the first.
					var handles = pak.ReadPointer( asset.Header, 0x98 );
					var streaming = pak.ReadPointer( asset.Header, 0xA0 );
					var count = handles.Index == streaming.Index ? (streaming.Offset - handles.Offset) / 8 : 0;
					var guids = new ulong[Math.Max( count, 0 )];
					var bytes = count > 0 ? pak.Read( handles, count * 8 ) : default;
					for ( var i = 0; i < guids.Length; i++ )
						guids[i] = BinaryPrimitives.ReadUInt64LittleEndian( bytes[(i * 8)..] );
					data.MaterialTextures[asset.Guid] = guids;
					// The CPU page starts with a pointer to the material's CBufUberStatic constants, their size and a version.
					if ( asset.Cpu.IsValid )
					{
						var cpu = pak.Read( asset.Cpu, 16 );
						var constants = new RPakFile.PagePtr( BinaryPrimitives.ReadInt32LittleEndian( cpu ), BinaryPrimitives.ReadInt32LittleEndian( cpu[4..] ) );
						var size = BinaryPrimitives.ReadInt32LittleEndian( cpu[8..] );
						if ( constants.IsValid && size is >= UberStaticSize and <= 0x1000 )
							data.MaterialConstants[asset.Guid] = pak.Read( constants, size ).ToArray();
					}
				}
				else if ( asset.Type == Shds )
					data.ShaderSetNames[asset.Guid] = pak.ReadString( pak.ReadPointer( asset.Header, 8 ) ) ?? "";
				else if ( asset.Type == Txtr )
				{
					var header = pak.Read( asset.Header, TextureHeaderSize ).ToArray();
					var name = pak.ReadString( pak.ReadPointer( asset.Header, 8 ) ) ?? "";
					var mips = PermanentMipBytes( header ) is var size and > 0 ? pak.Read( asset.Cpu, size ).ToArray() : [];
					data.Textures[asset.Guid] = (header, name, mips);
				}
				else if ( asset.Type == Uimg )
					ReadUiImages( pak, asset, data.UiImages );
				else if ( asset.Type == Ui )
					ReadRui( pak, asset, data.Ruis );
				else if ( asset.Type == FontAsset )
					data.Fonts = ReadFonts( pak, asset );
			}
			lock ( _timingLock )
			{
				PakLoads++;
				PakSeconds += timer.Elapsed.TotalSeconds;
			}
			return data;
		}
	}

	/// <summary>How many bytes of a texture's permanent mips its CPU page holds (each mip padded to 16).</summary>
	private static int PermanentMipBytes( byte[] header )
	{
		var layout = TextureLayout.Read( header );
		if ( layout is null )
			return 0;
		var size = 0;
		for ( var mip = layout.Value.Streamed + layout.Value.Optional; mip < layout.Value.Total; mip++ )
			size += (layout.Value.SlicePitch( mip ) + 15) & ~15;
		return size;
	}

	/// <summary>Texture v8 header fields: size, format, and how many mips are permanent, streamed and optional.</summary>
	private readonly record struct TextureLayout( int Width, int Height, int SourceFormat, ImageFormat Format, int BlockBytes, int BlockSize,
		int Permanent, int Streamed, int Optional )
	{
		public int Total => Permanent + Streamed + Optional;

		public int SlicePitch( int mip ) => BlockBytes
			* ((Math.Max( 1, Width >> mip ) + BlockSize - 1) / BlockSize)
			* ((Math.Max( 1, Height >> mip ) + BlockSize - 1) / BlockSize);

		/// <summary>The layout, or null for formats and texture arrays this doesn't support.</summary>
		public static TextureLayout? Read( byte[] header )
		{
			int width = BinaryPrimitives.ReadUInt16LittleEndian( header.AsSpan( 0x10 ) );
			int height = BinaryPrimitives.ReadUInt16LittleEndian( header.AsSpan( 0x12 ) );
			int sourceFormat = BinaryPrimitives.ReadUInt16LittleEndian( header.AsSpan( 0x16 ) );
			var arraySize = Math.Max( 1, (int)header[0x1E] );
			var (format, blockBytes, blockSize) = GetFormat( sourceFormat );
			if ( format == ImageFormat.None || arraySize != 1 || width == 0 || height == 0 )
				return null;
			return new( width, height, sourceFormat, format, blockBytes, blockSize, header[0x21], header[0x22], header[0x1D] );
		}
	}

	/// <summary>Finds the RPak material for a model or map material name ("models/weapons/r101/r101").</summary>
	public bool TryFindMaterial( string name, out ulong guid )
	{
		name = NormalizeName( name );
		foreach ( var suffix in MaterialSuffixes )
		{
			guid = RPakFile.Guid( $"material/{name}{suffix}.rpak" );
			if ( _assets.TryGetValue( guid, out var entry ) && entry.Asset.Type == Matl )
				return true;
		}
		guid = 0;
		return false;
	}

	internal static string NormalizeName( string name )
	{
		name = name.Replace( '\\', '/' );
		if ( name.StartsWith( "materials/", StringComparison.OrdinalIgnoreCase ) )
			name = name[10..];
		if ( name.EndsWith( ".vmt", StringComparison.OrdinalIgnoreCase ) )
			name = name[..^4];
		return name;
	}

	/// <summary>A plain surface of one grey level, for a material the paks don't have.</summary>
	public Material SolidMaterial( string resourceName, float level, float gloss = 0.3f ) => _materials.GetOrAdd( resourceName, _ =>
	{
		var material = Material.Create( resourceName, "shaders/source1/r2_model.shader", anonymous: false );
		material.Set( "g_tColor", SolidTexture( level ) );
		material.Set( "g_tNormal", FlatNormal );
		material.Set( "g_tGloss", SolidTexture( gloss ) );
		material.Set( "g_tSpecular", SolidTexture( 0.04f ) );
		material.Set( "g_tEmissive", Texture.Black );
		foreach ( var attribute in new[] { "g_tOcclusion", "g_tCavity", "g_tOpacity" } )
			material.Set( attribute, Texture.White );
		return material;
	} );

	public Material LoadMaterial( string name, string resourceName )
	{
		if ( !TryFindMaterial( name, out var guid ) )
			return null;
		return _materials.GetOrAdd( resourceName, _ => CreateMaterial( guid, name, resourceName ) );
	}

	/// <summary>Loads a variant of an RPak material enabled to read embedded MDL53 VVC vertex colours (COLOR0).</summary>
	public Material LoadVertexColorMaterial( string name, string baseResourceName )
	{
		var baseMaterial = LoadMaterial( name, baseResourceName );
		if ( baseMaterial is null )
			return null;
		var isWater = IsWaterMaterial( baseMaterial );
		var needsWaterAlpha = isWater && _vcolaWaterMaterials.ContainsKey( baseMaterial.Name );
		var isR2Model = string.Equals( baseMaterial.ShaderName, "shaders/source1/r2_model.shader", StringComparison.OrdinalIgnoreCase );
		if ( !needsWaterAlpha && !isR2Model )
			return baseMaterial;
		var vcolResourceName = $"source1/r2/materials/vcol/{NormalizeName( name )}.vmat";
		return _materials.GetOrAdd( vcolResourceName, _ =>
		{
			var copy = baseMaterial.CreateCopy( vcolResourceName );
			if ( baseMaterial.Flags.IsTranslucent )
				copy.Attributes.Set( "translucent", 1 );
			if ( isWater )
			{
				_waterMaterials[copy.Name] = true;
				copy.Attributes.Set( "bWantsFBCopyTexture", 1 );
				copy.SetFeature( "F_SOURCE_VERTEX_ALPHA", 1 );
			}
			else
			{
				copy.SetFeature( "F_R2_VERTEX_COLOR", 1 );
			}
			return copy;
		} );
	}

	/// <summary>Texture GUIDs bound by a material, with the texture names that identify their slots.</summary>
	/// <summary>Decompresses the paks a material and its textures are in, about a second each, so creating it later doesn't.</summary>
	public void Warm( string name )
	{
		if ( TryFindMaterial( name, out var guid ) )
			GetMaterialTextures( guid );
	}

	public IReadOnlyList<(int HandleIndex, ulong Guid, string Name)> GetMaterialTextures( ulong guid )
	{
		var result = new List<(int, ulong, string)>();
		var handles = Extract( _assets[guid].Pak ).MaterialTextures.GetValueOrDefault( guid ) ?? [];
		for ( var handleIndex = 0; handleIndex < handles.Length; handleIndex++ )
		{
			var texture = handles[handleIndex];
			if ( texture != 0 && _assets.TryGetValue( texture, out var entry ) && entry.Asset.Type == Txtr
				&& Extract( entry.Pak ).Textures.TryGetValue( texture, out var data ) )
				result.Add( (handleIndex, texture, data.Name) );
		}
		return result;
	}

	private static readonly (string Suffix, string Attribute)[] Slots =
	[
		("_col", "g_tColor"), ("_nml", "g_tNormal"), ("_gls", "g_tGloss"), ("_spc", "g_tSpecular"),
		("_ao", "g_tOcclusion"), ("_cav", "g_tCavity"), ("_ilm", "g_tEmissive"), ("_opa", "g_tOpacity"),
	];

	private static bool IsWaterNormalTexture( string name ) =>
		name.EndsWith( "_nml", StringComparison.OrdinalIgnoreCase )
		|| name.EndsWith( "_nrm", StringComparison.OrdinalIgnoreCase )
		|| name.EndsWith( "_nor", StringComparison.OrdinalIgnoreCase )
		|| name.EndsWith( "_normal", StringComparison.OrdinalIgnoreCase );

	private static bool IsWaterAuxiliaryTexture( string name ) =>
		IsWaterNormalTexture( name )
		|| Slots.Any( slot => name.EndsWith( slot.Suffix, StringComparison.OrdinalIgnoreCase ) )
		|| name.EndsWith( "_dist", StringComparison.OrdinalIgnoreCase );

	private static readonly string[] LiquidNameTokens = ["water", "puddle", "sludge", "pool", "river", "ocean", "canal", "stream"];

	private string GetSurfaceProp( ulong material ) => Extract( _assets[material].Pak ).MaterialSurfaceProps.GetValueOrDefault( material );

	private static HashSet<string> ParseShaderFeatures( string shaderSetName ) => shaderSetName is null
		? []
		: Regex.Matches( shaderSetName.Split( '_' )[0], "[A-Z][a-z0-9]*" ).Select( m => m.Value ).ToHashSet();


	private static bool IsLiquidWaterMaterial( string name, string surfaceProp, HashSet<string> features, bool additive, bool alphaTest, bool hasOpacity )
	{
		if ( surfaceProp is null || !(surfaceProp.Equals( "water", StringComparison.OrdinalIgnoreCase ) || surfaceProp.Equals( "slime", StringComparison.OrdinalIgnoreCase )) )
			return false;
		if ( additive || alphaTest || hasOpacity )
			return false;
		if ( features.Contains( "Unlit" ) || features.Contains( "Cut" ) || features.Contains( "Lyr" ) || features.Contains( "Lyrtrans" ) )
			return false;
		var normalized = NormalizeName( name );
		if ( normalized.StartsWith( "world/decal/", StringComparison.OrdinalIgnoreCase ) )
			return false;
		// Allow Opam only for flat lake water like mp_thaw's homestead_test_water_01 (which lacks _opa/Cut).
		if ( features.Contains( "Opam" ) && !normalized.EndsWith( "homestead_test_water_01", StringComparison.OrdinalIgnoreCase ) )
			return false;
		return LiquidNameTokens.Any( token => normalized.Contains( token, StringComparison.OrdinalIgnoreCase ) );
	}

	private Material CreateMaterial( ulong guid, string name, string resourceName )
	{
		var textures = GetMaterialTextures( guid );
		var features = ParseShaderFeatures( GetShaderSetName( guid ) );
		var header = Extract( _assets[guid].Pak ).MaterialHeaders[guid];
		var state = header.AsSpan()[0x50..0x70];
		var blend = BinaryPrimitives.ReadUInt32LittleEndian( state );
		var rasterizer = BinaryPrimitives.ReadUInt16LittleEndian( state[0x16..] );
		var hasOpacity = textures.Any( t => t.Name.EndsWith( "_opa", StringComparison.OrdinalIgnoreCase ) );
		var translucent = (blend & 2) != 0;
		const int BlendOne = 2;
		var additive = translucent && ((blend >> 7) & 31) + 1 == BlendOne;
		var alphaTest = hasOpacity || (BinaryPrimitives.ReadUInt32LittleEndian( header.AsSpan()[0xC0..] ) & 0x10) != 0;
		var doubleSided = (rasterizer & 0b110) == 0b010;

		var surfaceProp = GetSurfaceProp( guid );
		if ( string.Equals( surfaceProp, "slime", StringComparison.OrdinalIgnoreCase ) )
			_slimeMaterials[NormalizeName( name )] = true;
		if ( IsLiquidWaterMaterial( name, surfaceProp, features, additive, alphaTest, hasOpacity ) )
			return CreateWaterMaterial( guid, name, surfaceProp, resourceName, textures, features, translucent, doubleSided );

		var material = Material.Create( resourceName, "shaders/source1/r2_model.shader", anonymous: false );
		var bound = new HashSet<string>();
		foreach ( var (handleIndex, texture, textureName) in textures )
		{
			var slot = Slots.FirstOrDefault( s => textureName.EndsWith( s.Suffix, StringComparison.OrdinalIgnoreCase ) );
			// The first handle is the albedo even when its name lacks "_col" (e.g. foliage "..._mip0").
			if ( slot.Attribute is null && handleIndex == 0 && !textures.Any( t => t.Name.EndsWith( "_col", StringComparison.OrdinalIgnoreCase ) ) )
				slot = Slots[0];
			if ( slot.Attribute is null || !bound.Add( slot.Attribute ) )
				continue;
			if ( LoadTexture( texture ) is { } loaded )
				material.Set( slot.Attribute, loaded );
		}
		if ( !bound.Contains( "g_tNormal" ) )
			material.Set( "g_tNormal", FlatNormal );
		foreach ( var (attribute, value) in new[] { ("g_tGloss", 0.3f), ("g_tSpecular", 0.04f), ("g_tEmissive", 0f) } )
			if ( !bound.Contains( attribute ) )
				material.Set( attribute, value == 0 ? Texture.Black : SolidTexture( value ) );
		foreach ( var attribute in new[] { "g_tColor", "g_tOcclusion", "g_tCavity", "g_tOpacity" } )
			if ( !bound.Contains( attribute ) )
				material.Set( attribute, Texture.White );
		ApplyRenderState( material, guid, bound.Contains( "g_tOpacity" ) );
		ApplyShaderFeatures( material, guid );
		return material;
	}

	private Material CreateWaterMaterial( ulong guid, string name, string surfaceProp, string resourceName,
		IReadOnlyList<(int HandleIndex, ulong Guid, string Name)> textures, HashSet<string> features, bool translucent, bool doubleSided )
	{
		var normalized = NormalizeName( name );
		// R2 water has its own translucent forward shader; the shared Source 1 water shader writes the opaque SSR normal target.
		var material = Material.Create( resourceName, "shaders/source1/r2_water.shader", anonymous: false );
		_waterMaterials[material.Name] = true;
		if ( features.Contains( "Vcola" ) )
			_vcolaWaterMaterials[material.Name] = true;
		// Borealis does not auto-populate runtime material flags from standalone shader attributes;
		// set them before Model.Builder bakes mesh/SceneObject render pass flags.
		material.Attributes.Set( "translucent", 1 );
		material.Attributes.Set( "bWantsFBCopyTexture", 1 );
		material.SetFeature( "F_TRANSLUCENT", 1 );
		material.SetFeature( "F_RENDER_BACKFACES", doubleSided ? 1 : 0 );
		// Base material defaults F_SOURCE_VERTEX_ALPHA=0; models with embedded VVC enable it on their vcol variant.
		material.SetFeature( "F_SOURCE_VERTEX_ALPHA", 0 );

		Texture tintTexture = null;
		Texture normal1 = null;
		Texture normal2 = null;
		foreach ( var (handleIndex, texture, textureName) in textures )
		{
			if ( tintTexture is null && (textureName.EndsWith( "_col", StringComparison.OrdinalIgnoreCase )
				|| (handleIndex == 0 && !textures.Any( t => t.Name.EndsWith( "_col", StringComparison.OrdinalIgnoreCase ) )
					&& !IsWaterAuxiliaryTexture( textureName ))) )
			{
				tintTexture = LoadTexture( texture );
			}
			else if ( IsWaterNormalTexture( textureName ) )
			{
				if ( normal1 is null )
					normal1 = LoadTexture( texture );
				else if ( normal2 is null )
					normal2 = LoadTexture( texture );
			}
		}

		material.Set( "g_tNormal", normal1 ?? FlatNormal );
		if ( normal1 is not null )
		{
			material.Set( "g_tNormal2", normal2 ?? normal1 );
			material.Set( "g_flSourceHasNormal2", 1f );
		}
		material.Set( "g_flSourceNormalReconstructZ", 1f );

		if ( tintTexture is not null )
		{
			material.Set( "g_tSourceTint", tintTexture );
			material.Set( "g_flSourceHasTint", 1f );
		}

		var constants = GetMaterialConstants( guid );
		float F( int offset ) => BinaryPrimitives.ReadSingleLittleEndian( constants.AsSpan( offset ) );

		var refractTint = Vector3.One;
		var alpha = 1f;
		var scroll1 = Vector2.Zero;
		var scroll2 = Vector2.Zero;
		if ( constants is not null )
		{
			var r = F( 96 );
			var g = F( 100 );
			var b = F( 104 );
			if ( r > 0f || g > 0f || b > 0f )
				refractTint = new Vector3( Math.Clamp( r, 0f, 1f ), Math.Clamp( g, 0f, 1f ), Math.Clamp( b, 0f, 1f ) );
			if ( translucent && F( 108 ) is > 0f and < 1f )
				alpha = Math.Clamp( F( 108 ), 0.35f, 1f );

			if ( features.Any( f => f.StartsWith( "Uv1", StringComparison.Ordinal ) ) )
			{
				var sx = F( 0 );
				var sy = F( 4 );
				var tx = F( 8 );
				var ty = F( 12 );
				if ( sx * sx + sy * sy > 1e-6f && tx * tx + ty * ty > 1e-6f )
				{
					material.Set( "g_vSourceNormalTransformU", new Vector3( sx, sy, 0 ) );
					material.Set( "g_vSourceNormalTransformV", new Vector3( tx, ty, 0 ) );
				}
			}
			if ( features.Any( f => f.StartsWith( "Uv1", StringComparison.Ordinal ) && f.Contains( 'a' ) ) )
				scroll1 = new Vector2( F( 16 ), F( 20 ) );
			if ( features.Any( f => f.StartsWith( "Uv2", StringComparison.Ordinal ) && f.Contains( 'a' ) ) )
				scroll2 = new Vector2( F( 40 ), F( 44 ) );
		}

		if ( !name.Contains( "frozen", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( scroll1 == Vector2.Zero && scroll2 == Vector2.Zero )
			{
				scroll1 = new Vector2( 0.02f, 0.01f );
				scroll2 = new Vector2( -0.015f, 0.02f );
			}
			else if ( scroll1 == Vector2.Zero )
				scroll1 = scroll2 * 0.5f;
			else if ( scroll2 == Vector2.Zero || scroll2 == scroll1 )
				scroll2 = new Vector2( scroll1.x * 0.7f - scroll1.y * 0.3f, scroll1.y * 0.7f + scroll1.x * 0.3f );
		}

		var isSlimeOrRed = string.Equals( surfaceProp, "slime", StringComparison.OrdinalIgnoreCase )
			|| normalized.Contains( "red_water", StringComparison.OrdinalIgnoreCase )
			|| normalized.Contains( "stream_red", StringComparison.OrdinalIgnoreCase );
		var isDirty = normalized.Contains( "dirty", StringComparison.OrdinalIgnoreCase )
			|| normalized.Contains( "waterpool", StringComparison.OrdinalIgnoreCase );
		var isFrozenOrCard = normalized.Contains( "frozen", StringComparison.OrdinalIgnoreCase )
			|| normalized.Contains( "puddle", StringComparison.OrdinalIgnoreCase )
			|| (normalized.Contains( "waterfall", StringComparison.OrdinalIgnoreCase ) && !normalized.Contains( "waterfall_stream", StringComparison.OrdinalIgnoreCase ));

		var absorption = isFrozenOrCard ? 0f : isSlimeOrRed ? 0.045f : isDirty ? 0.032f : 0.022f;
		var waterColor = isSlimeOrRed
			? new Vector3( 0.16f, 0.035f, 0.02f )
			: isDirty
				? new Vector3( 0.025f, 0.055f, 0.045f )
				: new Vector3( 0.025f, 0.068f, 0.075f );

		material.Set( "g_vSourceNormalLayerScroll", new Vector4( scroll1.x, scroll1.y, scroll2.x, scroll2.y ) );
		material.Set( "g_vSourceRefractTint", refractTint );
		material.Set( "g_vSourceFogColor", waterColor );
		material.Set( "g_flSourceWaterAbsorption", absorption );
		material.Set( "g_flSourceAlpha", alpha );
		material.Set( "g_flSourceRefractAmount", isFrozenOrCard ? 0.04f : 0.03f );
		material.Set( "g_flSourceSceneReflection", 1f );
		material.Set( "g_flSourceFresnel", 1f );
		material.Set( "g_flSourceReflectAmount", 0.92f );
		material.Set( "g_vSourceReflectTint", Vector3.One );
		return material;
	}

	/// <summary>
	/// What the material's shader set does with its CBufUberStatic (see r2_model.shader), going by the feature names Respawn
	/// builds shader set names from: Unlit, Adf (alpha distance fade), Aef (alpha edge fade), Emit, Opam (opacity multiply),
	/// Cut (alpha test) and Uv1... (a UV transform, "a" when its translation scrolls with time).
	/// </summary>
	private void ApplyShaderFeatures( Material material, ulong guid )
	{
		var name = GetShaderSetName( guid );
		var constants = GetMaterialConstants( guid );
		if ( name is null || constants is null )
			return;
		var features = Regex.Matches( name.Split( '_' )[0], "[A-Z][a-z0-9]*" ).Select( m => m.Value ).ToHashSet();
		float F( int offset ) => BinaryPrimitives.ReadSingleLittleEndian( constants.AsSpan( offset ) );
		material.Set( "g_vR2AlbedoTint", new Vector4( F( 96 ), F( 100 ), F( 104 ), F( 108 ) ) );
		if ( features.Contains( "Unlit" ) && features.Contains( "Adf" ) )
		{
			_effectCards[material.Name] = true;
			material.Set( "g_flR2Hidden", 1f );
		}
		if ( features.Contains( "Unlit" ) )
			material.Set( "g_flR2Unlit", 1f );
		if ( features.Contains( "Emit" ) )
			material.Set( "g_vR2EmissiveTint", new Vector4( F( 160 ), F( 164 ), F( 168 ), F( 128 ) > 0 ? 1 : 0 ) );
		if ( features.Contains( "Aef" ) )
			material.Set( "g_vR2AlphaEdgeFade", new Vector4( F( 116 ), F( 120 ), F( 124 ), 1 ) );
		if ( features.Contains( "Adf" ) )
			material.Set( "g_vR2AlphaDistanceFade", new Vector3( F( 144 ), F( 148 ), 1 ) );
		if ( features.Contains( "Opam" ) )
			material.Set( "g_flUseColorAlpha", 1f );
		if ( features.Contains( "Cut" ) && F( 152 ) is > 0 and <= 1 )
			material.Set( "g_flR2AlphaReference", F( 152 ) );
		if ( features.FirstOrDefault( f => f.StartsWith( "Uv1" ) ) is { } uv )
		{
			material.Set( "g_vR2UvRotScale", new Vector4( F( 0 ), F( 4 ), F( 8 ), F( 12 ) ) );
			material.Set( "g_vR2UvTranslate", new Vector3( F( 16 ), F( 20 ), uv.Contains( 'a' ) ? 1 : 0 ) );
		}
	}

	/// <summary>
	/// Blending, alpha testing and culling from the material's first D3D state (at 0x50): a blend word per render target
	/// (bit 1 enables it; bits 2-6 and 7-11 are the source and destination D3D11_BLEND values minus one), depth flags, raster flags.
	/// </summary>
	private void ApplyRenderState( Material material, ulong guid, bool hasOpacity )
	{
		var header = Extract( _assets[guid].Pak ).MaterialHeaders[guid];
		var state = header.AsSpan()[0x50..0x70];
		var blend = BinaryPrimitives.ReadUInt32LittleEndian( state );
		var rasterizer = BinaryPrimitives.ReadUInt16LittleEndian( state[0x16..] );
		// Bit 0x10 of the header's flags at 0xC0 marks alpha-tested materials (foliage, grilles, vista cards); their mask is the colour alpha
		// unless the material binds an _opa texture.
		var alphaTest = hasOpacity || (BinaryPrimitives.ReadUInt32LittleEndian( header.AsSpan()[0xC0..] ) & 0x10) != 0;
		const int One = 2;
		if ( (blend & 2) != 0 )
		{
			var additive = ((blend >> 7) & 31) + 1 == One;
			material.SetFeature( additive ? "F_ADDITIVE" : "F_TRANSLUCENT", 1 );
			if ( !hasOpacity )
				material.Set( "g_flUseColorAlpha", 1f );
		}
		else if ( alphaTest )
		{
			material.SetFeature( "F_ALPHA_TEST", 1 );
			if ( !hasOpacity )
				material.Set( "g_flUseColorAlpha", 1f );
		}
		if ( (rasterizer & 0b110) == 0b010 )
			material.SetFeature( "F_DOUBLE_SIDED", 1 );
		// Raster bit 0x10 is the decals' depth bias: set on every decal, poster and painted line, never on what they lie on.
		if ( (rasterizer & 0x10) != 0 )
			material.SetFeature( "F_R2_DECAL", 1 );
	}

	private static Texture flatNormal;
	private static Texture FlatNormal => flatNormal ??= Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 255, 255 } ).Finish();
	private static readonly ConcurrentDictionary<float, Texture> solids = new();
	private static Texture SolidTexture( float value ) => solids.GetOrAdd( value, v =>
	{
		var b = (byte)Math.Round( v * 255 );
		return Texture.Create( 1, 1 ).WithData( new byte[] { b, b, b, 255 } ).Finish();
	} );

	public Texture LoadTexture( ulong guid ) => _textures.GetOrAdd( guid, CreateTexture );

	private static (ImageFormat Format, int BlockBytes, int BlockSize) GetFormat( int format ) => format switch
	{
		0 or 1 => (ImageFormat.DXT1, 8, 4),
		2 or 3 => (ImageFormat.DXT3, 16, 4),
		4 or 5 => (ImageFormat.DXT5, 16, 4),
		6 or 7 => (ImageFormat.ATI1N, 8, 4),
		8 or 9 => (ImageFormat.ATI2N, 16, 4),
		10 or 11 => (ImageFormat.BC6H, 16, 4),
		12 or 13 => (ImageFormat.BC7, 16, 4),
		14 => (ImageFormat.RGBA32323232F, 16, 1),
		20 => (ImageFormat.RGBA16161616F, 8, 1),
		31 or 32 => (ImageFormat.RGBA8888, 4, 1),
		_ => (ImageFormat.None, 0, 0),
	};

	/// <summary>
	/// Texture v8: mips are stored smallest first. Permanent mips sit in the asset's CPU page; streamed (largest) mips
	/// in the starpak at the asset's stream offset. Each mip is padded to 16 bytes.
	/// </summary>
	private Texture CreateTexture( ulong guid )
	{
		if ( !_assets.TryGetValue( guid, out var entry ) )
			return null;
		var pak = Extract( entry.Pak );
		var asset = entry.Asset;
		if ( !pak.Textures.TryGetValue( guid, out var texture ) || TextureLayout.Read( texture.Header ) is not { } layout )
		{
			Log.Trace( $"RPak texture {guid:X16}: its format or layer count is not supported." );
			return null;
		}
		var (width, height, format) = (layout.Width, layout.Height, layout.Format);
		var (permanent, streamed, optional, total) = (layout.Permanent, layout.Streamed, layout.Optional, layout.Total);
		int SlicePitch( int mip ) => layout.SlicePitch( mip );
		static int Align( int value ) => (value + 15) & ~15;

		// Streamed mips are only usable when their starpak is present; otherwise start from the largest permanent mip.
		var first = 0;
		string starpak = null;
		if ( streamed + optional > 0 )
		{
			starpak = asset.StarpakIndex >= 0 && asset.StarpakIndex < pak.StarPaks.Length
				? $"{_gameDirectory}/{pak.StarPaks[asset.StarpakIndex]}" : null;
			if ( starpak is null || !_fileSystem.FileExists( starpak ) || optional > 0 )
			{
				first = streamed + optional;
				starpak = null;
			}
		}

		var size = 0;
		for ( var mip = first; mip < total; mip++ )
			size += SlicePitch( mip );
		var data = new byte[size];
		var written = 0;
		var permanentOffset = 0;
		long streamOffset = asset.StarpakDataOffset;
		using var stream = starpak is null ? null : _fileSystem.OpenRead( starpak );
		for ( var mip = total - 1; mip >= first; mip-- )
		{
			var pitch = SlicePitch( mip );
			var destination = data.AsSpan( written, pitch );
			if ( mip >= streamed + optional )
			{
				texture.Mips.AsSpan( permanentOffset, pitch ).CopyTo( destination );
				permanentOffset += Align( pitch );
			}
			else
			{
				stream.Position = streamOffset;
				stream.ReadExactly( destination );
				streamOffset += Align( pitch );
			}
			written += pitch;
		}

		return new Texture2DBuilder()
			.WithFormat( format )
			.WithSize( Math.Max( 1, width >> first ), Math.Max( 1, height >> first ) )
			.WithData( data )
			.WithMips( total - first )
			.WithStaticUsage()
			.Finish();
	}
}
