# historygame

## Campaign UI and horizontal wrapping

`UIManager.TryShowPanel` validates destinations before closing existing panels.
Panel names are case-insensitive. Fullscreen research and dashboards suppress
campaign HUD, minimap, labels and selection visuals; contextual City/Band/Herd
panels retain the campaign HUD. Closing restores the prior unit presentation
only when a unit is still selected. Scene changes rebind scene-owned references
without discarding registered live optional panels. The minimap is hidden through `MinimapUI.SetSuppressedByUI`; its GameObject stays active so generation coroutines are never interrupted.

`InputManager.CampaignInputAllowed` gates campaign cameras, picking, selection
and minimap repositioning while leaving UI and dedicated tactical/space input
available. Escape uses one consumed-frame guard: confirmation, targeting,
nested popup, campaign panel, then pause. Mandatory crisis/election decisions
and incoming diplomatic proposals cannot be dismissed by switching panels.

`HexGrid.HorizontalPeriod` is the actual generated hex-column period. Rendering,
ghost copies, water, camera wrapping and picking use that period. Original
generation dimensions, coordinates and saved tile indices are retained.
Legacy saved map-size value 3 retains its 148x74 grid; new invalid settings
normalize to Standard instead.

`MapTypeNameGenerator` names worlds from the climate, moisture, land and
terrain-roughness dropdown indices (five roughness rows, Flat to Alpine), so
every combination has a distinct name.

Focused editor regressions are in `Editor/Tests/CampaignUIRepairTests.cs`.
Run them through Unity's EditMode Test Runner. They cover viewport clipping,
panorama aspect/continuity, stable tree bounds, rejected transitions and
repeated wrapped picking for all presets and the legacy save dimensions.

Campaign terrain keeps broad regional elevation but uses gentler local relief.
The Historical Miniature style emphasizes the authored ground textures, softens land-biome color boundaries, and lets the Coast surface's own SeaSand texture creep inland along shorelines with an irregular, noise-broken edge (Shoreline Ground Width, in hex radii). Dry campaign ground is matte; only snow, ice and wet ground take a sun glint. These are visual layers only; the hex grid, tile biomes and gameplay overlays are unchanged.
Mountain ridges do not pull neighboring lowland corners upward; foothills taper
into plains, and standard Earth biomes use lightly smoothed post-geology climate.
The active terrain profile controls a sandy/silty land-side shoreline
blend for coasts, lakes and rivers without changing the shared water palette.
Inland terrain tiles keep a broad level top and ease into shared edge heights near
the rim, forming soft terraces without changing mountain shapes or water transitions.

## Contextual unit HUD

The UI Manager prefab instantiates `UI/Research_Culture Completion UI.prefab`.
Player technology and culture completions show their icon, unlock name,
description, and immediate bonuses. Notices queue rather than overwrite each
other, wait until campaign UI is available, and dismiss on Close or after eight
real-time seconds. The splash does not hide the HUD or disable campaign controls.

`UI/UnitUI.prefab` authors a 760 x 340 unit detail window above the bottom army bar:
portrait and name/status header, three non-overlapping stat rows, army membership,
two worker dropdowns, and up to two rows of actions. Long descriptions remain in
the name tooltip. The unit panel and its dynamic action buttons reuse the trimmed,
nine-sliced blue/gold node frame. `CampaignArmyPanel` displays the formation's
remaining/minimum movement budget on the right, including support workers.
Its Build button lists eligible construction from the whole formation: hunters
set traps on the army's tile, and attached workers use the normal placement
preview to build on the current or a neighboring tile without detaching.
`Editor/Tests/HudReadabilityTests.cs` checks panel geometry, every research title,
and tactical cancellation through the Input System.

The left research/culture bars are 400 x 80 at the reference HUD resolution.
Their title/progress and yield columns do not overlap; a shared progress/turns
text binding combines both values instead of letting one overwrite the other.
Both bars use larger project icons and automatically fit their labels; the
progress track sits below the text.
Governor management separates a readable roster/candidate column, governor
details and political actions, and city/herd holdings; candidate rows populate
the scroll content rather than its viewport. Band production cards show compact
hover details with costs, structure yields/packed effects, or base unit stats.
Garrison gear lists compatible stockpile items explicitly. Units may re-equip
their authored default equipment even before its research is unlocked, matching
the equipment they receive on spawn; stockpile and compatibility rules still apply.

Packed Bands gather only from finite deposits or configured local Wood
scavenging supplies; forage and gathering stocks are shared by tile, recover
over time, and persist in saves. Forage is limited to once per turn, with yield
and recovery adjusted by biome, season, and local climate. Packing and encamping
are each limited to once per turn. Packed members play the forage animation for
Gather and Forage.
Civilizations start with a cap of one Band. Language raises it to two, and
Storytelling raises it to three, the maximum. The cap blocks new splinters for
players and AI; captured and restored Bands are retained and count toward it.
Food acquired during a famine contributes to the next upkeep without resetting
starvation early. Band growth considers operating food changes separately from
stored reserves, and completed recruitment remains queued if no garrison slot
is available.
Garrison gear controls expose melee and ranged weapons separately; changing one
preserves the other and returns displaced gear to the civilization inventory.
AI Bands can seek reachable gathering supplies across multiple turns, while
retaining a camp defender and deploying available Hunters.

Crisis project missions require an owned city. AI participants revisit active
objectives each round and prioritize required crisis projects without discarding
their existing city production queues. Combat AI also recognizes ownerless crisis
actors and prioritizes eligible mission prey and spawners.
Individual garrison equipment can be managed from each unit's Gear button.
Advanced Tents replace Primitive Shelter while retaining its prerequisite and
providing the full upgraded capacity. Hunter-built traps save their Hunter and
food bonus; successful animal trapping counts independently of lethal kills.
Trapper's Hut bonuses support hunts and traps within their configured radius.

Herd labels accept clicks only over their name/icon, and floating herd statistics
are decorative, non-raycasting world UI. Path markers sample the rendered terrain
through `TileSystem.GetTileSurfacePosition`, not resource/unit colliders, and sit
0.03 units above the ground. Procedural mountains blend broad foothills with an
elongated ridge. Adjacent mountain tiles share connecting saddles, even when
their generated range IDs differ, without bridging water or changing gameplay
elevation tiers. Mountain boundaries slope down to shared lowland corners.
New maps generate mostly one-tile-wide ranges with occasional shoulders, and
avoid piling separate ranges on top of each other.
Ground has broad rolling rises and dips on campaign and planetary
tactical maps. The active campaign style combines generated elevation with
seeded, wrap-periodic continental, regional, local and surface relief.
Coastal, river and lake distances reduce land relief near water; inland water
levels are calculated separately from the banks. Land corners blend across tiers
where height differences are moderate; larger tier changes retain cliffs.
Gameplay elevation tiers, movement costs, and air/naval/space heights are unchanged.
Tactical ground, colliders, overlays, props, and land-unit movement share the
rendered triangle heights.
Mountain foundations and summit relief are lower, retaining connected ridges.
Selecting a spirit shows its cost and effects in the religion
details panel before founding. Hovering the collapsed selector or individual
pantheon/upgrade choices uses the same effect summary, including unlocked content.

## Wildlife and resource spawning

Initial animal populations and per-turn spawn attempts receive a 35% increase
after the existing prevalence/crisis adjustments. Fractional extra animals use
stochastic rounding; existing population caps and turn windows are unchanged.
Iron Ore has a 2% base spawn chance per eligible tile (previously 4%).

## Held weapon visuals

To opt in to grip alignment, add a direct child named `Grip_R` to the weapon
prefab. Place it on the handle where the palm should sit, and orient it to
match the unit's hand socket (+Z toward the head for the clubs). Size the model
in its prefab; it scales with the unit. A weapon without `Grip_R` retains
pivot-based attachment, and explicit animation profile poses still take precedence.

Hide, Wood, Bronze, Iron, Kite, and Steel Buckler shields use culture-group prefab overrides on their
existing equipment assets. The campaign unit, formation soldiers, and tactical figures
all use the owning civilization's culture group. In Edit mode, ownerless
units use the prefab's Equipment Preview Culture. Shields attach like clubs:
each shield prefab has a direct `Grip_L` child at the middle of the shield,
which is aligned to the unit's `Shield Holder`. On clubmen, that holder sits in
the left palm. Size and facing are authored on each shield's mesh child.

## Cultural unit models

Citizen Spearmen, Divine Spearmen, Royal Guard, Sacred Swordsmen, Noble Swordsmen,
Patrician Phalanx, Provincial Auxiliaries, and Sacred Chariot use nine culture-specific
prefab addresses on their existing unit data.
Models, HDRP materials, and textures live in the matching regional model folders.
Normal textures use the Normal Map importer with sRGB disabled.
Armor replacements are visual-only prefabs with `UnitAnimationRigBinding`,
mapped by unit data and civilization on the existing armor equipment assets.

Royal Guard, Divine Spearmen, and Patrician Phalanx use their heavy-bronze art as
the base appearance because no unarmored exports were supplied; this does not grant armor stats.
Sacred Chariots combine the existing chassis, culturally matching combatant, and
animated War Horse prefab. Crew placement is estimated from mesh geometry and
needs a Unity fit check; the chassis does not have animated wheels or reins.

## Performance diagnostics

AI turn handlers, planning, and decision phases yield when their configured
`CivilizationManager.aiFrameBudgetMs` target is reached rather than waiting
after every handler and phase. A single handler, command, or decision phase can
still exceed the target; setting it to zero disables budget-based yields. The
player HUD coalesces AI-turn refreshes but refreshes immediately on the player
turn. Wildlife processing also yields by elapsed work rather than a fixed count.
Editor/development turn logs report Band and herd decisions separately when
that combined phase takes over 10 ms; those timings exclude frame waits.

The existing `PerformanceBenchmarkRunner` report includes cumulative counts
of terrain LUT uploads, partial and full overlay dispatches, vision rebuilds,
partial and full border-edge updates, and completed forecast samples in the
Editor and development builds. Stable vision sources skip redundant fog
rebuilds; source/fog events invalidate the cache, with a 0.5-second fallback
refresh for terrain-only changes. A first overlay update, planet switch,
graphics texture restoration, or widespread change can legitimately require a
full dispatch. A partial dispatch counts work submitted, not elapsed GPU time.
Aura aggregation reads the civilization registry and a per-planet improvement
registry instead of allocating scene-wide search results.
Border edges are cached and unchanged updates skip mesh uploads; a real boundary
change still rebuilds the combined border mesh.
Winter processing filters units by their own planet index, reuses one tile
system lookup per planet, and caches civilization attrition reductions for the
duration of that planet's attrition pass. Freeze animation stores direct tile
references, and herd grazing walks the center tile and neighbors without a
temporary list; per-planet biome caches avoid duplicating season-response
objects for every tile.
Save capture and JSON serialization still run on Unity's main thread, while
atomic file writes run in the background so storage latency does not block the
frame.

Battle previews label the first eight valid samples as provisional when more
samples are still pending. `BattleRuleset` controls the final sample count and
the forecast's per-frame time budget. Forecast timing does not control actual
battle resolution.

## Faction-selection illustrations

On each playable `CivData`, assign the optional `factionSelectionArtwork` Sprite.
The slot supports cinematic illustrations for every civilization without a
hard-coded faction count. Import text-free 16:9 landscape masters as Sprite
(2D and UI). Keep the original `icon` assigned: it is still the civilization
emblem, not the hero illustration. No artwork is generated or assigned to assets
automatically.

`MainMenuManager` builds a dedicated masked hero Image when
`selectedCivArtwork` is unassigned. Artwork is centered and uniformly scaled to
cover a 16:9 viewport; non-16:9 sources are cropped, never stretched. The shell,
labels, emblems, and navigation remain separate. The roster and details scroll;
narrow layouts stack the roster above the details.

Artwork comes only from the civilization's `factionSelectionArtwork` Sprite,
or `fallbackCivSelectionArtwork` when unassigned. Without either, a navy
placeholder appears. Illustrations are rendered only in the hero Image,
never over the shell or emblem.

The roster comes exclusively from the catalog supplied through
`ResourceCache` (`GameManager.civilizationCatalog` / base-game content database).
Nulls, duplicate civilization references, tribes, and city-states are excluded.
Buttons are created from
`civButtonPrefab` (or a plain UI button if no prefab is assigned). Reopening
selection reuses generated buttons, clears the previous choice/artwork, and
disables Next until another civilization is chosen. Back from Leader Selection
retains the selected civilization and refreshes its artwork. Leader artwork and
gameplay data are unchanged.

Run **Tools > Main Menu > Validate Faction Selection** in Unity to exercise 21
synthetic playable factions, excluded/duplicate entries, several artwork/fallback choices,
original emblems/bonuses, repeated entry, Back/Next, and masked aspect-ratio
layout at 1920x1080, 2560x1440, 3440x1440, 1024x768, and 800x1280. The validator
uses temporary objects in a preview scene and restores the civilization cache;
it does not save scenes, data assets, or artwork.

## Expanded civilization roster

The configured catalogs now include 20 playable civilizations, 17 tribes, and
18 city-states (55 entries total). The newer minor factions use placeholder
council leaders and regional settlement visuals; their icons and portraits are
not yet assigned. Goths are a non-playable tribe; their
existing leaders and other data are preserved. The five additions use existing modifier systems,
with 15% total base bonuses and 20% total leader bonuses as an initial balance
budget. These are starting values, not a claim of playtested balance.

| Civilization | Base bonuses | Leader 1 | Leader 2 |
|---|---|---|---|
| America | +10% Production, +5% Culture | George Washington: +10% Production, +10% military attack | Theodore Roosevelt: +10% Science, +10% Culture |
| Incan Empire | +10% Food, +5% Production | Pachacuti: +10% Production, +10% Culture | Huayna Capac: +10% Food, +10% Gold |
| India | +10% Faith, +5% Food | Ashoka: +10% Faith, +10% Culture | Chandragupta Maurya: +10% Gold, +10% military attack |
| Greece | +5% Science, +5% Culture, +5% Gold | Pericles: +15% Culture, +5% Science | Alexander the Great: +15% military attack, +5% Science |
| Spain | +5% Gold, +5% Faith, +5% Production | Isabella I: +10% Faith, +10% Gold | Philip II: +10% Production, +10% Gold |

Each has twelve city names, four herd names, a description, and two leaders
with biographies, named abilities, agendas, diplomatic traits, victory
preferences, and AI priorities. Abilities describe the actual flat percentage
modifiers; no extra scripted mechanics or unique units/buildings are implied.
The base-game content database, Game Manager catalog, and standalone CivManager
pool all register the additions for player and AI selection. Player builds
refresh the build-safe content database through the existing build processor.

All five start with the shared Band and two starting combat units, plus shared
herd prefabs and music. America/Spain reuse Western settlement models; Greece
uses Greco-Roman models in the Ancient/Classical periods. India uses the existing
South Asian models. The Incan Empire uses Mesoamerican models as explicit visual
placeholders, not as its culture identity: `CultureGroup.Andean = 14` and its
governor-name pool are separate. Existing culture enum values are unchanged.
For these new civilizations, metropolis slots reuse city models, and
Modern/Information/Futuristic periods reuse Enlightenment models until dedicated
assets are authored.

Civilization emblems, faction illustrations, and leader artwork intentionally
remain unassigned. The faction screen uses its normal missing-art fallback.
No existing leader assets are modified.

Run **Tools > Main Menu > Validate Civilization Catalog** to check the actual
20-faction playable catalog, Goths' tribe classification, all five new identities, both leaders per addition, bonus
budgets/application, AI settings, UI selection, and progression to Game Setup.