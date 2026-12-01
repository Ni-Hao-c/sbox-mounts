using Sandbox.Animation;

/// <summary>Retail mantle arms sampled by the collision motor, with no loading or graph construction on activation.</summary>
[Hide]
public sealed class Titanfall2PilotTraversalPresentation : Component
{
	static readonly string[] Roles = ["low", "medium", "high", "tall", "low_crouch", "medium_crouch", "high_crouch", "tall_crouch", "hang"];
	const string HangRole = "hang";
	const string ProgressParameter = "progress";
	const string RoleParameter = "traversal_role";
	Titanfall2PilotMoveMode _host;
	Titanfall2Mount _mount;
	Titanfall2WeaponPrewarmRequest _visualRequest;
	readonly Dictionary<string, Titanfall2WeaponPrewarmRequest> _soundRequests = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, (int Index, Titanfall2PilotTraversalClip Data)> _poses = new( StringComparer.Ordinal );
	GameObject _arms;
	SkinnedModelRenderer _renderer;
	Titanfall2PilotViewModel _hiddenView;
	Graph _graph;
	string _fallbackRole;
	bool _built;
	readonly string _viewTag = "tf2-trav-" + Guid.NewGuid().ToString( "N" )[..16];
	readonly HashSet<CameraComponent> _excludedCameras = [];
	internal bool HasArms => _renderer.IsValid() && _renderer.RenderOptions.Overlay;
	internal SkinnedModelRenderer ArmsRenderer => _renderer;

	/// <summary>Call once per owner update while the Jump Kit is equipped, even if another move mode is selected.</summary>
	internal static void Warm( Titanfall2PilotMoveMode host )
	{
		if ( !CanPrepare( host ) || Sandbox.Mounting.Directory.Get( host.Parkour.MountIdent ) is not Titanfall2Mount { IsMounted: true } mount ) return;
		var presentation = host.Components.Get<Titanfall2PilotTraversalPresentation>( FindMode.EverythingInSelf )
			?? host.GameObject.AddComponent<Titanfall2PilotTraversalPresentation>();
		if ( !presentation.Enabled ) presentation.Enabled = true;
		presentation.Prepare( host, mount );
	}

	static bool CanPrepare( Titanfall2PilotMoveMode host ) => !Application.IsHeadless && !Application.IsDedicatedServer
		&& host is { IsValid: true, Active: true, IsProxy: false }
		&& host.Controller is { IsValid: true, Active: true, IsProxy: false }
		&& host.Parkour is { IsValid: true, Equipped: true };

	void Prepare( Titanfall2PilotMoveMode host, Titanfall2Mount mount )
	{
		if ( _host != host || _mount != mount || _visualRequest is { Cancelled: true } )
		{
			Clear();
			_host = host;
			_mount = mount;
		}
		// No native construction or scheduling work during a local mantle. An early
		// grab still uses the collision controller and keeps its regular viewmodel.
		if ( host.Mantle.IsActive ) return;
		var path = $"mount://{mount.Ident}/{Titanfall2PilotViewModel.PilotArms}.visual.vmdl";
		if ( _visualRequest is null || _visualRequest.Requested == 0 )
		{
			_visualRequest = mount.QueueWeaponPrewarm( new[]
			{
				new Titanfall2WeaponPrewarmItem( Titanfall2WeaponPrewarmKind.InteractionModel, path ),
				new Titanfall2WeaponPrewarmItem( Titanfall2WeaponPrewarmKind.AnimationSkeleton, $"{path}/skeleton.skel" )
			}.Concat( Roles.Select( role => new Titanfall2WeaponPrewarmItem( Titanfall2WeaponPrewarmKind.AnimationClip, $"{path}/traversal/{role}.anim" ) ) ) );
		}
		var settings = host.Settings;
		QueueSound( settings.SoundMantleLow );
		QueueSound( settings.SoundMantleMedium );
		QueueSound( settings.SoundMantle3P );
		QueueSound( settings.SoundLandDefault );
		QueueSound( settings.SoundFreefallStart1P );
		QueueSound( settings.SoundFreefallStart3P );
		QueueSound( settings.SoundFreefallBody1P );
		QueueSound( settings.SoundFreefallBody3P );
		QueueSound( "mantle_extralow" );
		QueueSound( "mantle_idle" );
		if ( !_built && _visualRequest is { Finished: true, Requested: > 0, Cancelled: false } )
		{
			_built = true;
			try { BuildArms( mount, path ); }
			catch ( Exception error )
			{
				DestroyArms();
				Titanfall2Log.Warning( $"TF2 retail traversal arms unavailable: {error.Message}" );
			}
			return; // Never build in the same update that loaded a queued native asset.
		}
		if ( !_visualRequest.Finished || _soundRequests.Values.Any( request => !request.Finished ) ) mount.PumpWeaponPrewarm();
	}

	void QueueSound( string name )
	{
		if ( string.IsNullOrWhiteSpace( name ) || name is "none" or "null" or "null_temp" ) return;
		if ( !_soundRequests.TryGetValue( name, out var request ) || request.Requested == 0 || request.Cancelled )
			_soundRequests[name] = _mount.QueueWeaponPrewarm( [new( Titanfall2WeaponPrewarmKind.Event, name )] );
	}

	internal static bool IsSoundWarm( Titanfall2PilotMoveMode host, string eventName ) =>
		eventName is not null && FindWarm( host ) is { } presentation
		&& presentation._soundRequests.TryGetValue( eventName, out var request )
		&& request is { Finished: true, Cancelled: false, Failed: 0, SoundsReady: > 0 };

	static Titanfall2PilotTraversalPresentation FindWarm( Titanfall2PilotMoveMode host ) =>
		CanPrepare( host ) && host.GameObject.GetComponent<Titanfall2PilotTraversalPresentation>() is { } presentation
			&& presentation._host == host && presentation._mount is { IsMounted: true }
			&& presentation._visualRequest is { Cancelled: false }
			? presentation : null;

	internal static Titanfall2PilotTraversalPresentation Begin( Titanfall2PilotMoveMode host, float height )
	{
		if ( FindWarm( host ) is not { } presentation || !presentation._renderer.IsValid() ) return null;
		presentation.Stop();
		presentation._fallbackRole = SelectRole( height, host.Controller.IsDucking );
		presentation.SampleArms();
		return presentation;
	}

	internal static bool TryGetAuthoredClip( Titanfall2PilotMoveMode host, string role, out Titanfall2PilotTraversalClip data )
	{
		data = null;
		if ( role is null || FindWarm( host ) is not { } presentation || !presentation._poses.TryGetValue( role, out var pose ) ) return false;
		data = pose.Data;
		return true;
	}

	/// <summary>Authored CAMERA rotation in view-local coordinates; does not change eye/input angles or reapply root translation.</summary>
	internal Rotation SampleCameraRotation() =>
		_fallbackRole is not null && _host is { IsValid: true } && _host.Mantle.IsActive
			&& TryGetCurrentPose( out _, out var progress, out var data ) ? data.SampleCamera( progress ) : Rotation.Identity;

	internal static string SelectRole( float height, bool crouched ) =>
		// Retail root rises are approximately 0, 32, 58 and 99 units. Choose the
		// closest authored reach; low vaults may intentionally keep hands below view.
		(height < 16f ? "low" : height < 45f ? "medium" : height < 78f ? "high" : "tall") + (crouched ? "_crouch" : "");

	bool TryGetCurrentPose( out int index, out float progress, out Titanfall2PilotTraversalClip data )
	{
		index = 0;
		data = null;
		var mantle = _host.Mantle;
		var role = mantle.IsLedgeHang ? HangRole : mantle.PoseRole ?? _fallbackRole;
		progress = mantle.PoseProgress;
		if ( role is null || !_poses.TryGetValue( role, out var pose ) ) return false;
		index = pose.Index;
		data = pose.Data;
		progress = float.IsFinite( progress ) ? Math.Clamp( progress, 0f, 1f ) : 0f;
		return true;
	}

	bool SampleArms()
	{
		if ( !_renderer.IsValid() || !_renderer.Animation.IsValid
			|| !TryGetCurrentPose( out var index, out var progress, out _ ) ) return false;
		var parameters = _renderer.Animation.Parameters;
		var roleSet = _poses.Count <= 1 || parameters.TrySet( RoleParameter, (float)index );
		return roleSet && parameters.TrySet( ProgressParameter, progress );
	}

	protected override void OnUpdate()
	{
		if ( _host is null ) return;
		if ( !CanPrepare( _host ) || _mount is not { IsMounted: true } || _visualRequest is { Cancelled: true }
			|| !string.Equals( _host.Parkour.MountIdent, _mount.Ident, StringComparison.OrdinalIgnoreCase ) )
		{
			Clear();
			return;
		}
		if ( _fallbackRole is not null && _host.Mantle.IsActive ) SampleArms();
	}

	protected override void OnPreRender()
	{
		if ( _fallbackRole is null ) return;
		if ( !CanPrepare( _host ) || !_host.Mantle.IsActive || _host.Controller.Mode != _host ) { Stop(); return; }
		var controller = _host.Controller;
		var camera = Scene.Camera;
		if ( controller.ThirdPerson || !controller.UseCameraControls
			|| camera is not { IsValid: true, Active: true } || camera.RenderExcludeTags.Has( "firstperson" ) || !SampleArms() )
		{
			HideArms();
			return;
		}
		var view = controller.GameObject.GetComponentsInChildren<Titanfall2PilotViewModel>().FirstOrDefault( item => item.Active );
		if ( view != _hiddenView )
		{
			if ( _hiddenView.IsValid() ) _hiddenView.SetTraversalPresentation( false );
			_hiddenView = view;
		}
		if ( _hiddenView.IsValid() ) _hiddenView.SetTraversalPresentation( true );
		_excludedCameras.RemoveWhere( other => !other.IsValid() );
		foreach ( var other in Scene.GetAllComponents<CameraComponent>() )
		{
			if ( other == camera )
			{
				if ( _excludedCameras.Remove( other ) ) other.RenderExcludeTags.Remove( _viewTag );
			}
			else if ( other.IsValid() && !other.RenderExcludeTags.Has( _viewTag ) )
			{
				other.RenderExcludeTags.Add( _viewTag );
				_excludedCameras.Add( other );
			}
		}
		_arms.WorldTransform = new Transform( camera.View.Position, camera.View.Rotation );
		if ( !_renderer.RenderOptions.Overlay ) _renderer.RenderOptions.Overlay = true;
	}

	void BuildArms( Titanfall2Mount mount, string path )
	{
		// This method is entered only after the resource request was processed. The
		// shared cache records failures too, so its getters cannot start cold IO here.
		var model = mount.GetInteractionModel( path );
		var skeleton = mount.GetInteractionSkeleton( $"{path}/skeleton.skel" );
		if ( model is null || model.IsError || !skeleton.IsValid() )
			throw new InvalidDataException( "Pilot arms model or skeleton missing." );
		if ( mount.GetByPath( path ) is not ModelLoader loader ) throw new InvalidDataException( "Pilot arms model loader missing." );
		var clips = new List<Clip>( Roles.Length );
		foreach ( var role in Roles )
		{
			if ( !loader.TryGetPilotTraversalClip( role, out var data ) ) continue;
			var clip = mount.GetInteractionClip( $"{path}/traversal/{role}.anim" );
			if ( !clip.IsValid() ) continue;
			clips.Add( clip );
			_poses.Add( role, (clips.Count - 1, data) );
		}
		if ( clips.Count == 0 ) throw new InvalidDataException( "No original traversal clips available." );
		if ( clips.Count != Roles.Length ) Titanfall2Log.Warning( $"TF2 prewarmed only {clips.Count}/{Roles.Length} retail traversal poses." );

		var builder = Graph.Builder;
		builder.WithSkeleton( skeleton );
		var progress = builder.AddControlParameter( ProgressParameter, GraphBuilder.NodeKind.Float, new() { DefaultFloat = 0, Min = 0, Max = 1 } );
		var selection = builder.AddControlParameter( RoleParameter, GraphBuilder.NodeKind.Float, new() { DefaultFloat = 0, Min = 0, Max = Roles.Length - 1 } );
		var samples = clips.Select( clip => builder.TimeControlledClip( clip, progress, new() { SampleRootMotion = false } ) ).ToArray();
		// Exact integer samples act as a live selector. Unlike changing Graph on
		// each grab/phase, this leaves the native animation instance intact.
		var poses = builder.BlendSpace( selection, looping: false );
		for ( var i = 0; i < samples.Length; ++i ) poses.Add( i, samples[i] );
		_graph = builder.Create( samples.Length == 1 ? samples[0] : (GraphBuilder.Node)poses, "TF2 retail traversal" );

		// Keep the native scene model warmed, but exclude it from every render
		// layer until the owning first-person camera uses it. A body descendant
		// would inherit the host's viewer exclusion and never show correct poses.
		_arms = new GameObject( Scene, false, "TF2 retail traversal arms" );
		_arms.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Absolute;
		_arms.Tags.Add( "firstperson", _viewTag );
		_renderer = _arms.AddComponent<SkinnedModelRenderer>();
		_renderer.Model = model;
		_renderer.RenderOptions.Game = false;
		_renderer.RenderOptions.Overlay = false;
		_renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		_renderer.Animation.Graph = _graph;
		_renderer.UseAnimGraph = true;
		_arms.Enabled = true;
	}

	internal void Stop()
	{
		_fallbackRole = null;
		HideArms();
	}

	void HideArms()
	{
		if ( _renderer.IsValid() && _renderer.RenderOptions.Overlay ) _renderer.RenderOptions.Overlay = false;
		foreach ( var camera in _excludedCameras ) if ( camera.IsValid() ) camera.RenderExcludeTags.Remove( _viewTag );
		_excludedCameras.Clear();
		if ( _hiddenView.IsValid() ) _hiddenView.SetTraversalPresentation( false );
		_hiddenView = null;
	}

	void DestroyArms()
	{
		if ( _renderer.IsValid() ) { _renderer.Animation.Graph = null; _renderer.UseAnimGraph = false; }
		if ( _arms.IsValid() ) _arms.Destroy();
		_renderer = null;
		_arms = null;
		_graph?.Dispose();
		_graph = null;
		_poses.Clear();
	}

	void Clear()
	{
		Stop();
		DestroyArms();
		_host = null;
		_mount = null;
		_visualRequest = null;
		_soundRequests.Clear();
		_built = false;
	}

	protected override void OnDisabled() => Clear();
	protected override void OnDestroy() => Clear();
}
