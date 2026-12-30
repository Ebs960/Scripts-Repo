using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

[DisallowMultipleComponent]
public class TreePanelView : MonoBehaviour
{
    [Header("Shared Shell")]
    public RectTransform panelShell;
    public RectTransform header;
    public RectTransform treeViewport;
    public RectTransform selectedNodeArea;
    public Image shellSurface;
    public Image headerSurface;
    public Image infoSurface;
    public Sprite surfaceSprite;
    [Tooltip("Tech/Culture Main Shell: transparent opening, blue header, gold frame. Slice the full header band into the top border.")]
    public Sprite mainShellSprite;
    [Tooltip("Research Progress Bar Background: shared blue/gold channel artwork, not the legacy parchment HUD bar.")]
    public Sprite researchProgressSprite;
    public RectTransform researchProgress;
    public Image progressBackgroundImage;
    public Image progressFillImage;
    public TMP_Text turnsRemainingText;
    [Tooltip("Normalized left, bottom, right, top insets of the fill channel inside the progress artwork.")]
    public Vector4 progressChannelInsets = new Vector4(0.04f, 0.44f, 0.04f, 0.44f);
    public Color progressFillColor = new Color(0.25f, 0.65f, 0.78f);
    public bool arrangeAssignedRegions = true;
    public bool fullScreen = true;
    public bool hidePermanentDetails = true;
    [Min(0)] public float frameInset = 3;
    [Header("Horizontal Scrollbar")]
    [Tooltip("Scrollbar Icon: horizontal navy and gold track. Transparent padding around the artwork is cropped at runtime.")]
    public Sprite scrollbarTrackSprite;
    [Tooltip("Scroll Bar Button Thing Icon: gold medallion used as the handle.")]
    public Sprite scrollbarHandleSprite;
    [Range(12, 48)] public float scrollbarHeight = 24;
    [Min(0)] public float scrollbarGap = 5;
    public GameObject[] legacyInformationPanels;
    public RectTransform navigationGroup;
    public Button closeButton;
    [Min(36)] public float headerHeight = 52;
    [Min(160)] public float informationHeight = 224;
    public TMP_Text titleText;
    public TMP_Text focusText;
    public TMP_Text progressText;
    public Slider progressBar;
    public Slider selectedProgressBar;
    public Button researchButton;
    public TMP_Text researchButtonText;
    public Button zoomInButton;
    public Button zoomOutButton;
    public Button resetViewButton;
    public Button focusResearchButton;
    public Color shellColor = Color.white;
    public Color regionColor = new Color(0.035f, 0.085f, 0.16f, 0.98f);
    private UnityAction researchAction;
    private UnityAction focusAction;
    private TreeNavigation navigation;
    private UnityAction closeAction;
    private bool generatedClose;
    private RectTransform progressChannel;
    private bool arranging;
    private float normalizedProgress;
    private ScrollRect treeScroll;
    private RectTransform scrollbarRect;
    private Sprite croppedTrack, croppedHandle, croppedTrackSource, croppedHandleSource;
    // Opaque artwork inside the source textures: left, bottom, width, height as fractions.
    private static readonly Rect TrackArtwork = new Rect(0.0115f, 0.4157f, 0.9774f, 0.1906f);
    private static readonly Rect HandleArtwork = new Rect(0.0375f, 0.0407f, 0.9235f, 0.9322f);

    public static TreePanelView GetOrCreateShell(MonoBehaviour owner, GameObject panel, ScrollRect scroll, Button existingClose)
    {
        if (owner == null) return null;
        if (panel == null) panel = owner.gameObject;
        var view = panel.GetComponent<TreePanelView>();
        if (view == null) view = panel.AddComponent<TreePanelView>();
        view.PrepareShell(owner, panel, scroll, existingClose);
        return view;
    }

    public void PrepareShell(MonoBehaviour owner, GameObject panel, ScrollRect scroll, Button existingClose)
    {
        if (panel == null) panel = owner.gameObject;
        if (panelShell == null) panelShell = panel.transform as RectTransform;
        if (treeViewport == null && scroll != null) treeViewport = scroll.transform as RectTransform;
        var previousSurface = panel.GetComponent<Image>();
        if (shellSurface == null || shellSurface == previousSurface)
        {
            var artwork = panel.transform.Find("ShellArtwork") as RectTransform;
            if (artwork == null) artwork = CreateRect("ShellArtwork", panel.transform);
            PlaceChild(artwork, Vector2.zero, Vector2.one);
            shellSurface = artwork.GetComponent<Image>();
            if (shellSurface == null) shellSurface = artwork.gameObject.AddComponent<Image>();
        }
        if (previousSurface != null && previousSurface != shellSurface)
        {
            previousSurface.material = null;
            previousSurface.sprite = null;
            previousSurface.color = new Color(regionColor.r, regionColor.g, regionColor.b, 1f);
            previousSurface.raycastTarget = true;
            var previousOutline = previousSurface.GetComponent<Outline>();
            if (previousOutline != null) previousOutline.enabled = false;
        }
        if (closeButton == null) closeButton = existingClose;
        CreateFallbackControls(owner);
        if (shellSurface.transform.parent == panelShell) shellSurface.transform.SetAsLastSibling();
        if (header != null && header.parent == panelShell) header.SetAsLastSibling();
    }

    public void HideLegacyDetails(params Component[] references)
    {
        if (!hidePermanentDetails) return;
        if (selectedNodeArea != null) selectedNodeArea.gameObject.SetActive(false);
        if (infoSurface != null && infoSurface != shellSurface && infoSurface != headerSurface &&
            infoSurface.transform != panelShell && infoSurface.transform != treeViewport)
            infoSurface.gameObject.SetActive(false);
        if (legacyInformationPanels != null)
            foreach (var panel in legacyInformationPanels)
                if (panel != null && panel != gameObject && panel.transform != panelShell && panel.transform != treeViewport)
                    panel.SetActive(false);
        Transform commonParent = null;
        foreach (var reference in references)
            if (reference != null) { commonParent = reference.transform.parent; break; }
        while (commonParent != null && commonParent != panelShell && commonParent != treeViewport && commonParent != transform)
        {
            bool containsAll = true;
            int count = 0;
            foreach (var reference in references)
                if (reference != null) { count++; if (!reference.transform.IsChildOf(commonParent)) containsAll = false; }
            if (count > 1 && containsAll) { commonParent.gameObject.SetActive(false); break; }
            commonParent = commonParent.parent;
        }
        foreach (var reference in references)
            if (reference != null && reference.transform != panelShell && reference.transform != treeViewport)
                reference.gameObject.SetActive(false);
    }

    public void Configure(string title, TreeNavigation treeNavigation, UnityAction research, UnityAction focus, UnityAction close = null)
    {
        Unbind();
        navigation = treeNavigation;
        researchAction = research;
        focusAction = focus;
        closeAction = close;
        SetText(titleText, title);
        if (researchButton != null && researchAction != null) researchButton.onClick.AddListener(researchAction);
        if (generatedClose && closeButton != null && closeAction != null) closeButton.onClick.AddListener(closeAction);
        if (navigationGroup != null) navigationGroup.gameObject.SetActive(false);
        foreach (var control in new[] { zoomInButton, zoomOutButton, resetViewButton, focusResearchButton })
            if (control != null) control.gameObject.SetActive(false);
        if (shellSurface != null)
        {
            shellSurface.material = null;
            shellSurface.sprite = mainShellSprite;
            shellSurface.color = mainShellSprite != null ? Color.white : Color.clear;
            shellSurface.type = mainShellSprite != null && mainShellSprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            shellSurface.preserveAspect = shellSurface.type != Image.Type.Sliced;
            shellSurface.raycastTarget = false;
            var outline = shellSurface.GetComponent<Outline>();
            if (outline != null) outline.enabled = false;
        }
        if (headerSurface != null)
        {
            headerSurface.sprite = null;
            headerSurface.color = mainShellSprite != null ? Color.clear : regionColor;
            headerSurface.raycastTarget = false;
        }
        if (progressBackgroundImage != null)
        {
            progressBackgroundImage.sprite = researchProgressSprite;
            progressBackgroundImage.color = researchProgressSprite != null ? Color.white : regionColor;
            progressBackgroundImage.type = researchProgressSprite != null && researchProgressSprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            progressBackgroundImage.preserveAspect = researchProgressSprite != null && progressBackgroundImage.type == Image.Type.Simple;
            progressBackgroundImage.raycastTarget = false;
        }
        if (treeViewport != null)
        {
            var surface = treeViewport.GetComponent<Image>();
            if (surface != null) { surface.material = null; surface.sprite = null; surface.color = Color.clear; }
            var scroll = treeViewport.GetComponent<ScrollRect>();
            if (scroll != null && scroll.viewport != null)
            {
                var viewport = scroll.viewport;
                var mask = scroll.viewport.GetComponent<Mask>();
                if (mask != null) mask.enabled = false;
                var rectMask = viewport.GetComponent<RectMask2D>();
                if (rectMask == null) rectMask = viewport.gameObject.AddComponent<RectMask2D>();
                rectMask.enabled = true;
                var viewportSurface = viewport.GetComponent<Image>();
                if (viewportSurface == null) viewportSurface = viewport.gameObject.AddComponent<Image>();
                viewportSurface.material = null;
                viewportSurface.sprite = null;
                viewportSurface.color = new Color(regionColor.r, regionColor.g, regionColor.b, 1f);
                viewportSurface.raycastTarget = true;
                viewport.localScale = Vector3.one;
                viewport.anchorMin = Vector2.zero;
                viewport.anchorMax = Vector2.one;
                viewport.offsetMin = viewport.offsetMax = Vector2.zero;
                ConfigureScrollbar(scroll);
                scroll.horizontal = true;
                scroll.vertical = !fullScreen;
            }
        }
        if (progressFillImage != null) { progressFillImage.color = progressFillColor; progressFillImage.raycastTarget = false; }
        if (progressBar != null && progressFillImage != null) progressBar.gameObject.SetActive(false);
        if (hidePermanentDetails && researchButton != null) researchButton.gameObject.SetActive(false);
        if (hidePermanentDetails && selectedProgressBar != null) selectedProgressBar.gameObject.SetActive(false);
        if (header != null) foreach (var label in header.GetComponentsInChildren<TMP_Text>(true))
        {
            label.color = new Color(0.94f, 0.94f, 0.91f);
            label.enableAutoSizing = true;
            label.fontSizeMax = label == titleText ? 32 : label == focusText ? 26
                : label == progressText || label == turnsRemainingText ? 18
                : Mathf.Min(24, Mathf.Max(14, label.fontSize));
            // Close to the full size, so both trees and every title look alike.
            label.fontSizeMin = label.fontSizeMax * 0.85f;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.textWrappingMode = TextWrappingModes.NoWrap;
        }
        if (hidePermanentDetails) HideLegacyDetails();
        Arrange();
    }

    private void OnRectTransformDimensionsChange() { Arrange(); }
    private void Arrange()
    {
        if (!arrangeAssignedRegions || panelShell == null || arranging) return;
        arranging = true;
        try
        {
        if (fullScreen && panelShell.parent is RectTransform && panelShell.GetComponent<Canvas>() == null)
        {
            panelShell.anchorMin = Vector2.zero;
            panelShell.anchorMax = Vector2.one;
            panelShell.offsetMin = panelShell.offsetMax = Vector2.zero;
        }
        Vector2 size = panelShell.rect.size;
        Vector2 artworkSize = mainShellSprite != null ? FitArtworkSize(size, mainShellSprite.rect.width / mainShellSprite.rect.height,
            mainShellSprite.border != Vector4.zero) : size;
        // A sliced frame fills the panel; an unsliced one is centered at its own aspect ratio.
        Vector2 letterbox = (size - artworkSize) * 0.5f;
        Vector4 border = mainShellSprite != null && shellSurface != null ? mainShellSprite.border / Mathf.Max(0.001f, shellSurface.pixelsPerUnit) : Vector4.zero;
        // Image shrinks sliced borders on panels smaller than the borders themselves.
        float shrinkX = Mathf.Min(1f, size.x / Mathf.Max(1f, border.x + border.z)), shrinkY = Mathf.Min(1f, size.y / Mathf.Max(1f, border.y + border.w));
        border = new Vector4(border.x * shrinkX, border.y * shrinkY, border.z * shrinkX, border.w * shrinkY);
        float left = letterbox.x + Mathf.Max(frameInset, border.x);
        float right = letterbox.x + Mathf.Max(frameInset, border.z);
        float width = Mathf.Max(1, size.x - left - right);
        float desiredHeader = width < 480 ? 112 : width < 900 ? 80 : headerHeight;
        float top = header != null ? Mathf.Max(desiredHeader, border.w) : 0;
        float bottom = !hidePermanentDetails && selectedNodeArea != null ? Mathf.Min(informationHeight, panelShell.rect.height * 0.4f) : 0;
        float topInset = letterbox.y + frameInset;
        float bottomInset = letterbox.y + Mathf.Max(frameInset, border.y);
        Place(header, new Vector2(0, 1), Vector2.one, new Vector2(left, -top - topInset), new Vector2(-right, -topInset));
        if (!hidePermanentDetails) Place(selectedNodeArea, Vector2.zero, new Vector2(1, 0), Vector2.zero, new Vector2(0, bottom));
        // The tree fills exactly the opening of the gold frame; the scrollbar takes its bottom strip.
        float treeTop = letterbox.y + Mathf.Max(top, border.w);
        Place(treeViewport, Vector2.zero, Vector2.one, new Vector2(left, bottom + bottomInset), new Vector2(-right, -treeTop));
        ArrangeScrollbar();
        if (fullScreen && header && header.parent == panelShell) header.SetAsLastSibling();
        ArrangeHeader(width, top);
        if (progressChannel != null)
        {
            float insetLeft = Mathf.Clamp(progressChannelInsets.x, 0, 0.49f);
            float insetBottom = Mathf.Clamp(progressChannelInsets.y, 0, 0.49f);
            float insetRight = Mathf.Clamp(progressChannelInsets.z, 0, 0.49f);
            float insetTop = Mathf.Clamp(progressChannelInsets.w, 0, 0.49f);
            Vector2 channelSize = progressBackgroundImage.rectTransform.rect.size;
            Vector2 drawingScale = Vector2.one;
            if (researchProgressSprite != null)
            {
                if (researchProgressSprite.border == Vector4.zero)
                {
                    Vector2 fitted = FitArtworkSize(channelSize, researchProgressSprite.rect.width / researchProgressSprite.rect.height, false);
                    drawingScale = new Vector2(fitted.x / Mathf.Max(1, channelSize.x), fitted.y / Mathf.Max(1, channelSize.y));
                }
                else
                {
                    Vector4 channelBorder = researchProgressSprite.border / Mathf.Max(0.001f, progressBackgroundImage.pixelsPerUnit);
                    insetLeft = Mathf.Max(insetLeft, channelBorder.x / Mathf.Max(1, channelSize.x));
                    insetRight = Mathf.Max(insetRight, channelBorder.z / Mathf.Max(1, channelSize.x));
                    insetBottom = Mathf.Max(insetBottom, channelBorder.y / Mathf.Max(1, channelSize.y));
                    insetTop = Mathf.Max(insetTop, channelBorder.w / Mathf.Max(1, channelSize.y));
                }
            }
            Vector2 drawingInset = (Vector2.one - drawingScale) * 0.5f;
            progressChannel.anchorMin = drawingInset + Vector2.Scale(drawingScale, new Vector2(Mathf.Min(0.49f, insetLeft), Mathf.Min(0.49f, insetBottom)));
            progressChannel.anchorMax = Vector2.one - drawingInset - Vector2.Scale(drawingScale, new Vector2(Mathf.Min(0.49f, insetRight), Mathf.Min(0.49f, insetTop)));
            progressChannel.offsetMin = progressChannel.offsetMax = Vector2.zero;
        }
        }
        finally { arranging = false; }
    }

    private void ConfigureScrollbar(ScrollRect scroll)
    {
        treeScroll = scroll;
        var bar = scroll.horizontalScrollbar;
        if (bar == null)
        {
            var host = CreateRect("Scrollbar Horizontal", scroll.transform);
            host.gameObject.AddComponent<Image>();
            bar = host.gameObject.AddComponent<Scrollbar>();
        }
        if (bar.transform.parent != scroll.transform) bar.transform.SetParent(scroll.transform, false);
        bar.direction = Scrollbar.Direction.LeftToRight;
        if (bar.handleRect == null)
        {
            var area = CreateRect("Sliding Area", bar.transform);
            var handle = CreateRect("Handle", area);
            handle.gameObject.AddComponent<Image>();
            bar.handleRect = handle;
        }
        scrollbarRect = bar.transform as RectTransform;
        scrollbarRect.localScale = Vector3.one;

        croppedTrack = Crop(scrollbarTrackSprite, TrackArtwork, 0.062f, ref croppedTrackSource, croppedTrack);
        croppedHandle = Crop(scrollbarHandleSprite, HandleArtwork, 0f, ref croppedHandleSource, croppedHandle);
        var track = bar.GetComponent<Image>();
        if (track == null) track = bar.gameObject.AddComponent<Image>();
        track.material = null;
        track.sprite = croppedTrack;
        track.type = croppedTrack != null ? Image.Type.Sliced : Image.Type.Simple;
        track.color = croppedTrack != null ? Color.white : regionColor;
        track.raycastTarget = true;
        var grip = bar.handleRect.GetComponent<Image>();
        if (grip == null) grip = bar.handleRect.gameObject.AddComponent<Image>();
        grip.material = null;
        grip.sprite = croppedHandle;
        grip.type = Image.Type.Simple;
        grip.preserveAspect = true;
        grip.color = croppedHandle != null ? Color.white : new Color(0.76f, 0.63f, 0.35f);
        grip.raycastTarget = true;
        bar.targetGraphic = grip;
        var colors = bar.colors;
        colors.normalColor = colors.selectedColor = Color.white;
        colors.highlightedColor = new Color(1f, 0.97f, 0.88f);
        colors.pressedColor = new Color(0.85f, 0.8f, 0.68f);
        bar.colors = colors;

        scroll.horizontalScrollbar = bar;
        // Permanent keeps ScrollRect from resizing the viewport that Arrange fits to the frame.
        scroll.horizontalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
        scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
        bar.gameObject.SetActive(true);
        if (fullScreen && scroll.verticalScrollbar != null)
        {
            scroll.verticalScrollbar.gameObject.SetActive(false);
            scroll.verticalScrollbar = null;
        }
    }

    private void ArrangeScrollbar()
    {
        if (treeScroll == null || scrollbarRect == null || treeScroll.viewport == null) return;
        var viewport = treeScroll.viewport;
        if (viewport != treeScroll.transform)
        {
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = Vector2.one;
            viewport.offsetMin = new Vector2(0, scrollbarHeight + scrollbarGap);
            viewport.offsetMax = Vector2.zero;
        }
        scrollbarRect.anchorMin = Vector2.zero;
        scrollbarRect.anchorMax = new Vector2(1, 0);
        scrollbarRect.pivot = new Vector2(0.5f, 0);
        scrollbarRect.sizeDelta = new Vector2(-12, scrollbarHeight);
        scrollbarRect.anchoredPosition = Vector2.zero;
        var bar = treeScroll.horizontalScrollbar;
        var area = bar != null && bar.handleRect != null ? bar.handleRect.parent as RectTransform : null;
        if (area == null) return;
        area.anchorMin = Vector2.zero;
        area.anchorMax = Vector2.one;
        area.offsetMin = new Vector2(scrollbarHeight, 0);
        area.offsetMax = new Vector2(-scrollbarHeight, 0);
        // The medallion stands slightly proud of its track and keeps its shape at any handle width.
        bar.handleRect.sizeDelta = new Vector2(scrollbarHeight, scrollbarGap);
        var track = scrollbarRect.GetComponent<Image>();
        if (track != null && track.sprite != null)
            track.pixelsPerUnitMultiplier = Mathf.Max(0.01f, track.sprite.rect.height / track.pixelsPerUnit / Mathf.Max(1f, scrollbarHeight));
    }

    // The supplied textures are mostly transparent padding, so only the drawn part becomes the UI sprite.
    private static Sprite Crop(Sprite source, Rect artwork, float cap, ref Sprite cachedSource, Sprite cached)
    {
        if (source == null || source.texture == null) return null;
        if (cachedSource == source && cached != null) return cached;
        if (cached != null) Destroy(cached);
        Rect full = source.rect;
        var rect = new Rect(full.x + artwork.x * full.width, full.y + artwork.y * full.height, artwork.width * full.width, artwork.height * full.height);
        var sprite = Sprite.Create(source.texture, rect, new Vector2(0.5f, 0.5f), source.pixelsPerUnit, 0, SpriteMeshType.FullRect,
            new Vector4(cap * rect.width, 0, cap * rect.width, 0));
        sprite.name = source.name + " (Cropped)";
        cachedSource = source;
        return sprite;
    }

    public static Vector2 FitArtworkSize(Vector2 available, float aspect, bool sliced)
    {
        if (sliced || aspect <= 0 || float.IsNaN(aspect) || float.IsInfinity(aspect)) return available;
        float width = Mathf.Min(available.x, available.y * aspect);
        return new Vector2(width, width / aspect);
    }

    private void ArrangeHeader(float width, float height)
    {
        if (header == null) return;
        var layout = header.GetComponent<LayoutGroup>();
        if (layout != null) layout.enabled = false;
        // The standard close button art has transparent padding, so its rect is larger than the visible button.
        float closeSize = width < 900 ? 44 : 56;
        if (closeButton != null)
            HeaderRect(closeButton.transform as RectTransform, width - closeSize - 10, width < 900 ? 4 : (height - closeSize) * 0.5f, closeSize, closeSize);
        float progressWidth = 0;
        if (width < 480)
        {
            HeaderRect(titleText != null ? titleText.rectTransform : null, 10, 8, width - 62, 28);
            HeaderRect(focusText != null ? focusText.rectTransform : null, 10, 40, width - 20, 24);
            progressWidth = width - 20;
            HeaderRect(researchProgress, 10, 72, progressWidth, 26);
        }
        else if (width < 900)
        {
            HeaderRect(titleText != null ? titleText.rectTransform : null, 12, 6, width - 72, 32);
            HeaderRect(focusText != null ? focusText.rectTransform : null, 12, 42, width * 0.4f - 18, 30);
            progressWidth = width * 0.6f - 12;
            HeaderRect(researchProgress, width * 0.4f, 42, progressWidth, 30);
        }
        else
        {
            progressWidth = Mathf.Min(540, width * 0.32f);
            float progressLeft = width - closeSize - 34 - progressWidth;
            HeaderRect(titleText != null ? titleText.rectTransform : null, 24, (height - 46) * 0.5f, 350, 46);
            HeaderRect(focusText != null ? focusText.rectTransform : null, 398, (height - 40) * 0.5f, Mathf.Max(120, progressLeft - 422), 40);
            HeaderRect(researchProgress, progressLeft, (height - 40) * 0.5f, progressWidth, 40);
        }
        if (progressBackgroundImage != null)
        {
            var bar = progressBackgroundImage.rectTransform;
            float barWidth = progressWidth * 0.7f;
            Sprite art = progressBackgroundImage.sprite;
            if (art != null && art.border == Vector4.zero && art.rect.height > 0)
            {
                // Unsliced bar art keeps its aspect ratio; its canvas is taller than the visible bar, so it may overflow the header slot.
                bar.anchorMin = bar.anchorMax = new Vector2(0, 0.5f);
                bar.pivot = new Vector2(0, 0.5f);
                bar.anchoredPosition = Vector2.zero;
                bar.sizeDelta = new Vector2(barWidth, barWidth * art.rect.height / art.rect.width);
            }
            else PlaceChild(bar, Vector2.zero, new Vector2(0.7f, 1));
        }
        if (progressText != null && progressBackgroundImage != null) PlaceChild(progressText.rectTransform, Vector2.zero, Vector2.one);
        if (turnsRemainingText != null) PlaceChild(turnsRemainingText.rectTransform, new Vector2(0.72f, 0), Vector2.one);
    }

    private void HeaderRect(RectTransform rect, float left, float top, float width, float height)
    {
        if (rect == null || rect.parent != header) return;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = new Vector2(left, -top);
        rect.sizeDelta = new Vector2(Mathf.Max(1, width), height);
    }

    private static void PlaceChild(RectTransform rect, Vector2 min, Vector2 max)
    {
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private void CreateFallbackControls(MonoBehaviour owner)
    {
        if (panelShell == null) return;
        TMP_FontAsset font = TMP_Settings.defaultFontAsset;
        if (font == null)
            foreach (var label in owner.GetComponentsInChildren<TMP_Text>(true))
                if (label.font != null) { font = label.font; break; }
        if (header == null)
        {
            header = CreateRect("Tree Header", panelShell);
            headerSurface = header.gameObject.AddComponent<Image>();
        }
        if (titleText == null)
        {
            titleText = CreateLabel("Title", header, font, 18);
        }
        if (focusText == null) focusText = CreateLabel("Current Focus", header, font, 14);
        if (researchProgress == null) researchProgress = CreateRect("ResearchProgress", header);
        if (progressBackgroundImage == null) progressBackgroundImage = CreateRect("ProgressBackground", researchProgress).gameObject.AddComponent<Image>();
        if (progressFillImage == null)
        {
            progressChannel = CreateRect("FillChannel", progressBackgroundImage.transform);
            progressChannel.gameObject.AddComponent<RectMask2D>();
            progressFillImage = CreateRect("ProgressFill", progressChannel).gameObject.AddComponent<Image>();
        }
        else
        {
            progressChannel = progressFillImage.transform.parent as RectTransform;
            if (progressChannel == progressBackgroundImage.rectTransform || progressChannel == researchProgress)
            {
                progressChannel = CreateRect("FillChannel", progressBackgroundImage.transform);
                progressChannel.gameObject.AddComponent<RectMask2D>();
                progressFillImage.transform.SetParent(progressChannel, false);
                progressChannel.SetAsFirstSibling();
            }
        }
        if (progressText == null) progressText = CreateLabel("ProgressLabel", progressBackgroundImage.transform, font, 12);
        progressText.alignment = TextAlignmentOptions.Center;
        if (turnsRemainingText == null) turnsRemainingText = CreateLabel("TurnsRemainingLabel", researchProgress, font, 12);
        turnsRemainingText.alignment = TextAlignmentOptions.MidlineRight;
        if (closeButton == null)
        {
            closeButton = CreateButton("Close", header, font, "x");
            generatedClose = true;
        }
        else if (closeButton.transform.parent != header) closeButton.transform.SetParent(header, false);
        closeButton.transform.SetAsLastSibling();
        SetFill(normalizedProgress);
    }

    private static RectTransform CreateRect(string name, Transform parent)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        return rect;
    }

    private static TMP_Text CreateLabel(string name, Transform parent, TMP_FontAsset font, float size)
    {
        var label = CreateRect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
        label.font = font;
        label.fontSize = size;
        label.raycastTarget = false;
        label.enableAutoSizing = true;
        label.fontSizeMin = 10;
        label.fontSizeMax = size;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.characterSpacing = 0;
        label.color = new Color(0.94f, 0.95f, 0.97f);
        return label;
    }

    private static Button CreateButton(string name, Transform parent, TMP_FontAsset font, string text)
    {
        var rect = CreateRect(name, parent);
        var image = rect.gameObject.AddComponent<Image>();
        image.color = new Color(0.035f, 0.085f, 0.16f, 0.94f);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        var layout = rect.gameObject.AddComponent<LayoutElement>();
        layout.minHeight = layout.preferredHeight = 36;
        var label = CreateLabel("Label", rect, font, 16);
        label.text = text;
        label.alignment = TextAlignmentOptions.Center;
        label.rectTransform.anchorMin = Vector2.zero;
        label.rectTransform.anchorMax = Vector2.one;
        label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
        return button;
    }

    private void Place(RectTransform region, Vector2 min, Vector2 max, Vector2 insetMin, Vector2 insetMax)
    {
        if (region == null || region == panelShell || region.parent != panelShell) return;
        region.anchorMin = min;
        region.anchorMax = max;
        region.offsetMin = insetMin;
        region.offsetMax = insetMax;
    }

    public void UpdateFocus(string name, float progress, float cost, int perTurn, bool hasFocus)
    {
        SetText(focusText, name);
        float remaining = Mathf.Max(0, cost - progress);
        SetText(progressText, hasFocus ? $"{Mathf.Clamp(progress, 0, Mathf.Max(0, cost)):0}/{Mathf.Max(0, cost):0}" : string.Empty);
        SetText(turnsRemainingText, hasFocus ? (perTurn > 0 ? $"{Mathf.CeilToInt(remaining / perTurn)} turns" : "No income") : string.Empty);
        normalizedProgress = hasFocus ? NormalizeProgress(progress, cost) : 0;
        SetFill(normalizedProgress);
        SetProgress(progressBar, progress, cost);
        if (focusResearchButton != null) focusResearchButton.interactable = hasFocus;
    }

    public void UpdateSelection(float progress, float cost, bool canStart, string actionLabel)
    {
        SetProgress(selectedProgressBar, progress, cost);
        if (researchButton != null) researchButton.interactable = canStart;
        SetText(researchButtonText, actionLabel);
    }

    public static void SetText(TMP_Text target, string text) { if (target != null) target.text = text; }
    public static float NormalizeProgress(float progress, float cost)
    {
        return cost > 0 && !float.IsNaN(cost) && !float.IsInfinity(cost) && !float.IsNaN(progress)
            ? Mathf.Clamp01(progress / cost) : 0;
    }

    private void SetFill(float value)
    {
        if (progressFillImage == null) return;
        var rect = progressFillImage.rectTransform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = new Vector2(value, 1);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private static void SetProgress(Slider slider, float progress, float cost)
    {
        if (slider == null) return;
        slider.interactable = false;
        slider.minValue = 0;
        slider.maxValue = 1;
        slider.SetValueWithoutNotify(NormalizeProgress(progress, cost));
    }

    private void OnDestroy()
    {
        Unbind();
        if (croppedTrack != null) Destroy(croppedTrack);
        if (croppedHandle != null) Destroy(croppedHandle);
    }
    private void Unbind()
    {
        if (generatedClose && closeButton != null && closeAction != null) closeButton.onClick.RemoveListener(closeAction);
        if (researchButton != null && researchAction != null) researchButton.onClick.RemoveListener(researchAction);
        if (focusResearchButton != null && focusAction != null) focusResearchButton.onClick.RemoveListener(focusAction);
        if (navigation != null)
        {
            if (zoomInButton != null) zoomInButton.onClick.RemoveListener(navigation.ZoomIn);
            if (zoomOutButton != null) zoomOutButton.onClick.RemoveListener(navigation.ZoomOut);
            if (resetViewButton != null) resetViewButton.onClick.RemoveListener(navigation.ResetView);
        }
    }
}