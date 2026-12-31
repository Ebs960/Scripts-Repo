using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;
using UnityEngine.EventSystems;

public sealed class HudReadabilityTests
{
    private const string Root = "Assets/Scripts Repo/";

    [TestCase(0f, false)]
    [TestCase(50f, true)]
    public void AiTurnHandlersYieldOnlyWhenTheirFrameBudgetIsSpent(float budgetMs, bool expectYield)
    {
        var host = new GameObject("Turn Handler Budget Test");
        host.SetActive(false);
        try
        {
            var manager = host.AddComponent<TurnManager>();
            var calls = new List<int>();
            manager.OnTurnChanged += (civ, turn) => { calls.Add(1); System.Threading.Thread.Sleep(100); };
            manager.OnTurnChanged += (civ, turn) => calls.Add(2);
            var method = typeof(TurnManager).GetMethod("InvokeTurnChangedHandlers", BindingFlags.NonPublic | BindingFlags.Instance);
            var routine = (IEnumerator)method.Invoke(manager, new object[] { null, 1, false, "AI", "test", budgetMs });

            Assert.That(routine.MoveNext(), Is.EqualTo(expectYield));
            if (expectYield)
            {
                Assert.That(calls, Is.EqualTo(new[] { 1 }));
                Assert.That(routine.MoveNext(), Is.False);
            }
            Assert.That(calls, Is.EqualTo(new[] { 1, 2 }));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
        }
    }

    [Test]
    public void ExpensiveFinalAiTurnHandlerYieldsBeforePlanning()
    {
        var host = new GameObject("Last Turn Handler Budget Test");
        host.SetActive(false);
        try
        {
            var manager = host.AddComponent<TurnManager>();
            var calls = new List<int>();
            manager.OnTurnChanged += (civ, turn) => calls.Add(1);
            manager.OnTurnChanged += (civ, turn) => { calls.Add(2); System.Threading.Thread.Sleep(100); };
            var method = typeof(TurnManager).GetMethod("InvokeTurnChangedHandlers", BindingFlags.NonPublic | BindingFlags.Instance);
            var routine = (IEnumerator)method.Invoke(manager, new object[] { null, 1, false, "AI", "test", 50f });

            Assert.That(routine.MoveNext(), Is.True);
            Assert.That(calls, Is.EqualTo(new[] { 1, 2 }));
            Assert.That(routine.MoveNext(), Is.False);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
        }
    }

    [Test]
    public void AiTurnHudRefreshIsDeferredAndPlayerTurnRefreshesImmediately()
    {
        var host = new GameObject("HUD Turn Refresh Test");
        var playerObject = new GameObject("Player");
        var aiObject = new GameObject("AI");
        host.SetActive(false);
        try
        {
            var hud = host.AddComponent<HudController>();
            var breakdown = host.AddComponent<HudBreakdownService>();
            var player = playerObject.AddComponent<Civilization>();
            var ai = aiObject.AddComponent<Civilization>();
            player.isPlayerControlled = true;
            typeof(HudController).GetField("currentCiv", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(hud, player);
            typeof(HudController).GetField("breakdownService", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(hud, breakdown);
            var handle = typeof(HudController).GetMethod("HandleTurnChanged", BindingFlags.NonPublic | BindingFlags.Instance);
            var boundCiv = typeof(HudBreakdownService).GetField("currentCiv", BindingFlags.NonPublic | BindingFlags.Instance);

            handle.Invoke(hud, new object[] { ai, 1 });
            handle.Invoke(hud, new object[] { ai, 1 });
            Assert.That(boundCiv.GetValue(breakdown), Is.Null);
            typeof(HudController).GetMethod("LateUpdate", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(hud, null);
            Assert.That(boundCiv.GetValue(breakdown), Is.SameAs(player));

            boundCiv.SetValue(breakdown, null);
            typeof(HudController).GetField("nextAiTurnRefresh", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(hud, float.PositiveInfinity);
            handle.Invoke(hud, new object[] { ai, 1 });
            typeof(HudController).GetMethod("LateUpdate", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(hud, null);
            Assert.That(boundCiv.GetValue(breakdown), Is.Null);
            handle.Invoke(hud, new object[] { player, 1 });
            Assert.That(boundCiv.GetValue(breakdown), Is.SameAs(player));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
            UnityEngine.Object.DestroyImmediate(playerObject);
            UnityEngine.Object.DestroyImmediate(aiObject);
        }
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void ResearchProgressAndTurnsSupportSharedOrSeparateLabels(bool culture, bool shared)
    {
        var root = new GameObject("Progress Labels");
        var progress = new GameObject("Progress", typeof(TextMeshProUGUI));
        var turns = new GameObject("Turns", typeof(TextMeshProUGUI));
        try
        {
            var type = culture ? typeof(HudCultureProgress) : typeof(HudScienceProgress);
            var widget = root.AddComponent(type);
            var progressText = progress.GetComponent<TextMeshProUGUI>();
            var turnsText = shared ? progressText : turns.GetComponent<TextMeshProUGUI>();
            type.GetField("progressText", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(widget, progressText);
            type.GetField("turnsRemainingText", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(widget, turnsText);
            type.GetMethod("SetProgressLabels", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(widget, new object[] { "6/18", "Turns: 4" });
            Assert.That(progressText.text, Is.EqualTo(shared ? "6/18 | Turns: 4" : "6/18"));
            if (!shared) Assert.That(turnsText.text, Is.EqualTo("Turns: 4"));
        }
        finally
        {
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(progress);
            Object.DestroyImmediate(turns);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ResearchProgressIncludesTurnsWhenNoSeparateLabelIsAssigned(bool culture)
    {
        var root = new GameObject("Progress Labels");
        var label = new GameObject("Progress", typeof(TextMeshProUGUI));
        try
        {
            var type = culture ? typeof(HudCultureProgress) : typeof(HudScienceProgress);
            var widget = root.AddComponent(type);
            var text = label.GetComponent<TextMeshProUGUI>();
            type.GetField("progressText", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(widget, text);
            type.GetMethod("SetProgressLabels", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(widget, new object[] { "6/18", "Turns: 4" });
            Assert.That(text.text, Is.EqualTo("6/18 | Turns: 4"));
        }
        finally
        {
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(label);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ResearchPrefabKeepsTextAboveTheBarAndUsesLargerResearchIcon(bool culture)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Root + "UI/" +
            (culture ? "Culture Side Bar.prefab" : "Research Side Bar.prefab"));
        var widget = culture ? (Component)prefab.GetComponent<HudCultureProgress>() : prefab.GetComponent<HudScienceProgress>();
        var inspector = new SerializedObject(widget);
        var progress = (TMP_Text)inspector.FindProperty("progressText").objectReferenceValue;
        var title = (TMP_Text)inspector.FindProperty(culture ? "cultureNameText" : "techNameText").objectReferenceValue;
        var icon = (Image)inspector.FindProperty(culture ? "cultureIcon" : "techIcon").objectReferenceValue;
        var slider = (Slider)inspector.FindProperty("progressSlider").objectReferenceValue;
        Assert.That(inspector.FindProperty("turnsRemainingText").objectReferenceValue, Is.EqualTo(progress));
        Assert.That(progress.enableAutoSizing && title.enableAutoSizing, Is.True);
        Assert.That(icon.rectTransform.rect.width, Is.GreaterThanOrEqualTo(44));
        Assert.That(slider.transform.GetSiblingIndex(), Is.LessThan(progress.transform.GetSiblingIndex()));
        Assert.That(slider.GetComponent<RectTransform>().anchoredPosition.y + slider.GetComponent<RectTransform>().rect.yMax,
            Is.LessThan(progress.rectTransform.anchoredPosition.y + progress.rectTransform.rect.yMin));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ResearchTextColumnsHaveNoOverlappingRectangles(bool culture)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Root + "UI/" +
            (culture ? "Culture Side Bar.prefab" : "Research Side Bar.prefab"));
        var widget = culture ? (Component)prefab.GetComponent<HudCultureProgress>() : prefab.GetComponent<HudScienceProgress>();
        var inspector = new SerializedObject(widget);
        var areas = new List<Rect>();
        foreach (var field in new[] { culture ? "cultureNameText" : "techNameText", "progressText", "yieldPerTurnText", "yieldIcon" })
        {
            var graphic = (Graphic)inspector.FindProperty(field).objectReferenceValue;
            var rect = graphic.rectTransform;
            var area = new Rect(rect.anchoredPosition + rect.rect.min, rect.rect.size);
            foreach (var existing in areas) Assert.That(area.Overlaps(existing), Is.False, field);
            areas.Add(area);
        }
    }

    [Test]
    public void SelectingSpiritShowsItsEffectsBeforeFoundingAndHoverUsesTheSameDetails()
    {
        var canvas = new GameObject("Religion Canvas", typeof(Canvas));
        var host = new GameObject("Religion UI");
        host.transform.SetParent(canvas.transform);
        var civObject = new GameObject("Civilization");
        var spirit = ScriptableObject.CreateInstance<PantheonData>();
        var god = ScriptableObject.CreateInstance<PantheonData>();
        try
        {
            var ui = host.AddComponent<ReligionUI>();
            var civ = civObject.AddComponent<Civilization>();
            spirit.pantheonName = "Sky Spirit";
            spirit.faithCost = 12;
            spirit.bonuses = new PantheonBonuses { scienceModifier = .05f };
            var text = new GameObject("Details", typeof(TextMeshProUGUI));
            text.transform.SetParent(host.transform);
            ui.beliefDescriptionText = text.GetComponent<TextMeshProUGUI>();
            typeof(ReligionUI).GetField("playerCiv", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(ui, civ);
            var options = (List<PantheonData>)typeof(ReligionUI)
                .GetField("availablePantheons", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(ui);
            options.Add(spirit);
            typeof(ReligionUI).GetMethod("OnPantheonSelected", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(ui, new object[] { 0 });
            Assert.That(ui.beliefDescriptionText.text, Does.Contain("Sky Spirit").And.Contain("Science").And.Contain("5%"));
            var info = (ResearchPopupInfo)typeof(ReligionUI)
                .GetMethod("BuildPantheonPopupInfo", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(ui, new object[] { 0, false });
            Assert.That(info.BuildBody(), Does.Contain("Science").And.Contain("5%"));
            Assert.That(info.BuildProgressLabel(), Does.Contain("12 Faith").And.Not.Contain("No income"));

            spirit.description = "A spirit without configured bonuses.";
            spirit.bonuses = new PantheonBonuses();
            spirit.canUpgradeToGod = true;
            god.pantheonName = "Sky God";
            god.faithCost = 25;
            spirit.upgradedPantheon = god;
            info = (ResearchPopupInfo)typeof(ReligionUI)
                .GetMethod("BuildPantheonPopupInfo", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(ui, new object[] { 0, false });
            Assert.That(info.BuildBody(), Does.Contain("No gameplay bonuses listed.")
                .And.Contain("<b>Upgrade:</b>").And.Contain("Sky God").And.Not.Contain("Economic Effects"));
        }
        finally
        {
            Object.DestroyImmediate(canvas);
            Object.DestroyImmediate(civObject);
            Object.DestroyImmediate(spirit);
            Object.DestroyImmediate(god);
        }
    }

    [TestCase(0f, 0f)]
    [TestCase(.5f, .5f)]
    [TestCase(1f, .25f)]
    public void MinimapClicksLandUnderThePointerWhateverThePivot(float pivotX, float pivotY)
    {
        var image = new Rect(-pivotX * 326f, -pivotY * 163f, 326f, 163f);
        Vector2 At(float x, float y) => new Vector2(image.xMin + x * image.width, image.yMin + y * image.height);
        Vector2 whole = MinimapUI.MapPosition(At(.3f, .8f), image, new Rect(0f, 0f, 1f, 1f));
        Assert.That(whole.x, Is.EqualTo(.3f).Within(.0001f));
        Assert.That(whole.y, Is.EqualTo(.8f).Within(.0001f));
        // Zoomed in and across the seam of the map.
        Vector2 close = MinimapUI.MapPosition(At(.5f, .5f), image, new Rect(.9f, .25f, .5f, .5f));
        Assert.That(close.x, Is.EqualTo(1.15f).Within(.0001f));
        Assert.That(close.y, Is.EqualTo(.5f).Within(.0001f));
    }

    [Test]
    public void ResearchPopupListsEachBonusOnceWithItsEffectOnIncome()
    {
        var info = new ResearchPopupInfo
        {
            description = "\"A quote.\"\n- Somebody", yields = "Yields: +1 Culture, +5% Food",
            economicEffects = "Culture: 2 -> 3 (+1)", buildings = "Forge", status = ResearchPopupStatus.Available
        };
        string body = info.BuildPopupBody();
        Assert.That(body, Does.Contain("+1 Culture").And.Contain("2 to 3 per turn").And.Contain("+5% Food")
            .And.Contain("- Somebody").And.Contain("Forge").And.Not.Contain("Yields:").And.Not.Contain("->"));
        Assert.That(body.IndexOf("+1 Culture"), Is.EqualTo(body.LastIndexOf("+1 Culture")));
    }

    [TestCase("Ancestor", "cultureModifier", .1f, .15f)]
    [TestCase("Fertility", "foodModifier", .1f, .15f)]
    [TestCase("Hearth", "productionModifier", .05f, .1f)]
    [TestCase("Hunt", "foodModifier", .05f, .1f)]
    [TestCase("Storm", "movementBonus", 1f, 1f)]
    public void PreviouslyEmptyPantheonsGrantTheirListedBonuses(string name, string field, float spiritValue, float godValue)
    {
        var spirit = AssetDatabase.LoadAssetAtPath<PantheonData>(Root + $"Religion/Pantheons/{name} Spirit.asset");
        var god = AssetDatabase.LoadAssetAtPath<PantheonData>(Root + $"Religion/Pantheons/{name} God.asset");
        Assert.That(spirit, Is.Not.Null);
        Assert.That(god, Is.Not.Null);
        Assert.That(spirit.upgradedPantheon, Is.EqualTo(god));
        var host = new GameObject("Pantheon bonus test"); host.SetActive(false);
        var herdHost = new GameObject("Herd bonus test"); herdHost.SetActive(false);
        try
        {
            var civ = host.AddComponent<Civilization>();
            var herd = herdHost.AddComponent<Herd>();
            var recalculate = typeof(Civilization).GetMethod("RecalculateCivilizationModifiers", BindingFlags.Instance | BindingFlags.NonPublic);
            var value = typeof(Civilization).GetField(field);
            foreach (var entry in new[] { (pantheon: spirit, expected: spiritValue), (pantheon: god, expected: godValue) })
            {
                civ.foundedPantheons.Clear();
                civ.foundedPantheons.Add(entry.pantheon);
                recalculate.Invoke(civ, null);
                Assert.That((float)value.GetValue(civ), Is.EqualTo(entry.expected).Within(.0001f));
                Assert.That(ReligionUI.BuildPantheonEffectSummary(entry.pantheon), Does.Not.Contain("No gameplay bonuses"));
                if (name == "Hunt")
                    Assert.That(civ.AggregateHerdYieldBonuses(herd).foodAdd, Is.EqualTo(entry.pantheon == spirit ? 1 : 2));
                if (name == "Fertility")
                    Assert.That(civ.GetHerdStarvationPercentReduction(), Is.EqualTo(entry.pantheon == spirit ? .05f : .1f).Within(.0001f));
            }
            if (name == "Storm") Assert.That(civ.foodModifier, Is.GreaterThan(0f));
        }
        finally
        {
            Object.DestroyImmediate(herdHost);
            Object.DestroyImmediate(host);
        }
    }

    [Test]
    public void MissionSelectionPrefabIsVisibleAndModalWatchdogDoesNotDismissVisibleChoices()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Root + "UI/Mission Selection Panel.prefab");
        Assert.That(prefab, Is.Not.Null);
        Assert.That(prefab.transform.localScale, Is.EqualTo(Vector3.one));
        Assert.That(prefab.GetComponent<MissionSelectionPopupUI>(), Is.Not.Null);

        var host = new GameObject("Modal watchdog test");
        host.SetActive(false);
        var selection = new GameObject("Visible selection");
        try
        {
            var ui = host.AddComponent<UIManager>();
            typeof(UIManager).GetField("modalVisible", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(ui, true);
            typeof(UIManager).GetField("selectionPanel", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(ui, selection);
            var routine = (IEnumerator)typeof(UIManager)
                .GetMethod("ModalWatchdogCoroutine", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(ui, new object[] { 30f });
            Assert.That(routine.MoveNext(), Is.True);
            Assert.That(routine.MoveNext(), Is.True);
            Assert.That(selection.activeSelf, Is.True);
        }
        finally
        {
            Object.DestroyImmediate(selection);
            Object.DestroyImmediate(host);
        }
    }

    [Test]
    public void BandEquipmentTooltipShowsPreciseSignedStatsAndCostsAreNotEconomicEffects()
    {
        var host = new GameObject("Band tooltip test");
        host.SetActive(false);
        var equipment = ScriptableObject.CreateInstance<EquipmentData>();
        var wood = ScriptableObject.CreateInstance<ResourceData>();
        var stone = ScriptableObject.CreateInstance<ResourceData>();
        try
        {
            var panel = host.AddComponent<BandPanel>();
            equipment.attackBonus = .25f;
            equipment.movementBonus = -1;
            equipment.workPointsBonus = 2;
            var details = (string)typeof(BandPanel)
                .GetMethod("BuildEquipmentDetails", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(panel, new object[] { equipment });
            var info = new ResearchPopupInfo { bonuses = details, costs = "1 Production" };
            Assert.That(info.BuildBody(), Does.Contain("Attack +0.25").And.Contain("Move -1")
                .And.Contain("Work +2").And.Contain("<b>Cost:</b> 1 Production")
                .And.Not.Contain("Economic Effects"));

            wood.resourceName = "Wood";
            stone.resourceName = "Stone";
            equipment.productionCost = 4;
            equipment.goldCost = 20;
            equipment.substituteResourceGroups = new[] { new SubstituteResourceGroup
            {
                alternatives = new[]
                {
                    new ResourceCost { resource = wood, amount = 2 },
                    new ResourceCost { resource = stone, amount = 3 }
                }
            } };
            var bindingType = typeof(BandPanel).GetNestedType("ProductionButtonBinding", BindingFlags.NonPublic);
            var binding = System.Activator.CreateInstance(bindingType, true);
            bindingType.GetField("equipment").SetValue(binding, equipment);
            var cost = (string)typeof(BandPanel).GetMethod("FormatCost", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(panel, new[] { binding });
            Assert.That(cost, Does.Contain("4 Production").And.Contain("Wood: 2 OR Stone: 3").And.Not.Contain("Gold"));
        }
        finally
        {
            Object.DestroyImmediate(equipment);
            Object.DestroyImmediate(wood);
            Object.DestroyImmediate(stone);
            Object.DestroyImmediate(host);
        }
    }

    [Test]
    public void PlayerResearchBarsAreReadableAndClearTheVictoryButton()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Root + "UI/Player UI.prefab");
        var science = (RectTransform)prefab.GetComponentInChildren<HudScienceProgress>(true).transform;
        var culture = (RectTransform)prefab.GetComponentInChildren<HudCultureProgress>(true).transform;
        RectTransform victory = null;
        foreach (var rect in prefab.GetComponentsInChildren<RectTransform>(true))
            if (rect.name == "Victory Progress Button") victory = rect;
        Assert.That(victory, Is.Not.Null);
        Assert.That(science.parent, Is.EqualTo(culture.parent));
        Assert.That(science.parent, Is.EqualTo(victory.parent));
        var areas = new List<Rect>();
        foreach (var rect in new[] { science, culture, victory })
        {
            var scale = new Vector2(rect.localScale.x, rect.localScale.y);
            var size = Vector2.Scale(rect.rect.size, scale);
            if (rect != victory)
            {
                Assert.That(size.x, Is.GreaterThanOrEqualTo(350), rect.name);
                Assert.That(size.y, Is.GreaterThanOrEqualTo(75), rect.name);
            }
            var area = new Rect(rect.anchoredPosition + Vector2.Scale(rect.rect.min, scale), size);
            foreach (var existing in areas) Assert.That(area.Overlaps(existing), Is.False, rect.name);
            areas.Add(area);
        }
    }

    [Test]
    public void HerdLabelAcceptsItsNameButRejectsUnrelatedScreenClicksAndBehindCameraHits()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Root + "Units/Herd Label Prefab.prefab");
        var labelObject = Object.Instantiate(prefab);
        var cameraObject = new GameObject("Label Camera", typeof(Camera));
        var target = new GameObject("Herd");
        try
        {
            var camera = cameraObject.GetComponent<Camera>();
            camera.transform.position = new Vector3(0, 0, -10);
            var label = labelObject.GetComponent<HerdLabel>();
            label.Initialize(target.transform, "Deer", "Wild");
            var inspector = new SerializedObject(label);
            var name = (TMP_Text)inspector.FindProperty("herdNameText").objectReferenceValue;
            var namePoint = RectTransformUtility.WorldToScreenPoint(camera, name.transform.position);
            Assert.That(label.IsRaycastLocationValid(namePoint, camera), Is.True);
            Assert.That(label.IsRaycastLocationValid(new Vector2(-10000, -10000), camera), Is.False);
            foreach (var graphic in labelObject.GetComponentsInChildren<Graphic>(true))
                if (graphic != name && !(graphic is Image && graphic == inspector.FindProperty("ownerIconImage").objectReferenceValue))
                    Assert.That(graphic.raycastTarget, Is.False, graphic.name);
            labelObject.transform.position = camera.transform.position - camera.transform.forward;
            Assert.That(label.IsRaycastLocationValid(namePoint, camera), Is.False);
        }
        finally
        {
            Object.DestroyImmediate(labelObject);
            Object.DestroyImmediate(cameraObject);
            Object.DestroyImmediate(target);
        }
    }

    [Test]
    public void GovernorCandidatesPopulateScrollContentAndDetailsDoNotOverlap()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Root + "UI/Government Panel UI/Governor Panel.prefab");
        var inspector = new SerializedObject(prefab.GetComponent<GovernmentGovernorsUI>());
        var scroll = (ScrollRect)inspector.FindProperty("candidatesScroll").objectReferenceValue;
        Assert.That(inspector.FindProperty("candidatesListRoot").objectReferenceValue, Is.EqualTo(scroll.content));
        var empty = (TMP_Text)inspector.FindProperty("emptyText").objectReferenceValue;
        var roster = (ScrollRect)inspector.FindProperty("listScroll").objectReferenceValue;
        var rosterRect = (RectTransform)roster.transform;
        var rosterArea = new Rect(rosterRect.anchoredPosition + rosterRect.rect.min, rosterRect.rect.size);
        Assert.That(rosterArea.Contains(empty.rectTransform.anchoredPosition), Is.True);
        var areas = new List<Rect>();
        foreach (string field in new[] { "nameText", "identityText", "statsText", "characterText",
            "politicalIdentityText", "politicalStatusText", "grievancesText" })
        {
            var text = (TMP_Text)inspector.FindProperty(field).objectReferenceValue;
            Assert.That(text.fontSize, Is.GreaterThanOrEqualTo(20), field);
            var rect = text.rectTransform;
            var area = new Rect(rect.anchoredPosition + rect.rect.min, rect.rect.size);
            foreach (var existing in areas) Assert.That(area.Overlaps(existing), Is.False, field);
            areas.Add(area);
        }
    }

    [Test]
    public void BandStructureTooltipIncludesYieldsAndPackedEffects()
    {
        var structure = ScriptableObject.CreateInstance<BandStructureData>();
        try
        {
            structure.yields = new BandYieldSet { food = 6, science = 2 };
            structure.garrisonCapacityBonus = 3;
            structure.movementBonus = -1;
            structure.activeWhilePacked = true;
            structure.packedEffectMultiplier = .5f;
            var build = typeof(BandPanel).GetMethod("BuildStructureDetails", BindingFlags.Static | BindingFlags.NonPublic);
            var details = (string)build.Invoke(null, new object[] { structure });
            Assert.That(details, Does.Contain("+6 Food / turn").And.Contain("+2 Science / turn"));
            Assert.That(details, Does.Contain("+3 Garrison capacity").And.Contain("-1 Movement"));
            Assert.That(details, Does.Contain("Packed effects:").And.Contain("50"));
        }
        finally { Object.DestroyImmediate(structure); }
    }

    [TestCase(0f)]
    [TestCase(1f)]
    public void MountainReliefHasBroadSlopesAndMeetsTheTileBoundary(float prominence)
    {
        var host = new GameObject("Mountain Profile");
        host.SetActive(false);
        try
        {
            var manager = host.AddComponent<HexMapChunkManager>();
            var grid = new HexGrid();
            grid.GenerateFlatGrid(8, 8, 80f, 80f);
            typeof(HexMapChunkManager).GetField("grid", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(manager, grid);
            var tile = new HexTileData { isLand = true, elevationTier = ElevationTier.Mountain, mountainRangeId = 0,
                mountainRangeProfile01 = prominence, mountainRidgeDirectionXZ = Vector2.right };
            var sample = typeof(HexMapChunkManager).GetMethod("SampleMountainPeak", BindingFlags.Instance | BindingFlags.NonPublic);
            float Height(float distance) => (float)sample.Invoke(manager,
                new object[] { tile, 0, new Vector2(0, distance), 1f, distance });
            float peak = Height(0);
            Assert.That(peak, Is.InRange(1f, 2.4f));
            Assert.That(Height(.6f), Is.GreaterThan(peak * .2f));
            float previous = Height(.1f);
            Assert.That(previous, Is.LessThan(peak * 1.1f));
            for (int i = 2; i <= 10; i++)
            {
                float height = Height(i * .1f);
                Assert.That(height, Is.InRange(0, previous + .001f));
                previous = height;
            }
            Assert.That(Height(1), Is.EqualTo(0).Within(.0001f));
        }
        finally { Object.DestroyImmediate(host); }
    }

    [Test]
    public void MountainConnectionsJoinDifferentRangesButNotWater()
    {
        var host = new GameObject("Mountain Connections");
        host.SetActive(false);
        try
        {
            var generator = host.AddComponent<PlanetGenerator>();
            var manager = host.AddComponent<HexMapChunkManager>();
            typeof(HexMapChunkManager).GetField("planetGenerator", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(manager, generator);
            generator.data[0] = new HexTileData { isLand = true, elevationTier = ElevationTier.Mountain, mountainRangeId = 2, mountainRangeProfile01 = .3f };
            generator.data[1] = new HexTileData { isLand = true, elevationTier = ElevationTier.Mountain, mountainRangeId = 2, mountainRangeProfile01 = .7f };
            generator.data[2] = new HexTileData { isLand = true, elevationTier = ElevationTier.Mountain, mountainRangeId = 3 };
            var connect = typeof(HexMapChunkManager).GetMethod("MountainCornerConnection", BindingFlags.Instance | BindingFlags.NonPublic);
            float Height(int a, int b) => (float)connect.Invoke(manager, new object[] { a, b });
            Assert.That(Height(0, 1), Is.GreaterThan(0f));
            Assert.That(Height(0, 1), Is.EqualTo(Height(1, 0)).Within(.0001f));
            Assert.That(Height(0, 2), Is.GreaterThan(0f));
            generator.data[2].isRiver = true;
            Assert.That(Height(0, 2), Is.Zero);
            Assert.That(Height(0, -1), Is.Zero);
        }
        finally { Object.DestroyImmediate(host); }
    }

    [Test]
    public void UnitDetailsHaveSeparateReadableRowsInsideTheirPanel()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Root + "UI/UnitUI.prefab");
        var inspector = new SerializedObject(prefab.GetComponent<UnitInfoPanel>());
        var panel = (GameObject)inspector.FindProperty("unitInfoPanel").objectReferenceValue;
        var bounds = ((RectTransform)panel.transform).rect;
        var rectangles = new List<Rect>();
        foreach (string field in new[] { "unitNameText", "unitTypeText", "attackText", "defenseText",
            "healthText", "movePointsText", "attackPointsText", "rangeText", "workPointsText", "levelText", "experienceText" })
        {
            var text = (TMP_Text)inspector.FindProperty(field).objectReferenceValue;
            var rect = text.rectTransform;
            var area = new Rect(rect.anchoredPosition + rect.rect.min, rect.rect.size);
            Assert.That(area.width, Is.GreaterThanOrEqualTo(150), field);
            Assert.That(area.height, Is.GreaterThanOrEqualTo(28), field);
            Assert.That(bounds.Contains(area.min) && bounds.Contains(area.max), Is.True, field);
            foreach (var existing in rectangles) Assert.That(area.Overlaps(existing), Is.False, field);
            rectangles.Add(area);
        }
        Assert.That(panel.GetComponent<Image>().type, Is.EqualTo(Image.Type.Sliced));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void EveryResearchTitleFitsInsideTheVisibleFrame(bool culture)
    {
        var canvas = new GameObject("Test Canvas", typeof(Canvas));
        try
        {
            canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            string folder = Root + "UI/Tech and Culture UI/TechCulture Tree Backgrounds/";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(folder + (culture ? "New Culture UI Button.prefab" : "New Tech UI Button.prefab"));
            var node = Object.Instantiate(prefab, canvas.transform);
            var label = node.GetComponentInChildren<TMP_Text>();
            var icon = node.GetComponentsInChildren<Image>()[1];
            var visual = node.AddComponent<TreeNodeVisual>();
            visual.backgroundSprite = AssetDatabase.LoadAssetAtPath<Sprite>(Root + "UI/TechCulture Node Button.png");
            Assert.That(visual.backgroundSprite.border, Is.Not.EqualTo(Vector4.zero));
            foreach (string guid in AssetDatabase.FindAssets(culture ? "t:CultureData" : "t:TechData"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (culture)
                {
                    var data = AssetDatabase.LoadAssetAtPath<CultureData>(path);
                    label.text = data.cultureName;
                    icon.sprite = data.cultureIcon;
                }
                else
                {
                    var data = AssetDatabase.LoadAssetAtPath<TechData>(path);
                    label.text = data.techName;
                    icon.sprite = data.techIcon;
                }
                visual.Apply(node.GetComponent<Image>(), node.GetComponent<Button>(), label, 0, false, icon);
                label.ForceMeshUpdate();
                Assert.That(label.isTextTruncated, Is.False, path);
                Assert.That(label.textBounds.size.y, Is.LessThanOrEqualTo(label.rectTransform.rect.height + 0.1f), path);
                Assert.That(label.textBounds.size.x, Is.LessThanOrEqualTo(label.rectTransform.rect.width + 0.1f), path);
            }
        }
        finally { Object.DestroyImmediate(canvas); }
    }

    [Test]
    public void TacticalCellPointerClicksReachTheCellFromItsChildCollider()
    {
        var root = new GameObject("Test Cell");
        var events = new GameObject("Test Events", typeof(EventSystem));
        try
        {
            var cell = root.AddComponent<BattleCellView>();
            var terrain = new GameObject("Terrain", typeof(BoxCollider));
            terrain.transform.SetParent(root.transform);
            var clicks = new List<PointerEventData.InputButton>();
            cell.Clicked += (_, button) => clicks.Add(button);
            var pointer = new PointerEventData(events.GetComponent<EventSystem>());
            ExecuteEvents.ExecuteHierarchy(terrain, pointer, ExecuteEvents.pointerClickHandler);
            pointer.button = PointerEventData.InputButton.Right;
            ExecuteEvents.ExecuteHierarchy(terrain, pointer, ExecuteEvents.pointerClickHandler);
            Assert.That(clicks, Is.EqualTo(new[] { PointerEventData.InputButton.Left, PointerEventData.InputButton.Right }));
        }
        finally
        {
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(events);
        }
    }

    [Test]
    public void EscapeCancelsTacticalTargetingButRightClickDoesNot()
    {
        var keyboard = InputSystem.AddDevice<Keyboard>();
        var mouse = InputSystem.AddDevice<Mouse>();
        var root = new GameObject("Test Tactical Input");
        try
        {
            var input = root.AddComponent<BattleInputController>();
            input.SetActive(true);
            var update = typeof(BattleInputController).GetMethod("Update", BindingFlags.NonPublic | BindingFlags.Instance);
            input.SetMode(BattleInteractionMode.Movement);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
            InputSystem.Update();
            update.Invoke(input, null);
            Assert.That(input.Mode, Is.EqualTo(BattleInteractionMode.Selection));

            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Right));
            InputSystem.Update();
            input.SetMode(BattleInteractionMode.Attack);
            update.Invoke(input, null);
            Assert.That(input.Mode, Is.EqualTo(BattleInteractionMode.Attack));
        }
        finally
        {
            Object.DestroyImmediate(root);
            InputSystem.RemoveDevice(keyboard);
            InputSystem.RemoveDevice(mouse);
        }
    }
}
