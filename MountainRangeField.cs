using System;
using System.Collections.Generic;
using UnityEngine;

public enum MountainFormationRole
{
    None,
    PrimarySummit,
    SecondarySummit,
    TwinSummit,
    ConnectingRidge,
    BroadMassif,
    Shoulder,
    ExceptionalPeak
}

/// <summary>Shape controls copied from the active terrain style profile.</summary>
public struct MountainShapeSettings
{
    public float fractureStrength, ridgeWarp, ridgeContinuity, secondaryPeakStrength, summitOffset;
    public float faceSharpness, faceAsymmetry, spurStrength, erosionStrength, foothillBlend;
    public float sandstoneTerracing, tropicalShoulder, volcanicConicity, alpineRidgeStrength;
    /// <summary>Starting weights in MountainFormationRole order, from PrimarySummit to ExceptionalPeak.</summary>
    public float[] roleWeights;
}

/// <summary>
/// One continuous design per connected group of mountain tiles, including groups that cross the
/// horizontal wrap. Ridgelines, summits, saddles and spurs are line features in world space, and a point
/// is the highest feature above it. A feature never reaches past the neighbors of its own tile, so both
/// tiles of a shared edge evaluate exactly the same features there and the surface has no seams.
/// Presentation only: movement, occupancy and tile data are untouched.
/// </summary>
public sealed class MountainRangeField
{
    private const float Apothem = 0.8660254f;
    private static readonly float[] NormalX = { 1f, 0.5f, -0.5f, -1f, -0.5f, 0.5f };
    private static readonly float[] NormalZ = { 0f, Apothem, Apothem, 0f, -Apothem, -Apothem };

    // Positions and widths are in world units, relative to the center of the tile that stores the copy.
    private struct Feature
    {
        public float ax, az, bx, bz;
        public float heightA, heightB;
        public float width, power, skew;
        public float channelStart, channelStep, channelPhase;
        public bool plateau;
    }

    private readonly float radius, period, minZ;
    private readonly int seed;
    private readonly MountainShapeSettings settings;
    private readonly int[] neighbor;          // six per tile by edge; -1 when absent
    private readonly bool[] mountain;
    private readonly float[] summit;          // rendered summit height above the tile's base surface
    private readonly MountainFormationRole[] roles;
    private readonly int[] group;
    private readonly Biome[] biomes;
    private readonly Feature[][] features;
    private readonly Vector3[] centers;
    private readonly Func<int, int, int, float> lift;

    public int GroupCount { get; private set; }
    public bool Contains(int tile) => tile >= 0 && tile < mountain.Length && mountain[tile];
    public MountainFormationRole RoleOf(int tile) => Contains(tile) ? roles[tile] : MountainFormationRole.None;
    public int GroupOf(int tile) => Contains(tile) ? group[tile] : -1;
    public float SummitHeight(int tile) => Contains(tile) ? summit[tile] : 0f;

    public MountainRangeField(HexGrid grid, IDictionary<int, HexTileData> tiles, int planetSeed,
        MountainShapeSettings shape, Func<int, HexTileData, float> ordinaryRelief, Func<int, int, int, float> saddleLift = null)
    {
        radius = grid.GetLookupData().s;
        period = grid.HorizontalPeriod;
        minZ = grid.GetLookupData().minZCorner;
        seed = planetSeed ^ 0x4D544E;
        settings = shape;
        lift = saddleLift;
        centers = grid.tileCenters;
        int count = grid.TileCount;
        mountain = new bool[count];
        summit = new float[count];
        roles = new MountainFormationRole[count];
        group = new int[count];
        biomes = new Biome[count];
        features = new Feature[count][];
        neighbor = new int[count * 6];
        for (int i = 0; i < neighbor.Length; i++) neighbor[i] = -1;

        for (int i = 0; i < count; i++)
        {
            group[i] = -1;
            if (!tiles.TryGetValue(i, out var tile) || tile == null) continue;
            mountain[i] = tile.isLand && tile.elevationTier == ElevationTier.Mountain && !tile.IsWaterTile;
            biomes[i] = tile.biome;
        }
        for (int i = 0; i < count; i++)
        {
            if (!mountain[i]) continue;
            foreach (int n in grid.neighbors[i])
                neighbor[i * 6 + HexEdgeTraversal.GetDirection(centers[i], centers[n], period)] = n;
        }

        var members = new List<int>();
        var queue = new Queue<int>();
        var own = new List<Feature>[count];
        for (int i = 0; i < count; i++)
        {
            if (!mountain[i] || group[i] >= 0) continue;
            members.Clear();
            group[i] = GroupCount;
            queue.Enqueue(i);
            while (queue.Count > 0)
            {
                int current = queue.Dequeue();
                members.Add(current);
                for (int e = 0; e < 6; e++)
                {
                    int next = neighbor[current * 6 + e];
                    if (next < 0 || !mountain[next] || group[next] >= 0) continue;
                    group[next] = GroupCount;
                    queue.Enqueue(next);
                }
            }
            GroupCount++;
            DesignGroup(members, tiles, ordinaryRelief, own);
        }
        ShareWithNeighbors(own);
    }

    // ---- range design --------------------------------------------------------------------

    private float Hash(int a, int b, int c) => ForestDistribution.UnitValue(seed ^ a, b, c);

    private float PairHash(int a, int b, int key) => ForestDistribution.UnitValue(seed ^ key, Mathf.Min(a, b), Mathf.Max(a, b));

    private static float Prominence(HexTileData tile) =>
        Mathf.Clamp01(tile.mountainRangeId >= 0 ? tile.mountainRangeProfile01 : tile.visualRelief01);

    private void DesignGroup(List<int> members, IDictionary<int, HexTileData> tiles, Func<int, HexTileData, float> ordinaryRelief,
        List<Feature>[] own)
    {
        members.Sort();
        // The regional peak belongs to the most prominent tile of a sizable range.
        int highest = members[0];
        foreach (int i in members)
            if (Prominence(tiles[i]) + 0.05f * Degree(i) > Prominence(tiles[highest]) + 0.05f * Degree(highest)) highest = i;

        foreach (int i in members)
        {
            roles[i] = ChooseRole(i, tiles[i], members.Count, i == highest);
            summit[i] = ordinaryRelief(i, tiles[i]) * RoleHeight(roles[i]);
        }

        var links = ChooseLinks(members, tiles);
        var linked = new Dictionary<int, List<int>>();
        foreach (int i in members) linked[i] = new List<int>();
        foreach (var link in links)
        {
            linked[link.a].Add(link.b);
            linked[link.b].Add(link.a);
        }
        foreach (int i in members) own[i] = BuildFeatures(i, tiles[i], linked[i]);
    }

    private int Degree(int tile)
    {
        int degree = 0;
        for (int e = 0; e < 6; e++)
        {
            int n = neighbor[tile * 6 + e];
            if (n >= 0 && mountain[n]) degree++;
        }
        return degree;
    }

    private MountainFormationRole ChooseRole(int tile, HexTileData data, int groupSize, bool highest)
    {
        int degree = Degree(tile);
        float prominence = Prominence(data);
        var weights = new float[8];
        for (int r = 1; r < 8; r++)
            weights[r] = settings.roleWeights != null && settings.roleWeights.Length >= r ? Mathf.Max(0f, settings.roleWeights[r - 1]) : 1f;
        float Adjust(MountainFormationRole role, float factor) => weights[(int)role] *= factor;

        if (groupSize == 1)
        {
            // A lone mountain is always a complete peak.
            Adjust(MountainFormationRole.ConnectingRidge, 0f);
            Adjust(MountainFormationRole.Shoulder, 0f);
            Adjust(MountainFormationRole.ExceptionalPeak, 0.4f);
        }
        else if (groupSize == 2)
        {
            Adjust(MountainFormationRole.ConnectingRidge, 0f);
            Adjust(MountainFormationRole.ExceptionalPeak, 0f);
            if (highest) Adjust(MountainFormationRole.Shoulder, 0f);
            else Adjust(MountainFormationRole.PrimarySummit, 0.3f);
        }
        else
        {
            if (!highest) Adjust(MountainFormationRole.ExceptionalPeak, prominence > 0.85f ? 0.5f : 0f);
            else
            {
                Adjust(MountainFormationRole.ExceptionalPeak, 7f);
                Adjust(MountainFormationRole.ConnectingRidge, 0f);
                Adjust(MountainFormationRole.Shoulder, 0f);
            }
            if (degree <= 1)
            {
                Adjust(MountainFormationRole.Shoulder, 2.2f);
                Adjust(MountainFormationRole.ConnectingRidge, 0.25f);
            }
            else if (degree == 2) Adjust(MountainFormationRole.ConnectingRidge, 1.35f);
            else if (degree >= 5)
            {
                Adjust(MountainFormationRole.PrimarySummit, 1.35f);
                Adjust(MountainFormationRole.BroadMassif, 1.5f);
                Adjust(MountainFormationRole.Shoulder, 0.5f);
            }
        }
        float high = Mathf.Lerp(0.6f, 1.4f, prominence), low = 2f - high;
        Adjust(MountainFormationRole.PrimarySummit, high);
        Adjust(MountainFormationRole.TwinSummit, high);
        Adjust(MountainFormationRole.Shoulder, low);
        Adjust(MountainFormationRole.ConnectingRidge, low);

        float total = 0f;
        foreach (float weight in weights) total += weight;
        float pick = Hash(0x526F6C65, tile, 3) * total;
        for (int r = 1; r < 8; r++)
        {
            pick -= weights[r];
            if (pick < 0f && weights[r] > 0f) return (MountainFormationRole)r;
        }
        return MountainFormationRole.SecondarySummit;
    }

    private static float RoleHeight(MountainFormationRole role)
    {
        switch (role)
        {
            case MountainFormationRole.ExceptionalPeak: return 1.18f;
            case MountainFormationRole.PrimarySummit: return 1f;
            case MountainFormationRole.TwinSummit: return 0.94f;
            case MountainFormationRole.SecondarySummit: return 0.86f;
            case MountainFormationRole.BroadMassif: return 0.8f;
            case MountainFormationRole.ConnectingRidge: return 0.74f;
            default: return 0.64f;
        }
    }

    // A maximum spanning tree gives each range one main ridgeline with branches; a few extra links
    // close loops in large clusters.
    private List<(int a, int b)> ChooseLinks(List<int> members, IDictionary<int, HexTileData> tiles)
    {
        var candidates = new List<(float score, int a, int b)>();
        foreach (int i in members)
            for (int e = 0; e < 6; e++)
            {
                int n = neighbor[i * 6 + e];
                if (n <= i || !mountain[n]) continue;
                float along = Mathf.Abs(tiles[i].mountainRidgeDirectionXZ.x * NormalX[e] + tiles[i].mountainRidgeDirectionXZ.y * NormalZ[e]) +
                    Mathf.Abs(tiles[n].mountainRidgeDirectionXZ.x * NormalX[e] + tiles[n].mountainRidgeDirectionXZ.y * NormalZ[e]);
                candidates.Add((summit[i] + summit[n] + along * 0.6f + PairHash(i, n, 0x4C696E6B) * 0.7f, i, n));
            }
        candidates.Sort((x, y) => x.score != y.score ? y.score.CompareTo(x.score) : x.a != y.a ? x.a.CompareTo(y.a) : x.b.CompareTo(y.b));

        var root = new Dictionary<int, int>();
        var used = new Dictionary<int, int>();
        foreach (int i in members) { root[i] = i; used[i] = 0; }
        int Find(int i)
        {
            while (root[i] != i) i = root[i] = root[root[i]];
            return i;
        }
        var links = new List<(int a, int b)>();
        foreach (var candidate in candidates)
        {
            int a = Find(candidate.a), b = Find(candidate.b);
            bool extra = a == b;
            if (extra && (used[candidate.a] > 1 || used[candidate.b] > 1 || PairHash(candidate.a, candidate.b, 0x4C6F6F70) > 0.3f)) continue;
            root[a] = b;
            used[candidate.a]++;
            used[candidate.b]++;
            links.Add((candidate.a, candidate.b));
        }
        return links;
    }

    private int EdgeTo(int tile, int other)
    {
        for (int e = 0; e < 6; e++) if (neighbor[tile * 6 + e] == other) return e;
        return -1;
    }

    // Both tiles of a link compute the same saddle point on their shared edge.
    private void SaddlePoint(int tile, int other, int edge, out Vector2 point, out float height)
    {
        float slide = (PairHash(tile, other, 0x536C6964) - 0.5f) * 0.5f * radius * (tile < other ? 1f : -1f);
        point = new Vector2(NormalX[edge] * Apothem * radius - NormalZ[edge] * slide, NormalZ[edge] * Apothem * radius + NormalX[edge] * slide);
        float depth = Mathf.Lerp(0.56f, 0.82f, PairHash(tile, other, 0x53616464));
        height = Mathf.Min(summit[tile], summit[other]) * Mathf.Lerp(0.3f, depth, settings.ridgeContinuity) +
            (lift != null ? lift(tile, other, edge) : 0f);
    }

    private List<Feature> BuildFeatures(int tile, HexTileData data, List<int> links)
    {
        var list = new List<Feature>(12);
        var role = roles[tile];
        float height = summit[tile];
        float turn = Hash(0x5475726E, tile, 1) * Mathf.PI * 2f;
        float offset = Mathf.Lerp(0.4f, 1.9f, Hash(0x4F666673, tile, 2)) * settings.summitOffset * radius;
        var peak = new Vector2(Mathf.Cos(turn), Mathf.Sin(turn)) * offset;
        if (role == MountainFormationRole.Shoulder)
        {
            // Lean on the tallest neighbor, so the shoulder reads as part of that mountain.
            int tallest = -1;
            for (int e = 0; e < 6; e++)
            {
                int n = neighbor[tile * 6 + e];
                if (n >= 0 && mountain[n] && (tallest < 0 || summit[n] > summit[neighbor[tile * 6 + tallest]])) tallest = e;
            }
            if (tallest >= 0) peak = peak * 0.5f + new Vector2(NormalX[tallest], NormalZ[tallest]) * (0.26f * radius);
        }
        for (int e = 0; e < 6; e++)
        {
            int n = neighbor[tile * 6 + e];
            if (n < 0 || !mountain[n]) peak -= new Vector2(NormalX[e], NormalZ[e]) * (0.045f * radius);
        }
        float limit = 0.34f * radius;
        if (peak.magnitude > limit) peak = peak.normalized * limit;

        bool volcanic = data.biome == Biome.Volcanic;
        bool tropical = data.biome == Biome.Tropical;
        bool sandstone = data.biome == Biome.Desert || data.biome == Biome.MartianDunes;
        bool alpine = data.temperature < 0.3f;
        float power = Mathf.Lerp(1f, 1.5f, settings.faceSharpness) * Mathf.Lerp(0.92f, 1.1f, Hash(0x506F7765, tile, 4));
        if (role == MountainFormationRole.ExceptionalPeak || role == MountainFormationRole.PrimarySummit && Hash(0x506F696E, tile, 5) < 0.35f) power *= 1.2f;
        if (alpine) power *= 1f + 0.25f * settings.alpineRidgeStrength;
        if (tropical) power *= 1f - 0.45f * settings.tropicalShoulder;
        float width = Mathf.Lerp(0.726f, 0.836f, Hash(0x57696474, tile, 6)) * radius;
        float skew = (Hash(0x536B6577, tile, 7) - 0.5f) * 0.6f * settings.faceAsymmetry;
        if (volcanic) skew *= 1f - settings.volcanicConicity;

        void Ridge(Vector2 a, float heightA, Vector2 b, float heightB, float ridgeWidth, float ridgePower, bool plateau, float channelStart, float channelStep, float phase)
        {
            list.Add(new Feature
            {
                ax = a.x, az = a.y, bx = b.x, bz = b.y, heightA = heightA, heightB = heightB,
                width = Mathf.Min(ridgeWidth, 0.858f * radius), power = ridgePower, skew = skew, plateau = plateau,
                channelStart = channelStart, channelStep = channelStep, channelPhase = phase
            });
        }

        // Summit block.
        Vector2 second = peak;
        float secondHeight = height;
        var axis = data.mountainRidgeDirectionXZ.sqrMagnitude > 0.001f ? data.mountainRidgeDirectionXZ.normalized : new Vector2(Mathf.Cos(turn * 1.7f), Mathf.Sin(turn * 1.7f));
        if (role == MountainFormationRole.TwinSummit)
        {
            Vector2 half = axis * (0.21f * radius);
            second = peak * 0.5f + half;
            peak = peak * 0.5f - half;
            secondHeight = height * Mathf.Lerp(0.86f, 0.98f, Hash(0x5477696E, tile, 8));
            Vector2 notch = (peak + second) * 0.5f + new Vector2(-axis.y, axis.x) * (0.05f * radius);
            float dip = Mathf.Min(height, secondHeight) * Mathf.Lerp(0.66f, 0.78f, Hash(0x4E6F7463, tile, 9));
            Ridge(peak, height, notch, dip, width * 0.86f, power, false, 0f, 1f, turn);
            Ridge(notch, dip, second, secondHeight, width * 0.86f, power, false, 0f, 1f, turn);
        }
        else if (role == MountainFormationRole.BroadMassif || sandstone && role != MountainFormationRole.ConnectingRidge && Hash(0x4D657361, tile, 10) < 0.5f)
        {
            Vector2 half = axis * (0.19f * radius);
            second = peak * 0.6f + half;
            peak = peak * 0.6f - half;
            secondHeight = height * Mathf.Lerp(0.88f, 1f, Hash(0x4D617373, tile, 11));
            Ridge(peak, height, second, secondHeight, width * 1.06f, power, true, 0f, 1f, turn);
        }
        else
        {
            // A single point still gets a short crest, so the summit reads as rock rather than a cone.
            second = peak + axis * (0.1f * radius);
            secondHeight = height * Mathf.Lerp(0.8f, 0.92f, Hash(0x43726573, tile, 12));
            Ridge(peak, height, second, secondHeight, width, power, false, 0f, 1f, turn);
            if (role != MountainFormationRole.ConnectingRidge && Hash(0x5375624B, tile, 13) < 0.55f)
            {
                float side = turn + Mathf.PI * Mathf.Lerp(0.6f, 1.4f, Hash(0x53696465, tile, 14));
                var knob = peak + new Vector2(Mathf.Cos(side), Mathf.Sin(side)) * (0.33f * radius);
                float knobHeight = height * Mathf.Lerp(0.5f, 0.68f, Hash(0x4B6E6F62, tile, 15)) * (0.85f + settings.secondaryPeakStrength);
                Ridge(knob, knobHeight, (peak + knob) * 0.5f, knobHeight * 0.94f, width * 0.62f, power, false, 0f, 1f, side);
            }
        }

        // Ridgelines to linked neighbors, bent once and dropping into a shared saddle.
        var taken = new List<float>();
        foreach (int other in links)
        {
            int edge = EdgeTo(tile, other);
            if (edge < 0) continue;
            SaddlePoint(tile, other, edge, out Vector2 saddle, out float saddleHeight);
            bool fromSecond = (second - saddle).sqrMagnitude < (peak - saddle).sqrMagnitude;
            Vector2 from = fromSecond ? second : peak;
            float fromHeight = fromSecond ? secondHeight : height;
            Vector2 run = saddle - from;
            Vector2 bend = from + run * 0.52f + new Vector2(-run.y, run.x) * ((Hash(0x42656E64, tile, other) - 0.5f) * 0.42f);
            float bendHeight = Mathf.Lerp(fromHeight, saddleHeight, Mathf.Lerp(0.5f, 0.78f, Hash(0x44726F70, tile, other)));
            float phase = PairHash(tile, other, 0x43686E6C) * Mathf.PI * 2f;
            float outer = (saddle - bend).magnitude;
            // Channel spacing is measured from the saddle, so both halves of a ridgeline meet in phase.
            float shared = (0.62f + 0.12f * PairHash(tile, other, 0x57696432)) * radius;
            Ridge(from, fromHeight, bend, bendHeight, Mathf.Lerp(width, shared, 0.5f), power, false, outer + (bend - from).magnitude, -1f, phase);
            Ridge(saddle, saddleHeight, bend, bendHeight, shared, power, false, 0f, 1f, phase);
            taken.Add(Mathf.Atan2(saddle.y, saddle.x));
        }

        // Rocky spurs run down the faces that carry no ridgeline and spread the base.
        int spurs = role == MountainFormationRole.ConnectingRidge ? 2 : role == MountainFormationRole.BroadMassif ? 4 : 3 + (Hash(0x53707572, tile, 16) < 0.5f ? 1 : 0);
        for (int s = 0; s < 6 && spurs > 0 && settings.spurStrength > 0f; s++)
        {
            float angle = turn + (s + 0.36f * (Hash(0x416E676C, tile, 20 + s) - 0.5f)) * Mathf.PI / 3f;
            bool free = true;
            foreach (float other in taken)
                if (Mathf.Abs(Mathf.DeltaAngle(angle * Mathf.Rad2Deg, other * Mathf.Rad2Deg)) < 38f) { free = false; break; }
            if (!free) continue;
            taken.Add(angle);
            spurs--;
            var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            bool fromSecond = Vector2.Dot(second - peak, direction) > 0f;
            Vector2 start = fromSecond ? second : peak;
            float startHeight = (fromSecond ? secondHeight : height) * 0.86f;
            float length = Mathf.Lerp(0.5f, 0.78f, Hash(0x4C656E67, tile, 30 + s)) * radius;
            Vector2 end = start + direction * length;
            float reach = 0.92f * radius;
            if (end.magnitude > reach) end = end.normalized * reach;
            Ridge(start, startHeight, end, startHeight * Mathf.Lerp(0.12f, 0.3f, Hash(0x466F6F74, tile, 40 + s)),
                Mathf.Lerp(0.3f, 0.42f, Hash(0x53705769, tile, 50 + s)) * radius * settings.spurStrength, power * 0.95f, false, 0f, 1f, angle);
        }
        return list;
    }

    // Every tile keeps the features that can rise above its own hex, copied into its own space.
    private void ShareWithNeighbors(List<Feature>[] own)
    {
        var nearby = new List<Feature>(48);
        float slack = radius * (1.02f + settings.ridgeWarp);
        for (int i = 0; i < mountain.Length; i++)
        {
            if (!mountain[i]) continue;
            nearby.Clear();
            nearby.AddRange(own[i]);
            for (int e = 0; e < 6; e++)
            {
                int n = neighbor[i * 6 + e];
                if (n < 0 || !mountain[n]) continue;
                float dx = NormalX[e] * radius * 2f * Apothem, dz = NormalZ[e] * radius * 2f * Apothem;
                foreach (var feature in own[n])
                {
                    var copy = feature;
                    copy.ax += dx; copy.bx += dx; copy.az += dz; copy.bz += dz;
                    if (SegmentDistance(copy, 0f, 0f, out _, out _) < slack + copy.width * (1f + Mathf.Abs(copy.skew))) nearby.Add(copy);
                }
            }
            features[i] = nearby.ToArray();
        }
    }

    // ---- sampling ------------------------------------------------------------------------

    private static float SegmentDistance(in Feature f, float x, float z, out float t, out float side)
    {
        float dx = f.bx - f.ax, dz = f.bz - f.az;
        float px = x - f.ax, pz = z - f.az;
        float lengthSquared = dx * dx + dz * dz;
        t = lengthSquared > 1e-8f ? Mathf.Clamp01((px * dx + pz * dz) / lengthSquared) : 0f;
        float qx = px - dx * t, qz = pz - dz * t;
        float distance = Mathf.Sqrt(qx * qx + qz * qz);
        // Fades through zero around the ends, so both faces meet without a step.
        side = distance > 1e-5f && lengthSquared > 1e-8f ? (dx * qz - dz * qx) / (Mathf.Sqrt(lengthSquared) * distance) : 0f;
        return distance;
    }

    /// <summary>Height added to the tile's base surface at an offset from its center.</summary>
    public float Sample(int tile, float localX, float localZ)
    {
        if (!Contains(tile)) return 0f;
        float outline = Outline(tile, localX, localZ, out float worldX, out float worldZ);
        if (outline <= 0f) return 0f;

        float warp = settings.ridgeWarp * radius * 0.55f;
        float x = localX + warp * Noise(worldX, worldZ, 0.62f, 11);
        float z = localZ + warp * Noise(worldX, worldZ, 0.62f, 29);
        float best = 0.1f * radius;
        var list = features[tile];
        float channelFrequency = 1f / (0.2f * radius);
        for (int i = 0; i < list.Length; i++)
        {
            ref readonly Feature f = ref list[i];
            if (f.heightA <= best && f.heightB <= best) continue;
            float distance = SegmentDistance(f, x, z, out float t, out float side);
            float height = f.heightA + (f.heightB - f.heightA) * t;
            if (height <= best) continue;
            float width = f.width * (1f + f.skew * side);
            float u = distance / width;
            if (u >= 1f) continue;
            float face = f.plateau ? 1f - Mathf.Pow(u, 1.9f) : Mathf.Pow(1f - u, f.power);
            float value = height * face;
            if (value <= best) continue;
            if (settings.erosionStrength > 0f)
            {
                // Gullies start below the crest, deepen across the face and fan out at the foot.
                float dx = f.bx - f.ax, dz = f.bz - f.az;
                float along = f.channelStart + f.channelStep * t * Mathf.Sqrt(dx * dx + dz * dz);
                float wave = along * channelFrequency + f.channelPhase + 0.6f * u;
                float gully = Mathf.Abs(2f * (wave - Mathf.Floor(wave)) - 1f);
                value -= height * settings.erosionStrength * gully * 4f * u * (1f - u);
            }
            if (value > best) best = value;
        }

        // Broken rock grows with height, so foothills stay soft.
        float coarse = 1f - Mathf.Abs(Noise(worldX, worldZ, 0.34f, 47)) * 2f;
        float fine = 1f - Mathf.Abs(Noise(worldX, worldZ, 0.15f, 71)) * 2f;
        best *= 1f + settings.fractureStrength * (0.9f * coarse + 0.5f * fine - 0.55f);

        if (settings.sandstoneTerracing > 0f && (biomes[tile] == Biome.Desert || biomes[tile] == Biome.MartianDunes))
        {
            // Strata only inside the tile: neighbors of another biome share the untouched edge.
            float interior = 1f - Step(0.55f, 0.95f, Radial(localX, localZ));
            float band = best / (0.11f * radius), floor = Mathf.Floor(band);
            float shelf = (floor + Step(0.45f, 0.95f, band - floor)) * 0.11f * radius;
            best = Mathf.Lerp(best, shelf, settings.sandstoneTerracing * interior);
        }
        return Mathf.Max(0f, best) * outline;
    }

    private static float Radial(float x, float z)
    {
        float edge = 0f;
        for (int e = 0; e < 3; e++) edge = Mathf.Max(edge, Mathf.Abs(x * NormalX[e] + z * NormalZ[e]));
        return edge;
    }

    // 0 on every edge toward non-mountain ground, 1 inside the range. Two tiles that share an edge are
    // mirror images across it, so both read the same distance to a third tile's border.
    private float Outline(int tile, float localX, float localZ, out float worldX, out float worldZ)
    {
        worldX = centers[tile].x + localX;
        worldZ = centers[tile].z + localZ;
        float outline = 1f;
        float ragged = float.NaN;
        float blend = Mathf.Max(0.05f, settings.foothillBlend) * radius;
        for (int e = 0; e < 6; e++)
        {
            int n = neighbor[tile * 6 + e];
            if (n >= 0 && mountain[n]) continue;
            float distance = Apothem * radius - (localX * NormalX[e] + localZ * NormalZ[e]);
            if (distance >= blend * 1.54f) continue;
            if (distance <= 0f) return 0f;
            if (float.IsNaN(ragged)) ragged = Mathf.Clamp(1f + 0.35f * Noise(worldX, worldZ, 0.4f, 83), 0.65f, 1.35f);
            outline *= Step(0f, 1f, distance * ragged / blend);
        }
        return outline;
    }

    private static float Step(float from, float to, float value)
    {
        float t = Mathf.Clamp01((value - from) / (to - from));
        return t * t * (3f - 2f * t);
    }

    // Gradient noise in about [-1, 1] whose cells repeat exactly once per map width.
    private float Noise(float x, float z, float cellRadii, int key)
    {
        float size = cellRadii * radius;
        int columns = Mathf.Max(1, Mathf.RoundToInt(period / size));
        float u = x / period;
        u = (u - Mathf.Floor(u)) * columns;
        float v = (z - minZ) / size;
        int x0 = (int)u, z0 = Mathf.FloorToInt(v);
        float fx = u - x0, fz = v - z0;
        x0 %= columns;
        int x1 = (x0 + 1) % columns;
        float sx = fx * fx * fx * (fx * (fx * 6f - 15f) + 10f), sz = fz * fz * fz * (fz * (fz * 6f - 15f) + 10f);
        float low = Mathf.LerpUnclamped(Gradient(x0, z0, key, fx, fz), Gradient(x1, z0, key, fx - 1f, fz), sx);
        float high = Mathf.LerpUnclamped(Gradient(x0, z0 + 1, key, fx, fz - 1f), Gradient(x1, z0 + 1, key, fx - 1f, fz - 1f), sx);
        return Mathf.LerpUnclamped(low, high, sz) * 1.5f;
    }

    private float Gradient(int x, int z, int key, float dx, float dz)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + z * 668265263 + (key ^ seed) * 1274126177);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            switch (h & 7)
            {
                case 0: return dx + dz * 0.4142f;
                case 1: return dx * 0.4142f + dz;
                case 2: return -dx * 0.4142f + dz;
                case 3: return -dx + dz * 0.4142f;
                case 4: return -dx - dz * 0.4142f;
                case 5: return -dx * 0.4142f - dz;
                case 6: return dx * 0.4142f - dz;
                default: return dx - dz * 0.4142f;
            }
        }
    }
}
