using System.Collections.Generic;

namespace Source1;

/// <summary>
/// Configures isolated 3D skybox render attributes so miniature vista cards stay inside the near plane
/// when rendered from the main camera via SceneSkybox3D.
/// </summary>
[Hide]
public sealed class RespawnSkyboxProjection : Component, Component.ExecuteInEditor, Component.DontExecuteOnServer
{
	private const float SkyProjectionNear = 0.001f;
	private IReadOnlyCollection<SceneObject> _stampedObjects;

	private bool CanApply => !Application.IsHeadless && !Application.IsDedicatedServer && Scene.IsValid();

	protected override void OnEnabled()
	{
		_stampedObjects = null;
		Apply();
	}

	protected override void OnPreRender()
	{
		// SceneWorld caches this collection until a SceneObject is added or removed, so a new one means renderers may have appeared.
		if ( !CanApply || ReferenceEquals( _stampedObjects, Scene.SceneWorld.SceneObjects ) )
			return;
		Apply();
	}

	protected override void OnDisabled()
	{
		_stampedObjects = null;
		if ( !Scene.IsValid() )
			return;
		ApplyToScene( 0f );
	}

	private void Apply()
	{
		if ( !CanApply )
			return;
		var sceneObjects = Scene.SceneWorld.SceneObjects;
		_stampedObjects = ApplyToScene( SkyProjectionNear ) ? sceneObjects : null;
	}

	private bool ApplyToScene( float projectionNear )
	{
		// SceneSkybox3D renders this SceneWorld from the main camera without binding this Scene's RenderAttributes,
		// so push skybox projection onto every skybox ModelRenderer's SceneObject attributes once they exist.
		Scene.RenderAttributes.Set( "R2SkyProjectionNear", projectionNear );
		var anyRenderer = false;
		var allReady = true;
		foreach ( var renderer in Scene.GetAllComponents<ModelRenderer>() )
		{
			if ( !renderer.IsValid() )
				continue;
			anyRenderer = true;
			if ( !renderer.SceneObject.IsValid() )
			{
				allReady = false;
				continue;
			}
			renderer.SceneObject.Attributes.Set( "R2SkyProjectionNear", projectionNear );
		}
		return anyRenderer && allReady;
	}
}
