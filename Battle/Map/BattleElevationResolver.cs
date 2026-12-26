using UnityEngine;

public static class BattleElevationResolver
{
    public static void GenerateLocalElevations(BattleMap map, HexTileData anchor, int seed)
    {
        if(map==null||anchor==null)return;
        int mapRadius=1;
        foreach(var cell in map.Cells)mapRadius=Mathf.Max(mapRadius,Radial(cell));
        foreach(var cell in map.Cells)
        {
            // Thresholds are fractions of the board so peaks keep their proportions on any map size.
            float radial=Radial(cell)/(float)mapRadius;
            int noise=Positive(seed*31+cell.LocalQ*73856093+cell.LocalR*19349663)%7;
            int level=1;
            if(anchor.isMountain||anchor.elevationTier==ElevationTier.Mountain)
                level=radial<=.2f?3:(radial<=.6f?2:1);
            else if(anchor.isHill||anchor.elevationTier==ElevationTier.Hill)
                level=(radial<=.4f||noise==0)?2:1;
            else if(noise==0) level=0; // flat terrain can contain depressions, never peaks
            if(cell.HasRiver||cell.IsWater)level=0;
            cell.ElevationLevel=Mathf.Clamp(level,0,3);
        }
        SlopeRiverBanks(map);
        LowerBeaches(map);
        ApplyCliffEdges(map);
    }

    // Beaches stay at sea level + 1 and slope inland, so landings are never walled in by cliffs.
    private static void LowerBeaches(BattleMap map)
    {
        foreach(var cell in map.Cells)
        {
            if(!cell.HasBeach)continue;
            cell.ElevationLevel=Mathf.Min(cell.ElevationLevel,1);
            foreach(int n in cell.NeighborIndices??System.Array.Empty<int>())
                if(!map.Cells[n].IsWater)map.Cells[n].ElevationLevel=Mathf.Min(map.Cells[n].ElevationLevel,2);
        }
    }

    // Hill and mountain rivers would otherwise be walled in by cliffs and split the board in two.
    private static void SlopeRiverBanks(BattleMap map)
    {
        foreach(var cell in map.Cells)
        {
            if(!cell.HasRiver)continue;
            foreach(int n in cell.NeighborIndices??System.Array.Empty<int>())
                map.Cells[n].ElevationLevel=Mathf.Min(map.Cells[n].ElevationLevel,1);
        }
    }

    private static int Radial(BattleCell cell)=>Mathf.Max(Mathf.Abs(cell.LocalQ),Mathf.Max(Mathf.Abs(cell.LocalR),Mathf.Abs(cell.LocalS)));
    private static int Positive(int value)=>value==int.MinValue?0:Mathf.Abs(value);
    private static void ApplyCliffEdges(BattleMap map)
    {
        foreach(var cell in map.Cells) foreach(int n in cell.NeighborIndices??System.Array.Empty<int>())
            cell.SetCliffTowardNeighbor(n,Mathf.Abs(cell.ElevationLevel-map.Cells[n].ElevationLevel)>=2);
    }
}
