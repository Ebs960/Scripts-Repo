using System;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>Raycastable world-space rendering of one authoritative BattleCell.</summary>
public sealed class BattleCellView : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
{
    private static Mesh sharedHex;
    private static Mesh sharedSurface;
    public const float GroundSurfaceOffset = .06f * BattleBoardLayout.Scale;
    private Renderer ground;
    private Renderer overlay;
    private Mesh groundMesh, overlayMesh;
    private MaterialPropertyBlock properties;
    public int CellIndex { get; private set; }
    public event Action<int, PointerEventData.InputButton> Clicked;
    public event Action<int> PointerEntered;
    public event Action<int> PointerExited;

    public void Initialize(BattleCell cell, Vector3 center, Material groundMaterial, Material overlayMaterial,BattleGroundSurface surface, BattleBoardLayout layout = null)
    {
        CellIndex = cell.BattleIndex; transform.localPosition = center;
        if (layout != null && layout.Ground != null) { InitializeOnLand(cell, center, overlayMaterial, layout.Ground); return; }
        if (layout != null && !layout.HasRollingGround) layout = null;
        const float s = BattleBoardLayout.Scale;
        float height = Mathf.Max(.12f * s, center.y + .12f * s);
        if (layout != null && !cell.IsWater && !cell.HasRiver && !cell.HasBeach)
            height += BattleBoardLayout.GroundReliefStrength * 2f;
        var groundObject = new GameObject("Terrain", typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider));
        groundObject.transform.SetParent(transform, false); groundObject.transform.localPosition = new Vector3(0f, layout != null ? GroundSurfaceOffset - height * .5f : -center.y * .5f, 0f);
        groundObject.transform.localScale = new Vector3(1f, height, 1f);
        groundMesh = layout != null ? CreateReliefMesh(layout, center, height, 1f, false) : null;
        groundObject.GetComponent<MeshFilter>().sharedMesh = groundMesh != null ? groundMesh : GetHexMesh();
        groundObject.GetComponent<MeshCollider>().sharedMesh = groundObject.GetComponent<MeshFilter>().sharedMesh;
        ground = groundObject.GetComponent<MeshRenderer>(); ground.sharedMaterial = groundMaterial;
        var overlayObject = new GameObject("Overlay", typeof(MeshFilter), typeof(MeshRenderer)); overlayObject.transform.SetParent(transform, false);
        float groundTop = groundObject.transform.localPosition.y + height * .5f;
        overlayObject.transform.localPosition = new Vector3(0f, groundTop + .015f * s, 0f); overlayObject.transform.localScale = new Vector3(.94f,.02f * s,.94f);
        overlayMesh = layout != null ? CreateReliefMesh(layout, center, .02f * s, .94f, true) : null;
        overlayObject.GetComponent<MeshFilter>().sharedMesh = overlayMesh != null ? overlayMesh : GetHexMesh(); overlay = overlayObject.GetComponent<MeshRenderer>(); overlay.sharedMaterial = overlayMaterial;
        properties = new MaterialPropertyBlock(); SetGroundSurface(cell,surface); SetOverlay(BattlePresenter.CellOverlay.None, false);
        AddTerrainCues(cell, layout);
    }

    private bool onLand;

    // The landscape itself is one mesh. A cell only adds something to click on and its marks.
    private void InitializeOnLand(BattleCell cell, Vector3 center, Material overlayMaterial, BattleGround land)
    {
        onLand = true;
        var middle = new Vector2(center.x, center.z);
        bool water = cell.IsWater || cell.HasRiver;
        var terrain = new GameObject("Terrain", typeof(MeshCollider));
        terrain.transform.SetParent(transform, false); terrain.transform.localPosition = new Vector3(0f, -center.y, 0f);
        groundMesh = BattlefieldScenery.ToMesh(land.Sheet(middle, 1f, 0f, water), "Battlefield Cell");
        terrain.GetComponent<MeshCollider>().sharedMesh = groundMesh;
        var marks = new GameObject("Overlay", typeof(MeshFilter), typeof(MeshRenderer));
        marks.transform.SetParent(transform, false); marks.transform.localPosition = new Vector3(0f, -center.y, 0f);
        overlayMesh = BattlefieldScenery.ToMesh(land.Sheet(middle, .965f, .06f, water), "Battlefield Cell Mark");
        marks.GetComponent<MeshFilter>().sharedMesh = overlayMesh;
        overlay = marks.GetComponent<MeshRenderer>(); overlay.sharedMaterial = overlayMaterial;
        overlay.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        properties = new MaterialPropertyBlock();
        SetOverlay(BattlePresenter.CellOverlay.None, false);
    }

    private Mesh CreateReliefMesh(BattleBoardLayout layout, Vector3 center, float height, float footprint, bool deformBottom)
    {
        Mesh mesh = Instantiate(GetHexMesh());
        mesh.name = deformBottom ? "Tactical Ground Overlay" : "Tactical Rolling Ground";
        Vector3[] vertices = mesh.vertices;
        for (int i = 0; i < vertices.Length; i++)
        {
            if (!deformBottom && vertices[i].y < 0f) continue;
            Vector3 point = center + new Vector3(vertices[i].x * footprint, 0f, vertices[i].z * footprint);
            vertices[i].y += layout.GetGroundRelief(CellIndex, point) / height;
        }
        mesh.vertices = vertices; mesh.RecalculateNormals(); mesh.RecalculateBounds();
        Vector3[] normals = mesh.normals;
        for (int i = 0; i < 7; i++)
        {
            Vector3 point = center + new Vector3(vertices[i].x * footprint, 0f, vertices[i].z * footprint);
            Vector3 normal = layout.GetGroundNormal(point);
            normals[i] = new Vector3(normal.x * footprint, normal.y * height, normal.z * footprint).normalized;
        }
        mesh.normals = normals;
        return mesh;
    }

    private void OnDestroy()
    {
        foreach (Mesh mesh in new[] { groundMesh, overlayMesh })
            if (mesh != null)
            {
                if (Application.isPlaying) Destroy(mesh);
                else DestroyImmediate(mesh);
            }
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Middle) Clicked?.Invoke(CellIndex, eventData.button);
    }
    public void OnPointerEnter(PointerEventData eventData) => PointerEntered?.Invoke(CellIndex);
    public void OnPointerExit(PointerEventData eventData) => PointerExited?.Invoke(CellIndex);
    private BattlePresenter.CellOverlay appliedOverlay;
    private bool appliedSelected, overlayApplied;

    public void SetOverlay(BattlePresenter.CellOverlay state, bool selected)
    {
        // The presenter re-sends every cell on each refresh; only cells whose highlight
        // actually changed touch their renderer.
        if (overlayApplied && appliedOverlay == state && appliedSelected == selected) return;
        overlayApplied = true; appliedOverlay = state; appliedSelected = selected;
        Color color = selected ? new Color(1f,.75f,.12f,.75f) : OverlayColor(state);
        // An enemy who is merely seen needs no mark: his ring and his health bar tell enough.
        const BattlePresenter.CellOverlay Seen = BattlePresenter.CellOverlay.Detected | BattlePresenter.CellOverlay.Identified;
        if (onLand && (state & ~Seen) == 0) state = BattlePresenter.CellOverlay.None;
        if (onLand) color.a = Mathf.Min(1f, color.a * 1.25f);
        properties.Clear(); properties.SetColor("_BaseColor", color); properties.SetColor("_UnlitColor", color);
        if (onLand) properties.SetVector("_Shape", selected ? new Vector4(.03f, .94f, .55f, .03f) : new Vector4(.10f, .94f, .5f, .03f));
        overlay.SetPropertyBlock(properties);
        overlay.enabled = selected || state != BattlePresenter.CellOverlay.None;
    }
    private void SetGroundSurface(BattleCell cell,BattleGroundSurface surface)
    {
        properties.Clear();Color tint=surface.Visual!=null?surface.Visual.tint:FallbackColor(cell);if(surface.Family!=null)tint*=surface.Family.defaultTint;
        if(surface.Visual!=null&&ClimateManager.Instance!=null){BiomeSeasonVisualResponse season=BattlefieldScenery.SeasonNow switch{Season.Spring=>surface.Visual.springResponse,Season.Summer=>surface.Visual.summerResponse,Season.Autumn=>surface.Visual.autumnResponse,Season.Winter=>surface.Visual.winterResponse,_=>default};if(season.tint.a>0f&&season.tint.maxColorComponent>0f)tint*=season.tint;/* pure black means no tint was chosen */tint=Color.Lerp(tint,new Color(.9f,.93f,.96f,tint.a),(BattlefieldScenery.SeasonNow==Season.Winter?BattlefieldScenery.SnowOf(surface.Visual):season.snow)*.7f);}
        properties.SetColor("_BaseColor",tint);properties.SetColor("_UnlitColor",tint);properties.SetFloat("_Slice",surface.Variant);properties.SetFloat("_SliceCount",Mathf.Max(1,surface.VariantCount));
        properties.SetFloat("_Tiling",Mathf.Max(.01f,(surface.Visual?.tiling??1f)*(surface.Family?.defaultTiling??1f)));
        properties.SetFloat("_NormalStrength",surface.Family?.normalStrength??1f);properties.SetFloat("_HasSurface",surface.Albedo!=null?1f:0f);
        if(surface.Albedo!=null)properties.SetTexture("_AlbedoArray",surface.Albedo);if(surface.Normal!=null)properties.SetTexture("_NormalArray",surface.Normal);
        if(surface.Mask!=null)properties.SetTexture("_MaskArray",surface.Mask);if(surface.Height!=null)properties.SetTexture("_HeightArray",surface.Height);if(surface.Emissive!=null)properties.SetTexture("_EmissiveArray",surface.Emissive);
        properties.SetFloat("_HasNormal",surface.Normal!=null?1f:0f);properties.SetFloat("_HasMask",surface.Mask!=null?1f:0f);properties.SetFloat("_HasHeight",surface.Height!=null?1f:0f);properties.SetFloat("_HasEmissive",surface.Emissive!=null?1f:0f);ground.SetPropertyBlock(properties);
    }

    private static Color FallbackColor(BattleCell c)
    {
        if (c.IsWater) return c.WaterDepthLevel > 1 ? new Color(.035f,.15f,.29f) : new Color(.08f,.36f,.5f);
        if (c.HasBeach) return new Color(.65f,.57f,.35f);
        if (c.IsForest) return new Color(.10f,.29f,.12f);
        return c.Biome switch { Biome.Desert => new Color(.62f,.48f,.25f), Biome.Tundra => new Color(.48f,.55f,.54f), _ => new Color(.25f,.39f,.20f) };
    }
    private static Color OverlayColor(BattlePresenter.CellOverlay s)
    {
        if ((s & BattlePresenter.CellOverlay.Attack) != 0) return new Color(.85f,.12f,.08f,.62f);
        if ((s & BattlePresenter.CellOverlay.Move) != 0) return new Color(.08f,.65f,.75f,.54f);
        if ((s & BattlePresenter.CellOverlay.RetreatPath) != 0) return new Color(.1f,.8f,.45f,.58f);
        if ((s & BattlePresenter.CellOverlay.Objective) != 0) return new Color(.92f,.66f,.08f,.55f);
        if ((s & BattlePresenter.CellOverlay.Reinforcement) != 0) return new Color(.48f,.2f,.7f,.5f);
        if ((s & BattlePresenter.CellOverlay.Invalid) != 0) return new Color(.45f,.05f,.05f,.25f);
        return new Color(.2f,.6f,.3f,.42f);
    }
    private void AddTerrainCues(BattleCell c, BattleBoardLayout layout)
    {
        if (!c.IsObjective) return;
        var cue = GameObject.CreatePrimitive(PrimitiveType.Cylinder);cue.name="Objective";
        cue.transform.SetParent(transform, false); const float s = BattleBoardLayout.Scale; cue.transform.localPosition = new Vector3(.45f,.18f,-.25f) * s; cue.transform.localScale = new Vector3(.12f,.7f,.12f) * s;
        if (layout != null) cue.transform.localPosition += Vector3.up * layout.GetGroundRelief(CellIndex, transform.localPosition + cue.transform.localPosition);
        var collider = cue.GetComponent<Collider>(); if (collider != null) Destroy(collider);
    }
    private static Mesh GetHexMesh()
    {
        if (sharedHex != null) return sharedHex;
        var vertices = new Vector3[38];var uv=new Vector2[38];var triangles = new int[72];
        for (int i=0;i<6;i++){float a=Mathf.Deg2Rad*(60*i+30);vertices[i]=new Vector3(Mathf.Cos(a)*BattleBoardLayout.HexRadius,.5f,Mathf.Sin(a)*BattleBoardLayout.HexRadius);vertices[i+7]=new Vector3(vertices[i].x,-.5f,vertices[i].z);uv[i]=uv[i+7]=new Vector2(vertices[i].x/BattleBoardLayout.HexRadius*.5f+.5f,vertices[i].z/BattleBoardLayout.HexRadius*.5f+.5f);}vertices[6]=new Vector3(0,.5f,0);vertices[13]=new Vector3(0,-.5f,0);uv[6]=uv[13]=new Vector2(.5f,.5f);
        int t=0;
        for(int i=0;i<6;i++)
        {
            int next=(i+1)%6, side=14+i*4;
            triangles[t++]=6;triangles[t++]=i;triangles[t++]=next;
            triangles[t++]=13;triangles[t++]=next+7;triangles[t++]=i+7;
            // Separate wall vertices keep all coplanar hex tops identically lit.
            vertices[side]=vertices[i];vertices[side+1]=vertices[i+7];
            vertices[side+2]=vertices[next+7];vertices[side+3]=vertices[next];
            for(int j=0;j<4;j++)uv[side+j]=new Vector2(j>=2?1f:0f,j==0||j==3?1f:0f);
            triangles[t++]=side;triangles[t++]=side+1;triangles[t++]=side+2;
            triangles[t++]=side;triangles[t++]=side+2;triangles[t++]=side+3;
        }
        // The XZ ring is ordered clockwise when viewed from above.
        for (int i = 0; i < triangles.Length; i += 3)
            (triangles[i + 1], triangles[i + 2]) = (triangles[i + 2], triangles[i + 1]);
        sharedHex = new Mesh { name="Tactical Hex" }; sharedHex.vertices=vertices;sharedHex.uv=uv;sharedHex.triangles=triangles; sharedHex.RecalculateNormals(); sharedHex.RecalculateBounds(); return sharedHex;
    }

    public static Mesh GetSurfaceMesh()
    {
        if (sharedSurface != null) return sharedSurface;
        var vertices = new Vector3[7];
        var triangles = new int[18];
        for (int i=0;i<6;i++)
        {
            float angle=Mathf.Deg2Rad*(60*i+30);
            vertices[i]=new Vector3(Mathf.Cos(angle)*BattleBoardLayout.HexRadius,0f,Mathf.Sin(angle)*BattleBoardLayout.HexRadius);
            triangles[i*3]=6;triangles[i*3+1]=(i+1)%6;triangles[i*3+2]=i;
        }
        sharedSurface=new Mesh { name="Tactical Hex Surface", vertices=vertices, triangles=triangles };
        sharedSurface.RecalculateNormals();sharedSurface.RecalculateBounds();
        return sharedSurface;
    }
}
