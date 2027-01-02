using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using System.Linq;

/// <summary>Common path/cost/passability contract for surface and space movement domains.</summary>
public interface IUnitMovementDomain
{
    IReadOnlyList<int> FindPath(BaseUnit unit, int destination);
    bool CanEnter(BaseUnit unit, int location);
    int GetMovementCost(BaseUnit unit, int location);
}

public class UnitMovementController : MonoBehaviour, IUnitMovementDomain
{
    public static UnitMovementController Instance { get; private set; }
    private HexGrid grid;
    private PlanetGenerator planet;
    
    [Header("Movement Settings")]
    [SerializeField] private float moveSpeed = 5f;
    // Authored for the original tile size; crossing a tile takes the same time at any map scale.
    private float TravelSpeed => moveSpeed * GameManager.MapPhysicalScale;
    [SerializeField, Min(0f)] private float softStartSeconds = UnitVisualMotion.RampSeconds;
    [SerializeField] private AnimationCurve movementCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
    [SerializeField, Range(0f, 0.45f)] private float visualCornerCutFraction = UnitVisualMotion.CornerCut;
    [SerializeField, Min(2)] private int visualCurveSamplesPerTile = UnitVisualMotion.SamplesPerTile;
    [SerializeField, Min(0.05f)] private float turnLookahead = UnitVisualMotion.Lookahead;

    private const int MaxPathSearchNodes = 10000;

    // A* mode: when true, uses hex distance heuristic for faster pathfinding.
    // Admissible heuristic = GetWrappedHexDistance * minMoveCost guarantees optimality.
    [Header("Pathfinding")]
    [SerializeField] private bool useAStarHeuristic = true;
    private const float MIN_MOVE_COST = 1f; // minimum possible single-step cost (Plains = 1)

    // Path cache: avoids recomputing identical paths within the same turn.
    // Key = (planet, start, end, unitInstanceId, requirePassable), Value = (path, turn).
    private readonly Dictionary<(int, int, int, int, bool), (List<int> path, int turn)> pathCache = new(32);
    private const int PATH_CACHE_MAX = 64;

    // Telemetry counters (reset each turn, readable by AIDebugOverlay)
    public int PathExpansions { get; private set; }
    public int PathAborts { get; private set; }
    public int PathCacheHits { get; private set; }
    public int PathQueries { get; private set; }

    public void ResetPathTelemetry()
    {
        PathExpansions = 0;
        PathAborts = 0;
        PathCacheHits = 0;
        PathQueries = 0;
    }

    public void ClearPathCache()
    {
        pathCache.Clear();
    }

    internal sealed class MinHeap
    {
        private readonly List<(int tile, float priority, float cost)> heap = new List<(int, float, float)>();

        public int Count => heap.Count;
        public void Clear() => heap.Clear();

        // Deterministic comparison: primary by cost, secondary by tile index to
        // guarantee the same path is returned for equal-cost alternatives.
        private static bool LessThan((int tile, float priority, float cost) a, (int tile, float priority, float cost) b)
        {
            if (a.priority != b.priority) return a.priority < b.priority;
            return a.tile < b.tile;
        }

        public void Enqueue(int tile, float priority, float cost = 0f)
        {
            heap.Add((tile, priority, cost));
            int i = heap.Count - 1;
            while (i > 0)
            {
                int p = (i - 1) / 2;
                if (LessThan(heap[i], heap[p])) { var tmp = heap[i]; heap[i] = heap[p]; heap[p] = tmp; i = p; }
                else break;
            }
        }

        public int Dequeue() => Dequeue(out _);

        public int Dequeue(out float priority) => Dequeue(out priority, out _);

        public int Dequeue(out float priority, out float cost)
        {
            var min = heap[0];
            priority = min.priority;
            cost = min.cost;
            var last = heap[heap.Count - 1];
            heap.RemoveAt(heap.Count - 1);
            if (heap.Count > 0) { heap[0] = last; SiftDown(0); }
            return min.tile;
        }

        private void SiftDown(int i)
        {
            int n = heap.Count;
            while (true)
            {
                int l = 2 * i + 1, r = 2 * i + 2, s = i;
                if (l < n && LessThan(heap[l], heap[s])) s = l;
                if (r < n && LessThan(heap[r], heap[s])) s = r;
                if (s != i) { var tmp = heap[i]; heap[i] = heap[s]; heap[s] = tmp; i = s; }
                else break;
            }
        }
    }

    private readonly MinHeap openSet = new MinHeap();
    private readonly Dictionary<int, float> bestCost = new Dictionary<int, float>();
    private readonly Dictionary<int, int> cameFrom = new Dictionary<int, int>();
    // Track active move coroutines per-unit so they can be cancelled from BaseUnit (failsafe, interruptions)
    private readonly Dictionary<int, Coroutine> _activeMoveCoroutines = new Dictionary<int, Coroutine>();
    private readonly Dictionary<int, Coroutine> activeBandMoveCoroutines = new Dictionary<int, Coroutine>();
    // Tiles a unit already owns in the simulation but whose model has not visibly reached yet.
    private readonly Dictionary<int, List<int>> _visualRoutes = new Dictionary<int, List<int>>();

    /// <summary>
    /// Raised when the model of a unit or Band arrives at a tile of its route, or its order ends.
    /// </summary>
    public static event System.Action<MonoBehaviour> VisualRouteAdvanced;

    void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }

        // Initial attempt to find references in scene
        FindReferencesInCurrentScene();
    }

    void Start()
    {
        // Resume queued movement when a civ ends its turn (so continuations happen after End Turn)
        if (TurnManager.Instance != null)
        {
            TurnManager.Instance.OnCivTurnEnded += HandleTurnChanged;
            TurnManager.Instance.OnTurnChanged += HandleBandTurnStarted;
        }
    }

    void OnDestroy()
    {
        if (TurnManager.Instance != null)
        {
            TurnManager.Instance.OnCivTurnEnded -= HandleTurnChanged;
            TurnManager.Instance.OnTurnChanged -= HandleBandTurnStarted;
        }
    }

    private void HandleBandTurnStarted(Civilization civ, int round)
    {
        if (civ?.bands == null) return;
        foreach (var band in civ.bands.ToArray())
            if (band != null && band.HasMoveOrder && !HasActiveBandMove(band)) ExecuteBandMovement(band);
    }

    private void HandleTurnChanged(Civilization civ, int round)
    {
        if (civ == null) return;

        try
        {
            if (civ.combatUnits != null)
            {
                foreach (var cu in civ.combatUnits)
                {
                    if (cu == null) continue;
                    if (cu.moveOrderPath != null && cu.moveOrderNextStep < cu.moveOrderPath.Count && !cu.isMoving)
                    {
                        ExecuteMovement(cu);
                    }
                }
            }

            if (civ.workerUnits != null)
            {
                foreach (var wu in civ.workerUnits)
                {
                    if (wu == null) continue;
                    if (wu.moveOrderPath != null && wu.moveOrderNextStep < wu.moveOrderPath.Count && !wu.isMoving)
                    {
                        ExecuteMovement(wu);
                    }
                }
            }
        }
        catch (System.Exception ex)
        {
            Debug.LogError($"[UnitMoveCtrl] HandleTurnChanged EXCEPTION: {ex.Message}\n{ex.StackTrace}");
        }
    }
    
    /// <summary>
    /// Set references from GameManager after generators are created
    /// </summary>
    public void SetReferences(HexGrid icoGrid, PlanetGenerator planetGen)
    {
        grid = icoGrid;
        planet = planetGen;
}
    
    /// <summary>
    /// Find all necessary references in the current scene (fallback method)
    /// </summary>
    public void FindReferencesInCurrentScene()
    {
        // Find HexGrid directly in the current scene via PlanetGenerator
        // Use GameManager API for multi-planet support
        if (planet == null)
        {
            planet = GameManager.Instance?.GetCurrentPlanetGenerator();
        }
        
        if (grid == null && planet != null)
        {
            grid = planet.Grid;
        }
// If we still don't have grid but we have planet, try to get grid from planet
        if (grid == null && planet != null)
        {
            grid = planet.Grid;
}
    }

    /// <summary>
    /// Finds a path (list of tile indices) from start to end using A*, considering each tile's movement cost.
    /// Flat-map only; uses TileSystem for neighbors and costs.
    /// When a unit is in orbit, uses flat orbit movement cost and skips terrain restrictions.
    /// Returns null if unreachable.
    /// </summary>
    public List<int> FindPath(int startIndex, int endIndex, BaseUnit unit = null)
    {
        int planetIndex = unit != null ? unit.planetIndex : (GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : 0);
        return FindPathOnPlanet(startIndex, endIndex, planetIndex, unit, false);
    }

    public List<int> FindPathForHerd(Herd herd, int destination) =>
        herd == null ? null : FindPathOnPlanet(herd.currentTileIndex, destination, herd.planetIndex, null, true, true);

    public List<int> FindPathForBand(Band band, int destination)
    {
        return band == null ? null : FindPathOnPlanet(band.CurrentTileIndex, destination, band.PlanetIndex, null, true);
    }

    // requireWalkableLand: bands have no unit-type rules, so they must be kept to passable land explicitly.
    private List<int> FindPathOnPlanet(int startIndex, int endIndex, int pIndex, BaseUnit unit, bool requireWalkableLand, bool herdPath = false)
    {
        PathQueries++;
        var ts = TileSystem.GetForPlanet(pIndex) ?? TileSystem.Instance;
        if (ts == null || !ts.IsReady())
        {
            Debug.LogWarning("[UnitMovementController] Pathfinding error: TileSystem not ready.");
            return null;
        }

        var startTile = ts.GetTileData(startIndex);
        var endTile = ts.GetTileData(endIndex);

        if (startTile == null || endTile == null)
        {
            Debug.LogWarning($"[UnitMovementController] Pathfinding error: Tiles invalid. Start: {startIndex}, End: {endIndex}");
            return null;
        }

        if (startIndex == endIndex)
            return new List<int>();

        // ── Path cache lookup ──
        int unitId = unit != null ? unit.GetRuntimeId() : 0;
        int currentTurn = GameManager.Instance != null ? GameManager.Instance.currentTurn : 0;
        var cacheKey = (pIndex, startIndex, endIndex, unitId, requireWalkableLand);
        var group = unit?.GetStackedUnits();
        bool cacheable = !requireWalkableLand && (group == null || group.Count == 0);
        // Band paths depend on live occupancy, which may change repeatedly within one turn.
        if (cacheable && pathCache.TryGetValue(cacheKey, out var cached) && cached.turn == currentTurn)
        {
            PathCacheHits++;
            return cached.path != null ? new List<int>(cached.path) : null;
        }

        bool isOrbit = unit != null && unit.currentLayer == TileLayer.Orbit;
        var bandOccupancy = requireWalkableLand ? TileOccupancyManager.GetForPlanet(pIndex) ?? TileOccupancyManager.Instance : null;
        int orbitCost = BiomeHelper.DefaultOrbitMovementCost;
        if (isOrbit)
        {
            var cu = unit as CombatUnit;
            if (cu != null && cu.data != null)
                orbitCost = 1;
        }

        // A* when heuristic enabled, Dijkstra (h=0) otherwise.
        // Heuristic: hex distance * min move cost is admissible (never overestimates).
        bool useHeuristic = useAStarHeuristic && !isOrbit;
        openSet.Clear();
        bestCost.Clear();
        cameFrom.Clear();

        bestCost[startIndex] = 0f;
        float h0 = useHeuristic ? ts.GetWrappedHexDistance(startIndex, endIndex) * MIN_MOVE_COST : 0f;
        openSet.Enqueue(startIndex, h0);

        int expanded = 0;

        while (openSet.Count > 0)
        {
            int current = openSet.Dequeue(out _, out float currentG);
            if (currentG > bestCost[current])
                continue;

            if (current == endIndex)
            {
                var path = new List<int>();
                int trace = endIndex;
                while (trace != startIndex)
                {
                    path.Add(trace);
                    if (!cameFrom.TryGetValue(trace, out int prev))
                    {
                        if (cacheable) CacheResult(cacheKey, null, currentTurn);
                        return null;
                    }
                    trace = prev;
                }
                path.Reverse();
                PathExpansions += expanded;
                if (cacheable) CacheResult(cacheKey, path, currentTurn);
                return path;
            }

            expanded++;
            if (expanded > MaxPathSearchNodes)
            {
                PathAborts++;
                PathExpansions += expanded;
                Debug.LogWarning($"[UnitMovementController] Aborting path search: expanded > {MaxPathSearchNodes} nodes (start={startIndex} end={endIndex})");
                if (cacheable) CacheResult(cacheKey, null, currentTurn);
                return null;
            }

            foreach (int neighbor in ts.GetNeighbors(current))
            {
                var neighborTile = ts.GetTileData(neighbor);
                if (neighborTile == null) continue;
                if (!isOrbit && !HexEdgeTraversal.CanMoveGroup(ts, current, neighbor, unit, group)) continue;
                if (bandOccupancy?.GetOccupantObject(neighbor, TileLayer.Surface) != null) continue;
                int moveCost;
                if (isOrbit)
                {
                    moveCost = orbitCost;
                }
                else
                {
                    moveCost = requireWalkableLand
                        ? Band.GetMovementCost(neighborTile)
                        : BiomeHelper.GetMovementCost(neighborTile, unit);
                    if (moveCost >= 99) continue;

                    if (herdPath) moveCost = 1;
                    // Zone of Control: entering tiles adjacent to enemy units costs extra MP
                    moveCost += CombatHelpers.GetZoneOfControlCost(neighbor, unit, pIndex);
                }

                float tentativeG = currentG + moveCost;

                if (bestCost.TryGetValue(neighbor, out float existingG) && tentativeG >= existingG)
                {
                    // Equal-cost alternative: keep whichever predecessor hugs the straight start-to-goal line,
                    // so routes look like a direct march instead of a staircase along one hex axis.
                    if (tentativeG == existingG && cameFrom.TryGetValue(neighbor, out int existingPrev)
                        && LineDeviation(ts, current, startIndex, endIndex) + 0.001f < LineDeviation(ts, existingPrev, startIndex, endIndex))
                        cameFrom[neighbor] = current;
                    continue;
                }

                bestCost[neighbor] = tentativeG;
                cameFrom[neighbor] = current;

                float h = useHeuristic ? ts.GetWrappedHexDistance(neighbor, endIndex) * MIN_MOVE_COST : 0f;
                openSet.Enqueue(neighbor, tentativeG + h, tentativeG);
            }
        }

        PathExpansions += expanded;
        if (cacheable) CacheResult(cacheKey, null, currentTurn);
        return null;
    }

    private static float LineDeviation(TileSystem ts, int tile, int start, int end)
    {
        Vector3 p = ts.GetTileCenterFlat(tile), a = ts.GetTileCenterFlat(start), b = ts.GetTileCenterFlat(end);
        Vector2 line = new Vector2(b.x - a.x, b.z - a.z), offset = new Vector2(p.x - a.x, p.z - a.z);
        float length = line.magnitude;
        return length < 0.0001f ? offset.magnitude : Mathf.Abs(line.x * offset.y - line.y * offset.x) / length;
    }

    IReadOnlyList<int> IUnitMovementDomain.FindPath(BaseUnit unit, int destination)
    {
        return unit == null ? null : FindPath(unit.currentTileIndex, destination, unit);
    }

    bool IUnitMovementDomain.CanEnter(BaseUnit unit, int location)
    {
        int planetIndex = unit != null ? unit.planetIndex : 0;
        var tiles = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        var tile = tiles != null ? tiles.GetTileData(location) : null;
        return tile != null && tile.isPassable;
    }

    int IUnitMovementDomain.GetMovementCost(BaseUnit unit, int location)
    {
        int planetIndex = unit != null ? unit.planetIndex : 0;
        var tiles = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        var tile = tiles != null ? tiles.GetTileData(location) : null;
        return tile != null ? Mathf.Max(1, BiomeHelper.GetMovementCost(tile, unit)) : int.MaxValue;
    }

    static int PreviewCost(BaseUnit unit, HexTileData tile, int index)
    {
        if (unit.currentLayer == TileLayer.Orbit)
            return unit is CombatUnit c && c.data != null ? 1 : BiomeHelper.DefaultOrbitMovementCost;
        return tile == null ? 99 : BiomeHelper.GetMovementCost(tile, unit) +
            CombatHelpers.GetZoneOfControlCost(index, unit, unit.planetIndex);
    }

    private void CacheResult((int, int, int, int, bool) key, List<int> path, int turn)
    {
        if (key.Item5) return;
        if (pathCache.Count >= PATH_CACHE_MAX) pathCache.Clear();
        pathCache[key] = (path, turn);
    }

    /// <summary>
    /// Danger-aware pathfinding for AI units. Adds DangerMap values as weighted cost
    /// to the movement cost, causing the path to route around high-threat tiles when
    /// a slightly longer but safer route exists.
    /// </summary>
    /// <param name="dangerWeight">How much danger cost matters vs movement cost. 0 = ignore danger, 1.0 = full danger penalty.</param>
    public List<int> FindPathDangerAware(int startIndex, int endIndex, BaseUnit unit, DangerMap dangerMap, float dangerWeight = 0.5f)
    {
        if (dangerMap == null || dangerWeight <= 0f)
            return FindPath(startIndex, endIndex, unit);

        int pIndex = unit != null ? unit.planetIndex : 0;
        var ts = TileSystem.GetForPlanet(pIndex) ?? TileSystem.Instance;
        if (ts == null || !ts.IsReady()) return null;

        if (startIndex == endIndex) return new List<int>();

        var group = unit?.GetStackedUnits();
        bool isOrbit = unit != null && unit.currentLayer == TileLayer.Orbit;
        int orbitCost = BiomeHelper.DefaultOrbitMovementCost;
        if (isOrbit)
        {
            var cu = unit as CombatUnit;
            if (cu != null && cu.data != null) orbitCost = 1;
        }

        bool useHeuristic = useAStarHeuristic && !isOrbit;
        openSet.Clear();
        bestCost.Clear();
        cameFrom.Clear();

        bestCost[startIndex] = 0f;
        float h0 = useHeuristic ? ts.GetWrappedHexDistance(startIndex, endIndex) * MIN_MOVE_COST : 0f;
        openSet.Enqueue(startIndex, h0);

        int expanded = 0;

        while (openSet.Count > 0)
        {
            int current = openSet.Dequeue(out _, out float currentG);
            if (currentG > bestCost[current]) continue;

            if (current == endIndex)
            {
                var path = new List<int>();
                int trace = endIndex;
                while (trace != startIndex)
                {
                    path.Add(trace);
                    if (!cameFrom.TryGetValue(trace, out int prev)) return null;
                    trace = prev;
                }
                path.Reverse();
                return path;
            }

            expanded++;
            if (expanded > MaxPathSearchNodes) return null;

            foreach (int neighbor in ts.GetNeighbors(current))
            {
                var neighborTile = ts.GetTileData(neighbor);
                if (neighborTile == null) continue;
                if (!isOrbit && !HexEdgeTraversal.CanMoveGroup(ts, current, neighbor, unit, group)) continue;

                float moveCost;
                if (isOrbit)
                {
                    moveCost = orbitCost;
                }
                else
                {
                    int baseCost = BiomeHelper.GetMovementCost(neighborTile, unit);
                    if (baseCost >= 99) continue;

                    baseCost += CombatHelpers.GetZoneOfControlCost(neighbor, unit, pIndex);

                    // Add danger cost (weighted)
                    float danger = dangerMap.GetDanger(neighbor);
                    moveCost = baseCost + danger * dangerWeight;
                }

                float tentativeG = currentG + moveCost;
                if (bestCost.TryGetValue(neighbor, out float existingG) && tentativeG >= existingG) continue;

                bestCost[neighbor] = tentativeG;
                cameFrom[neighbor] = current;
                float h = useHeuristic ? ts.GetWrappedHexDistance(neighbor, endIndex) * MIN_MOVE_COST : 0f;
                openSet.Enqueue(neighbor, tentativeG + h, tentativeG);
            }
        }
        return null;
    }

    /// <summary>
    /// Issue a new movement order for a unit. Single FindPath call, sets moveOrder, starts execution.
    /// Called by BaseUnit.MoveTo and can be called directly by AI/UI.
    /// </summary>
    public void IssueMove(BaseUnit unit, int targetTileIndex)
    {
        if (unit == null) return;
        if (unit is CombatUnit selectedCombat)
        {
            var representative = CampaignArmyService.GetRepresentative(selectedCombat);
            if (representative != null)
                unit = representative;
            CampaignArmyService.ExitDefenseMode(representative ?? selectedCombat);
        }

        var fullPath = FindPath(unit.currentTileIndex, targetTileIndex, unit);
        if (fullPath == null || fullPath.Count == 0)
        {
            try
            {
                var playerCiv = CivilizationManager.Instance != null ? CivilizationManager.Instance.playerCiv : null;
                if (Application.isEditor || Debug.isDebugBuild)
                {
                    if (unit.owner == playerCiv)
                    {
                        var ts2 = TileSystem.GetForPlanet(unit.planetIndex) ?? TileSystem.Instance;
                        var td = ts2 != null ? ts2.GetTileData(targetTileIndex) : null;
                        int cost = td != null ? BiomeHelper.GetMovementCost(td, unit) : -1;
                        Debug.LogWarning($"[UnitMoveCtrl] IssueMove failed to find path for {unit.name} -> target={targetTileIndex} passable={(td!=null && td.isPassable)} cost={cost}");
                    }
                }
                if (UIManager.Instance != null && unit.owner == playerCiv)
                    UIManager.Instance.ShowNotification($"{unit.UnitName} can't reach that tile!");
            }
            catch { }
            return;
        }

        StopMoveForUnit(unit);
        unit.UpdateWalkingState(false);

        unit.moveOrderPath = new List<int>(fullPath);
        unit.moveOrderNextStep = 0;

        // Army movement: share one path with every member.
        var stackCompanions = unit.GetStackedUnits();
        foreach (var comp in stackCompanions)
        {
            StopMoveForUnit(comp);
            comp.UpdateWalkingState(false);
            comp.moveOrderPath = new List<int>(fullPath);
            comp.moveOrderNextStep = 0;
        }

        if (Application.isEditor || Debug.isDebugBuild)
        {
            var playerCiv = CivilizationManager.Instance != null ? CivilizationManager.Instance.playerCiv : null;
            if (unit.owner == playerCiv)
                Debug.Log($"[UnitMoveCtrl] IssueMove {unit.name} pathLen={fullPath.Count} target={targetTileIndex} stackSize={stackCompanions.Count + 1}");
        }

        ExecuteMovement(unit);
    }

    /// <summary>
    /// Two-phase movement: commit as many steps as MP allows (synchronous), then animate (coroutine).
    /// Called by IssueMove and HandleTurnChanged.
    /// </summary>
    public void ExecuteMovement(BaseUnit unit)
    {
        if (unit == null) return;
        if (unit.moveOrderPath == null || unit.moveOrderNextStep >= unit.moveOrderPath.Count)
        {
            Debug.Log($"[UnitMoveCtrl] ExecuteMovement {unit.name} — early exit: path={unit.moveOrderPath?.Count ?? -1} nextStep={unit.moveOrderNextStep}");
            unit.moveOrderPath = null;
            unit.moveOrderNextStep = 0;
            return;
        }

        StopMoveForUnit(unit);

        int pIndex = unit.planetIndex;
        var ts = TileSystem.GetForPlanet(pIndex) ?? TileSystem.Instance;
        var occ = TileOccupancyManager.GetForPlanet(pIndex) ?? TileOccupancyManager.Instance;
        CombatUnit combatUnit = unit as CombatUnit;
        WorkerUnit workerUnit = unit as WorkerUnit;

        // Gather army members for locked movement.
        var stackCompanions = unit.GetStackedUnits();
        foreach (var comp in stackCompanions)
            StopMoveForUnit(comp);

        var path = unit.moveOrderPath;
        int stepIndex = unit.moveOrderNextStep;
        int previousTile = unit.currentTileIndex;

        var committedTiles = new List<int>();
        int startingTile = unit.currentTileIndex;
        int mpBefore = unit.currentMovePoints;
        bool orderCancelled = false;
        string breakReason = null;
        City stormed = null;

        // PHASE 1: Commit as many steps as MP allows (no animation, no yields)
        while (stepIndex < path.Count)
        {
            int targetTile = path[stepIndex];
            var tileData = ts != null ? ts.GetTileData(targetTile) : null;
            if (unit.currentLayer != TileLayer.Orbit
                && !HexEdgeTraversal.CanCross(ts, unit.currentTileIndex, targetTile, unit))
            {
                orderCancelled = true;
                breakReason = $"impassable cliff between tiles {unit.currentTileIndex} and {targetTile} at step {stepIndex}";
                break;
            }

            int movementCost;
            if (unit.currentLayer == TileLayer.Orbit)
                movementCost = (combatUnit != null && combatUnit.data != null) ? 1 : BiomeHelper.DefaultOrbitMovementCost;
            else
                movementCost = tileData != null ? BiomeHelper.GetMovementCost(tileData, unit) : 1;

            // Apply Zone-of-Control penalty so execution matches pathfinder predictions
            if (unit.currentLayer != TileLayer.Orbit)
                movementCost += CombatHelpers.GetZoneOfControlCost(targetTile, unit, pIndex);

            if (movementCost >= 99)
            {
                orderCancelled = true;
                breakReason = $"impassable (cost={movementCost}) at step {stepIndex} tile={targetTile}";
                break;
            }

            // Locked stack movement: use the minimum MP across the stack
            int effectiveMP = unit.currentMovePoints;
            foreach (var comp in stackCompanions)
                effectiveMP = Mathf.Min(effectiveMP, comp.currentMovePoints);

            // Allow a unit with at least 1 MP to enter the next tile even if
            // the full movement cost, including all penalties, exceeds its
            // remaining MP. The deduction below clamps remaining MP to zero.
            if (effectiveMP < 1)
            {
                breakReason = $"no MP remaining ({effectiveMP} < 1; full cost {movementCost}) at step {stepIndex} tile={targetTile}";
                break;
            }

            bool memberBlockedByTerrain = false;
            foreach (var companion in stackCompanions)
            {
                if (!companion.CanReachTile(targetTile))
                {
                    memberBlockedByTerrain = true;
                    break;
                }
            }
            if (memberBlockedByTerrain)
            {
                orderCancelled = true;
                breakReason = $"an army member cannot enter tile {targetTile} at step {stepIndex}";
                break;
            }

            // The city of an enemy: soldiers inside have to be beaten first, without any it falls to whoever walks in.
            City hostileCity = combatUnit != null && unit.currentLayer == TileLayer.Surface
                ? CampaignEngagementService.HostileCityAt(pIndex, targetTile, unit.owner) : null;
            if (hostileCity != null)
            {
                bool defended = CampaignEngagementService.DefenderOf(hostileCity) != null;
                if (defended || !CampaignEngagementService.CanTakeCities(combatUnit))
                {
                    orderCancelled = true;
                    breakReason = $"enemy city at tile {targetTile} cannot be walked into";
                    if (defended && stepIndex == path.Count - 1) stormed = hostileCity;
                    break;
                }
            }

            // Independent army representatives never share a tile. Friendly contact requests
            // the transfer UI instead of silently merging complete formations.
            if (occ != null)
            {
                var allIds = occ.GetAllOccupantIds(targetTile, unit.currentLayer);
                int selfId = unit.gameObject.GetRuntimeId();
                bool blocked = false;
                foreach (int occId in allIds)
                {
                    if (occId == selfId) continue;
                    var obj = UnitRegistry.GetObject(occId);
                    if (obj == null) continue;
                    var other = obj.GetComponent<BaseUnit>();
                    if (other == null && combatUnit != null && TileOccupancyManager.IsFriendlyCamp(obj, unit.owner)) continue;
                    if (other == null || other.owner != unit.owner) { blocked = true; break; }

                    if (combatUnit != null && other is CombatUnit otherCombat
                        && otherCombat.owner == combatUnit.owner
                        && combatUnit.MilitaryFormationId != otherCombat.MilitaryFormationId)
                    {
                        ArmyTransferService.RequestTransfer(combatUnit, otherCombat);
                    }

                    blocked = true;
                    break;
                }
                if (blocked)
                {
                    breakReason = $"tile {targetTile} occupied by another army or enemy at step {stepIndex}";
                    break;
                }
            }

            if (unit.currentLayer != TileLayer.Orbit)
            {
                if (tileData == null || !tileData.isPassable)
                {
                    orderCancelled = true;
                    breakReason = $"impassable terrain at step {stepIndex} tile={targetTile} tileData={tileData != null}";
                    break;
                }

                if (!tileData.isLand)
                {
                    bool isNaval = combatUnit != null && combatUnit.data != null &&
                        CombatUnitData.IsNavalCategory(combatUnit.data.unitType);
                    if (!isNaval && !(workerUnit != null))
                    {
                        breakReason = $"water tile {targetTile} but unit is not naval/worker at step {stepIndex}";
                        break;
                    }
                }
            }

            // Only the army representative claims campaign occupancy.
            int claimedSlot = -1;
            if (occ != null)
                claimedSlot = combatUnit != null
                    ? occ.TryAddAlongsideCamp(targetTile, unit.currentLayer, unit.gameObject)
                    : occ.TryAddToStack(targetTile, unit.currentLayer, unit.gameObject, 1);
            bool claimed = occ == null || claimedSlot >= 0;
            // stackSlot is the army order; standing behind a camp must not reorder the army.
            if (claimed && claimedSlot == 0) unit.stackSlot = claimedSlot;
            if (!claimed)
            {
                breakReason = $"TrySetOccupant failed at step {stepIndex} tile={targetTile}";
                break;
            }

            // Clear old occupancy for lead unit and companions
            if (previousTile >= 0 && previousTile != targetTile)
            {
                try { occ?.ClearOccupantById(previousTile, unit.currentLayer, unit.gameObject.GetRuntimeId()); } catch { }
            }

            unit.DeductMovePoints(movementCost);
            unit.currentTileIndex = targetTile;
            // Deduct MP and update position for all companions
            foreach (var comp in stackCompanions)
            {
                comp.DeductMovePoints(movementCost);
                comp.currentTileIndex = targetTile;
            }
            if (combatUnit != null)
                CivilianAttachmentService.SynchronizeFormationLocation(combatUnit);

            previousTile = targetTile;
            stepIndex++;
            committedTiles.Add(targetTile);

            try
            {
                if (combatUnit != null)
                    ImprovementManager.Instance?.NotifyUnitEnteredTile(targetTile, combatUnit);
                else if (workerUnit != null)
                    ImprovementManager.Instance?.NotifyUnitEnteredTile(targetTile, workerUnit);
            }
            catch { }

            if (hostileCity != null) hostileCity.CaptureBy(unit.owner);

            // Check whether the unit has stepped onto an ancient ruin.
            try
            {
                if (AncientRuinsManager.Instance != null && unit.owner != null)
                    AncientRuinsManager.Instance.CheckForRuinDiscovery(pIndex, targetTile, unit.owner);
            }
            catch { }

            if (unit.isStored || unit.currentHealth <= 0 || unit.IsTrapped)
            {
                breakReason = $"unit state changed: stored={unit.isStored} hp={unit.currentHealth} trapped={unit.IsTrapped}";
                break;
            }
        }

        if (breakReason == null && stepIndex >= path.Count)
            breakReason = "path complete";

        unit.moveOrderNextStep = stepIndex;

        // Sync companion move order state
        foreach (var comp in stackCompanions)
        {
            comp.moveOrderNextStep = stepIndex;
        }

        if (orderCancelled || stepIndex >= path.Count)
        {
            unit.moveOrderPath = null;
            unit.moveOrderNextStep = 0;
            foreach (var comp in stackCompanions)
            {
                comp.moveOrderPath = null;
                comp.moveOrderNextStep = 0;
            }
        }

        Debug.Log($"[UnitMoveCtrl] ExecuteMovement {unit.name} committed={committedTiles.Count} mpBefore={mpBefore} mpRemaining={unit.currentMovePoints} step={stepIndex}/{path.Count} orderDone={unit.moveOrderPath == null} cancelled={orderCancelled} breakReason=\"{breakReason}\" isMoving={unit.isMoving} stackSize={stackCompanions.Count + 1}");

        if (stormed != null) StartCoroutine(StormOnArrival(combatUnit, stormed));
        if (committedTiles.Count == 0) return;

        SyncUnitWrapRegistration(unit, committedTiles[committedTiles.Count - 1]);

        // Raise per-step UnitMoved events
        for (int i = 0; i < committedTiles.Count; i++)
        {
            int from = i == 0 ? startingTile : committedTiles[i - 1];
            try { GameEventManager.Instance.RaiseUnitMovedEvent(unit, from, committedTiles[i], 1); } catch { }
        }

        // PHASE 2: Animate the committed tiles (coroutine with guaranteed cleanup)
        unit.UpdateWalkingState(true);
        _visualRoutes[unit.GetRuntimeId()] = new List<int>(committedTiles);
        var c = StartCoroutine(AnimateAlongPath(unit, committedTiles));
        try { _activeMoveCoroutines[unit.GetRuntimeId()] = c; } catch { }

    }

    // The march ended before a defended city: the battle begins when the army has got there.
    private IEnumerator StormOnArrival(CombatUnit army, City city)
    {
        yield return null;
        while (army != null && army.isMoving) yield return null;
        if (army == null || city == null || army.currentHealth <= 0 || !AircraftMissionManager.IsHostile(city.owner, army.owner) || CampaignArmyService.HasInitiatedBattleThisTurn(army)) yield break;
        var ts = TileSystem.GetForPlanet(army.planetIndex) ?? TileSystem.Instance;
        if (ts == null || ts.GetWrappedHexDistance(army.currentTileIndex, city.centerTileIndex) != 1) yield break;
        CampaignEngagementService.AttackCity(army, city, out string trouble);
        if (!string.IsNullOrEmpty(trouble) && army.owner != null && army.owner.isPlayerControlled) UIManager.Instance?.ShowNotification(trouble);
    }

    /// <summary>
    /// Segments the remaining move-order path into per-turn sublists for path preview display.
    /// Does not modify any state. Used by UI only.
    /// </summary>
    public List<List<int>> GetPathSegmentsForPreview(BaseUnit unit)
    {
        if (unit == null) return null;
        bool hasOrder = unit.moveOrderPath != null && unit.moveOrderNextStep < unit.moveOrderPath.Count;
        bool isTravelling = _visualRoutes.TryGetValue(unit.GetRuntimeId(), out var travelling) && travelling.Count > 0;
        if (!hasOrder) return isTravelling ? new List<List<int>> { new List<int>(travelling) } : null;

        var path = unit.moveOrderPath;
        int startIdx = unit.moveOrderNextStep;
        int remaining = unit.currentMovePoints;
        int fullPerTurn = unit.GetStartingMovePoints();
        var group = unit.GetStackedUnits();
        foreach (var member in group)
        {
            remaining = Mathf.Min(remaining, member.currentMovePoints);
            fullPerTurn = Mathf.Min(fullPerTurn, member.GetStartingMovePoints());
        }

        var ts = TileSystem.GetForPlanet(unit.planetIndex) ?? TileSystem.Instance;
        var segments = new List<List<int>>();
        if (isTravelling) segments.Add(new List<int>(travelling));
        var currentSeg = new List<int>();

        for (int i = startIdx; i < path.Count; i++)
        {
            if (!HexEdgeTraversal.CanMoveGroup(ts, i == startIdx ? unit.currentTileIndex : path[i - 1], path[i], unit, group)) break;
            var td = ts != null ? ts.GetTileData(path[i]) : null;
            int cost = PreviewCost(unit, td, path[i]);
            if (cost >= 99) break;

            if (remaining <= 0)
            {
                if (currentSeg.Count > 0)
                {
                    segments.Add(new List<int>(currentSeg));
                    currentSeg.Clear();
                }
                if (fullPerTurn <= 0) break;
                remaining = fullPerTurn;
            }

            currentSeg.Add(path[i]);
            remaining -= cost;
        }

        if (currentSeg.Count > 0)
            segments.Add(currentSeg);

        return segments;
    }

    /// <summary>
    /// Segments an explicit path into per-turn sublists for hover-preview display.
    /// Used before a move order is issued (e.g., mouse-hover path preview).
    /// </summary>
    public List<List<int>> GetPathSegmentsForDisplay(BaseUnit unit, List<int> path)
    {
        if (unit == null || path == null || path.Count == 0) return null;

        int remaining = unit.currentMovePoints;
        int fullPerTurn = unit.GetStartingMovePoints();
        var group = unit.GetStackedUnits();
        foreach (var member in group)
        {
            remaining = Mathf.Min(remaining, member.currentMovePoints);
            fullPerTurn = Mathf.Min(fullPerTurn, member.GetStartingMovePoints());
        }
        var ts = TileSystem.GetForPlanet(unit.planetIndex) ?? TileSystem.Instance;
        var segments = new List<List<int>>();
        var currentSeg = new List<int>();

        int from = unit.currentTileIndex;
        foreach (int tileIndex in path)
        {
            if (!HexEdgeTraversal.CanMoveGroup(ts, from, tileIndex, unit, group)) break;
            from = tileIndex;
            var td = ts != null ? ts.GetTileData(tileIndex) : null;
            int cost = PreviewCost(unit, td, tileIndex);
            if (cost >= 99) break;

            if (remaining <= 0)
            {
                if (currentSeg.Count > 0)
                {
                    segments.Add(new List<int>(currentSeg));
                    currentSeg.Clear();
                }
                if (fullPerTurn <= 0) break;
                remaining = fullPerTurn;
            }

            currentSeg.Add(tileIndex);
            remaining -= cost;
        }

        if (currentSeg.Count > 0)
            segments.Add(currentSeg);

        return segments;
    }

    /// <summary>
    /// Pure visual coroutine: smoothly interpolates the unit's transform along already-committed tiles.
    /// All gameplay state was committed in ExecuteMovement before this runs.
    /// Guaranteed to clear isMoving and fire completion events in the finally block.
    /// </summary>
    private IEnumerator AnimateAlongPath(BaseUnit unit, List<int> committedTiles)
    {
        if (unit == null || committedTiles == null || committedTiles.Count == 0)
        {
            if (unit != null) unit.UpdateWalkingState(false);
            yield break;
        }

        try
        {
            Transform unitTransform = unit.transform;
            int pIndex = unit.planetIndex;
            var ts = TileSystem.GetForPlanet(pIndex) ?? TileSystem.Instance;

            BuildSmoothedVisualPath(unit, ts, committedTiles, unitTransform.position,
                out var visualPoints, out var visualDistances, out var stepEndDistances);
            float totalVisualDistance = visualDistances.Count > 0 ? visualDistances[visualDistances.Count - 1] : 0f;
            int reachedSteps = 0;

            if (totalVisualDistance > 0.001f)
            {
                if (unit.currentLayer != TileLayer.Orbit)
                    GroundVisualPath(unit, ts, committedTiles, visualPoints, visualDistances, stepEndDistances);

                // Constant cruise speed with short accelerate/decelerate ramps, so long marches do not
                // crawl at the ends of an ease curve stretched over the whole route.
                float acceleration = UnitVisualMotion.Acceleration(TravelSpeed, totalVisualDistance, softStartSeconds);
                float travelled = 0f, speed = 0f, spin = 0f, away = 0f;

                while (travelled < totalVisualDistance - 0.0001f)
                {
                    if (unit == null) yield break; // it was destroyed on the way
                    float dt = Mathf.Min(Time.deltaTime, 0.05f);
                    UnitVisualMotion.Advance(UnitVisualMotion.WhileTurning(TravelSpeed, away), acceleration, totalVisualDistance, dt, ref speed, ref travelled);
                    var sample = UnitVisualMotion.Sample(visualPoints, visualDistances, travelled);
                    unitTransform.position = ts.ResolveTerrainRenderer()?.VisibleImage(sample) ?? sample;
                    away = UnitVisualMotion.Turn(unitTransform, visualPoints, visualDistances, travelled, turnLookahead, ref spin, dt);
                    while (reachedSteps < stepEndDistances.Length && travelled >= stepEndDistances[reachedSteps] - 0.0001f)
                    {
                        reachedSteps++;
                        if (_visualRoutes.TryGetValue(unit.GetRuntimeId(), out var route) && route.Count > 0) route.RemoveAt(0);
                        VisualRouteAdvanced?.Invoke(unit);
                    }
                    yield return null;
                }
            }

            // Snap to final tile position
            int finalTile = committedTiles[committedTiles.Count - 1];
            if (unit.currentLayer == TileLayer.Orbit)
                unitTransform.position = GetClosestWrappedWorldPosition(unit, ts, unitTransform.position, finalTile);
            else
                PositionUnitOnSurface(unitTransform, finalTile, unit);

            // Apply stack offset so stacked units appear in separate rows
            unit.ApplyStackOffset();
        }
        finally
        {
            try { _activeMoveCoroutines.Remove(unit != null ? unit.GetRuntimeId() : -1); } catch { }
            if (unit != null) _visualRoutes.Remove(unit.GetRuntimeId());

            if (unit != null)
            {
                if (committedTiles != null && committedTiles.Count > 0)
                    SyncUnitWrapRegistration(unit, committedTiles[committedTiles.Count - 1]);

                unit.UpdateWalkingState(false);

                try
                {
                    GameEventManager.Instance.RaiseMovementCompletedEvent(
                        (MonoBehaviour)unit, committedTiles[0],
                        committedTiles[committedTiles.Count - 1], committedTiles.Count);
                }
                catch { }

                try
                {
                    if (UnitVisionManager.Instance != null && unit.owner != null)
                        UnitVisionManager.Instance.UpdateVisionForCiv(UnitVisionManager.GetCivIndex(unit.owner));
                }
                catch { }
            }
        }
    }

    /// <summary>
    /// Issue movement for a packed Herd. Finds a path and animates the herd visual along it.
    /// This is a lightweight movement flow separate from BaseUnit movement semantics.
    /// </summary>
    public void IssueHerdMove(Herd herd, int targetTileIndex)
    {
        if (herd == null) return;
        var fullPath = FindPathForHerd(herd, targetTileIndex);
        if (fullPath == null || fullPath.Count == 0)
        {
            try { if (UIManager.Instance != null && herd.owner == CivilizationManager.Instance?.playerCiv) UIManager.Instance.ShowNotification("Herd can't reach that tile!"); } catch { }
            return;
        }

        if (!herd.isPacked || herd.movementPoints <= 0) return;
        if (fullPath.Count > herd.movementPoints) fullPath.RemoveRange(herd.movementPoints, fullPath.Count - herd.movementPoints);
        StartCoroutine(AnimateHerdAlongPath(herd, fullPath));
    }

    public void IssueBandMove(Band band, int targetTileIndex)
    {
        if (band == null) return;
        if (band.State != BandState.Packed)
        {
            UIManager.Instance?.ShowNotification("Band must be packed to move.");
            return;
        }
        // A click is authoritative: it replaces any previous order, even when the
        // newly requested destination proves unreachable.
        CancelBandMove(band, true);
        var path = FindPathForBand(band, targetTileIndex);
        if (path == null || path.Count == 0)
        {
            UIManager.Instance?.ShowNotification("Band can't reach that tile!");
            return;
        }
        band.SetMoveOrder(targetTileIndex, path);
        ExecuteBandMovement(band);
    }

    public void ExecuteBandMovement(Band band)
    {
        if (band == null || !band.HasMoveOrder || HasActiveBandMove(band)) return;
        Coroutine routine = StartCoroutine(AnimateBandOrder(band));
        activeBandMoveCoroutines[band.gameObject.GetRuntimeId()] = routine;
    }

    private IEnumerator AnimateBandOrder(Band band)
    {
        int id = band.gameObject.GetRuntimeId();
        // StartCoroutine executes immediately up to the first yield. Deferring one frame
        // guarantees the registry contains this routine even when the Band has no MP.
        yield return null;
        band.BeginQueuedTravelVisual();
        try
        {
            while (band != null && band.HasMoveOrder && band.State == BandState.Packed)
            {
                int next = band.MoveOrderPath[band.MoveOrderNextStep];
                var ts = TileSystem.GetForPlanet(band.PlanetIndex) ?? TileSystem.Instance;
                var tile = ts != null ? ts.GetTileData(next) : null;
                int cost = Band.GetMovementCost(tile);
                if (cost >= 99) { band.ClearMoveOrder(); break; }
                if (band.CurrentMovePoints <= 0) break;

                // TryMove revalidates adjacency, terrain, occupancy and MP at the instant of entry.
                if (!band.TryMove(next)) { band.ClearMoveOrder(); break; }
                band.AdvanceMoveOrder();
                while (band != null && band.IsVisualStepMoving) yield return null;
                if (band != null) VisualRouteAdvanced?.Invoke(band);
            }
        }
        finally
        {
            activeBandMoveCoroutines.Remove(id);
            if (band != null)
            {
                band.EndQueuedTravelVisual();
                VisualRouteAdvanced?.Invoke(band);
            }
        }
    }

    public void CancelBandMove(Band band, bool clearOrder)
    {
        if (band == null) return;
        int id = band.gameObject.GetRuntimeId();
        if (activeBandMoveCoroutines.TryGetValue(id, out var routine))
        {
            if (routine != null) StopCoroutine(routine);
            activeBandMoveCoroutines.Remove(id);
        }
        band.EndQueuedTravelVisual();
        if (clearOrder) band.ClearMoveOrder();
        VisualRouteAdvanced?.Invoke(band);
    }

    public bool HasActiveBandMove(Band band)
    {
        return band != null && activeBandMoveCoroutines.ContainsKey(band.gameObject.GetRuntimeId());
    }

    public List<List<int>> GetPathSegmentsForBand(Band band, List<int> explicitPath = null)
    {
        if (band == null) return null;
        var path = explicitPath ?? (band.HasMoveOrder ? band.MoveOrderPath.Skip(band.MoveOrderNextStep).ToList() : null);
        if (path == null || path.Count == 0) return null;
        int remaining = band.CurrentMovePoints;
        int full = band.StartingMovePoints;
        var ts = TileSystem.GetForPlanet(band.PlanetIndex) ?? TileSystem.Instance;
        var result = new List<List<int>>();
        var segment = new List<int>();
        int from = band.CurrentTileIndex;
        foreach (int index in path)
        {
            if (!HexEdgeTraversal.CanCross(ts, from, index)) break;
            from = index;
            var tile = ts != null ? ts.GetTileData(index) : null;
            int cost = Band.GetMovementCost(tile);
            if (cost >= 99) break;
            if (remaining <= 0)
            {
                if (full <= 0) break;
                result.Add(segment);
                segment = new List<int>();
                remaining = full;
            }
            segment.Add(index);
            remaining = Mathf.Max(0, remaining - cost);
        }
        if (segment.Count > 0) result.Add(segment);
        return result;
    }

    /// <summary>
    /// Segment a herd path into per-turn groups using simple per-tile costs (1 per tile) and herd MP.
    /// Used for preview display.
    /// </summary>
    public List<System.Collections.Generic.List<int>> GetPathSegmentsForHerd(Herd herd, System.Collections.Generic.List<int> path)
    {
        if (herd == null || path == null || path.Count == 0) return null;
        int remaining = herd.movementPoints;
        int fullPerTurn = herd.maxMovementPoints;
        var segments = new System.Collections.Generic.List<System.Collections.Generic.List<int>>();
        var currentSeg = new System.Collections.Generic.List<int>();

        var ts = TileSystem.GetForPlanet(herd.planetIndex) ?? TileSystem.Instance;
        int from = herd.currentTileIndex;
        foreach (int tileIndex in path)
        {
            if (!HexEdgeTraversal.CanCross(ts, from, tileIndex)) break;
            from = tileIndex;
            int cost = 1;
            if (remaining <= 0)
            {
                if (currentSeg.Count > 0)
                {
                    segments.Add(new System.Collections.Generic.List<int>(currentSeg));
                    currentSeg.Clear();
                }
                if (fullPerTurn <= 0) break;
                remaining = fullPerTurn;
            }

            currentSeg.Add(tileIndex);
            remaining -= cost;
        }

        if (currentSeg.Count > 0) segments.Add(currentSeg);
        return segments;
    }

    private System.Collections.IEnumerator AnimateHerdAlongPath(Herd herd, System.Collections.Generic.List<int> path)
    {
        if (herd == null || path == null || path.Count == 0) yield break;
        var ts = TileSystem.GetForPlanet(herd.planetIndex) ?? TileSystem.Instance;
        if (ts == null) yield break;

        BuildSmoothedVisualPath(null, ts, path, herd.transform.position,
            out var points, out var distances, out var stepEnds);
        float total = distances.Count > 0 ? distances[distances.Count - 1] : 0f;
        float travelled = 0f, speed = 0f, spin = 0f, away = 0f;
        float acceleration = UnitVisualMotion.Acceleration(TravelSpeed, total, softStartSeconds);
        int nextStep = 0;
        UnitSounds.Moves(herd);

        while (nextStep < path.Count)
        {
            if (herd == null) yield break;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            UnitVisualMotion.Advance(UnitVisualMotion.WhileTurning(TravelSpeed, away), acceleration, total, dt, ref speed, ref travelled);
            var visualSample = UnitVisualMotion.Sample(points, distances, travelled);
            herd.transform.position = (ts.ResolveTerrainRenderer()?.VisibleImage(visualSample) ?? visualSample) + Vector3.up * 0.02f;
            away = UnitVisualMotion.Turn(herd.transform, points, distances, travelled, turnLookahead, ref spin, dt);

            // Hand occupancy over as the herd passes each tile on the continuous route.
            while (nextStep < path.Count && (travelled >= stepEnds[nextStep] - 0.0001f || travelled >= total - 0.0001f))
            {
                int previous = herd.currentTileIndex;
                var visual = herd.transform.position;
                if (herd.movementPoints <= 0 || !herd.MoveToTile(path[nextStep]))
                {
                    herd.transform.position = ts.GetTileSurfacePosition(previous);
                    yield break;
                }
                herd.transform.position = visual;
                nextStep++;
            }
            yield return null;
        }

        if (herd != null) herd.transform.position = GetClosestWrappedWorldPosition(null, ts, herd.transform.position, herd.currentTileIndex) + Vector3.up * 0.02f;
    }

    /// <summary>
    /// Stop any active movement coroutine for the provided unit.
    /// Safe to call even if no coroutine is active.
    /// </summary>
    public void StopMoveForUnit(BaseUnit unit)
    {
        if (unit == null) return;
        int id = unit.GetRuntimeId();
        _visualRoutes.Remove(id);
        if (_activeMoveCoroutines.TryGetValue(id, out var coroutine))
        {
            try { if (coroutine != null) StopCoroutine(coroutine); } catch { }
            _activeMoveCoroutines.Remove(id);
            // StopCoroutine does NOT run the finally block, so the coroutine's
            // cleanup (UpdateWalkingState(false)) never executes. We must clear
            // isMoving here or it stays true forever, blocking HandleTurnChanged
            // continuation and potentially causing root-motion drift.
            unit.isMoving = false;
            Debug.Log($"[UnitMoveCtrl] StopMoveForUnit killed coroutine for {unit.name}, forced isMoving=false");
        }
    }

    public bool HasActiveMove(BaseUnit unit)
    {
        if (unit == null) return false;
        return _activeMoveCoroutines.ContainsKey(unit.GetRuntimeId());
    }

    private Vector3 GetMovementWorldPosition(BaseUnit unit, TileSystem ts, int tileIndex)
    {
        Vector3 worldPos = ts != null ? ts.GetTileSurfacePosition(tileIndex) : Vector3.zero;
        if (unit != null && unit.currentLayer == TileLayer.Orbit)
        {
            worldPos += Vector3.up * PlanetGenerator.GetOrbitHeight(unit.planetIndex);
        }
        return worldPos;
    }

    private float GetHorizontalWrapWidth(BaseUnit unit)
    {
        try
        {
            var gridForPlanet = unit?.owner?.GetGridForPlanetIndex(unit.planetIndex);
            if (gridForPlanet != null && gridForPlanet.MapWidth > 0.001f)
                return gridForPlanet.MapWidth;

            var planetGenerator = GameManager.Instance?.GetPlanetGenerator(unit != null ? unit.planetIndex : 0);
            if (planetGenerator != null && planetGenerator.Grid != null && planetGenerator.Grid.MapWidth > 0.001f)
                return planetGenerator.Grid.MapWidth;
        }
        catch { }

        return 0f;
    }

    private Vector3 NormalizeWrappedX(Vector3 referencePosition, Vector3 targetPosition, float wrapWidth)
    {
        if (wrapWidth <= 0.001f) return targetPosition;

        float dx = targetPosition.x - referencePosition.x;
        if (dx > wrapWidth * 0.5f)
            targetPosition.x -= wrapWidth;
        else if (dx < -wrapWidth * 0.5f)
            targetPosition.x += wrapWidth;

        return targetPosition;
    }

    private Vector3 GetClosestWrappedWorldPosition(BaseUnit unit, TileSystem ts, Vector3 referencePosition, int tileIndex)
    {
        Vector3 targetPosition = GetMovementWorldPosition(unit, ts, tileIndex);
        var map = ts?.ResolveTerrainRenderer();
        return map ? map.NearestImage(targetPosition, referencePosition) : NormalizeWrappedX(referencePosition, targetPosition, ts?.HorizontalPeriod ?? 0f);
    }

    private void SyncUnitWrapRegistration(BaseUnit unit, int tileIndex)
    {
        if (unit == null || tileIndex < 0) return;

        TileSystem.GetForPlanet(unit.planetIndex)?.ResolveTerrainRenderer()?.RegisterObjectForWrapAtTile(tileIndex, unit.gameObject);
    }

    private void BuildSmoothedVisualPath(BaseUnit unit, TileSystem ts, List<int> path, Vector3 startPosition,
        out List<Vector3> visualPoints, out List<float> cumulativeDistances, out float[] stepEndDistances)
    {
        visualPoints = new List<Vector3>(Mathf.Max(2, path.Count * visualCurveSamplesPerTile + 1));
        cumulativeDistances = new List<float>(Mathf.Max(2, path.Count * visualCurveSamplesPerTile + 1));
        stepEndDistances = new float[path.Count];

        visualPoints.Add(startPosition);
        cumulativeDistances.Add(0f);

        Vector3 segmentStart = startPosition;
        int samplesPerTile = Mathf.Max(14, visualCurveSamplesPerTile); // hills have steps smaller than half a tile

        for (int i = 0; i < path.Count; i++)
        {
            Vector3 targetCenter = GetClosestWrappedWorldPosition(unit, ts, segmentStart, path[i]);
            Vector3 segmentEnd = targetCenter;
            if (i < path.Count - 1)
            {
                Vector3 nextCenter = GetClosestWrappedWorldPosition(unit, ts, targetCenter, path[i + 1]);
                segmentEnd = Vector3.Lerp(targetCenter, nextCenter, visualCornerCutFraction);
            }

            UnitVisualMotion.AppendCurve(visualPoints, cumulativeDistances, segmentStart, targetCenter, segmentEnd, samplesPerTile);
            stepEndDistances[i] = cumulativeDistances[cumulativeDistances.Count - 1];
            segmentStart = segmentEnd;
        }
    }

    /// <summary>
    /// Replaces the straight height interpolation between tile centres with the rendered terrain height
    /// under each sample, then lightly smooths it so units follow slopes without popping.
    /// </summary>
    private void GroundVisualPath(BaseUnit unit, TileSystem ts, List<int> path, List<Vector3> points,
        List<float> distances, float[] stepEndDistances)
    {
        if (ts == null || path == null || points == null || points.Count < 3) return;
        var map = ts.ResolveTerrainRenderer();
        if (map != null)
        {
            // Every point of the way lies on the ground below it, also on the tile the unit comes from.
            for (int p = 1; p < points.Count - 1; p++)
                if (map.TryGetGround(points[p], out float ground)) points[p] = new Vector3(points[p].x, ground, points[p].z);
            return;
        }
        var renderer = ts.ResolveTerrainRenderer();
        float wrapWidth = ts.HorizontalPeriod;
        int step = 0;
        var heights = new float[points.Count];
        heights[0] = points[0].y;
        for (int p = 1; p < points.Count; p++)
        {
            while (step < stepEndDistances.Length - 1 && distances[p] > stepEndDistances[step] + 0.0001f) step++;
            Vector3 sample = points[p];
            float best = float.MaxValue;
            int bestTile = -1;
            Vector3 bestCenter = sample;
            for (int c = step - 1; c <= step + 1; c++)
            {
                if (c < 0 || c >= path.Count) continue;
                Vector3 center = renderer ? renderer.NearestImage(renderer.transform.TransformPoint(ts.GetTileCenterFlat(path[c])),sample)
                    : NormalizeWrappedX(sample, ts.GetTileCenterFlat(path[c]), wrapWidth);
                float d = (center.x - sample.x) * (center.x - sample.x) + (center.z - sample.z) * (center.z - sample.z);
                if (d < best) { best = d; bestTile = path[c]; bestCenter = center; }
            }
            // Before the unit has crossed into the first path tile it still stands on its origin tile.
            Vector3 origin = points[0];
            if (step == 0 && ((origin.x - sample.x) * (origin.x - sample.x) + (origin.z - sample.z) * (origin.z - sample.z)) < best)
            {
                heights[p] = origin.y;
                continue;
            }
            // Query in the tile's own (unwrapped) coordinates and keep only the height.
            Vector3 delta = renderer ? renderer.transform.InverseTransformVector(sample - bestCenter) : sample - bestCenter;
            Vector3 unwrapped = ts.GetTileCenterFlat(bestTile) + delta;
            var surface = ts.GetTileSurfacePosition(bestTile, unwrapped);
            heights[p] = renderer ? renderer.transform.TransformPoint(surface).y : surface.y;
        }
        heights[points.Count - 1] = points[points.Count - 1].y;

        for (int pass = 0; pass < 2; pass++)
            for (int p = 1; p < heights.Length - 1; p++)
                heights[p] = (heights[p - 1] + heights[p] * 2f + heights[p + 1]) * 0.25f;

        for (int p = 1; p < points.Count - 1; p++)
            points[p] = new Vector3(points[p].x, heights[p], points[p].z);
    }

    private void PositionUnitOnSurface(Transform unitTransform, int tileIndex, BaseUnit unit = null)
    {
        // Best-effort: use current planet TileSystem for surface positioning.
        int pIndex = (GameManager.Instance != null) ? GameManager.Instance.currentPlanetIndex : 0;
        var ts = TileSystem.GetForPlanet(pIndex) ?? TileSystem.Instance;
        var tileData = ts != null ? ts.GetTileData(tileIndex) : null;
        if (tileData == null) return;

        // Place unit at terrain surface with proper height and upright orientation
        Vector3 flatCenter = ts.GetTileSurfacePosition(tileIndex);
        if (unit != null)
            flatCenter = NormalizeWrappedX(unitTransform.position, flatCenter, GetHorizontalWrapWidth(unit));
        unitTransform.position = flatCenter;

        Vector3 forward = unitTransform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
        unitTransform.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
    }
} 
