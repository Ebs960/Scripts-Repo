using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Small flocks around the camera: gulls that circle over coasts, dark birds that cross forests and meadows, and
/// vultures that wheel over the desert.
/// Decoration only. They keep to land the player has explored.
/// </summary>
[DisallowMultipleComponent]
public sealed class AmbientBirds : MonoBehaviour
{
    [Range(0, 12)] public int flocks = 5;
    [Tooltip("Birds disappear when the camera is this far above the sea.")]
    [Min(10f)] public float highestView = 75f;

    private sealed class Flock
    {
        public bool gulls; // circles on stiff wings
        public bool vultures; // circles too, but dark and larger
        public Vector3 center, pivot;
        public float angle, radius, turn, speed, clearance, height, life, shown, phase;
        public int count;
        public bool leaving;
    }

    private const float FadeSeconds = 1.6f;
    private const int MostBirds = 12;
    private static readonly Color GullBody = new Color(0.80f, 0.80f, 0.78f), GullWing = new Color(0.42f, 0.46f, 0.50f), GullTip = new Color(0.03f, 0.03f, 0.035f);
    private static readonly Color DarkBody = new Color(0.035f, 0.030f, 0.028f), DarkWing = new Color(0.050f, 0.042f, 0.036f);

    private readonly List<Flock> live = new List<Flock>();
    private readonly List<Vector3> vertices = new List<Vector3>(), normals = new List<Vector3>();
    private readonly List<Color> colors = new List<Color>();
    private readonly List<int> triangles = new List<int>();
    private HexMapChunkManager map;
    private TileSystem tiles;
    private Material material;
    private Mesh mesh;
    private float nextFlock;

    private void Awake() => map = GetComponent<HexMapChunkManager>();

    private void OnDestroy()
    {
        if (material != null) Destroy(material);
        if (mesh != null) Destroy(mesh);
    }

    private void LateUpdate()
    {
        if (map == null || !map.IsBuilt || map.Grid == null || map.PlanetGenerator == null || flocks <= 0) return;
        if (GameManager.Instance != null && GameManager.Instance.currentPlanetIndex != map.PlanetGenerator.planetIndex) return;
        // Only worlds with grass and trees have birds.
        if (map.PlanetGenerator.planetType != PlanetType.Earth || map.CurrentTerrainLayer != GameManager.PlanetLayerType.Surface) { live.Clear(); return; }
        Camera view = Camera.main;
        if (view == null || view.cullingMask == 0) return;
        float sea = map.PlanetGenerator.SeaLevelWorldY;
        float above = view.transform.position.y - sea;
        Vector3 forward = view.transform.forward;
        if (above > highestView || forward.y > -0.1f) { live.Clear(); return; }
        tiles = TileSystem.GetForPlanet(map.PlanetGenerator.planetIndex);
        if (tiles == null || !Prepare()) return;

        Vector3 middle = view.transform.position - forward * (above / forward.y);
        float range = Mathf.Clamp(above * 1.5f, 18f, 70f);
        nextFlock -= Time.deltaTime;
        if (live.Count < flocks && nextFlock <= 0f)
        {
            nextFlock = Random.Range(0.8f, 3f);
            TryStart(middle, range);
        }
        vertices.Clear(); normals.Clear(); colors.Clear(); triangles.Clear();
        for (int i = live.Count - 1; i >= 0; i--)
        {
            Flock flock = live[i];
            Fly(flock, sea, Time.deltaTime);
            if ((flock.center - middle).sqrMagnitude > range * range * 6f) flock.leaving = true;
            if (flock.leaving && flock.shown <= 0f) { live.RemoveAt(i); continue; }
            Build(flock);
        }
        if (vertices.Count == 0) return;
        mesh.Clear();
        mesh.SetVertices(vertices); mesh.SetNormals(normals); mesh.SetColors(colors); mesh.SetTriangles(triangles, 0);
        Graphics.RenderMesh(new RenderParams(material)
        {
            layer = map.gameObject.layer,
            worldBounds = mesh.bounds,
            shadowCastingMode = ShadowCastingMode.On,
            receiveShadows = false,
        }, mesh, 0, Matrix4x4.identity);
    }

    private bool Prepare()
    {
        if (material != null) return true;
        var shader = Resources.Load<Shader>("CampaignBirds");
        if (shader == null || !shader.isSupported) { enabled = false; return false; }
        material = new Material(shader) { name = "Campaign Birds", hideFlags = HideFlags.DontSave };
        mesh = new Mesh { name = "Campaign Birds", hideFlags = HideFlags.DontSave };
        mesh.MarkDynamic();
        return true;
    }

    private HexTileData TileAt(Vector3 world, out int index)
    {
        Vector3 local = map.transform.InverseTransformPoint(world);
        local.x = Mathf.Repeat(local.x + map.MapWidth * 0.5f, map.MapWidth) - map.MapWidth * 0.5f;
        index = map.Grid.GetTileAtPosition(local);
        return index >= 0 ? tiles.GetTileData(index) : null;
    }

    private void TryStart(Vector3 middle, float range)
    {
        Vector2 spot = Random.insideUnitCircle * range;
        Vector3 at = middle + new Vector3(spot.x, 0f, spot.y);
        HexTileData tile = TileAt(at, out int index);
        if (tile == null || tile.isMountain || FogOfWarSight.StateOf(tiles, index) == 0) return;

        bool coast = false;
        foreach (int n in tiles.GetNeighbors(index))
        {
            HexTileData other = tiles.GetTileData(n);
            if (other != null && other.IsWaterTile != tile.IsWaterTile) { coast = true; break; }
        }
        bool green = !tile.IsWaterTile && (tile.biome == Biome.Temperate || tile.biome == Biome.Tropical || tile.biome == Biome.Plains
            || tile.biome == Biome.Savannah || tile.biome == Biome.Swamp);
        bool desert = !coast && tile.biome == Biome.Desert;
        if (!coast && !green && !desert) return;
        bool circles = coast || desert;

        var flock = new Flock
        {
            gulls = circles, vultures = desert, phase = Random.value * 100f, angle = Random.value * Mathf.PI * 2f,
            count = desert ? Random.Range(2, 4) : coast ? Random.Range(2, 6) : Random.Range(5, MostBirds + 1),
            clearance = desert ? Random.Range(4.2f, 6f) : coast ? Random.Range(3f, 4.6f) : Random.Range(2.8f, 4f),
            speed = desert ? Random.Range(1.7f, 2.3f) : coast ? Random.Range(2.6f, 3.6f) : Random.Range(4.4f, 6f),
            life = circles ? Random.Range(18f, 40f) : Random.Range(9f, 16f),
        };
        flock.radius = circles ? Random.Range(3.5f, 7.5f) : Random.Range(45f, 90f);
        flock.turn = Random.value < 0.5f ? -1f : 1f;
        flock.pivot = at - new Vector3(Mathf.Cos(flock.angle), 0f, Mathf.Sin(flock.angle)) * flock.radius;
        flock.center = at;
        flock.height = float.NaN;
        live.Add(flock);
    }

    private void Fly(Flock flock, float sea, float dt)
    {
        flock.angle += flock.turn * flock.speed / flock.radius * dt;
        flock.life -= dt;
        // Gulls let their circle drift along the shore.
        if (flock.gulls) flock.pivot += new Vector3(Mathf.Sin(flock.phase + flock.life * 0.11f), 0f, Mathf.Cos(flock.phase * 1.7f + flock.life * 0.09f)) * (0.35f * dt);
        Vector3 at = flock.pivot + new Vector3(Mathf.Cos(flock.angle), 0f, Mathf.Sin(flock.angle)) * flock.radius;

        HexTileData tile = TileAt(at, out int index);
        if (flock.life <= 0f || tile == null || FogOfWarSight.StateOf(tiles, index) == 0) flock.leaving = true;
        float ground = sea;
        if (tile != null)
        {
            Vector3 local = map.transform.InverseTransformPoint(at);
            local.x = Mathf.Repeat(local.x + map.MapWidth * 0.5f, map.MapWidth) - map.MapWidth * 0.5f;
            ground = Mathf.Max(sea, map.SampleRenderedTerrainSurfaceY(index, local.x, local.z));
        }
        float wanted = ground + flock.clearance + 0.35f * Mathf.Sin(Time.time * 0.5f + flock.phase);
        flock.height = float.IsNaN(flock.height) ? wanted : Mathf.Lerp(flock.height, wanted, 1f - Mathf.Exp(-1.6f * dt));
        at.y = flock.height;
        flock.center = at;
        flock.shown = Mathf.MoveTowards(flock.shown, flock.leaving ? 0f : 1f, dt / FadeSeconds);
    }

    private void Build(Flock flock)
    {
        float heading = flock.angle + flock.turn * Mathf.PI * 0.5f;
        var ahead = new Vector3(Mathf.Cos(heading), 0f, Mathf.Sin(heading));
        var side = new Vector3(ahead.z, 0f, -ahead.x);
        float time = Time.time;
        for (int i = 0; i < flock.count; i++)
        {
            float a = Hash(flock.phase, i, 1), b = Hash(flock.phase, i, 2), c = Hash(flock.phase, i, 3);
            Vector3 offset;
            float size, flap, glide;
            if (flock.gulls)
            {
                offset = side * ((a - 0.5f) * 4.5f) + ahead * ((b - 0.5f) * 5f) + Vector3.up * ((c - 0.5f) * 1.2f);
                size = (0.62f + 0.12f * c) * (flock.vultures ? 1.3f : 1f);
                flap = flock.vultures ? 3.2f + a : 5.2f + a;
                glide = flock.vultures ? Mathf.SmoothStep(0.05f, 0.9f, Mathf.Clamp01(1.8f * Mathf.Sin(time * 0.4f + a * 40f) - 0.9f))
                    : Mathf.SmoothStep(0.12f, 1f, Mathf.Clamp01(0.5f + 1.4f * Mathf.Sin(time * 0.55f + a * 40f)));
            }
            else
            {
                int row = (i + 1) / 2, wing = i % 2 == 0 ? 1 : -1;
                offset = side * (wing * row * 0.55f + (a - 0.5f) * 0.45f) - ahead * (row * 0.62f + (b - 0.5f) * 0.4f) + Vector3.up * ((c - 0.5f) * 0.4f);
                size = 0.40f + 0.07f * c;
                flap = 9f + 1.5f * a;
                glide = 1f;
            }
            offset += new Vector3(Mathf.Sin(time * 0.9f + a * 20f), Mathf.Sin(time * 1.3f + b * 20f) * 0.5f, Mathf.Cos(time * 0.8f + c * 20f)) * 0.16f;
            float bank = flock.turn * (flock.gulls ? 0.42f : 0.06f) + 0.12f * Mathf.Sin(time * 0.7f + b * 30f);
            Bird(flock.center + offset, ahead, side, bank, size * Mathf.SmoothStep(0f, 1f, flock.shown),
                time * flap + a * 30f, glide, flock.gulls && !flock.vultures);
        }
    }

    private static float Hash(float seed, int i, int k)
    {
        float v = Mathf.Sin(seed * 12.9898f + i * 78.233f + k * 37.719f) * 43758.547f;
        return v - Mathf.Floor(v);
    }

    // A bird one unit across its wings, before scaling.
    private void Bird(Vector3 at, Vector3 ahead, Vector3 side, float bank, float size, float beat, float strength, bool gull)
    {
        if (size < 0.01f) return;
        Vector3 up = Vector3.up * Mathf.Cos(bank) + side * Mathf.Sin(bank);
        Vector3 right = Vector3.Cross(up, ahead);
        float elbow = (0.05f + 0.11f * Mathf.Sin(beat) * strength), tip = elbow + 0.03f + 0.17f * Mathf.Sin(beat - 0.7f) * strength - (gull ? 0.05f : 0f);
        Vector3 P(float x, float y, float z) => at + (right * x + up * y + ahead * z) * size;
        Color body = gull ? GullBody : DarkBody, wing = gull ? GullWing : DarkWing, end = gull ? GullTip : DarkWing;

        Vector3 beak = P(0f, 0f, 0.31f), top = P(0f, 0.055f, 0.04f), low = P(0f, -0.055f, 0.02f), rump = P(0f, 0.01f, -0.2f);
        for (int s = -1; s <= 1; s += 2)
        {
            Vector3 shoulder = P(s * 0.05f, 0.015f, 0.12f), hip = P(s * 0.045f, 0.01f, -0.07f);
            Vector3 bend = P(s * 0.25f, elbow, 0.15f), back = P(s * 0.25f, elbow, 0.0f), point = P(s * 0.5f, tip, -0.03f);
            Face(beak, top, shoulder, body, body); Face(beak, shoulder, low, body, body);
            Face(shoulder, top, hip, body, body); Face(shoulder, hip, low, body, body);
            Face(top, rump, hip, body, body); Face(hip, rump, low, body, body);
            Face(shoulder, bend, hip, wing, wing); Face(bend, back, hip, wing, wing);
            Face(bend, point, back, wing, end);
            Face(rump, P(s * 0.07f, 0.012f, -0.31f), P(0f, 0.012f, -0.29f), body, end);
        }
    }

    // The second corner takes the end color: that is where wing tips are.
    private void Face(Vector3 a, Vector3 b, Vector3 c, Color color, Color end)
    {
        Vector3 normal = Vector3.Cross(b - a, c - a).normalized;
        int first = vertices.Count;
        vertices.Add(a); vertices.Add(b); vertices.Add(c);
        normals.Add(normal); normals.Add(normal); normals.Add(normal);
        colors.Add(color); colors.Add(end); colors.Add(color);
        triangles.Add(first); triangles.Add(first + 1); triangles.Add(first + 2);
    }
}
