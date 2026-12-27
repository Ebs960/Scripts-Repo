using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Compact, prefab-authored management panel for the selected campaign Band.</summary>
public sealed class BandPanel : MonoBehaviour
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
    private Band band;
    private Civilization observedOwner;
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

    private void OnEnable() { Band.BandChanged += OnBandChanged; Band.BandDestroyed += OnBandDestroyed; }
    private void OnDisable()
    {
        Band.BandChanged -= OnBandChanged; Band.BandDestroyed -= OnBandDestroyed;
        if (observedOwner != null) observedOwner.OnFoodChanged -= OnFoodChanged;
        observedOwner = null;
        productionPopup?.HideImmediately();
    }

    private void OnDestroy()
    {
        if (productionPopup != null) Destroy(productionPopup.gameObject);
    }

    public void Show(Band value)
    {
        if (value != null && UIManager.Instance != null && !UIManager.Instance.TryShowPanel("BandPanel")) return;
        band = value; selectedGarrison.Clear(); gameObject.SetActive(value != null);
        if (value != null) Refresh();
    }
    public void Hide() { band = null; selectedGarrison.Clear(); gameObject.SetActive(false); UIManager.Instance?.HidePanel("BandPanel"); }
    public void Close() { UnitSelectionManager.Instance?.DeselectBand(); Hide(); }

    public void Refresh()
    {
        if (band == null) return;
        if (observedOwner != band.Owner)
        {
            if (observedOwner != null) observedOwner.OnFoodChanged -= OnFoodChanged;
            observedOwner = band.Owner;
            if (observedOwner != null) observedOwner.OnFoodChanged += OnFoodChanged;
        }
        var data = band.Data; var yields = band.GetCurrentYields();
        Set(titleText, data?.displayName ?? "Band"); Set(ownerText, $"Owner  {band.Owner?.civData?.civName ?? "None"}");
        Set(populationText, $"Population  {band.Population}");
        Set(foodText, $"Civ Food  {band.Owner?.food ?? 0}  •  Band +{band.FoodPerTurn}/turn  •  Upkeep -{band.FoodRequiredPerTurn}/turn");
        if (starvationText != null)
        {
            starvationText.gameObject.SetActive(band.IsStarving);
            if (band.IsStarving)
            {
                int loss = band.ConsecutiveStarvationTurns + 1 > (data?.starvationGraceTurns ?? 0)
                    ? Mathf.Max(1, Mathf.CeilToInt(band.Population * (data?.populationLossPctPerStarvingTurn ?? .1f))) : 0;
                starvationText.text = $"CIV FAMINE {band.ConsecutiveStarvationTurns}/{data?.collapseAfterStarvationTurns ?? 0} • next loss {loss} if famine continues";
            }
        }
        Set(stateText, band.State.ToString()); Set(movementText, $"Movement  {band.CurrentMovePoints}/{data?.movementPoints ?? 0}");
        SetYields(band.FoodPerTurn, yields.production, yields.gold, yields.science, yields.culture, yields.faith, yields.policyPoints);
        Set(structuresText, "Built  " + (band.BuiltStructures.Count == 0 ? "None" : string.Join(", ", band.BuiltStructures.Where(x => x != null).Select(x => x.structureName))));
        RefreshProduction(yields.production); RefreshProductionButtons(); RefreshActions(); RefreshGarrison();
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
        else { Set(productionText, "No Active Production"); Set(productionTurnsText, string.Empty); if (productionProgressFill != null) productionProgressFill.fillAmount = 0f; return; }
        Set(productionText, $"{name}  {band.ProductionProgress}/{required}");
        int remaining = Mathf.Max(0, required - band.ProductionProgress);
        Set(productionTurnsText, productionPerTurn > 0 ? $"{Mathf.CeilToInt((float)remaining / productionPerTurn)} turns" : "No production income");
        if (productionProgressFill != null) productionProgressFill.fillAmount = Mathf.Clamp01((float)band.ProductionProgress / required);
    }

    private void RefreshProductionButtons()
    {
        foreach (var binding in StructureBindings) RefreshBinding(binding);
        foreach (var binding in RecruitmentBindings) RefreshBinding(binding);
    }

    private void RefreshBinding(ProductionButtonBinding binding)
    {
        if (binding == null || binding.button == null) return;
        bool available; string reason = string.Empty; bool completed = false; bool inProgress = false;
        if (binding.structure != null)
        {
            bool offered = band.Data?.allowedStructures?.Contains(binding.structure) == true;
            completed = band.BuiltStructures.Contains(binding.structure); inProgress = band.QueuedStructure == binding.structure;
            available = offered && band.CanQueueStructure(binding.structure, out reason);
            if (!offered) reason = "Not available to this Band.";
            if (binding.icon != null) binding.icon.sprite = binding.structure.icon; Set(binding.nameText, binding.structure.structureName);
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
        string status = completed ? "COMPLETED" : inProgress ? "IN PROGRESS" : available ? FormatCost(binding) : reason;
        Set(binding.costStatusText, status);
        EnsureProductionPopup();
        var tooltip = binding.button.GetComponent<SimpleTooltipTarget>();
        if (tooltip == null) tooltip = binding.button.gameObject.AddComponent<SimpleTooltipTarget>();
        var info = ResearchPopupInfo.Create(binding.nameText?.text, binding.icon?.sprite, TechAge.PaleolithicAge,
            completed ? ResearchPopupStatus.Completed : inProgress ? ResearchPopupStatus.Active :
            available ? ResearchPopupStatus.Available : ResearchPopupStatus.Locked,
            binding.structure != null ? binding.structure.productionCost : binding.unit?.bandProductionCost ?? 0,
            inProgress ? band.ProductionProgress : 0, band.GetCurrentYields().production, "Production");
        info.age = binding.structure != null ? "Camp structure" : "Recruitment";
        info.description = binding.structure != null ? binding.structure.description : binding.unit?.description;
        info.bonuses = binding.structure != null ? BuildStructureDetails(binding.structure) : BuildUnitDetails(binding.unit);
        info.economicEffects = FormatCost(binding);
        if (!available && !completed && !inProgress) info.prerequisites = reason;
        tooltip.Bind(productionPopup, () => info);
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
        Add(data.movementBonus, "Movement"); Add(data.forageBonus, "Foraging bonus");
        lines.Add(data.activeWhilePacked ? $"Packed effects: {data.packedEffectMultiplier:P0} strength" : "Active only while encamped.");
        return string.Join("\n", lines);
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
        int production = binding.structure != null ? binding.structure.productionCost : Mathf.Max(1, binding.unit?.bandProductionCost ?? 1);
        int gold = binding.structure != null ? binding.structure.goldCost : binding.unit?.goldCost ?? 0;
        ResourceCost[] resources = binding.structure != null ? binding.structure.resourceCosts : binding.unit?.requiredResourceCosts;
        var parts = new List<string> { $"{production} Production" }; if (gold > 0) parts.Add($"{gold} Gold");
        if (resources != null) parts.AddRange(resources.Where(x => x?.resource != null && x.amount > 0).Select(x => $"{x.amount} {x.resource.resourceName}"));
        return string.Join(" • ", parts);
    }

    private void RefreshActions()
    {
        var data = band.Data; bool packed = band.State == BandState.Packed;
        Set(packEncampButtonText, packed ? "Encamp" : "Pack Camp");
        SetAction(packEncampButton, data != null && band.CurrentMovePoints >= (packed ? data.encampMovementCost : data.packMovementCost));
        bool canForage = band.CanForage(out string forageReason);
        SetAction(forageButton, canForage);
        var forageTooltip = forageButton != null ? forageButton.GetComponent<SimpleTooltipTarget>() : null;
        if (forageTooltip != null)
            forageTooltip.Bind("Forage", canForage
                ? $"Add {band.ForageFood} food to civilization storage. Once per turn; costs {band.ForageMovementCost} movement."
                : forageReason);
        bool canFound = band.CanFoundSettlement(out string foundReason); SetAction(foundSettlementButton, canFound);
        bool canSplinter = band.CanSplinterNewBand(out string splinterReason); SetAction(splinterButton, canSplinter);
        string reason = string.Empty;
        int stateCost = packed ? data?.encampMovementCost ?? int.MaxValue : data?.packMovementCost ?? int.MaxValue;
        if (band.CurrentMovePoints < stateCost) reason = $"{(packed ? "Encamp" : "Pack")}: not enough movement.";
        else if (!canForage) reason = "Forage: " + forageReason;
        else if (!canFound) reason = "Settlement: " + foundReason;
        else if (!canSplinter) reason = "Splinter: " + splinterReason;
        Set(actionReasonText, reason);
    }

    private void RefreshGarrison()
    {
        selectedGarrison.RemoveWhere(x => x == null || !band.Garrison.Contains(x));
        Set(garrisonHeaderText, $"Garrison Management — {band.Garrison.Count}/{band.GarrisonCapacity} {(garrisonExpanded ? "[-]" : "[+]")}");
        if (garrisonExpandedRoot != null) garrisonExpandedRoot.SetActive(garrisonExpanded);
        if (!garrisonExpanded) return;
        ClearChildren(garrisonEntriesRoot);
        foreach (var unit in band.Garrison.Where(x => x != null))
        {
            var go = new GameObject("Garrison Unit", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement)); go.transform.SetParent(garrisonEntriesRoot, false); go.GetComponent<LayoutElement>().preferredHeight = 28f;
            var label = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>(); label.transform.SetParent(go.transform, false); label.text = unit.UnitName; label.fontSize = 14; label.raycastTarget = false; label.alignment = TextAlignmentOptions.MidlineLeft; label.color = new Color(.93f,.87f,.74f);
            var labelRect = label.rectTransform; labelRect.anchorMin = Vector2.zero; labelRect.anchorMax = Vector2.one; labelRect.offsetMin = new Vector2(8f, 0f); labelRect.offsetMax = new Vector2(-8f, 0f);
            go.GetComponent<Image>().color = selectedGarrison.Contains(unit) ? new Color(.6f,.36f,.16f) : new Color(.13f,.12f,.11f,.85f);
            go.GetComponent<Button>().onClick.AddListener(() => { if (!selectedGarrison.Add(unit)) selectedGarrison.Remove(unit); RefreshGarrison(); });
        }
        nearbyArmies.Clear();
        if (band.Owner?.combatUnits != null) nearbyArmies.AddRange(band.Owner.combatUnits.Where(x => x != null && !x.isStored && CampaignArmyService.IsRepresentative(x) && x.planetIndex == band.PlanetIndex && x.currentLayer == TileLayer.Surface && x.currentTileIndex == band.CurrentTileIndex));
        if (nearbyArmyDropdown != null) { nearbyArmyDropdown.ClearOptions(); nearbyArmyDropdown.AddOptions(nearbyArmies.Select(x => x.MilitaryFormationName ?? x.UnitName).ToList()); nearbyArmyDropdown.interactable = nearbyArmies.Count > 1; }
        SetAction(formArmyButton, selectedGarrison.Count > 0 && selectedGarrison.Count <= (band.Owner?.GetMaxArmySize() ?? CampaignArmyService.DefaultArmySize)); SetAction(garrisonArmyButton, nearbyArmies.Count > 0);
    }

    private void Bind(ProductionButtonBinding binding, BandStructureData data) { if (binding == null) return; binding.structure = data; binding.unit = null; Wire(binding.button, () => Queue(binding)); }
    private void Bind(ProductionButtonBinding binding, CombatUnitData data) { if (binding == null) return; binding.unit = data; binding.structure = null; Wire(binding.button, () => Queue(binding)); }
    private void Queue(ProductionButtonBinding binding) { if (band == null) return; bool ok = binding.structure != null ? band.QueueStructure(binding.structure) : band.QueueMilitaryUnit(binding.unit); if (!ok) ShowMessage("Production could not be started."); Refresh(); }
    private void TogglePackedState() { if (band == null) return; bool ok = band.State == BandState.Packed ? band.Encamp() : band.Pack(); if (!ok) ShowMessage("Not enough movement."); Refresh(); }
    private void Forage() { if (band == null) return; if (!band.CanForage(out string reason)) ShowMessage(reason); else band.Forage(); Refresh(); }
    private void ToggleGarrison() { garrisonExpanded = !garrisonExpanded; RefreshGarrison(); }
    private void SelectAll() { selectedGarrison.Clear(); foreach (var unit in band.Garrison.Where(x => x != null)) selectedGarrison.Add(unit); RefreshGarrison(); }
    private void DeselectAll() { selectedGarrison.Clear(); RefreshGarrison(); }
    private void FormArmy() { if (!band.FormArmy(selectedGarrison.ToList(), out _)) ShowMessage("Selected units cannot form an army. If an army is already standing at this camp, move it out first."); else selectedGarrison.Clear(); Refresh(); }
    private void GarrisonArmy() { int i = nearbyArmyDropdown?.value ?? 0; if (i < 0 || i >= nearbyArmies.Count) { ShowMessage("No eligible army is present."); return; } if (!band.TryGarrisonArmy(nearbyArmies[i], out string reason)) ShowMessage(reason); Refresh(); }
    private void FoundSettlement() { City city = band.FoundSettlement(out string reason); if (city == null) { ShowMessage(reason); return; } Hide(); if (UIManager.Instance != null && UIManager.Instance.TryShowPanel("CityPanel")) UIManager.Instance.GetPanel("CityPanel")?.GetComponent<CityUI>()?.ShowForCity(city); }
    private void Splinter() { if (!band.CanSplinterNewBand(out string reason)) { ShowMessage(reason); return; } UnitSelectionManager.Instance?.BeginSplinterTargeting(); }
    private void OnBandChanged(Band changed) { if (changed == band) Refresh(); }
    private void OnFoodChanged(int amount, int delta) { Refresh(); }
    private void OnBandDestroyed(Band destroyed, BandLossReason reason) { if (destroyed != band) return; UnitSelectionManager.Instance?.DeselectBand(); Hide(); }
    private void ShowMessage(string message) { Set(garrisonMessageText, message); if (!string.IsNullOrEmpty(message)) UIManager.Instance?.ShowNotification(message); }
    private static void ClearChildren(Transform root) { if (root == null) return; for (int i=root.childCount-1;i>=0;i--) Destroy(root.GetChild(i).gameObject); }
    private static void Wire(Button button, UnityEngine.Events.UnityAction action) { if (button == null) return; button.onClick.RemoveListener(action); button.onClick.AddListener(action); }
    private static void SetAction(Button button, bool enabled) { if (button != null) button.interactable = enabled; }
    private static void Set(TMP_Text text, string value) { if (text != null) text.text = value; }
}
