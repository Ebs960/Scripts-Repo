using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The rendered centerline of every river. The terrain channel and the water mesh both read this
/// map, so the water always lies inside the bed that was carved for it. Each river tile owns smooth
/// curves from its inflow edges to its outflow edge, and both tiles of an edge use the same crossing.
/// </summary>
public sealed class RiverCourseMap
{
    private const int CurveSteps = 8;
    /// <summary>All of these are in hex radii.</summary>
    private const float CrossingShift = 0.18f;
    private const float CrossingTurn = 0.42f; // radians a river may slant across an edge
    private const float CurveHandle = 0.5f;
    private const float MouthLength = 0.6f;
    private const float MouthFlare = 1.25f;
    // A river starts as a brook that narrows to nothing.
    private const int BrookSteps = 16;
    private const float BrookTip = 0.08f, SpringReach = 0.78f;

    private struct Segment
    {
        public Vector2 from, to;
        public float fromY, toY;
        public float fromFade, toFade;
        public float fromWidth, toWidth;
    }

    public struct Sample
    {
        public int riverTile;
        /// <summary>Distance from the centerline, measured on a river of ordinary width.</summary>
        public float distance;
        /// <summary>The same distance in world units.</summary>
        public float actualDistance;
        /// <summary>Distance from the waterline, negative in the water. The nearest bank decides which river counts.</summary>
        public float edge;
        /// <summary>Width of the river here, relative to an ordinary one.</summary>
        public float width;
        public float waterY;
        /// <summary>Normalized downstream direction in XZ.</summary>
        public Vector2 flow;
        /// <summary>0 along the river, rising to 1 where its mouth dissolves into the sea.</summary>
        public float mouthFade;
        /// <summary>Brooks only: 0 in open water, rising to 1 at the very start, where it seeps out of the ground.</summary>
        public float trickle;
    }

    /// <summary>
    /// A stream far narrower than a river. It lies level with the ground and is too fine for the water grid, so it has
    /// a shallow bed and a ribbon of water of its own.
    /// </summary>
    public sealed class Brook
    {
        /// <summary>From its source to where it joins the river, relative to the tile center.</summary>
        public Vector2[] points;
        public float[] widths, waterY, trickle;
    }

    private struct Crossing
    {
        public Vector2 position, outward;
        public float waterY, width;
    }

    private readonly HexGrid grid;
    private readonly IReadOnlyDictionary<int, HexTileData> tiles;
    private readonly Func<int, HexTileData, float> getWaterY;
    private readonly bool wrap;
    private readonly float radius, waterlineRadius;
    private readonly bool[] nearRiver;
    private readonly Dictionary<int, Segment[]> segmentsByTile = new Dictionary<int, Segment[]>();
    private readonly Dictionary<int, Brook[]> brooksByTile = new Dictionary<int, Brook[]>();
    private static readonly Brook[] NoBrooks = new Brook[0];

    public RiverCourseMap(HexGrid grid, IReadOnlyDictionary<int, HexTileData> tiles,
        Func<int, HexTileData, float> getWaterY, bool wrap, float waterlineRadius = 0f)
    {
        this.grid = grid;
        this.tiles = tiles;
        this.getWaterY = getWaterY;
        this.wrap = wrap;
        radius = grid.GetLookupData().s;
        this.waterlineRadius = waterlineRadius > 0f ? waterlineRadius : radius * 0.39f;
        nearRiver = new bool[grid.TileCount];
        for (int i = 0; i < nearRiver.Length; i++)
        {
            if (!IsRiver(i)) continue;
            nearRiver[i] = true;
            foreach (int neighbor in grid.neighbors[i]) nearRiver[neighbor] = true;
        }
    }

    /// <summary>True for river tiles and their neighbors, the only tiles a channel can reach.</summary>
    public bool IsNearRiver(int tileIndex) =>
        tileIndex >= 0 && tileIndex < nearRiver.Length && nearRiver[tileIndex];

    /// <summary>Finds the closest point of any nearby course to a position relative to the tile center.</summary>
    public bool TrySample(int tileIndex, Vector2 local, out Sample sample)
    {
        sample = new Sample { riverTile = -1, distance = float.PositiveInfinity, edge = float.PositiveInfinity };
        if (!IsNearRiver(tileIndex)) return false;
        SampleTile(tileIndex, local, ref sample);
        foreach (int neighbor in grid.neighbors[tileIndex])
            if (IsRiver(neighbor)) SampleTile(neighbor, local - Delta(tileIndex, neighbor), ref sample);
        return sample.riverTile >= 0;
    }

    /// <summary>The brooks that rise in a river tile.</summary>
    public IReadOnlyList<Brook> BrooksOf(int tileIndex)
    {
        if (!IsRiver(tileIndex)) return NoBrooks;
        SegmentsOf(tileIndex);
        return brooksByTile[tileIndex];
    }

    /// <summary>Finds the closest point of any nearby brook. Rivers are not among them.</summary>
    public bool TrySampleBrook(int tileIndex, Vector2 local, out Sample sample)
    {
        sample = new Sample { riverTile = -1, distance = float.PositiveInfinity, edge = float.PositiveInfinity };
        if (!IsNearRiver(tileIndex)) return false;
        SampleBrooks(tileIndex, local, ref sample);
        foreach (int neighbor in grid.neighbors[tileIndex])
            if (IsRiver(neighbor)) SampleBrooks(neighbor, local - Delta(tileIndex, neighbor), ref sample);
        return sample.riverTile >= 0;
    }

    private void SampleBrooks(int tileIndex, Vector2 local, ref Sample best)
    {
        if (!IsRiver(tileIndex)) return;
        SegmentsOf(tileIndex);
        foreach (Brook brook in brooksByTile[tileIndex])
        {
            float trickle = 0f, total = 0f;
            bool closest = false;
            for (int i = 1; i < brook.points.Length; i++)
            {
                Vector2 from = brook.points[i - 1], along = brook.points[i] - from;
                float t = Mathf.Clamp01(Vector2.Dot(local - from, along) / Mathf.Max(0.000001f, along.sqrMagnitude));
                float actual = Vector2.Distance(local, from + along * t), width = Mathf.Lerp(brook.widths[i - 1], brook.widths[i], t);
                // How dry the ground is fades smoothly over the whole brook. Only the nearest piece would leave ripples.
                float pull = 1f / (0.0001f * radius * radius + actual * actual);
                pull *= pull;
                trickle += pull * Mathf.Lerp(brook.trickle[i - 1], brook.trickle[i], t);
                total += pull;
                float edge = actual - width * waterlineRadius;
                if (edge >= best.edge) continue;
                closest = true;
                best.edge = edge;
                best.riverTile = tileIndex;
                best.distance = actual / width;
                best.actualDistance = actual;
                best.width = width;
                best.waterY = Mathf.Lerp(brook.waterY[i - 1], brook.waterY[i], t);
                best.flow = along.normalized;
            }
            if (closest) best.trickle = trickle / total;
        }
    }

    private Segment[] SegmentsOf(int tileIndex)
    {
        if (!segmentsByTile.TryGetValue(tileIndex, out Segment[] segments))
            segmentsByTile[tileIndex] = segments = BuildSegments(tileIndex);
        return segments;
    }

    private void SampleTile(int tileIndex, Vector2 local, ref Sample best)
    {
        if (!IsRiver(tileIndex)) return;
        Segment[] segments = SegmentsOf(tileIndex);

        foreach (Segment segment in segments)
        {
            Vector2 along = segment.to - segment.from;
            float t = Mathf.Clamp01(Vector2.Dot(local - segment.from, along) / Mathf.Max(0.000001f, along.sqrMagnitude));
            // Everything around a river scales with its width: channel, banks, waterline and clearances.
            float actual = Vector2.Distance(local, segment.from + along * t);
            float width = Mathf.Lerp(segment.fromWidth, segment.toWidth, t), distance = actual / width;
            float edge = actual - width * waterlineRadius;
            if (edge >= best.edge) continue;
            best.edge = edge;
            best.riverTile = tileIndex;
            best.distance = distance;
            best.actualDistance = actual;
            best.width = width;
            best.waterY = Mathf.Lerp(segment.fromY, segment.toY, t);
            best.flow = along.normalized;
            best.mouthFade = Mathf.Lerp(segment.fromFade, segment.toFade, t);
        }
    }

    private Segment[] BuildSegments(int tileIndex)
    {
        HexTileData tile = tiles[tileIndex];
        float ownY = getWaterY(tileIndex, tile);
        var segments = new List<Segment>();
        var brooks = new List<Brook>();
        var inflows = new List<Crossing>();
        foreach (int neighbor in grid.neighbors[tileIndex])
            if (neighbor == tile.riverSourceLakeTile || (IsRiver(neighbor) && tiles[neighbor].riverDownstreamTile == tileIndex))
                inflows.Add(GetCrossing(tileIndex, neighbor, ownY));

        int downstream = tile.riverDownstreamTile;
        bool drains = downstream >= 0 && grid.neighbors[tileIndex].Contains(downstream);
        float width = Width(tile);
        var center = new Crossing { position = Vector2.zero, outward = Vector2.zero, waterY = ownY, width = width * 0.65f };
        Crossing outflow = drains ? GetCrossing(tileIndex, downstream, ownY) : center;

        if (inflows.Count == 0 && drains) AddSpring(segments, brooks, tileIndex, outflow, ownY);
        else if (inflows.Count == 0) AddCurve(segments, center, outflow, ownY);
        foreach (Crossing inflow in inflows) AddCurve(segments, inflow, outflow, ownY);
        brooksByTile[tileIndex] = brooks.Count > 0 ? brooks.ToArray() : NoBrooks;

        if (drains && RiverRouter.IsSea(tiles[downstream]))
            segments.Add(new Segment
            {
                from = outflow.position,
                to = outflow.position + outflow.outward * (MouthLength * radius),
                fromY = outflow.waterY, toY = outflow.waterY,
                fromFade = 0f, toFade = 1f,
                fromWidth = outflow.width, toWidth = outflow.width * MouthFlare
            });
        return segments.ToArray();
    }

    /// <summary>The start of a river: a brook from the far side of the tile that widens into it.</summary>
    private void AddSpring(List<Segment> segments, List<Brook> brooks, int tileIndex, Crossing outflow, float ownY)
    {
        Vector2 back = -outflow.position.normalized;
        float bend = (EdgeHash01(tileIndex, 911) * 2f - 1f) * 0.7f, width = outflow.width;
        Vector2 source = Turn(back, bend) * (SpringReach * radius);
        Vector2 meet = Vector2.Lerp(source, outflow.position, 0.6f) + Turn(back, Mathf.PI * 0.5f) * ((EdgeHash01(911, tileIndex) - 0.5f) * 0.3f * radius);
        AddStream(segments, meet, (meet + outflow.position - outflow.outward * (0.35f * radius)) * 0.5f, outflow.position, width * 0.6f, width, ownY, outflow.waterY);
        AddBrook(brooks, source, (source + meet) * 0.5f + Turn(back, bend + 1.4f) * (0.17f * radius), meet, width * 0.75f, ownY, ownY);
    }

    private static Vector2 Turn(Vector2 direction, float angle) => new Vector2(direction.x * Mathf.Cos(angle) - direction.y * Mathf.Sin(angle),
        direction.x * Mathf.Sin(angle) + direction.y * Mathf.Cos(angle));

    private static Vector2 BendPoint(Vector2 from, Vector2 bend, Vector2 to, float t) =>
        Vector2.Lerp(Vector2.Lerp(from, bend, t), Vector2.Lerp(bend, to, t), t);

    private static void AddStream(List<Segment> segments, Vector2 from, Vector2 bend, Vector2 to, float fromWidth, float toWidth, float fromY, float toY)
    {
        for (int i = 1; i <= CurveSteps; i++)
        {
            float t = i / (float)CurveSteps, before = (i - 1) / (float)CurveSteps;
            segments.Add(new Segment
            {
                from = BendPoint(from, bend, to, before), to = BendPoint(from, bend, to, t),
                fromY = Mathf.Lerp(fromY, toY, before), toY = Mathf.Lerp(fromY, toY, t),
                fromWidth = Mathf.Lerp(fromWidth, toWidth, before), toWidth = Mathf.Lerp(fromWidth, toWidth, t)
            });
        }
    }

    private static void AddBrook(List<Brook> brooks, Vector2 from, Vector2 bend, Vector2 to, float width, float fromY, float toY)
    {
        var brook = new Brook
        {
            points = new Vector2[BrookSteps + 1], widths = new float[BrookSteps + 1],
            waterY = new float[BrookSteps + 1], trickle = new float[BrookSteps + 1]
        };
        for (int i = 0; i <= BrookSteps; i++)
        {
            float t = i / (float)BrookSteps;
            brook.points[i] = BendPoint(from, bend, to, t);
            brook.widths[i] = Mathf.Lerp(BrookTip, width, t);
            brook.waterY[i] = Mathf.Lerp(fromY, toY, t);
            brook.trickle[i] = Mathf.Clamp01(1f - t / 0.36f);
        }
        brooks.Add(brook);
    }

    // Both tiles of an edge use the same slant across it, so their curves meet smoothly.
    private Vector2 CurvePoint(Crossing start, Crossing end, float t)
    {
        float handle = CurveHandle * radius, u = 1f - t;
        return u * u * u * start.position + 3f * u * u * t * (start.position - start.outward * handle) +
            3f * u * t * t * (end.position - end.outward * handle) + t * t * t * end.position;
    }

    private void AddCurve(List<Segment> segments, Crossing start, Crossing end, float middleY)
    {
        Vector2 previous = start.position;
        float previousY = start.waterY, previousWidth = start.width;
        for (int i = 1; i <= CurveSteps; i++)
        {
            float t = i / (float)CurveSteps;
            Vector2 point = CurvePoint(start, end, t);
            float y = t < 0.5f ? Mathf.Lerp(start.waterY, middleY, t * 2f) : Mathf.Lerp(middleY, end.waterY, t * 2f - 1f);
            float width = Mathf.Lerp(start.width, end.width, t);
            segments.Add(new Segment { from = previous, to = point, fromY = previousY, toY = y, fromWidth = previousWidth, toWidth = width });
            previous = point;
            previousY = y;
            previousWidth = width;
        }
    }

    private Crossing GetCrossing(int tileIndex, int neighbor, float ownY)
    {
        Vector2 delta = Delta(tileIndex, neighbor);
        Vector2 outward = delta.normalized;
        // The offset along the edge depends only on the pair of tiles, so both sides agree on it.
        float side = tileIndex < neighbor ? 1f : -1f;
        int low = Mathf.Min(tileIndex, neighbor), high = Mathf.Max(tileIndex, neighbor);
        float shift = (EdgeHash01(low, high) * 2f - 1f) * CrossingShift * radius;
        bool river = IsRiver(neighbor), sea = !river && RiverRouter.IsSea(tiles[neighbor]);
        // Slanted crossings make a river wind even where its tiles run straight. Mouths and lakes are met head-on.
        float turn = river ? (EdgeHash01(high, low) * 2f - 1f) * CrossingTurn : 0f;
        float width = Width(tiles[tileIndex]);
        float neighborY = getWaterY(neighbor, tiles[neighbor]);
        return new Crossing
        {
            position = delta * 0.5f + new Vector2(-outward.y, outward.x) * (side * shift),
            outward = new Vector2(outward.x * Mathf.Cos(turn) - outward.y * Mathf.Sin(turn), outward.x * Mathf.Sin(turn) + outward.y * Mathf.Cos(turn)),
            waterY = river ? (ownY + neighborY) * 0.5f : neighborY,
            width = river ? (width + Width(tiles[neighbor])) * 0.5f : sea ? width * MouthFlare : width
        };
    }

    private static float Width(HexTileData tile) => tile.riverWidth > 0f ? tile.riverWidth : 1f;

    private bool IsRiver(int tileIndex) => tiles.TryGetValue(tileIndex, out HexTileData tile) && tile.isRiver;

    private Vector2 Delta(int from, int to)
    {
        Vector3 delta = grid.tileCenters[to] - grid.tileCenters[from];
        if (wrap) delta.x -= grid.HorizontalPeriod * Mathf.Round(delta.x / grid.HorizontalPeriod);
        return new Vector2(delta.x, delta.z);
    }

    private static float EdgeHash01(int a, int b)
    {
        unchecked
        {
            uint hash = (uint)a * 73856093u ^ (uint)b * 19349663u;
            hash ^= hash >> 16;
            hash *= 0x7feb352du;
            hash ^= hash >> 15;
            return (hash & 0xFFFFu) / 65535f;
        }
    }
}
