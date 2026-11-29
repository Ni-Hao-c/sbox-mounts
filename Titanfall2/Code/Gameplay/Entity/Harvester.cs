/// <summary>A faction-owned target for Frontier Defense actors. Add a solid collider to the objective object.</summary>
[Title( "Titanfall 2 Harvester" ), Group( "Titanfall 2" )]
public sealed class Titanfall2Harvester : Component, Component.IDamageable
{
	[Property] public string Faction { get; set; } = "militia";
	[Property] public float MaxHealth { get; set; } = 10000;
	[Property] public float MaxShield { get; set; } = 5000;
	[Sync( SyncFlags.FromHost )] public float Shield { get; private set; }
	TimeUntil _regen;
	[Sync( SyncFlags.FromHost )] public float Health { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool Destroyed { get; private set; }

	protected override void OnStart()
	{
		if ( !Networking.IsHost || IsProxy ) return;
		Health = MathF.Max( 1, MaxHealth );
		Shield = MathF.Max( 0, MaxShield );
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && !IsProxy && !Destroyed && _regen <= 0 && Shield < MaxShield )
			Shield = MathF.Min( MaxShield, Shield + MaxShield * 0.1f * Time.Delta );
	}

	public void OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || IsProxy || Destroyed || !float.IsFinite( damage.Damage ) || damage.Damage <= 0 ) return;
		if ( damage.Attacker?.GetComponentInParent<Titanfall2Npc>() is not { } actor
			|| string.Equals( actor.Faction, Faction, StringComparison.OrdinalIgnoreCase ) ) return;
		_regen = 10;
		var amount = damage.Tags.Has( "nuclearcore" ) ? damage.Damage * 0.25f
			: Shield > 0 && damage.Tags.Has( "arccannon" ) ? 1000
			: Shield > 0 && damage.Tags.Has( "emp" ) ? 25 : damage.Damage;
		var absorbed = MathF.Min( Shield, amount );
		Shield -= absorbed;
		Health = MathF.Max( 0, Health - (amount - absorbed) );
		Destroyed = Health <= 0;
	}
}
