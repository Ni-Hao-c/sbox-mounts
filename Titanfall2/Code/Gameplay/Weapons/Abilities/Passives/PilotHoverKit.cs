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

	internal void ResetAirtime()
	{
		_airtime = 0f;
		if ( !IsProxy ) IsHovering = false;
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
		if ( conflict || jumpPressed )
		{
			_airtime = 0f;
			IsHovering = false;
			return false;
		}
		_airtime += elapsed;
		var ads = player.UseInputControls && Input.Down( "attack2" );
		if ( !Titanfall2PilotHoverRules.CanActivate( Equipped, true, ads,
			_airtime < settings.HoverSafety, Energy, _exhausted ) )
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
