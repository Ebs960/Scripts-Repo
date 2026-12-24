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
