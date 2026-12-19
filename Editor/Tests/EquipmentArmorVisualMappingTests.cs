using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class EquipmentArmorVisualMappingTests
{
    private readonly List<Object> objects = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        for (int i = objects.Count - 1; i >= 0; i--)
            if (objects[i] != null) Object.DestroyImmediate(objects[i]);
        objects.Clear();
    }

    [Test]
    public void ArmorVisualOverrideRequiresExactUnitAndCivilizationMatch()
    {
        var equipment = CreateAsset<EquipmentData>();
        equipment.equipmentType = EquipmentType.Body;
        var unitData = CreateAsset<CombatUnitData>();
        var otherUnitData = CreateAsset<CombatUnitData>();
        var civData = CreateAsset<CivData>();
        var otherCivData = CreateAsset<CivData>();
        var modelPrefab = CreateObject("ArmorModel");

        var unit = CreateObject("Unit").AddComponent<CombatUnit>();
        SetBackingField(unit, "<data>k__BackingField", unitData);
        var civ = CreateObject("Civilization").AddComponent<Civilization>();
        SetBackingField(civ, "<civData>k__BackingField", civData);
        equipment.armorModelVisualOverrides = new[]
        {
            new ArmorModelVisualOverride
            {
                unitData = unitData,
                civ = civData,
                modelPrefab = modelPrefab
            }
        };

        Assert.That(equipment.TryGetArmorModelVisual(unit, civ, out var actual), Is.True);
        Assert.That(actual, Is.SameAs(modelPrefab));

        SetBackingField(unit, "<data>k__BackingField", otherUnitData);
        Assert.That(equipment.TryGetArmorModelVisual(unit, civ, out _), Is.False);
        SetBackingField(unit, "<data>k__BackingField", unitData);
        SetBackingField(civ, "<civData>k__BackingField", otherCivData);
        Assert.That(equipment.TryGetArmorModelVisual(unit, civ, out _), Is.False);
    }

    [Test]
    public void ArmorModelSwapRestoresBaseVisualWhenOverrideIsRemoved()
    {
        var unitRoot = CreateObject("UnitRoot");
        var baseRenderer = unitRoot.AddComponent<MeshRenderer>();
        var controller = unitRoot.AddComponent<UnitVisualModelController>();
        var visualPrefab = CreateObject("ArmorVisual");
        visualPrefab.AddComponent<UnitAnimationRigBinding>();

        Assert.That(controller.SetVisualPrefab(visualPrefab, unitRoot.transform, null), Is.True);
        Assert.That(baseRenderer.enabled, Is.False);
        Assert.That(controller.ActiveBinding, Is.Not.Null);

        Assert.That(controller.SetVisualPrefab(null, unitRoot.transform, null), Is.True);
        Assert.That(baseRenderer.enabled, Is.True);
        Assert.That(controller.ActiveBinding, Is.Null);
    }

    [Test]
    public void ArmorCompatibilityRequiresTheExactArchetypeAndArmorSlot()
    {
        var armor = CreateAsset<EquipmentData>();
        armor.equipmentType = EquipmentType.Body;
        var combat = CreateAsset<CombatUnitData>();
        var otherCombat = CreateAsset<CombatUnitData>();
        otherCombat.unitType = combat.unitType;
        var worker = CreateAsset<WorkerUnitData>();
        combat.allowedEquipment.armor = new[] { armor };
        worker.allowedEquipment.miscellaneous = new[] { armor };

        Assert.That(armor.IsAllowedForArchetype(combat), Is.True);
        Assert.That(armor.IsAllowedForArchetype(otherCombat), Is.False);
        Assert.That(armor.IsAllowedForArchetype(worker), Is.False);

        worker.allowedEquipment.armor = new[] { armor };
        Assert.That(armor.IsAllowedForArchetype(worker), Is.True);
    }

    private T CreateAsset<T>() where T : ScriptableObject
    {
        var asset = ScriptableObject.CreateInstance<T>();
        objects.Add(asset);
        return asset;
    }

    private GameObject CreateObject(string name)
    {
        var gameObject = new GameObject(name);
        objects.Add(gameObject);
        return gameObject;
    }

    private static void SetBackingField(Object target, string fieldName, Object value)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(field, Is.Not.Null, $"Expected serialized property backing field {fieldName}.");
        field.SetValue(target, value);
    }
}
