using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

public sealed class BattleManager : MonoBehaviour, ISaveGameParticipant
{
    [Header("Tactical Environment")]
    [SerializeField] private BiomeVisualDatabase campaignBiomeVisuals;
    [SerializeField] private BattleBiomeVisualDatabase tacticalBiomeVisuals;
    [Serializable]
    private sealed class BattleSaveMarker
    {
        public int version = 5;
        public bool hasActiveBattle;
        public bool hasPreview;
        public bool hasResult;
        public int nextBattleId;
        public int interactionMode;
        public ActiveSessionSave active;
        public ResultSave result;
        public BattlePreviewSaveData preview;
    }

    [Serializable] private sealed class ActiveSessionSave
    {
        public int battleId, phase, activeSide, round, randomState, objectiveHeld;
        public int tacticalMode, selectedUnit, selectedCell, domainFilter;
        public bool attackerDeploymentConfirmed, defenderDeploymentConfirmed;
        public List<UnitSave> units = new();
        public List<string> actionLog = new();
        public List<BattleDetectionService.DetectionRecord> detection = new();
        public List<BattleCommandRecord> replay = new();
        public List<ReinforcementSave> reinforcements = new();
        public PlanSave aiPlan;
        public List<BattleFortificationSaveData> fortifications = new();
    }
    [Serializable] private sealed class UnitSave
    {
        public int id, runtimeId, side, health, cell, move, actions, reinforcementGroup, occupancyBand, depth, carrier, withdrawal, tacticalExit, killerRuntimeId, killerCivSlot;
        public int startingTile, startingLayer, startingSlot;
        public string formation;
        public bool moved, acted, defending, waiting, waited, reserve, retreated, dead, attacked, entered, embarked, countered, revealed, killerAttributed;
        public bool firstMelee, breakthrough, postMove, concealed, concealBroken, aimReady;
        public int sprintCooldown;
        public float commanderAttack, commanderDefense;
        public List<int> cargo = new(), ammo = new(), cooldowns = new();
        public List<int> retreatPath = new();
        public string retreatFailure;
        public List<StatusSave> statuses = new();
    }
    [Serializable] private sealed class StatusSave { public int type, rounds; public float magnitude; public bool ticksPerTurn, skipNextRoundEnd; public string source; }
    [Serializable] private sealed class ReinforcementSave
    { public int id, availableRound, distance, lastAttempt; public bool eligible; public string eligibility, delay, entryDelay; }
    [Serializable] private sealed class PlanSave
    { public int side, theater, posture, objective, focus, round; public List<int> activationOrder = new(); }
    [Serializable] private sealed class ResultSave
    {
        public int battleId, winningSide, resolution, finalRound;
        public bool autoResolved, campaignApplied, playerInvolved;
        public List<ResultUnitSave> units = new();
        public List<PlacementFailureSave> placementFailures = new();
        public List<CommanderOutcomeSave> commanders = new();
    }
    [Serializable] private sealed class ResultUnitSave
    { public int runtimeId, side, health, withdrawal, tacticalExit, xp, carrier, tile, slot, killerRuntimeId, killerCivSlot; public bool died, retreated, participated, embarked, killerAttributed; public List<int> retreatPath = new(); public string retreatFailure; }
    [Serializable] private sealed class PlacementFailureSave
    { public int runtimeId, side, originalTile, requestedTile; public bool deepSpace; public string reason; }
    [Serializable] private sealed class CommanderOutcomeSave
    { public string assignment, formation; public int role, kind, character, xp, before, after; public bool participated, destroyed, retreated; }

    public static BattleManager Instance { get; private set; }

    [Header("Config")]
    [SerializeField] private BattleRuleset ruleset;

    [Header("Auto Resolution")]
    [Tooltip("Milliseconds of auto-resolve simulation allowed per frame when a battle is resolved " +
             "through the coroutine path. 0 simulates the whole battle in one frame.")]
    [SerializeField, Min(0f)] private float autoResolveFrameBudgetMs = 6f;

    [Header("Diagnostics")]
    [Tooltip("Log tactical previews, final forecasts, and results in the Editor and development builds.")]
    [SerializeField] private bool logBattleDiagnostics = true;

    /// <summary>
    /// While true, an AI-only engagement requested through <see cref="RequestEngagement(CombatUnit, CombatUnit)"/>
    /// is simulated across frames instead of inside the call. Only set it around a call whose
    /// caller then waits on <see cref="IsResolutionInProgress"/> before doing anything else.
    /// </summary>
    public static bool DeferAiAutoResolve;

    /// <summary>True while a coroutine-driven auto-resolution is simulating or about to apply its result.</summary>
    public bool IsResolutionInProgress { get; private set; }

    /// <summary>Diagnostics for the benchmark report.</summary>
    public static long BudgetedAutoResolves, AutoResolveFrameYields;

    public BattleState ActiveBattleState { get; private set; }
    public BattleSession ActiveBattle => ActiveBattleState?.Session;
    public bool IsBattleActive => ActiveBattleState != null;
    /// <summary>Whether the player is looking at a battlefield rather than at the map.</summary>
    public bool ActiveBattleIsShown => IsBattleActive && TryGetComponent(out BattlePresenter presenter) && presenter.ShowsBattle;
    public EngagementPreview PendingPreview => pendingPreview;
    /// <summary>After this many rounds the defender holds.</summary>
    public int MaximumRounds => ruleset != null ? ruleset.maxRounds : 0;
    public BattleSide FirstSide => ruleset != null ? ruleset.firstActiveSide : BattleSide.Attacker;
    public BattleResult PendingResult => pendingResult;
    public BattleInputController TacticalInput => battleInput;
    public BiomeVisualDatabase CampaignBiomeVisuals=>campaignBiomeVisuals;
    public BattleBiomeVisualDatabase TacticalBiomeVisuals=>tacticalBiomeVisuals;
    public void FrameTacticalBattlefield(Bounds bounds) => battleCamera?.FocusBounds(bounds);
    public Camera TacticalCamera => battleCamera?.TacticalCamera;
    public BiomeVisualDatabase ResolveCampaignBiomeVisuals()
    {
        if(campaignBiomeVisuals!=null)return campaignBiomeVisuals;
        var chunks=FindAnyObjectByType<HexMapChunkManager>();
        return chunks!=null?chunks.BiomeVisuals:null;
    }

    public string SaveKey => "BattleManager";

    private BattleParticipantCollector participantCollector;
    private BattleMapBuilder mapBuilder;
    private BattleResultApplier resultApplier = new();
    private readonly PreBattleRetreatService preBattleRetreat = new();
    private EngagementPreview pendingPreview;
    private BattleResult pendingResult;
    private bool resolvingAiOnlyBattle;
    private int nextBattleId = 1;
    private readonly BattleCommitmentRegistry commitments = new();
    private BattleCameraController battleCamera;
    private BattleInputController battleInput;
    private BattleOverlayRenderer battleOverlays;
    private Coroutine observedAiRoutine;
    private const float MinimumBattleLoadingSeconds = 5f;
    private Coroutine manualBattleLoadingRoutine;
    private LoadingPanelController manualBattleLoadingPanel;

    public event Action<EngagementPreview> BattlePreviewOpened;
    public event Action BattlePreviewClosed;
    public event Action<BattleSession> BattleStarted;
    public event Action<BattleSession> BattleStateChanged;
    public event Action<BattleResult> BattleResolved;
    public event Action<BattlePresentationEvent> BattleActionPresented;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);

        if (ruleset == null)
            ruleset = ScriptableObject.CreateInstance<BattleRuleset>();
        if(tacticalBiomeVisuals==null)
            tacticalBiomeVisuals=Resources.Load<BattleBiomeVisualDatabase>("Battle Biome Visual Database");

        participantCollector = new BattleParticipantCollector(ruleset);
        mapBuilder = new BattleMapBuilder(ruleset);
        BattleHUD.GetOrCreate(this).Bind(this);
        BattlePreviewUI.GetOrCreate(this).Bind(this);
        var presenter = BattlePresenter.GetOrCreate(this);
        presenter.Bind(this);
        BattleResultUI.GetOrCreate(this).Bind(this);

        var presentationServices = new GameObject("Tactical Battle Presentation Services");
        presentationServices.transform.SetParent(transform, false);
        battleCamera = presentationServices.AddComponent<BattleCameraController>();
        battleInput = presentationServices.AddComponent<BattleInputController>();
        battleOverlays = presentationServices.AddComponent<BattleOverlayRenderer>();
        battleInput.Bind(this, battleCamera);
        presenter.CellClicked += battleInput.SelectCell;
        presenter.PresentationQueueDrained += battleInput.CompletePendingAttack;
        battleOverlays.Bind(this, presenter, battleInput);

        SaveGameRegistry.Register(this);
        GameInteractionStateService.GetOrCreate();
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;

        SaveGameRegistry.Unregister(this);
    }

    private void OnDisable()
    {
        if (manualBattleLoadingRoutine == null) return;
        StopCoroutine(manualBattleLoadingRoutine);
        FinishManualBattleLoading();
    }

    public EngagementPreview RequestEngagement(CombatUnit attacker, CombatUnit defender)
    {
        if (IsBattleActive || pendingPreview != null || pendingResult != null)
        {
            return new EngagementPreview
            {
                IsValid = false,
                RejectionReason = "battle already active",
                Attacker = attacker,
                Defender = defender,
                Mode = EngagementMode.Unsupported,
            };
        }

        if (CampaignArmyService.HasInitiatedBattleThisTurn(attacker))
            return new EngagementPreview { IsValid = false, RejectionReason = "army has already initiated a battle this turn", Attacker = attacker, Defender = defender };

        if (!participantCollector.TryBuildPreview(attacker, defender, out var preview))
            return preview;

        preview.ApproachDirectionXZ = ResolveApproachDirection(preview);
        preview.Map = mapBuilder.Build(preview);
        if (preview.Map == null)
        {
            preview.IsValid = false;
            preview.RejectionReason = "map generation failed";
            return preview;
        }

        preview.Objective = BattleObjectiveBuilder.BuildObjective(preview.Map);
        ConfigureSiege(preview);
        BattleDeploymentBuilder.BuildDeploymentZones(preview.Map, preview, ruleset.deploymentDepthCells);
        AssignReinforcementEntries(preview);

        int deployA = Mathf.Min(ruleset.maxInitialUnitsPerSide, preview.AttackerUnits.Count);
        int deployD = Mathf.Min(ruleset.maxInitialUnitsPerSide, preview.DefenderUnits.Count);
        if (!BattleMapValidator.Validate(preview.Map, deployA, deployD, out string reason))
        {
            preview.IsValid = false;
            preview.RejectionReason = reason;
            return preview;
        }

        pendingPreview = preview;
        LogPreviewDiagnostics(preview);

        // Battles with no human participant are campaign simulation. Resolve
        // them here so every attack entry point gets identical behaviour and
        // no preview, deployment screen, or Continue prompt can block the AI.
        if (!IsPlayerInvolved(preview))
        {
            ResolveBackgroundEngagement(preview);
            return preview;
        }

        GameInteractionStateService.GetOrCreate().SetMode(GameInteractionMode.BattlePreview);
        BattlePreviewOpened?.Invoke(preview);
        RaiseBattlePreviewOpened(preview);
        return preview;
    }

    public EngagementPreview RequestEngagement(CampaignBattleParty attacker, CampaignBattleParty defender)
    {
        if (IsBattleActive || pendingPreview != null || pendingResult != null)
            return new EngagementPreview { IsValid = false, RejectionReason = "battle already active", AttackerParty = attacker, DefenderParty = defender };
        if (attacker?.Kind == CampaignBattlePartyKind.Army && CampaignArmyService.HasInitiatedBattleThisTurn(attacker.ArmyRepresentative))
            return new EngagementPreview { IsValid = false, RejectionReason = "army has already initiated a battle this turn", AttackerParty = attacker, DefenderParty = defender };
        if (!participantCollector.TryBuildPreview(attacker, defender, out var preview)) return preview;
        preview.ApproachDirectionXZ = ResolveApproachDirection(preview);
        preview.Map = mapBuilder.Build(preview);
        if (preview.Map == null) { preview.IsValid = false; preview.RejectionReason = "map generation failed"; return preview; }
        preview.Objective = BattleObjectiveBuilder.BuildObjective(preview.Map);
        ConfigureSiege(preview);
        BattleDeploymentBuilder.BuildDeploymentZones(preview.Map, preview, ruleset.deploymentDepthCells);
        AssignReinforcementEntries(preview);
        int deployA = Mathf.Min(ruleset.maxInitialUnitsPerSide, preview.AttackerUnits.Count);
        int deployD = Mathf.Min(ruleset.maxInitialUnitsPerSide, preview.DefenderUnits.Count);
        if (!BattleMapValidator.Validate(preview.Map, deployA, deployD, out string reason))
        { preview.IsValid = false; preview.RejectionReason = reason; return preview; }
        pendingPreview = preview;
        LogPreviewDiagnostics(preview);
        if (!IsPlayerInvolved(preview)) ResolveBackgroundEngagement(preview);
        else
        {
            GameInteractionStateService.GetOrCreate().SetMode(GameInteractionMode.BattlePreview);
            BattlePreviewOpened?.Invoke(preview);
            RaiseBattlePreviewOpened(preview);
        }
        return preview;
    }

    private void ResolveBackgroundEngagement(EngagementPreview preview)
    {
        preview.AllowsManualBattle = false;
        preview.AllowsRetreat = false;
        preview.AllowsCancel = false;
        resolvingAiOnlyBattle = true;
        try
        {
            if (!DeferAiAutoResolve || !BeginAutoResolve(preview))
                AutoResolve(preview);
        }
        finally
        {
            resolvingAiOnlyBattle = false;
        }
    }

    public void BeginManualBattle(EngagementPreview preview)
        => TryBeginManualBattle(preview);

    private bool TryBeginManualBattle(EngagementPreview preview)
    {
        if (preview == null || !preview.IsValid || IsBattleActive || IsResolutionInProgress || pendingResult != null || !isActiveAndEnabled)
            return false;

        // A preview is a reservation for one engagement.  Do not allow a stale UI
        // (or another caller) to start a different engagement over that reservation.
        if (!ReferenceEquals(preview, pendingPreview))
            return false;

        var loading = LoadingPanelController.Instance;
        if (loading != null && loading.IsUiBlocked) return false;
        if (loading == null || !loading.TryShowTransitionLoading("Preparing battlefield..."))
        {
            // Never open a manual battle without the loading screen; keep the preview open instead.
            Debug.LogWarning("[BattleManager] Startup loading panel is unavailable; manual battle not started.", this);
            UIManager.Instance?.ShowNotification("Battle could not start: loading screen unavailable.");
            return false;
        }

        IsResolutionInProgress = true;
        manualBattleLoadingPanel = loading;
        manualBattleLoadingRoutine = StartCoroutine(LoadManualBattle(preview, loading));
        return true;
    }

    private IEnumerator LoadManualBattle(EngagementPreview preview, LoadingPanelController loading)
    {
        // Let the overlay render before synchronous battlefield construction.
        yield return null;
        double started = Time.realtimeSinceStartupAsDouble;
        try
        {
            loading.SetProgress(.1f);
            if (!PrepareManualBattle(preview)) yield break;
            loading.SetStatus("Ready for deployment");
            double elapsed = Time.realtimeSinceStartupAsDouble - started;
            while (elapsed < MinimumBattleLoadingSeconds)
            {
                loading.SetProgress(Mathf.Lerp(.7f, .99f, (float)(elapsed / MinimumBattleLoadingSeconds)));
                yield return null;
                elapsed = Time.realtimeSinceStartupAsDouble - started;
            }
            loading.SetProgress(1f);
            yield return null;
        }
        finally
        {
            FinishManualBattleLoading();
        }
        ActivateManualBattleInput();
    }

    private void FinishManualBattleLoading()
    {
        manualBattleLoadingRoutine = null;
        IsResolutionInProgress = false;
        var loading = manualBattleLoadingPanel;
        manualBattleLoadingPanel = null;
        if (loading != null) loading.HideTransitionLoading();
    }

    private bool PrepareManualBattle(EngagementPreview preview)
    {
        var state = BuildBattleState(preview);
        if (state == null)
        {
            Debug.LogWarning("[BattleManager] Could not prepare the selected battle.", this);
            return false;
        }
        ActiveBattleState = state;
        pendingPreview = preview;
        MarkInitiatingArmy(preview);

        if (!IsHumanControlledSide(BattleSide.Attacker))
            state.Session.SetDeploymentConfirmed(BattleSide.Attacker, true);
        if (!IsHumanControlledSide(BattleSide.Defender))
            state.Session.SetDeploymentConfirmed(BattleSide.Defender, true);
        state.Session.SetDeploymentSide(IsHumanControlledSide(BattleSide.Attacker)
            ? BattleSide.Attacker : BattleSide.Defender);

        GameInteractionStateService.GetOrCreate().SetMode(GameInteractionMode.BattleDeployment);
        BattlePreviewClosed?.Invoke();
        RaiseBattlePreviewClosed();

        MusicManager.Instance?.PlayWarPlaylist(GetPlayerParticipant(preview));

        BattleStarted?.Invoke(ActiveBattle);
        RaiseBattleStarted(ActiveBattle);

        state.TurnController.BeginBattle(state.Session);
        NotifyBattleStateChanged();
        return true;
    }

    private void ActivateManualBattleInput()
    {
        battleInput?.SetActive(true);
        battleInput?.SetMode(BattleInteractionMode.Deployment);
    }

    public bool BeginPendingManualBattle() => TryBeginManualBattle(pendingPreview);

    public bool AutoResolvePendingPreview(out BattleResult result)
    {
        result = null;
        if (pendingPreview == null || !pendingPreview.IsValid || IsBattleActive || IsResolutionInProgress)
            return false;

        result = AutoResolve(pendingPreview);
        return result.ResolutionType != BattleResolutionType.Invalid;
    }

    /// <summary>
    /// Auto-resolves the pending preview across frames. The outcome is applied exactly once,
    /// when the simulation finishes; until then the engagement stays reserved.
    /// </summary>
    public bool BeginAutoResolvePendingPreview()
    {
        if (pendingPreview == null || !pendingPreview.IsValid || IsBattleActive || IsResolutionInProgress)
            return false;
        return BeginAutoResolve(pendingPreview);
    }

    /// <summary>
    /// Starts a coroutine-driven auto-resolution of <paramref name="preview"/>. The simulation is
    /// the same step sequence as <see cref="AutoResolve"/> with the same seed, so the result is
    /// identical; only the frame it completes on differs.
    /// </summary>
    public bool BeginAutoResolve(EngagementPreview preview, Action<BattleResult> completed = null)
    {
        if (preview == null || !preview.IsValid || IsBattleActive || IsResolutionInProgress || pendingResult != null
            || !ReferenceEquals(preview, pendingPreview) || !isActiveAndEnabled)
            return false;

        var state = BuildBattleState(preview);
        if (state == null) return false;

        MarkInitiatingArmy(preview);
        IsResolutionInProgress = true;
        BudgetedAutoResolves++;
        StartCoroutine(AutoResolveRoutine(state, resolvingAiOnlyBattle, completed));
        return true;
    }

    private IEnumerator AutoResolveRoutine(BattleState state, bool aiOnly, Action<BattleResult> completed)
    {
        BattleResult result = null;
        bool failed = false;
        using (var steps = SimulateBattleSteps(state, true, true, value => result = value))
        {
            double budgetTicks = autoResolveFrameBudgetMs * (System.Diagnostics.Stopwatch.Frequency / 1000.0);
            bool running = true;
            while (running)
            {
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                // The battle is only "active" while its steps execute, so nothing that runs
                // between frames mistakes a background simulation for a manual battle.
                ActiveBattleState = state;
                try
                {
                    while (true)
                    {
                        if (!steps.MoveNext()) { running = false; break; }
                        if (autoResolveFrameBudgetMs > 0f && System.Diagnostics.Stopwatch.GetTimestamp() - start >= budgetTicks) break;
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                    failed = true;
                    running = false;
                }
                finally
                {
                    ActiveBattleState = null;
                }

                if (!running) break;
                AutoResolveFrameYields++;
                yield return null;
            }
        }

        if (failed || result == null)
            result = BuildResult(state.Session, BattleSide.Defender, true, BattleResolutionType.Invalid);

        // Apply the campaign outcome once, in a single frame, exactly as the synchronous path does.
        ActiveBattleState = state;
        bool previousAiOnly = resolvingAiOnlyBattle;
        resolvingAiOnlyBattle = aiOnly;
        try
        {
            FinishActiveBattle(result);
        }
        finally
        {
            resolvingAiOnlyBattle = previousAiOnly;
            ActiveBattleState = null;
            IsResolutionInProgress = false;
        }
        completed?.Invoke(result);
    }

    public bool RetreatPendingPreview(out string reason)
    {
        if (pendingPreview == null || !pendingPreview.AllowsRetreat || IsBattleActive || IsResolutionInProgress)
        {
            reason = "pre-battle retreat is unavailable";
            return false;
        }

        if (!preBattleRetreat.TryRetreat(pendingPreview, out reason))
            return false;

        CancelPreview();
        return true;
    }

    public bool TryAssignGovernorCommander(BattleSide side, int governorId, out string reason)
        => TryAssignGovernorCommander(side, governorId, CommandRole.OverallCommander, out reason);

    public bool TryAssignGovernorCommander(BattleSide side, int governorId, CommandRole role, out string reason)
    {
        reason = string.Empty;
        if (pendingPreview == null || IsBattleActive || IsResolutionInProgress)
        {
            reason = "commander assignment is unavailable";
            return false;
        }

        var snapshots = side == BattleSide.Attacker ? pendingPreview.AttackerUnits : pendingPreview.DefenderUnits;
        var owner = side == BattleSide.Attacker ? pendingPreview.Attacker?.owner : pendingPreview.Defender?.owner;
        if (snapshots.Count == 0 || owner == null || !owner.isPlayerControlled)
        {
            reason = "players may assign commanders only to their own formation";
            return false;
        }

        Governor governor = null;
        for (int i = 0; i < owner.governors.Count; i++)
            if (owner.governors[i] != null && owner.governors[i].Id == governorId)
            {
                governor = owner.governors[i];
                break;
            }
        if (governor == null)
        {
            reason = "governor not found";
            return false;
        }

        return MilitaryCommanderAssignmentService.GetOrCreate().TryAssignGovernor(owner, governor, snapshots[0].FormationId, role, out reason);
    }

    public bool TryAssignAdmiralCommander(BattleSide side, int admiralId, CommandRole role, out string reason)
    {
        reason = string.Empty;
        if (pendingPreview == null || IsBattleActive || IsResolutionInProgress) { reason = "commander assignment is unavailable"; return false; }
        var snapshots = side == BattleSide.Attacker ? pendingPreview.AttackerUnits : pendingPreview.DefenderUnits;
        var owner = side == BattleSide.Attacker ? pendingPreview.Attacker?.owner : pendingPreview.Defender?.owner;
        if (snapshots.Count == 0 || owner == null || !owner.isPlayerControlled)
        { reason = "players may assign commanders only to their own formation"; return false; }
        int ownerId = CivilizationManager.Instance != null ? CivilizationManager.Instance.GetCivIndex(owner) : -1;
        var admiral = AdmiralManager.Instance?.GetAdmiral(admiralId);
        if (admiral == null || admiral.ownerCivilizationId != ownerId)
        { reason = "admiral does not belong to this civilization"; return false; }
        return MilitaryCommanderAssignmentService.GetOrCreate().TryAssignAdmiral(owner, admiral, snapshots[0].FormationId, role, out reason);
    }

    public BattleResult AutoResolve(EngagementPreview preview)
    {
        if (preview == null || !preview.IsValid || IsBattleActive || IsResolutionInProgress || pendingResult != null
            || !ReferenceEquals(preview, pendingPreview))
            return new BattleResult { ResolutionType = BattleResolutionType.Invalid, WasAutoResolved = true };

        var state = BuildBattleState(preview);
        if (state == null) return new BattleResult { ResolutionType = BattleResolutionType.Invalid, WasAutoResolved = true };
        MarkInitiatingArmy(preview);
        ActiveBattleState = state;

        var result = SimulateBattle(state, wasAutoResolved: true);
        FinishActiveBattle(result);
        return result;
    }

    private static void MarkInitiatingArmy(EngagementPreview preview)
    {
        if (preview?.AttackerParty != null && preview.AttackerParty.Kind != CampaignBattlePartyKind.Army) return;
        CampaignArmyService.MarkBattleInitiated(preview?.AttackerParty?.ArmyRepresentative ?? preview?.Attacker);
    }

    public void FinishActiveBattle(BattleResult result)
    {
        if (ActiveBattle == null)
            return;

        bool playerInvolved = IsPlayerInvolved(pendingPreview);
        if (result == null || result.ResolutionType == BattleResolutionType.Invalid)
        {
            GiveUpBattle(result, playerInvolved);
            return;
        }
        try
        {
            result.WasPlayerInvolved = playerInvolved;
            BattleAftermath.Begin(playerInvolved && !result.WasAutoResolved);
            try { resultApplier.Apply(result, pendingPreview); }
            finally { BattleAftermath.End(result, pendingPreview); }
            if ((result.WasAutoResolved || !playerInvolved) && isActiveAndEnabled) StartCoroutine(BattleAftermath.Show(0f));
            AwardCommanderExperience(result);
            LogResultDiagnostics(result);
            BattleResolved?.Invoke(result);
            RaiseBattleResolved(result);
        }
        finally
        {
            MusicManager.Instance?.RestoreCampaignMusic(GetPlayerParticipant(pendingPreview));
            commitments.ReleaseBattle(result.BattleId);
            ActiveBattleState = null;
            if (!playerInvolved) pendingPreview = null;
            pendingResult = playerInvolved ? result : null;
            GameInteractionStateService.GetOrCreate().SetMode(
                playerInvolved ? GameInteractionMode.BattleResult : GameInteractionMode.Campaign);
            BattlePreviewClosed?.Invoke();
            if (!playerInvolved)
                RaiseBattleClosed();
        }
    }

    /// <summary>A battle without a result leaves the campaign as it was: nobody is hurt, moved or rewarded.</summary>
    private void GiveUpBattle(BattleResult result, bool playerInvolved)
    {
        Debug.LogWarning($"[BattleManager] Battle {ActiveBattle.BattleId} (seed {ActiveBattle.RandomSeed}) ended without a result. The campaign stays unchanged.");
        try { if (result != null) resultApplier.Apply(result, pendingPreview); }
        finally
        {
            MusicManager.Instance?.RestoreCampaignMusic(GetPlayerParticipant(pendingPreview));
            commitments.ReleaseBattle(ActiveBattle.BattleId);
            ActiveBattleState = null;
            pendingPreview = null;
            pendingResult = null;
            GameInteractionStateService.GetOrCreate().SetMode(GameInteractionMode.Campaign);
            BattlePreviewClosed?.Invoke();
            RaiseBattleClosed();
            if (playerInvolved) UIManager.Instance?.ShowNotification("The battle could not be decided. Nothing has changed.");
        }
    }

    private static Civilization GetPlayerParticipant(EngagementPreview preview)
    {
        var attacker = preview?.Attacker?.owner;
        if (attacker != null && attacker.isPlayerControlled) return attacker;
        var defender = preview?.Defender?.owner;
        return defender != null && defender.isPlayerControlled ? defender : null;
    }

    public void ContinueAfterBattleResult()
    {
        if (pendingResult == null)
            return;

        bool afterAutoResolve = pendingResult.WasAutoResolved;
        pendingResult = null;
        pendingPreview = null;
        battleInput?.SetActive(false);
        battleOverlays?.Clear();
        battleCamera?.RestoreCampaignCamera();
        GameInteractionStateService.GetOrCreate().SetMode(GameInteractionMode.Campaign);
        RaiseBattleClosed();
        if (BattleAftermath.Waiting || !afterAutoResolve) StartCoroutine(BattleAftermath.Show(0.35f));
        UnitSelectionManager.Instance?.SelectAgainAfterBattle();
    }

    // The battle is decided: the last blow is seen to its end and the winners cheer before the result appears.
    private Coroutine concluding;

    private void ConcludeManualBattle(BattleResult result)
    {
        if (concluding != null) return;
        var presenter = GetComponent<BattlePresenter>();
        if (resolvingAiOnlyBattle || presenter == null || !presenter.ShowsBattle || !isActiveAndEnabled) { FinishActiveBattle(result); return; }
        concluding = StartCoroutine(Conclude(presenter, result));
    }

    private IEnumerator Conclude(BattlePresenter presenter, BattleResult result)
    {
        while (presenter.IsPresenting) yield return null;
        battleInput?.SetCommandInputLocked(true);
        yield return presenter.Celebrate(result.WinningSide);
        battleInput?.SetCommandInputLocked(false);
        concluding = null;
        FinishActiveBattle(result);
    }

    public void CancelPreview()
    {
        // The preview remains the campaign context used to apply an active
        // battle's result.  Clearing it mid-battle corrupts ownership and
        // placement decisions, so Cancel is strictly a pre-battle operation.
        if (IsBattleActive || IsResolutionInProgress)
            return;

        pendingPreview = null;
        GameInteractionStateService.GetOrCreate().SetMode(GameInteractionMode.Campaign);

        BattlePreviewClosed?.Invoke();
        RaiseBattlePreviewClosed();
    }

    public bool ConfirmDeployment(out string reason)
    {
        reason = string.Empty;
        if (!CanAcceptPlayerTacticalAction(out reason)) return false;
        if (ActiveBattleState == null || ActiveBattle.Phase != BattlePhase.Deployment) { reason = "no battle awaiting deployment"; return false; }
        BattleSide side = ActiveBattle.ActiveSide;
        if (!ValidateDeployment(side, out reason)) return false;
        ActiveBattle.SetDeploymentConfirmed(side, true);

        BattleSide other = side == BattleSide.Attacker ? BattleSide.Defender : BattleSide.Attacker;
        if (!ActiveBattle.IsDeploymentConfirmed(other))
        {
            // Both sides are initially authority auto-deployed. AI confirmation is
            // immediate; a second human receives an independent deployment turn.
            if (IsHumanControlledSide(other))
            {
                ActiveBattle.SetDeploymentSide(other);
                battleInput?.SetMode(BattleInteractionMode.Deployment);
                NotifyBattleStateChanged();
                return true;
            }
            ActiveBattle.SetDeploymentConfirmed(other, true);
        }
        ActiveBattleState.TurnController.BeginRound(ActiveBattle);
        GameInteractionStateService.GetOrCreate().SetMode(GameInteractionMode.BattleActive);
        battleInput?.SetMode(BattleInteractionMode.Selection);
        ActiveBattleState.DetectionService.Update(ActiveBattle, BattleSide.Attacker);
        ActiveBattleState.DetectionService.Update(ActiveBattle, BattleSide.Defender);
        AdvanceManualFlow();
        NotifyBattleStateChanged();
        return true;
    }

    public bool ValidateDeployment(BattleSide side, out string reason)
    {
        reason = string.Empty;
        if (ActiveBattleState == null || ActiveBattle.Phase != BattlePhase.Deployment)
        { reason = "battle is not in deployment"; return false; }
        int available = 0, deployed = 0;
        for (int i = 0; i < ActiveBattle.Units.Count; i++)
        {
            var unit = ActiveBattle.Units[i];
            if (unit == null || unit.Side != side || unit.IsDead || unit.IsEmbarked) continue;
            available++;
            if (unit.IsReserve) continue;
            var cell = ActiveBattle.Map.GetCell(unit.CellIndex);
            if (cell == null || cell.DeploymentOwner != side || !cell.Supports(unit.Domain))
            { reason = $"unit {unit.UnitId} is outside its legal deployment zone"; return false; }
            if (ActiveBattleState.Occupancy.GetOccupant(unit.CellIndex, unit.Domain, unit.OccupancyBand) != unit)
            { reason = $"unit {unit.UnitId} has invalid layered occupancy"; return false; }
            deployed++;
        }
        if (available > 0 && deployed == 0) { reason = "at least one available unit must be deployed"; return false; }
        if (deployed > DeployLimit(ActiveBattle.Units, side)) { reason = "deployment unit limit exceeded"; return false; }
        return true;
    }

    public bool ResetDeployment(BattleSide side, out string reason)
    {
        reason = string.Empty;
        if (ActiveBattleState == null || ActiveBattle.Phase != BattlePhase.Deployment || ActiveBattle.ActiveSide != side)
        { reason = "this side is not deploying"; return false; }
        for (int i = 0; i < ActiveBattle.Units.Count; i++)
        {
            var unit = ActiveBattle.Units[i];
            if (unit != null && unit.Side == side && !unit.IsEmbarked) ActiveBattleState.Occupancy.Remove(unit);
        }
        int deployed = 0;
        for (int i = 0; i < ActiveBattle.Units.Count; i++)
        {
            var unit = ActiveBattle.Units[i];
            if (unit == null || unit.Side != side || unit.IsEmbarked || unit.ReinforcementGroupId != 0) continue; // who is still on the way cannot be placed
            int cell = deployed < DeployLimit(ActiveBattle.Units, side) ? FindFreeDeploymentCell(ActiveBattle.Map, ActiveBattleState.Occupancy, side, unit) : -1;
            bool placed = cell >= 0 && ActiveBattleState.Occupancy.TryMove(unit, cell, ActiveBattle.Map);
            unit.IsReserve = !placed; unit.HasEnteredBattle = placed;
            if (placed) deployed++;
        }
        ActiveBattle.SetDeploymentConfirmed(side, false);
        NotifyBattleStateChanged();
        return true;
    }

    public int DeploymentUnitLimit => ruleset == null ? 0 : ActiveBattle != null ? DeployLimit(ActiveBattle.Units, ActiveBattle.ActiveSide) : ruleset.maxInitialUnitsPerSide;

    // Everybody of the armies that meet fights from the start. The limit only holds for those who join them.
    private int DeployLimit(IReadOnlyList<BattleUnitState> units, BattleSide side)
    {
        int own = 0;
        for (int i = 0; i < units.Count; i++)
            if (units[i] != null && units[i].Side == side && units[i].ReinforcementGroupId == 0) own++;
        return Mathf.Max(ruleset.maxInitialUnitsPerSide, own);
    }

    public BattleUnitState GetBattleUnit(int unitId) => FindUnit(unitId);
    public BattleDetectionLevel GetDetectionLevel(BattleSide observingSide, BattleUnitState target)
        => ActiveBattleState?.DetectionService?.GetLevel(observingSide,target)??BattleDetectionLevel.Undetected;
    public void AdjustTacticalCameraZoom(float direction) => battleCamera?.NudgeZoom(direction);

    public bool IsLegalCellForMode(int unitId, int cellIndex, BattleInteractionMode mode)
    {
        var unit = FindUnit(unitId);
        var cell = ActiveBattle?.Map?.GetCell(cellIndex);
        if (unit == null || cell == null) return false;
        if (mode == BattleInteractionMode.Deployment)
            return ActiveBattle.Phase == BattlePhase.Deployment && cell.DeploymentOwner == unit.Side
                && cell.Supports(unit.Domain) && ActiveBattleState.Occupancy.CanEnter(unit, cellIndex, ActiveBattle.Map);
        if (mode == BattleInteractionMode.Movement)
            return ActiveBattleState != null && unit.CanAct(ActiveBattle.ActiveSide)
                && ActiveBattleState.MovementService.IsReachable(ActiveBattle, unit, cellIndex, ActiveBattleState.Occupancy);
        if (mode == BattleInteractionMode.Attack)
        {
            var target = GetUnitAtCell(cellIndex);
            return target != null && target.Side != unit.Side
                && ActiveBattleState.DetectionService.CanDirectlyTarget(unit.Side, target)
                && BattleTargetingService.FindWeaponIndex(unit, target, ActiveBattle.MapDistance(unit.CellIndex, cellIndex)) >= 0;
        }
        if (mode == BattleInteractionMode.Retreat)
            return cell.RetreatExitForSide == unit.Side && cell.Supports(unit.Domain);
        return cell.Supports(unit.Domain);
    }

    public IReadOnlyList<BattleUnitState> GetUnitsForActiveSide()
    {
        if (ActiveBattle == null)
            return System.Array.Empty<BattleUnitState>();

        var result = new List<BattleUnitState>();
        for (int i = 0; i < ActiveBattle.Units.Count; i++)
        {
            var unit = ActiveBattle.Units[i];
            if (unit != null && unit.Side == ActiveBattle.ActiveSide && unit.IsAliveAndActive)
                result.Add(unit);
        }
        return result;
    }

    public IReadOnlyList<BattleUnitState> GetVisibleEnemyUnits(int unitId)
    {
        if (ActiveBattleState == null)
            return System.Array.Empty<BattleUnitState>();

        var attacker = FindUnit(unitId);
        if (attacker == null)
            return System.Array.Empty<BattleUnitState>();

        var result = new List<BattleUnitState>();
        for (int i = 0; i < ActiveBattle.Units.Count; i++)
        {
            var unit = ActiveBattle.Units[i];
            if (unit != null && unit.Side != attacker.Side && unit.IsAliveAndActive
                && ActiveBattleState.DetectionService.CanDirectlyTarget(attacker.Side, unit))
                result.Add(unit);
        }
        return result;
    }

    public BattleUnitState GetUnitAtCell(int cellIndex)
    {
        if (ActiveBattle == null)
            return null;
        // Prefer the active side so stacked air/surface/underwater layers remain
        // straightforward to select from a single tactical cell.
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < ActiveBattle.Units.Count; i++)
            {
                var unit = ActiveBattle.Units[i];
                if (unit == null || !unit.IsAliveAndActive || unit.CellIndex != cellIndex)
                    continue;
                if (pass == 0 && unit.Side != ActiveBattle.ActiveSide)
                    continue;
                return unit;
            }
        return null;
    }

    public bool TryDeployUnit(int unitId, int destinationCell, out string reason)
    {
        reason = string.Empty;
        if (!CanAcceptPlayerTacticalAction(out reason)) return false;
        if (ActiveBattleState == null || ActiveBattle.Phase != BattlePhase.Deployment)
        { reason = "battle is not in deployment"; return false; }
        var unit = FindUnit(unitId);
        var cell = ActiveBattle.Map.GetCell(destinationCell);
        if (unit == null || unit.IsReserve || unit.IsEmbarked || unit.Side != BattleSide.Attacker && unit.Side != BattleSide.Defender)
        { reason = "unit is unavailable for deployment"; return false; }
        if (!IsHumanControlledSide(unit.Side))
        { reason = "cannot deploy an AI-controlled unit"; return false; }
        if (cell == null || cell.DeploymentOwner != unit.Side || !cell.Supports(unit.Domain))
        { reason = "cell is outside this side's deployment zone"; return false; }
        if (!ActiveBattleState.Occupancy.TryMove(unit, destinationCell, ActiveBattle.Map))
        { reason = "deployment cell is occupied"; return false; }
        NotifyBattleStateChanged();
        return true;
    }

    public IReadOnlyList<BattleUnitState> GetDeploymentReserves(BattleSide side)
    {
        var result = new List<BattleUnitState>();
        if (ActiveBattle == null) return result;
        for (int i = 0; i < ActiveBattle.Units.Count; i++)
        {
            var unit = ActiveBattle.Units[i];
            if (unit != null && unit.Side == side && unit.IsReserve && !unit.IsDead) result.Add(unit);
        }
        return result;
    }

    public bool TrySwapDeploymentReserve(int deployedUnitId, int reserveUnitId, out string reason)
    {
        reason = string.Empty;
        if (!CanAcceptPlayerTacticalAction(out reason)) return false;
        if (ActiveBattleState == null || ActiveBattle.Phase != BattlePhase.Deployment)
        { reason = "battle is not in deployment"; return false; }
        var deployed = FindUnit(deployedUnitId); var reserve = FindUnit(reserveUnitId);
        if (deployed == null || reserve == null || deployed.Side != reserve.Side || deployed.IsReserve || !reserve.IsReserve
            || deployed.IsEmbarked || reserve.IsEmbarked || !IsHumanControlledSide(deployed.Side))
        { reason = "invalid reserve swap"; return false; }
        int cell = deployed.CellIndex;
        var destination = ActiveBattle.Map.GetCell(cell);
        if (destination == null || !destination.Supports(reserve.Domain))
        { reason = "reserve cannot deploy to this cell"; return false; }
        ActiveBattleState.Occupancy.Remove(deployed);
        deployed.IsReserve = true; deployed.HasEnteredBattle = false;
        reserve.IsReserve = false; reserve.HasEnteredBattle = true;
        if (!ActiveBattleState.Occupancy.TryMove(reserve, cell, ActiveBattle.Map))
        {
            reserve.IsReserve = true; reserve.HasEnteredBattle = false;
            deployed.IsReserve = false; deployed.HasEnteredBattle = true;
            ActiveBattleState.Occupancy.TryMove(deployed, cell, ActiveBattle.Map);
            reason = "reserve deployment failed"; return false;
        }
        NotifyBattleStateChanged(); return true;
    }

    public bool TryGetMovePath(int unitId, int destination, out List<int> path)
    {
        path = null;
        var unit = FindUnit(unitId);
        return ActiveBattleState != null && unit != null && unit.CanAct(ActiveBattle.ActiveSide)
            && ActiveBattleState.MovementService.TryGetPath(ActiveBattle, unit, destination, ActiveBattleState.Occupancy, out path);
    }

    public bool TryMoveUnit(int unitId, int destination, out string reason)
    {
        reason = string.Empty;
        if (!TryGetMovePath(unitId, destination, out var path))
        {
            reason = "invalid move";
            return false;
        }
        return TrySubmitPlayerCommand(new BattleMoveCommand { UnitId = unitId, CommandType = BattleCommandType.Move, Path = path }, out reason);
    }

    public bool TryAttackUnit(int unitId, int targetUnitId, bool ranged, out string reason)
    {
        var unit = FindUnit(unitId);
        var target = FindUnit(targetUnitId);
        if (unit == null || target == null)
        {
            reason = "unit not found";
            return false;
        }
        int distance = ActiveBattle.MapDistance(unit.CellIndex, target.CellIndex);
        int weaponIndex = BattleTargetingService.FindWeaponIndex(unit, target, distance);
        if (weaponIndex < 0)
        {
            reason = "no compatible weapon";
            return false;
        }
        return TryAttackUnitWithWeapon(unitId, targetUnitId, weaponIndex, out reason);
    }

    public bool TryAttackUnitWithWeapon(int unitId, int targetUnitId, int weaponIndex, out string reason)
    {
        var unit = FindUnit(unitId);
        var target = FindUnit(targetUnitId);
        var weapon = BattleTargetingService.GetWeapon(unit, weaponIndex);
        if (unit == null || target == null || weapon == null)
        { reason = "weapon or target not found"; return false; }
        return TrySubmitPlayerCommand(new BattleAttackCommand
        {
            UnitId = unitId,
            CommandType = weapon.usesRangedAttack ? BattleCommandType.RangedAttack : BattleCommandType.MeleeAttack,
            TargetUnitId = targetUnitId,
            AttackFromCell = unit.CellIndex,
            IsRanged = weapon.usesRangedAttack,
            WeaponIndex = weaponIndex,
        }, out reason);
    }

    public bool TryAttackUnitWithProfile(int unitId, int targetUnitId, BattleAttackProfile profile, out string reason)
    {
        var unit = FindUnit(unitId);
        var target = FindUnit(targetUnitId);
        if (unit == null || target == null || profile == null)
        { reason = "special attack profile or target not found"; return false; }

        return TrySubmitPlayerCommand(new BattleAttackCommand
        {
            UnitId = unitId,
            CommandType = profile.isRanged ? BattleCommandType.RangedAttack : BattleCommandType.MeleeAttack,
            TargetUnitId = targetUnitId,
            AttackFromCell = unit.CellIndex,
            IsRanged = profile.isRanged,
            IsSpecialAttack = true,
            AttackProfile = profile,
        }, out reason);
    }

    private readonly BattleLineOfSight attackPlanLineOfSight = new BattleLineOfSight();

    /// <summary>
    /// Works out how a unit can attack a detected enemy this activation, including where to move first.
    /// See <see cref="BattleAttackPlanner.TryPlan"/> for the parameters.
    /// </summary>
    public bool TryPlanAttack(int unitId, int targetUnitId, int preferredWeapon, BattleAttackProfile special,
        out BattleAttackPlan plan, out string reason, bool cheapestApproach = true)
    {
        plan = default;
        reason = "battle is not accepting commands";
        return ActiveBattleState != null && BattleAttackPlanner.TryPlan(ActiveBattle, FindUnit(unitId), FindUnit(targetUnitId),
            ActiveBattleState.CommandExecutor, ActiveBattleState.MovementService, ActiveBattleState.Occupancy,
            attackPlanLineOfSight, preferredWeapon, special, cheapestApproach, out plan, out reason);
    }

    /// <summary>The enemy a unit can knowingly target in a cell, or null. Never exposes undetected units.</summary>
    public BattleUnitState GetVisibleEnemyAtCell(int unitId, int cellIndex)
    {
        foreach (var enemy in GetVisibleEnemyUnits(unitId))
            if (enemy.CellIndex == cellIndex) return enemy;
        return null;
    }

    public bool TryDefendUnit(int unitId, out string reason) => TrySubmitPlayerCommand(new BattleDefendCommand
    {
        UnitId = unitId,
        CommandType = BattleCommandType.Defend,
    }, out reason);

    public bool TryWaitUnit(int unitId, out string reason) => TrySubmitPlayerCommand(new BattleWaitCommand
    {
        UnitId = unitId,
        CommandType = BattleCommandType.Wait,
    }, out reason);

    public bool TryRetreatUnit(int unitId, int exitCell, out string reason)
    {
        reason = string.Empty;
        var unit = FindUnit(unitId);
        if (ActiveBattleState == null || unit == null
            || !ActiveBattleState.RetreatService.TryFindRoute(ActiveBattle, unit, ActiveBattleState.Occupancy, exitCell, out var route, out reason))
            return false;
        return TrySubmitPlayerCommand(new BattleRetreatCommand
        { UnitId = unitId, CommandType = BattleCommandType.Retreat, ExitCell = route[route.Count - 1], Route = route }, out reason);
    }

    public bool TryGetRetreatPath(int unitId, int requestedExit, out List<int> route, out string reason)
    {
        var unit = FindUnit(unitId);
        if (ActiveBattleState == null || unit == null) { route = null; reason = "unit not found"; return false; }
        return ActiveBattleState.RetreatService.TryFindRoute(ActiveBattle, unit, ActiveBattleState.Occupancy, requestedExit, out route, out reason);
    }

    public bool TryEmbarkUnit(int unitId, int transportUnitId, out string reason) => TrySubmitPlayerCommand(new BattleEmbarkCommand
    {
        UnitId = unitId,
        CommandType = BattleCommandType.Embark,
        TransportUnitId = transportUnitId,
    }, out reason);

    public bool TryDisembarkUnit(int unitId, int destinationCell, out string reason) => TrySubmitPlayerCommand(new BattleDisembarkCommand
    {
        UnitId = unitId,
        CommandType = BattleCommandType.Disembark,
        DestinationCell = destinationCell,
    }, out reason);

    public bool TryDisembarkFirstCargo(int carrierUnitId, int destinationCell, out string reason)
    {
        var carrier = FindUnit(carrierUnitId);
        if (carrier != null)
            for (int i = 0; i < carrier.EmbarkedBattleUnitIds.Count; i++)
            {
                var cargo = FindUnit(carrier.EmbarkedBattleUnitIds[i]);
                if (cargo != null && cargo.Domain != BattleDomain.Air && cargo.Domain != BattleDomain.Space)
                    return TryDisembarkUnit(cargo.UnitId, destinationCell, out reason);
            }
        reason = "transport has no cargo ready to disembark"; return false;
    }

    public bool TryLaunchAircraft(int carrierUnitId, int aircraftUnitId, int launchCell, out string reason) => TrySubmitPlayerCommand(new BattleLaunchAircraftCommand
    {
        UnitId = carrierUnitId,
        CommandType = BattleCommandType.LaunchAircraft,
        AircraftUnitId = aircraftUnitId,
        LaunchCell = launchCell,
    }, out reason);

    public bool TryLaunchFirstAircraft(int carrierUnitId, int launchCell, out string reason)
    {
        var carrier = FindUnit(carrierUnitId);
        if (carrier != null)
            for (int i = 0; i < carrier.EmbarkedBattleUnitIds.Count; i++)
            {
                var cargo = FindUnit(carrier.EmbarkedBattleUnitIds[i]);
                if (cargo != null && (cargo.Domain == BattleDomain.Air || cargo.Domain == BattleDomain.Space))
                    return TryLaunchAircraft(carrierUnitId, cargo.UnitId, launchCell, out reason);
            }
        reason = "carrier has no launch-ready aircraft"; return false;
    }

    public bool TryRecoverAircraft(int aircraftUnitId, int carrierUnitId, out string reason) => TrySubmitPlayerCommand(new BattleRecoverAircraftCommand
    {
        UnitId = aircraftUnitId,
        CommandType = BattleCommandType.RecoverAircraft,
        CarrierUnitId = carrierUnitId,
    }, out reason);

    public bool TryChangeDepth(int unitId, BattleDepthBand depth, out string reason) => TrySubmitPlayerCommand(new BattleChangeDepthCommand
    {
        UnitId = unitId,
        CommandType = BattleCommandType.ChangeDepth,
        Depth = depth,
    }, out reason);

    public bool TryActiveDetection(int unitId, out string reason) => TrySubmitPlayerCommand(new BattleActiveDetectionCommand
    { UnitId = unitId, CommandType = BattleCommandType.ActiveDetection }, out reason);

    public bool TrySprint(int unitId, out string reason) => TrySubmitPlayerCommand(new BattleSprintCommand
    { UnitId = unitId, CommandType = BattleCommandType.Sprint }, out reason);

    public bool EndUnitActivation(int unitId, out string reason)
    {
        reason = string.Empty;
        if (!CanAcceptPlayerTacticalAction(out reason)) return false;
        var unit = FindUnit(unitId);
        if (unit == null || ActiveBattle == null || !unit.CanAct(ActiveBattle.ActiveSide))
        {
            reason = "unit cannot end activation";
            return false;
        }

        unit.HasActed = true;
        unit.CurrentActionPoints = 0;
        unit.CurrentMovePoints = 0;
        NotifyBattleStateChanged();
        return true;
    }

    public bool TrySubmitPlayerCommand(BattleCommand command, out string reason)
    {
        if(!CanAcceptPlayerTacticalAction(out reason))return false;
        if (ActiveBattleState == null || (ActiveBattle.Phase != BattlePhase.AttackerTurn && ActiveBattle.Phase != BattlePhase.DefenderTurn))
        { reason = "battle is not accepting commands"; return false; }
        if (!IsHumanControlledSide(ActiveBattle.ActiveSide))
        { reason = "active side is AI-controlled"; return false; }
        var commandedUnit = command != null ? FindUnit(command.UnitId) : null;
        if (commandedUnit == null || commandedUnit.Side != ActiveBattle.ActiveSide)
        { reason = "unit is not controlled by the active side"; return false; }
        var presentation = CapturePresentationBefore(command);
        bool ok = ActiveBattleState.CommandExecutor.Execute(ActiveBattle, ActiveBattleState.Occupancy, command, out reason);
        if (ok)
        {
            ActiveBattleState.ActionLog.Add(BattleCommandLog.Format(ActiveBattle, command));
            ActiveBattleState.ReplayLog.Commands.Add(BattleCommandRecord.From(ActiveBattle, command));
            CompletePresentation(presentation, command);
            BattleActionPresented?.Invoke(presentation);
            NotifyBattleStateChanged();
            ConcludeIfDecided();
        }
        return ok;
    }

    private bool CanAcceptPlayerTacticalAction(out string reason)
    {
        if (manualBattleLoadingRoutine != null) { reason = "wait for the battlefield to load"; return false; }
        if (concluding != null) { reason = "the battle is over"; return false; }
        if(battleInput!=null&&battleInput.IsCommandInputLocked){reason="wait for the current action presentation";return false;}
        reason=string.Empty;return true;
    }

    public bool TryGetDamagePreview(int attackerId,int defenderId,int weaponIndex,BattleAttackProfile profile,out BattleDamagePreview preview,out BattleDetectionLevel detectionLevel)
    {
        preview=default;detectionLevel=BattleDetectionLevel.Undetected;if(ActiveBattleState==null)return false;var attacker=FindUnit(attackerId);var defender=FindUnit(defenderId);if(attacker==null||defender==null)return false;
        detectionLevel=defender.Side==attacker.Side?BattleDetectionLevel.Identified:GetDetectionLevel(attacker.Side,defender);
        if(detectionLevel<BattleDetectionLevel.Detected)return false;
        preview=GetCachedDamagePreview(attacker,defender,weaponIndex,profile);return true;
    }

    private BattlePresentationEvent CapturePresentationBefore(BattleCommand command)
    {
        var unit=FindUnit(command.UnitId);var e=new BattlePresentationEvent{UnitId=command.UnitId,SourceCell=unit?.CellIndex??-1,HealthBefore=unit?.CurrentHealth??0};
        if(command is BattleMoveCommand move){e.Type=BattlePresentationEventType.Move;if(move.Path!=null)e.Path.AddRange(move.Path);}
        else if(command is BattleRetreatCommand retreat){e.Type=BattlePresentationEventType.Retreat;if(retreat.Route!=null)e.Path.AddRange(retreat.Route);e.TargetCell=retreat.ExitCell;}
        else if(command is BattleAttackCommand attack){var target=FindUnit(attack.TargetUnitId);e.Type=BattlePresentationEventType.Attack;e.TargetUnitId=attack.TargetUnitId;e.TargetCell=target?.CellIndex??-1;e.HealthBefore=target?.CurrentHealth??0;e.WeaponIndex=attack.WeaponIndex;e.IsRanged=attack.IsRanged;e.IsSpecial=attack.IsSpecialAttack;e.AttackProfile=attack.AttackProfile;e.ProjectileCount=unit?.UsesStationaryVolley(attack.IsRanged,attack.IsSpecialAttack)==true?2:1;foreach(var candidate in ActiveBattle.Units)if(candidate!=null)e.HealthBeforeByUnit[candidate.UnitId]=candidate.CurrentHealth;e.PrimaryAttack=new BattleAttackPresentation{AttackerUnitId=attack.UnitId,TargetUnitId=attack.TargetUnitId,WeaponIndex=attack.WeaponIndex,IsRanged=attack.IsRanged,IsSpecial=attack.IsSpecialAttack};}
        else if(command is BattleDefendCommand)e.Type=BattlePresentationEventType.Defend;else if(command is BattleEmbarkCommand embark){e.Type=BattlePresentationEventType.Embark;e.TargetUnitId=embark.TransportUnitId;}else if(command is BattleDisembarkCommand disembark){e.Type=BattlePresentationEventType.Disembark;e.TargetCell=disembark.DestinationCell;}else if(command is BattleLaunchAircraftCommand launch){e.Type=BattlePresentationEventType.Launch;e.TargetCell=launch.LaunchCell;}else if(command is BattleRecoverAircraftCommand recover){e.Type=BattlePresentationEventType.Recover;e.TargetUnitId=recover.CarrierUnitId;}else if(command is BattleChangeDepthCommand)e.Type=BattlePresentationEventType.DepthChange;else if(command is BattleActiveDetectionCommand)e.Type=BattlePresentationEventType.DetectionChange;
        return e;
    }
    private void CompletePresentation(BattlePresentationEvent e,BattleCommand command)
    {
        var unit=FindUnit(e.UnitId);if(e.Path.Count>0)e.TargetCell=e.Path[e.Path.Count-1];
        if(command is BattleAttackCommand){var target=FindUnit(e.TargetUnitId);e.HealthAfter=target?.CurrentHealth??0;e.Damage=Mathf.Max(0,e.HealthBefore-e.HealthAfter);e.Died=target==null||target.IsDead;e.PrimaryAttack.Damage=new BattleDamagePresentation{TargetUnitId=e.TargetUnitId,HealthBefore=e.HealthBefore,HealthAfter=e.HealthAfter,Damage=e.Damage,Died=e.Died};foreach(var candidate in ActiveBattle.Units){if(candidate==null||candidate.UnitId==e.TargetUnitId||candidate.UnitId==e.UnitId)continue;if(e.HealthBeforeByUnit.TryGetValue(candidate.UnitId,out int before)&&candidate.CurrentHealth<before)e.SplashDamage.Add(new BattleDamagePresentation{TargetUnitId=candidate.UnitId,HealthBefore=before,HealthAfter=candidate.CurrentHealth,Damage=before-candidate.CurrentHealth,Died=candidate.IsDead});}var attacker=FindUnit(e.UnitId);if(target!=null&&target.CounterAttackedThisActivation&&attacker!=null&&e.HealthBeforeByUnit.TryGetValue(attacker.UnitId,out int attackerBefore)&&attacker.CurrentHealth<attackerBefore){int counterWeapon=BattleTargetingService.FindWeaponIndex(target,attacker,ActiveBattle.MapDistance(e.TargetCell,e.SourceCell));var weapon=BattleTargetingService.GetWeapon(target,counterWeapon);e.CounterDamage=attackerBefore-attacker.CurrentHealth;e.CounterAttack=new BattleAttackPresentation{AttackerUnitId=target.UnitId,TargetUnitId=attacker.UnitId,WeaponIndex=counterWeapon,IsRanged=weapon?.usesRangedAttack??false,Damage=new BattleDamagePresentation{TargetUnitId=attacker.UnitId,HealthBefore=attackerBefore,HealthAfter=attacker.CurrentHealth,Damage=e.CounterDamage,Died=attacker.IsDead}};}}
        else e.HealthAfter=unit?.CurrentHealth??0;
    }

    public void EndPlayerSideTurn()
    {
        if (ActiveBattleState == null || concluding != null
            || (ActiveBattle.Phase != BattlePhase.AttackerTurn && ActiveBattle.Phase != BattlePhase.DefenderTurn)
            || (battleInput != null && battleInput.IsCommandInputLocked)
            || !IsHumanControlledSide(ActiveBattle.ActiveSide))
            return;

        ActiveBattleState.TurnController.EndCurrentSideAndForfeitActivations(ActiveBattle);
        AdvanceManualFlow();
        NotifyBattleStateChanged();
    }
    public void RunAISideTurn()
    {
        if (ActiveBattleState == null) return;
        BattlePresentationEvent pendingPresentation = null;
        ActiveBattleState.AiController.ExecuteSide(ActiveBattle, ActiveBattleState.CommandExecutor, ActiveBattleState.Occupancy, ruleset.maxAutoResolveCommandsPerRound, out _,
            command =>
            {
                ActiveBattleState.ReplayLog.Commands.Add(BattleCommandRecord.From(ActiveBattle, command));
                CompletePresentation(pendingPresentation,command);
                BattleActionPresented?.Invoke(pendingPresentation);
                pendingPresentation=null;
            }, command => pendingPresentation=CapturePresentationBefore(command));
        NotifyBattleStateChanged();
    }

    private System.Collections.IEnumerator RunObservedAISideTurn()
    {
        while(ActiveBattleState!=null&&!IsHumanControlledSide(ActiveBattle.ActiveSide))
        {
            RunAISideTurnOneCommand(out int executed);
            if(ConcludeIfDecided()){observedAiRoutine=null;yield break;}
            if(executed==0)break;
            var presenter=GetComponent<BattlePresenter>();
            while(presenter!=null&&presenter.IsPresenting)yield return null;
        }
        observedAiRoutine=null;
        if(ActiveBattleState==null)yield break;
        ActiveBattleState.TurnController.EndCurrentSide(ActiveBattle);
        NotifyBattleStateChanged();
        AdvanceManualFlow();
    }

    private void RunAISideTurnOneCommand(out int executed)
    {
        BattlePresentationEvent pending=null;
        ActiveBattleState.AiController.ExecuteSide(ActiveBattle,ActiveBattleState.CommandExecutor,ActiveBattleState.Occupancy,1,out executed,
            command=>{ActiveBattleState.ReplayLog.Commands.Add(BattleCommandRecord.From(ActiveBattle,command));CompletePresentation(pending,command);BattleActionPresented?.Invoke(pending);pending=null;},
            command=>pending=CapturePresentationBefore(command));
        NotifyBattleStateChanged();
    }

    /// <summary>Nobody has to end his turn when there is no enemy left.</summary>
    private bool ConcludeIfDecided()
    {
        if (concluding != null) return true;
        if (ActiveBattleState == null || resolvingAiOnlyBattle) return false;
        var winner = TryResolveWinner(ActiveBattle, allowObjectiveVictory: false);
        if (!winner.HasValue) return false;
        ConcludeManualBattle(BuildResult(ActiveBattle, winner.Value, false, BattleResolutionType.Elimination));
        return true;
    }

    private void AdvanceManualFlow()
    {
        if (concluding != null) return;
        while (ActiveBattleState != null)
        {
            if (ActiveBattle.Phase == BattlePhase.RoundEnd)
            {
                new BattleStatusService().ProcessRoundEnd(ActiveBattle, ActiveBattleState.Occupancy);
                ActiveBattleState.DetectionService.Update(ActiveBattle, BattleSide.Attacker);
                ActiveBattleState.DetectionService.Update(ActiveBattle, BattleSide.Defender);
                var winner = TryResolveWinner(ActiveBattle, allowObjectiveVictory: true);
                if (winner.HasValue)
                {
                    ConcludeManualBattle(BuildResult(ActiveBattle, winner.Value, false, ReasonFor(ActiveBattle)));
                    return;
                }
                if (ActiveBattle.ObjectiveHeldRounds > 0)
                    ActiveBattleState.ActionLog.Add("The attackers stand in the heart of the place. If nobody drives them out within a round, it is theirs.");

                new BattleReinforcementController().DeployRoundReinforcements(ActiveBattle, ActiveBattleState.Occupancy, ActiveBattle.CurrentRound + 1);
                if (!ActiveBattleState.TurnController.EndRoundAndAdvance(ActiveBattle))
                {
                    ConcludeManualBattle(BuildResult(ActiveBattle, BattleSide.Defender, false, BattleResolutionType.DefenderHeld));
                    return;
                }
                ActiveBattleState.TurnController.BeginRound(ActiveBattle);
                continue;
            }

            if (IsHumanControlledSide(ActiveBattle.ActiveSide))
                return;

            if(!resolvingAiOnlyBattle)
            {
                if(observedAiRoutine==null)observedAiRoutine=StartCoroutine(RunObservedAISideTurn());
                return;
            }
            RunAISideTurn();ActiveBattleState.TurnController.EndCurrentSide(ActiveBattle);
        }
    }

    public bool IsHumanControlledSide(BattleSide side)
    {
        if (pendingPreview == null)
            return false;
        var source = side == BattleSide.Attacker ? pendingPreview.Attacker : pendingPreview.Defender;
        return source != null && source.owner != null && source.owner.isPlayerControlled;
    }

    private static bool IsPlayerInvolved(EngagementPreview preview)
    {
        if (preview == null)
            return false;
        return (preview.Attacker != null && preview.Attacker.owner != null && preview.Attacker.owner.isPlayerControlled)
            || (preview.Defender != null && preview.Defender.owner != null && preview.Defender.owner.isPlayerControlled);
    }

    private BattleUnitState FindUnit(int unitId)
    {
        if (ActiveBattle == null)
            return null;
        for (int i = 0; i < ActiveBattle.Units.Count; i++)
            if (ActiveBattle.Units[i]?.UnitId == unitId)
                return ActiveBattle.Units[i];
        return null;
    }

    private void NotifyBattleStateChanged()
    {
        if (ActiveBattle != null)
        {
            ActiveBattle.MarkStateChanged();
            BattleStateChanged?.Invoke(ActiveBattle);
        }
    }

    // Damage previews for the current battle state. The overlay, the hover tooltip and the
    // attack confirmation all ask about the same attacker/target pairs between state changes.
    private readonly Dictionary<(int attacker, int defender, int weapon, BattleAttackProfile profile), BattleDamagePreview> damagePreviewCache = new();
    private BattleSession damagePreviewSession;
    private int damagePreviewStateVersion = -1, damagePreviewOccupancyVersion = -1;
    public static long DamagePreviewCacheHits, DamagePreviewCacheMisses;

    private BattleDamagePreview GetCachedDamagePreview(BattleUnitState attacker, BattleUnitState defender, int weaponIndex, BattleAttackProfile profile)
    {
        var session = ActiveBattle;
        int occupancyVersion = ActiveBattleState.Occupancy.Version;
        if (!ReferenceEquals(damagePreviewSession, session) || damagePreviewStateVersion != session.StateVersion
            || damagePreviewOccupancyVersion != occupancyVersion)
        {
            damagePreviewCache.Clear();
            damagePreviewSession = session;
            damagePreviewStateVersion = session.StateVersion;
            damagePreviewOccupancyVersion = occupancyVersion;
        }

        var key = (attacker.UnitId, defender.UnitId, weaponIndex, profile);
        if (damagePreviewCache.TryGetValue(key, out var cached))
        {
            DamagePreviewCacheHits++;
            return cached;
        }
        DamagePreviewCacheMisses++;
        var preview = ActiveBattleState.CommandExecutor.PreviewAttack(session, attacker, defender, weaponIndex, profile);
        damagePreviewCache[key] = preview;
        return preview;
    }

    [System.Diagnostics.Conditional("UNITY_EDITOR"), System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
    private void LogPreviewDiagnostics(EngagementPreview preview)
    {
        if (!logBattleDiagnostics) return;
        var log = new StringBuilder();
        log.AppendLine($"[BattlePreview] seed={preview.RandomSeed} theater={preview.Theater} planet={preview.PlanetIndex} anchor={preview.AnchorTile} spaceRegion={preview.SpaceRegionId}");
        log.AppendLine($"cells={preview.Map.CellCount} rounds={ruleset.maxRounds} firstSide={ruleset.firstActiveSide} objective={preview.Objective.Type}@{preview.Objective.CellIndex} siege={preview.SiegeType}");
        AppendParticipantDiagnostics(log, "Attacker", preview.AttackerUnits);
        AppendParticipantDiagnostics(log, "Defender", preview.DefenderUnits);
        foreach (var group in preview.Reinforcements)
        {
            log.AppendLine($"Reserve group={group.ReinforcementGroupId} side={group.Side} arrivalRound={group.AvailableFromRound} eligible={group.IsEligible} reason={group.EligibilityReason} delay={group.DelayReason}");
            AppendParticipantDiagnostics(log, $"{group.Side} reserve", group.Units);
        }
        Debug.Log(log.ToString(), this);
    }

    private static void AppendParticipantDiagnostics(StringBuilder log, string side, IReadOnlyList<BattleUnitSnapshot> units)
    {
        log.AppendLine($"{side}: {units.Count} units");
        foreach (var unit in units)
        {
            var melee = unit.MeleeAttackBreakdown;
            var ranged = unit.RangedAttackBreakdown;
            var defense = unit.DefenseBreakdown;
            var source = unit.SourceUnit;
            log.AppendLine($"  {unit.UnitData?.unitName} runtimeId={unit.CampaignRuntimeId} formation={unit.FormationId} domain={unit.Domain} HP={unit.StartingHealth}/{unit.MaximumHealth} soldiers={unit.SoldierCount} melee={unit.MeleeAttack} ranged={unit.RangedAttack} defense={unit.Defense} range={unit.Range:0.##} MP/AP={unit.TacticalMovePoints}/{unit.TacticalActionPoints}");
            log.AppendLine($"    melee base/flat/mult={melee.BaseAttack:0.##}/{melee.FlatModifiers:0.##}/{melee.Multiplier:0.###}; ranged={ranged.BaseAttack:0.##}/{ranged.FlatModifiers:0.##}/{ranged.Multiplier:0.###}; defense innate/armor/shield/other/mult={defense.Innate:0.##}/{defense.BodyArmor:0.##}/{defense.Shield:0.##}/{defense.OtherFlat:0.##}/{defense.Multiplier:0.###}");
            log.AppendLine($"    weapon={unit.VisualWeapon?.equipmentName ?? "none"} projectileWeapon={unit.VisualProjectileWeapon?.equipmentName ?? "none"} shield={unit.VisualShield?.equipmentName ?? "none"} armor={source?.Armor?.equipmentName ?? "none"} fatigue={source?.currentFatigue} resourceUpkeepOK={source?.IsResourceUpkeepSatisfied} goldUpkeepOK={source?.IsGoldMaintenanceSatisfied}");
            foreach (var weapon in unit.Weapons)
                log.AppendLine($"    attack={weapon.equipment?.equipmentName ?? "built-in"} ranged={weapon.usesRangedAttack} range={weapon.minimumRange}-{weapon.maximumRange} targets={weapon.targetDomains} multiplier={weapon.attackMultiplier:0.###} ammo={weapon.ammunition} cooldown={weapon.cooldownRounds}");
        }
    }

    [System.Diagnostics.Conditional("UNITY_EDITOR"), System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
    internal void LogForecastDiagnostics(EngagementPreview preview, BattleAutoResolveForecast forecast)
    {
        if (!logBattleDiagnostics) return;
        Debug.Log($"[BattleForecast] seed={preview.RandomSeed} validSamples={forecast.SimulationCount} invalidSamples={forecast.InvalidSimulationCount} attackerWins={forecast.AttackerSimulatedWins} ({forecast.AttackerWinProbability:P1}) defenderWins={forecast.DefenderSimulatedWins} ({forecast.DefenderWinProbability:P1}) roundLimitDefenderHolds={forecast.DefenderHeldCount} expectedSoldierLosses A/D={forecast.EstimatedAttackerSoldierLosses}/{forecast.EstimatedDefenderSoldierLosses}", this);
    }

    [System.Diagnostics.Conditional("UNITY_EDITOR"), System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
    private void LogResultDiagnostics(BattleResult result)
    {
        if (!logBattleDiagnostics || result == null) return;
        var state = ActiveBattleState;
        var session = state.Session;
        var log = new StringBuilder();
        log.AppendLine($"[BattleResult] battle={result.BattleId} seed={session.RandomSeed} winner={result.WinningSide} reason={result.ResolutionType} autoResolved={result.WasAutoResolved} rounds={result.FinalRound}/{session.MaximumRounds} campaignApplied={result.CampaignApplied}");
        if (result.ResolutionType == BattleResolutionType.DefenderHeld)
            log.AppendLine("  Round limit reached with opposition remaining; this is not an elimination victory.");
        var commands = new Dictionary<(BattleSide side, BattleCommandType type), int>();
        if (state.ReplayLog != null)
            foreach (var command in state.ReplayLog.Commands)
            {
                var key = (command.Side, command.Type);
                commands.TryGetValue(key, out int count);
                commands[key] = count + 1;
            }
        foreach (var entry in commands)
            log.AppendLine($"  commands {entry.Key.side} {entry.Key.type}={entry.Value}");
        log.AppendLine($"  AI rejectedCommands={state.AiController.RejectedCommandCount} lastRejection={state.AiController.LastRejectedCommand ?? "none"}");
        foreach (var outcome in result.UnitOutcomes)
        {
            BattleUnitState unit = null;
            foreach (var candidate in session.Units)
                if (candidate.Snapshot.CampaignRuntimeId == outcome.CampaignRuntimeId) { unit = candidate; break; }
            log.AppendLine($"  {outcome.Side} {unit?.Snapshot.UnitData?.unitName} runtimeId={outcome.CampaignRuntimeId} HP={unit?.Snapshot.StartingHealth}->{outcome.FinalHealth}/{unit?.Snapshot.MaximumHealth} cell={unit?.CellIndex} dead={outcome.Died} retreated={outcome.Retreated} participated={outcome.Participated} commanderAtk/Def={unit?.CommanderAttackMultiplier:0.###}/{unit?.CommanderDefenseMultiplier:0.###} withdrawal={outcome.WithdrawalCampaignTile} retreatFailure={outcome.RetreatFailureReason}");
        }
        foreach (var failure in result.PlacementFailures)
            log.AppendLine($"  placementFailure runtimeId={failure.CampaignRuntimeId} original={failure.OriginalTile} requested={failure.RequestedTile}: {failure.Reason}");
        Debug.Log(log.ToString(), this);
    }

    private BattleState BuildBattleState(EngagementPreview preview)
        => BuildBattleState(preview, preview.RandomSeed, true);

    /// <summary>
    /// Runs one isolated sample through the same state builder, AI and combat resolver used by
    /// AutoResolve.  It deliberately skips commitments, events, result application and all
    /// campaign/commander mutation.
    /// </summary>
    public bool TrySimulateForecastSample(EngagementPreview preview, int seed, out BattleResult result)
    {
        result = null;
        if (preview == null || !preview.IsValid || !ReferenceEquals(preview, pendingPreview) || IsBattleActive)
            return false;
        var state = BuildBattleState(preview, seed, false);
        if (state == null) return false;
        result = SimulateBattle(state, true, false);
        return result != null && result.ResolutionType != BattleResolutionType.Invalid;
    }

    public int ForecastSampleCount => Mathf.Clamp(ruleset != null ? ruleset.autoResolveForecastSamples : 50, 10, 200);
    internal float ForecastBudgetMs => Mathf.Max(1f, ruleset != null ? ruleset.autoResolveForecastBudgetMs : 6f);
    internal int ForecastRulesSignature
    {
        get
        {
            unchecked
            {
                int h = 17;
                if (ruleset == null) return h;
                h = h * 31 + ruleset.maxRounds;
                h = h * 31 + (int)ruleset.firstActiveSide;
                h = h * 31 + ruleset.maxInitialUnitsPerSide;
                h = h * 31 + ruleset.deploymentDepthCells;
                h = h * 31 + ruleset.smallBattleRadius;
                h = h * 31 + ruleset.mediumBattleRadius;
                h = h * 31 + ruleset.largeBattleRadius;
                h = h * 31 + ruleset.smallMapMinCells;
                h = h * 31 + ruleset.smallMapMaxCells;
                h = h * 31 + ruleset.mediumMapMinCells;
                h = h * 31 + ruleset.mediumMapMaxCells;
                h = h * 31 + ruleset.largeMapMinCells;
                h = h * 31 + ruleset.largeMapMaxCells;
                h = h * 31 + ruleset.hugeMapMinCells;
                h = h * 31 + ruleset.hugeMapMaxCells;
                h = h * 31 + ruleset.riverEnterCost;
                h = h * 31 + ruleset.uphillCost;
                h = h * 31 + ruleset.cliffDeltaThreshold;
                h = h * 31 + ruleset.forestMoveCostHeavy;
                h = h * 31 + ruleset.forestMoveCostDefault;
                h = h * 31 + ruleset.highGroundAttackMultiplier.GetHashCode();
                h = h * 31 + ruleset.highGroundDefenseMultiplier.GetHashCode();
                h = h * 31 + ruleset.defendMultiplier.GetHashCode();
                h = h * 31 + ruleset.softCoverDefenseMultiplier.GetHashCode();
                h = h * 31 + ruleset.hardCoverDefenseMultiplier.GetHashCode();
                h = h * 31 + ruleset.exposedDefenseMultiplier.GetHashCode();
                h = h * 31 + ruleset.reinforcementRadius;
                h = h * 31 + ruleset.reinforcementStartRound;
                h = h * 31 + ruleset.maxGenerationAttempts;
                h = h * 31 + ruleset.maxAutoResolveCommandsPerRound;
                h = h * 31 + ruleset.maxAutoResolveTotalCommands;
                return h;
            }
        }
    }

    internal bool IsForecastCurrent(EngagementPreview preview) =>
        preview != null && preview.IsValid && ReferenceEquals(preview, pendingPreview) && !IsBattleActive && !IsResolutionInProgress;

    internal IEnumerator SimulateForecastSample(EngagementPreview preview, int seed, Action<BattleResult> completed)
    {
        if (!IsForecastCurrent(preview)) yield break;
        var state = BuildBattleState(preview, seed, false);
        if (state == null) yield break;
        using (var steps = SimulateBattleSteps(state, true, false, completed))
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            double budget = ForecastBudgetMs * (System.Diagnostics.Stopwatch.Frequency / 1000.0);
            while (IsForecastCurrent(preview))
            {
                if (System.Diagnostics.Stopwatch.GetTimestamp() - start >= budget)
                {
                    yield return null;
                    start = System.Diagnostics.Stopwatch.GetTimestamp();
                    continue;
                }
                if (!steps.MoveNext()) yield break;
            }
        }
    }

    private BattleState BuildBattleState(EngagementPreview preview, int randomSeed, bool commitCampaignUnits)
    {
        var units = BattleUnitFactory.CreateStates(preview.AttackerUnits, preview.DefenderUnits);
        BattleUnitFactory.AppendReserves(units, preview.Reinforcements);
        var occupancy = new BattleOccupancy();

        InitializeTacticalCargo(units);

        AutoDeployUnits(preview.Map, units, occupancy, BattleSide.Attacker, DeployLimit(units, BattleSide.Attacker));
        AutoDeployUnits(preview.Map, units, occupancy, BattleSide.Defender, DeployLimit(units, BattleSide.Defender));

        var reinforcementCopies = CloneReinforcements(preview.Reinforcements);
        var session = new BattleSession(
            commitCampaignUnits ? nextBattleId++ : -1,
            preview.Theater,
            preview.PlanetIndex,
            preview.SpaceRegionId,
            preview.AnchorTile,
            ruleset.maxRounds,
            randomSeed,
            preview.Map,
            units,
            preview.Objective,
            reinforcementCopies);
        session.ConfigureSiege(preview.SiegeType, preview.FortificationProfile, CloneFortifications(preview.Fortifications));

        var commanderService = commitCampaignUnits
            ? MilitaryCommanderAssignmentService.GetOrCreate()
            : MilitaryCommanderAssignmentService.Instance;
        for (int i = 0; i < units.Count; i++)
        {
            int runtimeId = units[i].Snapshot.CampaignRuntimeId;
            var commanderAssignments = commitCampaignUnits && commanderService != null
                ? commanderService.GetAssignments(units[i].Snapshot.FormationId) : null;
            units[i].CommanderAttackMultiplier = commanderService == null ? 1f : commitCampaignUnits ? commanderService.GetAttackMultiplier(units[i].Snapshot.FormationId, units[i].Domain) : commanderService.GetAttackMultiplierReadOnly(units[i].Snapshot.FormationId, units[i].Domain);
            units[i].CommanderDefenseMultiplier = commanderService == null ? 1f : commitCampaignUnits ? commanderService.GetDefenseMultiplier(units[i].Snapshot.FormationId, units[i].Domain) : commanderService.GetDefenseMultiplierReadOnly(units[i].Snapshot.FormationId, units[i].Domain);
            if (!commitCampaignUnits) continue;

            var sourceUnit = units[i].Snapshot.SourceUnit;
            int transportRuntimeId = sourceUnit != null
                && sourceUnit.IsTransported
                && sourceUnit.TransportingUnit != null
                && sourceUnit.TransportingUnit.gameObject != null
                ? sourceUnit.TransportingUnit.gameObject.GetRuntimeId()
                : -1;
            if (!commitments.TryCommit(new BattleCommitment
            {
                CampaignRuntimeId = runtimeId,
                FormationId = units[i].Snapshot.FormationId,
                BattleId = session.BattleId,
                Theater = preview.Theater,
                CarrierOrTransportRuntimeId = transportRuntimeId,
                CommanderAssignmentId = commanderAssignments != null && commanderAssignments.Count > 0 ? commanderAssignments[0].AssignmentId : null,
                CampaignTurn = GameManager.Instance != null ? GameManager.Instance.currentTurn : 0,
            }))
            { commitments.ReleaseBattle(session.BattleId); return null; }
        }

        var movementService = new BattleMovementService(new BattlePathfinder(ruleset));
        var retreatService = new BattleRetreatService(new BattlePathfinder(ruleset));
        var resolver = new BattleCombatResolver(ruleset);
        var detectionService = new BattleDetectionService();
        var commandExecutor = new BattleCommandExecutor(movementService, resolver, new BattleLineOfSight(), detectionService);
        BattleReplayLog replayLog = null;
        if (commitCampaignUnits)
        {
            replayLog = new BattleReplayLog { BattleId = session.BattleId, Seed = session.RandomSeed, Theater = session.Theater };
            for (int i = 0; i < units.Count; i++)
                replayLog.InitialParticipantRuntimeIds.Add(units[i].Snapshot.CampaignRuntimeId);
        }

        return new BattleState
        {
            Session = session,
            Occupancy = occupancy,
            MovementService = movementService,
            RetreatService = retreatService,
            CombatResolver = resolver,
            CommandExecutor = commandExecutor,
            DetectionService = detectionService,
            ReplayLog = replayLog,
            TurnController = new BattleTurnController(ruleset),
            AiController = new BattleAIController(movementService, detectionService),
        };
    }

    private static List<BattleReinforcementGroup> CloneReinforcements(IReadOnlyList<BattleReinforcementGroup> source)
    {
        var copies = new List<BattleReinforcementGroup>();
        if (source == null) return copies;
        for (int i = 0; i < source.Count; i++)
        {
            var g = source[i]; if (g == null) continue;
            var copy = new BattleReinforcementGroup {
                ReinforcementGroupId=g.ReinforcementGroupId, FormationId=g.FormationId, Side=g.Side,
                Theater=g.Theater, OriginCampaignTile=g.OriginCampaignTile, EntryCellIndex=g.EntryCellIndex,
                AvailableFromRound=g.AvailableFromRound, OriginSpaceRegion=g.OriginSpaceRegion, Domain=g.Domain,
                EntryMethod=g.EntryMethod, IsEligible=g.IsEligible, StrategicDistance=g.StrategicDistance,
                EligibilityReason=g.EligibilityReason, DelayReason=g.DelayReason
            };
            copy.EntryCellIndices.AddRange(g.EntryCellIndices); copy.Units.AddRange(g.Units); copies.Add(copy);
        }
        return copies;
    }

    private static List<BattleFortificationState> CloneFortifications(IReadOnlyList<BattleFortificationState> source)
    {
        var copies = new List<BattleFortificationState>();
        if (source == null) return copies;
        for (int i=0;i<source.Count;i++) { var f=source[i]; if(f==null)continue; copies.Add(new BattleFortificationState {
            StructureId=f.StructureId, Kind=f.Kind, CellIndex=f.CellIndex, CellA=f.CellA, CellB=f.CellB,
            CurrentHitPoints=f.CurrentHitPoints, MaxHitPoints=f.MaxHitPoints, Defense=f.Defense, IsBreached=f.IsBreached }); }
        return copies;
    }

    private static void ConfigureSiege(EngagementPreview preview)
    {
        if (preview == null || preview.Theater == BattleTheater.DeepSpace || preview.DefenderUnits.Count == 0) return;
        var ts = TileSystem.GetForPlanet(preview.PlanetIndex) ?? TileSystem.Instance;
        var tile = ts?.GetTileData(preview.AnchorTile);
        City city = tile?.controllingCity;
        if (city != null && city.centerTileIndex == preview.AnchorTile)
        {
            preview.FortificationProfile = BattleSiegeResolver.SelectCityProfile(city.GetBuildings());
            preview.SiegeType = preview.FortificationProfile == null
                ? BattleSiegeType.Settlement : BattleSiegeType.FortifiedSettlement;
        }
        else
        {
            var improvement = tile?.improvement as ImprovementData;
            preview.FortificationProfile = BattleSiegeResolver.SelectFortProfile(improvement);
            if (preview.FortificationProfile != null) preview.SiegeType = BattleSiegeType.Fort;
        }
        if (preview.SiegeType == BattleSiegeType.None) return;
        preview.Fortifications.Clear();
        preview.Fortifications.AddRange(BattleSiegeLayoutBuilder.Apply(preview.Map, preview.SiegeType,
            preview.FortificationProfile, ref preview.Objective));
    }

    private static void InitializeTacticalCargo(List<BattleUnitState> units)
    {
        var byCampaignUnit = new Dictionary<CombatUnit, BattleUnitState>();
        for (int i = 0; i < units.Count; i++)
            if (units[i]?.Snapshot?.SourceUnit != null)
                byCampaignUnit[units[i].Snapshot.SourceUnit] = units[i];

        for (int i = 0; i < units.Count; i++)
        {
            var cargo = units[i];
            var source = cargo?.Snapshot?.SourceUnit;
            if (source == null || !source.IsTransported || source.TransportingUnit == null
                || !byCampaignUnit.TryGetValue(source.TransportingUnit, out var host))
                continue;
            cargo.IsEmbarked = true;
            cargo.CarrierOrTransportBattleUnitId = host.UnitId;
            cargo.CellIndex = -1;
            if (!host.EmbarkedBattleUnitIds.Contains(cargo.UnitId))
                host.EmbarkedBattleUnitIds.Add(cargo.UnitId);
        }
    }

    private BattleResult SimulateBattle(BattleState state, bool wasAutoResolved, bool raiseEvents = true)
    {
        BattleResult result = null;
        using (var steps = SimulateBattleSteps(state, wasAutoResolved, raiseEvents, value => result = value))
            while (steps.MoveNext()) { }
        return result;
    }

    private IEnumerator<object> SimulateBattleSteps(BattleState state, bool wasAutoResolved, bool raiseEvents, Action<BattleResult> completed)
    {
        var session = state.Session;
        var turns = state.TurnController;
        var ai = state.AiController;

        turns.BeginBattle(session);
        turns.BeginRound(session);

        int totalCommands = 0;
        var reinforcements = new BattleReinforcementController();
        var status = new BattleStatusService();
        Action<BattleCommand> recordCommand = raiseEvents
            ? command => state.ReplayLog.Commands.Add(BattleCommandRecord.From(session, command))
            : null;

        while (true)
        {
            if (raiseEvents) RaiseBattleRoundStarted(session.CurrentRound);
            for (int sideStep = 0; sideStep < 2; sideStep++)
            {
                if (raiseEvents) RaiseBattleSideTurnStarted(session.ActiveSide);
                foreach (int executed in ai.ExecuteSideSteps(session, state.CommandExecutor, state.Occupancy,
                    ruleset.maxAutoResolveCommandsPerRound, recordCommand))
                {
                    totalCommands += executed;
                    yield return null;
                }
                if (totalCommands > ruleset.maxAutoResolveTotalCommands)
                    break;

                var winner = TryResolveWinner(session, allowObjectiveVictory: false);
                if (winner.HasValue)
                {
                    completed(BuildResult(session, winner.Value, wasAutoResolved));
                    yield break;
                }

                turns.EndCurrentSide(session);
                yield return null;
            }

            if (totalCommands > ruleset.maxAutoResolveTotalCommands)
            {
                completed(BuildResult(session, BattleSide.Defender, true, BattleResolutionType.Invalid));
                yield break;
            }

            status.ProcessRoundEnd(session, state.Occupancy);
            state.DetectionService.Update(session, BattleSide.Attacker);
            state.DetectionService.Update(session, BattleSide.Defender);

            var roundEndWinner = TryResolveWinner(session, allowObjectiveVictory: true);
            if (roundEndWinner.HasValue)
            {
                completed(BuildResult(session, roundEndWinner.Value, wasAutoResolved, ReasonFor(session)));
                yield break;
            }

            reinforcements.DeployRoundReinforcements(session, state.Occupancy, session.CurrentRound + 1);

            if (!turns.EndRoundAndAdvance(session))
            {
                completed(BuildResult(session, BattleSide.Defender, wasAutoResolved, BattleResolutionType.DefenderHeld));
                yield break;
            }

            turns.BeginRound(session);
            yield return null;
        }
    }

    private static BattleSide? TryResolveWinner(BattleSession session, bool allowObjectiveVictory)
    {
        bool attackerAlive = CanGoOn(session, BattleSide.Attacker);
        bool defenderAlive = CanGoOn(session, BattleSide.Defender);

        if (!attackerAlive && defenderAlive)
            return BattleSide.Defender;

        if (!defenderAlive && attackerAlive)
            return BattleSide.Attacker;

        if (!attackerAlive && !defenderAlive)
            return BattleSide.Defender;

        if (allowObjectiveVictory)
        {
            session.ObjectiveHeldRounds = AttackersHoldObjective(session) ? session.ObjectiveHeldRounds + 1 : 0;
            if (session.ObjectiveHeldRounds >= RoundsToTakeObjective) return BattleSide.Attacker;
        }

        return null;
    }

    private const int RoundsToTakeObjective = 2;

    /// <summary>A side fights on while somebody of it is on the field. Help that is still on the way does not save an army that is already beaten.</summary>
    private static bool CanGoOn(BattleSession session, BattleSide side)
    {
        bool waiting = false, fought = false;
        for (int i = 0; i < session.Units.Count; i++)
        {
            var u = session.Units[i];
            if (u == null || u.Side != side) continue;
            bool inReserve = u.IsReserve && !u.HasEnteredBattle;
            if (!inReserve) fought = true;
            if (u.IsDead || u.HasRetreated || u.CurrentHealth <= 0) continue;
            if (!inReserve) return true;
            waiting = true;
        }
        return waiting && !fought;
    }

    /// <summary>Only places that are besieged have something to take. In the open field a battle goes on until one side is beaten.</summary>
    private static bool AttackersHoldObjective(BattleSession session)
    {
        if (session.SiegeType == BattleSiegeType.None || session.Objective.CellIndex < 0) return false;
        bool held = false;
        for (int i = 0; i < session.Units.Count; i++)
        {
            var u = session.Units[i];
            if (u == null || u.IsDead || u.HasRetreated || u.IsReserve || u.IsEmbarked || u.CurrentHealth <= 0 || u.CellIndex < 0) continue;
            if (u.Side == BattleSide.Attacker) held |= u.CellIndex == session.Objective.CellIndex && CanCaptureObjective(u, session.Objective.Type, session.Theater);
            else if (session.MapDistance(u.CellIndex, session.Objective.CellIndex) <= 1) return false;
        }
        return held;
    }

    private static BattleResolutionType ReasonFor(BattleSession session) => session.ObjectiveHeldRounds >= RoundsToTakeObjective
        ? BattleResolutionType.ObjectiveCaptured : BattleResolutionType.Elimination;

    private static bool CanCaptureObjective(BattleUnitState unit, BattleObjectiveType objectiveType, BattleTheater theater)
    {
        if (unit == null)
            return false;
        return objectiveType switch
        {
            BattleObjectiveType.LandControl => unit.Domain == BattleDomain.Land,
            BattleObjectiveType.PortCapture => unit.Domain == BattleDomain.Land,
            BattleObjectiveType.Beachhead => unit.Domain == BattleDomain.Land,
            BattleObjectiveType.SettlementCapture => unit.Domain == BattleDomain.Land,
            BattleObjectiveType.StrongholdCapture => unit.Domain == BattleDomain.Land,
            BattleObjectiveType.NavalControl => unit.Domain == BattleDomain.NavalSurface,
            BattleObjectiveType.RegionControl => theater == BattleTheater.DeepSpace
                ? unit.Domain == BattleDomain.Space
                : theater == BattleTheater.Underwater
                    ? unit.Domain == BattleDomain.Underwater
                    : unit.Domain == BattleDomain.Land || unit.Domain == BattleDomain.NavalSurface,
            BattleObjectiveType.Escape => false,
            BattleObjectiveType.Elimination => false,
            _ => false,
        };
    }

    private void AwardCommanderExperience(BattleResult result)
    {
        if (ActiveBattle == null || result == null)
            return;

        var awardedFormations = new HashSet<string>();
        var commanderService = MilitaryCommanderAssignmentService.GetOrCreate();
        if (commanderService == null) return;
        for (int i = 0; i < ActiveBattle.Units.Count; i++)
        {
            var unit = ActiveBattle.Units[i];
            string formationId = unit?.Snapshot?.FormationId;
            if (string.IsNullOrEmpty(formationId) || !awardedFormations.Add(formationId))
                continue;

            int experience = unit.Side == result.WinningSide ? 20 : 8;
            if (unit.IsDead)
                experience = 4;
            int total=0, casualties=0; bool participated=false, retreated=false;
            for (int u=0;u<ActiveBattle.Units.Count;u++)
            {
                var member=ActiveBattle.Units[u]; if (member?.Snapshot?.FormationId!=formationId) continue;
                total++; if (member.IsDead || member.CurrentHealth<=0) casualties++; participated|=member.HasEnteredBattle; retreated|=member.HasRetreated;
            }
            var assignmentSnapshot=new List<(MilitaryCommanderAssignment assignment, BattleCommanderStatus before)>();
            foreach (var assignment in commanderService.GetAssignments(formationId)) assignmentSnapshot.Add((assignment,assignment.Status));
            commanderService.AwardBattleExperience(formationId, experience);
            int enemyCivId = -1;
            var enemy = unit.Side == BattleSide.Attacker ? pendingPreview?.Defender?.owner : pendingPreview?.Attacker?.owner;
            if (enemy != null && CivilizationManager.Instance != null)
                enemyCivId = CivilizationManager.Instance.GetCivIndex(enemy);
            int fateRoll=Mathf.FloorToInt(ActiveBattle.Random.NextUnitFloat()*int.MaxValue);
            commanderService.ResolveBattleFate(formationId, total>0?casualties/(float)total:0f, retreated,
                unit.Side!=result.WinningSide, participated, enemyCivId, fateRoll);
            foreach (var entry in assignmentSnapshot) result.CommanderOutcomes.Add(new BattleCommanderOutcome {
                AssignmentId=entry.assignment.AssignmentId, FormationId=formationId, Role=entry.assignment.Role,
                CharacterKind=entry.assignment.CharacterKind, CharacterId=entry.assignment.CharacterId, ExperienceGained=experience,
                Participated=participated, FormationDestroyed=total>0&&casualties==total, FormationRetreated=retreated,
                StatusBefore=entry.before, StatusAfter=entry.assignment.Status });
        }
    }

    private static BattleResult BuildResult(BattleSession session, BattleSide winner, bool wasAutoResolved, BattleResolutionType forcedType = BattleResolutionType.Elimination)
    {
        var result = new BattleResult
        {
            BattleId = session.BattleId,
            WinningSide = winner,
            ResolutionType = forcedType,
            FinalRound = session.CurrentRound,
            WasAutoResolved = wasAutoResolved,
        };

        for (int i = 0; i < session.Units.Count; i++)
        {
            var u = session.Units[i];
            result.UnitOutcomes.Add(new BattleUnitOutcome
            {
                CampaignRuntimeId = u.Snapshot.CampaignRuntimeId,
                Side = u.Side,
                FinalHealth = Mathf.Max(0, u.CurrentHealth),
                Died = u.IsDead || u.CurrentHealth <= 0,
                HasKillerAttribution = u.HasKillerAttribution,
                KillerCampaignRuntimeId = u.KillerCampaignRuntimeId,
                KillerCivilizationMapActorSlot = u.KillerCivilizationMapActorSlot,
                Retreated = u.HasRetreated,
                Participated = u.HasEnteredBattle,
                WithdrawalCampaignTile = u.WithdrawalCampaignTile,
                WithdrawalTacticalExit = u.WithdrawalTacticalExit,
                RetreatPath = new List<int>(u.RetreatPath),
                RetreatFailureReason = u.RetreatFailureReason,
                ExperienceGained = !u.HasEnteredBattle || u.IsDead ? 0 : Mathf.Max(1, u.Snapshot.Level),
                IsEmbarked = u.IsEmbarked,
                CarrierOrTransportCampaignRuntimeId = GetCarrierCampaignRuntimeId(session, u),
                SuggestedCampaignTile = u.Snapshot.StartingCampaignTile,
                SuggestedStackSlot = u.Snapshot.StartingStackSlot,
            });
        }

        return result;
    }

    private static int GetCarrierCampaignRuntimeId(BattleSession session, BattleUnitState unit)
    {
        if (unit == null || !unit.IsEmbarked)
            return -1;
        for (int i = 0; i < session.Units.Count; i++)
            if (session.Units[i]?.UnitId == unit.CarrierOrTransportBattleUnitId)
                return session.Units[i].Snapshot.CampaignRuntimeId;
        return -1;
    }

    private static Vector2 ResolveApproachDirection(EngagementPreview preview)
    {
        if (preview.Theater == BattleTheater.DeepSpace)
        {
            var spaceGrid = SpaceWorldManager.Instance != null ? SpaceWorldManager.Instance.Grid
                : (SpaceCombatManager.Instance != null ? SpaceCombatManager.Instance.spaceGrid : null);
            if (spaceGrid == null || preview.Attacker == null || preview.Defender == null)
                return Vector2.right;
            Vector3 atkSpace = spaceGrid.GetWorldPosition(preview.Attacker.currentSpaceTileIndex);
            Vector3 defSpace = spaceGrid.GetWorldPosition(preview.Defender.currentSpaceTileIndex);
            Vector2 spaceDirection = new Vector2(defSpace.x - atkSpace.x, defSpace.z - atkSpace.z);
            return spaceDirection.sqrMagnitude < 0.0001f ? Vector2.right : spaceDirection.normalized;
        }

        var ts = TileSystem.GetForPlanet(preview.PlanetIndex) ?? TileSystem.Instance;
        if (ts == null || preview.Attacker == null || preview.Defender == null)
            return Vector2.right;

        // Whoever lives in a camp has no tile of its own; the camp has one.
        int from = preview.Attacker.currentTileIndex >= 0 ? preview.Attacker.currentTileIndex : preview.AttackerParty != null ? preview.AttackerParty.CampaignTileIndex : -1;
        int to = preview.Defender.currentTileIndex >= 0 ? preview.Defender.currentTileIndex : preview.DefenderParty != null ? preview.DefenderParty.CampaignTileIndex : preview.AnchorTile;
        if (from < 0 || to < 0) return Vector2.right;
        Vector3 atk = ts.GetTileCenterFlat(from);
        Vector3 def = ts.GetTileCenterFlat(to);
        Vector2 d = new Vector2(def.x - atk.x, def.z - atk.z);
        if (d.sqrMagnitude < 0.0001f)
            return Vector2.right;

        return d.normalized;
    }

    private static void AssignReinforcementEntries(EngagementPreview preview)
    {
        if (preview?.Map == null)
            return;

        var tileSystem = preview.Theater == BattleTheater.DeepSpace ? null : (TileSystem.GetForPlanet(preview.PlanetIndex) ?? TileSystem.Instance);
        for (int groupIndex = 0; groupIndex < preview.Reinforcements.Count; groupIndex++)
        {
            var group = preview.Reinforcements[groupIndex];
            group.EntryCellIndex = -1;
            group.EntryCellIndices.Clear();
            int bestDistance = int.MaxValue;
            for (int cellIndex = 0; cellIndex < preview.Map.Cells.Count; cellIndex++)
            {
                var cell = preview.Map.Cells[cellIndex];
                if (!cell.IsReinforcementEntry || cell.DeploymentOwner != group.Side || !cell.Supports(group.Domain))
                    continue;
                group.EntryCellIndices.Add(cellIndex);

                int distance = tileSystem != null
                    ? tileSystem.GetWrappedHexDistance(group.OriginCampaignTile, cell.CampaignTileIndex)
                    : Mathf.Abs(group.OriginSpaceRegion - cell.CampaignTileIndex);
                if (distance < bestDistance || (distance == bestDistance && cellIndex < group.EntryCellIndex))
                {
                    bestDistance = distance;
                    group.EntryCellIndex = cellIndex;
                }
            }
            group.EntryCellIndices.Sort((a, b) => a.CompareTo(b));
        }
    }

    private static void AutoDeployUnits(BattleMap map, List<BattleUnitState> units, BattleOccupancy occupancy, BattleSide side, int maxInitial)
    {
        int deployed = 0;
        for (int i = 0; i < units.Count && deployed < maxInitial; i++)
        {
            var u = units[i];
            if (u.Side != side || u.IsReserve || u.IsEmbarked)
                continue;

            int slot = FindFreeDeploymentCell(map, occupancy, side, u);
            if (slot < 0 || !occupancy.TryMove(u, slot, map))
            {
                u.IsReserve = true;
                u.HasEnteredBattle = false;
                continue;
            }

            deployed++;
        }

        for (int i = 0; i < units.Count; i++)
        {
            var u = units[i];
            if (u.Side == side && u.CellIndex < 0 && !u.IsEmbarked)
            {
                u.IsReserve = true;
                u.HasEnteredBattle = false;
            }
        }
    }

    private static int FindFreeDeploymentCell(BattleMap map, BattleOccupancy occupancy, BattleSide side, BattleUnitState unit)
    {
        // Form a line facing the enemy: melee takes the front row near the centre line, ranged units stand a row behind.
        Vector2 own = Vector2.zero, enemy = Vector2.zero;
        int ownCount = 0, enemyCount = 0;
        for (int i = 0; i < map.Cells.Count; i++)
        {
            var c = map.Cells[i];
            if (!c.DeploymentOwner.HasValue) continue;
            if (c.DeploymentOwner == side) { own += DeploymentPlanePosition(c); ownCount++; }
            else { enemy += DeploymentPlanePosition(c); enemyCount++; }
        }
        if (ownCount == 0) return -1;
        own /= ownCount;
        Vector2 axis = enemyCount > 0 ? enemy / enemyCount - own : -own;
        axis = axis.sqrMagnitude > .0001f ? axis.normalized : Vector2.right;
        Vector2 lateralAxis = new Vector2(-axis.y, axis.x);

        float front = float.MinValue;
        for (int i = 0; i < map.Cells.Count; i++)
            if (map.Cells[i].DeploymentOwner == side && map.Cells[i].Supports(unit.Domain))
                front = Mathf.Max(front, Vector2.Dot(DeploymentPlanePosition(map.Cells[i]), axis));
        bool ranged = unit.Snapshot?.FindWeapon(true) != null;
        float desired = front - (ranged ? Mathf.Sqrt(3f) : 0f);
        float ownLateral = Vector2.Dot(own, lateralAxis);

        int best = -1;
        float bestCost = float.MaxValue;
        for (int i = 0; i < map.Cells.Count; i++)
        {
            var c = map.Cells[i];
            if (c.DeploymentOwner != side || !c.Supports(unit.Domain) || occupancy.IsOccupied(i, unit.Domain, unit.OccupancyBand))
                continue;
            Vector2 p = DeploymentPlanePosition(c);
            float depth = desired - Vector2.Dot(p, axis);
            // Being too far forward is worse than standing slightly back.
            float cost = (depth < 0f ? -depth * 2f : depth) + Mathf.Abs(Vector2.Dot(p, lateralAxis) - ownLateral) * .35f;
            // Land units start on dry ground while any is left.
            if (unit.Domain == BattleDomain.Land && c.HasRiver) cost += 1000f;
            if (cost < bestCost - .0001f) { bestCost = cost; best = i; }
        }
        return best;
    }

    private static Vector2 DeploymentPlanePosition(BattleCell c) =>
        new Vector2(Mathf.Sqrt(3f) * (c.LocalQ + c.LocalR * .5f), 1.5f * c.LocalR);

    public string CaptureStateJson()
    {
        var save = new BattleSaveMarker
        {
            hasActiveBattle = IsBattleActive, hasPreview = pendingPreview != null, hasResult = pendingResult != null,
            nextBattleId = nextBattleId, interactionMode = (int)GameInteractionStateService.GetOrCreate().Mode,
        };
        if (pendingPreview != null) save.preview = BattlePreviewSaveCodec.Capture(pendingPreview);
        if (ActiveBattleState != null)
        {
            var s = ActiveBattle;
            save.active = new ActiveSessionSave
            {
                battleId = s.BattleId, phase = (int)s.Phase, activeSide = (int)s.ActiveSide, round = s.CurrentRound, objectiveHeld = s.ObjectiveHeldRounds,
                randomState = unchecked((int)s.Random.CaptureState()),
                attackerDeploymentConfirmed = s.IsDeploymentConfirmed(BattleSide.Attacker),
                defenderDeploymentConfirmed = s.IsDeploymentConfirmed(BattleSide.Defender),
                actionLog = new List<string>(ActiveBattleState.ActionLog),
                detection = ActiveBattleState.DetectionService.CaptureState(),
                replay = new List<BattleCommandRecord>(ActiveBattleState.ReplayLog.Commands),
                tacticalMode=(int)(battleInput?.Mode??BattleInteractionMode.Selection), selectedUnit=battleInput?.SelectedUnitId??-1,
                selectedCell=battleInput?.SelectedCellIndex??-1, domainFilter=(int)(battleInput?.DomainFilter??BattleDomain.Land),
            };
            foreach (var u in s.Units)
            {
                var d = new UnitSave { id=u.UnitId, runtimeId=u.Snapshot.CampaignRuntimeId, side=(int)u.Side, health=u.CurrentHealth,
                    formation=u.Snapshot.FormationId, startingTile=u.Snapshot.StartingCampaignTile, startingLayer=(int)u.Snapshot.StartingLayer, startingSlot=u.Snapshot.StartingStackSlot,
                    cell=u.CellIndex, move=u.CurrentMovePoints, actions=u.CurrentActionPoints, reinforcementGroup=u.ReinforcementGroupId,
                    occupancyBand=u.OccupancyBand, depth=(int)u.DepthBand, carrier=u.CarrierOrTransportBattleUnitId,
                    withdrawal=u.WithdrawalCampaignTile, tacticalExit=u.WithdrawalTacticalExit, killerRuntimeId=u.KillerCampaignRuntimeId, killerCivSlot=u.KillerCivilizationMapActorSlot, killerAttributed=u.HasKillerAttribution, moved=u.HasMoved, acted=u.HasActed, defending=u.IsDefending, waiting=u.IsWaiting,
                    waited=u.HasWaitedThisTurn, reserve=u.IsReserve, retreated=u.HasRetreated, dead=u.IsDead, attacked=u.HasAttackedThisTurn,
                    entered=u.HasEnteredBattle, embarked=u.IsEmbarked, countered=u.CounterAttackedThisActivation, revealed=u.RevealedByAttack, firstMelee=u.FirstMeleeBonusUsed, breakthrough=u.BreakthroughUsedThisTurn, postMove=u.PostAttackMoveGranted, concealed=u.IsConcealed, concealBroken=u.ConcealmentBroken, aimReady=u.IsAimReady, sprintCooldown=u.SprintCooldownRemaining,
                    commanderAttack=u.CommanderAttackMultiplier, commanderDefense=u.CommanderDefenseMultiplier };
                d.cargo.AddRange(u.EmbarkedBattleUnitIds); d.ammo.AddRange(u.WeaponAmmo); d.cooldowns.AddRange(u.WeaponCooldowns);
                d.retreatPath.AddRange(u.RetreatPath); d.retreatFailure = u.RetreatFailureReason;
                foreach (var status in u.StatusEffects) d.statuses.Add(new StatusSave { type=(int)status.Type, rounds=status.RemainingRounds, magnitude=status.Magnitude, ticksPerTurn=status.TicksPerTurn, skipNextRoundEnd=status.SkipNextRoundEnd, source=status.Source != null ? status.Source.name : null });
                save.active.units.Add(d);
            }
            foreach (var f in s.Fortifications) save.active.fortifications.Add(new BattleFortificationSaveData
                { id=f.StructureId, kind=(int)f.Kind, cell=f.CellIndex, currentHitPoints=f.CurrentHitPoints,
                  maxHitPoints=f.MaxHitPoints, defense=f.Defense, breached=f.IsBreached });
            foreach (var g in s.Reinforcements) save.active.reinforcements.Add(new ReinforcementSave { id=g.ReinforcementGroupId,
                availableRound=g.AvailableFromRound, distance=g.StrategicDistance, lastAttempt=g.LastEntryAttemptRound, eligible=g.IsEligible,
                eligibility=g.EligibilityReason, delay=g.DelayReason, entryDelay=g.LastEntryDelayReason });
            if (ActiveBattleState.AiController.CurrentPlan != null)
            {
                var p=ActiveBattleState.AiController.CurrentPlan;
                save.active.aiPlan=new PlanSave { side=(int)p.Side, theater=(int)p.Theater, posture=(int)p.Posture,
                    objective=p.ObjectiveCell, focus=p.FocusTargetUnitId, round=p.BuiltRound, activationOrder=new List<int>(p.ActivationOrder) };
            }
        }
        if (pendingResult != null) save.result = CaptureResult(pendingResult);
        return JsonUtility.ToJson(save);
    }

    public void RestoreStateJson(string json)
    {
        if(observedAiRoutine!=null){StopCoroutine(observedAiRoutine);observedAiRoutine=null;}
        GetComponent<BattlePresenter>()?.ResetTransientPresentation();
        if (string.IsNullOrWhiteSpace(json)) throw new ArgumentException("Battle save data is empty.", nameof(json));
        BattleSaveMarker marker;
        try { marker = JsonUtility.FromJson<BattleSaveMarker>(json); }
        catch (Exception ex) { throw new InvalidOperationException("Battle save data is corrupt.", ex); }
        if (marker == null || marker.version < 5 || marker.version > 5)
            throw new InvalidOperationException($"Unsupported tactical battle save version {marker?.version ?? 0}.");
        int restoredNextBattleId = Mathf.Max(1, marker.nextBattleId);
        if (!marker.hasActiveBattle)
            MusicManager.Instance?.RestoreCampaignMusic(GetPlayerParticipant(pendingPreview) ?? CivilizationManager.Instance?.playerCiv);
        pendingPreview = marker.hasPreview ? BattlePreviewSaveCodec.Restore(marker.preview) : null;
        if (marker.hasActiveBattle)
        {
            if (marker.active == null) throw new InvalidOperationException("Active battle payload is missing.");
            if (ActiveBattleState == null)
            {
                if (pendingPreview == null) throw new InvalidOperationException("Cannot restore active battle: campaign participant preview is unavailable.");
                nextBattleId = marker.active.battleId;
                ActiveBattleState = BuildBattleState(pendingPreview);
                if (ActiveBattleState == null || ActiveBattle.BattleId != marker.active.battleId)
                    throw new InvalidOperationException("Active battle services could not be reconstructed.");
            }
            RestoreActive(marker.active);
            battleInput?.SetActive(true);
            battleInput?.RestorePresentationState((BattleInteractionMode)marker.active.tacticalMode, marker.active.selectedUnit,
                marker.active.selectedCell, (BattleDomain)marker.active.domainFilter);
            MusicManager.Instance?.PlayWarPlaylist(GetPlayerParticipant(pendingPreview));
            BattleStarted?.Invoke(ActiveBattle);
        }
        else ActiveBattleState = null;
        nextBattleId = restoredNextBattleId;
        pendingResult = marker.hasResult ? RestoreResult(marker.result) : null;
        GameInteractionStateService.GetOrCreate().SetMode((GameInteractionMode)marker.interactionMode);
        if (!marker.hasActiveBattle && pendingResult != null)
        {
            battleInput?.SetActive(false);
            BattleResultUI.GetOrCreate(this).PresentRestored(pendingResult);
        }
        else if (!marker.hasActiveBattle && pendingPreview != null) BattlePreviewUI.GetOrCreate(this).PresentRestored(pendingPreview);
        NotifyBattleStateChanged();
    }

    private void RestoreActive(ActiveSessionSave saved)
    {
        if (ActiveBattle == null || ActiveBattle.Units.Count != saved.units.Count)
            throw new InvalidOperationException("Active battle participant set does not match the save.");
        var byRuntime = new Dictionary<int, BattleUnitState>();
        foreach (var u in ActiveBattle.Units) byRuntime[u.Snapshot.CampaignRuntimeId] = u;
        foreach (var d in saved.units)
        {
            if (!byRuntime.TryGetValue(d.runtimeId, out var u))
            {
                u=null;
                foreach (var candidate in ActiveBattle.Units)
                    if (candidate?.Snapshot?.FormationId==d.formation && candidate.Snapshot.StartingCampaignTile==d.startingTile
                        && (int)candidate.Snapshot.StartingLayer==d.startingLayer && candidate.Snapshot.StartingStackSlot==d.startingSlot)
                    { if (u!=null) throw new InvalidOperationException($"Stable tactical identity for formation {d.formation} is ambiguous."); u=candidate; }
                if (u==null) throw new InvalidOperationException($"Campaign unit {d.runtimeId} cannot be rebound.");
            }
            ActiveBattleState.Occupancy.Remove(u);
            u.CurrentHealth=d.health; u.CurrentMovePoints=d.move; u.CurrentActionPoints=d.actions; u.ReinforcementGroupId=d.reinforcementGroup;
            u.OccupancyBand=d.occupancyBand; u.DepthBand=(BattleDepthBand)d.depth; u.CarrierOrTransportBattleUnitId=d.carrier;
            u.WithdrawalCampaignTile=d.withdrawal; u.WithdrawalTacticalExit=d.tacticalExit; u.KillerCampaignRuntimeId=d.killerRuntimeId; u.KillerCivilizationMapActorSlot=d.killerAttributed ? d.killerCivSlot : -1; u.HasKillerAttribution=d.killerAttributed; u.HasMoved=d.moved; u.HasActed=d.acted; u.IsDefending=d.defending; u.IsWaiting=d.waiting;
            u.HasWaitedThisTurn=d.waited; u.IsReserve=d.reserve; u.HasRetreated=d.retreated; u.IsDead=d.dead; u.HasAttackedThisTurn=d.attacked;
            u.HasEnteredBattle=d.entered; u.IsEmbarked=d.embarked; u.CounterAttackedThisActivation=d.countered; u.RevealedByAttack=d.revealed; u.FirstMeleeBonusUsed=d.firstMelee; u.BreakthroughUsedThisTurn=d.breakthrough; u.PostAttackMoveGranted=d.postMove; u.IsConcealed=d.concealed; u.ConcealmentBroken=d.concealBroken; u.IsAimReady=d.aimReady; u.SprintCooldownRemaining=d.sprintCooldown;
            u.CommanderAttackMultiplier=d.commanderAttack; u.CommanderDefenseMultiplier=d.commanderDefense;
            u.EmbarkedBattleUnitIds.Clear(); if (d.cargo != null) u.EmbarkedBattleUnitIds.AddRange(d.cargo);
            u.WeaponAmmo.Clear(); if (d.ammo != null) u.WeaponAmmo.AddRange(d.ammo);
            u.WeaponCooldowns.Clear(); if (d.cooldowns != null) u.WeaponCooldowns.AddRange(d.cooldowns); u.CellIndex=-1;
            u.RetreatPath.Clear(); if (d.retreatPath != null) u.RetreatPath.AddRange(d.retreatPath); u.RetreatFailureReason=d.retreatFailure;
            u.StatusEffects.Clear(); if (d.statuses != null) foreach (var status in d.statuses) u.StatusEffects.Add(new BattleStatusEffect { Type=(BattleStatusEffectType)status.type, RemainingRounds=status.rounds, Magnitude=status.magnitude, TicksPerTurn=status.ticksPerTurn, SkipNextRoundEnd=status.skipNextRoundEnd, Source=ResourceCache.FindStatusEffect(status.source) });
            if (d.cell >= 0 && !u.IsReserve && !u.IsEmbarked && !u.IsDead && !ActiveBattleState.Occupancy.TryMove(u, d.cell, ActiveBattle.Map))
                throw new InvalidOperationException($"Saved occupancy for tactical unit {u.UnitId} is invalid.");
        }
        ActiveBattle.RestoreProgress((BattlePhase)saved.phase, (BattleSide)saved.activeSide, saved.round);
        ActiveBattle.ObjectiveHeldRounds = Mathf.Max(0, saved.objectiveHeld);
        if (saved.fortifications != null)
            foreach (var f in saved.fortifications)
            {
                var target = ActiveBattle.GetFortification(f.id);
                if (target == null) continue;
                target.CurrentHitPoints=f.currentHitPoints; target.MaxHitPoints=f.maxHitPoints;
                target.Defense=f.defense; target.IsBreached=f.breached;
            }
        ActiveBattle.SetDeploymentConfirmed(BattleSide.Attacker, saved.attackerDeploymentConfirmed);
        ActiveBattle.SetDeploymentConfirmed(BattleSide.Defender, saved.defenderDeploymentConfirmed);
        ActiveBattle.Random.RestoreState(unchecked((uint)saved.randomState));
        ActiveBattleState.ActionLog.Clear(); if (saved.actionLog != null) ActiveBattleState.ActionLog.AddRange(saved.actionLog);
        ActiveBattleState.DetectionService.RestoreState(saved.detection);
        ActiveBattleState.ReplayLog.Commands.Clear(); if (saved.replay != null) ActiveBattleState.ReplayLog.Commands.AddRange(saved.replay);
        if (saved.reinforcements != null) foreach (var state in saved.reinforcements)
            foreach (var group in ActiveBattle.Reinforcements)
                if (group.ReinforcementGroupId == state.id) { group.AvailableFromRound=state.availableRound; group.StrategicDistance=state.distance;
                    group.LastEntryAttemptRound=state.lastAttempt; group.IsEligible=state.eligible; group.EligibilityReason=state.eligibility;
                    group.DelayReason=state.delay; group.LastEntryDelayReason=state.entryDelay; break; }
        if (saved.aiPlan != null)
        {
            var p=new BattleTacticalPlan { Side=(BattleSide)saved.aiPlan.side, Theater=(BattleTheater)saved.aiPlan.theater,
                Posture=(BattlePlanPosture)saved.aiPlan.posture, ObjectiveCell=saved.aiPlan.objective,
                FocusTargetUnitId=saved.aiPlan.focus, BuiltRound=saved.aiPlan.round };
            if (saved.aiPlan.activationOrder != null) p.ActivationOrder.AddRange(saved.aiPlan.activationOrder);
            ActiveBattleState.AiController.RestorePlan(p);
        }
    }

    private static ResultSave CaptureResult(BattleResult result)
    {
        var s = new ResultSave { battleId=result.BattleId, winningSide=(int)result.WinningSide, resolution=(int)result.ResolutionType, finalRound=result.FinalRound, autoResolved=result.WasAutoResolved, campaignApplied=result.CampaignApplied, playerInvolved=result.WasPlayerInvolved };
        foreach (var u in result.UnitOutcomes) s.units.Add(new ResultUnitSave { runtimeId=u.CampaignRuntimeId, side=(int)u.Side, health=u.FinalHealth,
            withdrawal=u.WithdrawalCampaignTile, xp=u.ExperienceGained, carrier=u.CarrierOrTransportCampaignRuntimeId, tile=u.SuggestedCampaignTile,
            tacticalExit=u.WithdrawalTacticalExit, slot=u.SuggestedStackSlot, killerRuntimeId=u.KillerCampaignRuntimeId, killerCivSlot=u.KillerCivilizationMapActorSlot, killerAttributed=u.HasKillerAttribution, died=u.Died, retreated=u.Retreated, participated=u.Participated, embarked=u.IsEmbarked,
            retreatPath=new List<int>(u.RetreatPath), retreatFailure=u.RetreatFailureReason });
        foreach (var f in result.PlacementFailures) s.placementFailures.Add(new PlacementFailureSave { runtimeId=f.CampaignRuntimeId,
            side=(int)f.Side, originalTile=f.OriginalTile, requestedTile=f.RequestedTile, deepSpace=f.IsDeepSpace, reason=f.Reason });
        foreach (var c in result.CommanderOutcomes) s.commanders.Add(new CommanderOutcomeSave { assignment=c.AssignmentId,
            formation=c.FormationId, role=(int)c.Role, kind=(int)c.CharacterKind, character=c.CharacterId, xp=c.ExperienceGained,
            before=(int)c.StatusBefore, after=(int)c.StatusAfter, participated=c.Participated, destroyed=c.FormationDestroyed, retreated=c.FormationRetreated });
        return s;
    }
    private static BattleResult RestoreResult(ResultSave saved)
    {
        if (saved == null) throw new InvalidOperationException("Battle result payload is missing.");
        var r = new BattleResult { BattleId=saved.battleId, WinningSide=(BattleSide)saved.winningSide, ResolutionType=(BattleResolutionType)saved.resolution, FinalRound=saved.finalRound, WasAutoResolved=saved.autoResolved, CampaignApplied=saved.campaignApplied, WasPlayerInvolved=saved.playerInvolved };
        foreach (var u in saved.units) r.UnitOutcomes.Add(new BattleUnitOutcome { CampaignRuntimeId=u.runtimeId, Side=(BattleSide)u.side, FinalHealth=u.health,
            WithdrawalCampaignTile=u.withdrawal, ExperienceGained=u.xp, CarrierOrTransportCampaignRuntimeId=u.carrier, SuggestedCampaignTile=u.tile,
            SuggestedStackSlot=u.slot, WithdrawalTacticalExit=u.tacticalExit, HasKillerAttribution=u.killerAttributed, KillerCampaignRuntimeId=u.killerRuntimeId, KillerCivilizationMapActorSlot=u.killerAttributed ? u.killerCivSlot : -1, Died=u.died, Retreated=u.retreated, Participated=u.participated, IsEmbarked=u.embarked,
            RetreatPath=u.retreatPath != null ? new List<int>(u.retreatPath) : new List<int>(), RetreatFailureReason=u.retreatFailure });
        if (saved.placementFailures != null) foreach (var f in saved.placementFailures) r.PlacementFailures.Add(new BattlePlacementFailure {
            CampaignRuntimeId=f.runtimeId, Side=(BattleSide)f.side, OriginalTile=f.originalTile, RequestedTile=f.requestedTile,
            IsDeepSpace=f.deepSpace, Reason=f.reason });
        if (saved.commanders != null) foreach (var c in saved.commanders) r.CommanderOutcomes.Add(new BattleCommanderOutcome {
            AssignmentId=c.assignment, FormationId=c.formation, Role=(CommandRole)c.role, CharacterKind=(CommanderCharacterKind)c.kind,
            CharacterId=c.character, ExperienceGained=c.xp, StatusBefore=(BattleCommanderStatus)c.before, StatusAfter=(BattleCommanderStatus)c.after,
            Participated=c.participated, FormationDestroyed=c.destroyed, FormationRetreated=c.retreated });
        return r;
    }

    public static BattleManager GetOrCreate()
    {
        if (Instance != null)
            return Instance;

        var existing = FindAnyObjectByType<BattleManager>();
        if (existing != null)
            return existing;

        var go = new GameObject("BattleManager");
        return go.AddComponent<BattleManager>();
    }

    private static void RaiseBattlePreviewOpened(EngagementPreview preview)
    {
        try { GameEventManager.Instance?.RaiseBattlePreviewOpened(preview); } catch { }
    }

    private static void RaiseBattlePreviewClosed()
    {
        try { GameEventManager.Instance?.RaiseBattlePreviewClosed(); } catch { }
    }

    private static void RaiseBattleStarted(BattleSession session)
    {
        try { GameEventManager.Instance?.RaiseBattleStarted(session.BattleId); } catch { }
    }

    private static void RaiseBattleResolved(BattleResult result)
    {
        try { GameEventManager.Instance?.RaiseBattleResolved(result.BattleId, result.ResolutionType, result.WinningSide); } catch { }
    }

    private static void RaiseBattleClosed()
    {
        try { GameEventManager.Instance?.RaiseBattleClosed(); } catch { }
    }

    private static void RaiseBattleRoundStarted(int round)
    {
        try { GameEventManager.Instance?.RaiseBattleRoundStarted(round); } catch { }
    }

    private static void RaiseBattleSideTurnStarted(BattleSide side)
    {
        try { GameEventManager.Instance?.RaiseBattleSideTurnStarted(side); } catch { }
    }
}
