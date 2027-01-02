using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>What a great building of a city looks like on the map. Ordinary buildings are not shown.</summary>
public enum CityLandmark
{
    None,
    Temple,
    Palace,
    Market
}

/// <summary>A piece of land along a street, big enough for one house.</summary>
public sealed class CityPlot
{
    public Vector2 place;
    public Vector2 along;       // direction of the street in front of it
    public float width, depth;
    public float distance;      // from the market, plots close to it are built on first

    internal bool Meets(CityPlot other)
    {
        float reach = (width + depth + other.width + other.depth) * .5f;
        return (other.place - place).sqrMagnitude < reach * reach && !Apart(this, other) && !Apart(other, this);
    }

    private static bool Apart(CityPlot a, CityPlot b)
    {
        var away = b.place - a.place;
        var deep = new Vector2(-a.along.y, a.along.x);
        float wide = Mathf.Abs(Vector2.Dot(b.along, a.along)) * b.width * .5f + Mathf.Abs(Vector2.Dot(b.along, deep)) * b.depth * .5f;
        float tall = Mathf.Abs(Vector2.Dot(b.along, deep)) * b.width * .5f + Mathf.Abs(Vector2.Dot(b.along, a.along)) * b.depth * .5f;
        return Mathf.Abs(Vector2.Dot(away, a.along)) >= wide + a.width * .5f || Mathf.Abs(Vector2.Dot(away, deep)) >= tall + a.depth * .5f;
    }

    internal Vector2 Corner(int index)
    {
        var deep = new Vector2(-along.y, along.x);
        return place + along * (index == 0 || index == 3 ? -.5f : .5f) * width + deep * (index < 2 ? -.5f : .5f) * depth;
    }
}

/// <summary>The pieces of a wall around a city. Seen along them, the country is on the left.</summary>
public sealed class CityRing
{
    public readonly List<CityPlot> walls = new List<CityPlot>();
    public readonly List<CityPlot> towers = new List<CityPlot>();
    public readonly List<CityPlot> gates = new List<CityPlot>();
    public readonly List<Vector2> corners = new List<Vector2>();
    /// <summary>Middle of the moat, empty without one.</summary>
    public List<Vector2> moat = new List<Vector2>();
    /// <summary>How far from the market each street goes. Without a gate it ends at the wall.</summary>
    public float[] ends;
    internal bool few;

    /// <summary>Whether a place is inside the walls.</summary>
    internal bool Holds(Vector2 place)
    {
        for (int i = 0; i < corners.Count; i++)
        {
            Vector2 side = corners[(i + 1) % corners.Count] - corners[i], from = place - corners[i];
            if (side.x * from.y - side.y * from.x < 0f) return false;
        }
        return true;
    }

    internal bool Meets(CityPlot plot)
    {
        foreach (var point in moat)
        {
            var from = point - plot.place;
            if (Mathf.Abs(Vector2.Dot(from, plot.along)) < plot.width * .5f + CityPlan.Ditch && Mathf.Abs(from.x * plot.along.y - from.y * plot.along.x) < plot.depth * .5f + CityPlan.Ditch) return true;
        }
        foreach (var wall in walls) if (plot.Meets(wall)) return true;
        foreach (var tower in towers) if (plot.Meets(tower)) return true;
        foreach (var gate in gates) if (plot.Meets(gate)) return true;
        return false;
    }

    /// <summary>A line around the walls at some distance. It stops in front of every gate.</summary>
    internal List<Vector2> Around(float away, float step)
    {
        var line = new List<Vector2>();
        for (int i = 0; i < corners.Count; i++)
        {
            Vector2 from = Outside(i, away), to = Outside((i + 1) % corners.Count, away);
            int count = Mathf.CeilToInt(Vector2.Distance(from, to) / step);
            for (int p = 0; p < count; p++)
            {
                var point = Vector2.Lerp(from, to, p / (float)count);
                bool open = true;
                foreach (var gate in gates) open &= Mathf.Abs(Vector2.Dot(point - gate.place, gate.along)) > gate.width * .42f || (point - gate.place).sqrMagnitude > away * away * 3f;
                if (open) line.Add(point);
            }
        }
        return line;
    }

    private Vector2 Outside(int corner, float away)
    {
        var at = corners[corner];
        var before = (at - corners[(corner + corners.Count - 1) % corners.Count]).normalized;
        var after = (corners[(corner + 1) % corners.Count] - at).normalized;
        var out1 = new Vector2(before.y, -before.x);
        var out2 = new Vector2(after.y, -after.x);
        return at + (out1 + out2) * (away / (1f + Vector2.Dot(out1, out2)));
    }
}

/// <summary>
/// The streets and building land of a city on one tile, always the same for the same seed. All distances are in tile radii,
/// so a bigger map gives a bigger city. Nothing here knows about eras or cultures: when those change, the streets stay.
/// </summary>
public sealed class CityPlan
{
    /// <summary>Side of an average house.</summary>
    public const float House = .108f;
    public const float Market = .125f;
    /// <summary>Half the width of a moat with its banks.</summary>
    public const float Ditch = .045f;
    private const float Street = .022f;
    private const float Side = .866f;       // from the middle of a tile to its side
    private static readonly float[] Rings = { .28f, .56f };

    public readonly List<List<Vector2>> streets = new List<List<Vector2>>();
    public readonly List<CityPlot> plots = new List<CityPlot>();
    /// <summary>Places for the great buildings, between the streets that leave the market.</summary>
    public readonly List<CityPlot> sites = new List<CityPlot>();

    private readonly System.Random random;
    private readonly int seed;

    public CityPlan(int seed)
    {
        this.seed = seed;
        random = new System.Random(seed);
        LayStreets();
        for (int i = 0; i < streets.Count; i++) LayPlots(streets[i]);
        FillYards();
        plots.Sort((a, b) => a.distance.CompareTo(b.distance));
    }

    /// <summary>How many houses stand in a city of this size.</summary>
    public static int Houses(int level) => 3 + Mathf.RoundToInt(2.6f * Mathf.Max(1, level));

    /// <summary>Grand houses stand around the market of a big city, cottages at its edge and in villages.</summary>
    public static CityVisualSize Style(int index, int houses)
    {
        float away = index / (float)Mathf.Max(1, houses);
        if (houses < 16) return CityVisualSize.Village;
        if (houses < 30) return away < .6f ? CityVisualSize.Town : CityVisualSize.Village;
        return away < .45f ? CityVisualSize.City : away < .8f ? CityVisualSize.Town : CityVisualSize.Village;
    }

    // ---- walls ----

    private static readonly float[] Reaches = { .45f, .665f, .87f };

    /// <summary>
    /// A wall around the houses of a city of this size. It only ever has one of three sizes, so that it does not move every time
    /// the city grows; what does not fit stands outside as a suburb. Streets leave through gates.
    /// </summary>
    /// <param name="inside">Everything closer to the market than this has to be inside.</param>
    /// <param name="square">Four straight sides, as in East Asia.</param>
    /// <param name="spare">Room that has to stay free outside the wall, for a moat or big towers.</param>
    public CityRing Ring(int houses, float inside, bool square, float gate, float tower, float thick, float spare)
    {
        var far = new List<float>();
        for (int i = 0; i < houses && i < plots.Count; i++) far.Add(plots[i].place.magnitude);
        far.Sort();
        float reach = Mathf.Max(inside, far.Count > 0 ? far[(far.Count - 1) * 9 / 10] + House * .7f : 0f);
        int size = 0;
        while (size < Reaches.Length - 1 && Reaches[size] * .95f < reach) size++;
        var ring = new CityRing { few = size == 0, ends = new float[streets.Count] };
        for (int i = 0; i < ring.ends.Length; i++) ring.ends[i] = float.MaxValue;
        var corners = square ? SquareCorners(size, spare) : RoundCorners(Reaches[size], gate + tower + House, spare);
        ring.corners.AddRange(corners);
        for (int i = 0; i < corners.Count; i++) LaySide(ring, corners[i], corners[(i + 1) % corners.Count], gate, tower, thick, square);
        for (int i = 0; i < corners.Count; i++)
        {
            // A tower looks away from both walls that meet at it.
            var along = (corners[(i + 1) % corners.Count] - corners[i]).normalized + (corners[i] - corners[(i + corners.Count - 1) % corners.Count]).normalized;
            ring.towers.Add(new CityPlot { place = corners[i], along = -along.normalized, width = tower, depth = tower });
        }
        return ring;
    }

    private static float EdgeOfTile(Vector2 direction)
    {
        float most = 0f;
        for (int axis = 0; axis < 3; axis++) most = Mathf.Max(most, Mathf.Abs(direction.x * Mathf.Cos(axis * Mathf.PI / 3f) + direction.y * Mathf.Sin(axis * Mathf.PI / 3f)));
        return Side / most;
    }

    private List<Vector2> SquareCorners(int size, float spare)
    {
        var corners = new List<Vector2>();
        float far = size == 0 ? .5f : .87f;
        for (int i = 0; i < 4; i++)
        {
            // Turned like this all four corners are equally far from the sides of the tile.
            float angle = Mathf.PI * (i * .5f + 1f / 12f);
            var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            corners.Add(direction * Mathf.Min(far, EdgeOfTile(direction) * .975f - spare));
        }
        return corners;
    }

    private List<Vector2> RoundCorners(float reach, float side, float spare)
    {
        // The corners lie between the streets, so that every street meets a straight piece of wall with room for its gate.
        var exits = new List<float>();
        for (int i = 0; i < sites.Count; i++)
        {
            var street = streets[i];
            int at = 0;
            while (at < street.Count - 1 && street[at].magnitude < reach * .96f) at++;
            exits.Add(Mathf.Atan2(street[at].y, street[at].x));
        }
        exits.Sort();
        var corners = new List<Vector2>();
        for (int i = 0; i < exits.Count; i++)
        {
            float from = exits[i], to = i + 1 < exits.Count ? exits[i + 1] : exits[0] + Mathf.PI * 2f;
            int count = Mathf.Clamp(Mathf.FloorToInt((to - from) * reach / (side * 1.08f)), 1, 3);
            for (int c = 0; c < count; c++)
            {
                float angle = Mathf.Lerp(from, to, (c + .5f) / count);
                var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                float uneven = 1f + .03f * Mathf.Sin(angle * 5f + reach * 40f);
                corners.Add(direction * Mathf.Min(reach * uneven, EdgeOfTile(direction) * .975f - spare));
            }
        }
        return corners;
    }

    private void LaySide(CityRing ring, Vector2 from, Vector2 to, float gate, float tower, float thick, bool square)
    {
        float length = Vector2.Distance(from, to);
        var along = (to - from) / length;
        // Where streets go through this side.
        var stops = new List<(float at, float half)> { (0f, tower * .5f) };
        float room = (gate + tower) * .5f + House * .5f, last = -1f;
        var exits = new List<(float at, int street)>();
        for (int i = 0; i < sites.Count; i++)
        {
            var street = streets[i];
            for (int p = 1; p < street.Count; p++)
            {
                if (!Crosses(street[p - 1], street[p], from, to, out float at)) continue;
                ring.ends[i] = (from + (to - from) * at).magnitude;
                // A village does not need a gate for every path.
                if (ring.few && i % 2 == 1) continue;
                exits.Add((at * length, i));
            }
        }
        exits.Sort((a, b) => a.at.CompareTo(b.at));
        foreach (var (exit, street) in exits)
        {
            if (length < room * 2f) break;
            float at = Mathf.Clamp(exit, room, length - room);
            if (Mathf.Abs(at - exit) > gate * .5f || last >= 0f && at - last < gate * 2f) continue;
            last = at;
            ring.ends[street] = float.MaxValue;
            stops.Add((at, gate * .5f));
            ring.gates.Add(new CityPlot { place = from + along * at, along = -along, width = gate, depth = tower });
        }
        stops.Add((length, tower * .5f));

        // Long sides get more towers.
        for (int i = stops.Count - 1; i > 0; i--)
        {
            float gap = stops[i].at - stops[i - 1].at;
            int more = Mathf.FloorToInt(gap / (House * (square ? 4.6f : 6f)));
            for (int m = more; m > 0; m--)
            {
                float at = stops[i - 1].at + gap * m / (more + 1);
                stops.Insert(i, (at, tower * .5f));
                ring.towers.Add(new CityPlot { place = from + along * at, along = -along, width = tower, depth = tower });
            }
        }
        stops.Sort((a, b) => a.at.CompareTo(b.at));
        for (int i = 1; i < stops.Count; i++)
        {
            float start = stops[i - 1].at + stops[i - 1].half * .8f, end = stops[i].at - stops[i].half * .8f;
            if (end - start < House * .15f) continue;
            int count = Mathf.Max(1, Mathf.RoundToInt((end - start) / (House * CityWallKit.Length)));
            float width = (end - start) / count;
            for (int w = 0; w < count; w++) ring.walls.Add(new CityPlot { place = from + along * (start + width * (w + .5f)), along = -along, width = width, depth = thick });
        }
    }

    private static bool Crosses(Vector2 a, Vector2 b, Vector2 c, Vector2 d, out float at)
    {
        var one = b - a;
        var two = d - c;
        float turn = one.x * two.y - one.y * two.x;
        at = 0f;
        if (Mathf.Abs(turn) < 1e-9f) return false;
        var gap = c - a;
        float first = (gap.x * two.y - gap.y * two.x) / turn;
        at = (gap.x * one.y - gap.y * one.x) / turn;
        return first >= 0f && first < 1f && at >= 0f && at <= 1f;
    }

    private float Roll(float from, float to) => Mathf.Lerp(from, to, (float)random.NextDouble());

    internal static bool OnTile(Vector2 p, float edge)
    {
        for (int axis = 0; axis < 3; axis++)
        {
            float angle = axis * Mathf.PI / 3f;
            if (Mathf.Abs(p.x * Mathf.Cos(angle) + p.y * Mathf.Sin(angle)) > Side * edge) return false;
        }
        return true;
    }

    private void LayStreets()
    {
        int count = random.Next(5, 7);
        float turn = Roll(0f, Mathf.PI * 2f);
        for (int i = 0; i < count; i++)
        {
            float angle = turn + (i + Roll(-.14f, .14f)) * Mathf.PI * 2f / count;
            float next = turn + (i + 1) * Mathf.PI * 2f / count;
            float bend = Roll(-.3f, .3f);
            var street = new List<Vector2>();
            for (float far = Market * .8f; far < 1f; far += .02f)
            {
                float at = angle + bend * far * far;
                var point = new Vector2(Mathf.Cos(at), Mathf.Sin(at)) * far;
                if (!OnTile(point, .97f)) break;
                street.Add(point);
            }
            streets.Add(street);

            float middle = (angle + next) * .5f;
            var outward = new Vector2(Mathf.Cos(middle), Mathf.Sin(middle));
            sites.Add(new CityPlot { place = outward, along = new Vector2(-outward.y, outward.x) });
        }
        foreach (float ring in Rings)
        {
            float wave = Roll(0f, 6.28f), wobble = Roll(.008f, .022f);
            int steps = Mathf.CeilToInt(ring * Mathf.PI * 2f / .02f);
            var street = new List<Vector2>();
            for (int i = 0; i <= steps; i++)
            {
                float angle = i * Mathf.PI * 2f / steps;
                float far = ring + wobble * Mathf.Sin(angle * 3f + wave);
                street.Add(new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * far);
            }
            streets.Add(street);
        }
    }

    private void LayPlots(List<Vector2> street)
    {
        for (int side = -1; side <= 1; side += 2)
        {
            int i = 1;
            while (i < street.Count - 1)
            {
                var along = (street[i + 1] - street[i - 1]).normalized;
                var plot = new CityPlot { width = House * Roll(.92f, 1.5f), depth = House * Roll(.86f, 1.06f) };
                float back = Street + plot.depth * .5f + Roll(.003f, .01f);
                // The house looks at its street, a little askew like all old houses.
                float askew = Roll(-.06f, .06f);
                plot.along = new Vector2(along.x - along.y * askew, along.y + along.x * askew).normalized * side;
                plot.place = street[i] + new Vector2(-along.y, along.x) * (back * side);
                plot.distance = plot.place.magnitude + Roll(0f, .09f);
                if (Free(plot))
                {
                    plots.Add(plot);
                    i += Mathf.Max(1, Mathf.FloorToInt(plot.width / .02f));
                }
                else i++;
            }
        }
    }

    /// <summary>Houses behind the houses, wherever there is room left.</summary>
    private void FillYards()
    {
        for (int i = 0; i < 700; i++)
        {
            float angle = Roll(0f, Mathf.PI * 2f), far = Mathf.Sqrt(Roll(.03f, .8f)), turned = angle + Roll(-.25f, .25f);
            var plot = new CityPlot
            {
                place = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * far, along = new Vector2(-Mathf.Sin(turned), Mathf.Cos(turned)),
                width = House * Roll(.92f, 1.35f), depth = House * Roll(.85f, 1.05f), distance = far + Roll(.06f, .16f)
            };
            if (Free(plot)) plots.Add(plot);
        }
    }

    /// <summary>Walls take land away, so inside them people build closer together: smaller houses wherever one still fits.</summary>
    public List<CityPlot> Crowd(CityRing ring, List<CityPlot> taken)
    {
        var dice = new System.Random(seed ^ 0x51ED);
        var added = new List<CityPlot>();
        for (int i = 0; i < 4200; i++)
        {
            float angle = (float)dice.NextDouble() * Mathf.PI * 2f, far = Mathf.Sqrt(Mathf.Lerp(.03f, .75f, (float)dice.NextDouble()));
            float turned = angle + ((float)dice.NextDouble() - .5f) * .5f + (i % 3 == 2 ? Mathf.PI * .5f : 0f);
            float size = House * Mathf.Lerp(1f, .72f, i / 3000f);
            var plot = new CityPlot
            {
                place = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * far, along = new Vector2(-Mathf.Sin(turned), Mathf.Cos(turned)),
                width = size * Mathf.Lerp(.95f, 1.25f, (float)dice.NextDouble()), depth = size, distance = far
            };
            if (!ring.Holds(plot.place) || ring.Meets(plot) || taken.Exists(plot.Meets) || added.Exists(plot.Meets) || !Clear(plot)) continue;
            added.Add(plot);
        }
        added.Sort((a, b) => a.distance.CompareTo(b.distance));
        return added;
    }

    private bool Free(CityPlot plot)
    {
        if (!Clear(plot)) return false;
        foreach (var other in plots)
        {
            if (plot.Meets(other)) return false;
        }
        return true;
    }

    /// <summary>On the tile, and neither on a street nor on the market.</summary>
    private bool Clear(CityPlot plot)
    {
        for (int i = 0; i < 4; i++)
        {
            if (!OnTile(plot.Corner(i), .955f)) return false;
        }
        var deep = new Vector2(-plot.along.y, plot.along.x);
        float clear = Street * .75f, near = plot.width + plot.depth;
        foreach (var street in streets)
        {
            foreach (var point in street)
            {
                var from = point - plot.place;
                if (Mathf.Abs(from.x) > near || Mathf.Abs(from.y) > near) continue;
                if (Mathf.Abs(Vector2.Dot(from, plot.along)) < plot.width * .5f + clear && Mathf.Abs(Vector2.Dot(from, deep)) < plot.depth * .5f + clear) return false;
            }
        }
        return plot.place.magnitude >= Market + plot.depth * .5f;
    }

    /// <summary>The land a great building of this size takes, clear of the other great buildings. Houses in its way have to go.</summary>
    public CityPlot Site(float width, float depth, List<CityPlot> taken)
    {
        CityPlot found = null;
        for (int row = 0; row < 3; row++)
        {
            for (int i = 0; i < sites.Count; i++)
            {
                // Every other site first, so that the first ones do not stand wall to wall.
                int index = i * 2 < sites.Count ? i * 2 : (i * 2 - sites.Count) | 1;
                float back = Market + depth * .5f + .015f + row * .2f;
                found = new CityPlot { place = sites[index].place * back, along = sites[index].along, width = width, depth = depth, distance = back };
                if (OnTile(found.Corner(2), .97f) && OnTile(found.Corner(3), .97f) && !taken.Exists(found.Meets)) return found;
            }
        }
        return found;
    }
}
