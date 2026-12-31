using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>A question in the middle of the screen: what is about to happen, what it changes, yes or no.</summary>
public static class RoyalQuestion
{
    public static void Draw(RoyalScreen screen, string title, string words, Sprite icon, IReadOnlyList<RoyalFact> lines, RoyalAction yes, RoyalAction no)
    {
        const float w = 700f, edge = 48f;
        RoyalArea page = screen.Begin(), box = page.Area((page.W - w) * 0.5f, 0f, w, 100f, "Question");
        var pane = box.Picture("Dialog", 0f, 0f, w, 100f, RoyalUi.Art("Dialog"), Color.white, true);
        pane.raycastTarget = true;
        float y = 34f;
        if (icon != null) { box.Medallion(icon, (w - 92f) * 0.5f, y, 92f); y += 100f; }
        y += box.Paragraph(title, edge, y, w - edge * 2f, 27f, RoyalTone.Gold, 0f, RoyalUi.Title, TextAlignmentOptions.Top) + 8f;
        box.Divider(y + 6f, edge, w - edge * 2f);
        y += 24f;
        y += box.Paragraph(words, edge, y, w - edge * 2f, 19f, RoyalTone.Plain, 220f, null, TextAlignmentOptions.Top) + 12f;
        if (lines != null && lines.Count > 0)
        {
            float room = Mathf.Min(lines.Count * 30f, 300f);
            RoyalArea sheet = box.Scroll("question", edge, y, w - edge * 2f, room);
            sheet.Fit(sheet.Facts(lines, 0f, 0f, sheet.W));
            y += room + 14f;
        }
        box.Buttons(new[] { no, yes }, edge, y + 8f, w - edge * 2f, 58f, 2, 20f);
        y += 58f + 46f;
        pane.rectTransform.sizeDelta = box.Rect.sizeDelta = new Vector2(w, y);
        box.Rect.anchoredPosition = new Vector2((page.W - w) * 0.5f, -Mathf.Max(20f, (page.H - y) * 0.45f));
    }
}
