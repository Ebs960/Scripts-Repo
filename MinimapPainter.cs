using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Draws the minimap as a small atlas map: soft biome colors, water that deepens away from the coast, shaded hills and
/// mountains, thin rivers and a drawn coastline. Territory, borders and exploration go on a separate layer that is cheap
/// to update. Holds no Unity objects, so it can paint in slices while the game loads.
/// </summary>
public sealed class MinimapPainter
{
    /// <summary>What the overlay shows on a tile.</summary>
    public struct TileState
    {
        public Color32 color;   // territory or map mode color, alpha is the strength of the fill
        public int group;       // tiles of different groups have a border between them, -1 has none
        public float veil;      // 0 clear to 1 fully dark
    }

    private const float Coastline = 0.27f, Shallows = 0.55f, BorderWidth = 0.3f; // in hex radii
    private static readonly Color32 VeilColor = new Color32(9, 15, 28, 255);

    public readonly int width, height;
    private readonly HexGrid grid;
    private readonly float radius, period, texel;
    private readonly int[] tileAt, rimAt;
    private readonly int[] firstPixel, pixelOf;

    public MinimapPainter(HexGrid grid, int width)
    {
        this.grid = grid;
        this.width = width;
        period = grid.HorizontalPeriod;
        radius = grid.GetLookupData().s;
        texel = period / width;
        height = Mathf.Max(4, Mathf.RoundToInt(grid.MapHeight / texel / 4f) * 4);
        tileAt = new int[width * height];
        rimAt = new int[width * height];
        firstPixel = new int[grid.TileCount + 1];
        pixelOf = new int[width * height];
    }

    /// <summary>Paints the ground row by row. Yields now and then, and the picture is complete once it ends.</summary>
    public IEnumerable<float> Paint(Func<int, HexTileData> tileData, bool underwater, Color32[] picture)
    {
        int count = grid.TileCount;
        var water = new bool[count];
        var relief = new float[count];
        var color = new Vector3[count];
        for (int i = 0; i < count; i++)
        {
            HexTileData tile = tileData(i);
            if (tile == null) { color[i] = new Vector3(0.3f, 0.3f, 0.3f); continue; }
            water[i] = !tile.isLand && !tile.isRiver;
            Biome biome = tile.isRiver ? tile.riverBankBiome : tile.biome;
            if (underwater && tile.IsUnderwaterTile) biome = tile.underwaterBiome;
            Color c = Palette(biome);
            color[i] = new Vector3(c.r, c.g, c.b);
            relief[i] = water[i] ? 0f : tile.isMountain ? 1f : tile.isHill ? 0.42f : 0f;
        }

        var elevation = new float[width * height];
        var flat = new Vector3[width * height];
        // Rows at the very top and bottom lie outside the jagged edge of the grid.
        float lowest = grid.tileCenters[0].z, highest = grid.tileCenters[count - 1].z;
        for (int y = 0; y < height; y++)
        {
            float pz = Mathf.Clamp(((y + 0.5f) / height - 0.5f) * grid.MapHeight, lowest, highest);
            for (int x = 0; x < width; x++)
            {
                float px = ((x + 0.5f) / width - 0.5f) * period;
                // A gentle wobble hides the hexagons, so coasts and biomes look drawn by hand.
                float wx = px + (Noise(px, pz, 1.7f, 11) - 0.5f) * radius * 0.7f, wz = Mathf.Clamp(pz + (Noise(px, pz, 1.7f, 47) - 0.5f) * radius * 0.7f, lowest, highest);
                int tile = Mathf.Max(0, grid.GetTileAtPosition(new Vector3(wx, 0f, wz)));
                int pixel = y * width + x;
                tileAt[pixel] = tile;
                bool wet = water[tile];
                float own = Distance(tile, wx, wz), edge = float.MaxValue, shore = float.MaxValue;
                int rim = -1;
                float weight = Weight(own);
                Vector3 mix = color[tile] * weight;
                float high = relief[tile] * weight;
                foreach (int n in grid.neighbors[tile])
                {
                    float d = Distance(n, wx, wz), border = (d - own) * 0.5f;
                    if (border < edge) { edge = border; rim = n; }
                    if (water[n] != wet) { shore = Mathf.Min(shore, border); continue; }
                    float w = Weight(d);
                    mix += color[n] * w;
                    high += relief[n] * w;
                    weight += w;
                }
                rimAt[pixel] = edge < BorderWidth * radius ? rim : -1;
                mix /= weight;
                if (wet)
                    mix = Vector3.Lerp(mix, new Vector3(0.50f, 0.70f, 0.74f), 0.5f * Mathf.Clamp01(1f - shore / (Shallows * radius)));
                else
                {
                    high = high / weight + 0.35f * relief[tile] * Mathf.Clamp01(1f - own / radius);
                    elevation[pixel] = high * (0.72f + 0.56f * Noise(px, pz, 0.55f, 83)) + 0.05f * Noise(px, pz, 2.2f, 5);
                    mix = Vector3.Lerp(mix, new Vector3(0.52f, 0.47f, 0.42f), 0.6f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.5f, 1f, high)));
                    mix = Vector3.Lerp(mix, new Vector3(0.16f, 0.13f, 0.11f), 0.62f * Mathf.Clamp01(1.6f * (1f - shore / (Coastline * radius))));
                }
                flat[pixel] = mix;
            }
            if (y % 16 == 15) yield return 0.8f * y / height;
        }

        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int pixel = y * width + x, tile = tileAt[pixel];
                Vector3 c = flat[pixel];
                if (!water[tile])
                {
                    // Light falls from the upper left.
                    int right = y * width + (x + 1) % width, left = y * width + (x + width - 1) % width;
                    int up = Mathf.Min(height - 1, y + 1) * width + x, down = Mathf.Max(0, y - 1) * width + x;
                    float light = (elevation[right] - elevation[left]) - (elevation[up] - elevation[down]);
                    light = Mathf.Clamp(light * 1.9f * radius / (4.9f * texel), -0.55f, 0.6f);
                    c = light >= 0f ? Vector3.Lerp(c, Vector3.one, light * 0.75f) : c * (1f + light);
                    float snow = Mathf.InverseLerp(1.06f, 1.4f, elevation[pixel]);
                    c = Vector3.Lerp(c, new Vector3(0.96f, 0.97f, 0.98f), 0.85f * snow);
                }
                picture[pixel] = new Color(c.x, c.y, c.z, 1f);
            }
        yield return 0.9f;

        if (!underwater) PaintRivers(tileData, picture);
        IndexPixels();
        yield return 1f;
    }

    private float Weight(float distance)
    {
        float t = Mathf.Clamp01(1f - distance / (1.95f * radius));
        return t * t * t + 0.0001f;
    }

    private float Distance(int tile, float x, float z)
    {
        Vector3 center = grid.tileCenters[tile];
        float dx = x - center.x, dz = z - center.z;
        if (dx > period * 0.5f) dx -= period; else if (dx < -period * 0.5f) dx += period;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>Smooth noise that repeats around the map. The scale is in hex radii.</summary>
    private float Noise(float x, float z, float scale, int seed)
    {
        int cells = Mathf.Max(1, Mathf.RoundToInt(period / (scale * radius)));
        float u = (x / period + 0.5f) * cells, v = z / (scale * radius) + 1000f;
        int iu = Mathf.FloorToInt(u), iv = Mathf.FloorToInt(v);
        float fu = u - iu, fv = v - iv;
        fu = fu * fu * (3f - 2f * fu);
        fv = fv * fv * (3f - 2f * fv);
        float Hash(int a, int b)
        {
            unchecked
            {
                uint h = (uint)(((a % cells + cells) % cells) * 374761393 + b * 668265263 + seed * 974711);
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0xffff) / 65535f;
            }
        }
        return Mathf.Lerp(Mathf.Lerp(Hash(iu, iv), Hash(iu + 1, iv), fu), Mathf.Lerp(Hash(iu, iv + 1), Hash(iu + 1, iv + 1), fu), fv);
    }

    private void PaintRivers(Func<int, HexTileData> tileData, Color32[] picture)
    {
        var ink = new Vector3(0.24f, 0.50f, 0.68f);
        for (int i = 0; i < grid.TileCount; i++)
        {
            HexTileData tile = tileData(i);
            if (tile == null || !tile.isRiver || tile.riverDownstreamTile < 0) continue;
            Vector2 center = ToPixel(grid.tileCenters[i]);
            Vector2 end = Midpoint(center, tile.riverDownstreamTile);
            float reach = Mathf.Max(0.75f, 0.2f * tile.riverWidth * radius / texel);
            bool spring = true;
            foreach (int n in grid.neighbors[i])
            {
                HexTileData above = tileData(n);
                if (n != tile.riverSourceLakeTile && (above == null || !above.isRiver || above.riverDownstreamTile != i)) continue;
                spring = false;
                Curve(Midpoint(center, n), center, end, reach, ink, picture);
            }
            if (spring) Curve(center, Vector2.Lerp(center, end, 0.5f), end, reach * 0.8f, ink, picture);
        }
    }

    private Vector2 ToPixel(Vector3 position) => new Vector2((position.x / period + 0.5f) * width, (position.z / grid.MapHeight + 0.5f) * height);

    private Vector2 Midpoint(Vector2 from, int tile)
    {
        Vector2 to = ToPixel(grid.tileCenters[tile]);
        if (to.x - from.x > width * 0.5f) to.x -= width; else if (to.x - from.x < -width * 0.5f) to.x += width;
        return (from + to) * 0.5f;
    }

    private void Curve(Vector2 a, Vector2 b, Vector2 c, float reach, Vector3 ink, Color32[] picture)
    {
        // One mask per curve, so overlapping dabs do not darken each other.
        float minX = Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - reach - 1f, maxX = Mathf.Max(a.x, Mathf.Max(b.x, c.x)) + reach + 1f;
        float minY = Mathf.Min(a.y, Mathf.Min(b.y, c.y)) - reach - 1f, maxY = Mathf.Max(a.y, Mathf.Max(b.y, c.y)) + reach + 1f;
        for (int y = Mathf.Max(0, Mathf.FloorToInt(minY)); y <= Mathf.Min(height - 1, Mathf.CeilToInt(maxY)); y++)
            for (int x = Mathf.FloorToInt(minX); x <= Mathf.CeilToInt(maxX); x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f);
                float distance = float.MaxValue;
                Vector2 previous = a;
                for (int s = 1; s <= 6; s++)
                {
                    float t = s / 6f;
                    Vector2 next = Vector2.Lerp(Vector2.Lerp(a, b, t), Vector2.Lerp(b, c, t), t), along = next - previous;
                    float k = Mathf.Clamp01(Vector2.Dot(p - previous, along) / Mathf.Max(0.0001f, along.sqrMagnitude));
                    distance = Mathf.Min(distance, Vector2.Distance(p, previous + along * k));
                    previous = next;
                }
                float cover = Mathf.Clamp01(reach + 0.5f - distance);
                if (cover <= 0f) continue;
                int pixel = y * width + (x % width + width) % width;
                Color old = picture[pixel];
                picture[pixel] = Color.Lerp(old, new Color(ink.x, ink.y, ink.z, 1f), cover * 0.92f);
            }
    }

    private void IndexPixels()
    {
        Array.Clear(firstPixel, 0, firstPixel.Length);
        foreach (int tile in tileAt) firstPixel[tile + 1]++;
        for (int i = 1; i < firstPixel.Length; i++) firstPixel[i] += firstPixel[i - 1];
        var next = (int[])firstPixel.Clone();
        for (int p = 0; p < tileAt.Length; p++) pixelOf[next[tileAt[p]]++] = p;
    }

    /// <summary>Repaints the overlay of some tiles, or of all of them. Neighbors of a changed tile need repainting too.</summary>
    public void PaintOverlay(TileState[] states, Color32[] overlay, IEnumerable<int> tiles = null)
    {
        if (tiles != null) { foreach (int tile in tiles) PaintTile(tile, states, overlay); return; }
        for (int tile = 0; tile < grid.TileCount; tile++) PaintTile(tile, states, overlay);
    }

    private void PaintTile(int tile, TileState[] states, Color32[] overlay)
    {
        TileState state = states[tile];
        Color32 fill = Over(state.color, state.veil), line = fill;
        if (state.group >= 0)
        {
            Color32 strong = state.color;
            strong.a = 245;
            line = Over(strong, state.veil);
        }
        for (int k = firstPixel[tile]; k < firstPixel[tile + 1]; k++)
        {
            int pixel = pixelOf[k], rim = rimAt[pixel];
            overlay[pixel] = rim >= 0 && states[rim].group != state.group ? line : fill;
        }
    }

    // Territory color underneath, darkness above it.
    private static Color32 Over(Color32 color, float veil)
    {
        float under = color.a / 255f * (1f - veil), alpha = veil + under;
        if (alpha <= 0.001f) return new Color32(VeilColor.r, VeilColor.g, VeilColor.b, 0);
        byte Mix(byte dark, byte bright) => (byte)Mathf.RoundToInt((dark * veil + bright * under) / alpha);
        return new Color32(Mix(VeilColor.r, color.r), Mix(VeilColor.g, color.g), Mix(VeilColor.b, color.b), (byte)Mathf.RoundToInt(alpha * 255f));
    }

    /// <summary>Muted colors close to the terrain in the main view. Water is always blue, coasts included.</summary>
    public static Color Palette(Biome biome)
    {
        switch (biome)
        {
            case Biome.Ocean: return new Color(0.11f, 0.23f, 0.36f);
            case Biome.Seas: return new Color(0.16f, 0.34f, 0.48f);
            case Biome.Coast: return new Color(0.27f, 0.51f, 0.62f);
            case Biome.Lake: return new Color(0.27f, 0.55f, 0.70f);
            case Biome.River: return new Color(0.42f, 0.54f, 0.30f);
            case Biome.Temperate: return new Color(0.41f, 0.55f, 0.28f);
            case Biome.Plains: return new Color(0.66f, 0.67f, 0.36f);
            case Biome.Savannah: return new Color(0.77f, 0.65f, 0.34f);
            case Biome.Desert: return new Color(0.89f, 0.78f, 0.55f);
            case Biome.Tropical: return new Color(0.19f, 0.42f, 0.22f);
            case Biome.Swamp: return new Color(0.32f, 0.40f, 0.29f);
            case Biome.Tundra: return new Color(0.61f, 0.61f, 0.52f);
            case Biome.Arctic:
            case Biome.Glacier: return new Color(0.92f, 0.94f, 0.96f);
            default: return BiomeColorHelper.GetMinimapColor(biome);
        }
    }
}
