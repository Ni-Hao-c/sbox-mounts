using Sandbox.Rendering;

[Hide]
public sealed class Titanfall2RoninPhasePresentation : Component
{
	internal const string LookupSource = "materials/correction/mp_ability_shifter.raw";
	const float OutroSeconds = 0.3f;
	Titanfall2Npc _actor;
	bool _phased;
	bool _firstPerson;
	bool _outroPlayed;
	GameObject _audio;
	GameObject _screen;
	GameObject _entry;
	CameraComponent _camera;
	readonly string _viewTag = "tf2-phase-" + Guid.NewGuid().ToString( "N" )[..16];
	readonly HashSet<CameraComponent> _excluded = [];
	Texture _lookup;
	Material _material;
	CommandList _commands;
	string _lookupPath;
	int _loadGeneration;
	bool _loading;
	bool _loadFailed;

	internal bool HasLookup => _commands is not null;
	internal bool HasScreen => _screen.IsValid();

	internal void SetPhaseActive( Titanfall2Npc actor, bool active )
	{
		_actor = actor;
		UpdateLookup();
		var firstPerson = LocalCamera().IsValid();
		if ( _phased == active && (!active || firstPerson == _firstPerson) ) return;
		var starting = active && !_phased;
		if ( _phased && !active ) PlaySound( "Pilot_PhaseShift_End" );
		StopLoop();
		_phased = active;
		_firstPerson = firstPerson;
		if ( !active ) { ClearScreen(); return; }
		if ( starting )
		{
			_outroPlayed = false;
			PlaySound( "Pilot_PhaseShift_Activate" );
			if ( !Titanfall2SoundEventEmitter.OneShot( Scene, actor.MountIdent, "Stryder.Dash", WorldPosition, firstPerson: firstPerson ) )
				Titanfall2Log.Warning( "Ronin Phase Dash impulse sound unavailable: 'Stryder.Dash'." );
		}
		_audio = new GameObject( GameObject, false, "TF2 Ronin phase loop" );
		_audio.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var loopName = _firstPerson ? "Pilot_PhaseShift_Loop_1P" : "Pilot_PhaseShift_Loop_3P";
		if ( !_audio.AddComponent<Titanfall2SoundEventEmitter>().Play( actor.MountIdent, loopName, _firstPerson, WorldPosition, sustain: true ) )
		{
			Titanfall2Log.Warning( $"Ronin phase loop unavailable: '{loopName}'." );
			StopLoop();
			return;
		}
		_audio.Enabled = true;
	}

	CameraComponent LocalCamera()
	{
		var pilot = _actor?.Seat?.LocalPilot;
		if ( pilot is not { IsValid: true, ThirdPerson: false, UseCameraControls: true } || _actor.IsInTermination ) return null;
		var camera = Scene?.Camera;
		return camera is { IsValid: true, Active: true } && !camera.RenderExcludeTags.Has( "firstperson" ) ? camera : null;
	}

	protected override void OnPreRender()
	{
		if ( !_phased || _actor is not { IsValid: true, Active: true, Dead: false } )
		{
			StopLoop();
			ClearScreen();
			return;
		}
		var kit = _actor.GetComponent<Titanfall2TitanKit>();
		if ( !_outroPlayed && kit is { PhaseRemaining: > 0 and <= OutroSeconds } )
		{
			_outroPlayed = true;
			PlaySound( "Pilot_PhaseShift_WarningToEnd" );
		}
		var camera = LocalCamera();
		if ( !camera.IsValid() ) { ClearScreen(); return; }
		if ( _camera != camera )
		{
			ClearScreen();
			_camera = camera;
			_screen = SpawnScreen( "P_phase_shift_screen" );
			_entry = SpawnScreen( "P_phase_shift_screen_start" );
		}
		var view = new Transform( camera.View.Position, camera.View.Rotation );
		PlaceScreen( _screen, view );
		PlaceScreen( _entry, view );
		foreach ( var other in Scene.GetAllComponents<CameraComponent>() )
		{
			if ( other == camera || !other.IsValid() || other.RenderExcludeTags.Has( _viewTag ) ) continue;
			other.RenderExcludeTags.Add( _viewTag );
			_excluded.Add( other );
		}
		UpdateLookup();
	}

	void PlaceScreen( GameObject effect, Transform view )
	{
		if ( !effect.IsValid() ) return;
		effect.WorldTransform = view;
		// Lazy PCF preparation can add children after the first camera frame.
		foreach ( var child in effect.GetAllObjects( false ) ) child.Tags.Add( "firstperson", _viewTag );
		foreach ( var renderer in effect.GetComponentsInChildren<ParticleSpriteRenderer>( true ) )
		{
			renderer.RenderOptions.Game = false;
			renderer.RenderOptions.Overlay = true;
			renderer.CameraFadeNear = renderer.CameraFadeFar = renderer.DepthFeather = 0;
		}
		foreach ( var renderer in effect.GetComponentsInChildren<ParticleModelRenderer>( true ) )
		{
			renderer.RenderOptions.Game = false;
			renderer.RenderOptions.Overlay = true;
		}
		foreach ( var renderer in effect.GetComponentsInChildren<Titanfall2ParticleRefractionRenderer>( true ) )
		{
			renderer.RenderOptions.Game = false;
			renderer.RenderOptions.Overlay = true;
		}
	}

	GameObject SpawnScreen( string effect )
	{
		var go = new GameObject( Scene, false, effect );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.Tags.Add( "firstperson", _viewTag );
		go.WorldTransform = _camera.WorldTransform;
		var particle = go.AddComponent<Titanfall2PlasmaFlight>();
		particle.MountIdent = _actor.MountIdent;
		particle.EffectName = effect;
		go.Enabled = true;
		return go;
	}

	void UpdateLookup()
	{
		var path = $"mount://{_actor.MountIdent}/{LookupSource}.vtex";
		if ( path != _lookupPath )
		{
			DetachLookup();
			_lookupPath = path;
			_lookup = null;
			_loadGeneration++;
			_loading = false;
			_loadFailed = false;
		}
		if ( _lookup is not { IsValid: true, IsError: false, Width: 32, Height: 32, Depth: 32 } )
		{
			if ( !_loading && !_loadFailed ) _ = LoadLookup( path, ++_loadGeneration );
			return;
		}
		if ( !_camera.IsValid() || !_phased || _commands is not null ) return;
		_material ??= Material.FromShader( "shaders/titanfall2_color_correction.shader" );
		_commands = new CommandList( "TF2 Ronin Phase Lookup" );
		_commands.Attributes.GrabFrameTexture( "ColorBuffer" );
		_commands.ResourceBarrierTransition( _lookup, ResourceState.PixelShaderResource );
		_commands.Attributes.Set( "T2ColorLut", _lookup );
		_commands.Attributes.Set( "T2ColorLutWeight", 1f );
		_commands.Blit( _material );
		_camera.AddCommandList( _commands, Stage.AfterPostProcess, 4000 );
	}

	async Task LoadLookup( string path, int generation )
	{
		_loading = true;
		try
		{
			var texture = await Texture.LoadAsync( path, false );
			if ( !IsValid || generation != _loadGeneration ) return;
			if ( texture is not { IsValid: true, IsError: false, Width: 32, Height: 32, Depth: 32 } )
			{
				_loadFailed = true;
				Titanfall2Log.Warning( $"Ronin phase lookup is not a valid retail 32-cubed table: '{path}'." );
				return;
			}
			_lookup = texture;
		}
		catch ( Exception error )
		{
			if ( generation != _loadGeneration ) return;
			_loadFailed = true;
			Titanfall2Log.Warning( $"Cannot load Ronin phase lookup '{path}': {error.Message}" );
		}
		finally { if ( generation == _loadGeneration ) _loading = false; }
	}

	void PlaySound( string name )
	{
		var eventName = name + (_firstPerson ? "_1P" : "_3P");
		if ( !Titanfall2SoundEventEmitter.OneShot( Scene, _actor.MountIdent, eventName, WorldPosition, firstPerson: _firstPerson ) )
			Titanfall2Log.Warning( $"Ronin phase sound unavailable: '{eventName}'." );
	}

	void StopLoop()
	{
		if ( _audio.IsValid() ) _audio.Destroy();
		_audio = null;
	}

	void DetachLookup()
	{
		if ( _commands is null ) return;
		if ( _camera.IsValid() ) _camera.RemoveCommandList( _commands );
		_commands.Reset();
		_commands = null;
	}

	void ClearScreen()
	{
		DetachLookup();
		if ( _screen.IsValid() ) _screen.Destroy();
		if ( _entry.IsValid() ) _entry.Destroy();
		_screen = null;
		_entry = null;
		foreach ( var camera in _excluded ) if ( camera.IsValid() ) camera.RenderExcludeTags.Remove( _viewTag );
		_excluded.Clear();
		_camera = null;
	}

	protected override void OnDisabled() { _phased = false; StopLoop(); ClearScreen(); }
	protected override void OnDestroy() { _phased = false; StopLoop(); ClearScreen(); }
}
