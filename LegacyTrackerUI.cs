using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The legacies the player has earned with missions, as a small list on the map, and a window that tells about one of them and
/// lets the player take it up or lay it down.
/// </summary>
public class LegacyTrackerUI : MonoBehaviour
{
    private RoyalScreen list, window;
    private LegacyManager subscribedLegacyManager;
    private Civilization playerCiv;
    private LegacyData shownLegacy;

    private void OnEnable()
    {
        TrySubscribe();
        RefreshAll();
    }

    private void OnDisable()
    {
        if (subscribedLegacyManager != null)
        {
            subscribedLegacyManager.OnLegacyEarned -= HandleLegacyChanged;
            subscribedLegacyManager.OnLegacyPromoted -= HandleLegacyChanged;
            subscribedLegacyManager.OnLegacyDemoted -= HandleLegacyChanged;
            subscribedLegacyManager = null;
        }
        HideDetail();
    }

    private void OnDestroy()
    {
        if (window != null && window.Host != null) Destroy(window.Host.parent.gameObject);
    }

    private void Update()
    {
        TrySubscribe();
        if (playerCiv != ResolvePlayerCivilization()) RefreshAll();
    }

    private void LateUpdate()
    {
        if (list != null && list.Host != null && list.Visible) StandBelowCards();
    }

    private readonly Vector3[] corners = new Vector3[4];
    private Component cultureCard, scienceCard;
    private Vector2 place;

    // Research and culture have the corner to themselves. The list begins where the lower card ends.
    private void StandBelowCards()
    {
        if (cultureCard == null) cultureCard = FindAnyObjectByType<HudCultureProgress>();
        if (scienceCard == null) scienceCard = FindAnyObjectByType<HudScienceProgress>();
        Rect screen = list.Host.rect;
        var wanted = new Vector2(16f, 96f);
        Below(scienceCard);
        Below(cultureCard);
        if ((wanted - place).sqrMagnitude < 0.25f) return;
        place = wanted;
        list.ToUpperLeft(wanted.x, wanted.y);

        void Below(Component card)
        {
            if (card == null || !card.gameObject.activeInHierarchy) return;
            ((RectTransform)card.transform).GetWorldCorners(corners);
            Vector3 foot = list.Host.InverseTransformPoint(corners[0]);
            wanted = new Vector2(Mathf.Max(8f, foot.x - screen.xMin), Mathf.Max(wanted.y, screen.yMax - foot.y + 12f));
        }
    }

    private void TrySubscribe()
    {
        if (subscribedLegacyManager != null || LegacyManager.Instance == null) return;
        subscribedLegacyManager = LegacyManager.Instance;
        subscribedLegacyManager.OnLegacyEarned += HandleLegacyChanged;
        subscribedLegacyManager.OnLegacyPromoted += HandleLegacyChanged;
        subscribedLegacyManager.OnLegacyDemoted += HandleLegacyChanged;
    }

    private void HandleLegacyChanged(Civilization civ, LegacyData legacy)
    {
        if (civ == null || civ != ResolvePlayerCivilization()) return;
        RefreshAll();
        if (shownLegacy != null) ShowDetail(shownLegacy);
    }

    private bool IsActive(LegacyData legacy) => playerCiv != null && playerCiv.activeLegacies != null && playerCiv.activeLegacies.Contains(legacy);

    private void RefreshAll()
    {
        playerCiv = ResolvePlayerCivilization();
        if (playerCiv == null || playerCiv.earnedLegacies == null || playerCiv.earnedLegacies.Count == 0)
        {
            if (list != null && list.Host != null) list.Visible = false;
            HideDetail();
            return;
        }
        if (list == null || list.Host == null)
        {
            // The place given to this object holds the list; it is scaled with the screen like every other window.
            list = new RoyalScreen("Legacies", transform.parent, 330f, 480f, 0f);
            place = Vector2.zero;
            StandBelowCards();
            list.Host.SetSiblingIndex(transform.GetSiblingIndex());
        }
        list.Visible = true;
        var items = new List<RoyalItem>();
        foreach (LegacyData legacy in playerCiv.earnedLegacies)
        {
            if (legacy == null) continue;
            LegacyData one = legacy;
            bool active = IsActive(legacy);
            items.Add(new RoyalItem
            {
                icon = legacy.icon != null ? legacy.icon : RoyalUi.Art("Victory"), title = NameOf(legacy), detail = active ? "In force" : "Not in force",
                detailTone = active ? RoyalTone.Good : RoyalTone.Muted, selected = active, click = () => ShowDetail(one)
            });
        }
        RoyalCrisisPages.Legacies(list, $"{playerCiv.activeLegacies?.Count ?? 0} of {playerCiv.maxActiveLegacies}", items);
        UIManager.Instance?.WireUIInteractions(list.Host.gameObject);
    }

    private static string NameOf(LegacyData legacy) => string.IsNullOrWhiteSpace(legacy.legacyName) ? "Legacy" : legacy.legacyName;

    private void ShowDetail(LegacyData legacy)
    {
        if (legacy == null) return;
        shownLegacy = legacy;
        playerCiv = ResolvePlayerCivilization();
        bool active = IsActive(legacy), possible = subscribedLegacyManager != null && playerCiv != null && subscribedLegacyManager.CanPromote(playerCiv, legacy);
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(legacy.description)) parts.Add(legacy.description.Trim());
        string bonuses = Bonuses(legacy);
        if (bonuses.Length > 0) parts.Add("<color=#F7CC73>" + bonuses + "</color>");
        if (!string.IsNullOrWhiteSpace(legacy.flavorText)) parts.Add("<i>" + legacy.flavorText.Trim() + "</i>");
        if (window == null || window.Host == null) window = RoyalScreen.Above("Royal Legacy", 590, 0.6f);
        RoyalCrisisPages.News(window, new RoyalNews
        {
            title = NameOf(legacy), kind = active ? "Legacy in force" : "Legacy, not in force", tone = active ? RoyalTone.Good : RoyalTone.Muted, emblem = legacy.icon != null ? legacy.icon : RoyalUi.Art("Victory"),
            picture = legacy.bannerImage, words = string.Join("\n\n", parts), button = "Close", close = HideDetail,
            extra = active ? new RoyalAction("Lay Down", () => subscribedLegacyManager?.DemoteLegacy(playerCiv, legacy), RoyalStyle.Red, true, "Makes room for another legacy.")
                : new RoyalAction("Take Up", () => subscribedLegacyManager?.PromoteLegacy(playerCiv, legacy), RoyalStyle.Green, possible, possible ? null : "All places are taken. Lay down another legacy first.")
        });
        window.Visible = true;
        UIManager.Instance?.WireUIInteractions(window.Host.gameObject);
    }

    private void HideDetail()
    {
        if (window != null && window.Host != null) window.Visible = false;
        shownLegacy = null;
    }

    /// <summary>What a legacy changes, one line for each effect.</summary>
    public static string Bonuses(LegacyData legacy)
    {
        var lines = new List<string>();
        void Share(string name, float value) { if (Mathf.Abs(value) > 0.0001f) lines.Add($"{value * 100f:+0.#;-0.#}% {name}"); }
        Share("Attack", legacy.attackBonus + legacy.attackModifier);
        Share("Melee attack", legacy.meleeAttackBonus + legacy.meleeAttackModifier);
        Share("Ranged attack", legacy.rangedAttackBonus + legacy.rangedAttackModifier);
        Share("City attack", legacy.cityAttackBonus + legacy.cityAttackModifier);
        Share("Defense", legacy.defenseBonus + legacy.defenseModifier);
        if (Mathf.Abs(legacy.movementBonus) > 0.0001f) lines.Add($"{legacy.movementBonus:+0.#;-0.#} Movement");
        Share("Food", legacy.foodModifier);
        Share("Production", legacy.productionModifier);
        Share("Gold", legacy.goldModifier);
        Share("Science", legacy.scienceModifier);
        Share("Culture", legacy.cultureModifier);
        Share("Faith", legacy.faithModifier);
        return string.Join("\n", lines);
    }

    private static Civilization ResolvePlayerCivilization()
    {
        if (CivilizationManager.Instance != null && CivilizationManager.Instance.playerCiv != null) return CivilizationManager.Instance.playerCiv;
        return TurnManager.Instance != null ? TurnManager.Instance.playerCiv : null;
    }
}
