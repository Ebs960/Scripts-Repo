using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class PantheonDropdownHover : MonoBehaviour
{
    private TMP_Dropdown dropdown;
    private ResearchHoverPopup popup;
    private Func<int, ResearchPopupInfo> infoProvider;
    private readonly List<Toggle> toggles = new List<Toggle>();
    private readonly HashSet<Toggle> boundOptions = new HashSet<Toggle>();
    private bool warnedAboutOptions;

    public void Bind(TMP_Dropdown source, ResearchHoverPopup hoverPopup, Func<int, ResearchPopupInfo> provider)
    {
        dropdown = source;
        popup = hoverPopup;
        infoProvider = provider;
        var target = GetComponent<SimpleTooltipTarget>() ?? gameObject.AddComponent<SimpleTooltipTarget>();
        target.Bind(popup, () => infoProvider(dropdown.value));
    }

    private void LateUpdate()
    {
        if (dropdown == null || !dropdown.IsExpanded)
        {
            boundOptions.Clear();
            warnedAboutOptions = false;
            return;
        }
        dropdown.GetComponentsInChildren(false, toggles);
        if (toggles.Count != dropdown.options.Count)
        {
            if (!warnedAboutOptions)
                Debug.LogWarning("[ReligionUI] Pantheon dropdown items do not match its options; hover details cannot be bound.", this);
            warnedAboutOptions = true;
            return;
        }
        for (int i = 0; i < toggles.Count; i++)
        {
            if (!boundOptions.Add(toggles[i])) continue;
            int index = i;
            var target = toggles[i].GetComponent<SimpleTooltipTarget>() ?? toggles[i].gameObject.AddComponent<SimpleTooltipTarget>();
            target.Bind(popup, () => infoProvider(index));
        }
    }

    private void OnDisable()
    {
        boundOptions.Clear();
    }
}
