using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

public sealed class RoyalArmyUnit
{
    public Sprite icon;
    public string name, healthWords, tip;
    public float health = 1f;
    public int moves, mostMoves;
    public bool selected, support;
    public Action click;
}

/// <summary>One soldier card opened up: who they are, how well they fight and what they can do right now.</summary>
public sealed class RoyalArmyMember
{
    public Sprite icon;
    public string name, kind, description, levelWords;
    public float health = 1f, level;
    public string healthWords;
    public List<RoyalFact> stats = new List<RoyalFact>();
    public List<Sprite> statIcons = new List<Sprite>();
    public List<RoyalAction> actions = new List<RoyalAction>();
}

public sealed class RoyalArmyModel
{
    public string name, kind, general;
    public Sprite generalPicture;
    public bool hasGeneral, renaming, defending;
    public Action openGeneral, startRename;
    public Action<string> rename;
    public Action<TMP_InputField> renameOpened;
    public List<RoyalFact> chips = new List<RoyalFact>();
    public List<Sprite> chipIcons = new List<Sprite>();
    public List<RoyalArmyUnit> units = new List<RoyalArmyUnit>();
    public List<RoyalAction> actions = new List<RoyalAction>();
    /// <summary>Open while something to build is being chosen.</summary>
    public RoyalList builds;
    public Action closeBuilds;
    public RoyalArmyMember member;
}

/// <summary>The army in the lower left corner: its general, its name and its soldiers in a row. Whoever is picked appears above it.</summary>
public static class RoyalArmyPage
{
    public const float Width = 880f, Height = 540f;
    private const float Bar = 262f, Gap = 8f;

    public static void Draw(RoyalScreen screen, RoyalArmyModel m)
    {
        RoyalArea page = screen.Begin();
        if (m.builds != null) Builds(page, m);
        else if (m.member != null) Member(page, m.member);

        RoyalArea bar = Plate(page, Height - Bar, Bar, "Army");
        // The general
        bar.Medallion(m.generalPicture != null ? m.generalPicture : RoyalUi.Art("Star"), 20f, 20f, 118f, m.hasGeneral ? 1f : 0.45f);
        bar.Text(m.general, 12f, 140f, 134f, 24f, 16f, m.hasGeneral ? RoyalUi.Parchment : RoyalUi.Soft, RoyalUi.Strong, TextAlignmentOptions.Center);
        bar.Button(new RoyalAction(m.hasGeneral ? "Change" : "Assign", m.openGeneral, RoyalStyle.Navy, m.openGeneral != null, null), 24f, 206f, 110f, 38f, 15f);

        const float left = 160f;
        float right = Width - 22f;
        // Name and numbers
        if (m.renaming)
        {
            TMP_InputField field = bar.Input(null, m.name, true, m.rename, left, 16f, 330f, false);
            m.renameOpened?.Invoke(field);
        }
        else
        {
            bar.Text(m.name, left, 14f, 356f, 36f, 27f, RoyalUi.Gold, RoyalUi.Title);
            bar.Text(m.kind, left + 1f, 47f, 250f, 24f, 16f, m.defending ? RoyalUi.Good : RoyalUi.Soft, RoyalUi.Strong);
            if (m.startRename != null) bar.Button(new RoyalAction("Rename", m.startRename), left + 262f, 45f, 92f, 28f, 13f);
        }
        float x = right;
        for (int i = m.chips.Count - 1; i >= 0; i--)
        {
            const float w = 108f;
            x -= w;
            bar.Icon(i < m.chipIcons.Count ? m.chipIcons[i] : null, x + 4f, 23f, 32f);
            bar.Text(m.chips[i].value, x + 42f, 15f, w - 42f, 28f, 20f, RoyalUi.Of(m.chips[i].tone), RoyalUi.Strong);
            bar.Text(m.chips[i].label, x + 42f, 40f, w - 42f, 20f, 13f, RoyalUi.Soft, RoyalUi.Body);
            bar.Explain(null, m.chips[i].tip, x, 12f, w, 50f);
        }
        bar.Picture("Line", left, 78f, right - left, 1.5f, null, new Color(0.9f, 0.7f, 0.35f, 0.38f), false);

        // The soldiers stand in one row and move closer together when there are many.
        int count = Mathf.Max(1, m.units.Count);
        float room = right - left, each = Mathf.Min(116f, (room - 6f * (count - 1)) / count);
        for (int i = 0; i < m.units.Count; i++) Unit(bar, m.units[i], left + i * (each + 6f), 88f, each, 112f);
        bar.Buttons(m.actions, left, 206f, room, 38f, Mathf.Max(3, m.actions.Count), 16f);
    }

    private static RoyalArea Plate(RoyalArea page, float y, float h, string name)
    {
        RoyalArea plate = page.Area(0f, y, Width, h, name);
        // Clicks on the plate do not reach the map behind it.
        plate.Picture("Ground", 7f, 7f, Width - 14f, h - 14f, null, new Color(0.012f, 0.04f, 0.10f, 0.97f), false).raycastTarget = true;
        plate.Picture("Pane", 0f, 0f, Width, h, RoyalUi.Art("Card"), Color.white, true);
        return plate;
    }

    private static void Unit(RoyalArea bar, RoyalArmyUnit u, float x, float y, float w, float h)
    {
        UnityEngine.UI.Image face = bar.Picture(u.name ?? "Unit", x, y, w, h, RoyalUi.Art(u.selected ? "Row Selected" : "Row"), Color.white, true);
        bar.Press(face, u.click, u.name, u.tip);
        RoyalArea card = bar.Area(x, y, w, h, "Card");
        bool wide = w >= 84f;
        float picture = Mathf.Min(58f, w - 14f);
        card.Icon(u.icon != null ? u.icon : RoyalUi.Art("Soldiers"), (w - picture) * 0.5f, 5f, picture);
        if (u.support) card.Icon(RoyalUi.Art("City"), w - 28f, 6f, 20f);
        if (wide) card.Text(u.name, 5f, 62f, w - 10f, 20f, 15f, u.selected ? RoyalUi.Gold : RoyalUi.Parchment, RoyalUi.Strong, TextAlignmentOptions.Center);
        Color mood = u.health > 0.6f ? RoyalUi.Good : u.health > 0.3f ? RoyalUi.Gold : RoyalUi.Bad;
        card.Bar(8f, 83f, w - 16f, wide ? 15f : 11f, u.health, mood, w >= 100f ? u.healthWords : null);
        // One dot for every step left this turn.
        int dots = Mathf.Min(8, u.mostMoves);
        float step = Mathf.Min(11f, (w - 16f) / Mathf.Max(1, dots)), from = (w - step * dots) * 0.5f;
        for (int i = 0; i < dots; i++) card.Picture("Step", from + i * step + step * 0.5f - 3f, 101f, 6f, 6f, RoyalUi.Art("Dot"), i < u.moves ? RoyalUi.Gold : new Color(1f, 1f, 1f, 0.2f), false);
    }

    private static void Member(RoyalArea page, RoyalArmyMember u)
    {
        const float tall = Height - Bar - Gap;
        RoyalArea plate = Plate(page, 0f, tall, "Soldier");
        plate.Medallion(u.icon != null ? u.icon : RoyalUi.Art("Soldiers"), 18f, 18f, 104f);
        plate.Text(u.name, 138f, 18f, 400f, 36f, 26f, RoyalUi.Gold, RoyalUi.Title);
        plate.Text(u.kind, 139f, 52f, 420f, 24f, 16f, RoyalUi.Soft, RoyalUi.Strong);
        plate.Bar(138f, 82f, 250f, 22f, u.health, u.health > 0.6f ? RoyalUi.Good : u.health > 0.3f ? RoyalUi.Gold : RoyalUi.Bad, u.healthWords);
        plate.Bar(400f, 82f, 160f, 22f, u.level, RoyalUi.Gold, u.levelWords);
        plate.Paragraph(u.description, 24f, 126f, Width - 330f, 16f, RoyalTone.Plain, 76f);
        // Numbers in two columns on the right
        for (int i = 0; i < u.stats.Count; i++)
        {
            float x = 588f + i % 2 * 136f, y = 20f + i / 2 * 44f;
            plate.Icon(i < u.statIcons.Count ? u.statIcons[i] : null, x, y + 3f, 34f);
            plate.Text(u.stats[i].value, x + 42f, y - 2f, 92f, 26f, 19f, RoyalUi.Of(u.stats[i].tone), RoyalUi.Strong);
            plate.Text(u.stats[i].label, x + 42f, y + 20f, 92f, 20f, 13f, RoyalUi.Soft, RoyalUi.Body);
            plate.Explain(u.stats[i].label, u.stats[i].tip, x, y - 2f, 134f, 42f);
        }
        plate.Buttons(u.actions, 22f, tall - 56f, Width - 44f, 38f, Mathf.Max(4, u.actions.Count), 15f);
    }

    private static void Builds(RoyalArea page, RoyalArmyModel m)
    {
        const float tall = Height - Bar - Gap;
        RoyalArea plate = Plate(page, 0f, tall, "Construction");
        plate.Icon(RoyalUi.Art("City"), 22f, 14f, 34f);
        plate.Text("What to build", 64f, 14f, 400f, 34f, 23f, RoyalUi.Gold, RoyalUi.Title);
        plate.IconButton(RoyalUi.Art("Close"), Width - 58f, 12f, 38f, m.closeBuilds, null);
        if (m.builds.items.Count == 0) plate.Empty(null, m.builds.emptyTitle, m.builds.emptyWords, 22f, 56f, Width - 44f, tall - 76f);
        else plate.List("builds", m.builds.items, 22f, 58f, Width - 44f, tall - 78f, 52f);
    }
}
