using System.Collections;
using System.Linq;
using UnityEngine;

public class HudController : MonoBehaviour
{
    [Header("Root")]
    [SerializeField] private GameObject hudRoot;

    [Header("HUD Sections")]
    [SerializeField] private HudTopBar topBar;
    [SerializeField] private HudScienceProgress scienceProgress;
    [SerializeField] private HudCultureProgress cultureProgress;
    [SerializeField] private HudCrisisMissionDropdown crisisMissionDropdown;
    [SerializeField] private HudBreakdownService breakdownService;
    [SerializeField] private HudGovernmentDropdown governmentDropdown;
    [SerializeField] private HudPoliticalAffairsDropdown politicalAffairsDropdown;

    private Civilization currentCiv;
    private bool subscribedToTurnManager;
    private Civilization observedCiv;
    private Coroutine waitForLoadingRoutine;
    private bool aiTurnRefreshPending;
    private float nextAiTurnRefresh;
    private const float AiTurnRefreshInterval = 0.2f;

    private void Awake()
    {
        if (hudRoot == null)
            hudRoot = gameObject;

        AutoFindMissingReferences();
    }

    private void OnEnable()
    {
        if (GameManager.Instance != null)
            GameManager.Instance.OnGameStarted += HandleGameStarted;

        StartCoroutine(DelayedInitialBind());
    }

    private void OnDisable()
    {
        if (GameManager.Instance != null)
            GameManager.Instance.OnGameStarted -= HandleGameStarted;

        if (TurnManager.Instance != null && subscribedToTurnManager)
            TurnManager.Instance.OnTurnChanged -= HandleTurnChanged;
        UnsubscribeFromCivEvents();

        waitForLoadingRoutine = null;
        aiTurnRefreshPending = false;
        subscribedToTurnManager = false;
    }

    private IEnumerator DelayedInitialBind()
    {
        yield return null;
        TrySubscribeToTurnManager();
        ResolveAndBindPlayerCivilization();
    }

    private void HandleGameStarted()
    {
        TrySubscribeToTurnManager();
        ResolveAndBindPlayerCivilization();
    }

    private void TrySubscribeToTurnManager()
    {
        if (subscribedToTurnManager) return;
        if (TurnManager.Instance == null) return;

        TurnManager.Instance.OnTurnChanged += HandleTurnChanged;
        subscribedToTurnManager = true;
    }

    private void HandleTurnChanged(Civilization civ, int turn)
    {
        if (civ != null && civ.isPlayerControlled)
            currentCiv = civ;

        if (currentCiv == null)
            currentCiv = ResolvePlayerCivilization();
        SubscribeToCivEvents(currentCiv);

        if (civ != null && !civ.isPlayerControlled)
        {
            aiTurnRefreshPending = true;
            return;
        }
        aiTurnRefreshPending = false;
        RefreshAll();
    }

    private void LateUpdate()
    {
        if (!aiTurnRefreshPending || Time.unscaledTime < nextAiTurnRefresh) return;
        aiTurnRefreshPending = false;
        nextAiTurnRefresh = Time.unscaledTime + AiTurnRefreshInterval;
        RefreshAll();
    }

    private void ResolveAndBindPlayerCivilization()
    {
        currentCiv = ResolvePlayerCivilization();
        SubscribeToCivEvents(currentCiv);
        RefreshAll();
    }

    private Civilization ResolvePlayerCivilization()
    {
        var allCivs = CivilizationManager.Instance?.GetAllCivs();
        if (allCivs != null)
        {
            var player = allCivs.FirstOrDefault(c => c != null && c.isPlayerControlled);
            if (player != null)
                return player;
        }

        var currentTurnCiv = TurnManager.Instance?.GetCurrentCivilization();
        if (currentTurnCiv != null && currentTurnCiv.isPlayerControlled)
            return currentTurnCiv;

        return currentCiv;
    }

    public void RefreshAll()
    {
        bool showHud = !IsLoadingActive();

        // Never deactivate our own GameObject: that would stop this controller from
        // ever turning the HUD back on once loading finishes.
        if (hudRoot != null && hudRoot != gameObject)
            hudRoot.SetActive(showHud);
        else if (TryGetComponent(out Canvas canvas))
            canvas.enabled = showHud;

        if (!showHud)
        {
            if (waitForLoadingRoutine == null && isActiveAndEnabled)
                waitForLoadingRoutine = StartCoroutine(RefreshWhenLoadingEnds());
            return;
        }

        if (currentCiv == null)
            currentCiv = ResolvePlayerCivilization();
        if (currentCiv == null)
            return;

        int round = TurnManager.Instance != null ? TurnManager.Instance.round : 0;

        if (breakdownService != null)
            breakdownService.SetCurrentCivilization(currentCiv, round);


        if (topBar != null)
            topBar.Bind(currentCiv);

        if (scienceProgress != null)
            scienceProgress.Bind(currentCiv);

        if (cultureProgress != null)
            cultureProgress.Bind(currentCiv);

        // The dropdowns are only filled where they are on display.
        if (crisisMissionDropdown != null && crisisMissionDropdown.isActiveAndEnabled)
            crisisMissionDropdown.SetCurrentCivilization(currentCiv);

        if (governmentDropdown != null && governmentDropdown.isActiveAndEnabled)
            governmentDropdown.Bind(currentCiv);

        if (politicalAffairsDropdown != null && politicalAffairsDropdown.isActiveAndEnabled)
            politicalAffairsDropdown.Bind(currentCiv);
    }

    private IEnumerator RefreshWhenLoadingEnds()
    {
        while (IsLoadingActive())
            yield return null;
        waitForLoadingRoutine = null;
        ResolveAndBindPlayerCivilization();
    }

    private void SubscribeToCivEvents(Civilization civ)
    {
        if (observedCiv == civ)
            return;

        UnsubscribeFromCivEvents();
        observedCiv = civ;
        if (observedCiv == null)
            return;

        observedCiv.OnTechStarted += HandleProgressSelectionChanged;
        observedCiv.OnCultureStarted += HandleCultureSelectionChanged;
        observedCiv.OnFoodChanged += HandleFoodChanged;
        observedCiv.OnResourceChanged += HandleResourceChanged;
        observedCiv.OnYieldRatesChanged += RefreshAll;
    }

    private void UnsubscribeFromCivEvents()
    {
        if (observedCiv == null)
            return;

        observedCiv.OnTechStarted -= HandleProgressSelectionChanged;
        observedCiv.OnCultureStarted -= HandleCultureSelectionChanged;
        observedCiv.OnFoodChanged -= HandleFoodChanged;
        observedCiv.OnResourceChanged -= HandleResourceChanged;
        observedCiv.OnYieldRatesChanged -= RefreshAll;
        observedCiv = null;
    }

    private void HandleProgressSelectionChanged(TechData _)
    {
        RefreshAll();
    }

    private void HandleFoodChanged(int amount, int delta)
    {
        if (topBar != null)
            topBar.Bind(currentCiv);
    }

    private void HandleResourceChanged(ResourceData resource, int amount)
    {
        if (topBar != null)
            topBar.Bind(currentCiv);
    }

    private void HandleCultureSelectionChanged(CultureData _)
    {
        RefreshAll();
    }

    private bool IsLoadingActive()
    {
        return LoadingPanelController.Instance != null && LoadingPanelController.Instance.IsUiBlocked;
    }

    private void AutoFindMissingReferences()
    {
        if (topBar == null)
            topBar = GetComponentInChildren<HudTopBar>(true);


        if (scienceProgress == null)
            scienceProgress = GetComponentInChildren<HudScienceProgress>(true);

        if (cultureProgress == null)
            cultureProgress = GetComponentInChildren<HudCultureProgress>(true);

        if (crisisMissionDropdown == null)
            crisisMissionDropdown = GetComponentInChildren<HudCrisisMissionDropdown>(true);

        if (breakdownService == null)
            breakdownService = GetComponentInChildren<HudBreakdownService>(true);

        if (governmentDropdown == null)
            governmentDropdown = GetComponentInChildren<HudGovernmentDropdown>(true);

        if (politicalAffairsDropdown == null)
            politicalAffairsDropdown = GetComponentInChildren<HudPoliticalAffairsDropdown>(true);
    }
}
