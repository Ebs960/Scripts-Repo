using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// Manages unit vision and fog of war revelation.
/// Tracks all units and cities, computes visible tiles, and updates TileSystem fog.
/// 
/// Call UpdateVisionForCiv() when:
/// - A unit moves
/// - A unit is created/destroyed
/// - A city is founded/captured
/// - At the start of each turn
/// </summary>
public class UnitVisionManager : MonoBehaviour, ISaveGameParticipant
{
    public static UnitVisionManager Instance { get; private set; }
    
    [Header("Settings")]
    [Tooltip("Default sight range for units without explicit sightRange")]
    [SerializeField] private int defaultSightRange = 2;
    
    [Tooltip("Sight range bonus for units on hills")]
    [SerializeField] private int hillSightBonus = 1;
    
    [Tooltip("Sight range for cities")]
    [SerializeField] private int citySightRange = 3;
    
    [Tooltip("Update vision automatically each frame (disable for manual control)")]
    [SerializeField] private bool autoUpdateVision = false;
    
    [Tooltip("Planet index this manager is for")]
    [SerializeField] private int planetIndex = 0;
    public int PlanetIndex => planetIndex;
    
    // Cached references
    private TileSystem tileSystem;
    private HexGrid grid;
    
    // Per-civilization visible tiles (computed each update)
    private Dictionary<int, HashSet<int>> civVisibleTiles = new Dictionary<int, HashSet<int>>();
    
    // Reusable collections to avoid GC
    private HashSet<int> tempVisibleSet = new HashSet<int>();
    private List<int> neighborsBuffer = new List<int>();
    private readonly Dictionary<int, int> automaticVisionSignatures = new Dictionary<int, int>();
    private TileSystem fogEventTileSystem;
    private float nextTerrainVisionRefresh;
    private const float TerrainVisionRefreshInterval = 0.5f;

    /// <summary>
    /// Fog/ownership systems identify civilizations by their stable per-session map actor slot
    /// (Civilization.MapActorSlot), NOT by CivilizationManager's mutable registration-order index.
    /// The name is kept for source compatibility with the many existing call sites that use it to
    /// index fog/vision arrays; it no longer returns a value that shifts when another civ is eliminated.
    /// </summary>
    public static int GetCivIndex(Civilization civ)
    {
        if (civ == null || CivilizationManager.Instance == null) return -1;
        return civ.MapActorSlot;
    }
    
    void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else if (Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        SaveGameRegistry.Register(this);
    }

    void OnDestroy() => SaveGameRegistry.Unregister(this);

    [System.Serializable]
    private sealed class ExploredTiles
    {
        public int planet, civ;
        public string tiles;
    }

    [System.Serializable]
    private sealed class ExploredMaps
    {
        public List<ExploredTiles> maps = new List<ExploredTiles>();
    }

    public string SaveKey => "explored-map";

    /// <summary>What each civilization has explored. Without it a loaded game would be under clouds again.</summary>
    public string CaptureStateJson()
    {
        var save = new ExploredMaps();
        var civs = CivilizationManager.Instance?.GetAllCivs();
        if (civs != null && GameManager.Instance != null)
            foreach (int planet in GameManager.Instance.GetPlanetData().Keys)
            {
                var tiles = TileSystem.GetForPlanet(planet);
                if (tiles == null) continue;
                foreach (var civ in civs)
                {
                    string packed = civ != null ? tiles.ExportExplored(civ.MapActorSlot) : null;
                    if (packed != null) save.maps.Add(new ExploredTiles { planet = planet, civ = civ.MapActorSlot, tiles = packed });
                }
            }
        return JsonUtility.ToJson(save);
    }

    public void RestoreStateJson(string json)
    {
        var save = string.IsNullOrEmpty(json) ? null : JsonUtility.FromJson<ExploredMaps>(json);
        if (save?.maps == null) return;
        foreach (var map in save.maps)
            TileSystem.GetForPlanet(map.planet)?.ImportExplored(map.civ, map.tiles);
    }
    
    void Start()
    {
        FindReferences();
    }

    void OnEnable()
    {
        if (TurnManager.Instance != null)
        {
            TurnManager.Instance.OnTurnChanged += HandleTurnChanged;
        }
        BindFogEvents();
    }

    void OnDisable()
    {
        if (TurnManager.Instance != null)
        {
            TurnManager.Instance.OnTurnChanged -= HandleTurnChanged;
        }
        if (fogEventTileSystem != null)
        {
            fogEventTileSystem.OnFogChanged -= HandleFogChanged;
            fogEventTileSystem.OnMergedFogRebuilt -= HandleMergedFogRebuilt;
            fogEventTileSystem = null;
        }
    }

    private void HandleTurnChanged(Civilization civ, int round)
    {
        // Update vision for the civ whose turn it is
        // Note: This runs after civ.BeginTurn() is called, so unit positions are updated.
        // One full recompute per civilization turn also absorbs any terrain change.
        UpdateVisionForCiv(GetCivIndex(civ), true);
    }
    
    void Update()
    {
        EnsureActivePlanetReferences();

        if (autoUpdateVision && tileSystem != null && tileSystem.isReady)
        {
            // Update vision for local player
            int localCiv = tileSystem.localPlayerCivId;
            if (localCiv >= 0)
            {
                int signature = ComputeVisionSourceSignature(localCiv);
                bool terrainRefreshDue = Time.unscaledTime >= nextTerrainVisionRefresh;
                if (terrainRefreshDue)
                    nextTerrainVisionRefresh = Time.unscaledTime + TerrainVisionRefreshInterval;
                if (terrainRefreshDue ||
                    !automaticVisionSignatures.TryGetValue(localCiv, out int previous) ||
                    previous != signature)
                    UpdateVisionForCiv(localCiv, terrainRefreshDue);
            }
        }
    }
    
    private void FindReferences()
    {
        var previousTiles = tileSystem;
        var previousGrid = grid;
        // Prefer the currently active planet when available
        if (GameManager.Instance != null)
        {
            planetIndex = GameManager.Instance.currentPlanetIndex;
        }

        tileSystem = TileSystem.GetForPlanet(planetIndex);
        grid = null;
        
        if (GameManager.Instance != null)
        {
            var planetGen = GameManager.Instance.GetPlanetGenerator(planetIndex);
            if (planetGen != null)
            {
                grid = planetGen.Grid;
            }
        }
        
        if (grid == null)
        {
            foreach (var planetGen in FindObjectsByType<PlanetGenerator>())
            {
                if (planetGen.planetIndex != planetIndex || planetGen.Grid == null) continue;
                grid = planetGen.Grid;
                break;
            }
        }
        if (previousTiles != tileSystem || previousGrid != grid)
        {
            civVisibleTiles.Clear();
            ClearVisionStates();
            automaticVisionSignatures.Clear();
            if (fogEventTileSystem != null)
            {
                fogEventTileSystem.OnFogChanged -= HandleFogChanged;
                fogEventTileSystem.OnMergedFogRebuilt -= HandleMergedFogRebuilt;
            }
            fogEventTileSystem = null;
            BindFogEvents();
        }
    }
    
    // ── Incremental vision tracking ──
    // Every vision source (unit, band, city) owns a contribution: the tiles it currently reveals.
    // A per-tile reference count records how many contributions see each tile, so overlapping
    // vision is handled naturally and a moving unit only touches the tiles entering or leaving
    // its own range.

    private sealed class VisionContribution
    {
        public int tile = -1;
        public int range = -1;
        public int pass;
        public readonly List<int> tiles = new List<int>(32);
    }

    private sealed class SourceComparer : IEqualityComparer<Object>
    {
        public bool Equals(Object x, Object y) => ReferenceEquals(x, y);
        public int GetHashCode(Object obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
    }

    private sealed class CivVisionState
    {
        public readonly Dictionary<Object, VisionContribution> contributions =
            new Dictionary<Object, VisionContribution>(new SourceComparer());
        public readonly HashSet<int> visible = new HashSet<int>();
        public int[] refCounts;
        public TileSystem tiles;
        public int fogGeneration = -1;
        public bool fogApplied;
    }

    private readonly Dictionary<int, CivVisionState> visionStates = new Dictionary<int, CivVisionState>();
    private readonly Stack<VisionContribution> contributionPool = new Stack<VisionContribution>();
    private readonly List<int> enteredBuffer = new List<int>(64);
    private readonly List<int> leftBuffer = new List<int>(64);
    private readonly List<Object> staleSourceBuffer = new List<Object>(8);
    private int visionPass;

    /// <summary>Diagnostics: contributions recomputed vs sources found unchanged.</summary>
    public static long ContributionUpdates, ContributionSkips, FullVisionRebuilds;

    /// <summary>
    /// Update fog of war visibility for a specific civilization. Only vision sources that moved,
    /// appeared, disappeared or changed sight range are recomputed.
    /// </summary>
    public void UpdateVisionForCiv(int civId) => UpdateVisionForCiv(civId, false);

    /// <summary>
    /// Update fog of war visibility for a specific civilization.
    /// <paramref name="fullRebuild"/> discards the tracked contributions and recomputes every
    /// source, which also picks up terrain changes that alter line of sight.
    /// </summary>
    public void UpdateVisionForCiv(int civId, bool fullRebuild)
    {
        EnsureActivePlanetReferences();

        if (tileSystem == null || !tileSystem.isReady)
        {
            FindReferences();
            if (tileSystem == null || !tileSystem.isReady) return;
        }
        
        if (grid == null || !grid.IsBuilt)
        {
            FindReferences();
            if (grid == null || !grid.IsBuilt) return;
        }

        // Get civ (needed for units + cities)
        var civ = GetCivilization(civId);
        if (civ == null) return;

        if (!visionStates.TryGetValue(civId, out var state))
            visionStates.Add(civId, state = new CivVisionState());

        int tileCount = grid.TileCount;
        if (state.refCounts == null || state.refCounts.Length != tileCount || state.tiles != tileSystem)
        {
            state.refCounts = new int[tileCount];
            state.tiles = tileSystem;
            fullRebuild = true;
        }

        if (fullRebuild)
        {
            foreach (var contribution in state.contributions.Values) RecycleContribution(contribution);
            state.contributions.Clear();
            state.visible.Clear();
            System.Array.Clear(state.refCounts, 0, state.refCounts.Length);
            FullVisionRebuilds++;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            PerformanceBenchmarkRunner.RecordVisionRebuild();
#endif
        }

        enteredBuffer.Clear();
        leftBuffer.Clear();
        int pass = ++visionPass;

        // === Civ5-style vision: each individual unit provides vision ===
        var units = WorldSpatialIndex.Units.GetAll(planetIndex);
        for (int i = 0; i < units.Count; i++)
        {
            var unit = units[i];
            if (unit == null || unit.owner != civ) continue;
            if (unit.currentTileIndex < 0) continue;
            // Packed army members are hidden behind their representative and add no vision.
            if (unit is CombatUnit && !unit.gameObject.activeSelf) continue;

            int sightRange = GetCachedUnitSightRange(unit);
            if (IsOnHill(unit.currentTileIndex)) sightRange += hillSightBonus;
            ReconcileContribution(state, unit, unit.currentTileIndex, sightRange, pass);
        }

        // Bands provide their own vision; invisible garrison units do not.
        if (civ.bands != null)
        {
            foreach (var band in civ.bands)
            {
                if (band == null || band.Data == null || band.PlanetIndex != planetIndex || band.CurrentTileIndex < 0) continue;
                ReconcileContribution(state, band, band.CurrentTileIndex, Mathf.Max(0, band.Data.visionRange), pass);
            }
        }

        // Cities
        if (civ.cities != null)
        {
            foreach (var city in civ.cities)
            {
                if (city == null) continue;
                if (city.planetIndex != planetIndex) continue;
                if (city.centerTileIndex >= 0)
                    ReconcileContribution(state, city, city.centerTileIndex, citySightRange, pass);
            }
        }

        // Sources that no longer exist (destroyed, captured, left the planet) stop contributing.
        staleSourceBuffer.Clear();
        foreach (var kv in state.contributions)
            if (kv.Value.pass != pass) staleSourceBuffer.Add(kv.Key);
        for (int i = 0; i < staleSourceBuffer.Count; i++)
        {
            var contribution = state.contributions[staleSourceBuffer[i]];
            RetractContribution(state, contribution);
            state.contributions.Remove(staleSourceBuffer[i]);
            RecycleContribution(contribution);
        }
        staleSourceBuffer.Clear();

        // Apply to TileSystem: the whole set when the applied fog cannot be trusted, otherwise
        // just the tiles that changed. Both paths update the GPU overlay's dirty-tile set.
        bool fogTrusted = state.fogApplied && state.fogGeneration == tileSystem.FogGeneration;
        if (fullRebuild || !fogTrusted)
            tileSystem.ApplyVisionHashSet(civId, state.visible);
        else if (enteredBuffer.Count > 0 || leftBuffer.Count > 0 || tileSystem.HasTransientReveals(civId))
            tileSystem.ApplyVisionDelta(civId, enteredBuffer, leftBuffer, state.visible);
        state.fogApplied = tileSystem.enableFogOfWar;
        state.fogGeneration = tileSystem.FogGeneration;

        enteredBuffer.Clear();
        leftBuffer.Clear();

        // The live set doubles as the query cache.
        civVisibleTiles[civId] = state.visible;
        automaticVisionSignatures[civId] = ComputeVisionSourceSignature(civId);
    }

    private void ReconcileContribution(CivVisionState state, Object source, int tile, int range, int pass)
    {
        if (!state.contributions.TryGetValue(source, out var contribution))
        {
            contribution = contributionPool.Count > 0 ? contributionPool.Pop() : new VisionContribution();
            state.contributions.Add(source, contribution);
        }
        contribution.pass = pass;
        if (contribution.tile == tile && contribution.range == range)
        {
            ContributionSkips++;
            return;
        }

        RetractContribution(state, contribution);
        contribution.tile = tile;
        contribution.range = range;
        CollectVisibleTilesInRange(tile, range, contribution.tiles);

        var refCounts = state.refCounts;
        var tiles = contribution.tiles;
        for (int i = 0; i < tiles.Count; i++)
        {
            int t = tiles[i];
            if (refCounts[t]++ != 0) continue;
            state.visible.Add(t);
            enteredBuffer.Add(t);
        }
        ContributionUpdates++;
    }

    private void RetractContribution(CivVisionState state, VisionContribution contribution)
    {
        var refCounts = state.refCounts;
        var tiles = contribution.tiles;
        for (int i = 0; i < tiles.Count; i++)
        {
            int t = tiles[i];
            if (--refCounts[t] != 0) continue;
            state.visible.Remove(t);
            leftBuffer.Add(t);
        }
        tiles.Clear();
    }

    private void RecycleContribution(VisionContribution contribution)
    {
        contribution.tiles.Clear();
        contribution.tile = -1;
        contribution.range = -1;
        contribution.pass = 0;
        if (contributionPool.Count < 512) contributionPool.Push(contribution);
    }

    private void ClearVisionStates()
    {
        foreach (var state in visionStates.Values)
            foreach (var contribution in state.contributions.Values)
                RecycleContribution(contribution);
        visionStates.Clear();
    }

    // Sight range walks every technology, policy and building bonus, so it is remembered on
    // the unit until its equipment, abilities, location, civilization or the world change.
    private int GetCachedUnitSightRange(BaseUnit unit)
    {
        if (unit.TryGetCachedSightRange(out int cached)) return cached;
        int range = GetUnitSightRange(unit);
        unit.StoreCachedSightRange(range);
        return range;
    }

    // Same traversal as AddVisibleTilesInRange, into a list owned by one contribution.
    private void CollectVisibleTilesInRange(int centerTile, int range, List<int> result)
    {
        result.Clear();
        if (grid == null || centerTile < 0 || centerTile >= grid.TileCount) return;

        result.Add(centerTile);
        if (range <= 0) return;

        bfsQueue.Clear();
        bfsVisited.Clear();
        bfsQueue.Enqueue((centerTile, 0));
        bfsVisited.Add(centerTile);

        while (bfsQueue.Count > 0)
        {
            var (currentTile, currentDist) = bfsQueue.Dequeue();
            if (currentDist >= range) continue;
            if (grid.neighbors == null || currentTile >= grid.neighbors.Length || grid.neighbors[currentTile] == null) continue;

            foreach (int neighbor in grid.neighbors[currentTile])
            {
                if (neighbor < 0 || neighbor >= grid.TileCount || !bfsVisited.Add(neighbor)) continue;
                result.Add(neighbor);

                // Mountains block vision beyond them
                if (!BlocksVision(neighbor))
                    bfsQueue.Enqueue((neighbor, currentDist + 1));
            }
        }
    }

    private void HandleFogChanged(int civId, List<int> tiles) =>
        automaticVisionSignatures.Remove(civId);

    private void HandleMergedFogRebuilt() => automaticVisionSignatures.Clear();

    private void BindFogEvents()
    {
        if (fogEventTileSystem == tileSystem) return;
        if (fogEventTileSystem != null)
        {
            fogEventTileSystem.OnFogChanged -= HandleFogChanged;
            fogEventTileSystem.OnMergedFogRebuilt -= HandleMergedFogRebuilt;
        }
        fogEventTileSystem = tileSystem;
        if (fogEventTileSystem != null)
        {
            fogEventTileSystem.OnFogChanged += HandleFogChanged;
            fogEventTileSystem.OnMergedFogRebuilt += HandleMergedFogRebuilt;
        }
    }

    // Constant-time fingerprint of everything that can change a civilization's vision. The
    // world indexes and version counters already change whenever a source moves, appears,
    // disappears or changes sight range, so no roster needs to be walked.
    private int ComputeVisionSourceSignature(int civId)
    {
        unchecked
        {
            int signature = 17;
            signature = signature * 31 + civId;
            signature = signature * 31 + planetIndex;
            signature = signature * 31 + (tileSystem != null ? tileSystem.GetRuntimeId() : 0);
            signature = signature * 31 + citySightRange;
            signature = signature * 31 + hillSightBonus;
            signature = signature * 31 + defaultSightRange;
            signature = signature * 31 + (tileSystem != null && tileSystem.enableFogOfWar ? 1 : 0);
            signature = signature * 31 + (tileSystem != null ? tileSystem.localPlayerCivId : -1);
            signature = signature * 31 + (tileSystem != null ? tileSystem.FogGeneration : 0);
            if (tileSystem != null && tileSystem.alliedCivs != null)
                for (int i = 0; i < tileSystem.alliedCivs.Count; i++)
                    signature = signature * 31 + tileSystem.alliedCivs[i];

            signature = signature * 31 + WorldSpatialIndex.Units.Version;
            signature = signature * 31 + WorldSpatialIndex.Bands.Version;
            signature = signature * 31 + WorldSpatialIndex.Cities.Version;
            signature = signature * 31 + BaseUnit.CombatStateVersion;
            signature = signature * 31 + SimulationCacheEpoch.World;
            return signature;
        }
    }

    /// <summary>
    /// Update vision for all civilizations (call at turn start)
    /// </summary>
    public void UpdateVisionForAllCivs()
    {
        if (CivilizationManager.Instance == null) return;
        
        var allCivs = CivilizationManager.Instance.GetAllCivs();
        for (int i = 0; i < allCivs.Count; i++)
        {
            if (allCivs[i] != null) UpdateVisionForCiv(allCivs[i].MapActorSlot);
        }
    }
    
    /// <summary>
    /// Reveal tiles around a specific position (for events, exploration, etc.)
    /// </summary>
    public void RevealTilesAroundPosition(int civId, Vector3 worldPos, int range)
    {
        if (grid == null || tileSystem == null) return;
        
        int centerTile = grid.GetTileAtPosition(worldPos);
        if (centerTile < 0) return;
        
        tempVisibleSet.Clear();
        AddVisibleTilesInRange(centerTile, range, tempVisibleSet);
        tileSystem.RevealTiles(civId, tempVisibleSet);
    }
    
    /// <summary>
    /// Check if a tile is currently visible to a civilization
    /// </summary>
    public bool IsTileVisibleToCiv(int tileIndex, int civId)
    {
        if (civVisibleTiles.TryGetValue(civId, out var visibleSet))
        {
            return visibleSet.Contains(tileIndex);
        }
        return false;
    }
    
    /// <summary>
    /// Get tiles visible to a civilization
    /// </summary>
    public HashSet<int> GetVisibleTiles(int civId)
    {
        if (civVisibleTiles.TryGetValue(civId, out var visibleSet))
        {
            return visibleSet;
        }
        return new HashSet<int>();
    }
    
    private struct SightRangeBonusAgg
    {
        public float add;
        public float pct;
    }

    private int GetUnitSightRange(BaseUnit unit)
    {
        if (unit == null)
            return defaultSightRange;

        float range = defaultSightRange;
        int orbitBonus = 0;

        // Try CombatUnit
        var combatUnit = unit as CombatUnit;
        if (combatUnit != null && combatUnit.data != null)
        {
            range = combatUnit.data.sightRange;

            // Orbit vision bonus: units in orbit see much further (planetary scanning)
            if (unit.IsInOrbit)
            {
                orbitBonus = combatUnit.data.orbitVisionBonus;
            }
        }
        else
        {
            // Try WorkerUnit
            var workerUnit = unit as WorkerUnit;
            if (workerUnit != null && workerUnit.data != null)
            {
                range = workerUnit.data.sightRange;
            }
        }

        var bonuses = AggregateSightRangeBonuses(unit);
        range = (range + bonuses.add + unit.GetAbilitySightRangeModifier()) * (1f + bonuses.pct);
        range += orbitBonus;

        return Mathf.Max(0, Mathf.RoundToInt(range));
    }

    private SightRangeBonusAgg AggregateSightRangeBonuses(BaseUnit unit)
    {
        SightRangeBonusAgg agg = new SightRangeBonusAgg();
        if (unit == null)
            return agg;

        var civ = unit.owner;
        if (civ == null)
            return agg;

        var combatUnit = unit as CombatUnit;
        var workerUnit = unit as WorkerUnit;
        var combatData = combatUnit != null ? combatUnit.data : null;
        var workerData = workerUnit != null ? workerUnit.data : null;

        void AddUnitBonuses(UnitStatBonus[] bonuses)
        {
            if (bonuses == null || combatData == null) return;
            foreach (var bonus in bonuses)
            {
                if (!MatchesSightBonusTarget(combatData, bonus) || !MatchesUnitSightBonusLocation(unit, bonus))
                    continue;

                agg.add += bonus.sightRangeAdd;
                agg.pct += bonus.sightRangePct;
            }
        }

        void AddWorkerBonuses(WorkerUnitStatBonus[] bonuses)
        {
            if (bonuses == null || workerData == null) return;
            foreach (var bonus in bonuses)
            {
                if (!MatchesWorkerSightBonusTarget(workerData, bonus) || !MatchesWorkerSightBonusLocation(unit, bonus))
                    continue;

                agg.add += bonus.sightRangeAdd;
                agg.pct += bonus.sightRangePct;
            }
        }

        void AddEquipmentBonuses(EquipmentStatBonus[] bonuses, EquipmentData equipped)
        {
            if (bonuses == null || equipped == null) return;
            foreach (var bonus in bonuses)
            {
                if (bonus == null || bonus.equipment != equipped)
                    continue;
                if (Civilization.HasCombatBonusOpponentFilter(bonus.targetUnit, bonus.targetWorker, bonus.useTargetUnitCategoryFilter))
                    continue;
                if (!PlanetBonusFilterUtility.MatchesPlanetFilter(bonus.earthWorldScope, bonus.usePlanetFilter, bonus.planets, bonus.planetTypes, unit.planetIndex))
                    continue;

                agg.add += bonus.sightRangeAdd;
                agg.pct += bonus.sightRangePct;
            }
        }

        AddUnitBonuses(civ.civData?.unitBonuses);
        AddWorkerBonuses(civ.civData?.workerBonuses);
        AddUnitBonuses(civ.leader?.unitBonuses);
        AddWorkerBonuses(civ.leader?.workerBonuses);

        if (civ.researchedTechs != null)
        {
            foreach (var tech in civ.researchedTechs)
            {
                AddUnitBonuses(tech?.unitBonuses);
                AddWorkerBonuses(tech?.workerBonuses);
            }
        }

        if (civ.researchedCultures != null)
        {
            foreach (var culture in civ.researchedCultures)
            {
                AddUnitBonuses(culture?.unitBonuses);
                AddWorkerBonuses(culture?.workerBonuses);
            }
        }

        AddUnitBonuses(civ.currentGovernment?.unitBonuses);
        AddWorkerBonuses(civ.currentGovernment?.workerBonuses);

        if (civ.activePolicies != null)
        {
            foreach (var policy in civ.activePolicies)
            {
                AddUnitBonuses(policy?.unitBonuses);
                AddWorkerBonuses(policy?.workerBonuses);
            }
        }

        foreach (var pantheonBonuses in civ.EnumeratePantheonBonuses())
        {
            AddUnitBonuses(pantheonBonuses?.unitBonuses);
            AddWorkerBonuses(pantheonBonuses?.workerBonuses);
        }

        foreach (var belief in civ.EnumerateActiveBeliefs())
        {
            if (!civ.IsBeliefSeasonActive(belief, planetIndex))
                continue;

            AddUnitBonuses(belief?.unitBonuses);
            AddWorkerBonuses(belief?.workerBonuses);
        }

        if (civ.StateReligion != null)
        {
            AddUnitBonuses(civ.StateReligion.unitBonuses);
            AddWorkerBonuses(civ.StateReligion.workerBonuses);
        }

        var cityContext = GetUnitCityContext(unit);
        if (cityContext != null)
        {
            foreach (var (building, _, _) in cityContext.EnumerateOperationalBuildings())
            {
                AddUnitBonuses(building?.unitBonuses);
                AddWorkerBonuses(building?.workerBonuses);
            }
        }

        foreach (var equipment in unit.EnumerateEquippedItemsForVision())
        {
            if (equipment == null) continue;

            agg.add += equipment.sightRangeBonus;

            if (civ.researchedTechs != null)
            {
                foreach (var tech in civ.researchedTechs)
                    AddEquipmentBonuses(tech?.equipmentBonuses, equipment);
            }

            if (civ.researchedCultures != null)
            {
                foreach (var culture in civ.researchedCultures)
                    AddEquipmentBonuses(culture?.equipmentBonuses, equipment);
            }
        }

        return agg;
    }
    

    private bool MatchesSightBonusTarget(CombatUnitData combatData, UnitStatBonus bonus)
    {
        if (combatData == null || bonus == null)
            return false;

        if (bonus.targetUnit != null || bonus.targetWorker != null || bonus.useTargetUnitCategoryFilter)
            return false;

        bool hasSpecificUnitTarget = bonus.unit != null;
        if (hasSpecificUnitTarget && bonus.unit != combatData)
            return false;

        if (bonus.useUnitCategoryFilter && combatData.unitType != bonus.unitCategory)
            return false;

        // For vision only, an empty unit filter means "all combat units".
        return true;
    }

    private bool MatchesWorkerSightBonusTarget(WorkerUnitData workerData, WorkerUnitStatBonus bonus)
    {
        if (workerData == null || bonus == null)
            return false;

        if (bonus.targetUnit != null || bonus.targetWorker != null || bonus.useTargetUnitCategoryFilter)
            return false;

        // For vision only, an empty worker filter means "all worker units".
        return bonus.worker == null || bonus.worker == workerData;
    }

    private bool MatchesRequirement(BoolRequirement requirement, bool value)
    {
        return requirement switch
        {
            BoolRequirement.MustBeTrue => value,
            BoolRequirement.MustBeFalse => !value,
            _ => true,
        };
    }

    private bool MatchesTerritoryRequirement(HexTileData tile, Civilization civ, UnitTerritoryRequirement requirement)
    {
        if (requirement == UnitTerritoryRequirement.Any)
            return true;
        if (tile == null || civ == null)
            return false;

        var tileOwner = tile.owner;
        switch (requirement)
        {
            case UnitTerritoryRequirement.Owned:
                return tileOwner == civ;
            case UnitTerritoryRequirement.Unowned:
                return tileOwner == null;
            case UnitTerritoryRequirement.Enemy:
                return tileOwner != null && tileOwner != civ && DiplomacyManager.Instance != null
                    ? DiplomacyManager.Instance.GetRelationship(civ, tileOwner) == DiplomaticState.War
                    : tileOwner != null && tileOwner != civ && civ.relations.TryGetValue(tileOwner, out var enemyState) && enemyState == DiplomaticState.War;
            case UnitTerritoryRequirement.Friendly:
                if (tileOwner == null || tileOwner == civ) return false;
                if (DiplomacyManager.Instance != null)
                    return DiplomacyManager.Instance.GetRelationship(civ, tileOwner) != DiplomaticState.War;
                return !civ.relations.TryGetValue(tileOwner, out var friendlyState) || friendlyState != DiplomaticState.War;
            default:
                return true;
        }
    }

    private bool MatchesUnitSightBonusLocation(BaseUnit unit, UnitStatBonus bonus)
    {
        if (unit == null || bonus == null)
            return false;

        var civ = unit.owner;
        var ts = TileSystem.GetForPlanet(unit.planetIndex) ?? tileSystem ?? TileSystem.Instance;
        var tile = ts != null && unit.currentTileIndex >= 0 ? ts.GetTileData(unit.currentTileIndex) : null;
        bool isCityTile = tile?.controllingCity != null;

        if (!MatchesRequirement(bonus.cityRequirement, isCityTile)) return false;
        if (bonus.useBiomeFilter && (tile == null || tile.biome != bonus.biome)) return false;
        if (!MatchesRequirement(bonus.hillRequirement, tile != null && tile.isHill)) return false;
        if (!MatchesRequirement(bonus.mountainRequirement, tile != null && tile.isMountain)) return false;
        if (bonus.useResourceFilter && (tile == null || tile.resource != bonus.resource)) return false;
        if (!MatchesTerritoryRequirement(tile, civ, bonus.territoryRequirement)) return false;
        if (civ != null && !civ.MatchesSeasonFilterForPlanet(bonus.useSeasonFilter, bonus.seasons, unit.planetIndex)) return false;
        if (!PlanetBonusFilterUtility.MatchesPlanetFilter(bonus.earthWorldScope, bonus.usePlanetFilter, bonus.planets, bonus.planetTypes, unit.planetIndex)) return false;

        return true;
    }

    private bool MatchesWorkerSightBonusLocation(BaseUnit unit, WorkerUnitStatBonus bonus)
    {
        if (unit == null || bonus == null)
            return false;

        var civ = unit.owner;
        var ts = TileSystem.GetForPlanet(unit.planetIndex) ?? tileSystem ?? TileSystem.Instance;
        var tile = ts != null && unit.currentTileIndex >= 0 ? ts.GetTileData(unit.currentTileIndex) : null;
        bool isCityTile = tile?.controllingCity != null;

        if (!MatchesRequirement(bonus.cityRequirement, isCityTile)) return false;
        if (bonus.useBiomeFilter && (tile == null || tile.biome != bonus.biome)) return false;
        if (!MatchesRequirement(bonus.hillRequirement, tile != null && tile.isHill)) return false;
        if (!MatchesRequirement(bonus.mountainRequirement, tile != null && tile.isMountain)) return false;
        if (bonus.useResourceFilter && (tile == null || tile.resource != bonus.resource)) return false;
        if (!MatchesTerritoryRequirement(tile, civ, bonus.territoryRequirement)) return false;
        if (civ != null && !civ.MatchesSeasonFilterForPlanet(bonus.useSeasonFilter, bonus.seasons, unit.planetIndex)) return false;
        if (!PlanetBonusFilterUtility.MatchesPlanetFilter(bonus.earthWorldScope, bonus.usePlanetFilter, bonus.planets, bonus.planetTypes, unit.planetIndex)) return false;

        return true;
    }

    private City GetUnitCityContext(BaseUnit unit)
    {
        if (unit == null)
            return null;

        var ts = TileSystem.GetForPlanet(unit.planetIndex) ?? tileSystem ?? TileSystem.Instance;
        var tile = ts != null && unit.currentTileIndex >= 0 ? ts.GetTileData(unit.currentTileIndex) : null;
        return tile?.controllingCity;
    }
    private int GetUnitTileIndex(BaseUnit unit)
    {
        if (unit == null) return -1;
        return unit.currentTileIndex;
    }
    
    private bool IsOnHill(int tileIndex)
    {
        if (tileSystem == null) return false;
        
        var tileData = tileSystem.GetTileData(tileIndex);
        if (tileData != null)
        {
            // Use real, existing fields: isHill + elevation tier.
            // Note: Biome enum uses Mountain (singular), not Mountains.
            return tileData.isHill || tileData.elevationTier == ElevationTier.Hill || tileData.elevationTier == ElevationTier.Mountain;
        }
        return false;
    }
    
    // Reusable BFS structures to avoid per-call allocations
    private readonly Queue<(int tile, int dist)> bfsQueue = new Queue<(int, int)>();
    private readonly HashSet<int> bfsVisited = new HashSet<int>();

    private void AddVisibleTilesInRange(int centerTile, int range, HashSet<int> result)
    {
        if (grid == null || centerTile < 0 || centerTile >= grid.TileCount) return;
        
        result.Add(centerTile);
        
        if (range <= 0) return;
        
        // BFS to find all tiles within range (reuse structures)
        bfsQueue.Clear();
        bfsVisited.Clear();
        
        bfsQueue.Enqueue((centerTile, 0));
        bfsVisited.Add(centerTile);
        
        while (bfsQueue.Count > 0)
        {
            var (currentTile, currentDist) = bfsQueue.Dequeue();
            
            if (currentDist >= range) continue;
            
            // Get neighbors
            if (grid.neighbors != null && currentTile < grid.neighbors.Length && grid.neighbors[currentTile] != null)
            {
                foreach (int neighbor in grid.neighbors[currentTile])
                {
                    if (neighbor >= 0 && neighbor < grid.TileCount && !bfsVisited.Contains(neighbor))
                    {
                        bfsVisited.Add(neighbor);
                        result.Add(neighbor);
                        
                        // Check for blocking terrain (mountains block vision beyond them)
                        if (!BlocksVision(neighbor))
                        {
                            bfsQueue.Enqueue((neighbor, currentDist + 1));
                        }
                    }
                }
            }
        }
    }
    
    private bool BlocksVision(int tileIndex)
    {
        if (tileSystem == null) return false;
        
        var tileData = tileSystem.GetTileData(tileIndex);
        if (tileData != null)
        {
            // Mountains block vision beyond them (use elevation tier since Mountain enum removed).
            return tileData.elevationTier == ElevationTier.Mountain;
        }
        return false;
    }

    /// <summary>
    /// If the player switches planets, update cached references to match the currently active planet.
    /// </summary>
    private void EnsureActivePlanetReferences()
    {
        if (GameManager.Instance == null) return;
        int active = GameManager.Instance.currentPlanetIndex;
        if (active == planetIndex && tileSystem != null && grid != null) return;

        // If planet changed or references are missing, re-acquire.
        planetIndex = active;
        FindReferences();
    }
    
    private Civilization GetCivilization(int civId)
    {
        if (CivilizationManager.Instance == null) return null;
        
        var allCivs = CivilizationManager.Instance.GetAllCivs();
        if (civId < 0) return null;
        for (int i = 0; i < allCivs.Count; i++)
            if (allCivs[i] != null && allCivs[i].MapActorSlot == civId) return allCivs[i];
        return null;
    }
    
    /// <summary>
    /// Call when a unit moves to update vision
    /// </summary>
    public void OnUnitMoved(BaseUnit unit, int ownerCivId)
    {
        UpdateVisionForCiv(ownerCivId);
    }
    
    /// <summary>
    /// Call when a unit is created
    /// </summary>
    public void OnUnitCreated(BaseUnit unit, int ownerCivId)
    {
        UpdateVisionForCiv(ownerCivId);
    }
    
    /// <summary>
    /// Call when a unit is destroyed
    /// </summary>
    public void OnUnitDestroyed(int ownerCivId)
    {
        UpdateVisionForCiv(ownerCivId);
    }
    
    /// <summary>
    /// Call when a city is founded or captured
    /// </summary>
    public void OnCityChanged(int ownerCivId)
    {
        UpdateVisionForCiv(ownerCivId);
    }
}
