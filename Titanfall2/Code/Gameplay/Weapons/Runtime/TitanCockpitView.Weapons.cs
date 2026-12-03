using Chassis = Titanfall2TitanKit.Chassis;

/// <summary>Pure geometry rules for piloted Titan 1P muzzle resolution and eye-to-barrel cover clearance.</summary>
internal static class Titanfall2TitanMuzzleRules
{
	// Retail Titan 1P POV weapons (atpov_*.mdl) are authored at full Titan scale;
	// Predator Cannon and Plasma Railgun barrels extend ~180u forward (~275u from CAMERA_BASE in bind pose).
	internal const float MaxFirstPersonMuzzleDistance = 320f;
	internal static readonly Vector3 FallbackPrimaryOffset = new( 120f, -24f, -18f );
	internal static readonly Vector3 FallbackRightPodOffset = new( 52f, -26f, 16f );
	internal static readonly Vector3 FallbackLeftPodOffset = new( 52f, 26f, 16f );

	internal static Vector3 ComputeFallbackFirstPersonMuzzle( Transform eye, Vector3 localOffset ) =>
		eye.Position + eye.Rotation * localOffset;

	internal static Vector3 ResolveClearedMuzzleOrigin(
		Vector3 eyePosition,
		Vector3 candidateMuzzle,
		float maxOffsetDistance,
		bool clearanceHit,
		bool clearanceStartedSolid,
		Vector3 clearanceEnd,
		Vector3 clearanceNormal )
	{
		if ( !eyePosition.IsFinite ) return candidateMuzzle;
		if ( !candidateMuzzle.IsFinite || candidateMuzzle.Distance( eyePosition ) > maxOffsetDistance )
			return eyePosition;
		if ( clearanceStartedSolid ) return eyePosition;
		if ( clearanceHit )
		{
			var pullBack = clearanceNormal.IsFinite && clearanceNormal.LengthSquared > 0.01f
				? clearanceNormal.Normal * 0.5f
				: Vector3.Zero;
			return clearanceEnd + pullBack;
		}
		return candidateMuzzle;
	}

	internal static Vector3 ResolveConvergedDirection( Vector3 eyeForward, Vector3 origin, Vector3 targetPoint )
	{
		var fallback = eyeForward.IsFinite && eyeForward.LengthSquared > 0.0001f ? eyeForward.Normal : Vector3.Forward;
		if ( !origin.IsFinite || !targetPoint.IsFinite ) return fallback;
		var delta = targetPoint - origin;
		if ( delta.LengthSquared <= 1f || Vector3.Dot( delta, fallback ) <= 0f ) return fallback;
		return delta.Normal;
	}
}

public sealed partial class Titanfall2TitanCockpitView
{
	const string TitanSwordViewModel = "models/weapons/titan_sword/atpov_titan_sword.mdl";
	const int MaxQueuedTracers = 12;

	public bool IsWeaponShowing => _weaponRenderer.IsValid() && _weaponRenderer.RenderOptions.Overlay;
	public bool IsArmsShowing => _armsRenderer.IsValid() && _armsRenderer.RenderOptions.Overlay;

	GameObject _weaponVisual;
	SkinnedModelRenderer _weaponRenderer;
	GameObject _armsVisual;
	SkinnedModelRenderer _armsRenderer;
	Titanfall2PilotAnimationPlayer _weaponAnimation;
	string _requestedWeaponPath;
	string _requestedArmsPath;
	TimeUntil _weaponRetry;
	HashSet<string> _weaponClips = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Titanfall2PilotViewData.ClipEvent[]> _weaponEventsByClip = new( StringComparer.OrdinalIgnoreCase );
	readonly List<GameObject> _weaponStateParticles = [];
	readonly List<(string Effect, string Attachment, bool IsReload)> _pendingWeaponStateParticles = [];
	readonly List<Vector3> _pendingFirstPersonTracers = [];
	string _weaponAction;
	TimeUntil _weaponActionEnds;
	float _weaponEventCursor = -0.001f;
	bool _wasAiming;
	bool _weaponFullyAds;
	bool _pendingFirstPersonMuzzle;
	bool _pendingFirstPersonShell;
	bool? _pendingPowerShotMuzzle;
	int _lastShotSerial = -1;
	GameObject _legionGunShieldFp;
	Titanfall2ParticleControlPoints _legionGunShieldFpPoints;
	GameObject _legionPowerShotGlowFp;

	internal bool IsShowingFirstPersonGunShield =>
		_legionGunShieldFp.IsValid() && _weaponRenderer.IsValid() && _weaponRenderer.RenderOptions.Overlay;

	readonly Titanfall2PilotCameraAnchor _weaponCameraAnchor = new( "CAMERA_BASE" );
	Titanfall2PilotCameraAnchor _weaponMuzzleAnchor;
	string _weaponMuzzleAnchorName;

	internal static string SourceArmsModel( Chassis chassis ) => Titanfall2TitanChassisCatalog.Get( chassis ).ArmsModel;

	internal static string ResolveWeaponViewModelPath( string mountIdent, string explicitViewModel, string gunModelPath, bool swordCore )
	{
		var ident = string.IsNullOrWhiteSpace( mountIdent ) ? "titanfall2" : mountIdent;
		if ( swordCore ) return $"mount://{ident}/{TitanSwordViewModel}.titanpov.vmdl";
		if ( !string.IsNullOrWhiteSpace( explicitViewModel ) ) return explicitViewModel;

		var source = gunModelPath?.ToLowerInvariant() switch
		{
			{ } p when p.Contains( "xo16" ) => "models/weapons/titan_xo16_shorty/atpov_xo16shorty.mdl",
			{ } p when p.Contains( "predator" ) => "models/weapons/titan_predator/atpov_titan_predator.mdl",
			{ } p when p.Contains( "particle_accelerator" ) => "models/weapons/titan_particle_accelerator/atpov_titan_particle_accelerator.mdl",
			{ } p when p.Contains( "leadwall" ) || p.Contains( "triple_threat" ) => "models/weapons/titan_triple_threat/atpov_titan_triple_threat.mdl",
			{ } p when p.Contains( "sniper" ) => "models/weapons/atpov_titan_sniper_rifle/atpov_titan_sniper_rifle.mdl",
			{ } p when p.Contains( "40mm" ) => "models/weapons/thr_40mm/atpov_thr_40mm.mdl",
			{ } p when p.Contains( "meteor" ) || p.Contains( "thermite_launcher" ) => "models/weapons/titan_thermite_launcher/atpov_titan_thermite_launcher.mdl",
			{ } p when p.Contains( "sword" ) => TitanSwordViewModel,
			_ => null
		};
		return source is null ? null : $"mount://{ident}/{source}.titanpov.vmdl";
	}

	internal GameObject FirstPersonMuzzleObject( Titanfall2Npc actor )
	{
		if ( !_weaponRenderer.IsValid() ) return null;
		var presentation = actor?.WeaponPresentation ?? default;
		if ( !string.IsNullOrEmpty( presentation.MuzzleAttachment )
			&& _weaponRenderer.GetAttachmentObject( presentation.MuzzleAttachment ) is { IsValid: true } explicitMuzzle )
			return explicitMuzzle;
		return _weaponRenderer.GetAttachmentObject( "muzzle_flash" )
			?? _weaponRenderer.GetAttachmentObject( "muzzle" );
	}

	internal bool TryGetFirstPersonPrimaryMuzzle( Titanfall2Npc actor, Transform eyePose, out Vector3 position, out Rotation rotation )
	{
		position = default;
		rotation = Rotation.Identity;
		if ( !_weaponRenderer.IsValid() || !eyePose.Position.IsFinite ) return false;

		if ( _weaponCameraAnchor.TryRead( _weaponRenderer, out var localCamera ) && localCamera.Position.IsFinite
			&& TryReadPrimaryMuzzleAnchor( actor, out var localMuzzle ) && localMuzzle.Position.IsFinite )
		{
			var rel = localCamera.ToLocal( localMuzzle );
			var world = eyePose.ToWorld( rel );
			if ( world.Position.IsFinite )
			{
				position = world.Position;
				rotation = world.Rotation;
				return true;
			}
		}

		if ( FirstPersonMuzzleObject( actor ) is { IsValid: true } muzzle && muzzle.WorldPosition.IsFinite )
		{
			position = muzzle.WorldPosition;
			rotation = muzzle.WorldRotation;
			return true;
		}
		return false;
	}

	bool TryReadPrimaryMuzzleAnchor( Titanfall2Npc actor, out Transform localMuzzle )
	{
		localMuzzle = default;
		if ( !_weaponRenderer.IsValid() || _weaponRenderer.Model is not { } model ) return false;
		var presentation = actor?.WeaponPresentation ?? default;
		string[] candidates = [presentation.MuzzleAttachment, "muzzle_flash", "muzzle"];
		string resolved = null;
		foreach ( var name in candidates )
		{
			if ( string.IsNullOrEmpty( name ) ) continue;
			if ( model.Attachments.Get( name ) is not null ) { resolved = name; break; }
		}
		if ( resolved is null ) return false;
		if ( _weaponMuzzleAnchor is null || !string.Equals( _weaponMuzzleAnchorName, resolved, StringComparison.OrdinalIgnoreCase ) )
		{
			_weaponMuzzleAnchor = new Titanfall2PilotCameraAnchor( resolved, fallbackToCameraBase: false );
			_weaponMuzzleAnchorName = resolved;
		}
		return _weaponMuzzleAnchor.TryRead( _weaponRenderer, out localMuzzle );
	}

	internal bool QueueFirstPersonTracer( Vector3 target )
	{
		if ( !_weaponRenderer.IsValid() || !target.IsFinite ) return false;
		if ( _pendingFirstPersonTracers.Count >= MaxQueuedTracers )
			_pendingFirstPersonTracers.RemoveAt( 0 );
		_pendingFirstPersonTracers.Add( target );
		return true;
	}

	internal void QueuePowerShotMuzzle( bool longRange ) => _pendingPowerShotMuzzle = longRange;

	void UpdateWeaponAndArmsResource( Titanfall2Npc actor, Chassis chassis, bool swordCore )
	{
		var weaponPath = ResolveWeaponViewModelPath( actor.MountIdent, actor.ViewModelPath, actor.GunModelPath, swordCore );
		var armsSource = SourceArmsModel( chassis );
		var armsPath = armsSource is null ? null : $"mount://{actor.MountIdent}/{armsSource}.visual.vmdl";
		if ( weaponPath != _requestedWeaponPath || armsPath != _requestedArmsPath )
		{
			ClearWeaponVisual();
			_requestedWeaponPath = weaponPath;
			_requestedArmsPath = armsPath;
			_weaponRetry = 0;
		}
		if ( weaponPath is null || _weaponRenderer.IsValid() || _weaponRetry > 0 ) return;
		_weaponRetry = 3;
		CreateWeaponVisual( weaponPath, armsPath, actor );
	}

	void CreateWeaponVisual( string weaponPath, string armsPath, Titanfall2Npc actor )
	{
		var weaponModel = Titanfall2GameplayVisuals.GetModel( weaponPath );
		if ( weaponModel is null || weaponModel.IsError ) return;

		_weaponVisual = new GameObject( Scene, false, "TF2 Titan weapon POV" );
		_weaponVisual.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Absolute;
		_weaponVisual.Tags.Add( "firstperson", "viewmodel" );
		_weaponRenderer = _weaponVisual.AddComponent<SkinnedModelRenderer>();
		_weaponRenderer.Model = weaponModel;
		_weaponRenderer.UseAnimGraph = false;
		_weaponRenderer.CreateAttachments = true;
		_weaponRenderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		_weaponRenderer.RenderOptions.Game = false;
		_weaponRenderer.RenderOptions.Overlay = false;
		_weaponRenderer.Sequence.Blending = true;
		actor.WeaponPresentation.ApplyBodyGroups( _weaponRenderer );

		_weaponClips = new HashSet<string>( weaponModel.AnimationNames, StringComparer.OrdinalIgnoreCase );
		_weaponAction = null;
		_weaponEventCursor = -0.001f;
		LoadWeaponEvents( weaponModel );
		LoadWeaponReloadPresentation( weaponModel, actor );
		_wasAiming = false;
		_weaponFullyAds = false;
		_lastShotSerial = actor.ShotSerial;

		if ( !string.IsNullOrWhiteSpace( armsPath )
			&& Titanfall2GameplayVisuals.GetModel( armsPath ) is { IsError: false } armsModel )
		{
			_armsVisual = new GameObject( _weaponVisual, false, "TF2 Titan arms POV" );
			_armsVisual.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			_armsVisual.Tags.Add( "firstperson", "viewmodel" );
			_armsRenderer = _armsVisual.AddComponent<SkinnedModelRenderer>();
			_armsRenderer.Model = armsModel;
			_armsRenderer.UseAnimGraph = false;
			_armsRenderer.BoneMergeTarget = _weaponRenderer;
			_armsRenderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			_armsRenderer.RenderOptions.Game = false;
			_armsRenderer.RenderOptions.Overlay = false;
			_armsVisual.Enabled = true;
		}

		_weaponVisual.Enabled = true;
		TryAttachContinuousAdsPlayer( weaponModel, weaponPath );
		PlayWeaponClip( _weaponClips.Contains( Titanfall2PilotViewModel.Draw )
			? Titanfall2PilotViewModel.Draw
			: Titanfall2PilotViewModel.Idle, restart: true );
	}

	void TryAttachContinuousAdsPlayer( Model weaponModel, string weaponPath )
	{
		_weaponAnimation?.Dispose();
		_weaponAnimation = null;
		if ( weaponModel.GetData<Titanfall2PilotViewData>() is not { ContinuousAds: true } viewData ) return;
		try
		{
			_weaponAnimation = new Titanfall2PilotAnimationPlayer( _weaponRenderer, viewData );
		}
		catch ( Exception error )
		{
			_weaponRenderer.UseAnimGraph = false;
			Titanfall2Log.Warning( $"TF2 continuous Titan ADS unavailable for '{weaponPath}': {error.Message}" );
		}
	}

	void LoadWeaponEvents( Model model )
	{
		_weaponEventsByClip.Clear();
		if ( model.GetData<Titanfall2PilotViewData>() is not { Events.Length: > 0 } data ) return;
		foreach ( var group in data.Events.GroupBy( e => e.Clip, StringComparer.OrdinalIgnoreCase ) )
			_weaponEventsByClip[group.Key] = group.OrderBy( e => e.Cycle ).ToArray();
	}

	bool WeaponClipHasEvent( string clip, Titanfall2PilotViewData.EventKind kind ) =>
		!string.IsNullOrEmpty( clip ) && _weaponEventsByClip.TryGetValue( clip, out var events )
		&& events.Any( e => e.Kind == kind );

	void UpdateWeaponAnimation( Titanfall2Npc actor, Titanfall2TitanKit kit, Titanfall2TitanCore core )
	{
		if ( !_weaponRenderer.IsValid() || !_weaponRenderer.SceneModel.IsValid() ) return;

		var shotSerial = actor.ShotSerial;
		var fired = _lastShotSerial >= 0 && shotSerial != _lastShotSerial;
		_lastShotSerial = shotSerial;

		var zoom = kit.IsValid() ? Math.Clamp( kit.PrimaryZoomFraction, 0f, 1f ) : 0f;
		var aiming = zoom > 0.25f && core is not { SwordCoreActive: true };
		_weaponFullyAds = zoom >= 0.95f && core is not { SwordCoreActive: true };
		var reloading = actor.Reloading && core is not { BlocksPrimary: true } && kit is not { RoninArcWavePresenting: true };
		var sprinting = Seat.IsSprinting && !aiming;
		if ( _weaponReloadPrewarm is { Finished: false, Cancelled: false } ) _weaponReloadMount?.PumpWeaponPrewarm();

		_weaponAnimation?.SetZoom( core is { SwordCoreActive: true } ? 0f : zoom );

		if ( fired )
		{
			_recoilPitch = MathF.Min( 3.2f, _recoilPitch + 1.15f );
			_recoilKick = MathF.Min( 3.6f, _recoilKick + 1.4f );
		}

		// The host can publish both the last shot and the automatic reload together.
		// Keep the shot's muzzle/casing/recoil queued for PostCameraSetup, but never let its animation hide the reload.
		if ( reloading )
		{
			if ( fired && core is not { SwordCoreActive: true } )
			{
				_pendingFirstPersonMuzzle = true;
				_pendingFirstPersonShell = !string.IsNullOrEmpty( actor.WeaponPresentation.ShellView );
			}
			TickWeaponReloadPresentation( actor, actor.ActiveTitanReload );
			_wasAiming = aiming;
			return;
		}

		var finishedReload = _weaponReloadClip is not null;
		if ( _weaponReloadSerial != 0 )
		{
			if ( !actor.Reloading && actor.Rounds >= actor.MagazineSize ) FlushWeaponReloadEvents( actor );
			StopWeaponReloadPresentation();
		}

		if ( fired )
		{
			var fireClip = _weaponAnimation is null && aiming && _weaponClips.Contains( Titanfall2PilotViewModel.AdsFire )
				? Titanfall2PilotViewModel.AdsFire
				: Titanfall2PilotViewModel.Fire;
			PlayWeaponClip( fireClip, restart: true );
			if ( core is not { SwordCoreActive: true } )
			{
				if ( !WeaponClipHasEvent( fireClip, Titanfall2PilotViewData.EventKind.MuzzleFlash ) )
					_pendingFirstPersonMuzzle = true;
				if ( !WeaponClipHasEvent( fireClip, Titanfall2PilotViewData.EventKind.ShellEject )
					&& !string.IsNullOrEmpty( actor.WeaponPresentation.ShellView ) )
					_pendingFirstPersonShell = true;
			}
		}
		else if ( finishedReload )
		{
			PlayWeaponClip( Titanfall2PilotViewModel.Idle, restart: false );
		}
		else if ( _weaponAction == Titanfall2PilotViewModel.Sprint && !sprinting && !aiming
			&& _weaponClips.Contains( Titanfall2PilotViewModel.SprintRaise ) )
		{
			PlayWeaponClip( Titanfall2PilotViewModel.SprintRaise, restart: true );
		}
		else if ( _weaponAction != Titanfall2PilotViewModel.Draw
			&& _weaponAction != Titanfall2PilotViewModel.Fire
			&& _weaponAction != Titanfall2PilotViewModel.AdsFire )
		{
			if ( _weaponAnimation is null && aiming != _wasAiming )
			{
				var transitionClip = aiming ? Titanfall2PilotViewModel.AdsIn : Titanfall2PilotViewModel.AdsOut;
				if ( _weaponClips.Contains( transitionClip ) )
					PlayWeaponClip( transitionClip, restart: false );
			}
			else if ( _weaponActionEnds <= 0 )
			{
				var steady = _weaponAnimation is null && aiming && _weaponClips.Contains( Titanfall2PilotViewModel.AdsIdle )
					? Titanfall2PilotViewModel.AdsIdle
					: sprinting && _weaponClips.Contains( Titanfall2PilotViewModel.Sprint )
						? Titanfall2PilotViewModel.Sprint
						: Titanfall2PilotViewModel.Idle;
				if ( _weaponAction != steady ) PlayWeaponClip( steady, restart: false );
			}
		}
		else if ( _weaponActionEnds <= 0 )
		{
			var steady = _weaponAnimation is null && aiming && _weaponClips.Contains( Titanfall2PilotViewModel.AdsIdle )
				? Titanfall2PilotViewModel.AdsIdle
				: Titanfall2PilotViewModel.Idle;
			PlayWeaponClip( steady, restart: false );
		}

		_weaponAnimation?.ApplyParameters();
		DispatchWeaponEvents( actor, suppressShotCues: core is { SwordCoreActive: true } );
		_wasAiming = aiming;
	}

	void PlayWeaponClip( string clip, bool restart )
	{
		if ( !_weaponRenderer.IsValid() || !_weaponRenderer.SceneModel.IsValid() ) return;
		if ( !_weaponClips.Contains( clip ) ) clip = Titanfall2PilotViewModel.Idle;
		if ( !_weaponClips.Contains( clip ) ) return;

		var looping = clip is Titanfall2PilotViewModel.Idle or Titanfall2PilotViewModel.AdsIdle or Titanfall2PilotViewModel.Sprint;
		if ( _weaponAnimation is not null )
		{
			if ( !restart && _weaponAction == clip ) return;
			_weaponAnimation.Play( clip );
			_weaponAction = clip;
			_weaponEventCursor = -0.001f;
			_weaponActionEnds = looping ? 0f : MathF.Max( 0.05f, _weaponAnimation.Duration( clip ) );
			return;
		}

		var seq = _weaponRenderer.Sequence;
		if ( !restart && _weaponAction == clip && seq.Name == clip ) return;

		seq.Name = clip;
		seq.Looping = looping;
		seq.Time = 0;
		seq.PlaybackRate = 1f;
		_weaponAction = clip;
		_weaponEventCursor = -0.001f;
		_weaponActionEnds = looping ? 0f : MathF.Max( 0.05f, seq.Duration );
	}

	float CurrentWeaponCycle()
	{
		if ( _weaponAnimation is not null )
			return _weaponAction is Titanfall2PilotViewModel.Fire or Titanfall2PilotViewModel.AdsFire
				? _weaponAnimation.FireCycle
				: _weaponAnimation.ActionCycle;
		return _weaponRenderer.IsValid() ? _weaponRenderer.Sequence.TimeNormalized : 0f;
	}

	void DispatchWeaponEvents( Titanfall2Npc actor, bool suppressShotCues )
	{
		if ( string.IsNullOrEmpty( _weaponAction )
			|| _weaponAction is Titanfall2PilotViewModel.Reload or Titanfall2PilotViewModel.EmptyReload
			|| !_weaponEventsByClip.TryGetValue( _weaponAction, out var events ) )
			return;

		var cycle = Math.Clamp( CurrentWeaponCycle(), 0f, 1f );
		foreach ( var evt in events )
		{
			if ( evt.Cycle <= _weaponEventCursor || evt.Cycle > cycle ) continue;
			switch ( evt.Kind )
			{
				case Titanfall2PilotViewData.EventKind.MuzzleFlash:
					if ( !suppressShotCues ) _pendingFirstPersonMuzzle = true;
					break;
				case Titanfall2PilotViewData.EventKind.ShellEject:
					if ( !suppressShotCues ) _pendingFirstPersonShell = true;
					break;
				case Titanfall2PilotViewData.EventKind.Sound:
					Titanfall2GameplayVisuals.PlayViewSound( Scene, actor.MountIdent, evt.Options,
						Scene.Camera?.WorldPosition ?? actor.WorldPosition );
					break;
				case Titanfall2PilotViewData.EventKind.CreateParticle:
					if ( TryReadReloadParticle( evt.Options, out var effect, out var attachment ) )
						_pendingWeaponStateParticles.Add( (effect, attachment, IsReload: false) );
					break;
				case Titanfall2PilotViewData.EventKind.StopParticle:
					var name = evt.Options?.Split( ' ', StringSplitOptions.RemoveEmptyEntries ).FirstOrDefault();
					if ( string.IsNullOrEmpty( name ) ) break;
					_pendingWeaponStateParticles.RemoveAll( p => !p.IsReload && p.Effect.Equals( name, StringComparison.OrdinalIgnoreCase ) );
					foreach ( var active in _weaponStateParticles )
						if ( active.IsValid() && active.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) )
							active.Destroy();
					_weaponStateParticles.RemoveAll( p => !p.IsValid() );
					break;
				case Titanfall2PilotViewData.EventKind.AddParticleControlPoint:
					if ( Titanfall2.Formats.Titanfall2AnimEventCodec.TryDecode(
						new Titanfall2.Formats.Titanfall2Mdl53Reader.EventInfo { Name = "AE_CL_ADD_PARTICLE_EFFECT_CP", Cycle = evt.Cycle, Options = evt.Options },
						out var cp ) && _weaponRenderer.IsValid() && !string.IsNullOrWhiteSpace( cp.AttachmentName ) )
					{
						var anchor = _weaponRenderer.GetAttachmentObject( cp.AttachmentName );
						if ( anchor.IsValid() )
							foreach ( var active in _weaponStateParticles )
								if ( active.IsValid() && active.Name.Equals( cp.PrimaryToken, StringComparison.OrdinalIgnoreCase ) )
									active.GetOrAddComponent<Titanfall2WeaponParticleFollow>().Set( cp.Index, anchor );
					}
					break;
			}
		}
		_weaponEventCursor = cycle;
	}

	/// <summary>
	/// Spawns queued 1P muzzle flashes, shells, Power Shot flashes, state particles, and tracers
	/// strictly after PostCameraSetup has positioned the viewmodel for the current frame.
	/// </summary>
	void FlushPendingWeaponEffects( Titanfall2Npc actor, Transform viewModelCamera )
	{
		if ( !_weaponRenderer.IsValid() || !actor.IsValid() ) return;
		var presentation = actor.WeaponPresentation;
		var muzzle = FirstPersonMuzzleObject( actor );

		if ( _pendingWeaponStateParticles.Count > 0 )
		{
			foreach ( var pending in _pendingWeaponStateParticles )
			{
				var particle = Titanfall2WeaponStateEffects.Spawn( _weaponRenderer, actor.MountIdent, pending.Effect, pending.Attachment, firstPerson: true );
				if ( !particle.IsValid() ) continue;
				if ( pending.IsReload ) _weaponReloadParticles.Add( particle );
				else _weaponStateParticles.Add( particle );
			}
			_pendingWeaponStateParticles.Clear();
		}

		if ( _pendingFirstPersonMuzzle )
		{
			_pendingFirstPersonMuzzle = false;
			if ( muzzle.IsValid() )
			{
				var effectName = !string.IsNullOrEmpty( presentation.MuzzleView )
					? presentation.MuzzleView
					: presentation.MuzzleWorld;
				if ( !string.IsNullOrEmpty( effectName ) )
					Titanfall2RetailWeaponEffects.Spawn( muzzle, actor.MountIdent, effectName, firstPerson: true, lifetime: 0.45f );
			}
			if ( presentation.MuzzleLayers is not null )
			{
				foreach ( var layer in presentation.MuzzleLayers )
				{
					if ( _weaponFullyAds && layer.SkipWhenFullyAds ) continue;
					if ( presentation.Silenced && layer.SkipWhenSilenced ) continue;
					var layerAnchor = _weaponRenderer.GetAttachmentObject( layer.Attachment ) ?? muzzle;
					var layerEffect = !string.IsNullOrEmpty( layer.View ) ? layer.View : layer.World;
					if ( layerAnchor.IsValid() && !string.IsNullOrEmpty( layerEffect ) )
						Titanfall2RetailWeaponEffects.Spawn( layerAnchor, actor.MountIdent, layerEffect, firstPerson: true, lifetime: 0.45f );
				}
			}
		}

		if ( _pendingPowerShotMuzzle is { } longRange )
		{
			_pendingPowerShotMuzzle = null;
			if ( muzzle.IsValid() )
				Titanfall2RetailWeaponEffects.Spawn( muzzle, actor.MountIdent,
					Titanfall2TitanSkillEffects.PowerShotMuzzle( longRange, firstPerson: true ),
					firstPerson: true, lifetime: 0.6f );
		}

		if ( _pendingFirstPersonShell )
		{
			_pendingFirstPersonShell = false;
			var shellName = string.IsNullOrEmpty( presentation.ShellAttachment ) ? "shell" : presentation.ShellAttachment;
			var shellPort = _weaponRenderer.GetAttachmentObject( shellName ) ?? _weaponRenderer.GetAttachmentObject( "shell" );
			if ( shellPort.IsValid() && !string.IsNullOrEmpty( presentation.ShellView ) )
				Titanfall2RetailWeaponEffects.Spawn( shellPort, actor.MountIdent, presentation.ShellView, firstPerson: true, lifetime: 0.9f );
			if ( !string.IsNullOrEmpty( presentation.Shell2Attachment )
				&& _weaponRenderer.GetAttachmentObject( presentation.Shell2Attachment ) is { IsValid: true } shell2Port
				&& !string.IsNullOrEmpty( presentation.Shell2View ) )
				Titanfall2RetailWeaponEffects.Spawn( shell2Port, actor.MountIdent, presentation.Shell2View, firstPerson: true, lifetime: 0.9f );
			Titanfall2DelayedWeaponSound.Queue( actor.GameObject, actor.MountIdent, presentation.ShellSound,
				presentation.ShellSoundDelay, firstPerson: true, Scene.Camera?.WorldPosition ?? actor.WorldPosition );
		}

		if ( _pendingFirstPersonTracers.Count > 0 )
		{
			var tracerEffect = !string.IsNullOrWhiteSpace( presentation.TracerView )
				? presentation.TracerView
				: presentation.TracerWorld;
			if ( muzzle.IsValid() && !string.IsNullOrEmpty( tracerEffect ) )
			{
				Transform? startOverride = TryGetFirstPersonPrimaryMuzzle( actor, viewModelCamera, out var tracerPos, out var tracerRot )
					? new Transform( tracerPos, tracerRot )
					: null;
				foreach ( var target in _pendingFirstPersonTracers )
					Titanfall2RetailWeaponEffects.Spawn( muzzle, actor.MountIdent, tracerEffect, firstPerson: false, lifetime: 0.5f, end: target, startOverride: startOverride );
			}
			_pendingFirstPersonTracers.Clear();
		}

		UpdateLegionFirstPersonEffects( actor, muzzle );
	}

	void UpdateLegionFirstPersonEffects( Titanfall2Npc actor, GameObject fallbackMuzzle )
	{
		var kit = actor.GetComponent<Titanfall2TitanKit>();
		var gunShieldActive = kit is { Kit: Chassis.Legion, GuardRemaining: > 0f, GunShieldHealth: > 0f };
		if ( gunShieldActive )
		{
			if ( !_legionGunShieldFp.IsValid() )
			{
				var anchor = _weaponRenderer.GetAttachmentObject( "gun_shield_fp" )
					?? _weaponRenderer.GetAttachmentObject( "gun_shield" )
					?? fallbackMuzzle;
				if ( anchor.IsValid() )
				{
					var fraction = kit.GunShieldHealth / Titanfall2TitanDefense.GunShieldHealth;
					_legionGunShieldFp = SpawnFirstPersonOverlayParticle( anchor, actor.MountIdent, "P_titan_gun_shield_FP",
						Titanfall2DefensePresentation.ChargeColor( fraction ), out _legionGunShieldFpPoints );
				}
			}
			if ( _legionGunShieldFpPoints.IsValid() )
			{
				var fraction = kit.GunShieldHealth / Titanfall2TitanDefense.GunShieldHealth;
				_legionGunShieldFpPoints.SetControlPoint( 1, Titanfall2DefensePresentation.ChargeColor( fraction ) );
			}
		}
		else if ( _legionGunShieldFp.IsValid() )
		{
			_legionGunShieldFp.Destroy();
			_legionGunShieldFp = null;
			_legionGunShieldFpPoints = null;
		}

		var powerShotGlowing = kit is { IsLegionPowerShotCharging: true, LegionSpinReady: true };
		if ( powerShotGlowing )
		{
			if ( !_legionPowerShotGlowFp.IsValid() )
			{
				var anchor = _weaponRenderer.GetAttachmentObject( "fx_barrel" ) ?? fallbackMuzzle;
				if ( anchor.IsValid() )
					_legionPowerShotGlowFp = SpawnFirstPersonOverlayParticle( anchor, actor.MountIdent, "P_predator_barrel_blur_glow_FP", null, out _ );
			}
		}
		else if ( _legionPowerShotGlowFp.IsValid() )
		{
			_legionPowerShotGlowFp.Destroy();
			_legionPowerShotGlowFp = null;
		}
	}

	static GameObject SpawnFirstPersonOverlayParticle( GameObject anchor, string mountIdent, string effectName, Vector3? controlPoint1, out Titanfall2ParticleControlPoints points )
	{
		points = null;
		if ( !anchor.IsValid() || string.IsNullOrEmpty( effectName ) ) return null;
		if ( Sandbox.Mounting.Directory.Get( mountIdent ?? "titanfall2" ) is not Titanfall2Mount mount ) return null;
		if ( !mount.TryPrepareWeaponParticle( effectName, out var definition ) ) return null;

		var go = new GameObject( anchor, false, effectName );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.LocalTransform = global::Transform.Zero;
		points = go.AddComponent<Titanfall2ParticleControlPoints>();
		if ( controlPoint1 is { } cp1 ) points.SetControlPoint( 1, cp1 );
		if ( !Titanfall2ParticleFactory.TryCreate( go, mount, definition, out _, out _ ) )
		{
			go.Destroy();
			points = null;
			return null;
		}
		foreach ( var renderer in go.GetComponentsInChildren<ParticleSpriteRenderer>( true ) )
		{
			renderer.RenderOptions.Game = false;
			renderer.RenderOptions.Overlay = true;
			renderer.CameraFadeNear = 0f;
			renderer.CameraFadeFar = 0f;
			renderer.DepthFeather = 0f;
		}
		foreach ( var renderer in go.GetComponentsInChildren<ParticleModelRenderer>( true ) )
		{
			renderer.RenderOptions.Game = false;
			renderer.RenderOptions.Overlay = true;
		}
		foreach ( var renderer in go.GetComponentsInChildren<Titanfall2ParticleRefractionRenderer>( true ) )
		{
			renderer.RenderOptions.Game = false;
			renderer.RenderOptions.Overlay = true;
		}
		foreach ( var renderer in go.GetComponentsInChildren<Titanfall2ParticleRopeRenderer>( true ) )
		{
			renderer.RenderGame = false;
			renderer.RenderOverlay = true;
		}
		go.Enabled = true;
		return go;
	}

	void ClearWeaponVisual()
	{
		ClearWeaponReloadPresentation();
		if ( _legionGunShieldFp.IsValid() ) _legionGunShieldFp.Destroy();
		_legionGunShieldFp = null;
		_legionGunShieldFpPoints = null;
		if ( _legionPowerShotGlowFp.IsValid() ) _legionPowerShotGlowFp.Destroy();
		_legionPowerShotGlowFp = null;
		_weaponAnimation?.Dispose();
		_weaponAnimation = null;
		foreach ( var particle in _weaponStateParticles ) if ( particle.IsValid() ) particle.Destroy();
		_weaponStateParticles.Clear();
		_pendingWeaponStateParticles.Clear();
		_pendingFirstPersonTracers.Clear();
		_pendingFirstPersonMuzzle = false;
		_pendingFirstPersonShell = false;
		_pendingPowerShotMuzzle = null;
		if ( _armsVisual.IsValid() ) _armsVisual.Destroy();
		if ( _weaponVisual.IsValid() ) _weaponVisual.Destroy();
		_armsVisual = null;
		_armsRenderer = null;
		_weaponVisual = null;
		_weaponRenderer = null;
		_weaponMuzzleAnchor = null;
		_weaponMuzzleAnchorName = null;
		_requestedWeaponPath = null;
		_requestedArmsPath = null;
		_weaponClips.Clear();
		_weaponEventsByClip.Clear();
		_weaponAction = null;
		_weaponEventCursor = -0.001f;
		_weaponRetry = 0;
		_lastShotSerial = -1;
	}
}
