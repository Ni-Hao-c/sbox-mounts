/// <summary>Separately collected passive equipment. Never occupies or grants a T tactical slot.</summary>
[Title( "Titanfall 2 Pilot Hover Kit" ), Group( "Titanfall 2" )]
public sealed class Titanfall2PilotHoverKit : Component
{
	[Sync( SyncFlags.FromHost )] public bool Equipped { get; private set; }
	[Sync] public bool IsHovering { get; private set; }
	[Sync] public float Energy { get; private set; } = 1f;
	bool _exhausted;
	float _airtime;
	Titanfall2PilotMovementPresentation _presentation;

	internal static bool EquipOnHost( PlayerController player, bool remember = true )
	{
		if ( !Networking.IsHost || player is not { IsValid: true, Active: true }
			|| player.GameObject.GetComponent<Titanfall2PilotParkour>() is not { Equipped: true } ) return false;
		var kit = player.Components.Get<Titanfall2PilotHoverKit>( FindMode.EverythingInSelf ) ?? player.GameObject.AddComponent<Titanfall2PilotHoverKit>();
		if ( kit.Equipped ) return false;
		kit.Equipped = true;
		kit.Enabled = true;
		if ( remember ) player.Scene.GetSystem<Titanfall2JumpKitPersistence>()?.RememberHover( player );
		return true;
	}

	internal void ResetOnUnequip()
	{
		if ( Networking.IsHost ) Equipped = false;
		ResetMotor( resetEnergy: true );
		_presentation?.Stop();
	}

	internal void ResetMotor( bool resetEnergy = false )
	{
		if ( !IsProxy ) IsHovering = false;
		_airtime = 0f;
		if ( resetEnergy && !IsProxy ) { Energy = 1f; _exhausted = false; }
	}

	internal bool Step( PlayerController player, bool conflict, bool jumpPressed, Vector3 wish,
		in Titanfall2PilotSettings settings, float movementDelta )
	{
		if ( IsProxy || !player.IsValid() || !player.Body.IsValid() ) return false;
		var elapsed = MathF.Max( 0f, Time.Delta );
		if ( player.IsOnGround )
		{
			ResetMotor( resetEnergy: true );
			return false;
		}
		_airtime += elapsed;
		var ads = player.UseInputControls && Input.Down( "attack2" );
		if ( !Titanfall2PilotHoverRules.CanActivate( Equipped, true, ads,
			conflict || jumpPressed || _airtime < settings.HoverSafety, Energy, _exhausted ) )
		{
			IsHovering = false;
			return false;
		}
		Energy = Titanfall2PilotHoverRules.ConsumeEnergy( Energy, settings.HoverMeterRate, elapsed );
		if ( Energy <= 0f )
		{
			_exhausted = true;
			IsHovering = false;
			return false;
		}
		IsHovering = true;
		player.Body.Velocity = Titanfall2PilotHoverRules.StepVelocity( player.Body.Velocity, wish,
			settings.AirSpeed, settings.HoverStrafeScale, settings.HoverTightnessHorizontal, settings.HoverTightnessVertical, movementDelta );
		return true;
	}

	protected override void OnUpdate()
	{
		var parkour = GetComponent<Titanfall2PilotParkour>();
		var player = GetComponent<PlayerController>();
		if ( parkour is not { Equipped: true, Active: true } || player is not { IsValid: true, Active: true } )
		{
			ResetMotor();
			_presentation?.Stop();
			return;
		}
		if ( !IsProxy && player.Mode is not Titanfall2PilotMoveMode ) ResetMotor();
		_presentation ??= new Titanfall2PilotMovementPresentation( this );
		_presentation.Update( Equipped && IsHovering, parkour.MountIdent, player, hover: true );
	}

	protected override void OnDisabled() { ResetMotor(); _presentation?.Stop(); }
	protected override void OnDestroy() => _presentation?.Stop();
}

/// <summary>Shared local presentation for the two movement adapters; owns only its effects/audio.</summary>
internal sealed class Titanfall2PilotMovementPresentation( Component owner )
{
	GameObject _audioRoot;
	GameObject _effect;
	Titanfall2SoundEventEmitter _loop;
	bool _active;
	bool _firstPerson;
	bool _hover;
	string _ident;

	internal void Update( bool active, string ident, PlayerController player, bool hover )
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer ) return;
		var first = !player.IsProxy && !player.ThirdPerson && player.UseCameraControls
			&& player.Scene.Camera is { IsValid: true, Active: true } camera && !camera.RenderExcludeTags.Has( "firstperson" );
		if ( !active ) { Stop(); return; }
		if ( !_active || first != _firstPerson || hover != _hover )
		{
			Stop();
			_active = true; _firstPerson = first; _hover = hover; _ident = ident;
			var start = hover ? (first ? "Boost_Hover_Start_1P" : "Boost_Hover_Start_3P")
				: first ? "player_zipline_attach" : "3p_zipline_attach";
			Titanfall2SoundEventEmitter.OneShot( owner.Scene, ident, start, owner.WorldPosition, first );
			_audioRoot = new GameObject( owner.GameObject, false, "Pilot movement audio" );
			_audioRoot.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			_loop = _audioRoot.AddComponent<Titanfall2SoundEventEmitter>();
			var sound = hover ? (first ? "Boost_Hover_Body_1P" : "Boost_Hover_Body_3P")
				: first ? "player_zipline_loop" : "3p_zipline_loop";
			if ( !_loop.Play( ident, sound, first, owner.WorldPosition, sustain: true ) )
				Titanfall2Log.Warning( $"Pilot movement sound '{sound}' is unavailable." );
			_audioRoot.Enabled = true;
			// Hover jets are a third-person body effect. Zipline sparks originate at the hand.
			if ( !hover || !first ) _effect = Titanfall2PilotTacticalEffects.Spawn( owner.Scene, ident,
				hover ? "P_team_jet_hover_HLD" : "P_Zipline_hld_1", owner.WorldPosition );
		}
		if ( _effect.IsValid() ) _effect.WorldPosition = owner.WorldPosition + Vector3.Up * (hover ? 36f : Titanfall2PilotZiplineRules.HandHeight);
	}

	internal void Stop()
	{
		if ( _active && owner.Scene.IsValid() && !Application.IsHeadless && !Application.IsDedicatedServer )
		{
			var sound = _hover ? (_firstPerson ? "Boost_Hover_End_1P" : "Boost_Hover_End_3P")
				: _firstPerson ? "player_zipline_detach" : "3p_zipline_detach";
			Titanfall2SoundEventEmitter.OneShot( owner.Scene, _ident, sound, owner.WorldPosition, _firstPerson );
		}
		_loop?.StopAll();
		if ( _audioRoot.IsValid() ) _audioRoot.Destroy();
		if ( _effect.IsValid() ) _effect.Destroy();
		_audioRoot = null; _effect = null; _loop = null; _active = false;
	}
}
