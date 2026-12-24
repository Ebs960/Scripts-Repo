using System;
using System.Collections.Generic;
using System.Linq;

// Engine-independent research tree layout. Coordinates match TechUI/CultureUI node placement:
// node centers, measured from the panorama's top-left corner, with y growing downward as negative values.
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
    public float horizontalGap = 20f;
    public float verticalGap = 20f;
    public float horizontalPadding = 20f;
    public float verticalPadding = 40f;
    public float height = 1024f;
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

public static class TreeLayoutSolver
{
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
        foreach (var node in byId.Values.Where(node => !orderedRegions.Any(region => region.Contains(node.age))).OrderBy(node => node.id))
            result.errors.Add($"'{node.id}' (age {node.age}) has no mural region.");
        foreach (var node in byId.Values)
            foreach (var prerequisite in node.prerequisites ?? new List<string>())
                if (prerequisite != null && !byId.ContainsKey(prerequisite))
                    result.warnings.Add($"'{node.id}' requires '{prerequisite}', which is not in this tree.");

        int rows = Math.Max(1, (int)Math.Floor((settings.height - 2f * settings.verticalPadding + settings.verticalGap) /
                                               (settings.nodeHeight + settings.verticalGap)));
        float usableHeight = settings.height - 2f * settings.verticalPadding;
        var heightFractionOf = new Dictionary<string, double>(StringComparer.Ordinal);

        foreach (var region in orderedRegions)
        {
            var members = byId.Values.Where(node => region.Contains(node.age)).ToList();
            if (members.Count == 0) continue;
            var memberIds = new HashSet<string>(members.Select(node => node.id), StringComparer.Ordinal);
            List<string> InRegionPrerequisites(TreeLayoutNode node) =>
                (node.prerequisites ?? new List<string>()).Where(id => id != null && memberIds.Contains(id)).Distinct().ToList();

            var levels = new Dictionary<string, int>(StringComparer.Ordinal);
            var visiting = new HashSet<string>(StringComparer.Ordinal);
            int Level(TreeLayoutNode node)
            {
                if (levels.TryGetValue(node.id, out int known)) return known;
                if (!visiting.Add(node.id))
                {
                    result.errors.Add($"Prerequisite cycle through '{node.id}'.");
                    return 0;
                }
                int level = 0;
                foreach (var prerequisite in InRegionPrerequisites(node))
                    level = Math.Max(level, Level(byId[prerequisite]) + 1);
                visiting.Remove(node.id);
                levels[node.id] = level;
                return level;
            }

            var order = members.OrderBy(Level).ThenBy(node => node.age).ThenBy(node => node.cost)
                .ThenBy(node => node.id, StringComparer.Ordinal).ToList();
            int depth = order.Max(Level) + 1;
            float innerWidth = region.xMax - region.xMin - 2f * settings.horizontalPadding;
            int columns = Math.Max(1, (int)Math.Floor((innerWidth + settings.horizontalGap) / (settings.nodeWidth + settings.horizontalGap)));
            string label = $"ages {region.startAge}-{region.endAge}";
            if (members.Count > columns * rows)
            {
                result.errors.Add($"Region {label} holds {members.Count} nodes but fits only {columns * rows} ({columns}x{rows}).");
                columns = (int)Math.Ceiling(members.Count / (double)rows);
            }

            ColumnAssignment best = null;
            for (int capacity = (int)Math.Ceiling(members.Count / (double)columns); capacity <= rows; capacity++)
            {
                var candidate = AssignColumns(order, columns, capacity, depth, Level, InRegionPrerequisites);
                if (best == null || candidate.backward < best.backward ||
                    (candidate.backward == best.backward && candidate.stacked < best.stacked))
                    best = candidate;
                if (best.backward == 0 && best.stacked == 0) break;
            }
            var columnOf = best.columnOf;
            if (best.backward > 0)
                result.warnings.Add($"Region {label}: {best.backward} prerequisite link(s) point right-to-left.");
            if (best.stacked > 0)
                result.warnings.Add($"Region {label}: prerequisite chain depth {depth} exceeds {columns} columns; " +
                                    $"{best.stacked} link(s) share a column.");

            var usedColumns = columnOf.Values.Distinct().OrderBy(column => column).ToList();
            float left = region.xMin + settings.horizontalPadding + settings.nodeWidth * 0.5f;
            float right = region.xMax - settings.horizontalPadding - settings.nodeWidth * 0.5f;
            int orderIndex = 0;
            var orderRank = order.ToDictionary(node => node.id, _ => orderIndex++, StringComparer.Ordinal);
            for (int index = 0; index < usedColumns.Count; index++)
            {
                float x = usedColumns.Count == 1 ? (left + right) * 0.5f : left + (right - left) * index / (usedColumns.Count - 1);
                var columnNodes = order.Where(node => columnOf[node.id] == usedColumns[index]).ToList();
                var ordered = OrderColumn(columnNodes, heightFractionOf, orderRank);
                for (int i = 0; i < ordered.Count; i++)
                {
                    double fraction = (i + 0.5) / ordered.Count;
                    heightFractionOf[ordered[i].id] = fraction;
                    float y = -(settings.verticalPadding + (float)fraction * usableHeight);
                    result.positions[ordered[i].id] = new TreeLayoutPoint(x, y);
                }
            }
        }

        result.errors.AddRange(Validate(byId.Values, orderedRegions, settings, result.positions));
        return result;
    }

    private sealed class ColumnAssignment
    {
        public readonly Dictionary<string, int> columnOf = new Dictionary<string, int>(StringComparer.Ordinal);
        public int backward;
        public int stacked;
    }

    // When a region is shallower than its prerequisite chains, levels are compressed proportionally so a
    // prerequisite can share its dependent's column but never sits to its right.
    private static ColumnAssignment AssignColumns(List<TreeLayoutNode> order, int columns, int capacity, int depth,
        Func<TreeLayoutNode, int> level, Func<TreeLayoutNode, List<string>> prerequisites)
    {
        var assignment = new ColumnAssignment();
        var counts = new int[columns];
        bool compressed = depth > columns;
        int Scaled(int value) => compressed ? value * columns / depth : value;
        foreach (var node in order)
        {
            int minimum = Scaled(level(node));
            foreach (var prerequisite in prerequisites(node))
            {
                if (!assignment.columnOf.TryGetValue(prerequisite, out int prerequisiteColumn)) continue;
                bool mustAdvance = !compressed || Scaled(level(node)) > prerequisiteColumn;
                minimum = Math.Max(minimum, prerequisiteColumn + (mustAdvance ? 1 : 0));
            }

            int column = Math.Min(minimum, columns - 1);
            while (column < columns && counts[column] >= capacity) column++;
            if (column >= columns)
            {
                column = Math.Min(minimum, columns - 1);
                while (column > 0 && counts[column] >= capacity) column--;
            }

            assignment.columnOf[node.id] = column;
            counts[column]++;
            foreach (var prerequisite in prerequisites(node))
            {
                if (!assignment.columnOf.TryGetValue(prerequisite, out int prerequisiteColumn)) continue;
                if (prerequisiteColumn > column) assignment.backward++;
                else if (prerequisiteColumn == column) assignment.stacked++;
            }
        }
        return assignment;
    }

    // Barycentric ordering: each node follows the average height of its prerequisites to reduce line crossings.
    private static List<TreeLayoutNode> OrderColumn(List<TreeLayoutNode> columnNodes, Dictionary<string, double> heightFractionOf,
        Dictionary<string, int> orderRank)
    {
        int count = columnNodes.Count;
        var desired = new double[count];
        var indexOf = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < count; i++) indexOf[columnNodes[i].id] = i;
        for (int i = 0; i < count; i++)
        {
            var known = new List<double>();
            foreach (var id in columnNodes[i].prerequisites ?? new List<string>())
            {
                if (id == null) continue;
                if (heightFractionOf.TryGetValue(id, out double fraction)) known.Add(fraction);
                else if (indexOf.TryGetValue(id, out int sameColumn) && sameColumn < i) known.Add(desired[sameColumn] + 1e-6);
            }
            desired[i] = known.Count > 0 ? known.Average() : (i + 0.5) / count;
        }
        return Enumerable.Range(0, count).OrderBy(i => desired[i]).ThenBy(i => orderRank[columnNodes[i].id])
            .Select(i => columnNodes[i]).ToList();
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
