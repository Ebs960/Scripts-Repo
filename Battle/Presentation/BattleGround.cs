using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The land of a tactical battle as one continuous surface: the board in the middle, shaped by the levels, rivers and
/// shores of its cells, and open country around it that runs to the horizon. Everything that stands on the
/// battlefield asks here how high the ground is. Coordinates are those of the board. Presentation only.
/// </summary>
public sealed class BattleGround
{
    public const float WaterLevel = .1f;
    private const float R = BattleBoardLayout.HexRadius, Step = BattleBoardLayout.ElevationStep;
    private const float Fine = .62f, Coarser = 1.115f, Reach = 560f;

    public struct Cell
    {
        public Vector2 center;
        public int q, r, level;
        public bool sea, river, forest, rough, marsh, road, bridge;
    }

    /// <summary>What lies beyond the board in the six directions of a campaign tile, each from 0 to 1.</summary>
    public sealed class Country
    {
        public readonly float[] hills = new float[6], mountains = new float[6];
        public float roughness = 1f;
        public bool dunes;
    }

    private readonly Dictionary<long, Cell> cells = new Dictionary<long, Cell>();
    private readonly Country country;
    private readonly int seed, radius;
    private readonly List<Vector2> river = new List<Vector2>();
    private readonly bool hasRoad;
    private readonly float middle;
    private float[] xs, zs, heights;

    public bool HasRiver => river.Count > 1;
    public bool HasSea { get; }
    public bool HasBridge { get; }
    public int BoardRadius => radius;
    public IReadOnlyList<Vector2> River => river;

    public BattleGround(IEnumerable<Cell> source, int seed, Country country)
    {
        this.seed = seed;
        this.country = country ?? new Country();
        float sum = 0f;
        int land = 0;
        foreach (var cell in source)
        {
            cells[Key(cell.q, cell.r)] = cell;
            radius = Mathf.Max(radius, Mathf.Max(Mathf.Abs(cell.q), Mathf.Max(Mathf.Abs(cell.r), Mathf.Abs(cell.q + cell.r))));
            HasSea |= cell.sea;
            HasBridge |= cell.bridge;
            hasRoad |= cell.road;
            if (!cell.sea) { sum += cell.level; land++; }
        }
        middle = land > 0 ? Mathf.Clamp(sum / land, .8f, 1.6f) * Step : Step;
        TraceRiver();
        Shape();
    }

    private static long Key(int q, int r) => ((long)q << 32) ^ (uint)r;

    // ---- noise ----

    private static float Hash(int x, int y)
    {
        unchecked
        {
            uint h = (uint)x * 374761393u + (uint)y * 668265263u;
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xFFFFFF) / 16777216f;
        }
    }

    /// <summary>Smooth noise from -1 to 1.</summary>
    private float Noise(float x, float y, int salt)
    {
        x += (seed & 1023) * 1.37f + salt * 17.3f;
        y += ((seed >> 10) & 1023) * 1.91f - salt * 9.7f;
        int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y);
        float fx = x - ix, fy = y - iy;
        fx = fx * fx * fx * (fx * (fx * 6f - 15f) + 10f);
        fy = fy * fy * fy * (fy * (fy * 6f - 15f) + 10f);
        float low = Hash(ix, iy) + (Hash(ix + 1, iy) - Hash(ix, iy)) * fx;
        float high = Hash(ix, iy + 1) + (Hash(ix + 1, iy + 1) - Hash(ix, iy + 1)) * fx;
        return (low + (high - low) * fy) * 2f - 1f;
    }

    private float Layers(float x, float y, int salt, int count)
    {
        float sum = 0f, strength = 1f, all = 0f;
        for (int i = 0; i < count; i++)
        {
            sum += Noise(x, y, salt + i) * strength;
            all += strength;
            strength *= .5f;
            float turned = x * .8f - y * .6f;
            y = (x * .6f + y * .8f) * 2.03f;
            x = turned * 2.03f;
        }
        return sum / all;
    }

    private static float Smooth(float from, float to, float value)
    {
        float t = Mathf.Clamp01((value - from) / (to - from));
        return t * t * (3f - 2f * t);
    }

    // ---- cells ----

    /// <summary>Board radius a point lies at, in cells. Fractional, and measured along the sides of the board.</summary>
    public static float Ring(float x, float z)
    {
        float r = z / (R * 1.5f), q = x / (R * 1.7320508f) - r * .5f;
        return Mathf.Max(Mathf.Abs(q), Mathf.Max(Mathf.Abs(r), Mathf.Abs(q + r)));
    }

    /// <summary>Distance beyond the edge of the board, zero on it.</summary>
    public float Outside(float x, float z) => Mathf.Max(0f, Ring(x, z) - (radius + .55f)) * R * 1.5f;

    private static void Nearest(float x, float z, out int q, out int r)
    {
        float rf = z / (R * 1.5f), qf = x / (R * 1.7320508f) - rf * .5f, sf = -qf - rf;
        q = Mathf.RoundToInt(qf);
        r = Mathf.RoundToInt(rf);
        int s = Mathf.RoundToInt(sf);
        float dq = Mathf.Abs(q - qf), dr = Mathf.Abs(r - rf), ds = Mathf.Abs(s - sf);
        if (dq > dr && dq > ds) q = -r - s;
        else if (dr > ds) r = -q - s;
    }

    public struct Place
    {
        public float level, sea, forest, rough, marsh;
    }

    /// <summary>What the cells around a point add up to. Beyond the board its edge goes on.</summary>
    private Place Around(float x, float z)
    {
        float ring = Ring(x, z);
        if (ring > radius && ring > 0f) { float back = radius / ring; x *= back; z *= back; }
        Nearest(x, z, out int cq, out int cr);
        var place = new Place();
        const float Hill = .5f / (2.35f * 2.35f);
        float near = 0f, wide = 0f, height = 0f;
        for (int dq = -2; dq <= 2; dq++)
            for (int dr = Mathf.Max(-2, -dq - 2); dr <= Mathf.Min(2, -dq + 2); dr++)
            {
                if (!cells.TryGetValue(Key(cq + dq, cr + dr), out var cell)) continue;
                float dx = cell.center.x - x, dz = cell.center.y - z, d = dx * dx + dz * dz;
                float broad = Mathf.Exp(-d * (.5f / (3.1f * 3.1f)));
                wide += broad;
                if (cell.sea) place.sea += broad;
                if (cell.forest) place.forest += broad;
                if (cell.rough) place.rough += broad;
                if (cell.marsh) place.marsh += broad;
                if (cell.sea) continue;
                float close = Mathf.Exp(-d * Hill) + 1e-12f;
                near += close;
                height += close * cell.level;
            }
        if (wide > 0f) { place.sea /= wide; place.forest /= wide; place.rough /= wide; place.marsh /= wide; }
        place.level = near > 0f ? height / near : 0f;
        return place;
    }

    // ---- river ----

    private void TraceRiver()
    {
        var wet = new List<Cell>();
        foreach (var cell in cells.Values) if (cell.river) wet.Add(cell);
        if (wet.Count < 2) return;
        wet.Sort((a, b) => a.r != b.r ? a.r.CompareTo(b.r) : a.q.CompareTo(b.q));
        Vector2 first = wet[0].center, last = wet[wet.Count - 1].center, way = (last - first).normalized;
        Vector2 across = new Vector2(way.y, -way.x);
        for (int i = 46; i > 0; i--) river.Add(first - way * (i * 12f) + across * (Mathf.Sin(i * .52f + seed % 7) * Mathf.Min(16f, i * 1.7f)));
        // On the board it winds from bank to bank inside its own cells.
        float total = (last - first).magnitude;
        int bends = Mathf.Max(2, Mathf.RoundToInt(total / 3f));
        for (int i = 0; i <= bends; i++)
        {
            float t = i / (float)bends, along = t * total, calm = Mathf.Clamp01(Mathf.Min(along, total - along) / 8f);
            if (HasBridge) calm *= Smooth(3f, 12f, Mathf.Abs(along - total * .5f));
            river.Add(first + way * along + across * (calm * (1.25f * Mathf.Sin(along * .21f + seed % 11) + .45f * Mathf.Sin(along * .47f + seed % 3))));
        }
        for (int i = 1; i <= 46; i++) river.Add(last + way * (i * 12f) + across * (Mathf.Sin(i * .47f + seed % 5) * Mathf.Min(16f, i * 1.7f)));
    }

    /// <summary>Distance to the middle of the river and the way it runs.</summary>
    public float ToRiver(float x, float z, out Vector2 flow)
    {
        flow = Vector2.zero;
        float best = float.MaxValue;
        for (int i = 1; i < river.Count; i++)
        {
            float ax = river[i - 1].x, az = river[i - 1].y, bx = river[i].x - ax, bz = river[i].y - az, length = bx * bx + bz * bz;
            float t = length > 0f ? Mathf.Clamp01(((x - ax) * bx + (z - az) * bz) / length) : 0f;
            float dx = x - ax - bx * t, dz = z - az - bz * t, d = dx * dx + dz * dz;
            if (d >= best) continue;
            best = d;
            flow = new Vector2(bx, bz);
        }
        flow = flow.normalized;
        return best == float.MaxValue ? best : Mathf.Sqrt(best);
    }

    // ---- shape ----

    private float Share(float[] directions, float x, float z)
    {
        float angle = Mathf.Repeat(Mathf.Atan2(z, x) / (Mathf.PI / 3f), 6f);
        int from = Mathf.FloorToInt(angle) % 6;
        float t = Smooth(0f, 1f, angle - Mathf.Floor(angle));
        return Mathf.Lerp(directions[from], directions[(from + 1) % 6], t);
    }

    private struct Spot
    {
        public float height, sea, forest, marsh, rough, river, road;
    }

    private Spot Sample(float x, float z)
    {
        var spot = new Spot();
        float outside = Outside(x, z), open = Smooth(0f, 34f, outside);
        // Slopes wander a little, so nobody sees six-sided hills.
        float bendX = 1.05f * Layers(x * .17f, z * .17f, 3, 2), bendZ = 1.05f * Layers(x * .17f, z * .17f, 31, 2);
        var place = Around(x + bendX, z + bendZ);
        Vector2 flow;
        float bank = HasRiver ? ToRiver(x + bendX * .7f, z + bendZ * .7f, out flow) : 1000f;

        float land = BattleCellView.GroundSurfaceOffset + place.level * Step;
        float calm = Smooth(2f, 7f, bank) * (1f - Smooth(0f, .3f, place.sea));
        float rolling = .55f * Layers(x * .055f, z * .055f, 7, 2) + .09f * Noise(x * .42f, z * .42f, 13);
        if (country.dunes) rolling += Dunes(x, z);
        rolling += Smooth(.25f, .8f, place.rough) * (.3f * Mathf.Abs(Noise(x * .36f, z * .36f, 17)) + .1f * Noise(x * .9f, z * .9f, 19));
        land += rolling * calm;

        if (outside > 0f)
        {
            float around = middle + BattleCellView.GroundSurfaceOffset;
            float far = Mathf.Min(8.5f, 1.3f + outside * .042f) * country.roughness;
            float hills = Share(country.hills, x, z), peaks = Share(country.mountains, x, z);
            float rise = Layers(x * .0165f, z * .0165f, 41, 4) * far + far * .25f;
            rise += hills * Smooth(12f, 110f, outside) * (4f + 13f * Mathf.Max(0f, Layers(x * .0125f, z * .0125f, 47, 4) + .35f));
            if (peaks > .01f)
            {
                float ridge = 1f - Mathf.Abs(Layers(x * .0085f, z * .0085f, 53, 5));
                rise += peaks * Smooth(40f, 230f, outside) * (14f + 86f * ridge * ridge * ridge + 7f * Layers(x * .05f, z * .05f, 59, 3));
            }
            rise *= .12f + .88f * Smooth(3f, 70f, bank); // rivers keep to their valleys
            land = Mathf.Lerp(land, around + rise, open);
        }

        // Shores run out gently, and the bed falls away behind them.
        float dip = Smooth(0f, .34f, place.sea);
        land = Mathf.Lerp(land, Mathf.Min(land, WaterLevel + .55f), dip * .85f);
        float bed = -Mathf.Lerp(.9f, 3.6f, Smooth(.62f, 1f, place.sea)) + .25f * Noise(x * .12f, z * .12f, 23);
        spot.height = Mathf.Lerp(land, bed, Smooth(.3f, .78f, place.sea));

        if (bank < 30f)
        {
            float half = 1.85f + .5f * Noise(x * .09f, z * .09f, 29) + Smooth(0f, 120f, outside) * 2.2f;
            float valley = WaterLevel + .16f + Mathf.Max(0f, bank - half) * .34f;
            spot.height = Mathf.Min(spot.height, Mathf.Lerp(valley, spot.height, Smooth(half + 1.5f, half + 7f, bank)));
            spot.height = Mathf.Lerp(-.52f + .1f * Noise(x * .5f, z * .5f, 37), spot.height, Smooth(half * .4f, half + 1.25f, bank));
            spot.river = 1f - Smooth(half, half + 2.6f, bank);
        }

        if (hasRoad)
        {
            float track = Mathf.Abs(z - .55f * Mathf.Sin(x * .11f) - .3f * Mathf.Sin(x * .27f + 1f));
            spot.road = (1f - Smooth(.75f, 1.6f, track)) * (1f - Smooth(.05f, .5f, spot.river));
        }
        spot.sea = place.sea;
        spot.forest = place.forest * (1f - Smooth(0f, 9f, outside));
        spot.marsh = place.marsh;
        spot.rough = Mathf.Max(place.rough * (1f - open), 0f);
        return spot;
    }

    /// <summary>Waves of sand with a long side toward the wind and a steep one away from it.</summary>
    private float Dunes(float x, float z)
    {
        float angle = (seed & 63) * .1f, along = x * Mathf.Cos(angle) + z * Mathf.Sin(angle), aside = z * Mathf.Cos(angle) - x * Mathf.Sin(angle);
        float at = Mathf.Repeat((along + 5.5f * Layers(x * .04f, z * .04f, 71, 2)) / 15f, 1f);
        float wave = at < .72f ? Smooth(0f, .72f, at) : 1f - Smooth(.72f, 1f, at);
        return wave * 1.5f * Smooth(-.55f, .45f, Noise(along * .03f, aside * .05f, 73));
    }

    // Lines lie close together on the board and ever farther apart toward the horizon, so one mesh covers it all.
    private static float[] Lines(float half)
    {
        var side = new List<float>();
        float at = Fine * .5f, step = Fine;
        while (at < Reach)
        {
            side.Add(at);
            if (at > half) step *= Coarser;
            at += step;
        }
        side.Add(Reach);
        var lines = new float[side.Count * 2];
        for (int i = 0; i < side.Count; i++) { lines[side.Count + i] = side[i]; lines[side.Count - 1 - i] = -side[i]; }
        return lines;
    }

    private Color[] colors;
    private Vector2[] kinds, places;
    private Vector3[] normals;
    private bool[] flooded;

    private void Shape()
    {
        xs = Lines((radius + .5f) * R * 1.7320508f + 5f);
        zs = Lines(radius * R * 1.5f + R + 5f);
        int w = xs.Length, h = zs.Length;
        heights = new float[w * h];
        colors = new Color[w * h];
        kinds = new Vector2[w * h];
        places = new Vector2[w * h];
        flooded = new bool[w * h];
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                int v = j * w + i;
                var spot = Sample(xs[i], zs[j]);
                heights[v] = spot.height;
                flooded[v] = spot.sea > .12f || spot.river > .02f;
                float above = spot.height - WaterLevel;
                float shore = flooded[v] ? 1f - Smooth(.3f, .95f, above) : 0f;
                colors[v] = new Color(shore, spot.road, spot.forest, 1f);
                kinds[v] = new Vector2(Outside(xs[i], zs[j]), Mathf.Max(spot.marsh, spot.river));
                places[v] = new Vector2(spot.rough, spot.river);
            }

        // Hollows are darker than the ground around them.
        normals = new Vector3[w * h];
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                int v = j * w + i, l = Mathf.Max(0, i - 1), g = Mathf.Min(w - 1, i + 1), d = Mathf.Max(0, j - 1), u = Mathf.Min(h - 1, j + 1);
                normals[v] = new Vector3((heights[j * w + l] - heights[j * w + g]) / (xs[g] - xs[l]), 1f, (heights[d * w + i] - heights[u * w + i]) / (zs[u] - zs[d])).normalized;
                l = Mathf.Max(0, i - 3); g = Mathf.Min(w - 1, i + 3); d = Mathf.Max(0, j - 3); u = Mathf.Min(h - 1, j + 3);
                float rim = (heights[j * w + l] + heights[j * w + g] + heights[d * w + i] + heights[u * w + i]) * .25f - heights[v];
                colors[v].a = Mathf.Clamp01(1f - .55f * Mathf.Max(0f, rim) / (.35f * (xs[g] - xs[l])));
            }
    }

    private static int Line(float[] lines, float at)
    {
        int low = 0, high = lines.Length - 2;
        while (low < high)
        {
            int half = (low + high + 1) >> 1;
            if (lines[half] <= at) low = half; else high = half - 1;
        }
        return low;
    }

    /// <summary>Height of the visible ground, exactly on the triangles that are drawn.</summary>
    public float Height(float x, float z)
    {
        int i = Line(xs, x), j = Line(zs, z), w = xs.Length;
        float u = Mathf.Clamp01((x - xs[i]) / (xs[i + 1] - xs[i])), v = Mathf.Clamp01((z - zs[j]) / (zs[j + 1] - zs[j]));
        float a = heights[j * w + i], b = heights[j * w + i + 1], c = heights[(j + 1) * w + i], d = heights[(j + 1) * w + i + 1];
        return u + v <= 1f ? a + (b - a) * u + (c - a) * v : d + (c - d) * (1f - u) + (b - d) * (1f - v);
    }

    public const float DeckHeight = .62f, DeckHalfLength = 3.9f, DeckHalfWidth = 1.15f;

    /// <summary>Height somebody stands at: the ground, or the bridge over it.</summary>
    public float Footing(float x, float z)
    {
        float ground = Height(x, z);
        return HasBridge && Mathf.Abs(x) < DeckHalfLength && Mathf.Abs(z) < DeckHalfWidth ? Mathf.Max(ground, DeckHeight) : ground;
    }

    // ---- meshes ----

    public sealed class Surface
    {
        public Vector3[] vertices, normals;
        public Color[] colors;
        public List<Vector2> first;
        public List<Vector2> second;
        public List<Vector4> depth;
        public int[] triangles;
    }

    public Surface Land()
    {
        int w = xs.Length, h = zs.Length;
        var vertices = new Vector3[w * h];
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++) vertices[j * w + i] = new Vector3(xs[i], heights[j * w + i], zs[j]);
        var triangles = new int[(w - 1) * (h - 1) * 6];
        int t = 0;
        for (int j = 0; j < h - 1; j++)
            for (int i = 0; i < w - 1; i++)
            {
                int v = j * w + i;
                triangles[t++] = v; triangles[t++] = v + w; triangles[t++] = v + 1;
                triangles[t++] = v + 1; triangles[t++] = v + w; triangles[t++] = v + w + 1;
            }
        return new Surface { vertices = vertices, normals = normals, colors = colors, first = new List<Vector2>(kinds), second = new List<Vector2>(places), triangles = triangles };
    }

    /// <summary>One sheet of water wherever the bed of a river or the sea lies below it. Null on dry boards.</summary>
    public Surface Water()
    {
        int w = xs.Length, h = zs.Length;
        var index = new int[w * h];
        var vertices = new List<Vector3>();
        var tints = new List<Color>();
        var depth = new List<Vector4>();
        var triangles = new List<int>();
        int Corner(int v)
        {
            if (index[v] > 0) return index[v] - 1;
            float x = xs[v % w], z = zs[v / w];
            vertices.Add(new Vector3(x, WaterLevel, z));
            float deep = Mathf.Max(0f, WaterLevel - heights[v]);
            bool stream = false;
            Vector2 flow = Vector2.zero;
            if (HasRiver) stream = ToRiver(x, z, out flow) < 9f;
            tints.Add(stream ? new Color(flow.x * .5f + .5f, flow.y * .5f + .5f, 0f, 1f) : new Color(.1f, .36f, .43f, 2f / 3f));
            depth.Add(new Vector4(0f, 0f, 0f, stream ? deep * .42f : deep * .5f));
            index[v] = vertices.Count;
            return vertices.Count - 1;
        }
        for (int j = 0; j < h - 1; j++)
            for (int i = 0; i < w - 1; i++)
            {
                int a = j * w + i, b = a + 1, c = a + w, d = c + 1;
                if (!flooded[a] && !flooded[b] && !flooded[c] && !flooded[d]) continue;
                if (Mathf.Min(Mathf.Min(heights[a], heights[b]), Mathf.Min(heights[c], heights[d])) > WaterLevel + .02f) continue;
                int va = Corner(a), vb = Corner(b), vc = Corner(c), vd = Corner(d);
                triangles.Add(va); triangles.Add(vc); triangles.Add(vb);
                triangles.Add(vb); triangles.Add(vc); triangles.Add(vd);
            }
        if (triangles.Count == 0) return null;
        var up = new Vector3[vertices.Count];
        for (int i = 0; i < up.Length; i++) up[i] = Vector3.up;
        return new Surface { vertices = vertices.ToArray(), normals = up, colors = tints.ToArray(), depth = depth, triangles = triangles.ToArray() };
    }

    /// <summary>A six-sided sheet over one cell that follows the ground, or the water above it. The first uv holds how close
    /// each corner is to the edge (1) or the middle (0) of the cell.</summary>
    public Surface Sheet(Vector2 center, float size, float lift, bool overWater)
    {
        const int Rings = 5;
        var vertices = new List<Vector3> { At(0f, 0f) };
        var edge = new List<Vector2> { Vector2.zero };
        Vector3 At(float x, float z)
        {
            float y = Footing(center.x + x, center.y + z);
            return new Vector3(x, (overWater ? Mathf.Max(y, WaterLevel) : y) + lift, z);
        }
        for (int ring = 1; ring <= Rings; ring++)
            for (int side = 0; side < 6; side++)
            {
                float a = Mathf.Deg2Rad * (60f * side + 30f), b = Mathf.Deg2Rad * (60f * side + 90f), far = R * size * ring / Rings;
                var from = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * far;
                var to = new Vector2(Mathf.Cos(b), Mathf.Sin(b)) * far;
                for (int k = 0; k < ring; k++)
                {
                    var p = Vector2.Lerp(from, to, k / (float)ring);
                    vertices.Add(At(p.x, p.y));
                    edge.Add(new Vector2(ring / (float)Rings, 0f));
                }
            }
        var triangles = new List<int>();
        int Index(int ring, int step) => ring == 0 ? 0 : 1 + 3 * ring * (ring - 1) + (step % (6 * ring) + 6 * ring) % (6 * ring);
        for (int ring = 1; ring <= Rings; ring++)
            for (int side = 0; side < 6; side++)
                for (int k = 0; k < ring; k++)
                {
                    int outer = side * ring + k, inner = side * (ring - 1) + k;
                    triangles.Add(Index(ring - 1, inner)); triangles.Add(Index(ring, outer + 1)); triangles.Add(Index(ring, outer));
                    if (k == ring - 1) continue;
                    triangles.Add(Index(ring - 1, inner)); triangles.Add(Index(ring - 1, inner + 1)); triangles.Add(Index(ring, outer + 1));
                }
        return new Surface { vertices = vertices.ToArray(), first = edge, triangles = triangles.ToArray() };
    }
}
