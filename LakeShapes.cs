using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Lakes with a character of their own: long rift lakes, crescents, ring lakes around an island, drowned valleys with
/// arms, and great lakes joined by a narrow strait. The round ones come from the planet generator itself.
/// </summary>
public static class LakeShapes
{
    public enum Kind { Round, Rift, Crescent, Ring, Valley, Great }

    public static Kind Pick(System.Random random, bool greatAllowed)
    {
        double roll = random.NextDouble();
        if (greatAllowed && roll < 0.10) return Kind.Great;
        return roll < 0.34 ? Kind.Round : roll < 0.58 ? Kind.Rift : roll < 0.74 ? Kind.Crescent : roll < 0.84 ? Kind.Ring : Kind.Valley;
    }

    /// <summary>The tiles of a lake, or null when it does not fit here.</summary>
    public static List<int> Draw(HexGrid grid, Kind kind, int center, System.Random random, Func<int, bool> free)
    {
        var lake = new List<int>();
        float heading = Between(random, 0f, Mathf.PI * 2f);
        bool fits;
        switch (kind)
        {
            case Kind.Rift:
            {
                int length = random.Next(6, 11);
                float bend = Between(random, -0.12f, 0.12f);
                fits = Trail(grid, lake, center, heading, (length + 1) / 2, bend, 0.25f, random, free, out _)
                    && Trail(grid, lake, center, heading + Mathf.PI, length / 2 + 1, -bend, 0.25f, random, free, out _);
                break;
            }
            case Kind.Crescent:
            {
                int length = random.Next(5, 8);
                float bend = (random.Next(2) == 0 ? 1f : -1f) * Between(random, 0.42f, 0.62f);
                fits = Trail(grid, lake, center, heading, length, bend, 0f, random, free, out _);
                if (fits) // widest in the middle, on the outer side
                    for (int i = length / 2 - 1; i <= length / 2; i++) Widen(grid, lake, lake[i], heading + bend * i - Mathf.Sign(bend) * Mathf.PI * 0.5f, free);
                break;
            }
            case Kind.Ring:
            {
                fits = free(center);
                int gap = random.Next(3) == 0 ? random.Next(6) : -1, k = 0;
                foreach (int n in grid.neighbors[center]) { fits &= free(n); if (k++ != gap) lake.Add(n); }
                break;
            }
            case Kind.Valley:
            {
                int trunk = random.Next(4, 6);
                fits = Trail(grid, lake, center, heading, trunk, Between(random, -0.3f, 0.3f), 0f, random, free, out _);
                float side = random.Next(2) == 0 ? 1f : -1f;
                for (int i = 1; fits && i < trunk && i < 4; i++, side = -side)
                    Trail(grid, lake, lake[i], heading + side * Between(random, 0.95f, 1.45f), random.Next(2, 4), 0f, 0f, random, free, out _);
                break;
            }
            case Kind.Great:
            {
                fits = Blob(grid, lake, center, free);
                fits = fits && Trail(grid, lake, center, heading, 5, 0f, 0f, random, free, out int second) && Blob(grid, lake, second, free);
                if (fits && random.Next(2) == 0 && Trail(grid, lake, center, heading + Between(random, 1.8f, 2.6f), 4, 0f, 0f, random, free, out int third)) Blob(grid, lake, third, free);
                break;
            }
            default: return null;
        }
        return fits && lake.Count >= 4 ? lake : null;
    }

    private static float Between(System.Random random, float from, float to) => from + (to - from) * (float)random.NextDouble();

    private static bool Trail(HexGrid grid, List<int> lake, int tile, float heading, int length, float bend, float widen, System.Random random, Func<int, bool> free, out int end)
    {
        end = tile;
        for (int i = 0; i < length; i++)
        {
            if (i > 0) { end = tile = Next(grid, tile, heading + Between(random, -0.62f, 0.62f)); heading += bend; }
            if (tile < 0 || !free(tile)) return false;
            if (!lake.Contains(tile)) lake.Add(tile);
            if (widen > 0f && i > 0 && random.NextDouble() < widen) Widen(grid, lake, tile, heading + Mathf.PI * 0.5f, free);
        }
        return true;
    }

    private static void Widen(HexGrid grid, List<int> lake, int tile, float direction, Func<int, bool> free)
    {
        int beside = Next(grid, tile, direction);
        if (beside >= 0 && free(beside) && !lake.Contains(beside)) lake.Add(beside);
    }

    private static bool Blob(HexGrid grid, List<int> lake, int center, Func<int, bool> free)
    {
        if (center < 0 || !free(center)) return false;
        if (!lake.Contains(center)) lake.Add(center);
        int added = 0;
        foreach (int n in grid.neighbors[center]) { if (!free(n)) continue; added++; if (!lake.Contains(n)) lake.Add(n); }
        return added >= 5;
    }

    /// <summary>The neighbor that lies most nearly in the given direction.</summary>
    private static int Next(HexGrid grid, int tile, float direction)
    {
        Vector3 from = grid.tileCenters[tile];
        int best = -1; float most = 0.5f;
        foreach (int n in grid.neighbors[tile])
        {
            float dx = grid.tileCenters[n].x - from.x, dz = grid.tileCenters[n].z - from.z, period = grid.HorizontalPeriod;
            if (dx > period * 0.5f) dx -= period; else if (dx < -period * 0.5f) dx += period;
            float along = (dx * Mathf.Cos(direction) + dz * Mathf.Sin(direction)) / Mathf.Max(1e-5f, Mathf.Sqrt(dx * dx + dz * dz));
            if (along > most) { most = along; best = n; }
        }
        return best;
    }
}
