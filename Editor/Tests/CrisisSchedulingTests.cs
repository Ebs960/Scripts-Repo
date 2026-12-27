using NUnit.Framework;
using UnityEngine;
using System.Reflection;

public sealed class CrisisSchedulingTests
{
    private CrisisData crisis;

    [SetUp]
    public void SetUp()
    {
        crisis = ScriptableObject.CreateInstance<CrisisData>();
    }

    [TearDown]
    public void TearDown()
    {
        if (crisis != null)
            Object.DestroyImmediate(crisis);
    }

    [Test]
    public void OneTimeCrisisCannotRepeatFromOccurrenceOrLegacyHistory()
    {
        Assert.IsTrue(CrisisOccurrenceRules.CanTrigger(crisis, null, 10));
        Assert.IsFalse(CrisisOccurrenceRules.CanTrigger(crisis, null, 10, presentInLegacyHistory: true));
        Assert.IsFalse(CrisisOccurrenceRules.CanTrigger(crisis,
            new CrisisOccurrenceRecord { occurrenceCount = 1 }, 10));
    }

    [Test]
    public void RepeatableCrisisHonorsCooldownAndMaximumOccurrences()
    {
        crisis.repeatMode = CrisisData.CrisisRepeatMode.Repeatable;
        crisis.cooldownTurns = 4;
        crisis.maximumOccurrences = 2;
        var record = new CrisisOccurrenceRecord { occurrenceCount = 1, lastResolutionTurn = 10 };

        Assert.IsFalse(CrisisOccurrenceRules.CanTrigger(crisis, record, 13));
        Assert.IsTrue(CrisisOccurrenceRules.CanTrigger(crisis, record, 14));
        record.occurrenceCount = 2;
        Assert.IsFalse(CrisisOccurrenceRules.CanTrigger(crisis, record, 20));
    }

    [Test]
    public void LegacyRepeatableHistoryOnlyAllowsRepeatWithoutCooldown()
    {
        crisis.repeatMode = CrisisData.CrisisRepeatMode.Repeatable;
        crisis.maximumOccurrences = 2;
        Assert.IsTrue(CrisisOccurrenceRules.CanTrigger(crisis, null, 10, presentInLegacyHistory: true));
        crisis.cooldownTurns = 1;
        Assert.IsFalse(CrisisOccurrenceRules.CanTrigger(crisis, null, 10, presentInLegacyHistory: true));
    }

    [Test]
    public void ExplicitPriorityPrecedesWindowAndNameTiebreakers()
    {
        var ordinary = ScriptableObject.CreateInstance<CrisisData>();
        try
        {
            crisis.crisisName = "Later";
            crisis.earliestTurn = 10;
            crisis.automaticSchedulingPriority = 100;
            ordinary.crisisName = "Earlier";
            ordinary.earliestTurn = 0;

            Assert.Less(CrisisSchedulingPriority.Compare(crisis, ordinary), 0);
        }
        finally
        {
            Object.DestroyImmediate(ordinary);
        }
    }

    [TestCase(CrisisData.CrisisMechanic.None, 13)]
    [TestCase(CrisisData.CrisisMechanic.AsteroidCountdown, 14)]
    public void DurationExpiresAfterAllIntendedTurns(CrisisData.CrisisMechanic mechanic, int expiryOffset)
    {
        var host = new GameObject("Crisis duration test");
        host.SetActive(false);
        try
        {
            var manager = host.AddComponent<CrisisManager>();
            crisis.durationTurns = 13;
            crisis.mechanic = mechanic;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(CrisisManager).GetField("activeCrisis", flags).SetValue(manager, crisis);
            typeof(CrisisManager).GetField("crisisActiveTurn", flags).SetValue(manager, 20);
            var expired = typeof(CrisisManager).GetMethod("HasCrisisDurationExpired", flags);
            Assert.That((bool)expired.Invoke(manager, new object[] { 20 + expiryOffset - 1 }), Is.False);
            Assert.That((bool)expired.Invoke(manager, new object[] { 20 + expiryOffset }), Is.True);
        }
        finally { Object.DestroyImmediate(host); }
    }

    [Test]
    public void TargetCitySnapshotKeepsItsStableLocation()
    {
        var host = new GameObject("Crisis target city test");
        host.SetActive(false);
        try
        {
            var city = host.AddComponent<City>();
            city.planetIndex = 3;
            city.centerTileIndex = 17;
            var context = new CrisisRuntimeContext();
            typeof(CrisisManager).GetMethod("SetTargetCity", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { context, city });
            var restored = JsonUtility.FromJson<CrisisRuntimeContext>(JsonUtility.ToJson(context));
            Assert.That(restored.hasTargetCityLocation, Is.True);
            Assert.That(restored.targetCityPlanetIndex, Is.EqualTo(3));
            Assert.That(restored.targetCityTileIndex, Is.EqualTo(17));
        }
        finally { Object.DestroyImmediate(host); }
    }
}
