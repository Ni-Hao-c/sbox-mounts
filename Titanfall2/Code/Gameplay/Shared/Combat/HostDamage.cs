/// <summary>
/// A synchronous host hit receipt. It is never serialized or accepted from an RPC.
/// Only these delivery sites may attribute Titan damage for core charge.
/// </summary>
internal static class Titanfall2HostDamage
{
	[ThreadStatic] static Receipt _current;
	sealed class Receipt
	{
		public Component.IDamageable Victim;
		public GameObject Attacker, Weapon;
		public Titanfall2Npc Source;
		public Titanfall2Npc Target;
		public Scene Scene;
		public DamageInfo Damage;
		public float AvailableHealth;
		public double DamageTakenBefore;
		public float NestedLoss;
		public Receipt Parent;
		public bool Consumed;
	}

	static Receipt Create( Component.IDamageable victim, GameObject attacker, GameObject weapon )
	{
		var source = weapon?.GetComponentInParent<Titanfall2Npc>();
		// An attacker field alone never establishes provenance. The weapon must
		// belong to a host-controlled Titan, and the attacker to it or its pilot.
		if ( !Networking.IsHost ) return null;
		if ( !source.IsValid() || !attacker.IsValid() || source is not { IsTitan: true, Dead: false, IsProxy: false }
			|| (attacker != source.GameObject && attacker != source.Seat?.GetOccupant()?.GameObject) ) source = null;
		var target = victim as Titanfall2Npc;
		return new() { Victim = victim, Target = target, Source = source, Attacker = attacker, Weapon = weapon, Scene = target?.Scene,
			AvailableHealth = target.IsValid() ? target.Health + target.Shield : 0,
			DamageTakenBefore = target.IsValid() ? target.DamageTakenTotal : 0, Parent = _current };
	}

	internal static void Observe( Titanfall2Npc victim, DamageInfo damage )
	{
		if ( _current is { Damage: null } receipt && ReferenceEquals( receipt.Victim, victim )
			&& damage.Attacker == receipt.Attacker && damage.Weapon == receipt.Weapon ) receipt.Damage = damage;
	}

	static void Complete( bool critical = false )
	{
		var receipt = _current;
		if ( receipt is null ) return;
		if ( receipt.Target is null )
		{
			if ( receipt.Source.IsValid() && receipt.Damage is not null
				&& receipt.Victim is Component vc && vc.IsValid()
				&& vc.GameObject.GetComponentInParent<PlayerController>() is { IsValid: true } pilot
				&& receipt.Source.AttackPlayers && !receipt.Source.Friendly )
			{
				Titanfall2TitanCore.CreditPilotDamage( receipt.Source, receipt.Damage, receipt.Damage.Damage );
			}
			return;
		}
		// Listeners may cancel or reduce a hit after OnDamaging. Credit only the
		// health/shield actually lost after synchronous host delivery has completed.
		var lost = (float)Math.Max( 0, receipt.Target.DamageTakenTotal - receipt.DamageTakenBefore - receipt.NestedLoss );
		for ( var parent = receipt.Parent; parent is not null; parent = parent.Parent )
			if ( ReferenceEquals( parent.Target, receipt.Target ) ) parent.NestedLoss += lost;
		if ( critical && lost > 0 && receipt.Damage is not null && receipt.Source.IsValid() )
			receipt.Source.NoteCriticalHit();
		if ( receipt.Damage is not null ) Titanfall2TitanCore.CreditDamage( receipt.Target, receipt.Damage, lost, receipt.AvailableHealth );
	}

	internal static Titanfall2Npc Consume( Titanfall2Npc victim, DamageInfo damage )
	{
		var receipt = _current;
		if ( receipt is null || receipt.Consumed || !ReferenceEquals( receipt.Victim, victim ) || !receipt.Source.IsValid() || receipt.Source.Scene != receipt.Scene
			|| damage.Attacker != receipt.Attacker || damage.Weapon != receipt.Weapon ) return null;
		receipt.Consumed = true;
		return receipt.Source;
	}

	internal static bool TryGetVerifiedDelivery( Titanfall2Npc victim, DamageInfo damage, out GameObject attacker, out GameObject weapon )
	{
		attacker = weapon = null;
		var receipt = _current;
		if ( !Networking.IsHost || receipt is null || !ReferenceEquals( receipt.Target, victim )
			|| !ReferenceEquals( receipt.Damage, damage ) || damage.Attacker != receipt.Attacker || damage.Weapon != receipt.Weapon ) return false;
		attacker = receipt.Attacker;
		weapon = receipt.Weapon;
		return true;
	}

	internal const string TitanExecutionTag = "titan-execution";
	internal const string TitanEmbarkDeathTag = "titan-embark-death";

	static bool IsInvulnerablePilot( Component.IDamageable victim, DamageInfo damage = null )
	{
		if ( damage?.Tags?.Has( TitanExecutionTag ) == true || damage?.Tags?.Has( TitanEmbarkDeathTag ) == true )
			return false;
		if ( victim is not Component c || !c.IsValid() ) return false;
		var go = c.GameObject;
		if ( go.GetComponentInParent<Titanfall2PilotTactical>() is { IsValid: true, IsPhaseActive: true } ) return true;
		if ( go.GetComponentInParent<Titanfall2TitanBoardingMoveMode>() is { IsValid: true, Enabled: true, Seat: { IsTransitioning: true } } ) return true;
		if ( go.GetComponentInParent<Titanfall2PilotInvulnerability>() is { IsValid: true, IsInvulnerable: true } ) return true;
		return false;
	}

	internal static void Deal( Component.IDamageable victim, DamageInfo damage )
	{
		if ( !Networking.IsHost || victim is null || damage is null || IsInvulnerablePilot( victim, damage ) ) return;
		// Retail _rodeo_titan.gnut:235-253: friendly rodeo rider passes incoming damage to parent Titan.
		if ( Titanfall2TitanRodeo.TryGetFriendlyParentTitan( victim, out var parentTitan ) )
			victim = parentTitan;
		var previous = _current;
		_current = Create( victim, damage.Attacker, damage.Weapon );
		if ( _current is { Target: null } ) _current.Damage = damage;
		try { victim.OnDamage( damage ); Complete(); }
		finally { _current = previous; }
	}

	/// <summary>Applies retail 1.5x weakpoint/headshot scaling when the trace hits a head or crit hitbox.</summary>
	internal static float ResolveCritMultiplier( in SceneTraceResult hit, float critScale )
	{
		if ( !float.IsFinite( critScale ) || critScale <= 1f || !hit.Hit ) return 1f;
		if ( hit.Hitbox is { } hitbox )
		{
			if ( hitbox.Tags.Has( "head" ) || hitbox.Tags.Has( "crit" ) || hitbox.Tags.Has( "weakpoint" ) )
				return critScale;
			var boneName = hitbox.Bone?.Name;
			if ( !string.IsNullOrEmpty( boneName )
				&& (boneName.Contains( "head", StringComparison.OrdinalIgnoreCase )
					|| boneName.Contains( "cockpit", StringComparison.OrdinalIgnoreCase )
					|| boneName.Contains( "hatch", StringComparison.OrdinalIgnoreCase )
					|| boneName.Contains( "crit", StringComparison.OrdinalIgnoreCase )) )
				return critScale;
		}
		return 1f;
	}

	internal static SceneTraceResult ShootBullet( SceneTraceResult hit, float damage, float force,
		GameObject attacker, GameObject weapon, TagSet tags, bool critical = false )
	{
		if ( !Networking.IsHost ) return hit;
		var victim = hit.GameObject?.GetComponentInParent<Component.IDamageable>();
		if ( IsInvulnerablePilot( victim ) ) return hit;
		if ( Titanfall2TitanRodeo.TryGetFriendlyParentTitan( victim, out var parentTitan ) )
		{
			var redirected = new DamageInfo( damage, attacker, weapon ) { Origin = hit.StartPosition, Position = hit.HitPosition };
			if ( tags is not null ) foreach ( var t in tags ) redirected.Tags.Add( t );
			Deal( parentTitan, redirected );
			return hit;
		}
		var previous = _current;
		_current = Create( victim, attacker, weapon );
		try
		{
			var result = BaseCombatWeapon.ShootBullet( hit, damage, force, attacker, weapon, tags );
			Complete( critical );
			return result;
		}
		finally { _current = previous; }
	}
}

/// <summary>Host-authoritative timed invulnerability window for Pilots (e.g. post-eject 0.35s protection).</summary>
[Hide]
public sealed class Titanfall2PilotInvulnerability : Component
{
	double _until;
	internal bool IsInvulnerable => Active && Time.NowDouble < _until;

	internal static void Grant( GameObject pilot, float seconds )
	{
		if ( !Networking.IsHost || !pilot.IsValid() || !float.IsFinite( seconds ) || seconds <= 0f ) return;
		var comp = pilot.GetOrAddComponent<Titanfall2PilotInvulnerability>();
		comp._until = Math.Max( comp._until, Time.NowDouble + seconds );
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && !IsInvulnerable ) Destroy();
	}
}
