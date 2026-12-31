// Assets/Scripts/Managers/ImprovementManager.cs
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class ImprovementManager : MonoBehaviour
{
    public enum CrisisImprovementState { Healthy, Infested, Destroyed, Disabled }
    private readonly Dictionary<string, CrisisImprovementState> crisisStates = new Dictionary<string, CrisisImprovementState>();
    private static string CrisisKey(int planetIndex, int tileIndex) => planetIndex + ":" + tileIndex;
    public CrisisImprovementState GetCrisisState(int planetIndex, int tileIndex)
        => crisisStates.TryGetValue(CrisisKey(planetIndex,tileIndex), out var state) ? state : CrisisImprovementState.Healthy;
    public void SetCrisisState(int planetIndex, int tileIndex, CrisisImprovementState state)
    {
        string key=CrisisKey(planetIndex,tileIndex);
        if (state==CrisisImprovementState.Healthy) crisisStates.Remove(key); else crisisStates[key]=state;
        // Crisis damage uses the disaster flag so it stops yields and can be repaired the same way.
        var tiles=TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        var tile=tiles != null ? tiles.GetTileData(tileIndex) : null;
        if (tile?.improvement == null) return;
        tile.isDisasterDamaged=state!=CrisisImprovementState.Healthy;
        tiles.SetTileData(tileIndex,tile);
        SimulationCacheEpoch.BumpWorld();
    }
    public bool ClearCrisisDamage(int planetIndex, int tileIndex)
    {
        string key=CrisisKey(planetIndex,tileIndex); return crisisStates.Remove(key);
    }
    public static ImprovementManager Instance { get; private set; }

    public enum ImprovementRemovalReason
    {
        Dismantled,
        Destroyed,
        Replaced,
    }

    public event System.Action<Civilization, ImprovementData, int, int> OnImprovementBuilt;
    public event System.Action<Civilization, ImprovementData, int, int, ImprovementRemovalReason> OnImprovementRemoved;
    /// <summary>Raised when an improvement or construction site changes without being built or removed: (tileIndex, planetIndex).</summary>
    public event System.Action<int, int> OnImprovementStateChanged;

    private void RaiseStateChanged(int tileIndex, int planetIndex)
    {
        OnImprovementStateChanged?.Invoke(tileIndex, ResolvePlanetIndex(planetIndex));
    }

    /// <summary>Read-only snapshot of a build job, for display.</summary>
    public struct ConstructionStatus
    {
        public ImprovementData Improvement;
        public Civilization Owner;
        public int RequiredWork;
        public int RemainingWork;
        public int AssignedWorkers;
        public int CompletedWork => Mathf.Max(0, RequiredWork - RemainingWork);
        public float Progress => RequiredWork > 0 ? Mathf.Clamp01((float)CompletedWork / RequiredWork) : 0f;
    }

    /// <summary>Reports the build job on a tile without changing it. Returns false when nothing is being built there.</summary>
    public bool TryGetConstructionStatus(int tileIndex, int planetIndex, out ConstructionStatus status)
    {
        status = default;
        var job = FindBuildJob(tileIndex, ResolvePlanetIndex(planetIndex));
        if (job == null || job.data == null) return false;
        status = new ConstructionStatus
        {
            Improvement = job.data,
            Owner = job.owner,
            RequiredWork = Mathf.Max(1, job.data.workCost),
            RemainingWork = Mathf.Max(0, job.remainingWork),
            AssignedWorkers = job.assignedWorkerPersistentIds != null ? job.assignedWorkerPersistentIds.Count : 0
        };
        return true;
    }

    [Header("Runtime")]
    [Tooltip("Incremented whenever road improvements change so cached road-network data can be invalidated")]
    public int roadNetworkVersion = 0;

    [System.Serializable]
    public class RoadConnectionConfig
    {
        [Tooltip("The improvement asset that acts as this road type")]
        public ImprovementData improvement;

        [Tooltip("Yield granted per connected city when this road type forms the connection")]
        public TileYield connectionYield;
    }

    [Header("Road Connection Settings")]
    [Tooltip("Define per-improvement connection yields here. If an improvement is listed, its connectionYield will be used when that improvement participates in a city-to-city connection.")]
    public List<RoadConnectionConfig> roadConnectionConfigs = new List<RoadConnectionConfig>();

    [Header("UI References")]
    [Tooltip("The scene's Improvement panel. Assigned on the scene instance; located automatically if the reference is lost.")]
    public ImprovementUpgradeUI improvementUpgradeUI;
    private bool reportedMissingUpgradeUI;

    /// <summary>
    /// Returns the improvement panel. Uses the serialized reference, and otherwise the single panel in the loaded scene
    /// (it is saved inactive, so inactive objects are searched). Never creates a panel; reports a missing one once.
    /// </summary>
    public ImprovementUpgradeUI ResolveUpgradeUI()
    {
        if (improvementUpgradeUI != null) return improvementUpgradeUI;

        improvementUpgradeUI = FindAnyObjectByType<ImprovementUpgradeUI>(FindObjectsInactive.Include);
        if (improvementUpgradeUI != null)
        {
            Debug.LogWarning("[ImprovementManager] improvementUpgradeUI was not assigned; using the panel found in the scene. Assign it on the ImprovementManager to avoid this search.", this);
            reportedMissingUpgradeUI = false;
        }
        else if (!reportedMissingUpgradeUI)
        {
            reportedMissingUpgradeUI = true;
            Debug.LogError("[ImprovementManager] No ImprovementUpgradeUI exists in the loaded scene, so improvements cannot be managed. Add the 'Improvement Upgrade UI' prefab to the scene and assign it to ImprovementManager.improvementUpgradeUI.", this);
        }
        return improvementUpgradeUI;
    }
    [Tooltip("Optional: world-space label prefab to show an icon above instantiated improvements")]
    public GameObject improvementLabelPrefab;

    [Header("Labor Types")]
    [Tooltip("All labor types available in the game. Any improvement with usesLaborTypes=true automatically allows switching between all of these (gated by required policy and gold cost).")]
    public LaborTypeData[] allLaborTypes;

    public LaborTypeData GetDefaultLaborType()
    {
        if (allLaborTypes == null) return null;
        foreach (var labor in allLaborTypes)
            if (labor != null && labor.isDefaultLabor) return labor;
        return null;
    }

    public LaborTypeData ResolveLaborType(string id)
    {
        if (string.IsNullOrEmpty(id) || allLaborTypes == null) return GetDefaultLaborType();
        foreach (var labor in allLaborTypes)
            if (labor != null && labor.GetLaborKey() == id) return labor;
        return GetDefaultLaborType();
    }

    /// <summary>
    /// Attempts to assign a labor type to the improvement instance on the given tile, charging gold and
    /// validating policy requirements via ImprovementLaborRules. Returns true on success.
    /// </summary>
    public bool TryAssignLaborType(int tileIndex, int planetIndex, Civilization actor, LaborTypeData laborType, out string reason)
    {
        reason = string.Empty;
        var ts = (planetIndex >= 0) ? (TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance) : TileSystem.Instance;
        HexTileData tileData = (planetIndex >= 0) ? ts?.GetTileDataFromPlanet(tileIndex, planetIndex) : ts?.GetTileData(tileIndex);
        if (tileData == null || tileData.improvement == null || tileData.improvementInstanceObject == null)
        {
            reason = "No improvement on this tile.";
            return false;
        }

        var impInstance = tileData.improvementInstanceObject.GetComponent<ImprovementInstance>();
        if (impInstance == null)
        {
            reason = "Improvement instance not found.";
            return false;
        }

        var evaluation = ImprovementLaborRules.Evaluate(tileData.improvement, impInstance, laborType, actor);
        if (evaluation.Availability != ImprovementUpgradeAvailability.Available)
        {
            reason = evaluation.Reason;
            return false;
        }

        int cost = ImprovementLaborRules.GetSwitchCost(laborType);
        if (cost > 0 && actor != null)
            actor.gold -= cost;

        impInstance.currentLaborType = laborType;
        tileData.currentLaborTypeId = laborType.GetLaborKey();
        RaiseStateChanged(tileIndex, planetIndex);
        return true;
    }

    // All active build jobs on the map
    private readonly List<BuildJob> jobs = new();
    // Parallel pipeline for worker-built combat units
    private readonly List<UnitJob> unitJobs = new();
    // Parallel pipeline for worker-built worker units
    private readonly List<WorkerJob> workerJobs = new();
    // Free, fixed-duration (1 turn) worker repair jobs for tiles damaged by natural disasters
    private readonly List<RepairJob> repairJobs = new();
    
    // Planet generator reference
    private PlanetGenerator planetGenerator;

    // Active traps by (planet,tile) key to avoid cross-planet index collisions
    private readonly Dictionary<long, TrapRuntime> traps = new Dictionary<long, TrapRuntime>();

    [System.Serializable]
    public class JobAssignmentSaveData
    {
        public int tileIndex;
        public List<string> assignedWorkerPersistentIds = new List<string>();
    }

    private struct TrapRuntime
    {
        public int planetIndex;
        public int tileIndex;
        public Civilization owner;
        public ImprovementData data;
        public int usesLeft;
        public bool armed;
        public string hunterPersistentId;
        public float hunterFoodBonusPct;
    }


    // Get a reference to the planet generator (for legacy compatibility)
    private void InitializeReferences()
    {
        if (planetGenerator == null)
            // Use GameManager API for multi-planet support
        planetGenerator = GameManager.Instance?.GetCurrentPlanetGenerator();
    }
    
    /// <summary>
    /// Get tile data from any planet by checking all planets
    /// </summary>
    private HexTileData GetTileDataAcrossAllPlanets(int tileIndex, int planetIndex = -1)
    {
        int pIndex = ResolvePlanetIndex(planetIndex);
        var ts = TileSystem.GetForPlanet(pIndex) ?? TileSystem.Instance;
        return (ts != null) ? ts.GetTileData(tileIndex) : null;
    }

    private static int ResolvePlanetIndex(int planetIndex)
    {
        return planetIndex >= 0 ? planetIndex : (GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : 0);
    }

    private BuildJob FindBuildJob(int tileIndex, int planetIndex)
    {
        return jobs.Find(j => j.tileIndex == tileIndex && j.planetIndex == planetIndex);
    }

    private UnitJob FindUnitJob(int tileIndex, int planetIndex)
    {
        return unitJobs.Find(j => j.tileIndex == tileIndex && j.planetIndex == planetIndex);
    }

    private WorkerJob FindWorkerJob(int tileIndex, int planetIndex)
    {
        return workerJobs.Find(j => j.tileIndex == tileIndex && j.planetIndex == planetIndex);
    }

    private void SpawnConstructionVisual(ImprovementData data, int tileIndex, int planetIndex, Civilization owner)
    {
        if (data == null) return;

        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        if (ts == null) return;

        var tileData = ts.GetTileData(tileIndex);
        if (tileData == null) return;

        if (owner == null) owner = tileData.improvementOwner;
        GameObject constructionPrefab = data.GetConstructionPrefab(owner);
        if (constructionPrefab == null) return;

        if (tileData.improvementInstanceObject != null)
            Destroy(tileData.improvementInstanceObject);

        Vector3 pos = ts.GetTileSurfacePosition(tileIndex);
        GameObject constructionObject = Instantiate(constructionPrefab, pos, Quaternion.identity);
        // Prefer the tile's owner civ to determine the correct planet generator when available
        PlanetGenerator planetGen = null;
        if (owner != null)
        {
            try { planetGen = owner.GetPlanetGeneratorForIndex(planetIndex); } catch { planetGen = null; }
            if (planetGen == null)
                Debug.LogWarning($"[ImprovementManager] Owner civ '{owner.civData?.civName ?? owner.name}' returned null for planet {planetIndex}; falling back to GameManager.");
        }
        if (planetGen == null)
        {
            planetGen = GameManager.Instance != null ? GameManager.Instance.GetPlanetGenerator(planetIndex) : null;
            if (planetGen == null)
                Debug.LogWarning($"[ImprovementManager] GameManager has no PlanetGenerator for index {planetIndex} when spawning construction visual.");
        }
        if (planetGen != null) constructionObject.transform.SetParent(planetGen.transform, true);

        SnapImprovementObjectToTile(constructionObject, pos);

        // Register construction visual for wrap teleport
        try
        {
              var mgr = FindObjectsByType<HexMapChunkManager>().FirstOrDefault(m => m.PlanetGenerator == planetGen);
            if (mgr != null) mgr.RegisterObjectForWrapAtTile(tileIndex, constructionObject);
        }
        catch { }
        tileData.improvementInstanceObject = constructionObject;
        ts.SetTileData(tileIndex, tileData);
    }

    void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }
    }
    
    void Start()
    {
        InitializeReferences();
        // Subscribe to planet-ready event so we can rehydrate upgrades after a planet is fully generated
        if (GameManager.Instance != null)
        {
            GameManager.Instance.OnPlanetReady += HandlePlanetReady;
        }
        // OnEnable can run before TurnManager exists; without this, repairs would never finish.
        if (TurnManager.Instance != null)
        {
            TurnManager.Instance.OnRoundStarted -= HandleRoundStartedForRepairs;
            TurnManager.Instance.OnRoundStarted += HandleRoundStartedForRepairs;
        }
    }

    void OnEnable()
    {
        if (TurnManager.Instance != null)
            TurnManager.Instance.OnRoundStarted += HandleRoundStartedForRepairs;
    }

    void OnDisable()
    {
        if (TurnManager.Instance != null)
            TurnManager.Instance.OnRoundStarted -= HandleRoundStartedForRepairs;
    }

    void OnDestroy()
    {
        if (GameManager.Instance != null)
            GameManager.Instance.OnPlanetReady -= HandlePlanetReady;
        UnsubscribeFromSiteClicks();
        if (Instance == this) Instance = null;
    }

    // ---- construction sites: open the improvement panel when one is clicked ----
    private TileSystem siteClickTileSystem;
    private int siteClickPlanetIndex = int.MinValue;

    void Update()
    {
        // Tile clicks are raised per planet, so follow the planet being viewed.
        int planet = GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : 0;
        if (siteClickTileSystem != null && siteClickPlanetIndex == planet) return;
        UnsubscribeFromSiteClicks();
        siteClickTileSystem = TileSystem.GetForPlanet(planet) ?? TileSystem.Instance;
        if (siteClickTileSystem == null) return;
        siteClickPlanetIndex = planet;
        siteClickTileSystem.OnTileClicked += HandleConstructionSiteClicked;
    }

    private void UnsubscribeFromSiteClicks()
    {
        if (siteClickTileSystem != null) siteClickTileSystem.OnTileClicked -= HandleConstructionSiteClicked;
        siteClickTileSystem = null;
        siteClickPlanetIndex = int.MinValue;
    }

    // Never consumes the click: unit selection and orders on the tile keep working.
    private bool HandleConstructionSiteClicked(int tileIndex, Vector3 worldPos)
    {
        if (InputManager.Instance != null && InputManager.Instance.IsPointerOverUI()) return false;
        var job = FindBuildJob(tileIndex, siteClickPlanetIndex);
        if (job == null || job.owner == null || !job.owner.isPlayerControlled) return false;
        // While a unit is selected the click is an order for that unit, not a request to inspect the site.
        if (UnitSelectionManager.Instance != null && UnitSelectionManager.Instance.HasSelectedUnit()) return false;
        var panel = ResolveUpgradeUI();
        if (panel != null) panel.ShowConstructionPanel(tileIndex, job.owner, job.planetIndex);
        return false;
    }

    private void HandlePlanetReady(int planetIndex)
    {
        // Rehydrate all tile upgrades for the planet that just became ready
        RehydrateAllUpgradesOnPlanet(planetIndex);
    }

    /// <summary>
    /// Get the configured per-connection yield for a given improvement type.
    /// Returns an empty TileYield if not configured.
    /// </summary>
    public TileYield GetConnectionYieldForImprovement(ImprovementData imp)
    {
        if (imp == null) return new TileYield();
        foreach (var cfg in roadConnectionConfigs)
        {
            if (cfg != null && cfg.improvement == imp) return cfg.connectionYield;
        }
        return new TileYield();
    }

    /// <summary>
    /// Attempt to start a build job for this improvement on tileIndex.
    /// Returns false if a job already exists or tile is invalid.
    /// </summary>
    public bool CreateBuildJob(ImprovementData data, int tileIndex, Civilization owner, int planetIndex = -1)
    {
        planetIndex = ResolvePlanetIndex(planetIndex);
        string rejection = FindBuildJob(tileIndex, planetIndex) != null ? "a construction job already exists"
            : GetBuildJobRejection(data, tileIndex, owner, planetIndex);
        if (rejection != null) { Debug.Log($"[ImprovementManager] CreateBuildJob rejected: {rejection} tile={tileIndex} planet={planetIndex}"); return false; }
        if (!data.ConsumeBuildCosts(owner)) { Debug.Log($"[ImprovementManager] CreateBuildJob rejected: failed to consume build costs for {data.improvementName}"); return false; }

        var job = new BuildJob(tileIndex, planetIndex, owner, data);
        jobs.Add(job);
        SpawnConstructionVisual(data, tileIndex, planetIndex, owner);
        return true;
    }

    internal bool CanStartOrContinueBuild(ImprovementData data, int tileIndex, Civilization owner, int planetIndex)
    {
        var job = FindBuildJob(tileIndex, planetIndex);
        return job != null ? job.data == data && job.owner == owner
            : GetBuildJobRejection(data, tileIndex, owner, planetIndex) == null;
    }

    private string GetBuildJobRejection(ImprovementData data, int tileIndex, Civilization owner, int planetIndex)
    {
        var td = GetTileDataAcrossAllPlanets(tileIndex, planetIndex);
        if (td == null) return "tile data unavailable";
        
        // Basic terrain checks
        if (data.isOrbitalImprovement)
        {
            // Orbital improvements: validate against surface biome below
            if (data.allowedBiomes != null && data.allowedBiomes.Length > 0 &&
                System.Array.IndexOf(data.allowedBiomes, td.biome) < 0 &&
                System.Array.IndexOf(data.allowedBiomes, Biome.Any) < 0)
                return "orbital biome mismatch";
        }
        else if (data.isUnderwaterImprovement)
        {
            // Underwater improvements: tile must be a water tile with a valid underwaterBiome
            if (td.isLand) return "underwater improvement requires water";
            if (td.underwaterBiome == Biome.Ocean && (data.allowedUnderwaterBiomes == null || data.allowedUnderwaterBiomes.Length == 0))
                return "underwater ocean floor not allowed";
            if (data.allowedUnderwaterBiomes != null && data.allowedUnderwaterBiomes.Length > 0 &&
                System.Array.IndexOf(data.allowedUnderwaterBiomes, td.underwaterBiome) < 0)
                return "underwater biome mismatch";
        }
        else
        {
            // Standard surface improvements
            if (data.builtOnWater ? !td.IsWaterTile : !td.isLand)
                return data.builtOnWater ? "improvement requires water" : "improvement requires land";
            if (data.allowedBiomes != null && data.allowedBiomes.Length > 0 && 
                System.Array.IndexOf(data.allowedBiomes, td.biome) < 0)                 return $"biome mismatch ({td.biome})";
        }
        
        if (!data.AreRequirementsMet(owner)) return $"requirements unmet for {data.improvementName}";
        if (!data.HasRequiredDeposit(td, owner))
            return $"required tile resource deposit missing for {data.improvementName}";

        // Territory control checks
        bool isOwnedByBuilder = td.owner == owner;
        bool isNeutral = td.owner == null;
        bool isEnemyTerritory = td.owner != null && td.owner != owner;
        
        // Check city requirement
        if (data.needsCity && !td.HasCity) return "improvement requires a city";
        
        // Check territory control requirements
        if (data.requiresControlledTerritory && !isOwnedByBuilder) return "improvement requires owned territory";
        if (isNeutral && !data.canBuildInNeutralTerritory) return "neutral territory not allowed";
        if (isEnemyTerritory && !data.canBuildInEnemyTerritory) return "enemy territory not allowed";

        return data.CanPayBuildCosts(owner) ? null : $"insufficient build costs for {data.improvementName}";
    }

    /// <summary>
    /// Attempt to start a worker unit build job for a combat unit on tileIndex.
    /// Respects unit flags, requirements, limits, and tile occupancy.
    /// </summary>
    public bool CreateUnitJob(CombatUnitData unit, int tileIndex, Civilization owner, int planetIndex = -1)
    {
        if (unit == null || owner == null) return false;
        if (!unit.buildableByWorker) return false;
        if (!unit.IsBuildableFor(owner)) return false;
        if (!LimitManager.Instance.CanCreateCombatUnit(owner, unit)) return false;

        // No duplicate jobs per tile
        planetIndex = ResolvePlanetIndex(planetIndex);
        if (FindUnitJob(tileIndex, planetIndex) != null) return false;

        // Tile must be valid and free
        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        var tileData = ts != null ? ts.GetTileData(tileIndex) : null;
        if (tileData == null) return false;

        // Allow job even if a worker is occupying the tile; we'll spawn the unit on a free neighbor if needed
        // Historically we rejected non-land tiles here. To support worker-built naval units, accept the job
        // when the unit is a naval-type and the tile has a water surface.
        if (!tileData.isLand)
        {
            if (!IsNavalUnit(unit)) return false;
            if (tileData.waterType == TileWaterType.None) return false;
        }

        // Optional: validate adjacent friendly city or territory rules if desired later

        unitJobs.Add(new UnitJob(tileIndex, planetIndex, owner, unit));
        return true;
    }

    private bool IsNavalUnit(CombatUnitData unit)
    {
        if (unit == null) return false;
        switch (unit.unitType)
        {
            case CombatCategory.Boat:
            case CombatCategory.HeavyShip:
            case CombatCategory.LightShip:
            case CombatCategory.TorpedoShip:
            case CombatCategory.Submarine:
            case CombatCategory.SeaCrawler:
            case CombatCategory.SeaPlane:
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Attempt to start a worker build job for a worker unit on tileIndex.
    /// </summary>
    public bool CreateWorkerJob(WorkerUnitData unit, int tileIndex, Civilization owner, int planetIndex = -1)
    {
        if (unit == null || owner == null) return false;
        if (!unit.buildableByWorker) return false;
        if (!unit.IsBuildableFor(owner)) return false;
        if (!LimitManager.Instance.CanCreateWorkerUnit(owner, unit)) return false;

        planetIndex = ResolvePlanetIndex(planetIndex);
        if (FindWorkerJob(tileIndex, planetIndex) != null) return false;

        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        var tileData = ts != null ? ts.GetTileData(tileIndex) : null;
        if (tileData == null) return false;
        if (!tileData.isLand && !unit.CanSpawnOnLayer(TileLayer.Underwater)) return false;

        workerJobs.Add(new WorkerJob(tileIndex, planetIndex, owner, unit));
        return true;
    }

    /// <summary>
    /// Assign a worker to an existing build job on tileIndex. Returns true when assigned.
    /// Worker identity is tracked by GameObject InstanceID.
    /// </summary>
    public bool AssignWorkerToJob(int tileIndex, WorkerUnit worker, int planetIndex = -1)
    {
    if (worker == null) return false;
    planetIndex = ResolvePlanetIndex(planetIndex);
    string pid = worker.PersistentId;
    var buildJob = FindBuildJob(tileIndex, planetIndex);
    if (buildJob != null)
    {
        if (buildJob.assignedWorkerPersistentIds == null) buildJob.assignedWorkerPersistentIds = new List<string>();
        if (!buildJob.assignedWorkerPersistentIds.Contains(pid)) buildJob.assignedWorkerPersistentIds.Add(pid);
    }
    else
    {
        var unitJob = FindUnitJob(tileIndex, planetIndex);
        if (unitJob != null)
        {
            if (unitJob.assignedWorkerPersistentIds == null) unitJob.assignedWorkerPersistentIds = new List<string>();
            if (!unitJob.assignedWorkerPersistentIds.Contains(pid)) unitJob.assignedWorkerPersistentIds.Add(pid);
        }
        else
        {
            var workerJob = FindWorkerJob(tileIndex, planetIndex);
            if (workerJob == null) return false;
            if (workerJob.assignedWorkerPersistentIds == null) workerJob.assignedWorkerPersistentIds = new List<string>();
            if (!workerJob.assignedWorkerPersistentIds.Contains(pid)) workerJob.assignedWorkerPersistentIds.Add(pid);
        }
    }
    // Notify listeners that a worker was assigned
    if (GameEventManager.Instance != null)
        GameEventManager.Instance.RaiseWorkerAssignedToJob(worker, tileIndex, planetIndex);
    RaiseStateChanged(tileIndex, planetIndex);
    return true;
    }

    /// <summary>
    /// Unassign a worker from a specific job.
    /// </summary>
    public void UnassignWorkerFromJob(int tileIndex, WorkerUnit worker, int planetIndex = -1)
    {
    if (worker == null) return;
    planetIndex = ResolvePlanetIndex(planetIndex);
    string pid = worker.PersistentId;
    var buildJob = FindBuildJob(tileIndex, planetIndex);
    if (buildJob != null)
    {
        buildJob.assignedWorkerPersistentIds?.RemoveAll(x => x == pid);
    }

    var unitJob = FindUnitJob(tileIndex, planetIndex);
    if (unitJob != null)
    {
        unitJob.assignedWorkerPersistentIds?.RemoveAll(x => x == pid);
    }

    var workerJob = FindWorkerJob(tileIndex, planetIndex);
    if (workerJob != null)
    {
        workerJob.assignedWorkerPersistentIds?.RemoveAll(x => x == pid);
    }
    // Notify listeners that a worker was unassigned
    if (GameEventManager.Instance != null)
        GameEventManager.Instance.RaiseWorkerUnassignedFromJob(worker, tileIndex, planetIndex);
    }

    /// <summary>
    /// Remove any assignment references for this worker across all jobs (called on death/move cleanup).
    /// </summary>
    public void UnassignWorkerFromAllJobs(WorkerUnit worker)
    {
        if (worker == null) return;
        string pid = worker.PersistentId;
        foreach (var j in jobs)
        {
            if (j.assignedWorkerPersistentIds != null && j.assignedWorkerPersistentIds.Contains(pid))
                j.assignedWorkerPersistentIds.RemoveAll(x => x == pid);
        }
        foreach (var j in unitJobs)
        {
            if (j.assignedWorkerPersistentIds != null && j.assignedWorkerPersistentIds.Contains(pid))
                j.assignedWorkerPersistentIds.RemoveAll(x => x == pid);
        }
        foreach (var j in workerJobs)
        {
            if (j.assignedWorkerPersistentIds != null && j.assignedWorkerPersistentIds.Contains(pid))
                j.assignedWorkerPersistentIds.RemoveAll(x => x == pid);
        }
    }

    /// <summary>
    /// Check if a worker is assigned to the build job on tileIndex.
    /// </summary>
    public bool JobAssignedToWorker(int tileIndex, WorkerUnit worker, int planetIndex = -1)
    {
        if (worker == null) return false;
        planetIndex = ResolvePlanetIndex(planetIndex);
        string pid = worker.PersistentId;
        var buildJob = FindBuildJob(tileIndex, planetIndex);
        if (buildJob != null && buildJob.assignedWorkerPersistentIds != null && buildJob.assignedWorkerPersistentIds.Contains(pid))
            return true;

        var unitJob = FindUnitJob(tileIndex, planetIndex);
        if (unitJob != null && unitJob.assignedWorkerPersistentIds != null && unitJob.assignedWorkerPersistentIds.Contains(pid))
            return true;

        var workerJob = FindWorkerJob(tileIndex, planetIndex);
        return workerJob != null && workerJob.assignedWorkerPersistentIds != null && workerJob.assignedWorkerPersistentIds.Contains(pid);
    }

    public bool HasBuildJobAtTile(int tileIndex, int planetIndex = -1, ImprovementData data = null)
    {
        planetIndex = ResolvePlanetIndex(planetIndex);
        var job = FindBuildJob(tileIndex, planetIndex);
        return job != null && (data == null || job.data == data);
    }

    // Legacy herd job pipeline removed; herds now manage their own production queues.

    public bool HasUnitJobAtTile(int tileIndex, int planetIndex = -1, CombatUnitData data = null)
    {
        planetIndex = ResolvePlanetIndex(planetIndex);
        var job = FindUnitJob(tileIndex, planetIndex);
        return job != null && (data == null || job.data == data);
    }

    public bool HasWorkerJobAtTile(int tileIndex, int planetIndex = -1, WorkerUnitData data = null)
    {
        planetIndex = ResolvePlanetIndex(planetIndex);
        var job = FindWorkerJob(tileIndex, planetIndex);
        return job != null && (data == null || job.data == data);
    }

    public bool HasAnyJobAtTile(int tileIndex, int planetIndex = -1)
    {
        planetIndex = ResolvePlanetIndex(planetIndex);
        return FindBuildJob(tileIndex, planetIndex) != null ||
               FindUnitJob(tileIndex, planetIndex) != null ||
               FindWorkerJob(tileIndex, planetIndex) != null;
    }

    /// <summary>
    /// Return the ImprovementData for the active build job on the given tile, or null if none.
    /// </summary>
    public ImprovementData GetBuildJobDataAtTile(int tileIndex, int planetIndex = -1)
    {
        planetIndex = ResolvePlanetIndex(planetIndex);
        var job = FindBuildJob(tileIndex, planetIndex);
        return job != null ? job.data : null;
    }

    /// <summary>
    /// Export current job assignments (persistent worker ids) for saving.
    /// </summary>
    public List<JobAssignmentSaveData> ExportJobAssignments()
    {
        var outList = new List<JobAssignmentSaveData>();
        foreach (var j in jobs)
        {
            if (j.assignedWorkerPersistentIds != null && j.assignedWorkerPersistentIds.Count > 0)
            {
                outList.Add(new JobAssignmentSaveData { tileIndex = j.tileIndex, assignedWorkerPersistentIds = new List<string>(j.assignedWorkerPersistentIds) });
            }
        }
        return outList;
    }

    /// <summary>
    /// Restore job assignments from saved persistent ids. Call after jobs and units are restored.
    /// </summary>
    public void ImportJobAssignments(List<JobAssignmentSaveData> data)
    {
        if (data == null) return;
        foreach (var d in data)
        {
            var job = jobs.Find(j => j.tileIndex == d.tileIndex);
            if (job == null) continue;
            job.assignedWorkerPersistentIds = new List<string>(d.assignedWorkerPersistentIds ?? new List<string>());
        }
    }

    public List<PauseMenuManager.TrapSaveData> ExportTrapStates()
    {
        var result = new List<PauseMenuManager.TrapSaveData>(traps.Count);
        foreach (var trap in traps.Values)
        {
            if (trap.data == null) continue;
            result.Add(new PauseMenuManager.TrapSaveData
            {
                planetIndex = trap.planetIndex,
                tileIndex = trap.tileIndex,
                ownerMapActorSlot = trap.owner != null ? trap.owner.MapActorSlot : -1,
                improvementAssetName = trap.data.name,
                usesLeft = Mathf.Max(0, trap.usesLeft),
                armed = trap.armed,
                hunterPersistentId = trap.hunterPersistentId,
                hunterFoodBonusPct = trap.hunterFoodBonusPct
            });
        }
        result.Sort((left, right) =>
        {
            int planetCompare = left.planetIndex.CompareTo(right.planetIndex);
            return planetCompare != 0 ? planetCompare : left.tileIndex.CompareTo(right.tileIndex);
        });
        return result;
    }

    public void ImportTrapStates(List<PauseMenuManager.TrapSaveData> savedStates)
    {
        traps.Clear();
        var civilizations = CivilizationManager.Instance?.GetAllCivs();
        foreach (var saved in savedStates ?? new List<PauseMenuManager.TrapSaveData>())
        {
            if (saved == null || string.IsNullOrEmpty(saved.improvementAssetName))
            {
                Debug.LogWarning("[ImprovementManager] Skipped a saved trap with missing or invalid improvement data.");
                continue;
            }

            var ts = TileSystem.GetForPlanet(saved.planetIndex) ?? TileSystem.Instance;
            var tile = ts != null ? ts.GetTileData(saved.tileIndex) : null;
            var data = tile != null ? tile.improvement : null;
            if (data == null || !data.isTrap ||
                !string.Equals(data.name, saved.improvementAssetName, System.StringComparison.Ordinal))
            {
                Debug.LogWarning($"[ImprovementManager] Skipped saved trap at planet {saved.planetIndex}, tile {saved.tileIndex}: the tile no longer has that trap.");
                continue;
            }

            Civilization owner = null;
            if (saved.ownerMapActorSlot >= 0 && civilizations != null)
                owner = civilizations.FirstOrDefault(c => c != null && c.MapActorSlot == saved.ownerMapActorSlot);
            if (saved.ownerMapActorSlot >= 0 && owner == null)
                Debug.LogWarning($"[ImprovementManager] Saved trap owner {saved.ownerMapActorSlot} is unavailable; restoring the trap as ownerless.");
            int usesLeft = Mathf.Max(0, saved.usesLeft);
            long key = ((long)saved.planetIndex << 32) ^ (uint)saved.tileIndex;
            traps[key] = new TrapRuntime
            {
                planetIndex = saved.planetIndex,
                tileIndex = saved.tileIndex,
                owner = owner,
                data = data,
                usesLeft = usesLeft,
                armed = saved.armed && usesLeft > 0,
                hunterPersistentId = saved.hunterPersistentId,
                hunterFoodBonusPct = Mathf.Max(0f, saved.hunterFoodBonusPct)
            };
        }

        RebuildMissingTrapStates();
    }

    private void RebuildMissingTrapStates()
    {
        var planets = GameManager.Instance?.GetPlanetData();
        if (planets == null) return;
        foreach (var planet in planets)
        {
            var ts = TileSystem.GetForPlanet(planet.Key) ?? TileSystem.Instance;
            if (ts == null || !ts.IsReady()) continue;
            for (int tileIndex = 0; tileIndex < ts.TileCount; tileIndex++)
            {
                var tile = ts.GetTileData(tileIndex);
                var data = tile != null ? tile.improvement : null;
                if (data == null || !data.isTrap) continue;
                long key = ((long)planet.Key << 32) ^ (uint)tileIndex;
                if (traps.ContainsKey(key)) continue;
                traps[key] = new TrapRuntime
                {
                    planetIndex = planet.Key,
                    tileIndex = tileIndex,
                    owner = tile.improvementOwner,
                    data = data,
                    usesLeft = Mathf.Max(1, data.trapMaxTriggers),
                    armed = true
                };
            }
        }
    }

    /// <summary>
    /// Apply work points from a worker to the job on its tile.
    /// </summary>
    public int AddWork(int tileIndex, int workPoints, int planetIndex = -1, Civilization workerOwner = null)
    {
        planetIndex = ResolvePlanetIndex(planetIndex);
        var job = FindBuildJob(tileIndex, planetIndex);
        if (job == null) return 0;

        int modifiedWork = GetImprovementWorkPoints(workerOwner, job.data, workPoints);
        int applied = Mathf.Max(0, Mathf.Min(modifiedWork, job.remainingWork));
        job.remainingWork -= applied;
        job.Clamp();

        if (job.remainingWork <= 0)
            CompleteJob(job);
        else if (applied > 0)
            RaiseStateChanged(tileIndex, planetIndex);

        return applied;
    }

    /// <summary>
    /// Returns the work applied to an improvement job after promoted legacy modifiers.
    /// The worker's stored points are intentionally not changed by this calculation.
    /// </summary>
    public static int GetImprovementWorkPoints(Civilization workerOwner, ImprovementData improvement, int baseWorkPoints)
    {
        if (baseWorkPoints <= 0 || workerOwner?.activeLegacies == null || improvement == null)
            return Mathf.Max(0, baseWorkPoints);

        float cumulativePct = 0f;
        foreach (var legacy in workerOwner.activeLegacies)
        {
            if (legacy?.improvementWorkBonuses == null) continue;
            foreach (var bonus in legacy.improvementWorkBonuses)
            {
                if (bonus != null && ImprovementBonusFilterUtility.Matches(improvement, bonus.improvement, bonus.agriculturalOnly))
                    cumulativePct += bonus.workPct;
            }
        }

        return Mathf.Max(0, Mathf.RoundToInt(baseWorkPoints * (1f + cumulativePct)));
    }

    /// <summary>
    /// Apply work points to a unit job on this tile.
    /// </summary>
    public int AddUnitWork(int tileIndex, int workPoints, int planetIndex = -1)
    {
        planetIndex = ResolvePlanetIndex(planetIndex);
        var job = FindUnitJob(tileIndex, planetIndex);
        if (job == null) return 0;

        int applied = Mathf.Max(0, Mathf.Min(workPoints, job.remainingWork));
        job.remainingWork -= applied;
        job.Clamp();

        if (job.remainingWork <= 0)
            CompleteUnitJob(job);

        return applied;
    }

    /// <summary>
    /// Apply work points to a worker unit job on this tile.
    /// </summary>
    public int AddWorkerWork(int tileIndex, int workPoints, int planetIndex = -1)
    {
        planetIndex = ResolvePlanetIndex(planetIndex);
        var job = FindWorkerJob(tileIndex, planetIndex);
        if (job == null) return 0;

        int applied = Mathf.Max(0, Mathf.Min(workPoints, job.remainingWork));
        job.remainingWork -= applied;
        job.Clamp();

        if (job.remainingWork <= 0)
            CompleteWorkerJob(job);

        return applied;
    }

    /// <summary>
    /// Called each turn by TurnManager after civ's turn, if you want auto-progress.
    /// </summary>
    public void ProcessTurn(Civilization civ)
    {
        ResetFortAttacksForCiv(civ);
        // Herd production is handled by Herd.ProcessProduction called from Civilization per-turn loop.
    }

    public void ResetFortAttacksForCiv(Civilization civ)
    {
        if (civ == null || GameManager.Instance == null) return;

        var planetData = GameManager.Instance.GetPlanetData();
        foreach (var kvp in planetData)
        {
            int planetIndex = kvp.Key;
            var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
            int tileCount = ts != null ? ts.TileCount : 0;
            for (int tile = 0; tile < tileCount; tile++)
            {
                var tileData = ts.GetTileData(tile);
                if (tileData?.improvementInstanceObject == null) continue;

                var fort = tileData.improvementInstanceObject.GetComponent<ImprovementInstance>();
                if (fort != null && fort.owner == civ)
                    fort.ResetFortAttacksForTurn();
            }
        }
    }

    /// <summary>
    /// Apply per-turn yields from owned, non-city improvements to a civilization.
    /// This iterates all planets and tiles and credits the civ with improvement yields
    /// (excluding resource-node yields which are handled by ResourceManager).
    /// </summary>
    private void ApplyImprovementResourceProductionToCiv(Civilization civ, ImprovementData data, ImprovementInstance instance)
    {
        if (civ == null) return;
        if (instance != null)
        {
            foreach (var resourceYield in instance.EnumerateResourceProductionPerTurn())
            {
                if (resourceYield == null || resourceYield.resource == null || resourceYield.amount <= 0) continue;
                civ.AddResource(resourceYield.resource, resourceYield.amount);
            }
            return;
        }

        if (data?.resourceProductionPerTurn == null) return;
        foreach (var resourceYield in data.resourceProductionPerTurn)
        {
            if (resourceYield == null || resourceYield.resource == null || resourceYield.amount <= 0) continue;
            civ.AddResource(resourceYield.resource, resourceYield.amount);
        }
    }

    public void ApplyImprovementYieldsToCiv(Civilization civ)
    {
        if (civ == null || GameManager.Instance == null) return;
        var planetData = GameManager.Instance.GetPlanetData();
        foreach (var kvp in planetData)
        {
            int planetIndex = kvp.Key;
            var planetGen = GameManager.Instance.GetPlanetGenerator(planetIndex);
            int tileCount = planetGen?.Grid?.TileCount ?? 0;
            var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
            for (int ti = 0; ti < tileCount; ti++)
            {
                var td = ts != null ? ts.GetTileData(ti) : (planetGen != null ? planetGen.GetHexTileData(ti) : null);
                if (td == null) continue;
                if (td.owner != civ) continue;
                if (td.HasCity) continue; // cities already contribute their tiles
                if (!td.HasImprovement) continue;

                var ty = td.GetTotalYield();
                if (td.HasResource && td.resource != null)
                {
                    ty.Food -= td.resource.foodPerTurn;
                    ty.Gold -= td.resource.goldPerTurn;
                    ty.Science -= td.resource.sciencePerTurn;
                    ty.Culture -= td.resource.culturePerTurn;
                    ty.Policy -= td.resource.policyPointsPerTurn;
                    ty.Faith -= td.resource.faithPerTurn;
                }

                var impInstance = td.improvementInstanceObject != null ? td.improvementInstanceObject.GetComponent<ImprovementInstance>() : null;
                ApplyImprovementResourceProductionToCiv(civ, td.improvement, impInstance);

                int laborUpkeep = impInstance != null ? impInstance.GetLaborGoldUpkeepPerTurn() : 0;
                if (laborUpkeep > 0) ty.Gold -= laborUpkeep;

                if (ty.Food != 0) civ.AddFood(ty.Food);
                if (ty.Gold != 0) civ.AddGold(ty.Gold);
                if (ty.Science != 0) civ.science += ty.Science;
                if (ty.Culture != 0) civ.culture += ty.Culture;
                if (ty.Policy != 0) civ.AddPolicyPoints(ty.Policy);
                if (ty.Faith != 0) civ.AddFaith(ty.Faith);
                // Note: production remains city-scoped and is not applied here.
            }
        }
    }

    private void CompleteJob(BuildJob job)
    {
        var ts = TileSystem.GetForPlanet(job.planetIndex) ?? TileSystem.Instance;
        Vector3 pos = ts != null ? ts.GetTileSurfacePosition(job.tileIndex) : Vector3.zero;
        var planetGen = job.owner != null ? job.owner.GetPlanetGeneratorForIndex(job.planetIndex) ?? (GameManager.Instance != null ? GameManager.Instance.GetPlanetGenerator(job.planetIndex) : null)
                         : (GameManager.Instance != null ? GameManager.Instance.GetPlanetGenerator(job.planetIndex) : null);
        GameObject completedImprovement = null;

        var tileData = ts != null ? ts.GetTileData(job.tileIndex) : null;
        GameObject previousConstructionObject = tileData != null ? tileData.improvementInstanceObject : null;
        if (tileData != null)
        {
            tileData.improvement = job.data;
            HexEdgeTraversal.InvalidateAccessibility();
            // Persist owner on tile data for save/load and gameplay checks
            tileData.improvementOwner = job.owner;
            tileData.improvementInstanceObject = null;
            if (ts != null) ts.SetTileData(job.tileIndex, tileData);
        }

        var completePrefab = job.data.GetCompletePrefab(job.owner);
        completedImprovement = completePrefab != null ? Instantiate(completePrefab, pos, Quaternion.identity)
            : CreateIconMarker(job.data, job.owner, pos);
        if (completedImprovement != null)
        {
            // Keep hierarchy organized: parent improvements under their planet generator.
            if (planetGen != null) completedImprovement.transform.SetParent(planetGen.transform, true);

            SnapImprovementObjectToTile(completedImprovement, pos);

            // Register completed improvement for wrap teleport
                        try
                        {
                                    var mgr = FindObjectsByType<HexMapChunkManager>().FirstOrDefault(m => m.PlanetGenerator == planetGen);
                                if (mgr != null) mgr.RegisterObjectForWrapAtTile(job.tileIndex, completedImprovement);
                        }
            catch { }

            // Attach ImprovementInstance component to track applied upgrades and attached parts
            var instance = completedImprovement.GetComponent<ImprovementInstance>();
            if (instance == null) instance = completedImprovement.AddComponent<ImprovementInstance>();
            instance.tileIndex = job.tileIndex;
            instance.data = job.data;
            // Record owning civ on runtime instance
            instance.owner = job.owner;

            // Initialize the runtime ImprovementInstance so it can handle clicks and state
            instance.Initialize(job.tileIndex, job.data, job.planetIndex);

            // If this improvement is a shelter and there were assigned workers, automatically
            // place any assigned worker that is currently on the tile inside the shelter.
            if (job.data != null && job.data.isShelter && instance != null && job.assignedWorkerPersistentIds != null)
            {
                foreach (var pid in job.assignedWorkerPersistentIds)
                {
                    var goWorker = UnitRegistry.GetByPersistentId(pid);
                    if (goWorker == null) continue;
                    var workerComp = goWorker.GetComponent<WorkerUnit>();
                    if (workerComp == null) continue;
                    // Only store if worker is on the same planet and tile
                    if (workerComp.planetIndex == job.planetIndex && workerComp.currentTileIndex == job.tileIndex)
                    {
                        // ImprovementInstance.StoreUnit will handle occupancy clearing and hiding the unit
                        instance.StoreUnit(workerComp);
                    }
                }
            }
            // Add collider if needed for clicking
            if (completedImprovement.GetComponent<Collider>() == null)
            {
                var collider = completedImprovement.AddComponent<BoxCollider>();
                // Adjust collider size as needed
                collider.size = Vector3.one * 2f;
            }

            // Store runtime reference on the tile data for later upgrade application
            tileData = ts != null ? ts.GetTileData(job.tileIndex) : null;
            if (tileData != null)
            {
                tileData.improvementInstanceObject = completedImprovement;
                if (ts != null) ts.SetTileData(job.tileIndex, tileData);
            }
        }

        if (previousConstructionObject != null && previousConstructionObject != completedImprovement)
            Destroy(previousConstructionObject);


        // If the completed improvement is a road, bump the network version to invalidate caches
        if (job.data != null && job.data.isRoad)
        {
            roadNetworkVersion++;
        }

        // Register trap runtime state if this improvement is a trap
        if (job.data.isTrap)
        {
            long trapKey = ((long)job.planetIndex << 32) ^ (uint)job.tileIndex;
            traps[trapKey] = new TrapRuntime
            {
                planetIndex = job.planetIndex,
                tileIndex = job.tileIndex,
                owner = job.owner,
                data = job.data,
                usesLeft = Mathf.Max(1, job.data.trapMaxTriggers),
                armed = true
            };
        }

        // Notify any assigned workers that the job is complete so they can clear their build animation/state
        if (job.assignedWorkerPersistentIds != null && job.assignedWorkerPersistentIds.Count > 0)
        {
            foreach (var pid in job.assignedWorkerPersistentIds)
            {
                var go = UnitRegistry.GetByPersistentId(pid);
                if (go == null) continue;
                var worker = go.GetComponent<WorkerUnit>();
                if (worker == null) continue;
                // Raise unassigned event so listeners (WorkerUnit) clear animator flag and any UI updates
                if (GameEventManager.Instance != null)
                    GameEventManager.Instance.RaiseWorkerUnassignedFromJob(worker, job.tileIndex, job.planetIndex);
            }
        }

        jobs.Remove(job);
        OnImprovementBuilt?.Invoke(job.owner, job.data, job.tileIndex, job.planetIndex);
    }

    /// <summary>
    /// Stands in for an improvement that has artwork but no model yet: its regional icon, upright on the tile.
    /// It is selectable and upgradeable like any other improvement, and disappears once a model is assigned.
    /// </summary>
    private static GameObject CreateIconMarker(ImprovementData data, Civilization owner, Vector3 position)
    {
        Sprite sprite = data != null && !data.isRoad ? data.GetIcon(owner) : null;
        if (sprite == null) return null;
        var root = new GameObject(data.improvementName + " (icon)");
        root.transform.position = position;
        var picture = new GameObject("Icon", typeof(SpriteRenderer));
        picture.transform.SetParent(root.transform, false);
        picture.GetComponent<SpriteRenderer>().sprite = sprite;
        float scale = IconMarkerSize / Mathf.Max(0.01f, Mathf.Max(sprite.bounds.size.x, sprite.bounds.size.y));
        picture.transform.localScale = Vector3.one * scale;
        picture.transform.localRotation = Quaternion.Euler(50f, 0f, 0f); // leans toward the campaign camera
        picture.transform.localPosition = new Vector3(0f, IconMarkerSize * 0.45f, 0f) - picture.transform.localRotation * sprite.bounds.center * scale;
        return root;
    }

    private const float IconMarkerSize = 2.6f;

    private void SnapImprovementObjectToTile(GameObject improvementObject, Vector3 tilePosition)
    {
        if (improvementObject == null) return;

        try
        {
            var instance = improvementObject.GetComponent<ImprovementInstance>();
            Vector3 worldRoot = instance != null
                ? instance.GetPlacementRootWorldPosition()
                : improvementObject.transform.position;

            Vector3 shift = tilePosition - worldRoot;
            improvementObject.transform.position += shift;
        }
        catch { }
    }

    // Legacy herd job completion removed; herds handle their own build completion.

    private void CompleteUnitJob(UnitJob job)
    {
        var ts = TileSystem.GetForPlanet(job.planetIndex) ?? TileSystem.Instance;
        var occ = TileOccupancyManager.GetForPlanet(job.planetIndex) ?? TileOccupancyManager.Instance;
        var planetGen = job.owner != null ? job.owner.GetPlanetGeneratorForIndex(job.planetIndex) ?? (GameManager.Instance != null ? GameManager.Instance.GetPlanetGenerator(job.planetIndex) : null)
                         : (GameManager.Instance != null ? GameManager.Instance.GetPlanetGenerator(job.planetIndex) : null);
        // Resolve unit data for this civilization (apply unique/unit replacements) and spawn
        var resolvedData = job.owner != null ? job.owner.GetUnitData(job.data) : job.data;
        // Spawn the unit and register occupancy
        var unitPrefab = resolvedData.GetPrefab(job.owner);
        if (unitPrefab == null)
        {
            Debug.LogError($"Unit {job.data?.unitName} has no prefab; cannot spawn.");
            unitJobs.Remove(job);
            return;
        }

        // Find a valid spawn tile (prefer job tile if unoccupied)
        int spawnIndex = FindSpawnTile(job.tileIndex, job.planetIndex);
        Vector3 pos = ts != null ? ts.GetTileSurfacePosition(spawnIndex) : Vector3.zero;
    var go = Object.Instantiate(unitPrefab, pos, Quaternion.identity);
        // Keep hierarchy organized: parent units under their planet generator.
        if (planetGen != null) go.transform.SetParent(planetGen.transform, true);
        // Register unit with wrap registry
              try { var mgr = FindObjectsByType<HexMapChunkManager>().FirstOrDefault(m => m.PlanetGenerator == planetGen); if (mgr != null) mgr.RegisterObjectForWrapAtTile(spawnIndex, go); } catch { }
        var unit = go.GetComponent<CombatUnit>();
        if (unit == null)
        {
            Debug.LogError("Spawned unit prefab missing CombatUnit component.");
            Object.Destroy(go);
            unitJobs.Remove(job);
            return;
        }

        unit.Initialize(resolvedData, job.owner);
        unit.InitializeAndReturn(resolvedData, job.owner, spawnIndex);
        job.owner.combatUnits.Add(unit);
        LimitManager.Instance.AddCombatUnit(job.owner, resolvedData);
        // Determine layer (centralized rules) and convert to occupancy layer
        var tdata = ts != null ? ts.GetTileData(spawnIndex) : null;
        var spawnLayer = UnitLayerRules.GetSpawnLayerForUnit(unit, tdata);
        if (!LayerConversion.TryToTileLayer(spawnLayer, out var occLayer)) occLayer = TileLayer.Surface;
        unit.currentLayer = occLayer;
        unit.planetIndex = job.planetIndex;
        unit.currentTileIndex = spawnIndex;
        var combatProgression = job.owner != null ? job.owner.GetNewCombatUnitProgressionBonuses(unit, null) : default;
        unit.ApplyStartingProgression(combatProgression.experienceAdd, combatProgression.levelsAdd);
        // Register this unit in the global registry, then claim occupancy
        try { unit.RegisterToRegistry(); } catch { }
        try { occ?.SetOccupant(spawnIndex, unit.gameObject, unit.currentLayer); } catch { }

        unitJobs.Remove(job);
    }

    private void CompleteWorkerJob(WorkerJob job)
    {
        var ts = TileSystem.GetForPlanet(job.planetIndex) ?? TileSystem.Instance;
        var occ = TileOccupancyManager.GetForPlanet(job.planetIndex) ?? TileOccupancyManager.Instance;
        var planetGen = job.owner != null ? job.owner.GetPlanetGeneratorForIndex(job.planetIndex) ?? (GameManager.Instance != null ? GameManager.Instance.GetPlanetGenerator(job.planetIndex) : null)
                         : (GameManager.Instance != null ? GameManager.Instance.GetPlanetGenerator(job.planetIndex) : null);
        // Spawn the worker unit and register occupancy
        var prefab = job.data.GetPrefab(job.owner);
        if (prefab == null)
        {
            Debug.LogError($"Worker unit {job.data?.unitName} has no prefab; cannot spawn.");
            workerJobs.Remove(job);
            return;
        }

        int spawnIndex = FindSpawnTile(job.tileIndex, job.planetIndex);
        Vector3 pos = ts != null ? ts.GetTileSurfacePosition(spawnIndex) : Vector3.zero;
        var go = Object.Instantiate(prefab, pos, Quaternion.identity);
        // Keep hierarchy organized: parent workers under their planet generator.
        if (planetGen != null) go.transform.SetParent(planetGen.transform, true);
        try { var mgr = FindObjectsByType<HexMapChunkManager>().FirstOrDefault(m => m.PlanetGenerator == planetGen); if (mgr != null) mgr.RegisterObjectForWrapAtTile(spawnIndex, go); } catch { }
        var unit = go.GetComponent<WorkerUnit>();
        if (unit == null)
        {
            Debug.LogError("Spawned worker prefab missing WorkerUnit component.");
            Object.Destroy(go);
            workerJobs.Remove(job);
            return;
        }

        unit.Initialize(job.data, job.owner, spawnIndex);
        job.owner.workerUnits.Add(unit);
        LimitManager.Instance.AddWorkerUnit(job.owner, job.data);
        var tdataW = ts != null ? ts.GetTileData(spawnIndex) : null;
        var spawnLayerW = UnitLayerRules.GetSpawnLayerForUnit(unit, tdataW);
        if (!LayerConversion.TryToTileLayer(spawnLayerW, out var occLayerW)) occLayerW = TileLayer.Surface;
        unit.currentLayer = occLayerW;
        unit.planetIndex = job.planetIndex;
        unit.currentTileIndex = spawnIndex;
        var workerProgression = job.owner != null ? job.owner.GetNewWorkerUnitProgressionBonuses(unit, null) : default;
        unit.ApplyStartingProgression(workerProgression.experienceAdd, workerProgression.levelsAdd);
        try { unit.RegisterToRegistry(); } catch { }
        try { occ?.SetOccupant(spawnIndex, unit.gameObject, unit.currentLayer); } catch { }

        workerJobs.Remove(job);
    }

    private int FindSpawnTile(int centerIndex, int planetIndex)
    {
        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        var occ = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;
        if (ts == null || !ts.IsReady()) return centerIndex;

        // If center tile is free, use it
        var tileData = ts.GetTileData(centerIndex);
        // Prefer occupancy manager when checking for free surface occupant
        var occCenter = occ != null ? occ.GetOccupantObjectWithFallback(centerIndex, TileLayer.Surface) : null;
        if (occCenter == null) return centerIndex;

        // Otherwise try neighbors
        var neighbors = ts.GetNeighbors(centerIndex);
        foreach (int n in neighbors)
        {
            var td = ts.GetTileData(n);
            bool free = false;
            var occObj = occ != null ? occ.GetOccupantObjectWithFallback(n, TileLayer.Surface) : null;
            free = occObj == null;

            if (td != null && td.isLand && !td.isMountain && free && HexEdgeTraversal.CanCross(ts, centerIndex, n))
                return n;
        }

        // Fallback to center
        return centerIndex;
    }


    /// <summary>
    /// Represents a construction project on a tile.
    /// </summary>
    private class BuildJob
    {
        public int tileIndex;
        public int planetIndex;
        public Civilization owner;
        public ImprovementData data;
        public int remainingWork;
    // Track assigned workers by GameObject InstanceID so workers can auto-contribute each turn
    public List<int> assignedWorkerInstanceIds = new List<int>();
    // Persistent worker identifiers (GUIDs) to survive save/load
    public List<string> assignedWorkerPersistentIds = new List<string>();

        public BuildJob(int tileIndex, int planetIndex, Civilization owner, ImprovementData data)
        {
            this.tileIndex = tileIndex;
            this.planetIndex = planetIndex;
            this.owner = owner;
            this.data = data;
            this.remainingWork = Mathf.Max(1, data.workCost);
        }

        public void Clamp()
        {
            if (remainingWork < 0) remainingWork = 0;
        }
    }

    /// <summary>
    /// Represents a worker-built combat unit job on a tile.
    /// </summary>
    private class UnitJob
    {
        public int tileIndex;
        public int planetIndex;
        public Civilization owner;
        public CombatUnitData data;
        public int remainingWork;
        public List<string> assignedWorkerPersistentIds = new List<string>();

        public UnitJob(int tileIndex, int planetIndex, Civilization owner, CombatUnitData data)
        {
            this.tileIndex = tileIndex;
            this.planetIndex = planetIndex;
            this.owner = owner;
            this.data = data;
            this.remainingWork = Mathf.Max(1, data.workerWorkCost);
        }

        public void Clamp()
        {
            if (remainingWork < 0) remainingWork = 0;
        }
    }

    /// <summary>
    /// Represents a worker-built worker unit job on a tile.
    /// </summary>
    private class WorkerJob
    {
        public int tileIndex;
        public int planetIndex;
        public Civilization owner;
        public WorkerUnitData data;
        public int remainingWork;
        public List<string> assignedWorkerPersistentIds = new List<string>();

        public WorkerJob(int tileIndex, int planetIndex, Civilization owner, WorkerUnitData data)
        {
            this.tileIndex = tileIndex;
            this.planetIndex = planetIndex;
            this.owner = owner;
            this.data = data;
            this.remainingWork = Mathf.Max(1, data.workerWorkCost);
        }

        public void Clamp()
        {
            if (remainingWork < 0) remainingWork = 0;
        }
    }

    /// <summary>
    /// Represents a free, worker-initiated repair of a natural-disaster-damaged tile improvement.
    /// Always resolves after exactly 1 turn regardless of worker work points.
    /// </summary>
    private class RepairJob
    {
        public int tileIndex;
        public int planetIndex;
        public Civilization owner;
        public int turnsRemaining;

        public RepairJob(int tileIndex, int planetIndex, Civilization owner)
        {
            this.tileIndex = tileIndex;
            this.planetIndex = planetIndex;
            this.owner = owner;
            this.turnsRemaining = 1;
        }
    }

    /// <summary>
    /// Returns true if a repair job is already in progress for the given tile.
    /// </summary>
    public bool IsRepairJobActive(int tileIndex, int planetIndex = -1)
    {
        planetIndex = ResolvePlanetIndex(planetIndex);
        return repairJobs.Exists(j => j.tileIndex == tileIndex && j.planetIndex == planetIndex);
    }

    /// <summary>
    /// Returns true if the improvement on this tile is currently disaster-damaged and not already being repaired.
    /// </summary>
    public bool CanRepairDisasterDamageAt(int tileIndex, int planetIndex = -1)
    {
        planetIndex = ResolvePlanetIndex(planetIndex);
        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        var tileData = ts != null ? ts.GetTileData(tileIndex) : null;
        if (tileData == null || !tileData.HasImprovement || !tileData.isDisasterDamaged) return false;
        return !IsRepairJobActive(tileIndex, planetIndex);
    }

    /// <summary>
    /// Starts a free repair job for a disaster-damaged tile improvement. Resolves after 1 turn.
    /// </summary>
    public bool StartRepairJob(int tileIndex, Civilization owner, int planetIndex = -1)
    {
        planetIndex = ResolvePlanetIndex(planetIndex);
        if (!CanRepairDisasterDamageAt(tileIndex, planetIndex)) return false;

        repairJobs.Add(new RepairJob(tileIndex, planetIndex, owner));
        return true;
    }

    private void HandleRoundStartedForRepairs(int round)
    {
        if (repairJobs.Count == 0) return;
        for (int i = repairJobs.Count - 1; i >= 0; i--)
        {
            var job = repairJobs[i];
            job.turnsRemaining--;
            if (job.turnsRemaining > 0) continue;

            CompleteRepairJob(job);
            repairJobs.RemoveAt(i);
        }
    }

    private void CompleteRepairJob(RepairJob job)
    {
        var ts = TileSystem.GetForPlanet(job.planetIndex) ?? TileSystem.Instance;
        var tileData = ts != null ? ts.GetTileData(job.tileIndex) : null;
        if (tileData == null) return;

        tileData.isDisasterDamaged = false;
        ts?.SetTileData(job.tileIndex, tileData);
        CrisisManager.Instance?.ClearOrRepairCrisisImprovement(job.owner, job.planetIndex, job.tileIndex);
    }

    /// <summary>
    /// Notify the manager that a unit has entered a tile. Will trigger trap if present and applicable.
    /// </summary>
    public void NotifyUnitEnteredTile(int tileIndex, CombatUnit unit)
    {
        if (unit == null) return;
        // Get tile data up front so both trap processing and store logic can use it
        var ts = TileSystem.GetForPlanet(unit.planetIndex) ?? TileSystem.Instance;
        var tileData = ts != null ? ts.GetTileData(tileIndex) : null;

        // If there's an active trap runtime entry for this tile, process it.
        long trapKey = ((long)unit.planetIndex << 32) ^ (uint)tileIndex;
        if (traps.TryGetValue(trapKey, out var trap))
        {
            if (trap.armed && trap.usesLeft > 0)
            {
                // Validate improvement still exists and is a trap
                if (!(tileData?.improvement == null || !tileData.improvement.isTrap))
                {
                    // Friendly safe
                    if (!(trap.data.trapFriendlySafe && trap.owner != null && unit.owner == trap.owner))
                    {
                        // Category filter
                        var cat = unit.data != null ? unit.data.unitType : CombatCategory.Spearman;
                        bool affects = trap.data.trapAffectsAnimalsOnly
                            ? (cat == CombatCategory.Animal)
                            : (trap.data.trapAffectedCategories != null && System.Array.IndexOf(trap.data.trapAffectedCategories, cat) >= 0);
                        if (affects)
                        {
                            int dmg = Mathf.Max(0, trap.data.trapDamage);
                            bool immobilizes = trap.data.trapImmobilize && trap.data.trapImmobilizeTurns > 0;
                            int previousHealth = unit.currentHealth;
                            bool killed = dmg > 0 && unit.ApplyDamage(dmg);
                            if (!killed && immobilizes)
                            {
                                unit.ApplyTrap(trap.data.trapImmobilizeTurns);
                            }
                            if (trap.owner != null && HuntingRewards.IsAnimal(unit.data) &&
                                (killed || unit.currentHealth < previousHealth || (!killed && immobilizes && unit.IsTrapped)))
                                CrisisManager.Instance?.ReportCrisisOutcome(trap.owner, MissionData.ObjectiveType.TrapAnimals, unit.data);
                            if (killed)
                                CreditTrapKill(unit, trap.owner, trap.hunterFoodBonusPct);

                            // Decrement uses and update or remove
                            trap.usesLeft--;
                            traps[trapKey] = trap;
                            if (trap.usesLeft <= 0 && trap.data.trapConsumeOnDeplete)
                            {
                                RemoveImprovement(tileIndex, unit.planetIndex);
                            }
                        }
                    }
                }
            }
        }

        // After trap processing (or if no trap), attempt to auto-store unit if tile improvement is a shelter
        var tileDataStore = tileData;
        if (tileDataStore != null && tileDataStore.improvement != null && tileDataStore.improvement.isShelter)
        {
            var instanceObj = tileDataStore.improvementInstanceObject;
            if (instanceObj != null)
            {
                var impInst = instanceObj.GetComponent<ImprovementInstance>();
                if (impInst != null && impInst.owner == unit.owner)
                {
                    // Only store if capacity allows
                    if (impInst.storedUnits == null || impInst.storedUnits.Count < impInst.GetShelterCapacity())
                    {
                        bool stored = impInst.StoreUnit(unit);
                        if (stored)
                        {
                            // Successfully stored; stop further processing
                            return;
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// Notify the manager that a worker has entered a tile. Triggers trap if present and applicable.
    /// Workers are affected by traps unless the trap is animals-only or friendly-safe.
    /// </summary>
    public void NotifyUnitEnteredTile(int tileIndex, WorkerUnit worker)
    {
        if (worker == null) return;

        // Get tile data up front so both trap processing and store logic can use it
        var ts = TileSystem.GetForPlanet(worker.planetIndex) ?? TileSystem.Instance;
        var tileData = ts != null ? ts.GetTileData(tileIndex) : null;

        // If there's an active trap runtime entry for this tile, process it.
        long trapKey = ((long)worker.planetIndex << 32) ^ (uint)tileIndex;
        if (traps.TryGetValue(trapKey, out var trap))
        {
            if (trap.armed && trap.usesLeft > 0)
            {
                // Validate improvement still exists and is a trap
                if (!(tileData?.improvement == null || !tileData.improvement.isTrap))
                {
                    // Friendly safe
                    if (!(trap.data.trapFriendlySafe && trap.owner != null && worker.owner == trap.owner))
                    {
                        // If trap is animals-only, skip workers
                        if (!trap.data.trapAffectsAnimalsOnly)
                        {
                            int dmg = Mathf.Max(0, trap.data.trapDamage);
                            if (dmg > 0 && worker.ApplyDamage(dmg))
                                CreditTrapKill(worker, trap.owner, trap.hunterFoodBonusPct);
                            if (trap.data.trapImmobilize && trap.data.trapImmobilizeTurns > 0)
                            {
                                worker.ApplyTrap(trap.data.trapImmobilizeTurns);
                            }

                            // Decrement uses and update or remove
                            trap.usesLeft--;
                            traps[trapKey] = trap;
                            if (trap.usesLeft <= 0 && trap.data.trapConsumeOnDeplete)
                            {
                                RemoveImprovement(tileIndex, worker.planetIndex);
                            }
                        }
                    }
                }
            }
        }

        // After trap processing (or if no trap), attempt to auto-store worker if tile improvement is a shelter
        var tileDataStore = tileData;
        if (tileDataStore != null && tileDataStore.improvement != null && tileDataStore.improvement.isShelter)
        {
            var instanceObj = tileDataStore.improvementInstanceObject;
            if (instanceObj != null)
            {
                var impInst = instanceObj.GetComponent<ImprovementInstance>();
                if (impInst != null && impInst.owner == worker.owner)
                {
                    if (impInst.storedUnits == null || impInst.storedUnits.Count < impInst.GetShelterCapacity())
                    {
                        bool stored = impInst.StoreUnit(worker);
                        if (stored)
                        {
                            return;
                        }
                    }
                }
            }
        }
    }

    private static void CreditTrapKill(BaseUnit victim, Civilization trapOwner, float hunterFoodBonusPct)
    {
        if (victim == null || trapOwner == null) return;
        if (victim is CombatUnit animal && HuntingRewards.IsAnimal(animal.data))
        {
            HuntingRewards.Award(trapOwner, animal.data, HuntingRewards.GetFood(trapOwner, animal.data,
                animal.planetIndex, animal.currentTileIndex, hunterFoodBonusPct, true));
        }
        GameEventManager.Instance?.RaiseMissionUnitKilledEvent(null, victim, trapOwner);
    }

    /// <summary>The trap this unit's civilization can currently have it place, or null when none is unlocked.</summary>
    public static ImprovementData GetUnlockedTrap(CombatUnit unit)
    {
        if (unit?.owner == null || unit.data?.buildableTraps == null) return null;
        foreach (var trap in unit.data.buildableTraps)
            if (trap != null && trap.isTrap && trap.AreRequirementsMet(unit.owner)) return trap;
        return null;
    }

    public bool CanPlaceTrap(CombatUnit unit, ImprovementData trap, out string reason)
    {
        reason = string.Empty;
        if (unit == null || unit.owner == null || unit.data?.buildableTraps == null ||
            System.Array.IndexOf(unit.data.buildableTraps, trap) < 0 || trap == null || !trap.isTrap)
        { reason = "This unit cannot build traps."; return false; }
        if (!trap.AreRequirementsMet(unit.owner)) { reason = "Requires Trapping."; return false; }
        if (unit.isStored || unit.IsBandGarrisoned || unit.IsTransported || unit.IsTrapped || unit.isMoving)
        { reason = "The unit must be standing free on the map."; return false; }
        if (unit.currentMovePoints < unit.data.trapMovementCost) { reason = "Not enough movement to build a trap."; return false; }
        var tiles = TileSystem.GetForPlanet(unit.planetIndex) ?? TileSystem.Instance;
        var tile = tiles != null ? tiles.GetTileData(unit.currentTileIndex) : null;
        if (tile == null || !tile.isLand || !tile.isPassable || tile.isMountain) { reason = "Traps need open, passable land."; return false; }
        if (tile.HasCity && tile.controllingCity.centerTileIndex == unit.currentTileIndex) { reason = "Traps cannot be built in a settlement."; return false; }
        if (tile.improvement != null || tile.district != null || HasBuildJobAtTile(unit.currentTileIndex, unit.planetIndex))
        { reason = "This tile is already in use."; return false; }
        if (trap.allowedBiomes != null && trap.allowedBiomes.Length > 0 && System.Array.IndexOf(trap.allowedBiomes, tile.biome) < 0)
        { reason = "This trap does not work in this terrain."; return false; }
        if (tile.owner == null && !trap.canBuildInNeutralTerritory) { reason = "Requires your own territory."; return false; }
        if (tile.owner != null && tile.owner != unit.owner && !trap.canBuildInEnemyTerritory)
        { reason = "This tile belongs to another civilization."; return false; }
        if (!trap.CanPayBuildCosts(unit.owner)) { reason = "Missing resources."; return false; }
        return true;
    }

    /// <summary>Hunters finish a trap on the spot; it goes through the normal build job so costs, visuals and saves match Worker builds.</summary>
    public bool TryPlaceTrap(CombatUnit unit, ImprovementData trap, out string reason)
    {
        if (!CanPlaceTrap(unit, trap, out reason)) return false;
        if (!CreateBuildJob(trap, unit.currentTileIndex, unit.owner, unit.planetIndex))
        { reason = "The trap could not be placed here."; return false; }
        var job = FindBuildJob(unit.currentTileIndex, unit.planetIndex);
        job.remainingWork = 0;
        CompleteJob(job);
        long trapKey = ((long)unit.planetIndex << 32) ^ (uint)unit.currentTileIndex;
        if (!traps.TryGetValue(trapKey, out var placed))
        {
            reason = "The completed trap could not be registered.";
            Debug.LogError($"[ImprovementManager] {reason} Planet {unit.planetIndex}, tile {unit.currentTileIndex}.");
            return false;
        }
        placed.hunterPersistentId = unit.PersistentId;
        placed.hunterFoodBonusPct = Mathf.Max(0f, unit.data.huntingFoodBonusPct);
        traps[trapKey] = placed;
        unit.DeductMovePoints(unit.data.trapMovementCost);
        return true;
    }

    public int DamageFort(int tileIndex, int damage, int planetIndex = -1)
    {
        if (damage <= 0) return 0;
        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        var tileData = ts != null ? ts.GetTileData(tileIndex) : null;
        var fort = tileData?.improvementInstanceObject != null
            ? tileData.improvementInstanceObject.GetComponent<ImprovementInstance>()
            : null;
        return fort != null ? fort.ApplyFortDamage(damage) : 0;
    }

    /// <summary>
    /// Remove any improvement from a tile, including trap state.
    /// </summary>
    public void RemoveImprovement(int tileIndex, int planetIndex = -1)
    {
        RemoveImprovementInternal(tileIndex, planetIndex, null, ImprovementRemovalReason.Destroyed, false);
    }

    public bool DismantleImprovement(int tileIndex, Civilization actor, int planetIndex = -1)
    {
        if (!CanDismantleImprovement(tileIndex, actor, planetIndex, out string reason))
        {
            if (!string.IsNullOrEmpty(reason) && actor != null && actor.isPlayerControlled && UIManager.Instance != null)
                UIManager.Instance.ShowNotification(reason);
            return false;
        }

        int resolvedPlanet = planetIndex >= 0 ? planetIndex : (GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : 0);
        var ts = TileSystem.GetForPlanet(resolvedPlanet) ?? TileSystem.Instance;
        var tileData = ts != null ? ts.GetTileData(tileIndex) : null;

        var refundCiv = tileData.improvementOwner ?? actor;
        RemoveImprovementInternal(tileIndex, resolvedPlanet, refundCiv, ImprovementRemovalReason.Dismantled, true);
        return true;
    }

    public bool CanDismantleImprovement(int tileIndex, Civilization actor, int planetIndex, out string reason)
    {
        reason = string.Empty;
        int resolvedPlanet = planetIndex >= 0 ? planetIndex : (GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : 0);
        var ts = TileSystem.GetForPlanet(resolvedPlanet) ?? TileSystem.Instance;
        var tileData = ts != null ? ts.GetTileData(tileIndex) : null;
        if (tileData == null || tileData.improvement == null)
        {
            reason = "There is no improvement to dismantle.";
            return false;
        }
        if (!tileData.improvement.canBeDismantled)
        {
            reason = "This improvement cannot be dismantled.";
            return false;
        }
        if (actor != null && tileData.improvementOwner != null && tileData.improvementOwner != actor)
        {
            reason = "Only the owner can dismantle this improvement.";
            return false;
        }

        var instance = tileData.improvementInstanceObject != null
            ? tileData.improvementInstanceObject.GetComponent<ImprovementInstance>()
            : null;
        int storedUnitCount = instance?.storedUnits?.Count ?? 0;
        if (storedUnitCount > 0)
        {
            reason = $"Move {storedUnitCount} stored unit{(storedUnitCount == 1 ? string.Empty : "s")} before dismantling.";
            return false;
        }

        int storedMissileCount = MissileManager.Instance != null
            ? MissileManager.Instance.GetSiloMissiles(resolvedPlanet, tileIndex).Count
            : 0;
        if (storedMissileCount > 0)
        {
            reason = $"Move {storedMissileCount} stored missile{(storedMissileCount == 1 ? string.Empty : "s")} before dismantling.";
            return false;
        }

        return true;
    }

    public City FindAdministeringCity(Civilization civilization, int tileIndex, int planetIndex)
    {
        if (civilization?.cities == null) return null;
        int resolvedPlanet = ResolvePlanetIndex(planetIndex);
        var candidates = civilization.cities.Where(city => city != null && city.planetIndex == resolvedPlanet).ToList();
        var exact = candidates.FirstOrDefault(city => city.centerTileIndex == tileIndex);
        if (exact != null) return exact;
        var workable = candidates.FirstOrDefault(city => city.IsTileWorkableByThisCity(tileIndex));
        if (workable != null) return workable;
        var tileData = GetTileDataAcrossAllPlanets(tileIndex, resolvedPlanet);
        if (tileData?.improvementOwner != civilization) return null;
        var tileSystem = TileSystem.GetForPlanet(resolvedPlanet) ?? TileSystem.Instance;
        return tileSystem == null ? candidates.FirstOrDefault() : candidates
            .OrderBy(city =>
            {
                int distance = tileSystem.GetTileDistance(city.centerTileIndex, tileIndex);
                return distance < 0 ? int.MaxValue : distance;
            })
            .FirstOrDefault();
    }

    private void RemoveImprovementInternal(int tileIndex, int planetIndex, Civilization refundCiv, ImprovementRemovalReason reason, bool refundCosts)
    {
        if (planetIndex < 0) planetIndex = GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : 0;
        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        var tileData = ts != null ? ts.GetTileData(tileIndex) : null;
        if (tileData == null) return;
        var data = tileData.improvement;
        if (data == null) return;
        var owner = tileData.improvementOwner;
        var instanceObject = tileData.improvementInstanceObject;

        // Optional destroyed prefab
        var destroyedPrefab = reason == ImprovementRemovalReason.Destroyed ? data.GetDestroyedPrefab(owner) : null;
        if (destroyedPrefab != null)
        {
            var go = Instantiate(destroyedPrefab, ts != null ? ts.GetTileSurfacePosition(tileIndex) : Vector3.zero, Quaternion.identity);
            try { var mgr = FindObjectsByType<HexMapChunkManager>().FirstOrDefault(m => m.PlanetGenerator == planetGenerator); if (mgr != null) mgr.RegisterObjectForWrapAtTile(tileIndex, go); } catch { }
            var planetGen = GameManager.Instance != null ? GameManager.Instance.GetPlanetGenerator(planetIndex) : null; // no civ context here
            if (planetGen != null) go.transform.SetParent(planetGen.transform, true);
        }

        if (instanceObject != null)
            Destroy(instanceObject);

        if (refundCosts && refundCiv != null)
            data.RefundDismantleCosts(refundCiv);

        tileData.improvement = null;
        HexEdgeTraversal.InvalidateAccessibility();
        tileData.improvementOwner = null;
        tileData.improvementInstanceObject = null;
        tileData.builtUpgrades = null;
        ts?.SetTileData(tileIndex, tileData);

        if (data.isRoad)
            roadNetworkVersion++;

        long trapKey = ((long)planetIndex << 32) ^ (uint)tileIndex;
        traps.Remove(trapKey);

        OnImprovementRemoved?.Invoke(owner, data, tileIndex, planetIndex, reason);
    }

    /// <summary>
    /// Re-apply saved built upgrades to the runtime instantiated improvement on a tile.
    /// Call this after loading the map to rehydrate visual attachments for modular upgrades.
    /// </summary>
    // Planet-aware rehydration: if planetIndex >= 0, use planet-aware tile lookup so this works in multi-planet mode
    public void RehydrateTileUpgrades(int tileIndex, int planetIndex = -1)
    {
        var ts = (planetIndex >= 0) ? (TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance) : TileSystem.Instance;
        HexTileData tileData = (planetIndex >= 0) ? ts?.GetTileDataFromPlanet(tileIndex, planetIndex) : ts?.GetTileData(tileIndex);

        if (tileData == null) return;
        if (tileData.improvement == null || tileData.improvementInstanceObject == null) return;

        var instanceObj = tileData.improvementInstanceObject;
        var impInstance = instanceObj.GetComponent<ImprovementInstance>();
        if (impInstance == null) impInstance = instanceObj.AddComponent<ImprovementInstance>();
        impInstance.tileIndex = tileIndex;
        impInstance.data = tileData.improvement;
        // Restore owner on runtime instance from persisted tile data
        impInstance.owner = tileData.improvementOwner;
        // Restore labor type assignment from persisted tile data
        if (tileData.improvement.usesLaborTypes)
            impInstance.currentLaborType = ResolveLaborType(tileData.currentLaborTypeId);

        if (tileData.builtUpgrades == null || tileData.builtUpgrades.Count == 0) return;

        foreach (var built in tileData.builtUpgrades)
        {
            // Find the corresponding upgrade definition on the improvement
            var found = System.Array.Find(tileData.improvement.availableUpgrades, u => (!string.IsNullOrEmpty(u.upgradeId) ? u.upgradeId == built : u.upgradeName == built));
            if (found == null) continue;

            // Apply visuals the same way BuildUpgrade would (attach or replace)
            string upgradeKey = !string.IsNullOrEmpty(found.upgradeId) ? found.upgradeId : found.upgradeName;
            if (impInstance.HasApplied(upgradeKey)) continue;

            if (found.makesVisualChange)
            {
                var replacePrefab = found.GetReplacePrefab(tileData.improvementOwner);
                var attachPrefabs = found.GetAttachPrefabs(tileData.improvementOwner);
                if (replacePrefab != null)
                {
                    Vector3 pos = instanceObj.transform.position;
                    Quaternion rot = instanceObj.transform.rotation;
                    var newObj = Instantiate(replacePrefab, pos, rot);
                    try { var mgr = FindObjectsByType<HexMapChunkManager>().FirstOrDefault(m => m.PlanetGenerator == planetGenerator); if (mgr != null) mgr.RegisterObjectForWrapAtTile(tileIndex, newObj); } catch { }
                    var planetGen = GameManager.Instance != null ? GameManager.Instance.GetPlanetGenerator(planetIndex) : null; // no civ context here
                    if (planetGen != null) newObj.transform.SetParent(planetGen.transform, true);
                    var newInst = newObj.GetComponent<ImprovementInstance>() ?? newObj.AddComponent<ImprovementInstance>();
                    newInst.tileIndex = tileIndex;
                    newInst.data = impInstance.data;
                    newInst.appliedUpgrades = new System.Collections.Generic.HashSet<string>(impInstance.appliedUpgrades);

                    newInst.Initialize(tileIndex, tileData.improvement, planetIndex);

                    tileData.improvementInstanceObject = newObj;
                    // Persist change back to the correct planet
                    if (planetIndex >= 0) ts?.SetTileDataOnPlanet(tileIndex, tileData, planetIndex);
                    else ts?.SetTileData(tileIndex, tileData);

                    Destroy(instanceObj);
                    instanceObj = newObj;
                    impInstance = newInst;
                }
                else if (attachPrefabs != null)
                {
                    foreach (var prefab in attachPrefabs)
                    {
                        if (prefab == null) continue;
                        bool already = false;
                        foreach (var child in impInstance.attachedParts)
                        {
                            if (child != null && child.name.Contains(prefab.name)) { already = true; break; }
                        }
                        if (already) continue;

                        var go = Instantiate(prefab, instanceObj.transform);
                        go.transform.localPosition = Vector3.zero;
                        go.transform.localRotation = Quaternion.identity;
                        impInstance.attachedParts.Add(go);
                    }
                }

                impInstance.MarkApplied(upgradeKey);
            }
        }

        // After applying all visuals, recompute defense aggregates and persist tile data
        tileData.RecomputeImprovementDefenseAggregates();
        if (planetIndex >= 0) ts?.SetTileDataOnPlanet(tileIndex, tileData, planetIndex);
        else ts?.SetTileData(tileIndex, tileData);
    }

    /// <summary>
    /// Return the nearest armed trap tile on the given planet that can affect animals within maxRange.
    /// Returns null if none found.
    /// </summary>
    public int? GetNearestTrapForAnimals(int planetIndex, int fromTile, int maxRange)
    {
        if (GameManager.Instance == null) return null;
        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        if (ts == null) return null;

        int bestTile = -1;
        int bestDist = int.MaxValue;
        foreach (var kv in traps)
        {
            var t = kv.Value;
            if (t.planetIndex != planetIndex) continue;
            if (!t.armed || t.usesLeft <= 0) continue;
            var data = t.data;
            if (data == null) continue;

            bool affectsAnimals = data.trapAffectsAnimalsOnly ||
                (data.trapAffectedCategories != null && System.Array.IndexOf(data.trapAffectedCategories, CombatCategory.Animal) >= 0);
            if (!affectsAnimals) continue;

            int d = ts.GetTileDistance(fromTile, t.tileIndex);
            if (d < 0) continue;
            if (d > maxRange) continue;
            if (d < bestDist) { bestDist = d; bestTile = t.tileIndex; }
        }

        return bestTile >= 0 ? bestTile : (int?)null;
    }

    /// <summary>
    /// Purchases and applies an improvement upgrade as one authoritative player-facing transaction.
    /// Costs are restored if applying the upgrade fails after payment.
    /// </summary>
    public bool TryPurchaseAndApplyUpgrade(int tileIndex, int planetIndex, Civilization actor, ImprovementUpgradeData upgrade, out string reason)
    {
        reason = string.Empty;
        planetIndex = ResolvePlanetIndex(planetIndex);
        var tileData = GetTileDataAcrossAllPlanets(tileIndex, planetIndex);
        var evaluation = ImprovementUpgradeRules.Evaluate(tileData?.improvement, tileData, upgrade, actor);
        if (!evaluation.IsInteractable)
        {
            reason = evaluation.Reason;
            return false;
        }

        int originalGold = actor.gold;
        var originalResources = new Dictionary<ResourceData, int>();
        if (upgrade.resourceCosts != null)
        {
            foreach (var cost in upgrade.resourceCosts)
            {
                if (cost?.resource == null || originalResources.ContainsKey(cost.resource)) continue;
                originalResources[cost.resource] = actor.GetResourceCount(cost.resource);
            }
        }

        if (!upgrade.ConsumeRequirements(actor))
        {
            reason = "The upgrade cost could not be paid.";
            RestoreUpgradePayment(actor, originalGold, originalResources);
            return false;
        }

        if (!ApplyUpgradeToTile(tileIndex, planetIndex, upgrade))
        {
            RestoreUpgradePayment(actor, originalGold, originalResources);
            reason = "The upgrade could not be applied. No resources were spent.";
            return false;
        }

        return true;
    }

    private static void RestoreUpgradePayment(Civilization actor, int originalGold, Dictionary<ResourceData, int> originalResources)
    {
        if (actor == null) return;
        int goldDelta = originalGold - actor.gold;
        if (goldDelta != 0) actor.AddGold(goldDelta);
        foreach (var pair in originalResources)
        {
            int missing = pair.Value - actor.GetResourceCount(pair.Key);
            if (missing > 0) actor.AddResource(pair.Key, missing);
        }
    }

    /// <summary>
    /// Apply an improvement upgrade to a tile (visual + persistence). This method does not charge costs.
    /// Used by AI after it pays separately and by TryPurchaseAndApplyUpgrade for player actions.
    /// </summary>
    public bool ApplyUpgradeToTile(int tileIndex, int planetIndex, ImprovementUpgradeData upgrade)
    {
        if (upgrade == null) return false;
        planetIndex = ResolvePlanetIndex(planetIndex);
        var td = GetTileDataAcrossAllPlanets(tileIndex, planetIndex);
        if (td == null || td.improvement == null || td.improvementInstanceObject == null) return false;
        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        GameObject instanceObj = td.improvementInstanceObject;
        var impInstance = instanceObj.GetComponent<ImprovementInstance>();
        if (impInstance == null) impInstance = instanceObj.AddComponent<ImprovementInstance>();
        string reason;
        if (!ImprovementUpgradeRules.PassesPathRules(td.improvement, td, upgrade, out reason)) return false;

        string upgradeKey = ImprovementUpgradeRules.GetKey(upgrade);
        if (impInstance.HasApplied(upgradeKey)) return false;
        if (td.builtUpgrades != null && td.builtUpgrades.Contains(upgradeKey)) return false;

        if (upgrade.makesVisualChange)
        {
            var replacePrefab = upgrade.GetReplacePrefab(td.improvementOwner);
            var attachPrefabs = upgrade.GetAttachPrefabs(td.improvementOwner);
            if (replacePrefab != null)
            {
                Vector3 pos = instanceObj.transform.position;
                Quaternion rot = instanceObj.transform.rotation;
                var newObj = Instantiate(replacePrefab, pos, rot);
                try { var mgr = FindObjectsByType<HexMapChunkManager>().FirstOrDefault(m => m.PlanetGenerator == planetGenerator); if (mgr != null) mgr.RegisterObjectForWrapAtTile(tileIndex, newObj); } catch { }
                var planetGen = GameManager.Instance != null ? GameManager.Instance.GetPlanetGenerator(planetIndex) : null; // no civ context here
                if (planetGen != null) newObj.transform.SetParent(planetGen.transform, true);
                var newInst = newObj.GetComponent<ImprovementInstance>() ?? newObj.AddComponent<ImprovementInstance>();
                newInst.tileIndex = tileIndex;
                newInst.data = impInstance.data;
                newInst.appliedUpgrades = new System.Collections.Generic.HashSet<string>(impInstance.appliedUpgrades);
                newInst.owner = impInstance.owner;
                newInst.Initialize(tileIndex, td.improvement, planetIndex);
                if (impInstance.attachedParts != null && impInstance.attachedParts.Count > 0)
                {
                    newInst.attachedParts = new System.Collections.Generic.List<GameObject>();
                    foreach (var child in impInstance.attachedParts)
                    {
                        if (child == null) continue;
                        child.transform.SetParent(newObj.transform, true);
                        newInst.attachedParts.Add(child);
                    }
                }
                td.improvementInstanceObject = newObj;
                if (planetIndex >= 0 && ts != null) ts.SetTileDataOnPlanet(tileIndex, td, planetIndex);
                else if (ts != null) ts.SetTileData(tileIndex, td);
                Destroy(instanceObj);
                instanceObj = newObj;
                impInstance = newInst;
            }
            else if (attachPrefabs != null && attachPrefabs.Length > 0)
            {
                for (int i = 0; i < attachPrefabs.Length; i++)
                {
                    var prefab = attachPrefabs[i];
                    if (prefab == null) continue;
                    bool already = impInstance.attachedParts != null && impInstance.attachedParts.Any(c => c != null && c.name.Contains(prefab.name));
                    if (already) continue;
                    var go = Instantiate(prefab, instanceObj.transform);
                    Vector3 localPos = Vector3.zero;
                    Quaternion localRot = Quaternion.identity;
                    if (upgrade.attachLocalPositions != null && i < upgrade.attachLocalPositions.Length) localPos = upgrade.attachLocalPositions[i];
                    if (upgrade.attachLocalEulerAngles != null && i < upgrade.attachLocalEulerAngles.Length) localRot = Quaternion.Euler(upgrade.attachLocalEulerAngles[i]);
                    go.transform.localPosition = localPos;
                    go.transform.localRotation = localRot;
                    if (impInstance.attachedParts == null) impInstance.attachedParts = new System.Collections.Generic.List<GameObject>();
                    impInstance.attachedParts.Add(go);
                }
            }
            impInstance.MarkApplied(upgradeKey);
        }
        else
        {
            impInstance.MarkApplied(upgradeKey);
        }

        if (td.builtUpgrades == null) td.builtUpgrades = new System.Collections.Generic.List<string>();
        foreach (string supersededKey in ImprovementUpgradeRules.GetSupersededUpgradeKeys(td.improvement, td, upgrade))
        {
            td.builtUpgrades.Remove(supersededKey);
            impInstance.MarkRemoved(supersededKey);
        }
        if (!td.builtUpgrades.Contains(upgradeKey)) td.builtUpgrades.Add(upgradeKey);
        td.RecomputeImprovementDefenseAggregates();
        if (planetIndex >= 0 && ts != null) ts.SetTileDataOnPlanet(tileIndex, td, planetIndex);
        else if (ts != null) ts.SetTileData(tileIndex, td);
        RaiseStateChanged(tileIndex, planetIndex);
        return true;
    }

    /// <summary>
    /// Rehydrate all saved upgrades on every tile of the given planet.
    /// Uses planet-aware tile lookup so multi-planet games rehydrate correctly.
    /// </summary>
    public void RehydrateAllUpgradesOnPlanet(int planetIndex)
    {
        if (GameManager.Instance == null) return;
        var planetGen = GameManager.Instance.GetPlanetGenerator(planetIndex);
        if (planetGen == null) return;

        int count = planetGen.Grid?.TileCount ?? 0;
        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        for (int i = 0; i < count; i++)
        {
            var tileData = ts != null ? ts.GetTileDataFromPlanet(i, planetIndex) : null;
            if (tileData == null) continue;
            if (tileData.improvement == null) continue;
            // Attempt to rehydrate this tile (no-op if runtime instance not present)
            RehydrateTileUpgrades(i, planetIndex);
        }
    }
}
