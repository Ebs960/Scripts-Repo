using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

public sealed class BattlePreviewPrefabTests
{
    private const string Folder = "Assets/Scripts Repo/Battle/UI/Resources/TacticalBattleUI/";
    private const string Art = "Assets/Scripts Repo/UI/";
    private readonly List<Object> objects = new();

    [TearDown]
    public void TearDown()
    {
        foreach (var obj in objects) Object.DestroyImmediate(obj);
        objects.Clear();
    }

    [TestCase("BattleConfrontationPanel", "Tacticle Battle UI/Battle Confrontation Shell.png", "Unit Card Icon Image.png",
        "Military/Commander Selection Row.png", "Tactical Battle Main Buton.png", "Tacticle Battle UI/01_Fight.png",
        "Tacticle Battle UI/02_Auto_Resolve.png", "Tacticle Battle UI/03_Retreat.png", "Tacticle Battle UI/04_Back.png")]
    [TestCase("BattleSpaceConfrontationPanel", "Space UI/Combat Preview Shell.png", "Unit Card Icon Image.png", "Tactical Battle Main Buton.png")]
    [TestCase("BattleResultPanel", "Tacticle Battle UI/Battle Results Shell.png", "Tactical Battle Main Buton.png", "Tacticle Battle UI/06_Continue.png")]
    public void BattleScreensUseTheAuthoredArtAndFonts(string prefabName, params string[] sprites)
    {
        var prefab = Load(prefabName);
        var used = new HashSet<Sprite>();
        foreach (var image in prefab.GetComponentsInChildren<Image>(true)) used.Add(image.sprite);
        foreach (string path in sprites)
        {
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(Art + path);
            Assert.That(sprite, Is.Not.Null, path);
            Assert.That(used, Does.Contain(sprite), path);
        }
        foreach (var text in prefab.GetComponentsInChildren<TextMeshProUGUI>(true))
            Assert.That(text.font, Is.Not.EqualTo(TMP_Settings.defaultFontAsset), text.name);
        foreach (var behaviour in prefab.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (!behaviour.GetType().Name.StartsWith("Battle")) continue;
            var property = new SerializedObject(behaviour).GetIterator();
            while (property.NextVisible(true))
                if (property.propertyType == SerializedPropertyType.ObjectReference)
                    Assert.That(property.objectReferenceValue, Is.Not.Null, $"{behaviour.name}.{property.propertyPath}");
        }
    }

    [TestCase("BattleConfrontationPanel")]
    [TestCase("BattleSpaceConfrontationPanel")]
    public void SideShowsOneCardPerUnitAndReusesThemForTheNextBattle(string prefabName)
    {
        var panel = Object.Instantiate(Load(prefabName)).GetComponent<BattlePreviewPanel>();
        objects.Add(panel.gameObject);
        var side = panel.AttackerSide;

        side.Set("ATTACKER", "England", null, "", "", new[] { Unit(25), Unit(10), Unit(5) }, "");
        Assert.That(side.GetComponentsInChildren<BattleConfrontationCard>().Length, Is.EqualTo(3));
        side.Set("ATTACKER", "England", null, "", "", new[] { Unit(10) }, "");

        var cards = side.GetComponentsInChildren<BattleConfrontationCard>();
        Assert.That(cards.Length, Is.EqualTo(1));
        var texts = new List<string>();
        foreach (var text in cards[0].GetComponentsInChildren<TextMeshProUGUI>()) texts.Add(text.text);
        Assert.That(texts, Does.Contain("Clubman"));
        Assert.That(texts, Does.Contain("10/25"));
        Assert.That(texts, Does.Contain("x3"));
        Assert.That(cards[0].transform.Find("HealthBar/Fill").GetComponent<RectTransform>().anchorMax.x, Is.EqualTo(0.4f).Within(0.001f));
    }

    private static GameObject Load(string prefabName)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + prefabName + ".prefab");
        Assert.That(prefab, Is.Not.Null, prefabName);
        return prefab;
    }

    private BattleUnitSnapshot Unit(int health)
    {
        var obj = new GameObject("Clubman");
        objects.Add(obj);
        obj.SetActive(false);
        var source = obj.AddComponent<CombatUnit>();
        typeof(CombatUnit).GetField("<data>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(source,
            AssetDatabase.LoadAssetAtPath<CombatUnitData>("Assets/Scripts Repo/Units/Paleolithic Units/Clubman.asset"));
        typeof(BaseUnit).GetProperty(nameof(BaseUnit.currentHealth)).SetValue(source, health);
        return new BattleUnitSnapshot(source, null, 3, 1);
    }
}
