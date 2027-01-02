using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class AnimalManager : MonoBehaviour
{
    [System.Serializable]
    public sealed class EcologyPopulation
    {
        public string speciesKey;
        public int population;
    }

    [System.Serializable]
    public sealed class PlanetEcologyState
    {
        public int planetIndex;
        public int lastSimulatedTurn;
        public int deterministicSeed;
        public bool aggregated;
        public List<EcologyPopulation> populations = new List<EcologyPopulation>();
    }

    public static AnimalManager Instance { get; private set; }
    private const float SpawnRateMultiplier = 1.35f;
    // How many more there are when a world begins; later births are not affected. Game to hunt is plentiful, those who hunt people are not.
    private const float StartingGame = 2.6f, StartingPredators = 1.5f;
    private const float OrdinaryLand = 3300f; // land tiles of a standard world, for which the numbers of the rules are meant

    [System.Serializable]
    public class AnimalSpawnRule
    {
        public CombatUnitData unitData;
        public int initialCount;
        public int spawnRate;
        public int maxCount;
        public Biome[] allowedBiomes;
        [Tooltip("Lives only on hills.")]
        public bool hillsOnly;
        [Tooltip("Lives only in swamps and beside rivers and lakes.")]
        public bool nearFreshWater;

        [Header("Turn Appearance Window")]
        [Tooltip("Earliest turn this animal can start spawning. 0 = available from the start.")]
        public int earliestSpawnTurn = 0;
        [Tooltip("Last turn this animal can spawn. 0 = no limit (spawns forever).")]
        public int latestSpawnTurn = 0;

        /// <summary>Returns true if the animal is allowed to spawn on the given turn.</summary>
        public bool IsAvailableOnTurn(int turn)
        {
            if (turn < earliestSpawnTurn) return false;
            if (latestSpawnTurn > 0 && turn > latestSpawnTurn) return false;
            return true;
        }
    }

    [Header("Configure each animal type here")]
    public AnimalSpawnRule[] spawnRules;
    [Header("Crisis Override")]
    [Tooltip("Multiplier applied to prey animal spawns by CrisisManager. 1 = normal.")]
    public float crisisPreySpawnMultiplier = 1f;
    [Tooltip("Multiplier applied to predator animal spawns by CrisisManager. 1 = normal.")]
    public float crisisPredatorSpawnMultiplier = 1f;
    [Header("Debug")]
    [Tooltip("Enable verbose logging for animal spawning decisions")]
    public bool debugSpawning = false;
    // Track which planets have had initial animals spawned
    private readonly HashSet<int> spawnedPlanetIndices = new HashSet<int>();
    
    // Track animals that were recently attacked (for prey behavior)
    private Dictionary<CombatUnit, int> recentlyAttackedAnimals = new Dictionary<CombatUnit, int>();
    private const int PREY_MEMORY_TURNS = 2;
    
    // Animals now use the unified BaseUnit movement API (`currentMovePoints`, `RestoreMovePointsForNewTurn`, `DeductMovePoints`).

    private readonly List<CombatUnit> activeAnimals = new List<CombatUnit>();
    private readonly HashSet<CombatUnit> activeAnimalSet = new HashSet<CombatUnit>();

    // Reused per-turn buffers
    private readonly List<CombatUnit> animalTurnBuffer = new List<CombatUnit>();
    private readonly Dictionary<int, bool> tierByPlanetBuffer = new Dictionary<int, bool>();
    private readonly List<CombatUnit> expiredAttackRecordBuffer = new List<CombatUnit>();
    private readonly List<BaseUnit> nearbyUnitBuffer = new List<BaseUnit>(32);
    private readonly List<Band> nearbyBandBuffer = new List<Band>(8);

    /// <summary>Live list of active animals. Do not modify; copy before mutating during iteration.</summary>
    public IReadOnlyList<CombatUnit> ActiveAnimals => activeAnimals;
    public IReadOnlyList<AnimalSpawnRule> SpawnRules => spawnRules;
    public int ActiveAnimalCount => activeAnimals.Count;
    public bool IsActiveAnimal(CombatUnit unit) => unit != null && activeAnimalSet.Contains(unit);

    /// <summary>Active animals within <paramref name="radius"/> tiles, found through the spatial index.</summary>
    public int QueryActiveAnimalsNear(int planetIndex, int tileIndex, int radius, List<CombatUnit> results)
    {
        if (results == null) return 0;
        results.Clear();
        nearbyUnitBuffer.Clear();
        WorldSpatialIndex.Units.Query(planetIndex, tileIndex, radius, nearbyUnitBuffer);
        for (int i = 0; i < nearbyUnitBuffer.Count; i++)
            if (nearbyUnitBuffer[i] is CombatUnit animal && animal != null && activeAnimalSet.Contains(animal))
                results.Add(animal);
        nearbyUnitBuffer.Clear();
        return results.Count;
    }
    [SerializeField] private List<PlanetEcologyState> ecologyStates = new List<PlanetEcologyState>();
    private readonly Dictionary<int, PlanetEcologyState> ecologyByPlanet = new Dictionary<int, PlanetEcologyState>();

    public int AggregateEcologyStateCount => ecologyStates.Count(s => s != null && s.aggregated);
    public List<PlanetEcologyState> ExportEcologyStates() => ecologyStates.Select(CloneEcologyState).ToList();
    public void ImportEcologyStates(List<PlanetEcologyState> states)
    {
        ecologyStates = states != null ? states.Where(s => s != null).Select(CloneEcologyState).ToList() : new List<PlanetEcologyState>();
        ecologyByPlanet.Clear();
        foreach (var state in ecologyStates) ecologyByPlanet[state.planetIndex] = state;
    }

    private static PlanetEcologyState CloneEcologyState(PlanetEcologyState state) => new PlanetEcologyState
    {
        planetIndex = state.planetIndex, lastSimulatedTurn = state.lastSimulatedTurn,
        deterministicSeed = state.deterministicSeed, aggregated = state.aggregated,
        populations = state.populations != null
            ? state.populations.Select(p => new EcologyPopulation { speciesKey = p.speciesKey, population = p.population }).ToList()
            : new List<EcologyPopulation>()
    };

    // Diagnostics: store spawn-time component dumps by instance id so OnDestroy can report what was attached.
    private readonly Dictionary<int, string> _spawnComponentDumpById = new Dictionary<int, string>(256);

    void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }
    }

    // Animal processing is now driven directly by TurnManager, which yield-returns
    // ProcessTurnCoroutine() during the neutral turn phase. This ensures animals
    // finish moving before the next round begins (previously fire-and-forget).

    // Backwards-compatible entry: spawns on the current planet
    public void SpawnInitialAnimals()
    {
        int pIndex = GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : 0;
        SpawnInitialAnimalsOnPlanet(pIndex);
    }

    // New per-planet spawn entrypoint. Idempotent per planet.
    public void SpawnInitialAnimalsOnPlanet(int pIndex)
    {
        if (spawnedPlanetIndices.Contains(pIndex))
        {
            // IMPORTANT: the "spawned" flag must not block respawn if animals were later destroyed/never persisted.
            // We treat the planet as spawned only if at least one live animal can be found.
            if (!HasAnyLiveAnimalsOnPlanet(pIndex))
            {
                Debug.LogWarning($"[AnimalManager] Planet {pIndex} marked spawned but no live animals found; forcing respawn.");
                spawnedPlanetIndices.Remove(pIndex);
            }
            else
            {
                if (debugSpawning) Debug.Log($"[AnimalManager] Initial animals already spawned for planet {pIndex}");
                return;
            }
        }

        int prevalence = GameManager.Instance != null ? GameManager.Instance.animalPrevalence : 3;
        float[] multipliers = { 0f, 0.25f, 0.5f, 1f, 2f, 3f };
        float mult = multipliers[Mathf.Clamp(prevalence, 0, multipliers.Length - 1)];
        if (debugSpawning) Debug.Log($"[AnimalManager] SpawnInitialAnimalsOnPlanet p={pIndex} prevalence={prevalence} multiplier={mult}");
        if (mult == 0f) return;

        // Start coroutine-based batched spawning to avoid frame hitches
        StartCoroutine(SpawnInitialAnimalsOnPlanetCoroutine(pIndex, mult));
    }

    /// <summary>Whether the land here suits an animal. Who is standing on it is another question.</summary>
    private static bool IsHabitat(AnimalSpawnRule rule, HexTileData tile, int index, TileSystem tiles)
    {
        if (tile == null) return false;
        if (rule.allowedBiomes != null && rule.allowedBiomes.Length > 0 && !System.Array.Exists(rule.allowedBiomes, b => b == tile.biome)) return false;
        if (!tile.isLand) return System.Array.Exists(rule.allowedBiomes ?? System.Array.Empty<Biome>(), b => b == Biome.Ocean || b == Biome.Seas || b == Biome.Lake || b == Biome.River);
        if (!tile.isPassable || tile.isMountain && (rule.unitData == null || !rule.unitData.canCrossMountains)) return false;
        if (rule.hillsOnly && !tile.isHill) return false;
        if (!rule.nearFreshWater || tile.biome == Biome.Swamp) return true;
        foreach (int neighbor in tiles.GetNeighbors(index))
        {
            var beside = tiles.GetTileData(neighbor);
            if (beside != null && (beside.isRiver || beside.isLake)) return true;
        }
        return false;
    }

    // Large worlds have more room for animals than small ones.
    private readonly Dictionary<int, float> roomByPlanet = new Dictionary<int, float>();
    private float RoomFor(int planetIndex)
    {
        if (roomByPlanet.TryGetValue(planetIndex, out float room)) return room;
        var tiles = TileSystem.GetForPlanet(planetIndex);
        int count = GameManager.Instance?.GetPlanetGenerator(planetIndex)?.Grid?.TileCount ?? 0;
        if (tiles == null || !tiles.IsReady() || count == 0) return 1f;
        int land = 0;
        for (int i = 0; i < count; i++) if (tiles.GetTileData(i) is { isLand: true }) land++;
        return roomByPlanet[planetIndex] = Mathf.Clamp(land / OrdinaryLand, 0.6f, 3f);
    }

    private bool HasAnyLiveAnimalsOnPlanet(int pIndex)
    {
        // Check manager-tracked list first
        for (int i = 0; i < activeAnimals.Count; i++)
        {
            var a = activeAnimals[i];
            if (a == null) continue;
            if (a.data == null) continue;
            if (a.data.unitType != CombatCategory.Animal) continue;
            if (a.planetIndex != pIndex) continue;
            if (a.gameObject == null) continue;
            return true;
        }

        // Fallback: check global registry in case activeAnimals desynced
        foreach (var u in UnitRegistry.GetCombatUnits())
        {
            if (u == null) continue;
            if (u.data == null) continue;
            if (u.data.unitType != CombatCategory.Animal) continue;
            if (u.planetIndex != pIndex) continue;
            if (u.gameObject == null) continue;
            return true;
        }

        return false;
    }

    [Header("Spawn Batching")]
    [Tooltip("How many animals to spawn per batch/frame")]
    public int animalSpawnBatchSize = 50;
    [Tooltip("Frames to wait between batches (0 = yield 1 frame)")]
    public int animalSpawnFramesBetweenBatches = 0;

    private IEnumerator SpawnInitialAnimalsOnPlanetCoroutine(int pIndex, float mult)
    {
        if (spawnedPlanetIndices.Contains(pIndex)) yield break;
        int processed = 0;

        int currentTurnNumber = GameManager.Instance != null ? GameManager.Instance.currentTurn : 0;

        foreach (var rule in spawnRules)
        {
            // Skip animals outside their turn appearance window
            if (!rule.IsAvailableOnTurn(currentTurnNumber))
            {
                if (debugSpawning) Debug.Log($"[AnimalManager] Skipping initial spawn of {rule.unitData?.unitName}: outside turn window ({rule.earliestSpawnTurn}-{(rule.latestSpawnTurn > 0 ? rule.latestSpawnTurn.ToString() : "∞")}) at turn {currentTurnNumber}");
                continue;
            }

            float effectiveMult = mult * GetCrisisMultiplierForBehavior(rule.unitData);
            if (effectiveMult <= 0f) continue;
            bool predator = rule.unitData != null && rule.unitData.animalBehavior == AnimalBehaviorType.Predator;
            int count = Mathf.Max(1, ScaleSpawnCount(Mathf.Max(1, Mathf.CeilToInt(rule.initialCount * effectiveMult)), (predator ? StartingPredators : StartingGame) * RoomFor(pIndex)));

            // Build candidate list once for this rule (avoid rescanning the map per spawn)
            var candidates = new List<int>();
            var planet = GameManager.Instance?.GetPlanetGenerator(pIndex);
            var continentManager = planet != null ? planet.GetComponent<global::ContinentManager>() : null;
            int tileCount = planet != null && planet.Grid != null ? planet.Grid.TileCount : 0;
            var ts = TileSystem.GetForPlanet(pIndex) ?? TileSystem.Instance;
            if (ts == null || !ts.IsReady())
            {
                Debug.LogWarning("[AnimalManager] TileSystem not ready; cannot spawn animals.");
                if (debugSpawning) Debug.LogWarning($"[AnimalManager] TileSystem null or not ready for planet {pIndex}");
                continue;
            }

            for (int i = 0; i < tileCount; i++)
            {
                var tile = ts.GetTileData(i);
                if (tile == null) continue;

                if (!IsHabitat(rule, tile, i, ts)) continue;

                if (continentManager != null && !continentManager.CanAnimalSpawnOnTile(rule.unitData, i))
                    continue;

                // One unit per tile: do not spawn on tiles already occupied by a unit or city
                if (IsTileOccupiedByUnitOrCity(pIndex, i)) continue;

                candidates.Add(i);
            }

            if (debugSpawning) Debug.Log($"[AnimalManager] Found {candidates.Count} candidate tiles for rule {rule?.unitData?.unitName}");
            if (candidates.Count == 0) continue;

            // Sample up to `count` unique tiles without replacement
            if (count >= candidates.Count)
            {
                foreach (var chosenIndex in candidates)
                {
                    SpawnAnimalAtTile(rule, pIndex, chosenIndex);
                    processed++;
                    if (processed >= animalSpawnBatchSize)
                    {
                        processed = 0;
                        if (animalSpawnFramesBetweenBatches > 0)
                            for (int f = 0; f < animalSpawnFramesBetweenBatches; f++)
                                yield return null;
                        else
                            yield return null;
                    }
                }
            }
            else
            {
                // Partial sample: do a Fisher-Yates style partial shuffle
                for (int s = 0; s < count; s++)
                {
                    int r = Random.Range(s, candidates.Count);
                    int tmp = candidates[s]; candidates[s] = candidates[r]; candidates[r] = tmp;
                }
                for (int s = 0; s < count; s++)
                {
                    int chosenIndex = candidates[s];
                    SpawnAnimalAtTile(rule, pIndex, chosenIndex);
                    processed++;
                    if (processed >= animalSpawnBatchSize)
                    {
                        processed = 0;
                        if (animalSpawnFramesBetweenBatches > 0)
                            for (int f = 0; f < animalSpawnFramesBetweenBatches; f++)
                                yield return null;
                        else
                            yield return null;
                    }
                }
            }
        }

        if (currentTurnNumber <= 1) StockHuntingGrounds(pIndex);
        spawnedPlanetIndices.Add(pIndex);
        yield break;
    }

    // Every Band begins its journey with something to hunt within reach.
    private const int HuntingReach = 5, GameInReach = 4;

    private void StockHuntingGrounds(int pIndex)
    {
        var tiles = TileSystem.GetForPlanet(pIndex) ?? TileSystem.Instance;
        var civs = CivilizationManager.Instance != null ? CivilizationManager.Instance.GetAllCivs() : null;
        if (tiles == null || civs == null) return;
        var ground = new List<int>();
        var near = new List<CombatUnit>();
        var kinds = new List<AnimalSpawnRule>();
        foreach (var civ in civs)
        {
            if (civ == null || civ.bands == null) continue;
            foreach (var band in civ.bands)
            {
                if (band == null || band.PlanetIndex != pIndex || band.CurrentTileIndex < 0) continue;
                QueryActiveAnimalsNear(pIndex, band.CurrentTileIndex, HuntingReach, near);
                int missing = GameInReach - near.Count(a => a.data != null && a.data.animalBehavior != AnimalBehaviorType.Predator);
                tiles.GetTilesWithinSteps(band.CurrentTileIndex, HuntingReach, ground);
                for (int attempt = 0; missing > 0 && attempt < 60 && ground.Count > 0; attempt++)
                {
                    int tile = ground[Random.Range(0, ground.Count)];
                    if (tiles.GetTileDistance(band.CurrentTileIndex, tile) < 2 || IsTileOccupiedByUnitOrCity(pIndex, tile)) continue;
                    var land = tiles.GetTileData(tile);
                    kinds.Clear();
                    foreach (var rule in spawnRules)
                        if (rule?.unitData != null && rule.unitData.animalBehavior == AnimalBehaviorType.Prey && rule.IsAvailableOnTurn(0) &&
                            land != null && land.isLand && IsHabitat(rule, land, tile, tiles)) kinds.Add(rule);
                    if (kinds.Count == 0) continue;
                    if (SpawnAnimalAtTile(kinds[Random.Range(0, kinds.Count)], pIndex, tile) != null) missing--;
                }
            }
        }
    }

    /// <summary>
    /// Call this when an animal takes damage to mark it as recently attacked
    /// </summary>
    public void MarkAnimalAsAttacked(CombatUnit animal)
    {
        if (animal != null && animal.data.unitType == CombatCategory.Animal)
        {
            recentlyAttackedAnimals[animal] = GameManager.Instance.currentTurn;
}
    }
    
    /// <summary>
    /// Check if an animal was recently attacked (within PREY_MEMORY_TURNS)
    /// </summary>
    private bool WasRecentlyAttacked(CombatUnit animal)
    {
        if (recentlyAttackedAnimals.TryGetValue(animal, out int attackTurn))
        {
            int turnsSinceAttack = GameManager.Instance.currentTurn - attackTurn;
            return turnsSinceAttack <= PREY_MEMORY_TURNS;
        }
        return false;
    }
    
    /// <summary>
    /// Find the nearest civilization unit within movement range for predators to hunt
    /// </summary>
    private BaseUnit FindNearestCivilizationUnit(CombatUnit predator, int maxSearchRange = 3)
    {
        BaseUnit nearestTarget = null;
        float nearestDistance = float.MaxValue;
        int pIndex = predator != null ? predator.planetIndex : (GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : 0);
        var tileSystem = TileSystem.GetForPlanet(pIndex) ?? TileSystem.Instance;
        if (predator == null || tileSystem == null) return null;

        // Only units inside the search range are visited.
        int origin = predator.currentTileIndex;
        nearbyUnitBuffer.Clear();
        WorldSpatialIndex.Units.Query(pIndex, origin, maxSearchRange, nearbyUnitBuffer, tileSystem);

        // Search combat units first
        for (int i = 0; i < nearbyUnitBuffer.Count; i++)
        {
            if (!(nearbyUnitBuffer[i] is CombatUnit civUnit) || civUnit == null || civUnit == predator)
                continue;

            if (civUnit.data == null || civUnit.data.unitType == CombatCategory.Animal)
                continue;

            if (civUnit.owner == null || civUnit.currentTileIndex < 0)
                continue;

            float distance = tileSystem.GetTileDistance(origin, civUnit.currentTileIndex);
            if (distance >= 0 && distance <= maxSearchRange && distance < nearestDistance)
            {
                nearestDistance = distance;
                nearestTarget = civUnit;
            }
        }

        // Also consider worker units (workers belong to civilizations too)
        for (int i = 0; i < nearbyUnitBuffer.Count; i++)
        {
            if (!(nearbyUnitBuffer[i] is WorkerUnit worker) || worker == null)
                continue;

            if (worker.owner == null || worker.currentTileIndex < 0)
                continue;

            float distance = tileSystem.GetTileDistance(origin, worker.currentTileIndex);
            if (distance >= 0 && distance <= maxSearchRange && distance < nearestDistance)
            {
                nearestDistance = distance;
                nearestTarget = worker;
            }
        }

        nearbyUnitBuffer.Clear();
        return nearestTarget;
    }

    private Band FindNearestBand(CombatUnit predator, int maxSearchRange = 3)
    {
        if (predator == null || CivilizationManager.Instance == null) return null;
        var tiles = TileSystem.GetForPlanet(predator.planetIndex) ?? TileSystem.Instance;
        if (tiles == null) return null;
        Band nearest = null;
        float best = float.MaxValue;
        WorldSpatialIndex.QueryBands(predator.planetIndex, predator.currentTileIndex, maxSearchRange, nearbyBandBuffer, tiles);
        for (int i = 0; i < nearbyBandBuffer.Count; i++)
        {
            var band = nearbyBandBuffer[i];
            if (band == null || band.Owner == null || band.PlanetIndex != predator.planetIndex) continue;
            float distance = tiles.GetTileDistance(predator.currentTileIndex, band.CurrentTileIndex);
            if (distance >= 0 && distance <= maxSearchRange && distance < best) { nearest = band; best = distance; }
        }
        nearbyBandBuffer.Clear();
        return nearest;
    }

    /// <summary>
    /// Get direction away from the nearest civilization unit for prey to flee
    /// </summary>
    private int? GetFleeDirection(CombatUnit prey)
    {
        var nearestCivUnit = FindNearestCivilizationUnit(prey, 4); // Slightly larger range for detection
        if (nearestCivUnit == null) return null;

        int pIndex = prey != null ? prey.planetIndex : (GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : 0);
        var ts = TileSystem.GetForPlanet(pIndex) ?? TileSystem.Instance;

        var validDestinations = GetReachableAnimalDestinations(prey, GetAnimalSearchRange(prey, 4, 8));
        
        if (validDestinations.Count == 0) return null;
        
        // Find the destination that is furthest from the civilization unit
        int bestDestination = validDestinations[0];
        float maxDistance = ts != null ? ts.GetTileDistance(bestDestination, nearestCivUnit.currentTileIndex) : 0f;
        
        foreach (var destination in validDestinations)
        {
            float distance = ts != null ? ts.GetTileDistance(destination, nearestCivUnit.currentTileIndex) : 0f;
            if (distance > maxDistance)
            {
                maxDistance = distance;
                bestDestination = destination;
            }
        }
        
        return bestDestination;
    }

    private int GetAnimalSearchRange(CombatUnit unit, int minimumRange = 3, int maximumRange = 8)
    {
        int movePoints = unit != null ? Mathf.Max(1, unit.currentMovePoints) : 1;
        return Mathf.Clamp(movePoints * 3, minimumRange, maximumRange);
    }

    private readonly List<int> movementCandidates = new List<int>();
    private readonly List<int> reachableMovementCandidates = new List<int>();

    private bool HasReachablePathThisTurn(CombatUnit unit, int targetTileIndex)
    {
        if (unit == null || targetTileIndex < 0) return false;
        if (targetTileIndex == unit.currentTileIndex) return false;
        var movement = UnitMovementController.Instance;
        if (movement == null) return false;

        var ts = TileSystem.GetForPlanet(unit.planetIndex) ?? TileSystem.Instance;
        if (ts == null) return false;

        var fullPath = movement.FindPath(unit.currentTileIndex, targetTileIndex, unit);
        if (fullPath == null || fullPath.Count == 0) return false;

        int remainingMovePoints = unit.currentMovePoints;
        int previous = unit.currentTileIndex;
        foreach (int tileIndex in fullPath)
        {
            var tileData = ts.GetTileData(tileIndex);
            int movementCost = tileData != null ? BiomeHelper.GetMovementCost(tileData, unit) : 1;
            if (movementCost >= 99 || remainingMovePoints < movementCost) return false;
            if (!HexEdgeTraversal.CanCross(ts, previous, tileIndex, unit) || !unit.CanMoveToFrom(previous, tileIndex)) return false;
            previous = tileIndex;

            remainingMovePoints -= movementCost;
        }

        return true;
    }

    private List<int> GetReachableAnimalDestinations(CombatUnit unit, int maxRange)
    {
        var reachable = reachableMovementCandidates;
        reachable.Clear();
        if (unit == null || unit.currentMovePoints <= 0 || maxRange <= 0) return reachable;
        var tiles = TileSystem.GetForPlanet(unit.planetIndex) ?? TileSystem.Instance;
        if (tiles == null) return reachable;
        // Every traversable step costs at least one movement point.
        tiles.GetTilesWithinSteps(unit.currentTileIndex, Mathf.Min(maxRange, unit.currentMovePoints), movementCandidates);

        // Cap candidates to avoid pathfinding hundreds of tiles
        const int MAX_CANDIDATES = 12;
        foreach (int candidate in movementCandidates)
        {
            // A destination the unit cannot stand on can never have a usable path; reject it
            // before paying for pathfinding.
            if (!unit.CanMoveToFrom(candidate, candidate)) continue;
            if (HasReachablePathThisTurn(unit, candidate))
            {
                reachable.Add(candidate);
                if (reachable.Count >= MAX_CANDIDATES) break;
            }
        }

        return reachable;
    }

    /// <summary>
    /// Returns the crisis spawn multiplier for a given animal based on its behavior type.
    /// Predators and Prey each have their own crisis multiplier; Neutral defaults to 1 (unaffected).
    /// </summary>
    private float GetCrisisMultiplierForBehavior(CombatUnitData unitData)
    {
        if (unitData == null) return 1f;
        switch (unitData.animalBehavior)
        {
            case AnimalBehaviorType.Predator: return crisisPredatorSpawnMultiplier;
            case AnimalBehaviorType.Prey:     return crisisPreySpawnMultiplier;
            default:                          return 1f;
        }
    }

    public void ProcessTurn()
    {
        UpdateEcologyTiers();
        SpawnNewAnimals();
        MoveAllAnimals();
    }

    public IEnumerator ProcessTurnCoroutine()
    {
        UpdateEcologyTiers();
        SpawnNewAnimals();
        yield return null;
        yield return StartCoroutine(MoveAllAnimalsCoroutine());
        CrisisManager.Instance?.ProcessCrisisActorTurns();
    }

    /// <summary>Moves an ownerless crisis unit with predator logic, marching on <paramref name="fallbackTile"/> when nothing is in range.</summary>
    public void ProcessHostileActorTurn(CombatUnit unit, int searchRange, int fallbackTile) =>
        ProcessSingleAnimalTurn(unit, searchRange, fallbackTile);

    /// <summary>Spawns one animal at an exact tile, outside the ordinary spawn rules. The caller checks the tile is free.</summary>
    public CombatUnit SpawnAnimal(CombatUnitData data, int planetIndex, int tileIndex) =>
        data == null ? null : SpawnAnimalAtTile(FindRule(data.name) ?? new AnimalSpawnRule { unitData = data }, planetIndex, tileIndex);

    /// <summary>Whether an existing spawn rule permits crisis support at this tile and turn.</summary>
    public bool CanSpawnCrisisAnimalAt(CombatUnitData data, int planetIndex, int tileIndex, int turn)
    {
        var rule = FindRule(data != null ? data.name : null);
        if (rule == null || rule.unitData != data || !rule.IsAvailableOnTurn(turn) ||
            !HasCrisisSpawnCapacity(rule))
            return false;

        var tiles = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        var tile = tiles != null ? tiles.GetTileData(tileIndex) : null;
        if (tile == null || !tile.isLand || !IsHabitat(rule, tile, tileIndex, tiles)) return false;

        var planet = GameManager.Instance != null ? GameManager.Instance.GetPlanetGenerator(planetIndex) : null;
        var continentManager = planet != null ? planet.GetComponent<global::ContinentManager>() : null;
        if (continentManager != null && !continentManager.CanAnimalSpawnOnTile(data, tileIndex)) return false;
        return !IsTileOccupiedByUnitOrCity(planetIndex, tileIndex);
    }

    /// <summary>Spawns mission-support wildlife only when its configured rule permits it.</summary>
    public CombatUnit SpawnCrisisAnimal(CombatUnitData data, int planetIndex, int tileIndex, int turn)
    {
        if (!CanSpawnCrisisAnimalAt(data, planetIndex, tileIndex, turn)) return null;
        return SpawnAnimalAtTile(FindRule(data.name), planetIndex, tileIndex);
    }

    private bool HasCrisisSpawnCapacity(AnimalSpawnRule rule)
    {
        return GetCrisisSpawnCapacityRemaining(rule) > 0;
    }

    public int GetCrisisSpawnCapacityRemaining(CombatUnitData data, int turn)
    {
        var rule = FindRule(data != null ? data.name : null);
        if (rule == null || rule.unitData != data || !rule.IsAvailableOnTurn(turn)) return 0;
        return GetCrisisSpawnCapacityRemaining(rule);
    }

    private int GetCrisisSpawnCapacityRemaining(AnimalSpawnRule rule)
    {
        int prevalence = GameManager.Instance != null ? GameManager.Instance.animalPrevalence : 3;
        float[] multipliers = { 0f, 0.25f, 0.5f, 1f, 2f, 3f };
        float effective = multipliers[Mathf.Clamp(prevalence, 0, multipliers.Length - 1)] *
            GetCrisisMultiplierForBehavior(rule.unitData);
        if (effective <= 0f) return 0;

        int maximum = Mathf.CeilToInt(rule.maxCount * effective * RoomFor(GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : 0));
        if (maximum < 1) maximum = 1;
        int current = 0;
        for (int i = 0; i < activeAnimals.Count; i++)
            if (activeAnimals[i] != null && activeAnimals[i].data == rule.unitData)
                current++;
        return Mathf.Max(0, maximum - current);
    }

    /// <summary>Wildlife is not part of a save, so a loaded world is restocked instead of starting empty.</summary>
    public void RepopulateAfterLoad(int planetIndex)
    {
        if (!HasAnyLiveAnimalsOnPlanet(planetIndex)) SpawnInitialAnimalsOnPlanet(planetIndex);
    }

    private void UpdateEcologyTiers()
    {
        int turn = GameManager.Instance != null ? GameManager.Instance.currentTurn : 0;
        var planets = GameManager.Instance?.GetPlanetData();
        if (planets == null) return;
        foreach (int planetIndex in planets.Keys)
        {
            var tier = PlanetSimulationManager.GetTier(planetIndex);
            if (tier == PlanetSimulationTier.Cold)
            {
                var state = GetOrCreateEcologyState(planetIndex, turn);
                if (!state.aggregated) AggregatePlanetWildlife(state);
                if (turn - state.lastSimulatedTurn >= PlanetSimulationManager.ColdTierTurnInterval)
                    SimulateAggregateEcology(state, turn);
            }
            else if (tier == PlanetSimulationTier.Full || tier == PlanetSimulationTier.Warm)
            {
                if (ecologyByPlanet.TryGetValue(planetIndex, out var state) && state.aggregated)
                    MaterializeRepresentativeWildlife(state);
            }
        }
    }

    private PlanetEcologyState GetOrCreateEcologyState(int planetIndex, int turn)
    {
        if (ecologyByPlanet.TryGetValue(planetIndex, out var state)) return state;
        state = new PlanetEcologyState { planetIndex = planetIndex, lastSimulatedTurn = turn, deterministicSeed = unchecked(planetIndex * 73856093 + 19349663) };
        ecologyByPlanet[planetIndex] = state; ecologyStates.Add(state); return state;
    }

    private void AggregatePlanetWildlife(PlanetEcologyState state)
    {
        bool materializedRepresentatives = state.populations.Count > 0;
        var counts = new Dictionary<string, int>();
        foreach (var animal in activeAnimals.ToArray())
        {
            if (animal == null || animal.planetIndex != state.planetIndex || animal.data == null) continue;
            string key = animal.data.name;
            counts.TryGetValue(key, out int count); counts[key] = count + 1;
            activeAnimals.Remove(animal); activeAnimalSet.Remove(animal);
            recentlyAttackedAnimals.Remove(animal);
            Destroy(animal.gameObject);
        }
        state.populations.Clear();
        foreach (var kv in counts)
        {
            var rule = FindRule(kv.Key);
            int population = materializedRepresentatives ? kv.Value * 10 : kv.Value;
            state.populations.Add(new EcologyPopulation { speciesKey = kv.Key, population = Mathf.Min(rule != null ? Mathf.Max(1, rule.maxCount) : population, population) });
        }
        state.aggregated = true;
    }

    private void SimulateAggregateEcology(PlanetEcologyState state, int turn)
    {
        int elapsed = Mathf.Max(1, turn - state.lastSimulatedTurn);
        int predatorPopulation = 0;
        foreach (var population in state.populations)
        {
            var rule = FindRule(population.speciesKey);
            if (rule?.unitData != null && rule.unitData.animalBehavior == AnimalBehaviorType.Predator)
                predatorPopulation += population.population;
        }
        foreach (var population in state.populations)
        {
            var rule = FindRule(population.speciesKey);
            if (rule == null) continue;
            int capacity = Mathf.Max(1, rule.maxCount);
            int births = Mathf.Max(0, (capacity - population.population) * elapsed / 100);
            int pressure = rule.unitData != null && rule.unitData.animalBehavior == AnimalBehaviorType.Prey
                ? predatorPopulation * elapsed / 50 : 0;
            population.population = Mathf.Clamp(population.population + births - pressure, 0, capacity);
        }
        state.lastSimulatedTurn = turn;
        state.deterministicSeed = unchecked(state.deterministicSeed * 1103515245 + 12345);
    }

    private void MaterializeRepresentativeWildlife(PlanetEcologyState state)
    {
        var random = new System.Random(state.deterministicSeed);
        foreach (var population in state.populations)
        {
            var rule = FindRule(population.speciesKey);
            if (rule == null || population.population <= 0) continue;
            int representatives = Mathf.Clamp(Mathf.CeilToInt(population.population / 10f), 1, 12);
            for (int i = 0; i < representatives; i++) TrySpawnOnPlanet(rule, state.planetIndex, random);
        }
        state.deterministicSeed = random.Next();
        state.aggregated = false;
    }

    private AnimalSpawnRule FindRule(string key) => spawnRules?.FirstOrDefault(r => r != null && r.unitData != null && r.unitData.name == key);

    private void TrySpawnOnPlanet(AnimalSpawnRule rule, int planetIndex, System.Random random)
    {
        var planet = GameManager.Instance?.GetPlanetGenerator(planetIndex);
        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        int tileCount = planet?.Grid != null ? planet.Grid.TileCount : 0;
        if (ts == null || tileCount <= 0) return;
        for (int attempt = 0; attempt < Mathf.Min(200, tileCount); attempt++)
        {
            int tile = random.Next(tileCount);
            var td = ts.GetTileData(tile);
            if (td == null || IsTileOccupiedByUnitOrCity(planetIndex, tile)) continue;
            if (!IsHabitat(rule, td, tile, ts)) continue;
            SpawnAnimalAtTile(rule, planetIndex, tile); return;
        }
    }

    private static int ScaleSpawnCount(int baselineCount, float more = 1f)
    {
        float scaled = baselineCount * SpawnRateMultiplier * more;
        int count = Mathf.FloorToInt(scaled);
        float remainder = scaled - count;
        // Stochastic rounding avoids turning a 35% increase into a doubling for one-animal spawn rules.
        return count + (remainder > 0f && Random.value < remainder ? 1 : 0);
    }

    void SpawnNewAnimals()
    {
        int prevalence = GameManager.Instance != null ? GameManager.Instance.animalPrevalence : 3;
        float[] multipliers = { 0f, 0.25f, 0.5f, 1f, 2f, 3f };
        float mult = multipliers[Mathf.Clamp(prevalence, 0, multipliers.Length - 1)];
        if (mult == 0f) return;

        float room = RoomFor(GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : 0);

        // Pre-count animals per data type to avoid O(n) LINQ Count per rule
        var countByType = new Dictionary<CombatUnitData, int>();
        foreach (var animal in activeAnimals)
        {
            if (animal == null || animal.data == null) continue;
            if (countByType.ContainsKey(animal.data))
                countByType[animal.data]++;
            else
                countByType[animal.data] = 1;
        }

        int currentTurnNumber = GameManager.Instance != null ? GameManager.Instance.currentTurn : 0;

        foreach (var rule in spawnRules)
        {
            // Skip animals outside their turn appearance window
            if (!rule.IsAvailableOnTurn(currentTurnNumber))
            {
                if (debugSpawning) Debug.Log($"[AnimalManager] Skipping per-turn spawn of {rule.unitData?.unitName}: outside turn window ({rule.earliestSpawnTurn}-{(rule.latestSpawnTurn > 0 ? rule.latestSpawnTurn.ToString() : "∞")}) at turn {currentTurnNumber}");
                continue;
            }

            float effectiveMult = mult * GetCrisisMultiplierForBehavior(rule.unitData);
            if (effectiveMult <= 0f) continue;
            countByType.TryGetValue(rule.unitData, out int already);
            int maxCount = Mathf.CeilToInt(rule.maxCount * effectiveMult * room);
            if (maxCount < 1 && effectiveMult > 0f) maxCount = 1;
            int spawnRate = Mathf.CeilToInt(rule.spawnRate * effectiveMult);
            if (spawnRate < 1 && effectiveMult > 0f) spawnRate = 1;
            spawnRate = ScaleSpawnCount(spawnRate);
            int toSpawn = Mathf.Min(spawnRate, maxCount - already);

            for (int i = 0; i < toSpawn; i++)
                TrySpawn(rule);
        }
    }

    // Handle GameManager planet-ready event to spawn animals per-planet (idempotent)
    private void HandlePlanetFullyGenerated(PlanetGenerator generator)
    {
        if (generator == null) return;
        int planetIndex = generator.planetIndex;
        if (spawnedPlanetIndices.Contains(planetIndex))
        {
            // Same rule as SpawnInitialAnimalsOnPlanet: allow respawn if animals don't actually exist.
            if (!HasAnyLiveAnimalsOnPlanet(planetIndex))
            {
                Debug.LogWarning($"[AnimalManager] Planet {planetIndex} marked spawned on fully-generated event but no live animals found; forcing respawn.");
                spawnedPlanetIndices.Remove(planetIndex);
            }
            else
            {
                return;
            }
        }

        var ts = TileSystem.GetForPlanet(planetIndex);
        if (ts == null || !ts.IsReady())
        {
            if (debugSpawning) Debug.Log($"[AnimalManager] TileSystem not ready for planet {planetIndex}; deferring animal spawn.");
            StartCoroutine(WaitForTileSystemAndSpawn(generator));
            return;
        }

        SpawnInitialAnimalsOnPlanet(planetIndex);
    }

    private IEnumerator WaitForTileSystemAndSpawn(PlanetGenerator generator)
    {
        int planetIndex = generator != null ? generator.planetIndex : 0;
        var ts = TileSystem.GetForPlanet(planetIndex);
        while (ts == null || !ts.IsReady())
        {
            ts = TileSystem.GetForPlanet(planetIndex);
            yield return null;
        }

        if (generator == null || spawnedPlanetIndices.Contains(planetIndex)) yield break;

        SpawnInitialAnimalsOnPlanet(planetIndex);
    }

    void MoveAllAnimals()
    {
        MoveAllAnimalsSync();
    }

    private void MoveAllAnimalsSync()
    {
        CleanupOldAttackRecords();
        int currentTurnNumber = GameManager.Instance != null ? GameManager.Instance.currentTurn : 0;
        var tierByPlanet = tierByPlanetBuffer;
        tierByPlanet.Clear();
        animalTurnBuffer.Clear();
        animalTurnBuffer.AddRange(activeAnimals);
        for (int i = 0; i < animalTurnBuffer.Count; i++)
        {
            var unit = animalTurnBuffer[i];
            if (unit == null) { activeAnimals.Remove(unit); activeAnimalSet.Remove(unit); continue; }
            if (!ShouldSimulateAnimalThisTurn(unit, currentTurnNumber, tierByPlanet)) continue;
            ProcessSingleAnimalTurn(unit);
        }
        animalTurnBuffer.Clear();
    }

    /// <summary>
    /// Wildlife LOD: planets the player isn't currently on (Warm/Cold tier per
    /// PlanetSimulationManager) get their animals' per-turn AI/movement decisions
    /// throttled to every few turns instead of every single turn. Animals still exist,
    /// still count toward spawn caps, and still get a full decision on the turns they
    /// ARE processed - this only reduces how OFTEN idle-planet wildlife re-evaluates,
    /// it never affects any civilization's units, AI, or turn processing.
    /// </summary>
    private bool ShouldSimulateAnimalThisTurn(CombatUnit unit, int currentTurnNumber, Dictionary<int, bool> cache)
    {
        if (!cache.TryGetValue(unit.planetIndex, out bool shouldSimulate))
        {
            shouldSimulate = PlanetSimulationManager.ShouldSimulateThisTurn(unit.planetIndex, currentTurnNumber);
            cache[unit.planetIndex] = shouldSimulate;
        }
        return shouldSimulate;
    }

    /// <summary>
    /// Coroutine version that yields between animals when the frame budget is used.
    /// </summary>
    private IEnumerator MoveAllAnimalsCoroutine()
    {
        CleanupOldAttackRecords();
        const double SLICE_SECONDS = 0.006;
        double sliceStart = Time.realtimeSinceStartupAsDouble;
        int currentTurnNumber = GameManager.Instance != null ? GameManager.Instance.currentTurn : 0;
        var tierByPlanet = tierByPlanetBuffer;
        tierByPlanet.Clear();
        // Snapshot: animals can die or spawn while the coroutine is suspended between frames.
        var snapshot = new List<CombatUnit>(activeAnimals);
        for (int i = 0; i < snapshot.Count; i++)
        {
            var unit = snapshot[i];
            if (unit == null) { activeAnimals.Remove(unit); activeAnimalSet.Remove(unit); continue; }
            if (!ShouldSimulateAnimalThisTurn(unit, currentTurnNumber, tierByPlanet)) continue;
            ProcessSingleAnimalTurn(unit);
            if (i + 1 < snapshot.Count && Time.realtimeSinceStartupAsDouble - sliceStart >= SLICE_SECONDS)
            {
                yield return null;
                sliceStart = Time.realtimeSinceStartupAsDouble;
            }
        }
    }

    private bool TryMoveAnimalTo(CombatUnit unit, int targetTileIndex)
    {
        if (unit == null || targetTileIndex < 0 || targetTileIndex == unit.currentTileIndex)
            return false;

        int tileBefore = unit.currentTileIndex;
        int movePointsBefore = unit.currentMovePoints;
        bool wasMovingBefore = unit.isMoving;

        unit.MoveTo(targetTileIndex);

        return unit.currentTileIndex != tileBefore
            || unit.currentMovePoints != movePointsBefore
            || (!wasMovingBefore && unit.isMoving);
    }

    private bool TryAnimalAttack(CombatUnit attacker, BaseUnit defender)
    {
        if (attacker == null || defender == null || !attacker.HasAttackPoints())
            return false;

        int attackPointsBefore = attacker.CurrentAttackPoints;
        int movePointsBefore = attacker.currentMovePoints;

        // Workers are civilians. Animal contact kills them through the canonical
        // civilian service and still consumes the animal's normal attack action.
        if (defender is WorkerUnit civilian)
        {
            attacker.Attack(civilian);
            return attacker.CurrentAttackPoints < attackPointsBefore
                || attacker.currentMovePoints != movePointsBefore
                || attacker.hasActedThisTurn;
        }

        if (defender is not CombatUnit combatDefender)
            return false;

        // Animal attacks on military units are tactical battles. Committing to the
        // fight ends the animal's movement even while a player battle preview is pending.
        if (!attacker.TryStartBattle(combatDefender, out _))
            return false;

        attacker.DeductMovePoints(attacker.currentMovePoints);
        attacker.ConsumeAction();
        return true;
    }

    private void ProcessSingleAnimalTurn(CombatUnit unit, int hostileRange = 0, int fallbackTile = -1)
    {
        if (unit == null || unit.data == null)
            return;

        unit.ResetForNewTurn();

        var ts = TileSystem.GetForPlanet(unit.planetIndex) ?? TileSystem.Instance;
        var tileData = ts != null ? ts.GetTileData(unit.currentTileIndex) : null;
        if (tileData == null) return;

        int maxIterations = Mathf.Max(8, unit.currentMovePoints * 4);
        int iterations = 0;

        while (unit.currentMovePoints > 0)
        {
            iterations++;
            if (iterations > maxIterations)
            {
                Debug.LogWarning($"[AnimalManager] Breaking possible infinite animal turn loop for {unit.name} on tile {unit.currentTileIndex} with mp={unit.currentMovePoints}");
                break;
            }

            int tileBefore = unit.currentTileIndex;
            int movePointsBefore = unit.currentMovePoints;
            bool wasMovingBefore = unit.isMoving;
            bool moved = false;
            if (hostileRange > 0)
            {
                moved = HandlePredatorMovement(unit, hostileRange) || (fallbackTile >= 0 && MoveToward(unit, fallbackTile));
                if (!moved) break;
            }
            else switch (unit.data.animalBehavior)
            {
                case AnimalBehaviorType.Predator:
                    moved = HandlePredatorMovement(unit);
                    break;
                case AnimalBehaviorType.Prey:
                    moved = HandlePreyMovement(unit);
                    break;
                case AnimalBehaviorType.Neutral:
                default:
                    moved = HandleNeutralMovement(unit);
                    break;
            }
            if (!moved) moved = HandleNeutralMovement(unit);
            if (!moved) break;

            bool madeProgress = unit.currentTileIndex != tileBefore
                || unit.currentMovePoints != movePointsBefore
                || (!wasMovingBefore && unit.isMoving);
            if (!madeProgress)
            {
                Debug.LogWarning($"[AnimalManager] Animal action reported success without progress for {unit.name} at tile {unit.currentTileIndex}; breaking loop.");
                break;
            }

            try { if (unit.isMoving) break; } catch { }
        }
    }
    
    // Movement now uses BaseUnit.currentMovePoints and BaseUnit.DeductMovePoints
    
    /// <summary>
    /// Clean up attack records older than PREY_MEMORY_TURNS
    /// </summary>
    private void CleanupOldAttackRecords()
    {
        if (recentlyAttackedAnimals.Count == 0) return;
        var currentTurn = GameManager.Instance.currentTurn;
        expiredAttackRecordBuffer.Clear();
        foreach (var kvp in recentlyAttackedAnimals)
            if (currentTurn - kvp.Value > PREY_MEMORY_TURNS)
                expiredAttackRecordBuffer.Add(kvp.Key);

        for (int i = 0; i < expiredAttackRecordBuffer.Count; i++)
            recentlyAttackedAnimals.Remove(expiredAttackRecordBuffer[i]);
        expiredAttackRecordBuffer.Clear();
    }
    
    /// <summary>
    /// Handle movement for predator animals - actively hunt civilization units
    /// </summary>
    private bool MoveToward(CombatUnit unit, int targetTile)
    {
        var tiles = TileSystem.GetForPlanet(unit.planetIndex) ?? TileSystem.Instance;
        if (tiles == null) return false;
        int best = -1, bestDistance = tiles.GetTileDistance(unit.currentTileIndex, targetTile);
        foreach (int destination in GetReachableAnimalDestinations(unit, GetAnimalSearchRange(unit)))
        {
            int distance = tiles.GetTileDistance(destination, targetTile);
            if (distance >= 0 && distance < bestDistance) { best = destination; bestDistance = distance; }
        }
        return best >= 0 && TryMoveAnimalTo(unit, best);
    }

    private bool HandlePredatorMovement(CombatUnit predator, int searchRange = 3)
    {
        // Check if predator has movement points
    if (predator.currentMovePoints <= 0) return false;

        var target = FindNearestCivilizationUnit(predator, searchRange);
        var bandTarget = FindNearestBand(predator, searchRange);
        if (target == null && bandTarget == null) return false;

        var ts = TileSystem.GetForPlanet(predator.planetIndex) ?? TileSystem.Instance;
        float unitDistance = target != null && ts != null ? ts.GetTileDistance(predator.currentTileIndex, target.currentTileIndex) : float.MaxValue;
        float bandDistance = bandTarget != null && ts != null ? ts.GetTileDistance(predator.currentTileIndex, bandTarget.CurrentTileIndex) : float.MaxValue;
        if (bandDistance <= unitDistance)
        {
            if (bandDistance <= 1f)
            {
                CampaignEngagementService.AttackBand(predator, bandTarget, out _);
                return true;
            }
            target = null;
        }

        // If we're already adjacent to the target, perform an attack instead of moving
        float distToTarget = target != null ? unitDistance : bandDistance;
        if (distToTarget <= 1f)
        {
            return TryAnimalAttack(predator, target);
        }

        // Not adjacent: choose the best reachable tile this turn, not just a neighbor.
        var validDestinations = GetReachableAnimalDestinations(predator, GetAnimalSearchRange(predator));

        if (validDestinations.Count == 0) return false;

        // Find the destination that gets us closest to the target
        int bestDestination = validDestinations[0];
        int targetTile = target != null ? target.currentTileIndex : bandTarget.CurrentTileIndex;
        float minDistance = ts != null ? ts.GetTileDistance(bestDestination, targetTile) : float.MaxValue;

        foreach (var destination in validDestinations)
        {
            float distance = ts != null ? ts.GetTileDistance(destination, targetTile) : float.MaxValue;
            if (distance < minDistance)
            {
                minDistance = distance;
                bestDestination = destination;
            }
        }

        return TryMoveAnimalTo(predator, bestDestination);
    }
    
    /// <summary>
    /// Handle movement for prey animals - avoid civilization units unless recently attacked
    /// </summary>
    private bool HandlePreyMovement(CombatUnit prey)
    {
        // Check if prey has movement points
        if (prey.currentMovePoints <= 0) return false;
        
        bool wasAttacked = WasRecentlyAttacked(prey);

        var ts = TileSystem.GetForPlanet(prey.planetIndex) ?? TileSystem.Instance;

        if (wasAttacked)
        {
            // Prey was recently attacked, so it's aggressive and will hunt like a predator
            return HandlePredatorMovement(prey); // Use predator logic for aggressive behavior
        }

        // If not aggressive, check for nearby traps that attract animals
        if (ImprovementManager.Instance != null)
        {
            int? trapTile = ImprovementManager.Instance.GetNearestTrapForAnimals(prey.planetIndex, prey.currentTileIndex, 6);
            if (trapTile.HasValue)
            {
                ts = TileSystem.GetForPlanet(prey.planetIndex) ?? TileSystem.Instance;
                if (HasReachablePathThisTurn(prey, trapTile.Value))
                {
                    return TryMoveAnimalTo(prey, trapTile.Value);
                }

                var validDestinations = GetReachableAnimalDestinations(prey, GetAnimalSearchRange(prey, 4, 8));

                if (validDestinations.Count > 0)
                {
                    int bestDestination = validDestinations[0];
                    float minDistance = ts != null ? ts.GetTileDistance(bestDestination, trapTile.Value) : float.MaxValue;
                    foreach (var destination in validDestinations)
                    {
                        float distance = ts != null ? ts.GetTileDistance(destination, trapTile.Value) : float.MaxValue;
                        if (distance < minDistance)
                        {
                            minDistance = distance;
                            bestDestination = destination;
                        }
                    }

                    return TryMoveAnimalTo(prey, bestDestination);
                }
            }
        }

        // Normal prey behavior - try to flee from civilization units
        int? fleeDestination = GetFleeDirection(prey);
        if (fleeDestination.HasValue)
        {
            return TryMoveAnimalTo(prey, fleeDestination.Value);
        }
        
        return false;
    }
    
    /// <summary>
    /// Handle movement for neutral animals - random movement (original behavior)
    /// </summary>
    private bool HandleNeutralMovement(CombatUnit unit)
    {
        // Check if unit has movement points
        if (unit.currentMovePoints <= 0) return false;
        var ts = TileSystem.GetForPlanet(unit.planetIndex) ?? TileSystem.Instance;
        
        // First, check for nearby traps that attract animals
        if (ImprovementManager.Instance != null)
        {
            int? trapTile = ImprovementManager.Instance.GetNearestTrapForAnimals(unit.planetIndex, unit.currentTileIndex, 6);
            if (trapTile.HasValue)
            {
                if (HasReachablePathThisTurn(unit, trapTile.Value))
                {
                    return TryMoveAnimalTo(unit, trapTile.Value);
                }

                var trapValidDestinations = GetReachableAnimalDestinations(unit, GetAnimalSearchRange(unit, 4, 8));

                if (trapValidDestinations.Count > 0)
                {
                    int bestDestination = trapValidDestinations[0];
                    float minDistance = ts != null ? ts.GetTileDistance(bestDestination, trapTile.Value) : float.MaxValue;
                    foreach (var destination in trapValidDestinations)
                    {
                        float distance = ts != null ? ts.GetTileDistance(destination, trapTile.Value) : float.MaxValue;
                        if (distance < minDistance)
                        {
                            minDistance = distance;
                            bestDestination = destination;
                        }
                    }

                    return TryMoveAnimalTo(unit, bestDestination);
                }
            }
        }

        var validDestinations = GetReachableAnimalDestinations(unit, GetAnimalSearchRange(unit));

        if (validDestinations.Count > 0)
        {
            int targetTile = validDestinations[Random.Range(0, validDestinations.Count)];
            return TryMoveAnimalTo(unit, targetTile);
        }
        
        return false;
    }

    void TrySpawn(AnimalSpawnRule rule, int pIndex = -1)
    {
        if (debugSpawning) Debug.Log($"[AnimalManager] TrySpawn for rule={rule?.unitData?.unitName ?? "<null>"} planet={pIndex}");
        // Determine target planet (default to current)
        if (pIndex < 0) pIndex = GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : 0;
        var planet = GameManager.Instance?.GetPlanetGenerator(pIndex);
        var continentManager = planet != null ? planet.GetComponent<global::ContinentManager>() : null;
        int tileCount = planet != null && planet.Grid != null ? planet.Grid.TileCount : 0;
        if (tileCount == 0) return;
        if (debugSpawning) Debug.Log($"[AnimalManager] PlanetIndex={pIndex} tileCount={tileCount}");
        var ts = TileSystem.GetForPlanet(pIndex) ?? TileSystem.Instance;
        if (ts == null || !ts.IsReady())
        {
            Debug.LogWarning("[AnimalManager] TileSystem not ready; cannot spawn animals.");
            return;
        }

        // Rejection sampling: randomly probe tiles instead of scanning every tile on the planet.
        // This turns O(tileCount) into O(maxAttempts) which is bounded and much cheaper.
        int maxAttempts = Mathf.Min(rule.hillsOnly || rule.nearFreshWater ? 600 : 200, tileCount);
        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            int i = Random.Range(0, tileCount);
            var tile = ts.GetTileData(i);
            if (tile == null) continue;

            if (!IsHabitat(rule, tile, i, ts)) continue;
            if (continentManager != null && !continentManager.CanAnimalSpawnOnTile(rule.unitData, i)) continue;
            if (IsTileOccupiedByUnitOrCity(pIndex, i)) continue;

            SpawnAnimalAtTile(rule, pIndex, i);
            return;
        }

        if (debugSpawning) Debug.LogWarning($"[AnimalManager] No valid tile found after {maxAttempts} attempts for {rule?.unitData?.unitName}");
    }

    // Instantiate and register an animal at the specified tile index (shared helper)
    private CombatUnit SpawnAnimalAtTile(AnimalSpawnRule rule, int pIndex, int chosenIndex)
    {
        var planet = GameManager.Instance?.GetPlanetGenerator(pIndex);
        var ts = TileSystem.GetForPlanet(pIndex) ?? TileSystem.Instance;
        if (ts == null) return null;

        // Match ResourceManager placement: surface-aware position (includes tile elevation)
        Vector3 surfacePos = ts.GetTileSurfacePosition(chosenIndex, 0f);
        var tileData = ts != null ? ts.GetTileDataFromPlanet(chosenIndex, pIndex) : null;

        var animalPrefab = rule.unitData.GetPrefab();
        if (animalPrefab == null)
        {
            Debug.LogError($"[AnimalManager] Cannot spawn animal {rule.unitData.unitName}: prefab not found in Addressables. Make sure prefab is marked as Addressable with address matching unitName.");
            return null;
        }

        var go = Instantiate(animalPrefab, surfacePos, Quaternion.identity);

        // Match ResourceManager hierarchy parenting rules: prefer dedicated roots when present.
        try
        {
            if (planet != null)
            {
                Transform parent = null;
                if (planet.resourcesRoot != null)
                    parent = planet.resourcesRoot.transform;
                else if (tileData != null && tileData.isLand && planet.surfaceRoot != null)
                    parent = planet.surfaceRoot.transform;
                else if (tileData != null && !tileData.isLand && planet.underwaterRoot != null)
                    parent = planet.underwaterRoot.transform;
                else
                    parent = planet.transform;

                if (parent != null)
                    go.transform.SetParent(parent, true);
            }
        }
        catch { }

        var unit = go.GetComponent<CombatUnit>();
        if (unit == null)
        {
            Debug.LogError($"[AnimalManager] Spawned prefab for {rule.unitData.unitName} is missing CombatUnit component.");
            Destroy(go);
            return null;
        }

        unit.Initialize(rule.unitData, null);
        unit.planetIndex = pIndex;
        unit.currentTileIndex = chosenIndex;

        var chosenTile = ts.GetTileData(chosenIndex);
        var spawnLayer = UnitLayerRules.GetSpawnLayerForUnit(unit, chosenTile);
        if (!LayerConversion.TryToTileLayer(spawnLayer, out var occLayer)) occLayer = TileLayer.Surface;
        unit.currentLayer = occLayer;
        unit.PositionUnitOnSurface(null, chosenIndex);

        // Ensure the unit is registered in the global registry before claiming occupancy.
        try { unit.RegisterToRegistry(); } catch { }

        try { (TileOccupancyManager.GetForPlanet(pIndex) ?? TileOccupancyManager.Instance)?.SetOccupant(chosenIndex, unit.gameObject, unit.currentLayer); } catch { }

        // Register with HexMapChunkManager so this animal is teleported when its column wraps
        try
        {
            var mgr = FindObjectsByType<HexMapChunkManager>().FirstOrDefault(m => m.PlanetGenerator == planet);
            if (mgr != null)
            {
                mgr.RegisterObjectForWrapAtTile(chosenIndex, unit.gameObject);
            }
        }
        catch { }

        // Match ResourceManager: ensure prefab pivot/bounds sit on the terrain surface.
        // This prevents "spawned but invisible" cases where the model is buried below the terrain.
        try
        {
            float surfaceY = surfacePos.y;
            float lowest = float.MaxValue;
            var rends = unit.gameObject.GetComponentsInChildren<Renderer>(true);
            foreach (var r in rends)
            {
                if (r == null) continue;
                lowest = Mathf.Min(lowest, r.bounds.min.y);
            }
            var cols = unit.gameObject.GetComponentsInChildren<Collider>(true);
            foreach (var c in cols)
            {
                if (c == null) continue;
                lowest = Mathf.Min(lowest, c.bounds.min.y);
            }
            if (lowest != float.MaxValue)
            {
                float delta = surfaceY - lowest;
                if (Mathf.Abs(delta) > 0.0001f)
                    unit.transform.position = unit.transform.position + new Vector3(0f, delta, 0f);
            }
        }
        catch { }

        activeAnimals.Add(unit); activeAnimalSet.Add(unit);
        // Ensure registry contains the instance and emit diagnostics to help track disappearing animals
        try { unit.RegisterToRegistry(); } catch { }
        unit.gameObject.SetActive(true);
        if (debugSpawning)
        {
            // Capture component list early (helps identify self-destruct scripts on the prefab).
            try
            {
                int id = unit.gameObject.GetRuntimeId();
                var mbs = unit.gameObject.GetComponentsInChildren<MonoBehaviour>(true);
                var sb = new System.Text.StringBuilder(512);
                sb.AppendLine($"Components on '{unit.gameObject.name}' (id={id}):");
                if (mbs != null)
                {
                    for (int i = 0; i < mbs.Length; i++)
                    {
                        var mb = mbs[i];
                        if (mb == null) { sb.AppendLine($"  [{i}] <missing script>"); continue; }
                        sb.AppendLine($"  [{i}] {mb.GetType().FullName} enabled={mb.enabled}");
                    }
                }
                else
                {
                    sb.AppendLine("  <none>");
                }
                _spawnComponentDumpById[id] = sb.ToString();
            }
            catch { }

            string parentName = unit.transform.parent != null ? unit.transform.parent.name : "<none>";
            bool parentActiveSelf = unit.transform.parent != null ? unit.transform.parent.gameObject.activeSelf : false;
            string sceneName = unit.gameObject.scene.IsValid() ? unit.gameObject.scene.name : "<invalid>";
            string layerName = LayerMask.LayerToName(unit.gameObject.layer);
            if (string.IsNullOrEmpty(layerName)) layerName = unit.gameObject.layer.ToString();
            var rends = unit.gameObject.GetComponentsInChildren<Renderer>(true);
            int rendererCount = rends != null ? rends.Length : 0;
            string rend0 = "<none>";
            if (rends != null && rends.Length > 0 && rends[0] != null)
            {
                var b = rends[0].bounds;
                rend0 = $"{rends[0].GetType().Name} enabled={rends[0].enabled} min={b.min.ToString("F2")} max={b.max.ToString("F2")}";
            }
            Debug.Log(
                $"[AnimalManager] Spawn diagnostics: id={unit.gameObject.GetRuntimeId()} " +
                $"activeSelf={unit.gameObject.activeSelf} activeInHierarchy={unit.gameObject.activeInHierarchy} " +
                $"scene={sceneName} layer={layerName} " +
                $"hp={unit.currentHealth}/{unit.MaxHealth} " +
                $"pos={unit.transform.position.ToString("F2")} scale={unit.transform.lossyScale.ToString("F3")} " +
                $"parent={parentName} parentActiveSelf={parentActiveSelf} " +
                $"registryHas={(UnitRegistry.GetObject(unit.gameObject.GetRuntimeId()) != null)} " +
                $"renderers={rendererCount} rend0={rend0}"
            );

            // Verify the object still exists after a couple frames (catches immediate cleanup/disable).
            StartCoroutine(VerifySpawnedAnimal(unit, pIndex, chosenIndex));
        }
        unit.OnDeath += () =>
        {
            activeAnimals.Remove(unit); activeAnimalSet.Remove(unit);
            recentlyAttackedAnimals.Remove(unit);
            UnitRegistry.Unregister(unit.gameObject);
        };

        if (debugSpawning) Debug.Log($"[AnimalManager] Spawned {rule?.unitData?.unitName ?? "<unknown>"} at tile {chosenIndex} on planet {pIndex}");
        return unit;
    }

    private IEnumerator VerifySpawnedAnimal(CombatUnit unit, int pIndex, int tileIndex)
    {
        // 1 frame later
        yield return null;
        if (unit == null || unit.gameObject == null)
        {
            Debug.LogWarning($"[AnimalManager] VerifySpawn: animal destroyed after 1 frame (planet={pIndex} tile={tileIndex})");
            yield break;
        }
        Debug.Log(
            $"[AnimalManager] VerifySpawn(1f): id={unit.gameObject.GetRuntimeId()} " +
            $"activeSelf={unit.gameObject.activeSelf} activeInHierarchy={unit.gameObject.activeInHierarchy} " +
            $"pos={unit.transform.position.ToString("F2")} parent={(unit.transform.parent != null ? unit.transform.parent.name : "<none>")}"
        );

        // 10 more frames later
        for (int i = 0; i < 10; i++) yield return null;
        if (unit == null || unit.gameObject == null)
        {
            Debug.LogWarning($"[AnimalManager] VerifySpawn: animal destroyed after ~11 frames (planet={pIndex} tile={tileIndex})");
            yield break;
        }
        Debug.Log(
            $"[AnimalManager] VerifySpawn(11f): id={unit.gameObject.GetRuntimeId()} " +
            $"activeSelf={unit.gameObject.activeSelf} activeInHierarchy={unit.gameObject.activeInHierarchy} " +
            $"pos={unit.transform.position.ToString("F2")} parent={(unit.transform.parent != null ? unit.transform.parent.name : "<none>")}"
        );
    }

    internal bool TryGetSpawnComponentDump(int instanceId, out string dump) => _spawnComponentDumpById.TryGetValue(instanceId, out dump);

    internal void ClearSpawnComponentDump(int instanceId)
    {
        if (_spawnComponentDumpById.ContainsKey(instanceId))
            _spawnComponentDumpById.Remove(instanceId);
    }

    /// <summary>
    /// Returns true if the tile has a unit or city on the surface layer (one unit per tile — used to avoid spawning on occupied tiles).
    /// </summary>
    private static readonly List<Band> bandsHere = new List<Band>(4);

    private static bool IsTileOccupiedByUnitOrCity(int planetIndex, int tileIndex)
    {
        // A Band is neither a unit nor a city. Wild animals appear neither in its camp nor right beside it.
        if (WorldSpatialIndex.QueryBands(planetIndex, tileIndex, 1, bandsHere) > 0) return true;
        var occ = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;
        if (occ == null) return false;
        var obj = occ.GetOccupantObject(tileIndex, TileLayer.Surface);
        if (obj == null) return false;
        return obj.GetComponent<BaseUnit>() != null || obj.GetComponent<City>() != null || obj.GetComponent<Band>() != null || obj.GetComponent<Herd>() != null;
    }
    
    /// <summary>
    /// Remove an animal from the manager (called when hunted or killed)
    /// </summary>
    public void RemoveAnimal(CombatUnit animal)
    {
        if (animal == null) return;
        
        activeAnimals.Remove(animal); activeAnimalSet.Remove(animal);
        recentlyAttackedAnimals.Remove(animal);
        UnitRegistry.Unregister(animal.gameObject);
}
    
    /// <summary>
    /// Get all active animals (for UI or other systems to query)
    /// </summary>
    public List<CombatUnit> GetActiveAnimals()
    {
        return new List<CombatUnit>(activeAnimals);
    }
    
    /// <summary>
    /// Get animals at a specific tile
    /// </summary>
    public List<CombatUnit> GetAnimalsAtTile(int tileIndex, int planetIndex = -1)
    {
        var result = new List<CombatUnit>();
        if (planetIndex < 0) planetIndex = GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : 0;
        var onTile = WorldSpatialIndex.Units.GetAt(planetIndex, tileIndex);
        for (int i = 0; i < onTile.Count; i++)
        {
            if (onTile[i] is CombatUnit animal && animal != null && activeAnimalSet.Contains(animal))
                result.Add(animal);
        }
        return result;
    }
    
    /// <summary>
    /// Get animals adjacent to a specific tile (for hunting range checks)
    /// </summary>
    public List<CombatUnit> GetAnimalsNearTile(int tileIndex, int planetIndex = -1)
    {
        var result = new List<CombatUnit>();
        if (planetIndex < 0) planetIndex = GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : 0;
        
        // Animals on the tile
        result.AddRange(GetAnimalsAtTile(tileIndex, planetIndex));
        
        // Animals on adjacent tiles
        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        if (ts != null)
        {
            var neighbors = ts.GetNeighbors(tileIndex);
            foreach (int neighbor in neighbors)
            {
                result.AddRange(GetAnimalsAtTile(neighbor, planetIndex));
            }
        }
        
        return result;
    }
}
