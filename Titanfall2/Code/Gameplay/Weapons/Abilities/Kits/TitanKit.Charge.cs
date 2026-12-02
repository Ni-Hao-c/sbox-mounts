using Chassis = Titanfall2TitanKit.Chassis;

public enum Titanfall2TitanChargeKind { None, IonLaserShot, MonarchEnergySiphon, LegionPowerShot }

/// <summary>Pure deterministic charge-up rules for Ion Laser Shot, Monarch Energy Siphon, and Legion Power Shot.</summary>
internal static class Titanfall2TitanChargeRules
{
	internal const float IonLaserMaxHoldSeconds = 3.0f;
	internal const float MonarchSiphonMaxHoldSeconds = 3.0f;
	internal const float LegionPowerShotChargeSeconds = 0.75f;
	internal const float LaserZoomFov = 35f;

	/// <summary>Advances a hold-to-aim / release-to-fire charge (Ion Laser Shot, Monarch Energy Siphon).</summary>
	internal static (float Elapsed, bool ShouldFire, bool KeepCharging) StepHoldCharge(
		float currentElapsed, float maxHoldSeconds, bool inputHeld, float deltaTime )
	{
		var elapsed = float.IsFinite( currentElapsed ) ? MathF.Max( 0f, currentElapsed ) : 0f;
		var limit = float.IsFinite( maxHoldSeconds ) && maxHoldSeconds > 0.05f ? maxHoldSeconds : 3.0f;
		var dt = float.IsFinite( deltaTime ) && deltaTime > 0f ? deltaTime : 0f;

		if ( !inputHeld ) return (elapsed, ShouldFire: true, KeepCharging: false);
		elapsed += dt;
		if ( elapsed >= limit ) return (limit, ShouldFire: true, KeepCharging: false);
		return (elapsed, ShouldFire: false, KeepCharging: true);
	}

	/// <summary>Advances Legion Power Shot once Predator Cannon spin-up completes (auto-fires at 0.75s).</summary>
	internal static (float Elapsed, bool ShouldFire) StepPowerShotCharge( float currentElapsed, bool spinReady, float deltaTime )
	{
		var elapsed = float.IsFinite( currentElapsed ) ? MathF.Max( 0f, currentElapsed ) : 0f;
		if ( !spinReady ) return (elapsed, ShouldFire: false);
		var dt = float.IsFinite( deltaTime ) && deltaTime > 0f ? deltaTime : 0f;
		elapsed += dt;
		if ( elapsed >= LegionPowerShotChargeSeconds ) return (LegionPowerShotChargeSeconds, ShouldFire: true);
		return (elapsed, ShouldFire: false);
	}
}

public sealed partial class Titanfall2TitanKit
{
	[Sync( SyncFlags.FromHost )] public Titanfall2TitanChargeKind ActiveCharge { get; private set; }
	[Sync( SyncFlags.FromHost )] public float ChargeElapsed { get; private set; }
	[Sync( SyncFlags.FromHost )] public float ChargeDuration { get; private set; }

	public float ChargeFraction => ActiveCharge != Titanfall2TitanChargeKind.None && ChargeDuration > 0.01f
		? Math.Clamp( ChargeElapsed / ChargeDuration, 0f, 1f ) : 0f;
	public bool IsLegionPowerShotCharging => ActiveCharge == Titanfall2TitanChargeKind.LegionPowerShot;
	public bool IsAimZoomCharging => ActiveCharge is Titanfall2TitanChargeKind.IonLaserShot or Titanfall2TitanChargeKind.MonarchEnergySiphon;

	GameObject _chargePilot;
	GameObject _chargeAudioRoot;
	Titanfall2SoundEventEmitter _chargeAudioEmitter;
	Titanfall2TitanChargeKind _presentedChargeKind;
	bool _presentedChargeLocal;

	internal void UpdateCockpitChargeInput( PlayerController pilot, Ray aim, bool offensePressed, bool offenseDown, bool defensePressed, bool defenseDown )
	{
		if ( !Networking.IsHost || IsProxy || !Ready || !pilot.IsValid() || pilot.IsProxy || Actor.Seat?.GetOccupant() != pilot )
		{
			CancelCharge();
			return;
		}
		if ( _chargePilot is not null && _chargePilot != pilot.GameObject )
			CancelCharge();

		switch ( Kit )
		{
			case Chassis.Ion:
				StepIonLaserCharge( pilot, aim, offensePressed, offenseDown );
				break;
			case Chassis.Monarch:
				StepMonarchSiphonCharge( pilot, aim, defensePressed, defenseDown );
				break;
			case Chassis.Legion:
				StepLegionPowerShotCharge( pilot, aim, offensePressed );
				break;
			default:
				if ( ActiveCharge != Titanfall2TitanChargeKind.None ) CancelCharge();
				break;
		}
	}

	void StepIonLaserCharge( PlayerController pilot, Ray aim, bool offensePressed, bool offenseDown )
	{
		if ( ActiveCharge != Titanfall2TitanChargeKind.IonLaserShot )
		{
			if ( !offensePressed ) return;
			if ( ActionLocks.BlocksOffense )
			{
				LastOffenseFailure = "当前动作期间无法使用激光炮";
				return;
			}
			var ion = IonData();
			if ( ion is null || SharedEnergy < ion.LaserCost )
			{
				if ( ion is not null ) NoteEnergyShortfall( ion.LaserCost );
				LastOffenseFailure = "共享能量不足";
				return;
			}
			if ( OffenseRemaining > 0 || !CanActivateOffhand( Titanfall2TitanAiAction.Offense ) )
			{
				LastOffenseFailure = "激光炮冷却中";
				return;
			}
			LastOffenseFailure = null;
			if ( !offenseDown )
			{
				TryOffense( aim, pilot.GameObject );
				return;
			}
			Actor.CancelTitanReload();
			ActiveCharge = Titanfall2TitanChargeKind.IonLaserShot;
			ChargeElapsed = 0f;
			ChargeDuration = Titanfall2TitanChargeRules.IonLaserMaxHoldSeconds;
			_chargePilot = pilot.GameObject;
			return;
		}

		if ( ActionLocks.BlocksOffense || SharedEnergy < (IonData()?.LaserCost ?? 550) )
		{
			CancelCharge();
			return;
		}

		var (elapsed, shouldFire, keepCharging) = Titanfall2TitanChargeRules.StepHoldCharge(
			ChargeElapsed, ChargeDuration, offenseDown, Time.Delta );
		ChargeElapsed = elapsed;
		if ( shouldFire )
		{
			CancelCharge();
			TryOffense( aim, pilot.GameObject );
		}
		else if ( !keepCharging )
		{
			CancelCharge();
		}
	}

	void StepMonarchSiphonCharge( PlayerController pilot, Ray aim, bool defensePressed, bool defenseDown )
	{
		if ( ActiveCharge != Titanfall2TitanChargeKind.MonarchEnergySiphon )
		{
			if ( !defensePressed ) return;
			if ( ActionLocks.BlocksDefense || DefenseRemaining > 0 || !CanActivateOffhand( Titanfall2TitanAiAction.Defense ) )
				return;
			if ( !defenseDown )
			{
				TryDefense( aim, pilot.GameObject );
				return;
			}
			Actor.CancelTitanReload();
			ActiveCharge = Titanfall2TitanChargeKind.MonarchEnergySiphon;
			ChargeElapsed = 0f;
			ChargeDuration = Titanfall2TitanChargeRules.MonarchSiphonMaxHoldSeconds;
			_chargePilot = pilot.GameObject;
			return;
		}

		if ( ActionLocks.BlocksDefense || !CanActivateOffhand( Titanfall2TitanAiAction.Defense ) )
		{
			CancelCharge();
			return;
		}

		var (elapsed, shouldFire, keepCharging) = Titanfall2TitanChargeRules.StepHoldCharge(
			ChargeElapsed, ChargeDuration, defenseDown, Time.Delta );
		ChargeElapsed = elapsed;
		if ( shouldFire )
		{
			CancelCharge();
			TryDefense( aim, pilot.GameObject );
		}
		else if ( !keepCharging )
		{
			CancelCharge();
		}
	}

	void StepLegionPowerShotCharge( PlayerController pilot, Ray aim, bool offensePressed )
	{
		if ( ActiveCharge != Titanfall2TitanChargeKind.LegionPowerShot )
		{
			if ( !offensePressed ) return;
			if ( ActionLocks.BlocksOffense || OffenseRemaining > 0 || !CanActivateOffhand( Titanfall2TitanAiAction.Offense ) )
			{
				LastOffenseFailure = "强力射击冷却中";
				return;
			}
			if ( Actor.Reloading || Actor.Rounds <= 0 )
			{
				LastOffenseFailure = "主武器换弹或弹药不足";
				return;
			}
			LastOffenseFailure = null;
			ActiveCharge = Titanfall2TitanChargeKind.LegionPowerShot;
			ChargeElapsed = 0f;
			ChargeDuration = Titanfall2TitanChargeRules.LegionPowerShotChargeSeconds;
			_chargePilot = pilot.GameObject;
			return;
		}

		if ( Actor.Reloading || Actor.Rounds <= 0 || ActionLocks.BlocksOffense )
		{
			CancelCharge();
			return;
		}

		var (elapsed, shouldFire) = Titanfall2TitanChargeRules.StepPowerShotCharge( ChargeElapsed, LegionSpinReady, Time.Delta );
		ChargeElapsed = elapsed;
		if ( shouldFire )
		{
			CancelCharge();
			TryOffense( aim, pilot.GameObject );
		}
	}

	internal void CancelCharge()
	{
		if ( !Networking.IsHost || IsProxy ) return;
		ActiveCharge = Titanfall2TitanChargeKind.None;
		ChargeElapsed = 0f;
		ChargeDuration = 0f;
		_chargePilot = null;
		if ( !Application.IsHeadless && !Application.IsDedicatedServer )
			ClearChargePresentation();
	}

	internal void CancelTransientActions( bool includeLifecycle = false )
	{
		CancelCharge();
		ClearIonInput();
		ClearPrimaryAdsInput();
		ClearHoldDefenseInput();
		if ( !Networking.IsHost || IsProxy ) return;
		CancelOffhandAction();
		CancelActiveMelee();
		MeleeActionRemaining = 0f;
		if ( !includeLifecycle ) return;
		ClearRearm();
		_rockets = 0;
		ClearDefenseVolume();
		GuardRemaining = 0f;
	}

	void TickChargeSafety()
	{
		if ( ActiveCharge == Titanfall2TitanChargeKind.None ) return;
		var occupant = Actor.Seat?.GetOccupant()?.GameObject;
		if ( !Ready || _chargePilot is null || !_chargePilot.IsValid() || occupant != _chargePilot )
			CancelCharge();
	}

	void UpdateChargePresentation()
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer ) return;
		var activeKind = Actor.IsValid() && Actor.TitanCanAct && !Actor.IsInTermination && Actor.Seat is not { IsTransitioning: true }
			? ActiveCharge : Titanfall2TitanChargeKind.None;
		// Legion Power Shot charge sound begins once Predator Cannon spin-up finishes.
		if ( activeKind == Titanfall2TitanChargeKind.LegionPowerShot && !LegionSpinReady )
			activeKind = Titanfall2TitanChargeKind.None;

		var local = DefenseLocalPilot;
		if ( activeKind == Titanfall2TitanChargeKind.None )
		{
			ClearChargePresentation();
			return;
		}
		if ( _presentedChargeKind == activeKind && _presentedChargeLocal == local && _chargeAudioRoot.IsValid() )
		{
			_chargeAudioRoot.WorldPosition = Eye;
			return;
		}

		ClearChargePresentation();
		_presentedChargeKind = activeKind;
		_presentedChargeLocal = local;
		var sound = activeKind switch
		{
			Titanfall2TitanChargeKind.IonLaserShot => local ? "Weapon_ShoulderLaser_StutterBuild_1P" : "Weapon_ShoulderLaser_StutterBuild_3P",
			Titanfall2TitanChargeKind.MonarchEnergySiphon => local ? "Weapon_EnergySyphon_Charge_1P" : "Weapon_EnergySyphon_Charge_3P",
			Titanfall2TitanChargeKind.LegionPowerShot => local ? "Weapon_Predator_Powershot_ChargeUp_1P" : "Weapon_Predator_Powershot_ChargeUp_3P",
			_ => null
		};
		if ( string.IsNullOrEmpty( sound ) ) return;

		_chargeAudioRoot = new GameObject( Actor.GameObject, false, "TF2 Titan Charge Audio" );
		_chargeAudioRoot.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_chargeAudioRoot.WorldPosition = Eye;
		_chargeAudioEmitter = _chargeAudioRoot.AddComponent<Titanfall2SoundEventEmitter>();
		_chargeAudioRoot.Enabled = true;
		_chargeAudioEmitter.Play( Actor.MountIdent, sound, local, Eye, sustain: false );
	}

	void ClearChargePresentation()
	{
		_presentedChargeKind = Titanfall2TitanChargeKind.None;
		_presentedChargeLocal = false;
		if ( _chargeAudioEmitter.IsValid() ) _chargeAudioEmitter.StopAll();
		if ( _chargeAudioRoot.IsValid() ) _chargeAudioRoot.Destroy();
		_chargeAudioEmitter = null;
		_chargeAudioRoot = null;
	}
}
