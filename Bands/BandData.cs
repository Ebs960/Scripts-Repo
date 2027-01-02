using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public sealed class StartingBandGarrisonEntry
{
    public CombatUnitData unit;
    [Min(1)] public int count = 1;
}

[Serializable]
public sealed class BandVisualOverride
{
    public CivData civilization;
    public GameObject packedVisual;
    public GameObject encampedVisual;
}

/// <summary>A deposit a packed Band can collect from its current tile.</summary>
[Serializable]
public sealed class BandGatherableResource
{
    public ResourceData resource;
    [Tooltip("Optional technology required before this resource can be gathered.")]
    public TechData requiredTech;
    [Min(1)] public int amount = 1;
}

[Serializable]
public sealed class BandBiomeSupplyRule
{
    public Biome biome;
    [Tooltip("Off where the land itself feeds no one. Berries and other wild food can still be picked there.")]
    public bool canForage = true;
    [Min(0), Tooltip("Zero where no wood lies around. How much a Band brings in is set for the whole Band, not here.")] public int scavengedWoodAmount;
}

/// <summary>Authoring data for a mobile, non-combat proto-settlement.</summary>
[CreateAssetMenu(fileName = "NewBandData", menuName = "Data/Band Data")]
public sealed class BandData : ScriptableObject
{
    [Header("Identity")]
    public string id;
    public string displayName = "Band";
    [TextArea] public string description;
    public Sprite icon;
    public GameObject prefab;

    [Header("Population and civilization food upkeep")]
    [Min(1)] public int startingPopulation = 30;
    [Min(1)] public int maximumPopulation = 40;
    [Min(1)] public int growthPointsPerPopulation = 5;
    [Min(0)] public int foodCostPerPopulation = 5;
    [Min(0)] public int encampedGrowthPointsPerTurn = 1;
    [Min(0)] public int positiveFoodSurplusGrowthBonus = 1;
    [Min(0)] public int baseFoodConsumptionPerTurn = 1;
    [Min(1)] public int populationPerFoodUnit = 10;
    [Min(0)] public int starvationGraceTurns = 2;
    [Range(0f, 1f)] public float populationLossPctPerStarvingTurn = .1f;
    [Min(1)] public int collapseAfterStarvationTurns = 8;

    [Header("Campaign actions")]
    [Min(0)] public int movementPoints = 2;
    [Min(0)] public int packMovementCost = 1;
    [Min(0)] public int encampMovementCost = 1;
    [Min(1)] public int forageMovementCost = 1;
    [Min(0)] public int baseForageFood = 5;
    [Min(1), Tooltip("How often a tile can be foraged before it is picked clean. All Bands share it.")]
    public int foragesPerTile = 2;
    [Min(1), Tooltip("Turns without foraging a tile needs until it is full again.")]
    public int forageRestTurns = 3;
    public List<BandBiomeSupplyRule> biomeSupplyRules = new List<BandBiomeSupplyRule>();
    [Range(0f, 1f), Tooltip("Share of the forage lost in an ordinary winter. Berries and other wild food are spared. A harsher crisis penalty replaces it.")]
    public float winterForagePenalty = .4f;
    [Range(0f, 1f), Tooltip("Share of the catch lost in an ordinary winter. A harsher crisis penalty replaces it.")]
    public float winterFishingPenalty = .1f;
    [Tooltip("Technology that enables the Fish action next to open water.")]
    public TechData fishingTechnology;
    [Min(1)] public int fishingMovementCost = 1;
    [Min(0)] public int baseFishingFood = 4;
    [Min(1)] public int gatherMovementCost = 1;
    [Tooltip("Wood resource gathered from local deposits or configured biome scavenging.")]
    public ResourceData gatheringWood;
    public List<BandGatherableResource> gatherableResources = new List<BandGatherableResource>();
    [Tooltip("With this technology a Band brings in more wood.")]
    public TechData woodCuttingTechnology;
    [Min(0)] public int woodBeforeCutting = 1;
    [Min(0), Tooltip("Away from real forest.")] public int woodAfterCutting = 2;
    [Min(0), Tooltip("On a tile of real forest, with the technology.")] public int woodFromForest = 3;
    [Min(1), Tooltip("Turns until a tile has wood again. All Bands share it.")] public int woodRestTurns = 4;
    [Tooltip("Gathered in swamps and along rivers and lakes.")]
    public ResourceData reeds;
    [Min(1)] public int reedsRestTurns = 4;
    [Min(0)] public int visionRange = 2;

    [Header("Battle")]
    [Tooltip("The people of the Band as a unit in battles. If they fall, the Band is lost.")]
    public CombatUnitData peopleUnit;

    [Header("Garrison and production")]
    [Min(0)] public int baseGarrisonCapacity = 4;
    public List<StartingBandGarrisonEntry> startingGarrison = new List<StartingBandGarrisonEntry>();
    public BandStructureData campfireStructure;
    public List<BandStructureData> allowedStructures = new List<BandStructureData>();
    public List<CombatUnitData> allowedMilitaryRecruitment = new List<CombatUnitData>();

    [Header("Empire yields")]
    public BandYieldSet packedYields;
    public BandYieldSet encampedYields;

    [Header("Settlement conversion")]
    public bool canFoundSettlement = true;
    [Min(1)] public int cityPopulationDivisor = 10;

    [Header("Splinter (found a new Band)")]
    public bool canSplinterNewBand = true;
    [Min(1)] public int splinterMinimumPopulation = 40;
    [Min(1)] public int splinterPopulationCost = 20;
    [Min(0)] public int splinterMovementCost = 1;

    [Header("Presentation")]
    [Tooltip("Technology that reveals the complete campfire on encamped Band visuals.")]
    public TechData fireTechnology;
    public GameObject packedVisual;
    public GameObject encampedVisual;
    [Tooltip("Where the people of a camp sleep before they have built any shelter.")]
    public GameObject sleepingPlaceVisual;
    [Tooltip("Who rests on the sleeping furs as long as there is no shelter. Decoration only.")]
    public BandCampWorker[] sleepers;
    public List<BandVisualOverride> civilizationVisualOverrides = new List<BandVisualOverride>();
}

[Serializable]
public struct BandYieldSet
{
    public int food;
    public int production;
    public int gold;
    public int science;
    public int culture;
    public int faith;
    public int policyPoints;
}
