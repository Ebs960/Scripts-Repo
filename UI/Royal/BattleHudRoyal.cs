using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// The battle screen in navy and gold. The authored controls go on deciding what is possible and what a click does; they are
/// only put out of sight, and <see cref="RoyalBattleHudPage"/> draws what they say.
/// </summary>
public sealed partial class BattleHUD
{
    [Header("Look")]
    [Tooltip("Off: the authored battle HUD.")]
    [SerializeField] private bool royalStyle = true;

    private static readonly Color AttackerColor = new Color(0.25f, 0.55f, 1f), DefenderColor = new Color(1f, 0.30f, 0.20f);
    private RoyalScreen royalScreen;
    private readonly List<System.Action> attackKeys = new List<System.Action>();

    private void PrepareRoyal()
    {
        var root = (RectTransform)transform;
        var kept = new List<Transform> { tooltip.transform, combatPreview.transform, notifications.transform };
        foreach (Transform part in root)
        {
            if (kept.Contains(part)) continue;
            if (!part.TryGetComponent(out CanvasGroup looks)) looks = part.gameObject.AddComponent<CanvasGroup>();
            looks.alpha = 0f;
            looks.blocksRaycasts = false;
        }
        royalScreen = new RoyalScreen("Royal Battle", root, RoyalBattleHudPage.Width, RoyalBattleHudPage.Height, 0f);
        royalScreen.Host.SetAsFirstSibling(); // notes and explanations lie above it
        foreach (Transform part in kept) Dress(part);
    }

    // The notes that follow the mouse keep their places and get the same colors and letters.
    private static void Dress(Transform note)
    {
        bool ground = false;
        foreach (Image image in note.GetComponentsInChildren<Image>(true))
        {
            if (ground) { image.enabled = false; continue; }
            ground = true;
            image.sprite = RoyalUi.Art("Card Dark");
            image.type = Image.Type.Sliced;
            image.color = Color.white;
        }
        foreach (LayoutGroup layout in note.GetComponentsInChildren<LayoutGroup>(true))
            layout.padding = new RectOffset(Mathf.Max(20, layout.padding.left), Mathf.Max(20, layout.padding.right), Mathf.Max(15, layout.padding.top), Mathf.Max(15, layout.padding.bottom));
        foreach (TextMeshProUGUI text in note.GetComponentsInChildren<TextMeshProUGUI>(true))
        {
            bool title = text.name == "Title";
            text.font = title ? RoyalUi.Title : RoyalUi.Body;
            text.color = title ? RoyalUi.Gold : RoyalUi.Parchment;
            text.fontSize = Mathf.Max(title ? 21f : 17f, text.fontSize);
        }
    }

    private void DrawRoyal(BattleSession session, BattleSide side, BattleUnitState unit, bool isReserve, bool deploying)
    {
        if (!royalStyle || tooltip == null || combatPreview == null || notifications == null) return;
        if (royalScreen == null) PrepareRoyal();
        RoyalBattleHudPage.Draw(royalScreen, RoyalModel(session, side, unit, isReserve, deploying));
        // Explanations use the battle's own note, which is not hidden together with the campaign map.
        foreach (SimpleTooltipTarget target in royalScreen.Host.GetComponentsInChildren<SimpleTooltipTarget>(true))
        {
            var tip = target.gameObject.AddComponent<BattleHoverTip>();
            tip.Initialize(tooltip);
            tip.SetText(string.IsNullOrEmpty(target.Title) ? target.Description : target.Title + ": " + target.Description);
            target.enabled = false;
        }
        UIManager.Instance?.WireUIInteractions(royalScreen.Host.gameObject);
    }

    private RoyalBattleHudModel RoyalModel(BattleSession session, BattleSide side, BattleUnitState unit, bool isReserve, bool deploying)
    {
        bool ours = IsHuman(session.ActiveSide);
        var m = new RoyalBattleHudModel
        {
            left = Banner(session, BattleSide.Attacker), right = Banner(session, BattleSide.Defender), ours = ours, deploying = deploying,
            round = $"ROUND {session.CurrentRound} OF {session.MaximumRounds}", turn = deploying ? "Deployment" : ours ? "Your Turn" : "Enemy Turn",
            goal = session.Objective.Type == BattleObjectiveType.Elimination ? $"Beat the enemy. The defender wins if he holds out until round {session.MaximumRounds}."
                : objectiveIndicator.activeSelf ? objectiveText.text : null
        };
        bool layers = false;
        foreach (BattleUnitState other in session.Units) layers |= other != null && other.Domain != BattleDomain.Land;
        if (layers) m.view.Add(Mirror(layerButton, layerLabel.text));
        m.view.Add(Mirror(zoomInButton, "+"));
        m.view.Add(Mirror(zoomOutButton, "-"));

        Describe(m, unit, isReserve);
        if (activeRoster.Count > 1) { m.previous = () => CycleUnit(-1); m.next = () => CycleUnit(1); }

        attackKeys.Clear();
        if (deploying)
        {
            m.tabs.Add(new RoyalItem { title = deployedTabLabel.text, selected = !showReserves, click = () => SetReservesTab(false), tip = "Units that stand on the field" });
            m.tabs.Add(new RoyalItem { title = reservesTabLabel.text, selected = showReserves, click = reserveUnits.Count > 0 ? () => SetReservesTab(true) : (System.Action)null, tip = reserveUnits.Count > 0 ? "Units that wait behind the lines" : "No units in reserve" });
            m.orders.Add(Mirror(resetButton, "Reset"));
            m.orders.Add(Mirror(swapReserveButton, "Swap with Reserve"));
            bool warns = validationMessage.color == WarningColor;
            m.hint = warns ? validationMessage.text : "Click a unit, then right-click a lit tile to put it there.";
            m.hintTone = warns ? RoyalTone.Bad : RoyalTone.Good;
            int limit = manager.DeploymentUnitLimit;
            m.count = limit > 0 ? $"{deployedUnits.Count} of {limit} places taken" : $"{deployedUnits.Count} units on the field";
            m.end = Mirror(confirmDeploymentButton, "Begin Battle", RoyalStyle.Gold);
        }
        else
        {
            var own = manager.GetBattleUnit(input.SelectedUnitId);
            string weapon = AddAttacks(m, own);
            BattleInteractionMode mode = input.Mode;
            m.orders.Add(Mirror(moveButton, "Move", mode == BattleInteractionMode.Movement ? RoyalStyle.Green : RoyalStyle.Navy));
            m.orders.Add(Mirror(defendButton, "Defend", own != null && own.IsDefending ? RoyalStyle.Green : RoyalStyle.Navy));
            m.orders.Add(Mirror(waitButton, "Wait"));
            m.orders.Add(Mirror(retreatButton, "Retreat", mode == BattleInteractionMode.Retreat ? RoyalStyle.Green : RoyalStyle.Navy));
            if (moreActionsButton.gameObject.activeSelf) m.orders.Add(Mirror(moreActionsButton, "More", advancedOpen ? RoyalStyle.Green : RoyalStyle.Navy));
            if (advancedOpen)
                foreach (Button button in new[] { embarkButton, disembarkButton, launchButton, recoverButton, diveButton, shallowButton, activeScanButton, sprintButton })
                {
                    if (button == null || !button.gameObject.activeSelf) continue;
                    var label = button.GetComponentInChildren<TextMeshProUGUI>(true);
                    m.more.Add(Mirror(button, label != null ? label.text : button.name));
                }
            m.hint = contextHint.text;
            if (weapon != null) m.hint = $"Right-click an enemy to use {weapon}. Click it again to let the unit decide.";
            else if (m.attacks.Count > 1 && m.attacks[0].open && mode != BattleInteractionMode.Retreat) m.hint = "Right-click an enemy to attack. The stronger weapon is used unless you pick one above.";
            if (!string.IsNullOrEmpty(transientMessage)) { m.hint = transientMessage; m.hintTone = RoyalTone.Bad; }
            int ready = 0;
            foreach (BattleUnitState other in deployedUnits) if (IsReady(other)) ready++;
            m.count = !ours ? "The enemy is moving" : ready == 0 ? "All units have acted" : $"{ready} of {deployedUnits.Count} {(deployedUnits.Count == 1 ? "unit" : "units")} can still act";
            m.end = Mirror(endSideButton, "End Turn", RoyalStyle.Gold);
        }

        int chosen = deploying && showReserves ? selectedReserveId : input.SelectedUnitId;
        foreach (BattleUnitState other in activeRoster)
        {
            int id = other.UnitId, most = Mathf.Max(1, other.Snapshot != null ? other.Snapshot.MaximumHealth : 1);
            m.roster.Add(new RoyalBattleCard
            {
                icon = BattleUIUtil.UnitIcon(other), name = BattleUIUtil.UnitName(other), health = other.CurrentHealth / (float)most, selected = id == chosen, ready = deploying || IsReady(other),
                tip = $"{other.CurrentHealth} of {most} health", click = () => SelectRosterUnit(id)
            });
        }
        return m;
    }

    private RoyalBattleBanner Banner(BattleSession session, BattleSide side)
    {
        EngagementPreview preview = manager.PendingPreview;
        SideCounts count = Count(session, side);
        float health = 0f, most = 0f;
        foreach (BattleUnitState unit in session.Units)
        {
            if (unit == null || unit.Side != side) continue;
            most += Mathf.Max(1, unit.Snapshot != null ? unit.Snapshot.MaximumHealth : 1);
            if (!unit.IsDead && !unit.HasRetreated) health += unit.CurrentHealth;
        }
        int all = count.Remaining + count.Lost + count.Retreated;
        string tip = $"{count.OnField} on the field";
        if (count.Reserve > 0) tip += $"\n{count.Reserve} in reserve";
        if (count.Embarked > 0) tip += $"\n{count.Embarked} on board";
        if (count.Retreated > 0) tip += $"\n{count.Retreated} retreated";
        if (count.Lost > 0) tip += $"\n{count.Lost} lost";
        Civilization owner = BattleUIUtil.SideOwner(preview, side);
        return new RoyalBattleBanner
        {
            name = BattleUIUtil.SideName(preview, side), emblem = BattleUIUtil.CivEmblem(owner) ?? RoyalUi.Art(owner == null ? "Herd" : "Star"), color = side == BattleSide.Attacker ? AttackerColor : DefenderColor,
            units = $"{count.Remaining} of {all} {(all == 1 ? "unit" : "units")}", strength = most > 0f ? health / most : 0f, active = session.ActiveSide == side, tip = tip
        };
    }

    private void Describe(RoyalBattleHudModel m, BattleUnitState unit, bool isReserve)
    {
        BattleUnitSnapshot s = unit?.Snapshot;
        if (s == null) return;
        int most = Mathf.Max(1, s.MaximumHealth);
        m.hasUnit = true;
        m.unitIcon = BattleUIUtil.UnitIcon(unit);
        m.unitName = BattleUIUtil.UnitName(unit);
        m.unitState = BuildStatus(unit, isReserve);
        m.health = unit.CurrentHealth / (float)most;
        m.healthWords = $"{unit.CurrentHealth} / {most}";
        void Stat(string icon, string label, string value, string tip) { m.statIcons.Add(RoyalUi.Art(icon)); m.stats.Add(new RoyalFact(label, value, RoyalTone.Plain, tip)); }
        bool shoots = HasWeapon(unit, true);
        if (HasWeapon(unit, false) || !shoots) Stat("Sword", "Melee attack", s.MeleeAttack.ToString(), "Used against enemies on the next tile.");
        if (shoots) Stat("Bow", "Ranged attack", s.RangedAttack.ToString(), "Used against enemies farther away.");
        Stat("Shield", "Defense", s.Defense.ToString(), "Taken off every hit the unit receives.");
        Stat("Boot", "Moves", $"{unit.CurrentMovePoints} / {s.TacticalMovePoints}", "Tiles the unit can still walk this round.");
        Stat("Swords", "Actions", $"{unit.CurrentActionPoints} / {s.TacticalActionPoints}", "Attacks or other orders left this round.");
    }

    // One card for every weapon. Returns the name of the one the player has picked, if he has.
    private string AddAttacks(RoyalBattleHudModel m, BattleUnitState unit)
    {
        BattleUnitSnapshot s = unit?.Snapshot;
        if (s == null) return null;
        string picked = null;
        bool open = defendButton.interactable, deciding = input.Mode == BattleInteractionMode.Attack;
        string why = open ? null : TipOf(defendButton);
        bool beast = s.UnitData != null && s.UnitData.unitType == CombatCategory.Animal;
        int number = 0;
        for (int i = 0; i < (s.Weapons?.Count ?? 0) && number < 4; i++)
        {
            TacticalWeaponProfile weapon = s.Weapons[i];
            if (weapon == null) continue;
            bool ranged = weapon.usesRangedAttack;
            string name = weapon.equipment != null ? weapon.equipment.equipmentName : beast ? "Teeth and Claws" : ranged ? "Shoot" : "Bare Hands";
            int least = Mathf.Max(1, weapon.minimumRange), far = Mathf.Max(least, ranged ? Mathf.Max(weapon.maximumRange, Mathf.FloorToInt(s.Range)) : weapon.maximumRange);
            string reach = far <= 1 ? "next tile only" : least > 1 ? $"{least} to {far} tiles" : $"up to {far} tiles";
            Add(i, false, name, $"{(ranged ? "Ranged" : "Melee")} {(ranged ? s.RangedAttack : s.MeleeAttack)}  ·  {reach}", weapon.equipment != null && weapon.equipment.icon != null ? weapon.equipment.icon : RoyalUi.Art(ranged ? "Bow" : "Sword"),
                ranged ? "Hits from a distance. The unit walks closer first when it has to." : "Hits an enemy on the next tile. The unit walks up to him first when it has to.");
        }
        if (s.SpecialAttackProfile != null)
            Add(0, true, string.IsNullOrEmpty(s.SpecialAttackProfile.attackName) ? "Special Attack" : s.SpecialAttackProfile.attackName, "Special attack", RoyalUi.Art("Star"),
                unit.SpecialAttackUsesRemaining >= 0 ? $"{unit.SpecialAttackUsesRemaining} left in this battle." : "This unit's own way to fight.");
        return picked;

        void Add(int index, bool special, string name, string kind, Sprite icon, string tip)
        {
            number++;
            bool chosen = deciding && input.UseSpecialAttack == special && (special || input.SelectedWeaponIndex == index);
            if (chosen) picked = name;
            System.Action click = chosen ? () => SetMode(BattleInteractionMode.Selection) : () => { input.SetAttackSelection(index, special); SetMode(BattleInteractionMode.Attack); };
            if (open) attackKeys.Add(click);
            m.attacks.Add(new RoyalAttackChoice { name = name, kind = kind, icon = icon, chosen = chosen, open = open, click = click, tip = open ? $"{tip}\nKey {number}" : why });
        }
    }

    private static string TipOf(Button button)
    {
        var tip = button != null ? button.GetComponent<BattleHoverTip>() : null;
        string words = tip != null ? tip.Text : null;
        int colon = words != null ? words.IndexOf(':') : -1;
        return colon > 0 ? words.Substring(colon + 1).Trim() : words;
    }

    private static RoyalAction Mirror(Button button, string label, RoyalStyle style = RoyalStyle.Navy) =>
        new RoyalAction(label, () => button.onClick.Invoke(), style, button.interactable, TipOf(button));

    private void Update()
    {
        if (!authored || royalScreen == null || input == null || !input.IsActive || input.IsCommandInputLocked || Keyboard.current == null) return;
        Keyboard keys = Keyboard.current;
        if (keys.enterKey.wasPressedThisFrame || keys.numpadEnterKey.wasPressedThisFrame)
        {
            BattleSession fight = manager != null ? manager.ActiveBattle : null;
            if (fight == null || !manager.IsHumanControlledSide(fight.ActiveSide)) return;
            if (fight.Phase == BattlePhase.Deployment) ConfirmDeployment(); else EndSide();
            return;
        }
        int pressed = keys.digit1Key.wasPressedThisFrame ? 0 : keys.digit2Key.wasPressedThisFrame ? 1 : keys.digit3Key.wasPressedThisFrame ? 2 : keys.digit4Key.wasPressedThisFrame ? 3 : -1;
        if (pressed >= 0 && pressed < attackKeys.Count) attackKeys[pressed]();
    }
}
