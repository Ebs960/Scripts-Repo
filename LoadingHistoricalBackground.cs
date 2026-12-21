using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Coordinates the regular loading screen's shared background animation and responsive menu shell.
/// </summary>
[DisallowMultipleComponent]
public class LoadingHistoricalBackground : MonoBehaviour
{
    [Tooltip("Shared artwork catalog. Must be the same asset the Main Menu rotator uses so both share one shuffle history.")]
    [SerializeField] private HistoricalBackgroundCatalog catalog;
    [Tooltip("Image inside the clipped viewport that displays the artwork.")]
    [SerializeField] private Image artworkImage;
    [Tooltip("Clipped viewport (RectMask2D) behind the loading panel.")]
    [SerializeField] private RectTransform artworkViewport;
    [Tooltip("Menu artwork panel on the left (title, status, progress).")]
    [SerializeField] private RectTransform infoPanel;
    [SerializeField] private MainMenuBackgroundRotator backgroundRotator;
    [SerializeField, Range(.2f, .6f)] private float infoPanelWidthFraction = .35f;
    [Tooltip("Minimum information panel width in canvas units so text stays readable on narrow screens.")]
    [SerializeField] private float infoPanelMinWidth = 320f;
    [SerializeField] private string persistenceKey = HistoricalBackgroundSelector.DefaultPersistenceKey;

    private bool sessionActive;
    private bool fitting;
    private bool warnedMissingCatalog;

    public bool SessionActive => sessionActive;
    public Sprite CurrentSprite => artworkImage != null ? artworkImage.sprite : null;

    /// <summary>
    /// Starts the background animation once per loading session.
    /// </summary>
    public void BeginSession()
    {
        if (sessionActive) return;
        sessionActive = true;

        if (artworkImage == null)
        {
            Debug.LogWarning("[LoadingHistoricalBackground] No artwork Image assigned; the solid navy base will be shown.", this);
            return;
        }
        if (catalog == null && !warnedMissingCatalog)
        {
            warnedMissingCatalog = true;
            Debug.LogWarning("[LoadingHistoricalBackground] No HistoricalBackgroundCatalog assigned. Assign the same catalog asset used by the Main Menu to show shared historical artwork.", this);
        }

        ApplyLayout();
        if (backgroundRotator != null)
        {
            backgroundRotator.Restart(artworkImage, catalog, persistenceKey);
            backgroundRotator.enabled = true;
        }
        else
        {
            Debug.LogWarning("[LoadingHistoricalBackground] No background rotator assigned; artwork will remain static.", this);
            var sprites = HistoricalBackgroundSelector.BuildCatalog(catalog, null);
            Sprite fallback = HistoricalBackgroundSelector.ResolveFallback(catalog, null);
            HistoricalBackgroundSelector.ApplyBackground(artworkImage,
                HistoricalBackgroundSelector.Draw(sprites, fallback, persistenceKey));
            ApplyLayout();
        }
    }

    public void EndSession()
    {
        sessionActive = false;
        if (backgroundRotator != null) backgroundRotator.enabled = false;
    }

    private void OnEnable()
    {
        ApplyLayout();
    }

    private void OnRectTransformDimensionsChange()
    {
        ApplyLayout();
    }

    private void ApplyLayout()
    {
        if (fitting) return;
        fitting = true;
        ApplyResponsiveSplit();
        if (backgroundRotator != null)
            backgroundRotator.RefreshLayout();
        else if (artworkImage != null && artworkImage.sprite != null)
            HistoricalBackgroundSelector.FitCover(artworkImage, artworkViewport != null ? artworkViewport : artworkImage.rectTransform.parent as RectTransform);
        fitting = false;
    }

    // Mirrors MainMenuPresentation: 35% shell width with a readable minimum on narrow screens.
    private void ApplyResponsiveSplit()
    {
        var panel = transform as RectTransform;
        if (panel == null) return;
        Vector2 size = panel.rect.size;
        if (size.x <= 0f || size.y <= 0f) return;
        float shellWidth = Mathf.Min(size.x, Mathf.Max(infoPanelMinWidth, size.x * infoPanelWidthFraction));
        float split = shellWidth / size.x;
        if (infoPanel != null)
        {
            infoPanel.anchorMin = new Vector2(0f, 0f);
            infoPanel.anchorMax = new Vector2(split, 1f);
            infoPanel.offsetMin = Vector2.zero;
            infoPanel.offsetMax = Vector2.zero;
        }
        if (artworkViewport != null)
        {
            artworkViewport.anchorMin = Vector2.zero;
            artworkViewport.anchorMax = Vector2.one;
            artworkViewport.offsetMin = Vector2.zero;
            artworkViewport.offsetMax = Vector2.zero;
        }
    }
}
