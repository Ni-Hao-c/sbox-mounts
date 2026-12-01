public partial class Titanfall2Mount
{
	// Background material/model prefetch workers read these while Mount/Shutdown may
	// populate or clear them, so they use ConcurrentDictionary.
	readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, string> _texturePaths = new();
	readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, string> _shaderSetNames = new();
	readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, MountedAssetSource> _shaderSetSources = new();
	readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, MountedAssetSource> _shaderSources = new();
	readonly Dictionary<ulong, DxbcShaderReflection> _shaderReflections = new();
	readonly Dictionary<ulong, string> _shaderReflectionErrors = new();
	readonly Dictionary<string, string> _materialPaths = new( StringComparer.OrdinalIgnoreCase );
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, MountedAssetSource> _materialSources = new( StringComparer.OrdinalIgnoreCase );
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, ITitanfall2AssetSource> _legacyMaterialSources = new( StringComparer.OrdinalIgnoreCase );
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, ITitanfall2AssetSource> _legacyTextureSources = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Titanfall2VmtDefinition> _legacyMaterialDefinitions = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string> _legacyMaterialErrors = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string> _legacyAnimatedTexturePaths = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Titanfall2MaterialMetadata> _materialMetadata = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Titanfall2MaterialDescriptor> _materialDescriptors = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<ulong, List<Titanfall2MaterialTextureReference>> _textureGuidDependencies = new();
	readonly Dictionary<string, List<Titanfall2MaterialTextureReference>> _texturePathDependencies = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Texture[]> _legacyParticleTextureFrames = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, float> _legacyParticleSheetFrameRates = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Sprite> _legacyParticleSprites = new( StringComparer.OrdinalIgnoreCase );
	readonly object _materialMetadataLock = new();
	readonly object _materialDescriptorLock = new();
	readonly object _legacyParticleSpriteLock = new();
	readonly object _shaderReflectionLock = new();

	void ClearMaterialTables()
	{
		_texturePaths.Clear();
		_shaderSetNames.Clear();
		_shaderSetSources.Clear();
		_shaderSources.Clear();
		_materialPaths.Clear();
		_materialSources.Clear();
		_legacyMaterialSources.Clear();
		_legacyTextureSources.Clear();
		_legacyAnimatedTexturePaths.Clear();
		lock ( _materialMetadataLock )
		{
			// Background material loads write these under the same lock.
			_legacyMaterialDefinitions.Clear();
			_legacyMaterialErrors.Clear();
			_materialMetadata.Clear();
		}
		lock ( _shaderReflectionLock )
		{
			_shaderReflections.Clear();
			_shaderReflectionErrors.Clear();
		}
		lock ( _materialDescriptorLock )
		{
			_materialDescriptors.Clear();
			_textureGuidDependencies.Clear();
			_texturePathDependencies.Clear();
		}
	}

	(int Sheets, int Textures) ReleaseLegacyParticleCaches()
	{
		lock ( _legacyParticleSpriteLock )
		{
			var sheets = _legacyParticleTextureFrames.Count;
			var textures = _legacyParticleTextureFrames.Values.Sum( static frames => frames?.Length ?? 0 );
			// Live sprites can outlast a mount refresh. Drop our references rather
			// than invalidating textures still referenced by those scene instances.
			// Their resource wrappers release native handles after the last user dies.
			_legacyParticleTextureFrames.Clear();
			_legacyParticleSheetFrameRates.Clear();
			_legacyParticleSprites.Clear();
			return (sheets, textures);
		}
	}

	internal bool TryGetTexturePath( ulong guid, out string path ) => _texturePaths.TryGetValue( guid, out path );
	internal bool TryGetShaderSetName( ulong guid, out string name ) => _shaderSetNames.TryGetValue( guid, out name );
	internal bool TryGetMaterialPath( string name, out string path ) => _materialPaths.TryGetValue( name, out path );
	internal bool TryGetLegacyAnimatedTexturePath( string name, out string path ) =>
		_legacyAnimatedTexturePaths.TryGetValue( Titanfall2LegacyPath.NormalizeTextureName( name ), out path );

	internal void RegisterMaterialDescriptor( Titanfall2MaterialDescriptor descriptor, bool persist = true )
	{
		if ( descriptor is null || string.IsNullOrWhiteSpace( descriptor.Name ) ) return;
		lock ( _materialDescriptorLock )
		{
			if ( !_materialDescriptors.TryAdd( descriptor.Name, descriptor ) ) return;
			foreach ( var binding in descriptor.TextureBindings )
			{
				var reference = new Titanfall2MaterialTextureReference(
					descriptor.Name, binding.Semantic, binding.ShaderRegister, binding.ShaderResourceName );
				if ( binding.TextureGuid != 0 ) AddDependency( _textureGuidDependencies, binding.TextureGuid, reference );
				if ( !string.IsNullOrWhiteSpace( binding.TexturePath ) )
					AddDependency( _texturePathDependencies, binding.TexturePath, reference );
			}
		}
		if ( persist && descriptor.SourceKind == Titanfall2MaterialSourceKind.Rpak ) WriteMaterialCache( descriptor );
	}

	internal bool TryGetMaterialDescriptor( string name, out Titanfall2MaterialDescriptor descriptor )
	{
		lock ( _materialDescriptorLock ) return _materialDescriptors.TryGetValue( name, out descriptor );
	}

	internal bool TryGetOrCreateLegacyMaterialDescriptor( string name, out Titanfall2MaterialDescriptor descriptor, out string error )
	{
		if ( TryGetMaterialDescriptor( name, out descriptor ) )
		{
			error = null;
			return true;
		}
		if ( !TryGetLegacyMaterialDefinition( name, out var definition, out error ) ) return false;
		descriptor = Titanfall2MaterialDescriptor.FromVmt( name, definition );
		RegisterMaterialDescriptor( descriptor );
		return true;
	}

	internal bool TryGetTextureDependents( ulong guid, out IReadOnlyList<Titanfall2MaterialTextureReference> references )
	{
		lock ( _materialDescriptorLock )
		{
			if ( _textureGuidDependencies.TryGetValue( guid, out var found ) )
			{
				// Copy under the lock: background material loads can still append to the list.
				references = found.ToArray();
				return true;
			}
		}
		references = Array.Empty<Titanfall2MaterialTextureReference>();
		return false;
	}

	static void AddDependency<TKey>( Dictionary<TKey, List<Titanfall2MaterialTextureReference>> dependencies,
		TKey key, Titanfall2MaterialTextureReference reference )
	{
		if ( !dependencies.TryGetValue( key, out var references ) ) dependencies.Add( key, references = [] );
		if ( !references.Contains( reference ) ) references.Add( reference );
	}

	internal (int Materials, int TextureGuids, int TexturePaths, int References, int Reflected, int Unknown) GetMaterialDependencyStatistics()
	{
		lock ( _materialDescriptorLock )
		{
			var bindings = _materialDescriptors.Values.SelectMany( descriptor => descriptor.TextureBindings ).ToArray();
			return (
				_materialDescriptors.Count,
				_textureGuidDependencies.Count,
				_texturePathDependencies.Count,
				bindings.Length,
				bindings.Count( binding => binding.Reflected ),
				bindings.Count( binding => binding.Semantic == Titanfall2TextureSemantic.Unknown ));
		}
	}

	/// <summary>
	/// Builds a sprite for a legacy particle texture. For VTF particle sheets,
	/// <paramref name="sequence"/> selects the sheet sequence; a one-frame sequence
	/// becomes a static sprite cropped to that frame.
	/// </summary>
	internal bool TryGetLegacyParticleSprite( string textureName, float frameRate, out Sprite sprite, out string error, int sequence = 0 )
	{
		sprite = null;
		error = null;
		var normalized = Titanfall2LegacyPath.NormalizeTextureName( textureName );
		if ( string.IsNullOrWhiteSpace( normalized ) )
		{
			error = "Particle texture name is empty.";
			return false;
		}

		frameRate = Math.Clamp( frameRate > 0f ? frameRate : 1f, 0.1f, 120f );
		var spriteKey = $"{normalized}|{MathF.Round( frameRate * 100f )}|{sequence}";
		var sheetKey = $"{normalized}#{sequence}";
		lock ( _legacyParticleSpriteLock )
		{
			if ( _legacyParticleSprites.TryGetValue( spriteKey, out sprite ) ) return true;
			if ( _legacyTextureSources.TryGetValue( normalized, out var source ) )
			{
				if ( source.TryReadAllBytes( out var bytes, out var readError ) )
				{
					if ( !_legacyParticleTextureFrames.TryGetValue( normalized, out var frames )
						&& !_legacyParticleTextureFrames.TryGetValue( sheetKey, out frames ) )
					{
						if ( VtfTextureDecoder.GetFrameCount( bytes ) > 1 )
						{
							if ( !VtfTextureDecoder.TryCreateFrames( bytes, out frames, out error ) ) return false;
							if ( frames.Length > 1 ) _legacyParticleTextureFrames.Add( normalized, frames );
						}
						else if ( VtfTextureDecoder.TryCreateSheetFrames( bytes, sequence, out frames, out var sheetFrameRate, out _ ) )
						{
							_legacyParticleSheetFrameRates[sheetKey] = sheetFrameRate;
							_legacyParticleTextureFrames.Add( sheetKey, frames );
						}
						else if ( VtfTextureDecoder.TryCreate( bytes, false, out var singleFrame, out error ) )
						{
							// A legacy particle's static VTF carries its alpha mask too. Falling
							// through to the same-named RPAK resource can bind an opaque variant
							// (dirt_grit), drawing square cards instead of masked debris.
							frames = [singleFrame];
							_legacyParticleTextureFrames.Add( normalized, frames );
						}
					}
					if ( frames is { Length: > 0 } )
					{
						var effectiveRate = _legacyParticleSheetFrameRates.TryGetValue( sheetKey, out var sheetRate )
							? Math.Clamp( sheetRate * frameRate, 0.1f, 120f )
							: frameRate;
						sprite = frames.Length > 1 ? Sprite.FromTextures( frames, effectiveRate ) : Sprite.FromTexture( frames[0] );
						_legacyParticleSprites.Add( spriteKey, sprite );
						return true;
					}
				}
				else error = readError;
			}

			var texture = Texture.Load( $"mount://{Ident}/{normalized}.vtex", false );
			if ( texture is null || texture.IsError || !texture.IsValid )
			{
				error ??= $"Particle texture '{normalized}' could not be loaded.";
				return false;
			}
			sprite = Sprite.FromTexture( texture );
			_legacyParticleSprites.Add( spriteKey, sprite );
			return true;
		}
	}

	internal bool TryGetLegacyMaterialDefinition( string name, out Titanfall2VmtDefinition definition, out string error )
	{
		definition = null;
		error = null;
		if ( string.IsNullOrWhiteSpace( name ) )
		{
			error = "Material name is empty.";
			return false;
		}
		lock ( _materialMetadataLock )
		{
			if ( _legacyMaterialDefinitions.TryGetValue( name, out definition ) ) return true;
			if ( _legacyMaterialErrors.TryGetValue( name, out error ) ) return false;
		}
		if ( !_legacyMaterialSources.TryGetValue( name, out var source ) )
		{
			error = $"Legacy material source is not registered: {name}";
			return false;
		}
		if ( !source.TryReadAllBytes( out var bytes, out error )
			|| !Titanfall2VmtReader.TryRead( bytes, out definition, out error ) )
		{
			lock ( _materialMetadataLock ) _legacyMaterialErrors.TryAdd( name, error ?? "Unable to read VMT." );
			return false;
		}
		lock ( _materialMetadataLock ) _legacyMaterialDefinitions.TryAdd( name, definition );
		return true;
	}

	internal bool TryReadMaterialParameters( RpakArchive materialArchive, RpakAsset materialAsset, ulong shaderSetGuid,
		string shaderSetName, out Titanfall2MaterialParameters parameters, out string error )
	{
		parameters = default;
		if ( !materialArchive.TryReadCpuData( materialAsset, out var cpuData, out error ) ) return false;
		if ( cpuData.Length == 0 )
		{
			error = "Material has no CPU constant data.";
			return false;
		}
		if ( !TryGetShaderReflection( shaderSetGuid, out var reflection, out error ) ) return false;
		if ( !reflection.TryGetConstantBuffer( "CBufUberStatic", out var layout ) )
		{
			error = "DXBC constant buffer 'CBufUberStatic' was not found.";
			return false;
		}
		parameters = Titanfall2MaterialParameters.Read( layout, cpuData, shaderSetName );
		return true;
	}

	internal bool TryGetShaderReflection( ulong shaderSetGuid, out DxbcShaderReflection reflection, out string error )
	{
		lock ( _shaderReflectionLock )
		{
			if ( _shaderReflections.TryGetValue( shaderSetGuid, out reflection ) )
			{
				error = null;
				return true;
			}
			if ( _shaderReflectionErrors.TryGetValue( shaderSetGuid, out error ) ) return false;
		}

		reflection = null;
		error = null;
		if ( shaderSetGuid == 0 || !_shaderSetSources.TryGetValue( shaderSetGuid, out var shaderSetSource ) )
		{
			error = $"Shader set GUID 0x{shaderSetGuid:X16} is not registered.";
			CacheShaderReflectionError( shaderSetGuid, error );
			return false;
		}
		if ( shaderSetSource.Asset.Version != 8
			|| !shaderSetSource.Archive.TryReadAsset( shaderSetSource.Asset, out var shaderSetData, out error )
			|| shaderSetData.Header.Length < 88 )
		{
			error ??= $"Shader set '{shaderSetSource.Asset.Name}' has an unsupported or truncated v{shaderSetSource.Asset.Version} header.";
			CacheShaderReflectionError( shaderSetGuid, error );
			return false;
		}

		var pixelShaderGuid = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian( shaderSetData.Header.AsSpan( 0x50, 8 ) );
		if ( pixelShaderGuid == 0 || !_shaderSources.TryGetValue( pixelShaderGuid, out var shaderSource ) )
		{
			error = $"Pixel shader GUID 0x{pixelShaderGuid:X16} for '{shaderSetSource.Asset.Name}' is not registered.";
			CacheShaderReflectionError( shaderSetGuid, error );
			return false;
		}
		if ( !shaderSource.Archive.TryReadCpuData( shaderSource.Asset, out var dxbc, out error )
			|| !DxbcShaderReflection.TryParse( dxbc, out reflection, out error ) )
		{
			CacheShaderReflectionError( shaderSetGuid, error );
			return false;
		}

		lock ( _shaderReflectionLock ) _shaderReflections.TryAdd( shaderSetGuid, reflection );
		return true;
	}

	void CacheShaderReflectionError( ulong shaderSetGuid, string error )
	{
		lock ( _shaderReflectionLock ) _shaderReflectionErrors.TryAdd( shaderSetGuid, error ?? "Unable to reflect shader resources." );
	}

	internal bool TryGetMaterialMetadata( string name, out Titanfall2MaterialMetadata metadata )
	{
		metadata = default;
		if ( string.IsNullOrWhiteSpace( name ) ) return false;
		lock ( _materialMetadataLock )
		{
			if ( _materialMetadata.TryGetValue( name, out metadata ) ) return true;
		}
		if ( TryGetCachedMaterialDescriptor( name, out var cached ) )
		{
			metadata = cached.Metadata;
			lock ( _materialMetadataLock ) _materialMetadata.TryAdd( name, metadata );
			return true;
		}
		if ( !_materialSources.TryGetValue( name, out var source ) )
		{
			if ( !TryGetLegacyMaterialDefinition( name, out var legacyDefinition, out _ ) ) return false;
			metadata = legacyDefinition.GetMetadata( name );
			lock ( _materialMetadataLock ) _materialMetadata.TryAdd( name, metadata );
			return true;
		}
		if ( source.Asset.Version != 12
			|| !source.Archive.TryReadAsset( source.Asset, out var data, out _ ) ) return false;

		var shaderSetGuid = MaterialLoader.GetShaderSetGuid( data.Header );
		TryGetShaderSetName( shaderSetGuid, out var shaderSetName );
		metadata = MaterialLoader.ReadMetadata( data.Header, source.Asset.Name, shaderSetName );
		lock ( _materialMetadataLock ) _materialMetadata.TryAdd( name, metadata );
		return true;
	}
}
