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
    private const float CrossingShift = 0.14f;
    private const float CurveHandle = 0.5f;
    private const float MouthLength = 0.6f;

    private struct Segment
    {
        public Vector2 from, to;
        public float fromY, toY;
        public float fromFade, toFade;
    }

    public struct Sample
    {
        public int riverTile;
        public float distance;
        public float waterY;
        /// <summary>Normalized downstream direction in XZ.</summary>
        public Vector2 flow;
        /// <summary>0 along the river, rising to 1 where its mouth dissolves into the sea.</summary>
        public float mouthFade;
    }

    private struct Crossing
    {
        public Vector2 position, outward;
        public float waterY;
    }

    private readonly HexGrid grid;
    private readonly IReadOnlyDictionary<int, HexTileData> tiles;
    private readonly Func<int, HexTileData, float> getWaterY;
    private readonly bool wrap;
    private readonly float radius;
    private readonly bool[] nearRiver;
    private readonly Dictionary<int, Segment[]> segmentsByTile = new Dictionary<int, Segment[]>();

    public RiverCourseMap(HexGrid grid, IReadOnlyDictionary<int, HexTileData> tiles,
        Func<int, HexTileData, float> getWaterY, bool wrap)
    {
        this.grid = grid;
        this.tiles = tiles;
        this.getWaterY = getWaterY;
        this.wrap = wrap;
        radius = grid.GetLookupData().s;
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
        sample = new Sample { riverTile = -1, distance = float.PositiveInfinity };
        if (!IsNearRiver(tileIndex)) return false;
        SampleTile(tileIndex, local, ref sample);
        foreach (int neighbor in grid.neighbors[tileIndex])
            if (IsRiver(neighbor)) SampleTile(neighbor, local - Delta(tileIndex, neighbor), ref sample);
        return sample.riverTile >= 0;
    }

    private void SampleTile(int tileIndex, Vector2 local, ref Sample best)
    {
        if (!IsRiver(tileIndex)) return;
        if (!segmentsByTile.TryGetValue(tileIndex, out Segment[] segments))
            segmentsByTile[tileIndex] = segments = BuildSegments(tileIndex);

        foreach (Segment segment in segments)
        {
            Vector2 along = segment.to - segment.from;
            float t = Mathf.Clamp01(Vector2.Dot(local - segment.from, along) / Mathf.Max(0.000001f, along.sqrMagnitude));
            float distance = Vector2.Distance(local, segment.from + along * t);
            if (distance >= best.distance) continue;
            best.riverTile = tileIndex;
            best.distance = distance;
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
        var inflows = new List<Crossing>();
        foreach (int neighbor in grid.neighbors[tileIndex])
            if (neighbor == tile.riverSourceLakeTile || (IsRiver(neighbor) && tiles[neighbor].riverDownstreamTile == tileIndex))
                inflows.Add(GetCrossing(tileIndex, neighbor, ownY));

        int downstream = tile.riverDownstreamTile;
        bool drains = downstream >= 0 && grid.neighbors[tileIndex].Contains(downstream);
        var center = new Crossing { position = Vector2.zero, outward = Vector2.zero, waterY = ownY };
        Crossing outflow = drains ? GetCrossing(tileIndex, downstream, ownY) : center;

        if (inflows.Count == 0) AddCurve(segments, center, outflow, ownY);
        foreach (Crossing inflow in inflows) AddCurve(segments, inflow, outflow, ownY);

        if (drains && RiverRouter.IsSea(tiles[downstream]))
            segments.Add(new Segment
            {
                from = outflow.position,
                to = outflow.position + outflow.outward * (MouthLength * radius),
                fromY = outflow.waterY, toY = outflow.waterY,
                fromFade = 0f, toFade = 1f
            });
        return segments.ToArray();
    }

    private void AddCurve(List<Segment> segments, Crossing start, Crossing end, float middleY)
    {
        // Leaving every edge at a right angle makes the curves of adjoining tiles meet smoothly.
        float handle = CurveHandle * radius;
        Vector2 startHandle = start.position - start.outward * handle;
        Vector2 endHandle = end.position - end.outward * handle;
        Vector2 previous = start.position;
        float previousY = start.waterY;
        for (int i = 1; i <= CurveSteps; i++)
        {
            float t = i / (float)CurveSteps, u = 1f - t;
            Vector2 point = u * u * u * start.position + 3f * u * u * t * startHandle +
                            3f * u * t * t * endHandle + t * t * t * end.position;
            float y = t < 0.5f ? Mathf.Lerp(start.waterY, middleY, t * 2f) : Mathf.Lerp(middleY, end.waterY, t * 2f - 1f);
            segments.Add(new Segment { from = previous, to = point, fromY = previousY, toY = y });
            previous = point;
            previousY = y;
        }
    }

    private Crossing GetCrossing(int tileIndex, int neighbor, float ownY)
    {
        Vector2 delta = Delta(tileIndex, neighbor);
        Vector2 outward = delta.normalized;
        // The offset along the edge depends only on the pair of tiles, so both sides agree on it.
        float side = tileIndex < neighbor ? 1f : -1f;
        float shift = (EdgeHash01(Mathf.Min(tileIndex, neighbor), Mathf.Max(tileIndex, neighbor)) * 2f - 1f) * CrossingShift * radius;
        float neighborY = getWaterY(neighbor, tiles[neighbor]);
        return new Crossing
        {
            position = delta * 0.5f + new Vector2(-outward.y, outward.x) * (side * shift),
            outward = outward,
            waterY = IsRiver(neighbor) ? (ownY + neighborY) * 0.5f : neighborY
        };
    }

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
