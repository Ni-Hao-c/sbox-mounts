/// <summary>
/// Shared first-person Titan overlay rig host encapsulating viewmodel creation,
/// optional chassis arm BoneMerge, CAMERA_BASE placement, and sequence playback.
/// </summary>
internal sealed class Titanfall2TitanFirstPersonRig
{
	readonly Titanfall2PilotCameraAnchor _cameraAnchor = new( "CAMERA_BASE" );
	readonly Dictionary<string, Titanfall2PilotCameraAnchor> _attachmentAnchors = new( StringComparer.OrdinalIgnoreCase );

	internal GameObject Root { get; private set; }
	internal SkinnedModelRenderer Renderer { get; private set; }
	internal SkinnedModelRenderer Arms { get; private set; }

	internal bool IsValid => Root.IsValid() && Renderer.IsValid();
	internal bool IsOverlayVisible => Renderer.IsValid() && Renderer.RenderOptions.Overlay;

	internal bool HasCameraAnchor =>
		Renderer.IsValid()
		&& _cameraAnchor.TryRead( Renderer, out var anchor )
		&& anchor.Position.IsFinite;

	internal void Create( Scene scene, string name, Model model, Model armsModel = null, bool blending = true, bool createAttachments = true )
	{
		Destroy();
		if ( !scene.IsValid() || model is not { IsError: false } ) return;

		Root = NewViewObject( scene, parent: null, name );
		Renderer = AddViewRenderer( Root, model );
		Renderer.CreateAttachments = createAttachments;
		Renderer.Sequence.Blending = blending;

		if ( armsModel is { IsError: false } )
		{
			var armsObj = NewViewObject( scene, Root, name + " arms" );
			Arms = AddViewRenderer( armsObj, armsModel );
			Arms.BoneMergeTarget = Renderer;
			armsObj.Enabled = true;
		}

		Root.Enabled = true;
	}

	internal void PlayClip( string clip, bool loop, bool restart )
	{
		if ( !Renderer.IsValid() || !Renderer.SceneModel.IsValid() || string.IsNullOrEmpty( clip ) ) return;
		var seq = Renderer.Sequence;
		if ( !restart && string.Equals( seq.Name, clip, StringComparison.OrdinalIgnoreCase ) ) return;
		seq.Name = clip;
		seq.Looping = loop;
		seq.Time = 0f;
		seq.PlaybackRate = 1f;
	}

	internal void SeekClip( string clip, float normalizedTime )
	{
		if ( !Renderer.IsValid() || !Renderer.SceneModel.IsValid() || string.IsNullOrEmpty( clip ) ) return;
		var seq = Renderer.Sequence;
		if ( !string.Equals( seq.Name, clip, StringComparison.OrdinalIgnoreCase ) ) seq.Name = clip;
		seq.Looping = false;
		seq.PlaybackRate = 0f;
		seq.TimeNormalized = normalizedTime;
	}

	internal bool Place( bool active, in Transform viewModelCamera, Action<bool> onVisibility = null )
	{
		if ( !Renderer.IsValid() ) return false;
		Transform anchor = default;
		var ready = active && _cameraAnchor.TryRead( Renderer, out anchor ) && anchor.Position.IsFinite;
		if ( ready )
			Root.WorldTransform = viewModelCamera.ToWorld( anchor.ToLocal( Transform.Zero ) );
		Renderer.RenderOptions.Overlay = ready;
		if ( Arms.IsValid() ) Arms.RenderOptions.Overlay = ready;
		onVisibility?.Invoke( ready );
		return ready;
	}

	internal bool TryReadCameraRelativeAttachment( string attachmentName, out Transform relative )
	{
		relative = default;
		if ( !Renderer.IsValid() || string.IsNullOrWhiteSpace( attachmentName ) ) return false;
		if ( !_cameraAnchor.TryRead( Renderer, out var localCamera ) || !localCamera.Position.IsFinite ) return false;
		if ( !_attachmentAnchors.TryGetValue( attachmentName, out var attAnchor ) )
		{
			attAnchor = new Titanfall2PilotCameraAnchor( attachmentName, fallbackToCameraBase: false );
			_attachmentAnchors[attachmentName] = attAnchor;
		}
		if ( !attAnchor.TryRead( Renderer, out var localAttachment ) || !localAttachment.Position.IsFinite ) return false;
		relative = localCamera.ToLocal( localAttachment );
		return relative.Position.IsFinite;
	}

	internal void Destroy()
	{
		if ( Root.IsValid() ) Root.Destroy();
		Root = null;
		Renderer = null;
		Arms = null;
		_attachmentAnchors.Clear();
	}

	static GameObject NewViewObject( Scene scene, GameObject parent, string name )
	{
		var go = parent.IsValid() ? new GameObject( parent, false, name ) : new GameObject( scene, false, name );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		if ( !parent.IsValid() ) go.Flags |= GameObjectFlags.Absolute;
		go.Tags.Add( "firstperson", "viewmodel" );
		return go;
	}

	static SkinnedModelRenderer AddViewRenderer( GameObject go, Model model )
	{
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		renderer.RenderOptions.Game = false;
		renderer.RenderOptions.Overlay = false;
		return renderer;
	}
}
