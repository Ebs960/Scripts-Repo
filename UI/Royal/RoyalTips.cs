using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>One line of a tooltip. A line with a page of its own opens a second tooltip when the mouse rests on it.</summary>
public sealed class TipLine
{
    public string text, value;
    public Sprite icon;
    public RoyalTone tone = RoyalTone.Plain, valueTone = RoyalTone.Plain;
    public bool header, paragraph;
    public Func<TipPage> more;
}

/// <summary>What a tooltip says: a title and lines below it.</summary>
public sealed class TipPage
{
    public string title, remark;
    public Sprite icon;
    public readonly List<TipLine> lines = new List<TipLine>();

    public TipPage(string title, Sprite icon = null, string remark = null) { this.title = title; this.icon = icon; this.remark = remark; }

    public TipPage Say(string words, RoyalTone tone = RoyalTone.Muted)
    {
        if (!string.IsNullOrWhiteSpace(words)) lines.Add(new TipLine { text = words.Trim(), tone = tone, paragraph = true });
        return this;
    }

    public TipPage Head(string words) { lines.Add(new TipLine { text = words, header = true }); return this; }

    public TipPage Line(string text, string value = null, RoyalTone valueTone = RoyalTone.Plain, Func<TipPage> more = null, Sprite icon = null, RoyalTone tone = RoyalTone.Plain)
    {
        lines.Add(new TipLine { text = text, value = value, valueTone = valueTone, more = more, icon = icon, tone = tone });
        return this;
    }

    /// <summary>A line with a number in green or red. Nothing for zero.</summary>
    public TipPage Sum(string text, int amount, Func<TipPage> more = null, Sprite icon = null) =>
        amount == 0 ? this : Line(text, RoyalUi.Signed(amount, "N0"), amount > 0 ? RoyalTone.Good : RoyalTone.Bad, more, icon);
}

/// <summary>Something on the screen that explains itself with a tooltip that can be locked.</summary>
public sealed class RoyalTipTarget : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    private Func<TipPage> page;

    public static void On(GameObject thing, Func<TipPage> page)
    {
        if (thing == null) return;
        if (!thing.TryGetComponent(out RoyalTipTarget target)) target = thing.AddComponent<RoyalTipTarget>();
        target.page = page;
    }

    public void OnPointerEnter(PointerEventData data) { if (page != null) RoyalTips.Over((RectTransform)transform, page); }
    public void OnPointerExit(PointerEventData data) => RoyalTips.Left((RectTransform)transform);
    private void OnDisable() => RoyalTips.Left((RectTransform)transform);
}

/// <summary>
/// Tooltips in the navy and gold of the other screens. One appears when the mouse rests on something and locks after a moment.
/// A locked one stays while the mouse is on it, and its lines marked with an arrow open further ones, as deep as there is
/// something to tell. It goes away when the mouse has left all of them.
/// </summary>
public sealed class RoyalTips : MonoBehaviour
{
    private sealed class Panel
    {
        public RectTransform rect, source;
        public Image rim, bar;
        public TextMeshProUGUI foot;
        public bool locked;
        public float held, away;
        public readonly List<(RectTransform row, Image light, TipLine line)> rows = new List<(RectTransform, Image, TipLine)>();
    }

    private const float Wide = 404f, Tallest = 640f, Edge = 18f, RowHeight = 27f, FootHeight = 30f;
    private const float AppearSeconds = 0.16f, LockSeconds = 0.8f, UnlockedGrace = 0.12f, LockedGrace = 0.4f;

    private static RoyalTips instance;
    private readonly List<Panel> panels = new List<Panel>();
    private RectTransform canvas, waiting;
    private Func<TipPage> waitingPage;
    private float waited;
    private int waitingLevel;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Forget() => instance = null;

    private static RoyalTips Instance
    {
        get
        {
            if (instance != null) return instance;
            var holder = new GameObject("Tooltips", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            holder.layer = LayerMask.NameToLayer("UI");
            var sheet = holder.GetComponent<Canvas>();
            sheet.renderMode = RenderMode.ScreenSpaceOverlay;
            sheet.sortingOrder = 29000;
            sheet.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;
            var scaler = holder.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            instance = holder.AddComponent<RoyalTips>();
            instance.canvas = (RectTransform)holder.transform;
            return instance;
        }
    }

    internal static void Over(RectTransform source, Func<TipPage> page)
    {
        RoyalTips tips = Instance;
        if (tips.panels.Count > 0 && tips.panels[0].source == source) return;
        tips.Await(source, page, 0);
    }

    internal static void Left(RectTransform source)
    {
        if (instance == null || instance.waiting != source) return;
        instance.waiting = null;
        instance.waitingPage = null;
    }

    public static void Close() { if (instance != null) instance.CloseFrom(0); }

    private void Await(RectTransform source, Func<TipPage> page, int level)
    {
        if (waiting == source) return;
        waiting = source;
        waitingPage = page;
        waitingLevel = level;
        waited = 0f;
    }

    private void Update()
    {
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        if (!UIPointerUtil.TryGetScreenPosition(out Vector2 mouse)) return;
        Watch(mouse, dt);
        if (waiting == null) return;
        if (!waiting.gameObject.activeInHierarchy) { waiting = null; return; }
        waited += dt;
        // Whoever goes from one thing to the next with a tooltip already open does not want to wait again. A locked one is only left on purpose.
        bool busy = waitingLevel == 0 && panels.Count > 0 && panels[0].locked;
        if (waited < (busy ? LockedGrace : AppearSeconds)) return;
        TipPage page = waitingPage();
        RectTransform source = waiting;
        int level = waitingLevel;
        waiting = null;
        waitingPage = null;
        CloseFrom(level);
        if (page != null) panels.Add(Draw(page, source, level));
    }

    private void Watch(Vector2 mouse, float dt)
    {
        int deepest = -1;
        for (int i = 0; i < panels.Count; i++) if (Contains(panels[i].rect, mouse)) deepest = i;
        for (int i = 0; i < panels.Count; i++)
        {
            Panel panel = panels[i];
            bool gone = panel.source == null || !panel.source.gameObject.activeInHierarchy;
            bool inside = deepest >= i, onSource = !gone && deepest < i && Contains(panel.source, mouse);
            panel.away = inside || onSource ? 0f : panel.away + dt;
            if (gone || panel.away > (panel.locked ? LockedGrace : UnlockedGrace)) { CloseFrom(i); break; }
            if (!panel.locked && (inside || onSource))
            {
                panel.held += inside ? dt * 3f : dt;
                if (panel.bar != null) panel.bar.rectTransform.sizeDelta = new Vector2((Wide - Edge * 2f) * Mathf.Clamp01(panel.held / LockSeconds), 2f);
                if (panel.held >= LockSeconds) Lock(panel, true);
            }
        }

        RectTransform row = null;
        for (int i = 0; i < panels.Count; i++)
            foreach (var entry in panels[i].rows)
            {
                bool over = i == deepest && Contains(entry.row, mouse) && InView(entry.row, panels[i].rect);
                bool open = panels.Count > i + 1 && panels[i + 1].source == entry.row;
                if (entry.light != null) entry.light.color = new Color(1f, 0.86f, 0.52f, over || open ? 0.16f : 0f);
                if (!over || entry.line.more == null || !panels[i].locked) continue;
                row = entry.row;
                if (!open) Await(entry.row, entry.line.more, i + 1);
            }
        if (waiting != null && waitingLevel > 0 && row != waiting) { waiting = null; waitingPage = null; }
    }

    private static bool Contains(RectTransform rect, Vector2 mouse)
    {
        if (rect == null) return false;
        Canvas sheet = rect.GetComponentInParent<Canvas>();
        Camera camera = sheet == null ? null : sheet.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : sheet.rootCanvas.worldCamera;
        return RectTransformUtility.RectangleContainsScreenPoint(rect, mouse, camera);
    }

    private static readonly Vector3[] Corners = new Vector3[4];

    // Rows scrolled out of a long tooltip do not answer.
    private static bool InView(RectTransform row, RectTransform panel)
    {
        row.GetWorldCorners(Corners);
        float middle = (Corners[0].y + Corners[1].y) * 0.5f;
        panel.GetWorldCorners(Corners);
        return middle > Corners[0].y && middle < Corners[1].y;
    }

    private void CloseFrom(int level)
    {
        for (int i = panels.Count - 1; i >= level; i--)
        {
            if (panels[i].rect != null) Destroy(panels[i].rect.gameObject);
            panels.RemoveAt(i);
        }
    }

    private static void Lock(Panel panel, bool now)
    {
        panel.locked = now;
        panel.rim.color = now ? new Color(0.97f, 0.80f, 0.45f) : new Color(0.50f, 0.42f, 0.26f);
        bool deeper = panel.rows.Exists(x => x.line.more != null);
        panel.foot.text = !now ? "Hold still to lock" : deeper ? "Locked. Rest on a line with an arrow for more." : "Locked";
        panel.foot.color = now ? RoyalUi.Gold : RoyalUi.Dim;
        if (now && panel.bar != null) panel.bar.gameObject.SetActive(false);
    }

    private Panel Draw(TipPage page, RectTransform source, int level)
    {
        var panel = new Panel { source = source };
        RectTransform box = panel.rect = RoyalArea.Box("Tooltip " + level, canvas);
        panel.rim = Fill(box, "Rim", new Color(0.5f, 0.42f, 0.26f), 0f);
        panel.rim.raycastTarget = true;
        Fill(box, "Back", new Color(0.030f, 0.060f, 0.115f, 1f), 1.5f);
        Image pane = Fill(box, "Pane", Color.white, 1.5f);
        pane.sprite = RoyalUi.Art("Card Dark");
        pane.type = Image.Type.Sliced;

        var head = new RoyalArea(null, box, Wide, Tallest);
        float left = Edge, y = 13f;
        if (page.icon != null) { head.Icon(page.icon, Edge - 2f, y, 36f); left += 44f; }
        bool remarked = !string.IsNullOrEmpty(page.remark);
        head.Text(page.title, left, y - 2f, Wide - left - Edge, remarked ? 26f : 40f, 22f, RoyalUi.Gold, RoyalUi.Title);
        if (remarked) head.Text(page.remark, left, y + 23f, Wide - left - Edge, 18f, 15f, RoyalUi.Soft, RoyalUi.Body);
        y += 44f;
        head.Picture("Line", Edge, y, Wide - Edge * 2f, 1.5f, null, new Color(0.9f, 0.7f, 0.35f, 0.38f), false);
        y += 8f;

        RectTransform view = RoyalArea.Box("View", box), content = RoyalArea.Box("Content", view);
        var list = new RoyalArea(null, content, Wide, 0f);
        float at = 0f;
        foreach (TipLine line in page.lines) at += DrawLine(list, line, at, panel);
        at += 4f;
        float room = Mathf.Min(at, Tallest - y - FootHeight);
        RoyalArea.Place(view, 0f, y, Wide, room);
        RoyalArea.Place(content, 0f, 0f, Wide, at);
        if (at > room + 1f)
        {
            view.gameObject.AddComponent<RectMask2D>();
            var scroll = view.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = view;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30f;
            var ground = view.gameObject.AddComponent<Image>(); // the wheel works between the lines too
            ground.color = Color.clear;
        }
        y += room;
        panel.bar = head.Picture("Hold", Edge, y + 2f, 0f, 2f, null, new Color(0.97f, 0.80f, 0.45f, 0.85f), false);
        panel.foot = head.Text(string.Empty, Edge, y + 5f, Wide - Edge * 2f, 20f, 14f, RoyalUi.Dim, RoyalUi.Body);
        Lock(panel, false);
        Settle(box, source, level, y + FootHeight);
        return panel;
    }

    private static float DrawLine(RoyalArea list, TipLine line, float y, Panel panel)
    {
        float width = list.W - Edge * 2f;
        if (line.paragraph) return list.Paragraph(line.text, Edge, y + 2f, width, 16f, line.tone) + 8f;
        if (line.header)
        {
            float gap = y > 0f ? 8f : 0f;
            list.Text(line.text.ToUpperInvariant(), Edge, y + gap, width, 22f, 14f, RoyalUi.Gold, RoyalUi.Strong);
            return gap + 24f;
        }
        Image light = list.Picture("Row", Edge - 8f, y, width + 16f, RowHeight, null, Color.clear, false);
        float left = Edge, right = list.W - Edge;
        if (line.icon != null) { list.Icon(line.icon, Edge, y + 2f, RowHeight - 4f); left += RowHeight + 2f; }
        if (line.more != null) list.Text("›", right - 10f, y - 2f, 12f, RowHeight, 21f, RoyalUi.Gold, RoyalUi.Strong, TextAlignmentOptions.MidlineRight);
        right -= 16f;
        float wide = string.IsNullOrEmpty(line.value) ? 0f : Mathf.Min(width * 0.6f, 14f + line.value.Length * 9f);
        if (wide > 0f) list.Text(line.value, right - wide, y, wide, RowHeight, 17f, RoyalUi.Of(line.valueTone), RoyalUi.Strong, TextAlignmentOptions.MidlineRight);
        list.Text(line.text, left, y, right - wide - 6f - left, RowHeight, 17f, RoyalUi.Of(line.tone), RoyalUi.Body);
        panel.rows.Add((light.rectTransform, light, line));
        return RowHeight;
    }

    private static Image Fill(RectTransform box, string name, Color color, float inset)
    {
        var image = RoyalArea.Box(name, box).gameObject.AddComponent<Image>();
        image.rectTransform.anchorMin = Vector2.zero;
        image.rectTransform.anchorMax = Vector2.one;
        image.rectTransform.offsetMin = Vector2.one * inset;
        image.rectTransform.offsetMax = Vector2.one * -inset;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    // Below what it explains, the next ones beside the line they belong to, and always on the screen.
    private void Settle(RectTransform box, RectTransform source, int level, float height)
    {
        Canvas sheet = source.GetComponentInParent<Canvas>();
        Camera camera = sheet == null || sheet.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : sheet.rootCanvas.worldCamera;
        source.GetWorldCorners(Corners);
        Vector2 low = ToCanvas(RectTransformUtility.WorldToScreenPoint(camera, Corners[0])), high = ToCanvas(RectTransformUtility.WorldToScreenPoint(camera, Corners[2]));
        Rect screen = canvas.rect;
        float x, top;
        if (level == 0)
        {
            x = low.x - 10f;
            top = low.y - 2f;
            if (top - height < screen.yMin + 8f && high.y + height < screen.yMax) top = high.y + height + 2f; // above it when there is no room below
        }
        else
        {
            x = high.x + 6f;
            top = high.y + 52f;
            if (x + Wide > screen.xMax - 8f) x = low.x - Wide - 6f;
        }
        x = Mathf.Clamp(x, screen.xMin + 8f, screen.xMax - Wide - 8f);
        top = Mathf.Clamp(top, screen.yMin + height + 8f, screen.yMax - 8f);
        box.anchorMin = box.anchorMax = new Vector2(0.5f, 0.5f);
        box.pivot = new Vector2(0f, 1f);
        box.sizeDelta = new Vector2(Wide, height);
        box.anchoredPosition = new Vector2(x, top);
    }

    private Vector2 ToCanvas(Vector2 screenPoint)
    {
        RectTransformUtility.ScreenPointToLocalPointInRectangle(canvas, screenPoint, null, out Vector2 local);
        return local;
    }
}
