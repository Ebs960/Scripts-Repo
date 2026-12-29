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
        public MeshFilter sourceMesh;
        public Mesh lastMesh;
        public SkinFrame skinFrame;
    }
    sealed class SkinFrame
    {
        public Mesh mesh;
        public int frame = -1, users;
    }
    static readonly Dictionary<SkinnedMeshRenderer,SkinFrame> skinFrames = new();
    readonly List<Part> parts = new List<Part>();
    readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
    Transform original;
    int children, nextTopologyCheck;
    readonly List<Renderer> liveRenderers = new();

    public void Bind(Transform root)
    {
        original = root;
        children = root.childCount;
        liveRenderers.Clear();
        root.GetComponentsInChildren(true,liveRenderers);
        foreach (var renderer in liveRenderers)
        {
            var skin = renderer as SkinnedMeshRenderer;
            var sourceMesh = renderer.GetComponent<MeshFilter>();
            if (!skin && (!(renderer is MeshRenderer) || !sourceMesh || !sourceMesh.sharedMesh)) continue;
            var node = new GameObject(renderer.name) { layer = renderer.gameObject.layer };
            node.transform.SetParent(transform, false);
            var part = new Part { source = renderer, skin = skin, mesh = node.AddComponent<MeshFilter>(), mirror = node.AddComponent<MeshRenderer>() };
            part.sourceMesh = sourceMesh;
            if (!skin) part.lastMesh = part.mesh.sharedMesh = sourceMesh.sharedMesh;
            else
            {
                if (!skinFrames.TryGetValue(skin,out var frame))
                    skinFrames.Add(skin,frame = new SkinFrame());
                frame.users++;
                part.skinFrame = frame;
            }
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
        if (original.childCount != children || Time.frameCount >= nextTopologyCheck)
        {
            nextTopologyCheck = Time.frameCount + 24;
            int count = liveRenderers.Count;
            original.GetComponentsInChildren(true,liveRenderers);
            if (count != liveRenderers.Count || original.childCount != children || parts.Exists(p => !p.source))
            {
                ReleaseParts();
                Bind(original);
            }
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
                    var frame = part.skinFrame;
                    if (!frame.mesh)
                    {
                        frame.mesh = new Mesh { name = "Wrapped skin" };
                        frame.mesh.MarkDynamic();
                    }
                    if (frame.frame != Time.frameCount)
                    {
                        part.skin.BakeMesh(frame.mesh);
                        frame.frame = Time.frameCount;
                    }
                    if (part.mesh.sharedMesh != frame.mesh) part.mesh.sharedMesh = frame.mesh;
                }
            }
            part.mirror.enabled = show;
            if (!show) continue;
            if (part.sourceMesh && part.sourceMesh.sharedMesh != part.lastMesh)
            {
                part.lastMesh = part.mesh.sharedMesh = part.sourceMesh.sharedMesh;
                part.mirror.sharedMaterials = src.sharedMaterials;
            }
            var t = src.transform;
            var copy = part.mesh.transform;
            Vector3 position = t.position + shift;
            if (copy.position != position || copy.rotation != t.rotation) copy.SetPositionAndRotation(position,t.rotation);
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
            ReleaseSkin(part);
            if (part.mirror) { part.mirror.enabled = false; Destroy(part.mirror.gameObject); }
        }
        parts.Clear();
    }
    static void ReleaseSkin(Part part)
    {
        var frame = part.skinFrame;
        if (frame == null || --frame.users > 0) return;
        if (frame.mesh) Destroy(frame.mesh);
        skinFrames.Remove(part.skin);
    }
    void OnDestroy() { foreach (var p in parts) ReleaseSkin(p); }
}
