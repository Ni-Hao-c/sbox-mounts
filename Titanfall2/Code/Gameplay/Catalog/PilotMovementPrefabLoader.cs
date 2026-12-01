internal sealed class Titanfall2PilotHoverPrefabLoader( string worldModel ) : ResourceLoader<Titanfall2Mount>
{
	PrefabFile _prefab;
	protected override object Load()
	{
		var visualPath = $"mount://{Host.Ident}/{worldModel}.visual.vmdl";
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", "Pilot Hover Kit" ).WithMetadata( "PreviewModel", visualPath );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "Pilot Hover Kit" );
			root.Tags.Add( "item" ); root.Tags.Add( "equipment" );
			var item = root.AddComponent<Titanfall2PilotHoverItem>();
			item.WorldModelPath = visualPath;
			item.Visual = new GameObject( root, true, "Hover Kit Visual" ).AddComponent<ModelRenderer>();
			var hull = root.AddComponent<BoxCollider>();
			hull.Scale = new Vector3( 16f, 16f, 16f ); hull.Center = Vector3.Up * 8f;
			root.AddComponent<Rigidbody>();
		}
		return _prefab = builder.Create();
	}
	protected override void Shutdown() { PrefabBuilder.Destroy( _prefab ); _prefab = null; }
}

internal sealed class Titanfall2PilotWallhangPrefabLoader( string worldModel ) : ResourceLoader<Titanfall2Mount>
{
	PrefabFile _prefab;
	protected override object Load()
	{
		var visualPath = $"mount://{Host.Ident}/{worldModel}.visual.vmdl";
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", "Pilot Wallhang Kit" ).WithMetadata( "PreviewModel", visualPath );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "Pilot Wallhang Kit" );
			root.Tags.Add( "item" ); root.Tags.Add( "equipment" );
			var item = root.AddComponent<Titanfall2PilotWallhangItem>();
			item.WorldModelPath = visualPath;
			item.Visual = new GameObject( root, true, "Wallhang Kit Visual" ).AddComponent<ModelRenderer>();
			var hull = root.AddComponent<BoxCollider>();
			hull.Scale = new Vector3( 16f, 16f, 16f ); hull.Center = Vector3.Up * 8f;
			root.AddComponent<Rigidbody>();
		}
		return _prefab = builder.Create();
	}
	protected override void Shutdown() { PrefabBuilder.Destroy( _prefab ); _prefab = null; }
}

internal sealed class Titanfall2PilotZiplinePrefabLoader : ResourceLoader<Titanfall2Mount>
{
	PrefabFile _prefab;
	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", "Pilot Zipline" );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "Pilot Zipline" );
			root.Tags.Add( "zipline" );
			root.AddComponent<Titanfall2PilotZipline>();
		}
		return _prefab = builder.Create();
	}
	protected override void Shutdown() { PrefabBuilder.Destroy( _prefab ); _prefab = null; }
}
