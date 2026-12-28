# Forest visuals

The campaign terrain manager builds forest visuals from the resource state for each planet. Wood-bearing tiles receive deterministic low-poly tree instances, seeded by the generated planet seed, tile index, and the forest profile. The quality profile also places smaller deterministic grass clumps on configured passable land biomes. Resource add/remove notifications update only the affected terrain chunk. Instances are grouped by chunk and drawn in batches; shadow casting, ground-vegetation biomes and density, and draw distance are controlled by the assigned quality profile.

`Biome Visual Data/Forest Visual Database.asset` maps the existing Wood resource to `Temperate Forest Visual Profile.asset`. The profile's optional authored tree prefab fields are intentionally empty. The procedural renderer supplies the forest canopy while the existing Wood resource prefab continues to be managed by `ResourceManager` as a fallback/resource marker if the database, quality profile, or required rendering shader is unavailable.

Assign the forest database and quality profile on each `HexMapChunkManager` that should render forests. The checked-in scenes and shared map-manager prefab use the included medium-quality profile. The tree prefab slots remain available for the authored-model integration pass and are not assigned here.
