using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>One unit on the pre-battle confrontation screen: icon, name, health and soldier count.</summary>
public sealed class BattleConfrontationCard : MonoBehaviour
{
    [SerializeField] private Image icon;
    [SerializeField] private TextMeshProUGUI fallbackLabel;
    [SerializeField] private TextMeshProUGUI unitName;
    [SerializeField] private RectTransform healthFill;
    [SerializeField] private Image healthFillImage;
    [SerializeField] private TextMeshProUGUI healthText;
    [SerializeField] private TextMeshProUGUI soldierText;

    private static readonly Color Healthy = new(0.4f, 0.85f, 0.45f);
    private static readonly Color Wounded = new(0.95f, 0.75f, 0.3f);
    private static readonly Color Critical = new(0.95f, 0.4f, 0.35f);

    public void Bind(BattleUnitSnapshot unit)
    {
        string displayName = BattleUIUtil.UnitName(unit);
        var sprite = BattleUIUtil.UnitIcon(unit);
        icon.sprite = sprite;
        icon.enabled = sprite != null;
        fallbackLabel.gameObject.SetActive(sprite == null);
        fallbackLabel.text = displayName.Substring(0, Mathf.Min(2, displayName.Length)).ToUpperInvariant();
        unitName.text = displayName;

        int maximum = Mathf.Max(1, unit.MaximumHealth);
        float ratio = Mathf.Clamp01(unit.StartingHealth / (float)maximum);
        healthFill.anchorMax = new Vector2(ratio, 1f);
        healthFillImage.color = ratio > 0.6f ? Healthy : ratio > 0.3f ? Wounded : Critical;
        healthText.text = $"{unit.StartingHealth}/{maximum}";
        soldierText.text = $"x{unit.SoldierCount}";
    }
}
