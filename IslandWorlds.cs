using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Land for the two island presets, which have no continents at all.
/// Archipelago is a dozen Hawaiis: a plate drifts over hot spots in the deep sea, and every hot spot leaves a line of
/// volcanoes behind it, the newest the largest and the oldest a mere reef.
/// Islands is several Indonesias: large islands of very different shape stand close together behind a long bow of
/// volcanoes, with a swarm of small ones between them.
/// </summary>
public static class IslandWorlds
{
    public sealed class Group
    {
        public Vector2Int center;
        public int width, height;
    }

    public sealed class Result
    {
        public bool[] land;
        /// <summary>The chain or region a land tile belongs to, or -1.</summary>
        public int[] group;
        public List<Group> groups = new List<Group>();
        /// <summary>Where the volcanoes stand.</summary>
        public List<int> volcanoes = new List<int>();
    }

    private struct Piece { public Vector2 at, axis; public float along, across; public int island, group; }

    private const int Archipelago = 0, Islands = 1;
    private const float RowHeight = 0.8660254f;
    // The outermost row of land turns into shallow water later on. Three tiles between two islands keep a strait open.
    private const int StraitTiles = 3;

    public static bool Covers(int landPreset) => landPreset == Archipelago || landPreset == Islands;

    public static Result Raise(HexGrid grid, NoiseSampler noise, int landPreset, float share, System.Random random)
    {
        // Large maps get larger islands as well as more of them.
        float mapScale = Mathf.Clamp(Mathf.Pow(grid.TileCount / 8280f, 0.25f), 0.85f, 1.45f);
        int layout = random.Next(), wanted = Mathf.RoundToInt(grid.TileCount * share);
        float offset = 300f + (float)random.NextDouble() * 500f, size = 1f;
        Result best = null; int bestMiss = int.MaxValue;
        for (int round = 0; round < 7; round++)
        {
            var maker = new Maker(grid, noise, offset, new System.Random(layout), mapScale, size);
            Result made = maker.Make(landPreset, out int dry);
            int miss = Mathf.Abs(dry - wanted);
            if (miss < bestMiss) { bestMiss = miss; best = made; }
            if (miss < wanted * 0.03f) break;
            size *= Mathf.Clamp(Mathf.Sqrt(wanted / Mathf.Max(1f, dry)), 0.75f, 1.35f);
        }
        return best;
    }

    private sealed class Maker
    {
        private readonly HexGrid grid;
        private readonly NoiseSampler noise;
        private readonly System.Random random;
        private readonly float offset, mapScale, size, width, height;
        private readonly List<Piece> pieces = new List<Piece>();
        private readonly List<Vector2> peaks = new List<Vector2>();
        private int islands, group;

        public Maker(HexGrid grid, NoiseSampler noise, float offset, System.Random random, float mapScale, float size)
        {
            this.grid = grid; this.noise = noise; this.offset = offset; this.random = random; this.mapScale = mapScale; this.size = size;
            width = grid.Width; height = grid.Height * RowHeight;
        }

        private float Between(float from, float to) => from + (to - from) * (float)random.NextDouble();
        private float Side() => random.Next(2) == 0 ? 1f : -1f;
        private static Vector2 Way(float angle) => new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));

        public Result Make(int landPreset, out int dry)
        {
            if (landPreset == Archipelago) LayHotspots(); else LayRegions();
            return Draw(out dry);
        }

        private void Add(Vector2 at, float angle, float along, float across, int island) =>
            pieces.Add(new Piece { at = at, axis = Way(angle), along = Mathf.Max(0.55f, along), across = Mathf.Max(0.55f, across), island = island, group = group });

        // ------------------------------------------------------------ Archipelago

        private void LayHotspots()
        {
            int chains = Mathf.Max(4, Mathf.RoundToInt(grid.TileCount / (820f * mapScale * mapScale)));
            var courses = new float[3];
            for (int i = 0; i < courses.Length; i++) courses[i] = Between(-0.6f, 0.6f) + (random.Next(2) == 0 ? 0f : Mathf.PI);
            var taken = new List<Vector2>();
            for (group = 0; group < chains; group++)
            {
                // Of many possible lines, the one farthest from all others
                List<Vector3> best = null; float bestRoom = float.MinValue;
                for (int t = 0; t < 70; t++)
                {
                    var start = new Vector2(Between(0f, width), Between(0.14f, 0.86f) * height);
                    List<Vector3> line = TrailOf(start, courses[Mathf.Min(2, (int)(start.x / width * 3f))] + Between(-0.3f, 0.3f));
                    float room = 40f;
                    foreach (Vector3 island in line)
                    {
                        room = Mathf.Min(room, Mathf.Min(island.y, height - island.y) - island.z - 3f);
                        foreach (Vector2 other in taken) room = Mathf.Min(room, Distance(other, island) - island.z);
                    }
                    if (room > bestRoom) { bestRoom = room; best = line; }
                }
                for (int i = 0; i < best.Count; i++)
                {
                    var at = new Vector2(best[i].x, best[i].y);
                    Vector2 next = i + 1 < best.Count ? new Vector2(best[i + 1].x, best[i + 1].y) : at + (at - new Vector2(best[i - 1].x, best[i - 1].y));
                    float radius = best[i].z, angle = Mathf.Atan2(next.y - at.y, next.x - at.x);
                    RaiseShield(at, angle, radius);
                    taken.Add(at);
                    if (i > 0 && random.NextDouble() < 0.4)
                    {   // a smaller sister beside the line
                        float little = radius * Between(0.35f, 0.6f);
                        RaiseShield(at + Way(angle + Side() * 1.57f) * (radius + little + StraitTiles + 0.6f), angle, little);
                    }
                }
            }
        }

        // The islands of one hot spot: x and y of the place, z the radius.
        private List<Vector3> TrailOf(Vector2 at, float angle)
        {
            var line = new List<Vector3>();
            float radius = Between(3.1f, 4.5f) * size * mapScale, bend = Between(-0.10f, 0.10f);
            int count = random.Next(6, 9), corner = random.Next(4, 8);
            for (int i = 0; i < count; i++)
            {
                line.Add(new Vector3(at.x, at.y, radius));
                angle += i == corner ? Between(0.5f, 0.9f) * Side() : bend * Between(0.4f, 1.6f);
                float next = Mathf.Max(0.7f, radius * Between(0.64f, 0.86f));
                at += Way(angle) * (radius + next + StraitTiles + Between(0.2f, 1.2f));
                radius = next;
            }
            return line;
        }

        // One to three broad domes that have grown together
        private void RaiseShield(Vector2 at, float angle, float radius)
        {
            int island = islands++, domes = radius > 2.8f ? random.Next(2, 4) : radius > 1.8f ? random.Next(1, 3) : 1;
            for (int d = 0; d < domes; d++)
            {
                float mine = domes == 1 ? radius : radius * (d == 0 ? 0.84f : Between(0.45f, 0.65f));
                Vector2 center = d == 0 ? at : at + Way(Between(0f, 6.28f)) * radius * 0.62f;
                Add(center, angle, mine * Between(1f, 1.2f), mine * Between(0.85f, 1f), island);
                if (mine > 1.5f) peaks.Add(center);
            }
        }

        // ------------------------------------------------------------ Islands

        private void LayRegions()
        {
            int regions = Mathf.Max(3, Mathf.RoundToInt(grid.TileCount / (1800f * mapScale * mapScale)));
            float shift = Between(0f, width);
            for (group = 0; group < regions; group++)
            {
                float s = 23f * mapScale * Between(0.88f, 1.12f);
                var middle = new Vector2(shift + (group + Between(-0.18f, 0.18f)) * width / regions, height * ((group % 2 == 0 ? 0.31f : 0.69f) + Between(-0.05f, 0.05f)));
                LayRegion(middle, Between(-0.45f, 0.45f) + (random.Next(2) == 0 ? 0f : Mathf.PI), Side(), s);
            }
            // Lone islands in the open sea
            for (int i = 0; i < regions; i++)
            {
                float length = Between(1.2f, 3f) * size * mapScale;
                Add(new Vector2(Between(0f, width), Between(0.1f, 0.9f) * height), Between(0f, 6.28f), length, length * Between(0.4f, 0.75f), islands++);
            }
        }

        private void LayRegion(Vector2 middle, float course, float side, float s)
        {
            float big = s * size;
            Vector2 right = Way(course), up = Way(course + 1.5708f * side);
            Vector2 Place(float x, float y) => middle + (right * (x - 0.12f) + up * (y - 0.1f)) * s;
            float Along(float angle) => course + angle * side;

            // The outer bow: Sumatra, Java and the small islands east of them
            Vector2 here = Place(-0.66f, 0.14f);
            float heading = -0.95f;
            float[] lengths = { 0.27f, 0.20f, 0.085f, 0.075f, 0.09f, 0.06f, 0.05f };
            for (int i = 0; i < lengths.Length; i++)
            {
                float length = lengths[i] * big * Between(0.9f, 1.12f), across = length * (i == 0 ? 0.33f : i == 1 ? 0.27f : 0.45f), next = i + 1 < lengths.Length ? lengths[i + 1] * big : 0f;
                float angle = Along(heading);
                Add(here, angle, length, across, islands++);
                if (i < 2) { peaks.Add(here + Way(angle) * length * 0.5f); peaks.Add(here - Way(angle) * length * 0.4f); }
                if (i < 3) peaks.Add(here);
                here += Way(angle) * (length + StraitTiles * 0.5f);
                heading += i == 0 ? 0.75f : 0.15f;
                here += Way(Along(heading)) * (next + StraitTiles * 0.5f + 0.4f);
            }

            // Within: a broad island, one with several arms, and a long one in the far corner with a head of its own
            int island = islands++;
            Add(Place(-0.05f, 0.28f), Along(0.9f), 0.20f * big, 0.15f * big, island);
            peaks.Add(Place(-0.03f, 0.33f));

            island = islands++;
            Vector2 at = Place(0.29f, 0.05f);
            at = Arm(at, Along(1.45f), new[] { 0.1f, 0f, -0.1f }, 0.06f * big, 0.040f * big, side, island);
            Arm(at, Along(0.75f), new[] { -0.4f, -0.3f, 0.3f }, 0.055f * big, 0.032f * big, side, island);
            Arm(Place(0.29f, 0.14f), Along(-0.35f), new[] { -0.2f, 0.3f }, 0.058f * big, 0.034f * big, side, island);

            island = islands++;
            Vector2 papua = Place(0.82f, 0.06f);
            float spine = Along(-0.35f);
            Add(papua, spine, 0.27f * big, 0.125f * big, island);
            Add(papua - Way(spine) * 0.27f * big, spine + 0.6f, 0.085f * big, 0.06f * big, island);
            for (int v = -1; v <= 1; v++) peaks.Add(papua + Way(spine) * (v * 0.13f * big));

            // North of them a cluster of middling islands, like the Philippines, and small ones everywhere
            Vector2 luzon = Place(0.26f, 0.62f);
            float north = Along(1.35f);
            for (int k = 0; k < 6; k++)
            {
                float length = (k == 0 || k == 5 ? 0.11f : Between(0.045f, 0.075f)) * big;
                Add(luzon + Way(north + Between(-0.5f, 0.5f)) * ((k - 2.5f) * 0.12f * s), north + Between(-0.9f, 0.9f), length, length * Between(0.45f, 0.75f), islands++);
            }
            for (int k = 0; k < 16; k++)
            {
                float length = Between(0.018f, 0.045f) * big;
                Add(Place(Between(-0.8f, 1.05f), Between(-0.45f, 0.8f)), Between(0f, 6.28f), length, length * Between(0.5f, 0.9f), islands++);
            }
        }

        private Vector2 Arm(Vector2 at, float angle, float[] turns, float step, float across, float side, int island)
        {
            foreach (float turn in turns)
            {
                angle += turn * side;
                at += Way(angle) * step;
                Add(at, angle, step * 1.15f, across * Between(0.85f, 1.15f), island);
            }
            return at;
        }

        // ------------------------------------------------------------ tiles

        private float Distance(Vector2 a, Vector2 b)
        {
            float dx = Mathf.Abs(a.x - b.x) % width, dy = a.y - b.y;
            dx = Mathf.Min(dx, width - dx);
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        private Vector2 Center(int tile) => new Vector2(tile % grid.Width + (tile / grid.Width % 2) * 0.5f, tile / grid.Width * RowHeight);

        private int TileAt(Vector2 at)
        {
            int row = Mathf.Clamp(Mathf.RoundToInt(at.y / RowHeight), 0, grid.Height - 1), column = Mathf.RoundToInt(at.x - row % 2 * 0.5f);
            return row * grid.Width + (column % grid.Width + grid.Width) % grid.Width;
        }

        private Result Draw(out int dry)
        {
            int count = grid.TileCount;
            var ragged = new float[count]; // coasts swing in and out by up to a third of the island
            for (int i = 0; i < count; i++)
                ragged[i] = 0.75f * (EarthGeology.Field(noise, grid, i, 9f, offset) - 0.5f) + 0.65f * (EarthGeology.Field(noise, grid, i, 4.5f, offset + 130f) - 0.5f);

            var owner = new int[count]; // island a dry tile belongs to, plus one
            var groupOf = new int[count];
            var closed = new bool[count]; // too close to another island
            var tiles = new List<int>();
            var ring = new List<int>();
            var steps = new Dictionary<int, int>();
            dry = 0;
            for (int first = 0; first < pieces.Count;)
            {
                int island = pieces[first].island, last = first;
                while (last < pieces.Count && pieces[last].island == island) last++;
                tiles.Clear();
                for (int p = first; p < last; p++)
                {
                    Piece piece = pieces[p];
                    float reach = Mathf.Max(piece.along, piece.across) * 1.8f + 1f;
                    int top = Mathf.Max(3, Mathf.FloorToInt((piece.at.y - reach) / RowHeight)), bottom = Mathf.Min(grid.Height - 4, Mathf.CeilToInt((piece.at.y + reach) / RowHeight));
                    for (int row = top; row <= bottom; row++)
                    for (int column = Mathf.FloorToInt(piece.at.x - reach); column <= Mathf.CeilToInt(piece.at.x + reach); column++)
                    {
                        int tile = row * grid.Width + (column % grid.Width + grid.Width) % grid.Width;
                        if (owner[tile] != 0 || closed[tile]) continue;
                        var off = new Vector2(column + row % 2 * 0.5f - piece.at.x, row * RowHeight - piece.at.y);
                        float a = Vector2.Dot(off, piece.axis) / piece.along, b = (off.x * piece.axis.y - off.y * piece.axis.x) / piece.across;
                        if (Mathf.Sqrt(a * a + b * b) + ragged[tile] > 1f) continue;
                        owner[tile] = island + 1;
                        groupOf[tile] = piece.group;
                        tiles.Add(tile);
                    }
                }
                dry += tiles.Count;
                // The sea around it stays free.
                ring.Clear(); steps.Clear();
                foreach (int tile in tiles) { ring.Add(tile); steps[tile] = 0; }
                for (int k = 0; k < ring.Count; k++)
                {
                    int at = ring[k], far = steps[at];
                    closed[at] = true;
                    if (far == StraitTiles) continue;
                    foreach (int n in grid.neighbors[at]) if (!steps.ContainsKey(n)) { steps[n] = far + 1; ring.Add(n); }
                }
                first = last;
            }

            var result = new Result { land = new bool[count], group = new int[count] };
            for (int i = 0; i < count; i++) result.group[i] = -1;
            for (int i = 0; i < count; i++)
            {
                if (owner[i] == 0) continue;
                result.land[i] = true;
                result.group[i] = groupOf[i];
                foreach (int n in grid.neighbors[i])
                    if (owner[n] == 0) { result.land[n] = true; if (result.group[n] < 0) result.group[n] = groupOf[i]; }
            }
            foreach (Vector2 peak in peaks) { int tile = TileAt(peak); if (owner[tile] != 0 && !result.volcanoes.Contains(tile)) result.volcanoes.Add(tile); }
            Measure(result);
            return result;
        }

        // Center and extent of every chain, measured across the seam of the map
        private void Measure(Result result)
        {
            for (int g = 0; g < group; g++)
            {
                float sine = 0f, cosine = 0f; int tiles = 0, top = int.MaxValue, bottom = 0;
                for (int i = 0; i < result.group.Length; i++)
                {
                    if (result.group[i] != g) continue;
                    float angle = i % grid.Width / width * Mathf.PI * 2f;
                    sine += Mathf.Sin(angle); cosine += Mathf.Cos(angle); tiles++;
                    top = Mathf.Min(top, i / grid.Width); bottom = Mathf.Max(bottom, i / grid.Width);
                }
                if (tiles == 0) { result.groups.Add(new Group { width = 1, height = 1 }); continue; }
                int middle = (Mathf.RoundToInt(Mathf.Atan2(sine, cosine) / (Mathf.PI * 2f) * grid.Width) + grid.Width) % grid.Width, reach = 0;
                for (int i = 0; i < result.group.Length; i++)
                    if (result.group[i] == g) { int d = Mathf.Abs(i % grid.Width - middle); reach = Mathf.Max(reach, Mathf.Min(d, grid.Width - d)); }
                result.groups.Add(new Group { center = new Vector2Int(middle, (top + bottom) / 2), width = reach * 2 + 1, height = bottom - top + 1 });
            }
        }
    }
}
