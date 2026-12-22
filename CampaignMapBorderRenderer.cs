using System.Collections.Generic;
using UnityEngine;

/// <summary>One combined line mesh for all active national and thematic boundaries.</summary>
[DisallowMultipleComponent]
public class CampaignMapBorderRenderer : MonoBehaviour
{
    [SerializeField] private Material borderMaterial;
    private Mesh mesh;
    private MeshFilter meshFilter;
    private MeshRenderer meshRenderer;
    private readonly List<Vector3> vertices = new List<Vector3>();
    private readonly List<Color> vertexColors = new List<Color>();
    private readonly List<int> indices = new List<int>();
    private readonly List<BorderEdge> edges = new List<BorderEdge>();
    private readonly HashSet<int> dirtyEdgeIndices = new HashSet<int>();
    private List<int>[] tileEdges;
    private TileSystem cachedTiles;
    private int[] cachedCategories;
    private CampaignMapMode cachedMode;
    private bool meshNeedsRebuild;

    private struct BorderEdge
    {
        public int tile;
        public int other;
        public Vector3 start;
        public Vector3 end;
        public float wrap;
        public Color color;
        public bool visible;
    }

    public void Rebuild(TileSystem tiles, CampaignMapMode mode, int[] categories, Color[] colors,
        CampaignMapModePresentationData presentation, IEnumerable<int> dirtyTiles = null)
    {
        EnsureComponents();
        if (mode == CampaignMapMode.Normal || tiles == null || categories == null)
        {
            mesh.Clear();
            meshRenderer.enabled = false;
            cachedMode = mode;
            meshNeedsRebuild = true;
            return;
        }

        bool rebuildTopology = dirtyTiles == null || cachedTiles != tiles || cachedCategories != categories ||
            tileEdges == null || tileEdges.Length != categories.Length;
        bool updateAll = rebuildTopology || dirtyTiles == null || cachedMode != mode;
        if (rebuildTopology)
            BuildTopology(tiles, categories.Length);
        cachedTiles = tiles;
        cachedCategories = categories;
        cachedMode = mode;
        bool geometryChanged = false;

        if (updateAll)
        {
            for (int i = 0; i < edges.Count; i++)
                geometryChanged |= UpdateEdge(i, tiles, mode, categories, presentation);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            PerformanceBenchmarkRunner.RecordBorderEdgeUpdates(true, edges.Count);
#endif
        }
        else
        {
            dirtyEdgeIndices.Clear();
            foreach (int tile in dirtyTiles)
            {
                if (tile < 0 || tile >= tileEdges.Length || tileEdges[tile] == null) continue;
                foreach (int edgeIndex in tileEdges[tile])
                    dirtyEdgeIndices.Add(edgeIndex);
            }
            foreach (int edgeIndex in dirtyEdgeIndices)
                geometryChanged |= UpdateEdge(edgeIndex, tiles, mode, categories, presentation);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            PerformanceBenchmarkRunner.RecordBorderEdgeUpdates(false, dirtyEdgeIndices.Count);
#endif
        }

        if (!rebuildTopology && !geometryChanged && !meshNeedsRebuild)
            return;

        vertices.Clear();
        vertexColors.Clear();
        indices.Clear();
        for (int i = 0; i < edges.Count; i++)
        {
            var edge = edges[i];
            if (!edge.visible) continue;
            AddSegment(edge.start, edge.end, edge.color);
            if (edge.wrap != 0f)
                AddSegment(edge.start + Vector3.right * edge.wrap, edge.end + Vector3.right * edge.wrap, edge.color);
        }
        mesh.Clear();
        mesh.SetVertices(vertices);
        mesh.SetColors(vertexColors);
        mesh.SetIndices(indices, MeshTopology.Lines, 0, true);
        meshRenderer.enabled = vertices.Count > 0;
        meshNeedsRebuild = false;
    }

    private void BuildTopology(TileSystem tiles, int count)
    {
        edges.Clear();
        tileEdges = new List<int>[count];
        for (int tile = 0; tile < count; tile++)
        {
            int[] neighbours = tiles.GetNeighbors(tile);
            for (int n = 0; n < neighbours.Length; n++)
            {
                int other = neighbours[n];
                if (other <= tile || other < 0 || other >= count) continue; // shared edge exactly once
                int edgeIndex = edges.Count;
                edges.Add(new BorderEdge { tile = tile, other = other });
                if (tileEdges[tile] == null) tileEdges[tile] = new List<int>(6);
                if (tileEdges[other] == null) tileEdges[other] = new List<int>(6);
                tileEdges[tile].Add(edgeIndex);
                tileEdges[other].Add(edgeIndex);
            }
        }

        int maximumVertexCount = edges.Count * 4;
        if (vertices.Capacity < maximumVertexCount) vertices.Capacity = maximumVertexCount;
        if (vertexColors.Capacity < maximumVertexCount) vertexColors.Capacity = maximumVertexCount;
        if (indices.Capacity < maximumVertexCount) indices.Capacity = maximumVertexCount;
    }

    private bool UpdateEdge(int edgeIndex, TileSystem tiles, CampaignMapMode mode, int[] categories,
        CampaignMapModePresentationData presentation)
    {
        var edge = edges[edgeIndex];
        var previous = edge;
        bool national = SupportsNational(mode) &&
            tiles.GetTileData(edge.tile)?.owner != tiles.GetTileData(edge.other)?.owner;
        bool thematic = SupportsThematic(mode) && categories[edge.tile] != categories[edge.other];
        edge.visible = national || thematic;
        if (edge.visible)
        {
            Vector3 a = tiles.GetTileCenter(edge.tile), b = tiles.GetTileCenter(edge.other);
            float period = tiles.HorizontalPeriod;
            float wrap = period > 0f ? Mathf.Round((b.x - a.x) / period) * period : 0f;
            edge.wrap = wrap;
            b.x -= wrap;
            Vector3 across = b - a;
            across.y = 0f;
            Vector3 midpoint = (a + b) * .5f;
            Vector3 halfEdge = Vector3.Cross(Vector3.up, across) * (0.5f / Mathf.Sqrt(3f));
            edge.start = SampleBorderPoint(tiles, edge.tile, edge.other, midpoint - halfEdge, wrap);
            edge.end = SampleBorderPoint(tiles, edge.tile, edge.other, midpoint + halfEdge, wrap);
            edge.color = national ? presentation.nationalBorderColor : presentation.thematicBorderColor;
        }
        edges[edgeIndex] = edge;
        return previous.visible != edge.visible || previous.wrap != edge.wrap
            || !previous.start.Equals(edge.start) || !previous.end.Equals(edge.end)
            || !previous.color.Equals(edge.color);
    }

    private void EnsureComponents()
    {
        if (mesh != null) return;
        meshFilter = GetComponent<MeshFilter>() ?? gameObject.AddComponent<MeshFilter>();
        meshRenderer = GetComponent<MeshRenderer>() ?? gameObject.AddComponent<MeshRenderer>();
        mesh = new Mesh { name = "Campaign Map Borders", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.MarkDynamic(); meshFilter.sharedMesh = mesh;
        if (borderMaterial != null) meshRenderer.sharedMaterial = borderMaterial;
    }
    private void OnDestroy()
    {
        if (mesh != null) Destroy(mesh);
    }

    private void AddSegment(Vector3 start, Vector3 end, Color color)
    {
        indices.Add(vertices.Count);
        indices.Add(vertices.Count + 1);
        vertices.Add(start); vertices.Add(end);
        vertexColors.Add(color); vertexColors.Add(color);
    }

    private static Vector3 SampleBorderPoint(TileSystem tiles, int tile, int other, Vector3 point, float wrap)
    {
        float first = tiles.GetTileSurfacePosition(tile, point).y;
        float second = tiles.GetTileSurfacePosition(other, point + Vector3.right * wrap).y;
        point.y = Mathf.Max(first, second) + .025f;
        return point;
    }
    private static bool SupportsNational(CampaignMapMode mode) => mode == CampaignMapMode.PoliticalOwnership || mode == CampaignMapMode.GovernmentType || mode == CampaignMapMode.Administration || mode == CampaignMapMode.Diplomacy;
    private static bool SupportsThematic(CampaignMapMode mode) => mode == CampaignMapMode.GovernmentType || mode == CampaignMapMode.Religion || mode == CampaignMapMode.Continents || mode == CampaignMapMode.Administration;

    public static bool ShouldCreateNationalEdge(int tile, int neighbour, Civilization owner, Civilization neighbourOwner)
        => neighbour > tile && owner != neighbourOwner;
    public static bool ShouldCreateThematicEdge(int tile, int neighbour, int category, int neighbourCategory)
        => neighbour > tile && category != neighbourCategory;
}
