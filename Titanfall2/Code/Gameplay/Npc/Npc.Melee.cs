/// <summary>Composed NPC windup-and-resweep melee attack controller.</summary>
internal sealed class Titanfall2NpcMeleeController
{
	readonly Titanfall2NpcActionRunner _runner = new();
	internal bool Pending => _runner.PendingCommit;
	internal bool OwnsAction => _runner.Busy;
	TimeUntil _cooldown;
	Vector3 _direction;
	GameObject _attacker;

	static bool IsControlBlocked( Titanfall2Npc npc ) => npc.Seat is { IsOccupied: true } or { IsEmbarking: true }
		|| npc.IsInTermination || npc.AiOwnsMovement || !npc.TitanCanAct
		|| npc.GetComponent<Titanfall2TitanCore>() is { BlocksPrimary: true };

	internal static float ActionSeconds( float windup, float interval ) => MathF.Max( MathF.Max( 0.05f, windup ) + 0.15f, interval * 0.85f );

	internal void Cancel() { _runner.Cancel(); _attacker = null; }

	internal bool CanStart( Titanfall2Npc npc ) => Networking.IsHost && !npc.IsProxy && !npc.Dead && npc.CanFight && npc.MeleeDamage > 0
		&& !OwnsAction && _cooldown <= 0 && !npc.ThrowingGrenade && !npc.Reloading && !IsControlBlocked( npc );

	internal bool TryStart( Titanfall2Npc npc, Ray aim, GameObject attacker )
	{
		if ( !CanStart( npc ) ) return false;

		var windup = MathF.Max( 0.05f, npc.MeleeWindup );
		var actionSeconds = ActionSeconds( npc.MeleeWindup, npc.MeleeInterval );
		var recovery = MathF.Max( 0f, actionSeconds - windup );
		if ( !_runner.Start( windup, recovery, onCommit: _ => CommitHit( npc ) ) ) return false;

		_direction = aim.Forward.Normal;
		_attacker = attacker;
		_cooldown = MathF.Max( actionSeconds, npc.MeleeInterval );
		// Committing a swing owns movement, not the weapon's shot/reload clock.
		if ( npc.UsesEngineSchedules ) npc.StopCombatMove();
		else npc.StopForAbility();
		npc.PlayShotSoundInternal( npc.EyePositionInternal, melee: true );
		return true;
	}

	internal void Tick( Titanfall2Npc npc )
	{
		if ( !npc.CanFight || IsControlBlocked( npc ) ) { Cancel(); return; }
		_runner.Advance( Time.Delta, autoRecover: true );
	}

	bool CommitHit( Titanfall2Npc npc )
	{
		var attacker = _attacker;
		_attacker = null;
		// A fresh sweep at the contact frame allows dodging and respects intervening cover.
		// The swing direction is committed at windup; it never follows an unseen target.
		var hit = Titanfall2CollisionQueries.Run( npc.Scene.Trace.Ray( new Ray( npc.EyePositionInternal, _direction ), npc.MeleeRange ).Radius( 12 )
			.UseHitboxes().UseHitPosition().IgnoreGameObjectHierarchy( npc.GameObject ).WithoutTags( "trigger", "projectile" ), Titanfall2TraceMask.ShotHull );
		if ( !hit.Hit || hit.StartedSolid ) return true;
		if ( hit.GameObject?.GetComponentInParent<Sandbox.Npcs.BaseNpc>() is { } other && !npc.IsHostileToFaction( other.Faction ) ) return true;
		if ( hit.GameObject?.GetComponentInParent<PlayerController>() is not null && (!npc.AttackPlayers || npc.Friendly) ) return true;
		var tags = new TagSet();
		tags.Add( "melee" );
		Titanfall2HostDamage.ShootBullet( hit, npc.MeleeDamage, 100, attacker, npc.GameObject, tags );
		return true;
	}
}
