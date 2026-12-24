using System.Collections.Generic;
using UnityEngine;

public sealed class BattleLineOfSight
{
    public bool HasLineOfSight(BattleSession session, BattleUnitState attacker, BattleUnitState defender, out BattleLosBlockReason reason)
    {
        reason=BattleLosBlockReason.None;
        if(session==null||attacker==null||defender==null){reason=BattleLosBlockReason.InvalidTarget;return false;}
        int distance=session.MapDistance(attacker.CellIndex,defender.CellIndex);
        if(distance>Mathf.FloorToInt(Mathf.Max(3f,attacker.Snapshot.Range))){reason=BattleLosBlockReason.OutOfRange;return false;}
        return HasLineOfSight(session, attacker.CellIndex, defender.CellIndex, out reason);
    }

    public bool HasLineOfSight(BattleSession session, int fromCell, int toCell, out BattleLosBlockReason reason)
    {
        reason = BattleLosBlockReason.None;
        if (session?.Map.GetCell(fromCell) == null || session.Map.GetCell(toCell) == null)
        { reason = BattleLosBlockReason.InvalidTarget; return false; }
        // Whether terrain blocks the line depends only on the two cells, so it is remembered
        // per cell pair until the battle state (and with it possibly the cover) changes.
        if(!ReferenceEquals(cacheSession,session)||cacheStateVersion!=session.StateVersion)
        {
            terrainCache.Clear();cacheSession=session;cacheStateVersion=session.StateVersion;
        }
        long key=((long)fromCell<<32)|(uint)toCell;
        if(terrainCache.TryGetValue(key,out int cached))
        {
            CacheHits++;reason=(BattleLosBlockReason)cached;return reason==BattleLosBlockReason.None;
        }

        BuildLine(session.Map,fromCell,toCell,lineBuffer);
        for(int i=1;i<lineBuffer.Count-1;i++)
        {
            var cell=session.Map.GetCell(lineBuffer[i]);
            if(cell==null)continue;
            if(cell.IsForest){reason=BattleLosBlockReason.BlockedByForest;break;}
            if(cell.HasHardCover){reason=BattleLosBlockReason.BlockedByStructure;break;}
            if(cell.ElevationLevel>=3){reason=BattleLosBlockReason.BlockedByElevation;break;}
        }
        terrainCache[key]=(int)reason;
        return reason==BattleLosBlockReason.None;
    }

    private readonly List<int> lineBuffer=new List<int>(16);
    private readonly Dictionary<long,int> terrainCache=new Dictionary<long,int>();
    private BattleSession cacheSession;
    private int cacheStateVersion=-1;
    public static long CacheHits;

    internal static List<int> BuildLine(BattleMap map,int start,int end)
    {
        var result=new List<int>();BuildLine(map,start,end,result);return result;
    }

    internal static List<int> BuildLine(BattleMap map,int start,int end,List<int> result)
    {
        result.Clear(); var a=map?.GetCell(start);var b=map?.GetCell(end);
        if(a==null||b==null)return result;
        int count=BattleMap.AxialDistance(a,b);
        if(count==0){result.Add(start);return result;}
        for(int i=0;i<=count;i++)
        {
            float t=(float)i/count;
            CubeRound(Mathf.Lerp(a.LocalQ,b.LocalQ,t),Mathf.Lerp(a.LocalS,b.LocalS,t),Mathf.Lerp(a.LocalR,b.LocalR,t),out int q,out int r);
            if(map.TryGetBattleIndex(q,r,out int index)&&(result.Count==0||result[result.Count-1]!=index))result.Add(index);
        }
        return result;
    }

    private static void CubeRound(float x,float y,float z,out int q,out int r)
    {
        int rx=Mathf.RoundToInt(x),ry=Mathf.RoundToInt(y),rz=Mathf.RoundToInt(z);
        float dx=Mathf.Abs(rx-x),dy=Mathf.Abs(ry-y),dz=Mathf.Abs(rz-z);
        if(dx>dy&&dx>dz)rx=-ry-rz;else if(dy>dz)ry=-rx-rz;else rz=-rx-ry;
        q=rx;r=rz;
    }
}
