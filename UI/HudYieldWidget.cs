// Assets/Scripts/UI/HudYieldWidget.cs
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using UnityEngine.EventSystems;

/// <summary>
/// Reusable widget for displaying a single yield metric on the top bar.
/// Shows: icon, current amount, and per-turn delta.
/// 
/// Supports hover-to-expand breakdown popover (via HudBreakdownPopover).
/// </summary>
public class HudYieldWidget : MonoBehaviour
{
    [Header("Display")]
    [SerializeField] private Image iconImage;
    [SerializeField] private bool allowRuntimeIconOverride = false;
    [SerializeField] private TextMeshProUGUI amountText;
    [SerializeField] private TextMeshProUGUI deltaText;
    [SerializeField] private Color positiveDeltaColor = Color.green;
    [SerializeField] private Color negativeDeltaColor = Color.red;

    [Header("Hover Popover")]
    [SerializeField] private GameObject breakdownPopoverPrefab;
    [SerializeField] private GameObject breakdownItemPrefab;
    [SerializeField] private Vector2 popoverOffset = new Vector2(0f, -12f);
    private HudBreakdownPopover popoverInstance;
    private EventTrigger hoverEventTrigger;

    private string yieldName;
    private int currentAmount;
    private int deltaPerTurn;

    private bool inRow, showsAmount = true;

    public Sprite Icon => iconImage != null ? iconImage.sprite : null;

    /// <summary>Puts icon, amount and change side by side, as the strip at the top of the screen wants them.</summary>
    public void ArrangeInRow(float iconSize, float textSize, Sprite icon = null, bool showAmount = true)
    {
        inRow = true;
        showsAmount = showAmount;
        if (icon != null && iconImage != null) iconImage.sprite = icon;
        HudRow.Arrange(gameObject, iconImage, iconSize, textSize, amountText, deltaText);
        if (amountText != null) { amountText.fontStyle = FontStyles.Bold; amountText.gameObject.SetActive(showAmount); }
        if (deltaText != null) deltaText.fontSize = textSize - 2f;
        ShowNumbers();
    }

    private void ShowNumbers()
    {
        if (amountText != null && showsAmount) amountText.text = currentAmount.ToString("N0");
        if (deltaText == null) return;
        deltaText.text = (deltaPerTurn >= 0 ? "+" : "") + deltaPerTurn.ToString("N0") + (inRow ? "" : "/turn");
        deltaText.color = inRow && deltaPerTurn == 0 ? MapUi.Muted : deltaPerTurn >= 0 ? positiveDeltaColor : negativeDeltaColor;
    }

    private void Start()
    {
        WireHoverListeners();
    }

    private void OnDestroy()
    {
        UnwireHoverListeners();
        if (popoverInstance != null)
            Destroy(popoverInstance.gameObject);
    }

    private void WireHoverListeners()
    {
        hoverEventTrigger = GetComponent<EventTrigger>();
        if (hoverEventTrigger == null)
            hoverEventTrigger = gameObject.AddComponent<EventTrigger>();

        hoverEventTrigger.triggers.Clear();

        var pointerEnterEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
        pointerEnterEntry.callback.AddListener(data => ShowBreakdownPopover());
        hoverEventTrigger.triggers.Add(pointerEnterEntry);

        var pointerExitEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
        pointerExitEntry.callback.AddListener(data => HideBreakdownPopover());
        hoverEventTrigger.triggers.Add(pointerExitEntry);
    }

    private void UnwireHoverListeners()
    {
        if (hoverEventTrigger != null)
            hoverEventTrigger.triggers.Clear();
    }

    /// <summary>
    /// Bind this widget to yield data.
    /// </summary>
    public void Bind(string name, int currentValue, int delta, Sprite icon)
    {
        yieldName = name;
        currentAmount = currentValue;
        deltaPerTurn = delta;

        // Update display

        // By default preserve prefab-assigned icon visuals at runtime.
        // Only override icon sprite when explicitly enabled.
        if (allowRuntimeIconOverride && iconImage != null && icon != null)
            iconImage.sprite = icon;

        ShowNumbers();
        if (popoverInstance != null && yieldName == "Food")
            popoverInstance.RefreshContent(yieldName);
    }

    private void ShowBreakdownPopover()
    {
        if (breakdownPopoverPrefab == null) return;

        // Destroy existing popover
        if (popoverInstance != null)
            Destroy(popoverInstance.gameObject);

        // Get root canvas to parent popover for top rendering
        Canvas widgetCanvas = GetComponentInParent<Canvas>();
        if (widgetCanvas == null) return;

        var rootCanvas = widgetCanvas.rootCanvas != null ? widgetCanvas.rootCanvas : widgetCanvas;

        // Instantiate as child of root canvas to ensure it renders on top
        var popoverGO = Instantiate(breakdownPopoverPrefab, rootCanvas.transform, false);
        popoverGO.transform.SetAsLastSibling();

        popoverInstance = popoverGO.GetComponent<HudBreakdownPopover>();

        if (popoverInstance != null)
        {
            popoverInstance.ShowAtSource(yieldName, GetBreakdownData(), transform as RectTransform, new Vector2(0f, -12f));
        }
    }

    private void HideBreakdownPopover()
    {
        if (popoverInstance != null)
            Destroy(popoverInstance.gameObject);
        popoverInstance = null;
    }

    private void PositionPopoverNearWidget(RectTransform popoverRect)
    {
        if (popoverRect == null) return;
        var widgetRect = transform as RectTransform;
        if (widgetRect == null) return;

        Canvas widgetCanvas = GetComponentInParent<Canvas>();
        if (widgetCanvas == null) return;

        Canvas rootCanvas = widgetCanvas.rootCanvas != null ? widgetCanvas.rootCanvas : widgetCanvas;
        RectTransform canvasRect = rootCanvas.transform as RectTransform;
        if (canvasRect == null) return;

        Camera uiCamera = rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : rootCanvas.worldCamera;
        Vector2 widgetScreenPos = RectTransformUtility.WorldToScreenPoint(uiCamera, widgetRect.position);
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, widgetScreenPos, uiCamera, out Vector2 canvasLocalPos))
            return;

        popoverRect.anchorMin = Vector2.zero;
        popoverRect.anchorMax = Vector2.zero;
        popoverRect.pivot = new Vector2(0.5f, 1f);
        popoverRect.anchoredPosition = canvasLocalPos + new Vector2(0f, -90f);
        popoverRect.localScale = Vector3.one;

        // Clamp to canvas bounds so it doesn't run off screen
        var size = popoverRect.sizeDelta;
        float halfWidth = size.x * 0.5f;
        float minX = -canvasRect.sizeDelta.x * 0.5f + halfWidth;
        float maxX = canvasRect.sizeDelta.x * 0.5f - halfWidth;
        float minY = -canvasRect.sizeDelta.y;
        float maxY = canvasRect.sizeDelta.y * 0.5f;

        popoverRect.anchoredPosition = new Vector2(
            Mathf.Clamp(popoverRect.anchoredPosition.x, minX, maxX),
            Mathf.Clamp(popoverRect.anchoredPosition.y, -canvasRect.sizeDelta.y, maxY)
        );
    }

    /// <summary>
    /// Get breakdown data for this yield (called by popover).
    /// Override or extend as needed per yield type.
    /// </summary>
    private object GetBreakdownData()
    {
        // Placeholder: return simplified structure
        // In full implementation, this would call HudBreakdownService.GetFoodBreakdown(), etc.
        return new
        {
            yieldName,
            currentAmount,
            deltaPerTurn
        };
    }
}
