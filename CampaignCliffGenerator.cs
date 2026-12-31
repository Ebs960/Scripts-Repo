using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Draws cliffs as long lines. Each line follows the border between higher and lower ground from one hex corner to
/// the next, so it reads as the steep side of a hill range, and is broken by ramps at intervals. Only hills have them.
/// </summary>
public static class CampaignCliffGenerator
{
    // Shortest line worth drawing on a real map, and the smallest natural step a line may follow there.
    // The renderer raises the upper side of a cliff to its full visual height.
    private const int MinimumLine = 5;
    private const int MinimumSeaLine = 2;
    private const float MinimumStep = 0.75f;
    private const int LandingSearch = 8;

    public static void Generate(HexGrid grid, IDictionary<int, HexTileData> tiles, int seed,
        float frequency, float minimumDrop, float continuity, int maxEdges, float plateau, float coast, float[] heights = null)
    {
        if (grid == null || tiles == null) return;
        int tileCount = grid.TileCount;
        var random = new System.Random(unchecked(seed ^ 0x434c4946));
        maxEdges = Mathf.Clamp(maxEdges, 1, 6);
        minimumDrop = Mathf.Max(0.001f, minimumDrop);
        if (heights != null) minimumDrop = Mathf.Max(minimumDrop, MinimumStep);
        int minimumLine = heights != null ? MinimumLine : 1;
        float Height(int i) => heights == null ? tiles[i].elevation : heights[i];
        float Rand() => (float)random.NextDouble();

        var land = new bool[tileCount];
        var hill = new bool[tileCount];
        var ocean = new bool[tileCount];
        var usable = new bool[tileCount]; // free of cities, resources and improvements
        var around = new int[tileCount * 6]; // neighbor by direction, -1 where there is none
        for (int i = 0; i < tileCount; i++)
        {
            for (int d = 0; d < 6; d++) around[i * 6 + d] = -1;
            foreach (int n in grid.neighbors[i])
                around[i * 6 + HexEdgeTraversal.GetDirection(grid.tileCenters[i], grid.tileCenters[n], grid.HorizontalPeriod)] = n;
            if (!tiles.TryGetValue(i, out var t) || t == null) continue;
            t.cliffEdgeMask = t.cliffHigherSideMask = 0;
            land[i] = t.isPassable && t.isLand && !t.isMountain && !t.isLake && !t.isRiver && t.biome != Biome.Lava;
            hill[i] = t.isHill;
            ocean[i] = t.waterType == TileWaterType.Ocean && !t.isRiver;
            usable[i] = !(t.HasCity || t.HasImprovement || t.HasResource || t.district != null);
        }
        HexEdgeTraversal.InvalidateAccessibility();

        var blocked = new byte[tileCount];
        var counts = new byte[tileCount];
        var isTop = new bool[tileCount];
        var isFoot = new bool[tileCount];
        bool Open(int a, int d) => (blocked[a] & (1 << d)) == 0;

        // Every cut leaves another way between its two sides, so no region is ever sealed off.
        var marks = new int[tileCount];
        var steps = new int[tileCount];
        var queue = new Queue<int>();
        int search = 0;
        bool HasWayRound(int a, int dir)
        {
            int b = around[a * 6 + dir];
            search++;
            queue.Clear();
            queue.Enqueue(a);
            marks[a] = search;
            while (queue.Count > 0)
            {
                int current = queue.Dequeue();
                for (int d = 0; d < 6; d++)
                {
                    int next = around[current * 6 + d];
                    if (next < 0 || marks[next] == search || !land[next] || !Open(current, d) || current == a && d == dir) continue;
                    if (next == b) return true;
                    marks[next] = search;
                    queue.Enqueue(next);
                }
            }
            return false;
        }

        // A sea cliff needs another landing a short walk away.
        bool HasLanding(int a, int dir)
        {
            search++;
            queue.Clear();
            queue.Enqueue(a);
            marks[a] = search;
            steps[a] = 0;
            while (queue.Count > 0)
            {
                int current = queue.Dequeue();
                for (int d = 0; d < 6; d++)
                {
                    int next = around[current * 6 + d];
                    if (next < 0 || !Open(current, d) || current == a && d == dir) continue;
                    if (ocean[next]) return true;
                    if (!land[next] || marks[next] == search || steps[current] >= LandingSearch) continue;
                    marks[next] = search;
                    steps[next] = steps[current] + 1;
                    queue.Enqueue(next);
                }
            }
            return false;
        }

        float Drop(int a, int d, bool sea)
        {
            int b = a < 0 ? -1 : around[a * 6 + d];
            if (b < 0 || !land[a] || !hill[a] || hill[b] || !usable[a] || !usable[b] || (sea ? !ocean[b] : !land[b])) return 0f;
            float drop = Height(a) - Height(b);
            return drop >= minimumDrop ? drop : 0f;
        }

        float Geology(int i)
        {
            Vector3 p = grid.tileCenters[i];
            float phase = 2 * Mathf.PI * p.x / grid.HorizontalPeriod;
            float z = p.z / (grid.GetLookupData().s * 5f);
            return Mathf.PerlinNoise((seed & 1023) + Mathf.Cos(phase) * grid.Width / 16f + z,
                ((seed >> 10) & 1023) + Mathf.Sin(phase) * grid.Width / 16f - z);
        }

        // An edge is stored as upper tile * 6 + direction of the lower tile.
        void Draw(bool sea, float share)
        {
            // The sea side of a single hill is worth a cliff. Inland they only follow whole ranges.
            int shortest = sea ? Mathf.Min(MinimumSeaLine, minimumLine) : minimumLine;
            var edges = new List<(int edge, float score)>();
            int tops = 0;
            for (int a = 0; a < tileCount; a++)
            {
                if (!land[a]) continue;
                bool any = false;
                float geology = -1f;
                for (int d = 0; d < 6; d++)
                {
                    float drop = Drop(a, d, sea);
                    if (drop <= 0f) continue;
                    any = true;
                    if (geology < 0f) geology = Mathf.Lerp(Rand(), Geology(a), continuity);
                    // Low ground with a second wall across from this one makes a corridor.
                    int b = around[a * 6 + d];
                    bool facing = false;
                    for (int k = -1; k <= 1 && !facing && !sea; k++)
                    {
                        int across = around[b * 6 + (d + k + 6) % 6];
                        if (across < 0) continue;
                        facing = land[across] && Height(across) - Height(b) >= minimumDrop || tiles.TryGetValue(across, out var wall) && wall.isMountain;
                    }
                    edges.Add((a * 6 + d, geology + 0.35f * drop / (1f + drop) + (facing ? 0.2f : 0f)));
                }
                if (any) tops++;
            }
            int target = Mathf.RoundToInt(tops * Mathf.Clamp01(share)), placed = 0;
            edges.Sort((x, y) => x.score == y.score ? x.edge.CompareTo(y.edge) : y.score.CompareTo(x.score));
            var visited = new HashSet<int>();
            var line = new List<int>();
            var forward = new List<int>();

            // Continues the border around one end of an edge: either the same upper tile meets the next lower
            // tile, or the next upper tile meets the same lower one.
            void Follow(int edge, int side, int limit, List<int> into)
            {
                while (into.Count < limit)
                {
                    int a = edge / 6, d = edge % 6;
                    int turn = (d + side + 6) % 6, back = (d - side + 6) % 6, next = around[a * 6 + turn];
                    if (next < 0) return;
                    float same = Drop(a, turn, sea), other = Drop(next, back, sea);
                    if (same <= 0f && other <= 0f) return;
                    edge = same >= other ? a * 6 + turn : next * 6 + back;
                    if (!visited.Add(edge)) return;
                    into.Add(edge);
                }
            }

            foreach (var start in edges)
            {
                if (placed >= target) break;
                if (!visited.Add(start.edge)) continue;
                int limit = Rand() < plateau ? 40 : 22;
                line.Clear();
                forward.Clear();
                Follow(start.edge, -1, limit / 2, line);
                line.Reverse();
                line.Add(start.edge);
                Follow(start.edge, 1, limit / 2, forward);
                line.AddRange(forward);
                if (line.Count < shortest) continue;

                int run = 0, runLimit = Mathf.RoundToInt(Mathf.Lerp(5f, 9f, continuity)) + random.Next(4);
                for (int k = 0; k < line.Count; k++)
                {
                    // A line that opens for a ramp needs enough length left to pick up again.
                    if (run >= runLimit)
                    {
                        run = 0;
                        if (line.Count - k - 1 < Mathf.Min(3, shortest)) break;
                        continue;
                    }
                    int a = line[k] / 6, d = line[k] % 6, b = around[a * 6 + d];
                    // Lines never stack: the foot of one is not the top of another.
                    bool fits = counts[a] < maxEdges && counts[b] < maxEdges && !isFoot[a] && !isTop[b] && Open(a, d);
                    if (!fits || !(sea ? HasLanding(a, d) : HasWayRound(a, d)) ||
                        !HexEdgeTraversal.SetCliffBetween(grid, tiles, a, b, true, false)) { run = 0; continue; }
                    blocked[a] |= (byte)(1 << d);
                    blocked[b] |= (byte)(1 << (d + 3) % 6);
                    counts[a]++;
                    counts[b]++;
                    if (!isTop[a]) { isTop[a] = true; placed++; }
                    if (!sea) isFoot[b] = true;
                    run++;
                    if (placed >= target && minimumLine == 1) break;
                }
            }
        }

        Draw(true, coast);
        Draw(false, frequency);
    }
}
