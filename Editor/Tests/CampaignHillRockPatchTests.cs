using System.Reflection;
using NUnit.Framework;

public sealed class CampaignHillRockPatchTests
{
    [Test]
    public void HillRockMaskOnlyIncludesDryLandHillTiles()
    {
        MethodInfo eligibility = typeof(HexMapChunkManager).GetMethod(
            "IsHillRockEligible", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.That(eligibility, Is.Not.Null);

        bool IsEligible(HexTileData tile) => (bool)eligibility.Invoke(null, new object[] { tile });

        Assert.That(IsEligible(new HexTileData { isLand = true, elevationTier = ElevationTier.Hill }), Is.True);
        Assert.That(IsEligible(new HexTileData { isLand = true, elevationTier = ElevationTier.Mountain }), Is.False);
        Assert.That(IsEligible(new HexTileData { isLand = true, elevationTier = ElevationTier.Hill, isRiver = true }), Is.False);
        Assert.That(IsEligible(new HexTileData { isLand = false, elevationTier = ElevationTier.Hill }), Is.False);
        Assert.That(IsEligible(null), Is.False);
    }
}
