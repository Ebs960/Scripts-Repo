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
    public bool hasPackedThisTurn;
    public bool hasEncampedThisTurn;
    public float populationGrowthRemainder;
    public int moveOrderDestination = -1;
    public List<int> moveOrderPath = new List<int>();
    public int moveOrderNextStep;
    public int population;
    public int populationGrowthProgress;
    public int foodReserve; // Legacy saves only; transferred to civilization food on load.
    public int consecutiveStarvationTurns;
    public int coldTurns;
    public int fireState; // zero is a burning fire, as in saves from before there was fuel
    public int fireFuel;
    public int storedWood;
    public bool stockpileClosed;
    public float foodRemainder;
    public List<string> builtStructureIds = new List<string>();
    public string queuedStructureId;
    public string queuedCombatUnitDataId;
    public string queuedEquipmentId;
    public int productionProgress;
    public List<string> garrisonCombatUnitPersistentIds = new List<string>();
    public BandPeopleSaveData people = new BandPeopleSaveData();
    public bool hasAttackedThisTurn;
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
    public int capacity;
    public int regenerationAmount;
    public int regenerationTurns;
}

/// <summary>Shared, planet-scoped supplies; only locations that have been gathered are stored.</summary>
public sealed class BandGatheringSupply
{
    private readonly Dictionary<(int planet, int tile, string resource), BandGatheringSupplySaveData> supplies =
        new Dictionary<(int, int, string), BandGatheringSupplySaveData>();

    public int Available(int planet, int tile, ResourceData resource, int turn)
    {
        return Available(planet, tile, resource.name, turn, resource.bandGatheringSupply,
            resource.bandGatheringRegenerationAmount, resource.bandGatheringRegenerationTurns);
    }

    public int Take(int planet, int tile, ResourceData resource, int turn, int requested)
    {
        return Take(planet, tile, resource.name, turn, requested, resource.bandGatheringSupply,
            resource.bandGatheringRegenerationAmount, resource.bandGatheringRegenerationTurns);
    }

    public int Available(int planet, int tile, string key, int turn, int capacity,
        int regenerationAmount, int regenerationTurns)
    {
        if (!supplies.TryGetValue((planet, tile, key), out var stock))
            return Math.Max(0, capacity);
        Update(stock, turn, capacity, regenerationAmount, regenerationTurns);
        return stock.remaining;
    }

    public int Take(int planet, int tile, string key, int turn, int requested, int capacity,
        int regenerationAmount, int regenerationTurns)
    {
        if (requested <= 0) return 0;
        var stock = GetOrCreate(planet, tile, key, turn, capacity, regenerationAmount, regenerationTurns);
        Update(stock, turn, capacity, regenerationAmount, regenerationTurns);
        int taken = Math.Min(requested, stock.remaining);
        stock.remaining -= taken;
        return taken;
    }

    /// <summary>Uses a tile once. It fills up again completely once it has been left alone for the given number of turns.</summary>
    public bool UseAndRest(int planet, int tile, string key, int turn, int uses, int restTurns)
    {
        if (Take(planet, tile, key, turn, 1, uses, uses, restTurns + 1) != 1) return false;
        supplies[(planet, tile, key)].lastRecoveryTurn = turn;
        return true;
    }

    public int UsesLeft(int planet, int tile, string key, int turn, int uses, int restTurns) =>
        Available(planet, tile, key, turn, uses, uses, restTurns + 1);

    /// <summary>Turns until a tile that was used up can be used again.</summary>
    public int TurnsUntilRested(int planet, int tile, string key, int turn, int restTurns) =>
        supplies.TryGetValue((planet, tile, key), out var stock) ? Math.Max(1, stock.lastRecoveryTurn + restTurns + 1 - turn) : 0;

    private BandGatheringSupplySaveData GetOrCreate(int planet, int tile, string key, int turn,
        int capacity, int regenerationAmount, int regenerationTurns)
    {
        if (!supplies.TryGetValue((planet, tile, key), out var stock))
        {
            stock = new BandGatheringSupplySaveData
            {
                planetIndex = planet,
                tileIndex = tile,
                resourceAssetName = key,
                remaining = Math.Max(0, capacity),
                lastRecoveryTurn = turn,
                capacity = Math.Max(0, capacity),
                regenerationAmount = Math.Max(0, regenerationAmount),
                regenerationTurns = Math.Max(1, regenerationTurns)
            };
            supplies.Add((planet, tile, key), stock);
        }
        return stock;
    }

    private static void Update(BandGatheringSupplySaveData stock, int turn,
        int capacity, int regenerationAmount, int regenerationTurns)
    {
        stock.capacity = Math.Max(0, capacity);
        stock.regenerationAmount = Math.Max(0, regenerationAmount);
        stock.regenerationTurns = Math.Max(1, regenerationTurns);
        stock.remaining = Math.Max(0, Math.Min(stock.capacity, stock.remaining));
        if (stock.remaining >= stock.capacity)
        {
            stock.lastRecoveryTurn = turn;
            return;
        }
        int interval = stock.regenerationTurns;
        int elapsed = Math.Max(0, turn - stock.lastRecoveryTurn);
        int ticks = elapsed / interval;
        if (ticks == 0) return;
        long recovered = (long)ticks * stock.regenerationAmount;
        stock.remaining = (int)Math.Min(stock.capacity, stock.remaining + recovered);
        stock.lastRecoveryTurn = stock.remaining == stock.capacity ? turn : stock.lastRecoveryTurn + ticks * interval;
    }

    public List<BandGatheringSupplySaveData> Export()
    {
        var result = new List<BandGatheringSupplySaveData>();
        foreach (var stock in supplies.Values)
            result.Add(new BandGatheringSupplySaveData
            {
                planetIndex = stock.planetIndex, tileIndex = stock.tileIndex, resourceAssetName = stock.resourceAssetName,
                remaining = stock.remaining, lastRecoveryTurn = stock.lastRecoveryTurn, capacity = stock.capacity,
                regenerationAmount = stock.regenerationAmount, regenerationTurns = stock.regenerationTurns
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
                remaining = stock.remaining, lastRecoveryTurn = stock.lastRecoveryTurn, capacity = stock.capacity,
                regenerationAmount = stock.regenerationAmount, regenerationTurns = stock.regenerationTurns
            };
        }
    }
}
