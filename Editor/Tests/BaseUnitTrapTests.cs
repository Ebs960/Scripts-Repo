using System.Collections.Generic;
using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class BaseUnitTrapTests
{
    private const int TrapTestPlanet = 987655;
    private readonly List<Object> objects = new List<Object>();
    private ImprovementManager previousImprovementManager;
    private GameEventManager previousGameEventManager;
    private GameManager previousGameManager;
    private TileSystem trapTestTiles;

    [SetUp]
    public void SetUp()
    {
        previousImprovementManager = ImprovementManager.Instance;
        previousGameEventManager = GameEventManager.Instance;
        previousGameManager = GameManager.Instance;
    }

    private static void SetField(object target, string fieldName, object value)
    {
        target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
    }

    [TearDown]
    public void TearDown()
    {
        for (int i = objects.Count - 1; i >= 0; i--)
            if (objects[i] != null) Object.DestroyImmediate(objects[i]);
        objects.Clear();
        var tileRegistry = (Dictionary<int, TileSystem>)typeof(TileSystem)
            .GetField("_byPlanetIndex", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        if (tileRegistry.TryGetValue(TrapTestPlanet, out var registered) && ReferenceEquals(registered, trapTestTiles))
            tileRegistry.Remove(TrapTestPlanet);
        typeof(ImprovementManager).GetField("<Instance>k__BackingField",
            BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, previousImprovementManager);
        typeof(GameEventManager).GetProperty(nameof(GameEventManager.Instance))
            .SetValue(null, previousGameEventManager);
        typeof(GameManager).GetProperty(nameof(GameManager.Instance)).SetValue(null, previousGameManager);
    }

    [Test]
    public void CombatAndWorkerTrapsImmediatelyStopMovementAndTickOnceAtTurnStart()
    {
        AssertTrapLifecycle(CreateUnit<CombatUnit>("TrappedCombatUnit"));
        AssertTrapLifecycle(CreateUnit<WorkerUnit>("TrappedWorkerUnit"));
    }

    [Test]
    public void MissingTrapDurationInLegacyUnitSavesDefaultsToUntrapped()
    {
        var combatSave = JsonUtility.FromJson<PauseMenuManager.CombatUnitSaveData>("{}");
        var workerSave = JsonUtility.FromJson<PauseMenuManager.WorkerUnitSaveData>("{}");

        Assert.That(combatSave.trappedTurnsRemaining, Is.Zero);
        Assert.That(workerSave.trappedTurnsRemaining, Is.Zero);
    }

    [Test]
    public void ArmyConstructionListsTrapOnceAndUsesHunterWithMovementRemaining()
    {
        var ownerObject = new GameObject("Trap building army owner");
        objects.Add(ownerObject);
        ownerObject.SetActive(false);
        var owner = ownerObject.AddComponent<Civilization>();
        owner.isPlayerControlled = true;

        var trap = ScriptableObject.CreateInstance<ImprovementData>();
        objects.Add(trap);
        trap.isTrap = true;
        trap.canBuildInNeutralTerritory = true;
        var hunterData = ScriptableObject.CreateInstance<CombatUnitData>();
        objects.Add(hunterData);
        hunterData.buildableTraps = new[] { trap };
        hunterData.trapMovementCost = 1;

        var leader = CreateUnit<CombatUnit>("Army leader");
        var spentHunter = CreateUnit<CombatUnit>("Spent hunter");
        var readyHunter = CreateUnit<CombatUnit>("Ready hunter");
        var otherHunter = CreateUnit<CombatUnit>("Another ready hunter");
        foreach (var member in new[] { leader, spentHunter, readyHunter, otherHunter })
        {
            typeof(BaseUnit).GetProperty(nameof(BaseUnit.owner)).SetValue(member, owner);
            member.planetIndex = TrapTestPlanet;
            member.currentLayer = TileLayer.Surface;
            member.currentTileIndex = 0;
            member.AssignMilitaryFormation("trap-test-army", MilitaryFormationType.Army);
            if (!owner.combatUnits.Contains(member)) owner.combatUnits.Add(member);
        }
        var dataField = typeof(CombatUnit).GetField("<data>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
        foreach (var hunter in new[] { spentHunter, readyHunter, otherHunter }) dataField.SetValue(hunter, hunterData);
        spentHunter.DeductMovePoints(spentHunter.currentMovePoints);

        var tileObject = new GameObject("Army construction tiles");
        objects.Add(tileObject);
        trapTestTiles = tileObject.AddComponent<TileSystem>();
        trapTestTiles.planetIndex = TrapTestPlanet;
        trapTestTiles.isReady = true;
        var tile = new HexTileData { isLand = true, isPassable = true };
        SetField(trapTestTiles, "tiles", new[] { tile });
        var tileRegistry = (Dictionary<int, TileSystem>)typeof(TileSystem)
            .GetField("_byPlanetIndex", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        tileRegistry.Add(TrapTestPlanet, trapTestTiles);

        var managerObject = new GameObject("Army construction manager");
        managerObject.SetActive(false);
        objects.Add(managerObject);
        var manager = managerObject.AddComponent<ImprovementManager>();
        var getOptions = typeof(CampaignArmyPanel).GetMethod("GetBuildOptions", BindingFlags.Static | BindingFlags.NonPublic);
        List<KeyValuePair<ImprovementData, BaseUnit>> GetOptions() =>
            (List<KeyValuePair<ImprovementData, BaseUnit>>)getOptions.Invoke(null, new object[] { leader, manager });

        var options = GetOptions();
        Assert.That(options, Has.Count.EqualTo(1));
        Assert.That(options[0].Key, Is.SameAs(trap));
        Assert.That(options[0].Value, Is.EqualTo(readyHunter).Or.EqualTo(otherHunter));
        tile.improvement = trap;
        Assert.That(GetOptions(), Is.Empty);
    }

    [Test]
    public void TrapSavePreservesRemainingUsesAndLegacyTilesRebuildTheirInitialUses()
    {
        var trapData = ScriptableObject.CreateInstance<ImprovementData>();
        objects.Add(trapData);
        trapData.isTrap = true;
        trapData.trapMaxTriggers = 3;
        trapData.name = "Trap save test";

        var gameObject = new GameObject("TrapSaveTestGame");
        objects.Add(gameObject);
        gameObject.SetActive(false);
        var game = gameObject.AddComponent<GameManager>();
        game.GetPlanetData().Add(TrapTestPlanet, new GameManager.PlanetData { planetIndex = TrapTestPlanet });
        typeof(GameManager).GetProperty(nameof(GameManager.Instance)).SetValue(null, game);

        var tileObject = new GameObject("TrapSaveTestTiles");
        objects.Add(tileObject);
        trapTestTiles = tileObject.AddComponent<TileSystem>();
        trapTestTiles.planetIndex = TrapTestPlanet;
        trapTestTiles.isReady = true;
        SetField(trapTestTiles, "tiles", new[] { new HexTileData { improvement = trapData } });
        var tileRegistry = (Dictionary<int, TileSystem>)typeof(TileSystem)
            .GetField("_byPlanetIndex", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        Assert.That(tileRegistry.ContainsKey(TrapTestPlanet), Is.False);
        tileRegistry.Add(TrapTestPlanet, trapTestTiles);

        var previousInstanceField = typeof(ImprovementManager)
            .GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        previousImprovementManager = ImprovementManager.Instance;
        previousInstanceField.SetValue(null, null);
        var managerObject = new GameObject("TrapSaveTestManager");
        objects.Add(managerObject);
        var manager = managerObject.AddComponent<ImprovementManager>();

        manager.ImportTrapStates(new List<PauseMenuManager.TrapSaveData>
        {
            new PauseMenuManager.TrapSaveData
            {
                planetIndex = TrapTestPlanet,
                tileIndex = 0,
                improvementAssetName = trapData.name,
                usesLeft = 2,
                armed = true,
                hunterPersistentId = "hunter-id",
                hunterFoodBonusPct = .5f
            }
        });
        var savedState = manager.ExportTrapStates();
        Assert.That(savedState, Has.Count.EqualTo(1));
        Assert.That(savedState[0].usesLeft, Is.EqualTo(2));
        Assert.That(savedState[0].armed, Is.True);
        Assert.That(savedState[0].hunterPersistentId, Is.EqualTo("hunter-id"));
        Assert.That(savedState[0].hunterFoodBonusPct, Is.EqualTo(.5f));

        manager.ImportTrapStates(null);
        savedState = manager.ExportTrapStates();
        Assert.That(savedState, Has.Count.EqualTo(1));
        Assert.That(savedState[0].usesLeft, Is.EqualTo(3));
        Assert.That(savedState[0].armed, Is.True);
    }

    [TestCase(5, 0, 0)]
    [TestCase(10, 12, 1)]
    public void TrapAnimalKillAwardsFoodAndMissionCreditOnlyWhenLethal(
        int trapDamage, int expectedFood, int expectedMissionKills)
    {
        previousImprovementManager = ImprovementManager.Instance;
        typeof(ImprovementManager).GetField("<Instance>k__BackingField",
            BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, null);

        var ownerObject = new GameObject("Trap owner");
        objects.Add(ownerObject);
        ownerObject.SetActive(false);
        var owner = ownerObject.AddComponent<Civilization>();
        owner.food = 0;

        previousGameEventManager = GameEventManager.Instance;
        var eventHost = new GameObject("Trap kill event manager");
        eventHost.SetActive(false);
        objects.Add(eventHost);
        var eventManager = eventHost.AddComponent<GameEventManager>();
        typeof(GameEventManager).GetProperty(nameof(GameEventManager.Instance))
            .SetValue(null, eventManager);

        var trapData = ScriptableObject.CreateInstance<ImprovementData>();
        objects.Add(trapData);
        trapData.isTrap = true;
        trapData.trapDamage = trapDamage;
        trapData.trapAffectsAnimalsOnly = true;
        trapData.trapMaxTriggers = 1;
        trapData.trapConsumeOnDeplete = false;

        var tileObject = new GameObject("TrapKillTestTiles");
        objects.Add(tileObject);
        trapTestTiles = tileObject.AddComponent<TileSystem>();
        trapTestTiles.planetIndex = TrapTestPlanet;
        trapTestTiles.isReady = true;
        SetField(trapTestTiles, "tiles", new[] { new HexTileData { improvement = trapData } });
        var tileRegistry = (Dictionary<int, TileSystem>)typeof(TileSystem)
            .GetField("_byPlanetIndex", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        Assert.That(tileRegistry.ContainsKey(TrapTestPlanet), Is.False);
        tileRegistry.Add(TrapTestPlanet, trapTestTiles);

        var managerObject = new GameObject("TrapKillTestManager");
        objects.Add(managerObject);
        var manager = managerObject.AddComponent<ImprovementManager>();

        var animalData = ScriptableObject.CreateInstance<CombatUnitData>();
        objects.Add(animalData);
        animalData.unitType = CombatCategory.Animal;
        animalData.foodOnKill = 8;
        var animalObject = new GameObject("TrapTestAnimal");
        animalObject.SetActive(false); // Skips the damage popup, which cannot be created in edit mode.
        objects.Add(animalObject);
        var animal = animalObject.AddComponent<TrapTestCombatUnit>();
        typeof(CombatUnit).GetField("<data>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(animal, animalData);
        typeof(BaseUnit).GetProperty(nameof(BaseUnit.currentHealth))
            .SetValue(animal, 10, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, null, null);
        animal.planetIndex = TrapTestPlanet;
        var missionKillCount = 0;
        eventManager.OnMissionUnitKilled += args =>
        {
            missionKillCount++;
            Assert.That(args.Attacker, Is.Null);
            Assert.That(args.AttackerCivilization, Is.SameAs(owner));
            Assert.That(args.Defender, Is.SameAs(animal));
        };

        var trapType = typeof(ImprovementManager).GetNestedType("TrapRuntime", BindingFlags.NonPublic);
        var trapState = Activator.CreateInstance(trapType);
        trapType.GetField("planetIndex", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .SetValue(trapState, TrapTestPlanet);
        trapType.GetField("tileIndex", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .SetValue(trapState, 0);
        trapType.GetField("owner", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .SetValue(trapState, owner);
        trapType.GetField("data", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .SetValue(trapState, trapData);
        trapType.GetField("usesLeft", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .SetValue(trapState, 1);
        trapType.GetField("armed", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .SetValue(trapState, true);
        trapType.GetField("hunterFoodBonusPct", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .SetValue(trapState, .5f);
        var traps = (System.Collections.IDictionary)typeof(ImprovementManager)
            .GetField("traps", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(manager);
        traps.Add(((long)TrapTestPlanet << 32), trapState);

        manager.NotifyUnitEnteredTile(0, animal);

        Assert.That(animal.DidDie, Is.EqualTo(expectedMissionKills == 1));
        Assert.That(owner.food, Is.EqualTo(expectedFood));
        Assert.That(missionKillCount, Is.EqualTo(expectedMissionKills));
    }

    private T CreateUnit<T>(string name) where T : BaseUnit
    {
        var gameObject = new GameObject(name);
        objects.Add(gameObject);
        var unit = gameObject.AddComponent<T>();
        typeof(BaseUnit).GetProperty(nameof(BaseUnit.currentHealth))
            .SetValue(unit, 10, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, null, null);
        typeof(BaseUnit).GetProperty(nameof(BaseUnit.currentMovePoints))
            .SetValue(unit, 3, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, null, null);
        return unit;
    }

    private static void AssertTrapLifecycle(BaseUnit unit)
    {
        unit.ApplyTrap(1);
        Assert.That(unit.IsTrapped, Is.True);
        Assert.That(unit.TrappedTurnsRemaining, Is.EqualTo(1));
        Assert.That(unit.currentMovePoints, Is.Zero);

        typeof(BaseUnit).GetProperty(nameof(BaseUnit.currentMovePoints))
            .SetValue(unit, 3, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, null, null);
        unit.RestoreMovePointsForNewTurn();
        Assert.That(unit.currentMovePoints, Is.Zero);

        typeof(BaseUnit).GetMethod("TickTrapDurationForNewTurn",
            BindingFlags.Instance | BindingFlags.NonPublic).Invoke(unit, null);
        Assert.That(unit.IsTrapped, Is.False);
        Assert.That(unit.TrappedTurnsRemaining, Is.Zero);

        unit.RestoreTrapState(2);
        Assert.That(unit.TrappedTurnsRemaining, Is.EqualTo(2));
        Assert.That(unit.currentMovePoints, Is.Zero);
    }
}

public sealed class TrapTestCombatUnit : CombatUnit
{
    public bool DidDie { get; private set; }
    protected override void Die() => DidDie = true;
}
