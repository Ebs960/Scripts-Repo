using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Chooses the river courses of a map from its drainage. Rain gathers downhill, so every coast is served by basins
/// of different sizes: the largest carry long rivers with tributaries, small ones a stream or nothing. Rivers only
/// ever join, every lake overflows through one of them, and each grows wider with the land it drains.
/// </summary>
public static class RiverNetwork
{
    // In tiles of ordinary rain.
    private const float Spring = 2.4f;        // enough water for a river to begin
    private const float SmallestBasin = 9f;   // to reach the sea or a lake as a river of its own
    private const float SmallestTributary = 5f;
    private const float GreatRiver = 75f;     // drains this much: full width
    private const float TributaryFavor = 2.2f; // a branching river reads better than one more short stream
    private const int ShortestRiver = 4, ShortestTributary = 3;
    public const float NarrowestWidth = 0.45f, WidestWidth = 1.5f;

    public sealed class Course
    {
        /// <summary>New river tiles from source to mouth.</summary>
        public readonly List<int> path = new List<int>();
        /// <summary>The sea, lake or earlier river tile it flows into.</summary>
        public int terminal = -1;
        /// <summary>The lake it drains, or -1.</summary>
        public int lakeTile = -1;
        /// <summary>Width of each path tile, relative to an ordinary river.</summary>
        public float[] widths;
    }

    /// <param name="rain">Water each tile adds to its basin. About 1 for ordinary land.</param>
    /// <param name="tileBudget">Roughly how many tiles may become rivers. Lakes always get their outlet.</param>
    /// <returns>Courses in the order they must be stamped: whatever a course flows into comes before it.</returns>
    public static List<Course> Plan(HexGrid grid, IReadOnlyDictionary<int, HexTileData> tiles, RiverRouter router,
        Func<int, float> rain, int tileBudget)
    {
        var courses = new List<Course>();
        float[] flow = router.GatherFlow(rain);
        int used = 0;

        // Largest basin first. A course adds the valleys that open onto it as candidates of their own.
        var waiting = new SortedSet<(float order, int tile, bool tributary)>();
        void Offer(int tile, bool tributary)
        {
            if (flow[tile] >= (tributary ? SmallestTributary : SmallestBasin)) waiting.Add((-flow[tile] * (tributary ? TributaryFavor : 1f), tile, tributary));
        }

        void Accept(Course course)
        {
            courses.Add(course);
            router.Claim(course.path);
            used += course.path.Count;
            foreach (int tile in course.path)
                foreach (int above in router.UpstreamOf(tile))
                    if (tiles[above].isLand && !router.IsRiver(above)) Offer(above, true);
        }

        foreach (RiverRouter.LakeOutlet outlet in router.LakeOutlets)
        {
            var course = new Course { lakeTile = outlet.lakeTile };
            if (router.TryTrace(outlet.riverTile, course.path, out course.terminal)) Accept(course);
        }
        for (int i = 0; i < grid.TileCount; i++)
        {
            int below = router.DownstreamOf(i);
            if (below >= 0 && tiles[i].isLand && (RiverRouter.IsSea(tiles[below]) || tiles[below].isLake)) Offer(i, false);
        }

        while (waiting.Count > 0 && used < tileBudget)
        {
            var next = waiting.Min;
            waiting.Remove(next);
            if (router.IsRiver(next.tile)) continue;

            // Follow the strongest branch up to its spring, then run the river down from there.
            int head = next.tile;
            while (true)
            {
                int strongest = -1;
                foreach (int above in router.UpstreamOf(head))
                    if (tiles[above].isLand && !router.IsRiver(above) && flow[above] >= Spring &&
                        (strongest < 0 || flow[above] > flow[strongest])) strongest = above;
                if (strongest < 0) break;
                head = strongest;
            }
            var course = new Course();
            if (!router.TryTrace(head, course.path, out course.terminal)) continue;
            if (course.path.Count < (next.tributary ? ShortestTributary : ShortestRiver)) continue;
            // Two rivers in one valley read as a mistake, so a course keeps its distance until it joins.
            int crowded = 0;
            foreach (int tile in course.path) if (router.IsNearRiver(tile)) crowded++;
            if (crowded * 2 > course.path.Count + 1) continue;
            Accept(course);
        }

        // Later courses flow into earlier ones, so walking backwards sees every tributary before its river.
        var joined = new float[grid.TileCount];
        for (int c = courses.Count - 1; c >= 0; c--)
        {
            Course course = courses[c];
            course.widths = new float[course.path.Count];
            float carried = 0f;
            for (int k = 0; k < course.path.Count; k++)
            {
                int tile = course.path[k];
                carried = Mathf.Max(flow[tile], carried + joined[tile]);
                course.widths[k] = Mathf.Lerp(NarrowestWidth, WidestWidth, Mathf.Pow(Mathf.InverseLerp(Spring, GreatRiver, carried), 0.72f));
            }
            joined[course.terminal] += carried;
        }
        return courses;
    }
}
