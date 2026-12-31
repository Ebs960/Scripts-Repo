using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

[DisallowMultipleComponent]
public class ResearchHoverPopup : MonoBehaviour
{
    [Header("Optional Prefab References (created at runtime when unassigned)")]
    [SerializeField] private RectTransform popupRect;
    [SerializeField] private Image backgroundImage;
    [SerializeField] private Image iconImage;
    [SerializeField] private TMP_Text nameText;
    [SerializeField] private TMP_Text summaryText;
    [SerializeField] private TMP_Text bodyText;
    [SerializeField] private ScrollRect detailsScroll;
    [SerializeField] private CanvasGroup popupGroup;
    [Tooltip("Text font. The game's body font when unassigned.")]
    public TMP_FontAsset font;
    [Tooltip("Font of the name. The game's heading font when unassigned.")]
    public TMP_FontAsset titleFont;
    [Tooltip("Size of the details. Headings and quotes scale with it.")]
    [Range(14f, 34f)] public float bodySize = 22f;
    [Tooltip("Technology/Culture Hover Popup Background. For nine-slicing, include the entire title band and divider in the top border.")]
    public Sprite backgroundSprite;
    public Color backgroundColor = new Color(0.035f, 0.085f, 0.16f, 0.98f);
    public Color borderColor = new Color(0.48f, 0.43f, 0.30f);
    public Color headingColor = new Color(0.94f, 0.94f, 0.91f);
    public Color secondaryColor = new Color(0.80f, 0.84f, 0.88f);
    [Tooltip("Unused at runtime: the Options > Interface tooltip delay preference is applied instead.")]
    [Min(0)] public float showDelay = 0.15f;
    [Min(0)] public float hideDelay = 0.15f;
    [Min(120)] public float preferredWidth = 780f;
    [Range(0.2f, 0.95f)] public float maximumHeightFraction = 0.92f;
    [Tooltip("Largest size of the icon beside the age and progress. It shrinks on small screens so the details stay readable.")]
    [Min(48)] public float heroIconSize = 132f;
    public Color progressTrackColor = new Color(0.01f, 0.03f, 0.07f, 1f);
    public Color progressFillColor = new Color(0.66f, 0.48f, 0.13f, 1f);
    [Min(0)] public float screenMargin = 8f;
    [Min(0)] public float nodeGap = 12f;
    [Min(72)] public float titleSectionHeight = 80f;
    [Tooltip("Unsliced artwork only: where the body starts below the title divider, as a fraction of the popup height.")]
    [Range(0.05f, 0.5f)] public float unslicedTitleFraction = 0.2f;
    [Tooltip("Unsliced artwork only: normalized left, bottom and right text insets inside the painted frame, and the top of the title band (w).")]
    public Vector4 unslicedContentInsets = new Vector4(0.125f, 0.1f, 0.125f, 0.09f);
    public bool pinOnNavigationSelection = true;
    private static ResearchHoverPopup activePopup;
    // Room for age, status and progress beside the icon, and the gap below them.
    private const float HeaderGap = 16f, SummaryLine = 31f;
    private float SummaryHeight => SummaryLine * (hasKind ? 2 : 1);
    private float HeaderTextHeight => SummaryHeight + 10f + 32f;
    private bool hasKind;
    private MonoBehaviour owner;
    private RectTransform node;
    private Func<ResearchPopupInfo> infoProvider;
    private Canvas canvas;
    private Image progressTrack;
    private Image progressFill;
    private Image heroDivider;
    private TMP_Text progressText;
    private Image scrollTrack;
    private Image scrollHandle;
    private const float ScrollBarWidth = 6f;
    private const float MinimumIconSize = 72f;
    private bool pinned;
    private bool visible;
    private float showAt;
    private float hideAt = -1;
    private Vector2 previousAvailableSize;
    private readonly Vector3[] corners = new Vector3[4];
    private readonly List<RaycastResult> hits = new List<RaycastResult>();
    private RectTransform CanvasRect => canvas != null ? canvas.transform as RectTransform : null;
    private Camera EventCamera => canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
    private Camera NodeEventCamera
    {
        get
        {
            var parent = node != null ? node.GetComponentInParent<Canvas>() : null;
            var root = parent != null ? parent.rootCanvas : null;
            return root != null && root.renderMode != RenderMode.ScreenSpaceOverlay ? root.worldCamera : null;
        }
    }

    public static ResearchHoverPopup GetOrCreate(MonoBehaviour owner, ResearchHoverPopup assigned)
    {
        if (assigned != null && assigned.gameObject.scene.IsValid()) return NormalizeHost(assigned);
        if (owner == null) return null;
        var parentCanvas = owner.GetComponentInParent<Canvas>();
        if (parentCanvas == null) return null;
        var root = parentCanvas.rootCanvas;
        var existing = root.GetComponentInChildren<ResearchHoverPopup>(true);
        if (existing != null) return NormalizeHost(existing);
        if (assigned != null) return NormalizeHost(Instantiate(assigned, root.transform));
        var host = new GameObject("ResearchHoverPopup", typeof(RectTransform), typeof(ResearchHoverPopup));
        var rect = host.GetComponent<RectTransform>();
        rect.SetParent(root.transform, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return host.GetComponent<ResearchHoverPopup>();
    }

    private static ResearchHoverPopup NormalizeHost(ResearchHoverPopup popup)
    {
        var parent = popup.GetComponentInParent<Canvas>();
        if (parent != null && popup.transform.parent != parent.rootCanvas.transform)
            popup.transform.SetParent(parent.rootCanvas.transform, false);
        popup.transform.localScale = Vector3.one;
        popup.gameObject.SetActive(true);
        popup.enabled = true;
        return popup;
    }

    private void Awake()
    {
        if (popupRect == transform && popupGroup == null)
        {
            popupGroup = GetComponent<CanvasGroup>();
            if (popupGroup == null) popupGroup = gameObject.AddComponent<CanvasGroup>();
        }
        HideView();
    }

    public void Request(MonoBehaviour requestOwner, RectTransform anchor, Func<ResearchPopupInfo> provider, bool pin = false)
    {
        if (requestOwner == null || anchor == null || provider == null) return;
        if (activePopup != null && activePopup != this) activePopup.HideImmediately();
        activePopup = this;
        if (owner == requestOwner && node == anchor && infoProvider != null)
        {
            hideAt = -1;
            if (pin) { pinned = true; if (!visible) Show(); }
            return;
        }
        HideView();
        owner = requestOwner;
        node = anchor;
        infoProvider = provider;
        pinned = pin;
        hideAt = -1;
        showAt = Time.unscaledTime + GameOptionsSettings.TooltipDelaySeconds;
        if (pin) Show();
    }

    public void Leave(MonoBehaviour requestOwner, RectTransform anchor)
    {
        if (owner == requestOwner && node == anchor && !pinned) hideAt = Time.unscaledTime + Mathf.Max(0, hideDelay);
    }

    public void HideForOwner(MonoBehaviour requestOwner)
    {
        if (owner == requestOwner) HideImmediately();
    }

    public void RefreshForOwner(MonoBehaviour requestOwner)
    {
        if (owner == requestOwner && visible) Show(false);
    }

    public void HideImmediately()
    {
        HideView();
        owner = null;
        node = null;
        infoProvider = null;
        pinned = false;
        hideAt = -1;
        if (activePopup == this) activePopup = null;
    }

    public static bool TryDismissActive()
    {
        if (activePopup == null || (!activePopup.visible && !activePopup.pinned)) return false;
        activePopup.HideImmediately();
        return true;
    }

    private void HideView()
    {
        visible = false;
        if (popupGroup != null) { popupGroup.alpha = 0; popupGroup.blocksRaycasts = false; }
        if (popupRect != null && popupRect != transform) popupRect.gameObject.SetActive(false);
    }

    private void OnDisable() { HideImmediately(); }

    private void LateUpdate()
    {
        if (infoProvider == null) return;
        if (owner == null || !owner.isActiveAndEnabled || node == null || !node.gameObject.activeInHierarchy)
        {
            HideImmediately();
            return;
        }
        if (pinned && !InputManager.EscapeAlreadyHandled && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            InputManager.MarkEscapeHandled();
            HideImmediately();
            return;
        }
        var pointer = Pointer.current;
        if (!pinned)
        {
            bool over = pointer != null && PointerOverNodeOrPopup(pointer.position.ReadValue());
            if (over) hideAt = -1;
            else if (hideAt < 0) hideAt = Time.unscaledTime + Mathf.Max(0, hideDelay);
            if (hideAt >= 0 && Time.unscaledTime >= hideAt) { HideImmediately(); return; }
            if (!visible && over && Time.unscaledTime >= showAt) Show();
        }
        if (!visible || CanvasRect == null) return;
        if (previousAvailableSize != AvailableRect().size) Resize();
        UpdateScrollBar();
        Position();
        if (popupGroup != null)
            popupGroup.blocksRaycasts = pointer == null ||
                !(RectTransformUtility.RectangleContainsScreenPoint(node, pointer.position.ReadValue(), NodeEventCamera) &&
                  RectTransformUtility.RectangleContainsScreenPoint(popupRect, pointer.position.ReadValue(), EventCamera));
    }

    private bool PointerOverNodeOrPopup(Vector2 screenPoint)
    {
        if (EventSystem.current == null) return false;
        hits.Clear();
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = screenPoint }, hits);
        if (hits.Count == 0) return false;
        var target = hits[0].gameObject.transform;
        return target.IsChildOf(node) || (visible && popupRect != null && target.IsChildOf(popupRect));
    }

    private void Show(bool resetScroll = true)
    {
        var info = infoProvider != null ? infoProvider() : null;
        if (info == null || !EnsureView()) { HideImmediately(); return; }
        float scrollPosition = resetScroll ? 1 : detailsScroll.verticalNormalizedPosition;
        popupRect.gameObject.SetActive(true);
        popupGroup.alpha = 1;
        popupGroup.blocksRaycasts = true;
        visible = true;
        transform.SetAsLastSibling();
        nameText.text = info.name;
        hasKind = !string.IsNullOrEmpty(info.kind);
        summaryText.text = hasKind ? info.kind + "\n" + DescribeStatus(info) : DescribeStatus(info);
        bodyText.text = info.BuildPopupBody();
        iconImage.gameObject.SetActive(info.icon != null);
        iconImage.sprite = info.icon;
        progressFill.rectTransform.anchorMax = new Vector2(info.ProgressFraction, 1);
        progressText.text = info.BuildProgressLabel();
        Resize();
        detailsScroll.StopMovement();
        detailsScroll.verticalNormalizedPosition = scrollPosition;
        Position();
    }

    private static string DescribeStatus(ResearchPopupInfo info)
    {
        string text = info.status == ResearchPopupStatus.Active && !string.IsNullOrEmpty(info.actionLabel) ? info.actionLabel : info.status.ToString();
        string color = info.status == ResearchPopupStatus.Available ? "#9FD67A" : info.status == ResearchPopupStatus.Active ? "#F5CF5A"
            : info.status == ResearchPopupStatus.Locked ? "#E08A78" : "#8FC3EA";
        return $"<color={color}><b>{text}</b></color>";
    }

    private bool EnsureView()
    {
        if (canvas == null)
        {
            var parent = GetComponentInParent<Canvas>();
            if (parent == null) return false;
            canvas = parent.rootCanvas;
        }
        if (font == null) font = MenuUiTypography.Body();
        if (titleFont == null) titleFont = MenuUiTypography.Heading();
        if (font == null) font = TMP_Settings.defaultFontAsset;
        if (font == null)
            foreach (var text in canvas.GetComponentsInChildren<TMP_Text>(true))
                if (text.font != null) { font = text.font; break; }
        if (font == null) return false;
        if (popupRect == null)
        {
            popupRect = CreateRect("Floating Details", transform);
            popupRect.pivot = new Vector2(0, 1);
            popupRect.anchorMin = popupRect.anchorMax = new Vector2(0.5f, 0.5f);
        }
        popupRect.anchorMin = popupRect.anchorMax = new Vector2(0.5f, 0.5f);
        popupRect.localScale = Vector3.one;
        if (popupGroup == null) popupGroup = popupRect.GetComponent<CanvasGroup>();
        if (popupGroup == null) popupGroup = popupRect.gameObject.AddComponent<CanvasGroup>();
        if (backgroundImage == null) backgroundImage = popupRect.GetComponent<Image>();
        if (backgroundImage == null) backgroundImage = popupRect.gameObject.AddComponent<Image>();
        backgroundImage.color = backgroundSprite != null ? Color.white : backgroundColor;
        backgroundImage.raycastTarget = true;
        backgroundImage.sprite = backgroundSprite;
        backgroundImage.type = backgroundSprite != null && backgroundSprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
        backgroundImage.preserveAspect = backgroundSprite != null && backgroundImage.type == Image.Type.Simple;
        var outline = backgroundImage.GetComponent<Outline>();
        if (outline == null && backgroundSprite == null) outline = backgroundImage.gameObject.AddComponent<Outline>();
        if (outline != null)
        {
            outline.enabled = backgroundSprite == null;
            outline.effectColor = borderColor;
            outline.effectDistance = new Vector2(1, -1);
            outline.useGraphicAlpha = false;
        }
        if (iconImage == null) iconImage = CreateRect("Icon", popupRect).gameObject.AddComponent<Image>();
        iconImage.raycastTarget = false;
        iconImage.preserveAspect = true;
        if (nameText == null)
        {
            nameText = CreateText("Name", popupRect, 38, headingColor);
            if (titleFont != null) nameText.font = titleFont;
            nameText.enableAutoSizing = true;
            nameText.fontSizeMin = 22;
            nameText.fontSizeMax = 38;
            nameText.textWrappingMode = TextWrappingModes.NoWrap;
            nameText.overflowMode = TextOverflowModes.Ellipsis;
            nameText.alignment = TextAlignmentOptions.Center;
        }
        if (summaryText == null)
        {
            summaryText = CreateText("Status", popupRect, 23, secondaryColor);
            summaryText.enableAutoSizing = true;
            summaryText.fontSizeMin = 16;
            summaryText.fontSizeMax = 23;
            summaryText.textWrappingMode = TextWrappingModes.NoWrap;
            summaryText.overflowMode = TextOverflowModes.Ellipsis;
        }
        if (progressTrack == null)
        {
            progressTrack = CreateImage("Progress", popupRect, progressTrackColor);
            progressFill = CreateImage("Fill", progressTrack.transform, progressFillColor);
            progressFill.rectTransform.anchorMin = Vector2.zero;
            progressFill.rectTransform.offsetMin = progressFill.rectTransform.offsetMax = Vector2.zero;
            progressText = CreateText("Label", progressTrack.transform, 19, headingColor);
            progressText.enableAutoSizing = true;
            progressText.fontSizeMin = 13;
            progressText.fontSizeMax = 19;
            progressText.textWrappingMode = TextWrappingModes.NoWrap;
            progressText.alignment = TextAlignmentOptions.Center;
            progressText.rectTransform.anchorMin = Vector2.zero;
            progressText.rectTransform.anchorMax = Vector2.one;
            progressText.rectTransform.offsetMin = progressText.rectTransform.offsetMax = Vector2.zero;
        }
        if (heroDivider == null) heroDivider = CreateImage("Details Divider", popupRect, borderColor);
        if (detailsScroll == null)
        {
            var viewport = CreateRect("Scrollable Details", popupRect);
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = Vector2.one;
            viewport.offsetMin = new Vector2(12, 12);
            viewport.offsetMax = new Vector2(-12, -80);
            var image = viewport.gameObject.AddComponent<Image>();
            image.color = Color.clear;
            viewport.gameObject.AddComponent<RectMask2D>();
            detailsScroll = viewport.gameObject.AddComponent<ScrollRect>();
            detailsScroll.viewport = viewport;
        }
        if (bodyText == null)
        {
            bodyText = CreateText("Details", detailsScroll.viewport, bodySize, headingColor);
            bodyText.lineSpacing = 8f;
            bodyText.rectTransform.anchorMin = new Vector2(0, 1);
            bodyText.rectTransform.anchorMax = Vector2.one;
            bodyText.rectTransform.pivot = new Vector2(0, 1);
            bodyText.rectTransform.anchoredPosition = Vector2.zero;
        }
        if (scrollTrack == null)
        {
            scrollTrack = CreateImage("Scroll Track", popupRect, progressTrackColor);
            scrollHandle = CreateImage("Scroll Handle", scrollTrack.transform, progressFillColor);
            scrollHandle.rectTransform.offsetMin = scrollHandle.rectTransform.offsetMax = Vector2.zero;
        }
        detailsScroll.content = bodyText.rectTransform;
        bodyText.enableAutoSizing = false;
        bodyText.textWrappingMode = TextWrappingModes.Normal;
        bodyText.overflowMode = TextOverflowModes.Overflow;
        detailsScroll.horizontal = false;
        detailsScroll.vertical = true;
        detailsScroll.movementType = ScrollRect.MovementType.Clamped;
        detailsScroll.scrollSensitivity = 36;
        return true;
    }

    private TMP_Text CreateText(string name, Transform parent, float size, Color color)
    {
        var text = CreateRect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
        text.font = font;
        text.fontSize = size;
        text.color = color;
        text.raycastTarget = false;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.overflowMode = TextOverflowModes.Overflow;
        text.characterSpacing = 0;
        return text;
    }

    private static Image CreateImage(string name, Transform parent, Color color)
    {
        var image = CreateRect(name, parent).gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static RectTransform CreateRect(string name, Transform parent)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        return rect;
    }

    private static void SetTopRect(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    private Rect AvailableRect()
    {
        Rect available = CanvasRect.rect;
        if (canvas.targetDisplay == 0 && canvas.renderMode != RenderMode.WorldSpace &&
            RectTransformUtility.ScreenPointToLocalPointInRectangle(CanvasRect, Screen.safeArea.min, EventCamera, out var min) &&
            RectTransformUtility.ScreenPointToLocalPointInRectangle(CanvasRect, Screen.safeArea.max, EventCamera, out var max))
            available = Rect.MinMaxRect(Mathf.Max(available.xMin, min.x), Mathf.Max(available.yMin, min.y),
                Mathf.Min(available.xMax, max.x), Mathf.Min(available.yMax, max.y));
        float margin = Mathf.Min(Mathf.Max(0, screenMargin), Mathf.Min(available.width, available.height) * 0.1f);
        return Rect.MinMaxRect(available.xMin + margin, available.yMin + margin, available.xMax - margin, available.yMax - margin);
    }

    private void Resize()
    {
        if (CanvasRect == null || bodyText == null) return;
        Rect available = AvailableRect();
        float width = Mathf.Min(Mathf.Max(120, preferredWidth), Mathf.Max(1, available.width));
        float maximumHeight = Mathf.Max(1, available.height * Mathf.Clamp(maximumHeightFraction, 0.2f, 0.95f));
        Vector4 border = backgroundSprite != null && backgroundImage != null ? backgroundSprite.border / Mathf.Max(0.001f, backgroundImage.pixelsPerUnit) : Vector4.zero;
        float titleHeight = Mathf.Max(titleSectionHeight, border.w);
        float bottom = Mathf.Max(12, border.y);
        float left = Mathf.Max(12, border.x);
        float right = Mathf.Max(12, border.z);
        float titleTop = 10;
        float titleBottom = titleHeight - 6;
        float height;
        float iconSize;
        if (backgroundSprite != null)
        {
            // The painted frame is scaled to the popup width and every text region is inset to it. Artwork with
            // slice borders then stretches between title and foot, so the panel grows with its text.
            float aspect = backgroundSprite.rect.width / backgroundSprite.rect.height;
            float natural = Mathf.Min(width / aspect, maximumHeight);
            width = Mathf.Min(width, natural * aspect);
            left = width * Mathf.Clamp(unslicedContentInsets.x, 0, 0.4f);
            bottom = natural * Mathf.Clamp(unslicedContentInsets.y, 0, 0.4f);
            right = width * Mathf.Clamp(unslicedContentInsets.z, 0, 0.4f);
            titleTop = natural * Mathf.Clamp(unslicedContentInsets.w, 0, 0.4f);
            titleHeight = Mathf.Max(titleTop + 40, natural * unslicedTitleFraction) + 6;
            titleBottom = titleHeight - 6 - Mathf.Max(6, natural * 0.015f);
            float inner = Mathf.Max(1, width - left - right);
            float text = bodyText.GetPreferredValues(bodyText.text, inner, Mathf.Infinity).y;
            bool grows = backgroundSprite.border != Vector4.zero;
            float limit = grows ? maximumHeight : natural;
            float room = limit - titleHeight - bottom;
            iconSize = !iconImage.gameObject.activeSelf ? 0 : Mathf.Min(heroIconSize, inner * 0.3f,
                Mathf.Max(MinimumIconSize, room - HeaderGap * 2 - text));
            height = grows ? Mathf.Min(limit, titleHeight + HeaderHeight(iconSize) + text + bottom) : natural;
            if (grows) backgroundImage.pixelsPerUnitMultiplier = backgroundSprite.rect.width / Mathf.Max(1, width) *
                backgroundImage.canvas.referencePixelsPerUnit / backgroundSprite.pixelsPerUnit;
        }
        else
        {
            iconSize = !iconImage.gameObject.activeSelf ? 0 : Mathf.Min(heroIconSize, Mathf.Max(1, width - left - right) * 0.3f);
            float fittedBody = bodyText.GetPreferredValues(bodyText.text, Mathf.Max(1, width - left - right), Mathf.Infinity).y;
            height = Mathf.Min(fittedBody + titleHeight + HeaderHeight(iconSize) + bottom, maximumHeight);
        }
        float innerWidth = Mathf.Max(1, width - left - right);
        float bodyHeight = bodyText.GetPreferredValues(bodyText.text, innerWidth, Mathf.Infinity).y;
        popupRect.sizeDelta = new Vector2(width, height);
        detailsScroll.viewport.offsetMin = new Vector2(left, bottom);
        detailsScroll.viewport.offsetMax = new Vector2(-right, -(titleHeight + HeaderHeight(iconSize)));
        bodyText.rectTransform.sizeDelta = new Vector2(0, bodyHeight);
        ArrangeHeader(left, right, titleTop, titleBottom, titleHeight, iconSize, innerWidth);
        previousAvailableSize = available.size;
        SetTopRect(scrollTrack.rectTransform, new Vector2(width - right + 4, -(titleHeight + HeaderHeight(iconSize))),
            new Vector2(ScrollBarWidth, Mathf.Max(1, height - titleHeight - HeaderHeight(iconSize) - bottom)));
        UpdateScrollBar();
    }

    private void UpdateScrollBar()
    {
        if (scrollTrack == null || detailsScroll == null) return;
        float view = scrollTrack.rectTransform.rect.height, content = bodyText.rectTransform.rect.height;
        bool overflows = content > view + 2;
        if (scrollTrack.gameObject.activeSelf != overflows) scrollTrack.gameObject.SetActive(overflows);
        if (!overflows) return;
        float share = Mathf.Clamp(view / content, 0.08f, 1f), start = (1 - share) * Mathf.Clamp01(detailsScroll.verticalNormalizedPosition);
        scrollHandle.rectTransform.anchorMin = new Vector2(0, start);
        scrollHandle.rectTransform.anchorMax = new Vector2(1, start + share);
    }

    private void ArrangeHeader(float left, float right, float titleTop, float titleBottom, float heroTop, float iconSize, float innerWidth)
    {
        SetBand(nameText.rectTransform, left, right, titleTop, Mathf.Max(32, titleBottom - titleTop));
        // The icon on the left, status and progress beside it.
        float row = HeaderHeight(iconSize) - HeaderGap * 2, top = heroTop + HeaderGap * 0.5f;
        SetTopRect(iconImage.rectTransform, new Vector2(left, -(top + (row - iconSize) * 0.5f)), new Vector2(iconSize, iconSize));
        float text = iconSize > 0 ? left + iconSize + 20 : left, start = top + (row - HeaderTextHeight) * 0.5f;
        SetBand(summaryText.rectTransform, text, right, start, SummaryHeight);
        SetBand(progressTrack.rectTransform, text, right, start + SummaryHeight + 10f, 32);
        SetBand(heroDivider.rectTransform, left, right, top + row + HeaderGap * 0.5f, 2);
    }

    private float HeaderHeight(float iconSize) => Mathf.Max(iconSize, HeaderTextHeight) + HeaderGap * 2;

    private static void SetBand(RectTransform rect, float left, float right, float top, float height)
    {
        rect.anchorMin = new Vector2(0, 1);
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(left, -(top + height));
        rect.offsetMax = new Vector2(-right, -top);
    }

    private void Position()
    {
        if (node == null || popupRect == null || CanvasRect == null) return;
        node.GetWorldCorners(corners);
        Vector2 min = Vector2.positiveInfinity;
        Vector2 max = Vector2.negativeInfinity;
        foreach (var corner in corners)
        {
            Vector2 screenPoint = RectTransformUtility.WorldToScreenPoint(NodeEventCamera, corner);
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(CanvasRect, screenPoint, EventCamera, out var point)) continue;
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }
        if (float.IsInfinity(min.x) || float.IsInfinity(max.x)) return;
        Vector2 topLeft = CalculatePosition(AvailableRect(), Rect.MinMaxRect(min.x, min.y, max.x, max.y), popupRect.rect.size, nodeGap);
        popupRect.position = CanvasRect.TransformPoint(topLeft + new Vector2(popupRect.pivot.x * popupRect.rect.width,
            (popupRect.pivot.y - 1) * popupRect.rect.height));
    }

    public static Vector2 CalculatePosition(Rect available, Rect anchor, Vector2 size, float gap)
    {
        float left = anchor.xMax + gap;
        float top = anchor.yMax;
        if (left + size.x > available.xMax) left = anchor.xMin - gap - size.x;
        if (left < available.xMin)
        {
            left = anchor.center.x - size.x * 0.5f;
            top = anchor.yMin - gap - size.y >= available.yMin ? anchor.yMin - gap : anchor.yMax + gap + size.y;
        }
        return new Vector2(Mathf.Clamp(left, available.xMin, Mathf.Max(available.xMin, available.xMax - size.x)),
            Mathf.Clamp(top, Mathf.Min(available.yMax, available.yMin + size.y), available.yMax));
    }
}