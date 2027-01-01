using UnityEngine;
using UnityEngine.EventSystems;
using System;

public class SimpleTooltipTarget : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    private string title;
    private string description;
    private ResearchHoverPopup popup;
    private Func<ResearchPopupInfo> infoProvider;

    public string Title => title;
    public string Description => description;

    public void Bind(string tooltipTitle, string tooltipDescription)
    {
        title = tooltipTitle;
        description = tooltipDescription;
    }

    public void Bind(ResearchHoverPopup hoverPopup, Func<ResearchPopupInfo> provider)
    {
        popup = hoverPopup;
        infoProvider = provider;
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (popup != null && infoProvider != null)
            popup.Request(this, transform as RectTransform, infoProvider);
        else if (!string.IsNullOrWhiteSpace(description))
            TooltipSystem.Instance?.ShowSimpleTooltip(title, description);
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (popup != null) popup.Leave(this, transform as RectTransform);
        else TooltipSystem.Instance?.RequestHideTooltip();
    }

    private void OnDisable()
    {
        if (popup != null) popup.HideForOwner(this);
    }
}
