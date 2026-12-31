using System.Collections.Generic;
using UnityEngine;

public partial class HexMapChunkManager
{
    // Used before chunk construction and again when a planet becomes visible.
    internal float[] BuildCampaignHeights(PlanetGenerator planet, HexGrid map) =>
        BuildCampaignHeights(planet,map,0f,out _,out _,out _,out _);

    /// <summary>Broad shape of the land before any river exists. Rivers are routed over it.</summary>
    internal float[] BuildDrainageRelief(PlanetGenerator planet, HexGrid map) => BuildRegionalHeights(planet, map);

    float[] BuildCampaignHeights(PlanetGenerator planet, HexGrid map,float sea,
        out float[] water, out int[] coast, out int[] river, out int[] lake)
    {
        var profile = campaignTerrainStyle;
        float radius = map.GetLookupData().s;
        int seed = unchecked(planet.Seed * 486187739 + surfaceUndulationSeed);
        int count = map.TileCount;
        var centers = BuildRegionalHeights(planet,map);
        bool HasSeaCliff(int i,HexTileData tile)
        {
            if (tile.cliffHigherSideMask == 0) return false;
            foreach (int n in map.neighbors[i])
                if (planet.data.TryGetValue(n,out var adjacent) && IsStillWater(adjacent) &&
                    HexEdgeTraversal.IsHigherSide(tile,HexEdgeTraversal.GetDirection(map.tileCenters[i],map.tileCenters[n],map.HorizontalPeriod)))
                    return true;
            return false;
        }

        water = new float[count];
        coast = new int[count];
        river = new int[count];
        lake = new int[count];
        var coastSource = new int[count];
        var riverSource = new int[count];
        var lakeSource = new int[count];

        for (int i = 0; i < count; i++)
        {
            water[i] = sea;
            if (!planet.data.TryGetValue(i, out var tile)) continue;
            if (tile.isLake || tile.isRiver)
            {
                float generatedWater = planet.NormalizeGeneratedLandElevation(tile.waterElevation);
                float level = generatedWater * profile.inlandWaterElevationRange;
                if (tile.isRiver) level *= Mathf.Clamp01(tile.renderedRiverSurface01);
                water[i] = sea + level;
            }
        }
        var upstreamHead = new int[count];
        var upstreamNext = new int[count];
        var waterQueue = new Queue<int>();
        for (int i = 0; i < count; i++) upstreamHead[i] = upstreamNext[i] = -1;
        for (int i = 0; i < count; i++)
        {
            if (!planet.data.TryGetValue(i, out var tile) || !tile.isRiver) continue;
            int downstream = tile.riverDownstreamTile;
            if (downstream < 0 || downstream >= count || !map.neighbors[i].Contains(downstream))
            {
                waterQueue.Enqueue(i);
                continue;
            }
            upstreamNext[i] = upstreamHead[downstream];
            upstreamHead[downstream] = i;
        }
        for (int i = 0; i < count; i++)
            if (upstreamHead[i] >= 0 && (!planet.data.TryGetValue(i, out var tile) || !tile.isRiver))
                waterQueue.Enqueue(i);
        while (waterQueue.Count > 0)
        {
            int downstream = waterQueue.Dequeue();
            for (int upstream = upstreamHead[downstream]; upstream >= 0; upstream = upstreamNext[upstream])
            {
                water[upstream] = Mathf.Max(water[upstream], water[downstream]);
                waterQueue.Enqueue(upstream);
            }
        }

        DistanceToWater(coast, coastSource, tile => tile.waterType == TileWaterType.Ocean || (!tile.isLand && !tile.isLake));
        DistanceToWater(river, riverSource, tile => tile.isRiver);
        DistanceToWater(lake, lakeSource, tile => tile.isLake && !tile.isRiver);

        for (int i = 0; i < count; i++)
        {
            if (!planet.data.TryGetValue(i, out var tile) || !tile.isLand) continue;
            Vector3 center = map.tileCenters[i];
            float hexWavelengthToScale = radius * 1.7320508f / (2f * Mathf.PI);
            float local = (PeriodicRollingNoise(center.x, center.z, hexWavelengthToScale * profile.localScaleHexes, seed ^ 0x6d2b79f5,map.HorizontalPeriod) + 1f) * 0.5f;
            float height = sea + centers[i];
            float coastFactor = DistanceFalloff(coast[i], profile.coastalReliefFalloff);
            if (coast[i] <= 1 && (tile.isHill || local > 0.7f))
                coastFactor = Mathf.Lerp(coastFactor, 1f, profile.rockyCoastStrength * Mathf.Lerp(0.6f,1f,local));
            // Hills and mountains keep most of their own height beside water, so they still stand out there.
            float keep = tile.elevationTier == ElevationTier.Mountain ? 0.9f : tile.isHill ? 0.65f : 0f;
            coastFactor = Mathf.Max(coastFactor, keep);
            height = Mathf.Lerp(sea + profile.regionalLowlandHeight, height, HasSeaCliff(i,tile) ? 1f : coastFactor);
            if (lakeSource[i] >= 0)
            {
                float bank = water[lakeSource[i]] + profile.lakeBankHeight;
                height = Mathf.Lerp(bank, Mathf.Max(height, bank), Mathf.Max(keep, DistanceFalloff(lake[i], profile.lakeReliefFalloff)));
            }
            if (riverSource[i] >= 0)
            {
                float bank = water[riverSource[i]] + profile.riverBankHeight;
                height = Mathf.Lerp(bank, Mathf.Max(height, bank), Mathf.Max(keep, DistanceFalloff(river[i], profile.riverReliefFalloff)));
            }
            centers[i] = tile.isRiver ? water[i] + profile.riverBankHeight : Mathf.Max(sea + 0.05f, height);
        }


        return centers;

        void DistanceToWater(int[] distances, int[] sources, System.Func<HexTileData,bool> isSource)
        {
            var queue = new Queue<int>();
            for (int i = 0; i < distances.Length; i++)
            {
                distances[i] = int.MaxValue;
                sources[i] = -1;
                if (!planet.data.TryGetValue(i, out var tile) || !isSource(tile)) continue;
                distances[i] = 0;
                sources[i] = i;
                queue.Enqueue(i);
            }
            while (queue.Count > 0)
            {
                int current = queue.Dequeue();
                if (distances[current] >= 5) continue;
                foreach (int neighbor in map.neighbors[current])
                {
                    if (neighbor < 0 || neighbor >= distances.Length || distances[neighbor] <= distances[current] + 1) continue;
                    distances[neighbor] = distances[current] + 1;
                    sources[neighbor] = sources[current];
                    queue.Enqueue(neighbor);
                }
            }
        }
    }

    float[] BuildRegionalHeights(PlanetGenerator planet, HexGrid map)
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
            float apron = distance[i] == 0 ? 0.84f : distance[i] == 1 ? 0.36f : distance[i] == 2 ? 0.19f : distance[i] == 3 ? 0.06f : 0f;
            float raised = Mathf.Max(y, p.foothillHeight + 0.22f * regional);
            heights[i] = Mathf.Lerp(y, raised, apron);
            // The rise from the first foothill ring to the mountain base grows with the summits above it.
            if (distance[i] == 0) heights[i] += (raised - y) * (0.84f - 0.36f) * Mathf.Max(0f, p.mountainProminence - 1f);
        }
        return heights;
    }

    internal CampaignTerrainStyleProfile ActiveTerrainStyle => _activeStyle;
    internal int TileAcross(int tile, int edge) => NeighborAtEdge(tile, edge);
    internal bool IsCliffTop(int tile, int edge) => TryGetTile(tile, out var t) && HexEdgeTraversal.HasCliff(t, edge) && HexEdgeTraversal.IsHigherSide(t, edge);
    internal bool IsCliff(int tile, int edge) => TryGetTile(tile, out var t) && HexEdgeTraversal.HasCliff(t, edge);

    ShorelineMap _shoreline;
    MountainRangeField _mountainField;

    /// <summary>Null until the grid and tile data exist. Rebuilt whenever geography is invalidated.</summary>
    internal ShorelineMap Shoreline
    {
        get
        {
            if (_shoreline == null && _activeStyle && grid != null && grid.IsBuilt && planetGenerator != null && planetGenerator.data != null)
                _shoreline = new ShorelineMap(grid, planetGenerator.data, _activeStyle);
            return _shoreline;
        }
    }

    /// <summary>Shared mountain range design of this planet, built once and sampled by every mountain tile.</summary>
    internal MountainRangeField MountainField
    {
        get
        {
            if (_mountainField != null || !_activeStyle || grid == null || !grid.IsBuilt || planetGenerator == null || planetGenerator.data == null)
                return _mountainField;
            // Where a ridgeline leaves a range's plateau, its saddle makes up for the lower ground there.
            float SaddleLift(int tile, int other, int edge) => 0.6f * Mathf.Max(0f,
                (GetRenderedTerrainWorldY(tile) + GetRenderedTerrainWorldY(other) -
                 GetSharedCornerWorldY(tile, edge) - GetSharedCornerWorldY(tile, (edge + 1) % 6)) * 0.5f);
            return _mountainField = new MountainRangeField(grid, planetGenerator.data, planetGenerator.seed,
                _activeStyle.MountainShape(), LocalSummitRelief, SaddleLift);
        }
    }

    int NeighborAtEdge(int tile, int edge) => Shoreline != null ? _shoreline.Neighbor(tile, edge) : grid.GetTileAtPosition(grid.tileCenters[tile] +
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
            // All three tiles resolve the corner from the same shoreline sample.
            float period = grid.HorizontalPeriod;
            Vector3 Toward(int n)
            {
                Vector3 delta = grid.tileCenters[n] - grid.tileCenters[i];
                delta.x -= period * Mathf.Round(delta.x / period);
                return delta;
            }
            Vector3 corner = (Toward(j) + Toward(k)) / 3f;
            if (Shoreline != null && Shoreline.TrySample(i, corner.x, corner.z, out var shore))
                height = ShoreHeight(i, shore) + Style.bevelDrop;
            else
            {
                int water = Mathf.Min(IsStillWater(a) ? i : int.MaxValue,
                    Mathf.Min(IsStillWater(b) ? j : int.MaxValue, IsStillWater(c) ? k : int.MaxValue));
                height = GetTileWaterSurfaceY(water, planetGenerator.data[water]) + Style.bevelDrop;
            }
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

    /// <summary>Ground height where the shoreline field shapes the terrain, blended between water levels.</summary>
    float ShoreHeight(int tile, in ShorelineMap.Sample shore)
    {
        float level = 0f, weight = 0f;
        void Add(int index, float share)
        {
            if (share <= 0f || !_shoreline.IsStill(index)) return;
            level += share * GetTileWaterSurfaceY(index, planetGenerator.data[index]);
            weight += share;
        }
        Add(tile, shore.own);
        Add(shore.firstTile, shore.first);
        Add(shore.secondTile, shore.second);
        return (weight > 0f ? level / weight : GetOceanWaterSurfaceY()) + shore.distance * ShorelineMap.Slope;
    }

    // Corners between two or more blocked edges keep a separate ledge per tile, so no shore runs through them.
    bool ShoreReachesCorner(int tile, HexTileData data, int corner)
    {
        int before = (corner + 5) % 6;
        int cliffs = (HexEdgeTraversal.HasCliff(data, before) ? 1 : 0) + (HexEdgeTraversal.HasCliff(data, corner) ? 1 : 0);
        int first = NeighborAtEdge(tile, before), second = NeighborAtEdge(tile, corner);
        if (cliffs < 2 && first >= 0 && second >= 0 && TryGetTile(first, out var other) && other.cliffEdgeMask != 0 &&
            HexEdgeTraversal.HasCliffBetween(grid, planetGenerator.data, first, second)) cliffs++;
        return cliffs < 2;
    }

    /// <summary>
    /// Bends the ground through the waterline. The influence depends only on the shared shoreline field,
    /// on the edge parameter and on corner cliffs, which both tiles of an edge agree on.
    /// </summary>
    float ApplyShoreline(int tile, HexTileData data, int edge, float edgeT, float localX, float localZ, float landY)
    {
        if (Shoreline == null || !_shoreline.TrySample(tile, localX, localZ, out var shore)) return landY;
        float influence = shore.Influence;
        if (influence <= 0f) return landY;
        float start = ShoreReachesCorner(tile, data, edge) ? 1f : 0f, end = ShoreReachesCorner(tile, data, (edge + 1) % 6) ? 1f : 0f;
        if (HexEdgeTraversal.HasCliff(data, edge))
        {
            float ramp = Mathf.Max(0.01f, _activeStyle.cliffEndRampFraction);
            influence *= Mathf.Max(start * (1f - SmoothStep(0f, ramp, edgeT)), end * (1f - SmoothStep(0f, ramp, 1f - edgeT)));
        }
        else influence *= Mathf.Lerp(start, end, SmoothStep(0f, 1f, edgeT));
        return influence > 0f ? Mathf.Lerp(landY, ShoreHeight(tile, shore), influence) : landY;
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

    /// <summary>
    /// How the outcrops of a cliff meet a corner: their relative height there and the direction they lean back in.
    /// Zero where the line ends. Neighboring stretches, also those of other tiles, resolve the same values.
    /// </summary>
    internal float OutcropAtCorner(int tile, int edge, bool end, out Vector3 inward)
    {
        inward = new Vector3(-EdgeNormalX[edge], 0f, -EdgeNormalZ[edge]);
        int side = (edge + (end ? 1 : 5)) % 6;
        int lower = NeighborAtEdge(tile, edge), beside = NeighborAtEdge(tile, side);
        if (!TryGetTile(tile, out var own) || !TryGetTile(beside, out var third) || lower < 0 || beside == tile || lower == tile) return 0f;
        float angle = Mathf.Deg2Rad * (60f * (end ? edge + 1 : edge) - 30f);
        var corner = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
        if (HexEdgeTraversal.HasCliff(own, side) && HexEdgeTraversal.IsHigherSide(own, side))
            inward = -corner;
        else
        {
            int toLower = HexEdgeTraversal.GetDirection(grid.tileCenters[beside], grid.tileCenters[lower], grid.HorizontalPeriod);
            if (!HexEdgeTraversal.HasCliff(third, toLower) || !HexEdgeTraversal.IsHigherSide(third, toLower)) return 0f;
            inward = (corner - new Vector3(EdgeNormalX[edge], 0f, EdgeNormalZ[edge]) * 1.7320508f).normalized;
        }
        int low = Mathf.Min(tile, Mathf.Min(lower, beside)), high = Mathf.Max(tile, Mathf.Max(lower, beside));
        return 0.2f + 0.65f * ForestDistribution.UnitValue(low, tile + lower + beside - low - high, high);
    }

    internal float MeshY(int index, float x, float z) =>
        SampleStyledSurfaceY(index,x,z,GetRenderedTerrainWorldY(index));

    float[] _surfaceAO;
    internal Vector4 ReliefData(int tile, float mapX, float mapZ)
    {
        if (!TryGetTile(tile, out var t)) return default;
        float altitude = 0;
        if (t.elevationTier == ElevationTier.Mountain && _activeStyle && MountainField != null && MountainField.Contains(tile))
        {
            // Measured on one scale for the whole range, so rock and snow lines cross tile borders.
            Vector3 center = grid.tileCenters[tile];
            float rise = _mountainField.Sample(tile, WrapLocalX(mapX - center.x), mapZ - center.z);
            altitude = Mathf.Clamp01(rise / _activeStyle.MaximumSummitRelief);
        }
        float occlusion = 0;
        if (_surfaceAO != null && tile < _surfaceAO.Length) occlusion = _surfaceAO[tile];
        return new Vector4(0, occlusion * (1f - altitude), altitude, t.temperature);
    }
}
