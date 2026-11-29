/// <summary>Neutral map-authored rope endpoints. Gameplay opts into their zipline interaction.</summary>
public sealed class Titanfall2MapRope : Component
{
	[Property] public string MountIdent { get; set; } = "titanfall2";
	[Property] public string SourceName { get; set; }
	[Property] public Vector3 End { get; set; }
	[Property] public float AutoDetachDistance { get; set; } = 150f;
}
