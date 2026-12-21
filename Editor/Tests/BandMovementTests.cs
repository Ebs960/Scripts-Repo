using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class BandMovementTests
{
    private const int Planet = 987654;
    private readonly List<Object> objects = new List<Object>();
    private TileSystem tiles;
    private UnitMovementController movement;
    private UnitMovementController previousMovement;
    private Band band;
    private HexTileData[] tileData;

    private static void SetField(object target, string name, object value)
    {
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
    }

    [SetUp]
    public void SetUp()
    {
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

        var instanceField = typeof(UnitMovementController).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        previousMovement = UnitMovementController.Instance;
        instanceField.SetValue(null, null);
        var movementObject = new GameObject("BandMovementTestController");
        objects.Add(movementObject);
        movement = movementObject.AddComponent<UnitMovementController>();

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
}
