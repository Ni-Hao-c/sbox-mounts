using Sandbox.UI;

internal sealed class Titanfall2CockpitCrosshairPanel : Panel
{
	sealed class Instance( Titanfall2RuiState state, Action<Titanfall2RuiState> update )
	{
		internal readonly Titanfall2RuiState State = state;
		internal readonly Action<Titanfall2RuiState> Update = update;
		internal double Started = Time.NowDouble;
		internal int LastFrame;
	}

	Titanfall2Mount _mount;
	string _revision;
	int _frame;
	readonly Dictionary<string, Titanfall2TitanCrosshairData> _scripts = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<(string Source, string Ui, GameObject Target), Instance> _instances = new();
	readonly List<(string Source, string Ui, GameObject Target)> _expired = new();
	readonly HashSet<string> _warnings = new();
	readonly Queue<string> _prewarm = new();
	readonly Queue<Titanfall2CockpitAimLayer> _skillsToWarm = new();
	Titanfall2TitanKit.Chassis _chassis;
	readonly List<Titanfall2RuiState> _draw = new();
	internal IReadOnlyList<Titanfall2RuiState> ActiveStates => _draw;
	internal bool IsDrawingTracker( GameObject target )
	{
		const string ui = "ui/tone_tracker_hud";
		return _instances.TryGetValue( (ui, ui, target), out var instance ) && _draw.Contains( instance.State );
	}

	internal bool IsDrawing( string shortName )
	{
		foreach ( var state in _draw )
			if ( state.Asset.Name == shortName ) return true;
		return false;
	}

	internal void BeginFrame( string mountIdent, Titanfall2TitanKit.Chassis chassis )
	{
		_draw.Clear();
		_frame++;
		var mount = Sandbox.Mounting.Directory.Get( mountIdent ) as Titanfall2Mount;
		if ( mount?.IsMounted != true ) mount = null;
		if ( _mount == mount && _revision == mount?.ContentRevision && _chassis == chassis ) return;

		_mount = mount;
		_revision = mount?.ContentRevision;
		_scripts.Clear();
		_instances.Clear();
		_warnings.Clear();
		_prewarm.Clear();
		_skillsToWarm.Clear();
		_chassis = chassis;
		if ( mount is not null )
			foreach ( var layer in Titanfall2CockpitAimLayers.PrewarmLayers( chassis ) ) _skillsToWarm.Enqueue( layer );
	}

	internal void EndFrame( HashSet<GameObject> markedTargets )
	{
		_expired.Clear();
		foreach ( var (key, instance) in _instances )
		{
			if ( instance.LastFrame == _frame ) continue;
			// An occluded Tone marker stops drawing, but retains its mark transition history.
			if ( key.Target is not null && markedTargets.Contains( key.Target ) ) continue;
			_expired.Add( key );
		}
		foreach ( var key in _expired ) _instances.Remove( key );

		if ( _prewarm.Count == 0 && _skillsToWarm.TryDequeue( out var layer ) )
		{
			if ( layer.Ui is not null ) _prewarm.Enqueue( layer.Ui );
			else GetScript( layer.Script );
		}
		if ( !_prewarm.TryPeek( out var name ) ) return;
		var status = _mount.RequestHudRui( name, out _, out var error );
		if ( status == Titanfall2HudRuiStatus.Loading ) return;
		_prewarm.Dequeue();
		if ( status == Titanfall2HudRuiStatus.Missing ) Warn( $"{name}: {error}" );
	}

	Titanfall2TitanCrosshairData GetScript( string script )
	{
		if ( script is not null && _scripts.TryGetValue( script, out var cached ) ) return cached;
		if ( !Titanfall2WeaponData.SupportsTitanCrosshair( script ) )
		{
			Warn( $"No mounted Titan crosshair script: {script ?? "(unset)"}" );
			return null;
		}
		Titanfall2TitanCrosshairData data = null;
		try { data = _mount.ReadTitanCrosshair( script ); }
		catch ( System.IO.InvalidDataException ex ) { Warn( ex.Message ); }
		_scripts.Add( script, data );
		if ( data is not null )
			foreach ( var ui in data.Entries.Values.Select( entry => entry.Ui ).Distinct() ) _prewarm.Enqueue( ui );
		return data;
	}

	internal bool Prepare( in Titanfall2CockpitAimLayer layer, in Titanfall2CockpitAimFrame frame )
	{
		if ( _mount is null ) return Warn( "Mount unavailable" );
		if ( layer.Ui is not null ) return TryPrepare( layer, layer.Ui, null, frame );
		var data = GetScript( layer.Script );
		if ( data is null ) return false;

		var entries = data.SelectActive( layer.LongRange, layer.PowerShot, layer.ToneBurst );
		var drawn = false;
		foreach ( var entry in entries ) drawn |= TryPrepare( layer, entry.Ui, entry, frame );
		return entries.Count == 0 || drawn;
	}

	bool TryPrepare( in Titanfall2CockpitAimLayer layer, string ui, Titanfall2TitanCrosshairEntry entry, in Titanfall2CockpitAimFrame frame )
	{
		var status = _mount.RequestHudRui( ui, out var asset, out var error );
		if ( status == Titanfall2HudRuiStatus.Loading ) return false;
		if ( status != Titanfall2HudRuiStatus.Ready ) return Warn( $"{ui}: {error}" );

		var key = (layer.Script ?? layer.Ui, ui, layer.Target);
		if ( !_instances.TryGetValue( key, out var instance ) )
		{
			var update = Titanfall2RuiCode.Find( asset.Name );
			if ( update is null ) return Warn( $"{ui}: no update function" );
			_instances[key] = instance = new( new( asset, _mount ), update );
			if ( asset.Name == "tone_tracker_hud" ) Titanfall2RuiCode.BeginToneTracker( instance.State );
		}
		instance.LastFrame = _frame;
		var state = instance.State;
		state.Time = (float)(Time.NowDouble - instance.Started);
		if ( !Titanfall2CockpitAimBindings.TryBind( state, entry, layer, frame, out var reason ) ) return Warn( $"{ui}: {reason}" );
		instance.Update( state );
		// The retail Tone update requests no draw behind the camera; previously computed jobs remain in its data block.
		if ( layer.Target is not null && asset.Args.TryGetValue( "isVisible", out var visible ) && !state.B( visible.Offset ) ) return true;
		if ( !Titanfall2RuiRenderer.TryCheckArtwork( state, out var missing ) ) return Warn( $"{ui}: {missing}" );
		_draw.Add( state );
		return true;
	}

	bool Warn( string reason )
	{
		if ( _warnings.Add( reason ) ) Titanfall2Log.Warning( $"[Titanfall2] Cockpit crosshair fallback: {reason}" );
		return false;
	}

	public override void OnDraw( Painter painter )
	{
		var size = Box.Rect.Size;
		foreach ( var state in _draw )
		{
			var canvas = state.Asset.Size;
			var scaled = canvas * (size.y / canvas.y);
			Titanfall2RuiRenderer.Draw( painter, state, new Rect( (size - scaled) * 0.5f, scaled ) );
		}
	}
}
