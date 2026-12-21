using System;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public sealed class MainMenuBackgroundRotatorTests
{
    [Test]
    public void MenuSelectionAndLoadingPrefabUseTheSharedPresentation()
    {
        var menu = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Scripts Repo/UI/Game Startup.prefab");
        var loading = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Scripts Repo/UI/Loading UI Manager.prefab");
        Assert.That(menu, Is.Not.Null);
        Assert.That(loading, Is.Not.Null);

        var manager = menu.GetComponentInChildren<MainMenuManager>(true);
        Assert.That(manager, Is.Not.Null);
        var buttons = new[] { manager.newGameButton, manager.loadGameButton, manager.optionsButton, manager.quitGameButton };
        foreach (var button in buttons)
        {
            Assert.That(button, Is.Not.Null);
            Assert.That(button.colors.selectedColor, Is.EqualTo(buttons[0].colors.selectedColor));
            Assert.That(button.colors.selectedColor.r, Is.GreaterThan(.85f));
            Assert.That(button.colors.selectedColor.g, Is.GreaterThan(.85f));
            Assert.That(button.colors.selectedColor.b, Is.GreaterThan(.8f));
        }

        var menuShell = Array.Find(menu.GetComponentsInChildren<Image>(true), image => image.name == "Left Menu Shell");
        var loadingShell = Array.Find(loading.GetComponentsInChildren<Image>(true), image => image.name == "Info Panel");
        Assert.That(menuShell, Is.Not.Null);
        Assert.That(loadingShell, Is.Not.Null);
        Assert.That(loadingShell.sprite, Is.EqualTo(menuShell.sprite).And.Not.Null);
        var menuTitle = Array.Find(menu.GetComponentsInChildren<TMPro.TMP_Text>(true), text => text.name == "Game Title");
        var loadingTitle = Array.Find(loading.GetComponentsInChildren<TMPro.TMP_Text>(true), text => text.name == "Game Title");
        Assert.That(menuTitle, Is.Not.Null);
        Assert.That(loadingTitle, Is.Not.Null);
        Assert.That(loadingTitle.font, Is.EqualTo(menuTitle.font).And.Not.Null);
        var background = loading.GetComponentInChildren<LoadingHistoricalBackground>(true);
        Assert.That(background, Is.Not.Null);
        Assert.That(new SerializedObject(background).FindProperty("backgroundRotator").objectReferenceValue,
            Is.SameAs(loading.GetComponentInChildren<MainMenuBackgroundRotator>(true)));
    }

    [TestCase(1920, 1080)]
    [TestCase(3440, 1440)]
    public void PansLeftForSixteenSecondsThenCrossfadesWithoutExposingTheBackdrop(int width, int height)
    {
        var viewport = new GameObject("Viewport", typeof(RectTransform));
        var texture = new Texture2D(32, 16);
        var wide = Sprite.Create(texture, new Rect(0, 0, 32, 16), Vector2.one * .5f);
        var square = Sprite.Create(texture, new Rect(0, 0, 16, 16), Vector2.one * .5f);
        var catalog = ScriptableObject.CreateInstance<HistoricalBackgroundCatalog>();
        string key = "MainMenuBackgroundRotatorTests." + Guid.NewGuid();
        try
        {
            ((RectTransform)viewport.transform).sizeDelta = new Vector2(width, height);
            var background = new GameObject("Background", typeof(Image)).GetComponent<Image>();
            background.transform.SetParent(viewport.transform, false);
            var controls = new GameObject("Controls", typeof(RectTransform));
            controls.transform.SetParent(viewport.transform, false);
            var rotator = viewport.AddComponent<MainMenuBackgroundRotator>();
            var settings = new SerializedObject(rotator);
            settings.FindProperty("persistenceKey").stringValue = key;
            settings.FindProperty("catalog").objectReferenceValue = catalog;
            settings.ApplyModifiedPropertiesWithoutUndo();
            var catalogSettings = new SerializedObject(catalog);
            var sprites = catalogSettings.FindProperty("backgrounds");
            sprites.arraySize = 2;
            sprites.GetArrayElementAtIndex(0).objectReferenceValue = wide;
            sprites.GetArrayElementAtIndex(1).objectReferenceValue = square;
            catalogSettings.ApplyModifiedPropertiesWithoutUndo();
            rotator.Initialize(background);

            var initial = rotator.CurrentSprite;
            var incoming = viewport.transform.GetChild(1).GetComponent<Image>();
            Assert.That(controls.transform.GetSiblingIndex(), Is.EqualTo(2));
            Assert.That(incoming.raycastTarget, Is.False);
            float startX = background.rectTransform.anchoredPosition.x;
            Assert.That(startX, Is.GreaterThan(0f));
            Assert.That(startX - background.rectTransform.rect.width * .5f, Is.EqualTo(-width * .5f).Within(.01f));

            Advance(rotator, 8f);
            Assert.That(background.rectTransform.anchoredPosition.x, Is.EqualTo(0f).Within(.01f));
            Advance(rotator, 7.5f);
            Assert.That(incoming.enabled, Is.False);
            Advance(rotator, .5f);
            Assert.That(background.rectTransform.anchoredPosition.x, Is.EqualTo(-startX).Within(.01f));
            Assert.That(background.rectTransform.anchoredPosition.x + background.rectTransform.rect.width * .5f,
                Is.EqualTo(width * .5f).Within(.01f));
            Assert.That(incoming.sprite, Is.Not.EqualTo(initial));
            Assert.That(incoming.color.a, Is.Zero);

            Advance(rotator, .5f);
            Assert.That(incoming.color.a, Is.EqualTo(.5f).Within(.001f));
            Assert.That(background.color.a, Is.EqualTo(1f));
            var next = incoming.sprite;
            float nextStartX = incoming.rectTransform.anchoredPosition.x;
            Advance(rotator, .5f);
            Assert.That(rotator.CurrentSprite, Is.EqualTo(next));
            Assert.That(background.rectTransform.anchoredPosition.x, Is.EqualTo(nextStartX).Within(.01f));
            Assert.That(incoming.enabled, Is.False);
        }
        finally
        {
            PlayerPrefs.DeleteKey(key);
            PlayerPrefs.Save();
            Object.DestroyImmediate(viewport);
            Object.DestroyImmediate(wide);
            Object.DestroyImmediate(square);
            Object.DestroyImmediate(texture);
            Object.DestroyImmediate(catalog);
        }
    }

    [Test]
    public void LoadingSessionAnimatesResizesAndRestartsWithoutExtraDraws()
    {
        var root = new GameObject("Loading", typeof(RectTransform));
        var texture = new Texture2D(32, 16);
        var first = Sprite.Create(texture, new Rect(0, 0, 16, 16), Vector2.one * .5f);
        var second = Sprite.Create(texture, new Rect(16, 0, 16, 16), Vector2.one * .5f);
        var catalog = ScriptableObject.CreateInstance<HistoricalBackgroundCatalog>();
        string key = "LoadingBackgroundTests." + Guid.NewGuid();
        try
        {
            ((RectTransform)root.transform).sizeDelta = new Vector2(1920, 1080);
            var viewport = new GameObject("Viewport", typeof(RectTransform));
            viewport.transform.SetParent(root.transform, false);
            var viewportRect = (RectTransform)viewport.transform;
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.sizeDelta = Vector2.zero;
            var image = new GameObject("Artwork", typeof(Image)).GetComponent<Image>();
            image.transform.SetParent(viewport.transform, false);
            var shell = new GameObject("Shell", typeof(RectTransform));
            shell.transform.SetParent(root.transform, false);

            var catalogSettings = new SerializedObject(catalog);
            var sprites = catalogSettings.FindProperty("backgrounds");
            sprites.arraySize = 2;
            sprites.GetArrayElementAtIndex(0).objectReferenceValue = first;
            sprites.GetArrayElementAtIndex(1).objectReferenceValue = second;
            catalogSettings.ApplyModifiedPropertiesWithoutUndo();

            var rotator = root.AddComponent<MainMenuBackgroundRotator>();
            rotator.enabled = false;
            var rotatorSettings = new SerializedObject(rotator);
            rotatorSettings.FindProperty("catalog").objectReferenceValue = catalog;
            rotatorSettings.FindProperty("persistenceKey").stringValue = key;
            rotatorSettings.ApplyModifiedPropertiesWithoutUndo();
            var loading = root.AddComponent<LoadingHistoricalBackground>();
            var loadingSettings = new SerializedObject(loading);
            loadingSettings.FindProperty("catalog").objectReferenceValue = catalog;
            loadingSettings.FindProperty("artworkImage").objectReferenceValue = image;
            loadingSettings.FindProperty("artworkViewport").objectReferenceValue = viewportRect;
            loadingSettings.FindProperty("infoPanel").objectReferenceValue = shell.transform;
            loadingSettings.FindProperty("backgroundRotator").objectReferenceValue = rotator;
            loadingSettings.FindProperty("persistenceKey").stringValue = key;
            loadingSettings.ApplyModifiedPropertiesWithoutUndo();

            loading.BeginSession();
            Assert.That(rotator.enabled, Is.True);
            var initial = image.sprite;
            string history = PlayerPrefs.GetString(key);
            loading.BeginSession();
            Assert.That(PlayerPrefs.GetString(key), Is.EqualTo(history));
            Advance(rotator, 8f);
            Assert.That(image.rectTransform.anchoredPosition.x, Is.EqualTo(0f).Within(.01f));
            ((RectTransform)root.transform).sizeDelta = new Vector2(2560, 1080);
            rotator.RefreshLayout();
            Assert.That(image.rectTransform.anchoredPosition.x, Is.EqualTo(0f).Within(.01f));
            Advance(rotator, 8f);
            Advance(rotator, 1f);
            Assert.That(image.sprite, Is.Not.EqualTo(initial));

            loading.EndSession();
            Assert.That(rotator.enabled, Is.False);
            loading.BeginSession();
            Assert.That(rotator.enabled, Is.True);
            Assert.That(image.sprite, Is.EqualTo(initial));
            Assert.That(image.rectTransform.anchoredPosition.x, Is.GreaterThan(0f));
        }
        finally
        {
            PlayerPrefs.DeleteKey(key);
            PlayerPrefs.Save();
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(first);
            Object.DestroyImmediate(second);
            Object.DestroyImmediate(texture);
            Object.DestroyImmediate(catalog);
        }
    }

    private static void Advance(MainMenuBackgroundRotator rotator, float seconds) =>
        typeof(MainMenuBackgroundRotator).GetMethod("Advance", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(rotator, new object[] { seconds });
}
