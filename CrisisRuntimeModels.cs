using System;
using System.Collections.Generic;

[Flags]
public enum CrisisActorTag
{
    None=0, Predator=1, Cannibal=2, Barbarian=4, Rebel=8, CoupRebel=16,
    Revolutionary=32, Terrorist=64, IndependenceRebel=128, RobotUprising=256,
    Mutant=512, Alien=1024
}

[Serializable] public class CrisisOccurrenceRecord
{
    public string crisisIdentity;
    public int occurrenceCount;
    public int lastTriggerTurn = -1;
    public int lastResolutionTurn = -1;
}

[Serializable] public class CrisisBaselineSnapshot
{
    public int civilizationIndex, population, cityCount, buildingCount, improvementCount, farms;
    public int militaryUnits, robotUnits, gold, food, startingTradeRoutes;
    public float tradeIncome, goldIncome, averageOrder, averageHappiness;
    /// <summary>Head count: 10 per city level plus every Band member. Zero in saves made before Bands were tracked.</summary>
    public int people, bandCount, bandPopulation;
}

[Serializable] public class CrisisActorCountSnapshot
{
    public CrisisActorTag tag;
    public int count;
}

[Serializable] public class CrisisRuntimeContext
{
    public string crisisIdentity;
    public List<int> targetCivilizationIndices = new List<int>();
    public int targetCityId = -1, targetContinentId = -1, overlordIndex = -1, subjectIndex = -1;
    public bool hasTargetCityLocation;
    public int targetCityPlanetIndex, targetCityTileIndex;
    public int triggerTurn;
    public string riskExplanation;
    public float resolvedRisk;
    public List<int> spawnedActorIds = new List<int>();
    public List<CrisisActorCountSnapshot> actorCountsAtActivation = new List<CrisisActorCountSnapshot>();
    public List<int> integratedActorIds = new List<int>();
    public List<int> spawnerActorIds = new List<int>();
    public List<int> alienSettlementCivilizationIndices = new List<int>();
    public List<int> damagedInfrastructureIds = new List<int>();
    public List<CrisisInfrastructureRecord> infrastructureStates = new List<CrisisInfrastructureRecord>();
    public List<CrisisBaselineSnapshot> baselines = new List<CrisisBaselineSnapshot>();
    public List<CrisisProjectProgress> projectProgress = new List<CrisisProjectProgress>();
    public List<CrisisAttributedLoss> attributedLosses = new List<CrisisAttributedLoss>();
    public List<CrisisNarrativeSnapshot> narrativeSnapshots = new List<CrisisNarrativeSnapshot>();
    public AsteroidThreatState asteroidState;
}

[Serializable] public class AsteroidThreatState
{
    public int planetIndex;
    public int targetContinentId = -1, impactTileIndex = -1, impactTurn = -1;
    public bool intercepted;
    public int interceptionTurn = -1;
    public bool impactResolved;
    public int epicenterRadius = 1, severeRadius = 3, disruptionRadius = 6;
    public List<AsteroidCityPreparation> cityPreparations = new List<AsteroidCityPreparation>();
}

[Serializable] public class AsteroidCityPreparation
{
    public int cityId;
    public bool hasCityLocation;
    public int cityPlanetIndex, cityTileIndex;
    public bool sheltersCompleted, infrastructureHardeningCompleted;
}

[Serializable] public class CrisisNarrativeSnapshot
{
    public int civilizationIndex;
    public string factionName, demand, factionDemandSummary, primaryGrievance;
    public int distinctDemandCount;
}

[Serializable] public class CrisisInfrastructureRecord
{
    public int planetIndex;
    public int tileIndex;
    public ImprovementManager.CrisisImprovementState state;
    public int warningUntilTurn;
    /// <summary>Set for a disabled city building; empty for a tile improvement.</summary>
    public string buildingName;
    public int civilizationIndex = -1;
}

/// <summary>Ownerless crisis units are not part of the civilization save, so the crisis stores them itself.</summary>
[Serializable] public class CrisisActorSaveData
{
    public string unitName;
    public string unitStableId, persistentId;
    public int planetIndex, tileIndex, health, originalOwnerIndex = -1;
    public CrisisActorTag tags;
    public bool isSpawner;
}

[Serializable] public class CrisisProjectProgress
{
    public string projectName;
    public int civilizationIndex;
    public int cityId = -1;
    public bool hasCityLocation;
    public int cityPlanetIndex, cityTileIndex;
    public int productionInvested;
    public int resolvedProductionCost;
    public bool completed;
}

[Serializable] public class CrisisAttributedLoss
{
    public enum LossKind { Unit, Worker, Population, City, Building, Improvement, BandDestroyed, BandCaptured, Starvation }
    public LossKind kind;
    public int victimCivilizationIndex = -1;
    public int sourceActorId = -1;
    public CrisisActorTag sourceTags;
    public int amount = 1;
    public int turn;
}

public static class CrisisEligibility
{
    public static bool IsConstitutional(GovernmentData government) => government != null
        && (government.archetypes & GovernmentArchetypeFlags.Representative) != 0
        && (government.archetypes & GovernmentArchetypeFlags.CollectiveMind) == 0;
    public static bool IsConventionalCoup(GovernmentData government) => government != null
        && (government.archetypes & GovernmentArchetypeFlags.CollectiveMind) == 0
        && (government.archetypes & GovernmentArchetypeFlags.Representative) == 0
        && (government.archetypes & (GovernmentArchetypeFlags.CentralizedExecutive | GovernmentArchetypeFlags.Oligarchic | GovernmentArchetypeFlags.Clerical | GovernmentArchetypeFlags.HereditaryExecutive)) != 0;
}

public static class CrisisOccurrenceRules
{
    public static bool CanTrigger(CrisisData crisis, CrisisOccurrenceRecord record, int turn, bool presentInLegacyHistory=false)
    {
        if (crisis == null) return false;
        int occurrenceCount = record != null ? record.occurrenceCount : 0;
        if (presentInLegacyHistory && occurrenceCount == 0)
            occurrenceCount = 1;

        if (crisis.repeatMode == CrisisData.CrisisRepeatMode.OneTime)
            return occurrenceCount == 0;
        if (crisis.maximumOccurrences > 0 && occurrenceCount >= crisis.maximumOccurrences)
            return false;
        if (occurrenceCount == 0)
            return true;

        // Old saves may record completion only in the legacy history set, without a
        // resolution turn. Treat that entry as a completed occurrence; without a
        // timestamp, only a zero-cooldown repeat can safely be admitted.
        if (record == null || record.lastResolutionTurn < 0)
            return crisis.cooldownTurns <= 0;
        return turn >= record.lastResolutionTurn
            && (long)turn - record.lastResolutionTurn >= crisis.cooldownTurns;
    }
}

public static class CrisisSchedulingPriority
{
    public static int Compare(CrisisData left, CrisisData right)
    {
        if (ReferenceEquals(left, right))
            return 0;
        if (left == null)
            return 1;
        if (right == null)
            return -1;

        int priorityCompare = right.automaticSchedulingPriority.CompareTo(left.automaticSchedulingPriority);
        if (priorityCompare != 0)
            return priorityCompare;

        int earliestCompare = left.earliestTurn.CompareTo(right.earliestTurn);
        if (earliestCompare != 0)
            return earliestCompare;

        int latestLeft = left.latestTurn > 0 ? left.latestTurn : int.MaxValue;
        int latestRight = right.latestTurn > 0 ? right.latestTurn : int.MaxValue;
        int latestCompare = latestLeft.CompareTo(latestRight);
        if (latestCompare != 0)
            return latestCompare;

        return string.Compare(left.crisisName, right.crisisName, StringComparison.OrdinalIgnoreCase);
    }
}
