using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Small whirls of sand that wander over the deserts near the camera. Decoration only. The ripples and the sand that the wind
/// drives over the ground are part of the terrain shader (see DesertSand there).
/// </summary>
[DisallowMultipleComponent]
public sealed class DesertAmbience : MonoBehaviour
{
    [Range(0, 8)] public int whirls = 3;
    [Tooltip("They disappear when the camera is this far above the sea.")]
    [Min(10f)] public float highestView = 80f;
    [Tooltip("Color of the dust; the last value is how dense it is.")]
    public Color dust = new Color(0.80f, 0.62f, 0.42f, 0.62f);

    private sealed class Whirl
    {
        public Vector3 at;
        public float age, life, shown, number, size, heading, turn;
        public bool leaving;
    }

    private const int Sides = 20, Rings = 16;
    private static readonly int WhirlId = Shader.PropertyToID("_Whirl"), DustColorId = Shader.PropertyToID("_DustColor");
    private static readonly Vector2 Wind = new Vector2(0.94f, 0.34f); // the wind that piled up the ripples

    private readonly List<Whirl> live = new List<Whirl>();
    private HexMapChunkManager map;
    private TileSystem tiles;
    private Material material;
    private MaterialPropertyBlock block;
    private Mesh mesh;
    private float next;

    private void Awake() => map = GetComponent<HexMapChunkManager>();

    private void OnDestroy()
    {
        if (material != null) Destroy(material);
        if (mesh != null) Destroy(mesh);
    }

    private void LateUpdate()
    {
        if (map == null || !map.IsBuilt || map.Grid == null || map.PlanetGenerator == null || whirls <= 0) return;
        if (GameManager.Instance != null && GameManager.Instance.currentPlanetIndex != map.PlanetGenerator.planetIndex) return;
        if (map.CurrentTerrainLayer != GameManager.PlanetLayerType.Surface) { live.Clear(); return; }
        Camera view = Camera.main;
        if (view == null || view.cullingMask == 0) return;
        float sea = map.PlanetGenerator.SeaLevelWorldY, above = view.transform.position.y - sea;
        Vector3 forward = view.transform.forward;
        if (above > highestView || forward.y > -0.1f) { live.Clear(); return; }
        tiles = TileSystem.GetForPlanet(map.PlanetGenerator.planetIndex);
        if (tiles == null || !Prepare()) return;

        Vector3 middle = view.transform.position - forward * (above / forward.y);
        float range = Mathf.Clamp(above * 1.2f, 14f, 60f);
        next -= Time.deltaTime;
        if (live.Count < whirls && next <= 0f)
        {
            next = Random.Range(1.5f, 5f);
            TryStart(middle, range);
        }
        material.SetColor(DustColorId, dust);
        for (int i = live.Count - 1; i >= 0; i--)
        {
            Whirl whirl = live[i];
            Wander(whirl, sea, Time.deltaTime);
            if ((whirl.at - middle).sqrMagnitude > range * range * 6f) whirl.leaving = true;
            if (whirl.leaving && whirl.shown <= 0f) { live.RemoveAt(i); continue; }
            block.SetVector(WhirlId, new Vector4(whirl.age, Mathf.SmoothStep(0f, 1f, whirl.shown), whirl.number, whirl.turn));
            var place = Matrix4x4.TRS(whirl.at, Quaternion.identity, new Vector3(whirl.size, whirl.size * Mathf.Lerp(0.55f, 1f, whirl.shown), whirl.size));
            Graphics.RenderMesh(new RenderParams(material)
            {
                layer = map.gameObject.layer, matProps = block, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
                worldBounds = new Bounds(whirl.at + Vector3.up * (whirl.size * 0.5f), Vector3.one * (whirl.size * 2.2f)),
            }, mesh, 0, place);
        }
    }

    private bool Prepare()
    {
        if (material != null) return true;
        var shader = Resources.Load<Shader>("CampaignDust");
        if (shader == null || !shader.isSupported) { enabled = false; return false; }
        material = new Material(shader) { name = "Campaign Dust", hideFlags = HideFlags.DontSave };
        block = new MaterialPropertyBlock();

        // A funnel one unit high, wide at the foot where it lifts the sand, narrow above and open at the top.
        var vertices = new List<Vector3>();
        var uvs = new List<Vector2>();
        var triangles = new List<int>();
        for (int layer = 0; layer < 2; layer++) // an inner and an outer veil
            for (int r = 0; r <= Rings; r++)
            {
                float h = r / (float)Rings, radius = (0.035f + 0.20f * Mathf.Pow(h, 1.5f) + 0.10f * Mathf.Exp(-h * 22f)) * (layer == 0 ? 1f : 0.58f);
                for (int s = 0; s <= Sides; s++)
                {
                    float angle = s * Mathf.PI * 2f / Sides;
                    vertices.Add(new Vector3(Mathf.Cos(angle) * radius, h, Mathf.Sin(angle) * radius));
                    uvs.Add(new Vector2(s / (float)Sides, h));
                }
            }
        for (int layer = 0; layer < 2; layer++)
            for (int r = 0; r < Rings; r++)
                for (int s = 0; s < Sides; s++)
                {
                    int a = layer * (Rings + 1) * (Sides + 1) + r * (Sides + 1) + s, b = a + Sides + 1;
                    triangles.Add(a); triangles.Add(b); triangles.Add(a + 1);
                    triangles.Add(a + 1); triangles.Add(b); triangles.Add(b + 1);
                }
        mesh = new Mesh { name = "Campaign Dust", hideFlags = HideFlags.DontSave };
        mesh.SetVertices(vertices); mesh.SetUVs(0, uvs); mesh.SetTriangles(triangles, 0);
        mesh.bounds = new Bounds(Vector3.up * 0.5f, new Vector3(2f, 1.4f, 2f));
        mesh.UploadMeshData(true);
        return true;
    }

    private Vector3 OnMap(Vector3 world, out int index)
    {
        Vector3 local = map.transform.InverseTransformPoint(world);
        local.x = Mathf.Repeat(local.x + map.MapWidth * 0.5f, map.MapWidth) - map.MapWidth * 0.5f;
        index = map.Grid.GetTileAtPosition(local);
        return local;
    }

    private bool IsOpenDesert(int index)
    {
        HexTileData tile = index >= 0 ? tiles.GetTileData(index) : null;
        return tile != null && tile.biome == Biome.Desert && tile.isLand && !tile.isMountain && !tile.isRiver && !tile.isLake && FogOfWarSight.StateOf(tiles, index) != 0;
    }

    private void TryStart(Vector3 middle, float range)
    {
        for (int attempt = 0; attempt < 6; attempt++)
        {
            Vector2 spot = Random.insideUnitCircle * range;
            Vector3 at = middle + new Vector3(spot.x, 0f, spot.y);
            OnMap(at, out int index);
            if (!IsOpenDesert(index)) continue;
            live.Add(new Whirl
            {
                at = at, life = Random.Range(12f, 26f), number = Random.value * 50f, size = Random.Range(1.5f, 3.4f),
                heading = Mathf.Atan2(Wind.y, Wind.x) + Random.Range(-0.5f, 0.5f), turn = Random.value < 0.5f ? -1f : 1f
            });
            return;
        }
    }

    private void Wander(Whirl whirl, float sea, float dt)
    {
        whirl.age += dt;
        float way = whirl.heading + 0.9f * Mathf.Sin(whirl.age * 0.33f + whirl.number) + 0.4f * Mathf.Sin(whirl.age * 0.9f + whirl.number * 2f);
        whirl.at += new Vector3(Mathf.Cos(way), 0f, Mathf.Sin(way)) * (0.55f * dt);
        Vector3 local = OnMap(whirl.at, out int index);
        if (whirl.age > whirl.life || !IsOpenDesert(index)) whirl.leaving = true;
        if (index >= 0) whirl.at.y = Mathf.Max(sea, map.SampleRenderedTerrainSurfaceY(index, local.x, local.z)) - 0.03f;
        whirl.shown = Mathf.MoveTowards(whirl.shown, whirl.leaving ? 0f : 1f, dt / 2.2f);
    }
}
