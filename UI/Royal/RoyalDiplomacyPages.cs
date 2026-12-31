using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Two numbers side by side: ours and theirs.</summary>
public struct RoyalContest
{
    public string label, left, right;
    public float ours, theirs;
    public Sprite icon;
    public RoyalContest(string label, float ours, float theirs, string left = null, string right = null, Sprite icon = null)
    { this.label = label; this.ours = ours; this.theirs = theirs; this.left = left ?? ours.ToString("0.#"); this.right = right ?? theirs.ToString("0.#"); this.icon = icon; }
}

public sealed class RoyalPickerModel
{
    public string title, words, problem;
    public RoyalList items;
    public string amount;
    public Action<string> setAmount;
    public Action close;
    public RoyalAction confirm;
}

public sealed class RoyalDiplomacyModel
{
    public RoyalFact[] chips = Array.Empty<RoyalFact>();
    public Action close;
    public RoyalList peoples = new RoyalList();
    public bool chosen;
    public string leader, people, state, words;
    public RoyalTone stateTone;
    public Color color = Color.white;
    public Sprite emblem, painting, portrait;
    public Texture live; // a leader in motion, drawn by a camera
    public float trust, reputation;
    public string trustWords, reputationWords;
    public List<RoyalItem> tabs = new List<RoyalItem>();
    public int tab;
    public List<RoyalContest> contests = new List<RoyalContest>();
    public List<RoyalFact> facts = new List<RoyalFact>(), character = new List<RoyalFact>(), memory = new List<RoyalFact>();
    public RoyalList give = new RoyalList(), receive = new RoyalList();
    public List<RoyalAction> addGive = new List<RoyalAction>(), addReceive = new List<RoyalAction>(), actions = new List<RoyalAction>();
    public string message, subjectWords;
    public List<RoyalFact> subject = new List<RoyalFact>();
    public RoyalPickerModel picker;
}

/// <summary>Draws the diplomacy screen: the peoples we know, the leader we talk to, and what there is to say.</summary>
public static class RoyalDiplomacyPages
{
    public const float Width = 1800f, Height = 984f;
    private const float Gap = 16f;

    public static void Draw(RoyalScreen screen, RoyalDiplomacyModel m)
    {
        RoyalArea body = screen.Window(RoyalUi.Art("Diplomacy"), "Diplomacy", m.chosen ? "In council with " + m.people : "The peoples of this world", m.close, m.chips);
        const float left = 370f, right = 560f;
        float middle = body.W - left - right - Gap * 2f;
        if (!m.chosen)
        {
            RoyalArea only = body.Card(0f, 0f, body.W, body.H);
            only.Empty(RoyalUi.Art("Diplomacy"), "You have met no other people yet", "Explore with your bands and scouts. As soon as you see another people's lands, cities or units, you can speak to their leader here.", 0f, 60f, only.W, 330f);
            string[] names = { "Trade", "Agree", "Threaten" }, icons = { "Trade", "Diplomacy", "Swords" };
            string[] words = { "Exchange gold, resources, technologies and even cities.", "Leaders remember what you did. Kept agreements build trust, and trust opens the way to better deals.", "Demand submission from the weak, declare war, or sue for peace." };
            for (int i = 0; i < 3; i++)
            {
                RoyalArea card = only.Card((only.W - 1360f) * 0.5f + i * 460f, 440f, 440f, 190f, names[i], RoyalUi.Art(icons[i]), null, true);
                card.Paragraph(words[i], 0f, 4f, card.W, 19f);
            }
            return;
        }

        RoyalArea peoples = body.Card(0f, 0f, left, body.H, "Known Peoples", RoyalUi.Art("World"), m.peoples.remark);
        peoples.List("peoples", m.peoples.items, 0f, 0f, peoples.W, peoples.H, 72f);

        Stage(body, m, left + Gap, middle);

        RoyalArea side = body.Area(left + middle + Gap * 2f, 0f, right, body.H, "Talk");
        side.Tabs(m.tabs, 0f);
        RoyalArea pane = side.Card(0f, 60f, right, body.H - 60f);
        if (m.tab == 0) Overview(pane, m); else if (m.tab == 1) Negotiate(pane, m); else Subjects(pane, m);
        if (m.picker != null) Picker(body, m.picker);
    }

    private static void Stage(RoyalArea body, RoyalDiplomacyModel m, float x, float w)
    {
        const float tall = 560f;
        RoyalArea stage = body.Area(x, 0f, w, tall, "Stage");
        stage.Picture("Ground", 8f, 8f, w - 16f, tall - 16f, RoyalUi.Art("Card Dark"), Color.white, true);
        RoyalArea hole = stage.Area(12f, 12f, w - 24f, tall - 24f, "Hole");
        hole.Rect.gameObject.AddComponent<RectMask2D>();
        if (m.live != null)
        {
            var picture = RoyalArea.Box("Leader in motion", hole.Rect).gameObject.AddComponent<RawImage>();
            picture.texture = m.live; picture.raycastTarget = false;
            float shape = m.live.width / Mathf.Max(1f, m.live.height), wide = Mathf.Max(hole.W, hole.H * shape);
            RoyalArea.Place(picture.rectTransform, (hole.W - wide) * 0.5f, (hole.H - wide / shape) * 0.5f, wide, wide / shape);
        }
        else if (m.painting != null)
        {
            float shape = m.painting.rect.width / Mathf.Max(1f, m.painting.rect.height), wide = Mathf.Max(hole.W, hole.H * shape), high = wide / shape;
            hole.Picture("Painting", (hole.W - wide) * 0.5f, (hole.H - high) * 0.3f, wide, high, m.painting, Color.white, false);
        }
        else
        {
            Color c = m.color;
            hole.Picture("Color", 0f, 0f, hole.W, hole.H, null, new Color(c.r * 0.28f, c.g * 0.28f, c.b * 0.28f, 1f), false);
            hole.Picture("Glow", (hole.W - 760f) * 0.5f, (hole.H - 760f) * 0.4f, 760f, 760f, RoyalUi.Art("Glow"), new Color(c.r, c.g, c.b, 0.55f), false);
            if (m.portrait != null) hole.Picture("Portrait", (hole.W - 420f) * 0.5f, 30f, 420f, 420f, m.portrait, Color.white, false, true);
            else hole.Medallion(m.emblem, (hole.W - 260f) * 0.5f, 80f, 260f);
        }
        hole.Picture("Shade", 0f, hole.H - 170f, hole.W, 170f, RoyalUi.Art("Fade"), new Color(0.01f, 0.04f, 0.10f, 0.96f), false);
        hole.Medallion(m.emblem, 30f, hole.H - 122f, 92f);
        hole.Text(m.leader, 138f, hole.H - 116f, hole.W - 366f, 46f, 34f, RoyalUi.Gold, RoyalUi.Title);
        hole.Text(m.people, 139f, hole.H - 70f, hole.W - 366f, 28f, 19f, RoyalUi.Parchment, RoyalUi.Strong);
        hole.Picture("State", hole.W - 216f, hole.H - 98f, 178f, 44f, RoyalUi.Art("Slot"), Color.white, true);
        hole.Text(m.state, hole.W - 212f, hole.H - 98f, 170f, 44f, 19f, RoyalUi.Of(m.stateTone), RoyalUi.Title, TextAlignmentOptions.Center);
        stage.Picture("Frame", 0f, 0f, w, tall, RoyalUi.Art("Portrait Frame"), Color.white, true).fillCenter = false;

        RoyalArea speech = body.Card(x, tall + 10f, w, 104f, null, null, null, true);
        speech.Paragraph(m.words, 6f, 4f, speech.W - 12f, 21f, RoyalTone.Plain, 64f, null, TextAlignmentOptions.Top);

        float y = tall + 10f + 104f + 10f, half = (w - Gap) * 0.5f;
        RoyalArea feelings = body.Card(x, y, half, body.H - y);
        feelings.Text("Trust", 0f, 0f, 110f, 26f, 18f, RoyalUi.Soft);
        feelings.Bar(112f, 1f, feelings.W - 112f, 24f, m.trust, RoyalGovernmentPages.Mood(m.trust * 100f), m.trustWords);
        feelings.Text("Reputation", 0f, 38f, 110f, 26f, 18f, RoyalUi.Soft);
        feelings.Bar(112f, 39f, feelings.W - 112f, 24f, m.reputation, RoyalGovernmentPages.Mood(m.reputation * 100f), m.reputationWords, 0.5f);
        RoyalArea past = body.Card(x + half + Gap, y, half, body.H - y);
        if (m.memory.Count == 0) past.Paragraph("They remember nothing about you yet, good or bad.", 0f, 4f, past.W, 18f, RoyalTone.Muted);
        else { RoyalArea sheet = past.Scroll("memory", 0f, 0f, past.W, past.H); sheet.Fit(sheet.Facts(m.memory, 0f, 0f, sheet.W, 1, 17f, 27f)); }
    }

    /// <summary>Bars that grow from the middle, ours to the left and theirs to the right.</summary>
    public static float Contests(RoyalArea pane, IReadOnlyList<RoyalContest> contests, float y, float line, Color ours, Color theirs)
    {
        const float number = 92f;
        float room = (pane.W - number * 2f) * 0.5f, center = pane.W * 0.5f;
        foreach (RoyalContest c in contests)
        {
            float most = Mathf.Max(0.0001f, Mathf.Max(c.ours, c.theirs)), a = Mathf.Clamp01(c.ours / most) * room, b = Mathf.Clamp01(c.theirs / most) * room;
            pane.Text(c.label, 0f, y, pane.W, 22f, 16f, RoyalUi.Soft, RoyalUi.Strong, TextAlignmentOptions.Center);
            float top = y + 23f;
            pane.Picture("Groove", center - room, top + 2f, room * 2f, 12f, null, new Color(0f, 0f, 0f, 0.45f), false);
            if (a > 1f) pane.Picture("Ours", center - a, top + 2f, a, 12f, null, ours, false);
            if (b > 1f) pane.Picture("Theirs", center, top + 2f, b, 12f, null, theirs, false);
            pane.Picture("Middle", center - 1.5f, top - 2f, 3f, 20f, null, RoyalUi.Gold, false);
            pane.Text(c.left, 0f, top - 7f, number - 10f, 30f, 20f, c.ours >= c.theirs ? RoyalUi.Parchment : RoyalUi.Dim, RoyalUi.Strong);
            pane.Text(c.right, pane.W - number + 10f, top - 7f, number - 10f, 30f, 20f, c.theirs >= c.ours ? RoyalUi.Parchment : RoyalUi.Dim, RoyalUi.Strong, TextAlignmentOptions.MidlineRight);
            y += line;
        }
        return y;
    }

    private static void Overview(RoyalArea pane, RoyalDiplomacyModel m)
    {
        float foot = m.actions.Count > 0 ? 66f : 0f;
        RoyalArea sheet = pane.Scroll("overview", 0f, 0f, pane.W, pane.H - foot);
        float half = sheet.W * 0.5f;
        sheet.Text("You", 0f, 0f, half, 26f, 19f, RoyalUi.Sky, RoyalUi.Title);
        sheet.Text(m.people, half, 0f, half, 26f, 19f, RoyalUi.Bad, RoyalUi.Title, TextAlignmentOptions.MidlineRight);
        float y = Contests(sheet, m.contests, 30f, 50f, RoyalUi.Sky, RoyalUi.Bad) + 4f;
        y = RoyalGovernmentPages.Section(sheet, "Their realm", y);
        y += sheet.Facts(m.facts, 0f, y, sheet.W) + 12f;
        if (m.character.Count > 0) { y = RoyalGovernmentPages.Section(sheet, "What to know about them", y); y += sheet.Facts(m.character, 0f, y, sheet.W); }
        sheet.Fit(y);
        pane.Buttons(m.actions, 0f, pane.H - 56f, pane.W, 56f, 0, 18f);
    }

    private static void Negotiate(RoyalArea pane, RoyalDiplomacyModel m)
    {
        float foot = 62f + 30f, half = (pane.H - foot - 14f) * 0.5f;
        Side(pane, "You give", m.give, m.addGive, 0f, half, "give");
        Side(pane, "You receive", m.receive, m.addReceive, half + 14f, half, "receive");
        pane.Text(m.message, 0f, pane.H - foot + 2f, pane.W, 26f, 16f, RoyalUi.Gold, RoyalUi.Strong, TextAlignmentOptions.Center);
        pane.Buttons(m.actions, 0f, pane.H - 58f, pane.W, 58f, 0, 20f);
    }

    private static void Side(RoyalArea pane, string title, RoyalList items, List<RoyalAction> add, float y, float h, string key)
    {
        float top = RoyalGovernmentPages.Section(pane, title, y), foot = add.Count > 0 ? 54f : 0f, room = y + h - foot - top;
        if (items.items.Count == 0) pane.Empty(null, items.emptyTitle, items.emptyWords, 0f, top, pane.W, Mathf.Min(room, 118f)); else pane.List(key, items.items, 0f, top, pane.W, room, 54f, 5f);
        if (foot > 0f) pane.Buttons(add, 0f, y + h - 46f, pane.W, 46f, add.Count, 15f);
    }

    private static void Subjects(RoyalArea pane, RoyalDiplomacyModel m)
    {
        float y = pane.Paragraph(m.subjectWords, 0f, 0f, pane.W, 19f) + 12f;
        y += pane.Facts(m.subject, 0f, y, pane.W) + 16f;
        if (!string.IsNullOrEmpty(m.message)) pane.Paragraph(m.message, 0f, y, pane.W, 18f, RoyalTone.Gold);
        int rows = (m.actions.Count + 1) / 2;
        pane.Buttons(m.actions, 0f, pane.H - rows * 64f + 8f, pane.W, 54f, 2, 17f);
    }

    /// <summary>A small window over the screen in which something is picked or an amount is typed.</summary>
    private static void Picker(RoyalArea body, RoyalPickerModel m)
    {
        Image veil = body.Picture("Veil", -30f, -112f, body.W + 60f, body.H + 140f, null, new Color(0f, 0.01f, 0.03f, 0.72f), false);
        veil.raycastTarget = true;
        bool typed = m.items == null;
        float w = 620f, h = typed ? 320f : 640f;
        RoyalArea box = body.Area((body.W - w) * 0.5f, (body.H - h) * 0.42f, w, h, "Picker");
        box.Picture("Dialog", 0f, 0f, w, h, RoyalUi.Art("Dialog"), Color.white, true).raycastTarget = true;
        box.Text(m.title, 40f, 30f, w - 130f, 44f, 27f, RoyalUi.Gold, RoyalUi.Title);
        box.IconButton(RoyalUi.Art("Close"), w - 84f, 30f, 46f, m.close, null);
        box.Divider(88f, 40f, w - 80f);
        box.Text(m.problem ?? m.words, 40f, 100f, w - 80f, 28f, 18f, m.problem != null ? RoyalUi.Bad : RoyalUi.Soft, RoyalUi.Strong);
        if (typed)
        {
            box.Input(null, m.amount, true, m.setAmount, 40f, 142f, w - 80f);
            box.Button(m.confirm, (w - 280f) * 0.5f, h - 100f, 280f, 58f, 21f);
        }
        else if (m.items.items.Count == 0) box.Empty(RoyalUi.Art("Trade"), m.items.emptyTitle, m.items.emptyWords, 40f, 140f, w - 80f, h - 190f);
        else box.List("picker", m.items.items, 40f, 140f, w - 80f, h - 184f, 62f);
    }
}
