# Tactical Battle Completion Audit

## Local-board architecture (format version 2)

Tactical maps are now local axial hex boards contained within one strategic anchor. Planetary and deep-space builders create radius 3/4/5 boards (37/61/91 cells); every cell retains the anchor as provenance but uses `LocalQ`/`LocalR` as its spatial identity. Neighbors, range, path heuristics, line of sight, and board presentation consume those local coordinates. The validator rejects duplicate axial coordinates and maps spanning strategic tiles. Old active-battle previews are explicitly rejected rather than guessed during migration.

## Terrain

Tactical keyboard/mouse controls use `UnityEngine.InputSystem`, not legacy
`UnityEngine.Input`: WASD/arrows pan, Q/E rotate, the wheel zooms outside UI,
and Escape cancels targeting. Left-click selects units; right-click confirms
deployment, moves, attacks, and other targeted commands. Missing keyboard or mouse devices are
handled independently without disabling the other device. Tactical cells receive
EventSystem pointer clicks/hover through the tactical camera's PhysicsRaycaster,
including hits on their child terrain colliders. This raycaster is disabled when
returning to the campaign; world hits do not suppress camera zoom.

The tactical HDRP terrain shader and biome visual database are loaded from
`Battle/Resources`. Campaign results grant the victorious civilization each
defeated wild animal's configured `foodOnKill` once, in manual and auto-resolved
battles. Animals that escape do not grant food.

`BattleTerrainFeature` is authoritative gameplay state. Deterministic local clusters distinguish broad biome from forest, marsh, and rough ground. Roads and rivers form crossing corridors and their intersection becomes a bridge. A river spans the whole board, so land units can wade it at `riverEnterCost`, its banks never rise above level 1 (no cliffs beside water), and land units deploy on dry cells first. Strategic flat terrain produces only level/depression cells, hills produce coherent high ground, and mountains produce peak/ridge structure. Presentation hashes include tactical identity so repeated anchor provenance does not duplicate every prop or surface variant.

## Deployment, withdrawal, and objectives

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
