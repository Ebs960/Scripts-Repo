// Assets/Scripts/UI/HudYieldWidget.cs
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Reusable widget for displaying a single yield metric on the top bar.
/// Shows: icon, current amount, and per-turn delta.
/// 
/// A tooltip says where the yield comes from, see TopBarTips.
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

    private Civilization shownCiv;

    private void Start() => RoyalTipTarget.On(gameObject, () => TopBarTips.Yield(shownCiv, yieldName, Icon));

    /// <summary>
    /// Bind this widget to yield data.
    /// </summary>
    public void Bind(string name, int currentValue, int delta, Sprite icon, Civilization civ)
    {
        shownCiv = civ;
        yieldName = name;
        currentAmount = currentValue;
        deltaPerTurn = delta;

        // Update display

        // By default preserve prefab-assigned icon visuals at runtime.
        // Only override icon sprite when explicitly enabled.
        if (allowRuntimeIconOverride && iconImage != null && icon != null)
            iconImage.sprite = icon;

        ShowNumbers();
    }
}
