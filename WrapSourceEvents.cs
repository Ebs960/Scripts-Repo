using UnityEngine;

// Static sources need no per-frame polling.
public sealed class WrapSourceEvents : MonoBehaviour
{
    [System.NonSerialized] public HexMapChunkManager owner;
    void OnEnable() { if (owner) owner.NotifyWrapObjectMoved(gameObject); }
    void OnDisable() { if (owner) owner.NotifyWrapObjectMoved(gameObject); }
    void OnTransformChildrenChanged() { if (owner) owner.NotifyWrapObjectMoved(gameObject); }
    void OnDestroy() { if (owner) owner.UnregisterObjectForWrap(gameObject); }
}
