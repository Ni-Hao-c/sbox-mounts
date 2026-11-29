# Code/Gameplay/Entity/ — Scene Gameplay Entities & Objectives

Placeable world gameplay entities and mode objectives that participate in combat without being actors or weapons.

## Files
- `Harvester.cs` — `Titanfall2Harvester` (`Component, Component.IDamageable`): faction-owned Frontier Defense objective with regenerating shields, host-authoritative damage tags (`nuclearcore`, `arccannon`, `emp`), and destruction state.

## Invariants & Pitfalls
- **Host authority**: `Health`, `Shield`, and `Destroyed` mutate only on host (`Networking.IsHost && !IsProxy`) and replicate via `[Sync(SyncFlags.FromHost)]`.
- **Global namespace preserved**: Keep public `Component` class names in the global namespace for `.scene` / `.prefab` serialization compatibility.
