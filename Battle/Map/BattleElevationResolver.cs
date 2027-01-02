using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The hills and hollows of a battle board. Every board is one piece of country: loose knolls, a ridge with saddles, a
/// valley, or two hills that face each other. Neighboring cells never differ by more than one level, so every slope can be climbed.
/// </summary>
public static class BattleElevationResolver
{
    private static readonly (int q, int r)[] Around = { (1, 0), (1, -1), (0, -1), (-1, 0), (-1, 1), (0, 1) };

    public static void GenerateLocalElevations(BattleMap map, HexTileData anchor, int seed, bool levelMiddle = false)
    {
        if (map == null || anchor == null) return;
        int radius = 1;
        foreach (var cell in map.Cells) radius = Mathf.Max(radius, Radial(cell));

        bool mountain = anchor.isMountain || anchor.elevationTier == ElevationTier.Mountain;
        bool hill = !mountain && (anchor.isHill || anchor.elevationTier == ElevationTier.Hill);
        float usual = mountain ? 1.75f : hill ? 1.55f : 1.05f, strength = mountain ? 2f : hill ? 1.9f : 1.45f, form = mountain ? 1.5f : hill ? 1.3f : .95f;
        int highest = mountain || hill ? 3 : 2;
        if (!mountain && !hill && anchor.biome == Biome.Swamp) { strength *= .6f; form *= .5f; }

        int salt = seed & 0xFFFFFF, shape = Mathf.Min(3, (int)(BattleNoise.Any(salt, 3) * 4f));
        float angle = BattleNoise.Any(salt, 7) * Mathf.PI, aside = (BattleNoise.Any(salt, 5) - .5f) * radius * .9f;
        float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle), wide = 2f * (radius * .2f) * (radius * .2f);
        Vector2 one = new Vector2(Mathf.Cos(angle + .5f), Mathf.Sin(angle + .5f)) * (radius * .5f);

        foreach (var cell in map.Cells)
        {
            float x = cell.LocalQ + cell.LocalR * .5f, y = cell.LocalR * .8660254f; // one unit is the way to the next cell
            float noise = .7f * BattleNoise.At(x * .19f, y * .19f, salt) + .3f * BattleNoise.At(x * .41f, y * .41f, salt + 911);
            float across = -x * sin + y * cos - aside + 2.4f * BattleNoise.At(x * .13f, y * .13f, salt + 57);
            float land;
            switch (shape)
            {
                case 1: // a ridge with saddles
                    land = Mathf.Exp(-across * across / 3.6f) * (.75f + .6f * BattleNoise.At((x * cos + y * sin) * .22f, 3.1f, salt + 77));
                    break;
                case 2: // a valley
                    land = .35f - 1.35f * Mathf.Exp(-across * across / 4.4f);
                    break;
                case 3: // two hills
                    land = Mathf.Max(Mathf.Exp(-(new Vector2(x, y) - one).sqrMagnitude / wide), Mathf.Exp(-(new Vector2(x, y) + one).sqrMagnitude / wide)) - .15f;
                    break;
                default: // knolls
                    land = .35f * BattleNoise.At(x * .3f, y * .3f, salt + 5);
                    break;
            }
            float level = usual + strength * noise + form * land;
            // Towns and forts stand on even ground.
            if (levelMiddle) level = Mathf.Lerp(hill || mountain ? 2f : 1f, level, Mathf.Clamp01((Radial(cell) - 2f) / 3f));
            cell.ElevationLevel = cell.HasRiver || cell.IsWater ? 0 : Mathf.Clamp(Mathf.FloorToInt(level + .5f), 0, highest);
        }
        LowerBeaches(map);
        EvenOut(map);
        ApplyCliffEdges(map);
    }

    // Beaches stay at sea level + 1 and slope inland, so landings are never walled in by cliffs.
    private static void LowerBeaches(BattleMap map)
    {
        foreach (var cell in map.Cells)
            if (cell.HasBeach) cell.ElevationLevel = Mathf.Min(cell.ElevationLevel, 1);
    }

    // No step is higher than one level. This also slopes the banks of rivers, which would otherwise split the board in two.
    private static void EvenOut(BattleMap map)
    {
        bool changed = true;
        for (int pass = 0; pass < 4 && changed; pass++)
        {
            changed = false;
            foreach (var cell in map.Cells)
                foreach (var way in Around)
                {
                    if (!map.TryGetBattleIndex(cell.LocalQ + way.q, cell.LocalR + way.r, out int next)) continue;
                    int most = map.Cells[next].ElevationLevel + 1;
                    if (cell.ElevationLevel <= most) continue;
                    cell.ElevationLevel = most;
                    changed = true;
                }
        }
    }

    private static int Radial(BattleCell cell) => Mathf.Max(Mathf.Abs(cell.LocalQ), Mathf.Max(Mathf.Abs(cell.LocalR), Mathf.Abs(cell.LocalS)));

    private static void ApplyCliffEdges(BattleMap map)
    {
        foreach (var cell in map.Cells)
            foreach (int n in cell.NeighborIndices ?? System.Array.Empty<int>())
                cell.SetCliffTowardNeighbor(n, Mathf.Abs(cell.ElevationLevel - map.Cells[n].ElevationLevel) >= 2);
    }
}

/// <summary>Smooth noise that is the same on every computer, for boards that both sides of a battle must agree on.</summary>
public static class BattleNoise
{
    /// <summary>From 0 to 1.</summary>
    public static float Any(int x, int y)
    {
        unchecked
        {
            uint h = (uint)x * 374761393u + (uint)y * 668265263u;
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xFFFFFF) / 16777216f;
        }
    }

    /// <summary>From -1 to 1.</summary>
    public static float At(float x, float y, int seed)
    {
        x += (seed & 1023) * 1.37f;
        y += ((seed >> 10) & 1023) * 1.91f;
        int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y);
        float fx = x - ix, fy = y - iy;
        fx = fx * fx * (3f - 2f * fx);
        fy = fy * fy * (3f - 2f * fy);
        float low = Mathf.Lerp(Any(ix, iy), Any(ix + 1, iy), fx), high = Mathf.Lerp(Any(ix, iy + 1), Any(ix + 1, iy + 1), fx);
        return Mathf.Lerp(low, high, fy) * 2f - 1f;
    }

    /// <summary>The cells where something grows: exactly this share of them, gathered in patches instead of strewn about.</summary>
    public static HashSet<int> Patches(List<BattleCell> cells, float share, int seed, int salt, float size)
    {
        var chosen = new HashSet<int>();
        int count = Mathf.RoundToInt(cells.Count * share);
        if (count <= 0) return chosen;
        var ranked = new List<(float value, int index)>(cells.Count);
        foreach (var cell in cells)
        {
            float x = cell.LocalQ + cell.LocalR * .5f, y = cell.LocalR * .8660254f;
            ranked.Add((At(x / size, y / size, (seed & 0xFFFFFF) + salt) + .3f * At(x * .9f, y * .9f, (seed & 0xFFFFFF) + salt + 31), cell.BattleIndex));
        }
        ranked.Sort((a, b) => a.value != b.value ? b.value.CompareTo(a.value) : a.index.CompareTo(b.index));
        for (int i = 0; i < count && i < ranked.Count; i++) chosen.Add(ranked[i].index);
        return chosen;
    }
}
