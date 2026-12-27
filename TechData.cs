// Assets/Scripts/Data/TechData.cs
using UnityEngine;
using System;

// Values are serialized by assets and saves. Never renumber them; 6 belonged to the retired Dark Age.
public enum TechAge
{
    PaleolithicAge = 0,
    NeolithicAge = 1,
    CopperAge = 2,
    BronzeAge = 3,
    IronAge = 4,
    ClassicalAge = 5,
    FeudalAge = 7,
    CastleAge = 8,
    RenaissanceAge = 9,
    ColonialAge = 10,
    EnlightenmentAge = 11,
    SteamAge = 12,
    GildedAge = 13,
    ModernAge = 14,
    InformationAge = 15,
    NanoAge = 16,
    SolarAge = 17,
    InterstellarAge = 18,
    GalacticAge = 19
}

public static class TechAges
{
    public static readonly TechAge[] Ordered = (TechAge[])Enum.GetValues(typeof(TechAge));

    public static TechAge Next(TechAge age)
    {
        foreach (var candidate in Ordered)
            if (candidate > age) return candidate;
        return Ordered[Ordered.Length - 1];
    }

    public static int CountInRange(TechAge start, TechAge end)
    {
        int count = 0;
        foreach (var age in Ordered)
            if (age >= start && age <= end) count++;
        return Math.Max(1, count);
    }

    public static int IndexInRange(TechAge start, TechAge age)
    {
        int index = 0;
        foreach (var candidate in Ordered)
            if (candidate >= start && candidate < age) index++;
        return index;
    }
}

public enum TechCategory
{
    General,
    Military,
    Economic,
    Cultural,
    Religious,
    Scientific,
    Infrastructure,
    Political
}

[CreateAssetMenu(fileName = "NewTechData", menuName = "Data/Technology Data")]
public class TechData : ScriptableObject
{
    [Header("Identification")]
    public string techName;
    public TechAge techAge;

    [TextArea]
    public string description;

    [Header("Visual & Tree Layout")]
    [Tooltip("Icon sprite for the tech tree")]
    public Sprite techIcon;
    [Tooltip("Hint for vertical positioning within dependency layer (0=top, higher=bottom)")]
    public int positionHint = 0;
    [Tooltip("Group related techs together")]
    public TechCategory category = TechCategory.General;
    [Tooltip("Custom color for this tech node (optional)")]
    public Color techColor = Color.white;

    [Header("Cost & Requirements")]
    public int scienceCost;
    public TechData[] requiredTechnologies;
    public CultureData[] requiredCultures;      // ← new: culture prereqs
    public int requiredCityCount;
    public Biome[] requiredControlledBiomes;

    [Header("Victory")]
    [Tooltip("Legacy flag. Science Victory now requires researching the complete technology tree; this flag no longer ends the game.")]
    public bool IsVictoryTech = false;

    [Header("Unlocks & Bonuses")]
    // REMOVED: All unlocked arrays - availability now controlled ONLY by requiredTechs in the respective data classes
    // Equipment availability: EquipmentData.requiredTechs
    // Building availability: BuildingData.requiredTechs  
    // Unit availability: CombatUnitData.requiredTechs / WorkerUnitData.requiredTechs
    // Improvement availability: ImprovementData.requiredTechs
    // Policy availability is now controlled solely by requiredTechs/requiredCultures/requiredGovernments in PolicyData
    // Government availability is controlled solely by GovernmentData.requiredTechs
    public ReligionData[] unlockedReligions;
    public LeaderData[] unlockedLeaders;
    
    [Tooltip("Whether this technology unlocks pantheon founding and religion mechanics")]
    public bool unlocksReligion;
    public float attackBonus;                   // e.g. +10% attack
    public float meleeAttackBonus;              // e.g. +10% melee attack
    public float rangedAttackBonus;             // e.g. +10% ranged attack
    public float cityAttackBonus;               // e.g. +10% city attack
    public float defenseBonus;                  // e.g. +10% defense
    public float movementBonus;                 // e.g. +1 move point
    public float foodModifier;                  // Percentage modifier (e.g. 0.1 = +10%)
    public float productionModifier;            // Percentage modifier (e.g. 0.1 = +10%)
    public float goldModifier;                  // Percentage modifier (e.g. 0.1 = +10%)
    public float scienceModifier;               // Percentage modifier (e.g. 0.1 = +10%)
    public float cultureModifier;               // Percentage modifier (e.g. 0.1 = +10%)
    public float faithModifier;                 // Percentage modifier (e.g. 0.1 = +10%)
    public float policyPointsModifier;          // Percentage modifier (e.g. 0.1 = +10%)
    [Min(0), Tooltip("Additive population capacity for every owned Band.")]
    public int bandPopulationCapacityBonus;
    [Min(0), Tooltip("Additional Band population growth points per encamped turn.")]
    public int bandPopulationGrowthBonus;
    [Min(0), Tooltip("Extra food before multipliers when a Band forages.")]
    public int bandForagingBonus;
    [Min(0), Tooltip("Extra units of each resource when a Band gathers.")]
    public int bandGatheringBonus;
    [Min(0), Tooltip("Flat winter attrition resistance for every owned Band.")]
    public int bandWinterResistanceBonus;
    [Tooltip("Percent bonus to food from killed animals. 0.10 = +10%.")]
    public float huntingYieldModifier;
    [Min(0), Tooltip("Extra food from each animal caught in an owned trap.")]
    public int trappingFoodBonus;

    [Header("Flat Bonuses")]
    [Tooltip("Flat food bonus per turn (e.g. +2 food per turn)")]
    public int flatFoodBonus;
    [Tooltip("Flat production bonus per turn (e.g. +2 production per turn)")]
    public int flatProductionBonus;
    [Tooltip("Flat gold bonus per turn (e.g. +3 gold per turn)")]
    public int flatGoldBonus;
    [Tooltip("Flat science bonus per turn (e.g. +2 science per turn)")]
    public int flatScienceBonus;
    [Tooltip("Flat culture bonus per turn (e.g. +1 culture per turn)")]
    public int flatCultureBonus;
    [Tooltip("Flat faith bonus per turn (e.g. +1 faith per turn)")]
    public int flatFaithBonus;

    [Tooltip("Flat policy points bonus per turn (e.g. +1 policy point per turn)")]
    public int flatPolicyPointsBonus;

    [Header("Targeted Bonuses")]
    [Tooltip("Per-unit stat bonuses granted by this technology.")]
    public UnitStatBonus[] unitBonuses;
    [Tooltip("Unit-training production modifiers granted by this technology. Can affect all units, one combat/worker unit, or a combat category such as Spearman.")]
    public UnitProductionModifier[] unitProductionModifiers;
    [Tooltip("Per-unit per-turn yield bonuses granted by this technology.")]
    public UnitYieldBonus[] unitYieldBonuses;
    [Tooltip("Per-worker stat bonuses granted by this technology.")]
    public WorkerUnitStatBonus[] workerBonuses;
    [Tooltip("Per-worker per-turn yield bonuses granted by this technology.")]
    public WorkerUnitYieldBonus[] workerYieldBonuses;
    [Tooltip("Flat work points added to ALL worker units when this technology is researched.")]
    public int allWorkersWorkPoints = 0;

    // Backwards-compatible aliases for older code that referenced globalWorkerWorkBonus/globalWorkerWorkModifier
    // These expose the same flat value and a zero multiplier to avoid changing runtime behavior.
    public int globalWorkerWorkBonus => allWorkersWorkPoints;
    public float globalWorkerWorkModifier => 0f;
    [Tooltip("Per-equipment stat bonuses granted by this technology.")]
    public EquipmentStatBonus[] equipmentBonuses;
    [Tooltip("Per-equipment per-turn yield bonuses granted by this technology (applies when equipped).")]
    public EquipmentYieldBonus[] equipmentYieldBonuses;
    [Tooltip("Per-tile yield bonuses granted by this technology. Filters can target terrain, resources, improvements, and more.")]
    public TileYieldBonus[] tileYieldBonuses;
    [Tooltip("Per-improvement yield bonuses granted by this technology.")]
    public ImprovementYieldBonus[] improvementBonuses;
    [Tooltip("Per-building yield bonuses granted by this technology.")]
    public BuildingYieldBonus[] buildingBonuses;
    [Tooltip("Per-city yield, defense, and happiness bonuses granted by this technology.")]
    public CityYieldBonus[] cityBonuses;
    [Tooltip("Modifiers to per-turn city unhappiness caused by citizens following religions other than the state religion.")]
    public NonStateReligionUnhappinessModifier[] nonStateReligionUnhappinessModifiers;
    [Tooltip("Disease modifiers granted by this technology.")]
    public DiseaseModifierBonus[] diseaseBonuses;
    [Tooltip("Attrition modifiers granted by this technology.")]
    public AttritionModifierBonus[] attritionBonuses;
    [Tooltip("Generic yield bonuses for other ScriptableObject targets (e.g., districts).")]
    public GenericYieldBonus[] genericYieldBonuses;

    [Header("Herd Modifiers")]
    [Tooltip("Reduces the percent of herd animals lost to starvation (e.g., 0.05 = -5 percentage points)")]
    public float herdStarvationPercentReduction = 0f;
    [Tooltip("Per-herd per-turn yield bonuses granted by this technology (can filter by animal species).")]
    public HerdYieldBonus[] herdYieldBonuses;
    [Tooltip("If true, this technology enables the Herding game mechanic for the civ that researches it.")]
    public bool enablesHerding = false;

    [Header("Environmental Immunities")]
    [Tooltip("If true, this technology protects the civilization's eligible units from mosquito damage.")]
    public bool preventsMosquitoDamage = false;

    [Header("Governor Bonuses")]
    public int additionalGovernorSlots;
    public GovernorTrait[] unlockedGovernorTraits;

    [Header("Unit & Building Limits")]
    [Tooltip("Increases the limit for specific units/buildings")]
    public UnitLimitModifier[] unitLimitModifiers;
    public BuildingLimitModifier[] buildingLimitModifiers;
    [Tooltip("Increases city building slot capacity by slot type.")]
    public CitySlotModifier[] citySlotModifiers;

    [Header("Cities & Settlement")]
    [Tooltip("How much this technology increases the maximum number of cities a civilization may found. Use 1 on the first sedentary tech to allow the first city." )]
    public int cityCapIncrease = 0;
    [Tooltip("How much this technology increases the maximum number of pantheons a civilization may found.")]
    public int pantheonCapIncrease = 0;

    [Header("Army Capacity")]
    [Tooltip("If true, this technology increases the number of units that can belong to one campaign army.")]
    public bool unlocksUnitStacking = false;
    [Tooltip("Maximum units per army granted by this technology. The highest researched value wins.")]
    [Range(4, 12)]
    public int unitStackSizeGranted = 4;
}
