using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public enum BandState { Packed, Encamped }
public enum BandLossReason { Starvation, AnimalAttack, WinterAttrition, Scripted, ConvertedToSettlement, Raid }

/// <summary>
/// A campaign proto-settlement. Deliberately does not inherit BaseUnit and has no combat
/// health, attack, or defence. Its real CombatUnit garrison is its sole military force.
/// </summary>
public sealed partial class Band : MonoBehaviour
{
    [Header("Presentation")]
    [SerializeField, Tooltip("Parent for the currently active packed or encamped prefab. Defaults to this transform for legacy prefabs.")]
    private Transform visualRoot;

    [Header("Packed Visual Animation")]
    [SerializeField] private string packedMovingParameter = "IsWalking";
    [SerializeField] private string packedIdleParameter = "IdleYoung";
    [SerializeField] private string packedIdleVariantParameter = "IdleVariant";
    [SerializeField] private string packedWalkVariantParameter = "WalkVariant";
    [Min(1), SerializeField] private int packedIdleVariantCount = 1;
    [Min(1), SerializeField] private int packedWalkVariantCount = 1;
    [SerializeField] private Vector2 packedAnimatorSpeedRange = new Vector2(.95f, 1.05f);
    [Min(0.01f), SerializeField] private float visualMoveDuration = 1f;
    private Quaternion packedTargetFacing;
    private bool hasPackedTargetFacing;

    [SerializeField] private BandData data;
    [SerializeField] private string persistentId;
    [SerializeField] private int planetIndex;
    [SerializeField] private int currentTileIndex = -1;
    [SerializeField] private BandState state = BandState.Packed;
    [SerializeField] private int population;
    [SerializeField, Min(0)] private int populationGrowthProgress;
    [SerializeField] private int consecutiveStarvationTurns;
    [SerializeField] private int coldTurns;
    [SerializeField] private int currentMovePoints;
    [SerializeField] private bool hasForagedThisTurn;
    [SerializeField] private bool hasFishedThisTurn;
    [SerializeField] private bool hasGatheredThisTurn;
    [SerializeField] private bool hasPackedThisTurn;
    [SerializeField] private bool hasEncampedThisTurn;
    [SerializeField] private float populationGrowthRemainder;
    [SerializeField] private int moveOrderDestination = -1;
    [SerializeField] private List<int> moveOrderPath = new List<int>();
    [SerializeField] private int moveOrderNextStep;
    [SerializeField] private List<CombatUnit> garrison = new List<CombatUnit>();
    [SerializeField] private List<BandStructureData> builtStructures = new List<BandStructureData>();
    [SerializeField] private BandStructureData queuedStructure;
    [SerializeField] private CombatUnitData queuedUnit;
    [SerializeField] private EquipmentData queuedEquipment;
    [SerializeField] private int productionProgress;
    private readonly List<GameObject> structureVisuals = new List<GameObject>();
    private GameObject stateVisual;
    private Animator[] packedAnimators = Array.Empty<Animator>();
    private Coroutine packedForageRoutine;
    private static readonly int PackedForageTrigger = Animator.StringToHash("Forage");
    private Coroutine visualMoveRoutine;
    private Transform visualMovementRoot;
    private Vector3 visualMovementRestingLocalPosition;
    private bool queuedTravelVisualActive;
    private Vector3 visualShown, visualSpeed; // where the travellers are seen, a little behind where they should be
    private float visualSpin;
    private bool visualStepDone; // the order may take the next tile while the figures still drift on
    private Civilization owner;
    private bool lifecycleCleanedUp;
    private BandWorldUI worldUi;

    public static event Action<Band> BandCreated, BandPacked, BandEncamped, BandMoved;
    public static event Action<Band, Civilization, Civilization> BandCaptured;
    public static event Action<Band, BandLossReason> BandDestroyed;
    public static event Action<Band> BandStarvationStarted, BandStarvationEnded, BandGarrisonChanged;
    public static event Action<Band> BandChanged;
    public static event Action<Band, int, int> BandPopulationChanged;
    public static event Action<Band, int> BandPopulationGrown, BandForaged, BandFished;
    public static event Action<Band, ResourceData, int> BandResourceGathered;
    /// <summary>People who actually died. Splintering and founding a settlement never raise this.</summary>
    public static event Action<Band, int, BandLossReason> BandPopulationLost;
    public static event Action<Band, BandStructureData> BandStructureCompleted;
    public static event Action<Band, BandStructureData> BandStructureActivated;
    public static event Action<Band, ScriptableObject> BandProductionCompleted;
    public static event Action<Band, EquipmentData> BandEquipmentProduced;
    public static event Action<Band, Band> BandSplintered;

    public BandData Data => data;
    public string PersistentId => string.IsNullOrEmpty(persistentId) ? (persistentId = Guid.NewGuid().ToString("N")) : persistentId;
    public Civilization Owner => owner;
    public int PlanetIndex => planetIndex;
    public int CurrentTileIndex => currentTileIndex;
    public BandState State => state;
    public int Population => population;
    public int MaximumPopulation => Mathf.Max(1, (data != null ? data.maximumPopulation : 40) +
        builtStructures.Where(x => x != null && (state == BandState.Encamped || x.activeWhilePacked))
            .Sum(x => x.populationCapacityBonus) +
        (owner?.researchedTechs?.Where(x => x != null).Sum(x => Mathf.Max(0, x.bandPopulationCapacityBonus)) ?? 0));
    public int PopulationGrowthProgress => populationGrowthProgress;
    public int PopulationGrowthPointsRequired => data != null ? Mathf.Max(1, data.growthPointsPerPopulation) : 5;
    public int PopulationGrowthToNext => Mathf.Max(0, PopulationGrowthPointsRequired - populationGrowthProgress);
    public int ConsecutiveStarvationTurns => consecutiveStarvationTurns;
    public int CurrentMovePoints => currentMovePoints;
    public bool HasForagedThisTurn => hasForagedThisTurn;
    public bool HasFishedThisTurn => hasFishedThisTurn;
    public bool HasGatheredThisTurn => hasGatheredThisTurn;
    public bool HasPackedThisTurn => hasPackedThisTurn;
    public bool HasEncampedThisTurn => hasEncampedThisTurn;
    public float PopulationGrowthRemainder => populationGrowthRemainder;
    public int StartingMovePoints => data == null ? 0 : Mathf.Max(0, data.movementPoints + builtStructures.Where(x => x != null).Sum(x => x.movementBonus));
    public int MoveOrderDestination => moveOrderDestination;
    public IReadOnlyList<int> MoveOrderPath => moveOrderPath;
    public int MoveOrderNextStep => moveOrderNextStep;
    public bool HasMoveOrder => moveOrderDestination >= 0 && moveOrderPath != null && moveOrderNextStep < moveOrderPath.Count;
    public bool IsVisualStepMoving => visualMoveRoutine != null && !visualStepDone;
    public IReadOnlyList<CombatUnit> Garrison => garrison;
    public IReadOnlyList<BandStructureData> BuiltStructures => builtStructures;
    public bool HasBuiltStructure(BandStructureData required)
    {
        if (required == null) return false;
        return builtStructures.Any(structure => StructureIncludes(structure, required));
    }

    private static bool StructureIncludes(BandStructureData structure, BandStructureData required)
    {
        var visited = new HashSet<BandStructureData>();
        while (structure != null && visited.Add(structure))
        {
            if (structure == required) return true;
            structure = structure.upgradesStructure;
        }
        return false;
    }
    public BandStructureData QueuedStructure => queuedStructure;
    public CombatUnitData QueuedUnit => queuedUnit;
    public EquipmentData QueuedEquipment => queuedEquipment;
    public int ProductionProgress => productionProgress;
    public bool IsStarving => owner != null && owner.famineActive && consecutiveStarvationTurns > 0;
    /// <summary>Food the Band eats this turn. Parts of a food are carried over to the next turn instead of being rounded up.</summary>
    public int FoodRequiredPerTurn => Mathf.FloorToInt(ExactFoodRequired + foodRemainder + .0001f);
    private float ExactFoodRequired
    {
        get
        {
            if (data == null) return 0;
            int baseCost = Mathf.Max(0, data.baseFoodConsumptionPerTurn) +
                Mathf.CeilToInt(population / (float)Mathf.Max(1, data.populationPerFoodUnit));
            if (!IsWinter) return baseCost;
            float reduction = ActiveStructures.Sum(x => Mathf.Clamp01(x.winterFoodConsumptionReduction));
            // Who freezes eats more. Cold and crisis together never cost more than two fifths.
            float increase = Mathf.Min(.4f, Mathf.Max(0f, ClimateManager.Instance.crisisBandFoodConsumptionModifier) + HungerFromCold[Mathf.Min(ColdDeficit, HungerFromCold.Length - 1)]);
            return baseCost * (1f + increase) * (1f - Mathf.Clamp01(reduction));
        }
    }
    public int FoodPerTurn => data == null || owner == null ? 0 : Mathf.RoundToInt(GetCurrentYields().food * (1f + owner.foodModifier));
    public int PopulationGrowthPerTurn => Mathf.FloorToInt(PopulationGrowthRate + .0001f);
    public string PopulationGrowthSuspensionReason
    {
        get
        {
            if (data == null || owner == null) return "No Band data or owner";
            if (state != BandState.Encamped) return "Encamp to grow";
            if (owner.famineActive || consecutiveStarvationTurns > 0) return "Starvation";
            if (population >= MaximumPopulation) return "Population capacity reached";
            if (owner.food < Mathf.Max(0, data.foodCostPerPopulation)) return "Not enough food for growth";
            if (ColdDeficit >= 2 || (ColdDeficit == 1 && ClimateManager.Instance.crisisUnprotectedBandGrowthModifier <= -1f))
                return "Too cold";
            return string.Empty;
        }
    }
    /// <summary>Growth points per turn including percentage modifiers; fractions carry over between turns.</summary>
    public float PopulationGrowthRate
    {
        get
        {
            if (!string.IsNullOrEmpty(PopulationGrowthSuspensionReason)) return 0f;
            int points = Mathf.Max(0, data.encampedGrowthPointsPerTurn);
            points += builtStructures.Where(x => x != null && IsWaterRequirementMet(x)).Sum(x => x.populationGrowthBonus);
            points += SumTech(x => x.bandPopulationGrowthBonus);
            if (owner.FoodSurplusForPopulationGrowth > 0)
                points += Mathf.Max(0, data.positiveFoodSurplusGrowthBonus);
            float rate = Mathf.Max(0, points) * Mathf.Max(0f, 1f + (owner != null ? owner.TotalPopulationGrowthModifier : 0f));
            if (ColdDeficit > 0)
                rate *= Mathf.Min(.5f, Mathf.Clamp01(1f + ClimateManager.Instance.crisisUnprotectedBandGrowthModifier));
            return rate;
        }
    }

    private IEnumerable<BandStructureData> ActiveStructures =>
        builtStructures.Where(x => x != null && (state == BandState.Encamped || x.activeWhilePacked));
    private int SumTech(Func<TechData, int> selector) =>
        owner?.researchedTechs?.Where(x => x != null).Sum(x => Mathf.Max(0, selector(x))) ?? 0;
    private HexTileData CurrentTile => currentTileIndex < 0 ? null
        : (TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance)?.GetTileData(currentTileIndex);
    private bool IsWinter => ClimateManager.Instance != null &&
        ClimateManager.Instance.GetSeasonForPlanet(planetIndex) == Season.Winter;

    // ---- the cold: what a Band needs in winter against what its camp gives ----

    private static readonly float[] HungerFromCold = { 0f, .1f, .2f, .25f, .3f };
    /// <summary>Warmth this Band needs right now. Nothing outside of winter, and under a shelter improvement.</summary>
    public int WarmthNeeded => IsWinter && CurrentTile?.improvement?.isShelter != true ? ClimateManager.Instance.WarmthNeeded + Weather.ExtraCold(planetIndex, CurrentTile) : 0;
    /// <summary>Warmth from the fire and the shelter of the camp. A Band on the move has none.</summary>
    public int Warmth => WinterAttritionResistance;
    public int ColdDeficit => Mathf.Max(0, WarmthNeeded - Warmth);
    public int ColdTurns => coldTurns;
    /// <summary>People the cold takes at the next turn if nothing changes. The first turn out in the cold is only a warning.</summary>
    public int ColdLoss => ColdDeficit < DeadlyCold || coldTurns < 1 ? 0 : Mathf.Max(ColdDeficit - DeadlyCold + 1, Mathf.CeilToInt(population * .04f * (ColdDeficit - DeadlyCold + 1)));
    private const int DeadlyCold = 3;
    public bool IsWinterProtected => ColdDeficit == 0;
    /// <summary>A campfire that still gives warmth, even if only from its embers.</summary>
    public bool HasActiveCampfire => Fire == CampfireState.Burning || Fire == CampfireState.Embers;
    public bool HasShelterStructure => builtStructures.Any(x => x != null && x.isShelterStructure);
    /// <summary>An encamped Band with fire and at least one shelter structure.</summary>
    public bool IsProtectedEncampment => HasActiveCampfire && HasShelterStructure;

    private bool IsWaterRequirementMet(BandStructureData structure) =>
        !structure.requiresAdjacentWater || HasAdjacentWater(true);

    private IEnumerable<HexTileData> SurroundingTiles(bool includeOwn)
    {
        var tiles = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        if (tiles == null || currentTileIndex < 0) yield break;
        if (includeOwn && tiles.GetTileData(currentTileIndex) is HexTileData own) yield return own;
        foreach (int neighbor in tiles.GetNeighbors(currentTileIndex))
            if (tiles.GetTileData(neighbor) is HexTileData tile) yield return tile;
    }

    /// <summary>Rivers, lakes, coasts and seas count; lava does not. Frozen water only counts when allowed.</summary>
    public bool HasAdjacentWater(bool mustBeOpen) => SurroundingTiles(true).Any(x =>
        x.IsWaterTile && x.biome != Biome.Lava && (!mustBeOpen || !x.isFrozen));

    /// <summary>Food the surrounding land adds to or removes from a forage before multipliers.</summary>
    public int ForageLandBonus
    {
        get
        {
            var tile = CurrentTile;
            if (tile == null) return 0;
            int bonus = 0;
            switch (tile.biome)
            {
                case Biome.Temperate: case Biome.Tropical: case Biome.Swamp: case Biome.River: case Biome.Lake:
                    bonus = 1; break;
                case Biome.Desert: case Biome.Tundra: case Biome.Glacier: case Biome.Arctic: case Biome.IcicleField:
                case Biome.Volcanic: case Biome.Ashlands: case Biome.Scorched: case Biome.Hellscape:
                    bonus = -1; break;
            }
            if (tile.isMountain) bonus--;
            if (SurroundingTiles(false).Any(x => x.isRiver || x.isLake)) bonus++;
            if (SurroundingTiles(true).Any(x => x.resource != null && x.resource.canBeForaged && x.resource.forageFood > 0)) bonus++;
            return bonus;
        }
    }

    /// <summary>0..1 share of the forage lost to the season. Berries and other wild food are spared.</summary>
    public float SeasonalForagePenalty => SeasonalPenalty(data != null ? data.winterForagePenalty : 0f, ClimateManager.Instance != null ? ClimateManager.Instance.crisisForagingYieldModifier : 0f);
    /// <summary>0..1 share of the catch lost to the season.</summary>
    public float SeasonalFishingPenalty => SeasonalPenalty(data != null ? data.winterFishingPenalty : 0f, ClimateManager.Instance != null ? ClimateManager.Instance.crisisFishingYieldModifier : 0f);
    // A crisis replaces the ordinary winter loss.
    private float SeasonalPenalty(float winter, float crisis) =>
        Mathf.Clamp01((crisis != 0f ? -crisis : IsWinter ? winter : 0f) + Weather.FoodLoss(planetIndex, CurrentTile));
    private float FoodMultiplier(float seasonalPenalty) => Mathf.Max(0f, 1f + (owner != null ? owner.ActiveLegacyHuntingForagingYieldModifier : 0f)) *
        (1f - seasonalPenalty) * (1f - ForageClimatePenalty);
    public float ForageClimatePenalty
    {
        get
        {
            var tile = CurrentTile;
            if (tile == null || (tile.temperature <= 0f && tile.moisture <= 0f)) return 0f;
            float temperatureStress = Mathf.Max(
                Mathf.Clamp01((.2f - tile.temperature) * .5f),
                Mathf.Clamp01((tile.temperature - .8f) * .5f));
            float drynessStress = Mathf.Clamp01((.2f - tile.moisture) * .5f);
            return Mathf.Clamp01(Mathf.Max(temperatureStress, drynessStress));
        }
    }
    public int ForageMovementCost => data == null ? 1 : Mathf.Max(1, data.forageMovementCost);
    public int ForageFood => data == null || data.baseForageFood <= 0 ? 0 : Mathf.Max(0, Mathf.RoundToInt(FoodMultiplier(SeasonalForagePenalty) *
        Mathf.Max(1, data.baseForageFood + builtStructures.Where(x => x != null).Sum(x => x.forageBonus) +
            SumTech(x => x.bandForagingBonus) + ForageLandBonus + ForageWeatherBonus)));
    /// <summary>Food a forage brings in on top because of the weather.</summary>
    public int ForageWeatherBonus => Weather.ForageBonus(planetIndex, CurrentTile);
    /// <summary>
    /// What one forage on another tile would bring in at this time of the year, for planning. Uses says how often the tile can
    /// still be foraged before it has to rest.
    /// </summary>
    public int EstimateForage(int tileIndex, out int uses)
    {
        uses = 0;
        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        var tile = ts != null ? ts.GetTileData(tileIndex) : null;
        if (tile == null || data == null || !tile.isLand || !tile.isPassable || GameManager.Instance == null) return 0;
        uses = GameManager.Instance.BandGatheringSupplies.UsesLeft(planetIndex, tileIndex, ForageSupplyKey, CurrentTurn, data.foragesPerTile, data.forageRestTurns);
        if (uses <= 0) return 0;
        float food = 0f;
        if (GetBiomeSupplyRule(tile.biome)?.canForage ?? true)
        {
            int bonus = 0;
            switch (tile.biome)
            {
                case Biome.Temperate: case Biome.Tropical: case Biome.Swamp: case Biome.River: case Biome.Lake: bonus = 1; break;
                case Biome.Desert: case Biome.Tundra: case Biome.Glacier: case Biome.Arctic: case Biome.IcicleField:
                case Biome.Volcanic: case Biome.Ashlands: case Biome.Scorched: case Biome.Hellscape: bonus = -1; break;
            }
            foreach (int next in ts.GetNeighbors(tileIndex))
                if (ts.GetTileData(next) is { } other && (other.isRiver || other.isLake)) { bonus++; break; }
            food = FoodMultiplier(SeasonalForagePenalty) * Mathf.Max(1, data.baseForageFood + builtStructures.Where(x => x != null).Sum(x => x.forageBonus) +
                SumTech(x => x.bandForagingBonus) + bonus + Weather.ForageBonus(planetIndex, tile));
        }
        var wild = tile.resource;
        if (wild != null && owner != null && !tile.HasImprovement && wild.canBeForaged && wild.forageFood > 0 && !wild.hideCampaignVisual && !wild.requiresSpecialHarvester &&
            (wild.requiredTech == null || owner.researchedTechs.Contains(wild.requiredTech)) &&
            ResourceManager.Instance != null && ResourceManager.Instance.GetResourceInstanceAtTile(tileIndex, planetIndex) != null)
            food += wild.forageFood * FoodMultiplier(0f);
        return Mathf.RoundToInt(food);
    }

    /// <summary>What grows on the Band's own tile and can be picked now, such as berries or honey. Null when there is nothing.</summary>
    public ResourceData WildFood
    {
        get
        {
            var tile = CurrentTile;
            var resource = tile?.resource;
            // Forests feed a Band through the land bonus: foraging must not fell them.
            if (owner == null || resource == null || !tile.isLand || tile.HasImprovement || !resource.canBeForaged || resource.forageFood <= 0 ||
                resource.hideCampaignVisual || resource.requiresSpecialHarvester ||
                (resource.requiredTech != null && !owner.researchedTechs.Contains(resource.requiredTech))) return null;
            return ResourceManager.Instance != null && ResourceManager.Instance.GetResourceInstanceAtTile(currentTileIndex, planetIndex) != null ? resource : null;
        }
    }
    /// <summary>Food in the berries or other wild food on the tile.</summary>
    public int WildFoodAmount => WildFood is ResourceData wild ? Mathf.Max(0, Mathf.RoundToInt(wild.forageFood * FoodMultiplier(0f))) : 0;
    /// <summary>All food one forage brings in here and now.</summary>
    public int ForageTotal => (LandCanBeForaged ? ForageFood : 0) + WildFoodAmount;
    public int FishingMovementCost => data == null ? 1 : Mathf.Max(1, data.fishingMovementCost);
    public int FishingFood => data == null ? 0 : Mathf.Max(0, Mathf.RoundToInt(FoodMultiplier(SeasonalFishingPenalty) *
        (data.baseFishingFood + ActiveStructures.Sum(x => x.fishingBonus) +
            Mathf.Min(2, SurroundingTiles(true).Count(x => x.IsWaterTile && !x.isFrozen && x.resource != null && x.resource.forageFood > 0)))));
    public int GatherMovementCost => data == null ? 1 : Mathf.Max(1, data.gatherMovementCost);
    public int GarrisonCapacity => Mathf.Max(0,
        (data != null ? data.baseGarrisonCapacity : 0) + builtStructures.Where(x => x != null).Sum(x => x.garrisonCapacityBonus));
    public int WinterAttritionResistance => FireWarmth + ActiveStructures.Where(x => x != data?.campfireStructure).Sum(x => Mathf.Max(0, x.winterAttritionResistance)) +
        SumTech(x => x.bandWinterResistanceBonus);
    public int TrappingYieldBonus => builtStructures
        .Where(x => x != null && state == BandState.Encamped)
        .Sum(x => Mathf.Max(0, x.trappingYieldBonus));
    public int HuntingYieldBonus => builtStructures
        .Where(x => x != null && state == BandState.Encamped)
        .Sum(x => Mathf.Max(0, x.huntingYieldBonus));
    public int GetHuntingSupportBonus(int distance, bool trapping)
    {
        if (state != BandState.Encamped || distance < 0) return 0;
        return builtStructures.Where(x => x != null && distance <= Mathf.Max(0, x.huntingSupportRadius))
            .Sum(x => Mathf.Max(0, trapping ? x.trappingYieldBonus : x.huntingYieldBonus));
    }

    /// <summary>One winter turn. A cold camp grows slower and eats more; without fire or shelter people die.</summary>
    public void FeelCold()
    {
        if (this == null || population <= 0) return;
        int loss = ColdLoss;
        bool deadly = ColdDeficit >= DeadlyCold, first = deadly && coldTurns == 0;
        coldTurns = deadly ? coldTurns + 1 : 0;
        if (owner != null && owner.isPlayerControlled)
        {
            string need = state != BandState.Encamped ? "It has to make camp beside a fire." :
                Fire != CampfireState.Burning ? "It needs Wood for its fire." : "It needs a better shelter.";
            if (first) UIManager.Instance?.ShowNotification($"A Band is freezing. {need}");
            else if (loss > 0) UIManager.Instance?.ShowNotification($"The cold took {loss} {(loss == 1 ? "person" : "people")} of a Band. {need}");
        }
        LoseToCold(loss);
    }

    public void LoseToCold(int loss)
    {
        if (this == null || loss <= 0 || population <= 0) return;
        int oldPopulation = population;
        population = Mathf.Max(0, population - loss);
        BandPopulationChanged?.Invoke(this, oldPopulation, population);
        BandPopulationLost?.Invoke(this, oldPopulation - population, BandLossReason.WinterAttrition);
        owner?.RecalculateCachedYieldRates();
        if (population == 0)
            DestroyBand(BandLossReason.WinterAttrition);
        else
            NotifyChanged();
    }

    /// <summary>Food a raid carries off: a quarter of the stores, but never more than this Band eats in two turns.</summary>
    public int RaidFoodLoss => owner == null || owner.food <= 0 ? 0 : Mathf.Min(Mathf.CeilToInt(owner.food * .25f), 2 * FoodRequiredPerTurn);

    /// <summary>Ownerless raiders cannot hold a Band, so an undefended camp loses people and stores instead.</summary>
    public void ApplyRaid(float populationLossPct = .25f)
    {
        if (population <= 0) return;
        int raided = RaidFoodLoss;
        int oldPopulation = population;
        population = Mathf.Max(0, population - Mathf.Max(1, Mathf.CeilToInt(population * Mathf.Clamp01(populationLossPct))));
        BandPopulationChanged?.Invoke(this, oldPopulation, population);
        BandPopulationLost?.Invoke(this, oldPopulation - population, BandLossReason.Raid);
        if (owner != null && raided > 0) owner.AddFood(-raided);
        owner?.RecalculateCachedYieldRates();
        if (population == 0) DestroyBand(BandLossReason.Raid);
        else NotifyChanged();
    }

    public void Initialize(BandData bandData, Civilization bandOwner, int startPlanet, int startTile,
        IEnumerable<StartingBandGarrisonEntry> startingGarrisonOverride = null, bool spawnStartingGarrison = true,
        int? startingPopulationOverride = null)
    {
        if (bandData == null) throw new ArgumentNullException(nameof(bandData));
        data = bandData; owner = bandOwner; planetIndex = startPlanet; currentTileIndex = startTile;
        WorldSpatialIndex.Bands.Set(this, planetIndex, currentTileIndex);
        state = BandState.Packed; population = Mathf.Max(1, startingPopulationOverride ?? data.startingPopulation);
        consecutiveStarvationTurns = 0; currentMovePoints = Mathf.Max(0, data.movementPoints);
        hasForagedThisTurn = hasFishedThisTurn = hasGatheredThisTurn = false;
        hasPackedThisTurn = hasEncampedThisTurn = false;
        populationGrowthRemainder = 0f;
        owner?.RegisterBand(this);
        SyncAutomaticStructures();
        UnitRegistry.Register(gameObject);
        PositionVisual(); RegisterOccupancy(); RefreshVisual();
        EnsureWorldUI();
        if (spawnStartingGarrison) SpawnStartingGarrison(startingGarrisonOverride);
        owner?.RecalculateCachedYieldRates();
        BandCreated?.Invoke(this);
        RefreshOwnerVision(owner);
    }

    /// <summary>Restores Band-owned state after ordinary CombatUnits/formations have loaded.</summary>
    public void RestoreState(string savedId, BandState savedState, int savedPopulation, int savedFood,
        int savedStarvationTurns, int savedMovePoints, IEnumerable<BandStructureData> structures,
        BandStructureData savedQueuedStructure, CombatUnitData savedQueuedUnit, int savedProgress,
        bool savedHasForagedThisTurn = false, int savedPopulationGrowthProgress = 0,
        EquipmentData savedQueuedEquipment = null, int savedColdTurns = 0)
    {
        if (!string.IsNullOrEmpty(savedId)) persistentId = savedId;
        state = savedState;
        population = savedPopulation > 0
            ? savedPopulation
            : (data != null ? Mathf.Max(1, data.startingPopulation) : 0);
        builtStructures = structures != null ? structures.Where(x => x != null).Distinct().ToList() : new List<BandStructureData>();
        var restoredStructures = builtStructures.ToArray();
        builtStructures.RemoveAll(candidate => restoredStructures.Any(other =>
            other != candidate && StructureIncludes(other, candidate)));
        SyncAutomaticStructures();
        // Old saves held food locally. New saves leave that legacy field at zero.
        if (savedFood > 0) owner?.AddFood(savedFood);
        consecutiveStarvationTurns = Mathf.Max(0, savedStarvationTurns);
        coldTurns = Mathf.Max(0, savedColdTurns);
        populationGrowthProgress = Mathf.Max(0, savedPopulationGrowthProgress);
        currentMovePoints = Mathf.Max(0, savedMovePoints);
        hasForagedThisTurn = savedHasForagedThisTurn;
        queuedStructure = savedQueuedStructure;
        queuedUnit = savedQueuedUnit;
        queuedEquipment = savedQueuedEquipment;
        productionProgress = Mathf.Max(0, savedProgress);
        PositionVisual(); RegisterOccupancy(); RefreshVisual();
        owner?.RecalculateCachedYieldRates();
        NotifyChanged();
    }

    /// <summary>Restores the per-turn actions and growth fraction added after the original save format.</summary>
    public void RestoreActionState(bool fished, bool gathered, float growthRemainder,
        bool packed = false, bool encamped = false)
    {
        hasFishedThisTurn = fished;
        hasGatheredThisTurn = gathered;
        hasPackedThisTurn = packed;
        hasEncampedThisTurn = encamped;
        populationGrowthRemainder = Mathf.Clamp(growthRemainder, 0f, .9999f);
        NotifyChanged();
    }

    private void RegisterOccupancy()
    {
        if (currentTileIndex < 0) return;
        var occ = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;
        if (occ == null) return;
        // A saved army standing at this camp loads before the Band; the Band takes the front slot.
        var armies = occ.GetAllOccupantObjects(currentTileIndex, TileLayer.Surface).Where(x =>
        { var unit = x != null ? x.GetComponent<CombatUnit>() : null; return unit != null && unit.owner == owner; }).ToList();
        foreach (var army in armies) occ.ClearOccupantById(currentTileIndex, TileLayer.Surface, army.GetRuntimeId());
        occ.SetOccupant(currentTileIndex, gameObject, TileLayer.Surface);
        foreach (var army in armies) occ.TryAddAlongsideCamp(currentTileIndex, TileLayer.Surface, army);
    }

    public void ResetForNewTurn()
    {
        SyncAutomaticStructures();
        FeedFire();
        StockUpWood();
        hasForagedThisTurn = hasFishedThisTurn = hasGatheredThisTurn = false;
        hasPackedThisTurn = hasEncampedThisTurn = false;
        RestPeople();
        int weather = Weather.MovementLoss(planetIndex, CurrentTile);
        if (owner != null)
            foreach (var delivery in ActiveStructures.Where(x => x.resourcesPerTurn != null).SelectMany(x => x.resourcesPerTurn))
                if (delivery?.resource != null && delivery.amount > 0) owner.AddResource(delivery.resource, delivery.amount);
        currentMovePoints = Mathf.Max(0, data.movementPoints + builtStructures.Where(x => x != null).Sum(x => x.movementBonus));
        if (currentMovePoints > 1) currentMovePoints = Mathf.Max(1, currentMovePoints - weather);
        if (this != null && state == BandState.Encamped) ProcessProduction(GetProductionYield());
        if (this != null) NotifyChanged();
    }

    public BandYieldSet GetCurrentYields()
    {
        BandYieldSet result = state == BandState.Encamped ? data.encampedYields : data.packedYields;
        foreach (var structure in builtStructures.Where(x => x != null))
        {
            if (state == BandState.Packed && !structure.activeWhilePacked) continue;
            float multiplier = state == BandState.Packed ? Mathf.Clamp01(structure.packedEffectMultiplier) : 1f;
            if (IsWaterRequirementMet(structure)) result.food += Mathf.RoundToInt(structure.yields.food * multiplier);
            result.production += Mathf.RoundToInt(structure.yields.production * multiplier);
            result.gold += Mathf.RoundToInt(structure.yields.gold * multiplier);
            result.science += Mathf.RoundToInt(structure.yields.science * multiplier);
            result.culture += Mathf.RoundToInt(structure.yields.culture * multiplier);
            result.faith += Mathf.RoundToInt(structure.yields.faith * multiplier);
            result.policyPoints += Mathf.RoundToInt(structure.yields.policyPoints * multiplier);
        }
        return result;
    }

    public void ProcessFoodUpkeep(bool famine)
    {
        ProcessFoodUpkeep(famine, true);
    }

    public void ProcessFoodUpkeep(bool famine, bool allowPopulationGrowth)
    {
        SyncAutomaticStructures();
        foodRemainder = Mathf.Clamp(ExactFoodRequired + foodRemainder - FoodRequiredPerTurn, 0f, .9999f);
        if (!famine || FoodRequiredPerTurn == 0)
        {
            bool wasStarving = consecutiveStarvationTurns > 0;
            consecutiveStarvationTurns = 0;
            if (wasStarving) BandStarvationEnded?.Invoke(this);
            if (wasStarving) NotifyChanged();
            if (!famine && allowPopulationGrowth) ApplyPopulationGrowth();
            return;
        }
        if (consecutiveStarvationTurns == 0) BandStarvationStarted?.Invoke(this);
        consecutiveStarvationTurns++;
        if (consecutiveStarvationTurns > data.starvationGraceTurns)
        {
            int old = population;
            int loss = Mathf.Max(1, Mathf.CeilToInt(population * Mathf.Clamp01(data.populationLossPctPerStarvingTurn)));
            population = Mathf.Max(0, population - loss);
            if (population != old)
            {
                BandPopulationChanged?.Invoke(this, old, population);
                BandPopulationLost?.Invoke(this, old - population, BandLossReason.Starvation);
                owner?.RecalculateCachedYieldRates();
            }
        }
        if (population <= 0 || consecutiveStarvationTurns >= Mathf.Max(1, data.collapseAfterStarvationTurns))
            DestroyBand(BandLossReason.Starvation);
        else
            NotifyChanged();
    }

    private void SyncAutomaticStructures()
    {
        var campfire = data != null ? data.campfireStructure : null;
        if (campfire == null) return;
        bool unlocked = owner != null && data.fireTechnology != null &&
            owner.researchedTechs != null && owner.researchedTechs.Contains(data.fireTechnology);
        bool hasCampfire = builtStructures.Contains(campfire);
        if (unlocked == hasCampfire) return;
        if (unlocked) builtStructures.Add(campfire);
        else builtStructures.Remove(campfire);
        RefreshStructureVisuals();
        if (unlocked) { FeedFire(true); BandStructureActivated?.Invoke(this, campfire); }
        owner?.RecalculateCachedYieldRates();
        NotifyChanged();
    }

    public void RefreshAutomaticCampfire(bool playIgnition = false)
    {
        SyncAutomaticStructures();
        RefreshFireVisual();
    }

    private void ApplyPopulationGrowth()
    {
        int foodCost = data != null ? Mathf.Max(0, data.foodCostPerPopulation) : 5;
        if (population <= 0 || population >= MaximumPopulation || owner == null ||
            state != BandState.Encamped || owner.famineActive || owner.food < foodCost)
            return;

        populationGrowthRemainder += PopulationGrowthRate;
        int growthPerTurn = Mathf.FloorToInt(populationGrowthRemainder + .0001f);
        if (growthPerTurn <= 0) return;
        populationGrowthRemainder = Mathf.Max(0f, populationGrowthRemainder - growthPerTurn);
        populationGrowthProgress = (int)Math.Min(int.MaxValue,
            (long)populationGrowthProgress + growthPerTurn);
        bool changed = false;
        int oldPopulation = population;
        while (population < MaximumPopulation &&
               populationGrowthProgress >= PopulationGrowthPointsRequired &&
               owner.food >= foodCost)
        {
            populationGrowthProgress -= PopulationGrowthPointsRequired;
            population++;
            owner.AddFood(-foodCost);
            changed = true;
        }
        if (population >= MaximumPopulation)
            populationGrowthProgress = Mathf.Min(populationGrowthProgress, PopulationGrowthPointsRequired - 1);
        if (changed)
        {
            BandPopulationChanged?.Invoke(this, oldPopulation, population);
            BandPopulationGrown?.Invoke(this, population - oldPopulation);
            owner.RecalculateCachedYieldRates();
        }
        NotifyChanged();
    }

    public bool Pack()
    {
        if (!CanPack(out _)) return false;
        UnitMovementController.Instance?.CancelBandMove(this, true);
        currentMovePoints -= data.packMovementCost; hasPackedThisTurn = true; state = BandState.Packed; SyncAutomaticStructures(); RefreshVisual(); BandPacked?.Invoke(this); owner?.RecalculateCachedYieldRates(); NotifyChanged(); return true;
    }

    public bool Encamp()
    {
        if (!CanEncamp(out _)) return false;
        UnitMovementController.Instance?.CancelBandMove(this, true);
        currentMovePoints -= data.encampMovementCost; hasEncampedThisTurn = true; state = BandState.Encamped; SyncAutomaticStructures(); RefreshVisual(); FeedFire(true); StockUpWood(); BandEncamped?.Invoke(this); owner?.RecalculateCachedYieldRates(); NotifyChanged(); return true;
    }

    public bool CanPack(out string reason)
    {
        reason = string.Empty;
        if (data == null) { reason = "This Band has no data."; return false; }
        if (state == BandState.Packed) { reason = "This Band is already packed."; return false; }
        if (hasPackedThisTurn) { reason = "This Band has already packed this turn."; return false; }
        if (currentMovePoints < data.packMovementCost) { reason = "Not enough movement to pack."; return false; }
        return true;
    }

    public bool CanEncamp(out string reason)
    {
        reason = string.Empty;
        if (data == null) { reason = "This Band has no data."; return false; }
        if (state == BandState.Encamped) { reason = "This Band is already encamped."; return false; }
        if (!KnowsFire) { reason = $"Requires {data.fireTechnology.techName}"; return false; }
        if (hasEncampedThisTurn) { reason = "This Band has already encamped this turn."; return false; }
        if (currentMovePoints < data.encampMovementCost) { reason = "Not enough movement to encamp."; return false; }
        return true;
    }

    public static int GetMovementCost(HexTileData tile)
    {
        return tile != null && tile.isLand && tile.isPassable && !tile.isMountain
            ? BiomeHelper.GetMovementCost(tile)
            : 99;
    }

    public bool TryMove(int tileIndex)
    {
        if (state != BandState.Packed || tileIndex < 0 || currentMovePoints <= 0) return false;
        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        var tile = ts != null ? ts.GetTileData(tileIndex) : null;
        int cost = GetMovementCost(tile);
        if (cost >= 99) return false;
        if (!HexEdgeTraversal.CanCross(ts, currentTileIndex, tileIndex)) return false;
        var occ = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;
        if (occ != null && occ.GetOccupantObject(tileIndex, TileLayer.Surface) != null) return false;
        Vector3 visualStartWorldPosition = GetPackedVisualWorldPosition();
        Vector3 destinationWorldPosition = ts.GetTileSurfacePosition(tileIndex);
        FacePackedVisualTowards(destinationWorldPosition - visualStartWorldPosition);
        if (occ != null && currentTileIndex >= 0) occ.ClearOccupantById(currentTileIndex, TileLayer.Surface, gameObject.GetRuntimeId());
        currentTileIndex = tileIndex; currentMovePoints = Mathf.Max(0, currentMovePoints - cost); PositionVisual();
        WorldSpatialIndex.Bands.Set(this, planetIndex, currentTileIndex);
        BeginPackedVisualMovement(visualStartWorldPosition);
        occ?.SetOccupant(tileIndex, gameObject, TileLayer.Surface); BandMoved?.Invoke(this); RefreshOwnerVision(owner);
        // Bands explore ancient ruins for their civilization the same way units do.
        if (owner != null && AncientRuinsManager.Instance != null)
            AncientRuinsManager.Instance.CheckForRuinDiscovery(planetIndex, tileIndex, owner);
        NotifyChanged(); return true;
    }

    public void SetMoveOrder(int destination, IEnumerable<int> path, int nextStep = 0)
    {
        moveOrderDestination = destination;
        moveOrderPath = path != null ? new List<int>(path) : new List<int>();
        moveOrderNextStep = Mathf.Clamp(nextStep, 0, moveOrderPath.Count);
        if (!HasMoveOrder) ClearMoveOrder();
        NotifyChanged();
    }

    public void AdvanceMoveOrder()
    {
        if (HasMoveOrder) moveOrderNextStep++;
        if (!HasMoveOrder) ClearMoveOrder();
    }

    public void ClearMoveOrder()
    {
        moveOrderDestination = -1;
        moveOrderPath?.Clear();
        moveOrderNextStep = 0;
    }

    public void BeginQueuedTravelVisual()
    {
        queuedTravelVisualActive = true;
        SetPackedAnimatorsMoving(true);
    }

    public void EndQueuedTravelVisual()
    {
        queuedTravelVisualActive = false;
        if (visualMoveRoutine == null) SetPackedAnimatorsMoving(false);
    }

    public bool CanForage(out string reason)
    {
        reason = string.Empty;
        if (data == null || owner == null) { reason = "This Band has no food-producing owner or data."; return false; }
        if (hasForagedThisTurn) { reason = "This Band has already foraged this turn."; return false; }
        if (currentMovePoints < ForageMovementCost) { reason = "Not enough movement to forage."; return false; }
        bool wild = WildFoodAmount > 0;
        if (ForageFood <= 0 && !wild) { reason = "This Band cannot gather food."; return false; }
        var tile = CurrentTile;
        if (tile == null || !tile.isLand || !tile.isPassable) { reason = "Foraging requires passable land."; return false; }
        var manager = GameManager.Instance;
        if (manager == null) { reason = "Foraging is unavailable until the game is ready."; return false; }
        if (!wild && !LandCanBeForaged) { reason = "There is no forage in this biome."; return false; }
        if (ForagesLeft <= 0)
        {
            int turns = manager.BandGatheringSupplies.TurnsUntilRested(planetIndex, currentTileIndex, ForageSupplyKey, CurrentTurn, data.forageRestTurns);
            reason = $"This tile has been picked clean. Move on; it can be foraged again in {turns} {(turns == 1 ? "turn" : "turns")}.";
            return false;
        }
        return true;
    }

    public int Forage(int amount = -1)
    {
        if (!CanForage(out string reason))
        {
            Debug.LogWarning($"[Band] Cannot forage: {reason}", this);
            return 0;
        }
        if (amount == 0) return 0;
        int gathered = LandCanBeForaged ? ForageFood : 0, picked = WildFoodAmount;
        if (amount >= 0) gathered = Mathf.Min(amount, gathered);
        if (gathered + picked <= 0 || !GameManager.Instance.BandGatheringSupplies.UseAndRest(planetIndex, currentTileIndex,
            ForageSupplyKey, CurrentTurn, data.foragesPerTile, data.forageRestTurns)) return 0;
        currentMovePoints -= ForageMovementCost;
        hasForagedThisTurn = true;
        if (gathered > 0) owner.AddFood(gathered);
        // The berries go into the stores as well and are gone until they have grown back.
        if (picked > 0)
            ResourceManager.Instance.ForageResource(ResourceManager.Instance.GetResourceInstanceAtTile(currentTileIndex, planetIndex), owner, picked);
        gathered += picked;
        PlayPackedForageAnimation();
        UnitSounds.Plays(UnitSounds.Work.Foraging, this);
        BandForaged?.Invoke(this, gathered);
        NotifyChanged();
        return gathered;
    }

    public bool CanFish(out string reason)
    {
        reason = string.Empty;
        if (data == null || owner == null) { reason = "This Band has no owner or data."; return false; }
        if (data.fishingTechnology != null && !owner.researchedTechs.Contains(data.fishingTechnology))
        { reason = $"Requires {data.fishingTechnology.techName}."; return false; }
        if (hasFishedThisTurn) { reason = "This Band has already fished this turn."; return false; }
        if (!HasAdjacentWater(false)) { reason = "Requires water next to the Band."; return false; }
        if (!HasAdjacentWater(true)) { reason = "The nearby water is frozen."; return false; }
        if (currentMovePoints < FishingMovementCost) { reason = "Not enough movement to fish."; return false; }
        if (FishingFood <= 0) { reason = "This Band cannot catch food."; return false; }
        return true;
    }

    public int Fish()
    {
        if (!CanFish(out _)) return 0;
        int caught = FishingFood;
        currentMovePoints -= FishingMovementCost;
        hasFishedThisTurn = true;
        owner.AddFood(caught);
        UnitSounds.Plays(UnitSounds.Work.Fishing, this);
        BandFished?.Invoke(this, caught);
        NotifyChanged();
        return caught;
    }

    public sealed class GatheringOption
    {
        public ResourceData resource;
        public int available;
        public int amount;
        internal int amountToConsume;
        internal string restKey; // set for what is all picked up at once and then has to grow back
        internal int restTurns;
    }

    private const string ForageSupplyKey = "$BandForage";
    private int CurrentTurn => TurnManager.Instance != null ? TurnManager.Instance.round :
        (GameManager.Instance != null ? GameManager.Instance.currentTurn : 0);

    private BandBiomeSupplyRule GetBiomeSupplyRule(Biome biome) =>
        data?.biomeSupplyRules?.FirstOrDefault(x => x != null && x.biome == biome);

    private bool LandCanBeForaged => data != null && CurrentTile is HexTileData tile && (GetBiomeSupplyRule(tile.biome)?.canForage ?? true);

    /// <summary>How often this tile can still be foraged before it needs a rest. All Bands share it.</summary>
    public int ForagesLeft => data == null || GameManager.Instance == null ? 0 : GameManager.Instance.BandGatheringSupplies.UsesLeft(
        planetIndex, currentTileIndex, ForageSupplyKey, CurrentTurn, data.foragesPerTile, data.forageRestTurns);

    /// <summary>Current tile stock and the quantities a single Gather action would collect.</summary>
    public List<GatheringOption> GetGatheringOptions(int tileIndex = -1)
    {
        var result = new List<GatheringOption>();
        var manager = GameManager.Instance;
        var tiles = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        if (data == null || owner == null || manager == null || tiles == null) return result;
        if (tileIndex < 0) tileIndex = currentTileIndex;
        var tile = tileIndex >= 0 ? tiles.GetTileData(tileIndex) : null;
        if (tile == null || !tile.isLand || !tile.isPassable) return result;
        int turn = CurrentTurn;
        var deposit = tile.resource;
        if (deposit != null && deposit != Wood && data.gatherableResources != null)
        {
            int baseAmount = 0;
            foreach (var entry in data.gatherableResources)
            {
                if (entry?.resource != deposit ||
                    (entry.requiredTech != null && !owner.researchedTechs.Contains(entry.requiredTech))) continue;
                baseAmount = Mathf.Max(baseAmount, entry.amount);
            }
            if (baseAmount > 0)
            {
                var option = new GatheringOption { resource = deposit };
                int bonus = SumTech(x => x.bandGatheringBonus) +
                    builtStructures.Where(x => x != null).Sum(x => x.resourceGatheringBonus);
                option.available = manager.BandGatheringSupplies.Available(planetIndex, tileIndex, deposit, turn);
                option.amountToConsume = Mathf.Min(option.available, Mathf.Max(0, baseAmount + bonus));
                option.amount = option.amountToConsume;
                if (option.amount > 0) result.Add(option);
            }
        }

        AddRestingOption(result, Wood, WoodOn(tile), WoodSupplyKey, data.woodRestTurns, tileIndex);
        if (ReedsGrowOn(tile, tileIndex, tiles)) AddRestingOption(result, data.reeds, 1, ReedsSupplyKey, data.reedsRestTurns, tileIndex);
        return result;
    }

    /// <summary>Resources the Gather action would collect here, with their amounts.</summary>
    public List<ResourceCost> GetGatherableResources() => GetGatheringOptions()
        .Where(x => x.amount > 0).Select(x => new ResourceCost { resource = x.resource, amount = x.amount }).ToList();

    public bool CanGatherResources(out string reason)
    {
        reason = string.Empty;
        if (data == null || owner == null) { reason = "This Band has no owner or data."; return false; }
        if (state != BandState.Packed) { reason = "Pack your Band to gather resources"; return false; }
        if (hasGatheredThisTurn) { reason = "This Band has already gathered resources this turn."; return false; }
        if (currentMovePoints < GatherMovementCost) { reason = "Not enough movement to gather."; return false; }
        if (GameManager.Instance == null) { reason = "Gathering is unavailable until the game is ready."; return false; }
        if (data.gatheringWood == null && (data.gatherableResources == null || data.gatherableResources.Count == 0))
        { reason = "This Band has no gatherable resources configured."; return false; }
        if (!GetGatheringOptions().Any(x => x.amount > 0))
        {
            int rest = WoodRestsFor;
            reason = rest > 0 ? $"The wood here has been picked up. There will be more in {rest} {(rest == 1 ? "turn" : "turns")}." : "There is nothing to gather on this tile.";
            return false;
        }
        return true;
    }

    public bool GatherResources()
    {
        if (!CanGatherResources(out _)) return false;
        var manager = GameManager.Instance;
        int turn = CurrentTurn;
        var gathered = new List<ResourceCost>();
        foreach (var option in GetGatheringOptions())
        {
            int amount = option.amountToConsume;
            if (option.restKey != null)
                amount = manager.BandGatheringSupplies.UseAndRest(planetIndex, currentTileIndex, option.restKey, turn, 1, option.restTurns) ? amount : 0;
            else
                amount = manager.BandGatheringSupplies.Take(planetIndex, currentTileIndex,
                    option.resource, turn, amount);
            if (amount > 0) gathered.Add(new ResourceCost { resource = option.resource, amount = amount });
        }
        if (gathered.Count == 0) return false;
        currentMovePoints -= GatherMovementCost;
        hasGatheredThisTurn = true;
        foreach (var item in gathered)
        {
            owner.AddResource(item.resource, item.amount);
            BandResourceGathered?.Invoke(this, item.resource, item.amount);
        }
        if (gathered.Any(x => x.resource == Wood))
            foreach (var band in owner.bands) if (band != null) band.RelightFire();
        PlayPackedForageAnimation();
        UnitSounds.Plays(UnitSounds.WorkFor(gathered[0].resource), this);
        NotifyChanged();
        return true;
    }

    public bool QueueStructure(BandStructureData structure)
    {
        if (!CanQueueStructure(structure, out _)) return false;
        if (!structure.Pay(owner)) return false;
        if (structure.goldCost > 0) owner.gold -= structure.goldCost;
        queuedStructure = structure; queuedUnit = null; queuedEquipment = null; productionProgress = 0; NotifyChanged(); return true;
    }

    public bool CanQueueStructure(BandStructureData structure, out string reason)
    {
        reason = string.Empty;
        if (state != BandState.Encamped) { reason = "Encamp to build"; return false; }
        if (structure == null || data == null || !data.allowedStructures.Contains(structure)) { reason = "Not available to this Band"; return false; }
        if (HasBuiltStructure(structure)) { reason = "Completed"; return false; }
        if (queuedStructure == structure) { reason = "In progress"; return false; }
        if (queuedStructure != null || queuedUnit != null || queuedEquipment != null) { reason = "Production already active"; return false; }
        if (owner == null) { reason = "No owner"; return false; }
        reason = MissingKnowledge(owner, new[] { structure.requiredTech }, new[] { structure.requiredCulture });
        if (reason.Length > 0) return false;
        foreach (var required in structure.requiredStructures ?? Array.Empty<BandStructureData>())
            if (required != null && !HasBuiltStructure(required))
            { reason = $"Needs {required.structureName}"; return false; }
        if (owner.gold < structure.goldCost) { reason = $"Requires {structure.goldCost} Gold"; return false; }
        if (!structure.CanBePaidBy(owner)) { reason = $"Needs {structure.DescribeCosts()}"; return false; }
        return true;
    }

    public bool QueueMilitaryUnit(CombatUnitData unit)
    {
        if (!CanQueueMilitaryUnit(unit, out _)) return false;
        if (!ResourceCost.Consume(owner, unit.requiredResourceCosts, unit.hasSubstituteResourceCosts)) return false;
        if (unit.goldCost > 0) owner.gold -= unit.goldCost;
        queuedUnit = unit; queuedStructure = null; queuedEquipment = null; productionProgress = 0; NotifyChanged(); return true;
    }

    public bool CanQueueMilitaryUnit(CombatUnitData unit, out string reason)
    {
        reason = string.Empty;
        if (state != BandState.Encamped) { reason = "Encamp to recruit"; return false; }
        if (unit == null || data == null || !unit.buildableByBand || !data.allowedMilitaryRecruitment.Contains(unit)) { reason = "Not recruitable by this Band"; return false; }
        if (owner == null) { reason = "No owner"; return false; }
        reason = MissingKnowledge(owner, unit.requiredTechs, unit.requiredCultures);
        if (reason.Length > 0) return false;
        if (!unit.IsBuildableFor(owner)) { reason = unit.AreObsoleteFor(owner) ? "Your people have better fighters now" : "Your people do not have this unit"; return false; }
        if (owner.gold < unit.goldCost) { reason = $"Requires {unit.goldCost} Gold"; return false; }
        if (!ResourceCost.CanAfford(owner, unit.requiredResourceCosts, unit.hasSubstituteResourceCosts))
        { reason = "Needs " + ResourceCost.FormatCosts(unit.requiredResourceCosts, unit.hasSubstituteResourceCosts).Replace(" OR ", " or "); return false; }
        if (garrison.Count >= GarrisonCapacity) { reason = "Garrison full"; return false; }
        if (queuedUnit == unit) { reason = "In progress"; return false; }
        if (queuedStructure != null || queuedUnit != null || queuedEquipment != null) { reason = "Production already active"; return false; }
        return true;
    }

    public bool QueueEquipment(EquipmentData equipment)
    {
        if (!CanQueueEquipment(equipment, out _)) return false;
        if (!equipment.ConsumeProductionResources(owner)) return false;
        queuedEquipment = equipment; queuedStructure = null; queuedUnit = null; productionProgress = 0;
        NotifyChanged();
        return true;
    }

    public bool CanQueueEquipment(EquipmentData equipment, out string reason)
    {
        reason = string.Empty;
        if (state != BandState.Encamped) { reason = "Encamp to manufacture equipment"; return false; }
        if (equipment == null) { reason = "No equipment selected"; return false; }
        if (equipment.equipmentAge != TechAge.PaleolithicAge)
        { reason = "Bands can only manufacture Paleolithic equipment"; return false; }
        if (owner == null) { reason = "No owner"; return false; }
        reason = MissingKnowledge(owner, equipment.requiredTechs, equipment.requiredCultures);
        if (reason.Length > 0) return false;
        foreach (var required in equipment.requiredBandStructures ?? Array.Empty<BandStructureData>())
            if (required != null && !HasBuiltStructure(required))
            { reason = $"Needs {required.structureName}"; return false; }
        if (!equipment.CanBeProducedBy(owner))
        {
            var goods = new List<string>();
            if (!ResourceCost.CanAfford(owner, equipment.requiredResourceCosts)) goods.Add(ResourceCost.FormatCosts(equipment.requiredResourceCosts));
            foreach (var group in equipment.substituteResourceGroups ?? Array.Empty<SubstituteResourceGroup>())
                if (group != null && !ResourceCost.CanAfford(owner, group.alternatives, true)) goods.Add(ResourceCost.FormatCosts(group.alternatives, true).Replace(" OR ", " or "));
            reason = goods.Count > 0 ? "Needs " + string.Join(", ", goods) : "Your people cannot make this";
            return false;
        }
        if (queuedStructure != null || queuedUnit != null || queuedEquipment != null)
        { reason = "Production already active"; return false; }
        if (equipment.productionCost <= 0) { reason = "This equipment has no production cost"; return false; }
        return true;
    }

    public void ProcessProduction(int production)
    {
        if (state != BandState.Encamped || owner == null || (queuedStructure == null && queuedUnit == null && queuedEquipment == null)) return;
        productionProgress = (int)Math.Min(int.MaxValue, (long)productionProgress + Mathf.Max(0, production));
        if (queuedStructure != null && productionProgress >= queuedStructure.productionCost)
        {
            var completed = queuedStructure;
            builtStructures.RemoveAll(existing => StructureIncludes(completed.upgradesStructure, existing));
            builtStructures.Add(completed); queuedStructure = null; productionProgress = 0;
            StockUpWood();
            RefreshStructureVisuals(); BandStructureCompleted?.Invoke(this, completed);
            BandProductionCompleted?.Invoke(this, completed);
            owner?.RecalculateCachedYieldRates();
        }
        else if (queuedEquipment != null && productionProgress >= Mathf.Max(1, queuedEquipment.productionCost))
        {
            var completed = queuedEquipment; queuedEquipment = null; productionProgress = 0;
            owner.AddEquipment(completed);
            BandEquipmentProduced?.Invoke(this, completed);
            BandProductionCompleted?.Invoke(this, completed);
        }
        else if (queuedUnit != null && productionProgress >= Mathf.Max(1, queuedUnit.bandProductionCost))
        {
            var completed = queuedUnit;
            productionProgress = Mathf.Max(1, completed.bandProductionCost);
            if (SpawnAndGarrison(completed))
            {
                queuedUnit = null; productionProgress = 0;
                BandProductionCompleted?.Invoke(this, completed);
                owner?.RecalculateCachedYieldRates();
            }
        }
        NotifyChanged();
    }

    public bool TryAddToGarrison(CombatUnit unit) => TryAddToGarrison(unit, false);

    public bool RestoreGarrisonUnit(CombatUnit unit) => TryAddToGarrison(unit, true);

    private bool TryAddToGarrison(CombatUnit unit, bool completingRecruitment)
    {
        if (unit == null || unit.owner != owner || unit.planetIndex != planetIndex || garrison.Contains(unit) || garrison.Count >= GarrisonCapacity) return false;
        if (!completingRecruitment && queuedUnit != null && garrison.Count + 1 >= GarrisonCapacity) return false;
        if (unit.currentTileIndex >= 0 && unit.currentTileIndex != currentTileIndex) return false;
        var occ = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;
        if (unit.currentTileIndex >= 0) occ?.ClearOccupantById(unit.currentTileIndex, unit.currentLayer, unit.gameObject.GetRuntimeId());
        garrison.Add(unit); unit.StoreInBand(this); BandGarrisonChanged?.Invoke(this); NotifyChanged(); return true;
    }

    public bool FormArmy(IList<CombatUnit> selected, out CombatUnit representative)
    {
        representative = null;
        if (selected == null || selected.Count == 0 || selected.Any(x => x == null || !garrison.Contains(x))) return false;
        if (selected.Count > (owner != null ? owner.GetMaxArmySize() : CampaignArmyService.DefaultArmySize)) return false;
        // Only one army can stand at the camp; the previous one has to march out first.
        var occ = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;
        if (occ != null && occ.GetAllOccupantObjects(currentTileIndex, TileLayer.Surface).Any(x => x != null && x != gameObject)) return false;
        string id = Guid.NewGuid().ToString("N");
        for (int i = 0; i < selected.Count; i++)
        {
            var unit = selected[i]; garrison.Remove(unit); unit.ReleaseFromBand(currentTileIndex, planetIndex);
            unit.AssignMilitaryFormation(id, MilitaryFormationType.Army); unit.stackSlot = i;
            if (i == 0) representative = unit;
        }
        occ?.TryAddAlongsideCamp(currentTileIndex, representative.currentLayer, representative.gameObject);
        CampaignArmyService.RefreshPresentation(representative); BandGarrisonChanged?.Invoke(this); NotifyChanged(); return true;
    }

    public void ReleaseSurvivingGarrisonAsArmy()
    {
        FormArmy(garrison.Where(x => x != null && x.currentHealth > 0).ToList(), out _);
    }

    public bool TryGarrisonArmy(CombatUnit army, out string reason)
    {
        reason = string.Empty;
        if (army == null) { reason = "Missing army."; return false; }
        var members = CampaignArmyService.GetMembers(army);
        if (owner == null || army.owner != owner) { reason = "Band and army must have the same owner."; return false; }
        if (army.planetIndex != planetIndex || army.currentLayer != TileLayer.Surface || army.currentTileIndex != currentTileIndex)
        { reason = "Army and Band must share a compatible campaign location."; return false; }
        int availableCapacity = Mathf.Max(0, GarrisonCapacity - (queuedUnit != null ? 1 : 0));
        if (members.Count == 0 || garrison.Count + members.Count > availableCapacity)
        {
            reason = $"Not enough garrison capacity ({garrison.Count + members.Count}/{availableCapacity})." +
                (queuedUnit != null ? " Queued recruitment reserves a slot." : string.Empty);
            return false;
        }
        if (members.Any(x => x == null || x.owner != owner || x.planetIndex != planetIndex || x.currentLayer != TileLayer.Surface ||
            x.currentTileIndex != currentTileIndex || x.IsTransported || x.isStored || x.IsBandGarrisoned))
        { reason = "One or more army members cannot be garrisoned."; return false; }

        foreach (var member in members)
        {
            var occ = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;
            occ?.ClearOccupantById(currentTileIndex, member.currentLayer, member.gameObject.GetRuntimeId());
            garrison.Add(member);
            member.StoreInBand(this);
        }
        BandGarrisonChanged?.Invoke(this);
        NotifyChanged();
        return true;
    }

    public bool CanFoundSettlement(out string reason)
    {
        reason = string.Empty;
        if (data == null || !data.canFoundSettlement) { reason = "This Band cannot found a settlement."; return false; }
        if (state != BandState.Encamped) { reason = "Encamp before founding a settlement."; return false; }
        if (owner == null) { reason = "This Band has no owner."; return false; }
        if (!owner.CanFoundMoreCities()) { reason = $"City capacity reached ({owner.cities.Count}/{owner.CurrentCityCap})."; return false; }
        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        var tile = ts != null ? ts.GetTileData(currentTileIndex) : null;
        if (tile == null || !tile.isLand) { reason = "A settlement requires a valid land tile."; return false; }
        const int minimumCityDistance = 4;
        var civilizations = CivilizationManager.Instance != null ? CivilizationManager.Instance.GetAllCivs() : null;
        if (civilizations != null)
            foreach (var civilization in civilizations)
                foreach (var city in civilization.cities)
                    if (city != null && city.planetIndex == planetIndex && ts.GetWrappedHexDistance(currentTileIndex, city.centerTileIndex) < minimumCityDistance)
                    { reason = "Too close to another settlement."; return false; }
        return true;
    }

    public City FoundSettlement(out string reason)
    {
        if (!CanFoundSettlement(out reason)) return null;
        int oldCount = owner.cities.Count;
        owner.FoundNewCity(currentTileIndex, null, GameManager.Instance?.GetPlanetGenerator(planetIndex), GameManager.PlanetLayerType.Surface);
        if (owner.cities.Count <= oldCount) { reason = "Settlement creation failed."; return null; }
        City city = owner.cities[owner.cities.Count - 1];
        PassOnTo(city);
        city.UpdateLabel();
        ReleaseSurvivingGarrisonAsArmy();
        DestroyBand(BandLossReason.ConvertedToSettlement);
        return city;
    }

    /// <summary>Tile-agnostic eligibility check, suitable for enabling a "splinter" UI action before a target tile is chosen.</summary>
    public bool CanSplinterNewBand(out string reason)
    {
        reason = string.Empty;
        if (data == null || !data.canSplinterNewBand) { reason = "This Band cannot splinter."; return false; }
        if (owner == null) { reason = "This Band has no owner."; return false; }
        if (owner.BandCount >= owner.BandCap)
        { reason = $"Band cap reached ({owner.BandCount}/{owner.BandCap}). Language allows 2 Bands; Storytelling allows 3."; return false; }
        if (population < data.splinterMinimumPopulation) { reason = $"Requires {data.splinterMinimumPopulation} population (has {population})."; return false; }
        if (currentMovePoints < data.splinterMovementCost) { reason = "Not enough movement points."; return false; }
        return true;
    }

    public bool CanSplinterNewBand(int targetTileIndex, out string reason)
    {
        if (!CanSplinterNewBand(out reason)) return false;
        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        var tile = ts != null ? ts.GetTileData(targetTileIndex) : null;
        if (GetMovementCost(tile) >= 99) { reason = "Target tile is not passable land."; return false; }
        if (currentTileIndex < 0 || ts.GetWrappedHexDistance(currentTileIndex, targetTileIndex) != 1) { reason = "Target tile must be adjacent."; return false; }
        if (!HexEdgeTraversal.CanCross(ts, currentTileIndex, targetTileIndex)) { reason = "Impassable cliff."; return false; }
        var occ = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;
        if (occ != null && occ.GetOccupantObject(targetTileIndex, TileLayer.Surface) != null) { reason = "Target tile is occupied."; return false; }
        return true;
    }

    public Band SplinterNewBand(int targetTileIndex, out string reason)
    {
        if (!CanSplinterNewBand(targetTileIndex, out reason)) return null;

        currentMovePoints -= data.splinterMovementCost;
        int previousPopulation = population;
        // Guards against a misconfigured minimum/cost pair ever zeroing out the source Band.
        population = Mathf.Max(1, population - data.splinterPopulationCost);
        if (population != previousPopulation)
            BandPopulationChanged?.Invoke(this, previousPopulation, population);

        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        Vector3 spawnPosition = ts != null ? ts.GetTileSurfacePosition(targetTileIndex) : transform.position;
        GameObject newBandObject = data.prefab != null
            ? Instantiate(data.prefab, spawnPosition, Quaternion.identity, transform.parent)
            : new GameObject($"{data.displayName} Band", typeof(Band));
        if (data.prefab == null) { newBandObject.transform.position = spawnPosition; newBandObject.transform.SetParent(transform.parent, true); }
        var newBand = newBandObject.GetComponent<Band>();
        if (newBand == null)
        {
            Debug.LogWarning($"[Band] Splinter prefab for '{data.displayName}' has no Band component; using a functional runtime Band.", this);
            Destroy(newBandObject);
            newBandObject = new GameObject($"{data.displayName} Band", typeof(Band));
            newBandObject.transform.position = spawnPosition;
            newBandObject.transform.SetParent(transform.parent, true);
            newBand = newBandObject.GetComponent<Band>();
        }

        newBand.Initialize(data, owner, planetIndex, targetTileIndex, null, false, data.splinterPopulationCost);
        newBand.builtStructures.Clear(); // Splinters never inherit built structures; only the knowledge of fire carries over.
        newBand.SyncAutomaticStructures();
        BandPopulationChanged?.Invoke(newBand, 0, newBand.population);
        owner?.RecalculateCachedYieldRates();
        BandSplintered?.Invoke(this, newBand);
        NotifyChanged();
        return newBand;
    }

    public void Capture(Civilization newOwner)
    {
        if (newOwner == null || newOwner == owner) return;
        UnitMovementController.Instance?.CancelBandMove(this, true);
        DropPeople(); savedPeople = null; // whoever is left follows the new owner
        var old = owner; old?.UnregisterBand(this); owner = newOwner; newOwner.RegisterBand(this); SyncAutomaticStructures(); RefreshVisual();
        RefreshOwnerVision(old); RefreshOwnerVision(newOwner);
        BandCaptured?.Invoke(this, old, newOwner);
        NotifyChanged();
    }

    public void DestroyBand(BandLossReason reason)
    {
        UnitMovementController.Instance?.CancelBandMove(this, true);
        if (reason != BandLossReason.ConvertedToSettlement && population > 0)
        {
            int dead = population;
            population = 0;
            BandPopulationLost?.Invoke(this, dead, reason);
        }
        if (reason == BandLossReason.Starvation || reason == BandLossReason.Scripted || reason == BandLossReason.WinterAttrition)
            FormArmy(garrison.Where(x => x != null && x.currentHealth > 0)
                .Take(owner != null ? owner.GetMaxArmySize() : CampaignArmyService.DefaultArmySize).ToList(), out _);
        DropPeople();
        // Anyone still inside has no camp left to return to.
        foreach (var unit in garrison.ToList())
        {
            garrison.Remove(unit);
            if (unit != null) { owner?.combatUnits.Remove(unit); Destroy(unit.gameObject); }
        }
        CleanupLifecycle();
        RefreshOwnerVision(owner); BandDestroyed?.Invoke(this, reason); Destroy(gameObject);
    }

    private void EnsureWorldUI()
    {
        if (worldUi == null)
        {
            foreach (var candidate in GetComponentsInChildren<BandWorldUI>(true))
            {
                if (stateVisual != null && candidate.transform.IsChildOf(stateVisual.transform)) continue;
                worldUi = candidate;
                break;
            }
        }
        if (worldUi == null)
        {
            worldUi = BandWorldUI.CreateRuntime(this);
            Debug.Log($"[BandPresentation] Band '{name}' had no authored world marker; created runtime fallback.", this);
        }
        worldUi.Initialize(this);
    }

    private void CleanupLifecycle()
    {
        if (lifecycleCleanedUp) return;
        lifecycleCleanedUp = true;
        WorldSpatialIndex.Bands.Remove(this);
        UnitMovementController.Instance?.CancelBandMove(this, true);
        if (currentTileIndex >= 0)
            (TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance)
                ?.ClearOccupantById(currentTileIndex, TileLayer.Surface, gameObject.GetRuntimeId());
        UnitRegistry.Unregister(gameObject);
        owner?.UnregisterBand(this);
    }

    HexMapChunkManager wrapOwner;
    int wrapTile = -1, wrapPlanet = -1;
    void TrackWrappedTile()
    {
        if (currentTileIndex < 0 || !(true)) return;
        if (wrapOwner && wrapOwner.IsBuilt && wrapTile == currentTileIndex && wrapPlanet == planetIndex &&
            wrapOwner.PlanetGenerator && wrapOwner.PlanetGenerator.planetIndex == planetIndex && wrapOwner.RegisteredAt(gameObject, currentTileIndex)) return;
        var map = TileSystem.GetForPlanet(planetIndex)?.ResolveTerrainRenderer();
        if (wrapOwner && map != wrapOwner) wrapOwner.UnregisterObjectForWrap(gameObject);
        wrapOwner = map;
        if (!map || !map.IsBuilt) return;
        wrapPlanet = planetIndex;
        wrapTile = currentTileIndex;
        map.RegisterObjectForWrapAtTile(currentTileIndex, gameObject);
    }

    void LateUpdate() => TrackWrappedTile();

    private void OnDestroy()
    {
        CleanupLifecycle();
    }

    private void NotifyChanged()
    {
        if (Application.isPlaying) { EnsureWorldUI(); worldUi?.Refresh(); RefreshHomes(); }
        BandChanged?.Invoke(this);
    }

    public int GetProductionYield(EquipmentData equipment = null)
    {
        int production = data.encampedYields.production +
            builtStructures.Where(x => x != null).Sum(x => x.yields.production);
        if (equipment != null || queuedEquipment != null)
            production += builtStructures.Where(x => x != null && (state == BandState.Encamped || x.activeWhilePacked))
                .Sum(x => x.equipmentProductionBonus);
        return Mathf.Max(0, production);
    }
    private void SpawnStartingGarrison(IEnumerable<StartingBandGarrisonEntry> startingGarrisonOverride)
    {
        var entries = startingGarrisonOverride != null ? startingGarrisonOverride.ToList() : data.startingGarrison;
        foreach (var entry in entries)
        {
            if (entry == null || entry.unit == null || entry.count <= 0) continue;
            for (int i = 0; i < entry.count; i++)
            {
                if (SpawnAndGarrison(entry.unit)) continue;
                Debug.LogWarning($"[Band] Could not add starting {entry.unit.unitName} to {data.displayName}; check its prefab and garrison capacity ({Garrison.Count}/{GarrisonCapacity}).");
                break;
            }
        }
    }
    private bool SpawnAndGarrison(CombatUnitData unitData)
    {
        if (unitData == null || owner == null || garrison.Count >= GarrisonCapacity) return false;
        var prefab = unitData.GetPrefab(owner);
        if (prefab == null || prefab.GetComponent<CombatUnit>() == null) return false;
        var go = Instantiate(prefab, transform.position, Quaternion.identity, transform.parent); var unit = go.GetComponent<CombatUnit>();
        unit.Initialize(unitData, owner); unit.planetIndex = planetIndex; unit.currentTileIndex = currentTileIndex;
        unit.RegisterToRegistry();
        if (owner != null && !owner.combatUnits.Contains(unit)) owner.combatUnits.Add(unit);
        if (TryAddToGarrison(unit, true)) return true;
        owner.combatUnits.Remove(unit);
        UnitRegistry.Unregister(go);
        Destroy(go);
        Debug.LogWarning($"[Band] Could not garrison completed {unitData.unitName}; production remains queued.", this);
        return false;
    }

    public string GetProductionBlockedReason()
    {
        if (queuedUnit == null || productionProgress < Mathf.Max(1, queuedUnit.bandProductionCost)) return string.Empty;
        if (garrison.Count >= GarrisonCapacity) return "Garrison full; free a slot to complete recruitment.";
        if (owner == null) return "Recruitment requires an owner.";
        var prefab = queuedUnit.GetPrefab(owner);
        if (prefab == null || prefab.GetComponent<CombatUnit>() == null) return "Recruitment requires a valid unit prefab.";
        return string.Empty;
    }
    private void PositionVisual() { var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance; if (ts != null && currentTileIndex >= 0) { transform.position = ts.GetTileSurfacePosition(currentTileIndex); ts.ResolveTerrainRenderer()?.RegisterObjectForWrapAtTile(currentTileIndex, gameObject); } }
    private static void RefreshOwnerVision(Civilization civilization)
    {
        if (civilization != null && UnitVisionManager.Instance != null)
            UnitVisionManager.Instance.UpdateVisionForCiv(UnitVisionManager.GetCivIndex(civilization));
    }
    /// <summary>Rebuilds presentation from Band data. Runtime visuals are never persistent state.</summary>
    public void RefreshVisual()
    {
        SuppressShellPresentation();
        ClearVisuals();
        GameObject visualPrefab = ResolveStateVisualPrefab();
        if (visualPrefab == null)
        {
            EnsureWorldUI();
            return;
        }
        stateVisual = Instantiate(visualPrefab, visualRoot != null ? visualRoot : transform, false);
        // Preserve authored rotation and scale; only position the visual at its parent origin.
        stateVisual.transform.localPosition = Vector3.zero;
        DisableNestedGameplayComponents(stateVisual);
        if (state == BandState.Encamped && stateVisual.TryGetComponent(out BandCampVisual campVisual))
        {
            var grid = GameManager.Instance?.GetPlanetGenerator(planetIndex)?.Grid;
            campVisual.FitToTile(grid != null && grid.IsBuilt ? grid.GetLookupData().s : 0f);
        }
        if (state == BandState.Packed)
        {
            var everybody = CampaignTroops.Crowd(stateVisual);
            InitializePackedAnimators();
            travellers = TravellingPeople.Attach(stateVisual, everybody, planetIndex, ShowWalking);
        }
        else
        {
            RefreshStructureVisuals();
            RefreshFireVisual();
        }
        EnsureWorldUI();
    }

    private void SuppressShellPresentation()
    {
        if (visualRoot == null) return;
        foreach (var renderer in GetComponentsInChildren<Renderer>(true))
            if (!renderer.transform.IsChildOf(visualRoot)) renderer.enabled = false;
        foreach (var animator in GetComponentsInChildren<Animator>(true))
            if (!animator.transform.IsChildOf(visualRoot)) animator.enabled = false;
    }

    private void DisableNestedGameplayComponents(GameObject visual)
    {
        foreach (var nestedBand in visual.GetComponentsInChildren<Band>(true))
            nestedBand.enabled = false;
        foreach (var nestedCollider in visual.GetComponentsInChildren<Collider>(true))
            nestedCollider.enabled = false;
        foreach (var nestedWorldUi in visual.GetComponentsInChildren<BandWorldUI>(true))
            nestedWorldUi.gameObject.SetActive(false);
    }

    /// <summary>Updates only the campfire of the camp: burning, down to embers or out.</summary>
    public void RefreshFireVisual()
    {
        if (state != BandState.Encamped || stateVisual == null) return;

        var camp = stateVisual.GetComponentInChildren<BandCampVisual>(true);
        if (camp == null)
        {
            Debug.LogWarning($"[Band] Encamped visual '{stateVisual.name}' has no BandCampVisual; its Fire Root cannot be updated.", stateVisual);
            return;
        }

        camp.SetFire(Fire);
    }

    private void InitializePackedAnimators()
    {
        packedAnimators = stateVisual != null
            ? stateVisual.GetComponentsInChildren<Animator>(true)
            : Array.Empty<Animator>();

        float minimumSpeed = Mathf.Min(packedAnimatorSpeedRange.x, packedAnimatorSpeedRange.y);
        float maximumSpeed = Mathf.Max(packedAnimatorSpeedRange.x, packedAnimatorSpeedRange.y);
        foreach (var animator in packedAnimators)
        {
            if (animator == null) continue;

            // Packed actor clips must be in-place; the Band presentation root supplies all travel.
            animator.applyRootMotion = false;
            animator.speed = UnityEngine.Random.Range(minimumSpeed, maximumSpeed);
            SetAnimatorIntegerIfPresent(animator, packedIdleVariantParameter,
                UnityEngine.Random.Range(0, Mathf.Max(1, packedIdleVariantCount)));
            SetAnimatorIntegerIfPresent(animator, packedWalkVariantParameter,
                UnityEngine.Random.Range(0, Mathf.Max(1, packedWalkVariantCount)));
            SetPackedAnimatorState(animator, false);

            if (!animator.isActiveAndEnabled || animator.runtimeAnimatorController == null) continue;
            animator.Update(0f);
            AnimatorStateInfo stateInfo = animator.GetCurrentAnimatorStateInfo(0);
            if (stateInfo.loop) animator.Play(stateInfo.fullPathHash, 0, UnityEngine.Random.value);
        }
    }

    private TravellingPeople travellers; // each of them walks when his own feet do

    private void SetPackedAnimatorsMoving(bool moving)
    {
        if (moving) StopPackedForageAnimation();
        foreach (var animator in packedAnimators)
            if (travellers == null) ShowWalking(animator, moving);
            else if (animator != null) SetPackedAnimatorState(animator, travellers.IsWalking(animator));
    }

    private void ShowWalking(Animator animator, bool walking)
    {
        if (!SetPackedAnimatorState(animator, walking))
            PlayFallbackMovementClip(animator, walking);
    }

    private bool SetPackedAnimatorState(Animator animator, bool moving)
    {
        bool hasWalkingParameter = SetAnimatorBoolIfPresent(animator, packedMovingParameter, moving);
        SetAnimatorBoolIfPresent(animator, packedIdleParameter, !moving && packedForageRoutine == null);
        return hasWalkingParameter;
    }

    private void PlayPackedForageAnimation()
    {
        if (state != BandState.Packed || !isActiveAndEnabled || packedAnimators.Length == 0) return;
        StopPackedForageAnimation();
        bool triggered = false;
        foreach (var animator in packedAnimators)
        {
            if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null) continue;
            foreach (var parameter in animator.parameters)
            {
                if (parameter.nameHash != PackedForageTrigger || parameter.type != AnimatorControllerParameterType.Trigger) continue;
                SetAnimatorBoolIfPresent(animator, packedIdleParameter, false);
                animator.SetTrigger(PackedForageTrigger);
                triggered = true;
                break;
            }
        }
        if (triggered) packedForageRoutine = StartCoroutine(RestorePackedIdleAfterForaging());
    }

    private IEnumerator RestorePackedIdleAfterForaging()
    {
        yield return new WaitForSeconds(0.85f);
        packedForageRoutine = null;
        if (visualMoveRoutine == null && !queuedTravelVisualActive) SetPackedAnimatorsMoving(false);
    }

    private void StopPackedForageAnimation()
    {
        if (packedForageRoutine == null) return;
        StopCoroutine(packedForageRoutine);
        packedForageRoutine = null;
        foreach (var animator in packedAnimators)
            if (animator != null && animator.isActiveAndEnabled && animator.runtimeAnimatorController != null &&
                Array.Exists(animator.parameters, parameter => parameter.nameHash == PackedForageTrigger &&
                    parameter.type == AnimatorControllerParameterType.Trigger))
                animator.ResetTrigger(PackedForageTrigger);
    }

    private static bool SetAnimatorBoolIfPresent(Animator animator, string parameterName, bool value)
    {
        if (animator == null || string.IsNullOrEmpty(parameterName)) return false;
        int hash = Animator.StringToHash(parameterName);
        foreach (var parameter in animator.parameters)
            if (parameter.nameHash == hash && parameter.type == AnimatorControllerParameterType.Bool)
            {
                animator.SetBool(hash, value);
                return true;
            }
        return false;
    }

    private static void PlayFallbackMovementClip(Animator animator, bool moving)
    {
        if (animator == null || animator.runtimeAnimatorController == null) return;
        string[] preferredTerms = moving
            ? new[] { "walk", "run", "move", "locomotion" }
            : new[] { "idle", "stand", "breath" };
        var clip = animator.runtimeAnimatorController.animationClips
            .Where(candidate => candidate != null && preferredTerms.Any(term => candidate.name.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0))
            .OrderBy(candidate => candidate.name.Length)
            .FirstOrDefault();
        if (clip == null) return;
        animator.CrossFadeInFixedTime(clip.name, 0.08f, 0, 0f);
    }

    private void FacePackedVisualTowards(Vector3 direction)
    {
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f) return;
        // Turned gradually by MovePackedVisualToRest instead of snapping.
        packedTargetFacing = Quaternion.LookRotation(direction.normalized, Vector3.up);
        hasPackedTargetFacing = true;
    }

    private static void SetAnimatorIntegerIfPresent(Animator animator, string parameterName, int value)
    {
        if (animator == null || string.IsNullOrEmpty(parameterName)) return;
        int hash = Animator.StringToHash(parameterName);
        foreach (var parameter in animator.parameters)
            if (parameter.nameHash == hash && parameter.type == AnimatorControllerParameterType.Int)
            {
                animator.SetInteger(hash, value);
                return;
            }
    }

    private Vector3 GetPackedVisualWorldPosition()
    {
        Transform movementRoot = GetPackedVisualMovementRoot();
        return movementRoot != null ? movementRoot.position : transform.position;
    }

    private Transform GetPackedVisualMovementRoot()
    {
        if (visualRoot != null && visualRoot != transform) return visualRoot;
        return stateVisual != null ? stateVisual.transform : null;
    }

    private void BeginPackedVisualMovement(Vector3 startWorldPosition)
    {
        Transform movementRoot = GetPackedVisualMovementRoot();
        if (movementRoot == null) return;

        Vector3 restingLocalPosition = visualMoveRoutine != null && visualMovementRoot == movementRoot
            ? visualMovementRestingLocalPosition
            : movementRoot.localPosition;
        if (visualMoveRoutine != null) StopCoroutine(visualMoveRoutine);

        if (visualMoveRoutine == null) { visualSpeed = Vector3.zero; visualSpin = 0f; }
        visualStepDone = false;
        visualMovementRoot = movementRoot;
        visualMovementRestingLocalPosition = restingLocalPosition;
        movementRoot.position = visualShown = startWorldPosition;
        SetPackedAnimatorsMoving(true);
        UnitSounds.Moves(this, movementRoot);
        visualMoveRoutine = StartCoroutine(MovePackedVisualToRest(movementRoot, restingLocalPosition));
    }

    private IEnumerator MovePackedVisualToRest(Transform movementRoot, Vector3 restingLocalPosition)
    {
        Vector3 startWorldPosition = movementRoot.position;
        var terrain = (TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance)?.ResolveTerrainRenderer();
        float duration = Mathf.Max(0.01f, visualMoveDuration);
        float elapsed = 0f;
        // The figures follow a point that goes straight from tile to tile. That rounds off the corners, the start and the end.
        bool GoesOn() => queuedTravelVisualActive && HasMoveOrder && currentMovePoints > 0 && state == BandState.Packed;
        while (elapsed < duration || (elapsed < duration + 1.5f && (GoesOn() || !Arrived())))
        {
            if (movementRoot == null)
            {
                visualMoveRoutine = null;
                visualMovementRoot = null;
                yield break;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            elapsed += dt;
            float t = Mathf.Clamp01(elapsed / duration);
            if (t >= 1f) visualStepDone = true;
            if (hasPackedTargetFacing && dt > 0f)
                transform.rotation = Quaternion.Euler(0f, Mathf.SmoothDampAngle(transform.eulerAngles.y, packedTargetFacing.eulerAngles.y, ref visualSpin, 0.26f, UnitVisualMotion.FastestTurn, dt), 0f);
            Transform parent = movementRoot.parent;
            Vector3 restWorldPosition = parent != null ? parent.TransformPoint(restingLocalPosition) : restingLocalPosition;
            if (dt > 0f) visualShown = Vector3.SmoothDamp(visualShown, Vector3.Lerp(startWorldPosition, restWorldPosition, t), ref visualSpeed, 0.2f, float.PositiveInfinity, dt);
            // The way from tile to tile is straight, the land is not.
            Vector3 onGround = visualShown;
            if (terrain != null && terrain.TryGetGround(visualShown, out float height)) onGround.y = height;
            movementRoot.position = onGround;
            yield return null;
        }

        visualMoveRoutine = null;
        if (hasPackedTargetFacing && !queuedTravelVisualActive) transform.rotation = packedTargetFacing;
        movementRoot.localPosition = restingLocalPosition;
        if (!queuedTravelVisualActive) SetPackedAnimatorsMoving(false);
        visualMovementRoot = null;

        bool Arrived()
        {
            Transform parent = movementRoot != null ? movementRoot.parent : null;
            Vector3 rest = parent != null ? parent.TransformPoint(restingLocalPosition) : restingLocalPosition;
            return (visualShown - rest).sqrMagnitude < 0.0009f && (!hasPackedTargetFacing || Quaternion.Angle(transform.rotation, packedTargetFacing) < 1.5f);
        }
    }


    /// <summary>Reconstructs encamped attachments exclusively from builtStructures.</summary>
    public void RefreshStructureVisuals()
    {
        foreach (var visual in structureVisuals) if (visual != null) Destroy(visual); structureVisuals.Clear();
        if (state != BandState.Encamped || stateVisual == null) return;

        var camp = stateVisual.GetComponent<BandCampVisual>();
        var civData = owner != null ? owner.civData : null;
        if (camp == null && builtStructures.Any(x => x != null && x.GetVisualAttachmentPrefab(civData) != null))
        {
            Debug.LogWarning($"[Band] Encamped visual '{stateVisual.name}' has no BandCampVisual sockets; structure visuals were skipped.", stateVisual);
            return;
        }

        RefreshHomes();
        var occupied = new HashSet<Transform>();
        foreach (var structure in builtStructures.Where(x => x != null))
        {
            if (structure == data?.campfireStructure || structure.isShelterStructure) continue;
            GameObject prefab = structure.GetVisualAttachmentPrefab(civData);
            if (prefab == null)
            {
                Debug.LogWarning($"[Band] Structure '{structure.structureName}' has no visual attachment prefab; gameplay is unaffected.", this);
                continue;
            }
            if (camp == null || !camp.TryGetSocket(structure.visualSlot, occupied, out var anchor))
            {
                Debug.LogWarning($"[Band] Camp '{stateVisual.name}' has no available {structure.visualSlot} socket for '{structure.structureName}'; gameplay is unaffected.", this);
                continue;
            }

            var attachment = Instantiate(prefab, anchor, false);
            attachment.transform.localPosition = Vector3.zero;
            attachment.transform.localRotation = Quaternion.identity;
            occupied.Add(anchor);
            structureVisuals.Add(attachment);
            if (structure.fuelCapacity > 0) attachment.AddComponent<BandWoodStack>().Show(storedWood, WoodCapacity);
        }
        if (camp != null && data != null)
        {
            camp.ShowPeople(builtStructures, data.campfireStructure, data.sleepers, population, planetIndex);
            RefreshFireVisual();
        }
    }

    /// <summary>People sleep on furs until they have put up something better: first the huts of their culture, which count as its Lean-Tos, later real tents.</summary>
    private void RefreshHomes()
    {
        if (state != BandState.Encamped || stateVisual == null || data == null) return;
        var camp = stateVisual.GetComponent<BandCampVisual>();
        if (camp == null) return;
        var shelter = builtStructures.LastOrDefault(x => x != null && x.isShelterStructure);
        camp.ShowHomes(population, shelter == null ? data.sleepingPlaceVisual : shelter.GetVisualAttachmentPrefab(owner != null ? owner.civData : null));
    }

    public void ClearVisuals()
    {
        StopPackedForageAnimation();
        if (visualMoveRoutine != null)
        {
            StopCoroutine(visualMoveRoutine);
            visualMoveRoutine = null;
        }
        if (visualMovementRoot != null)
            visualMovementRoot.localPosition = visualMovementRestingLocalPosition;
        visualMovementRoot = null;
        SetPackedAnimatorsMoving(false);
        packedAnimators = Array.Empty<Animator>();
        travellers = null;

        foreach (var visual in structureVisuals) if (visual != null) Destroy(visual);
        structureVisuals.Clear();
        if (stateVisual != null) Destroy(stateVisual);
        stateVisual = null;
    }

    private void OnDisable()
    {
        queuedTravelVisualActive = false;
        StopPackedForageAnimation();
        SetPackedAnimatorsMoving(false);
    }

    private GameObject ResolveStateVisualPrefab()
    {
        if (data == null) return null;
        GameObject fallback = state == BandState.Packed ? data.packedVisual : data.encampedVisual;
        var visualOverride = data.civilizationVisualOverrides?.FirstOrDefault(x =>
            x != null && owner != null && x.civilization == owner.civData);
        if (visualOverride == null) return fallback;
        GameObject overridden = state == BandState.Packed ? visualOverride.packedVisual : visualOverride.encampedVisual;
        return overridden != null ? overridden : fallback;
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        if (visualRoot == null)
            Debug.LogWarning($"[Band] '{name}' has no visualRoot assigned; visuals will use the gameplay transform for backward compatibility.", this);
    }
#endif
}
