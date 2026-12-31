using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The shoreline of every sea and lake as one signed field in hex radii: positive over land, negative
/// over water. A point blends the three tiles around its nearest hex corner, so coasts round their
/// corners, three-way corners are resolved together, and every tile and chunk that shares a point reads
/// the same value. Terrain, bevels, corner heights, lake surfaces, beach texture and foam all use it.
/// </summary>
public sealed class ShorelineMap
{
    /// <summary>Height gained per hex radius across the waterline, in world units.</summary>
    public const float Slope = 1.5f;
    /// <summary>The field flattens out here; callers fade back to ordinary terrain before it.</summary>
    public const float Reach = 0.433f;
    private const float FadeStart = 0.09f, FadeEnd = 0.38f;
    // Land bridges one tile wide keep nearly the full width of a hex where two tiles meet, and tiles the sea almost
    // surrounds keep more of their corners. Otherwise a strip of land would turn into a string of round islands.
    private const float BridgeWidth = 2.5f, HeadlandCorners = 0.5f;

    private static readonly float[] NormalX = { 1f, 0.5f, -0.5f, -1f, -0.5f, 0.5f };
    private static readonly float[] NormalZ = { 0f, 0.8660254f, 0.8660254f, 0f, -0.8660254f, -0.8660254f };

    public struct Sample
    {
        /// <summary>Signed distance including the irregular drift of the coast.</summary>
        public float distance;
        /// <summary>The same distance without drift; decides how strongly the shore shapes the ground.</summary>
        public float smooth;
        /// <summary>Weights of the sampled tile and of its neighbors across the two edges at the nearest corner.</summary>
        public float own, first, second;
        public int firstTile, secondTile, corner;
        /// <summary>Land tile that contributes most, or -1.</summary>
        public int bank;

        public float Influence
        {
            get
            {
                float t = Mathf.Clamp01((Mathf.Abs(smooth) - FadeStart) / (FadeEnd - FadeStart));
                return 1f - t * t * (3f - 2f * t);
            }
        }
    }

    private readonly HexGrid grid;
    private readonly CampaignTerrainStyleProfile profile;
    private readonly float spacing;
    private readonly int[] neighbors;
    private readonly bool[] still, rocky, boundary, exposed;
    private readonly bool[] bridge; // by tile and edge: land on both sides, water at both ends

    public ShorelineMap(HexGrid grid, IReadOnlyDictionary<int, HexTileData> tiles, CampaignTerrainStyleProfile profile)
    {
        this.grid = grid;
        this.profile = profile;
        spacing = grid.GetLookupData().s * 1.7320508f;
        int count = grid.TileCount;
        neighbors = new int[count * 6];
        still = new bool[count];
        rocky = new bool[count];
        boundary = new bool[count];
        exposed = new bool[count];
        bridge = new bool[count * 6];
        for (int i = 0; i < neighbors.Length; i++) neighbors[i] = -1;
        for (int i = 0; i < count; i++)
        {
            foreach (int n in grid.neighbors[i])
                neighbors[i * 6 + HexEdgeTraversal.GetDirection(grid.tileCenters[i], grid.tileCenters[n], grid.HorizontalPeriod)] = n;
            if (!tiles.TryGetValue(i, out var tile) || tile == null) continue;
            still[i] = tile.waterType == TileWaterType.Ocean || tile.waterType == TileWaterType.Lake;
            rocky[i] = tile.isHill || tile.isMountain;
        }
        for (int i = 0; i < count; i++)
            foreach (int n in grid.neighbors[i]) boundary[i] |= still[n] != still[i];
        for (int i = 0; i < count; i++)
        {
            if (still[i]) continue;
            int wet = 0;
            for (int e = 0; e < 6; e++)
            {
                int across = neighbors[i * 6 + e], before = neighbors[i * 6 + (e + 5) % 6], after = neighbors[i * 6 + (e + 1) % 6];
                if (IsStill(across)) wet++;
                else if (across >= 0) bridge[i * 6 + e] = IsStill(before) && IsStill(after);
            }
            exposed[i] = wet >= 4;
        }
    }

    /// <summary>True where two land tiles meet with water at both ends of their shared edge.</summary>
    public bool IsBridge(int tile, int edge) => tile >= 0 && bridge[tile * 6 + edge];

    /// <summary>Tile across an edge, or -1 beyond the top and bottom of the map.</summary>
    public int Neighbor(int tile, int edge) => neighbors[tile * 6 + edge];

    /// <summary>True for land beside still water and for still water beside land.</summary>
    public bool IsBoundary(int tile) => tile >= 0 && tile < boundary.Length && boundary[tile];

    public bool IsStill(int tile) => tile >= 0 && tile < still.Length && still[tile];

    /// <summary>Samples the field at an offset from a boundary tile's center.</summary>
    public bool TrySample(int tile, float localX, float localZ, out Sample sample)
    {
        sample = default;
        sample.bank = sample.firstTile = sample.secondTile = -1;
        if (!IsBoundary(tile)) return false;

        // Corner c sits between edges c - 1 and c, at (60c - 30) degrees.
        int corner = 0;
        float best = float.MinValue;
        for (int c = 0; c < 6; c++)
        {
            int before = (c + 5) % 6;
            float toward = localX * (NormalX[before] + NormalX[c]) + localZ * (NormalZ[before] + NormalZ[c]);
            if (toward > best) { best = toward; corner = c; }
        }
        int previous = (corner + 5) % 6;
        float a = (localX * NormalX[previous] + localZ * NormalZ[previous]) / spacing;
        float b = (localX * NormalX[corner] + localZ * NormalZ[corner]) / spacing;
        float first = Mathf.Max(0f, (a - 0.5f * b) / 0.75f), second = Mathf.Max(0f, (b - 0.5f * a) / 0.75f);
        float own = Mathf.Max(0f, 1f - first - second);
        // Squared weights cross the line between two tile centers at a right angle, so the waterline bends
        // smoothly from one hex edge into the next.
        own *= own; first *= first; second *= second;
        sample.corner = corner;
        sample.firstTile = neighbors[tile * 6 + previous];
        sample.secondTile = neighbors[tile * 6 + corner];
        if (sample.firstTile < 0) first = 0f;
        if (sample.secondTile < 0) second = 0f;
        float total = own + first + second;
        if (total <= 1e-6f) return false;
        sample.own = own /= total;
        sample.first = first /= total;
        sample.second = second /= total;

        float land = 0f, rock = 0f, strongest = 0f;
        void Add(int index, float weight, ref Sample target)
        {
            if (weight <= 0f || still[index]) return;
            land += weight;
            if (rocky[index]) rock += weight;
            if (weight > strongest) { strongest = weight; target.bank = index; }
        }
        Add(tile, own, ref sample);
        Add(sample.firstTile, first, ref sample);
        Add(sample.secondTile, second, ref sample);
        Sample corners = sample; // local functions cannot capture an out parameter
        // Products of two weights vanish on the lines between tile centers, so neighboring corners still agree.
        if (land > 0f && land < 1f)
        {
            float held = 0f, freed = 0f;
            void Hold(int tileA, float a, int tileB, float b, int edge)
            {
                if (a <= 0f || b <= 0f) return;
                if (!still[tileA] && !still[tileB]) { if (bridge[tileA * 6 + edge]) held += BridgeWidth * a * b; }
                else if (still[tileA] && still[tileB] && exposed[LandAt(tileA, tileB)]) freed += HeadlandCorners * a * b;
            }
            int LandAt(int waterA, int waterB) => tile != waterA && tile != waterB ? tile
                : corners.firstTile != waterA && corners.firstTile != waterB ? corners.firstTile : corners.secondTile;
            Hold(tile, own, corners.firstTile, first, previous);
            Hold(tile, own, corners.secondTile, second, corner);
            Hold(corners.firstTile, first, corners.secondTile, second, (corner + 1) % 6);
            land = (land + held) / (1f + held - freed);
        }
        sample.smooth = (2f * land - 1f) * Reach;
        sample.distance = sample.smooth;
        if (land > 0f && land < 1f)
        {
            Vector3 center = grid.tileCenters[tile];
            sample.distance += WaterShoreField.CoastOffset(grid, center.x + localX, center.z + localZ, profile, rock / land);
        }
        return true;
    }
}
