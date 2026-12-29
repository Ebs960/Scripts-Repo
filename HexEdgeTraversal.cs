using System;
using System.Collections.Generic;
using UnityEngine;

public enum HexEdgeDirection : byte
{
    Right = 0,
    DownRight = 1,
    DownLeft = 2,
    Left = 3,
    UpLeft = 4,
    UpRight = 5
}

/// <summary>Shared edge queries and cliff traversal rules for the wrapped campaign hex grid.</summary>
public static class HexEdgeTraversal
{
    private const byte AllEdgeBits = 0x3F;

    public static bool HasCliff(HexTileData tile, int direction)
    {
        return tile != null && direction >= 0 && direction < 6
            && (tile.cliffEdgeMask & (1 << direction)) != 0;
    }

    public static bool IsHigherSide(HexTileData tile, int direction)
    {
        return HasCliff(tile, direction)
            && (tile.cliffHigherSideMask & (1 << direction)) != 0;
    }

    public static bool UnitIgnoresCliffs(BaseUnit unit)
    {
        if (unit == null) return false;
        if (unit.currentLayer != TileLayer.Surface) return true;
        CombatUnit combat = unit as CombatUnit;
        return combat != null && combat.data != null
            && (CombatUnitData.IsAirCategory(combat.data.unitType)
                || CombatUnitData.IsSpaceCategory(combat.data.unitType));
    }

    public static bool TryGetDirection(TileSystem tiles, int fromTile, int toTile, out int direction)
    {
        direction = -1;
        if (tiles == null || fromTile < 0 || toTile < 0) return false;
        int[] neighbors = tiles.GetNeighbors(fromTile);
        if (Array.IndexOf(neighbors, toTile) < 0) return false;

        direction = GetDirection(tiles.GetTileCenterFlat(fromTile), tiles.GetTileCenterFlat(toTile),
            tiles.HorizontalPeriod);
        return true;
    }

    public static bool HasCliffBetween(HexGrid grid, IDictionary<int, HexTileData> tiles,
        int firstIndex, int secondIndex)
    {
        if (grid == null || tiles == null
            || firstIndex < 0 || firstIndex >= grid.TileCount
            || secondIndex < 0 || secondIndex >= grid.TileCount
            || !tiles.TryGetValue(firstIndex, out HexTileData first)
            || !tiles.TryGetValue(secondIndex, out HexTileData second)
            || grid.neighbors == null || grid.neighbors[firstIndex] == null
            || !grid.neighbors[firstIndex].Contains(secondIndex))
            return false;
        int direction = GetDirection(grid.tileCenters[firstIndex], grid.tileCenters[secondIndex],
            grid.HorizontalPeriod);
        return HasCliff(first, direction) || HasCliff(second, (direction + 3) % 6);
    }

    public static bool CanCross(TileSystem tiles, int fromTile, int toTile, bool ignoreCliffs = false)
    {
        if (ignoreCliffs || !TryGetDirection(tiles, fromTile, toTile, out int direction))
            return true;

        HexTileData from = tiles.GetTileData(fromTile);
        HexTileData to = tiles.GetTileData(toTile);
        int opposite = (direction + 3) % 6;
        return !HasCliff(from, direction) && !HasCliff(to, opposite);
    }

    public static bool SetCliffBetween(HexGrid grid, IDictionary<int, HexTileData> tiles,
        int firstIndex, int secondIndex)
    {
        if (grid == null || tiles == null || firstIndex < 0 || secondIndex < 0
            || firstIndex >= grid.TileCount || secondIndex >= grid.TileCount
            || !tiles.TryGetValue(firstIndex, out HexTileData first)
            || !tiles.TryGetValue(secondIndex, out HexTileData second)
            || grid.neighbors == null || grid.neighbors[firstIndex] == null
            || !grid.neighbors[firstIndex].Contains(secondIndex))
            return false;

        int direction = GetDirection(grid.tileCenters[firstIndex], grid.tileCenters[secondIndex],
            grid.HorizontalPeriod);
        int opposite = (direction + 3) % 6;
        first.cliffEdgeMask = (byte)((first.cliffEdgeMask | (1 << direction)) & AllEdgeBits);
        second.cliffEdgeMask = (byte)((second.cliffEdgeMask | (1 << opposite)) & AllEdgeBits);

        if (first.elevation >= second.elevation)
        {
            first.cliffHigherSideMask |= (byte)(1 << direction);
            second.cliffHigherSideMask &= (byte)~(1 << opposite);
        }
        else
        {
            first.cliffHigherSideMask &= (byte)~(1 << direction);
            second.cliffHigherSideMask |= (byte)(1 << opposite);
        }
        first.cliffHigherSideMask &= first.cliffEdgeMask;
        second.cliffHigherSideMask &= second.cliffEdgeMask;
        return true;
    }

    public static void RestoreMasks(HexGrid grid, IDictionary<int, HexTileData> tiles,
        IList<int> edgeMasks, IList<int> higherSideMasks)
    {
        if (grid == null || tiles == null || edgeMasks == null || edgeMasks.Count == 0) return;
        foreach (KeyValuePair<int, HexTileData> pair in tiles)
        {
            int index = pair.Key;
            if (pair.Value == null || index < 0 || index >= edgeMasks.Count) continue;
            byte edges = (byte)(edgeMasks[index] & AllEdgeBits);
            byte higher = higherSideMasks != null && index < higherSideMasks.Count
                ? (byte)(higherSideMasks[index] & AllEdgeBits)
                : pair.Value.cliffHigherSideMask;
            pair.Value.cliffEdgeMask = edges;
            pair.Value.cliffHigherSideMask = (byte)(higher & edges);
        }

        for (int tileIndex = 0; tileIndex < grid.TileCount; tileIndex++)
        {
            if (!tiles.TryGetValue(tileIndex, out HexTileData tile) || tile == null) continue;
            foreach (int neighborIndex in grid.neighbors[tileIndex])
            {
                if (neighborIndex <= tileIndex || !tiles.TryGetValue(neighborIndex, out HexTileData neighbor)
                    || neighbor == null)
                    continue;

                int direction = GetDirection(grid.tileCenters[tileIndex], grid.tileCenters[neighborIndex],
                    grid.HorizontalPeriod);
                int opposite = (direction + 3) % 6;
                bool hasCliff = HasCliff(tile, direction) || HasCliff(neighbor, opposite);
                if (!hasCliff) continue;
                tile.cliffEdgeMask |= (byte)(1 << direction);
                neighbor.cliffEdgeMask |= (byte)(1 << opposite);
                bool firstIsHigher = IsHigherSide(tile, direction) || !IsHigherSide(neighbor, opposite)
                    && tile.elevation >= neighbor.elevation;
                if (firstIsHigher)
                {
                    tile.cliffHigherSideMask |= (byte)(1 << direction);
                    neighbor.cliffHigherSideMask &= (byte)~(1 << opposite);
                }
                else
                {
                    tile.cliffHigherSideMask &= (byte)~(1 << direction);
                    neighbor.cliffHigherSideMask |= (byte)(1 << opposite);
                }
            }
        }
    }

    private static int GetDirection(Vector3 from, Vector3 to, float period)
    {
        float dx = to.x - from.x;
        if (period > 0f) dx -= period * Mathf.Round(dx / period);
        float degrees = Mathf.Atan2(to.z - from.z, dx) * Mathf.Rad2Deg;
        return ((Mathf.RoundToInt(degrees / 60f) % 6) + 6) % 6;
    }
}
