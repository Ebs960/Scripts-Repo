using NUnit.Framework;
using UnityEngine;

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
}
