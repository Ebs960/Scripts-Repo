using System.Text;
using UnityEngine;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using Unity.Profiling;
#endif

public static class OptimizationBenchmarks
{
    public static long SpatialQueries;
    public static long AuraCacheHits;
    public static long AuraCacheMisses;
    public static long FormationIndexRebuilds;
    public static long FormationIndexQueries;
    public static long VisionContributionUpdates;
    public static long VisualLodChanges;
    public static long BattleReachabilityFloods;
    public static long BattleDamagePreviewCacheHits;
    public static long SaveQueueMerges;
    public static long SpaceMarkerRefreshes;
    public static long EquipmentPoolReuses;
    public static long EquipmentVisualRebuilds;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        SpatialQueries = 0;
        AuraCacheHits = 0;
        AuraCacheMisses = 0;
        FormationIndexRebuilds = 0;
        FormationIndexQueries = 0;
        VisionContributionUpdates = 0;
        VisualLodChanges = 0;
        BattleReachabilityFloods = 0;
        BattleDamagePreviewCacheHits = 0;
        SaveQueueMerges = 0;
        SpaceMarkerRefreshes = 0;
        EquipmentPoolReuses = 0;
        EquipmentVisualRebuilds = 0;
    }

    public static void Sample()
    {
        SpatialQueries = WorldSpatialIndex.QueryCount;
        AuraCacheHits = AuraSystem.RecipientCacheHits;
        AuraCacheMisses = AuraSystem.RecipientRecomputes;
        FormationIndexRebuilds = CampaignArmyService.IndexRebuilds;
        FormationIndexQueries = CampaignArmyService.IndexedQueries;
        VisionContributionUpdates = UnitVisionManager.ContributionUpdates;
        VisualLodChanges = UnitVisualLodSystem.LevelChanges;
        BattleReachabilityFloods = BattlePathfinder.ReachabilityFloods;
        BattleDamagePreviewCacheHits = BattleManager.DamagePreviewCacheHits;
        SaveQueueMerges = SaveWriteCoordinator.WriteQueueMerges;
        EquipmentPoolReuses = EquipmentVisualPool.Reuses;
        EquipmentVisualRebuilds = BaseUnit.EquipmentVisualRebuilds;
    }
}

/// <summary>
/// Development-only performance instrumentation. Aggregates frame time, memory, world-size
/// counters, and AI/DangerMap diagnostics into a single human-readable report so regressions can
/// be measured and compared across sessions, rather than relying on scattered ad-hoc logs.
///
/// This class intentionally does nothing in shipping builds: the ProfilerRecorder fields only
/// exist in editor/development builds, and the periodic auto-log Update() is fully compiled out
/// outside of UNITY_EDITOR/DEVELOPMENT_BUILD, so there is zero runtime cost in a release build.
///
/// Usage: add to a persistent scene object (or call PerformanceBenchmarkRunner.GetOrCreate()),
/// then call GenerateReport()/LogReport() from a debug menu, or let autoLogIntervalSeconds > 0
/// print periodically.
/// </summary>
public sealed class PerformanceBenchmarkRunner : MonoBehaviour
{
    public enum SolarSystemBenchmarkScenario { StandardEarly, StandardMidgame, LateGameStress, MultiPlanetTiers, TradeStableTopology }
    [System.Serializable]
    public struct ScenarioTarget
    {
        public SolarSystemBenchmarkScenario scenario;
        public int cities, combatUnits, workers, animals, tradeRoutes;
        public string description;
    }

    public static readonly ScenarioTarget[] ReproducibleScenarioTargets =
    {
        new ScenarioTarget { scenario=SolarSystemBenchmarkScenario.StandardEarly, cities=8, combatUnits=21, workers=8, animals=40, tradeRoutes=8, description="One Standard planet, early game (~21 actors)" },
        new ScenarioTarget { scenario=SolarSystemBenchmarkScenario.StandardMidgame, cities=100, combatUnits=400, workers=150, animals=150, tradeRoutes=100, description="One Standard planet, midgame" },
        new ScenarioTarget { scenario=SolarSystemBenchmarkScenario.LateGameStress, cities=200, combatUnits=800, workers=200, animals=200, tradeRoutes=300, description="One solar-system late-game stress" },
        new ScenarioTarget { scenario=SolarSystemBenchmarkScenario.MultiPlanetTiers, description="One Full, multiple Warm/Cold, dormant worlds" },
        new ScenarioTarget { scenario=SolarSystemBenchmarkScenario.TradeStableTopology, tradeRoutes=500, description="Many cached routes with no topology mutations" }
    };
    public static PerformanceBenchmarkRunner Instance { get; private set; }
    private int baselineFullRebuilds, baselineRevalidations, baselineReroutes;
    private long baselineCandidatesGenerated;
    private SolarSystemBenchmarkScenario activeScenario;

    public void BeginScenario(SolarSystemBenchmarkScenario scenario)
    {
        activeScenario = scenario;
        baselineFullRebuilds = TradeNetworkManager.FullRebuildCount;
        baselineRevalidations = TradeNetworkManager.RouteRevalidationCount;
        baselineReroutes = TradeNetworkManager.RouteRerouteCount;
        baselineCandidatesGenerated = CandidateGenerationBudget.CandidatesGenerated;
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private static long terrainLutUploads, terrainPartialDispatches, terrainFullDispatches;
    private static long borderPartialEdgeUpdates, borderFullEdgeUpdates, visionRebuilds, forecastSamples;

    internal static void RecordTerrainOverlayLutUpload() => terrainLutUploads++;
    internal static void RecordTerrainOverlayDispatch(bool partial)
    {
        if (partial) terrainPartialDispatches++;
        else terrainFullDispatches++;
    }
    internal static void RecordBorderEdgeUpdates(bool full, int edges)
    {
        if (full) borderFullEdgeUpdates += edges;
        else borderPartialEdgeUpdates += edges;
    }
    internal static void RecordVisionRebuild() => visionRebuilds++;
    internal static void RecordForecastSample() => forecastSamples++;

    [Tooltip("If > 0, automatically logs a report every N seconds. 0 disables auto-logging.")]
    [SerializeField] private float autoLogIntervalSeconds = 0f;

    private ProfilerRecorder mainThreadTimeRecorder;
    private ProfilerRecorder gcAllocatedInFrameRecorder;
    private ProfilerRecorder totalReservedMemoryRecorder;
    private ProfilerRecorder totalUsedMemoryRecorder;

    private float nextAutoLogTime;

    // Rolling frame-time sample for a smoothed average (avoids single-frame spikes dominating the report).
    private const int FrameSampleCount = 60;
    private readonly double[] frameTimesMs = new double[FrameSampleCount];
    private int frameSampleIndex;
    private int frameSamplesTaken;

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);

        mainThreadTimeRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 1);
        gcAllocatedInFrameRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1);
        totalReservedMemoryRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "Total Reserved Memory", 1);
        totalUsedMemoryRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "Total Used Memory", 1);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        mainThreadTimeRecorder.Dispose();
        gcAllocatedInFrameRecorder.Dispose();
        totalReservedMemoryRecorder.Dispose();
        totalUsedMemoryRecorder.Dispose();
    }

    private void Update()
    {
        if (mainThreadTimeRecorder.Valid)
        {
            frameTimesMs[frameSampleIndex] = mainThreadTimeRecorder.LastValue / 1_000_000.0; // ns -> ms
            frameSampleIndex = (frameSampleIndex + 1) % FrameSampleCount;
            if (frameSamplesTaken < FrameSampleCount) frameSamplesTaken++;
        }

        if (autoLogIntervalSeconds > 0f && Time.unscaledTime >= nextAutoLogTime)
        {
            nextAutoLogTime = Time.unscaledTime + autoLogIntervalSeconds;
            Debug.Log(GenerateReport());
        }
    }

    private double AverageFrameTimeMs()
    {
        if (frameSamplesTaken == 0) return 0.0;
        double sum = 0.0;
        for (int i = 0; i < frameSamplesTaken; i++) sum += frameTimesMs[i];
        return sum / frameSamplesTaken;
    }
#endif

    public static PerformanceBenchmarkRunner GetOrCreate()
    {
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<PerformanceBenchmarkRunner>();
        if (existing != null) return existing;
        var go = new GameObject("PerformanceBenchmarkRunner");
        return go.AddComponent<PerformanceBenchmarkRunner>();
    }

    /// <summary>
    /// Builds a full diagnostic report: frame time/memory (editor/dev builds only), world-size
    /// counters, AI phase timings for the most recently processed civ, and DangerMap lifecycle
    /// diagnostics (full rebuilds vs incremental updates - see the Performance Hardening Pass notes).
    /// </summary>
    public string GenerateReport()
    {
        var sb = new StringBuilder(512);
        sb.AppendLine("=== Performance Benchmark Report ===");
        sb.AppendLine($"Scenario: {activeScenario}");
        OptimizationBenchmarks.Sample();
        sb.AppendLine($"Optimization indexes: spatialQueries={OptimizationBenchmarks.SpatialQueries} auraHits={OptimizationBenchmarks.AuraCacheHits} auraMisses={OptimizationBenchmarks.AuraCacheMisses} formationRebuilds={OptimizationBenchmarks.FormationIndexRebuilds} formationQueries={OptimizationBenchmarks.FormationIndexQueries}");
        sb.AppendLine($"Optimization visuals/simulation: visionUpdates={OptimizationBenchmarks.VisionContributionUpdates} lodChanges={OptimizationBenchmarks.VisualLodChanges} battleReachability={OptimizationBenchmarks.BattleReachabilityFloods} damagePreviewHits={OptimizationBenchmarks.BattleDamagePreviewCacheHits} saveQueueMerges={OptimizationBenchmarks.SaveQueueMerges} equipmentPoolReuses={OptimizationBenchmarks.EquipmentPoolReuses} equipmentRebuilds={OptimizationBenchmarks.EquipmentVisualRebuilds}");

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        double avgFrameMs = AverageFrameTimeMs();
        double fps = avgFrameMs > 0 ? 1000.0 / avgFrameMs : 0;
        sb.AppendLine($"Frame time: {avgFrameMs:F2} ms avg over last {frameSamplesTaken} frames (~{fps:F0} FPS)");
        if (gcAllocatedInFrameRecorder.Valid)
            sb.AppendLine($"GC alloc (last frame): {gcAllocatedInFrameRecorder.LastValue / 1024.0:F1} KB");
        if (totalUsedMemoryRecorder.Valid)
            sb.AppendLine($"Managed memory used: {totalUsedMemoryRecorder.LastValue / (1024.0 * 1024.0):F1} MB");
        if (totalReservedMemoryRecorder.Valid)
            sb.AppendLine($"Managed memory reserved: {totalReservedMemoryRecorder.LastValue / (1024.0 * 1024.0):F1} MB");
        sb.AppendLine($"Presentation: LUT uploads={terrainLutUploads} overlay partial={terrainPartialDispatches} full={terrainFullDispatches}");
        sb.AppendLine($"Map borders: partial edge updates={borderPartialEdgeUpdates} full edge updates={borderFullEdgeUpdates}");
        sb.AppendLine($"Simulation: vision rebuilds={visionRebuilds} forecast samples={forecastSamples}");
#else
        sb.AppendLine("Frame time / memory: unavailable outside editor/development builds.");
#endif

        // World-size counters
        var civs = CivilizationManager.Instance != null ? CivilizationManager.Instance.GetAllCivs() : null;
        int civCount = 0, combatUnits = 0, workerUnits = 0, cities = 0;
        if (civs != null)
        {
            civCount = civs.Count;
            foreach (var c in civs)
            {
                if (c == null) continue;
                combatUnits += c.combatUnits?.Count ?? 0;
                workerUnits += c.workerUnits?.Count ?? 0;
                cities += c.cities?.Count ?? 0;
            }
        }
        int animals = AnimalManager.Instance != null ? AnimalManager.Instance.ActiveAnimalCount : 0;
        int routes = TradeNetworkManager.Instance != null ? TradeNetworkManager.Instance.activeRoutes.Count : 0;
        int aggregateEcologies = AnimalManager.Instance != null ? AnimalManager.Instance.AggregateEcologyStateCount : 0;
        sb.AppendLine($"World size: civs={civCount} combatUnits={combatUnits} workerUnits={workerUnits} cities={cities} animals={animals} aggregateEcologies={aggregateEcologies} tradeRoutes={routes}");

        // AI phase timings (most recently processed civ's turn - AIPlanner is a single shared instance)
        var planner = CivilizationManager.Instance != null ? CivilizationManager.Instance.AiPlanner : null;
        if (planner != null)
        {
            sb.AppendLine($"AI last turn: danger={planner.TimeDangerMap:F1}ms ctx={planner.TimeContext:F1}ms " +
                          $"strat={planner.TimeStrategic:F1}ms ops={planner.TimeOperational:F1}ms " +
                          $"tact={planner.TimeTactical:F1}ms total={planner.TimeTotal:F1}ms");
            sb.AppendLine($"DangerMap lifecycle: active={planner.ActiveDangerMapCount} " +
                          $"fullRebuilds={DangerMap.FullRebuildCount} incrementalUpdates={DangerMap.IncrementalUpdateCount} " +
                          $"activeSubscriptions={DangerMap.ActiveSubscriptionCount}");
        }

        sb.AppendLine($"Tactical generation: generated={CandidateGenerationBudget.CandidatesGenerated} accepted={CandidateGenerationBudget.CandidatesAccepted} " +
                      $"capExits={CandidateGenerationBudget.CandidateCapEarlyExits} timeExits={CandidateGenerationBudget.CandidateTimeBudgetEarlyExits}");
        sb.AppendLine($"Trade topology: fullRebuilds={TradeNetworkManager.FullRebuildCount} incrementalNodeUpdates={TradeNetworkManager.IncrementalNodeUpdateCount} " +
                      $"revalidations={TradeNetworkManager.RouteRevalidationCount} reroutes={TradeNetworkManager.RouteRerouteCount} dirtyMarks={TradeNetworkManager.TradeTopologyDirtyCount}");
        sb.AppendLine($"Scenario deltas: fullRebuilds={TradeNetworkManager.FullRebuildCount - baselineFullRebuilds} " +
                      $"routeRevalidations={TradeNetworkManager.RouteRevalidationCount - baselineRevalidations} reroutes={TradeNetworkManager.RouteRerouteCount - baselineReroutes} " +
                      $"candidatesGenerated={CandidateGenerationBudget.CandidatesGenerated - baselineCandidatesGenerated}");

        sb.AppendLine("=====================================");
        return sb.ToString();
    }

    public void LogReport() => Debug.Log(GenerateReport());
}
