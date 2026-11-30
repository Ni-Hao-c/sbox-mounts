[Title( "Titanfall 2 Wallhang Passive Pickup" ), Group( "Titanfall 2" )]
public sealed class Titanfall2PilotWallhangItem : Component, Component.IPressable
{
	[Property] public string WorldModelPath { get; set; }
	[Property] public ModelRenderer Visual { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Consumed { get; private set; }

	protected override void OnStart()
	{
		if ( !Visual.IsValid() || Visual.Model is not null || string.IsNullOrWhiteSpace( WorldModelPath ) ) return;
		var model = Titanfall2GameplayVisuals.GetModel( WorldModelPath );
		if ( model is not { IsError: false } ) return;
		Visual.Model = model;
		Visual.LocalPosition = new Vector3( -model.Bounds.Center.x, -model.Bounds.Center.y, -model.Bounds.Mins.z );
	}

	bool CanEquip( PlayerController player ) => Active && !Consumed && player is { IsValid: true, Active: true }
		&& player.GameObject.GetComponent<Titanfall2PilotParkour>() is { Equipped: true }
		&& player.GameObject.GetComponent<Titanfall2PilotWallhangKit>() is not { Equipped: true };

	Component.IPressable.Tooltip? Component.IPressable.GetTooltip( Component.IPressable.Event e ) =>
		new( "Wallhang Kit", "pan_tool", "独立被动套件 · 墙面吸附挂墙 · 不占T技能槽" );

	bool Component.IPressable.CanPress( Component.IPressable.Event e ) => e.Source is PlayerController player && CanEquip( player );

	bool Component.IPressable.Press( Component.IPressable.Event e )
	{
		if ( e.Source is not PlayerController player || !CanEquip( player ) ) return false;
		if ( Networking.IsActive && !Networking.IsHost ) { RequestPickup( player.GameObject ); return true; }
		return PickupOnHost( player );
	}

	[Rpc.Host]
	void RequestPickup( GameObject target )
	{
		if ( !Networking.IsHost || !target.IsValid() ) return;
		var player = target.GetComponent<PlayerController>();
		if ( !player.IsValid() || (Rpc.Caller is not null && player.Network.Owner != Rpc.Caller) ) return;
		PickupOnHost( player );
	}

	bool PickupOnHost( PlayerController player )
	{
		if ( !Networking.IsHost || !CanEquip( player ) || player.WorldPosition.Distance( WorldPosition ) > 200f ) return false;
		var query = Scene.Trace.Ray( player.EyeTransform.Position, WorldPosition + Vector3.Up * 8f )
			.IgnoreGameObjectHierarchy( player.GameObject ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "projectile" );
		if ( Titanfall2CollisionQueries.Run( query, Titanfall2TraceMask.Solid ).Hit ) return false;
		if ( !Titanfall2PilotWallhangKit.EquipOnHost( player ) ) return false;
		Consumed = true;
		GameObject.Destroy();
		return true;
	}
}
