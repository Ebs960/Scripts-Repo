// Assets/Scripts/UI/HudCultureProgress.cs
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;

/// <summary>
/// Culture progress widget for left HUD panel.
/// Shows current culture progress with yield icon and per-turn delta.
/// Displays breakdown on hover.
/// </summary>
public class HudCultureProgress : MonoBehaviour
{
    [Header("Progress Display")]
    [SerializeField] private Image progressBar;
    [SerializeField] private Slider progressSlider;
    [SerializeField] private Image cultureIcon; // Icon of the currently adopted culture
    [SerializeField] private TextMeshProUGUI cultureNameText;
    [SerializeField] private TextMeshProUGUI progressText;
    [SerializeField] private TextMeshProUGUI turnsRemainingText;

    [Header("Yield Display")]
    [SerializeField] private Image yieldIcon;
    [SerializeField] private GameObject yieldHoverTarget;
    [SerializeField] private HudYieldWidget yieldWidget;
    [SerializeField] private TextMeshProUGUI yieldPerTurnText;
    [SerializeField] private Color positiveYieldColor = Color.green;
    [SerializeField] private Color negativeYieldColor = Color.red;

    [Header("Interaction")]
    [SerializeField] private Button mainButton; // Click to open culture panel
    [SerializeField] private Sprite placeholderCultureIcon;

    private Civilization currentCiv;

    private void Start()
    {
        if (mainButton != null)
        {
            mainButton.onClick.AddListener(() =>
            {
                if (UIManager.Instance != null && currentCiv != null)
                    UIManager.Instance.ShowCulturePanel(currentCiv);
            });
        }

        RoyalTipTarget.On(gameObject, () => TopBarTips.Yield(currentCiv, "Culture", yieldWidget != null ? yieldWidget.Icon : null));
    }

    private void OnDestroy()
    {
        if (mainButton != null)
            mainButton.onClick.RemoveAllListeners();
    }

    public void Bind(Civilization civ)
    {
        currentCiv = civ;
        if (civ == null) return;

        var adoptingCulture = civ.currentCulture;
        if (adoptingCulture != null)
        {
            if (cultureNameText != null)
                cultureNameText.text = adoptingCulture.cultureName;

            // Display the culture icon
            if (cultureIcon != null)
                cultureIcon.sprite = adoptingCulture.cultureIcon != null ? adoptingCulture.cultureIcon : placeholderCultureIcon;
        }
        else
        {
            if (cultureNameText != null)
                cultureNameText.text = "Culture";
            if (cultureIcon != null)
                cultureIcon.sprite = placeholderCultureIcon;
        }

        if (adoptingCulture != null && adoptingCulture.cultureCost > 0)
        {
            float progressPct = civ.currentCultureProgress / (float)adoptingCulture.cultureCost;
            SetProgressValue(progressPct);

            float remaining = Mathf.Max(0f, adoptingCulture.cultureCost - civ.currentCultureProgress);
            int culturePerTurn = Mathf.Max(0, civ.cachedCulturePerTurn);
            SetProgressLabels($"{Mathf.FloorToInt(civ.currentCultureProgress)}/{adoptingCulture.cultureCost}",
                culturePerTurn > 0 ? $"Turns: {Mathf.CeilToInt(remaining / culturePerTurn)}" : "Turns: —");

        }
        else
        {
            SetProgressValue(0f);
            SetProgressLabels("0/0", "Turns: —");
        }

        UpdateYieldDisplay(civ);
    }

    private void UpdateYieldDisplay(Civilization civ)
    {
        int culturePerTurn = civ.cachedCulturePerTurn;

        if (yieldWidget != null)
            yieldWidget.Bind("Culture", civ.culture, culturePerTurn, null, civ);

        if (yieldPerTurnText != null)
        {
            yieldPerTurnText.text = (culturePerTurn >= 0 ? "+" : "") + culturePerTurn.ToString("N0") + "/turn";
            yieldPerTurnText.color = culturePerTurn >= 0 ? positiveYieldColor : negativeYieldColor;
        }
    }

    private void SetProgressLabels(string progress, string turns)
    {
        if (progressText != null)
            progressText.text = turnsRemainingText == null || progressText == turnsRemainingText
                ? $"{progress} | {turns}" : progress;
        if (turnsRemainingText != null && turnsRemainingText != progressText)
            turnsRemainingText.text = turns;
    }

    private void SetProgressValue(float progress)
    {
        float clamped = Mathf.Clamp01(progress);
        if (progressSlider != null)
            progressSlider.value = clamped;
        else if (progressBar != null)
            progressBar.fillAmount = clamped;
    }
}
