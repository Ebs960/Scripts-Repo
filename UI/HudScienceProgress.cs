// Assets/Scripts/UI/HudScienceProgress.cs
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;

/// <summary>
/// Science progress widget for left HUD panel.
/// Shows current tech research progress with yield icon and per-turn delta.
/// Displays breakdown on hover.
/// </summary>
public class HudScienceProgress : MonoBehaviour
{
    [Header("Progress Display")]
    [SerializeField] private Image progressBar;
    [SerializeField] private Slider progressSlider;
    [SerializeField] private Image techIcon; // Icon of the currently researched tech
    [SerializeField] private TextMeshProUGUI techNameText;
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
    [SerializeField] private Button mainButton; // Click to open tech panel
    [SerializeField] private Sprite placeholderTechIcon;

    private Civilization currentCiv;

    private void Start()
    {
        if (mainButton != null)
        {
            mainButton.onClick.AddListener(() =>
            {
                if (UIManager.Instance != null && currentCiv != null)
                    UIManager.Instance.ShowTechPanel(currentCiv);
            });
        }

        RoyalTipTarget.On(gameObject, () => TopBarTips.Yield(currentCiv, "Science", yieldWidget != null ? yieldWidget.Icon : null));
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

        var researchTech = civ.currentTech;
        if (researchTech != null)
        {
            if (techNameText != null)
                techNameText.text = researchTech.techName;

            // Display the tech icon
            if (techIcon != null)
                techIcon.sprite = researchTech.techIcon != null ? researchTech.techIcon : placeholderTechIcon;

            if (researchTech.scienceCost <= 0)
            {
                SetProgressValue(0f);
                SetProgressLabels("0/0", "Turns: 0");
            }
            else
            {
                float progressPct = civ.currentTechProgress / (float)researchTech.scienceCost;
                SetProgressValue(progressPct);

                float remaining = Mathf.Max(0f, researchTech.scienceCost - civ.currentTechProgress);
                int sciencePerTurn = Mathf.Max(0, civ.cachedSciencePerTurn);
                SetProgressLabels($"{Mathf.FloorToInt(civ.currentTechProgress)}/{researchTech.scienceCost}",
                    sciencePerTurn > 0 ? $"Turns: {Mathf.CeilToInt(remaining / sciencePerTurn)}" : "Turns: —");
            }

        }
        else
        {
            if (techNameText != null)
                techNameText.text = "No Research";
            if (techIcon != null)
                techIcon.sprite = placeholderTechIcon;
            SetProgressValue(0f);
            SetProgressLabels("0/0", "Turns: —");
        }

        UpdateYieldDisplay(civ);
    }

    private void UpdateYieldDisplay(Civilization civ)
    {
        int sciencePerTurn = civ.cachedSciencePerTurn;

        if (yieldWidget != null)
            yieldWidget.Bind("Science", civ.science, sciencePerTurn, null, civ);

        if (yieldPerTurnText != null)
        {
            yieldPerTurnText.text = (sciencePerTurn >= 0 ? "+" : "") + sciencePerTurn.ToString("N0") + "/turn";
            yieldPerTurnText.color = sciencePerTurn >= 0 ? positiveYieldColor : negativeYieldColor;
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
