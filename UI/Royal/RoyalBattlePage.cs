using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

public sealed class RoyalBattleUnit
{
    public Sprite icon;
    public string name, detail, tip;
    public float health;
    public string healthWords, attack, ranged, defense, range, moves;
}

public sealed class RoyalBattleSide
{
    public string role, name, commander, commanderDetail, strength;
    public Sprite emblem;
    public Color color;
    public List<RoyalBattleUnit> units = new List<RoyalBattleUnit>();
    public List<RoyalFact> reinforcements = new List<RoyalFact>();
    public List<string> advantages = new List<string>();
    public int soldiers, losses;
    public bool ours;
}

public sealed class RoyalBattleModel
{
    public string title = "Battle", place;
    public RoyalFact[] chips = Array.Empty<RoyalFact>();
    public RoyalBattleSide attacker, defender;
    public bool foreseen;
    public float attackerWins;
    public string verdict, certainty;
    public RoyalTone verdictTone;
    public List<RoyalContest> contests = new List<RoyalContest>();
    public List<RoyalFact> field = new List<RoyalFact>();
    public List<RoyalAction> actions = new List<RoyalAction>();
    public string commanderChoice, commanderRole;
    public Action previousCommander, nextCommander, nextRole, assignCommander;
}

/// <summary>Draws what is known before a battle: both armies, how they compare, where they meet and how it will probably end.</summary>
public static class RoyalBattlePage
{
    public const float Width = 1800f, Height = 1000f;

    public static void Draw(RoyalScreen screen, RoyalBattleModel m)
    {
        RoyalArea body = screen.Window(RoyalUi.Art("Swords"), m.title, m.place, null, m.chips);
        const float gap = 16f, side = 500f, foot = 78f;
        float middle = body.W - side * 2f - gap * 2f, h = body.H - foot;
        Army(body.Card(0f, 0f, side, h), m.attacker, "attacker");
        Army(body.Card(side + middle + gap * 2f, 0f, side, h), m.defender, "defender");
        Middle(body, m, side + gap, middle, h);

        float each = (body.W - 3f * 14f) / 4f, x = (body.W - m.actions.Count * each - (m.actions.Count - 1) * 14f) * 0.5f;
        foreach (RoyalAction action in m.actions) { body.Button(action, x, body.H - 62f, each, 62f, 23f); x += each + 14f; }
    }

    private static void Army(RoyalArea pane, RoyalBattleSide s, string key)
    {
        pane.Picture("Banner", -8f, -6f, pane.W + 16f, 92f, RoyalUi.Art("Bar Fill"), new Color(s.color.r * 0.55f, s.color.g * 0.55f, s.color.b * 0.55f, 0.75f), true);
        pane.Medallion(s.emblem, 0f, -4f, 88f);
        pane.Text(s.role.ToUpperInvariant() + (s.ours ? "  ·  YOU" : string.Empty), 102f, 0f, pane.W - 104f, 22f, 15f, RoyalUi.Parchment, RoyalUi.Strong);
        pane.Text(s.name, 101f, 20f, pane.W - 104f, 38f, 27f, Color.white, RoyalUi.Title);
        pane.Text(s.strength, 102f, 57f, pane.W - 104f, 24f, 17f, RoyalUi.Parchment, RoyalUi.Strong);
        float y = 100f;
        pane.Icon(RoyalUi.Art("Star"), 0f, y + 6f, 30f);
        pane.Text(s.commander, 40f, y, pane.W - 40f, 26f, 18f, RoyalUi.Parchment, RoyalUi.Strong);
        pane.Text(s.commanderDetail, 40f, y + 24f, pane.W - 40f, 22f, 16f, RoyalUi.Soft);
        y = RoyalGovernmentPages.Section(pane, "Army", y + 56f);

        int points = Mathf.Min(6, s.advantages.Count);
        float favor = 42f + Mathf.Max(1, points) * 27f, later = s.reinforcements.Count == 0 ? 0f : 44f + s.reinforcements.Count * 28f;
        float below = pane.H - favor - later;
        float at = RoyalGovernmentPages.Section(pane, s.ours ? "In your favor" : "In their favor", below + 8f);
        if (points == 0) pane.Text("Nothing special", 0f, at, pane.W, 27f, 17f, RoyalUi.Soft);
        for (int i = 0; i < points; i++) { pane.Icon(RoyalUi.Art("Star"), 0f, at + i * 27f + 5f, 16f); pane.Text(s.advantages[i], 24f, at + i * 27f, pane.W - 24f, 27f, 17f, RoyalUi.Parchment); }
        const float each = 104f, gap = 8f;
        float room = below - y - 4f, total = s.units.Count * (each + gap) - gap;
        RoyalArea sheet = total > room ? pane.Scroll(key, 0f, y, pane.W, room) : pane.Area(0f, y, pane.W, room);
        for (int i = 0; i < s.units.Count; i++) Unit(sheet, s.units[i], i * (each + gap), each);
        if (total > room) sheet.Fit(total);
        if (later > 0f) pane.Facts(s.reinforcements, 0f, RoyalGovernmentPages.Section(pane, "Reinforcements", pane.H - later + 8f), pane.W, 1, 17f, 28f);
    }

    private static void Unit(RoyalArea sheet, RoyalBattleUnit u, float y, float h)
    {
        var row = sheet.Area(0f, y, sheet.W, h, u.name ?? "Unit");
        var face = row.Picture("Row", 0f, 0f, row.W, h, RoyalUi.Art("Row"), Color.white, true);
        if (!string.IsNullOrEmpty(u.tip)) { face.raycastTarget = true; face.gameObject.AddComponent<SimpleTooltipTarget>().Bind(u.name, u.tip); }
        row.Picture("Slot", 10f, 10f, h - 20f, h - 20f, RoyalUi.Art("Slot"), Color.white, true);
        row.Icon(u.icon, 18f, 18f, h - 36f);
        float left = h + 2f, wide = row.W - left - 14f;
        row.Text(u.name, left, 7f, wide - 120f, 26f, 19f, RoyalUi.Parchment, RoyalUi.Strong);
        row.Text(u.detail, left + wide - 130f, 7f, 130f, 26f, 16f, RoyalUi.Soft, RoyalUi.Body, TextAlignmentOptions.MidlineRight);
        row.Bar(left, 36f, wide, 20f, u.health, u.health > 0.6f ? RoyalUi.Good : u.health > 0.3f ? RoyalUi.Gold : RoyalUi.Bad, u.healthWords);
        string[] icons = { "Sword", "Bow", "Shield", "Boot" }, values = { u.attack, u.ranged, u.defense, u.moves };
        float step = wide / 4f;
        for (int i = 0; i < 4; i++)
        {
            bool none = string.IsNullOrEmpty(values[i]);
            row.Icon(RoyalUi.Art(icons[i]), left + i * step, 63f, 28f, none ? 0.25f : 1f);
            row.Text(none ? "-" : values[i], left + i * step + 32f, 62f, step - 34f, 30f, 19f, none ? RoyalUi.Dim : RoyalUi.Parchment, RoyalUi.Strong);
        }
    }

    private static void Middle(RoyalArea body, RoyalBattleModel m, float x, float w, float h)
    {
        bool defending = m.defender.ours && !m.attacker.ours; // blue is always ours
        Color a = defending ? RoyalUi.Bad : RoyalUi.Sky, d = defending ? RoyalUi.Sky : RoyalUi.Bad;
        RoyalArea odds = body.Card(x, 0f, w, 236f, "Chance of Victory", null, m.certainty);
        if (!m.foreseen)
        {
            odds.Text("Weighing the odds", 0f, 20f, odds.W, 40f, 25f, RoyalUi.Parchment, RoyalUi.Title, TextAlignmentOptions.Center);
            odds.Bar(0f, 74f, odds.W, 26f, 0f, a);
            odds.Text("The battle is being fought many times over behind the scenes.", 0f, 108f, odds.W, 26f, 17f, RoyalUi.Soft, null, TextAlignmentOptions.Center);
        }
        else
        {
            int win = Mathf.RoundToInt(m.attackerWins * 100f);
            odds.Text(win + "%", 0f, -8f, 190f, 66f, 54f, a, RoyalUi.Title);
            odds.Text((100 - win) + "%", odds.W - 190f, -8f, 190f, 66f, 54f, d, RoyalUi.Title, TextAlignmentOptions.MidlineRight);
            odds.Text(m.verdict, 150f, 2f, odds.W - 300f, 46f, 23f, RoyalUi.Of(m.verdictTone), RoyalUi.Title, TextAlignmentOptions.Center);
            odds.Picture("Defender", 0f, 62f, odds.W, 24f, RoyalUi.Art("Bar Fill"), d, true);
            if (win > 0) odds.Picture("Attacker", 0f, 62f, Mathf.Max(12f, odds.W * m.attackerWins), 24f, RoyalUi.Art("Bar Fill"), a, true);
            if (win > 2 && win < 98) odds.Picture("Edge", odds.W * m.attackerWins - 1.5f, 56f, 3f, 36f, null, RoyalUi.Gold, false);
            float half = (odds.W - 30f) * 0.5f;
            Losses(odds, m.attacker, 0f, half, false);
            Losses(odds, m.defender, half + 30f, half, true);
        }

        float upper = 252f, field = 40f + (m.field.Count + 1) / 2 * 30f, commanders = m.commanderChoice != null ? 82f : 0f, table = h - upper - field - 16f - (commanders > 0f ? commanders + 16f : 0f);
        RoyalArea middle = body.Card(x, upper, w, table);
        RoyalDiplomacyPages.Contests(middle, m.contests, 0f, Mathf.Min(58f, middle.H / Mathf.Max(1, m.contests.Count)), a, d);

        RoyalArea place = body.Card(x, upper + table + 16f, w, field);
        place.Facts(m.field, 0f, 0f, place.W, 2, 17f, 30f);
        if (commanders <= 0f) return;
        RoyalArea choice = body.Card(x, upper + table + field + 32f, w, commanders);
        choice.Button(new RoyalAction("<", m.previousCommander, RoyalStyle.Navy, m.previousCommander != null), 0f, 0f, 46f, 46f, 20f);
        choice.Text(m.commanderChoice, 56f, 0f, choice.W - 446f, 46f, 17f, RoyalUi.Parchment, RoyalUi.Strong, TextAlignmentOptions.Center);
        choice.Button(new RoyalAction(">", m.nextCommander, RoyalStyle.Navy, m.nextCommander != null), choice.W - 382f, 0f, 46f, 46f, 20f);
        choice.Button(new RoyalAction(m.commanderRole, m.nextRole), choice.W - 326f, 0f, 190f, 46f, 15f);
        choice.Button(new RoyalAction("Assign", m.assignCommander, RoyalStyle.Gold), choice.W - 126f, 0f, 126f, 46f, 17f);
    }

    private static void Losses(RoyalArea pane, RoyalBattleSide s, float x, float w, bool right)
    {
        float part = s.soldiers > 0 ? Mathf.Clamp01(s.losses / (float)s.soldiers) : 0f;
        pane.Text($"Expected losses  <color=#FF8570>{s.losses:N0}</color> of {s.soldiers:N0}", x, 98f, w, 24f, 17f, RoyalUi.Soft, RoyalUi.Body, right ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft);
        pane.Bar(x, 124f, w, 16f, part, RoyalUi.Bad);
    }
}
