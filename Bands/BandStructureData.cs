using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public sealed class BandStructureVisualOverride
{
    public CivData civilization;
    public GameObject visualAttachmentPrefab;
}

[Serializable]
public sealed class BandStructureCultureGroupVisualOverride
{
    public CultureGroup cultureGroup;
    public GameObject visualAttachmentPrefab;
}

/// <summary>Internal Band development; it never creates an ImprovementInstance.</summary>
[CreateAssetMenu(fileName = "NewBandStructure", menuName = "Data/Band Structure Data")]
public sealed class BandStructureData : ScriptableObject
{
    public string structureName;
    [TextArea] public string description;
    public Sprite icon;
    [Min(0)] public int productionCost = 10;
    [Min(0)] public int goldCost;
    public ResourceCost[] resourceCosts;
    public TechData requiredTech;
    public CultureData requiredCulture;
    public BandStructureData[] requiredStructures;
    [Tooltip("An existing structure replaced by this upgrade, while still satisfying its prerequisites.")]
    public BandStructureData upgradesStructure;
    public BandYieldSet yields;
    public int garrisonCapacityBonus;
    public int populationCapacityBonus;
    public int populationGrowthBonus;
    [Min(0)] public int winterAttritionResistance;
    [Range(0f, 1f)] public float winterFoodConsumptionReduction;
    [Min(0)] public int huntingYieldBonus;
    [Min(0), Tooltip("Maximum distance in tiles at which hunting and trapping bonuses apply.")] public int huntingSupportRadius;
    [Min(0)] public int equipmentProductionBonus;
    [Min(0), Tooltip("Extra food per animal caught in one of this civilization's traps.")] public int trappingYieldBonus;
    [Min(0), Tooltip("Extra food from the Band's Fish action.")] public int fishingBonus;
    [Min(0), Tooltip("Extra units of every resource collected by the Gather Resources action.")] public int resourceGatheringBonus;
    [Tooltip("Resources delivered to the civilization every turn while this structure is active.")]
    public ResourceCost[] resourcesPerTurn;
    [Tooltip("Food and population growth from this structure need open water next to the Band.")]
    public bool requiresAdjacentWater;
    [Tooltip("Counts as a shelter for protected-encampment objectives.")]
    public bool isShelterStructure;
    public int movementBonus;
    public int forageBonus;
    public bool activeWhilePacked;
    [Range(0f, 1f)] public float packedEffectMultiplier;

    [Header("Presentation")]
    [Tooltip("Semantic socket used by this structure on every culture's encamped visual prefab.")]
    public BandStructureVisualSlot visualSlot = BandStructureVisualSlot.Generic;
    public GameObject visualAttachmentPrefab;
    [Tooltip("Optional per-civilization replacements. These take precedence over culture-group replacements.")]
    public List<BandStructureVisualOverride> civilizationVisualOverrides = new List<BandStructureVisualOverride>();
    [Tooltip("Optional replacements shared by civilizations of the selected culture group. Falls back to visualAttachmentPrefab.")]
    public List<BandStructureCultureGroupVisualOverride> cultureGroupVisualOverrides = new List<BandStructureCultureGroupVisualOverride>();

    public GameObject GetVisualAttachmentPrefab(CivData civilization)
    {
        var visualOverride = civilizationVisualOverrides?.Find(x =>
            x != null && x.civilization == civilization && x.visualAttachmentPrefab != null);
        if (visualOverride != null) return visualOverride.visualAttachmentPrefab;

        var cultureGroupOverride = cultureGroupVisualOverrides?.Find(x =>
            x != null && civilization != null && x.cultureGroup == civilization.cultureGroup && x.visualAttachmentPrefab != null);
        return cultureGroupOverride != null ? cultureGroupOverride.visualAttachmentPrefab : visualAttachmentPrefab;
    }
}
