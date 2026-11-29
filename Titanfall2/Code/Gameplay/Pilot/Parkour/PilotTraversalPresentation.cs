using Sandbox.Animation;

/// <summary>Retail mantle arms sampled by the collision motor's progress, never by an independent animation clock.</summary>
[Hide]
public sealed class Titanfall2PilotTraversalPresentation : Component
{
	Titanfall2PilotMoveMode _host;
	GameObject _arms;
	SkinnedModelRenderer _renderer;
	Titanfall2PilotViewModel _hiddenView;
	Graph _graph;
	string _role;
	bool _failed;
	readonly string _viewTag = "tf2-trav-" + Guid.NewGuid().ToString( "N" )[..16];
	readonly HashSet<CameraComponent> _excludedCameras = [];
	internal bool HasArms => _arms.IsValid();
	internal SkinnedModelRenderer ArmsRenderer => _renderer;

	internal static Titanfall2PilotTraversalPresentation Begin( Titanfall2PilotMoveMode host, float height )
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer || host.IsProxy ) return null;
		var presentation = host.GameObject.GetComponent<Titanfall2PilotTraversalPresentation>()
			?? host.GameObject.AddComponent<Titanfall2PilotTraversalPresentation>();
		presentation.Stop();
		presentation._host = host;
		presentation._role = SelectRole( height, host.Controller.IsDucking );
		presentation._failed = false;
		return presentation;
	}

	internal static string SelectRole( float height, bool crouched ) =>
		// Retail root rises are approximately 0, 32, 58 and 99 units. Choose the
		// closest authored reach; low vaults may intentionally keep hands below view.
		(height < 16f ? "low" : height < 45f ? "medium" : height < 78f ? "high" : "tall") + (crouched ? "_crouch" : "");

	protected override void OnPreRender()
	{
		if ( !_host.IsValid() || !_host.Active || !_host.Mantle.IsActive || _host.Controller.Mode != _host
			|| _host.Parkour is not { IsValid: true, Equipped: true } ) { Stop(); return; }
		var controller = _host.Controller;
		var camera = Scene.Camera;
		if ( controller.IsProxy || controller.ThirdPerson || !controller.UseCameraControls
			|| camera is not { IsValid: true, Active: true } || camera.RenderExcludeTags.Has( "firstperson" ) )
		{
			ReleaseVisuals();
			return;
		}
		if ( _failed ) return;
		if ( !_arms.IsValid() )
		{
			try { CreateArms(); }
			catch ( Exception error )
			{
				_failed = true;
				ReleaseVisuals();
				Titanfall2Log.Warning( $"TF2 retail traversal arms unavailable: {error.Message}" );
				return;
			}
		}
		var view = controller.GameObject.GetComponentsInChildren<Titanfall2PilotViewModel>().FirstOrDefault( item => item.Active );
		if ( view != _hiddenView )
		{
			if ( _hiddenView.IsValid() ) _hiddenView.SetTraversalPresentation( false );
			_hiddenView = view;
		}
		if ( _hiddenView.IsValid() ) _hiddenView.SetTraversalPresentation( true );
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
		if ( _renderer.Animation.IsValid ) _renderer.Animation.Parameters.TrySet( "progress", _host.Mantle.Progress );
	}

	void CreateArms()
	{
		var path = $"mount://{_host.Parkour.MountIdent}/{Titanfall2PilotViewModel.PilotArms}.visual.vmdl";
		var model = Titanfall2GameplayVisuals.GetModel( path );
		var skeleton = Skeleton.Load( $"{path}/skeleton.skel" );
		var clip = Clip.Load( $"{path}/traversal/{_role}.anim" );
		if ( model is null || model.IsError || !skeleton.IsValid() || !clip.IsValid() )
			throw new InvalidDataException( $"Original arms/clip missing: {_role}" );
		// The host hides the player body's descendant renderers with its viewer tag.
		// A standalone first-person rig must live outside that body hierarchy; this
		// component still owns and destroys it on every exit/disable path.
		_arms = new GameObject( Scene, false, "TF2 retail traversal arms" );
		_arms.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Absolute;
		_arms.Tags.Add( "firstperson", _viewTag );
		_renderer = _arms.AddComponent<SkinnedModelRenderer>();
		_renderer.Model = model;
		_renderer.RenderOptions.Game = false;
		_renderer.RenderOptions.Overlay = true;
		_renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		var builder = Graph.Builder;
		builder.Skeleton = skeleton.Name;
		var progress = builder.AddControlParameter( "progress", GraphBuilder.NodeKind.Float, new() { DefaultFloat = 0, Min = 0, Max = 1 } );
		_graph = builder.Create( builder.TimeControlledClip( clip, progress, new() { SampleRootMotion = false } ), "TF2 retail mantle" );
		_renderer.Animation.Graph = _graph;
		_renderer.UseAnimGraph = true;
		_arms.Enabled = true;
	}

	internal void Stop()
	{
		ReleaseVisuals();
		_host = null;
	}

	void ReleaseVisuals()
	{
		foreach ( var camera in _excludedCameras ) if ( camera.IsValid() ) camera.RenderExcludeTags.Remove( _viewTag );
		_excludedCameras.Clear();
		if ( _hiddenView.IsValid() ) _hiddenView.SetTraversalPresentation( false );
		_hiddenView = null;
		if ( _renderer.IsValid() ) { _renderer.Animation.Graph = null; _renderer.UseAnimGraph = false; }
		_graph?.Dispose();
		_graph = null;
		if ( _arms.IsValid() ) _arms.Destroy();
		_arms = null;
		_renderer = null;
	}

	protected override void OnDisabled() => Stop();
	protected override void OnDestroy() => Stop();
}
