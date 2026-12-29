using System.Collections.Generic;
using UnityEngine;

public static class CampaignCliffGenerator
{
    public static void Generate(HexGrid grid, IDictionary<int, HexTileData> tiles, int seed,
        float frequency, float minimumDrop, float continuity, int maxEdges, float plateau, float coast, float[] heights = null)
    {
        if (grid == null || tiles == null) return;
        var random = new System.Random(unchecked(seed ^ 0x434c4946));
        var counts = new byte[grid.TileCount];
        var candidates = new List<(int tile, float score)>();
        int placed = 0;
        maxEdges = Mathf.Clamp(maxEdges, 1, 6);
        minimumDrop = Mathf.Max(0.001f, minimumDrop);
        float Height(int i) => heights == null ? tiles[i].elevation : heights[i];
        if (heights != null) minimumDrop = Mathf.Max(minimumDrop, 0.86f);
        float Rand() => (float)random.NextDouble();
        bool Land(int i) => tiles.TryGetValue(i, out var t) && t != null && t.isPassable &&
            t.isLand && !t.isMountain && !t.isLake && !t.isRiver && t.biome != Biome.Lava;
        bool Protected(HexTileData t) => t.HasCity || t.HasImprovement || t.HasResource || t.district != null;
        var passable = new bool[grid.TileCount];
        var directions = new byte[grid.TileCount * 6];
        var blocked = new byte[grid.TileCount];
        for (int i=0;i<grid.TileCount;i++)
        {
            passable[i] = Land(i);
            for (int edge=0;edge<grid.neighbors[i].Count;edge++)
                directions[i*6+edge] = (byte)HexEdgeTraversal.GetDirection(grid.tileCenters[i],grid.tileCenters[grid.neighbors[i][edge]],grid.HorizontalPeriod);
        }
        bool Open(int a, int b) => (blocked[a] & (1 << HexEdgeTraversal.GetDirection(grid.tileCenters[a],grid.tileCenters[b],grid.HorizontalPeriod))) == 0;

        // Test against every earlier removal. A surviving detour between the two endpoints
        // preserves each original component, without requiring rivers or mountain passes.
        var searchMarks = new int[grid.TileCount];
        var searchQueue = new Queue<int>();
        int searchId = 0;
        bool HasRamp(int a, int b, bool shore)
        {
            foreach (int via in grid.neighbors[a])
                if (via != b && passable[via] && Open(a,via) && grid.neighbors[via].Contains(b) && Open(via,b))
                    return true;
            if (shore) return false;
            searchId++;
            searchQueue.Clear();
            searchQueue.Enqueue(a);
            searchMarks[a] = searchId;
            while (searchQueue.Count > 0)
            {
                int current = searchQueue.Dequeue();
                var neighbors = grid.neighbors[current];
                for (int edge=0;edge<neighbors.Count;edge++)
                {
                    int next = neighbors[edge];
                    if ((current == a && next == b) || searchMarks[next] == searchId ||
                        (blocked[current] & (1 << directions[current*6+edge])) != 0) continue;
                    if (next == b) return true;
                    if (!passable[next]) continue;
                    searchMarks[next] = searchId;
                    searchQueue.Enqueue(next);
                }
            }
            return false;
        }

        for (int i = 0; i < grid.TileCount; i++)
        {
            if (!tiles.TryGetValue(i, out var tile) || tile == null) continue;
            tile.cliffEdgeMask = tile.cliffHigherSideMask = 0;
            if (!Land(i) || Protected(tile)) continue;
            int upland = 0;
            float relief = 0;
            foreach (int n in grid.neighbors[i])
            {
                if (!tiles.TryGetValue(n, out var other) || other == null) continue;
                if (other.isHill || other.isMountain) upland++;
                if (!Protected(other) && (Land(n) || (coast > 0 && other.waterType == TileWaterType.Ocean && !other.isRiver))) relief = Mathf.Max(relief, Height(i) - Height(n));
            }
            if (relief < minimumDrop) continue;
            Vector3 p = grid.tileCenters[i];
            float phase = 2 * Mathf.PI * p.x / grid.HorizontalPeriod;
            float z = p.z / (grid.GetLookupData().s * 5f);
            float geology = Mathf.PerlinNoise((seed & 1023) + Mathf.Cos(phase) * grid.Width / 16f + z,
                ((seed >> 10) & 1023) + Mathf.Sin(phase) * grid.Width / 16f - z);
            float score = Mathf.Lerp(Rand(), geology, continuity) + 0.16f * tile.visualRelief01
                + 0.8f * relief / (1 + relief) + plateau * upland * 0.08f;
            candidates.Add((i, score));
        }

        bool Add(int a, int b)
        {
            if (!HexEdgeTraversal.SetCliffBetween(grid, tiles, a, b, true, false)) return false;
            int d = HexEdgeTraversal.GetDirection(grid.tileCenters[a],grid.tileCenters[b],grid.HorizontalPeriod);
            blocked[a] |= (byte)(1<<d);
            blocked[b] |= (byte)(1<<((d+3)%6));
            if (counts[a]++ == 0) placed++;
            counts[b]++;
            return true;
        }

        HexEdgeTraversal.InvalidateAccessibility();
        int target = Mathf.RoundToInt(candidates.Count * Mathf.Clamp01(frequency));
        // Always leave an alternate landing on the same coast.
        foreach (var candidate in candidates)
        {
            if (placed >= target) break;
            int i = candidate.tile;
            if (Rand() >= coast * (0.5f + tiles[i].visualRelief01)) continue;
            foreach (int n in grid.neighbors[i])
                if (tiles.TryGetValue(n, out var sea) && sea != null && sea.waterType == TileWaterType.Ocean &&
                    !sea.isRiver && !Protected(sea) && Height(i) - Height(n) >= minimumDrop &&
                    counts[n] < maxEdges && HasRamp(i, n, true) && Add(i, n)) break;
        }

        candidates.Sort((a, b) => a.score == b.score ? a.tile.CompareTo(b.tile) : b.score.CompareTo(a.score));
        var eligible = new bool[grid.TileCount];
        foreach (var item in candidates) eligible[item.tile] = true;
        var fronts = new Queue<int>();
        int cursor = 0;
        while (placed < target && (cursor < candidates.Count || fronts.Count > 0))
        {
            int i = fronts.Count > 0 ? fronts.Dequeue() : candidates[cursor++].tile;
            if (!eligible[i] || counts[i] != 0) continue;
            eligible[i] = false;
            bool extends = false;
            foreach (int nearby in grid.neighbors[i])
                if (counts[nearby] > 0 && tiles[nearby].cliffHigherSideMask != 0) { extends = true; break; }
            int limit = Rand() < plateau ? maxEdges : Rand() < continuity ? Mathf.Min(2, maxEdges) : 1;
            if (extends) limit = Mathf.Max(limit, Mathf.Min(2,maxEdges));
            int previous = -1;
            for (int k = 0; k < limit; k++)
            {
                int best = -1;
                float highest = float.NegativeInfinity;
                foreach (int n in grid.neighbors[i])
                {
                    if (!Land(n) || Protected(tiles[n]) || counts[n] >= maxEdges || !Open(i, n)) continue;
                    float drop = Height(i) - Height(n);
                    if (previous >= 0 && !grid.neighbors[previous].Contains(n)) continue;
                    if (drop < minimumDrop || !HasRamp(i, n, false)) continue;
                    bool joined = counts[n] > 0 || (previous >= 0 && grid.neighbors[previous].Contains(n));
                    float score = drop / (1 + drop) + Rand() * 0.24f + (joined ? continuity : 0f);
                    if (score > highest) { best = n; highest = score; }
                }
                if (best < 0 || !Add(i, best)) break;
                previous = best;
                if (Rand() < continuity)
                    foreach (int adjacent in grid.neighbors[i])
                        if (eligible[adjacent] && grid.neighbors[best].Contains(adjacent) &&
                            Height(adjacent) - Height(best) >= minimumDrop)
                        { fronts.Enqueue(adjacent); break; }
            }
        }
    }
}
