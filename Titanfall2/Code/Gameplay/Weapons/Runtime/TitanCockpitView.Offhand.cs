using Chassis = Titanfall2TitanKit.Chassis;

public sealed partial class Titanfall2TitanCockpitView
{
	enum OffhandPhase { None, Drawing, Active, Holstering }

	readonly Titanfall2TitanFirstPersonRig _offhandRig = new();
	readonly Dictionary<string, Model> _offhandModelCache = new( StringComparer.OrdinalIgnoreCase );
	readonly List<GameObject> _offhandSustainedFx = [];
	readonly List<Titanfall2ParticleControlPoints> _offhandSustainedPoints = [];

	HashSet<string> _offhandClips = new( StringComparer.OrdinalIgnoreCase );
	Titanfall2TitanOffhandKind _offhandKind;
	Titanfall2TitanOffhandProfile _offhandProfile;
	OffhandPhase _offhandPhase;
	TimeUntil _offhandPhaseEnds;
	bool _offhandIsSustained;
	bool _offhandSustainedFxBuilt;
	bool _offhandCoreWasCharging;

	Titanfall2TitanOffhandKind _burstKind;
	TimeUntil _burstUntil;
	bool _pendingOffhandBurstFx;
	bool _pendingOffhandAlternate;
	string _pendingOffhandCustomFx;
	int _meleeSwingSequence;

	internal bool IsShowingFirstPersonDefense =>
		IsShowingFirstPersonGunShield
		|| (_offhandRig.IsOverlayVisible
			&& _offhandKind is Titanfall2TitanOffhandKind.IonVortex or Titanfall2TitanOffhandKind.ScorchThermalShield);

	internal bool OffhandHolstersPrimary =>
		_offhandRig.IsOverlayVisible
		&& _offhandProfile is { HolsterPrimary: true };

	internal bool TryGetFirstPersonOffhandMuzzle( out Vector3 position, out Rotation rotation ) =>
		TryGetFirstPersonOffhandMuzzle( out position, out rotation, alternate: false );

	internal bool TryGetFirstPersonOffhandMuzzle( out Vector3 position, out Rotation rotation, bool alternate )
	{
		position = default;
		rotation = Rotation.Identity;
		if ( !_offhandRig.IsOverlayVisible || _offhandProfile is null )
			return false;
		var anchor = ResolveOffhandAttachment( _offhandProfile, alternate );
		if ( !anchor.IsValid() || !anchor.WorldPosition.IsFinite ) return false;
		position = anchor.WorldPosition;
		rotation = anchor.WorldRotation;
		return true;
	}

	internal bool TryGetFirstPersonOffhandMuzzle( Transform eyePose, out Vector3 position, out Rotation rotation, bool alternate = false )
	{
		position = default;
		rotation = Rotation.Identity;
		if ( !_offhandRig.IsValid || _offhandProfile is null || !eyePose.Position.IsFinite )
			return false;

		string[] candidates = alternate
			? [_offhandProfile.SecondaryAttachment, _offhandProfile.PrimaryAttachment, "muzzle_flash", "muzzle_flash_2"]
			: [_offhandProfile.PrimaryAttachment, "muzzle_flash", "vortex_center", "muzzle_flash_2"];

		foreach ( var name in candidates )
		{
			if ( string.IsNullOrEmpty( name ) ) continue;
			if ( !_offhandRig.TryReadCameraRelativeAttachment( name, out var relative ) ) continue;
			var world = eyePose.ToWorld( relative );
			if ( !world.Position.IsFinite ) continue;
			position = world.Position;
			rotation = world.Rotation;
			return true;
		}
		return TryGetFirstPersonOffhandMuzzle( out position, out rotation, alternate );
	}

	internal void TriggerOffhandBurst( Titanfall2TitanOffhandKind kind, float duration = 0.85f, bool fireBurstFx = true, bool alternateMuzzle = false )
	{
		if ( kind == Titanfall2TitanOffhandKind.None ) return;
		_burstKind = kind;
		_burstUntil = Math.Clamp( duration, 0.2f, 3.0f );
		if ( fireBurstFx )
		{
			_pendingOffhandBurstFx = true;
			_pendingOffhandAlternate = alternateMuzzle;
			_pendingOffhandCustomFx = null;
		}
		if ( _offhandKind == kind && _offhandRig.IsValid && _offhandProfile is not null )
			PlayOffhandFireClip( _offhandProfile );
	}

	internal void PulseOffhandMuzzle( Titanfall2TitanOffhandKind kind, bool alternateMuzzle = false )
	{
		if ( kind == Titanfall2TitanOffhandKind.None ) return;
		if ( _offhandKind != kind )
		{
			TriggerOffhandBurst( kind, 0.75f, fireBurstFx: true, alternateMuzzle: alternateMuzzle );
			return;
		}
		_pendingOffhandBurstFx = true;
		_pendingOffhandAlternate = alternateMuzzle;
		_pendingOffhandCustomFx = null;
		if ( _offhandProfile is not null ) PlayOffhandFireClip( _offhandProfile );
	}

	internal void TriggerVortexRelease( bool threw )
	{
		if ( _offhandKind != Titanfall2TitanOffhandKind.IonVortex || !_offhandRig.IsValid || _offhandProfile is null )
			return;
		ClearOffhandSustainedFx();
		if ( threw )
		{
			_pendingOffhandBurstFx = true;
			_pendingOffhandAlternate = false;
			_pendingOffhandCustomFx = _offhandProfile.BurstEffectFp;
			var clip = Titanfall2TitanOffhandCatalog.PickClip( _offhandClips, _offhandProfile.FireClips );
			if ( clip is not null )
			{
				_offhandRig.PlayClip( clip, loop: false, restart: true );
				_offhandPhase = OffhandPhase.Holstering;
				_offhandPhaseEnds = MathF.Max( 0.25f, _offhandRig.Renderer.Sequence.Duration );
				return;
			}
		}
		BeginOffhandHolster();
	}

	void UpdateOffhandVisual( Titanfall2Npc actor, Titanfall2TitanKit kit, Titanfall2TitanCore core )
	{
		var rearmActive = IsRearmActive
			|| (kit.IsValid() && Titanfall2RearmPresentation.Sample( kit.RearmVisualElapsed, firstPerson: true ).Clip is not null);
		if ( !actor.IsValid() || !kit.IsValid() || kit.RoninArcWavePresenting || rearmActive )
		{
			ClearOffhandVisual();
			return;
		}

		if ( UpdateAuthoritativeOffhand( actor, kit ) ) return;

		var coreActiveOrCharging = core.IsValid() && (core.IsCharging || core.IsActive);
		var guardActive = kit.GuardRemaining > 0f && (kit.Kit != Chassis.Legion || kit.GunShieldHealth > 0f);
		var sustainedKind = Titanfall2TitanOffhandCatalog.ActiveSustainedKind( kit.Kit, guardActive, kit.RoninBlocking, coreActiveOrCharging );
		if ( sustainedKind == Titanfall2TitanOffhandKind.None )
		{
			sustainedKind = kit.ActiveCharge switch
			{
				Titanfall2TitanChargeKind.IonLaserShot => Titanfall2TitanOffhandKind.IonLaserShot,
				Titanfall2TitanChargeKind.MonarchEnergySiphon => Titanfall2TitanOffhandKind.MonarchEnergySiphon,
				_ => Titanfall2TitanOffhandKind.None
			};
		}

		if ( _burstKind != Titanfall2TitanOffhandKind.None && _burstUntil <= 0f )
			_burstKind = Titanfall2TitanOffhandKind.None;

		var desiredKind = sustainedKind != Titanfall2TitanOffhandKind.None ? sustainedKind : _burstKind;
		var desiredSustained = sustainedKind != Titanfall2TitanOffhandKind.None;

		if ( desiredKind == Titanfall2TitanOffhandKind.None )
		{
			if ( _offhandRig.IsValid )
			{
				if ( _offhandPhase != OffhandPhase.Holstering )
					BeginOffhandHolster();
				else if ( _offhandPhaseEnds <= 0f )
					ClearOffhandVisual();
			}
			return;
		}

		if ( desiredKind != _offhandKind || !_offhandRig.IsValid )
		{
			if ( !TryCreateOffhandVisual( actor, desiredKind, desiredSustained ) )
				return;
		}

		_offhandIsSustained = desiredSustained;
		UpdateOffhandStateMachine( actor, kit, core );
	}

	bool TryCreateOffhandVisual( Titanfall2Npc actor, Titanfall2TitanOffhandKind kind, bool sustained )
	{
		ClearOffhandVisual();
		var profile = Titanfall2TitanOffhandCatalog.Get( kind );
		if ( profile is null ) return false;

		var modelPath = $"mount://{actor.MountIdent}/{profile.ViewModelPath}.vmdl";
		if ( !_offhandModelCache.TryGetValue( modelPath, out var model ) )
		{
			model = Titanfall2GameplayVisuals.GetModel( modelPath );
			if ( model is { IsError: false } ) _offhandModelCache[modelPath] = model;
		}
		if ( model is not { IsError: false } || model.Attachments.Get( "CAMERA_BASE" )?.Bone is null )
			return false;

		var arms = profile.AttachChassisArms && _armsRenderer.IsValid() && _armsRenderer.Model is { IsError: false } m ? m : null;
		_offhandRig.Create( Scene, $"TF2 Titan Offhand POV ({kind})", model, arms, blending: true, createAttachments: true );

		_offhandClips = new HashSet<string>( model.AnimationNames, StringComparer.OrdinalIgnoreCase );
		_offhandKind = kind;
		_offhandProfile = profile;
		_offhandIsSustained = sustained;
		_offhandSustainedFxBuilt = false;
		_offhandCoreWasCharging = false;

		var drawClip = Titanfall2TitanOffhandCatalog.PickClip( _offhandClips, profile.DrawClips );
		if ( drawClip is not null )
		{
			_offhandRig.PlayClip( drawClip, loop: false, restart: true );
			_offhandPhase = OffhandPhase.Drawing;
			_offhandPhaseEnds = MathF.Min( MathF.Max( 0.08f, _offhandRig.Renderer.Sequence.Duration ), sustained ? 0.35f : 0.22f );
		}
		else
		{
			EnterOffhandActivePhase();
		}
		return true;
	}

	void UpdateOffhandStateMachine( Titanfall2Npc actor, Titanfall2TitanKit kit, Titanfall2TitanCore core )
	{
		if ( !_offhandRig.IsValid || _offhandProfile is null ) return;

		if ( _offhandKind == Titanfall2TitanOffhandKind.IonLaserCore && core.IsValid() )
		{
			var charging = core.IsCharging;
			if ( charging != _offhandCoreWasCharging )
			{
				_offhandCoreWasCharging = charging;
				ClearOffhandSustainedFx();
				_offhandSustainedFxBuilt = false;
				var clip = charging
					? Titanfall2TitanOffhandCatalog.PickClip( _offhandClips, "charge_seq", "draw_seq" )
					: Titanfall2TitanOffhandCatalog.PickClip( _offhandClips, "attack_seq", "idle_seq" );
				if ( clip is not null ) _offhandRig.PlayClip( clip, loop: !charging, restart: true );
			}
		}
		else if ( _offhandKind == Titanfall2TitanOffhandKind.ScorchFlameCore && core.IsValid() )
		{
			var charging = core.IsCharging;
			if ( charging != _offhandCoreWasCharging )
			{
				_offhandCoreWasCharging = charging;
				var clip = charging
					? Titanfall2TitanOffhandCatalog.PickClip( _offhandClips, "charge_seq", "draw_seq" )
					: Titanfall2TitanOffhandCatalog.PickClip( _offhandClips, "attack_seq" );
				if ( clip is not null ) _offhandRig.PlayClip( clip, loop: false, restart: true );
			}
		}
		else if ( _offhandPhase == OffhandPhase.Drawing && _offhandPhaseEnds <= 0f )
		{
			EnterOffhandActivePhase();
		}
		else if ( !_offhandIsSustained && _offhandPhase == OffhandPhase.Active && _offhandPhaseEnds <= 0f )
		{
			BeginOffhandHolster();
		}

		if ( _offhandProfile.SustainedUsesChargeColor && _offhandSustainedPoints.Count > 0 )
		{
			var fraction = kit.Kit == Chassis.Ion
				? (float)kit.SharedEnergy / Math.Max( 1, kit.SharedEnergyMaximum )
				: kit.ThermalShieldMeter;
			var color = Titanfall2DefensePresentation.ChargeColor( fraction );
			foreach ( var points in _offhandSustainedPoints )
				if ( points.IsValid() ) points.SetControlPoint( 1, color );
		}
	}

	void EnterOffhandActivePhase()
	{
		if ( _offhandProfile is null || !_offhandRig.IsValid ) return;
		_offhandPhase = OffhandPhase.Active;
		if ( _offhandIsSustained )
		{
			var clip = Titanfall2TitanOffhandCatalog.PickClip( _offhandClips, _offhandProfile.ActiveClips );
			if ( clip is not null ) _offhandRig.PlayClip( clip, loop: true, restart: false );
			_offhandPhaseEnds = 0f;
			return;
		}
		PlayOffhandFireClip( _offhandProfile );
		_offhandPhaseEnds = MathF.Max( 0.25f, _offhandRig.Renderer.Sequence.Duration );
	}

	void PlayOffhandFireClip( Titanfall2TitanOffhandProfile profile )
	{
		string clip = null;
		if ( profile.FireClips is { Length: > 1 } && profile.CycleFireClips )
		{
			var start = _meleeSwingSequence++ % profile.FireClips.Length;
			for ( var i = 0; i < profile.FireClips.Length; i++ )
			{
				var candidate = profile.FireClips[(start + i) % profile.FireClips.Length];
				if ( _offhandClips.Contains( candidate ) ) { clip = candidate; break; }
			}
		}
		clip ??= Titanfall2TitanOffhandCatalog.PickClip( _offhandClips, profile.FireClips )
			?? Titanfall2TitanOffhandCatalog.PickClip( _offhandClips, profile.ActiveClips );
		if ( clip is not null ) _offhandRig.PlayClip( clip, loop: false, restart: true );
	}

	void BeginOffhandHolster()
	{
		ClearOffhandSustainedFx();
		if ( !_offhandRig.IsValid || _offhandProfile is null )
		{
			ClearOffhandVisual();
			return;
		}
		var holster = Titanfall2TitanOffhandCatalog.PickClip( _offhandClips, _offhandProfile.HolsterClips );
		if ( holster is null )
		{
			ClearOffhandVisual();
			return;
		}
		_offhandRig.PlayClip( holster, loop: false, restart: true );
		_offhandPhase = OffhandPhase.Holstering;
		_offhandPhaseEnds = MathF.Min( MathF.Max( 0.12f, _offhandRig.Renderer.Sequence.Duration ), 0.45f );
	}

	GameObject ResolveOffhandAttachment( Titanfall2TitanOffhandProfile profile, bool alternate )
	{
		var renderer = _offhandRig.Renderer;
		if ( !renderer.IsValid() || profile is null ) return null;
		if ( alternate && !string.IsNullOrEmpty( profile.SecondaryAttachment )
			&& renderer.GetAttachmentObject( profile.SecondaryAttachment ) is { IsValid: true } secondary )
			return secondary;
		if ( !string.IsNullOrEmpty( profile.PrimaryAttachment )
			&& renderer.GetAttachmentObject( profile.PrimaryAttachment ) is { IsValid: true } primary )
			return primary;
		return renderer.GetAttachmentObject( "muzzle_flash" )
			?? renderer.GetAttachmentObject( "vortex_center" )
			?? renderer.GetAttachmentObject( "muzzle_flash_2" );
	}

	bool HasOffhandCameraAnchor() => _offhandRig.HasCameraAnchor;

	bool PlaceOffhandVisual( bool active, in Transform viewModelCamera )
	{
		if ( !_offhandRig.IsValid || _offhandProfile is null ) return false;
		var ready = _offhandRig.Place( active, viewModelCamera, visible =>
		{
			foreach ( var fx in _offhandSustainedFx )
				if ( fx.IsValid() ) fx.Enabled = visible;
		} );
		if ( ready && Seat?.Actor is { IsValid: true } actor )
			FlushOffhandEffects( actor, viewModelCamera );
		return ready;
	}

	void FlushOffhandEffects( Titanfall2Npc actor, in Transform viewModelCamera )
	{
		if ( _offhandProfile is null || !_offhandRig.IsValid ) return;

		if ( !_offhandSustainedFxBuilt && _offhandPhase != OffhandPhase.Holstering && !string.IsNullOrEmpty( _offhandProfile.SustainedEffectFp ) )
		{
			_offhandSustainedFxBuilt = true;
			SpawnOffhandSustainedFx( actor );
		}

		if ( _pendingOffhandBurstFx )
		{
			_pendingOffhandBurstFx = false;
			var effect = _pendingOffhandCustomFx ?? _offhandProfile.BurstEffectFp;
			_pendingOffhandCustomFx = null;
			var anchor = ResolveOffhandAttachment( _offhandProfile, _pendingOffhandAlternate );
			if ( anchor.IsValid() && !string.IsNullOrEmpty( effect ) )
			{
				var rotation = ResolveOffhandParticleRotation( effect, anchor.WorldRotation, viewModelCamera.Rotation );
				var pose = new Transform( anchor.WorldPosition, rotation, anchor.WorldScale );
				Titanfall2RetailWeaponEffects.Spawn( anchor, actor.MountIdent, effect, firstPerson: true, lifetime: 0.65f, startOverride: pose );
			}
		}
	}

	internal static Rotation ResolveOffhandParticleRotation( string effect, Rotation attachment, Rotation view )
	{
		const string shoulderRocketFlash = "wpn_mflash_xo_rocket_shoulder_FP";
		// This collection emits along view +X; the retail right pod's muzzle +X points sideways.
		return effect == shoulderRocketFlash ? view : attachment;
	}

	void SpawnOffhandSustainedFx( Titanfall2Npc actor )
	{
		ClearOffhandSustainedFx();
		if ( _offhandProfile is null || !_offhandRig.IsValid ) return;

		if ( _offhandKind == Titanfall2TitanOffhandKind.IonLaserCore )
		{
			var core = actor.GetComponent<Titanfall2TitanCore>();
			if ( core is not { IsCharging: true } ) return;
			if ( _offhandProfile.ChargeAttachments is { Length: > 0 } points )
			{
				foreach ( var point in points )
					AttachSustainedOffhandParticle( actor, point, _offhandProfile.SustainedEffectFp );
			}
			if ( !string.IsNullOrEmpty( _offhandProfile.BurstEffectFp ) )
				AttachSustainedOffhandParticle( actor, _offhandProfile.PrimaryAttachment, _offhandProfile.BurstEffectFp );
			return;
		}

		var anchorName = _offhandProfile.PrimaryAttachment;
		if ( _offhandKind == Titanfall2TitanOffhandKind.ScorchThermalShield
			&& _offhandRig.Renderer.GetAttachmentObject( "vortex_center" ) is { IsValid: true } )
			anchorName = "vortex_center";
		AttachSustainedOffhandParticle( actor, anchorName, _offhandProfile.SustainedEffectFp );
	}

	void AttachSustainedOffhandParticle( Titanfall2Npc actor, string attachmentName, string effectName )
	{
		if ( string.IsNullOrEmpty( effectName ) || !_offhandRig.IsValid ) return;
		var anchor = _offhandRig.Renderer.GetAttachmentObject( attachmentName ) ?? ResolveOffhandAttachment( _offhandProfile, alternate: false );
		if ( !anchor.IsValid() ) return;
		if ( Sandbox.Mounting.Directory.Get( actor.MountIdent ?? "titanfall2" ) is not Titanfall2Mount mount ) return;
		if ( !mount.TryPrepareWeaponParticle( effectName, out var definition ) ) return;

		var go = new GameObject( anchor, false, effectName );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.LocalTransform = global::Transform.Zero;
		var points = go.AddComponent<Titanfall2ParticleControlPoints>();
		if ( _offhandProfile.SustainedUsesChargeColor )
			points.SetControlPoint( 1, Titanfall2DefensePresentation.ChargeColor( 1f ) );
		if ( !Titanfall2ParticleFactory.TryCreate( go, mount, definition, out _, out _ ) )
		{
			go.Destroy();
			return;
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
			// Overlay does not populate FrameBufferCopyTexture; keep refraction in the Game pass so it distorts scene color instead of blending black.
			renderer.RenderOptions.Game = true;
			renderer.RenderOptions.Overlay = false;
		}
		foreach ( var renderer in go.GetComponentsInChildren<Titanfall2ParticleRopeRenderer>( true ) )
		{
			renderer.RenderGame = false;
			renderer.RenderOverlay = true;
		}
		go.Enabled = true;
		_offhandSustainedFx.Add( go );
		_offhandSustainedPoints.Add( points );
	}

	void ClearOffhandSustainedFx()
	{
		foreach ( var fx in _offhandSustainedFx ) if ( fx.IsValid() ) fx.Destroy();
		_offhandSustainedFx.Clear();
		_offhandSustainedPoints.Clear();
	}

	void ClearOffhandVisual( bool clearCache = false )
	{
		ResetAuthoritativeOffhand();
		ClearOffhandSustainedFx();
		_offhandRig.Destroy();
		_offhandClips.Clear();
		_offhandKind = Titanfall2TitanOffhandKind.None;
		_offhandProfile = null;
		_offhandPhase = OffhandPhase.None;
		_offhandPhaseEnds = 0f;
		_offhandIsSustained = false;
		_offhandSustainedFxBuilt = false;
		_offhandCoreWasCharging = false;
		_pendingOffhandBurstFx = false;
		_pendingOffhandCustomFx = null;
		if ( clearCache )
		{
			_burstKind = Titanfall2TitanOffhandKind.None;
			_offhandModelCache.Clear();
		}
	}
}
