#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;

public class ForestDistributionTests
{
    [Test]
    public void DistributionValuesAreStableForTheSamePlanetSeedAndTile()
    {
        const int seed = 98421;
        const int tile = 172;

        Assert.AreEqual(
            ForestDistribution.Hash(seed, tile, 3),
            ForestDistribution.Hash(seed, tile, 3));
        Assert.AreEqual(
            ForestDistribution.UnitValue(seed, tile, 3),
            ForestDistribution.UnitValue(seed, tile, 3));
        Assert.That(ForestDistribution.UnitValue(seed, tile, 3), Is.InRange(0f, 1f));
        Assert.AreNotEqual(
            ForestDistribution.UnitValue(seed, tile, 3),
            ForestDistribution.UnitValue(seed, tile + 1, 3));
    }

    [Test]
    public void TreeCountStaysWithinProfileBoundsAndIsTileStable()
    {
        const int seed = -247;
        const int tile = 881;
        int count = ForestDistribution.TreeCount(4, 9, seed, tile);

        Assert.That(count, Is.InRange(4, 9));
        Assert.AreEqual(count, ForestDistribution.TreeCount(4, 9, seed, tile));
        Assert.AreEqual(0, ForestDistribution.TreeCount(-5, -1, seed, tile));
    }

    [Test]
    public void DefaultVegetationModelsStayWithinTheirBiomeFamilies()
    {
        List<VegetationModelEntry> models = VegetationDatabase.CreateDefaultModelSlots();
        VegetationModelEntry Find(string id) => models.Find(model => model.id == id);

        Assert.That(Find("Conifer Tree 1").AllowsBiome(Biome.Temperate), Is.False);
        Assert.That(Find("Conifer Tree 1").AllowsBiome(Biome.Tundra), Is.True);
        Assert.That(Find("Temperate Bush 1").AllowsBiome(Biome.Tundra), Is.False);
        Assert.That(Find("Savanna Bush 1").AllowsBiome(Biome.Temperate), Is.False);
        Assert.That(Find("Tropical Bush 1").AllowsBiome(Biome.Temperate), Is.False);
    }

    [TestCase("Jungle", Biome.Tropical, 14, 18)]
    [TestCase("Wood", Biome.Savannah, 1, 3)]
    [TestCase("Wood", Biome.Swamp, 2, 4)]
    public void CampaignForestResourcesHaveMatchingTreesAndNoLegacyPrefab(
        string resourceName, Biome biome, int minTrees, int maxTrees)
    {
        const string root = "Assets/Scripts Repo/";
        var database = AssetDatabase.LoadAssetAtPath<VegetationDatabase>(root + "Vegetation/Vegetation Database.asset");
        var resource = AssetDatabase.LoadAssetAtPath<ResourceData>(root + $"Resources and New Icons/{resourceName}.asset");

        Assert.That(resource.allowedBiomes, Does.Contain(biome));
        Assert.That(resource.hideCampaignVisual, Is.True);
        Assert.That(database.IsWoodResource(resource), Is.True);
        Assert.That(database.models.Exists(model => model.category == VegetationCategory.Tree &&
            model.IsAssigned && model.AllowsBiome(biome)), Is.True);
        var range = database.GetForestTreeRange(biome);
        Assert.That(range.x, Is.EqualTo(minTrees));
        Assert.That(range.y, Is.EqualTo(maxTrees));
        if (biome == Biome.Savannah || biome == Biome.Swamp)
            Assert.That(resource.GetSpawnChance(biome), Is.GreaterThan(0f).And.LessThan(resource.GetSpawnChance(Biome.Temperate)));
    }
}
#endif
