// Assets/Scripts/UI/HudResourceCategoryWidget.cs
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Single resource category widget for the HUD top bar.
/// Displays: icon, category name, current count, per-turn yield.
/// A tooltip lists every resource of the kind, see TopBarTips.
/// </summary>
public class HudResourceCategoryWidget : MonoBehaviour
{
    [Header("Display")]
    [SerializeField] private Image categoryIcon;
    [SerializeField] private TextMeshProUGUI categoryNameText;
    [SerializeField] private TextMeshProUGUI countText;
    [SerializeField] private TextMeshProUGUI yieldText;
    [SerializeField] private Color positiveYieldColor = Color.green;
    [SerializeField] private Color negativeYieldColor = Color.red;

    private ResourceCategory categoryDefinition;
    private Civilization currentCiv;
    private int currentCount;
    private int yieldPerTurn;

    private bool inRow;

    /// <summary>Puts the icon and the count side by side. A kind of which there is nothing fades back.</summary>
    public void ArrangeInRow(float iconSize, float textSize)
    {
        inRow = true;
        HudRow.Arrange(gameObject, categoryIcon, iconSize, textSize, countText);
        if (countText != null) countText.fontStyle = FontStyles.Bold;
        if (yieldText != null) yieldText.gameObject.SetActive(false);
        if (categoryNameText != null) categoryNameText.gameObject.SetActive(false);
        Fade();
    }

    private void Fade()
    {
        if (!inRow) return;
        float alpha = currentCount > 0 ? 1f : 0.45f;
        if (categoryIcon != null) categoryIcon.color = new Color(1f, 1f, 1f, alpha);
        if (countText != null) countText.alpha = alpha;
    }

    private void Start() => RoyalTipTarget.On(gameObject, () => TopBarTips.Stores(currentCiv, categoryDefinition, categoryIcon != null ? categoryIcon.sprite : null));

    /// <summary>
    /// Bind this widget to a resource category and civilization, then populate displays.
    /// </summary>
    public void Bind(Civilization civ, ResourceCategory category, int count, int yieldPerTurnValue)
    {
        currentCiv = civ;
        categoryDefinition = category;
        currentCount = count;
        yieldPerTurn = yieldPerTurnValue;

        // Update display
        if (categoryNameText != null)
            categoryNameText.text = GetCategoryDisplayName(category);

        if (countText != null)
            countText.text = count.ToString("N0");
        Fade();

        if (yieldText != null)
        {
            yieldText.text = (yieldPerTurn >= 0 ? "+" : "") + yieldPerTurn.ToString("N0") + "/turn";
            yieldText.color = yieldPerTurn >= 0 ? positiveYieldColor : negativeYieldColor;
        }
    }

    private static string GetCategoryDisplayName(ResourceCategory category)
    {
        return category.ToString();
    }
}
