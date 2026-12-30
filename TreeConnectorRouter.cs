using System;
using System.Collections.Generic;

/// <summary>Node rectangle in layout space (y grows upward, so rows further down are more negative).</summary>
public struct TreeConnectorNode
{
    public float x, y, halfWidth, halfHeight;
    public float Left => x - halfWidth;
    public float Right => x + halfWidth;
}

public struct TreeConnectorLink
{
    public int from, to;
}

public struct TreeConnectorPoint
{
    public float x, y;
    public TreeConnectorPoint(float x, float y) { this.x = x; this.y = y; }
}

public sealed class TreeConnectorPath
{
    public int from, to;
    public readonly List<TreeConnectorPoint> points = new List<TreeConnectorPoint>(6);
}

/// <summary>
/// Orthogonal routes from the right edge of each prerequisite to the left edge of its dependent.
/// Vertical runs stay in the node-free channels between columns; long horizontal runs stay in the free
/// space between rows. Links that share a prerequisite share its trunk, which forms the junction.
/// </summary>
public static class TreeConnectorRouter
{
    private const float Clearance = 9f;
    private const float LaneStep = 9f;

    private sealed class Run
    {
        public int key;
        public float low, high;
        public int slot;
        // Heights at which horizontal pieces join this run from the left and from the right.
        public readonly List<float> leftJoins = new List<float>(), rightJoins = new List<float>();
    }

    private sealed class Channel
    {
        public float left, right;
        public readonly Dictionary<int, Run> runs = new Dictionary<int, Run>();
        public int slots = 1;
    }

    private sealed class Plan
    {
        public TreeConnectorLink link;
        public int first, second;
        public float corridor;
    }

    private struct Corridor
    {
        public float y, xMin, xMax;
        public int source;
    }

    public static List<TreeConnectorPath> Route(IReadOnlyList<TreeConnectorNode> nodes, IReadOnlyList<TreeConnectorLink> links)
    {
        var channels = BuildChannels(nodes);
        var routes = new List<Plan>();
        foreach (var link in links)
            if (link.from != link.to && link.from >= 0 && link.to >= 0 && link.from < nodes.Count && link.to < nodes.Count)
                routes.Add(new Plan { link = link });
        // Short links claim the direct corridors first; the order is otherwise stable.
        routes.Sort((a, b) =>
        {
            float spanA = Math.Abs(nodes[a.link.to].x - nodes[a.link.from].x), spanB = Math.Abs(nodes[b.link.to].x - nodes[b.link.from].x);
            int order = spanA.CompareTo(spanB);
            if (order != 0) return order;
            order = a.link.from.CompareTo(b.link.from);
            return order != 0 ? order : a.link.to.CompareTo(b.link.to);
        });

        var corridors = new List<Corridor>();
        foreach (var route in routes)
        {
            var a = nodes[route.link.from];
            var b = nodes[route.link.to];
            route.first = ChannelAfter(channels, a.Right);
            route.second = ChannelBefore(channels, b.Left);
            route.corridor = b.y;
            if (route.first != route.second)
                route.corridor = ChooseCorridor(nodes, channels, corridors, route, a, b);
            bool direct = route.first == route.second;
            var trunk = AddRun(channels[route.first], route.link.from * 2, a.y, route.corridor);
            trunk.leftJoins.Add(a.y);
            bool backward = route.second < route.first;
            (backward ? trunk.leftJoins : trunk.rightJoins).Add(route.corridor);
            if (direct) continue;
            var entry = AddRun(channels[route.second], route.link.to * 2 + 1, route.corridor, b.y);
            (backward ? entry.rightJoins : entry.leftJoins).Add(route.corridor);
            entry.rightJoins.Add(b.y);
        }
        foreach (var channel in channels) AssignSlots(channel);

        var result = new List<TreeConnectorPath>(routes.Count);
        foreach (var route in routes)
        {
            var a = nodes[route.link.from];
            var b = nodes[route.link.to];
            float x1 = SlotX(channels[route.first], route.link.from * 2);
            var path = new TreeConnectorPath { from = route.link.from, to = route.link.to };
            Add(path, a.Right, a.y);
            Add(path, x1, a.y);
            Add(path, x1, route.corridor);
            if (route.first != route.second)
            {
                float x2 = SlotX(channels[route.second], route.link.to * 2 + 1);
                Add(path, x2, route.corridor);
                Add(path, x2, b.y);
            }
            Add(path, b.Left, b.y);
            result.Add(path);
        }
        return result;
    }

    private static void Add(TreeConnectorPath path, float x, float y)
    {
        var points = path.points;
        int count = points.Count;
        if (count > 0 && Math.Abs(points[count - 1].x - x) < 0.01f && Math.Abs(points[count - 1].y - y) < 0.01f) return;
        if (count > 1)
        {
            var p = points[count - 2];
            var q = points[count - 1];
            bool vertical = Math.Abs(p.x - q.x) < 0.01f && Math.Abs(q.x - x) < 0.01f;
            bool horizontal = Math.Abs(p.y - q.y) < 0.01f && Math.Abs(q.y - y) < 0.01f;
            if (vertical || horizontal)
            {
                points[count - 1] = new TreeConnectorPoint(x, y);
                return;
            }
        }
        points.Add(new TreeConnectorPoint(x, y));
    }

    private static List<Channel> BuildChannels(IReadOnlyList<TreeConnectorNode> nodes)
    {
        var spans = new List<(float left, float right)>();
        foreach (var node in nodes) spans.Add((node.Left, node.Right));
        spans.Sort((a, b) => a.left.CompareTo(b.left));
        var channels = new List<Channel>();
        if (spans.Count == 0) return channels;
        float right = spans[0].left;
        channels.Add(new Channel { left = right - 40f, right = right });
        foreach (var span in spans)
        {
            if (span.left > right + 1f) channels.Add(new Channel { left = right, right = span.left });
            right = Math.Max(right, span.right);
        }
        channels.Add(new Channel { left = right, right = right + 40f });
        return channels;
    }

    private static int ChannelAfter(List<Channel> channels, float x)
    {
        for (int i = 0; i < channels.Count; i++) if (channels[i].left >= x - 1f) return i;
        return channels.Count - 1;
    }

    private static int ChannelBefore(List<Channel> channels, float x)
    {
        for (int i = channels.Count - 1; i >= 0; i--) if (channels[i].right <= x + 1f) return i;
        return 0;
    }

    private static float ChooseCorridor(IReadOnlyList<TreeConnectorNode> nodes, List<Channel> channels, List<Corridor> taken,
        Plan route, TreeConnectorNode a, TreeConnectorNode b)
    {
        var first = channels[route.first];
        var second = channels[route.second];
        float xMin = Math.Min(first.left, second.left), xMax = Math.Max(first.right, second.right);
        var blocked = new List<(float low, float high)>();
        foreach (var node in nodes)
            if (node.Right > xMin + 1f && node.Left < xMax - 1f)
                blocked.Add((node.y - node.halfHeight - Clearance, node.y + node.halfHeight + Clearance));

        // Candidates: straight out of the prerequisite, straight into the dependent, and lanes just
        // outside every obstacle in the way.
        var candidates = new List<float> { b.y, a.y };
        foreach (var span in blocked) { candidates.Add(span.low); candidates.Add(span.high); }
        float bestY = b.y, bestCost = float.MaxValue;
        foreach (float candidate in candidates)
            for (int step = 0; step < 13; step++)
            {
                float y = candidate + ((step & 1) == 1 ? 1 : -1) * ((step + 1) / 2) * LaneStep;
                float cost = Math.Abs(a.y - y) + Math.Abs(y - b.y) + step * 3f;
                if (Math.Abs(y - a.y) > 0.01f) cost += 14f;
                if (Math.Abs(y - b.y) > 0.01f) cost += 14f;
                if (cost >= bestCost) continue;
                bool free = true;
                foreach (var span in blocked) if (y > span.low + 0.01f && y < span.high - 0.01f) { free = false; break; }
                if (!free) continue;
                foreach (var other in taken)
                    if (other.source != route.link.from && Math.Abs(other.y - y) < LaneStep - 0.5f && other.xMin < xMax && other.xMax > xMin) { free = false; break; }
                if (!free) continue;
                bestCost = cost;
                bestY = y;
            }
        taken.Add(new Corridor { y = bestY, xMin = xMin, xMax = xMax, source = route.link.from });
        return bestY;
    }

    private static Run AddRun(Channel channel, int key, float y0, float y1)
    {
        float low = Math.Min(y0, y1), high = Math.Max(y0, y1);
        if (channel.runs.TryGetValue(key, out var run))
        {
            run.low = Math.Min(run.low, low);
            run.high = Math.Max(run.high, high);
        }
        else channel.runs[key] = run = new Run { key = key, low = low, high = high };
        return run;
    }

    // Vertical runs whose spans do not touch share a slot, so narrow channels stay readable.
    private static void AssignSlots(Channel channel)
    {
        var ordered = new List<Run>();
        foreach (var run in channel.runs.Values) ordered.Add(run);
        ordered.Sort((a, b) => a.low != b.low ? a.low.CompareTo(b.low) : a.key.CompareTo(b.key));
        var ends = new List<float>();
        foreach (var run in ordered)
        {
            int slot = ends.FindIndex(end => end < run.low - 6f);
            if (slot < 0) { slot = ends.Count; ends.Add(run.high); }
            else ends[slot] = run.high;
            run.slot = slot;
        }
        channel.slots = Math.Max(1, ends.Count);

        // Order the slots so joins neither lie on top of each other nor cross more runs than needed.
        bool improved = channel.slots > 1;
        for (int pass = 0; improved && pass < 12; pass++)
        {
            improved = false;
            for (int i = 0; i < channel.slots - 1; i++)
                for (int j = i + 1; j < channel.slots; j++)
                {
                    int before = Conflicts(ordered);
                    SwapSlots(ordered, i, j);
                    if (Conflicts(ordered) < before) improved = true;
                    else SwapSlots(ordered, i, j);
                }
        }
    }

    private static void SwapSlots(List<Run> runs, int a, int b)
    {
        foreach (var run in runs) run.slot = run.slot == a ? b : run.slot == b ? a : run.slot;
    }

    private static int Conflicts(List<Run> runs)
    {
        int total = 0;
        foreach (var run in runs)
            foreach (var other in runs)
            {
                if (run == other) continue;
                if (other.slot < run.slot)
                    foreach (float y in run.leftJoins)
                    {
                        if (y > other.low + 1f && y < other.high - 1f) total++;
                        foreach (float join in other.rightJoins) if (Math.Abs(join - y) < 4f) total += 6;
                    }
                else if (other.slot > run.slot)
                    foreach (float y in run.rightJoins)
                        if (y > other.low + 1f && y < other.high - 1f) total++;
            }
        return total;
    }

    private static float SlotX(Channel channel, int key)
    {
        int slot = channel.runs.TryGetValue(key, out var run) ? run.slot : 0;
        float width = channel.right - channel.left;
        float step = Math.Min(16f, width / (channel.slots + 1f));
        return (channel.left + channel.right) * 0.5f + (slot - (channel.slots - 1) * 0.5f) * step;
    }
}
