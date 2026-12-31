using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Compact card in the lower left corner about the tile under the cursor: what it is, what it yields and who holds
/// it, plus notes only when there is something to note.
/// </summary>
public class TileInfoWorldPanel : MonoBehaviour
{
    public static TileInfoWorldPanel Instance { get; private set; }

    [Header("Tile Picking")]
    [Tooltip("Assign the WorldPicker from the scene. Used to detect which tile the mouse is over.")]
    [SerializeField] private WorldPicker worldPicker;

    [Header("UI References")]
    [SerializeField] private Canvas uiCanvas;
    [SerializeField] private RectTransform panelRect;

    [Header("Yield Icons")]
    [SerializeField] private Sprite foodIcon;
    [SerializeField] private Sprite productionIcon;
    [SerializeField] private Sprite goldIcon;
    [SerializeField] private Sprite scienceIcon;
    [SerializeField] private Sprite cultureIcon;
    [SerializeField] private Sprite faithIcon;

    private const float Margin = 16f, RefreshSeconds = 0.5f;

    private sealed class Line
    {
        public GameObject root;
        public Image icon;
        public TextMeshProUGUI text;
    }

    private TextMeshProUGUI title, subtitle, note;
    private GameObject yieldRow;
    private Line[] yields;
    private Line resourceLine, improvementLine, ownerLine;
    private CanvasScaler scaler;
    private readonly List<string> parts = new List<string>();

    private int tile = -1;
    private float nextRefresh;
    private LayerManager layers;
    private TileSystem subscribed;

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else if (Instance != this) Destroy(gameObject);
    }

    private void Start()
    {
        if (panelRect == null)
        {
            Debug.LogWarning("[TileInfoWorldPanel] The panel is not assigned. Disabling.");
            enabled = false;
            return;
        }
        Build();
        Hide();
    }

    private void OnDisable() => Subscribe(null);

    private void Subscribe(TileSystem next)
    {
        if (subscribed == next) return;
        if (subscribed != null)
        {
            subscribed.OnTileHovered -= OnTileHovered;
            subscribed.OnTileHoverExited -= Hide;
        }
        subscribed = next;
        if (subscribed != null)
        {
            subscribed.OnTileHovered += OnTileHovered;
            subscribed.OnTileHoverExited += Hide;
        }
    }

    private void OnTileHovered(int tileIndex, Vector3 worldPos)
    {
        if (tileIndex != tile) ShowForTile(tileIndex);
    }

    private void Update()
    {
        if (worldPicker == null) worldPicker = FindAnyObjectByType<WorldPicker>();
        // Another planet has another TileSystem.
        Subscribe(worldPicker != null ? TileSystem.Instance : null);
        if (scaler != null) scaler.scaleFactor = Mathf.Clamp(Screen.height / 1080f, 0.75f, 2.5f);
        if (tile < 0) return;
        // Beside the panel of whatever is selected
        float dock = LeftDock.RightEdge() / (scaler != null ? Mathf.Max(0.01f, scaler.scaleFactor) : 1f);
        panelRect.anchoredPosition = new Vector2(dock > 0f ? dock + Margin + 8f : LeftDock.Edge, Margin);
        if (IsBlockedByOverlay()) Hide();
        // Yields, owners and what the player can see change while the cursor rests.
        else if (Time.unscaledTime >= nextRefresh) ShowForTile(tile);
    }

    #region Layout
    private void Build()
    {
        foreach (Transform child in panelRect) child.gameObject.SetActive(false);
        if (uiCanvas != null) scaler = uiCanvas.GetComponent<CanvasScaler>();
        if (panelRect.TryGetComponent(out Image frame))
        {
            frame.sprite = MapUi.Round;
            frame.type = Image.Type.Sliced;
            frame.pixelsPerUnitMultiplier = 63f / 12f;
            frame.color = new Color(MapUi.Gold.r, MapUi.Gold.g, MapUi.Gold.b, 0.85f);
            frame.raycastTarget = false;
        }
        panelRect.anchorMin = panelRect.anchorMax = panelRect.pivot = Vector2.zero;
        panelRect.anchoredPosition = new Vector2(Margin, Margin);

        Image fill = MapUi.Plate("Fill", panelRect, new Color(MapUi.Navy.r, MapUi.Navy.g, MapUi.Navy.b, 1f), 11f);
        fill.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        RectTransform inner = fill.rectTransform;
        inner.anchorMin = Vector2.zero; inner.anchorMax = Vector2.one;
        inner.offsetMin = Vector2.one * 1.5f; inner.offsetMax = Vector2.one * -1.5f;

        var stack = panelRect.gameObject.AddComponent<VerticalLayoutGroup>();
        stack.padding = new RectOffset(18, 20, 12, 14);
        stack.spacing = 5f;
        stack.childAlignment = TextAnchor.UpperLeft;
        stack.childControlWidth = stack.childControlHeight = true;
        stack.childForceExpandWidth = stack.childForceExpandHeight = false;
        var fit = panelRect.gameObject.AddComponent<ContentSizeFitter>();
        fit.horizontalFit = fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        title = MapUi.Text("Title", panelRect, MenuUiTypography.Heading(), 22f, MapUi.Parchment);
        title.gameObject.AddComponent<LayoutElement>().minWidth = 190f;
        subtitle = MapUi.Text("Kind", panelRect, MenuUiTypography.Body(), 15f, MapUi.Muted);

        RectTransform row = MapUi.Box("Yields", panelRect);
        yieldRow = row.gameObject;
        Row(yieldRow, 14f);
        Sprite[] icons = { foodIcon, productionIcon, goldIcon, scienceIcon, cultureIcon, faithIcon };
        yields = new Line[icons.Length];
        for (int i = 0; i < icons.Length; i++)
        {
            yields[i] = MakeLine("Yield", row, 24f, 19f);
            yields[i].icon.sprite = icons[i];
            yields[i].text.fontStyle = FontStyles.Bold;
        }
        resourceLine = MakeLine("Resource", panelRect, 22f, 16f);
        improvementLine = MakeLine("Improvement", panelRect, 22f, 16f);
        ownerLine = MakeLine("Owner", panelRect, 12f, 16f);
        ownerLine.icon.sprite = MapUi.Round;
        note = MapUi.Text("Notes", panelRect, MenuUiTypography.Body(), 15f, MapUi.Amber);
    }

    private static void Row(GameObject row, float spacing)
    {
        var layout = row.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = spacing;
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;
    }

    private static Line MakeLine(string name, Transform parent, float iconSize, float textSize)
    {
        var line = new Line { root = MapUi.Box(name, parent).gameObject };
        Row(line.root, 6f);
        line.icon = MapUi.Picture("Icon", line.root.transform, Color.white);
        line.icon.preserveAspect = true;
        var size = line.icon.gameObject.AddComponent<LayoutElement>();
        size.preferredWidth = size.preferredHeight = size.minWidth = size.minHeight = iconSize;
        line.text = MapUi.Text("Text", line.root.transform, MenuUiTypography.Body(), textSize, MapUi.Parchment);
        return line;
    }

    private static void Fill(Line line, string text, Sprite icon)
    {
        bool shown = !string.IsNullOrEmpty(text);
        line.root.SetActive(shown);
        if (!shown) return;
        line.text.text = text;
        line.icon.sprite = icon;
        line.icon.gameObject.SetActive(icon != null);
    }

    private static void Fill(TextMeshProUGUI line, string text)
    {
        line.gameObject.SetActive(!string.IsNullOrEmpty(text));
        line.text = text;
    }
    #endregion

    #region Content
    public void ShowForTile(int tileIndex)
    {
        var tiles = TileSystem.GetForPlanet(GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : 0) ?? TileSystem.Instance;
        HexTileData data = tiles != null ? tiles.GetTileData(tileIndex) : null;
        if (data == null || title == null || IsBlockedByOverlay()) { Hide(); return; }

        tile = tileIndex;
        nextRefresh = Time.unscaledTime + RefreshSeconds;
        if (FogOfWarSight.StateOf(tiles, tileIndex) == 0) FillUnknown();
        else
        {
            if (layers == null) layers = FindAnyObjectByType<LayerManager>();
            switch (layers != null ? layers.ActiveViewLayer : GameManager.PlanetLayerType.Surface)
            {
                case GameManager.PlanetLayerType.Underwater: FillUnderwater(data); break;
                case GameManager.PlanetLayerType.Orbit: FillOrbit(data, tiles, tileIndex); break;
                default: FillSurface(data, tiles, tileIndex); break;
            }
        }
        panelRect.gameObject.SetActive(true);
    }

    public void Hide()
    {
        tile = -1;
        if (panelRect != null) panelRect.gameObject.SetActive(false);
    }

    private void FillUnknown()
    {
        title.text = "Unexplored";
        Fill(subtitle, "Nobody has been here yet");
        yieldRow.SetActive(false);
        Fill(resourceLine, null, null);
        Fill(improvementLine, null, null);
        Fill(ownerLine, null, null);
        Fill(note, null);
    }

    private void FillSurface(HexTileData data, TileSystem tiles, int index)
    {
        title.text = Spaced(data.biome.ToString());
        parts.Clear();
        if (data.isMountain) parts.Add("Mountain");
        else if (data.isHill) parts.Add("Hills");
        if (data.isLake) parts.Add("Lake");
        else if (data.isRiver && data.biome != Biome.River) parts.Add("River");
        if (data.isLand && !data.isLake && TouchesSea(tiles, index)) parts.Add("Coast");
        if (data.IsWaterTile && data.isFrozen) parts.Add("Frozen over");
        parts.Add(Warmth(data.temperature));
        Fill(subtitle, string.Join("  •  ", parts));

        FillYields(data);
        Fill(resourceLine, data.HasResource ? data.resource.resourceName : null, data.HasResource ? data.resource.icon : null);
        FillImprovement(data);
        FillOwner(data);

        parts.Clear();
        BaseUnit selected = UnitSelectionManager.Instance != null ? UnitSelectionManager.Instance.GetSelectedUnit() : null;
        if (selected != null && selected.planetIndex == tiles.planetIndex && HexEdgeTraversal.KnownEdge(tiles, selected.currentTileIndex, index)
            && HexEdgeTraversal.TryGetDirection(tiles, selected.currentTileIndex, index, out _)
            && !HexEdgeTraversal.CanCross(tiles, selected.currentTileIndex, index, selected))
            parts.Add("The cliff blocks the way from here");
        int cliffs = KnownCliffs(data, tiles, index);
        if (cliffs > 0) parts.Add(cliffs == 1 ? "Cliff on 1 side" : $"Cliffs on {cliffs} sides");
        if (data.isMountain) parts.Add("Only mountain units can enter");
        AddHazards(data);
        Fill(note, string.Join("\n", parts));
    }

    private void FillUnderwater(HexTileData data)
    {
        title.text = Spaced((data.underwaterBiome != Biome.Ocean ? data.underwaterBiome : data.biome).ToString());
        parts.Clear();
        parts.Add("Seafloor");
        if (data.trenchDepth > 0f) parts.Add($"Trench {data.trenchDepth:F1} m deep");
        Fill(subtitle, string.Join("  •  ", parts));
        FillYields(data);
        Fill(resourceLine, data.HasResource ? data.resource.resourceName : null, data.HasResource ? data.resource.icon : null);
        if (data.HasUnderwaterImprovement) FillImprovement(data);
        else Fill(improvementLine, data.HasUnderwaterDistrict ? data.district.districtName : null, null);
        FillOwner(data);
        Fill(note, null);
    }

    private void FillOrbit(HexTileData data, TileSystem tiles, int index)
    {
        title.text = "Orbit";
        Fill(subtitle, $"Above {Spaced(data.biome.ToString())}");
        yieldRow.SetActive(false);
        Fill(resourceLine, null, null);
        if (data.HasOrbitalImprovement) FillImprovement(data);
        else Fill(improvementLine, "No orbital structures", null);
        var occupancy = TileOccupancyManager.GetForPlanet(tiles.planetIndex) ?? TileOccupancyManager.Instance;
        GameObject occupant = occupancy != null ? occupancy.GetOccupantObject(index, TileLayer.Orbit) : null;
        BaseUnit unit = occupant != null ? occupant.GetComponent<BaseUnit>() : null;
        Fill(ownerLine, unit != null && !FogOfWarSight.IsConcealed(unit) ? unit.UnitName : null, MapUi.Round);
        if (unit != null) ownerLine.icon.color = MapUi.ColorOf(unit.owner);
        Fill(note, null);
    }

    private void FillYields(HexTileData data)
    {
        int[] amounts = { data.food, data.production, data.gold, data.science, data.culture, data.faithYield };
        bool any = false;
        for (int i = 0; i < yields.Length; i++)
        {
            bool shown = amounts[i] > 0;
            any |= shown;
            yields[i].root.SetActive(shown);
            if (shown) yields[i].text.text = amounts[i].ToString();
        }
        yieldRow.SetActive(any);
    }

    private void FillImprovement(HexTileData data)
    {
        Civilization builder = data.improvementOwner != null ? data.improvementOwner : data.owner;
        if (data.HasImprovement) Fill(improvementLine, data.improvement.improvementName, data.improvement.GetIcon(builder));
        else Fill(improvementLine, data.HasDistrict ? data.district.districtName : null, null);
    }

    private void FillOwner(HexTileData data)
    {
        Civilization owner = data.owner;
        Fill(ownerLine, owner != null && owner.civData != null ? owner.civData.civName : null, MapUi.Round);
        if (owner != null) ownerLine.icon.color = MapUi.ColorOf(owner);
    }

    private void AddHazards(HexTileData data)
    {
        if (data.hasMosquitoes) parts.Add("Mosquitoes");
        if (data.IsPolluted) parts.Add("Polluted");
        if (data.isDisasterDamaged) parts.Add("Damaged by a disaster");
    }

    private static bool TouchesSea(TileSystem tiles, int index)
    {
        foreach (int n in tiles.GetNeighbors(index))
        {
            HexTileData other = tiles.GetTileData(n);
            if (other != null && !other.isLand && !other.isLake && !other.isRiver) return true;
        }
        return false;
    }

    private static int KnownCliffs(HexTileData data, TileSystem tiles, int index)
    {
        int count = 0;
        foreach (int n in tiles.GetNeighbors(index))
            if (HexEdgeTraversal.TryGetDirection(tiles, index, n, out int direction) && HexEdgeTraversal.HasCliff(data, direction)
                && HexEdgeTraversal.KnownEdge(tiles, index, n)) count++;
        return count;
    }

    // Tiles store their temperature as 0 (polar) to 1 (hottest), not in degrees.
    private static string Warmth(float temperature) =>
        temperature > 0.78f ? "Hot" : temperature > 0.55f ? "Warm" : temperature > 0.38f ? "Mild" : temperature > 0.22f ? "Cold" : "Freezing";

    private static string Spaced(string name)
    {
        var text = new StringBuilder(name.Length + 4);
        for (int i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i])) text.Append(' ');
            text.Append(name[i]);
        }
        return text.ToString();
    }
    #endregion

    private static bool IsBlockedByOverlay() =>
        (LoadingPanelController.Instance != null && LoadingPanelController.Instance.IsUiBlocked)
        || (UIManager.Instance != null && UIManager.Instance.IsBlockingModalVisible);
}
