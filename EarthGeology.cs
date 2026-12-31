using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Shapes land the way moving plates do. Every landmass drifts one way: young mountains rise behind its leading coast,
/// ranges fold up where two continents have collided, and old worn uplands lie toward the quiet trailing side.
/// </summary>
public static class EarthGeology
{
    public enum RangeKind { Leading, Collision, Old }

    /// <summary>Noise of roughly even size in both directions. The shared sampler stretches everything along the map height.</summary>
    public static float Field(NoiseSampler noise, HexGrid grid, int tile, float wavelength, float offset)
    {
        var at = new Vector2(tile % grid.Width + offset, tile / grid.Width * Mathf.PI + offset);
        return noise.GetElevationPeriodic(at, grid.Width, grid.Height * Mathf.PI, 1f / (wavelength * Mathf.PI));
    }

    /// <summary>
    /// Redraws a round continent stamp as a continent with lobes, bays and headlands. The land that is left once the
    /// outermost row has become shallow water keeps the same size.
    /// </summary>
    public static bool[] Reshape(HexGrid grid, NoiseSampler noise, bool[] stamp, Vector2Int center, float halfWidth, float halfHeight, System.Random random)
    {
        int count = grid.TileCount, width = grid.Width, height = grid.Height;
        int target = 0, start = Mathf.Clamp(center.y, 0, height - 1) * width + (center.x % width + width) % width;
        for (int i = 0; i < count; i++)
        {
            if (!stamp[i]) continue;
            bool inside = true;
            foreach (int n in grid.neighbors[i]) inside &= stamp[n];
            if (inside) target++;
        }
        if (target < 12) return stamp;

        // A core and two to four smaller blocks welded onto it.
        var lobes = new List<Vector3> { new Vector3(0f, 0f, 0.86f) };
        int extra = random.Next(2, 5);
        float turn = (float)random.NextDouble() * Mathf.PI * 2f;
        for (int k = 0; k < extra; k++)
        {
            float angle = turn + (k + 0.7f * ((float)random.NextDouble() - 0.5f)) * Mathf.PI * 2f / extra;
            float reach = Mathf.Lerp(0.5f, 0.95f, (float)random.NextDouble());
            lobes.Add(new Vector3(Mathf.Cos(angle) * reach, Mathf.Sin(angle) * reach, Mathf.Lerp(0.42f, 0.68f, (float)random.NextDouble())));
        }
        float offset = 300f + (float)random.NextDouble() * 500f;
        float scale = Mathf.Clamp(Mathf.Min(halfWidth, halfHeight) / 10f, 0.8f, 2f);
        float Cost(int i)
        {
            float dx = i % width - center.x + (i / width % 2) * 0.5f, dy = i / width - center.y;
            if (dx > width * 0.5f) dx -= width; else if (dx < -width * 0.5f) dx += width;
            dx /= halfWidth; dy /= halfHeight;
            float nearest = float.MaxValue;
            foreach (var lobe in lobes)
                nearest = Mathf.Min(nearest, Mathf.Sqrt((dx - lobe.x) * (dx - lobe.x) + (dy - lobe.y) * (dy - lobe.y)) / lobe.z);
            float cost = nearest + 1.5f * (Field(noise, grid, i, 15f * scale, offset) - 0.5f) + 0.9f * (Field(noise, grid, i, 6.5f * scale, offset + 90f) - 0.5f);
            // The map edge would cut the coast off in a straight line.
            int margin = Mathf.Min(i / width, height - 1 - i / width);
            return margin < 4 ? cost + 0.16f * (4 - margin) * (4 - margin) : cost;
        }

        // The sea level rises over the noise until enough dry land has emerged around the core.
        var land = new bool[count];
        var queued = new bool[count];
        var open = new SortedSet<(float cost, int tile)>();
        var around = new int[count];
        int dry = 0;
        open.Add((0f, start));
        queued[start] = true;
        while (open.Count > 0 && dry < target)
        {
            var next = open.Min;
            open.Remove(next);
            int tile = next.tile;
            land[tile] = true;
            foreach (int n in grid.neighbors[tile])
            {
                if (++around[n] == 6 && land[n]) dry++;
                if (queued[n]) continue;
                queued[n] = true;
                open.Add((Cost(n), n));
            }
            if (around[tile] == 6) dry++;
        }
        FillPonds(grid, land, 14);
        return land;
    }

    /// <summary>
    /// Lets land emerge around the continents until the given share of the map is dry. Coasts advance unevenly, so
    /// bays and inland seas stay behind. Neighboring continents keep narrow straits with a few land bridges, and
    /// continents of different worlds keep open ocean between them.
    /// </summary>
    /// <param name="plate">Continent every land tile belongs to, or -1. Filled in for the new land.</param>
    /// <param name="worldOf">The world a continent belongs to.</param>
    public static void Emerge(HexGrid grid, NoiseSampler noise, bool[] land, int[] plate, Func<int, int> worldOf, float share, int strait, int ocean, float offset)
    {
        int count = grid.TileCount;
        var around = new int[count];
        var cost = new float[count];
        var from = new int[count];
        var closed = new bool[count];
        var open = new SortedSet<(float cost, int tile)>();
        int dry = 0;
        for (int i = 0; i < count; i++)
        {
            foreach (int n in grid.neighbors[i]) if (land[n]) around[i]++;
            if (land[i] && around[i] == 6) dry++;
            cost[i] = float.MaxValue;
        }

        // Rows between a tile and the upper or lower edge of the map. The outermost stay under water, some farther in than others.
        int Margin(int i) => Mathf.Min(i / grid.Width, grid.Height - 1 - i / grid.Width);
        bool Polar(int i) => Margin(i) < 9 && Margin(i) < 3 + Mathf.RoundToInt(16f * Mathf.Clamp01(Field(noise, grid, i, 7f, offset + 520f) - 0.4f));
        float Hold(int i)
        {
            float bay = Field(noise, grid, i, 14f, offset), cove = Field(noise, grid, i, 6f, offset + 130f);
            return 0.2f + 4.5f * bay * bay + 1.2f * cove * cove + 0.35f * Mathf.Max(0, 7 - Margin(i));
        }
        void Reach(int tile, float so, int owner)
        {
            float slow = WorldLandShare.Reluctance(worldOf(owner));
            foreach (int n in grid.neighbors[tile])
            {
                if (land[n] || closed[n] || Polar(n)) continue;
                float next = so + Hold(n) * slow;
                if (next >= cost[n]) continue;
                if (cost[n] < float.MaxValue) open.Remove((cost[n], n));
                cost[n] = next;
                from[n] = owner;
                open.Add((next, n));
            }
        }
        for (int i = 0; i < count; i++) if (land[i] && plate[i] >= 0) Reach(i, 0f, plate[i]);

        var ring = new List<int>();
        var seen = new Dictionary<int, int>();
        // Whether land here would close a strait or come too near to another world.
        bool Crowded(int tile, int owner)
        {
            int world = worldOf(owner);
            // The width of the ocean varies, or its shores would run side by side.
            int wider = Mathf.RoundToInt(10f * Mathf.Clamp01(Field(noise, grid, tile, 8f, offset + 390f) - 0.35f));
            int width = ocean + wider, narrow = strait > 1 ? strait + wider / 2 : strait;
            ring.Clear(); seen.Clear();
            ring.Add(tile); seen[tile] = 0;
            for (int k = 0; k < ring.Count; k++)
            {
                int at = ring[k], steps = seen[at];
                if (steps > 0 && land[at] && plate[at] != owner)
                {
                    if (plate[at] < 0) { if (steps == 1 && strait > 1) return true; } // islands stay islands
                    else if (worldOf(plate[at]) != world) return true;
                    else if (steps <= narrow && (strait > 1 || Field(noise, grid, tile, 9f, offset + 260f) < 0.6f)) return true;
                }
                if (steps == width) continue;
                foreach (int n in grid.neighbors[at]) if (!seen.ContainsKey(n)) { seen[n] = steps + 1; ring.Add(n); }
            }
            return false;
        }

        int wanted = Mathf.RoundToInt(share * count);
        while (open.Count > 0 && dry < wanted)
        {
            var next = open.Min;
            open.Remove(next);
            int tile = next.tile, owner = from[tile];
            closed[tile] = true;
            if (Crowded(tile, owner)) continue;
            land[tile] = true;
            plate[tile] = owner;
            if (around[tile] == 6) dry++;
            foreach (int n in grid.neighbors[tile])
                if (++around[n] == 6 && land[n]) dry++;
            Reach(tile, next.cost, owner);
        }
    }

    /// <summary>Turns small bodies of water that land encloses into land.</summary>
    public static void FillPonds(HexGrid grid, bool[] land, int largest)
    {
        int count = grid.TileCount; // pooled arrays can be longer
        var seen = new bool[count];
        var pond = new List<int>();
        for (int i = 0; i < count; i++)
        {
            if (land[i] || seen[i]) continue;
            pond.Clear();
            pond.Add(i);
            seen[i] = true;
            bool open = false;
            for (int k = 0; k < pond.Count; k++)
            {
                int row = pond[k] / grid.Width;
                open |= row == 0 || row == grid.Height - 1;
                foreach (int n in grid.neighbors[pond[k]])
                    if (!land[n] && !seen[n]) { seen[n] = true; pond.Add(n); }
            }
            if (!open && pond.Count <= largest) foreach (int tile in pond) land[tile] = true;
        }
    }

    /// <summary>Offset between two tiles the short way round the map.</summary>
    private static Vector2 Offset(HexGrid grid, Vector3 from, Vector3 to)
    {
        float x = to.x - from.x, period = grid.HorizontalPeriod;
        if (x > period * 0.5f) x -= period; else if (x < -period * 0.5f) x += period;
        return new Vector2(x, to.z - from.z);
    }

    /// <summary>
    /// Direction a landmass moves in, and how far toward its leading edge each tile lies (-1 trailing, 1 leading).
    /// </summary>
    public static Vector2 Drift(HexGrid grid, List<int> landmass, System.Random random, float[] leading)
    {
        // Plates mostly move along the map, so ranges tend to stand across the wind.
        float angle = ((float)random.NextDouble() - 0.5f) * Mathf.PI * 0.75f + (random.Next(2) == 0 ? Mathf.PI : 0f);
        var drift = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        Vector3 origin = grid.tileCenters[landmass[0]];
        Vector2 middle = Vector2.zero;
        foreach (int tile in landmass) middle += Offset(grid, origin, grid.tileCenters[tile]);
        middle /= landmass.Count;
        float extent = 0.01f;
        foreach (int tile in landmass)
            extent = Mathf.Max(extent, Mathf.Abs(Vector2.Dot(Offset(grid, origin, grid.tileCenters[tile]) - middle, drift)));
        foreach (int tile in landmass)
            leading[tile] = Vector2.Dot(Offset(grid, origin, grid.tileCenters[tile]) - middle, drift) / extent;
        return drift;
    }

    /// <summary>
    /// The crest line of a mountain range, or null when the landmass has no room for one. It follows weak rock, so it
    /// bends and wanders instead of running along the hex grid.
    /// </summary>
    public static List<int> Crest(HexGrid grid, NoiseSampler noise, RangeKind kind, List<int> landmass, Func<int, bool> free,
        int[] shore, float[] leading, int[] plate, Vector2 drift, int length, System.Random random)
    {
        var across = new Vector2(-drift.y, drift.x);
        Vector3 origin = grid.tileCenters[landmass[0]];
        float Along(int tile) => Vector2.Dot(Offset(grid, origin, grid.tileCenters[tile]), across);
        float offset = 900f + (float)random.NextDouble() * 700f;
        float Rock(int tile) => Mathf.Clamp01(0.5f + 1.7f * (Field(noise, grid, tile, 7f, offset) - 0.5f));
        var allowed = new HashSet<int>();
        foreach (int tile in landmass) if (shore[tile] >= 2 && free(tile)) allowed.Add(tile);

        var ends = new List<int>();
        int[] suture = null;
        if (kind == RangeKind.Leading)
        {
            foreach (int tile in allowed) if (shore[tile] <= 4 && leading[tile] > 0.05f) ends.Add(tile);
        }
        else if (kind == RangeKind.Collision)
        {
            suture = Distances(grid, tile => Welded(grid, plate, tile) && allowed.Contains(tile), landmass);
            foreach (int tile in allowed) if (suture[tile] == 0) ends.Add(tile);
        }
        else
            foreach (int tile in allowed) if (shore[tile] >= 3 && leading[tile] < 0.35f) ends.Add(tile);
        if (ends.Count < 6) return null;

        float Cost(int tile)
        {
            float cost = 0.25f + 3.2f * Rock(tile);
            if (kind == RangeKind.Leading) return cost + 0.7f * Mathf.Abs(shore[tile] - 3) + 2.2f * Mathf.Max(0f, 0.3f - leading[tile]);
            if (kind == RangeKind.Collision) return cost + 0.8f * Mathf.Min(suture[tile], 5);
            return cost + 0.6f * Mathf.Max(0, 4 - shore[tile]);
        }

        int from, to;
        if (kind == RangeKind.Old)
        {
            // Old ranges lie roughly parallel to the young one.
            from = ends[random.Next(ends.Count)];
            to = -1;
            float best = float.NegativeInfinity, step = grid.HorizontalPeriod / grid.Width;
            foreach (int tile in ends)
            {
                Vector2 way = Offset(grid, grid.tileCenters[from], grid.tileCenters[tile]) / step;
                float score = -Mathf.Abs(way.magnitude - length) - 0.8f * Mathf.Abs(Vector2.Dot(way, drift));
                if (score > best) { best = score; to = tile; }
            }
        }
        else
        {
            from = to = ends[0];
            foreach (int tile in ends)
            {
                if (Along(tile) < Along(from)) from = tile;
                if (Along(tile) > Along(to)) to = tile;
            }
        }
        List<int> path = CheapestPath(grid, allowed, Cost, from, to);
        if (path == null) return null;
        if (path.Count > length) path = path.GetRange(random.Next(path.Count - length + 1), length);
        return path;
    }

    private static bool Welded(HexGrid grid, int[] plate, int tile)
    {
        foreach (int n in grid.neighbors[tile])
            if (plate[n] != plate[tile] && plate[n] >= 0 && plate[tile] >= 0) return true;
        return false;
    }

    /// <summary>Steps from the nearest source within a set of tiles. Unreached tiles hold a large value.</summary>
    private static int[] Distances(HexGrid grid, Func<int, bool> source, List<int> tiles)
    {
        var distance = new int[grid.TileCount];
        Array.Fill(distance, int.MaxValue / 2);
        var inside = new HashSet<int>(tiles);
        var queue = new Queue<int>();
        foreach (int tile in tiles) if (source(tile)) { distance[tile] = 0; queue.Enqueue(tile); }
        while (queue.Count > 0)
        {
            int tile = queue.Dequeue();
            foreach (int n in grid.neighbors[tile])
                if (inside.Contains(n) && distance[n] > distance[tile] + 1) { distance[n] = distance[tile] + 1; queue.Enqueue(n); }
        }
        return distance;
    }

    private static List<int> CheapestPath(HexGrid grid, HashSet<int> allowed, Func<int, float> cost, int from, int to)
    {
        var total = new Dictionary<int, float> { [from] = 0f };
        var previous = new Dictionary<int, int>();
        var open = new SortedSet<(float cost, int tile)> { (0f, from) };
        while (open.Count > 0)
        {
            var next = open.Min;
            open.Remove(next);
            if (next.tile == to) break;
            foreach (int n in grid.neighbors[next.tile])
            {
                if (!allowed.Contains(n)) continue;
                float sum = next.cost + cost(n);
                if (total.TryGetValue(n, out float known))
                {
                    if (known <= sum) continue;
                    open.Remove((known, n));
                }
                total[n] = sum;
                previous[n] = next.tile;
                open.Add((sum, n));
            }
        }
        if (from != to && !previous.ContainsKey(to)) return null;
        var path = new List<int> { to };
        while (path[path.Count - 1] != from) path.Add(previous[path[path.Count - 1]]);
        path.Reverse();
        return path;
    }
}
