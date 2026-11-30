/// <summary>
/// Separately collected passive equipment (retail pas_wallhang). Grants wallhang attachment without using the T tactical slot.
/// </summary>
[Title( "Titanfall 2 Pilot Wallhang Kit" ), Group( "Titanfall 2" )]
public sealed class Titanfall2PilotWallhangKit : Component
{
	[Sync( SyncFlags.FromHost )] public bool Equipped { get; private set; }

	internal static bool EquipOnHost( PlayerController player, bool remember = true )
	{
		if ( !Networking.IsHost || player is not { IsValid: true, Active: true }
			|| player.GameObject.GetComponent<Titanfall2PilotParkour>() is not { Equipped: true } ) return false;
		var kit = player.Components.Get<Titanfall2PilotWallhangKit>( FindMode.EverythingInSelf )
			?? player.GameObject.AddComponent<Titanfall2PilotWallhangKit>();
		if ( kit.Equipped ) return false;
		kit.Equipped = true;
		kit.Enabled = true;
		if ( remember ) player.Scene.GetSystem<Titanfall2JumpKitPersistence>()?.RememberWallhang( player );
		return true;
	}

	internal void ResetOnUnequip()
	{
		if ( Networking.IsHost ) Equipped = false;
	}
}
