using Sandbox.Movement;

/// <summary>
/// Equipable Titanfall 2 Pilot Jump Kit controller. Coordinates camera roll/FOV/landing feedback,
/// 3P Jump Kit visuals, Miles movement audio, and typed parkour state for TF2 weapons.
/// </summary>
[Title( "Titanfall 2 Pilot Parkour" ), Group( "Titanfall 2" )]
public sealed class Titanfall2PilotParkour : Component, ICameraModifier, ITitanfall2PilotParkourState, PlayerController.IEvents
{
	internal const string DefaultPackModel = "models/weapons/ammoboxes/backpack_single.mdl";
	const float MaxCameraRollDegrees = 22f;

	[Property] public string MountIdent { get; set; } = "titanfall2";
	[Property] public string PackModelPath { get; set; }
	[Property] public Titanfall2PilotSettings Settings { get; set; } = Titanfall2PilotSettings.RetailDefault;

	[Sync( SyncFlags.FromHost )] public bool Equipped { get; internal set; }

	// Synced presentation states so 3P viewers and weapons see live wallrun/wallhang/slide/mantle state.
	[Sync] public float WallrunSide { get; internal set; }
	[Sync] public float SlideBlend { get; internal set; }
	[Sync] public float MantleProgress { get; internal set; }
	[Sync] public bool IsWallrunning { get; internal set; }
	[Sync] public bool IsWallhanging { get; internal set; }
	[Sync] public bool IsSliding { get; internal set; }
	[Sync] public bool IsMantling { get; internal set; }
	[Sync] public bool IsLedgeHanging { get; internal set; }
	[Sync] public bool IsSprinting { get; internal set; }
	[Sync] public bool IsAirborne { get; internal set; }
	[Sync] public float HorizontalSpeed { get; internal set; }
	[Sync] public Vector3 WallNormal { get; internal set; }
	[Sync] public Vector3 SlideDirection { get; internal set; }
	[Sync] public int DoubleJumpsRemaining { get; internal set; } = 1;
	[Sync] public Titanfall2PilotMovementEventKind MovementEvent { get; internal set; }
	[Sync] public int MovementEventSerial { get; internal set; }
	[Sync] public double MovementEventTime { get; internal set; }

	internal void NotifyMovementEvent( Titanfall2PilotMovementEventKind kind )
	{
		if ( IsProxy || !Equipped ) return;
		MovementEvent = kind;
		MovementEventTime = Time.NowDouble;
		MovementEventSerial++;
	}

	public bool CombatBusy => IsMantling || (_combat.IsValid() && _combat.CombatBusy) || (_tactical.IsValid() && _tactical.IsPhaseActive);
	internal bool YieldedToSandbox => _combat.IsValid() && _combat.YieldedToSandbox;

	public Titanfall2PilotViewPoseState ViewPoseState => new(
		WallrunSide, SlideBlend, MantleProgress, _airborneBlend, HorizontalSpeed,
		_landingDip, IsWallrunning, IsSliding, IsMantling, IsSprinting,
		_combat.IsValid() ? _combat.OffhandDip : 0f,
		_combat.IsValid() ? _combat.MeleeProgress : 0f,
		_combat.IsValid() ? _combat.MeleeStrikeKind : Titanfall2PilotMeleeStrikeKind.None,
		IsWallhanging, MovementEvent, MovementEventSerial, MovementEventTime );

	// Camera modifier state (local owner only).
	float _cameraRoll;
	Rotation _mantleCameraOffset = Rotation.Identity;
	Titanfall2DuckViewState _cameraDuck;
	float _fovScale = 1f;
	float _sprintCameraBlend;
	float _cachedHostStandEyeHeight = 64f;
	float _lastCameraYaw;
	bool _hasLastCameraYaw;
	float _landingDip;
	float _landingDipVelocity;
	float _airborneBlend;
	float _thrusterGlow;
	double _lastCameraTime;

	// Third-person Jump Kit backpack visual & local Pilot Combat HUD.
	GameObject _packVisual;
	GameObject _combatHud;
	PointLight _thrusterLight;
	SkinnedModelRenderer _packParentBody;
	PlayerController _controller;
	Component _sandboxFallDamage;
	bool _restoreSandboxFallDamage;
	TimeUntil _retryFallDamageSource;
	Titanfall2PilotCombat _combat;
	Titanfall2PilotTactical _tactical;

	internal Titanfall2PilotTactical Tactical => _tactical;

	int ICameraModifier.CameraOrder => 65;

	/// <summary>Equips the Jump Kit onto <paramref name="player"/> and persists across respawn.</summary>
	public static Titanfall2PilotParkour Equip( PlayerController player, string mountIdent = "titanfall2",
		Titanfall2PilotSettings? settings = null, string packModelPath = null )
	{
		if ( !player.IsValid() || !player.Scene.IsValid() || player.GameObject.IsDestroyed ) return null;
		var resolved = settings ?? ResolveSettings( mountIdent );
		var pack = string.IsNullOrWhiteSpace( packModelPath ) ? ResolvePackModel( mountIdent ) : packModelPath;
		var parkour = AttachEquipped( player, mountIdent ?? "titanfall2", resolved, pack );
		if ( !parkour.IsValid() ) return null;
		player.Scene.GetSystem<Titanfall2JumpKitPersistence>()?.Remember( player, mountIdent ?? "titanfall2", resolved, pack );
		return parkour;
	}

	/// <summary>Removes the Jump Kit from <paramref name="player"/> and clears respawn persistence.</summary>
	public static bool Unequip( PlayerController player )
	{
		if ( !player.IsValid() || !player.Scene.IsValid() ) return false;
		player.Scene.GetSystem<Titanfall2JumpKitPersistence>()?.Forget( player );
		var parkour = player.GameObject.GetComponent<Titanfall2PilotParkour>();
		if ( !parkour.IsValid() || !parkour.Equipped ) return false;

		parkour.Equipped = false;
		parkour.RestoreFallDamage();
		parkour.ResetTransientState();
		parkour.DestroyPackVisual();
		parkour.DestroyCombatHud();
		if ( player.GameObject.GetComponent<Titanfall2PilotCombat>() is { } combat )
			combat.ResetOnUnequip();
		if ( player.GameObject.GetComponent<Titanfall2PilotTactical>() is { } tactical )
			tactical.ResetOnUnequip();
		player.GameObject.Components.Get<Titanfall2PilotHoverKit>( FindMode.EverythingInSelf )?.ResetOnUnequip();
		player.GameObject.Components.Get<Titanfall2PilotWallhangKit>( FindMode.EverythingInSelf )?.ResetOnUnequip();
		if ( player.GameObject.GetComponent<Titanfall2PilotMoveMode>() is { } mode )
			mode.Enabled = false;
		return true;
	}

	internal static Titanfall2PilotParkour AttachEquipped( PlayerController player, string mountIdent,
		Titanfall2PilotSettings settings, string packModelPath, Titanfall2OffhandOrdnanceConfig? ordnance = null,
		Titanfall2PilotTacticalKind? tacticalKind = null )
	{
		if ( !player.IsValid() || !player.Scene.IsValid() || player.GameObject.IsDestroyed ) return null;
		var resolvedMount = mountIdent ?? "titanfall2";
		var parkour = GetOrAddExisting<Titanfall2PilotParkour>( player.GameObject );
		parkour.MountIdent = resolvedMount;
		parkour.Settings = settings;
		parkour.PackModelPath = packModelPath;
		parkour.Equipped = true;
		parkour.Enabled = true;
		parkour.UpdateFallDamageProtection();

		var mode = GetOrAddExisting<Titanfall2PilotMoveMode>( player.GameObject );
		mode.Parkour = parkour;
		mode.Enabled = true;

		var combat = GetOrAddExisting<Titanfall2PilotCombat>( player.GameObject );
		combat.ConfigureForEquip( parkour, resolvedMount, ordnance );
		parkour._combat = combat;

		var tactical = GetOrAddExisting<Titanfall2PilotTactical>( player.GameObject );
		tactical.ConfigureForEquip( parkour, resolvedMount, tacticalKind );
		parkour._tactical = tactical;
		return parkour;
	}

	// FindMode.EverythingInSelf avoids creating duplicates when a component was disabled
	// (e.g. after Unequip), and callers guard GameObject.IsDestroyed so MoveMode's
	// [RequireComponent] PlayerController cannot trigger recursive creation during teardown.
	static T GetOrAddExisting<T>( GameObject target ) where T : Component, new() =>
		target.Components.Get<T>( FindMode.EverythingInSelf ) ?? target.AddComponent<T>();

	[ConCmd( "tf2_jumpkit", Help = "Toggle Titanfall 2 Pilot Jump Kit parkour on the local player." )]
	static void ToggleJumpKitCommand()
	{
		var scene = Game.ActiveScene;
		if ( !scene.IsValid() ) return;
		var player = scene.GetAllComponents<PlayerController>().FirstOrDefault( p => p.IsValid() && p.Active && !p.IsProxy );
		if ( !player.IsValid() ) return;

		if ( player.GameObject.GetComponent<Titanfall2PilotParkour>() is { Equipped: true } )
		{
			Unequip( player );
			Titanfall2Log.Info( "TF2 Pilot Jump Kit unequipped." );
		}
		else
		{
			Equip( player );
			Titanfall2Log.Info( "TF2 Pilot Jump Kit equipped." );
		}
	}

	internal static Titanfall2PilotSettings ResolveSettings( string mountIdent ) =>
		Sandbox.Mounting.Directory.Get( mountIdent ?? "titanfall2" ) is Titanfall2Mount mount
			? mount.GetPilotSettings()
			: Titanfall2PilotSettings.RetailDefault;

	static string ResolvePackModel( string mountIdent ) =>
		$"mount://{mountIdent ?? "titanfall2"}/{DefaultPackModel}.visual.vmdl";

	protected override void OnAwake()
	{
		_controller = GetComponent<PlayerController>();
		_combat = GetComponent<Titanfall2PilotCombat>();
		_tactical = GetComponent<Titanfall2PilotTactical>();
	}

	protected override void OnUpdate()
	{
		if ( GameObject.IsDestroyed ) return;
		_controller ??= GetComponent<PlayerController>();
		_combat ??= GetComponent<Titanfall2PilotCombat>();
		_tactical ??= GetComponent<Titanfall2PilotTactical>();
		if ( !Equipped )
		{
			RestoreFallDamage();
			DestroyPackVisual();
			DestroyCombatHud();
			ResetTransientState();
			return;
		}

		UpdateFallDamageProtection();

		// Ensure MoveMode, PilotCombat & PilotTactical stay active on owners after host syncs Equipped = true.
		if ( !IsProxy && Active && _controller.IsValid() && _controller.Active && !GameObject.IsDestroyed )
		{
			var mode = GetOrAddExisting<Titanfall2PilotMoveMode>( GameObject );
			mode.Parkour = this;
			if ( !mode.Enabled ) mode.Enabled = true;
			Titanfall2PilotTraversalPresentation.Warm( mode );

			if ( !_combat.IsValid() || !_combat.Enabled )
			{
				_combat = GetOrAddExisting<Titanfall2PilotCombat>( GameObject );
				_combat.ConfigureForEquip( this, MountIdent );
			}

			if ( !_tactical.IsValid() || !_tactical.Enabled )
			{
				_tactical = GetOrAddExisting<Titanfall2PilotTactical>( GameObject );
				_tactical.ConfigureForEquip( this, MountIdent );
			}
		}

		var dt = Math.Clamp( Time.Delta, 0f, 0.05f );
		_airborneBlend = MathX.Lerp( _airborneBlend, IsAirborne && !IsWallrunning && !IsWallhanging && !IsMantling ? 1f : 0f, dt * 10f, true );
		_thrusterGlow = MathF.Max( 0f, _thrusterGlow - dt * 2.8f );
		if ( IsWallrunning || IsWallhanging || IsSliding || IsMantling ) _thrusterGlow = MathF.Max( _thrusterGlow, 0.75f );

		UpdateLandingDip( dt );
		UpdateWallrunJetAudio();
		UpdateProxyThirdPersonPose( dt );
		UpdatePackVisual();
		UpdateCombatHud();
	}

	protected override void OnDisabled()
	{
		RestoreFallDamage();
		StopWallrunJetSound();
		ResetThirdPersonBodyVisual();
	}

	protected override void OnDestroy()
	{
		RestoreFallDamage();
		StopWallrunJetSound();
		ResetThirdPersonBodyVisual();
		DestroyPackVisual();
		DestroyCombatHud();
	}

	// Sandbox emits fall damage through this one optional source component. Suspend
	// only that source, not generic damage or global server settings; keep its original state.
	internal bool HasFallDamageProtection => _sandboxFallDamage.IsValid() && !_sandboxFallDamage.Enabled;

	void UpdateFallDamageProtection()
	{
		if ( IsProxy && !Networking.IsHost ) return;
		if ( !_sandboxFallDamage.IsValid() )
		{
			if ( _retryFallDamageSource > 0f ) return;
			_retryFallDamageSource = 0.5f;
			var type = Game.TypeLibrary?.GetType( "PlayerFallDamage", exactFullName: true )?.TargetType;
			if ( type is null ) return;
			_sandboxFallDamage = GameObject.Components.Get( type, FindMode.EverythingInSelf );
			_restoreSandboxFallDamage = _sandboxFallDamage.IsValid() && _sandboxFallDamage.Enabled;
		}
		if ( _sandboxFallDamage.IsValid() && _sandboxFallDamage.Enabled ) _sandboxFallDamage.Enabled = false;
	}

	void RestoreFallDamage()
	{
		if ( IsProxy && !Networking.IsHost ) return;
		if ( _restoreSandboxFallDamage && _sandboxFallDamage.IsValid() && !GameObject.IsDestroyed ) _sandboxFallDamage.Enabled = true;
		_restoreSandboxFallDamage = false;
		_sandboxFallDamage = null;
		_retryFallDamageSource = 0f;
	}

	internal void TriggerLandingDip( float impactSpeed )
	{
		var strength = Math.Clamp( (impactSpeed - 180f) / 420f, 0f, 1f );
		if ( strength <= 0.05f ) return;
		_landingDipVelocity -= (18f + strength * 32f);
		_thrusterGlow = MathF.Max( _thrusterGlow, strength * 0.6f );
	}

	internal void TriggerThrusterBurst( float intensity = 1f )
	{
		_thrusterGlow = Math.Clamp( MathF.Max( _thrusterGlow, intensity ), 0f, 1.5f );
	}

	enum JetAudioPhase { None, Jump, Freefall, Wall, WallExit }
	GameObject _wallrunJetAudioRoot;
	Titanfall2SoundEventEmitter _wallrunJetAudio;
	JetAudioPhase _jetAudioPhase;
	bool _wallrunJetFirstPerson;
	bool HasLocalMovementListener => !IsProxy && _controller is { IsValid: true, Active: true, ThirdPerson: false, UseCameraControls: true }
		&& Scene?.Camera is { IsValid: true, Active: true } camera && !camera.RenderExcludeTags.Has( "firstperson" );

	internal void PlayWarmedMantleSound( Titanfall2PilotMoveMode mode, string event1P, string event3P = null, float mixGain = 0.65f )
	{
		var selected = HasLocalMovementListener ? event1P : event3P ?? event1P;
		if ( Titanfall2PilotTraversalPresentation.IsSoundWarm( mode, selected ) ) PlayMovementSound( event1P, event3P, mixGain: mixGain );
	}

	internal void PlayMovementSound( string event1P, string event3P = null, string fallbackEvent = null, float mixGain = 0.65f )
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer || !Scene.IsValid() ) return;
		var localFirstPerson = HasLocalMovementListener;
		var name = NormalizeWallContactSound( localFirstPerson ? event1P : (event3P ?? event1P) );
		var origin = WorldPosition + Vector3.Up * 36f;
		if ( !string.IsNullOrWhiteSpace( name )
			&& Titanfall2SoundEventEmitter.OneShot( Scene, MountIdent, name, origin, firstPerson: localFirstPerson, mixGain: mixGain ) )
			return;
		if ( !string.IsNullOrWhiteSpace( fallbackEvent ) )
			Titanfall2SoundEventEmitter.OneShot( Scene, MountIdent, fallbackEvent, origin, firstPerson: localFirstPerson, mixGain: mixGain );
	}

	static string NormalizeWallContactSound( string name ) =>
		string.Equals( name, "Default.WallCling_Attach", StringComparison.OrdinalIgnoreCase ) ? "default_wallcling_attach"
		: string.Equals( name, "Default.WallCling_Detach", StringComparison.OrdinalIgnoreCase ) ? "default_wallcling_detach" : name;

	/// <summary>Each Jet action replaces the previous action, not other movement or weapon sounds.</summary>
	internal void PlayJumpJetBurst( bool doubleJump = false )
	{
		if ( !BeginJetAudio( JetAudioPhase.Jump ) ) return;
		var settings = Settings;
		if ( doubleJump )
		{
			// Both authored ignition and thrust belong to one action. Don't cut one with the other.
			PlayJetCue( settings.SoundJumpJetBurstStart1P ?? "Jumpjet_Jet_Start_1P",
				settings.SoundJumpJetBurstStart3P ?? "Jumpjet_Jet_Start_3P" );
			PlayJetCue( settings.SoundJumpJetBurst1P ?? "Jumpjet_Jet_Body_1P", settings.SoundJumpJetBurst3P ?? "Jumpjet_Jet_Body_3P" );
		}
		else PlayJetCue( settings.SoundJumpJetBody1P ?? "Jumpjet_Jump_Body_1P", settings.SoundJumpJetBody3P ?? "Jumpjet_Jump_Body_3P" );
	}

	internal bool PlayFreefallJetSound( Titanfall2PilotMoveMode mode )
	{
		var firstPerson = HasLocalMovementListener;
		var start = firstPerson ? Settings.SoundFreefallStart1P : Settings.SoundFreefallStart3P;
		var body = firstPerson ? Settings.SoundFreefallBody1P : Settings.SoundFreefallBody3P;
		if ( !Titanfall2PilotTraversalPresentation.IsSoundWarm( mode, body ) || !BeginJetAudio( JetAudioPhase.Freefall ) ) return false;
		// Retail Body has 200 ms delayed layers; the owner retires pending as well as audible layers.
		var played = (Titanfall2PilotTraversalPresentation.IsSoundWarm( mode, start ) && PlayJetCue( start )) | PlayJetCue( body );
		if ( !played ) StopWallrunJetSound();
		return true;
	}

	internal void StopFreefallJetSound()
	{
		if ( _jetAudioPhase == JetAudioPhase.Freefall ) StopWallrunJetSound();
	}

	internal void StartWallrunJetSound( bool perspectiveChange = false )
	{
		if ( !perspectiveChange && _jetAudioPhase == JetAudioPhase.Wall ) return;
		if ( !BeginJetAudio( JetAudioPhase.Wall ) ) return;
		var name = _wallrunJetFirstPerson ? Settings.SoundWallrunBody1P : Settings.SoundWallrunBody3P;
		var retail = string.IsNullOrWhiteSpace( name ) || IsRetailWallJetEvent( name );
		if ( string.IsNullOrWhiteSpace( name ) ) name = _wallrunJetFirstPerson ? "Jumpjet_Wallrun_Body_1P" : "Jumpjet_Wallrun_Body_3P";
		_wallrunJetAudio.Play( MountIdent, name, _wallrunJetFirstPerson, WorldPosition + Vector3.Up * 36f, sustain: true, mixGain: 1f,
			loopSource: retail ? IsWallJetBed : null, skipSource: retail && perspectiveChange ? IsWallJetIgnition : null );
	}

	internal void PlayWallContactSound( string name, bool detach = false, string fallback = null )
	{
		if ( detach && !BeginJetAudio( JetAudioPhase.WallExit ) ) return;
		if ( _jetAudioPhase is not (JetAudioPhase.Wall or JetAudioPhase.WallExit) ) return;
		if ( !PlayJetCue( NormalizeWallContactSound( name ), mixGain: 0.65f ) && !string.IsNullOrWhiteSpace( fallback ) )
			PlayJetCue( fallback, mixGain: 0.65f );
	}

	// The exact body events in general.mbnk have two WallrunBody source families
	// and a separate finite JetStart_Flame layer. MBNK lists one play for each.
	// We sustain only the body beds in s&box; re-looping the flame replays ignition.
	internal static bool IsWallJetIgnition( string source ) => source.StartsWith( "sound/Jumpjet_JetStart_Flame_ST_v2_", StringComparison.OrdinalIgnoreCase );
	internal static bool IsWallJetBed( string source ) => source.StartsWith( "sound/jumpjet_wallrunbody_st_v1_", StringComparison.OrdinalIgnoreCase )
		|| source.StartsWith( "sound/Jumpjet_WallrunBody_ST_v3_", StringComparison.OrdinalIgnoreCase );
	static bool IsRetailWallJetEvent( string name ) => name.Equals( "Jumpjet_Wallrun_Body_1P", StringComparison.OrdinalIgnoreCase )
		|| name.Equals( "Jumpjet_Wallrun_Body_3P", StringComparison.OrdinalIgnoreCase );

	bool BeginJetAudio( JetAudioPhase phase )
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer || !Scene.IsValid() ) return false;
		StopWallrunJetSound();
		_jetAudioPhase = phase;
		_wallrunJetFirstPerson = HasLocalMovementListener;
		_wallrunJetAudioRoot = new GameObject( GameObject, false, "TF2 Pilot Jump Kit Audio" );
		_wallrunJetAudioRoot.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_wallrunJetAudioRoot.LocalTransform = global::Transform.Zero;
		_wallrunJetAudio = _wallrunJetAudioRoot.AddComponent<Titanfall2SoundEventEmitter>();
		_wallrunJetAudioRoot.Enabled = true;
		return true;
	}

	bool PlayJetCue( string event1P, string event3P = null, float mixGain = 1f ) => _wallrunJetAudio.IsValid()
		&& _wallrunJetAudio.Play( MountIdent, _wallrunJetFirstPerson ? event1P : event3P ?? event1P, _wallrunJetFirstPerson,
			WorldPosition + Vector3.Up * 36f, mixGain: mixGain );

	internal void StopWallrunJetSound()
	{
		_jetAudioPhase = JetAudioPhase.None;
		if ( _wallrunJetAudio.IsValid() ) _wallrunJetAudio.StopAll();
		if ( _wallrunJetAudioRoot.IsValid() ) _wallrunJetAudioRoot.Destroy();
		_wallrunJetAudioRoot = null;
		_wallrunJetAudio = null;
	}

	void PlayerController.IEvents.OnLanded( float distance, Vector3 impactVelocity ) => StopWallrunJetSound();

	void UpdateWallrunJetAudio()
	{
		if ( _jetAudioPhase == JetAudioPhase.None ) return;
		if ( _controller is not { IsValid: true, Active: true } || _controller.Mode is not Titanfall2PilotMoveMode mode
			|| (_jetAudioPhase == JetAudioPhase.Wall && _controller.IsOnGround) || !_wallrunJetAudio.IsValid()
			|| (_jetAudioPhase == JetAudioPhase.Freefall && (_controller.IsOnGround || mode.IsZiplining || (_tactical.IsValid() && _tactical.IsGrappling) || mode.Mantle.IsActive))
			|| (_jetAudioPhase == JetAudioPhase.Wall ? !IsWallrunning && !IsWallhanging : _wallrunJetAudio.VoiceCount == 0) )
		{
			StopWallrunJetSound();
			return;
		}
		if ( _jetAudioPhase == JetAudioPhase.Wall && _wallrunJetFirstPerson != HasLocalMovementListener )
			StartWallrunJetSound( perspectiveChange: true );
		if ( _wallrunJetAudio.IsValid() ) _wallrunJetAudio.SetSource( WorldPosition + Vector3.Up * 36f );
	}

	float _proxyBodyPitch;
	float _proxyBodyRoll;

	/// <summary>
	/// Applies synced 3P Citizen special_movement_states and body tilt for remote observers (proxies),
	/// since PilotMoveMode.UpdateAnimator only executes on the owning client.
	/// </summary>
	void UpdateProxyThirdPersonPose( float dt )
	{
		if ( !IsProxy || Application.IsHeadless || Application.IsDedicatedServer || !_controller.IsValid() ) return;
		var renderer = _controller.Renderer;
		if ( !renderer.IsValid() ) return;

		var pose = Titanfall2PilotParkourRules.ComputeThirdPersonBodyPose(
			IsMantling, MantleProgress, IsWallhanging, IsWallrunning,
			WallrunSide, WallNormal, IsSliding, SlideBlend, SlideDirection );

		SetBodyAnimatorInt( renderer, "special_movement_states", pose.SpecialMoveState );
		SetBodyAnimatorBool( renderer, "b_climb", pose.Climbing );
		if ( IsWallrunning || IsWallhanging || IsMantling )
			SetBodyAnimatorBool( renderer, "b_grounded", true );
		if ( IsMantling && !IsLedgeHanging )
		{
			SetBodyAnimatorFloat( renderer, "move_z", 140f );
			SetBodyAnimatorFloat( renderer, "move_x", 80f );
			SetBodyAnimatorFloat( renderer, "move_groundspeed", 80f );
		}
		else if ( IsLedgeHanging || IsWallhanging )
		{
			SetBodyAnimatorFloat( renderer, "move_x", 0f );
			SetBodyAnimatorFloat( renderer, "move_y", 0f );
			SetBodyAnimatorFloat( renderer, "move_z", 0f );
			SetBodyAnimatorFloat( renderer, "move_groundspeed", 0f );
		}

		var rate = Math.Clamp( dt * 14f, 0f, 1f );
		_proxyBodyPitch = MathX.Lerp( _proxyBodyPitch, pose.PitchDegrees, rate, true );
		_proxyBodyRoll = MathX.Lerp( _proxyBodyRoll, pose.RollDegrees, rate, true );
		if ( MathF.Abs( _proxyBodyPitch ) > 0.05f || MathF.Abs( _proxyBodyRoll ) > 0.05f || pose.FacingDirection.HasValue )
		{
			var flatForward = renderer.WorldRotation.Forward.WithZ( 0 );
			var yaw = flatForward.LengthSquared > 0.001f
				? Rotation.LookAt( flatForward.Normal, Vector3.Up ).Yaw()
				: WorldRotation.Yaw();
			if ( pose.FacingDirection is { } facing )
			{
				var targetYaw = Rotation.LookAt( facing, Vector3.Up ).Yaw();
				yaw = Rotation.Slerp( Rotation.FromYaw( yaw ), Rotation.FromYaw( targetYaw ), Math.Clamp( dt * 12f, 0f, 1f ) ).Yaw();
			}
			renderer.WorldRotation = Rotation.FromYaw( yaw ) * Rotation.From( new Angles( _proxyBodyPitch, 0f, _proxyBodyRoll ) );
		}
	}

	internal void ResetThirdPersonBodyVisual()
	{
		_proxyBodyPitch = 0f;
		_proxyBodyRoll = 0f;
		if ( !_controller.IsValid() ) return;
		var renderer = _controller.Renderer;
		if ( !renderer.IsValid() ) return;
		SetBodyAnimatorInt( renderer, "special_movement_states", 0 );
		SetBodyAnimatorBool( renderer, "b_climb", false );
		var flatForward = renderer.WorldRotation.Forward.WithZ( 0 );
		if ( flatForward.LengthSquared > 0.001f )
			renderer.WorldRotation = Rotation.LookAt( flatForward.Normal, Vector3.Up );
	}

#pragma warning disable CS0618 // Keep AnimGraph1 compatibility alongside Animation.Parameters, matching MoveMode.Animation.cs.
	internal static void SetBodyAnimatorInt( SkinnedModelRenderer renderer, string name, int value )
	{
		if ( renderer.Animation.Graph is not null ) renderer.Animation.Parameters.TrySet( name, value );
		else renderer.Set( name, value );
	}

	internal static void SetBodyAnimatorBool( SkinnedModelRenderer renderer, string name, bool value )
	{
		if ( renderer.Animation.Graph is not null ) renderer.Animation.Parameters.TrySet( name, value );
		else renderer.Set( name, value );
	}

	internal static void SetBodyAnimatorFloat( SkinnedModelRenderer renderer, string name, float value )
	{
		if ( renderer.Animation.Graph is not null ) renderer.Animation.Parameters.TrySet( name, value );
		else renderer.Set( name, value );
	}
#pragma warning restore CS0618

	void UpdateLandingDip( float dt )
	{
		// Critically damped vertical landing spring (settles cleanly within ~0.25s).
		var accel = -170f * _landingDip - 24f * _landingDipVelocity;
		_landingDipVelocity += accel * dt;
		_landingDip = Math.Clamp( _landingDip + _landingDipVelocity * dt, -5.5f, 1.5f );
		if ( MathF.Abs( _landingDip ) < 0.01f && MathF.Abs( _landingDipVelocity ) < 0.05f )
		{
			_landingDip = 0f;
			_landingDipVelocity = 0f;
		}
	}

	void ResetTransientState()
	{
		StopWallrunJetSound();
		ResetThirdPersonBodyVisual();
		WallrunSide = 0f;
		SlideBlend = 0f;
		MantleProgress = 0f;
		IsWallrunning = false;
		IsWallhanging = false;
		IsSliding = false;
		IsMantling = false;
		IsLedgeHanging = false;
		IsSprinting = false;
		IsAirborne = false;
		HorizontalSpeed = 0f;
		WallNormal = Vector3.Zero;
		SlideDirection = Vector3.Zero;
		DoubleJumpsRemaining = 1;
		MovementEvent = Titanfall2PilotMovementEventKind.None;
		_cameraRoll = 0f;
		_mantleCameraOffset = Rotation.Identity;
		_cameraDuck.Reset();
		_fovScale = 1f;
		_sprintCameraBlend = 0f;
		_hasLastCameraYaw = false;
		_landingDip = 0f;
		_landingDipVelocity = 0f;
		_airborneBlend = 0f;
		_thrusterGlow = 0f;
	}

	float ReadActiveWeaponAdsBlend()
	{
		var weapon = GetComponentInChildren<Titanfall2Weapon>( includeDisabled: false );
		return weapon is { IsValid: true, IsHeld: true, IsActive: true } ? weapon.AdsBlend : 0f;
	}

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( !Equipped || IsProxy || Scene.Camera != camera || !_controller.IsValid() ) return;
		if ( _controller.Mode is not Titanfall2PilotMoveMode mode )
		{
			_cameraRoll = 0f;
			_mantleCameraOffset = Rotation.Identity;
			_cameraDuck.Reset();
			_fovScale = 1f;
			_sprintCameraBlend = 0f;
			_hasLastCameraYaw = false;
			return;
		}

		var adsBlend = ReadActiveWeaponAdsBlend();
		var dt = _lastCameraTime != Time.NowDouble ? Math.Clamp( Time.Delta, 0f, 0.05f ) : 0f;
		_lastCameraTime = Time.NowDouble;

		var currentYaw = view.Rotation.Yaw();
		var yawRate = dt > 0.0001f && _hasLastCameraYaw ? Angles.NormalizeAngle( currentYaw - _lastCameraYaw ) / dt : 0f;
		_lastCameraYaw = currentYaw;
		_hasLastCameraYaw = true;

		var sprintingForCamera = IsSprinting && !IsSliding && !IsWallrunning && !IsWallhanging && !IsMantling && !_controller.IsDucking;
		if ( dt > 0f )
		{
			var targetSprint = sprintingForCamera ? 1f : 0f;
			var sprintDuration = targetSprint > _sprintCameraBlend ? Settings.SprintStartFastDuration : Settings.SprintEndDuration;
			var sprintStep = sprintDuration > 0.01f ? dt / sprintDuration : 1f;
			_sprintCameraBlend = MathX.Lerp( _sprintCameraBlend, targetSprint, Math.Clamp( sprintStep, 0f, 1f ), true );
		}

		// 1. Target camera roll from wallrun (active or 0.25s predicted), wallhang, slide, or sprint (retail 0x1802c1970).
		var targetRoll = 0f;
		var rollRate = Settings.WallrunViewTiltSpeed * 2.2f;
		var wallTiltNormal = IsWallrunning && WallNormal.LengthSquared > 0.25f
			? WallNormal
			: !IsWallhanging && !IsMantling && mode.Wallrun.PredictedWallNormal.LengthSquared > 0.25f
				? mode.Wallrun.PredictedWallNormal
				: Vector3.Zero;
		if ( wallTiltNormal.LengthSquared > 0.25f )
		{
			targetRoll = Titanfall2PilotParkourRules.ComputeWallrunCameraRoll( view.Rotation.Right, wallTiltNormal, adsBlend, Settings );
			rollRate = Settings.WallrunViewTiltSpeed * 2.2f;
		}
		else if ( IsWallhanging && WallNormal.LengthSquared > 0.25f )
		{
			targetRoll = Titanfall2PilotParkourRules.ComputeWallhangCameraRoll( view.Rotation.Right, WallNormal, adsBlend );
			rollRate = Settings.WallrunViewTiltSpeed * 2.4f;
		}
		else if ( SlideBlend > 0.01f && SlideDirection.LengthSquared > 0.25f )
		{
			targetRoll = Titanfall2PilotParkourRules.ComputeSlideCameraRoll( view.Rotation.Right, SlideDirection, HorizontalSpeed, adsBlend, Settings ) * SlideBlend;
			rollRate = IsSliding ? Settings.SlideViewTiltIncreaseSpeed * 2.4f : Settings.SlideViewTiltDecreaseSpeed * 3.2f;
		}
		else if ( _sprintCameraBlend > 0.001f )
		{
			targetRoll = Titanfall2PilotParkourRules.ComputeSprintCameraRoll( mode.RawInput.y, yawRate, _sprintCameraBlend, adsBlend, Settings );
			rollRate = 10f;
		}

		targetRoll = Math.Clamp( targetRoll, -MaxCameraRollDegrees, MaxCameraRollDegrees );
		if ( dt > 0f )
			_cameraRoll = MathX.Lerp( _cameraRoll, targetRoll, Math.Clamp( dt * rollRate, 0f, 1f ), true );

		// 2. Dynamic FOV scale (slideFOVScale = 1.1 + subtle speed FOV + Stim/Phase/Grapple boost, suppressed in ADS).
		var targetFovScale = Titanfall2PilotParkourRules.ComputeTargetFovScale( IsSliding, IsWallrunning, HorizontalSpeed, adsBlend, Settings );
		if ( _tactical.IsValid() && _tactical.IsActive )
		{
			var tacticalFov = Titanfall2PilotTacticalRules.ComputeTacticalFovScale(
				_tactical.IsStimActive, _tactical.IsPhaseActive, _tactical.IsGrappling, adsBlend, _tactical.Settings );
			targetFovScale = MathF.Max( targetFovScale, tacticalFov );
		}
		if ( dt > 0f )
		{
			var fovTime = targetFovScale > _fovScale ? Settings.SlideFovLerpInTime : Settings.SlideFovLerpOutTime;
			var fovRate = fovTime > 0.01f ? 1f / fovTime : 6f;
			_fovScale = MathX.Lerp( _fovScale, targetFovScale, Math.Clamp( dt * fovRate, 0f, 1f ), true );
		}

		// 3. Mantle/ledge-hang clamps yaw to +-90 deg around facing into the wall without auto-turning.
		if ( mode.Mantle.IsActive )
		{
			mode.ClampMantleEyeAngles();
			var viewYaw = view.Rotation.Yaw();
			var clampedYaw = Titanfall2PilotParkourRules.ClampMantleViewYaw( viewYaw, mode.Mantle.WallNormal );
			var yawDelta = Angles.NormalizeAngle( clampedYaw - viewYaw );
			if ( MathF.Abs( yawDelta ) > 0.001f )
				view.Rotation = Rotation.FromYaw( yawDelta ) * view.Rotation;
		}

		if ( !_controller.ThirdPerson )
		{
			var crouchFraction = SmoothGroundCameraStance( mode, ref view );
			ApplyPilotEyeHeightAndSprintOffset( mode, crouchFraction, adsBlend, ref view );
			var traversal = GameObject.GetComponent<Titanfall2PilotTraversalPresentation>();
			var authored = mode.Mantle.IsActive && traversal.IsValid() ? traversal.SampleCameraRotation() : Rotation.Identity;
			if ( dt > 0f )
				_mantleCameraOffset = Rotation.Slerp( _mantleCameraOffset, authored, Math.Clamp( dt / MathF.Max( Settings.TraversalViewLerpInDuration, dt ), 0f, 1f ) );
			view.Rotation *= _mantleCameraOffset;
			var combatKick = _combat.IsValid() ? _combat.CameraKickAngles : Angles.Zero;
			var dipScale = 1f - adsBlend * 0.7f;
			view.Position += Vector3.Up * (_landingDip * dipScale);
			var totalPitch = combatKick.pitch;
			var totalYaw = combatKick.yaw;
			var totalRoll = _cameraRoll + combatKick.roll;
			if ( MathF.Abs( totalPitch ) > 0.01f || MathF.Abs( totalYaw ) > 0.01f || MathF.Abs( totalRoll ) > 0.01f )
				view.Rotation *= Rotation.From( new Angles( totalPitch, totalYaw, totalRoll ) );
		}

		if ( _controller.ThirdPerson )
		{
			_cameraDuck.Reset();
			_mantleCameraOffset = Rotation.Identity;
			_sprintCameraBlend = 0f;
		}

		if ( MathF.Abs( _fovScale - 1f ) > 0.001f )
			view.FieldOfView = Math.Clamp( view.FieldOfView * _fovScale, 35f, 120f );
	}

	float SmoothGroundCameraStance( Titanfall2PilotMoveMode mode, ref CameraView view )
	{
		// Host airborne duck shifts the body to preserve eye height. That must not
		// get a second camera displacement. Ground smoothing is entirely view-only.
		if ( !_controller.IsOnGround || mode.Mantle.IsActive || mode.Wallhang.IsActive || mode.Wallrun.IsActive )
		{
			_cameraDuck.Reset();
			return _controller.IsDucking ? 1f : 0f;
		}
		var crouched = _controller.IsDucking;
		var fraction = _cameraDuck.Sample( Time.NowDouble, crouched, fastDown: mode.Slide.IsActive );
		var standEye = _controller.BodyHeight - _controller.EyeDistanceFromTop;
		var duckEyeFromTop = _controller.DuckedEyeDistanceFromTop ?? (_controller.EyeDistanceFromTop - (_controller.HideBodyInFirstPerson ? 0f : 8f));
		var duckEye = _controller.DuckedHeight - duckEyeFromTop;
		var heightGap = standEye - duckEye;
		var offset = heightGap * ((crouched ? 1f : 0f) - fraction);
		if ( MathF.Abs( offset ) < 0.01f ) return fraction;
		var desired = view.Position + Vector3.Up * offset;
		if ( offset > 0f )
		{
			// The capsule may already be ducked under an overhang; never smooth the eye through it.
			var hit = mode.TraceWallRay( view.Position, desired );
			if ( hit.StartedSolid ) return fraction;
			if ( hit.Hit ) desired = hit.EndPosition - Vector3.Up * MathF.Min( 0.5f, hit.Distance );
		}
		view.Position = desired;
		return fraction;
	}

	void ApplyPilotEyeHeightAndSprintOffset( Titanfall2PilotMoveMode mode, float crouchFraction, float adsBlend, ref CameraView view )
	{
		if ( mode.Mantle.IsActive ) return;
		if ( !_controller.IsDucking && !IsSliding && crouchFraction < 0.05f )
		{
			var measured = _controller.EyePosition.z - WorldPosition.z;
			if ( float.IsFinite( measured ) && measured >= 40f && measured <= 84f )
				_cachedHostStandEyeHeight = measured;
		}

		var standOffset = Titanfall2PilotParkourRules.ComputeStandEyeHeightOffset( _cachedHostStandEyeHeight, crouchFraction, Settings );
		var sprintOffset = Titanfall2PilotParkourRules.ComputeSprintViewOffset( _sprintCameraBlend, adsBlend, Settings );
		var totalOffset = standOffset + sprintOffset;
		if ( MathF.Abs( totalOffset ) < 0.01f ) return;

		var desired = view.Position + Vector3.Up * totalOffset;
		if ( totalOffset > 0f )
		{
			var hit = mode.TraceWallRay( view.Position, desired );
			if ( hit.StartedSolid ) return;
			if ( hit.Hit ) desired = hit.EndPosition - Vector3.Up * MathF.Min( 0.5f, hit.Distance );
		}
		else
		{
			var minEyeZ = WorldPosition.z + 16f;
			if ( desired.z < minEyeZ ) desired.z = minEyeZ;
		}
		view.Position = desired;
	}

	void UpdatePackVisual()
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer || !_controller.IsValid() ) return;
		var body = _controller.Renderer;
		if ( !body.IsValid() ) return;

		if ( _packVisual.IsValid() && _packParentBody != body )
			DestroyPackVisual();

		if ( !_packVisual.IsValid() )
		{
			var spine = body.GetBoneObject( "spine_2" ) ?? body.GetBoneObject( "spine_1" ) ?? body.GameObject;
			if ( !spine.IsValid() ) return;

			var model = Titanfall2GameplayVisuals.GetModel( PackModelPath );
			_packVisual = new GameObject( spine, false, "TF2 Pilot Jump Kit" );
			_packVisual.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			_packVisual.LocalPosition = new Vector3( -7.5f, 0f, 1.5f );
			_packVisual.LocalRotation = Rotation.From( new Angles( 0f, 180f, 0f ) );
			_packVisual.LocalScale = 0.85f;

			if ( model is { IsError: false } )
			{
				var mr = _packVisual.AddComponent<ModelRenderer>();
				mr.Model = model;
				mr.RenderOptions.Game = true;
				mr.RenderOptions.Overlay = false;
				var center = model.Bounds.Center;
				_packVisual.LocalPosition = new Vector3( -7.5f, 0f, 1.5f ) - _packVisual.LocalRotation * (center * _packVisual.LocalScale);
			}

			var lightGo = new GameObject( _packVisual, true, "JumpKit Thruster Glow" );
			lightGo.LocalPosition = new Vector3( -4f, 0f, -4f );
			_thrusterLight = lightGo.AddComponent<PointLight>();
			_thrusterLight.LightColor = new Color( 0.18f, 0.72f, 1f );
			_thrusterLight.Radius = 64f;
			_thrusterLight.Shadows = false;

			_packVisual.Enabled = true;
			_packParentBody = body;
		}

		if ( _packVisual.IsValid() )
		{
			// Hide backpack in local first person so it never clips the camera.
			var show = IsProxy || _controller.ThirdPerson;
			_packVisual.Enabled = show;
			if ( _thrusterLight.IsValid() )
			{
				var baseGlow = 0.25f + _thrusterGlow * 2.2f;
				_thrusterLight.LightColor = new Color( 0.18f, 0.72f, 1f ) * baseGlow;
				_thrusterLight.Radius = 36f + _thrusterGlow * 54f;
			}
		}
	}

	void DestroyPackVisual()
	{
		if ( _packVisual.IsValid() ) _packVisual.Destroy();
		_packVisual = null;
		_thrusterLight = null;
		_packParentBody = null;
	}

	void UpdateCombatHud()
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer ) return;
		if ( !Equipped || IsProxy || !Scene.IsValid() || !_combat.IsValid() )
		{
			DestroyCombatHud();
			return;
		}
		if ( _combatHud.IsValid() ) return;

		_combatHud = new GameObject( Scene, false, "TF2 Pilot Combat HUD" );
		_combatHud.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_combatHud.AddComponent<ScreenPanel>().ZIndex = 95;
		var hud = _combatHud.AddComponent<Titanfall2PilotCombatHud>();
		hud.Parkour = this;
		hud.Combat = _combat;
		hud.Tactical = _tactical;
		_combatHud.AddComponent<Titanfall2PilotSpeedHud>().Parkour = this;
		_combatHud.Enabled = true;
	}

	void DestroyCombatHud()
	{
		if ( _combatHud.IsValid() ) _combatHud.Destroy();
		_combatHud = null;
	}
}

