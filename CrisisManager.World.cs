using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// The parts of a crisis that touch the map: Band and city reports, ownerless crisis units, disabled
/// buildings and the wildlife that hunting oaths depend on.
/// </summary>
public partial class CrisisManager
{
    /// <summary>One city level and ten Band members are the same number of people everywhere in the crisis system.</summary>
    public const int PeoplePerCityLevel = 10;

    private const int SettlementRange = 8;
    private const int ActorSpawnMinDistance = 3;
    private const int ActorSearchRange = 12;
    private const int MaximumLiveActors = 60;
    private const int SpawnerInterval = 4;

    private readonly struct Settlement
    {
        public readonly int Planet, Tile;
        public Settlement(int planet, int tile) { Planet = planet; Tile = tile; }
    }

    // ─────────────────────────────────────────────
    //  Population
    // ─────────────────────────────────────────────

    public static int CountPeople(Civilization civ)
    {
        int people = 0;
        if (civ?.cities != null) foreach (var city in civ.cities) if (city != null) people += city.level * PeoplePerCityLevel;
        if (civ?.bands != null) foreach (var band in civ.bands) if (band != null) people += band.Population;
        return people;
    }

    private static int BaselinePeople(CrisisBaselineSnapshot baseline) =>
        baseline == null ? 0 : baseline.people > 0 ? baseline.people : baseline.population * PeoplePerCityLevel;

    private bool IsCrisisUnderway => activeCrisis != null && ActiveContext != null &&
        (currentPhase == CrisisData.CrisisPhase.Active || currentPhase == CrisisData.CrisisPhase.Escalation ||
         currentPhase == CrisisData.CrisisPhase.Climax);

    /// <summary>Baselines are measured when the crisis begins, not when its first omen appears.</summary>
    private void RefreshParticipantSnapshots()
    {
        if (ActiveContext == null) return;
        var participants = ActiveContext.targetCivilizationIndices.Select(GetCivByIndex).Where(c => c != null).ToList();
        if (participants.Count == 0) return;
        ActiveContext.targetCivilizationIndices.Clear();
        ActiveContext.baselines.Clear();
        ActiveContext.narrativeSnapshots.Clear();
        foreach (var civ in participants) AddParticipantSnapshot(ActiveContext, civ);
    }

    public void ReportCityPopulationDeath(Civilization owner, int levels = 1) => RecordDeaths(owner, levels * PeoplePerCityLevel);

    private void RecordDeaths(Civilization civ, int people)
    {
        if (IsCrisisUnderway) RecordLossAndValidate(civ, CrisisAttributedLoss.LossKind.Population, people);
    }

    private void RecordLossAndValidate(Civilization civ, CrisisAttributedLoss.LossKind kind, int amount)
    {
        if (civ == null || amount <= 0) return;
        RecordAttributedLoss(civ, kind, amount);
        int index = GetCivIndex(civ);
        if (activeMissions.TryGetValue(index, out var state)) ValidateAllActiveConstraints(civ, index, state);
    }

    // ─────────────────────────────────────────────
    //  Bands
    // ─────────────────────────────────────────────

    private void SubscribeToBandEvents()
    {
        Band.BandForaged += HandleBandForaged;
        Band.BandFished += HandleBandForaged;
        Band.BandResourceGathered += HandleBandResourceGathered;
        Band.BandEncamped += HandleBandEncamped;
        Band.BandPacked += RefreshLiveObjectives;
        Band.BandStructureCompleted += HandleBandStructureCompleted;
        Band.BandStructureActivated += HandleBandStructureActivated;
        Band.BandProductionCompleted += HandleBandProductionCompleted;
        Band.BandPopulationGrown += HandleBandPopulationGrown;
        Band.BandPopulationLost += HandleBandPopulationLost;
        Band.BandStarvationStarted += HandleBandStarvationStarted;
        Band.BandDestroyed += HandleBandDestroyed;
        Band.BandCaptured += HandleBandCaptured;
        Band.BandSplintered += HandleBandSplintered;
    }

    private void UnsubscribeFromBandEvents()
    {
        if (!subscribedToBandEvents) return;
        Band.BandForaged -= HandleBandForaged;
        Band.BandFished -= HandleBandForaged;
        Band.BandResourceGathered -= HandleBandResourceGathered;
        Band.BandEncamped -= HandleBandEncamped;
        Band.BandPacked -= RefreshLiveObjectives;
        Band.BandStructureCompleted -= HandleBandStructureCompleted;
        Band.BandStructureActivated -= HandleBandStructureActivated;
        Band.BandProductionCompleted -= HandleBandProductionCompleted;
        Band.BandPopulationGrown -= HandleBandPopulationGrown;
        Band.BandPopulationLost -= HandleBandPopulationLost;
        Band.BandStarvationStarted -= HandleBandStarvationStarted;
        Band.BandDestroyed -= HandleBandDestroyed;
        Band.BandCaptured -= HandleBandCaptured;
        Band.BandSplintered -= HandleBandSplintered;
        subscribedToBandEvents = false;
    }

    private void HandleBandForaged(Band band, int food)
    {
        if (band?.Owner == null || food <= 0) return;
        AddProgress(band.Owner, MissionData.ObjectiveType.HuntOrForage);
        AddProgress(band.Owner, MissionData.ObjectiveType.GatherForagedFood, food);
    }

    private void HandleBandResourceGathered(Band band, ResourceData resource, int amount)
    {
        if (band?.Owner != null && amount > 0) AddProgress(band.Owner, MissionData.ObjectiveType.GatherResources, amount, resource);
    }

    private void HandleBandEncamped(Band band)
    {
        if (band?.Owner == null) return;
        AddProgress(band.Owner, MissionData.ObjectiveType.EncampBand);
        RefreshLiveObjectives(band.Owner);
    }

    private void HandleBandStructureCompleted(Band band, BandStructureData structure)
    {
        if (band?.Owner == null || structure == null) return;
        AddProgress(band.Owner, MissionData.ObjectiveType.BuildBandStructure, 1, structure);
        RefreshLiveObjectives(band.Owner);
    }

    private void HandleBandStructureActivated(Band band, BandStructureData structure) => RefreshLiveObjectives(band);
    private void HandleBandSplintered(Band source, Band created) => RefreshLiveObjectives(source);

    private void HandleBandProductionCompleted(Band band, ScriptableObject product)
    {
        if (band?.Owner == null) return;
        if (product is EquipmentData equipment) AddProgress(band.Owner, MissionData.ObjectiveType.ManufactureEquipment, 1, equipment);
        else if (product is CombatUnitData unit) AddProgress(band.Owner, MissionData.ObjectiveType.TrainUnits, 1, unit);
    }

    private void HandleBandPopulationGrown(Band band, int amount)
    {
        if (band?.Owner != null && amount > 0) AddProgress(band.Owner, MissionData.ObjectiveType.GrowBandPopulation, amount);
    }

    private void HandleBandPopulationLost(Band band, int amount, BandLossReason reason) => RecordDeaths(band != null ? band.Owner : null, amount);

    private void HandleBandStarvationStarted(Band band)
    {
        if (band?.Owner != null && IsCrisisUnderway)
            RecordLossAndValidate(band.Owner, CrisisAttributedLoss.LossKind.Starvation, 1);
    }

    private void HandleBandDestroyed(Band band, BandLossReason reason)
    {
        if (band?.Owner == null) return;
        if (reason != BandLossReason.ConvertedToSettlement && IsCrisisUnderway)
            RecordLossAndValidate(band.Owner, CrisisAttributedLoss.LossKind.BandDestroyed, 1);
        RefreshLiveObjectives(band.Owner);
    }

    private void HandleBandCaptured(Band band, Civilization oldOwner, Civilization newOwner)
    {
        if (oldOwner != null && IsCrisisUnderway)
            RecordLossAndValidate(oldOwner, CrisisAttributedLoss.LossKind.BandCaptured, 1);
        if (newOwner != null) AddProgress(newOwner, MissionData.ObjectiveType.RaidSettlements);
        RefreshLiveObjectives(oldOwner);
        RefreshLiveObjectives(newOwner);
    }

    private void RefreshLiveObjectives(Band band) => RefreshLiveObjectives(band != null ? band.Owner : null);

    /// <summary>
    /// Re-measures held conditions between turns. It never awards a turn, but packing and re-encamping in
    /// one turn still breaks a streak that the start-of-turn check would have missed.
    /// </summary>
    private void RefreshLiveObjectives(Civilization civ)
    {
        int civIdx = GetCivIndex(civ);
        if (civIdx < 0 || !activeMissions.TryGetValue(civIdx, out var state)) return;
        foreach (int idx in GetTrackedObjectives(state))
        {
            var objective = state.mission.objectives[idx];
            if (!TryMeasureBandObjective(civ, civIdx, objective, out int measured)) continue;
            int previous = state.objectiveProgress[idx];
            int previousConsecutive = state.consecutiveTurnProgress[idx];
            state.objectiveProgress[idx] = measured;
            if (objective.requiredConsecutiveTurns > 0 && !MeetsComparison(measured, state.resolvedTargets[idx], objective.comparison))
                state.consecutiveTurnProgress[idx] = 0;
            if (previous != state.objectiveProgress[idx] || previousConsecutive != state.consecutiveTurnProgress[idx])
                OnMissionProgressChanged?.Invoke(civ, state.mission);
        }
    }

    private bool TryMeasureBandObjective(Civilization civ, int civIdx, MissionData.Objective objective, out int value)
    {
        value = 0;
        var bands = civ?.bands?.Where(b => b != null) ?? Enumerable.Empty<Band>();
        switch (objective.type)
        {
            case MissionData.ObjectiveType.PreserveStartingPopulation:
            {
                int people = BaselinePeople(ActiveContext?.baselines?.FirstOrDefault(b => b.civilizationIndex == civIdx));
                int deaths = ActiveContext?.attributedLosses?.Where(l => l.victimCivilizationIndex == civIdx &&
                    l.kind == CrisisAttributedLoss.LossKind.Population).Sum(l => l.amount) ?? 0;
                value = people > 0 ? Mathf.Clamp(Mathf.FloorToInt((people - deaths) * 100f / people), 0, 100) : 100;
                return true;
            }
            case MissionData.ObjectiveType.MaintainBandCount: value = bands.Count(); return true;
            case MissionData.ObjectiveType.MaintainEncampedBand: value = bands.Count(b => b.State == BandState.Encamped); return true;
            case MissionData.ObjectiveType.MaintainProtectedEncampment: value = bands.Count(b => b.IsProtectedEncampment); return true;
            case MissionData.ObjectiveType.MaintainActiveCampfires: value = bands.Count(b => b.HasActiveCampfire); return true;
            case MissionData.ObjectiveType.MaintainBandStructure:
                value = bands.Count(b => objective.specificBandStructure == null
                    ? b.BuiltStructures.Count > 0 : b.HasBuiltStructure(objective.specificBandStructure));
                return true;
            case MissionData.ObjectiveType.MaintainMaximumStarvationTurns:
                value = bands.Select(b => b.ConsecutiveStarvationTurns).DefaultIfEmpty(0).Max();
                return true;
            default: return false;
        }
    }

    // ─────────────────────────────────────────────
    //  Mission availability
    // ─────────────────────────────────────────────

    /// <summary>Hides missions this civilization has no way to finish, such as reclaiming a city it never lost.</summary>
    private bool HasCivilizationBasis(MissionData.Objective objective, Civilization civ)
    {
        bool hasCities = civ?.cities != null && civ.cities.Any(c => c != null && c.owner == civ);
        bool hasBands = civ?.bands != null && civ.bands.Any(b => b != null);
        switch (objective.type)
        {
            case MissionData.ObjectiveType.RaiseAverageHappiness:
            case MissionData.ObjectiveType.RaiseAverageOrder:
            case MissionData.ObjectiveType.BuildBuilding:
            case MissionData.ObjectiveType.CompleteCrisisProject:
            case MissionData.ObjectiveType.CureInfectedCities:
            case MissionData.ObjectiveType.CurrentInfectedCities:
                return hasCities;
            case MissionData.ObjectiveType.MaintainProtectedEncampment:
            case MissionData.ObjectiveType.MaintainEncampedBand:
            case MissionData.ObjectiveType.MaintainBandCount:
            case MissionData.ObjectiveType.MaintainBandStructure:
            case MissionData.ObjectiveType.MaintainActiveCampfires:
            case MissionData.ObjectiveType.EncampBand:
            case MissionData.ObjectiveType.BuildBandStructure:
            case MissionData.ObjectiveType.GrowBandPopulation:
                return hasBands;
            case MissionData.ObjectiveType.DefendCityBattles:
            case MissionData.ObjectiveType.PreserveStartingPopulation:
                return hasCities || hasBands;
            case MissionData.ObjectiveType.ReclaimCity:
                return (CivilizationManager.Instance?.GetAllCivs() ?? new List<Civilization>()).Any(other => other != null && other != civ &&
                    other.cities != null && other.cities.Any(c => c != null && c.OriginalOwner == civ));
            case MissionData.ObjectiveType.MaintainTradeIncome:
                return (ActiveContext?.baselines?.FirstOrDefault(b => b.civilizationIndex == GetCivIndex(civ))?.tradeIncome ?? 0f) > 0f;
            case MissionData.ObjectiveType.DestroyCrisisSpawners:
                return CountLiveActors(ActiveContext?.spawnerActorIds) >= ResolveObjectiveTarget(objective, civ);
            case MissionData.ObjectiveType.ReintegrateCrisisUnits:
                return CountLiveActors(ActiveContext?.spawnedActorIds) >= ResolveObjectiveTarget(objective, civ);
            default:
                return true;
        }
    }

    /// <summary>Stops a crisis from starting when nobody owns anything it can affect.</summary>
    private bool HasMechanicTargets(CrisisData crisis, CrisisRuntimeContext context)
    {
        if (context.targetCivilizationIndices.Count == 0) return true; // data-only and edit-mode contexts have no participants
        var civs = context.targetCivilizationIndices.Select(GetCivByIndex).Where(c => c != null).ToList();
        switch (crisis.mechanic)
        {
            case CrisisData.CrisisMechanic.DiseaseOutbreak:
                return civs.Any(c => c.cities != null && c.cities.Any(city => city != null));
            case CrisisData.CrisisMechanic.LocustInfestation:
                return civs.Any(c => CountOwnedImprovements(c, true) > 0);
            case CrisisData.CrisisMechanic.IndustrialDamage:
                return civs.Any(c => c.cities != null && c.cities.Any(city => city != null && city.builtBuildings != null &&
                    city.builtBuildings.Any(b => b.data != null && b.data.isProductionBuilding)));
            case CrisisData.CrisisMechanic.None:
            case CrisisData.CrisisMechanic.Drought:
            case CrisisData.CrisisMechanic.FinancialShock:
            case CrisisData.CrisisMechanic.IndependenceWar:
            case CrisisData.CrisisMechanic.ConstitutionalConflict:
            case CrisisData.CrisisMechanic.AsteroidCountdown:
                return true;
            default:
                return civs.Any(c => GetSettlements(c).Count > 0);
        }
    }

    private float ScoreMissionAchievability(Civilization civ, MissionData mission)
    {
        float score = 0f;
        int troops = civ.combatUnits?.Count(u => u != null && u.currentHealth > 0) ?? 0;
        var bands = civ.bands?.Where(b => b != null).ToList() ?? new List<Band>();
        foreach (var objective in mission.objectives.Where(o => o != null))
            switch (objective.type)
            {
                case MissionData.ObjectiveType.MaintainProtectedEncampment:
                    if (bands.Any(b => b.IsProtectedEncampment)) score += 6f;
                    else score += bands.Any(b => b.HasActiveCampfire || (b.Data?.fireTechnology != null &&
                        civ.researchedTechs.Contains(b.Data.fireTechnology))) ? 2f : -4f;
                    if (bands.Any(b => b.QueuedStructure != null && b.QueuedStructure.isShelterStructure)) score += 3f;
                    break;
                case MissionData.ObjectiveType.DefeatAnimals:
                case MissionData.ObjectiveType.DefeatUnits:
                case MissionData.ObjectiveType.DefeatCrisisUnits:
                case MissionData.ObjectiveType.DestroyCrisisSpawners:
                    score += troops < 2 ? -6f : Mathf.Min(4f, troops * .7f);
                    break;
                case MissionData.ObjectiveType.PreserveStartingPopulation:
                    score += civ.famineActive ? -4f : 2f;
                    break;
            }
        return score;
    }

    private bool HasMissionFeasibility(Civilization civ, MissionData mission, CrisisData crisis)
    {
        if (mission == null || crisis == null || crisis.crisisName != "The Long Cold") return true;

        int availableTurns = crisis == activeCrisis ? TurnsRemaining : crisis.durationTurns;
        if (availableTurns < 0) availableTurns = int.MaxValue;
        if (mission.completionDeadlineTurns > 0)
            availableTurns = Mathf.Min(availableTurns, mission.completionDeadlineTurns);

        int requiredTurns = 0;
        foreach (var objective in mission.objectives.Where(o => o != null))
        {
            int objectiveTurns = objective.requiredConsecutiveTurns;
            if (objective.type == MissionData.ObjectiveType.SurviveTurns)
                objectiveTurns = Mathf.Max(objectiveTurns, ResolveObjectiveTarget(objective, civ));
            if (objective.type == MissionData.ObjectiveType.MaintainProtectedEncampment)
            {
                int setupTurns = GetProtectedEncampmentSetupTurns(civ);
                if (setupTurns < 0) return false;
                objectiveTurns = Mathf.Max(objectiveTurns, setupTurns + Mathf.Max(0, objective.requiredConsecutiveTurns));
            }
            if (objective.type == MissionData.ObjectiveType.DefeatAnimals &&
                !HasReachableAnimalSupply(civ, objective, ResolveObjectiveTarget(objective, civ)))
                return false;

            if (mission.simultaneousObjectives) requiredTurns = Mathf.Max(requiredTurns, objectiveTurns);
            else requiredTurns += objectiveTurns;
        }
        return requiredTurns <= availableTurns;
    }

    private int GetProtectedEncampmentSetupTurns(Civilization civ)
    {
        var bands = civ?.bands?.Where(b => b != null).ToList();
        if (bands == null || bands.Count == 0) return -1;

        int best = int.MaxValue;
        foreach (var band in bands)
        {
            var data = band.Data;
            bool fireAvailable = band.HasActiveCampfire ||
                (data?.fireTechnology != null && civ.researchedTechs != null && civ.researchedTechs.Contains(data.fireTechnology));
            if (!fireAvailable) continue;

            int setupTurns = band.State == BandState.Encamped || band.CanEncamp(out _) ? 0 : 1;
            if (band.HasShelterStructure)
            {
                best = Mathf.Min(best, setupTurns);
                continue;
            }

            if (band.QueuedStructure != null)
            {
                if (!band.QueuedStructure.isShelterStructure) continue;
                int production = band.GetProductionYield();
                int remainingProduction = Mathf.Max(0, band.QueuedStructure.productionCost - band.ProductionProgress);
                if (remainingProduction > 0 && production <= 0) continue;
                int turns = production > 0 ? Mathf.CeilToInt(remainingProduction / (float)production) : 0;
                best = Mathf.Min(best, setupTurns + turns);
                continue;
            }
            if (band.QueuedUnit != null || band.QueuedEquipment != null || data?.allowedStructures == null) continue;

            foreach (var structure in data.allowedStructures)
            {
                if (structure == null || !structure.isShelterStructure || band.HasBuiltStructure(structure)) continue;
                if (structure.requiredTech != null && !civ.researchedTechs.Contains(structure.requiredTech)) continue;
                if (structure.requiredCulture != null && !civ.researchedCultures.Contains(structure.requiredCulture)) continue;
                if ((structure.requiredStructures ?? System.Array.Empty<BandStructureData>())
                    .Any(required => required != null && !band.HasBuiltStructure(required))) continue;
                if (civ.gold < structure.goldCost || !structure.CanBePaidBy(civ)) continue;
                int remainingProduction = Mathf.Max(0, structure.productionCost - band.ProductionProgress);
                int production = band.GetProductionYield();
                if (remainingProduction > 0 && production <= 0) continue;
                int turns = production > 0 ? Mathf.CeilToInt(remainingProduction / (float)production) : 0;
                best = Mathf.Min(best, setupTurns + turns);
            }
        }
        return best == int.MaxValue ? -1 : best;
    }

    private bool HasReachableAnimalSupply(Civilization civ, MissionData.Objective objective, int target)
    {
        var settlements = GetSettlements(civ);
        if (settlements.Count == 0) return false;

        var choices = new List<CombatUnitData>();
        if (objective.specificUnit != null) choices.Add(objective.specificUnit);
        else if (objective.specificUnits != null && objective.specificUnits.Length > 0)
            choices.AddRange(objective.specificUnits.Where(unit => unit != null));
        else if (objective.specificCategories != null && objective.specificCategories.Length > 0)
        {
            choices.AddRange(AnimalManager.Instance?.SpawnRules?
                .Where(rule => rule?.unitData != null && rule.unitData.unitType == CombatCategory.Animal &&
                    objective.specificCategories.Contains(rule.unitData.unitType))
                .Select(rule => rule.unitData) ?? Enumerable.Empty<CombatUnitData>());
        }

        int reachable = CountReachableTargets(settlements, objective, CrisisActorTag.None, choices, animalsOnly: true);
        if (reachable >= target) return true;
        if (objective.useCrisisActorTagFilter) return false;

        var animals = AnimalManager.Instance;
        if (animals == null) return false;
        if (choices.Count == 0)
            choices.AddRange(animals.SpawnRules?.Where(rule => rule?.unitData != null &&
                rule.unitData.unitType == CombatCategory.Animal).Select(rule => rule.unitData) ??
                Enumerable.Empty<CombatUnitData>());

        int turn = CurrentTurn;
        int possibleSpawns = 0;
        var usedSpawnTiles = new HashSet<(int planet, int tile)>();
        foreach (var animal in choices.Distinct())
        {
            if (animal == null || animal.unitType != CombatCategory.Animal || !MatchesFilter(objective, animal)) continue;
            int capacity = animals.GetCrisisSpawnCapacityRemaining(animal, turn);
            if (capacity <= 0) continue;

            var candidates = new List<(int planet, int tile)>();
            foreach (var home in settlements)
            {
                var tiles = TileSystem.GetForPlanet(home.Planet) ?? TileSystem.Instance;
                if (tiles == null) continue;
                var walkable = GetWalkableDistances(home, SettlementRange + 2);
                foreach (var location in walkable)
                {
                    if (location.Value < 2) continue;
                    var tile = tiles.GetTileData(location.Key);
                    if (tile == null || (objective.biomeFilter != null && objective.biomeFilter.Length > 0 &&
                        !objective.biomeFilter.Contains(tile.biome))) continue;
                    var key = (home.Planet, location.Key);
                    if (usedSpawnTiles.Contains(key) || candidates.Contains(key)) continue;
                    if (animals.CanSpawnCrisisAnimalAt(animal, home.Planet, location.Key, turn))
                        candidates.Add(key);
                }
            }
            int additional = Mathf.Min(capacity, candidates.Count);
            possibleSpawns += additional;
            for (int i = 0; i < additional; i++)
                usedSpawnTiles.Add(candidates[i]);
            if (possibleSpawns >= target - reachable) return true;
        }
        return false;
    }

    private bool TrySpawnMissionAnimal(CombatUnitData animal, MissionData.Objective objective, Settlement home)
    {
        var manager = AnimalManager.Instance;
        var tiles = TileSystem.GetForPlanet(home.Planet) ?? TileSystem.Instance;
        if (manager == null || tiles == null) return false;
        var candidates = GetWalkableDistances(home, SettlementRange + 2)
            .Where(location => location.Value >= 2 &&
                manager.CanSpawnCrisisAnimalAt(animal, home.Planet, location.Key, CurrentTurn) &&
                MatchesBiomeFilter(objective, home.Planet, location.Key))
            .Select(location => location.Key).ToList();
        if (candidates.Count == 0) return false;
        int tile = candidates[UnityEngine.Random.Range(0, candidates.Count)];
        return manager.SpawnCrisisAnimal(animal, home.Planet, tile, CurrentTurn) != null;
    }

    // ─────────────────────────────────────────────
    //  Outcomes reported by other systems
    // ─────────────────────────────────────────────

    public void ReportCityCaptured(City city, Civilization oldOwner, Civilization newOwner)
    {
        if (city == null || newOwner == null) return;
        if (oldOwner != null && IsCrisisUnderway) RecordLossAndValidate(oldOwner, CrisisAttributedLoss.LossKind.City, 1);
        AddProgress(newOwner, city.OriginalOwner == newOwner
            ? MissionData.ObjectiveType.ReclaimCity : MissionData.ObjectiveType.RaidSettlements);
    }

    public void ReportBattleResolved(BattleResult result, EngagementPreview preview, Civilization victor)
    {
        if (!IsCrisisUnderway || victor == null || result == null || preview == null ||
            result.ResolutionType == BattleResolutionType.Invalid || preview.Theater == BattleTheater.DeepSpace) return;
        bool attackerWon = result.WinningSide == BattleSide.Attacker;
        var losing = attackerWon ? preview.DefenderUnits : preview.AttackerUnits;
        var losingParty = attackerWon ? preview.DefenderParty : preview.AttackerParty;
        if (losingParty != null && losingParty.Kind == CampaignBattlePartyKind.HerdGarrison && losingParty.Owner != null)
            AddProgress(victor, MissionData.ObjectiveType.RaidSettlements);

        // Beating back the crisis' own enemies near home is what counts; hunting deer beside a city does not.
        bool crisisEnemy = losing.Any(s => s?.SourceUnit != null && s.SourceUnit.crisisActorTags != CrisisActorTag.None);
        bool invader = losingParty?.Owner != null && losingParty.Owner != victor && !attackerWon;
        if (!crisisEnemy && !invader) return;
        var tiles = TileSystem.GetForPlanet(preview.PlanetIndex) ?? TileSystem.Instance;
        if (tiles == null) return;
        foreach (var home in GetSettlements(victor))
        {
            if (home.Planet != preview.PlanetIndex) continue;
            int distance = tiles.GetTileDistance(home.Tile, preview.AnchorTile);
            if (distance < 0 || distance > 3) continue;
            AddProgress(victor, MissionData.ObjectiveType.DefendCityBattles);
            return;
        }
    }

    /// <summary>A negotiated peace or a restored contract resolves a War of Independence for the overlord.</summary>
    private void ReportSubjectSettlement(Civilization from, Civilization to, DiplomaticState state)
    {
        if (!IsCrisisUnderway || activeCrisis.mechanic != CrisisData.CrisisMechanic.IndependenceWar) return;
        var overlord = GetCivByIndex(ActiveContext.overlordIndex);
        var subject = GetCivByIndex(ActiveContext.subjectIndex);
        if (overlord == null || subject == null || !((from == overlord && to == subject) || (from == subject && to == overlord))) return;
        if (state == DiplomaticState.Vassal) AddProgress(overlord, MissionData.ObjectiveType.RestoreSubjectControl);
        else if (state == DiplomaticState.Peace || state == DiplomaticState.Alliance || state == DiplomaticState.Trade)
        {
            AddProgress(overlord, MissionData.ObjectiveType.NegotiateAutonomy);
            AddProgress(subject, MissionData.ObjectiveType.AchieveIndependence);
        }
    }

    public void ReportSubjectRestored(Civilization overlord, Civilization subject) =>
        ReportSubjectSettlement(overlord, subject, DiplomaticState.Vassal);

    private bool IsUnaffectedByCrisis(int tileIndex, int planetIndex)
    {
        if (!IsCrisisUnderway) return false;
        var tiles = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        bool Affected(int tile) => ActiveContext.infrastructureStates.Any(r => string.IsNullOrEmpty(r.buildingName) &&
            r.planetIndex == planetIndex && r.tileIndex == tile && r.state != ImprovementManager.CrisisImprovementState.Healthy);
        return !Affected(tileIndex) && (tiles == null || !tiles.GetNeighbors(tileIndex).Any(Affected));
    }

    private void ClearBandAndGoldModifiers()
    {
        if (ClimateManager.Instance != null)
        {
            ClimateManager.Instance.crisisForagingYieldModifier = 0f;
            ClimateManager.Instance.crisisFishingYieldModifier = 0f;
            ClimateManager.Instance.crisisBandFoodConsumptionModifier = 0f;
            ClimateManager.Instance.crisisUnprotectedBandGrowthModifier = 0f;
        }
        if (originalWorld.goldMultiplier == 0f) return;
        ShiftGoldModifier(-originalWorld.goldMultiplier);
        originalWorld.goldMultiplier = 0f;
    }

    private static void ShiftGoldModifier(float delta)
    {
        var civs = CivilizationManager.Instance?.GetAllCivs();
        if (civs == null || delta == 0f) return;
        foreach (var civ in civs) if (civ != null) civ.goldModifier += delta;
    }

    /// <summary>Every world effect in force right now, with later phases replacing earlier values.</summary>
    public List<CrisisData.WorldOverride> GetEffectiveWorldOverrides()
    {
        var result = new List<CrisisData.WorldOverride>();
        if (activeCrisis == null) return result;
        void Layer(CrisisData.WorldOverride[] overrides)
        {
            foreach (var entry in overrides ?? Array.Empty<CrisisData.WorldOverride>())
            {
                if (entry == null) continue;
                result.RemoveAll(x => x.type == entry.type);
                result.Add(entry);
            }
        }
        Layer(activeCrisis.worldOverrides);
        if (currentPhase == CrisisData.CrisisPhase.Escalation || currentPhase == CrisisData.CrisisPhase.Climax)
            Layer(activeCrisis.escalationWorldOverrides);
        if (currentPhase == CrisisData.CrisisPhase.Climax) Layer(activeCrisis.climaxWorldOverrides);
        return result;
    }

    // ─────────────────────────────────────────────
    //  Disabled buildings (Industrial Disaster)
    // ─────────────────────────────────────────────

    private int CountDisabledBuildings(Civilization civ)
    {
        int index = GetCivIndex(civ);
        return ActiveContext?.infrastructureStates?.Count(r => !string.IsNullOrEmpty(r.buildingName) && r.civilizationIndex == index &&
            r.state == ImprovementManager.CrisisImprovementState.Disabled) ?? 0;
    }

    private void DisableProductionBuildings()
    {
        foreach (int civIndex in ActiveContext.targetCivilizationIndices)
        {
            var candidates = new List<(City city, int building)>();
            foreach (var city in GetCivByIndex(civIndex)?.cities ?? new List<City>())
            {
                if (city?.builtBuildings == null) continue;
                for (int i = 0; i < city.builtBuildings.Count; i++)
                    if (city.builtBuildings[i].data != null && city.builtBuildings[i].data.isProductionBuilding && !city.IsBuildingDisasterDamaged(i))
                        candidates.Add((city, i));
            }
            int wanted = Mathf.CeilToInt(candidates.Count * .3f);
            for (int n = 0; n < wanted && candidates.Count > 0; n++)
            {
                int pick = UnityEngine.Random.Range(0, candidates.Count);
                var (city, building) = candidates[pick];
                candidates.RemoveAt(pick);
                city.SetBuildingDisasterDamaged(building, true);
                ActiveContext.infrastructureStates.Add(new CrisisInfrastructureRecord
                {
                    planetIndex = city.planetIndex, tileIndex = city.centerTileIndex, civilizationIndex = civIndex,
                    buildingName = city.builtBuildings[building].data.name, state = ImprovementManager.CrisisImprovementState.Disabled
                });
            }
        }
    }

    public void ReportBuildingRepaired(City city, BuildingData building)
    {
        if (city?.owner == null || building == null || ActiveContext?.infrastructureStates == null) return;
        var record = ActiveContext.infrastructureStates.FirstOrDefault(r => r.buildingName == building.name && r.planetIndex == city.planetIndex &&
            r.tileIndex == city.centerTileIndex && r.state == ImprovementManager.CrisisImprovementState.Disabled);
        if (record == null) return;
        record.state = ImprovementManager.CrisisImprovementState.Healthy;
        AddProgress(city.owner, MissionData.ObjectiveType.RestoreDisabledBuildings, 1, building);
    }

    /// <summary>The disaster passes even for a civilization that never repaired; its buildings do not stay broken forever.</summary>
    private void RepairRemainingCrisisBuildings()
    {
        if (ActiveContext?.infrastructureStates == null) return;
        foreach (var record in ActiveContext.infrastructureStates)
        {
            if (string.IsNullOrEmpty(record.buildingName) || record.state != ImprovementManager.CrisisImprovementState.Disabled) continue;
            var tiles = TileSystem.GetForPlanet(record.planetIndex) ?? TileSystem.Instance;
            var city = tiles?.GetTileData(record.tileIndex)?.controllingCity;
            int index = city?.builtBuildings?.FindIndex(b => b.data != null && b.data.name == record.buildingName) ?? -1;
            if (index >= 0) city.SetBuildingDisasterDamaged(index, false);
        }
    }

    // ─────────────────────────────────────────────
    //  Crisis units
    // ─────────────────────────────────────────────

    private static CrisisActorTag GetActorTag(CrisisData crisis)
    {
        switch (crisis?.mechanic ?? CrisisData.CrisisMechanic.None)
        {
            case CrisisData.CrisisMechanic.PredatorSurge: return CrisisActorTag.Predator;
            case CrisisData.CrisisMechanic.HostileRaiders:
                return crisis.crisisName.IndexOf("Cannibal", StringComparison.OrdinalIgnoreCase) >= 0 ? CrisisActorTag.Cannibal : CrisisActorTag.Barbarian;
            case CrisisData.CrisisMechanic.PoliticalCoup: return CrisisActorTag.CoupRebel;
            case CrisisData.CrisisMechanic.PopularRevolution: return CrisisActorTag.Revolutionary;
            case CrisisData.CrisisMechanic.TerroristCells: return CrisisActorTag.Terrorist;
            case CrisisData.CrisisMechanic.RobotDefection: return CrisisActorTag.RobotUprising;
            case CrisisData.CrisisMechanic.GeneticMutation: return CrisisActorTag.Mutant;
            case CrisisData.CrisisMechanic.AlienLanding: return CrisisActorTag.Alien;
            default: return CrisisActorTag.None;
        }
    }

    private bool TryGetIntegrationObjective(BaseUnit actor, out MissionData.ObjectiveType type)
    {
        type = MissionData.ObjectiveType.IntegrateCrisisUnits;
        if (actor == null) return false;
        if (activeCrisis?.mechanic == CrisisData.CrisisMechanic.GeneticMutation) return (actor.crisisActorTags & CrisisActorTag.Mutant) != 0;
        if (activeCrisis?.mechanic != CrisisData.CrisisMechanic.RobotDefection) return false;
        type = MissionData.ObjectiveType.ReintegrateCrisisUnits;
        return (actor.crisisActorTags & CrisisActorTag.RobotUprising) != 0;
    }

    private static List<Settlement> GetSettlements(Civilization civ)
    {
        var result = new List<Settlement>();
        if (civ?.cities != null) foreach (var city in civ.cities) if (city != null) result.Add(new Settlement(city.planetIndex, city.centerTileIndex));
        if (civ?.bands != null) foreach (var band in civ.bands) if (band != null && band.CurrentTileIndex >= 0) result.Add(new Settlement(band.PlanetIndex, band.CurrentTileIndex));
        return result;
    }

    private void SpawnMechanicActors()
    {
        var tag = GetActorTag(activeCrisis);
        if (tag == CrisisActorTag.None) return;
        var civs = ActiveContext.targetCivilizationIndices.Select(GetCivByIndex).Where(c => c != null && GetSettlements(c).Count > 0).ToList();
        if (civs.Count == 0) return;

        // These two landings are one shared force; every other crisis threatens each participant separately.
        if (tag == CrisisActorTag.Alien || tag == CrisisActorTag.Mutant)
        {
            for (int i = 0; i < Mathf.Max(1, activeCrisis.initialCrisisActorCount); i++)
                SpawnActorNear(civs[i % civs.Count], tag, null, false);
            return;
        }
        foreach (var civ in civs)
        {
            int count = Mathf.Max(1, activeCrisis.initialCrisisActorCount);
            if (activeCrisis.scope != CrisisData.CrisisScope.Global) count = Mathf.Max(count, GetLargestKillTarget(civ));
            for (int i = 0; i < count; i++) SpawnActorNear(civ, tag, null, false);
        }
        if (activeCrisis.mechanic != CrisisData.CrisisMechanic.HostileRaiders) return;
        int camps = Mathf.Clamp(civs.Count, 6, 14);
        for (int i = 0; i < camps; i++) SpawnActorNear(civs[i % civs.Count], tag, null, true);
    }

    private int GetLargestKillTarget(Civilization civ) => activeCrisis.crisisMissions.Where(m => m != null)
        .SelectMany(m => m.objectives).Where(o => o != null && o.type == MissionData.ObjectiveType.DefeatCrisisUnits &&
            o.targetMode != MissionData.ObjectiveTargetMode.PerCrisisActorAtActivation)
        .Select(o => ResolveObjectiveTarget(o, civ)).DefaultIfEmpty(0).Max();

    /// <summary>Explicit crisis units first; otherwise foot soldiers from the target's own age or the closest earlier one.</summary>
    private List<CombatUnitData> GetActorCandidates(Civilization target, CrisisActorTag tag)
    {
        var explicitUnits = (activeCrisis?.crisisActorUnits ?? Array.Empty<CombatUnitData>()).Where(u => u != null).ToList();
        if (explicitUnits.Count > 0 || tag == CrisisActorTag.Predator) return explicitUnits;
        int age = (int)(target != null ? target.GetCurrentAge() : TechAge.PaleolithicAge) + (tag == CrisisActorTag.Alien ? 1 : 0);
        var byAge = ResourceCache.GetAllCombatUnits().Where(u => u != null && !u.requiresAirport && !u.requiresSpaceport && IsFootSoldier(u.unitType))
            .GroupBy(u => u.requiredTechs == null ? 0 : u.requiredTechs.Where(t => t != null).Select(t => (int)t.techAge).DefaultIfEmpty(0).Max())
            .Where(g => g.Key <= age).OrderByDescending(g => g.Key).FirstOrDefault();
        return byAge != null ? byAge.ToList() : new List<CombatUnitData>();
    }

    private static bool IsFootSoldier(CombatCategory category)
    {
        switch (category)
        {
            case CombatCategory.Spearman: case CombatCategory.Swordsman: case CombatCategory.Axeman: case CombatCategory.Clubman:
            case CombatCategory.Archer: case CombatCategory.Crossbowman: case CombatCategory.SpearThrower: case CombatCategory.Gunman:
            case CombatCategory.MachineGun: return true;
            default: return false;
        }
    }

    private CombatUnit SpawnActorNear(Civilization civ, CrisisActorTag tag, IList<CombatUnitData> choices, bool spawner)
    {
        if (ActiveContext == null || CountLiveActors(ActiveContext.spawnedActorIds) >= MaximumLiveActors) return null;
        var settlements = GetSettlements(civ);
        if (settlements.Count == 0) return null;
        if (choices == null || choices.Count == 0) choices = GetActorCandidates(civ, tag);
        if (choices.Count == 0)
        {
            Debug.LogError($"[CrisisManager] No suitable unit data for {tag} actors in '{activeCrisis.crisisName}'.");
            return null;
        }
        var home = settlements[UnityEngine.Random.Range(0, settlements.Count)];
        int tile = FindSpawnTile(home, spawner ? 5 : ActorSpawnMinDistance);
        if (tile < 0) return null;
        return SpawnActorAt(choices[UnityEngine.Random.Range(0, choices.Count)], home.Planet, tile, tag, spawner);
    }

    private CombatUnit SpawnActorAt(CombatUnitData data, int planet, int tile, CrisisActorTag tag, bool spawner)
    {
        CombatUnit unit;
        if (data.unitType == CombatCategory.Animal)
            unit = AnimalManager.Instance != null ? AnimalManager.Instance.SpawnAnimal(data, planet, tile) : null;
        else
        {
            var tiles = TileSystem.GetForPlanet(planet) ?? TileSystem.Instance;
            var prefab = data.GetPrefab();
            if (tiles == null || prefab == null) return null;
            var instance = Instantiate(prefab, tiles.GetTileSurfacePosition(tile), Quaternion.identity);
            var generator = GameManager.Instance != null ? GameManager.Instance.GetPlanetGenerator(planet) : null;
            if (generator != null) instance.transform.SetParent(generator.transform, true);
            unit = instance.GetComponent<CombatUnit>();
            if (unit == null) { Destroy(instance); return null; }
            unit.Initialize(data, null);
            unit.planetIndex = planet;
            unit.currentTileIndex = tile;
            unit.currentLayer = UnitLayerRules.GetSpawnTileLayerForUnit(unit, tiles.GetTileData(tile));
            unit.PositionUnitOnSurface(null, tile);
            unit.RegisterToRegistry();
            (TileOccupancyManager.GetForPlanet(planet) ?? TileOccupancyManager.Instance)?.SetOccupant(tile, instance, unit.currentLayer);
        }
        if (unit == null) return null;
        unit.crisisActorTags = tag;
        int id = unit.gameObject.GetRuntimeId();
        ActiveContext.spawnedActorIds.Add(id);
        if (spawner) ActiveContext.spawnerActorIds.Add(id);
        return unit;
    }

    /// <summary>Open land that can actually be walked to from the settlement.</summary>
    private static Dictionary<int, int> GetWalkableDistances(Settlement home, int maximumSteps)
    {
        var distances = new Dictionary<int, int> { { home.Tile, 0 } };
        var tiles = TileSystem.GetForPlanet(home.Planet) ?? TileSystem.Instance;
        if (tiles == null) return distances;
        var queue = new Queue<int>();
        queue.Enqueue(home.Tile);
        while (queue.Count > 0)
        {
            int current = queue.Dequeue();
            int next = distances[current] + 1;
            if (next > maximumSteps) continue;
            foreach (int neighbor in tiles.GetNeighbors(current))
            {
                if (distances.ContainsKey(neighbor)) continue;
                var tile = tiles.GetTileData(neighbor);
                if (tile == null || !tile.isLand || !tile.isPassable || tile.isMountain) continue;
                distances[neighbor] = next;
                queue.Enqueue(neighbor);
            }
        }
        return distances;
    }

    private static int FindSpawnTile(Settlement home, int minimumDistance)
    {
        var tiles = TileSystem.GetForPlanet(home.Planet) ?? TileSystem.Instance;
        var occupancy = TileOccupancyManager.GetForPlanet(home.Planet) ?? TileOccupancyManager.Instance;
        var open = GetWalkableDistances(home, SettlementRange).Where(p => p.Value >= 2 && !tiles.GetTileData(p.Key).HasCity &&
            (occupancy == null || occupancy.GetOccupantObject(p.Key, TileLayer.Surface) == null)).ToList();
        // A cramped island may have nothing far enough away; closer is better than an objective nobody can finish.
        var preferred = open.Where(p => p.Value >= minimumDistance).ToList();
        var pool = preferred.Count > 0 ? preferred : open;
        return pool.Count > 0 ? pool[UnityEngine.Random.Range(0, pool.Count)].Key : -1;
    }

    private static CombatUnit GetActor(int runtimeId)
    {
        var instance = UnitRegistry.GetObject(runtimeId);
        var unit = instance != null ? instance.GetComponent<CombatUnit>() : null;
        return unit != null && unit.currentHealth > 0 ? unit : null;
    }

    private static int CountLiveActors(List<int> ids) => ids == null ? 0 : ids.Count(id => GetActor(id) is CombatUnit unit && unit.owner == null);

    private void DefectRobots()
    {
        foreach (int civIndex in ActiveContext.targetCivilizationIndices)
        {
            var civ = GetCivByIndex(civIndex);
            var robots = civ?.combatUnits?.Where(u => u != null && u.currentHealth > 0 && u.data != null && !u.isStored && !u.IsTransported &&
                (u.data.unitType == CombatCategory.Robot || u.data.unitType == CombatCategory.Cyborg)).ToList();
            if (robots == null || robots.Count == 0) continue;
            // Three quarters turn, matching the share the uprising's missions ask the player to deal with.
            foreach (var robot in robots.Take(Mathf.CeilToInt(robots.Count * .75f)))
            {
                robot.crisisOriginalOwnerCivIndex = civIndex;
                robot.crisisActorTags = CrisisActorTag.RobotUprising;
                robot.AssignMilitaryFormation(Guid.NewGuid().ToString("N"), MilitaryFormationType.Army);
                robot.TransferOwnership(null);
                ActiveContext.spawnedActorIds.Add(robot.gameObject.GetRuntimeId());
            }
        }
    }

    // ─────────────────────────────────────────────
    //  Per-round upkeep
    // ─────────────────────────────────────────────

    private void TickCrisisActors(int round)
    {
        if (!IsCrisisUnderway) return;
        if (ActiveContext.spawnerActorIds.Count > 0 && (round - crisisActiveTurn) > 0 && (round - crisisActiveTurn) % SpawnerInterval == 0)
            foreach (int id in ActiveContext.spawnerActorIds.ToList())
            {
                var camp = GetActor(id);
                if (camp == null || CountLiveActors(ActiveContext.spawnedActorIds) >= MaximumLiveActors) continue;
                int tile = FindSpawnTile(new Settlement(camp.planetIndex, camp.currentTileIndex), 2);
                if (tile >= 0) SpawnActorAt(camp.data, camp.planetIndex, tile, camp.crisisActorTags, false);
            }
        foreach (var mission in activeMissions.ToList())
        {
            var civ = GetCivByIndex(mission.Key);
            if (civ == null) continue;
            SupplyKillTargets(civ, mission.Value, 1);
            if (!civ.isPlayerControlled && civ != CivilizationManager.Instance?.playerCiv)
            {
                RepairForAi(civ, mission.Value);
                ExecuteAiCrisisAction(civ);
            }
        }
    }

    /// <summary>
    /// Oaths and crisis hunts only make sense when their prey exists. Tops up reachable targets near the
    /// civilization, never beyond what its unfinished objective still needs.
    /// </summary>
    private void SupplyKillTargets(Civilization civ, MissionState state, int maximumSpawns)
    {
        var settlements = GetSettlements(civ);
        if (settlements.Count == 0) return;
        foreach (int idx in GetTrackedObjectives(state))
        {
            var objective = state.mission.objectives[idx];
            bool animals = objective.type == MissionData.ObjectiveType.DefeatAnimals;
            if (!animals && objective.type != MissionData.ObjectiveType.DefeatCrisisUnits) continue;
            var tag = GetActorTag(activeCrisis);
            if (!animals && (tag == CrisisActorTag.None || tag == CrisisActorTag.Alien || tag == CrisisActorTag.Mutant || tag == CrisisActorTag.RobotUprising)) continue;
            var choices = new List<CombatUnitData>();
            if (objective.specificUnit != null) choices.Add(objective.specificUnit);
            else if (objective.specificUnits != null) choices.AddRange(objective.specificUnits.Where(u => u != null));
            else if (animals)
                choices.AddRange(AnimalManager.Instance?.SpawnRules?.Where(rule => rule?.unitData != null &&
                    rule.unitData.unitType == CombatCategory.Animal && MatchesFilter(objective, rule.unitData))
                    .Select(rule => rule.unitData) ?? Enumerable.Empty<CombatUnitData>());
            if (animals && choices.Count == 0) continue;

            int remaining = Mathf.Max(0, state.resolvedTargets[idx] - state.objectiveProgress[idx]);
            int reachable = CountReachableTargets(settlements, objective, animals ? CrisisActorTag.None : tag, choices, animalsOnly: animals);
            int wanted = Mathf.Min(maximumSpawns, Mathf.Min(remaining, 3) - reachable);
            for (int i = 0; i < wanted; i++)
            {
                if (!animals) { SpawnActorNear(civ, tag, choices, false); continue; }
                var home = settlements[i % settlements.Count];
                TrySpawnMissionAnimal(choices[UnityEngine.Random.Range(0, choices.Count)], objective, home);
            }
        }
    }

    private int CountReachableTargets(List<Settlement> settlements, MissionData.Objective objective, CrisisActorTag tag,
        List<CombatUnitData> choices, bool animalsOnly = false)
    {
        var walkable = settlements.Select(home => (home, tiles: GetWalkableDistances(home, SettlementRange + 2))).ToList();
        return UnitRegistry.GetCombatUnits().Count(unit => unit != null && unit.owner == null && unit.currentHealth > 0 && unit.data != null &&
            (!animalsOnly || unit.data.unitType == CombatCategory.Animal) &&
            (tag == CrisisActorTag.None || (unit.crisisActorTags & tag) != 0) && (choices.Count == 0 || choices.Contains(unit.data)) &&
            MatchesFilter(objective, unit) &&
            MatchesBiomeFilter(objective, unit.planetIndex, unit.currentTileIndex) &&
            walkable.Any(area => area.home.Planet == unit.planetIndex && area.tiles.ContainsKey(unit.currentTileIndex)));
    }

    private static bool MatchesBiomeFilter(MissionData.Objective objective, int planetIndex, int tileIndex)
    {
        if (objective?.biomeFilter == null || objective.biomeFilter.Length == 0) return true;
        var tiles = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        var tile = tiles != null ? tiles.GetTileData(tileIndex) : null;
        return tile != null && objective.biomeFilter.Contains(tile.biome);
    }

    // The AI has no reason of its own to send Workers at crisis damage, so an accepted repair mission does it here.
    private void RepairForAi(Civilization civ, MissionState state)
    {
        if (IsTracking(state, MissionData.ObjectiveType.RestoreDisabledBuildings))
            foreach (var city in civ.cities ?? new List<City>())
                if (city?.builtBuildings != null)
                    for (int i = 0; i < city.builtBuildings.Count; i++) city.StartBuildingRepair(i);
        if (!IsTracking(state, MissionData.ObjectiveType.RepairImprovements) || civ.workerUnits == null || !civ.workerUnits.Any(w => w != null)) return;
        int civIndex = GetCivIndex(civ);
        foreach (var record in ActiveContext.infrastructureStates)
        {
            if (record.state == ImprovementManager.CrisisImprovementState.Healthy || !string.IsNullOrEmpty(record.buildingName)) continue;
            var tiles = TileSystem.GetForPlanet(record.planetIndex) ?? TileSystem.Instance;
            if (GetCivIndex(tiles?.GetTileData(record.tileIndex)?.owner) != civIndex) continue;
            if (ImprovementManager.Instance != null && ImprovementManager.Instance.StartRepairJob(record.tileIndex, civ, record.planetIndex)) return;
        }
    }

    /// <summary>True while the civilization has an unfinished objective of this type.</summary>
    public bool IsPursuing(Civilization civ, MissionData.ObjectiveType type) =>
        activeCrisis != null && activeMissions.TryGetValue(GetCivIndex(civ), out var state) && IsTracking(state, type);

    /// <summary>A long winter is running or already foretold, so the AI should prepare instead of expanding.</summary>
    public bool IsWinterCrisisLooming => activeCrisis?.worldOverrides != null &&
        activeCrisis.worldOverrides.Any(o => o != null && o.type == CrisisData.WorldOverrideType.ForceWinter && o.value > 0f);

    /// <summary>True when killing this unit advances the civilization's accepted mission. The AI hunts these first.</summary>
    public bool IsMissionTarget(Civilization civ, BaseUnit target)
    {
        if (!IsCrisisUnderway || target is not CombatUnit unit || unit.data == null || unit.owner != null ||
            !activeMissions.TryGetValue(GetCivIndex(civ), out var state)) return false;
        bool animal = unit.data.unitType == CombatCategory.Animal;
        foreach (int idx in GetTrackedObjectives(state))
        {
            var objective = state.mission.objectives[idx];
            if (animal && (objective.type == MissionData.ObjectiveType.DefeatAnimals ||
                           objective.type == MissionData.ObjectiveType.HuntOrForage ||
                           (objective.type == MissionData.ObjectiveType.GatherHuntingFood && unit.data.foodOnKill > 0)) &&
                MatchesFilter(objective, unit)) return true;
            if (!animal && objective.type == MissionData.ObjectiveType.DefeatUnits && MatchesFilter(objective, unit)) return true;
            if (objective.type == MissionData.ObjectiveType.DefeatCrisisUnits && unit.crisisActorTags != CrisisActorTag.None &&
                MatchesFilter(objective, unit)) return true;
            if (objective.type == MissionData.ObjectiveType.DestroyCrisisSpawners &&
                ActiveContext.spawnerActorIds.Contains(unit.gameObject.GetRuntimeId()) && MatchesFilter(objective, unit)) return true;
        }
        return false;
    }

    /// <summary>Called by the neutral turn after wildlife has moved.</summary>
    public void ProcessCrisisActorTurns()
    {
        if (!IsCrisisUnderway || AnimalManager.Instance == null) return;
        foreach (int id in ActiveContext.spawnedActorIds.ToList())
        {
            var actor = GetActor(id);
            // Predators already hunt with the rest of the wildlife, and a raider camp guards its ground.
            if (actor == null || actor.owner != null || actor.data == null || actor.data.unitType == CombatCategory.Animal ||
                ActiveContext.spawnerActorIds.Contains(id)) continue;
            AnimalManager.Instance.ProcessHostileActorTurn(actor, ActorSearchRange, FindNearestTargetSettlement(actor));
            PillageTile(actor);
        }
    }

    private int FindNearestTargetSettlement(CombatUnit actor)
    {
        var tiles = TileSystem.GetForPlanet(actor.planetIndex) ?? TileSystem.Instance;
        if (tiles == null) return -1;
        return ActiveContext.targetCivilizationIndices.Select(GetCivByIndex).Where(c => c != null && !IsAlienSettledWith(c))
            .SelectMany(GetSettlements).Where(s => s.Planet == actor.planetIndex)
            .Select(s => (s.Tile, distance: tiles.GetTileDistance(actor.currentTileIndex, s.Tile))).Where(s => s.distance >= 0)
            .OrderBy(s => s.distance).Select(s => s.Tile).DefaultIfEmpty(-1).First();
    }

    private void PillageTile(CombatUnit actor)
    {
        if (actor == null || actor.isMoving || ImprovementManager.Instance == null) return;
        var tiles = TileSystem.GetForPlanet(actor.planetIndex) ?? TileSystem.Instance;
        var tile = tiles?.GetTileData(actor.currentTileIndex);
        var victim = tile?.improvementOwner;
        if (tile?.improvement == null || victim == null || tile.improvement.isTrap || tile.isDisasterDamaged ||
            !ActiveContext.targetCivilizationIndices.Contains(GetCivIndex(victim))) return;
        ImprovementManager.Instance.SetCrisisState(actor.planetIndex, actor.currentTileIndex, ImprovementManager.CrisisImprovementState.Disabled);
        ActiveContext.infrastructureStates.Add(new CrisisInfrastructureRecord
        {
            planetIndex = actor.planetIndex, tileIndex = actor.currentTileIndex, civilizationIndex = GetCivIndex(victim),
            state = ImprovementManager.CrisisImprovementState.Disabled
        });
        RecordAttributedLoss(victim, CrisisAttributedLoss.LossKind.Improvement, actor, 1);
    }

    /// <summary>Raiders and rebels melt away with the crisis; surviving predators simply rejoin the wildlife.</summary>
    private void RetireCrisisActors()
    {
        if (ActiveContext?.spawnedActorIds == null) return;
        foreach (int id in ActiveContext.spawnedActorIds.ToList())
        {
            var actor = GetActor(id);
            if (actor == null || actor.owner != null) continue;
            if (actor.data != null && actor.data.unitType == CombatCategory.Animal) { actor.crisisActorTags = CrisisActorTag.None; continue; }
            (TileOccupancyManager.GetForPlanet(actor.planetIndex) ?? TileOccupancyManager.Instance)
                ?.ClearOccupantById(actor.currentTileIndex, actor.currentLayer, id);
            Destroy(actor.gameObject);
        }
        ActiveContext.spawnedActorIds.Clear();
        ActiveContext.spawnerActorIds.Clear();
    }

    // ─────────────────────────────────────────────
    //  Save / load
    // ─────────────────────────────────────────────

    private List<CrisisActorSaveData> ExportCrisisActors()
    {
        var result = new List<CrisisActorSaveData>();
        if (ActiveContext?.spawnedActorIds == null) return result;
        foreach (int id in ActiveContext.spawnedActorIds)
        {
            var actor = GetActor(id);
            if (actor?.data == null || actor.owner != null) continue; // integrated units are saved with their new owner
            result.Add(new CrisisActorSaveData
            {
                unitName = actor.data.unitName, unitStableId = actor.data.stableId, persistentId = actor.PersistentId,
                planetIndex = actor.planetIndex, tileIndex = actor.currentTileIndex,
                health = actor.currentHealth, tags = actor.crisisActorTags, originalOwnerIndex = actor.crisisOriginalOwnerCivIndex,
                isSpawner = ActiveContext.spawnerActorIds.Contains(id)
            });
        }
        return result;
    }

    /// <summary>Runtime ids change on load, so the saved lists are rebuilt from recreated and integrated units.</summary>
    private void RestoreCrisisActors(List<CrisisActorSaveData> saved)
    {
        ActiveContext.spawnedActorIds.Clear();
        ActiveContext.spawnerActorIds.Clear();
        ActiveContext.integratedActorIds.Clear();
        foreach (var civ in CivilizationManager.Instance?.GetAllCivs() ?? new List<Civilization>())
            foreach (var unit in civ?.combatUnits ?? new List<CombatUnit>())
                if (unit != null && unit.crisisActorTags != CrisisActorTag.None)
                {
                    ActiveContext.spawnedActorIds.Add(unit.gameObject.GetRuntimeId());
                    ActiveContext.integratedActorIds.Add(unit.gameObject.GetRuntimeId());
                }
        if (saved == null || saved.Count == 0) return;
        var lookup = new Dictionary<string, CombatUnitData>();
        var stableLookup = new Dictionary<string, CombatUnitData>();
        foreach (var data in ResourceCache.GetAllCombatUnits())
        {
            if (data == null) continue;
            if (!string.IsNullOrEmpty(data.unitName)) lookup[data.unitName] = data;
            if (!string.IsNullOrEmpty(data.stableId)) stableLookup[data.stableId] = data;
        }
        foreach (var entry in saved)
        {
            CombatUnitData data = null;
            if (entry != null && !string.IsNullOrEmpty(entry.unitStableId))
            {
                stableLookup.TryGetValue(entry.unitStableId, out data);
                if (data == null)
                    Debug.LogWarning($"[CrisisManager] Unknown crisis unit ID '{entry.unitStableId}'; trying its saved name.");
            }
            if (entry != null && data == null)
                lookup.TryGetValue(entry.unitName ?? string.Empty, out data);
            if (data == null)
            {
                Debug.LogWarning($"[CrisisManager] Skipped a saved crisis unit with unknown data '{entry?.unitName}'.");
                continue;
            }
            var actor = SpawnActorAt(data, entry.planetIndex, entry.tileIndex, entry.tags, entry.isSpawner);
            if (actor == null)
            {
                Debug.LogWarning($"[CrisisManager] Could not restore crisis unit '{entry.unitName}' at planet {entry.planetIndex}, tile {entry.tileIndex}.");
                continue;
            }
            actor.RestorePersistentId(entry.persistentId);
            actor.crisisOriginalOwnerCivIndex = entry.originalOwnerIndex;
            actor.ApplyBattleHealth(entry.health);
        }
    }
}
