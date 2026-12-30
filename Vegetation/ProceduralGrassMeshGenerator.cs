using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public struct ProceduralGrassSettings
{
    public Vector2Int bladeCount;
    [Tooltip("Blade height range in mesh units (instances are rescaled by the database).")]
    public Vector2 height;
    [Tooltip("Blade base width range in mesh units.")]
    public Vector2 width;
    [Tooltip("0 = straight blades, 1 = strongly curved outward.")]
    public Vector2 curvature;
    [Tooltip("Radius of the tuft footprint in mesh units.")]
    [Min(0f)] public float spread;
    [Tooltip("Segments below the pointed tip. Each blade has 2*segments-1 triangles.")]
    public Vector2Int segments;
    [Tooltip("Outward lean of the blade base direction, in degrees from vertical.")]
    [Range(0f, 60f)] public float lean;
    public Color baseColor;
    public Color tipColor;
    [Range(0f, 0.5f)] public float colorVariation;
    public int seed;
    [Tooltip("Tufts in one clump. Zero or one is a single tuft.")]
    [Min(0)] public int tufts;
    [Tooltip("Radius over which the tufts of a clump are scattered, in mesh units.")]
    [Min(0f)] public float clumpRadius;

    public static ProceduralGrassSettings Default(ProceduralGrassType type)
    {
        switch (type)
        {
            case ProceduralGrassType.Tall:
                return new ProceduralGrassSettings
                {
                    bladeCount = new Vector2Int(5, 7),
                    height = new Vector2(0.8f, 1.15f),
                    width = new Vector2(0.06f, 0.085f),
                    curvature = new Vector2(0.2f, 0.45f),
                    spread = 0.1f,
                    segments = new Vector2Int(3, 3),
                    lean = 12f,
                    baseColor = new Color(0.16f, 0.3f, 0.09f),
                    tipColor = new Color(0.42f, 0.62f, 0.22f),
                    colorVariation = 0.12f,
                    seed = 7331,
                };
            case ProceduralGrassType.Dry:
                return new ProceduralGrassSettings
                {
                    bladeCount = new Vector2Int(4, 6),
                    height = new Vector2(0.45f, 0.78f),
                    width = new Vector2(0.05f, 0.08f),
                    curvature = new Vector2(0.3f, 1f),
                    spread = 0.13f,
                    segments = new Vector2Int(2, 3),
                    lean = 24f,
                    baseColor = new Color(0.38f, 0.3f, 0.15f),
                    tipColor = new Color(0.8f, 0.7f, 0.43f),
                    colorVariation = 0.16f,
                    seed = 9127,
                };
            default:
                return new ProceduralGrassSettings
                {
                    bladeCount = new Vector2Int(4, 6),
                    height = new Vector2(0.32f, 0.52f),
                    width = new Vector2(0.06f, 0.09f),
                    curvature = new Vector2(0.65f, 0.95f),
                    spread = 0.12f,
                    segments = new Vector2Int(2, 2),
                    lean = 30f,
                    baseColor = new Color(0.2f, 0.29f, 0.12f),
                    tipColor = new Color(0.45f, 0.55f, 0.3f),
                    colorVariation = 0.1f,
                    seed = 4211,
                };
        }
    }

    /// <summary>Narrow, upright blades used as the reed fallback until authored reeds are assigned.</summary>
    public static ProceduralGrassSettings Reed() => new ProceduralGrassSettings
    {
        bladeCount = new Vector2Int(6, 8),
        height = new Vector2(1.1f, 1.6f),
        width = new Vector2(0.035f, 0.05f),
        curvature = new Vector2(0.05f, 0.25f),
        spread = 0.12f,
        segments = new Vector2Int(3, 3),
        lean = 7f,
        baseColor = new Color(0.25f, 0.3f, 0.12f),
        tipColor = new Color(0.55f, 0.55f, 0.3f),
        colorVariation = 0.1f,
        seed = 1931,
    };

    /// <summary>Wide arching fronds used as the fern fallback.</summary>
    public static ProceduralGrassSettings Fern() => new ProceduralGrassSettings
    {
        bladeCount = new Vector2Int(6, 7),
        height = new Vector2(0.45f, 0.6f),
        width = new Vector2(0.14f, 0.18f),
        curvature = new Vector2(0.9f, 1f),
        spread = 0.06f,
        segments = new Vector2Int(3, 3),
        lean = 40f,
        baseColor = new Color(0.1f, 0.24f, 0.08f),
        tipColor = new Color(0.3f, 0.5f, 0.18f),
        colorVariation = 0.1f,
        seed = 5813,
    };
}

/// <summary>
/// Builds lightweight grass tufts: tapered, segmented, curved blades with a pointed tip and a
/// bottom-centered pivot. Vertex color alpha stores the wind weight (0 at the base, 1 at the tip).
/// </summary>
public static class ProceduralGrassMeshGenerator
{
    public static Mesh Generate(ProceduralGrassSettings settings, string name = null, bool reduced = false)
    {
        var random = new System.Random(settings.seed);
        int minBlades = Mathf.Max(1, settings.bladeCount.x);
        int maxBlades = Mathf.Max(minBlades, settings.bladeCount.y);
        int tufts = Mathf.Max(1, settings.tufts);
        if (reduced && tufts > 1) tufts = Mathf.Max(2, Mathf.CeilToInt(tufts * 0.6f));
        int blades = random.Next(minBlades, maxBlades + 1);
        if (reduced) blades = Mathf.Max(2, Mathf.CeilToInt(blades * 0.5f));

        var vertices = new List<Vector3>(blades * 8);
        var normals = new List<Vector3>(blades * 8);
        var uvs = new List<Vector2>(blades * 8);
        var colors = new List<Color>(blades * 8);
        var triangles = new List<int>(blades * 15);

        float clumpTurn = settings.tufts > 1 ? (float)random.NextDouble() * Mathf.PI * 2f : 0f;
        for (int tuft = 0; tuft < tufts; tuft++)
        {
        // A golden-angle spiral with jitter spreads the tufts evenly without a visible pattern.
        Vector3 tuftCenter = Vector3.zero;
        float tuftSize = 1f;
        if (tufts > 1)
        {
            float reach = settings.clumpRadius * Mathf.Sqrt((tuft + Range(random, 0.2f, 0.8f)) / tufts);
            float direction = clumpTurn + tuft * 2.39996323f + Range(random, -0.5f, 0.5f);
            tuftCenter = new Vector3(Mathf.Cos(direction) * reach, 0f, Mathf.Sin(direction) * reach);
            tuftSize = Range(random, 0.65f, 1f);
        }
        float startAngle = (float)random.NextDouble() * Mathf.PI * 2f;
        for (int b = 0; b < blades; b++)
        {
            // Even angular coverage with jitter keeps the silhouette full from every side.
            float angle = startAngle + (b + Range(random, -0.3f, 0.3f)) * Mathf.PI * 2f / blades;
            var outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            float baseRadius = settings.spread * Mathf.Sqrt((float)random.NextDouble());
            Vector3 basePosition = tuftCenter + outward * baseRadius;
            float height = tuftSize * Range(random, settings.height.x, settings.height.y);
            float width = Range(random, settings.width.x, settings.width.y);
            float curvature = Mathf.Clamp01(Range(random, settings.curvature.x, settings.curvature.y));
            int segments = Mathf.Clamp(random.Next(settings.segments.x, Mathf.Max(settings.segments.x, settings.segments.y) + 1), 1, 6);
            if (reduced) segments = Mathf.Min(segments, 2);
            float leanRadians = settings.lean * Mathf.Deg2Rad * Range(random, 0.6f, 1.1f);
            float twist = Range(random, -0.5f, 0.5f);
            Color tint = Vary(random, settings.tipColor, settings.colorVariation);
            Color root = Vary(random, settings.baseColor, settings.colorVariation * 0.5f);
            AddBlade(vertices, normals, uvs, colors, triangles, basePosition, outward, height, width,
                curvature, leanRadians, twist, segments, root, tint);
        }
        }

        var mesh = new Mesh { name = name ?? "Procedural Grass" };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.SetColors(colors);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    public static Mesh Generate(ProceduralGrassType type, bool reduced = false) =>
        Generate(ProceduralGrassSettings.Default(type), $"Procedural {type} Grass{(reduced ? " LOD1" : "")}", reduced);

    private static void AddBlade(List<Vector3> vertices, List<Vector3> normals, List<Vector2> uvs,
        List<Color> colors, List<int> triangles, Vector3 basePosition, Vector3 outward, float height,
        float width, float curvature, float lean, float twist, int segments, Color rootColor, Color tipColor)
    {
        int start = vertices.Count;
        Vector3 side = Vector3.Cross(Vector3.up, outward).normalized;
        side = Quaternion.AngleAxis(twist * 57.2958f, Vector3.up) * side;

        for (int row = 0; row < segments; row++)
            AddRow((float)row / segments, false);
        // Pointed tip.
        AddRow(1f, true);

        for (int row = 0; row < segments - 1; row++)
        {
            int a = start + row * 2;
            int c = a + 2;
            triangles.Add(a); triangles.Add(c); triangles.Add(a + 1);
            triangles.Add(a + 1); triangles.Add(c); triangles.Add(c + 1);
        }
        int lastRow = start + (segments - 1) * 2;
        int tip = lastRow + 2;
        triangles.Add(lastRow); triangles.Add(tip); triangles.Add(lastRow + 1);

        void AddRow(float t, bool isTip)
        {
            Vector3 center = BladePoint(basePosition, outward, height, curvature, lean, t);
            Vector3 ahead = BladePoint(basePosition, outward, height, curvature, lean, Mathf.Min(1f, t + 0.05f));
            Vector3 behind = BladePoint(basePosition, outward, height, curvature, lean, Mathf.Max(0f, t - 0.05f));
            Vector3 tangent = (ahead - behind).normalized;
            Vector3 normal = Vector3.Cross(side, tangent).normalized;
            if (Vector3.Dot(normal, outward) < 0f) normal = -normal;
            // Bias toward up so tufts shade like a soft volume rather than flat cards.
            normal = Vector3.Lerp(normal, Vector3.up, 0.45f).normalized;
            Color color = Color.Lerp(rootColor * 0.75f, tipColor, Mathf.SmoothStep(0f, 1f, t));
            color.a = Mathf.Pow(t, 1.5f);
            if (isTip)
            {
                vertices.Add(center);
                normals.Add(normal);
                uvs.Add(new Vector2(0.5f, 1f));
                colors.Add(color);
                return;
            }

            float halfWidth = width * 0.5f * Mathf.Pow(1f - t, 0.8f);
            vertices.Add(center - side * halfWidth);
            vertices.Add(center + side * halfWidth);
            normals.Add(normal);
            normals.Add(normal);
            uvs.Add(new Vector2(0f, t));
            uvs.Add(new Vector2(1f, t));
            colors.Add(color);
            colors.Add(color);
        }
    }

    private static Vector3 BladePoint(Vector3 basePosition, Vector3 outward, float height, float curvature, float lean, float t)
    {
        // Lean the base direction outward, then bend further toward the tip.
        float bend = lean + curvature * 1.2f * t * t;
        float along = height * t;
        float horizontal = Mathf.Sin(Mathf.Min(bend, 1.45f)) * along * 0.85f;
        float vertical = Mathf.Cos(Mathf.Min(bend, 1.45f)) * along;
        return basePosition + outward * horizontal + Vector3.up * vertical;
    }

    private static float Range(System.Random random, float min, float max) =>
        min + (float)random.NextDouble() * (max - min);

    private static Color Vary(System.Random random, Color color, float amount)
    {
        float v = 1f + Range(random, -amount, amount);
        float hue = Range(random, -amount, amount) * 0.5f;
        return new Color(
            Mathf.Clamp01(color.r * v * (1f + hue)),
            Mathf.Clamp01(color.g * v),
            Mathf.Clamp01(color.b * v * (1f - hue)),
            1f);
    }

    public static int TriangleCount(Mesh mesh) => mesh != null ? (int)(mesh.GetIndexCount(0) / 3) : 0;
}
