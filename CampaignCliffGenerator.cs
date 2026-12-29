using System.Collections.Generic;
using UnityEngine;

public static class CampaignCliffGenerator
{
    public static void Generate(HexGrid grid, IDictionary<int, HexTileData> tiles, int seed,
        float frequency, float minimumDrop, float continuity, int maxEdges, float plateau, float coast)
    {
        if (grid == null || tiles == null) return;
        var random = new System.Random(unchecked(seed ^ 0x434c4946));
        var counts = new byte[grid.TileCount];
        var candidates = new List<(int tile, float score)>();
        int placed = 0;
        maxEdges = Mathf.Clamp(maxEdges, 1, 6);
        minimumDrop = Mathf.Max(0.001f, minimumDrop);
        float Rand() => (float)random.NextDouble();
        bool Land(int i) => tiles.TryGetValue(i, out var t) && t != null && t.isPassable &&
            t.isLand && !t.isMountain && !t.isLake && !t.isRiver && t.biome != Biome.Lava;
        bool Protected(HexTileData t) => t.HasCity || t.HasImprovement || t.HasResource || t.district != null;
        bool Open(int a, int b) => !HexEdgeTraversal.HasCliffBetween(grid, tiles, a, b);

        // Test against every earlier removal. A surviving detour between the two endpoints
        // preserves each original component, without requiring rivers or mountain passes.
        bool HasRamp(int a, int b, bool shore)
        {
            foreach (int via in grid.neighbors[a])
            {
                if (via == b || !Land(via) || !Open(a, via)) continue;
                if (grid.neighbors[via].Contains(b) && Open(via, b)) return true;
                if (shore) continue;
                foreach (int last in grid.neighbors[via])
                    if (last != a && last != b && Land(last) && grid.neighbors[last].Contains(b)
                        && Open(via, last) && Open(last, b)) return true;
            }
            return false;
        }

        for (int i = 0; i < grid.TileCount; i++)
        {
            if (!tiles.TryGetValue(i, out var tile) || tile == null) continue;
            tile.cliffEdgeMask = tile.cliffHigherSideMask = 0;
            if (!Land(i) || !tile.isHill || Protected(tile)) continue;
            int upland = 0;
            float relief = 0;
            foreach (int n in grid.neighbors[i])
            {
                if (!tiles.TryGetValue(n, out var other) || other == null) continue;
                if (other.isHill || other.isMountain) upland++;
                if (!Protected(other) && ((Land(n) && !other.isHill) || (coast > 0 && other.waterType == TileWaterType.Ocean && !other.isRiver))) relief = Mathf.Max(relief, tile.elevation - other.elevation);
            }
            if (relief < minimumDrop) continue;
            Vector3 p = grid.tileCenters[i];
            float phase = 2 * Mathf.PI * p.x / grid.HorizontalPeriod;
            float z = p.z / (grid.GetLookupData().s * 5f);
            float geology = Mathf.PerlinNoise((seed & 1023) + Mathf.Cos(phase) * grid.Width / 16f + z,
                ((seed >> 10) & 1023) + Mathf.Sin(phase) * grid.Width / 16f - z);
            float score = Mathf.Lerp(Rand(), geology, continuity) + 0.16f * tile.visualRelief01
                + 0.18f * relief / (1 + relief) + plateau * upland * 0.08f;
            candidates.Add((i, score));
        }

        bool Add(int a, int b)
        {
            if (!HexEdgeTraversal.SetCliffBetween(grid, tiles, a, b)) return false;
            if (counts[a]++ == 0) placed++;
            counts[b]++;
            return true;
        }

        int target = Mathf.RoundToInt(candidates.Count * Mathf.Clamp01(frequency));
        // Always leave an alternate landing on the same coast.
        foreach (var candidate in candidates)
        {
            if (placed >= target) break;
            int i = candidate.tile;
            if (Rand() >= coast * (0.5f + tiles[i].visualRelief01)) continue;
            foreach (int n in grid.neighbors[i])
                if (tiles.TryGetValue(n, out var sea) && sea != null && sea.waterType == TileWaterType.Ocean &&
                    !sea.isRiver && !Protected(sea) && tiles[i].elevation - sea.elevation >= minimumDrop &&
                    counts[n] < maxEdges && HasRamp(i, n, true) && Add(i, n)) break;
        }

        candidates.Sort((a, b) => a.score == b.score ? a.tile.CompareTo(b.tile) : b.score.CompareTo(a.score));
        foreach (var candidate in candidates)
        {
            if (placed >= target) break;
            int i = candidate.tile;
            if (counts[i] != 0) continue;
            int limit = Rand() < plateau ? (Rand() < 0.12f ? maxEdges : Mathf.Min(2, maxEdges)) : 1;
            int previous = -1;
            for (int k = 0; k < limit; k++)
            {
                int best = -1;
                float highest = float.NegativeInfinity;
                foreach (int n in grid.neighbors[i])
                {
                    if (!Land(n) || Protected(tiles[n]) || tiles[n].isHill || counts[n] >= maxEdges || !Open(i, n)) continue;
                    float drop = tiles[i].elevation - tiles[n].elevation;
                    if (previous >= 0 && !grid.neighbors[previous].Contains(n)) continue;
                    if (drop < minimumDrop || !HasRamp(i, n, false)) continue;
                    bool joined = counts[n] > 0 || (previous >= 0 && grid.neighbors[previous].Contains(n));
                    float score = drop / (1 + drop) + Rand() * 0.24f + (joined ? continuity : 0f);
                    if (score > highest) { best = n; highest = score; }
                }
                if (best < 0 || !Add(i, best)) break;
                previous = best;
            }
        }
    }
}
