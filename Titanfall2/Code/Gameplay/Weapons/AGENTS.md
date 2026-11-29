# Code/Gameplay/Weapons/ — Weapons, Abilities, Projectiles & UI

Implements all 37 Pilot hitscan/projectile/anti-Titan/ordnance weapons on `BaseCombatWeapon`, retail PC multiplayer `WeaponData` parsing, POV animation, and in-world gun ammo screens. It also owns Titan core execution and defenses, swept projectile flight, and Pilot tacticals.

## Subfolders & Key Files
- `Data/` — Retail `WeaponData` parsing (`WeaponData.cs`, `WeaponData.Mods.cs`, `WeaponData.Ui.cs`, `WeaponData.ViewKick.cs`), `WeaponScriptOverrides.cs` (overlay overrides such as `AttackPressesAds`, `RequireFullAdsToFire`, `FlightSound`, Arc Launcher 1P/3P fire sounds), `ReloadProfile.cs`, `WeaponModProfile.cs`, `WeaponPresentation.cs` (bodygroups, muzzle/tracer/shell metadata).
- `Mechanics/` — Pure rule structs + `Titanfall2Weapon` partial mechanics:
  - `PilotCombat.cs` / `PilotCombatRules.cs`: melee lunge and impact logic, offhand ordnance inventory/input lifecycle, and host release/detonation.
  - Firing & ballistics: `WeaponFiring.cs`, `WeaponDamage.cs`, `WeaponSpread.cs`, `WeaponViewKick.cs`, `Weapon.ViewKick.cs`, `Weapon.Reload.cs`, `Weapon.Mods.cs`, `Weapon.Ordnance.cs`, `WeaponOrdnance.cs`, `Weapon.Specials.cs`.
  - Specialized retail weapons (composed via `ITitanfall2WeaponMechanic` + thin `[Property]/[Sync]/[Rpc]` bridge in `Weapon.Mechanics.cs`): `Weapon.Charge.cs` (`Titanfall2WeaponChargeController`) / `WeaponCharge.cs` / `Weapon.ChargePresentation.cs`, `Weapon.Heat.cs` (`Titanfall2WeaponHeatController` + `Titanfall2HeatInventory`) / `WeaponHeat*.cs`, `Weapon.SpinUp.cs` (`Titanfall2WeaponSpinUpController`) / `WeaponSpinUp.cs`, `Weapon.SmartAmmo.cs` (`Titanfall2WeaponSmartAmmoController`) / `WeaponSmartAmmo.cs`, `Weapon.Ordnance.cs` (`Titanfall2WeaponOrdnanceController` + `Titanfall2OrdnanceInventory`) / `WeaponOrdnance.cs`.
- `Runtime/`:
  - `Weapon.cs` — `Titanfall2Weapon : BaseCombatWeapon` core component.
  - `PilotViewModel.cs` / `PilotViewModel.Motion.cs` — Bone-merged retail POV rig + pilot arms; `idle_weight = 1f - Zoom` fades hipfire idle sway on ADS. Per-weapon sway/bob comes from `Data/WeaponData.Sway.cs`; the separate parkour pose retains ADS suppression.
  - `WeaponAudio.cs`, `WeaponEffects.cs`, `Weapon.Prewarm.cs`.
  - `TitanArmament.cs` owns host weapon preset equip/swap (`entities/titanweapons/...`). `TitanFirstPersonRig.cs` provides the shared 1P `CAMERA_BASE` overlay rig host (bone-merged arms, sequence playback, camera-aligned placement) used by `TitanCockpitView.Offhand.cs`, `.Rearm.cs`, and `../../Titans/Cockpit/TitanCockpitView.ArcWave.cs`. `TitanCockpitView.Weapons.cs` owns the cockpit weapon, continuous ADS (`Titanfall2PilotAnimationPlayer`), animation events, post-camera 1P muzzle/shell/state-particle/tracer spawning, and bone-merged arms; `TitanOffhandCatalog.cs` / `TitanCockpitView.Offhand.cs` own the unified 1P offhand rig (Vortex, Thermal Shield, Sword Block, Laser/Flame/Salvo/Flight cores, shoulder pods, and Titan punch / Ronin sword melee); `.AdsPreview.cs` and `.Rearm.cs` own ADS trajectory preview and Monarch Rearm. The base cockpit shell/camera partial remains in `../../Titans/Cockpit/` relative to these `Runtime/` files.
  - `TitanPrimaryReload.cs` / `TitanCockpitView.WeaponReload.cs` use the host-selected reload duration and start time for POV animation, retail clip visibility, sounds and attached reload FX. For HUD progress, use `Titanfall2Npc.TitanReloadProgress` while `Reloading` is true.
- `Ui/`:
  - `WeaponAmmoDisplay.cs`, `WeaponAmmoDisplay.Panel.cs` — Diegetic world-panel gun screens (Double Take, Cold War `pulse_lmg_panel2`, Softball, EPG, L-STAR, etc.).
  - `WeaponUiLayoutCache.cs`, `Weapon.Hud.cs`, `WeaponScope.cs`.

- `Projectiles/` — Swept flight, plasma bolts, clusters and homing guidance; see [Projectiles/AGENTS.md](Projectiles/AGENTS.md).
- `Abilities/`:
  - `Kits/` — `TitanChassisProfile.cs` catalogs kit/dash/core parameters (`titans.chassis.json` overlay). `TitanKit*.cs` own kit execution, host ability eligibility, AI prepare/commit/recovery, dash/flight skills and skill presentations. `TitanIon.cs`, `TitanPrimaryAds.cs`, `TitanWeaponTracking.cs`, `TitanWeaponAbilityData.cs`, and `MortarWeaponData.cs` own shared energy, chassis-specific primary behavior, tracker locks, and retail ability/mortar weapon data.
  - `Cores/` — `TitanCore.cs`: Upgrade, Smart, Laser, Salvo, Flame, Flight and Sword cores; host damage credit and activation.
  - `Defense/` — `TitanDefense.cs` / `TitanDefense.Kit.cs` / `TitanDefense.Presentation.cs`: Vortex Shield, Gun Shield, Thermal Shield and Sword Block; `TitanDeployables.cs`: Particle Wall and Incendiary Gas Canisters; `TitanTether*.cs`: tether traps and constraints.
  - `Passives/` — `PilotHoverItem.cs`, `PilotHoverKit.cs`, `PilotHoverRules.cs`: separately picked-up Hover, its meter and motor; not a T-slot tactical. The Pilot movement adapter arbitrates it against parkour and zipline.
  - `Tacticals/`:
    - `PilotTactical.cs`, `PilotTacticalRules.cs` — Stim, Grapple, Phase Shift (cleanses EMP), Pulse Blade.
    - `PilotTacticalItem.cs` — Host-authoritative consumable pickup, one equipped kind at a time. Requires Jump Kit, rejects duplicate pickups without refilling, validates caller ownership/range/line of sight. No free cycle/select RPC; T (`spray`) activates, Mouse3 remains available to Sandbox. Empty slots do not intercept T. Picked-up kind persists with Jump Kit across respawn; unequip clears it.
    - `PilotTactical.Presentation.cs` — Mounted PCF graphs and Miles loops, cleaned up on replacement/disable/destroy. Grapple movement/rope and phase visibility remain engine adapters; see `docs/PILOT_TACTICAL_RESEARCH_2026-11-28.zh-CN.md` for evidence and limits.
    - `PilotTactical.ScreenEffects.cs` — Camera-local retail `P_heal` / Phase screen PCF and original 32³ Phase `.raw` LUT. Respect the local first-person camera controls and spectator `firstperson` exclusion, retain host grading/commands, remove only owned commands/tags, and never dispose mounted shared textures. Stim/Grapple have no separate authored LUT in the examined scripts.
    - `PulseBlade.cs` — Thrown sonar kunai.
    - `SonarRegistry.cs` — Scene-level sonar reveal registry.

## Invariants & Pitfalls
- **ADS-gated fire (`Archer` / `Arc Launcher`)**: `AttackPressesAds` (`attack_button_presses_ads`) + `RequireFullAdsToFire` require full ADS blend (`_adsBlend >= 0.98f`, host `zoom >= 0.95f`) before launching.
- **ADS sway suppression**: Keep `idle_weight = 1f - Zoom` in `PilotViewModel` / `PilotAnimationPlayer` so hipfire `idle_seq_autoplay` sway (e.g., CAR `2.92°`) does not shake sights during ADS.
- **Satchel**: The retail `ACT_VM_TOSS` is the equipped item's left-click throw; `ACT_VM_PRIMARYATTACK` is the right-click clacker. Use the same resolved model sequences for presentation and host cue timing. Keep release/detonation authority in the host weapon controller; client animation events are presentation only.
- **Authored motion**: Select the actual `ads_blend` fire cell instead of attenuating the whole skeleton. The 171 sway/bob fields use independent hip/zoomed defaults and preserve signed coefficients; repeated camera placement must not advance state twice. Evidence and acceptance limits: `docs/WEAPON_VIEW_MOTION_2026-11-27.zh-CN.md` at the mount root.
- **Standing crouch presentation**: Retail crouch and stand idle can share the same animation cells. Read the signed `viewmodelDuckOffset` from pilot settings, apply it in camera-up space before the viewmodel anchor inverse, and fade it out through ADS without adding angular cant. See `docs/PILOT_CROUCH_WEAPON_POSE_2026-11-28.zh-CN.md`.
- **`PanelComponent` SCSS path**: `WeaponAmmoDisplay.Panel.cs` is coupled to `Assets/gameplay/weapons/ui/weaponammodisplay.panel.cs.scss`. Do not move one without the other.
- **Diegetic UI layouts**: Retail screen regions live in `Code/Formats/Rpak/RpakWeaponUiLayout.cs`; verify `WeaponBugRegressionTests` and `WeaponHudTests` after touching any display renderer. Hemlok BF-R uses the retail text style’s independent 0.5 horizontal scale for glyphs, advances, and kerning; retain the authored 190 line height and MDL panel dimensions.
- **Crouch and slide actions**: Select per-model retail clips at deploy or reload start; keep the selected stance across segmented reloads. Sliding uses an authored hip grip and recoil cells where available. See `docs/PILOT_STANCE_ACTIONS_2026-11-28.zh-CN.md`.
- **Wall and airborne presentation**: `PilotViewModel.Movement.cs` uses the weapon's original one-handed ADS/fire/reload clips and authored additive jump/land ADS cells. Keep wall reload selection fixed until that reload finishes. Movement events have an independent serial/cycle cursor and additive graph layer; never restart a weapon action to play a jump or dispatch the same event through both cursors. Independent traversal hands temporarily suppress and restore the weapon renderers through `SetTraversalPresentation`.
- **Optic presentation**: Physical RUI art loads `rui_full/` atlas resources so cropped sprites retain their original transparent margins. Convert retail linear colors at the Painter boundary. `WorldPanel` defaults to 2x CSS scale; convert canvas CSS lengths with `ScaleFromScreen` while leaving Painter coordinates in authored pixels. Root sizing/clipping is also set in code so a missing SCSS cannot collapse the panel. See `docs/WEAPON_OPTIC_RENDERING_2026-11-28.zh-CN.md`.

## Titan ability invariants
- Manual Monarch Rearm uses the host clock in `Abilities/Kits/TitanKit.Rearm.cs`: draw plus 0.5 s charge commits once at pod retract, refreshing offhands and dash without touching primary ammo, reload or the shot timer. No-benefit requests and invalid or changed occupants cannot spend a pending Rearm. The AI director calls the same commit after its own prepare phase; never start a second clock.
- `Abilities/Kits/TitanKit.RearmPresentation.cs` and `Runtime/TitanCockpitView.Rearm.cs` consume the host/AI timeline (`mt_rearm_out / charge / in`). Never use the pod's firing clip. Visual events do not refresh resources. Keep local/observer sound mixes exclusive, and release owned effects on stop, owner change, death, or disable.
- `Titanfall2TitanAbilityData.MountedProjectile` converts raw retail model paths into mounted resources. Never pass bare `models/*.mdl` paths to `Model.Load`.

## Verification
```powershell
dotnet test Titanfall2/Tests/Titanfall2.Tests.csproj -c Release "-p:SboxEngineRoot=$env:FACEPUNCH_ENGINE" --no-restore --filter "FullyQualifiedName~Weapon|FullyQualifiedName~PilotViewModelTests|FullyQualifiedName~TitanCoreTests|FullyQualifiedName~TitanTetherTests|FullyQualifiedName~PilotTactical"
```

For tactical changes also run `PilotTacticalResourceTests` with `TF2_GAMEPLAY_TEST_GAME` set to the retail install. Native suites `--pilot-tactical` and `--pilot-tactical-hud` cover pickup/T input/lifecycle and actual mounted icon rendering independently of the broader `--pilot-parkour` Titan fixtures. HUD vitals in the latter fixture are simulated; do not report this as live host HUD acceptance.

For tactical sound/screen/timing changes, also run `--pilot-tactical-presentation`: actual native audio handles and authored event delays, fixed-camera screen pixels, Phase LUT ownership, view switches, and elapsed-time boundaries. Fixture input must run within the scene's `Time.Scope`; newly created colliders need a scene tick before tracing. Run `ParticleColorChannelTests` when changing PCF RGB/alpha conversion.
