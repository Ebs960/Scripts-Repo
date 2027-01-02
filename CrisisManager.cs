using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Manages world-scale crises (Ice Age, Black Death, Bronze Age Collapse, etc.).
/// Only ONE crisis may be active at a time.
///
/// Lifecycle: Dormant → Warning → Active → Escalation → Climax → Resolution → Dormant
///
/// On activation the manager:
///   1. Captures original climate values
///   2. Applies world overrides
///   3. Exposes the crisis mission list directly from CrisisData
///
/// On end:
///   1. Restores original climate
///   2. Clears the active crisis so its mission list is no longer available
/// </summary>
public partial class CrisisManager : MonoBehaviour, ISaveGameParticipant
{
    public static CrisisManager Instance { get; private set; }
    public string SaveKey => "crisis-manager";

    [Header("All Crises")]
    [Tooltip("Every crisis available in the game.")]
    public List<CrisisData> allCrises = new List<CrisisData>();

    [Header("Debug")]
    [Tooltip("Logs the full crisis lifecycle, mission progress, and trigger evaluation.")]
    public bool enableCrisisDebugLogging = true;

    // ─── Events ───
    public event Action<CrisisData> OnCrisisOminousWarning;
    public event Action<CrisisData> OnCrisisObviousWarning;
    public event Action<CrisisData> OnCrisisStarted;
    public event Action<CrisisData, CrisisData.CrisisPhase> OnCrisisPhaseChanged;
    public event Action<CrisisData> OnCrisisEnded;
    public event Action<Civilization, MissionData> OnMissionStarted;
    public event Action<Civilization, MissionData> OnMissionProgressChanged;
    public event Action<Civilization, MissionData, int> OnObjectiveCompleted;
    public event Action<Civilization, MissionData, MissionState> OnMissionCompleted;
    public event Action<Civilization, MissionData, string> OnMissionFailed;
    public event Action<Civilization> OnAsteroidIntercepted;
    public event Action<int, int> OnAsteroidImpact;

    // ─── Public read-only state ───
    public CrisisData ActiveCrisis => activeCrisis;
    public CrisisData.CrisisPhase CurrentPhase => currentPhase;
    public bool IsCrisisActive => activeCrisis != null && currentPhase != CrisisData.CrisisPhase.Dormant;
    /// <summary>How dark this crisis makes the world just now, 0 to 1.</summary>
    public float WorldDarkness => activeCrisis == null ? 0f : activeCrisis.worldDarkness * currentPhase switch
    {
        CrisisData.CrisisPhase.OminousWarning => 0.15f,
        CrisisData.CrisisPhase.ObviousWarning => 0.35f,
        CrisisData.CrisisPhase.Active => 0.6f,
        CrisisData.CrisisPhase.Escalation => 0.8f,
        CrisisData.CrisisPhase.Climax => 1f,
        _ => 0f,
    };

    /// <summary>Crises that have already completed (by crisisName). Prevents re-triggering.</summary>
    public HashSet<string> CrisisHistory => crisisHistory;
    private readonly HashSet<string> crisisHistory = new HashSet<string>();
    private readonly Dictionary<string, CrisisOccurrenceRecord> occurrenceHistory = new Dictionary<string, CrisisOccurrenceRecord>();
    public IReadOnlyDictionary<string, CrisisOccurrenceRecord> OccurrenceHistory => occurrenceHistory;
    public CrisisRuntimeContext ActiveContext { get; private set; }
    public bool? LastWarOfIndependenceOverlordSuccess { get; private set; }

    public int TurnsRemaining
    {
        get
        {
            if (activeCrisis == null || activeCrisis.durationTurns <= 0) return -1;
            int elapsed = CurrentTurn - crisisActiveTurn;
            return Mathf.Max(0, activeCrisis.durationTurns - elapsed);
        }
    }

    public string GetThreatenedRegionDisplayName()
    {
        if (activeCrisis?.mechanic!=CrisisData.CrisisMechanic.AsteroidCountdown || ActiveContext==null) return null;
        var asteroid=ActiveContext.asteroidState;
        var tile=(TileSystem.GetForPlanet(asteroid?.planetIndex ?? 0)??TileSystem.Instance)?.GetTileData(asteroid?.impactTileIndex ?? -1);
        return !string.IsNullOrWhiteSpace(tile?.continentName) ? tile.continentName : $"Continent {ActiveContext.targetContinentId}";
    }

    // ─── Private state ───
    private CrisisData activeCrisis;
    private CrisisData.CrisisPhase currentPhase = CrisisData.CrisisPhase.Dormant;
    private int crisisTriggerTurn;  // turn when TriggerCrisis was called (warning begins)
    private int crisisActiveTurn;   // turn when the crisis actually started (post-warning)

    // Climate + modifier snapshot
    private struct OriginalWorldValues
    {
        public int winterDuration;
        public bool winterForced;
        public float droughtChance;
        public float droughtSeverity;
        public int winterAttritionDamage;
        public float preySpawnMultiplier;      // stored on AnimalManager
        public float predatorSpawnMultiplier;  // stored on AnimalManager
        public float foodMultiplier;            // stored per-civ (we apply a delta)
        public float goldMultiplier;
        public bool captured;
    }
    private OriginalWorldValues originalWorld;
    private readonly Dictionary<int, MissionState> activeMissions = new Dictionary<int, MissionState>();
    // A mission choice is an oath for the whole crisis, not a repeatable quest. Keep this
    // after success/failure so a completed short mission cannot reopen the choice popup.
    private readonly HashSet<int> crisisParticipants = new HashSet<int>();
    // The tech and culture events do not say who raised them, so each civilization keeps its own handlers.
    private readonly Dictionary<Civilization, (Action<TechData> tech, Action<CultureData> culture)> subscribedCivs =
        new Dictionary<Civilization, (Action<TechData>, Action<CultureData>)>();
    private bool subscribedToTurnManager;
    private bool subscribedToImprovementManager;
    private bool subscribedToGameEvents;
    private bool subscribedToDiplomacy;
    private bool subscribedToBandEvents;
    private bool warnedAboutMissingCrises;
    private int lastNoEligibleCrisisWarningRound = int.MinValue;

    [Serializable]
    public class MissionStateSaveData
    {
        public int civIndex;
        public string missionName;
        public int currentObjectiveIndex;
        public int[] objectiveProgress;
        public bool[] objectiveCompleted;
        public int[] resolvedTargets;
        public int[] consecutiveTurnProgress;
        public int[] lastObjectivePollRounds;
        public int startTurn;
        public CrisisNarrativeSnapshot narrativeSnapshot;
    }

    public class MissionState
    {
        public MissionData mission;
        public int currentObjectiveIndex;
        public int[] objectiveProgress;
        public bool[] objectiveCompleted;
        public int[] resolvedTargets;
        public int[] consecutiveTurnProgress;
        public int[] lastObjectivePollRounds;
        public int startTurn;
        public CrisisNarrativeSnapshot narrativeSnapshot;

        public int CompletedObjectiveCount => objectiveCompleted != null ? objectiveCompleted.Count(c => c) : 0;
        public bool AllObjectivesComplete => objectiveCompleted != null && objectiveCompleted.All(c => c);
        public MissionData.Objective CurrentObjective =>
            mission != null && currentObjectiveIndex < mission.objectives.Count
                ? mission.objectives[currentObjectiveIndex]
                : null;
    }

    // ═══════════════════════════════════════════════
    //  Unity lifecycle
    // ═══════════════════════════════════════════════

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        // All crises now live under Assets/Missions/<Crisis>/ and are wired directly into
        // the allCrises inspector list (no more Resources/CrisisContent loading).
    }

    void Start()
    {
        SaveGameRegistry.Register(this);
        TrySubscribeToTurnManager();
        TrySubscribeToGameEvents();
        TrySubscribeToImprovementManager();
        TrySubscribeToDiplomacy();
        TrySubscribeToBandEvents();
        SubscribeToAllCivs();
    }

    void Update()
    {
        // Retry subscriptions that failed in Start() due to singletons not yet existing
        if (!subscribedToTurnManager) TrySubscribeToTurnManager();
        if (!subscribedToGameEvents) TrySubscribeToGameEvents();
        if (!subscribedToImprovementManager) TrySubscribeToImprovementManager();
        if (!subscribedToDiplomacy) TrySubscribeToDiplomacy();
        if (!subscribedToBandEvents) TrySubscribeToBandEvents();
    }

    void OnDestroy()
    {
        SaveGameRegistry.Unregister(this);
        if (subscribedToTurnManager && TurnManager.Instance != null)
            TurnManager.Instance.OnRoundStarted -= HandleRoundStarted;
        if (subscribedToGameEvents && GameEventManager.Instance != null)
        {
            GameEventManager.Instance.OnUnitKilled -= HandleUnitKilled;
            GameEventManager.Instance.OnMissionUnitKilled -= HandleUnitKilled;
            GameEventManager.Instance.OnUnitLost -= HandleUnitLost;
        }
        TryUnsubscribeFromImprovementManager();
        UnsubscribeFromBandEvents();
        if (subscribedToDiplomacy && DiplomacyManager.Instance != null)
            DiplomacyManager.Instance.OnDiplomacyChanged -= HandleDiplomacyChanged;
        UnsubscribeFromAllCivs();
    }

    // ═══════════════════════════════════════════════
    //  Public API
    // ═══════════════════════════════════════════════

    /// <summary>
    /// Trigger a crisis. If it has warningTurns > 0, it enters Warning phase first.
    /// Otherwise it activates immediately. Returns false if another crisis is already running.
    /// </summary>
    public bool TriggerCrisis(CrisisData crisis)
    {
        LogCrisisDebug("TriggerCrisis", $"Request received for {DescribeCrisis(crisis)} at turn={CurrentTurn} while active={DescribeCrisis(activeCrisis)} phase={currentPhase}");

        if (!TryPrepareCrisis(crisis, CurrentTurn, out var context, out string rejectionReason))
        {
            LogCrisisDebug("TriggerCrisis", $"Rejected: {rejectionReason}");
            return false;
        }
        return BeginPreparedCrisis(crisis, context, CurrentTurn);
    }

    private bool BeginPreparedCrisis(CrisisData crisis, CrisisRuntimeContext context, int turn)
    {
        if (crisis == null || context == null || activeCrisis != null)
            return false;

        activeCrisis = crisis;
        crisisTriggerTurn = turn;
        if (!occurrenceHistory.TryGetValue(crisis.crisisName, out var occurrence))
            occurrenceHistory[crisis.crisisName] = occurrence = new CrisisOccurrenceRecord { crisisIdentity = crisis.crisisName };
        occurrence.occurrenceCount++;
        occurrence.lastTriggerTurn = turn;
        ActiveContext = context;
        LogCrisisDebug("TriggerCrisis", $"Accepted: activeCrisis set to {DescribeCrisis(crisis)} with triggerTurn={crisisTriggerTurn}.");

        if (crisis.ominousWarningTurns > 0)
        {
            LogCrisisDebug("TriggerCrisis", $"Entering ominous warning for {crisis.ominousWarningTurns} turns.");
            SetPhase(CrisisData.CrisisPhase.OminousWarning);
            OnCrisisOminousWarning?.Invoke(crisis);
            Debug.Log($"[CrisisManager] Ominous warning for '{crisis.crisisName}' — {crisis.ominousWarningTurns} turns");
        }
        else if (crisis.obviousWarningTurns > 0)
        {
            LogCrisisDebug("TriggerCrisis", $"Skipping ominous warning and entering obvious warning for {crisis.obviousWarningTurns} turns.");
            SetPhase(CrisisData.CrisisPhase.ObviousWarning);
            OnCrisisObviousWarning?.Invoke(crisis);
            Debug.Log($"[CrisisManager] Obvious warning for '{crisis.crisisName}' — {crisis.obviousWarningTurns} turns");
        }
        else
        {
            LogCrisisDebug("TriggerCrisis", "No warning phases configured; activating immediately.");
            ActivateCrisis();
        }

        LogCrisisDebug("TriggerCrisis", $"Completed trigger request for {DescribeCrisis(crisis)}. Current phase={currentPhase}.");
        return true;
    }

    /// <summary>Starts this relationship crisis only after an overlord rejects an ultimatum.</summary>
    public bool TriggerWarOfIndependence(Civilization overlord, Civilization subject)
    {
        if (overlord == null || subject == null || activeCrisis != null) return false;
        var crisis=allCrises.FirstOrDefault(c=>c != null && c.crisisName=="War of Independence");
        if (crisis == null) return false;
        int turn=CurrentTurn;
        activeCrisis=crisis;
        crisisTriggerTurn=turn;
        ActiveContext=new CrisisRuntimeContext {
            crisisIdentity=crisis.crisisName, triggerTurn=turn,
            overlordIndex=GetCivIndex(overlord), subjectIndex=GetCivIndex(subject),
            resolvedRisk=100f, riskExplanation="Full independence demand rejected"
        };
        AddParticipantSnapshot(ActiveContext,overlord);
        AddParticipantSnapshot(ActiveContext,subject);
        if (!occurrenceHistory.TryGetValue(crisis.crisisName,out var occurrence))
            occurrenceHistory[crisis.crisisName]=occurrence=new CrisisOccurrenceRecord { crisisIdentity=crisis.crisisName };
        occurrence.occurrenceCount++;
        occurrence.lastTriggerTurn=turn;
        ActivateCrisis();
        return true;
    }

    /// <summary>Records a rebel victory as failure for the empire; the rebel earns no mission reward.</summary>
    public bool ResolveWarOfIndependenceAsOverlordFailure(Civilization subject)
    {
        if (activeCrisis?.crisisName!="War of Independence" || ActiveContext==null
            || GetCivIndex(subject)!=ActiveContext.subjectIndex) return false;
        int overlordIndex=ActiveContext.overlordIndex;
        var overlord=GetCivByIndex(overlordIndex);
        if (activeMissions.TryGetValue(overlordIndex,out var mission))
            FailMission(overlord,overlordIndex,mission,"The breakaway civilization secured its independence. The empire has failed to preserve the subject relationship.");
        LastWarOfIndependenceOverlordSuccess=false;
        SetPhase(CrisisData.CrisisPhase.Resolution);
        EndCrisis();
        return true;
    }

    /// <summary>Force-end the active crisis immediately.</summary>
    public void ForceEndCrisis()
    {
        if (activeCrisis != null)
        {
            LogCrisisDebug("ForceEndCrisis", $"Force ending {DescribeCrisis(activeCrisis)} at phase={currentPhase} turn={CurrentTurn}.");
            EndCrisis();
        }
    }

    /// <summary>Which crises could be triggered right now?</summary>
    public List<CrisisData> GetAvailableCrises()
    {
        var list = new List<CrisisData>();
        if (activeCrisis != null) return list;
        int turn = CurrentTurn;
        foreach (var c in allCrises)
        {
            if (c == null) continue;
            if (!HasCommonActivationEligibility(c, turn, out _)) continue;
            list.Add(c);
        }
        return list;
    }

    public MissionState GetActiveMission(Civilization civ)
    {
        int idx = GetCivIndex(civ);
        return idx >= 0 && activeMissions.TryGetValue(idx, out var state) ? state : null;
    }

    public int GetDisplayTurnsRemaining()
    {
        if (activeCrisis == null) return -1;

        switch (currentPhase)
        {
            case CrisisData.CrisisPhase.OminousWarning:
            {
                int elapsed = CurrentTurn - crisisTriggerTurn;
                return Mathf.Max(0, activeCrisis.ominousWarningTurns - elapsed);
            }
            case CrisisData.CrisisPhase.ObviousWarning:
            {
                int elapsed = CurrentTurn - crisisTriggerTurn;
                int totalWarning = activeCrisis.ominousWarningTurns + activeCrisis.obviousWarningTurns;
                return Mathf.Max(0, totalWarning - elapsed);
            }
            case CrisisData.CrisisPhase.Active:
            case CrisisData.CrisisPhase.Escalation:
            case CrisisData.CrisisPhase.Climax:
                return TurnsRemaining;
            default:
                return -1;
        }
    }

    public int GetCurrentObjectiveProgress(MissionState state)
    {
        if (state?.objectiveProgress == null) return 0;
        return GetObjectiveProgress(state, state.currentObjectiveIndex);
    }

    /// <summary>Displayed progress. Hold objectives count qualifying turns instead of their momentary value.</summary>
    public int GetObjectiveProgress(MissionState state, int index)
    {
        if (state?.objectiveProgress == null || index < 0 || index >= state.objectiveProgress.Length) return 0;
        return IsHoldObjective(state, index) ? state.consecutiveTurnProgress[index] : state.objectiveProgress[index];
    }

    public int GetObjectiveTarget(MissionState state, int index)
    {
        if (state?.mission?.objectives == null || index < 0 || index >= state.mission.objectives.Count) return 0;
        var objective = state.mission.objectives[index];
        if (IsHoldObjective(state, index)) return objective.requiredConsecutiveTurns;
        return state.resolvedTargets != null && index < state.resolvedTargets.Length
            ? state.resolvedTargets[index] : Mathf.Max(0, objective.targetValue);
    }

    private static bool IsHoldObjective(MissionState state, int index) =>
        state.mission != null && index < state.mission.objectives.Count && state.consecutiveTurnProgress != null &&
        index < state.consecutiveTurnProgress.Length && state.mission.objectives[index].requiredConsecutiveTurns > 0;

    public int GetCurrentObjectiveTarget(MissionState state)
    {
        return state == null ? 0 : GetObjectiveTarget(state, state.currentObjectiveIndex);
    }

    public float GetCurrentObjectiveProgress01(MissionState state)
    {
        int target = GetCurrentObjectiveTarget(state);
        if (target <= 0) return 0f;
        return Mathf.Clamp01((float)GetCurrentObjectiveProgress(state) / target);
    }

    /// <summary>
    /// Every mission of a crisis that concerns this civilization, for a player who decides himself. <see cref="CanChooseMission"/>
    /// tells which are hard or make no sense right now. Empty when there is nothing to choose.
    /// </summary>
    public List<MissionData> GetMissionsToChoose(Civilization civ, CrisisData crisis = null)
    {
        var result = new List<MissionData>();
        var source = crisis != null ? crisis : activeCrisis;
        int index = civ != null ? GetCivIndex(civ) : -1;
        if (source?.crisisMissions == null || index < 0 || activeMissions.ContainsKey(index) || crisisParticipants.Contains(index) ||
            (source == activeCrisis && !IsMissionSelectionOpen())) return result;
        bool any = false;
        foreach (var mission in source.crisisMissions)
        {
            if (mission == null || !MeetsParticipantRole(civ, mission.participantRole)) continue;
            result.Add(mission);
            any |= CanChooseMission(civ, mission, source, out _);
        }
        if (!any) result.Clear();
        return result;
    }

    /// <summary>Whether a mission can be taken on. The remark says why not, or why it will be hard.</summary>
    public bool CanChooseMission(Civilization civ, MissionData mission, CrisisData crisis, out string remark)
    {
        remark = null;
        if (civ == null || mission == null) return false;
        if (!MeetsPrerequisites(civ, mission)) { remark = "Your people do not know enough for this yet."; return false; }
        if (!HasObjectiveBasis(mission, civ) || !HasNarrativeBasis(mission, civ)) { remark = WhyPointless(mission, civ); return false; }
        if (!HasMissionFeasibility(civ, mission, crisis)) remark = WhyHard(civ, mission);
        return true;
    }

    private static string WhyPointless(MissionData mission, Civilization civ)
    {
        bool cities = civ.cities != null && civ.cities.Any(c => c != null);
        foreach (var objective in mission.objectives ?? new List<MissionData.Objective>())
        {
            if (objective == null) continue;
            switch (objective.type)
            {
                case MissionData.ObjectiveType.ReclaimCity: return "You have lost no city that could be won back.";
                case MissionData.ObjectiveType.MaintainTradeIncome: return "You earn nothing from trade that could be kept up.";
                case MissionData.ObjectiveType.DestroyCrisisSpawners: return "There are not enough enemy camps.";
                case MissionData.ObjectiveType.CureInfectedCities:
                case MissionData.ObjectiveType.BuildBuilding:
                case MissionData.ObjectiveType.CompleteCrisisProject:
                case MissionData.ObjectiveType.RaiseAverageHappiness:
                case MissionData.ObjectiveType.RaiseAverageOrder:
                    if (!cities) return "You need a city for this.";
                    break;
            }
        }
        return "There is nothing to do for this mission right now.";
    }

    private string WhyHard(Civilization civ, MissionData mission)
    {
        foreach (var objective in mission.objectives.Where(o => o != null))
        {
            if (objective.type == MissionData.ObjectiveType.MaintainProtectedEncampment && GetProtectedEncampmentSetupTurns(civ) < 0)
                return "Hard: you cannot build a shelter yet.";
            if (objective.type == MissionData.ObjectiveType.DefeatAnimals && !HasReachableAnimalSupply(civ, objective, ResolveObjectiveTarget(objective, civ)))
                return "Hard: few of these animals live near you.";
        }
        return "Hard: there is barely enough time.";
    }

    public List<MissionData> GetAvailableMissions(Civilization civ, CrisisData crisis = null)
    {
        var result = new List<MissionData>();
        var sourceCrisis = crisis != null ? crisis : activeCrisis;
        if (civ == null || sourceCrisis == null || sourceCrisis.crisisMissions == null)
            return result;

        int civIdx = GetCivIndex(civ);
        if (civIdx < 0 || activeMissions.ContainsKey(civIdx) || crisisParticipants.Contains(civIdx))
            return result;

        // Mission choice belongs to the crisis-start turn. This gives the announcement UI
        // the entire turn to open without allowing a late-crisis survival-oath exploit.
        if (sourceCrisis == activeCrisis && !IsMissionSelectionOpen())
            return result;

        foreach (var mission in sourceCrisis.crisisMissions)
        {
            if (mission != null && MeetsParticipantRole(civ, mission.participantRole) && MeetsPrerequisites(civ, mission)
                && HasObjectiveBasis(mission,civ) && HasNarrativeBasis(mission,civ)
                && HasMissionFeasibility(civ, mission, sourceCrisis))
                result.Add(mission);
        }

        return result;
    }

    private bool HasNarrativeBasis(MissionData mission, Civilization civ)
    {
        if (mission == null || mission.missionName != "Grand Coalition") return true;
        return (GetNarrativeSnapshot(civ)?.distinctDemandCount ?? 0) >= 2;
    }

    public CrisisNarrativeSnapshot GetNarrativeSnapshot(Civilization civ)
    {
        int index=GetCivIndex(civ);
        return ActiveContext?.narrativeSnapshots?.FirstOrDefault(s=>s != null && s.civilizationIndex==index);
    }

    private bool HasObjectiveBasis(MissionData mission, Civilization civ)
    {
        if (mission?.objectives == null) return false;
        foreach (var objective in mission.objectives)
        {
            if (objective == null) continue;
            if (objective.targetMode == MissionData.ObjectiveTargetMode.PerAffectedImprovement
                && (ActiveContext?.damagedInfrastructureIds?.Count ?? 0) == 0) return false;
            if (objective.targetMode == MissionData.ObjectiveTargetMode.PerAffectedBuilding
                && CountDisabledBuildings(civ) == 0) return false;
            if (objective.targetMode == MissionData.ObjectiveTargetMode.PerCrisisActorAtActivation
                && GetActorCountAtActivation(objective) < ResolveObjectiveTarget(objective,civ)) return false;
            if (objective.type == MissionData.ObjectiveType.CompleteCrisisProject
                && (objective.specificProject == null || activeCrisis?.crisisProjects == null
                    || !activeCrisis.crisisProjects.Contains(objective.specificProject))) return false;
            if (objective.type == MissionData.ObjectiveType.NegotiateCrisisSettlement
                && !HasLiveCrisisActor(CrisisActorTag.Alien)) return false;
            if (!HasCivilizationBasis(objective, civ)) return false;
        }
        return true;
    }

    private bool MeetsParticipantRole(Civilization civ, MissionData.ParticipantRole role)
    {
        if (role == MissionData.ParticipantRole.Any) return true;
        int index=GetCivIndex(civ);
        return ActiveContext != null && (role == MissionData.ParticipantRole.Overlord
            ? ActiveContext.overlordIndex == index : ActiveContext.subjectIndex == index);
    }

    public IReadOnlyList<CrisisProjectData> GetAvailableCrisisProjects(Civilization civ)
    {
        if (activeCrisis?.crisisProjects == null || ActiveContext == null) return Array.Empty<CrisisProjectData>();
        int index=GetCivIndex(civ);
        return ActiveContext.targetCivilizationIndices.Contains(index)
            ? activeCrisis.crisisProjects.Where(p=>p!=null && ProjectPrerequisitesMet(civ,p)
                && (p.projectEffect!=CrisisProjectData.ProjectEffect.SharedCrisisProject || !IsCrisisProjectCompleted(civ,p))).ToList()
            : (IReadOnlyList<CrisisProjectData>)Array.Empty<CrisisProjectData>();
    }

    public bool ContributeCrisisProject(Civilization civ, City city, CrisisProjectData project, int production)
    {
        if (civ == null || city == null || project == null || production <= 0 || activeCrisis == null || ActiveContext == null) return false;
        if (!GetAvailableCrisisProjects(civ).Contains(project)) return false;
        int civIndex=GetCivIndex(civ), cityId=city.gameObject.GetRuntimeId();
        bool local=project.projectEffect!=CrisisProjectData.ProjectEffect.SharedCrisisProject;
        var state=ActiveContext.projectProgress.FirstOrDefault(p=>p.projectName==project.projectName && p.civilizationIndex==civIndex && (!local || ProjectBelongsToCity(p,city)));
        if (state == null)
        {
            if (project.goldCost > 0 && civ.gold < project.goldCost) return false;
            civ.gold -= project.goldCost;
            state=new CrisisProjectProgress { projectName=project.projectName, civilizationIndex=civIndex, cityId=cityId,
                hasCityLocation=true, cityPlanetIndex=city.planetIndex, cityTileIndex=city.centerTileIndex,
                resolvedProductionCost=ResolveProjectCost(civ,project) };
            ActiveContext.projectProgress.Add(state);
        }
        if (state.completed) return false;
        int cost=Mathf.Max(1,state.resolvedProductionCost);
        state.productionInvested=Mathf.Min(cost,state.productionInvested+production);
        if (state.productionInvested >= cost)
        {
            state.completed=true;
            ApplyCrisisProjectEffect(civ,city,project);
            AddProgress(civ,MissionData.ObjectiveType.CompleteCrisisProject,1,project);
        }
        return true;
    }

    public bool CanQueueCrisisProject(Civilization civ, City city, CrisisProjectData project)
        => civ != null && city != null && city.owner == civ && GetAvailableCrisisProjects(civ).Contains(project)
           && (project.projectEffect==CrisisProjectData.ProjectEffect.SharedCrisisProject
               || !(ActiveContext?.projectProgress?.Any(p=>p.civilizationIndex==GetCivIndex(civ) && ProjectBelongsToCity(p,city)
                    && p.projectName==project.projectName && p.completed) ?? false));

    public bool IsCrisisProjectCompleted(Civilization civ, CrisisProjectData project)
    {
        int index=GetCivIndex(civ);
        return ActiveContext?.projectProgress?.Any(p=>p.civilizationIndex==index && p.projectName==project?.projectName && p.completed) == true;
    }

    public int GetResolvedProjectCost(Civilization civ, CrisisProjectData project)
    {
        int index=GetCivIndex(civ);
        var progress=ActiveContext?.projectProgress?.FirstOrDefault(p=>p.civilizationIndex==index && p.projectName==project?.projectName);
        return progress != null && progress.resolvedProductionCost > 0 ? progress.resolvedProductionCost : ResolveProjectCost(civ,project);
    }

    public int GetProjectProductionInvested(Civilization civ, City city, CrisisProjectData project)
    {
        int index=GetCivIndex(civ); bool local=project!=null && project.projectEffect!=CrisisProjectData.ProjectEffect.SharedCrisisProject;
        return ActiveContext?.projectProgress?.FirstOrDefault(p=>p.civilizationIndex==index && p.projectName==project?.projectName
            && (!local || ProjectBelongsToCity(p,city)))?.productionInvested ?? 0;
    }

    private static bool ProjectBelongsToCity(CrisisProjectProgress progress, City city)
        => progress != null && city != null && (progress.hasCityLocation
            ? progress.cityPlanetIndex == city.planetIndex && progress.cityTileIndex == city.centerTileIndex
            : progress.cityId != -1 && progress.cityId == city.gameObject.GetRuntimeId());

    private static bool PreparationBelongsToCity(AsteroidCityPreparation preparation, City city)
        => preparation != null && city != null && (preparation.hasCityLocation
            ? preparation.cityPlanetIndex == city.planetIndex && preparation.cityTileIndex == city.centerTileIndex
            : preparation.cityId != -1 && preparation.cityId == city.gameObject.GetRuntimeId());

    private int ResolveProjectCost(Civilization civ, CrisisProjectData project)
    {
        if (project == null) return 1;
        if (!project.useDynamicProductionCost) return Mathf.Max(1,project.productionCost);
        int sum=(civ?.cities ?? new List<City>()).Where(c=>c!=null).OrderByDescending(c=>c.GetProductionPerTurn())
            .Take(Mathf.Max(1,project.equivalentTopCityCount)).Sum(c=>Mathf.Max(0,c.GetProductionPerTurn()));
        return Mathf.Max(project.minimumResolvedProductionCost,sum*Mathf.Max(1,project.targetProductionTurns));
    }

    private void ApplyCrisisProjectEffect(Civilization civ, City city, CrisisProjectData project)
    {
        var asteroid=ActiveContext?.asteroidState;
        if (asteroid == null) return;
        if (project.projectEffect == CrisisProjectData.ProjectEffect.EmergencyShelters || project.projectEffect == CrisisProjectData.ProjectEffect.InfrastructureHardening)
        {
            int id=city.gameObject.GetRuntimeId();
            var prep=asteroid.cityPreparations.FirstOrDefault(p=>PreparationBelongsToCity(p,city));
            if (prep==null)
            {
                prep=new AsteroidCityPreparation { cityId=id, hasCityLocation=true,
                    cityPlanetIndex=city.planetIndex, cityTileIndex=city.centerTileIndex };
                asteroid.cityPreparations.Add(prep);
            }
            if (project.projectEffect==CrisisProjectData.ProjectEffect.EmergencyShelters) prep.sheltersCompleted=true;
            else prep.infrastructureHardeningCompleted=true;
            return;
        }
        if (!asteroid.intercepted && !asteroid.impactResolved && TurnsRemaining >= 0)
        {
            asteroid.intercepted=true; asteroid.interceptionTurn=CurrentTurn;
            Debug.Log($"[AsteroidStrike] Interception successful for {civ.civData?.civName} on turn {CurrentTurn}.");
            OnAsteroidIntercepted?.Invoke(civ);
        }
    }

    private bool ProjectPrerequisitesMet(Civilization civ, CrisisProjectData project)
    {
        if (project.validCrisis != null && project.validCrisis != activeCrisis) return false;
        if (project.requiredTechs != null && project.requiredTechs.Any(t=>t!=null && !civ.researchedTechs.Contains(t))) return false;
        if (project.requiredCultures != null && project.requiredCultures.Any(c=>c!=null && !civ.researchedCultures.Contains(c))) return false;
        return true;
    }

    /// <param name="knowingItIsHard">The player was told that he may not manage it and wants to try.</param>
    public bool StartMission(Civilization civ, MissionData mission, bool knowingItIsHard = false)
    {
        LogCrisisDebug("StartMission", $"Request civ={DescribeCiv(civ)} mission={DescribeMission(mission)} activeCrisis={DescribeCrisis(activeCrisis)}");

        if (civ == null || mission == null || activeCrisis == null || activeCrisis.crisisMissions == null)
        {
            LogCrisisDebug("StartMission", "Rejected: civ, mission, active crisis, or crisis mission list is missing.");
            return false;
        }

        int civIdx = GetCivIndex(civ);
        if (civIdx < 0 || activeMissions.ContainsKey(civIdx) || crisisParticipants.Contains(civIdx))
        {
            LogCrisisDebug("StartMission", $"Rejected: civIdx={civIdx}, alreadyHasMission={activeMissions.ContainsKey(civIdx)}.");
            return false;
        }

        if (!IsMissionSelectionOpen()
            || !activeCrisis.crisisMissions.Contains(mission) || !MeetsPrerequisites(civ, mission)
            || !HasObjectiveBasis(mission,civ) || (!knowingItIsHard && !HasMissionFeasibility(civ, mission, activeCrisis)))
        {
            LogCrisisDebug("StartMission", $"Rejected: mission not part of active crisis or prerequisites failed for civ={DescribeCiv(civ)} mission={DescribeMission(mission)}.");
            return false;
        }

        var state = CreateState(mission, civ);
        crisisParticipants.Add(civIdx);
        activeMissions[civIdx] = state;
        LogCrisisDebug("StartMission", $"Mission state created for civIdx={civIdx} objectiveCount={state.objectiveProgress.Length} startTurn={state.startTurn}.");
        OnMissionStarted?.Invoke(civ, mission);
        Debug.Log($"[CrisisManager] {civ.civData?.civName} started mission '{mission.missionName}'");
        ValidateAllActiveConstraints(civ, civIdx, state);
        if (IsStillActive(civIdx, state)) SupplyKillTargets(civ, state, 3);
        LogCrisisDebug("StartMission", $"Mission start completed for civ={DescribeCiv(civ)} mission={DescribeMission(mission)}.");
        return true;
    }

    public void AddProgress(Civilization civ, MissionData.ObjectiveType type, int amount = 1, object filter = null)
    {
        int civIdx = GetCivIndex(civ);
        if (civIdx < 0)
        {
            LogCrisisDebug("AddProgress", $"Ignored progress update because civ index is invalid. civ={DescribeCiv(civ)} type={type} amount={amount}");
            return;
        }

        if (activeMissions.TryGetValue(civIdx, out var state) && !state.AllObjectivesComplete)
        {
            LogCrisisDebug("AddProgress", $"Applying progress civ={DescribeCiv(civ)} civIdx={civIdx} mission={DescribeMission(state.mission)} objective={DescribeObjective(state.CurrentObjective)} type={type} amount={amount} filter={DescribeFilter(filter)}");
            TryAdvance(civ, civIdx, state, type, amount, filter);
        }
        else
        {
            LogCrisisDebug("AddProgress", $"No active mutable mission for civ={DescribeCiv(civ)} civIdx={civIdx}; progress type={type} amount={amount} ignored.");
        }
    }

    /// <summary>Called by gameplay systems only after a qualifying operation succeeds.</summary>
    public void ReportCrisisOutcome(Civilization civ, MissionData.ObjectiveType type, object qualifyingEntity = null, int amount = 1)
    {
        if (IsCrisisActive && civ != null && amount > 0) AddProgress(civ, type, amount, qualifyingEntity);
    }

    public void ReportDiseaseRecovery(City city, DiseaseData disease)
    {
        if (city?.owner != null && activeCrisis?.crisisDisease == disease)
            AddProgress(city.owner, MissionData.ObjectiveType.CureInfectedCities, 1, disease);
    }

    public bool IsAlienSettledWith(Civilization civ)
        => ActiveContext != null && civ != null
           && ActiveContext.alienSettlementCivilizationIndices.Contains(GetCivIndex(civ));

    public bool IsCrisisActorHostileTo(Civilization civ, BaseUnit actor)
    {
        if (civ == null || actor == null || actor.crisisActorTags == CrisisActorTag.None) return false;
        if ((actor.crisisActorTags & CrisisActorTag.Alien) != 0 && IsAlienSettledWith(civ)) return false;
        return ActiveContext != null && ActiveContext.spawnedActorIds.Contains(actor.gameObject.GetRuntimeId())
            && !ActiveContext.integratedActorIds.Contains(actor.gameObject.GetRuntimeId());
    }

    public bool CanIntegrateCrisisActor(Civilization civ, BaseUnit actor)
    {
        int civIndex=GetCivIndex(civ), actorId=actor != null ? actor.gameObject.GetRuntimeId() : -1;
        if (actor == null || civIndex < 0 || !crisisParticipants.Contains(civIndex) || ActiveContext == null
            || !ActiveContext.spawnedActorIds.Contains(actorId) || ActiveContext.integratedActorIds.Contains(actorId)
            || !activeMissions.TryGetValue(civIndex,out var state)) return false;
        return TryGetIntegrationObjective(actor, out var type) &&
            GetTrackedObjectives(state).Any(i => state.mission.objectives[i].type == type &&
                MatchesFilter(state.mission.objectives[i], actor));
    }

    public bool TryIntegrateCrisisActor(Civilization civ, BaseUnit actor)
    {
        if (!CanIntegrateCrisisActor(civ,actor)) return false;
        int actorId=actor.gameObject.GetRuntimeId();
        actor.TransferOwnership(civ);
        ActiveContext.integratedActorIds.Add(actorId);
        TryGetIntegrationObjective(actor, out var type);
        AddProgress(civ,type,1,actor);
        return true;
    }

    public bool CanNegotiateAlienSettlement(Civilization civ)
    {
        int civIndex=GetCivIndex(civ);
        return activeCrisis?.mechanic == CrisisData.CrisisMechanic.AlienLanding && civIndex >= 0
            && crisisParticipants.Contains(civIndex) && HasLiveCrisisActor(CrisisActorTag.Alien)
            && !ActiveContext.alienSettlementCivilizationIndices.Contains(civIndex)
            && activeMissions.TryGetValue(civIndex,out var state)
            && state?.mission?.missionName == "Xenodiplomats"
            && state.CurrentObjective?.type == MissionData.ObjectiveType.NegotiateCrisisSettlement;
    }

    public bool TryNegotiateAlienSettlement(Civilization civ)
    {
        if (!CanNegotiateAlienSettlement(civ)) return false;
        ActiveContext.alienSettlementCivilizationIndices.Add(GetCivIndex(civ));
        AddProgress(civ,MissionData.ObjectiveType.NegotiateCrisisSettlement,1);
        return true;
    }

    public List<MissionStateSaveData> ExportMissionStates()
    {
        var list = new List<MissionStateSaveData>();
        foreach (var kvp in activeMissions)
        {
            var state = kvp.Value;
            if (state?.mission == null)
                continue;

            list.Add(new MissionStateSaveData
            {
                civIndex = kvp.Key,
                missionName = state.mission.missionName,
                currentObjectiveIndex = state.currentObjectiveIndex,
                objectiveProgress = (int[])state.objectiveProgress.Clone(),
                objectiveCompleted = (bool[])state.objectiveCompleted.Clone(),
                resolvedTargets = state.resolvedTargets != null ? (int[])state.resolvedTargets.Clone() : null,
                consecutiveTurnProgress = state.consecutiveTurnProgress != null ? (int[])state.consecutiveTurnProgress.Clone() : null,
                lastObjectivePollRounds = state.lastObjectivePollRounds != null ? (int[])state.lastObjectivePollRounds.Clone() : null,
                startTurn = state.startTurn,
                narrativeSnapshot = state.narrativeSnapshot
            });
        }

        return list;
    }

    public void ImportMissionStates(List<MissionStateSaveData> saved)
    {
        activeMissions.Clear();
        if (saved == null)
            return;

        var missionLookup = new Dictionary<string, MissionData>();
        foreach (var crisis in allCrises)
        {
            if (crisis?.crisisMissions == null)
                continue;

            foreach (var mission in crisis.crisisMissions)
            {
                if (mission != null && !string.IsNullOrEmpty(mission.missionName))
                    missionLookup[mission.missionName] = mission;
            }
        }

        foreach (var saveData in saved)
        {
            if (saveData == null || string.IsNullOrEmpty(saveData.missionName))
                continue;
            if (!missionLookup.TryGetValue(saveData.missionName, out var mission))
                continue;

            activeMissions[saveData.civIndex] = new MissionState
            {
                mission = mission,
                currentObjectiveIndex = saveData.currentObjectiveIndex,
                objectiveProgress = FitToObjectives(saveData.objectiveProgress, mission),
                objectiveCompleted = FitToObjectives(saveData.objectiveCompleted, mission),
                resolvedTargets = saveData.resolvedTargets != null && saveData.resolvedTargets.Length == mission.objectives.Count
                    ? saveData.resolvedTargets : mission.objectives.Select(o => Mathf.Max(0, o.targetValue)).ToArray(),
                consecutiveTurnProgress = FitToObjectives(saveData.consecutiveTurnProgress, mission),
                lastObjectivePollRounds = saveData.lastObjectivePollRounds != null
                    ? FitToObjectives(saveData.lastObjectivePollRounds, mission)
                    : Enumerable.Repeat(CurrentTurn, mission.objectives.Count).ToArray(),
                startTurn = saveData.startTurn,
                narrativeSnapshot = saveData.narrativeSnapshot
            };
        }

        SubscribeToAllCivs();
        foreach (var pair in activeMissions)
        {
            var civ = GetCivByIndex(pair.Key);
            if (civ != null && pair.Value?.mission != null)
                OnMissionProgressChanged?.Invoke(civ, pair.Value.mission);
        }
    }

    /// <summary>Keeps old saves usable after a mission gains or loses objectives.</summary>
    private static T[] FitToObjectives<T>(T[] saved, MissionData mission)
    {
        var result = new T[mission.objectives.Count];
        if (saved != null) Array.Copy(saved, result, Mathf.Min(saved.Length, result.Length));
        return result;
    }

    // ═══════════════════════════════════════════════
    //  Turn processing
    // ═══════════════════════════════════════════════

    private void HandleRoundStarted(int round)
    {
        LogCrisisDebug("HandleRoundStarted", $"Round start round={round} activeCrisis={DescribeCrisis(activeCrisis)} phase={currentPhase} activeMissionCount={activeMissions.Count}");
        TrySubscribeToImprovementManager();
        SubscribeToAllCivs();

        if (activeCrisis == null)
        {
            LogCrisisDebug("HandleRoundStarted", "No active crisis at round start; attempting auto trigger.");
            TryAutoTriggerCrisis(round);
        }

        foreach (var kvp in activeMissions.ToList())
        {
            var civ = GetCivByIndex(kvp.Key);
            if (civ != null)
            {
                LogCrisisDebug("HandleRoundStarted", $"Polling turn objectives for civ={DescribeCiv(civ)} civIdx={kvp.Key} mission={DescribeMission(kvp.Value.mission)} currentObjective={DescribeObjective(kvp.Value.CurrentObjective)}");
                PollTurnObjectives(civ, kvp.Key, kvp.Value, round);
                if (activeMissions.TryGetValue(kvp.Key, out var deadlineState) && deadlineState.mission.completionDeadlineTurns > 0
                    && round - deadlineState.startTurn >= deadlineState.mission.completionDeadlineTurns)
                    FailMission(civ, kvp.Key, deadlineState, !string.IsNullOrWhiteSpace(deadlineState.mission.failureFlavorText)
                        ? deadlineState.mission.failureFlavorText
                        : $"Deadline of {deadlineState.mission.completionDeadlineTurns} turns expired.");
                if (activeMissions.TryGetValue(kvp.Key, out var stillActive) && stillActive == kvp.Value)
                {
                    LogCrisisDebug("HandleRoundStarted", $"Validating active constraints for civ={DescribeCiv(civ)} mission={DescribeMission(kvp.Value.mission)}.");
                    ValidateAllActiveConstraints(civ, kvp.Key, kvp.Value);
                }
            }
        }

        if (activeCrisis == null)
        {
            LogCrisisDebug("HandleRoundStarted", "No active crisis after auto trigger evaluation; exiting round crisis processing.");
            return;
        }

        if ((currentPhase == CrisisData.CrisisPhase.Active || currentPhase == CrisisData.CrisisPhase.Escalation ||
             currentPhase == CrisisData.CrisisPhase.Climax) && HasCrisisDurationExpired(round))
        {
            AdvanceActivePhase(round);
            return;
        }

        TickCrisisMechanic(round);
        TickCrisisActors(round);

        switch (currentPhase)
        {
            case CrisisData.CrisisPhase.OminousWarning:
            {
                int elapsed = round - crisisTriggerTurn;
                LogCrisisDebug("HandleRoundStarted", $"Ominous warning processing elapsed={elapsed}/{activeCrisis.ominousWarningTurns}.");
                if (elapsed >= activeCrisis.ominousWarningTurns)
                {
                    if (activeCrisis.obviousWarningTurns > 0)
                    {
                        LogCrisisDebug("HandleRoundStarted", $"Ominous warning complete; transitioning to obvious warning for {activeCrisis.obviousWarningTurns} turns.");
                        SetPhase(CrisisData.CrisisPhase.ObviousWarning);
                        OnCrisisObviousWarning?.Invoke(activeCrisis);
                    }
                    else
                    {
                        LogCrisisDebug("HandleRoundStarted", "Ominous warning complete and no obvious warning configured; activating crisis.");
                        ActivateCrisis();
                    }
                }
                break;
            }
            case CrisisData.CrisisPhase.ObviousWarning:
            {
                int totalWarning = activeCrisis.ominousWarningTurns + activeCrisis.obviousWarningTurns;
                int elapsed = round - crisisTriggerTurn;
                LogCrisisDebug("HandleRoundStarted", $"Obvious warning processing elapsed={elapsed}/{totalWarning}.");
                if (elapsed >= totalWarning)
                {
                    LogCrisisDebug("HandleRoundStarted", "Warning window complete; activating crisis.");
                    ActivateCrisis();
                }
                break;
            }
            case CrisisData.CrisisPhase.Active:
            case CrisisData.CrisisPhase.Escalation:
            case CrisisData.CrisisPhase.Climax:
                LogCrisisDebug("HandleRoundStarted", $"Advancing active phase for {DescribeCrisis(activeCrisis)} phase={currentPhase}.");
                AdvanceActivePhase(round);
                break;
        }
    }

    private void TickCrisisMechanic(int round)
    {
        if (activeCrisis?.mechanic != CrisisData.CrisisMechanic.LocustInfestation || ActiveContext?.infrastructureStates == null || ImprovementManager.Instance == null) return;
        foreach (var record in ActiveContext.infrastructureStates)
        {
            if (record.state != ImprovementManager.CrisisImprovementState.Infested || round <= record.warningUntilTurn) continue;
            // Escalation is delayed by at least one complete player turn. Untreated farms
            // become destroyed state; workers can clear either state through the public API.
            record.state=ImprovementManager.CrisisImprovementState.Destroyed;
            ImprovementManager.Instance.SetCrisisState(record.planetIndex,record.tileIndex,record.state);
        }
    }

    private void TryAutoTriggerCrisis(int round)
    {
        if (activeCrisis != null)
        {
            LogCrisisDebug("TryAutoTriggerCrisis", $"Skipped because crisis already active: {DescribeCrisis(activeCrisis)}.");
            return;
        }

        var candidates = GetAutoTriggerCandidates(round);
        LogCrisisDebug("TryAutoTriggerCrisis", $"Round={round} candidateCount={candidates.Count} configuredCrises={(allCrises != null ? allCrises.Count : 0)}");
        if (candidates.Count == 0)
        {
            if (!warnedAboutMissingCrises && (allCrises == null || allCrises.Count == 0))
            {
                warnedAboutMissingCrises = true;
                Debug.LogWarning("[CrisisManager] No crises are configured in allCrises, so no crisis can trigger.");
            }
            else
            {
                LogCrisisDebug("TryAutoTriggerCrisis", "No eligible crises found this round.");
                if (lastNoEligibleCrisisWarningRound != round)
                {
                    lastNoEligibleCrisisWarningRound = round;
                    Debug.LogWarning($"[CrisisManager] No eligible crises found on round {round}. Check crisis turn windows, history, and activation requirements.");
                }
            }
            return;
        }

        candidates.Sort((left, right) => CrisisSchedulingPriority.Compare(left.crisis, right.crisis));
        foreach (var candidate in candidates)
        {
            LogCrisisDebug("TryAutoTriggerCrisis", $"Trying candidate after sorting: {DescribeCrisis(candidate.crisis)}");
            if (BeginPreparedCrisis(candidate.crisis, candidate.context, round))
                return;
        }
    }

    private sealed class AutoTriggerCandidate
    {
        public CrisisData crisis;
        public CrisisRuntimeContext context;
    }

    private List<AutoTriggerCandidate> GetAutoTriggerCandidates(int round)
    {
        var candidates = new List<AutoTriggerCandidate>();
        if (allCrises == null || allCrises.Count == 0)
            return candidates;

        foreach (var crisis in allCrises)
        {
            if (!TryPrepareCrisis(crisis, round, out var context, out string rejectionReason))
            {
                LogCrisisDebug("GetAutoTriggerCandidates", $"Rejected candidate {DescribeCrisis(crisis)} at round={round}: {rejectionReason}");
                continue;
            }

            LogCrisisDebug("GetAutoTriggerCandidates", $"Accepted candidate {DescribeCrisis(crisis)} at round={round}.");
            candidates.Add(new AutoTriggerCandidate { crisis = crisis, context = context });
        }

        return candidates;
    }

    private bool TryPrepareCrisis(CrisisData crisis, int turn, out CrisisRuntimeContext context, out string rejectionReason)
    {
        context = null;
        if (!HasCommonActivationEligibility(crisis, turn, out rejectionReason))
            return false;

        context = BuildRuntimeContext(crisis, turn);
        if (context == null)
        {
            rejectionReason = $"no eligible target met the {crisis.minimumRiskScore:0.##} risk threshold";
            return false;
        }
        if (!HasMechanicTargets(crisis, context))
        {
            rejectionReason = $"no participant has anything a {crisis.mechanic} crisis can affect";
            context = null;
            return false;
        }
        return true;
    }

    private bool HasCommonActivationEligibility(CrisisData crisis, int turn, out string rejectionReason)
    {
        rejectionReason = null;
        if (crisis == null)
        {
            rejectionReason = "crisis is null";
            return false;
        }
        if (activeCrisis != null)
        {
            rejectionReason = $"another crisis is already active ({DescribeCrisis(activeCrisis)} phase={currentPhase})";
            return false;
        }
        if (!CanTriggerByHistory(crisis, turn))
        {
            rejectionReason = "occurrence limit or cooldown prevents another trigger";
            return false;
        }
        if (!MatchesAgeAndSeason(crisis))
        {
            rejectionReason = "age or season requirements are not met";
            return false;
        }
        if (turn < crisis.earliestTurn)
        {
            rejectionReason = $"current turn {turn} is earlier than earliestTurn {crisis.earliestTurn}";
            return false;
        }
        if (crisis.latestTurn > 0 && turn > crisis.latestTurn)
        {
            rejectionReason = $"current turn {turn} is later than latestTurn {crisis.latestTurn}";
            return false;
        }

        if (!MeetsCrisisActivationRequirements(crisis, out rejectionReason))
            return false;
        return true;
    }

    private bool MeetsCrisisActivationRequirements(CrisisData crisis, out string rejectionReason)
    {
        rejectionReason = null;
        if (crisis == null)
        {
            rejectionReason = "crisis is null";
            return false;
        }

        bool hasTechRequirements = crisis.requiredTechs != null && crisis.requiredTechs.Any(tech => tech != null);
        bool hasCultureRequirements = crisis.requiredCultures != null && crisis.requiredCultures.Any(culture => culture != null);
        if (!hasTechRequirements && !hasCultureRequirements)
        {
            LogCrisisDebug("MeetsCrisisActivationRequirements", $"{DescribeCrisis(crisis)} has no tech/culture requirements.");
            return true;
        }

        var civs = CivilizationManager.Instance?.GetAllCivs();
        if (civs == null)
        {
            rejectionReason = "no civilizations available to validate requirements";
            return false;
        }

        foreach (var civ in civs)
        {
            if (civ == null)
                continue;

            if (CivilizationMeetsCrisisRequirements(civ, crisis, out string civReason))
            {
                LogCrisisDebug("MeetsCrisisActivationRequirements", $"{DescribeCrisis(crisis)} requirements satisfied by civ={DescribeCiv(civ)}.");
                return true;
            }

            LogCrisisDebug("MeetsCrisisActivationRequirements", $"civ={DescribeCiv(civ)} does not satisfy {DescribeCrisis(crisis)} requirements: {civReason}");
        }

        rejectionReason = "no civilization satisfies the crisis requirements";
        return false;
    }

    private bool CivilizationMeetsCrisisRequirements(Civilization civ, CrisisData crisis, out string rejectionReason)
    {
        rejectionReason = null;
        if (civ == null || crisis == null)
        {
            rejectionReason = "civ or crisis is null";
            return false;
        }

        if (crisis.requiredTechs != null)
        {
            foreach (var tech in crisis.requiredTechs)
            {
                if (tech != null && (civ.researchedTechs == null || !civ.researchedTechs.Contains(tech)))
                {
                    rejectionReason = $"missing tech '{tech.name}'";
                    return false;
                }
            }
        }

        if (crisis.requiredCultures != null)
        {
            foreach (var culture in crisis.requiredCultures)
            {
                if (culture != null && (civ.researchedCultures == null || !civ.researchedCultures.Contains(culture)))
                {
                    rejectionReason = $"missing culture '{culture.name}'";
                    return false;
                }
            }
        }

        return true;
    }

    private void AdvanceActivePhase(int round)
    {
        int elapsed = round - crisisActiveTurn;
        if(activeCrisis.mechanic==CrisisData.CrisisMechanic.AsteroidCountdown) AssignAsteroidAIProduction();
        LogCrisisDebug("AdvanceActivePhase", $"round={round} elapsed={elapsed} phase={currentPhase} duration={activeCrisis.durationTurns} escalationAt={activeCrisis.escalationAtTurn} climaxAt={activeCrisis.climaxAtTurn}");

        if (HasCrisisDurationExpired(round))
        {
            if (activeCrisis.mechanic==CrisisData.CrisisMechanic.AsteroidCountdown)
                ResolveAsteroidDeadline();
            LogCrisisDebug("AdvanceActivePhase", $"Duration expired for {DescribeCrisis(activeCrisis)}; entering resolution.");
            SetPhase(CrisisData.CrisisPhase.Resolution);
            EndCrisis();
            return;
        }

        // Phase transitions (later phases take priority)
        if (activeCrisis.climaxAtTurn > 0 && elapsed >= activeCrisis.climaxAtTurn
            && currentPhase != CrisisData.CrisisPhase.Climax)
        {
            LogCrisisDebug("AdvanceActivePhase", "Climax threshold reached.");
            SetPhase(CrisisData.CrisisPhase.Climax);
            ReapplyWorldOverridesForCurrentPhase();
        }

        else if (activeCrisis.escalationAtTurn > 0 && elapsed >= activeCrisis.escalationAtTurn
                 && currentPhase == CrisisData.CrisisPhase.Active)
        {
            LogCrisisDebug("AdvanceActivePhase", "Escalation threshold reached.");
            SetPhase(CrisisData.CrisisPhase.Escalation);
            ReapplyWorldOverridesForCurrentPhase();
        }
    }

    private bool HasCrisisDurationExpired(int round)
    {
        if (activeCrisis == null || activeCrisis.durationTurns <= 0) return false;
        int elapsed = round - crisisActiveTurn;
        return activeCrisis.mechanic == CrisisData.CrisisMechanic.AsteroidCountdown
            ? elapsed > activeCrisis.durationTurns
            : elapsed >= activeCrisis.durationTurns;
    }

    // ═══════════════════════════════════════════════
    //  Crisis activation / end
    // ═══════════════════════════════════════════════

    private void ActivateCrisis()
    {
        LogCrisisDebug("ActivateCrisis", $"Activating {DescribeCrisis(activeCrisis)} at turn={CurrentTurn}. triggerTurn={crisisTriggerTurn}");
        crisisActiveTurn = CurrentTurn;
        crisisParticipants.Clear();
        RefreshParticipantSnapshots();
        SetPhase(CrisisData.CrisisPhase.Active);

        LogCrisisDebug("ActivateCrisis", "Capturing original world state.");
        CaptureOriginalWorld();
        LogCrisisDebug("ActivateCrisis", "Applying world overrides.");
        ReapplyWorldOverridesForCurrentPhase();
        ApplyCrisisMechanicOnActivation();
        if(activeCrisis.mechanic==CrisisData.CrisisMechanic.AsteroidCountdown) AssignAsteroidAIProduction();
        SnapshotCrisisActorCounts();

        LogCrisisDebug("ActivateCrisis", "Invoking OnCrisisStarted listeners.");
        OnCrisisStarted?.Invoke(activeCrisis);
        SelectAiMissions();
        Debug.Log($"[CrisisManager] Crisis '{activeCrisis.crisisName}' is now ACTIVE");
        LogCrisisDebug("ActivateCrisis", $"Activation complete for {DescribeCrisis(activeCrisis)} activeTurn={crisisActiveTurn}");
    }

    private void SelectAiMissions()
    {
        if (ActiveContext == null) return;
        foreach (int index in ActiveContext.targetCivilizationIndices)
        {
            var civ=GetCivByIndex(index);
            if (civ == null || civ.isPlayerControlled || civ == CivilizationManager.Instance?.playerCiv) continue;
            var legal=GetAvailableMissions(civ);
            if (legal.Count == 0) continue;
            var choice=legal.OrderByDescending(m=>ScoreAiMission(civ,m)).First();
            StartMission(civ,choice);
            ExecuteAiCrisisAction(civ);
        }
    }

    private void ExecuteAiCrisisAction(Civilization civ)
    {
        int index=GetCivIndex(civ);
        if (!activeMissions.TryGetValue(index,out var state)) return;
        foreach (int objectiveIndex in GetTrackedObjectives(state))
        {
            if (!IsStillActive(index, state)) return;
            var objective = state.mission.objectives[objectiveIndex];
            if (objective.type == MissionData.ObjectiveType.CompleteCrisisProject)
            {
               QueueAiMissionProject(civ, objective.specificProject);
            }
            else if (objective.type == MissionData.ObjectiveType.NegotiateCrisisSettlement)
            {
               TryNegotiateAlienSettlement(civ);
            }
            else if (objective.type == MissionData.ObjectiveType.IntegrateCrisisUnits ||
                    objective.type == MissionData.ObjectiveType.ReintegrateCrisisUnits)
            {
               int remaining = Mathf.Max(0, GetObjectiveTarget(state, objectiveIndex) -
                   GetObjectiveProgress(state, objectiveIndex));
               foreach (var actor in FindObjectsByType<BaseUnit>()
                   .Where(a => CanIntegrateCrisisActor(civ, a) && MatchesFilter(objective, a)).Take(remaining).ToList())
                   TryIntegrateCrisisActor(civ, actor);
            }
        }
    }

    private void QueueAiMissionProject(Civilization civ, CrisisProjectData project)
    {
        if (project == null || civ?.cities == null || !GetAvailableCrisisProjects(civ).Contains(project)) return;
        var cities = civ.cities.Where(city => city != null && city.owner == civ).ToList();
        if (cities.Any(city => city.productionQueue != null &&
            city.productionQueue.Any(entry => entry != null && entry.data == project))) return;
        foreach (var city in cities.OrderByDescending(c => c.GetProductionPerTurn()))
        {
            bool alreadyStarted = ActiveContext.projectProgress.Any(progress => progress != null &&
               progress.civilizationIndex == GetCivIndex(civ) && progress.projectName == project.projectName &&
               (project.projectEffect == CrisisProjectData.ProjectEffect.SharedCrisisProject ||
                ProjectBelongsToCity(progress, city)));
            if (!alreadyStarted && civ.gold < project.goldCost) continue;
            if (!city.QueueProduction(project)) continue;
            var queue = city.productionQueue;
            if (queue.Count > 1)
            {
               var entry = queue[queue.Count - 1];
               queue.RemoveAt(queue.Count - 1);
               queue.Insert(0, entry);
            }
            return;
        }
    }

    public float ScoreAiMission(Civilization civ, MissionData mission)
    {
        if (civ == null || mission == null) return float.MinValue;
        var leader=civ.leader; if (leader == null) return 1f+ScoreMissionAchievability(civ,mission);
        float score=1f; var tags=mission.strategyTags;
        if ((tags & MissionData.MissionStrategyTag.Military)!=0) score+=leader.militaryFocus*3f+leader.aggressiveness*.2f;
        if ((tags & MissionData.MissionStrategyTag.Economic)!=0) score+=leader.economicFocus*3f;
        if ((tags & MissionData.MissionStrategyTag.Scientific)!=0) score+=leader.scientificFocus*3f+leader.science*.2f;
        if ((tags & MissionData.MissionStrategyTag.Diplomatic)!=0) score+=leader.diplomacy*.4f;
        if ((tags & MissionData.MissionStrategyTag.Stability)!=0) score+=leader.culturalFocus*2f;
        if ((tags & MissionData.MissionStrategyTag.Repression)!=0) score+=leader.aggressiveness*.3f;
        if ((tags & MissionData.MissionStrategyTag.Reform)!=0) score+=leader.diplomacy*.25f+leader.culturalFocus;
        return score+ScoreMissionAchievability(civ,mission);
    }

    private void ApplyCrisisMechanicOnActivation()
    {
        if (activeCrisis == null || ActiveContext == null) return;
        if (activeCrisis.mechanic == CrisisData.CrisisMechanic.DiseaseOutbreak && activeCrisis.crisisDisease != null && DiseaseManager.Instance != null)
        {
            foreach (int index in ActiveContext.targetCivilizationIndices)
            {
                var civ=GetCivByIndex(index); if (civ?.cities == null) continue;
                // Seed one high-population city; all subsequent loss and spread use DiseaseManager.
                var city=civ.cities.Where(c=>c!=null).OrderByDescending(c=>c.level).FirstOrDefault();
                if (city != null) DiseaseManager.Instance.TriggerDiseaseOnCity(city, activeCrisis.crisisDisease);
            }
        }
        else if (activeCrisis.mechanic == CrisisData.CrisisMechanic.LocustInfestation)
        {
            MarkFarmsInfested(); // never destroys on activation: the player receives an actionable turn.
        }
        else if (activeCrisis.mechanic == CrisisData.CrisisMechanic.IndustrialDamage)
            DisableProductionBuildings();
        else if (activeCrisis.mechanic == CrisisData.CrisisMechanic.RobotDefection)
            DefectRobots();
        else
            SpawnMechanicActors();
    }

    private void MarkFarmsInfested()
    {
        if (ImprovementManager.Instance == null || ActiveContext == null) return;
        var targets=new HashSet<int>(ActiveContext.targetCivilizationIndices);
        var ts=TileSystem.Instance; if (ts == null) return;
        for (int tileIndex=0; tileIndex<ts.TileCount; tileIndex++)
        {
            var tile=ts.GetTileData(tileIndex);
            if (tile?.improvement == null || tile.owner == null || !targets.Contains(GetCivIndex(tile.owner))) continue;
            if (tile.improvement.name.IndexOf("farm",StringComparison.OrdinalIgnoreCase)<0) continue;
            ImprovementManager.Instance.SetCrisisState(0,tileIndex,ImprovementManager.CrisisImprovementState.Infested);
            if (!ActiveContext.damagedInfrastructureIds.Contains(tileIndex)) ActiveContext.damagedInfrastructureIds.Add(tileIndex);
            ActiveContext.infrastructureStates.Add(new CrisisInfrastructureRecord { planetIndex=0, tileIndex=tileIndex, state=ImprovementManager.CrisisImprovementState.Infested, warningUntilTurn=CurrentTurn+1 });
        }
    }

    private void EndCrisis()
    {
        if (activeCrisis == null) return;

        var crisis = activeCrisis;
        LogCrisisDebug("EndCrisis", $"Ending {DescribeCrisis(crisis)} phase={currentPhase} activeMissionCount={activeMissions.Count}");
        Debug.Log($"[CrisisManager] Crisis '{crisis.crisisName}' has ended");

        foreach (var kvp in activeMissions.ToList())
        {
            var civ=GetCivByIndex(kvp.Key);
            if (civ==null) continue;
            PollTurnObjectives(civ,kvp.Key,kvp.Value,CurrentTurn, false);
            foreach (int idx in GetTrackedObjectives(kvp.Value))
                if (IsStillActive(kvp.Key,kvp.Value)) CheckObjectiveCompletion(civ,kvp.Key,kvp.Value,idx,true);
        }

        LogCrisisDebug("EndCrisis", "Restoring original world state.");
        RestoreOriginalWorld();
        LogCrisisDebug("EndCrisis", "Cancelling crisis missions.");
        CancelActiveMissionsForCrisis(crisis);
        RetireCrisisActors();
        RepairRemainingCrisisBuildings();

        crisisHistory.Add(crisis.crisisName);
        if (occurrenceHistory.TryGetValue(crisis.crisisName, out var occurrence)) occurrence.lastResolutionTurn = CurrentTurn;
        LogCrisisDebug("EndCrisis", $"Added '{crisis.crisisName}' to crisis history. HistoryCount={crisisHistory.Count}");
        activeCrisis = null;
        ActiveContext = null;
        currentPhase = CrisisData.CrisisPhase.Dormant;
        crisisParticipants.Clear();
        LogCrisisDebug("EndCrisis", "Crisis state cleared; manager returned to Dormant.");
        OnCrisisEnded?.Invoke(crisis);
    }

    private void HandleUnitKilled(GameEventManager.CombatEventArgs args)
    {
        if (args == null) return;
        var attacker = args.Attacker as BaseUnit;
        var attackerCivilization = args.AttackerCivilization ?? attacker?.owner;
        var defender = args.Defender as BaseUnit;
        if (defender == null) return;

        if (attacker != null && attacker.crisisActorTags != CrisisActorTag.None && defender.owner != null)
            RecordAttributedLoss(defender.owner, defender is WorkerUnit
                ? CrisisAttributedLoss.LossKind.Worker : CrisisAttributedLoss.LossKind.Unit, attacker, 1);
        if (attackerCivilization == null) return;

        bool isAnimal = defender is CombatUnit combat && combat.data != null && combat.data.unitType == CombatCategory.Animal;
        var type = isAnimal ? MissionData.ObjectiveType.DefeatAnimals : MissionData.ObjectiveType.DefeatUnits;
        AddProgress(attackerCivilization, type, 1, defender);
        if (isAnimal)
            AddProgress(attackerCivilization, MissionData.ObjectiveType.HuntOrForage, 1, defender);
        if (defender.crisisActorTags != CrisisActorTag.None)
            AddProgress(attackerCivilization, MissionData.ObjectiveType.DefeatCrisisUnits, 1, defender);
        if (ActiveContext?.spawnerActorIds != null && ActiveContext.spawnerActorIds.Remove(defender.gameObject.GetRuntimeId()))
            AddProgress(attackerCivilization, MissionData.ObjectiveType.DestroyCrisisSpawners, 1, defender);
    }

    public void RecordAttributedLoss(Civilization victim, CrisisAttributedLoss.LossKind kind, BaseUnit source, int amount=1)
    {
        if (ActiveContext == null || victim == null || source == null || source.crisisActorTags == CrisisActorTag.None) return;
        ActiveContext.attributedLosses.Add(new CrisisAttributedLoss {
            kind=kind, victimCivilizationIndex=GetCivIndex(victim), sourceActorId=source.gameObject.GetRuntimeId(),
            sourceTags=source.crisisActorTags, amount=Mathf.Max(1,amount), turn=CurrentTurn
        });
        int index=GetCivIndex(victim);
        if (activeMissions.TryGetValue(index,out var state)) ValidateAllActiveConstraints(victim,index,state);
    }

    public bool ClearOrRepairCrisisImprovement(Civilization actor, int planetIndex, int tileIndex)
    {
        if (actor == null || ActiveContext?.infrastructureStates == null || ImprovementManager.Instance == null) return false;
        var record=ActiveContext.infrastructureStates.FirstOrDefault(r=>r.planetIndex==planetIndex && r.tileIndex==tileIndex);
        if (record == null || record.state==ImprovementManager.CrisisImprovementState.Healthy) return false;
        record.state=ImprovementManager.CrisisImprovementState.Healthy;
        ImprovementManager.Instance.SetCrisisState(planetIndex,tileIndex,record.state);
        AddProgress(actor,MissionData.ObjectiveType.RepairImprovements,1);
        return true;
    }

    private void HandleImprovementBuilt(Civilization owner, ImprovementData improvement, int tileIndex, int planetIndex)
    {
        if (owner == null || improvement == null) return;
        AddProgress(owner, MissionData.ObjectiveType.BuildImprovements, 1, improvement);
        if (IsUnaffectedByCrisis(tileIndex, planetIndex))
            AddProgress(owner, MissionData.ObjectiveType.BuildImprovementsInUnaffectedArea, 1, improvement);
        int civIdx = GetCivIndex(owner);
        if (civIdx >= 0 && activeMissions.TryGetValue(civIdx, out var state))
            ValidateAllActiveConstraints(owner, civIdx, state);
    }

    private void HandleImprovementRemoved(Civilization owner, ImprovementData improvement, int tileIndex, int planetIndex, ImprovementManager.ImprovementRemovalReason reason)
    {
        if (owner == null) return;
        int civIdx = GetCivIndex(owner);
        if (civIdx >= 0 && activeMissions.TryGetValue(civIdx, out var state))
            ValidateAllActiveConstraints(owner, civIdx, state);
    }

    private void HandleUnitLost(GameEventManager.UnitLostEventArgs args)
    {
        var lostUnit = args?.Unit as BaseUnit;
        if (lostUnit == null || lostUnit.owner == null) return;

        int civIdx = GetCivIndex(lostUnit.owner);
        if (civIdx < 0 || !activeMissions.TryGetValue(civIdx, out var state)) return;
        if (state.mission?.constraints == null) return;

        foreach (var constraint in state.mission.constraints)
        {
            if (constraint == null || constraint.type != MissionData.ConstraintType.NoUnitLosses) continue;
            if (!IsConstraintActive(state, constraint)) continue;
            if (!MatchesConstraintUnitFilter(constraint, lostUnit)) continue;

            string reason = ResolveFailureText(
                state.mission,
                constraint.failureFlavorText,
                $"Lost unit '{lostUnit.name}' during mission '{state.mission.missionName}'");
            FailMission(lostUnit.owner, civIdx, state, reason);
            return;
        }
    }

    private void HandleTechResearched(Civilization civ, TechData tech)
    {
        if (civ == null || tech == null) return;
        AddProgress(civ, MissionData.ObjectiveType.ResearchTech, 1, tech);
        RefreshLiveObjectives(civ); // Fire lights every camp the moment it is researched.
    }

    private void HandleCultureCompleted(Civilization civ, CultureData culture)
    {
        if (civ != null && culture != null) AddProgress(civ, MissionData.ObjectiveType.ResearchCulture, 1, culture);
    }
    private void HandlePolicyAdopted(Civilization civ, PolicyData policy)
    {
        if (civ != null && policy != null) AddProgress(civ, MissionData.ObjectiveType.AdoptPolicy, 1);
    }

    private void HandleGovernmentChanged(Civilization civ, GovernmentData gov)
    {
        if (civ != null && gov != null) AddProgress(civ, MissionData.ObjectiveType.ChangeGovernment, 1);
    }

    private void HandleCityFounded(Civilization civ, City city)
    {
        if (civ != null) AddProgress(civ, MissionData.ObjectiveType.FoundCity, 1);
        if (city != null)
        {
            city.OnBuildingCompleted += HandleBuildingCompleted;
            city.OnBuildingRemoved += HandleBuildingRemoved;
        }
    }

    private void HandleBuildingCompleted(City city, BuildingData building)
    {
        if (city != null && city.owner != null)
        {
            AddProgress(city.owner, MissionData.ObjectiveType.BuildBuilding, 1, building);
            int civIdx = GetCivIndex(city.owner);
            if (civIdx >= 0 && activeMissions.TryGetValue(civIdx, out var state))
                ValidateAllActiveConstraints(city.owner, civIdx, state);
        }
    }

    private void HandleBuildingRemoved(City city, BuildingData building, City.BuildingRemovalReason reason)
    {
        if (city == null || city.owner == null) return;
        int civIdx = GetCivIndex(city.owner);
        if (civIdx >= 0 && activeMissions.TryGetValue(civIdx, out var state))
            ValidateAllActiveConstraints(city.owner, civIdx, state);
    }

    private void HandlePantheonFounded(Civilization civ, PantheonData pantheon)
    {
        if (civ != null) AddProgress(civ, MissionData.ObjectiveType.FoundPantheon, 1);
    }

    private void HandleUnitTrained(Civilization civ, CombatUnitData unitData)
    {
        if (civ != null) AddProgress(civ, MissionData.ObjectiveType.TrainUnits, 1, unitData);
    }

    private void HandleDiplomacyChanged(Civilization from, Civilization to, DiplomaticState newState)
    {
        ReportSubjectSettlement(from, to, newState);
        switch (newState)
        {
            case DiplomaticState.Alliance:
                if (from != null) AddProgress(from, MissionData.ObjectiveType.FormAlliance, 1);
                if (to != null) AddProgress(to, MissionData.ObjectiveType.FormAlliance, 1);
                break;
            case DiplomaticState.War:
                if (from != null) AddProgress(from, MissionData.ObjectiveType.DeclareWar, 1);
                if (to != null) AddProgress(to, MissionData.ObjectiveType.DeclareWar, 1);
                break;
            case DiplomaticState.Peace:
                if (from != null) AddProgress(from, MissionData.ObjectiveType.MakePeace, 1);
                if (to != null) AddProgress(to, MissionData.ObjectiveType.MakePeace, 1);
                break;
            case DiplomaticState.Trade:
                if (from != null) AddProgress(from, MissionData.ObjectiveType.EstablishTrade, 1);
                if (to != null) AddProgress(to, MissionData.ObjectiveType.EstablishTrade, 1);
                break;
        }
    }

    // ═══════════════════════════════════════════════
    //  World overrides
    // ═══════════════════════════════════════════════

    private void CaptureOriginalWorld()
    {
        if (originalWorld.captured) return;
        var climate = ClimateManager.Instance;
        var animals = AnimalManager.Instance;
        originalWorld = new OriginalWorldValues
        {
            winterDuration = climate != null ? climate.turnsPerSeason : 3,
            winterForced = climate != null && climate.IsWinterForced,
            droughtChance = climate != null ? climate.summerDroughtChance : 0f,
            droughtSeverity = climate != null ? climate.summerDroughtSeverity : 0f,
            winterAttritionDamage = climate != null ? climate.winterAttritionDamage : 0,
            preySpawnMultiplier = animals != null ? animals.crisisPreySpawnMultiplier : 1f,
            predatorSpawnMultiplier = animals != null ? animals.crisisPredatorSpawnMultiplier : 1f,
            foodMultiplier = 0f, // we store the delta we applied
            captured = true
        };
        LogCrisisDebug("CaptureOriginalWorld", $"Captured original world: winterDuration={originalWorld.winterDuration}, winterForced={originalWorld.winterForced}, droughtChance={originalWorld.droughtChance:F3}, droughtSeverity={originalWorld.droughtSeverity:F3}, winterAttrition={originalWorld.winterAttritionDamage}, preyMul={originalWorld.preySpawnMultiplier:F3}, predatorMul={originalWorld.predatorSpawnMultiplier:F3}");
    }

    private void RestoreOriginalWorld()
    {
        if (!originalWorld.captured) return;

        LogCrisisDebug("RestoreOriginalWorld", $"Restoring original world values. foodDelta={originalWorld.foodMultiplier:F3}");

        // Climate
        if (ClimateManager.Instance != null)
        {
            ClimateManager.Instance.ClearWinterDurationOverride();
            ClimateManager.Instance.SetForceWinterOverride(originalWorld.winterForced);
            ClimateManager.Instance.summerDroughtChance = originalWorld.droughtChance;
            ClimateManager.Instance.summerDroughtSeverity = originalWorld.droughtSeverity;
            ClimateManager.Instance.winterAttritionDamage = originalWorld.winterAttritionDamage;
        }

        // Animals
        if (AnimalManager.Instance != null)
        {
            AnimalManager.Instance.crisisPreySpawnMultiplier = originalWorld.preySpawnMultiplier;
            AnimalManager.Instance.crisisPredatorSpawnMultiplier = originalWorld.predatorSpawnMultiplier;
        }

        // Food — remove the delta we applied to each civ
        if (originalWorld.foodMultiplier != 0f)
        {
            var allCivs = CivilizationManager.Instance?.GetAllCivs();
            if (allCivs != null)
                foreach (var civ in allCivs)
                    if (civ != null) civ.foodModifier -= originalWorld.foodMultiplier;
        }
        ClearBandAndGoldModifiers();

        originalWorld.captured = false;
        LogCrisisDebug("RestoreOriginalWorld", "Original world restoration complete.");
    }

    private void ApplyWorldOverrides(CrisisData.WorldOverride[] overrides)
    {
        if (overrides == null || overrides.Length == 0) return;

        foreach (var ov in overrides)
        {
            LogCrisisDebug("ApplyWorldOverrides", $"Applying override type={ov.type} value={ov.value:F3}");
            switch (ov.type)
            {
                case CrisisData.WorldOverrideType.WinterDurationTurns:
                    if (ClimateManager.Instance != null)
                        ClimateManager.Instance.SetWinterDurationOverride(Mathf.RoundToInt(ov.value));
                    break;
                case CrisisData.WorldOverrideType.ForceWinter:
                    if (ClimateManager.Instance != null && ov.value > 0f)
                        ClimateManager.Instance.SetForceWinterOverride(true);
                    break;
                case CrisisData.WorldOverrideType.DroughtChance:
                    if (ClimateManager.Instance != null)
                        ClimateManager.Instance.summerDroughtChance =
                            Mathf.Max(ClimateManager.Instance.summerDroughtChance, ov.value);
                    break;
                case CrisisData.WorldOverrideType.DroughtSeverity:
                    if (ClimateManager.Instance != null)
                        ClimateManager.Instance.summerDroughtSeverity =
                            Mathf.Max(ClimateManager.Instance.summerDroughtSeverity, ov.value);
                    break;
                case CrisisData.WorldOverrideType.WinterAttritionDamage:
                    if (ClimateManager.Instance != null)
                        ClimateManager.Instance.winterAttritionDamage =
                            Mathf.Max(ClimateManager.Instance.winterAttritionDamage, Mathf.RoundToInt(ov.value));
                    break;
                case CrisisData.WorldOverrideType.PreySpawnMultiplier:
                    if (AnimalManager.Instance != null)
                        AnimalManager.Instance.crisisPreySpawnMultiplier = ov.value;
                    break;
                case CrisisData.WorldOverrideType.PredatorSpawnMultiplier:
                    if (AnimalManager.Instance != null)
                        AnimalManager.Instance.crisisPredatorSpawnMultiplier = ov.value;
                    break;
                case CrisisData.WorldOverrideType.ForagingYieldModifier:
                    if (ClimateManager.Instance != null) ClimateManager.Instance.crisisForagingYieldModifier = ov.value;
                    break;
                case CrisisData.WorldOverrideType.FishingYieldModifier:
                    if (ClimateManager.Instance != null) ClimateManager.Instance.crisisFishingYieldModifier = ov.value;
                    break;
                case CrisisData.WorldOverrideType.BandFoodConsumptionModifier:
                    if (ClimateManager.Instance != null) ClimateManager.Instance.crisisBandFoodConsumptionModifier = ov.value;
                    break;
                case CrisisData.WorldOverrideType.UnprotectedBandGrowthModifier:
                    if (ClimateManager.Instance != null) ClimateManager.Instance.crisisUnprotectedBandGrowthModifier = ov.value;
                    break;
                case CrisisData.WorldOverrideType.GoldYieldMultiplier:
                    ShiftGoldModifier(ov.value - originalWorld.goldMultiplier);
                    originalWorld.goldMultiplier = ov.value;
                    break;
                case CrisisData.WorldOverrideType.FoodYieldMultiplier:
                {
                    // Add as a delta to every civ's foodModifier (e.g. -0.5 = −50% food)
                    float delta = ov.value;
                    // Phase arrays replace, rather than stack, a food delta of the same type.
                    float previousDelta = originalWorld.foodMultiplier;
                    originalWorld.foodMultiplier = delta;
                    var allCivs = CivilizationManager.Instance?.GetAllCivs();
                    if (allCivs != null)
                        foreach (var civ in allCivs)
                            if (civ != null) civ.foodModifier += delta - previousDelta;
                    break;
                }
            }
        }

        LogCrisisDebug("ApplyWorldOverrides", $"Finished applying {overrides.Length} overrides for {DescribeCrisis(activeCrisis)}.");
    }

    private void ReapplyWorldOverridesForCurrentPhase()
    {
        if (activeCrisis == null || !originalWorld.captured) return;

        // Return every mutable value to the captured pre-crisis baseline before layering
        // the phase values. This makes phase events and save/load replay idempotent.
        ResetWorldToCapturedBaseline();
        ApplyWorldOverrides(activeCrisis.worldOverrides);
        if (currentPhase == CrisisData.CrisisPhase.Escalation || currentPhase == CrisisData.CrisisPhase.Climax)
            ApplyWorldOverrides(activeCrisis.escalationWorldOverrides);
        if (currentPhase == CrisisData.CrisisPhase.Climax)
            ApplyWorldOverrides(activeCrisis.climaxWorldOverrides);
    }

    private void ResetWorldToCapturedBaseline()
    {
        if (ClimateManager.Instance != null)
        {
            ClimateManager.Instance.ClearWinterDurationOverride();
            ClimateManager.Instance.SetForceWinterOverride(originalWorld.winterForced);
            ClimateManager.Instance.summerDroughtChance = originalWorld.droughtChance;
            ClimateManager.Instance.summerDroughtSeverity = originalWorld.droughtSeverity;
            ClimateManager.Instance.winterAttritionDamage = originalWorld.winterAttritionDamage;
        }
        if (AnimalManager.Instance != null)
        {
            AnimalManager.Instance.crisisPreySpawnMultiplier = originalWorld.preySpawnMultiplier;
            AnimalManager.Instance.crisisPredatorSpawnMultiplier = originalWorld.predatorSpawnMultiplier;
        }
        if (originalWorld.foodMultiplier != 0f)
        {
            var civs = CivilizationManager.Instance?.GetAllCivs();
            if (civs != null)
                foreach (var civ in civs)
                    if (civ != null) civ.foodModifier -= originalWorld.foodMultiplier;
            originalWorld.foodMultiplier = 0f;
        }
        ClearBandAndGoldModifiers();
    }

    // ═══════════════════════════════════════════════
    //  Phase helpers
    // ═══════════════════════════════════════════════

    private void SetPhase(CrisisData.CrisisPhase phase)
    {
        if (currentPhase == phase) return;
        LogCrisisDebug("SetPhase", $"Phase transition {currentPhase} -> {phase} for {DescribeCrisis(activeCrisis)}");
        currentPhase = phase;
        OnCrisisPhaseChanged?.Invoke(activeCrisis, phase);
        LogPhaseNarrative(phase);
    }

    private void LogPhaseNarrative(CrisisData.CrisisPhase phase)
    {
        if (activeCrisis == null) return;
        string text = phase switch
        {
            CrisisData.CrisisPhase.OminousWarning => activeCrisis.ominousWarningText,
            CrisisData.CrisisPhase.ObviousWarning => activeCrisis.obviousWarningText,
            CrisisData.CrisisPhase.Active => activeCrisis.crisisStartText,
            CrisisData.CrisisPhase.Escalation => activeCrisis.escalationText,
            CrisisData.CrisisPhase.Climax => activeCrisis.climaxText,
            CrisisData.CrisisPhase.Resolution => activeCrisis.resolutionText,
            _ => null,
        };
        if (!string.IsNullOrEmpty(text))
            Debug.Log($"[CrisisManager] [{phase}] {text}");
    }

    // ═══════════════════════════════════════════════
    //  Save / Load
    // ═══════════════════════════════════════════════

    [Serializable]
    public class CrisisSaveData
    {
        public string crisisName;
        public int phase;
        public int triggerTurn;
        public int activeTurn;
        public List<string> injectedMissionNames;
        public List<string> completedCrisisNames;
        public List<CrisisOccurrenceRecord> occurrences;
        public CrisisRuntimeContext runtimeContext;
        public List<int> participantCivIndices;
        public bool hasOriginalWorld;
        public int originalWinterDuration;
        public bool originalWinterForced;
        public float originalDroughtChance;
        public float originalDroughtSeverity;
        public int originalWinterAttritionDamage;
        public float originalPreySpawnMultiplier;
        public float originalPredatorSpawnMultiplier;
        public List<CrisisActorSaveData> actors = new List<CrisisActorSaveData>();
        public float appliedFoodMultiplier, appliedGoldMultiplier;
    }

    public CrisisSaveData ExportCrisisState()
    {
        var data = new CrisisSaveData
        {
            crisisName = activeCrisis != null ? activeCrisis.crisisName : null,
            phase = (int)currentPhase,
            triggerTurn = crisisTriggerTurn,
            activeTurn = crisisActiveTurn,
            injectedMissionNames = new List<string>(),
            participantCivIndices = new List<int>(crisisParticipants),
            hasOriginalWorld = originalWorld.captured,
            originalWinterDuration = originalWorld.winterDuration,
            originalWinterForced = originalWorld.winterForced,
            originalDroughtChance = originalWorld.droughtChance,
            originalDroughtSeverity = originalWorld.droughtSeverity,
            originalWinterAttritionDamage = originalWorld.winterAttritionDamage,
            originalPreySpawnMultiplier = originalWorld.preySpawnMultiplier,
            originalPredatorSpawnMultiplier = originalWorld.predatorSpawnMultiplier
        };
        data.completedCrisisNames = new List<string>(crisisHistory);
        data.occurrences = occurrenceHistory.Values.ToList();
        data.runtimeContext = ActiveContext;
        data.actors = ExportCrisisActors();
        data.appliedFoodMultiplier = originalWorld.foodMultiplier;
        data.appliedGoldMultiplier = originalWorld.goldMultiplier;
        return data;
    }

    public void ImportCrisisState(CrisisSaveData data)
    {
        // Reset
        // Restore an already-applied crisis before replacing its state. This matters for
        // in-place loads and prevents food/climate modifiers from accumulating.
        if (originalWorld.captured)
        {
            // Civilizations were just overwritten with their saved modifiers, so there is no live delta left to undo.
            originalWorld.foodMultiplier = 0f;
            originalWorld.goldMultiplier = 0f;
            RestoreOriginalWorld();
        }
        activeCrisis = null;
        currentPhase = CrisisData.CrisisPhase.Dormant;
        originalWorld.captured = false;
        crisisHistory.Clear();
        occurrenceHistory.Clear();
        crisisParticipants.Clear();

        // Restore history
        if (data != null && data.completedCrisisNames != null)
            foreach (var name in data.completedCrisisNames)
                crisisHistory.Add(name);
        if (data != null && data.occurrences != null)
            foreach (var occurrence in data.occurrences)
                if (occurrence != null && !string.IsNullOrEmpty(occurrence.crisisIdentity))
                    occurrenceHistory[occurrence.crisisIdentity] = occurrence;
        foreach (string completedName in crisisHistory)
        {
            if (string.IsNullOrEmpty(completedName))
                continue;
            if (!occurrenceHistory.TryGetValue(completedName, out var occurrence))
                occurrenceHistory[completedName] = occurrence = new CrisisOccurrenceRecord { crisisIdentity = completedName };
            if (occurrence.occurrenceCount <= 0)
                occurrence.occurrenceCount = 1;
            if (occurrence.lastResolutionTurn < 0)
                occurrence.lastResolutionTurn = CurrentTurn;
        }

        if (data == null || string.IsNullOrEmpty(data.crisisName)) return;

        // Find the CrisisData asset
        CrisisData crisis = null;
        foreach (var c in allCrises)
        {
            if (c != null && c.crisisName == data.crisisName) { crisis = c; break; }
        }
        if (crisis == null)
        {
            Debug.LogWarning($"[CrisisManager] Could not find crisis '{data.crisisName}' during load");
            return;
        }

        activeCrisis = crisis;
        ActiveContext = data.runtimeContext ?? new CrisisRuntimeContext { crisisIdentity = crisis.crisisName, triggerTurn = data.triggerTurn };
        RestoreTargetCity(ActiveContext);
        // Old saves only contain transient Unity object IDs, which cannot identify restored cities.
        foreach (var progress in ActiveContext.projectProgress ?? new List<CrisisProjectProgress>())
            if (progress != null && !progress.hasCityLocation && progress.cityId != -1)
            {
                var project = crisis.crisisProjects?.FirstOrDefault(p => p != null && p.projectName == progress.projectName);
                if (project == null || project.projectEffect != CrisisProjectData.ProjectEffect.SharedCrisisProject)
                    Debug.LogWarning($"[CrisisManager] Cannot restore the city for legacy crisis project '{progress.projectName}'.");
                progress.cityId = -1;
            }
        foreach (var preparation in ActiveContext.asteroidState?.cityPreparations ?? new List<AsteroidCityPreparation>())
            if (preparation != null && !preparation.hasCityLocation)
            {
                Debug.LogWarning("[CrisisManager] Cannot restore a legacy asteroid city preparation without a saved city location.");
                preparation.cityId = -1;
            }
        crisisTriggerTurn = data.triggerTurn;
        crisisActiveTurn = data.activeTurn;
        currentPhase = (CrisisData.CrisisPhase)data.phase;
        if (data.participantCivIndices != null)
            foreach (int civIndex in data.participantCivIndices)
                crisisParticipants.Add(civIndex);

        // Restore world overrides if the crisis is past the warning phases
        if (currentPhase != CrisisData.CrisisPhase.OminousWarning
            && currentPhase != CrisisData.CrisisPhase.ObviousWarning
            && currentPhase != CrisisData.CrisisPhase.Dormant)
        {
            if (data.hasOriginalWorld)
            {
                originalWorld = new OriginalWorldValues
                {
                    winterDuration = data.originalWinterDuration,
                    winterForced = data.originalWinterForced,
                    droughtChance = data.originalDroughtChance,
                    droughtSeverity = data.originalDroughtSeverity,
                    winterAttritionDamage = data.originalWinterAttritionDamage,
                    preySpawnMultiplier = data.originalPreySpawnMultiplier,
                    predatorSpawnMultiplier = data.originalPredatorSpawnMultiplier,
                    // Saved civilizations already include these, so the first reset must take them out again.
                    foodMultiplier = data.appliedFoodMultiplier,
                    goldMultiplier = data.appliedGoldMultiplier,
                    captured = true
                };
            }
            else
            {
                CaptureOriginalWorld();
            }
            ReapplyWorldOverridesForCurrentPhase();
            RestoreCrisisInfrastructureState();
            RestoreCrisisActors(data.actors);
        }

        Debug.Log($"[CrisisManager] Restored crisis '{crisis.crisisName}' in phase {currentPhase}");
        OnCrisisPhaseChanged?.Invoke(activeCrisis, currentPhase);
    }

    private void RestoreCrisisInfrastructureState()
    {
        if (ImprovementManager.Instance == null || ActiveContext?.infrastructureStates == null) return;
        foreach (var record in ActiveContext.infrastructureStates)
            if (string.IsNullOrEmpty(record.buildingName))
                ImprovementManager.Instance.SetCrisisState(record.planetIndex,record.tileIndex,record.state);
    }

    [Serializable]
    private class CrisisParticipantSaveData
    {
        public List<MissionStateSaveData> missionStates = new List<MissionStateSaveData>();
        public CrisisSaveData crisisState;
    }

    public string CaptureStateJson()
    {
        var data = new CrisisParticipantSaveData
        {
            missionStates = ExportMissionStates(),
            crisisState = ExportCrisisState()
        };
        return JsonUtility.ToJson(data);
    }

    public void RestoreStateJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return;

        var data = JsonUtility.FromJson<CrisisParticipantSaveData>(json);
        if (data == null)
            return;

        ImportMissionStates(data.missionStates);
        ImportCrisisState(data.crisisState);
    }

    private void CancelActiveMissionsForCrisis(CrisisData crisis)
    {
        if (crisis?.crisisMissions == null || crisis.crisisMissions.Count == 0)
            return;

        var missionSet = new HashSet<MissionData>(crisis.crisisMissions.Where(m => m != null));
        var toRemove = new List<int>();

        foreach (var kvp in activeMissions)
        {
            if (kvp.Value?.mission != null && missionSet.Contains(kvp.Value.mission))
                toRemove.Add(kvp.Key);
        }

        foreach (var civIdx in toRemove)
            activeMissions.Remove(civIdx);
    }

    private bool MeetsPrerequisites(Civilization civ, MissionData mission)
    {
        int turn = CurrentTurn;
        if (turn < mission.earliestTurn) return false;
        if (mission.latestTurn > 0 && turn > mission.latestTurn) return false;
        if (mission.requiredTechs != null)
            foreach (var tech in mission.requiredTechs)
                if (tech != null && !civ.researchedTechs.Contains(tech)) return false;
        if (mission.requiredCultures != null)
            foreach (var culture in mission.requiredCultures)
                if (culture != null && !civ.researchedCultures.Contains(culture)) return false;
        return true;
    }

    private MissionState CreateState(MissionData mission, Civilization civ)
    {
        LogCrisisDebug("CreateState", $"Creating mission state for {DescribeMission(mission)} objectiveCount={(mission != null && mission.objectives != null ? mission.objectives.Count : 0)} at turn={CurrentTurn}");
        return new MissionState
        {
            mission = mission,
            currentObjectiveIndex = 0,
            objectiveProgress = new int[mission.objectives.Count],
            objectiveCompleted = new bool[mission.objectives.Count],
            resolvedTargets = mission.objectives.Select(o=>ResolveObjectiveTarget(o,civ)).ToArray(),
            consecutiveTurnProgress = new int[mission.objectives.Count],
            lastObjectivePollRounds = Enumerable.Repeat(int.MinValue, mission.objectives.Count).ToArray(),
            narrativeSnapshot = GetNarrativeSnapshot(civ),
            // Survival oaths measure the crisis, not how long the player spent reading
            // the modal. Selection is restricted to this same start turn.
            startTurn = crisisActiveTurn
        };
    }

    public int PreviewObjectiveTarget(MissionData.Objective objective, Civilization civ) => ResolveObjectiveTarget(objective, civ);

    private int ResolveObjectiveTarget(MissionData.Objective objective, Civilization civ)
    {
        if (objective == null) return 0;
        var baseline=ActiveContext?.baselines?.FirstOrDefault(b=>b.civilizationIndex==GetCivIndex(civ));
        float basis=1f;
        switch(objective.targetMode)
        {
            case MissionData.ObjectiveTargetMode.PerCity: basis=baseline?.cityCount ?? civ?.cities?.Count ?? 1; break;
            case MissionData.ObjectiveTargetMode.PerAffectedCity: basis=baseline?.cityCount ?? 1; break;
            case MissionData.ObjectiveTargetMode.PerStartingPopulation: basis=baseline?.population ?? 1; break;
            case MissionData.ObjectiveTargetMode.PerStartingMilitaryUnit: basis=baseline?.militaryUnits ?? 1; break;
            case MissionData.ObjectiveTargetMode.PerAffectedImprovement: basis=Mathf.Max(1,ActiveContext?.damagedInfrastructureIds?.Count ?? 0); break;
            case MissionData.ObjectiveTargetMode.PerStartingTradeRoute: basis=baseline?.startingTradeRoutes ?? 1; break;
            case MissionData.ObjectiveTargetMode.PerStartingRobotUnit: basis=baseline?.robotUnits ?? 0; break;
            case MissionData.ObjectiveTargetMode.PerCrisisActorAtActivation: basis=GetActorCountAtActivation(objective); break;
            case MissionData.ObjectiveTargetMode.PerAffectedBuilding: basis=CountDisabledBuildings(civ); break;
            case MissionData.ObjectiveTargetMode.PercentOfBaseline: basis=GetBaselineMetric(baseline, objective.baselineMetric); break;
        }
        float raw = objective.targetMode==MissionData.ObjectiveTargetMode.Fixed || objective.targetMode==MissionData.ObjectiveTargetMode.PercentOfBaseline
            ? objective.targetValue : objective.targetValue + basis * objective.targetMultiplier;
        int value = Mathf.CeilToInt(raw);
        if (objective.minimumTarget > 0) value = Mathf.Max(value, objective.minimumTarget);
        if (objective.maximumTarget > 0) value = Mathf.Min(value, objective.maximumTarget);
        return Mathf.Max(0, value);
    }

    public static int ResolveCrisisActorTarget(int actorCount, float multiplier, int minimum, int maximum)
    {
        int value=Mathf.CeilToInt(Mathf.Max(0,actorCount)*multiplier);
        if (minimum > 0) value=Mathf.Max(value,minimum);
        if (maximum > 0) value=Mathf.Min(value,maximum);
        return Mathf.Max(0,value);
    }

    private int GetActorCountAtActivation(MissionData.Objective objective)
    {
        if (ActiveContext == null) return 0;
        if (objective == null || !objective.useCrisisActorTagFilter)
            return ActiveContext.spawnedActorIds?.Count ?? 0;
        return ActiveContext.actorCountsAtActivation?
            .Where(s=>s != null && (s.tag & objective.targetCrisisActorTags) != 0)
            .Sum(s=>s.count) ?? 0;
    }

    private void SnapshotCrisisActorCounts()
    {
        if (ActiveContext == null) return;
        ActiveContext.actorCountsAtActivation.Clear();
        var actors=FindObjectsByType<BaseUnit>()
            .Where(a=>a != null && ActiveContext.spawnedActorIds.Contains(a.gameObject.GetRuntimeId())).ToList();
        foreach(CrisisActorTag tag in Enum.GetValues(typeof(CrisisActorTag)))
        {
            if (tag == CrisisActorTag.None || (((int)tag & ((int)tag-1)) != 0)) continue;
            int count=actors.Count(a=>(a.crisisActorTags & tag) != 0);
            if (count > 0) ActiveContext.actorCountsAtActivation.Add(new CrisisActorCountSnapshot { tag=tag,count=count });
        }
    }

    private bool HasLiveCrisisActor(CrisisActorTag tag)
    {
        if (ActiveContext == null) return false;
        return FindObjectsByType<BaseUnit>().Any(a=>a != null
            && (a.crisisActorTags & tag) != 0
            && ActiveContext.spawnedActorIds.Contains(a.gameObject.GetRuntimeId())
            && !ActiveContext.integratedActorIds.Contains(a.gameObject.GetRuntimeId()));
    }

    private static float GetBaselineMetric(CrisisBaselineSnapshot b, MissionData.BaselineMetric metric)
    {
        if (b == null) return 0;
        switch (metric) {
            case MissionData.BaselineMetric.Cities: return b.cityCount;
            case MissionData.BaselineMetric.Infrastructure: return b.buildingCount + b.improvementCount;
            case MissionData.BaselineMetric.Treasury: return b.gold;
            case MissionData.BaselineMetric.FoodReserve: return b.food;
            case MissionData.BaselineMetric.TradeIncome: return b.tradeIncome;
            case MissionData.BaselineMetric.MilitaryUnits: return b.militaryUnits;
            case MissionData.BaselineMetric.RobotUnits: return b.robotUnits;
            default: return b.population;
        }
    }

    private bool CanTriggerByHistory(CrisisData crisis, int turn)
    {
        if (crisis == null) return false;
        occurrenceHistory.TryGetValue(crisis.crisisName, out var record);
        return CrisisOccurrenceRules.CanTrigger(crisis,record,turn,crisisHistory.Contains(crisis.crisisName));
    }

    private bool MatchesAgeAndSeason(CrisisData crisis)
    {
        if (crisis.useSeasonFilter)
        {
            Season season = ClimateManager.Instance != null ? ClimateManager.Instance.GetSeasonForPlanet(0) : Season.Spring;
            if (crisis.allowedSeasons == null || !crisis.allowedSeasons.Contains(season)) return false;
        }
        if (crisis.mustStartAtSeasonBoundary && ClimateManager.Instance != null && !ClimateManager.Instance.IsAtSeasonBoundary)
            return false;
        if (!crisis.useAgeWindow) return true;
        var civs = CivilizationManager.Instance != null ? CivilizationManager.Instance.GetAllCivs() : null;
        if (civs != null)
        foreach (var civ in civs)
        {
            if (civ == null) continue;
            TechAge age = civ.GetCurrentAge();
            if (age >= crisis.minimumAge && age <= crisis.maximumAge) return true;
        }
        return civs == null || civs.Count == 0; // editor/data tests may run without a generated world
    }

    private CrisisRuntimeContext BuildRuntimeContext(CrisisData crisis, int turn)
    {
        var context = new CrisisRuntimeContext { crisisIdentity = crisis.crisisName, triggerTurn = turn };
        var civs = CivilizationManager.Instance != null ? CivilizationManager.Instance.GetAllCivs() : null;
        if (civs == null || civs.Count == 0) return context; // data/edit-mode compatibility

        if (crisis.scope == CrisisData.CrisisScope.Global)
        {
            foreach (var civ in civs) AddParticipantSnapshot(context, civ);
            return context;
        }
        if (crisis.scope == CrisisData.CrisisScope.Continent)
        {
            var continentCounts=new Dictionary<int,int>();
            foreach(var civ in civs) foreach(var city in civ?.cities ?? new List<City>())
            {
                if (city==null) continue; var ts=TileSystem.GetForPlanet(city.planetIndex) ?? TileSystem.Instance;
                int id=ts?.GetTileData(city.centerTileIndex)?.continentId ?? -1; if(id<0) continue;
                continentCounts[id]=continentCounts.TryGetValue(id,out var count)?count+city.level:city.level;
            }
            if (continentCounts.Count==0) return null;
            // Asteroids choose once from every inhabited continent. Other continent crises retain
            // their established highest-risk/population targeting behaviour.
            var validContinents=continentCounts.Keys.ToList();
            context.targetContinentId=crisis.mechanic==CrisisData.CrisisMechanic.AsteroidCountdown
                ? validContinents[UnityEngine.Random.Range(0,validContinents.Count)]
                : continentCounts.OrderByDescending(k=>k.Value).First().Key;
            foreach(var civ in civs)
                if(civ?.cities != null && civ.cities.Any(city=>city!=null && (TileSystem.GetForPlanet(city.planetIndex)??TileSystem.Instance)?.GetTileData(city.centerTileIndex)?.continentId==context.targetContinentId))
                    AddParticipantSnapshot(context,civ);
            if (crisis.mechanic==CrisisData.CrisisMechanic.AsteroidCountdown)
                InitializeAsteroidContext(context,crisis,civs,turn);
            return context;
        }

        if (crisis.scope == CrisisData.CrisisScope.SubjectRelationship)
        {
            VassalContract best = null;
            foreach (var candidate in civs)
            {
                var contract = SubjectManager.Instance?.GetOverlordContract(candidate);
                if (contract == null) continue;
                if (best == null || contract.libertyDesire + contract.tributeExhaustion > best.libertyDesire + best.tributeExhaustion)
                    best = contract;
            }
            if (best == null || best.libertyDesire + best.tributeExhaustion < crisis.minimumRiskScore) return null;
            context.overlordIndex = GetCivIndex(best.overlord);
            context.subjectIndex = GetCivIndex(best.subject);
            context.resolvedRisk = best.libertyDesire + best.tributeExhaustion;
            context.riskExplanation = $"liberty desire {best.libertyDesire:0.#}, tribute exhaustion {best.tributeExhaustion:0.#}";
            AddParticipantSnapshot(context, best.overlord); AddParticipantSnapshot(context, best.subject);
            return context;
        }

        Civilization selected = null; CrisisRiskEvaluator.Result selectedRisk = default;
        foreach (var civ in civs)
        {
            if (!IsEligiblePoliticalStructure(crisis, civ)) continue;
            var inputs=BuildRiskInputs(civ);
            var risk = crisis.mechanic == CrisisData.CrisisMechanic.TerroristCells
                ? CrisisRiskEvaluator.EvaluateTerrorism(inputs)
                : crisis.mechanic == CrisisData.CrisisMechanic.RobotDefection
                    ? CrisisRiskEvaluator.EvaluateRobotUprising(inputs)
                    : CrisisRiskEvaluator.EvaluatePoliticalInstability(inputs);
            if (selected == null || risk.score > selectedRisk.score) { selected = civ; selectedRisk = risk; }
        }
        if (selected == null || selectedRisk.score < crisis.minimumRiskScore) return null;
        context.resolvedRisk = selectedRisk.score; context.riskExplanation = selectedRisk.explanation;
        AddParticipantSnapshot(context, selected);
        if (crisis.scope == CrisisData.CrisisScope.City && selected.cities != null)
        {
            var city = selected.cities.Where(c => c != null).OrderBy(c => c.orderRating + c.moraleRating + c.loyalty).FirstOrDefault();
            SetTargetCity(context, city);
        }
        return context;
    }

    private void InitializeAsteroidContext(CrisisRuntimeContext context, CrisisData crisis, IReadOnlyList<Civilization> civs, int turn)
    {
        var affectedCities=civs.Where(c=>c!=null).SelectMany(c=>c.cities ?? new List<City>()).Where(city=>city!=null)
            .Where(city=>(TileSystem.GetForPlanet(city.planetIndex)??TileSystem.Instance)?.GetTileData(city.centerTileIndex)?.continentId==context.targetContinentId).ToList();
        int planet=affectedCities.FirstOrDefault()?.planetIndex ?? 0;
        var ts=TileSystem.GetForPlanet(planet) ?? TileSystem.Instance;
        var tiles=new List<int>(); var preferred=new List<int>();
        if(ts!=null) for(int i=0;i<ts.TileCount;i++)
        {
            var tile=ts.GetTileData(i); if(tile==null || tile.continentId!=context.targetContinentId || !tile.isLand) continue;
            tiles.Add(i);
            if(tile.owner!=null || tile.improvement!=null || tile.controllingCity!=null) preferred.Add(i);
            if(tile.improvement!=null)
                context.infrastructureStates.Add(new CrisisInfrastructureRecord { planetIndex=planet,tileIndex=i,state=ImprovementManager.CrisisImprovementState.Healthy });
        }
        var pool=preferred.Count>0?preferred:tiles;
        int impact=pool.Count>0?pool[UnityEngine.Random.Range(0,pool.Count)]:affectedCities.FirstOrDefault()?.centerTileIndex ?? -1;
        context.asteroidState=new AsteroidThreatState { planetIndex=planet,targetContinentId=context.targetContinentId,
            impactTileIndex=impact,impactTurn=turn+crisis.ominousWarningTurns+crisis.obviousWarningTurns+crisis.durationTurns };
        foreach(var project in crisis.crisisProjects ?? Array.Empty<CrisisProjectData>()) foreach(var civIndex in context.targetCivilizationIndices)
        {
            var civ=GetCivByIndex(civIndex); if(civ==null || project==null) continue;
            context.projectProgress.Add(new CrisisProjectProgress { projectName=project.projectName,civilizationIndex=civIndex,
                resolvedProductionCost=ResolveProjectCost(civ,project) });
        }
        Debug.Log($"[AsteroidStrike] Selected continent {context.targetContinentId} containing {affectedCities.Count} cities across {context.targetCivilizationIndices.Count} civilizations; impact tile {impact}.");
    }

    private void AssignAsteroidAIProduction()
    {
        if(ActiveContext?.asteroidState==null || ActiveContext.asteroidState.intercepted) return;
        var interceptor=activeCrisis?.crisisProjects?.FirstOrDefault(p=>p!=null && p.projectEffect==CrisisProjectData.ProjectEffect.SharedCrisisProject);
        if(interceptor==null) return;
        foreach(int index in ActiveContext.targetCivilizationIndices)
        {
            var civ=GetCivByIndex(index); if(civ==null || civ.isPlayerControlled || IsCrisisProjectCompleted(civ,interceptor)) continue;
            // Empty queues are claimed in descending industrial order. Existing crisis assignments
            // remain at the head, so ordinary AI planning cannot overwrite them every turn.
            foreach(var city in (civ.cities??new List<City>()).Where(c=>c!=null && (c.productionQueue==null || c.productionQueue.Count==0))
                .OrderByDescending(c=>c.GetProductionPerTurn()).Take(Mathf.Max(1,interceptor.equivalentTopCityCount)))
                city.QueueProduction(interceptor);
        }
    }

    private void ResolveAsteroidDeadline()
    {
        var asteroid=ActiveContext?.asteroidState;
        if(asteroid==null || asteroid.intercepted || asteroid.impactResolved) return;
        asteroid.impactResolved=true;
        var ts=TileSystem.GetForPlanet(asteroid.planetIndex) ?? TileSystem.Instance;
        if(ts==null || asteroid.impactTileIndex<0) return;
        for(int tileIndex=0;tileIndex<ts.TileCount;tileIndex++)
        {
            var tile=ts.GetTileData(tileIndex);
            if(tile==null || tile.continentId!=asteroid.targetContinentId) continue;
            int distance=ts.GetWrappedHexDistance(asteroid.impactTileIndex,tileIndex);
            if(distance>asteroid.disruptionRadius) continue;
            float severity=GetAsteroidSeverity(distance,asteroid.epicenterRadius,asteroid.severeRadius,asteroid.disruptionRadius);
            var city=tile.controllingCity;
            var prep=city!=null?asteroid.cityPreparations.FirstOrDefault(p=>PreparationBelongsToCity(p,city)):null;
            if(tile.improvement!=null && UnityEngine.Random.value < ApplyAsteroidMitigation(severity,prep?.infrastructureHardeningCompleted==true,.6f))
            {
                ImprovementManager.Instance?.SetCrisisState(asteroid.planetIndex,tileIndex,ImprovementManager.CrisisImprovementState.Destroyed);
                var record=ActiveContext.infrastructureStates.FirstOrDefault(r=>r.planetIndex==asteroid.planetIndex&&r.tileIndex==tileIndex);
                if(record==null) { record=new CrisisInfrastructureRecord { planetIndex=asteroid.planetIndex,tileIndex=tileIndex }; ActiveContext.infrastructureStates.Add(record); }
                record.state=ImprovementManager.CrisisImprovementState.Destroyed;
                RecordAttributedLoss(tile.improvementOwner ?? tile.owner,CrisisAttributedLoss.LossKind.Improvement,1);
            }
        }
        foreach(int civIndex in ActiveContext.targetCivilizationIndices) foreach(var city in GetCivByIndex(civIndex)?.cities?.Where(c=>c!=null).ToList() ?? new List<City>())
        {
            var cityTile=ts.GetTileData(city.centerTileIndex); if(city.planetIndex!=asteroid.planetIndex || cityTile?.continentId!=asteroid.targetContinentId) continue;
            int distance=ts.GetWrappedHexDistance(asteroid.impactTileIndex,city.centerTileIndex); if(distance>asteroid.disruptionRadius) continue;
            float severity=GetAsteroidSeverity(distance,asteroid.epicenterRadius,asteroid.severeRadius,asteroid.disruptionRadius);
            var prep=asteroid.cityPreparations.FirstOrDefault(p=>PreparationBelongsToCity(p,city));
            int loss=Mathf.Min(city.level-1,Mathf.Max(0,Mathf.RoundToInt(city.level*ApplyAsteroidMitigation(severity,prep?.sheltersCompleted==true,.7f))));
            if(loss>0) { city.level-=loss; RecordAttributedLoss(city.owner,CrisisAttributedLoss.LossKind.Population,loss*PeoplePerCityLevel); }
            int buildingLosses=0;
            foreach(var built in city.EnumerateOperationalBuildingsWithIndex().ToList())
                if(UnityEngine.Random.value<ApplyAsteroidMitigation(severity,prep?.infrastructureHardeningCompleted==true,.6f))
                { city.SetBuildingDisasterDamaged(built.index,true); buildingLosses++; }
            if(buildingLosses>0) RecordAttributedLoss(city.owner,CrisisAttributedLoss.LossKind.Building,buildingLosses);
            city.defenseRating=Mathf.Max(0,city.defenseRating-Mathf.RoundToInt(city.maxDefense*severity));
            city.orderRating=Mathf.Max(0,city.orderRating-Mathf.RoundToInt(40f*severity));
            city.moraleRating=Mathf.Max(0,city.moraleRating-Mathf.RoundToInt(40f*severity));
        }
        Debug.Log($"[AsteroidStrike] Impact resolved once at planet {asteroid.planetIndex}, tile {asteroid.impactTileIndex}.");
        OnAsteroidImpact?.Invoke(asteroid.planetIndex,asteroid.impactTileIndex);
    }

    public static float GetAsteroidSeverity(int distance, int epicenterRadius=1, int severeRadius=3, int disruptionRadius=6)
    {
        if(distance<0 || distance>disruptionRadius) return 0f;
        if(distance<=epicenterRadius) return 1f;
        if(distance<=severeRadius) return .6f;
        return .25f;
    }

    public static float ApplyAsteroidMitigation(float damage, bool prepared, float reduction)
        => Mathf.Max(0f,damage)*(prepared?1f-Mathf.Clamp01(reduction):1f);

    private void RecordAttributedLoss(Civilization victim, CrisisAttributedLoss.LossKind kind, int amount)
    {
        if(ActiveContext==null || victim==null || amount<=0) return;
        ActiveContext.attributedLosses.Add(new CrisisAttributedLoss { victimCivilizationIndex=GetCivIndex(victim),kind=kind,amount=amount,turn=CurrentTurn });
    }

    private bool IsEligiblePoliticalStructure(CrisisData crisis, Civilization civ)
    {
        if (civ == null) return false;
        if (crisis.mechanic == CrisisData.CrisisMechanic.PoliticalCoup) return CrisisEligibility.IsConventionalCoup(civ.currentGovernment);
        if (crisis.mechanic == CrisisData.CrisisMechanic.ConstitutionalConflict) return CrisisEligibility.IsConstitutional(civ.currentGovernment);
        if (crisis.mechanic == CrisisData.CrisisMechanic.PopularRevolution || crisis.mechanic == CrisisData.CrisisMechanic.TerroristCells)
            return civ.currentGovernment == null || (civ.currentGovernment.archetypes & GovernmentArchetypeFlags.CollectiveMind) == 0;
        if (crisis.mechanic == CrisisData.CrisisMechanic.RobotDefection)
            return civ.combatUnits != null && civ.combatUnits.Count(u=>u?.data != null && (u.data.unitType==CombatCategory.Robot || u.data.unitType==CombatCategory.Cyborg))>=2;
        return true;
    }

    private CrisisRiskEvaluator.Inputs BuildRiskInputs(Civilization civ)
    {
        var cities = civ.cities?.Where(c => c != null).ToList() ?? new List<City>();
        float Avg(Func<City,float> f, float fallback=50f) => cities.Count > 0 ? cities.Average(f) : fallback;
        float grievance = Mathf.Max(0f, Avg(c => c.cachedNonStateReligionUnhappiness, 0f));
        return new CrisisRiskEvaluator.Inputs {
            averageOrder=Avg(c=>c.orderRating), averageHappiness=Avg(c=>c.moraleRating), loyalty=Avg(c=>c.loyalty),
            unrest=civ.unrestModifier, publicApproval=civ.electionState?.publicApproval ?? 50f,
            legitimacy=civ.electionState?.governmentLegitimacy ?? 50f, grievanceSeverity=grievance,
            robotUnits=civ.combatUnits?.Count(u=>u?.data != null && (u.data.unitType==CombatCategory.Robot || u.data.unitType==CombatCategory.Cyborg)) ?? 0,
            cyberDefense=civ.cyberDefenseModifier, treasury=civ.gold, foodReserve=civ.food
        };
    }

    private void AddParticipantSnapshot(CrisisRuntimeContext context, Civilization civ)
    {
        int index=GetCivIndex(civ); if (index < 0 || context.targetCivilizationIndices.Contains(index)) return;
        context.targetCivilizationIndices.Add(index);
        var cities=civ.cities?.Where(c=>c!=null).ToList() ?? new List<City>();
        context.baselines.Add(new CrisisBaselineSnapshot {
            civilizationIndex=index, population=Mathf.RoundToInt(CountPeople(civ)/(float)PeoplePerCityLevel), cityCount=cities.Count,
            people=CountPeople(civ), bandCount=civ.bands?.Count(b=>b!=null) ?? 0, bandPopulation=civ.bands?.Where(b=>b!=null).Sum(b=>b.Population) ?? 0,
            buildingCount=cities.Sum(c=>c.builtBuildings?.Count ?? 0),
            improvementCount=CountOwnedImprovements(civ, false), farms=CountOwnedImprovements(civ, true),
            militaryUnits=civ.combatUnits?.Count ?? 0,
            robotUnits=civ.combatUnits?.Count(u=>u?.data != null && (u.data.unitType==CombatCategory.Robot || u.data.unitType==CombatCategory.Cyborg)) ?? 0,
            gold=civ.gold, food=civ.food, goldIncome=civ.cachedGoldPerTurn,
            startingTradeRoutes=CountTradeRoutes(civ), tradeIncome=GetTradeIncome(civ),
            averageOrder=cities.Count>0?cities.Average(c=>(float)c.orderRating):0f,
            averageHappiness=cities.Count>0?cities.Average(c=>(float)c.moraleRating):0f
        });
        var demands=(civ.nobleFactions ?? new List<FactionBloc>())
            .Where(f=>f != null && f.ActiveDemands != null)
            .SelectMany(f=>f.ActiveDemands.Where(d=>d != null && !string.IsNullOrWhiteSpace(d.description))
                .Select(d=>new { faction=f.FactionName, demand=d.description.Trim() }))
            .GroupBy(d=>$"{d.faction}\n{d.demand}").Select(g=>g.First()).ToList();
        var principal=demands.FirstOrDefault();
        context.narrativeSnapshots.Add(new CrisisNarrativeSnapshot {
            civilizationIndex=index,
            factionName=principal?.faction ?? "the concerned faction",
            demand=principal?.demand ?? "a settlement of its outstanding demand",
            factionDemandSummary=demands.Count > 0
                ? string.Join(" ",demands.Select(d=>$"{d.faction} demands: {d.demand}"))
                : "The factions have presented their demands.",
            primaryGrievance=principal?.demand ?? context.riskExplanation ?? "unresolved political grievances",
            distinctDemandCount=demands.Count
        });
        if (context.targetCityId < 0 && cities.Count > 0) SetTargetCity(context, cities[0]);
    }

    private static void SetTargetCity(CrisisRuntimeContext context, City city)
    {
        context.targetCityId = city != null ? city.gameObject.GetRuntimeId() : -1;
        context.hasTargetCityLocation = city != null;
        if (city == null) return;
        context.targetCityPlanetIndex = city.planetIndex;
        context.targetCityTileIndex = city.centerTileIndex;
    }

    private static void RestoreTargetCity(CrisisRuntimeContext context)
    {
        if (context == null) return;
        if (!context.hasTargetCityLocation)
        {
            if (context.targetCityId >= 0)
                Debug.LogWarning("[CrisisManager] A legacy target city has no saved location and cannot be restored.");
            context.targetCityId = -1;
            return;
        }
        var city = CivilizationManager.Instance?.GetAllCivs()
            ?.Where(c => c != null && c.cities != null)
            .SelectMany(c => c.cities)
            .FirstOrDefault(c => c != null && c.planetIndex == context.targetCityPlanetIndex &&
                c.centerTileIndex == context.targetCityTileIndex);
        if (city == null)
        {
            Debug.LogWarning($"[CrisisManager] Could not restore target city at planet {context.targetCityPlanetIndex}, tile {context.targetCityTileIndex}.");
            context.targetCityId = -1;
            return;
        }
        context.targetCityId = city.gameObject.GetRuntimeId();
    }

    private static int CountOwnedImprovements(Civilization civ, bool farmsOnly)
    {
        if (civ?.ownedTilesByPlanet == null) return 0;
        int count=0;
        foreach (var pair in civ.ownedTilesByPlanet) {
            var ts=TileSystem.GetForPlanet(pair.Key) ?? TileSystem.Instance;
            foreach (int tileIndex in pair.Value) {
                var improvement=ts?.GetTileData(tileIndex)?.improvement;
                if (improvement != null && (!farmsOnly || improvement.name.IndexOf("farm",StringComparison.OrdinalIgnoreCase)>=0)) count++;
            }
        }
        return count;
    }

    private static int CountTradeRoutes(Civilization civ) => civ == null || TradeNetworkManager.Instance == null
        ? 0 : TradeNetworkManager.Instance.GetRoutesForCivilization(civ).Count();
    private static float GetTradeIncome(Civilization civ) => civ == null ? 0f
        : civ.GetInterplanetaryTradeIncome() + (TradeNetworkManager.Instance == null ? 0f
            : TradeNetworkManager.Instance.GetRoutesForCivilization(civ).Where(r=>r!=null && !r.suspended).Sum(r=>r.yields?.goldPerTurn ?? 0));

    private bool IsMissionSelectionOpen()
    {
        if (activeCrisis == null) return false;
        bool activePhase = currentPhase == CrisisData.CrisisPhase.Active
            || currentPhase == CrisisData.CrisisPhase.Escalation
            || currentPhase == CrisisData.CrisisPhase.Climax;
        return activePhase && CurrentTurn == crisisActiveTurn;
    }

    private void TryAdvance(Civilization civ, int civIdx, MissionState state, MissionData.ObjectiveType type, int amount, object filter)
    {
        foreach (int idx in GetTrackedObjectives(state))
        {
            var objective = state.mission.objectives[idx];
            if (objective.type != type || !MatchesFilter(objective, filter)) continue;
            int before = state.objectiveProgress[idx];
            state.objectiveProgress[idx] += amount;
            LogCrisisDebug("TryAdvance", $"Progress updated for civ={DescribeCiv(civ)} objective={DescribeObjective(objective)} before={before} after={state.objectiveProgress[idx]} target={GetObjectiveTarget(state, idx)}");
            if (before != state.objectiveProgress[idx])
                OnMissionProgressChanged?.Invoke(civ, state.mission);
            CheckObjectiveCompletion(civ, civIdx, state, idx);
            if (!IsStillActive(civIdx, state)) return;
        }
    }

    /// <summary>Objectives that can progress right now. Returns a copy because completing one edits the state.</summary>
    private static List<int> GetTrackedObjectives(MissionState state)
    {
        var result = new List<int>();
        if (state?.mission?.objectives == null || state.objectiveCompleted == null) return result;
        if (state.mission.simultaneousObjectives)
        {
            for (int i = 0; i < state.mission.objectives.Count; i++)
                if (!state.objectiveCompleted[i]) result.Add(i);
        }
        else if (state.CurrentObjective != null && !state.objectiveCompleted[state.currentObjectiveIndex])
            result.Add(state.currentObjectiveIndex);
        return result;
    }

    private static bool IsTracking(MissionState state, MissionData.ObjectiveType type) =>
        GetTrackedObjectives(state).Any(i => state.mission.objectives[i].type == type);
    private bool IsStillActive(int civIdx, MissionState state) =>
        activeMissions.TryGetValue(civIdx, out var current) && current == state;

    private void PollTurnObjectives(Civilization civ, int civIdx, MissionState state, int round, bool allowTurnProgress = true)
    {
        foreach (int idx in GetTrackedObjectives(state))
        {
            PollObjective(civ, civIdx, state, idx, round, allowTurnProgress);
            if (!IsStillActive(civIdx, state)) return;
        }
    }

    private void PollObjective(Civilization civ, int civIdx, MissionState state, int idx, int round, bool allowTurnProgress)
    {
        var objective = state.mission.objectives[idx];
        int before = state.objectiveProgress[idx];
        int beforeConsecutive = state.consecutiveTurnProgress[idx];
        if (state.lastObjectivePollRounds == null || state.lastObjectivePollRounds.Length != state.mission.objectives.Count)
            state.lastObjectivePollRounds = Enumerable.Repeat(int.MinValue, state.mission.objectives.Count).ToArray();
        bool advance = allowTurnProgress && state.lastObjectivePollRounds[idx] != round;

        switch (objective.type)
        {
            case MissionData.ObjectiveType.SurviveTurns:
                state.objectiveProgress[idx] = round - state.startTurn;
                break;
            case MissionData.ObjectiveType.AccumulateGold:
                state.objectiveProgress[idx] = civ.gold;
                break;
            case MissionData.ObjectiveType.AccumulateFood:
                state.objectiveProgress[idx] = civ.food;
                break;
            case MissionData.ObjectiveType.AccumulateFaith:
                state.objectiveProgress[idx] = civ.faith;
                break;
            case MissionData.ObjectiveType.ReachPopulation:
                state.objectiveProgress[idx] = Mathf.RoundToInt(CountPeople(civ) / (float)PeoplePerCityLevel);
                break;
            case MissionData.ObjectiveType.OwnTiles:
                int tiles = 0;
                if (civ.ownedTilesByPlanet != null)
                    foreach (var set in civ.ownedTilesByPlanet.Values)
                        tiles += set.Count;
                state.objectiveProgress[idx] = tiles;
                break;
            case MissionData.ObjectiveType.FoundCity:
                state.objectiveProgress[idx] = civ.cities != null ? civ.cities.Count : 0;
                break;
            case MissionData.ObjectiveType.FoundPantheon:
                state.objectiveProgress[idx] = civ.foundedPantheons != null ? civ.foundedPantheons.Count : 0;
                break;
            case MissionData.ObjectiveType.MaintainNetGold:
                state.objectiveProgress[idx] = civ.cachedGoldPerTurn > 0 ? before + (advance ? 1 : 0) : 0;
                break;
            case MissionData.ObjectiveType.MaintainNetFood:
                state.objectiveProgress[idx] = civ.GetNetFoodPerTurn() >= 0 ? before + (advance ? 1 : 0) : 0;
                break;
            case MissionData.ObjectiveType.MaintainArmySize:
                state.objectiveProgress[idx] = civ.combatUnits?.Count ?? 0;
                break;
            case MissionData.ObjectiveType.MaintainTradeIncome:
            {
                var baseline=ActiveContext?.baselines?.FirstOrDefault(b=>b.civilizationIndex==civIdx);
                state.objectiveProgress[idx]=baseline!=null&&baseline.tradeIncome>0f?Mathf.FloorToInt(GetTradeIncome(civ)*100f/baseline.tradeIncome):100;
                break;
            }
            case MissionData.ObjectiveType.MaintainPercentOfBaseline:
            {
                var baseline=ActiveContext?.baselines?.FirstOrDefault(b=>b.civilizationIndex==civIdx);
                float initial=GetBaselineMetric(baseline,objective.baselineMetric), now=GetCurrentMetric(civ,objective.baselineMetric);
                state.objectiveProgress[idx]=initial>0f?Mathf.FloorToInt(now*100f/initial):100;
                break;
            }
            case MissionData.ObjectiveType.CurrentInfectedCities:
                state.objectiveProgress[idx]=civ.cities?.Count(c=>c!=null && activeCrisis?.crisisDisease!=null && c.HasDisease(activeCrisis.crisisDisease)) ?? 0;
                break;
            case MissionData.ObjectiveType.PreservePopulation:
            {
                var baseline=ActiveContext?.baselines?.FirstOrDefault(b=>b.civilizationIndex==civIdx);
                int people=BaselinePeople(baseline);
                state.objectiveProgress[idx]=people>0?Mathf.RoundToInt(CountPeople(civ)*100f/people):100;
                break;
            }
            default:
                if (TryMeasureBandObjective(civ, civIdx, objective, out int measured)) state.objectiveProgress[idx] = measured;
                break;
            case MissionData.ObjectiveType.PreserveCities:
                state.objectiveProgress[idx]=civ.cities?.Count ?? 0;
                break;
            case MissionData.ObjectiveType.PreserveInfrastructure:
            {
                // A successful interception leaves every snapshotted asset safe (100%). This is
                // the intentional no-impact success path: preparedness players are not punished
                // because another civilization completed the interceptor.
                int total=ActiveContext?.infrastructureStates?.Count ?? 0;
                int safe=ActiveContext?.infrastructureStates?.Count(r=>r.state!=ImprovementManager.CrisisImprovementState.Destroyed) ?? 0;
                state.objectiveProgress[idx]=total>0?Mathf.RoundToInt(safe*100f/total):100;
                break;
            }
            case MissionData.ObjectiveType.RaiseAverageHappiness:
                state.objectiveProgress[idx]=civ.cities!=null&&civ.cities.Count>0?Mathf.RoundToInt(civ.cities.Where(c=>c!=null).Average(c=>(float)c.moraleRating)):0;
                break;
            case MissionData.ObjectiveType.RaiseAverageOrder:
                state.objectiveProgress[idx]=civ.cities!=null&&civ.cities.Count>0?Mathf.RoundToInt(civ.cities.Where(c=>c!=null).Average(c=>(float)c.orderRating)):0;
                break;
        }

        int after = state.objectiveProgress[idx];
        if (before != after)
            LogCrisisDebug("PollTurnObjectives", $"civ={DescribeCiv(civ)} mission={DescribeMission(state.mission)} objective={DescribeObjective(objective)} progress {before}->{after} on round={round}");

        if (objective.requiredConsecutiveTurns > 0)
        {
            bool qualifies=MeetsComparison(state.objectiveProgress[idx],state.resolvedTargets[idx],objective.comparison);
            state.consecutiveTurnProgress[idx]=qualifies ? state.consecutiveTurnProgress[idx] + (advance ? 1 : 0) : 0;
        }
        if (before != after || beforeConsecutive != state.consecutiveTurnProgress[idx])
            OnMissionProgressChanged?.Invoke(civ, state.mission);
        if (advance) state.lastObjectivePollRounds[idx] = round;
        CheckObjectiveCompletion(civ, civIdx, state, idx);
    }

    private static float GetCurrentMetric(Civilization civ, MissionData.BaselineMetric metric)
    {
        switch(metric) {
            case MissionData.BaselineMetric.Cities: return civ?.cities?.Count ?? 0;
            case MissionData.BaselineMetric.Treasury: return civ?.gold ?? 0;
            case MissionData.BaselineMetric.FoodReserve: return civ?.food ?? 0;
            case MissionData.BaselineMetric.TradeIncome: return GetTradeIncome(civ);
            case MissionData.BaselineMetric.MilitaryUnits: return civ?.combatUnits?.Count ?? 0;
            case MissionData.BaselineMetric.RobotUnits: return civ?.combatUnits?.Count(u=>u?.data != null && (u.data.unitType==CombatCategory.Robot || u.data.unitType==CombatCategory.Cyborg)) ?? 0;
            case MissionData.BaselineMetric.Infrastructure: return (civ?.cities?.Sum(c=>c?.builtBuildings?.Count ?? 0) ?? 0)+CountOwnedImprovements(civ,false);
            default: return Mathf.RoundToInt(CountPeople(civ) / (float)PeoplePerCityLevel);
        }
    }

    private static bool MeetsComparison(int progress, int target, MissionData.ObjectiveComparison comparison)
        => comparison == MissionData.ObjectiveComparison.AtMost ? progress <= target : progress >= target;

    private void CheckObjectiveCompletion(Civilization civ, int civIdx, MissionState state, int idx, bool atCrisisEnd=false)
    {
        if (idx < 0 || idx >= state.mission.objectives.Count) return;

        var objective = state.mission.objectives[idx];
        int resolvedTarget=state.resolvedTargets != null && idx < state.resolvedTargets.Length ? state.resolvedTargets[idx] : objective.targetValue;
        LogCrisisDebug("CheckObjectiveCompletion", $"Checking civ={DescribeCiv(civ)} mission={DescribeMission(state.mission)} objectiveIndex={idx} progress={state.objectiveProgress[idx]} target={resolvedTarget} completed={state.objectiveCompleted[idx]}");
        bool met=MeetsComparison(state.objectiveProgress[idx],resolvedTarget,objective.comparison);
        if (objective.requiredConsecutiveTurns > 0) met=state.consecutiveTurnProgress[idx] >= objective.requiredConsecutiveTurns;
        if (objective.completionTiming == MissionData.ObjectiveCompletionTiming.CrisisEnd && !atCrisisEnd) met=false;
        if (met && !state.objectiveCompleted[idx])
        {
            state.objectiveCompleted[idx] = true;
            Debug.Log($"[CrisisManager] {civ.civData?.civName} completed objective {idx}: {objective.objectiveName}");
            OnObjectiveCompleted?.Invoke(civ, state.mission, idx);
            ValidateAllActiveConstraints(civ, civIdx, state);
            if (!activeMissions.ContainsKey(civIdx)) return;

            int next = Array.FindIndex(state.objectiveCompleted, done => !done);
            if (next >= 0)
            {
                state.currentObjectiveIndex = next;
                LogCrisisDebug("CheckObjectiveCompletion", $"Next objective index={next} for civ={DescribeCiv(civ)} mission={DescribeMission(state.mission)}");
                return;
            }

            LogCrisisDebug("CheckObjectiveCompletion", $"All objectives complete for civ={DescribeCiv(civ)} mission={DescribeMission(state.mission)}");
            CompleteMission(civ, civIdx, state);
        }
    }

    private void CompleteMission(Civilization civ, int civIdx, MissionState state)
    {
        LogCrisisDebug("CompleteMission", $"Completing mission for civ={DescribeCiv(civ)} mission={DescribeMission(state.mission)} completedObjectives={state.CompletedObjectiveCount}/{state.mission.objectives.Count}");
        Debug.Log($"[CrisisManager] {civ.civData?.civName} completed mission '{state.mission.missionName}' ({state.CompletedObjectiveCount}/{state.mission.objectives.Count} objectives)");

        if (!string.IsNullOrEmpty(state.mission.victoryFlavorText))
            Debug.Log($"[CrisisManager] Victory flavor: {state.mission.victoryFlavorText}");

        var tiers = state.mission.rewardTiers;
        if (tiers != null)
        {
            var sorted = tiers.OrderByDescending(t => t.requiredObjectivesCompleted);
            foreach (var tier in sorted)
            {
                if (state.CompletedObjectiveCount >= tier.requiredObjectivesCompleted && tier.rewardLegacy != null)
                {
                    var reward=ResolveRepeatableLegacyReward(civ,tier.rewardLegacy);
                    if (reward != null && LegacyManager.Instance != null)
                        LegacyManager.Instance.AwardLegacy(civ,reward);
                    else if (reward == null)
                        GrantRepeatCompletionReward(civ,activeCrisis?.repeatCompletionReward);
                    Debug.Log($"[CrisisManager] Completed reward tier '{tier.tierName}' for {civ.civData?.civName}");
                    break;
                }
            }
        }

        ElectionManager.AddTemporaryOpinionModifier(civ, $"Crisis victory: {state.mission.missionName}", 5f, 10);
        activeMissions.Remove(civIdx);
        LogCrisisDebug("CompleteMission", $"Mission removed from active mission map for civIdx={civIdx}");
        OnMissionCompleted?.Invoke(civ, state.mission, state);
        OnMissionProgressChanged?.Invoke(civ, state.mission);
        if (activeCrisis?.crisisName=="War of Independence" && ActiveContext?.overlordIndex==civIdx)
        {
            LastWarOfIndependenceOverlordSuccess=true;
            SetPhase(CrisisData.CrisisPhase.Resolution);
            EndCrisis();
        }
    }

    private LegacyData ResolveRepeatableLegacyReward(Civilization civ, LegacyData preferred)
    {
        if (civ == null || preferred == null) return null;
        if (!civ.earnedLegacies.Contains(preferred)) return preferred;
        if (activeCrisis?.repeatMode != CrisisData.CrisisRepeatMode.Repeatable) return null;
        return activeCrisis.crisisMissions?.SelectMany(m=>m?.rewardTiers ?? Array.Empty<MissionData.RewardTier>())
            .Select(t=>t.rewardLegacy).FirstOrDefault(l=>l!=null && !civ.earnedLegacies.Contains(l));
    }

    private static void GrantRepeatCompletionReward(Civilization civ, RepeatCompletionReward reward)
    {
        if (civ == null || reward == null) return;
        // Hard caps protect modded data from turning repeatable crises into a giant faucet.
        civ.gold+=Mathf.Clamp(reward.gold,0,100);
        civ.AddFood(Mathf.Clamp(reward.food,0,100));
        civ.policyPoints+=Mathf.Clamp(reward.policyPoints,0,10);
    }

    private bool MatchesFilter(MissionData.Objective objective, object filter)
    {
        if (filter == null) return true;
        if (filter is BaseUnit actor)
        {
            if (objective.useCrisisActorTagFilter
                && (actor.crisisActorTags & objective.targetCrisisActorTags) == 0) return false;
            if (actor is CombatUnit combatActor) return MatchesFilter(objective,combatActor.data);
            if (actor is WorkerUnit workerActor) return MatchesFilter(objective,workerActor.data);
            return !objective.useCrisisActorTagFilter;
        }
        if (filter is CombatUnitData unitData)
        {
            if (objective.specificUnit != null) return unitData == objective.specificUnit;
            if (objective.specificUnits != null && objective.specificUnits.Length > 0)
                return Array.Exists(objective.specificUnits, unit => unit == unitData);
            if (objective.specificCategories != null && objective.specificCategories.Length > 0)
                return Array.Exists(objective.specificCategories, category => category == unitData.unitType);
            return true;
        }
        if (filter is WorkerUnitData workerData)
        {
            if (objective.specificWorkerUnits != null && objective.specificWorkerUnits.Length > 0)
                return Array.Exists(objective.specificWorkerUnits, worker => worker == workerData);
            return true;
        }
        if (filter is BuildingData building)
        {
            if (objective.useBuildingCategoryFilter && !MatchesBuildingCategory(building,objective.buildingCategory)) return false;
            if (objective.specificBuilding != null) return building == objective.specificBuilding;
            if (objective.specificBuildings != null && objective.specificBuildings.Length > 0)
                return Array.Exists(objective.specificBuildings, b => b == building);
            return true;
        }
        if (objective.specificTech != null && filter is TechData tech) return tech == objective.specificTech;
        if (objective.specificCulture != null && filter is CultureData culture) return culture == objective.specificCulture;
        if (filter is CrisisProjectData project) return objective.specificProject == null || objective.specificProject == project;
        if (filter is ImprovementData improvement)
        {
            if (objective.specificImprovement != null) return improvement == objective.specificImprovement;
            if (objective.specificImprovements != null && objective.specificImprovements.Length > 0)
                return Array.Exists(objective.specificImprovements, i => i == improvement);
            return true;
        }
        if (filter is BandStructureData bandStructure)
            return objective.specificBandStructure == null || objective.specificBandStructure == bandStructure;
        return true;
    }

    private static bool MatchesBuildingCategory(BuildingData b, BuildingCategory category)
    {
        if (b==null) return false;
        switch(category) {
            case BuildingCategory.Food:return b.isFoodBuilding; case BuildingCategory.Production:return b.isProductionBuilding;
            case BuildingCategory.Gold:return b.isGoldBuilding; case BuildingCategory.Science:return b.isScienceBuilding;
            case BuildingCategory.Culture:return b.isCultureBuilding; case BuildingCategory.Faith:return b.isFaithBuilding;
            case BuildingCategory.Health:return b.isHealthBuilding; case BuildingCategory.Defense:return b.isDefenseBuilding;
            case BuildingCategory.Energy:return b.isEnergyBuilding; case BuildingCategory.Harbor:return b.providesHarbor;
            case BuildingCategory.Airport:return b.providesAirport; case BuildingCategory.Spaceport:return b.providesSpaceport;
            case BuildingCategory.PerimeterWall:return b.isPerimeterWall; default:return false;
        }
    }

    private void FailMission(Civilization civ, int civIdx, MissionState state, string reason)
    {
        if (civ == null || state?.mission == null) return;
        LogCrisisDebug("FailMission", $"Failing mission civ={DescribeCiv(civ)} mission={DescribeMission(state.mission)} reason={reason}");
        Debug.Log($"[CrisisManager] {civ.civData?.civName} failed mission '{state.mission.missionName}': {reason}");
        if (!string.IsNullOrEmpty(state.mission.failureFlavorText))
            Debug.Log($"[CrisisManager] Failure flavor: {state.mission.failureFlavorText}");
        ElectionManager.AddTemporaryOpinionModifier(civ, $"Crisis failure: {state.mission.missionName}", -8f, 10);
        activeMissions.Remove(civIdx);
        OnMissionFailed?.Invoke(civ, state.mission, reason);
        LogCrisisDebug("FailMission", $"Mission removed from active mission map for civIdx={civIdx}");
    }

    private bool IsConstraintActive(MissionState state, MissionData.MissionConstraint constraint)
    {
        if (state == null || constraint == null) return false;
        if (constraint.activatesAfterObjectiveIndex < 0) return true;
        if (state.objectiveCompleted == null) return false;
        int idx = constraint.activatesAfterObjectiveIndex;
        return idx >= 0 && idx < state.objectiveCompleted.Length && state.objectiveCompleted[idx];
    }

    private void ValidateAllActiveConstraints(Civilization civ, int civIdx, MissionState state)
    {
        if (civ == null || state?.mission?.constraints == null) return;
        foreach (var constraint in state.mission.constraints)
        {
            if (constraint == null || !IsConstraintActive(state, constraint)) continue;
            switch (constraint.type)
            {
                case MissionData.ConstraintType.MaintainImprovementCount:
                {
                    int count = CountMatchingImprovements(civ, constraint);
                    if (!MatchesCountConstraint(constraint, count))
                    {
                        string reason = ResolveFailureText(state.mission, constraint.failureFlavorText, $"Improvement count constraint broken ({count})");
                        FailMission(civ, civIdx, state, reason);
                        return;
                    }
                    break;
                }
                case MissionData.ConstraintType.MaintainBuildingCount:
                {
                    int count = CountMatchingBuildings(civ, constraint);
                    if (!MatchesCountConstraint(constraint, count))
                    {
                        string reason = ResolveFailureText(state.mission, constraint.failureFlavorText, $"Building count constraint broken ({count})");
                        FailMission(civ, civIdx, state, reason);
                        return;
                    }
                    break;
                }
                case MissionData.ConstraintType.MinimumBandPopulation:
                case MissionData.ConstraintType.MinimumBandCount:
                {
                    int count = constraint.type == MissionData.ConstraintType.MinimumBandCount
                        ? civ.bands?.Count(b => b != null) ?? 0
                        : civ.bands?.Where(b => b != null).Sum(b => b.Population) ?? 0;
                    if (count < constraint.targetValue)
                    {
                        FailMission(civ, civIdx, state, ResolveFailureText(state.mission, constraint.failureFlavorText, $"Band constraint broken ({count}/{constraint.targetValue})"));
                        return;
                    }
                    break;
                }
                case MissionData.ConstraintType.NoBandLosses:
                case MissionData.ConstraintType.NoBandDestruction:
                case MissionData.ConstraintType.NoBandCapture:
                case MissionData.ConstraintType.NoStarvation:
                case MissionData.ConstraintType.NoCityLosses:
                case MissionData.ConstraintType.NoCrisisInfrastructureLosses:
                case MissionData.ConstraintType.NoPopulationLossFromCrisis:
                case MissionData.ConstraintType.MaximumPopulationLossPercent:
                case MissionData.ConstraintType.MaximumCrisisDamage:
                case MissionData.ConstraintType.NoCrisisUnitLosses:
                {
                    if (HasViolatedAttributedConstraint(civIdx,constraint))
                    {
                        FailMission(civ,civIdx,state,ResolveFailureText(state.mission,constraint.failureFlavorText,"Crisis-attributed loss constraint broken"));
                        return;
                    }
                    break;
                }
            }
        }
    }

    private bool HasViolatedAttributedConstraint(int civIndex, MissionData.MissionConstraint constraint)
    {
        var losses=ActiveContext?.attributedLosses?.Where(l=>l.victimCivilizationIndex==civIndex) ?? Enumerable.Empty<CrisisAttributedLoss>();
        switch(constraint.type)
        {
            case MissionData.ConstraintType.NoCityLosses: return losses.Any(l=>l.kind==CrisisAttributedLoss.LossKind.City);
            case MissionData.ConstraintType.NoCrisisInfrastructureLosses: return losses.Any(l=>l.kind==CrisisAttributedLoss.LossKind.City||l.kind==CrisisAttributedLoss.LossKind.Building||l.kind==CrisisAttributedLoss.LossKind.Improvement);
            case MissionData.ConstraintType.NoPopulationLossFromCrisis: return losses.Any(l=>l.kind==CrisisAttributedLoss.LossKind.Population);
            case MissionData.ConstraintType.NoCrisisUnitLosses: return losses.Any(l=>l.kind==CrisisAttributedLoss.LossKind.Unit||l.kind==CrisisAttributedLoss.LossKind.Worker);
            case MissionData.ConstraintType.NoBandLosses: return losses.Any(l=>l.kind==CrisisAttributedLoss.LossKind.BandDestroyed||l.kind==CrisisAttributedLoss.LossKind.BandCaptured);
            case MissionData.ConstraintType.NoBandDestruction: return losses.Any(l=>l.kind==CrisisAttributedLoss.LossKind.BandDestroyed);
            case MissionData.ConstraintType.NoBandCapture: return losses.Any(l=>l.kind==CrisisAttributedLoss.LossKind.BandCaptured);
            case MissionData.ConstraintType.NoStarvation: return losses.Any(l=>l.kind==CrisisAttributedLoss.LossKind.Starvation);
            case MissionData.ConstraintType.MaximumCrisisDamage: return losses.Sum(l=>l.amount)>constraint.targetValue;
            case MissionData.ConstraintType.MaximumPopulationLossPercent:
                var baseline=ActiveContext?.baselines?.FirstOrDefault(b=>b.civilizationIndex==civIndex);
                int people=BaselinePeople(baseline);
                return people>0 && losses.Where(l=>l.kind==CrisisAttributedLoss.LossKind.Population).Sum(l=>l.amount)*100f/people>constraint.targetValue;
            default:return false;
        }
    }

    private bool MatchesConstraintUnitFilter(MissionData.MissionConstraint constraint, BaseUnit lostUnit)
    {
        if (constraint == null || lostUnit == null) return false;

        bool hasAnyFilter = (constraint.specificUnit != null)
            || (constraint.specificUnits != null && constraint.specificUnits.Length > 0)
            || (constraint.specificWorkerUnits != null && constraint.specificWorkerUnits.Length > 0)
            || (constraint.specificCategories != null && constraint.specificCategories.Length > 0);

        if (!hasAnyFilter) return true;

        if (lostUnit is CombatUnit combatUnit)
        {
            var unitData = combatUnit.data;
            if (unitData == null) return false;
            if (constraint.specificUnit != null) return unitData == constraint.specificUnit;
            if (constraint.specificUnits != null && constraint.specificUnits.Length > 0)
                return Array.Exists(constraint.specificUnits, unit => unit == unitData);
            if (constraint.specificCategories != null && constraint.specificCategories.Length > 0)
                return Array.Exists(constraint.specificCategories, category => category == unitData.unitType);
            return false;
        }

        if (lostUnit is WorkerUnit workerUnit)
        {
            return constraint.specificWorkerUnits != null
                && constraint.specificWorkerUnits.Length > 0
                && Array.Exists(constraint.specificWorkerUnits, worker => worker == workerUnit.data);
        }

        return false;
    }

    private string ResolveFailureText(MissionData mission, string constraintText, string fallback)
    {
        if (!string.IsNullOrEmpty(constraintText)) return constraintText;
        if (mission != null && !string.IsNullOrEmpty(mission.failureFlavorText)) return mission.failureFlavorText;
        return fallback;
    }

    private bool MatchesCountConstraint(MissionData.MissionConstraint constraint, int count)
    {
        switch (constraint.comparison)
        {
            case MissionData.CountComparison.AtLeast: return count >= constraint.targetValue;
            case MissionData.CountComparison.AtMost: return count <= constraint.targetValue;
            default: return count == constraint.targetValue;
        }
    }

    private int CountMatchingImprovements(Civilization civ, MissionData.MissionConstraint constraint)
    {
        int count = 0;
        if (civ?.ownedTilesByPlanet == null) return 0;

        foreach (var kvp in civ.ownedTilesByPlanet)
        {
            var tileSystem = TileSystem.GetForPlanet(kvp.Key) ?? TileSystem.Instance;
            if (tileSystem == null || kvp.Value == null) continue;
            foreach (int tileIndex in kvp.Value)
            {
                var tile = tileSystem.GetTileData(tileIndex);
                var improvement = tile?.improvement;
                if (improvement == null) continue;
                if (tile.improvementOwner != civ) continue;
                if (constraint.specificImprovement != null && improvement != constraint.specificImprovement) continue;
                if (constraint.specificImprovements != null && constraint.specificImprovements.Length > 0
                    && !Array.Exists(constraint.specificImprovements, item => item == improvement)) continue;
                count++;
            }
        }

        return count;
    }

    private int CountMatchingBuildings(Civilization civ, MissionData.MissionConstraint constraint)
    {
        int count = 0;
        if (civ?.cities == null) return 0;
        foreach (var city in civ.cities)
        {
            if (city == null || city.builtBuildings == null) continue;
            foreach (var built in city.builtBuildings)
            {
                var building = built.data;
                if (building == null) continue;
                if (constraint.specificBuilding != null && building != constraint.specificBuilding) continue;
                if (constraint.specificBuildings != null && constraint.specificBuildings.Length > 0
                    && !Array.Exists(constraint.specificBuildings, item => item == building)) continue;
                count++;
            }
        }
        return count;
    }

    private void SubscribeToAllCivs()
    {
        var allCivs = CivilizationManager.Instance?.GetAllCivs();
        if (allCivs == null) return;
        foreach (var civ in allCivs)
        {
            if (civ == null || subscribedCivs.ContainsKey(civ)) continue;
            var source = civ;
            Action<TechData> techHandler = tech => HandleTechResearched(source, tech);
            Action<CultureData> cultureHandler = culture => HandleCultureCompleted(source, culture);
            subscribedCivs[civ] = (techHandler, cultureHandler);
            civ.OnTechResearched += techHandler;
            civ.OnCultureCompleted += cultureHandler;
            civ.OnPolicyAdopted += HandlePolicyAdopted;
            civ.OnGovernmentChanged += HandleGovernmentChanged;
            civ.OnCityFounded += HandleCityFounded;
            civ.OnPantheonFounded += HandlePantheonFounded;
            civ.OnUnitTrained += HandleUnitTrained;
            if (civ.cities != null)
                foreach (var city in civ.cities)
                    if (city != null)
                    {
                        city.OnBuildingCompleted += HandleBuildingCompleted;
                        city.OnBuildingRemoved += HandleBuildingRemoved;
                    }
        }
    }

    private void UnsubscribeFromAllCivs()
    {
        foreach (var pair in subscribedCivs)
        {
            var civ = pair.Key;
            if (civ == null) continue;
            civ.OnTechResearched -= pair.Value.tech;
            civ.OnCultureCompleted -= pair.Value.culture;
            civ.OnPolicyAdopted -= HandlePolicyAdopted;
            civ.OnGovernmentChanged -= HandleGovernmentChanged;
            civ.OnCityFounded -= HandleCityFounded;
            civ.OnPantheonFounded -= HandlePantheonFounded;
            civ.OnUnitTrained -= HandleUnitTrained;
            if (civ.cities != null)
                foreach (var city in civ.cities)
                    if (city != null)
                    {
                        city.OnBuildingCompleted -= HandleBuildingCompleted;
                        city.OnBuildingRemoved -= HandleBuildingRemoved;
                    }
        }
        subscribedCivs.Clear();
    }
    /// <summary>
    /// Stable per-session key used for activeMissions/save-data lookups. Uses Civilization.MapActorSlot
    /// (assigned once, monotonic, never reused/reassigned even after a civ is eliminated) rather than
    /// CivilizationManager.GetCivIndex (mutable list position that shifts when civs are removed from the
    /// roster - would silently corrupt/misattribute another civ's crisis mission progress after any
    /// civilization is eliminated, since activeMissions/save data persist across many turns).
    /// </summary>
    private int GetCivIndex(Civilization civ)
    {
        return civ != null ? civ.MapActorSlot : -1;
    }

    private void TrySubscribeToTurnManager()
    {
        if (subscribedToTurnManager || TurnManager.Instance == null) return;
        TurnManager.Instance.OnRoundStarted += HandleRoundStarted;
        subscribedToTurnManager = true;
        LogCrisisDebug("TrySubscribeToTurnManager", "Successfully subscribed to TurnManager.OnRoundStarted.");
    }

    private void TrySubscribeToGameEvents()
    {
        if (subscribedToGameEvents || GameEventManager.Instance == null) return;
        GameEventManager.Instance.OnUnitKilled += HandleUnitKilled;
        GameEventManager.Instance.OnMissionUnitKilled += HandleUnitKilled;
        GameEventManager.Instance.OnUnitLost += HandleUnitLost;
        subscribedToGameEvents = true;
    }

    private void TrySubscribeToBandEvents()
    {
        if (subscribedToBandEvents) return;
        SubscribeToBandEvents();
        subscribedToBandEvents = true;
    }

    private void TrySubscribeToDiplomacy()
    {
        if (subscribedToDiplomacy || DiplomacyManager.Instance == null) return;
        DiplomacyManager.Instance.OnDiplomacyChanged += HandleDiplomacyChanged;
        subscribedToDiplomacy = true;
    }

    private void TrySubscribeToImprovementManager()
    {
        if (subscribedToImprovementManager || ImprovementManager.Instance == null) return;
        ImprovementManager.Instance.OnImprovementBuilt += HandleImprovementBuilt;
        ImprovementManager.Instance.OnImprovementRemoved += HandleImprovementRemoved;
        subscribedToImprovementManager = true;
    }

    private void TryUnsubscribeFromImprovementManager()
    {
        if (!subscribedToImprovementManager || ImprovementManager.Instance == null) return;
        ImprovementManager.Instance.OnImprovementBuilt -= HandleImprovementBuilt;
        ImprovementManager.Instance.OnImprovementRemoved -= HandleImprovementRemoved;
        subscribedToImprovementManager = false;
    }

    /// <summary>Reverse lookup for GetCivIndex - finds the civ whose stable MapActorSlot matches idx.</summary>
    private Civilization GetCivByIndex(int idx)
    {
        if (idx < 0 || CivilizationManager.Instance == null) return null;
        var all = CivilizationManager.Instance.GetAllCivs();
        if (all == null) return null;
        foreach (var civ in all)
            if (civ != null && civ.MapActorSlot == idx) return civ;
        return null;
    }

    // ═══════════════════════════════════════════════
    //  Utility
    // ═══════════════════════════════════════════════

    private void LogCrisisDebug(string step, string message)
    {
        if (!enableCrisisDebugLogging)
            return;

        Debug.Log($"[CrisisDebug][{step}] {message}");
    }

    private string DescribeCrisis(CrisisData crisis)
    {
        return crisis != null ? $"'{crisis.crisisName}'" : "<none>";
    }

    private string DescribeMission(MissionData mission)
    {
        return mission != null ? $"'{mission.missionName}'" : "<none>";
    }

    private string DescribeObjective(MissionData.Objective objective)
    {
        if (objective == null)
            return "<none>";

        string name = !string.IsNullOrWhiteSpace(objective.objectiveName) ? objective.objectiveName : objective.type.ToString();
        return $"'{name}'(type={objective.type}, target={objective.targetValue})";
    }

    private string DescribeCiv(Civilization civ)
    {
        if (civ == null)
            return "<null civ>";

        return !string.IsNullOrWhiteSpace(civ.civData?.civName) ? civ.civData.civName : civ.name;
    }

    private string DescribeFilter(object filter)
    {
        if (filter == null)
            return "<none>";

        if (filter is UnityEngine.Object unityObject)
            return $"{unityObject.GetType().Name}('{unityObject.name}')";

        return $"{filter.GetType().Name}({filter})";
    }

    private int CurrentTurn => GameManager.Instance != null ? GameManager.Instance.currentTurn : 0;
}
