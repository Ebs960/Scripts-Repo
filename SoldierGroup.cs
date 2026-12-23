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
        public EquipmentData[] currentEquipment;
        public int lifeRevision;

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

            instance.name = $"Soldier_{i + 2}";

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

            // Disable root motion on additional soldier animators
            foreach (var animator in instance.GetComponentsInChildren<Animator>(true)) animator.applyRootMotion = false;

            soldiers.Add(si);
        }

        // Clean up the one-time fallback template if we created one
        if (fallbackTemplate != null)
            Destroy(fallbackTemplate.transform.parent.gameObject);

        visibleCount = targetSoldierCount;
        ArrangeFormation();
        if (visualSuspended)
            foreach (var soldier in soldiers) ApplyAnimationCulling(soldier);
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
                // Grid layout: compute rows/cols to be as square as possible,
                // centered on the leader at origin.
                int total = count + 1; // +1 for the leader at center
                int cols = Mathf.Max(2, Mathf.CeilToInt(Mathf.Sqrt(total)));
                int rows = Mathf.CeilToInt((float)total / cols);
                int slot = 0;
                for (int r = 0; r < rows && slot < count; r++)
                {
                    int colsThisRow = Mathf.Min(cols, total - r * cols);
                    for (int c = 0; c < colsThisRow && slot < count; c++)
                    {
                        // Skip the center slot (leader position)
                        int globalIndex = r * cols + c;
                        float x = (c - (colsThisRow - 1) * 0.5f) * sp;
                        float z = -(r - (rows - 1) * 0.5f) * sp;
                        // Skip the approximate center position (that's the leader)
                        if (r == rows / 2 && c == colsThisRow / 2)
                        {
                            // nudge this soldier to avoid overlapping the leader
                            x += sp * 0.5f;
                        }
                        offsets[slot] = new Vector3(x, 0f, z);
                        slot++;
                    }
                }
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
            StartCoroutine(DelayedAttack(soldier, weapon, ranged, soldier.animation.Revision, soldier.lifeRevision, delay));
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
        GameObject armorModelPrefab)
    {
        foreach (var si in soldiers)
        {
            if (!si.isAlive || si.root == null) continue;
            var old = si.currentEquipment;
            if (old != null && old[0] == weapon && old[1] == projectileWeapon && old[2] == shield &&
                old[3] == armor && old[4] == misc && si.armorModelPrefab == armorModelPrefab) continue;
            var equipment = si.currentEquipment ??= new EquipmentData[5];
            equipment[0] = weapon;
            equipment[1] = projectileWeapon;
            equipment[2] = shield;
            equipment[3] = armor;
            equipment[4] = misc;
            si.armorModelPrefab = armorModelPrefab;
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
        if (data == null || data.equipmentPrefab == null || holder == null) return;

        GameObject equipObj = Application.isPlaying
            ? EquipmentVisualPool.Acquire(data.equipmentPrefab)
            : Instantiate(data.equipmentPrefab);

        Quaternion authoredLocal = equipObj.transform.localRotation;
        equipObj.transform.SetParent(holder, false);
        equipObj.transform.localPosition = Vector3.zero;
        equipObj.transform.localRotation = authoredLocal;

        var profile = (slotKey == "weapon" || slotKey == "projectile") ? si.animation.Resolve(data, si.currentEquipment[2] != null) : null;
        if (profile != null && profile.overrideWeaponPose)
        {
            equipObj.transform.localPosition = profile.weaponLocalPosition;
            equipObj.transform.localRotation = Quaternion.Euler(profile.weaponLocalEulerAngles);
        }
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
    public void UpdateAttrition(int currentHealth, int maxHealth)
    {
        if (soldiers.Count == 0) return;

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

    private System.Collections.IEnumerator HideAfterDelay(SoldierInstance soldier, int revision)
    {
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
