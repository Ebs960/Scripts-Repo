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
