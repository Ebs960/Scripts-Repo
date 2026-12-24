using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>View for the authored pre-battle confrontation prefabs. BattlePreviewUI feeds it data and wires its buttons.</summary>
public sealed class BattlePreviewPanel : MonoBehaviour
{
    [SerializeField] private BattleConfrontationSideView attackerSide;
    [SerializeField] private BattleConfrontationSideView defenderSide;
    [SerializeField] private TextMeshProUGUI battlefieldText;
    [SerializeField] private RectTransform forecastSection;
    [Tooltip("Forecast position while the commander section is hidden.")]
    [SerializeField] private Vector2 forecastPositionWithoutCommander;
    [SerializeField] private TextMeshProUGUI attackerOddsText;
    [SerializeField] private TextMeshProUGUI defenderOddsText;
    [SerializeField] private RectTransform attackerOddsFill;
    [SerializeField] private RectTransform defenderOddsFill;
    [SerializeField] private TextMeshProUGUI advantageText;
    [SerializeField] private TextMeshProUGUI lossesText;
    [SerializeField] private TextMeshProUGUI factorsText;
    [SerializeField] private GameObject commanderSection;
    [SerializeField] private TextMeshProUGUI commanderSelectorText;
    [SerializeField] private Button fightButton;
    [SerializeField] private Button autoResolveButton;
    [SerializeField] private Button retreatButton;
    [SerializeField] private Button cancelButton;
    [SerializeField] private Button previousCommanderButton;
    [SerializeField] private Button nextCommanderButton;
    [SerializeField] private Button roleButton;
    [SerializeField] private Button assignButton;

    private Vector2? forecastPosition;

    public BattleConfrontationSideView AttackerSide => attackerSide;
    public BattleConfrontationSideView DefenderSide => defenderSide;
    public Button FightButton => fightButton;
    public Button AutoResolveButton => autoResolveButton;
    public Button RetreatButton => retreatButton;
    public Button CancelButton => cancelButton;
    public Button PreviousCommanderButton => previousCommanderButton;
    public Button NextCommanderButton => nextCommanderButton;
    public Button RoleButton => roleButton;
    public Button AssignButton => assignButton;

    public void SetBattlefield(string text) => battlefieldText.text = text;
    public void SetCommanderSelector(string text) => commanderSelectorText.text = text;

    public void SetCommanderSectionVisible(bool visible)
    {
        forecastPosition ??= forecastSection.anchoredPosition;
        commanderSection.SetActive(visible);
        forecastSection.anchoredPosition = visible ? forecastPosition.Value : forecastPositionWithoutCommander;
    }

    public void SetForecastPending()
    {
        attackerOddsText.text = "--";
        defenderOddsText.text = "--";
        SetOddsBar(0f, 0f);
        advantageText.text = "Calculating...";
        lossesText.text = string.Empty;
        factorsText.text = string.Empty;
    }

    public void SetForecast(int attackerPercent, string advantage, string losses, string factors)
    {
        attackerPercent = Mathf.Clamp(attackerPercent, 0, 100);
        attackerOddsText.text = $"{attackerPercent}%";
        defenderOddsText.text = $"{100 - attackerPercent}%";
        SetOddsBar(attackerPercent / 100f, 1f - attackerPercent / 100f);
        advantageText.text = advantage;
        lossesText.text = losses;
        factorsText.text = factors;
    }

    private void SetOddsBar(float attacker, float defender)
    {
        attackerOddsFill.anchorMax = new Vector2(attacker, 1f);
        defenderOddsFill.anchorMin = new Vector2(1f - defender, 0f);
    }

    public void SetButtons(bool manualBattle, bool retreat, bool cancelAllowed)
    {
        SetAvailable(fightButton, manualBattle);
        SetTooltip(fightButton, manualBattle ? "Fight: Begin the tactical battle." : "Fight unavailable: Manual battles are not permitted for this engagement.");
        SetAvailable(autoResolveButton, true);
        SetTooltip(autoResolveButton, "Auto-Resolve: Resolve this engagement automatically.");
        SetAvailable(retreatButton, retreat);
        SetTooltip(retreatButton, retreat ? "Retreat: Withdraw before the battle begins." : "Retreat unavailable: Pre-battle withdrawal is not permitted.");
        cancelButton.gameObject.SetActive(cancelAllowed);
        SetAvailable(cancelButton, cancelAllowed);
        SetTooltip(cancelButton, "Back: Return to the campaign.");
    }

    // The button tint only reaches its plate, so the group fades the icon and label with it.
    private static void SetAvailable(Button button, bool available)
    {
        button.interactable = available;
        if (button.TryGetComponent<CanvasGroup>(out var group)) group.alpha = available ? 1f : 0.4f;
    }

    private static void SetTooltip(Button button, string text)
    {
        var tip = button != null ? button.GetComponent<BattleHoverTip>() : null;
        if (tip != null) tip.SetText(text);
    }
}