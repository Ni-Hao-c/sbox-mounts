using Chassis = Titanfall2TitanKit.Chassis;

internal readonly record struct Titanfall2CockpitAimFrame( Titanfall2Npc Actor, Titanfall2TitanKit Kit, Titanfall2TitanCore Core,
	CameraComponent Camera, GameObject AimTarget, Color Team, float Zoom, bool Sprinting, bool Firing, bool Active );

internal static class Titanfall2CockpitAimBindings
{
	static readonly Color Neutral = Linear( Titanfall2RuiCrosshair.Neutral );
	static readonly Color Ally = Linear( Titanfall2RuiCrosshair.Ally );
	static readonly Color Enemy = Linear( Titanfall2RuiCrosshair.Enemy );

	internal static bool TryBind( Titanfall2RuiState state, Titanfall2TitanCrosshairEntry entry, in Titanfall2CockpitAimLayer layer,
		in Titanfall2CockpitAimFrame frame, out string reason )
	{
		reason = null;
		if ( entry is null ) return BindOverlay( state, layer, frame, out reason );

		foreach ( var (name, source) in entry.Args )
		{
			// Shared KV defaults can include arguments that this particular program never declares.
			if ( !state.Asset.Args.TryGetValue( name, out var arg ) ) continue;
			if ( source == "crosshair_team_color" )
			{
				var color = frame.Team == Titanfall2RuiCrosshair.Enemy ? Enemy : frame.Team == Titanfall2RuiCrosshair.Ally ? Ally : Neutral;
				state.F( arg.Offset, color.r, color.g, color.b );
				continue;
			}

			float value;
			switch ( source )
			{
				case "weapon_spread":
					var cone = layer.Owner == Titanfall2AimOwner.Primary ? frame.Actor.FiringSpread( piloted: true, frame.Zoom ) : 0f;
					value = Titanfall2RuiCrosshair.AdjustedSpread( cone + entry.BaseSpread, frame.Camera ); break;
				case "player_zoomFrac": value = frame.Zoom; break;
				case "player_is_sprinting": value = frame.Sprinting ? 1 : 0; break;
				case "weapon_is_reloading": value = layer.Owner == Titanfall2AimOwner.Primary && frame.Actor.Reloading ? 1 : 0; break;
				case "weapon_is_firing": value = Firing( layer, frame ) ? 1 : 0; break;
				case "weapon_is_active": value = frame.Active ? 1 : 0; break;
				case "weapon_ammo": value = frame.Actor.Rounds; break;
				case "player_chargeFrac": value = Charge( layer, frame ); break;
				case "shared_energy_frac": value = frame.Kit is { SharedEnergyMaximum: > 0 } energyKit
					? (float)energyKit.SharedEnergy / energyKit.SharedEnergyMaximum : 0f; break;
				case "progress_ready_to_fire_frac": value = Ready( layer, frame ); break;
				// Titan aim stays centered. A running Titan core is not the Pilot Amped Weapons modifier.
				case "weapon_is_amped": case "crosshair_movement_x": case "crosshair_movement_y": value = 0f; break;
				default: reason = $"{entry.Ui}: unsupported binding {name}={source}"; return false;
			}
			state.Arg( name, value );
		}
		return true;
	}

	static bool Firing( in Titanfall2CockpitAimLayer layer, in Titanfall2CockpitAimFrame frame ) => layer.Owner switch
	{
		Titanfall2AimOwner.Primary => frame.Firing,
		Titanfall2AimOwner.Core => frame.Core is { IsActive: true, HudCoreFiring: true },
		Titanfall2AimOwner.Ability => frame.Kit is { FiringAimVolley: true }
			|| frame.Actor.Seat?.CockpitView is { PresentedAimBurst: not Titanfall2TitanOffhandKind.None },
		_ => false
	};

	static float Charge( in Titanfall2CockpitAimLayer layer, in Titanfall2CockpitAimFrame frame )
	{
		var kit = frame.Kit;
		if ( layer.Owner == Titanfall2AimOwner.Primary )
			return kit is { Kit: Chassis.Northstar } ? kit.NorthstarChargeFraction : 0f;
		return layer.Script switch
		{
			"mp_titanability_rearm" => RearmProgress( kit.RearmVisualElapsed, frame.Core is { UpgradeLevel: >= 2 }, charging: true ),
			"mp_titanweapon_heat_shield" => 1f - kit.ThermalShieldMeter,
			"mp_titanweapon_vortex_shield" or "mp_titanweapon_vortex_shield_ion" => 1f - (float)kit.SharedEnergy / kit.SharedEnergyMaximum,
			_ => kit?.ChargeFraction ?? 0f
		};
	}

	static float Ready( in Titanfall2CockpitAimLayer layer, in Titanfall2CockpitAimFrame frame ) => layer.Script == "mp_titanability_rearm"
		? RearmProgress( frame.Kit.RearmVisualElapsed, frame.Core is { UpgradeLevel: >= 2 }, charging: false )
		: frame.Actor.CockpitReadyFraction;

	internal static float RearmProgress( float elapsed, bool rapid, bool charging )
	{
		var durationScale = rapid ? 0.7f : 1f;
		var draw = Titanfall2RearmPresentation.DrawSeconds * durationScale;
		var charge = Titanfall2RearmPresentation.ChargeSeconds * durationScale;
		return Math.Clamp( charging ? (elapsed - draw) / charge : elapsed / draw, 0f, 1f );
	}

	static bool BindOverlay( Titanfall2RuiState state, in Titanfall2CockpitAimLayer layer, in Titanfall2CockpitAimFrame frame, out string reason )
	{
		reason = null;
		switch ( state.Asset.Name )
		{
			case "ion_energy_bar": case "ion_energy_bar_fd":
				if ( !state.Asset.Args.ContainsKey( "energyMax" ) || !state.Asset.Args.ContainsKey( "energy" ) )
				{
					reason = "Missing shared energy arguments";
					return false;
				}
				var kit = frame.Kit;
				state.Arg( "energy", kit.SharedEnergy );
				state.Arg( "energyMax", kit.SharedEnergyMaximum );
				if ( kit.HudEnergyNeededAt >= 0 )
				{
					state.Arg( "energyNeededRatio", (float)kit.HudEnergyNeeded / kit.SharedEnergyMaximum );
					state.Arg( "energyNeededFlashStartTime", LocalTime( state, kit.HudEnergyNeededAt ) );
				}
				if ( frame.Actor.LastCriticalHitAt >= 0 ) state.Arg( "criticalHitFlashStartTime", LocalTime( state, frame.Actor.LastCriticalHitAt ) );
				return true;
			case "smart_core":
				if ( !state.Asset.Args.TryGetValue( "remainingTime", out var timer ) || !state.Asset.Args.TryGetValue( "killCountText", out var kills ) )
				{
					reason = "Missing Smart Core timer or kill-counter text argument";
					return false;
				}
				var core = frame.Core;
				state.Arg( "smartCoreStatus", core.IsActive ? 1 : 0 );
				state.Arg( "isLocked", core.SmartCoreLocked ? 1 : 0 );
				state.Arg( "zoomFrac", frame.Zoom );
				state.Arg( "hasCloseRangeAmmo", frame.Kit.LegionLongRangeMode ? 0 : 1 );
				state.Text( timer.Offset, CoreTimer( core.ActiveRemaining ) );
				state.Text( kills.Offset, $"X {core.SmartCoreKills}" );
				return true;
			case "tone_tracker_hud":
				if ( !state.Asset.Args.TryGetValue( "pos", out var pos ) || !state.Asset.Args.TryGetValue( "offset", out var offset ) )
				{
					reason = "Missing tracked position or offset argument";
					return false;
				}
				BindTone( state, layer, frame, pos.Offset, offset.Offset );
				return true;
			default: reason = $"{state.Asset.Name}: no scripted cockpit bindings"; return false;
		}
	}

	static void BindTone( Titanfall2RuiState state, in Titanfall2CockpitAimLayer layer, in Titanfall2CockpitAimFrame frame, int posSlot, int offsetSlot )
	{
		var target = layer.Target;
		var pos = target.WorldPosition;
		var reaper = target.GetComponent<Titanfall2Npc>()?.ModelPath?.Contains( "super_spectre", StringComparison.OrdinalIgnoreCase ) == true;
		var offset = target.GetBounds().Center - pos + Vector3.Up * (reaper ? 0f : 42f);
		var screen = frame.Camera.PointToScreenNormal( pos + offset, out var behind );
		state.ProjectedPosition = ProjectToCanvas( screen, frame.Camera.ScreenRect.Size, state.Asset.Size );
		state.ViewOrigin = frame.Camera.WorldPosition;
		var offenseAction = frame.Actor.Seat?.OffenseAction;
		state.OffhandLabel = string.IsNullOrWhiteSpace( offenseAction )
			? ""
			: Titanfall2TitanCockpitHud.FormatRuiKeyLabel( Input.GetButtonOrigin( offenseAction ) );
		state.F( posSlot, pos.x, pos.y, pos.z );
		state.F( offsetSlot, offset.x, offset.y, offset.z );
		state.Arg( "count", layer.Marks );
		state.Arg( "startTime", LocalTime( state, layer.StartTime ) );
		state.Arg( "isVisible", behind ? 0 : 1 );
	}

	internal static Vector2 ProjectToCanvas( Vector2 screen, Vector2 viewport, Vector2 canvas ) =>
		viewport.y <= 0f || canvas.x <= 0f
			? screen
			: new( 0.5f + (screen.x - 0.5f) * viewport.x * canvas.y / (viewport.y * canvas.x), screen.y );

	internal static string CoreTimer( float seconds )
	{
		var elapsed = (int)(seconds * 100f);
		return $"{elapsed / 6000:00}:{elapsed / 100 % 60:00}:{elapsed % 100:00}";
	}

	static float LocalTime( Titanfall2RuiState state, double gameTime ) => state.Time - (float)(Time.NowDouble - gameTime);

	static Color Linear( Color color )
	{
		static float Decode( float value ) => value <= 0.04045f ? value / 12.92f : MathF.Pow( (value + 0.055f) / 1.055f, 2.4f );
		return new( Decode( color.r ), Decode( color.g ), Decode( color.b ) );
	}
}
