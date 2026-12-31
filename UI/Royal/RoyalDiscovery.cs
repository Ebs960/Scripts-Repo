using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>What the window about a new technology or culture shows.</summary>
public sealed class RoyalDiscovery
{
    public Sprite icon;
    public string kind, name, words, source;
    public List<RoyalItem> unlocks = new List<RoyalItem>();
    /// <summary>What it changes; the pictures belong to the lines of the same number.</summary>
    public List<string> effects = new List<string>();
    public List<Sprite> effectIcons = new List<Sprite>();
    public Action openTree, close;
    public string treeLabel;
}

/// <summary>A new technology or culture: its picture and words, what can be made from now on and what it improves.</summary>
public static class RoyalDiscoveryPage
{
    public const float Width = 720f;
    private const float Edge = 44f, Tile = 104f, TileHeight = 116f, Gap = 10f;
    private const int PerRow = 5, MostTiles = 10, MostEffects = 10;

    /// <summary>Draws the window and returns its frame, for instance to see whether the mouse is over it.</summary>
    public static RectTransform Draw(RoyalScreen screen, RoyalDiscovery m)
    {
        RoyalArea page = screen.Begin(), box = page.Area((page.W - Width) * 0.5f, 0f, Width, 100f, "Discovery");
        var pane = box.Picture("Dialog", 0f, 0f, Width, 100f, RoyalUi.Art("Dialog"), Color.white, true);
        pane.raycastTarget = true;
        const float room = Width - Edge * 2f;
        box.Picture("Glow", Width * 0.5f - 150f, 6f, 300f, 230f, RoyalUi.Art("Glow"), new Color(1f, 0.78f, 0.36f, 0.30f), false);
        float y = 40f;
        box.Text((m.kind ?? string.Empty).ToUpperInvariant(), Edge, y, room, 24f, 17f, RoyalUi.Soft, RoyalUi.Strong, TextAlignmentOptions.Center);
        y += 28f;
        box.Medallion(m.icon != null ? m.icon : RoyalUi.Art("Star"), (Width - 128f) * 0.5f, y, 128f);
        y += 132f;
        box.Text(m.name, Edge, y, room, 46f, 35f, RoyalUi.Gold, RoyalUi.Title, TextAlignmentOptions.Center);
        y += 56f;
        box.Divider(y, Edge, room);
        y += 18f;
        if (!string.IsNullOrWhiteSpace(m.words))
        {
            y += box.Paragraph(m.words, Edge + 40f, y, room - 80f, 20f, RoyalTone.Plain, 190f, null, TextAlignmentOptions.Top) + 4f;
            if (!string.IsNullOrWhiteSpace(m.source)) { box.Text(m.source, Edge, y, room, 24f, 17f, RoyalUi.Soft, RoyalUi.Body, TextAlignmentOptions.Center); y += 26f; }
            y += 12f;
        }

        if (m.unlocks.Count > 0)
        {
            y = Heading(box, "Unlocked", y, room);
            int shown = m.unlocks.Count > MostTiles ? MostTiles - 1 : m.unlocks.Count, tiles = m.unlocks.Count > MostTiles ? MostTiles : shown;
            for (int i = 0; i < tiles; i++)
            {
                int row = i / PerRow, inRow = Mathf.Min(PerRow, tiles - row * PerRow);
                float x = (Width - inRow * Tile - (inRow - 1) * Gap) * 0.5f + i % PerRow * (Tile + Gap), top = y + row * (TileHeight + Gap);
                if (i < shown) Unlock(box, m.unlocks[i], x, top);
                else
                {
                    var rest = new List<string>();
                    for (int k = shown; k < m.unlocks.Count; k++) rest.Add(m.unlocks[k].title);
                    Unlock(box, new RoyalItem { title = $"{rest.Count} more", tip = string.Join("\n", rest) }, x, top);
                }
            }
            y += (tiles + PerRow - 1) / PerRow * (TileHeight + Gap) + 8f;
        }

        if (m.effects.Count > 0)
        {
            y = Heading(box, "Effects", y, room);
            int count = Mathf.Min(MostEffects, m.effects.Count), longest = 0;
            for (int i = 0; i < count; i++) longest = Mathf.Max(longest, (m.effects[i] ?? string.Empty).Length);
            int columns = count > 1 && longest <= 30 ? 2 : 1;
            float each = columns == 2 ? (room - 16f) * 0.5f : room;
            for (int i = 0; i < count; i++)
            {
                // An odd last line stands in the middle.
                bool alone = columns == 2 && i == count - 1 && count % 2 == 1;
                float x = alone ? (Width - each) * 0.5f : Edge + i % columns * (each + 16f), top = y + i / columns * 42f;
                box.Picture("Line", x, top, each, 38f, RoyalUi.Art("Slot"), new Color(1f, 1f, 1f, 0.75f), true);
                Sprite icon = i < m.effectIcons.Count ? m.effectIcons[i] : null;
                box.Icon(icon != null ? icon : RoyalUi.Art("Star"), x + 10f, top + 5f, 28f);
                box.Text(i == count - 1 && m.effects.Count > count ? $"and {m.effects.Count - count + 1} more" : m.effects[i], x + 48f, top, each - 60f, 37f, 18f, RoyalUi.Parchment, RoyalUi.Strong);
            }
            y += (count + columns - 1) / columns * 42f + 6f;
        }

        y += 10f;
        var actions = new List<RoyalAction>();
        if (m.openTree != null) actions.Add(new RoyalAction(m.treeLabel ?? "Open Tree", m.openTree));
        actions.Add(new RoyalAction("Continue", m.close, RoyalStyle.Gold));
        float wide = actions.Count == 1 ? 260f : room;
        box.Buttons(actions, (Width - wide) * 0.5f, y, wide, 54f, actions.Count, 20f);
        y += 54f + 42f;
        pane.rectTransform.sizeDelta = box.Rect.sizeDelta = new Vector2(Width, y);
        // Tall windows shrink a little so that the buttons stay on the screen.
        float fit = Mathf.Min(1f, (page.H - 40f) / y);
        box.Rect.localScale = new Vector3(fit, fit, 1f);
        box.Rect.anchoredPosition = new Vector2((page.W - Width * fit) * 0.5f, -Mathf.Max(20f, (page.H - y * fit) * 0.42f));
        return box.Rect;
    }

    private static float Heading(RoyalArea box, string words, float y, float room)
    {
        const float half = 74f;
        box.Text(words.ToUpperInvariant(), Edge, y, room, 24f, 16f, RoyalUi.Gold, RoyalUi.Strong, TextAlignmentOptions.Center);
        var line = new Color(0.9f, 0.7f, 0.35f, 0.38f);
        box.Picture("Line", Edge, y + 12f, room * 0.5f - half, 1.5f, null, line, false);
        box.Picture("Line", Edge + room * 0.5f + half, y + 12f, room * 0.5f - half, 1.5f, null, line, false);
        return y + 34f;
    }

    private static void Unlock(RoyalArea box, RoyalItem item, float x, float y)
    {
        var face = box.Picture(item.title ?? "Unlock", x, y, Tile, TileHeight, RoyalUi.Art("Row"), Color.white, true);
        box.Press(face, null, item.title, string.IsNullOrWhiteSpace(item.tip) ? item.detail : item.tip);
        box.Icon(item.icon != null ? item.icon : RoyalUi.Art("Star"), x + (Tile - 58f) * 0.5f, y + 9f, 58f);
        box.Text(item.title, x + 6f, y + 68f, Tile - 12f, 42f, 14f, RoyalUi.Parchment, RoyalUi.Strong, TextAlignmentOptions.Center, true);
    }
}
