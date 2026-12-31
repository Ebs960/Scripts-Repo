using System;
using UnityEngine;

public enum Season
{
    Spring,
    Summer,
    Autumn,
    Winter
}

/// <summary>
/// Water type for the chunk-based water mesh system.
/// Determines whether a tile has a water surface and what kind.
/// </summary>
public enum TileWaterType : byte
{
    None = 0,
    Ocean = 1,
    Lake = 2,
    River = 3
}

[Serializable]
public class HexTileData
{
    // --- Core Map Properties (existing) ---
    public Biome biome;
    public float elevation;        // World-space height offset from the flat plane (in world units). Directly used by heightmap, water surfaces, and unit placement.
    /// <summary>
    /// Original elevation sampled from noise/tier system when the tile was first created.
    /// This is preserved so renderers can choose to use the pre-water/carve elevation
    /// when desired (prevents neighbor water carving from pulling adjacent land down).
    /// </summary>
    public float originalElevation = 0f;
    public ElevationTier elevationTier = ElevationTier.Flat;
    /// <summary>
    /// Rendering-only, deterministic within-tier relief in the normalized 0..1 range.
    /// This never changes the gameplay elevation tier, movement, yields, or simulation elevation.
    /// </summary>
    [Range(0f, 1f)] public float visualRelief01 = 0.5f;
    /// <summary>
    /// Deterministic rendering metadata describing this tile's macro prominence within a
    /// generated mountain range. It does not affect gameplay classification or elevation tier.
    /// Zero also identifies Mountains which were generated as isolated peaks.
    /// </summary>
    [Range(0f, 1f)] public float mountainRangeProfile01 = 0f;
    /// <summary>Normalized local XZ direction of the mountain chain; rendering-only.</summary>
    public Vector2 mountainRidgeDirectionXZ = Vector2.zero;
    /// <summary>Generated range identifier used only for rendering diagnostics; -1 means no range.</summary>
    public int mountainRangeId = -1;
    public bool isLand;
    public bool isLake;
    public bool isRiver;
    public bool isPassable;
    public int movementCost;
    /// <summary>Six-bit mask of impassable cliff edges, using HexEdgeDirection.</summary>
    public byte cliffEdgeMask;
    /// <summary>Subset of cliffEdgeMask whose neighboring tile is lower.</summary>
    public byte cliffHigherSideMask;
    public bool isHill; // Preserving existing property
    public bool isMountain; // New flag replacing Biome.Mountain enum use
    public bool isMoonTile; // Preserving existing property
    public float temperature; // Per-tile temperature, set during map generation
    public float moisture; // Per-tile moisture, set during map generation

    // --- Underwater Biome (ocean floor visual identity) ---
    /// <summary>
    /// The underwater floor biome for this tile (only meaningful when biome is Ocean/Seas).
    /// The surface biome stays Ocean/Seas for gameplay (ship rules, movement costs, etc.).
    /// This field drives which texture the terrain renders on the ocean floor beneath the water surface.
    /// Defaults to Biome.Ocean (standard ocean floor texture). AbyssalPlains/Trench override the floor visual.
    /// </summary>
    public Biome underwaterBiome = Biome.Ocean;
    /// <summary>Extra downward elevation offset applied to trench tiles (negative value, world units).</summary>
    public float trenchDepth = 0f;

    // --- Water Surface Metadata (chunk-based water mesh system) ---
    /// <summary>Type of water on this tile (None, Ocean, Lake, River).</summary>
    public TileWaterType waterType = TileWaterType.None;
    /// <summary>Connected lake body ID. -1 if not a lake tile.</summary>
    public int lakeId = -1;
    /// <summary>Pre-displacement water surface elevation (world units above flat plane). Used by water mesh builder.</summary>
    public float waterElevation = 0f;
    /// <summary>
    /// River surface level along its course: 1 at lake level, 0 at the sea, never rising downstream.
    /// The campaign renderer maps this onto its allowed water depth below the river bank.
    /// </summary>
    [Range(0f, 1f)] public float renderedRiverSurface01 = 0f;
    /// <summary>Width of the river here, relative to an ordinary one. Grows with the land it drains.</summary>
    public float riverWidth = 1f;
    /// <summary>The river, lake or sea tile this river tile flows into. -1 when it is not a generated river.</summary>
    public int riverDownstreamTile = -1;
    /// <summary>The lake tile that feeds this river tile, set only where a river leaves a lake.</summary>
    public int riverSourceLakeTile = -1;
    /// <summary>Surrounding land biome, used only to texture the banks of a river tile.</summary>
    public Biome riverBankBiome = Biome.River;
    /// <summary>Normalized XZ flow direction for rivers (used by water shader for UV scrolling).</summary>
    public Vector2 riverFlowDirXZ = Vector2.zero;

    
    // --- Ownership & Control ---
    [Tooltip("Which civilization owns this tile (for city yields, improvements, etc.)")]
    public Civilization owner;
    [Tooltip("Which city exerts control over this tile")]
    public City controllingCity;

    // --- Continent Identity ---
    [Tooltip("Persistent continent identifier for this tile. -1 means the tile is not assigned to a continent.")]
    public int continentId = -1;
    [Tooltip("Display name of the continent this tile belongs to.")]
    public string continentName;
    [Tooltip("True when this tile is affected by mosquitoes and can damage non-immune major-civ units.")]
    public bool hasMosquitoes;

    // --- Missile Pollution ---
    [Tooltip("Current radiation/pollution intensity on this tile (0 = clean). Set by missile detonation.")]
    public int pollutionLevel = 0;
    [Tooltip("Turns remaining before pollution naturally clears. Ticked down by MissileManager each turn.")]
    public int pollutionTurnsRemaining = 0;
    /// <summary>True when this tile currently has active missile radiation pollution.</summary>
    public bool IsPolluted => pollutionLevel > 0 && pollutionTurnsRemaining > 0;

    // --- Natural Disasters ---
    [Tooltip("True when this tile's improvement has been damaged by a natural disaster. Damaged improvements produce no yield until repaired by a worker (free, takes 1 turn).")]
    public bool isDisasterDamaged = false;
    [Tooltip("The type of natural disaster that most recently damaged this tile's improvement.")]
    public NaturalDisasterType lastDisasterType;

    // --- Static Features ---
    [Tooltip("Improvement built here, if any")]
    public ImprovementData improvement;
    // Runtime-only reference to the instantiated improvement GameObject in the scene.
    [System.NonSerialized]
    public GameObject improvementInstanceObject;
    [Tooltip("Upgrades built on this improvement")]
    // Lazily allocated (null until the first upgrade is built) - every consumer already null-checks
    // this, and ImprovementManager already creates it on first add / nulls it out on removal. Tens
    // of thousands of tiles never get an improvement upgrade, so eagerly allocating an empty List
    // per tile here was pure wasted memory/GC pressure at world-generation time.
    public System.Collections.Generic.List<string> builtUpgrades;
    [Tooltip("Currently assigned labor type key for this improvement's instance. Empty means the default (Unskilled) labor type.")]
    public string currentLaborTypeId = "";
    [Tooltip("Resource on this tile, if any")]
    public ResourceData resource;
    [Tooltip("District built on this tile, if any")]
    public DistrictData district;
    [Tooltip("Which civilization built or currently owns the improvement on this tile (used for ownership checks and traps)")]
    public Civilization improvementOwner;

    // --- Religion Status ---
    // Centralized in TileSystem; kept no per-tile storage here.

    // --- Yields (per-turn) ---
    [Header("Tile Yields")]
    public int food;      // Renamed to match existing
    public int production; // Renamed to match existing
    public int gold;      // Renamed to match existing
    public int science;   // Renamed to match existing
    public int culture;   // Renamed to match existing
    public int policyPointYield;
    public int faithYield; // Added faith yield for tiles

    // --- Occupancy (DEPRECATED) ---
    // WARNING: This field is DEPRECATED. Use TileOccupancyManager for all occupancy queries.
    // TileOccupancyManager handles ALL layers (Surface, Underwater, Atmosphere, Orbit).
    // This field only ever stored Surface occupants and is kept only for loading old saves.
    [Obsolete("Use TileOccupancyManager.GetOccupantId/SetOccupant instead. This field only supports Surface layer.")]
    public int occupantId;

    // --- Seasonal Modifier ---
    [Header("Seasonal")]
    [Tooltip("Current season on this planet")]
    public Season season;
    [Tooltip("Additional yield modifier this season (e.g. +20% in summer on farms)")]
    public float seasonalYieldModifier = 1f;
    [Tooltip("True if seasonal snow should appear on this tile")]
    public bool hasSnow;

    // --- Ice / Freeze State ---
    /// <summary>
    /// How much this water tile's surface is currently frozen (0 = open water, 1 = fully frozen).
    /// Animated by <see cref="ClimateManager"/> over <c>freezeTransitionDuration</c> seconds when
    /// winter begins or ends. Saved/loaded to preserve mid-winter state.
    ///
    /// Lake tiles adjacent to land target 1.0; interior lake tiles are capped at
    /// <c>ClimateManager.interiorLakeFreezeMax</c>. Rivers always target 1.0 unless the tile
    /// temperature exceeds <c>ClimateManager.iceTemperatureThreshold</c>. Ocean tiles do not freeze.
    /// Tiles above the temperature threshold always have a target of 0 regardless of water type.
    /// </summary>
    public float freezeAmount = 0f;

    /// <summary>
    /// Target freeze amount (0..1) for the current season, precomputed by
    /// <see cref="ClimateManager.ComputeTileFreezeTargets"/>. Not persisted — recomputed
    /// each season so old saves rehydrate gracefully.
    /// </summary>
    [System.NonSerialized]
    public float freezeTarget = 0f;

    /// <summary>
    /// True when <see cref="freezeAmount"/> has reached the solid-ice threshold.
    /// Replaces the old <c>isFrozen</c> bool field. Callers that used to read
    /// <c>tile.isFrozen</c> can continue doing so via this property.
    /// </summary>
    public bool isFrozen => freezeAmount >= FreezeSolidThreshold;

    /// <summary>Normalised threshold at which frozen water acts as solid ice (movement / pathfinding).</summary>
    public const float FreezeSolidThreshold = 0.9f;

    // --- Special Space Flags ---
    [Header("Space Tile Flags")]
    [Tooltip("True if this tile is in orbit/space rather than on the planet surface")]
    public bool isSpace;
    [Tooltip("True if this tile is in a gas giant atmosphere (impassable)")]
    public bool isGasGiant;

    // --- Convenience Properties (computed at runtime) ---
    public bool HasResource => resource != null;
    public bool HasImprovement => improvement != null;
    public bool HasOwner => owner != null;
    public bool HasCity => controllingCity != null;
    public bool HasDistrict => district != null;
    public bool HasHolySite => HasDistrict && district.isHolySite;
    public bool HasContinent => continentId >= 0 && !string.IsNullOrWhiteSpace(continentName);
    public bool IsWaterTile => !isLand || isLake || isRiver || waterType != TileWaterType.None;

    /// <summary>
    /// True when this tile is an ocean/seas tile that has a meaningful underwater floor biome
    /// (AbyssalPlains, Trench, etc.) distinct from the plain Ocean default.
    /// </summary>
    public bool IsUnderwaterTile => !isLand && underwaterBiome != biome;

    /// <summary>
    /// True when this ocean tile has an underwater improvement (e.g. Fishing Net, Deep Sea Mine).
    /// </summary>
    public bool HasUnderwaterImprovement => HasImprovement && improvement is ImprovementData imp && imp.isUnderwaterImprovement;

    /// <summary>
    /// True when this tile has an orbital improvement (e.g. Space Station, Satellite Array).
    /// </summary>
    public bool HasOrbitalImprovement => HasImprovement && improvement is ImprovementData imp2 && imp2.isOrbitalImprovement;

    /// <summary>
    /// True when this ocean tile has an underwater district (e.g. Marine Research Station).
    /// </summary>
    public bool HasUnderwaterDistrict => HasDistrict && district is DistrictData dist && dist.isUnderwaterDistrict;
    public bool HasReligion
    {
        get
        {
            if (TileSystem.Instance == null) return false;
            // Without tile index here, callers should check via TileSystem APIs directly.
            return false;
        }
    }

    // Local yield bonus aggregator
    private struct YieldAgg { public int foodAdd, productionAdd, goldAdd, scienceAdd, cultureAdd, faithAdd, policyAdd; public float foodPct, productionPct, goldPct, sciencePct, culturePct, faithPct, policyPct; }
    private static bool MatchesRequirement(BoolRequirement requirement, bool value)
    {
        return requirement switch
        {
            BoolRequirement.MustBeTrue => value,
            BoolRequirement.MustBeFalse => !value,
            _ => true,
        };
    }

    private static bool MatchesTileYieldBonus(HexTileData tile, TileYieldBonus bonus, int planetIndex = -1)
    {
        if (tile == null || bonus == null) return false;
        if (bonus.useBiomeFilter && tile.biome != bonus.biome) return false;
        if (!MatchesRequirement(bonus.hillRequirement, tile.isHill)) return false;
        if (!MatchesRequirement(bonus.mountainRequirement, tile.isMountain)) return false;
        if (!MatchesRequirement(bonus.landRequirement, tile.isLand)) return false;
        if (!MatchesRequirement(bonus.waterRequirement, tile.IsWaterTile)) return false;
        if (!MatchesRequirement(bonus.improvementRequirement, tile.HasImprovement)) return false;
        if (!MatchesRequirement(bonus.districtRequirement, tile.HasDistrict)) return false;
        if (bonus.useImprovementFilter)
        {
            if (tile.improvement == null) return false;
            if (tile.improvement != bonus.improvement) return false;
        }
        if (bonus.useDistrictFilter)
        {
            if (tile.district == null) return false;
            if (tile.district != bonus.district) return false;
        }
        if (bonus.useResourceFilter)
        {
            if (tile.resource == null) return false;
            if (tile.resource != bonus.resource) return false;
        }
        if (bonus.useSeasonFilter)
        {
            if (bonus.seasons == null || bonus.seasons.Length == 0) return false;
            bool matched = false;
            foreach (var s in bonus.seasons) { if (s == tile.season) { matched = true; break; } }
            if (!matched) return false;
        }
        if (!PlanetBonusFilterUtility.MatchesPlanetFilter(bonus.earthWorldScope, bonus.usePlanetFilter, bonus.planets, bonus.planetTypes, planetIndex))
            return false;
        return true;
    }

    private static YieldAgg AggregateReligionTileBonusesLocal(Civilization civ, HexTileData tile, int planetIndex = -1)
    {
        YieldAgg a = new YieldAgg();
        if (civ == null || tile == null) return a;

        foreach (var pantheonBonuses in civ.EnumeratePantheonBonuses())
        {
            if (pantheonBonuses?.tileYieldBonuses == null) continue;
            foreach (var b in pantheonBonuses.tileYieldBonuses)
            {
                if (!MatchesTileYieldBonus(tile, b, planetIndex)) continue;
                a.foodAdd += b.foodAdd; a.productionAdd += b.productionAdd; a.goldAdd += b.goldAdd;
                a.scienceAdd += b.scienceAdd; a.cultureAdd += b.cultureAdd; a.faithAdd += b.faithAdd; a.policyAdd += b.policyPointsAdd;
                a.foodPct += b.foodPct; a.productionPct += b.productionPct; a.goldPct += b.goldPct;
                a.sciencePct += b.sciencePct; a.culturePct += b.culturePct; a.faithPct += b.faithPct; a.policyPct += b.policyPointsPct;
            }
        }

        foreach (var belief in civ.EnumerateActiveBeliefs())
        {
            if (belief?.tileYieldBonuses == null || !Civilization.IsBeliefSeasonActive(belief, tile.season)) continue;
            foreach (var b in belief.tileYieldBonuses)
            {
                if (!MatchesTileYieldBonus(tile, b, planetIndex)) continue;
                a.foodAdd += b.foodAdd; a.productionAdd += b.productionAdd; a.goldAdd += b.goldAdd;
                a.scienceAdd += b.scienceAdd; a.cultureAdd += b.cultureAdd; a.faithAdd += b.faithAdd; a.policyAdd += b.policyPointsAdd;
                a.foodPct += b.foodPct; a.productionPct += b.productionPct; a.goldPct += b.goldPct;
                a.sciencePct += b.sciencePct; a.culturePct += b.culturePct; a.faithPct += b.faithPct; a.policyPct += b.policyPointsPct;
            }
        }

        return a;
    }

    /// <summary>
    /// Returns the effective tile yields after applying pantheon/belief tile bonuses for the given civilization.
    /// </summary>
    public static TileYield GetTotalYieldWithReligion(Civilization civ, HexTileData tile, int planetIndex = -1)
    {
        if (tile == null) return default;
        var baseYield = tile.GetTotalYield();
        var agg = AggregateReligionTileBonusesLocal(civ, tile, planetIndex);
        TileYield y = new TileYield();
        y.Food = Mathf.RoundToInt((baseYield.Food + agg.foodAdd) * (1f + agg.foodPct));
        y.Production = Mathf.RoundToInt((baseYield.Production + agg.productionAdd) * (1f + agg.productionPct));
        y.Gold = Mathf.RoundToInt((baseYield.Gold + agg.goldAdd) * (1f + agg.goldPct));
        y.Science = Mathf.RoundToInt((baseYield.Science + agg.scienceAdd) * (1f + agg.sciencePct));
        y.Culture = Mathf.RoundToInt((baseYield.Culture + agg.cultureAdd) * (1f + agg.culturePct));
        y.Faith = Mathf.RoundToInt((baseYield.Faith + agg.faithAdd) * (1f + agg.faithPct));
        y.Policy = Mathf.RoundToInt((baseYield.Policy + agg.policyAdd) * (1f + agg.policyPct));
        return y;
    }

    private static int ResolveTilePlanetIndex(HexTileData tile)
    {
        if (tile == null)
            return -1;

        if (tile.controllingCity != null)
            return tile.controllingCity.planetIndex;

        if (tile.improvementInstanceObject != null)
        {
            var instance = tile.improvementInstanceObject.GetComponent<ImprovementInstance>();
            if (instance != null)
                return instance.PlanetIndex;
        }

        return -1;
    }

    private static YieldAgg AggregateImprovementBonusesLocal(Civilization civ, ImprovementData imp, int planetIndex = -1)
    {
        YieldAgg a = new YieldAgg(); if (civ == null || imp == null) return a;
        void Accumulate(ImprovementYieldBonus[] bonuses)
        {
            if (bonuses == null) return;
            foreach (var b in bonuses)
            {
                if (b == null) continue;
                bool targetMatches=ImprovementBonusFilterUtility.Matches(imp,b.improvement,b.agriculturalOnly);
                if (!targetMatches || !PlanetBonusFilterUtility.MatchesPlanetFilter(b.earthWorldScope,b.usePlanetFilter,b.planets,b.planetTypes,planetIndex)) continue;
                a.foodAdd+=b.foodAdd; a.productionAdd+=b.productionAdd; a.goldAdd+=b.goldAdd; a.scienceAdd+=b.scienceAdd; a.cultureAdd+=b.cultureAdd; a.faithAdd+=b.faithAdd; a.policyAdd+=b.policyPointsAdd;
                a.foodPct+=b.foodPct; a.productionPct+=b.productionPct; a.goldPct+=b.goldPct; a.sciencePct+=b.sciencePct; a.culturePct+=b.culturePct; a.faithPct+=b.faithPct; a.policyPct+=b.policyPointsPct;
            }
        }
        Accumulate(civ.civData?.improvementBonuses);
        if (civ.activeLegacies != null) foreach (var legacy in civ.activeLegacies) Accumulate(legacy?.improvementBonuses);
        if (civ.researchedTechs != null)
            foreach (var t in civ.researchedTechs)
            {
                if (t?.improvementBonuses == null) continue;
                foreach (var b in t.improvementBonuses)
                    if (b != null && ImprovementBonusFilterUtility.Matches(imp, b.improvement, b.agriculturalOnly) && PlanetBonusFilterUtility.MatchesPlanetFilter(b.earthWorldScope, b.usePlanetFilter, b.planets, b.planetTypes, planetIndex))
                    {
                        a.foodAdd += b.foodAdd; a.productionAdd += b.productionAdd; a.goldAdd += b.goldAdd;
                        a.scienceAdd += b.scienceAdd; a.cultureAdd += b.cultureAdd; a.faithAdd += b.faithAdd; a.policyAdd += b.policyPointsAdd;
                        a.foodPct += b.foodPct; a.productionPct += b.productionPct; a.goldPct += b.goldPct;
                        a.sciencePct += b.sciencePct; a.culturePct += b.culturePct; a.faithPct += b.faithPct; a.policyPct += b.policyPointsPct;
                    }
            }
        if (civ.researchedCultures != null)
            foreach (var c in civ.researchedCultures)
            {
                if (c?.improvementBonuses == null) continue;
                foreach (var b in c.improvementBonuses)
                    if (b != null && ImprovementBonusFilterUtility.Matches(imp, b.improvement, b.agriculturalOnly) && PlanetBonusFilterUtility.MatchesPlanetFilter(b.earthWorldScope, b.usePlanetFilter, b.planets, b.planetTypes, planetIndex))
                    {
                        a.foodAdd += b.foodAdd; a.productionAdd += b.productionAdd; a.goldAdd += b.goldAdd;
                        a.scienceAdd += b.scienceAdd; a.cultureAdd += b.cultureAdd; a.faithAdd += b.faithAdd; a.policyAdd += b.policyPointsAdd;
                        a.foodPct += b.foodPct; a.productionPct += b.productionPct; a.goldPct += b.goldPct;
                        a.sciencePct += b.sciencePct; a.culturePct += b.culturePct; a.faithPct += b.faithPct; a.policyPct += b.policyPointsPct;
                    }
            }
        foreach (var pantheonBonuses in civ.EnumeratePantheonBonuses())
        {
            if (pantheonBonuses?.improvementBonuses == null) continue;
            foreach (var b in pantheonBonuses.improvementBonuses)
                if (b != null && ImprovementBonusFilterUtility.Matches(imp, b.improvement, b.agriculturalOnly) && PlanetBonusFilterUtility.MatchesPlanetFilter(b.earthWorldScope, b.usePlanetFilter, b.planets, b.planetTypes, planetIndex))
                {
                    a.foodAdd += b.foodAdd; a.productionAdd += b.productionAdd; a.goldAdd += b.goldAdd;
                    a.scienceAdd += b.scienceAdd; a.cultureAdd += b.cultureAdd; a.faithAdd += b.faithAdd; a.policyAdd += b.policyPointsAdd;
                    a.foodPct += b.foodPct; a.productionPct += b.productionPct; a.goldPct += b.goldPct;
                    a.sciencePct += b.sciencePct; a.culturePct += b.culturePct; a.faithPct += b.faithPct; a.policyPct += b.policyPointsPct;
                }
        }
        foreach (var belief in civ.EnumerateActiveBeliefs())
        {
            if (belief?.improvementBonuses == null) continue;
            foreach (var b in belief.improvementBonuses)
                if (b != null && ImprovementBonusFilterUtility.Matches(imp, b.improvement, b.agriculturalOnly) && PlanetBonusFilterUtility.MatchesPlanetFilter(b.earthWorldScope, b.usePlanetFilter, b.planets, b.planetTypes, planetIndex))
                {
                    a.foodAdd += b.foodAdd; a.productionAdd += b.productionAdd; a.goldAdd += b.goldAdd;
                    a.scienceAdd += b.scienceAdd; a.cultureAdd += b.cultureAdd; a.faithAdd += b.faithAdd; a.policyAdd += b.policyPointsAdd;
                    a.foodPct += b.foodPct; a.productionPct += b.productionPct; a.goldPct += b.goldPct;
                    a.sciencePct += b.sciencePct; a.culturePct += b.culturePct; a.faithPct += b.faithPct; a.policyPct += b.policyPointsPct;
                }
        }
        return a;
    }

    private static YieldAgg AggregateGenericBonusesLocal(Civilization civ, ScriptableObject target)
    {
        YieldAgg a = new YieldAgg(); if (civ == null || target == null) return a;
        if (civ.researchedTechs != null)
            foreach (var t in civ.researchedTechs)
            {
                if (t?.genericYieldBonuses == null) continue;
                foreach (var b in t.genericYieldBonuses)
                    if (b != null && b.target == target)
                    {
                        a.foodAdd += b.foodAdd; a.productionAdd += b.productionAdd; a.goldAdd += b.goldAdd;
                        a.scienceAdd += b.scienceAdd; a.cultureAdd += b.cultureAdd; a.faithAdd += b.faithAdd;
                        a.foodPct += b.foodPct; a.productionPct += b.productionPct; a.goldPct += b.goldPct;
                        a.sciencePct += b.sciencePct; a.culturePct += b.culturePct; a.faithPct += b.faithPct;
                    }
            }
        if (civ.researchedCultures != null)
            foreach (var c in civ.researchedCultures)
            {
                if (c?.genericYieldBonuses == null) continue;
                foreach (var b in c.genericYieldBonuses)
                    if (b != null && b.target == target)
                    {
                        a.foodAdd += b.foodAdd; a.productionAdd += b.productionAdd; a.goldAdd += b.goldAdd;
                        a.scienceAdd += b.scienceAdd; a.cultureAdd += b.cultureAdd; a.faithAdd += b.faithAdd;
                        a.foodPct += b.foodPct; a.productionPct += b.productionPct; a.goldPct += b.goldPct;
                        a.sciencePct += b.sciencePct; a.culturePct += b.culturePct; a.faithPct += b.faithPct;
                    }
            }
        return a;
    }

    /// <summary>
    /// Read-only breakdown of what the improvement on this tile contributes per turn: its base data, the owner's
    /// improvement bonuses, the labor multiplier and installed upgrades. GetTotalYield adds <see cref="ImprovementYieldBreakdown.Total"/>,
    /// so anything that displays these numbers shows exactly what gameplay uses. Calling this awards nothing.
    /// </summary>
    public ImprovementYieldBreakdown GetImprovementYieldBreakdown()
    {
        var result = new ImprovementYieldBreakdown { LaborMultiplier = 1f };
        if (!HasImprovement) return result;

        result.HasImprovement = true;
        result.DisasterDamaged = isDisasterDamaged;
        result.Base = new TileYield
        {
            Food = improvement.foodPerTurn,
            Production = improvement.productionPerTurn,
            Gold = improvement.goldPerTurn,
            Science = improvement.sciencePerTurn,
            Culture = improvement.culturePerTurn,
            Policy = improvement.policyPointsPerTurn,
            Faith = improvement.faithPerTurn
        };

        int f = result.Base.Food;
        int p = result.Base.Production;
        int g = result.Base.Gold;
        int s = result.Base.Science;
        int c = result.Base.Culture;
        int pol = result.Base.Policy;
        int fa = result.Base.Faith;

        if (HasOwner)
        {
            int planetIndex = ResolveTilePlanetIndex(this);
            var agg = AggregateImprovementBonusesLocal(owner, improvement, planetIndex);
            f = Mathf.RoundToInt((f + agg.foodAdd) * (1f + agg.foodPct));
            p = Mathf.RoundToInt((p + agg.productionAdd) * (1f + agg.productionPct));
            g = Mathf.RoundToInt((g + agg.goldAdd) * (1f + agg.goldPct));
            s = Mathf.RoundToInt((s + agg.scienceAdd) * (1f + agg.sciencePct));
            c = Mathf.RoundToInt((c + agg.cultureAdd) * (1f + agg.culturePct));
            pol = Mathf.RoundToInt((pol + agg.policyAdd) * (1f + agg.policyPct));
            fa = Mathf.RoundToInt((fa + agg.faithAdd) * (1f + agg.faithPct));
        }
        result.WithBonuses = new TileYield { Food = f, Production = p, Gold = g, Science = s, Culture = c, Policy = pol, Faith = fa };

        var laborInstance = improvementInstanceObject != null ? improvementInstanceObject.GetComponent<ImprovementInstance>() : null;
        if (laborInstance != null && laborInstance.currentLaborType != null)
            result.LaborMultiplier = laborInstance.currentLaborType.outputMultiplier;

        result.AfterLabor = new TileYield
        {
            Food = Mathf.RoundToInt(f * result.LaborMultiplier),
            Production = Mathf.RoundToInt(p * result.LaborMultiplier),
            Gold = Mathf.RoundToInt(g * result.LaborMultiplier),
            Science = Mathf.RoundToInt(s * result.LaborMultiplier),
            Culture = Mathf.RoundToInt(c * result.LaborMultiplier),
            Policy = Mathf.RoundToInt(pol * result.LaborMultiplier),
            Faith = Mathf.RoundToInt(fa * result.LaborMultiplier)
        };

        if (builtUpgrades != null && builtUpgrades.Count > 0 && improvement.availableUpgrades != null)
        {
            foreach (var built in builtUpgrades)
            {
                if (string.IsNullOrEmpty(built)) continue;
                var found = System.Array.Find(improvement.availableUpgrades, u => u != null && (!string.IsNullOrEmpty(u.upgradeId) ? u.upgradeId == built : u.upgradeName == built));
                if (found == null) continue;
                result.Upgrades.Food += found.additionalFood;
                result.Upgrades.Production += found.additionalProduction;
                result.Upgrades.Gold += found.additionalGold;
                result.Upgrades.Science += found.additionalScience;
                result.Upgrades.Culture += found.additionalCulture;
                result.Upgrades.Policy += found.additionalPolicyPoints;
                result.Upgrades.Faith += found.additionalFaith;
            }
        }

        // A disaster-damaged improvement yields nothing until repaired.
        if (!isDisasterDamaged)
        {
            result.Total = new TileYield
            {
                Food = result.AfterLabor.Food + result.Upgrades.Food,
                Production = result.AfterLabor.Production + result.Upgrades.Production,
                Gold = result.AfterLabor.Gold + result.Upgrades.Gold,
                Science = result.AfterLabor.Science + result.Upgrades.Science,
                Culture = result.AfterLabor.Culture + result.Upgrades.Culture,
                Policy = result.AfterLabor.Policy + result.Upgrades.Policy,
                Faith = result.AfterLabor.Faith + result.Upgrades.Faith
            };
        }

        return result;
    }

    /// <summary>
    /// Total effective yield after improvements, resource, and season.
    /// You can call this per-turn in your city/civ income loops.
    /// </summary>
    public TileYield GetTotalYield()
    {
        var y = new TileYield
        {
            Food = Mathf.RoundToInt(food * seasonalYieldModifier),
            Production = Mathf.RoundToInt(production * seasonalYieldModifier),
            Gold = Mathf.RoundToInt(gold * seasonalYieldModifier),
            Science = Mathf.RoundToInt(science * seasonalYieldModifier),
            Culture = Mathf.RoundToInt(culture * seasonalYieldModifier),
            Policy = Mathf.RoundToInt(policyPointYield * seasonalYieldModifier),
            Faith = Mathf.RoundToInt(faithYield * seasonalYieldModifier)
        };

        if (HasOwner)
        {
            int planetIndex = ResolveTilePlanetIndex(this);
            var tileAgg = AggregateReligionTileBonusesLocal(owner, this, planetIndex);
            y.Food = Mathf.RoundToInt((y.Food + tileAgg.foodAdd) * (1f + tileAgg.foodPct));
            y.Production = Mathf.RoundToInt((y.Production + tileAgg.productionAdd) * (1f + tileAgg.productionPct));
            y.Gold = Mathf.RoundToInt((y.Gold + tileAgg.goldAdd) * (1f + tileAgg.goldPct));
            y.Science = Mathf.RoundToInt((y.Science + tileAgg.scienceAdd) * (1f + tileAgg.sciencePct));
            y.Culture = Mathf.RoundToInt((y.Culture + tileAgg.cultureAdd) * (1f + tileAgg.culturePct));
            y.Policy = Mathf.RoundToInt((y.Policy + tileAgg.policyAdd) * (1f + tileAgg.policyPct));
            y.Faith = Mathf.RoundToInt((y.Faith + tileAgg.faithAdd) * (1f + tileAgg.faithPct));
        }

        // Improvement, labor and upgrade yields come from the same calculation the improvement panel displays.
        var improvementYield = GetImprovementYieldBreakdown();
        y.Food += improvementYield.Total.Food;
        y.Production += improvementYield.Total.Production;
        y.Gold += improvementYield.Total.Gold;
        y.Science += improvementYield.Total.Science;
        y.Culture += improvementYield.Total.Culture;
        y.Policy += improvementYield.Total.Policy;
        y.Faith += improvementYield.Total.Faith;

        if (HasResource)
        {
            y.Food += resource.foodPerTurn;
            y.Production += resource.productionPerTurn;
            y.Gold += resource.goldPerTurn;
            y.Science += resource.sciencePerTurn;
            y.Culture += resource.culturePerTurn;
            y.Policy += resource.policyPointsPerTurn;
            y.Faith += resource.faithPerTurn;
        }
        
        if (HasDistrict)
        {
            int f = district.baseFood;
            int p = district.baseProduction;
            int g = district.baseGold;
            int s = district.baseScience;
            int c = district.baseCulture;
            int fa = district.baseFaith;

            if (HasOwner)
            {
                var agg = AggregateGenericBonusesLocal(owner, district);
                f = Mathf.RoundToInt((f + agg.foodAdd) * (1f + agg.foodPct));
                p = Mathf.RoundToInt((p + agg.productionAdd) * (1f + agg.productionPct));
                g = Mathf.RoundToInt((g + agg.goldAdd) * (1f + agg.goldPct));
                s = Mathf.RoundToInt((s + agg.scienceAdd) * (1f + agg.sciencePct));
                c = Mathf.RoundToInt((c + agg.cultureAdd) * (1f + agg.culturePct));
                fa = Mathf.RoundToInt((fa + agg.faithAdd) * (1f + agg.faithPct));
            }

            y.Food += f;
            y.Production += p;
            y.Gold += g;
            y.Science += s;
            y.Culture += c;
            y.Faith += fa;
            
            // Apply adjacency bonuses if this is a Holy Site
            if (HasHolySite)
            {
                // Dominant religion is managed by TileSystem; if needed, retrieve via owning systems using tile index.
                // Placeholder hook remains for future belief-based bonuses.
            }
        }

        return y;
    }

    // --- Defense modifiers applied by improvements/upgrades (UNIFIED) ---
    // Unified fields apply to all unit types.
    [Tooltip("Flat defense added to units on this tile by built upgrades")]
    public int improvementDefenseAdd = 0;
    [Tooltip("Percent multiplier applied to unit defense on this tile by built upgrades (0.25 = +25%)")]
    public float improvementDefensePct = 0f;

    /// <summary>
    /// Recomputes the tile's aggregated defense modifiers from its builtUpgrades list and improvement.availableUpgrades.
    /// Call this after building an upgrade or during load rehydration.
    /// </summary>
    public void RecomputeImprovementDefenseAggregates()
    {
        improvementDefenseAdd = 0;
        improvementDefensePct = 0f;

        if (improvement == null || builtUpgrades == null || builtUpgrades.Count == 0) return;

        foreach (var built in builtUpgrades)
        {
            var found = System.Array.Find(improvement.availableUpgrades, u => (!string.IsNullOrEmpty(u.upgradeId) ? u.upgradeId == built : u.upgradeName == built));
            if (found == null) continue;

            improvementDefenseAdd += found.defenseAdd;
            improvementDefensePct += found.defensePct;
        }
    }
}

/// <summary>
/// Simple struct to carry yields around.
/// </summary>
public struct TileYield
{
    public int Food;
    public int Production;
    public int Gold;
    public int Science;
    public int Culture;
    public int Policy;
    public int Faith;
}

/// <summary>Per-turn contribution of a tile's improvement, split into the stages gameplay applies.</summary>
public struct ImprovementYieldBreakdown
{
    public bool HasImprovement;
    /// <summary>True when disaster damage is suppressing the improvement; <see cref="Total"/> is then zero.</summary>
    public bool DisasterDamaged;
    /// <summary>Yields written on the improvement's data asset.</summary>
    public TileYield Base;
    /// <summary>Base yields after the owner's improvement bonuses.</summary>
    public TileYield WithBonuses;
    public float LaborMultiplier;
    /// <summary><see cref="WithBonuses"/> scaled by the labor multiplier.</summary>
    public TileYield AfterLabor;
    /// <summary>Flat yields added by installed upgrades (not scaled by labor).</summary>
    public TileYield Upgrades;
    /// <summary>What the improvement actually adds to the tile each turn.</summary>
    public TileYield Total;
}
