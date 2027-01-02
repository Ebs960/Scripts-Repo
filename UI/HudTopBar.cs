// Assets/Scripts/UI/HudTopBar.cs
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using static GameManager;

/// <summary>
/// Top bar HUD widget showing:
/// - Civilization name and round
/// - Yield displays (food, gold, policy points with per-turn deltas)
/// - Resource category displays (manually placed widgets)
/// </summary>
public partial class HudTopBar : MonoBehaviour
{
    [Header("Layout")]
    [Tooltip("Arrange the main screen in four corners. Off brings back the arrangement of the prefab.")]
    [SerializeField] private bool fourCorners = true;

    [Header("Info Display")]
    [SerializeField] private TextMeshProUGUI civNameText;
    [SerializeField] private RectTransform campaignBar;
    [SerializeField] private TextMeshProUGUI roundText;
    [SerializeField] private TextMeshProUGUI seasonText;
    [SerializeField] private TextMeshProUGUI worldViewText;

    [Header("Yield Widgets")]
    [SerializeField] private HudYieldWidget foodYieldWidget;
    [SerializeField] private HudYieldWidget goldYieldWidget;
    [SerializeField] private HudYieldWidget policyYieldWidget;
    [SerializeField] private HudYieldWidget faithYieldWidget;

    [Header("Resource Categories (Manually Placed)")]
    [SerializeField] private HudResourceCategoryWidget[] resourceCategoryWidgets = new HudResourceCategoryWidget[6];
    [SerializeField] private ResourceCategory[] allResourceCategories = new ResourceCategory[6];

    [Header("Panel Buttons (optional)")]
    [SerializeField] private Button religionButton;
    [SerializeField] private Button policyButton;
    [SerializeField] private Button diplomacyButton;
    [SerializeField] private Button equipmentButton;
    [SerializeField] private Button tradeButton;
    [SerializeField] private Button endTurnButton;

    [Header("Layer Dropdown (optional)")]
    [SerializeField] private TMP_Dropdown layerDropdown;
    
    [Header("Turn Change UI (optional)")]
    [SerializeField] private GameObject turnChangePanel;
    [SerializeField] private Image turnChangeIcon;
    [SerializeField] private TextMeshProUGUI turnChangeText;

    private Civilization currentCiv;
    private readonly List<PlanetLayerType> layerDropdownMapping = new();

    private bool listenersWired;
    private UnityEngine.Events.UnityAction religionAction;
    private UnityEngine.Events.UnityAction policyAction;
    private UnityEngine.Events.UnityAction diplomacyAction;
    private UnityEngine.Events.UnityAction equipmentAction;
    private UnityEngine.Events.UnityAction tradeAction;
    private float nextTradeRefresh;
    private UnityEngine.Events.UnityAction endTurnAction;
    private UnityEngine.Events.UnityAction<int> layerChangedAction;
    private bool isSubscribedToTurnChanges;
    private bool isSubscribedToWorldView;

    /// <summary>
    /// Bind this widget to a civilization and populate displays.
    /// </summary>
    public void Bind(Civilization civ)
    {
        currentCiv = civ;
        if (currentCiv == null)
        {
            Debug.LogWarning("HudTopBar.Bind: Civilization is null");
            return;
        }

        if (civNameText != null)
            civNameText.text = currentCiv.civData != null && !string.IsNullOrEmpty(currentCiv.civData.civName) ? currentCiv.civData.civName : (currentCiv.name ?? "Unknown");

        if (roundText != null)
        {
            var round = TurnManager.Instance?.round ?? 0;
            roundText.text = $"Turn {round}";
        }

        RefreshSeasonDisplay();
        RefreshWorldViewDisplay();

        if (foodYieldWidget != null)
        {
            int foodDelta = currentCiv.cachedFoodPerTurn - currentCiv.cachedFoodConsumption;
            foodYieldWidget.Bind("Food", currentCiv.food, foodDelta, null, currentCiv);
        }

        if (goldYieldWidget != null)
            goldYieldWidget.Bind("Gold", currentCiv.gold, currentCiv.cachedGoldPerTurn, null, currentCiv);

        if (policyYieldWidget != null)
            policyYieldWidget.Bind("Policy Points", currentCiv.policyPoints, currentCiv.cachedPolicyPerTurn, null, currentCiv);

        if (faithYieldWidget != null)
            faithYieldWidget.Bind("Faith", currentCiv.faith, currentCiv.cachedFaithPerTurn, null, currentCiv);

        BindResourceCategories();
        WireButtonListeners();
        SubscribeTurnEvents();
        RefreshLayerDropdown();
        UpdateTurnChangePanelForCurrentTurn();
        UpdateEndTurnButtonState();
        UpdateTradeButtonState();
        RefreshCorners();
    }

    private void OnEnable()
    {
        FitCampaignBar();
        SubscribeTurnEvents();
        SubscribeWorldViewEvents();
        UpdateTurnChangePanelForCurrentTurn();
        RefreshSeasonDisplay();
        RefreshWorldViewDisplay();
    }

    private void OnRectTransformDimensionsChange() => FitCampaignBar();

    private void FitCampaignBar()
    {
        if (campaignBar == null || !(transform is RectTransform canvasRect)) return;
        if (canvasRect.rect.width <= 0f) return;
        float scale = Mathf.Clamp01((canvasRect.rect.width - 16f) / campaignBar.sizeDelta.x);
        campaignBar.localScale = new Vector3(scale, scale, 1f);
    }

    private void OnDisable()
    {
        UnsubscribeTurnEvents();
        UnsubscribeWorldViewEvents();
        RefreshLayerDropdown();
        UpdateEndTurnButtonState();
    }

    private void BindResourceCategories()
    {
        if (currentCiv == null || resourceCategoryWidgets == null || allResourceCategories == null)
            return;

        for (int i = 0; i < resourceCategoryWidgets.Length; i++)
        {
            if (resourceCategoryWidgets[i] == null || i >= allResourceCategories.Length)
                continue;

            var widget = resourceCategoryWidgets[i];
            var category = allResourceCategories[i];

            int count = ResourceCategoryProviderUtility.GetTotalCount(currentCiv, category);
            int yieldPerTurn = 0;

            widget.Bind(currentCiv, category, count, yieldPerTurn);
        }
    }

    private void WireButtonListeners()
    {
        if (listenersWired)
            return;

        religionAction = OpenReligionPanel;
        policyAction = OpenGovernmentPanel;
        diplomacyAction = OpenDiplomacyPanel;
        equipmentAction = OpenEquipmentPanel;
        tradeAction = OpenTradePanel;
        endTurnAction = OnEndTurnButtonClicked;
        layerChangedAction = HandleLayerChanged;

        if (religionButton != null)
            religionButton.onClick.AddListener(religionAction);

        if (policyButton != null)
            policyButton.onClick.AddListener(policyAction);

        if (diplomacyButton != null)
            diplomacyButton.onClick.AddListener(diplomacyAction);

        if (equipmentButton != null)
            equipmentButton.onClick.AddListener(equipmentAction);
        if (tradeButton != null)
            tradeButton.onClick.AddListener(tradeAction);

        if (endTurnButton != null)
            endTurnButton.onClick.AddListener(endTurnAction);

        if (layerDropdown != null)
            layerDropdown.onValueChanged.AddListener(layerChangedAction);

        listenersWired = true;
    }

    private void RefreshLayerDropdown()
    {
        if (layerDropdown == null)
            return;

        var lm = GetActiveLayerManager();

        layerDropdownMapping.Clear();
        layerDropdown.ClearOptions();

        var options = new List<TMP_Dropdown.OptionData>();
        PlanetLayerType[] layersToCheck =
        {
            PlanetLayerType.Surface,
            PlanetLayerType.Underwater,
            PlanetLayerType.Mantle,
            PlanetLayerType.Atmosphere,
            PlanetLayerType.Orbit
        };

        foreach (var layer in layersToCheck)
        {
            if (lm != null && lm.IsLayerSupported(layer))
            {
                layerDropdownMapping.Add(layer);
                options.Add(new TMP_Dropdown.OptionData(layer.ToString()));
            }
        }

        if (options.Count == 0)
        {
            layerDropdownMapping.Add(PlanetLayerType.Surface);
            options.Add(new TMP_Dropdown.OptionData("Surface"));
        }

        layerDropdown.SetValueWithoutNotify(0);
        layerDropdown.AddOptions(options);
        layerDropdown.RefreshShownValue();
    }

    private void OpenReligionPanel()
    {
        if (UIManager.Instance != null && currentCiv != null)
            UIManager.Instance.ShowReligionPanel(currentCiv);
    }

    private void OpenGovernmentPanel()
    {
        if (UIManager.Instance != null)
            UIManager.Instance.ShowGovernmentPolicies(currentCiv);
    }

    private void OpenDiplomacyPanel()
    {
        if (UIManager.Instance != null && currentCiv != null)
            UIManager.Instance.ShowDiplomacyPanel(currentCiv);
    }

    private void OpenEquipmentPanel()
    {
        if (UIManager.Instance != null && currentCiv != null)
        {
            if (UIManager.Instance.militaryPanel != null)
            {
                UIManager.Instance.ShowMilitaryPanel(currentCiv);
                if (UIManager.Instance.militaryPanel.activeInHierarchy)
                    UIManager.Instance.militaryPanel.GetComponent<MilitaryPanel>()?.ShowEquipmentTab();
            }
            else
                UIManager.Instance.ShowEquipmentPanel(currentCiv);
        }
    }

    private void OpenTradePanel()
    {
        if (currentCiv != null) UIManager.Instance?.ShowTradePanel(currentCiv);
    }

    private void Update()
    {
        if (Time.unscaledTime < nextTradeRefresh) return;
        nextTradeRefresh = Time.unscaledTime + 0.25f;
        UpdateTradeButtonState();
        WatchCorners();
    }

    private void UpdateTradeButtonState()
    {
        if (tradeButton == null) return;
        tradeButton.interactable = currentCiv != null && currentCiv.isPlayerControlled &&
            (TradeManager.Instance != null ? TradeManager.Instance.IsTradeEnabledForCivilization(currentCiv) : currentCiv.tradeEnabled);
    }

    private void SubscribeTurnEvents()
    {
        if (isSubscribedToTurnChanges || TurnManager.Instance == null)
            return;

        TurnManager.Instance.OnTurnChanged += HandleTurnChanged;
        isSubscribedToTurnChanges = true;
    }

    private void UnsubscribeTurnEvents()
    {
        if (!isSubscribedToTurnChanges || TurnManager.Instance == null)
            return;

        TurnManager.Instance.OnTurnChanged -= HandleTurnChanged;
        isSubscribedToTurnChanges = false;
    }

    private void SubscribeWorldViewEvents()
    {
        if (isSubscribedToWorldView)
            return;

        var context = WorldViewContext.GetOrCreate();
        if (context == null)
            return;

        context.OnViewChanged += HandleWorldViewChanged;
        isSubscribedToWorldView = true;
    }

    private void UnsubscribeWorldViewEvents()
    {
        if (!isSubscribedToWorldView)
            return;

        if (WorldViewContext.Instance != null)
            WorldViewContext.Instance.OnViewChanged -= HandleWorldViewChanged;

        isSubscribedToWorldView = false;
    }

    private void HandleTurnChanged(Civilization civ, int round)
    {
        if (roundText != null)
            roundText.text = $"Turn {round}";

        RefreshSeasonDisplay();

        bool isPlayersTurn = civ != null && civ.isPlayerControlled;
        UpdateTurnChangePanelText(civ, round, isPlayersTurn);
        SetTurnChangePanelVisible(!isPlayersTurn);
        UpdateEndTurnButtonState();
    }

    private void HandleWorldViewChanged(WorldViewState _)
    {
        RefreshSeasonDisplay();
        RefreshWorldViewDisplay();
        RefreshLayerDropdown();
    }

    private void RefreshWorldViewDisplay()
    {
        if (worldViewText == null)
            return;

        var worldView = WorldViewContext.GetOrCreate().Current;
        string systemName = !string.IsNullOrWhiteSpace(worldView.StarSystemName)
            ? worldView.StarSystemName
            : $"System {worldView.StarSystemId}";

        if (worldView.Mode == WorldViewMode.StarSystem)
        {
            worldViewText.text = $"System: {systemName}";
            return;
        }

        if (worldView.PlanetIndex.HasValue)
        {
            worldViewText.text = $"Planet {worldView.PlanetIndex.Value} • {systemName}";
            return;
        }

        worldViewText.text = systemName;
    }

    private void RefreshSeasonDisplay()
    {
        if (seasonText == null)
            return;

        if (ClimateManager.Instance == null)
        {
            seasonText.text = "---";
            return;
        }

        var worldView = WorldViewContext.GetOrCreate().Current;
        if (!worldView.PlanetIndex.HasValue)
        {
            seasonText.text = "---";
            return;
        }

        var season = ClimateManager.Instance.GetSeasonForPlanet(worldView.PlanetIndex.Value);
        seasonText.text = Weather.On(worldView.PlanetIndex.Value) switch
        {
            WeatherKind.SpringRain => $"{season}, rain",
            WeatherKind.Blizzard => $"{season}, blizzard",
            _ => season.ToString(),
        };
    }

    private void UpdateTurnChangePanelForCurrentTurn()
    {
        var turnManager = TurnManager.Instance;
        var activeCiv = turnManager != null ? turnManager.GetCurrentCivilization() : null;
        bool isPlayersTurn = activeCiv != null && activeCiv.isPlayerControlled;
        UpdateTurnChangePanelText(activeCiv, turnManager != null ? turnManager.round : 0, isPlayersTurn);
        SetTurnChangePanelVisible(!isPlayersTurn);
    }

    private void UpdateTurnChangePanelText(Civilization activeCiv, int round, bool isPlayersTurn)
    {
        if (turnChangeText == null)
            return;

        if (isPlayersTurn || activeCiv == null)
        {
            turnChangeText.text = "Your turn";
            if (turnChangeIcon != null)
            {
                var playerCiv = activeCiv != null ? activeCiv : currentCiv;
                turnChangeIcon.sprite = playerCiv != null && playerCiv.civData != null ? playerCiv.civData.icon : null;
            }
            return;
        }

        string civName = activeCiv.civData != null && !string.IsNullOrEmpty(activeCiv.civData.civName)
            ? activeCiv.civData.civName
            : activeCiv.name;
        turnChangeText.text = $"{civName}'s turn (Turn {round})";

        // Set the icon from the civilization's data
        if (turnChangeIcon != null)
            turnChangeIcon.sprite = activeCiv.civData != null ? activeCiv.civData.icon : null;
    }

    private void SetTurnChangePanelVisible(bool visible)
    {
        if (turnChangePanel != null && turnChangePanel.activeSelf != visible)
            turnChangePanel.SetActive(visible);
    }

    public void OnEndTurnButtonClicked()
    {
        if (GameInteractionStateService.GetOrCreate().Mode != GameInteractionMode.Campaign)
            return;

        if (TurnManager.Instance == null)
        {
            Debug.LogWarning("HudTopBar: TurnManager missing; cannot end turn.");
            return;
        }

        if (currentCiv == null || !currentCiv.isPlayerControlled)
            return;

        var activeCiv = TurnManager.Instance.GetCurrentCivilization();
        if (activeCiv != null && activeCiv != currentCiv)
            return;

        TurnManager.Instance.EndPlayerTurn();
        SetTurnChangePanelVisible(true);
        UpdateEndTurnButtonState();
    }

    private void UpdateEndTurnButtonState()
    {
        if (endTurnButton == null)
            return;

        bool canEndTurn = currentCiv != null && currentCiv.isPlayerControlled;
        canEndTurn &= GameInteractionStateService.GetOrCreate().Mode == GameInteractionMode.Campaign;
        var activeCiv = TurnManager.Instance != null ? TurnManager.Instance.GetCurrentCivilization() : null;
        if (activeCiv != null)
            canEndTurn &= activeCiv == currentCiv;

        endTurnButton.interactable = canEndTurn;
    }

    private void HandleLayerChanged(int dropdownIndex)
    {
        if (dropdownIndex < 0 || dropdownIndex >= layerDropdownMapping.Count)
            return;

        var lm = GetActiveLayerManager();
        if (lm == null)
        {
            Debug.LogWarning("HudTopBar: No LayerManager found on active planet.");
            return;
        }

        lm.SetOnlyLayerVisible(layerDropdownMapping[dropdownIndex]);
    }

    private LayerManager GetActiveLayerManager()
    {
        var gen = GameManager.Instance != null
            ? GameManager.Instance.GetCurrentPlanetGenerator()
            : Object.FindAnyObjectByType<PlanetGenerator>();

        if (gen == null)
            return Object.FindAnyObjectByType<LayerManager>();

        var lm = gen.GetComponent<LayerManager>();
        if (lm != null)
            return lm;

        return Object.FindAnyObjectByType<LayerManager>();
    }

    private void OnDestroy()
    {
        if (religionButton != null && religionAction != null) religionButton.onClick.RemoveListener(religionAction);
        if (policyButton != null && policyAction != null) policyButton.onClick.RemoveListener(policyAction);
        if (diplomacyButton != null && diplomacyAction != null) diplomacyButton.onClick.RemoveListener(diplomacyAction);
        if (equipmentButton != null && equipmentAction != null) equipmentButton.onClick.RemoveListener(equipmentAction);
        if (tradeButton != null && tradeAction != null) tradeButton.onClick.RemoveListener(tradeAction);
        if (endTurnButton != null && endTurnAction != null) endTurnButton.onClick.RemoveListener(endTurnAction);
        if (layerDropdown != null && layerChangedAction != null) layerDropdown.onValueChanged.RemoveListener(layerChangedAction);
        UnsubscribeTurnEvents();
        UnsubscribeWorldViewEvents();
    }
}
