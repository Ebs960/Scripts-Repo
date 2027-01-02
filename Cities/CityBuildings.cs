using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The houses, streets and great buildings of a city on the map. They follow the City they belong to and are never saved:
/// the plan comes from the tile, the number of houses from the city level, and the great buildings from what has been built.
/// All houses are merged into one mesh, so a big city costs no more draw calls than a village.
/// </summary>
[DisallowMultipleComponent]
public sealed class CityBuildings : MonoBehaviour
{
    private const float RiseSeconds = 1.6f;
    private const int GroundCells = 44, WearSize = 192;

    private sealed class Landmark
    {
        public CityLandmark kind;
        public int number;
        public CityPlot plot;
    }

    private sealed class Rising
    {
        public Transform body;
        public Vector3 scale;
        public float start;
    }

    private static readonly int WearId = Shader.PropertyToID("_Wear");
    private static readonly int PavedId = Shader.PropertyToID("_Paved");
    private static readonly List<CombineInstance> parts = new List<CombineInstance>();
    private static Mesh block;
    private static Material stone, earth;
    private static int lastBuild = -1;

    private City city;
    private CityKit kit;                // what new houses look like
    private CityVisualPeriod period;
    private CityPlan plan;
    private int planTile = -1;
    private float radius;               // of a tile, in world units
    private Vector3 middle;             // of the tile, where the heights were measured
    private readonly List<CityPlot> land = new List<CityPlot>();            // plots that can be built on, the best first
    private readonly List<CityPlot> dryLand = new List<CityPlot>();         // plots of the plan that are neither wet nor steep
    private readonly List<CityKit> houses = new List<CityKit>();            // the kit each standing house came from
    private readonly List<Landmark> landmarks = new List<Landmark>();
    private readonly List<Rising> rising = new List<Rising>();
    private CityKit landmarkKit;
    private CityWallKit walls;
    private CityRing ring;              // where the walls stand, null without walls
    private bool moat;
    private int replacedOn = -1;
    private bool changed, sudden = true;
    private float nextLook;

    private MeshFilter near, far, ground;
    private MeshRenderer nearRenderer, farRenderer, groundRenderer;
    private LODGroup levels;
    private Texture2D wear;
    private CityFire fire;

    /// <summary>
    /// Shows the city as it is now. Growth and new great buildings appear at once; houses of an older era or another culture are
    /// replaced a few every turn. With force everything is set up anew, as after loading a game.
    /// </summary>
    public void Show(City owner, CityKit newest, CityVisualPeriod era, bool force)
    {
        if (city != owner)
        {
            city = owner;
            city.OnBuildingCompleted += (_, _) => changed = true;
            city.OnBuildingRemoved += (_, _, _) => changed = true;
        }
        kit = newest;
        period = era;
        if (force)
        {
            planTile = -1;
            sudden = true;
        }
        changed = true;
    }

    /// <summary>Flames and smoke over a part of the city. Nothing is lost: this is what a sack or a raid looks like.</summary>
    public void Burn(float share, float seconds)
    {
        if (fire == null)
        {
            var body = new GameObject("City Fire");
            body.transform.SetParent(transform, false);
            fire = body.AddComponent<CityFire>();
        }
        fire.Burn(Roofs(), share, seconds);
    }

    private List<Vector4> Roofs()
    {
        var roofs = new List<Vector4>();
        for (int i = 0; i < houses.Count && i < land.Count; i++)
        {
            var house = House(i, out var pose, out _);
            if (house != null) roofs.Add(Roof(land[i], house.height * pose.lossyScale.y));
        }
        foreach (var landmark in landmarks)
        {
            var piece = landmarkKit?.Landmark(landmark.kind, landmark.number, out _);
            if (piece != null) roofs.Add(Roof(landmark.plot, piece.height * CityPlan.House * radius * .7f));
        }
        return roofs;
    }

    private Vector4 Roof(CityPlot plot, float height)
    {
        float floor = Stand(plot, .65f, out _);
        return new Vector4(plot.place.x * radius, floor + height * .8f, plot.place.y * radius, plot.width * radius);
    }

    private HexMapChunkManager Map() => city != null ? (TileSystem.GetForPlanet(city.planetIndex) ?? TileSystem.Instance)?.ResolveTerrainRenderer() : null;

    private void Update()
    {
        if (rising.Count > 0) Rise();
        // One city is rebuilt per frame, so that a turn in which many of them grow does not stall.
        if (!changed || Time.unscaledTime < nextLook || lastBuild == Time.frameCount) return;
        if (!Build()) nextLook = Time.unscaledTime + .5f;
        else
        {
            lastBuild = Time.frameCount;
            changed = false;
        }
    }

    private void OnDestroy()
    {
        if (near != null) Destroy(near.sharedMesh);
        if (far != null) Destroy(far.sharedMesh);
        if (ground != null) Destroy(ground.sharedMesh);
        if (wear != null) Destroy(wear);
    }

    private bool Build()
    {
        var map = Map();
        if (map == null || city.centerTileIndex < 0 || kit == null || !map.TryGetGround(city.transform.position, out float height)) return false;
        middle = new Vector3(city.transform.position.x, height, city.transform.position.z);
        Fit();
        bool first = planTile != city.centerTileIndex;
        if (first)
        {
            planTile = city.centerTileIndex;
            radius = map.VegetationHexRadius * Mathf.Abs(map.transform.lossyScale.x);
            plan = new CityPlan(unchecked(planTile * 7919 + map.PlanetGenerator.Seed));
            Survey(map);
            houses.Clear();
        }
        bool quick = sudden || first;
        sudden = false;
        int standing = houses.Count;

        Replace(quick);
        PlaceLandmarks();
        PlaceWalls();
        ShareLand(map);
        int wanted = Mathf.Min(CityPlan.Houses(city.level), land.Count);
        if (houses.Count > wanted) houses.RemoveRange(wanted, houses.Count - wanted);
        while (houses.Count < wanted) houses.Add(kit);

        foreach (var house in rising) Destroy(house.body.gameObject);
        rising.Clear();
        int solid = quick || !nearRenderer.isVisible && !farRenderer.isVisible ? houses.Count : Mathf.Min(standing, houses.Count);
        Merge(solid);
        for (int i = solid; i < houses.Count; i++) StartRising(i);
        LayGround(first);
        map.NotifyWrapObjectMoved(city.gameObject);
        return true;
    }

    /// <summary>A house that is out of date makes way for a new one, about one in eight every turn.</summary>
    private void Replace(bool all)
    {
        int old = 0;
        foreach (var house in houses) if (house != kit) old++;
        int turn = GameManager.Instance != null ? GameManager.Instance.currentTurn : 0;
        int swaps = all ? old : replacedOn != turn ? Mathf.Max(2, houses.Count / 8) : 0;
        if (old > 0 && swaps > 0) replacedOn = turn;
        for (int i = 0; i < houses.Count && swaps > 0; i++)
        {
            if (houses[i] == kit) continue;
            houses[i] = kit;
            swaps--;
            old--;
        }
        if (landmarkKit == null || all || old <= houses.Count / 2) landmarkKit = kit;
    }

    private void PlaceLandmarks()
    {
        landmarks.Clear();
        var numbers = new Dictionary<CityLandmark, int>();
        var taken = new List<CityPlot>();
        foreach (var (data, _) in city.builtBuildings)
        {
            var kind = KindOf(data);
            if (kind == CityLandmark.None || landmarks.Count >= plan.sites.Count * 2) continue;
            numbers.TryGetValue(kind, out int number);
            numbers[kind] = number + 1;
            var piece = landmarkKit.Landmark(kind, number, out bool again);
            if (piece == null) continue;
            float scale = CityPlan.House * (again ? .72f : 1f);
            landmarks.Add(new Landmark { kind = kind, number = number, plot = plan.Site(piece.size.x * scale, piece.size.y * scale, taken) });
            taken.Add(landmarks[landmarks.Count - 1].plot);
        }
    }

    private static CityLandmark KindOf(BuildingData data)
    {
        // A civilization's own version of a building looks like the building it stands for.
        for (int i = 0; data != null && i < 4; i++, data = data.replacesBuilding)
        {
            if (data.cityLandmark != CityLandmark.None) return data.cityLandmark;
        }
        return CityLandmark.None;
    }

    private bool Covered(CityPlot plot)
    {
        foreach (var landmark in landmarks) if (plot.Meets(landmark.plot)) return true;
        return ring != null && ring.Meets(plot);
    }

    /// <summary>Great buildings and walls come first, then houses inside the walls, and only then those outside.</summary>
    private void ShareLand(HexMapChunkManager map)
    {
        land.Clear();
        foreach (var plot in dryLand) if (!Covered(plot) && (ring == null || ring.Holds(plot.place))) land.Add(plot);
        if (ring == null) return;
        var taken = new List<CityPlot>(land);
        foreach (var landmark in landmarks) taken.Add(landmark.plot);
        foreach (var plot in plan.Crowd(ring, taken)) if (Buildable(map, plot)) land.Add(plot);
        foreach (var plot in dryLand) if (!Covered(plot) && !ring.Holds(plot.place)) land.Add(plot);
    }

    private void PlaceWalls()
    {
        var kind = CityWall.None;
        moat = false;
        foreach (var (built, _) in city.builtBuildings)
        {
            var data = built;
            for (int i = 0; data != null && i < 4 && data.cityWall == CityWall.None; i++) data = data.replacesBuilding;
            if (data == null) continue;
            if (data.cityWall > kind) kind = data.cityWall;
            moat |= data.cityMoat;
        }
        walls = CityWallKit.For(kind, landmarkKit);
        ring = null;
        if (walls == null) return;
        float inside = 0f;
        foreach (var landmark in landmarks) inside = Mathf.Max(inside, landmark.plot.place.magnitude + landmark.plot.depth * .5f);
        ring = plan.Ring(CityPlan.Houses(city.level), inside, landmarkKit.culture == "East Asian", walls.gate.size.x * CityPlan.House, walls.tower.size.x * CityPlan.House,
            (walls.wall.size.y + .25f) * CityPlan.House, (walls.tower.size.y * .72f + (moat ? .9f : 0f)) * CityPlan.House);
        if (moat) ring.moat = ring.Around(walls.wall.size.y * .5f * CityPlan.House + .065f, .012f);
    }

    // ---- the land ----

    /// <summary>Houses stand upright in a world that is not turned or scaled, whatever the City object is.</summary>
    private void Fit()
    {
        if (near == null)
        {
            near = Part("Houses", out nearRenderer);
            far = Part("Houses Far", out farRenderer);
            ground = Part("Streets", out groundRenderer);
            groundRenderer.shadowCastingMode = ShadowCastingMode.Off;
            levels = gameObject.AddComponent<LODGroup>();
            levels.SetLODs(new[] { new LOD(.17f, new Renderer[] { nearRenderer, groundRenderer }), new LOD(.002f, new Renderer[] { farRenderer, groundRenderer }) });
        }
        var above = transform.parent != null ? transform.parent.lossyScale : Vector3.one;
        transform.localScale = new Vector3(1f / above.x, 1f / above.y, 1f / above.z);
        transform.SetPositionAndRotation(middle, Quaternion.identity);
    }

    private MeshFilter Part(string title, out MeshRenderer drawn)
    {
        var part = new GameObject(title) { layer = city.gameObject.layer };
        part.transform.SetParent(transform, false);
        drawn = part.AddComponent<MeshRenderer>();
        drawn.allowOcclusionWhenDynamic = false;
        return part.AddComponent<MeshFilter>();
    }

    private bool Height(HexMapChunkManager map, Vector2 place, out float height)
    {
        bool found = map.TryGetGround(new Vector3(middle.x + place.x * radius, middle.y, middle.z + place.y * radius), out height);
        height -= middle.y;
        return found;
    }

    private bool Dry(HexMapChunkManager map, Vector2 place, out float height)
    {
        float water = map.PlanetGenerator.SeaLevelWorldY - middle.y + .04f * radius / 3.88f;
        if (!Height(map, place, out height) || height <= water) return false;
        return !map.TrySampleRiverDistance(planTile, middle.x + place.x * radius, middle.z + place.y * radius, out float river, out float channel) || river > channel * 1.05f;
    }

    private void Survey(HexMapChunkManager map)
    {
        dryLand.Clear();
        foreach (var plot in plan.plots) if (Buildable(map, plot)) dryLand.Add(plot);
    }

    /// <summary>Nobody builds in the water, in a river or on a steep slope.</summary>
    private bool Buildable(HexMapChunkManager map, CityPlot plot)
    {
        float low = float.MaxValue, high = float.MinValue;
        for (int i = 0; i < 5; i++)
        {
            if (!Dry(map, i < 4 ? plot.Corner(i) : plot.place, out float height)) return false;
            low = Mathf.Min(low, height);
            high = Mathf.Max(high, height);
        }
        return high - low < CityPlan.House * radius * .8f;
    }

    /// <summary>Height of the floor of a building on this plot, and of the lowest ground below it.</summary>
    private float Stand(CityPlot plot, float up, out float low)
    {
        low = 0f;
        float high = 0f;
        var map = Map();
        if (map == null) return 0f;
        low = float.MaxValue;
        high = float.MinValue;
        for (int i = 0; i < 5; i++)
        {
            if (!Height(map, i < 4 ? plot.Corner(i) : plot.place, out float height)) continue;
            low = Mathf.Min(low, height);
            high = Mathf.Max(high, height);
        }
        if (low > high) low = high = 0f;
        return Mathf.Lerp(low, high, up);
    }

    // ---- the houses ----

    private static Matrix4x4 Pose(CityPlot plot, float floor, float scale, float radius)
    {
        var deep = new Vector3(-plot.along.y, 0f, plot.along.x);
        return Matrix4x4.TRS(new Vector3(plot.place.x * radius, floor, plot.place.y * radius), Quaternion.LookRotation(deep, Vector3.up), Vector3.one * scale);
    }

    private CityPiece House(int index, out Matrix4x4 pose, out float low)
    {
        var plot = land[index];
        var piece = houses[index].HouseFor(plot.width / CityPlan.House, plot.depth / CityPlan.House, CityPlan.Style(index, houses.Count), index, out float scale);
        pose = Pose(plot, Stand(plot, .65f, out low), scale * CityPlan.House * radius, radius);
        return piece;
    }

    private void Merge(int count)
    {
        var nearParts = new Dictionary<Material, List<CombineInstance>>();
        var farParts = new Dictionary<Material, List<CombineInstance>>();
        for (int i = 0; i < count; i++)
        {
            var piece = House(i, out var pose, out float low);
            if (piece != null) Add(piece, pose, low, nearParts, farParts);
        }
        foreach (var landmark in landmarks)
        {
            var piece = landmarkKit.Landmark(landmark.kind, landmark.number, out bool again);
            if (piece == null) continue;
            float floor = Stand(landmark.plot, .8f, out float low);
            Add(piece, Pose(landmark.plot, floor, CityPlan.House * radius * (again ? .72f : 1f), radius), low, nearParts, farParts);
        }
        if (ring != null) RaiseWalls(nearParts, farParts);
        Fill(near, nearRenderer, nearParts);
        Fill(far, farRenderer, farParts);
        levels.RecalculateBounds();
    }

    /// <summary>Walls follow the ground. Where there is water they end, and the water guards the city.</summary>
    private void RaiseWalls(Dictionary<Material, List<CombineInstance>> nearParts, Dictionary<Material, List<CombineInstance>> farParts)
    {
        var map = Map();
        if (map == null) return;
        float scale = CityPlan.House * radius;
        foreach (var plot in ring.walls)
        {
            if (!Dry(map, plot.place, out float between) || !Dry(map, plot.place - plot.along * (plot.width * .5f), out float start) || !Dry(map, plot.place + plot.along * (plot.width * .5f), out float end)) continue;
            float floor = Mathf.Max((start + end) * .5f, between - .1f * scale);
            var lean = Matrix4x4.identity;
            lean.m10 = (end - start) / (plot.width * radius);
            var pose = Pose(plot, floor, 1f, radius) * lean * Matrix4x4.Scale(new Vector3(plot.width * radius / walls.wall.size.x, scale, scale));
            Collect(nearParts, walls.wall.material, walls.wall.near, pose * walls.wall.nearPose);
            Collect(farParts, walls.wall.material, walls.wall.far, pose * walls.wall.farPose);
        }
        foreach (var plot in ring.towers) Stand(map, walls.tower, plot, scale, nearParts, farParts);
        foreach (var plot in ring.gates) Stand(map, walls.gate, plot, scale, nearParts, farParts);
    }

    private void Stand(HexMapChunkManager map, CityPiece piece, CityPlot plot, float scale, Dictionary<Material, List<CombineInstance>> nearParts, Dictionary<Material, List<CombineInstance>> farParts)
    {
        if (!Dry(map, plot.place, out _)) return;
        var pose = Pose(plot, Stand(plot, .5f, out _), scale, radius);
        Collect(nearParts, piece.material, piece.near, pose * piece.nearPose);
        Collect(farParts, piece.material, piece.far, pose * piece.farPose);
    }

    private static void Add(CityPiece piece, Matrix4x4 pose, float low, Dictionary<Material, List<CombineInstance>> nearParts, Dictionary<Material, List<CombineInstance>> farParts)
    {
        Collect(nearParts, piece.material, piece.near, pose * piece.nearPose);
        Collect(farParts, piece.material, piece.far, pose * piece.farPose);
        // A foot of stone fills the gap to the ground on the lower side.
        float scale = pose.lossyScale.y, floor = pose.m13, down = Mathf.Max(.02f, floor - low + .06f);
        var foot = pose * Matrix4x4.TRS(new Vector3(0f, .02f - down / scale * .5f, 0f), Quaternion.identity, new Vector3(piece.size.x * .94f, down / scale, piece.size.y * .94f));
        if (stone == null)
        {
            stone = new Material(piece.material) { name = "City Stone", hideFlags = HideFlags.DontSave };
            foreach (string map in new[] { "_BaseColorMap", "_MainTex", "_MaskMap", "_NormalMap" }) if (stone.HasProperty(map)) stone.SetTexture(map, null);
            if (stone.HasProperty("_BaseColor")) stone.SetColor("_BaseColor", new Color(.42f, .38f, .33f));
            if (stone.HasProperty("_Smoothness")) stone.SetFloat("_Smoothness", .05f);
        }
        if (block == null) block = Block();
        Collect(nearParts, stone, block, foot);
    }

    private static void Collect(Dictionary<Material, List<CombineInstance>> all, Material material, Mesh mesh, Matrix4x4 pose)
    {
        if (!all.TryGetValue(material, out var list)) all[material] = list = new List<CombineInstance>();
        list.Add(new CombineInstance { mesh = mesh, transform = pose });
    }

    private static void Fill(MeshFilter filter, MeshRenderer drawn, Dictionary<Material, List<CombineInstance>> all)
    {
        var old = filter.sharedMesh;
        var materials = new List<Material>();
        parts.Clear();
        foreach (var pair in all)
        {
            var one = new Mesh { indexFormat = IndexFormat.UInt32 };
            one.CombineMeshes(pair.Value.ToArray(), true, true);
            parts.Add(new CombineInstance { mesh = one });
            materials.Add(pair.Key);
        }
        var mesh = new Mesh { name = "City", indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.DontSave };
        mesh.CombineMeshes(parts.ToArray(), false, false);
        mesh.RecalculateBounds();
        mesh.UploadMeshData(true);
        foreach (var part in parts) Destroy(part.mesh);
        parts.Clear();
        filter.sharedMesh = mesh;
        drawn.sharedMaterials = materials.ToArray();
        if (old != null) Destroy(old);
    }

    private static Mesh Block()
    {
        var mesh = new Mesh { name = "City Foot", hideFlags = HideFlags.DontSave };
        var corners = new List<Vector3>();
        var normals = new List<Vector3>();
        var triangles = new List<int>();
        foreach (var face in new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right, Vector3.up })
        {
            var up = face == Vector3.up ? Vector3.forward : Vector3.up;
            var right = Vector3.Cross(up, face);
            int first = corners.Count;
            for (int i = 0; i < 4; i++)
            {
                corners.Add((face + right * (i == 0 || i == 3 ? -1f : 1f) + up * (i < 2 ? -1f : 1f)) * .5f);
                normals.Add(face);
            }
            triangles.AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
        }
        mesh.SetVertices(corners);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, new Vector2[corners.Count]);
        mesh.SetTriangles(triangles, 0);
        return mesh;
    }

    // ---- new houses are put up in front of the player ----

    private void StartRising(int index)
    {
        var piece = House(index, out var pose, out _);
        if (piece == null) return;
        var body = new GameObject("New House") { layer = city.gameObject.layer };
        body.transform.SetParent(transform, false);
        body.transform.localPosition = pose.GetColumn(3);
        body.transform.localRotation = pose.rotation;
        var model = new GameObject("Model") { layer = body.layer };
        model.transform.SetParent(body.transform, false);
        model.transform.localPosition = piece.nearPose.GetColumn(3);
        model.transform.localRotation = piece.nearPose.rotation;
        model.transform.localScale = piece.nearPose.lossyScale;
        model.AddComponent<MeshFilter>().sharedMesh = piece.near;
        model.AddComponent<MeshRenderer>().sharedMaterial = piece.material;
        body.transform.localScale = Vector3.zero;
        rising.Add(new Rising { body = body.transform, scale = pose.lossyScale, start = Time.time + rising.Count * .25f });
    }

    private void Rise()
    {
        bool all = true;
        foreach (var house in rising)
        {
            float age = Mathf.Clamp01((Time.time - house.start) / RiseSeconds);
            all &= age >= 1f;
            float up = 1f - (1f - age) * (1f - age) * (1f - age);
            float wide = Mathf.Min(1f, age * 5f);
            house.body.localScale = new Vector3(house.scale.x * wide, house.scale.y * up, house.scale.z * wide);
        }
        if (!all) return;
        foreach (var house in rising) Destroy(house.body.gameObject);
        rising.Clear();
        Merge(houses.Count);
        Map()?.NotifyWrapObjectMoved(city.gameObject);
    }

    // ---- streets and trodden ground ----

    private void LayGround(bool measure)
    {
        if (measure || ground.sharedMesh == null) Drape();
        float reach = CityPlan.Market;
        for (int i = 0; i < houses.Count; i++) reach = Mathf.Max(reach, land[i].place.magnitude + CityPlan.House * .6f);
        foreach (var landmark in landmarks) reach = Mathf.Max(reach, landmark.plot.place.magnitude + landmark.plot.depth * .5f);
        if (ring != null) foreach (var gate in ring.gates) reach = Mathf.Max(reach, gate.place.magnitude + CityPlan.House);

        // Red: how worn the ground is. Green: how much of that is street, which later eras pave. Blue: water of the moat.
        var worn = new Vector3[WearSize * WearSize];
        for (int i = 0; i < plan.streets.Count; i++)
        {
            float end = ring != null ? Mathf.Min(reach + .05f, ring.ends[i]) : reach + .05f;
            foreach (var point in plan.streets[i]) if (point.magnitude < end) Stamp(worn, point, .027f, 1f, 1f);
        }
        Stamp(worn, Vector2.zero, CityPlan.Market, 1f, 1f);
        for (int i = 0; i < houses.Count; i++) Stamp(worn, land[i].place, CityPlan.House * .78f, .62f, 0f);
        foreach (var landmark in landmarks) Stamp(worn, landmark.plot.place, Mathf.Max(landmark.plot.width, landmark.plot.depth) * .62f, .95f, 1f);

        if (ring != null)
        {
            foreach (var wall in ring.walls) Stamp(worn, wall.place, wall.width * .5f, .55f, 0f);
            foreach (var gate in ring.gates) Stamp(worn, gate.place, gate.width * .6f, 1f, .8f);
            foreach (var point in ring.moat) Stamp(worn, point, CityPlan.Ditch, 0f, 0f, 1f);
        }

        if (wear == null) wear = new Texture2D(WearSize, WearSize, TextureFormat.RGBA32, false, true) { name = "City Ground", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        var pixels = new Color32[worn.Length];
        for (int i = 0; i < worn.Length; i++) pixels[i] = new Color32((byte)(worn[i].x * 255f), (byte)(worn[i].y * 255f), (byte)(worn[i].z * 255f), 255);
        wear.SetPixels32(pixels);
        wear.Apply(false);

        if (earth == null)
        {
            var shader = Resources.Load<Shader>("CityGround");
            if (shader != null && shader.isSupported) earth = new Material(shader) { name = "City Ground", hideFlags = HideFlags.DontSave };
        }
        groundRenderer.enabled = earth != null;
        groundRenderer.sharedMaterial = earth;
        var look = new MaterialPropertyBlock();
        look.SetTexture(WearId, wear);
        look.SetFloat(PavedId, period >= CityVisualPeriod.Medieval ? 1f : period == CityVisualPeriod.Classical ? .75f : period == CityVisualPeriod.Ancient ? .25f : 0f);
        groundRenderer.SetPropertyBlock(look);
    }

    private static void Stamp(Vector3[] worn, Vector2 place, float size, float strength, float street, float water = 0f)
    {
        float cell = 2f / WearSize, soft = Mathf.Max(cell * 1.5f, size * .35f), reach = size + soft * .5f;
        int left = Mathf.Max(0, Mathf.FloorToInt((place.x - reach + 1f) / cell)), right = Mathf.Min(WearSize - 1, Mathf.CeilToInt((place.x + reach + 1f) / cell));
        int low = Mathf.Max(0, Mathf.FloorToInt((place.y - reach + 1f) / cell)), high = Mathf.Min(WearSize - 1, Mathf.CeilToInt((place.y + reach + 1f) / cell));
        for (int y = low; y <= high; y++)
        {
            for (int x = left; x <= right; x++)
            {
                var point = new Vector2((x + .5f) * cell - 1f, (y + .5f) * cell - 1f);
                float amount = Mathf.Clamp01((reach - Vector2.Distance(point, place)) / soft);
                var before = worn[y * WearSize + x];
                worn[y * WearSize + x] = new Vector3(Mathf.Max(before.x, amount * strength), Mathf.Max(before.y, amount * street), Mathf.Max(before.z, amount * water));
            }
        }
    }

    /// <summary>A thin cloth over the tile that follows the ground; the texture says where it shows.</summary>
    private void Drape()
    {
        var map = Map();
        var corners = new Vector3[(GroundCells + 1) * (GroundCells + 1)];
        var coords = new Vector2[corners.Length];
        var inside = new bool[corners.Length];
        var triangles = new List<int>();
        for (int i = 0; i < corners.Length; i++)
        {
            var place = new Vector2(i % (GroundCells + 1), i / (GroundCells + 1)) * (2f / GroundCells) - Vector2.one;
            coords[i] = place * .5f + Vector2.one * .5f;
            float height = 0f;
            inside[i] = CityPlan.OnTile(place, 1f) && Height(map, place, out height);
            corners[i] = new Vector3(place.x * radius, height + .008f * radius, place.y * radius);
        }
        for (int y = 0; y < GroundCells; y++)
        {
            for (int x = 0; x < GroundCells; x++)
            {
                int a = y * (GroundCells + 1) + x, b = a + 1, c = a + GroundCells + 1, d = c + 1;
                if (!inside[a] || !inside[b] || !inside[c] || !inside[d]) continue;
                triangles.AddRange(new[] { a, c, b, b, c, d });
            }
        }
        var mesh = ground.sharedMesh;
        if (mesh == null) ground.sharedMesh = mesh = new Mesh { name = "City Ground", hideFlags = HideFlags.DontSave };
        mesh.Clear();
        mesh.SetVertices(corners);
        mesh.SetUVs(0, coords);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
    }
}
