using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class EquipmentArmorVisualMappingTests
{
    private readonly List<Object> objects = new List<Object>();

    [TestCase("Hide Shield", "Hide Shield")]
    [TestCase("Wood Shield", "Wooden Shield")]
    public void ShieldsResolveEveryCultureWithTheMatchingModelAndTextures(string assetName, string modelName)
    {
        const string folder = "Assets/Scripts Repo/Units/Equipment/Neolithic/";
        var data = AssetDatabase.LoadAssetAtPath<EquipmentData>(folder + assetName + ".asset");
        Assert.That(data, Is.Not.Null);
        var variants = new Dictionary<CultureGroup, string>
        {
            { CultureGroup.WesternHellenic, "Western (Hellenic)" },
            { CultureGroup.WesternCeltic, "Western (Celtic)" },
            { CultureGroup.EastAsian, "East Asian" },
            { CultureGroup.WestAfrican, "West African" },
            { CultureGroup.EastAfrican, "East African" },
            { CultureGroup.Mesoamerican, "Mesoamerican" },
            { CultureGroup.NativeNorthAmerican, "North American Native" },
            { CultureGroup.MiddleEastern, "Middle Eastern" },
            { CultureGroup.SouthAsian, "South Asian" },
        };

        foreach (var pair in variants)
        {
            var path = folder + modelName + " " + pair.Value;
            var prefab = data.ResolveEquipmentPrefab(pair.Key);
            Assert.That(prefab, Is.Not.Null, path);
            Assert.That(AssetDatabase.GetAssetPath(prefab), Is.EqualTo(path + ".prefab"));
            var renderer = prefab.GetComponentInChildren<MeshRenderer>();
            Assert.That(renderer, Is.Not.Null, path);
            var material = renderer.sharedMaterial;
            Assert.That(material, Is.Not.Null, path);
            Assert.That(AssetDatabase.GetAssetPath(material), Is.EqualTo(path + " Material.mat"));
            Assert.That(AssetDatabase.GetAssetPath(material.GetTexture("_BaseColorMap")), Is.EqualTo(path + " Texture.jpg"));
            Assert.That(AssetDatabase.GetAssetPath(material.GetTexture("_NormalMap")), Is.EqualTo(path + " Normal.jpg"));
        }

        Assert.That(AssetDatabase.GetAssetPath(data.ResolveEquipmentPrefab(null)),
            Is.EqualTo(folder + modelName + " Western (Hellenic).prefab"));
    }

    [TestCase("East African", CultureGroup.EastAfrican)]
    [TestCase("West African", CultureGroup.WestAfrican)]
    public void OwnerlessClubmanUsesItsRegionalEquipmentPreview(string region, CultureGroup expected)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            $"Assets/Scripts Repo/Units/{region} Models/Clubman {region}.prefab");
        Assert.That(prefab, Is.Not.Null);
        var unit = prefab.GetComponent<CombatUnit>();
        Assert.That(unit, Is.Not.Null);
        Assert.That(unit.owner, Is.Null);
        var property = typeof(BaseUnit).GetProperty("EquipmentVisualCulture", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(property.GetValue(unit), Is.EqualTo(expected));
    }

    [TearDown]
    public void TearDown()
    {
        for (int i = objects.Count - 1; i >= 0; i--)
            if (objects[i] != null) Object.DestroyImmediate(objects[i]);
        objects.Clear();
    }

    [TestFixture]
    public sealed class EquipmentGripVisualTests
    {
        private const string EquipmentRoot = "Assets/Scripts Repo/Units/Equipment/";
        private GameObject unit;

        [TearDown]
        public void TearDown()
        {
            if (unit != null) Object.DestroyImmediate(unit);
        }

        [TestCase("Paleolithic/Wood Club")]
        [TestCase("Neolithic/Obsidian Club")]
        [TestCase("Paleolithic/Stone Club")]
        public void EquippedClubAlignsItsGripOnAScaledUnit(string path)
        {
            var data = AssetDatabase.LoadAssetAtPath<EquipmentData>(EquipmentRoot + path + ".asset");
            Assert.That(data, Is.Not.Null);
            Assert.That(data.equipmentPrefab, Is.Not.Null);
            var holder = CreateHolder();
            var item = Object.Instantiate(data.equipmentPrefab, holder, false).transform;
            var grip = item.Find("Grip_R");
            Assert.That(grip, Is.Not.Null);

            EquipmentVisualAttachment.Attach(item, holder, data.equipmentType);

            Assert.That(Vector3.Distance(grip.position, holder.position), Is.LessThan(0.0001f));
            Assert.That(Quaternion.Angle(grip.rotation, holder.rotation), Is.LessThan(0.1f));
            var mesh = item.GetComponentInChildren<MeshFilter>();
            Assert.That(mesh, Is.Not.Null);
            var bounds = mesh.sharedMesh.bounds;
            var meshToUnit = unit.transform.worldToLocalMatrix * mesh.transform.localToWorldMatrix;
            var size = bounds.size;
            var length = Mathf.Max(
                meshToUnit.MultiplyVector(Vector3.right * size.x).magnitude,
                meshToUnit.MultiplyVector(Vector3.up * size.y).magnitude,
                meshToUnit.MultiplyVector(Vector3.forward * size.z).magnitude);
            Assert.That(length, Is.InRange(0.35f, 0.45f));
        }

        [TestCase("Copper/Copper Axe", "Copper/Copper Axe")]
        [TestCase("Copper/Copper Spear", "Copper/Copper Spear")]
        [TestCase("Copper/Copper Sword", "Copper/Copper Sword")]
        [TestCase("Bronze/Bronze Axe", "Bronze/Bronze Axe")]
        [TestCase("Bronze/Bronze Curved Sword", "Bronze/Bronze Curved Sword")]
        [TestCase("Bronze/Bronze Throwing Spear", "Bronze/Bronze Javelin")]
        [TestCase("Bronze/Bronze Lance", "Bronze/Bronze Lance")]
        [TestCase("Bronze/Bronze Mace", "Bronze/Bronze Mace")]
        [TestCase("Bronze/Bronze Spear", "Bronze/Bronze Spear")]
        [TestCase("Bronze/Bronze Sword", "Bronze/Bronze Sword")]
        [TestCase("Bronze/Bronze Two-Handed Axe", "Bronze/Bronze Two Handed Axe")]
        public void NewWeaponVisualUsesItsModelTexturesAndHandGrip(string dataPath, string modelPath)
        {
            var data = AssetDatabase.LoadAssetAtPath<EquipmentData>(EquipmentRoot + dataPath + ".asset");
            Assert.That(data, Is.Not.Null);
            Assert.That(data.equipmentPrefab, Is.Not.Null, dataPath);
            Assert.That(AssetDatabase.GetAssetPath(data.equipmentPrefab), Is.EqualTo(EquipmentRoot + modelPath + ".prefab"));
            var holder = CreateHolder();
            var item = Object.Instantiate(data.equipmentPrefab, holder, false).transform;
            var grip = item.Find("Grip_R");
            Assert.That(grip, Is.Not.Null, modelPath);
            EquipmentVisualAttachment.Attach(item, holder, EquipmentType.Weapon);
            Assert.That(Vector3.Distance(grip.position, holder.position), Is.LessThan(0.0001f), modelPath);
            Assert.That(Quaternion.Angle(grip.rotation, holder.rotation), Is.LessThan(0.1f), modelPath);

            var renderer = item.GetComponentInChildren<MeshRenderer>();
            Assert.That(renderer, Is.Not.Null, modelPath);
            var material = renderer.sharedMaterial;
            Assert.That(material, Is.Not.Null, modelPath);
            Assert.That(AssetDatabase.GetAssetPath(material), Is.EqualTo(EquipmentRoot + modelPath + " Material.mat"));
            var extension = modelPath.EndsWith("Bronze Lance") || modelPath.EndsWith("Bronze Sword") ? ".png" : ".jpg";
            Assert.That(AssetDatabase.GetAssetPath(material.GetTexture("_BaseColorMap")), Is.EqualTo(EquipmentRoot + modelPath + " Texture" + extension));
            Assert.That(AssetDatabase.GetAssetPath(material.GetTexture("_NormalMap")), Is.EqualTo(EquipmentRoot + modelPath + " Normal" + extension));
            Assert.That(((TextureImporter)AssetImporter.GetAtPath(EquipmentRoot + modelPath + " Normal" + extension)).textureType,
                Is.EqualTo(TextureImporterType.NormalMap));
        }

        [TestCase("Neolithic/Hide Shield")]
        [TestCase("Neolithic/Wood Shield")]
        public void EquippedShieldAttachesTheMiddleOfEachCultureVariantToTheHolder(string path)
        {
            var data = AssetDatabase.LoadAssetAtPath<EquipmentData>(EquipmentRoot + path + ".asset");
            Assert.That(data, Is.Not.Null);
            var prefabs = new List<GameObject> { data.equipmentPrefab };
            foreach (var visual in data.cultureGroupVisualOverrides) prefabs.Add(visual.prefab);

            foreach (var prefab in prefabs)
            {
                Assert.That(prefab, Is.Not.Null, path);
                var holder = CreateHolder();
                var item = Object.Instantiate(prefab, holder, false).transform;
                var grip = item.Find("Grip_L");
                Assert.That(grip, Is.Not.Null, prefab.name);

                EquipmentVisualAttachment.Attach(item, holder, data.equipmentType);

                var mesh = item.GetComponentInChildren<MeshFilter>();
                var middle = mesh.transform.TransformPoint(mesh.sharedMesh.bounds.center);
                Assert.That(Vector3.Distance(grip.position, holder.position), Is.LessThan(0.0001f), prefab.name);
                Assert.That(Quaternion.Angle(grip.rotation, holder.rotation), Is.LessThan(0.1f), prefab.name);
                Assert.That(Vector3.Distance(middle, holder.position), Is.LessThan(0.003f), prefab.name);
                Object.DestroyImmediate(unit);
            }
        }

        [Test]
        public void StoneClubModelUsesStoneTextures()
        {
            const string path = EquipmentRoot + "Paleolithic/Stone Club";
            var data = AssetDatabase.LoadAssetAtPath<EquipmentData>(path + ".asset");
            Assert.That(data, Is.Not.Null);
            Assert.That(data.equipmentPrefab, Is.Not.Null);
            var renderer = data.equipmentPrefab.GetComponentInChildren<MeshRenderer>();
            Assert.That(renderer, Is.Not.Null);
            var material = AssetDatabase.LoadAssetAtPath<Material>(path + " Material.mat");
            Assert.That(material, Is.Not.Null);
            Assert.That(renderer.sharedMaterial, Is.SameAs(material));
            var color = AssetDatabase.LoadAssetAtPath<Texture2D>(path + " Texture.jpg");
            var normal = AssetDatabase.LoadAssetAtPath<Texture2D>(path + " Normal.jpg");
            Assert.That(color, Is.Not.Null);
            Assert.That(normal, Is.Not.Null);
            Assert.That(material.GetTexture("_BaseColorMap"), Is.SameAs(color));
            Assert.That(material.GetTexture("_NormalMap"), Is.SameAs(normal));
            Assert.That(((TextureImporter)AssetImporter.GetAtPath(path + " Normal.jpg")).textureType,
                Is.EqualTo(TextureImporterType.NormalMap));
        }

        [Test]
        public void UnmarkedWeaponKeepsAuthoredRotationAndExplicitPoseTakesPriority()
        {
            var holder = CreateHolder();
            var item = new GameObject("Weapon").transform;
            item.SetParent(holder, false);
            var authoredRotation = Quaternion.Euler(10f, 20f, 30f);
            item.SetLocalPositionAndRotation(Vector3.one, authoredRotation);

            EquipmentVisualAttachment.Attach(item, holder, EquipmentType.Weapon);

            Assert.That(item.localPosition, Is.EqualTo(Vector3.zero));
            Assert.That(Quaternion.Angle(item.localRotation, authoredRotation), Is.LessThan(0.1f));

            var grip = new GameObject("Grip_R").transform;
            grip.SetParent(item, false);
            grip.SetLocalPositionAndRotation(Vector3.right, Quaternion.Euler(0f, 90f, 0f));
            EquipmentVisualAttachment.Attach(item, holder, EquipmentType.Weapon);
            Assert.That(Vector3.Distance(grip.position, holder.position), Is.LessThan(0.0001f));
            Assert.That(Quaternion.Angle(grip.rotation, holder.rotation), Is.LessThan(0.1f));

            var pose = ScriptableObject.CreateInstance<UnitAnimationProfile>();
            try
            {
                pose.overrideWeaponPose = true;
                pose.weaponLocalPosition = Vector3.up;
                pose.weaponLocalEulerAngles = new Vector3(10f, 0f, 0f);
                EquipmentVisualAttachment.Attach(item, holder, EquipmentType.Weapon, pose);

                Assert.That(item.localPosition, Is.EqualTo(pose.weaponLocalPosition));
                Assert.That(Quaternion.Angle(item.localRotation, Quaternion.Euler(pose.weaponLocalEulerAngles)),
                    Is.LessThan(0.1f));
            }
            finally
            {
                Object.DestroyImmediate(pose);
            }
        }

        private Transform CreateHolder()
        {
            unit = new GameObject("Unit");
            unit.transform.localScale = 1.8f * Vector3.one;
            var holder = new GameObject("Weapon Holder").transform;
            holder.SetParent(unit.transform, false);
            holder.SetLocalPositionAndRotation(new Vector3(0f, 0.08f, 0.025f), Quaternion.Euler(-15f, -90f, -90f));
            return holder;
        }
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
