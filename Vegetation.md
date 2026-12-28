# Vegetation

Campaign and tactical maps draw trees, dead trees, bushes, grass, reeds, rocks, ferns and forest undergrowth through the shared GPU instancing path in `Vegetation/`. Decorative instances have no GameObjects, colliders or per-instance scripts. Gameplay state stays in `ResourceManager`, improvements and tactical cells.

## Assets

- `Vegetation/Vegetation Database.asset` holds the authored model slots, the Short/Tall/Dry procedural grass entries, per-biome rules, category densities, clearance, season tints and wind. Slots for models over roughly 450k triangles were removed; those source files are kept as `<Slot Id> High Detail.fbx` and are not auto-assigned. Categories left without a model (bushes, reeds) use procedural stand-ins. Its `woodResources` list contains the Wood resource. Those tiles get a forest of individual trees while keeping one logical Wood resource, whose prefab is hidden while instanced trees are shown.
- `Vegetation/Vegetation Quality Profile.asset` holds the Low/Medium/High/Ultra presets: density, distances, thinning, LOD and billboard distances, wind and shadows per category. Medium is the default; `VegetationQualitySettings.SetLevel` stores a player choice.
- Both assets are assigned on `Managers/Hex Map Stuff and Tile Info.prefab` (`HexMapChunkManager`) and `Battle/Resources/Battle Biome Visual Database.asset`.

## Models

Authored models live in `Terrain and Planet Generators/Plants/<Slot Id>/<Slot Id>.fbx`, with textures in `Textures/<Slot Id> Base Color.jpg` and optionally `Textures/<Slot Id> Normal.jpg`. On editor load, or via **Tools > Vegetation > Set Up Plant Models**, every empty slot whose folder exists is assigned. The setup also turns off animation, collider and readable-mesh import, creates an HDRP/Lit material from the textures and remaps the model's materials to it. At runtime the material is converted to `Custom/VegetationInstancedHDRP`.

Models are normalized to a bottom-centered pivot and scaled to the slot's height range, so source scale does not matter. A LODGroup on the prefab, or extra `lodPrefabs`, supplies mesh LODs. A `billboardTexture` adds a distant crossed-quad LOD. Slots without a model fall back to procedural stand-ins when `useProceduralFallbacks` is on.

On editor load, or via **Tools > Vegetation > Generate Model LODs** (which regenerates all), every assigned slot without a LODGroup or `lodPrefabs` gets LOD1 (~30% of the triangles) and LOD2 (~8%) baked with Unity's `MeshLodUtility` into a `LODs` folder next to the model. Since only mesh LODs up to the quality profile's `maxShadowLod` cast shadows, the baked LODs also cap tree shadow distance.

**Tools > Vegetation > Generate Grass Assets** writes the procedural grass meshes, LOD meshes and materials to `Vegetation/Generated`. Missing grass assets are generated automatically on editor load.

## Placement

Placement is deterministic from the planet seed and tile index, so saves store no vegetation transforms. Campaign trees represent Wood or Jungle resources rather than their old prefabs. Temperate Wood and Tropical Jungle target 14–18 biome-matched trees per tile; Savanna Wood targets 1–3 and Swamp Wood targets 2–4, spread out rather than clustered (all before quality scaling and terrain clearance). During resource generation, Wood's base spawn chances on eligible tiles are 33% in Temperate, 8% in Savanna and 10% in Swamp, before the map's resource multiplier and competition for the tile. Existing saves retain their resource placements. Reeds are decorative and appear in swamps and near water, independently of Wood. Scattered trees on tiles without forest resources, dead trees, ferns and undergrowth are disabled on campaign maps. Mountains render rocks only. A chunk rebuilds only when its tiles' resources, improvements or terrain change.
