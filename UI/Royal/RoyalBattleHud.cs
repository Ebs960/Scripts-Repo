using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public struct RoyalBattleBanner
{
    public string name, units, tip;
    public Sprite emblem;
    public Color color;
    public float strength;
    public bool active;
}

/// <summary>A weapon or special attack the unit can use.</summary>
public sealed class RoyalAttackChoice
{
    public Sprite icon;
    public string name, kind, tip;
    public bool chosen, open = true;
    public Action click;
}

public sealed class RoyalBattleCard
{
    public Sprite icon;
    public float health;
    public bool selected, ready;
    public string tip, name;
    public Action click;
}

public sealed class RoyalBattleHudModel
{
    public RoyalBattleBanner left, right;
    public string round, turn, goal;
    public bool ours;
    public List<RoyalAction> view = new List<RoyalAction>();

    public bool hasUnit;
    public Sprite unitIcon;
    public string unitName, unitState, healthWords;
    public float health;
    public List<RoyalFact> stats = new List<RoyalFact>();
    public List<Sprite> statIcons = new List<Sprite>();
    public Action previous, next;

    public bool deploying;
    public List<RoyalAttackChoice> attacks = new List<RoyalAttackChoice>();
    public List<RoyalAction> orders = new List<RoyalAction>(), more = new List<RoyalAction>();
    public List<RoyalItem> tabs = new List<RoyalItem>();
    public string hint, count;
    public RoyalTone hintTone = RoyalTone.Muted;
    public RoyalAction end;
    public List<RoyalBattleCard> roster = new List<RoyalBattleCard>();
}

/// <summary>What surrounds a battle: who fights on top, the chosen unit with its weapons and orders below.</summary>
public static class RoyalBattleHudPage
{
    public const float Width = 1920f, Height = 1080f;
    private const float Dock = 190f, DockWidth = 1360f;

    public static void Draw(RoyalScreen screen, RoyalBattleHudModel m)
    {
        RoyalArea page = screen.Begin();
        Banner(page, m.left, 16f, false);
        Banner(page, m.right, Width - 16f - 500f, true);
        const float middle = 400f;
        RoyalArea turn = Plate(page, (Width - middle) * 0.5f, 10f, middle, 96f, "Turn");
        turn.Text(m.round, 20f, 12f, middle - 40f, 24f, 17f, RoyalUi.Soft, RoyalUi.Strong, TextAlignmentOptions.Center);
        turn.Text(m.turn, 20f, 36f, middle - 40f, 44f, 31f, m.ours ? RoyalUi.Gold : RoyalUi.Bad, RoyalUi.Title, TextAlignmentOptions.Center);
        if (!string.IsNullOrEmpty(m.goal))
        {
            float wide = Mathf.Min(900f, 60f + m.goal.Length * 9f);
            page.Picture("Goal", (Width - wide) * 0.5f, 110f, wide, 36f, RoyalUi.Art("Slot"), new Color(1f, 1f, 1f, 0.92f), true).raycastTarget = true;
            page.Text(m.goal, (Width - wide) * 0.5f + 16f, 110f, wide - 32f, 35f, 17f, RoyalUi.Parchment, RoyalUi.Body, TextAlignmentOptions.Center);
        }
        float x = Width - 16f;
        for (int i = m.view.Count - 1; i >= 0; i--) { float w = m.view[i].label.Length < 3 ? 46f : 190f; x -= w; page.Button(m.view[i], x, 104f, w, 42f, w < 60f ? 26f : 17f); x -= 8f; }

        float left = (Width - DockWidth) * 0.5f, top = Height - 12f - Dock;
        Roster(page, m, top - 100f);
        const float unit = 384f, end = 288f, gap = 8f;
        Unit(Plate(page, left, top, unit, Dock, "Unit"), m);
        RoyalArea orders = Plate(page, left + unit + gap, top, DockWidth - unit - end - gap * 2f, Dock, "Orders");
        if (m.deploying) Deploy(orders, m); else Orders(orders, m);
        RoyalArea finish = Plate(page, left + DockWidth - end, top, end, Dock, "Turn End");
        finish.Text(m.count, 18f, 20f, end - 36f, 44f, 18f, RoyalUi.Parchment, RoyalUi.Strong, TextAlignmentOptions.Center, true);
        if (m.end != null) finish.Button(m.end, 20f, 78f, end - 40f, 84f, 25f);

        if (m.more.Count > 0)
        {
            float w = Mathf.Min(DockWidth, m.more.Count * 190f + 40f);
            RoyalArea extra = Plate(page, (Width - w) * 0.5f, top - 88f, w, 82f, "More");
            extra.Buttons(m.more, 20f, 18f, w - 40f, 46f, m.more.Count, 17f);
        }
    }

    private static RoyalArea Plate(RoyalArea page, float x, float y, float w, float h, string name)
    {
        RoyalArea plate = page.Area(x, y, w, h, name);
        // Clicks on the plate do not reach the field behind it.
        plate.Picture("Ground", 7f, 7f, w - 14f, h - 14f, null, new Color(0.012f, 0.04f, 0.10f, 0.94f), false).raycastTarget = true;
        plate.Picture("Pane", 0f, 0f, w, h, RoyalUi.Art("Card"), Color.white, true);
        return plate;
    }

    private static void Banner(RoyalArea page, RoyalBattleBanner b, float x, bool mirrored)
    {
        const float w = 500f, h = 86f;
        RoyalArea plate = Plate(page, x, 10f, w, h, "Side");
        plate.Picture("Color", 8f, 8f, w - 16f, h - 16f, RoyalUi.Art("Bar Fill"), new Color(b.color.r * 0.5f, b.color.g * 0.5f, b.color.b * 0.5f, b.active ? 0.85f : 0.35f), true);
        plate.Medallion(b.emblem, mirrored ? w - 84f : 4f, 3f, 80f);
        float left = mirrored ? 22f : 94f, room = w - 116f;
        var side = mirrored ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft;
        plate.Text(b.name, left, 12f, room, 34f, 25f, Color.white, RoyalUi.Title, side);
        plate.Bar(left, 50f, room, 22f, b.strength, b.strength > 0.6f ? RoyalUi.Good : b.strength > 0.3f ? RoyalUi.Gold : RoyalUi.Bad, b.units);
        plate.Explain(b.name, b.tip, 0f, 0f, w, h);
    }

    private static void Unit(RoyalArea plate, RoyalBattleHudModel m)
    {
        if (!m.hasUnit) { plate.Empty(RoyalUi.Art("Soldiers"), "Nobody chosen", "Click one of your units.", 20f, 10f, plate.W - 40f, plate.H - 20f); return; }
        plate.Medallion(m.unitIcon != null ? m.unitIcon : RoyalUi.Art("Soldiers"), 14f, 14f, 104f);
        if (m.previous != null)
        {
            Image back = plate.Picture("Previous", 62f, 128f, 32f, 32f, RoyalUi.Art("Arrow Side"), Color.white, false, true);
            back.rectTransform.pivot = new Vector2(1f, 1f); back.rectTransform.localScale = new Vector3(-1f, 1f, 1f); back.rectTransform.anchoredPosition = new Vector2(26f, -128f);
            plate.Press(back, m.previous, null, "Previous unit");
        }
        if (m.next != null) plate.IconButton(RoyalUi.Art("Arrow Side"), 76f, 128f, 32f, m.next, "Next unit");
        const float left = 130f;
        float room = plate.W - left - 20f;
        plate.Text(m.unitName, left, 14f, room, 34f, 25f, RoyalUi.Gold, RoyalUi.Title);
        plate.Text(m.unitState, left, 46f, room, 22f, 16f, RoyalUi.Soft, RoyalUi.Strong);
        plate.Bar(left, 72f, room, 22f, m.health, m.health > 0.6f ? RoyalUi.Good : m.health > 0.3f ? RoyalUi.Gold : RoyalUi.Bad, m.healthWords);
        float each = room / 3f;
        for (int i = 0; i < m.stats.Count && i < 6; i++)
        {
            float x = left + i % 3 * each, y = 102f + i / 3 * 36f;
            plate.Icon(i < m.statIcons.Count ? m.statIcons[i] : null, x, y + 3f, 28f);
            plate.Text(m.stats[i].value, x + 33f, y, each - 34f, 34f, 19f, RoyalUi.Of(m.stats[i].tone), RoyalUi.Strong);
            plate.Explain(m.stats[i].label, string.IsNullOrEmpty(m.stats[i].tip) ? m.stats[i].label : m.stats[i].tip, x, y, each, 34f);
        }
    }

    private static void Orders(RoyalArea plate, RoyalBattleHudModel m)
    {
        const float edge = 20f;
        float room = plate.W - edge * 2f;
        int count = m.attacks.Count;
        if (count > 0)
        {
            const float gap = 8f;
            float each = Mathf.Min(260f, (room - gap * (count - 1)) / count), x = edge + (room - each * count - gap * (count - 1)) * 0.5f;
            for (int i = 0; i < count; i++) Attack(plate, m.attacks[i], x + i * (each + gap), 14f, each, 66f);
        }
        plate.Buttons(m.orders, edge, 90f, room, 48f, m.orders.Count, 17f);
        plate.Text(m.hint, edge, 144f, room, 28f, 17f, RoyalUi.Of(m.hintTone), RoyalUi.Body, TextAlignmentOptions.Center);
    }

    private static void Attack(RoyalArea plate, RoyalAttackChoice a, float x, float y, float w, float h)
    {
        Image face = plate.Picture(a.name ?? "Attack", x, y, w, h, RoyalUi.Art(a.chosen ? "Row Selected" : "Row"), Color.white, true);
        plate.Press(face, a.open ? a.click : null, a.name, a.tip);
        float fade = a.open ? 1f : 0.4f;
        plate.Icon(a.icon, x + 10f, y + 10f, h - 20f, fade);
        float left = x + h, room = w - h - 12f;
        plate.Text(a.name, left, y + 8f, room, 27f, 18f, !a.open ? RoyalUi.Dim : a.chosen ? RoyalUi.Gold : RoyalUi.Parchment, RoyalUi.Strong);
        plate.Text(a.kind, left, y + 33f, room, 24f, 15f, a.open ? RoyalUi.Soft : RoyalUi.Dim, RoyalUi.Body);
    }

    private static void Deploy(RoyalArea plate, RoyalBattleHudModel m)
    {
        const float edge = 20f;
        float room = plate.W - edge * 2f;
        plate.Area(edge, 12f, room, 54f, "Tabs").Tabs(m.tabs, 0f);
        plate.Paragraph(m.hint, edge, 72f, room, 16f, m.hintTone, 42f, null, TextAlignmentOptions.Top);
        plate.Buttons(m.orders, edge, 122f, room, 48f, m.orders.Count, 18f);
    }

    private static void Roster(RoyalArea page, RoyalBattleHudModel m, float y)
    {
        int count = m.roster.Count;
        if (count == 0 || m.more.Count > 0) return;
        const float gap = 6f;
        float each = Mathf.Min(84f, (DockWidth - gap * (count - 1)) / count), x = (Width - each * count - gap * (count - 1)) * 0.5f;
        foreach (RoyalBattleCard c in m.roster)
        {
            page.Picture("Ground", x + 5f, y + 5f, each - 10f, 82f, null, new Color(0.012f, 0.04f, 0.10f, 0.9f), false);
            Image face = page.Picture(c.name ?? "Unit", x, y, each, 92f, RoyalUi.Art(c.selected ? "Row Selected" : "Row"), Color.white, true);
            page.Press(face, c.click, c.name, c.tip);
            page.Icon(c.icon != null ? c.icon : RoyalUi.Art("Soldiers"), x + (each - 54f) * 0.5f, y + 8f, 54f, c.ready || c.selected ? 1f : 0.5f);
            page.Bar(x + 8f, y + 67f, each - 16f, 14f, c.health, c.health > 0.6f ? RoyalUi.Good : c.health > 0.3f ? RoyalUi.Gold : RoyalUi.Bad);
            if (c.ready) page.Picture("Ready", x + each - 20f, y + 9f, 11f, 11f, RoyalUi.Art("Dot"), RoyalUi.Good, false);
            x += each + gap;
        }
    }
}
