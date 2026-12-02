public enum Titanfall2CrosshairStyle
{
	Tri,
	Plus,
	Alternator,
	Sniper,
	ChargeRifle,
	Shotgun,
	Mastiff,
	Mozambique,
	Wingman,
	WingmanElite,
	SmartPistol,
	Circle,
	LStar,
	Smr,
	GrenadeLauncher,
	GrenadeLauncherArc,
	Ordnance
}

public enum Titanfall2OpticReticleStyle
{
	None,
	Dot,
	GreenDot,
	Diamond,
	Hcog,
	Holo,
	AcgsRedline,
	ThreatScope,
	Aog,
	MastiffHorseshoe,
	DoubleTakeDoubleV
}

/// <summary>Authored presentation from the retail multiplayer WeaponData, not generic engine effects.</summary>
public record struct Titanfall2WeaponPresentation
{
	public string MuzzleView { get; set; }
	public string MuzzleWorld { get; set; }
	public string MuzzleAttachment { get; set; }
	public string MuzzleAttachmentScoped { get; set; }
	public string ShellView { get; set; }
	public string ShellWorld { get; set; }
	public string ShellAttachment { get; set; }
	public string ShellAttachmentScoped { get; set; }
	public string Shell2View { get; set; }
	public string Shell2World { get; set; }
	public string Shell2Attachment { get; set; }
	public string TracerView { get; set; }
	public string TracerWorld { get; set; }
	public string ImpactTable { get; set; }
	public bool Silenced { get; set; }
	public string ShellSound { get; set; }
	public float ShellSoundDelay { get; set; }
	public Titanfall2WeaponMuzzleLayer[] MuzzleLayers { get; set; }
	public Titanfall2WeaponBodyGroup[] BodyGroups { get; set; }
	public string ReloadClipBodyGroup { get; set; }
	public int ReloadClipShown { get; set; }
	public int ReloadClipHidden { get; set; }
	public string ScopeReticle { get; set; }
	public string ScopeBodyGroup { get; set; }
	public int ScopeBodyChoice { get; set; }
	public float ScopeBlendStart { get; set; }
	public float ScopeBlendEnd { get; set; }
	public Titanfall2CrosshairStyle CrosshairStyle { get; set; }
	public string CrosshairUi { get; set; }
	public float CrosshairBaseSpread { get; set; }
	public float RedCrosshairRange { get; set; }
	public Titanfall2OpticReticleStyle OpticReticle { get; set; }
	/// <summary>Retail view-local axes: right, forward, up (not engine X, Y, Z).</summary>
	public Vector3 ViewModelOffsetHip { get; set; }
	public Vector3 ViewModelOffsetAds { get; set; }
	internal readonly Vector3 ViewModelOffset( float zoom )
	{
		// C_BaseViewModel retail placement uses a cosine ramp for this translation,
		// independently of the animation pose sampled by the zoom fraction.
		var blend = 0.5f * (1f - MathF.Cos( Math.Clamp( zoom, 0f, 1f ) * MathF.PI ));
		var authored = Vector3.Lerp( ViewModelOffsetHip, ViewModelOffsetAds, blend );
		return new Vector3( authored.y, -authored.x, authored.z );
	}
	public readonly void ApplyBodyGroups( SkinnedModelRenderer renderer )
	{
		if ( !renderer.IsValid() || BodyGroups is null ) return;
		foreach ( var group in BodyGroups ) renderer.SetBodyGroup( group.Name, group.Choice );
	}
}

public record struct Titanfall2WeaponBodyGroup( string Name, int Choice );
public record struct Titanfall2WeaponMuzzleLayer( string View, string World, string Attachment, bool SkipWhenFullyAds, bool SkipWhenSilenced = false );

static class Titanfall2RetailWeaponEffects
{
	internal static void MuzzleFlash( BaseWeaponModel model, string mountIdent, Titanfall2WeaponPresentation presentation,
		bool firstPerson, bool scoped = false, bool fullyAds = false )
	{
		Spawn( Muzzle( model, presentation, scoped ), mountIdent, firstPerson ? presentation.MuzzleView : presentation.MuzzleWorld, firstPerson );
		if ( !model.Renderer.IsValid() || presentation.MuzzleLayers is null ) return;
		foreach ( var layer in presentation.MuzzleLayers )
		{
			// The retail helper only considers the local view player fully ADSed.
			if ( firstPerson && fullyAds && layer.SkipWhenFullyAds ) continue;
			if ( presentation.Silenced && layer.SkipWhenSilenced ) continue;
			Spawn( model.Renderer.GetAttachmentObject( layer.Attachment ), mountIdent, firstPerson ? layer.View : layer.World, firstPerson );
		}
	}

	internal static GameObject Muzzle( BaseWeaponModel model, Titanfall2WeaponPresentation presentation, bool scoped )
		=> scoped && !string.IsNullOrEmpty( presentation.MuzzleAttachmentScoped ) && model.Renderer.IsValid()
			? model.Renderer.GetAttachmentObject( presentation.MuzzleAttachmentScoped ) ?? model.MuzzleGameObject : model.MuzzleGameObject;

	internal static void Shells( BaseWeaponModel model, string mountIdent, Titanfall2WeaponPresentation presentation, bool firstPerson, bool scoped = false,
		GameObject soundOwner = null )
	{
		var shell = scoped && !string.IsNullOrEmpty( presentation.ShellAttachmentScoped ) && model.Renderer.IsValid()
			? model.Renderer.GetAttachmentObject( presentation.ShellAttachmentScoped ) ?? model.ShellEjectGameObject : model.ShellEjectGameObject;
		Spawn( shell, mountIdent, firstPerson ? presentation.ShellView : presentation.ShellWorld, firstPerson, 3 );
		if ( model.Renderer.IsValid() && !string.IsNullOrEmpty( presentation.Shell2Attachment ) )
			Spawn( model.Renderer.GetAttachmentObject( presentation.Shell2Attachment ), mountIdent,
				firstPerson ? presentation.Shell2View : presentation.Shell2World, firstPerson, 3 );
		Titanfall2DelayedWeaponSound.Queue( soundOwner ?? model.GameObject, mountIdent, presentation.ShellSound,
			presentation.ShellSoundDelay, firstPerson, model.WorldPosition );
	}

	internal static bool Spawn( GameObject anchor, string mountIdent, string effectName, bool firstPerson,
		float lifetime = 2, Vector3? end = null, Transform? startOverride = null )
	{
		if ( Application.IsDedicatedServer || Application.IsHeadless || !anchor.IsValid() || string.IsNullOrEmpty( effectName )
			|| Sandbox.Mounting.Directory.Get( mountIdent ?? "titanfall2" ) is not Titanfall2Mount mount ) return false;
		// Never start an old shot seconds later when the catalog finally finishes indexing.
		if ( !mount.TryPrepareWeaponParticle( effectName, out var definition ) ) return false;
		var go = new GameObject( anchor.Scene, false, effectName );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var startPosition = startOverride?.Position ?? anchor.WorldPosition;
		var startRotation = startOverride?.Rotation ?? anchor.WorldRotation;
		if ( !end.HasValue )
		{
			go.Parent = anchor;
			go.LocalTransform = global::Transform.Zero;
			if ( startOverride is { } pose ) go.WorldTransform = pose;
		}
		else { go.WorldPosition = startPosition; go.WorldRotation = startRotation; }
		var points = go.AddComponent<Titanfall2ParticleControlPoints>();
		if ( end is { } target ) { points.SetControlPoint( 0, startPosition ); points.SetControlPoint( 1, target ); }
		if ( !Titanfall2ParticleFactory.TryCreate( go, mount, definition, out _, out _ ) ) { go.Destroy(); return false; }
		foreach ( var renderer in go.GetComponentsInChildren<ParticleSpriteRenderer>( true ) )
		{
			renderer.RenderOptions.Game = !firstPerson;
			renderer.RenderOptions.Overlay = firstPerson;
			if ( firstPerson )
			{
				renderer.CameraFadeNear = 0; renderer.CameraFadeFar = 0; renderer.DepthFeather = 0;
				// The overlay uses the viewmodel projection. Large energy cards which are
				// sensible in world space can cover the whole sight at arm's length.
				if ( !renderer.FaceVelocity && anchor.Scene.Camera is { } camera && camera.IsValid() &&
					renderer.GetComponent<ParticleEffect>( true ) is { } effect &&
					mount.TryGetParticleDefinition( effect.GameObject.Name, out var layer ) )
				{
					var range = MathF.Max( 1f, Vector3.Dot( camera.WorldRotation.Forward, anchor.WorldPosition - camera.WorldPosition ) );
					var radius = MathF.Max( layer.RadiusMinimum, layer.RadiusMaximum ) * MathF.Abs( renderer.WorldScale.x );
					if ( layer.RadiusScale is { } scale ) radius *= MathF.Max( 1f, MathF.Max( scale.StartScale, scale.EndScale ) );
					renderer.Scale *= Math.Clamp( 0.20f * range / MathF.Max( 0.01f, radius ), 0f, 1f );
				}
			}
		}
		foreach ( var renderer in go.GetComponentsInChildren<ModelRenderer>( true ) )
		{
			renderer.RenderOptions.Game = !firstPerson;
			renderer.RenderOptions.Overlay = firstPerson;
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		}
		foreach ( var renderer in go.GetComponentsInChildren<ParticleModelRenderer>( true ) )
		{
			renderer.RenderOptions.Game = !firstPerson;
			renderer.RenderOptions.Overlay = firstPerson;
		}
		foreach ( var renderer in go.GetComponentsInChildren<Titanfall2ParticleRefractionRenderer>( true ) )
		{ renderer.RenderOptions.Game = !firstPerson; renderer.RenderOptions.Overlay = firstPerson; }
		foreach ( var renderer in go.GetComponentsInChildren<Titanfall2ParticleRopeRenderer>( true ) )
		{ renderer.RenderGame = !firstPerson; renderer.RenderOverlay = firstPerson; }
		var cleanup = go.AddComponent<TemporaryEffect>();
		cleanup.DestroyAfterSeconds = lifetime;
		cleanup.WaitForChildEffects = false;
		go.Enabled = true;
		return true;
	}
}
