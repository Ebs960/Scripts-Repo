using System;
using System.Collections.Generic;
using System.Linq;

// Engine-independent research tree layout, shared by the editor generator and the runtime fallback.
// Coordinates match TechUI/CultureUI node placement: node centers, measured from the panorama's
// top-left corner, with y growing downward as negative values.
public sealed class TreeLayoutNode
{
    public string id;
    public int age;
    public float cost;
    public List<string> prerequisites = new List<string>();
}

public sealed class TreeLayoutRegion
{
    public int startAge;
    public int endAge;
    public float xMin;
    public float xMax;

    public bool Contains(int age) => age >= startAge && age <= endAge;
}

public sealed class TreeLayoutSettings
{
    public float nodeWidth = 220f;
    public float nodeHeight = 110f;
    /// <summary>Narrowest space left between two columns; connectors run through it.</summary>
    public float minimumColumnGap = 12f;
    public float verticalGap = 28f;
    /// <summary>Space kept free above the first lane, for example for a mural frieze.</summary>
    public float topPadding = 40f;
    public float bottomPadding = 40f;
    public float height = 1024f;
    public int maximumLanes = 7;
    /// <summary>Refinement steps. The result is deterministic for a given count.</summary>
    public int iterations = 160000;
}

public struct TreeLayoutPoint
{
    public float x;
    public float y;

    public TreeLayoutPoint(float x, float y)
    {
        this.x = x;
        this.y = y;
    }
}

public sealed class TreeLayoutResult
{
    public readonly Dictionary<string, TreeLayoutPoint> positions = new Dictionary<string, TreeLayoutPoint>(StringComparer.Ordinal);
    public readonly List<string> warnings = new List<string>();
    public readonly List<string> errors = new List<string>();
}

/// <summary>
/// Places every node on a column/lane grid inside its own age. Columns follow prerequisite depth, and
/// a deterministic annealing pass then trades off lane spread, branch separation, connector length,
/// crossings, blocked straight runs and long single-lane chains.
/// </summary>
public static class TreeLayoutSolver
{
    private sealed class AgeGrid
    {
        public int age, firstColumn, columns;
        public float xMin, pitch;
        public readonly List<int> members = new List<int>();
    }

    public static int LaneCount(TreeLayoutSettings settings)
    {
        float usable = settings.height - settings.topPadding - settings.bottomPadding;
        int fit = (int)Math.Floor((usable + settings.verticalGap) / (settings.nodeHeight + settings.verticalGap));
        return Math.Max(1, Math.Min(settings.maximumLanes, fit));
    }

    public static TreeLayoutResult Solve(IEnumerable<TreeLayoutNode> nodes, IEnumerable<TreeLayoutRegion> regions, TreeLayoutSettings settings)
    {
        settings = settings ?? new TreeLayoutSettings();
        var result = new TreeLayoutResult();
        var byId = new Dictionary<string, TreeLayoutNode>(StringComparer.Ordinal);
        foreach (var node in nodes ?? Enumerable.Empty<TreeLayoutNode>())
        {
            if (node == null || string.IsNullOrEmpty(node.id)) continue;
            if (byId.ContainsKey(node.id)) result.errors.Add($"Duplicate node id '{node.id}'.");
            else byId[node.id] = node;
        }

        var orderedRegions = (regions ?? Enumerable.Empty<TreeLayoutRegion>())
            .Where(region => region != null && region.xMax > region.xMin).OrderBy(region => region.xMin).ToList();
        foreach (var node in byId.Values.Where(node => !orderedRegions.Any(region => region.Contains(node.age))).OrderBy(node => node.id, StringComparer.Ordinal))
            result.errors.Add($"'{node.id}' (age {node.age}) has no mural region.");
        foreach (var node in byId.Values)
            foreach (var prerequisite in node.prerequisites ?? new List<string>())
                if (prerequisite != null && !byId.ContainsKey(prerequisite))
                    result.warnings.Add($"'{node.id}' requires '{prerequisite}', which is not in this tree.");

        int lanes = LaneCount(settings);
        var grid = new Grid(byId, orderedRegions, settings, lanes, result);
        grid.PlaceByDepth();
        grid.Refine(Math.Max(0, settings.iterations));
        grid.Write(result);

        result.errors.AddRange(Validate(byId.Values, grid.AgeRegions(), settings, result.positions));
        return result;
    }

    private sealed class Grid
    {
        private readonly List<TreeLayoutNode> items;
        private readonly TreeLayoutSettings settings;
        private readonly int lanes;
        private readonly List<AgeGrid> ages = new List<AgeGrid>();
        private readonly int[] ageOf, depth, column, lane;
        private readonly int[] from, to;
        private readonly bool[] sameAge;
        private readonly int[][] incoming, outgoing;
        private int[] cell;
        private float[] columnX;

        public Grid(Dictionary<string, TreeLayoutNode> byId, List<TreeLayoutRegion> regions, TreeLayoutSettings settings, int lanes, TreeLayoutResult result)
        {
            this.settings = settings;
            this.lanes = lanes;
            items = byId.Values.Where(node => regions.Any(region => region.Contains(node.age)))
                .OrderBy(node => node.age).ThenBy(node => node.cost).ThenBy(node => node.id, StringComparer.Ordinal).ToList();
            int count = items.Count;
            ageOf = new int[count];
            depth = new int[count];
            column = new int[count];
            lane = new int[count];
            var index = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < count; i++) index[items[i].id] = i;

            var edges = new List<(int from, int to)>();
            for (int i = 0; i < count; i++)
                foreach (var id in (items[i].prerequisites ?? new List<string>()).Where(id => id != null).Distinct())
                    if (index.TryGetValue(id, out int source) && source != i) edges.Add((source, i));
            from = edges.Select(edge => edge.from).ToArray();
            to = edges.Select(edge => edge.to).ToArray();
            sameAge = edges.Select(edge => items[edge.from].age == items[edge.to].age).ToArray();
            incoming = Enumerable.Range(0, count).Select(i => Enumerable.Range(0, edges.Count).Where(e => to[e] == i).ToArray()).ToArray();
            outgoing = Enumerable.Range(0, count).Select(i => Enumerable.Range(0, edges.Count).Where(e => from[e] == i).ToArray()).ToArray();

            var state = new int[count];
            int Depth(int i)
            {
                if (state[i] == 2) return depth[i];
                if (state[i] == 1)
                {
                    result.errors.Add($"Prerequisite cycle through '{items[i].id}'.");
                    return 0;
                }
                state[i] = 1;
                int value = 0;
                foreach (int e in incoming[i])
                    if (sameAge[e]) value = Math.Max(value, Depth(from[e]) + 1);
                state[i] = 2;
                return depth[i] = value;
            }
            for (int i = 0; i < count; i++) Depth(i);

            foreach (var region in regions) SplitRegion(region, result);
            int total = 0;
            var x = new List<float>();
            for (int a = 0; a < ages.Count; a++)
            {
                ages[a].firstColumn = total;
                total += ages[a].columns;
                for (int c = 0; c < ages[a].columns; c++) x.Add(ages[a].xMin + (c + 0.5f) * ages[a].pitch);
                foreach (int member in ages[a].members) ageOf[member] = a;
            }
            columnX = x.ToArray();
            cell = Enumerable.Repeat(-1, Math.Max(1, total * lanes)).ToArray();
        }

        // A mural section shared by several ages is divided into equal chronological slices.
        private void SplitRegion(TreeLayoutRegion region, TreeLayoutResult result)
        {
            var groups = Enumerable.Range(0, items.Count).Where(i => region.Contains(items[i].age) && !ages.Any(age => age.members.Contains(i)))
                .GroupBy(i => items[i].age).OrderBy(group => group.Key).ToList();
            if (groups.Count == 0) return;
            float narrowest = settings.nodeWidth + settings.minimumColumnGap;
            float full = region.xMax - region.xMin;
            int Capacity(float width) => (int)Math.Floor((width + 0.01f) / narrowest);
            var widths = groups.Select(_ => full / groups.Count).ToArray();
            if (Enumerable.Range(0, groups.Count).Any(g => Capacity(widths[g]) * lanes < groups[g].Count()))
            {
                float need = groups.Sum(group => (float)Math.Ceiling(group.Count() / (double)lanes));
                for (int g = 0; g < groups.Count; g++)
                    widths[g] = full * (float)Math.Ceiling(groups[g].Count() / (double)lanes) / need;
            }

            float left = region.xMin;
            for (int g = 0; g < groups.Count; g++)
            {
                var age = new AgeGrid { age = groups[g].Key, xMin = left };
                age.members.AddRange(groups[g]);
                int count = age.members.Count;
                int levels = age.members.Max(i => depth[i]) + 1;
                int most = Math.Max(1, Capacity(widths[g]));
                int required = (int)Math.Ceiling(count / (double)lanes);
                int comfortable = Math.Max(1, (int)Math.Floor(widths[g] / (settings.nodeWidth * 1.35f)));
                int wanted = Math.Max(levels, (int)Math.Ceiling(count / 2.2));
                age.columns = Math.Max(required, Math.Min(most, Math.Max(Math.Min(levels, most), Math.Min(wanted, comfortable))));
                if (required > most)
                    result.errors.Add($"Age {age.age} holds {count} nodes but fits only {most * lanes} ({most}x{lanes}).");
                if (levels > age.columns)
                    result.warnings.Add($"Age {age.age}: prerequisite depth {levels} exceeds its {age.columns} columns, so some links share a column.");
                age.pitch = widths[g] / age.columns;
                ages.Add(age);
                left += widths[g];
            }
        }

        public List<TreeLayoutRegion> AgeRegions() => ages.Select(age => new TreeLayoutRegion
        {
            startAge = age.age, endAge = age.age, xMin = age.xMin, xMax = age.xMin + age.pitch * age.columns
        }).ToList();

        private int Cell(int globalColumn, int row) => globalColumn * lanes + row;

        private void Put(int node, int globalColumn, int row)
        {
            column[node] = globalColumn;
            lane[node] = row;
            cell[Cell(globalColumn, row)] = node;
        }

        public void PlaceByDepth()
        {
            foreach (var age in ages)
            {
                int levels = age.members.Max(i => depth[i]) + 1;
                var counts = new int[age.columns];
                foreach (int node in age.members.OrderBy(i => depth[i]).ThenBy(i => i))
                {
                    int target = levels <= age.columns
                        ? (levels == 1 ? 0 : depth[node] * (age.columns - 1) / (levels - 1))
                        : depth[node] * age.columns / levels;
                    int chosen = target;
                    while (chosen < age.columns && counts[chosen] >= lanes) chosen++;
                    if (chosen >= age.columns)
                    {
                        chosen = target;
                        while (chosen > 0 && counts[chosen] >= lanes) chosen--;
                    }
                    counts[chosen]++;
                    var parents = incoming[node].Where(e => from[e] < items.Count && ageOf[from[e]] <= ageOf[node]).Select(e => lane[from[e]]).ToList();
                    double wanted = parents.Count > 0 ? parents.Average() : (lanes - 1) * 0.5;
                    int best = -1;
                    for (int row = 0; row < lanes; row++)
                        if (cell[Cell(age.firstColumn + chosen, row)] < 0 &&
                            (best < 0 || Math.Abs(row - wanted) < Math.Abs(best - wanted))) best = row;
                    Put(node, age.firstColumn + chosen, Math.Max(0, best));
                }
            }
        }

        // ---- scoring ---------------------------------------------------------------------

        private double EdgeCost(int e)
        {
            int a = from[e], b = to[e];
            int across = column[b] - column[a];
            int down = Math.Abs(lane[b] - lane[a]);
            double cost = down * 1.0 + Math.Max(0, across - 1) * 0.45;
            if (across <= 0) cost += sameAge[e] ? across == 0 ? 7.0 : 60.0 - across * 8.0 : 200.0;
            if (down > 3) cost += (down - 3) * 1.2;
            return cost;
        }

        private static bool Overlap(int a, int b, int c, int d) => Math.Max(a, c) < Math.Min(b, d);

        private double Crossing(int e, int f)
        {
            if (from[e] == from[f] || to[e] == to[f]) return 0;
            int a0 = column[from[e]], a1 = column[to[e]], b0 = column[from[f]], b1 = column[to[f]];
            if (!Overlap(a0, a1, b0, b1)) return 0;
            int left = Math.Max(a0, b0), right = Math.Min(a1, b1);
            double At(int edge, int x)
            {
                int c0 = column[from[edge]], c1 = column[to[edge]];
                double t = c1 == c0 ? 0 : (x - c0) / (double)(c1 - c0);
                return lane[from[edge]] + (lane[to[edge]] - lane[from[edge]]) * t;
            }
            double before = At(e, left) - At(f, left), after = At(e, right) - At(f, right);
            return before * after < -1e-9 ? 2.4 : Math.Abs(before) < 0.05 && Math.Abs(after) < 0.05 ? 1.2 : 0;
        }

        // Nodes sitting on the straight run of an unrelated link force a detour.
        private double Blocking(int e, int node)
        {
            int a = from[e], b = to[e];
            if (node == a || node == b || column[node] <= column[a] || column[node] >= column[b]) return 0;
            double t = (column[node] - column[a]) / (double)(column[b] - column[a]);
            return Math.Abs(lane[a] + (lane[b] - lane[a]) * t - lane[node]) < 0.6 ? 1.6 : 0;
        }

        private double ChainCost(int node)
        {
            bool entersStraight = false, leavesStraight = false;
            foreach (int e in incoming[node]) entersStraight |= lane[from[e]] == lane[node];
            foreach (int e in outgoing[node]) leavesStraight |= lane[to[e]] == lane[node];
            return entersStraight && leavesStraight ? 1.1 : 0;
        }

        private double SpreadCost(AgeGrid age)
        {
            double cost = 0;
            double perLane = age.members.Count / (double)lanes, perColumn = age.members.Count / (double)age.columns;
            for (int row = 0; row < lanes; row++)
            {
                int used = 0;
                for (int c = 0; c < age.columns; c++) if (cell[Cell(age.firstColumn + c, row)] >= 0) used++;
                cost += (used - perLane) * (used - perLane) * 1.1;
            }
            for (int c = 0; c < age.columns; c++)
            {
                int used = 0;
                for (int row = 0; row < lanes; row++)
                {
                    if (cell[Cell(age.firstColumn + c, row)] < 0) continue;
                    used++;
                    if (row > 0 && cell[Cell(age.firstColumn + c, row - 1)] >= 0) cost += 0.35;
                }
                cost += (used - perColumn) * (used - perColumn) * 0.55;
            }
            return cost;
        }

        private double Local(int first, int second, bool[] touched)
        {
            double cost = SpreadCost(ages[ageOf[first]]);
            for (int pass = 0; pass < 2; pass++)
            {
                int node = pass == 0 ? first : second;
                if (node < 0) continue;
                cost += ChainCost(node);
                foreach (int e in incoming[node]) { touched[e] = true; cost += ChainCost(from[e]); }
                foreach (int e in outgoing[node]) { touched[e] = true; cost += ChainCost(to[e]); }
            }
            for (int e = 0; e < from.Length; e++)
            {
                if (touched[e]) continue;
                cost += Blocking(e, first);
                if (second >= 0) cost += Blocking(e, second);
            }
            for (int pass = 0; pass < 2; pass++)
            {
                int node = pass == 0 ? first : second;
                if (node < 0) continue;
                for (int side = 0; side < 2; side++)
                    foreach (int e in side == 0 ? incoming[node] : outgoing[node])
                    {
                        if (!touched[e]) continue;
                        touched[e] = false;
                        cost += EdgeCost(e);
                        for (int f = 0; f < from.Length; f++)
                            if (f != e && Overlap(column[from[e]], column[to[e]], column[from[f]], column[to[f]])) cost += touched[f] ? 0 : Crossing(e, f);
                        if (column[to[e]] - column[from[e]] > 1)
                            for (int c = column[from[e]] + 1; c < column[to[e]]; c++)
                                for (int row = 0; row < lanes; row++)
                                    if (cell[Cell(c, row)] >= 0) cost += Blocking(e, cell[Cell(c, row)]);
                    }
            }
            return cost;
        }

        private double Total()
        {
            double cost = ages.Sum(SpreadCost);
            for (int i = 0; i < items.Count; i++) cost += ChainCost(i);
            for (int e = 0; e < from.Length; e++)
            {
                cost += EdgeCost(e);
                for (int f = e + 1; f < from.Length; f++) cost += Crossing(e, f);
                for (int i = 0; i < items.Count; i++) cost += Blocking(e, i);
            }
            return cost;
        }

        public void Refine(int iterations)
        {
            if (items.Count == 0 || iterations == 0) return;
            uint random = 0x9E3779B9u;
            uint Next(int range)
            {
                random ^= random << 13; random ^= random >> 17; random ^= random << 5;
                return random % (uint)Math.Max(1, range);
            }
            var touched = new bool[from.Length];
            var bestColumn = (int[])column.Clone();
            var bestLane = (int[])lane.Clone();
            double current = Total(), best = current;
            for (int step = 0; step < iterations; step++)
            {
                double progress = step / (double)iterations;
                double temperature = 5.0 * Math.Pow(0.01, progress);
                int node = (int)Next(items.Count);
                var age = ages[ageOf[node]];
                int newColumn = age.firstColumn + (int)Next(age.columns), newLane = (int)Next(lanes);
                int oldColumn = column[node], oldLane = lane[node];
                if (newColumn == oldColumn && newLane == oldLane) continue;
                int other = cell[Cell(newColumn, newLane)];
                double before = Local(node, other, touched);
                Swap(node, other, oldColumn, oldLane, newColumn, newLane);
                double delta = Local(node, other, touched) - before;
                if (delta <= 0 || Next(1 << 20) / (double)(1 << 20) < Math.Exp(-delta / temperature))
                {
                    current += delta;
                    if (current < best - 1e-6)
                    {
                        best = current;
                        Array.Copy(column, bestColumn, column.Length);
                        Array.Copy(lane, bestLane, lane.Length);
                    }
                    continue;
                }
                Swap(node, other, newColumn, newLane, oldColumn, oldLane);
            }
            for (int i = 0; i < cell.Length; i++) cell[i] = -1;
            for (int i = 0; i < items.Count; i++) Put(i, bestColumn[i], bestLane[i]);
        }

        private void Swap(int node, int other, int fromColumn, int fromLane, int toColumn, int toLane)
        {
            cell[Cell(fromColumn, fromLane)] = -1;
            Put(node, toColumn, toLane);
            if (other >= 0) Put(other, fromColumn, fromLane);
        }

        public void Write(TreeLayoutResult result)
        {
            float usable = settings.height - settings.topPadding - settings.bottomPadding;
            for (int i = 0; i < items.Count; i++)
                result.positions[items[i].id] = new TreeLayoutPoint(columnX[column[i]],
                    -(settings.topPadding + (lane[i] + 0.5f) * usable / lanes));
            int backward = 0;
            for (int e = 0; e < from.Length; e++) if (column[to[e]] < column[from[e]]) backward++;
            if (backward > 0) result.warnings.Add($"{backward} prerequisite link(s) point right-to-left.");
        }
    }

    public static List<string> Validate(IEnumerable<TreeLayoutNode> nodes, IList<TreeLayoutRegion> regions,
        TreeLayoutSettings settings, IReadOnlyDictionary<string, TreeLayoutPoint> positions)
    {
        var errors = new List<string>();
        var list = nodes.ToList();
        float halfWidth = settings.nodeWidth * 0.5f;
        float halfHeight = settings.nodeHeight * 0.5f;
        foreach (var node in list)
        {
            if (!positions.TryGetValue(node.id, out var point))
            {
                errors.Add($"'{node.id}' has no position.");
                continue;
            }
            var region = regions.FirstOrDefault(candidate => candidate.Contains(node.age));
            if (region != null && (point.x - halfWidth < region.xMin || point.x + halfWidth > region.xMax))
                errors.Add($"'{node.id}' extends outside its mural region.");
            if (point.y + halfHeight > 0 || point.y - halfHeight < -settings.height)
                errors.Add($"'{node.id}' extends outside the mural height.");
        }

        var placed = list.Where(node => positions.ContainsKey(node.id)).ToList();
        for (int i = 0; i < placed.Count; i++)
            for (int j = i + 1; j < placed.Count; j++)
            {
                var a = positions[placed[i].id];
                var b = positions[placed[j].id];
                if (Math.Abs(a.x - b.x) < settings.nodeWidth && Math.Abs(a.y - b.y) < settings.nodeHeight)
                    errors.Add($"'{placed[i].id}' overlaps '{placed[j].id}'.");
            }
        return errors;
    }
}
