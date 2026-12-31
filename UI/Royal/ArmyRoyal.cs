using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>The army in navy and gold. What the buttons do is still decided by the panel itself.</summary>
public sealed partial class CampaignArmyPanel
{
    [Header("Look")]
    [Tooltip("Off: the authored Army HUD.")]
    [SerializeField] private bool royalStyle = true;

    private RoyalScreen royalScreen;
    private UnitInfoPanel details;
    private bool royalDirty, choosingBuild, royalTyping;
    private string royalSeen;

    internal bool UsesRoyalStyle => royalStyle && rootPanel != null;

    /// <summary>Something the panel shows has changed; it is drawn once at the end of the frame.</summary>
    internal void RedrawRoyal() => royalDirty = true;

    private void ShowRoyal()
    {
        rootPanel.SetActive(false);
        if (royalScreen == null)
        {
            royalScreen = new RoyalScreen("Royal Army", rootPanel.transform.parent, RoyalArmyPage.Width, RoyalArmyPage.Height, 0f);
            LeftDock.Add(royalScreen.ToCorner(LeftDock.Edge, LeftDock.Edge), false);
        }
        royalScreen.Visible = true;
        RedrawRoyal();
    }

    private void HideRoyal()
    {
        choosingBuild = false;
        if (royalScreen != null) royalScreen.Visible = false;
    }

    private void LateUpdate()
    {
        if (royalScreen == null || !royalScreen.Visible) return;
        // A soldier can be hurt, healed or moved without anyone telling this panel.
        if (!royalDirty && Time.frameCount % 12 == 0 && Fingerprint() != royalSeen) royalDirty = true;
        if (!royalDirty) return;
        if (isEditingName && royalTyping && selectedArmy != null) return; // a new sheet would take the text field away while somebody types
        royalDirty = false;
        royalTyping = isEditingName;
        if (selectedArmy == null || CampaignArmyService.GetRepresentative(selectedArmy) == null) { HideRoyal(); return; }
        royalSeen = Fingerprint();
        RoyalArmyPage.Draw(royalScreen, RoyalModel());
        UIManager.Instance?.WireUIInteractions(royalScreen.Host.gameObject);
    }

    private string Fingerprint()
    {
        if (selectedArmy == null) return string.Empty;
        var words = new System.Text.StringBuilder(selectedArmy.MilitaryFormationName);
        words.Append(GetCommanderLabel(selectedArmy)).Append(CampaignArmyService.IsInDefenseMode(selectedArmy)).Append(selectedArmy.isMoving);
        foreach (CombatUnit unit in CampaignArmyService.GetMembers(selectedArmy)) if (unit != null) words.Append('|').Append(unit.currentHealth).Append('/').Append(unit.MaxHealth).Append(' ').Append(unit.currentMovePoints).Append(' ').Append(unit.experience).Append(' ').Append(unit.CurrentMeleeAttack).Append(unit.IsGoldMaintenanceSatisfied);
        foreach (WorkerUnit unit in CampaignArmyService.GetArmyWorkers(selectedArmy)) if (unit != null) words.Append('|').Append(unit.currentHealth).Append(' ').Append(unit.currentMovePoints).Append(' ').Append(unit.currentWorkPoints);
        return words.ToString();
    }

    private RoyalArmyModel RoyalModel()
    {
        List<CombatUnit> combat = CampaignArmyService.GetMembers(selectedArmy).Where(u => u != null).ToList();
        List<WorkerUnit> workers = CampaignArmyService.GetArmyWorkers(selectedArmy).Where(u => u != null).ToList();
        bool ours = selectedArmy.owner != null && selectedArmy.owner.isPlayerControlled, defends = CampaignArmyService.IsInDefenseMode(selectedArmy);
        string type = selectedArmy.MilitaryFormationType.ToString();
        int capacity = selectedArmy.owner != null ? selectedArmy.owner.GetMaxArmySize() : combat.Count;
        string general = GetCommanderLabel(selectedArmy);
        var model = new RoyalArmyModel
        {
            name = !string.IsNullOrWhiteSpace(selectedArmy.MilitaryFormationName) ? selectedArmy.MilitaryFormationName : selectedArmy.owner == null ? selectedArmy.UnitName : type,
            kind = selectedArmy.owner == null ? "Wild" : $"{type}  ·  {combat.Count} of {capacity} units" + (defends ? "  ·  defending" : string.Empty),
            defending = defends, renaming = isEditingName, hasGeneral = general != "No general",
            general = general.Contains(": ") ? general.Substring(general.IndexOf(": ") + 2) : general,
            openGeneral = ours ? OpenCommanderManagement : (System.Action)null, startRename = ours ? BeginRename : (System.Action)null,
            rename = words => { if (isEditingName) CommitRoyalName(words); }, renameOpened = field => { field.characterLimit = 32; field.Select(); field.ActivateInputField(); }
        };
        model.generalPicture = GeneralPicture();

        List<BaseUnit> all = combat.Cast<BaseUnit>().Concat(workers).ToList();
        if (all.Count > 0)
        {
            model.chips.Add(new RoyalFact("moves left", $"{all.Min(u => u.currentMovePoints)} / {all.Min(u => u.GetTurnMovementBudget())}", all.Min(u => u.currentMovePoints) > 0 ? RoyalTone.Plain : RoyalTone.Muted));
            // The same numbers a battle counts with.
            int unpaid = combat.Count(u => !u.IsGoldMaintenanceSatisfied);
            RoyalTone tone = unpaid > 0 ? RoyalTone.Bad : RoyalTone.Plain;
            string why = unpaid == 0 ? null : (combat.Count == 1 ? "This unit was" : $"{unpaid} of {combat.Count} units were") + " not paid this turn and " + (unpaid == 1 ? "fights" : "fight") + " at half strength.\nThey need " +
                $"{combat.Where(u => !u.IsGoldMaintenanceSatisfied && u.data != null).Sum(u => u.data.goldMaintenancePerTurn)} gold in the treasury when the turn begins.";
            model.chips.Add(new RoyalFact(unpaid > 0 ? "unpaid" : "attack", combat.Sum(u => Mathf.Max(u.CurrentMeleeAttack, u.CurrentRangedAttack)).ToString(), tone, why ?? string.Join("\n", combat.Select(u => ExplainAttack(u, u.CurrentRangedAttack > u.CurrentMeleeAttack, combat.Count > 1)))));
            model.chips.Add(new RoyalFact("defense", combat.Sum(u => u.CurrentDefense).ToString(), tone, why));
            model.chipIcons.AddRange(new[] { RoyalUi.Art("Boot"), RoyalUi.Art("Swords"), RoyalUi.Art("Shield") });
        }
        foreach (BaseUnit unit in all)
        {
            BaseUnit captured = unit;
            var soldier = unit as CombatUnit;
            var worker = unit as WorkerUnit;
            var more = InlineIcon.Effects(unit);
            more.AddRange(InlineIcon.Abilities(unit, false));
            model.units.Add(new RoyalArmyUnit
            {
                icon = Icon(unit), name = unit.UnitName, health = unit.currentHealth / (float)Mathf.Max(1, unit.MaxHealth), healthWords = $"{unit.currentHealth} / {unit.MaxHealth}",
                moves = unit.currentMovePoints, mostMoves = unit.GetTurnMovementBudget(), support = worker != null,
                selected = soldier != null ? rosterSelection.IsSelected(soldier) : rosterSelection.IsSelected(worker),
                click = () => { if (captured is CombatUnit c) OnCombatCardClicked(c); else if (captured is WorkerUnit w) OnWorkerCardClicked(w); },
                tip = $"Moves: {unit.currentMovePoints} of {unit.GetTurnMovementBudget()}\n" + (more.Count > 0 ? string.Join("\n", more) + "\n" : string.Empty) + (all.Count > 1 ? "Click to pick this unit. Hold Shift to pick several; they then move without the rest." : "Click for details.")
            });
        }

        model.actions.Add(new RoyalAction(defends ? "Stop Defending" : "Defend", ToggleDefenseMode, defends ? RoyalStyle.Green : RoyalStyle.Navy, ours && combat.Count > 0,
            "The army digs in and holds its ground until it is told to move.", RoyalUi.Art("Shield")));
        if (ours && selectedArmy.currentLayer == TileLayer.Surface && (workers.Count > 0 || HasTrapBuilder(combat)))
            model.actions.Add(new RoyalAction("Build", OpenArmyBuildMenu, RoyalStyle.Navy, true, null, RoyalUi.Art("City")));
        if (rosterSelection.HasSelection) model.actions.Add(new RoyalAction(all.Count > 1 ? "Whole Army" : "Close Details", ClearRosterSelection, RoyalStyle.Navy, true, "Nobody is picked any more; everyone moves together.", RoyalUi.Art("Soldiers")));

        if (choosingBuild) model.builds = RoyalBuilds(out model.closeBuilds);
        else
        {
            if (details == null) details = GetComponentInParent<UnitInfoPanel>(true) ?? FindAnyObjectByType<UnitInfoPanel>(FindObjectsInactive.Include);
            model.member = details != null ? details.RoyalMember() : null;
        }
        return model;
    }

    /// <summary>Where an attack number comes from: "Attack 9: 8 own, +0.5 from weapons, +10% in all".</summary>
    internal static string ExplainAttack(CombatUnit unit, bool ranged, bool named = false)
    {
        UnitAttackBreakdown b = unit.GetAttackBreakdown(ranged);
        int total = ranged ? unit.CurrentRangedAttack : unit.CurrentMeleeAttack;
        float paid = unit.IsGoldMaintenanceSatisfied ? 1f : 0.5f, factor = b.Multiplier / paid;
        float weapon = b.Multiplier > 0.001f ? total / b.Multiplier - b.BaseAttack - b.FlatModifiers : 0f;
        string words = $"{(named ? unit.UnitName : ranged ? "Ranged attack" : "Attack")} {total}: {b.BaseAttack:0.#} own";
        EquipmentData held = ranged ? unit.equippedProjectileWeapon : unit.equippedWeapon;
        if (weapon > 0.25f && held != null) words += $", +{(ranged ? held.attackBonus + held.rangedAttackBonus : held.attackBonus + held.meleeAttackBonus):0.#} from {held.equipmentName}";
        if (Mathf.Abs(b.FlatModifiers) > 0.05f) words += $", {b.FlatModifiers:+0.#;-0.#} from skills and learning";
        if (Mathf.Abs(factor - 1f) > 0.005f) words += $", {factor - 1f:+0%;-0%} from knowledge, tiredness and supplies";
        if (paid < 1f) words += ", halved because this unit was not paid";
        return words;
    }

    internal static Sprite Icon(BaseUnit unit) => unit is CombatUnit soldier && soldier.data != null ? soldier.data.GetIcon(soldier.owner)
        : unit is WorkerUnit worker && worker.data != null ? worker.data.GetIcon(worker.owner) : null;

    private Sprite GeneralPicture()
    {
        MilitaryCommanderAssignment assignment = MilitaryCommanderAssignmentService.Instance != null ? MilitaryCommanderAssignmentService.Instance.GetAssignment(selectedArmy.MilitaryFormationId) : null;
        if (assignment == null || assignment.CharacterKind != CommanderCharacterKind.Governor) return null;
        Governor governor = selectedArmy.owner?.governors?.Find(g => g != null && g.Id == assignment.CharacterId);
        return governor != null ? GovernorPortraitService.GetSprite(governor.PortraitId) : null;
    }

    private void CommitRoyalName(string words)
    {
        if (selectedArmy != null && !string.IsNullOrWhiteSpace(words)) CampaignArmyService.RenameArmy(selectedArmy, words.Length > 32 ? words.Substring(0, 32) : words);
        isEditingName = false;
        Refresh();
    }

    // Only the choices are drawn here; whether and by whom something can be built is decided in GetBuildOptions.
    private RoyalList RoyalBuilds(out System.Action close)
    {
        close = () => { choosingBuild = false; RedrawRoyal(); };
        var list = new RoyalList { emptyTitle = "Nothing to build here", emptyWords = "Check research, resources and whether anyone has moves or work left." };
        CombatUnit army = CampaignArmyService.GetRepresentative(selectedArmy);
        if (ImprovementManager.Instance == null || !CanArmyBuild(army)) return list;
        foreach (KeyValuePair<ImprovementData, BaseUnit> option in GetBuildOptions(army, ImprovementManager.Instance))
        {
            ImprovementData improvement = option.Key;
            list.items.Add(new RoyalItem
            {
                icon = improvement.GetIcon(army.owner) ?? RoyalUi.Art("City"), title = improvement.improvementName, detail = "Built by " + option.Value.UnitName, note = improvement.isTrap ? "Set" : "Place", noteTone = RoyalTone.Gold,
                click = () => { choosingBuild = false; SelectBuild(army, improvement); RedrawRoyal(); }
            });
        }
        return list;
    }
}

public partial class UnitInfoPanel
{
    // The authored panel goes on working out what a unit can do; while an army is open only its looks are put aside.
    private CanvasGroup looks;

    private void PutLooksAside(bool aside)
    {
        if (unitInfoPanel == null) return;
        if (looks == null && !unitInfoPanel.TryGetComponent(out looks)) looks = unitInfoPanel.AddComponent<CanvasGroup>();
        looks.alpha = aside ? 0f : 1f;
        looks.blocksRaycasts = looks.interactable = !aside;
    }

    private bool DrawnByArmyPanel => isRosterMemberInspection && campaignArmyPanel != null && campaignArmyPanel.UsesRoyalStyle &&
        (currentCombatUnit == null || !SpaceMissionTargetingMode.IsMissionPlatform(currentCombatUnit));

    /// <summary>The picked soldier for the army panel, or null when nobody is picked.</summary>
    internal RoyalArmyMember RoyalMember()
    {
        BaseUnit unit = currentCombatUnit != null ? (BaseUnit)currentCombatUnit : currentWorkerUnit;
        if (unit == null || !IsVisible || !DrawnByArmyPanel) return null;
        var soldier = unit as CombatUnit;
        var worker = unit as WorkerUnit;
        var member = new RoyalArmyMember
        {
            icon = CampaignArmyPanel.Icon(unit), name = unit.UnitName, kind = (unitTypeText != null ? unitTypeText.text : string.Empty).Replace("  |  ", "  ·  "),
            description = (soldier != null ? soldier.data?.description : worker.data?.description) ?? string.Empty,
            health = unit.currentHealth / (float)Mathf.Max(1, unit.MaxHealth), healthWords = $"{unit.currentHealth} / {unit.MaxHealth}"
        };
        int level = soldier != null ? soldier.level : worker.level, experience = soldier != null ? soldier.experience : worker.experience, needed = 0;
        if (soldier != null) { int[] table = soldier.data?.xpToNextLevel; if (table != null && level >= 1 && level <= table.Length) needed = table[level - 1]; }
        else needed = worker.ExperienceToNextLevel == int.MaxValue ? 0 : worker.ExperienceToNextLevel;
        member.level = needed > 0 ? Mathf.Clamp01(experience / (float)needed) : 1f;
        member.levelWords = needed > 0 ? $"Level {level}  ·  {experience} / {needed}" : $"Level {level}";

        void Stat(string icon, string label, string value, string tip = null) { member.stats.Add(new RoyalFact(label, value, tip != null && soldier != null && !soldier.IsGoldMaintenanceSatisfied ? RoyalTone.Bad : RoyalTone.Plain, tip)); member.statIcons.Add(RoyalUi.Art(icon)); }
        if (soldier != null)
        {
            Stat("Sword", "Melee", soldier.CurrentMeleeAttack.ToString(), CampaignArmyPanel.ExplainAttack(soldier, false));
            Stat("Bow", "Ranged", soldier.CurrentRangedAttack.ToString(), CampaignArmyPanel.ExplainAttack(soldier, true));
            Stat("Shield", "Defense", soldier.CurrentDefense.ToString(), soldier.IsGoldMaintenanceSatisfied ? "Taken off every hit the unit receives." : "Halved because this unit was not paid.");
            Stat("World", "Range", soldier.CurrentRange.ToString("0.#"));
            Stat("Boot", "Moves", $"{unit.currentMovePoints} / {unit.GetTurnMovementBudget()}");
            Stat("Swords", "Attacks left", $"{soldier.CurrentAttackPoints} / {soldier.MaxAttackPoints}");
        }
        else
        {
            Stat("City", "Work left", $"{worker.currentWorkPoints} / {worker.MaxWorkPoints}");
            Stat("Boot", "Moves", $"{unit.currentMovePoints} / {unit.GetTurnMovementBudget()}");
            Stat("Shield", "Defense", worker.CurrentDefense.ToString());
        }

        // Whatever the authored panel offers this unit at the moment becomes a button here.
        foreach (Button button in new[] { equipmentButton, settleCityButton, forageButton, fortifyButton, captureButton, upgradeButton, missileButton, enterOrbitButton, exitOrbitButton, buildHerdButton, unstackButton })
        {
            if (button == null || !button.gameObject.activeSelf) continue;
            // Defending concerns the whole army and has its button below.
            if (button == fortifyButton && soldier != null) continue;
            var label = button.GetComponentInChildren<TMP_Text>(true);
            Button captured = button;
            member.actions.Add(new RoyalAction(label != null && !string.IsNullOrWhiteSpace(label.text) ? label.text : button.name, () => { captured.onClick.Invoke(); campaignArmyPanel.RedrawRoyal(); }, RoyalStyle.Navy, button.interactable));
        }
        return member;
    }
}
