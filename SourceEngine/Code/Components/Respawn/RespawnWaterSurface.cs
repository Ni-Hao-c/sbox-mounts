using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.Rendering;

namespace Source1.R2;

/// <summary>
/// Drives s&amp;box's native <c>shaders/water.shader</c> on arbitrary non-rectangular Titanfall 2 water meshes
/// (such as mp_homestead's curved creek), supplying animated detail time and a frustum-culled half-resolution
/// refraction capture.
/// </summary>
[Hide]
public sealed class RespawnWaterSurface : Component, Component.ExecuteInEditor
{
	private const int RefractionDownsample = 2;

	[Property] public ModelRenderer Renderer { get; set; }
	[Property] public float SurfaceHeight { get; set; }
	[Property] public float ClipHeight { get; set; }
	[Property] public float DetailSpeed { get; set; } = 0.75f;
	[Property] public float MaxRefractionDistance { get; set; } = 4096f;
	[Property] public Color ClearColor { get; set; } = new( 0.015f, 0.055f, 0.055f, 1f );

	private readonly List<CameraComponent> _cameras = [];
	private readonly TagSet _refractionExclusions = new( ["r2_water", "skybox"] );
	private CommandList[] _captures;
	private int _captureIndex;

	protected override void OnEnabled()
	{
		if ( Application.IsDedicatedServer )
			return;
		_captures = [new( "R2 water refraction" ), new( "R2 water refraction" )];
	}

	protected override void OnPreRender()
	{
		if ( _captures is null || !Renderer.IsValid() )
			return;

		var commands = _captures[_captureIndex ^= 1];
		commands.Reset();
		commands.Attributes.Set( "Origin", new Vector3( 0f, 0f, SurfaceHeight ) );
		commands.Attributes.Set( "SurfaceNormal", Vector3.Up );
		commands.Attributes.Set( "AxisX", Vector3.Forward );
		commands.Attributes.Set( "AxisY", Vector3.Left );
		commands.Attributes.Set( "DetailTime", (float)(Time.Now * DetailSpeed) );
		commands.Attributes.Set( "HasRefractionTexture", false );
		Renderer.ExecuteBefore = commands;

		var camera = ResolveCamera();
		if ( !CanCaptureRefraction( camera ) )
			return;

		var target = commands.GetRenderTarget( "R2 water refraction", RefractionDownsample, ImageFormat.RGBA16161616F, ImageFormat.None );
		var view = commands.DrawRefraction( camera, new Plane( new Vector3( 0f, 0f, ClipHeight ), Vector3.Down ), target, new RefractionSetup
		{
			ClipOffset = -2f,
			RenderBehind = true,
			ViewSetup = new ViewSetup
			{
				EnablePostprocessing = false,
				EnableUI = false,
				EnableDebugOverlays = false,
				ExcludeTags = _refractionExclusions,
				Fog = new FogSetup { Enabled = false },
				ClearColor = ClearColor,
				ViewHash = HashCode.Combine( Id, 1 )
			}
		} );

		commands.Attributes.Set( "RefractionTexture", target.ColorTexture );
		commands.Attributes.Set( "RefractionViewport", view.Viewport );
		commands.Attributes.Set( "HasRefractionTexture", view.IsValid );
	}

	private CameraComponent ResolveCamera()
	{
		if ( Scene is null )
			return null;
		if ( Scene.IsEditor )
		{
			_cameras.Clear();
			Scene.GetAll( _cameras );
			var editorCam = _cameras.FirstOrDefault( x => (x.GameObject.Flags & GameObjectFlags.EditorOnly) != 0 );
			_cameras.Clear();
			if ( editorCam.IsValid() )
				return editorCam;
		}
		return Scene.Camera;
	}

	private bool CanCaptureRefraction( CameraComponent camera )
	{
		if ( !camera.IsValid() || camera.Orthographic || camera.CustomProjectionMatrix is not null )
			return false;
		var bounds = Renderer.Bounds;
		if ( !camera.GetFrustum().IsInside( bounds, partially: true ) )
			return false;
		var nearest = bounds.ClosestPoint( camera.WorldPosition );
		return camera.WorldPosition.Distance( nearest ) <= MaxRefractionDistance;
	}

	protected override void OnDisabled()
	{
		if ( Renderer.IsValid() )
			Renderer.ExecuteBefore = null;
		_captures = null;
		_cameras.Clear();
	}
}