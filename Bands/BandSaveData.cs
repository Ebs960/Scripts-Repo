using System;
using System.Collections.Generic;

/// <summary>
/// Save DTO. Garrison entries are persistent CombatUnit IDs only; unit state is never duplicated.
/// Asset IDs are resolved by the host save catalogue.
/// </summary>
[Serializable]
public sealed class BandSaveData
{
    public string persistentId;
    public string bandDataId;
    public int ownerIndex;
    public int planetIndex;
    public int tileIndex;
    public BandState state;
    public int movementPoints;
    public bool hasForagedThisTurn;
    public bool hasFishedThisTurn;
    public bool hasGatheredThisTurn;
    public float populationGrowthRemainder;
    public int moveOrderDestination = -1;
    public List<int> moveOrderPath = new List<int>();
    public int moveOrderNextStep;
    public int population;
    public int populationGrowthProgress;
    public int foodReserve; // Legacy saves only; transferred to civilization food on load.
    public int consecutiveStarvationTurns;
    public List<string> builtStructureIds = new List<string>();
    public string queuedStructureId;
    public string queuedCombatUnitDataId;
    public string queuedEquipmentId;
    public int productionProgress;
    public List<string> garrisonCombatUnitPersistentIds = new List<string>();
}

[Serializable]
public sealed class CivilianAttachmentSaveData
{
    public string workerPersistentId;
    public string attachedArmyFormationId;
}
