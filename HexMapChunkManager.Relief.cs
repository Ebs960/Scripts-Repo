using UnityEngine;

public partial class HexMapChunkManager
{
    // Used before chunk construction and again when a planet becomes visible.
    internal float[] BuildCampaignHeights(PlanetGenerator planet, HexGrid map)
    {
        var p = campaignTerrainStyle;
        var heights = new float[map.TileCount];
        var distance = new int[map.TileCount];
        var pending = new System.Collections.Generic.Queue<int>();
        for (int i = 0; i < heights.Length; ++i)
        {
            distance[i] = 4;
            if (!planet.data.TryGetValue(i, out var tile) || !tile.isLand || tile.elevationTier != ElevationTier.Mountain) continue;
            distance[i] = 0;
            pending.Enqueue(i);
        }
        while (pending.Count > 0)
        {
            int i = pending.Dequeue();
            foreach (int n in map.neighbors[i])
                if (distance[n] > distance[i] + 1 && planet.data.TryGetValue(n, out var t) && t.isLand)
                { distance[n] = distance[i] + 1; pending.Enqueue(n); }
        }
        float scale = map.GetLookupData().s * 1.7320508f / (2f * Mathf.PI);
        int seed = unchecked(planet.Seed * 486187739 + surfaceUndulationSeed);
        for (int i = 0; i < heights.Length; ++i)
        {
            if (!planet.data.TryGetValue(i, out var tile) || !tile.isLand || tile.isLake) continue;
            var pos = map.tileCenters[i];
            float Noise(float size, int key) => PeriodicRollingNoise(pos.x, pos.z, scale * size, seed ^ key, map.HorizontalPeriod);
            float continent = Noise(p.continentalScaleHexes, 0x174e5a1);
            float regional = Noise(p.regionalScaleHexes, 0x2357ab);
            float local = Noise(p.localScaleHexes, 0x6d2b79f5);
            float physical = planet.NormalizeGeneratedLandElevation(tile.elevation);
            float signal = Mathf.Clamp01(0.38f + 0.34f * continent + 0.38f * regional + 0.22f * physical);
            float broad = Mathf.Lerp(p.regionalLowlandHeight, p.regionalPlainsHeight, SmoothStep(0.07f,0.29f,signal));
            broad = Mathf.Lerp(broad,p.regionalUplandHeight,SmoothStep(0.30f,0.48f,signal));
            broad = Mathf.Lerp(broad,p.regionalHighlandHeight,SmoothStep(0.49f,0.61f,signal));
            broad = Mathf.Lerp(broad,p.regionalPlateauHeight,SmoothStep(0.64f,0.70f,signal));
            float baseY = p.flatHeightAboveSea + (continent + 1f) * 0.5f * p.continentalElevationStrength +
                (regional + 1f) * 0.5f * p.regionalElevationStrength + physical * p.generatedElevationInfluence;
            float y = Mathf.Lerp(baseY,broad,p.regionalGeographyStrength) + local * p.localElevationStrength * 0.35f;
            if (tile.isHill || tile.elevationTier == ElevationTier.Hill)
                y += Mathf.Max(0,p.hillHeightAboveSea - p.flatHeightAboveSea) +
                    p.hillHeightVariation * Mathf.Lerp(regional, tile.visualRelief01 * 2f - 1f, p.hillLocalReliefInfluence);
            float apron = distance[i] == 0 ? 1f : distance[i] == 1 ? 0.52f : distance[i] == 2 ? 0.24f : distance[i] == 3 ? 0.08f : 0f;
            heights[i] = Mathf.Lerp(y, Mathf.Max(y, p.foothillHeight + 0.22f * regional), apron);
        }
        return heights;
    }

    internal CampaignTerrainStyleProfile ActiveTerrainStyle => _activeStyle;
    internal bool IsCliff(int tile, int edge) => TryGetTile(tile, out var t) && HexEdgeTraversal.HasCliff(t, edge);

    int NeighborAtEdge(int tile, int edge) => grid.GetTileAtPosition(grid.tileCenters[tile] +
        new Vector3(EdgeNormalX[edge], 0, EdgeNormalZ[edge]) * (_hexRadius * 1.05f));

    static bool IsStillWater(HexTileData tile) =>
        tile.waterType == TileWaterType.Ocean || tile.waterType == TileWaterType.Lake;

    // A single blocked edge dies out at the triple junction. Two blocked edges
    // split the three incident tiles into two ledges. The open pair always shares Y.
    bool TryFormationCorner(int i, int j, int k, out float height)
    {
        height = 0;
        if (!TryGetTile(i, out var a) || !TryGetTile(j, out var b) || !TryGetTile(k, out var c)) return false;
        if ((a.cliffEdgeMask | b.cliffEdgeMask | c.cliffEdgeMask) == 0 &&
            !(UsesGeographicalElevation && (IsStillWater(a) || IsStillWater(b) || IsStillWater(c)))) return false;
        bool ij = HexEdgeTraversal.HasCliffBetween(grid, planetGenerator.data, i, j);
        bool ik = HexEdgeTraversal.HasCliffBetween(grid, planetGenerator.data, i, k);
        bool jk = HexEdgeTraversal.HasCliffBetween(grid, planetGenerator.data, j, k);
        int edges = (ij ? 1 : 0) + (ik ? 1 : 0) + (jk ? 1 : 0);
        bool wet = IsStillWater(a) || IsStillWater(b) || IsStillWater(c);
        if (edges < 2 && wet && !(IsStillWater(a) && IsStillWater(b) && IsStillWater(c)))
        {
            int water = IsStillWater(a) ? i : IsStillWater(b) ? j : k;
            height = GetTileWaterSurfaceY(water, planetGenerator.data[water]) + Style.bevelDrop;
            return true;
        }
        if (edges == 0) return false;
        float y = GetRenderedTerrainWorldY(i), u = GetRenderedTerrainWorldY(j), v = GetRenderedTerrainWorldY(k);
        if (edges == 1) { height = (y + u + v) / 3f; return true; }
        bool Upper(int first, int second) => HexEdgeTraversal.IsHigherSide(planetGenerator.data[first],
            HexEdgeTraversal.GetDirection(grid.tileCenters[first], grid.tileCenters[second], grid.HorizontalPeriod));
        bool high = ij ? Upper(i, j) : Upper(i, k);
        float mid = (Mathf.Min(y, Mathf.Min(u, v)) + Mathf.Max(y, Mathf.Max(u, v))) * 0.5f;
        float own = !ij ? (y + u) * 0.5f : !ik ? (y + v) * 0.5f : y;
        float halfDrop = _activeStyle.cliffMinimumVisualDrop * 0.5f;
        height = high ? Mathf.Max(own, mid + halfDrop) : Mathf.Min(own, mid - halfDrop);
        return true;
    }

    // Common profile along an edge, vanishing at both three-way junctions.
    internal Vector3 EdgeDrift(int tile, int edge, float t, float radial)
    {
        if (!_activeStyle || radial <= 0.44f || t <= 0f || t >= 1f) return Vector3.zero;
        int other = NeighborAtEdge(tile, edge);
        if (!TryGetTile(tile, out var a) || !TryGetTile(other, out var b) || other == tile) return Vector3.zero;
        bool cliff = HexEdgeTraversal.HasCliff(a,edge);
        if (!cliff && (IsStillWater(a) != IsStillWater(b) || a.isRiver || b.isRiver)) return Vector3.zero;
        float amp = cliff ? _activeStyle.cliffDrift : _activeStyle.edgeDrift;
        int seed = unchecked(Mathf.Min(tile,other)*73856093 ^ Mathf.Max(tile,other)*19349663 ^ planetGenerator.seed);
        float f = tile < other ? t : 1f - t;
        float wave = Mathf.Sin(Mathf.PI * f) * (0.65f * Mathf.Sin(6.283185f * f + HashAngle(seed)) +
            0.35f * Mathf.Cos(12.56637f * f + HashAngle(seed ^ 331)));
        return new Vector3(EdgeNormalX[edge],0,EdgeNormalZ[edge]) *
            ((tile < other ? 1f : -1f) * _hexRadius * amp * wave * SmoothStep(0.44f,0.93f,radial));
    }

    internal float MeshY(int index, float x, float z) =>
        SampleStyledSurfaceY(index,x,z,GetRenderedTerrainWorldY(index));

    float[] _surfaceAO;
    internal Vector4 ReliefData(int tile, float worldY)
    {
        if (!TryGetTile(tile, out var t)) return default;
        float altitude = 0;
        if (t.elevationTier == ElevationTier.Mountain)
        {
            float span = Mathf.Max(0.5f, _activeStyle.summitHigh + GetOceanWaterSurfaceY() - GetRenderedTerrainWorldY(tile));
            altitude = Mathf.Clamp01((worldY - GetRenderedTerrainWorldY(tile) + 0.45f) / (span + 0.45f));
        }
        float occlusion = 0;
        if (_surfaceAO != null && tile < _surfaceAO.Length) occlusion = _surfaceAO[tile];
        return new Vector4(0, occlusion * (1f - altitude), altitude, t.temperature);
    }
}
