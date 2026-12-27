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

[Serializable]
public sealed class BandGatheringSupplySaveData
{
    public int planetIndex;
    public int tileIndex;
    public string resourceAssetName;
    public int remaining;
    public int lastRecoveryTurn;
}

/// <summary>Shared, planet-scoped supplies; only locations that have been gathered are stored.</summary>
public sealed class BandGatheringSupply
{
    private readonly Dictionary<(int planet, int tile, string resource), BandGatheringSupplySaveData> supplies =
        new Dictionary<(int, int, string), BandGatheringSupplySaveData>();

    public int Available(int planet, int tile, ResourceData resource, int turn)
    {
        int capacity = Math.Max(0, resource.bandGatheringSupply);
        if (!supplies.TryGetValue((planet, tile, resource.name), out var stock)) return capacity;
        Update(stock, resource, turn);
        return stock.remaining;
    }

    public int Take(int planet, int tile, ResourceData resource, int turn, int requested)
    {
        if (requested <= 0) return 0;
        var key = (planet, tile, resource.name);
        if (!supplies.TryGetValue(key, out var stock))
        {
            stock = new BandGatheringSupplySaveData
            {
                planetIndex = planet, tileIndex = tile, resourceAssetName = resource.name,
                remaining = Math.Max(0, resource.bandGatheringSupply), lastRecoveryTurn = turn
            };
            supplies.Add(key, stock);
        }
        Update(stock, resource, turn);
        int taken = Math.Min(requested, stock.remaining);
        stock.remaining -= taken;
        return taken;
    }

    private static void Update(BandGatheringSupplySaveData stock, ResourceData resource, int turn)
    {
        int capacity = Math.Max(0, resource.bandGatheringSupply);
        stock.remaining = Math.Max(0, Math.Min(capacity, stock.remaining));
        if (stock.remaining >= capacity)
        {
            stock.lastRecoveryTurn = turn;
            return;
        }
        int interval = Math.Max(1, resource.bandGatheringRegenerationTurns);
        int elapsed = Math.Max(0, turn - stock.lastRecoveryTurn);
        int ticks = elapsed / interval;
        if (ticks == 0) return;
        long recovered = (long)ticks * Math.Max(0, resource.bandGatheringRegenerationAmount);
        stock.remaining = (int)Math.Min(capacity, stock.remaining + recovered);
        stock.lastRecoveryTurn = stock.remaining == capacity ? turn : stock.lastRecoveryTurn + ticks * interval;
    }

    public List<BandGatheringSupplySaveData> Export()
    {
        var result = new List<BandGatheringSupplySaveData>();
        foreach (var stock in supplies.Values)
            result.Add(new BandGatheringSupplySaveData
            {
                planetIndex = stock.planetIndex, tileIndex = stock.tileIndex, resourceAssetName = stock.resourceAssetName,
                remaining = stock.remaining, lastRecoveryTurn = stock.lastRecoveryTurn
            });
        return result;
    }

    public void Import(IEnumerable<BandGatheringSupplySaveData> saved)
    {
        supplies.Clear();
        if (saved == null) return;
        foreach (var stock in saved)
        {
            if (stock == null || string.IsNullOrEmpty(stock.resourceAssetName)) continue;
            supplies[(stock.planetIndex, stock.tileIndex, stock.resourceAssetName)] = new BandGatheringSupplySaveData
            {
                planetIndex = stock.planetIndex, tileIndex = stock.tileIndex, resourceAssetName = stock.resourceAssetName,
                remaining = stock.remaining, lastRecoveryTurn = stock.lastRecoveryTurn
            };
        }
    }
}
