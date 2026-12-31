using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>How much visual work a unit group currently deserves.</summary>
public enum UnitVisualLodLevel
{
    /// <summary>Close to the camera: everything as authored.</summary>
    Full = 0,
    /// <summary>Medium distance: cheaper skinning, everything else as authored.</summary>
    Reduced = 1,
    /// <summary>Small on screen: cheapest skinning and no skinned shadow casting.</summary>
    Low = 2,
    /// <summary>Outside the view or on a planet that is not being shown: purely visual work stops.</summary>
    Suspended = 3,
}

/// <summary>
/// Per-unit record of what the LOD system changed, so it can always be put back exactly.
/// Only skinned body renderers are touched: static equipment meshes are shared with the
/// equipment pool and mirrored by the map-wrap ghosts, so they stay as authored.
/// </summary>
public sealed class UnitVisualLodState
{
    private static readonly List<SkinnedMeshRenderer> skinnedScratch = new List<SkinnedMeshRenderer>(32);
    private static readonly List<Renderer> rendererScratch = new List<Renderer>(64);

    private readonly List<SkinnedMeshRenderer> skinned = new List<SkinnedMeshRenderer>(8);
    private readonly List<SkinQuality> authoredQuality = new List<SkinQuality>(8);
    private readonly List<ShadowCastingMode> authoredShadows = new List<ShadowCastingMode>(8);
    private bool cacheValid;

    public UnitVisualLodLevel Level { get; private set; } = UnitVisualLodLevel.Full;

    /// <summary>Approximate radius of the whole group around the unit root, for visibility tests.</summary>
    public float BoundsRadius { get; private set; } = 2f;

    /// <summary>True when the renderer set changed and the current level must be applied again.</summary>
    public bool NeedsApply => !cacheValid;

    /// <summary>
    /// Puts every touched renderer back to its authored settings and forgets the renderer set.
    /// Call before the unit's visual hierarchy changes (equipment, armour model, soldiers) and
    /// before anything clones the unit's visuals.
    /// </summary>
    public void RestoreAndInvalidate()
    {
        for (int i = 0; i < skinned.Count; i++)
        {
            var renderer = skinned[i];
            if (renderer == null) continue;
            renderer.quality = authoredQuality[i];
            renderer.shadowCastingMode = authoredShadows[i];
        }
        skinned.Clear();
        authoredQuality.Clear();
        authoredShadows.Clear();
        cacheValid = false;
    }

    private void EnsureCache(Transform root)
    {
        if (cacheValid) return;
        cacheValid = true;

        skinned.Clear();
        authoredQuality.Clear();
        authoredShadows.Clear();
        root.GetComponentsInChildren(true, skinnedScratch);
        for (int i = 0; i < skinnedScratch.Count; i++)
        {
            var renderer = skinnedScratch[i];
            if (renderer == null) continue;
            skinned.Add(renderer);
            authoredQuality.Add(renderer.quality);
            authoredShadows.Add(renderer.shadowCastingMode);
        }
        skinnedScratch.Clear();

        // Radius from every renderer, so vehicles and ships without skinned meshes are sized too.
        Vector3 origin = root.position;
        float radius = 0f;
        root.GetComponentsInChildren(false, rendererScratch);
        for (int i = 0; i < rendererScratch.Count; i++)
        {
            var renderer = rendererScratch[i];
            if (renderer == null || renderer is ParticleSystemRenderer || renderer is TrailRenderer || renderer is LineRenderer) continue;
            Bounds bounds = renderer.bounds;
            float reach = Vector3.Distance(origin, bounds.center) + bounds.extents.magnitude;
            if (reach > radius) radius = reach;
        }
        rendererScratch.Clear();
        BoundsRadius = Mathf.Clamp(radius, 1f, 60f);
    }

    public void Apply(Transform root, UnitVisualLodLevel level)
    {
        EnsureCache(root);
        Level = level;
        for (int i = 0; i < skinned.Count; i++)
        {
            var renderer = skinned[i];
            if (renderer == null) continue;

            SkinQuality authored = authoredQuality[i];
            SkinQuality quality = authored;
            if (level == UnitVisualLodLevel.Reduced)
                quality = authored == SkinQuality.Auto || authored == SkinQuality.Bone4 ? SkinQuality.Bone2 : authored;
            else if (level >= UnitVisualLodLevel.Low)
                quality = SkinQuality.Bone1;
            if (renderer.quality != quality) renderer.quality = quality;

            ShadowCastingMode shadows = level >= UnitVisualLodLevel.Low ? ShadowCastingMode.Off : authoredShadows[i];
            if (renderer.shadowCastingMode != shadows) renderer.shadowCastingMode = shadows;
        }
    }
}

/// <summary>
/// Central, distance-based visual processing for campaign units. One cheap test per unit group
/// each frame decides its level from how large it appears on screen, whether it is inside the
/// camera's view and whether its planet is the one being shown.
///
/// Only presentation is affected. Gameplay state, movement, attack events, death handling and
/// formation positions are never gated on the level: the lead animator that raises gameplay
/// animation events is left untouched, and the extra soldier figures (visual only) are the ones
/// that stop animating while a group cannot be seen.
/// </summary>
[DefaultExecutionOrder(-40)]
public sealed class UnitVisualLodSystem : MonoBehaviour
{
    public static UnitVisualLodSystem Instance { get; private set; }

    [Tooltip("Master switch. When off every unit stays at full detail.")]
    public bool lodEnabled = true;

    [Tooltip("A group at least this large on screen (its radius as a fraction of half the view height) gets full detail.")]
    [Range(0.005f, 0.5f)] public float fullDetailScreenFraction = 0.05f;

    [Tooltip("Below this apparent size a group drops to the lowest on-screen level.")]
    [Range(0.001f, 0.2f)] public float lowDetailScreenFraction = 0.012f;

    [Tooltip("Extra margin (in group radii) around the view before a group counts as off screen.")]
    [Range(1f, 6f)] public float offscreenMargin = 2.5f;

    private static readonly List<BaseUnit> units = new List<BaseUnit>(256);
    private readonly Plane[] frustumPlanes = new Plane[6];
    private Camera viewCamera;
    private int nextCameraLookupFrame;

    /// <summary>Units at each level after the last evaluation, indexed by <see cref="UnitVisualLodLevel"/>.</summary>
    public static readonly int[] LevelCounts = new int[4];
    public static long LevelChanges;
    public static int RegisteredUnitCount => units.Count;
    /// <summary>Every unit whose GameObject is active.</summary>
    public static IReadOnlyList<BaseUnit> Units => units;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        units.Clear();
        Instance = null;
        LevelChanges = 0;
        System.Array.Clear(LevelCounts, 0, LevelCounts.Length);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (Instance != null) return;
        var host = new GameObject("Unit Visual LOD System");
        DontDestroyOnLoad(host);
        host.AddComponent<UnitVisualLodSystem>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    /// <summary>Units register while their GameObject is active; hidden units cost nothing here.</summary>
    public static void Register(BaseUnit unit)
    {
        if (unit == null || unit.visualLodSlot >= 0) return;
        unit.visualLodSlot = units.Count;
        units.Add(unit);
    }

    public static void Unregister(BaseUnit unit)
    {
        if (ReferenceEquals(unit, null)) return;
        int slot = unit.visualLodSlot;
        if (slot < 0 || slot >= units.Count || !ReferenceEquals(units[slot], unit)) { unit.visualLodSlot = -1; return; }

        int last = units.Count - 1;
        var moved = units[last];
        units[slot] = moved;
        if (!ReferenceEquals(moved, null)) moved.visualLodSlot = slot;
        units.RemoveAt(last);
        unit.visualLodSlot = -1;
    }

    private Camera ResolveCamera()
    {
        if (viewCamera != null && viewCamera.isActiveAndEnabled) return viewCamera;
        if (Time.frameCount < nextCameraLookupFrame) return null;
        nextCameraLookupFrame = Time.frameCount + 15;
        viewCamera = Camera.main;
        return viewCamera != null && viewCamera.isActiveAndEnabled ? viewCamera : null;
    }

    private void Update()
    {
        System.Array.Clear(LevelCounts, 0, LevelCounts.Length);
        if (units.Count == 0) return;

        Camera cam = lodEnabled ? ResolveCamera() : null;
        Vector3 cameraPosition = Vector3.zero;
        float sizeScale = 0f;
        bool orthographic = false;
        if (cam != null)
        {
            GeometryUtility.CalculateFrustumPlanes(cam, frustumPlanes);
            cameraPosition = cam.transform.position;
            orthographic = cam.orthographic;
            sizeScale = orthographic
                ? 1f / Mathf.Max(0.01f, cam.orthographicSize)
                : 1f / Mathf.Max(0.01f, Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad));
        }
        int shownPlanet = GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : -1;

        for (int i = units.Count - 1; i >= 0; i--)
        {
            var unit = units[i];
            if (unit == null)
            {
                // Destroyed without unregistering; swap-remove keeps the list dense.
                int last = units.Count - 1;
                units[i] = units[last];
                if (!ReferenceEquals(units[i], null) && i != last) units[i].visualLodSlot = i;
                units.RemoveAt(last);
                continue;
            }

            UnitVisualLodLevel level = UnitVisualLodLevel.Full;
            if (cam != null)
            {
                float radius = unit.VisualLodBoundsRadius;
                Vector3 center = unit.transform.position;
                center.y += radius * 0.5f;
                var map = unit.WrapOwner;
                if (map) center = map.NearestImage(center,cameraPosition);

                if (shownPlanet >= 0 && unit.planetIndex >= 0 && unit.planetIndex != shownPlanet)
                    level = UnitVisualLodLevel.Suspended;
                else if (!SphereTouchesFrustum(center, radius * offscreenMargin) &&
                    (!map || !map.WrapEnabled || (!SphereTouchesFrustum(center + map.transform.TransformVector(Vector3.right * map.MapWidth),radius * offscreenMargin) &&
                    !SphereTouchesFrustum(center - map.transform.TransformVector(Vector3.right * map.MapWidth),radius * offscreenMargin))))
                    level = UnitVisualLodLevel.Suspended;
                else
                {
                    float apparent = orthographic
                        ? radius * sizeScale
                        : radius * sizeScale / Mathf.Max(0.01f, Vector3.Distance(cameraPosition, center));
                    level = apparent >= fullDetailScreenFraction ? UnitVisualLodLevel.Full
                        : apparent >= lowDetailScreenFraction ? UnitVisualLodLevel.Reduced
                        : UnitVisualLodLevel.Low;
                }
            }

            LevelCounts[(int)level]++;
            if (unit.ApplyVisualLod(level)) LevelChanges++;
        }
    }

    private bool SphereTouchesFrustum(Vector3 center, float radius)
    {
        for (int i = 0; i < 6; i++)
            if (frustumPlanes[i].GetDistanceToPoint(center) < -radius) return false;
        return true;
    }
}
