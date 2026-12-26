using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Decides where rivers run. Drainage is flooded inland from the sea, which gives every reachable
/// tile one downstream neighbor along the cheapest valley. Following those neighbors can only end
/// in the sea, a lake or an existing river, and two courses can never cross or loop.
/// </summary>
public sealed class RiverRouter
{
    private const float HillCost = 3f;
    private const float MountainCost = 25f;
    private const float UphillCostPerUnit = 6f;

    public readonly struct LakeOutlet
    {
        public readonly int riverTile;
        public readonly int lakeTile;
        public LakeOutlet(int riverTile, int lakeTile) { this.riverTile = riverTile; this.lakeTile = lakeTile; }
    }

    private readonly HexGrid grid;
    private readonly IReadOnlyDictionary<int, HexTileData> tiles;
    private readonly int[] downstream;
    private readonly float[] cost;
    private readonly List<LakeOutlet> lakeOutlets = new List<LakeOutlet>();

    /// <summary>The lowest-cost spill point of every lake that does not touch the sea, nearest the sea first.</summary>
    public IReadOnlyList<LakeOutlet> LakeOutlets => lakeOutlets;

    /// <param name="meanderCost">Extra cost per tile. A smooth, varied field makes courses bend.</param>
    public RiverRouter(HexGrid grid, IReadOnlyDictionary<int, HexTileData> tiles, Func<int, float> meanderCost)
    {
        this.grid = grid;
        this.tiles = tiles;
        downstream = new int[grid.TileCount];
        cost = new float[grid.TileCount];
        FloodDrainage(meanderCost);
    }

    public static bool IsSea(HexTileData tile) =>
        tile.biome == Biome.Ocean || tile.biome == Biome.Seas || tile.biome == Biome.Coast;

    /// <summary>Inland land tiles, those draining furthest to the sea first.</summary>
    public List<int> GetHeadwaters()
    {
        var result = new List<int>();
        for (int i = 0; i < downstream.Length; i++)
        {
            if (downstream[i] < 0 || tiles[i].isLake || IsSea(tiles[downstream[i]])) continue;
            result.Add(i);
        }
        result.Sort((a, b) => cost[a] != cost[b] ? cost[b].CompareTo(cost[a]) : a.CompareTo(b));
        return result;
    }

    /// <summary>
    /// Follows the drainage from a source. The path holds only new river tiles; the terminal is the
    /// sea, lake or river tile that the last of them flows into.
    /// </summary>
    public bool TryTrace(int source, List<int> path, out int terminal)
    {
        path.Clear();
        terminal = -1;
        if (source < 0 || source >= downstream.Length || downstream[source] < 0) return false;
        if (tiles[source].isRiver || tiles[source].isLake) return false;

        for (int tile = source; ; tile = downstream[tile])
        {
            path.Add(tile);
            // Joining the first river touched keeps two courses from running side by side.
            terminal = FindAdjacentRiver(tile);
            if (terminal >= 0) return true;
            HexTileData next = tiles[downstream[tile]];
            if (!next.isLake && !IsSea(next)) continue;
            terminal = downstream[tile];
            return true;
        }
    }

    private int FindAdjacentRiver(int tile)
    {
        if (tiles[downstream[tile]].isRiver) return downstream[tile];
        int best = -1;
        foreach (int neighbor in grid.neighbors[tile])
        {
            if (!tiles.TryGetValue(neighbor, out HexTileData candidate) || !candidate.isRiver) continue;
            // Prefer the lowest tile touched, so the tributary meets the river heading downstream.
            if (best < 0 || candidate.renderedRiverSurface01 < tiles[best].renderedRiverSurface01) best = neighbor;
        }
        return best;
    }

    private void FloodDrainage(Func<int, float> meanderCost)
    {
        var open = new UnitMovementController.MinHeap();
        var drainedLakeTiles = new HashSet<int>();
        for (int i = 0; i < downstream.Length; i++)
        {
            downstream[i] = -1;
            cost[i] = float.PositiveInfinity;
            if (!tiles.TryGetValue(i, out HexTileData tile) || !IsSea(tile)) continue;
            cost[i] = 0f;
            open.Enqueue(i, 0f);
        }

        while (open.Count > 0)
        {
            int current = open.Dequeue(out float priority);
            if (priority > cost[current]) continue;
            HexTileData currentTile = tiles[current];
            if (currentTile.isLake && !drainedLakeTiles.Contains(current))
                AddLakeOutlet(current, drainedLakeTiles);

            foreach (int neighbor in grid.neighbors[current])
            {
                if (!tiles.TryGetValue(neighbor, out HexTileData tile) || IsSea(tile)) continue;
                if (!tile.isLand && !tile.isLake) continue;

                float step = 1f;
                if (!tile.isLake)
                {
                    step += Mathf.Max(0f, meanderCost(neighbor));
                    if (tile.elevationTier == ElevationTier.Mountain) step += MountainCost;
                    else if (tile.elevationTier == ElevationTier.Hill) step += HillCost;
                    // Water runs from the neighbor to the current tile, so a lower neighbor would flow uphill.
                    if (currentTile.isLand)
                        step += Mathf.Max(0f, currentTile.elevation - tile.elevation) * UphillCostPerUnit;
                }

                float total = cost[current] + step;
                if (total >= cost[neighbor]) continue;
                cost[neighbor] = total;
                downstream[neighbor] = current;
                open.Enqueue(neighbor, total);
            }
        }
    }

    /// <summary>The first tile of a lake the flood settles is where that lake overflows.</summary>
    private void AddLakeOutlet(int firstTile, HashSet<int> drainedLakeTiles)
    {
        var queue = new Queue<int>();
        queue.Enqueue(firstTile);
        drainedLakeTiles.Add(firstTile);
        while (queue.Count > 0)
            foreach (int neighbor in grid.neighbors[queue.Dequeue()])
                if (tiles.TryGetValue(neighbor, out HexTileData tile) && tile.isLake && drainedLakeTiles.Add(neighbor))
                    queue.Enqueue(neighbor);

        int outlet = downstream[firstTile];
        if (outlet >= 0 && !IsSea(tiles[outlet])) lakeOutlets.Add(new LakeOutlet(outlet, firstTile));
    }
}
