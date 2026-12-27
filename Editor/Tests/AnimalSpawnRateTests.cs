using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public sealed class AnimalSpawnRateTests
{
    [TestCase(1)]
    [TestCase(4)]
    [TestCase(20)]
    public void SpawnCountsIncreaseByThirtyFivePercentOnAverageWithoutAlwaysRoundingUp(int baseline)
    {
        var previousState = Random.state;
        try
        {
            Random.InitState(731);
            var scale = typeof(AnimalManager).GetMethod("ScaleSpawnCount", BindingFlags.Static | BindingFlags.NonPublic);
            const int samples = 10000;
            int total = 0;
            float expected = baseline * 1.35f;
            for (int i = 0; i < samples; i++)
            {
                int count = (int)scale.Invoke(null, new object[] { baseline });
                Assert.That(count, Is.InRange(Mathf.FloorToInt(expected), Mathf.CeilToInt(expected)));
                total += count;
            }
            Assert.That(total / (float)samples, Is.EqualTo(expected).Within(.015f));
        }
        finally { Random.state = previousState; }
    }
}
