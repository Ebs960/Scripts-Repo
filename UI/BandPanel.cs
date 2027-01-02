using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Compact, prefab-authored management panel for the selected campaign Band.</summary>
public sealed partial class BandPanel : MonoBehaviour
{
    [Serializable]
    private sealed class ProductionButtonBinding
    {
        public Button button;
        public Image icon;
        public TMP_Text nameText;
        public TMP_Text costStatusText;
        public GameObject completedMark;
        [NonSerialized] public BandStructureData structure;
        [NonSerialized] public CombatUnitData unit;
        [NonSerialized] public EquipmentData equipment;
    }

    [Header("Overview")]
    [SerializeField] private TMP_Text titleText, ownerText, populationText, foodText, starvationText;
    [SerializeField] private TMP_Text stateText, movementText, yieldsText, structuresText, actionReasonText;
    [Header("Yield Icons")]
    [SerializeField] private Sprite foodIcon;
    [SerializeField] private Sprite productionIcon, goldIcon, scienceIcon, cultureIcon, faithIcon, policyIcon;
    [SerializeField] private float yieldIconSize = 30f;
    [Header("Current Production")]
    [SerializeField] private TMP_Text productionText, productionTurnsText;
    [SerializeField] private Image productionProgressFill;
    [Header("Authored Structure Buttons (5)")]
    [SerializeField] private BandStructureData foragingTentData, storyCircleData, stonePileData, toolMakerData, fishingTentData;
    [SerializeField] private ProductionButtonBinding foragingTentButton, storyCircleButton, stonePileButton, toolMakerButton, fishingTentButton;
    [Header("Authored Recruitment Buttons (4)")]
    [SerializeField] private CombatUnitData hunterData, clubmanData, spearThrowerData, raftData;
    [SerializeField] private ProductionButtonBinding hunterButton, clubmanButton, spearThrowerButton, raftButton;
    [Header("Actions")]
    [SerializeField] private Button packEncampButton, forageButton, foundSettlementButton, splinterButton, closeButton;
    [SerializeField] private TMP_Text packEncampButtonText;
    [Header("Collapsible Garrison")]
    [SerializeField] private Button garrisonHeaderButton;
    [SerializeField] private TMP_Text garrisonHeaderText, garrisonMessageText;
    [SerializeField] private GameObject garrisonExpandedRoot;
    [SerializeField] private RectTransform garrisonEntriesRoot;
    [SerializeField] private Button selectAllButton, deselectAllButton, formArmyButton, garrisonArmyButton;
    [SerializeField] private TMP_Dropdown nearbyArmyDropdown;

    private readonly HashSet<CombatUnit> selectedGarrison = new HashSet<CombatUnit>();
    private readonly List<CombatUnit> nearbyArmies = new List<CombatUnit>();
    private readonly List<ProductionButtonBinding> additionalStructureButtons = new List<ProductionButtonBinding>();
    private readonly List<ProductionButtonBinding> equipmentButtons = new List<ProductionButtonBinding>();
    private bool equipmentProductionUiBuilt;
    private Button fishButton, gatherButton;
    private Image growthProgressFill;
    private Band band;
    private Civilization observedOwner;
    private CombatUnit equipmentUnit;
    private bool changingGarrisonEquipment;
    private bool refreshPending;
    private bool garrisonExpanded;
    private ResearchHoverPopup productionPopup;

    private ProductionButtonBinding[] StructureBindings => new[] { foragingTentButton, storyCircleButton, stonePileButton, toolMakerButton, fishingTentButton };
    private ProductionButtonBinding[] RecruitmentBindings => new[] { hunterButton, clubmanButton, spearThrowerButton, raftButton };

    private void Awake()
    {
        Bind(foragingTentButton, foragingTentData); Bind(storyCircleButton, storyCircleData); Bind(stonePileButton, stonePileData);
        Bind(toolMakerButton, toolMakerData); Bind(fishingTentButton, fishingTentData);
        Bind(hunterButton, hunterData); Bind(clubmanButton, clubmanData); Bind(spearThrowerButton, spearThrowerData); Bind(raftButton, raftData);
        Wire(packEncampButton, TogglePackedState); Wire(forageButton, Forage); Wire(foundSettlementButton, FoundSettlement);
        Wire(splinterButton, Splinter); Wire(closeButton, Close); Wire(garrisonHeaderButton, ToggleGarrison);
        Wire(selectAllButton, SelectAll); Wire(deselectAllButton, DeselectAll); Wire(formArmyButton, FormArmy); Wire(garrisonArmyButton, GarrisonArmy);
        if (garrisonExpandedRoot != null) garrisonExpandedRoot.SetActive(garrisonExpanded);
    }

    // The growth bar is a copy of the authored production bar, placed under the population line it describes.
    private void EnsureGrowthBar()
    {
        if (growthProgressFill != null || productionProgressFill == null || populationText == null) return;
        var source = productionProgressFill.transform.parent;
        if (source == null || source.parent != populationText.transform.parent) return;
        var bar = Instantiate(source.gameObject, source.parent, false);
        bar.name = "Population Growth Bar";
        bar.transform.SetSiblingIndex(populationText.transform.GetSiblingIndex() + 1);
        growthProgressFill = bar.GetComponentsInChildren<Image>(true).FirstOrDefault(x => x.name == productionProgressFill.name);
    }

    // Fish and Gather reuse the authored Forage button so they keep its art, fonts and sounds.
    private void EnsureGatheringButtons()
    {
        if (fishButton != null || forageButton == null) return;
        fishButton = CloneActionButton("Fish", fishingTentData != null ? fishingTentData.icon : null, Fish);
        gatherButton = CloneActionButton("Gather Resources", stonePileData != null ? stonePileData.icon : null, Gather);
        var grid = forageButton.transform.parent.GetComponent<GridLayoutGroup>();
        if (grid != null) { grid.constraintCount = 3; grid.childAlignment = TextAnchor.UpperCenter; }
    }

    private Button CloneActionButton(string label, Sprite icon, UnityEngine.Events.UnityAction action)
    {
        var clone = Instantiate(forageButton.gameObject, forageButton.transform.parent, false);
        clone.name = label + " Button";
        clone.transform.SetSiblingIndex(forageButton.transform.GetSiblingIndex() + (fishButton == null ? 1 : 2));
        var button = clone.GetComponent<Button>();
        button.onClick.RemoveAllListeners();
        button.onClick.AddListener(action);
        var text = clone.GetComponentInChildren<TMP_Text>(true);
        if (text != null) text.text = label;
        var image = clone.GetComponentsInChildren<Image>(true).FirstOrDefault(x => x.gameObject != clone);
        if (image != null && icon != null) { image.sprite = icon; image.preserveAspect = true; }
        UIManager.Instance?.WireUIInteractions(clone);
        return button;
    }

    private static void BindActionTooltip(Button button, string title, string body)
    {
        if (button == null) return;
        var tooltip = button.GetComponent<SimpleTooltipTarget>();
        if (tooltip == null) tooltip = button.gameObject.AddComponent<SimpleTooltipTarget>();
        tooltip.Bind(title, body);
    }

    private void OnEnable() { Band.BandChanged += OnBandChanged; Band.BandDestroyed += OnBandDestroyed; }
    private void OnDisable()
    {
        Band.BandChanged -= OnBandChanged; Band.BandDestroyed -= OnBandDestroyed;
        if (observedOwner != null) observedOwner.OnFoodChanged -= OnFoodChanged;
        if (observedOwner != null) observedOwner.OnEquipmentChanged -= OnEquipmentChanged;
        if (observedOwner != null) observedOwner.OnResourceChanged -= OnResourceChanged;
        if (observedOwner != null) observedOwner.OnUnlocksChanged -= RequestRefresh;
        observedOwner = null;
        productionPopup?.HideImmediately();
    }

    private void OnDestroy()
    {
        if (productionPopup != null) Destroy(productionPopup.gameObject);
    }

    private void LateUpdate()
    {
        if (refreshPending) Refresh();
    }

    private void RequestRefresh()
    {
        if (band != null) refreshPending = true;
    }

    public void Show(Band value)
    {
        if (value != null && UIManager.Instance != null && !UIManager.Instance.TryShowPanel("BandPanel")) return;
        if (docked && value != band && section != Section.None) Open(Section.None); // every Band starts with the low window
        band = value; selectedGarrison.Clear(); equipmentUnit = null; gameObject.SetActive(value != null);
        EnsureAdditionalStructureButtons(value);
        EnsureEquipmentProductionUI();
        EnsureGatheringButtons();
        if (value != null) EnsureDock();
        if (value != null) Refresh();
    }
    public void Hide() { band = null; selectedGarrison.Clear(); equipmentUnit = null; gameObject.SetActive(false); UIManager.Instance?.HidePanel("BandPanel"); }
    public void Close() { UnitSelectionManager.Instance?.DeselectBand(); Hide(); }

    public void Refresh()
    {
        refreshPending = false;
        if (band == null) return;
        if (observedOwner != band.Owner)
        {
            if (observedOwner != null) observedOwner.OnFoodChanged -= OnFoodChanged;
            if (observedOwner != null) observedOwner.OnEquipmentChanged -= OnEquipmentChanged;
            if (observedOwner != null) observedOwner.OnResourceChanged -= OnResourceChanged;
            if (observedOwner != null) observedOwner.OnUnlocksChanged -= RequestRefresh;
            observedOwner = band.Owner;
            if (observedOwner != null) observedOwner.OnFoodChanged += OnFoodChanged;
            if (observedOwner != null) observedOwner.OnEquipmentChanged += OnEquipmentChanged;
            if (observedOwner != null) observedOwner.OnResourceChanged += OnResourceChanged;
            if (observedOwner != null) observedOwner.OnUnlocksChanged += RequestRefresh;
        }
        var data = band.Data; var yields = band.GetCurrentYields();
        Set(titleText, data?.displayName ?? "Band"); Set(ownerText, $"Owner  {band.Owner?.civData?.civName ?? "None"}");
        float growthRate = band.PopulationGrowthRate;
        int growthTurns = growthRate > 0f
            ? Mathf.CeilToInt((band.PopulationGrowthToNext - band.PopulationGrowthRemainder) / growthRate)
            : -1;
        if (band.Population >= band.MaximumPopulation || band.IsStarving) growthTurns = -1;
        string growthEstimate = growthTurns >= 0 ? $"{growthTurns} turns to next" :
            string.IsNullOrEmpty(band.PopulationGrowthSuspensionReason) ? "growth paused" : band.PopulationGrowthSuspensionReason;
        Set(populationText, $"Population  {band.Population}/{band.MaximumPopulation}  •  Growth {band.PopulationGrowthProgress}/{band.PopulationGrowthPointsRequired} " +
            $"(+{growthRate:0.#}/turn; {growthEstimate})");
        EnsureGrowthBar();
        if (growthProgressFill != null)
            growthProgressFill.fillAmount = Mathf.Clamp01((band.PopulationGrowthProgress + band.PopulationGrowthRemainder) / band.PopulationGrowthPointsRequired);
        int garrisonFood = band.Garrison.Where(x => x != null)
            .Sum(x => x.data != null ? x.data.foodConsumptionPerTurn : band.Owner?.defaultFoodPerCombatUnit ?? 0);
        int netFood = band.Owner != null ? band.Owner.GetNetFoodPerTurn() : 0;
        Set(foodText, $"Civ Food  {band.Owner?.food ?? 0}  •  Band +{band.FoodPerTurn}/turn  •  Population -{band.FoodRequiredPerTurn}  •  Garrison -{garrisonFood}  •  Net {netFood:+0;-0;0}/turn  •  Since upkeep {band.Owner?.FoodSinceLastUpkeep ?? 0:+0;-0;0}");
        if (starvationText != null)
        {
            starvationText.gameObject.SetActive(band.IsStarving);
            if (band.IsStarving)
            {
                int loss = band.ConsecutiveStarvationTurns + 1 > (data?.starvationGraceTurns ?? 0)
                    ? Mathf.Max(1, Mathf.CeilToInt(band.Population * (data?.populationLossPctPerStarvingTurn ?? .1f))) : 0;
                int turnsRemaining = Mathf.Max(0, (data?.collapseAfterStarvationTurns ?? 0) - band.ConsecutiveStarvationTurns);
                starvationText.text = $"CIV FAMINE • next loss {loss} • collapse in {turnsRemaining} turn(s)";
            }
        }
        Set(stateText, band.WarmthNeeded > 0
            ? $"{band.State}  •  Warmth {band.Warmth} of {band.WarmthNeeded}{(band.ColdLoss > 0 ? $"  •  Cold takes {band.ColdLoss} / turn" : band.ColdDeficit >= 3 ? "  •  Freezing" : band.ColdDeficit > 0 ? "  •  Cold" : "")}"
            : band.Warmth > 0 ? $"{band.State}  •  Warmth {band.Warmth}" : band.State.ToString());
        Set(movementText, $"Movement  {band.CurrentMovePoints}/{band.StartingMovePoints}");
        SetYields(band.FoodPerTurn, yields.production, yields.gold, yields.science, yields.culture, yields.faith, yields.policyPoints);
        Set(structuresText, "Built  " + (band.BuiltStructures.Count == 0 ? "None" : string.Join(", ", band.BuiltStructures.Where(x => x != null).Select(x => x.structureName))));
        RefreshCampRow(); RefreshProduction(band.GetProductionYield()); RefreshProductionButtons(); RefreshActions(); RefreshGarrison(); RefreshDock();
    }

    private static readonly string[] YieldFallbackLabels = { "F", "P", "G", "S", "C", "Faith", "PP" };
    private TMP_Text[] yieldValueTexts;
    private bool[] yieldHasIcon;

    private void SetYields(params int[] values)
    {
        if (yieldsText == null) return;
        EnsureYieldStrip();
        for (int i = 0; i < yieldValueTexts.Length && i < values.Length; i++)
            yieldValueTexts[i].text = yieldHasIcon[i] ? values[i].ToString() : $"{YieldFallbackLabels[i]} {values[i]}";
    }

    // Builds icon + value pairs once, laid over the authored "Yields" label row.
    private void EnsureYieldStrip()
    {
        if (yieldValueTexts != null) return;
        yieldsText.text = "Yields";
        var rowLayout = yieldsText.GetComponent<LayoutElement>();
        if (rowLayout == null) rowLayout = yieldsText.gameObject.AddComponent<LayoutElement>();
        rowLayout.minHeight = yieldIconSize + 4f;

        var strip = new GameObject("Yield Icons", typeof(RectTransform), typeof(HorizontalLayoutGroup));
        var stripRect = (RectTransform)strip.transform;
        stripRect.SetParent(yieldsText.rectTransform, false);
        stripRect.anchorMin = Vector2.zero; stripRect.anchorMax = Vector2.one;
        stripRect.offsetMin = new Vector2(yieldsText.fontSize * 4f, 0f); stripRect.offsetMax = Vector2.zero;
        var layout = strip.GetComponent<HorizontalLayoutGroup>();
        layout.childAlignment = TextAnchor.MiddleLeft; layout.spacing = 14f;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;

        var icons = new[] { foodIcon, productionIcon, goldIcon, scienceIcon, cultureIcon, faithIcon, policyIcon };
        yieldValueTexts = new TMP_Text[icons.Length];
        yieldHasIcon = new bool[icons.Length];
        for (int i = 0; i < icons.Length; i++)
        {
            var entry = new GameObject($"Yield {YieldFallbackLabels[i]}", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            entry.transform.SetParent(stripRect, false);
            var entryLayout = entry.GetComponent<HorizontalLayoutGroup>();
            entryLayout.childAlignment = TextAnchor.MiddleLeft; entryLayout.spacing = 4f;
            entryLayout.childControlWidth = entryLayout.childControlHeight = true;
            entryLayout.childForceExpandWidth = entryLayout.childForceExpandHeight = false;

            var iconObject = new GameObject("Icon", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            iconObject.transform.SetParent(entry.transform, false);
            var image = iconObject.GetComponent<Image>();
            image.sprite = icons[i]; image.preserveAspect = true; image.raycastTarget = false;
            var iconLayout = iconObject.GetComponent<LayoutElement>();
            iconLayout.preferredWidth = iconLayout.preferredHeight = yieldIconSize;
            iconObject.SetActive(icons[i] != null);
            yieldHasIcon[i] = icons[i] != null;

            var valueObject = new GameObject("Value", typeof(RectTransform), typeof(TextMeshProUGUI));
            valueObject.transform.SetParent(entry.transform, false);
            var value = valueObject.GetComponent<TextMeshProUGUI>();
            value.font = yieldsText.font; value.fontSharedMaterial = yieldsText.fontSharedMaterial;
            value.fontSize = yieldsText.fontSize; value.color = yieldsText.color;
            value.alignment = TextAlignmentOptions.MidlineLeft; value.textWrappingMode = TextWrappingModes.NoWrap;
            value.raycastTarget = false;
            yieldValueTexts[i] = value;
        }
    }

    private void RefreshProduction(int productionPerTurn)
    {
        string name; int required;
        if (band.QueuedStructure != null) { name = band.QueuedStructure.structureName; required = Mathf.Max(1, band.QueuedStructure.productionCost); }
        else if (band.QueuedUnit != null) { name = band.QueuedUnit.unitName; required = Mathf.Max(1, band.QueuedUnit.bandProductionCost); }
        else if (band.QueuedEquipment != null) { name = band.QueuedEquipment.equipmentName; required = Mathf.Max(1, band.QueuedEquipment.productionCost); }
        else { Set(productionText, "No Active Production"); Set(productionTurnsText, string.Empty); if (productionProgressFill != null) productionProgressFill.fillAmount = 0f; return; }
        Set(productionText, $"{name}  {band.ProductionProgress}/{required}");
        int remaining = Mathf.Max(0, required - band.ProductionProgress);
        string blocked = band.GetProductionBlockedReason();
        Set(productionTurnsText, !string.IsNullOrEmpty(blocked) ? blocked :
            productionPerTurn > 0 ? $"{Mathf.CeilToInt((float)remaining / productionPerTurn)} turns" : "No production income");
        if (productionProgressFill != null) productionProgressFill.fillAmount = Mathf.Clamp01((float)band.ProductionProgress / required);
    }

    private void RefreshProductionButtons()
    {
        foreach (var binding in StructureBindings) RefreshBinding(binding);
        foreach (var binding in additionalStructureButtons) RefreshBinding(binding);
        foreach (var binding in RecruitmentBindings) RefreshBinding(binding);
        foreach (var binding in equipmentButtons) RefreshBinding(binding);
    }

    private void EnsureAdditionalStructureButtons(Band value)
    {
        if (value?.Data?.allowedStructures == null || foragingTentButton?.button == null) return;
        var configured = StructureBindings.Where(x => x?.structure != null).Select(x => x.structure).ToHashSet();
        var additional = value.Data.allowedStructures.Where(x => x != null && !configured.Contains(x)).Distinct().ToList();
        Transform parent = foragingTentButton.button.transform.parent;
        while (additionalStructureButtons.Count < additional.Count)
        {
            var buttonObject = Instantiate(foragingTentButton.button.gameObject, parent, false);
            buttonObject.name = $"Band Structure {additionalStructureButtons.Count + 1} Button";
            var binding = new ProductionButtonBinding
            {
                button = buttonObject.GetComponent<Button>(),
                icon = FindNamedComponent<Image>(buttonObject.transform, "Icon"),
                nameText = FindNamedComponent<TMP_Text>(buttonObject.transform, "Name"),
                costStatusText = FindNamedComponent<TMP_Text>(buttonObject.transform, "Cost Status"),
                completedMark = FindNamedComponent<Transform>(buttonObject.transform, "Completed")?.gameObject
            };
            if (binding.button == null || binding.icon == null || binding.nameText == null ||
                binding.costStatusText == null || binding.completedMark == null)
            {
                Debug.LogError("[BandPanel] The structure button template is missing one or more required child objects.", buttonObject);
                Destroy(buttonObject);
                return;
            }
            binding.button.onClick.RemoveAllListeners();
            additionalStructureButtons.Add(binding);
        }
        for (int i = 0; i < additionalStructureButtons.Count; i++)
        {
            var binding = additionalStructureButtons[i];
            bool visible = i < additional.Count;
            binding.button.gameObject.SetActive(visible);
            binding.structure = visible ? additional[i] : null;
            binding.unit = null;
            if (visible) Wire(binding.button, () => Queue(binding));
        }
    }

    private static T FindNamedComponent<T>(Transform root, string name) where T : Component
    {
        foreach (var component in root.GetComponentsInChildren<T>(true))
            if (component.name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                return component;
        return null;
    }

    private void RefreshBinding(ProductionButtonBinding binding)
    {
        if (binding == null || binding.button == null) return;
        // A place for which this Band has nothing to offer is not shown.
        bool used = binding.structure != null || binding.equipment != null || binding.unit != null;
        if (binding.button.gameObject.activeSelf != used) binding.button.gameObject.SetActive(used);
        if (!used) return;
        bool available; string reason = string.Empty; bool completed = false; bool inProgress = false;
        if (binding.structure != null)
        {
            bool offered = band.Data?.allowedStructures?.Contains(binding.structure) == true;
            completed = band.HasBuiltStructure(binding.structure); inProgress = band.QueuedStructure == binding.structure;
            available = offered && band.CanQueueStructure(binding.structure, out reason);
            if (!offered) reason = "Not available to this Band.";
            if (binding.icon != null) binding.icon.sprite = binding.structure.icon; Set(binding.nameText, binding.structure.structureName);
        }
        else if (binding.equipment != null)
        {
            inProgress = band.QueuedEquipment == binding.equipment;
            available = band.CanQueueEquipment(binding.equipment, out reason);
            if (binding.icon != null) binding.icon.sprite = binding.equipment.icon;
            Set(binding.nameText, binding.equipment.equipmentName);
        }
        else
        {
            bool offered = binding.unit != null && band.Data?.allowedMilitaryRecruitment?.Contains(binding.unit) == true;
            inProgress = band.QueuedUnit == binding.unit;
            available = offered && band.CanQueueMilitaryUnit(binding.unit, out reason);
            if (!offered) reason = "Not available to this Band.";
            if (binding.icon != null) binding.icon.sprite = binding.unit?.GetIcon(band.Owner); Set(binding.nameText, binding.unit?.unitName ?? "Unassigned");
        }
        binding.button.interactable = available; if (binding.icon != null) { binding.icon.enabled = binding.icon.sprite != null; binding.icon.preserveAspect = true; }
        if (binding.completedMark != null) binding.completedMark.SetActive(completed);
        string status = binding.equipment != null
            ? $"INVENTORY {band.Owner?.GetEquipmentCount(binding.equipment) ?? 0}  •  " +
                (inProgress ? "IN PROGRESS" : available ? FormatCost(binding) : reason)
            : completed ? "COMPLETED" : inProgress ? "IN PROGRESS" : available ? FormatCost(binding) : reason;
        Set(binding.costStatusText, status);
        EnsureProductionPopup();
        var tooltip = binding.button.GetComponent<SimpleTooltipTarget>();
        if (tooltip == null) tooltip = binding.button.gameObject.AddComponent<SimpleTooltipTarget>();
        var info = ResearchPopupInfo.Create(binding.nameText?.text, binding.icon?.sprite,
            completed ? ResearchPopupStatus.Completed : inProgress ? ResearchPopupStatus.Active :
            available ? ResearchPopupStatus.Available : ResearchPopupStatus.Locked,
            binding.structure != null ? binding.structure.productionCost :
                binding.equipment != null ? binding.equipment.productionCost : binding.unit?.bandProductionCost ?? 0,
            inProgress ? band.ProductionProgress : 0, band.GetProductionYield(binding.equipment), "Production");
        info.kind = binding.structure != null ? "Camp structure" : binding.equipment != null ? "Equipment" : "Recruitment";
        info.description = binding.structure != null ? binding.structure.description :
            binding.equipment != null ? $"Manufacture one {binding.equipment.equipmentName} for the civilization inventory." : binding.unit?.description;
        info.bonuses = binding.structure != null ? BuildStructureDetails(binding.structure) :
            binding.equipment != null ? BuildEquipmentDetails(binding.equipment) : BuildUnitDetails(binding.unit);
        info.costs = FormatCost(binding);
        if (!available && !completed && !inProgress) info.prerequisites = DescribeMissing(binding, reason);
        if (binding.equipment != null && (available || completed || inProgress))
        {
            var requirements = (binding.equipment.requiredTechs ?? System.Array.Empty<TechData>())
                .Where(x => x != null).Select(x => x.techName).ToList();
            requirements.AddRange((binding.equipment.requiredCultures ?? System.Array.Empty<CultureData>())
                .Where(x => x != null).Select(x => x.cultureName));
            requirements.AddRange((binding.equipment.requiredBandStructures ?? System.Array.Empty<BandStructureData>())
                .Where(x => x != null).Select(x => x.structureName));
            if (requirements.Count > 0)
                info.prerequisites = string.Join("\n", new[] { info.prerequisites, "Requires " + string.Join(", ", requirements) }
                    .Where(x => !string.IsNullOrEmpty(x)));
        }
        if (info.status == ResearchPopupStatus.Locked)
            info.progressLabelOverride = $"{info.progress:0} / {info.cost:0} {info.currency} | Unavailable";
        tooltip.Bind(productionPopup, () => info);
    }

    /// <summary>Everything that still stands in the way, one line each, and not only the first thing.</summary>
    private string DescribeMissing(ProductionButtonBinding binding, string reason)
    {
        var owner = band.Owner;
        if (owner == null) return reason;
        IEnumerable<TechData> techs = binding.structure != null ? new[] { binding.structure.requiredTech } : binding.equipment != null ? binding.equipment.requiredTechs : binding.unit.requiredTechs;
        IEnumerable<CultureData> cultures = binding.structure != null ? new[] { binding.structure.requiredCulture } : binding.equipment != null ? binding.equipment.requiredCultures : binding.unit.requiredCultures;
        var buildings = binding.structure != null ? binding.structure.requiredStructures : binding.equipment?.requiredBandStructures;
        var lines = new List<string>();
        foreach (var tech in techs ?? Enumerable.Empty<TechData>())
            if (tech != null && !owner.researchedTechs.Contains(tech)) lines.Add($"Technology: {tech.techName}" + (owner.currentTech == tech ? " (being researched)" : string.Empty));
        foreach (var culture in cultures ?? Enumerable.Empty<CultureData>())
            if (culture != null && !owner.researchedCultures.Contains(culture)) lines.Add($"Culture: {culture.cultureName}" + (owner.currentCulture == culture ? " (being adopted)" : string.Empty));
        foreach (var building in buildings ?? System.Array.Empty<BandStructureData>())
            if (building != null && !band.HasBuiltStructure(building)) lines.Add($"Camp building: {building.structureName}");
        int gold = binding.structure != null ? binding.structure.goldCost : binding.unit != null ? binding.unit.goldCost : 0;
        if (gold > owner.gold) lines.Add($"{gold} Gold (you have {owner.gold})");
        void Goods(ResourceCost[] costs, bool oneOf)
        {
            if (costs == null || ResourceCost.CanAfford(owner, costs, oneOf)) return;
            lines.Add(string.Join(oneOf ? " or " : ", ", costs.Where(x => x?.resource != null && x.amount > 0 && (oneOf || owner.GetResourceCount(x.resource) < x.amount))
                .Select(x => $"{x.amount} {x.resource.resourceName} (you have {owner.GetResourceCount(x.resource)})")));
        }
        Goods(binding.structure != null ? binding.structure.resourceCosts : binding.equipment != null ? binding.equipment.requiredResourceCosts : binding.unit.requiredResourceCosts, binding.unit != null && binding.unit.hasSubstituteResourceCosts);
        foreach (var group in (binding.structure != null ? binding.structure.substituteResourceGroups : binding.equipment?.substituteResourceGroups) ?? System.Array.Empty<SubstituteResourceGroup>())
            if (group != null) Goods(group.alternatives, true);
        if (band.State != BandState.Encamped) lines.Add("The Band has to make camp");
        return lines.Count > 0 ? string.Join("\n", lines) : reason;
    }

    private string BuildEquipmentDetails(EquipmentData equipment)
    {
        if (equipment == null) return string.Empty;
        var lines = equipment.GetStatLines();
        if (equipment.foodPerTurn != 0) lines.Add($"{equipment.foodPerTurn:+0;-0} Food per turn");
        if (equipment.goldPerTurn != 0) lines.Add($"{equipment.goldPerTurn:+0;-0} Gold per turn");
        if (equipment.sciencePerTurn != 0) lines.Add($"{equipment.sciencePerTurn:+0;-0} Science per turn");
        if (equipment.culturePerTurn != 0) lines.Add($"{equipment.culturePerTurn:+0;-0} Culture per turn");
        if (equipment.faithPerTurn != 0) lines.Add($"{equipment.faithPerTurn:+0;-0} Faith per turn");
        if (equipment.policyPointsPerTurn != 0) lines.Add($"{equipment.policyPointsPerTurn:+0;-0} Policy points per turn");
        if (equipment.reducesWeatherDamage && equipment.weatherDamageReduction > 0f)
            lines.Add($"{equipment.weatherDamageReduction:P0} less weather damage");
        lines.AddRange(equipment.GetAbilityLines(true));
        if (lines.Count == 0) lines.Add("No stat bonuses listed.");
        return string.Join("\n", lines);
    }

    private void EnsureEquipmentProductionUI()
    {
        if (equipmentProductionUiBuilt || foragingTentButton?.button == null || hunterButton?.button == null || structuresText == null) return;
        // The cache loads the whole catalogue; FindObjectsOfTypeAll only sees equipment something already referenced.
        var equipment = ResourceCache.GetAllEquipment()
            .Where(x => x != null && x.equipmentAge == TechAge.PaleolithicAge && x.productionCost > 0)
            .OrderBy(x => x.equipmentName, StringComparer.OrdinalIgnoreCase).ToList();
        if (equipment.Count == 0) return;

        Transform structureGrid = foragingTentButton.button.transform.parent;
        Transform sectionParent = structureGrid.parent;
        var sectionObject = new GameObject("Equipment Production Category", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
        sectionObject.transform.SetParent(sectionParent, false);
        sectionObject.transform.SetSiblingIndex(structureGrid.GetSiblingIndex() + 1);
        var sectionLayout = sectionObject.GetComponent<VerticalLayoutGroup>();
        sectionLayout.spacing = 6f;
        sectionLayout.childAlignment = TextAnchor.UpperLeft;
        sectionLayout.childControlWidth = true;
        sectionLayout.childControlHeight = true;
        sectionLayout.childForceExpandWidth = true;
        sectionLayout.childForceExpandHeight = false;

        var header = new GameObject("Equipment Header", typeof(RectTransform), typeof(TextMeshProUGUI), typeof(LayoutElement));
        header.transform.SetParent(sectionObject.transform, false);
        var headerText = header.GetComponent<TextMeshProUGUI>();
        headerText.font = structuresText.font;
        headerText.fontSharedMaterial = structuresText.fontSharedMaterial;
        headerText.fontSize = structuresText.fontSize;
        headerText.color = structuresText.color;
        headerText.text = "Equipment";
        headerText.raycastTarget = false;
        header.GetComponent<LayoutElement>().preferredHeight = Mathf.Max(24f, structuresText.fontSize + 6f);

        var gridObject = new GameObject("Equipment Grid", typeof(RectTransform), typeof(GridLayoutGroup), typeof(LayoutElement));
        gridObject.transform.SetParent(sectionObject.transform, false);
        var grid = gridObject.GetComponent<GridLayoutGroup>();
        var recruitmentGrid = hunterButton.button.transform.parent.GetComponent<GridLayoutGroup>();
        if (recruitmentGrid == null || recruitmentGrid.constraint != GridLayoutGroup.Constraint.FixedColumnCount)
        {
            Debug.LogError("[BandPanel] Recruitment buttons require a fixed-column grid to size equipment buttons.", this);
            Destroy(sectionObject);
            return;
        }
        grid.cellSize = recruitmentGrid.cellSize;
        grid.spacing = recruitmentGrid.spacing;
        grid.padding = new RectOffset(recruitmentGrid.padding.left, recruitmentGrid.padding.right,
            recruitmentGrid.padding.top, recruitmentGrid.padding.bottom);
        grid.constraint = recruitmentGrid.constraint;
        grid.constraintCount = recruitmentGrid.constraintCount;
        grid.childAlignment = recruitmentGrid.childAlignment;
        int rows = Mathf.CeilToInt(equipment.Count / (float)grid.constraintCount);
        gridObject.GetComponent<LayoutElement>().preferredHeight =
            grid.padding.vertical + rows * grid.cellSize.y + Mathf.Max(0, rows - 1) * grid.spacing.y;

        foreach (var item in equipment)
        {
            var buttonObject = Instantiate(foragingTentButton.button.gameObject, gridObject.transform, false);
            buttonObject.name = $"{item.equipmentName} Production Button";
            var binding = new ProductionButtonBinding
            {
                button = buttonObject.GetComponent<Button>(),
                icon = FindNamedComponent<Image>(buttonObject.transform, "Icon"),
                nameText = FindNamedComponent<TMP_Text>(buttonObject.transform, "Name"),
                costStatusText = FindNamedComponent<TMP_Text>(buttonObject.transform, "Cost Status"),
                completedMark = FindNamedComponent<Transform>(buttonObject.transform, "Completed")?.gameObject,
                equipment = item
            };
            if (binding.button == null || binding.icon == null || binding.nameText == null || binding.costStatusText == null)
            {
                Debug.LogError("[BandPanel] The equipment button template is missing required child objects.", buttonObject);
                Destroy(buttonObject);
                continue;
            }
            binding.button.onClick.RemoveAllListeners();
            Wire(binding.button, () => Queue(binding));
            UIManager.Instance?.WireUIInteractions(buttonObject);
            equipmentButtons.Add(binding);
        }
        equipmentProductionUiBuilt = true;
    }

    private void EnsureProductionPopup()
    {
        if (productionPopup != null) return;
        var canvas = GetComponentInParent<Canvas>();
        if (canvas == null)
        {
            Debug.LogError("[BandPanel] Production tooltips require a parent Canvas.", this);
            return;
        }
        var host = new GameObject("Band Production Tooltip", typeof(RectTransform));
        host.transform.SetParent(canvas.rootCanvas.transform, false);
        var rect = (RectTransform)host.transform;
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        productionPopup = host.AddComponent<ResearchHoverPopup>();
        productionPopup.font = titleText != null ? titleText.font : TMP_Settings.defaultFontAsset;
        productionPopup.preferredWidth = 380f;
        productionPopup.heroIconSize = 64f;
        productionPopup.titleSectionHeight = 60f;
        productionPopup.maximumHeightFraction = .55f;
    }

    private static string BuildStructureDetails(BandStructureData data)
    {
        var lines = new List<string>();
        void Add(int amount, string label) { if (amount != 0) lines.Add($"{amount:+0;-0} {label}"); }
        Add(data.yields.food, "Food / turn"); Add(data.yields.production, "Production / turn");
        Add(data.yields.gold, "Gold / turn"); Add(data.yields.science, "Science / turn");
        Add(data.yields.culture, "Culture / turn"); Add(data.yields.faith, "Faith / turn");
        Add(data.yields.policyPoints, "Policy Points / turn");
        Add(data.garrisonCapacityBonus, "Garrison capacity"); Add(data.populationGrowthBonus, "Population growth");
        Add(data.populationCapacityBonus, "Population capacity"); Add(data.winterAttritionResistance, "Warmth");
        Add(data.huntingYieldBonus, "Hunting yield"); Add(data.equipmentProductionBonus, "Equipment production");
        Add(data.trappingYieldBonus, "Food per trapped animal"); Add(data.fishingBonus, "Food when fishing");
        Add(data.resourceGatheringBonus, "of each gathered resource");
        Add(data.movementBonus, "Movement"); Add(data.forageBonus, "Food when foraging");
        if (data.fuelCapacity > 0) lines.Add($"Holds {data.fuelCapacity} Wood for the campfire");
        foreach (var delivery in data.resourcesPerTurn ?? System.Array.Empty<ResourceCost>())
            if (delivery?.resource != null) Add(delivery.amount, $"{delivery.resource.resourceName} / turn");
        if (data.requiresAdjacentWater) lines.Add("Food and growth need open water next to the camp");
        if (data.winterFoodConsumptionReduction > 0f)
            lines.Add($"{data.winterFoodConsumptionReduction:P0} less winter food upkeep");
        var requirements = (data.requiredStructures ?? System.Array.Empty<BandStructureData>())
            .Where(x => x != null).Select(x => x.structureName).ToList();
        if (requirements.Count > 0) lines.Add("Requires " + string.Join(", ", requirements));
        if (data.activeWhilePacked)
            lines.Add($"Gives {data.packedEffectMultiplier:P0} of its yields on the move as well.");
        else
            lines.Add(data.resourceGatheringBonus > 0 || data.forageBonus > 0
                ? $"The bonus for {(data.forageBonus > 0 ? "foraging" : "gathering")} also counts on the move, everything else only in camp."
                : "Only counts in camp.");
        string legacy = DescribeGift(data.settlementGift);
        if (legacy.Length > 0) lines.Add("When the Band settles: " + legacy);
        return string.Join("\n", lines);
    }

    private static string DescribeGift(BandSettlementGift gift)
    {
        var parts = new List<string>();
        void Add(int amount, string label) { if (amount != 0) parts.Add($"{amount:+0;-0} {label}"); }
        Add(gift.population, "population"); Add(gift.food, "food"); Add(gift.production, "production");
        Add(gift.foodBuildingProduction, "production for a food building"); Add(gift.culture, "culture"); Add(gift.faith, "faith");
        foreach (var item in gift.resources ?? System.Array.Empty<ResourceCost>())
            if (item?.resource != null) Add(item.amount, item.resource.resourceName);
        return string.Join(", ", parts);
    }

    private static string BuildUnitDetails(CombatUnitData data)
    {
        if (data == null) return string.Empty;
        return $"Base stats (before equipment)\nHealth {data.baseHealth}  |  Defense {data.baseDefense}\n" +
            $"Melee {data.baseMeleeAttack}  |  Ranged {data.baseRangedAttack}\n" +
            $"Movement {data.baseMovePoints}  |  Range {data.baseRange:0.#}";
    }

    private string FormatCost(ProductionButtonBinding binding)
    {
        int production = binding.structure != null ? binding.structure.productionCost :
            binding.equipment != null ? binding.equipment.productionCost : Mathf.Max(1, binding.unit?.bandProductionCost ?? 1);
        int gold = binding.structure != null ? binding.structure.goldCost :
            binding.equipment != null ? 0 : binding.unit?.goldCost ?? 0;
        ResourceCost[] resources = binding.structure != null ? binding.structure.resourceCosts :
            binding.equipment != null ? binding.equipment.requiredResourceCosts : binding.unit?.requiredResourceCosts;
        var parts = new List<string> { $"{production} Production" }; if (gold > 0) parts.Add($"{gold} Gold");
        string resourceCost = ResourceCost.FormatCosts(resources, binding.unit != null && binding.unit.hasSubstituteResourceCosts);
        if (!string.IsNullOrEmpty(resourceCost)) parts.Add(resourceCost);
        var substitutes = binding.structure != null ? binding.structure.substituteResourceGroups : binding.equipment?.substituteResourceGroups;
        if (substitutes != null)
            foreach (var group in substitutes)
            {
                if (group?.alternatives == null) continue;
                string alternatives = ResourceCost.FormatCosts(group.alternatives, true);
                if (!string.IsNullOrEmpty(alternatives)) parts.Add(alternatives);
            }
        return string.Join(" • ", parts);
    }

    private void RefreshActions()
    {
        var data = band.Data; bool packed = band.State == BandState.Packed;
        Set(packEncampButtonText, packed ? "Encamp" : "Pack Camp");
        string campStateReason;
        bool canChangeCampState = packed ? band.CanEncamp(out campStateReason) : band.CanPack(out campStateReason);
        SetAction(packEncampButton, canChangeCampState);
        bool canForage = band.CanForage(out string forageReason);
        SetAction(forageButton, canForage);
        ResourceData wild = band.WildFood;
        string climate = band.ForageClimatePenalty > 0f ? $"\nLocal climate: -{band.ForageClimatePenalty:P0}." : string.Empty;
        string season = band.SeasonalForagePenalty > 0f
            ? $"\nSeason: -{band.SeasonalForagePenalty:P0}{(wild != null ? $", except on {wild.resourceName}" : "")}." : string.Empty;
        if (wild != null)
            season = $"\n{wild.resourceName}: +{band.WildFoodAmount} food" + (wild.regrowthTime > 0 ? $". They grow back in {wild.regrowthTime} turns, but not in winter." : ".") + season;
        string land = band.ForageLandBonus != 0 ? $"\nLocal land: {band.ForageLandBonus:+0;-0} food." : string.Empty;
        if (band.ForageWeatherBonus > 0) land += $"\nSpring rain: +{band.ForageWeatherBonus} food.";
        BindActionTooltip(forageButton, "Forage", (canForage
            ? $"Add {band.ForageTotal} food to civilization storage. Costs {band.ForageMovementCost} movement.\nThis tile: {band.ForagesLeft} of {data.foragesPerTile} forages left, then it rests for {data.forageRestTurns} turns."
            : forageReason) + land + season + climate);
        bool canFish = band.CanFish(out string fishReason); SetAction(fishButton, canFish);
        BindActionTooltip(fishButton, "Fish", canFish
            ? $"Catch {band.FishingFood} food from nearby water. Once per turn; costs {band.FishingMovementCost} movement.{(band.SeasonalFishingPenalty > 0f ? $"\nSeason: -{band.SeasonalFishingPenalty:P0}." : "")}{climate}"
            : fishReason);
        bool canGather = band.CanGatherResources(out string gatherReason); SetAction(gatherButton, canGather);
        var gatheringOptions = band.GetGatheringOptions();
        string stocks = string.Join("\n", gatheringOptions.Select(x => x.restKey != null
            ? $"{x.resource.resourceName}: +{x.amount}. After that this tile has none for {x.restTurns} turns."
            : $"{x.resource.resourceName}: +{x.amount}, {x.available} available on this tile."));
        BindActionTooltip(gatherButton, "Gather Resources",
            (canGather ? $"Once per turn; costs {band.GatherMovementCost} movement." : gatherReason) +
            (string.IsNullOrEmpty(stocks) ? "" : "\n" + stocks));
        bool canFound = band.CanFoundSettlement(out string foundReason); SetAction(foundSettlementButton, canFound);
        BindActionTooltip(foundSettlementButton, "Found Settlement", (canFound
            ? "Turn this Band into a permanent settlement. What the camp has built is not lost:" : foundReason + "\nA settlement here would start like this:") +
            "\n" + string.Join("\n", band.DescribeSettlement()));
        bool canSplinter = band.CanSplinterNewBand(out string splinterReason); SetAction(splinterButton, canSplinter);
        BindActionTooltip(splinterButton, "Splinter Band", canSplinter
            ? $"Send {data.splinterPopulationCost} people to an adjacent tile as a new Band. Bands: {band.Owner.BandCount}/{band.Owner.BandCap}." : splinterReason);
        BindActionTooltip(packEncampButton, packed ? "Encamp" : "Pack Camp", canChangeCampState
            ? (packed ? $"Settle here to build, recruit, manufacture and grow. The fire burns 1 Wood every {(band.FirePerTurn > 1 ? "turn now that it is winter" : "2 turns, in winter every turn")}." : "Take down the camp so the Band can move. Structures and progress are kept.")
            : campStateReason);
        string reason = canChangeCampState ? string.Empty : campStateReason;
        if (canChangeCampState)
        {
            if (!canForage) reason = "Forage: " + forageReason;
            else if (!canFound) reason = "Settlement: " + foundReason;
            else if (!canSplinter) reason = "Splinter: " + splinterReason;
        }
        Set(actionReasonText, reason);
    }

    private void RefreshGarrison()
    {
        selectedGarrison.RemoveWhere(x => x == null || !band.Garrison.Contains(x));
        if (equipmentUnit != null && !band.Garrison.Contains(equipmentUnit) && equipmentUnit != band.People) equipmentUnit = null;
        Set(garrisonHeaderText, $"Garrison Management — {band.Garrison.Count}/{band.GarrisonCapacity} {(garrisonExpanded ? "[-]" : "[+]")}");
        if (garrisonExpandedRoot != null) garrisonExpandedRoot.SetActive(garrisonExpanded);
        if (!garrisonExpanded) return;
        ClearChildren(garrisonEntriesRoot);
        // The people themselves come first. They fight beside the garrison but never leave the Band.
        var folk = band.People;
        foreach (var unit in (folk != null ? new[] { folk } : System.Array.Empty<CombatUnit>()).Concat(band.Garrison.Where(x => x != null)))
        {
            var go = new GameObject("Garrison Unit", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement)); go.transform.SetParent(garrisonEntriesRoot, false); go.GetComponent<LayoutElement>().preferredHeight = 28f;
            var label = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>(); label.transform.SetParent(go.transform, false); label.text = unit == folk ? $"Your people  {unit.currentHealth}/{unit.MaxHealth} HP, {(unit.equippedProjectileWeapon ?? unit.equippedWeapon)?.equipmentName ?? "bare hands"}" : $"{unit.UnitName}  {unit.currentHealth}/{unit.MaxHealth} HP"; label.fontSize = 14; label.raycastTarget = false; label.alignment = TextAlignmentOptions.MidlineLeft; label.color = new Color(.93f,.87f,.74f);
            var labelRect = label.rectTransform; labelRect.anchorMin = Vector2.zero; labelRect.anchorMax = Vector2.one; labelRect.offsetMin = new Vector2(8f, 0f); labelRect.offsetMax = new Vector2(-65f, 0f);
            go.GetComponent<Image>().color = selectedGarrison.Contains(unit) ? new Color(.6f,.36f,.16f) : new Color(.13f,.12f,.11f,.85f);
            if (unit == folk) BindActionTooltip(go.GetComponent<Button>(), "Your people", "They fight beside the garrison whenever the Band is in a battle. Give them clubs, spears or throwing spears. If they all fall, the Band is lost.");
            else go.GetComponent<Button>().onClick.AddListener(() => { if (!selectedGarrison.Add(unit)) selectedGarrison.Remove(unit); RefreshGarrison(); });
            var gear = new GameObject("Equipment", typeof(RectTransform), typeof(Image), typeof(Button));
            gear.transform.SetParent(go.transform, false);
            var gearRect = (RectTransform)gear.transform;
            gearRect.anchorMin = new Vector2(1f, 0f); gearRect.anchorMax = Vector2.one;
            gearRect.offsetMin = new Vector2(-60f, 2f); gearRect.offsetMax = new Vector2(-2f, -2f);
            gear.GetComponent<Image>().color = new Color(.3f, .23f, .15f);
            var gearLabel = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            gearLabel.transform.SetParent(gear.transform, false);
            gearLabel.rectTransform.anchorMin = Vector2.zero; gearLabel.rectTransform.anchorMax = Vector2.one;
            gearLabel.rectTransform.offsetMin = gearLabel.rectTransform.offsetMax = Vector2.zero;
            gearLabel.text = "Gear"; gearLabel.fontSize = 13f; gearLabel.color = label.color;
            gearLabel.alignment = TextAlignmentOptions.Center; gearLabel.raycastTarget = false;
            gear.GetComponent<Button>().onClick.AddListener(() => { equipmentUnit = equipmentUnit == unit ? null : unit; RefreshGarrison(); });
            if (equipmentUnit == unit) AddGarrisonEquipmentRows(unit);
        }
        nearbyArmies.Clear();
        if (band.Owner?.combatUnits != null) nearbyArmies.AddRange(band.Owner.combatUnits.Where(x => x != null && !x.isStored && CampaignArmyService.IsRepresentative(x) && x.planetIndex == band.PlanetIndex && x.currentLayer == TileLayer.Surface && x.currentTileIndex == band.CurrentTileIndex));
        if (nearbyArmyDropdown != null) { nearbyArmyDropdown.ClearOptions(); nearbyArmyDropdown.AddOptions(nearbyArmies.Select(x => x.MilitaryFormationName ?? x.UnitName).ToList()); nearbyArmyDropdown.interactable = nearbyArmies.Count > 1; }
        SetAction(formArmyButton, selectedGarrison.Count > 0 && selectedGarrison.Count <= (band.Owner?.GetMaxArmySize() ?? CampaignArmyService.DefaultArmySize)); SetAction(garrisonArmyButton, nearbyArmies.Count > 0);
    }

    private void AddGarrisonEquipmentRows(CombatUnit unit)
    {
        var owner = band.Owner;
        if (owner == null || garrisonEntriesRoot == null) return;
        AddGarrisonEquipmentRow($"Current: ATK {Mathf.Max(unit.CurrentMeleeAttack, unit.CurrentRangedAttack)}  DEF {unit.CurrentDefense}  " +
            $"MOVE {unit.GetTurnMovementBudget()}  WEATHER {unit.GetEquipmentWeatherDamageReduction():P0}", false,
            "Current unit stats. Equipment changes below show raw item modifier differences.", () => { });
        var slots = new[]
        {
            (type: EquipmentType.Weapon, projectile: (bool?)false, name: "Melee weapon"),
            (type: EquipmentType.Weapon, projectile: (bool?)true, name: "Ranged weapon"),
            (type: EquipmentType.Body, projectile: (bool?)null, name: "Armor"),
            (type: EquipmentType.Shield, projectile: (bool?)null, name: "Shield")
        };
        foreach (var slot in slots)
        {
            var current = slot.projectile.HasValue
                ? unit.GetEquippedWeapon(slot.projectile.Value) : unit.GetEquippedItem(slot.type);
            AddGarrisonEquipmentRow($"{slot.name}: {current?.equipmentName ?? "None"}" +
                (current != null ? "  [Unequip]" : string.Empty), current != null,
                current != null ? string.Join("\n", current.GetStatLines().Concat(current.GetAbilityLines(true))) : "No item equipped.",
                () => ChangeGarrisonEquipment(unit, slot.type, slot.projectile, null));
            var choices = owner.equipmentInventory.Where(x => x.Key != null && x.Value > 0 &&
                         x.Key.equipmentType == slot.type &&
                         (!slot.projectile.HasValue || BaseUnit.IsProjectileWeapon(x.Key) == slot.projectile.Value) &&
                         x.Key.IsAllowedForArchetype(unit.UnitDataAsset))
                     .OrderBy(x => x.Key.equipmentName).ToArray();
            if (choices.Length == 0)
                AddGarrisonEquipmentRow("  No compatible equipment in stock", false,
                    "Manufacture or acquire compatible equipment to equip this unit.", () => { });
            foreach (var item in choices)
            {
                var choice = item.Key;
                var displacedShield = choice.equipmentType == EquipmentType.Weapon && choice.isTwoHanded
                    ? unit.equippedShield : null;
                string delta = EquipmentDelta(choice, current, displacedShield);
                string details = "Item modifier changes may differ from final unit stats.\n" + string.Join("\n", choice.GetStatLines().Concat(choice.GetAbilityLines(true)));
                if (choice.isTwoHanded && unit.equippedShield != null)
                    details += "\nEquipping this weapon returns the shield to inventory.";
                bool compatibleHands = slot.type != EquipmentType.Shield ||
                    (unit.equippedWeapon?.isTwoHanded != true && unit.equippedProjectileWeapon?.isTwoHanded != true);
                if (!compatibleHands) details += "\nRequires a one-handed weapon.";
                bool meetsRequirements = choice.IsValidForUnit(unit, owner);
                if (!meetsRequirements) details += "\nRequires additional level, technology, or culture.";
                string action = meetsRequirements && compatibleHands ? "Equip" : "Locked";
                AddGarrisonEquipmentRow($"  [{action}] {choice.equipmentName} x{item.Value}  {delta}", compatibleHands && meetsRequirements,
                    details, () => ChangeGarrisonEquipment(unit, slot.type, slot.projectile, choice));
            }
        }
    }

    private static string EquipmentDelta(EquipmentData item, EquipmentData current, EquipmentData displaced)
    {
        float weather = item.reducesWeatherDamage ? item.weatherDamageReduction : 0f;
        float oldWeather = current != null && current.reducesWeatherDamage ? current.weatherDamageReduction : 0f;
        if (displaced != null && displaced.reducesWeatherDamage) oldWeather += displaced.weatherDamageReduction;
        return $"ATK {item.attackBonus - (current?.attackBonus ?? 0f) - (displaced?.attackBonus ?? 0f):+0.##;-0.##;0} " +
            $"DEF {item.defenseBonus - (current?.defenseBonus ?? 0f) - (displaced?.defenseBonus ?? 0f):+0.##;-0.##;0} " +
            $"MOV {item.movementBonus - (current?.movementBonus ?? 0f) - (displaced?.movementBonus ?? 0f):+0.##;-0.##;0} " +
            $"PEN {item.armorPenetration - (current?.armorPenetration ?? 0f) - (displaced?.armorPenetration ?? 0f):+0.##;-0.##;0} " +
            $"WEATHER {(weather - oldWeather):+0%;-0%;0%}";
    }

    private void AddGarrisonEquipmentRow(string text, bool interactable, string details, UnityEngine.Events.UnityAction action)
    {
        var go = new GameObject("Garrison Equipment", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
        go.transform.SetParent(garrisonEntriesRoot, false);
        go.GetComponent<LayoutElement>().preferredHeight = 28f;
        go.GetComponent<Image>().color = new Color(.10f, .13f, .18f, .95f);
        var button = go.GetComponent<Button>(); button.interactable = interactable; button.onClick.AddListener(action);
        var label = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
        label.transform.SetParent(go.transform, false); label.text = text; label.fontSize = 13f;
        label.enableAutoSizing = true; label.fontSizeMin = 9f; label.fontSizeMax = 13f;
        label.alignment = TextAlignmentOptions.MidlineLeft; label.color = new Color(.93f, .87f, .74f); label.raycastTarget = false;
        label.rectTransform.anchorMin = Vector2.zero; label.rectTransform.anchorMax = Vector2.one;
        label.rectTransform.offsetMin = new Vector2(12f, 0f); label.rectTransform.offsetMax = new Vector2(-4f, 0f);
        BindActionTooltip(button, text, details);
    }

    private void ChangeGarrisonEquipment(CombatUnit unit, EquipmentType slot, bool? projectile, EquipmentData item)
    {
        if (band?.Owner == null || unit == null || (!band.Garrison.Contains(unit) && unit != band.People)) return;
        bool success;
        string reason;
        changingGarrisonEquipment = true;
        try
        {
            success = item != null ? band.Owner.TryEquipUnit(unit, item, out reason) :
                projectile.HasValue ? band.Owner.TryUnequipWeapon(unit, projectile.Value, out reason) :
                band.Owner.TryUnequipUnit(unit, slot, out reason);
        }
        finally { changingGarrisonEquipment = false; }
        if (!success) ShowMessage(reason);
        Refresh();
    }

    private void Bind(ProductionButtonBinding binding, BandStructureData data) { if (binding == null) return; binding.structure = data; binding.unit = null; Wire(binding.button, () => Queue(binding)); }
    private void Bind(ProductionButtonBinding binding, CombatUnitData data) { if (binding == null) return; binding.unit = data; binding.structure = null; Wire(binding.button, () => Queue(binding)); }
    private void Queue(ProductionButtonBinding binding) { if (band == null) return; bool ok = binding.structure != null ? band.QueueStructure(binding.structure) : binding.equipment != null ? band.QueueEquipment(binding.equipment) : band.QueueMilitaryUnit(binding.unit); if (!ok) ShowMessage("Production could not be started."); Refresh(); }
    private void TogglePackedState()
    {
        if (band == null) return;
        string reason;
        bool canChange = band.State == BandState.Packed
            ? band.CanEncamp(out reason)
            : band.CanPack(out reason);
        if (!canChange) ShowMessage(reason);
        else if (!(band.State == BandState.Packed ? band.Encamp() : band.Pack()))
            ShowMessage("The Band could not change camp state.");
        Refresh();
    }
    private void Forage() { if (band == null) return; if (!band.CanForage(out string reason)) ShowMessage(reason); else band.Forage(); Refresh(); }
    private void Fish() { if (band == null) return; if (!band.CanFish(out string reason)) ShowMessage(reason); else band.Fish(); Refresh(); }
    private void Gather()
    {
        if (band == null) return;
        if (!band.CanGatherResources(out string reason)) ShowMessage(reason);
        else
        {
            string feedback = string.Join(", ", band.GetGatherableResources().Select(x => $"+{x.amount} {x.resource.resourceName}"));
            if (band.GatherResources()) ShowMessage(feedback);
        }
        Refresh();
    }
    private void ToggleGarrison() { garrisonExpanded = !garrisonExpanded; RefreshGarrison(); }
    private void SelectAll() { selectedGarrison.Clear(); foreach (var unit in band.Garrison.Where(x => x != null)) selectedGarrison.Add(unit); RefreshGarrison(); }
    private void DeselectAll() { selectedGarrison.Clear(); RefreshGarrison(); }
    private void FormArmy() { if (!band.FormArmy(selectedGarrison.ToList(), out _)) ShowMessage("Selected units cannot form an army. If an army is already standing at this camp, move it out first."); else selectedGarrison.Clear(); Refresh(); }
    private void GarrisonArmy() { int i = nearbyArmyDropdown?.value ?? 0; if (i < 0 || i >= nearbyArmies.Count) { ShowMessage("No eligible army is present."); return; } if (!band.TryGarrisonArmy(nearbyArmies[i], out string reason)) ShowMessage(reason); Refresh(); }
    private void FoundSettlement() { City city = band.FoundSettlement(out string reason); if (city == null) { ShowMessage(reason); return; } Hide(); if (UIManager.Instance != null && UIManager.Instance.TryShowPanel("CityPanel")) UIManager.Instance.GetPanel("CityPanel")?.GetComponent<CityUI>()?.ShowForCity(city); }
    private void Splinter() { if (!band.CanSplinterNewBand(out string reason)) { ShowMessage(reason); return; } UnitSelectionManager.Instance?.BeginSplinterTargeting(); }
    private void OnBandChanged(Band changed) { if (changed == band) RequestRefresh(); }
    private void OnFoodChanged(int amount, int delta) { RequestRefresh(); }
    private void OnEquipmentChanged(EquipmentData equipment, int count) { if (!changingGarrisonEquipment) RequestRefresh(); }
    private void OnResourceChanged(ResourceData resource, int amount) { RequestRefresh(); }
    private void OnBandDestroyed(Band destroyed, BandLossReason reason) { if (destroyed != band) return; UnitSelectionManager.Instance?.DeselectBand(); Hide(); }
    private void ShowMessage(string message) { Set(garrisonMessageText, message); if (!string.IsNullOrEmpty(message)) UIManager.Instance?.ShowNotification(message); }
    private static void ClearChildren(Transform root) { if (root == null) return; for (int i=root.childCount-1;i>=0;i--) { var child = root.GetChild(i).gameObject; child.SetActive(false); Destroy(child); } }
    private static void Wire(Button button, UnityEngine.Events.UnityAction action) { if (button == null) return; button.onClick.RemoveListener(action); button.onClick.AddListener(action); }
    private static void SetAction(Button button, bool enabled) { if (button != null) button.interactable = enabled; }
    private static void Set(TMP_Text text, string value) { if (text != null) text.text = value; }
}
