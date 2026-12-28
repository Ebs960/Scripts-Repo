# Vegetation

Campaign and tactical maps draw trees, dead trees, bushes, grass, reeds, rocks, ferns and forest undergrowth through the shared GPU instancing path in `Vegetation/`. Decorative instances have no GameObjects, colliders or per-instance scripts. Gameplay state stays in `ResourceManager`, improvements and tactical cells.

## Assets

- `Vegetation/Vegetation Database.asset` holds the 24 authored model slots, the Short/Tall/Dry procedural grass entries, per-biome rules, category densities, clearance, season tints and wind. Its `woodResources` list contains the Wood resource. Those tiles get a forest of individual trees while keeping one logical Wood resource, whose prefab is hidden while instanced trees are shown.
- `Vegetation/Vegetation Quality Profile.asset` holds the Low/Medium/High/Ultra presets: density, distances, thinning, LOD and billboard distances, wind and shadows per category. Medium is the default; `VegetationQualitySettings.SetLevel` stores a player choice.
- Both assets are assigned on `Managers/Hex Map Stuff and Tile Info.prefab` (`HexMapChunkManager`) and `Battle/Resources/Battle Biome Visual Database.asset`.

## Models

Authored models live in `Terrain and Planet Generators/Plants/<Slot Id>/<Slot Id>.fbx`, with textures in `Textures/<Slot Id> Base Color.jpg` and optionally `Textures/<Slot Id> Normal.jpg`. On editor load, or via **Tools > Vegetation > Set Up Plant Models**, every empty slot whose folder exists is assigned. The setup also turns off animation, collider and readable-mesh import, creates an HDRP/Lit material from the textures and remaps the model's materials to it. At runtime the material is converted to `Custom/VegetationInstancedHDRP`.

Models are normalized to a bottom-centered pivot and scaled to the slot's height range, so source scale does not matter. A LODGroup on the prefab, or extra `lodPrefabs`, supplies mesh LODs. A `billboardTexture` adds a distant crossed-quad LOD. Slots without a model fall back to procedural stand-ins when `useProceduralFallbacks` is on.

**Tools > Vegetation > Generate Grass Assets** writes the procedural grass meshes, LOD meshes and materials to `Vegetation/Generated`. Missing grass assets are generated automatically on editor load.

## Placement

Placement is deterministic from the planet seed and tile index, so saves store no vegetation transforms. Density varies with biome, moisture and elevation. Reeds favor water edges, undergrowth gathers around forests, and improvements, roads, rivers and resource models are kept clear. A chunk rebuilds only when its tiles' resources, improvements or terrain change.
