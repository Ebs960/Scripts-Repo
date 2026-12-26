using System.Collections.Generic;
using UnityEngine;

public enum BattleDecorationKind { Tree=1,Grass=2,Bush=3,Rock=4,Prop=5,SoftCover=6,HardCover=7,Port=8 }
public readonly struct BattleDecorationPlacement
{
    public readonly BattleDecorationKind Kind;public readonly int PrefabIndex;public readonly Vector3 LocalPosition;public readonly float Yaw;public readonly float Scale;
    public BattleDecorationPlacement(BattleDecorationKind kind,int prefabIndex,Vector3 position,float yaw,float scale){Kind=kind;PrefabIndex=prefabIndex;LocalPosition=position;Yaw=yaw;Scale=scale;}
}

/// <summary>Pure deterministic decoration planning; never reads or changes simulation state.</summary>
public static class BattleEnvironmentLayout
{
    public static int Hash(int a,int b,int c,int d){unchecked{uint h=2166136261;h=(h^(uint)a)*16777619;h=(h^(uint)b)*16777619;h=(h^(uint)c)*16777619;h=(h^(uint)d)*16777619;return (int)h;}}
    public static List<BattleDecorationPlacement> Generate(BattleCell cell,BattleBiomeVisualProfile profile,int battleSeed,float radius,Vector2 riverDirection=default,Vector2 coastNormal=default)
    {
        var result=new List<BattleDecorationPlacement>();if(cell==null||profile==null||cell.IsWater)return result;
        bool reserved=cell.HasPort||cell.HasHardCover;
        float vegetation=Mathf.Max(0f,profile.vegetationByElevation?.Evaluate(cell.ElevationLevel)??1f);if(cell.ElevationLevel>=2)vegetation*=profile.mountainVegetationMultiplier;
        float rocks=Mathf.Max(0f,profile.rockByElevation?.Evaluate(cell.ElevationLevel)??1f);if(cell.ElevationLevel>=2)rocks*=profile.mountainRockMultiplier;
        Add(result,cell,profile,battleSeed,radius,BattleDecorationKind.Tree,profile.treePrefabs,reserved?0:Count(profile.treeDensity*vegetation*(cell.IsForest?profile.forestTreeMultiplier:1f),profile.maximumTrees,Hash(battleSeed,cell.BattleIndex,(int)BattleDecorationKind.Tree,7919)),profile.treeScaleRange,true,riverDirection,coastNormal);
        Add(result,cell,profile,battleSeed,radius,BattleDecorationKind.Grass,profile.grassPrefabs,Count(profile.grassDensity*vegetation,profile.maximumGrassClumps,Hash(battleSeed,cell.BattleIndex,(int)BattleDecorationKind.Grass,7919)),profile.grassScaleRange,false,riverDirection,coastNormal);
        Add(result,cell,profile,battleSeed,radius,BattleDecorationKind.Bush,profile.bushPrefabs,reserved?0:Count(profile.bushDensity*vegetation*(cell.IsForest?profile.forestBushMultiplier:1f),profile.maximumBushes,Hash(battleSeed,cell.BattleIndex,(int)BattleDecorationKind.Bush,7919)),profile.bushScaleRange,true,riverDirection,coastNormal);
        Add(result,cell,profile,battleSeed,radius,BattleDecorationKind.Rock,profile.rockPrefabs,reserved?0:Count(profile.rockDensity*rocks,profile.maximumRocks,Hash(battleSeed,cell.BattleIndex,(int)BattleDecorationKind.Rock,7919)),profile.rockScaleRange,true,riverDirection,coastNormal);
        Add(result,cell,profile,battleSeed,radius,BattleDecorationKind.Prop,profile.environmentalPropPrefabs,reserved?0:Count(profile.propDensity,profile.maximumProps,Hash(battleSeed,cell.BattleIndex,(int)BattleDecorationKind.Prop,7919)),profile.propScaleRange,true,riverDirection,coastNormal);
        if(cell.HasSoftCover)Add(result,cell,profile,battleSeed,radius,BattleDecorationKind.SoftCover,profile.softCoverPrefabs,1,profile.bushScaleRange,true,riverDirection,coastNormal);
        if(cell.HasHardCover)Add(result,cell,profile,battleSeed,radius,BattleDecorationKind.HardCover,profile.hardCoverPrefabs,1,profile.rockScaleRange,true,riverDirection,coastNormal);
        if(cell.HasPort)Add(result,cell,profile,battleSeed,radius,BattleDecorationKind.Port,profile.portPrefabs,1,profile.propScaleRange,true,riverDirection,coastNormal);
        return result;
    }
    // Density times maximum is the average per cell. Rounding the fraction by chance leaves most open
    // cells bare instead of putting the same few props on every one of them.
    private static int Count(float density,int maximum,int seed)
    {
        float expected=Mathf.Clamp(Mathf.Max(0f,density)*maximum,0f,maximum);int whole=Mathf.FloorToInt(expected);
        return new LocalRng(seed).Value()<expected-whole?whole+1:whole;
    }
    private static void Add(List<BattleDecorationPlacement> output,BattleCell cell,BattleBiomeVisualProfile profile,int seed,float radius,BattleDecorationKind kind,GameObject[] prefabs,int count,Vector2 scaleRange,bool clearCenter,Vector2 riverDirection,Vector2 coastNormal)
    {
        int valid=ValidPrefabCount(prefabs);if(valid==0&&!profile.allowProceduralFallback)return;float outer=radius*(1f-profile.edgePadding);
        for(int i=0;i<count;i++)for(int attempt=0;attempt<12;attempt++)
        {
            var rng=new LocalRng(Hash(seed,cell.BattleIndex+cell.LocalQ*31+cell.LocalR*101,(int)kind,i*17+attempt));float angle=rng.Value()*Mathf.PI*2f;float minimum=clearCenter?profile.unitClearRadius*BattleBoardLayout.Scale:0f;
            if(minimum>=outer)return;
            float distance=Mathf.Sqrt(Mathf.Lerp(minimum*minimum,outer*outer,rng.Value()));Vector3 p=new(Mathf.Cos(angle)*distance,BattleCellView.GroundSurfaceOffset,Mathf.Sin(angle)*distance);
            Vector2 point=new(p.x,p.z);Vector2 river=riverDirection.sqrMagnitude>.001f?riverDirection.normalized:Vector2.up;if(cell.HasRiver&&Mathf.Abs(Vector2.Dot(point,new Vector2(-river.y,river.x)))<profile.riverClearHalfWidth*BattleBoardLayout.Scale)continue;
            if(cell.HasBeach&&coastNormal.sqrMagnitude>.001f&&Vector2.Dot(point,coastNormal.normalized)>0f&&kind!=BattleDecorationKind.Grass)continue;
            if(kind==BattleDecorationKind.Grass||kind==BattleDecorationKind.Bush)
            {
                // Axial-to-world coordinates make patches continue across cell boundaries.
                Vector2 world=point+new Vector2(radius*Mathf.Sqrt(3f)*(cell.LocalQ+cell.LocalR*.5f),radius*1.5f*cell.LocalR);
                float patch=Mathf.PerlinNoise(world.x/(radius*1.4f)+(seed&1023),world.y/(radius*1.4f)+((seed>>10)&1023));
                if(rng.Value()>Mathf.Lerp(.12f,1f,Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.3f,.7f,patch))))continue;
            }
            float spacing=kind switch
            {
                BattleDecorationKind.Tree=>.7f,BattleDecorationKind.Bush=>.3f,
                BattleDecorationKind.Rock=>.3f,BattleDecorationKind.Grass=>.09f,_=>0f
            };
            bool crowded=false;
            foreach(var existing in output)
            {
                // Solid props of different kinds must not pile up into one clump either.
                float gap=existing.Kind==kind?spacing:kind==BattleDecorationKind.Grass||existing.Kind==BattleDecorationKind.Grass?0f:.35f;
                if((existing.LocalPosition-p).sqrMagnitude<gap*gap*BattleBoardLayout.Scale*BattleBoardLayout.Scale){crowded=true;break;}
            }
            if(crowded)continue;
            int selected=valid>0?SelectValidPrefab(prefabs,rng.Range(valid)):-1;float scale=Mathf.Lerp(scaleRange.x,scaleRange.y,rng.Value())*BattleBoardLayout.Scale;output.Add(new BattleDecorationPlacement(kind,selected,p,rng.Value()*360f,scale));break;
        }
    }
    private static int ValidPrefabCount(GameObject[] prefabs){int count=0;if(prefabs!=null)foreach(var p in prefabs)if(p!=null)count++;return count;}
    private static int SelectValidPrefab(GameObject[] prefabs,int ordinal){for(int i=0;i<prefabs.Length;i++)if(prefabs[i]!=null&&ordinal--==0)return i;return -1;}
    private struct LocalRng{private uint state;public LocalRng(int seed){state=(uint)seed;if(state==0)state=0x9E3779B9;}public float Value(){state^=state<<13;state^=state>>17;state^=state<<5;return (state&0x00FFFFFF)/16777216f;}public int Range(int max)=>Mathf.Min(max-1,Mathf.FloorToInt(Value()*max));}
}
