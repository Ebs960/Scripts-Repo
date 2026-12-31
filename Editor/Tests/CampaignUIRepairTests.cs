using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using MapSize = GameManager.MapSize;

public sealed class CampaignUIRepairTests
{
    [TestCase(96, 48, 384f, 192f)]
    [TestCase(120, 69, 600f, 300f)]
    [TestCase(256, 128, 1024f, 514f)]
    [TestCase(148, 74, 592f, 296f)]
    public void GridPeriodMatchesGeometryAndPickingAcrossRepeatedSeams(int columns, int rows, float width, float height)
    {
        var grid = new HexGrid();
        grid.GenerateFlatGrid(columns, rows, width, height);
        float radius = Mathf.Min(width / (columns * Mathf.Sqrt(3f)), height / (1.5f * (rows + 0.5f)));
        Assert.That(grid.HorizontalPeriod, Is.EqualTo(Mathf.Sqrt(3f) * radius * columns).Within(0.001f));
        Assert.That(grid.GetLookupData().s, Is.EqualTo(radius).Within(0.00001f));
        Assert.That(grid.tileCenters[0].x, Is.EqualTo(-width * 0.5f + Mathf.Sqrt(3f) * radius * 0.5f).Within(0.001f));
        for (int row = 0; row < rows; row++)
            foreach (int column in new[] { 0, columns / 2, columns - 1 })
            {
                int index = row * columns + column;
                for (int copy = -5; copy <= 5; copy++)
                {
                    var point = grid.tileCenters[index] + Vector3.right * (copy * grid.HorizontalPeriod);
                    Assert.That(grid.GetTileAtPosition(point), Is.EqualTo(index), $"row={row}, col={column}, copy={copy}");
                }
            }
    }

    [Test]
    public void LegacyMapSizeIsPreservedOnlyWhenExplicitlyAllowed()
    {
        Assert.That(GameManager.ValidateMapSize((MapSize)3, true), Is.EqualTo((MapSize)3));
        GameManager.GetFlatTileResolution((MapSize)3, out int columns, out int rows);
        Assert.That(columns * rows, Is.EqualTo(148 * 74));
        LogAssert.Expect(LogType.Warning, "[GameManager] Invalid map size 3; using Standard.");
        Assert.That(GameManager.ValidateMapSize((MapSize)3), Is.EqualTo(MapSize.Standard));
        LogAssert.Expect(LogType.Warning, "[GameManager] Invalid map size -1; using Standard.");
        Assert.That(GameManager.ValidateMapSize((MapSize)(-1), true), Is.EqualTo(MapSize.Standard));
    }

    [Test]
    public void PanoramasPreserveAspectAndIgnoreObsoleteSpacingAndMarkers()
    {
        var texture = new Texture2D(80, 20);
        var sprite = Sprite.Create(texture, new Rect(0, 0, 80, 20), Vector2.zero);
        var content = new GameObject("Content", typeof(RectTransform));
        try
        {
            var segments = new[]
            {
                new TreePanoramaSegment { sprite = sprite, startAge = (TechAge)2, endAge = (TechAge)3 },
                new TreePanoramaSegment { sprite = sprite, startAge = (TechAge)0, endAge = (TechAge)1 }
            };
            var placements = TreePanorama.Resolve(segments, 1f, 100f, 70f);
            Assert.That(placements[0].rect.size, Is.EqualTo(new Vector2(400f, 100f)));
            Assert.That(placements[1].rect.xMin, Is.EqualTo(placements[0].rect.xMax));
            Assert.That(TreePanorama.Size(placements), Is.EqualTo(new Vector2(800f, 100f)));
            var rendered = TreePanorama.Render((RectTransform)content.transform, placements, true);
            Assert.That(rendered.childCount, Is.EqualTo(2));
            Assert.That(rendered.GetComponentsInChildren<Image>().All(image => !image.raycastTarget && image.preserveAspect), Is.True);
        }
        finally
        {
            Object.DestroyImmediate(content);
            Object.DestroyImmediate(sprite);
            Object.DestroyImmediate(texture);
        }
    }

    [Test]
    public void ContentBoundsRemainIdempotentAndPreserveAuthoredNodePositions()
    {
        var root = new GameObject("Tree", typeof(RectTransform));
        var content = (RectTransform)root.transform;
        var node = (RectTransform)new GameObject("Node", typeof(RectTransform)).transform;
        node.SetParent(content, false);
        node.anchorMin = node.anchorMax = node.pivot = new Vector2(0f, 1f);
        node.anchoredPosition = new Vector2(-120f, 80f);
        node.sizeDelta = new Vector2(300f, 200f);
        try
        {
            TreeContentBounds.Fit(content, new Vector2(800f, 400f));
            Vector2 size = content.rect.size;
            Vector2 position = node.anchoredPosition;
            Vector2 layoutPosition = TreeContentBounds.ToLayoutPosition(content, node.localPosition);
            TreeContentBounds.Fit(content, new Vector2(800f, 400f));
            Assert.That(Vector2.Distance(content.rect.size, size), Is.LessThan(0.001f));
            Assert.That(node.anchoredPosition, Is.EqualTo(position));
            Assert.That(Vector2.Distance(TreeContentBounds.ToLayoutPosition(content, node.localPosition), layoutPosition), Is.LessThan(0.001f));
        }
        finally { Object.DestroyImmediate(root); }
    }

    [TestCase("Tech/Technology UI.prefab")]
    [TestCase("Culture/Culture UI.prefab")]
    public void AuthoredTreeViewportClipsAndBlocksClicksWithoutAStencilMask(string path)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Scripts Repo/" + path);
        Assert.That(prefab, Is.Not.Null);
        var scroll = prefab.GetComponentsInChildren<ScrollRect>(true).First(item => item.viewport != null);
        Assert.That(scroll.viewport.GetComponent<RectMask2D>(), Is.Not.Null);
        Assert.That(scroll.viewport.GetComponent<Mask>(), Is.Null);
        Assert.That(scroll.viewport.anchorMin, Is.EqualTo(Vector2.zero));
        Assert.That(scroll.viewport.anchorMax, Is.EqualTo(Vector2.one));
        var image = scroll.viewport.GetComponent<Image>();
        Assert.That(image.color.a, Is.EqualTo(1f));
        Assert.That(image.raycastTarget, Is.True);
    }

    [Test]
    public void EveryWorldSettingCombinationHasItsOwnMapName()
    {
        var names = new System.Collections.Generic.Dictionary<string, string>();
        for (int climate = 0; climate < MapTypeNameGenerator.Climates.Length; climate++)
            for (int moisture = 0; moisture < MapTypeNameGenerator.Moistures.Length; moisture++)
                for (int land = 0; land < 6; land++)
                    for (int roughness = 0; roughness < MapTypeNameGenerator.ElevationLevels; roughness++)
                    {
                        string name = MapTypeNameGenerator.GetMapTypeName(climate, moisture, land, roughness);
                        string key = $"climate {climate}, moisture {moisture}, land {land}, roughness {roughness}";
                        Assert.That(names.ContainsKey(name), Is.False, $"'{name}' is shared by {key} and {(names.TryGetValue(name, out var other) ? other : "")}");
                        names[name] = key;
                    }
    }

    [Test]
    public void MissingPanelTransitionLeavesTheExistingPanelVisible()
    {
        var root = new GameObject("UI Transition Test");
        var tree = new GameObject("Existing Tree");
        try
        {
            var manager = root.AddComponent<UIManager>();
            manager.techPanel = tree;
            typeof(UIManager).GetMethod("RebuildPanelRegistry", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(manager, null);
            LogAssert.Expect(LogType.Warning, "[UIManager] Cannot open unregistered or missing panel 'MissingPanel'.");
            Assert.That(manager.TryShowPanel("MissingPanel"), Is.False);
            Assert.That(tree.activeSelf, Is.True);
        }
        finally
        {
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(tree);
        }
    }

    [Test]
    public void CompletionSplashQueuesTechnologyAndCultureWithTheirOwnIcons()
    {
        var managerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Scripts Repo/UI/UI Manager.prefab");
        var reference = new SerializedObject(managerPrefab.GetComponent<UIManager>())
            .FindProperty("researchPopupPrefab").objectReferenceValue as ResearchPopupUI;
        Assert.That(reference, Is.Not.Null);
        var popup = Object.Instantiate(reference);
        var tech = ScriptableObject.CreateInstance<TechData>();
        var culture = ScriptableObject.CreateInstance<CultureData>();
        var texture = new Texture2D(4, 4);
        var techIcon = Sprite.Create(texture, new Rect(0, 0, 2, 2), Vector2.zero);
        var cultureIcon = Sprite.Create(texture, new Rect(2, 0, 2, 2), Vector2.zero);
        try
        {
            var serialized = new SerializedObject(popup);
            var root = (GameObject)serialized.FindProperty("popupRoot").objectReferenceValue;
            var title = (TMPro.TextMeshProUGUI)serialized.FindProperty("titleText").objectReferenceValue;
            var icon = (Image)serialized.FindProperty("iconImage").objectReferenceValue;
            typeof(ResearchPopupUI).GetField("autoHideSeconds", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(popup, 0f);
            typeof(ResearchPopupUI).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(popup, null);
            var showNext = typeof(ResearchPopupUI).GetMethod("ShowNextNotice",
                BindingFlags.NonPublic | BindingFlags.Instance);
            tech.techName = "Shelter";
            tech.techIcon = techIcon;
            culture.cultureName = "Language";
            culture.cultureIcon = cultureIcon;

            popup.ShowTechPopup(null, tech);
            popup.ShowCulturePopup(null, culture);
            Assert.That(root.activeSelf, Is.False, "Notices wait for campaign presentation.");
            showNext.Invoke(popup, null);
            Assert.That(root.activeInHierarchy, Is.True);
            Assert.That(title.text, Is.EqualTo("Technology unlocked: Shelter"));
            Assert.That(icon.sprite, Is.SameAs(techIcon));
            Assert.That(popup.transform.localScale, Is.EqualTo(Vector3.one));
            popup.Hide();
            Assert.That(root.activeSelf, Is.False);
            showNext.Invoke(popup, null);
            Assert.That(title.text, Is.EqualTo("Culture unlocked: Language"));
            Assert.That(icon.sprite, Is.SameAs(cultureIcon));
        }
        finally
        {
            Object.DestroyImmediate(popup.gameObject);
            Object.DestroyImmediate(tech);
            Object.DestroyImmediate(culture);
            Object.DestroyImmediate(techIcon);
            Object.DestroyImmediate(cultureIcon);
            Object.DestroyImmediate(texture);
        }
    }
}
