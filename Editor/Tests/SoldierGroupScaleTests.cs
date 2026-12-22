using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class SoldierGroupScaleTests
{
    [UnityTest]
    public IEnumerator RootVisualClonesMatchTheScaledLeader()
    {
        yield return new EnterPlayMode();

        var root = new GameObject("Unit");
        root.transform.localScale = Vector3.one * 1.8f;
        root.AddComponent<Animator>();
        var group = root.AddComponent<SoldierGroup>();
        group.Initialize(3, null, FormationType.Square, 1f);

        Assert.That(group.TotalCount, Is.EqualTo(2));
        Assert.That(root.transform.Find("Soldier_2").lossyScale.x, Is.EqualTo(1.8f).Within(0.001f));
        Assert.That(root.transform.Find("Soldier_3").lossyScale.x, Is.EqualTo(1.8f).Within(0.001f));

        Object.Destroy(root);
        yield return null;
        yield return new ExitPlayMode();
    }
}
