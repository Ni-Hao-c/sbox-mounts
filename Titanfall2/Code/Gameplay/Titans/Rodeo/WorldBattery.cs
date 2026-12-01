/// <summary>
/// Dropped world Titan battery entity matching retail _rodeo_titan.gnut:1268-1300,1591,1791-1865:
/// dropped on carrying pilot death, picked up on foot proximity or Use, or touched by a friendly Titan.
/// </summary>
[Title( "Titanfall 2 World Battery" ), Group( "Titanfall 2" )]
public sealed class Titanfall2WorldBattery : Component, Component.IPressable
{
	const float PickupRadius = 64f;
	const float LifetimeSeconds = 45f;

	Vector3 _velocity;
	bool _settled;
	TimeUntil _expiry;
	bool _consumed;

	internal static Titanfall2WorldBattery Spawn( Scene scene, Vector3 origin, Vector3 initialVelocity = default )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return null;
		using var scope = scene.Push();
		var go = new GameObject( false, "TF2 World Battery" ) { WorldPosition = origin };
		go.Flags |= GameObjectFlags.NotSaved;
		var battery = go.AddComponent<Titanfall2WorldBattery>();
		battery._velocity = initialVelocity.LengthSquared > 1f ? initialVelocity : Vector3.Up * 140f;
		battery._expiry = LifetimeSeconds;

		var collider = go.AddComponent<SphereCollider>();
		collider.Radius = 16f;
		collider.IsTrigger = true;

		if ( Networking.IsActive ) go.NetworkSpawn( true, null );
		else go.Enabled = true;
		return battery;
	}

	protected override void OnStart()
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer ) return;
		var renderer = GameObject.AddComponent<ModelRenderer>();
		renderer.Model = Model.Load( "models/dev/box.vmdl" );
		renderer.Tint = new Color( 0.15f, 0.95f, 0.35f );
		GameObject.LocalScale = new Vector3( 0.35f, 0.25f, 0.55f );
		var light = GameObject.AddComponent<PointLight>();
		light.LightColor = new Color( 0.15f, 1f, 0.35f );
		light.Radius = 160f;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || IsProxy || _consumed ) return;
		if ( _expiry <= 0 ) { GameObject.Destroy(); return; }

		if ( !_settled )
		{
			var dt = Time.Delta;
			var gravity = Vector3.Down * 800f;
			var next = WorldPosition + _velocity * dt + gravity * (0.5f * dt * dt);
			var hit = Titanfall2CollisionQueries.Run(
				Scene.Trace.Ray( WorldPosition, next ).Radius( 10f )
					.IgnoreGameObjectHierarchy( GameObject )
					.WithoutTags( "trigger", "projectile", "player", "npc" ),
				Titanfall2TraceMask.PlayerSolid );
			if ( hit.Hit || hit.StartedSolid )
			{
				WorldPosition = hit.EndPosition + Vector3.Up * 10f;
				_velocity = Vector3.Zero;
				_settled = true;
			}
			else
			{
				WorldPosition = next;
				_velocity += gravity * dt;
			}
		}

		// Retail proximity pickup for alive Pilots without a battery.
		foreach ( var pilot in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !pilot.IsValid() || !pilot.Active || !Titanfall2PilotBattery.IsPilotAlive( pilot ) ) continue;
			if ( !Titanfall2TitanSeat.HasPilotCombatState( pilot ) ) continue;
			if ( pilot.GetComponentInParent<BaseChair>() is not null ) continue;
			if ( pilot.WorldPosition.Distance( WorldPosition ) > PickupRadius ) continue;
			if ( TryGiveToPilot( pilot ) ) return;
		}
	}

	bool TryGiveToPilot( PlayerController pilot )
	{
		if ( !Networking.IsHost || _consumed || !pilot.IsValid() ) return false;
		var carrier = pilot.GameObject.GetOrAddComponent<Titanfall2PilotBattery>();
		if ( !carrier.Give() ) return false;
		_consumed = true;
		GameObject.Destroy();
		return true;
	}

	bool Component.IPressable.CanPress( Component.IPressable.Event e ) =>
		!_consumed && e.Source is PlayerController pilot && Titanfall2PilotBattery.IsPilotAlive( pilot )
		&& Titanfall2TitanSeat.HasPilotCombatState( pilot )
		&& pilot.GameObject.GetComponent<Titanfall2PilotBattery>() is not { HasBattery: true };

	bool Component.IPressable.Press( Component.IPressable.Event e ) =>
		e.Source is PlayerController pilot && TryGiveToPilot( pilot );

	Component.IPressable.Tooltip? Component.IPressable.GetTooltip( Component.IPressable.Event e ) =>
		new Component.IPressable.Tooltip( "泰坦电池", "battery_charging_full", "拾取泰坦电池（登舱或搭乘友方泰坦自动补给）" );
}
