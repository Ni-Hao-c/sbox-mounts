# Code/Gameplay/ — Modular Gameplay Layer

Implements all Titanfall 2 runtime gameplay systems on top of s&box `BaseCombatWeapon`, `BaseCombatNpc`, `PlayerController`, and `MoveMode`.

## Layer Boundary
- **Depends on**: `Code/`, `Content/`, `Formats/`, `Collision/`, `Resource/`, `Components/`.
- **Must not leak downward**: Lower layers (`Formats`, `Content`, `Collision`, `Rendering`, `Resource`, `Components`) must never depend on `Gameplay/`.
- **Global namespace preserved**: Public gameplay `Component` classes stay in the global namespace to preserve `.scene` / `.prefab` serialization compatibility.

## Cross-Domain Rules
- **Host authority**: Damage, ammo, health/shield, projectile flights, NPC AI, Titan states, and EMP/Phase status mutate on host (`Networking.IsHost && !IsProxy`) and replicate via `[Sync(SyncFlags.FromHost)]` or `[Rpc.Host]`.
- **Collision masks**: Use `Titanfall2CollisionQueries.Run(...)` with retail `Titanfall2TraceMask` constants rather than raw `Scene.Trace`.
- **Data-driven JSON overlays**: Catalogs support optional overrides from `scripts/titanfall2_sbox/*.json` (mod/VPK) or `FileSystem.Data/titanfall2/data/*.json` via `Titanfall2RetailScriptReader.TryReadJsonOverlay<T>`.
- **Pure rule extraction**: Keep math/state-machine rules in stateless `*Rules.cs` / `*Data.cs` types so `Tests/` can cover them without instantiating a full s&box `Scene`.

## Domain Map
| Subfolder | Scope | Guide |
| --- | --- | --- |
| `Catalog/` | Prefab registration, retail script reader, JSON overlays, prefab loaders | [Catalog/AGENTS.md](Catalog/AGENTS.md) |
| `Entity/` | Placeable scene gameplay entities and objectives (`Titanfall2Harvester`) | [Entity/AGENTS.md](Entity/AGENTS.md) |
| `Pilot/` | Jump Kit parkour (wallrun/wallhang/3P poses), combat, input interception | [Pilot/AGENTS.md](Pilot/AGENTS.md) |
| `Weapons/` | Primary weapons, armament presets, ability kits, cores and defenses, projectile flight, Pilot tacticals and passives, weapon presentation | [Weapons/AGENTS.md](Weapons/AGENTS.md) |
| `Npc/` | `Titanfall2Npc` AI, factions, schedules, tactics, ordnance, melee, voice, animation, Frontier Defense AI roles | [Npc/AGENTS.md](Npc/AGENTS.md) |
| `Titans/` | Drivable chassis, lifecycle, cockpit camera/HUD, embark/disembark and rodeo | [Titans/AGENTS.md](Titans/AGENTS.md) |
| `Shared/` | Cross-domain combat (`EmpStatus`, `PhaseDimension`, `HostDamage`), audio, animation, prewarm | [Shared/AGENTS.md](Shared/AGENTS.md) |

## Retail reference and ownership
Use the local retail/base script reference at `D:/northstar/scripts/vscripts`, not custom mod overlays. Do not treat native engine movement, weapon timers or networking as implemented by the scripts alone.

- `pilot/` (`cl_pilot_jumpjet.gnut`, `cl_pilot_health_hud.gnut`) and `titan/` (`sh_titan_embark.gnut`, `sh_titan_soul.gnut`, `cl_titan_hud.gnut`) are the reference for actor state, movement/cockpit and input/UI adapters in `Pilot/` and `Titans/`. `rodeo/` informs the Titan interaction layer.
- `weapons/mp_weapon_*`, `mp_titanweapon_*`, `mp_titanability_*`, `mp_titancore_*`, and `mp_projectile_*` map to the executable weapon/ability subsystems in `Weapons/`. `sh_stim.gnut`, `sh_phase_shift.gnut`, `mp_ability_grapple.nut`, and `mp_ability_sonar.nut` inform `Weapons/Abilities/Tacticals/`; the local Hover equipment is separately owned by `Weapons/Abilities/Passives/`. The reference has a standalone `melee/` domain; related Pilot melee execution lives in `Weapons/Mechanics/` in this port.
- `sh_loadouts_common.gnut` equips primary weapons and offhand slots (including melee and core) separately. Keep the actor's seat/AI/input adapters, resource registration, executable effects and their presentation in their respective owners; inclusion in `Weapons/` does not imply a shared fire lock, one cooldown, or conversion of content identifiers.
