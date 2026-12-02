# Player-driven Titan aim layers

The center follows the equipped weapon script, not the chassis model. A confirmed offhand or core may take the center; a cooldown or a key press alone does not. Independent overlays coexist with that owner. The HUD reads gameplay state and does not spend ammo, acquire locks or start actions.

| Mounted chassis | Primary | Skill presentation to check |
| --- | --- | --- |
| BT-7274 | Short XO-16, inherited `plus` | Use the actual BT script, not the Vanguard alternate. The inherited active count does not create a missing second entry. |
| Monarch | Vanguard XO-16 | Energy Siphon, missile volley and Rearm own their confirmed windows. |
| Legion | Predator | Close/long range and both Power Shots use separate entries. Gun Shield preserves the primary; Smart Core adds its own overlay. |
| Ion | Splitter Rifle | Split Shot tracks ADS; Vortex Shield and Laser Shot replace the center. Shared energy is independent. |
| Scorch | Thermite Launcher | Thermal Shield replaces the center. The launcher’s ADS trajectory is a world preview, not another center sprite. |
| Ronin | Leadwall | Sword Block, Arc Wave, melee and Phase do not inherit a stale shotgun reticle. |
| Northstar | Plasma Railgun | Zoom and rail charge drive the primary. Cluster Missile and Flight Core rockets have separate aim windows. |
| Tone | 40mm Tracker Cannon | Tracker Rockets and Salvo Core replace the primary. Visible or sonar-revealed marked entities have independent world-tracked markers. |

An empty authored selection is intentional, not a missing asset. A supported layer that cannot load its descriptor, artwork, or update routine reports its own fallback; it does not turn off unrelated layers. The retail Burst Loader layout is distinct from an equipped Burst Loader: do not select it without host equipment state. Likewise, the ordinary mounted Ion energy pool does not require the Frontier Defense meter variant.

Shield geometry uses the original style's inner and outer radii, clockwise sweep and colors. The edge is antialiased by s&box Painter. Tone's translucent edges, Smart Core's destination alpha and font rasterization are not claimed pixel-identical to retail. Four disabled Scorch image jobs explicitly use the retail `-1` image handle; unlike a missing texture, those jobs do not require a fallback.

The final sandbox package passed the eight-seat native suite (`--titan-cockpit-rui`): 37 HUD captures, 19 release/reset checks and an unsupported-weapon fallback check. The settled Tone capture verifies two independent markers after the acquisition animation. The two focused regression runs passed 86 and 27 cases respectively, without skips. These are isolated seated HUD tests, not networked match footage.

Validation should distinguish retail descriptor/update parity, draw commands that produce pixels, and an actual occupied seat. A pixel difference proves something was drawn, not that its orientation, position or mode is correct. Inspect the seated captures as well as the assertions.
