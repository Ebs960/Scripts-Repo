using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Marks the tile under the cursor: gold, or red when an enemy stands there. The land, the sheet over the water
/// and the orbit sheet draw the mark; this only tells them which tile and in which color.
/// </summary>
public class TileHighlighter : MonoBehaviour
{
    public static TileHighlighter Instance { get; private set; }

    [Header("Tile Picking")]
    [Tooltip("Assign the WorldPicker from the scene. If empty, auto-finds one.")]
    [SerializeField] private WorldPicker worldPicker;

    [Header("Highlight Settings")]
    [SerializeField] private bool enableHighlight = true;
    [SerializeField] private Color tileColor = new Color(0.94f, 0.79f, 0.48f);
    [Tooltip("Used while an enemy stands on the tile.")]
    [SerializeField] private Color enemyColor = new Color(0.93f, 0.2f, 0.14f);
    [Tooltip("Strength of the glow inside the rim. It breathes between these two.")]
    [SerializeField, Range(0f, 1f)] private float glowMin = 0.2f;
    [SerializeField, Range(0f, 1f)] private float glowMax = 0.34f;
    [SerializeField] private float glowSpeed = 2f;

    private static readonly int HighlightTileIndexID = Shader.PropertyToID("_HighlightTileIndex");
    private static readonly int HighlightColorID = Shader.PropertyToID("_HighlightColor");
    private const float EnemyCheckSeconds = 0.15f;

    private readonly List<BaseUnit> units = new List<BaseUnit>();
    private readonly List<Band> bands = new List<Band>();
    private int tile = -1;
    private bool enemy;
    private float nextCheck;
    private HexMapChunkManager map;
    private LayerManager layers;
    private TileSystem subscribed;

    private void Awake()
    {
        if (Instance == null)
            Instance = this;
        else if (Instance != this)
            Destroy(gameObject);
        Shader.SetGlobalFloat(HighlightTileIndexID, -1f); // no tile yet
    }

    private void OnDisable()
    {
        ClearHighlight();
        Subscribe(null);
    }

    private void Subscribe(TileSystem next)
    {
        if (subscribed == next) return;
        if (subscribed != null)
        {
            subscribed.OnTileHovered -= OnTileHovered;
            subscribed.OnTileHoverExited -= ClearHighlight;
        }
        subscribed = next;
        if (subscribed != null)
        {
            subscribed.OnTileHovered += OnTileHovered;
            subscribed.OnTileHoverExited += ClearHighlight;
        }
        ClearHighlight();
    }

    private void OnTileHovered(int tileIndex, Vector3 worldPos)
    {
        if (enableHighlight && tileIndex >= 0) SetHighlightedTile(tileIndex);
    }

    public void SetHighlightedTile(int tileIndex)
    {
        if (tileIndex == tile) return;
        tile = tileIndex;
        nextCheck = 0f;
        Show();
    }

    public void ClearHighlight()
    {
        if (tile < 0) return;
        tile = -1;
        Show();
    }

    private void Update()
    {
        if (worldPicker == null) worldPicker = FindAnyObjectByType<WorldPicker>();
        // Another planet has another TileSystem.
        Subscribe(worldPicker != null ? TileSystem.Instance : null);
        if (tile >= 0) Show();
    }

    private void Show()
    {
        if (map == null) map = FindAnyObjectByType<HexMapChunkManager>();
        if (tile >= 0 && Time.unscaledTime >= nextCheck)
        {
            // Units come and go while the cursor rests.
            nextCheck = Time.unscaledTime + EnemyCheckSeconds;
            enemy = EnemyOn(tile);
        }
        Color color = enemy ? enemyColor : tileColor;
        color.a = Mathf.Lerp(glowMin, glowMax, (Mathf.Sin(Time.unscaledTime * glowSpeed) + 1f) * 0.5f);

        if (map != null)
        {
            if (layers == null) layers = FindAnyObjectByType<LayerManager>();
            bool orbit = layers != null && layers.ActiveViewLayer == GameManager.PlanetLayerType.Orbit;
            Mark(map.SharedMaterial, orbit ? -1 : tile, color);
            Mark(map.WaterSurfaceOverlayMaterial, orbit ? -1 : tile, color);
            Mark(map.OrbitOverlayMaterial, orbit ? tile : -1, color);
        }
        // The clouds over unexplored land draw the mark as well.
        Shader.SetGlobalFloat(HighlightTileIndexID, tile);
        Shader.SetGlobalVector(HighlightColorID, color.linear);
    }

    private static void Mark(Material material, int tileIndex, Color color)
    {
        if (material == null) return;
        material.SetFloat(HighlightTileIndexID, tileIndex);
        material.SetColor(HighlightColorID, color);
    }

    // Anyone the player can see there who is neither his own nor an ally.
    private bool EnemyOn(int tileIndex)
    {
        Civilization player = CivilizationManager.Instance != null ? CivilizationManager.Instance.playerCiv : null;
        if (player == null || subscribed == null || FogOfWarSight.StateOf(subscribed, tileIndex) != 2) return false;
        int planet = subscribed.planetIndex;
        WorldSpatialIndex.QueryUnits(planet, tileIndex, 0, units, subscribed);
        foreach (BaseUnit unit in units)
            if (unit != null && IsEnemy(player, unit.owner)) return true;
        WorldSpatialIndex.QueryBands(planet, tileIndex, 0, bands, subscribed);
        foreach (Band band in bands)
            if (band != null && IsEnemy(player, band.Owner)) return true;
        return false;
    }

    private static bool IsEnemy(Civilization player, Civilization owner)
    {
        if (owner == null) return true; // wild animals and raiders
        var relation = CampaignMapModeDataService.ClassifyDiplomacy(player, owner);
        return relation != CampaignDiplomacyCategory.Self && relation != CampaignDiplomacyCategory.Friendly;
    }
}
