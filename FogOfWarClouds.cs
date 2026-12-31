using System;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Covers unexplored land in drifting clouds that part as the player explores, and shades explored land that
/// nobody watches right now. Reads the fog state of the map's tiles; never changes it.
/// </summary>
[DisallowMultipleComponent]
public sealed class FogOfWarClouds : MonoBehaviour
{
    [Tooltip("How long clouds take to clear from a tile, in seconds.")]
    [Range(0.05f, 4f)] public float partingSeconds = 1.1f;
    [Tooltip("Height of the cloud layer above the sea, in world units.")]
    [Range(2f, 20f)] public float cloudHeight = 6f;
    public Color cloudColor = new Color(0.74f, 0.755f, 0.78f);
    [Tooltip("How dark explored land gets while nobody watches it.")]
    [Range(0f, 0.9f)] public float exploredShade = 0.5f;
    [Tooltip("Color of the murk over unexplored sea floor in the underwater view.")]
    public Color underwaterColor = new Color(0.16f, 0.30f, 0.40f);

    private static readonly int MaskId = Shader.PropertyToID("_CloudMask"), NoiseId = Shader.PropertyToID("_CloudNoise"),
        WorldToMapId = Shader.PropertyToID("_WorldToMap"), AreaId = Shader.PropertyToID("_MapArea"),
        ScalesId = Shader.PropertyToID("_CloudScales"), ColorId = Shader.PropertyToID("_CloudColor"),
        StatesId = Shader.PropertyToID("_TileStates"), CountId = Shader.PropertyToID("_TileCount"),
        LatticeId = Shader.PropertyToID("_HexLattice");

    private const int NoiseSize = 256, PixelsPerTile = 8;
    private static Texture2D noise;

    private HexMapChunkManager map;
    private Material material;
    private Mesh screen;
    private Texture2D states;
    private RenderTexture mask;
    private CommandBuffer commands;
    private TileSystem source;
    private byte[] known;
    private float[] hidden, unwatched;
    private byte[] pixels;
    private bool settled;

    private void Awake() => map = GetComponent<HexMapChunkManager>();

    private void OnDestroy()
    {
        Release(ref material);
        Release(ref screen);
        Release(ref states);
        if (mask != null) mask.Release();
        Release(ref mask);
        commands?.Release();
    }

    private static void Release<T>(ref T thing) where T : UnityEngine.Object
    {
        if (thing != null) Destroy(thing);
        thing = null;
    }

    private void LateUpdate()
    {
        if (map == null || !map.IsBuilt || map.Grid == null || map.PlanetGenerator == null) return;
        if (GameManager.Instance != null && GameManager.Instance.currentPlanetIndex != map.PlanetGenerator.planetIndex) return;
        TileSystem tiles = TileSystem.GetForPlanet(map.PlanetGenerator.planetIndex);
        // Without a player there is nobody to explore anything.
        if (tiles == null || !tiles.enableFogOfWar || CivilizationManager.Instance == null || CivilizationManager.Instance.playerCiv == null) return;
        byte[] fog = tiles.GetMergedFogArray();
        if (fog == null || fog.Length != map.Grid.TileCount || !Prepare()) return;

        Follow(tiles, fog);
        Camera view = Camera.main;
        if (view != null && mask != null && map.CurrentTerrainLayer != GameManager.PlanetLayerType.Orbit) Draw(view);
    }

    private bool Prepare()
    {
        if (material != null) return true;
        var shader = Resources.Load<Shader>("CampaignClouds");
        if (shader == null || !shader.isSupported)
        {
            Debug.LogWarning("[FogOfWarClouds] The CampaignClouds shader is missing, so unexplored land stays uncovered.", this);
            enabled = false;
            return false;
        }
        material = new Material(shader) { name = "Campaign Clouds", hideFlags = HideFlags.DontSave };
        if (noise == null) noise = BuildNoise();
        material.SetTexture(NoiseId, noise);
        // One triangle that covers the screen.
        screen = new Mesh { name = "Screen", hideFlags = HideFlags.DontSave };
        screen.SetVertices(new[] { new Vector3(-1f, -1f, 0f), new Vector3(3f, -1f, 0f), new Vector3(-1f, 3f, 0f) });
        screen.SetTriangles(new[] { 0, 1, 2 }, 0);
        commands = new CommandBuffer { name = "Soften fog of war" };
        return true;
    }

    // Moves every tile toward its current state and redraws the soft mask while anything still changes.
    private void Follow(TileSystem tiles, byte[] fog)
    {
        bool fresh = source != tiles || known == null || known.Length != fog.Length;
        if (fresh)
        {
            source = tiles;
            known = new byte[fog.Length];
            hidden = new float[fog.Length];
            unwatched = new float[fog.Length];
            pixels = new byte[fog.Length * 2];
            settled = false;
        }
        bool lost = mask == null || !mask.IsCreated();
        if (!lost && settled && known.AsSpan().SequenceEqual(fog)) return;

        Buffer.BlockCopy(fog, 0, known, 0, fog.Length);
        float step = fresh ? 1f : Time.unscaledDeltaTime / Mathf.Max(0.05f, partingSeconds);
        settled = true;
        for (int i = 0; i < fog.Length; i++)
        {
            float cover = fog[i] == 0 ? 1f : 0f, shade = fog[i] == 2 ? 0f : 1f;
            if (hidden[i] != cover) { hidden[i] = Mathf.MoveTowards(hidden[i], cover, step); settled &= hidden[i] == cover; }
            if (unwatched[i] != shade) { unwatched[i] = Mathf.MoveTowards(unwatched[i], shade, step * 1.6f); settled &= unwatched[i] == shade; }
            pixels[i * 2] = (byte)(hidden[i] * 255f + 0.5f);
            pixels[i * 2 + 1] = (byte)(unwatched[i] * 255f + 0.5f);
        }
        Soften();
    }

    private void Soften()
    {
        HexGrid grid = map.Grid;
        if (states == null || states.width != grid.Width || states.height != grid.Height)
        {
            Release(ref states);
            states = new Texture2D(grid.Width, grid.Height, TextureFormat.RG16, false, true)
                { name = "Fog of War Tiles", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        }
        states.SetPixelData(pixels, 0);
        states.Apply(false);

        int width = Mathf.Clamp(grid.Width * PixelsPerTile, 256, 2048);
        int height = Mathf.Clamp(Mathf.RoundToInt(width * map.MapHeight / Mathf.Max(1f, map.MapWidth)), 128, 2048);
        if (mask == null || mask.width != width || mask.height != height)
        {
            if (mask != null) mask.Release();
            Release(ref mask);
            mask = new RenderTexture(width, height, 0, RenderTextureFormat.RG16, RenderTextureReadWrite.Linear)
                { name = "Fog of War Mask", filterMode = FilterMode.Bilinear, wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        }
        if (!mask.IsCreated()) mask.Create();

        var lattice = grid.GetLookupData();
        material.SetTexture(StatesId, states);
        material.SetVector(CountId, new Vector4(grid.Width, grid.Height, width, height));
        material.SetVector(LatticeId, new Vector4(lattice.offsetX, lattice.offsetZ, lattice.s, grid.Width));
        material.SetVector(AreaId, new Vector4(map.MapWidth, map.MapHeight, 0f, 0f));
        commands.Clear();
        commands.SetRenderTarget(mask);
        commands.DrawProcedural(Matrix4x4.identity, material, 1, MeshTopology.Triangles, 3);
        Graphics.ExecuteCommandBuffer(commands);
    }

    private void Draw(Camera view)
    {
        bool underwater = map.CurrentTerrainLayer == GameManager.PlanetLayerType.Underwater;
        float sea = map.PlanetGenerator.SeaLevelWorldY - map.transform.position.y;
        Vector4 area = underwater
            ? new Vector4(map.MapWidth, map.MapHeight, sea - 7f, sea + 0.5f)
            : new Vector4(map.MapWidth, map.MapHeight, sea - 0.3f, sea + cloudHeight);
        Vector4 color = (underwater ? underwaterColor : cloudColor).linear;
        color.w = exploredShade;

        material.SetTexture(MaskId, mask);
        material.SetMatrix(WorldToMapId, map.transform.worldToLocalMatrix);
        material.SetVector(AreaId, area);
        // Whole repeats around the map, so the clouds have no seam where it wraps.
        material.SetVector(ScalesId, new Vector4(Repeats(44f), Repeats(17f), Repeats(70f), Time.time));
        material.SetVector(ColorId, color);

        Graphics.RenderMesh(new RenderParams(material)
        {
            camera = view,
            layer = map.gameObject.layer,
            worldBounds = new Bounds(view.transform.position, Vector3.one * 5000f),
            shadowCastingMode = ShadowCastingMode.Off,
            receiveShadows = false,
        }, screen, 0, Matrix4x4.identity);
    }

    private float Repeats(float size) => Mathf.Max(1f, Mathf.Round(map.MapWidth / size)) / Mathf.Max(1f, map.MapWidth);

    // Rounded billows of several sizes. Every layer repeats at the edges of the texture.
    private static Texture2D BuildNoise()
    {
        var sum = new float[NoiseSize * NoiseSize];
        Billows(sum, 5, 0.40f, 11);
        Billows(sum, 10, 0.27f, 23);
        Billows(sum, 20, 0.14f, 37);
        Billows(sum, 40, 0.07f, 53);
        Billows(sum, 3, 0.12f, 71);
        float low = float.MaxValue, high = float.MinValue;
        foreach (float v in sum) { low = Mathf.Min(low, v); high = Mathf.Max(high, v); }
        var bytes = new byte[sum.Length];
        for (int i = 0; i < sum.Length; i++) bytes[i] = (byte)(Mathf.InverseLerp(low, high, sum[i]) * 255f);
        var texture = new Texture2D(NoiseSize, NoiseSize, TextureFormat.R8, true, true)
            { name = "Cloud Billows", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Repeat, hideFlags = HideFlags.DontSave };
        texture.SetPixelData(bytes, 0);
        texture.Apply(true, true);
        return texture;
    }

    private static void Billows(float[] sum, int cells, float weight, int seed)
    {
        var random = new System.Random(seed);
        var points = new Vector2[cells * cells];
        for (int i = 0; i < points.Length; i++) points[i] = new Vector2((float)random.NextDouble(), (float)random.NextDouble());
        float scale = cells / (float)NoiseSize;
        for (int y = 0; y < NoiseSize; y++)
        for (int x = 0; x < NoiseSize; x++)
        {
            float px = x * scale, py = y * scale, nearest = 9f;
            int cx = (int)px, cy = (int)py;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                Vector2 point = points[(cy + dy + cells) % cells * cells + (cx + dx + cells) % cells];
                float ax = cx + dx + point.x - px, ay = cy + dy + point.y - py;
                nearest = Mathf.Min(nearest, ax * ax + ay * ay);
            }
            sum[y * NoiseSize + x] += weight * (1f - Mathf.Clamp01(nearest * 1.15f));
        }
    }
}
