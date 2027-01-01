using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

public enum RoyalTone { Plain, Muted, Gold, Good, Bad }
public enum RoyalStyle { Navy, Gold, Red, Green }

/// <summary>One line of a list: a picture, a name, a remark and what happens when it is clicked.</summary>
public sealed class RoyalItem
{
    public Sprite icon;
    public string title, detail, note, tip;
    public RoyalTone noteTone = RoyalTone.Muted, detailTone = RoyalTone.Muted;
    public bool selected, locked, warning, header;
    public float bar = -1f;
    public Color barColor = RoyalUi.Good;
    public Action click;
}

/// <summary>One line of facts: what it is, how much, and whether that is good news.</summary>
public struct RoyalFact
{
    public string label, value;
    /// <summary>Shown under the mouse where a screen offers it.</summary>
    public string tip;
    public RoyalTone tone;
    public RoyalFact(string label, string value, RoyalTone tone = RoyalTone.Plain, string tip = null) { this.label = label; this.value = value; this.tone = tone; this.tip = tip; }
}

/// <summary>A button: its name, its picture, and why it cannot be pressed when it cannot.</summary>
public sealed class RoyalAction
{
    public string label, why;
    public Sprite icon;
    public RoyalStyle style = RoyalStyle.Navy;
    public bool enabled = true;
    public Action click;
    public RoyalAction() { }
    public RoyalAction(string label, Action click, RoyalStyle style = RoyalStyle.Navy, bool enabled = true, string why = null, Sprite icon = null)
    { this.label = label; this.click = click; this.style = style; this.enabled = enabled; this.why = why; this.icon = icon; }
}

/// <summary>Colors, pictures and lettering shared by the navy and gold screens.</summary>
public static class RoyalUi
{
    public static readonly Color Parchment = new Color(0.97f, 0.94f, 0.85f), Soft = new Color(0.72f, 0.79f, 0.88f), Gold = new Color(0.97f, 0.80f, 0.45f),
        Good = new Color(0.52f, 0.88f, 0.55f), Bad = new Color(1.00f, 0.52f, 0.44f), Ink = new Color(0.16f, 0.09f, 0.02f),
        Sky = new Color(0.38f, 0.66f, 0.98f), Dim = new Color(0.45f, 0.52f, 0.62f);

    private static readonly Dictionary<string, Sprite> pictures = new Dictionary<string, Sprite>();
    private static RoyalUiFonts fonts;

    /// <summary>A picture from Resources/UI Kit, or from the icons of the main screen.</summary>
    public static Sprite Art(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (pictures.TryGetValue(name, out Sprite sprite) && sprite != null) return sprite;
        sprite = Resources.Load<Sprite>("UI Kit/" + name);
        if (sprite == null) sprite = Resources.Load<Sprite>("HUD Icons/" + name);
        pictures[name] = sprite;
        return sprite;
    }

    private static RoyalUiFonts Fonts => fonts != null ? fonts : fonts = Resources.Load<RoyalUiFonts>("UI Kit/Royal Fonts");
    public static TMP_FontAsset Title => Fonts != null && Fonts.title != null ? Fonts.title : MenuUiTypography.Heading();
    public static TMP_FontAsset Body => Fonts != null && Fonts.body != null ? Fonts.body : MenuUiTypography.Body();
    public static TMP_FontAsset Strong => Fonts != null && Fonts.strong != null ? Fonts.strong : MenuUiTypography.Body();

    public static Color Of(RoyalTone tone) => tone switch
    {
        RoyalTone.Good => Good, RoyalTone.Bad => Bad, RoyalTone.Gold => Gold, RoyalTone.Muted => Soft, _ => Parchment
    };

    public static string Signed(float value, string format = "0.#") => (value > 0f ? "+" : string.Empty) + value.ToString(format);
}

/// <summary>A window in the middle of the screen, drawn anew whenever its contents change. Laid out for 1920 x 1080 and scaled to fit.</summary>
public sealed class RoyalScreen
{
    public readonly RectTransform Host;
    public readonly float Width, Height;
    internal readonly Dictionary<string, float> scrolls = new Dictionary<string, float>();
    private readonly RectTransform stage;
    private RectTransform page;

    public bool Visible { get => Host.gameObject.activeSelf; set { if (Host.gameObject.activeSelf != value) Host.gameObject.SetActive(value); } }

    /// <param name="veil">How dark the game behind the window becomes, 0 to 1.</param>
    public RoyalScreen(string name, Transform parent, float width, float height, float veil = 0.72f)
    {
        Width = width; Height = height;
        Host = RoyalArea.Box(name, parent);
        Host.anchorMin = Vector2.zero; Host.anchorMax = Vector2.one; Host.offsetMin = Host.offsetMax = Vector2.zero;
        if (veil > 0f)
        {
            var shade = Host.gameObject.AddComponent<Image>();
            shade.color = new Color(0.005f, 0.012f, 0.03f, veil);
            shade.raycastTarget = true;
        }
        stage = RoyalArea.Box("Stage", Host);
        stage.sizeDelta = new Vector2(width, height);
        stage.gameObject.AddComponent<RoyalFit>();
        Host.SetAsLastSibling();
    }

    /// <summary>Stands in the lower left corner instead of the middle.</summary>
    public RectTransform ToCorner(float x, float y)
    {
        stage.anchorMin = stage.anchorMax = stage.pivot = Vector2.zero;
        stage.anchoredPosition = new Vector2(x, y);
        return stage;
    }

    /// <summary>Stands in the upper left corner instead of the middle.</summary>
    public void ToUpperLeft(float x, float y)
    {
        stage.anchorMin = stage.anchorMax = stage.pivot = new Vector2(0f, 1f);
        stage.anchoredPosition = new Vector2(x, -y);
    }

    /// <summary>A whole screen on a canvas of its own, above everything up to this order. Whoever asks for it destroys the parent of Host in the end.</summary>
    public static RoyalScreen Above(string name, int order, float veil)
    {
        var holder = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        holder.layer = LayerMask.NameToLayer("UI");
        var canvas = holder.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = order;
        canvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;
        var scaler = holder.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        return new RoyalScreen("Window", holder.transform, 1920f, 1080f, veil);
    }

    /// <summary>Removes what was drawn before and gives an empty sheet with the origin in the top left corner.</summary>
    public RoyalArea Begin()
    {
        if (page != null) { page.gameObject.SetActive(false); UnityEngine.Object.Destroy(page.gameObject); }
        page = RoyalArea.Box("Page", stage);
        var area = new RoyalArea(this, page, Width, Height);
        RoyalArea.Place(page, 0f, 0f, Width, Height);
        return area;
    }

    /// <summary>Window frame and the band with emblem, title and close button. Returns the space below the band.</summary>
    public RoyalArea Window(Sprite emblem, string title, string subtitle, Action close, params RoyalFact[] chips)
    {
        RoyalArea page = Begin();
        page.Picture("Window", 0f, 0f, Width, Height, RoyalUi.Art("Window"), Color.white, true).raycastTarget = true;
        page.Picture("Band", 14f, 14f, Width - 28f, 84f, RoyalUi.Art("Card Dark"), Color.white, true);
        page.Medallion(emblem, 26f, 6f, 100f);
        bool two = !string.IsNullOrEmpty(subtitle);
        page.Text(title, 142f, two ? 20f : 28f, 760f, two ? 46f : 56f, 38f, RoyalUi.Gold, RoyalUi.Title);
        if (two) page.Text(subtitle, 144f, 62f, 760f, 26f, 19f, RoyalUi.Soft, RoyalUi.Body);
        float right = Width - 30f;
        if (close != null) { page.IconButton(RoyalUi.Art("Close"), right - 56f, 28f, 56f, close, null); right -= 76f; }
        for (int i = chips.Length - 1; i >= 0; i--)
        {
            if (string.IsNullOrEmpty(chips[i].label)) continue;
            const float w = 176f;
            right -= w;
            page.Text(chips[i].label.ToUpperInvariant(), right, 27f, w, 20f, 15f, RoyalUi.Soft, RoyalUi.Strong, TextAlignmentOptions.Center);
            page.Text(chips[i].value, right, 46f, w, 34f, 25f, RoyalUi.Of(chips[i].tone), RoyalUi.Strong, TextAlignmentOptions.Center);
            page.Picture("Line", right, 32f, 1.5f, 48f, null, new Color(0.9f, 0.7f, 0.35f, 0.35f), false);
        }
        return page.Area(26f, 110f, Width - 52f, Height - 136f);
    }
}

/// <summary>Keeps a window laid out for 1920 x 1080 inside screens of any shape.</summary>
public sealed class RoyalFit : MonoBehaviour
{
    private void OnEnable() => Fit();
    private void Update() => Fit();

    private void Fit()
    {
        var parent = transform.parent as RectTransform;
        if (parent == null) return;
        Rect space = parent.rect;
        if (space.width < 1f || space.height < 1f) return;
        float scale = Mathf.Min(space.width / 1920f, space.height / 1080f);
        if (Mathf.Abs(transform.localScale.x - scale) > 0.0005f) transform.localScale = new Vector3(scale, scale, 1f);
    }
}

/// <summary>A rectangle to draw in. Positions count from its top left corner, x to the right and y down.</summary>
public sealed class RoyalArea
{
    public readonly RectTransform Rect;
    public readonly float W;
    public float H;
    private readonly RoyalScreen screen;

    public RoyalArea(RoyalScreen screen, RectTransform rect, float w, float h) { this.screen = screen; Rect = rect; W = w; H = h; }

    public static RectTransform Box(string name, Transform parent)
    {
        var box = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        box.gameObject.layer = parent.gameObject.layer;
        box.SetParent(parent, false);
        return box;
    }

    public static void Place(RectTransform rect, float x, float y, float w, float h)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(w, h);
    }

    public RoyalArea Area(float x, float y, float w, float h, string name = "Area")
    {
        RectTransform rect = Box(name, Rect);
        Place(rect, x, y, w, h);
        return new RoyalArea(screen, rect, w, h);
    }

    public Image Picture(string name, float x, float y, float w, float h, Sprite sprite, Color color, bool stretched, bool keepShape = false)
    {
        var image = Box(name, Rect).gameObject.AddComponent<Image>();
        Place(image.rectTransform, x, y, w, h);
        image.sprite = sprite;
        image.color = color;
        image.type = stretched ? Image.Type.Sliced : Image.Type.Simple;
        image.preserveAspect = keepShape;
        image.raycastTarget = false;
        return image;
    }

    public void Icon(Sprite sprite, float x, float y, float size, float strength = 1f)
    {
        if (sprite != null) Picture("Icon", x, y, size, size, sprite, new Color(1f, 1f, 1f, strength), false, true);
    }

    /// <summary>A round golden frame with a picture in it.</summary>
    public void Medallion(Sprite sprite, float x, float y, float size, float strength = 1f)
    {
        Picture("Medallion", x, y, size, size, RoyalUi.Art("Medallion"), Color.white, false);
        float inner = size * 0.58f, gap = (size - inner) * 0.5f;
        Icon(sprite, x + gap, y + gap, inner, strength);
    }

    public TextMeshProUGUI Text(string words, float x, float y, float w, float h, float size, Color color, TMP_FontAsset font = null,
        TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft, bool wrap = false)
    {
        var text = Box("Text", Rect).gameObject.AddComponent<TextMeshProUGUI>();
        Place(text.rectTransform, x, y, w, h);
        text.font = font != null ? font : RoyalUi.Body;
        text.fontSize = size;
        text.color = color;
        text.alignment = align;
        text.raycastTarget = false;
        text.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Ellipsis;
        if (!wrap) { text.enableAutoSizing = true; text.fontSizeMax = size; text.fontSizeMin = Mathf.Max(13f, size * 0.72f); }
        text.text = words ?? string.Empty;
        return text;
    }

    /// <summary>Running text from the top; returns how tall it became.</summary>
    public float Paragraph(string words, float x, float y, float w, float size = 18f, RoyalTone tone = RoyalTone.Plain, float most = 0f, TMP_FontAsset font = null,
        TextAlignmentOptions align = TextAlignmentOptions.TopLeft)
    {
        if (string.IsNullOrWhiteSpace(words)) return 0f;
        TextMeshProUGUI text = Text(words.Trim(), x, y, w, 10f, size, RoyalUi.Of(tone), font, align, true);
        float height = Mathf.Ceil(text.GetPreferredValues(text.text, w, 100000f).y) + 2f;
        if (most > 0f && height > most) height = most;
        text.rectTransform.sizeDelta = new Vector2(w, height);
        return height;
    }

    public void Divider(float y, float x = 0f, float w = 0f)
    {
        if (w <= 0f) w = W;
        float wide = Mathf.Min(w, 512f);
        Picture("Divider", x + (w - wide) * 0.5f, y - 9f, wide, 18f, RoyalUi.Art("Divider"), new Color(1f, 1f, 1f, 0.9f), false);
    }

    /// <summary>A pane with an optional heading. Returns the space inside it.</summary>
    public RoyalArea Card(float x, float y, float w, float h, string title = null, Sprite icon = null, string remark = null, bool dark = false)
    {
        RoyalArea card = Area(x, y, w, h, string.IsNullOrEmpty(title) ? "Card" : title);
        card.Picture("Pane", 0f, 0f, w, h, RoyalUi.Art(dark ? "Card Dark" : "Card"), Color.white, true);
        const float edge = 20f;
        if (string.IsNullOrEmpty(title)) return card.Area(edge, 18f, w - edge * 2f, h - 36f);
        float left = edge;
        if (icon != null) { card.Icon(icon, edge - 2f, 13f, 34f); left += 42f; }
        card.Text(title, left, 12f, w - left - edge - (remark != null ? 110f : 0f), 36f, 23f, RoyalUi.Gold, RoyalUi.Title);
        if (remark != null) card.Text(remark, w - edge - 200f, 14f, 200f, 34f, 18f, RoyalUi.Soft, RoyalUi.Strong, TextAlignmentOptions.MidlineRight);
        card.Picture("Line", edge, 51f, w - edge * 2f, 1.5f, null, new Color(0.9f, 0.7f, 0.35f, 0.38f), false);
        return card.Area(edge, 62f, w - edge * 2f, h - 80f);
    }

    private static void Tip(GameObject target, string title, string words)
    {
        if (!string.IsNullOrWhiteSpace(words)) target.AddComponent<SimpleTooltipTarget>().Bind(title, words);
    }

    private static Button MakeButton(Image face, Action click, bool enabled)
    {
        face.raycastTarget = true;
        var button = face.gameObject.AddComponent<Button>();
        button.targetGraphic = face;
        ColorBlock colors = button.colors;
        colors.normalColor = new Color(0.90f, 0.90f, 0.90f); colors.highlightedColor = Color.white; colors.selectedColor = colors.normalColor;
        colors.pressedColor = new Color(0.72f, 0.72f, 0.72f); colors.disabledColor = new Color(0.90f, 0.90f, 0.90f); colors.fadeDuration = 0.08f;
        button.colors = colors;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.interactable = enabled;
        if (click != null) button.onClick.AddListener(() => click());
        return button;
    }

    /// <summary>Lets a drawn picture be clicked, with an explanation under the mouse.</summary>
    public void Press(Image face, Action click, string title, string words)
    {
        if (click != null) MakeButton(face, click, true); else face.raycastTarget = true;
        Tip(face.gameObject, title, words);
    }

    /// <summary>An invisible spot that explains what is drawn there.</summary>
    public void Explain(string title, string words, float x, float y, float w, float h)
    {
        if (string.IsNullOrWhiteSpace(words)) return;
        Image spot = Picture("Explanation", x, y, w, h, null, new Color(0f, 0f, 0f, 0f), false);
        spot.raycastTarget = true;
        Tip(spot.gameObject, title, words);
    }

    public Button IconButton(Sprite sprite, float x, float y, float size, Action click, string tip)
    {
        Image face = Picture("Button", x, y, size, size, sprite, Color.white, false, true);
        Tip(face.gameObject, null, tip);
        return MakeButton(face, click, true);
    }

    public Button Button(RoyalAction action, float x, float y, float w, float h = 52f, float size = 20f)
    {
        string look = !action.enabled ? "Button Grey" : action.style == RoyalStyle.Gold ? "Button Gold" : action.style == RoyalStyle.Red ? "Button Red" : action.style == RoyalStyle.Green ? "Button Green" : "Button";
        Image face = Picture(action.label ?? "Button", x, y, w, h, RoyalUi.Art(look), Color.white, true);
        Button button = MakeButton(face, action.click, action.enabled);
        Tip(face.gameObject, action.label, action.why);
        var inside = new RoyalArea(screen, face.rectTransform, w, h);
        Color ink = !action.enabled ? RoyalUi.Dim : action.style == RoyalStyle.Gold ? RoyalUi.Ink : RoyalUi.Parchment;
        float left = 14f;
        if (action.icon != null) { float s = h * 0.62f; inside.Icon(action.icon, 14f, (h - s) * 0.5f, s, action.enabled ? 1f : 0.35f); left = 20f + s; }
        inside.Text(action.label, left, 1f, w - left - 14f, h - 2f, size, ink, RoyalUi.Title, action.icon != null ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.Center);
        return button;
    }

    /// <summary>A row of buttons of equal width.</summary>
    public void Buttons(IReadOnlyList<RoyalAction> actions, float x, float y, float w, float h = 52f, int perRow = 0, float size = 18f)
    {
        if (actions.Count == 0) return;
        if (perRow <= 0) perRow = actions.Count;
        const float gap = 10f;
        float each = (w - gap * (perRow - 1)) / perRow;
        for (int i = 0; i < actions.Count; i++) Button(actions[i], x + (i % perRow) * (each + gap), y + (i / perRow) * (h + gap), each, h, size);
    }

    /// <summary>The names of the pages of a screen; the open one is lit.</summary>
    public void Tabs(IReadOnlyList<RoyalItem> tabs, float y, float each = 0f)
    {
        const float gap = 6f;
        if (each <= 0f) each = (W - gap * (tabs.Count - 1)) / tabs.Count;
        for (int i = 0; i < tabs.Count; i++)
        {
            RoyalItem tab = tabs[i];
            Image face = Picture(tab.title, i * (each + gap), y, each, 52f, RoyalUi.Art(tab.selected ? "Tab On" : "Tab"), Color.white, true);
            MakeButton(face, tab.selected ? null : tab.click, true);
            Tip(face.gameObject, tab.title, tab.tip);
            var inside = new RoyalArea(screen, face.rectTransform, each, 52f);
            float wide = tab.icon != null ? 40f : 0f;
            inside.Icon(tab.icon, 14f, 10f, 32f, tab.selected ? 1f : 0.7f);
            inside.Text(tab.title, 12f + wide, 2f, each - 24f - wide, 48f, 19f, tab.selected ? RoyalUi.Gold : RoyalUi.Soft, RoyalUi.Title, wide > 0f ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.Center);
            if (tab.warning) inside.Icon(RoyalUi.Art("Alert"), each - 34f, 14f, 24f);
        }
    }

    public void Bar(float x, float y, float w, float h, float value, Color color, string words = null, float mark = -1f)
    {
        Picture("Bar", x, y, w, h, RoyalUi.Art("Bar"), Color.white, true);
        float room = w - 6f, length = Mathf.Clamp01(value) * room;
        if (length > 4f) Picture("Fill", x + 3f, y + 3f, length, h - 6f, RoyalUi.Art("Bar Fill"), color, length > 18f);
        if (mark >= 0f) Picture("Mark", x + 3f + Mathf.Clamp01(mark) * room - 1.5f, y - 3f, 3f, h + 6f, null, RoyalUi.Gold, false);
        if (words == null) return;
        float size = Mathf.Min(17f, h * 0.78f);
        for (int i = 0; i < 4; i++) Text(words, x + 8f + (i % 2 * 2 - 1) * 1.2f, y + (i / 2 * 2 - 1) * 1.2f, w - 16f, h, size, new Color(0f, 0.03f, 0.08f, 0.7f), RoyalUi.Strong, TextAlignmentOptions.Center);
        Text(words, x + 8f, y, w - 16f, h, size, Color.white, RoyalUi.Strong, TextAlignmentOptions.Center);
    }

    /// <summary>One line of a list.</summary>
    public void Row(RoyalItem item, float x, float y, float w, float h = 64f)
    {
        if (item.header) { Text(item.title.ToUpperInvariant(), x + 4f, y, w - 8f, h, 16f, RoyalUi.Gold, RoyalUi.Strong); return; }
        Image face = Picture(item.title ?? "Row", x, y, w, h, RoyalUi.Art(item.selected ? "Row Selected" : "Row"), Color.white, true);
        if (item.click != null) MakeButton(face, item.click, true); else if (!string.IsNullOrEmpty(item.tip)) face.raycastTarget = true;
        Tip(face.gameObject, item.title, item.tip);
        var inside = new RoyalArea(screen, face.rectTransform, w, h);
        float left = 16f, fade = item.locked ? 0.45f : 1f;
        if (item.icon != null) { float s = h - 18f; inside.Icon(item.icon, 11f, 9f, s, fade); left = s + 22f; }
        float right = 16f;
        if (item.warning) { inside.Icon(RoyalUi.Art("Alert"), w - 38f, (h - 24f) * 0.5f, 24f); right = 44f; }
        if (!string.IsNullOrEmpty(item.note))
        {
            float wide = Mathf.Min(w * 0.42f, 12f + item.note.Length * 9.6f);
            inside.Text(item.note, w - right - wide, 0f, wide, h, 17f, RoyalUi.Of(item.noteTone), RoyalUi.Strong, TextAlignmentOptions.MidlineRight);
            right += wide + 8f;
        }
        bool second = !string.IsNullOrEmpty(item.detail) || item.bar >= 0f;
        Color name = item.locked ? RoyalUi.Dim : item.selected ? RoyalUi.Gold : RoyalUi.Parchment;
        inside.Text(item.title, left, second ? h * 0.5f - 25f : 0f, w - left - right, second ? 27f : h, 19f, name, RoyalUi.Strong);
        if (item.bar >= 0f) inside.Bar(left, h * 0.5f + 7f, w - left - right, 14f, item.bar, item.barColor);
        else if (second) inside.Text(item.detail, left, h * 0.5f + 1f, w - left - right, 24f, 16f, RoyalUi.Of(item.detailTone), RoyalUi.Body);
    }

    /// <summary>A list that scrolls when it is too long; it remembers where it was under the given name.</summary>
    public void List(string key, IReadOnlyList<RoyalItem> items, float x, float y, float w, float h, float each = 64f, float gap = 6f)
    {
        float total = 0f;
        foreach (RoyalItem item in items) total += (item.header ? 30f : each) + gap;
        bool scrolls = total - gap > h + 0.5f;
        RoyalArea sheet = scrolls ? Scroll(key, x, y, w, h) : Area(x, y, w, h, key);
        float at = 0f;
        foreach (RoyalItem item in items) { float tall = item.header ? 30f : each; sheet.Row(item, 0f, at, sheet.W, tall); at += tall + gap; }
        if (scrolls) sheet.Fit(at - gap);
    }

    public RoyalArea Scroll(string key, float x, float y, float w, float h)
    {
        RectTransform window = Box(key, Rect);
        Place(window, x, y, w, h);
        var catcher = window.gameObject.AddComponent<Image>();
        catcher.color = new Color(0f, 0f, 0f, 0f);
        catcher.raycastTarget = true;
        window.gameObject.AddComponent<RectMask2D>();
        RectTransform sheet = Box("Sheet", window);
        Place(sheet, 0f, 0f, w - 16f, h);
        var scroll = window.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = window; scroll.content = sheet; scroll.horizontal = false; scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped; scroll.scrollSensitivity = 34f;
        var track = Picture("Track", x + w - 7f, y + 2f, 6f, h - 4f, null, new Color(1f, 1f, 1f, 0.07f), false);
        track.raycastTarget = true;
        Image handle = new RoyalArea(screen, track.rectTransform, 6f, h - 4f).Picture("Handle", 0f, 0f, 6f, 40f, null, new Color(0.93f, 0.73f, 0.36f, 0.85f), false);
        handle.raycastTarget = true;
        var bar = track.gameObject.AddComponent<Scrollbar>();
        bar.direction = Scrollbar.Direction.BottomToTop; bar.handleRect = handle.rectTransform; bar.targetGraphic = handle;
        handle.rectTransform.anchorMin = Vector2.zero; handle.rectTransform.anchorMax = Vector2.one; handle.rectTransform.offsetMin = handle.rectTransform.offsetMax = Vector2.zero;
        scroll.verticalScrollbar = bar;
        scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        return new RoyalArea(screen, sheet, w - 16f, h) { scrollKey = key };
    }

    private string scrollKey;

    /// <summary>Tells a scrolling sheet how tall its contents became.</summary>
    public void Fit(float height)
    {
        Rect.sizeDelta = new Vector2(W, Mathf.Max(height, H));
        if (scrollKey == null || screen == null) return;
        if (screen.scrolls.TryGetValue(scrollKey, out float at)) Rect.anchoredPosition = new Vector2(0f, Mathf.Clamp(at, 0f, Mathf.Max(0f, height - H)));
        string key = scrollKey;
        RectTransform sheet = Rect;
        sheet.parent.GetComponent<ScrollRect>().onValueChanged.AddListener(_ => screen.scrolls[key] = sheet.anchoredPosition.y);
        H = Mathf.Max(height, H);
    }

    /// <summary>Lines of facts in one or more columns; returns the height used.</summary>
    public float Facts(IReadOnlyList<RoyalFact> facts, float x, float y, float w, int columns = 1, float size = 18f, float line = 30f)
    {
        if (facts.Count == 0) return 0f;
        const float gutter = 30f;
        float each = (w - gutter * (columns - 1)) / columns;
        int rows = (facts.Count + columns - 1) / columns;
        for (int i = 0; i < facts.Count; i++)
        {
            float left = x + (i / rows) * (each + gutter), top = y + (i % rows) * line;
            bool alone = string.IsNullOrEmpty(facts[i].value);
            float share = alone ? each : each * 0.62f;
            Text(facts[i].label, left, top, share, line, size, alone ? RoyalUi.Of(facts[i].tone) : RoyalUi.Soft, RoyalUi.Body);
            if (!alone) Text(facts[i].value, left + each * 0.40f, top, each * 0.60f, line, size, RoyalUi.Of(facts[i].tone), RoyalUi.Strong, TextAlignmentOptions.MidlineRight);
            if (i % rows < rows - 1) Picture("Line", left, top + line - 1f, each, 1f, null, new Color(1f, 1f, 1f, 0.07f), false);
        }
        return rows * line;
    }

    /// <summary>What an empty pane says: what belongs here and how to get it.</summary>
    public void Empty(Sprite icon, string title, string words, float x = 0f, float y = 0f, float w = 0f, float h = 0f)
    {
        if (w <= 0f) w = W;
        if (h <= 0f) h = H;
        bool small = h < 170f;
        float size = small ? 54f : 92f, total = size + 40f + (string.IsNullOrEmpty(words) ? 0f : 52f), top = y + Mathf.Max(0f, (h - total) * 0.45f);
        if (h < 120f) { size = 0f; top = y + Mathf.Max(0f, (h - 84f) * 0.4f); }
        else Medallion(icon, x + (w - size) * 0.5f, top, size, 0.55f);
        Text(title, x, top + size + 4f, w, 32f, 20f, RoyalUi.Parchment, RoyalUi.Title, TextAlignmentOptions.Center);
        float wide = Mathf.Min(w - 10f, 520f);
        Paragraph(words, x + (w - wide) * 0.5f, top + size + 38f, wide, 17f, RoyalTone.Muted, 0f, null, TextAlignmentOptions.Top);
    }

    /// <summary>A setting with an arrow on each side.</summary>
    public void Selector(string label, string value, int index, int count, Action<int> choose, float x, float y, float w, string tip = null)
    {
        Text(label.ToUpperInvariant(), x + 4f, y, w - 8f, 22f, 15f, RoyalUi.Soft, RoyalUi.Strong);
        Image plate = Picture(label, x, y + 24f, w, 46f, RoyalUi.Art("Slot"), Color.white, true);
        plate.raycastTarget = true;
        Tip(plate.gameObject, label, tip);
        Text(value, x + 44f, y + 24f, w - 88f, count > 1 ? 38f : 46f, 20f, RoyalUi.Parchment, RoyalUi.Strong, TextAlignmentOptions.Center);
        for (int i = 0; count > 1 && count <= 12 && i < count; i++)
        {
            float pip = 7f, gap = 5f, start = x + (w - count * pip - (count - 1) * gap) * 0.5f;
            Picture("Pip", start + i * (pip + gap), y + 58f, pip, 4f, null, i == index ? RoyalUi.Gold : new Color(1f, 1f, 1f, 0.18f), false);
        }
        for (int side = -1; side <= 1; side += 2)
        {
            int target = index + side;
            bool open = target >= 0 && target < count;
            Image arrow = Picture("Arrow", side < 0 ? x + 9f : x + w - 39f, y + 32f, 30f, 30f, RoyalUi.Art("Arrow Side"), open ? Color.white : new Color(1f, 1f, 1f, 0.18f), false, true);
            if (side < 0) { arrow.rectTransform.pivot = new Vector2(1f, 1f); arrow.rectTransform.localScale = new Vector3(-1f, 1f, 1f); arrow.rectTransform.anchoredPosition = new Vector2(x + 9f, -(y + 32f)); }
            MakeButton(arrow, () => choose(target), open);
        }
    }

    /// <summary>A setting that is on or off.</summary>
    public void Switch(string label, bool on, Action<bool> choose, float x, float y, float w, string tip = null)
    {
        Image plate = Picture(label, x, y, w, 44f, RoyalUi.Art("Slot"), Color.white, true);
        MakeButton(plate, () => choose(!on), true);
        Tip(plate.gameObject, label, tip);
        Text(label, x + 16f, y, w - 90f, 44f, 18f, on ? RoyalUi.Parchment : RoyalUi.Soft, RoyalUi.Strong);
        Picture("Groove", x + w - 68f, y + 11f, 52f, 22f, RoyalUi.Art("Bar"), Color.white, true);
        if (on) Picture("Lit", x + w - 65f, y + 14f, 46f, 16f, RoyalUi.Art("Bar Fill"), RoyalUi.Good, true);
        Picture("Knob", x + w - (on ? 40f : 70f), y + 9f, 26f, 26f, RoyalUi.Art("Medallion"), Color.white, false);
    }

    /// <summary>A number or a name the player can type.</summary>
    public TMP_InputField Input(string label, string value, bool enabled, Action<string> done, float x, float y, float w, bool number = true)
    {
        if (!string.IsNullOrEmpty(label)) { Text(label.ToUpperInvariant(), x + 4f, y, w - 8f, 22f, 15f, RoyalUi.Soft, RoyalUi.Strong); y += 24f; }
        Image plate = Picture("Input", x, y, w, 46f, RoyalUi.Art("Slot"), enabled ? Color.white : new Color(1f, 1f, 1f, 0.5f), true);
        plate.raycastTarget = true;
        var inside = new RoyalArea(screen, plate.rectTransform, w, 46f);
        RoyalArea view = inside.Area(14f, 4f, w - 28f, 38f, "View");
        view.Rect.gameObject.AddComponent<RectMask2D>();
        TextMeshProUGUI text = view.Text(value, 0f, 0f, w - 28f, 38f, 20f, enabled ? RoyalUi.Parchment : RoyalUi.Dim, RoyalUi.Strong);
        text.enableAutoSizing = false; text.fontSize = 20f; text.overflowMode = TextOverflowModes.Overflow;
        plate.gameObject.SetActive(false); // the field looks for its text when it wakes up
        var input = plate.gameObject.AddComponent<TMP_InputField>();
        input.textViewport = view.Rect; input.textComponent = text; input.targetGraphic = plate;
        input.contentType = number ? TMP_InputField.ContentType.IntegerNumber : TMP_InputField.ContentType.Standard;
        input.customCaretColor = true; input.caretColor = RoyalUi.Gold; input.selectionColor = new Color(0.4f, 0.6f, 1f, 0.45f);
        input.text = value; input.interactable = enabled;
        plate.gameObject.SetActive(true);
        if (done != null) input.onEndEdit.AddListener(words => done(words));
        return input;
    }

    /// <summary>A painting shown whole, as large as the space allows, in a golden frame that follows its shape.</summary>
    public RoyalArea Painting(float x, float y, float w, float h, Sprite picture, Sprite emblem = null)
    {
        if (picture == null) return Portrait(x, y, w, h, null, emblem);
        const float rim = 18f; // on both sides together
        float shape = picture.rect.width / Mathf.Max(1f, picture.rect.height), tall = Mathf.Min(h - rim, (w - rim) / shape), wide = tall * shape;
        RoyalArea frame = Area(x + (w - wide - rim) * 0.5f, y + (h - tall - rim) * 0.5f, wide + rim, tall + rim, "Painting");
        // A narrow frame of rounded gold: nothing of the painting lies under it.
        frame.Picture("Edge", 0f, 0f, frame.W, frame.H, null, new Color(0.30f, 0.17f, 0.04f), false);
        frame.Picture("Gold", 1.5f, 1.5f, frame.W - 3f, frame.H - 3f, null, new Color(0.93f, 0.70f, 0.30f), false);
        frame.Picture("Light", 3f, 3f, frame.W - 6f, frame.H - 6f, null, new Color(1f, 0.90f, 0.62f), false);
        frame.Picture("Shade", 4.5f, 4.5f, frame.W - 9f, frame.H - 9f, null, new Color(0.62f, 0.38f, 0.11f), false);
        frame.Picture("Gap", 6.5f, 6.5f, frame.W - 13f, frame.H - 13f, null, new Color(0.02f, 0.04f, 0.09f), false);
        frame.Picture("Picture", 9f, 9f, wide, tall, picture, Color.white, false);
        return frame;
    }

    /// <summary>A golden frame with a portrait, or with an emblem while there is none.</summary>
    public RoyalArea Portrait(float x, float y, float w, float h, Sprite picture, Sprite emblem = null)
    {
        RoyalArea frame = Area(x, y, w, h, "Portrait");
        frame.Picture("Ground", 10f, 10f, w - 20f, h - 20f, RoyalUi.Art("Card Dark"), Color.white, true);
        if (picture != null)
        {
            RoyalArea hole = frame.Area(14f, 14f, w - 28f, h - 28f, "Hole");
            hole.Rect.gameObject.AddComponent<RectMask2D>();
            float shape = picture.rect.width / Mathf.Max(1f, picture.rect.height), wide = Mathf.Max(hole.W, hole.H * shape), tall = wide / shape;
            hole.Picture("Picture", (hole.W - wide) * 0.5f, (hole.H - tall) * 0.5f, wide, tall, picture, Color.white, false);
        }
        else
        {
            float glow = Mathf.Min(w, h) * 0.95f, size = Mathf.Min(w, h) * 0.5f;
            frame.Picture("Glow", (w - glow) * 0.5f, (h - glow) * 0.5f, glow, glow, RoyalUi.Art("Glow"), new Color(0.35f, 0.62f, 1f, 0.35f), false);
            frame.Icon(emblem, (w - size) * 0.5f, (h - size) * 0.5f, size);
        }
        frame.Picture("Frame", 0f, 0f, w, h, RoyalUi.Art("Portrait Frame"), Color.white, true).fillCenter = false;
        return frame;
    }
}
