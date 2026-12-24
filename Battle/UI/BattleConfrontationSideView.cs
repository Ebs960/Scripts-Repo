using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>One side column of the pre-battle confrontation screen.</summary>
public sealed class BattleConfrontationSideView : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI sideLabel;
    [SerializeField] private RectTransform nameBlock;
    [SerializeField] private TextMeshProUGUI civName;
    [SerializeField] private TextMeshProUGUI strength;
    [SerializeField] private Image emblem;
    [SerializeField] private TextMeshProUGUI commander;
    [SerializeField] private ScrollRect cardScroll;
    [SerializeField] private RectTransform cardContent;
    [SerializeField] private BattleConfrontationCard cardTemplate;
    [SerializeField] private GameObject reinforcementsSection;
    [SerializeField] private TextMeshProUGUI reinforcements;

    private readonly List<BattleConfrontationCard> cards = new();

    /// <remarks>An empty commander or reinforcement text hides that section.</remarks>
    public void Set(string side, string force, Sprite emblemSprite, string commanderText, string strengthText,
        IReadOnlyList<BattleUnitSnapshot> units, string reinforcementText)
    {
        sideLabel.text = side;
        civName.text = force;
        strength.text = strengthText;
        emblem.sprite = emblemSprite;
        emblem.enabled = emblemSprite != null;
        // Forces without an emblem (wild animals) use the freed space for their name.
        nameBlock.offsetMin = new Vector2(emblemSprite != null ? emblem.rectTransform.rect.width + 12f : 0f, nameBlock.offsetMin.y);
        commander.gameObject.SetActive(!string.IsNullOrEmpty(commanderText));
        commander.text = commanderText;
        reinforcementsSection.SetActive(!string.IsNullOrEmpty(reinforcementText));
        reinforcements.text = reinforcementText;

        for (int i = 0; i < units.Count; i++)
        {
            if (i == cards.Count) cards.Add(Instantiate(cardTemplate, cardContent, false));
            cards[i].gameObject.SetActive(true);
            cards[i].Bind(units[i]);
        }
        for (int i = units.Count; i < cards.Count; i++) cards[i].gameObject.SetActive(false);
        cardScroll.verticalNormalizedPosition = 1f;
    }
}