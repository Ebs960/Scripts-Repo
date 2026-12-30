using UnityEngine;
using UnityEngine.UI;
using TMPro;
using UnityEngine.EventSystems;

/// <summary>
/// Helper UI component used by CultureUI. Attach this to your cultureButtonPrefab.
/// It displays the culture name and updates its appearance based on state/selection.
/// </summary>
[RequireComponent(typeof(Button))]
public class CultureButtonUI : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler, ISelectHandler
{
    public enum CultureState { Available, Researched, Researching, Locked }

    [Header("UI References")]
    [SerializeField] private TextMeshProUGUI cultureNameText;
    [SerializeField] private Image backgroundImage;
    [SerializeField] private Image iconImage;
    [SerializeField] private GameObject queueOrderContainer;
    [SerializeField] private TextMeshProUGUI queueOrderText;

    [Header("Colors")]
    [SerializeField] private Color researchedColor = Color.green;
    [SerializeField] private Color researchingColor = Color.yellow;
    [SerializeField] private Color availableColor = Color.white;
    [SerializeField] private Color lockedColor = Color.gray;
    [SerializeField] private Color selectedColor = Color.cyan;
    [SerializeField] private bool useModernVisuals = true;
    private TreeNodeVisual nodeVisual;

    public CultureData RepresentedCulture { get; private set; }

    private CultureUI cultureUI;
    private Button button;
    private bool isSelected;
    private CultureState currentState;

    public void Initialize(CultureData culture, CultureUI ownerUI)
    {
        RepresentedCulture = culture;
        cultureUI = ownerUI;
        if (culture == null) return;
        if (useModernVisuals)
        {
            nodeVisual = GetComponent<TreeNodeVisual>();
            if (nodeVisual == null) nodeVisual = gameObject.AddComponent<TreeNodeVisual>();
            if (ownerUI != null && ownerUI.NodeButtonSprite != null) nodeVisual.backgroundSprite = ownerUI.NodeButtonSprite;
        }

        if (cultureNameText == null)
            cultureNameText = GetComponentInChildren<TextMeshProUGUI>();
        if (backgroundImage == null)
            backgroundImage = GetComponent<Image>();
        if (iconImage == null)
        {
            var images = GetComponentsInChildren<Image>(true);
            foreach (var img in images)
            {
                if (img.gameObject.name.ToLower().Contains("icon"))
                {
                    iconImage = img;
                    break;
                }
            }
        }

        if (cultureNameText != null)
            cultureNameText.text = culture.cultureName;
        if (iconImage != null)
            iconImage.sprite = culture.cultureIcon;

        button = GetComponent<Button>();
        if (button != null)
        {
            if (backgroundImage != null)
                button.targetGraphic = backgroundImage;
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() => cultureUI.SelectCulture(RepresentedCulture));
        }

        RefreshButtonColorBlock();
        RefreshColor();
    }

    public void SetState(CultureState state)
    {
        currentState = state;
        if (button == null) button = GetComponent<Button>();
        if (button != null)
        {
            // Only allow interaction when the culture is Available or currently Researching
            button.interactable = (state == CultureState.Available || state == CultureState.Researching);
        }
        RefreshButtonColorBlock();
        RefreshColor();
    }

    public void SetDetails(string cost, System.Collections.Generic.IReadOnlyList<ResearchUnlockIndex.Entry> unlocks)
    {
        if (nodeVisual == null) return;
        nodeVisual.SetDetails(backgroundImage, cultureNameText, cost, unlocks);
        RefreshColor();
    }

    public void SetSelected(bool selected)
    {
        isSelected = selected;
        RefreshButtonColorBlock();
        RefreshColor();
    }

    public void SetQueueOrder(int order)
    {
        bool show = !useModernVisuals && order > 0;
        if (queueOrderContainer != null) queueOrderContainer.SetActive(show);
        if (queueOrderText != null) queueOrderText.text = show ? order.ToString() : string.Empty;
    }

    private void RefreshColor()
    {
        if (nodeVisual != null)
        {
            if (cultureUI != null && cultureUI.NodeButtonSprite != null) nodeVisual.backgroundSprite = cultureUI.NodeButtonSprite;
            nodeVisual.Apply(backgroundImage, button, cultureNameText, (int)currentState, isSelected, iconImage);
            return;
        }
        if (backgroundImage == null) return;
        if (isSelected)
        {
            backgroundImage.color = selectedColor;
            return;
        }
        switch (currentState)
        {
            case CultureState.Researched:
                backgroundImage.color = researchedColor;
                break;
            case CultureState.Researching:
                backgroundImage.color = researchingColor;
                break;
            case CultureState.Available:
                backgroundImage.color = availableColor;
                break;
            case CultureState.Locked:
                backgroundImage.color = lockedColor;
                break;
        }
    }

    private void RefreshButtonColorBlock()
    {
        if (nodeVisual != null) return;
        if (button == null) return;

        Color baseColor = GetDisplayColorForCurrentState();
        Color hoverColor = currentState == CultureState.Locked || isSelected
            ? baseColor
            : Color.Lerp(baseColor, Color.white, 0.18f);
        Color pressedColor = currentState == CultureState.Locked || isSelected
            ? baseColor
            : Color.Lerp(baseColor, Color.black, 0.12f);

        ColorBlock colors = button.colors;
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.08f;
        colors.normalColor = baseColor;
        colors.highlightedColor = hoverColor;
        colors.selectedColor = baseColor;
        colors.pressedColor = pressedColor;
        colors.disabledColor = baseColor;
        button.colors = colors;
    }

    private Color GetDisplayColorForCurrentState()
    {
        if (isSelected)
            return selectedColor;

        switch (currentState)
        {
            case CultureState.Researched:
                return researchedColor;
            case CultureState.Researching:
                return researchingColor;
            case CultureState.Available:
                return availableColor;
            case CultureState.Locked:
            default:
                return lockedColor;
        }
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (RepresentedCulture == null) return;
        if (cultureUI != null && cultureUI.ShowHoverPopup(RepresentedCulture, transform as RectTransform))
        {
            TooltipSystem.Instance?.RequestHideTooltip();
            return;
        }
        TooltipSystem.Instance?.ShowCultureTooltip(RepresentedCulture, null);
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (cultureUI != null) cultureUI.LeaveHoverPopup(transform as RectTransform);
        TooltipSystem.Instance?.RequestHideTooltip();
    }

    public void OnSelect(BaseEventData eventData)
    {
        if (!(eventData is PointerEventData) && cultureUI != null)
            cultureUI.PinPopup(RepresentedCulture, transform as RectTransform, true);
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Right && cultureUI != null)
            cultureUI.PreviewCulture(RepresentedCulture);
    }
} 
