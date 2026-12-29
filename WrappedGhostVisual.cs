using UnityEngine;
using System.Collections.Generic;

// Renderer-only copies share meshes and materials. No cloned gameplay, colliders or animators.
public sealed class WrappedGhostVisual : MonoBehaviour
{
    sealed class Part
    {
        public Renderer source;
        public MeshFilter mesh;
        public MeshRenderer mirror;
        public SkinnedMeshRenderer skin;
        public Mesh baked;
    }
    readonly List<Part> parts = new List<Part>();
    readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
    Transform original;
    int children;

    public void Bind(Transform root)
    {
        original = root;
        children = root.childCount;
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            var skin = renderer as SkinnedMeshRenderer;
            var sourceMesh = renderer.GetComponent<MeshFilter>();
            if (!skin && (!(renderer is MeshRenderer) || !sourceMesh || !sourceMesh.sharedMesh)) continue;
            var node = new GameObject(renderer.name) { layer = renderer.gameObject.layer };
            node.transform.SetParent(transform, false);
            var part = new Part { source = renderer, skin = skin, mesh = node.AddComponent<MeshFilter>(), mirror = node.AddComponent<MeshRenderer>() };
            if (!skin) part.mesh.sharedMesh = sourceMesh.sharedMesh;
            part.mirror.sharedMaterials = renderer.sharedMaterials;
            part.mirror.shadowCastingMode = renderer.shadowCastingMode;
            part.mirror.receiveShadows = renderer.receiveShadows;
            part.mirror.allowOcclusionWhenDynamic = false;
            parts.Add(part);
        }
    }

    public void Sync(Vector3 shift, Plane[] planes)
    {
        if (!original) return;
        if (original.childCount != children)
        {
            ReleaseParts();
            Bind(original);
        }
        foreach (var part in parts)
        {
            var src = part.source;
            bool show = src && src.enabled && !src.forceRenderingOff && src.gameObject.activeInHierarchy;
            if (show && part.skin)
            {
                var bounds = src.bounds;
                bounds.center += shift;
                show = GeometryUtility.TestPlanesAABB(planes, bounds);
                if (show)
                {
                    if (!part.baked)
                    {
                        part.baked = new Mesh { name = "Wrapped skin" };
                        part.baked.MarkDynamic();
                        part.mesh.sharedMesh = part.baked;
                    }
                    part.skin.BakeMesh(part.baked);
                }
            }
            part.mirror.enabled = show;
            if (!show) continue;
            var t = src.transform;
            var copy = part.mesh.transform;
            copy.SetPositionAndRotation(t.position + shift, t.rotation);
            var scale = t.lossyScale;
            var parent = transform.lossyScale;
            copy.localScale = new Vector3(scale.x / parent.x, scale.y / parent.y, scale.z / parent.z);
            src.GetPropertyBlock(block);
            part.mirror.SetPropertyBlock(block);
        }
    }

    void ReleaseParts()
    {
        foreach (var part in parts)
        {
            if (part.baked) Destroy(part.baked);
            if (part.mirror) { part.mirror.enabled = false; Destroy(part.mirror.gameObject); }
        }
        parts.Clear();
    }
    void OnDestroy() { foreach (var p in parts) if (p.baked) Destroy(p.baked); }
}
