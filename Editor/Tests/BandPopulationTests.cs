using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class BandPopulationTests
{
    private readonly List<Object> objects = new List<Object>();
    private Band band;
    private BandData data;
    private Civilization owner;

    private static void SetField(object target, string name, object value)
    {
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
    }

    [SetUp]
    public void SetUp()
    {
        var bandObject = new GameObject("BandPopulationTestBand");
        objects.Add(bandObject);
        band = bandObject.AddComponent<Band>();

        data = ScriptableObject.CreateInstance<BandData>();
        objects.Add(data);
        data.startingPopulation = 25;
        data.baseFoodConsumptionPerTurn = 2;
        data.populationPerFoodUnit = 10;
        data.starvationGraceTurns = 1;
        data.populationLossPctPerStarvingTurn = .2f;
        data.collapseAfterStarvationTurns = 8;
        SetField(band, "data", data);
        SetField(band, "population", 25);

        var ownerObject = new GameObject("BandPopulationTestOwner");
        objects.Add(ownerObject);
        owner = ownerObject.AddComponent<Civilization>();
        owner.food = 100;
        SetField(band, "owner", owner);
        owner.bands.Add(band);
    }

    [TearDown]
    public void TearDown()
    {
        for (int i = objects.Count - 1; i >= 0; i--)
            if (objects[i] != null) Object.DestroyImmediate(objects[i]);
        objects.Clear();
    }

    [Test]
    public void SocialTechnologiesUnlockTwoThenThreeBandsAndNeverMore()
    {
        data.canSplinterNewBand = true;
        SetField(band, "population", data.splinterMinimumPopulation);
        SetField(band, "currentMovePoints", data.splinterMovementCost);
        int population = band.Population;
        int movement = band.CurrentMovePoints;

        Assert.That(band.CanSplinterNewBand(out string reason), Is.False);
        Assert.That(reason, Does.Contain("Band cap reached (1/1)"));
        Assert.That(band.SplinterNewBand(-1, out _), Is.Null);
        Assert.That(band.Population, Is.EqualTo(population));
        Assert.That(band.CurrentMovePoints, Is.EqualTo(movement));

        var language = UnityEditor.AssetDatabase.LoadAssetAtPath<CultureData>(
            "Assets/Scripts Repo/Culture/Paleolithic Age/Language.asset");
        var storytelling = UnityEditor.AssetDatabase.LoadAssetAtPath<CultureData>(
            "Assets/Scripts Repo/Culture/Paleolithic Age/Storytelling.asset");
        Assert.That(language, Is.Not.Null);
        Assert.That(storytelling, Is.Not.Null);
        owner.researchedCultures.Add(language);
        Assert.That(band.CanSplinterNewBand(out _), Is.True);

        var secondObject = new GameObject("Second capped Band");
        objects.Add(secondObject);
        var second = secondObject.AddComponent<Band>();
        owner.RegisterBand(second);
        Assert.That(band.CanSplinterNewBand(out reason), Is.False);
        Assert.That(reason, Does.Contain("Band cap reached (2/2)"));

        owner.researchedCultures.Add(storytelling);
        Assert.That(band.CanSplinterNewBand(out _), Is.True);
        var thirdObject = new GameObject("Third capped Band");
        objects.Add(thirdObject);
        var third = thirdObject.AddComponent<Band>();
        owner.RegisterBand(third);
        Assert.That(band.CanSplinterNewBand(out reason), Is.False);
        Assert.That(reason, Does.Contain("Band cap reached (3/3)"));
        var extraBonus = ScriptableObject.CreateInstance<CultureData>();
        objects.Add(extraBonus);
        extraBonus.grantedBandCap = 10;
        owner.researchedCultures.Add(extraBonus);
        Assert.That(band.CanSplinterNewBand(out _), Is.False);

        owner.UnregisterBand(second);
        Assert.That(band.CanSplinterNewBand(out _), Is.True);
    }

    [Test]
    public void StructureGrowthAppliesOnceAndHonorsPackedActivity()
    {
        var packedStructure = ScriptableObject.CreateInstance<BandStructureData>();
        objects.Add(packedStructure);
        packedStructure.populationGrowthBonus = 2;
        packedStructure.activeWhilePacked = true;

        var inactiveStructure = ScriptableObject.CreateInstance<BandStructureData>();
        objects.Add(inactiveStructure);
        inactiveStructure.populationGrowthBonus = 4;

        SetField(band, "builtStructures", new List<BandStructureData> { packedStructure, inactiveStructure });
        data.positiveFoodSurplusGrowthBonus = 0;
        Assert.That(band.PopulationGrowthPerTurn, Is.Zero);

        band.ProcessFoodUpkeep(false);
        Assert.That(band.Population, Is.EqualTo(25));

        band.ProcessFoodUpkeep(false, false);
        Assert.That(band.Population, Is.EqualTo(25));

        SetField(band, "state", BandState.Encamped);
        Assert.That(band.PopulationGrowthPerTurn, Is.EqualTo(7));
        band.ProcessFoodUpkeep(false);
        Assert.That(band.Population, Is.EqualTo(26));
        Assert.That(band.PopulationGrowthProgress, Is.EqualTo(2));
        Assert.That(owner.food, Is.EqualTo(95));
    }

    [Test]
    public void GrowthProgressRequiresFoodAndResumesWhenCapacityIncreases()
    {
        data.positiveFoodSurplusGrowthBonus = 0;
        data.encampedGrowthPointsPerTurn = 2;
        var shelter = ScriptableObject.CreateInstance<BandStructureData>();
        objects.Add(shelter);
        shelter.populationCapacityBonus = 1;
        SetField(band, "builtStructures", new List<BandStructureData> { shelter });
        SetField(band, "state", BandState.Encamped);
        band.ProcessFoodUpkeep(false);
        Assert.That(band.Population, Is.EqualTo(25));
        Assert.That(band.PopulationGrowthProgress, Is.EqualTo(2));

        owner.food = 4;
        band.ProcessFoodUpkeep(false);
        Assert.That(band.PopulationGrowthProgress, Is.EqualTo(2));
        Assert.That(band.Population, Is.EqualTo(25));

        owner.food = 5;
        band.ProcessFoodUpkeep(false);
        Assert.That(band.Population, Is.EqualTo(25));
        Assert.That(band.PopulationGrowthProgress, Is.EqualTo(4));

        owner.food = 10;
        band.ProcessFoodUpkeep(false);
        Assert.That(band.Population, Is.EqualTo(26));
        Assert.That(band.PopulationGrowthProgress, Is.EqualTo(1));
        Assert.That(owner.food, Is.EqualTo(5));

        SetField(band, "population", band.MaximumPopulation);
        SetField(band, "populationGrowthProgress", 4);
        band.ProcessFoodUpkeep(false);
        Assert.That(band.PopulationGrowthProgress, Is.EqualTo(4));
        shelter.populationCapacityBonus = 2;
        band.ProcessFoodUpkeep(false);
        Assert.That(band.Population, Is.EqualTo(band.MaximumPopulation));
        Assert.That(band.PopulationGrowthProgress, Is.EqualTo(1));
    }

    [Test]
    public void StarvationUsesGraceAndPercentageLossThenRecoveryResetsTheCounter()
    {
        band.ProcessFoodUpkeep(true);
        Assert.That(band.ConsecutiveStarvationTurns, Is.EqualTo(1));
        Assert.That(band.Population, Is.EqualTo(25));

        band.ProcessFoodUpkeep(true);
        Assert.That(band.ConsecutiveStarvationTurns, Is.EqualTo(2));
        Assert.That(band.Population, Is.EqualTo(20));

        band.ProcessFoodUpkeep(false, false);
        Assert.That(band.ConsecutiveStarvationTurns, Is.Zero);
        Assert.That(band.Population, Is.EqualTo(20));
    }

    [Test]
    public void RecoveringFoodMidTurnDoesNotResetStarvationUntilUpkeepIsPaid()
    {
        var structure = ScriptableObject.CreateInstance<BandStructureData>();
        objects.Add(structure);
        structure.populationGrowthBonus = 3;
        structure.activeWhilePacked = true;
        SetField(band, "builtStructures", new List<BandStructureData> { structure });

        owner.food = -1;
        owner.famineActive = true;
        band.ProcessFoodUpkeep(true);
        owner.AddFood(2);

        Assert.That(band.ConsecutiveStarvationTurns, Is.EqualTo(1));
        Assert.That(owner.famineActive, Is.True);
        Assert.That(band.Population, Is.EqualTo(25));

        SetField(band, "state", BandState.Encamped);
        data.positiveFoodSurplusGrowthBonus = 0;
        owner.food = 100;
        owner.famineActive = false;
        band.ProcessFoodUpkeep(false);
        Assert.That(band.ConsecutiveStarvationTurns, Is.Zero);
        Assert.That(band.PopulationGrowthProgress, Is.EqualTo(4));
    }

    [Test]
    public void GrowthSurplusUsesTurnFoodChangesInsteadOfStockpiledFood()
    {
        SetField(band, "state", BandState.Encamped);
        owner.RestoreFoodOperatingState(owner.food, 0);
        int upkeep = owner.GetFoodConsumptionPerTurn();
        Assert.That(owner.FoodSurplusForPopulationGrowth, Is.EqualTo(-upkeep));

        owner.AddFood(upkeep + 1);
        Assert.That(owner.FoodSurplusForPopulationGrowth, Is.EqualTo(1));

        owner.food -= 2;
        Assert.That(owner.FoodSurplusForPopulationGrowth, Is.EqualTo(-1));
        owner.RestoreFoodOperatingState(owner.FoodOperatingPeriodStart, owner.LastFoodOperatingSurplus);
        Assert.That(owner.FoodSurplusForPopulationGrowth, Is.EqualTo(-1));
    }

    [Test]
    public void GrowthReportsWhyItIsSuspended()
    {
        Assert.That(band.PopulationGrowthSuspensionReason, Is.EqualTo("Encamp to grow"));
        SetField(band, "state", BandState.Encamped);
        owner.food = 0;
        Assert.That(band.PopulationGrowthSuspensionReason, Is.EqualTo("Not enough food for growth"));
        owner.famineActive = true;
        Assert.That(band.PopulationGrowthSuspensionReason, Is.EqualTo("Starvation"));
    }

    [Test]
    public void WinterAttritionUsesActiveStructureResistance()
    {
        var shelter = ScriptableObject.CreateInstance<BandStructureData>();
        objects.Add(shelter);
        shelter.winterAttritionResistance = 2;
        SetField(band, "builtStructures", new List<BandStructureData> { shelter });

        SetField(band, "state", BandState.Encamped);
        band.ApplyWinterAttrition(2);
        Assert.That(band.Population, Is.EqualTo(25));

        SetField(band, "state", BandState.Packed);
        band.ApplyWinterAttrition(1);
        Assert.That(band.Population, Is.EqualTo(24));
    }

    [Test]
    public void HuntingStructureBonusIsActiveOnlyAtAnEncampedBand()
    {
        var trapperHut = ScriptableObject.CreateInstance<BandStructureData>();
        objects.Add(trapperHut);
        trapperHut.huntingYieldBonus = 2;
        SetField(band, "builtStructures", new List<BandStructureData> { trapperHut });

        Assert.That(band.HuntingYieldBonus, Is.Zero);
        SetField(band, "state", BandState.Encamped);
        Assert.That(band.HuntingYieldBonus, Is.EqualTo(2));
    }

    [Test]
    public void HuntingSupportRespectsStructureRadiusAndRequiresEncampment()
    {
        var hut = ScriptableObject.CreateInstance<BandStructureData>();
        objects.Add(hut);
        hut.huntingYieldBonus = 2;
        hut.trappingYieldBonus = 4;
        hut.huntingSupportRadius = 8;
        SetField(band, "builtStructures", new List<BandStructureData> { hut });
        Assert.That(band.GetHuntingSupportBonus(8, false), Is.Zero);
        SetField(band, "state", BandState.Encamped);
        Assert.That(band.GetHuntingSupportBonus(8, false), Is.EqualTo(2));
        Assert.That(band.GetHuntingSupportBonus(8, true), Is.EqualTo(4));
        Assert.That(band.GetHuntingSupportBonus(9, false), Is.Zero);
    }

    [Test]
    public void ShelterUpgradeReplacesItsPredecessorAndRestoresLegacySaves()
    {
        var shelter = ScriptableObject.CreateInstance<BandStructureData>();
        var tents = ScriptableObject.CreateInstance<BandStructureData>();
        objects.Add(shelter);
        objects.Add(tents);
        shelter.populationCapacityBonus = 10;
        shelter.winterAttritionResistance = 4;
        tents.upgradesStructure = shelter;
        tents.populationCapacityBonus = 20;
        tents.winterAttritionResistance = 6;
        SetField(band, "state", BandState.Encamped);
        SetField(band, "builtStructures", new List<BandStructureData> { shelter });
        SetField(band, "queuedStructure", tents);
        band.ProcessProduction(tents.productionCost);
        Assert.That(band.HasBuiltStructure(shelter), Is.True);
        Assert.That(band.BuiltStructures, Has.Count.EqualTo(1));
        Assert.That(band.BuiltStructures[0], Is.SameAs(tents));
        Assert.That(band.MaximumPopulation, Is.EqualTo(data.maximumPopulation + 20));
        Assert.That(band.WinterAttritionResistance, Is.EqualTo(6));

        band.RestoreState("shelter-test", BandState.Encamped, 25, 0, 0, 0,
            new[] { shelter, tents }, null, null, 0);
        Assert.That(band.BuiltStructures, Has.Count.EqualTo(1));
        Assert.That(band.BuiltStructures[0], Is.SameAs(tents));
        Assert.That(band.MaximumPopulation, Is.EqualTo(data.maximumPopulation + 20));
    }

    [Test]
    public void LegacySaveDefaultsMissingPopulationAndTransfersLocalFood()
    {
        var legacy = JsonUtility.FromJson<BandSaveData>("{\"foodReserve\":7,\"consecutiveStarvationTurns\":2}");

        band.RestoreState(legacy.persistentId, legacy.state, legacy.population, legacy.foodReserve,
            legacy.consecutiveStarvationTurns, legacy.movementPoints, null, null, null, 0);

        Assert.That(band.Population, Is.EqualTo(data.startingPopulation));
        Assert.That(band.ConsecutiveStarvationTurns, Is.EqualTo(2));
        Assert.That(owner.food, Is.EqualTo(107));

        band.RestoreState("new-save", BandState.Encamped, 41, 0, 0, 0, null, null, null, 0, false, 3);
        Assert.That(band.Population, Is.EqualTo(41));
        Assert.That(band.PopulationGrowthProgress, Is.EqualTo(3));
        Assert.That(owner.food, Is.EqualTo(107));
    }

    [Test]
    public void GarrisonUpkeepRemainsInUnitConsumptionAndCapacityIncludesStructureBonus()
    {
        var structure = ScriptableObject.CreateInstance<BandStructureData>();
        objects.Add(structure);
        structure.garrisonCapacityBonus = 1;
        SetField(band, "builtStructures", new List<BandStructureData> { structure });

        var unitObject = new GameObject("BandPopulationTestGarrison");
        objects.Add(unitObject);
        var unit = unitObject.AddComponent<CombatUnit>();
        var unitData = ScriptableObject.CreateInstance<CombatUnitData>();
        objects.Add(unitData);
        unitData.foodConsumptionPerTurn = 3;
        typeof(CombatUnit).GetProperty(nameof(CombatUnit.data)).SetValue(unit, unitData);
        typeof(BaseUnit).GetProperty(nameof(BaseUnit.owner)).SetValue(unit, owner);
        unit.currentTileIndex = -1;
        owner.combatUnits.Add(unit);

        Assert.That(band.GarrisonCapacity, Is.EqualTo(data.baseGarrisonCapacity + 1));
        Assert.That(band.TryAddToGarrison(unit), Is.True);

        var consumption = owner.GetFoodConsumptionBreakdown();
        Assert.That(consumption.units, Is.EqualTo(3));
        Assert.That(consumption.bands, Is.EqualTo(band.FoodRequiredPerTurn));
        Assert.That(consumption.total, Is.EqualTo(3 + band.FoodRequiredPerTurn));
    }

    [Test]
    public void FinishedRecruitmentRemainsQueuedWhileGarrisonIsFull()
    {
        SetField(band, "state", BandState.Encamped);
        data.baseGarrisonCapacity = 1;
        var recruit = ScriptableObject.CreateInstance<CombatUnitData>();
        objects.Add(recruit);
        recruit.bandProductionCost = 5;
        SetField(band, "queuedUnit", recruit);
        SetField(band, "productionProgress", 4);
        var unitObject = new GameObject("Occupied garrison slot");
        objects.Add(unitObject);
        var unit = unitObject.AddComponent<CombatUnit>();
        SetField(band, "garrison", new List<CombatUnit> { unit });

        band.ProcessProduction(3);

        Assert.That(band.QueuedUnit, Is.SameAs(recruit));
        Assert.That(band.ProductionProgress, Is.EqualTo(5));
        Assert.That(band.GetProductionBlockedReason(), Does.Contain("Garrison full"));
    }
}
