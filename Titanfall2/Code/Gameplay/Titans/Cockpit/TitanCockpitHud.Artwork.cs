using Sandbox.UI;

public sealed partial class Titanfall2TitanCockpitHud
{
	bool _artLegionLongRange;

	void UpdateRetailArtwork( Titanfall2Npc actor, Titanfall2TitanKit kit, Titanfall2TitanReticleShape weaponShape )
	{
		var chassis = kit?.Kit ?? Titanfall2TitanKit.Chassis.None;
		var legionLongRange = chassis == Titanfall2TitanKit.Chassis.Legion && kit?.LegionLongRangeMode == true;
		if ( _artKit != chassis )
		{
			_artKit = chassis;
			_artLegionLongRange = legionLongRange;
			var id = chassis == Titanfall2TitanKit.Chassis.Monarch ? "vanguard" : chassis.ToString().ToLowerInvariant();
			_ = SetRetailImageAsync( _chassisArt, $"r2_ui/menus/loadout_icons/titans/{id}_icon" );
			_ = SetRetailImageAsync( _abilityArt[DefenseSlot], DefenseArt( chassis ) );
			_ = SetRetailImageAsync( _abilityArt[UtilitySlot], UtilityArt( chassis ) );
			_ = SetRetailImageAsync( _abilityArt[OffenseSlot], legionLongRange ? "rui/titan_loadout/ordnance/concussive_shot_long" : OffenseArt( chassis ) );
			_ = SetRetailImageAsync( _abilityArt[SmokeSlot], "rui/titan_loadout/tactical/titan_tactical_electric_smoke" );
			_ = SetRetailImageAsync( _coreArt, CoreArt( chassis ) );
			_ = SetRetailImageAsync( _damageArt, "vgui/hud/damage/damage_overlay_orangebloom_col" );
			const string cockpit = "models/titans_r2/titan_cockpit/titan_cockpit_rui_";
			_ = SetRetailImageAsync( _dashArt, cockpit + "dash_bar" );
		}
		else if ( chassis == Titanfall2TitanKit.Chassis.Legion && _artLegionLongRange != legionLongRange )
		{
			_artLegionLongRange = legionLongRange;
			_ = SetRetailImageAsync( _abilityArt[OffenseSlot], legionLongRange ? "rui/titan_loadout/ordnance/concussive_shot_long" : OffenseArt( chassis ) );
		}
		var healthSegments = actor.MaxHealth <= 7500 ? 3 : actor.MaxHealth <= 10000 ? 4 : 5;
		if ( _artHealthSegments != healthSegments )
		{
			_artHealthSegments = healthSegments;
			_healthSegments.DeleteChildren( true );
			for ( var segment = 1; segment < healthSegments; segment++ )
			{
				var divider = _healthSegments.AddChild<Panel>( "hull-divider" );
				divider.Style.Left = Length.Percent( 100f * segment / healthSegments );
			}
			const string cockpit = "models/titans_r2/titan_cockpit/titan_cockpit_rui_";
			var suffix = healthSegments == 5 ? "" : $"_{healthSegments}";
			_ = SetRetailImageAsync( _hullBackground, cockpit + "health_bar" + suffix + "_bg" );
			_ = SetRetailImageAsync( _hullArt, cockpit + "health_bar" + suffix );
			_ = SetRetailImageAsync( _shieldArt, cockpit + "shield_bar" + suffix );
		}
		if ( _artWeapon != actor.GunModelPath || _artWeaponShape != weaponShape )
		{
			_artWeapon = actor.GunModelPath;
			_artWeaponShape = weaponShape;
			_ = SetRetailImageAsync( _weaponArt, WeaponArt( weaponShape, _artWeapon ) );
		}
		if ( actor.Health < _lastHealth ) _damageFlash = 0.45f;
		_lastHealth = actor.Health;
		_damageArt.Style.Opacity = _damageFlash > 0 ? Math.Clamp( _damageFlash / 0.45f, 0, 0.65f )
			: actor.IsDoomed || actor.Health < actor.MaxHealth * 0.25f ? 0.2f : 0;

		// Shield-only hits never get a hull-damage flash. Distinguish a full break from chip damage.
		if ( actor.Shield < _lastShield && !Seat.IsEmbarking )
		{
			_shieldBroken = actor.Shield <= 0f;
			_shieldFlash = _shieldBroken ? 0.48f : 0.2f;
		}
		_lastShield = actor.Shield;
		_shieldImpact.SetClass( "broken", _shieldBroken && _shieldFlash > 0f );
		_shieldImpact.Style.Opacity = Math.Clamp( _shieldFlash / (_shieldBroken ? 0.48f : 0.2f), 0f, 1f );
	}

	// These are the retail textures already indexed by the mount, not copied UI assets.
	// The original RUI VM is engine-specific; native panels bind the same artwork to our live state.
	async Task SetRetailImageAsync( Image panel, string path )
	{
		if ( !panel.IsValid() ) return;
		var ident = Seat?.Actor?.MountIdent ?? "titanfall2";
		var uri = string.IsNullOrWhiteSpace( path ) ? null : $"mount://{ident}/{path}.vtex";
		_requestedArt[panel] = uri;
		panel.Style.Display = DisplayMode.None;
		if ( uri is null || Sandbox.Mounting.Directory.Get( ident )?.GetByPath( uri ) is null ) return;
		try
		{
			var texture = await Texture.LoadAsync( uri );
			if ( !panel.IsValid() || !_requestedArt.TryGetValue( panel, out var current ) || current != uri ) return;
			if ( !texture.IsValid() || texture == Texture.Invalid || texture == Texture.White ) return;
			if ( panel == _hullArt || panel == _shieldArt || panel == _dashArt )
			{
				// Retail cockpit artwork is shaded by the cockpit material. Use its
				// authored silhouette as a native mask, with the HUD's readable tint.
				panel.Style.MaskImage = texture;
				panel.Texture = Texture.White;
			}
			else panel.Texture = texture;
			panel.Style.Display = DisplayMode.Flex;
		}
		catch ( Exception e )
		{
			Titanfall2Log.Warning( $"Cannot load cockpit artwork '{uri}': {e.Message}" );
		}
	}

	static string OffenseArt( Titanfall2TitanKit.Chassis chassis ) => Titanfall2TitanChassisCatalog.Get( chassis ).OffenseArt;
	static string DefenseArt( Titanfall2TitanKit.Chassis chassis ) => Titanfall2TitanChassisCatalog.Get( chassis ).DefenseArt;
	static string UtilityArt( Titanfall2TitanKit.Chassis chassis ) => Titanfall2TitanChassisCatalog.Get( chassis ).UtilityArt;
	static string CoreArt( Titanfall2TitanKit.Chassis chassis ) => Titanfall2TitanChassisCatalog.Get( chassis ).CoreArt;
	static string WeaponArt( Titanfall2TitanReticleShape shape, string model ) => shape switch
	{
		Titanfall2TitanReticleShape.Xo16 => "r2_ui/menus/loadout_icons/titan_weapon/titan_weapon_xo16",
		Titanfall2TitanReticleShape.Predator => "r2_ui/menus/loadout_icons/titan_weapon/titan_weapon_predator",
		Titanfall2TitanReticleShape.Splitter => "r2_ui/menus/loadout_icons/titan_weapon/titan_weapon_particle_ac",
		Titanfall2TitanReticleShape.Leadwall => "r2_ui/menus/loadout_icons/titan_weapon/titan_weapon_leadwall",
		Titanfall2TitanReticleShape.Railgun => "r2_ui/menus/loadout_icons/titan_weapon/titan_weapon_railgun",
		Titanfall2TitanReticleShape.Tracker => "r2_ui/menus/loadout_icons/titan_weapon/titan_weapon_40mm",
		Titanfall2TitanReticleShape.Thermite => "r2_ui/menus/loadout_icons/titan_weapon/titan_weapon_thermite_cannon",
		_ when model?.Contains( "sword", StringComparison.OrdinalIgnoreCase ) == true => "r2_ui/menus/loadout_icons/titan_weapon/titan_weapon_sword",
		_ => null
	};
}
