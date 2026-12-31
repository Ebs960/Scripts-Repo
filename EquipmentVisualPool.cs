using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Lightweight pooling for equipment visual prefabs.
/// Motivation: equipping/unequipping can cause lots of Instantiate/Destroy churn (GC + spikes) when many units update visuals.
/// </summary>
public static class EquipmentVisualPool
{
    private static readonly Dictionary<int, Stack<GameObject>> _poolByPrefabId = new Dictionary<int, Stack<GameObject>>();
    private static Transform _poolRoot;

    /// <summary>Idle instances kept per prefab; anything beyond this is destroyed on release.</summary>
    public const int MaxIdlePerPrefab = 64;

    /// <summary>Diagnostics for the benchmark report.</summary>
    public static long Reuses, Instantiations, OverflowDestroys;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        _poolByPrefabId.Clear();
        _poolRoot = null;
        Reuses = Instantiations = OverflowDestroys = 0;
    }

    /// <summary>
    /// Makes sure every renderer of an equipment visual is enabled. Pooled instances remember
    /// their renderers, so this does not search the hierarchy each time something is equipped.
    /// </summary>
    public static void EnableRenderers(GameObject instance)
    {
        if (instance == null) return;
        var marker = instance.GetComponent<PooledEquipmentVisual>();
        if (marker != null)
        {
            marker.EnableRenderers();
            return;
        }
        foreach (var renderer in instance.GetComponentsInChildren<Renderer>(true))
            if (renderer != null) { if (!renderer.enabled) renderer.enabled = true; renderer.forceRenderingOff = false; }
    }

    private static Transform PoolRoot
    {
        get
        {
            if (_poolRoot != null) return _poolRoot;
            var go = new GameObject("__EquipmentVisualPool");
            go.hideFlags = HideFlags.DontSave;
            Object.DontDestroyOnLoad(go);
            _poolRoot = go.transform;
            return _poolRoot;
        }
    }

    public static bool IsPooledInstance(GameObject instance)
    {
        if (instance == null) return false;
        return instance.GetComponent<PooledEquipmentVisual>() != null;
    }

    public static GameObject Acquire(GameObject prefab)
    {
        if (prefab == null) return null;
        int prefabId = prefab.GetRuntimeId();

        if (_poolByPrefabId.TryGetValue(prefabId, out var stack))
        {
            while (stack.Count > 0)
            {
                var inst = stack.Pop();
                if (inst == null) continue;

                var marker = inst.GetComponent<PooledEquipmentVisual>();
                if (marker == null)
                {
                    // Not expected; treat as non-pooled.
                    Object.Destroy(inst);
                    continue;
                }

                inst.SetActive(true);
                marker.ResetToAuthoredLocal();
                Reuses++;
                return inst;
            }
        }

        // Create new instance and tag it for pooling.
        var created = Object.Instantiate(prefab);
        var m = created.GetComponent<PooledEquipmentVisual>();
        if (m == null) m = created.AddComponent<PooledEquipmentVisual>();
        m.prefabId = prefabId;
        m.CaptureAuthoredLocal();
        Instantiations++;
        return created;
    }

    public static void Release(GameObject instance)
    {
        if (instance == null) return;

        var marker = instance.GetComponent<PooledEquipmentVisual>();
        if (marker == null)
        {
            // Not a pooled instance; fall back to destroy.
            Object.Destroy(instance);
            return;
        }

        if (!_poolByPrefabId.TryGetValue(marker.prefabId, out var stack))
        {
            stack = new Stack<GameObject>();
            _poolByPrefabId[marker.prefabId] = stack;
        }

        if (stack.Count >= MaxIdlePerPrefab)
        {
            OverflowDestroys++;
            Object.Destroy(instance);
            return;
        }

        // Detach and hide.
        instance.transform.SetParent(PoolRoot, worldPositionStays: false);
        marker.ResetToAuthoredLocal();
        instance.SetActive(false);
        stack.Push(instance);
    }

    /// <summary>
    /// Optional manual cleanup (e.g., for memory stress testing).
    /// </summary>
    public static void ClearAll()
    {
        foreach (var kv in _poolByPrefabId)
        {
            var stack = kv.Value;
            if (stack == null) continue;
            while (stack.Count > 0)
            {
                var go = stack.Pop();
                if (go != null) Object.Destroy(go);
            }
        }
        _poolByPrefabId.Clear();

        if (_poolRoot != null)
        {
            Object.Destroy(_poolRoot.gameObject);
            _poolRoot = null;
        }
    }
}

public static class EquipmentVisualAttachment
{
    public static void Attach(Transform item, Transform holder, EquipmentType type, UnitAnimationProfile pose = null)
    {
        item.SetParent(holder, false);

        if (pose != null && pose.overrideWeaponPose)
        {
            item.SetLocalPositionAndRotation(pose.weaponLocalPosition, Quaternion.Euler(pose.weaponLocalEulerAngles));
            return;
        }

        var gripName = type == EquipmentType.Weapon ? "Grip_R" : type == EquipmentType.Shield ? "Grip_L" : null;
        var grip = gripName != null ? item.Find(gripName) : null;
        if (grip == null)
        {
            item.localPosition = Vector3.zero;
            return;
        }

        var rotation = Quaternion.Inverse(grip.localRotation);
        var offset = rotation * Vector3.Scale(item.localScale, grip.localPosition);
        item.SetLocalPositionAndRotation(-offset, rotation);
    }
}

/// <summary>
/// Marker component that stores the prefab-authored local transform so pooled equipment visuals can be reset cleanly.
/// </summary>
public sealed class PooledEquipmentVisual : MonoBehaviour
{
    [HideInInspector] public int prefabId;

    private Vector3 _authoredLocalPosition;
    private Quaternion _authoredLocalRotation;
    private Vector3 _authoredLocalScale;
    private bool _captured;
    private Renderer[] _renderers;

    public void EnableRenderers()
    {
        if (_renderers == null) _renderers = GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < _renderers.Length; i++)
        {
            var renderer = _renderers[i];
            if (renderer != null && !renderer.enabled) renderer.enabled = true;
        }
    }

    public void CaptureAuthoredLocal()
    {
        _authoredLocalPosition = transform.localPosition;
        _authoredLocalRotation = transform.localRotation;
        _authoredLocalScale = transform.localScale;
        _captured = true;
    }

    public void ResetToAuthoredLocal()
    {
        if (!_captured) CaptureAuthoredLocal();
        transform.localPosition = _authoredLocalPosition;
        transform.localRotation = _authoredLocalRotation;
        transform.localScale = _authoredLocalScale;
    }
}

