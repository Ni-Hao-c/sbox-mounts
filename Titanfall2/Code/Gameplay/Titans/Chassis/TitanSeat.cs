/// <summary>Pure deterministic rules for piloted Titan locomotion, turning, wall sliding, and foot support.</summary>
internal static class Titanfall2TitanDriveRules
{
	internal const float StepHeight = 28f;
	internal const float WalkableNormalZ = 0.58f;
	internal const float Gravity = 1000f;
	internal const float MaxFallSpeed = 1200f;
	internal const float MaxTurnRateDegrees = 280f;
	const float TurnInterpolationArcToleranceDegrees = 0.5f;

	internal static float ChassisDashSpeed( Titanfall2TitanKit.Chassis kit ) => kit switch
	{
		Titanfall2TitanKit.Chassis.Ronin or Titanfall2TitanKit.Chassis.Northstar => 960f,
		Titanfall2TitanKit.Chassis.Legion or Titanfall2TitanKit.Chassis.Scorch => 700f,
		_ => 820f
	};

	internal static float ComputeTurnStep( float eyeYaw, float deltaTime )
	{
		if ( !float.IsFinite( eyeYaw ) || !float.IsFinite( deltaTime ) || deltaTime <= 0 ) return 0;
		var desired = eyeYaw * Math.Clamp( deltaTime * 16f, 0f, 1f );
		var minStep = MathF.Sign( eyeYaw ) * MathF.Min( MathF.Abs( eyeYaw ), 140f * deltaTime );
		var step = MathF.Abs( desired ) > MathF.Abs( minStep ) ? desired : minStep;
		var maxStep = MaxTurnRateDegrees * deltaTime;
		return Math.Clamp( step, -maxStep, maxStep );
	}

	/// <summary>
	/// Returns the uninterpolated chassis target rotation while FixedUpdate transform interpolation
	/// catches up to a seat turn step, keeping camera aim aligned with pilot.EyeAngles.
	/// </summary>
	internal static Rotation ResolveCameraChassisRotation(
		Rotation currentWorldRotation,
		bool isFixedUpdate,
		bool hasTurnTarget,
		Rotation turnStartRotation,
		Rotation turnTargetRotation,
		double now,
		double turnInterpEndTime )
	{
		if ( isFixedUpdate || !hasTurnTarget || !double.IsFinite( now ) || !double.IsFinite( turnInterpEndTime ) )
			return currentWorldRotation;
		if ( now >= turnInterpEndTime ) return currentWorldRotation;

		var stepDegrees = turnStartRotation.Distance( turnTargetRotation );
		if ( stepDegrees <= 0.0001f ) return currentWorldRotation;

		var fromStart = turnStartRotation.Distance( currentWorldRotation );
		var toTarget = currentWorldRotation.Distance( turnTargetRotation );
		var onInterpolationArc = fromStart + toTarget <= stepDegrees + TurnInterpolationArcToleranceDegrees;
		return onInterpolationArc ? turnTargetRotation : currentWorldRotation;
	}

	internal static Vector3 SlideDisplacement( Vector3 remaining, Vector3 hitNormal )
	{
		var flat = remaining.WithZ( 0 );
		var normal = hitNormal.WithZ( 0 );
		if ( normal.LengthSquared < 0.0001f ) return Vector3.Zero;
		normal = normal.Normal;
		var into = Vector3.Dot( flat, normal );
		if ( into >= 0 ) return flat;
		var slid = flat - normal * into;
		return Vector3.Dot( slid, flat ) > 0 ? slid : Vector3.Zero;
	}

	internal static bool HasMajorityFootSupport( bool centerSupported, int outerSupportedCount ) =>
		centerSupported || outerSupportedCount >= 2;
}

/// <summary>Frame input snapshot captured by Titanfall2PilotInputInterceptor in Stage.StartUpdate while piloting a Titan.</summary>
internal readonly record struct Titanfall2TitanCockpitInput(
	bool OffensePressed,
	bool OffenseDown,
	bool DefensePressed,
	bool DefenseDown,
	bool UtilityPressed,
	bool SmokePressed,
	bool MeleePressed,
	bool CorePressed,
	bool AdsDown,
	bool EjectPressed,
	bool DashPressed,
	bool CrouchDown,
	bool SprintDown );

/// <summary>Collision-checked embarkation and local/listen-host Titan controls.</summary>
[Title( "Titanfall 2 Titan Cockpit" ), Group( "Titanfall 2" )]
public sealed partial class Titanfall2TitanSeat : BaseChair, Component.IPressable, Sandbox.Movement.ISitTarget, ICameraModifier
{
	const float MinDriveTravelSquared = 0.000001f;
	const Titanfall2TraceMask DrivingMask = (Titanfall2TraceMask)((uint)Titanfall2TraceMask.NpcSolid | (uint)Titanfall2Contents.TitanClip);
	const Titanfall2TraceMask EmbarkMask = (Titanfall2TraceMask)((uint)Titanfall2TraceMask.PlayerSolid | (uint)Titanfall2TraceMask.ShotHull);
	[Property] public Titanfall2Npc Actor { get; set; }
	[Property] public float DriveSpeed { get; set; } = 180;
	[Property] public float EmbarkSeconds { get; set; } = 0.8f;
	[Property] public float EmbarkRange { get; set; } = 200;
	[Property] public bool AlignWithPilot { get; set; } = true;
	[Property] public string OffenseAction { get; set; } = "spray";
	[Property] public string DefenseAction { get; set; } = "toolmenu";
	// Keep the old serialized value; locomotion takes precedence if the bindings conflict.
	[Property] public string DefenseAltAction { get; set; } = "duck";
	[Property] public string UtilityAction { get; set; } = "drop";
	[Property] public string SmokeAction { get; set; } = "inspectmenu";
	[Property] public string MeleeAction { get; set; } = "flashlight";
	[Property] public string CoreAction { get; set; } = "noclip";
	[Property] public string EjectAction { get; set; } = "die";
	[Property] public string DashAction { get; set; } = "jump";
	[Property] public string IonLaserAction { get; set; } = "spray";
	[Property] public bool ShowHud { get; set; } = true;
	[Property] public bool ShowCockpit { get; set; } = true;
	[Sync( SyncFlags.FromHost )] public float EmbarkRemaining { get; private set; }
	[Sync( SyncFlags.FromHost )] public int SeatSerial { get; private set; }
	public bool IsDriving { get; private set; }
	[Sync( SyncFlags.FromHost )] public Vector3 DriveVelocity { get; private set; }
	public float DashRemainingVisual => _dashTime > 0 ? Math.Clamp( _dashTime / 0.24f, 0f, 1f ) : 0f;
	public Vector3 DashDirection => _dashDirection;
	public bool IsEmbarking => BoardingPilot.IsValid();
	public string StatusMessage => _messageTime > 0 ? _message : null;
	internal PlayerController LocalPilot => GetOccupant() is { IsProxy: false } pilot ? pilot
		: BoardingPilot is { IsProxy: false } boarding ? boarding : null;
	BaseInventoryComponent _pausedInventory;
	BaseCombatWeapon _pausedWeapon;
	bool _previousPumping;
	bool _previousViewEnabled;
	bool _capturedView;
	[Sync( SyncFlags.FromHost )] PlayerController BoardingPilot { get; set; }
	PlayerController _seatedPilot;
	GameObject _hud;
	GameObject _cockpitView;
	PlayerController _viewPilot;
	bool _previousThirdPerson;
	TimeUntil _dashTime;
	bool _phaseDashActive;
	float _hoverOriginZ;
	TimeUntil _entryGrace;
	TimeUntil _reentryDelay;
	TimeUntil _messageTime;
	string _message;
	Vector3 _dashDirection;
	float _verticalVelocity;
	bool _pausedAiNavigation;
	bool _hasInterceptedInput;
	bool _cockpitInputYielded;
	Titanfall2TitanCockpitInput _interceptedInput;
	Rotation _turnStartRotation;
	Rotation _turnTargetRotation;
	double _turnInterpEndTime;
	bool _hasTurnTarget;

	/// <summary>Only players currently in Pilot Combat State (Jump Kit equipped) may embark a Titan.</summary>
	public static bool HasPilotCombatState( PlayerController player ) =>
		player.IsValid() && player.GameObject.GetComponent<Titanfall2PilotParkour>() is { IsValid: true, Equipped: true };

	public override bool CanEnter( PlayerController player ) => Active && Actor is { Active: true, IsTitan: true, TitanCanAct: true, IsInTermination: false, IsTraversing: false }
		&& player.IsValid() && player.Active && player.Scene == Scene && !player.IsProxy && Networking.IsHost && !IsProxy && !Actor.IsProxy
		&& HasPilotCombatState( player ) && Titanfall2PilotBattery.IsPilotAlive( player ) && CanClaimCockpit( player ) && !IsTransitioning
		&& !player.GameObject.Tags.Has( Titanfall2PhaseDimension.PhasedTag ) && !Actor.GameObject.Tags.Has( Titanfall2PhaseDimension.PhasedTag )
		&& player.GetComponent<Titanfall2TitanRodeoMoveMode>() is not { IsAttached: true }
		&& SeatPosition.IsValid() && !BoardingPilot.IsValid() && _reentryDelay <= 0
		&& player.GetComponentInParent<BaseChair>() is null && base.CanEnter( player )
		&& !Scene.GetAllComponents<Titanfall2TitanSeat>().Any( seat => seat != this && seat.BoardingPilot == player )
		&& CanReachCockpit( player );

	Component.IPressable.Tooltip? Component.IPressable.GetTooltip( Component.IPressable.Event e ) => InteractionTooltip( e );
	bool Component.IPressable.CanPress( Component.IPressable.Event e ) => e.Source is PlayerController pilot && CanInteract( pilot );
	bool Component.IPressable.Press( Component.IPressable.Event e ) => e.Source is PlayerController pilot && TryInteract( pilot );

	/// <summary>Starts a cancellable boarding transition; remote-client driving is not enabled.</summary>
	public bool TryEmbark( PlayerController pilot )
	{
		if ( !CanEnter( pilot ) ) return false;
		if ( !BeginBoardingAnimation( pilot, disembarking: false ) ) return false;
		BoardingPilot = pilot;
		SeatSerial++;
		EmbarkRemaining = TransitionDuration;
		PauseInventory( pilot );
		PauseAiNavigation();
		SetMessage( "正在登乘 · 建立神经连接", 3 );
		return true;
	}

	bool CanReachCockpit( PlayerController pilot )
	{
		if ( pilot.WorldPosition.Distance( WorldPosition ) > Math.Clamp( EmbarkRange, 96, 400 ) ) return false;
		var trace = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( pilot.EyeTransform.Position,
			WorldPosition + Vector3.Up * (Actor.BodyHeight * 0.5f) ).IgnoreGameObjectHierarchy( pilot.GameObject )
			.WithoutTags( "trigger", "projectile" ), EmbarkMask );
		return !trace.StartedSolid && (!trace.Hit || trace.GameObject == GameObject
			|| trace.GameObject?.GetComponentInParent<Titanfall2Npc>() == Actor);
	}

	void TickEmbark()
	{
		if ( !Networking.IsHost || IsProxy ) return;
		if ( !BoardingPilot.IsValid() )
		{
			if ( EmbarkRemaining > 0 ) { SeatSerial++; EndBoardingAnimation(); RestoreInventory(); RestoreAiNavigation(); }
			BoardingPilot = null;
			EmbarkRemaining = 0;
			return;
		}
		if ( Actor is not { Active: true, TitanCanAct: true, IsInTermination: false } || !BoardingPilot.Active || BoardingPilot.GameObject.IsDestroyed || BoardingPilot.IsProxy || IsOccupied
			|| !HasPilotCombatState( BoardingPilot ) || !CanClaimCockpit( BoardingPilot ) || !CanReachCockpit( BoardingPilot ) )
		{
			CancelBoarding();
			return;
		}
		EmbarkRemaining = MathF.Max( 0, TransitionDuration - TransitionElapsed );
		if ( EmbarkRemaining > 0 ) return;
		var pilot = BoardingPilot;
		EndBoardingAnimation();
		BoardingPilot = null;
		SeatSerial++;
		_seatedPilot = pilot;
		PauseAiNavigation();
		SeatPosition.GetOrAddComponent<Titanfall2TitanSeatEscape>().Seat = this;
		// SitMoveMode owns physics transitions. Do not disable a body while Walk still ticks.
		pilot.GameObject.GetOrAddComponent<Sandbox.Movement.SitMoveMode>().Enabled = true;
		pilot.GameObject.SetParent( SeatPosition, false );
		pilot.GameObject.LocalTransform = global::Transform.Zero;
		_entryGrace = 0.6f;
		_verticalVelocity = 0;
		if ( AlignWithPilot ) Actor.Leader = pilot.GameObject;
		SetMessage( "神经连接完成 · 使用键离舱 · U 弹射", 4 );
	}

	void PauseAiNavigation()
	{
		if ( !Actor.IsValid() ) return;
		if ( Actor.Movement.IsValid() ) { Actor.Movement.Stop(); Actor.Movement.Enabled = false; }
		if ( Actor.Agent.IsValid() ) { Actor.Agent.Stop(); Actor.Agent.Enabled = false; }
		_pausedAiNavigation = true;
	}

	void RestoreAiNavigation()
	{
		if ( !_pausedAiNavigation ) return;
		_pausedAiNavigation = false;
		if ( !Actor.IsValid() || Actor.Dead ) return;
		if ( Actor.Agent.IsValid() && Actor.NavigationMode == Titanfall2Npc.Navigation.Ground && Actor.MoveSpeed > 0 )
			Actor.Agent.Enabled = true;
		if ( Actor.Movement.IsValid() && Actor.UsesEngineSchedules )
			Actor.Movement.Enabled = true;
	}

	internal void BeginFlightCoreHover()
	{
		_hoverOriginZ = WorldPosition.z;
		_verticalVelocity = 0f;
	}

	internal void ConsumeCockpitInput( in Titanfall2TitanCockpitInput input )
	{
		_driveCrouchHeld = input.CrouchDown;
		_driveSprintHeld = input.SprintDown;
		_driveAdsHeld = input.AdsDown;
		_driveInputCaptured = true;
		_driveInputYielded = false;
		_interceptedInput = input;
		_hasInterceptedInput = true;
		_cockpitInputYielded = false;
	}

	internal void OnCockpitInputYielded()
	{
		_driveCrouchHeld = _driveSprintHeld = _driveAdsHeld = _driveInputCaptured = false;
		_driveInputYielded = true;
		_cockpitInputYielded = true;
		_hasInterceptedInput = false;
		_interceptedInput = default;
		var kit = Actor?.GetComponent<Titanfall2TitanKit>();
		kit?.CancelCharge();
		kit?.ClearIonInput();
		kit?.ClearPrimaryAdsInput();
		kit?.ClearHoldDefenseInput();
	}

	protected override void OnUpdate()
	{
		SyncDriveColliderStance( IsCrouched );
		TickBoardingAnimation();
		if ( Networking.IsHost ) TickEmbark();
		UpdateHud();
		UpdateCockpitView();
		if ( IsTransitioning ) return;
		var pilot = GetOccupant();
		if ( !Networking.IsHost || Actor is not { TitanCanAct: true } || !pilot.IsValid() || pilot.IsProxy )
		{
			_hasInterceptedInput = false;
			_cockpitInputYielded = false;
			if ( !BoardingPilot.IsValid() ) RestoreInventory();
			return;
		}
		_seatedPilot = pilot;
		PauseInventory( pilot );
		if ( pilot.Mode is not Sandbox.Movement.SitMoveMode ) return;
		if ( Actor.IsInTermination )
		{
			_hasInterceptedInput = false;
			_cockpitInputYielded = false;
			return;
		}

		var yielded = _cockpitInputYielded;
		var hasInput = _hasInterceptedInput;
		var frameInput = _interceptedInput;
		_hasInterceptedInput = false;
		_cockpitInputYielded = false;
		if ( yielded ) return;

		var ejectPressed = hasInput ? frameInput.EjectPressed : (!string.IsNullOrWhiteSpace( EjectAction ) && Input.Pressed( EjectAction ));
		if ( _entryGrace <= 0 && ejectPressed )
		{
			Input.Clear( EjectAction );
			TryEjectPilot( pilot );
			return;
		}
		if ( _entryGrace <= 0 && Input.Pressed( "use" ) ) { TryDisembark( pilot ); return; }

		var aim = pilot.EyeTransform.ForwardRay;
		Actor.SetAnimationAimDirection( aim.Forward );
		var core = Actor.GetComponent<Titanfall2TitanCore>();
		core?.SetAim( aim );

		var corePressed = hasInput ? frameInput.CorePressed : (!string.IsNullOrWhiteSpace( CoreAction ) && Input.Pressed( CoreAction ));
		if ( corePressed )
		{
			if ( core?.TryActivate( aim, pilot.GameObject ) != true )
				SetMessage( core is { Supported: true } ? "核心尚未就绪" : "此机体的核心尚未接入", 2 );
			if ( !string.IsNullOrWhiteSpace( CoreAction ) ) Input.Clear( CoreAction );
		}

		if ( Actor.GetComponent<Titanfall2TitanKit>() is { } kit )
		{
			var isIon = kit.Kit == Titanfall2TitanKit.Chassis.Ion;
			var isMonarch = kit.Kit == Titanfall2TitanKit.Chassis.Monarch;
			var isLegion = kit.Kit == Titanfall2TitanKit.Chassis.Legion;
			var offensePressed = hasInput ? frameInput.OffensePressed : (!string.IsNullOrWhiteSpace( OffenseAction ) && Input.Pressed( OffenseAction ));
			var offenseDown = hasInput ? frameInput.OffenseDown : (!string.IsNullOrWhiteSpace( OffenseAction ) && Input.Down( OffenseAction ));
			var defensePressed = hasInput ? frameInput.DefensePressed
				: ((!string.IsNullOrWhiteSpace( EffectiveDefenseAction ) && Input.Pressed( EffectiveDefenseAction ))
					|| (!string.IsNullOrWhiteSpace( EffectiveDefenseAltAction ) && Input.Pressed( EffectiveDefenseAltAction )));
			var defenseDown = hasInput ? frameInput.DefenseDown
				: ((!string.IsNullOrWhiteSpace( EffectiveDefenseAction ) && Input.Down( EffectiveDefenseAction ))
					|| (!string.IsNullOrWhiteSpace( EffectiveDefenseAltAction ) && Input.Down( EffectiveDefenseAltAction )));
			var utilityPressed = hasInput ? frameInput.UtilityPressed : (!string.IsNullOrWhiteSpace( UtilityAction ) && Input.Pressed( UtilityAction ));
			var smokePressed = hasInput ? frameInput.SmokePressed : (!string.IsNullOrWhiteSpace( SmokeAction ) && Input.Pressed( SmokeAction ));
			var meleePressed = hasInput ? frameInput.MeleePressed : (!string.IsNullOrWhiteSpace( MeleeAction ) && Input.Pressed( MeleeAction ));
			var adsDown = hasInput ? frameInput.AdsDown : Input.Down( "attack2" );

			if ( isIon )
			{
				kit.SetIonInput( pilot, aim, adsDown, defenseDown );
				kit.UpdateCockpitChargeInput( pilot, aim, offensePressed, offenseDown, defensePressed: false, defenseDown: false );
				if ( offensePressed && kit.ActiveCharge == Titanfall2TitanChargeKind.None && kit.LastOffenseFailure is not null )
					SetMessage( kit.LastOffenseFailure, 2 );
			}
			else
			{
				// Retail Legion Predator Cannon uses attack_button_presses_ads: holding LMB also spins up the barrel.
				var primaryAdsInput = adsDown || (isLegion && Input.Down( "attack1" ));
				kit.SetPrimaryAdsInput( pilot, primaryAdsInput );
				if ( isMonarch || isLegion )
					kit.UpdateCockpitChargeInput( pilot, aim, offensePressed, offenseDown, defensePressed, defenseDown );
				if ( Titanfall2TitanChassisCatalog.Get( kit.Kit ).HoldDefense )
				{
					kit.SetHoldDefenseInput( pilot, aim, defenseDown );
					if ( offensePressed && !kit.TryOffense( aim, pilot.GameObject ) )
						SetMessage( kit.LastOffenseFailure ?? "战术技能冷却中", 2 );
				}
				else
				{
					if ( isLegion )
					{
						if ( offensePressed && !kit.IsLegionPowerShotCharging && kit.LastOffenseFailure is not null )
							SetMessage( kit.LastOffenseFailure, 2 );
					}
					else if ( offensePressed && !kit.TryOffense( aim, pilot.GameObject ) )
					{
						SetMessage( kit.LastOffenseFailure ?? "战术技能冷却中", 2 );
					}
					if ( !isMonarch && defensePressed && !kit.TryDefense( aim, pilot.GameObject ) )
						SetMessage( "防御技能冷却中", 2 );
					else if ( isMonarch && defensePressed && kit.ActiveCharge == Titanfall2TitanChargeKind.None && kit.DefenseRemaining > 0f )
						SetMessage( "防御技能冷却中", 2 );
				}
			}

			if ( utilityPressed )
			{
				if ( kit.TryUtility( aim, pilot.GameObject ) )
				{
					if ( kit.Kit == Titanfall2TitanKit.Chassis.Ronin )
					{
						var move = Input.AnalogMove;
						_dashDirection = (pilot.EyeTransform.Rotation * (move.LengthSquared > 0.01f ? move : Vector3.Forward)).WithZ( 0 ).Normal;
						_dashTime = 0.28f;
						_phaseDashActive = true;
					}
					else if ( kit.Kit == Titanfall2TitanKit.Chassis.Northstar )
					{
						_hoverOriginZ = WorldPosition.z;
						_verticalVelocity = 0f;
					}
				}
				else
				{
					SetMessage( kit.LastUtilityFailure ?? "辅助技能冷却中", 2 );
				}
			}

			if ( smokePressed && !kit.TryElectricSmoke( pilot.GameObject ) )
				SetMessage( kit.SmokeCharges <= 0 ? "反铁驭电子烟幕充能中（核心达 20% 获 1 发）" : "反铁驭电子烟幕冷却中", 2 );

			if ( meleePressed )
			{
				if ( !kit.TryTitanMelee( aim, pilot.GameObject ) )
					SetMessage( kit.LastMeleeFailure ?? "泰坦近战未就绪", 1 );
				else
					SetMessage( null, 0 );
			}

			var dashPressed = hasInput ? frameInput.DashPressed : (!string.IsNullOrWhiteSpace( DashAction ) && Input.Pressed( DashAction ));
			if ( dashPressed && kit.TryDash() )
			{
				var move = Input.AnalogMove;
				_dashDirection = (pilot.EyeTransform.Rotation * (move.LengthSquared > 0.01f ? move : Vector3.Forward)).WithZ( 0 ).Normal;
				_dashTime = kit.Kit is Titanfall2TitanKit.Chassis.Northstar or Titanfall2TitanKit.Chassis.Ronin ? 0.16f : 0.22f;
				_phaseDashActive = false;
			}
		}
		if ( Input.Pressed( "reload" ) ) Actor.StartReload();
		var coreAuto = core is { SwordCoreActive: true } or { FlightCoreActive: true };
		var wantsFire = Actor.PrimaryAutomatic || coreAuto ? Input.Down( "attack1" ) : Input.Pressed( "attack1" );
		if ( wantsFire ) Actor.Fire( aim, pilot.GameObject, piloted: true );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || IsProxy ) return;
		if ( Actor is not { Active: true, TitanCanAct: true, IsInTermination: false } || IsTransitioning || BoardingPilot.IsValid()
			|| GetOccupant() is not { IsProxy: false } pilot || pilot.Mode is not Sandbox.Movement.SitMoveMode )
		{
			StopDriveLocomotion( releaseStance: !IsTransitioning );
			return;
		}
		IsDriving = false;
		DriveVelocity = Vector3.Zero;
		PauseAiNavigation();
		var kit = Actor.GetComponent<Titanfall2TitanKit>();
		var turnScale = kit.IsValid() ? kit.CurrentTurnRateMultiplier : 1f;
		var angles = pilot.EyeAngles;
		var turn = Titanfall2TitanDriveRules.ComputeTurnStep( angles.yaw, Time.Delta * turnScale );
		if ( MathF.Abs( turn ) > 0.001f )
		{
			var beforeTurn = WorldRotation;
			var afterTurn = beforeTurn * Rotation.FromYaw( turn );
			WorldRotation = afterTurn;
			_turnStartRotation = beforeTurn;
			_turnTargetRotation = afterTurn;
			_turnInterpEndTime = Time.NowDouble + Time.Delta;
			_hasTurnTarget = true;
			pilot.EyeAngles = angles.WithYaw( angles.yaw - turn );
		}
		else if ( _hasTurnTarget && Time.NowDouble >= _turnInterpEndTime )
		{
			_hasTurnTarget = false;
		}
		TickDriveLocomotion( pilot, kit );
	}

	internal bool TryDrive( Vector3 displacement )
	{
		if ( !Networking.IsHost || IsProxy || !Active || Actor is not { Active: true, TitanCanAct: true } || !displacement.IsFinite ) return false;
		var dt = MathF.Max( Time.Delta, 0.001f );
		if ( displacement.LengthSquared > 0.001f && Actor.GetComponent<Titanfall2TetherConstraint>() is { HasTethers: true } tether )
			displacement = tether.Constrain( Actor, displacement / dt, dt ) * dt;
		var kit = Actor.GetComponent<Titanfall2TitanKit>();
		var core = Actor.GetComponent<Titanfall2TitanCore>();
		var flightCore = core is { FlightCoreActive: true };
		var hovering = kit is { IsHovering: true } || flightCore;
		var phasing = kit is { IsPhasing: true };
		var horizontal = displacement.WithZ( 0 );
		var hull = DriveHull( IsCrouched );
		var radius = hull.Maxs.x;
		var startPosition = WorldPosition;
		var current = startPosition + Vector3.Up * Titanfall2TitanStanceRules.MoveHullLift;
		_driveGrounded = false;

		// Recover cleanly if the chassis began slightly embedded in terrain or a curb.
		var startCheck = TraceHull( hull, current, current, DrivingMask, phasing );
		if ( startCheck.StartedSolid )
		{
			var lifted = startPosition + Vector3.Up * Titanfall2TitanDriveRules.StepHeight;
			var liftCheck = TraceHull( hull, lifted, lifted, DrivingMask, phasing );
			if ( liftCheck.StartedSolid ) return false;
			current = lifted;
		}

		var remaining = horizontal;
		for ( var slide = 0; slide < 2 && remaining.LengthSquared > MinDriveTravelSquared; slide++ )
		{
			var step = TraceHull( hull, current, current + remaining, DrivingMask, phasing );
			if ( step.StartedSolid ) break;
			if ( !step.Hit || step.Fraction >= 0.999f )
			{
				current = step.EndPosition;
				remaining = Vector3.Zero;
				break;
			}

			// Attempt stepping over curbs, stairs, and low rubble before sliding along the obstacle.
			if ( TryStepUp( hull, current, remaining, step.EndPosition, out var steppedPosition ) )
			{
				current = steppedPosition;
				remaining = Vector3.Zero;
				break;
			}

			current = step.EndPosition;
			remaining = Titanfall2TitanDriveRules.SlideDisplacement( remaining * (1f - step.Fraction), step.Normal );
		}

		if ( hovering )
		{
			var targetZ = _hoverOriginZ + (flightCore ? 420f : 320f);
			var desiredStep = Math.Clamp( (targetZ - current.z) * 3.8f, -140f, 450f ) * dt;
			var lift = TraceHull( hull, current, current + Vector3.Up * desiredStep, DrivingMask, phasing );
			WorldPosition = lift.StartedSolid ? current : lift.EndPosition;
			_verticalVelocity = 0;
		}
		else
		{
			var snapDrop = Titanfall2TitanDriveRules.StepHeight + 36f;
			var ground = TraceHull( hull, current, current - Vector3.Up * snapDrop, DrivingMask );
			if ( ground.Hit && !ground.StartedSolid && ground.Normal.z >= Titanfall2TitanDriveRules.WalkableNormalZ
				&& HasFootSupport( ground.EndPosition, radius, DrivingMask ) )
			{
				WorldPosition = ground.EndPosition;
				_verticalVelocity = 0;
				_driveGrounded = true;
			}
			else
			{
				// Allow smooth drops off ledges/ramps instead of locking the Titan in place.
				_verticalVelocity = MathF.Max( -Titanfall2TitanDriveRules.MaxFallSpeed,
					_verticalVelocity - Titanfall2TitanDriveRules.Gravity * dt );
				var fallDistance = MathF.Max( 0, current.z - startPosition.z ) - _verticalVelocity * dt;
				var fall = TraceHull( hull, current, current - Vector3.Up * fallDistance, DrivingMask );
				if ( fall.StartedSolid ) return false;
				WorldPosition = fall.EndPosition;
				if ( fall.Hit && fall.Normal.z >= Titanfall2TitanDriveRules.WalkableNormalZ ) _verticalVelocity = 0;
			}
		}

		var moved = WorldPosition - startPosition;
		if ( moved.LengthSquared <= MinDriveTravelSquared ) return false;
		DriveVelocity = moved / dt;
		IsDriving = DriveVelocity.WithZ( 0 ).LengthSquared > 1f;
		return true;
	}

	bool TryStepUp( BBox hull, Vector3 current, Vector3 remaining, Vector3 unsteppedEnd, out Vector3 result )
	{
		result = default;
		var up = TraceHull( hull, current, current + Vector3.Up * Titanfall2TitanDriveRules.StepHeight, DrivingMask );
		if ( up.StartedSolid || (up.EndPosition.z - current.z) < 4f ) return false;
		var forward = TraceHull( hull, up.EndPosition, up.EndPosition + remaining, DrivingMask );
		if ( forward.StartedSolid ) return false;
		var unsteppedDist = (unsteppedEnd - current).WithZ( 0 ).LengthSquared;
		var steppedDist = (forward.EndPosition - up.EndPosition).WithZ( 0 ).LengthSquared;
		if ( steppedDist <= unsteppedDist + 0.25f ) return false;
		var down = TraceHull( hull, forward.EndPosition, forward.EndPosition - Vector3.Up * (Titanfall2TitanDriveRules.StepHeight + 8f), DrivingMask );
		if ( down.StartedSolid || !down.Hit || down.Normal.z < Titanfall2TitanDriveRules.WalkableNormalZ ) return false;
		result = down.EndPosition + Vector3.Up * 2f;
		return true;
	}

	SceneTraceResult TraceHull( BBox hull, Vector3 start, Vector3 end, Titanfall2TraceMask mask, bool ignoreActors = false )
	{
		var trace = Scene.Trace.Box( hull, start, end ).IgnoreGameObjectHierarchy( GameObject );
		trace = ignoreActors
			? trace.WithoutTags( "trigger", "projectile", "tether-trap", "npc", "player" )
			: trace.WithoutTags( "trigger", "projectile", "tether-trap" );
		return Titanfall2CollisionQueries.Run( trace, mask );
	}

	bool HasFootSupport( Vector3 position, float radius, Titanfall2TraceMask mask )
	{
		var edge = radius * 0.55f;
		var centerHit = ProbeFoot( position, position.z, mask );
		if ( centerHit ) return true;
		var outerHits = 0;
		Vector3[] outer = [new( edge, edge, 0 ), new( edge, -edge, 0 ), new( -edge, edge, 0 ), new( -edge, -edge, 0 )];
		foreach ( var offset in outer )
		{
			if ( ProbeFoot( position + offset, position.z, mask ) ) outerHits++;
		}
		return Titanfall2TitanDriveRules.HasMajorityFootSupport( centerHit, outerHits );
	}

	bool ProbeFoot( Vector3 foot, float referenceZ, Titanfall2TraceMask mask )
	{
		var hit = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( foot + Vector3.Up * (Titanfall2TitanDriveRules.StepHeight + 12f),
			foot - Vector3.Up * (Titanfall2TitanDriveRules.StepHeight + 16f) )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "projectile", "tether-trap" ), mask );
		return !hit.StartedSolid && hit.Hit && hit.Normal.z >= Titanfall2TitanDriveRules.WalkableNormalZ
			&& MathF.Abs( hit.EndPosition.z - referenceZ ) <= Titanfall2TitanDriveRules.StepHeight + 16f;
	}

	/// <summary>Finds a grounded exit reachable without crossing world or imported player clips.</summary>
	internal bool TryFindExit( PlayerController pilot, out Vector3 position, bool emergency = false )
	{
		position = default;
		if ( !pilot.IsValid() || !Actor.IsValid() ) return false;
		var radius = Math.Clamp( pilot.BodyRadius, 8, 48 );
		var hull = new BBox( new Vector3( -radius, -radius, 1 ), new Vector3( radius, radius, Math.Clamp( pilot.BodyHeight, 32, 128 ) ) );
		var facing = pilot.EyeTransform.Forward.WithZ( 0 ).Normal;
		if ( facing.LengthSquared < 0.1f ) facing = WorldRotation.Forward;
		var origin = WorldPosition + Vector3.Up * 2;
		var candidates = Enumerable.Range( 0, emergency ? 24 : 12 ).Select( index =>
		{
			var direction = Rotation.FromYaw( index * 30 ) * facing;
			return (Direction: direction, Point: WorldPosition + direction * (Actor.BodyRadius + radius + 26 + (index / 12) * 72));
		} ).OrderByDescending( candidate => Vector3.Dot( candidate.Direction, facing ) );
		foreach ( var candidate in candidates )
		{
			var lateral = TraceHull( hull, origin, candidate.Point + Vector3.Up * 2, Titanfall2TraceMask.PlayerSolid );
			if ( lateral.StartedSolid || lateral.Hit ) continue;
			var floor = TraceHull( hull, lateral.EndPosition + Vector3.Up * 20, lateral.EndPosition - Vector3.Up * 64, Titanfall2TraceMask.PlayerSolid );
			if ( floor.StartedSolid || !floor.Hit || floor.Normal.z < 0.65f ) continue;
			var fit = TraceHull( hull, floor.EndPosition + Vector3.Up, floor.EndPosition + Vector3.Up * 1.1f, Titanfall2TraceMask.PlayerSolid );
			if ( fit.Hit || fit.StartedSolid || !HasFootSupport( floor.EndPosition + Vector3.Up, radius, Titanfall2TraceMask.PlayerSolid ) ) continue;
			position = floor.EndPosition + Vector3.Up;
			return true;
		}
		if ( !emergency ) return false;
		var above = WorldPosition + Vector3.Up * (Actor.BodyHeight + 12);
		var escape = TraceHull( hull, pilot.WorldPosition, above, Titanfall2TraceMask.PlayerSolid );
		if ( escape.StartedSolid || escape.Hit ) return false;
		position = above;
		return true;
	}

	public bool TryDisembark( PlayerController pilot, bool emergency = false )
	{
		if ( !Networking.IsHost || IsProxy || !pilot.IsValid() || !ContainsPilot( pilot ) || (!emergency && _entryGrace > 0) ) return false;
		if ( !emergency )
		{
			if ( IsTransitioning || Actor is not { Active: true, TitanCanAct: true, IsInTermination: false } ) return false;
			var kit = Actor.GetComponent<Titanfall2TitanKit>();
			var core = Actor.GetComponent<Titanfall2TitanCore>();
			if ( kit is { IsHovering: true } or { IsLegionPowerShotCharging: true } || core is { FlightCoreActive: true } || (core is { IsCharging: true } && kit is { Kit: Titanfall2TitanKit.Chassis.Scorch }) )
			{
				SetMessage( "滞空或蓄力期间无法离舱", 2 );
				return false;
			}
			if ( !TryFindExit( pilot, out _ ) || !TryStandForInteraction() ) { SetMessage( "出口受阻 · 请移动泰坦后重试", 3 ); return false; }
			return BeginBoardingAnimation( pilot, disembarking: true );
		}
		Angles? exitLook = IsDisembarking ? _disembarkLook : null;
		EndBoardingAnimation();
		return FinishDisembark( pilot, emergency: true, exitLook );
	}

	bool FinishDisembark( PlayerController pilot, bool emergency, Angles? exitLook = null )
	{
		if ( !TryFindExit( pilot, out var exit, emergency ) )
		{
			if ( !emergency ) { SetMessage( "出口受阻 · 请移动泰坦后重试", 3 ); return false; }
			// Destruction must not delete a child pilot, even inside a sealed room.
			exit = pilot.WorldPosition;
		}
		var look = exitLook ?? pilot.EyeTransform.Rotation.Angles();
		pilot.GameObject.SetParent( null, true );
		pilot.WorldPosition = exit;
		pilot.EyeAngles = look;
		RestoreInventory();
		_seatedPilot = null;
		SeatSerial++;
		_reentryDelay = 1.65f;
		StopDriveLocomotion( releaseStance: true );
		Actor?.GetComponent<Titanfall2TitanCore>()?.CancelForTitanLife();
		_dashTime = 0;
		_phaseDashActive = false;
		_verticalVelocity = 0;
		RestoreAiNavigation();
		return true;
	}

	/// <summary>Host-authoritative active ejection. Ordinary disembarkation does not destroy the chassis.</summary>
	public bool TryEjectPilot( PlayerController pilot )
	{
		if ( !Networking.IsHost || IsProxy || !Active || Actor is not { Active: true, IsTitan: true, TitanCanAct: true }
			|| IsTransitioning || !pilot.IsValid() || pilot.IsProxy || !pilot.Active || !ContainsPilot( pilot ) || GetOccupant() != pilot ) return false;
		var radius = Math.Clamp( pilot.BodyRadius, 8, 48 );
		var hull = new BBox( new Vector3( -radius, -radius, 1 ), new Vector3( radius, radius, Math.Clamp( pilot.BodyHeight, 32, 128 ) ) );
		var above = WorldPosition + Vector3.Up * (Actor.BodyHeight + 12);
		var clearance = TraceHull( hull, pilot.WorldPosition, above, Titanfall2TraceMask.PlayerSolid );
		Vector3 exit;
		if ( !clearance.StartedSolid && !clearance.Hit ) exit = above;
		else if ( !TryFindExit( pilot, out exit, emergency: true ) )
		{
			SetMessage( "弹射出口受阻 · 请移动泰坦后重试", 3 );
			return false;
		}
		if ( !Actor.BeginTitanEjection() ) return false;
		GetComponent<Titanfall2TitanRodeo>()?.ReleaseRider();
		var look = pilot.EyeTransform.Rotation.Angles();
		pilot.GameObject.SetParent( null, true );
		pilot.WorldPosition = exit;
		pilot.EyeAngles = look;
		RestoreInventory();
		_seatedPilot = null;
		SeatSerial++;
		StopDriveLocomotion( releaseStance: true );
		_dashTime = 0;
		_phaseDashActive = false;
		_verticalVelocity = 0;
		RestoreAiNavigation();
		var speed = 1500f + Random.Shared.NextSingle() * 200f;
		if ( Actor.Role == Titanfall2Npc.FrontierRole.NukeTitan ) speed += 400;
		var gravityScale = pilot.Body.IsValid() && float.IsFinite( pilot.Body.GravityScale ) ? MathF.Max( 0, pilot.Body.GravityScale ) : 1;
		// sh_titan.gnut: 270 degrees pitch, then -5 degrees, speed * sqrt(gravityscale).
		var velocity = (Vector3.Up * MathF.Cos( 5 * MathF.PI / 180 ) - WorldRotation.Forward * MathF.Sin( 5 * MathF.PI / 180 ))
			* speed * MathF.Sqrt( gravityScale );
		if ( !pilot.GameObject.IsDestroyed )
			pilot.GameObject.GetOrAddComponent<Titanfall2EjectionImpulse>().Launch( pilot, velocity );
		SetMessage( "驾驶员弹射 · 泰坦自毁", 3 );
		return true;
	}

	bool ContainsPilot( PlayerController pilot )
	{
		for ( var parent = pilot.GameObject.Parent; parent.IsValid(); parent = parent.Parent )
			if ( parent == SeatPosition || parent == GameObject ) return true;
		return false;
	}

	void Sandbox.Movement.ISitTarget.AskToLeave( PlayerController player ) { if ( _entryGrace <= 0 ) TryDisembark( player ); }
	public override bool CanLeave( PlayerController player ) => TryFindExit( player, out _ );
	public new void Eject( PlayerController player ) => TryDisembark( player, emergency: true );

	void PauseInventory( PlayerController pilot )
	{
		var inventory = pilot.GetComponent<BaseInventoryComponent>();
		if ( inventory == _pausedInventory && pilot == _viewPilot ) return;
		RestoreInventory();
		_viewPilot = pilot;
		_previousThirdPerson = pilot.ThirdPerson;
		pilot.ThirdPerson = false;
		_pausedInventory = inventory;
		if ( !inventory.IsValid() ) return;
		_previousPumping = inventory.ManualPumping;
		inventory.ManualPumping = true;
		_pausedWeapon = inventory.ActiveItem as BaseCombatWeapon;
		if ( _pausedWeapon?.ViewModel.IsValid() == true ) { _capturedView = true; _previousViewEnabled = _pausedWeapon.ViewModel.Enabled; _pausedWeapon.ViewModel.Enabled = false; }
		pilot.GetComponentInChildren<Titanfall2WeaponSoundEmitter>()?.StopFiring();
	}
	void RestoreInventory()
	{
		var kit = Actor?.GetComponent<Titanfall2TitanKit>();
		kit?.ClearIonInput();
		kit?.ClearPrimaryAdsInput();
		kit?.ClearHoldDefenseInput();
		_dashTime = 0;
		if ( _viewPilot.IsValid() ) _viewPilot.ThirdPerson = _previousThirdPerson;
		_viewPilot = null;
		if ( _pausedInventory.IsValid() ) _pausedInventory.ManualPumping = _previousPumping;
		if ( _capturedView && _pausedWeapon?.ViewModel.IsValid() == true ) _pausedWeapon.ViewModel.Enabled = _previousViewEnabled;
		_capturedView = false;
		_pausedInventory = null;
		_pausedWeapon = null;
	}

	internal Titanfall2TitanCockpitView CockpitView => _cockpitView.IsValid() ? _cockpitView.GetComponent<Titanfall2TitanCockpitView>() : null;
	void SetMessage( string message, float seconds ) { _message = message; _messageTime = seconds; }
	void UpdateHud()
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer ) return;
		if ( !ShowHud || !LocalPilot.IsValid() ) { if ( _hud.IsValid() ) _hud.Destroy(); return; }
		if ( _hud.IsValid() ) return;
		_hud = new GameObject( Scene, false, "Titan Cockpit HUD" );
		_hud.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_hud.AddComponent<ScreenPanel>().ZIndex = 120;
		_hud.AddComponent<Titanfall2TitanCockpitHud>().Seat = this;
		_hud.Enabled = true;
	}
	void UpdateCockpitView()
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer ) return;
		if ( !ShowCockpit || IsTransitioning || !IsOccupied || !LocalPilot.IsValid() || Actor is not { Dead: false } )
		{
			if ( _cockpitView.IsValid() ) _cockpitView.Destroy();
			return;
		}
		if ( _cockpitView.IsValid() ) return;
		_cockpitView = new GameObject( Scene, false, "Titan Cockpit View" );
		_cockpitView.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_cockpitView.AddComponent<Titanfall2TitanCockpitView>().Seat = this;
		_cockpitView.Enabled = true;
	}
	internal void ReleaseSeat()
	{
		EndBoardingAnimation();
		// Default component queries omit disabled children. Keep the actual pilot
		// so disabling a Titan root cannot hide the passenger before we unparent it.
		var pilot = _seatedPilot.IsValid() ? _seatedPilot : GetComponentInChildren<PlayerController>( true );
		if ( Networking.IsHost && pilot.IsValid() ) TryDisembark( pilot, emergency: true );
		_seatedPilot = null;
		if ( Networking.IsHost && !IsProxy )
		{
			if ( BoardingPilot.IsValid() || EmbarkRemaining > 0 ) SeatSerial++;
			BoardingPilot = null;
			EmbarkRemaining = 0;
		}
		RestoreInventory();
		if ( Networking.IsHost && !IsProxy ) StopDriveLocomotion( releaseStance: true );
		else SyncDriveColliderStance( false );
		_dashTime = 0;
		_phaseDashActive = false;
		_verticalVelocity = 0;
		RestoreAiNavigation();
		if ( _hud.IsValid() ) _hud.Destroy();
		if ( _cockpitView.IsValid() ) _cockpitView.Destroy();
	}
	protected override void OnEnabled() => Scene?.GetSystem<Titanfall2PilotInputInterceptor>()?.RegisterSeat( this );
	protected override void OnDisabled()
	{
		Scene?.GetSystem<Titanfall2PilotInputInterceptor>()?.UnregisterSeat( this );
		ReleaseSeat();
	}
	protected override void OnDestroy()
	{
		Scene?.GetSystem<Titanfall2PilotInputInterceptor>()?.UnregisterSeat( this );
		ReleaseSeat();
	}
	public override void OnDamage( in DamageInfo damage ) { }
}

/// <summary>Detach before the engine starts recursively destroying the cockpit's children.</summary>
[Hide]
public sealed class Titanfall2TitanSeatEscape : Component
{
	[Property] public Titanfall2TitanSeat Seat { get; set; }
	public override void OnParentDestroy() { if ( Seat.IsValid() ) Seat.ReleaseSeat(); }
}
