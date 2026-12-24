using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Generic component cache/pool for frequently rebuilt UI rows and panels.
/// Callers receive the retained root and a generation stamp, so they can update only a changed row.
/// </summary>
public sealed class UIObjectPool<T> where T : Component
{
    private readonly Stack<T> idle = new Stack<T>();
    private readonly Transform inactiveRoot;

    public int IdleCount => idle.Count;

    public UIObjectPool(Transform inactiveRoot)
    {
        this.inactiveRoot = inactiveRoot;
    }

    public T Acquire(Func<T> create)
    {
        while (idle.Count > 0)
        {
            var item = idle.Pop();
            if (item != null)
            {
                item.gameObject.SetActive(true);
                return item;
            }
        }
        var created = create();
        if (created != null) created.gameObject.SetActive(true);
        return created;
    }

    public void Release(T item)
    {
        if (item == null) return;
        item.gameObject.SetActive(false);
        if (inactiveRoot != null) item.transform.SetParent(inactiveRoot, false);
        idle.Push(item);
    }
}

/// <summary>
/// Centralized UI change counter for event-driven panels that can cheaply check whether their
/// displayed data changed without polling the whole game state.
/// </summary>
public static class UIChangeVersions
{
    public static int City { get; private set; } = 1;
    public static int Army { get; private set; } = 1;
    public static int Economy { get; private set; } = 1;
    public static int Diplomacy { get; private set; } = 1;
    public static int Government { get; private set; } = 1;
    public static int Technology { get; private set; } = 1;
    public static int Culture { get; private set; } = 1;
    public static int Religion { get; private set; } = 1;
    public static int Trade { get; private set; } = 1;
    public static int Space { get; private set; } = 1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        City = Army = Economy = Diplomacy = Government = Technology = Culture = Religion = Trade = Space = 1;
    }

    public static void BumpCity() { unchecked { City++; } }
    public static void BumpArmy() { unchecked { Army++; } }
    public static void BumpEconomy() { unchecked { Economy++; } }
    public static void BumpDiplomacy() { unchecked { Diplomacy++; } }
    public static void BumpGovernment() { unchecked { Government++; } }
    public static void BumpTechnology() { unchecked { Technology++; } }
    public static void BumpCulture() { unchecked { Culture++; } }
    public static void BumpReligion() { unchecked { Religion++; } }
    public static void BumpTrade() { unchecked { Trade++; } }
    public static void BumpSpace() { unchecked { Space++; } }
}
