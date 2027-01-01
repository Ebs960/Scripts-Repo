using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>What a shot comes down on.</summary>
public enum BattleShotGround { Land, Water, Nothing }

/// <summary>
/// Smoke, fire, dust, sparks, water and light of everything that is fired in a tactical battle. Every bit is a small picture
/// that faces the camera; all of them are drawn at once as one mesh.
/// </summary>
public sealed class BattleShotEffects
{
    private enum Look { Glow = 0, Smoke = 1, Streak = 2, Fire = 3, Ring = 4, Beam = 5, Clod = 6 }

    private struct Bit
    {
        public Look look;
        public Vector3 at, speed, end;
        public float drag, weight, size, grown, age, life, turn, spin, seed, far;
        public Color color, later;  // rgb above 1 shines
        public float light;         // 1 = shines by itself, 0 = lit by the sun
    }

    private const int Most = 1800;
    private readonly List<Bit> bits = new List<Bit>(256);
    private readonly List<Bit> passing = new List<Bit>(32); // drawn once: tracers and the like, which belong to a moving shot
    private readonly System.Random random = new System.Random(4711);

    public bool Any => bits.Count > 0 || passing.Count > 0;
    public void Clear() { bits.Clear(); passing.Clear(); }

    private float Range(float from, float to) => from + (to - from) * (float)random.NextDouble();
    private Vector3 Ball() { Vector3 v; do v = new Vector3(Range(-1f, 1f), Range(-1f, 1f), Range(-1f, 1f)); while (v.sqrMagnitude > 1f); return v; }

    private void Add(Look look, Vector3 at, Vector3 speed, float size, float grown, float life, Color color, Color later, float light, float drag = 0f, float weight = 0f, float delay = 0f)
    {
        if (bits.Count >= Most) return;
        bits.Add(new Bit { look = look, at = at, speed = speed, size = size, grown = grown, life = life, color = color, later = later, light = light,
            drag = drag, weight = weight, age = -delay, turn = Range(0f, 6.28f), spin = Range(-0.8f, 0.8f), seed = Range(0f, 50f) });
    }

    private static Color Fade(Color color, float alpha) => new Color(color.r, color.g, color.b, alpha);
    private static readonly Color Earth = new Color(0.235f, 0.195f, 0.135f, 0.5f), Foam = new Color(0.80f, 0.88f, 0.92f, 0.6f);

    // ---------------------------------------------------------------- building blocks

    public void Glow(Vector3 at, float size, float life, Color color) => Add(Look.Glow, at, Vector3.zero, size, size * 1.25f, life, color, Fade(color, 0f), 1f);
    public void Ring(Vector3 at, float size, float life, Color color) => Add(Look.Ring, at, Vector3.zero, size * 0.2f, size, life, color, Fade(color, 0f), 1f, 3f);

    public void Smoke(Vector3 at, Vector3 speed, float size, float grown, float life, Color color, float delay = 0f) =>
        Add(Look.Smoke, at, speed, size, grown, life, color, Fade(color, 0f), 0f, 2.6f, -0.35f, delay);

    public void Sparks(Vector3 at, Vector3 towards, int count, float speed, Color color, float size = 0.05f)
    {
        for (int i = 0; i < count; i++)
            Add(Look.Streak, at, (towards + Ball() * 0.9f) * (speed * Range(0.35f, 1f)), size, size * 0.4f, Range(0.16f, 0.5f), color, Fade(color, 0f), 1f, 1.6f, 9f);
    }

    /// <summary>Earth, or water, thrown up by something that comes down.</summary>
    public void Burst(Vector3 at, float size, BattleShotGround ground)
    {
        if (ground == BattleShotGround.Nothing) return;
        bool water = ground == BattleShotGround.Water;
        Color color = water ? Foam : Earth;
        int clods = Mathf.RoundToInt(6f + 16f * size), puffs = Mathf.RoundToInt(5f + 10f * size);
        for (int i = 0; i < clods; i++)
        {
            Vector3 up = new Vector3(Range(-0.55f, 0.55f), Range(0.7f, 1.35f), Range(-0.55f, 0.55f)) * (Range(2f, 5.2f) * Mathf.Sqrt(size) * (water ? 1.35f : 1f));
            if (water) Add(Look.Streak, at, up, 0.10f + 0.07f * size, 0.05f, Range(0.5f, 1f), new Color(0.85f, 0.93f, 0.97f, 0.8f), new Color(0.8f, 0.9f, 0.95f, 0f), 0f, 0.4f, 9.5f);
            else Add(Look.Clod, at, up, Range(0.07f, 0.18f) * (0.7f + 0.5f * size), Range(0.04f, 0.09f), Range(0.5f, 1f), new Color(0.17f, 0.125f, 0.085f, 1f), new Color(0.17f, 0.125f, 0.085f, 0.9f), 0f, 0.3f, 9.8f);
        }
        for (int i = 0; i < puffs; i++)
        {
            // Most of it shoots up in jets, the rest rolls outward over the ground.
            bool jet = i % 3 != 0;
            float angle = Range(0f, 6.2831853f), force = Mathf.Sqrt(size);
            Vector3 way = jet ? new Vector3(Range(-0.42f, 0.42f), 1f, Range(-0.42f, 0.42f)) * (Range(1.6f, water ? 6.8f : 5.2f) * force)
                : new Vector3(Mathf.Cos(angle), 0.18f, Mathf.Sin(angle)) * (Range(1.6f, 3.2f) * force);
            float thick = Range(0.75f, 1.15f);
            Add(Look.Smoke, at + Ball() * (0.16f * size), way, 0.16f * size + 0.06f, (jet ? Range(0.45f, 0.85f) : Range(0.7f, 1.1f)) * size + 0.12f, Range(0.8f, 1.9f) * (0.75f + 0.3f * size),
                new Color(color.r * thick, color.g * thick, color.b * thick, color.a), Fade(color, 0f), 0f, 2.1f, water ? 3.4f : 0.9f);
        }
    }

    // ---------------------------------------------------------------- firing

    /// <summary>The flash of a gun, and the white smoke of black powder if it burns any.</summary>
    public void Muzzle(Vector3 at, Vector3 towards, float size, float powder)
    {
        Add(Look.Glow, at, Vector3.zero, size * 1.5f, size * 2.1f, 0.09f, new Color(3.2f, 1.9f, 0.7f, 0.9f), new Color(2f, 0.8f, 0.2f, 0f), 1f);
        for (int i = 0; i < 4; i++)
            Add(Look.Fire, at + towards * (size * 0.25f * i), towards * (size * Range(2f, 5f)) + Ball() * size, size * (0.55f - 0.08f * i), size * 0.3f, Range(0.07f, 0.13f), new Color(3.4f, 2.2f, 0.9f, 1f), new Color(2.4f, 0.8f, 0.2f, 0f), 1f, 6f);
        int puffs = Mathf.RoundToInt(powder * 7f);
        for (int i = 0; i < puffs; i++)
        {
            float shade = Range(0.72f, 0.92f);
            Smoke(at + towards * (size * Range(0f, 0.9f)), towards * (size * Range(1.2f, 6f)) + Ball() * (size * 0.8f), size * Range(0.35f, 0.6f), size * Range(1.3f, 2.3f), Range(1f, 2.3f), new Color(shade, shade, shade * 0.98f, 0.5f), Range(0f, 0.05f));
        }
    }

    public void Exhaust(Vector3 at, Vector3 back, float size)
    {
        Add(Look.Fire, at, back * 1.5f, size * 0.5f, size * 0.2f, 0.10f, new Color(3f, 1.7f, 0.6f, 0.9f), new Color(2f, 0.6f, 0.15f, 0f), 1f, 3f);
        float shade = Range(0.62f, 0.78f);
        Smoke(at, back * 0.8f + Ball() * 0.25f, size * 0.45f, size * Range(1.2f, 1.9f), Range(0.9f, 1.7f), new Color(shade, shade, shade, 0.42f));
    }

    public void Flame(Vector3 at) => Add(Look.Fire, at, Vector3.up * 0.6f + Ball() * 0.2f, 0.17f, 0.05f, Range(0.16f, 0.32f), new Color(3f, 1.5f, 0.4f, 0.9f), new Color(1.8f, 0.4f, 0.1f, 0f), 1f);
    public void Wake(Vector3 at) => Add(Look.Smoke, at, Ball() * 0.15f, 0.14f, 0.5f, Range(0.7f, 1.3f), Fade(Foam, 0.5f), Fade(Foam, 0f), 0f, 2f);

    // ---------------------------------------------------------------- hitting

    public void Explosion(Vector3 at, float size, BattleShotGround ground)
    {
        Add(Look.Glow, at, Vector3.zero, size * 2.4f, size * 3.2f, 0.16f, new Color(3.4f, 2.1f, 0.9f, 0.85f), new Color(2f, 0.7f, 0.2f, 0f), 1f);
        int flames = Mathf.RoundToInt(9f + 5f * size), clouds = Mathf.RoundToInt(8f + 6f * size);
        for (int i = 0; i < flames; i++)
        {
            Vector3 way = Ball(); way.y = Mathf.Abs(way.y) * 0.9f + 0.1f;
            Add(Look.Fire, at + way * (0.3f * size), way * (size * Range(2f, 5f)), size * Range(0.45f, 0.8f), size * Range(1.0f, 1.6f), Range(0.28f, 0.6f), new Color(3.2f, 2.0f, 0.75f, 1f), new Color(1.3f, 0.28f, 0.05f, 0f), 1f, 4.5f, -1.2f);
        }
        for (int i = 0; i < clouds; i++)
        {
            Vector3 way = Ball(); way.y = Mathf.Abs(way.y) + 0.25f;
            float shade = Range(0.09f, 0.22f);
            Smoke(at + way * (0.35f * size), way * (size * Range(1.2f, 3.4f)) + Vector3.up * (size * 0.8f), size * 0.5f, size * Range(1.5f, 2.5f), Range(1.3f, 2.8f), new Color(shade, shade * 0.95f, shade * 0.9f, 0.62f), Range(0.03f, 0.16f));
        }
        Sparks(at, Vector3.up * 0.5f, Mathf.RoundToInt(10f + 10f * size), 7f * Mathf.Sqrt(size), new Color(3f, 1.5f, 0.45f, 1f), 0.055f);
        if (ground != BattleShotGround.Nothing) Burst(at, size * 1.25f, ground);
    }

    /// <summary>A burst of light: lasers, plasma and stranger things.</summary>
    public void Energy(Vector3 at, float size, Color color, bool burns)
    {
        Color core = new Color(Mathf.Lerp(color.r, 3.4f, 0.55f), Mathf.Lerp(color.g, 3.4f, 0.55f), Mathf.Lerp(color.b, 3.4f, 0.55f), 0.95f);
        Glow(at, size * 1.1f, 0.10f, core);
        Glow(at, size * 2.4f, 0.24f, Fade(color, 0.55f));
        Ring(at, size * 2f, 0.28f, Fade(color, 0.6f));
        Sparks(at, Vector3.up * 0.4f, Mathf.RoundToInt(7f + 9f * size), 5f * Mathf.Sqrt(size) + 1f, color, 0.045f);
        if (!burns) return;
        for (int i = 0; i < 3 + 3 * size; i++)
            Smoke(at + Ball() * 0.1f, Vector3.up * Range(0.5f, 1.3f) + Ball() * 0.4f, 0.12f * size + 0.05f, 0.6f * size + 0.15f, Range(0.5f, 1.1f), new Color(0.28f, 0.28f, 0.30f, 0.38f), Range(0f, 0.1f));
    }

    /// <summary>Everything is pulled in, then it lets go.</summary>
    public void Implosion(Vector3 at, float size, Color color)
    {
        for (int i = 0; i < 26; i++)
        {
            Vector3 way = Ball().normalized * (size * Range(1.2f, 2.2f));
            Add(Look.Streak, at + way, way * -3.2f, 0.06f, 0.02f, 0.3f, color, Fade(color, 0.3f), 1f);
        }
        Add(Look.Smoke, at, Vector3.zero, size * 0.3f, size * 2f, 0.9f, new Color(0.01f, 0f, 0.02f, 0.95f), new Color(0.03f, 0f, 0.05f, 0f), 1f);
        Add(Look.Ring, at, Vector3.zero, size * 0.3f, size * 3.6f, 0.55f, Fade(color, 0.9f), Fade(color, 0f), 1f, 2f, 0f, 0.28f);
        Add(Look.Glow, at, Vector3.zero, size * 1.2f, size * 3f, 0.3f, Fade(color, 0.8f), Fade(color, 0f), 1f, 0f, 0f, 0.26f);
    }

    public void Beam(Vector3 from, Vector3 to, float width, float life, Color color)
    {
        if (bits.Count >= Most) return;
        bits.Add(new Bit { look = Look.Beam, at = from, end = to, size = width, grown = width * 0.35f, life = life, color = color, later = Fade(color, 0f), light = 1f, seed = Range(0f, 50f) });
    }

    /// <summary>For this picture only.</summary>
    public void Tracer(Vector3 tail, Vector3 head, float width, Color color) =>
        passing.Add(new Bit { look = Look.Beam, at = tail, end = head, size = width, grown = width, life = 1f, color = color, later = color, light = 1f, seed = -1f });
    public void Shine(Vector3 at, float size, Color color) =>
        passing.Add(new Bit { look = Look.Glow, at = at, size = size, grown = size, life = 1f, color = color, later = color, light = 1f });

    // ---------------------------------------------------------------- moving and drawing

    public void Step(float dt)
    {
        int kept = 0;
        for (int i = 0; i < bits.Count; i++)
        {
            Bit bit = bits[i];
            bit.age += dt;
            if (bit.age >= bit.life) continue;
            if (bit.age > 0f && bit.look != Look.Beam)
            {
                bit.speed *= Mathf.Exp(-bit.drag * dt);
                bit.speed.y -= bit.weight * dt;
                bit.at += bit.speed * dt;
                bit.turn += bit.spin * dt;
            }
            bits[kept++] = bit;
        }
        bits.RemoveRange(kept, bits.Count - kept);
    }

    public readonly List<Vector3> Corners = new List<Vector3>();
    public readonly List<Vector4> Places = new List<Vector4>();  // uv, look, seed
    public readonly List<Vector4> Colors = new List<Vector4>();
    public readonly List<Vector2> States = new List<Vector2>();  // part of its life, shines by itself
    public readonly List<int> Triangles = new List<int>();
    private readonly List<Bit> order = new List<Bit>();
    private static readonly Comparison<Bit> FarthestFirst = (a, b) => b.far.CompareTo(a.far);

    /// <summary>Fills the lists above for a camera. Places are relative to the origin.</summary>
    public void Draw(Vector3 origin, Vector3 eye, Vector3 right, Vector3 up, Vector3 forward)
    {
        Corners.Clear(); Places.Clear(); Colors.Clear(); States.Clear(); Triangles.Clear(); order.Clear();
        foreach (Bit one in bits) if (one.age >= 0f) { Bit bit = one; bit.far = Vector3.Dot(bit.at - eye, forward); order.Add(bit); }
        foreach (Bit one in passing) { Bit bit = one; bit.far = Vector3.Dot(bit.at - eye, forward); order.Add(bit); }
        passing.Clear();
        order.Sort(FarthestFirst);
        foreach (Bit bit in order)
        {
            float part = bit.age / bit.life, size = Mathf.Lerp(bit.size, bit.grown, 1f - (1f - part) * (1f - part));
            Vector3 x, y, middle = bit.at;
            if (bit.look == Look.Beam || bit.look == Look.Streak)
            {
                Vector3 along = bit.look == Look.Beam ? (bit.end - bit.at) * 0.5f : bit.speed * 0.035f;
                if (bit.look == Look.Beam) middle = (bit.at + bit.end) * 0.5f;
                if (along.sqrMagnitude < size * size) along = (along.sqrMagnitude > 1e-8f ? along.normalized : up) * size;
                x = Vector3.Cross(along, middle - eye);
                x = (x.sqrMagnitude > 1e-8f ? x.normalized : right) * size;
                y = along;
            }
            else
            {
                float cos = Mathf.Cos(bit.turn) * size, sin = Mathf.Sin(bit.turn) * size;
                x = right * cos + up * sin;
                y = up * cos - right * sin;
            }
            int first = Corners.Count;
            Color color = Color.Lerp(bit.color, bit.later, bit.look == Look.Smoke ? part * part * (3f - 2f * part) : part);
            if (bit.look == Look.Smoke) color.a *= Mathf.Clamp01(part * 9f + 0.25f);
            // Light is not cut off by the ground it lies on.
            if (bit.look == Look.Glow || bit.look == Look.Ring || bit.look == Look.Fire) middle -= (middle - eye).normalized * (size * 1.1f);
            middle -= origin;
            for (int i = 0; i < 4; i++)
            {
                float u = i == 0 || i == 3 ? -1f : 1f, v = i < 2 ? -1f : 1f;
                Corners.Add(middle + x * u + y * v);
                // The turn goes along, so that light falls on every puff from above.
                Places.Add(new Vector4(u, v, (float)bit.look, bit.look == Look.Smoke || bit.look == Look.Clod || bit.look == Look.Fire ? Mathf.Floor(bit.seed) + Mathf.Repeat(bit.turn / 6.2831853f, 1f) * 0.999f : bit.seed));
                Colors.Add(new Vector4(color.r, color.g, color.b, color.a));
                States.Add(new Vector2(part, bit.light));
            }
            Triangles.Add(first); Triangles.Add(first + 1); Triangles.Add(first + 2);
            Triangles.Add(first); Triangles.Add(first + 2); Triangles.Add(first + 3);
        }
    }
}
