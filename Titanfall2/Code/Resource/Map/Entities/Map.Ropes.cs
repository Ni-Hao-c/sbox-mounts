using Titanfall2;

partial class MapLoader
{
	internal readonly record struct ZiplineEndpoints( string Name, Vector3 Start, Vector3 End, float AutoDetachDistance );

	internal static ZiplineEndpoints[] ReadZiplineEndpoints( IEnumerable<Dictionary<string, string>> source )
	{
		// Export only authored zipline ropes with known static endpoints. Ordinary decorative
		// cables and unresolved moving parents must never become guessed gameplay connections.
		var entities = source.Select( values => new Dictionary<string, string>( values, StringComparer.OrdinalIgnoreCase ) ).ToArray();
		var names = entities.Where( values => values.TryGetValue( "targetname", out var name ) && !string.IsNullOrWhiteSpace( name ) )
			.GroupBy( values => values["targetname"], StringComparer.OrdinalIgnoreCase )
			.ToDictionary( group => group.Key, group => group.Last(), StringComparer.OrdinalIgnoreCase );
		var links = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var result = new List<ZiplineEndpoints>();
		foreach ( var values in entities )
		{
			if ( !values.TryGetValue( "classname", out var classname ) || !(classname.Equals( "move_rope", StringComparison.OrdinalIgnoreCase )
				|| classname.Equals( "keyframe_rope", StringComparison.OrdinalIgnoreCase )) ) continue;
			if ( !values.TryGetValue( "Zipline", out var enabled ) || enabled != "1"
				|| !values.TryGetValue( "NextKey", out var next ) || !names.TryGetValue( next, out var target ) ) continue;
			if ( HasParent( values ) || HasParent( target ) || !TryOrigin( values, out var start ) || !TryOrigin( target, out var end )
				|| start.Distance( end ) < 1f ) continue;
			var name = values.GetValueOrDefault( "targetname", $"{start}" );
			if ( !links.Add( name + "->" + next ) ) continue;
			var detach = values.TryGetValue( "ZiplineAutoDetachDistance", out var raw ) && TryParseFloat( raw, out var parsed )
				? Math.Clamp( parsed, 0f, 1000f ) : 150f;
			result.Add( new( name, start, end, detach ) );
		}
		return result.ToArray();

		static bool HasParent( Dictionary<string, string> entity ) =>
			entity.TryGetValue( "parentname", out var parent ) && !string.IsNullOrWhiteSpace( parent );
		static bool TryOrigin( Dictionary<string, string> entity, out Vector3 position )
		{
			position = default;
			return entity.TryGetValue( "origin", out var origin ) && TryParseVector3( origin, out position );
		}
	}

	void CreateMapZiplines( GameObject world, Titanfall2BspReader.ParsedBsp parsed )
	{
		var source = parsed.Entities.Concat( ReadEntities( _scriptEntitySource ) ).Concat( ReadEntities( _spawnEntitySource ) )
			.Concat( ReadEntities( _environmentEntitySource ) );
		var ropes = ReadZiplineEndpoints( source );
		foreach ( var rope in ropes )
		{
			var go = new GameObject( world, true, "zipline_" + rope.Name ) { WorldPosition = rope.Start };
			var descriptor = go.AddComponent<Titanfall2MapRope>();
			descriptor.MountIdent = Host.Ident;
			descriptor.SourceName = rope.Name;
			descriptor.End = rope.End - rope.Start;
			descriptor.AutoDetachDistance = rope.AutoDetachDistance;
		}
		if ( ropes.Length > 0 ) Log.Info( $"Titanfall 2 authored zipline links: {Path} ({ropes.Length} static links)." );
	}
}
