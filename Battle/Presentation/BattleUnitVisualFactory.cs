using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Builds presentation-only tactical figures from authored unit visuals.</summary>
public static class BattleUnitVisualFactory
{
    // Keeps large formations inside their own hex.
    private const float MaximumFormationRadius = BattleBoardLayout.HexRadius * .7f;
    private static Material attackerRingMaterial;
    private static Material defenderRingMaterial;

    public static void Populate(
        BattleUnitView view,
        BattleUnitState state,
        Transform parent,
        List<GameObject> figures)
    {
        if (view == null || state?.Snapshot == null || parent == null || figures == null)
            return;

        var snapshot = state.Snapshot;
        int count = Mathf.Max(1, snapshot.TacticalFigureCount);
        var campaignUnit = snapshot.SourceUnit;
        // Hidden army members can retain campaign-space rig state. Start with the same clean rig
        // for every member, and apply the equipment from the battle snapshot below.
        var unitPrefab = snapshot.UnitData != null && !string.IsNullOrWhiteSpace(snapshot.UnitData.GetAddressableKey(snapshot.Owner))
            ? snapshot.UnitData.GetPrefab(snapshot.Owner) : null;
        GameObject leadSource = FindLeadVisualSource(unitPrefab);
        bool liveLead = leadSource == null && campaignUnit != null;
        if (liveLead)
        {
            campaignUnit.PrepareVisualsForCloning();
            leadSource = FindLeadVisualSource(campaignUnit.gameObject);
        }
        var armorModelPrefab = snapshot.VisualArmorModelPrefab;
        if (armorModelPrefab != null && !UnitVisualModelController.IsValidVisualPrefab(armorModelPrefab, out var reason))
        {
            Debug.LogError($"Armor visual for '{snapshot.UnitData?.unitName ?? "unit"}' is invalid: {reason}", armorModelPrefab);
            armorModelPrefab = null;
        }
        var random = new System.Random(snapshot.CampaignRuntimeId != 0
            ? snapshot.CampaignRuntimeId
            : state.UnitId);

        var staging = new GameObject("Inactive visual staging");
        staging.SetActive(false);
        // The people of a Band all have models of their own. A trained fighter only shows them how to hold a weapon, and leaves.
        GameObject trained = null;
        bool ownPeople = armorModelPrefab == null && snapshot.UnitData != null && snapshot.UnitData.variantsOnly && PickVariant(snapshot.TacticalSoldierVariants, random) != null;
        if (ownPeople && leadSource != null)
        {
            trained = Object.Instantiate(leadSource, staging.transform);
            trained.transform.localPosition = Vector3.zero;
            trained.transform.localRotation = Quaternion.identity;
            SanitizeVisualClone(trained, stripGameplay: true);
            trained.SetActive(false);
            trained.transform.SetParent(parent, false);
            ApplyCampaignScale(trained, leadSource, leadSource, liveLead ? null : unitPrefab, campaignUnit);
        }
        for (int i = 0; i < count; i++)
        {
            GameObject source = armorModelPrefab != null
                ? armorModelPrefab
                : i == 0 && !ownPeople ? leadSource : PickVariant(snapshot.TacticalSoldierVariants, random);
            if (source == null && leadSource == null)
                source = PickVariant(snapshot.TacticalSoldierVariants, random);
            if (source == null)
                source = leadSource;

            GameObject figure = source != null
                ? Object.Instantiate(source, staging.transform)
                : CreateFallbackFigure(parent, state.Side);
            if (figure == null)
                continue;

            figure.name = $"Figure {i + 1}";
            figure.transform.localPosition = Vector3.zero;
            figure.transform.localRotation = Quaternion.identity;
            if (source != null)
            {
                if (liveLead && source == leadSource) RemoveClonedCampaignEquipment(source.transform, figure.transform, campaignUnit);
                SanitizeVisualClone(figure, stripGameplay: true);
                bool bare = (i > 0 || ownPeople) && source != leadSource && GiveBody(figure);
                if (bare) GiveHands(figure, trained != null ? trained : figures.Count > 0 ? figures[0] : null);
                AttachEquipment(figure, snapshot);
                figure.transform.SetParent(parent, false);
            }
            else SanitizeVisualClone(figure);
            ApplyCampaignScale(figure, source, leadSource, liveLead ? null : unitPrefab, campaignUnit);
            if (trained != null) MatchHeight(figure, trained, parent, random);
            else if (i > 0 && source != leadSource && figures.Count > 0 && snapshot.UnitData?.unitType != CombatCategory.Animal) MatchHeight(figure, figures[0], parent, random);
            figure.SetActive(true);
            figures.Add(figure);
        }

        Object.Destroy(staging);
        if (trained != null) Object.DestroyImmediate(trained);
        float spacing = MakeRoom(figures, parent, snapshot.TacticalFormationSpacing);
        bool herd = snapshot.UnitData != null && snapshot.UnitData.unitType == CombatCategory.Animal;
        if ((herd || CampaignTroops.IsCrowd(snapshot.UnitData)) && figures.Count > 1) ArrangeCrowd(figures, spacing, herd ? 50f : 28f, random);
        else Arrange(figures, snapshot.TacticalFormationType, spacing);
    }

    // ---- plain models of people, such as the men and women of a Band ----

    // A model without a controller of its own moves like common infantry. True when that was needed.
    private static bool GiveBody(GameObject figure)
    {
        var animator = figure.GetComponentInChildren<Animator>(true);
        if (animator == null || animator.runtimeAnimatorController != null || animator.avatar == null || !animator.avatar.isHuman) return false;
        foreach (var family in UnitAnimationRegistry.Default?.controllers ?? System.Array.Empty<UnitAnimationControllerFamily>())
            if (family != null && family.rig == UnitAnimationRig.Infantry && family.controller != null) { animator.runtimeAnimatorController = family.controller; return true; }
        return false;
    }

    // They have no place for a weapon either. It is put where the first figure, a trained fighter, holds it: at the same spot and
    // angle to the hand while both stand in the pose they were modelled in.
    private static void GiveHands(GameObject figure, GameObject trained)
    {
        if (trained == null) return;
        var rig = UnitAnimationRigBinding.Find(trained);
        Holder("Weapon Holder", "RightHand", "RightLowerArm", rig != null && rig.weaponHolder != null ? rig.weaponHolder : FindHolder(trained.transform, new[] { "WeaponHolder", "Weapon Holder", "weaponHolder" }));
        Holder("Shield Holder", "LeftHand", "LeftLowerArm", rig != null && rig.shieldHolder != null ? rig.shieldHolder : FindHolder(trained.transform, new[] { "ShieldHolder", "Shield Holder", "shieldHolder" }));

        void Holder(string name, string hand, string arm, Transform model)
        {
            Transform theirs = Bone(trained, hand), theirArm = Bone(trained, arm), ours = Bone(figure, hand), ourArm = Bone(figure, arm);
            if (model == null || theirs == null || theirArm == null || ours == null || ourArm == null) return;
            Quaternion there = Quaternion.Inverse(trained.transform.rotation), here = figure.transform.rotation;
            Vector3 theirWay = there * (theirs.position - theirArm.position), ourWay = Quaternion.Inverse(here) * (ours.position - ourArm.position);
            if (theirWay.sqrMagnitude < 1e-10f || ourWay.sqrMagnitude < 1e-10f) return;
            Quaternion turn = Quaternion.FromToRotation(theirWay, ourWay);
            float size = ourWay.magnitude / theirWay.magnitude;
            var holder = new GameObject(name).transform;
            holder.SetParent(ours, false);
            holder.position = ours.position + here * (turn * (there * (model.position - theirs.position))) * size;
            holder.rotation = here * turn * there * model.rotation;
            // The weapon keeps its proportion to the arm that holds it.
            float wanted = Mathf.Abs(model.lossyScale.y) * size, given = Mathf.Abs(ours.lossyScale.y);
            holder.localScale = Vector3.one * (given > 1e-6f ? wanted / given : 1f);
        }
    }

    /// <summary>
    /// Puts a spear into both hands of somebody whose model has no place of its own for one: the shaft runs from the right palm
    /// through the left one, point first. Needs the stance that belongs to the spear, so it is done once the animator has it.
    /// </summary>
    internal static void HoldShaft(Animator body)
    {
        if (body == null || !body.isHuman || !body.isActiveAndEnabled || body.runtimeAnimatorController == null) return;
        Transform right = body.GetBoneTransform(HumanBodyBones.RightHand), left = body.GetBoneTransform(HumanBodyBones.LeftHand);
        Transform holder = right != null ? FindHolder(right, new[] { "Weapon Holder", "WeaponHolder", "weaponHolder", "Projectile Weapon Holder", "ProjectileWeaponHolder", "projectileWeaponHolder" }) : null;
        if (holder == null || left == null) return;
        var culling = body.cullingMode;
        body.cullingMode = AnimatorCullingMode.AlwaysAnimate; // nobody has seen him yet, but the stance is needed now
        body.Update(0f);
        body.cullingMode = culling;
        Vector3 back = Palm(right, HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightLowerArm), front = Palm(left, HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftLowerArm);
        Vector3 way = front - back;
        if (way.sqrMagnitude < 1e-8f) return;
        way.Normalize();
        for (int i = 0; i < holder.childCount; i++)
        {
            Transform item = holder.GetChild(i);
            MeshFilter shaft = null;
            foreach (var part in item.GetComponentsInChildren<MeshFilter>(true))
                if (part.sharedMesh != null && (shaft == null || Length(part).sqrMagnitude > Length(shaft).sqrMagnitude)) shaft = part;
            if (shaft == null) continue;
            Vector3 length = Length(shaft);
            if (Vector3.Dot(length, holder.up) < 0f) length = -length; // weapons are made with their point upwards
            item.rotation = Quaternion.FromToRotation(length, way) * item.rotation;
            // He holds it a third of the way up from its end.
            Vector3 grip = shaft.transform.TransformPoint(shaft.sharedMesh.bounds.center) - way * (length.magnitude * .17f);
            item.position += back - grip;
        }

        Vector3 Palm(Transform hand, HumanBodyBones finger, HumanBodyBones arm)
        {
            Transform knuckle = body.GetBoneTransform(finger), elbow = body.GetBoneTransform(arm);
            return knuckle != null ? Vector3.Lerp(hand.position, knuckle.position, .6f) : elbow != null ? hand.position + (hand.position - elbow.position) * .25f : hand.position;
        }

        static Vector3 Length(MeshFilter part)
        {
            Vector3 size = part.sharedMesh.bounds.size;
            Vector3 x = part.transform.TransformVector(new Vector3(size.x, 0f, 0f)), y = part.transform.TransformVector(new Vector3(0f, size.y, 0f)), z = part.transform.TransformVector(new Vector3(0f, 0f, size.z));
            return x.sqrMagnitude >= y.sqrMagnitude && x.sqrMagnitude >= z.sqrMagnitude ? x : y.sqrMagnitude >= z.sqrMagnitude ? y : z;
        }
    }

    private static Transform Bone(GameObject figure, string human)
    {
        var animator = figure.GetComponentInChildren<Animator>(true);
        if (animator == null || animator.avatar == null) return null;
        foreach (var bone in animator.avatar.humanDescription.human)
            if (bone.humanName == human)
                foreach (var part in animator.GetComponentsInChildren<Transform>(true))
                    if (part.name == bone.boneName) return part;
        return null;
    }

    // Every model was made at a size of its own; people of one Band are about equally tall.
    private static void MatchHeight(GameObject figure, GameObject trained, Transform space, System.Random random)
    {
        if (!TryGetBodyBounds(trained, space, out Bounds model) || !TryGetBodyBounds(figure, space, out Bounds body) || body.size.y < 1e-4f) return;
        figure.transform.localScale *= model.size.y / body.size.y * (0.92f + 0.08f * (float)random.NextDouble());
        if (TryGetBodyBounds(figure, space, out body)) figure.transform.localPosition -= new Vector3(body.center.x, body.min.y, body.center.z);
    }

    public static GameObject CreateSelectionRing(Transform parent, BattleSide side)
    {
        var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        ring.name = "Selection Ring";
        ring.transform.SetParent(parent, false);
        ring.transform.localPosition = new Vector3(0f, 0.015f * BattleBoardLayout.Scale, 0f);
        ring.transform.localScale = new Vector3(0.55f, 0.012f, 0.55f) * BattleBoardLayout.Scale;
        var collider = ring.GetComponent<Collider>();
        if (collider != null) Object.Destroy(collider);
        var renderer = ring.GetComponent<Renderer>();
        if (renderer != null)
            renderer.sharedMaterial = GetRingMaterial(side);
        return ring;
    }

    internal static GameObject FindLeadVisualSource(GameObject unitRoot)
    {
        if (unitRoot == null)
            return null;

        var binding = UnitAnimationRigBinding.Find(unitRoot);
        if (binding != null)
        {
            if (binding.visualRoot != null &&
                (binding.gameObject == binding.visualRoot || binding.transform.IsChildOf(binding.visualRoot.transform)))
                return binding.visualRoot;
            return unitRoot;
        }

        var animator = UnitAnimationDriver.FindLegacyAnimator(unitRoot);
        if (animator != null && animator.runtimeAnimatorController != null)
        {
            Transform visual = animator.transform;
            while (visual != unitRoot.transform && visual.parent != unitRoot.transform) visual = visual.parent;
            // Unbound composite prefabs can have multiple sibling visual roots.
            foreach (var other in unitRoot.GetComponentsInChildren<Animator>(true))
                if (other.runtimeAnimatorController != null && !other.transform.IsChildOf(visual) && other.transform != visual &&
                    !IsFormationExtra(other.transform, unitRoot.transform))
                    return unitRoot;
            return visual.gameObject;
        }

        if (IsBody(unitRoot.GetComponent<Renderer>())) return unitRoot;
        for (int i = 0; i < unitRoot.transform.childCount; i++)
        {
            var child = unitRoot.transform.GetChild(i);
            if (child != null && child.GetComponentInChildren<Renderer>(true) != null
                && child.GetComponent<BaseUnit>() == null)
                return child.gameObject;
        }

        return null;
    }

    private static bool IsFormationExtra(Transform visual, Transform unit)
    {
        while (visual != null && visual.parent != unit) visual = visual.parent;
        return visual != null && visual.name.StartsWith("Soldier_", System.StringComparison.Ordinal);
    }

    internal static GameObject PickVariant(SoldierVariant[] variants, System.Random random)
    {
        if (variants == null || variants.Length == 0)
            return null;

        float totalWeight = 0f;
        for (int i = 0; i < variants.Length; i++)
            if (variants[i].modelPrefab != null)
                totalWeight += Mathf.Max(0.01f, variants[i].weight);
        if (totalWeight <= 0f)
            return null;

        double pick = random.NextDouble() * totalWeight;
        for (int i = 0; i < variants.Length; i++)
        {
            if (variants[i].modelPrefab == null)
                continue;
            pick -= Mathf.Max(0.01f, variants[i].weight);
            if (pick <= 0d)
                return variants[i].modelPrefab;
        }

        for (int i = variants.Length - 1; i >= 0; i--)
            if (variants[i].modelPrefab != null)
                return variants[i].modelPrefab;
        return null;
    }

    private static GameObject CreateFallbackFigure(Transform parent, BattleSide side)
    {
        var figure = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        figure.transform.SetParent(parent, false);
        var renderer = figure.GetComponent<Renderer>();
        if (renderer != null)
            renderer.sharedMaterial = GetRingMaterial(side);
        return figure;
    }

    internal static void SanitizeVisualClone(GameObject clone, bool stripGameplay = false)
    {
        foreach (var collider in clone.GetComponentsInChildren<Collider>(true))
            collider.enabled = false;
        foreach (var body in clone.GetComponentsInChildren<Rigidbody>(true))
        {
            body.isKinematic = true;
            body.detectCollisions = false;
        }
        if (stripGameplay)
        {
            foreach (var group in clone.GetComponentsInChildren<SoldierGroup>(true))
                for (int i = group.transform.childCount - 1; i >= 0; i--)
                {
                    var child = group.transform.GetChild(i);
                    if (child.name.StartsWith("Soldier_", System.StringComparison.Ordinal))
                        Object.DestroyImmediate(child.gameObject);
                }
        }
        // The campaign selection marker is parented to the selected unit and would be copied into every figure.
        foreach (var child in clone.GetComponentsInChildren<Transform>(true))
            if (child != null && child != clone.transform && child.name == "SelectionIndicator")
                Object.DestroyImmediate(child.gameObject);
        foreach (var behaviour in clone.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (behaviour == null || behaviour is UnitAnimationRigBinding || behaviour is IUnitVisualPart) continue;
            if (stripGameplay)
                Object.DestroyImmediate(behaviour);
            else behaviour.enabled = false;
        }
        foreach (var source in clone.GetComponentsInChildren<AudioSource>(true))
            source.enabled = false;
        foreach (var canvas in clone.GetComponentsInChildren<Canvas>(true))
            canvas.enabled = false;
        foreach (var particles in clone.GetComponentsInChildren<ParticleSystem>(true))
            particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        foreach (var renderer in clone.GetComponentsInChildren<Renderer>(true))
        {
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
            // Culling flags are changed on some campaign units as the map wraps; start every figure from the same state.
            renderer.forceRenderingOff = false;
            renderer.allowOcclusionWhenDynamic = false;
            if (renderer is SkinnedMeshRenderer skinned) skinned.updateWhenOffscreen = false;
        }

        foreach (var animator in clone.GetComponentsInChildren<Animator>(true))
        {
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            animator.updateMode = AnimatorUpdateMode.UnscaledTime;
        }
    }

    /// <summary>
    /// Gives each figure the same world size it has on the campaign map (so units keep their natural
    /// relative heights), then stands it on the ground at the formation origin.
    /// </summary>
    private static void ApplyCampaignScale(GameObject figure, GameObject source, GameObject leadSource,
        GameObject unitPrefab, CombatUnit sourceUnit)
    {
        Vector3 worldScale;
        if (source == null) worldScale = Vector3.one;
        else if (source == leadSource)
        {
            worldScale = source.transform.lossyScale;
            if (unitPrefab != null && sourceUnit != null)
            {
                var authored = unitPrefab.transform.lossyScale;
                var campaign = sourceUnit.transform.lossyScale;
                worldScale = Vector3.Scale(worldScale, new Vector3(
                    authored.x != 0f ? campaign.x / authored.x : 1f,
                    authored.y != 0f ? campaign.y / authored.y : 1f,
                    authored.z != 0f ? campaign.z / authored.z : 1f));
            }
        }
        else worldScale = sourceUnit != null
            ? Vector3.Scale(sourceUnit.transform.lossyScale, source.transform.localScale)
            : source.transform.localScale;
        // Units are drawn smaller on the campaign map.
        if (source != null && sourceUnit != null) worldScale /= sourceUnit.CampaignScale;
        Transform parent = figure.transform.parent;
        Vector3 parentScale = parent != null ? parent.lossyScale : Vector3.one;
        figure.transform.localScale = new Vector3(
            worldScale.x / Mathf.Max(.0001f, Mathf.Abs(parentScale.x)),
            worldScale.y / Mathf.Max(.0001f, Mathf.Abs(parentScale.y)),
            worldScale.z / Mathf.Max(.0001f, Mathf.Abs(parentScale.z)));

        if (!TryGetBodyBounds(figure, parent, out Bounds bounds))
        {
            Debug.LogWarning($"[BattleUnitVisualFactory] '{(sourceUnit != null ? sourceUnit.UnitName : figure.name)}' has no visible model to show in battle.", figure);
            return;
        }
        var correction = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
        if (correction.magnitude <= Mathf.Max(MaximumFormationRadius, bounds.size.magnitude))
            figure.transform.localPosition -= correction;
        else
            Debug.LogWarning($"[BattleUnitVisualFactory] Ignoring out-of-formation bounds on '{source?.name ?? figure.name}'.", figure);
    }

    /// <summary>
    /// Bounds of the figure's meshes in <paramref name="space"/>, worked out from the hierarchy.
    /// Renderer.bounds is not reliable for a skinned mesh that has only just been cloned and never
    /// drawn, and effects such as lines or particles can report positions back on the campaign map.
    /// </summary>
    internal static bool TryGetBodyBounds(GameObject figure, Transform space, out Bounds result)
    {
        result = default;
        bool found = false;
        bool anyVisible = false;
        var renderers = figure.GetComponentsInChildren<Renderer>(true);
        foreach (var renderer in renderers) anyVisible |= IsBody(renderer) && renderer.enabled;
        foreach (var renderer in renderers)
        {
            if (!IsBody(renderer)) continue;
            // Only when nothing would be drawn at all; a partly hidden model is authored that way.
            if (!anyVisible) renderer.enabled = true;
            if (!renderer.enabled) continue;

            Transform owner = renderer.transform;
            Bounds local = renderer.localBounds;
            if (renderer is SkinnedMeshRenderer skinned)
            {
                // Skinned bounds are stored relative to the root bone.
                if (skinned.rootBone != null && skinned.rootBone.IsChildOf(figure.transform))
                    owner = skinned.rootBone;
                local = skinned.localBounds;
            }
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 point = owner.TransformPoint(local.center + Vector3.Scale(local.extents, new Vector3(
                    (corner & 1) == 0 ? -1f : 1f, (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f)));
                if (space != null) point = space.InverseTransformPoint(point);
                if (float.IsNaN(point.sqrMagnitude) || float.IsInfinity(point.sqrMagnitude)) continue;
                if (found) result.Encapsulate(point);
                else { result = new Bounds(point, Vector3.zero); found = true; }
            }
        }
        return found;
    }

    private static bool IsBody(Renderer renderer) => renderer switch
    {
        SkinnedMeshRenderer skinned => skinned.sharedMesh != null,
        MeshRenderer => renderer.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh != null,
        _ => false,
    };
    /// <summary>World-space height of the tallest figure, used to place UI above the unit.</summary>
    public static float MeasureFigureHeight(List<GameObject> figures, Transform reference)
    {
        float top = 0f;
        foreach (var figure in figures)
        {
            if (figure == null) continue;
            if (TryGetBodyBounds(figure, reference, out Bounds bounds)) top = Mathf.Max(top, bounds.max.y);
        }
        return top;
    }

    // Many horses or mammoths do not fit on one tile at full size. They become a little smaller, and nobody stands in his neighbor.
    private static float MakeRoom(List<GameObject> figures, Transform parent, float authoredSpacing)
    {
        float spacing = Mathf.Max(.15f, authoredSpacing);
        if (figures.Count < 2 || figures[0] == null || !TryGetBodyBounds(figures[0], parent, out Bounds body)) return spacing;
        float width = Mathf.Min(body.size.x, body.size.z), length = Mathf.Max(body.size.x, body.size.z);
        float needed = figures.Count * width * length * 1.15f, room = Mathf.PI * MaximumFormationRadius * MaximumFormationRadius;
        float size = needed > room ? Mathf.Clamp(Mathf.Sqrt(room / needed), .6f, 1f) : 1f;
        if (size < .99f)
            foreach (var figure in figures) if (figure != null) figure.transform.localScale *= size;
        return Mathf.Max(spacing, (width * .45f + length * .4f) * size);
    }

    // A round mob without rows.
    private static void ArrangeCrowd(List<GameObject> figures, float authoredSpacing, float turn, System.Random random)
    {
        float spacing = Mathf.Max(.15f, authoredSpacing), widest = 0f;
        var bodies = new List<Vector2>();
        foreach (var _ in figures) bodies.Add(new Vector2(spacing, spacing));
        var places = CampaignTroops.Mob(bodies, null, random);
        foreach (var place in places) widest = Mathf.Max(widest, place.magnitude);
        float fit = widest > MaximumFormationRadius ? MaximumFormationRadius / widest : 1f;
        for (int i = 0; i < figures.Count; i++)
        {
            if (figures[i] == null) continue;
            figures[i].transform.localPosition += places[i] * fit;
            figures[i].transform.localRotation = Quaternion.Euler(0f, ((float)random.NextDouble() * 2f - 1f) * turn, 0f) * figures[i].transform.localRotation;
        }
    }

    private static void Arrange(List<GameObject> figures, FormationType formation, float authoredSpacing)
    {
        if (figures == null || figures.Count == 0)
            return;

        // Spacing is authored in world units, exactly as on the campaign map.
        float spacing = Mathf.Max(.15f, authoredSpacing);
        int columns = formation == FormationType.Wedge
            ? 0
            : Mathf.CeilToInt(Mathf.Sqrt(figures.Count));
        int rows = formation == FormationType.Wedge
            ? 0
            : Mathf.CeilToInt(figures.Count / (float)columns);
        float radius = 0f;
        for (int i = 0; i < figures.Count; i++)
        {
            Vector3 offset = GetFormationOffset(i, formation, spacing, columns, rows);
            radius = Mathf.Max(radius, new Vector2(offset.x, offset.z).magnitude);
        }
        float fitScale = radius > MaximumFormationRadius ? MaximumFormationRadius / radius : 1f;
        for (int i = 0; i < figures.Count; i++)
            if (figures[i] != null)
                figures[i].transform.localPosition +=
                    GetFormationOffset(i, formation, spacing, columns, rows) * fitScale;
    }

    private static Vector3 GetFormationOffset(int index, FormationType formation, float spacing,
        int columns, int rows)
    {
        if (formation == FormationType.Wedge)
        {
            if (index == 0) return Vector3.zero;
            int rank = (index + 1) / 2;
            float side = index % 2 == 1 ? -1f : 1f;
            return new Vector3(side * rank * spacing, 0f, -rank * spacing);
        }

        int column = index % columns;
        int row = index / columns;
        return new Vector3(
            (column - (columns - 1) * 0.5f) * spacing,
            0f,
            ((rows - 1) * 0.5f - row) * spacing);
    }

    private static void RemoveClonedCampaignEquipment(Transform source, Transform clone, CombatUnit unit)
    {
        if (unit == null) return;
        var visuals = new List<GameObject>();
        var copies = new HashSet<GameObject>();
        unit.CollectEquipmentVisuals(visuals);
        foreach (var visual in visuals)
        {
            if (!visual.transform.IsChildOf(source)) continue;
            var indices = new Stack<int>();
            for (var current = visual.transform; current != source; current = current.parent)
                indices.Push(current.GetSiblingIndex());
            var copy = clone;
            while (indices.Count > 0) copy = copy.GetChild(indices.Pop());
            if (copy != clone) copies.Add(copy.gameObject);
        }
        foreach (var copy in copies)
            if (copy != null) Object.DestroyImmediate(copy);
    }

    private static void AttachEquipment(GameObject figure, BattleUnitSnapshot snapshot)
    {
        var rig = UnitAnimationRigBinding.Find(figure);
        var driver = new UnitAnimationDriver(figure);
        var shield = snapshot.VisualShield != null;
        var culture = snapshot.Owner != null && snapshot.Owner.civData != null
            ? snapshot.Owner.civData.cultureGroup : (CultureGroup?)null;
        Attach(snapshot.VisualWeapon, rig?.weaponHolder, driver.Resolve(snapshot.VisualWeapon, shield), "WeaponHolder", "Weapon Holder", "weaponHolder");
        Attach(snapshot.VisualProjectileWeapon, rig?.projectileWeaponHolder, driver.Resolve(snapshot.VisualProjectileWeapon, shield), "ProjectileWeaponHolder", "Projectile Weapon Holder", "projectileWeaponHolder");
        Attach(snapshot.VisualShield, rig?.shieldHolder, null, "ShieldHolder", "Shield Holder", "shieldHolder");
        Attach(snapshot.VisualMisc, null, null, "MiscHolder", "Misc Holder", "miscHolder");

        var active = snapshot.VisualProjectileWeapon ?? snapshot.VisualWeapon;
        var profile = driver.Resolve(active, shield);
        var back = active != null && active.backEquipmentPrefab != null ? active.backEquipmentPrefab : profile?.backEquipmentPrefab;
        var backHolder = rig?.backEquipmentHolder ?? FindHolder(figure.transform, new[] { "BackEquipmentHolder" });
        if (back != null && backHolder != null) SanitizeVisualClone(Object.Instantiate(back, backHolder, false), stripGameplay: true);

        void Attach(EquipmentData data, Transform holder, UnitAnimationProfile pose, params string[] holderNames)
        {
            var prefab = data != null ? data.ResolveEquipmentPrefab(culture) : null;
            if (prefab == null) return;
            holder ??= FindHolder(figure.transform, holderNames);
            // Whoever has one place for weapons only holds his throwing spear there.
            if (holder == null && data == snapshot.VisualProjectileWeapon && snapshot.VisualWeapon == null)
                holder = FindHolder(figure.transform, new[] { "WeaponHolder", "Weapon Holder", "weaponHolder" });
            if (holder == null) return;
            var item = Object.Instantiate(prefab, holder, false);
            EquipmentVisualAttachment.Attach(item.transform, holder, data.equipmentType, pose);
            SanitizeVisualClone(item, stripGameplay: true);
        }
    }

    internal static Transform HandOf(GameObject figure) => figure != null ? FindHolder(figure.transform, new[] { "ProjectileWeaponHolder", "WeaponHolder", "Weapon Holder", "weaponHolder" }) : null;

    /// <summary>How far the figures reach from the middle of their tile.</summary>
    internal static float MeasureReach(List<GameObject> figures, Transform reference)
    {
        float reach = 0f;
        foreach (var figure in figures)
            if (figure != null && TryGetBodyBounds(figure, reference, out Bounds body))
                reach = Mathf.Max(reach, new Vector2(body.center.x, body.center.z).magnitude + (body.extents.x + body.extents.z) * .3f);
        return reach;
    }

    private static Transform FindHolder(Transform root, string[] names)
    {
        if (root == null)
            return null;
        for (int i = 0; i < names.Length; i++)
            if (root.name == names[i])
                return root;
        for (int i = 0; i < root.childCount; i++)
        {
            var found = FindHolder(root.GetChild(i), names);
            if (found != null)
                return found;
        }
        return null;
    }

    private static Material GetRingMaterial(BattleSide side)
    {
        ref Material material = ref (side == BattleSide.Attacker
            ? ref attackerRingMaterial
            : ref defenderRingMaterial);
        if (material != null)
            return material;

        Shader shader = Shader.Find("HDRP/Lit") ?? Shader.Find("Standard");
        material = new Material(shader);
        Color color = side == BattleSide.Attacker
            ? new Color(0.16f, 0.48f, 0.95f, 1f)
            : new Color(0.92f, 0.22f, 0.14f, 1f);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        if (material.HasProperty("_Color")) material.SetColor("_Color", color);
        return material;
    }
}