using System;
using System.Collections.Generic;
using System.Threading.Tasks;

/// <summary>Coasts, seas and mountains of the planet in the menu.</summary>
public sealed partial class MenuPlanetGlobe
{
    /// <summary>A piece of land: an ellipse on the globe. Pieces of one continent melt into each other, islands do not.</summary>
    private struct Piece { public Vec center, axis; public float along, across, weight; public int continent; public bool island; }
    private struct Volcano { public Vec center; public float reach, height; }

    private readonly List<Piece> pieces = new List<Piece>();
    private readonly List<Volcano> volcanoes = new List<Volcano>();
    private readonly List<(Vec center, float arc)> shallows = new List<(Vec, float)>(); // seas over a drowned shelf

    private float[] field;      // land where it is above zero
    private float[] broad;      // the same without the fine coast, for things that should not follow every bay
    private float[] coast;      // arc to the nearest coast, positive on land
    private float[] margin;     // arc to the nearest coast of the broad shape, softened, positive on land
    private float[] height;     // 0 at the sea to about 1 on the highest crests
    private float[] range;      // 0 to 1, how much a place belongs to a mountain range
    private float[] shelf;      // width of the shallow sea around the land

    // ---------------------------------------------------------------- land

    private void RaiseLand()
    {
        Reseed(1);
        pieces.Clear(); volcanoes.Clear(); shallows.Clear();
        float share = WorldLandShare.OnMenuPlanet(settings.land), all = 4f * MathF.PI * share;
        float gap = 0.05f;
        switch (settings.land)
        {
            case 0: RaiseHotspots(all); break;
            case 1: RaiseMaritimeLands(all); break;
            case 2: RaiseContinents(all * 0.92f, new[] { 1f, 0.8f, 0.62f, 0.5f, 0.34f }, 0.12f); RaiseArcs(4); break;
            case 3: RaiseContinents(all * 0.95f, new[] { 1f, 0.85f, 0.6f }, 0.12f); RaiseArcs(3); break;
            case 4: RaiseContinents(all, new[] { 1f }, 0f); RaiseArcs(2); break;
            default: RaiseContinents(all * 1.05f, new[] { 1f, 0.9f, 0.7f, 0.55f }, 0.02f); RaiseArcs(1); gap = 0.02f; break;
        }
        DrawLand(gap);
        SettleSeaLevel(share);
        Parallel.Invoke(() => coast = DistanceToCoast(field), () => margin = Soften(DistanceToCoast(broad), 0.028f));
    }

    // Continents are strings of rounded pieces with peninsulas at the rim and gulfs bitten into it.
    private void RaiseContinents(float area, float[] sizes, float separation)
    {
        float sum = 0f;
        foreach (float s in sizes) sum += s;
        var centers = new List<(Vec at, float radius)>();
        for (int c = 0; c < sizes.Length; c++)
        {
            float mine = area * sizes[c] / sum * Between(0.9f, 1.1f), radius = MathF.Acos(Math.Max(-0.6f, 1f - mine / (2f * MathF.PI)));
            Vec best = default; float bestRoom = float.MinValue;
            for (int t = 0; t < 60; t++)
            {
                Vec candidate = AnyDirection(sizes.Length == 1 ? 0.35f : 0.8f);
                float room = 9f;
                foreach (var other in centers) room = MathF.Min(room, MathF.Acos(Math.Max(-1f, Math.Min(1f, candidate.Dot(other.at)))) - other.radius - radius);
                room = MathF.Min(room, separation + 0.25f) - 0.25f * MathF.Abs(candidate.y);
                if (room > bestRoom) { bestRoom = room; best = candidate; }
            }
            centers.Add((best, radius));

            // The string of pieces starts at one end and wanders to the other.
            int count = sizes.Length == 1 ? 9 : random.Next(4, 7);
            float size = radius * Between(0.60f, 0.72f) * (sizes.Length == 1 ? 0.8f : 1f), step = size * Between(0.72f, 0.95f);
            Vec heading = Heading(best, Between(0f, 2f * MathF.PI)), at = best;
            Vec back = heading * -1f;
            at = Walk(at, ref back, step * (count - 1) * 0.42f);
            heading = back * -1f;
            var body = new List<Vec>();
            for (int i = 0; i < count; i++)
            {
                float s = size * Between(0.62f, 1.12f);
                pieces.Add(new Piece { center = at, axis = Turn(at, heading, Between(-0.6f, 0.6f)), along = s * Between(1.1f, 1.45f), across = s * Between(0.75f, 1f), weight = 1f, continent = c });
                body.Add(at);
                heading = Turn(at, heading, Between(-0.75f, 0.75f));
                at = Walk(at, ref heading, step * Between(0.8f, 1.15f));
            }
            int rims = sizes.Length == 1 ? 9 : random.Next(5, 8);
            for (int i = 0; i < rims; i++)
            {
                Vec from = body[random.Next(body.Count)], way = Heading(from, Between(0f, 2f * MathF.PI));
                at = Walk(from, ref way, size * (i % 2 == 0 ? Between(0.85f, 1.05f) : Between(0.72f, 0.98f)));
                float length = size * Between(0.36f, 0.66f);
                if (i % 2 == 0)
                {   // a peninsula that bends
                    for (int k = 0; k < 3; k++)
                    {
                        pieces.Add(new Piece { center = at, axis = way, along = length * 0.75f, across = length * Mix(0.42f, 0.22f, k / 2f), weight = 0.85f, continent = c });
                        way = Turn(at, way, Between(-0.5f, 0.5f));
                        at = Walk(at, ref way, length * 0.55f);
                    }
                }
                else // a gulf
                    pieces.Add(new Piece { center = at, axis = Turn(at, way, Between(-0.5f, 0.5f)), along = length * 1.45f, across = length * Between(0.36f, 0.62f), weight = -1.5f, continent = c });
            }
        }
    }

    // Island arcs in front of the continents, like Japan or the Antilles.
    private void RaiseArcs(int count)
    {
        for (int i = 0; i < count; i++)
        {
            Vec at = default; bool free = false;
            for (int t = 0; t < 80 && !free; t++)
            {
                at = AnyDirection(0.75f);
                float nearest = 9f;
                foreach (Piece p in pieces) if (!p.island && p.weight > 0f) nearest = MathF.Min(nearest, MathF.Acos(Math.Max(-1f, Math.Min(1f, at.Dot(p.center)))) - 0.62f * MathF.Max(p.along, p.across));
                free = nearest > 0.12f && nearest < 0.32f;
            }
            if (!free) continue;
            RaiseArc(at, Heading(at, Between(0f, 2f * MathF.PI)), random.Next(5, 9), Between(0.055f, 0.095f), Between(0.10f, 0.2f) * (random.Next(2) == 0 ? -1f : 1f), 0.82f);
        }
    }

    // Long islands one after the other on a bow, each a little smaller.
    private void RaiseArc(Vec at, Vec heading, int count, float length, float bend, float shrink)
    {
        for (int i = 0; i < count; i++)
        {
            float here = length * Between(0.75f, 1.2f);
            pieces.Add(new Piece { center = at, axis = Turn(at, heading, Between(-0.2f, 0.2f)), along = here, across = here * Between(0.26f, 0.42f), weight = 1f, island = true });
            volcanoes.Add(new Volcano { center = at, reach = here * 0.55f, height = Between(0.45f, 0.8f) });
            heading = Turn(at, heading, bend * Between(0.6f, 1.4f));
            float next = length * shrink;
            at = Walk(at, ref heading, (here + next) * 0.92f + Between(0.006f, 0.02f));
            length = MathF.Max(0.012f, next);
        }
    }

    /// <summary>
    /// Archipelago: a dozen and more Hawaiis. A plate drifts over a hot spot in the deep sea and leaves a line of
    /// volcanoes: the newest is the largest, the oldest have sunk to small reefs. Chains that share a plate run the
    /// same way. The bend is the moment when the plate changed its course.
    /// </summary>
    private void RaiseHotspots(float area)
    {
        var plates = new List<(Vec at, float course)>();
        for (int i = 0; i < 6; i++) plates.Add((AnyDirection(), Between(0f, 2f * MathF.PI)));
        var heads = new List<Vec>();
        int chains = random.Next(17, 22);
        float size = 0.123f * MathF.Sqrt(area / 1.75f * 19f / chains);
        for (int c = 0; c < chains; c++)
        {
            Vec at = default; float bestRoom = -1f;
            for (int t = 0; t < 40; t++)
            {
                Vec candidate = AnyDirection(0.9f);
                float room = 9f;
                foreach (Vec other in heads) room = MathF.Min(room, (candidate - other).Length);
                if (room > bestRoom) { bestRoom = room; at = candidate; }
            }
            heads.Add(at);
            float course = 0f, nearest = 9f;
            foreach (var plate in plates) { float d = (plate.at - at).Length; if (d < nearest) { nearest = d; course = plate.course; } }
            Vec heading = Heading(at, course + Between(-0.22f, 0.22f));
            float mine = size * Between(0.62f, 1.3f), bend = Between(-0.09f, 0.09f);
            int count = random.Next(6, 11), corner = random.Next(4, 9);
            for (int i = 0; i < count; i++)
            {
                RaiseShield(at, heading, mine);
                if (i > 0 && random.NextDouble() < 0.35)
                {   // a smaller sister beside the line
                    Vec side = Turn(at, heading, random.Next(2) == 0 ? 1.5f : -1.5f);
                    RaiseShield(Walk(at, ref side, mine * 1.6f + 0.014f), heading, mine * Between(0.3f, 0.5f));
                }
                heading = Turn(at, heading, i == corner ? Between(0.6f, 1f) * (random.Next(2) == 0 ? -1f : 1f) : bend * Between(0.4f, 1.6f));
                float next = MathF.Max(0.009f, mine * Between(0.62f, 0.86f));
                at = Walk(at, ref heading, (mine + next) * Between(1.06f, 1.24f) + 0.014f);
                mine = next;
            }
        }
    }

    // One volcanic island: one to three broad domes that have grown together.
    private void RaiseShield(Vec at, Vec heading, float size)
    {
        int domes = size > 0.05f ? random.Next(2, 4) : size > 0.028f ? random.Next(1, 3) : 1;
        for (int d = 0; d < domes; d++)
        {
            float mine = size * (d == 0 ? 0.86f : Between(0.45f, 0.68f));
            Vec way = Turn(at, heading, Between(0f, 2f * MathF.PI)), center = d == 0 ? at : Walk(at, ref way, size * Between(0.55f, 0.8f));
            pieces.Add(new Piece { center = center, axis = heading, along = mine * Between(1f, 1.2f), across = mine * Between(0.85f, 1f), weight = 1f, island = true });
            volcanoes.Add(new Volcano { center = center, reach = mine * 0.95f, height = Mix(0.35f, 1f, Clamp01(mine / 0.09f)) });
        }
    }

    /// <summary>
    /// Islands: two or three Indonesias. Large islands of very different shape stand close together in a shallow sea:
    /// a long bow of volcanoes on the outside, broad and spidery islands within, and a swarm of small ones between.
    /// </summary>
    private void RaiseMaritimeLands(float area)
    {
        int regions = 3;
        float size = 1.27f * MathF.Sqrt(area / 2.5f);
        var centers = new List<Vec>();
        for (int r = 0; r < regions; r++)
        {
            Vec middle = default; float bestRoom = -9f;
            for (int t = 0; t < 60; t++)
            {
                Vec candidate = AnyDirection(0.55f);
                float room = 9f;
                foreach (Vec other in centers) room = MathF.Min(room, (candidate - other).Length);
                if (room > bestRoom) { bestRoom = room; middle = candidate; }
            }
            centers.Add(middle);
            float s = size * (r == 0 ? 1.12f : r == 1 ? 1f : 0.8f), side = random.Next(2) == 0 ? 1f : -1f, course = Between(0f, 2f * MathF.PI);
            Vec along = Heading(middle, course);
            Vec Place(float right, float up)
            {
                Vec way = Turn(middle, along, MathF.Atan2(up * side, right));
                return Walk(middle, ref way, MathF.Sqrt(right * right + up * up) * s);
            }
            Vec Along(Vec at, float angle) { Vec w = (along - at * along.Dot(at)).Unit; return Turn(at, w, angle * side); }
            shallows.Add((Place(-0.12f, 0.02f), 0.44f * s));

            // The outer bow: Sumatra, Java and the small islands east of them.
            Vec here = Place(-0.64f, 0.12f), heading = Along(here, -0.95f);
            float[] lengths = { 0.27f, 0.20f, 0.075f, 0.066f, 0.085f, 0.055f, 0.05f, 0.04f };
            for (int i = 0; i < lengths.Length; i++)
            {
                float length = lengths[i] * s * Between(0.9f, 1.12f), across = length * (i == 0 ? 0.30f : i == 1 ? 0.25f : 0.38f);
                pieces.Add(new Piece { center = here, axis = heading, along = length, across = across, weight = 1f, island = true });
                RaiseSpine(here, heading, length * 0.82f, across, i < 2 ? 10 : 2);
                here = Walk(here, ref heading, length + 0.010f * s);
                heading = Turn(here, heading, (i == 0 ? 0.75f : 0.15f) * side);
                here = Walk(here, ref heading, (i + 1 < lengths.Length ? lengths[i + 1] * s : 0f) + 0.010f * s);
            }

            // Within: a broad island, one with four long arms, and a long one in the far corner with a head of its own.
            Vec borneo = Place(-0.05f, 0.28f);
            pieces.Add(new Piece { center = borneo, axis = Along(borneo, 0.9f), along = 0.200f * s, across = 0.150f * s, weight = 1f, island = true });
            RaiseSpine(Place(-0.03f, 0.33f), Along(borneo, 0.9f), 0.12f * s, 0.075f * s, 7);
            Vec celebes = Place(0.29f, 0.15f);
            Vec trunk = Along(celebes, 1.45f), foot = trunk * -1f, at0 = Walk(celebes, ref foot, 0.10f * s);
            trunk = foot * -1f;
            RaiseArm(at0, trunk, new[] { 0.10f, 0.05f, 0f, -0.1f }, 0.05f * s, 0.031f * s, side, out Vec top, out Vec onward);
            RaiseArm(top, onward, new[] { -0.75f, -0.55f, -0.25f, 0.25f, 0.45f }, 0.042f * s, 0.024f * s, side, out _, out _);
            Vec waist = Place(0.28f, 0.17f);
            RaiseArm(waist, Along(waist, 0.25f), new[] { 0.15f, 0.35f, 0.1f }, 0.045f * s, 0.028f * s, side, out _, out _);
            RaiseArm(waist, Along(waist, -0.65f), new[] { -0.2f, -0.3f, 0.2f, 0.1f }, 0.043f * s, 0.027f * s, side, out _, out _);
            Vec papua = Place(0.80f, 0.06f), spine = Along(papua, -0.35f);
            pieces.Add(new Piece { center = papua, axis = spine, along = 0.27f * s, across = 0.125f * s, weight = 1f, island = true });
            Vec head = spine * -1f, bird = Walk(papua, ref head, 0.27f * s);
            pieces.Add(new Piece { center = bird, axis = Turn(bird, head, 0.6f), along = 0.085f * s, across = 0.055f * s, weight = 1f, island = true });
            RaiseSpine(papua, spine, 0.21f * s, 0.085f * s, 12);

            // North of them a cluster of middling islands, like the Philippines, and small ones everywhere.
            Vec luzon = Place(0.24f, 0.66f), north = Along(luzon, 1.35f);
            for (int k = 0; k < 9; k++)
            {
                Vec way = Turn(luzon, north, Between(-0.5f, 0.5f)), at = Walk(luzon, ref way, (k - 3) * 0.065f * s);
                float length = (k == 0 || k == 8 ? 0.10f : Between(0.030f, 0.062f)) * s;
                pieces.Add(new Piece { center = at, axis = Turn(at, way, Between(-0.9f, 0.9f)), along = length, across = length * Between(0.42f, 0.7f), weight = 1f, island = true });
                volcanoes.Add(new Volcano { center = at, reach = length * 0.6f, height = 0.5f });
            }
            for (int k = 0; k < 34; k++)
            {
                Vec at = Place(Between(-0.75f, 0.95f), Between(-0.40f, 0.62f));
                float length = Between(0.010f, 0.030f) * s;
                pieces.Add(new Piece { center = at, axis = Heading(at, Between(0f, 6.28f)), along = length, across = length * Between(0.45f, 0.85f), weight = 1f, island = true });
            }
        }
        // Lone islands and two bows in the open sea between the regions.
        for (int k = 0; k < 7; k++)
        {
            Vec at = AnyDirection(0.85f), axis = Heading(at, Between(0f, 6.28f));
            float length = Between(0.05f, 0.13f) * size;
            pieces.Add(new Piece { center = at, axis = axis, along = length, across = length * Between(0.35f, 0.7f), weight = 1f, island = true });
            volcanoes.Add(new Volcano { center = at, reach = length * 0.5f, height = 0.6f });
        }
        for (int k = 0; k < 2; k++) { Vec at = AnyDirection(0.7f); RaiseArc(at, Heading(at, Between(0f, 6.28f)), 8, 0.07f * size, 0.16f, 0.86f); }
    }

    // One arm of an island with many: a chain of short pieces that turns at every joint.
    private void RaiseArm(Vec at, Vec heading, float[] turns, float step, float across, float side, out Vec end, out Vec onward)
    {
        for (int i = 0; i < turns.Length; i++)
        {
            heading = Turn(at, heading, turns[i] * side);
            at = Walk(at, ref heading, step);
            pieces.Add(new Piece { center = at, axis = heading, along = step * 1.15f, across = across * Between(0.85f, 1.15f), weight = 1f, island = true });
            volcanoes.Add(new Volcano { center = at, reach = across * 1.1f, height = Between(0.3f, 0.65f) });
        }
        end = at; onward = heading;
    }

    // A ragged crest along a long island.
    private void RaiseSpine(Vec at, Vec heading, float length, float across, int peaks)
    {
        for (int i = 0; i < peaks; i++)
        {
            Vec way = heading, spot = Walk(at, ref way, length * ((i + Between(0.1f, 0.9f)) / peaks * 2f - 1f)), aside = Turn(spot, way, 1.57f);
            volcanoes.Add(new Volcano { center = Walk(spot, ref aside, across * Between(-0.35f, 0.35f)), reach = across * Between(0.7f, 1.25f), height = Between(0.35f, 0.85f) });
        }
    }

    // Lays all pieces over the globe. Winding the directions first gives them bays, capes and crooked outlines.
    private void DrawLand(float gap)
    {
        if (field == null) { field = new float[N]; broad = new float[N]; shelf = new float[N]; }
        int continents = 1;
        foreach (Piece p in pieces) continents = Math.Max(continents, p.continent + 1);
        Piece[] all = pieces.ToArray();
        var reach = new float[all.Length];
        var latitude = new float[all.Length];
        for (int i = 0; i < all.Length; i++)
        {
            reach[i] = MathF.Max(all[i].along, all[i].across) * (all[i].island ? 1.7f : 1.75f) + (all[i].island ? 0.05f : 0.2f);
            latitude[i] = MathF.Asin(Math.Max(-1f, Math.Min(1f, all[i].center.y)));
        }
        short[] m1 = Memory(1, N), m2 = Memory(2, N), m3 = Memory(3, N), m4 = Memory(4, N), m5 = Memory(5, N), m6 = Memory(6, N), m7 = Memory(7, N), m8 = Memory(8, N), m9 = Memory(9, N), m10 = Memory(10, N);
        Parallel.For(0, H, y =>
        {
            float lat = MathF.Asin(SinLat[y]);
            var near = new List<int>();
            for (int i = 0; i < all.Length; i++) if (MathF.Abs(lat - latitude[i]) < reach[i]) near.Add(i);
            var sums = new float[continents];
            for (int x = 0; x < W; x++)
            {
                Vec d = Direction(x, y);
                int cell = y * W + x;
                var broadWind = new Vec(Fbm(m1, cell, d, 1.7f, 2, 1), Fbm(m2, cell, d, 1.7f, 2, 2), Fbm(m3, cell, d, 1.7f, 2, 3));
                var fineWind = new Vec(Fbm(m4, cell, d, 7f, 3, 4), Fbm(m5, cell, d, 7f, 3, 5), Fbm(m6, cell, d, 7f, 3, 6));
                Vec far = (d + broadWind * 0.20f + fineWind * 0.055f).Unit, close = (d + fineWind * 0.020f).Unit;
                Array.Clear(sums, 0, continents);
                float island = -1.2f;
                foreach (int i in near)
                {
                    Piece p = all[i];
                    Vec at = p.island ? close : far;
                    float facing = at.Dot(p.center);
                    if (facing < 0.1f) continue;
                    Vec off = at - p.center * facing;
                    float a = off.Dot(p.axis), b2 = MathF.Max(0f, off.Dot(off) - a * a);
                    float e = (a * a) / (p.along * p.along) + b2 / (p.across * p.across);
                    if (p.island) { if (e < 6f) island = MathF.Max(island, 1f - MathF.Sqrt(e)); }
                    else { float v = 1f - e / 2.7f; if (v > 0f) sums[p.continent] += p.weight * v * v; }
                }
                float first = 0f, second = 0f;
                for (int c = 0; c < continents; c++) { if (sums[c] > first) { second = first; first = sums[c]; } else if (sums[c] > second) second = sums[c]; }
                float main = MathF.Min(first - 0.42f, (first - second) * 1.4f - gap * 4f);
                float wild = Smooth(-0.25f, 0.45f, Fbm(m7, cell, d, 2.4f, 2, 7)); // some coasts are ragged, others are smooth
                float detail = Fbm(m8, cell, d, 5.5f, 3, 8), fine = Fbm(m9, cell, d, 26f, 4, 9);
                broad[cell] = MathF.Max(main + 0.10f * detail, island * 0.7f);
                field[cell] = MathF.Max(main + 0.36f * detail + (0.06f + 0.17f * wild) * fine, island * 0.7f + 0.20f * detail * Smooth(-0.9f, 0.1f, island) + (0.10f + 0.14f * wild) * fine * Smooth(-0.8f, 0.2f, island));
                shelf[cell] = 0.014f + 0.075f * Smooth(-0.3f, 0.6f, Fbm(m10, cell, d, 1.9f, 2, 10));
            }
        });
        if (settings.land == 0) for (int i = 0; i < N; i++) shelf[i] = 0.012f; // volcanoes rise straight out of the deep
        foreach (var shallow in shallows)
            Around(shallow.center, shallow.arc * 1.5f, (cell, d) =>
                shelf[cell] = MathF.Max(shelf[cell], 0.16f * Smooth(1.5f, 0.75f, (d - shallow.center).Length / shallow.arc + 0.2f * Fbm(d, 5f, 2, 11))));
    }

    // Moves the sea level until the wanted share of the globe is land, and drops specks nobody could make out.
    private void SettleSeaLevel(float share)
    {
        SeaLevel = LevelFor(field, share);
        float level = SeaLevel, broadLevel = LevelFor(broad, share);
        for (int i = 0; i < N; i++) { field[i] -= level; broad[i] -= broadLevel; }
        var seen = new bool[N];
        var patch = new List<int>();
        for (int i = 0; i < N; i++)
        {
            if (seen[i]) continue;
            bool dry = field[i] > 0f;
            patch.Clear(); patch.Add(i); seen[i] = true;
            float size = 0f;
            for (int k = 0; k < patch.Count; k++)
            {
                int c = patch[k], cx = c % W, cy = c / W;
                size += CosLat[cy];
                for (int s = 0; s < 4; s++)
                {
                    int ny = cy + (s == 2 ? 1 : s == 3 ? -1 : 0), nx = cx + (s == 0 ? 1 : s == 1 ? -1 : 0);
                    if (ny < 0 || ny >= H) continue;
                    int n = ny * W + (nx + W) % W;
                    if (!seen[n] && field[n] > 0f == dry) { seen[n] = true; patch.Add(n); }
                }
            }
            if (size < (dry ? 2.5f : 90f)) foreach (int c in patch) field[c] = dry ? -0.02f : MathF.Max(0.02f, -field[c]);
        }
        double land = 0.0, all = 0.0;
        for (int i = 0; i < N; i++) { float c = CosLat[i / W]; all += c; if (field[i] > 0f) land += c; }
        LandShare = (float)(land / all);
    }

    private static float LevelFor(float[] values, float share)
    {
        const int Steps = 4096;
        var counts = new double[Steps];
        double all = 0.0, taken = 0.0;
        for (int i = 0; i < N; i++)
        {
            float c = CosLat[i / W];
            counts[Math.Max(0, Math.Min(Steps - 1, (int)((values[i] + 2f) / 5f * Steps)))] += c;
            all += c;
        }
        for (int s = Steps - 1; s >= 0; s--) { taken += counts[s]; if (taken >= all * share) return (s + 0.5f) / Steps * 5f - 2f; }
        return 0f;
    }

    // Hands the nearest coast cell from neighbor to neighbor, so distances are true and round in every direction.
    private static float[] DistanceToCoast(float[] land)
    {
        var near = new int[N];
        for (int y = 0; y < H; y++)
        for (int x = 0; x < W; x++)
        {
            int i = y * W + x;
            bool dry = land[i] > 0f;
            near[i] = dry != land[y * W + (x + 1) % W] > 0f || dry != land[y * W + (x + W - 1) % W] > 0f ||
                y > 0 && dry != land[i - W] > 0f || y < H - 1 && dry != land[i + W] > 0f ? i : -1;
        }
        var square = new float[N];
        for (int i = 0; i < N; i++) square[i] = near[i] >= 0 ? 0f : 9f;
        void Take(int i, Vec d, int from)
        {
            int c = near[from];
            if (c < 0 || c == near[i]) return;
            Vec o = d - Direction(c);
            float s = o.Dot(o);
            if (s < square[i]) { square[i] = s; near[i] = c; }
        }
        for (int y = 0; y < H; y++) Row(y, y - 1);
        for (int y = H - 1; y >= 0; y--) Row(y, y + 1);
        void Row(int y, int before)
        {
            const int Round = W + W / 5; // a little more than once around, so that nothing stops at the edge of the map
            for (int o = 0; o < Round; o++)
            {
                int x = o & W - 1, i = y * W + x;
                Vec d = Direction(x, y);
                if (before >= 0 && before < H) { Take(i, d, before * W + x); Take(i, d, before * W + (x + 1) % W); Take(i, d, before * W + (x + W - 1) % W); }
                Take(i, d, y * W + (x + W - 1) % W);
            }
            for (int o = Round - 1; o >= 0; o--) { int x = o & W - 1; Take(y * W + x, Direction(x, y), y * W + (x + 1) % W); }
        }
        var distance = new float[N];
        for (int i = 0; i < N; i++) distance[i] = MathF.Sqrt(square[i]) * (land[i] > 0f ? 1f : -1f);
        return distance;
    }

    // Averages over the given arc in both directions, twice, which comes close to a round blur.
    private static float[] Soften(float[] values, float arc)
    {
        var from = (float[])values.Clone();
        var to = new float[N];
        int rows = Math.Max(1, (int)(arc / MathF.PI * H));
        for (int pass = 0; pass < 2; pass++)
        {
            Parallel.For(0, H, y =>
            {
                int reach = Math.Min(W / 4, (int)(rows / MathF.Max(0.02f, CosLat[y])));
                double sum = 0.0;
                for (int o = -reach; o <= reach; o++) sum += from[y * W + (o + W) % W];
                for (int x = 0; x < W; x++)
                {
                    to[y * W + x] = (float)(sum / (2 * reach + 1));
                    sum += from[y * W + (x + reach + 1) % W] - from[y * W + (x - reach + W) % W];
                }
            });
            Parallel.For(0, W, x =>
            {
                for (int y = 0; y < H; y++)
                {
                    float sum = 0f; int count = 0;
                    for (int yy = Math.Max(0, y - rows); yy <= Math.Min(H - 1, y + rows); yy++) { sum += to[yy * W + x]; count++; }
                    from[y * W + x] = sum / count;
                }
            });
        }
        return from;
    }

    // ---------------------------------------------------------------- mountains

    private static readonly float[] RangeHeight = { 0.05f, 0.55f, 0.85f, 1.05f, 1.2f }, RangeWidth = { 0.45f, 0.85f, 1f, 1.3f, 1.7f }, RangeReach = { -0.35f, -0.05f, 0f, 0.1f, 0.22f }, HillHeight = { 0.12f, 0.9f, 1f, 1f, 1f };
    private const float FlatRanges = 0.10f; // what is left of the mountain ranges on a flat world

    // Two kinds of ranges: long ones behind the coasts that a plate pushes against, and old seams across the interior.
    private void RaiseMountains()
    {
        Reseed(2);
        height = new float[N]; range = new float[N];
        int preset = Math.Max(0, Math.Min(4, settings.terrain));
        float tall = RangeHeight[preset], wide = RangeWidth[preset], more = RangeReach[preset], hilly = HillHeight[preset];
        Vec pole = AnyDirection(), second = AnyDirection();
        bool islands = settings.land <= 1;
        short[] m20 = Memory(20, N), m21 = Memory(21, N), m22 = Memory(22, N), m23 = Memory(23, N), m24 = Memory(24, N), m25 = Memory(25, N), m26 = Memory(26, N),
            m27 = Memory(27, N), m28 = Memory(28, N), m31 = Memory(31, N), m32 = Memory(32, N);
        Parallel.For(0, H, y =>
        {
            int above = Math.Max(0, y - 1) * W, below = Math.Min(H - 1, y + 1) * W;
            for (int x = 0; x < W; x++)
            {
                int i = y * W + x;
                if (field[i] <= 0f) continue;
                Vec d = Direction(x, y);
                float eastward = (margin[y * W + (x + 1) % W] - margin[y * W + (x + W - 1) % W]) / MathF.Max(0.05f, CosLat[y]), northward = margin[above + x] - margin[below + x];
                float inland = MathF.Max(0f, margin[i]), shore = MathF.Max(0f, coast[i]);
                Vec push = (d.Cross(pole) + d.Cross(second) * (0.8f * Fbm(m20, i, d, 0.8f, 1, 20))).Unit, toCoast = (East(d) * -eastward + North(d) * -northward).Unit;
                float active = Smooth(0.1f - more, 0.65f - more, push.Dot(toCoast) + 0.25f * Fbm(m21, i, d, 3f, 2, 21));
                float line = 0.070f + 0.030f * Fbm(m22, i, d, 4f, 2, 22);
                float thick = 0.034f * wide * (1f + 0.5f * Fbm(m32, i, d, 3.2f, 1, 32)), beside = (inland - line) / thick;
                float coastal = active * (Bell(beside) + 0.22f * Bell(beside * 0.42f));
                float seam = MathF.Abs(Fbm(m23, i, d, 1.35f, 2, 23) + 0.10f * Fbm(m24, i, d, 7f, 2, 24)) / (0.042f * wide);
                float inner = (Bell(seam) + 0.22f * Bell(seam * 0.42f)) * Smooth(0.02f - more, 0.30f - more, Fbm(m25, i, d, 1.15f, 1, 25)) * Smooth(0.04f, 0.12f, inland);
                float belt = Clamp01(MathF.Max(coastal, inner) * (0.80f + 0.42f * Fbm(m26, i, d, 7f, 2, 26)));
                if (islands) belt *= 0.35f;
                if (preset == 0) belt *= FlatRanges;
                range[i] = belt;
                float upland = Smooth(-0.05f, 0.6f, Fbm(m31, i, d, 3.4f, 2, 31) + more); // plains and hill country take turns
                float hills = hilly * (0.010f + 0.075f * upland * Mix(0.4f, 1f, tall)) * (0.75f + 0.8f * Fbm(m27, i, d, 8f, 3, 27)) * Smooth(0f, 0.03f, shore);
                height[i] = 0.10f * Smooth(0f, 0.30f, inland) + hills + belt * tall * (0.26f + 0.62f * Crests(m28, i, d, 21f, 4, 28)) * Smooth(0f, 0.02f, shore);
            }
        });
        float cone = (0.45f + 0.35f * Clamp01(tall)) * Mix(0.35f, 1f, hilly);
        foreach (Volcano v in volcanoes)
            Around(v.center, v.reach * 1.5f, (i, d) =>
            {
                if (field[i] <= 0f) return;
                float r = (d - v.center).Length / v.reach * (1f + 0.35f * Fbm(d, 1.6f / v.reach, 2, 29));
                float rise = MathF.Max(0f, 1f - r);
                range[i] = MathF.Max(range[i], v.height * rise * 0.9f * Mix(0.3f, 1f, hilly));
                height[i] = MathF.Max(height[i], height[i] * 0.4f + v.height * cone * MathF.Pow(rise, 1.25f) * (0.75f + 0.35f * Crests(d, 1.8f / v.reach, 3, 30)));
            });
    }
}
