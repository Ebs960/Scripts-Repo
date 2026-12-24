using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Bounded cache for recently viewed planetary rendering resources. It owns no authoritative
/// simulation data: switching planets only changes which visual resources are retained.
/// </summary>
public sealed class PlanetVisualCache
{
    public int Version { get; private set; }
    private readonly int capacity;
    private readonly LinkedList<int> recent = new LinkedList<int>();
    private readonly Dictionary<int, LinkedListNode<int>> nodes = new Dictionary<int, LinkedListNode<int>>();
    private readonly Dictionary<int, Action> releaseCallbacks = new Dictionary<int, Action>();

    public PlanetVisualCache(int capacity = 3)
    {
        this.capacity = Math.Max(1, capacity);
    }

    public int Count => recent.Count;

    public void Touch(int planetIndex)
    {
        Version++;
        if (nodes.TryGetValue(planetIndex, out var node))
        {
            recent.Remove(node);
            recent.AddFirst(node);
            return;
        }
        var first = recent.AddFirst(planetIndex);
        nodes.Add(planetIndex, first);
        while (recent.Count > capacity)
        {
            var old = recent.Last;
            recent.RemoveLast();
            nodes.Remove(old.Value);
            if (releaseCallbacks.TryGetValue(old.Value, out var release))
            {
                releaseCallbacks.Remove(old.Value);
                try { release(); } catch (Exception ex) { Debug.LogWarning($"[PlanetVisualCache] Release failed: {ex.Message}"); }
            }
        }
    }

    public void SetReleaseCallback(int planetIndex, Action release)
    {
        if (planetIndex < 0) return;
        if (release == null) releaseCallbacks.Remove(planetIndex);
        else releaseCallbacks[planetIndex] = release;
    }

    public bool Contains(int planetIndex) => nodes.ContainsKey(planetIndex);

    public void Clear()
    {
        foreach (var pair in releaseCallbacks)
            try { pair.Value(); } catch (Exception ex) { Debug.LogWarning($"[PlanetVisualCache] Release failed: {ex.Message}"); }
        releaseCallbacks.Clear();
        nodes.Clear();
        recent.Clear();
    }
}

/// <summary>
/// Shared cache used by planet rendering systems. Simulation authorities never live here.
/// </summary>
public static class PlanetVisualResourceManager
{
    private static readonly PlanetVisualCache visualCache = new PlanetVisualCache(3);
    public static PlanetVisualCache VisualCache => visualCache;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => visualCache.Clear();

    public static void OnPlanetBecameActive(int planetIndex)
    {
        visualCache.Touch(planetIndex);
    }
}
