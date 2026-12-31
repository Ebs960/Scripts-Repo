using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>The trees that <see cref="ProceduralTreeMeshes"/> can grow.</summary>
public enum TreeSpecies { Oak, Birch, Linden, Spruce, Pine, Kapok, Palm, Baobab, Acacia, Mangrove, DeadSpire, DeadOak, Stump, Saguaro, OrganPipe, PricklyPear, BarrelCactus }

/// <summary>
/// Grows trees in code: trunk, limbs and solid clumps of leaves, at three levels of detail that share one shape.
/// The pivot is at the foot of the trunk. Vertex colors hold the albedo with baked shade, their alpha the wind weight.
/// The left half of the texture is leaves, the right half bark; both repeat upwards.
/// </summary>
public static class ProceduralTreeMeshes
{
    public const int Levels = 3;

    /// <summary>Plain mesh data, so trees can be grown and checked outside of Unity too.</summary>
    public sealed class MeshData
    {
        public readonly List<Vector3> vertices = new List<Vector3>(1024);
        public readonly List<Vector3> normals = new List<Vector3>(1024);
        public readonly List<Color> colors = new List<Color>(1024);
        public readonly List<Vector2> uvs = new List<Vector2>(1024);
        public readonly List<int> triangles = new List<int>(4096);
    }

    private struct Rng
    {
        private uint state;
        public Rng(int seed)
        {
            state = unchecked((uint)seed * 2654435769u + 0x9E3779B9u);
            if (state == 0u) state = 1u;
            for (int i = 0; i < 4; i++) Next();
        }
        public float Next()
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state >> 8) / 16777216f;
        }
        public float Range(float a, float b) => a + (b - a) * Next();
        public float Around(float value, float spread) => value * (1f + spread * (Next() * 2f - 1f));
    }

    private const float Golden = 2.39996323f;

    private sealed class Grower
    {
        public readonly MeshData data = new MeshData();
        public readonly int level;
        public Vector3 crownCenter, crownRadii = Vector3.one;
        public Color leaf, bark;

        public Grower(int level) => this.level = level;

        private static Color Shade(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, c.a);

        private int Vertex(Vector3 position, Vector3 normal, Color color, Vector2 uv)
        {
            data.vertices.Add(position);
            data.normals.Add(normal.sqrMagnitude > 1e-12f ? normal.normalized : Vector3.up);
            data.colors.Add(color);
            data.uvs.Add(uv);
            return data.vertices.Count - 1;
        }

        private void Face(int a, int b, int c, bool turned = false)
        {
            // The winding follows the vertex normals, whichever way the ring was walked.
            Vector3 pa = data.vertices[a], pb = data.vertices[b], pc = data.vertices[c];
            Vector3 front = Vector3.Cross(pb - pa, pc - pa);
            if (front.sqrMagnitude < 1e-16f) return;
            data.triangles.Add(a);
            if ((Vector3.Dot(front, data.normals[a] + data.normals[b] + data.normals[c]) >= 0f) != turned) { data.triangles.Add(b); data.triangles.Add(c); }
            else { data.triangles.Add(c); data.triangles.Add(b); }
        }

        private static void Frame(Vector3 axis, out Vector3 u, out Vector3 v)
        {
            u = Vector3.Cross(axis, Mathf.Abs(axis.y) > 0.95f ? Vector3.right : Vector3.up).normalized;
            v = Vector3.Cross(axis, u);
        }

        /// <summary>A round limb along a path. The foot of a trunk may spread into roots.</summary>
        public void Limb(IList<Vector3> path, IList<float> radii, int sides, Color color, float roots = 0f, int rootCount = 5, float rootTurn = 0f, bool cap = false, float darkEnd = 0.75f)
        {
            int rings = path.Count, first = data.vertices.Count;
            Vector3 u = Vector3.right, v = Vector3.forward;
            float along = 0f;
            for (int i = 0; i < rings; i++)
            {
                Vector3 axis = (path[Mathf.Min(rings - 1, i + 1)] - path[Mathf.Max(0, i - 1)]).normalized;
                if (i == 0) Frame(axis, out u, out v);
                else
                {   // carry the frame along the bend
                    u = (u - axis * Vector3.Dot(u, axis)).normalized;
                    v = Vector3.Cross(axis, u);
                    along += (path[i] - path[i - 1]).magnitude;
                }
                float spread = roots * (1f - i / (float)Mathf.Max(1, rings - 1));
                spread *= spread * spread;
                float shade = Mathf.Lerp(1f, darkEnd, i / (float)Mathf.Max(1, rings - 1));
                for (int s = 0; s <= sides; s++)
                {
                    float angle = s * Mathf.PI * 2f / sides;
                    Vector3 direction = u * Mathf.Cos(angle) + v * Mathf.Sin(angle);
                    float lobe = spread > 0.001f ? spread * Mathf.Pow(Mathf.Max(0f, Mathf.Cos(angle * rootCount + rootTurn) * 0.5f + 0.5f), 2f) : 0f;
                    Vector3 p = path[i] + direction * (radii[i] * (1f + lobe));
                    if (i == 0 && roots > 0f) p.y = 0f;
                    Color c = Shade(color, shade * (roots > 0f && spread > 0.001f ? Mathf.Lerp(1f, 0.72f, (1f - Mathf.Clamp01(lobe)) * Mathf.Min(1f, spread * 1.5f)) : 1f));
                    c.a = Sway(p);
                    Vertex(p, direction + (spread > 0.001f ? Vector3.up * spread * 0.4f : Vector3.zero), c,
                        new Vector2(0.52f + 0.46f * Mathf.Abs(((s * 2f / sides) % 2f) - 1f), along * 3.2f));
                }
            }
            for (int i = 0; i < rings - 1; i++)
                for (int s = 0; s < sides; s++)
                {
                    int a = first + i * (sides + 1) + s, b = a + 1, c = a + sides + 1, d = c + 1;
                    Face(a, c, b);
                    if (radii[i + 1] > 1e-4f) Face(b, c, d);
                }
            if (!cap) return;
            Vector3 end = (path[rings - 1] - path[rings - 2]).normalized;
            Color wood = new Color(0.66f, 0.5f, 0.32f, 0f);
            int middle = Vertex(path[rings - 1], end, Shade(wood, 0.9f), new Vector2(0.75f, 0f));
            int edge = data.vertices.Count;
            for (int s = 0; s <= sides; s++)
                Vertex(data.vertices[first + (rings - 1) * (sides + 1) + s], end, wood, new Vector2(0.75f, 0.2f));
            for (int s = 0; s < sides; s++) Face(middle, edge + s, edge + s + 1);
        }

        private float height = 1f;
        public void SetHeight(float value) => height = Mathf.Max(0.01f, value);
        private float Sway(Vector3 p) => Mathf.Pow(Mathf.Clamp01(p.y / height), 1.6f);

        /// <summary>How much light reaches this place in the crown: dark inside and below, bright on top and outside.</summary>
        private float Light(Vector3 p, float up)
        {
            Vector3 q = p - crownCenter;
            q = new Vector3(q.x / crownRadii.x, q.y / crownRadii.y, q.z / crownRadii.z);
            float outward = Mathf.Clamp01(q.magnitude), high = Mathf.Clamp01(q.y * 0.5f + 0.5f);
            return Mathf.Lerp(0.53f, 1.27f, Mathf.Clamp01(0.30f * outward + 0.30f * high + 0.40f * (up * 0.5f + 0.5f)));
        }

        public const int RollsPerClump = 5;

        /// <summary>
        /// A clump of leaves: a dome with a ragged rim and a flat, dark underside.
        /// </summary>
        public void Clump(Vector3 center, float radius, float thickness, Vector3 tilt, float warmth, ref Rng rng, int detail = -1)
        {
            int at = detail < 0 ? level : detail;
            int sides = at == 0 ? 12 : at == 1 ? 7 : 6, rings = at == 0 ? 3 : at == 1 ? 2 : 1;
                        Vector3 up = (Vector3.up + tilt).normalized;
            Frame(up, out Vector3 u, out Vector3 v);
            float turn = rng.Next() * Mathf.PI * 2f, wave = rng.Next() * 6.28f, waveB = rng.Next() * 6.28f;
            float stretch = rng.Range(0.80f, 1.24f);
            Color tone = new Color(leaf.r * (1f + 0.07f * warmth), leaf.g * (1f + 0.02f * warmth), leaf.b * (1f - 0.08f * warmth), 1f);
            float slide = rng.Next();
            // The lit upper half and the dark lower half share no vertices, which keeps the rim crisp.
            int Leaf(Vector3 p, Vector3 n, float extra, float angle, float out_)
            {
                Vector3 crown = p - crownCenter;
                crown = new Vector3(crown.x / crownRadii.x, crown.y / crownRadii.y, crown.z / crownRadii.z);
                Vector3 soft = (n.normalized + crown.normalized * 0.75f).normalized;
                Color c = Shade(tone, Light(p, n.normalized.y) * extra);
                c.a = Mathf.Min(1f, Sway(p) * 1.05f);
                // Unrolled around the middle, so the leaves stay in shape and the clump fits into its half of the texture.
                return Vertex(p, soft, c, new Vector2(0.25f + 0.22f * out_ * Mathf.Cos(angle), slide + 0.22f * out_ * Mathf.Sin(angle)));
            }
            float Rim(float angle, float ragged) => radius * (1f + 0.16f * Mathf.Sin(angle * 2f + wave) + 0.11f * Mathf.Sin(angle * 3f + waveB)) + radius * ragged;
            int top = Leaf(center + up * thickness, up, 1.10f, 0f, 0f), previous = -1;
            for (int r = 1; r <= rings; r++)
            {
                float t = r / (float)rings, reach = rings == 1 ? 1f : Mathf.Sin(t * Mathf.PI * 0.5f) * (r == rings ? 1f : 0.92f);
                float lift = rings == 1 ? 0.10f : Mathf.Cos(t * Mathf.PI * 0.5f);
                int ring = data.vertices.Count;
                for (int s = 0; s <= sides; s++)
                {
                    int k = s % sides;
                    float angle = turn + (k + (r % 2) * 0.5f) * Mathf.PI * 2f / sides;
                    float ragged = r == rings && at < 2 ? ((k & 1) == 0 ? 0.10f : -0.09f) * (at == 0 ? 1f : 0.6f) : 0f;
                    Vector3 side = u * (Mathf.Cos(angle) * stretch) + v * (Mathf.Sin(angle) / stretch);
                    float bump = at == 0 && r < rings ? 0.11f * Mathf.Sin(angle * 4f + waveB + r * 1.9f) + 0.07f * Mathf.Sin(angle * 5f + wave) : 0f;
                    Vector3 p = center + side * (Rim(angle, ragged) * reach) + up * (thickness * (lift + bump) - (r == rings ? thickness * (0.10f + ragged) : 0f));
                    Leaf(p, side * (reach * 0.9f) + up * (0.25f + lift), Mathf.Lerp(1.10f, at == 0 ? 0.72f : 0.80f, t * t), angle, t);
                }
                for (int s = 0; s < sides; s++)
                    if (previous < 0) Face(top, ring + s, ring + s + 1);
                    else
                    {
                        Face(previous + s, ring + s, previous + s + 1);
                        Face(previous + s + 1, ring + s, ring + s + 1);
                    }
                previous = ring;
            }
            if (at == 2) return; // far away nobody sees the underside
            int under = Leaf(center - up * (thickness * 0.42f), -up, 0.8f, 0f, 0f), rim = data.vertices.Count;
            for (int s = 0; s <= sides; s++)
            {
                Vector3 p = data.vertices[previous + s];
                Leaf(p, -up + (p - center) / Mathf.Max(0.001f, radius) * 0.35f, 0.70f, turn + s * Mathf.PI * 2f / sides, 1f);
            }
            for (int s = 0; s < sides; s++) Face(under, rim + s, rim + s + 1);
            if (at != 0) return;
            // Sprigs that stand out of the clump break up its outline close by.
            var own = new Rng(Mathf.CeilToInt(turn * 10000f) + 17);
            for (int k = 0; k < 14; k++)
            {
                float angle = turn + k * Golden, t = Mathf.Lerp(0.30f, 1f, (k + 0.5f) / 14f), reach = Mathf.Sin(t * Mathf.PI * 0.5f), lift = Mathf.Cos(t * Mathf.PI * 0.5f);
                Vector3 side = u * (Mathf.Cos(angle) * stretch) + v * (Mathf.Sin(angle) / stretch), across = Vector3.Cross(up, side).normalized;
                Vector3 foot = center + side * (Rim(angle, 0f) * reach * 0.93f) + up * (thickness * lift * 0.93f), n = side * reach + up * (0.3f + lift);
                float length = radius * own.Range(0.24f, 0.40f), width = length * own.Range(0.42f, 0.60f), shade = Mathf.Lerp(1.22f, 0.86f, t * t) * own.Range(0.92f, 1.10f);
                Vector3 tip = foot + (n.normalized * 0.55f + side * 0.75f + across * own.Range(-0.5f, 0.5f) - up * 0.15f).normalized * length;
                for (int face = 0; face < 2; face++)
                {
                    int a = Leaf(foot + across * width, n, shade * 0.86f, angle + 0.2f, t), b = Leaf(foot - across * width, n, shade * 0.86f, angle - 0.2f, t), c = Leaf(tip, n, shade, angle, Mathf.Min(1f, t + 0.15f));
                    Face(a, b, c, face == 1);
                }
            }
        }

        /// <summary>One storey of a spruce: a drooping skirt of boughs with a pointed rim.</summary>
        public void Skirt(Vector3 top, float drop, float radius, int boughs, float turn, float warmth, ref Rng rng)
        {
            Color tone = new Color(leaf.r * (1f + 0.10f * warmth), leaf.g * (1f + 0.03f * warmth), leaf.b * (1f - 0.06f * warmth), 1f);
            int sides = level < 2 ? boughs * 2 : boughs;
            int apex = data.vertices.Count;
            var rim = new Vector3[sides];
            float slide = rng.Next(), strip = 0.46f / sides;
            rng.Next();
            for (int s = 0; s < sides; s++)
            {
                float angle = turn + s * Mathf.PI * 2f / sides;
                bool tip = level == 2 || (s & 1) == 0;
                float r = radius * (tip ? rng.Range(0.90f, 1.12f) : 0.66f);
                rim[s] = top + new Vector3(Mathf.Cos(angle) * r, -drop * (tip ? rng.Range(0.95f, 1.12f) : 0.72f), Mathf.Sin(angle) * r);
            }
            for (int s = 0; s <= sides; s++)
            {
                float angle = turn + (s + 0.5f) * Mathf.PI * 2f / sides;
                Color c = Shade(tone, 0.56f * Light(top, 0.4f));
                c.a = Sway(top);
                Vertex(top, new Vector3(Mathf.Cos(angle), 0.9f, Mathf.Sin(angle)), c, new Vector2(0.02f + strip * (s + 0.5f), slide));
            }
            int ring = data.vertices.Count;
            for (int s = 0; s <= sides; s++)
            {
                Vector3 p = rim[s % sides], outward = new Vector3(p.x - top.x, 0f, p.z - top.z).normalized;
                bool tip = level == 2 || (s & 1) == 0;
                Color c = Shade(tone, (tip ? 1.12f : 0.80f) * Light(p, 0.55f));
                c.a = Sway(p);
                Vertex(p, outward + Vector3.up * 0.85f, c, new Vector2(0.02f + strip * s, slide + radius * 1.1f));
            }
            for (int s = 0; s < sides; s++) Face(apex + s, ring + s, ring + s + 1);
            if (level != 0) return;
            Color dark = Shade(tone, 0.42f);
            dark.a = Sway(top);
            int middle = Vertex(top + Vector3.down * (drop * 0.45f), Vector3.down, dark, new Vector2(0.25f, slide)), under = data.vertices.Count;
            for (int s = 0; s <= sides; s++) Vertex(rim[s % sides], Vector3.down, dark, new Vector2(0.02f + strip * s, slide + 0.2f));
            for (int s = 0; s < sides; s++) Face(middle, under + s, under + s + 1);
        }

        /// <summary>A palm leaf: a folded blade that arches over. Both sides are drawn.</summary>
        public void Frond(Vector3 root, Vector3 direction, float length, float width, float rise, float sag, float warmth)
        {
            int parts = level == 0 ? 4 : 2;
            Vector3 side = Vector3.Cross(Vector3.up, direction).normalized;
            Color tone = new Color(leaf.r * (1f + 0.10f * warmth), leaf.g * (1f + 0.03f * warmth), leaf.b * (1f - 0.08f * warmth), 1f);
            for (int face = 0; face < (level == 2 ? 1 : 2); face++)
            {
                int first = data.vertices.Count;
                Vector3 last = root;
                for (int i = 0; i <= parts; i++)
                {
                    float t = i / (float)parts;
                    Vector3 p = root + direction * (length * Mathf.Sin(t * 1.35f) / Mathf.Sin(1.35f)) + Vector3.up * (length * (rise * t - sag * t * t));
                    Vector3 axis = i == 0 ? direction : (p - last).normalized;
                    last = p;
                    Vector3 up = Vector3.Cross(axis, side).normalized;
                    if (up.y < 0f) up = -up;
                    float w = width * Mathf.Sin(Mathf.PI * Mathf.Clamp01(0.10f + 0.82f * t));
                    Color c = Shade(tone, (face == 0 ? 1.02f : 0.58f) * Mathf.Lerp(0.62f, 1.05f, t));
                    c.a = Mathf.Min(1f, Sway(p) + 0.35f * t);
                    float flip = face == 0 ? 1f : -1f;
                    for (int k = -1; k <= 1; k++)
                        Vertex(p + side * (w * k) - up * (Mathf.Abs(k) * w * 0.55f + face * 0.004f), (up + side * (0.45f * k)) * flip, Shade(c, k == 0 ? 0.86f : 1f), new Vector2(0.25f + 0.22f * k, t * length * 3f));
                }
                for (int i = 0; i < parts; i++)
                    for (int k = 0; k < 2; k++)
                    {
                        int a = first + i * 3 + k;
                        Face(a, a + 3, a + 1);
                        Face(a + 1, a + 3, a + 4);
                    }
            }
        }

        /// <summary>A pleated column of a cactus along a path, closed by a dome. Light runs down its ribs.</summary>
        public void Column(Vector3[] path, float radius, int ribs, Color color, float foot = 0.86f, float squat = 1f)
        {
            bool pleats = level == 0;
            int sides = pleats ? ribs * 2 : level == 1 ? 7 : 5, dome = level == 0 ? 4 : level == 1 ? 2 : 1, body = path.Length, rings = body + dome, first = data.vertices.Count;
            Vector3 u = Vector3.right, v = Vector3.forward, axis = Vector3.up;
            float along = 0f, length = 0f;
            for (int i = 1; i < body; i++) length += (path[i] - path[i - 1]).magnitude;
            for (int i = 0; i < rings; i++)
            {
                float round = 1f;
                Vector3 center;
                if (i < body)
                {
                    axis = (path[Mathf.Min(body - 1, i + 1)] - path[Mathf.Max(0, i - 1)]).normalized;
                    if (i == 0) Frame(axis, out u, out v);
                    else
                    {
                        u = (u - axis * Vector3.Dot(u, axis)).normalized;
                        v = Vector3.Cross(axis, u);
                        along += (path[i] - path[i - 1]).magnitude;
                    }
                    center = path[i];
                    round = Mathf.Lerp(foot, 1f, Mathf.Clamp01(along / Mathf.Max(0.001f, length) * 4f));
                }
                else
                {
                    float angle = (i - body + 1f) / dome * Mathf.PI * 0.5f;
                    center = path[body - 1] + axis * (radius * squat * Mathf.Sin(angle));
                    round = Mathf.Max(0.04f, Mathf.Cos(angle));
                }
                bool top = i >= body;
                float up = top ? (i - body + 1f) / dome : 0f, high = Mathf.Clamp01(center.y / height);
                for (int s = 0; s <= sides; s++)
                {
                    float angle = s * Mathf.PI * 2f / sides;
                    Vector3 direction = u * Mathf.Cos(angle) + v * Mathf.Sin(angle);
                    bool groove = pleats && (s & 1) == 1;
                    float r = radius * round * (groove ? 0.80f : 1f);
                    // The crest of a rib is pale with spines, the groove between two is dark.
                    Color c = pleats ? groove ? Shade(color, 0.60f) : new Color(color.r * 1.22f, color.g * 1.14f, color.b * 1.16f, 1f) : color;
                    c = Shade(c, Mathf.Lerp(0.74f, 1.06f, high) * Mathf.Lerp(1f, 1.14f, up));
                    c.a = 0.04f * high;
                    Vertex(center + direction * r, direction * (top ? round + 0.15f : 1f) + axis * (up * 1.2f), c, new Vector2(0.52f + 0.46f * Mathf.Abs(((s * 2f / sides) % 2f) - 1f), along * 1.6f));
                }
            }
            for (int i = 0; i < rings - 1; i++)
                for (int s = 0; s < sides; s++)
                {
                    int a = first + i * (sides + 1) + s, b = a + 1, c = a + sides + 1, d = c + 1;
                    Face(a, c, b);
                    Face(b, c, d);
                }
        }

        /// <summary>One pad of a prickly pear: thick in the middle, thin at the rim. Returns its tip.</summary>
        public Vector3 Pad(Vector3 root, Vector3 up, Vector3 face, float length, float width, float thick, Color color)
        {
            int points = level == 0 ? 12 : level == 1 ? 8 : 6;
            Vector3 side = Vector3.Cross(up, face).normalized, middle = root + up * (length * 0.54f);
            for (int half = 0; half < 2; half++)
            {
                Vector3 outward = half == 0 ? face : -face;
                Color lit = Shade(color, Mathf.Lerp(0.86f, 1.14f, Mathf.Clamp01(middle.y / height)));
                lit.a = 0.05f;
                int hub = Vertex(middle + outward * thick, outward, Shade(lit, 1.04f), new Vector2(0.75f, 0.5f)), ring = data.vertices.Count;
                for (int s = 0; s <= points; s++)
                {
                    float angle = s * Mathf.PI * 2f / points, x = Mathf.Sin(angle), y = -Mathf.Cos(angle);
                    float reach = y < 0f ? Mathf.Lerp(1f, 0.55f, y * y) : 1f; // narrow at the foot
                    Vector3 out_ = side * x + up * y;
                    Color rim = new Color(lit.r * 1.12f, lit.g * 1.04f, lit.b * 0.92f, 0.05f);
                    Vertex(middle + side * (x * width * 0.5f * reach) + up * (y * length * 0.5f), out_ * 0.8f + outward * 0.7f, Shade(rim, y > 0f ? 1.08f : 0.84f), new Vector2(0.75f + 0.2f * x, 0.5f + 0.2f * y));
                }
                for (int s = 0; s < points; s++) Face(hub, ring + s, ring + s + 1);
            }
            return root + up * length;
        }

        /// <summary>A small fruit or flower.</summary>
        public void Bud(Vector3 at, Vector3 up, float size, Color color)
        {
            Frame(up, out Vector3 u, out Vector3 v);
            int tip = Vertex(at + up * size, up, Shade(color, 1.15f), new Vector2(0.75f, 0.2f)), ring = data.vertices.Count;
            for (int s = 0; s <= 5; s++)
            {
                float angle = s * Mathf.PI * 2f / 5f;
                Vector3 out_ = u * Mathf.Cos(angle) + v * Mathf.Sin(angle);
                Vertex(at + out_ * (size * 0.42f) + up * (size * 0.45f), out_ + up * 0.3f, color, new Vector2(0.75f, 0.3f));
            }
            int foot = Vertex(at, -up, Shade(color, 0.6f), new Vector2(0.75f, 0.4f));
            for (int s = 0; s < 5; s++) { Face(tip, ring + s, ring + s + 1); Face(foot, ring + s, ring + s + 1); }
        }
    }

    /// <summary>The shape of a tree that carries its leaves in clumps at the ends of its limbs. Lengths are in tree heights of 1.</summary>
    private struct Shape
    {
        public float height, trunkTop, trunkRadius, lean, roots;
        public int limbs, perLimb, crown;
        public float limbFrom, limbTo, reach, reachTop, rise, clump, flat, spreadClump;
    }

    public static MeshData Grow(TreeSpecies species, int seed, int level)
    {
        var rng = new Rng(seed * 31 + (int)species * 977);
        var g = new Grower(level);
        switch (species)
        {
            case TreeSpecies.Oak:
                Leafy(g, ref rng, Rgb(108, 120, 42), Rgb(122, 103, 68), new Shape { height = 0.78f, trunkTop = 0.44f, trunkRadius = 0.052f, lean = 0.03f, roots = 1.1f, limbs = 9, perLimb = 1, crown = 5, limbFrom = 0.24f, limbTo = 0.46f, reach = 0.36f, reachTop = 0.20f, rise = 0.52f, clump = 0.150f, flat = 0.62f, spreadClump = 0.55f });
                break;
            case TreeSpecies.Birch:
                Leafy(g, ref rng, Rgb(112, 134, 48), Rgb(158, 150, 136), new Shape { height = 1f, trunkTop = 0.82f, trunkRadius = 0.027f, lean = 0.025f, roots = 0.7f, limbs = 11, perLimb = 1, crown = 3, limbFrom = 0.36f, limbTo = 0.82f, reach = 0.20f, reachTop = 0.09f, rise = 0.40f, clump = 0.105f, flat = 0.82f, spreadClump = 0.6f });
                break;
            case TreeSpecies.Linden:
                Leafy(g, ref rng, Rgb(98, 118, 40), Rgb(126, 108, 78), new Shape { height = 0.9f, trunkTop = 0.60f, trunkRadius = 0.040f, lean = 0.02f, roots = 0.9f, limbs = 11, perLimb = 1, crown = 4, limbFrom = 0.27f, limbTo = 0.66f, reach = 0.27f, reachTop = 0.14f, rise = 0.46f, clump = 0.140f, flat = 0.82f, spreadClump = 0.5f });
                break;
            case TreeSpecies.Kapok:
                Leafy(g, ref rng, Rgb(80, 106, 32), Rgb(124, 108, 72), new Shape { height = 0.96f, trunkTop = 0.62f, trunkRadius = 0.052f, lean = 0.03f, roots = 2.0f, limbs = 10, perLimb = 1, crown = 6, limbFrom = 0.38f, limbTo = 0.62f, reach = 0.34f, reachTop = 0.19f, rise = 0.54f, clump = 0.160f, flat = 0.50f, spreadClump = 0.6f });
                break;
            case TreeSpecies.Pine:
                Leafy(g, ref rng, Rgb(98, 110, 58), Rgb(140, 88, 56), new Shape { height = 1f, trunkTop = 0.90f, trunkRadius = 0.028f, lean = 0.05f, roots = 0.8f, limbs = 10, perLimb = 1, crown = 3, limbFrom = 0.50f, limbTo = 0.90f, reach = 0.30f, reachTop = 0.13f, rise = 0.16f, clump = 0.130f, flat = 0.42f, spreadClump = 0.55f });
                break;
            case TreeSpecies.Acacia:
                Acacia(g, ref rng);
                break;
            case TreeSpecies.Baobab:
                Baobab(g, ref rng);
                break;
            case TreeSpecies.Mangrove:
                Mangrove(g, ref rng);
                break;
            case TreeSpecies.Spruce:
                Spruce(g, ref rng);
                break;
            case TreeSpecies.Palm:
                Palm(g, ref rng);
                break;
            case TreeSpecies.DeadSpire:
                DeadSpire(g, ref rng);
                break;
            case TreeSpecies.DeadOak:
                DeadOak(g, ref rng);
                break;
            case TreeSpecies.Saguaro:
                Saguaro(g, ref rng);
                break;
            case TreeSpecies.OrganPipe:
                OrganPipe(g, ref rng);
                break;
            case TreeSpecies.PricklyPear:
                PricklyPear(g, ref rng);
                break;
            case TreeSpecies.BarrelCactus:
                Barrels(g, ref rng);
                break;
            default:
                g.SetHeight(1f);
                g.Limb(new[] { Vector3.zero, new Vector3(0f, 0.045f, 0f), new Vector3(0.004f, 0.085f, 0.003f) }, new[] { 0.062f, 0.050f, 0.047f }, level == 0 ? 9 : 6, Rgb(100, 84, 58), 1.1f, 5, rng.Next() * 6f, cap: true, darkEnd: 0.95f);
                break;
        }
        if (species == TreeSpecies.PricklyPear || species == TreeSpecies.BarrelCactus)
            for (int i = 0; i < g.data.vertices.Count; i++) g.data.vertices[i] *= 1.4f; // a little larger than life, or nobody would see them
        // The foot reaches into the ground, so that no gap opens on the lower side of a slope.
        List<Vector3> points = g.data.vertices;
        for (int i = 0; i < points.Count; i++)
            if (points[i].y < 0.0005f) points[i] = new Vector3(points[i].x, -0.04f, points[i].z);
        return g.data;
    }

    private static Color Rgb(int r, int green, int b) => new Color(r / 255f, green / 255f, b / 255f, 1f);

    private static Vector3 Around(float angle, float y = 0f) => new Vector3(Mathf.Cos(angle), y, Mathf.Sin(angle));

    private static int Sides(Grower g, int near, int mid = 4) => g.level == 0 ? near : g.level == 1 ? mid : 3;

    /// <summary>A trunk with a gentle bend. Returns the axis for limbs to start from.</summary>
    private static Vector3[] Trunk(Grower g, ref Rng rng, float top, float radius, float topRadius, float lean, float roots, Color bark)
    {
        int rings = g.level == 0 ? 6 : g.level == 1 ? 4 : 2;
        float side = rng.Next() * 6.28f, bend = rng.Next() * 6.28f, turn = rng.Next() * 6.28f;
        var axis = new Vector3[9];
        for (int i = 0; i < axis.Length; i++)
        {
            float t = i / 8f;
            axis[i] = Around(side) * (lean * t * t) + Around(bend) * (lean * 0.5f * Mathf.Sin(t * Mathf.PI)) + Vector3.up * (top * t);
        }
        var path = new Vector3[rings];
        var radii = new float[rings];
        for (int i = 0; i < rings; i++)
        {
            float t = i / (float)(rings - 1);
            if (rings > 2) t = Mathf.Pow(t, 1.5f); // more rings where the roots spread
            path[i] = On(axis, t);
            radii[i] = Mathf.Lerp(radius, topRadius, Mathf.Pow(t, 0.8f));
        }
        g.Limb(path, radii, Sides(g, 9, 5), bark, g.level == 2 ? 0f : roots, 5, turn, darkEnd: 0.72f);
        return axis;
    }

    private static Vector3 On(Vector3[] axis, float t)
    {
        t = Mathf.Clamp01(t) * (axis.Length - 1);
        int i = Mathf.Min(axis.Length - 2, (int)t);
        return Vector3.Lerp(axis[i], axis[i + 1], t - i);
    }

    private static void Leafy(Grower g, ref Rng rng, Color leaf, Color bark, Shape s)
    {
        g.leaf = leaf;
        g.bark = bark;
        g.SetHeight(s.height);
        float low = Mathf.Min(s.limbFrom, s.height - 0.2f);
        g.crownCenter = new Vector3(0f, Mathf.Lerp(low, s.height, 0.42f), 0f);
        g.crownRadii = new Vector3(s.reach + s.clump, (s.height - low) * 0.62f, s.reach + s.clump);
        Vector3[] axis = Trunk(g, ref rng, s.trunkTop, s.trunkRadius, s.trunkRadius * 0.34f, s.lean, s.roots, bark);
        float turn = rng.Next() * 6.28f;
        for (int i = 0; i < s.limbs; i++)
        {
            float t = (i + 0.5f) / s.limbs, angle = turn + i * Golden + rng.Range(-0.25f, 0.25f);
            float from = Mathf.Lerp(s.limbFrom, s.limbTo, t) / s.trunkTop;
            Vector3 start = On(axis, Mathf.Min(0.97f, from * 0.86f));
            float reach = rng.Around(Mathf.Lerp(s.reach, s.reachTop, t * t), 0.14f);
            Vector3 end = start + Around(angle) * reach + Vector3.up * (reach * s.rise * rng.Range(0.75f, 1.25f) + 0.02f);
            float size = s.clump * rng.Range(0.86f, 1.14f) * Mathf.Lerp(1.05f, 0.88f, t), warmth = rng.Range(-1f, 1f);
            Vector3 middle = Vector3.Lerp(start, end, 0.52f) + Vector3.up * (reach * 0.06f) + Around(angle + 1.57f) * (reach * rng.Range(-0.10f, 0.10f));
            float thick = s.trunkRadius * Mathf.Lerp(0.42f, 0.24f, t);
            if (g.level == 0) g.Limb(new[] { start, middle, end }, new[] { thick, thick * 0.66f, thick * 0.3f }, 4, bark, darkEnd: 0.7f);
            else if (g.level == 1 && (i & 1) == 0) g.Limb(new[] { start, end }, new[] { thick, thick * 0.3f }, 3, bark, darkEnd: 0.7f);
            Vector3 tilt = Around(angle) * rng.Range(0.10f, 0.30f);
            float extraA = rng.Next(), extraB = rng.Next(), extraC = rng.Range(0.62f, 0.82f), warm = rng.Range(-1f, 1f);
            if (g.level == 2)
            {   // every other clump, drawn larger, keeps the outline
                if ((i & 1) == 0) g.Clump(end + Vector3.up * (size * 0.05f), size * 1.42f, size * s.flat * 1.35f, tilt, warmth, ref rng);
                else for (int k = 0; k < Grower.RollsPerClump; k++) rng.Next(); // the random numbers stay in step between levels
                continue;
            }
            g.Clump(end, size, size * s.flat, tilt, warmth, ref rng);
            if (s.perLimb > 0)
            {
                float swing = extraA < 0.5f ? -1f : 1f;
                Vector3 second = Vector3.Lerp(start, end, 0.60f) + Around(angle + swing * 1.57f) * (size * s.spreadClump * (0.8f + 0.5f * extraB)) + Vector3.up * (size * 0.34f);
                g.Clump(second, size * extraC, size * extraC * s.flat * 1.05f, tilt * 0.5f, warm, ref rng, g.level == 0 ? (extraB > 0.5f ? 0 : 1) : 1);
            }
        }
        for (int i = 0; i < s.crown; i++)
        {
            float angle = turn + 1f + i * Golden, out_ = i == 0 ? 0f : s.reachTop * rng.Range(0.55f, 0.95f), size = s.clump * rng.Range(0.92f, 1.10f);
            float y = s.height - size * s.flat * (i == 0 ? 1f : rng.Range(1.25f, 1.7f));
            Vector3 at = On(axis, 1f);
            var p = new Vector3(at.x + Mathf.Cos(angle) * out_, y, at.z + Mathf.Sin(angle) * out_);
            if (g.level == 0 && i < 3) g.Limb(new[] { at, p }, new[] { s.trunkRadius * 0.32f, s.trunkRadius * 0.12f }, 4, bark, darkEnd: 0.7f);
            float grow = g.level == 2 ? 1.3f : 1f;
            if (g.level == 2 && i > 2) break;
            g.Clump(p, size * grow, size * s.flat * grow, Around(angle) * (i == 0 ? 0f : 0.2f), rng.Range(-1f, 1f), ref rng);
        }
    }

    private static void Acacia(Grower g, ref Rng rng)
    {
        const float height = 0.72f;
        g.leaf = Rgb(110, 116, 46);
        g.bark = Rgb(128, 108, 78);
        g.SetHeight(height);
        g.crownCenter = new Vector3(0f, height * 0.72f, 0f);
        g.crownRadii = new Vector3(0.52f, 0.24f, 0.52f);
        Vector3[] axis = Trunk(g, ref rng, g.level == 2 ? 0.66f : 0.30f, 0.034f, 0.024f, 0.05f, 0.7f, g.bark);
        Vector3 fork = On(axis, g.level == 2 ? 0.45f : 1f);
        float turn = rng.Next() * 6.28f;
        for (int i = 0; i < 9; i++)
        {
            bool inner = i >= 6;
            float angle = turn + (inner ? 0.5f + i * 2.094f : i * 1.0472f) + rng.Range(-0.22f, 0.22f), reach = inner ? rng.Range(0.10f, 0.15f) : rng.Range(0.28f, 0.37f);
            float y = height - (inner ? 0.05f : rng.Range(0.075f, 0.135f)), size = rng.Range(0.135f, 0.175f), warmth = rng.Range(-1f, 1f);
            var end = new Vector3(fork.x + Mathf.Cos(angle) * reach, y, fork.z + Mathf.Sin(angle) * reach);
            Vector3 middle = Vector3.Lerp(fork, end, 0.5f) + Around(angle) * (reach * 0.10f) - Vector3.up * 0.015f;
            if (!inner && g.level < 2)
            {
                if (g.level == 0) g.Limb(new[] { fork, middle, end }, new[] { 0.018f, 0.012f, 0.005f }, 4, g.bark, darkEnd: 0.7f);
                else g.Limb(new[] { fork, end }, new[] { 0.018f, 0.005f }, 3, g.bark, darkEnd: 0.7f);
            }
            if (g.level == 2) { size *= 1.12f; }
            g.Clump(end, size, size * 0.36f, Around(angle) * (inner ? 0f : 0.08f), warmth, ref rng);
        }
    }

    private static void Baobab(Grower g, ref Rng rng)
    {
        const float height = 0.92f;
        g.leaf = Rgb(104, 114, 42);
        g.bark = Rgb(136, 112, 82);
        g.SetHeight(height);
        g.crownCenter = new Vector3(0f, height * 0.74f, 0f);
        g.crownRadii = new Vector3(0.50f, 0.32f, 0.50f);
        float turn = rng.Next() * 6.28f, lean = rng.Next() * 6.28f, belly = rng.Range(0.135f, 0.165f);
        Vector3 L(float t) => Around(lean) * (0.03f * t * t) + Vector3.up * (0.56f * t);
        if (g.level == 0) g.Limb(new[] { L(0f), L(0.10f), L(0.38f), L(0.70f), L(0.90f), L(1f) }, new[] { belly * 1.02f, belly * 0.96f, belly, belly * 0.86f, belly * 0.62f, belly * 0.30f }, 11, g.bark, 0.75f, 6, turn, darkEnd: 0.9f);
        else if (g.level == 1) g.Limb(new[] { L(0f), L(0.12f), L(0.60f), L(1f) }, new[] { belly * 1.05f, belly * 0.97f, belly * 0.92f, belly * 0.32f }, 7, g.bark, 0.7f, 6, turn, darkEnd: 0.9f);
        else g.Limb(new[] { L(0f), L(0.65f), L(1f) }, new[] { belly * 1.15f, belly * 0.9f, belly * 0.3f }, 5, g.bark, darkEnd: 0.9f);
        int limbs = 8;
        for (int i = 0; i < limbs; i++)
        {
            float t = i / (float)(limbs - 1), angle = turn + i * Golden, reach = rng.Range(0.24f, 0.36f) * Mathf.Lerp(1.1f, 0.55f, t), lift = Mathf.Lerp(0.14f, 0.30f, t) * rng.Range(0.85f, 1.15f);
            Vector3 start = L(Mathf.Lerp(0.78f, 0.96f, t)) + Around(angle) * (belly * Mathf.Lerp(0.55f, 0.15f, t));
            Vector3 end = start + Around(angle) * reach + Vector3.up * lift, middle = start + Around(angle) * (reach * 0.62f) + Vector3.up * (lift * 0.34f);
            float size = rng.Range(0.092f, 0.124f), warmth = rng.Range(-1f, 1f);
            if (g.level == 0) g.Limb(new[] { start, middle, end }, new[] { 0.034f, 0.021f, 0.008f }, 5, g.bark, darkEnd: 0.85f);
            else if (g.level == 1) g.Limb(new[] { start, middle, end }, new[] { 0.034f, 0.021f, 0.008f }, 3, g.bark, darkEnd: 0.85f);
            else g.Limb(new[] { start, end }, new[] { 0.034f, 0.012f }, 3, g.bark, darkEnd: 0.85f);
            g.Clump(end + Vector3.up * (size * 0.15f), size * (g.level == 2 ? 1.2f : 1f), size * 0.52f, Around(angle) * 0.12f, warmth, ref rng);
            float aside = rng.Range(-0.9f, 0.9f), part = rng.Range(0.68f, 0.84f);
            if (g.level < 2) g.Clump(middle + Around(angle + 1.57f * Mathf.Sign(aside)) * (size * 0.9f) + Vector3.up * (size * 0.95f), size * part, size * part * 0.5f, Vector3.zero, -warmth, ref rng, 1);
        }
    }

    private static void Mangrove(Grower g, ref Rng rng)
    {
        const float height = 0.92f, knee = 0.30f;
        g.leaf = Rgb(96, 108, 34);
        g.bark = Rgb(124, 92, 58);
        g.SetHeight(height);
        g.crownCenter = new Vector3(0f, height * 0.70f, 0f);
        g.crownRadii = new Vector3(0.46f, 0.32f, 0.46f);
        float turn = rng.Next() * 6.28f;
        var foot = new Vector3(0f, knee, 0f);
        int props = g.level == 0 ? 9 : g.level == 1 ? 6 : 4;
        for (int i = 0; i < props; i++)
        {
            float angle = turn + i * 6.2832f / props + rng.Range(-0.2f, 0.2f), reach = rng.Range(0.15f, 0.27f), thick = rng.Range(0.012f, 0.018f);
            Vector3 start = foot + Vector3.up * rng.Range(-0.05f, 0.07f), end = Around(angle) * reach, bow = Around(angle) * (reach * 0.72f) + Vector3.up * (knee * 0.62f);
            if (g.level == 0) g.Limb(new[] { start, bow, end }, new[] { thick * 1.3f, thick, thick * 0.75f }, 4, g.bark, darkEnd: 0.62f);
            else g.Limb(new[] { start, bow, end }, new[] { thick * 1.3f, thick * 1.1f, thick * 0.8f }, 3, g.bark, darkEnd: 0.62f);
        }
        for (int i = 0; i < 9; i++)
        {
            float t = i / 8f, angle = turn + 0.7f + i * Golden, reach = rng.Range(0.26f, 0.35f) * Mathf.Lerp(1.05f, 0.35f, t), y = Mathf.Lerp(0.56f, 0.86f, t) + rng.Range(-0.02f, 0.03f);
            float size = rng.Range(0.115f, 0.150f), warmth = rng.Range(-1f, 1f), side = rng.Range(-1f, 1f), part = rng.Range(0.66f, 0.84f);
            Vector3 start = foot + Vector3.up * (0.10f * t), end = Around(angle) * reach + Vector3.up * y, bow = Vector3.Lerp(start, end, 0.45f) + Vector3.up * 0.03f - Around(angle) * 0.03f;
            float thick = Mathf.Lerp(0.026f, 0.015f, t);
            if (g.level == 0) g.Limb(new[] { start, bow, end }, new[] { thick, thick * 0.65f, thick * 0.28f }, 4, g.bark, darkEnd: 0.7f);
            else if ((i & 1) == 0) g.Limb(new[] { start, end }, new[] { thick, thick * 0.4f }, 3, g.bark, darkEnd: 0.7f);
            g.Clump(end, size * (g.level == 2 ? 1.25f : 1f), size * 0.66f, Around(angle) * 0.25f, warmth, ref rng);
            if (g.level < 2) g.Clump(Vector3.Lerp(bow, end, 0.55f) + Around(angle + 1.57f * Mathf.Sign(side)) * (size * 0.85f) + Vector3.up * (size * 0.25f), size * part, size * part * 0.66f, Vector3.zero, -warmth, ref rng, 1);
        }
    }

    private static void Spruce(Grower g, ref Rng rng)
    {
        g.leaf = Rgb(74, 96, 36);
        g.bark = Rgb(96, 80, 56);
        g.SetHeight(1f);
        g.crownCenter = new Vector3(0f, 0.36f, 0f);
        g.crownRadii = new Vector3(0.24f, 0.75f, 0.24f);
        float width = rng.Range(0.185f, 0.225f), low = rng.Range(0.13f, 0.18f), lean = rng.Next() * 6.28f;
        Vector3 On(float y) => new Vector3(Mathf.Cos(lean), 0f, Mathf.Sin(lean)) * (0.02f * y * y) + Vector3.up * y;
        if (g.level == 0) g.Limb(new[] { On(0f), On(0.05f), On(0.34f) }, new[] { 0.026f, 0.021f, 0.014f }, 7, g.bark, 0.8f, 5, lean, darkEnd: 0.6f);
        else g.Limb(new[] { On(0f), On(0.30f) }, new[] { 0.026f, 0.014f }, g.level == 1 ? 4 : 3, g.bark, darkEnd: 0.6f);
        int storeys = g.level == 0 ? 11 : g.level == 1 ? 8 : 4;
        float turn = rng.Next() * 6.28f;
        for (int i = 0; i < storeys; i++)
        {
            float t = i / (float)(storeys - 1);
            float foot = Mathf.Lerp(low, 0.90f, Mathf.Pow(t, 0.92f)), radius = width * Mathf.Lerp(1f, 0.17f, Mathf.Pow(t, 0.9f)) * rng.Range(0.92f, 1.08f);
            float drop = Mathf.Lerp(0.155f, 0.105f, t) * (g.level == 0 ? 1f : g.level == 1 ? 1.15f : 1.9f);
            g.Skirt(On(Mathf.Min(1f, foot + drop)), drop, radius * (g.level == 2 ? 1.04f : 1f), g.level == 0 ? (t < 0.65f ? 9 : 7) : g.level == 1 ? 7 : 5, turn + i * 1.1f, rng.Range(-1f, 1f), ref rng);
        }
    }

    private static void Palm(Grower g, ref Rng rng)
    {
        const float height = 0.98f;
        g.leaf = Rgb(94, 116, 38);
        g.bark = Rgb(126, 106, 78);
        g.SetHeight(height);
        g.crownCenter = new Vector3(0f, height * 0.86f, 0f);
        g.crownRadii = Vector3.one * 0.34f;
        float side = rng.Next() * 6.28f, lean = rng.Range(0.05f, 0.15f), top = rng.Range(0.74f, 0.84f);
        Vector3 On(float t) => Around(side) * (lean * Mathf.Pow(t, 1.7f)) + Vector3.up * (top * t);
        if (g.level == 0) g.Limb(new[] { On(0f), On(0.06f), On(0.35f), On(0.70f), On(1f) }, new[] { 0.034f, 0.025f, 0.020f, 0.017f, 0.021f }, 6, g.bark, 0.3f, 5, 0f, darkEnd: 0.8f);
        else if (g.level == 1) g.Limb(new[] { On(0f), On(0.5f), On(1f) }, new[] { 0.031f, 0.019f, 0.019f }, 4, g.bark, darkEnd: 0.8f);
        else g.Limb(new[] { On(0f), On(1f) }, new[] { 0.030f, 0.019f }, 3, g.bark, darkEnd: 0.8f);
        int fronds = g.level == 0 ? 13 : g.level == 1 ? 9 : 7;
        for (int i = 0; i < fronds; i++)
        {
            float t = i / (float)fronds, angle = i * Golden + side;
            g.Frond(On(1f), Around(angle), rng.Range(0.30f, 0.37f) * Mathf.Lerp(1f, 0.86f, t), g.level == 2 ? 0.062f : 0.050f, Mathf.Lerp(0.30f, 1.05f, t), Mathf.Lerp(0.95f, 1.05f, t), rng.Range(-1f, 1f));
        }
    }

    private static void DeadSpire(Grower g, ref Rng rng)
    {
        g.bark = Rgb(132, 118, 104);
        g.SetHeight(1f);
        float lean = rng.Next() * 6.28f, turn = rng.Next() * 6.28f;
        Vector3 On(float y) => Around(lean) * (0.045f * y * y) + Vector3.up * y;
        int rings = g.level == 0 ? 6 : g.level == 1 ? 3 : 2;
        var path = new Vector3[rings];
        var radii = new float[rings];
        for (int i = 0; i < rings; i++)
        {
            float t = Mathf.Pow(i / (float)(rings - 1), 1.4f);
            path[i] = On(t);
            radii[i] = Mathf.Lerp(0.034f, 0.003f, Mathf.Pow(t, 0.8f));
        }
        g.Limb(path, radii, Sides(g, 8, 5), g.bark, g.level == 2 ? 0f : 1.3f, 5, turn, darkEnd: 0.9f);
        int twigs = g.level == 0 ? 22 : g.level == 1 ? 12 : 6;
        for (int i = 0; i < twigs; i++)
        {
            float t = (i + 0.5f) / twigs, y = Mathf.Lerp(0.24f, 0.95f, t), angle = turn + i * Golden, reach = Mathf.Lerp(0.17f, 0.05f, t) * rng.Range(0.6f, 1.15f), thick = Mathf.Lerp(0.0085f, 0.004f, t);
            Vector3 start = On(y), end = start + Around(angle) * reach + Vector3.up * (reach * rng.Range(-0.15f, 0.55f));
            if (g.level == 0) g.Limb(new[] { start, Vector3.Lerp(start, end, 0.5f) - Vector3.up * (reach * 0.08f), end }, new[] { thick, thick * 0.7f, 0f }, 3, g.bark, darkEnd: 0.85f);
            else g.Limb(new[] { start, end }, new[] { thick * 1.3f, 0f }, 3, g.bark, darkEnd: 0.85f);
        }
    }

    private static void DeadOak(Grower g, ref Rng rng)
    {
        g.bark = Rgb(122, 104, 86);
        g.SetHeight(0.88f);
        Vector3[] axis = Trunk(g, ref rng, 0.40f, 0.060f, 0.040f, 0.07f, 1.4f, g.bark);
        float turn = rng.Next() * 6.28f;
        int limbs = g.level == 2 ? 5 : 7;
        for (int i = 0; i < limbs; i++)
        {
            float angle = turn + i * Golden, t = i / (float)limbs, reach = rng.Range(0.24f, 0.36f), lift = rng.Range(0.18f, 0.34f) + 0.10f * t;
            Vector3 start = On(axis, Mathf.Lerp(0.62f, 1f, t)), middle = start + Around(angle + rng.Range(-0.5f, 0.5f)) * (reach * 0.5f) + Vector3.up * (lift * 0.62f), end = start + Around(angle) * reach + Vector3.up * lift;
            float thick = rng.Range(0.022f, 0.032f);
            g.Limb(g.level == 2 ? new[] { start, end } : new[] { start, middle, end }, g.level == 2 ? new[] { thick, 0.002f } : new[] { thick, thick * 0.55f, 0.002f }, Sides(g, 5, 3), g.bark, darkEnd: 0.85f);
            int forks = g.level == 0 ? 4 : g.level == 1 ? 2 : 0;
            for (int k = 0; k < 4; k++)
            {
                float where = rng.Range(0.35f, 0.9f), swing = (k & 1) == 0 ? 1f : -1f, length = rng.Range(0.08f, 0.17f), rise = rng.Range(0.1f, 0.9f);
                if (k >= forks) continue;
                Vector3 root = where < 0.5f ? Vector3.Lerp(start, middle, where * 2f) : Vector3.Lerp(middle, end, where * 2f - 1f);
                g.Limb(new[] { root, root + Around(angle + swing * 0.95f) * length + Vector3.up * (length * rise) }, new[] { thick * 0.36f, 0f }, 3, g.bark, darkEnd: 0.85f);
            }
        }
    }

    // ------------------------------------------------------------------ cactuses

    private static void Saguaro(Grower g, ref Rng rng)
    {
        float height = rng.Range(0.46f, 0.60f), radius = rng.Range(0.029f, 0.035f), lean = rng.Next() * 6.28f, turn = rng.Next() * 6.28f;
        Color skin = Rgb(96, 122, 70);
        g.SetHeight(height);
        Vector3 On(float t) => Around(lean) * (0.012f * t * t) + Vector3.up * (height * t);
        g.Column(g.level == 2 ? new[] { On(0f), On(0.94f) } : new[] { On(0f), On(0.12f), On(0.45f), On(0.94f) }, radius, 9, skin, 0.80f);
        if (g.level == 0) for (int i = 0; i < 4; i++) g.Bud(On(0.985f) + Around(turn + i * 1.7f) * (radius * 0.45f), (Vector3.up + Around(turn + i * 1.7f) * 0.6f).normalized, 0.014f, Rgb(214, 74, 88));
        int arms = 1 + (int)(rng.Next() * 3.4f);
        for (int i = 0; i < 4; i++)
        {
            float angle = turn + i * Golden, from = rng.Range(0.36f, 0.60f), reach = rng.Range(0.062f, 0.085f), rise = height * rng.Range(0.20f, 0.42f), thick = radius * rng.Range(0.62f, 0.78f);
            if (i >= arms) continue;
            Vector3 start = On(from) + Around(angle) * (radius * 0.5f), elbow = On(from) + Around(angle) * reach, up = elbow + Vector3.up * (thick * 1.6f), tip = new Vector3(elbow.x, Mathf.Min(height * 0.93f, elbow.y + rise), elbow.z);
            if (g.level == 2) { g.Column(new[] { start, elbow + Vector3.up * thick, tip }, thick, 7, skin, 1f); continue; }
            g.Column(new[] { start, Vector3.Lerp(start, elbow, 0.62f) - Vector3.up * (thick * 0.15f), elbow + Vector3.up * (thick * 0.45f), up + Vector3.up * thick, tip }, thick, 7, skin, 1f);
            if (g.level == 0) g.Bud(tip + Vector3.up * (thick * 0.9f), Vector3.up, 0.013f, Rgb(222, 88, 96));
        }
    }

    private static void OrganPipe(Grower g, ref Rng rng)
    {
        const float height = 0.36f;
        Color skin = Rgb(92, 120, 80);
        g.SetHeight(height);
        float turn = rng.Next() * 6.28f;
        int pipes = g.level == 2 ? 6 : 9;
        for (int i = 0; i < pipes; i++)
        {
            float t = i / (float)pipes, angle = turn + i * Golden, reach = 0.115f * Mathf.Sqrt(t), tall = height * rng.Range(0.62f, 1f) * (1f - 0.22f * t), thick = rng.Range(0.017f, 0.021f);
            Vector3 foot = Around(angle) * (reach * 0.35f), bow = Around(angle) * (reach * 0.85f) + Vector3.up * (tall * 0.22f), tip = Around(angle) * reach + Vector3.up * tall;
            g.Column(g.level == 2 ? new[] { foot, tip } : new[] { foot, bow, Vector3.Lerp(bow, tip, 0.5f), tip }, thick * (g.level == 2 ? 1.25f : 1f), 6, i % 3 == 0 ? new Color(skin.r * 1.06f, skin.g * 1.02f, skin.b * 0.92f, 1f) : skin, 0.9f);
        }
    }

    private static void PricklyPear(Grower g, ref Rng rng)
    {
        g.SetHeight(0.20f);
        float turn = rng.Next() * 6.28f;
        Color fruit = Rgb(188, 44, 84), flower = Rgb(236, 190, 60);
        int stems = 4;
        for (int i = 0; i < stems; i++)
        {
            float angle = turn + i * 1.75f, away = rng.Range(0.02f, 0.055f), size = rng.Range(0.060f, 0.078f), spin = rng.Next() * 6.28f;
            Color skin = Color.Lerp(Rgb(104, 134, 76), Rgb(126, 140, 70), rng.Next());
            Vector3 up = (Vector3.up + Around(angle) * rng.Range(0.15f, 0.45f)).normalized, face = Vector3.Cross(up, Around(spin)).normalized;
            Vector3 top = g.Pad(Around(angle) * away - Vector3.up * 0.008f, up, face, size, size * 0.82f, size * 0.13f, skin);
            for (int k = 0; k < 3; k++)
            {
                float swing = (k - 1) * rng.Range(0.6f, 0.95f), grow = rng.Range(0.66f, 0.88f), twist = rng.Range(-0.7f, 0.7f), bloom = rng.Next();
                if (g.level == 2 && k == 1) continue;
                Vector3 side = Vector3.Cross(up, face).normalized, way = (up * Mathf.Cos(swing) + side * Mathf.Sin(swing) + Vector3.up * 0.25f).normalized;
                Vector3 look = (face + side * twist).normalized; look = (look - way * Vector3.Dot(look, way)).normalized;
                Vector3 root = top - up * (size * (0.06f + 0.22f * Mathf.Abs(Mathf.Sin(swing)))) + side * (Mathf.Sin(swing) * size * 0.34f);
                Vector3 end = g.Pad(root, way, look, size * grow, size * grow * 0.84f, size * grow * 0.12f, skin);
                if (g.level == 0 && bloom > 0.3f)
                    for (int f = -1; f <= 1; f++) g.Bud(end - way * (size * 0.05f * Mathf.Abs(f) * 1.6f) + Vector3.Cross(way, look) * (f * size * 0.17f), (way + Vector3.Cross(way, look) * (f * 0.5f)).normalized, 0.014f, bloom > 0.72f && f == 0 ? flower : fruit);
            }
        }
    }

    private static void Barrels(Grower g, ref Rng rng)
    {
        g.SetHeight(0.15f);
        float turn = rng.Next() * 6.28f;
        for (int i = 0; i < 3; i++)
        {
            float angle = turn + i * 2.2f, size = i == 0 ? rng.Range(0.050f, 0.060f) : rng.Range(0.026f, 0.040f), away = i == 0 ? 0f : 0.058f + size, tall = size * rng.Range(0.7f, 1.1f);
            Vector3 foot = Around(angle) * away;
            g.Column(new[] { foot, foot + Vector3.up * (tall * 0.45f), foot + Vector3.up * tall }, size, 11, Rgb(112, 128, 66), 0.78f, 0.75f);
            if (g.level > 0) continue;
            for (int k = 0; k < 7; k++) g.Bud(foot + Vector3.up * (tall + size * 0.62f) + Around(turn + k * 0.9f) * (size * 0.34f), (Vector3.up + Around(turn + k * 0.9f) * 0.5f).normalized, size * 0.26f, k % 2 == 0 ? Rgb(236, 158, 48) : Rgb(222, 96, 50));
        }
    }

    // ------------------------------------------------------------------ surface

    /// <summary>
    /// Shades of grey around white: overlapping leaves on the left half, bark on the right. Repeats upwards.
    /// </summary>
    public static Color[] PaintSurface(int size)
    {
        int half = size / 2;
        var value = new float[size * size];
        for (int i = 0; i < value.Length; i++) value[i] = 0.66f;
        var rng = new Rng(7);
        int leaves = 1500;
        for (int n = 0; n < leaves; n++)
        {
            float layer = n / (float)leaves, cx = rng.Next() * half, cy = rng.Next() * size, angle = rng.Next() * Mathf.PI * 2f;
            float length = size * rng.Range(0.022f, 0.034f), width = length * rng.Range(0.42f, 0.55f), tone = Mathf.Lerp(0.70f, 1.04f, layer) * rng.Range(0.9f, 1.08f);
            float c = Mathf.Cos(angle), s = Mathf.Sin(angle);
            int reach = Mathf.CeilToInt(length);
            for (int y = -reach; y <= reach; y++)
                for (int x = -reach; x <= reach; x++)
                {
                    float along = (x * c + y * s) / length, across = (-x * s + y * c) / width;
                    float limit = 1f - along * along;
                    if (limit <= 0f || Mathf.Abs(across) > limit) continue;
                    int px = (int)cx + x, py = (((int)cy + y) % size + size) % size;
                    if (px < 0) px += half; else if (px >= half) px -= half;
                    float vein = Mathf.Abs(across) < 0.09f ? 0.90f : 1f, edge = 1f - 0.16f * Mathf.Abs(across) / limit;
                    value[py * size + px] = tone * vein * edge * (1f + 0.07f * along);
                }
        }
        for (int y = 0; y < size; y++)
            for (int x = half; x < size; x++)
            {
                float u = (x - half) / (float)half * Mathf.PI * 2f, v = y / (float)size * Mathf.PI * 2f;
                float wander = 0.55f * Mathf.Sin(v * 2f + 1.3f) + 0.3f * Mathf.Sin(v * 5f + u);
                float ridge = Mathf.Abs(Mathf.Sin(u * 4.5f + wander)) * 0.7f + Mathf.Abs(Mathf.Sin(u * 9f - wander * 1.7f + Mathf.Sin(v * 3f))) * 0.3f;
                float crack = Mathf.Sin(v * 9f + 3f * Mathf.Sin(u * 2f)) * Mathf.Sin(u * 5f + v * 2f);
                value[y * size + x] = Mathf.Lerp(0.74f, 1.06f, ridge) * (crack > 0.72f ? 0.88f : 1f) * rng.Range(0.95f, 1.05f);
            }
        var pixels = new Color[value.Length];
        for (int i = 0; i < value.Length; i++)
        {
            float k = Mathf.Clamp01(value[i]);
            pixels[i] = new Color(k, k, k, 1f);
        }
        return pixels;
    }
}
