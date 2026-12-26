using UnityEngine;

[CreateAssetMenu(menuName = "Data/Battle Ruleset")]
public sealed class BattleRuleset : ScriptableObject
{
    [Header("Forecast")]
    [Range(10, 200)] public int autoResolveForecastSamples = 50;
    [Min(1f)] public float autoResolveForecastBudgetMs = 6f;

    [Header("Rounds")]
    public int maxRounds = 12;
    public BattleSide firstActiveSide = BattleSide.Attacker;

    [Header("Deployment")]
    public int maxInitialUnitsPerSide = 6;
    public int deploymentDepthCells = 3;

    [Header("Map Size")]
    [Min(1)] public int smallBattleRadius = 9;
    [Min(1)] public int mediumBattleRadius = 12;
    [Min(1)] public int largeBattleRadius = 12;
    public int smallMapMinCells = 19;
    public int smallMapMaxCells = 25;
    public int mediumMapMinCells = 30;
    public int mediumMapMaxCells = 40;
    public int largeMapMinCells = 45;
    public int largeMapMaxCells = 61;
    public int hugeMapMinCells = 60;
    public int hugeMapMaxCells = 80;

    [Header("Movement")]
    public int riverEnterCost = 1;
    public int uphillCost = 1;
    public int cliffDeltaThreshold = 2;
    public int forestMoveCostHeavy = 2;
    public int forestMoveCostDefault = 1;

    [Header("Combat")]
    [Tooltip("Damage is attack minus defense with a minimum of 1 (see CombatDamageFormula). These multipliers scale attack or defense before the subtraction.")]
    public float highGroundAttackMultiplier = 1.10f;
    public float highGroundDefenseMultiplier = 1.10f;
    public float defendMultiplier = 1.20f;
    public float softCoverDefenseMultiplier = 1.12f;
    public float hardCoverDefenseMultiplier = 1.25f;
    public float exposedDefenseMultiplier = 0.85f;

    [Header("Reinforcements")]
    public int reinforcementRadius = 3;
    public int reinforcementStartRound = 2;

    [Header("Safety")]
    public int maxGenerationAttempts = 6;
    public int maxAutoResolveCommandsPerRound = 512;
    public int maxAutoResolveTotalCommands = 4096;

    public int GetTargetCellCount(int participantCount, System.Random rng = null)
    {
        rng ??= new System.Random(0);
        if (participantCount <= 4)
            return rng.Next(smallMapMinCells, smallMapMaxCells + 1);
        if (participantCount <= 8)
            return rng.Next(mediumMapMinCells, mediumMapMaxCells + 1);
        if (participantCount <= 14)
            return rng.Next(largeMapMinCells, largeMapMaxCells + 1);
        return rng.Next(hugeMapMinCells, hugeMapMaxCells + 1);
    }

    public int GetBattleRadius(int participantCount) => participantCount <= 4
        ? Mathf.Max(1, smallBattleRadius)
        : participantCount <= 10 ? Mathf.Max(1, mediumBattleRadius) : Mathf.Max(1, largeBattleRadius);
}
