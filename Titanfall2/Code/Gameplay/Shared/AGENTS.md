# Code/Gameplay/Shared/ — Cross-Domain Gameplay Foundations

Shared combat mechanics, audio emitters/aliases, animation players, and prewarm helpers reused across `Pilot/`, `Weapons/` (including `Weapons/Projectiles/`), `Npc/`, and `Titans/`.

## Subfolders & Key Files
- `Combat/`:
  - `HostDamage.cs` — Verified host-side damage attribution (`Titanfall2HostDamage.ShootBullet`, `Observe`, `Consume`) distinguishing Pilot vs Titan armor damage.
  - `CombatEffects.cs` — Retail impact-table material classification, native spark/smoke/flash particles, bounded decal spawning (max 128 decals, 64 impact bursts).
  - `EmpStatus.cs` — Retail Arc Grenade / EMP status (`50%` move slow, `35%` turn slow via `ShortestAngleDelta`, view jitter, fullscreen scanline/vignette HUD, audio, cleansed by Phase Shift).
  - `PhaseDimension.cs` — Shared Phase Shift / Ronin Phase Dash dimension isolation and safe exit overlap resolution.
  - `GroundWave.cs` — Advancing floor-following waves (Scorch Firewall & Ronin Arc Wave) that stop at walls/ledges.
  - `NpcActionRunner.cs` — `Titanfall2NpcActionRunner`: unified host action clock resolving MDL53 event timing (`AnimationEvent` / `ActivityEndFallback` / `TimingFallback`), at-most-once commit callbacks, and silent cancellation shared by `Npc.Melee`, `Npc.Ordnance`, and `TitanKit.Ai`.
  - `SceneRegistry.cs` — `Titanfall2SceneRegistry<T>`: per-scene `ConditionalWeakTable`-backed O(1) active-component index (`OnEnabled`/`OnDisabled`/`OnDestroy`) replacing hot `Scene.GetAllComponents<T>()` loops (`Titanfall2TitanKit`, `Titanfall2ParticleWall`, `Titanfall2Npc`, `Titanfall2Projectile`).
- `Audio/`:
  - `ImpactAudioAliasCatalog.cs` — Data-driven impact sound lookup (`audio_aliases.json` overlay).
  - `SoundEventEmitter.cs`, `DelayedWeaponSound.cs`, `OrdnanceSounds.cs`.
- `Animation/`:
  - `PilotAnimationPlayer.cs` — 1P weapon/arms sequence player (supports `idle_weight` scaling to suppress hipfire sway in ADS).
  - `ActorAnimationPlayer.cs` / `ActorAnimationPlayer.Events.cs` / `ActorAnimationPlayer.Grunt.cs` — 3P NPC/Titan layered locomotion + aim-grid + fire/reload/flinch sequence player and multi-channel presentation event pump (`_body`, `_reload`, `_action`, `_actionAdditive`).
  - `PresentationEventSink.cs` — `Titanfall2PresentationEventSink`: reusable client presentation executor for decoded MDL53 events (stoppable audio, `AE_CL_PLAYSOUND_FOR_TYPE`, bounded attachment-bound PCF particles + CP followers, clip bodygroup).
- `Prewarm/`:
  - `WeaponParticleCatalog.cs` — Maps named weapon/NPC PCF systems (e.g., `P_sup_spectre_death`, `P_plasma_proj_MD_DLight`) to `.pcf` files.
  - `WeaponPrewarm.cs`, `WeaponPrewarm.Resources.cs`, `WeaponFont.cs`.
  - `AnimationResourceCache.cs` — Mount-scoped immutable interaction Model/Skeleton/Clip cache. Prewarm and playback share successes and failures; reset with the mount. Never retain scene objects or share mutable playback Graph instances.

## Invariants & Pitfalls
- **No upward dependency bloat**: Keep `Shared/` utilities decoupled from specific prefab loaders or UI layouts where possible.
- **AG2 state budget**: A state machine has at most 64 states; the actor selector uses two slots per clip. Keep upper-body Titan actions out of the body selector on rigs where the action overlay already owns them.
- **Actor graph lifetime**: AG2 ticks only while its renderer is bound to that graph and `UseAnimGraph` is enabled. A native sequence takeover retains the graph; resume clears residual overlay weights before normal composition. Only the actor player disposes its graph.
- **Actor presentation events**: `ActorAnimationPlayer.Events.cs` drives 3P foot contacts, `AE_CL_PLAYSOUND*`, and reload `AE_WPN_CLIPBODYGROUP_HIDE/SHOW` per active channel (`_body`, `_reload`, `_action`, `_actionAdditive`) with independent cycle cursors; regular firing (`_upper` / `FireRole`) stays synchronized to host `Fire()`/`PlayShotSound`, and `MortarAttackRole` / `IsTitanActionRole` keep their dedicated owners. Always restore hidden reload clip bodygroups when reload ends, cancels, or the player disposes.
- **Grunt graph depth**: `ActorAnimationPlayer.Grunt.cs` samples verified locomotion grids at a shared normalized phase. Its movement/turn event registrations retain the verified Grunt contact filter; seeks and ownership changes must not replay events. `GruntRig.cs` composes R-201 grip and static foot support after weapon overlays. Never run those corrections on foreign graphs or make phase events advance gameplay.
- **Bounded scene FX**: Maintain strict caps on decals (`<= 128`) and impact bursts (`<= 64`) in `CombatEffects.cs`.
- **EMP self-hit**: Arc Grenade splash applies `EmpStatus` to self as well as hostile players/NPCs, and must cleanse cleanly on Phase Shift or death.
