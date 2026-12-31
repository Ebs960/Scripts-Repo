using System;
using System.Collections.Generic;
using System.Threading.Tasks;

/// <summary>
/// The planet in the menu, made in one go: land, mountains, climate, lakes, rivers and the finished picture of the
/// surface. Everything is worked out on the CPU without Unity objects, so it runs on a background thread and looks
/// the same everywhere. This part holds the settings, the grids and the noise. The other parts are
/// MenuPlanetGlobeLand (coasts and relief), MenuPlanetWaters (climate, lakes and rivers), MenuPlanetGlobePaint
/// (colors) and MenuPlanetGlobeClouds.
/// </summary>
public sealed partial class MenuPlanetGlobe
{
    public struct Settings
    {
        public float seed;
        public int land;        // the order of WorldLandShare: Archipelago, Islands, Standard, Large Continents, Pangaea, Terrestrial
        public int terrain;     // 0 flat to 4 alpine
        public int waterways;   // 0 sparse, 1 standard, 2 abundant
        public float temperature, moisture; // 0 to 1
        public float style;     // 0 normal, 0.5 infernal, 1 demonic
    }

    /// <summary>Size of the finished picture. Its first row is the south pole, as Unity expects it.</summary>
    public const int MapWidth = 2048, MapHeight = 1024;

    /// <summary>Color of the ground, and in the last byte how much it shines like water.</summary>
    public byte[] surface;
    /// <summary>Slope to the east and to the north, height, and glow of lava.</summary>
    public byte[] relief;

    public float LandShare { get; private set; }
    /// <summary>How far the sea had to rise (above zero) or fall to give the wanted share of land.</summary>
    public float SeaLevel { get; private set; }
    public int Rivers { get; private set; }
    public int Lakes { get; private set; }

    // The land grid has half the resolution of the picture. Its first row is the north pole.
    private const int W = MapWidth / 2, H = MapHeight / 2, N = W * H;

    private Settings settings;
    private Random random;
    private Vec seedOffset;

    private static readonly float[] SinLat = new float[H], CosLat = new float[H], SinLon = new float[W], CosLon = new float[W];

    static MenuPlanetGlobe()
    {
        for (int y = 0; y < H; y++) { double a = (0.5 - (y + 0.5) / H) * Math.PI; SinLat[y] = (float)Math.Sin(a); CosLat[y] = (float)Math.Cos(a); }
        for (int x = 0; x < W; x++) { double a = (x + 0.5) / W * 2.0 * Math.PI - Math.PI; SinLon[x] = (float)Math.Sin(a); CosLon[x] = (float)Math.Cos(a); }
        var shuffle = new Random(20260);
        for (int i = 0; i < 256; i++) Shuffled[i] = (byte)i;
        for (int i = 255; i > 0; i--) { int j = shuffle.Next(i + 1); byte t = Shuffled[i]; Shuffled[i] = Shuffled[j]; Shuffled[j] = t; }
        for (int i = 0; i < 256; i++) Shuffled[i + 256] = Shuffled[i];
    }

    /// <summary>
    /// Makes the planet for the settings. Whatever has not changed since the last call on the same object is kept:
    /// another climate does not move the coasts, and other waterways do not move the mountains.
    /// </summary>
    public void Make(Settings next)
    {
        bool newLand = field == null || next.seed != settings.seed || next.land != settings.land;
        bool newRelief = newLand || next.terrain != settings.terrain;
        bool newClimate = newRelief || next.temperature != settings.temperature || next.moisture != settings.moisture;
        bool newWaters = newClimate || next.waterways != settings.waterways;
        bool newSky = clouds == null || next.seed != settings.seed;
        settings = next;
        if (newSky) GatherClouds();
        if (newLand) RaiseLand();
        if (newRelief) RaiseMountains();
        if (newClimate) BlowWinds();
        if (newWaters) LetWaterFlow();
        Paint();
    }

    // Every step draws from its own series of random numbers, so that one step cannot disturb the next.
    private void Reseed(int step)
    {
        int seed = (int)(settings.seed * 1000f % 1000000000f);
        random = new Random(unchecked(seed * 486187739 + step * 7919));
        var offsets = new Random(unchecked(seed * 73856093 ^ 19349663));
        seedOffset = new Vec((float)offsets.NextDouble() * 200f, (float)offsets.NextDouble() * 200f, (float)offsets.NextDouble() * 200f);
    }

    private float Between(float from, float to) => from + (to - from) * (float)random.NextDouble();

    // ---------------------------------------------------------------- directions on the globe

    private readonly struct Vec
    {
        public readonly float x, y, z;
        public Vec(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vec operator +(Vec a, Vec b) => new Vec(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vec operator -(Vec a, Vec b) => new Vec(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vec operator *(Vec a, float s) => new Vec(a.x * s, a.y * s, a.z * s);
        public float Dot(Vec o) => x * o.x + y * o.y + z * o.z;
        public Vec Cross(Vec o) => new Vec(y * o.z - z * o.y, z * o.x - x * o.z, x * o.y - y * o.x);
        public float Length => MathF.Sqrt(x * x + y * y + z * z);
        public Vec Unit { get { float l = Length; return l > 1e-9f ? this * (1f / l) : new Vec(0f, 1f, 0f); } }
    }

    private static Vec Direction(int x, int y) => new Vec(CosLat[y] * CosLon[x], SinLat[y], CosLat[y] * SinLon[x]);
    private static Vec Direction(int cell) => Direction(cell % W, cell / W);

    /// <summary>The way east at a point.</summary>
    private static Vec East(Vec at) { float l = MathF.Sqrt(at.x * at.x + at.z * at.z); return l > 1e-6f ? new Vec(-at.z / l, 0f, at.x / l) : new Vec(1f, 0f, 0f); }
    private static Vec North(Vec at) => East(at).Cross(at);

    private static Vec Heading(Vec at, float angle) => (East(at) * MathF.Cos(angle) + North(at) * MathF.Sin(angle)).Unit;

    /// <summary>The point reached after the given arc along a heading, and the heading there.</summary>
    private static Vec Walk(Vec at, ref Vec heading, float arc)
    {
        float c = MathF.Cos(arc), s = MathF.Sin(arc);
        Vec next = (at * c + heading * s).Unit;
        heading = (heading * c - at * s).Unit;
        return next;
    }

    private static Vec Turn(Vec at, Vec heading, float angle) => (heading * MathF.Cos(angle) + at.Cross(heading) * MathF.Sin(angle)).Unit;

    private Vec AnyDirection(float farthestSine = 1f)
    {
        float y = Between(-farthestSine, farthestSine), a = Between(0f, 2f * MathF.PI), c = MathF.Sqrt(MathF.Max(0f, 1f - y * y));
        return new Vec(c * MathF.Cos(a), y, c * MathF.Sin(a));
    }

    private static int CellAt(Vec d)
    {
        int x = (int)((MathF.Atan2(d.z, d.x) / (2f * MathF.PI) + 0.5f) * W), y = (int)((0.5f - MathF.Asin(Math.Max(-1f, Math.Min(1f, d.y))) / MathF.PI) * H);
        return Math.Max(0, Math.Min(H - 1, y)) * W + (x % W + W) % W;
    }

    private delegate void CellAction(int cell, Vec direction);

    /// <summary>Visits every cell of the land grid within the given arc of a point.</summary>
    private static void Around(Vec center, float arc, CellAction action)
    {
        float lat = MathF.Asin(Math.Max(-1f, Math.Min(1f, center.y))), lon = MathF.Atan2(center.z, center.x);
        int top = Math.Max(0, (int)((0.5f - (lat + arc) / MathF.PI) * H)), bottom = Math.Min(H - 1, (int)((0.5f - (lat - arc) / MathF.PI) * H) + 1);
        float least = MathF.Cos(arc);
        for (int y = top; y <= bottom; y++)
        {
            float room = CosLat[y] > 0.02f ? arc * 1.6f / CosLat[y] : 4f;
            if (MathF.Abs(lat) + arc > 1.4f) room = 4f;
            int half = Math.Min(W / 2, (int)(room / (2f * MathF.PI) * W) + 1), middle = (int)((lon / (2f * MathF.PI) + 0.5f) * W);
            for (int o = -half; o < half; o++)
            {
                int x = ((middle + o) % W + W) % W;
                Vec d = Direction(x, y);
                if (d.Dot(center) >= least) action(y * W + x, d);
            }
        }
    }

    // ---------------------------------------------------------------- numbers and noise

    private static float Mix(float a, float b, float t) => a + (b - a) * t;
    private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    private static float Smooth(float from, float to, float v) { float t = Clamp01((v - from) / (to - from)); return t * t * (3f - 2f * t); }
    private static float Bell(float v) => MathF.Exp(-v * v);

    private static readonly byte[] Shuffled = new byte[512];

    private static float Slope(int hash, float x, float y, float z)
    {
        int h = hash & 15;
        float u = h < 8 ? x : y, v = h < 4 ? y : h == 12 || h == 14 ? x : z;
        return ((h & 1) == 0 ? u : -u) + ((h & 2) == 0 ? v : -v);
    }

    // Gradient noise, about -1 to 1.
    private static float Noise(float x, float y, float z)
    {
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y), iz = (int)MathF.Floor(z);
        x -= ix; y -= iy; z -= iz;
        ix &= 255; iy &= 255; iz &= 255;
        float u = x * x * x * (x * (x * 6f - 15f) + 10f), v = y * y * y * (y * (y * 6f - 15f) + 10f), w = z * z * z * (z * (z * 6f - 15f) + 10f);
        byte[] p = Shuffled;
        int a = p[ix] + iy, aa = p[a] + iz, ab = p[a + 1 & 511] + iz, b = p[ix + 1] + iy, ba = p[b] + iz, bb = p[b + 1 & 511] + iz;
        return Mix(
            Mix(Mix(Slope(p[aa], x, y, z), Slope(p[ba], x - 1f, y, z), u), Mix(Slope(p[ab], x, y - 1f, z), Slope(p[bb], x - 1f, y - 1f, z), u), v),
            Mix(Mix(Slope(p[aa + 1 & 511], x, y, z - 1f), Slope(p[ba + 1 & 511], x - 1f, y, z - 1f), u), Mix(Slope(p[ab + 1 & 511], x, y - 1f, z - 1f), Slope(p[bb + 1 & 511], x - 1f, y - 1f, z - 1f), u), v), w);
    }

    /// <summary>Layers of noise around zero, mostly between -1 and 1. The channel keeps two noises of one planet apart.</summary>
    private float Fbm(Vec d, float scale, int layers, int channel)
    {
        float x = d.x * scale + seedOffset.x + channel * 17.3f, y = d.y * scale + seedOffset.y + channel * 31.7f, z = d.z * scale + seedOffset.z + channel * 5.9f;
        float sum = 0f, weight = 0.9f;
        for (int i = 0; i < layers; i++)
        {
            sum += weight * Noise(x, y, z);
            weight *= 0.5f;
            float turned = 1.6f * x - 1.2f * z; // turning every layer hides the lattice
            z = 1.2f * x + 1.6f * z + 7.1f;
            x = turned + 3.7f;
            y = y * 2f + 11.3f;
        }
        return sum;
    }

    /// <summary>Sharp crests, 0 to 1.</summary>
    private float Crests(Vec d, float scale, int layers, int channel)
    {
        float x = d.x * scale + seedOffset.x + channel * 17.3f, y = d.y * scale + seedOffset.y + channel * 31.7f, z = d.z * scale + seedOffset.z + channel * 5.9f;
        float sum = 0f, weight = 0.55f, all = 0f, before = 1f;
        for (int i = 0; i < layers; i++)
        {
            float v = 1f - MathF.Abs(Noise(x, y, z)) * 1.5f;
            v = v < 0f ? 0f : v * v;
            sum += weight * v * before;
            all += weight;
            before = Clamp01(v * 1.6f);
            weight *= 0.5f;
            float turned = 1.6f * x - 1.2f * z;
            z = 1.2f * x + 1.6f * z + 7.1f;
            x = turned + 3.7f;
            y = y * 2f + 11.3f;
        }
        return sum / all;
    }

    // ---------------------------------------------------------------- heap

    private sealed class Heap
    {
        private float[] keys;
        private int[] values;
        private int size;

        public Heap(int capacity) { keys = new float[Math.Max(16, capacity)]; values = new int[keys.Length]; }

        public void Push(float key, int value)
        {
            if (size == keys.Length) { Array.Resize(ref keys, size * 2); Array.Resize(ref values, size * 2); }
            int at = size++;
            while (at > 0)
            {
                int parent = (at - 1) >> 1;
                if (keys[parent] <= key) break;
                keys[at] = keys[parent]; values[at] = values[parent];
                at = parent;
            }
            keys[at] = key; values[at] = value;
        }

        public bool Pop(out float key, out int value)
        {
            if (size == 0) { key = 0f; value = -1; return false; }
            key = keys[0]; value = values[0];
            float lastKey = keys[--size]; int lastValue = values[size], at = 0;
            while (true)
            {
                int child = at * 2 + 1;
                if (child >= size) break;
                if (child + 1 < size && keys[child + 1] < keys[child]) child++;
                if (keys[child] >= lastKey) break;
                keys[at] = keys[child]; values[at] = values[child];
                at = child;
            }
            keys[at] = lastKey; values[at] = lastValue;
            return true;
        }
    }
}
