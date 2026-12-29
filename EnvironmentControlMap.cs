using System;
using UnityEngine;

/// <summary>
/// Deterministic per-planet environment texture shared by terrain shading and vegetation placement.
/// R = ground moisture, G = forest coverage, B = exposed earth, A = rock exposure.
/// Texels blend the values of nearby tile centers, so patches cross hex borders and the horizontal map seam.
/// It covers the same area as the shoreline fields: X spans one wrap period from the grid's left edge.
/// </summary>
public sealed class EnvironmentControlMap : IDisposable
{
    private const float ApothemRatio = 0.8660254f;

    private readonly HexGrid _grid;
    private readonly bool _wrap;
    const int Block = 32;
    readonly System.Collections.Generic.HashSet<int> _dirtyBlocks = new System.Collections.Generic.HashSet<int>();
    Texture2D _patch;
    int Columns => (Width + Block - 1) / Block;
    private readonly Func<int, Vector4> _evaluateTile;
    private readonly Vector4[] _tileValues;
    private readonly Color32[] _pixels;
    private readonly float _left, _bottom, _period, _depth, _stepX, _stepZ, _reach;

    public int Width { get; }
    public int Height { get; }
    public Texture2D Texture { get; private set; }

    /// <summary>x, y = world origin; z, w = reciprocal world extent.</summary>
    public Vector4 Area => new Vector4(_left, _bottom, 1f / _period, 1f / _depth);

    public EnvironmentControlMap(HexGrid grid, int texelsPerHex, bool wrap, Func<int, Vector4> evaluateTile)
    {
        _grid = grid;
        _wrap = wrap;
        _evaluateTile = evaluateTile;
        HexGridLookupData lookup = grid.GetLookupData();
        _left = lookup.offsetX - lookup.s * ApothemRatio;
        _bottom = lookup.minZCorner;
        _period = Mathf.Max(0.001f, grid.HorizontalPeriod);
        _depth = Mathf.Max(0.001f, lookup.maxZCorner - lookup.minZCorner);
        Width = Mathf.Clamp(grid.Width * Mathf.Clamp(texelsPerHex, 2, 8), 16, 2048);
        _stepX = _period / Width;
        Height = Mathf.Clamp(Mathf.RoundToInt(_depth / _stepX), 8, 2048);
        _stepZ = _depth / Height;
        _reach = lookup.s * 1.9f;
        _tileValues = new Vector4[grid.TileCount];
        _pixels = new Color32[Width * Height];
        Texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false, true)
        {
            name = "EnvironmentControlMap",
            filterMode = FilterMode.Bilinear,
            wrapModeU = wrap ? TextureWrapMode.Repeat : TextureWrapMode.Clamp,
            wrapModeV = TextureWrapMode.Clamp
        };
    }

    public void Build()
    {
        for (int i = 0; i < _tileValues.Length; i++)
            _tileValues[i] = Saturate(_evaluateTile(i));
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
            _pixels[y * Width + x] = BlendTexel(x, y);
        Upload();
        _dirtyBlocks.Clear();
    }

    /// <summary>Re-evaluates one tile and refreshes only the texels it influences.</summary>
    public void UpdateTile(int tileIndex, bool deferUpload = false)
    {
        if (tileIndex < 0 || tileIndex >= _tileValues.Length) return;
        Vector4 value = Saturate(_evaluateTile(tileIndex));
        if (value == _tileValues[tileIndex]) return;
        _tileValues[tileIndex] = value;

        Vector3 center = _grid.tileCenters[tileIndex];
        int x0 = Mathf.FloorToInt((center.x - _reach - _left) / _stepX) - 1;
        int x1 = Mathf.CeilToInt((center.x + _reach - _left) / _stepX) + 1;
        int y0 = Mathf.Max(0, Mathf.FloorToInt((center.z - _reach - _bottom) / _stepZ) - 1);
        int y1 = Mathf.Min(Height - 1, Mathf.CeilToInt((center.z + _reach - _bottom) / _stepZ) + 1);
        for (int y = y0; y <= y1; y++)
        for (int rawX = x0; rawX <= x1; rawX++)
        {
            if (!_wrap && (rawX < 0 || rawX >= Width)) continue;
            int x = ((rawX % Width) + Width) % Width;
            _pixels[y * Width + x] = BlendTexel(x, y);
            _dirtyBlocks.Add(y / Block * Columns + x / Block);
        }
        if (!deferUpload) Flush();
    }

    public void Flush()
    {
        if (_dirtyBlocks.Count == 0 || Texture == null) return;
        // Both textures stay readable so region copies update CPU and GPU data.
        if (_dirtyBlocks.Count > 8 || _dirtyBlocks.Count * Block * Block >= Width * Height ||
            (SystemInfo.copyTextureSupport & UnityEngine.Rendering.CopyTextureSupport.Basic) == 0)
            Upload();
        else
        {
            if (_patch == null) _patch = new Texture2D(Block, Block, TextureFormat.RGBA32, false, true);
            foreach (int id in _dirtyBlocks)
            {
                int x = id % Columns * Block, y = id / Columns * Block;
                int w = Mathf.Min(Block, Width - x), h = Mathf.Min(Block, Height - y);
                var buffer = _patch.GetPixelData<Color32>(0);
                for (int row = 0; row < h; row++)
                    Unity.Collections.NativeArray<Color32>.Copy(_pixels, (y + row) * Width + x, buffer, row * Block, w);
                _patch.Apply(false, false);
                Graphics.CopyTexture(_patch, 0, 0, 0, 0, w, h, Texture, 0, 0, x, y);
            }
        }
        _dirtyBlocks.Clear();
    }

    /// <summary>Bilinear CPU sample matching the GPU texture, in 0..1 per channel.</summary>
    public Vector4 Sample(float worldX, float worldZ)
    {
        float u = (worldX - _left) / _stepX - 0.5f;
        float v = Mathf.Clamp((worldZ - _bottom) / _stepZ - 0.5f, 0f, Height - 1);
        int x0 = Mathf.FloorToInt(u), y0 = Mathf.FloorToInt(v);
        float tx = u - x0, ty = v - y0;
        int y1 = Mathf.Min(Height - 1, y0 + 1);
        Vector4 a = Texel(x0, y0), b = Texel(x0 + 1, y0), c = Texel(x0, y1), d = Texel(x0 + 1, y1);
        return Vector4.Lerp(Vector4.Lerp(a, b, tx), Vector4.Lerp(c, d, tx), ty);
    }

    public Vector4 GetTileValue(int tileIndex) =>
        tileIndex >= 0 && tileIndex < _tileValues.Length ? _tileValues[tileIndex] : Vector4.zero;

    public void Dispose()
    {
        if (_patch != null)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(_patch);
            else UnityEngine.Object.DestroyImmediate(_patch);
            _patch = null;
        }
        if (Texture == null) return;
        if (Application.isPlaying) UnityEngine.Object.Destroy(Texture);
        else UnityEngine.Object.DestroyImmediate(Texture);
        Texture = null;
    }

    private Vector4 Texel(int x, int y)
    {
        x = _wrap ? ((x % Width) + Width) % Width : Mathf.Clamp(x, 0, Width - 1);
        Color32 c = _pixels[y * Width + x];
        return new Vector4(c.r, c.g, c.b, c.a) / 255f;
    }

    private Color32 BlendTexel(int x, int y)
    {
        var world = new Vector3(_left + (x + 0.5f) * _stepX, 0f, _bottom + (y + 0.5f) * _stepZ);
        int tileIndex = _grid.GetTileAtPosition(world);
        if (tileIndex < 0) return new Color32(0, 0, 0, 0);
        Vector4 sum = Vector4.zero;
        float weight = 0f;
        Accumulate(tileIndex);
        foreach (int neighbor in _grid.neighbors[tileIndex]) Accumulate(neighbor);
        Vector4 value = weight > 0f ? sum / weight : _tileValues[tileIndex];
        return new Color32((byte)(value.x * 255f + 0.5f), (byte)(value.y * 255f + 0.5f),
            (byte)(value.z * 255f + 0.5f), (byte)(value.w * 255f + 0.5f));

        void Accumulate(int index)
        {
            if (index < 0 || index >= _tileValues.Length) return;
            float dx = world.x - _grid.tileCenters[index].x, dz = world.z - _grid.tileCenters[index].z;
            if (_wrap) dx -= _period * Mathf.Round(dx / _period);
            float near = Mathf.Max(0f, 1f - Mathf.Sqrt(dx * dx + dz * dz) / _reach);
            near *= near;
            sum += _tileValues[index] * near;
            weight += near;
        }
    }

    private void Upload()
    {
        if (Texture == null) return;
        Texture.SetPixels32(_pixels);
        Texture.Apply(false, false);
    }

    private static Vector4 Saturate(Vector4 v) =>
        new Vector4(Mathf.Clamp01(v.x), Mathf.Clamp01(v.y), Mathf.Clamp01(v.z), Mathf.Clamp01(v.w));
}
