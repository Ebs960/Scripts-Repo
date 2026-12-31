using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Shapes and colors shared by the banners on the campaign map and the tile card.</summary>
public static class MapUi
{
    public static readonly Color Navy = new Color(0.030f, 0.070f, 0.125f, 0.92f), Gold = new Color(0.80f, 0.64f, 0.36f),
        Parchment = new Color(0.97f, 0.92f, 0.80f), Muted = new Color(0.72f, 0.74f, 0.76f),
        Amber = new Color(0.96f, 0.72f, 0.30f), Red = new Color(0.93f, 0.33f, 0.26f), Wild = new Color(0.60f, 0.54f, 0.42f);

    private static Sprite round;

    /// <summary>A disc that also stretches into rounded rectangles.</summary>
    public static Sprite Round
    {
        get
        {
            if (round != null) return round;
            const int size = 128;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
                { name = "Round", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = x + 0.5f - size * 0.5f, dy = y + 0.5f - size * 0.5f;
                float inside = Mathf.Clamp01(size * 0.5f - 0.5f - Mathf.Sqrt(dx * dx + dy * dy));
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(inside * 255f));
            }
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            float border = size * 0.5f - 1f;
            round = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect,
                new Vector4(border, border, border, border));
            round.name = "Round";
            round.hideFlags = HideFlags.DontSave;
            return round;
        }
    }

    public static Color ColorOf(Civilization civ)
    {
        if (civ == null) return Wild;
        Color[] colors = TileSystem.Instance != null ? TileSystem.Instance.GetOwnerColors() : null;
        int slot = civ.MapActorSlot;
        return colors != null && slot >= 0 && slot < colors.Length ? colors[slot] : Gold;
    }

    public static RectTransform Box(string name, Transform parent)
    {
        var box = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        box.gameObject.layer = parent.gameObject.layer;
        box.SetParent(parent, false);
        return box;
    }

    public static Image Picture(string name, Transform parent, Color color, Sprite sprite = null)
    {
        var image = Box(name, parent).gameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    /// <summary>A rounded rectangle with corners of the given radius.</summary>
    public static Image Plate(string name, Transform parent, Color color, float radius)
    {
        Image image = Picture(name, parent, color, Round);
        image.type = Image.Type.Sliced;
        image.pixelsPerUnitMultiplier = 63f / Mathf.Max(1f, radius);
        return image;
    }

    public static TextMeshProUGUI Text(string name, Transform parent, TMP_FontAsset font, float size, Color color, FontStyles style = FontStyles.Normal)
    {
        var text = Box(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
        if (font != null) text.font = font;
        text.fontSize = size;
        text.color = color;
        text.fontStyle = style;
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.raycastTarget = false;
        return text;
    }
}

/// <summary>
/// Small banner above a figure on the campaign map: a medallion ringed in its civilization's color and a plate with
/// its name and health. From far away only the medallion stays.
/// </summary>
[DisallowMultipleComponent]
public sealed class MapBanner : MonoBehaviour
{
    private const float Medallion = 44f, Gap = 6f, End = 11f, WorldSize = 0.012f;
    private const float FarPixels = 24f; // pixels per world unit below which only the medallion is drawn

    private RectTransform body, plate;
    private Image border, ring, icon, health, healthBack;
    private TextMeshProUGUI title, detail;
    private float width;
    private bool compact;
    private Vector3 basis;

    /// <summary>Turns a world canvas into a banner. Whatever the prefab drew there before is switched off.</summary>
    public static MapBanner On(GameObject canvas)
    {
        if (canvas.TryGetComponent(out MapBanner banner)) return banner;
        banner = canvas.AddComponent<MapBanner>();
        banner.Build();
        return banner;
    }

    private void Build()
    {
        foreach (Transform child in transform) child.gameObject.SetActive(false);
        if (TryGetComponent(out Graphic old)) old.enabled = false;
        transform.localScale = Vector3.one * WorldSize;

        body = MapUi.Box("Banner", transform);
        body.pivot = new Vector2(0f, 0f);
        body.sizeDelta = new Vector2(Medallion, Medallion);

        border = MapUi.Plate("Plate", body, Color.white, 10f);
        plate = Left(border.rectTransform);
        Image fill = MapUi.Plate("Fill", plate, MapUi.Navy, 9f);
        Stretch(fill.rectTransform, 1.5f);
        title = MapUi.Text("Title", plate, MenuUiTypography.Body(), 15f, MapUi.Parchment, FontStyles.Bold);
        detail = MapUi.Text("Detail", plate, MenuUiTypography.Body(), 12f, MapUi.Muted);
        healthBack = MapUi.Picture("Health Back", plate, new Color(0f, 0f, 0f, 0.55f));
        health = MapUi.Picture("Health", plate, Color.white);
        Left(title.rectTransform); Left(detail.rectTransform); Left(healthBack.rectTransform); Left(health.rectTransform);

        Middle(MapUi.Picture("Rim", body, new Color(0.02f, 0.03f, 0.05f, 0.75f), MapUi.Round), Medallion + 3f);
        ring = Middle(MapUi.Picture("Ring", body, Color.white, MapUi.Round), Medallion);
        Middle(MapUi.Picture("Disc", body, new Color(MapUi.Navy.r, MapUi.Navy.g, MapUi.Navy.b, 1f), MapUi.Round), Medallion - 6f);
        icon = Middle(MapUi.Picture("Icon", body, Color.white), Medallion - 14f);
        icon.preserveAspect = true;
    }

    // Placed from the lower left corner of its parent.
    private static RectTransform Left(RectTransform rect)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
        return rect;
    }

    private static Image Middle(Image image, float size)
    {
        RectTransform rect = Left(image.rectTransform);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(Medallion * 0.5f, Medallion * 0.5f);
        rect.sizeDelta = new Vector2(size, size);
        return image;
    }

    private static void Stretch(RectTransform rect, float inset)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(inset, inset);
        rect.offsetMax = new Vector2(-inset, -inset);
    }

    public void Show(bool shown)
    {
        if (body.gameObject.activeSelf != shown) body.gameObject.SetActive(shown);
    }

    public void SetIcon(Sprite sprite)
    {
        icon.sprite = sprite;
        icon.enabled = sprite != null;
    }

    /// <summary>healthShare: 0 to 1, or below zero for things without health.</summary>
    public void Set(string name, string info, Color color, float healthShare, bool alarm = false)
    {
        bool hasInfo = !string.IsNullOrEmpty(info), hasHealth = healthShare >= 0f;
        ring.color = color;
        border.color = new Color(color.r, color.g, color.b, 0.9f);
        title.text = name;
        detail.text = hasInfo ? info : string.Empty;
        detail.color = alarm ? MapUi.Red : MapUi.Muted;

        float text = Mathf.Ceil(Mathf.Max(title.GetPreferredValues(name).x, hasInfo ? detail.GetPreferredValues(info).x : 0f, 46f));
        float height = 6f + 18f + (hasInfo ? 14f : 0f) + (hasHealth ? 6f : 0f), left = Medallion * 0.5f + Gap;
        width = Medallion + Gap + text + End;
        plate.anchoredPosition = new Vector2(Medallion * 0.5f, (Medallion - height) * 0.5f);
        plate.sizeDelta = new Vector2(width - Medallion * 0.5f, height);
        float y = 3f;
        if (hasHealth)
        {
            y += 1.5f;
            float share = Mathf.Clamp01(healthShare);
            Place(healthBack.rectTransform, left, y, text, 3.5f);
            Place(health.rectTransform, left, y, text * share, 3.5f);
            health.color = share > 0.6f ? new Color(0.45f, 0.78f, 0.36f) : share > 0.3f ? MapUi.Amber : MapUi.Red;
            y += 4.5f;
        }
        healthBack.enabled = health.enabled = hasHealth;
        if (hasInfo) { Place(detail.rectTransform, left, y, text + 2f, 14f); y += 14f; }
        Place(title.rectTransform, left, y, text + 2f, 18f);
        Center();
    }

    private static void Place(RectTransform rect, float x, float y, float w, float h)
    {
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(w, h);
    }

    private void Center()
    {
        plate.gameObject.SetActive(!compact);
        body.anchorMin = body.anchorMax = new Vector2(0.5f, 0.5f);
        body.anchoredPosition = new Vector2(-0.5f * (compact ? Medallion : width), 0f);
    }

    /// <summary>Turns to the camera and keeps the text at a readable size on any screen.</summary>
    public void Face(Camera view)
    {
        float screen = Mathf.Max(0.6f, view.pixelHeight / 1080f);
        UnitLabel.FaceCamera(transform, view, ref basis, 0.86f * screen, 1.1f * screen);
        float depth = Mathf.Max(0.1f, Vector3.Dot(transform.position - view.transform.position, view.transform.forward));
        float tall = 2f * (view.orthographic ? view.orthographicSize : depth * Mathf.Tan(view.fieldOfView * Mathf.Deg2Rad * 0.5f));
        float pixels = 1080f / Mathf.Max(tall, 0.001f);
        // The two limits differ a little, so a banner does not flicker right at the edge.
        bool far = pixels < (compact ? FarPixels * 1.1f : FarPixels);
        if (far == compact) return;
        compact = far;
        Center();
    }
}
