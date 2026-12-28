using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Saves the procedural Short/Tall/Dry grass meshes (plus reduced LOD meshes) and their HDRP vegetation
/// materials as assets, and assigns them to every <see cref="VegetationDatabase"/> in the project.
/// </summary>
[InitializeOnLoad]
public static class VegetationAssetGenerator
{
    public const string OutputFolder = "Assets/Scripts Repo/Vegetation/Generated";

    static VegetationAssetGenerator()
    {
        EditorApplication.delayCall += GenerateMissing;
    }

    [MenuItem("Tools/Vegetation/Generate Grass Assets")]
    public static void GenerateAll() => Generate(true);

    private static void GenerateMissing()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
            return;
        Generate(false);
        SetUpPlantModels(false);
        VegetationLodGenerator.Generate(false);
    }

    public const string PlantsFolder = "Assets/Scripts Repo/Terrain and Planet Generators/Plants";

    [MenuItem("Tools/Vegetation/Set Up Plant Models")]
    public static void SetUpPlantModelsMenu() => SetUpPlantModels(true);

    /// <summary>
    /// Assigns <c>Plants/&lt;slot id&gt;/&lt;slot id&gt;.fbx</c> to each matching database model slot, configures
    /// the model importer for decorative use and remaps its materials to an HDRP material built from
    /// <c>Textures/&lt;id&gt; Base Color</c> and the optional <c>Textures/&lt;id&gt; Normal</c>.
    /// When <paramref name="force"/> is false only empty slots are filled.
    /// </summary>
    public static void SetUpPlantModels(bool force)
    {
        string[] guids = AssetDatabase.FindAssets("t:VegetationDatabase");
        Shader lit = Shader.Find("HDRP/Lit");
        if (guids.Length == 0 || lit == null)
        {
            if (force) Debug.LogWarning("[Vegetation] Needs a Vegetation Database asset and the HDRP/Lit shader.");
            return;
        }

        var pending = new System.Collections.Generic.List<(VegetationDatabase database, VegetationModelEntry entry, string path)>();
        foreach (string guid in guids)
        {
            var database = AssetDatabase.LoadAssetAtPath<VegetationDatabase>(AssetDatabase.GUIDToAssetPath(guid));
            if (database == null) continue;
            database.EnsureDefaults();
            foreach (VegetationModelEntry entry in database.models)
            {
                if (entry == null || string.IsNullOrEmpty(entry.id) || (!force && entry.prefab != null)) continue;
                string path = $"{PlantsFolder}/{entry.id}/{entry.id}.fbx";
                if (AssetImporter.GetAtPath(path) is ModelImporter)
                    pending.Add((database, entry, path));
            }
        }
        if (pending.Count == 0) return;

        AssetDatabase.StartAssetEditing();
        try
        {
            foreach (var item in pending)
                ConfigurePlantModel((ModelImporter)AssetImporter.GetAtPath(item.path), item.entry, lit);
        }
        finally
        {
            AssetDatabase.StopAssetEditing();
        }

        int assigned = 0;
        foreach (var item in pending)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(item.path);
            if (model == null) continue;
            item.entry.prefab = model;
            EditorUtility.SetDirty(item.database);
            assigned++;
        }
        AssetDatabase.SaveAssets();
        Debug.Log($"[Vegetation] Assigned {assigned} plant model(s) from {PlantsFolder}.");
    }

    private static void ConfigurePlantModel(ModelImporter importer, VegetationModelEntry entry, Shader lit)
    {
        string folder = Path.GetDirectoryName(importer.assetPath)?.Replace('\\', '/');
        Texture2D baseColor = LoadTexture($"{folder}/Textures/{entry.id} Base Color", false);
        Texture2D normal = LoadTexture($"{folder}/Textures/{entry.id} Normal", true);

        string materialPath = $"{folder}/{entry.id}.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        if (material == null)
        {
            material = new Material(lit) { name = entry.id };
            AssetDatabase.CreateAsset(material, materialPath);
        }
        material.shader = lit;
        material.enableInstancing = true;
        material.SetColor("_BaseColor", Color.white);
        if (baseColor != null) material.SetTexture("_BaseColorMap", baseColor);
        if (normal != null) material.SetTexture("_NormalMap", normal);
        bool doubleSided = entry.category != VegetationCategory.Rock && entry.category != VegetationCategory.Tree &&
                           entry.category != VegetationCategory.DeadTree;
        material.SetFloat("_DoubleSidedEnable", doubleSided ? 1f : 0f);
        material.SetFloat("_Smoothness", 0.15f);
        EditorUtility.SetDirty(material);

        // Decorative instances are drawn from the shared meshes; no animation, colliders or readable copies.
        importer.importAnimation = false;
        importer.animationType = ModelImporterAnimationType.None;
        importer.importCameras = false;
        importer.importLights = false;
        importer.importBlendShapes = false;
        importer.addCollider = false;
        importer.isReadable = false;
        importer.meshCompression = ModelImporterMeshCompression.Medium;
        importer.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
        importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
        foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(importer.assetPath))
            if (asset is Material embedded)
                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(embedded), material);
        importer.SaveAndReimport();
    }

    private static Texture2D LoadTexture(string pathWithoutExtension, bool normalMap)
    {
        foreach (string extension in new[] { ".jpg", ".png", ".tga" })
        {
            string path = pathWithoutExtension + extension;
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (texture == null) continue;
            if (AssetImporter.GetAtPath(path) is TextureImporter textureImporter)
            {
                bool changed = false;
                if (normalMap && textureImporter.textureType != TextureImporterType.NormalMap)
                {
                    textureImporter.textureType = TextureImporterType.NormalMap;
                    changed = true;
                }
                if (textureImporter.maxTextureSize > 1024)
                {
                    textureImporter.maxTextureSize = 1024;
                    changed = true;
                }
                if (changed) textureImporter.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
        return null;
    }

    /// <summary>Generates grass assets. When <paramref name="force"/> is false only missing references are filled.</summary>
    public static void Generate(bool force)
    {
        string[] guids = AssetDatabase.FindAssets("t:VegetationDatabase");
        if (guids.Length == 0)
        {
            if (force) Debug.LogWarning("[Vegetation] No Vegetation Database asset found.");
            return;
        }

        Shader shader = Shader.Find(VegetationModelLibrary.ShaderName);
        bool changedAny = false;
        foreach (string guid in guids)
        {
            var database = AssetDatabase.LoadAssetAtPath<VegetationDatabase>(AssetDatabase.GUIDToAssetPath(guid));
            if (database == null) continue;
            database.EnsureDefaults();
            if (database.vegetationShader == null && shader != null)
            {
                database.vegetationShader = shader;
                changedAny = true;
                EditorUtility.SetDirty(database);
            }
            Shader databaseShader = database.vegetationShader != null ? database.vegetationShader : shader;

            foreach (ProceduralGrassEntry entry in database.grass)
            {
                if (entry == null) continue;
                bool missing = entry.mesh == null || entry.lodMesh == null || entry.material == null;
                if (!force && !missing) continue;

                EnsureFolder(OutputFolder);
                ProceduralGrassSettings settings = entry.generator.bladeCount.y > 0
                    ? entry.generator
                    : ProceduralGrassSettings.Default(entry.type);
                entry.generator = settings;

                string name = $"{entry.type} Grass";
                if (force || entry.mesh == null)
                    entry.mesh = SaveMesh(ProceduralGrassMeshGenerator.Generate(settings, name), $"{OutputFolder}/{name}.asset");
                if (force || entry.lodMesh == null)
                    entry.lodMesh = SaveMesh(ProceduralGrassMeshGenerator.Generate(settings, name + " LOD1", true), $"{OutputFolder}/{name} LOD1.asset");
                if ((force || entry.material == null) && databaseShader != null)
                    entry.material = SaveMaterial(databaseShader, $"{OutputFolder}/{name}.mat");

                EditorUtility.SetDirty(database);
                changedAny = true;
            }
        }

        if (!changedAny) return;
        AssetDatabase.SaveAssets();
        if (force) Debug.Log($"[Vegetation] Grass meshes and materials written to {OutputFolder}.");
    }

    private static Mesh SaveMesh(Mesh generated, string path)
    {
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing == null)
        {
            AssetDatabase.CreateAsset(generated, path);
            return generated;
        }
        EditorUtility.CopySerialized(generated, existing);
        existing.name = Path.GetFileNameWithoutExtension(path);
        Object.DestroyImmediate(generated);
        EditorUtility.SetDirty(existing);
        return existing;
    }

    private static Material SaveMaterial(Shader shader, string path)
    {
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        bool created = material == null;
        if (created) material = new Material(shader);
        material.shader = shader;
        material.name = Path.GetFileNameWithoutExtension(path);
        material.enableInstancing = true;
        material.SetFloat("_UseVertexColor", 1f);
        material.SetFloat("_Cull", (float)CullMode.Off);
        material.SetFloat("_AlphaClip", 0f);
        material.SetFloat("_Translucency", 0.2f);
        material.SetColor("_BaseColor", Color.white);
        if (created) AssetDatabase.CreateAsset(material, path);
        else EditorUtility.SetDirty(material);
        return material;
    }

    private static void EnsureFolder(string folder)
    {
        if (AssetDatabase.IsValidFolder(folder)) return;
        string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
        if (!string.IsNullOrEmpty(parent)) EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
    }
}
