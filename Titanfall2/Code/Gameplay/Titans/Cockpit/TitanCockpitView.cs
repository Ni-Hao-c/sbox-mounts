using Sandbox.Npcs;
using Chassis = Titanfall2TitanKit.Chassis;

/// <summary>
/// Renders the retail Titan cockpit canopy, first-person Titan weapon, and bone-merged
/// Titan chassis arms exclusively for the local seated pilot.
/// </summary>
[Title( "Titanfall 2 Cockpit View" ), Group( "Titanfall 2" )]
public sealed partial class Titanfall2TitanCockpitView : Component, ICameraModifier
{
	internal const string ClosedIdle = "atpov_cockpit_hatch_close_idle";
	internal const float CockpitFieldOfView = 82f;
	internal const float ReferenceAspectRatio = 16f / 9f;
	internal const float CockpitDepthScale = 0.10f;
	internal const float CockpitZNear = 0.25f;
	const string RetailUiSurface = "models/weapons/arms/titan_atlas_int_screen";
	const float InertiaStiffness = 110f;
	const float InertiaDamping = 17f;
	const float MaxWeaponSwayDegrees = 4.2f;
	const float CockpitParallaxScale = 0.28f;

	static Material _uiSurfaceMaterial;

	[Property] public Titanfall2TitanSeat Seat { get; set; }
	public bool HasRetailIdle { get; private set; }
	public int UiSurfaceOverrideCount { get; private set; }
	public bool IsShowing => _renderer.IsValid() && _renderer.RenderOptions.Overlay;

	GameObject _visual;
	SkinnedModelRenderer _renderer;
	string _requestedPath;
	TimeUntil _resourceRetry;

	readonly Titanfall2PilotCameraAnchor _cockpitCameraAnchor = new( "CAMERA" );

	// Critically damped cockpit/weapon motion state.
	Angles _lastCameraAngles;
	Vector2 _swayOffset;
	Vector2 _swayVelocity;
	bool _inertiaReady;
	double _motionTime;
	float _stridePhase;
	float _strideBlend;
	float _recoilPitch;
	float _recoilKick;
	float _dashRoll;
	float _currentFov = CockpitFieldOfView;

	// Engine tags are limited to 32 characters.
	readonly string _bodyTag = "tf2-cockpit-" + Guid.NewGuid().ToString( "N" )[..20];
	CameraComponent _hiddenCamera;
	GameObject _hiddenActor;

	// The seated pilot's view replaces the suspended hand weapon's camera effects.
	int ICameraModifier.CameraOrder => 250;

	internal static string SourceModel( Chassis chassis ) => Titanfall2TitanChassisCatalog.Get( chassis ).CockpitModel;

	PlayerController GetPilot()
	{
		if ( Application.IsDedicatedServer || Application.IsHeadless || !Seat.IsValid() || !Seat.Active
			|| Seat.Actor is not { Active: true, IsTitan: true, Dead: false, IsInTermination: false } || Seat.IsTransitioning ) return null;
		var pilot = Seat.GetOccupant();
		return pilot is { Active: true, IsProxy: false } && pilot.Mode is Sandbox.Movement.SitMoveMode
			&& pilot.GetComponent<BaseNpc>() is not { Health: <= 0 } ? pilot : null;
	}

	protected override void OnUpdate()
	{
		if ( !GetPilot().IsValid() ) { Clear(); return; }
		var actor = Seat.Actor;
		var kit = actor.GetComponent<Titanfall2TitanKit>();
		var core = actor.GetComponent<Titanfall2TitanCore>();
		var chassis = kit?.Kit ?? Chassis.None;
		if ( string.IsNullOrWhiteSpace( actor.MountIdent ) ) { Clear(); return; }

		UpdateCockpitResource( actor.MountIdent, chassis );
		UpdateWeaponAndArmsResource( actor, chassis, core is { SwordCoreActive: true } );
		UpdateWeaponAnimation( actor, kit, core );
		UpdateArcWaveVisual( actor, kit );
		UpdateRearmVisual( actor, kit );
		UpdateOffhandVisual( actor, kit, core );
		UpdateAdsPreview( actor, kit, core );
	}

	void UpdateCockpitResource( string mountIdent, Chassis chassis )
	{
		var source = SourceModel( chassis );
		if ( source is null ) { ClearCockpitVisual(); return; }
		// The full resource imports the authored two-frame closed-hatch pose.
		var path = $"mount://{mountIdent}/{source}.vmdl";
		if ( path != _requestedPath ) { ClearCockpitVisual(); _requestedPath = path; }
		if ( _renderer.IsValid() || _resourceRetry > 0 ) return;
		_resourceRetry = 5;
		CreateVisual( path );
	}

	void CreateVisual( string path )
	{
		var model = Titanfall2GameplayVisuals.GetModel( path );
		if ( model is null || model.IsError || model.Attachments.Get( "CAMERA" )?.Bone is null ) return;
		_visual = new GameObject( Scene, false, "TF2 cockpit POV" );
		_visual.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Absolute;
		_visual.Tags.Add( "firstperson", "viewmodel" );
		_renderer = _visual.AddComponent<SkinnedModelRenderer>();
		_renderer.Model = model;
		_renderer.UseAnimGraph = false;
		_renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		_renderer.RenderOptions.Game = false;
		_renderer.RenderOptions.Overlay = false;
		OverrideRetailUiSurface();
		HasRetailIdle = model.AnimationNames.Contains( ClosedIdle, StringComparer.OrdinalIgnoreCase );
		_renderer.Sequence.Name = HasRetailIdle ? ClosedIdle : "bindpose";
		_renderer.Sequence.Looping = true;
		_renderer.Sequence.Blending = false;
		_visual.Enabled = true;
	}

	void OverrideRetailUiSurface()
	{
		// Retail common.rpak uses ubercockpit3samp2222_fix on this curved UI
		// carrier. The generic opaque material hides the outside view. Its UI is
		// provided by our native cockpit HUD; leave the physical frame unchanged.
		for ( var slot = 0; slot < _renderer.Materials.Count; slot++ )
		{
			var name = _renderer.Materials.GetOriginal( slot )?.Name?.Replace( '\\', '/' );
			if ( name is null ) continue;
			while ( name.EndsWith( ".vmat", StringComparison.OrdinalIgnoreCase )
				|| name.EndsWith( ".vmt", StringComparison.OrdinalIgnoreCase ) )
				name = name[..name.LastIndexOf( '.' )];
			if ( !name.Equals( RetailUiSurface, StringComparison.OrdinalIgnoreCase )
				&& !name.EndsWith( "/" + RetailUiSurface, StringComparison.OrdinalIgnoreCase ) ) continue;
			_uiSurfaceMaterial ??= MaterialLoader.CreateRuntimeMaterial( "titanfall2/cockpit/native_ui_surface",
				new Titanfall2MaterialMetadata( Titanfall2MaterialMode.AlphaBlend, IsUnlit: true ) );
			// titanfall2_alpha discards opacity < 0.0001 and never writes depth.
			_uiSurfaceMaterial.Set( "g_flT2MaterialOpacity", 0f );
			_renderer.Materials.SetOverride( slot, _uiSurfaceMaterial );
			UiSurfaceOverrideCount++;
		}
	}

	void StepCockpitMotion( Transform eye )
	{
		var currentAngles = eye.Rotation.Angles();
		if ( !_inertiaReady )
		{
			_lastCameraAngles = currentAngles;
			_motionTime = Time.NowDouble;
			_inertiaReady = true;
			return;
		}
		if ( _motionTime == Time.NowDouble ) return;
		_motionTime = Time.NowDouble;

		var dt = Math.Clamp( Time.Delta, 0f, 0.05f );
		var dYaw = MathX.DeltaDegrees( currentAngles.yaw, _lastCameraAngles.yaw );
		var dPitch = MathX.DeltaDegrees( currentAngles.pitch, _lastCameraAngles.pitch );
		_lastCameraAngles = currentAngles;

		_swayOffset.x = Math.Clamp( _swayOffset.x + dYaw * 0.11f, -MaxWeaponSwayDegrees, MaxWeaponSwayDegrees );
		_swayOffset.y = Math.Clamp( _swayOffset.y + dPitch * 0.11f, -MaxWeaponSwayDegrees, MaxWeaponSwayDegrees );

		var accel = -InertiaStiffness * _swayOffset - InertiaDamping * _swayVelocity;
		_swayVelocity += accel * dt;
		_swayOffset += _swayVelocity * dt;

		var actor = Seat?.Actor;
		var kit = actor?.GetComponent<Titanfall2TitanKit>();
		var core = actor?.GetComponent<Titanfall2TitanCore>();
		var crouch = Seat?.CrouchAmount ?? 0f;
		var sprint = Seat?.SprintAmount ?? 0f;
		var dashVisual = Seat?.DashRemainingVisual ?? 0f;
		var planarSpeed = Seat?.DriveVelocity.WithZ( 0 ).Length ?? 0f;
		var suppressStride = dashVisual > 0 || kit is { IsHovering: true } || core is { FlightCoreActive: true };
		var gaitSpeed = Seat?.NominalGaitSpeed ?? 180f;
		var targetStride = suppressStride ? 0f : Math.Clamp( planarSpeed / MathF.Max( 60f, gaitSpeed ), 0f, 1f );
		var strideCadence = float.Lerp( float.Lerp( 5.2f, 3.7f, crouch ), 7.2f, sprint );
		_strideBlend = MathX.Lerp( _strideBlend, targetStride, Math.Clamp( dt * 8f, 0f, 1f ) );
		if ( _strideBlend > 0.02f ) _stridePhase = (_stridePhase + dt * strideCadence * (0.65f + 0.35f * _strideBlend)) % (MathF.PI * 2f);

		_recoilPitch = MathX.Lerp( _recoilPitch, 0f, Math.Clamp( dt * 14f, 0f, 1f ) );
		_recoilKick = MathX.Lerp( _recoilKick, 0f, Math.Clamp( dt * 16f, 0f, 1f ) );

		var lateralDash = dashVisual > 0f && Seat.DashDirection.LengthSquared > 0.01f
			? Vector3.Dot( eye.Rotation.Right, Seat.DashDirection ) * dashVisual
			: 0f;
		_dashRoll = MathX.Lerp( _dashRoll, -lateralDash * 2.6f, Math.Clamp( dt * 14f, 0f, 1f ) );

		var primaryZoom = kit.IsValid() ? Math.Clamp( kit.PrimaryZoomFraction, 0f, 1f ) : 0f;
		var adsFov = Titanfall2TitanAdsRules.ResolveCockpitAdsFov( actor?.AdsFov ?? 55f, kit?.Kit ?? Chassis.None, kit?.LegionLongRangeMode == true );
		var baseFov = kit is { IsAimZoomCharging: true }
			? Titanfall2TitanChargeRules.LaserZoomFov
			: float.Lerp( CockpitFieldOfView, adsFov, primaryZoom );
		var phaseFov = kit is { IsPhasing: true } ? 10f : 0f;
		var flightFov = core is { FlightCoreActive: true } ? 6f : 0f;
		var targetFov = baseFov + dashVisual * 6f + phaseFov + flightFov + sprint * (1f - primaryZoom) * 3f;
		_currentFov = MathX.Lerp( _currentFov, targetFov, Math.Clamp( dt * 12f, 0f, 1f ) );
	}

	internal static float ResolveCameraFieldOfView( float horizontalFov16x9, CameraComponent.Axis axis )
	{
		var clamped = float.IsFinite( horizontalFov16x9 ) ? Math.Clamp( horizontalFov16x9, 30f, 120f ) : CockpitFieldOfView;
		if ( axis != CameraComponent.Axis.Vertical ) return clamped;
		var halfRad = clamped * 0.5f * (MathF.PI / 180f);
		return 2f * MathF.Atan( MathF.Tan( halfRad ) / ReferenceAspectRatio ) * (180f / MathF.PI);
	}

	internal static float CockpitProjectionScale( float cameraFieldOfView, CameraComponent.Axis axis )
	{
		var shellFieldOfView = ResolveCameraFieldOfView( CockpitFieldOfView, axis );
		var halfDegreesToRadians = MathF.PI / 360f;
		return MathF.Tan( cameraFieldOfView * halfDegreesToRadians ) / MathF.Tan( shellFieldOfView * halfDegreesToRadians );
	}

	internal static Transform BuildCockpitTransform( Transform cockpitCamera, Transform localCockpitCamera, float depthScale = CockpitDepthScale )
	{
		var localRoot = localCockpitCamera.ToLocal( global::Transform.Zero );
		var scaledRoot = new Transform(
			localRoot.Position * depthScale,
			localRoot.Rotation,
			localRoot.Scale * depthScale );
		return cockpitCamera.ToWorld( scaledRoot );
	}

	Transform BuildViewModelCamera( in CameraView view )
	{
		var primaryZoom = Seat?.Actor?.GetComponent<Titanfall2TitanKit>() is { IsValid: true } kit
			? Math.Clamp( kit.PrimaryZoomFraction, 0f, 1f )
			: 0f;
		var adsDamp = 1f - primaryZoom * 0.55f;
		var weaponBob = view.Rotation * new Vector3(
			-_recoilKick * 0.9f * adsDamp,
			MathF.Cos( _stridePhase ) * 0.75f * _strideBlend * adsDamp,
			MathF.Sin( _stridePhase * 2f ) * 0.55f * _strideBlend * adsDamp );
		var weaponSway = Rotation.From( new Angles(
			(_swayOffset.y - _recoilPitch * 0.65f) * adsDamp,
			_swayOffset.x * adsDamp,
			_swayOffset.x * 0.35f * adsDamp ) );
		return new Transform( view.Position + weaponBob, view.Rotation * weaponSway );
	}

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		var pilot = GetPilot();
		if ( camera != Scene.Camera || !pilot.IsValid() ) return;
		var hasAnyVisual = TryGetLocalCockpitCamera( out _ ) || TryGetLocalWeaponCamera( out _ )
			|| HasRearmCameraAnchor() || HasArcWaveCameraAnchor() || HasOffhandCameraAnchor();
		if ( !hasAnyVisual ) return;

		var eye = pilot.EyeTransform;
		StepCockpitMotion( eye );

		var strideWeight = float.Lerp( float.Lerp( 1f, 0.55f, Seat.CrouchAmount ), 1.25f, Seat.SprintAmount );
		var strideVertical = -MathF.Abs( MathF.Sin( _stridePhase ) ) * 1.15f * _strideBlend * strideWeight;
		var strideRoll = MathF.Sin( _stridePhase ) * 0.45f * _strideBlend * strideWeight;
		var cameraAngles = new Angles( -_recoilPitch * 0.35f, 0f, _dashRoll + strideRoll );

		view.Position = eye.Position + Vector3.Up * strideVertical;
		view.Rotation = eye.Rotation * Rotation.From( cameraAngles );
		view.FieldOfView = ResolveCameraFieldOfView( _currentFov, camera.FovAxis );
		view.ZNear = MathF.Min( view.ZNear > 0f ? view.ZNear : 10f, CockpitZNear );
	}

	void ICameraModifier.PostCameraSetup( CameraComponent camera, in CameraView view )
	{
		if ( camera != Scene.Camera ) return;
		var pilot = GetPilot();
		var active = pilot.IsValid();
		var viewModelCamera = BuildViewModelCamera( view );
		var rearmReady = PlaceRearmVisual( active, viewModelCamera );
		var arcWaveReady = PlaceArcWaveVisual( active, viewModelCamera );
		var offhandReady = PlaceOffhandVisual( active, viewModelCamera );

		Transform localCockpit = default;
		Transform localWeapon = default;
		var cockpitReady = active && TryGetLocalCockpitCamera( out localCockpit );
		var weaponReady = active && TryGetLocalWeaponCamera( out localWeapon );

		if ( !cockpitReady && !weaponReady && !rearmReady && !arcWaveReady && !offhandReady )
		{
			SetOverlayVisible( false, false );
			RestoreExterior();
			return;
		}

		if ( cockpitReady )
		{
			var cockpitSway = Rotation.From( new Angles(
				_swayOffset.y * CockpitParallaxScale,
				_swayOffset.x * CockpitParallaxScale,
				_swayOffset.x * 0.12f ) );
			var cockpitCamera = new Transform( view.Position, view.Rotation * cockpitSway );
			// Scale the cockpit radially around the eye so it occupies a strictly closer overlay
			// depth band than the Titan weapon/arms without altering its screen-space projection.
			_visual.WorldTransform = BuildCockpitTransform( cockpitCamera, localCockpit );
			_renderer.Attributes.Set( "T2CockpitProjectionScale", CockpitProjectionScale( view.FieldOfView, camera.FovAxis ) );
		}

		var kitHolstersPrimary = Seat?.Actor?.GetComponent<Titanfall2TitanKit>() is { ActionLocks.HolstersPrimaryViewModel: true };
		var hidePrimary = arcWaveReady || (offhandReady && OffhandHolstersPrimary) || kitHolstersPrimary;
		if ( weaponReady )
		{
			_weaponVisual.WorldTransform = viewModelCamera.ToWorld( localWeapon.ToLocal( global::Transform.Zero ) );
			if ( !hidePrimary && Seat?.Actor is { IsValid: true } actor )
				FlushPendingWeaponEffects( actor, viewModelCamera );
		}

		SetOverlayVisible( cockpitReady, weaponReady && !hidePrimary );
		HideExterior( camera );
	}

	void SetOverlayVisible( bool cockpit, bool weapon )
	{
		if ( _renderer.IsValid() ) _renderer.RenderOptions.Overlay = cockpit;
		if ( _weaponRenderer.IsValid() ) _weaponRenderer.RenderOptions.Overlay = weapon;
		if ( _armsRenderer.IsValid() ) _armsRenderer.RenderOptions.Overlay = weapon;
		if ( _legionGunShieldFp.IsValid() ) _legionGunShieldFp.Enabled = weapon;
		if ( _legionPowerShotGlowFp.IsValid() ) _legionPowerShotGlowFp.Enabled = weapon;
	}

	void HideExterior( CameraComponent camera )
	{
		var actor = Seat.Actor.GameObject;
		if ( _hiddenCamera == camera && _hiddenActor == actor ) return;
		RestoreExterior();
		_hiddenActor = actor;
		_hiddenCamera = camera;
		// Exclude only from this pilot's camera, retaining world rendering/shadows
		// for other cameras. The cockpit and weapon visuals are separate scene roots.
		actor.Tags.Add( _bodyTag );
		camera.RenderExcludeTags.Add( _bodyTag );
	}

	void RestoreExterior()
	{
		if ( _hiddenCamera.IsValid() ) _hiddenCamera.RenderExcludeTags.Remove( _bodyTag );
		if ( _hiddenActor.IsValid() ) _hiddenActor.Tags.Remove( _bodyTag );
		_hiddenCamera = null;
		_hiddenActor = null;
	}

	bool TryGetLocalCockpitCamera( out Transform camera )
	{
		camera = default;
		return _visual.IsValid() && _renderer.IsValid() && _cockpitCameraAnchor.TryRead( _renderer, out camera ) && camera.Position.IsFinite;
	}

	bool TryGetLocalWeaponCamera( out Transform camera )
	{
		camera = default;
		return _weaponVisual.IsValid() && _weaponRenderer.IsValid() && _weaponCameraAnchor.TryRead( _weaponRenderer, out camera ) && camera.Position.IsFinite;
	}

	void ClearCockpitVisual()
	{
		if ( _visual.IsValid() ) _visual.Destroy();
		_visual = null;
		_renderer = null;
		_requestedPath = null;
		HasRetailIdle = false;
		UiSurfaceOverrideCount = 0;
		_resourceRetry = 0;
	}

	void Clear()
	{
		RestoreExterior();
		ClearAdsPreview();
		ClearRearmVisual();
		ClearArcWaveVisual( clearModel: true );
		ClearOffhandVisual( clearCache: true );
		ClearCockpitVisual();
		ClearWeaponVisual();
		_inertiaReady = false;
		_swayOffset = Vector2.Zero;
		_swayVelocity = Vector2.Zero;
		_recoilPitch = 0;
		_recoilKick = 0;
		_dashRoll = 0;
		_strideBlend = 0;
		_currentFov = CockpitFieldOfView;
	}

	protected override void OnDisabled() => Clear();
	protected override void OnDestroy() => Clear();
}
