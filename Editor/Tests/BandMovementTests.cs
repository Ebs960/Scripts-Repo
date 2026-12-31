using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

public sealed class BandMovementTests
{
    private const int Planet = 987654;
    private readonly List<Object> objects = new List<Object>();
    private TileSystem tiles;
    private UnitMovementController movement;
    private UnitMovementController previousMovement;
    private GameManager previousGameManager;
    private Band band;
    private HexTileData[] tileData;

    private static void SetField(object target, string name, object value)
    {
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
    }

    [SetUp]
    public void SetUp()
    {
        previousGameManager = GameManager.Instance;
        var gameManagerObject = new GameObject("BandMovementTestGameManager");
        gameManagerObject.SetActive(false);
        var gameManager = gameManagerObject.AddComponent<GameManager>();
        objects.Add(gameManagerObject);
        typeof(GameManager).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)
            .SetValue(null, gameManager);

        var registry = (Dictionary<int, TileSystem>)typeof(TileSystem)
            .GetField("_byPlanetIndex", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        Assert.That(registry.ContainsKey(Planet), Is.False);
        var tileObject = new GameObject("BandMovementTestTiles");
        objects.Add(tileObject);
        tiles = tileObject.AddComponent<TileSystem>();
        tiles.planetIndex = Planet;
        tiles.isReady = true;
        registry.Add(Planet, tiles);
        tileData = new[]
        {
            Land(Biome.Plains), Land(Biome.Swamp), Land(Biome.Plains),
            Land(Biome.Plains), Land(Biome.Plains),
            new HexTileData { biome = Biome.Ocean, isLand = false, isPassable = true }
        };
        SetField(tiles, "tiles", tileData);
        SetField(tiles, "neighbors", new[]
        {
            new[] { 1, 2, 5 }, new[] { 0, 4 }, new[] { 0, 3 },
            new[] { 2, 4 }, new[] { 1, 3, 5 }, new[] { 0, 4 }
        });
        SetField(tiles, "tileCenters", new[]
        {
            Vector3.zero, Vector3.right,
            new Vector3(0f, 0f, 1.732f), new Vector3(1f, 0f, 1.732f),
            new Vector3(2f, 0f, 0f), new Vector3(2f, 0f, 1.732f)
        });

        var instanceField = typeof(UnitMovementController).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        previousMovement = UnitMovementController.Instance;
        instanceField.SetValue(null, null);
        var movementObject = new GameObject("BandMovementTestController");
        objects.Add(movementObject);
        movement = movementObject.AddComponent<UnitMovementController>();
        instanceField.SetValue(null, movement);

        var bandObject = new GameObject("BandMovementTestBand");
        objects.Add(bandObject);
        band = bandObject.AddComponent<Band>();
        var data = ScriptableObject.CreateInstance<BandData>();
        objects.Add(data);
        data.movementPoints = 3;
        SetField(band, "data", data);
        SetField(band, "planetIndex", Planet);
        SetField(band, "currentTileIndex", 0);
        SetField(band, "currentMovePoints", 3);
    }

    [TearDown]
    public void TearDown()
    {
        for (int i = objects.Count - 1; i >= 0; i--)
            if (objects[i] != null) Object.DestroyImmediate(objects[i]);
        objects.Clear();
        var registry = (Dictionary<int, TileSystem>)typeof(TileSystem)
            .GetField("_byPlanetIndex", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        if (registry.TryGetValue(Planet, out var registered) && ReferenceEquals(registered, tiles))
            registry.Remove(Planet);
        typeof(UnitMovementController).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)
            .SetValue(null, previousMovement);
        typeof(GameManager).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)
            .SetValue(null, previousGameManager);
    }

    private static HexTileData Land(Biome biome)
    {
        return new HexTileData { biome = biome, isLand = true, isPassable = true };
    }

    [Test]
    public void PathUsesCheapestPassableLandInsteadOfShorterSwampOrWater()
    {
        Assert.That(movement.FindPathForBand(band, 4), Is.EqualTo(new[] { 2, 3, 4 }));
        Assert.That(movement.FindPathForBand(band, 5), Is.Null);
    }

    [Test]
    public void BandPathRoutesAroundACliffAndPreservesOrdinaryNeighborQueries()
    {
        tileData[0].cliffEdgeMask = 1 << (int)HexEdgeDirection.Right;
        tileData[1].cliffEdgeMask = 1 << (int)HexEdgeDirection.Left;

        Assert.That(tiles.GetNeighbors(0), Does.Contain(1));
        Assert.That(HexEdgeTraversal.CanCross(tiles, 0, 1), Is.False);
        Assert.That(HexEdgeTraversal.CanCross(tiles, 1, 0), Is.False);
        Assert.That(HexEdgeTraversal.CanCross(tiles, 0, 4), Is.False);
        Assert.That(band.TryMove(1), Is.False);
        Assert.That(band.CurrentTileIndex, Is.Zero);
        Assert.That(movement.GetPathSegmentsForBand(band, new List<int> { 1, 4 }), Is.Empty);

        List<int> path = movement.FindPathForBand(band, 1);
        Assert.That(path, Is.Not.Null);
        Assert.That(path[0], Is.Not.EqualTo(1));
        Assert.That(path[path.Count - 1], Is.EqualTo(1));
    }

    [Test]
    public void MountainsCannotBeEnteredOrCrossed()
    {
        tileData[2].isMountain = true;
        GrantLanguage(CreateOwner());
        SetField(band, "population", 40);
        Assert.That(Band.GetMovementCost(tileData[2]), Is.GreaterThanOrEqualTo(99));
        Assert.That(band.TryMove(2), Is.False);
        Assert.That(band.CanSplinterNewBand(2, out string reason), Is.False);
        Assert.That(reason, Is.EqualTo("Target tile is not passable land."));
        Assert.That(movement.FindPathForBand(band, 2), Is.Null);
        Assert.That(movement.FindPathForBand(band, 4), Is.EqualTo(new[] { 1, 4 }));
    }

    [Test]
    public void MoveSpendsTerrainCostAndAllowsFinalStepWithRemainingPoint()
    {
        SetField(band, "currentMovePoints", 1);
        Assert.That(band.TryMove(1), Is.True);
        Assert.That(band.CurrentMovePoints, Is.Zero);
        Assert.That(band.TryMove(4), Is.False);
        SetField(band, "currentMovePoints", 3);
        Assert.That(band.TryMove(4), Is.True);
        Assert.That(band.CurrentMovePoints, Is.EqualTo(2));
    }

    [Test]
    public void PreviewMatchesMovementAndMarksAZeroPointTurn()
    {
        SetField(band, "currentMovePoints", 1);
        var segments = movement.GetPathSegmentsForBand(band, new List<int> { 1, 4 });
        Assert.That(segments, Has.Count.EqualTo(2));
        Assert.That(segments[0], Is.EqualTo(new[] { 1 }));
        Assert.That(segments[1], Is.EqualTo(new[] { 4 }));

        SetField(band, "currentMovePoints", 0);
        segments = movement.GetPathSegmentsForBand(band, new List<int> { 1, 4 });
        Assert.That(segments, Has.Count.EqualTo(3));
        Assert.That(segments[0], Is.Empty);
        Assert.That(segments[1], Is.EqualTo(new[] { 1 }));
        Assert.That(segments[2], Is.EqualTo(new[] { 4 }));
    }

    [Test]
    public void ReleasingBandGarrisonRegistersTheArmyForMapLookup()
    {
        var unitObject = new GameObject("BandGarrisonTestUnit");
        objects.Add(unitObject);
        var unit = unitObject.AddComponent<CombatUnit>();
        unit.StoreInBand(band);

        try
        {
            unit.ReleaseFromBand(0, Planet);
            Assert.That(UnitRegistry.GetObject(unitObject.GetRuntimeId()), Is.SameAs(unitObject));
        }
        finally
        {
            unit.currentTileIndex = -1;
            UnitRegistry.Unregister(unitObject);
        }
    }

    [Test]
    public void RoadsReduceCostsAndWaterRemainsImpassable()
    {
        var road = ScriptableObject.CreateInstance<ImprovementData>();
        objects.Add(road);
        road.movementSpeedBonus = 2;
        tileData[1].improvement = road;
        Assert.That(Band.GetMovementCost(tileData[1]), Is.EqualTo(1));
        Assert.That(Band.GetMovementCost(tileData[5]), Is.GreaterThanOrEqualTo(99));
        Assert.That(band.TryMove(1), Is.True);
        Assert.That(band.CurrentMovePoints, Is.EqualTo(2));
    }

    [TestCase(0, 5)]
    [TestCase(2, 7)]
    public void ForageUsesTheWholeYieldAndCanOnlyBeUsedOnceUntilNextTurn(int bonus, int expected)
    {
        var owner = CreateOwner();
        owner.food = 0;
        var structure = ScriptableObject.CreateInstance<BandStructureData>();
        objects.Add(structure);
        structure.forageBonus = bonus;
        SetField(band, "builtStructures", new List<BandStructureData> { structure });

        int successfulForages = 0;
        System.Action<Band, int> onForaged = (_, __) => successfulForages++;
        Band.BandForaged += onForaged;
        try
        {
            Assert.That(band.Forage(), Is.EqualTo(expected));
            Assert.That(owner.food, Is.EqualTo(expected));
            Assert.That(band.CurrentMovePoints, Is.EqualTo(2));
            Assert.That(successfulForages, Is.EqualTo(1));
            LogAssert.Expect(LogType.Warning, "[Band] Cannot forage: This Band has already foraged this turn.");
            Assert.That(band.Forage(), Is.Zero);
            Assert.That(owner.food, Is.EqualTo(expected));
            Assert.That(successfulForages, Is.EqualTo(1));
            Assert.That(band.CurrentMovePoints, Is.EqualTo(2));

            band.ResetForNewTurn();
            Assert.That(band.Forage(), Is.EqualTo(expected));
            Assert.That(owner.food, Is.EqualTo(expected * 2));
            Assert.That(successfulForages, Is.EqualTo(2));
        }
        finally
        {
            Band.BandForaged -= onForaged;
        }
    }

    [Test]
    public void SaveRestoreKeepsForageSpentWithoutUsingUpTheRemainingMovement()
    {
        CreateOwner();
        band.Forage();
        var saved = JsonUtility.FromJson<BandSaveData>(JsonUtility.ToJson(new BandSaveData
        {
            hasForagedThisTurn = band.HasForagedThisTurn,
            movementPoints = band.CurrentMovePoints
        }));
        band.ResetForNewTurn();
        band.RestoreState(null, BandState.Packed, 25, 0, 0, saved.movementPoints,
            null, null, null, 0, saved.hasForagedThisTurn);

        Assert.That(band.CanForage(out _), Is.False);
        Assert.That(band.TryMove(2), Is.True);
        Assert.That(band.CurrentMovePoints, Is.EqualTo(1));
        band.ResetForNewTurn();
        Assert.That(band.CanForage(out _), Is.True);
    }

    [Test]
    public void GatheringSuppliesAreSharedPerPlanetTileAndResourceAndRecoverAfterSave()
    {
        var wood = ScriptableObject.CreateInstance<ResourceData>();
        var stone = ScriptableObject.CreateInstance<ResourceData>();
        objects.Add(wood); objects.Add(stone);
        wood.name = "Wood supply test"; stone.name = "Stone supply test";
        var stock = new BandGatheringSupply();
        Assert.That(stock.Take(Planet, 1, wood, 10, 8), Is.EqualTo(8));
        Assert.That(stock.Available(Planet, 1, wood, 14), Is.EqualTo(2));
        Assert.That(stock.Available(Planet, 2, wood, 14), Is.EqualTo(10));
        Assert.That(stock.Available(Planet + 1, 1, wood, 14), Is.EqualTo(10));
        Assert.That(stock.Available(Planet, 1, stone, 14), Is.EqualTo(10));

        var snapshot = new PauseMenuManager.WorldSnapshotData { bandGatheringSupplies = stock.Export() };
        var saved = JsonUtility.FromJson<PauseMenuManager.WorldSnapshotData>(JsonUtility.ToJson(snapshot));
        var restored = new BandGatheringSupply();
        restored.Import(saved.bandGatheringSupplies);
        Assert.That(restored.Available(Planet, 1, wood, 15), Is.EqualTo(3));
        Assert.That(restored.Take(Planet, 1, wood, 15, 20), Is.EqualTo(3));
        Assert.That(restored.Available(Planet, 1, wood, 19), Is.Zero);
        Assert.That(restored.Available(Planet, 1, wood, 20), Is.EqualTo(1));
    }

    [Test]
    public void ATileCanBeForagedTwiceAndThenRestsForThreeTurnsAlsoAfterASave()
    {
        var supply = new BandGatheringSupply();
        const string forageKey = "$BandForage";
        Assert.That(supply.UseAndRest(Planet, 0, forageKey, 9, 2, 3), Is.True);
        Assert.That(supply.UsesLeft(Planet, 0, forageKey, 10, 2, 3), Is.EqualTo(1));
        Assert.That(supply.UseAndRest(Planet, 0, forageKey, 10, 2, 3), Is.True);
        Assert.That(supply.UseAndRest(Planet, 0, forageKey, 11, 2, 3), Is.False);
        Assert.That(supply.TurnsUntilRested(Planet, 0, forageKey, 11, 3), Is.EqualTo(3));
        Assert.That(supply.UsesLeft(Planet, 1, forageKey, 11, 2, 3), Is.EqualTo(2));

        var snapshot = new PauseMenuManager.WorldSnapshotData { bandGatheringSupplies = supply.Export() };
        var saved = JsonUtility.FromJson<PauseMenuManager.WorldSnapshotData>(JsonUtility.ToJson(snapshot));
        var restored = new BandGatheringSupply();
        restored.Import(saved.bandGatheringSupplies);
        Assert.That(restored.UsesLeft(Planet, 0, forageKey, 13, 2, 3), Is.Zero);
        Assert.That(restored.UsesLeft(Planet, 0, forageKey, 14, 2, 3), Is.EqualTo(2));
    }

    [Test]
    public void ATileIsPickedCleanAfterTwoForages()
    {
        CreateOwner();
        Assert.That(band.Forage(), Is.EqualTo(5));
        band.ResetForNewTurn();
        Assert.That(band.Forage(), Is.EqualTo(5));
        band.ResetForNewTurn();
        Assert.That(band.CanForage(out string reason), Is.False);
        Assert.That(reason, Does.StartWith("This tile has been picked clean."));
    }

    [Test]
    public void BandCannotRepeatEncampTransitionBeforeNextTurn()
    {
        Assert.That(band.Encamp(), Is.True);
        Assert.That(band.HasEncampedThisTurn, Is.True);
        Assert.That(band.Pack(), Is.True);
        Assert.That(band.CanEncamp(out string reason), Is.False);
        Assert.That(reason, Is.EqualTo("This Band has already encamped this turn."));

        band.ResetForNewTurn();
        Assert.That(band.CanEncamp(out _), Is.True);
    }

    [Test]
    public void GatherRequiresPackingAndDebitsTheActualSourceTile()
    {
        var owner = CreateOwner();
        var resource = ScriptableObject.CreateInstance<ResourceData>();
        objects.Add(resource);
        resource.name = "Gather test";
        band.Data.gatheringWood = resource;
        band.Data.gatherableResources.Add(new BandGatherableResource { resource = resource, amount = 3 });
        tileData[0].resource = resource;
        tileData[1].resource = resource;

        var previousGameManager = GameManager.Instance;
        var managerObject = new GameObject("Gather test manager");
        managerObject.SetActive(false);
        objects.Add(managerObject);
        var manager = managerObject.AddComponent<GameManager>();
        typeof(GameManager).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)
            .SetValue(null, manager);
        try
        {
            SetField(band, "state", BandState.Encamped);
            Assert.That(band.CanGatherResources(out string reason), Is.False);
            Assert.That(reason, Is.EqualTo("Pack your Band to gather resources"));
            SetField(band, "state", BandState.Packed);
            Assert.That(band.GatherResources(), Is.True);
            Assert.That(owner.GetResourceCount(resource), Is.EqualTo(3));
            Assert.That(band.CurrentMovePoints, Is.EqualTo(2));
            Assert.That(band.CanGatherResources(out _), Is.False);
            Assert.That(manager.BandGatheringSupplies.Available(Planet, 1, resource, manager.currentTurn), Is.EqualTo(10));
            Assert.That(manager.BandGatheringSupplies.Available(Planet, 0, resource, manager.currentTurn), Is.EqualTo(7));
            band.ResetForNewTurn();
            Assert.That(band.GatherResources(), Is.True);
            Assert.That(owner.GetResourceCount(resource), Is.EqualTo(6));
        }
        finally
        {
            typeof(GameManager).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)
                .SetValue(null, previousGameManager);
        }
    }

    [Test]
    public void RestoringLegacyGarrisonDoesNotDiscardTheSlotReservedForRecruitment()
    {
        var owner = CreateOwner();
        band.Data.baseGarrisonCapacity = 1;
        var queued = ScriptableObject.CreateInstance<CombatUnitData>();
        objects.Add(queued);
        SetField(band, "queuedUnit", queued);
        var unit = CreateCombatUnit(owner);

        Assert.That(band.TryAddToGarrison(unit), Is.False);
        Assert.That(band.RestoreGarrisonUnit(unit), Is.True);
        Assert.That(band.Garrison, Does.Contain(unit));
    }

    [Test]
    public void GarrisonWeaponChangesPreserveBothWeaponSlotsAndInventory()
    {
        var owner = CreateOwner();
        var unit = CreateCombatUnit(owner);
        Assert.That(band.TryAddToGarrison(unit), Is.True);
        var spear = ScriptableObject.CreateInstance<EquipmentData>();
        var axe = ScriptableObject.CreateInstance<EquipmentData>();
        var bow = ScriptableObject.CreateInstance<EquipmentData>();
        objects.Add(spear); objects.Add(axe); objects.Add(bow);
        spear.equipmentType = axe.equipmentType = bow.equipmentType = EquipmentType.Weapon;
        bow.usesProjectiles = true;
        unit.data.allowedEquipment.weapons = new[] { spear, axe, bow };
        owner.AddEquipment(spear); owner.AddEquipment(axe); owner.AddEquipment(bow);

        Assert.That(owner.TryEquipUnit(unit, spear, out _), Is.True);
        Assert.That(owner.TryEquipUnit(unit, bow, out _), Is.True);
        Assert.That(owner.TryEquipUnit(unit, axe, out _), Is.True);
        Assert.That(unit.equippedWeapon, Is.SameAs(axe));
        Assert.That(unit.equippedProjectileWeapon, Is.SameAs(bow));
        Assert.That(owner.GetEquipmentCount(spear), Is.EqualTo(1));
        Assert.That(owner.GetEquipmentCount(axe), Is.Zero);
        Assert.That(owner.GetEquipmentCount(bow), Is.Zero);

        Assert.That(owner.TryUnequipWeapon(unit, true, out _), Is.True);
        Assert.That(unit.equippedWeapon, Is.SameAs(axe));
        Assert.That(unit.equippedProjectileWeapon, Is.Null);
        Assert.That(owner.GetEquipmentCount(bow), Is.EqualTo(1));
        Assert.That(owner.TryEquipUnit(unit, bow, out _), Is.True);
        Assert.That(owner.TryUnequipUnit(unit, EquipmentType.Weapon, out _), Is.True);
        Assert.That(unit.equippedWeapon, Is.Null);
        Assert.That(unit.equippedProjectileWeapon, Is.Null);
        Assert.That(owner.GetEquipmentCount(axe), Is.EqualTo(1));
        Assert.That(owner.GetEquipmentCount(bow), Is.EqualTo(1));
    }

    [Test]
    public void GarrisonCanReequipItsDefaultWeaponWithoutItsResearch()
    {
        var owner = CreateOwner();
        var unit = CreateCombatUnit(owner);
        Assert.That(band.TryAddToGarrison(unit), Is.True);
        var weapon = ScriptableObject.CreateInstance<EquipmentData>();
        var other = ScriptableObject.CreateInstance<EquipmentData>();
        var tech = ScriptableObject.CreateInstance<TechData>();
        objects.Add(weapon); objects.Add(other); objects.Add(tech);
        weapon.equipmentType = other.equipmentType = EquipmentType.Weapon;
        weapon.requiredTechs = other.requiredTechs = new[] { tech };
        unit.data.allowedEquipment.weapons = new[] { weapon, other };
        unit.data.defaultWeapon = weapon;
        unit.EquipItem(weapon);
        owner.AddEquipment(other);

        Assert.That(owner.TryUnequipWeapon(unit, false, out _), Is.True);
        Assert.That(owner.TryEquipUnit(unit, other, out _), Is.False);
        Assert.That(owner.TryEquipUnit(unit, weapon, out _), Is.True);
        Assert.That(unit.equippedWeapon, Is.SameAs(weapon));
        Assert.That(owner.GetEquipmentCount(weapon), Is.Zero);
    }

    [Test]
    public void TwoHandedRangedWeaponsReturnAndBlockShields()
    {
        var owner = CreateOwner();
        var unit = CreateCombatUnit(owner);
        var bow = ScriptableObject.CreateInstance<EquipmentData>();
        var shield = ScriptableObject.CreateInstance<EquipmentData>();
        objects.Add(bow); objects.Add(shield);
        bow.equipmentType = EquipmentType.Weapon;
        bow.usesProjectiles = true;
        bow.isTwoHanded = true;
        shield.equipmentType = EquipmentType.Shield;
        unit.data.allowedEquipment.weapons = new[] { bow };
        unit.data.allowedEquipment.shields = new[] { shield };
        owner.AddEquipment(bow); owner.AddEquipment(shield);

        Assert.That(owner.TryEquipUnit(unit, shield, out _), Is.True);
        Assert.That(owner.TryEquipUnit(unit, bow, out _), Is.True);
        Assert.That(unit.equippedShield, Is.Null);
        Assert.That(owner.GetEquipmentCount(shield), Is.EqualTo(1));
        Assert.That(owner.TryEquipUnit(unit, shield, out _), Is.False);
        Assert.That(owner.GetEquipmentCount(shield), Is.EqualTo(1));
    }

    [Test]
    public void StandardLoadoutChangesPreserveOrReturnBothWeaponSlots()
    {
        var owner = CreateOwner();
        var unit = CreateCombatUnit(owner);
        var spear = ScriptableObject.CreateInstance<EquipmentData>();
        var axe = ScriptableObject.CreateInstance<EquipmentData>();
        var bow = ScriptableObject.CreateInstance<EquipmentData>();
        objects.Add(spear); objects.Add(axe); objects.Add(bow);
        spear.equipmentType = axe.equipmentType = bow.equipmentType = EquipmentType.Weapon;
        bow.usesProjectiles = true;
        unit.data.allowedEquipment.weapons = new[] { spear, axe, bow };
        owner.AddEquipment(spear); owner.AddEquipment(axe); owner.AddEquipment(bow);
        Assert.That(owner.TryEquipUnit(unit, spear, out _), Is.True);
        Assert.That(owner.TryEquipUnit(unit, bow, out _), Is.True);
        var loadout = new UnitLoadoutTemplate();
        loadout.Set(EquipmentType.Weapon, axe);

        Assert.That(owner.TryApplyLoadout(new BaseUnit[] { unit }, loadout, out _), Is.True);
        Assert.That(unit.equippedWeapon, Is.SameAs(axe));
        Assert.That(unit.equippedProjectileWeapon, Is.SameAs(bow));
        Assert.That(owner.GetEquipmentCount(spear), Is.EqualTo(1));
        Assert.That(owner.GetEquipmentCount(bow), Is.Zero);

        loadout.Set(EquipmentType.Weapon, null);
        Assert.That(owner.TryApplyLoadout(new BaseUnit[] { unit }, loadout, out _), Is.True);
        Assert.That(unit.equippedWeapon, Is.Null);
        Assert.That(unit.equippedProjectileWeapon, Is.Null);
        Assert.That(owner.GetEquipmentCount(axe), Is.EqualTo(1));
        Assert.That(owner.GetEquipmentCount(bow), Is.EqualTo(1));
    }

    [Test]
    public void ReplacingCombatUnitPersistentIdRemovesOnlyItsOwnOldMapping()
    {
        var first = CreateCombatUnit(null);
        first.currentTileIndex = -1;
        first.RestorePersistentId("band-registry-old");
        first.RestorePersistentId("band-registry-new");
        Assert.That(UnitRegistry.GetByPersistentId("band-registry-old"), Is.Null);
        Assert.That(UnitRegistry.GetByPersistentId("band-registry-new"), Is.SameAs(first.gameObject));
        var replacement = CreateCombatUnit(null);
        replacement.currentTileIndex = -1;
        replacement.RestorePersistentId("band-registry-new");
        UnitRegistry.Unregister(first.gameObject);
        Assert.That(UnitRegistry.GetByPersistentId("band-registry-new"), Is.SameAs(replacement.gameObject));
        UnitRegistry.Unregister(replacement.gameObject);
        Assert.That(UnitRegistry.GetByPersistentId("band-registry-new"), Is.Null);
    }

    [Test]
    public void HungryAiForagesThenMovesEncampsAndQueuesDevelopmentInTheSameTurn()
    {
        var owner = CreateOwner();
        owner.food = 0;
        band.Data.baseFishingFood = 0;
        tileData[2].food = 5;
        var structure = ScriptableObject.CreateInstance<BandStructureData>();
        objects.Add(structure);
        structure.yields.food = 2;
        band.Data.allowedStructures.Add(structure);

        InvokePlanner(new AIPlanner(), "ExecuteBandDecisions", owner);

        Assert.That(owner.food, Is.EqualTo(8));
        Assert.That(band.HasForagedThisTurn, Is.True);
        Assert.That(band.CurrentTileIndex, Is.EqualTo(2));
        Assert.That(band.State, Is.EqualTo(BandState.Encamped));
        Assert.That(band.CurrentMovePoints, Is.Zero);
        Assert.That(band.QueuedStructure, Is.SameAs(structure));
    }

    [Test]
    public void AiMigratesAcrossMultipleTurnsToReachAvailableGatheringSupplies()
    {
        var owner = CreateOwner();
        tileData = new[]
        {
            Land(Biome.Plains), Land(Biome.Plains), Land(Biome.Plains), Land(Biome.Plains),
            Land(Biome.Plains), Land(Biome.Plains), Land(Biome.Plains), Land(Biome.Temperate)
        };
        SetField(tiles, "tiles", tileData);
        SetField(tiles, "neighbors", new[]
        {
            new[] { 1 }, new[] { 0, 2 }, new[] { 1, 3 }, new[] { 2, 4 },
            new[] { 3, 5 }, new[] { 4, 6 }, new[] { 5, 7 }, new[] { 6 }
        });
        var wood = ScriptableObject.CreateInstance<ResourceData>();
        objects.Add(wood);
        wood.name = "Distant gathering test";
        var bonusWood = ScriptableObject.CreateInstance<ResourceData>();
        objects.Add(bonusWood);
        band.Data.gatheringWood = bonusWood;
        owner.resourceStockpile[bonusWood] = 3;
        tileData[6].resource = wood;
        band.Data.gatherableResources.Add(new BandGatherableResource { resource = wood, amount = 2 });
        SetField(band, "state", BandState.Encamped);

        var previousGameManager = GameManager.Instance;
        var managerObject = new GameObject("AI gathering test manager");
        managerObject.SetActive(false);
        objects.Add(managerObject);
        var manager = managerObject.AddComponent<GameManager>();
        var instanceField = typeof(GameManager).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        instanceField.SetValue(null, manager);
        try
        {
            var planner = new AIPlanner();
            tileData[3].isMountain = true;
            Assert.That(InvokePlanner(null, "ChooseBandGatheringDestination", band, tiles, null, null), Is.EqualTo(-1));
            tileData[3].isMountain = false;

            InvokePlanner(planner, "ExecuteBandDecisions", owner);
            Assert.That(band.State, Is.EqualTo(BandState.Packed));
            Assert.That(band.CurrentTileIndex, Is.EqualTo(2));
            band.ResetForNewTurn();
            InvokePlanner(planner, "ExecuteBandDecisions", owner);
            Assert.That(band.CurrentTileIndex, Is.EqualTo(5));
            band.ResetForNewTurn();
            InvokePlanner(planner, "ExecuteBandDecisions", owner);
            Assert.That(band.CurrentTileIndex, Is.EqualTo(6));
            Assert.That(band.State, Is.EqualTo(BandState.Encamped));
            Assert.That(owner.GetResourceCount(wood), Is.EqualTo(2));
        }
        finally
        {
            instanceField.SetValue(null, previousGameManager);
        }
    }

    [Test]
    public void AiSkipsGatheringSearchWhenAllMaterialReservesAreFull()
    {
        var owner = CreateOwner();
        var wood = ScriptableObject.CreateInstance<ResourceData>();
        objects.Add(wood);
        band.Data.gatheringWood = wood;
        band.Data.gatherableResources.Add(new BandGatherableResource { resource = wood, amount = 2 });
        owner.resourceStockpile[wood] = 3;

        var previousGameManager = GameManager.Instance;
        var managerObject = new GameObject("AI gathering reserve test manager");
        managerObject.SetActive(false);
        objects.Add(managerObject);
        var manager = managerObject.AddComponent<GameManager>();
        var instanceField = typeof(GameManager).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        instanceField.SetValue(null, manager);
        try
        {
            var method = typeof(AIPlanner).GetMethod("ChooseBandGatheringDestination", BindingFlags.Static | BindingFlags.NonPublic);
            var choose = (System.Func<Band, TileSystem, TileOccupancyManager, DangerMap, int>)
                System.Delegate.CreateDelegate(typeof(System.Func<Band, TileSystem, TileOccupancyManager, DangerMap, int>), method);
            Assert.That(choose(band, tiles, null, null), Is.EqualTo(-1));
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 50; i++)
                choose(band, tiles, null, null);
            long allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.LessThan(4096));

            owner.resourceStockpile[wood] = 2;
            Assert.That(choose(band, tiles, null, null), Is.EqualTo(band.CurrentTileIndex));
        }
        finally
        {
            instanceField.SetValue(null, previousGameManager);
        }
    }

    [Test]
    public void AiTravelUsesMultipleStepsAndLeavesTimeToEncampWhenPossible()
    {
        CreateOwner();

        InvokePlanner(null, "MoveBandTowards", band, 3);

        Assert.That(band.CurrentTileIndex, Is.EqualTo(3));
        Assert.That(band.CurrentMovePoints, Is.EqualTo(1));
        Assert.That(band.Encamp(), Is.True);
    }

    [Test]
    public void BandPathAvoidsNewlyOccupiedTilesEvenAfterAnEarlierQueryThisTurn()
    {
        var occupancy = CreateOccupancy();
        Assert.That(movement.FindPathForBand(band, 4), Is.EqualTo(new[] { 2, 3, 4 }));
        var blocker = CreateCombatUnit(null);
        occupancy.SetOccupant(2, blocker.gameObject, TileLayer.Surface);

        Assert.That(movement.FindPathForBand(band, 4), Is.EqualTo(new[] { 1, 4 }));
        occupancy.SetOccupant(4, blocker.gameObject, TileLayer.Surface);
        Assert.That(movement.FindPathForBand(band, 4), Is.Null);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void AiDeploysSurplusButKeepsOneDefenderAndDoesNotReplaceAnExistingArmy(bool blocked)
    {
        var owner = CreateOwner();
        var occupancy = CreateOccupancy();
        var first = CreateCombatUnit(owner);
        var second = CreateCombatUnit(owner);
        var third = CreateCombatUnit(owner);
        Assert.That(band.TryAddToGarrison(first), Is.True);
        Assert.That(band.TryAddToGarrison(second), Is.True);
        Assert.That(band.TryAddToGarrison(third), Is.True);
        CombatUnit existing = null;
        if (blocked)
        {
            existing = CreateCombatUnit(owner);
            Assert.That(occupancy.TryAddAlongsideCamp(0, TileLayer.Surface, existing.gameObject), Is.EqualTo(1));
        }

        InvokePlanner(null, "DeployCampArmies", owner);

        Assert.That(first.isStored, Is.True);
        Assert.That(band.Garrison.Count, Is.EqualTo(blocked ? 3 : 1));
        Assert.That(second.isStored, Is.EqualTo(blocked));
        Assert.That(third.isStored, Is.EqualTo(blocked));
        if (blocked)
            Assert.That(occupancy.GetAllOccupantObjects(0, TileLayer.Surface), Does.Contain(existing.gameObject));
        else
        {
            Assert.That(second.MilitaryFormationId, Is.EqualTo(third.MilitaryFormationId));
            Assert.That(occupancy.GetAllOccupantObjects(0, TileLayer.Surface), Does.Contain(second.gameObject));
            Assert.That(second.currentTileIndex, Is.Zero);
            Assert.That(UnitRegistry.GetObject(second.gameObject.GetRuntimeId()), Is.SameAs(second.gameObject));
        }
    }

    [Test]
    public void AiDeploysTheHunterInsteadOfKeepingItInCampWhenAnotherDefenderIsAvailable()
    {
        var owner = CreateOwner();
        CreateOccupancy();
        var hunter = CreateCombatUnit(owner);
        hunter.data.huntingFoodBonusPct = .25f;
        var guard = CreateCombatUnit(owner);
        Assert.That(band.TryAddToGarrison(hunter), Is.True);
        Assert.That(band.TryAddToGarrison(guard), Is.True);

        InvokePlanner(null, "DeployCampArmies", owner);

        Assert.That(band.Garrison, Does.Contain(guard));
        Assert.That(band.Garrison, Has.No.Member(hunter));
        Assert.That(hunter.isStored, Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CombatAiSeesOwnerlessCrisisRaidersWithOrWithoutCachedContext(bool useContext)
    {
        var owner = CreateOwner();
        var attacker = CreateCombatUnit(owner);
        var raider = CreateCombatUnit(null);
        raider.data.unitType = CombatCategory.Spearman;
        raider.crisisActorTags = CrisisActorTag.Barbarian;
        raider.currentTileIndex = 2;
        AIContext context = null;
        if (useContext)
        {
            context = new AIContext();
            typeof(AIContext).GetMethod("BuildThreatSummary", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(context, new object[] { owner, Planet, new List<Civilization> { owner } });
            Assert.That(context.GetEnemyCombatUnits(Planet), Does.Contain(raider));
        }
        var commands = new List<AICommand>();
        typeof(TacticalEvaluator).GetMethod("GenerateAttacks", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { attacker, owner, new DangerMap(), commands, false, context, new CandidateGenerationBudget(64, 0) });
        Assert.That(commands.Exists(command => command is AIAttackCommand attack && attack.target == raider), Is.True);
    }

    [TestCase(AnimalBehaviorType.Prey, false)]
    [TestCase(AnimalBehaviorType.Neutral, false)]
    [TestCase(AnimalBehaviorType.Predator, true)]
    public void IncrementalDangerIgnoresHarmlessAnimalsButTracksPredators(AnimalBehaviorType behavior, bool dangerous)
    {
        var owner = CreateOwner();
        var animal = CreateCombatUnit(null);
        animal.data.unitType = CombatCategory.Animal;
        animal.data.animalBehavior = behavior;
        var danger = new DangerMap();
        danger.Generate(owner, Planet);
        try
        {
            var args = new GameEventManager.UnitMovementEventArgs();
            args.Setup(animal, 0, 2, 1);
            typeof(DangerMap).GetMethod("OnUnitMoved", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(danger, new object[] { args });
            Assert.That(danger.GetDanger(2) > 0f, Is.EqualTo(dangerous));
        }
        finally { danger.Unsubscribe(); }
    }

    [Test]
    public void MovingThreatReusesItsContributionsWithoutLeavingStaleDanger()
    {
        var danger = new DangerMap();
        danger.Generate(CreateOwner(), Planet);
        try
        {
            danger.UpdateThreat(1234, 0, 10f, 1, 1f);
            danger.UpdateThreat(1234, 4, 10f, 1, 1f);
            Assert.That(danger.GetDanger(0), Is.Zero);
            Assert.That(danger.GetDanger(4), Is.EqualTo(10f));

            long before = System.GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
                danger.UpdateThreat(1234, (i & 1) == 0 ? 0 : 4, 10f, 1, 1f);
            long allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.LessThan(2048), "Moving an existing threat should not allocate a new contribution list each time.");
            Assert.That(danger.GetDanger(0), Is.Zero);
            Assert.That(danger.GetDanger(4), Is.EqualTo(10f));
        }
        finally { danger.Unsubscribe(); }
    }

    [Test]
    public void AiCanSplinterBeforeHavingAnyCities()
    {
        var owner = CreateOwner();
        GrantLanguage(owner);
        band.Data.baseFishingFood = 0;
        SetField(band, "population", 40);

        InvokePlanner(new AIPlanner(), "ExecuteBandDecisions", owner);
        if (owner.bands.Count > 1) objects.Add(owner.bands[1].gameObject);

        Assert.That(owner.cities, Is.Empty);
        Assert.That(owner.bands, Has.Count.EqualTo(2));
        Assert.That(band.Population, Is.EqualTo(20));
        Assert.That(owner.bands[1].Population, Is.EqualTo(20));
        Assert.That(band.HasForagedThisTurn, Is.True);
        Assert.That(owner.food, Is.EqualTo(108));
    }

    private void GrantLanguage(Civilization owner)
    {
        var language = ScriptableObject.CreateInstance<CultureData>();
        objects.Add(language);
        language.grantedBandCap = 2;
        owner.researchedCultures.Add(language);
    }

    private Civilization CreateOwner()
    {
        var ownerObject = new GameObject("BandActionTestOwner");
        objects.Add(ownerObject);
        var owner = ownerObject.AddComponent<Civilization>();
        owner.food = 100;
        SetField(band, "owner", owner);
        SetField(band, "population", 25);
        owner.bands.Add(band);
        band.Data.baseFoodConsumptionPerTurn = 2;
        band.Data.canFoundSettlement = false;
        band.Data.packedYields = new BandYieldSet { food = 1 };
        band.Data.encampedYields = new BandYieldSet { food = 2, production = 2 };
        owner.RecalculateCachedYieldRates();
        return owner;
    }

    private TileOccupancyManager CreateOccupancy()
    {
        var occupancyObject = new GameObject("BandActionTestOccupancy");
        objects.Add(occupancyObject);
        var occupancy = occupancyObject.AddComponent<TileOccupancyManager>();
        occupancy.planetIndex = Planet;
        occupancy.Initialize(tileData.Length);
        UnitRegistry.Register(band.gameObject);
        occupancy.SetOccupant(0, band.gameObject, TileLayer.Surface);
        return occupancy;
    }

    private CombatUnit CreateCombatUnit(Civilization owner)
    {
        var unitObject = new GameObject("BandActionTestUnit");
        objects.Add(unitObject);
        var unit = unitObject.AddComponent<CombatUnit>();
        var data = ScriptableObject.CreateInstance<CombatUnitData>();
        objects.Add(data);
        data.baseAttack = 4;
        data.baseMeleeAttack = 4;
        data.baseHealth = 20;
        data.baseMovePoints = 3;
        data.baseRange = 1;
        typeof(CombatUnit).GetProperty(nameof(CombatUnit.data)).SetValue(unit, data);
        typeof(BaseUnit).GetProperty(nameof(BaseUnit.owner)).SetValue(unit, owner);
        unit.planetIndex = Planet;
        unit.currentTileIndex = 0;
        typeof(BaseUnit).GetProperty(nameof(BaseUnit.currentHealth)).SetValue(unit, 20);
        owner?.combatUnits.Add(unit);
        unit.RegisterToRegistry();
        return unit;
    }

    private static object InvokePlanner(AIPlanner planner, string method, params object[] args)
    {
        return typeof(AIPlanner).GetMethod(method, BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(planner, args);
    }
}
