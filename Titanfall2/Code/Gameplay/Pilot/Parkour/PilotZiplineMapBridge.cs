/// <summary>Gameplay consumes neutral map descriptors. Pure-world map imports omit these descriptors.</summary>
public sealed class Titanfall2PilotZiplineMapBridge : GameObjectSystem<Titanfall2PilotZiplineMapBridge>
{
	TimeUntil _nextDiscovery;
	public Titanfall2PilotZiplineMapBridge( Scene scene ) : base( scene ) =>
		Listen( Stage.StartFixedUpdate, 5, Discover, nameof( Discover ) );
	void Discover()
	{
		if ( !Networking.IsHost || !Scene.IsValid() || _nextDiscovery > 0f ) return;
		_nextDiscovery = 1f;
		foreach ( var rope in Scene.GetAllComponents<Titanfall2MapRope>() )
		{
			if ( rope is not { IsValid: true, Active: true } || rope.GameObject.GetComponent<Titanfall2PilotZipline>().IsValid() ) continue;
			if ( !Titanfall2PilotZiplineRules.IsValidSegment( rope.WorldPosition, rope.WorldTransform.PointToWorld( rope.End ) ) ) continue;
			var zipline = rope.GameObject.AddComponent<Titanfall2PilotZipline>();
			zipline.Start = Vector3.Zero;
			zipline.End = rope.End;
			zipline.AutoDetachDistance = rope.AutoDetachDistance;
			zipline.MapSource = rope;
		}
	}
}
