using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

public sealed class BattleBoardView : MonoBehaviour
{
    private readonly List<BattleCellView> cells = new();
    private Material groundMaterial, overlayMaterial;
    private Mesh landMesh;
    private BattleEnvironmentRenderer environment;
    public BattleBoardLayout Layout { get; private set; }
    public event Action<int, PointerEventData.InputButton> CellClicked;
    public event Action<int> CellPointerEntered;
    public event Action<int> CellPointerExited;
    public void Build(BattleSession session,BiomeVisualDatabase campaignVisuals=null,BattleBiomeVisualDatabase battleVisuals=null)
    {
        Clear(); Layout = BattleBoardLayout.Build(session);
        if (session.Theater == BattleTheater.PlanetaryJoint && session.Map.CellCount > 1) CreateLand(session, campaignVisuals, battleVisuals);
        if (Layout.Ground == null) { groundMaterial = CreateMaterial(false); overlayMaterial = CreateMaterial(true);
        groundMaterial.SetVector("_BoardOrigin", transform.position); groundMaterial.SetFloat("_WorldTileSize", BattleBoardLayout.HexRadius * 2f); }
        for(int i=0;i<session.Map.CellCount;i++) { var cell=session.Map.Cells[i];var go=new GameObject($"Battle Cell {i}"); go.transform.SetParent(transform,false); var view=go.AddComponent<BattleCellView>();var profile=battleVisuals?.Get(cell.Biome);var surface=BattleGroundSurfaceResolver.Resolve(cell,session.RandomSeed,campaignVisuals,profile);view.Initialize(cell,Layout.GetCellCenter(i),groundMaterial,overlayMaterial,surface,Layout); view.Clicked+=OnClicked;view.PointerEntered+=OnPointerEntered;view.PointerExited+=OnPointerExited; cells.Add(view); }
        environment=new GameObject("Battle Environment").AddComponent<BattleEnvironmentRenderer>();environment.transform.SetParent(transform,false);environment.Build(session,Layout,battleVisuals,groundMaterial);
    }

    // One continuous landscape instead of a tile for every cell.
    private void CreateLand(BattleSession session,BiomeVisualDatabase campaignVisuals,BattleBiomeVisualDatabase battleVisuals)
    {
        var ground=BattlefieldScenery.CreateGround(session,Layout);
        BattleCell typical=session.Map.Cells[0];
        foreach(var cell in session.Map.Cells)if(!cell.IsWater){typical=cell;break;}
        var surface=BattleGroundSurfaceResolver.Resolve(typical,session.RandomSeed,campaignVisuals,battleVisuals?.Get(typical.Biome));
        var material=BattlefieldScenery.GroundMaterial(surface,typical.Biome,ground,transform.position);
        var marks=BattlefieldScenery.MarkMaterial("Battlefield Cell Marks");
        if(material==null||marks==null){if(material!=null)Destroy(material);if(marks!=null)Destroy(marks);return;}
        Layout.Ground=ground;groundMaterial=material;overlayMaterial=marks;
        landMesh=BattlefieldScenery.ToMesh(ground.Land(),"Battlefield Land");
        var land=new GameObject("Battlefield Land",typeof(MeshFilter),typeof(MeshRenderer));
        land.transform.SetParent(transform,false);
        land.GetComponent<MeshFilter>().sharedMesh=landMesh;
        land.GetComponent<MeshRenderer>().sharedMaterial=material;
        BattlefieldScenery.SetHaze(true);
    }

    /// <summary>Shows walls that have been breached since the last time.</summary>
    public void RefreshFortifications(BattleSession session){if(environment!=null)environment.RefreshFortifications(session);}
    public void SetOverlay(int index, BattlePresenter.CellOverlay state, bool selected) { if(index>=0&&index<cells.Count)cells[index].SetOverlay(state,selected); }
    private void OnClicked(int index, PointerEventData.InputButton button)=>CellClicked?.Invoke(index, button);
    private void OnPointerEntered(int index)=>CellPointerEntered?.Invoke(index);
    private void OnPointerExited(int index)=>CellPointerExited?.Invoke(index);
    public void Clear(){BattlefieldScenery.SetHaze(false);if(landMesh!=null)Destroy(landMesh);landMesh=null;if(environment!=null)environment.Clear();environment=null;for(int i=transform.childCount-1;i>=0;i--)Destroy(transform.GetChild(i).gameObject);cells.Clear();if(groundMaterial!=null)Destroy(groundMaterial);if(overlayMaterial!=null)Destroy(overlayMaterial); }
    private static Material CreateMaterial(bool transparent)
    {
        var shader = Resources.Load<Shader>("BattleTerrainArray");
        if (shader == null || !shader.isSupported)
        {
            Debug.LogError("[BattleBoardView] Tactical terrain shader is missing or unsupported; using HDRP Unlit.");
            var fallbackShader = Shader.Find("HDRP/Unlit");
            if (fallbackShader == null || !fallbackShader.isSupported)
                throw new InvalidOperationException("No supported HDRP shader is available for the tactical battlefield.");
            var fallback = new Material(fallbackShader) { name = "Fallback Tactical Terrain" };
            fallback.SetFloat("_SurfaceType", transparent ? 1f : 0f);
            HDMaterial.ValidateMaterial(fallback);
            return fallback;
        }
        var material = new Material(shader) { name = transparent ? "Tactical Cell Overlay" : "Tactical Biome Ground" };
        if (transparent)
        {
            material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            material.SetInt("_ZWrite", 0);
            material.renderQueue = (int)RenderQueue.Transparent;
        }
        return material;
    }
    private void OnDestroy()=>Clear();
}
