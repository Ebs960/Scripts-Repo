using System;
using System.Collections.Generic;
using System.Threading.Tasks;

/// <summary>
/// Climate, lakes and rivers of the planet in the menu. Lakes are drawn first, each kind with a shape of its own:
/// long rift lakes, clusters of great lakes, drowned valleys with many arms, speckled lakelands in the north, ring
/// lakes in old craters, crescents and salt seas without an outlet. Then the rain finds its way through them to the
/// sea. Rivers widen downstream, swing where the land is flat, part around long islands and end in deltas or
/// funnel-shaped mouths.
/// </summary>
public sealed partial class MenuPlanetGlobe
{
    private const int DW = W / 2, DH = H / 2, DN = DW * DH;   // the grid of climate and drainage
    private const int Cell = MapWidth / DW;                   // pixels of the picture per cell of it
    private const float FrozenLatitude = 1.36f;               // no open water closer to the poles
    private static readonly int[] StepX = { 1, 1, 0, -1, -1, -1, 0, 1 }, StepY = { 0, 1, 1, 1, 0, -1, -1, -1 };
    private static readonly float[] StepLength = { 1f, 1.41421356f, 1f, 1.41421356f, 1f, 1.41421356f, 1f, 1.41421356f };

    private struct Point { public float x, y, flow; }

    private float[] warm, wet;          // climate, 0 to 1, on the drainage grid
    private float[] shore;              // the land with the deltas the rivers have built
    private float[] lake, salt;         // how far a place is inside a lake or a salt sea, in arcs
    private float[] flank;              // the raised shoulders of rift valleys
    private float[] plume;              // muddy water in front of the great mouths
    private byte[] river, bank;         // of every pixel of the picture

    private bool[] draining;
    private float[] ground, filled, flow;
    private sbyte[] outlet;
    private int[] order;
    private int orderCount;
    private float least;                // the smallest stream that is drawn

    // How broad the rivers are drawn: seen from space, a dry world has threads and a wet one has broad streams.
    private float Broad => Waterways(0.70f, 1.05f, 2.1f);

    private float Waterways(float sparse, float standard, float abundant) => settings.waterways <= 0 ? sparse : settings.waterways == 1 ? standard : abundant;
    private static Vec DrainDirection(int x, int y) => (Direction(x * 2, y * 2) + Direction(x * 2 + 1, y * 2 + 1)).Unit;

    // ---------------------------------------------------------------- climate

    // Winds take up water over the sea and drop it on the coasts and on the slopes that stand in their way. What lies
    // behind the mountains or deep inland stays dry. The trade winds blow west, the winds of the middle latitudes east.
    // The climates (Frozen to Scorching) and kinds of moisture (Withered to Monsoon) of the menu
    private static readonly float[] Equator = { 0.235f, 0.38f, 0.63f, 1.02f, 1.13f, 1.30f, 1.46f }; // warmth at the equator
    private static readonly float[] TowardPole = { 0.30f, 0.42f, 0.66f, 1.02f, 0.92f, 0.78f, 0.66f }; // and how much of it the poles lack
    private static readonly float[] Parched = { 0.06f, 0.02f, 0f, 0f, 0.03f, 0.14f, 0.21f };
    private static readonly float[] Rainfall = { 0.05f, 0.16f, 0.28f, 0.42f, 0.60f, 0.74f, 0.86f }; // average over the land
    private static readonly float[] Contrast = { 0.25f, 0.60f, 0.90f, 1f, 1f, 0.80f, 0.55f }; // between wet and dry regions

    private static float Step(float[] steps, float setting)
    {
        float at = Clamp01(setting) * (steps.Length - 1);
        int k = Math.Min(steps.Length - 2, (int)at);
        return Mix(steps[k], steps[k + 1], at - k);
    }

    private void BlowWinds()
    {
        Reseed(3);
        warm = new float[DN];
        var rain = new float[DN];
        float equator = Step(Equator, settings.temperature), towardPole = Step(TowardPole, settings.temperature);
        Parallel.For(0, DH, y =>
        {
            float lat = MathF.Asin(DrainDirection(0, y).y), away = MathF.Abs(lat);
            int step = away < 0.48f || away > 1.08f ? -1 : 1, x = 0;
            float held = 0.6f, before = 0f, narrow = MathF.Max(0.2f, MathF.Cos(lat));
            for (int k = 0; k < DW * 2; k++, x = (x + step + DW) % DW)
            {
                int i = y * DW + x, g = y * 2 * W + x * 2;
                if (field[g] <= 0f) { held += (1f - held) * 0.07f * narrow; before = 0f; rain[i] = held * 0.55f; continue; }
                float climb = MathF.Max(0f, height[g] - before), drop = held * MathF.Min(0.6f, (0.010f + 0.05f * range[g]) * narrow + 0.32f * climb);
                before = height[g];
                held -= drop * 0.62f; // the forests breathe some of it back
                rain[i] = Clamp01(held * 0.62f + drop * 3.2f);
            }
        });
        // The wind shifts north and south over the years, which spreads the rain across the rows.
        wet = new float[DN];
        short[] m40 = Memory(40, DN), m41 = Memory(41, DN), m42 = Memory(42, DN);
        Parallel.For(0, DH, y =>
        {
            for (int x = 0; x < DW; x++)
            {
                float sum = 0f, weights = 0f;
                for (int o = -7; o <= 7; o++)
                {
                    int yy = y + o; if (yy < 0 || yy >= DH) continue;
                    float w = 8f - Math.Abs(o);
                    sum += w * (rain[yy * DW + x] * 2f + rain[yy * DW + (x + 3) % DW] + rain[yy * DW + (x + DW - 3) % DW]) * 0.25f;
                    weights += w;
                }
                int i = y * DW + x;
                Vec d = DrainDirection(x, y);
                float away = MathF.Abs(MathF.Asin(d.y)) + 0.05f * Fbm(m40, i, d, 3f, 2, 40), sine = MathF.Abs(d.y);
                float belt = 0.20f + 0.80f * Bell(away / 0.23f) + 0.52f * Bell((away - 0.92f) / 0.32f);
                wet[i] = Clamp01(0.10f + sum / weights * (0.46f + 1.05f * belt) + 0.17f * Fbm(m41, i, d, 2.6f, 3, 41));
                warm[i] = equator - towardPole * MathF.Pow(sine, 1.75f) + 0.05f * Fbm(m42, i, d, 2.2f, 2, 42);
            }
        });

        // The setting decides how wet the land is as a whole, wind and mountains where on it the rain falls.
        double average = 0, area = 0;
        for (int y = 0; y < DH; y++)
            for (int x = 0; x < DW; x++)
                if (field[y * 2 * W + x * 2] > 0f) { average += wet[y * DW + x] * CosLat[y * 2]; area += CosLat[y * 2]; }
        if (area <= 0) return;
        float usual = Step(Rainfall, 0.5f), mean = (float)(average / area);
        float wanted = Mix(mean, usual, 0.5f) + Step(Rainfall, settings.moisture) - usual - Step(Parched, settings.temperature), contrast = Step(Contrast, settings.moisture);
        for (int i = 0; i < DN; i++) wet[i] = Clamp01(wanted + (wet[i] - mean) * contrast);
    }

    // ---------------------------------------------------------------- shapes of lakes

    private readonly List<(Vec at, float arc)> sites = new List<(Vec, float)>();

    private bool FindSite(float arc, float lowSine, float highSine, float mostRange, out Vec at)
    {
        for (int t = 0; t < 160; t++)
        {
            at = AnyDirection(0.95f);
            int c = CellAt(at);
            float sine = MathF.Abs(at.y);
            if (coast[c] < arc * 0.85f + 0.018f || sine < lowSine || sine > highSine || range[c] > mostRange) continue;
            bool free = true;
            foreach (var s in sites) if ((s.at - at).Length < s.arc + arc + 0.05f) { free = false; break; }
            if (!free) continue;
            sites.Add((at, arc));
            return true;
        }
        at = default;
        return false;
    }

    private void DrawLakes()
    {
        lake = new float[N]; salt = new float[N]; flank = new float[N];
        for (int i = 0; i < N; i++) lake[i] = salt[i] = -1f;
        sites.Clear();
        float area = LandShare * 4f * MathF.PI;
        int wanted = Math.Max(1, (int)MathF.Round(area * Waterways(0.3f, 1.7f, 4.6f)));
        var kinds = new List<int> { 0, 1, 2, 3, 4, 5, 6 };
        for (int i = kinds.Count - 1; i > 0; i--) { int j = random.Next(i + 1); (kinds[i], kinds[j]) = (kinds[j], kinds[i]); }
        for (int k = 0, turn = 0; k < wanted && turn < wanted * 3; turn++)
        {
            int kind = kinds[turn % kinds.Count];
            float size = (turn < kinds.Count ? Between(0.95f, 1.25f) : Between(0.6f, 1.05f)) * Waterways(0.72f, 1f, 1.32f);
            bool done = false;
            for (int t = 0; t < 3 && !done; t++, size *= 0.62f) done = DrawLake(kind, size);
            if (done) { k++; Lakes++; }
        }
    }

    private bool DrawLake(int kind, float size)
    {
        Vec at, way;
        switch (kind)
        {
            case 0: // rift lakes: long and narrow, one behind the other in a cracked valley
            {
                int parts = size > 0.8f ? random.Next(2, 5) : 2;
                float length = Between(0.085f, 0.14f) * size, wide = Between(0.0105f, 0.0155f) * MathF.Sqrt(size);
                if (!FindSite(parts * length * 0.55f, 0f, 0.9f, 0.7f, out at)) return false;
                way = Heading(at, Between(0f, 6.28f));
                Vec back = way * -1f;
                at = Walk(at, ref back, parts * length * 0.5f); way = back * -1f;
                float bend = Between(-0.16f, 0.16f);
                for (int p = 0; p < parts; p++)
                {
                    const int Pieces = 6;
                    float mine = length * Between(0.7f, 1.2f);
                    for (int s = 0; s < Pieces; s++)
                    {
                        Vec next = Walk(at, ref way, mine / Pieces);
                        float a = wide * (0.25f + 0.95f * MathF.Sin(MathF.PI * (s + 0.15f) / Pieces)), b = wide * (0.25f + 0.95f * MathF.Sin(MathF.PI * MathF.Min(Pieces, s + 1.15f) / Pieces));
                        Stroke(lake, at, next, a, MathF.Max(0.0012f, b), 0.35f);
                        Shoulder(at, next, wide);
                        way = Turn(next, way, bend * Between(0f, 1.4f));
                        at = next;
                    }
                    Vec aside = Turn(at, way, random.Next(2) == 0 ? 0.75f : -0.75f);
                    Vec start = Walk(at, ref aside, wide * Between(2.2f, 3.4f));
                    way = (way - start * way.Dot(start)).Unit;
                    at = start;
                }
                return true;
            }
            case 1: // great lakes: large, ragged, close together, some joined by a strait
            {
                if (!FindSite(0.10f * size, 0.35f, 0.92f, 0.3f, out at)) return false;
                int count = size > 0.7f ? random.Next(4, 7) : 3;
                float start = Between(0f, 6.28f);
                Vec last = default;
                for (int k = 0; k < count; k++)
                {
                    way = Heading(at, start + k * 6.28f / count * 0.72f);
                    Vec here = Walk(at, ref way, Between(0.055f, 0.085f) * size);
                    float along = Between(0.036f, 0.066f) * size;
                    Pool(lake, here, Turn(here, way, Between(0.5f, 2.4f)), along, along * Between(0.34f, 0.62f), 0.85f);
                    if (random.Next(2) == 0) { Vec arm = Turn(here, way, Between(0f, 6.28f)); Vec tip = Walk(here, ref arm, along * 1.25f); Stroke(lake, here, tip, along * 0.22f, along * 0.07f, 0.4f); }
                    if (k > 0 && random.Next(3) > 0) Stroke(lake, last, here, 0.0022f, 0.0022f, 0.3f);
                    last = here;
                }
                return true;
            }
            case 2: // lakeland: hundreds of small lakes, scraped out by ice in one direction
            {
                float reach = 0.17f * size;
                if (!FindSite(reach * 0.7f, 0.66f, 0.95f, 0.4f, out at)) return false;
                Vec scraped = Heading(at, Between(0f, 6.28f)), center = at;
                Around(center, reach * 1.2f, (c, d) =>
                {
                    Vec squeezed = d - scraped * (d.Dot(scraped) * 0.62f);
                    float edge = Smooth(1.15f, 0.45f, (d - center).Length / reach + 0.3f * Fbm(d, 9f, 2, 50));
                    float v = (Fbm(squeezed, 46f, 3, 51) + 0.35f * Fbm(d, 12f, 1, 52) - Mix(1.1f, 0.20f, edge)) * 0.012f;
                    if (v > lake[c]) lake[c] = v;
                });
                return true;
            }
            case 3: // a drowned valley: a crooked trunk with arms on both sides
            {
                float length = Between(0.18f, 0.26f) * size;
                if (!FindSite(length * 0.6f, 0f, 0.85f, 0.35f, out at)) return false;
                way = Heading(at, Between(0f, 6.28f));
                Vec back = way * -1f; at = Walk(at, ref back, length * 0.5f); way = back * -1f;
                const int Parts = 9;
                for (int s = 0; s < Parts; s++)
                {
                    float a = Mix(0.0135f, 0.0034f, s / (float)Parts) * MathF.Sqrt(size), b = Mix(0.0135f, 0.0034f, (s + 1f) / Parts) * MathF.Sqrt(size);
                    Vec next = Walk(at, ref way, length / Parts);
                    Stroke(lake, at, next, a, b, 0.4f);
                    if (s > 0 && s < Parts - 1)
                    {
                        Vec arm = Turn(next, way, (s % 2 == 0 ? 1f : -1f) * Between(0.7f, 1.25f)), from = next;
                        float reach = Between(0.028f, 0.066f) * size * (1.15f - s / (float)Parts * 0.6f), thick = b * 0.62f;
                        for (int q = 0; q < 3; q++)
                        {
                            Vec to = Walk(from, ref arm, reach / 3f);
                            Stroke(lake, from, to, MathF.Max(0.0012f, thick * (1f - q * 0.27f)), MathF.Max(0.0009f, thick * (0.73f - q * 0.27f)), 0.35f);
                            arm = Turn(to, arm, Between(-0.55f, 0.55f));
                            from = to;
                        }
                    }
                    way = Turn(next, way, Between(-0.62f, 0.62f));
                    at = next;
                }
                return true;
            }
            case 4: // a salt sea without an outlet, in the dry belts
            {
                float along = Between(0.066f, 0.100f) * size;
                if (!FindSite(along * 1.15f, 0.14f, 0.74f, 0.3f, out at)) return false;
                way = Heading(at, Between(0f, 6.28f));
                Pool(salt, at, way, along, along * Between(0.42f, 0.6f), 0.8f);
                Vec side = Turn(at, way, Between(0.9f, 2.2f)), lobe = Walk(at, ref side, along * 0.62f);
                Pool(salt, lobe, side, along * 0.5f, along * 0.27f, 0.8f);
                Vec off = Turn(at, way, Between(0f, 6.28f)), island = Walk(at, ref off, along * 0.25f);
                Fill(salt, island, along * 0.10f);
                return true;
            }
            case 5: // a ring lake: an old crater whose middle has risen again
            {
                float radius = Between(0.028f, 0.040f) * size, wide = radius * Between(0.17f, 0.25f);
                if (!FindSite(radius * 1.2f, 0f, 0.9f, 0.6f, out at)) return false;
                Vec center = at;
                float gate = Between(0f, 6.28f);
                Vec east = East(center), north = North(center);
                Around(center, radius * 1.8f, (c, d) =>
                {
                    Vec o = d - center;
                    float r = o.Length * (1f + 0.30f * Fbm(d, 0.5f / radius, 3, 53)), angle = MathF.Atan2(o.Dot(north), o.Dot(east));
                    float v = wide * (0.75f + 0.35f * MathF.Cos(angle - gate) + 0.55f * Fbm(d, 1.1f / radius, 2, 58)) - MathF.Abs(r - radius);
                    if (v > lake[c]) lake[c] = v;
                });
                Vec spur = Heading(center, gate); Vec rim = Walk(center, ref spur, radius), tail = Walk(rim, ref spur, radius * 0.9f);
                Stroke(lake, rim, tail, wide * 0.45f, 0.0014f, 0.3f);
                return true;
            }
            default: // a crescent
            {
                float length = Between(0.14f, 0.21f) * size, wide = Between(0.012f, 0.018f) * MathF.Sqrt(size);
                if (!FindSite(length * 0.5f, 0f, 0.92f, 0.5f, out at)) return false;
                way = Heading(at, Between(0f, 6.28f));
                float bend = random.Next(2) == 0 ? 0.24f : -0.24f;
                const int Parts = 9;
                Vec back = way * -1f; at = Walk(at, ref back, length * 0.38f); way = Turn(at, back * -1f, -bend * Parts * 0.5f);
                for (int s = 0; s < Parts; s++)
                {
                    Vec next = Walk(at, ref way, length / Parts);
                    float a = wide * MathF.Pow(MathF.Sin(MathF.PI * (s + 0.2f) / (Parts + 0.4f)), 0.8f), b = wide * MathF.Pow(MathF.Sin(MathF.PI * (s + 1.2f) / (Parts + 0.4f)), 0.8f);
                    Stroke(lake, at, next, a, b, 0.4f);
                    way = Turn(next, way, bend);
                    at = next;
                }
                return true;
            }
        }
    }

    // A line of water that is as wide as the two radii at its ends.
    private void Stroke(float[] shape, Vec from, Vec to, float a, float b, float rough)
    {
        Vec way = to - from;
        float square = MathF.Max(1e-9f, way.Dot(way)), most = MathF.Max(a, b), scale = Math.Min(60f, 0.5f / most);
        Around((from + to).Unit, MathF.Sqrt(square) * 0.5f + most * 1.7f + 0.006f, (c, d) =>
        {
            Vec o = d - from;
            float t = Clamp01(o.Dot(way) / square), v = Mix(a, b, t) * (1f + rough * Fbm(d, scale, 3, 54)) - (o - way * t).Length;
            if (v > shape[c]) shape[c] = v;
        });
    }

    private void Pool(float[] shape, Vec center, Vec axis, float along, float across, float rough)
    {
        float scale = 0.62f / across;
        Around(center, along * 1.9f, (c, d) =>
        {
            Vec o = d - center;
            float a = o.Dot(axis), e = MathF.Sqrt(a * a / (along * along) + MathF.Max(0f, o.Dot(o) - a * a) / (across * across));
            float v = (1f + rough * Fbm(d, scale, 4, 55) - e) * across;
            if (v > shape[c]) shape[c] = v;
        });
    }

    private void Fill(float[] shape, Vec center, float radius) =>
        Around(center, radius * 1.6f, (c, d) => shape[c] = MathF.Min(shape[c], (d - center).Length - radius * (1f + 0.5f * Fbm(d, 0.7f / radius, 2, 56))));

    private void Shoulder(Vec from, Vec to, float wide)
    {
        Vec way = to - from;
        float square = MathF.Max(1e-9f, way.Dot(way));
        Around((from + to).Unit, MathF.Sqrt(square) * 0.5f + wide * 5f, (c, d) =>
        {
            Vec o = d - from;
            float r = (o - way * Clamp01(o.Dot(way) / square)).Length / wide;
            flank[c] = MathF.Max(flank[c], 0.045f * Bell((r - 2.4f) / 1.3f) * (0.6f + 0.6f * Crests(d, 20f, 2, 57)));
        });
    }

    // ---------------------------------------------------------------- drainage

    // Where the lakes lie and which way the water runs. The climate has no say in this.
    private void FindCourses()
    {
        Reseed(4);
        Lakes = 0;
        least = Waterways(170f, 52f, 9f);
        DrawLakes();
        FindDrainingLand();
        RaiseGround();
        FillHollows();
        FindOutlets();
    }

    // How much water there is, and the rivers it makes.
    private void LetWaterFlow()
    {
        Reseed(6);
        Rivers = 0;
        shore = (float[])field.Clone();
        plume = new float[N];
        if (river == null) { river = new byte[MapWidth * MapHeight]; bank = new byte[river.Length]; }
        else { Array.Clear(river, 0, river.Length); Array.Clear(bank, 0, bank.Length); }
        GatherWater();
        DrawRivers();
    }

    private void FindDrainingLand()
    {
        draining = new bool[DN];
        for (int y = 0; y < DH; y++)
        for (int x = 0; x < DW; x++)
        {
            int g = y * 2 * W + x * 2;
            draining[y * DW + x] = field[g] + field[g + 1] + field[g + W] + field[g + W + 1] > 0f && salt[g] < 0f && salt[g + W + 1] < 0f;
        }
    }

    private void RaiseGround()
    {
        var hold = new float[DN]; // how hard the land is to climb: bends the way to the sea and parts it at the mountains
        var rough = new float[DN];
        short[] m60 = Memory(60, DN), m61 = Memory(61, DN), m62 = Memory(62, DN);
        Parallel.For(0, DH, y =>
        {
            for (int x = 0; x < DW; x++)
            {
                int i = y * DW + x, g = y * 2 * W + x * 2;
                if (!draining[i]) continue;
                Vec d = DrainDirection(x, y);
                hold[i] = MathF.Max(0.15f, 1f + 1.35f * Fbm(m60, i, d, 1.8f, 3, 60) + 0.55f * Fbm(m61, i, d, 8f, 3, 61) + 3.2f * range[g]);
                rough[i] = 0.10f * Fbm(m62, i, d, 11f, 3, 62) + 2.2f * range[g] + (lake[g] > 0f || lake[g + W + 1] > 0f ? -6f : 0f);
            }
        });
        var inland = new float[DN];
        var heap = new Heap(DN / 4);
        for (int i = 0; i < DN; i++)
        {
            inland[i] = draining[i] ? float.MaxValue : 0f;
            if (!draining[i] && TouchesLand(i)) heap.Push(0f, i);
        }
        while (heap.Pop(out float d, out int i))
        {
            if (d > inland[i]) continue;
            for (int k = 0; k < 8; k++)
            {
                int n = Neighbor(i, k);
                if (n < 0 || !draining[n]) continue;
                float dx = StepX[k] * MathF.Max(0.15f, CosLat[n / DW * 2]);
                float next = d + MathF.Sqrt(dx * dx + StepY[k] * StepY[k]) * hold[n];
                if (next >= inland[n]) continue;
                inland[n] = next;
                heap.Push(next, n);
            }
        }
        ground = new float[DN];
        for (int i = 0; i < DN; i++) if (draining[i]) ground[i] = inland[i] / 12f + rough[i] * Clamp01(inland[i] / 5f);
    }

    private static int Neighbor(int i, int k)
    {
        int y = i / DW + StepY[k];
        if (y < 0 || y >= DH) return -1;
        int x = i % DW + StepX[k];
        return y * DW + (x < 0 ? x + DW : x >= DW ? x - DW : x);
    }

    private bool TouchesLand(int i)
    {
        for (int k = 0; k < 8; k++) { int n = Neighbor(i, k); if (n >= 0 && draining[n]) return true; }
        return false;
    }

    // Fills every hollow up to its rim. The order in which cells are reached runs from the sea upward.
    private void FillHollows()
    {
        const float Rise = 1e-5f;
        filled = new float[DN];
        order = new int[DN];
        orderCount = 0;
        var done = new bool[DN];
        var heap = new Heap(DN / 4);
        for (int i = 0; i < DN; i++)
            if (!draining[i]) { done[i] = true; filled[i] = -64f; if (TouchesLand(i)) heap.Push(-64f, i); }
        while (heap.Pop(out float level, out int i))
        {
            if (draining[i]) order[orderCount++] = i;
            for (int k = 0; k < 8; k++)
            {
                int n = Neighbor(i, k);
                if (n < 0 || done[n]) continue;
                done[n] = true;
                filled[n] = MathF.Max(ground[n], level + Rise);
                heap.Push(filled[n], n);
            }
        }
    }

    private void FindOutlets()
    {
        var liking = new float[DN];
        outlet = new sbyte[DN];
        short[] m63 = Memory(63, DN);
        Parallel.For(0, DH, y =>
        {
            for (int x = 0; x < DW; x++) { int i = y * DW + x; liking[i] = 1f + 0.45f * Fbm(m63, i, DrainDirection(x, y), 17f, 2, 63); }
        });
        for (int i = 0; i < DN; i++)
        {
            outlet[i] = -1;
            if (!draining[i]) continue;
            float best = 0f;
            for (int k = 0; k < 8; k++)
            {
                int n = Neighbor(i, k);
                if (n < 0 || filled[n] >= filled[i]) continue;
                float score = (filled[i] - filled[n]) / StepLength[k] * liking[n];
                if (score > best) { best = score; outlet[i] = (sbyte)k; }
            }
        }
    }

    private void GatherWater()
    {
        flow = new float[DN];
        for (int i = 0; i < DN; i++) if (draining[i]) flow[i] = (0.10f + 1.9f * wet[i] * wet[i]) * CosLat[i / DW * 2];
        for (int o = orderCount - 1; o >= 0; o--)
        {
            int i = order[o];
            if (outlet[i] < 0) continue;
            int n = Neighbor(i, outlet[i]);
            if (draining[n]) flow[n] += flow[i];
        }
    }

    // ---------------------------------------------------------------- rivers

    private struct Spring { public int cell, order; public Point end; }

    private void DrawRivers()
    {
        float wanted = least * 2f, branch = least * 1.7f;
        var sources = new int[DN]; // the largest river that flows into a cell, plus one
        for (int o = 0; o < orderCount; o++)
        {
            int i = order[o];
            if (outlet[i] < 0) continue;
            int n = Neighbor(i, outlet[i]);
            if (draining[n] && (sources[n] == 0 || flow[i] > flow[sources[n] - 1])) sources[n] = i + 1;
        }
        var open = new Stack<Spring>();
        var mouths = new List<float>();
        for (int o = 0; o < orderCount; o++)
        {
            int i = order[o];
            if (outlet[i] < 0 || flow[i] < wanted || draining[Neighbor(i, outlet[i])]) continue;
            open.Push(new Spring { cell = i, end = new Point { x = i % DW + 0.5f + StepX[outlet[i]], y = i / DW + 0.5f + StepY[outlet[i]], flow = flow[i] } });
            mouths.Add(flow[i]);
        }
        mouths.Sort();
        float great = mouths.Count > 0 ? MathF.Max(least * 6f, mouths[Math.Max(0, mouths.Count - 1 - Math.Max(3, mouths.Count / 4))]) : 0f;
        var path = new List<Point>();
        while (open.Count > 0)
        {
            Spring start = open.Pop();
            path.Clear();
            path.Add(start.end);
            float x = start.end.x;
            int side = open.Count, cell = start.cell;
            while (cell >= 0 && MathF.Abs((0.5f - (cell / DW + 0.5f) / DH) * MathF.PI) < FrozenLatitude)
            {
                float cx = cell % DW + 0.5f;
                while (cx - x > DW * 0.5f) cx -= DW;
                while (x - cx > DW * 0.5f) cx += DW;
                x = cx;
                var here = new Point { x = cx, y = cell / DW + 0.5f, flow = flow[cell] };
                path.Add(here);
                int main = sources[cell] - 1;
                if (main < 0 || flow[main] < least) break;
                if (start.order < 4)
                    for (int k = 0; k < 8; k++)
                    {
                        int n = Neighbor(cell, k);
                        if (n >= 0 && n != main && draining[n] && outlet[n] == (k + 4) % 8 && flow[n] >= branch)
                            open.Push(new Spring { cell = n, order = start.order + 1, end = here });
                    }
                cell = main;
            }
            if (path.Count < (start.order == 0 ? 10 : 8)) { while (open.Count > side) open.Pop(); continue; }
            Rivers++;
            DrawRiver(path, start.order == 0, start.order == 0 && start.end.flow >= great);
        }
    }

    // Smooths the way through the cells, lets it swing and draws it from the mouth to the spring.
    private void DrawRiver(List<Point> path, bool reachesSea, bool isGreat)
    {
        const int Between = 4;
        Relax(path, 4);
        var line = new List<Point>((path.Count - 1) * Between + 1);
        for (int i = 0; i + 1 < path.Count; i++)
            for (int s = 0; s < Between; s++)
            {
                float t = s / (float)Between;
                line.Add(new Point { x = Mix(path[i].x, path[i + 1].x, t), y = Mix(path[i].y, path[i + 1].y, t), flow = Mix(path[i].flow, path[i + 1].flow, t) });
            }
        line.Add(path[path.Count - 1]);
        Relax(line, 5);

        // Bends grow with the river and vanish between mountains.
        float phase = (float)random.NextDouble() * 6.28f, second = (float)random.NextDouble() * 6.28f, turned = 0f;
        var swung = new List<Point>(line.Count);
        for (int i = 0; i < line.Count; i++)
        {
            Point a = line[Math.Max(0, i - 2)], b = line[Math.Min(line.Count - 1, i + 2)], p = line[i];
            float squeeze = Squeeze(p.y), dx = (b.x - a.x) * squeeze, dy = b.y - a.y, length = MathF.Sqrt(dx * dx + dy * dy) + 1e-5f;
            float wide = HalfWidth(p.flow) / Cell, steep = At(range, p), along = i / (float)Between;
            float ends = Clamp01(MathF.Min(along, (line.Count - 1 - i) / (float)Between) / 3f);
            turned += (1f / Between) / (0.55f + wide * 3.6f);
            // Winding stretches and calm ones follow each other, and no bend is like the last.
            float lively = 0.25f + 1.25f * Smooth(-0.35f, 0.5f, Noise(turned * 0.16f, phase, 3.3f));
            float swing = (0.22f + wide * 2.5f) * lively * (2.1f * Noise(turned * 0.42f, phase, second) + 0.7f * Noise(turned * 0.95f, second, phase)) * ends * (1f - Smooth(0.08f, 0.4f, steep));
            p.x -= dy / length * swing / squeeze;
            p.y += dx / length * swing;
            swung.Add(p);
        }

        int first = 0;
        if (reachesSea)
        {
            Point mouth = swung[Math.Min(Between, swung.Count - 1)];
            int into = CellAt(new Vec(0f, 1f, 0f));
            into = PictureCell(mouth);
            if (isGreat) Around(Direction(into), 0.10f, (c, d) => plume[c] = MathF.Max(plume[c], Smooth(1f, 0.05f, (d - Direction(into)).Length / 0.085f + 0.35f * Fbm(d, 24f, 3, 64)) * Clamp01(mouth.flow / (least * 25f) + 0.35f)));
            if (isGreat && random.NextDouble() < 0.62 && At(range, mouth) < 0.25f) first = BuildDelta(swung);
            else
                for (int i = 0; i < Math.Min(swung.Count, 5 * Between); i++)
                {   // the tide widens the mouth
                    Point p = swung[i];
                    float open = 1f - i / (5f * Between);
                    p.flow *= 1f + 3.2f * open * open;
                    swung[i] = p;
                }
        }
        for (int i = first + 1; i < swung.Count; i++)
        {
            float spring = Clamp01((swung.Count - 1 - i) / (float)(Between * 6)); // fades in from the spring
            DrawSegment(swung[i - 1], swung[i], 0.45f + 0.55f * spring);
        }
        PartAroundIslands(swung, first);
    }

    // Long islands where a great river crosses a plain: a second arm leaves and comes back.
    private void PartAroundIslands(List<Point> line, int first)
    {
        for (int i = first + 24; i + 40 < line.Count; i += 20 + random.Next(60))
        {
            Point p = line[i];
            float wide = HalfWidth(p.flow) / Cell;
            if (wide * Cell < 1.15f || At(range, p) > 0.12f || random.NextDouble() < 0.45) continue;
            int length = 12 + random.Next(16);
            float side = random.Next(2) == 0 ? 1f : -1f, far = wide * MathF.PI * Mix(0.9f, 1.5f, (float)random.NextDouble()) + 0.35f;
            Point previous = line[i];
            for (int k = 1; k <= length && i + k + 2 < line.Count; k++)
            {
                Point a = line[i + k - 2], b = line[i + k + 2], q = line[i + k];
                float squeeze = Squeeze(q.y), dx = (b.x - a.x) * squeeze, dy = b.y - a.y, l = MathF.Sqrt(dx * dx + dy * dy) + 1e-5f;
                float off = side * far * MathF.Sin(MathF.PI * k / length);
                q.x -= dy / l * off / squeeze; q.y += dx / l * off; q.flow *= 0.35f;
                DrawSegment(previous, q, 1f);
                previous = q;
            }
            i += length;
        }
    }

    // The river spreads into arms and pushes a fan of new land into the sea. Returns where on the line the arms begin.
    private int BuildDelta(List<Point> line)
    {
        Point mouth = line[4];
        float reach = Mix(2.6f, 5.6f, Clamp01(mouth.flow / (least * 45f))), squeeze = Squeeze(mouth.y), gone = 0f;
        int start = 4;
        while (start + 8 < line.Count && gone < reach)
        {
            float ax = (line[start + 1].x - line[start].x) * squeeze, ay = line[start + 1].y - line[start].y;
            gone += MathF.Sqrt(ax * ax + ay * ay);
            start++;
        }
        Point apex = line[start];
        float ox = (mouth.x - apex.x) * squeeze, oy = mouth.y - apex.y, away = MathF.Atan2(oy, ox), rim = reach * 1.55f, half = 0.95f;
        int arms = 4 + random.Next(4);
        float lobes = (float)random.NextDouble() * 6.28f;

        // New land, on the finer land grid
        int gx = (int)(apex.x * 2f), gy = (int)(apex.y * 2f), span = (int)(rim * 2.6f) + 2, wideSpan = (int)(span / squeeze);
        for (int y = Math.Max(0, gy - span); y <= Math.Min(H - 1, gy + span); y++)
        for (int x = gx - wideSpan; x <= gx + wideSpan; x++)
        {
            float rx = ((x + 0.5f) * 0.5f - apex.x) * squeeze, ry = (y + 0.5f) * 0.5f - apex.y, r = MathF.Sqrt(rx * rx + ry * ry);
            float angle = MathF.IEEERemainder(MathF.Atan2(ry, rx) - away, 2f * MathF.PI), across = MathF.Abs(angle) / (half * 1.12f);
            float edge = rim * (1f - 0.16f * across * across + 0.09f * MathF.Sin(angle * arms * 3.1f + lobes)) * Smooth(1.25f, 0.95f, across);
            float raise = MathF.Min(0.12f, (edge - r) * 0.06f);
            int c = y * W + (x % W + W) % W;
            if (raise > shore[c]) shore[c] = raise;
        }
        for (int a = 0; a < arms; a++)
        {
            float spread = arms == 1 ? 0f : (a / (arms - 1f) * 2f - 1f) * half * 0.92f + (float)(random.NextDouble() - 0.5) * 0.12f;
            float bend = (float)(random.NextDouble() - 0.5) * 0.7f, phase = (float)random.NextDouble() * 6.28f;
            const int Parts = 18;
            Point previous = apex;
            for (int k = 1; k <= Parts; k++)
            {
                float t = k / (float)Parts, r = rim * 1.06f * t, angle = away + spread * MathF.Pow(t, 0.55f) + bend * t * (1f - t) + 0.06f * MathF.Sin(t * 15f + phase);
                var p = new Point { x = apex.x + MathF.Cos(angle) * r / squeeze, y = apex.y + MathF.Sin(angle) * r, flow = apex.flow * (a == arms / 2 ? 0.4f : 0.12f) };
                DrawSegment(previous, p, 1f);
                previous = p;
            }
        }
        return start;
    }

    private static float Squeeze(float row) => MathF.Max(0.2f, MathF.Cos((0.5f - row / DH) * MathF.PI)); // columns are narrower toward the poles
    private static int PictureCell(Point p) => Math.Max(0, Math.Min(H - 1, (int)(p.y * 2f))) * W + ((int)MathF.Floor(p.x * 2f) % W + W) % W;
    private static float At(float[] values, Point p) => values[PictureCell(p)];

    private static void Relax(List<Point> line, int times)
    {
        for (int pass = 0; pass < times; pass++)
        {
            Point before = line[0];
            for (int i = 1; i + 1 < line.Count; i++)
            {
                Point here = line[i], next = line[i + 1], moved = here;
                moved.x = 0.25f * before.x + 0.5f * here.x + 0.25f * next.x;
                moved.y = 0.25f * before.y + 0.5f * here.y + 0.25f * next.y;
                line[i] = moved;
                before = here;
            }
        }
    }

    /// <summary>Half the width of a river in pixels of the picture.</summary>
    private float HalfWidth(float amount) => Broad * MathF.Max(Waterways(0.5f, 0.5f, 0.36f), MathF.Min(4.2f, 0.32f + 0.064f * MathF.Sqrt(amount)));

    private void DrawSegment(Point from, Point to, float strength)
    {
        float ax = from.x * Cell, ay = from.y * Cell, bx = to.x * Cell, by = to.y * Cell, squeeze = Squeeze((from.y + to.y) * 0.5f);
        float half = MathF.Max(HalfWidth(from.flow), HalfWidth(to.flow)), reach = half * 4f + 4f;
        int left = (int)MathF.Floor(MathF.Min(ax, bx) - reach / squeeze), right = (int)MathF.Ceiling(MathF.Max(ax, bx) + reach / squeeze);
        int top = Math.Max(0, (int)MathF.Floor(MathF.Min(ay, by) - reach)), bottom = Math.Min(MapHeight - 1, (int)MathF.Ceiling(MathF.Max(ay, by) + reach));
        float sx = (bx - ax) * squeeze, sy = by - ay, square = MathF.Max(1e-6f, sx * sx + sy * sy);
        for (int py = top; py <= bottom; py++)
        for (int px = left; px <= right; px++)
        {
            float rx = (px + 0.5f - ax) * squeeze, ry = py + 0.5f - ay, t = Clamp01((rx * sx + ry * sy) / square);
            float ox = rx - sx * t, oy = ry - sy * t, distance = MathF.Sqrt(ox * ox + oy * oy);
            if (distance > reach) continue;
            float wide = HalfWidth(Mix(from.flow, to.flow, t));
            int at = py * MapWidth + (px % MapWidth + MapWidth) % MapWidth;
            Raise(river, at, Clamp01(wide - distance + 0.5f) * strength);
            Raise(bank, at, Smooth(wide * 4f + 4f, wide, distance) * Clamp01(0.35f + wide * 0.4f));
        }
    }

    private static void Raise(byte[] target, int at, float value)
    {
        byte v = (byte)(Clamp01(value) * 255f + 0.5f);
        if (v > target[at]) target[at] = v;
    }
}
