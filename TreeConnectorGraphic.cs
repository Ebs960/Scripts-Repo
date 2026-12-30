using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Draws every prerequisite connector of a research tree as one mesh behind the nodes. The routes are
/// computed once per layout; scrolling only moves the shared content transform.
/// </summary>
[RequireComponent(typeof(CanvasRenderer))]
public sealed class TreeConnectorGraphic : MaskableGraphic
{
    private static readonly Color Gold = new Color(0.76f, 0.63f, 0.35f, 1f);
    private static readonly Color Outline = new Color(0.05f, 0.07f, 0.11f, 1f);
    private const float Thickness = 4.5f;
    private const float OutlineWidth = 2.25f;
    private const float CornerRadius = 11f;
    private const int CornerSteps = 3;
    private const int VertexLimit = 64000;

    private List<TreeConnectorPath> paths = new List<TreeConnectorPath>();
    private readonly HashSet<int> junctions = new HashSet<int>();
    private readonly List<Vector2> strip = new List<Vector2>(32);

    public int PathCount => paths.Count;

    /// <summary>Replaces the connectors of a tree. Rects are node bounds in content layout space.</summary>
    public static TreeConnectorGraphic Build(RectTransform content, IReadOnlyList<Rect> nodes, IReadOnlyList<TreeConnectorLink> links, Vector2 size)
    {
        if (content == null || nodes == null || links == null || links.Count == 0) return null;
        var host = new GameObject("PrerequisiteConnectors", typeof(RectTransform), typeof(CanvasRenderer));
        host.layer = content.gameObject.layer;
        var rect = (RectTransform)host.transform;
        rect.SetParent(content, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = size;
        rect.SetSiblingIndex(Mathf.Min(1, content.childCount - 1)); // above the mural, below every node

        var routed = new List<TreeConnectorNode>(nodes.Count);
        foreach (var node in nodes)
            routed.Add(new TreeConnectorNode { x = node.center.x, y = node.center.y, halfWidth = node.width * 0.5f, halfHeight = node.height * 0.5f });
        var graphic = host.AddComponent<TreeConnectorGraphic>();
        graphic.raycastTarget = false;
        graphic.paths = TreeConnectorRouter.Route(routed, links);
        var seen = new HashSet<int>();
        foreach (var path in graphic.paths)
            if (path.points.Count > 2 && !seen.Add(path.from)) graphic.junctions.Add(path.from);
        graphic.SetVerticesDirty();
        return graphic;
    }

    protected override void OnPopulateMesh(VertexHelper vertices)
    {
        vertices.Clear();
        // The outline of every connector is written first, so crossings read as clean gold lines.
        for (int pass = 0; pass < 2; pass++)
        {
            float half = Thickness * 0.5f + (pass == 0 ? OutlineWidth : 0f);
            Color32 tint = (pass == 0 ? Outline : Gold) * color;
            foreach (var path in paths)
            {
                if (vertices.currentVertCount > VertexLimit) return;
                BuildStrip(path);
                AddStrip(vertices, half, tint);
            }
            var marked = new HashSet<int>();
            foreach (var path in paths)
                if (junctions.Contains(path.from) && path.points.Count > 2 && marked.Add(path.from))
                    AddDiamond(vertices, ToVector(path.points[1]), 6.5f + (pass == 0 ? OutlineWidth * 1.4f : 0f), tint);
        }
    }

    private static Vector2 ToVector(TreeConnectorPoint point) => new Vector2(point.x, point.y);

    private void BuildStrip(TreeConnectorPath path)
    {
        strip.Clear();
        var points = path.points;
        strip.Add(ToVector(points[0]));
        for (int i = 1; i < points.Count - 1; i++)
        {
            Vector2 previous = ToVector(points[i - 1]), corner = ToVector(points[i]), next = ToVector(points[i + 1]);
            Vector2 inward = previous - corner, outward = next - corner;
            float radius = Mathf.Min(CornerRadius, Mathf.Min(inward.magnitude, outward.magnitude) * 0.5f);
            if (radius < 0.5f) { strip.Add(corner); continue; }
            Vector2 start = corner + inward.normalized * radius, end = corner + outward.normalized * radius;
            for (int step = 0; step <= CornerSteps; step++)
            {
                float t = step / (float)CornerSteps;
                strip.Add(Vector2.Lerp(Vector2.Lerp(start, corner, t), Vector2.Lerp(corner, end, t), t));
            }
        }
        strip.Add(ToVector(points[points.Count - 1]));
    }

    private void AddStrip(VertexHelper vertices, float half, Color32 tint)
    {
        int first = vertices.currentVertCount;
        for (int i = 0; i < strip.Count; i++)
        {
            Vector2 before = i > 0 ? (strip[i] - strip[i - 1]).normalized : (strip[1] - strip[0]).normalized;
            Vector2 after = i < strip.Count - 1 ? (strip[i + 1] - strip[i]).normalized : before;
            Vector2 tangent = before + after;
            tangent = tangent.sqrMagnitude > 1e-6f ? tangent.normalized : before;
            var normal = new Vector2(-tangent.y, tangent.x);
            float miter = half / Mathf.Max(0.5f, Mathf.Abs(Vector2.Dot(normal, new Vector2(-before.y, before.x))));
            vertices.AddVert(strip[i] + normal * miter, tint, Vector2.zero);
            vertices.AddVert(strip[i] - normal * miter, tint, Vector2.zero);
            if (i == 0) continue;
            int v = first + i * 2;
            vertices.AddTriangle(v - 2, v, v - 1);
            vertices.AddTriangle(v - 1, v, v + 1);
        }
    }

    private static void AddDiamond(VertexHelper vertices, Vector2 center, float size, Color32 tint)
    {
        int first = vertices.currentVertCount;
        vertices.AddVert(center + Vector2.up * size, tint, Vector2.zero);
        vertices.AddVert(center + Vector2.right * size, tint, Vector2.zero);
        vertices.AddVert(center + Vector2.down * size, tint, Vector2.zero);
        vertices.AddVert(center + Vector2.left * size, tint, Vector2.zero);
        vertices.AddTriangle(first, first + 1, first + 2);
        vertices.AddTriangle(first, first + 2, first + 3);
    }
}
