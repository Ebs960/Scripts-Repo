using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Bakes simplified LOD1/LOD2 prefabs for every authored <see cref="VegetationDatabase"/> model with Unity's
/// mesh LOD generator and assigns them to the slot's <c>lodPrefabs</c>. Output goes to a <c>LODs</c> folder
/// next to each model. Slots that already have LOD prefabs, or whose prefab has a LODGroup, are skipped
/// unless forced from the menu.
/// </summary>
public static class VegetationLodGenerator
{
    /// <summary>Target triangle share of LOD0 for each generated LOD.</summary>
    private static readonly float[] TargetRatios = { 0.3f, 0.08f };
    private const int MaxGeneratedLevels = 8;

    [MenuItem("Tools/Vegetation/Generate Model LODs")]
    public static void GenerateMenu() => Generate(true);

    public static void Generate(bool force)
    {
        string[] guids = AssetDatabase.FindAssets("t:VegetationDatabase");
        int generated = 0;
        foreach (string guid in guids)
        {
            var database = AssetDatabase.LoadAssetAtPath<VegetationDatabase>(AssetDatabase.GUIDToAssetPath(guid));
            if (database == null || database.models == null) continue;
            foreach (VegetationModelEntry entry in database.models)
            {
                if (entry == null || entry.prefab == null || (!force && HasLods(entry))) continue;
                if (entry.prefab.GetComponentInChildren<LODGroup>(true) != null) continue;
                GameObject[] lods = BuildLods(entry);
                if (lods == null || lods.Length == 0) continue;
                entry.lodPrefabs = lods;
                EditorUtility.SetDirty(database);
                generated++;
            }
        }
        if (generated == 0) return;
        AssetDatabase.SaveAssets();
        Debug.Log($"[Vegetation] Generated LOD prefabs for {generated} model slot(s).");
    }

    private static bool HasLods(VegetationModelEntry entry)
    {
        if (entry.lodPrefabs == null || entry.lodPrefabs.Length == 0) return false;
        foreach (GameObject lod in entry.lodPrefabs)
            if (lod == null) return false;
        return true;
    }

    private static GameObject[] BuildLods(VegetationModelEntry entry)
    {
        string sourcePath = AssetDatabase.GetAssetPath(entry.prefab);
        if (string.IsNullOrEmpty(sourcePath)) return null;
        string folder = $"{Path.GetDirectoryName(sourcePath)?.Replace('\\', '/')}/LODs";

        // Mesh data must be CPU-readable while the LODs are extracted.
        var importer = AssetImporter.GetAtPath(sourcePath) as ModelImporter;
        bool restoreReadable = importer != null && !importer.isReadable;
        if (restoreReadable)
        {
            importer.isReadable = true;
            importer.SaveAndReimport();
        }

        var created = new List<Object>();
        try
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath);
            if (prefab == null) return null;
            MeshFilter[] sourceFilters = prefab.GetComponentsInChildren<MeshFilter>(true);
            var lodMeshes = new Dictionary<Mesh, Mesh[]>();
            foreach (MeshFilter filter in sourceFilters)
            {
                Mesh mesh = filter.sharedMesh;
                if (mesh == null || lodMeshes.ContainsKey(mesh)) continue;
                Mesh[] meshes = SimplifyMesh(mesh);
                if (meshes == null) return null;
                lodMeshes[mesh] = meshes;
                created.AddRange(meshes);
            }
            if (lodMeshes.Count == 0) return null;

            int lodCount = int.MaxValue;
            foreach (Mesh[] meshes in lodMeshes.Values)
                lodCount = Mathf.Min(lodCount, meshes.Length);
            if (lodCount == 0) return null;

            EnsureFolder(folder);
            var result = new GameObject[lodCount];
            for (int l = 0; l < lodCount; l++)
            {
                string label = $"{entry.id} LOD{l + 1}";
                var savedMeshes = new Dictionary<Mesh, Mesh>();
                int part = 0;
                foreach (KeyValuePair<Mesh, Mesh[]> pair in lodMeshes)
                {
                    Mesh lodMesh = pair.Value[l];
                    lodMesh.name = part == 0 ? label : $"{label} Part {part}";
                    savedMeshes[pair.Key] = SaveMesh(lodMesh, $"{folder}/{lodMesh.name}.asset");
                    part++;
                }

                GameObject instance = Object.Instantiate(prefab);
                try
                {
                    instance.name = label;
                    foreach (MeshFilter filter in instance.GetComponentsInChildren<MeshFilter>(true))
                        if (filter.sharedMesh != null && savedMeshes.TryGetValue(filter.sharedMesh, out Mesh lodMesh))
                            filter.sharedMesh = lodMesh;
                    result[l] = PrefabUtility.SaveAsPrefabAsset(instance, $"{folder}/{label}.prefab");
                }
                finally
                {
                    Object.DestroyImmediate(instance);
                }
                if (result[l] == null) return null;
            }
            created.Clear();
            return result;
        }
        finally
        {
            foreach (Object unsaved in created)
                if (unsaved != null && !AssetDatabase.Contains(unsaved))
                    Object.DestroyImmediate(unsaved);
            if (restoreReadable)
            {
                importer.isReadable = false;
                importer.SaveAndReimport();
            }
        }
    }

    /// <summary>Returns one compacted mesh per <see cref="TargetRatios"/> entry the generator could reach.</summary>
    private static Mesh[] SimplifyMesh(Mesh source)
    {
        if (!source.isReadable)
        {
            Debug.LogWarning($"[Vegetation] Mesh '{source.name}' is not readable; LODs were not generated.");
            return null;
        }

        Mesh working = Object.Instantiate(source);
        try
        {
            MeshLodUtility.GenerateMeshLods(working, MaxGeneratedLevels);
            int levels = working.lodCount;
            if (levels <= 1) return System.Array.Empty<Mesh>();

            int subMeshCount = working.subMeshCount;
            var levelIndexCounts = new long[levels];
            for (int level = 0; level < levels; level++)
                for (int sub = 0; sub < subMeshCount; sub++)
                    levelIndexCounts[level] += working.GetLod(sub, level).indexCount;
            if (levelIndexCounts[0] <= 0) return System.Array.Empty<Mesh>();

            var chosen = new List<int>();
            foreach (float ratio in TargetRatios)
            {
                int best = -1;
                float bestError = float.MaxValue;
                for (int level = 1; level < levels; level++)
                {
                    float share = levelIndexCounts[level] / (float)levelIndexCounts[0];
                    if (share <= 0f) continue;
                    float error = Mathf.Abs(Mathf.Log(share / ratio));
                    if (error < bestError) { bestError = error; best = level; }
                }
                if (best > 0 && (chosen.Count == 0 || best > chosen[chosen.Count - 1]))
                    chosen.Add(best);
            }

            var result = new Mesh[chosen.Count];
            using (Mesh.MeshDataArray data = Mesh.AcquireReadOnlyMeshData(working))
            {
                int[] indexBuffer = ReadIndices(data[0]);
                for (int i = 0; i < chosen.Count; i++)
                    result[i] = ExtractLevel(working, data[0], indexBuffer, chosen[i]);
            }
            return result;
        }
        finally
        {
            Object.DestroyImmediate(working);
        }
    }

    private static int[] ReadIndices(Mesh.MeshData data)
    {
        if (data.indexFormat == IndexFormat.UInt16)
        {
            var shorts = data.GetIndexData<ushort>();
            var indices = new int[shorts.Length];
            for (int i = 0; i < indices.Length; i++) indices[i] = shorts[i];
            return indices;
        }
        return data.GetIndexData<int>().ToArray();
    }

    private static Mesh ExtractLevel(Mesh source, Mesh.MeshData data, int[] indexBuffer, int level)
    {
        int subMeshCount = source.subMeshCount;
        int vertexCount = source.vertexCount;
        var remap = new int[vertexCount];
        for (int i = 0; i < remap.Length; i++) remap[i] = -1;
        var used = new List<int>();
        var subIndices = new List<int>[subMeshCount];
        var topologies = new MeshTopology[subMeshCount];

        for (int sub = 0; sub < subMeshCount; sub++)
        {
            SubMeshDescriptor descriptor = data.GetSubMesh(sub);
            MeshLodRange range = source.GetLod(sub, level);
            topologies[sub] = descriptor.topology;
            int count = (int)range.indexCount;
            var list = new List<int>(count);
            int start = descriptor.indexStart + (int)range.indexStart;
            int end = Mathf.Min(indexBuffer.Length, start + count);
            for (int i = start; i < end; i++)
            {
                int vertex = indexBuffer[i] + descriptor.baseVertex;
                if (remap[vertex] < 0)
                {
                    remap[vertex] = used.Count;
                    used.Add(vertex);
                }
                list.Add(remap[vertex]);
            }
            subIndices[sub] = list;
        }

        var mesh = new Mesh
        {
            indexFormat = used.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16,
        };
        mesh.SetVertices(Pick(source.vertices, used));
        if (source.HasVertexAttribute(VertexAttribute.Normal)) mesh.SetNormals(Pick(source.normals, used));
        if (source.HasVertexAttribute(VertexAttribute.Tangent)) mesh.SetTangents(Pick(source.tangents, used));
        if (source.HasVertexAttribute(VertexAttribute.Color)) mesh.SetColors(Pick(source.colors, used));
        var uvs = new List<Vector4>();
        for (int channel = 0; channel < 8; channel++)
        {
            if (!source.HasVertexAttribute(VertexAttribute.TexCoord0 + channel)) continue;
            uvs.Clear();
            source.GetUVs(channel, uvs);
            mesh.SetUVs(channel, Pick(uvs.ToArray(), used));
        }

        mesh.subMeshCount = subMeshCount;
        for (int sub = 0; sub < subMeshCount; sub++)
            mesh.SetIndices(subIndices[sub], topologies[sub], sub, false);
        mesh.RecalculateBounds();
        return mesh;
    }

    private static T[] Pick<T>(T[] source, List<int> used)
    {
        var result = new T[used.Count];
        for (int i = 0; i < result.Length; i++) result[i] = source[used[i]];
        return result;
    }

    private static Mesh SaveMesh(Mesh mesh, string path)
    {
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing == null)
        {
            AssetDatabase.CreateAsset(mesh, path);
            existing = mesh;
        }
        else
        {
            EditorUtility.CopySerialized(mesh, existing);
            existing.name = Path.GetFileNameWithoutExtension(path);
            Object.DestroyImmediate(mesh);
        }
        // Rendered from shared GPU data only; drop the CPU copy in builds.
        var serialized = new SerializedObject(existing);
        SerializedProperty readable = serialized.FindProperty("m_IsReadable");
        if (readable != null)
        {
            readable.boolValue = false;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
        EditorUtility.SetDirty(existing);
        return existing;
    }

    private static void EnsureFolder(string folder)
    {
        if (AssetDatabase.IsValidFolder(folder)) return;
        string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
        if (!string.IsNullOrEmpty(parent)) EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
    }
}
