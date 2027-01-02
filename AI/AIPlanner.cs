using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;
using Debug = UnityEngine.Debug;

/// <summary>
/// The main AI orchestrator. Plans an entire turn's worth of commands for a civilization,
/// then executes them in priority order. This is the single entry point called by CivilizationManager.
///
/// Full turn pipeline:
///  0. Deploy surplus camp garrisons before caching/planning.
///  1. Generate DangerMaps for each planet the civ has units on.
///  2. Build AIContext (per-turn cache: frontiers, resource hotspots, threat summaries).
///  3. Update EmpireAI (persistent strategic state → produces EmpireIntent with HTN pillars/objectives).
///  4. Update OperationalPlanner (turns intent + objectives into per-unit role assignments).
///  5. Unstore sheltered units (when not winter).
///  6. Auto-form army groups for coordinated attacks.
///  7. Plan group-level actions (Rally/Advance/Attack/Hold) for army groups.
///  8. For remaining ungrouped units, use TacticalEvaluator (with context + assignment) for best command.
///  9. Apply score noise from AiBudget (difficulty scaling).
///  10. Sort all commands by score (highest first) and execute sequentially.
///
/// AiBudget controls search depth, candidate limits, and score noise per difficulty,
/// ensuring harder AI thinks deeper rather than getting resource bonuses.
/// </summary>
public class AIPlanner
{
    // Persistent danger maps: civ runtime id -> planet index -> DangerMap.
    // Created once per (civ, planet) and reused/updated incrementally across turns
    // instead of being rebuilt from scratch every AI turn (see EnsureDangerMaps).
    private readonly Dictionary<int, Dictionary<int, DangerMap>> dangerMapsByCiv = new Dictionary<int, Dictionary<int, DangerMap>>();

    // View over the current civ's planet->DangerMap dict for this turn (points into dangerMapsByCiv).
    private Dictionary<int, DangerMap> dangerMaps = new Dictionary<int, DangerMap>();
    private static readonly Dictionary<int, DangerMap> EmptyDangerMaps = new Dictionary<int, DangerMap>();

    private readonly ArmyGroupManager armyGroups = new ArmyGroupManager();

    // Empire layer: persistent per-civ strategic state
    private readonly Dictionary<int, EmpireAI> empireStates = new Dictionary<int, EmpireAI>();
    // Operational layer: persistent per-civ role assignments
    private readonly Dictionary<int, OperationalPlanner> opPlanners = new Dictionary<int, OperationalPlanner>();
    // Persistent per-civilization contexts. Static domains are reused across turns;
    // AIContext refreshes volatile threats conservatively.
    private readonly Dictionary<int, AIContext> contextsByCiv = new Dictionary<int, AIContext>();
    private AIContext currentContext;

    // Difficulty-scaling intelligence budget
    private AiBudget budget = AiBudget.ForDifficulty(AIDifficulty.Hard);

    // Planned commands for the current turn
    private readonly List<AICommand> plannedCommands = new List<AICommand>(64);
    private readonly HashSet<int> assignedUnits = new HashSet<int>();

    public IReadOnlyList<AICommand> PlannedCommands => plannedCommands;
    public ArmyGroupManager Groups => armyGroups;
    public AIContext Context => currentContext;
    public AiBudget Budget => budget;

    // Phase timing telemetry (ms per phase, readable by debug overlay)
    public float TimeDangerMap { get; private set; }
    public float TimeContext { get; private set; }
    public float TimeStrategic { get; private set; }
    public float TimeOperational { get; private set; }
    public float TimeTactical { get; private set; }
    public float TimeTotal { get; private set; }

    /// <summary>
    /// Set the intelligence budget (call once at game start or when difficulty changes).
    /// </summary>
    public void SetBudget(AiBudget newBudget) { if (newBudget != null) budget = newBudget; }
    public void SetDifficulty(AIDifficulty difficulty) => budget = AiBudget.ForDifficulty(difficulty);

    /// <summary>
    /// Full AI turn: plan then execute. Called from CivilizationManager.CompleteAITurn.
    /// </summary>
    public void ExecuteTurn(Civilization civ)
    {
        if (civ == null) return;
        DeployCampArmies(civ);
        PlanTurn(civ);
        ExecuteCommands();
        ExecutePostCommandDecisions(civ);
    }

    /// <summary>
    /// Executes the non-command actors after tactical commands have resolved.  The split turn
    /// coroutine calls this explicitly so planning and command execution can remain on separate
    /// frames without silently omitting Bands or executing tactical commands twice.
    /// </summary>
    public void ExecutePostCommandDecisions(Civilization civ)
    {
        if (civ == null) return;
        ExecuteHerdDecisions(civ);
        ExecuteBandDecisions(civ);
    }

    internal static void DeployCampArmies(Civilization civ)
    {
        EquipTroops(civ);
        PlaceTraps(civ);
        int capacity = civ.GetMaxArmySize();
        foreach (var band in (civ.bands ?? new List<Band>()).ToArray())
        {
            if (band == null || band.CurrentTileIndex < 0 ||
                !CanDeployAtCamp(band.gameObject, band.PlanetIndex, band.CurrentTileIndex)) continue;
            var available = band.Garrison.Where(x => x != null && x.currentHealth > 0).ToList();
            // A guard stays behind, unless the people are hungry, nobody dangerous is about and they can look after themselves.
            var ground = TileSystem.GetForPlanet(band.PlanetIndex) ?? TileSystem.Instance;
            bool allHunt = civ.GetNetFoodPerTurn() < 0 && band.People != null && band.People.currentHealth * 2 > band.People.MaxHealth && ground != null &&
                !IsBandThreatened(civ, band, ground, TileOccupancyManager.GetForPlanet(band.PlanetIndex) ?? TileOccupancyManager.Instance, null);
            var defender = allHunt ? null : available.FirstOrDefault(x => x.data == null || x.data.huntingFoodBonusPct <= 0f)
                ?? available.FirstOrDefault();
            var surplus = available.Where(x => x != defender)
                .OrderByDescending(x => x.data != null && x.data.huntingFoodBonusPct > 0f).Take(capacity).ToList();
            if (surplus.Count > 0 && !band.FormArmy(surplus, out _))
                Debug.LogWarning($"[AIPlanner] Could not deploy surplus troops from {band.name}.", band);
        }
        foreach (var herd in (civ.herds ?? new List<Herd>()).ToArray())
        {
            if (herd == null || herd.currentTileIndex < 0 ||
                !CanDeployAtCamp(herd.gameObject, herd.planetIndex, herd.currentTileIndex)) continue;
            var surplus = herd.MilitaryGarrison.Where(x => x != null && x.currentHealth > 0).Skip(1).Take(capacity).ToList();
            if (surplus.Count > 0 && !herd.FormArmy(surplus, out _))
                Debug.LogWarning($"[AIPlanner] Could not deploy surplus troops from {herd.name}.", herd);
        }
    }

    /// <summary>Hands stockpiled gear to troops whose slot is empty or holds something weaker.</summary>
    internal static void EquipTroops(Civilization civ)
    {
        if (civ?.combatUnits == null || civ.equipmentInventory == null || civ.equipmentInventory.Count == 0) return;
        foreach (var unit in civ.combatUnits.ToArray())
        {
            if (unit?.data?.allowedEquipment == null || unit.currentHealth <= 0) continue;
            var available = civ.equipmentInventory.Where(x => x.Key != null && x.Value > 0 && unit.data.allowedEquipment.Contains(x.Key))
                .Select(x => x.Key).OrderByDescending(ScoreEquipment).ToList();
            foreach (var item in available)
            {
                var current = unit.GetEquippedItemFor(item);
                if (current != null && ScoreEquipment(item) <= ScoreEquipment(current)) continue;
                civ.TryEquipUnit(unit, item, out _);
            }
        }
    }

    internal static float ScoreEquipment(EquipmentData item) => item == null ? 0f :
        item.attackBonus + item.meleeAttackBonus + item.rangedAttackBonus + item.defenseBonus * 1.2f + item.weatherDamageReduction * 8f;

    /// <summary>Hunters set a trap where animals are close and no other trap already covers the ground.</summary>
    internal static void PlaceTraps(Civilization civ)
    {
        if (civ?.combatUnits == null || ImprovementManager.Instance == null || AnimalManager.Instance == null) return;
        var nearby = new List<CombatUnit>();
        foreach (var unit in civ.combatUnits.ToArray())
        {
            if (unit?.data?.buildableTraps == null || unit.data.buildableTraps.Length == 0) continue;
            var trap = ImprovementManager.GetUnlockedTrap(unit);
            if (trap == null || !ImprovementManager.Instance.CanPlaceTrap(unit, trap, out _) ||
                ImprovementManager.Instance.GetNearestTrapForAnimals(unit.planetIndex, unit.currentTileIndex, 3).HasValue) continue;
            if (AnimalManager.Instance.QueryActiveAnimalsNear(unit.planetIndex, unit.currentTileIndex, 5, nearby) > 0)
                ImprovementManager.Instance.TryPlaceTrap(unit, trap, out _);
        }
    }

    /// <summary>What a technology is worth to a people who still live in Bands. Zero once every Band has settled.</summary>
    internal static float ScoreBandTech(Civilization civ, TechData tech)
    {
        var data = civ?.bands?.FirstOrDefault(x => x?.Data != null)?.Data;
        if (data == null || tech == null) return 0f;
        bool harshWinter = CrisisManager.Instance != null && CrisisManager.Instance.IsWinterCrisisLooming;
        float score = tech == data.fireTechnology ? 30f : 0f;
        foreach (var structure in data.allowedStructures)
            if (structure != null && structure.requiredTech == tech)
                score += structure.isShelterStructure ? (harshWinter ? 20f : 12f)
                    : 4f + (structure.yields.food + structure.forageBonus + structure.populationGrowthBonus) * 2f;
        if (tech == data.fishingTechnology) score += 6f;
        if (tech == data.woodCuttingTechnology) score += 5f;
        score += tech.bandForagingBonus * 10f + tech.flatFoodBonus * (civ.GetNetFoodPerTurn() < 0 ? 7f : 3f);
        score += tech.bandPopulationCapacityBonus * .4f + tech.trappingFoodBonus + tech.huntingYieldModifier * 20f;
        return score;
    }

    private static bool CanDeployAtCamp(GameObject camp, int planetIndex, int tileIndex)
    {
        var occupancy = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;
        return occupancy == null || !occupancy.GetAllOccupantObjects(tileIndex, TileLayer.Surface)
            .Any(x => x != null && x != camp);
    }

    /// <summary>Cheap, turn-based Herd survival decisions. Tactical combat remains in the campaign engagement flow.</summary>
    internal static void ExecuteHerdDecisions(Civilization civ)
    {
        if (civ?.herds == null) return;
        foreach (var herd in civ.herds.ToArray())
        {
            if (herd == null || herd.currentTileIndex < 0) continue;
            var ts = TileSystem.GetForPlanet(herd.planetIndex) ?? TileSystem.Instance;
            if (ts == null) continue;
            var occupancy = TileOccupancyManager.GetForPlanet(herd.planetIndex) ?? TileOccupancyManager.Instance;
            bool danger = false;
            foreach (int tile in ts.GetNeighbors(herd.currentTileIndex))
            {
                var enemy = occupancy?.GetOccupantObject(tile, TileLayer.Surface)?.GetComponent<CombatUnit>();
                if (DangerMap.IsThreateningUnit(enemy, civ)) { danger = true; break; }
            }
            int need = herd.FoodRequiredPerTurn;
            int localForage = HerdManager.Instance != null ? HerdManager.Instance.ComputeHerdForageShare(herd.planetIndex, herd.currentTileIndex, herd) : 0;
            bool foodDanger = herd.foodReserve + localForage < need * 2;

            // Survival has priority. Settled camps pack first; packed camps inspect only adjacent tiles.
            if ((foodDanger || danger) && !herd.isPacked) { herd.Pack(); continue; }
            if (herd.isPacked && foodDanger && herd.movementPoints > 0)
            {
                int bestTile = herd.currentTileIndex, bestForage = localForage;
                foreach (int tile in ts.GetNeighbors(herd.currentTileIndex))
                {
                    if (!HexEdgeTraversal.CanCross(ts, herd.currentTileIndex, tile) || occupancy?.GetOccupantObject(tile, TileLayer.Surface) != null) continue;
                    int forage = HerdManager.Instance != null ? HerdManager.Instance.ComputeHerdForageShare(herd.planetIndex, tile, herd) : Mathf.Max(0, ts.GetTileData(tile)?.food ?? 0);
                    if (forage > bestForage + 1) { bestForage = forage; bestTile = tile; }
                }
                if (bestTile != herd.currentTileIndex) { herd.MoveToTile(bestTile); continue; }
            }
            if (herd.isPacked && !foodDanger && !danger && localForage >= need) { herd.Settle(); continue; }

            if (!herd.isPacked && herd.productionQueue.Count == 0)
            {
                // Prefer explicit Herd survival effects, then output; never infer purpose from an asset's name.
                var choices = (civ.unlockedBuildings ?? new List<BuildingData>()).Where(b => b != null && b.buildableByHerd && b.AreRequirementsMet(civ))
                    .OrderByDescending(b => (b.herdStorageBonus > 0 || b.foodPerTurn > 0 ? 10000 : 0) + b.foodPerTurn * 100 + b.productionPerTurn).ToList();
                foreach (var building in choices) if (herd.QueueProduction(building)) break;
            }
        }
    }

    internal void ExecuteBandDecisions(Civilization civ)
    {
        if (civ?.bands == null) return;
        foreach (var band in civ.bands.ToArray())
        {
            if (band == null || band.Data == null) continue;

            var ts = TileSystem.GetForPlanet(band.PlanetIndex) ?? TileSystem.Instance;
            if (ts == null || band.CurrentTileIndex < 0) continue;
            var occupancy = TileOccupancyManager.GetForPlanet(band.PlanetIndex) ?? TileOccupancyManager.Instance;
            var dangerMap = currentContext?.GetDangerMap(band.PlanetIndex);
            bool foodDanger = IsBandFoodDanger(civ);
            bool nearbyThreat = IsBandThreatened(civ, band, ts, occupancy, dangerMap);

            if (!nearbyThreat && !foodDanger) FetchWood(civ, band);
            // The day begins with food: a forage costs one move and feeds the people for most of the turn.
            if ((!nearbyThreat || foodDanger) && band.CanForage(out _)) band.Forage();
            foodDanger = IsBandFoodDanger(civ);
            if (foodDanger && band.CanFish(out _)) band.Fish();
            foodDanger = IsBandFoodDanger(civ);

            bool preparing = IsWinterNear(band.PlanetIndex);
            // Leaving fire and shelter in deep winter costs more than a predator at a guarded camp.
            if (nearbyThreat && preparing && band.IsProtectedEncampment && band.Garrison.Count > 0) nearbyThreat = false;
            bool mustHoldCamp = !nearbyThreat && band.State == BandState.Encamped && (band.IsProtectedEncampment || band.QueuedStructure != null) &&
                (preparing || (CrisisManager.Instance != null &&
                    CrisisManager.Instance.IsPursuing(civ, MissionData.ObjectiveType.MaintainProtectedEncampment)));

            // A tile that is picked clean feeds nobody. Go on to the next good ground, unless a camp for the winter or a
            // building that is almost done is worth staying for.
            if (!nearbyThreat && !band.HasForagedThisTurn && band.ForagesLeft <= 0 && ShouldSeekForage(civ, band, foodDanger, ref mustHoldCamp))
            {
                int camp = band.State == BandState.Encamped ? band.Data.packMovementCost : 0;
                int ground = band.CurrentMovePoints > camp ? ChooseForagingGround(band, ts, occupancy, dangerMap, band.CurrentMovePoints - camp) : -1;
                if (ground >= 0 && (band.State == BandState.Packed || band.Pack()))
                {
                    MoveBandTowards(band, ground);
                    if (band.CanForage(out _)) band.Forage();
                    if (band.CanFish(out _)) band.Fish();
                    foodDanger = IsBandFoodDanger(civ);
                    nearbyThreat = IsBandThreatened(civ, band, ts, occupancy, dangerMap);
                    mustHoldCamp = false;
                }
            }

            int destination = -1;
            if (!nearbyThreat && !preparing && civ.CanFoundMoreCities() && band.Data.canFoundSettlement)
                destination = ChooseMateriallyBetterCitySite(band, ts, occupancy, dangerMap);
            if (band.State == BandState.Encamped && !nearbyThreat && !mustHoldCamp && (destination < 0 || foodDanger) &&
                TryFoundBandSettlement(band))
                continue;

            if (band.State == BandState.Encamped && destination < 0 && !nearbyThreat && !foodDanger &&
                !preparing && !mustHoldCamp && band.QueuedStructure == null && band.QueuedUnit == null &&
                band.QueuedEquipment == null && !band.HasGatheredThisTurn &&
                band.CurrentMovePoints >= band.Data.packMovementCost + band.GatherMovementCost)
            {
                int materialDestination = ChooseBandGatheringDestination(band, ts, occupancy, dangerMap);
                if (materialDestination >= 0 && band.Pack() && materialDestination != band.CurrentTileIndex)
                    destination = materialDestination;
            }

            if (band.State == BandState.Encamped && (nearbyThreat || destination >= 0))
                band.Pack();

            if (band.State == BandState.Packed)
            {
                if (!nearbyThreat && (!foodDanger || band.HasForagedThisTurn) && NeedsBandMaterials(band, band.CurrentTileIndex) &&
                    band.CanGatherResources(out _))
                    band.GatherResources();
                if (destination < 0 && !nearbyThreat && !foodDanger && !preparing &&
                    !band.HasGatheredThisTurn && band.QueuedStructure == null &&
                    band.QueuedUnit == null && band.QueuedEquipment == null)
                {
                    int materialDestination = ChooseBandGatheringDestination(band, ts, occupancy, dangerMap);
                    if (materialDestination == band.CurrentTileIndex &&
                        band.CurrentMovePoints < band.GatherMovementCost) continue;
                    if (materialDestination >= 0 && materialDestination != band.CurrentTileIndex)
                        destination = materialDestination;
                }
                // While there is something to gather here, there is no reason to wander off.
                if ((destination < 0 && band.ForagesLeft <= 0) || nearbyThreat)
                {
                    destination = ChooseBandDestination(band, ts, occupancy, dangerMap, nearbyThreat);
                    if (!nearbyThreat && destination >= 0 &&
                        band.CurrentMovePoints >= band.Data.encampMovementCost &&
                        band.CurrentMovePoints - Band.GetMovementCost(ts.GetTileData(destination)) < band.Data.encampMovementCost)
                        destination = -1;
                }
                if (destination >= 0)
                {
                    MoveBandTowards(band, destination);
                    // Continue a real journey next turn rather than paying to pack again.
                    if (band.CurrentTileIndex != destination && band.CurrentMovePoints == 0) continue;
                }
                nearbyThreat = IsBandThreatened(civ, band, ts, occupancy, dangerMap);
                while (nearbyThreat && band.CurrentMovePoints > 0)
                {
                    int escape = ChooseBandDestination(band, ts, occupancy, dangerMap, true);
                    if (escape < 0 || !band.TryMove(escape)) break;
                    nearbyThreat = IsBandThreatened(civ, band, ts, occupancy, dangerMap);
                }
                if (!nearbyThreat && (!foodDanger || band.HasForagedThisTurn) && NeedsBandMaterials(band, band.CurrentTileIndex) &&
                    band.CanGatherResources(out _))
                    band.GatherResources();
                // Tile food is not Band income: a safe camp can build its way out of a deficit.
                if (nearbyThreat || !band.Encamp()) continue;
                if (!preparing && TryFoundBandSettlement(band)) continue;
            }

            foodDanger = IsBandFoodDanger(civ);
            if (band.QueuedStructure == null && band.QueuedUnit == null && band.QueuedEquipment == null)
            {
                // Account for the once-per-turn forage income before adding recurring unit upkeep.
                int sustainableFood = civ.GetNetFoodPerTurn() +
                    civ.bands.Where(x => x?.Data != null).Sum(x => x.Data.baseForageFood) -
                    civ.bands.Where(x => x != null && x.QueuedUnit != null).Sum(x => x.QueuedUnit.foodConsumptionPerTurn);
                var recruit = band.Data.allowedMilitaryRecruitment
                    .Where(x => x != null && x.foodConsumptionPerTurn <= sustainableFood && band.CanQueueMilitaryUnit(x, out _))
                    .OrderByDescending(x => x.huntingFoodBonusPct > 0f && CountHunters(civ) < 2)
                    .ThenBy(x => Mathf.Max(1, x.bandProductionCost))
                    .ThenBy(x => x.goldCost)
                    .FirstOrDefault();
                // Fighters who are out hunting still count, or every hunt would bring one more mouth to feed.
                int fighters = civ.combatUnits?.Count(x => x != null && x.currentHealth > 0) ?? 0;
                bool wantsFood = civ.GetNetFoodPerTurn() < 0 && band.Data.allowedStructures.Any(x => x != null && x.yields.food + x.forageBonus > 0 && band.CanQueueStructure(x, out _));
                if (band.Garrison.Count == 0 && fighters < civ.bands.Count && recruit != null && !wantsFood)
                {
                    band.QueueMilitaryUnit(recruit);
                }
                else
                {
                    // A roof has to stand before the snow comes, and it takes some turns to build.
                    bool needsRoof = !band.HasShelterStructure && (preparing ||
                        (ClimateManager.Instance != null && ClimateManager.Instance.GetTurnsUntilWinter(band.PlanetIndex) <= 4));
                    var structure = band.Data.allowedStructures
                        .Where(x => x != null && band.CanQueueStructure(x, out _) && ScoreBandStructure(x, foodDanger, band, preparing) > -10f)
                        .OrderByDescending(x => ScoreBandStructure(x, foodDanger || civ.GetNetFoodPerTurn() < 0, band, preparing) +
                            (needsRoof && x.isShelterStructure ? 60f : 0f))
                        .FirstOrDefault();
                    if (structure != null) band.QueueStructure(structure);
                    else if (!foodDanger && recruit != null && (band.Garrison.Count < Mathf.Min(2, band.GarrisonCapacity) ||
                        (recruit.huntingFoodBonusPct > 0f && CountHunters(civ) < 2)))
                        band.QueueMilitaryUnit(recruit);
                    else if (ChooseEquipment(civ, band, preparing) is EquipmentData equipment) band.QueueEquipment(equipment);
                }
            }
            // Splintering needs movement too, so it goes before the optional work below.
            TryExpandBand(civ, band);
            // The camp is staying put, so spend what is left of the day on food and materials.
            if (band.State == BandState.Encamped)
            {
                if (band.CanForage(out _)) band.Forage();
                if (band.CanFish(out _)) band.Fish();
            }
        }
    }

    /// <summary>Whether to break camp for food. Winter quarters are only left when the people would starve in them.</summary>
    private static bool ShouldSeekForage(Civilization civ, Band band, bool foodDanger, ref bool mustHoldCamp)
    {
        int deficit = Mathf.Max(1, -civ.GetNetFoodPerTurn());
        if (civ.GetNetFoodPerTurn() >= 0) return false;
        if (mustHoldCamp)
        {
            bool sworn = CrisisManager.Instance != null && CrisisManager.Instance.IsPursuing(civ, MissionData.ObjectiveType.MaintainProtectedEncampment);
            return !sworn && civ.food < deficit;
        }
        if (band.State == BandState.Encamped && band.QueuedStructure != null)
        {
            int left = Mathf.Max(0, band.QueuedStructure.productionCost - band.ProductionProgress);
            int turns = Mathf.CeilToInt(left / (float)Mathf.Max(1, band.GetCurrentYields().production));
            bool feeds = band.QueuedStructure.yields.food + band.QueuedStructure.forageBonus > 0;
            if (turns <= (feeds ? 5 : 2) && civ.food >= deficit * (turns + (feeds ? 1 : 2))) return false; // it is soon finished and there is enough to eat
        }
        return foodDanger || civ.food < deficit * 6;
    }

    /// <summary>The best ground to forage within a turn or two, counting the way there. -1 when staying is no worse.</summary>
    private static int ChooseForagingGround(Band band, TileSystem ts, TileOccupancyManager occupancy, DangerMap dangerMap, int moves)
    {
        const int Reach = 5;
        int forage = band.ForageMovementCost, best = -1;
        float bestScore = 0.5f;
        var costs = new Dictionary<int, int> { [band.CurrentTileIndex] = 0 };
        var open = new List<int> { band.CurrentTileIndex };
        while (open.Count > 0)
        {
            int nearest = 0;
            for (int i = 1; i < open.Count; i++) if (costs[open[i]] < costs[open[nearest]]) nearest = i;
            int tile = open[nearest];
            open.RemoveAt(nearest);
            int way = costs[tile];
            if (tile != band.CurrentTileIndex)
            {
                int food = band.EstimateForage(tile, out int uses);
                if (food > 0)
                {
                    int turnsLater = way + forage <= moves ? 0 : 1 + (way + forage - moves) / Mathf.Max(1, band.StartingMovePoints);
                    int fresh = 0;
                    foreach (int next in ts.GetNeighbors(tile))
                        if (next != band.CurrentTileIndex && band.EstimateForage(next, out int more) > 0 && more > 1) fresh++;
                    float score = food * (uses > 1 ? 1.6f : 1f) - turnsLater * 7f - way * 0.4f + fresh * 0.35f - (dangerMap?.GetDanger(tile) ?? 0f) * 3f;
                    if (score > bestScore) { bestScore = score; best = tile; }
                }
            }
            foreach (int next in ts.GetNeighbors(tile))
            {
                if (!HexEdgeTraversal.CanCross(ts, tile, next) || !IsAvailableBandTile(next, ts, occupancy)) continue;
                int step = Band.GetMovementCost(ts.GetTileData(next));
                if (step >= 99 || way + step > Reach || (costs.TryGetValue(next, out int known) && known <= way + step)) continue;
                if (!costs.ContainsKey(next)) open.Add(next);
                costs[next] = way + step;
            }
        }
        return best;
    }

    private const int BandMaterialReserve = 3;

    private static bool NeedsBandMaterials(Band band, int tile) =>
        band.GetGatheringOptions(tile).Any(x => x.amount > 0 && band.Owner.GetResourceCount(x.resource) < MaterialReserve(band, x.resource));

    /// <summary>Wood is what keeps a camp alive in winter. Reeds only replace other things and are not worth a walk.</summary>
    private static int MaterialReserve(Band band, ResourceData resource) =>
        resource == band.Data.reeds ? 0 : resource == band.Data.gatheringWood && IsWinterNear(band.PlanetIndex) ? 2 * BandMaterialReserve : BandMaterialReserve;

    /// <summary>A camp that runs out of firewood packs up, gathers what lies around and makes camp again on the same day.</summary>
    private static void FetchWood(Civilization civ, Band band)
    {
        if (band.State != BandState.Encamped || band.Fire == CampfireState.None || band.FireTurnsLeft > 2 || band.HasGatheredThisTurn || band.HasEncampedThisTurn ||
            band.CurrentMovePoints < band.Data.packMovementCost + band.GatherMovementCost + band.Data.encampMovementCost) return;
        bool sworn = CrisisManager.Instance != null && CrisisManager.Instance.IsPursuing(civ, MissionData.ObjectiveType.MaintainProtectedEncampment);
        if (sworn && band.FireTurnsLeft > 0) return;
        if (!band.GetGatheringOptions().Any(x => x.resource == band.Data.gatheringWood && x.amount > 0) || !band.Pack()) return;
        band.GatherResources();
        band.Encamp();
    }

    private static int ChooseBandGatheringDestination(Band band, TileSystem ts,
        TileOccupancyManager occupancy, DangerMap dangerMap)
    {
        if (GameManager.Instance == null || band.Owner == null || band.Data?.gatheringWood == null) return -1;
        if (band.Owner.GetResourceCount(band.Data.gatheringWood) < MaterialReserve(band, band.Data.gatheringWood) &&
            NeedsBandMaterials(band, band.CurrentTileIndex)) return band.CurrentTileIndex;
        if (band.Data.gatherableResources == null) return -1;
        bool needsMaterial = false;
        foreach (var entry in band.Data.gatherableResources)
        {
            if (entry?.resource == null || band.Owner.GetResourceCount(entry.resource) >= BandMaterialReserve ||
                (entry.requiredTech != null && !band.Owner.researchedTechs.Contains(entry.requiredTech))) continue;
            needsMaterial = true;
            break;
        }
        if (!needsMaterial) return -1;
        if (NeedsBandMaterials(band, band.CurrentTileIndex)) return band.CurrentTileIndex;
        if (UnitMovementController.Instance == null) return -1;
        const int searchRadius = 6;
        var visited = new HashSet<int> { band.CurrentTileIndex };
        var pending = new Queue<(int tile, int distance)>();
        pending.Enqueue((band.CurrentTileIndex, 0));
        while (pending.Count > 0)
        {
            var current = pending.Dequeue();
            if (current.distance >= searchRadius) continue;
            foreach (int tile in ts.GetNeighbors(current.tile))
            {
                if (!HexEdgeTraversal.CanCross(ts, current.tile, tile) || !visited.Add(tile) || !IsAvailableBandTile(tile, ts, occupancy) ||
                    Band.GetMovementCost(ts.GetTileData(tile)) >= 99 ||
                    (dangerMap?.GetDanger(tile) ?? 0f) > 0f) continue;
                if (NeedsBandMaterials(band, tile))
                {
                    var path = UnitMovementController.Instance.FindPathForBand(band, tile);
                    if (path != null && path.Count > 0 &&
                        path.All(step => (dangerMap?.GetDanger(step) ?? 0f) <= 0f))
                        return tile;
                }
                pending.Enqueue((tile, current.distance + 1));
            }
        }
        return -1;
    }

    private static bool IsBandFoodDanger(Civilization civ)
    {
        int deficit = Mathf.Max(0, -civ.GetNetFoodPerTurn());
        // A long winter raises upkeep and cuts yields, so build a deeper reserve once it is foretold.
        int turns = CrisisManager.Instance != null && CrisisManager.Instance.IsWinterCrisisLooming ? 5 : 2;
        return civ.food <= 0 || civ.food < deficit * turns;
    }

    private static bool IsWinterNear(int planetIndex)
    {
        if (CrisisManager.Instance != null && CrisisManager.Instance.IsWinterCrisisLooming) return true;
        return ClimateManager.Instance != null && (ClimateManager.Instance.GetSeasonForPlanet(planetIndex) == Season.Winter ||
            ClimateManager.Instance.GetTurnsUntilWinter(planetIndex) <= 2);
    }

    private static int CountHunters(Civilization civ) =>
        civ.combatUnits?.Count(x => x != null && x.data != null && x.data.huntingFoodBonusPct > 0f) ?? 0;

    /// <summary>The best item some soldier on this planet has an empty slot for and nobody has made yet.</summary>
    private static EquipmentData ChooseEquipment(Civilization civ, Band band, bool preparing)
    {
        if (civ.combatUnits == null) return null;
        var troops = civ.combatUnits.Where(x => x?.data?.allowedEquipment != null && x.planetIndex == band.PlanetIndex && x.currentHealth > 0).ToList();
        if (troops.Count == 0) return null;
        EquipmentData best = null;
        float bestScore = 0f;
        foreach (var item in ResourceCache.GetAllEquipment())
        {
            if (item == null || item.equipmentAge != TechAge.PaleolithicAge || civ.HasEquipment(item) || !band.CanQueueEquipment(item, out _) ||
                !troops.Any(x => x.data.allowedEquipment.Contains(item) && x.GetEquippedItemFor(item) == null)) continue;
            float score = ScoreEquipment(item) + (preparing ? item.weatherDamageReduction * 40f : 0f) - item.productionCost * .1f;
            if (score > bestScore) { bestScore = score; best = item; }
        }
        return best;
    }

    private static bool TryFoundBandSettlement(Band band)
    {
        if (!band.CanFoundSettlement(out _)) return false;
        var occupancy = TileOccupancyManager.GetForPlanet(band.PlanetIndex) ?? TileOccupancyManager.Instance;
        var alongside = occupancy?.GetAllOccupantObjects(band.CurrentTileIndex, TileLayer.Surface)
            .Select(x => x != null ? x.GetComponent<CombatUnit>() : null).FirstOrDefault(x => x != null);
        int members = alongside != null ? CampaignArmyService.GetMembers(alongside).Count : 0;
        if (band.Garrison.Count + members > band.Owner.GetMaxArmySize() ||
            (alongside != null && band.Garrison.Count + members > band.GarrisonCapacity)) return false;
        // Settlement conversion releases one army; combine the deployed troops first so the
        // camp's retained defender is not destroyed behind an occupied army slot.
        if (alongside != null && !band.TryGarrisonArmy(alongside, out string garrisonReason))
        {
            Debug.LogWarning($"[AIPlanner] Could not prepare settlement garrison: {garrisonReason}", band);
            return false;
        }
        if (band.FoundSettlement(out string reason) == null)
        {
            Debug.LogWarning($"[AIPlanner] Could not found a settlement: {reason}", band);
            return false;
        }
        return true;
    }

    private static int ChooseBandDestination(Band band, TileSystem ts, TileOccupancyManager occupancy,
        DangerMap dangerMap, bool threatened)
    {
        int best = -1;
        float bestScore = ScoreBandTile(band, ts, band.CurrentTileIndex, dangerMap);
        float bestDanger = dangerMap?.GetDanger(band.CurrentTileIndex) ?? 0f;
        foreach (int tile in ts.GetNeighbors(band.CurrentTileIndex))
        {
            if (!HexEdgeTraversal.CanCross(ts, band.CurrentTileIndex, tile) || !IsAvailableBandTile(tile, ts, occupancy)) continue;
            float danger = dangerMap?.GetDanger(tile) ?? 0f;
            if (threatened && danger > bestDanger) continue;
            float score = ScoreBandTile(band, ts, tile, dangerMap);
            if ((threatened && danger < bestDanger) || score > bestScore + (threatened ? 0f : 2f))
            { bestScore = score; bestDanger = danger; best = tile; }
        }
        return best;
    }

    private int ChooseMateriallyBetterCitySite(Band band, TileSystem ts, TileOccupancyManager occupancy, DangerMap dangerMap)
    {
        if (currentContext == null || !currentContext.CitySites.TryGetValue(band.PlanetIndex, out var sites)) return -1;
        float current = ScoreBandTile(band, ts, band.CurrentTileIndex, dangerMap);
        foreach (var site in sites)
        {
            if (site.TileIndex == band.CurrentTileIndex ||
                ScoreBandTile(band, ts, site.TileIndex, dangerMap) < current + 8f ||
                (dangerMap?.GetDanger(site.TileIndex) ?? 0f) > 0f) continue;
            if (!IsAvailableBandTile(site.TileIndex, ts, occupancy)) continue;
            var path = UnitMovementController.Instance?.FindPathForBand(band, site.TileIndex);
            if (path != null && path.Count > 0 && path.Count <= 6) return site.TileIndex;
        }
        return -1;
    }

    private static void MoveBandTowards(Band band, int destination)
    {
        var movement = UnitMovementController.Instance;
        var path = movement?.FindPathForBand(band, destination);
        if (path == null) return;
        foreach (int tile in path)
            if (band.CurrentMovePoints <= 0 || !band.TryMove(tile)) break;
    }

    private static bool IsAvailableBandTile(int tile, TileSystem ts, TileOccupancyManager occupancy)
    {
        var data = ts.GetTileData(tile);
        return data != null && data.isLand && data.isPassable &&
               (occupancy == null || occupancy.GetOccupantObject(tile, TileLayer.Surface) == null);
    }

    internal bool TryExpandBand(Civilization civ, Band band)
    {
        if (band == null || !band.CanSplinterNewBand(out _) || IsBandFoodDanger(civ)) return false;
        var ts = TileSystem.GetForPlanet(band.PlanetIndex) ?? TileSystem.Instance;
        if (ts == null) return false;
        var occupancy = TileOccupancyManager.GetForPlanet(band.PlanetIndex) ?? TileOccupancyManager.Instance;
        var dangerMap = currentContext?.GetDangerMap(band.PlanetIndex);
        if (IsBandThreatened(civ, band, ts, occupancy, dangerMap)) return false;
        foreach (int tile in ts.GetNeighbors(band.CurrentTileIndex)
            .OrderByDescending(x => ScoreBandTile(band, ts, x, dangerMap)))
        {
            if (!band.CanSplinterNewBand(tile, out _) || (dangerMap?.GetDanger(tile) ?? 0f) > 0f) continue;
            if (band.SplinterNewBand(tile, out string reason) != null) return true;
            Debug.LogWarning($"[AIPlanner] Could not splinter a Band: {reason}", band);
            return false;
        }
        return false;
    }

    private static float ScoreBandTile(Band band, TileSystem ts, int tile, DangerMap dangerMap)
    {
        var data = ts.GetTileData(tile);
        if (data == null || !data.isLand || !data.isPassable) return float.MinValue;
        var yields = data.GetTotalYield();
        float score = yields.Food * 4f + yields.Production * 2f + band.WoodOn(data) * 1.5f;
        foreach (int neighbor in ts.GetNeighbors(tile))
        {
            var nearby = ts.GetTileData(neighbor);
            if (nearby == null || !HexEdgeTraversal.CanCross(ts, tile, neighbor)) continue;
            var nearbyYield = nearby.GetTotalYield();
            score += nearbyYield.Food + nearbyYield.Production * .5f;
        }
        if (data.hasMosquitoes && band.Owner?.civData != null && !band.Owner.IsImmuneToMosquitoDamage()) score -= 20f;
        if (dangerMap != null) score -= dangerMap.GetDanger(tile) * 4f;
        return score;
    }

    private static bool IsBandThreatened(Civilization civ, Band band, TileSystem ts,
        TileOccupancyManager occupancy, DangerMap dangerMap)
    {
        if (dangerMap != null && dangerMap.GetDanger(band.CurrentTileIndex) > 0f) return true;
        if (occupancy == null) return false;
        foreach (int tile in ts.GetNeighbors(band.CurrentTileIndex))
        {
            var unit = occupancy.GetOccupantObject(tile, TileLayer.Surface)?.GetComponent<CombatUnit>();
            if (DangerMap.IsThreateningUnit(unit, civ)) return true;
        }
        return false;
    }

    private static float ScoreBandStructure(BandStructureData structure, bool foodDanger, Band band, bool preparing = false)
    {
        float score = structure.yields.production * 5f + structure.yields.food * 4f + structure.yields.science * 3f + structure.yields.culture * 2f + structure.yields.faith + structure.populationGrowthBonus * 4f +
                      structure.forageBonus * 3f +
                      structure.garrisonCapacityBonus;
        score += structure.populationCapacityBonus * .3f + structure.equipmentProductionBonus + structure.resourceGatheringBonus * 2f +
                 structure.trappingYieldBonus + structure.huntingYieldBonus;
        if (preparing) score += structure.winterAttritionResistance * 9f + structure.winterFoodConsumptionReduction * 60f + structure.fuelCapacity;
        // The last wood before winter belongs to the fire, unless it goes into a roof.
        var wood = band.Data.gatheringWood;
        if (preparing && !structure.isShelterStructure && wood != null && (structure.resourceCosts?.Any(x => x != null && x.resource == wood) ?? false) &&
            band.Owner.GetResourceCount(wood) < 4) score -= 60f;
        if (structure.requiresAdjacentWater && !band.HasAdjacentWater(false)) return score - 100f;
        if (foodDanger) score += structure.yields.food * 10f + structure.forageBonus * 8f;
        if (band.Garrison.Count >= band.GarrisonCapacity) score += structure.garrisonCapacityBonus * 5f;
        score -= Mathf.Max(0, structure.productionCost - band.ProductionProgress) * .05f;
        return score;
    }

    // ─────────────────────── Phase 1: Planning ───────────────────────

    /// <summary>
    /// Per-frame time allowance (milliseconds) for budgeted planning and command execution.
    /// Zero or less disables slicing.
    /// </summary>
    public float FrameBudgetMs { get; set; } = 6f;

    /// <summary>Number of times budgeted AI work paused to the next frame. Read by the benchmark report.</summary>
    public static long BudgetYields;

    private readonly Stopwatch frameClock = new Stopwatch();
    private readonly Stopwatch workClock = new Stopwatch();
    private readonly List<CombatUnit> combatPlanBuffer = new List<CombatUnit>(64);
    private readonly List<WorkerUnit> workerPlanBuffer = new List<WorkerUnit>(32);
    private readonly List<ArmyGroup> groupPlanBuffer = new List<ArmyGroup>(8);
    private static readonly DangerMap EmptyDangerMap = new DangerMap();

    private bool FrameBudgetSpent(bool budgeted)
    {
        return budgeted && FrameBudgetMs > 0f && frameClock.Elapsed.TotalMilliseconds >= FrameBudgetMs;
    }

    private static bool MatchConcluded => GameManager.Instance != null && GameManager.Instance.IsMatchConcluded;

    /// <summary>Plans the whole turn in one call.</summary>
    public void PlanTurn(Civilization civ)
    {
        var routine = PlanTurnRoutine(civ, false);
        while (routine.MoveNext()) { }
    }

    /// <summary>
    /// Plans the turn across frames, pausing whenever <see cref="FrameBudgetMs"/> is used up.
    /// Produces the same commands in the same order as <see cref="PlanTurn"/>: units are planned
    /// in roster order and nothing is executed until planning has finished.
    /// </summary>
    public System.Collections.IEnumerator PlanTurnBudgeted(Civilization civ) => PlanTurnRoutine(civ, true);

    private System.Collections.IEnumerator PlanTurnRoutine(Civilization civ, bool budgeted)
    {
        if (civ == null) yield break;

        workClock.Restart();
        frameClock.Restart();
        plannedCommands.Clear();
        assignedUnits.Clear();

        // ── Apply procedural persona (modulates AIScorer weights for this civ) ──
        AIScorer.ApplyPersona(civ.leader);
        bool personaApplied = true;
        try
        {
            // ── Phase 1: Danger Maps ──
            // Persistent per (civ, planet); reused and incrementally updated rather than
            // rebuilt from scratch every turn. See EnsureDangerMaps / GetOrCreateDangerMap.
            double mark = workClock.Elapsed.TotalMilliseconds;
            if (budget.EnableDangerMap)
                EnsureDangerMaps(civ);
            else
                dangerMaps = EmptyDangerMaps;
            TimeDangerMap = (float)(workClock.Elapsed.TotalMilliseconds - mark);

            if (FrameBudgetSpent(budgeted))
            {
                PauseWork(ref personaApplied);
                yield return null;
                if (civ == null || MatchConcluded) { AbortPlan(); yield break; }
                ResumeWork(civ, ref personaApplied);
            }

            // ── Phase 2: Context Cache ──
            mark = workClock.Elapsed.TotalMilliseconds;
            int civId = civ.GetRuntimeId();
            if (!contextsByCiv.TryGetValue(civId, out currentContext))
            {
                currentContext = new AIContext();
                contextsByCiv[civId] = currentContext;
            }
            currentContext.Build(civ, dangerMaps, budget);
            TimeContext = (float)(workClock.Elapsed.TotalMilliseconds - mark);

            if (FrameBudgetSpent(budgeted))
            {
                PauseWork(ref personaApplied);
                yield return null;
                if (civ == null || MatchConcluded) { AbortPlan(); yield break; }
                ResumeWork(civ, ref personaApplied);
            }

            // ── Phase 3: Strategic (EmpireAI) ──
            mark = workClock.Elapsed.TotalMilliseconds;
            EmpireIntent intent = null;
            OperationalPlanner opPlanner = null;
            if (budget.EnableStrategicPlanning)
            {
                var empire = GetOrCreateEmpire(civ);
                empire.UpdateForTurn(civ, currentContext);
                intent = empire.Intent;
            }
            TimeStrategic = (float)(workClock.Elapsed.TotalMilliseconds - mark);

            if (FrameBudgetSpent(budgeted))
            {
                PauseWork(ref personaApplied);
                yield return null;
                if (civ == null || MatchConcluded) { AbortPlan(); yield break; }
                ResumeWork(civ, ref personaApplied);
            }

            // ── Phase 4: Operational (OperationalPlanner) ──
            mark = workClock.Elapsed.TotalMilliseconds;
            if (budget.EnableStrategicPlanning)
            {
                opPlanner = GetOrCreateOpPlanner(civ);
                opPlanner.UpdateAssignments(civ, intent, currentContext);
            }
            PlanUnstores(civ);
            if (budget.EnableArmyGroups)
            {
                armyGroups.Refresh();
                foreach (var kv in dangerMaps)
                    armyGroups.AutoFormGroups(civ, kv.Value, kv.Key, budget.ArmyGroupRange);

                groupPlanBuffer.Clear();
                var groups = armyGroups.Groups;
                for (int i = 0; i < groups.Count; i++) groupPlanBuffer.Add(groups[i]);
                for (int i = 0; i < groupPlanBuffer.Count; i++)
                {
                    PlanArmyGroup(groupPlanBuffer[i], civ);
                    if (!FrameBudgetSpent(budgeted)) continue;
                    PauseWork(ref personaApplied);
                    yield return null;
                    if (civ == null || MatchConcluded) { AbortPlan(); yield break; }
                    ResumeWork(civ, ref personaApplied);
                }
                groupPlanBuffer.Clear();
            }
            TimeOperational = (float)(workClock.Elapsed.TotalMilliseconds - mark);

            // ── Phase 5: Tactical (per-unit TacticalEvaluator) ──
            mark = workClock.Elapsed.TotalMilliseconds;

            combatPlanBuffer.Clear();
            if (civ.combatUnits != null) combatPlanBuffer.AddRange(civ.combatUnits);
            for (int i = 0; i < combatPlanBuffer.Count; i++)
            {
                if (!PlanCombatUnit(combatPlanBuffer[i], civ, intent, opPlanner)) continue;
                if (!FrameBudgetSpent(budgeted)) continue;
                PauseWork(ref personaApplied);
                yield return null;
                if (civ == null || MatchConcluded) { AbortPlan(); yield break; }
                ResumeWork(civ, ref personaApplied);
            }
            combatPlanBuffer.Clear();

            workerPlanBuffer.Clear();
            if (civ.workerUnits != null) workerPlanBuffer.AddRange(civ.workerUnits);
            for (int i = 0; i < workerPlanBuffer.Count; i++)
            {
                if (!PlanWorkerUnit(workerPlanBuffer[i], civ, intent, opPlanner)) continue;
                if (!FrameBudgetSpent(budgeted)) continue;
                PauseWork(ref personaApplied);
                yield return null;
                if (civ == null || MatchConcluded) { AbortPlan(); yield break; }
                ResumeWork(civ, ref personaApplied);
            }
            workerPlanBuffer.Clear();

            if (budget.ScoreNoise > 0f)
                ApplyScoreNoise();
            plannedCommands.Sort((a, b) => b.score.CompareTo(a.score));
            TimeTactical = (float)(workClock.Elapsed.TotalMilliseconds - mark);

            workClock.Stop();
            TimeTotal = (float)workClock.Elapsed.TotalMilliseconds;

            if (Debug.isDebugBuild)
            {
                string civName = civ.civData != null ? civ.civData.civName : "?";
                string goalStr = intent != null ? intent.Goal.ToString() : "none";
                Debug.Log($"[AIPlanner] {civName}: {plannedCommands.Count} cmds, goal={goalStr}, " +
                          $"timing: danger={TimeDangerMap:F0}ms ctx={TimeContext:F0}ms " +
                          $"strat={TimeStrategic:F0}ms ops={TimeOperational:F0}ms " +
                          $"tact={TimeTactical:F0}ms total={TimeTotal:F0}ms");
            }
        }
        finally
        {
            // ── Restore default scoring weights ──
            if (personaApplied) AIScorer.ResetPersona();
            workClock.Stop();
        }
    }

    // The persona only alters scoring weights while this planner is actually working, so
    // anything else that scores during a paused frame sees the default weights.
    private void PauseWork(ref bool personaApplied)
    {
        workClock.Stop();
        if (personaApplied) { AIScorer.ResetPersona(); personaApplied = false; }
        BudgetYields++;
    }

    private void ResumeWork(Civilization civ, ref bool personaApplied)
    {
        AIScorer.ApplyPersona(civ.leader);
        personaApplied = true;
        frameClock.Restart();
        workClock.Start();
    }

    private void AbortPlan()
    {
        plannedCommands.Clear();
        assignedUnits.Clear();
        combatPlanBuffer.Clear();
        workerPlanBuffer.Clear();
        groupPlanBuffer.Clear();
    }

    // ─────────────────────── Phase 2: Execution ───────────────────────

    public void ExecuteCommands()
    {
        var routine = ExecuteCommandsRoutine(false);
        while (routine.MoveNext()) { }
    }

    /// <summary>
    /// Executes the planned commands in score order, pausing between commands whenever
    /// <see cref="FrameBudgetMs"/> is used up. Each command still runs to completion once started.
    /// </summary>
    public System.Collections.IEnumerator ExecuteCommandsBudgeted() => ExecuteCommandsRoutine(true);

    private System.Collections.IEnumerator ExecuteCommandsRoutine(bool budgeted)
    {
        int executed = 0;
        int skipped = 0;
        int planned = plannedCommands.Count;
        frameClock.Restart();
        for (int i = 0; i < plannedCommands.Count; i++)
        {
            var cmd = plannedCommands[i];
            if (cmd == null) continue;
            try
            {
                bool canExecute = cmd.CanExecute();
                if (canExecute)
                {
                    // A battle started by this command may simulate across frames; the wait
                    // below keeps its outcome applied before the next command runs.
                    BattleManager.DeferAiAutoResolve = budgeted;
                    cmd.Execute();
                    executed++;
                }
                else
                {
                    skipped++;
                }
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[AIPlanner] Command failed for {cmd.unit?.name}: {ex.Message}");
            }
            finally
            {
                BattleManager.DeferAiAutoResolve = false;
            }

            if (budgeted)
            {
                bool waited = false;
                while (BattleManager.Instance != null && BattleManager.Instance.IsResolutionInProgress)
                {
                    waited = true;
                    yield return null;
                }
                if (waited) frameClock.Restart();
            }

            if (!FrameBudgetSpent(budgeted) || i == plannedCommands.Count - 1) continue;
            BudgetYields++;
            yield return null;
            if (MatchConcluded) break;
            frameClock.Restart();
        }
        if (Debug.isDebugBuild)
            Debug.Log($"[AIPlanner] ExecuteCommands summary: planned={planned} executed={executed} skipped={skipped}");
        plannedCommands.Clear();
        assignedUnits.Clear();
    }

    /// <summary>
    /// After everyone has moved: who now stands next to prey or a weaker enemy strikes in the same turn, as a player would.
    /// Returns the number of attacks to execute.
    /// </summary>
    public int PlanFollowUps(Civilization civ)
    {
        plannedCommands.Clear();
        assignedUnits.Clear();
        if (civ?.combatUnits == null || currentContext == null) return 0;
        bool hungry = civ.cities == null || civ.cities.Count == 0 || civ.food < 20;
        foreach (var unit in civ.combatUnits.ToArray())
        {
            if (unit == null || unit.isStored || unit.IsInOrbit || unit.hasActedThisTurn || unit.currentHealth <= 0 || unit.planetIndex < 0 ||
                !CampaignArmyService.IsRepresentative(unit) || CampaignArmyService.HasInitiatedBattleThisTurn(unit)) continue;
            var danger = GetDangerMap(unit.planetIndex) ?? EmptyDangerMap;
            AIAttackCommand best = null;
            void Weigh(CombatUnit target)
            {
                if (target == null || target.currentHealth <= 0 || !unit.CanAttack(target) || AIScorer.Odds(unit, target) < 1f) return;
                float score = AIScorer.ScoreAttack(unit, target, danger);
                if (score > (best?.score ?? 5f)) best = new AIAttackCommand { unit = unit, target = target, planetIndex = unit.planetIndex, score = score };
            }
            foreach (var enemy in currentContext.GetEnemyCombatUnits(unit.planetIndex)) Weigh(enemy);
            foreach (var animal in currentContext.GetAnimals(unit.planetIndex))
                if (hungry || (animal != null && animal.data != null && animal.data.animalBehavior == AnimalBehaviorType.Predator)) Weigh(animal);
            if (best != null) plannedCommands.Add(best);
        }
        plannedCommands.Sort((a, b) => b.score.CompareTo(a.score));
        return plannedCommands.Count;
    }

    private static string DescribeCommand(AICommand cmd)
    {
        if (cmd == null) return "<null cmd>";

        string target = "";
        switch (cmd)
        {
            case AIMoveCommand mv:
                target = $" targetTile={mv.targetTileIndex}";
                break;
            case AIExploreCommand ex:
                target = $" targetTile={ex.targetTileIndex}";
                break;
            case AIApproachCommand ap:
                target = $" approachTile={ap.approachTileIndex} targetUnit={ap.target?.name ?? "<null>"}";
                break;
            case AIRetreatCommand rt:
                target = $" retreatTile={rt.retreatTileIndex}";
                break;
            case AIAttackCommand atk:
                target = $" targetUnit={atk.target?.name ?? "<null>"}";
                break;
            case AIBuildImprovementCommand build:
                target = $" improvement={build.improvement?.improvementName ?? "<null>"}";
                break;
            case AIForageCommand forage:
                target = $" resource={forage.resource?.resourceName ?? "<null>"}";
                break;
        }

        return $"{cmd.GetType().Name} unit={cmd.unit?.name ?? "<null>"} score={cmd.score:F2}{target}";
    }

    // ─────────────────────── Per-civ persistent state ───────────────────────

    private EmpireAI GetOrCreateEmpire(Civilization civ)
    {
        int id = civ.GetRuntimeId();
        if (!empireStates.TryGetValue(id, out var e))
        {
            e = new EmpireAI();
            empireStates[id] = e;
        }
        return e;
    }

    private OperationalPlanner GetOrCreateOpPlanner(Civilization civ)
    {
        int id = civ.GetRuntimeId();
        if (!opPlanners.TryGetValue(id, out var p))
        {
            p = new OperationalPlanner();
            opPlanners[id] = p;
        }
        return p;
    }

    // ─────────────────────── Danger map lifecycle ───────────────────────
    //
    // DangerMaps persist per (civ, planet) for the life of the game. The first time a civ
    // needs a map for a planet it is fully generated and subscribed to unit move/kill events;
    // after that, incremental updates from those events keep it current, and AI turns simply
    // reuse the existing object. Full rebuilds only happen for the explicit invalidation cases
    // below (diplomacy shifts, planet regeneration, elimination, save/load, etc.).

    private Dictionary<int, DangerMap> GetOrCreateCivDangerMaps(Civilization civ)
    {
        int civId = civ.GetRuntimeId();
        if (!dangerMapsByCiv.TryGetValue(civId, out var perPlanet))
        {
            perPlanet = new Dictionary<int, DangerMap>();
            dangerMapsByCiv[civId] = perPlanet;
        }
        return perPlanet;
    }

    /// <summary>Returns the persistent DangerMap for (civ, planet), creating and fully generating it if needed.</summary>
    public DangerMap GetOrCreateDangerMap(Civilization civ, int planetIndex)
    {
        if (civ == null) return null;
        var perPlanet = GetOrCreateCivDangerMaps(civ);
        if (!perPlanet.TryGetValue(planetIndex, out var dm))
        {
            dm = new DangerMap();
            dm.Generate(civ, planetIndex);
            perPlanet[planetIndex] = dm;
        }
        return dm;
    }

    /// <summary>Ensures danger maps exist for every planet the civ currently has units on. Reuses existing maps.</summary>
    private void EnsureDangerMaps(Civilization civ)
    {
        var perPlanet = GetOrCreateCivDangerMaps(civ);

        if (civ.combatUnits != null)
            foreach (var u in civ.combatUnits)
                if (u != null && u.planetIndex >= 0 && !perPlanet.ContainsKey(u.planetIndex))
                    GetOrCreateDangerMap(civ, u.planetIndex);
        if (civ.workerUnits != null)
            foreach (var w in civ.workerUnits)
                if (w != null && w.planetIndex >= 0 && !perPlanet.ContainsKey(w.planetIndex))
                    GetOrCreateDangerMap(civ, w.planetIndex);
        if (civ.bands != null)
            foreach (var band in civ.bands)
                if (band != null && band.PlanetIndex >= 0 && !perPlanet.ContainsKey(band.PlanetIndex))
                    GetOrCreateDangerMap(civ, band.PlanetIndex);
        if (civ.herds != null)
            foreach (var herd in civ.herds)
                if (herd != null && herd.planetIndex >= 0 && !perPlanet.ContainsKey(herd.planetIndex))
                    GetOrCreateDangerMap(civ, herd.planetIndex);

        dangerMaps = perPlanet;
    }

    /// <summary>Forces a full rebuild of one civ's danger map for one planet, in place (keeps the same object/subscription).</summary>
    public void InvalidateDangerMap(Civilization civ, int planetIndex)
    {
        if (civ == null) return;
        var perPlanet = GetOrCreateCivDangerMaps(civ);
        if (perPlanet.TryGetValue(planetIndex, out var dm))
            dm.Generate(civ, planetIndex);
    }

    /// <summary>Forces a full rebuild of every danger map this civ currently has (e.g. hostility/rules change).</summary>
    public void InvalidateDangerMapsForCivilization(Civilization civ)
    {
        if (civ == null) return;
        if (!dangerMapsByCiv.TryGetValue(civ.GetRuntimeId(), out var perPlanet)) return;
        foreach (var kv in perPlanet)
            kv.Value.Generate(civ, kv.Key);
    }

    /// <summary>Unsubscribes and removes all danger maps for a civilization (permanent elimination).</summary>
    public void RemoveDangerMapsForCivilization(Civilization civ)
    {
        if (civ == null) return;
        int civId = civ.GetRuntimeId();
        if (!dangerMapsByCiv.TryGetValue(civId, out var perPlanet)) return;
        foreach (var dm in perPlanet.Values) dm.Unsubscribe();
        dangerMapsByCiv.Remove(civId);
        if (ReferenceEquals(dangerMaps, perPlanet)) dangerMaps = EmptyDangerMaps;
    }

    /// <summary>Unsubscribes and removes every civ's danger map for a planet (planet unloaded/regenerated).</summary>
    public void RemoveDangerMapsForPlanet(int planetIndex)
    {
        foreach (var perPlanet in dangerMapsByCiv.Values)
        {
            if (perPlanet.TryGetValue(planetIndex, out var dm))
            {
                dm.Unsubscribe();
                perPlanet.Remove(planetIndex);
            }
        }
    }

    /// <summary>Unsubscribes and clears every danger map (AI shutdown / session end).</summary>
    public void DisposeAllDangerMaps()
    {
        foreach (var perPlanet in dangerMapsByCiv.Values)
            foreach (var dm in perPlanet.Values)
                dm.Unsubscribe();
        dangerMapsByCiv.Clear();
        dangerMaps = EmptyDangerMaps;
    }

    /// <summary>Diagnostics: total number of live DangerMap objects across all civs/planets.</summary>
    public int ActiveDangerMapCount
    {
        get
        {
            int count = 0;
            foreach (var perPlanet in dangerMapsByCiv.Values) count += perPlanet.Count;
            return count;
        }
    }

    public DangerMap GetDangerMap(int planetIndex)
    {
        dangerMaps.TryGetValue(planetIndex, out var dm);
        return dm;
    }

    // ─────────────────────── Unstore planning ───────────────────────

    private void PlanUnstores(Civilization civ)
    {
        if (ClimateManager.Instance == null) return;

        void TryUnstore(BaseUnit unit)
        {
            if (unit == null || !unit.isStored || unit.storedInImprovement == null) return;
            if (ClimateManager.Instance.GetSeasonForPlanet(unit.planetIndex) == Season.Winter) return;
            var cmd = new AIUnstoreCommand { unit = unit, planetIndex = unit.planetIndex, score = 100f };
            plannedCommands.Add(cmd);
            assignedUnits.Add(unit.GetRuntimeId());
        }

        if (civ.combatUnits != null)
            foreach (var u in civ.combatUnits) TryUnstore(u);
        if (civ.workerUnits != null)
            foreach (var w in civ.workerUnits) TryUnstore(w);
    }

    // ─────────────────────── Group-level planning ───────────────────────
    // Instead of each grouped unit independently deciding, the group decides ONE action
    // and derives per-unit commands. This gives coherent coordinated behavior.

    private void PlanArmyGroup(ArmyGroup group, Civilization civ)
    {
        if (group == null || group.Count == 0) return;
        var dm = GetDangerMap(group.PlanetIndex) ?? EmptyDangerMap;

        GroupAction action = group.DecideAction(dm);
        var commands = group.ExpandToCommands(action, civ, dm);

        foreach (var cmd in commands)
        {
            plannedCommands.Add(cmd);
            if (cmd.unit != null) assignedUnits.Add(cmd.unit.GetRuntimeId());
        }
    }

    // ─────────────────────── Combat unit planning ───────────────────────

    /// <summary>Plans one combat unit. Returns false when the unit was skipped without any evaluation.</summary>
    private bool PlanCombatUnit(CombatUnit unit, Civilization civ, EmpireIntent intent, OperationalPlanner opPlanner)
    {
        if (unit == null || unit.hasActedThisTurn || unit.IsInOrbit) return false;
        if (assignedUnits.Contains(unit.GetRuntimeId())) return false;
        if (unit.isStored) return false;
        if (unit.owner != null && !CampaignArmyService.IsRepresentative(unit)) return false; // an army gets one order, not one for every member
        if (unit.planetIndex < 0) return false;

        var dm = GetDangerMap(unit.planetIndex) ?? EmptyDangerMap;

        var assignment = opPlanner?.GetAssignment(unit);
        var cmd = TacticalEvaluator.DecideBestAction(unit, civ, dm, armyGroups, currentContext, assignment, intent, budget);
        if (cmd != null)
        {
            plannedCommands.Add(cmd);
            assignedUnits.Add(unit.GetRuntimeId());
        }
        return true;
    }

    // ─────────────────────── Worker unit planning ───────────────────────

    /// <summary>Plans one worker. Returns false when the worker was skipped without any evaluation.</summary>
    private bool PlanWorkerUnit(WorkerUnit worker, Civilization civ, EmpireIntent intent, OperationalPlanner opPlanner)
    {
        if (worker == null || worker.currentTileIndex < 0) return false;
        if (assignedUnits.Contains(worker.GetRuntimeId())) return false;
        if (worker.isStored) return false;
        if (worker.planetIndex < 0) return false;

        var dm = GetDangerMap(worker.planetIndex) ?? EmptyDangerMap;

        var assignment = opPlanner?.GetAssignment(worker);
        var cmd = TacticalEvaluator.DecideBestAction(worker, civ, dm, armyGroups, currentContext, assignment, intent, budget);
        if (cmd != null)
        {
            plannedCommands.Add(cmd);
            assignedUnits.Add(worker.GetRuntimeId());
        }
        return true;
    }

    // ─────────────────────── Score noise (difficulty scaling) ───────────────────────

    private void ApplyScoreNoise()
    {
        float noise = budget.ScoreNoise;
        foreach (var cmd in plannedCommands)
            cmd.score += Random.Range(-noise, noise);
    }
}
