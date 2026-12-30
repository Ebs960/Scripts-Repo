using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
public class TreeNodeVisual : MonoBehaviour
{
    [Tooltip("Tech/Culture Node Button: one shared blue/gold sprite for all states.")]
    public Sprite backgroundSprite;
    public Color locked = new Color(0.025f, 0.04f, 0.07f);
    public Color available = new Color(0.035f, 0.10f, 0.20f);
    public Color active = new Color(0.055f, 0.17f, 0.28f);
    public Color completed = new Color(0.055f, 0.095f, 0.14f);
    public Color border = new Color(0.48f, 0.43f, 0.30f);
    public Color selectedBorder = new Color(0.85f, 0.76f, 0.49f);
    public Sprite lockedSprite;
    public Sprite availableSprite;
    public Sprite activeSprite;
    public Sprite completedSprite;
    private const int UnlockSlots = 5;
    private const float CardPadding = 16f;
    private const float NameSizeMin = 22f, NameSizeMax = 24f;
    private bool detailed;
    private TextMeshProUGUI costText, unlockText;
    private readonly List<Image> unlockIcons = new List<Image>();

    /// <summary>Turns the node into a card: large portrait, name, cost and a row of unlocks.</summary>
    public void SetDetails(Image background, TMP_Text label, string cost, IReadOnlyList<ResearchUnlockIndex.Entry> unlocks)
    {
        if (background == null || label == null) return;
        detailed = true;
        if (costText == null) costText = CreateText("Cost", background.transform, label);
        if (unlockText == null) unlockText = CreateText("Unlocks", background.transform, label);
        costText.text = cost;
        foreach (var image in unlockIcons) if (image != null) Destroy(image.gameObject);
        unlockIcons.Clear();

        int count = unlocks != null ? unlocks.Count : 0, pictured = 0;
        for (int i = 0; i < count; i++) if (unlocks[i].icon != null) pictured++;
        int shown = count <= UnlockSlots ? pictured : Mathf.Min(pictured, UnlockSlots - 1);
        Vector2 size = background.rectTransform.rect.size;
        float portrait = PortraitSize(size), left = CardPadding * 1.6f + portrait, width = size.x - left - CardPadding;
        float gap = 7f, slot = Mathf.Min(size.y * 0.3f, (width - gap * (UnlockSlots - 1)) / UnlockSlots);
        for (int i = 0; i < shown; i++)
        {
            var image = new GameObject("Unlock Icon", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            image.transform.SetParent(background.transform, false);
            image.sprite = unlocks[i].icon;
            image.preserveAspect = true;
            image.raycastTarget = false;
            Place(image.rectTransform, left + i * (slot + gap), size.y - CardPadding - slot, slot, slot);
            unlockIcons.Add(image);
        }
        // Whatever has no picture or no slot is counted; a card without any pictures lists names instead.
        string rest = string.Empty;
        if (shown == 0)
            for (int i = 0; i < Mathf.Min(count, 3); i++) rest += (i > 0 ? ", " : string.Empty) + unlocks[i].name;
        else if (count > shown) rest = "+" + (count - shown);
        unlockText.text = rest;
        float used = shown * (slot + gap);
        Place(unlockText.rectTransform, left + used, size.y - CardPadding - slot, Mathf.Max(1f, width - used), slot);
        Place(costText.rectTransform, left, size.y * 0.42f, width, size.y * 0.16f);
    }

    private static float PortraitSize(Vector2 size) => Mathf.Min(size.y - CardPadding * 2f, size.x * 0.31f);

    private static void Place(RectTransform rect, float x, float y, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
    }

    private static TextMeshProUGUI CreateText(string name, Transform parent, TMP_Text source)
    {
        var text = new GameObject(name, typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
        text.transform.SetParent(parent, false);
        text.font = source.font;
        text.raycastTarget = false;
        text.enableAutoSizing = true;
        text.fontSizeMin = 17;
        text.fontSizeMax = 19;
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.overflowMode = TextOverflowModes.Ellipsis;
        return text;
    }

    public void Apply(Image background, Button button, TMP_Text label, int state, bool selected, Image icon = null)
    {
        if (background == null) return;
        Color fill = state == 1 ? completed : state == 2 ? active : state == 0 ? available : locked;
        Sprite sprite = backgroundSprite != null ? backgroundSprite : state == 1 ? completedSprite : state == 2 ? activeSprite : state == 0 ? availableSprite : lockedSprite;
        background.sprite = sprite;
        background.type = sprite != null && sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
        background.preserveAspect = false;
        background.color = sprite != null ? state == 3 ? new Color(0.4f, 0.43f, 0.48f) : state == 1 ? new Color(0.65f, 0.7f, 0.76f) : Color.white : fill;
        var outline = background.GetComponent<Outline>();
        if (outline == null) outline = background.gameObject.AddComponent<Outline>();
        outline.effectColor = selected || state == 2 ? selectedBorder : state == 3 ? Color.Lerp(border, locked, 0.65f) : border;
        outline.effectDistance = new Vector2(1, -1);
        outline.useGraphicAlpha = false;
        if (label != null)
        {
            label.color = state == 3 ? new Color(0.65f, 0.68f, 0.70f) : new Color(0.94f, 0.95f, 0.97f);
            label.raycastTarget = false;
            label.enableAutoSizing = true;
            label.fontSizeMin = 10;
            label.fontSizeMax = 16;
            label.characterSpacing = 0;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.overflowMode = TextOverflowModes.Truncate;
            if (label.transform.parent == background.transform)
            {
                label.rectTransform.anchorMin = Vector2.zero;
                label.rectTransform.anchorMax = Vector2.one;
                label.rectTransform.offsetMin = new Vector2(icon != null && icon.sprite != null ? 84 : 10, 10);
                label.rectTransform.offsetMax = new Vector2(-10, -8);
                label.alignment = TextAlignmentOptions.MidlineLeft;
                if (detailed)
                {
                    Vector2 card = background.rectTransform.rect.size;
                    float left = CardPadding * 1.6f + PortraitSize(card);
                    Place(label.rectTransform, left, CardPadding * 0.6f, card.x - left - CardPadding * 0.7f, card.y * 0.365f);
                    // One narrow range, so every title reads as the same size; long names wrap to a second line.
                    label.fontSizeMin = NameSizeMin;
                    label.fontSizeMax = NameSizeMax;
                }
            }
        }
        if (icon != null)
        {
            icon.raycastTarget = false;
            icon.preserveAspect = true;
            icon.color = state == 3 ? new Color(0.45f, 0.48f, 0.53f) : state == 1 ? new Color(0.7f, 0.74f, 0.8f) : Color.white;
            icon.gameObject.SetActive(icon.sprite != null);
            if (icon.transform.parent == background.transform)
            {
                float size = Mathf.Max(1, Mathf.Min(background.rectTransform.rect.height - 20, 64));
                icon.rectTransform.anchorMin = icon.rectTransform.anchorMax = new Vector2(0, 0.5f);
                icon.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                icon.rectTransform.sizeDelta = new Vector2(size, size);
                icon.rectTransform.anchoredPosition = new Vector2(8 + size * 0.5f, 0);
                if (detailed)
                {
                    size = PortraitSize(background.rectTransform.rect.size);
                    icon.rectTransform.sizeDelta = new Vector2(size, size);
                    icon.rectTransform.anchoredPosition = new Vector2(CardPadding * 0.8f + size * 0.5f, 0);
                }
            }
        }
        if (detailed)
        {
            costText.color = state == 3 ? new Color(0.62f, 0.56f, 0.42f) : new Color(0.93f, 0.8f, 0.5f);
            unlockText.color = state == 3 ? new Color(0.58f, 0.61f, 0.65f) : new Color(0.82f, 0.86f, 0.92f);
            foreach (var image in unlockIcons)
                if (image != null) image.color = state == 3 ? new Color(0.62f, 0.64f, 0.68f) : Color.white;
        }
        if (button != null)
        {
            var colors = button.colors;
            colors.normalColor = colors.selectedColor = colors.disabledColor = Color.white;
            colors.highlightedColor = new Color(1.12f, 1.12f, 1.12f);
            colors.pressedColor = new Color(0.88f, 0.88f, 0.88f);
            colors.colorMultiplier = 1;
            colors.fadeDuration = 0.08f;
            button.colors = colors;
        }
    }
}