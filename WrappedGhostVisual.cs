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
        public Mesh mesh, sourceMesh;
        public int frame = -1, users;
    }
    static readonly Dictionary<SkinnedMeshRenderer,SkinFrame> skinFrames = new();
    readonly List<Part> parts = new List<Part>();
    MaterialPropertyBlock block;

    void Awake() => block = new MaterialPropertyBlock();
    Transform original;
    int children, nextTopologyCheck;
    bool needsRebind;
    Vector3 lastShift;
    readonly List<LODGroup> lodGroups = new();
    readonly List<LOD[]> lodLayouts = new();
    readonly Dictionary<Renderer, int> activeLevels = new();
    readonly List<Renderer> liveRenderers = new();

    public void Bind(Transform root)
    {
        if (!root) return;
        original = root;
        children = root.childCount;
        root.GetComponentsInChildren(true,lodGroups);
        lodLayouts.Clear();
        foreach (var group in lodGroups) lodLayouts.Add(group ? group.GetLODs() : System.Array.Empty<LOD>());
        liveRenderers.Clear();
        root.GetComponentsInChildren(true,liveRenderers);
        foreach (var renderer in liveRenderers)
        {
            if (!renderer) continue;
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

    internal bool HasLevelsOfDetail => lodGroups.Count > 0;

    /// <summary>Moving sources: transforms, baked skins and frustum visibility, every frame.</summary>
    public void Sync(Vector3 shift, Plane[] planes)
    {
        if (!Prepare(false)) return;
        lastShift = shift;
        ResolveLevels(Camera.main);
        foreach (var part in parts)
        {
            if (!IsBound(part)) continue;
            bool show = SourceShown(part);
            if (show && planes != null)
            {
                var bounds = part.source.bounds; bounds.center += shift;
                show = GeometryUtility.TestPlanesAABB(planes,bounds);
            }
            if (show && part.skin && !BakeSkin(part)) continue;
            part.mirror.enabled = show && part.mesh.sharedMesh;
            if (show) CopyState(part, shift, false);
        }
    }

    /// <summary>
    /// Static sources: writes every part's transform once, whether or not it is on screen.
    /// Nothing here depends on the camera, so the copy never needs another sync to appear.
    /// </summary>
    public void SyncStatic(Vector3 shift, Camera camera)
    {
        if (!Prepare(true)) return;
        lastShift = shift;
        foreach (var part in parts)
        {
            if (!IsBound(part)) continue;
            if (part.skin ? !part.skin.sharedMesh || part.skinFrame == null || !BakeSkin(part) : !part.sourceMesh || !part.sourceMesh.sharedMesh)
            {
                part.mirror.enabled = false;
                continue;
            }
            CopyState(part, shift, true);
        }
        RefreshVisibility(camera);
    }

    /// <summary>Camera- and fog-dependent state of a static copy: LOD level and source visibility.</summary>
    public void RefreshVisibility(Camera camera)
    {
        if (!this || !isActiveAndEnabled || !original) return;
        ResolveLevels(camera);
        foreach (var part in parts)
        {
            if (part == null || !part.source || !part.mesh || !part.mirror) continue;
            bool show = SourceShown(part) && part.mesh.sharedMesh;
            if (part.mirror.enabled != show) part.mirror.enabled = show;
        }
    }

    bool Prepare(bool checkTopology)
    {
        if (!this || !isActiveAndEnabled) return false;
        if (!original) { ReleaseParts(); Destroy(gameObject); return false; }
        if (checkTopology || needsRebind || original.childCount != children || Time.frameCount >= nextTopologyCheck)
        {
            nextTopologyCheck = Time.frameCount + 24;
            int count = liveRenderers.Count;
            original.GetComponentsInChildren(true,liveRenderers);
            if (needsRebind || count != liveRenderers.Count || original.childCount != children || parts.Exists(p => !p.source || !p.mirror || !p.mesh))
            {
                needsRebind = false;
                ReleaseParts();
                Bind(original);
            }
        }
        return true;
    }

    bool IsBound(Part part)
    {
        if (part != null && part.source && part.mesh && part.mirror) return true;
        if (part != null && part.mirror) part.mirror.enabled = false;
        needsRebind = true;
        return false;
    }

    bool SourceShown(Part part)
    {
        var src = part.source;
        if (!src.enabled || src.forceRenderingOff || !src.gameObject.activeInHierarchy) return false;
        if (activeLevels.TryGetValue(src,out int level) && level == 0) return false;
        return part.skin ? part.skin.sharedMesh && part.skinFrame != null : part.sourceMesh && part.sourceMesh.sharedMesh;
    }

    // LOD levels are chosen where the copy is drawn, not at the distant source.
    void ResolveLevels(Camera camera)
    {
        activeLevels.Clear();
        for (int layout=0;layout<lodGroups.Count;++layout)
        {
            var group = lodGroups[layout];
            if (!group || !group.enabled || !group.gameObject.activeInHierarchy || !camera || layout >= lodLayouts.Count) continue;
            var lods = lodLayouts[layout];
            Vector3 center = group.transform.TransformPoint(group.localReferencePoint) + lastShift;
            var scale = group.transform.lossyScale;
            float size = group.size * Mathf.Max(Mathf.Abs(scale.x),Mathf.Abs(scale.y),Mathf.Abs(scale.z));
            float height = camera.orthographic ? 2f * camera.orthographicSize :
                2f * Mathf.Max(0.001f,Vector3.Distance(center,camera.transform.position)) * Mathf.Tan(camera.fieldOfView*Mathf.Deg2Rad*0.5f);
            float fraction = size * QualitySettings.lodBias / Mathf.Max(0.001f,height);
            int active = -1;
            for (int i = Mathf.Min(QualitySettings.maximumLODLevel,lods.Length); i < lods.Length; ++i)
                if (fraction >= lods[i].screenRelativeTransitionHeight) { active = i; break; }
            for (int i=0;i<lods.Length;++i)
                foreach (var renderer in lods[i].renderers ?? System.Array.Empty<Renderer>())
                    if (renderer && (!activeLevels.ContainsKey(renderer) || i == active)) activeLevels[renderer] = i == active ? 1 : 0;
        }
    }

    bool BakeSkin(Part part)
    {
        var frame = part.skinFrame;
        if (!frame.mesh)
        {
            frame.mesh = new Mesh { name = "Wrapped skin" };
            frame.mesh.MarkDynamic();
        }
        if (frame.frame != Time.frameCount || frame.sourceMesh != part.skin.sharedMesh)
        {
            try { part.skin.BakeMesh(frame.mesh); }
            catch (MissingReferenceException)
            {
                part.mirror.enabled = false;
                needsRebind = true;
                return false;
            }
            frame.frame = Time.frameCount;
            frame.sourceMesh = part.skin.sharedMesh;
        }
        if (part.mesh.sharedMesh != frame.mesh) part.mesh.sharedMesh = frame.mesh;
        return true;
    }

    void CopyState(Part part, Vector3 shift, bool refreshMaterials)
    {
        var src = part.source;
        if (part.sourceMesh && part.sourceMesh.sharedMesh != part.lastMesh)
        {
            part.lastMesh = part.mesh.sharedMesh = part.sourceMesh.sharedMesh;
            refreshMaterials = true;
        }
        if (refreshMaterials) part.mirror.sharedMaterials = src.sharedMaterials;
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
        if (!ReferenceEquals(part.skin,null)) skinFrames.Remove(part.skin);
    }
    internal void HideMirror()
    {
        gameObject.SetActive(false);
        foreach (var part in parts)
        {
            if (part.skinFrame == null || part.skinFrame.users > 1) continue;
            if (part.mesh) part.mesh.sharedMesh = null;
            if (part.skinFrame.mesh) Destroy(part.skinFrame.mesh);
            part.skinFrame.mesh = null;
            part.skinFrame.frame = -1;
        }
    }
    internal static int CachedSkinCount => skinFrames.Count;
    internal bool HasSource => original;
    void OnDestroy() { foreach (var p in parts) ReleaseSkin(p); }
}
