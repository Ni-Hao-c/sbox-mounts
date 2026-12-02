using Sandbox.Movement;
using Sandbox.UI;

internal static class Titanfall2TitanBoardingRules
{
	internal const float EmbarkCameraBlendSeconds = 0.5f;
	internal const float EmbarkFadeSeconds = 0.3f;
	internal const float EmbarkFadeHoldSeconds = 0.15f;
	internal const float DisembarkFadeHoldSeconds = 0.12f;
	internal const float DisembarkFadeOutSeconds = 0.2f;

	internal static bool CanClaim( bool friendly, bool hasOwner, bool ownsTitan ) => friendly && (!hasOwner || ownsTitan);
	internal static string Subclass( Titanfall2TitanKit.Chassis chassis, string model ) =>
		(model ?? "").Contains( "/buddy/", StringComparison.OrdinalIgnoreCase ) ? "buddy" : chassis switch
		{
			Titanfall2TitanKit.Chassis.Scorch or Titanfall2TitanKit.Chassis.Legion => "ogre",
			Titanfall2TitanKit.Chassis.Northstar or Titanfall2TitanKit.Chassis.Ronin => "stryder",
			_ => "atlas"
		};
	internal static string GroundDirection( Vector3 localOffset ) => MathF.Abs( localOffset.x ) >= MathF.Abs( localOffset.y )
		? localOffset.x >= 0 ? "front" : "behind" : localOffset.y >= 0 ? "left" : "right";

	internal static float CameraBlendWeight( float elapsed, float blendDuration, bool disembarking )
	{
		if ( disembarking || blendDuration <= 0f ) return 1f;
		var t = Math.Clamp( elapsed / blendDuration, 0f, 1f );
		return t * t * (3f - 2f * t);
	}

	internal static float FadeAlpha( float elapsed, float fadeIn, float hold, float fadeOut )
	{
		if ( elapsed < 0f ) return 0f;
		if ( fadeIn > 0f && elapsed < fadeIn ) return Math.Clamp( elapsed / fadeIn, 0f, 1f );
		var holdEnd = MathF.Max( 0f, fadeIn ) + MathF.Max( 0f, hold );
		if ( elapsed < holdEnd ) return 1f;
		if ( fadeOut <= 0f ) return 0f;
		return Math.Clamp( 1f - (elapsed - holdEnd) / fadeOut, 0f, 1f );
	}
}

public sealed partial class Titanfall2TitanSeat
{
	public enum InteractionStage { None, Embarking, Disembarking }
	[Sync( SyncFlags.FromHost )] public InteractionStage Transition { get; private set; }
	[Sync( SyncFlags.FromHost )] public float TransitionDuration { get; private set; }
	[Sync( SyncFlags.FromHost )] public double TransitionStartedAt { get; private set; }
	public bool IsTransitioning => Transition != InteractionStage.None;
	public bool IsDisembarking => Transition == InteractionStage.Disembarking;
	public string InteractionDiagnostic { get; private set; }
	public string InteractionPilotSequence { get; private set; }
	public string InteractionTitanSequence { get; private set; }
	internal float TransitionElapsed => MathF.Max( 0, (float)(Time.NowDouble - TransitionStartedAt) );
	PlayerController _transitionPilot;
	Titanfall2TitanInteractionPresentation _interactionPresentation;
	Titanfall2TitanBoardingMoveMode _boardingMoveMode;
	Vector3 _boardingOrigin;
	Transform _boardingCameraStart;
	bool _embarkFadeTriggered;
	Angles _disembarkLook;

	bool CanClaimCockpit( PlayerController pilot ) => Actor.IsValid() && pilot.IsValid()
		&& Titanfall2TitanBoardingRules.CanClaim( Actor.Friendly, Actor.Leader.IsValid(), Actor.Leader == pilot.GameObject );

	bool WantsRodeo( PlayerController pilot ) => !CanClaimCockpit( pilot ) || IsOccupied
		|| pilot.UseInputControls && Input.Down( pilot.DuckButton );
	bool CanInteract( PlayerController pilot ) => WantsRodeo( pilot )
		? GetComponent<Titanfall2TitanRodeo>()?.CanMount( pilot ) == true : CanEnter( pilot );
	bool TryInteract( PlayerController pilot ) => WantsRodeo( pilot )
		? GetComponent<Titanfall2TitanRodeo>()?.TryMount( pilot ) == true : TryEmbark( pilot );

	Component.IPressable.Tooltip? InteractionTooltip( Component.IPressable.Event e )
	{
		if ( Actor is not { TitanCanAct: true } ) return null;
		var text = IsTransitioning ? IsDisembarking ? "正在离舱" : "正在登乘"
			: e.Source is PlayerController pilot && !HasPilotCombatState( pilot ) ? "需先穿戴铁驭跃升背包"
			: !Actor.Friendly ? "训牛术 · 拔电池 / 携带电池时投雷"
			: IsOccupied || Actor.Leader.IsValid() && e.Source is PlayerController other && Actor.Leader != other.GameObject
				? "搭乘友方泰坦 · 携带电池时补给"
			: "登乘泰坦 · 按住蹲伏键搭乘背部";
		return new Component.IPressable.Tooltip( Actor.DisplayName ?? "泰坦", "airline_seat_recline_normal", text );
	}

	bool BeginBoardingAnimation( PlayerController pilot, bool disembarking )
	{
		if ( IsTransitioning || !pilot.IsValid() || pilot.GameObject.IsDestroyed || !Actor.Renderer.IsValid() ) return false;
		if ( disembarking ) _disembarkLook = pilot.EyeTransform.Rotation.Angles();
		else TryStandForInteraction();
		var subclass = Titanfall2TitanBoardingRules.Subclass( Actor.GetComponent<Titanfall2TitanKit>()?.Kit ?? default, Actor.ModelPath );
		var localOffset = Actor.WorldRotation.Inverse * (pilot.WorldPosition - Actor.WorldPosition);
		var direction = Titanfall2TitanBoardingRules.GroundDirection( localOffset );
		var crouchDisembark = disembarking && (IsCrouched || !HasStandingClearance());
		var aboveEmbark = !disembarking && localOffset.z >= 140f;
		var airGrabEmbark = !disembarking && !aboveEmbark && !pilot.IsOnGround && localOffset.z >= 72f;
		var pilotSequence = disembarking
			? (crouchDisembark ? $"pt_dismount_{subclass}_crouch" : $"pt_dismount_{subclass}_stand")
			: aboveEmbark ? $"pt_mount_{subclass}_above_close"
			: airGrabEmbark ? $"pt_mount_{subclass}_above_grab"
			: $"pt_mount_{subclass}_stand_{direction}";
		var titanSequence = disembarking
			? (crouchDisembark ? "at_dismount_crouch" : "at_dismount_stand")
			: aboveEmbark ? "at_mount_stand_above_close"
			: airGrabEmbark ? "at_mount_stand_above_grab"
			: $"at_mount_stand_{direction}";
		var ident = Actor.MountIdent ?? "titanfall2";
		var model = Titanfall2TitanInteractionAssets.PilotModel( ident );
		var arms = Titanfall2TitanInteractionAssets.ArmsModel( ident );
		var povDisembark = crouchDisembark ? $"ptpov_dismount_{subclass}_crouch" : $"ptpov_dismount_{subclass}_stand";
		var began = Titanfall2TitanInteractionPresentation.TryBegin( Actor.Renderer, pilot.GameObject, model,
			pilotSequence, titanSequence, "hijack", out var presentation, out var diagnostic,
			disembarking ? arms : null, disembarking ? povDisembark : null );
		if ( !began && (crouchDisembark || aboveEmbark || airGrabEmbark) )
		{
			// Fallback cleanly to standard ground/stand clip if optional variant is absent from the rig.
			pilotSequence = disembarking ? $"pt_dismount_{subclass}_stand" : $"pt_mount_{subclass}_stand_{direction}";
			titanSequence = disembarking ? "at_dismount_stand" : $"at_mount_stand_{direction}";
			began = Titanfall2TitanInteractionPresentation.TryBegin( Actor.Renderer, pilot.GameObject, model,
				pilotSequence, titanSequence, "hijack", out presentation, out diagnostic,
				disembarking ? arms : null, disembarking ? $"ptpov_dismount_{subclass}_stand" : null );
		}
		if ( !began )
		{
			InteractionDiagnostic = diagnostic;
			SetMessage( "登离舱动画资源不可用", 4 );
			Titanfall2Log.Warning( $"Titan interaction refused: {diagnostic}" );
			return false;
		}
		_interactionPresentation = presentation;
		InteractionDiagnostic = diagnostic;
		InteractionPilotSequence = pilotSequence;
		InteractionTitanSequence = titanSequence;
		TransitionDuration = MathF.Max( 0.1f, presentation.PilotDuration );
		TransitionStartedAt = Time.NowDouble;
		Transition = disembarking ? InteractionStage.Disembarking : InteractionStage.Embarking;
		_transitionPilot = pilot;
		_boardingOrigin = pilot.WorldPosition;
		_boardingCameraStart = Scene.Camera.IsValid() ? Scene.Camera.WorldTransform : pilot.EyeTransform;
		_embarkFadeTriggered = false;
		if ( disembarking && !pilot.IsProxy && !Application.IsHeadless && !Application.IsDedicatedServer )
		{
			Titanfall2BoardingScreenFade.Show( Scene, 0f, Titanfall2TitanBoardingRules.DisembarkFadeHoldSeconds,
				Titanfall2TitanBoardingRules.DisembarkFadeOutSeconds );
		}
		if ( !disembarking && pilot.Body.IsValid() ) pilot.Body.Velocity = Vector3.Zero;
		_boardingMoveMode = pilot.GameObject.GetOrAddComponent<Titanfall2TitanBoardingMoveMode>();
		_boardingMoveMode.Seat = this;
		_boardingMoveMode.Enabled = true;
		pilot.GetComponent<Titanfall2PilotCombat>()?.CancelForTitanInteraction();
		Actor.CancelTitanTransientSystems( releaseRodeo: false );
		if ( disembarking )
		{
			_dashTime = 0;
			_hasInterceptedInput = false;
			_interceptedInput = default;
		}
		EnsureSession( pilot );
		if ( disembarking ) { SeatSerial++; SetMessage( "正在离舱", TransitionDuration + 1 ); }
		return true;
	}

	void TickBoardingAnimation()
	{
		if ( !IsTransitioning ) return;
		_interactionPresentation?.Tick( TransitionElapsed );
		if ( Transition == InteractionStage.Embarking && !_embarkFadeTriggered && _transitionPilot.IsValid() && !_transitionPilot.IsProxy
			&& !Application.IsHeadless && !Application.IsDedicatedServer
			&& TransitionElapsed >= MathF.Max( 0f, TransitionDuration - Titanfall2TitanBoardingRules.EmbarkFadeSeconds ) )
		{
			_embarkFadeTriggered = true;
			Titanfall2BoardingScreenFade.Show( Scene, Titanfall2TitanBoardingRules.EmbarkFadeSeconds,
				Titanfall2TitanBoardingRules.EmbarkFadeHoldSeconds, Titanfall2TitanBoardingRules.EmbarkFadeSeconds );
		}
		if ( !Networking.IsHost || IsProxy ) return;
		// Respawn or another system may detach the pilot. This session no longer
		// owns their position and must never pull them back to the old Titan.
		if ( IsDisembarking && (!_transitionPilot.IsValid() || !ContainsPilot( _transitionPilot )) )
		{
			AbandonDisembark();
			return;
		}
		if ( !Titanfall2PilotBattery.IsPilotAlive( _transitionPilot ) || !HasPilotCombatState( _transitionPilot )
			|| _boardingMoveMode is not { IsValid: true, Active: true }
			|| Actor is not { Active: true, TitanCanAct: true, IsInTermination: false } )
		{
			if ( IsDisembarking && _transitionPilot.IsValid() )
			{
				if ( !TryDisembark( _transitionPilot, emergency: true ) ) AbandonDisembark();
			}
			else
			{
				// Retail sh_titan_embark.gnut:693: if the Titan dies mid-embark, the embarking pilot dies with it.
				var killPilot = Transition == InteractionStage.Embarking && Actor is { Dead: true }
					&& _transitionPilot.IsValid() && Titanfall2PilotBattery.IsPilotAlive( _transitionPilot )
					? _transitionPilot : null;
				CancelBoarding();
				if ( killPilot.IsValid() && killPilot.GameObject.GetComponentInParent<Component.IDamageable>() is { } damageable )
				{
					var lethal = new DamageInfo( 10000f, Actor?.LastVerifiedTitanAttacker, Actor?.LastVerifiedTitanWeapon )
					{
						Origin = Actor.WorldPosition,
						Position = killPilot.WorldPosition
					};
					lethal.Tags.Add( Titanfall2HostDamage.TitanEmbarkDeathTag );
					Titanfall2HostDamage.Deal( damageable, lethal );
				}
			}
			return;
		}
		// External teleport/respawn must cancel rather than drag an unrelated player back.
		if ( Transition == InteractionStage.Embarking && _transitionPilot.WorldPosition.Distance( _boardingOrigin ) > 64 )
		{
			CancelBoarding();
			return;
		}
		if ( !IsDisembarking || TransitionElapsed < TransitionDuration ) return;
		var pilot = _transitionPilot;
		CompleteBoardingAnimation();
		if ( !FinishDisembark( pilot, emergency: false, _disembarkLook ) )
			SetMessage( "出口受阻 · 已恢复驾驶", 3 );
	}

	void CancelBoarding()
	{
		SeatSerial++;
		EndSession( stopLocomotion: false );
		SetMessage( "登乘已取消", 2 );
	}

	void AbandonDisembark()
	{
		SeatSerial++;
		EndSession( stopLocomotion: true );
	}

	void CompleteBoardingAnimation()
	{
		_interactionPresentation?.Complete();
		EndBoardingAnimation();
	}

	void EndBoardingAnimation()
	{
		_interactionPresentation?.Dispose();
		_interactionPresentation = null;
		if ( _boardingMoveMode.IsValid() )
		{
			_boardingMoveMode.Seat = null;
			_boardingMoveMode.Enabled = false;
		}
		_boardingMoveMode = null;
		_transitionPilot = null;
		if ( Networking.IsHost && !IsProxy ) { Transition = InteractionStage.None; TransitionDuration = 0; }
	}

	int ICameraModifier.CameraOrder => 270;
	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( !IsTransitioning || camera != Scene.Camera || !_transitionPilot.IsValid() || _transitionPilot.IsProxy
			|| _interactionPresentation?.TryGetCamera( out var pose ) != true ) return;
		var focus = Actor.WorldPosition + Vector3.Up * (Actor.BodyHeight * 0.6f);
		var trace = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( focus, pose.Position ).Radius( 6 )
			.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( _transitionPilot.GameObject )
			.WithoutTags( "trigger", "projectile" ), Titanfall2TraceMask.PlayerSolid );
		var targetPosition = trace.StartedSolid ? _transitionPilot.EyeTransform.Position : trace.Hit ? trace.EndPosition + trace.Normal * 3 : pose.Position;
		var blend = Titanfall2TitanBoardingRules.CameraBlendWeight( TransitionElapsed, Titanfall2TitanBoardingRules.EmbarkCameraBlendSeconds, IsDisembarking );
		view.Position = Vector3.Lerp( _boardingCameraStart.Position, targetPosition, blend );
		view.Rotation = Rotation.Slerp( _boardingCameraStart.Rotation, pose.Rotation, blend );
	}
}

/// <summary>Owns the body lock during paired choreography without becoming a cockpit occupant.</summary>
[Hide]
public sealed class Titanfall2TitanBoardingMoveMode : MoveMode
{
	[Property] public Titanfall2TitanSeat Seat { get; set; }
	bool _captured, _bodyEnabled, _colliderEnabled;
	public override int Score( PlayerController controller ) => Seat is { IsValid: true, IsTransitioning: true } ? 20000 : -100;
	public override Vector3 UpdateMove( Rotation eyes, Vector3 input ) => Vector3.Zero;
	public override Transform CalculateEyeTransform() => Seat is { IsValid: true, IsDisembarking: true }
		? Seat.CalculateEyeTransform( Controller ) : base.CalculateEyeTransform();
	public override void AddVelocity() { }
	public override void OnJump() { }
	public override void OnModeBegin()
	{
		_bodyEnabled = Controller.Body.IsValid() && Controller.Body.Enabled;
		_colliderEnabled = Controller.ColliderObject.IsValid() && Controller.ColliderObject.Enabled;
		_captured = true;
		if ( Controller.Body.IsValid() ) { Controller.Body.Velocity = Vector3.Zero; Controller.Body.Enabled = false; }
		if ( Controller.ColliderObject.IsValid() ) Controller.ColliderObject.Enabled = false;
	}
	public override void OnModeEnd( MoveMode next )
	{
		RestoreBody();
	}
	void RestoreBody()
	{
		if ( !_captured ) return;
		_captured = false;
		if ( !Controller.IsValid() ) return;
		var onFoot = Controller.GetComponentInParent<ISitTarget>( false ) is null;
		if ( Controller.Body.IsValid() ) Controller.Body.Enabled = onFoot || _bodyEnabled;
		if ( Controller.ColliderObject.IsValid() ) Controller.ColliderObject.Enabled = onFoot || _colliderEnabled;
	}
	protected override void OnDisabled() { RestoreBody(); }
	protected override void OnDestroy() { RestoreBody(); }
}

/// <summary>Short-lived full-screen black fade bridging Titan embark/disembark camera handoffs.</summary>
[Hide]
internal sealed class Titanfall2BoardingScreenFade : Component
{
	float _fadeIn, _hold, _fadeOut;
	TimeSince _elapsed;
	Panel _overlay;

	internal static void Show( Scene scene, float fadeIn, float hold, float fadeOut )
	{
		if ( !scene.IsValid() || Application.IsHeadless || Application.IsDedicatedServer ) return;
		foreach ( var existing in scene.GetAllComponents<Titanfall2BoardingScreenFade>().ToArray() )
			if ( existing.GameObject.IsValid() ) existing.GameObject.Destroy();
		var go = new GameObject( scene, false, "TF2 Boarding Fade" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var screen = go.AddComponent<ScreenPanel>();
		screen.ZIndex = 240;
		var fade = go.AddComponent<Titanfall2BoardingScreenFade>();
		fade._fadeIn = MathF.Max( 0f, fadeIn );
		fade._hold = MathF.Max( 0f, hold );
		fade._fadeOut = MathF.Max( 0f, fadeOut );
		fade._elapsed = 0f;
		go.Enabled = true;
	}

	protected override void OnUpdate()
	{
		var total = _fadeIn + _hold + _fadeOut;
		if ( _elapsed >= total )
		{
			GameObject.Destroy();
			return;
		}
		if ( !_overlay.IsValid() && GetComponent<ScreenPanel>()?.GetPanel() is { } root )
		{
			_overlay = new Panel();
			_overlay.Style.Position = PositionMode.Absolute;
			_overlay.Style.Left = 0;
			_overlay.Style.Top = 0;
			_overlay.Style.Width = Length.Percent( 100 );
			_overlay.Style.Height = Length.Percent( 100 );
			_overlay.Style.PointerEvents = PointerEvents.None;
			root.AddChild( _overlay );
		}
		if ( _overlay.IsValid() )
		{
			var alpha = Titanfall2TitanBoardingRules.FadeAlpha( _elapsed, _fadeIn, _hold, _fadeOut );
			_overlay.Style.BackgroundColor = Color.Black.WithAlpha( alpha );
		}
	}

	protected override void OnDestroy()
	{
		if ( _overlay.IsValid() ) _overlay.Delete( true );
		_overlay = null;
	}
}
