using System.Runtime.CompilerServices;

/// <summary>
/// Per-scene O(1) active-component index maintained via OnEnabled/OnDisabled/OnDestroy.
/// Replaces hot-path Scene.GetAllComponents&lt;T&gt;() scans while letting GC reclaim closed scenes automatically.
/// </summary>
internal static class Titanfall2SceneRegistry<T> where T : Component
{
	static readonly ConditionalWeakTable<Scene, HashSet<T>> _scenes = new();

	internal static void Register( T component )
	{
		if ( !component.IsValid() || component.Scene is not { } scene ) return;
		var set = _scenes.GetOrCreateValue( scene );
		lock ( set ) set.Add( component );
	}

	internal static void Unregister( T component )
	{
		if ( component is null || component.Scene is not { } scene ) return;
		if ( !_scenes.TryGetValue( scene, out var set ) ) return;
		lock ( set ) set.Remove( component );
	}

	/// <summary>Returns a point-in-time snapshot of valid active components in <paramref name="scene"/>.</summary>
	internal static T[] Snapshot( Scene scene )
	{
		if ( scene is null || !_scenes.TryGetValue( scene, out var set ) ) return [];
		lock ( set )
		{
			if ( set.Count == 0 ) return [];
			var result = new List<T>( set.Count );
			set.RemoveWhere( static item => !item.IsValid() );
			foreach ( var item in set ) result.Add( item );
			return result.ToArray();
		}
	}

	/// <summary>
	/// Visits every valid active component in <paramref name="scene"/> without allocating an array.
	/// Callers that may enable/disable/destroy components of type <typeparamref name="T"/> during iteration
	/// should use <see cref="Snapshot(Scene)"/> instead.
	/// </summary>
	internal static void ForEach( Scene scene, Action<T> visit )
	{
		if ( scene is null || visit is null || !_scenes.TryGetValue( scene, out var set ) ) return;
		lock ( set )
		{
			if ( set.Count == 0 ) return;
			foreach ( var item in set )
				if ( item.IsValid() ) visit( item );
		}
	}

	internal static int Count( Scene scene )
	{
		if ( scene is null || !_scenes.TryGetValue( scene, out var set ) ) return 0;
		lock ( set ) return set.Count;
	}
}
