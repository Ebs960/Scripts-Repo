using System.Collections.Generic;
using UnityEngine;

public enum FormationType
{
    Square,     // Grid rows and columns (default, soldiers on tile)
    Wedge       // V-shape, leader at front
}

[System.Serializable]
public struct SoldierVariant
{
    [Tooltip("Model prefab for this soldier variant")]
    public GameObject modelPrefab;
    [Tooltip("Relative spawn weight (higher = more common). Default 1.")]
    [Range(0.01f, 10f)]
    public float weight;
}

/// <summary>
/// Manages the multi-soldier visual representation of a single gameplay unit.
/// Spawns N soldier figures picked randomly from variant prefabs, arranges them
/// in a configurable formation, forwards animations and equipment, and removes
/// figures as the unit loses health (Civ-style visual attrition).
/// 
/// Attach to the root unit prefab. Populated at runtime by BaseUnit after Initialize.
/// </summary>
public class SoldierGroup : MonoBehaviour
{
    // --- Runtime state ---
    private List<SoldierInstance> soldiers = new List<SoldierInstance>();
    private int targetSoldierCount;
    private FormationType formation;
    private float spacing;
    private float modelRadius; // measured from lead model's renderer bounds
    private int visibleCount; // how many soldiers are currently shown (HP-based)
    private System.Random variantRng;

    /// <summary>Per-soldier bookkeeping.</summary>
    private class SoldierInstance
    {
        public GameObject root;       // instantiated variant GO
        public UnitAnimationDriver animation;
        public UnitAnimationRigBinding rig;
        public UnitAnimationRigBinding baseRig;
        public Animator baseLeadAnimator;
        public UnitVisualModelController visualModelController;
        public GameObject armorModelPrefab;
        public CultureGroup? equipmentVisualCulture;
        public EquipmentData[] currentEquipment;
        public int lifeRevision;
        public BaseUnit member;       // whose soldier this is, in an army of several units
        public Vector3 place;         // in the formation, world units around the leader
        public float restYaw, marchYaw;
        public Vector3 at, speed;     // where he stands in the world and how fast he goes
        public float yaw, spin, lag;  // lag: seconds he hangs behind his place in the formation
        public bool walking;

        // Cached for visual suspension and equipment distribution
        public Animator[] animators;
        public AnimatorCullingMode[] authoredCulling;
        public Transform[] attachmentRoots;
        public bool isAlive = true;   // false after visual attrition "kills" it

        // Equipment holders found on this variant (matched by name)
        public Transform weaponHolder;
        public Transform projectileWeaponHolder;
        public Transform shieldHolder;
        public Transform miscHolder;
        public Transform baseWeaponHolder;
        public Transform baseProjectileWeaponHolder;
        public Transform baseShieldHolder;
        public Transform baseMiscHolder;

        // Equipment visual instances (so we can clean them up)
        public Dictionary<string, GameObject> equipmentObjects = new Dictionary<string, GameObject>();
    }

    /// <summary>Number of currently alive (visible) soldiers.</summary>
    public int VisibleCount => visibleCount;

    /// <summary>Total soldiers spawned (including dead ones).</summary>
    public int TotalCount => soldiers.Count;

    // -----------------------------------------------------------------
    // Initialization
    // -----------------------------------------------------------------

    /// <summary>
    /// Spawn soldier figures and arrange them in formation.
    /// Call once after the unit GameObject is placed in the world.
    /// </summary>
    /// <param name="count">Total soldiers to display (including the lead model on the root prefab).</param>
    /// <param name="variants">Model variant pool. If null/empty, additional soldiers duplicate the root model's visual child.</param>
    /// <param name="formationType">Formation layout.</param>
    /// <param name="formationSpacing">Distance between soldiers (world units).</param>
    /// <param name="seed">Random seed for reproducible variant picks.</param>
    public void Initialize(int count, SoldierVariant[] variants, FormationType formationType, float formationSpacing, int seed = 0)
    {
        targetSoldierCount = Mathf.Max(1, count);
        formation = formationType;
        variantRng = new System.Random(seed != 0 ? seed : gameObject.GetRuntimeId());

        // Measure the lead model once for downstream layout/visual logic.
        modelRadius = MeasureModelRadius();
        // formationSpacing is authored in world units on the unit data assets.
        spacing = Mathf.Max(0.15f, formationSpacing);

        // Additional soldiers beyond the lead (the root prefab model is soldier #1)
        int extras = targetSoldierCount - 1;
        if (extras <= 0)
        {
            visibleCount = 1;
            return;
        }

        GameObject fallbackSource = null;
        float totalWeight = 0f;
        bool useVariants = variants != null && variants.Length > 0;

        if (useVariants)
        {
            foreach (var v in variants)
            {
                if (v.modelPrefab != null)
                    totalWeight += Mathf.Max(0.01f, v.weight);
            }

            useVariants = totalWeight > 0f;
        }

        if (!useVariants)
        {
            fallbackSource = FindFallbackVisualSource();
            if (fallbackSource == null)
            {
                visibleCount = 1;
                return;
            }
        }

        // When the fallback source is the root gameObject itself, clone it once
        // up-front as a clean template so that subsequent iterations don't pick up
        // previously spawned extras (which causes cascading duplication).
        GameObject fallbackTemplate = null;
        if (!useVariants && fallbackSource == gameObject)
        {
            var staging = new GameObject("Inactive formation staging");
            staging.SetActive(false);
            fallbackTemplate = Instantiate(gameObject, staging.transform);
            fallbackTemplate.transform.localScale = Vector3.one;
            SanitizeFallbackClone(fallbackTemplate);
        }

        for (int i = 0; i < extras; i++)
        {
            GameObject instance;
            if (useVariants)
            {
                instance = CreateVariantInstance(PickVariant(variants, totalWeight));
            }
            else if (fallbackTemplate != null)
            {
                instance = Instantiate(fallbackTemplate, transform);
                instance.SetActive(true);
            }
            else
            {
                instance = CreateFallbackInstance(fallbackSource);
            }
            if (instance == null) continue;

            AddSoldier(instance, null);
        }

        // Clean up the one-time fallback template if we created one
        if (fallbackTemplate != null)
            Destroy(fallbackTemplate.transform.parent.gameObject);

        visibleCount = targetSoldierCount;
        ArrangeFormation();
        if (visualSuspended)
            foreach (var soldier in soldiers) ApplyAnimationCulling(soldier);
    }

    /// <summary>Takes a finished model into the formation. Nobody else's soldiers carry a member.</summary>
    private SoldierInstance AddSoldier(GameObject instance, BaseUnit member)
    {
        instance.name = $"Soldier_{soldiers.Count + 2}";

        var rig = UnitAnimationRigBinding.Find(instance);
        var animation = new UnitAnimationDriver(instance, allLegacy: true);
        // Each attachment point is located once and used for both the current and base holders.
        Transform weaponHolder = rig != null && rig.weaponHolder != null ? rig.weaponHolder : FindHolderByName(instance.transform, "WeaponHolder", "Weapon Holder", "weaponHolder");
        Transform projectileHolder = rig != null && rig.projectileWeaponHolder != null ? rig.projectileWeaponHolder : FindHolderByName(instance.transform, "ProjectileWeaponHolder", "Projectile Weapon Holder", "projectileWeaponHolder");
        Transform shieldHolder = rig != null && rig.shieldHolder != null ? rig.shieldHolder : FindHolderByName(instance.transform, "ShieldHolder", "Shield Holder", "shieldHolder");
        Transform miscHolder = rig != null && rig.miscHolder != null ? rig.miscHolder : FindHolderByName(instance.transform, "MiscHolder", "Misc Holder", "miscHolder");
        var si = new SoldierInstance
        {
            root = instance,
            member = member,
            animation = animation,
            rig = rig,
            baseRig = rig,
            baseLeadAnimator = animation.Lead,
            visualModelController = instance.GetComponent<UnitVisualModelController>(),
            weaponHolder = weaponHolder,
            projectileWeaponHolder = projectileHolder,
            shieldHolder = shieldHolder,
            miscHolder = miscHolder,
            baseWeaponHolder = weaponHolder,
            baseProjectileWeaponHolder = projectileHolder,
            baseShieldHolder = shieldHolder,
            baseMiscHolder = miscHolder
        };

        si.lag = Mathf.Lerp(0.07f, 0.13f, (float)variantRng.NextDouble());

        // Disable root motion on additional soldier animators
        foreach (var animator in instance.GetComponentsInChildren<Animator>(true)) animator.applyRootMotion = false;

        soldiers.Add(si);
        return si;
    }

    // -----------------------------------------------------------------
    // Formations of the campaign map (see CampaignTroops)
    // -----------------------------------------------------------------

    /// <summary>One unit of the army and how many of its people are shown.</summary>
    public struct Squad
    {
        public BaseUnit unit;
        public int figures;
        public float size;
    }

    private BaseUnit leader;      // set while the figures stand for a whole campaign army or herd
    private bool herd, walks;
    private float alertUntil, nextGroundCheck;
    private Vector3 groundedAt;

    /// <summary>Replaces everybody by the people of these units. The leader's own model is the first of his squad.</summary>
    public void Muster(BaseUnit leadUnit, List<Squad> squads)
    {
        Cleanup();
        leader = leadUnit;
        herd = CampaignTroops.IsHerd(leadUnit);
        walks = CampaignTroops.Walks(leadUnit);
        variantRng = new System.Random(leadUnit.gameObject.GetRuntimeId());
        targetSoldierCount = 0;

        var sizes = new List<Vector2>();
        var shown = new List<Squad>();
        var staging = new GameObject("Inactive soldier staging");
        staging.SetActive(false);
        foreach (var squad in squads)
        {
            bool own = squad.unit == leadUnit;
            GameObject model = squad.figures > (own ? 1 : 0) ? CampaignTroops.ModelOf(squad.unit) : null;
            int extras = model == null ? 0 : squad.figures - (own ? 1 : 0);
            if (!own && extras == 0) continue;
            GameObject first = null;
            for (int i = 0; i < extras; i++)
            {
                var figure = Instantiate(model, staging.transform);
                BattleUnitVisualFactory.SanitizeVisualClone(figure, stripGameplay: true);
                figure.transform.SetParent(transform, false);
                figure.transform.localPosition = Vector3.zero;
                figure.transform.localRotation = Quaternion.identity;
                float size = squad.size * (herd ? Young() : CampaignTroops.IsCrowd(squad.unit) ? 0.9f + 0.17f * (float)variantRng.NextDouble() : 0.96f + 0.08f * (float)variantRng.NextDouble());
                Vector3 made = model.transform.lossyScale, parent = transform.lossyScale;
                figure.transform.localScale = new Vector3(made.x * size / parent.x, made.y * size / parent.y, made.z * size / parent.z);
                figure.SetActive(true);
                var soldier = AddSoldier(figure, squad.unit);
                bool crowd = CampaignTroops.IsCrowd(squad.unit);
                soldier.restYaw = ((float)variantRng.NextDouble() * 2f - 1f) * (herd ? 130f : crowd ? 50f : 5f);
                if (herd || crowd) soldier.lag = Mathf.Lerp(0.09f, 0.26f, (float)variantRng.NextDouble());
                soldier.marchYaw = soldier.restYaw * (herd ? 0.1f : crowd ? 0.25f : 1f);
                figure.transform.localRotation = Quaternion.Euler(0f, soldier.restYaw, 0f);
                foreach (var animator in figure.GetComponentsInChildren<Animator>(true))
                {
                    animator.updateMode = AnimatorUpdateMode.Normal;
                    if (!animator.isActiveAndEnabled || animator.runtimeAnimatorController == null) continue;
                    animator.Update(0f); // nobody moves in step with his neighbor
                    animator.Play(animator.GetCurrentAnimatorStateInfo(0).fullPathHash, 0, (float)variantRng.NextDouble());
                }
                if (first == null) first = figure;
            }
            var counted = squad;
            counted.figures = extras + (own ? 1 : 0);
            shown.Add(counted);
            sizes.Add(CampaignTroops.SpaceOf(squad.unit, first));
            targetSoldierCount += counted.figures;
        }
        Destroy(staging);

        var places = CampaignTroops.Places(shown, sizes, TileRadius() * 0.66f, variantRng);
        for (int i = 0; i < soldiers.Count; i++) soldiers[i].place = places[i + 1]; // the first place is the leader's own
        visibleCount = targetSoldierCount;
        nextGroundCheck = 0f;
        StandOnGround();
        leadUnit.SyncSoldiers(this);
        if (walks)
            foreach (var soldier in soldiers) { soldier.animation.SetBool(Walking, false); soldier.animation.SetBool(UnitAnimationDriver.Idle, true); }
        if (visualSuspended)
            foreach (var soldier in soldiers) ApplyAnimationCulling(soldier);

        float Young()
        {
            double roll = variantRng.NextDouble();
            return roll < 0.2 ? 0.62f : 0.86f + 0.2f * (float)variantRng.NextDouble();
        }
    }

    /// <summary>The whole herd looks where its leader looks for a while.</summary>
    public void Alert(float seconds) => alertUntil = Time.time + seconds;

    private HexMapChunkManager Map() => (TileSystem.GetForPlanet(leader.planetIndex) ?? TileSystem.Instance)?.ResolveTerrainRenderer();

    private float TileRadius()
    {
        var map = Map();
        return map != null ? map.VegetationHexRadius : 3.9f;
    }

    private static readonly int Walking = Animator.StringToHash("IsWalking");
    private const float MarchSpeed = 5f; // times the scale of the map: the pace of UnitMovementController
    private float formationYaw, formationSpin, seenYaw, nextReform;
    private bool settled, stoodTogether;

    // Puts everybody on his place at once.
    private void StandOnGround()
    {
        groundedAt = transform.position;
        formationYaw = seenYaw = transform.eulerAngles.y;
        formationSpin = 0f;
        settled = false;
        var ground = Ground(out float under);
        foreach (var soldier in soldiers)
        {
            if (soldier.root == null) continue;
            soldier.at = Target(soldier, ground, under);
            soldier.speed = Vector3.zero;
            soldier.yaw = seenYaw + soldier.restYaw;
            soldier.spin = 0f;
            Show(soldier);
        }
    }

    // The map under the army, or null when it does not walk on it.
    private HexMapChunkManager Ground(out float under)
    {
        under = 0f;
        var map = walks && leader.currentLayer == TileLayer.Surface ? Map() : null;
        return map != null && map.TryGetGround(groundedAt, out under) ? map : null;
    }

    private Vector3 Target(SoldierInstance soldier, HexMapChunkManager ground, float under)
    {
        Vector3 spot = groundedAt + Quaternion.Euler(0f, formationYaw, 0f) * soldier.place;
        spot.y = Height(spot, ground, under);
        return spot;
    }

    // Every figure follows the ground under its own feet.
    private float Height(Vector3 spot, HexMapChunkManager ground, float under) =>
        ground != null && ground.TryGetGround(spot, out float height) ? groundedAt.y + Mathf.Clamp(height - under, -1.1f, 1.1f) : groundedAt.y;

    private void Show(SoldierInstance soldier)
    {
        soldier.root.transform.localPosition = transform.InverseTransformPoint(soldier.at);
        soldier.root.transform.rotation = Quaternion.Euler(0f, soldier.yaw, 0f);
    }

    /// <summary>
    /// Everybody walks to his own place behind the leader: he sets off a moment later, looks where he goes and stops when he is
    /// there. When the leader turns off, the places are dealt out anew, so that nobody has to run round the whole army.
    /// </summary>
    private void Follow()
    {
        if (soldiers.Count == 0) return;
        float dt = Mathf.Min(Time.deltaTime, 0.05f), yaw = transform.eulerAngles.y;
        if (dt <= 0f) return;
        Vector3 step = transform.position - groundedAt;
        bool moved = step.sqrMagnitude > 1e-6f || Mathf.Abs(Mathf.DeltaAngle(yaw, seenYaw)) > 0.05f, together = moved || Time.time < alertUntil;
        if (moved || together != stoodTogether) settled = false;
        bool look = Time.time >= nextGroundCheck; // the ground itself can change under a standing army
        if (settled && !look) return;
        if (look) nextGroundCheck = Time.time + 1.7f;
        stoodTogether = together;
        groundedAt = transform.position;
        seenYaw = yaw;

        float reach = TileRadius();
        // Set down elsewhere, or seen on the other side of the round world: they are all there at once.
        if (step.x * step.x + step.z * step.z > reach * reach * 0.8f)
            foreach (var soldier in soldiers) soldier.at += step;

        if (Mathf.Abs(Mathf.DeltaAngle(formationYaw, yaw)) > 38f && Time.time >= nextReform)
        {
            nextReform = Time.time + 0.18f;
            formationYaw = yaw;
            formationSpin = 0f;
            Reform();
        }
        else formationYaw = Mathf.SmoothDampAngle(formationYaw, yaw, ref formationSpin, 0.5f, 200f, dt);

        var ground = Ground(out float under);
        float march = MarchSpeed * GameManager.MapPhysicalScale;
        bool still = !moved && Mathf.Abs(Mathf.DeltaAngle(formationYaw, yaw)) < 0.3f;
        foreach (var soldier in soldiers)
        {
            if (soldier.root == null) continue;
            Vector3 target = groundedAt + Quaternion.Euler(0f, formationYaw, 0f) * soldier.place;
            target.y = soldier.at.y;
            if (!soldier.isAlive) { soldier.at = target; continue; }
            soldier.at = Vector3.SmoothDamp(soldier.at, target, ref soldier.speed, moved ? soldier.lag : soldier.lag + 0.12f, march * (moved ? 1.5f : 0.75f), dt);
            soldier.at.y = Height(soldier.at, ground, under);
            soldier.speed.y = 0f;
            float pace = soldier.speed.magnitude;
            bool walking = pace > march * (soldier.walking ? 0.05f : 0.12f);
            if (walks && walking != soldier.walking)
            {
                soldier.animation.SetBool(Walking, walking);
                soldier.animation.SetBool(UnitAnimationDriver.Idle, !walking);
            }
            soldier.walking = walking;
            float wanted = walking && walks ? Mathf.Atan2(soldier.speed.x, soldier.speed.z) * Mathf.Rad2Deg + soldier.marchYaw * 0.5f : yaw + (together ? soldier.marchYaw : soldier.restYaw);
            soldier.yaw = Mathf.SmoothDampAngle(soldier.yaw, wanted, ref soldier.spin, walking ? 0.14f : together ? 0.22f : 0.55f, walking ? 420f : 200f, dt);
            if (walking || Mathf.Abs(Mathf.DeltaAngle(soldier.yaw, wanted)) > 0.4f || (target - soldier.at).sqrMagnitude > 0.0025f) still = false;
            Show(soldier);
        }
        settled = still;
    }

    // Soldiers of one unit are alike, so whoever is nearest takes a place. Changing pairs until nobody gains is enough for so few.
    private void Reform()
    {
        Quaternion turn = Quaternion.Euler(0f, formationYaw, 0f);
        float Way(SoldierInstance soldier, Vector3 place)
        {
            Vector3 way = groundedAt + turn * place - soldier.at;
            return way.x * way.x + way.z * way.z;
        }
        for (int round = 0; round < 4; round++)
        {
            bool changed = false;
            for (int i = 0; i < soldiers.Count; i++)
                for (int j = i + 1; j < soldiers.Count; j++)
                {
                    SoldierInstance a = soldiers[i], b = soldiers[j];
                    if (a.member != b.member || Way(a, b.place) + Way(b, a.place) >= Way(a, a.place) + Way(b, b.place) - 0.01f) continue;
                    (a.place, b.place) = (b.place, a.place);
                    changed = true;
                }
            if (!changed) break;
        }
    }

    // -----------------------------------------------------------------
    // Visual suspension (driven by UnitVisualLodSystem)
    // -----------------------------------------------------------------

    private bool visualSuspended;

    /// <summary>
    /// While suspended the extra soldier figures stop animating when they are not rendered and
    /// their per-frame animation bookkeeping is skipped. The figures are presentation only: the
    /// lead model, which raises gameplay animation events, is never affected.
    /// </summary>
    internal void SetVisualSuspended(bool suspended)
    {
        if (visualSuspended == suspended) return;
        visualSuspended = suspended;
        foreach (var soldier in soldiers) ApplyAnimationCulling(soldier);
    }

    private void ApplyAnimationCulling(SoldierInstance soldier)
    {
        if (soldier.root == null) return;
        if (soldier.animators == null)
        {
            if (!visualSuspended) return; // nothing was changed, nothing to restore
            soldier.animators = soldier.root.GetComponentsInChildren<Animator>(true);
            soldier.authoredCulling = new AnimatorCullingMode[soldier.animators.Length];
            for (int i = 0; i < soldier.animators.Length; i++)
                if (soldier.animators[i] != null) soldier.authoredCulling[i] = soldier.animators[i].cullingMode;
        }

        for (int i = 0; i < soldier.animators.Length; i++)
        {
            var animator = soldier.animators[i];
            if (animator == null) continue;
            if (visualSuspended)
                animator.cullingMode = AnimatorCullingMode.CullCompletely;
            else if (animator.cullingMode == AnimatorCullingMode.CullCompletely)
                // Only undo our own change; a mode set by another system meanwhile is kept.
                animator.cullingMode = soldier.authoredCulling[i];
        }

        if (!visualSuspended)
        {
            soldier.animators = null;
            soldier.authoredCulling = null;
        }
    }

    private void RestoreAnimationCulling(SoldierInstance soldier)
    {
        if (soldier.animators == null) return;
        for (int i = 0; i < soldier.animators.Length; i++)
        {
            var animator = soldier.animators[i];
            if (animator != null && animator.cullingMode == AnimatorCullingMode.CullCompletely)
                animator.cullingMode = soldier.authoredCulling[i];
        }
        soldier.animators = null;
        soldier.authoredCulling = null;
    }

    private GameObject FindFallbackVisualSource()
    {
        var rig = UnitAnimationRigBinding.Find(gameObject);
        if (rig != null)
            return rig.visualRoot != null && rig.transform.IsChildOf(rig.visualRoot.transform) ? rig.visualRoot : gameObject;
        Animator leadAnimator = UnitAnimationDriver.FindLegacyAnimator(gameObject);
        if (leadAnimator != null)
            return leadAnimator.gameObject;

        for (int i = 0; i < transform.childCount; i++)
        {
            Transform child = transform.GetChild(i);
            if (child == null) continue;
            if (child.GetComponentInChildren<Renderer>() != null)
                return child.gameObject;
        }

        return null;
    }

    /// <summary>
    /// Measure the approximate XZ radius of the lead model by combining all renderer bounds.
    /// Returns a sensible default if no renderers are found.
    /// </summary>
    private float MeasureModelRadius()
    {
        Renderer[] renderers = GetComponentsInChildren<Renderer>();
        if (renderers == null || renderers.Length == 0)
            return 0.5f;

        Bounds combined = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
            combined.Encapsulate(renderers[i].bounds);

        // Use the larger of X or Z extents as the radius
        float r = Mathf.Max(combined.extents.x, combined.extents.z);
        return Mathf.Max(0.1f, r);
    }

    private GameObject CreateVariantInstance(GameObject prefab)
    {
        if (prefab == null) return null;
        return Instantiate(prefab, transform);
    }

    private GameObject CreateFallbackInstance(GameObject fallbackSource)
    {
        if (fallbackSource == null) return null;

        var staging = new GameObject("Inactive soldier staging");
        staging.SetActive(false);
        var visual = Instantiate(fallbackSource, staging.transform);
        SanitizeFallbackClone(visual);
        visual.transform.SetParent(transform, false);
        visual.SetActive(true);
        Destroy(staging);
        return visual;
    }

    private void SanitizeFallbackClone(GameObject clone)
    {
        if (clone == null) return;

        foreach (var unit in clone.GetComponentsInChildren<BaseUnit>(true))
        {
            if (unit != null)
                DestroyImmediate(unit);
        }

        foreach (var group in clone.GetComponentsInChildren<SoldierGroup>(true))
        {
            if (group != null)
                DestroyImmediate(group);
        }

        foreach (var relay in clone.GetComponentsInChildren<UnitAnimationEventRelay>(true))
            DestroyImmediate(relay);

        foreach (var collider in clone.GetComponentsInChildren<Collider>(true))
        {
            if (collider != null)
                collider.enabled = false;
        }

        foreach (var body in clone.GetComponentsInChildren<Rigidbody>(true))
        {
            if (body != null)
                body.detectCollisions = false;
        }

        foreach (var label in clone.GetComponentsInChildren<UnitLabel>(true))
        {
            if (label != null)
                DestroyImmediate(label.gameObject);
        }
    }

    // -----------------------------------------------------------------
    // Formation layout
    // -----------------------------------------------------------------

    /// <summary>
    /// Recompute local positions for all additional soldiers based on formation type.
    /// The lead soldier (main prefab model) stays at local origin; extras are offset.
    /// </summary>
    public void ArrangeFormation()
    {
        if (soldiers.Count == 0) return;
        if (leader != null) { settled = false; return; }

        Vector3[] offsets = ComputeFormationOffsets(soldiers.Count, formation, spacing);
        for (int i = 0; i < soldiers.Count; i++)
        {
            if (soldiers[i].root == null) continue;
            soldiers[i].root.transform.localPosition = WorldOffsetToLocal(offsets[i]);
        }
    }

    private Vector3 WorldOffsetToLocal(Vector3 worldOffset)
    {
        Vector3 parentScale = transform.lossyScale;

        float x = Mathf.Approximately(parentScale.x, 0f) ? worldOffset.x : worldOffset.x / parentScale.x;
        float y = Mathf.Approximately(parentScale.y, 0f) ? worldOffset.y : worldOffset.y / parentScale.y;
        float z = Mathf.Approximately(parentScale.z, 0f) ? worldOffset.z : worldOffset.z / parentScale.z;

        return new Vector3(x, y, z);
    }

    private Vector3[] ComputeFormationOffsets(int count, FormationType type, float sp)
    {
        var offsets = new Vector3[count];

        switch (type)
        {
            case FormationType.Square:
            default:
            {
                // Lay the whole unit (leader included) out on a centred grid, give the leader the slot
                // nearest the centre, and shift the grid so that slot sits at the root origin.
                int total = count + 1;
                int cols = Mathf.Max(1, Mathf.CeilToInt(Mathf.Sqrt(total)));
                int rows = Mathf.CeilToInt((float)total / cols);
                var grid = new Vector3[total];
                int leaderSlot = 0;
                float leaderDistance = float.MaxValue;
                for (int i = 0; i < total; i++)
                {
                    int r = i / cols, c = i % cols;
                    int colsThisRow = Mathf.Min(cols, total - r * cols);
                    grid[i] = new Vector3((c - (colsThisRow - 1) * 0.5f) * sp, 0f, -(r - (rows - 1) * 0.5f) * sp);
                    float distance = grid[i].sqrMagnitude;
                    if (distance < leaderDistance - 0.0001f) { leaderDistance = distance; leaderSlot = i; }
                }
                int slot = 0;
                for (int i = 0; i < total && slot < count; i++)
                    if (i != leaderSlot) offsets[slot++] = grid[i] - grid[leaderSlot];
                break;
            }

            case FormationType.Wedge:
                for (int i = 0; i < count; i++)
                {
                    int side = (i % 2 == 0) ? 1 : -1;
                    int row = (i / 2) + 1;
                    offsets[i] = new Vector3(side * row * sp * 0.6f, 0f, -row * sp * 0.8f);
                }
                break;
        }

        return offsets;
    }

    // -----------------------------------------------------------------
    // Animation forwarding
    // -----------------------------------------------------------------

    /// <summary>Forward a trigger to all additional soldier animators (with slight random delay for variety).</summary>
    public void ForwardTrigger(int hash)
    {
        foreach (var soldier in soldiers)
            if (soldier.isAlive) soldier.animation.TriggerLegacy(hash);
    }

    public void ForwardAttack(EquipmentData weapon, bool ranged)
    {
        foreach (var soldier in soldiers)
        {
            if (!soldier.isAlive) continue;
            float delay = .02f + (float)variantRng.NextDouble() * .12f;
            EquipmentData own = weapon;
            bool shoots = ranged;
            if (soldier.member != null && soldier.member != leader)
            {   // everybody fights with what he carries
                shoots = ranged && soldier.member.equippedProjectileWeapon != null;
                own = shoots ? soldier.member.equippedProjectileWeapon : soldier.member.equippedWeapon ?? soldier.member.equippedProjectileWeapon;
            }
            StartCoroutine(DelayedAttack(soldier, own, shoots, soldier.animation.Revision, soldier.lifeRevision, delay));
        }
    }

    private System.Collections.IEnumerator DelayedAttack(SoldierInstance soldier, EquipmentData weapon, bool ranged,
        int revision, int life, float delay)
    {
        yield return new WaitForSeconds(delay);
        if (soldier.root != null && soldier.isAlive && soldier.lifeRevision == life && soldier.animation.Revision == revision)
            soldier.animation.Attack(weapon, ranged);
    }

    public void ForwardBool(int hash, bool value)
    {
        // On the campaign map everybody starts and stops walking when his own feet do, see Follow.
        if (leader != null && walks && (hash == Walking || hash == UnitAnimationDriver.Idle)) return;
        foreach (var soldier in soldiers)
            if (soldier.isAlive) soldier.animation.SetBool(hash, value);
    }

    public void SyncBoolParametersFrom(Animator sourceAnimator)
    {
        if (sourceAnimator == null || sourceAnimator.runtimeAnimatorController == null) return;
        foreach (var parameter in sourceAnimator.parameters)
            if (parameter.type == AnimatorControllerParameterType.Bool)
                ForwardBool(parameter.nameHash, sourceAnimator.GetBool(parameter.nameHash));
    }

    private void LateUpdate()
    {
        // Tick only applies a pending animation-set refresh; it catches up when the group is shown.
        if (visualSuspended) return;
        if (leader != null) Follow();
        for (int i = 0; i < soldiers.Count; i++)
            if (soldiers[i].isAlive) soldiers[i].animation.Tick();
    }

    // -----------------------------------------------------------------
    // Equipment distribution
    // -----------------------------------------------------------------

    /// <summary>
    /// Equip all additional soldiers with the same equipment as the lead unit.
    /// Call this after the lead unit's UpdateEquipmentVisuals().
    /// </summary>
    public void DistributeEquipment(
        EquipmentData weapon,
        EquipmentData projectileWeapon,
        EquipmentData shield,
        EquipmentData armor,
        EquipmentData misc,
        GameObject armorModelPrefab,
        CultureGroup? equipmentVisualCulture,
        BaseUnit wearer = null)
    {
        foreach (var si in soldiers)
        {
            if (si.member != null && si.member != wearer) continue;
            if (!si.isAlive || si.root == null) continue;
            var old = si.currentEquipment;
            if (old != null && old[0] == weapon && old[1] == projectileWeapon && old[2] == shield &&
                old[3] == armor && old[4] == misc && si.armorModelPrefab == armorModelPrefab &&
                si.equipmentVisualCulture == equipmentVisualCulture) continue;
            var equipment = si.currentEquipment ??= new EquipmentData[5];
            equipment[0] = weapon;
            equipment[1] = projectileWeapon;
            equipment[2] = shield;
            equipment[3] = armor;
            equipment[4] = misc;
            si.armorModelPrefab = armorModelPrefab;
            si.equipmentVisualCulture = equipmentVisualCulture;
            si.lifeRevision++;
            si.animation.Configure(projectileWeapon ?? weapon, shield != null);
            ClearSoldierEquipment(si);
            if (si.visualModelController == null && armorModelPrefab != null)
                si.visualModelController = si.root.GetComponent<UnitVisualModelController>() ??
                    si.root.AddComponent<UnitVisualModelController>();
            if (si.visualModelController != null)
            {
                var baseVisualRoot = si.baseRig != null && si.baseRig.visualRoot != null
                    ? si.baseRig.visualRoot.transform
                    : si.root.transform;
                // The controller only reads these the first time it captures the base visual.
                var attachments = si.attachmentRoots ??= new[]
                {
                    si.weaponHolder,
                    si.projectileWeaponHolder,
                    si.shieldHolder,
                    si.miscHolder,
                    si.baseRig != null ? si.baseRig.projectileHandHolder : null,
                    si.baseRig != null ? si.baseRig.backEquipmentHolder : null
                };
                if (!si.visualModelController.IsShowing(armorModelPrefab))
                    RestoreAnimationCulling(si);
                if (si.visualModelController.SetVisualPrefab(armorModelPrefab, baseVisualRoot, attachments))
                {
                    si.rig = si.visualModelController.ActiveBinding ?? si.baseRig;
                    var lead = si.visualModelController.ActiveBinding != null
                        ? si.visualModelController.ActiveBinding.humanoidOrRider
                        : si.baseLeadAnimator;
                    si.animation = new UnitAnimationDriver(
                        si.root,
                        lead,
                        bindingOverride: si.rig,
                        useBindingOverride: true);
                    bool armorModelIsActive = si.visualModelController.ActiveBinding != null;
                    si.weaponHolder = armorModelIsActive
                        ? si.rig.weaponHolder
                        : si.baseWeaponHolder;
                    si.projectileWeaponHolder = armorModelIsActive
                        ? si.rig.projectileWeaponHolder
                        : si.baseProjectileWeaponHolder;
                    si.shieldHolder = armorModelIsActive
                        ? si.rig.shieldHolder
                        : si.baseShieldHolder;
                    si.miscHolder = armorModelIsActive
                        ? si.rig.miscHolder
                        : si.baseMiscHolder;
                    si.animation.Configure(projectileWeapon ?? weapon, shield != null);
                }
            }
            AttachEquipment(si, "weapon", weapon, si.weaponHolder);
            AttachEquipment(si, "projectile", projectileWeapon, si.projectileWeaponHolder);
            AttachEquipment(si, "shield", shield, si.shieldHolder);
            AttachEquipment(si, "misc", misc, si.miscHolder);
            var active = projectileWeapon ?? weapon;
            var profile = si.animation.Resolve(active, shield != null);
            var back = active != null && active.backEquipmentPrefab != null ? active.backEquipmentPrefab : profile?.backEquipmentPrefab;
            if (si.rig != null && si.rig.backEquipmentHolder != null && back != null)
            {
                var item = EquipmentVisualPool.Acquire(back);
                item.transform.SetParent(si.rig.backEquipmentHolder, false);
                si.equipmentObjects["back"] = item;
            }
            if (visualSuspended) ApplyAnimationCulling(si);
        }
    }

    private void AttachEquipment(SoldierInstance si, string slotKey, EquipmentData data, Transform holder)
    {
        if (data == null || holder == null) return;
        var prefab = data.ResolveEquipmentPrefab(si.equipmentVisualCulture);
        if (prefab == null) return;

        GameObject equipObj = Application.isPlaying
            ? EquipmentVisualPool.Acquire(prefab)
            : Instantiate(prefab);

        var profile = (slotKey == "weapon" || slotKey == "projectile") ? si.animation.Resolve(data, si.currentEquipment[2] != null) : null;
        EquipmentVisualAttachment.Attach(equipObj.transform, holder, data.equipmentType, profile);
        EquipmentVisualPool.EnableRenderers(equipObj);

        si.equipmentObjects[slotKey] = equipObj;
    }

    private void ClearSoldierEquipment(SoldierInstance si)
    {
        foreach (var kv in si.equipmentObjects)
        {
            if (kv.Value == null) continue;
#if UNITY_EDITOR
            if (!Application.isPlaying) { DestroyImmediate(kv.Value); continue; }
#endif
            EquipmentVisualPool.Release(kv.Value);
        }
        si.equipmentObjects.Clear();
    }

    // -----------------------------------------------------------------
    // HP-based visual attrition
    // -----------------------------------------------------------------

    /// <summary>
    /// Update which soldiers are visible based on the unit's current health ratio.
    /// Call after any health change. Soldiers "die" back-to-front when HP drops.
    /// </summary>
    public void UpdateAttrition(int currentHealth, int maxHealth, BaseUnit member = null)
    {
        if (soldiers.Count == 0) return;
        if (leader != null)
        {
            ThinOut(member != null ? member : leader, currentHealth, maxHealth);
            return;
        }

        int totalFigures = soldiers.Count + 1; // +1 for lead
        float ratio = maxHealth > 0 ? Mathf.Clamp01((float)currentHealth / maxHealth) : 0f;

        // Map ratio to a figure count (at least 1 while alive, 0 only at death)
        int desired = currentHealth > 0
            ? Mathf.Max(1, Mathf.CeilToInt(ratio * totalFigures))
            : 0;

        // Additional soldiers to keep visible (lead is always index 0, extras start at index 1)
        int extrasDesired = Mathf.Clamp(desired - 1, 0, soldiers.Count); // -1 because lead is separate

        // Kill extras from back to front if we need fewer
        for (int i = soldiers.Count - 1; i >= 0; i--)
        {
            var si = soldiers[i];
            if (si.root == null) continue;

            if (i >= extrasDesired && si.isAlive)
            {
                // This soldier "dies"
                si.isAlive = false;
                si.lifeRevision++;
                si.animation.Play(UnitAnimationAction.Death);
                // Hide after death animation plays
                StartCoroutine(HideAfterDelay(si, si.lifeRevision));
            }
            else if (i < extrasDesired && !si.isAlive)
            {
                // Revive (e.g., healing) — re-enable
                si.isAlive = true;
                si.animation.Revive();
                si.root.SetActive(true);
            }
        }

        visibleCount = desired;
    }

    // Losses of one unit of the army. The others stay as they are.
    private void ThinOut(BaseUnit member, int currentHealth, int maxHealth)
    {
        int figures = 0, before = member == leader ? 1 : 0;
        foreach (var soldier in soldiers) if (soldier.member == member) figures++;
        float ratio = maxHealth > 0 ? Mathf.Clamp01((float)currentHealth / maxHealth) : 0f;
        int standing = currentHealth > 0 ? Mathf.Max(1, Mathf.CeilToInt(ratio * (figures + before))) - before : 0;
        int number = 0;
        foreach (var soldier in soldiers)
        {
            if (soldier.member != member || soldier.root == null) continue;
            bool alive = number++ < standing;
            if (alive == soldier.isAlive) continue;
            soldier.isAlive = alive;
            if (alive)
            {
                soldier.animation.Revive();
                soldier.root.SetActive(true);
                continue;
            }
            soldier.lifeRevision++;
            if (!isActiveAndEnabled) { soldier.root.SetActive(false); continue; }
            soldier.animation.Play(UnitAnimationAction.Death);
            StartCoroutine(HideAfterDelay(soldier, soldier.lifeRevision));
        }
        visibleCount = leader != null && leader.currentHealth > 0 ? 1 : 0;
        foreach (var soldier in soldiers) if (soldier.isAlive) visibleCount++;
    }

    private System.Collections.IEnumerator HideAfterDelay(SoldierInstance soldier, int revision)
    {
        while (BattleAftermath.Waiting) yield return null; // the player is still looking at the battlefield
        yield return new WaitForSeconds(2f);
        if (soldier.root != null && !soldier.isAlive && soldier.lifeRevision == revision) soldier.root.SetActive(false);
    }

    // -----------------------------------------------------------------
    // Cleanup
    // -----------------------------------------------------------------

    /// <summary>Destroy all spawned soldier instances.</summary>
    public void Cleanup()
    {
        foreach (var si in soldiers)
        {
            ClearSoldierEquipment(si);
            if (si.root != null)
            {
#if UNITY_EDITOR
                if (!Application.isPlaying) DestroyImmediate(si.root);
                else
#endif
                Destroy(si.root);
            }
        }
        soldiers.Clear();
        visibleCount = 0;
    }

    private void OnDestroy()
    {
        Cleanup();
    }

    // -----------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------

    private GameObject PickVariant(SoldierVariant[] variants, float totalWeight)
    {
        float roll = (float)variantRng.NextDouble() * totalWeight;
        float cumulative = 0f;
        foreach (var v in variants)
        {
            if (v.modelPrefab == null) continue;
            cumulative += Mathf.Max(0.01f, v.weight);
            if (roll <= cumulative)
                return v.modelPrefab;
        }
        // Fallback: return last valid
        for (int i = variants.Length - 1; i >= 0; i--)
        {
            if (variants[i].modelPrefab != null) return variants[i].modelPrefab;
        }
        return null;
    }

    /// <summary>Find a child transform by attempting several common naming conventions.</summary>
    private static Transform FindHolderByName(Transform root, params string[] names)
    {
        foreach (string name in names)
        {
            var found = FindChildRecursive(root, name);
            if (found != null) return found;
        }
        return null;
    }

    private static Transform FindChildRecursive(Transform parent, string name)
    {
        if (parent.name == name) return parent;
        for (int i = 0; i < parent.childCount; i++)
        {
            var result = FindChildRecursive(parent.GetChild(i), name);
            if (result != null) return result;
        }
        return null;
    }
}
