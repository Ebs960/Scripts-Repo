using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Turns the plans of <see cref="BattleGround"/> into meshes and materials, painted like the campaign map.</summary>
public static class BattlefieldScenery
{
    private static readonly int HazeId = Shader.PropertyToID("_LandHaze");
    private static readonly int SnowId = Shader.PropertyToID("_GlobalSnowAmount");
    private static Vector4 campaignHaze;
    private static bool hazeChanged;

    /// <summary>The land of this battle, with the hills and mountains of the neighboring campaign tiles on its horizon.</summary>
    public static BattleGround CreateGround(BattleSession session, BattleBoardLayout layout)
    {
        planet = session.PlanetIndex;
        var map = session.Map;
        var cells = new List<BattleGround.Cell>(map.CellCount);
        for (int i = 0; i < map.CellCount; i++)
        {
            var cell = map.Cells[i];
            Vector3 center = layout.GetCellCenter(i);
            cells.Add(new BattleGround.Cell
            {
                center = new Vector2(center.x, center.z), q = cell.LocalQ, r = cell.LocalR, level = cell.ElevationLevel,
                sea = cell.IsWater && !cell.HasRiver, river = cell.HasRiver, forest = cell.IsForest,
                rough = cell.HasFeature(BattleTerrainFeature.RoughGround), marsh = cell.HasFeature(BattleTerrainFeature.Marsh),
                road = cell.HasFeature(BattleTerrainFeature.Road), bridge = cell.HasFeature(BattleTerrainFeature.Bridge),
            });
        }
        return new BattleGround(cells, session.RandomSeed, Around(session));
    }

    private static BattleGround.Country Around(BattleSession session)
    {
        var country = new BattleGround.Country();
        var tiles = TileSystem.GetForPlanet(session.PlanetIndex);
        var anchor = tiles != null ? tiles.GetTileData(session.StrategicAnchorTile) : null;
        if (anchor == null) return country;
        country.roughness = anchor.isMountain ? 2f : anchor.isHill ? 1.5f : 1f;
        Vector3 here = tiles.GetTileCenterFlat(session.StrategicAnchorTile);
        foreach (int neighbor in tiles.GetNeighbors(session.StrategicAnchorTile))
        {
            var tile = neighbor >= 0 ? tiles.GetTileData(neighbor) : null;
            if (tile == null) continue;
            Vector3 way = tiles.GetTileCenterFlat(neighbor) - here;
            // Across the seam of the world the way points around the planet.
            if (Mathf.Abs(way.x) > Mathf.Abs(way.z) * 8f + 40f) way.x = -way.x;
            int side = Mathf.RoundToInt(Mathf.Repeat(Mathf.Atan2(way.z, way.x) / (Mathf.PI / 3f), 6f)) % 6;
            if (tile.isMountain) country.mountains[side] = 1f;
            if (tile.isHill || tile.isMountain) country.hills[side] = 1f;
        }
        country.dunes = anchor.biome is Biome.Desert or Biome.MoonDunes or Biome.MartianDunes or Biome.TitanDunes;
        // No country is a table: some low hills stand on every horizon.
        for (int i = 0; i < 6; i++) country.hills[i] = Mathf.Max(country.hills[i], .15f + .35f * BattleNoise.Any(session.RandomSeed & 0xFFFF, 90 + i));
        if (anchor.isHill) for (int i = 0; i < 6; i++) country.hills[i] = Mathf.Max(country.hills[i], .55f);
        if (anchor.isMountain) for (int i = 0; i < 6; i++) { country.hills[i] = 1f; country.mountains[i] = Mathf.Max(country.mountains[i], .45f); }
        return country;
    }

    public static Mesh ToMesh(BattleGround.Surface surface, string name)
    {
        var mesh = new Mesh { name = name };
        if (surface.vertices.Length > 65000) mesh.indexFormat = IndexFormat.UInt32;
        mesh.vertices = surface.vertices;
        if (surface.normals != null) mesh.normals = surface.normals;
        if (surface.colors != null) mesh.colors = surface.colors;
        if (surface.first != null) mesh.SetUVs(0, surface.first);
        if (surface.second != null) mesh.SetUVs(1, surface.second);
        if (surface.depth != null) { mesh.SetUVs(1, surface.depth); mesh.SetUVs(2, new Vector2[surface.vertices.Length]); }
        mesh.triangles = surface.triangles;
        if (surface.normals == null) mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private static CampaignTerrainStyleProfile Style()
    {
        var land = Object.FindAnyObjectByType<HexMapChunkManager>();
        return land != null ? land.TerrainStyle : null;
    }

    private static int planet;

    /// <summary>The season on the planet of this battle.</summary>
    public static Season SeasonNow => ClimateManager.Instance != null ? ClimateManager.Instance.GetSeasonForPlanet(planet) : Season.Spring;

    /// <summary>The winter snow of a biome right now, 0 outside of winter. The same amount that whitens its tiles on the map.</summary>
    public static float SnowOf(BiomeVisualData visual) => visual != null && SeasonNow == Season.Winter ? ClimateManager.WinterSnow(visual.biome, visual.winterResponse.snow) : 0f;

    /// <summary>Null when the shader is missing. The board then keeps its plain cells.</summary>
    public static Material GroundMaterial(BattleGroundSurface surface, Biome biome, BattleGround ground, Vector3 origin)
    {
        var shader = Resources.Load<Shader>("BattlefieldGround");
        if (shader == null || !shader.isSupported)
        {
            Debug.LogError("[BattlefieldScenery] The BattlefieldGround shader is missing or unsupported.");
            return null;
        }
        var material = new Material(shader) { name = "Battlefield Ground" };
        material.SetVector("_BoardOrigin", origin);
        material.SetVector("_Board", new Vector4(ground.BoardRadius, BattleBoardLayout.HexRadius, .24f, BattleGround.WaterLevel));
        Color tint = surface.Visual != null ? surface.Visual.tint : Color.white;
        if (surface.Family != null) tint *= surface.Family.defaultTint;
        tint.a = 1f;
        material.SetColor("_Tint", surface.Visual != null ? tint : new Color(.3f, .4f, .2f));
        var has = Vector4.zero;
        if (surface.Albedo != null) { material.SetTexture("_BiomeAlbedo", surface.Albedo); has.x = 1f; }
        if (surface.Normal != null) { material.SetTexture("_BiomeNormal", surface.Normal); has.y = 1f; }
        if (surface.Height != null) { material.SetTexture("_BiomeHeight", surface.Height); has.z = 1f; }
        float glow = surface.Visual != null ? surface.Visual.emissiveIntensity : 0f;
        if (surface.Emissive != null && glow > 0f)
        {
            material.SetTexture("_BiomeEmissive", surface.Emissive);
            Color shine = surface.Visual.emissiveTint.linear;
            material.SetVector("_Glow", new Vector4(shine.r, shine.g, shine.b, glow));
        }
        float tiling = Mathf.Max(.2f, (surface.Visual != null ? surface.Visual.tiling : 1f) * (surface.Family != null ? surface.Family.defaultTiling : 1f));
        material.SetVector("_Slices", new Vector4(surface.Variant, surface.Variant, 5f / tiling, 0f));
        material.SetFloat("_Snow", SnowOf(surface.Visual));

        var style = Style();
        if (style != null && style.HasGroundMaterialArrays)
        {
            has.w = 1f;
            material.SetTexture("_GroundAlbedo", style.groundAlbedoArray);
            material.SetTexture("_GroundNormal", style.groundNormalArray);
            material.SetTexture("_GroundMask", style.groundMaskArray);
            var layers = style.ResolveGroundMaterials(biome);
            var shore = style.ResolveShoreMaterial(CampaignTerrainStyleProfile.ShoreEnvironmentFor(biome));
            var bank = style.ResolveShoreMaterial(CampaignShoreEnvironment.River);
            bool covered = layers.primary != CampaignGroundMaterial.BiomeBase; // savannah and swamp show little of their own texture
            material.SetVector("_Layers", new Vector4((int)(covered ? layers.primary : layers.secondary), (int)(covered ? layers.secondary : layers.detail), (int)shore.material, (int)bank.material));
            material.SetVector("_Amounts", new Vector4(covered ? 1.4f : 1f, 1f, 1f, 3.6f));
            material.SetColor("_ShoreTint", new Color(shore.tint.r, shore.tint.g, shore.tint.b, 1f));
        }
        material.SetVector("_Has", has);
        return material;
    }

    /// <summary>Timber, stone and earth, colored by the vertices of its mesh.</summary>
    public static Material BuiltMaterial(Material ground)
    {
        if (ground == null) return null;
        var material = new Material(ground) { name = "Battlefield Works" };
        material.SetFloat("_Built", 1f);
        return material;
    }

    public static Material MarkMaterial(string name, bool throughEverything = false, int later = 0)
    {
        var shader = Resources.Load<Shader>("BattlefieldMark");
        if (shader == null || !shader.isSupported) return null;
        var material = new Material(shader) { name = name };
        if (throughEverything) material.SetFloat("_ZTest", (float)CompareFunction.Always);
        material.renderQueue = (int)RenderQueue.Transparent + 20 + later;
        return material;
    }

    /// <summary>Battles look across less country than the campaign map, so their horizon fades sooner.</summary>
    public static void SetHaze(bool battle)
    {
        if (battle)
        {
            if (!hazeChanged) campaignHaze = Shader.GetGlobalVector(HazeId);
            hazeChanged = true;
            Shader.SetGlobalVector(HazeId, new Vector4(60f, 430f, .7f, .2f));
        }
        else if (hazeChanged)
        {
            hazeChanged = false;
            Shader.SetGlobalVector(HazeId, campaignHaze);
        }
    }
}

/// <summary>Collects simple solid parts into one colored mesh: palisades, walls, towers, huts and bridges.</summary>
public sealed class BattleWorks
{
    private readonly List<Vector3> vertices = new List<Vector3>(), normals = new List<Vector3>();
    private readonly List<Color> colors = new List<Color>();
    private readonly List<int> triangles = new List<int>();
    private readonly System.Random random;

    public BattleWorks(int seed) => random = new System.Random(seed);
    public float Any() => (float)random.NextDouble();

    private Color Shade(Color color) => color * (.86f + .28f * Any());

    private void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
    {
        Vector3 normal = Vector3.Cross(b - a, c - a);
        if (normal.sqrMagnitude < 1e-10f) normal = Vector3.Cross(b - a, d - a); // three-cornered
        normal = normal.normalized;
        int first = vertices.Count;
        vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
        for (int i = 0; i < 4; i++) { normals.Add(normal); colors.Add(color); }
        triangles.Add(first); triangles.Add(first + 1); triangles.Add(first + 2);
        triangles.Add(first); triangles.Add(first + 2); triangles.Add(first + 3);
    }

    /// <summary>A block standing on its foot. The top can be narrower than the bottom.</summary>
    public void Block(Vector3 foot, Vector3 size, Quaternion turn, Color color, float top = 1f, float topAcross = -1f)
    {
        if (topAcross < 0f) topAcross = top;
        color = Shade(color);
        float x = size.x * .5f, z = size.z * .5f;
        Vector3 P(float px, float py, float pz) => foot + turn * new Vector3(px, py, pz);
        Vector3 a = P(-x, 0f, -z), b = P(x, 0f, -z), c = P(x, 0f, z), d = P(-x, 0f, z);
        Vector3 e = P(-x * top, size.y, -z * topAcross), f = P(x * top, size.y, -z * topAcross), g = P(x * top, size.y, z * topAcross), h = P(-x * top, size.y, z * topAcross);
        Face(a, e, f, b, color); Face(b, f, g, c, color); Face(c, g, h, d, color); Face(d, h, e, a, color); Face(e, h, g, f, color);
    }

    /// <summary>A round post, pointed if wanted.</summary>
    public void Post(Vector3 foot, float height, float radius, Color color, float point = 0f, Quaternion? lean = null)
    {
        color = Shade(color);
        Quaternion turn = lean ?? Quaternion.Euler((Any() - .5f) * 5f, 0f, (Any() - .5f) * 5f);
        const int Sides = 6;
        Vector3 top = foot + turn * Vector3.up * height, tip = foot + turn * Vector3.up * (height + point);
        for (int i = 0; i < Sides; i++)
        {
            float a = i * Mathf.PI * 2f / Sides, b = (i + 1) * Mathf.PI * 2f / Sides;
            Vector3 from = turn * new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius, to = turn * new Vector3(Mathf.Cos(b), 0f, Mathf.Sin(b)) * radius;
            Face(foot + from, top + from * .9f, top + to * .9f, foot + to, color);
            Face(top + from * .9f, tip, tip, top + to * .9f, color * (point > 0f ? 1.25f : 1f));
        }
    }

    public void Beam(Vector3 from, Vector3 to, float thick, Color color)
    {
        Vector3 way = to - from;
        if (way.sqrMagnitude < 1e-6f) return;
        Block(from, new Vector3(thick, way.magnitude, thick), Quaternion.FromToRotation(Vector3.up, way), color);
    }

    /// <summary>A hut with a gabled roof of thatch.</summary>
    public void Hut(Vector3 foot, Quaternion turn, float size, Color wall, Color roof)
    {
        Vector3 body = new Vector3(2f, 1.25f, 2.6f) * size;
        Block(foot - Vector3.up * .4f, body + Vector3.up * .4f, turn, wall);
        float x = body.x * .68f, z = body.z * .6f, low = body.y * .86f, high = body.y * 1.95f;
        Vector3 P(float px, float py, float pz) => foot + turn * new Vector3(px, py, pz);
        Color light = Shade(roof), dark = Shade(roof);
        Face(P(-x, low, -z), P(-x, low, z), P(0f, high, z), P(0f, high, -z), light);
        Face(P(x, low, z), P(x, low, -z), P(0f, high, -z), P(0f, high, z), dark);
        Face(P(-x, low, z), P(-x, low, -z), P(0f, high * .97f, -z), P(0f, high * .97f, z), dark * .5f); // underside
        Face(P(x, low, -z), P(x, low, z), P(0f, high * .97f, z), P(0f, high * .97f, -z), dark * .5f);
        float gx = body.x * .5f, gz = body.z * .5f;
        Face(P(-gx, body.y, -gz), P(0f, high * .95f, -gz), P(0f, high * .95f, -gz), P(gx, body.y, -gz), wall);
        Face(P(gx, body.y, gz), P(0f, high * .95f, gz), P(0f, high * .95f, gz), P(-gx, body.y, gz), wall);
        Block(foot + turn * new Vector3(0f, 0f, -gz - .02f), new Vector3(.55f, .95f, .06f) * size, turn, wall * .35f);
    }

    public bool IsEmpty => vertices.Count == 0;

    public Mesh ToMesh(string name)
    {
        var mesh = new Mesh { name = name };
        if (vertices.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        for (int i = 0; i < colors.Count; i++) colors[i] = colors[i].linear;
        mesh.SetColors(colors);
        mesh.SetUVs(0, new Vector2[vertices.Count]);
        mesh.SetUVs(1, new Vector2[vertices.Count]);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        return mesh;
    }
}

/// <summary>A thin ring in the color of a side that lies on the ground around a unit.</summary>
public sealed class BattleGroundRing : MonoBehaviour
{
    private const int Segments = 54;
    private static Material material;
    private static readonly Vector4 Plain = new Vector4(.5f, .3f, .5f, .4f);
    private System.Func<Vector3, float> ground;
    private Mesh mesh;
    private MeshRenderer view;
    private MaterialPropertyBlock block;
    private Vector3[] vertices;
    private Vector3 builtAt;
    private bool built, selected;
    private float radius;
    private Color color;

    public static BattleGroundRing Create(Transform unit, Color color, float radius, System.Func<Vector3, float> ground)
    {
        var go = new GameObject("Selection Ring", typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(unit, false);
        var ring = go.AddComponent<BattleGroundRing>();
        ring.radius = radius;
        ring.color = color;
        ring.ground = ground;
        ring.Prepare();
        return ring;
    }

    private void Prepare()
    {
        if (material == null) material = BattlefieldScenery.MarkMaterial("Battlefield Unit Ring");
        block = new MaterialPropertyBlock();
        view = GetComponent<MeshRenderer>();
        view.sharedMaterial = material;
        view.shadowCastingMode = ShadowCastingMode.Off;
        view.enabled = material != null;
        mesh = new Mesh { name = "Unit Ring" };
        mesh.MarkDynamic();
        vertices = new Vector3[Segments * 3];
        var uv = new Vector2[vertices.Length];
        var triangles = new int[Segments * 12];
        for (int i = 0; i < Segments; i++)
        {
            uv[i * 3] = Vector2.zero; uv[i * 3 + 1] = Vector2.right; uv[i * 3 + 2] = Vector2.zero;
            int next = (i + 1) % Segments;
            for (int j = 0; j < 2; j++)
            {
                int t = i * 12 + j * 6, a = i * 3 + j, b = next * 3 + j;
                triangles[t] = a; triangles[t + 1] = b; triangles[t + 2] = a + 1;
                triangles[t + 3] = a + 1; triangles[t + 4] = b; triangles[t + 5] = b + 1;
            }
        }
        mesh.vertices = vertices;
        mesh.uv = uv;
        mesh.triangles = triangles;
        GetComponent<MeshFilter>().sharedMesh = mesh;
        Paint();
    }

    public void SetSelected(bool value)
    {
        if (selected == value) return;
        selected = value;
        built = false;
        Paint();
    }

    private void Paint()
    {
        Color shown = selected ? new Color(1f, .82f, .3f, 1f) : color;
        block.SetColor("_BaseColor", shown);
        block.SetVector("_Shape", new Vector4(0f, .15f, selected ? 1.2f : .85f, .6f));
        view.SetPropertyBlock(block);
    }

    private void LateUpdate()
    {
        Vector3 at = transform.position;
        if (built && (at - builtAt).sqrMagnitude < 1e-6f) return;
        built = true;
        builtAt = at;
        float width = selected ? .3f : .2f;
        for (int i = 0; i < Segments; i++)
        {
            float angle = i * Mathf.PI * 2f / Segments;
            var way = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            for (int j = 0; j < 3; j++)
            {
                Vector3 offset = way * (radius + (j - 1) * width);
                offset.y = (ground != null ? ground(at + offset) - at.y : 0f) + .07f;
                vertices[i * 3 + j] = offset;
            }
        }
        mesh.vertices = vertices;
        mesh.RecalculateBounds();
    }

    private void OnDestroy()
    {
        if (mesh != null) Destroy(mesh);
    }
}
