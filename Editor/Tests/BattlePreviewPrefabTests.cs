using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

public sealed class BattlePreviewPrefabTests
{
    private const string Folder = "Assets/Scripts Repo/Battle/UI/Resources/TacticalBattleUI/";
    private const string Art = "Assets/Scripts Repo/UI/";
    private readonly List<Object> objects = new();

    [TearDown]
    public void TearDown()
    {
        foreach (var obj in objects) Object.DestroyImmediate(obj);
        objects.Clear();
    }

    [TestCase("BattleConfrontationPanel", "Tacticle Battle UI/Battle Confrontation Shell.png", "Unit Card Icon Image.png",
        "Military/Commander Selection Row.png", "Tactical Battle Main Buton.png", "Tacticle Battle UI/01_Fight.png",
        "Tacticle Battle UI/02_Auto_Resolve.png", "Tacticle Battle UI/03_Retreat.png", "Tacticle Battle UI/04_Back.png")]
    [TestCase("BattleSpaceConfrontationPanel", "Space UI/Combat Preview Shell.png", "Unit Card Icon Image.png", "Tactical Battle Main Buton.png")]
    [TestCase("BattleResultPanel", "Tacticle Battle UI/Battle Results Shell.png", "Tactical Battle Main Buton.png", "Tacticle Battle UI/06_Continue.png")]
    public void BattleScreensUseTheAuthoredArtAndFonts(string prefabName, params string[] sprites)
    {
        var prefab = Load(prefabName);
        var used = new HashSet<Sprite>();
        foreach (var image in prefab.GetComponentsInChildren<Image>(true)) used.Add(image.sprite);
        foreach (string path in sprites)
        {
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(Art + path);
            Assert.That(sprite, Is.Not.Null, path);
            Assert.That(used, Does.Contain(sprite), path);
        }
        foreach (var text in prefab.GetComponentsInChildren<TextMeshProUGUI>(true))
            Assert.That(text.font, Is.Not.EqualTo(TMP_Settings.defaultFontAsset), text.name);
        foreach (var behaviour in prefab.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (!behaviour.GetType().Name.StartsWith("Battle")) continue;
            var property = new SerializedObject(behaviour).GetIterator();
            while (property.NextVisible(true))
                if (property.propertyType == SerializedPropertyType.ObjectReference)
                    Assert.That(property.objectReferenceValue, Is.Not.Null, $"{behaviour.name}.{property.propertyPath}");
        }
    }

    [TestCase("BattleConfrontationPanel")]
    [TestCase("BattleSpaceConfrontationPanel")]
    public void SideShowsOneCardPerUnitAndReusesThemForTheNextBattle(string prefabName)
    {
        var panel = Object.Instantiate(Load(prefabName)).GetComponent<BattlePreviewPanel>();
        objects.Add(panel.gameObject);
        var side = panel.AttackerSide;

        side.Set("ATTACKER", "England", null, "", "", new[] { Unit(25), Unit(10), Unit(5) }, "");
        Assert.That(side.GetComponentsInChildren<BattleConfrontationCard>().Length, Is.EqualTo(3));
        side.Set("ATTACKER", "England", null, "", "", new[] { Unit(10) }, "");

        var cards = side.GetComponentsInChildren<BattleConfrontationCard>();
        Assert.That(cards.Length, Is.EqualTo(1));
        var texts = new List<string>();
        foreach (var text in cards[0].GetComponentsInChildren<TextMeshProUGUI>()) texts.Add(text.text);
        Assert.That(texts, Does.Contain("Clubman"));
        Assert.That(texts, Does.Contain("10/25"));
        Assert.That(texts, Does.Contain("x3"));
        Assert.That(cards[0].transform.Find("HealthBar/Fill").GetComponent<RectTransform>().anchorMax.x, Is.EqualTo(0.4f).Within(0.001f));
    }

    [Test]
    public void EveryBattleBiomePropReferencesAnInstantiablePrefabRoot()
    {
        var guids = AssetDatabase.FindAssets("t:BattleBiomeVisualProfile", new[] { "Assets/Scripts Repo/Battle/Battle Visual Profiles" });
        Assert.That(guids, Is.Not.Empty);
        foreach (var guid in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var profile = AssetDatabase.LoadAssetAtPath<BattleBiomeVisualProfile>(path);
            Assert.That(profile.biomeVisualOverride, Is.Not.Null, path);
            Assert.That(profile.biomeVisualOverride.biome, Is.EqualTo(profile.biome), path);
            foreach (var prefabs in new[] { profile.treePrefabs, profile.grassPrefabs, profile.bushPrefabs, profile.rockPrefabs })
            foreach (var prefab in prefabs)
            {
                Assert.That(prefab, Is.Not.Null, path);
                Assert.That(prefab.transform.parent, Is.Null, path);
                objects.Add(Object.Instantiate(prefab));
            }
        }
    }

    [Test]
    public void FlatTerrainHasUpwardNormalsIndependentOfItsCliffWalls()
    {
        var obj=new GameObject("Cell");objects.Add(obj);
        var material=new Material(Resources.Load<Shader>("BattleTerrainArray"));objects.Add(material);
        var view=obj.AddComponent<BattleCellView>();
        view.Initialize(new BattleCell(),Vector3.up*BattleBoardLayout.ElevationStep*2f,material,material,default);
        var mesh=obj.transform.Find("Terrain").GetComponent<MeshFilter>().sharedMesh;
        var vertices=mesh.vertices;var normals=mesh.normals;
        for(int i=0;i<7;i++)
            Assert.That(Vector3.Dot(normals[i],Vector3.up),Is.EqualTo(1f).Within(.0001f));
        for(int i=14;i<vertices.Length;i++)
            Assert.That(Mathf.Abs(normals[i].y),Is.LessThan(.0001f));
        foreach(var normal in BattleCellView.GetSurfaceMesh().normals)
            Assert.That(Vector3.Dot(normal,Vector3.up),Is.EqualTo(1f).Within(.0001f));
    }

    [Test]
    public void DecorationsAreRepeatableSpacedAndKeepTheUnitCenterClear()
    {
        var profile=ScriptableObject.CreateInstance<BattleBiomeVisualProfile>();objects.Add(profile);
        profile.treeDensity=1f;profile.maximumTrees=12;
        profile.maximumGrassClumps=profile.maximumBushes=profile.maximumRocks=profile.maximumProps=0;
        var cell=new BattleCell { LocalQ=2,LocalR=-1,BattleIndex=3 };
        var first=BattleEnvironmentLayout.Generate(cell,profile,12345,BattleBoardLayout.HexRadius);
        var second=BattleEnvironmentLayout.Generate(cell,profile,12345,BattleBoardLayout.HexRadius);
        Assert.That(first,Is.Not.Empty);Assert.That(second.Count,Is.EqualTo(first.Count));
        for(int i=0;i<first.Count;i++)
        {
            Assert.That(second[i].LocalPosition,Is.EqualTo(first[i].LocalPosition));
            Assert.That(second[i].Yaw,Is.EqualTo(first[i].Yaw));
            var position=first[i].LocalPosition;
            Assert.That(new Vector2(position.x,position.z).magnitude,Is.GreaterThanOrEqualTo(profile.unitClearRadius*BattleBoardLayout.Scale));
            for(int j=0;j<i;j++)
                Assert.That(Vector3.Distance(position,first[j].LocalPosition),Is.GreaterThanOrEqualTo(.7f*BattleBoardLayout.Scale));
        }
    }

    [Test]
    public void OpenGroundStaysMostlyClearWhileForestReadsAsForest()
    {
        var profile=ScriptableObject.CreateInstance<BattleBiomeVisualProfile>();objects.Add(profile);
        profile.grassDensity=0f;
        int open=0,openCellsWithProps=0,forestTrees=0;const int cells=400;
        for(int i=0;i<cells;i++)
        {
            var cell=new BattleCell { BattleIndex=i,LocalQ=i%20,LocalR=i/20 };
            int count=BattleEnvironmentLayout.Generate(cell,profile,777,BattleBoardLayout.HexRadius).Count;
            open+=count;if(count>0)openCellsWithProps++;
            cell.IsForest=true;
            foreach(var placement in BattleEnvironmentLayout.Generate(cell,profile,777,BattleBoardLayout.HexRadius))
                if(placement.Kind==BattleDecorationKind.Tree)forestTrees++;
        }
        Assert.That(open,Is.GreaterThan(0));
        Assert.That(openCellsWithProps,Is.LessThan(cells/2));
        Assert.That(forestTrees,Is.GreaterThan(cells*3/2));
    }
    [Test]
    public void AuthoredPropBasesSitOnTheGroundWithRotatedScaledRoots()
    {
        var prefab=new GameObject("Offset Tree");objects.Add(prefab);
        prefab.transform.localRotation=Quaternion.Euler(0f,45f,0f);
        prefab.transform.localScale=new Vector3(2f,.8f,1f);
        var art=GameObject.CreatePrimitive(PrimitiveType.Cube);
        art.transform.SetParent(prefab.transform,false);art.transform.localPosition=Vector3.up*2f;
        var profile=ScriptableObject.CreateInstance<BattleBiomeVisualProfile>();objects.Add(profile);
        profile.treePrefabs=new[] { prefab };profile.treeDensity=1f;profile.maximumTrees=1;
        profile.maximumGrassClumps=profile.maximumBushes=profile.maximumRocks=profile.maximumProps=0;
        profile.vegetationByElevation=AnimationCurve.Linear(0f,1f,3f,1f);
        var database=ScriptableObject.CreateInstance<BattleBiomeVisualDatabase>();objects.Add(database);
        database.profiles.Add(profile);
        var map=new BattleMap();map.AddCell(new BattleCell { Biome=profile.biome,ElevationLevel=1 });
        var session=new BattleSession(1,0,0,12,12345,map,new List<BattleUnitState>(),default,new List<BattleReinforcementGroup>());
        var layout=BattleBoardLayout.Build(session);
        var obj=new GameObject("Environment");objects.Add(obj);
        obj.transform.position=new Vector3(10000f,50f,10000f);
        var environment=obj.AddComponent<BattleEnvironmentRenderer>();environment.Build(session,layout,database);
        Assert.That(environment.SpawnedObjectCount,Is.EqualTo(1));
        var renderer=obj.GetComponentInChildren<MeshRenderer>();
        Assert.That(renderer.bounds.min.y,Is.EqualTo(obj.transform.position.y+layout.GetCellCenter(0).y+BattleCellView.GroundSurfaceOffset).Within(.001f));
    }

    [Test]
    public void WaterCoversTheWholeHexAndRiverBranchesMeetAtTheirSharedEdge()
    {
        var database=Resources.Load<BattleBiomeVisualDatabase>("Battle Biome Visual Database");
        var map=new BattleMap();
        map.AddCell(new BattleCell { BattleIndex=0,LocalQ=0,HasRiver=true,IsWater=true,WaterDepthLevel=2,NeighborIndices=new[] { 1 } });
        map.AddCell(new BattleCell { BattleIndex=1,LocalQ=1,HasRiver=true,IsWater=true,NeighborIndices=new[] { 0 } });
        var session=new BattleSession(1,0,0,12,12345,map,new List<BattleUnitState>(),default,new List<BattleReinforcementGroup>());
        var layout=BattleBoardLayout.Build(session);
        var obj=new GameObject("Water Environment");objects.Add(obj);
        obj.AddComponent<BattleEnvironmentRenderer>().Build(session,layout,database);
        var rivers=new List<MeshFilter>();var waters=new List<MeshFilter>();
        foreach(var filter in obj.GetComponentsInChildren<MeshFilter>())
        {
            if(filter.name=="River")rivers.Add(filter);
            if(!filter.name.EndsWith("Tactical Water"))continue;
            waters.Add(filter);
            Assert.That(filter.sharedMesh.bounds.size.x,Is.EqualTo(BattleBoardLayout.HexRadius*Mathf.Sqrt(3f)).Within(.001f));
            Assert.That(filter.sharedMesh.bounds.size.z,Is.EqualTo(BattleBoardLayout.HexRadius*2f).Within(.001f));
        }
        Assert.That(waters.Count,Is.EqualTo(2));Assert.That(rivers.Count,Is.EqualTo(2));
        var depthA=new List<Vector4>();var depthB=new List<Vector4>();
        waters[0].sharedMesh.GetUVs(1,depthA);waters[1].sharedMesh.GetUVs(1,depthB);
        var verticesA=waters[0].sharedMesh.vertices;var verticesB=waters[1].sharedMesh.vertices;
        int sharedCorners=0;
        for(int i=0;i<6;i++)for(int j=0;j<6;j++)
        {
            if(Vector3.Distance(waters[0].transform.TransformPoint(verticesA[i]),waters[1].transform.TransformPoint(verticesB[j]))>=.0001f)continue;
            sharedCorners++;
            Assert.That(depthA[i].w,Is.EqualTo(depthB[j].w).Within(.0001f));
        }
        Assert.That(sharedCorners,Is.EqualTo(2));
        var first=rivers[0].sharedMesh.vertices;var second=rivers[1].sharedMesh.vertices;
        Vector3 endA=rivers[0].transform.TransformPoint(first[first.Length-2]);
        Vector3 endB=rivers[1].transform.TransformPoint(second[second.Length-2]);
        Assert.That(Vector3.Distance(endA,endB),Is.LessThan(.0001f));
        Assert.That(obj.GetComponentsInChildren<Collider>(),Is.Empty);
    }

    [Test]
    public void InstancedGrassIncludesEveryMeshInItsPrefab()
    {
        if(!SystemInfo.supportsInstancing)Assert.Ignore("GPU instancing is unavailable on this test device.");
        var prefab=new GameObject("Two-Part Grass");objects.Add(prefab);
        for(int i=0;i<2;i++)
        {
            var part=GameObject.CreatePrimitive(PrimitiveType.Cube);
            part.transform.SetParent(prefab.transform,false);part.transform.localPosition=Vector3.right*i;
        }
        var obj=new GameObject("Environment");objects.Add(obj);
        var environment=obj.AddComponent<BattleEnvironmentRenderer>();
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        bool added=(bool)typeof(BattleEnvironmentRenderer).GetMethod("TryAddInstanced",flags).Invoke(environment,new object[] { prefab,Matrix4x4.identity });
        Assert.That(added,Is.True);
        typeof(BattleEnvironmentRenderer).GetMethod("FinalizeGrassBatches",flags).Invoke(environment,null);
        Assert.That(environment.GrassInstanceCount,Is.EqualTo(2));
    }

    private static GameObject Load(string prefabName)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + prefabName + ".prefab");
        Assert.That(prefab, Is.Not.Null, prefabName);
        return prefab;
    }

    private BattleUnitSnapshot Unit(int health)
    {
        var obj = new GameObject("Clubman");
        objects.Add(obj);
        obj.SetActive(false);
        var source = obj.AddComponent<CombatUnit>();
        typeof(CombatUnit).GetField("<data>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(source,
            AssetDatabase.LoadAssetAtPath<CombatUnitData>("Assets/Scripts Repo/Units/Paleolithic Units/Clubman.asset"));
        typeof(BaseUnit).GetProperty(nameof(BaseUnit.currentHealth)).SetValue(source, health);
        return new BattleUnitSnapshot(source, null, 3, 1);
    }
}
