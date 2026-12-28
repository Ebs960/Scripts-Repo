// Assets/Scripts/Managers/ResourceInstance.cs
using UnityEngine;

/// <summary>
/// Attached to each spawned resource node, to track its type, tile index, and planet.
/// </summary>
public class ResourceInstance : MonoBehaviour
{
    [Tooltip("Optional authoring anchor representing the point that touches terrain. This avoids relying on prefab root offsets or helper bounds.")]
    [SerializeField] private Transform groundAnchor;
    [HideInInspector] public ResourceData data;
    [HideInInspector] public int tileIndex;
    [HideInInspector] public int planetIndex;
    private Renderer[] fallbackRenderers;
    private bool[] fallbackRendererStates;
    private bool fallbackVisualsHidden;

    public void SetFallbackVisualVisible(bool visible)
    {
        if (visible != fallbackVisualsHidden) return;

        if (!visible)
        {
            fallbackRenderers = GetComponentsInChildren<Renderer>(true);
            fallbackRendererStates = new bool[fallbackRenderers.Length];
            for (int i = 0; i < fallbackRenderers.Length; i++)
            {
                fallbackRendererStates[i] = fallbackRenderers[i] != null && fallbackRenderers[i].enabled;
                if (fallbackRenderers[i] != null)
                    fallbackRenderers[i].enabled = false;
            }
            fallbackVisualsHidden = true;
            return;
        }

        if (fallbackRenderers != null && fallbackRendererStates != null)
            for (int i = 0; i < fallbackRenderers.Length && i < fallbackRendererStates.Length; i++)
                if (fallbackRenderers[i] != null)
                    fallbackRenderers[i].enabled = fallbackRendererStates[i];

        fallbackRenderers = null;
        fallbackRendererStates = null;
        fallbackVisualsHidden = false;
    }

    public float GroundToSurface(float surfaceY, float visualOffset = 0f)
        => GroundVisual(transform, groundAnchor, surfaceY, visualOffset);

    public static float GroundVisual(Transform root, Transform anchor, float surfaceY, float visualOffset = 0f,
        bool includeInactiveRoot = false)
    {
        float groundY;
        if (anchor != null)
        {
            groundY = anchor.position.y;
        }
        else
        {
            groundY = float.PositiveInfinity;
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(includeInactiveRoot))
            {
                if (renderer == null || !renderer.enabled ||
                    !(renderer is MeshRenderer || renderer is SkinnedMeshRenderer)) continue;
                if (renderer.gameObject.activeInHierarchy)
                {
                    groundY = Mathf.Min(groundY, renderer.bounds.min.y);
                    continue;
                }
                if (!includeInactiveRoot) continue;
                var owner = renderer.transform;
                bool active = true;
                for (var current = owner; current != null && current != root; current = current.parent)
                    if (!current.gameObject.activeSelf) { active = false; break; }
                if (!active) continue;
                var localBounds = renderer.localBounds;
                if (renderer is SkinnedMeshRenderer skinned && skinned.rootBone != null && skinned.rootBone.IsChildOf(root))
                    owner = skinned.rootBone;
                var matrix = owner.localToWorldMatrix;
                var extents = localBounds.extents;
                float verticalExtent = Mathf.Abs(matrix.m10) * extents.x + Mathf.Abs(matrix.m11) * extents.y +
                    Mathf.Abs(matrix.m12) * extents.z;
                groundY = Mathf.Min(groundY, matrix.MultiplyPoint3x4(localBounds.center).y - verticalExtent);
            }

            // Legacy prefabs without an enabled visible mesh retain root-based placement.
            if (float.IsInfinity(groundY)) groundY = root.position.y;
        }

        float correction = surfaceY + visualOffset - groundY;
        root.position += Vector3.up * correction;
        return correction;
    }

    private void Awake()
    {
        // Register with UnitRegistry so TileOccupancyManager can resolve this object by instance ID.
        // Without this, GetOccupantObject() returns null even when the occupancy manager has the ID.
        UnitRegistry.Register(gameObject);
    }

    private void OnDestroy()
    {
        // Unregister to avoid stale references and clean up occupancy
        UnitRegistry.Unregister(gameObject);
        // Resources do not participate in TileOccupancy. No need to clear occupancy here.
    }
}
