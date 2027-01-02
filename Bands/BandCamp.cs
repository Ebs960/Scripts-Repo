using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public enum CampfireState { Burning, Embers, Out, None }

/// <summary>The daily work of a camp: wood for the fire, the wood stockpile, and what a camp passes on to the settlement it becomes.</summary>
public sealed partial class Band
{
    private const int TurnsPerWood = 2; // one Wood burns for two turns, in winter for one
    private const int WoodKeptForBuilding = 2; // the stockpile never fills itself with the last wood of the people
    private const string WoodSupplyKey = "$BandWood", ReedsSupplyKey = "$BandReeds";

    [SerializeField] private CampfireState fireState;
    [SerializeField, Min(0)] private int fireFuel; // turns of wood already laid on the fire
    [SerializeField, Min(0)] private int storedWood;
    [SerializeField] private bool stockpileClosed;
    [SerializeField] private float foodRemainder;

    // ---- the fire ----

    private bool KnowsFire => data == null || data.fireTechnology == null || (owner != null && owner.researchedTechs.Contains(data.fireTechnology));
    private bool HasCampfire => data != null && data.campfireStructure != null && builtStructures.Contains(data.campfireStructure);
    public CampfireState Fire => state == BandState.Encamped && HasCampfire ? fireState : CampfireState.None;
    /// <summary>Turns of wood a turn by the fire costs: one, and two while it is winter.</summary>
    public int FirePerTurn => IsWinter ? 2 : 1;
    public int FireWarmth
    {
        get
        {
            int warmth = HasCampfire ? Mathf.Max(0, data.campfireStructure.winterAttritionResistance) : 0;
            return Fire == CampfireState.Burning ? warmth : Fire == CampfireState.Embers ? warmth / 2 : 0;
        }
    }
    private ResourceData Wood => data != null ? data.gatheringWood : null;
    private int WoodOfThePeople => owner != null && Wood != null ? owner.GetResourceCount(Wood) : 0;
    /// <summary>How many more turns the fire can be fed with the wood there is.</summary>
    public int FireTurnsLeft => Wood == null ? 0 : (fireFuel + TurnsPerWood * (storedWood + WoodOfThePeople)) / FirePerTurn;

    /// <summary>Lays the wood for this turn on the fire: first from the stockpile of the camp, then from the stores of the people.</summary>
    private void FeedFire(bool newFire = false)
    {
        if (Fire == CampfireState.None) return;
        var before = fireState;
        if (Wood == null) fireState = CampfireState.Burning;
        else
        {
            while (fireFuel < FirePerTurn && TakeWood()) fireFuel += TurnsPerWood;
            if (fireFuel >= FirePerTurn)
            {
                fireFuel -= FirePerTurn;
                fireState = CampfireState.Burning;
            }
            else
            {
                fireState = (before == CampfireState.Burning && !newFire) || fireFuel > 0 ? CampfireState.Embers : CampfireState.Out;
                fireFuel = 0;
            }
        }
        RefreshFireVisual();
        if (owner != null && owner.isPlayerControlled && fireState != CampfireState.Burning && (newFire || before != fireState))
            UIManager.Instance?.ShowNotification(fireState == CampfireState.Embers
                ? "A camp has no Wood left. Its fire is down to embers."
                : newFire ? "There is no Wood to light a fire in the camp." : "A campfire has gone out. It needs Wood.");
    }

    private bool TakeWood()
    {
        if (storedWood > 0) { storedWood--; return true; }
        return WoodOfThePeople > 0 && owner.ConsumeResource(Wood, 1);
    }

    /// <summary>Lights the fire again as soon as there is wood for it.</summary>
    private void RelightFire()
    {
        if (Fire != CampfireState.Embers && Fire != CampfireState.Out) return;
        if (Wood == null || storedWood + WoodOfThePeople <= 0) return;
        FeedFire();
        owner?.RecalculateCachedYieldRates();
        NotifyChanged();
    }

    // ---- the wood stockpile ----

    public int StoredWood => storedWood;
    public int WoodCapacity => builtStructures.Where(x => x != null).Sum(x => Mathf.Max(0, x.fuelCapacity));
    public bool FillsStockpile => !stockpileClosed;

    public void SetFillsStockpile(bool fills)
    {
        stockpileClosed = !fills;
        if (fills) StockUpWood();
        NotifyChanged();
    }

    private void StockUpWood()
    {
        if (stockpileClosed || state != BandState.Encamped || Wood == null) return;
        int amount = Mathf.Min(WoodCapacity - storedWood, WoodOfThePeople - WoodKeptForBuilding);
        if (amount <= 0 || !owner.ConsumeResource(Wood, amount)) return;
        storedWood += amount;
        RefreshStockpileVisual();
    }

    /// <summary>Hands the stored wood back to the people and stops filling the stockpile.</summary>
    public void ReleaseStoredWood()
    {
        if (storedWood > 0) owner?.AddResource(Wood, storedWood);
        storedWood = 0;
        stockpileClosed = true;
        RefreshStockpileVisual();
        NotifyChanged();
    }

    private void RefreshStockpileVisual()
    {
        foreach (var visual in structureVisuals)
            if (visual != null && visual.GetComponentInChildren<BandWoodStack>(true) is BandWoodStack stack) stack.Show(storedWood, WoodCapacity);
    }

    // ---- wood and reeds lying around ----

    private bool KnowsWoodCutting => data.woodCuttingTechnology != null && owner.researchedTechs.Contains(data.woodCuttingTechnology);

    /// <summary>Wood one Gather action brings in from a tile, no matter whether the tile is resting. Real forest gives the most.</summary>
    public int WoodOn(HexTileData tile)
    {
        if (data == null || owner == null || Wood == null || tile == null || !tile.isLand) return 0;
        bool forest = tile.resource == Wood;
        if (!forest && (GetBiomeSupplyRule(tile.biome)?.scavengedWoodAmount ?? 0) <= 0) return 0;
        return !KnowsWoodCutting ? data.woodBeforeCutting : forest ? data.woodFromForest : data.woodAfterCutting;
    }

    /// <summary>Reeds stand in swamps and along rivers and lakes.</summary>
    private bool ReedsGrowOn(HexTileData tile, int tileIndex, TileSystem tiles)
    {
        if (data.reeds == null || tile == null || !tile.isLand || tile.isMountain || tile.biome == Biome.Glacier) return false;
        if (tile.biome == Biome.Swamp) return true;
        foreach (int next in tiles.GetNeighbors(tileIndex))
            if (tiles.GetTileData(next) is { } other && (other.isRiver || other.isLake)) return true;
        return false;
    }

    private void AddRestingOption(List<GatheringOption> options, ResourceData resource, int amount, string key, int restTurns, int tileIndex)
    {
        if (amount <= 0 || GameManager.Instance.BandGatheringSupplies.UsesLeft(planetIndex, tileIndex, key, CurrentTurn, 1, restTurns) <= 0) return;
        options.Add(new GatheringOption { resource = resource, available = amount, amount = amount, amountToConsume = amount, restKey = key, restTurns = restTurns });
    }

    /// <summary>Turns until the wood on the Band's tile can be gathered again. Zero when it can be now or there is none.</summary>
    public int WoodRestsFor => GameManager.Instance == null || WoodOn(CurrentTile) <= 0 || GameManager.Instance.BandGatheringSupplies
        .UsesLeft(planetIndex, currentTileIndex, WoodSupplyKey, CurrentTurn, 1, data.woodRestTurns) > 0 ? 0 : GameManager.Instance.BandGatheringSupplies
        .TurnsUntilRested(planetIndex, currentTileIndex, WoodSupplyKey, CurrentTurn, data.woodRestTurns);

    // ---- from camp to settlement ----

    /// <summary>Everything the buildings of the camp give the settlement it becomes.</summary>
    public BandSettlementGift SettlementGift
    {
        get
        {
            var total = new BandSettlementGift();
            var goods = new Dictionary<ResourceData, int>();
            foreach (var structure in builtStructures)
            {
                if (structure == null || !IsWaterRequirementMet(structure)) continue;
                var gift = structure.settlementGift;
                total.population += gift.population;
                total.food += gift.food;
                total.production += gift.production;
                total.foodBuildingProduction += gift.foodBuildingProduction;
                total.culture += gift.culture;
                total.faith += gift.faith;
                foreach (var item in gift.resources ?? System.Array.Empty<ResourceCost>())
                    if (item?.resource != null && item.amount > 0) goods[item.resource] = goods.GetValueOrDefault(item.resource) + item.amount;
            }
            if (Wood != null && storedWood > 0) goods[Wood] = goods.GetValueOrDefault(Wood) + storedWood;
            total.resources = goods.Select(x => new ResourceCost { resource = x.Key, amount = x.Value }).ToArray();
            return total;
        }
    }

    private int SettlementLevel => Mathf.Clamp(population / Mathf.Max(1, data.cityPopulationDivisor) + SettlementGift.population, 1, 40);

    /// <summary>What founding a settlement here would bring, for the button. One line each.</summary>
    public List<string> DescribeSettlement()
    {
        var lines = new List<string>();
        if (data == null) return lines;
        var gift = SettlementGift;
        lines.Add($"Starts with a population of {SettlementLevel}" + (gift.population > 0 ? $", {gift.population} of it thanks to the homes of the camp" : string.Empty));
        if (gift.food > 0) lines.Add($"+{gift.food} food toward growth");
        if (gift.production > 0) lines.Add($"+{gift.production} production for the first thing it builds");
        if (gift.foodBuildingProduction > 0) lines.Add($"+{gift.foodBuildingProduction} production for its first food building");
        if (gift.culture > 0) lines.Add($"+{gift.culture} culture");
        if (gift.faith > 0) lines.Add($"+{gift.faith} faith");
        foreach (var item in gift.resources) lines.Add($"+{item.amount} {item.resource.resourceName}");
        return lines;
    }

    private void PassOnTo(City city)
    {
        var gift = SettlementGift;
        city.level = SettlementLevel;
        city.foodStorage += Mathf.Max(0, gift.food);
        city.AddHeadStart(gift.production, gift.foodBuildingProduction);
        if (gift.culture > 0 && owner.currentCulture != null) owner.currentCultureProgress += gift.culture;
        else owner.culture += Mathf.Max(0, gift.culture);
        owner.faith += Mathf.Max(0, gift.faith);
        foreach (var item in gift.resources) owner.AddResource(item.resource, item.amount);
        storedWood = 0;
    }

    // ---- what is missing ----

    /// <summary>The technologies and cultures this civilization does not have yet: "Needs Shelter and Family". Empty when nothing is missing.</summary>
    public static string MissingKnowledge(Civilization civ, IEnumerable<TechData> techs, IEnumerable<CultureData> cultures)
    {
        if (civ == null) return string.Empty;
        var names = new List<string>();
        foreach (var tech in techs ?? Enumerable.Empty<TechData>())
            if (tech != null && !civ.researchedTechs.Contains(tech)) names.Add(tech.techName);
        foreach (var culture in cultures ?? Enumerable.Empty<CultureData>())
            if (culture != null && !civ.researchedCultures.Contains(culture)) names.Add(culture.cultureName);
        return names.Count == 0 ? string.Empty : "Needs " + (names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[names.Count - 1]);
    }

    // ---- saving ----

    public void WriteCamp(BandSaveData save)
    {
        save.fireState = (int)fireState;
        save.fireFuel = fireFuel;
        save.storedWood = storedWood;
        save.stockpileClosed = stockpileClosed;
        save.foodRemainder = foodRemainder;
    }

    public void RestoreCamp(BandSaveData save)
    {
        fireState = (CampfireState)Mathf.Clamp(save.fireState, 0, 2);
        fireFuel = Mathf.Clamp(save.fireFuel, 0, TurnsPerWood);
        storedWood = Mathf.Clamp(save.storedWood, 0, WoodCapacity);
        stockpileClosed = save.stockpileClosed;
        foodRemainder = Mathf.Clamp(save.foodRemainder, 0f, .9999f);
        RefreshFireVisual();
        RefreshStockpileVisual();
        NotifyChanged();
    }
}
