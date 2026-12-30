using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class ResearchTreeLayoutGenerator
{
    [MenuItem("Tools/Research Trees/Generate Tech And Culture Layouts")]
    public static void GenerateLayouts()
    {
        var database = LoadResearchDatabase();
        if (database == null) return;
        var report = new StringBuilder();
        bool ok = GenerateTech(database, report);
        ok &= GenerateCulture(database, report);
        AssetDatabase.Refresh();
        if (ok) Debug.Log("[ResearchTreeLayoutGenerator] Layouts generated.\n" + report);
        else Debug.LogError("[ResearchTreeLayoutGenerator] Layout generation reported errors.\n" + report);
    }

    [MenuItem("Tools/Research Trees/Sync Research Database From Project")]
    public static void SyncResearchDatabase()
    {
        var database = LoadResearchDatabase();
        if (database == null) return;
        Undo.RecordObject(database, "Sync Research Database");
        database.techs = LoadAll<TechData>().OrderBy(tech => tech.techAge).ThenBy(tech => tech.scienceCost).ThenBy(tech => tech.name).ToArray();
        database.cultures = LoadAll<CultureData>().OrderBy(culture => culture.cultureAge).ThenBy(culture => culture.cultureCost).ThenBy(culture => culture.name).ToArray();
        EditorUtility.SetDirty(database);
        AssetDatabase.SaveAssets();
        Debug.Log($"[ResearchTreeLayoutGenerator] Research database now lists {database.techs.Length} techs and {database.cultures.Length} cultures.", database);
    }

    private static bool GenerateTech(ResearchDatabase database, StringBuilder report)
    {
        var ui = FindPrefabComponent<TechUI>();
        if (ui == null) return Fail(report, "No prefab with TechUI found.");
        var serialized = new SerializedObject(ui);
        var background = serialized.FindProperty("backgroundData").objectReferenceValue as TechTreeBackgroundData;
        var json = serialized.FindProperty("layoutJson").objectReferenceValue as TextAsset;
        if (background == null || json == null) return Fail(report, "TechUI needs backgroundData and layoutJson assigned.");
        var nodes = database.techs.Where(tech => tech != null).Select(tech => new TreeLayoutNode
        {
            id = tech.name, age = (int)tech.techAge, cost = tech.scienceCost,
            prerequisites = (tech.requiredTechnologies ?? new TechData[0]).Where(item => item != null).Select(item => item.name).ToList()
        }).ToList();
        var result = Solve("Tech", nodes, background.GetPlacements(), background.ageRegions,
            serialized.FindProperty("techNodeSize").vector2Value, report);
        var layout = new TechTreeLayout { techPositions = new List<TechPosition>() };
        foreach (var node in nodes.Where(node => result.positions.ContainsKey(node.id)))
            layout.techPositions.Add(new TechPosition { techName = node.id, position = ToVector(result.positions[node.id]) });
        Write(json, JsonUtility.ToJson(layout, true));
        return result.errors.Count == 0;
    }

    private static bool GenerateCulture(ResearchDatabase database, StringBuilder report)
    {
        var ui = FindPrefabComponent<CultureUI>();
        if (ui == null) return Fail(report, "No prefab with CultureUI found.");
        var serialized = new SerializedObject(ui);
        var background = serialized.FindProperty("backgroundData").objectReferenceValue as CultureTreeBackgroundData;
        var json = serialized.FindProperty("layoutJson").objectReferenceValue as TextAsset;
        if (background == null || json == null) return Fail(report, "CultureUI needs backgroundData and layoutJson assigned.");
        if (background.tileLayout == null)
        {
            report.AppendLine("Culture: retained the current mural and layout.");
            return true;
        }
        var nodes = database.cultures.Where(culture => culture != null).Select(culture => new TreeLayoutNode
        {
            id = culture.name, age = (int)culture.cultureAge, cost = culture.cultureCost,
            prerequisites = (culture.requiredCultures ?? new CultureData[0]).Where(item => item != null).Select(item => item.name).ToList()
        }).ToList();
        var result = Solve("Culture", nodes, background.GetPlacements(), background.ageRegions,
            serialized.FindProperty("cultureNodeSize").vector2Value, report);
        var layout = new CultureTreeLayout { culturePositions = new List<CulturePosition>() };
        foreach (var node in nodes.Where(node => result.positions.ContainsKey(node.id)))
            layout.culturePositions.Add(new CulturePosition { cultureName = node.id, position = ToVector(result.positions[node.id]) });
        Write(json, JsonUtility.ToJson(layout, true));
        return result.errors.Count == 0;
    }

    private static TreeLayoutResult Solve(string tree, List<TreeLayoutNode> nodes, List<TreePanoramaPlacement> placements,
        TreeAgeRegion[] ageRegions, Vector2 nodeSize, StringBuilder report)
    {
        Vector2 size = TreePanorama.Size(placements);
        var regions = (ageRegions ?? new TreeAgeRegion[0]).Where(region => region != null).Select(region => new TreeLayoutRegion
        {
            startAge = (int)region.startAge, endAge = (int)region.endAge,
            xMin = region.xStart * size.x, xMax = region.xEnd * size.x
        }).ToList();
        var settings = new TreeLayoutSettings { nodeWidth = nodeSize.x, nodeHeight = nodeSize.y, height = TreePanorama.LogicalHeight };
        var result = TreeLayoutSolver.Solve(nodes, regions, settings);
        report.AppendLine($"{tree}: {result.positions.Count}/{nodes.Count} placed, {result.errors.Count} errors, {result.warnings.Count} warnings.");
        foreach (var error in result.errors) report.AppendLine("  ERROR " + error);
        foreach (var warning in result.warnings) report.AppendLine("  warning " + warning);
        return result;
    }

    private static ResearchDatabase LoadResearchDatabase()
    {
        var content = Resources.Load<BaseGameContentDatabase>("BaseGameContentDatabase");
        var database = content != null ? content.research : null;
        if (database == null)
            Debug.LogError("[ResearchTreeLayoutGenerator] BaseGameContentDatabase.research is not assigned.");
        return database;
    }

    private static T FindPrefabComponent<T>() where T : Component
    {
        string scriptPath = AssetDatabase.FindAssets("t:MonoScript " + typeof(T).Name)
            .Select(AssetDatabase.GUIDToAssetPath)
            .FirstOrDefault(path => Path.GetFileNameWithoutExtension(path) == typeof(T).Name);
        if (scriptPath == null) return null;
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab"))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!AssetDatabase.GetDependencies(path, false).Contains(scriptPath)) continue;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var component = prefab != null ? prefab.GetComponentInChildren<T>(true) : null;
            if (component != null) return component;
        }
        return null;
    }

    private static IEnumerable<T> LoadAll<T>() where T : ScriptableObject =>
        AssetDatabase.FindAssets("t:" + typeof(T).Name)
            .Select(guid => AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guid)))
            .Where(asset => asset != null);

    private static void Write(TextAsset asset, string json) =>
        File.WriteAllText(Path.GetFullPath(AssetDatabase.GetAssetPath(asset)), json + Environment.NewLine);

    private static Vector2 ToVector(TreeLayoutPoint point) => new Vector2(point.x, point.y);

    private static bool Fail(StringBuilder report, string message)
    {
        report.AppendLine("ERROR " + message);
        return false;
    }
}
