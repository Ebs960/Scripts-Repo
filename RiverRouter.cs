using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Decides where water runs. The land is flooded inland from the sea, always from the lowest open shore, so every
/// reachable tile gets one downstream neighbor and valleys collect the land around them. Following those neighbors
/// can only end in the sea, a lake or an existing river, and two courses can never cross or loop.
/// </summary>
public sealed class RiverRouter
{
    private const float HillHeight = 0.9f;
    private const float MountainHeight = 7f;
    private const float RisePerTile = 0.015f; // keeps water moving over level ground

    public readonly struct LakeOutlet
    {
        public readonly int riverTile;
        public readonly int lakeTile;
        public LakeOutlet(int riverTile, int lakeTile) { this.riverTile = riverTile; this.lakeTile = lakeTile; }
    }

    private readonly HexGrid grid;
    private readonly IReadOnlyDictionary<int, HexTileData> tiles;
    private readonly int[] downstream;
    private readonly float[] level;
    private readonly bool[] claimed;
    private readonly List<int> settled = new List<int>(); // from the sea inland
    private readonly List<int>[] upstream;
    private readonly List<LakeOutlet> lakeOutlets = new List<LakeOutlet>();
    private static readonly List<int> None = new List<int>();

    /// <summary>The spill point of every lake that does not touch the sea, lowest first.</summary>
    public IReadOnlyList<LakeOutlet> LakeOutlets => lakeOutlets;

    /// <param name="ground">Height of the ground apart from hills and mountains. Smooth, varied values make valleys.</param>
    public RiverRouter(HexGrid grid, IReadOnlyDictionary<int, HexTileData> tiles, Func<int, float> ground)
    {
        this.grid = grid;
        this.tiles = tiles;
        downstream = new int[grid.TileCount];
        level = new float[grid.TileCount];
        claimed = new bool[grid.TileCount];
        upstream = new List<int>[grid.TileCount];
        FloodDrainage(ground);
    }

    public static bool IsSea(HexTileData tile) =>
        tile.biome == Biome.Ocean || tile.biome == Biome.Seas || tile.biome == Biome.Coast;

    /// <summary>The tile this one drains into, or -1.</summary>
    public int DownstreamOf(int tile) => downstream[tile];

    /// <summary>The tiles that drain into this one.</summary>
    public IReadOnlyList<int> UpstreamOf(int tile) => upstream[tile] ?? None;

    public bool IsRiver(int tile) => claimed[tile] || tiles.TryGetValue(tile, out HexTileData data) && data.isRiver;

    /// <summary>True when a river lies within two tiles.</summary>
    public bool IsNearRiver(int tile)
    {
        foreach (int near in grid.neighbors[tile])
        {
            if (IsRiver(near)) return true;
            foreach (int far in grid.neighbors[near]) if (far != tile && IsRiver(far)) return true;
        }
        return false;
    }

    /// <summary>Marks a course that will become a river, so later ones join it.</summary>
    public void Claim(List<int> path)
    {
        foreach (int tile in path) claimed[tile] = true;
    }

    /// <summary>Water passing through every tile when each adds its own rain.</summary>
    public float[] GatherFlow(Func<int, float> rain)
    {
        var flow = new float[downstream.Length];
        for (int k = settled.Count - 1; k >= 0; k--)
        {
            int tile = settled[k];
            flow[tile] += Mathf.Max(0f, rain(tile));
            if (downstream[tile] >= 0) flow[downstream[tile]] += flow[tile];
        }
        return flow;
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
        if (IsRiver(source) || tiles[source].isLake) return false;

        for (int tile = source; ;)
        {
            path.Add(tile);
            // Joining the first water touched keeps two courses from running side by side.
            terminal = FindAdjacentRiver(tile);
            if (terminal < 0) terminal = FindAdjacentStillWater(tile);
            if (terminal >= 0) return true;

            // Where the valley doubles back beside itself the river has cut through the neck.
            int next = downstream[tile];
            for (int below = next; below >= 0 && tiles[below].isLand && !tiles[below].isLake; below = downstream[below])
                if (grid.neighbors[tile].Contains(below)) next = below;
            tile = next;
        }
    }

    private int FindAdjacentRiver(int tile)
    {
        if (IsRiver(downstream[tile])) return downstream[tile];
        int best = -1;
        foreach (int neighbor in grid.neighbors[tile])
        {
            if (!IsRiver(neighbor)) continue;
            // Prefer the lowest tile touched, so the tributary meets the river heading downstream.
            if (best < 0 || level[neighbor] < level[best]) best = neighbor;
        }
        return best;
    }

    private int FindAdjacentStillWater(int tile)
    {
        HexTileData below = tiles[downstream[tile]];
        if (IsSea(below) || below.isLake) return downstream[tile];
        int lake = -1;
        foreach (int neighbor in grid.neighbors[tile])
        {
            if (!tiles.TryGetValue(neighbor, out HexTileData data)) continue;
            if (IsSea(data)) return neighbor;
            // A lake further up drains toward this tile, not the other way round.
            if (data.isLake && level[neighbor] < level[tile]) lake = neighbor;
        }
        return lake;
    }

    private void FloodDrainage(Func<int, float> ground)
    {
        var open = new UnitMovementController.MinHeap();
        var drainedLakeTiles = new HashSet<int>();
        for (int i = 0; i < downstream.Length; i++)
        {
            downstream[i] = -1;
            level[i] = float.PositiveInfinity;
            if (!tiles.TryGetValue(i, out HexTileData tile) || !IsSea(tile)) continue;
            level[i] = float.NegativeInfinity;
            open.Enqueue(i, float.MinValue);
        }

        while (open.Count > 0)
        {
            int current = open.Dequeue();
            HexTileData currentTile = tiles[current];
            bool sea = IsSea(currentTile);
            if (!sea)
            {
                settled.Add(current);
                if (currentTile.isLake && !drainedLakeTiles.Contains(current)) AddLakeOutlet(current, drainedLakeTiles);
            }

            foreach (int neighbor in grid.neighbors[current])
            {
                // Reached first from the lowest shore: that is the way its water leaves.
                if (!float.IsPositiveInfinity(level[neighbor])) continue;
                if (!tiles.TryGetValue(neighbor, out HexTileData tile) || !tile.isLand && !tile.isLake) continue;

                float height = ground(neighbor);
                if (!tile.isLake)
                {
                    if (tile.elevationTier == ElevationTier.Mountain) height += MountainHeight;
                    else if (tile.elevationTier == ElevationTier.Hill) height += HillHeight;
                }
                level[neighbor] = sea ? height : Mathf.Max(height, level[current] + RisePerTile);
                downstream[neighbor] = current;
                (upstream[current] ??= new List<int>()).Add(neighbor);
                open.Enqueue(neighbor, level[neighbor]);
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
