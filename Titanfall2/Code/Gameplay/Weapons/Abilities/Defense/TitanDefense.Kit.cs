public sealed partial class Titanfall2TitanKit
{
	[Sync( SyncFlags.FromHost )] public float GunShieldHealth { get; private set; }
	[Sync( SyncFlags.FromHost )] public int CapturedAmmo { get; private set; }
	[Sync( SyncFlags.FromHost )] Vector3 DefenseCenter { get; set; }
	[Sync( SyncFlags.FromHost )] Rotation DefenseFacing { get; set; } = Rotation.Identity;
	readonly List<CapturedRound> _capturedRounds = [];
	bool _defenseLive;
	Titanfall2Npc _defenseActor;
	GameObject _defensePilot;
	readonly record struct CapturedRound( Titanfall2DefenseShot Shot, Titanfall2CapturedProjectile? Projectile,
		GameObject OriginalAttacker, GameObject OriginalWeapon );

	internal bool DefenseVolumeActive => Active && !IsProxy && _defenseLive && GuardRemaining > 0
		&& Actor.IsValid() && Actor == _defenseActor && Actor.TitanCanAct && !Actor.IsInTermination
		&& (Kit == Chassis.Ion || Kit == Chassis.Scorch || Kit == Chassis.Legion && GunShieldHealth > 0);
	internal float DefenseRadius => Kit == Chassis.Ion ? Titanfall2TitanDefense.VortexRadius
		: Kit == Chassis.Scorch ? Titanfall2TitanDefense.ThermalShieldRadius
		: Titanfall2TitanDefense.GunShieldRadius;
	internal Transform DefenseTransform
	{
		get
		{
			var aim = DefenseAim();
			var rotation = aim.Forward.LengthSquared > 0.5f ? Rotation.LookAt( aim.Forward ) : Actor.WorldRotation;
			if ( Kit == Chassis.Legion && Actor.TryGunShieldAttachment( out var gun ) )
				return new Transform( gun.Position, gun.Rotation * Rotation.FromRoll( 180 ) );
			// Ion's authored collection offset is relative to the owner's eyes. Scorch projects directly forward.
			var offset = Kit == Chassis.Ion ? new Vector3( 110, -28, -22 )
				: Kit == Chassis.Scorch ? new Vector3( 96, 0, -14 )
				: new Vector3( Actor.BodyRadius + 16, -Actor.BodyRadius * 0.35f, -Actor.BodyHeight * 0.15f );
			return new Transform( Eye + rotation * offset, rotation );
		}
	}

	Ray DefenseAim()
	{
		if ( Actor.Seat?.GetOccupant() is { } pilot && pilot.IsValid() ) return pilot.EyeTransform.ForwardRay;
		if ( Actor.CombatTarget is { } target && target.IsValid() && Actor.HasLineOfSight( target ) )
			return new Ray( Eye, (target.GetBounds().Center - Eye).Normal );
		return new Ray( Eye, Actor.WorldRotation.Forward );
	}

	internal bool ShouldBlock( GameObject attacker )
	{
		if ( !attacker.IsValid() || !Actor.IsValid() || attacker == Actor.GameObject
			|| attacker == Actor.Seat?.GetOccupant()?.GameObject || Actor.GameObject.IsDescendant( attacker ) ) return false;
		if ( attacker.GetComponentInParent<Titanfall2Npc>() is { } npc ) return npc != Actor && Actor.IsHostileToFaction( npc.Faction );
		if ( attacker.GetComponentInParent<PlayerController>() is not null ) return Actor.IsHostileToFaction( Sandbox.Npcs.Factions.Player );
		return true;
	}

	void BeginDefenseVolume()
	{
		ClearDefenseVolume();
		if ( Kit is Chassis.Ion or Chassis.Scorch ) Actor.CancelTitanReload();
		_defenseLive = true;
		_defenseActor = Actor;
		_defensePilot = Actor.Seat?.GetOccupant()?.GameObject;
		GunShieldHealth = Kit == Chassis.Legion ? Titanfall2TitanDefense.GunShieldHealth : 0;
		GuardRemaining = Kit == Chassis.Legion ? Titanfall2TitanDefense.GunShieldDuration
			: Kit == Chassis.Scorch ? (_holdDefenseHeld && _holdDefensePilot.IsValid() ? 1f : 3.0f)
			: _ionVortexHeld && _ionPilot.IsValid() ? 1 : Titanfall2TitanDefense.VortexAiDuration;
		var pose = DefenseTransform;
		DefenseCenter = pose.Position;
		DefenseFacing = pose.Rotation;
	}

	void TickDefenseVolume()
	{
		if ( !_defenseLive ) return;
		if ( !Actor.IsValid() || Actor != _defenseActor || !Actor.TitanCanAct || Actor.IsInTermination || Kit is not (Chassis.Ion or Chassis.Legion or Chassis.Scorch) )
		{
			ClearDefenseVolume();
			GuardRemaining = 0;
			return;
		}
		if ( _defensePilot != Actor.Seat?.GetOccupant()?.GameObject )
		{
			ReleaseDefenseVolume( Kit == Chassis.Ion, DefenseAim() );
			return;
		}
		if ( GuardRemaining <= 0 ) ReleaseDefenseVolume( Kit == Chassis.Ion, DefenseAim() );
		else
		{
			var pose = DefenseTransform;
			DefenseCenter = pose.Position;
			DefenseFacing = pose.Rotation;
		}
	}

	void ClearDefenseVolume()
	{
		_defenseLive = false;
		_defenseActor = null;
		_defensePilot = null;
		_capturedRounds.Clear();
		CapturedAmmo = 0;
		GunShieldHealth = 0;
	}

	void ReleaseDefenseVolume( bool refire, Ray aim )
	{
		if ( !Networking.IsHost || !_defenseLive ) return;
		var rounds = refire && Actor.IsValid() && Actor.TitanCanAct ? _capturedRounds.ToArray() : [];
		var transform = DefenseTransform;
		// Stop interception before refiring: released shots can never enter our own list.
		ClearDefenseVolume();
		GuardRemaining = 0;
		if ( rounds.Length == 0 )
		{
			if ( refire && Kit == Chassis.Ion ) PlayVortexReleaseCue( transform.Position, threw: false );
			return;
		}
		var target = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( aim, 16384 )
			.IgnoreGameObjectHierarchy( Actor.GameObject ).UseHitboxes().WithoutTags( "trigger", "projectile" ), Titanfall2TraceMask.Shot ).EndPosition;
		var clearance = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( Eye, transform.Position )
			.IgnoreGameObjectHierarchy( Actor.GameObject ).WithoutTags( "trigger", "projectile" ), Titanfall2TraceMask.Shot );
		var origin = clearance.StartedSolid ? Eye : clearance.Hit
			? clearance.EndPosition + (Eye - clearance.EndPosition).Normal : transform.Position;
		var direction = (target - origin).LengthSquared > 1 ? (target - origin).Normal : aim.Forward.Normal;
		var attacker = Actor.Seat?.GetOccupant()?.GameObject ?? Actor.GameObject;
		foreach ( var round in rounds )
		{
			if ( round.Projectile is { } projectile )
			{
				var clampedRemaining = projectile.Settings.FuseSeconds > 0
					? Math.Clamp( projectile.Remaining, 0.1f, Titanfall2TitanDefense.VortexTimedExplosiveFuseLimit )
					: Math.Clamp( projectile.Remaining, 0.1f, 12f );
				var settings = projectile.Settings with
				{
					Lifetime = clampedRemaining,
					FuseSeconds = projectile.Settings.FuseSeconds > 0 ? clampedRemaining : 0
				};
				var refireDir = direction.WithAimCone( Titanfall2TitanDefense.VortexRefireSpreadDegrees * 0.35f, Titanfall2TitanDefense.VortexRefireSpreadDegrees * 0.35f );
				Titanfall2Projectile.Launch( Scene, new Ray( origin, refireDir ), settings, projectile.Damage,
					projectile.TitanDamage, attacker, GameObject, Actor.GameObject, projectile.Profile, projectile.NpcFired );
				continue;
			}
			var shot = round.Shot;
			// Retail _vortex.nut:1068-1073: refires caught bullets in a 7-degree cone with Vortex's 35 Pilot / 140 Titan damage (0.25x shotgun).
			var spreadDir = direction.WithAimCone( Titanfall2TitanDefense.VortexRefireSpreadDegrees, Titanfall2TitanDefense.VortexRefireSpreadDegrees );
			var hit = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( origin, origin + spreadDir * Math.Clamp( shot.Range, 128, 16384 ) )
				.IgnoreGameObjectHierarchy( Actor.GameObject ).UseHitboxes().UseHitPosition().WithoutTags( "trigger", "projectile" ), Titanfall2TraceMask.Shot );
			if ( !Titanfall2TitanDefense.TryInterceptHitscan( Scene, ref hit, attacker, GameObject, shot ) )
			{
				var tags = new TagSet(); tags.Add( "bullet" ); tags.Add( "vortex_refire" );
				var isHeavy = hit.GameObject?.GetComponentInParent<Titanfall2Npc>() is { IsTitan: true };
				var ratio = shot.IsShotgunPellet ? Titanfall2TitanDefense.VortexShotgunDamageRatio : 1f;
				var refireDamage = (isHeavy ? Titanfall2TitanDefense.VortexRefireTitanDamage : Titanfall2TitanDefense.VortexRefirePilotDamage) * ratio;
				Titanfall2HostDamage.ShootBullet( hit, refireDamage, shot.Force, attacker, GameObject, tags );
			}
			PlayVortexRefire( origin, new BaseCombatWeapon.ShotEffect( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, hit.Surface ) );
		}
		PlayVortexReleaseCue( origin, threw: true );
	}

	internal void AbsorbHitscan( Titanfall2DefenseShot shot, float distance, GameObject attacker, GameObject weapon, Vector3 point )
	{
		if ( !Networking.IsHost || !DefenseVolumeActive ) return;
		if ( Kit == Chassis.Legion ) { DamageGunShield( shot.At( distance, true ), point, projectileOrBlast: false ); return; }
		if ( Kit == Chassis.Scorch )
		{
			ApplyShieldVortexDrain( shot.VortexDrain );
			PresentDefenseImpact( point, DefenseFacing, Titanfall2DefensePresentation.Hit.Bullet );
			return;
		}
		ApplyShieldVortexDrain( shot.VortexDrain );
		if ( shot.Refire )
		{
			// Retail _vortex.nut caps caught rounds at 32, cycling oldest out once full.
			if ( _capturedRounds.Count >= Titanfall2TitanDefense.VortexCapacity )
				_capturedRounds.RemoveAt( 0 );
			var captured = shot with { Damage = Titanfall2TitanDefense.VortexRefirePilotDamage, TitanDamage = Titanfall2TitanDefense.VortexRefireTitanDamage, Profile = default, NpcFired = false };
			_capturedRounds.Add( new( captured, null, attacker, weapon ) );
			CapturedAmmo = _capturedRounds.Count;
		}
		PresentDefenseImpact( point, DefenseFacing, Titanfall2DefensePresentation.Hit.Bullet );
	}

	internal void AbsorbProjectile( Titanfall2CapturedProjectile projectile, float distance, GameObject attacker, GameObject weapon, Vector3 point )
	{
		if ( !Networking.IsHost || !DefenseVolumeActive ) return;
		if ( Kit == Chassis.Legion )
		{
			var direct = projectile.Profile.Evaluate( distance, true, projectile.NpcFired, projectile.Damage, projectile.TitanDamage );
			DamageGunShield( direct + MathF.Max( 0, projectile.Settings.SplashTitanDamage > 0 ? projectile.Settings.SplashTitanDamage : projectile.Settings.SplashDamage ), point );
			return;
		}
		if ( Kit == Chassis.Scorch )
		{
			ApplyShieldVortexDrain( projectile.Settings.VortexDrain );
			PresentDefenseImpact( point, DefenseFacing, Titanfall2DefensePresentation.Hit.ProjectileOrBlast );
			return;
		}
		ApplyShieldVortexDrain( projectile.Settings.VortexDrain );
		// A remote satchel has no valid detonation controller after ownership changes;
		// it is absorbed without a refire payload in this first-stage implementation.
		if ( !projectile.Settings.VortexAbsorbOnly && projectile.Settings.Behavior != Titanfall2ProjectileBehavior.RemoteCharge )
		{
			if ( _capturedRounds.Count >= Titanfall2TitanDefense.VortexCapacity )
				_capturedRounds.RemoveAt( 0 );
			_capturedRounds.Add( new( default, projectile, attacker, weapon ) );
			CapturedAmmo = _capturedRounds.Count;
		}
		PresentDefenseImpact( point, DefenseFacing, Titanfall2DefensePresentation.Hit.ProjectileOrBlast );
	}

	internal void ApplyShieldVortexDrain( float fraction )
	{
		if ( !Networking.IsHost || !float.IsFinite( fraction ) || fraction <= 0f ) return;
		var clamped = Math.Clamp( fraction, 0f, 1f );
		if ( Kit == Chassis.Ion )
		{
			var loss = (int)MathF.Ceiling( Titanfall2IonEnergy.Maximum * clamped );
			_ionEnergy.Drain( loss );
			SharedEnergy = _ionEnergy.Count;
			if ( DefenseVolumeActive && SharedEnergy <= 0 ) ReleaseDefenseVolume( true, DefenseAim() );
		}
		else if ( Kit == Chassis.Scorch )
		{
			ThermalShieldMeter = MathF.Max( 0f, ThermalShieldMeter - clamped );
			_thermalRechargeDelay = ThermalRechargeDelay;
			if ( DefenseVolumeActive && ThermalShieldMeter <= 0f ) { ClearDefenseVolume(); GuardRemaining = 0f; }
		}
	}

	internal void DamageGunShield( float damage, Vector3 point, bool projectileOrBlast = true )
	{
		if ( !Networking.IsHost || !DefenseVolumeActive || Kit != Chassis.Legion || !float.IsFinite( damage ) || damage <= 0 ) return;
		GunShieldHealth = MathF.Max( 0, GunShieldHealth - damage );
		var broken = GunShieldHealth <= 0;
		if ( broken )
		{
			GuardRemaining = 0;
			ClearDefenseVolume();
			var gun = Actor.Renderer.IsValid() ? Actor.Renderer.GetAttachment( "PROPGUN" ) : null;
			PresentDefenseImpact( gun?.Position ?? DefenseCenter, gun?.Rotation ?? DefenseFacing, Titanfall2DefensePresentation.Hit.Break );
			return;
		}
		PresentDefenseImpact( point, DefenseFacing, projectileOrBlast ? Titanfall2DefensePresentation.Hit.ProjectileOrBlast : Titanfall2DefensePresentation.Hit.Bullet );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayVortexRefire( Vector3 start, BaseCombatWeapon.ShotEffect shot )
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer || !Actor.IsValid() ) return;
		var beam = new GameObject( Scene, false, "Vortex refire" );
		beam.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		beam.WorldPosition = start;
		if ( (shot.HitPosition - start).LengthSquared > 1 ) beam.WorldRotation = Rotation.LookAt( shot.HitPosition - start );
		var points = beam.AddComponent<Titanfall2ParticleControlPoints>(); points.SetControlPoint( 0, start ); points.SetControlPoint( 1, shot.HitPosition );
		var retail = beam.AddComponent<Titanfall2PlasmaFlight>(); retail.MountIdent = Actor.MountIdent; retail.EffectName = Titanfall2DefensePresentation.VortexTracer;
		var cleanup = beam.AddComponent<TemporaryEffect>(); cleanup.DestroyAfterSeconds = 1.2f; cleanup.WaitForChildEffects = false;
		beam.Enabled = true;
		Titanfall2CombatEffects.Impact( Scene, shot, Actor.MountIdent, "default" );
	}
}
