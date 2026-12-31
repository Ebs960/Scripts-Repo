using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

/// <summary>The screen before a battle in navy and gold: both armies unit by unit, how they compare, the ground they meet on, and how it will probably end.</summary>
public sealed partial class BattlePreviewUI
{
    /// <summary>Off: the authored confrontation panels.</summary>
    public static bool RoyalStyleOn = true;

    private RoyalScreen royalScreen;
    private BattleAutoResolveForecast royalForecast;

    private void ShowRoyal()
    {
        if (royalScreen == null)
        {
            var holder = new GameObject("Royal Battle Preview", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            holder.transform.SetParent(transform, false);
            holder.layer = LayerMask.NameToLayer("UI");
            var canvas = holder.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 500;
            canvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;
            var scaler = holder.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            royalScreen = new RoyalScreen("Window", holder.transform, RoyalBattlePage.Width, RoyalBattlePage.Height, 0.55f);
        }
        royalScreen.Visible = true;
        DrawRoyal();
    }

    private void HideRoyal() { if (royalScreen != null) royalScreen.Visible = false; }

    private void DrawRoyal()
    {
        if (preview == null || royalScreen == null || !royalScreen.Visible) return;
        RoyalBattlePage.Draw(royalScreen, RoyalModel());
        UIManager.Instance?.WireUIInteractions(royalScreen.Host.gameObject);
    }

    private RoyalBattleModel RoyalModel()
    {
        EngagementPreview p = preview;
        BattleAutoResolveForecast f = royalForecast;
        var model = new RoyalBattleModel
        {
            title = p.SiegeType == BattleSiegeType.None ? "Battle" : "Siege", place = BuildBattlefield(p).Replace("  -  ", "  ·  "),
            attacker = Side(p, BattleSide.Attacker, f), defender = Side(p, BattleSide.Defender, f)
        };
        model.chips = new[] { new RoyalFact("Rounds", manager.MaximumRounds.ToString()), new RoyalFact("Moves first", manager.FirstSide.ToString()) };
        if (f != null)
        {
            bool defending = model.defender.ours && !model.attacker.ours;
            float chance = defending ? 1f - f.AttackerWinProbability : f.AttackerWinProbability;
            model.foreseen = true; model.attackerWins = f.AttackerWinProbability;
            model.verdict = BattleAutoResolveEstimator.AdvantageLabel(chance);
            model.verdictTone = chance >= 0.6f ? RoyalTone.Good : chance >= 0.45f ? RoyalTone.Gold : RoyalTone.Bad;
            model.certainty = f.IsProvisional ? "First guess" : $"From {f.SimulationCount} trial battles";
        }

        float Sum(List<BattleUnitSnapshot> units, System.Func<BattleUnitSnapshot, float> of) => units.Sum(of);
        void Compare(string label, System.Func<BattleUnitSnapshot, float> of) => model.contests.Add(new RoyalContest(label, Sum(p.AttackerUnits, of), Sum(p.DefenderUnits, of), Sum(p.AttackerUnits, of).ToString("N0"), Sum(p.DefenderUnits, of).ToString("N0")));
        Compare("Soldiers", u => u.SoldierCount);
        Compare("Health", u => u.StartingHealth);
        Compare("Melee attack", u => u.MeleeAttack);
        Compare("Ranged attack", u => Shoots(u) ? u.RangedAttack : 0f);
        Compare("Defense", u => u.Defense);

        Ground(p, model.field);
        if (p.AllowsCancel) model.actions.Add(new RoyalAction("Back", Cancel));
        model.actions.Add(new RoyalAction("Retreat", Retreat, RoyalStyle.Red, p.AllowsRetreat, p.AllowsRetreat ? "Withdraw before the battle begins." : "There is no way to withdraw from here."));
        model.actions.Add(new RoyalAction("Auto-Resolve", AutoResolve, RoyalStyle.Navy, true, "Let your officers fight the battle."));
        model.actions.Add(new RoyalAction("Fight", BeginManual, RoyalStyle.Gold, p.AllowsManualBattle, p.AllowsManualBattle ? "Lead the battle yourself." : "This battle can only be resolved by your officers."));

        if (commanderChoices.Count > 0)
        {
            CommanderChoice c = commanderChoices[commanderChoiceIndex];
            bool several = commanderChoices.Count > 1;
            model.commanderChoice = c.Name; model.commanderRole = BattleUIUtil.Humanize(((CommandRole)commandRoleIndex).ToString());
            model.previousCommander = several ? PreviousCommander : (System.Action)null; model.nextCommander = several ? NextCommander : (System.Action)null;
            model.nextRole = NextRole; model.assignCommander = AssignSelectedCommander;
        }
        return model;
    }

    private static bool Shoots(BattleUnitSnapshot unit) => unit.RangedAttack > 0 && (unit.Range > 1.01f || unit.Weapons.Any(w => w != null && w.usesRangedAttack));

    private RoyalBattleSide Side(EngagementPreview p, BattleSide side, BattleAutoResolveForecast f)
    {
        List<BattleUnitSnapshot> units = side == BattleSide.Attacker ? p.AttackerUnits : p.DefenderUnits, others = side == BattleSide.Attacker ? p.DefenderUnits : p.AttackerUnits;
        Civilization owner = BattleUIUtil.SideOwner(p, side);
        int soldiers = Soldiers(units);
        var result = new RoyalBattleSide
        {
            role = side.ToString(), name = BattleUIUtil.SideName(p, side), ours = owner != null && owner.isPlayerControlled, color = MapUi.ColorOf(owner), soldiers = soldiers,
            emblem = BattleUIUtil.CivEmblem(owner) ?? RoyalUi.Art(owner == null ? "Herd" : "Star"), strength = $"{soldiers:N0} {(soldiers == 1 ? "soldier" : "soldiers")} in {units.Count} {(units.Count == 1 ? "unit" : "units")}"
        };
        if (owner == null) result.strength = $"{soldiers:N0} {(soldiers == 1 ? "animal" : "animals")}";

        string[] commander = CommanderSummary(units).Split('\n');
        bool led = commander[0].Length > 0;
        result.commander = led ? commander[0].Replace("<b>", string.Empty).Replace("</b>", string.Empty) : owner == null ? "Fights by instinct" : "No commander";
        result.commanderDetail = led && commander.Length > 1 ? commander[1].Replace(" / ", ", ") + (commander.Length > 2 && commander[2].Length > 0 ? ", " + commander[2] : string.Empty) : "No bonus to attack or defense";

        foreach (BattleUnitSnapshot u in units)
        {
            int most = Mathf.Max(1, u.MaximumHealth);
            bool shoots = Shoots(u);
            result.units.Add(new RoyalBattleUnit
            {
                icon = BattleUIUtil.UnitIcon(u) ?? RoyalUi.Art("Soldiers"), name = BattleUIUtil.UnitName(u), detail = (u.Level > 1 ? $"Level {u.Level}, " : string.Empty) + $"{u.SoldierCount} strong", health = u.StartingHealth / (float)most, healthWords = $"{u.StartingHealth} / {most}",
                attack = u.MeleeAttack > 0 ? u.MeleeAttack.ToString() : null, ranged = shoots ? $"{u.RangedAttack}  <size=75%>({u.Range:0.#})</size>" : null, defense = u.Defense.ToString(), moves = u.TacticalMovePoints.ToString(), tip = Explain(u, shoots)
            });
        }
        foreach (BattleReinforcementGroup group in p.Reinforcements)
            if (group != null && group.Side == side && group.IsEligible && group.Units.Count > 0)
                result.reinforcements.Add(new RoyalFact($"{Soldiers(group.Units):N0} soldiers in {group.Units.Count} {(group.Units.Count == 1 ? "unit" : "units")}", $"round {Mathf.Max(2, group.AvailableFromRound)}", RoyalTone.Gold));

        if (f != null) result.losses = side == BattleSide.Attacker ? f.EstimatedAttackerSoldierLosses : f.EstimatedDefenderSoldierLosses;
        foreach (BattleReinforcementGroup group in p.Reinforcements) if (group != null && group.Side == side) result.soldiers += Soldiers(group.Units);
        Advantages(p, side, units, others, result.advantages);
        return result;
    }

    private void Advantages(EngagementPreview p, BattleSide side, List<BattleUnitSnapshot> own, List<BattleUnitSnapshot> others, List<string> list)
    {
        float Of(List<BattleUnitSnapshot> units, System.Func<BattleUnitSnapshot, float> of) => units.Sum(of);
        float Health(List<BattleUnitSnapshot> units) => Of(units, u => u.StartingHealth) / Mathf.Max(1f, Of(units, u => u.MaximumHealth));
        float Average(List<BattleUnitSnapshot> units, System.Func<BattleUnitSnapshot, float> of) => units.Count == 0 ? 0f : units.Average(of);
        if (side == BattleSide.Defender && p.Fortifications.Count > 0) list.Add($"Holds {(p.FortificationProfile != null ? p.FortificationProfile.displayName.ToLowerInvariant() : "a fortified position")}");
        if (Soldiers(own) > Soldiers(others) * 1.1f) list.Add($"{Soldiers(own) - Soldiers(others):N0} more soldiers");
        if (Average(own, u => Mathf.Max(u.MeleeAttack, Shoots(u) ? u.RangedAttack : 0)) > Average(others, u => Mathf.Max(u.MeleeAttack, Shoots(u) ? u.RangedAttack : 0)) * 1.15f) list.Add("Hits harder");
        if (Average(own, u => u.Defense) > Average(others, u => u.Defense) * 1.15f) list.Add("Better protected");
        if (own.Any(Shoots) && !others.Any(Shoots)) list.Add("Can strike from a distance");
        if (Average(own, u => u.TacticalMovePoints) > Average(others, u => u.TacticalMovePoints) + 0.75f) list.Add("Faster on the field");
        if (Health(own) > Health(others) + 0.1f) list.Add("Fresher troops");
        if (p.Map != null)
        {
            float Height(BattleSide s) { float sum = 0f; int n = 0; foreach (BattleCell c in p.Map.Cells) if (c != null && c.DeploymentOwner == s) { sum += c.ElevationLevel; n++; } return n > 0 ? sum / n : 0f; }
            if (Height(side) > Height(BattleUIUtil.Opposite(side)) + 0.4f) list.Add("Starts on higher ground");
        }
        var service = MilitaryCommanderAssignmentService.Instance;
        if (service != null)
        {
            float best = 1f, theirs = 1f;
            foreach (BattleUnitSnapshot u in own) best = Mathf.Max(best, service.GetAttackMultiplierReadOnly(u.FormationId, u.Domain) * service.GetDefenseMultiplierReadOnly(u.FormationId, u.Domain));
            foreach (BattleUnitSnapshot u in others) theirs = Mathf.Max(theirs, service.GetAttackMultiplierReadOnly(u.FormationId, u.Domain) * service.GetDefenseMultiplierReadOnly(u.FormationId, u.Domain));
            if (best > theirs + 0.01f) list.Add("Better led");
        }
        if (manager.FirstSide == side) list.Add("Moves first");
    }

    /// <summary>Where a unit's numbers come from.</summary>
    private static string Explain(BattleUnitSnapshot u, bool shoots)
    {
        var lines = new List<string>();
        void Attack(string name, UnitAttackBreakdown b, int total)
        {
            string text = $"{name} {total}: {b.BaseAttack:0.#} own";
            float weapon = total - b.Total;
            if (Mathf.Abs(b.FlatModifiers) > 0.05f) text += $", {b.FlatModifiers:+0.#;-0.#} from skills and learning";
            if (weapon > 0.5f) text += $", +{weapon:0.#} from weapons";
            if (Mathf.Abs(b.Multiplier - 1f) > 0.005f) text += $", {b.Multiplier - 1f:+0%;-0%} in all";
            lines.Add(text);
        }
        if (u.MeleeAttack > 0) Attack("Melee attack", u.MeleeAttackBreakdown, u.MeleeAttack);
        if (shoots) Attack("Ranged attack", u.RangedAttackBreakdown, u.RangedAttack);
        UnitDefenseBreakdown d = u.DefenseBreakdown;
        string defense = $"Defense {u.Defense}: {d.Innate:0.#} own";
        if (d.BodyArmor > 0.05f) defense += $", +{d.BodyArmor:0.#} armor";
        if (d.Shield > 0.05f) defense += $", +{d.Shield:0.#} shield";
        if (Mathf.Abs(d.Terrain) > 0.05f) defense += $", {d.Terrain:+0.#;-0.#} from the ground";
        if (Mathf.Abs(d.OtherFlat - d.Terrain) > 0.05f) defense += $", {d.OtherFlat - d.Terrain:+0.#;-0.#} from skills and learning";
        if (Mathf.Abs(d.Multiplier - 1f) > 0.005f) defense += $", {d.Multiplier - 1f:+0%;-0%} in all";
        lines.Add(defense);
        if (shoots) lines.Add($"Range {u.Range:0.#}");
        lines.Add($"Moves {u.TacticalMovePoints}, experience {u.Experience}");
        return string.Join("\n", lines);
    }

    private void Ground(EngagementPreview p, List<RoyalFact> facts)
    {
        if (p.Map != null && p.Map.CellCount > 0)
        {
            int cells = 0, forest = 0, water = 0, high = 0, low = int.MaxValue;
            var grounds = new Dictionary<Biome, int>();
            foreach (BattleCell c in p.Map.Cells) if (c != null) low = Mathf.Min(low, c.ElevationLevel);
            foreach (BattleCell c in p.Map.Cells)
            {
                if (c == null) continue;
                cells++;
                if (c.IsForest) forest++;
                if (c.IsWater || c.HasRiver) water++;
                if (c.ElevationLevel > low) high++;
                grounds.TryGetValue(c.Biome, out int n); grounds[c.Biome] = n + 1;
            }
            if (cells > 0)
            {
                if (p.Theater == BattleTheater.PlanetaryJoint) facts.Add(new RoyalFact("Ground", BattleUIUtil.Humanize(grounds.OrderByDescending(g => g.Value).First().Key.ToString())));
                facts.Add(new RoyalFact("Forest", forest == 0 ? "None" : $"{100f * forest / cells:0}% of the field"));
                facts.Add(new RoyalFact("High ground", high == 0 ? "None" : $"{100f * high / cells:0}% of the field"));
                facts.Add(new RoyalFact("Rivers and water", water == 0 ? "None" : $"{100f * water / cells:0}% of the field"));
            }
        }
        facts.Add(new RoyalFact("Defenses", p.Fortifications.Count == 0 ? "None" : p.Fortifications.Count.ToString()));
        facts.Add(new RoyalFact("To win", p.Objective.Type switch
        {
            BattleObjectiveType.Elimination => "Destroy the enemy", BattleObjectiveType.LandControl => "Hold the ground", BattleObjectiveType.PortCapture => "Take the port", BattleObjectiveType.Beachhead => "Win a beachhead",
            BattleObjectiveType.NavalControl => "Rule the water", BattleObjectiveType.Escape => "Get away", BattleObjectiveType.RegionControl => "Hold the region", BattleObjectiveType.SettlementCapture => "Take the settlement", BattleObjectiveType.StrongholdCapture => "Take the stronghold",
            _ => BattleUIUtil.Humanize(p.Objective.Type.ToString())
        }));
        facts.Add(new RoyalFact("When rounds run out", "The defender holds"));
    }
}
