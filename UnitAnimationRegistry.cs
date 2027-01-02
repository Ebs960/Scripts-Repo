using System;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Data/Animation/Unit Registry")]
public sealed class UnitAnimationRegistry : ScriptableObject
{
    public UnitAnimationControllerFamily[] controllers;
    public UnitAnimationProfile[] profiles;
    public UnitAnimationSpecialist[] specialists;
    private static UnitAnimationRegistry defaultRegistry;
    private static bool loadedDefault;
    private readonly Dictionary<(RuntimeAnimatorController, UnitAnimationProfile, UnitAnimationProfile), AnimatorOverrideController> overrides = new();

    public static UnitAnimationRegistry Default
    {
        get
        {
            if (!loadedDefault)
            {
                defaultRegistry = Resources.Load<UnitAnimationRegistry>("UnitAnimationRegistry");
                loadedDefault = true;
            }
            return defaultRegistry;
        }
    }

    public UnitAnimationProfile Resolve(EquipmentData weapon, bool shield, UnitAnimationRig rig, UnitMountSpecies mount)
    {
        if (weapon != null && weapon.animationProfileOverride != null &&
            (weapon.animationProfileOverride.rig == UnitAnimationRig.Any || weapon.animationProfileOverride.rig == rig) &&
            (weapon.animationProfileOverride.mount == UnitMountSpecies.Any || weapon.animationProfileOverride.mount == mount))
            return weapon.animationProfileOverride;
        var family = UnitAnimationProfile.FamilyOf(weapon);
        var grip = weapon == null ? UnitWeaponGrip.Any : weapon.isTwoHanded ? UnitWeaponGrip.TwoHanded : UnitWeaponGrip.OneHanded;
        var usage = shield && grip != UnitWeaponGrip.TwoHanded ? UnitShieldUsage.WithShield : UnitShieldUsage.WithoutShield;
        UnitAnimationProfile best = null;
        int score = -1;
        foreach (var profile in profiles ?? Array.Empty<UnitAnimationProfile>())
        {
            if (profile == null) continue;
            int candidate = profile.Match(family, grip, rig, mount, usage);
            if (candidate <= score) continue;
            best = profile;
            score = candidate;
        }
        return best;
    }

    internal UnitAnimationRig InferRig(Animator animator)
    {
        if (animator == null || !animator.isHuman) return UnitAnimationRig.Any;
        foreach (var family in controllers ?? Array.Empty<UnitAnimationControllerFamily>())
            if (family != null && Array.IndexOf(family.compatibleLegacyControllers ?? Array.Empty<RuntimeAnimatorController>(),
                animator.runtimeAnimatorController) >= 0)
                return family.rig;
        return UnitAnimationRig.Any;
    }

    internal RuntimeAnimatorController GetController(UnitAnimationRig rig, UnitMountSpecies mount, UnitAnimationProfile profile, RuntimeAnimatorController legacy)
    {
        var families = controllers ?? Array.Empty<UnitAnimationControllerFamily>();
        var selected = Array.Find(families, family => family != null && family.rig == rig &&
            family.mountSpecies == mount && family.controller != null);
        selected ??= Array.Find(families, family => family != null && family.rig == rig &&
            family.mountSpecies == UnitMountSpecies.Any && family.controller != null);
        if (selected != null)
        {
            var family = selected;
            // A missing profile keeps existing prefab behaviour, including incompatible generic rigs.
            if (profile == null || family.slots == null) return legacy;
            // Archers and musketeers have a whole set of moves of their own. It stays as long as they carry the weapon it was made for.
            if (specialists != null && Array.Exists(specialists, s => s != null && s.controller == legacy && s.weapon == profile.family)) return legacy;
            var key = (family.controller, family.slots, profile);
            if (overrides.TryGetValue(key, out var cached) && cached != null) return cached;
            var controller = new AnimatorOverrideController(family.controller);
            var clips = new List<KeyValuePair<AnimationClip, AnimationClip>>(controller.overridesCount);
            controller.GetOverrides(clips);
            var slots = family.slots;
            void Replace(AnimationClip original, AnimationClip replacement)
            {
                if (original == null || replacement == null) return;
                int index = clips.FindIndex(pair => pair.Key == original);
                if (index >= 0) clips[index] = new KeyValuePair<AnimationClip, AnimationClip>(original, replacement);
            }
            Replace(slots.idle, profile.idle);
            Replace(slots.locomotion, profile.locomotion);
            Replace(slots.meleeAttack, profile.meleeAttack);
            Replace(slots.rangedAttack, profile.rangedAttack);
            Replace(slots.defensiveStance, profile.defensiveStance);
            Replace(slots.reload, profile.reload);
            Replace(slots.retrieveProjectile, profile.retrieveProjectile);
            Replace(slots.hit, profile.hit);
            Replace(slots.rout, profile.rout);
            Replace(slots.death, profile.death);
            Replace(slots.victory, profile.victory);
            controller.ApplyOverrides(clips);
            overrides[key] = controller;
            return controller;
        }
        return legacy;
    }
}
