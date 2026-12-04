using System;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public sealed class MainMenuBackgroundRotatorTests
{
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

    private static void Advance(MainMenuBackgroundRotator rotator, float seconds) =>
        typeof(MainMenuBackgroundRotator).GetMethod("Advance", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(rotator, new object[] { seconds });
}
