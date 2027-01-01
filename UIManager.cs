using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using TMPro;
using UnityEngine.UI;
using UnityEngine.Serialization;
using UnityEngine.SceneManagement;

public class UIManager : MonoBehaviour
{
    private enum ModalKind
    {
        Narrative,
        Selection,
    }

    private sealed class ModalRequest
    {
        public ModalKind kind;
        public string title;
        public string body;
        public Sprite image;
        public string rewardTitle;
        public string rewardBody;
        public Sprite rewardImage;
        public string tag;
        public bool allowClose = true;
        public Action onConfirm;
        public CrisisData crisis;
        public List<MissionData> missions;
        public List<MissionSelectionPopupUI.OptionData> customOptions;
        public List<Action> customActions;
        public bool deferUntilCampaignHud;
        public Civilization notificationCivilization;
    }

    public static UIManager Instance { get; private set; }
    public bool IsBlockingModalVisible => modalVisible;
    public bool CanPresentElectionDecision => !modalVisible && !IsLoadingActive();
    private bool IsElectionDecisionActive => ElectionManager.HasPendingPlayerDefeat ||
        (electionDefeatModal != null && electionDefeatModal.IsVisible);

    [Header("UI Panels")]
    public GameObject notificationPanel;
    public GameObject cityPanel;
    [Tooltip("Canonical authored city screen prefab. City UI Rebuild is the alpha canonical asset.")]
    [SerializeField] private GameObject cityPanelPrefab;
    public GameObject techPanel;
    public GameObject culturePanel;
    public GameObject herdPanel;
    [SerializeField] private GameObject bandPanel;
    [Tooltip("Canonical authored Band management panel prefab.")]
    [SerializeField] private GameObject bandPanelPrefab;
    public GameObject governmentPanel;
    public GameObject religionPanel;
    public GameObject tradePanel;
    [Header("Trade UI")]
    public UnityEngine.UI.Button tradeButton; // Optional: main trade button on player UI
    public GameObject diplomacyPanel;
    [SerializeField] private GameObject diplomacyPanelPrefab;
    public GameObject equipmentPanel;
    public GameObject militaryPanel;
    public GameObject unitInfoPanel;
    public GameObject pauseMenuPanel;
    [FormerlySerializedAs("playerUI")]
    public GameObject gameplayHudRoot;
    public SpaceMapUI spaceMapUI;

    [Header("Research Completion UI")]
    [SerializeField] private ResearchPopupUI researchPopupPrefab;
    private ResearchPopupUI researchPopupInstance;

    [Header("Mission and Crisis UI")]
    public MissionNarrativePopupUI missionNarrativePopupPrefab;
    public MissionSelectionPopupUI missionSelectionPopupPrefab;
    [Tooltip("Used only when the HUD does not already contain a crisis tracker.")]
    [SerializeField] private CrisisMissionTrackerUI crisisMissionTrackerPrefab;

    [Header("UI Audio")]
    [Tooltip("Click sound played for all UI Buttons.")]
    public AudioClip uiClickClip;
    [Range(0f,1f)] public float uiClickVolume = 1f;
    private AudioSource uiAudioSource;
    private readonly HashSet<Button> wiredButtons = new HashSet<Button>();
    private readonly HashSet<Toggle> wiredToggles = new HashSet<Toggle>();
    private readonly HashSet<Dropdown> wiredDropdowns = new HashSet<Dropdown>();
    private readonly HashSet<TMPro.TMP_Dropdown> wiredTMPDropdowns = new HashSet<TMPro.TMP_Dropdown>();
    private readonly HashSet<Slider> wiredSliders = new HashSet<Slider>();

    [Header("Notification Settings")]
    public float notificationDuration = 3f;
    private Coroutine notificationCoroutine;
    private struct PendingNotification
    {
        public string message;
        public Sprite icon;
        public Civilization civilization;
        public bool worldEvent;
    }
    private readonly Queue<PendingNotification> _pendingNotifications = new Queue<PendingNotification>();
    private Image notificationIcon;
    private RectTransform notificationMessageRect;
    private Vector2 notificationMessageOffsetMin;
    private BatchThreeUIAssets batchThreeAssets;
    private ElectionDefeatModalUI electionDefeatModal;
    private NaturalDisasterManager subscribedDisasterManager;
    private AncientRuinsManager subscribedRuinsManager;
    private readonly List<KeyValuePair<BaseUnit, int>> disasterUnitHealth = new List<KeyValuePair<BaseUnit, int>>();
    private bool _wasLoadingLastFrame = false;

    private Dictionary<string, GameObject> panelDict;
    private string activePanelName;
    private bool campaignPresentationSuppressed;
    private bool restoreUnitAfterPanel;
    private bool restoreUnitAfterContext;
    private bool contextualUnitHidden;
    public static int EscapeHandledFrame => InputManager.EscapeHandledFrame;
    public bool BlocksCampaignInput => IsLoadingActive() || modalVisible || IsElectionDecisionActive ||
        (GameInteractionStateService.Instance != null && !GameInteractionStateService.Instance.IsCampaignInteractive) ||
        tacticalHudSuppressed || IsAnyHudHidingPanelOpen() || SpaceMapUI.AnyVisible ||
        (pauseMenuPanel != null && pauseMenuPanel.activeInHierarchy) ||
        (PauseMenuManager.Instance != null && PauseMenuManager.Instance.IsPaused) ||
        (GameManager.Instance != null && (GameManager.Instance.gamePaused || GameManager.Instance.IsMatchConcluded));
    private CrisisManager subscribedCrisisManager;
    private TurnManager subscribedTurnManager;
    private readonly Queue<ModalRequest> modalQueue = new Queue<ModalRequest>();
    private bool modalVisible;
    private MinimapUI cachedMinimapUI;
    private bool handlingSelectionReminder;
    private CrisisData pendingSelectionCrisis;
    private MissionNarrativePopupUI narrativePopupInstance;
    private MissionSelectionPopupUI selectionPopupInstance;
    private Coroutine modalWatchdog;
    private Canvas rootCanvas;
    private GameObject rootObject;
    private GameObject backdropObject;
    private GameObject narrativePanel;
    private Image narrativeImage;
    private TextMeshProUGUI narrativeTitle;
    private TextMeshProUGUI narrativeBody;
    private Button narrativeCloseButton;
    private TextMeshProUGUI narrativeCloseText;
    private Action narrativeCloseAction;
    private GameObject selectionPanel;
    private TextMeshProUGUI selectionTitle;
    private TextMeshProUGUI selectionSubtitle;
    private Transform selectionGrid;
    private Button selectionCloseButton;
    private TextMeshProUGUI selectionCloseText;
    private TMP_FontAsset defaultFont;
    private CrisisMissionTrackerUI crisisMissionTrackerUI;
    private bool crisisTrackerResolved;
    private LegacyTrackerUI legacyTrackerUI;
    private bool startupMissionCrisisViewsHidden;

    private static readonly HashSet<string> fullscreenHudHidingPanels = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "TechPanel",
        "CulturePanel",
        "GovernmentPanel",
        "ReligionPanel",
        "TradePanel",
        "DiplomacyPanel",
        "EquipmentPanel",
        "MilitaryPanel",
        "PoliticalAffairsPanel"
    };


    private void LogMissionSelectionBlocked(string context, CrisisData crisis, List<MissionData> missions = null)
    {
        // Diagnostic logging removed — this fires frequently during normal gameplay.
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Instance.AdoptSceneReferences(this);
            Destroy(gameObject);
            return;
        }
        UIManager.Instance = this;
        EnsureResearchPopup();
        batchThreeAssets = Resources.Load<BatchThreeUIAssets>("MenuUI/Batch Three UI Assets");
        if (batchThreeAssets == null)
            Debug.LogError("[UIManager] Batch Three UI Assets are missing.");
        electionDefeatModal = FindAnyObjectByType<ElectionDefeatModalUI>(FindObjectsInactive.Include);
        if (electionDefeatModal == null)
            electionDefeatModal = ElectionDefeatModalUI.CreateRuntime(transform, batchThreeAssets);
        if (GetComponent<ArmyTransferPanel>() == null)
            gameObject.AddComponent<ArmyTransferPanel>();
        if (cityPanel == null && cityPanelPrefab != null)
        {
            cityPanel = Instantiate(cityPanelPrefab, transform);
            cityPanel.name = "City Panel";
            cityPanel.SetActive(false);
        }
        if (bandPanel == null && bandPanelPrefab != null)
        {
            bandPanel = Instantiate(bandPanelPrefab, transform);
            bandPanel.name = "Band Panel";
            bandPanel.SetActive(false);
        }
        if (diplomacyPanel == null && diplomacyPanelPrefab != null)
        {
            diplomacyPanel = Instantiate(diplomacyPanelPrefab, transform);
            diplomacyPanel.name = "Diplomacy Panel";
            diplomacyPanel.SetActive(false);
        }
        transform.SetParent(null, true);
        DontDestroyOnLoad(gameObject);
        defaultFont = TMP_Settings.defaultFontAsset;
        RebuildPanelRegistry();
        SceneManager.sceneLoaded += OnSceneLoaded;
        HideAllPanels();

        // Keep Gameplay HUD active - it should be visible at game start (unless loading is active)
        if (gameplayHudRoot != null && !IsLoadingActive())
            gameplayHudRoot.SetActive(true);

        // Ensure the Unit Info panel is visible at startup by default (it will be hidden
        // automatically when other top-level panels are shown via ShowPanel()). Only
        // enable it if loading is not active.
        if (unitInfoPanel != null && !IsLoadingActive() && UnitSelectionManager.Instance != null && UnitSelectionManager.Instance.HasSelectedUnit())
        {
            unitInfoPanel.SetActive(true);
            WireUIInteractions(unitInfoPanel);
        }

        // Ensure we have an AudioSource for UI sounds
        uiAudioSource = GetComponent<AudioSource>();
        if (uiAudioSource == null)
            uiAudioSource = gameObject.AddComponent<AudioSource>();
        uiAudioSource.playOnAwake = false;
        uiAudioSource.spatialBlend = 0f;

        // Wire click sounds for all known panels/buttons
    WireAllPanelsForClickSound();

        // Subscribe to TradeManager events if available
        if (TradeManager.Instance != null)
        {
            TradeManager.Instance.OnGlobalTradeEnabled += HandleGlobalTradeEnabled;
            TradeManager.Instance.OnCivilizationTradeEnabled += HandleCivilizationTradeEnabled;
        }

        TrySubscribeMissionCrisisUi();
        TrySubscribeWorldNotifications();
        EnsureCrisisMissionTrackerUi();
        EnsureLegacyTrackerUi();
    }

    void OnDestroy()
    {
        if (Instance == this)
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            Instance = null;
        }
        if (TradeManager.Instance != null)
        {
            TradeManager.Instance.OnGlobalTradeEnabled -= HandleGlobalTradeEnabled;
            TradeManager.Instance.OnCivilizationTradeEnabled -= HandleCivilizationTradeEnabled;
        }

        UnsubscribeMissionCrisisUi();
        UnsubscribeWorldNotifications();
    }
    
    /// <summary>
    /// Check if any loading panel is currently active or minimap generation is in progress
    /// </summary>
    private bool IsLoadingActive()
    {
        if (LoadingPanelController.Instance != null)
        {
            if (LoadingPanelController.Instance.IsUiBlocked)
                return true;
        }
        
        // NOTE: Minimap pre-generation check was removed here.
        // In deferred/event-driven minimap mode, MinimapsPreGenerated stays false
        // indefinitely, which was blocking ALL gameplay UI (unit panels, city panels,
        // notifications, etc.) even after the game was fully playable.
        // The loading panel check above is sufficient.
        
        return false;
    }

    /// <summary>
    /// Show a panel by name (e.g. "CityPanel"). Hides all others first.
    /// </summary>
    public void ShowPanel(string name)
    {
        TryShowPanel(name);
    }

    public bool TryShowPanel(string name)
    {
        var panel = GetPanel(name);
        if (panel == null)
        {
            Debug.LogWarning($"[UIManager] Cannot open unregistered or missing panel '{name}'.");
            return false;
        }
        if (IsLoadingActive() || modalVisible || IsElectionDecisionActive || tacticalHudSuppressed ||
            ConfirmationDialogService.IsVisible ||
            (GameInteractionStateService.Instance != null && !GameInteractionStateService.Instance.IsCampaignInteractive) ||
            SpaceMapUI.AnyVisible || (GameManager.Instance != null && GameManager.Instance.IsMatchConcluded) ||
            (PauseMenuManager.Instance != null && PauseMenuManager.Instance.IsPaused &&
                !string.Equals(name, "PauseMenuPanel", StringComparison.OrdinalIgnoreCase)))
            return false;

        var diplomacy = diplomacyPanel != null ? diplomacyPanel.GetComponentInChildren<DiplomacyUI>(true) : null;
        if (panel != diplomacyPanel && diplomacyPanel != null && diplomacyPanel.activeInHierarchy &&
            diplomacy != null && diplomacy.RequiresProposalResponse)
        {
            ShowNotification("Accept or reject the incoming proposal before opening another panel.");
            return false;
        }
        bool overlay = panel == notificationPanel || panel == gameplayHudRoot ||
            string.Equals(name, "VictoryProgressPanel", StringComparison.OrdinalIgnoreCase);
        if (!overlay)
        {
            if (!ShouldHideHudForPanel(name) && panel != unitInfoPanel && !contextualUnitHidden &&
                unitInfoPanel != null && unitInfoPanel.activeSelf)
            {
                restoreUnitAfterContext = true;
                contextualUnitHidden = true;
            }
            if (ShouldHideHudForPanel(name) && !campaignPresentationSuppressed)
                CaptureCampaignPresentation();
            foreach (var other in panelDict.Values.Distinct())
                if (other != null && other != panel && other != notificationPanel && other != gameplayHudRoot)
                    other.SetActive(false);
            activePanelName = name;
        }
        panel.SetActive(true);
        WireUIInteractions(panel);
        RefreshUIVisibility();
        return true;
    }

    /// <summary>
    /// Hide a panel by name.
    /// </summary>
    public void HidePanel(string name)
    {
        var panel = GetPanel(name);
        if (panel != null)
            panel.SetActive(false);
        if (string.Equals(name, activePanelName, StringComparison.OrdinalIgnoreCase)) activePanelName = null;
        RefreshUIVisibility();
    }

    /// <summary>
    /// Hide all panels managed by the UIManager.
    /// </summary>
    public void HideAllPanels()
    {
        if (panelDict == null) return;
        foreach (var panel in panelDict.Values.Distinct())
        {
            if (panel != null && panel != gameplayHudRoot)
                panel.SetActive(false);
        }

        activePanelName = null;
        RefreshUIVisibility();
    }


    /// <summary>Returns the UI to its start-of-game state: all panels closed, HUD and unit info visible.</summary>
    public void ResetPanelsAfterLoading()
    {
        if (panelDict == null) return;
        HideAllPanels();
        RefreshUIVisibility();
    }

    private bool ShouldHideHudForPanel(string panelName)
    {
        return !string.IsNullOrWhiteSpace(panelName) && fullscreenHudHidingPanels.Contains(panelName);
    }

    private void SetGameplayHudVisible(bool visible)
    {
        if (gameplayHudRoot == null)
            return;

        if (IsLoadingActive())
        {
            gameplayHudRoot.SetActive(false);
            return;
        }

        if (gameplayHudRoot.activeSelf != visible)
            gameplayHudRoot.SetActive(visible);
    }

    private bool IsAnyHudHidingPanelOpen()
    {
        if (panelDict == null) return false;
        foreach (var kv in panelDict)
        {
            if (!ShouldHideHudForPanel(kv.Key))
                continue;

            if (kv.Value != null && kv.Value.activeInHierarchy)
                return true;
        }

        return false;
    }

    private void SyncGameplayHudVisibilityForOpenPanels()
    {
        RefreshUIVisibility();
    }

    /// <summary>
    /// Get a panel GameObject by name.
    /// </summary>
    public GameObject GetPanel(string name)
    {
        return !string.IsNullOrWhiteSpace(name) && panelDict != null &&
            panelDict.TryGetValue(name, out var panel) ? panel : null;
    }

    /// <summary>Registers a managed panel under a case-insensitive name.</summary>
    public void RegisterPanel(string name, GameObject panel)
    {
        if (string.IsNullOrEmpty(name) || panel == null || panelDict == null) return;
        panelDict[name] = panel;
    }

    private void RebuildPanelRegistry()
    {
        var liveRegistrations = panelDict?.Where(item => item.Value != null).ToArray();
        panelDict = new Dictionary<string, GameObject>(StringComparer.OrdinalIgnoreCase)
        {
            ["NotificationPanel"] = notificationPanel, ["CityPanel"] = cityPanel,
            ["TechPanel"] = techPanel, ["CulturePanel"] = culturePanel,
            ["ReligionPanel"] = religionPanel, ["TradePanel"] = tradePanel,
            ["DiplomacyPanel"] = diplomacyPanel, ["EquipmentPanel"] = equipmentPanel,
            ["MilitaryPanel"] = militaryPanel, ["UnitInfoPanel"] = unitInfoPanel,
            ["HerdPanel"] = herdPanel, ["BandPanel"] = bandPanel,
            ["GovernmentPanel"] = governmentPanel, ["PoliticalAffairsPanel"] = governmentPanel,
            ["PauseMenuPanel"] = pauseMenuPanel, ["gameplayHudRoot"] = gameplayHudRoot
        };
        if (liveRegistrations != null)
            foreach (var item in liveRegistrations)
                if (!panelDict.ContainsKey(item.Key)) panelDict[item.Key] = item.Value;
    }

    private void AdoptSceneReferences(UIManager source)
    {
        foreach (var panel in new[] { source.notificationPanel, source.cityPanel, source.techPanel, source.culturePanel,
            source.herdPanel, source.bandPanel, source.governmentPanel, source.religionPanel, source.tradePanel,
            source.diplomacyPanel, source.equipmentPanel, source.militaryPanel, source.unitInfoPanel,
            source.gameplayHudRoot, source.pauseMenuPanel }.Where(panel => panel != null).Distinct())
            if (panel.transform != source.transform && panel.transform.IsChildOf(source.transform))
                panel.transform.SetParent(transform, true);
        if (source.notificationPanel != null) notificationPanel = source.notificationPanel;
        if (source.cityPanel != null) cityPanel = source.cityPanel;
        if (source.techPanel != null) techPanel = source.techPanel;
        if (source.culturePanel != null) culturePanel = source.culturePanel;
        if (source.herdPanel != null) herdPanel = source.herdPanel;
        if (source.bandPanel != null) bandPanel = source.bandPanel;
        if (source.governmentPanel != null) governmentPanel = source.governmentPanel;
        if (source.religionPanel != null) religionPanel = source.religionPanel;
        if (source.tradePanel != null) tradePanel = source.tradePanel;
        if (source.diplomacyPanel != null) diplomacyPanel = source.diplomacyPanel;
        if (source.equipmentPanel != null) equipmentPanel = source.equipmentPanel;
        if (source.militaryPanel != null) militaryPanel = source.militaryPanel;
        if (source.unitInfoPanel != null) unitInfoPanel = source.unitInfoPanel;
        if (source.pauseMenuPanel != null) pauseMenuPanel = source.pauseMenuPanel;
        if (source.gameplayHudRoot != null) gameplayHudRoot = source.gameplayHudRoot;
        if (source.tradeButton != null) tradeButton = source.tradeButton;
        if (source.spaceMapUI != null) spaceMapUI = source.spaceMapUI;
        if (source.cityPanelPrefab != null) cityPanelPrefab = source.cityPanelPrefab;
        if (source.bandPanelPrefab != null) bandPanelPrefab = source.bandPanelPrefab;
        if (source.diplomacyPanelPrefab != null) diplomacyPanelPrefab = source.diplomacyPanelPrefab;
        if (source.researchPopupPrefab != null) researchPopupPrefab = source.researchPopupPrefab;
        if (source.missionNarrativePopupPrefab != null) missionNarrativePopupPrefab = source.missionNarrativePopupPrefab;
        if (source.missionSelectionPopupPrefab != null) missionSelectionPopupPrefab = source.missionSelectionPopupPrefab;
        if (source.crisisMissionTrackerPrefab != null) crisisMissionTrackerPrefab = source.crisisMissionTrackerPrefab;
        EnsureResearchPopup();
        RebuildPanelRegistry();
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        modalQueue.Clear();
        _pendingNotifications.Clear();
        StopModalWatchdog();
        narrativeCloseAction = null;
        if (narrativePopupInstance != null) narrativePopupInstance.Hide();
        if (selectionPopupInstance != null) selectionPopupInstance.Hide();
        if (rootObject != null) rootObject.SetActive(false);
        if (notificationCoroutine != null) StopCoroutine(notificationCoroutine);
        notificationCoroutine = null;
        modalVisible = false;
        pendingSelectionCrisis = null;
        tacticalHudSuppressed = false;
        campaignPresentationSuppressed = false;
        contextualUnitHidden = false;
        activePanelName = null;
        rootCanvas = null;
        cachedMinimapUI = null;
        crisisTrackerResolved = false;
        startupMissionCrisisViewsHidden = false;
        RebindSceneReferences();
    }

    public void RebindSceneReferences()
    {
        EnsureResearchPopup();
        if (techPanel == null) techPanel = FindAnyObjectByType<TechUI>(FindObjectsInactive.Include)?.gameObject;
        if (culturePanel == null) culturePanel = FindAnyObjectByType<CultureUI>(FindObjectsInactive.Include)?.gameObject;
        if (herdPanel == null) herdPanel = FindAnyObjectByType<HerdPanel>(FindObjectsInactive.Include)?.gameObject;
        if (bandPanel == null) bandPanel = FindAnyObjectByType<BandPanel>(FindObjectsInactive.Include)?.gameObject;
        if (governmentPanel == null) governmentPanel = FindAnyObjectByType<GovernmentPanel>(FindObjectsInactive.Include)?.gameObject;
        if (religionPanel == null) religionPanel = FindAnyObjectByType<ReligionUI>(FindObjectsInactive.Include)?.gameObject;
        if (tradePanel == null) tradePanel = FindAnyObjectByType<TradePanel>(FindObjectsInactive.Include)?.gameObject;
        if (diplomacyPanel == null) diplomacyPanel = FindAnyObjectByType<DiplomacyUI>(FindObjectsInactive.Include)?.gameObject;
        if (equipmentPanel == null) equipmentPanel = FindAnyObjectByType<EquipmentManagerPanel>(FindObjectsInactive.Include)?.gameObject;
        if (militaryPanel == null) militaryPanel = FindAnyObjectByType<MilitaryPanel>(FindObjectsInactive.Include)?.gameObject;
        if (unitInfoPanel == null) unitInfoPanel = FindAnyObjectByType<UnitInfoPanel>(FindObjectsInactive.Include)?.gameObject;
        if (gameplayHudRoot == null) gameplayHudRoot = FindAnyObjectByType<HudTopBar>(FindObjectsInactive.Include)?.gameObject;
        cachedMinimapUI = FindAnyObjectByType<MinimapUI>(FindObjectsInactive.Include);
        RebuildPanelRegistry();
        wiredButtons.RemoveWhere(item => item == null);
        wiredToggles.RemoveWhere(item => item == null);
        WireAllPanelsForClickSound();
        RefreshUIVisibility();
    }

    private void EnsureResearchPopup()
    {
        if (researchPopupInstance != null) return;
        researchPopupInstance = FindAnyObjectByType<ResearchPopupUI>(FindObjectsInactive.Include);
        if (researchPopupInstance == null && researchPopupPrefab != null)
            researchPopupInstance = Instantiate(researchPopupPrefab, transform);
        if (researchPopupInstance != null)
            researchPopupInstance.gameObject.SetActive(true);
    }

    public void RefreshUIVisibility()
    {
        bool suppressed = BlocksCampaignInput;
        SetGameplayHudVisible(!suppressed);
        if (cachedMinimapUI == null)
            cachedMinimapUI = FindAnyObjectByType<MinimapUI>(FindObjectsInactive.Include);
        if (suppressed && !campaignPresentationSuppressed)
            CaptureCampaignPresentation();
        // The minimap object stays active: deactivating it would stop its generation coroutines mid-load.
        if (cachedMinimapUI != null) cachedMinimapUI.SetSuppressedByUI(suppressed);
        if (suppressed)
        {
            if (unitInfoPanel != null) unitInfoPanel.SetActive(false);
        }
        else if (campaignPresentationSuppressed)
        {
            if (unitInfoPanel != null) unitInfoPanel.SetActive(restoreUnitAfterPanel &&
                UnitSelectionManager.Instance != null && UnitSelectionManager.Instance.HasSelectedUnit() &&
                (GetPanel(activePanelName) == null || GetPanel(activePanelName) == unitInfoPanel));
        }
        if (!suppressed && contextualUnitHidden &&
            (GetPanel(activePanelName) == null || !GetPanel(activePanelName).activeInHierarchy || GetPanel(activePanelName) == unitInfoPanel))
        {
            if (unitInfoPanel != null) unitInfoPanel.SetActive(restoreUnitAfterContext &&
                UnitSelectionManager.Instance != null && UnitSelectionManager.Instance.HasSelectedUnit());
            contextualUnitHidden = false;
        }
        UnitSelectionManager.Instance?.SetCampaignPresentationVisible(!suppressed);
        campaignPresentationSuppressed = suppressed;
    }

    private void CaptureCampaignPresentation()
    {
        if (campaignPresentationSuppressed) return;
        restoreUnitAfterPanel = unitInfoPanel != null && unitInfoPanel.activeSelf;
        campaignPresentationSuppressed = true;
    }

    public static void ApplyCampaignLabelVisibility(Behaviour visual, ref bool wasSuppressed, ref bool restoreEnabled)
    {
        if (visual == null) return;
        bool suppressed = Instance != null && Instance.BlocksCampaignInput;
        if (suppressed == wasSuppressed) return;
        if (suppressed) { restoreEnabled = visual.enabled; visual.enabled = false; }
        else visual.enabled = restoreEnabled;
        wasSuppressed = suppressed;
    }

    public bool CloseActivePanel()
    {
        var panel = GetPanel(activePanelName);
        if (panel == pauseMenuPanel && panel != null) return false;
        if (panel == null || !panel.activeInHierarchy)
        {
            var pair = panelDict?.FirstOrDefault(item => item.Value != null && item.Value.activeInHierarchy &&
                item.Value != gameplayHudRoot && item.Value != notificationPanel && item.Value != pauseMenuPanel);
            if (!pair.HasValue || pair.Value.Value == null) return false;
            activePanelName = pair.Value.Key;
            panel = pair.Value.Value;
        }
        InputManager.MarkEscapeHandled();
        if (panel == governmentPanel) ResolveGovernmentPanel()?.HandleEscape();
        else if (panel == diplomacyPanel) panel.GetComponentInChildren<DiplomacyUI>(true)?.Hide();
        else if (panel == techPanel) HideTechPanel();
        else if (panel == culturePanel) HideCulturePanel();
        else if (panel == religionPanel) HideReligionPanel();
        else if (panel == tradePanel) panel.GetComponentInChildren<TradePanel>(true)?.Hide();
        else if (panel == militaryPanel) HideMilitaryPanel();
        else if (panel == equipmentPanel) HideEquipmentPanel();
        else if (panel == herdPanel) HideHerdPanel();
        else if (panel == bandPanel) panel.GetComponentInChildren<BandPanel>(true)?.Close();
        else if (panel == cityPanel) panel.GetComponentInChildren<CityUI>(true)?.Hide();
        else if (panel == unitInfoPanel)
        {
            UnitSelectionManager.Instance?.DeselectUnit();
            HidePanel(activePanelName);
        }
        else HidePanel(activePanelName);
        if (panel != null && !panel.activeInHierarchy) activePanelName = null;
        RefreshUIVisibility();
        return true;
    }

    public bool TryHandleCampaignEscape()
    {
        if (InputManager.EscapeAlreadyHandled) return true;
        if (SpaceMapUI.AnyVisible) return true;
        if (ConfirmationDialogService.IsVisible)
        {
            InputManager.MarkEscapeHandled();
            ConfirmationDialogService.CancelActive();
            return true;
        }
        if (CampaignArmyPanel.Active != null && CampaignArmyPanel.Active.CloseBuildMenu())
        {
            InputManager.MarkEscapeHandled();
            return true;
        }
        if (MissileLaunchMode.Instance != null && MissileLaunchMode.Instance.BlocksMapInput)
        {
            InputManager.MarkEscapeHandled();
            MissileLaunchMode.Instance.Cancel();
            return true;
        }
        if (SpaceMissionTargetingMode.Instance != null && SpaceMissionTargetingMode.Instance.BlocksMapInput)
        {
            InputManager.MarkEscapeHandled();
            SpaceMissionTargetingMode.Instance.Cancel();
            return true;
        }
        if (PlacementPreview.Instance != null && PlacementPreview.Instance.IsActive)
        {
            InputManager.MarkEscapeHandled();
            PlacementPreview.Instance.Cancel();
            return true;
        }
        if (UnitSelectionManager.Instance != null && UnitSelectionManager.Instance.IsSplinterTargeting)
        {
            InputManager.MarkEscapeHandled();
            UnitSelectionManager.Instance.CancelSplinterTargeting();
            return true;
        }
        if (TransportUIManager.Instance != null && TransportUIManager.Instance.IsTargeting)
        {
            InputManager.MarkEscapeHandled();
            TransportUIManager.Instance.CancelTargeting();
            return true;
        }
        if (modalVisible || IsElectionDecisionActive || IsLoadingActive() || tacticalHudSuppressed ||
            (GameManager.Instance != null && GameManager.Instance.IsMatchConcluded) ||
            (GameInteractionStateService.Instance != null && !GameInteractionStateService.Instance.IsCampaignInteractive))
        {
            InputManager.MarkEscapeHandled();
            return true;
        }
        if (SaveLoadMenuUI.IsVisible)
        {
            InputManager.MarkEscapeHandled();
            SaveLoadMenuUI.CloseCurrent();
            return true;
        }
        if (ResearchHoverPopup.TryDismissActive())
        {
            InputManager.MarkEscapeHandled();
            return true;
        }
        if (CampaignArmyPanel.Active != null && CampaignArmyPanel.Active.TryCancelRename())
        {
            InputManager.MarkEscapeHandled();
            return true;
        }
        var improvement = FindObjectsByType<ImprovementUpgradeUI>().FirstOrDefault(item => item.IsVisible);
        if (improvement != null)
        {
            InputManager.MarkEscapeHandled();
            improvement.HidePanel();
            return true;
        }
        var governor = FindObjectsByType<GovernorPanel>().FirstOrDefault(item => item.IsVisible);
        if (governor != null)
        {
            InputManager.MarkEscapeHandled();
            governor.Hide();
            return true;
        }
        var dropdown = FindObjectsByType<TMPro.TMP_Dropdown>().FirstOrDefault(item => item.IsExpanded);
        if (dropdown != null)
        {
            InputManager.MarkEscapeHandled();
            dropdown.Hide();
            return true;
        }
        var tracker = FindObjectsByType<CrisisMissionTrackerUI>().FirstOrDefault(item => item.IsDetailsVisible);
        if (tracker != null)
        {
            InputManager.MarkEscapeHandled();
            tracker.HideDetails();
            return true;
        }
        var hudDropdown = FindObjectsByType<HudDropdownButton>().FirstOrDefault(item => item.IsBodyExpanded);
        if (hudDropdown != null)
        {
            InputManager.MarkEscapeHandled();
            hudDropdown.CollapseBody();
            return true;
        }
        return CloseActivePanel();
    }

    /// <summary>
    /// Opens the unified Government dashboard.
    /// </summary>
    public void ShowGovernmentPanel(Civilization civ = null)
    {
        OpenGovernmentFor(civ)?.ShowOverview();
    }

    public void ShowGovernmentSelection(Civilization civ = null) => OpenGovernmentFor(civ)?.ShowGovernmentSelection();
    public void ShowGovernmentPolicies(Civilization civ = null) => OpenGovernmentFor(civ)?.ShowPolicies();
    public void ShowGovernmentGovernors(Civilization civ = null) => OpenGovernmentFor(civ)?.ShowGovernors();
    public void ShowGovernmentVassals(Civilization civ = null) => OpenGovernmentFor(civ)?.ShowVassals();
    public void ShowGovernmentPolitics(Civilization civ = null) => OpenGovernmentFor(civ)?.ShowPolitics();

    private GovernmentPanel OpenGovernmentFor(Civilization civ)
    {
        civ ??= CivilizationManager.Instance?.GetAllCivs()?.FirstOrDefault(c => c != null && c.isPlayerControlled);
        var panel = ResolveGovernmentPanel();
        if (panel == null)
        {
            Debug.LogWarning("[UIManager] GovernmentPanel is missing.");
            return null;
        }
        panel.ShowForCivilization(civ);
        return panel.IsOpen ? panel : null;
    }

    private GovernmentPanel ResolveGovernmentPanel()
    {
        if (GovernmentPanel.Instance != null) return GovernmentPanel.Instance;
        if (governmentPanel != null)
        {
            var found = governmentPanel.GetComponentInChildren<GovernmentPanel>(true)
                        ?? governmentPanel.GetComponentInParent<GovernmentPanel>(true);
            if (found != null) return found;
        }
        return FindAnyObjectByType<GovernmentPanel>(FindObjectsInactive.Include);
    }

    /// <summary>
    /// Show a notification message to the player. Displays the notificationPanel and auto-hides after duration.
    /// </summary>
    public void ShowNotification(string message)
    {
        if (notificationPanel == null)
        {
            Debug.LogWarning("UIManager: notificationPanel is not assigned!");
            return;
        }

        // If loading is active, enqueue the notification to be displayed later
        if (IsLoadingActive() || IsElectionDecisionActive)
        {
            _pendingNotifications.Enqueue(new PendingNotification { message = message });
            return;
        }

        // Display immediately
        DisplayNotification(message, null);
    }

    private void QueueWorldNotification(string message, Sprite icon)
    {
        if (notificationPanel == null)
        {
            Debug.LogWarning("[UIManager] Cannot display world notification: notification panel is not assigned.");
            return;
        }
        _pendingNotifications.Enqueue(new PendingNotification
        {
            message = message,
            icon = icon,
            civilization = CivilizationManager.Instance != null ? CivilizationManager.Instance.playerCiv : null,
            worldEvent = true
        });
    }

    public bool ShowPoliticalSelection(string title, string subtitle, IReadOnlyList<MissionSelectionPopupUI.OptionData> options, Action<int> onSelected)
    {
        if (modalVisible || IsElectionDecisionActive) return false;

        EnsureMissionCrisisPrefabViews();
        if (selectionPopupInstance == null) return false;

        if (!selectionPopupInstance.gameObject.activeSelf)
            selectionPopupInstance.gameObject.SetActive(true);

        selectionPopupInstance.Show(
            title,
            subtitle,
            options,
            index =>
            {
                onSelected?.Invoke(index);
                CloseCurrentMissionCrisisModal();
            });

        SuppressGameplayHudForMissionCrisisModal();
        modalVisible = true;
        StartModalWatchdog();
        return true;
    }

    public void ShowPoliticalAffairsPanel(Civilization civ = null)
    {
        civ ??= CivilizationManager.Instance?.GetAllCivs()?.FirstOrDefault(c => c != null && c.isPlayerControlled);
        if (civ == null)
        {
            Debug.LogWarning("[UIManager] Cannot show Political Affairs panel because current civilization is null.");
            return;
        }

        ShowGovernmentPolitics(civ);
    }

    private void DisplayNotification(string message, Sprite icon)
    {
        var tmpText = notificationPanel.GetComponentInChildren<TextMeshProUGUI>(true);
        if (notificationIcon == null)
        {
            var iconTransform = notificationPanel.transform.Find("Notification Card/Notification Icon");
            if (iconTransform != null) notificationIcon = iconTransform.GetComponent<Image>();
        }
        if (tmpText != null && notificationMessageRect == null)
        {
            notificationMessageRect = tmpText.rectTransform;
            notificationMessageOffsetMin = notificationMessageRect.offsetMin;
        }
        if (notificationIcon != null)
        {
            notificationIcon.sprite = icon;
            notificationIcon.gameObject.SetActive(icon != null);
            if (notificationMessageRect != null)
                notificationMessageRect.offsetMin = notificationMessageOffsetMin + new Vector2(icon != null ? 75 : 0, 0);
        }
        if (tmpText != null)
            tmpText.text = message;
        else
        {
            var uiText = notificationPanel.GetComponentInChildren<Text>(true);
            if (uiText != null)
                uiText.text = message;
        }
        HudTopBar.PlaceMessage(notificationPanel.transform.Find("Notification Card") as RectTransform);
        notificationPanel.SetActive(true);
        if (notificationCoroutine != null)
            StopCoroutine(notificationCoroutine);
        notificationCoroutine = StartCoroutine(HideNotificationAfterDelay());
    }

    private System.Collections.IEnumerator HideNotificationAfterDelay()
    {
        yield return new WaitForSeconds(notificationDuration);
        if (notificationPanel != null)
            notificationPanel.SetActive(false);
        notificationCoroutine = null;
    }

    void Update()
    {
        if (UnityEngine.InputSystem.Keyboard.current != null &&
            UnityEngine.InputSystem.Keyboard.current.escapeKey.wasPressedThisFrame)
            TryHandleCampaignEscape();
        TrySubscribeMissionCrisisUi();
        TrySubscribeWorldNotifications();
        EnsureCrisisMissionTrackerUi();
        EnsureLegacyTrackerUi();

        bool loadingNow = IsLoadingActive();
        // If we transitioned from loading->not loading, try to flush queued notifications
        if (_wasLoadingLastFrame && !loadingNow)
        {
            TryFlushPendingNotifications();
        }
        _wasLoadingLastFrame = loadingNow;

        // If not loading and no current notification displayed, and pending queue exists, show next
        if (CanShowWorldNotifications() && notificationCoroutine == null && _pendingNotifications.Count > 0)
        {
            var next = _pendingNotifications.Dequeue();
            if (IsCurrentNotification(next)) DisplayNotification(next.message, next.icon);
        }
        if (!modalVisible && modalQueue.Count > 0) TryShowNextModal();

        SyncGameplayHudVisibilityForOpenPanels();

        if (!startupMissionCrisisViewsHidden)
        {
            HideStartupMissionCrisisViews();
            startupMissionCrisisViewsHidden = true;
        }
    }

    private void TryFlushPendingNotifications()
    {
        if (_pendingNotifications.Count == 0) return;
        if (notificationCoroutine == null && CanShowWorldNotifications())
        {
            var next = _pendingNotifications.Dequeue();
            if (IsCurrentNotification(next)) DisplayNotification(next.message, next.icon);
        }
    }

    private static bool IsCurrentNotification(PendingNotification notification)
    {
        return !notification.worldEvent || (CivilizationManager.Instance != null &&
            notification.civilization != null && notification.civilization == CivilizationManager.Instance.playerCiv);
    }

    private bool CanShowWorldNotifications()
    {
        var game = GameManager.Instance;
        return !IsLoadingActive() && !modalVisible && !IsElectionDecisionActive &&
            game != null && game.gameInProgress && !game.IsRestoringSave && !game.IsMatchConcluded &&
            gameplayHudRoot != null && gameplayHudRoot.activeInHierarchy;
    }

    private void TrySubscribeWorldNotifications()
    {
        if (subscribedDisasterManager != NaturalDisasterManager.Instance)
        {
            if (subscribedDisasterManager != null)
            {
                subscribedDisasterManager.OnNaturalDisasterStarting -= CaptureDisasterUnits;
                subscribedDisasterManager.OnNaturalDisasterTriggered -= OnDisasterTriggered;
            }
            subscribedDisasterManager = NaturalDisasterManager.Instance;
            if (subscribedDisasterManager != null)
            {
                subscribedDisasterManager.OnNaturalDisasterStarting += CaptureDisasterUnits;
                subscribedDisasterManager.OnNaturalDisasterTriggered += OnDisasterTriggered;
            }
        }
        if (subscribedRuinsManager != AncientRuinsManager.Instance)
        {
            if (subscribedRuinsManager != null)
            {
                subscribedRuinsManager.OnRuinDiscovered -= OnRuinDiscovered;
                subscribedRuinsManager.OnRuinExplorationCompleted -= OnRuinExplored;
            }
            subscribedRuinsManager = AncientRuinsManager.Instance;
            if (subscribedRuinsManager != null)
            {
                subscribedRuinsManager.OnRuinDiscovered += OnRuinDiscovered;
                subscribedRuinsManager.OnRuinExplorationCompleted += OnRuinExplored;
            }
        }
    }

    private void UnsubscribeWorldNotifications()
    {
        if (subscribedDisasterManager != null)
        {
            subscribedDisasterManager.OnNaturalDisasterStarting -= CaptureDisasterUnits;
            subscribedDisasterManager.OnNaturalDisasterTriggered -= OnDisasterTriggered;
        }
        if (subscribedRuinsManager != null)
        {
            subscribedRuinsManager.OnRuinDiscovered -= OnRuinDiscovered;
            subscribedRuinsManager.OnRuinExplorationCompleted -= OnRuinExplored;
        }
        subscribedDisasterManager = null;
        subscribedRuinsManager = null;
    }

    private void CaptureDisasterUnits(NaturalDisasterData disaster, int planetIndex, int primaryTile, List<int> tiles)
    {
        disasterUnitHealth.Clear();
        var player = CivilizationManager.Instance != null ? CivilizationManager.Instance.playerCiv : null;
        if (player == null || tiles == null) return;
        var affected = new HashSet<int>(tiles);
        foreach (var unit in UnitRegistry.GetCombatUnits())
            CaptureDisasterUnit(unit, player, planetIndex, affected);
        foreach (var unit in UnitRegistry.GetWorkerUnits())
            CaptureDisasterUnit(unit, player, planetIndex, affected);
    }

    private void CaptureDisasterUnit(BaseUnit unit, Civilization player, int planetIndex, HashSet<int> affected)
    {
        if (unit != null && unit.owner == player && unit.planetIndex == planetIndex &&
            unit.takesWeatherDamage && affected.Contains(unit.currentTileIndex))
            disasterUnitHealth.Add(new KeyValuePair<BaseUnit, int>(unit, unit.currentHealth));
    }

    private void OnDisasterTriggered(NaturalDisasterData disaster, int planetIndex, int primaryTile, List<int> tiles)
    {
        var player = CivilizationManager.Instance != null ? CivilizationManager.Instance.playerCiv : null;
        var game = GameManager.Instance;
        if (disaster == null || player == null || game == null || tiles == null) return;
        int damaged = 0, destroyed = 0;
        foreach (var entry in disasterUnitHealth)
        {
            if (entry.Key == null || entry.Key.currentHealth <= 0) destroyed++;
            else if (entry.Key.currentHealth < entry.Value) damaged++;
        }
        disasterUnitHealth.Clear();

        var tileSystem = TileSystem.GetForPlanet(planetIndex);
        var vision = UnitVisionManager.Instance;
        int civId = UnitVisionManager.GetCivIndex(player);
        bool canCheckVision = vision != null && vision.PlanetIndex == planetIndex &&
            game.currentPlanetIndex == planetIndex && civId >= 0;
        bool visible = false, owned = false;
        var cities = new HashSet<City>();
        if (tileSystem != null)
        {
            foreach (int tileIndex in tiles)
            {
                var tile = tileSystem.GetTileData(tileIndex);
                if (tile == null) continue;
                if (tile.owner == player) owned = true;
                if (tile.controllingCity != null && tile.controllingCity.owner == player)
                {
                    owned = true;
                    cities.Add(tile.controllingCity);
                }
                if (canCheckVision && vision.IsTileVisibleToCiv(tileIndex, civId)) visible = true;
            }
        }
        if (!visible && !owned && damaged == 0 && destroyed == 0) return;

        string location = cities.Count > 0 ? $"Near {cities.First().cityName}" :
            owned ? "In your territory" : damaged + destroyed > 0 ? "Near your units" :
            canCheckVision && vision.IsTileVisibleToCiv(primaryTile, civId) ? $"At tile {primaryTile}" : "In visible territory";
        var planets = game.GetPlanetData();
        if (planets != null && planets.TryGetValue(planetIndex, out var planet) && !string.IsNullOrWhiteSpace(planet.planetName))
            location += $" on {planet.planetName}";
        string description = string.IsNullOrWhiteSpace(disaster.description) ? string.Empty : "\n" + disaster.description.Trim();
        string effects = cities.Count > 0 ? $"\n{cities.Count} of your cities affected." : string.Empty;
        if (damaged > 0) effects += $"\n{damaged} of your units damaged.";
        if (destroyed > 0) effects += $"\n{destroyed} of your units destroyed.";
        string title = string.IsNullOrWhiteSpace(disaster.disasterName) ? "Natural Disaster" : disaster.disasterName;
        Sprite icon = batchThreeAssets != null ? batchThreeAssets.disasterIcon : null;
        if (cities.Count > 0 || destroyed > 0 || damaged >= 2)
            QueueWorldNarrative(title, location + description + effects, icon, "DISASTER");
        else
            QueueWorldNotification($"{title}: {location}.{description}{effects}", icon);
    }

    private void OnRuinDiscovered(AncientRuinsManager.RuinSite ruin, Civilization civ)
    {
        if (ruin != null && civ != null && CivilizationManager.Instance != null &&
            civ == CivilizationManager.Instance.playerCiv)
            StartCoroutine(NotifyUnexploredRuin(ruin, civ));
    }

    private IEnumerator NotifyUnexploredRuin(AncientRuinsManager.RuinSite ruin, Civilization civ)
    {
        yield return null;
        if (ruin.isExplored || CivilizationManager.Instance == null || civ != CivilizationManager.Instance.playerCiv)
            yield break;
        string name = string.IsNullOrWhiteSpace(ruin.ruinName) ? "Ancient Ruins" : ruin.ruinName;
        QueueWorldNotification($"{name}: discovered ancient ruins.", batchThreeAssets != null ? batchThreeAssets.ruinsIcon : null);
    }

    private void OnRuinExplored(AncientRuinsManager.RuinSite ruin, Civilization civ, List<string> rewards)
    {
        if (ruin == null || civ == null || CivilizationManager.Instance == null ||
            civ != CivilizationManager.Instance.playerCiv) return;
        var actualRewards = new List<string>();
        if (rewards != null)
        {
            foreach (string reward in rewards)
            {
                if (string.IsNullOrWhiteSpace(reward)) continue;
                if (ruin.ruinData == null && (ruin.ruinType == AncientRuinsManager.RuinType.Technology ||
                    ruin.ruinType == AncientRuinsManager.RuinType.Unit || ruin.ruinType == AncientRuinsManager.RuinType.Upgrade))
                    continue;
                if (reward.StartsWith("Revealed the surrounding area", StringComparison.Ordinal))
                {
                    var vision = UnitVisionManager.Instance;
                    var generator = GameManager.Instance != null ? GameManager.Instance.GetPlanetGenerator(ruin.planetIndex) : null;
                    var tiles = TileSystem.GetForPlanet(ruin.planetIndex);
                    if (vision == null || vision.PlanetIndex != ruin.planetIndex || UnitVisionManager.GetCivIndex(civ) < 0 ||
                        generator == null || generator.Grid == null || tiles == null || !tiles.IsReady() ||
                        generator.Grid.GetTileAtPosition(ruin.position) < 0)
                        continue;
                }
                if (reward.StartsWith("Ancient ruins explored.", StringComparison.Ordinal)) continue;
                actualRewards.Add(reward);
            }
        }
        string name = string.IsNullOrWhiteSpace(ruin.ruinName) ? "Ancient Ruins" : ruin.ruinName;
        if (actualRewards.Count == 0)
        {
            QueueWorldNotification($"{name}: discovered and explored.", batchThreeAssets != null ? batchThreeAssets.ruinsIcon : null);
            return;
        }
        string body = string.Join("\n", actualRewards);
        Sprite icon = batchThreeAssets != null ? batchThreeAssets.rewardIcon : null;
        bool significant = actualRewards.Any(r => r.StartsWith("Discovered the technology:", StringComparison.Ordinal)
            || r.StartsWith("Population increased", StringComparison.Ordinal));
        if (significant) QueueWorldNarrative(name, body, icon, "ANCIENT RUINS");
        else QueueWorldNotification($"{name}: {string.Join(" ", actualRewards)}", icon);
    }

    private void QueueWorldNarrative(string title, string body, Sprite icon, string tag)
    {
        EnqueueModal(new ModalRequest
        {
            kind = ModalKind.Narrative,
            title = title,
            body = body,
            image = icon,
            tag = tag,
            deferUntilCampaignHud = true,
            notificationCivilization = CivilizationManager.Instance != null ? CivilizationManager.Instance.playerCiv : null
        });
    }

    private void EnsureCrisisMissionTrackerUi()
    {
        if (crisisMissionTrackerUI != null || crisisTrackerResolved) return;
        if (gameplayHudRoot == null) return;
        crisisTrackerResolved = true;

        // The tracker is authored inside the HUD prefab; the prefab reference only covers a HUD without one.
        crisisMissionTrackerUI = gameplayHudRoot.GetComponentInChildren<CrisisMissionTrackerUI>(true);
        if (crisisMissionTrackerUI != null) return;

        if (crisisMissionTrackerPrefab != null)
            crisisMissionTrackerUI = Instantiate(crisisMissionTrackerPrefab, gameplayHudRoot.transform, false);
        else
            Debug.LogWarning("[UIManager] No crisis tracker in the HUD and no crisisMissionTrackerPrefab assigned; the crisis tracker will not be shown.", this);
    }

    private void EnsureLegacyTrackerUi()
    {
        if (legacyTrackerUI != null) return;
        if (gameplayHudRoot == null) return;

        var parentRect = gameplayHudRoot.GetComponent<RectTransform>();
        if (parentRect == null)
            parentRect = gameplayHudRoot.GetComponentInParent<Canvas>()?.GetComponent<RectTransform>();
        if (parentRect == null) return;

        var legacyObject = new GameObject("LegacyTracker", typeof(RectTransform), typeof(CanvasRenderer));
        legacyObject.SetActive(false);
        var legacyRect = legacyObject.GetComponent<RectTransform>();
        legacyRect.SetParent(parentRect, false);
        legacyRect.anchorMin = new Vector2(0f, 1f);
        legacyRect.anchorMax = new Vector2(0f, 1f);
        legacyRect.pivot = new Vector2(0f, 1f);
        legacyRect.anchoredPosition = new Vector2(16f, -96f);
        legacyRect.sizeDelta = new Vector2(320f, 496f);

        legacyTrackerUI = legacyObject.AddComponent<LegacyTrackerUI>();
        legacyObject.SetActive(true);
    }

    private void HideStartupMissionCrisisViews()
    {
        foreach (var popup in Resources.FindObjectsOfTypeAll<MissionNarrativePopupUI>())
        {
            if (popup == null || !popup.gameObject.scene.IsValid())
                continue;

            popup.Hide();
        }

        foreach (var popup in Resources.FindObjectsOfTypeAll<MissionSelectionPopupUI>())
        {
            if (popup == null || !popup.gameObject.scene.IsValid())
                continue;

            popup.Hide();
        }
    }

    // --- Additional helper methods previously handled by GameManager ---

    public void ShowTechPanel(Civilization civ)
    {
        if (techPanel == null) return;
        var techUI = techPanel.GetComponent<TechUI>();
        if (techUI != null)
            techUI.Show(civ);
        else
            ShowPanel("TechPanel");
    }

    public void HideTechPanel()
    {
        HidePanel("TechPanel");
    }

    public void ShowCulturePanel(Civilization civ)
    {
        if (culturePanel == null) return;
        var cultureUI = culturePanel.GetComponent<CultureUI>();
        if (cultureUI != null)
            cultureUI.Show(civ);
        else
            ShowPanel("CulturePanel");
    }

    public void HideCulturePanel()
    {
        HidePanel("CulturePanel");
    }

    public void ShowReligionPanel(Civilization civ)
    {
        if (religionPanel == null) return;

        if (!TryShowPanel("ReligionPanel")) return;

        var religionUI = religionPanel.GetComponent<ReligionUI>();
        if (religionUI != null)
        {
            religionUI.Show(civ);
        }
    }

    public void HideReligionPanel()
    {
        if (religionPanel == null) return;

        var religionUI = religionPanel.GetComponent<ReligionUI>();
        if (religionUI != null)
            religionUI.Hide();
        else
            HidePanel("ReligionPanel");
    }

    public void ShowTradePanel(Civilization civ)
    {
        if (tradePanel == null) return;
        if (civ == null)
        {
            ShowNotification("No civilization selected for trade.");
            return;
        }

        // Check via TradeManager so global unlocks are respected
        if (TradeManager.Instance != null)
        {
            if (!TradeManager.Instance.IsTradeEnabledForCivilization(civ))
            {
                ShowNotification($"{civ.civData.civName} has not unlocked trade yet.");
                return;
            }
        }
        else
        {
            if (!civ.tradeEnabled)
            {
                ShowNotification($"{civ.civData.civName} has not unlocked trade yet.");
                return;
            }
        }
        if (!TryShowPanel("TradePanel")) return;
        var tradeUI = tradePanel.GetComponent<TradePanel>();
        if (tradeUI != null)
            tradeUI.Show(civ);
    }

    public void ShowCrisisMissionDetails()
    {
        if (BlocksCampaignInput) return;
        var tracker = FindAnyObjectByType<CrisisMissionTrackerUI>(FindObjectsInactive.Include);
        if (tracker != null) { tracker.ShowDetails(); return; }
        var manager = CrisisManager.Instance;
        var crisis = manager != null ? manager.ActiveCrisis : null;
        var player = GetPlayerCivilization();
        if (crisis == null || player == null)
        {
            ShowNotification("There is no active crisis or mission to display.");
            return;
        }
        var state = manager.GetActiveMission(player);
        if (state != null && state.mission != null)
            QueueNarrative(state.mission.missionName, state.mission.description, state.mission.splashImage, tag: "MISSION");
        else
        {
            var available = GetAvailableCrisisMissions(crisis);
            if (available.Count > 0) ShowMissionSelectionDirectly(crisis, available);
            else QueueNarrative(crisis.crisisName, crisis.crisisStartText, crisis.crisisStartSplash, tag: "CRISIS");
        }
    }

    /// <summary>
    /// Update the trade button interactable state for a given civilization.
    /// Call this when the selected civ changes or after unlock events.
    /// </summary>
    public void UpdateTradeButtonState(Civilization civ)
    {
        if (tradeButton == null) return;
        bool enabled = false;
        if (TradeManager.Instance != null)
            enabled = TradeManager.Instance.IsTradeEnabledForCivilization(civ);
        else if (civ != null)
            enabled = civ.tradeEnabled;

        tradeButton.interactable = enabled;
    }

    private void HandleGlobalTradeEnabled()
    {
        // Enable the button for the local player UI
        if (tradeButton != null)
            tradeButton.interactable = true;
    }

    private void HandleCivilizationTradeEnabled(Civilization civ)
    {
        // If the enabled civ is the player's civ, enable the button
        if (CivilizationManager.Instance != null && CivilizationManager.Instance.playerCiv == civ)
        {
            if (tradeButton != null)
                tradeButton.interactable = true;
        }
    }

    public void ShowEquipmentPanel(Civilization civ)
    {
        if (IsLoadingActive() || modalVisible) return;
        if (equipmentPanel == null)
        {
            Debug.LogWarning("UIManager: equipmentPanel is not assigned.");
            return;
        }
        var controller = equipmentPanel.GetComponent<EquipmentManagerPanel>();
        if (controller == null)
        {
            Debug.LogError("[UIManager] EquipmentPanel has no EquipmentManagerPanel controller.");
            return;
        }
        if (!TryShowPanel("EquipmentPanel")) return;
        if (civ != null)
            controller.Show(civ);
        else
            controller.ShowDefault();
        WireUIInteractions(equipmentPanel);
    }

    public void HideEquipmentPanel()
    {
        if (equipmentPanel == null) return;
        equipmentPanel.GetComponent<EquipmentManagerPanel>()?.Hide();
        HidePanel("EquipmentPanel");
    }

    public void ShowMilitaryPanel(Civilization civ)
    {
        if (militaryPanel == null)
        {
            Debug.LogWarning("UIManager: militaryPanel is not assigned.");
            return;
        }
        if (IsLoadingActive() || modalVisible) return;
        if (!militaryPanel.TryGetComponent<MilitaryPanel>(out var controller))
        {
            Debug.LogWarning("UIManager: militaryPanel has no MilitaryPanel controller.");
            return;
        }
        if (!TryShowPanel("MilitaryPanel")) return;
        controller.Show(civ);
        WireUIInteractions(militaryPanel);
    }

    public void HideMilitaryPanel()
    {
        if (militaryPanel == null) return;
        militaryPanel.GetComponent<MilitaryPanel>()?.Hide();
        HidePanel("MilitaryPanel");
    }

    // --- UI Audio helpers ---
    private void WireAllPanelsForClickSound()
    {
        foreach (var kvp in panelDict)
        {
            var panel = kvp.Value;
            if (panel != null)
                WireUIInteractions(panel);
        }
    }

    // Public in case dynamic UIs want to call it after populating lists
    public void WireUIInteractions(GameObject root)
    {
        if (root == null) return;

        // Buttons
        var buttons = root.GetComponentsInChildren<Button>(true);
        foreach (var btn in buttons)
        {
            if (btn == null || wiredButtons.Contains(btn)) continue;
            btn.onClick.AddListener(PlayUIClick);
            wiredButtons.Add(btn);
        }

        // Toggles
        var toggles = root.GetComponentsInChildren<Toggle>(true);
        foreach (var t in toggles)
        {
            if (t == null || wiredToggles.Contains(t)) continue;
            t.onValueChanged.AddListener(_ => PlayUIClick());
            wiredToggles.Add(t);
        }

        // Unity Dropdown
        var dropdowns = root.GetComponentsInChildren<Dropdown>(true);
        foreach (var d in dropdowns)
        {
            if (d == null || wiredDropdowns.Contains(d)) continue;
            d.onValueChanged.AddListener(_ => PlayUIClick());
            wiredDropdowns.Add(d);
        }

        // TMP Dropdown
        var tmpDropdowns = root.GetComponentsInChildren<TMPro.TMP_Dropdown>(true);
        foreach (var d in tmpDropdowns)
        {
            if (d == null || wiredTMPDropdowns.Contains(d)) continue;
            d.onValueChanged.AddListener(_ => PlayUIClick());
            wiredTMPDropdowns.Add(d);
        }

        // Sliders
        var sliders = root.GetComponentsInChildren<Slider>(true);
        foreach (var s in sliders)
        {
            if (s == null || wiredSliders.Contains(s)) continue;
            s.onValueChanged.AddListener(_ => PlayUIClick());
            wiredSliders.Add(s);
        }

    }

    private void PlayUIClick()
    {
        // Prefer the global GameManager audio so all UI sounds are consistent.
        if (GameManager.Instance != null)
        {
            GameManager.Instance.PlayUIClick();
            return;
        }
        // Fallback to local AudioSource if global is unavailable.
        if (uiClickClip != null && uiAudioSource != null)
            uiAudioSource.PlayOneShot(uiClickClip, uiClickVolume);
    }

    public void ShowDiplomacyPanel(Civilization civ)
    {
        
        if (diplomacyPanel == null) 
        {
            Debug.LogError("[UIManager] diplomacyPanel is null! Cannot show diplomacy UI.");
            return;
        }
        
        if (!TryShowPanel("DiplomacyPanel")) return;
        
        // Then find and call the DiplomacyUI component
        var diplomacyUI = diplomacyPanel.GetComponent<DiplomacyUI>();
        if (diplomacyUI != null)
        {
            
            diplomacyUI.Show(civ);
        }
        else
        {
            // Try to find DiplomacyUI in children
            diplomacyUI = diplomacyPanel.GetComponentInChildren<DiplomacyUI>();
            if (diplomacyUI != null)
            {
                
                diplomacyUI.Show(civ);
            }
            else
            {
                Debug.LogError("[UIManager] DiplomacyUI component not found on diplomacy panel or its children!");
            }
        }
    }

    public void ShowUnitInfoPanelForUnit(object unit)
    {
        if (unitInfoPanel == null || unit == null) return;
        if (modalVisible)
        {
            Debug.Log("[UIManager] Ignoring ShowUnitInfoPanelForUnit because a mission/crisis modal is open.");
            return;
        }
        var infoUI = unitInfoPanel.GetComponent<UnitInfoPanel>();
        if (infoUI == null) return;

        if (!unitInfoPanel.activeInHierarchy || !infoUI.IsVisible)
            ShowPanel("UnitInfoPanel");
        if (unitInfoPanel.activeInHierarchy)
            infoUI.ShowPanel(unit);
    }

    public void ShowHerdPanelForHerd(Herd herd)
    {
        if (modalVisible)
        {
            Debug.Log("[UIManager] Ignoring ShowHerdPanelForHerd because a mission/crisis modal is open.");
            return;
        }

        if (herd == null)
        {
            Debug.LogWarning("UIManager.ShowHerdPanelForHerd: herd is null");
            return;
        }

        if (herdPanel == null)
        {
            Debug.LogWarning("UIManager.ShowHerdPanelForHerd: herdPanel is not assigned in Inspector. Attempting to locate in scene.");
            var found = FindAnyObjectByType<HerdPanel>(FindObjectsInactive.Include);
            if (found != null)
                herdPanel = found.gameObject;
            else
            {
                Debug.LogError("UIManager.ShowHerdPanelForHerd: No HerdPanel found in scene. Cannot show herd UI.");
                return;
            }
        }

        RegisterPanel("HerdPanel", herdPanel);
        if (!TryShowPanel("HerdPanel")) return;

        var hp = herdPanel.GetComponent<HerdPanel>();
        if (hp != null)
            hp.ShowPanel(herd);
        else
            Debug.LogWarning("UIManager.ShowHerdPanelForHerd: herdPanel GameObject has no HerdPanel component.");

        Debug.Log($"UIManager: Opened HerdPanel for herd={herd.name}");
    }

    public void HideHerdPanel()
    {
        if (herdPanel == null) return;
        var hp = herdPanel.GetComponent<HerdPanel>();
        if (hp != null) hp.HidePanel();
    }

    public void ShowBandPanelForBand(Band band)
    {
        if (band == null) return;
        if (modalVisible || IsLoadingActive())
        {
            Debug.LogWarning($"[UIManager] Band panel not shown: modalVisible={modalVisible} loadingActive={IsLoadingActive()}");
            return;
        }
        if (bandPanel == null)
        {
            var found = FindAnyObjectByType<BandPanel>(FindObjectsInactive.Include);
            if (found == null)
            {
                Debug.LogError("UIManager.ShowBandPanelForBand: assign an authored BandPanel in the Inspector.");
                return;
            }
            bandPanel = found.gameObject;
            panelDict["BandPanel"] = bandPanel;
            panelDict["bandPanel"] = bandPanel;
        }
        if (!TryShowPanel("BandPanel")) return;
        bandPanel.GetComponent<BandPanel>()?.Show(band);
    }

    public void HideBandPanel()
    {
        if (bandPanel == null) return;
        var panel = bandPanel.GetComponent<BandPanel>();
        if (panel != null) panel.Hide();
        else bandPanel.SetActive(false);
    }

    public void HideUnitInfoPanel()
    {
        if (unitInfoPanel == null) return;
        var infoUI = unitInfoPanel.GetComponent<UnitInfoPanel>();
        if (infoUI != null)
            infoUI.HidePanel();
        // Do not immediately deactivate the panel here; the UnitInfoPanel will animate out
        // and deactivate itself when the slide-out completes.
    }

    /// <summary>
    /// Deselect any currently selected unit and hide the unit info panel.
    /// Convenience wrapper so UI buttons can deselect via UIManager.
    /// </summary>
    public void DeselectUnit()
    {
        if (UnitSelectionManager.Instance != null)
            UnitSelectionManager.Instance.DeselectUnit();
        HideUnitInfoPanel();
    }

    /// <summary>
    /// Show the space map UI for interplanetary travel and visualization
    /// </summary>
    public void ShowSpaceMap()
    {
        if (spaceMapUI != null)
        {
            
            spaceMapUI.Show();
        }
        else
        {
            Debug.LogWarning("[UIManager] SpaceMapUI is not assigned! Please assign it in the Inspector.");
        }
    }

    /// <summary>
    /// Hide the space map UI
    /// </summary>
    public void HideSpaceMap()
    {
        if (spaceMapUI != null)
        {
            spaceMapUI.Hide();
        }
    }

    /// <summary>
    /// Show the pause menu
    /// </summary>
    public void ShowPauseMenu()
    {
        
        if (pauseMenuPanel != null)
        {
            pauseMenuPanel.SetActive(true);
            WireUIInteractions(pauseMenuPanel);
            RefreshUIVisibility();
            
        }
        else
        {
            Debug.LogError("[UIManager] pauseMenuPanel is null! Cannot show pause menu.");
        }
    }

    /// <summary>
    /// Hide the pause menu
    /// </summary>
    public void HidePauseMenu()
    {
        
        if (pauseMenuPanel != null)
        {
            pauseMenuPanel.SetActive(false);
            RefreshUIVisibility();
            
        }
        else
        {
            Debug.LogError("[UIManager] pauseMenuPanel is null! Cannot hide pause menu.");
        }
    }

    /// <summary>
    /// UI hook: Switch camera view to Earth's moon (Luna).
    /// Wire your Moon button OnClick to this method.
    /// </summary>
    public void GoToEarthMoon()
    {
        if (GameManager.Instance != null)
        {
            GameManager.Instance.GoToEarthMoon();
        }
        else
        {
            Debug.LogWarning("[UIManager] GameManager not found; cannot switch to Earth's moon.");
        }
    }

    private void TrySubscribeMissionCrisisUi()
    {
        if (subscribedCrisisManager == null && CrisisManager.Instance != null)
        {
            subscribedCrisisManager = CrisisManager.Instance;
            subscribedCrisisManager.OnCrisisOminousWarning += HandleCrisisOminousWarning;
            subscribedCrisisManager.OnCrisisObviousWarning += HandleCrisisObviousWarning;
            subscribedCrisisManager.OnCrisisStarted += HandleCrisisStarted;
            subscribedCrisisManager.OnCrisisPhaseChanged += HandleCrisisPhaseChanged;
            subscribedCrisisManager.OnCrisisEnded += HandleCrisisEnded;
            subscribedCrisisManager.OnMissionStarted += HandleMissionStarted;
            subscribedCrisisManager.OnObjectiveCompleted += HandleObjectiveCompleted;
            subscribedCrisisManager.OnMissionCompleted += HandleMissionCompleted;
            subscribedCrisisManager.OnMissionFailed += HandleMissionFailed;
            Debug.Log("[UIManager] Subscribed to CrisisManager mission events");
        }

        if (subscribedTurnManager == null && TurnManager.Instance != null)
        {
            subscribedTurnManager = TurnManager.Instance;
            subscribedTurnManager.OnTurnChanged += HandleMissionCrisisTurnChanged;
        }

        // If we subscribed late, re-evaluate any active crisis so we don't miss the initial selection window.
        // Only queue selection when the crisis is actually Active (not during warning phases).
        if (subscribedCrisisManager != null)
        {
            var active = subscribedCrisisManager.ActiveCrisis;
            var phase = subscribedCrisisManager.CurrentPhase;
            bool crisisIsActive = phase == CrisisData.CrisisPhase.Active
                || phase == CrisisData.CrisisPhase.Escalation
                || phase == CrisisData.CrisisPhase.Climax;
            if (active != null && crisisIsActive && pendingSelectionCrisis == null)
            {
                var available = GetAvailableCrisisMissions(active);
                if (available != null && available.Count > 0 && subscribedCrisisManager.GetActiveMission(GetPlayerCivilization()) == null)
                {
                    Debug.Log($"[UIManager] Showing mission selection directly for crisis={active.crisisName} availableCount={available.Count}");
                    pendingSelectionCrisis = active;
                    ShowMissionSelectionDirectly(active, available);
                }
                else
                {
                    LogMissionSelectionBlocked("late crisis UI subscription", active, available);
                }
            }
        }
    }

    private void UnsubscribeMissionCrisisUi()
    {
        if (subscribedCrisisManager != null)
        {
            subscribedCrisisManager.OnCrisisOminousWarning -= HandleCrisisOminousWarning;
            subscribedCrisisManager.OnCrisisObviousWarning -= HandleCrisisObviousWarning;
            subscribedCrisisManager.OnCrisisStarted -= HandleCrisisStarted;
            subscribedCrisisManager.OnCrisisPhaseChanged -= HandleCrisisPhaseChanged;
            subscribedCrisisManager.OnCrisisEnded -= HandleCrisisEnded;
            subscribedCrisisManager.OnMissionStarted -= HandleMissionStarted;
            subscribedCrisisManager.OnObjectiveCompleted -= HandleObjectiveCompleted;
            subscribedCrisisManager.OnMissionCompleted -= HandleMissionCompleted;
            subscribedCrisisManager.OnMissionFailed -= HandleMissionFailed;
            subscribedCrisisManager = null;
        }

        if (subscribedTurnManager != null)
        {
            subscribedTurnManager.OnTurnChanged -= HandleMissionCrisisTurnChanged;
            subscribedTurnManager = null;
        }
    }

    private void HandleCrisisOminousWarning(CrisisData crisis)
    {
        QueueNarrative(crisis?.crisisName, crisis?.ominousWarningText, crisis?.ominousWarningSplash, tag: "WARNING");
    }

    private void HandleCrisisObviousWarning(CrisisData crisis)
    {
        QueueNarrative(crisis?.crisisName, crisis?.obviousWarningText, crisis?.obviousWarningSplash, tag: "WARNING");
    }

    private void HandleCrisisStarted(CrisisData crisis)
    {
        // Show the crisis announcement narrative. When it closes, if missions are
        // available the selection screen will appear automatically (no queue).
        var missions = GetAvailableCrisisMissions(crisis);
        if (missions.Count > 0)
            pendingSelectionCrisis = crisis;
        else
            LogMissionSelectionBlocked("HandleCrisisStarted", crisis, missions);

        QueueNarrative(crisis?.crisisName, crisis?.crisisStartText, crisis?.crisisStartSplash, tag: "CRISIS");
    }

    private void HandleCrisisPhaseChanged(CrisisData crisis, CrisisData.CrisisPhase phase)
    {
        if (crisis == null) return;

        switch (phase)
        {
            case CrisisData.CrisisPhase.Escalation:
                QueueNarrative(crisis.crisisName, crisis.escalationText, crisis.escalationSplash, tag: "ESCALATION");
                break;
            case CrisisData.CrisisPhase.Climax:
                QueueNarrative(crisis.crisisName, crisis.climaxText, crisis.climaxSplash, tag: "CLIMAX");
                break;
            case CrisisData.CrisisPhase.Resolution:
                QueueNarrative(crisis.crisisName, crisis.resolutionText, crisis.resolutionSplash, tag: "RESOLUTION");
                break;
        }
    }

    private void HandleCrisisEnded(CrisisData crisis)
    {
        if (pendingSelectionCrisis == crisis)
            pendingSelectionCrisis = null;
    }

    private void HandleObjectiveCompleted(Civilization civ, MissionData mission, int objectiveIndex)
    {
        Debug.Log($"[UIManager] HandleObjectiveCompleted civ={civ?.civData?.civName ?? "null"} mission={mission?.missionName ?? "null"} index={objectiveIndex} isPlayer={IsPlayerCivilization(civ)}");
        if (!IsPlayerCivilization(civ) || mission == null) return;
        if (objectiveIndex < 0 || objectiveIndex >= mission.objectives.Count) return;
        var objective = mission.objectives[objectiveIndex];
        string objName = !string.IsNullOrWhiteSpace(objective.objectiveName) ? objective.objectiveName : $"Objective {objectiveIndex + 1}";
        ShowNotification($"Objective Complete: {objName}");
    }

    private void HandleMissionStarted(Civilization civ, MissionData mission)
    {
        Debug.Log($"[UIManager] HandleMissionStarted civ={civ?.civData?.civName ?? "null"} mission={mission?.missionName ?? "null"} isPlayer={IsPlayerCivilization(civ)}");
        if (!IsPlayerCivilization(civ) || mission == null) return;

        pendingSelectionCrisis = null;
        QueueNarrative(mission.missionName, ResolveMissionStartBody(mission, civ), mission.splashImage, tag: "MISSION");
    }

    private void HandleMissionCompleted(Civilization civ, MissionData mission, CrisisManager.MissionState state)
    {
        Debug.Log($"[UIManager] HandleMissionCompleted civ={civ?.civData?.civName ?? "null"} mission={mission?.missionName ?? "null"} isPlayer={IsPlayerCivilization(civ)} completedObjectives={state?.CompletedObjectiveCount}");
        if (!IsPlayerCivilization(civ) || mission == null) return;

        string body = !string.IsNullOrWhiteSpace(mission.victoryFlavorText)
            ? mission.victoryFlavorText
            : mission.description;

        TryGetRewardDisplay(state, out string rewardTitle, out string rewardBody, out Sprite rewardImage);

        QueueNarrative(
            $"Mission Complete: {mission.missionName}",
            body,
            mission.victorySplashImage != null ? mission.victorySplashImage : mission.splashImage,
            rewardTitle,
            rewardBody,
            rewardImage,
            "COMPLETE");
    }

    private void HandleMissionFailed(Civilization civ, MissionData mission, string reason)
    {
        Debug.Log($"[UIManager] HandleMissionFailed civ={civ?.civData?.civName ?? "null"} mission={mission?.missionName ?? "null"} isPlayer={IsPlayerCivilization(civ)} reason={reason}");
        if (!IsPlayerCivilization(civ) || mission == null) return;

        string body = string.IsNullOrWhiteSpace(reason)
            ? mission.failureFlavorText
            : reason;

        if (!string.IsNullOrWhiteSpace(mission.failureFlavorText) && !string.Equals(body, mission.failureFlavorText, StringComparison.Ordinal))
            body = mission.failureFlavorText + "\n\n" + body;

        QueueNarrative($"Mission Failed: {mission.missionName}", body, mission.failureSplashImage != null ? mission.failureSplashImage : mission.splashImage, tag: "FAILED");
    }

    private void HandleMissionCrisisTurnChanged(Civilization civ, int round)
    {
        if (handlingSelectionReminder || !IsPlayerCivilization(civ) || pendingSelectionCrisis == null) return;

        if (subscribedCrisisManager == null || subscribedCrisisManager.GetActiveMission(civ) != null) return;

        var available = GetAvailableCrisisMissions(pendingSelectionCrisis);
        if (available.Count == 0)
        {
            LogMissionSelectionBlocked($"mission selection reminder on round {round}", pendingSelectionCrisis, available);
            pendingSelectionCrisis = null;
            return;
        }

        handlingSelectionReminder = true;
        try
        {
            // Show selection directly — don't go through the modal queue.
            ShowMissionSelectionDirectly(pendingSelectionCrisis, available);
        }
        finally
        {
            handlingSelectionReminder = false;
        }
    }

    private void QueueNarrative(
        string title,
        string body,
        Sprite image,
        string rewardTitle = null,
        string rewardBody = null,
        Sprite rewardImage = null,
        string tag = null)
    {
        if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(body) && image == null) return;

        EnqueueModal(new ModalRequest
        {
            kind = ModalKind.Narrative,
            title = string.IsNullOrWhiteSpace(title) ? "Notification" : title,
            body = string.IsNullOrWhiteSpace(body) ? string.Empty : body,
            image = image,
            rewardTitle = rewardTitle,
            rewardBody = rewardBody,
            rewardImage = rewardImage,
            tag = tag,
        });
    }

    private void QueueSelection(CrisisData crisis, List<MissionData> missions)
    {
        if (crisis == null || missions == null || missions.Count == 0)
        {
            LogMissionSelectionBlocked("QueueSelection", crisis, missions);
            return;
        }

        // Don't queue a duplicate Selection if one is already pending.
        foreach (var pending in modalQueue)
        {
            if (pending.kind == ModalKind.Selection)
            {
                Debug.Log("[UIManager] QueueSelection: skipping duplicate — a Selection modal is already queued.");
                return;
            }
        }

        EnqueueModal(new ModalRequest
        {
            kind = ModalKind.Selection,
            title = string.IsNullOrWhiteSpace(crisis.crisisName) ? "Choose a Mission" : crisis.crisisName,
            body = "Choose one mission to pursue during this crisis.",
            crisis = crisis,
            missions = missions,
            allowClose = false,
        });
    }

    public void ShowIndependenceDemand(IndependenceDemand demand, Action accept, Action reject)
    {
        if (demand == null) return;
        EnqueueModal(new ModalRequest {
            kind=ModalKind.Selection,
            title="Independence Ultimatum",
            body=$"{demand.subjectCivName} demands Full Independence. Rejecting the demand will begin a War of Independence.",
            allowClose=false,
            customOptions=new List<MissionSelectionPopupUI.OptionData> {
                new MissionSelectionPopupUI.OptionData { title="ACCEPT INDEPENDENCE",body="Peacefully release the subject as an independent civilization." },
                new MissionSelectionPopupUI.OptionData { title="REJECT DEMAND",body="Refuse separation and fight to preserve the empire." }
            },
            customActions=new List<Action> { accept,reject }
        });
    }

    private void EnqueueModal(ModalRequest request)
    {
        if (request == null) return;
        modalQueue.Enqueue(request);
        TryShowNextModal();
    }

    private void TryShowNextModal()
    {
        if (modalVisible || modalQueue.Count == 0) return;
        if (IsLoadingActive() || IsElectionDecisionActive ||
            (GameManager.Instance != null && GameManager.Instance.IsMatchConcluded)) return;

        while (modalQueue.Count > 0 && modalQueue.Peek().deferUntilCampaignHud &&
            (CivilizationManager.Instance == null || modalQueue.Peek().notificationCivilization == null ||
             modalQueue.Peek().notificationCivilization != CivilizationManager.Instance.playerCiv))
            modalQueue.Dequeue();
        if (modalQueue.Count == 0) return;
        Debug.Log($"[UIManager] TryShowNextModal: queue={modalQueue.Count} nextKind={modalQueue.Peek().kind}");
        var request = modalQueue.Peek();
        if (request.deferUntilCampaignHud && !CanShowWorldNotifications()) return;
        if (TryShowPrefabModal(request))
        {
            modalQueue.Dequeue();
            SuppressGameplayHudForMissionCrisisModal();
            modalVisible = true;
            StartModalWatchdog();
            Debug.Log($"[UIManager] Prefab modal shown for kind={request.kind}");
            return;
        }
        Debug.Log($"[UIManager] TryShowPrefabModal returned false for kind={request.kind}, falling back");

        EnsureMissionCrisisFallbackUi();
        if (rootObject == null || backdropObject == null)
        {
            // Fallback UI could not be created — discard the modal so the queue is not permanently blocked.
            Debug.LogWarning($"[UIManager] Could not create fallback mission/crisis UI; discarding queued modal. kind={request.kind} title={request.title}");
            modalQueue.Dequeue();
            return;
        }

        request = modalQueue.Dequeue();
    SuppressGameplayHudForMissionCrisisModal();
        backdropObject.SetActive(true);
        modalVisible = true;
        StartModalWatchdog();

        if (request.kind == ModalKind.Selection)
            ShowMissionCrisisFallbackSelection(request);
        else
            ShowMissionCrisisFallbackNarrative(request);
    }

    private void CloseCurrentMissionCrisisModal()
    {
        StopModalWatchdog();
        narrativeCloseAction = null;

        if (narrativePopupInstance != null)
            narrativePopupInstance.Hide();
        if (selectionPopupInstance != null)
            selectionPopupInstance.Hide();

        if (narrativePanel != null) narrativePanel.SetActive(false);
        if (selectionPanel != null) selectionPanel.SetActive(false);
        if (backdropObject != null) backdropObject.SetActive(false);
        if (rootObject != null) rootObject.SetActive(false);

        modalVisible = false;
        RestoreGameplayHudAfterMissionCrisisModal();
        Debug.Log("[UIManager] CloseCurrentMissionCrisisModal: modal closed and UI roots deactivated.");

        // If there are more queued narratives, show them first.
        if (modalQueue.Count > 0)
        {
            TryShowNextModal();
            return;
        }

        // Queue is empty. If there's a pending mission selection, show it now.
        if (pendingSelectionCrisis != null && subscribedCrisisManager != null
            && subscribedCrisisManager.GetActiveMission(GetPlayerCivilization()) == null)
        {
            var available = GetAvailableCrisisMissions(pendingSelectionCrisis);
            if (available.Count > 0)
            {
                ShowMissionSelectionDirectly(pendingSelectionCrisis, available);
                return;
            }
        }
    }

    /// <summary>
    /// Show the mission selection screen immediately, bypassing the modal queue.
    /// This is the single entry point for showing mission selection — never use QueueSelection.
    /// </summary>
    private void ShowMissionSelectionDirectly(CrisisData crisis, List<MissionData> missions)
    {
        if (crisis == null || missions == null || missions.Count == 0) return;
        if (IsElectionDecisionActive || IsLoadingActive())
        {
            QueueSelection(crisis, missions);
            return;
        }
        if (modalVisible)
        {
            Debug.Log("[UIManager] ShowMissionSelectionDirectly: a modal is already visible, deferring.");
            return;
        }

        EnsureMissionCrisisPrefabViews();

        if (selectionPopupInstance != null)
        {
            if (!selectionPopupInstance.gameObject.activeSelf)
                selectionPopupInstance.gameObject.SetActive(true);

            var request = new ModalRequest
            {
                kind = ModalKind.Selection,
                title = string.IsNullOrWhiteSpace(crisis.crisisName) ? "Choose a Mission" : crisis.crisisName,
                body = "Choose one mission to pursue during this crisis.",
                crisis = crisis,
                missions = missions,
                allowClose = false,
            };

            var options = BuildSelectionOptions(request);
            Debug.Log($"[UIManager] ShowMissionSelectionDirectly: title={request.title} optionCount={options?.Count}");
            selectionPopupInstance.Show(
                request.title,
                request.body,
                options,
                index => OnSelectionOptionChosen(request, index));

            SuppressGameplayHudForMissionCrisisModal();
            modalVisible = true;
            StartModalWatchdog();
            return;
        }

        // Fallback to queue if prefab not available
        Debug.Log("[UIManager] ShowMissionSelectionDirectly: no prefab instance, falling back to queue.");
        QueueSelection(crisis, missions);
    }

    private void PurgeSelectionModalsFromQueue()
    {
        if (modalQueue.Count == 0) return;
        var kept = new Queue<ModalRequest>();
        while (modalQueue.Count > 0)
        {
            var item = modalQueue.Dequeue();
            if (item.kind != ModalKind.Selection)
                kept.Enqueue(item);
        }
        while (kept.Count > 0)
            modalQueue.Enqueue(kept.Dequeue());
        Debug.Log($"[UIManager] PurgeSelectionModalsFromQueue: queue now has {modalQueue.Count} items.");
    }

    private void StartModalWatchdog()
    {
        StopModalWatchdog();
        modalWatchdog = StartCoroutine(ModalWatchdogCoroutine(30f));
    }

    private void StopModalWatchdog()
    {
        if (modalWatchdog != null)
        {
            StopCoroutine(modalWatchdog);
            modalWatchdog = null;
        }
    }

    private IEnumerator ModalWatchdogCoroutine(float timeout)
    {
        while (modalVisible)
        {
            yield return new WaitForSeconds(timeout);
            if (!modalVisible) break;
            bool prefabVisible = (selectionPopupInstance != null && selectionPopupInstance.IsVisible
                    && selectionPopupInstance.gameObject.activeInHierarchy)
                || (narrativePopupInstance != null && narrativePopupInstance.IsVisible
                    && narrativePopupInstance.gameObject.activeInHierarchy);
            bool fallbackVisible = (selectionPanel != null && selectionPanel.activeInHierarchy)
                || (narrativePanel != null && narrativePanel.activeInHierarchy);
            if (prefabVisible || fallbackVisible) continue;

            modalWatchdog = null;
            Debug.LogWarning($"[UIManager] Modal watchdog found no visible modal after {timeout}s; closing the stuck modal.");
            CloseCurrentMissionCrisisModal();
            yield break;
        }
        modalWatchdog = null;
    }

    private bool tacticalHudSuppressed;

    /// <summary>Hides the campaign top bar, unit HUD and minimap while the tactical battle UI owns the screen.</summary>
    public void SetTacticalBattleHudSuppressed(bool suppressed)
    {
        if (tacticalHudSuppressed == suppressed) return;
        tacticalHudSuppressed = suppressed;

        RefreshUIVisibility();
    }

    private void SuppressGameplayHudForMissionCrisisModal()
    {
        CaptureCampaignPresentation();
        UnitSelectionManager.Instance?.SetCampaignPresentationVisible(false);

        if (unitInfoPanel != null)
            unitInfoPanel.SetActive(false);
        if (gameplayHudRoot != null)
            gameplayHudRoot.SetActive(false);
        if (cachedMinimapUI != null)
            cachedMinimapUI.SetSuppressedByUI(true);
    }

    private void RestoreGameplayHudAfterMissionCrisisModal()
    {
        RefreshUIVisibility();
    }

    private bool TryShowPrefabModal(ModalRequest request)
    {
        EnsureMissionCrisisPrefabViews();
        Debug.Log($"[UIManager] TryShowPrefabModal: narrativePopup={narrativePopupInstance != null} selectionPopup={selectionPopupInstance != null} kind={request?.kind}");
        if (request == null) return false;

        if (request.kind == ModalKind.Narrative && narrativePopupInstance != null)
        {
            if (!narrativePopupInstance.gameObject.activeSelf)
                narrativePopupInstance.gameObject.SetActive(true);
            narrativePopupInstance.Show(
                request.title,
                request.body,
                request.image,
                request.rewardTitle,
                request.rewardBody,
                request.rewardImage,
                CloseCurrentMissionCrisisModal,
                tag: request.tag);
            return true;
        }

        if (request.kind == ModalKind.Selection && selectionPopupInstance != null)
        {
            if (!selectionPopupInstance.gameObject.activeSelf)
                selectionPopupInstance.gameObject.SetActive(true);
            var options = BuildSelectionOptions(request);
            if (options == null || options.Count == 0)
            {
                LogMissionSelectionBlocked("TryShowPrefabModal selection with no built options", request.crisis, request.missions);
            }
            Debug.Log($"[UIManager] Showing selection popup: title={request.title} optionCount={options?.Count} popupRoot={selectionPopupInstance.gameObject.name} active={selectionPopupInstance.gameObject.activeSelf}");
            selectionPopupInstance.Show(
                request.title,
                request.body,
                options,
                index => OnSelectionOptionChosen(request, index));
            Debug.Log($"[UIManager] Selection popup Show() called. IsVisible={selectionPopupInstance.IsVisible} go.activeSelf={selectionPopupInstance.gameObject.activeSelf}");
            return true;
        }

        Debug.Log($"[UIManager] TryShowPrefabModal: no matching handler for kind={request.kind}");
        return false;
    }

    private void EnsureMissionCrisisPrefabViews()
    {
        if (narrativePopupInstance == null)
        {
            // Prefer an existing scene instance over instantiating a duplicate.
            narrativePopupInstance = FindAnyObjectByType<MissionNarrativePopupUI>(FindObjectsInactive.Include);
            Debug.Log($"[UIManager] EnsurePrefabViews: FindAnyObjectByType<NarrativePopup> = {(narrativePopupInstance != null ? narrativePopupInstance.gameObject.name : "null")}");
            if (narrativePopupInstance == null && missionNarrativePopupPrefab != null)
            {
                narrativePopupInstance = Instantiate(missionNarrativePopupPrefab);
                narrativePopupInstance.gameObject.name = missionNarrativePopupPrefab.gameObject.name;
                Debug.Log($"[UIManager] Instantiated narrative popup: {narrativePopupInstance.gameObject.name}");
            }
            if (narrativePopupInstance != null)
                narrativePopupInstance.Hide();
        }

        if (selectionPopupInstance == null)
        {
            selectionPopupInstance = FindAnyObjectByType<MissionSelectionPopupUI>(FindObjectsInactive.Include);
            Debug.Log($"[UIManager] EnsurePrefabViews: FindAnyObjectByType<SelectionPopup> = {(selectionPopupInstance != null ? selectionPopupInstance.gameObject.name : "null")} prefab={(missionSelectionPopupPrefab != null ? missionSelectionPopupPrefab.gameObject.name : "null")}");
            if (selectionPopupInstance == null && missionSelectionPopupPrefab != null)
            {
                selectionPopupInstance = Instantiate(missionSelectionPopupPrefab);
                selectionPopupInstance.gameObject.name = missionSelectionPopupPrefab.gameObject.name;
                Debug.Log($"[UIManager] Instantiated selection popup: {selectionPopupInstance.gameObject.name}");
            }
            if (selectionPopupInstance != null)
                selectionPopupInstance.Hide();
        }

        // If the selection popup was still not found but the narrative popup contains
        // a MissionSelectionPopupUI child, use it instead of falling back to runtime UI.
        if (selectionPopupInstance == null && narrativePopupInstance != null)
        {
            selectionPopupInstance = narrativePopupInstance.GetComponentInChildren<MissionSelectionPopupUI>(true);
            Debug.Log($"[UIManager] EnsurePrefabViews: child fallback selectionPopup = {(selectionPopupInstance != null ? selectionPopupInstance.gameObject.name : "null")}");
        }
    }

    // Prefabs are standalone and contain their own Canvas; no popup parent resolution required.

    private void EnsureMissionCrisisFallbackUi()
    {
        if (rootObject != null) return;

        rootCanvas = ResolveMissionCrisisFallbackCanvas();
        if (rootCanvas == null)
        {
            Debug.LogWarning("UIManager: No Canvas found for mission/crisis fallback UI.");
            return;
        }

        rootObject = new GameObject("MissionCrisisRuntimeUI", typeof(RectTransform), typeof(CanvasRenderer));
        var rootRect = rootObject.GetComponent<RectTransform>();
        rootRect.SetParent(rootCanvas.transform, false);
        rootRect.anchorMin = Vector2.zero;
        rootRect.anchorMax = Vector2.one;
        rootRect.offsetMin = Vector2.zero;
        rootRect.offsetMax = Vector2.zero;
        rootRect.SetAsLastSibling();

        backdropObject = CreateMissionCrisisFallbackPanel("Backdrop", rootRect, new Color(0f, 0f, 0f, 0.78f));
        var backdropRect = backdropObject.GetComponent<RectTransform>();
        backdropRect.anchorMin = Vector2.zero;
        backdropRect.anchorMax = Vector2.one;
        backdropRect.offsetMin = Vector2.zero;
        backdropRect.offsetMax = Vector2.zero;
        backdropObject.SetActive(false);

        narrativePanel = BuildMissionCrisisFallbackNarrativePanel(rootRect);
        selectionPanel = BuildMissionCrisisFallbackSelectionPanel(rootRect);
    }

    private GameObject BuildMissionCrisisFallbackNarrativePanel(RectTransform parent)
    {
        var panel = CreateMissionCrisisFallbackPanel("NarrativePanel", parent, new Color(0.1f, 0.11f, 0.13f, 0.98f));
        var rect = panel.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.2f, 0.12f);
        rect.anchorMax = new Vector2(0.8f, 0.88f);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        var layout = panel.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(24, 24, 24, 24);
        layout.spacing = 16;
        layout.childControlHeight = true;
        layout.childControlWidth = true;
        layout.childForceExpandHeight = false;
        layout.childForceExpandWidth = true;

        panel.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.Unconstrained;

        narrativeTitle = CreateMissionCrisisFallbackText("Title", panel.transform, 30, FontStyles.Bold, TextAlignmentOptions.Center);
        narrativeTitle.color = Color.white;

        narrativeImage = CreateMissionCrisisFallbackImage("Image", panel.transform, true);
        var imageLayout = narrativeImage.gameObject.AddComponent<LayoutElement>();
        imageLayout.preferredHeight = 260f;
        imageLayout.minHeight = 180f;

        var scrollObject = new GameObject("BodyScroll", typeof(RectTransform), typeof(Image), typeof(Mask), typeof(ScrollRect), typeof(LayoutElement));
        scrollObject.transform.SetParent(panel.transform, false);
        var scrollRect = scrollObject.GetComponent<RectTransform>();
        scrollRect.anchorMin = new Vector2(0f, 0f);
        scrollRect.anchorMax = new Vector2(1f, 1f);
        scrollRect.offsetMin = Vector2.zero;
        scrollRect.offsetMax = Vector2.zero;
        scrollObject.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.04f);
        scrollObject.GetComponent<Mask>().showMaskGraphic = false;
        scrollObject.GetComponent<LayoutElement>().flexibleHeight = 1f;
        scrollObject.GetComponent<LayoutElement>().minHeight = 180f;

        var viewport = scrollObject.GetComponent<ScrollRect>();
        viewport.horizontal = false;
        viewport.movementType = ScrollRect.MovementType.Clamped;

        var content = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        content.transform.SetParent(scrollObject.transform, false);
        var contentRect = content.GetComponent<RectTransform>();
        contentRect.anchorMin = new Vector2(0f, 1f);
        contentRect.anchorMax = new Vector2(1f, 1f);
        contentRect.pivot = new Vector2(0.5f, 1f);
        contentRect.offsetMin = new Vector2(16f, 16f);
        contentRect.offsetMax = new Vector2(-16f, -16f);
        content.GetComponent<VerticalLayoutGroup>().childControlHeight = true;
        content.GetComponent<VerticalLayoutGroup>().childControlWidth = true;
        content.GetComponent<VerticalLayoutGroup>().childForceExpandHeight = false;
        content.GetComponent<VerticalLayoutGroup>().childForceExpandWidth = true;
        content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        narrativeBody = CreateMissionCrisisFallbackText("Body", content.transform, 22, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        narrativeBody.textWrappingMode = TextWrappingModes.Normal;
        narrativeBody.color = new Color(0.92f, 0.92f, 0.92f, 1f);

        viewport.content = contentRect;
        viewport.viewport = scrollObject.GetComponent<RectTransform>();

        narrativeCloseButton = CreateMissionCrisisFallbackButton("CloseButton", panel.transform, out narrativeCloseText);
        narrativeCloseText.text = "Continue";
        narrativeCloseButton.onClick.AddListener(OnMissionCrisisFallbackNarrativeCloseClicked);

        panel.SetActive(false);
        return panel;
    }

    private GameObject BuildMissionCrisisFallbackSelectionPanel(RectTransform parent)
    {
        var panel = CreateMissionCrisisFallbackPanel("SelectionPanel", parent, new Color(0.1f, 0.11f, 0.13f, 0.98f));
        var rect = panel.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.08f, 0.08f);
        rect.anchorMax = new Vector2(0.92f, 0.92f);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        var layout = panel.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(24, 24, 24, 24);
        layout.spacing = 16;
        layout.childControlHeight = true;
        layout.childControlWidth = true;
        layout.childForceExpandHeight = false;
        layout.childForceExpandWidth = true;

        selectionTitle = CreateMissionCrisisFallbackText("SelectionTitle", panel.transform, 30, FontStyles.Bold, TextAlignmentOptions.Center);
        selectionTitle.color = Color.white;

        selectionSubtitle = CreateMissionCrisisFallbackText("SelectionSubtitle", panel.transform, 22, FontStyles.Normal, TextAlignmentOptions.Center);
        selectionSubtitle.color = new Color(0.9f, 0.9f, 0.9f, 1f);

        var gridObject = new GameObject("MissionGrid", typeof(RectTransform), typeof(GridLayoutGroup), typeof(ContentSizeFitter), typeof(LayoutElement));
        gridObject.transform.SetParent(panel.transform, false);
        selectionGrid = gridObject.transform;

        var gridRect = gridObject.GetComponent<RectTransform>();
        gridRect.anchorMin = new Vector2(0f, 0f);
        gridRect.anchorMax = new Vector2(1f, 1f);
        gridRect.offsetMin = Vector2.zero;
        gridRect.offsetMax = Vector2.zero;

        var grid = gridObject.GetComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2(360f, 300f);
        grid.spacing = new Vector2(16f, 16f);
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = 2;
        grid.childAlignment = TextAnchor.UpperCenter;

        gridObject.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        gridObject.GetComponent<LayoutElement>().flexibleHeight = 1f;

        selectionCloseButton = CreateMissionCrisisFallbackButton("SelectionCloseButton", panel.transform, out selectionCloseText);
        selectionCloseText.text = "Decide Later";
        selectionCloseButton.onClick.AddListener(CloseCurrentMissionCrisisModal);

        panel.SetActive(false);
        return panel;
    }

    private void ShowMissionCrisisFallbackNarrative(ModalRequest request)
    {
        selectionPanel.SetActive(false);
        narrativePanel.SetActive(true);

        narrativeTitle.text = request.title;
        narrativeBody.text = BuildRuntimeNarrativeBody(request);
        narrativeCloseAction = request.onConfirm;
        narrativeCloseText.text = request.onConfirm != null ? "Accept" : "Continue";

        if (request.image != null)
        {
            narrativeImage.sprite = request.image;
            narrativeImage.preserveAspect = true;
            narrativeImage.gameObject.SetActive(true);
        }
        else
        {
            narrativeImage.sprite = null;
            narrativeImage.gameObject.SetActive(false);
        }
    }

    private void ShowMissionCrisisFallbackSelection(ModalRequest request)
    {
        narrativePanel.SetActive(false);
        selectionPanel.SetActive(true);

        selectionTitle.text = string.IsNullOrWhiteSpace(request.title)
            ? "Choose a Mission"
            : request.title;
        selectionSubtitle.text = string.IsNullOrWhiteSpace(request.body)
            ? string.Empty
            : request.body;

        foreach (Transform child in selectionGrid)
            Destroy(child.gameObject);

        if (request.customOptions != null)
        {
            for (int i=0;i<request.customOptions.Count;i++)
            {
                int optionIndex=i;
                var option=request.customOptions[i];
                var button=CreateMissionCrisisFallbackButton(option.title,selectionGrid,out var label);
                label.text=$"{option.title}\n\n{option.body}";
                button.interactable=option.interactable;
                button.onClick.AddListener(()=>OnSelectionOptionChosen(request,optionIndex));
            }
        }
        else
        {
            var missions = request.missions ?? new List<MissionData>();
            foreach (var mission in missions)
                BuildMissionCrisisFallbackMissionCard(selectionGrid, mission, request.crisis);
        }

        // Selection must be chosen; hide the close/defer button.
        selectionCloseButton.gameObject.SetActive(false);
    }

    private string BuildRuntimeNarrativeBody(ModalRequest request)
    {
        if (request == null) return string.Empty;

        var builder = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(request.body))
            builder.Append(request.body.Trim());

        if (!string.IsNullOrWhiteSpace(request.rewardTitle) || !string.IsNullOrWhiteSpace(request.rewardBody))
        {
            if (builder.Length > 0) builder.Append("\n\n");
            if (!string.IsNullOrWhiteSpace(request.rewardTitle))
                builder.AppendLine(request.rewardTitle.Trim());
            if (!string.IsNullOrWhiteSpace(request.rewardBody))
                builder.Append(request.rewardBody.Trim());
        }

        return builder.ToString();
    }

    private List<MissionSelectionPopupUI.OptionData> BuildSelectionOptions(ModalRequest request)
    {
        if (request?.customOptions != null) return request.customOptions;
        var options = new List<MissionSelectionPopupUI.OptionData>(4);
        if (request?.missions == null) return options;

        int count = Mathf.Min(4, request.missions.Count);
        for (int i = 0; i < count; i++)
        {
            var mission = request.missions[i];
            string remark = null;
            bool open = mission != null && (subscribedCrisisManager == null || subscribedCrisisManager.CanChooseMission(GetPlayerCivilization(), mission, request.crisis, out remark));
            var reward = mission?.rewardTiers?.LastOrDefault(tier => tier != null && tier.rewardLegacy != null)?.rewardLegacy;
            DescribeMission(mission, out string description, out var goals, out var conditions);
            options.Add(new MissionSelectionPopupUI.OptionData
            {
                remark = remark,
                description = description,
                goals = goals,
                conditions = conditions,
                buttonLabel = mission != null && mission.missionName != null && mission.missionName.StartsWith("Oath", StringComparison.Ordinal) ? "Swear This Oath" : "Choose This Mission",
                rewardName = reward != null ? reward.legacyName : null,
                rewardWords = reward != null ? reward.description : null,
                rewardIcon = reward != null ? reward.icon : null,
                title = mission != null ? mission.missionName : string.Empty,
                body = BuildMissionCardText(mission),
                splash = mission != null && mission.splashImage != null ? mission.splashImage : mission != null ? mission.icon : null,
                interactable = open,
            });
        }

        return options;
    }

    private void OnSelectionOptionChosen(ModalRequest request, int index)
    {
        if (request?.customActions != null)
        {
            if (index < 0 || index >= request.customActions.Count) return;
            var action=request.customActions[index];
            CloseCurrentMissionCrisisModal();
            action?.Invoke();
            return;
        }
        if (request?.missions == null || index < 0 || index >= request.missions.Count)
        {
            ShowNotification("That mission option is not available.");
            return;
        }

        OnChooseMissionClicked(request.crisis, request.missions[index]);
    }

    private void BuildMissionCrisisFallbackMissionCard(Transform parent, MissionData mission, CrisisData crisis)
    {
        var card = CreateMissionCrisisFallbackPanel(mission != null ? mission.missionName : "MissionCard", parent as RectTransform, new Color(0.15f, 0.18f, 0.2f, 1f));
        var layout = card.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(16, 16, 16, 16);
        layout.spacing = 10;
        layout.childControlHeight = true;
        layout.childControlWidth = true;
        layout.childForceExpandHeight = false;
        layout.childForceExpandWidth = true;

        var image = CreateMissionCrisisFallbackImage("Splash", card.transform, true);
        image.sprite = mission != null && mission.splashImage != null ? mission.splashImage : mission != null ? mission.icon : null;
        image.gameObject.SetActive(image.sprite != null);
        var imageLayout = image.gameObject.AddComponent<LayoutElement>();
        imageLayout.preferredHeight = 110f;

        var title = CreateMissionCrisisFallbackText("Title", card.transform, 24, FontStyles.Bold, TextAlignmentOptions.Center);
        title.text = mission != null && !string.IsNullOrWhiteSpace(mission.missionName) ? mission.missionName : "Unnamed Mission";
        title.color = Color.white;

        var body = CreateMissionCrisisFallbackText("Body", card.transform, 18, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        body.text = BuildMissionCardText(mission);
        body.color = new Color(0.92f, 0.92f, 0.92f, 1f);

        var spacer = new GameObject("Spacer", typeof(RectTransform), typeof(LayoutElement));
        spacer.transform.SetParent(card.transform, false);
        spacer.GetComponent<LayoutElement>().flexibleHeight = 1f;

        var chooseButton = CreateMissionCrisisFallbackButton("ChooseButton", card.transform, out var chooseText);
        chooseText.text = "Choose Mission";
        chooseButton.onClick.AddListener(() => OnChooseMissionClicked(crisis, mission));
    }

    private void OnChooseMissionClicked(CrisisData crisis, MissionData mission)
    {
        var civ = GetPlayerCivilization();
        if (civ == null || mission == null || subscribedCrisisManager == null)
        {
            ShowNotification("Mission selection is not ready yet.");
            return;
        }

        if (subscribedCrisisManager.StartMission(civ, mission, knowingItIsHard: true))
        {
            pendingSelectionCrisis = null;
            PurgeSelectionModalsFromQueue();
            CloseCurrentMissionCrisisModal();
            return;
        }

        ShowNotification($"Could not start mission '{mission.missionName}'.");
    }

    private void OnMissionCrisisFallbackNarrativeCloseClicked()
    {
        var action = narrativeCloseAction;
        CloseCurrentMissionCrisisModal();
        action?.Invoke();
    }

    private List<MissionData> GetAvailableCrisisMissions(CrisisData crisis)
    {
        var result = new List<MissionData>();
        if (crisis == null || subscribedCrisisManager == null) return result;

        var civ = GetPlayerCivilization();
        if (civ == null) return result;

        return subscribedCrisisManager.GetMissionsToChoose(civ, crisis);
    }

    private Civilization GetPlayerCivilization()
    {
        if (CivilizationManager.Instance != null && CivilizationManager.Instance.playerCiv != null)
            return CivilizationManager.Instance.playerCiv;

        if (TurnManager.Instance != null)
            return TurnManager.Instance.playerCiv;

        return null;
    }

    private bool IsPlayerCivilization(Civilization civ)
    {
        var player = GetPlayerCivilization();
        return civ != null && player != null && civ == player;
    }

    private string ResolveMissionStartBody(MissionData mission, Civilization civ)
    {
        if (mission == null) return string.Empty;

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(mission.flavorText)) parts.Add(MissionNarrativeFormatter.Resolve(mission.flavorText.Trim(),mission,subscribedCrisisManager,civ));
        if (!string.IsNullOrWhiteSpace(mission.description)) parts.Add(MissionNarrativeFormatter.Resolve(mission.description.Trim(),mission,subscribedCrisisManager,civ));

        return string.Join("\n\n", parts);
    }

    // What a mission asks for, in pieces. Goals the description already names word for word are not repeated.
    private void DescribeMission(MissionData mission, out string description, out List<string> goals, out List<string> conditions)
    {
        description = string.Empty;
        goals = new List<string>();
        conditions = new List<string>();
        if (mission == null) return;
        string Resolve(string text) => MissionNarrativeFormatter.Resolve(text.Trim(), mission, subscribedCrisisManager, GetPlayerCivilization());
        if (!string.IsNullOrWhiteSpace(mission.description)) description = Resolve(mission.description);
        foreach (var objective in mission.objectives ?? new List<MissionData.Objective>())
        {
            if (objective == null) continue;
            string goal = !string.IsNullOrWhiteSpace(objective.description) ? Resolve(objective.description) : !string.IsNullOrWhiteSpace(objective.objectiveName) ? Resolve(objective.objectiveName) : null;
            if (goal != null && description.IndexOf(goal, StringComparison.OrdinalIgnoreCase) < 0) goals.Add(goal);
        }
        foreach (var constraint in mission.constraints ?? Array.Empty<MissionData.MissionConstraint>())
        {
            string line = FormatMissionConstraint(constraint, mission);
            if (!string.IsNullOrWhiteSpace(line)) conditions.Add(line);
        }
    }

    private string BuildMissionCardText(MissionData mission)
    {
        if (mission == null) return string.Empty;

        var sb = new StringBuilder();

        string resolvedDescription = string.Empty;
        if (!string.IsNullOrWhiteSpace(mission.description))
        {
            resolvedDescription = MissionNarrativeFormatter.Resolve(mission.description.Trim(),mission,subscribedCrisisManager,GetPlayerCivilization());
            sb.AppendLine(resolvedDescription);
        }

        if (mission.objectives != null && mission.objectives.Count > 0)
        {
            // Objectives the description already states word for word are not listed a second time.
            var objectiveLines = new List<string>();
            int count = Mathf.Min(3, mission.objectives.Count);
            for (int i = 0; i < count; i++)
            {
                var objective = mission.objectives[i];
                if (objective == null) continue;

                string label = !string.IsNullOrWhiteSpace(objective.description)
                    ? MissionNarrativeFormatter.Resolve(objective.description.Trim(),mission,subscribedCrisisManager,GetPlayerCivilization())
                    : objective.type.ToString();
                if (resolvedDescription.IndexOf(label, StringComparison.OrdinalIgnoreCase) >= 0) continue;
                objectiveLines.Add(label);
            }

            if (objectiveLines.Count > 0)
            {
                if (sb.Length > 0) sb.AppendLine();
                sb.AppendLine("Objectives:");
                foreach (string line in objectiveLines)
                    sb.Append("• ").AppendLine(line);
            }
        }

        if (mission.constraints != null && mission.constraints.Length > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Constraints:");
            foreach (var constraint in mission.constraints)
            {
                string line = FormatMissionConstraint(constraint, mission);
                if (!string.IsNullOrWhiteSpace(line))
                    sb.Append("• ").AppendLine(line);
            }
        }

        return sb.ToString().Trim();
    }

    private string FormatMissionConstraint(MissionData.MissionConstraint constraint, MissionData mission)
    {
        if (constraint == null) return string.Empty;

        string activationText = string.Empty;
        if (constraint.activatesAfterObjectiveIndex >= 0)
        {
            int objectiveNumber = constraint.activatesAfterObjectiveIndex + 1;
            activationText = $" after objective {objectiveNumber}";
        }

        return constraint.type switch
        {
            MissionData.ConstraintType.NoUnitLosses => BuildNoUnitLossesConstraintText(constraint, activationText),
            MissionData.ConstraintType.MaintainImprovementCount => BuildMaintainCountConstraintText(
                constraint,
                activationText,
                "improvement",
                GetImprovementConstraintTargetLabel(constraint),
                mission),
            MissionData.ConstraintType.MaintainBuildingCount => BuildMaintainCountConstraintText(
                constraint,
                activationText,
                "building",
                GetBuildingConstraintTargetLabel(constraint),
                mission),
            MissionData.ConstraintType.NoBandLosses => $"Lose no Bands to destruction or capture{activationText}.",
            MissionData.ConstraintType.NoBandDestruction => $"Lose no Bands to destruction{activationText}.",
            MissionData.ConstraintType.NoBandCapture => $"Lose no Bands to capture{activationText}.",
            MissionData.ConstraintType.NoStarvation => $"Never let a Band starve{activationText}.",
            MissionData.ConstraintType.MaximumPopulationLossPercent => $"Lose no more than {constraint.targetValue}% of your starting population{activationText}.",
            MissionData.ConstraintType.MinimumBandPopulation => $"Keep at least {constraint.targetValue} people in your Bands{activationText}.",
            MissionData.ConstraintType.MinimumBandCount => $"Keep at least {constraint.targetValue} Band(s){activationText}.",
            _ => string.IsNullOrWhiteSpace(constraint.failureFlavorText)
                ? $"Must satisfy mission constraint{activationText}."
                : constraint.failureFlavorText.Trim(),
        };
    }

    private string BuildNoUnitLossesConstraintText(MissionData.MissionConstraint constraint, string activationText)
    {
        string target = GetUnitConstraintTargetLabel(constraint);
        if (string.IsNullOrWhiteSpace(target))
            return $"Do not lose any units{activationText}.";

        return $"Do not lose {target}{activationText}.";
    }

    private string BuildMaintainCountConstraintText(
        MissionData.MissionConstraint constraint,
        string activationText,
        string noun,
        string targetLabel,
        MissionData mission)
    {
        string comparison = constraint.comparison switch
        {
            MissionData.CountComparison.AtLeast => $"Maintain at least {constraint.targetValue}",
            MissionData.CountComparison.AtMost => $"Maintain at most {constraint.targetValue}",
            _ => $"Maintain exactly {constraint.targetValue}",
        };

        string suffix = string.IsNullOrWhiteSpace(targetLabel) ? $" {noun}" : $" {targetLabel}";
        string sentence = comparison + suffix + activationText + ".";

        if (!string.IsNullOrWhiteSpace(constraint.failureFlavorText))
            sentence += $" Fails if {constraint.failureFlavorText.Trim()}";

        return sentence;
    }

    private string GetUnitConstraintTargetLabel(MissionData.MissionConstraint constraint)
    {
        if (constraint == null) return string.Empty;

        if (constraint.specificUnit != null)
            return $"the {constraint.specificUnit.unitName}";

        var parts = new List<string>();

        if (constraint.specificUnits != null)
        {
            foreach (var unit in constraint.specificUnits)
            {
                if (unit != null)
                    parts.Add(unit.unitName);
            }
        }

        if (constraint.specificWorkerUnits != null)
        {
            foreach (var worker in constraint.specificWorkerUnits)
            {
                if (worker != null)
                    parts.Add(worker.unitName);
            }
        }

        if (parts.Count > 0)
            return $"any of these units: {string.Join(", ", parts)}";

        if (constraint.specificCategories != null && constraint.specificCategories.Length > 0)
            return $"any {string.Join(" or ", constraint.specificCategories)} units";

        return string.Empty;
    }

    private string GetImprovementConstraintTargetLabel(MissionData.MissionConstraint constraint)
    {
        if (constraint == null) return string.Empty;
        if (constraint.specificImprovement != null)
            return $"{constraint.specificImprovement.improvementName} improvements";

        if (constraint.specificImprovements != null)
        {
            var names = new List<string>();
            foreach (var improvement in constraint.specificImprovements)
            {
                if (improvement != null)
                    names.Add(improvement.improvementName);
            }

            if (names.Count > 0)
                return $"improvements of these types: {string.Join(", ", names)}";
        }

        return "improvements";
    }

    private string GetBuildingConstraintTargetLabel(MissionData.MissionConstraint constraint)
    {
        if (constraint == null) return string.Empty;
        if (constraint.specificBuilding != null)
            return $"{constraint.specificBuilding.buildingName} buildings";

        if (constraint.specificBuildings != null)
        {
            var names = new List<string>();
            foreach (var building in constraint.specificBuildings)
            {
                if (building != null)
                    names.Add(building.buildingName);
            }

            if (names.Count > 0)
                return $"buildings of these types: {string.Join(", ", names)}";
        }

        return "buildings";
    }

    private bool TryGetRewardDisplay(CrisisManager.MissionState state, out string rewardTitle, out string rewardBody, out Sprite rewardSprite)
    {
        rewardTitle = null;
        rewardBody = null;
        rewardSprite = null;

        var mission = state?.mission;
        var tiers = mission?.rewardTiers;
        if (tiers == null || tiers.Length == 0) return false;

        MissionData.RewardTier chosenTier = null;
        foreach (var tier in tiers)
        {
            if (tier == null || tier.rewardLegacy == null) continue;
            if (state.CompletedObjectiveCount < tier.requiredObjectivesCompleted) continue;

            if (chosenTier == null || tier.requiredObjectivesCompleted > chosenTier.requiredObjectivesCompleted)
                chosenTier = tier;
        }

        if (chosenTier == null || chosenTier.rewardLegacy == null) return false;

        var legacy = chosenTier.rewardLegacy;
        rewardTitle = string.IsNullOrWhiteSpace(chosenTier.tierName) || chosenTier.tierName.Trim() == legacy.legacyName
            ? legacy.legacyName
            : $"{chosenTier.tierName}: {legacy.legacyName}";

        var parts = new List<string>();
        // What it does comes first.
        if (!string.IsNullOrWhiteSpace(legacy.description))
            parts.Add(legacy.description.Trim());
        else if (!string.IsNullOrWhiteSpace(legacy.flavorText))
            parts.Add(legacy.flavorText.Trim());
        if (!string.IsNullOrWhiteSpace(chosenTier.completionFlavorText))
            parts.Add(chosenTier.completionFlavorText.Trim());

        rewardBody = string.Join("\n", parts);
        rewardSprite = legacy.bannerImage != null ? legacy.bannerImage : legacy.icon;
        return true;
    }

    private Canvas ResolveMissionCrisisFallbackCanvas()
    {
        if (gameplayHudRoot != null)
        {
            var canvas = gameplayHudRoot.GetComponentInParent<Canvas>();
            if (canvas != null) return canvas;
        }

        if (notificationPanel != null)
        {
            var canvas = notificationPanel.GetComponentInParent<Canvas>();
            if (canvas != null) return canvas;
        }

        return FindAnyObjectByType<Canvas>();
    }

    private GameObject CreateMissionCrisisFallbackPanel(string name, RectTransform parent, Color color)
    {
        var panel = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        panel.transform.SetParent(parent, false);
        panel.GetComponent<Image>().color = color;
        return panel;
    }

    private Image CreateMissionCrisisFallbackImage(string name, Transform parent, bool preserveAspect)
    {
        var imageObject = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        imageObject.transform.SetParent(parent, false);
        var image = imageObject.GetComponent<Image>();
        image.color = Color.white;
        image.preserveAspect = preserveAspect;
        return image;
    }

    private TextMeshProUGUI CreateMissionCrisisFallbackText(string name, Transform parent, float fontSize, FontStyles style, TextAlignmentOptions alignment)
    {
        var textObject = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI), typeof(LayoutElement));
        textObject.transform.SetParent(parent, false);
        var text = textObject.GetComponent<TextMeshProUGUI>();
        text.font = defaultFont;
        text.fontSize = fontSize;
        text.fontStyle = style;
        text.alignment = alignment;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.text = string.Empty;
        return text;
    }

    private Button CreateMissionCrisisFallbackButton(string name, Transform parent, out TextMeshProUGUI buttonText)
    {
        var buttonObject = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(LayoutElement));
        buttonObject.transform.SetParent(parent, false);
        buttonObject.GetComponent<Image>().color = new Color(0.66f, 0.48f, 0.23f, 1f);

        var layout = buttonObject.GetComponent<LayoutElement>();
        layout.preferredHeight = 44f;

        var button = buttonObject.GetComponent<Button>();

        var textObject = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        textObject.transform.SetParent(buttonObject.transform, false);
        var textRect = textObject.GetComponent<RectTransform>();
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = Vector2.zero;
        textRect.offsetMax = Vector2.zero;

        buttonText = textObject.GetComponent<TextMeshProUGUI>();
        buttonText.font = defaultFont;
        buttonText.fontSize = 20f;
        buttonText.fontStyle = FontStyles.Bold;
        buttonText.alignment = TextAlignmentOptions.Center;
        buttonText.color = new Color(0.08f, 0.08f, 0.08f, 1f);

        return button;
    }
}
