using System;
using UnityEngine;
using GameCombat;

public enum UnitWeaponFamily { Any, Unarmed, Blade, Axe, Polearm, Club, Bow, Crossbow, Firearm, Javelin, Sling, Artillery, Other }
public enum UnitWeaponGrip { Any, OneHanded, TwoHanded }
public enum UnitAnimationRig { Any, Infantry, Rider, Chariot, Siege, Mount, Mechanical }
public enum UnitMountSpecies { Any, Horse, Camel, Elephant }
public enum UnitShieldUsage { Any, WithShield, WithoutShield }
public enum UnitAnimationAction { Attack, RangedAttack, Reload, Hit, Rout, Death, Victory }

[CreateAssetMenu(menuName = "Data/Animation/Unit Profile")]
public sealed class UnitAnimationProfile : ScriptableObject
{
    public UnitWeaponFamily family;
    public UnitWeaponGrip grip;
    public UnitAnimationRig rig;
    public UnitMountSpecies mount;
    public UnitShieldUsage shield;
    public AnimationClip idle, locomotion, meleeAttack, rangedAttack, defensiveStance;
    public AnimationClip reload, retrieveProjectile, hit, rout, death, victory;
    [Min(.1f)] public float speed = 1f;
    [Tooltip("Seconds from the start of a ranged attack at normal playback speed.")]
    [Min(.01f)] public float projectileReleaseSeconds = .35f;
    public bool overrideWeaponPose;
    public Vector3 weaponLocalPosition, weaponLocalEulerAngles;
    public GameObject backEquipmentPrefab;

    public static UnitWeaponFamily FamilyOf(EquipmentData weapon)
    {
        if (weapon == null) return UnitWeaponFamily.Unarmed;
        if (weapon.animationFamily != UnitWeaponFamily.Any) return weapon.animationFamily;
        if (!weapon.usesProjectiles && weapon.projectileData == null) return ByName(string.IsNullOrEmpty(weapon.equipmentName) ? weapon.name : weapon.equipmentName);
        var category = weapon.usesProjectiles ? weapon.projectileCategory : weapon.projectileData.category;
        return category switch
        {
            ProjectileCategory.Arrow => UnitWeaponFamily.Bow,
            ProjectileCategory.Bolt => UnitWeaponFamily.Crossbow,
            ProjectileCategory.Bullet => UnitWeaponFamily.Firearm,
            ProjectileCategory.Javelin => UnitWeaponFamily.Javelin,
            ProjectileCategory.Stone => UnitWeaponFamily.Sling,
            ProjectileCategory.Shell or ProjectileCategory.Rocket => UnitWeaponFamily.Artillery,
            _ => UnitWeaponFamily.Other
        };
    }

    // Most weapons say what they are.
    private static UnitWeaponFamily ByName(string name)
    {
        bool Is(params string[] words)
        {
            foreach (string word in words) if (name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }
        if (Is("musket", "rifle", "pistol", "carbine", "arquebus", "revolver", "needle gun")) return UnitWeaponFamily.Firearm;
        if (Is("crossbow", "arbalest")) return UnitWeaponFamily.Crossbow;
        if (Is("spear", "pike", "lance", "halberd", "partisan", "glaive", "polearm", "trident", "bayonet", "naginata", "sarissa", "bardiche", "spontoon", "poleaxe", "billhook")) return UnitWeaponFamily.Polearm;
        if (Is("axe", "adze", "hatchet", "tomahawk")) return UnitWeaponFamily.Axe;
        if (Is("sword", "blade", "knife", "dagger", "sabre", "saber", "rapier", "cutlass", "gladius", "khopesh", "falchion", "machete", "scimitar", "katana", "dao")) return UnitWeaponFamily.Blade;
        if (Is("club", "mace", "hammer", "maul", "flail", "stick", "staff", "cudgel", "morning star")) return UnitWeaponFamily.Club;
        if (Is("sling")) return UnitWeaponFamily.Sling;
        return Is("bow") ? UnitWeaponFamily.Bow : UnitWeaponFamily.Other;
    }

    internal int Match(UnitWeaponFamily weapon, UnitWeaponGrip hands, UnitAnimationRig physicalRig, UnitMountSpecies species, UnitShieldUsage shieldUsage)
    {
        if ((family != 0 && family != weapon) || (grip != 0 && grip != hands) || (rig != 0 && rig != physicalRig) ||
            (mount != 0 && mount != species) || (shield != 0 && shield != shieldUsage)) return -1;
        return (family != 0 ? 16 : 0) + (rig != 0 ? 8 : 0) + (mount != 0 ? 4 : 0) +
            (grip != 0 ? 2 : 0) + (shield != 0 ? 1 : 0);
    }
}

/// <summary>A controller made for one kind of weapon.</summary>
[Serializable]
public sealed class UnitAnimationSpecialist
{
    public RuntimeAnimatorController controller;
    public UnitWeaponFamily weapon;
}

[Serializable]
public sealed class UnitAnimationControllerFamily
{
    public UnitAnimationRig rig;
    public RuntimeAnimatorController controller;
    public UnitMountSpecies mountSpecies;
    public RuntimeAnimatorController[] compatibleLegacyControllers;
    [Tooltip("Original clips used as override slots in the master controller.")]
    public UnitAnimationProfile slots;
}
