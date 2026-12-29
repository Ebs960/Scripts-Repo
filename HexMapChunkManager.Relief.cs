using UnityEngine;

public partial class HexMapChunkManager
{
    internal CampaignTerrainStyleProfile ActiveTerrainStyle => _activeStyle;
    internal bool IsCliff(int tile, int edge) => TryGetTile(tile, out var t) && HexEdgeTraversal.HasCliff(t, edge);

    int NeighborAtEdge(int tile, int edge) => grid.GetTileAtPosition(grid.tileCenters[tile] +
        new Vector3(EdgeNormalX[edge], 0, EdgeNormalZ[edge]) * (_hexRadius * 1.05f));

    static bool IsStillWater(HexTileData tile) =>
        tile.waterType == TileWaterType.Ocean || tile.waterType == TileWaterType.Lake;

    // A single blocked edge dies out at the triple junction. Two blocked edges
    // split the three incident tiles into two ledges. The open pair always shares Y.
    bool TryFormationCorner(int i, int j, int k, out float height)
    {
        height = 0;
        if (!TryGetTile(i, out var a) || !TryGetTile(j, out var b) || !TryGetTile(k, out var c)) return false;
        if ((a.cliffEdgeMask | b.cliffEdgeMask | c.cliffEdgeMask) == 0 &&
            !(UsesGeographicalElevation && (IsStillWater(a) || IsStillWater(b) || IsStillWater(c)))) return false;
        bool ij = HexEdgeTraversal.HasCliffBetween(grid, planetGenerator.data, i, j);
        bool ik = HexEdgeTraversal.HasCliffBetween(grid, planetGenerator.data, i, k);
        bool jk = HexEdgeTraversal.HasCliffBetween(grid, planetGenerator.data, j, k);
        int edges = (ij ? 1 : 0) + (ik ? 1 : 0) + (jk ? 1 : 0);
        bool wet = IsStillWater(a) || IsStillWater(b) || IsStillWater(c);
        if (edges < 2 && wet && !(IsStillWater(a) && IsStillWater(b) && IsStillWater(c)))
        {
            int water = IsStillWater(a) ? i : IsStillWater(b) ? j : k;
            height = GetTileWaterSurfaceY(water, planetGenerator.data[water]) + Style.bevelDrop;
            return true;
        }
        if (edges == 0) return false;
        float y = GetRenderedTerrainWorldY(i), u = GetRenderedTerrainWorldY(j), v = GetRenderedTerrainWorldY(k);
        if (edges == 1) { height = (y + u + v) / 3f; return true; }
        bool Upper(int first, int second) => HexEdgeTraversal.IsHigherSide(planetGenerator.data[first],
            HexEdgeTraversal.GetDirection(grid.tileCenters[first], grid.tileCenters[second], grid.HorizontalPeriod));
        bool high = ij ? Upper(i, j) : Upper(i, k);
        float mid = (Mathf.Min(y, Mathf.Min(u, v)) + Mathf.Max(y, Mathf.Max(u, v))) * 0.5f;
        float own = !ij ? (y + u) * 0.5f : !ik ? (y + v) * 0.5f : y;
        float halfDrop = _activeStyle.cliffMinimumVisualDrop * 0.5f;
        height = high ? Mathf.Max(own, mid + halfDrop) : Mathf.Min(own, mid - halfDrop);
        return true;
    }

    internal Vector4 ReliefData(int tile, float worldY)
    {
        if (!TryGetTile(tile, out var t)) return default;
        float altitude = 0;
        if (t.elevationTier == ElevationTier.Mountain)
        {
            float span = Mathf.Max(0.1f, mountainPeakHeightSummit);
            altitude = Mathf.Clamp01((worldY - GetRenderedTerrainWorldY(tile) + 0.45f) / (span + 0.45f));
        }
        return new Vector4(0, 0, altitude, t.temperature);
    }
}
