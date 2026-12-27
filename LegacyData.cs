using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A Legacy is a long-term bonus earned by completing missions.
/// Civilizations can earn many but only promote a limited number at a time.
/// Promoted legacies apply stat bonuses and shift governor/vassal opinions on policies and governments.
/// </summary>
[CreateAssetMenu(fileName = "New Legacy", menuName = "Data/Legacy Data")]
public class LegacyData : ScriptableObject
{
    [Header("Identity")]
    public string legacyName;
    public Sprite icon;
    [TextArea(3, 6)]
    public string description;
    [TextArea(4, 10)]
    public string flavorText;
    public Sprite bannerImage;

    [Header("Stat Bonuses (while promoted)")]
    public float attackBonus;
    public float meleeAttackBonus;
    public float rangedAttackBonus;
    public float cityAttackBonus;
    public float defenseBonus;
    public float movementBonus;
    [Tooltip("Percentage modifier (e.g. 0.1 = +10%)")]
    public float attackModifier;
    [Tooltip("Percentage modifier (e.g. 0.1 = +10%)")]
    public float meleeAttackModifier;
    [Tooltip("Percentage modifier (e.g. 0.1 = +10%)")]
    public float rangedAttackModifier;
    [Tooltip("Percentage modifier (e.g. 0.1 = +10%)")]
    public float cityAttackModifier;
    [Tooltip("Percentage modifier (e.g. 0.1 = +10%)")]
    public float defenseModifier;
    [Tooltip("Percentage modifier (e.g. 0.1 = +10%)")]
    public float movementModifier;
    public float foodModifier;
    public float productionModifier;
    public float goldModifier;
    public float scienceModifier;
    public float cultureModifier;
    public float faithModifier;

    [Header("Reusable Targeted Bonuses")]
    public UnitStatBonus[] unitBonuses;
    public WorkerUnitStatBonus[] workerBonuses;
    public UnitProductionModifier[] unitProductionModifiers;
    public ImprovementYieldBonus[] improvementBonuses;
    public ImprovementWorkBonus[] improvementWorkBonuses;
    public DiseaseModifierBonus[] diseaseBonuses;
    public AttritionModifierBonus[] attritionBonuses;
    public LegacyInstitutionModifiers institutions = new LegacyInstitutionModifiers();

    [Header("Building Yield Bonuses")]
    [Tooltip("Per-building yield/stat bonuses granted while this legacy is promoted. Can target exact buildings or building categories.")]
    public BuildingYieldBonus[] buildingBonuses;

    [Header("City Bonuses")]
    [Tooltip("Per-city yield, defense, and happiness bonuses granted while this legacy is promoted.")]
    public CityYieldBonus[] cityBonuses;

    [Header("Religion Unhappiness")]
    [Tooltip("Legacy modifiers to per-turn city unhappiness caused by citizens following religions other than the state religion.")]
    public NonStateReligionUnhappinessModifier[] nonStateReligionUnhappinessModifiers;

    [Header("Governor & Vassal Influence")]
    [Tooltip("How this legacy shifts opinions on specific policies")]
    public PolicyBias[] policyBiases;

    [Tooltip("How this legacy shifts opinions on specific governments")]
    public GovernmentBias[] governmentBiases;

    [Tooltip("Personality-based multipliers on the above biases")]
    public PersonalityBiasMultiplier[] personalityMultipliers;

    [Tooltip("Optional ongoing satisfaction effects on matching factions while this Legacy is promoted.")]
    public FactionAffinity[] factionAffinities;

    // ─────────────────────────────────────────────
    //  Inner types (keeps everything in one file)
    // ─────────────────────────────────────────────

    [System.Serializable]
    public class PolicyBias
    {
        public PolicyData policy;
        [Range(-50f, 50f)]
        [Tooltip("+ opinion if this policy is active, − if it's absent (or vice versa)")]
        public float opinionModifier;
        [TextArea(1, 3)]
        public string reason;
    }

    [System.Serializable]
    public class GovernmentBias
    {
        public GovernmentData government;
        [Range(-50f, 50f)]
        public float opinionModifier;
        [TextArea(1, 3)]
        public string reason;
    }

    [System.Serializable]
    public class PersonalityBiasMultiplier
    {
        public PersonalityTrait trait;
        [Tooltip("Multiplier on all opinion biases for governors with this trait. 1.5 = 50% stronger, 0.5 = 50% weaker")]
        public float multiplier = 1f;
    }

    [System.Serializable]
    public class FactionAffinity
    {
        public FactionAlignment alignment;
        [Range(-20f, 20f)] public float satisfactionModifier;
    }
}

[System.Serializable]
public class LegacyInstitutionModifiers
{
    public float unrestModifier, corruptionModifier, administrativeEfficiencyModifier, policyPointGenerationModifier;
    public float domesticTradeModifier, foreignTradeModifier, militaryUpkeepModifier;
    public float cyberDefenseModifier, espionageDefenseModifier;
    public float subjectLibertyGrowthModifier, subjectOpinionModifier, subjectTributeModifier;
    public float governorOpinionModifier, diplomaticOpinionModifier, populationGrowthModifier;
    public float raidYieldModifier, huntingForagingYieldModifier, huntingYieldModifier;
}
