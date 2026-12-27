# Tactical Battle Completion Audit

## Local-board architecture (format version 2)

Tactical maps are now local axial hex boards contained within one strategic anchor. Planetary and deep-space builders create radius 3/4/5 boards (37/61/91 cells); every cell retains the anchor as provenance but uses `LocalQ`/`LocalR` as its spatial identity. Neighbors, range, path heuristics, line of sight, and board presentation consume those local coordinates. The validator rejects duplicate axial coordinates and maps spanning strategic tiles. Old active-battle previews are explicitly rejected rather than guessed during migration.

## Terrain

Tactical keyboard/mouse controls use `UnityEngine.InputSystem`, not legacy
`UnityEngine.Input`: WASD/arrows pan, Q/E rotate, the wheel zooms outside UI,
and Escape cancels targeting. Left-click selects units. Right-clicking a hex moves
the selected unit there; right-clicking a detected enemy attacks it, first walking
to the nearest position the attack works from. No Move or Attack mode is needed;
Attack mode only picks a specific weapon or special attack. Right-click also
confirms deployment and other targeted commands. Missing keyboard or mouse devices are
handled independently without disabling the other device. Tactical cells receive
EventSystem pointer clicks/hover through the tactical camera's PhysicsRaycaster,
including hits on their child terrain colliders. This raycaster is disabled when
returning to the campaign; world hits do not suppress camera zoom.

Tactical figures use the civilization's authored unit prefab and the battle
snapshot's equipment, so hidden campaign army members do not bring their
map-space rig state into battle. Tactical movement shares the campaign's
sampled curves, acceleration, and look-ahead turning.

The player's war playlist starts at the confrontation and continues through
loading, deployment, and combat. Canceling the preview or resolving the battle
restores campaign music.

Background engagements, including animals attacking AI bands, use the same
auto-resolve path for combat units and campaign parties. Result cleanup derives
player involvement from the preview: a non-player battle clears its reservation
and result and returns to Campaign mode, never waiting for an invisible Continue
screen.

The tactical HDRP terrain shader and biome visual database are loaded from
`Battle/Resources`. Campaign results grant the victorious civilization each
defeated wild animal's configured `foodOnKill` once, in manual and auto-resolved
battles. Animals that escape do not grant food.

`BattleTerrainFeature` is authoritative gameplay state. Deterministic local clusters distinguish broad biome from forest, marsh, and rough ground. Roads and rivers form crossing corridors and their intersection becomes a bridge. A river spans the whole board, so land units can wade it at `riverEnterCost`, its banks never rise above level 1 (no cliffs beside water), and land units deploy on dry cells first. Strategic flat terrain produces only level/depression cells, hills produce coherent high ground, and mountains produce peak/ridge structure. Presentation hashes include tactical identity so repeated anchor provenance does not duplicate every prop or surface variant.

## Tactical visual quality

- Terrain tops and cliff walls use separate vertices/normals, removing per-hex lighting seams on flat ground without changing the authoritative elevation steps or colliders.
- Ground uses board-relative triplanar textures, shared biome variants, macro variation, and height-aware blending. Normal, occlusion, and emissive maps follow the same blend; normal decoding/reorientation follows the campaign terrain shader, and HDRP mask occlusion uses the green channel.
- Trees, bushes, rocks, and grass retain the authored root orientation/scale and are grounded using their mesh bounds. Deterministic world-space vegetation patches and minimum same-kind spacing avoid uniform confetti placement; the existing unit-center and river clearances remain.
- Instanced grass includes every mesh/submesh in the prefab. LOD and skinned prefabs retain their normal GameObject rendering instead of losing parts. Runtime instance materials and generated river/water meshes are released when the board clears.
- Water covers full hex footprints rather than inset boxes, with matching depth values at shared corners for smooth shallow/deep transitions. Curved river ribbons meet at exact shared-edge midpoints, include shallow banks, and add no input-blocking colliders. The battle biome database references the existing campaign water material, retaining its normal textures and reflection treatment. A runtime clone enables board-relative water patterns; the shared shader's default campaign path is unchanged.
- Tactical cameras use high-quality SMAA and a battle-only ACES volume. Depth of field and motion blur are disabled to preserve unit/overlay readability. The volume is disabled on return to the campaign; campaign camera settings and shared material assets are not modified.

These choices follow Unity's [HDRP antialiasing guidance](https://docs.unity3d.com/Packages/com.unity.render-pipelines.high-definition@17.0/manual/Anti-Aliasing.html), [tonemapping guidance](https://docs.unity3d.com/Packages/com.unity.render-pipelines.high-definition@17.0/manual/Post-Processing-Tonemapping.html), and [GPU instancing guidance](https://docs.unity3d.com/6000.0/Documentation/Manual/GPUInstancing.html).

This is a presentation polish pass, not a complete AAA lighting pipeline: tactical ground still uses the existing custom directional shading rather than HDRP Lit's full shadow/GI integration. SSAO requires HDRP asset and camera support plus compatible depth/normal output, so this pass does not blindly enable it; see [Unity's SSAO requirements](https://docs.unity3d.com/Packages/com.unity.render-pipelines.high-definition@17.0/manual/Override-Ambient-Occlusion.html). Port/building art is still optional and is not fabricated.

Focused editor regressions cover flat terrain normals, repeatable/cleared/spaced decoration, grounded transformed props, full water coverage/river joins, and complete multi-mesh grass instancing. They were added but not run; no Unity build or batch tests were performed. In Unity, compare flat and elevated temperate/desert maps, forest readability, river joins, shallow/deep water, camera panning, and return-to-campaign rendering. Use the Profiler/Frame Debugger to check the additional optional texture samples and actual grass draw calls on the target hardware.

## Deployment, withdrawal, and objectives

Starting a manual battle reuses the regular startup loading screen and historical artwork. It opens before battlefield construction and stays visible for at least five real-time seconds before deployment input is enabled. Auto-resolve does not use this screen.

Deployment uses opposing bands in tactical axial space while leaving ordinary environmental decoration intact. Boundary metadata and strategic exit fields are serialized for withdrawal. Generic capture objectives have been retired: compatibility objectives are `Elimination` with cell `-1`, the preview describes rout/destruction, and standing on a former objective cannot resolve a battle. The max-round defender-held safeguard remains (`BattleRuleset.maxRounds`, 12 by default).

Tactical AI approaches detected enemies even without an objective tile. It selects a firing/melee position using the production pathfinder, submits only the portion affordable with actual terrain costs, and respects occupancy, cliffs, fortifications, and zone of control. If a wall prevents a complete route, it can still approach the wall to use siege attacks. Defender elimination wins are reported as `Elimination`; only reaching the round limit is `DefenderHeld`.

## Battle diagnostics

`BattleManager` enables **Log Battle Diagnostics** by default in the Editor and development builds. Filter the Console by `[BattlePreview]`, `[BattleForecast]`, or `[BattleResult]`:

- Preview: seed, theater, board/round/objective settings, immediate and reserve participants, actual starting/max HP, manpower, typed attack/defense, movement/actions, equipment, fatigue, upkeep, and stat multipliers.
- Forecast: one final aggregate (not one log per sample), win counts/probabilities, invalid samples, round-limit defender holds, and expected manpower losses. An entirely failed forecast logs an error instead of silently publishing odds.
- Result: seed, winner, resolution reason, rounds, accepted command counts by side/type, AI command rejections, each participant's health/death/retreat, commander multipliers, and campaign placement failures.

The authored Clubman has 25 HP, 8 innate melee attack (+1 with its default Wood Club), and 0 defense. The sheep has 10 HP and 1 defense. Its legacy generic attack is 3, but its typed melee stat is unset, so the current tactical snapshot reports 0 melee (the damage formula still enforces its minimum damage). No unit balance changes were made. Healthy default-equipped Clubmen should beat a sheep; a round-limit defender hold is not evidence that the sheep defeated them in combat. Runtime health and modifiers in the logs remain authoritative.

## Fortifications

Walls and gates can identify the pair of tactical cells whose shared edge they protect. Attacker pathfinding queries the crossed edge; an intact edge blocks crossing and a breached edge does not. Strongpoints retain cell identity. Edge endpoints are persisted in preview data.

## Preserved systems and follow-up

The campaign battle flow uses the authored [confrontation](../UI/Resources/TacticalBattleUI/BattleConfrontationPanel.prefab), [deep-space confrontation](../UI/Resources/TacticalBattleUI/BattleSpaceConfrontationPanel.prefab), [tactical HUD](../UI/Resources/TacticalBattleUI/TacticalBattleCanvas.prefab), and [result](../UI/Resources/TacticalBattleUI/BattleResultPanel.prefab) prefabs. `BattlePreviewUI` picks the confrontation by theater, shows one `BattleConfrontationCard` per unit (extra units scroll), and hides the commander section when the player has no commanders.

Edit these prefabs directly in Unity. The optional builder under **Tools > Battle UI** regenerates them from code, with the artwork, and discards hand edits; it only runs from its menu or when a prefab is missing.

Occupancy, commands, turns, manual deployment, reinforcement groups, transports/carriers, underwater depth, commander multipliers, deterministic RNG, result application, and campaign consequences remain on the existing battle infrastructure. Tactical fuel/endurance was removed without removing carrier launch/recovery. Further authored environment prefabs and balance tuning can be supplied through existing profiles; gameplay features do not depend on decorative prefab availability.
