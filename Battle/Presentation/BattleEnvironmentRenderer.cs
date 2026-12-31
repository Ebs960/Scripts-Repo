using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/// <summary>Build-once, presentation-only biome props; decorative vegetation is GPU-instanced.</summary>
public sealed partial class BattleEnvironmentRenderer : MonoBehaviour
{
    private const float S = BattleBoardLayout.Scale;
    private const int ExtraVegetationSalt = 0x3A8F05C5;
    private readonly List<GameObject> spawned=new();
    private Material featureMaterial;
    private Material waterMaterial;
    private readonly List<Mesh> surfaceMeshes=new();
    private VegetationDatabase vegetationDatabase;
    private VegetationQualityProfile vegetationQuality;
    private VegetationQualityProfile fallbackQuality;
    private VegetationModelLibrary vegetationLibrary;
    private VegetationGpuRenderer vegetation;
    private System.Action<int,List<Matrix4x4>> vegetationRoots;
    // Renderers copy the block's values, so one scratch block serves every prop.
    private static MaterialPropertyBlock sharedBlock;
    private static MaterialPropertyBlock SharedBlock(){sharedBlock??=new MaterialPropertyBlock();sharedBlock.Clear();return sharedBlock;}

    public int SpawnedObjectCount=>spawned.Count;
    public int VegetationInstanceCount=>vegetation?.InstanceCount??0;
    public VegetationGpuRenderer Vegetation=>vegetation;
    public VegetationModelLibrary VegetationLibrary=>vegetationLibrary;
    public void Build(BattleSession session,BattleBoardLayout layout,BattleBiomeVisualDatabase database,Material groundMaterial=null)
    {
        Clear();featureMaterial=CreateFeatureMaterial();
        PrepareVegetation(database);
        if(layout.Ground!=null)
        {
            trackOnBoard=false;foreach(var cell in session.Map.Cells)trackOnBoard|=cell.HasFeature(BattleTerrainFeature.Road);
            BuildBattlefield(session,layout,database,groundMaterial);
            return;
        }
        foreach(var cell in session.Map.Cells)
            if(cell.IsWater||cell.HasRiver){waterMaterial=CreateWaterMaterial(database?.waterMaterial);break;}
        if(database==null||database.profiles==null||database.profiles.Count==0)Debug.LogWarning("Battle biome environment profiles are not configured. Ground surfaces will render, but optional vegetation/props may be absent.",this);
        for(int i=0;i<session.Map.CellCount;i++)
        {
            BattleCell cell=session.Map.Cells[i];BattleBiomeVisualProfile profile=database?.Get(cell.Biome);
            if(profile!=null&&!cell.IsWater)
                foreach(var placement in BattleEnvironmentLayout.Generate(cell,profile,session.RandomSeed,BattleBoardLayout.HexRadius,RiverDirection(session.Map,cell,layout),FeatureDirection(session.Map,cell,layout,c=>c.IsWater)))
                {
                    Vector3 center=layout.GetCellCenter(i);
                    center.y+=layout.GetGroundRelief(i,center+placement.LocalPosition);
                    Spawn(profile,placement,center,cell.Biome);
                }
            if(!cell.IsWater)AddExtraVegetation(session,layout,cell);
            CreateFeatures(session.Map,cell,layout.GetCellCenter(i),layout,profile);
        }
        CreateFortifications(session,layout);
    }
    private void PrepareVegetation(BattleBiomeVisualDatabase database)
    {
        VegetationDatabase source=database!=null?database.vegetationDatabase:null;
        vegetationQuality=database!=null?database.vegetationQuality:null;
        if(vegetationQuality==null)vegetationQuality=fallbackQuality??=ScriptableObject.CreateInstance<VegetationQualityProfile>();
        if(vegetationLibrary==null||source!=vegetationDatabase)
        {
            vegetation?.Dispose();vegetationLibrary?.Dispose();campaignPlants?.Dispose();campaignPlants=null;
            vegetationDatabase=source;
            vegetationLibrary=new VegetationModelLibrary(vegetationDatabase);
            vegetation=new VegetationGpuRenderer(vegetationLibrary);
        }
        vegetationRoots??=(chunk,roots)=>roots.Add(transform.localToWorldMatrix);
        vegetation.Reset(1);
    }
    private static VegetationCategory? VegetationCategoryFor(BattleDecorationKind kind)=>kind switch
    {
        BattleDecorationKind.Tree=>VegetationCategory.Tree,
        BattleDecorationKind.Grass=>VegetationCategory.Grass,
        BattleDecorationKind.Bush=>VegetationCategory.Bush,
        BattleDecorationKind.Rock=>VegetationCategory.Rock,
        _=>null,
    };
    /// <summary>Adds a GPU vegetation instance whose base sits at a board-local ground point.</summary>
    private bool TryAddVegetation(VegetationModel model,Vector3 basePosition,float yawDegrees,float height,float width,float random,Color tint)
    {
        if(model==null||vegetation==null||!vegetation.IsValid)return false;
        float scale=model.ScaleForHeight(height);
        if(width>0f&&model.nativeFootprint>1e-4f)scale=Mathf.Min(scale,width/model.nativeFootprint);
        vegetation.Add(0,model,new VegetationInstance
        {
            position=basePosition+Vector3.up*(model.groundOffset*BattleBoardLayout.HexRadius),
            scale=scale,yaw=yawDegrees*Mathf.Deg2Rad,random=random,tile=0,tint=VegetationInstance.PackTint(tint),
        });
        return true;
    }
    /// <summary>Reeds along rivers and shores, ferns and undergrowth in forests; deterministic per battle cell.</summary>
    private void AddExtraVegetation(BattleSession session,BattleBoardLayout layout,BattleCell cell)
    {
        if(vegetationLibrary==null||vegetation==null||!vegetation.IsValid)return;
        int index=cell.BattleIndex;int seed=unchecked(session.RandomSeed*486187739^ExtraVegetationSalt);
        float radius=BattleBoardLayout.HexRadius;Vector3 center=layout.GetCellCenter(index);
        VegetationBiomeRule rule=vegetationDatabase!=null?vegetationDatabase.GetRule(cell.Biome):null;
        Color tint=rule!=null?rule.tint:Color.white;
        Vector2 shore=FeatureDirection(session.Map,cell,layout,c=>c.IsWater);
        Vector2 river=cell.HasRiver?RiverDirection(session.Map,cell,layout):Vector2.zero;
        float reeds=(rule!=null?rule.reeds:0f)+(cell.HasRiver||shore!=Vector2.zero?(vegetationDatabase!=null?vegetationDatabase.waterEdgeReeds:5f):0f);
        reeds=Mathf.Min(3f,reeds*.4f);
        float undergrowth=cell.IsForest?1.2f:0f;
        float ferns=cell.IsForest?1.2f:0f;
        int stream=0;
        void Scatter(VegetationCategory category,float expected,System.Func<float,float,float,Vector2> offset)
        {
            stream++;if(expected<=0f)return;
            VegetationCategoryQuality quality=vegetationQuality!=null?vegetationQuality.ActivePreset?.Get(category):null;
            expected*=(vegetationDatabase!=null?vegetationDatabase.GetCategoryDensity(category):1f)*(quality!=null?quality.densityMultiplier:1f);
            int count=Mathf.FloorToInt(expected);if(ForestDistribution.UnitValue(seed+stream,index,-1)<expected-count)count++;
            for(int i=0;i<count;i++)
            {
                float a=ForestDistribution.UnitValue(seed+stream,index,i*5),b=ForestDistribution.UnitValue(seed+stream,index,i*5+1),c=ForestDistribution.UnitValue(seed+stream,index,i*5+2);
                VegetationModel model=vegetationLibrary.Pick(category,cell.Biome,ForestDistribution.UnitValue(seed+stream,index,i*5+3));if(model==null)return;
                Vector2 o=offset(a,b,c);Vector3 point=center+new Vector3(o.x,BattleCellView.GroundSurfaceOffset,o.y);point.y+=layout.GetGroundRelief(index,point);
                float size=ForestDistribution.UnitValue(seed+stream,index,i*5+4);
                // Tactical boards are viewed close, so their vegetation uses board-unit targets like authored props.
                float height=ExtraHeight(category)*S*Mathf.Lerp(.8f,1.2f,size);
                TryAddVegetation(model,point,c*360f,height,0f,size,tint*Mathf.Lerp(.9f,1.08f,b));
            }
        }
        Vector2 Disc(float a,float b,float spread){float r=Mathf.Sqrt(a)*spread*radius,t=b*Mathf.PI*2f;return new Vector2(Mathf.Cos(t)*r,Mathf.Sin(t)*r);}
        Vector2 Rim(float a,float b){float r=Mathf.Lerp(.62f,.95f,a)*radius,t=b*Mathf.PI*2f;return new Vector2(Mathf.Cos(t)*r,Mathf.Sin(t)*r);}
        Scatter(VegetationCategory.Reed,reeds,(a,b,c)=>
        {
            if(river!=Vector2.zero){Vector2 side=new Vector2(-river.y,river.x)*(c<.5f?-1f:1f);return river*((a-.5f)*1.2f*radius)+side*Mathf.Lerp(.32f,.55f,b)*radius;}
            if(shore!=Vector2.zero){Vector2 side=new Vector2(-shore.y,shore.x);return shore*Mathf.Lerp(.5f,.8f,b)*radius+side*((a-.5f)*.9f*radius);}
            return Disc(a,b,.75f);
        });
        Scatter(VegetationCategory.Undergrowth,undergrowth,(a,b,c)=>Rim(a,b));
        Scatter(VegetationCategory.Fern,ferns,(a,b,c)=>Rim(a,b));
    }
    private void CreateFortifications(BattleSession session,BattleBoardLayout layout)
    {
        var profile=session.FortificationProfile; if(profile==null)return;
        foreach(var structure in session.Fortifications)
        {
            var visual=profile.visualProfile; GameObject prefab=structure.Kind switch
            {
                BattleFortificationKind.Gate=>structure.IsBreached?visual?.breachedGatePrefab:visual?.gatePrefab,
                BattleFortificationKind.Wall=>structure.IsBreached?visual?.breachedWallPrefab:visual?.wallPrefab,
                _=>visual?.strongpointPrefab
            };
            Vector3 center=layout.GetCellCenter(structure.CellIndex);
            center.y+=layout.GetGroundRelief(structure.CellIndex,center);
            if(prefab!=null){var instance=Instantiate(prefab,transform);instance.name=$"{structure.Kind} {structure.StructureId}";instance.transform.position=transform.TransformPoint(center);instance.transform.localScale*=S;foreach(var c in instance.GetComponentsInChildren<Collider>(true))c.enabled=false;spawned.Add(instance);continue;}
            Color color=visual!=null?visual.fallbackColor:profile.material switch
            { BattleFortificationMaterial.Wood=>new Color(.38f,.2f,.08f),BattleFortificationMaterial.Stone=>new Color(.42f,.43f,.46f),BattleFortificationMaterial.Earthwork=>new Color(.3f,.24f,.13f),_=>Color.gray };
            Vector3 scale=(profile.material==BattleFortificationMaterial.Wood?new Vector3(1.15f,.65f,.16f):new Vector3(1.2f,.45f,.3f))*S;
            if(structure.IsBreached)scale=new Vector3(scale.x*.55f,scale.y*.35f,scale.z*1.4f);
            CreateStrip(structure.IsBreached?$"Breached {structure.Kind}":structure.Kind.ToString(),center+Vector3.up*scale.y*.5f,scale,0f,color);
        }
    }
    private static float ExtraHeight(VegetationCategory category)=>category switch
    {
        VegetationCategory.Reed=>.26f,
        VegetationCategory.Fern=>.13f,
        _=>.16f,
    };
    private void Spawn(BattleBiomeVisualProfile profile,BattleDecorationPlacement placement,Vector3 center,Biome biome)
    {
        GameObject prefab=GetPrefab(profile,placement);
        if(VegetationCategoryFor(placement.Kind) is VegetationCategory category&&vegetation!=null&&vegetation.IsValid)
        {
            VegetationModel model=prefab!=null?vegetationLibrary.GetOrCreatePrefabModel(prefab,category):null;
            if(model==null&&(prefab==null||profile.allowProceduralFallback))
                model=vegetationLibrary.Pick(category,biome,Mathf.Repeat(placement.Yaw/360f*7.31f,1f));
            var target=SizeTarget(placement.Kind);
            Color tint=placement.Kind==BattleDecorationKind.Grass?profile.grassColor:placement.Kind==BattleDecorationKind.Rock?Color.white:Color.Lerp(Color.white,profile.foliageColor,.15f);
            if(prefab!=null)tint=Color.white;
            if(TryAddVegetation(model,center+placement.LocalPosition,placement.Yaw,target.height*placement.Scale,target.width*placement.Scale,Mathf.Repeat(placement.Yaw*.0137f,1f),tint))return;
        }
        if(prefab==null){if(profile.allowProceduralFallback)SpawnFallback(profile,placement,center);return;}
        float scale=placement.Scale*NormalizedScale(prefab,placement.Kind);
        Bounds bounds=GetNativeBounds(prefab);
        Vector3 position=center+placement.LocalPosition-Vector3.up*bounds.min.y*scale;
        Quaternion rotation=Quaternion.Euler(0f,placement.Yaw,0f)*prefab.transform.localRotation;
        Vector3 localScale=prefab.transform.localScale*scale;
        var instance=Instantiate(prefab,transform);instance.name=$"Battle {placement.Kind} ({prefab.name})";
        instance.transform.localPosition=position;instance.transform.localRotation=rotation;instance.transform.localScale=localScale;
        foreach(var collider in instance.GetComponentsInChildren<Collider>(true))collider.enabled=false;spawned.Add(instance);
    }
    // Board-unit (pre-Scale) height and footprint targets so art authored at any size reads consistently.
    private static (float height,float width) SizeTarget(BattleDecorationKind kind)=>kind switch
    {
        // Trees stay low and narrow enough not to hide the unit in their own or the next cell.
        BattleDecorationKind.Tree=>(1.55f,1.05f),
        BattleDecorationKind.Grass=>(.16f,.45f),
        BattleDecorationKind.Bush=>(.32f,.55f),
        BattleDecorationKind.Rock=>(.26f,.6f),
        BattleDecorationKind.SoftCover=>(.45f,1f),
        BattleDecorationKind.HardCover=>(.5f,1f),
        _=>(.35f,.8f),
    };
    private static readonly Dictionary<GameObject,Bounds> nativeBounds=new();
    private static float NormalizedScale(GameObject prefab,BattleDecorationKind kind)
    {
        // Ports are authored to the board; everything else is generic art normalized by kind.
        if(kind==BattleDecorationKind.Port)return 1f;
        Vector3 size=GetNativeBounds(prefab).size;
        if(size.y<=1e-4f)return 1f;
        var target=SizeTarget(kind);float footprint=Mathf.Max(size.x,size.z);
        float factor=target.height/size.y;if(footprint>1e-4f)factor=Mathf.Min(factor,target.width/footprint);
        return factor;
    }
    private static Bounds GetNativeBounds(GameObject prefab)
    {
        if(!nativeBounds.TryGetValue(prefab,out var bounds)){bounds=MeasureNativeBounds(prefab);nativeBounds[prefab]=bounds;}
        return bounds;
    }
    private static Bounds MeasureNativeBounds(GameObject prefab)
    {
        Matrix4x4 toRoot=Matrix4x4.TRS(Vector3.zero,prefab.transform.localRotation,prefab.transform.localScale)*prefab.transform.worldToLocalMatrix;bool any=false;Bounds total=default;
        void Add(Mesh mesh,Transform owner)
        {
            if(mesh==null)return;Bounds b=mesh.bounds;Matrix4x4 m=toRoot*owner.localToWorldMatrix;
            for(int i=0;i<8;i++){Vector3 corner=m.MultiplyPoint3x4(b.center+Vector3.Scale(b.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1)));if(!any){total=new Bounds(corner,Vector3.zero);any=true;}else total.Encapsulate(corner);}
        }
        foreach(var filter in prefab.GetComponentsInChildren<MeshFilter>(true))Add(filter.sharedMesh,filter.transform);
        foreach(var skinned in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))Add(skinned.sharedMesh,skinned.transform);
        return any?total:new Bounds(Vector3.zero,Vector3.zero);
    }
    private void SpawnFallback(BattleBiomeVisualProfile profile,BattleDecorationPlacement placement,Vector3 center)
    {
        // Deliberately simple silhouettes keep the fallback readable and cheap; authored prefabs always win.
        PrimitiveType primitive=placement.Kind==BattleDecorationKind.Rock||placement.Kind==BattleDecorationKind.HardCover?PrimitiveType.Sphere:PrimitiveType.Cube;
        Vector3 scale;Color color;
        switch(placement.Kind)
        {
            case BattleDecorationKind.Tree: scale=new Vector3(.13f,.72f,.13f);color=profile.foliageColor;break;
            case BattleDecorationKind.Grass: scale=new Vector3(.05f,.12f,.05f);color=profile.grassColor;break;
            case BattleDecorationKind.Bush: case BattleDecorationKind.SoftCover: scale=new Vector3(.32f,.2f,.3f);color=profile.foliageColor;break;
            case BattleDecorationKind.Rock: case BattleDecorationKind.HardCover: scale=new Vector3(.28f,.2f,.24f);color=profile.rockColor;break;
            default: scale=new Vector3(.2f,.24f,.18f);color=profile.clutterColor;break;
        }
        scale*=placement.Scale;var go=GameObject.CreatePrimitive(primitive);go.name=$"Procedural {placement.Kind}";go.transform.SetParent(transform,false);
        go.transform.localPosition=center+placement.LocalPosition+Vector3.up*scale.y*.5f;go.transform.localRotation=Quaternion.Euler(0f,placement.Yaw,0f);go.transform.localScale=scale;
        var collider=go.GetComponent<Collider>();if(collider!=null)Destroy(collider);var renderer=go.GetComponent<Renderer>();renderer.sharedMaterial=featureMaterial;
        var block=SharedBlock();block.SetColor("_BaseColor",color);block.SetColor("_Color",color);renderer.SetPropertyBlock(block);spawned.Add(go);
    }
    private Light vegetationSun;
    private void LateUpdate()
    {
        if(vegetation==null||vegetation.InstanceCount==0)return;
        Camera camera=Camera.main;if(camera==null)return;
        if(vegetationSun==null||!vegetationSun.isActiveAndEnabled)vegetationSun=FindSun();
        vegetation.Render(new VegetationRenderContext
        {
            camera=camera,preset=vegetationQuality.ActivePreset,distanceUnit=BattleBoardLayout.HexRadius,distanceScale=vegetationQuality.battleDistanceScale,
            getRoots=vegetationRoots,seasonTint=land!=null&&vegetationDatabase!=null&&ClimateManager.Instance!=null?vegetationDatabase.GetSeasonTint(ClimateManager.Instance.currentSeason):Color.white,lighting=BattlefieldLight(),database=vegetationDatabase,layer=gameObject.layer,
        });
    }
    private VegetationLighting BattlefieldLight()
    {
        var lighting=VegetationLighting.FromSun(vegetationSun);
        if(land!=null){lighting.shadowStrength=.85f;lighting.contactStrength=.17f;}
        return lighting;
    }
    private static Light FindSun()
    {
        if(RenderSettings.sun!=null&&RenderSettings.sun.isActiveAndEnabled)return RenderSettings.sun;
        Light best=null;
        foreach(var light in Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude))
            if(light.type==LightType.Directional&&(best==null||light.intensity>best.intensity))best=light;
        return best;
    }
    private void CreateFeatures(BattleMap map,BattleCell cell,Vector3 center,BattleBoardLayout layout,BattleBiomeVisualProfile profile)
    {
        Vector3 Grounded(Vector3 point) { point.y+=layout.GetGroundRelief(cell.BattleIndex,point);return point; }
        if(cell.HasRiver)CreateRiver(map,cell,center,layout);
        if(cell.HasBeach)CreateConnectedFeature("Shoreline",map,cell,center,layout,c=>c.IsWater,.3f*S,new Color(.72f,.62f,.38f));
        if(cell.IsWater)CreateWaterSurface(map,cell,center,layout);
        if(cell.HasPort&&!HasPrefab(profile?.portPrefabs))CreateStrip("Port Pier",Grounded(center+new Vector3(.65f,.12f,0f)*S),new Vector3(.9f,.12f,.22f)*S,90f,new Color(.3f,.2f,.12f));
        if(cell.HasHardCover&&!HasPrefab(profile?.hardCoverPrefabs))CreateStrip("Hard Cover",Grounded(center+new Vector3(-.75f,.16f,.2f)*S),new Vector3(.5f,.3f,.16f)*S,20f,new Color(.28f,.28f,.25f));
        else if(cell.HasSoftCover&&!HasPrefab(profile?.softCoverPrefabs))CreateStrip("Soft Cover",Grounded(center+new Vector3(-.75f,.1f,.2f)*S),new Vector3(.55f,.18f,.18f)*S,20f,new Color(.18f,.32f,.12f));
    }
    private GameObject CreateStrip(string name,Vector3 position,Vector3 scale,float yaw,Color color){var go=GameObject.CreatePrimitive(PrimitiveType.Cube);go.name=name;go.transform.SetParent(transform,false);go.transform.localPosition=position;go.transform.localRotation=Quaternion.Euler(0f,yaw,0f);go.transform.localScale=scale;var c=go.GetComponent<Collider>();if(c!=null)Destroy(c);var r=go.GetComponent<Renderer>();r.sharedMaterial=featureMaterial;var block=SharedBlock();block.SetColor("_BaseColor",color);block.SetColor("_Color",color);r.SetPropertyBlock(block);spawned.Add(go);return go;}
    private void CreateWaterSurface(BattleMap map,BattleCell cell,Vector3 center,BattleBoardLayout layout)
    {
        bool deep=cell.WaterDepthLevel>1;
        Mesh mesh=Instantiate(BattleCellView.GetSurfaceMesh());mesh.name=deep?"Deep Tactical Water":"Shallow Tactical Water";
        Color tint=new(.1f,.36f,.43f,2f/3f);
        var vertices=mesh.vertices;var colors=new Color[mesh.vertexCount];var depth=new List<Vector4>(mesh.vertexCount);
        for(int i=0;i<colors.Length;i++)
        {
            float amount=deep?.85f:.2f;int contributors=1;
            if(i<6)
                foreach(int neighbor in cell.NeighborIndices??System.Array.Empty<int>())
                {
                    var other=map.GetCell(neighbor);if(other==null||!other.IsWater)continue;
                    Vector3 delta=center+vertices[i]-layout.GetCellCenter(neighbor);delta.y=0f;
                    if(delta.sqrMagnitude>BattleBoardLayout.HexRadius*BattleBoardLayout.HexRadius*1.01f)continue;
                    amount+=other.WaterDepthLevel>1?.85f:.2f;contributors++;
                }
            colors[i]=tint;depth.Add(new Vector4(0f,0f,0f,amount/contributors));
        }
        mesh.colors=colors;mesh.SetUVs(1,depth);mesh.SetUVs(2,new Vector2[mesh.vertexCount]);surfaceMeshes.Add(mesh);
        CreateSurface(mesh.name,mesh,center+Vector3.up*(BattleCellView.GroundSurfaceOffset+.025f*S),waterMaterial,tint);
    }
    private void CreateRiver(BattleMap map,BattleCell cell,Vector3 center,BattleBoardLayout layout)
    {
        int connections=0;
        foreach(int neighbor in cell.NeighborIndices??System.Array.Empty<int>())
        {
            var other=map.GetCell(neighbor);if(other==null||!other.HasRiver)continue;
            Vector3 end=(center+layout.GetCellCenter(neighbor))*.5f;
            CreateRiverBranch(center,end,BattleEnvironmentLayout.Hash(cell.BattleIndex,neighbor,17,0));
            connections++;
        }
        if(connections>0)return;
        Vector3 direction=Vector3.forward*BattleBoardLayout.HexRadius;
        CreateRiverBranch(center-direction,center+direction,cell.BattleIndex);
    }
    private void CreateRiverBranch(Vector3 start,Vector3 end,int seed)
    {
        float bend=((seed&1023)/1023f-.5f)*.22f*S;
        var bank=BuildRibbon(start,end,.42f*S,bend,false);
        CreateSurface("River Bank",bank,Vector3.up*(BattleCellView.GroundSurfaceOffset+.008f*S),featureMaterial,new Color(.28f,.25f,.16f));
        var river=BuildRibbon(start,end,.28f*S,bend,true);
        CreateSurface("River",river,Vector3.up*(BattleCellView.GroundSurfaceOffset+.025f*S),waterMaterial,new Color(.08f,.32f,.43f));
    }
    private Mesh BuildRibbon(Vector3 start,Vector3 end,float width,float bend,bool flowing)
    {
        const int segments=8;
        var vertices=new Vector3[(segments+1)*3];var colors=new Color[vertices.Length];
        var depth=new List<Vector4>(vertices.Length);var triangles=new int[segments*12];
        Vector3 direction=end-start;direction.y=0f;direction.Normalize();
        Vector3 flowDirection=direction.z<0f||(Mathf.Abs(direction.z)<.001f&&direction.x<0f)?-direction:direction;
        Vector3 cross=new(direction.z,0f,-direction.x);
        for(int i=0;i<=segments;i++)
        {
            float t=i/(float)segments,sine=Mathf.Sin(t*Mathf.PI);
            Vector3 center=Vector3.Lerp(start,end,t)+cross*(sine*sine*bend);
            for(int j=0;j<3;j++)
            {
                int index=i*3+j;vertices[index]=center+cross*((j-1)*width*.5f);
                colors[index]=flowing?new Color(flowDirection.x*.5f+.5f,flowDirection.z*.5f+.5f,0f,1f):Color.white;
                depth.Add(new Vector4(0f,0f,0f,j==1?.8f:0f));
            }
            if(i==segments)continue;
            for(int j=0;j<2;j++)
            {
                int v=i*3+j,k=i*12+j*6;
                triangles[k]=v;triangles[k+1]=v+3;triangles[k+2]=v+1;
                triangles[k+3]=v+1;triangles[k+4]=v+3;triangles[k+5]=v+4;
            }
        }
        var mesh=new Mesh{name="Tactical Surface Ribbon",vertices=vertices,triangles=triangles,colors=colors};
        mesh.SetUVs(1,depth);mesh.SetUVs(2,new Vector2[vertices.Length]);mesh.RecalculateNormals();mesh.RecalculateBounds();surfaceMeshes.Add(mesh);return mesh;
    }
    private void CreateSurface(string name,Mesh mesh,Vector3 position,Material material,Color color)
    {
        var go=new GameObject(name,typeof(MeshFilter),typeof(MeshRenderer));go.transform.SetParent(transform,false);
        go.transform.localPosition=position;go.GetComponent<MeshFilter>().sharedMesh=mesh;
        var renderer=go.GetComponent<MeshRenderer>();renderer.sharedMaterial=material;
        renderer.shadowCastingMode=ShadowCastingMode.Off;
        var block=SharedBlock();block.SetColor("_BaseColor",color);renderer.SetPropertyBlock(block);spawned.Add(go);
    }
    private void CreateConnectedFeature(string name,BattleMap map,BattleCell cell,Vector3 center,BattleBoardLayout layout,System.Func<BattleCell,bool> predicate,float width,Color color)
    {
        int made=0;
        foreach(int n in cell.NeighborIndices??System.Array.Empty<int>())
        {
            var other=map.GetCell(n);if(other==null||!predicate(other))continue;
            Vector3 edge=layout.GetCellCenter(n)-center;edge.y=0f;edge*=.5f;
            Vector3 along=Vector3.Cross(Vector3.up,edge.normalized)*BattleBoardLayout.HexRadius*.5f;
            Vector3 midpoint=center+edge*.92f;
            CreateSurface(name,BuildRibbon(midpoint-along,midpoint+along,width,0f,false),Vector3.up*(BattleCellView.GroundSurfaceOffset+.012f*S),featureMaterial,color);made++;
        }
        if(made==0)
        {
            Vector3 along=Quaternion.Euler(0f,ConnectionYaw(map,cell,layout,predicate),0f)*Vector3.forward*BattleBoardLayout.HexRadius*.4f;
            CreateSurface(name,BuildRibbon(center-along,center+along,width,0f,false),Vector3.up*(BattleCellView.GroundSurfaceOffset+.012f*S),featureMaterial,color);
        }
    }
    private static float ConnectionYaw(BattleMap map,BattleCell cell,BattleBoardLayout layout,System.Func<BattleCell,bool> predicate){foreach(int n in cell.NeighborIndices??System.Array.Empty<int>()){var other=map.GetCell(n);if(other!=null&&predicate(other)){Vector3 d=layout.GetCellCenter(n)-layout.GetCellCenter(cell.BattleIndex);return Mathf.Atan2(d.x,d.z)*Mathf.Rad2Deg;}}return 0f;}
    public static Vector2 FeatureDirection(BattleMap map,BattleCell cell,BattleBoardLayout layout,System.Func<BattleCell,bool> predicate){Vector2 sum=Vector2.zero;int count=0;foreach(int n in cell.NeighborIndices??System.Array.Empty<int>()){var other=map.GetCell(n);if(other==null||!predicate(other))continue;Vector3 d=layout.GetCellCenter(n)-layout.GetCellCenter(cell.BattleIndex);sum+=new Vector2(d.x,d.z).normalized;count++;}return count>0?sum.normalized:Vector2.zero;}
    public static Vector2 RiverDirection(BattleMap map,BattleCell cell,BattleBoardLayout layout){var connected=new List<Vector2>();foreach(int n in cell.NeighborIndices??System.Array.Empty<int>()){var other=map.GetCell(n);if(other==null||!other.HasRiver)continue;Vector3 d=layout.GetCellCenter(n)-layout.GetCellCenter(cell.BattleIndex);connected.Add(new Vector2(d.x,d.z));}if(connected.Count>=2)return(connected[1]-connected[0]).normalized;if(connected.Count==1)return connected[0].normalized;return Vector2.zero;}
    private static GameObject GetPrefab(BattleBiomeVisualProfile p,BattleDecorationPlacement x){GameObject[] a=x.Kind switch{BattleDecorationKind.Tree=>p.treePrefabs,BattleDecorationKind.Grass=>p.grassPrefabs,BattleDecorationKind.Bush=>p.bushPrefabs,BattleDecorationKind.Rock=>p.rockPrefabs,BattleDecorationKind.Prop=>p.environmentalPropPrefabs,BattleDecorationKind.SoftCover=>p.softCoverPrefabs,BattleDecorationKind.HardCover=>p.hardCoverPrefabs,BattleDecorationKind.Port=>p.portPrefabs,_=>null};return a!=null&&x.PrefabIndex>=0&&x.PrefabIndex<a.Length?a[x.PrefabIndex]:null;}
    private static bool HasPrefab(GameObject[] prefabs){if(prefabs!=null)foreach(var prefab in prefabs)if(prefab!=null)return true;return false;}
    private static Material CreateFeatureMaterial()
    {
        var shader=Shader.Find("HDRP/Lit");
        if(shader==null||!shader.isSupported)throw new System.InvalidOperationException("HDRP/Lit is required for tactical environment rendering.");
        var material=new Material(shader){name="Shared Tactical Feature Material"};
        material.SetFloat("_Smoothness",.18f);HDMaterial.ValidateMaterial(material);return material;
    }
    private Material CreateWaterMaterial(Material source)
    {
        var shader=Shader.Find("Custom/SG_WaterTile");
        if(shader==null||!shader.isSupported)
        {
            Debug.LogWarning("Campaign water shader is unavailable; tactical water will use static lit surfaces.",this);
            return new Material(featureMaterial){name="Fallback Tactical Water"};
        }
        if(source!=null&&source.shader!=shader)
            Debug.LogWarning("Tactical water material must use Custom/SG_WaterTile; using that shader's defaults.",this);
        var material=source!=null&&source.shader==shader?new Material(source):new Material(shader);
        material.name="Tactical Water";
        Vector3 origin=transform.position;
        material.SetVector("_LocalWaterOrigin",new Vector4(origin.x,origin.y,origin.z,1f));
        material.SetFloat("_WaveAmplitude",.008f*S);
        material.SetFloat("_ShallowAlpha",.88f);
        material.SetFloat("_FlowSpeed",.8f);
        return material;
    }
    public void Clear(){ClearBattlefield();foreach(var go in spawned)DestroyTrackedObject(go);spawned.Clear();vegetation?.Reset(1);foreach(var mesh in surfaceMeshes)DestroyTrackedObject(mesh);surfaceMeshes.Clear();DestroyTrackedObject(waterMaterial);waterMaterial=null;DestroyTrackedObject(featureMaterial);featureMaterial=null;}
    private static void DestroyTrackedObject(Object value){if(value==null)return;if(Application.isPlaying)Destroy(value);else DestroyImmediate(value);}
    private void OnDestroy(){Clear();vegetation?.Dispose();vegetation=null;vegetationLibrary?.Dispose();vegetationLibrary=null;campaignPlants?.Dispose();campaignPlants=null;DestroyTrackedObject(fallbackQuality);fallbackQuality=null;}
}
