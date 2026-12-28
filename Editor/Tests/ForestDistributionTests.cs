#if UNITY_EDITOR
using NUnit.Framework;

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
}
#endif
