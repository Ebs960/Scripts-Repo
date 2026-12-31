using System.Collections.Generic;
using System;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Serialization;
using UnityEngine.UI;

/// <summary>Prefab-driven bottom HUD for a selected campaign army.</summary>
public sealed partial class CampaignArmyPanel : MonoBehaviour
{
    public static CampaignArmyPanel Active { get; private set; }

    [Header("Authored Army HUD")]
    [SerializeField] private GameObject rootPanel;
    [SerializeField] private TMP_Text armyNameText;
    [SerializeField] private TMP_InputField renameInput;
    [SerializeField] private Button renamePenButton;
    [SerializeField] private Button renameConfirmButton;
    [SerializeField] private TMP_Text combatCapacityText;
    [SerializeField] private TMP_Text workerCountText;
    [SerializeField] private Transform commanderArea;
    [SerializeField] private TMP_Text commanderText;
    [SerializeField] private Button commanderButton;
    [SerializeField] private Transform rosterContent;
    [SerializeField] private ArmyRosterCardView combatUnitCardPrefab;
    [SerializeField] private ArmyRosterCardView workerUnitCardPrefab;
    [SerializeField] private Button defenseModeButton;
    [SerializeField] private GameObject defenseModeActiveIndicator;
    [SerializeField] private Button buildButton;
    [SerializeField] private ArmyRosterSelection rosterSelection;
    [FormerlySerializedAs("selectedCountText")]
    [SerializeField] private TMP_Text movementText;

    private readonly List<ArmyRosterCardView> cards = new();
    private CombatUnit selectedArmy;
    private Action<BaseUnit> onInspectedUnitChanged;
    private string nameBeforeEdit;
    private bool isEditingName;
    private TMP_Dropdown buildDropdownTemplate;
    private TMP_Dropdown buildDropdown;

    internal void SetBuildDropdownTemplate(TMP_Dropdown template) => buildDropdownTemplate = template;

    public static CampaignArmyPanel GetOrCreate(Component host)
    {
        if (host == null) return null;
        return host.GetComponent<CampaignArmyPanel>()
            ?? host.GetComponentInChildren<CampaignArmyPanel>(true)
            ?? host.GetComponentInParent<CampaignArmyPanel>()
            ?? FindAnyObjectByType<CampaignArmyPanel>(FindObjectsInactive.Include);
    }

    private void Awake()
    {
        Active = this;
        if (rosterSelection == null) rosterSelection = GetComponent<ArmyRosterSelection>();
        if (combatCapacityText == null)
            combatCapacityText = GetComponentInParent<UnitInfoPanel>()?.StackInfoText;
        renamePenButton?.onClick.AddListener(ToggleRename);
        renameConfirmButton?.onClick.AddListener(CommitRename);
        renameInput?.onSubmit.AddListener(_ => CommitRename());
        defenseModeButton?.onClick.AddListener(ToggleDefenseMode);
        buildButton?.onClick.AddListener(OpenArmyBuildMenu);
        commanderButton?.onClick.AddListener(OpenCommanderManagement);
        SetRenameMode(false);
    }

    private void OnDestroy()
    {
        if (Active == this) Active = null;
    }

    private void Update()
    {
        if (buildDropdown != null && buildDropdown.gameObject.activeSelf && !buildDropdown.IsExpanded)
            buildDropdown.gameObject.SetActive(false);
        // Commanders are assigned from the Military panel while this HUD stays open.
        if (commanderText != null && selectedArmy != null && rootPanel != null && rootPanel.activeSelf && Time.frameCount % 30 == 0)
            commanderText.text = GetCommanderLabel(selectedArmy);
        if (selectedArmy != null && rootPanel != null && rootPanel.activeSelf && Time.frameCount % 12 == 0)
            RefreshMovement();
        if (!isEditingName || Keyboard.current == null) return;
        if (Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            if (UIManager.Instance != null) UIManager.Instance.TryHandleCampaignEscape();
            else if (!InputManager.EscapeAlreadyHandled) { InputManager.MarkEscapeHandled(); CancelRename(); }
        }
    }


    public void Show(CombatUnit unit)
    {
        var representative = CampaignArmyService.GetRepresentative(unit);
        if (selectedArmy != representative) CloseBuildMenu();
        selectedArmy = representative;
        if (selectedArmy == null) { Hide(); return; }
        rosterSelection?.SetFormation(selectedArmy);
        if (rootPanel == null)
        {
            Debug.LogWarning("[CampaignArmyPanel] Assign the authored Army HUD root and card prefabs in the Inspector.");
            return;
        }
        if (UsesRoyalStyle) { ShowRoyal(); Refresh(); return; }
        rootPanel.SetActive(selectedArmy != null);
        LeftDock.Add(rootPanel.transform as RectTransform);
        if (renamePenButton != null && !isEditingName) renamePenButton.gameObject.SetActive(true);
        Refresh();
    }

    public void Hide()
    {
        CloseBuildMenu();
        HideRoyal();
        selectedArmy = null;
        onInspectedUnitChanged = null;
        rosterSelection?.SetFormation(null);
        if (isEditingName)
        {
            renameInput?.SetTextWithoutNotify(nameBeforeEdit);
            SetRenameMode(false);
        }
        if (renamePenButton != null) renamePenButton.gameObject.SetActive(false);
        if (renameConfirmButton != null) renameConfirmButton.gameObject.SetActive(false);
        if (rootPanel != null) rootPanel.SetActive(false);
        ClearCards();
    }

    public void SetInspector(Action<BaseUnit> inspectedUnitChanged)
        => onInspectedUnitChanged = inspectedUnitChanged;

    public void Inspect(BaseUnit unit)
    {
        if (selectedArmy == null) return;
        if (rosterSelection == null ||
            rosterSelection.SelectedCombatUnits.Count + rosterSelection.SelectedWorkers.Count != 1)
        {
            onInspectedUnitChanged?.Invoke(null);
            return;
        }

        var selectedCombat = rosterSelection.SelectedCombatUnits;
        var selectedWorkers = rosterSelection.SelectedWorkers;
        BaseUnit selected = selectedCombat.Count == 1 ? selectedCombat[0] : selectedWorkers[0];
        onInspectedUnitChanged?.Invoke(selected);
    }

    public void ClearRosterSelection()
    {
        rosterSelection?.Clear();
        Inspect(null);
        Refresh();
    }

    public void Refresh()
    {
        selectedArmy = CampaignArmyService.GetRepresentative(selectedArmy);
        if (selectedArmy == null) { Hide(); return; }
        var combat = CampaignArmyService.GetMembers(selectedArmy);
        var workers = CampaignArmyService.GetArmyWorkers(selectedArmy);
        rosterSelection?.Prune(combat, workers);
        if (UsesRoyalStyle)
        {
            if (combatCapacityText != null) combatCapacityText.gameObject.SetActive(false);
            RedrawRoyal();
            return;
        }
        string armyName = string.IsNullOrWhiteSpace(selectedArmy.MilitaryFormationName)
            ? selectedArmy.MilitaryFormationType.ToString() : selectedArmy.MilitaryFormationName;
        if (armyNameText != null && !isEditingName)
        {
            string formationType = selectedArmy.MilitaryFormationType.ToString();
            armyNameText.text = string.IsNullOrWhiteSpace(selectedArmy.MilitaryFormationName)
                ? formationType : $"{armyName}  |  {formationType}";
        }
        if (combatCapacityText != null)
        {
            combatCapacityText.gameObject.SetActive(true);
            int capacity = selectedArmy.owner != null ? selectedArmy.owner.GetMaxArmySize() : combat.Count;
            combatCapacityText.text = $"Army {combat.Count}/{capacity}";
        }
        if (commanderText != null) commanderText.text = GetCommanderLabel(selectedArmy);
        bool playerOwned = selectedArmy.owner != null && selectedArmy.owner.isPlayerControlled;
        if (commanderButton != null) commanderButton.interactable = playerOwned;
        if (renamePenButton != null) renamePenButton.interactable = playerOwned;
        if (workerCountText != null)
        {
            workerCountText.text = workers.Count > 0 ? $"Support: {workers.Count}" : string.Empty;
            workerCountText.gameObject.SetActive(workers.Count > 0);
        }
        if (buildButton != null)
        {
            bool showBuild = playerOwned && selectedArmy.currentLayer == TileLayer.Surface &&
                (workers.Count > 0 || HasTrapBuilder(combat));
            buildButton.gameObject.SetActive(showBuild);
            if (!showBuild) CloseBuildMenu();
        }
        bool defended = CampaignArmyService.IsInDefenseMode(selectedArmy);
        if (defenseModeButton != null) defenseModeButton.interactable = playerOwned && combat.Count > 0;
        if (defenseModeActiveIndicator != null) defenseModeActiveIndicator.SetActive(defended);
        RefreshMovement(combat, workers);
        RebuildCards(combat, workers);
    }

    private void RefreshMovement()
        => RefreshMovement(CampaignArmyService.GetMembers(selectedArmy), CampaignArmyService.GetArmyWorkers(selectedArmy));

    private void RefreshMovement(IReadOnlyList<CombatUnit> combat, IReadOnlyList<WorkerUnit> workers)
    {
        if (movementText == null) return;
        int remaining = int.MaxValue;
        int budget = int.MaxValue;
        bool hasUnits = false;
        if (combat != null)
            foreach (var unit in combat)
            {
                if (unit == null) continue;
                hasUnits = true;
                remaining = Mathf.Min(remaining, unit.currentMovePoints);
                budget = Mathf.Min(budget, unit.GetTurnMovementBudget());
            }
        if (workers != null)
            foreach (var unit in workers)
            {
                if (unit == null) continue;
                hasUnits = true;
                remaining = Mathf.Min(remaining, unit.currentMovePoints);
                budget = Mathf.Min(budget, unit.GetTurnMovementBudget());
            }

        movementText.gameObject.SetActive(hasUnits);
        movementText.text = hasUnits ? $"Movement  {remaining}/{budget} MP" : string.Empty;
    }

    private void OpenCommanderManagement()
    {
        if (selectedArmy == null || UIManager.Instance == null) return;
        UIManager.Instance.ShowMilitaryPanel(selectedArmy.owner);
        var panel = UIManager.Instance.militaryPanel;
        if (panel != null && panel.activeInHierarchy)
            panel.GetComponent<MilitaryPanel>()?.ShowCommanderManagement(CampaignArmyService.EnsureArmyIdentity(selectedArmy));
    }

    private static string GetCommanderLabel(CombatUnit army)
    {
        var assignment = MilitaryCommanderAssignmentService.Instance != null
            ? MilitaryCommanderAssignmentService.Instance.GetAssignment(army.MilitaryFormationId) : null;
        if (assignment == null) return "No general";
        if (assignment.CharacterKind == CommanderCharacterKind.Governor)
        {
            var governor = army.owner != null && army.owner.governors != null
                ? army.owner.governors.Find(g => g != null && g.Id == assignment.CharacterId) : null;
            return governor != null ? $"General: {governor.Name}" : "No general";
        }
        var admiral = AdmiralManager.Instance != null ? AdmiralManager.Instance.GetAdmiral(assignment.CharacterId) : null;
        return admiral != null ? $"Admiral: {admiral.admiralName}" : "No general";
    }

    private void RebuildCards(IReadOnlyList<CombatUnit> combat, IReadOnlyList<WorkerUnit> workers)
    {
        if (rosterContent == null) return;
        int index = 0;
        foreach (var unit in combat)
        {
            if (unit == null || combatUnitCardPrefab == null) continue;
            CombatUnit captured = unit;
            var view = GetCard(index++, combatUnitCardPrefab);
            view.Bind(unit, false, rosterSelection.IsSelected(unit), () => OnCombatCardClicked(captured));
        }
        foreach (var worker in workers)
        {
            if (worker == null || workerUnitCardPrefab == null) continue;
            WorkerUnit captured = worker;
            var view = GetCard(index++, workerUnitCardPrefab);
            view.Bind(worker, true, rosterSelection.IsSelected(worker), () => OnWorkerCardClicked(captured));
        }
        for (int i = index; i < cards.Count; i++)
        {
            if (cards[i] == null) continue;
            cards[i].Clear();
            cards[i].gameObject.SetActive(false);
        }
    }

    private ArmyRosterCardView GetCard(int index, ArmyRosterCardView prefab)
    {
        while (cards.Count <= index)
            cards.Add(Instantiate(prefab, rosterContent));
        var card = cards[index];
        if (card == null) card = cards[index] = Instantiate(prefab, rosterContent);
        card.gameObject.SetActive(true);
        return card;
    }

    private void ClearCards()
    {
        foreach (var card in cards)
        {
            if (card == null) continue;
            card.Clear();
            card.gameObject.SetActive(false);
        }
    }

    private static bool ShiftHeld => Keyboard.current != null
        && (Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed);
    private void OnCombatCardClicked(CombatUnit unit)
    {
        // Clicking the only selected card again clears it, so the whole army moves once more.
        bool onlySelection = rosterSelection.IsSelected(unit)
            && rosterSelection.SelectedCombatUnits.Count + rosterSelection.SelectedWorkers.Count == 1;
        if (ShiftHeld) rosterSelection.Toggle(unit);
        else if (onlySelection) rosterSelection.Clear();
        else rosterSelection.SelectExclusive(unit);
        Inspect(unit); Refresh();
    }
    private void OnWorkerCardClicked(WorkerUnit unit) { if (ShiftHeld) rosterSelection.Toggle(unit); else rosterSelection.SelectExclusive(unit); Inspect(unit); Refresh(); }

    private void ToggleDefenseMode()
    {
        if (CampaignArmyService.IsInDefenseMode(selectedArmy)) CampaignArmyService.ExitDefenseMode(selectedArmy);
        else CampaignArmyService.EnterDefenseMode(selectedArmy);
        Refresh();
    }

    public void ToggleDefenseFromUnitInfo() => ToggleDefenseMode();

    private void BeginRename()
    {
        if (selectedArmy == null) return;
        if (UsesRoyalStyle) { isEditingName = true; RedrawRoyal(); return; }
        if (renameInput == null) return;
        nameBeforeEdit = string.IsNullOrWhiteSpace(selectedArmy.MilitaryFormationName)
            ? selectedArmy.MilitaryFormationType.ToString() : selectedArmy.MilitaryFormationName;
        renameInput.characterLimit = 32;
        renameInput.SetTextWithoutNotify(nameBeforeEdit);
        SetRenameMode(true);
        renameInput.Select(); renameInput.ActivateInputField();
    }

    private void ToggleRename()
    {
        if (isEditingName) CommitRename();
        else BeginRename();
    }

    private void CommitRename()
    {
        if (selectedArmy == null || renameInput == null) return;
        CampaignArmyService.RenameArmy(selectedArmy, renameInput.text);
        SetRenameMode(false); Refresh();
    }

    private void CancelRename()
    {
        if (renameInput != null) renameInput.SetTextWithoutNotify(nameBeforeEdit);
        SetRenameMode(false); Refresh();
    }

    public bool TryCancelRename()
    {
        if (!isEditingName) return false;
        CancelRename();
        return true;
    }

    private void SetRenameMode(bool editing)
    {
        isEditingName = editing;
        bool sharedNameObject = renameInput != null && armyNameText != null
            && renameInput.gameObject == armyNameText.gameObject;
        if (sharedNameObject)
        {
            renameInput.enabled = editing;
            armyNameText.enabled = true;
        }
        else if (renameInput != null) renameInput.gameObject.SetActive(editing);
        if (renameConfirmButton != null) renameConfirmButton.gameObject.SetActive(editing);
        if (armyNameText != null && !sharedNameObject) armyNameText.gameObject.SetActive(!editing);
        if (renamePenButton != null)
        {
            renamePenButton.gameObject.SetActive(!editing || renameConfirmButton == null);
            var label = renamePenButton.GetComponentInChildren<TMP_Text>();
            if (label != null) label.text = editing ? "Save" : "Edit";
        }
    }

    public void OpenArmyBuildMenu()
    {
        if (buildDropdown != null && buildDropdown.IsExpanded) return;
        var army = CampaignArmyService.GetRepresentative(selectedArmy);
        if (!CanArmyBuild(army))
        {
            NotifyBuild("The army must be stationary on the surface to build.");
            return;
        }
        var manager = ImprovementManager.Instance;
        if (manager == null)
        {
            NotifyBuild("The construction system is unavailable.");
            return;
        }

        if (UsesRoyalStyle) { choosingBuild = !choosingBuild; RedrawRoyal(); return; }

        var options = GetBuildOptions(army, manager);
        if (options.Count == 0)
        {
            NotifyBuild("No construction options are available here. Check research, resources, and unit movement or work points.");
            return;
        }

        if (buildDropdown == null)
        {
            if (buildDropdownTemplate == null || buildButton == null)
            {
                Debug.LogWarning("[CampaignArmyPanel] The build button or build dropdown template is missing.", this);
                NotifyBuild("The army build menu is unavailable.");
                return;
            }
            buildDropdown = Instantiate(buildDropdownTemplate, buildButton.transform, false);
            buildDropdown.name = "Army Build Options";
            var rect = (RectTransform)buildDropdown.transform;
            rect.anchorMin = rect.anchorMax = Vector2.up;
            rect.pivot = new Vector2(1f, 0f);
            rect.anchoredPosition = new Vector2(((RectTransform)buildButton.transform).rect.width, 2f);
        }
        var labels = new List<string> { "Choose construction" };
        foreach (var option in options)
            labels.Add(option.Key.improvementName);
        buildDropdown.onValueChanged.RemoveAllListeners();
        buildDropdown.ClearOptions();
        buildDropdown.AddOptions(labels);
        buildDropdown.SetValueWithoutNotify(0);
        buildDropdown.onValueChanged.AddListener(index =>
        {
            if (index > 0 && index <= options.Count)
                SelectBuild(army, options[index - 1].Key);
        });
        buildDropdown.gameObject.SetActive(true);
        buildDropdown.Show();
    }

    internal bool CloseBuildMenu()
    {
        if (choosingBuild) { choosingBuild = false; RedrawRoyal(); return true; }
        if (buildDropdown == null || !buildDropdown.gameObject.activeSelf) return false;
        buildDropdown.onValueChanged.RemoveAllListeners();
        buildDropdown.gameObject.SetActive(false);
        return true;
    }

    private static bool CanArmyBuild(CombatUnit army) =>
        army != null && army.owner != null && army.owner.isPlayerControlled && army.currentLayer == TileLayer.Surface &&
        army.currentTileIndex >= 0 && !army.isMoving && !army.isStored && !army.IsTransported && !army.IsBandGarrisoned;

    private static bool HasTrapBuilder(IReadOnlyList<CombatUnit> members)
    {
        foreach (var member in members)
            if (member != null && member.data?.buildableTraps?.Length > 0) return true;
        return false;
    }

    private static List<KeyValuePair<ImprovementData, BaseUnit>> GetBuildOptions(CombatUnit army, ImprovementManager improvements)
    {
        var builders = new Dictionary<ImprovementData, BaseUnit>();
        foreach (var member in CampaignArmyService.GetMembers(army))
        {
            if (member == null || member.data?.buildableTraps == null || member.currentLayer != TileLayer.Surface ||
                member.planetIndex != army.planetIndex || member.currentTileIndex != army.currentTileIndex) continue;
            foreach (var trap in member.data.buildableTraps)
                if (trap != null && !builders.ContainsKey(trap) && improvements.CanPlaceTrap(member, trap, out _))
                    builders.Add(trap, member);
        }

        var workers = CampaignArmyService.GetArmyWorkers(army);
        WorkerUnit builder = null;
        foreach (var worker in workers)
        {
            if (worker == null || worker.IsTrapped || worker.currentWorkPoints <= 0 ||
                worker.isStored || worker.IsBandGarrisoned) continue;
            builder = worker;
            break;
        }
        if (builder != null)
        {
            var tiles = TileSystem.GetForPlanet(army.planetIndex) ?? TileSystem.Instance;
            var neighbors = tiles?.GetNeighbors(army.currentTileIndex) ?? Array.Empty<int>();
            foreach (var improvement in army.owner.GetAvailableImprovementsForWorker(builder.data))
            {
                if (improvement.isTrap || improvement.isOrbitalImprovement || builders.ContainsKey(improvement)) continue;
                bool canBuild = improvements.CanStartOrContinueBuild(improvement, army.currentTileIndex, army.owner, army.planetIndex);
                for (int i = 0; !canBuild && i < neighbors.Length; i++)
                    canBuild = HexEdgeTraversal.CanCross(tiles, army.currentTileIndex, neighbors[i], builder) && improvements.CanStartOrContinueBuild(improvement, neighbors[i], army.owner, army.planetIndex);
                if (canBuild) builders.Add(improvement, builder);
            }
        }
        var result = new List<KeyValuePair<ImprovementData, BaseUnit>>(builders);
        result.Sort((a, b) => StringComparer.CurrentCulture.Compare(a.Key.improvementName, b.Key.improvementName));
        return result;
    }

    private void SelectBuild(CombatUnit army, ImprovementData improvement)
    {
        var current = CampaignArmyService.GetRepresentative(selectedArmy);
        var manager = ImprovementManager.Instance;
        if (current != army || !CanArmyBuild(current) || manager == null)
        {
            NotifyBuild("The selected army can no longer build.");
            return;
        }

        var choice = GetBuildOptions(current, manager).Find(option => option.Key == improvement);
        if (choice.Value is CombatUnit hunter)
        {
            if (!manager.TryPlaceTrap(hunter, improvement, out string reason))
                NotifyBuild(reason);
            else
                Refresh();
        }
        else if (choice.Value is WorkerUnit worker)
        {
            PlacementPreview.EnsureInstance().EnterImprovementMode(worker, improvement, onConfirm: Refresh);
        }
        else NotifyBuild("That construction option is no longer available.");
    }

    private void NotifyBuild(string message)
    {
        if (UIManager.Instance != null) UIManager.Instance.ShowNotification(message);
        else Debug.LogWarning($"[CampaignArmyPanel] {message}", this);
    }
}
