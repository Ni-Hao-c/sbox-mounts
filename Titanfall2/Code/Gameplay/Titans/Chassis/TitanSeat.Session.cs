/// <summary>Pure deterministic state tracker verifying that every suspended seat resource is released once.</summary>
internal record struct Titanfall2TitanSeatSessionState
{
	public bool Active { get; private set; }
	public bool InventorySuspended { get; private set; }
	public bool ViewModelCaptured { get; private set; }
	public bool AiNavigationSuspended { get; private set; }
	public int ReleaseCount { get; private set; }

	internal bool Begin()
	{
		if ( Active ) return false;
		Active = true;
		return true;
	}

	internal bool SuspendInventory( bool hasInventory, bool hasViewModel )
	{
		if ( !Active || InventorySuspended ) return false;
		InventorySuspended = true;
		ViewModelCaptured = hasInventory && hasViewModel;
		return true;
	}

	internal bool SuspendAiNavigation()
	{
		if ( !Active || AiNavigationSuspended ) return false;
		AiNavigationSuspended = true;
		return true;
	}

	internal bool Release( out bool restoreInventory, out bool restoreViewModel, out bool restoreAiNavigation )
	{
		restoreInventory = false;
		restoreViewModel = false;
		restoreAiNavigation = false;
		if ( !Active ) return false;
		restoreInventory = InventorySuspended;
		restoreViewModel = ViewModelCaptured;
		restoreAiNavigation = AiNavigationSuspended;
		Active = false;
		InventorySuspended = false;
		ViewModelCaptured = false;
		AiNavigationSuspended = false;
		ReleaseCount++;
		return true;
	}
}

/// <summary>Owns all pilot and AI resources suspended while a pilot is embarking, seated, or disembarking.</summary>
internal sealed class Titanfall2TitanPilotSession
{
	Titanfall2TitanSeatSessionState _state;
	BaseInventoryComponent _inventory;
	BaseCombatWeapon _weapon;
	bool _previousPumping;
	bool _previousThirdPerson;
	bool _previousViewEnabled;

	internal PlayerController Pilot { get; }
	internal bool IsActive => _state.Active;

	internal Titanfall2TitanPilotSession( PlayerController pilot )
	{
		Pilot = pilot;
		_state.Begin();
	}

	internal void SuspendPilot()
	{
		if ( !Pilot.IsValid() ) return;
		var inventory = Pilot.GetComponent<BaseInventoryComponent>();
		var weapon = inventory.IsValid() ? inventory.ActiveItem as BaseCombatWeapon : null;
		var hasView = weapon?.ViewModel.IsValid() == true;
		if ( !_state.SuspendInventory( inventory.IsValid(), hasView ) ) return;

		_previousThirdPerson = Pilot.ThirdPerson;
		Pilot.ThirdPerson = false;
		_inventory = inventory;
		if ( inventory.IsValid() )
		{
			_previousPumping = inventory.ManualPumping;
			inventory.ManualPumping = true;
			_weapon = weapon;
			if ( hasView )
			{
				_previousViewEnabled = weapon.ViewModel.Enabled;
				weapon.ViewModel.Enabled = false;
			}
		}
		Pilot.GetComponentInChildren<Titanfall2WeaponSoundEmitter>()?.StopFiring();
	}

	internal void SuspendAiNavigation( Titanfall2Npc actor )
	{
		if ( !actor.IsValid() || !_state.SuspendAiNavigation() ) return;
		if ( actor.Movement.IsValid() ) { actor.Movement.Stop(); actor.Movement.Enabled = false; }
		if ( actor.Agent.IsValid() ) { actor.Agent.Stop(); actor.Agent.Enabled = false; }
	}

	internal void Release( Titanfall2Npc actor )
	{
		if ( !_state.Release( out var restoreInventory, out var restoreView, out var restoreAi ) ) return;

		if ( restoreInventory )
		{
			if ( Pilot.IsValid() ) Pilot.ThirdPerson = _previousThirdPerson;
			if ( _inventory.IsValid() ) _inventory.ManualPumping = _previousPumping;
			if ( restoreView && _weapon?.ViewModel.IsValid() == true ) _weapon.ViewModel.Enabled = _previousViewEnabled;
		}
		_inventory = null;
		_weapon = null;

		if ( restoreAi && actor.IsValid() && !actor.Dead )
		{
			if ( actor.Agent.IsValid() && actor.NavigationMode == Titanfall2Npc.Navigation.Ground && actor.MoveSpeed > 0 )
				actor.Agent.Enabled = true;
			if ( actor.Movement.IsValid() && actor.UsesEngineSchedules )
				actor.Movement.Enabled = true;
		}
	}
}

public sealed partial class Titanfall2TitanSeat
{
	Titanfall2TitanPilotSession _session;

	void EnsureSession( PlayerController pilot )
	{
		if ( !pilot.IsValid() ) return;
		if ( _session is not null && _session.Pilot != pilot )
		{
			_session.Release( Actor );
			_session = null;
		}
		_session ??= new Titanfall2TitanPilotSession( pilot );
		_session.SuspendPilot();
		if ( Networking.IsHost ) _session.SuspendAiNavigation( Actor );
	}

	void ClearTransientCockpitState()
	{
		_hasInterceptedInput = false;
		_cockpitInputYielded = false;
		_interceptedInput = default;
		var kit = Actor?.GetComponent<Titanfall2TitanKit>();
		kit?.ClearIonInput();
		kit?.ClearPrimaryAdsInput();
		kit?.ClearHoldDefenseInput();
		_dashTime = 0;
		_phaseDashActive = false;
		_verticalVelocity = 0;
	}

	void EndSession( bool stopLocomotion, bool destroyUi = false )
	{
		EndBoardingAnimation();
		if ( Networking.IsHost && !IsProxy )
		{
			BoardingPilot = null;
			EmbarkRemaining = 0;
		}
		ClearTransientCockpitState();
		if ( stopLocomotion )
		{
			if ( Networking.IsHost && !IsProxy ) StopDriveLocomotion( releaseStance: true );
			else SyncDriveColliderStance( false );
		}
		_session?.Release( Actor );
		_session = null;
		if ( destroyUi )
		{
			if ( _hud.IsValid() ) _hud.Destroy();
			if ( _cockpitView.IsValid() ) _cockpitView.Destroy();
		}
	}
}
