using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Flat-shaded, vertex-colored stand-ins for unassigned vegetation categories. Bottom-centered
/// pivots; vertex color alpha stores the wind weight.
/// </summary>
public static class VegetationFallbackMeshes
{
    private static readonly Color Bark = new Color(0.3f, 0.2f, 0.12f);
    private static readonly Color DeadBark = new Color(0.36f, 0.31f, 0.26f);
    private static readonly Color ConiferLeaf = new Color(0.1f, 0.24f, 0.13f);
    private static readonly Color BroadLeaf = new Color(0.17f, 0.33f, 0.12f);
    private static readonly Color AcaciaLeaf = new Color(0.33f, 0.38f, 0.15f);
    private static readonly Color BushLeaf = new Color(0.2f, 0.32f, 0.13f);
    private static readonly Color Stone = new Color(0.45f, 0.43f, 0.4f);

    private sealed class Builder
    {
        public readonly List<Vector3> vertices = new List<Vector3>();
        public readonly List<Vector3> normals = new List<Vector3>();
        public readonly List<Color> colors = new List<Color>();
        public readonly List<int> triangles = new List<int>();

        public void Triangle(Vector3 a, Vector3 b, Vector3 c, Color color)
        {
            Vector3 normal = Vector3.Cross(b - a, c - a);
            if (normal.sqrMagnitude < 1e-12f) return;
            normal.Normalize();
            int start = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c);
            normals.Add(normal); normals.Add(normal); normals.Add(normal);
            colors.Add(color); colors.Add(color); colors.Add(color);
            triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
        }

        public void Prism(Vector3 bottom, Vector3 top, float bottomRadius, float topRadius, int sides, Color color, bool cap = false)
        {
            Vector3 axis = (top - bottom).normalized;
            Vector3 u = Vector3.Cross(axis, Mathf.Abs(axis.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
            Vector3 v = Vector3.Cross(axis, u);
            for (int i = 0; i < sides; i++)
            {
                float a0 = i * Mathf.PI * 2f / sides;
                float a1 = (i + 1) * Mathf.PI * 2f / sides;
                Vector3 d0 = u * Mathf.Cos(a0) + v * Mathf.Sin(a0);
                Vector3 d1 = u * Mathf.Cos(a1) + v * Mathf.Sin(a1);
                Vector3 b0 = bottom + d0 * bottomRadius, b1 = bottom + d1 * bottomRadius;
                Vector3 t0 = top + d0 * topRadius, t1 = top + d1 * topRadius;
                Triangle(b0, t1, b1, color);
                if (topRadius > 1e-4f) Triangle(b0, t0, t1, color);
                if (cap && topRadius > 1e-4f) Triangle(top, t1, t0, color);
            }
        }

        public void Blob(Vector3 center, Vector3 radii, int sides, int rings, Color color, System.Random random, float jitter)
        {
            var grid = new Vector3[rings + 1, sides];
            for (int r = 0; r <= rings; r++)
            {
                float phi = Mathf.PI * r / rings;
                for (int s = 0; s < sides; s++)
                {
                    float theta = Mathf.PI * 2f * s / sides;
                    float noise = (r == 0 || r == rings) ? 1f : 1f + ((float)random.NextDouble() * 2f - 1f) * jitter;
                    var direction = new Vector3(Mathf.Sin(phi) * Mathf.Cos(theta), Mathf.Cos(phi), Mathf.Sin(phi) * Mathf.Sin(theta));
                    grid[r, s] = center + Vector3.Scale(direction, radii) * noise;
                }
            }
            for (int r = 0; r < rings; r++)
                for (int s = 0; s < sides; s++)
                {
                    int n = (s + 1) % sides;
                    float shade = Mathf.Lerp(0.8f, 1.12f, 1f - (float)r / rings);
                    Color c = color * shade; c.a = 1f;
                    Triangle(grid[r, s], grid[r, n], grid[r + 1, s], c);
                    Triangle(grid[r, n], grid[r + 1, n], grid[r + 1, s], c);
                }
        }

        public Mesh Build(string name, float trunkHeight)
        {
            float top = 0f;
            for (int i = 0; i < vertices.Count; i++) top = Mathf.Max(top, vertices[i].y);
            for (int i = 0; i < colors.Count; i++)
            {
                Color c = colors[i];
                float y = vertices[i].y;
                // Trunks stay nearly rigid; crowns sway in proportion to height above the trunk.
                c.a = y <= trunkHeight ? 0.15f * y / Mathf.Max(0.001f, trunkHeight)
                    : Mathf.Lerp(0.15f, 1f, Mathf.Pow((y - trunkHeight) / Mathf.Max(0.001f, top - trunkHeight), 1.3f));
                colors[i] = c;
            }
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }

    public static Mesh Conifer(bool reduced)
    {
        var b = new Builder();
        int sides = reduced ? 5 : 7;
        b.Prism(Vector3.zero, Vector3.up * 0.55f, 0.08f, 0.06f, reduced ? 4 : 6, Bark);
        if (reduced)
        {
            b.Prism(Vector3.up * 0.4f, Vector3.up * 2.4f, 0.62f, 0f, sides, ConiferLeaf);
        }
        else
        {
            b.Prism(Vector3.up * 0.45f, Vector3.up * 1.45f, 0.62f, 0.05f, sides, ConiferLeaf * 0.92f, true);
            b.Prism(Vector3.up * 1.0f, Vector3.up * 1.95f, 0.47f, 0.04f, sides, ConiferLeaf, true);
            b.Prism(Vector3.up * 1.5f, Vector3.up * 2.45f, 0.3f, 0f, sides, ConiferLeaf * 1.1f);
        }
        return b.Build(reduced ? "Procedural Conifer LOD1" : "Procedural Conifer", 0.5f);
    }

    public static Mesh Broadleaf(bool reduced, int seed)
    {
        var random = new System.Random(seed);
        var b = new Builder();
        b.Prism(Vector3.zero, Vector3.up * 1.0f, 0.09f, 0.065f, reduced ? 4 : 6, Bark);
        if (reduced)
        {
            b.Blob(Vector3.up * 1.55f, new Vector3(0.75f, 0.68f, 0.75f), 6, 3, BroadLeaf, random, 0.12f);
        }
        else
        {
            b.Prism(Vector3.up * 0.8f, new Vector3(0.35f, 1.3f, 0.1f), 0.04f, 0.025f, 4, Bark);
            b.Blob(Vector3.up * 1.6f, new Vector3(0.7f, 0.6f, 0.7f), 8, 4, BroadLeaf, random, 0.15f);
            b.Blob(new Vector3(0.38f, 1.38f, 0.12f), new Vector3(0.42f, 0.38f, 0.42f), 7, 3, BroadLeaf * 0.92f, random, 0.15f);
            b.Blob(new Vector3(-0.3f, 1.45f, -0.25f), new Vector3(0.4f, 0.36f, 0.4f), 7, 3, BroadLeaf * 1.06f, random, 0.15f);
        }
        return b.Build(reduced ? "Procedural Broadleaf LOD1" : "Procedural Broadleaf", 0.95f);
    }

    public static Mesh Umbrella(bool reduced)
    {
        var random = new System.Random(71);
        var b = new Builder();
        b.Prism(Vector3.zero, new Vector3(0.08f, 1.15f, 0f), 0.075f, 0.05f, reduced ? 4 : 6, Bark);
        if (!reduced)
        {
            b.Prism(new Vector3(0.06f, 0.9f, 0f), new Vector3(0.55f, 1.3f, 0.15f), 0.035f, 0.02f, 4, Bark);
            b.Prism(new Vector3(0.06f, 0.95f, 0f), new Vector3(-0.45f, 1.3f, -0.2f), 0.035f, 0.02f, 4, Bark);
        }
        b.Blob(new Vector3(0.05f, 1.38f, 0f), new Vector3(1.05f, 0.2f, 0.95f), reduced ? 6 : 9, reduced ? 2 : 3, AcaciaLeaf, random, 0.12f);
        return b.Build(reduced ? "Procedural Acacia LOD1" : "Procedural Acacia", 1.1f);
    }

    public static Mesh DeadTree()
    {
        var b = new Builder();
        b.Prism(Vector3.zero, new Vector3(0.05f, 1.5f, 0f), 0.085f, 0.03f, 5, DeadBark);
        b.Prism(new Vector3(0.02f, 0.8f, 0f), new Vector3(0.45f, 1.3f, 0.1f), 0.04f, 0.012f, 4, DeadBark);
        b.Prism(new Vector3(0.03f, 1.05f, 0f), new Vector3(-0.38f, 1.45f, -0.15f), 0.035f, 0.01f, 4, DeadBark);
        b.Prism(new Vector3(0.04f, 1.25f, 0f), new Vector3(0.15f, 1.7f, 0.32f), 0.03f, 0.008f, 4, DeadBark);
        return b.Build("Procedural Dead Tree", 1.7f);
    }

    public static Mesh Bush(bool reduced)
    {
        var random = new System.Random(reduced ? 5 : 3);
        var b = new Builder();
        if (reduced)
        {
            b.Blob(Vector3.up * 0.32f, new Vector3(0.5f, 0.34f, 0.46f), 6, 3, BushLeaf, random, 0.18f);
        }
        else
        {
            b.Blob(new Vector3(0f, 0.36f, 0f), new Vector3(0.48f, 0.36f, 0.45f), 8, 4, BushLeaf, random, 0.18f);
            b.Blob(new Vector3(0.32f, 0.26f, 0.12f), new Vector3(0.3f, 0.26f, 0.3f), 6, 3, BushLeaf * 0.9f, random, 0.18f);
            b.Blob(new Vector3(-0.28f, 0.24f, -0.15f), new Vector3(0.3f, 0.24f, 0.28f), 6, 3, BushLeaf * 1.08f, random, 0.18f);
        }
        return b.Build(reduced ? "Procedural Bush LOD1" : "Procedural Bush", 0.02f);
    }

    public static Mesh Rock(bool reduced, int seed)
    {
        var random = new System.Random(seed);
        var b = new Builder();
        Color tone = Stone * (0.85f + (float)random.NextDouble() * 0.3f);
        tone.a = 1f;
        b.Blob(new Vector3(0f, 0.32f, 0f), new Vector3(0.6f, 0.42f, 0.5f), reduced ? 5 : 8, reduced ? 3 : 5, tone, random, 0.22f);
        Mesh mesh = b.Build(reduced ? "Procedural Rock LOD1" : "Procedural Rock", 10f);
        // Rocks never sway; the bottom of the blob sits slightly below ground after offset.
        var colors = new List<Color>();
        mesh.GetColors(colors);
        for (int i = 0; i < colors.Count; i++) { Color c = colors[i]; c.a = 0f; colors[i] = c; }
        mesh.SetColors(colors);
        Vector3[] vertices = mesh.vertices;
        float minY = float.MaxValue;
        for (int i = 0; i < vertices.Length; i++) minY = Mathf.Min(minY, vertices[i].y);
        for (int i = 0; i < vertices.Length; i++) vertices[i].y -= minY;
        mesh.vertices = vertices;
        mesh.RecalculateBounds();
        return mesh;
    }
}
