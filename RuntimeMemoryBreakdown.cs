using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;
using UnityEngine.Profiling;
using System.Reflection;
using Debug = UnityEngine.Debug;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// Startup memory reporter to help diagnose out-of-memory issues.
/// Prints:
/// - OS process memory (working set + private bytes)
/// - Unity total reserved/allocated/mono heap
/// - Breakdown by major Unity object types (textures, render textures, texture arrays, meshes, materials)
/// - Top-N largest textures/arrays by runtime memory size
///
/// Notes:
/// - Heavy-ish (uses Resources.FindObjectsOfTypeAll). Intended for Editor + Development Builds.
/// - This is diagnostics only; it does not change gameplay behavior.
/// </summary>
public sealed class RuntimeMemoryBreakdown : MonoBehaviour
{
#if UNITY_EDITOR
    private const int TopN = 15;

    [MenuItem("Tools/Campaign/Report Runtime Memory", priority = 1650)]
    private static void ReportRuntimeMemory() => Snapshot("Manual", true);

    private static void Snapshot(string label, bool includeObjectBreakdown)
    {
        try
        {
            using var proc = Process.GetCurrentProcess();
            long ws = proc.WorkingSet64;
            long priv = proc.PrivateMemorySize64;

            long totalAlloc = Profiler.GetTotalAllocatedMemoryLong();
            long totalReserved = Profiler.GetTotalReservedMemoryLong();
            long totalUnusedReserved = Profiler.GetTotalUnusedReservedMemoryLong();
            long monoHeap = Profiler.GetMonoHeapSizeLong();
            long monoUsed = Profiler.GetMonoUsedSizeLong();
            long gcTotal = GC.GetTotalMemory(false);

            Debug.Log(
                $"[Memory][{label}] Process: WorkingSet={FormatBytes(ws)} Private={FormatBytes(priv)} | " +
                $"Unity: Alloc={FormatBytes(totalAlloc)} Reserved={FormatBytes(totalReserved)} UnusedReserved={FormatBytes(totalUnusedReserved)} | " +
                $"MonoHeap={FormatBytes(monoHeap)} MonoUsed={FormatBytes(monoUsed)} | GC.GetTotalMemory={FormatBytes(gcTotal)}");

            if (!includeObjectBreakdown) return;

            // Major object type breakdown (log every Texture2DArray to identify what's loaded)
            SummarizeType<Texture2DArray>("Texture2DArray");
            SummarizeType<RenderTexture>("RenderTexture");
            SummarizeType<Texture2D>("Texture2D");
            SummarizeType<Mesh>("Mesh");
            SummarizeType<Material>("Material");

            LogTopNTextures();
            var meshes = Resources.FindObjectsOfTypeAll<Mesh>();
            long triangles = 0;
            foreach (var mesh in meshes)
                for (int sub=0; sub<mesh.subMeshCount; ++sub)
                    if (mesh.GetTopology(sub) == MeshTopology.Triangles) triangles += mesh.GetIndexCount(sub)/3;
            long instanceBytes = 0, instances = 0;
            foreach (var renderer in FindObjectsByType<CampaignVegetationRenderer>(FindObjectsInactive.Include))
                renderer.GpuRenderer?.AddMemoryStats(ref instances,ref instanceBytes);
            Debug.Log($"[Memory] Graphics driver estimate={FormatBytes(Profiler.GetAllocatedMemoryForGraphicsDriver())} | " +
                      $"Draw calls={UnityStats.drawCalls} | Loaded mesh triangles={triangles:N0} | " +
                      $"Vegetation instances={instances:N0}, buffers={FormatBytes(instanceBytes)} | Wrapped skin cache entries={WrappedGhostVisual.CachedSkinCount}");
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[Memory][{label}] Snapshot failed: {ex.Message}");
        }

    }

    private static void SummarizeType<T>(string typeName, bool logEachItem = false) where T : UnityEngine.Object
    {
        var objs = Resources.FindObjectsOfTypeAll<T>();
        long total = 0;
        int count = 0;
        var items = logEachItem ? new List<(string name, string path, string source, long bytes)>() : null;

        foreach (var o in objs)
        {
            if (o == null) continue;

            string assetPath = "";
            string source = "unknown";
#if UNITY_EDITOR
            assetPath = AssetDatabase.GetAssetPath(o);
#endif
            if (!string.IsNullOrEmpty(assetPath))
            {
                if (assetPath.StartsWith("Assets/")) source = "project";
                else if (assetPath.StartsWith("Packages/")) source = "package";
                else source = "other";
            }
            else
            {
                source = "runtime";
            }

            long bytes = Profiler.GetRuntimeMemorySizeLong(o);
            count++;
            total += bytes;

            if (items != null)
                items.Add((o.name ?? "(unnamed)", assetPath, source, bytes));
        }

        Debug.Log($"[Memory] {typeName}: count={count} runtimeMem≈{FormatBytes(total)}");

        if (items != null)
        {
            items.Sort((a, b) => b.bytes.CompareTo(a.bytes));
            foreach (var item in items)
            {
                Debug.Log($"[Memory]   {typeName} '{item.name}' ≈ {FormatBytes(item.bytes)} [{item.source}] {item.path}");
            }
        }
    }

    private static void LogTopNTextures()
    {
        var entries = new List<(string kind, string name, long bytes)>(256);

        void AddObject(UnityEngine.Object o, string kind)
        {
            if (o == null) return;
            long b = Profiler.GetRuntimeMemorySizeLong(o);
            if (b <= 0) return;
            entries.Add((kind, o.name, b));
        }

        // 1) PlanetTextureBaker caches (private static fields) via reflection
        try
        {
            var ptType = typeof(PlanetTextureBaker);
            var f3 = ptType.GetField("_biomeTextureCache", BindingFlags.NonPublic | BindingFlags.Static);
            var f4 = ptType.GetField("_heightTextureCache", BindingFlags.NonPublic | BindingFlags.Static);
            if (f3 != null)
            {
                var dict = f3.GetValue(null) as System.Collections.IDictionary;
                if (dict != null)
                {
                    foreach (System.Collections.DictionaryEntry de in dict)
                        AddObject(de.Value as UnityEngine.Object, "RenderTexture");
                }
            }
            if (f4 != null)
            {
                var dict = f4.GetValue(null) as System.Collections.IDictionary;
                if (dict != null)
                {
                    foreach (System.Collections.DictionaryEntry de in dict)
                        AddObject(de.Value as UnityEngine.Object, "RenderTexture");
                }
            }
        }
        catch { }

        // 2) BiomeVisualDatabase cached surface libraries (private static cache)
        try
        {
            var bvType = typeof(BiomeVisualDatabase);
            var cacheField = bvType.GetField("_surfaceLibraryCacheByDb", BindingFlags.NonPublic | BindingFlags.Static);
            if (cacheField != null)
            {
                var cache = cacheField.GetValue(null) as System.Collections.IDictionary;
                if (cache != null)
                {
                    foreach (System.Collections.DictionaryEntry de in cache)
                    {
                        var cached = de.Value;
                        if (cached == null) continue;
                        // cached is a struct value; use reflection to get 'library'
                        var libField = cached.GetType().GetField("library");
                        if (libField == null) continue;
                        var lib = libField.GetValue(cached) as object;
                        if (lib == null) continue;
                        var libType = lib.GetType();
                        var a = libType.GetField("albedoArray");
                        var n = libType.GetField("normalArray");
                        var m = libType.GetField("maskArray");
                        var e = libType.GetField("emissiveArray");
                        if (a != null) AddObject(a.GetValue(lib) as UnityEngine.Object, "Texture2DArray");
                        if (n != null) AddObject(n.GetValue(lib) as UnityEngine.Object, "Texture2DArray");
                        if (m != null) AddObject(m.GetValue(lib) as UnityEngine.Object, "Texture2DArray");
                        if (e != null) AddObject(e.GetValue(lib) as UnityEngine.Object, "Texture2DArray");
                    }
                }
            }
        }
        catch { }

        // Sort and print top entries (by bytes)
        var top = entries
            .OrderByDescending(e => e.bytes)
            .Take(TopN)
            .ToArray();

        if (top.Length == 0) return;

        Debug.Log("[Memory] Top game textures by runtime memory:");
        for (int i = 0; i < top.Length; i++)
        {
            Debug.Log($"[Memory]  #{i + 1:00} {top[i].kind} '{top[i].name}' ≈ {FormatBytes(top[i].bytes)}");
        }
    }

    private static string FormatBytes(long bytes)
    {
        const double KB = 1024.0;
        const double MB = 1024.0 * 1024.0;
        const double GB = 1024.0 * 1024.0 * 1024.0;

        if (bytes >= GB) return $"{bytes / GB:0.00} GB";
        if (bytes >= MB) return $"{bytes / MB:0.0} MB";
        if (bytes >= KB) return $"{bytes / KB:0.0} KB";
        return $"{bytes} B";
    }
#endif
}

