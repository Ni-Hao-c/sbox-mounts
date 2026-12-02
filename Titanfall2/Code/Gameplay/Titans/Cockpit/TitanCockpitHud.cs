using Sandbox.UI;
using Sandbox.UI.Construct;

/// <summary>A local-only native HUD. Its state is read from the actor, kit and core.</summary>
[Hide]
public sealed partial class Titanfall2TitanCockpitHud : Titanfall2MountPanelComponent
{
	const int DefenseSlot = 0;
	const int UtilitySlot = 1;
	const int OffenseSlot = 2;
	const int SmokeSlot = 3;

	[Property] public Titanfall2TitanSeat Seat { get; set; }
	Label _name, _link, _tier, _heading, _telemetry, _health, _shield, _ammo, _weapon, _coreName, _coreState, _message, _controls, _target, _dashLabel;
	Panel _healthFill, _shieldFill, _reticle, _hitmarker, _ionBar, _ionFill, _toneLocks, _northstarCharge, _legionSpinBar, _legionSpinFill, _embarkBar, _embarkFill, _phaseOverlay;
	Panel _healthSegments, _shieldImpact, _reloadBar, _reloadFill, _toneMarker;
	readonly List<Panel> _tonePips = [];
	readonly List<Panel> _toneWorldPips = [];
	readonly List<Panel> _northstarPips = [];
	readonly List<Panel> _sonarMarkers = [];
	readonly List<GameObject> _sonarTargets = [];
	Titanfall2CoreGauge _coreGauge;
	Image _chassisArt, _weaponArt, _coreArt, _damageArt, _hullBackground, _hullArt, _shieldArt, _dashArt;
	Panel _dashFill;
	readonly List<Image> _abilityArt = [];
	readonly Dictionary<Image, string> _requestedArt = [];
	Titanfall2TitanKit.Chassis _artKit = (Titanfall2TitanKit.Chassis)(-1);
	Titanfall2TitanReticleShape _artWeaponShape;
	string _artWeapon;
	int _artHealthSegments;
	float _lastHealth, _lastShield;
	TimeUntil _damageFlash, _shieldFlash;
	bool _shieldBroken;
	int _lastShotSerial = -1;
	int _lastHitSerial = -1;
	TimeUntil _hitFlash;
	bool _hitKill;
	float _reticleKick;
	float _aimDistance;
	readonly List<(Panel Panel, Label Key, Label Name, Label State, Panel Fill)> _abilities = [];
	TimeUntil _targetCheck;
	GameObject _aimTarget;

	internal static string FormatHeading( float yawDegrees )
	{
		var normalized = ((360f - yawDegrees) % 360f + 360f) % 360f;
		string[] cardinals = ["N", "NE", "E", "SE", "S", "SW", "W", "NW"];
		var index = (int)MathF.Floor( (normalized + 22.5f) / 45f ) % 8;
		return $"{cardinals[index]}  {(int)MathF.Round( normalized ) % 360:000}°";
	}

	protected override void OnEnabled()
	{
		base.OnEnabled();
		if ( !Panel.IsValid() ) return;
		_abilities.Clear();
		_abilityArt.Clear();
		_requestedArt.Clear();
		_tonePips.Clear();
		_toneWorldPips.Clear();
		_visibleTrackedTarget = false;
		ResetTrackerSight();
		_northstarPips.Clear();
		_sonarMarkers.Clear();
		_artKit = (Titanfall2TitanKit.Chassis)(-1);
		_artWeaponShape = default;
		_artWeapon = "";
		_artHealthSegments = 0;
		_lastHealth = _lastShield = 0;
		_damageFlash = _shieldFlash = _hitFlash = 0f;
		_shieldBroken = false;
		_lastShotSerial = -1;
		_lastHitSerial = -1;
		_reticleKick = 0;
		_aimTarget = null;
		_targetCheck = 0;

		// Mount assets are not part of the host game's stylesheet filesystem.
		Panel.StyleSheet.AddInline( CockpitStyles, "titanfall2:cockpit" );
		_damageArt = Panel.Add.Image( classname: "damage-overlay" );
		_shieldImpact = Panel.Add.Panel( "shield-impact" );
		_phaseOverlay = Panel.Add.Panel( "phase-overlay" );
		for ( var i = 0; i < 12; i++ ) _sonarMarkers.Add( Panel.Add.Panel( "sonar-marker" ) );

		var header = Panel.Add.Panel( "link-header" );
		_name = header.Add.Label( "", "chassis" );
		_link = header.Add.Label( "", "link-state" );
		_tier = header.Add.Label( "", "upgrade-tier" );

		var compass = Panel.Add.Panel( "compass-bar" );
		_heading = compass.Add.Label( "", "heading" );
		_telemetry = compass.Add.Label( "", "telemetry" );

		_embarkBar = Panel.Add.Panel( "embark-progress" );
		_embarkFill = AddBar( _embarkBar, "embark-bar" );

		_toneMarker = Panel.Add.Panel( "tone-world-marker" );
		for ( var i = 0; i < 3; i++ ) _toneWorldPips.Add( _toneMarker.Add.Panel( "tone-pip" ) );

		_retailCrosshair = Panel.AddChild<Titanfall2CockpitCrosshairPanel>( "retail-crosshair" );
		_reticle = Panel.Add.Panel( "reticle" );
		BuildPrimaryReticle();

		_hitmarker = _reticle.Add.Panel( "hitmarker" );
		_hitmarker.Add.Panel( "hm-arm hm-tl" );
		_hitmarker.Add.Panel( "hm-arm hm-tr" );
		_hitmarker.Add.Panel( "hm-arm hm-bl" );
		_hitmarker.Add.Panel( "hm-arm hm-br" );

		_toneLocks = _reticle.Add.Panel( "tone-locks" );
		for ( var i = 0; i < 3; i++ ) _tonePips.Add( _toneLocks.Add.Panel( "tone-pip" ) );

		_ionBar = _reticle.Add.Panel( "ion-energy-reticle" );
		_ionFill = _ionBar.Add.Panel( "ion-energy-fill" );

		_northstarCharge = _reticle.Add.Panel( "northstar-charge" );
		for ( var i = 0; i < Titanfall2TitanPrimaryAdsRules.NorthstarMaxChargeLevel; i++ )
			_northstarPips.Add( _northstarCharge.Add.Panel( "northstar-pip" ) );

		_legionSpinBar = _reticle.Add.Panel( "legion-spin-reticle" );
		_legionSpinFill = _legionSpinBar.Add.Panel( "legion-spin-fill" );

		_target = Panel.Add.Label( "", "target-state" );
		_message = Panel.Add.Label( "", "cockpit-message" );

		var integrity = Panel.Add.Panel( "integrity" );
		_chassisArt = integrity.Add.Image( classname: "chassis-art" );
		integrity.Add.Label( "机体完整度 / HULL", "eyebrow" );
		_health = integrity.Add.Label( "", "stat" );
		_healthFill = AddBar( integrity, "hull-bar", retail: true );
		_shield = integrity.Add.Label( "", "shield-stat" );
		_shieldFill = AddBar( integrity, "shield-bar" );
		_shieldArt = _shieldFill.Add.Image( classname: "bar-art" );

		// Retail creates earn_meter, ability_hud and ammo_counter separately from
		// ajax_cockpit_base/lower. Keep those groups independent here as well.
		var systems = Panel.Add.Panel( "systems" );
		var core = systems.Add.Panel( "core" );
		_coreGauge = core.AddChild<Titanfall2CoreGauge>( "core-gauge" );
		_coreArt = core.Add.Image( classname: "core-art" );
		_coreName = core.Add.Label( "", "core-name" );
		_coreState = core.Add.Label( "", "core-state" );

		var ammunition = Panel.Add.Panel( "ammunition" );
		_weaponArt = ammunition.Add.Image( classname: "weapon-art" );
		_weapon = ammunition.Add.Label( "", "eyebrow" );
		_ammo = ammunition.Add.Label( "", "rounds" );
		_reloadBar = ammunition.Add.Panel( "reload-progress" );
		_reloadFill = _reloadBar.Add.Panel( "reload-progress-fill" );

		// Retail cl_weapon_status.gnut lays out 3 bottom slots (Left=Defense, Center=Utility,
		// Right=Offense) with Electric Smoke stacked directly above Center (xPos=1, yPos=1).
		var row = systems.Add.Panel( "abilities" );
		var leftCol = row.Add.Panel( "ability-col" );
		var centerCol = row.Add.Panel( "ability-col ability-col-center" );
		var rightCol = row.Add.Panel( "ability-col" );

		var defenseSlot = AddAbilityCard( leftCol, "ability" );
		var smokeSlot = AddAbilityCard( centerCol, "ability ability-smoke" );
		var utilitySlot = AddAbilityCard( centerCol, "ability" );
		var offenseSlot = AddAbilityCard( rightCol, "ability" );

		(Panel Panel, Image Art, Label Key, Label Name, Label State, Panel Fill)[] orderedSlots =
			[defenseSlot, utilitySlot, offenseSlot, smokeSlot];
		foreach ( var slot in orderedSlots )
		{
			_abilityArt.Add( slot.Art );
			_abilities.Add( (slot.Panel, slot.Key, slot.Name, slot.State, slot.Fill) );
		}

		var dash = Panel.Add.Panel( "dash" );
		_dashLabel = dash.Add.Label( "", "dash-label" );
		_dashFill = AddBar( dash, "dash-bar" );
		_dashArt = _dashFill.Add.Image( classname: "dash-art" );
		_controls = Panel.Add.Label( "", "controls" );
	}

	(Panel Panel, Image Art, Label Key, Label Name, Label State, Panel Fill) AddAbilityCard( Panel parent, string className )
	{
		var card = parent.Add.Panel( className );
		var iconWrap = card.Add.Panel( "ability-icon-wrap" );
		var art = iconWrap.Add.Image( classname: "ability-art" );
		var fill = AddBar( card, "ability-bar" );
		var key = card.Add.Label( "", "key" );
		var name = card.Add.Label( "", "ability-name" );
		var state = card.Add.Label( "", "ability-state" );
		return (card, art, key, name, state, fill);
	}

	Panel AddBar( Panel parent, string name, bool retail = false )
	{
		var bar = parent.Add.Panel( "bar " + name );
		if ( retail ) _hullBackground = bar.Add.Image( classname: "bar-background" );
		var fill = bar.Add.Panel( "fill" );
		if ( retail ) _hullArt = fill.Add.Image( classname: "bar-art" );
		if ( retail ) _healthSegments = bar.Add.Panel( "hull-segments" );
		return fill;
	}
	internal static string FormatKeyLabel( string origin )
	{
		if ( string.IsNullOrWhiteSpace( origin ) ) return "未绑定";
		return origin.Trim().ToUpperInvariant() switch
		{
			"MOUSE1" => "LMB",
			"MOUSE2" => "RMB",
			"MOUSE3" => "MMB",
			"LEFT CTRL" or "LCTRL" => "CTRL",
			"RIGHT CTRL" or "RCTRL" => "RCTRL",
			"LEFT SHIFT" or "LSHIFT" => "SHIFT",
			"RIGHT SHIFT" or "RSHIFT" => "RSHIFT",
			"LEFT ALT" or "LALT" => "ALT",
			var other => other
		};
	}
	internal static string FormatRuiKeyLabel( string origin ) =>
		string.IsNullOrWhiteSpace( origin ) ? "" : FormatKeyLabel( origin );
	static string Key( string action ) => string.IsNullOrWhiteSpace( action ) ? "未绑定" : FormatKeyLabel( Input.GetButtonOrigin( action ) );
	static void Fill( Panel panel, float value ) { if ( panel.IsValid() ) panel.Style.Width = Length.Percent( Math.Clamp( value, 0, 1 ) * 100 ); }
	internal static string Remaining( float seconds ) => seconds <= 0 ? "就绪" : $"{MathF.Ceiling( seconds )}s";

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Panel.IsValid() ) return;
		var actor = Seat?.Actor;
		var visible = Seat.IsValid() && Seat.LocalPilot.IsValid() && actor is { IsValid: true, Dead: false, IsInTermination: false };
		Panel.Style.Display = visible ? DisplayMode.Flex : DisplayMode.None;
		if ( !visible || !_name.IsValid() ) return;

		var kit = actor.GetComponent<Titanfall2TitanKit>();
		var core = actor.GetComponent<Titanfall2TitanCore>();
		var reticleProfile = GetPrimaryReticleProfile( actor );
		UpdateRetailArtwork( actor, kit, reticleProfile.Shape );

		_name.Text = actor.DisplayName ?? "TITAN";
		_link.Text = Seat.IsEmbarking ? $"正在登乘 · {Seat.EmbarkRemaining:0.0}s" : "LINK ESTABLISHED · 手动驾驶";
		_tier.Text = core is { Kit: Titanfall2TitanKit.Chassis.Monarch, UpgradeLevel: > 0 }
			? $"UPGRADE CORE · TIER {core.UpgradeLevel}"
			: "";

		if ( Seat.IsEmbarking )
		{
			var progress = 1f - Seat.EmbarkRemaining / MathF.Max( 0.1f, Seat.EmbarkSeconds );
			Fill( _embarkFill, progress );
		}

		var yaw = Seat.LocalPilot.EyeTransform.Rotation.Angles().yaw;
		var speedKmh = MathF.Round( Seat.DriveVelocity.WithZ( 0 ).Length * 0.09144f );
		_heading.Text = FormatHeading( yaw );
		var gait = Seat.DashRemainingVisual > 0f ? "DASH" : Seat.IsSprinting ? "SPRINT" : Seat.IsCrouched ? "CROUCH" : "WALK";
		_telemetry.Text = $"{speedKmh:00} KM/H  //  {gait}  //  {(kit is { DashRemaining: <= 0 } ? "DASH READY" : "THRUST RECHARGE")}";

		Panel.SetClass( "boarding", Seat.IsEmbarking );
		Panel.SetClass( "piloting", !Seat.IsEmbarking );
		Panel.SetClass( "critical", actor.IsDoomed || actor.Health <= actor.MaxHealth * 0.25f );

		var healthMaximum = actor.IsDoomed ? actor.MaxDoomedHealth : actor.MaxHealth;
		_health.Text = $"{(actor.IsDoomed ? "危急 · DOOMED  " : "")}{MathF.Ceiling( actor.Health ):N0} / {healthMaximum:N0}";
		_shield.Text = $"护盾  {MathF.Ceiling( actor.Shield ):N0} / {actor.MaxShield:N0}";
		Fill( _healthFill, actor.Health / MathF.Max( 1, healthMaximum ) );
		Fill( _shieldFill, actor.Shield / MathF.Max( 1, actor.MaxShield ) );

		_weapon.Text = core is { SwordCoreActive: true } ? "浪人 · 宽刃剑核心" : WeaponName( reticleProfile.Shape );
		_ammo.Text = actor.Reloading ? "装填中" : core is { UnlimitedAmmo: true } ? "∞" : $"{actor.Rounds:00}";
		_ammo.SetClass( "reloading", actor.Reloading );
		_reloadBar.SetClass( "active", actor.Reloading );
		if ( actor.Reloading ) Fill( _reloadFill, actor.TitanReloadProgress );

		UpdateTarget( actor, kit, reticleProfile.HostileRange );
		UpdateReticleFeedback( actor, kit, core, reticleProfile );

		if ( kit.IsValid() )
		{
			if ( kit.Kit == Titanfall2TitanKit.Chassis.Ion )
			{
				var ionOffenseExtra = kit.ActiveCharge == Titanfall2TitanChargeKind.IonLaserShot
					? $"蓄力 {kit.ChargeElapsed:0.0}s · 松手发射"
					: $"能量 {kit.SharedEnergy}/{kit.SharedEnergyMaximum}";
				SetAbility( OffenseSlot, Seat.OffenseAction, AbilityName( kit.OffenseName ), kit.OffenseRemaining, 1,
					ionOffenseExtra, kit.CanIonLaser || kit.ActiveCharge == Titanfall2TitanChargeKind.IonLaserShot );
				SetAbility( DefenseSlot, Seat.EffectiveDefenseAction ?? Seat.EffectiveDefenseAltAction, AbilityName( kit.DefenseName ), 0, 1,
					kit.IonVortexActive ? $"反射 · {kit.CapturedAmmo} 发" : "按住吸收", kit.SharedEnergy >= 100 );
				SetAbility( UtilitySlot, Seat.UtilityAction, AbilityName( kit.UtilityName ), kit.UtilityRemaining, kit.UtilityCooldownSeconds,
					kit.SharedEnergy < 350 ? "能量不足" : null, kit.CanUseUtility );
				Fill( _abilities[OffenseSlot].Fill, kit.ActiveCharge == Titanfall2TitanChargeKind.IonLaserShot
					? kit.ChargeFraction : (float)kit.SharedEnergy / kit.SharedEnergyMaximum );
				Fill( _abilities[DefenseSlot].Fill, (float)kit.SharedEnergy / kit.SharedEnergyMaximum );
			}
			else
			{
				var offenseExtra = kit.Kit == Titanfall2TitanKit.Chassis.Tone ? $"标记 {kit.TrackerMarks}/3"
					: kit.Kit == Titanfall2TitanKit.Chassis.Legion ? (kit.IsLegionPowerShotCharging ? (kit.LegionSpinReady ? $"蓄力 {kit.ChargeFraction * 100f:0}%" : "枪管预热中") : (kit.LegionLongRangeMode ? "远距·穿甲" : "近距·霰弹"))
					: kit.RoninArcWavePresenting ? (kit.AiPhase == Titanfall2TitanAiPhase.Prepare ? "抬剑" : "收招")
					: null;
				var profile = Titanfall2TitanChassisCatalog.Get( kit.Kit );
				SetAbility( OffenseSlot, Seat.OffenseAction, AbilityName( kit.OffenseName ), kit.OffenseRemaining,
					profile.OffenseCooldownSeconds, offenseExtra,
					kit.Kit != Titanfall2TitanKit.Chassis.Tone || kit.HasTrackerLock );
				if ( kit.IsLegionPowerShotCharging ) Fill( _abilities[OffenseSlot].Fill, kit.ChargeFraction );
				if ( kit.RoninArcWavePresenting ) _abilities[OffenseSlot].Panel.SetClass( "ready", false );

				if ( kit.Kit == Titanfall2TitanKit.Chassis.Scorch )
				{
					var pct = (int)MathF.Round( kit.ThermalShieldMeter * 100f );
					SetAbility( DefenseSlot, Seat.EffectiveDefenseAction ?? Seat.EffectiveDefenseAltAction, AbilityName( kit.DefenseName ), 0, 1,
						kit.GuardRemaining > 0 ? $"灼烧 · {pct}%" : $"按住 · {pct}%", kit.ThermalShieldMeter >= 0.20f );
					Fill( _abilities[DefenseSlot].Fill, kit.ThermalShieldMeter );
				}
				else if ( kit.Kit == Titanfall2TitanKit.Chassis.Ronin )
				{
					SetAbility( DefenseSlot, Seat.EffectiveDefenseAction ?? Seat.EffectiveDefenseAltAction, AbilityName( kit.DefenseName ), 0, 1,
						kit.RoninBlocking ? "格挡中" : "按住格挡", !kit.IsPhasing );
					Fill( _abilities[DefenseSlot].Fill, kit.RoninBlocking ? 1f : 0.7f );
				}
				else
				{
					var defenseExtra = kit.ActiveCharge == Titanfall2TitanChargeKind.MonarchEnergySiphon
						? $"蓄力 {kit.ChargeElapsed:0.0}s · 松手发射"
						: kit.GuardRemaining > 0 ? $"生效 {kit.GuardRemaining:0.0}s" : null;
					SetAbility( DefenseSlot, Seat.EffectiveDefenseAction ?? Seat.EffectiveDefenseAltAction, AbilityName( kit.DefenseName ), kit.DefenseRemaining,
						profile.DefenseCooldownSeconds, defenseExtra );
					if ( kit.ActiveCharge == Titanfall2TitanChargeKind.MonarchEnergySiphon )
						Fill( _abilities[DefenseSlot].Fill, kit.ChargeFraction );
				}

				var utilityExtra = kit.RearmCharging ? "重整蓄力中"
					: kit.IsHovering ? $"悬停 {kit.HoverRemaining:0.0}s"
					: kit.IsPhasing ? $"相位 {kit.PhaseRemaining:0.0}s"
					: kit.Kit == Titanfall2TitanKit.Chassis.Scorch ? $"充能 {kit.CanisterCharges}/{Titanfall2TitanKit.MaxScorchCanisterCharges}"
					: kit.Kit == Titanfall2TitanKit.Chassis.Legion ? (kit.LegionLongRangeMode ? "远距" : "近距")
					: null;
				SetAbility( UtilitySlot, Seat.UtilityAction, AbilityName( kit.UtilityName ), kit.UtilityRemaining,
					kit.UtilityCooldownSeconds, utilityExtra, kit.CanUseUtility );
			}

			var smokeReady = kit.SmokeCharges > 0 && kit.SmokeRemaining <= 0f;
			var smokeExtra = kit.SmokeCharges > 0 ? $"库存 {kit.SmokeCharges}/{Titanfall2TitanKit.MaxSmokeCharges}" : "核心 20% 充能";
			SetAbility( SmokeSlot, Seat.SmokeAction, AbilityName( kit.SmokeName ), kit.SmokeRemaining, 1.5f, smokeExtra, smokeReady );
			Fill( _abilities[SmokeSlot].Fill, (float)kit.SmokeCharges / Titanfall2TitanKit.MaxSmokeCharges );

			var maxDashes = Math.Max( 1, kit.MaxDashCharges );
			var dashReady = kit.DashCharges > 0;
			_dashLabel.Text = maxDashes > 1
				? (dashReady ? $"[{Key( Seat.DashAction )}] 推进 {kit.DashCharges}/{maxDashes}" : $"推进充能 0/{maxDashes} · {kit.DashRemaining:0.0}s")
				: (dashReady ? $"[{Key( Seat.DashAction )}] 推进就绪" : $"推进充能 {kit.DashRemaining:0.0}s");
			_dashLabel.SetClass( "ready", dashReady );
			var dashFill = (kit.DashCharges + (kit.DashCharges < maxDashes ? kit.DashRechargeProgress : 0f)) / maxDashes;
			Fill( _dashFill, dashFill );
			_phaseOverlay?.SetClass( "active", kit.IsPhasing );
		}
		else
		{
			_phaseOverlay?.SetClass( "active", false );
		}

		var supported = core is { Supported: true };
		_coreName.Text = supported ? $"[{Key( Seat.CoreAction )}]  {AbilityName( core.Name )}"
			: "核心 · 此机体尚未接入";
		_coreState.Text = !supported ? "—" : core.IsCharging ? $"蓄力 {core.ChargeupRemaining:0.0}s"
			: core.IsActive ? $"生效 {core.ActiveRemaining:0.0}s" : core.CanActivate ? "核心就绪"
			: $"{MathF.Floor( core.Charge * 100 )}%";
		_coreGauge.SetValue( !supported ? 0 : core.IsActive ? core.ActiveRemaining / MathF.Max( 0.1f, core.Duration ) : core.Charge,
			core is { CanActivate: true } or { IsActive: true }, supported );
		Panel.SetClass( "core-ready", core is { CanActivate: true } );
		Panel.SetClass( "core-active", core is { IsActive: true } );
		_message.Text = Seat.StatusMessage ?? (actor.IsDoomed ? $"警告 · 泰坦已进入危急状态   [{Key( Seat.EjectAction )}] 自爆弹射" : actor.Health <= actor.MaxHealth * 0.25f ? "警告 · 机体受损严重" : "");
		var adsLabel = kit?.Kit switch
		{
			Titanfall2TitanKit.Chassis.Ion => "瞄准/分裂射击",
			Titanfall2TitanKit.Chassis.Northstar => "蓄力瞄准",
			Titanfall2TitanKit.Chassis.Scorch => "弹道瞄准",
			Titanfall2TitanKit.Chassis.Legion => "预热瞄准",
			Titanfall2TitanKit.Chassis.Ronin => "收束瞄准",
			_ => "瞄准"
		};
		_controls.Text = $"[{Key( "attack1" )}] 开火   [{Key( "attack2" )}] {adsLabel}   [{Key( "reload" )}] 装填   [{Key( Seat.MeleeAction )}] 近战   [{Key( Seat.CrouchAction )}] 下蹲   [{Key( Seat.SprintAction )}] 奔跑   [{Key( Seat.DashAction )}] 冲刺   [{Key( "use" )}] 离舱   [{Key( Seat.EjectAction )}] 自爆弹射   [{Key( "spawnmenu" )}] 菜单";
		UpdateCockpitSonarMarkers();
		UpdateToneWorldMarker( actor, kit );
	}

	bool _visibleTrackedTarget;

	void UpdateToneWorldMarker( Titanfall2Npc actor, Titanfall2TitanKit kit )
	{
		// Retail cl_tone_hud.gnut follows the marked entity, and hides it if neither visible nor sonar revealed.
		var target = kit?.TrackedTarget;
		var cam = Scene?.Camera;
		if ( Seat.IsEmbarking || kit is not { Kit: Titanfall2TitanKit.Chassis.Tone, TrackerMarks: > 0 }
			|| !target.IsValid() || !cam.IsValid() || _aimTarget == target )
		{
			_toneMarker.SetClass( "visible", false );
			return;
		}

		var screen = cam.PointToScreenNormal( target.GetBounds().Center + Vector3.Up * 42f, out var behind );
		if ( behind || screen.x is < 0.04f or > 0.96f || screen.y is < 0.04f or > 0.96f )
		{
			_toneMarker.SetClass( "visible", false );
			return;
		}
		var visible = _visibleTrackedTarget && !_retailCrosshair.IsDrawingTracker( target );
		_toneMarker.SetClass( "visible", visible );
		if ( !visible ) return;
		_toneMarker.Style.Left = Length.Percent( screen.x * 100f );
		_toneMarker.Style.Top = Length.Percent( screen.y * 100f );
		for ( var i = 0; i < _toneWorldPips.Count; i++ )
		{
			_toneWorldPips[i].SetClass( "filled", i < kit.TrackerMarks );
			_toneWorldPips[i].SetClass( "locked", kit.HasTrackerLock );
		}
	}

	void UpdateCockpitSonarMarkers()
	{
		var cam = Scene?.Camera;
		var registry = Scene?.GetSystem<Titanfall2SonarRegistry>();
		if ( !cam.IsValid() || registry is null )
		{
			foreach ( var m in _sonarMarkers ) m?.SetClass( "visible", false );
			return;
		}
		registry.FillActiveTargets( _sonarTargets );
		var used = 0;
		for ( var i = 0; i < _sonarTargets.Count && used < _sonarMarkers.Count; i++ )
		{
			var target = _sonarTargets[i];
			if ( !target.IsValid() ) continue;
			var screen = cam.PointToScreenNormal( target.GetBounds().Center, out var isBehind );
			if ( isBehind || screen.x < 0.02f || screen.x > 0.98f || screen.y < 0.02f || screen.y > 0.98f ) continue;
			var marker = _sonarMarkers[used++];
			marker.SetClass( "visible", true );
			marker.Style.Left = Length.Percent( screen.x * 100f );
			marker.Style.Top = Length.Percent( screen.y * 100f );
		}
		for ( var i = used; i < _sonarMarkers.Count; i++ )
			_sonarMarkers[i].SetClass( "visible", false );
	}

	void UpdateReticleFeedback( Titanfall2Npc actor, Titanfall2TitanKit kit, Titanfall2TitanCore core, Titanfall2TitanReticleProfile profile )
	{
		UpdatePrimaryReticle( actor, kit, core, profile );

		if ( _lastHitSerial >= 0 && actor.HitMarkerSerial != _lastHitSerial )
		{
			_hitKill = actor.HitMarkerKill;
			_hitFlash = _hitKill ? 0.3f : 0.20f;
		}
		_lastHitSerial = actor.HitMarkerSerial;


		if ( _hitmarker.IsValid() )
		{
			_hitmarker.Style.Opacity = Math.Clamp( _hitFlash / (_hitKill ? 0.16f : 0.10f), 0f, 0.95f );
			_hitmarker.SetClass( "kill", _hitFlash > 0 && _hitKill );
		}

		var isTone = kit is { Kit: Titanfall2TitanKit.Chassis.Tone };
		if ( _toneLocks.IsValid() )
		{
			var aimingAtTracked = isTone && _aimTarget.IsValid() && _aimTarget == kit.TrackedTarget;
			var nativeLocks = aimingAtTracked && kit.TrackerMarks > 0 && !_retailCrosshair.IsDrawingTracker( kit.TrackedTarget );
			_toneLocks.Style.Display = nativeLocks ? DisplayMode.Flex : DisplayMode.None;
			if ( nativeLocks )
			{
				for ( var i = 0; i < _tonePips.Count; i++ )
				{
					_tonePips[i].SetClass( "filled", i < kit.TrackerMarks );
					_tonePips[i].SetClass( "locked", kit.HasTrackerLock );
				}
			}
		}

		var isIon = kit is { Kit: Titanfall2TitanKit.Chassis.Ion };
		if ( _ionBar.IsValid() )
		{
			var nativeMeter = isIon && !_retailCrosshair.IsDrawing( "ion_energy_bar" ) && !_retailCrosshair.IsDrawing( "ion_energy_bar_fd" );
			_ionBar.Style.Display = nativeMeter ? DisplayMode.Flex : DisplayMode.None;
			if ( nativeMeter )
			{
				Fill( _ionFill, (float)kit.SharedEnergy / MathF.Max( 1, kit.SharedEnergyMaximum ) );
				_ionBar.SetClass( "low", kit.SharedEnergy < 250 );
				_ionBar.SetClass( "ads", kit.IonZoomFraction > 0.5f );
			}
		}

		var isNorthstar = kit is { Kit: Titanfall2TitanKit.Chassis.Northstar };
		if ( _northstarCharge.IsValid() )
		{
			var showCharge = isNorthstar && !_retailCrosshair.IsDrawing( "crosshair_titan_sniper" )
				&& (kit.PrimaryZoomFraction > 0.1f || kit.NorthstarChargeFraction > 0.01f);
			_northstarCharge.Style.Display = showCharge ? DisplayMode.Flex : DisplayMode.None;
			if ( showCharge )
			{
				var level = kit.NorthstarChargeLevel;
				_northstarCharge.SetClass( "full", level >= Titanfall2TitanPrimaryAdsRules.NorthstarMaxChargeLevel );
				for ( var i = 0; i < _northstarPips.Count; i++ )
					_northstarPips[i].SetClass( "filled", i < level );
			}
		}

		var isLegion = kit is { Kit: Titanfall2TitanKit.Chassis.Legion };
		if ( _legionSpinBar.IsValid() )
		{
			var showSpin = isLegion && kit.LegionSpinFraction > 0.01f;
			_legionSpinBar.Style.Display = showSpin ? DisplayMode.Flex : DisplayMode.None;
			if ( showSpin )
			{
				Fill( _legionSpinFill, kit.LegionSpinFraction );
				_legionSpinBar.SetClass( "ready", kit.LegionSpinReady );
			}
		}
	}

	void SetAbility( int index, string action, string name, float remaining, float recharge, string extra = null, bool canUse = true )
	{
		if ( _abilities.Count <= index ) return;
		var card = _abilities[index];
		card.Key.Text = Key( action );
		card.Name.Text = name;
		card.State.Text = extra is null ? Remaining( remaining ) : remaining > 0 ? $"{extra} · {Remaining( remaining )}" : extra;
		if ( !canUse && remaining <= 0 ) card.State.Text = string.IsNullOrEmpty( extra ) ? "未就绪" : $"{extra} · 未就绪";
		card.Panel.SetClass( "ready", remaining <= 0 && canUse );
		Fill( card.Fill, 1 - remaining / MathF.Max( 0.1f, recharge ) );
	}

	void UpdateTarget( Titanfall2Npc actor, Titanfall2TitanKit kit, float hostileRange )
	{
		if ( _targetCheck <= 0 )
		{
			_targetCheck = 0.1f;
			var aim = Seat.LocalPilot.EyeTransform.ForwardRay;
			var hit = Titanfall2CollisionQueries.Run( Scene.Trace.Ray( aim, MathF.Max( 6000f, hostileRange ) ).UseHitboxes()
				.IgnoreGameObjectHierarchy( actor.GameObject ).IgnoreGameObjectHierarchy( Seat.LocalPilot.GameObject )
				.WithoutTags( "trigger", "projectile" ), Titanfall2TraceMask.Shot );
			_aimTarget = hit.GameObject?.GetComponentInParent<Titanfall2Npc>()?.GameObject;
			_aimDistance = aim.Position.Distance( hit.EndPosition );
		}
		var target = _aimTarget.IsValid() ? _aimTarget.GetComponent<Titanfall2Npc>() : null;
		var hostile = target is { IsValid: true, Dead: false } && actor.IsHostileToFaction( target.Faction );
		var inHostileRange = Titanfall2TitanReticleRules.ShowHostileColor( hostile, _aimDistance, hostileRange );
		_reticle.SetClass( "hostile", inHostileRange );
		var ally = target is { IsValid: true, Dead: false } && !hostile && !Titanfall2Npc.IsNeutralFaction( target.Faction );
		_reticleTeam = inHostileRange ? Titanfall2RuiCrosshair.Enemy : ally ? Titanfall2RuiCrosshair.Ally : Titanfall2RuiCrosshair.Neutral;
		_target.Text = target is { IsValid: true, Dead: false } ? $"{(hostile ? "敌方" : "友方")} // {target.DisplayName}"
			+ (kit?.TrackedTarget == target.GameObject ? $"  [{kit.TrackerMarks}/3]" : "") : "";
	}

	static string WeaponName( Titanfall2TitanReticleShape shape ) => shape switch
	{
		Titanfall2TitanReticleShape.Xo16 => "XO-16 · 链炮",
		Titanfall2TitanReticleShape.Predator => "掠食者 · 加农炮",
		Titanfall2TitanReticleShape.Splitter => "分裂枪",
		Titanfall2TitanReticleShape.Leadwall => "浪人 · 铅墙",
		Titanfall2TitanReticleShape.Railgun => "等离子轨道炮",
		Titanfall2TitanReticleShape.Tracker => "40mm 追踪炮",
		Titanfall2TitanReticleShape.Thermite => "T-203 · 铝热炮",
		_ => "泰坦武装"
	};
	static string AbilityName( string name ) => name switch
	{
		"Rocket Salvo" => "火箭齐射", "Laser Shot" => "激光肩炮", "Power Shot" => "强力射击", "Tracker Rockets" => "追踪火箭",
		"Firewall" => "火墙", "Cluster Missile" => "集束导弹", "Arc Wave" => "电弧波", "Vortex Guard" => "涡旋护盾",
		"Gun Shield" => "枪盾", "Particle Guard" => "粒子护盾", "Thermal Shield" => "热能护盾", "Electric Smoke" => "电子烟幕",
		"Sword Block" => "剑格挡", "Tether Trap" => "绊索陷阱", "Energy Siphon" => "能量虹吸",
		"Rearm" => "重备武装", "Laser Tripwire" => "激光绊雷", "Close-Range" => "近距模式", "Long-Range" => "远距模式",
		"Sonar Lock" => "声呐脉冲", "Incendiary Trap" => "燃烧罐", "VTOL Hover" => "垂直悬停", "Phase Dash" => "相位冲刺",
		"Broad Sword" => "宽刃剑", "Titan Melee" => "泰坦近战",
		"Upgrade Core" => "升级核心", "Laser Core" => "激光核心",
		"Smart Core" => "智能核心", "Sword Core" => "剑核心", "Salvo Core" => "齐射核心", "Flame Core" => "火焰核心", "Flight Core" => "飞行核心", _ => name
	};
}
