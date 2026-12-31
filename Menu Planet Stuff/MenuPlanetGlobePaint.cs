using System;
using System.Threading.Tasks;

/// <summary>Turns the finished planet into the picture of its surface: seabed, biomes, mountains, water and ice.</summary>
public sealed partial class MenuPlanetGlobe
{
    private readonly struct Tone
    {
        public readonly float r, g, b;
        public Tone(float r, float g, float b) { this.r = r; this.g = g; this.b = b; }
        public static Tone operator *(Tone a, float s) => new Tone(a.r * s, a.g * s, a.b * s);
    }

    private static Tone Rgb(int r, int g, int b) => new Tone(r / 255f, g / 255f, b / 255f);
    private static Tone Blend(Tone a, Tone b, float t) => new Tone(a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t);

    // Colors of the land from cold to hot (rows) and from dry to wet (columns).
    private static readonly float[] WarmthSteps = { 0.06f, 0.16f, 0.27f, 0.42f, 0.60f, 0.82f, 1.05f, 1.36f };
    private static readonly Tone[,] Biomes =
    {
        { Rgb(226, 232, 238), Rgb(230, 236, 241), Rgb(233, 239, 244), Rgb(236, 241, 246), Rgb(238, 243, 248) },
        { Rgb(141, 135, 120), Rgb(131, 129, 108), Rgb(118, 122, 98), Rgb(110, 118, 94), Rgb(104, 114, 94) },
        { Rgb(146, 138, 108), Rgb(118, 121, 82), Rgb(80, 98, 66), Rgb(58, 82, 57), Rgb(50, 74, 54) },
        { Rgb(172, 158, 118), Rgb(142, 147, 90), Rgb(97, 124, 64), Rgb(66, 97, 48), Rgb(50, 82, 46) },
        { Rgb(206, 174, 122), Rgb(178, 161, 106), Rgb(118, 135, 72), Rgb(72, 104, 47), Rgb(46, 84, 40) },
        { Rgb(215, 179, 124), Rgb(196, 162, 104), Rgb(132, 138, 68), Rgb(62, 98, 40), Rgb(34, 74, 34) },
        { Rgb(215, 179, 124), Rgb(196, 162, 104), Rgb(132, 138, 68), Rgb(62, 98, 40), Rgb(34, 74, 34) },
        { Rgb(206, 138, 84), Rgb(196, 134, 78), Rgb(168, 138, 72), Rgb(98, 112, 44), Rgb(38, 78, 32) },
    };

    private static readonly Tone Snow = Rgb(240, 245, 250), Rock = Rgb(122, 111, 98), RedRock = Rgb(157, 113, 78), Lush = Rgb(74, 108, 46), Sand = Rgb(220, 202, 156);
    private static readonly Tone Abyss = Rgb(11, 32, 66), Deep = Rgb(17, 52, 94), Shallow = Rgb(43, 116, 142), Shoal = Rgb(94, 176, 172), Mud = Rgb(122, 128, 98);
    private static readonly Tone LakeDeep = Rgb(18, 58, 92), LakeRim = Rgb(46, 104, 124), River = Rgb(28, 72, 104), Brine = Rgb(76, 148, 148), SaltCrust = Rgb(226, 217, 198);
    private static readonly Tone Ash = Rgb(58, 48, 44), Obsidian = Rgb(28, 23, 23), Cinder = Rgb(94, 66, 52), Blood = Rgb(66, 24, 24), Crust = Rgb(38, 18, 14);

    private static Tone Biome(float warmth, float wetness)
    {
        int row = 0;
        while (row < WarmthSteps.Length - 2 && warmth > WarmthSteps[row + 1]) row++;
        float down = Smooth(0.18f, 0.82f, (warmth - WarmthSteps[row]) / (WarmthSteps[row + 1] - WarmthSteps[row]));
        float across = Clamp01(wetness) * 3.999f;
        int column = (int)across;
        float right = Smooth(0.15f, 0.85f, across - column);
        return Blend(Blend(Biomes[row, column], Biomes[row, column + 1], right), Blend(Biomes[row + 1, column], Biomes[row + 1, column + 1], right), down);
    }

    // Where a pixel of the picture lies between four cells of a grid.
    private struct Spot
    {
        public int a, b, c, d;
        public float wa, wb, wc, wd;
        public Spot(int px, int py, int columns, int rows)
        {
            float u = (px + 0.5f) * columns / MapWidth - 0.5f, v = Math.Max(0f, Math.Min(rows - 1.001f, (py + 0.5f) * rows / MapHeight - 0.5f));
            int x = (int)MathF.Floor(u), y = (int)v, right = (x + 1) % columns;
            float fx = u - x, fy = v - y;
            x = (x + columns) % columns;
            a = y * columns + x; b = y * columns + right; c = a + columns; d = b + columns;
            wa = (1f - fx) * (1f - fy); wb = fx * (1f - fy); wc = (1f - fx) * fy; wd = fx * fy;
        }
        public float Of(float[] v) => v[a] * wa + v[b] * wb + v[c] * wc + v[d] * wd;
    }

    // The sine and cosine of every column of the picture
    private static readonly float[] ColumnSine = new float[MapWidth], ColumnCosine = new float[MapWidth];

    private static void MeasureColumns()
    {
        for (int px = 0; px < MapWidth; px++)
        {
            double lon = (px + 0.5) / MapWidth * 2.0 * Math.PI - Math.PI;
            ColumnSine[px] = (float)Math.Sin(lon); ColumnCosine[px] = (float)Math.Cos(lon);
        }
    }

    private float[] coastLine, bumps;
    private short[] m80, m81, m82, m83, m84, m85, m86; // noise of the sea and of the lava worlds

    private void Paint()
    {
        const int Count = MapWidth * MapHeight;
        const float Pixel = MathF.PI / MapHeight;
        if (surface == null) { MeasureColumns(); surface = new byte[Count * 4]; relief = new byte[Count * 4]; coastLine = new float[Count]; bumps = new float[Count]; }
        float[] line = coastLine, ground = bumps;
        short[] m70 = Memory(70, Count), m71 = Memory(71, Count), m72 = Memory(72, Count), m73 = Memory(73, Count), m74 = Memory(74, Count), m75 = Memory(75, Count), m76 = Memory(76, Count);
        Parallel.For(0, MapHeight, py =>
        {
            float lat = (0.5f - (py + 0.5f) / MapHeight) * MathF.PI, high = MathF.Sin(lat), round = MathF.Cos(lat);
            for (int px = 0; px < MapWidth; px++)
            {
                int i = py * MapWidth + px;
                var spot = new Spot(px, py, W, H);
                float land = spot.Of(shore);
                var d = new Vec(round * ColumnCosine[px], high, round * ColumnSine[px]);
                if (MathF.Abs(land) < 0.25f) land += 0.030f * CoastNoise(m70, i, d);
                line[i] = land;
                ground[i] = 0f;
                if (land < -0.02f) continue;
                float belt = spot.Of(range);
                ground[i] = spot.Of(height) + spot.Of(flank) + (0.0020f + 0.085f * belt) * BumpNoise(m71, i, d);
            }
        });

        byte[] colors = surface, slopes = relief;
        float infernal = Clamp01((settings.style - 0.2f) / 0.3f), demonic = Clamp01((settings.style - 0.7f) / 0.3f);
        float steepness = 0.44f;
        m80 = Memory(80, Count); m81 = Memory(81, Count); m82 = Memory(82, Count);
        if (infernal > 0f) { m83 = Memory(83, Count); m84 = Memory(84, Count); m85 = Memory(85, Count); m86 = Memory(86, Count); }
        Parallel.For(0, MapHeight, py =>
        {
            float lat = (0.5f - (py + 0.5f) / MapHeight) * MathF.PI, high = MathF.Sin(lat), round = MathF.Cos(lat), narrow = MathF.Max(0.05f, round);
            int up = Math.Max(0, py - 1), down = Math.Min(MapHeight - 1, py + 1);
            for (int px = 0; px < MapWidth; px++)
            {
                int i = py * MapWidth + px, left = py * MapWidth + (px + MapWidth - 1) % MapWidth, right = py * MapWidth + (px + 1) % MapWidth;
                int above = up * MapWidth + px, below = down * MapWidth + px;
                var d = new Vec(round * ColumnCosine[px], high, round * ColumnSine[px]);
                var spot = new Spot(px, py, W, H);
                var air = new Spot(px, py, DW, DH);

                float cx = (line[right] - line[left]) * 0.5f, cy = (line[below] - line[above]) * 0.5f;
                float land = Clamp01(0.5f + line[i] / MathF.Max(0.004f, MathF.Sqrt(cx * cx + cy * cy)) * 0.8f);
                float east = (ground[right] - ground[left]) / (2f * Pixel * narrow) * steepness, north = (ground[above] - ground[below]) / (2f * Pixel) * steepness;
                float hollow = ground[left] + ground[right] + ground[above] + ground[below] - 4f * ground[i];
                float tall = ground[i], belt = spot.Of(range), inland = spot.Of(coast);
                float mottle = Fbm(m72, i, d, 48f, 3, 72), broadMottle = Fbm(m73, i, d, 12f, 3, 73);
                float warmth = air.Of(warm) + 0.035f * broadMottle + 0.030f * mottle, seaWarmth = warmth;
                float wetness = air.Of(wet) + 0.11f * broadMottle + 0.075f * mottle;
                warmth -= 0.26f * tall;

                Tone color = default;
                float shine = 0f, glow = 0f;
                if (land < 1f)
                {
                    color = Sea(i, d, inland, spot, seaWarmth, mottle, out shine);
                    if (infernal > 0f) { color = Blend(color, Lava(i, d, demonic, out glow), infernal); glow *= infernal; shine *= 1f - infernal; }
                }
                if (land > 0f)
                {
                    float iced = MathF.Max(Smooth(0.13f, 0.07f, warmth), 0.88f * Smooth(0.235f, 0.15f, warmth + 0.045f * mottle + 0.10f * broadMottle)); // snow lies in patches before it closes
                    Tone soil = Biome(warmth, wetness) * (1f + 0.10f * mottle + 0.05f * broadMottle);
                    // Dunes and the red plains of the deserts
                    float dry = Smooth(0.30f, 0.12f, wetness) * Smooth(0.35f, 0.6f, warmth);
                    if (dry > 0f)
                    {
                        soil = Blend(soil, Rgb(190, 124, 76), dry * 0.55f * Smooth(0.0f, 0.55f, DesertNoise(m74, i, d)));
                        soil *= 1f + dry * 0.10f * DuneNoise(m75, i, d);
                    }
                    // Rivers turn the land beside them green, most of all in the desert.
                    float damp = bank[i] / 255f;
                    if (damp > 0f) soil = Blend(soil, Blend(Lush, soil, 0.25f) * (1f + 0.12f * mottle), damp * (1f - iced) * Mix(0.35f, 0.92f, Smooth(0.5f, 0.15f, wetness)));
                    // Bare rock, then snow
                    float bare = Smooth(0.24f, 0.52f, tall + 0.05f * mottle) * Smooth(0.10f, 0.4f, belt + 0.1f);
                    soil = Blend(soil, Blend(Rock, RedRock, Smooth(0.42f, 0.18f, wetness) * Smooth(0.35f, 0.6f, warmth)) * (1f + 0.14f * mottle), bare * 0.85f * (1f - iced));
                    float snowline = 0.34f + 0.62f * MathF.Max(0f, warmth);
                    float snowed = Smooth(snowline, snowline + 0.10f, tall + 0.07f * mottle) * Smooth(0.75f, 0.45f, warmth);
                    soil = Blend(soil, Snow, MathF.Max(snowed, iced * 0.9f));
                    float beach = Smooth(0.0052f, 0.001f, inland) * Smooth(0.35f, 0.6f, warmth) * (1f - bare);
                    soil = Blend(soil, Sand, beach * 0.5f);
                    // Valleys lie in the shade, crests catch the light.
                    soil *= 1f - Math.Max(-0.20f, Math.Min(0.24f, hollow * 6.5f));
                    float landShine = 0.10f * iced, landGlow = 0f;
                    if (infernal > 0f) soil = Blend(soil, Scorched(i, d, tall, bare, mottle, demonic, damp, out landGlow), infernal);

                    float grain = 0.0022f * GrainNoise(m76, i, d);
                    float lakeEdge = spot.Of(lake) + grain, brineEdge = spot.Of(salt) + grain;
                    if (brineEdge > -0.012f && infernal < 1f)
                    {
                        float crust = Smooth(-0.0085f, -0.002f, brineEdge) * Smooth(0.30f, 0.45f, warmth);
                        soil = Blend(soil, SaltCrust * (1f + 0.06f * mottle), crust * 0.8f * (1f - infernal));
                    }
                    float water = river[i] / 255f * (1f - Smooth(0.0f, 0.004f, brineEdge));
                    Tone fresh = River;
                    float pooled = Clamp01(0.5f + lakeEdge / Pixel), brine = Clamp01(0.5f + brineEdge / Pixel);
                    if (pooled > 0f) { fresh = Blend(fresh, Blend(LakeRim, LakeDeep, Smooth(0.0005f, 0.0055f, lakeEdge)), pooled); water = MathF.Max(water, pooled); }
                    if (brine > 0f) { fresh = Blend(fresh, Blend(Blend(Brine, SaltCrust, 0.25f), Blend(Brine, Deep, 0.55f), Smooth(0f, 0.022f, brineEdge)), brine); water = MathF.Max(water, brine); }
                    if (water > 0f)
                    {
                        float frozen = Smooth(0.15f, 0.08f, warmth);
                        fresh = Blend(fresh, Rgb(202, 218, 228), frozen);
                        if (infernal > 0f) { fresh = Blend(fresh, Blend(Rgb(214, 84, 20), Rgb(190, 24, 20), demonic), infernal); landGlow = MathF.Max(landGlow, water * infernal); }
                        soil = Blend(soil, fresh, water * 0.94f);
                        landShine = Mix(landShine, (1f - frozen) * (1f - infernal), water);
                        east *= 1f - water; north *= 1f - water;
                    }
                    color = Blend(color, soil, land);
                    shine = Mix(shine, landShine, land); glow = Mix(glow, landGlow, land);
                }
                float pole = Smooth(0.03f, 0.12f, narrow);
                int o = ((MapHeight - 1 - py) * MapWidth + px) * 4;
                colors[o] = Byte(color.r); colors[o + 1] = Byte(color.g); colors[o + 2] = Byte(color.b); colors[o + 3] = Byte(shine);
                slopes[o] = Byte(0.5f + Limit(east * land * pole) * 0.5f); slopes[o + 1] = Byte(0.5f + Limit(north * land * pole) * 0.5f);
                slopes[o + 2] = Byte(land * (0.2f + 0.6f * tall)); slopes[o + 3] = Byte(glow);
            }
        });
    }

    private static float Limit(float slope) => slope / (1f + MathF.Abs(slope) * 0.75f);
    private static byte Byte(float v) => (byte)(Clamp01(v) * 255f + 0.5f);

    // Bright over the shelf, blue on the slope, dark over the deep, with the faint ridges of the seabed.
    private Tone Sea(int i, Vec d, float inland, in Spot spot, float warmth, float mottle, out float shine)
    {
        float away = MathF.Max(0f, -inland), wide = spot.Of(shelf);
        float shelfDepth = away / wide + 0.22f * mottle * Clamp01(away / (wide * 0.3f));
        float ridge = RidgeNoise(m80, i, d), hills = SeabedNoise(m81, i, d);
        Tone sea = Blend(Deep, Abyss, Clamp01(Smooth(1.2f, 5f, away / (0.03f + wide * 0.5f)) * 0.95f - 0.35f * Smooth(0.45f, 0.9f, ridge) + 0.16f * hills));
        float tropics = Smooth(0.30f, 0.75f, warmth);
        sea = Blend(sea, Blend(Rgb(38, 92, 116), Shallow, tropics), Smooth(1.25f, 0.45f, shelfDepth) * 0.92f);
        float shoal = Smooth(0.42f, 0.02f, away / MathF.Min(wide, 0.045f)) * (0.65f + 0.35f * Smooth(-0.3f, 0.4f, mottle));
        sea = Blend(sea, Blend(Rgb(74, 128, 138), Shoal, tropics), shoal * Mix(0.55f, 0.9f, tropics));
        sea *= 0.97f + 0.05f * hills;
        float muddy = spot.Of(plume);
        if (muddy > 0f) sea = Blend(sea, Blend(Shallow, Mud, 0.6f), muddy * 0.62f);

        // Pack ice breaks up into floes at its edge.
        float ice = warmth + 0.02f * mottle, solid = Smooth(0.085f, 0.055f, ice);
        if (ice < 0.17f)
        {
            float floes = Smooth(0.10f, 0.42f, Fbm(m82, i, d, 58f, 2, 82) + Mix(0.75f, -0.45f, Smooth(0.07f, 0.16f, ice)));
            solid = MathF.Max(solid, floes * Smooth(0.17f, 0.13f, ice));
        }
        sea = Blend(sea, Rgb(222, 232, 240) * (1f + 0.05f * mottle), solid * 0.96f);
        shine = 1f - solid * 0.9f;
        return sea;
    }

    // Dark crust with bright cracks
    private Tone Lava(int i, Vec d, float demonic, out float glow)
    {
        float cracks = Smooth(0.45f, 0.95f, Crests(m83, i, d, 8f, 4, 83)), heat = Clamp01(cracks * (0.55f + 0.6f * Smooth(-0.4f, 0.5f, Fbm(m84, i, d, 3f, 3, 84))));
        glow = heat;
        return Blend(Crust, Blend(Rgb(232, 98, 22), Rgb(206, 26, 20), demonic), heat);
    }

    private Tone Scorched(int i, Vec d, float tall, float bare, float mottle, float demonic, float damp, out float glow)
    {
        Tone land = Blend(Ash, Cinder, Smooth(-0.3f, 0.5f, Fbm(m85, i, d, 6f, 3, 85)));
        land = Blend(land, Obsidian, MathF.Max(bare, Smooth(0.25f, 0.7f, tall)));
        land = Blend(land, Blood, demonic * 0.5f) * (1f + 0.16f * mottle);
        glow = Smooth(0.72f, 0.95f, Crests(m86, i, d, 11f, 3, 86)) * Mix(0.35f, 0.7f, demonic) * (1f - bare);
        glow = MathF.Max(glow, damp * 0.18f);
        return Blend(land, Blend(Rgb(226, 90, 24), Rgb(196, 22, 20), demonic), glow);
    }
}
