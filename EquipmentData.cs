using UnityEngine;
using GameCombat;
using UnityEngine.Serialization;
using System.Linq;

/// <summary>
/// Types of equipment that can be equipped by units
/// </summary>
public enum EquipmentType
{
    Weapon = 0,
    Shield = 1,
    Body = 2,
    Armor = Body, // Legacy serialized name/value; new assets should use Body.
    Miscellaneous = 3,
    Tool = 4,
    Utility = Tool
}

[System.Serializable]
public sealed class UnitEquipmentAllowlist
{
    public EquipmentData[] weapons;
    public EquipmentData[] armor;
    public EquipmentData[] shields;
    public EquipmentData[] tools;
    public EquipmentData[] miscellaneous;

    public bool Contains(EquipmentData item)
    {
        if (item == null) return false;
        var items = item.equipmentType switch
        {
            EquipmentType.Weapon => weapons,
            EquipmentType.Body => armor,
            EquipmentType.Shield => shields,
            EquipmentType.Tool => tools,
            EquipmentType.Miscellaneous => miscellaneous,
            _ => null
        };
        return items != null && System.Array.IndexOf(items, item) >= 0;
    }
}

[System.Serializable]
public struct UnitTypeFloat
{
    public CombatCategory unitType;
    public float value;
}

[System.Serializable]
public class SubstituteResourceGroup
{
    [Tooltip("Alternative resource costs for this requirement. Production consumes the first affordable alternative.")]
    public ResourceCost[] alternatives;
}

[System.Serializable]
public struct ArmorModelVisualOverride
{
    [Tooltip("CombatUnitData or WorkerUnitData this model belongs to.")]
    public ScriptableObject unitData;
    [Tooltip("Civilization that uses this model.")]
    public CivData civ;
    [Tooltip("Visual-only model prefab. It must include UnitAnimationRigBinding and no gameplay unit component.")]
    public GameObject modelPrefab;
}

[CreateAssetMenu(fileName = "NewEquipmentData", menuName = "Data/Equipment Data")]
public class EquipmentData : ScriptableObject
{
    [System.Serializable]
    public struct CultureGroupEquipmentVisual
    {
        public CultureGroup cultureGroup;
        public GameObject prefab;
    }

    [Header("Identity")]
    [Tooltip("Stable, generator-owned identifier. Never derive save-game identity from the display name.")]
    public string stableId;
    public string equipmentName;
    public Sprite icon;
    [Tooltip("3D model that will be instantiated when this equipment is attached to a unit")]
    public GameObject equipmentPrefab;
    [Tooltip("Optional held model overrides by the owner's culture group. Unmatched units use the default prefab.")]
    public CultureGroupEquipmentVisual[] cultureGroupVisualOverrides;

    public GameObject ResolveEquipmentPrefab(CultureGroup? cultureGroup)
    {
        if (cultureGroup.HasValue && cultureGroupVisualOverrides != null)
        {
            foreach (var visual in cultureGroupVisualOverrides)
                if (visual.cultureGroup == cultureGroup.Value && visual.prefab != null)
                    return visual.prefab;
        }
        return equipmentPrefab;
    }

    public TechAge equipmentAge;
    public string[] gameplayTags;

    [Header("Type")]
    [Tooltip("Equipment slot this item will occupy")]
    public EquipmentType equipmentType = EquipmentType.Weapon;
    [Tooltip("Inventory category for HUD/resource grouping.")]
    public ResourceCategory category = ResourceCategory.Equipment;

    [Header("Armor Model Visuals")]
    [Tooltip("Optional complete visual-model replacements keyed by unit data and civilization. Missing entries use the unit's base civilization visual.")]
    public ArmorModelVisualOverride[] armorModelVisualOverrides;

    [Header("Projectile")]
    [Tooltip("Optional DEFAULT projectile data used when this equipment fires (can be overridden by unit's active projectile)")]
    public ProjectileData projectileData;
    [Tooltip("Category of projectile this weapon accepts (e.g., Arrow, Bolt, Bullet). Leave empty if weapon doesn't use projectiles.")]
    public GameCombat.ProjectileCategory projectileCategory = GameCombat.ProjectileCategory.Arrow;
    [Tooltip("If true, this weapon can fire projectiles and will use the unit's active projectile of the matching category")]
    public bool usesProjectiles = false;
    [Tooltip("Name of the child transform on the equipment prefab to use as the projectile spawn point. If empty, a sensible holder (projectileWeaponHolder or weaponHolder) will be used.")]
    public string projectileSpawnName = "ProjectileSpawn";
    [Header("Projectile Weapon Attachment Points")]
    [Tooltip("Name of the child transform on the equipment prefab where arrows are held while nocked/drawn.")]
    public string projectileNockName = "ProjectileNock";
    [Tooltip("If true and a spawn transform is found on the equipment prefab, use it instead of the unit's projectile spawn point.")]
    public bool useEquipmentProjectileSpawn = true;
    [Header("Grip & Usage")]
    [Tooltip("If true, this weapon requires two hands. The left grip (Grip_L) will be aligned to the unit's shield holder when equipped.")]
    public bool isTwoHanded = false;
    [Header("Unit Animation")]
    public UnitWeaponFamily animationFamily;
    public UnitAnimationProfile animationProfileOverride;
    public GameObject backEquipmentPrefab;

    [Header("Per-Unit-Type Modifiers")]
    [Tooltip("Additional flat attack bonus against specific unit types (additive, can be fractional)")]
    public UnitTypeFloat[] attackBonusAgainst;
    [Tooltip("Additional flat defense bonus against specific unit types (additive, can be fractional)")]
    public UnitTypeFloat[] defenseBonusAgainst;

    [Header("Targeted Combat Modifiers")]
    [Tooltip("Additional combat modifiers that only apply against matching enemy units or categories.")]
    public CombatTargetedModifier[] combatModifiersAgainst;

    [Header("Work / Tool Bonuses")]
    [Tooltip("If this equipment is a tool, grants additional work points to worker units (can be fractional)")]
    public float workPointsBonus;

    [Header("Requirements")]
    [Tooltip("Minimum unit level required to equip this item")]
    public int minimumLevel = 1;
    public TechData[] requiredTechs;
    [Tooltip("Cultures required to unlock this equipment (optional)")]
    public CultureData[] requiredCultures;
    [Tooltip("Operational building requirements for the city producing this equipment.")]
    public CityBuildingRequirement[] requiredBuildings;
    [Tooltip("Band structures required when this item is manufactured by a Band.")]
    public BandStructureData[] requiredBandStructures;
    public int productionCost;
    [Tooltip("Gold price when this item is purchased instantly; not required for normal production.")]
    public int goldCost;
    [Tooltip("Material quantities consumed when production completes.")]
    [FormerlySerializedAs("resourceCosts")]
    public ResourceCost[] requiredResourceCosts;
    [Tooltip("Optional material quantities consumed each turn while this equipment is in use.")]
    [FormerlySerializedAs("resourceUpkeepPerTurn")]
    public ResourceCost[] upkeepPerTurn;
    [Tooltip("Optional groups of substitute materials. Every group must have at least one affordable alternative.")]
    public SubstituteResourceGroup[] substituteResourceGroups;
    [Tooltip("Manufacturing capability tags that the producing city must provide.")]
    public string[] requiredManufacturingCapabilities;

    [Header("Stat Bonuses")]
    [Tooltip("Flat attack bonus provided by this equipment (can be fractional)")]
    public float attackBonus;
    [Tooltip("Flat melee attack bonus provided by this equipment (can be fractional)")]
    public float meleeAttackBonus;
    [Tooltip("Flat ranged attack bonus provided by this equipment (can be fractional)")]
    public float rangedAttackBonus;
    [Tooltip("Flat city attack bonus provided by this equipment (can be fractional)")]
    public float cityAttackBonus;
    [Tooltip("Flat attack bonus against land/surface ground targets (can be fractional)")]
    public float groundAttackBonus;
    [Tooltip("Flat attack bonus against underwater targets (can be fractional)")]
    public float underwaterAttackBonus;
    [Tooltip("Flat attack bonus against air targets (can be fractional)")]
    public float airAttackBonus;
    [Tooltip("Flat attack bonus against space/orbit targets (can be fractional)")]
    public float spaceAttackBonus;
    [Tooltip("Flat defense bonus provided by this equipment (can be fractional)")]
    public float defenseBonus;
    [Tooltip("Marks this item as protective body armor. Only the defense of protective armor can be ignored by armor penetration; banners, charms and siege kits in the Body slot must leave this off.")]
    public bool isProtectiveArmor;

    [Header("Armor Penetration")]
    [Tooltip("Flat points of the target's body armor defense ignored when attacking with this weapon. Never reduces innate, shield, terrain or fortification defense, and gives no benefit against unarmored targets.")]
    [Min(0f)]
    public float armorPenetration = 0f;

    [Header("Other Stat Bonuses")]
    [Tooltip("Flat health bonus provided by this equipment (can be fractional)")]
    public float healthBonus;
    [Tooltip("Flat movement bonus provided by this equipment (can be fractional)")]
    public float movementBonus;
    [Tooltip("Flat range bonus provided by this equipment (can be fractional)")]
    public float rangeBonus;
    [Tooltip("Flat sight/vision range provided by this equipment while equipped (can be fractional).")]
    public float sightRangeBonus;

    [Header("Conditional Stat Bonuses")]
    [Tooltip("Additional bonuses this equipment grants only when its location filters match.")]
    public EquipmentStatBonus[] conditionalStatBonuses;
    [Tooltip("Auras projected by units while this equipment is equipped.")]
    public UnitAuraBonus[] auraBonuses;
    [Tooltip("Passive abilities supplied only while this item is equipped.")]
    public AbilityData[] grantedAbilities;
    [Tooltip("Shared effects evaluated by the combat hit pipeline.")]
    public StatusEffectApplication[] onHitEffects;

    [Header("Per-Turn Yields (optional)")]
    [Tooltip("If set, a unit equipped with this item grants these additional per-turn yields to its owner.")]
    public int foodPerTurn;
    public int goldPerTurn;
    public int sciencePerTurn;
    public int culturePerTurn;
    public int faithPerTurn;
    public int policyPointsPerTurn;

    [Header("Weather Resistance")]
    [Tooltip("If true, this equipment reduces the amount of weather damage (e.g. winter attrition) taken by the unit wearing it.")]
    public bool reducesWeatherDamage = false;
    [Tooltip("Fraction of weather damage to reduce, from 0 to 1. "
           + "0.5 means this piece of equipment blocks 50% of incoming weather damage. "
           + "Reductions from all equipped items are added together, then capped at 1 (100%).")]
    [Range(0f, 1f)]
    public float weatherDamageReduction = 0f;

    [Header("Natural Disaster Resistance")]
    [Tooltip("Percent damage reduction from earthquakes while this equipment is worn. 0.10 = 10% less damage. Reductions from all equipped items are added together, then capped at 1 (100%).")]
    [Range(0f, 1f)] public float earthquakeDamageReductionPct = 0f;
    [Tooltip("Percent damage reduction from floods while this equipment is worn. 0.10 = 10% less damage.")]
    [Range(0f, 1f)] public float floodDamageReductionPct = 0f;
    [Tooltip("Percent damage reduction from storms while this equipment is worn. 0.10 = 10% less damage.")]
    [Range(0f, 1f)] public float stormDamageReductionPct = 0f;

    public float GetDisasterDamageReductionPct(NaturalDisasterType type) => type switch
    {
        NaturalDisasterType.Earthquake => earthquakeDamageReductionPct,
        NaturalDisasterType.Flood => floodDamageReductionPct,
        NaturalDisasterType.Storm => stormDamageReductionPct,
        _ => 0f
    };

    /// <summary>Defense this item contributes as penetrable body armor.</summary>
    public float ProtectiveArmorDefense =>
        equipmentType == EquipmentType.Body && isProtectiveArmor ? Mathf.Max(0f, defenseBonus) : 0f;

    /// <summary>True when ammunition of the weapon's category is consumed and adds its damage and penetration.</summary>
    public bool AcceptsAmmunition(ProjectileData projectile) =>
        usesProjectiles && projectile != null && projectile.category == projectileCategory;

    /// <summary>One line per non-zero combat stat, shared by every equipment tooltip.</summary>
    public System.Collections.Generic.List<string> GetStatLines()
    {
        var lines = new System.Collections.Generic.List<string>();
        void Add(string label, float value) { if (value != 0f) lines.Add($"{label} {value:+0.##;-0.##}"); }
        Add("Attack", attackBonus);
        Add("Melee Attack", meleeAttackBonus);
        Add("Ranged Attack", rangedAttackBonus);
        Add("City Attack", cityAttackBonus);
        Add(usesProjectiles ? "Weapon Armor Penetration" : "Armor Penetration", armorPenetration);
        if (usesProjectiles && projectileData != null && projectileData.category == projectileCategory)
        {
            Add("Ammunition Damage", projectileData.damage);
            Add("Ammunition Armor Penetration", projectileData.armorPenetration);
        }
        Add(isProtectiveArmor ? "Armor Defense" : "Defense", defenseBonus);
        Add("Health", healthBonus);
        Add("Move", movementBonus);
        Add("Range", rangeBonus);
        Add("Work", workPointsBonus);
        return lines;
    }

    /// <summary>The abilities this item grants and the effects of its hits, with their icons.</summary>
    public System.Collections.Generic.List<string> GetAbilityLines(bool describe)
    {
        var lines = new System.Collections.Generic.List<string>();
        foreach (AbilityData ability in grantedAbilities ?? System.Array.Empty<AbilityData>())
        {
            if (ability == null) continue;
            string line = InlineIcon.Label(ability.icon, ability.abilityName);
            lines.Add(describe && !string.IsNullOrWhiteSpace(ability.description) ? $"{line}: {ability.description.Trim()}" : line);
        }
        foreach (StatusEffectApplication hit in onHitEffects ?? System.Array.Empty<StatusEffectApplication>())
        {
            if (hit?.effect == null) continue;
            int turns = hit.durationOverride >= 0 ? hit.durationOverride : hit.effect.baseDuration;
            lines.Add("On hit: " + InlineIcon.Label(hit.effect.icon, turns > 0 ? $"{hit.effect.effectName} ({turns} turns)" : hit.effect.effectName));
        }
        return lines;
    }

    public bool IsAllowedForArchetype(ScriptableObject archetype)
    {
        return archetype switch
        {
            CombatUnitData combat when combat != null => combat.allowedEquipment?.Contains(this) == true,
            WorkerUnitData worker when worker != null => worker.allowedEquipment?.Contains(this) == true,
            _ => false
        };
    }

    /// <summary>Shared validation for combat and worker units.</summary>
    public bool IsValidForUnit(BaseUnit unit, Civilization civ = null)
    {
        if (unit == null || !IsAllowedForArchetype(unit.UnitDataAsset)) return false;
        int level = unit switch
        {
            CombatUnit combat => combat.level,
            WorkerUnit worker => worker.level,
            _ => 0
        };
        // Spawned units already receive their authored defaults without research checks.
        // They must be able to put the same stockpiled equipment back on.
        bool isDefault = unit.UnitDataAsset switch
        {
            CombatUnitData combat => combat.defaultWeapon == this || combat.defaultProjectileWeapon == this ||
                combat.defaultShield == this || combat.defaultArmor == this || combat.defaultMiscellaneous == this,
            WorkerUnitData worker => worker.defaultWeapon == this || worker.defaultProjectileWeapon == this ||
                worker.defaultShield == this || worker.defaultArmor == this || worker.defaultMiscellaneous == this,
            _ => false
        };
        return (isDefault || MeetsEquipRequirements(level, civ)) &&
            (civ == null || unit is WorkerUnit || civ.HasEquipment(this));
    }

    public bool MeetsEquipRequirements(int level, Civilization civ) =>
        level >= minimumLevel && (civ == null ||
            ((requiredTechs == null || requiredTechs.All(t => t == null || (civ.researchedTechs != null && civ.researchedTechs.Contains(t)))) &&
             (requiredCultures == null || requiredCultures.All(c => c == null || (civ.researchedCultures != null && civ.researchedCultures.Contains(c))))));

    public bool TryGetArmorModelVisual(BaseUnit unit, Civilization civ, out GameObject modelPrefab)
    {
        modelPrefab = null;
        if (equipmentType != EquipmentType.Body || unit == null || unit.UnitDataAsset == null ||
            civ == null || civ.civData == null || armorModelVisualOverrides == null)
            return false;

        foreach (var visualOverride in armorModelVisualOverrides)
        {
            if (visualOverride.unitData != unit.UnitDataAsset || visualOverride.civ != civ.civData)
                continue;

            modelPrefab = visualOverride.modelPrefab;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Check if a civilization can produce this equipment (has required resources, etc.)
    /// </summary>
    public bool CanBeProducedBy(Civilization civ)
    {
        if (civ == null) return false;

        // Check tech requirements
        if (requiredTechs != null && requiredTechs.Length > 0)
        {
            foreach (var tech in requiredTechs)
            {
                if (tech == null || civ.researchedTechs == null || !civ.researchedTechs.Contains(tech))
                    return false;
            }
        }

        // Check culture requirements
        if (requiredCultures != null && requiredCultures.Length > 0)
        {
            foreach (var culture in requiredCultures)
            {
                if (culture == null || civ.researchedCultures == null || !civ.researchedCultures.Contains(culture))
                    return false;
            }
        }

        if (!ResourceCost.CanAfford(civ, requiredResourceCosts, false)) return false;
        if (substituteResourceGroups != null)
        {
            foreach (var group in substituteResourceGroups)
                if (group != null && !ResourceCost.CanAfford(civ, group.alternatives, true)) return false;
        }
        return true;
    }

    public bool ConsumeProductionResources(Civilization civ)
    {
        if (!CanBeProducedBy(civ) || !ResourceCost.Consume(civ, requiredResourceCosts, false)) return false;
        if (substituteResourceGroups != null)
            foreach (var group in substituteResourceGroups)
                if (group != null && !ResourceCost.Consume(civ, group.alternatives, true)) return false;
        return true;
    }
}
