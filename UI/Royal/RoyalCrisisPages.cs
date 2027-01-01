using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>News of a crisis or a mission: a picture, what happens, perhaps a reward, and one button.</summary>
public sealed class RoyalNews
{
    public string title, kind, words, button = "Continue";
    public RoyalTone tone = RoyalTone.Muted;
    public Sprite picture, emblem, rewardIcon;
    public string rewardName, rewardWords;
    /// <summary>A second button beside the one that closes the window.</summary>
    public RoyalAction extra;
    public Action close;
}

/// <summary>One mission, oath or answer that can be chosen.</summary>
public sealed class RoyalChoice
{
    public string name, words, remark, button = "Choose";
    public RoyalTone remarkTone = RoyalTone.Gold;
    public Sprite picture;
    public List<string> goals = new List<string>(), rules = new List<string>();
    public string rewardName, rewardWords;
    public Sprite rewardIcon;
    public bool open = true;
    public Action choose;
}

/// <summary>One step of a mission.</summary>
public sealed class RoyalGoal
{
    public string name, words, progress;
    public float part;
    public bool done, current;
}

public sealed class RoyalCrisisModel
{
    public string name, phase, story;
    public Sprite picture, emblem;
    public RoyalFact[] chips = Array.Empty<RoyalFact>();
    public List<string> effects = new List<string>();
    public bool hasMission;
    public string missionName, missionWords, rewardName, rewardWords;
    public Sprite missionPicture, rewardIcon;
    public List<RoyalGoal> goals = new List<RoyalGoal>();
    public RoyalAction extra;
    public Action close;
}

/// <summary>The windows of crises and missions, laid out on a whole screen of 1920 x 1080.</summary>
public static class RoyalCrisisPages
{
    /// <summary>The frame and title band all large windows share. Returns the space below the band.</summary>
    private static RoyalArea Frame(RoyalScreen screen, float w, float h, Sprite emblem, string title, string under, RoyalTone tone, Action close, params RoyalFact[] chips)
    {
        RoyalArea page = screen.Begin(), box = page.Area((page.W - w) * 0.5f, (page.H - h) * 0.5f, w, h, "Window");
        box.Picture("Window", 0f, 0f, w, h, RoyalUi.Art("Window"), Color.white, true).raycastTarget = true;
        box.Picture("Band", 14f, 14f, w - 28f, 84f, RoyalUi.Art("Card Dark"), Color.white, true);
        box.Medallion(emblem != null ? emblem : RoyalUi.Art("Crisis"), 26f, 6f, 100f);
        bool two = !string.IsNullOrEmpty(under);
        float right = w - 30f;
        if (close != null) { box.IconButton(RoyalUi.Art("Close"), right - 56f, 28f, 56f, close, null); right -= 76f; }
        for (int i = chips.Length - 1; i >= 0; i--)
        {
            right -= 160f;
            box.Text(chips[i].label.ToUpperInvariant(), right, 27f, 160f, 20f, 15f, RoyalUi.Soft, RoyalUi.Strong, TextAlignmentOptions.Center);
            box.Text(chips[i].value, right, 46f, 160f, 34f, 25f, RoyalUi.Of(chips[i].tone), RoyalUi.Strong, TextAlignmentOptions.Center);
            box.Picture("Line", right, 32f, 1.5f, 48f, null, new Color(0.9f, 0.7f, 0.35f, 0.35f), false);
        }
        box.Text(title, 142f, two ? 20f : 28f, right - 160f, two ? 46f : 56f, 36f, RoyalUi.Gold, RoyalUi.Title);
        if (two) box.Text(under, 144f, 63f, right - 160f, 26f, 19f, RoyalUi.Of(tone), RoyalUi.Strong);
        return box.Area(26f, 112f, w - 52f, h - 138f);
    }

    /// <summary>A picture that fills its place without being squeezed; what does not fit is cut off.</summary>
    private static void Cover(RoyalArea area, Sprite sprite, float x, float y, float w, float h)
    {
        area.Picture("Back", x, y, w, h, RoyalUi.Art("Card Dark"), Color.white, true);
        if (sprite == null) return;
        RoyalArea view = area.Area(x + 7f, y + 7f, w - 14f, h - 14f, "Picture");
        view.Rect.gameObject.AddComponent<RectMask2D>();
        float wide = Mathf.Max(1f, sprite.rect.width), tall = Mathf.Max(1f, sprite.rect.height), scale = Mathf.Max(view.W / wide, view.H / tall);
        view.Picture("Art", (view.W - wide * scale) * 0.5f, (view.H - tall * scale) * 0.4f, wide * scale, tall * scale, sprite, Color.white, false);
    }

    private static float Reward(RoyalArea area, Sprite icon, string name, string words, float x, float y, float w, float h)
    {
        Image face = area.Picture("Reward", x, y, w, h, RoyalUi.Art("Row"), Color.white, true);
        float size = Mathf.Min(h - 14f, w < 500f ? 56f : 70f);
        area.Medallion(icon != null ? icon : RoyalUi.Art("Victory"), x + 8f, y + (h - size) * 0.5f, size);
        float left = x + size + 20f, room = w - size - 34f;
        bool tall = h >= 84f && !string.IsNullOrWhiteSpace(words);
        area.Text("REWARD", left, y + 8f, room, 18f, 13f, RoyalUi.Soft, RoyalUi.Strong);
        area.Text(name, left, y + 25f, room, 28f, 19f, RoyalUi.Gold, RoyalUi.Title);
        if (tall) area.Paragraph(words, left, y + 52f, room, 16f, RoyalTone.Plain, h - 58f);
        else area.Press(face, null, name, words);
        return h;
    }

    // ---------------------------------------------------------------- news

    public static void News(RoyalScreen screen, RoyalNews m)
    {
        bool reward = !string.IsNullOrWhiteSpace(m.rewardName) || !string.IsNullOrWhiteSpace(m.rewardWords);
        float w = m.picture != null ? 1220f : 860f, h = reward ? 740f : 660f;
        RoyalArea body = Frame(screen, w, h, m.emblem, m.title, m.kind, m.tone, null);
        float foot = 74f, room = body.H - foot, left = 0f;
        if (m.picture != null) { Cover(body, m.picture, 0f, 0f, 470f, room); left = 486f; }
        float below = reward ? 126f : 0f;
        RoyalArea card = body.Card(left, 0f, body.W - left, room - (reward ? below + 12f : 0f));
        RoyalArea sheet = card.Scroll("news", 4f, 2f, card.W - 4f, card.H - 4f);
        sheet.Fit(sheet.Paragraph(m.words, 0f, 0f, sheet.W - 6f, 21f) + 4f);
        if (reward) Reward(body, m.rewardIcon, string.IsNullOrWhiteSpace(m.rewardName) ? "Legacy" : m.rewardName, m.rewardWords, left, room - below, body.W - left, below);
        body.Button(new RoyalAction(m.button, m.close, RoyalStyle.Gold), body.W - 300f, body.H - 58f, 300f, 58f, 22f);
        if (m.extra != null) body.Button(m.extra, body.W - 300f - 276f, body.H - 58f, 260f, 58f, 20f);
    }

    // ---------------------------------------------------------------- choosing

    public static void Choose(RoyalScreen screen, string title, string under, Sprite emblem, IReadOnlyList<RoyalChoice> choices)
    {
        int count = Mathf.Max(1, choices.Count);
        bool pictures = false, missions = false;
        foreach (RoyalChoice c in choices) { pictures |= c.picture != null; missions |= c.goals.Count + c.rules.Count > 0 || !string.IsNullOrEmpty(c.rewardName); }
        const float gap = 16f;
        float each = count >= 4 ? 412f : count == 3 ? 460f : 540f;
        float w = Mathf.Max(900f, count * each + (count - 1) * gap + 52f), h = missions ? 980f : pictures ? 760f : 470f;
        RoyalArea body = Frame(screen, w, h, emblem, title, under, RoyalTone.Muted, null);
        float x = (body.W - count * each - (count - 1) * gap) * 0.5f;
        for (int i = 0; i < choices.Count; i++) Choice(body, choices[i], "choice" + i, x + i * (each + gap), each, body.H, pictures);
    }

    private static void Choice(RoyalArea body, RoyalChoice c, string key, float x, float w, float h, bool pictures)
    {
        RoyalArea card = body.Area(x, 0f, w, h, c.name ?? "Choice");
        card.Picture("Pane", 0f, 0f, w, h, RoyalUi.Art("Card"), Color.white, true);
        const float edge = 20f;
        float room = w - edge * 2f, y = 16f;
        if (pictures) { Cover(card, c.picture, 10f, 10f, w - 20f, 190f); y = 210f; }
        card.Text(c.name, edge, y, room, 38f, 25f, c.open ? RoyalUi.Gold : RoyalUi.Dim, RoyalUi.Title, TextAlignmentOptions.Center);
        y += 42f;
        card.Divider(y + 4f, edge, room);
        y += 20f;

        float foot = h - 74f;
        card.Button(new RoyalAction(c.button, c.choose, RoyalStyle.Gold, c.open, c.open ? null : c.remark), edge, foot, room, 54f, 20f);
        if (!string.IsNullOrWhiteSpace(c.remark))
        {
            float tall = Mathf.Min(64f, 20f * Mathf.Ceil(c.remark.Length * 8.2f / (room - 32f)) + 8f);
            foot -= tall + 6f;
            card.Icon(RoyalUi.Art(c.open ? "Alert" : "Lock"), edge, foot + 2f, 24f);
            card.Paragraph(c.remark, edge + 32f, foot + 3f, room - 32f, 16f, c.open ? c.remarkTone : RoyalTone.Bad, tall);
        }
        if (!string.IsNullOrEmpty(c.rewardName)) { float tall = string.IsNullOrWhiteSpace(c.rewardWords) ? 64f : 130f; foot -= tall + 8f; Reward(card, c.rewardIcon, c.rewardName, c.rewardWords, edge - 6f, foot, room + 12f, tall); foot -= 4f; }

        RoyalArea sheet = card.Scroll(key, edge, y, room + 8f, foot - y - 6f);
        float at = sheet.Paragraph(c.words, 0f, 0f, sheet.W - 4f, 18f) + 12f;
        at = Lines(sheet, "Goals", "Star", c.goals, at);
        at = Lines(sheet, "Conditions", "Alert", c.rules, at);
        sheet.Fit(at);
    }

    private static float Lines(RoyalArea sheet, string title, string icon, List<string> lines, float y)
    {
        if (lines.Count == 0) return y;
        sheet.Text(title.ToUpperInvariant(), 0f, y, sheet.W, 22f, 14f, RoyalUi.Gold, RoyalUi.Strong);
        y += 25f;
        foreach (string line in lines)
        {
            sheet.Icon(RoyalUi.Art(icon), 0f, y + 3f, 17f);
            y += sheet.Paragraph(line, 26f, y, sheet.W - 32f, 17f) + 6f;
        }
        return y + 6f;
    }

    // ---------------------------------------------------------------- the crisis and how the mission goes

    public static void Crisis(RoyalScreen screen, RoyalCrisisModel m)
    {
        const float w = 1400f, h = 820f, gap = 16f;
        RoyalArea body = Frame(screen, w, h, m.emblem, m.name, m.phase, RoyalTone.Bad, m.close, m.chips);
        const float side = 500f;
        // What goes on in the world
        Cover(body, m.picture, 0f, 0f, side, 220f);
        float effects = m.effects.Count == 0 ? 0f : Mathf.Min(7, m.effects.Count) * 30f + 84f;
        RoyalArea story = body.Card(0f, 232f, side, body.H - 232f - (effects > 0f ? effects + gap : 0f));
        RoyalArea words = story.Scroll("story", 0f, 0f, story.W, story.H);
        words.Fit(words.Paragraph(m.story, 0f, 0f, words.W - 4f, 18f) + 4f);
        if (effects > 0f)
        {
            RoyalArea card = body.Card(0f, body.H - effects, side, effects, "What it does", RoyalUi.Art("Alert"));
            for (int i = 0; i < m.effects.Count && i < 7; i++) { card.Icon(RoyalUi.Art("Dot"), 2f, i * 30f + 11f, 8f); card.Text(m.effects[i], 20f, i * 30f, card.W - 20f, 30f, 18f, RoyalUi.Parchment); }
        }

        // What we do about it
        RoyalArea pane = body.Card(side + gap, 0f, body.W - side - gap, body.H);
        if (!m.hasMission) { pane.Empty(RoyalUi.Art("Star"), "No mission", "You took on no mission for this crisis. See it through as well as you can."); return; }
        float y = 0f, textLeft = 0f;
        if (m.missionPicture != null) { Cover(pane, m.missionPicture, -6f, -4f, 190f, 170f); textLeft = 202f; }
        pane.Text("YOUR MISSION", textLeft, 0f, pane.W - textLeft, 20f, 14f, RoyalUi.Soft, RoyalUi.Strong);
        pane.Text(m.missionName, textLeft, 20f, pane.W - textLeft, 40f, 28f, RoyalUi.Gold, RoyalUi.Title);
        float tall = pane.Paragraph(m.missionWords, textLeft, 64f, pane.W - textLeft, 17f, RoyalTone.Plain, 104f);
        y = m.missionPicture != null ? 180f : 76f + tall;
        float foot = pane.H;
        if (m.extra != null) { foot -= 56f; pane.Button(m.extra, 0f, foot, pane.W, 52f, 19f); foot -= 8f; }
        if (!string.IsNullOrEmpty(m.rewardName)) { foot -= 92f; Reward(pane, m.rewardIcon, m.rewardName, m.rewardWords, 0f, foot, pane.W, 90f); foot -= 10f; }
        RoyalArea list = pane.Scroll("goals", 0f, y, pane.W, foot - y);
        float at = 0f;
        for (int i = 0; i < m.goals.Count; i++) at += Goal(list, m.goals[i], i + 1, at) + 8f;
        list.Fit(at);
    }

    private static float Goal(RoyalArea list, RoyalGoal g, int number, float y)
    {
        float h = string.IsNullOrWhiteSpace(g.words) ? 74f : 116f;
        list.Picture("Goal", 0f, y, list.W, h, RoyalUi.Art(g.current ? "Row Selected" : "Row"), Color.white, true);
        Color ink = g.done ? RoyalUi.Good : g.current ? RoyalUi.Gold : RoyalUi.Soft;
        list.Picture("Number", 12f, y + 12f, 42f, 42f, RoyalUi.Art("Medallion"), Color.white, false);
        list.Text(number.ToString(), 12f, y + 12f, 42f, 42f, 19f, ink, RoyalUi.Title, TextAlignmentOptions.Center);
        list.Text(g.name, 66f, y + 9f, list.W - 250f, 30f, 20f, g.current ? RoyalUi.Parchment : ink, RoyalUi.Strong);
        list.Text(g.done ? "Done" : g.current ? "Now" : "Later", list.W - 176f, y + 9f, 160f, 30f, 17f, ink, RoyalUi.Strong, TextAlignmentOptions.MidlineRight);
        float at = y + 40f;
        if (h > 80f) { list.Paragraph(g.words, 66f, at, list.W - 84f, 16f, RoyalTone.Muted, 40f); at += 42f; }
        list.Bar(66f, at, list.W - 82f, 22f, g.part, g.done ? RoyalUi.Good : RoyalUi.Gold, g.progress);
        return h;
    }

    // ---------------------------------------------------------------- what remains of past missions

    /// <summary>A small list at the edge of the map. Returns its height.</summary>
    public static float Legacies(RoyalScreen screen, string count, IReadOnlyList<RoyalItem> legacies)
    {
        const float w = 330f, each = 58f;
        int shown = Mathf.Min(6, legacies.Count);
        float h = 72f + shown * (each + 6f) + 8f;
        RoyalArea plate = screen.Begin().Area(0f, 0f, w, h, "Legacies");
        plate.Picture("Ground", 7f, 7f, w - 14f, h - 14f, null, new Color(0.012f, 0.04f, 0.10f, 0.94f), false).raycastTarget = true;
        plate.Picture("Pane", 0f, 0f, w, h, RoyalUi.Art("Card"), Color.white, true);
        plate.Icon(RoyalUi.Art("Victory"), 18f, 14f, 32f);
        plate.Text("Legacies", 58f, 12f, 160f, 36f, 22f, RoyalUi.Gold, RoyalUi.Title);
        plate.Text(count, w - 140f, 12f, 120f, 36f, 17f, RoyalUi.Soft, RoyalUi.Strong, TextAlignmentOptions.MidlineRight);
        plate.List("legacies", legacies, 16f, 58f, w - 32f, shown * (each + 6f) - 6f, each);
        return h;
    }
}
