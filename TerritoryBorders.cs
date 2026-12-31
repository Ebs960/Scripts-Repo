using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Tells the land and the water which tile edges are borders and in which color, one texel per tile. The shaders
/// draw the ribbons, so they follow every hill exactly.
/// </summary>
[DisallowMultipleComponent]
public sealed class TerritoryBorders : MonoBehaviour
{
    private static readonly int MapId = Shader.PropertyToID("_TerritoryMap"), SizeId = Shader.PropertyToID("_TerritorySize"),
        WaterMarkId = Shader.PropertyToID("_WaterMarkHeight");

    private HexMapChunkManager map;
    private TileSystem tiles;
    private Texture2D texture;
    private Color32[] pixels;
    private bool dirty;

    private void Awake() => map = GetComponent<HexMapChunkManager>();
    private void OnEnable() => dirty = true;
    private void OnDisable() => Bind(null);

    private void OnDestroy()
    {
        Bind(null);
        if (texture != null) Destroy(texture);
    }

    private void Bind(TileSystem next)
    {
        if (tiles == next) return;
        if (tiles != null)
        {
            tiles.OnTileOwnerChanged -= OwnerChanged;
            tiles.OnFogChanged -= FogChanged;
            tiles.OnMergedFogRebuilt -= MarkDirty;
        }
        tiles = next;
        if (tiles != null)
        {
            tiles.OnTileOwnerChanged += OwnerChanged;
            tiles.OnFogChanged += FogChanged;
            tiles.OnMergedFogRebuilt += MarkDirty;
        }
        dirty = true;
    }

    private void OwnerChanged(int tile, int before, int after) => dirty = true;
    private void FogChanged(int civ, List<int> changed) => dirty = true;
    private void MarkDirty() => dirty = true;

    private void LateUpdate()
    {
        if (map == null || !map.IsBuilt || map.Grid == null || map.PlanetGenerator == null) return;
        // The sheet over the water is hidden in the underwater view, so there the sea floor carries the marks.
        if (map.SharedMaterial != null)
            map.SharedMaterial.SetFloat(WaterMarkId, map.CurrentTerrainLayer == GameManager.PlanetLayerType.Underwater ? -10000f : map.WaterMarkHeight);
        Bind(TileSystem.GetForPlanet(map.PlanetGenerator.planetIndex));
        if (!dirty || tiles == null || !tiles.IsReady()) return;
        dirty = false;
        Rebuild(map.Grid);
        Apply(map.SharedMaterial);
        Apply(map.WaterSurfaceOverlayMaterial);
    }

    private void Apply(Material material)
    {
        if (material == null) return;
        material.SetTexture(MapId, texture);
        material.SetVector(SizeId, new Vector4(texture.width, texture.height, 0f, 0f));
    }

    private void Rebuild(HexGrid grid)
    {
        if (texture == null || texture.width != grid.Width || texture.height != grid.Height)
        {
            if (texture != null) Destroy(texture);
            texture = new Texture2D(grid.Width, grid.Height, TextureFormat.RGBA32, false, true)
                { name = "Territory Borders", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            pixels = new Color32[grid.TileCount];
        }
        int[] owners = tiles.GetOwnerArray();
        Color[] colors = tiles.GetOwnerColors();
        for (int i = 0; i < pixels.Length; i++)
        {
            int owner = owners != null && i < owners.Length ? owners[i] : -1;
            pixels[i] = default;
            if (owner < 0 || FogOfWarSight.StateOf(tiles, i) == 0) continue;
            int edges = 0;
            foreach (int n in grid.neighbors[i])
                if (owners[n] != owner)
                    edges |= 1 << EdgeToward(grid.tileCenters[i], grid.tileCenters[n], grid.HorizontalPeriod);
            // Stored linear: the shaders read the numbers as they are.
            Color color = colors != null && owner < colors.Length ? colors[owner].linear : Color.white;
            color.a = 0f;
            Color32 texel = color;
            texel.a = (byte)edges;
            pixels[i] = texel;
        }
        texture.SetPixels32(pixels);
        texture.Apply(false);
    }

    /// <summary>Which of the six edges faces a neighbor: 0 points along +x, and each next one is 60 degrees further toward +z.</summary>
    public static int EdgeToward(Vector3 from, Vector3 to, float period)
    {
        float x = to.x - from.x;
        if (period > 0f) x -= Mathf.Round(x / period) * period;
        return (Mathf.RoundToInt(Mathf.Atan2(to.z - from.z, x) / (Mathf.PI / 3f)) + 6) % 6;
    }
}
