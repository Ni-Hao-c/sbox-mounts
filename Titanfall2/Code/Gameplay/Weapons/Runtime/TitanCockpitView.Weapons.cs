using Chassis = Titanfall2TitanKit.Chassis;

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

	readonly Titanfall2PilotCameraAnchor _weaponCameraAnchor = new( "CAMERA_BASE" );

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
			}
		}
		_weaponEventCursor = cycle;
	}

	/// <summary>
	/// Spawns queued 1P muzzle flashes, shells, Power Shot flashes, state particles, and tracers
	/// strictly after PostCameraSetup has positioned the viewmodel for the current frame.
	/// </summary>
	void FlushPendingWeaponEffects( Titanfall2Npc actor )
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
				foreach ( var target in _pendingFirstPersonTracers )
					Titanfall2RetailWeaponEffects.Spawn( muzzle, actor.MountIdent, tracerEffect, firstPerson: false, lifetime: 0.5f, end: target );
			}
			_pendingFirstPersonTracers.Clear();
		}
	}

	void ClearWeaponVisual()
	{
		ClearWeaponReloadPresentation();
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
