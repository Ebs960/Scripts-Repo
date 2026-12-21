using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Pans through the shared historical background selection while the main menu is visible.
/// </summary>
[DisallowMultipleComponent]
public class MainMenuBackgroundRotator : MonoBehaviour
{
    [Tooltip("Shared artwork catalog. Assign the same asset to the loading screen so both share one selection history.")]
    [SerializeField] private HistoricalBackgroundCatalog catalog;
    [Tooltip("Legacy per-component sprites. Still honoured (appended after the catalog); prefer moving them into the catalog asset.")]
    [SerializeField] private List<Sprite> backgroundSprites = new List<Sprite>();
    [SerializeField] private Image backgroundImage;
    [Tooltip("Legacy fallback. The catalog's fallback takes precedence when assigned.")]
    [SerializeField] private Sprite fallbackSprite;
    [SerializeField] private string persistenceKey = HistoricalBackgroundSelector.DefaultPersistenceKey;
    [SerializeField, Min(.01f)] private float panSeconds = 16f;
    [SerializeField, Min(.01f)] private float crossfadeSeconds = 1f;

    private const float MinimumHorizontalTravel = .1f;
    private List<Sprite> sprites;
    private Sprite fallback;
    private Image incomingImage;
    private float panElapsed;
    private float fadeElapsed;
    private bool initialized;
    private bool fitting;

    public Sprite CurrentSprite => backgroundImage != null ? backgroundImage.sprite : null;

    private float PanProgress => Mathf.Clamp01(panElapsed / Mathf.Max(.01f, panSeconds));

    private void Start()
    {
        Initialize(null);
    }

    public void Initialize(Image target)
    {
        if (backgroundImage == null) backgroundImage = target;
        if (initialized || backgroundImage == null) return;
        initialized = true;

        sprites = HistoricalBackgroundSelector.BuildCatalog(catalog, backgroundSprites);
        WarnIfLegacySpritesDiverge(sprites);
        fallback = HistoricalBackgroundSelector.ResolveFallback(catalog, fallbackSprite);
        HistoricalBackgroundSelector.ApplyBackground(backgroundImage,
            HistoricalBackgroundSelector.Draw(sprites, fallback, persistenceKey));

        if (sprites.Count > 1)
        {
            var overlay = new GameObject("Incoming Historical Background", typeof(RectTransform), typeof(Image));
            overlay.layer = backgroundImage.gameObject.layer;
            overlay.transform.SetParent(backgroundImage.transform.parent, false);
            overlay.transform.SetSiblingIndex(backgroundImage.transform.GetSiblingIndex() + 1);
            incomingImage = overlay.GetComponent<Image>();
            HistoricalBackgroundSelector.ApplyBackground(incomingImage, null);
        }
        UpdateCover();
    }

    public void Restart(Image target, HistoricalBackgroundCatalog sharedCatalog, string sharedPersistenceKey)
    {
        if (!initialized)
        {
            catalog = sharedCatalog;
            persistenceKey = sharedPersistenceKey;
            Initialize(target);
            return;
        }

        panElapsed = 0f;
        fadeElapsed = 0f;
        if (incomingImage != null) HistoricalBackgroundSelector.ApplyBackground(incomingImage, null);
        HistoricalBackgroundSelector.ApplyBackground(backgroundImage,
            HistoricalBackgroundSelector.Draw(sprites, fallback, persistenceKey));
        UpdateCover();
    }

    public void RefreshLayout() => UpdateCover();

    private void Update() => Advance(Time.unscaledDeltaTime);

    private void Advance(float deltaTime)
    {
        if (incomingImage == null) return;

        if (incomingImage.sprite != null)
        {
            fadeElapsed += deltaTime;
            float opacity = Mathf.Clamp01(fadeElapsed / Mathf.Max(.01f, crossfadeSeconds));
            incomingImage.color = new Color(1f, 1f, 1f, opacity);
            if (opacity < 1f) return;

            HistoricalBackgroundSelector.ApplyBackground(backgroundImage, incomingImage.sprite);
            HistoricalBackgroundSelector.ApplyBackground(incomingImage, null);
            panElapsed = 0f;
            UpdateCover();
            return;
        }

        panElapsed += deltaTime;
        float progress = PanProgress;
        SetPanPosition(backgroundImage.rectTransform, progress);
        if (progress < 1f) return;

        fadeElapsed = 0f;
        HistoricalBackgroundSelector.ApplyBackground(incomingImage,
            HistoricalBackgroundSelector.Draw(sprites, fallback, persistenceKey));
        incomingImage.color = new Color(1f, 1f, 1f, 0f);
        UpdateCover();
    }

    // Shared history only stays continuous when both screens see the identical catalog.
    private void WarnIfLegacySpritesDiverge(List<Sprite> effective)
    {
        if (catalog == null)
        {
            if (effective.Count > 0)
                Debug.LogWarning("[MainMenuBackgroundRotator] No HistoricalBackgroundCatalog assigned. The loading screen cannot share this background history until the same catalog asset is assigned to both.", this);
            return;
        }
        int catalogCount = HistoricalBackgroundSelector.BuildCatalog(catalog, null).Count;
        if (effective.Count != catalogCount)
            Debug.LogWarning("[MainMenuBackgroundRotator] Legacy backgroundSprites contain artwork missing from the shared catalog; move them into the catalog asset so the Main Menu and loading screen share one shuffle history.", this);
    }

    private void OnEnable()
    {
        UpdateCover();
    }

    private void OnRectTransformDimensionsChange()
    {
        UpdateCover();
    }

    private void UpdateCover()
    {
        if (fitting || backgroundImage == null || backgroundImage.sprite == null) return;
        fitting = true;
        FitImage(backgroundImage, PanProgress);
        if (incomingImage != null && incomingImage.sprite != null) FitImage(incomingImage, 0f);
        fitting = false;
    }

    private void FitImage(Image image, float progress)
    {
        var rect = image.rectTransform;
        var viewport = rect.parent as RectTransform;
        if (!HistoricalBackgroundSelector.FitCover(image, viewport) || incomingImage == null) return;

        // A cover-fit image can be exactly the viewport width, leaving nothing to pan.
        float minimumWidth = viewport.rect.width * (1f + MinimumHorizontalTravel);
        if (rect.sizeDelta.x > 0f && rect.sizeDelta.x < minimumWidth)
            rect.sizeDelta *= minimumWidth / rect.sizeDelta.x;
        SetPanPosition(rect, progress);
    }

    private static void SetPanPosition(RectTransform rect, float progress)
    {
        if (!(rect.parent is RectTransform viewport)) return;
        float halfTravel = Mathf.Max(0f, rect.rect.width - viewport.rect.width) * .5f;
        rect.anchoredPosition = new Vector2(Mathf.Lerp(halfTravel, -halfTravel, progress), 0f);
    }

    public static Vector2 CalculateCoverSize(Vector2 viewport, Vector2 artwork)
    {
        return HistoricalBackgroundSelector.CalculateCoverSize(viewport, artwork);
    }
}
