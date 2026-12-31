using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Cities, units and the outline of what the camera sees, drawn over the minimap as one mesh.</summary>
[RequireComponent(typeof(CanvasRenderer))]
public sealed class MinimapMarkers : MaskableGraphic
{
    public enum Shape { Unit, Band, City, Capital }

    public struct Marker
    {
        public Vector2 at; // map position, 0 to 1
        public Shape shape;
        public Color32 color, rim;
        public bool selected;
    }

    public readonly List<Marker> markers = new List<Marker>();
    /// <summary>Corners of the camera view on the ground, in map units and not wrapped.</summary>
    public readonly Vector2[] view = new Vector2[4];
    public bool showView;
    /// <summary>The part of the map on display.</summary>
    public Rect window = new Rect(0f, 0f, 1f, 1f);

    private static readonly Color32 Ink = new Color32(10, 14, 24, 235);
    private static readonly Color32 ViewLine = new Color32(255, 240, 190, 255), ViewFill = new Color32(255, 244, 210, 34);
    private static readonly Color32 Gold = new Color32(255, 214, 92, 255);

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        Rect rect = GetPixelAdjustedRect();
        Vector2 Place(Vector2 at) => new Vector2(rect.xMin + (at.x - window.x) / window.width * rect.width,
            rect.yMin + (at.y - window.y) / window.height * rect.height);

        foreach (Marker marker in markers)
        {
            Vector2 at = marker.at;
            at.x = window.x + Mathf.Repeat(at.x - window.x, 1f);
            // Something just left of the window shows its right half at the edge.
            for (int copy = 0; copy >= -1; copy--)
            {
                Vector2 center = Place(new Vector2(at.x + copy, at.y));
                if (center.x < rect.xMin - 12f || center.x > rect.xMax + 12f || center.y < rect.yMin - 12f || center.y > rect.yMax + 12f) continue;
                Draw(mesh, center, marker);
            }
        }

        if (!showView) return;
        for (int copy = -1; copy <= 1; copy++)
        {
            Vector2 a = Place(view[0] + new Vector2(copy, 0f)), b = Place(view[1] + new Vector2(copy, 0f));
            Vector2 c = Place(view[2] + new Vector2(copy, 0f)), d = Place(view[3] + new Vector2(copy, 0f));
            if (Mathf.Max(Mathf.Max(a.x, b.x), Mathf.Max(c.x, d.x)) < rect.xMin || Mathf.Min(Mathf.Min(a.x, b.x), Mathf.Min(c.x, d.x)) > rect.xMax) continue;
            Quad(mesh, a, b, c, d, ViewFill);
            Outline(mesh, a, b, c, d, 2.6f, Ink);
            Outline(mesh, a, b, c, d, 1.25f, ViewLine);
        }
    }

    private static void Draw(VertexHelper mesh, Vector2 at, Marker marker)
    {
        switch (marker.shape)
        {
            case Shape.Capital:
                if (marker.selected) Disc(mesh, at, 10f, Gold, 4, 0f);
                Disc(mesh, at, 8.6f, Ink, 4, 0f);
                Disc(mesh, at, 7.2f, marker.rim, 4, 0f);
                Disc(mesh, at, 5.2f, marker.color, 4, 0f);
                break;
            case Shape.City:
                Disc(mesh, at, 6.8f, Ink, 4, 45f);
                Disc(mesh, at, 5.6f, marker.rim, 4, 45f);
                Disc(mesh, at, 3.9f, marker.color, 4, 45f);
                break;
            case Shape.Band:
                if (marker.selected) Disc(mesh, at, 8f, Gold, 3, 90f);
                Disc(mesh, at, 7f, Ink, 3, 90f);
                Disc(mesh, at, 5.4f, marker.rim, 3, 90f);
                Disc(mesh, at, 3.2f, marker.color, 3, 90f);
                break;
            default:
                if (marker.selected) Disc(mesh, at, 6.4f, Gold, 14, 0f);
                Disc(mesh, at, 4.6f, Ink, 12, 0f);
                Disc(mesh, at, 3.7f, marker.rim, 12, 0f);
                Disc(mesh, at, 2.6f, marker.color, 12, 0f);
                break;
        }
    }

    private static void Disc(VertexHelper mesh, Vector2 at, float size, Color32 tint, int corners, float turn)
    {
        int first = mesh.currentVertCount;
        for (int k = 0; k < corners; k++)
        {
            float angle = (turn + 360f * k / corners) * Mathf.Deg2Rad;
            mesh.AddVert(at + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * size, tint, Vector2.zero);
        }
        for (int k = 2; k < corners; k++) mesh.AddTriangle(first, first + k - 1, first + k);
    }

    private static void Outline(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, float half, Color32 tint)
    {
        Line(mesh, a, b, half, tint);
        Line(mesh, b, c, half, tint);
        Line(mesh, c, d, half, tint);
        Line(mesh, d, a, half, tint);
    }

    private static void Line(VertexHelper mesh, Vector2 from, Vector2 to, float half, Color32 tint)
    {
        Vector2 along = (to - from).normalized * half, side = new Vector2(-along.y, along.x);
        // Square ends close the corners.
        Quad(mesh, from - along - side, from - along + side, to + along + side, to + along - side, tint);
    }

    private static void Quad(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 tint)
    {
        int first = mesh.currentVertCount;
        mesh.AddVert(a, tint, Vector2.zero);
        mesh.AddVert(b, tint, Vector2.zero);
        mesh.AddVert(c, tint, Vector2.zero);
        mesh.AddVert(d, tint, Vector2.zero);
        mesh.AddTriangle(first, first + 1, first + 2);
        mesh.AddTriangle(first, first + 2, first + 3);
    }
}
