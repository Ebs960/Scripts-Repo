using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class BandCrisisMissionTests
{
    private const int Planet = 987656;
    private const string Root = "Assets/Scripts Repo/";
    private readonly List<Object> objects = new List<Object>();
    private HexTileData[] land;
    private TileSystem tiles;
    private ClimateManager climate, previousClimate;
    private CrisisManager crisis, previousCrisis;
    private AnimalManager previousAnimalManager;
    private Civilization owner;
    private Band band;
    private BandData data;

    private static void Set(object target, string name, object value)
    {
        for (var type = target.GetType(); type != null; type = type.BaseType)
        {
            var field = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (field == null) continue;
            field.SetValue(target, value);
            return;
        }
        Assert.Fail($"{target.GetType().Name} has no field {name}");
    }

    private static T Get<T>(object target, string name) => (T)target.GetType()
        .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);

    private static void SetInstance<T>(T value) => typeof(T).GetField("<Instance>k__BackingField",
        BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, value);

    private static Dictionary<int, TileSystem> TileRegistry => (Dictionary<int, TileSystem>)typeof(TileSystem)
        .GetField("_byPlanetIndex", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);

    private T Asset<T>() where T : ScriptableObject
    {
        var asset = ScriptableObject.CreateInstance<T>();
        objects.Add(asset);
        return asset;
    }

    private T Host<T>(string name, bool active = true) where T : Component
    {
        var host = new GameObject(name);
        objects.Add(host);
        host.SetActive(active);
        return host.AddComponent<T>();
    }

    [SetUp]
    public void SetUp()
    {
        previousClimate = ClimateManager.Instance;
        previousCrisis = CrisisManager.Instance;
        previousAnimalManager = AnimalManager.Instance;
        SetInstance<AnimalManager>(null);

        tiles = Host<TileSystem>("Mission test tiles", false);
        tiles.planetIndex = Planet;
        tiles.isReady = true;
        land = new[]
        {
            new HexTileData { biome = Biome.Plains, isLand = true, isPassable = true },
            new HexTileData { biome = Biome.Plains, isLand = true, isPassable = true },
            new HexTileData { biome = Biome.Plains, isLand = true, isPassable = true },
            new HexTileData { biome = Biome.Plains, isLand = true, isPassable = true },
        };
        Set(tiles, "tiles", land);
        Set(tiles, "neighbors", new[] { new[] { 1 }, new[] { 0, 2 }, new[] { 1, 3 }, new[] { 2 } });
        TileRegistry.Add(Planet, tiles);

        climate = Host<ClimateManager>("Mission test climate", false);
        SetInstance(climate);
        SetSeason(Season.Spring);
        crisis = Host<CrisisManager>("Mission test crisis", false);
        crisis.enableCrisisDebugLogging = false;
        SetInstance(crisis);

        owner = Host<Civilization>("Mission test owner", false);
        owner.food = 100;
        typeof(Civilization).GetProperty(nameof(Civilization.MapActorSlot)).SetValue(owner, 77);

        data = Asset<BandData>();
        data.startingPopulation = 25;
        data.baseFoodConsumptionPerTurn = 2;
        data.encampedYields.production = 1;
        data.positiveFoodSurplusGrowthBonus = 0;
        data.starvationGraceTurns = 0;
        data.collapseAfterStarvationTurns = 9;
        data.campfireStructure = Asset<BandStructureData>();
        data.campfireStructure.winterAttritionResistance = 2;
        band = Host<Band>("Mission test band");
        Set(band, "data", data);
        Set(band, "owner", owner);
        Set(band, "population", 25);
        Set(band, "planetIndex", Planet);
        Set(band, "currentTileIndex", 0);
        Set(band, "currentMovePoints", 3);
        Set(band, "state", BandState.Encamped);
        owner.bands.Add(band);
    }

    [TearDown]
    public void TearDown()
    {
        typeof(CrisisManager).GetMethod("UnsubscribeFromBandEvents", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(crisis, null);
        for (int i = objects.Count - 1; i >= 0; i--)
            if (objects[i] != null) Object.DestroyImmediate(objects[i]);
        objects.Clear();
        TileRegistry.Remove(Planet);
        SetInstance(previousClimate);
        SetInstance(previousCrisis);
        SetInstance(previousAnimalManager);
    }

    private void SetSeason(Season season) => Get<Dictionary<int, Season>>(climate, "planetSeasons")[Planet] = season;

    [Test]
    public void RegistrationAssignsSlotsToExistingCivilizationsAndEnablesMissionChoices()
    {
        var manager = Host<CivilizationManager>("Civilization registry", false);
        var first = Host<Civilization>("Previously listed civilization", false);
        var second = Host<Civilization>("New civilization", false);
        Get<List<Civilization>>(manager, "civs").Add(first);
        var capacities = new List<int>();
        manager.OnCivilizationRegistryChanged += capacities.Add;
        var mission = Asset<MissionData>();
        var selectionCrisis = Asset<CrisisData>();
        selectionCrisis.crisisMissions = new List<MissionData> { mission };

        Assert.That(crisis.GetAvailableMissions(first, selectionCrisis), Is.Empty);
        manager.RegisterCiv(first);
        manager.RegisterCiv(first);
        manager.RegisterCiv(second);

        Assert.That(first.MapActorSlot, Is.EqualTo(0));
        Assert.That(second.MapActorSlot, Is.EqualTo(1));
        Assert.That(manager.GetAllCivs().Count, Is.EqualTo(2));
        Assert.That(capacities, Is.EqualTo(new[] { 1, 2 }));
        Assert.That(crisis.GetAvailableMissions(first, selectionCrisis).Contains(mission), Is.True);
    }

    [Test]
    public void LongColdMissionChoicesRequireReachableWildlifeAndFeasibleBuildsAndTurns()
    {
        var spear = Load<MissionData>("Missions/Ice Age/Missions/Oath of the Spear.asset");
        var hearth = Load<MissionData>("Missions/Ice Age/Missions/Oath of the Hearth.asset");
        var steadfastness = Load<MissionData>("Missions/Ice Age/Missions/Oath of Steadfastness.asset");
        var cold = Asset<CrisisData>();
        cold.crisisName = "The Long Cold";
        cold.durationTurns = 13;
        cold.crisisMissions = new List<MissionData> { spear, hearth, steadfastness };
        Set(crisis, "activeCrisis", cold);
        Set(crisis, "currentPhase", CrisisData.CrisisPhase.Active);
        Set(crisis, "crisisActiveTurn", GameManager.Instance != null ? GameManager.Instance.currentTurn : 0);

        Assert.That(crisis.GetAvailableMissions(owner).Contains(spear), Is.False);
        Assert.That(crisis.GetAvailableMissions(owner).Contains(hearth), Is.True);
        Assert.That(crisis.GetAvailableMissions(owner).Contains(steadfastness), Is.False);

        var mammoth = Load<CombatUnitData>("Units/Animals/Mammoth.asset");
        var animals = Host<AnimalManager>("Long Cold mission animals", false);
        SetInstance(animals);
        animals.spawnRules = new[]
        {
            new AnimalManager.AnimalSpawnRule
            {
                unitData = mammoth,
                maxCount = 2,
                allowedBiomes = new[] { Biome.Plains },
            }
        };
        Assert.That(crisis.GetAvailableMissions(owner).Contains(spear), Is.True);
        animals.spawnRules[0].maxCount = 1;
        Assert.That(crisis.GetAvailableMissions(owner).Contains(spear), Is.False);
        animals.spawnRules[0].maxCount = 2;
        animals.spawnRules[0].earliestSpawnTurn = (GameManager.Instance != null ? GameManager.Instance.currentTurn : 0) + 1;
        Assert.That(crisis.GetAvailableMissions(owner).Contains(spear), Is.False);
        animals.spawnRules[0].earliestSpawnTurn = 0;

        data.fireTechnology = Asset<TechData>();
        owner.researchedTechs.Add(data.fireTechnology);
        var shelter = Asset<BandStructureData>();
        shelter.isShelterStructure = true;
        shelter.productionCost = 1;
        data.allowedStructures.Add(shelter);
        Assert.That(crisis.GetAvailableMissions(owner).Contains(steadfastness), Is.True);

        cold.durationTurns = 6;
        Assert.That(crisis.GetAvailableMissions(owner).Contains(hearth), Is.False);
        Assert.That(crisis.GetAvailableMissions(owner).Contains(steadfastness), Is.False);
    }

    [Test]
    public void MissionProgressChangedFiresForObjectiveEventsAndTurnPolling()
    {
        var mission = Asset<MissionData>();
        mission.simultaneousObjectives = true;
        mission.objectives.Add(new MissionData.Objective
        {
            type = MissionData.ObjectiveType.DefeatAnimals,
            targetValue = 2,
        });
        mission.objectives.Add(new MissionData.Objective
        {
            type = MissionData.ObjectiveType.SurviveTurns,
            targetValue = 5,
        });
        var state = Begin(mission);
        int changes = 0;
        crisis.OnMissionProgressChanged += (civ, changedMission) => changes++;

        crisis.AddProgress(owner, MissionData.ObjectiveType.DefeatAnimals);
        Poll(state, 1);

        Assert.That(changes, Is.EqualTo(2));
    }

    private BandStructureData Build(System.Action<BandStructureData> configure)
    {
        var structure = Asset<BandStructureData>();
        configure(structure);
        Set(band, "builtStructures", new List<BandStructureData>(band.BuiltStructures) { structure });
        return structure;
    }

    private CrisisManager.MissionState Begin(MissionData mission)
    {
        var active = Asset<CrisisData>();
        active.crisisName = "Test cold";
        active.crisisMissions = new List<MissionData> { mission };
        Set(crisis, "activeCrisis", active);
        Set(crisis, "currentPhase", CrisisData.CrisisPhase.Active);
        var context = new CrisisRuntimeContext();
        context.targetCivilizationIndices.Add(owner.MapActorSlot);
        context.baselines.Add(new CrisisBaselineSnapshot { civilizationIndex = owner.MapActorSlot, people = 25 });
        typeof(CrisisManager).GetProperty(nameof(CrisisManager.ActiveContext)).SetValue(crisis, context);
        var state = new CrisisManager.MissionState
        {
            mission = mission,
            objectiveProgress = new int[mission.objectives.Count],
            objectiveCompleted = new bool[mission.objectives.Count],
            resolvedTargets = mission.objectives.Select(o => o.targetValue).ToArray(),
            consecutiveTurnProgress = new int[mission.objectives.Count],
        };
        ActiveMissions[owner.MapActorSlot] = state;
        typeof(CrisisManager).GetMethod("TrySubscribeToBandEvents", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(crisis, null);
        return state;
    }

    private Dictionary<int, CrisisManager.MissionState> ActiveMissions =>
        Get<Dictionary<int, CrisisManager.MissionState>>(crisis, "activeMissions");

    private void Poll(CrisisManager.MissionState state, int round) => typeof(CrisisManager)
        .GetMethod("PollTurnObjectives", BindingFlags.Instance | BindingFlags.NonPublic)
        .Invoke(crisis, new object[] { owner, owner.MapActorSlot, state, round, true });

    private static T Load<T>(string path) where T : Object
    {
        var asset = AssetDatabase.LoadAssetAtPath<T>(Root + path);
        Assert.That(asset, Is.Not.Null, path);
        return asset;
    }

    [Test]
    public void SteadfastnessNeedsFireAndShelterAndPackingRestartsTheStreak()
    {
        data.fireTechnology = Asset<TechData>();
        owner.researchedTechs.Add(data.fireTechnology);
        var state = Begin(Load<MissionData>("Missions/Ice Age/Missions/Oath of Steadfastness.asset"));
        Poll(state, 1);
        Assert.That(crisis.GetObjectiveProgress(state, 0), Is.Zero);

        Set(band, "builtStructures", new List<BandStructureData> { data.campfireStructure });
        Build(x => x.isShelterStructure = true);
        for (int round = 2; round <= 8; round++) Poll(state, round);
        Assert.That(crisis.GetObjectiveProgress(state, 0), Is.EqualTo(7));
        Assert.That(crisis.GetObjectiveTarget(state, 0), Is.EqualTo(8));

        Assert.That(band.Pack(), Is.True);
        Assert.That(band.Encamp(), Is.True);
        Assert.That(crisis.GetObjectiveProgress(state, 0), Is.Zero);
        Assert.That(ActiveMissions, Does.ContainKey(owner.MapActorSlot));
        for (int round = 9; round <= 16; round++) Poll(state, round);
        Assert.That(ActiveMissions, Does.Not.ContainKey(owner.MapActorSlot));
    }

    [Test]
    public void ProtectedEncampmentCountsOnlyOncePerRoundIncludingFinalEvaluation()
    {
        data.fireTechnology = Asset<TechData>();
        owner.researchedTechs.Add(data.fireTechnology);
        Set(band, "builtStructures", new List<BandStructureData> { data.campfireStructure });
        Build(x => x.isShelterStructure = true);
        var state = Begin(Load<MissionData>("Missions/Ice Age/Missions/Oath of Steadfastness.asset"));
        Poll(state, 1);
        Poll(state, 1);
        typeof(CrisisManager).GetMethod("PollTurnObjectives", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(crisis, new object[] { owner, owner.MapActorSlot, state, 1, false });
        Assert.That(crisis.GetObjectiveProgress(state, 0), Is.EqualTo(1));
        Poll(state, 2);
        Assert.That(crisis.GetObjectiveProgress(state, 0), Is.EqualTo(2));
    }

    [Test]
    public void SpearOathTracksMammothsAndFoodAtTheSameTime()
    {
        var mammoth = Load<CombatUnitData>("Units/Animals/Mammoth.asset");
        var deer = Load<CombatUnitData>("Units/Animals/Deer.asset");
        var state = Begin(Load<MissionData>("Missions/Ice Age/Missions/Oath of the Spear.asset"));

        crisis.AddProgress(owner, MissionData.ObjectiveType.GatherHuntingFood, 40, deer);
        crisis.AddProgress(owner, MissionData.ObjectiveType.DefeatAnimals, 1, deer);
        Assert.That(state.objectiveCompleted, Is.EqualTo(new[] { false, true }));
        crisis.AddProgress(owner, MissionData.ObjectiveType.DefeatAnimals, 1, mammoth);
        Assert.That(ActiveMissions, Does.ContainKey(owner.MapActorSlot));
        crisis.AddProgress(owner, MissionData.ObjectiveType.DefeatAnimals, 1, mammoth);
        Assert.That(ActiveMissions, Does.Not.ContainKey(owner.MapActorSlot));
    }

    [Test]
    public void OwnerlessCrisisAttackerAttributesWorkerLoss()
    {
        var mission = Asset<MissionData>();
        mission.objectives.Add(new MissionData.Objective { type = MissionData.ObjectiveType.SurviveTurns, targetValue = 99 });
        Begin(mission);
        var attacker = Host<CombatUnit>("Ownerless crisis attacker", false);
        attacker.crisisActorTags = CrisisActorTag.Predator;
        var victim = Host<WorkerUnit>("Crisis worker casualty", false);
        typeof(BaseUnit).GetProperty(nameof(BaseUnit.owner)).SetValue(victim, owner);
        var args = new GameEventManager.CombatEventArgs();
        args.Setup(attacker, victim, 10, isLethal: true);
        typeof(CrisisManager).GetMethod("HandleUnitKilled", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(crisis, new object[] { args });
        Assert.That(crisis.ActiveContext.attributedLosses, Has.Count.EqualTo(1));
        Assert.That(crisis.ActiveContext.attributedLosses[0].kind, Is.EqualTo(CrisisAttributedLoss.LossKind.Worker));
        Assert.That(crisis.ActiveContext.attributedLosses[0].sourceTags, Is.EqualTo(CrisisActorTag.Predator));
    }

    [Test]
    public void AnimalKillsRespectCrisisActorTagFilters()
    {
        var mission = Asset<MissionData>();
        mission.objectives.Add(new MissionData.Objective
        {
            type = MissionData.ObjectiveType.DefeatAnimals, targetValue = 2,
            useCrisisActorTagFilter = true, targetCrisisActorTags = CrisisActorTag.Predator
        });
        var state = Begin(mission);
        var attacker = Host<CombatUnit>("Animal hunter", false);
        typeof(BaseUnit).GetProperty(nameof(BaseUnit.owner)).SetValue(attacker, owner);
        var animal = Host<CombatUnit>("Target animal", false);
        var animalData = Asset<CombatUnitData>();
        animalData.unitType = CombatCategory.Animal;
        typeof(CombatUnit).GetProperty(nameof(CombatUnit.data)).SetValue(animal, animalData);
        var args = new GameEventManager.CombatEventArgs();
        args.Setup(attacker, animal, 10, isLethal: true);
        var handler = typeof(CrisisManager).GetMethod("HandleUnitKilled", BindingFlags.Instance | BindingFlags.NonPublic);
        handler.Invoke(crisis, new object[] { args });
        Assert.That(state.objectiveProgress[0], Is.Zero);
        animal.crisisActorTags = CrisisActorTag.Predator;
        handler.Invoke(crisis, new object[] { args });
        Assert.That(state.objectiveProgress[0], Is.EqualTo(1));
    }

    [Test]
    public void AiAnimalTargetingUsesTheSameCrisisTagFilterAsKillProgress()
    {
        var mission = Asset<MissionData>();
        mission.objectives.Add(new MissionData.Objective
        {
            type = MissionData.ObjectiveType.DefeatAnimals, targetValue = 2,
            useCrisisActorTagFilter = true, targetCrisisActorTags = CrisisActorTag.Predator
        });
        Begin(mission);
        var animal = Host<CombatUnit>("Filtered mission target", false);
        var animalData = Asset<CombatUnitData>();
        animalData.unitType = CombatCategory.Animal;
        typeof(CombatUnit).GetProperty(nameof(CombatUnit.data)).SetValue(animal, animalData);

        Assert.That(crisis.IsMissionTarget(owner, animal), Is.False);
        animal.crisisActorTags = CrisisActorTag.Predator;
        Assert.That(crisis.IsMissionTarget(owner, animal), Is.True);
    }

    [Test]
    public void AiAttacksRatherThanCapturesMissionPreyEvenWithEnoughFood()
    {
        var mission = Asset<MissionData>();
        mission.objectives.Add(new MissionData.Objective
        {
            type = MissionData.ObjectiveType.DefeatAnimals, targetValue = 2,
            useCrisisActorTagFilter = true, targetCrisisActorTags = CrisisActorTag.Predator
        });
        Begin(mission);
        var hunter = Host<CombatUnit>("Mission hunter", false);
        var hunterData = Asset<CombatUnitData>();
        hunterData.baseRange = 1;
        typeof(CombatUnit).GetProperty(nameof(CombatUnit.data)).SetValue(hunter, hunterData);
        typeof(BaseUnit).GetProperty(nameof(BaseUnit.owner)).SetValue(hunter, owner);
        hunter.planetIndex = Planet;
        hunter.currentTileIndex = 0;
        var animal = Host<CombatUnit>("Mission prey", false);
        var animalData = Asset<CombatUnitData>();
        animalData.unitType = CombatCategory.Animal;
        animalData.captureable = true;
        typeof(CombatUnit).GetProperty(nameof(CombatUnit.data)).SetValue(animal, animalData);
        animal.planetIndex = Planet;
        animal.currentTileIndex = 1;
        animal.crisisActorTags = CrisisActorTag.Predator;
        var context = new AIContext();
        context.AnimalsByPlanet[Planet] = new List<CombatUnit> { animal };
        var previousAnimals = AnimalManager.Instance;
        var manager = Host<AnimalManager>("Mission animals", false);
        SetInstance(manager);
        try
        {
            var commands = new List<AICommand>();
            typeof(TacticalEvaluator).GetMethod("GenerateAttacks", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { hunter, owner, new DangerMap(), commands, false, context, new CandidateGenerationBudget(64, 0) });
            Assert.That(commands.Any(command => command is AIAttackCommand attack && attack.target == animal), Is.True);
            Assert.That(commands.Any(command => command is AICaptureCommand), Is.False);
        }
        finally
        {
            SetInstance(previousAnimals);
        }
    }

    [Test]
    public void AiIdentifiesCrisisSpawnerAsMissionTarget()
    {
        var mission = Asset<MissionData>();
        mission.objectives.Add(new MissionData.Objective
        {
            type = MissionData.ObjectiveType.DestroyCrisisSpawners, targetValue = 1
        });
        Begin(mission);
        var actor = Host<CombatUnit>("Mission spawner", false);
        var actorData = Asset<CombatUnitData>();
        actorData.unitType = CombatCategory.Spearman;
        typeof(CombatUnit).GetProperty(nameof(CombatUnit.data)).SetValue(actor, actorData);
        Assert.That(crisis.IsMissionTarget(owner, actor), Is.False);
        crisis.ActiveContext.spawnerActorIds.Add(actor.gameObject.GetRuntimeId());
        Assert.That(crisis.IsMissionTarget(owner, actor), Is.True);
    }

    [Test]
    public void AiPrioritizesItsCrisisProjectWithoutDiscardingExistingProduction()
    {
        var project = Asset<CrisisProjectData>();
        project.projectName = "Emergency project";
        project.productionCost = 8;
        var mission = Asset<MissionData>();
        mission.objectives.Add(new MissionData.Objective
        {
            type = MissionData.ObjectiveType.CompleteCrisisProject, specificProject = project, targetValue = 1
        });
        Begin(mission);
        Get<CrisisData>(crisis, "activeCrisis").crisisProjects = new[] { project };
        var city = Host<City>("Project test city", false);
        city.owner = owner;
        owner.cities.Add(city);
        var building = Asset<BuildingData>();
        var existing = new City.ProdEntry(building, 10, 0, null, null, false, false, City.ProdEntry.Type.Building);
        city.productionQueue.Add(existing);

        var queueProject = typeof(CrisisManager).GetMethod("QueueAiMissionProject", BindingFlags.Instance | BindingFlags.NonPublic);
        queueProject.Invoke(crisis, new object[] { owner, project });
        queueProject.Invoke(crisis, new object[] { owner, project });
        Assert.That(city.productionQueue, Has.Count.EqualTo(2));
        Assert.That(city.productionQueue[0].data, Is.SameAs(project));
        Assert.That(city.productionQueue[1], Is.SameAs(existing));
    }

    [Test]
    public void CrisisProjectMissionRequiresAnOwnedCity()
    {
        var project = Asset<CrisisProjectData>();
        var mission = Asset<MissionData>();
        mission.objectives.Add(new MissionData.Objective
        {
            type = MissionData.ObjectiveType.CompleteCrisisProject, specificProject = project
        });
        Begin(mission);
        Get<CrisisData>(crisis, "activeCrisis").crisisProjects = new[] { project };
        var hasBasis = typeof(CrisisManager).GetMethod("HasObjectiveBasis", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That((bool)hasBasis.Invoke(crisis, new object[] { mission, owner }), Is.False);
        var city = Host<City>("Project eligibility city", false);
        city.owner = owner;
        owner.cities.Add(city);
        Assert.That((bool)hasBasis.Invoke(crisis, new object[] { mission, owner }), Is.True);
    }

    [Test]
    public void HearthOathCountsDeathsButNotSplinteringAndFailsPastTenPercent()
    {
        var state = Begin(Load<MissionData>("Missions/Ice Age/Missions/Oath of the Hearth.asset"));
        band.LoseToCold(2);
        Poll(state, 1);
        Assert.That(state.objectiveProgress[1], Is.EqualTo(92));
        Assert.That(ActiveMissions, Does.ContainKey(owner.MapActorSlot));

        band.LoseToCold(1);
        Assert.That(ActiveMissions, Does.Not.ContainKey(owner.MapActorSlot));
    }

    [Test]
    public void FoundingASettlementIsNotALossButDestroyingABandIs()
    {
        var mission = Asset<MissionData>();
        mission.objectives.Add(new MissionData.Objective { type = MissionData.ObjectiveType.SurviveTurns, targetValue = 99 });
        mission.constraints = new[] { new MissionData.MissionConstraint { type = MissionData.ConstraintType.NoBandLosses } };
        Begin(mission);
        var handler = typeof(CrisisManager).GetMethod("HandleBandDestroyed", BindingFlags.Instance | BindingFlags.NonPublic);

        handler.Invoke(crisis, new object[] { band, BandLossReason.ConvertedToSettlement });
        Assert.That(ActiveMissions, Does.ContainKey(owner.MapActorSlot));
        handler.Invoke(crisis, new object[] { band, BandLossReason.Starvation });
        Assert.That(ActiveMissions, Does.Not.ContainKey(owner.MapActorSlot));
    }

    [Test]
    public void CrisisWinterRaisesUpkeepAndOnlyStopsGrowthWithoutWarmth()
    {
        data.encampedGrowthPointsPerTurn = 2;
        SetSeason(Season.Winter);
        Assert.That(band.ColdDeficit, Is.EqualTo(3));
        Assert.That(band.FoodRequiredPerTurn, Is.EqualTo(6)); // 5, and a quarter more without any fire
        band.ProcessFoodUpkeep(false, false);
        band.ProcessFoodUpkeep(false, false);
        band.ProcessFoodUpkeep(false, false);
        Assert.That(band.FoodRequiredPerTurn, Is.EqualTo(7)); // the quarters add up to a whole one in the fourth turn
        band.ProcessFoodUpkeep(false, false);
        climate.crisisBandFoodConsumptionModifier = .2f;
        climate.crisisUnprotectedBandGrowthModifier = -1f;
        Assert.That(band.FoodRequiredPerTurn, Is.EqualTo(7)); // never more than two fifths on top
        Assert.That(band.PopulationGrowthRate, Is.Zero);

        var shelter = Asset<BandStructureData>();
        shelter.winterAttritionResistance = 2;
        Set(band, "builtStructures", new List<BandStructureData> { data.campfireStructure, shelter });
        Assert.That(band.IsWinterProtected, Is.True);
        Assert.That(band.PopulationGrowthRate, Is.EqualTo(2f));
    }

    [TestCase(0f, 3)]
    [TestCase(-.2f, 4)]
    [TestCase(-.75f, 1)]
    public void CrisisForagePenaltyReplacesTheOrdinaryWinterPenalty(float crisisModifier, int expected)
    {
        SetSeason(Season.Winter);
        climate.crisisForagingYieldModifier = crisisModifier;
        Assert.That(band.ForageFood, Is.EqualTo(expected));
    }

    [Test]
    public void FishingNeedsTheTechnologyAndOpenWaterAndWorksOncePerTurn()
    {
        data.fishingTechnology = Asset<TechData>();
        land[1].isRiver = true;
        Assert.That(band.CanFish(out _), Is.False);
        owner.researchedTechs.Add(data.fishingTechnology);
        land[1].freezeAmount = 1f;
        Assert.That(band.CanFish(out string reason), Is.False);
        Assert.That(reason, Does.Contain("frozen"));

        land[1].freezeAmount = 0f;
        Assert.That(band.Fish(), Is.EqualTo(4));
        Assert.That(owner.food, Is.EqualTo(104));
        Assert.That(band.CanFish(out _), Is.False);
    }

    [Test]
    public void GatheringAwardsWoodEvenWhenOnlyTheNeighborHasADeposit()
    {
        var wood = Asset<ResourceData>();
        var stone = Asset<ResourceData>();
        wood.name = "Mission test wood";
        stone.name = "Mission test stone";
        data.gatheringWood = wood;
        data.biomeSupplyRules.Add(new BandBiomeSupplyRule { biome = Biome.Plains, scavengedWoodAmount = 1 });
        data.gatherableResources.Add(new BandGatherableResource { resource = stone });
        land[1].resource = stone;
        var previousGame = GameManager.Instance;
        var game = Host<GameManager>("Mission gathering test game", false);
        typeof(GameManager).GetProperty(nameof(GameManager.Instance)).SetValue(null, game);
        try
        {
            Set(band, "state", BandState.Packed);
            Assert.That(band.CanGatherResources(out _), Is.True);
            Assert.That(band.GatherResources(), Is.True);
            Assert.That(owner.GetResourceCount(wood), Is.EqualTo(1));
            Assert.That(owner.GetResourceCount(stone), Is.Zero);
            Assert.That(band.CanGatherResources(out _), Is.False);
        }
        finally { typeof(GameManager).GetProperty(nameof(GameManager.Instance)).SetValue(null, previousGame); }
    }

    private ResourceData CampWithFire(int woodInStore)
    {
        var wood = Asset<ResourceData>();
        data.gatheringWood = wood;
        data.fireTechnology = Asset<TechData>();
        owner.researchedTechs.Add(data.fireTechnology);
        if (woodInStore > 0) owner.AddResource(wood, woodInStore);
        Set(band, "builtStructures", new List<BandStructureData> { data.campfireStructure });
        Set(band, "state", BandState.Packed);
        Assert.That(band.Encamp(), Is.True);
        return wood;
    }

    [Test]
    public void OneWoodBurnsForTwoTurnsAndForOneInWinter()
    {
        var wood = CampWithFire(3);
        Assert.That(band.Fire, Is.EqualTo(CampfireState.Burning));
        Assert.That(owner.GetResourceCount(wood), Is.EqualTo(2));
        band.ResetForNewTurn();
        Assert.That(owner.GetResourceCount(wood), Is.EqualTo(2));
        band.ResetForNewTurn();
        Assert.That(owner.GetResourceCount(wood), Is.EqualTo(1));
        band.ResetForNewTurn();
        SetSeason(Season.Winter);
        band.ResetForNewTurn();
        Assert.That(owner.GetResourceCount(wood), Is.Zero);
        Assert.That(band.Warmth, Is.EqualTo(2));
    }

    [Test]
    public void AFireWithoutWoodGlowsForOneTurnAndIsLitAgainWhenThereIsWood()
    {
        var wood = CampWithFire(1);
        band.ResetForNewTurn();
        band.ResetForNewTurn();
        Assert.That(band.Fire, Is.EqualTo(CampfireState.Embers));
        Assert.That(band.Warmth, Is.EqualTo(1));
        band.ResetForNewTurn();
        Assert.That(band.Fire, Is.EqualTo(CampfireState.Out));
        Assert.That(band.Warmth, Is.Zero);
        Assert.That(band.HasActiveCampfire, Is.False);
        owner.AddResource(wood, 1);
        band.ResetForNewTurn();
        Assert.That(band.Fire, Is.EqualTo(CampfireState.Burning));
    }

    [Test]
    public void TheStockpileLeavesWoodForBuildingFeedsTheFireFirstAndComesBackWithASave()
    {
        var wood = CampWithFire(1);
        Build(x => x.fuelCapacity = 6);
        owner.AddResource(wood, 5);
        band.ResetForNewTurn();
        Assert.That(band.StoredWood, Is.EqualTo(3));
        Assert.That(owner.GetResourceCount(wood), Is.EqualTo(2));
        band.ResetForNewTurn();
        Assert.That(band.StoredWood, Is.EqualTo(2));
        Assert.That(owner.GetResourceCount(wood), Is.EqualTo(2));

        var save = new BandSaveData();
        band.WriteCamp(save);
        save = JsonUtility.FromJson<BandSaveData>(JsonUtility.ToJson(save));
        band.ReleaseStoredWood();
        Assert.That(owner.GetResourceCount(wood), Is.EqualTo(4));
        Assert.That(band.FillsStockpile, Is.False);
        band.RestoreCamp(save);
        Assert.That(band.StoredWood, Is.EqualTo(2));
        Assert.That(band.FillsStockpile, Is.True);
    }

    [Test]
    public void WhatACampHasBuiltIsPassedOnToTheSettlement()
    {
        var wood = CampWithFire(1);
        Build(x => x.settlementGift = new BandSettlementGift { population = 1, food = 5 });
        Build(x => x.settlementGift = new BandSettlementGift { production = 8, resources = new[] { new ResourceCost { resource = wood, amount = 2 } } });
        Build(x => { x.requiresAdjacentWater = true; x.settlementGift = new BandSettlementGift { food = 5 }; });
        Set(band, "storedWood", 3);
        var gift = band.SettlementGift;
        Assert.That(gift.population, Is.EqualTo(1));
        Assert.That(gift.food, Is.EqualTo(5)); // the third building stands far from any water
        Assert.That(gift.production, Is.EqualTo(8));
        Assert.That(gift.resources.Single().amount, Is.EqualTo(5));
    }

    [Test]
    public void ARaidTakesAQuarterOfTheFoodButNoMoreThanTheBandEatsInTwoTurns()
    {
        owner.food = 12;
        Assert.That(band.RaidFoodLoss, Is.EqualTo(3));
        owner.food = 400;
        Assert.That(band.RaidFoodLoss, Is.EqualTo(2 * band.FoodRequiredPerTurn));
        owner.food = -2;
        Assert.That(band.RaidFoodLoss, Is.Zero);
    }

    [Test]
    public void BandsCannotMakeCampBeforeTheyKnowFire()
    {
        data.fireTechnology = Asset<TechData>();
        data.fireTechnology.techName = "Fire";
        Set(band, "state", BandState.Packed);
        Assert.That(band.CanEncamp(out string reason), Is.False);
        Assert.That(reason, Is.EqualTo("Requires Fire"));
        owner.researchedTechs.Add(data.fireTechnology);
        Assert.That(band.CanEncamp(out _), Is.True);
    }

    [Test]
    public void FractionalGrowthBonusAccumulatesInsteadOfBeingRoundedAway()
    {
        data.encampedGrowthPointsPerTurn = 1;
        var legacy = Asset<LegacyData>();
        legacy.institutions.populationGrowthModifier = .5f;
        owner.activeLegacies.Add(legacy);

        band.ProcessFoodUpkeep(false);
        Assert.That(band.PopulationGrowthProgress, Is.EqualTo(1));
        band.ProcessFoodUpkeep(false);
        Assert.That(band.PopulationGrowthProgress, Is.EqualTo(3));
    }

    [Test]
    public void OathLegaciesDeliverTheirPromisedBonuses()
    {
        owner.activeLegacies.Add(Load<LegacyData>("Missions/Ice Age/Legacies/Hold the Fort.asset"));
        owner.activeLegacies.Add(Load<LegacyData>("Missions/Ice Age/Legacies/No Man Left Behind.asset"));
        owner.activeLegacies.Add(Load<LegacyData>("Missions/Ice Age/Legacies/Big Game Hunters.asset"));

        Assert.That(owner.GetAttritionModifierTotals().winterDamageReductionPct, Is.EqualTo(.2f).Within(.001f));
        Assert.That(owner.TotalPopulationGrowthModifier, Is.EqualTo(.1f).Within(.001f));
        Assert.That(HuntingRewards.GetFood(owner, Load<CombatUnitData>("Units/Animals/Deer.asset"), Planet, 0), Is.EqualTo(12));
    }

    [Test]
    public void ACivilizationWithOnlyABandIsStillAlive()
    {
        owner.CheckAndFlagIfEmpty();
        Assert.That(owner.markedForRemoval, Is.False);
        owner.bands.Clear();
        owner.CheckAndFlagIfEmpty();
        Assert.That(owner.markedForRemoval, Is.True);
    }

    [Test]
    public void ShippedCrisesAndMissionsAreFullyConfigured()
    {
        var prefabCrises = AssetDatabase.FindAssets("t:CrisisData", new[] { Root + "Missions" })
            .Select(g => AssetDatabase.LoadAssetAtPath<CrisisData>(AssetDatabase.GUIDToAssetPath(g))).ToList();
        Assert.That(prefabCrises, Has.Count.EqualTo(18));
        foreach (var shipped in prefabCrises)
        {
            Assert.That(shipped.crisisMissions, Is.Not.Empty, shipped.name);
            foreach (var mission in shipped.crisisMissions)
            {
                Assert.That(mission, Is.Not.Null, shipped.name);
                Assert.That(mission.objectives, Is.Not.Empty, mission.name);
                Assert.That(mission.rewardTiers, Has.Some.Matches<MissionData.RewardTier>(t => t.rewardLegacy != null &&
                    t.requiredObjectivesCompleted <= mission.objectives.Count), mission.name);
                foreach (var objective in mission.objectives)
                    Assert.That(System.Enum.IsDefined(typeof(MissionData.ObjectiveType), objective.type), Is.True, mission.name);
            }
        }
        var cold = prefabCrises.Single(c => c.crisisName == "The Long Cold");
        var hunt = prefabCrises.Single(c => c.crisisName == "Predator Hunting Season");
        Assert.That(cold.maximumAge, Is.EqualTo(TechAge.PaleolithicAge));
        Assert.That(cold.climaxWorldOverrides, Has.Some.Matches<CrisisData.WorldOverride>(o =>
            o.type == CrisisData.WorldOverrideType.ForagingYieldModifier && Mathf.Approximately(o.value, -.7f)));
        Assert.That(hunt.worldOverrides, Has.All.Matches<CrisisData.WorldOverride>(o =>
            o.type == CrisisData.WorldOverrideType.PredatorSpawnMultiplier));
        Assert.That(CrisisSchedulingPriority.Compare(cold, hunt), Is.LessThan(0));
    }
}
