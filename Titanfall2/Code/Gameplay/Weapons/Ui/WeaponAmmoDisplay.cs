using System.Globalization;
using Sandbox.UI;

/// <summary>
/// Renders Titanfall 2 weapon ammo counters and diegetic optic RUIs into 2x supersampled
/// offscreen RenderTargets and maps them directly onto the retail MDL53 RUI mesh faces.
/// </summary>
[Hide]
public sealed class Titanfall2WeaponAmmoDisplay : Component
{
	[Property] public Titanfall2Weapon Weapon { get; set; }

	const float Supersample = 2f;
	static readonly BBox ScreenBounds = new( new Vector3( 2, -64, -64 ), new Vector3( 96, 64, 64 ) );
	static readonly Vector2[] PanelCorners = [new( -0.5f, -0.5f ), new( 0.5f, -0.5f ), new( -0.5f, 0.5f ), new( 0.5f, 0.5f )];
	static readonly Color CyanNormal = new( 0.242281452f, 0.830771f, 0.99999994f );
	static readonly Color AmberMedium = new( 0.99999994f, 0.215861f, 0.0512694195f );
	static readonly Color RedCritical = new( 0.99999994f, 0.064803f, 0.0512694195f );
	static readonly Color TrackBackground = new( 0.01f, 0.02f, 0.03f, 0.55f );

	readonly List<Surface> _surfaces = [];
	SkinnedModelRenderer _renderer;
	Model _model;
	Titanfall2WeaponUiDisplay[] _bindings;
	Titanfall2Mount _uiMount;
	Titanfall2WeaponPrewarmRequest _uiRequest;
	bool _pendingSurfaces;
	bool _visible;

	internal int ScreenCount => _surfaces.Count;
	internal bool HasOpticReticleSurface => _visible && _surfaces.Any( surface => surface.IsReticle
		&& surface.Object.IsValid() && surface.Object.Enabled && surface.HasArtwork );
	internal Titanfall2WeaponPrewarmStatus UiPreparationStatus => _uiRequest?.Status ?? default;
	internal string[] UiPreparationErrors => _uiRequest?.Errors.ToArray() ?? [];

	internal object GetOpticDiagnostics() => new
	{
		Visible = _visible,
		PendingSurfaces = _pendingSurfaces,
		ScreenCount,
		HasOpticReticleSurface,
		Bindings = _bindings,
		UiPreparationStatus,
		UiPreparationErrors,
		ModelScreens = _model?.GetData<Titanfall2WeaponScreenData>(),
		Surfaces = _surfaces.Select( surface => new
		{
			surface.MeshName,
			surface.UiPath,
			surface.IsReticle,
			UsingCompiledRui = surface.RuiState is not null,
			Enabled = surface.Object.IsValid() && surface.Object.Enabled,
			Layout = surface.FallbackLayout,
			surface.HasArtwork,
			TargetWidth = surface.Target?.Width ?? 0,
			TargetHeight = surface.Target?.Height ?? 0
		} ).ToArray()
	};

	internal Titanfall2WeaponAmmoObservation[] ObserveScreens() => _surfaces.Where( surface => surface.Object.IsValid() )
		.Select( surface => new Titanfall2WeaponAmmoObservation(
			surface.Slot,
			surface.MeshName,
			surface.Bone.Name,
			surface.DrawnText,
			Weapon?.DisplayAmmo ?? 0,
			Weapon?.DisplayAmmoCapacity ?? 0,
			surface.Object.Enabled && _visible,
			surface.Object.WorldPosition,
			surface.Object.WorldRotation,
			surface.Object.WorldScale,
			0f,
			surface.CanvasSize,
			surface.CanvasSize * Supersample,
			Vector2.Zero,
			surface.FallbackLayout?.TextAnchor ?? default,
			surface.FallbackLayout?.FontId ?? 0,
			surface.FallbackLayout?.FontSize ?? 0f,
			default,
			default ) ).ToArray();

	sealed class Surface
	{
		internal GameObject Object;
		internal ModelRenderer Renderer;
		internal Mesh Mesh;
		internal Material Material;
		internal Texture Target;
		internal ScreenMeshState Geometry;
		internal BoneCollection.Bone Bone;
		internal int[] BoneChain;
		internal int Slot;
		internal string MeshName;
		internal string UiPath;
		internal bool FadeWithZoom;
		internal bool IsReticle;
		internal Vector2 CanvasSize;
		internal Titanfall2WeaponUiArg[] Args;
		internal Titanfall2RuiState RuiState;
		internal Action<Titanfall2RuiState> RuiCode;
		internal Titanfall2WeaponUiLayout FallbackLayout;
		internal TimeSince Alive;
		internal string DrawnText;
		internal bool HasArtwork => RuiState is not null
			|| (FallbackLayout?.Images is { Length: > 0 } images && images.All( img => img.TexturePath == "white"
				|| (_uiMountRef is not null && _uiMountRef.TryGetUiAtlasImageTexture( img.TexturePath, true, out _ )) ));
		internal Titanfall2Mount _uiMountRef;
	}

	internal void SetVisible( bool visible )
	{
		_visible = visible;
		foreach ( var surface in _surfaces )
			if ( surface.Object.IsValid() ) surface.Object.Enabled = visible;
	}

	protected override void OnUpdate()
	{
		if ( !Weapon.IsValid() ) { Destroy(); return; }
		var renderer = GetComponent<BaseWeaponModel>()?.Renderer;
		if ( !renderer.IsValid() || renderer.Model is not { IsError: false } model ) return;
		var mount = Sandbox.Mounting.Directory.Get( Weapon.MountIdent ?? "titanfall2" ) as Titanfall2Mount;
		if ( mount?.IsMounted != true ) { SetVisible( false ); return; }

		if ( _renderer != renderer || _model != model || !ReferenceEquals( _bindings, Weapon.UiDisplays )
			|| _uiMount != mount || _uiRequest is null || _uiRequest.Cancelled )
		{
			ClearSurfaces();
			_renderer = renderer;
			_model = model;
			_bindings = Weapon.UiDisplays;
			_uiMount = mount;
			var screenData = model.GetData<Titanfall2WeaponScreenData>();
			var supportedMeshes = screenData?.Meshes ?? [];
			var supportedScreens = screenData?.Screens ?? [];
			_uiRequest = mount.QueueWeaponPrewarm( (_bindings ?? []).Where( binding =>
				supportedMeshes.Any( mesh => string.Equals( mesh.MeshName, binding.MeshName, StringComparison.OrdinalIgnoreCase ) )
				|| supportedScreens.Any( screen => string.Equals( screen.MeshName, binding.MeshName, StringComparison.OrdinalIgnoreCase ) ) )
				.Select( binding => new Titanfall2WeaponPrewarmItem( Titanfall2WeaponPrewarmKind.WeaponUi, binding.UiPath ) ) );
			_pendingSurfaces = true;
		}

		if ( !_uiRequest.Finished ) mount.PumpWeaponPrewarm();
		if ( _pendingSurfaces && _uiRequest.Finished )
		{
			BuildSurfaces();
			_pendingSurfaces = false;
		}

		var visible = Weapon.HasLocalFirstPersonHud && Weapon.ScopeOpacity < 1;
		SetVisible( visible );
		if ( visible ) PaintSurfaces();
	}

	void BuildSurfaces()
	{
		if ( _bindings is not { Length: > 0 } || _model.GetData<Titanfall2WeaponScreenData>() is not { } screenData ) return;
		var ruiMeshes = screenData.Meshes ?? [];

		foreach ( var binding in _bindings )
		{
			var shortName = binding.UiPath.StartsWith( "ui/", StringComparison.OrdinalIgnoreCase )
				? binding.UiPath[3..] : binding.UiPath;
			var ruiAsset = _uiMount?.GetRuiAsset( binding.UiPath );
			var ruiCode = Titanfall2RuiCode.Find( shortName );
			var fallbackLayout = _uiMount?.GetWeaponUiLayout( binding.UiPath );
			var useCompiledRui = ruiAsset is not null && ruiCode is not null;
			if ( !useCompiledRui && fallbackLayout is null ) continue;

			var ruiMesh = ruiMeshes.FirstOrDefault( m =>
				string.Equals( m.MeshName, binding.MeshName, StringComparison.OrdinalIgnoreCase ) && m.Faces.Length > 0 );
			if ( ruiMesh is null ) continue;

			var bone = _model.Bones.GetBone( ruiMesh.BoneName );
			if ( bone is null ) continue;
			var chain = new Stack<int>();
			for ( var current = bone; current is not null && chain.Count < _model.BoneCount; current = current.Parent )
				chain.Push( current.Index );
			if ( chain.Count == 0 ) continue;

			var canvasSize = useCompiledRui ? ruiAsset.Size : fallbackLayout.CanvasSize;
			if ( canvasSize.x < 1 || canvasSize.y < 1 ) canvasSize = new( 256, 256 );

			var texWidth = Math.Clamp( (int)MathF.Round( canvasSize.x * Supersample ), 32, 2048 );
			var texHeight = Math.Clamp( (int)MathF.Round( canvasSize.y * Supersample ), 32, 2048 );
			var target = Texture.CreateRenderTarget()
				.WithSize( texWidth, texHeight )
				.WithFormat( ImageFormat.RGBA16161616F )
				.Create( $"tf2_rui/{shortName}_{binding.Slot}_{Id}" );

			var material = Material.Create( $"tf2_rui_mat_{shortName}_{binding.Slot}_{Id}", "shaders/titanfall2_rui.shader" );
			material.Set( "g_tRui", target );
			material.Set( "g_flRuiOpacity", binding.FadeWithZoom ? Math.Clamp( Weapon.HudZoom, 0f, 1f ) : 1f );

			var go = new GameObject( _renderer.GameObject, false, $"TF2 RUI {binding.Slot} ({shortName})" );
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.NoInterpolation;

			var surface = new Surface
			{
				Object = go,
				Material = material,
				Target = target,
				Geometry = new ScreenMeshState( ruiMesh ),
				Bone = bone,
				BoneChain = chain.ToArray(),
				Slot = binding.Slot,
				MeshName = binding.MeshName,
				UiPath = binding.UiPath,
				FadeWithZoom = binding.FadeWithZoom,
				IsReticle = IsReticleUi( shortName, fallbackLayout ),
				CanvasSize = canvasSize,
				Args = binding.Args ?? [],
				RuiState = useCompiledRui ? new Titanfall2RuiState( ruiAsset, _uiMount ) : null,
				RuiCode = useCompiledRui ? ruiCode : null,
				FallbackLayout = fallbackLayout,
				Alive = 0,
				_uiMountRef = _uiMount
			};

			surface.Mesh = new Mesh( material );
			surface.Mesh.CreateVertexBuffer( surface.Geometry.Vertices.Count, surface.Geometry.Vertices );
			surface.Mesh.Bounds = ScreenBounds;

			var mr = surface.Renderer = go.AddComponent<ModelRenderer>();
			mr.Model = Model.Builder.AddMesh( surface.Mesh ).WithViewBounds( ScreenBounds ).Create();
			mr.RenderType = ModelRenderer.ShadowRenderType.Off;
			MatchLayers( surface );

			go.Enabled = _visible;
			_surfaces.Add( surface );
		}

		UpdatePoses();
		if ( _visible ) PaintSurfaces();
	}

	static bool IsReticleUi( string shortName, Titanfall2WeaponUiLayout layout )
	{
		if ( layout?.Mode == Titanfall2WeaponUiDisplayMode.OpticReticle ) return true;
		return shortName.EndsWith( "_sights", StringComparison.OrdinalIgnoreCase )
			|| shortName.EndsWith( "_reticle", StringComparison.OrdinalIgnoreCase )
			|| shortName.EndsWith( "_reticles", StringComparison.OrdinalIgnoreCase )
			|| shortName.EndsWith( "_crosshair", StringComparison.OrdinalIgnoreCase )
			|| shortName.EndsWith( "_diopter", StringComparison.OrdinalIgnoreCase )
			|| shortName.EndsWith( "_horseshoe", StringComparison.OrdinalIgnoreCase )
			|| shortName.EndsWith( "_doublev", StringComparison.OrdinalIgnoreCase )
			|| shortName.Equals( "diamond_reticle_rear", StringComparison.OrdinalIgnoreCase );
	}

	void MatchLayers( Surface surface )
	{
		if ( !surface.Renderer.IsValid() || !_renderer.IsValid() ) return;
		if ( surface.Renderer.RenderOptions.Game != _renderer.RenderOptions.Game )
			surface.Renderer.RenderOptions.Game = _renderer.RenderOptions.Game;
		if ( surface.Renderer.RenderOptions.Overlay != _renderer.RenderOptions.Overlay )
			surface.Renderer.RenderOptions.Overlay = _renderer.RenderOptions.Overlay;
	}

	protected override void OnPreRender() => UpdatePoses();

	void UpdatePoses()
	{
		if ( !_visible || !_renderer.IsValid() || !Weapon.IsValid() || !Weapon.HasLocalFirstPersonHud ) return;
		foreach ( var surface in _surfaces )
		{
			if ( !surface.Object.IsValid() || surface.Mesh is null ) continue;
			MatchLayers( surface );
			if ( !TryReadScreenPose( _renderer, surface.BoneChain, out var pose ) ) continue;
			// PreRender reads interpolated GO space; the skinned SceneModel may still await FinishUpdate.
			var parent = _renderer.GameObject.WorldTransform;
			if ( surface.Geometry.Update( pose, parent.Scale ) )
				surface.Mesh.SetVertexBufferData( surface.Geometry.Vertices );
			surface.Object.LocalTransform = surface.Geometry.LocalTransform;
			if ( surface.Renderer.SceneObject is { } target && target.IsValid() )
				target.Bounds = ScreenRenderBounds( parent );
		}
	}

	internal static BBox ScreenRenderBounds( Transform parent ) => ScreenBounds.Transform( parent );

	internal sealed class ScreenMeshState
	{
		readonly Titanfall2WeaponScreenData.RuiMesh _mesh;
		bool _boneBaked;
		internal List<Vertex> Vertices { get; } = [];
		internal Transform LocalTransform { get; private set; } = global::Transform.Zero;

		internal ScreenMeshState( Titanfall2WeaponScreenData.RuiMesh mesh )
		{
			_mesh = mesh;
			BuildVertices( _mesh, global::Transform.Zero, Vertices );
		}

		internal bool Update( Transform bone, Vector3 parentScale )
		{
			// TRS composition cannot represent a rotated child under nonuniform parent scale.
			var uniformParent = parentScale.x == parentScale.y && parentScale.x == parentScale.z;
			LocalTransform = uniformParent ? bone : global::Transform.Zero;
			if ( uniformParent && !_boneBaked ) return false;

			BuildVertices( _mesh, uniformParent ? global::Transform.Zero : bone, Vertices );
			_boneBaked = !uniformParent;
			return true;
		}
	}

	static void BuildVertices( Titanfall2WeaponScreenData.RuiMesh mesh, Transform bone, List<Vertex> vertices )
	{
		vertices.Clear();
		for ( var f = 0; f < mesh.Faces.Length; f++ )
		{
			var face = mesh.Faces[f];
			if ( face.A >= mesh.Vertices.Length || face.B >= mesh.Vertices.Length || face.C >= mesh.Vertices.Length || face.Uv.Length < 4 )
				continue;
			var a = mesh.Vertices[face.A];
			var b = mesh.Vertices[face.B];
			var c = mesh.Vertices[face.C];
			var normal = Vector3.Cross( b - a, c - a ).Normal;
			var worldNormal = bone.Rotation * normal;
			var tangent = Vector3.Cross( worldNormal, Vector3.Up ).Normal;
			var d = FourthCorner( a, b, c, face.Uv );

			var p0 = bone.PointToWorld( a );
			var p1 = bone.PointToWorld( b );
			var p2 = bone.PointToWorld( c );
			var p3 = bone.PointToWorld( d );

			vertices.Add( new Vertex( p0, worldNormal, tangent, face.Uv[0] ) );
			vertices.Add( new Vertex( p1, worldNormal, tangent, face.Uv[1] ) );
			vertices.Add( new Vertex( p2, worldNormal, tangent, face.Uv[2] ) );
			vertices.Add( new Vertex( p0, worldNormal, tangent, face.Uv[0] ) );
			vertices.Add( new Vertex( p2, worldNormal, tangent, face.Uv[2] ) );
			vertices.Add( new Vertex( p3, worldNormal, tangent, face.Uv[3] ) );
		}
	}

	/// <summary>
	/// Reconstructs the fourth corner of a RUI face using affine UV interpolation so trapezoids
	/// (such as the L-STAR screen) map accurately without skew.
	/// </summary>
	static Vector3 FourthCorner( Vector3 a, Vector3 b, Vector3 c, Vector2[] uv )
	{
		var du1 = uv[1] - uv[0];
		var du2 = uv[2] - uv[0];
		var det = du1.x * du2.y - du1.y * du2.x;
		if ( MathF.Abs( det ) < 1e-6f ) return a + c - b;
		var u = ((b - a) * du2.y - (c - a) * du1.y) / det;
		var v = ((c - a) * du1.x - (b - a) * du2.x) / det;
		var d = uv[3] - uv[0];
		return a + u * d.x + v * d.y;
	}

	void PaintSurfaces()
	{
		if ( !Weapon.IsValid() ) return;
		foreach ( var surface in _surfaces )
		{
			if ( surface.Target is null || !surface.Object.IsValid() || !surface.Object.Enabled ) continue;
			surface.Material?.Set( "g_flRuiOpacity", surface.FadeWithZoom ? Math.Clamp( Weapon.HudZoom, 0f, 1f ) : 1f );

			using var painter = Painter.Begin( surface.Target );
			painter.Clear( Color.Transparent );

			if ( surface.RuiState is not null && surface.RuiCode is not null )
			{
				foreach ( var arg in surface.Args )
					surface.RuiState.Arg( arg.Name, ResolveWeaponVariable( arg.Variable ) );
				surface.RuiState.Time = surface.Alive;
				surface.RuiCode( surface.RuiState );
				Titanfall2RuiRenderer.Draw( painter, surface.RuiState, new Rect( 0, 0, surface.Target.Width, surface.Target.Height ), linear: true );
				surface.DrawnText = surface.RuiState.PrimaryText;
			}
			else if ( surface.FallbackLayout is not null )
			{
				DrawCatalogFallback( painter, surface );
			}
		}
	}

	float ResolveWeaponVariable( string variable )
	{
		if ( string.IsNullOrEmpty( variable ) || !Weapon.IsValid() ) return 0f;
		var ammo = Math.Max( 0, Weapon.DisplayAmmo );
		var clip = Math.Max( 1, Weapon.DisplayAmmoCapacity );
		return variable.ToLowerInvariant() switch
		{
			"weapon_ammo" => ammo,
			"weapon_clipsize" => clip,
			"weapon_ammofrac" or "progress_weapon_clip_ammo_frac" => Math.Clamp( ammo / (float)clip, 0f, 1f ),
			"weapon_stockpileclipcount" or "weapon_clipcount" => 6f,
			"player_zoomfrac" => Math.Clamp( Weapon.HudZoom, 0f, 1f ),
			"weapon_is_reloading" => Weapon.IsReloading ? 1f : 0f,
			"weapon_is_active" => Weapon.IsActive ? 1f : 0f,
			"progress_ready_to_fire_frac" => 1f,
			"weapon_lifetime_shots" => -1f,
			"weapon_is_firing" => Weapon.IsRecentlyFiring ? 1f : 0f,
			"weapon_is_incooldown" => Weapon.HeatVenting || ammo <= 0 ? 1f : 0f,
			_ => 0f
		};
	}

	void DrawCatalogFallback( Painter painter, Surface surface )
	{
		var layout = surface.FallbackLayout;
		var ammo = Math.Max( 0, Weapon.DisplayAmmo );
		var capacity = Math.Max( 1, Weapon.DisplayAmmoCapacity );
		var ratio = Math.Clamp( ammo / (float)capacity, 0f, 1f );
		var color = ratio <= 0.33f ? RedCritical : ratio < 0.6f ? AmberMedium : CyanNormal;
		var scale = new Vector2( surface.Target.Width / layout.CanvasSize.x, surface.Target.Height / layout.CanvasSize.y );

		using var scope = painter.Scope();
		painter.Scale( scale );

		if ( layout.Images is { Length: > 0 } images )
		{
			foreach ( var spec in images )
			{
				Texture tex = null;
				if ( spec.TexturePath == "white" ) tex = Texture.White;
				else if ( _uiMount is not null ) _uiMount.TryGetUiAtlasImageTexture( spec.TexturePath, restoreCanvas: true, out tex );
				if ( tex is not { IsValid: true, IsError: false } ) continue;
				var tint = spec.AmmoColorScale > 0 ? (color * spec.AmmoColorScale).WithAlpha( spec.Tint.a ) : spec.Tint;
				using var imgScope = painter.Scope();
				var rect = spec.Rect;
				if ( spec.FlipX || spec.FlipY )
				{
					painter.Translate( rect.Center );
					painter.Scale( spec.FlipX ? -1 : 1, spec.FlipY ? -1 : 1 );
					rect = new Rect( -rect.Size * 0.5f, rect.Size );
				}
				painter.Texture( tex, rect, tint );
			}
		}

		if ( layout.Mode == Titanfall2WeaponUiDisplayMode.OpticFrame ) return;

		if ( layout.Mode == Titanfall2WeaponUiDisplayMode.ChargeStack )
		{
			var charge = Weapon.ChargeProfile.Valid ? Math.Clamp( Weapon.ChargeFraction, 0f, 1f ) : ratio;
			if ( layout.PrimaryBar is { } chargeBar )
			{
				var chargeColor = Weapon.ChargeProfile.Valid && charge >= 0.75f ? AmberMedium : color;
				var lit = charge <= 0f ? 0 : (int)MathF.Ceiling( charge * Math.Max( 1, chargeBar.Segments ) );
				DrawSegmentedBar( painter, chargeBar.Rect, Math.Max( 1, chargeBar.Segments ), 1, chargeBar.Vertical, lit, chargeColor );
			}
			if ( layout.SecondaryBar is { } ammoBar ) DrawBar( painter, ammoBar, ammo, capacity, color );
			surface.DrawnText = ammo.ToString( CultureInfo.InvariantCulture );
			return;
		}

		if ( layout.PrimaryBar is { } primary )
		{
			DrawBar( painter, primary, ammo, capacity, color );
			if ( layout.SecondaryBar is { } secondary ) DrawBar( painter, secondary, ammo, capacity, color );
		}

		var text = ammo.ToString( CultureInfo.InvariantCulture );
		surface.DrawnText = text;

		var hasNumeric = layout.Mode is Titanfall2WeaponUiDisplayMode.Numeric or Titanfall2WeaponUiDisplayMode.NumericWithBar
			or Titanfall2WeaponUiDisplayMode.DualNumeric or Titanfall2WeaponUiDisplayMode.OpticReticle;
		if ( !hasNumeric || layout.FontId <= 0 || layout.FontSize <= 0 ) return;
		if ( _uiMount is null || !_uiMount.TryGetWeaponFont( layout.FontId, out var font, out _ ) ) return;

		var textColor = layout.Name == "ui/hcog_lower" ? (color * 8f).WithAlpha( 1f )
			: layout.Name == "ui/holo_scope" ? (color * 4f).WithAlpha( 1f ) : color;
		DrawFallbackDigits( painter, font, text, layout.TextAnchor, layout.TextPivot, layout.FontSize, layout.TextWidthScale, textColor );
		if ( layout.Mode == Titanfall2WeaponUiDisplayMode.DualNumeric && layout.SecondaryTextAnchor is { } secondAnchor )
			DrawFallbackDigits( painter, font, text, secondAnchor, layout.TextPivot, layout.FontSize, layout.TextWidthScale, textColor );
	}

	static void DrawFallbackDigits( Painter painter, Titanfall2WeaponFont font, string text, Vector2 anchor, Vector2 pivot, float size, float widthScale, Color color )
	{
		var widthSize = size * widthScale;
		var glyphSize = new Vector2( widthSize, size );
		var width = 0f;
		var previous = '\0';
		foreach ( var c in text )
		{
			if ( !font.Data.TryFindGlyph( c, out var m ) ) continue;
			if ( previous != '\0' ) width += font.GetKerning( previous, c ) * widthSize;
			width += m.Advance * widthSize;
			previous = c;
		}
		var topLeft = anchor - new Vector2( width, size ) * pivot;
		var baseline = topLeft + new Vector2( 0, font.Ascent * size );
		previous = '\0';
		foreach ( var c in text )
		{
			if ( !font.TryGetOrBakeRuiGlyph( c, size * Supersample, out var glyph ) ) continue;
			if ( previous != '\0' ) baseline.x += font.GetKerning( previous, c ) * widthSize;
			if ( glyph.Texture is { IsValid: true } tex )
				painter.Texture( tex, new Rect( baseline + glyph.Bounds.Position * glyphSize, glyph.Bounds.Size * glyphSize ), color );
			baseline.x += glyph.Advance * widthSize;
			previous = c;
		}
	}

	static void DrawBar( Painter painter, Titanfall2WeaponUiBarSpec spec, int ammo, int capacity, Color color )
	{
		if ( spec.Segments > 0 )
		{
			var lit = ammo <= 0 ? 0 : (int)MathF.Ceiling( ammo / (float)Math.Max( 1, capacity ) * spec.Segments );
			DrawSegmentedBar( painter, spec.Rect, spec.Segments, Math.Max( 1, spec.Rows ), spec.Vertical, lit, color );
			return;
		}
		var ratio = Math.Clamp( ammo / (float)Math.Max( 1, capacity ), 0f, 1f );
		painter.Stroke = Stroke.None;
		painter.Fill = Fill.Solid( TrackBackground );
		painter.Rect( spec.Rect );
		if ( ratio <= 0f ) return;
		var fill = spec.Vertical
			? new Rect( spec.Rect.Left, spec.Rect.Bottom - spec.Rect.Height * ratio, spec.Rect.Width, spec.Rect.Height * ratio )
			: new Rect( spec.Rect.Left, spec.Rect.Top, spec.Rect.Width * ratio, spec.Rect.Height );
		painter.Fill = Fill.Solid( color );
		painter.Rect( fill );
	}

	static void DrawSegmentedBar( Painter painter, Rect rect, int segments, int rows, bool vertical, int lit, Color color )
	{
		painter.Stroke = Stroke.None;
		var cols = Math.Max( 1, (segments + rows - 1) / rows );
		var cellW = rect.Width / (vertical ? rows : cols);
		var cellH = rect.Height / (vertical ? cols : rows);
		var pad = MathF.Min( cellW, cellH ) * 0.14f;
		for ( var i = 0; i < segments; i++ )
		{
			var r = vertical ? i % rows : i / cols;
			var c = vertical ? cols - 1 - (i / rows) : i % cols;
			var x = rect.Left + (vertical ? r : c) * cellW + pad;
			var y = rect.Top + (vertical ? c : r) * cellH + pad;
			var cell = new Rect( x, y, MathF.Max( 1f, cellW - pad * 2 ), MathF.Max( 1f, cellH - pad * 2 ) );
			painter.Fill = Fill.Solid( i < lit ? color : TrackBackground );
			painter.Rect( cell );
		}
	}

	static bool TryReadScreenPose( SkinnedModelRenderer renderer, int[] chain, out Transform pose )
	{
		pose = global::Transform.Zero;
		if ( !renderer.SceneModel.IsValid() ) return false;
		foreach ( var index in chain )
		{
			var parentSpace = renderer.SceneModel.GetParentSpaceBone( index );
			if ( !parentSpace.IsValid ) return false;
			pose = pose.ToWorld( parentSpace );
		}
		return pose.IsValid;
	}

	internal static string AmmoText( int rounds ) => Math.Max( 0, rounds ).ToString( CultureInfo.InvariantCulture );

	// Preserved geometric helpers for unit tests covering MDL53 RUI screen math.
	internal static Rotation PanelRotation( Vector3 right, Vector3 down )
	{
		var native = Rotation.From( 0, 90, 90 );
		var nativeRight = native * Vector3.Forward;
		var nativeDown = native * -Vector3.Left;
		var nativeFrame = Rotation.LookAt( Vector3.Cross( nativeRight, nativeDown ).Normal, -nativeDown );
		return Rotation.LookAt( Vector3.Cross( right, down ).Normal, -down ) * nativeFrame.Inverse;
	}

	internal static Vector3 PanelScale( Vector2 pixels, float width, float height )
	{
		var native = Rotation.From( 0, 90, 90 );
		static Vector3 Absolute( Vector3 value ) => new( MathF.Abs( value.x ), MathF.Abs( value.y ), MathF.Abs( value.z ) );
		var horizontal = width / (pixels.x * Sandbox.UI.WorldPanel.ScreenToWorldScale);
		var vertical = height / (pixels.y * Sandbox.UI.WorldPanel.ScreenToWorldScale);
		return Absolute( native * Vector3.Forward ) * horizontal + Absolute( native * Vector3.Left ) * vertical
			+ Absolute( native * Vector3.Up ) * horizontal;
	}

	internal static float PanelCornerError( Transform transform, Vector2 pixels, Vector3 center, Vector3 right, Vector3 down )
	{
		var native = Rotation.From( 0, 90, 90 );
		var error = 0f;
		foreach ( var corner in PanelCorners )
		{
			var local = native * new Vector3( corner.x * pixels.x, -corner.y * pixels.y, 0 ) * Sandbox.UI.WorldPanel.ScreenToWorldScale;
			var expected = center + right * corner.x + down * corner.y;
			error = MathF.Max( error, transform.PointToWorld( local ).Distance( expected ) );
		}
		return error;
	}

	internal static bool OverlapsRenderedContent( Titanfall2WeaponUiLayout layout, Vector2 uvStart, Vector2 uvEnd )
	{
		var window = new Rect( uvStart * layout.CanvasSize, (uvEnd - uvStart) * layout.CanvasSize );
		if ( layout.Mode == Titanfall2WeaponUiDisplayMode.OpticFrame ) return true;
		if ( layout.Images?.Any( image => Intersects( window, image.Rect ) ) == true ) return true;
		if ( layout.PrimaryBar is { } primary && Intersects( window, primary.Rect ) ) return true;
		if ( layout.SecondaryBar is { } secondary && Intersects( window, secondary.Rect ) ) return true;
		if ( layout.FontSize > 0 )
		{
			if ( window.IsInside( layout.TextAnchor ) ) return true;
			if ( layout.SecondaryTextAnchor is { } second && window.IsInside( second ) ) return true;
		}
		return false;
	}

	static bool Intersects( Rect a, Rect b ) => a.Left < b.Right && a.Right > b.Left && a.Top < b.Bottom && a.Bottom > b.Top;

	void ClearSurfaces()
	{
		foreach ( var surface in _surfaces )
		{
			surface.Target?.Dispose();
			surface.Target = null;
			if ( surface.Object.IsValid() ) surface.Object.Destroy();
		}
		_surfaces.Clear();
	}

	protected override void OnDisabled() { ClearSurfaces(); _uiRequest = null; _uiMount = null; _pendingSurfaces = false; }
	protected override void OnEnabled() { _model = null; _bindings = null; _uiRequest = null; }
	protected override void OnDestroy() => ClearSurfaces();
}

internal readonly record struct Titanfall2WeaponAmmoObservation( int Slot, string MeshName, string BoneName, string Text,
	int Rounds, int Capacity, bool Visible, Vector3 Position, Rotation Rotation, Vector3 Scale, float CornerError,
	Vector2 CanvasSize, Vector2 WindowPixels, Vector2 CanvasOffset, Vector2 TextAnchor, int FontId, float FontSize, Rect TextFrame, Rect InkBounds );
