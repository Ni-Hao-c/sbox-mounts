namespace Source1;

/// <summary>
/// Configures isolated 3D skybox render attributes so miniature vista cards stay inside the near plane
/// when rendered from the main camera via SceneSkybox3D.
/// </summary>
[Hide]
public sealed class RespawnSkyboxProjection : Component, Component.ExecuteInEditor, Component.DontExecuteOnServer
{
	private const float SkyProjectionNear = 0.001f;

	protected override void OnEnabled() => Apply();

	protected override void OnPreRender() => Apply();

	protected override void OnDisabled()
	{
		if ( !Scene.IsValid() )
			return;
		ApplyToScene( 0f );
	}

	private void Apply()
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer || !Scene.IsValid() )
			return;
		ApplyToScene( SkyProjectionNear );
	}

	private void ApplyToScene( float projectionNear )
	{
		// SceneSkybox3D renders this SceneWorld from the main camera without binding this Scene's RenderAttributes,
		// so push skybox projection onto every skybox ModelRenderer's SceneObject attributes directly.
		Scene.RenderAttributes.Set( "R2SkyProjectionNear", projectionNear );
		foreach ( var renderer in Scene.GetAllComponents<ModelRenderer>() )
		{
			if ( !renderer.IsValid() || !renderer.SceneObject.IsValid() )
				continue;
			renderer.SceneObject.Attributes.Set( "R2SkyProjectionNear", projectionNear );
		}
	}
}
