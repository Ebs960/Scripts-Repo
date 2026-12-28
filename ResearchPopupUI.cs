using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Small popup that displays when a technology or culture is researched.
/// UIManager instantiates the authored completion panel.
/// Subscribes to TechManager.OnTechResearchCompleted and CultureManager.OnCultureResearchCompleted.
/// </summary>
public class ResearchPopupUI : MonoBehaviour
{
    [Header("UI References")]
    [SerializeField] private GameObject popupRoot;
    [SerializeField] private Image iconImage;
    [SerializeField] private TextMeshProUGUI titleText;
    [SerializeField] private TextMeshProUGUI descriptionText;
    [SerializeField] private TextMeshProUGUI detailsText; // bonuses / unlocks list
    [SerializeField] private UnityEngine.UI.Button closeButton;

    [Header("Behavior")]
    [Tooltip("How long (seconds) the popup remains visible. 0 = wait for click to dismiss.")]
    [SerializeField] private float autoHideSeconds = 5f;

    private Coroutine hideRoutine;
    private TechManager subscribedTech;
    private CultureManager subscribedCulture;
    private readonly Queue<UnlockNotice> pendingNotices = new Queue<UnlockNotice>();

    private struct UnlockNotice
    {
        public Sprite icon;
        public string title;
        public string description;
        public string details;
    }

    void Awake()
    {
        if (popupRoot != null) popupRoot.SetActive(false);
        if (closeButton != null) closeButton.onClick.AddListener(Hide);
    }

    void Update()
    {
        Subscribe();
        if (popupRoot != null && !popupRoot.activeSelf && pendingNotices.Count > 0 && CanShowNotice())
            ShowNextNotice();
    }

    void OnEnable() => Subscribe();

    private void Subscribe()
    {
        if (subscribedTech != TechManager.Instance)
        {
            if (subscribedTech != null) subscribedTech.OnTechResearchCompleted -= OnTechCompleted;
            subscribedTech = TechManager.Instance;
            if (subscribedTech != null) subscribedTech.OnTechResearchCompleted += OnTechCompleted;
        }
        if (subscribedCulture != CultureManager.Instance)
        {
            if (subscribedCulture != null) subscribedCulture.OnCultureResearchCompleted -= OnCultureCompleted;
            subscribedCulture = CultureManager.Instance;
            if (subscribedCulture != null) subscribedCulture.OnCultureResearchCompleted += OnCultureCompleted;
        }
    }

    void OnDisable()
    {
        if (subscribedTech != null) subscribedTech.OnTechResearchCompleted -= OnTechCompleted;
        if (subscribedCulture != null) subscribedCulture.OnCultureResearchCompleted -= OnCultureCompleted;
        subscribedTech = null;
        subscribedCulture = null;
        Hide();
        pendingNotices.Clear();
    }

    void OnDestroy()
    {
        if (closeButton != null) closeButton.onClick.RemoveListener(Hide);
    }

    private void OnTechCompleted(Civilization civ, TechData tech)
    {
        if (tech == null) return;
        if (!IsPlayerCivilization(civ)) return;
        ShowTechPopup(civ, tech);
    }

    private void OnCultureCompleted(Civilization civ, CultureData cult)
    {
        if (cult == null) return;
        if (!IsPlayerCivilization(civ)) return;
        ShowCulturePopup(civ, cult);
    }

    public void ShowTechPopup(Civilization civ, TechData tech)
    {
        if (tech == null) return;
        QueueNotice(new UnlockNotice
        {
            icon = tech.techIcon,
            title = $"Technology unlocked: {tech.techName}",
            description = tech.description,
            details = BuildTechDetails(tech)
        });
    }

    public void ShowCulturePopup(Civilization civ, CultureData cult)
    {
        if (cult == null) return;
        QueueNotice(new UnlockNotice
        {
            icon = cult.cultureIcon,
            title = $"Culture unlocked: {cult.cultureName}",
            description = cult.description,
            details = BuildCultureDetails(cult)
        });
    }

    private void QueueNotice(UnlockNotice notice)
    {
        if (popupRoot == null || iconImage == null || titleText == null)
        {
            Debug.LogError("[ResearchPopupUI] Completion panel is missing its root, icon, or title.", this);
            return;
        }
        pendingNotices.Enqueue(notice);
    }

    private static bool CanShowNotice()
    {
        var game = GameManager.Instance;
        return game != null && game.gameInProgress && !game.IsRestoringSave && !game.IsMatchConcluded &&
            (UIManager.Instance == null || !UIManager.Instance.BlocksCampaignInput);
    }

    private void ShowNextNotice()
    {
        var notice = pendingNotices.Dequeue();
        iconImage.sprite = notice.icon;
        iconImage.enabled = notice.icon != null;
        titleText.text = notice.title;
        if (descriptionText != null) descriptionText.text = notice.description;
        if (detailsText != null) detailsText.text = notice.details;
        popupRoot.SetActive(true);
        if (autoHideSeconds > 0f) hideRoutine = StartCoroutine(AutoHide(autoHideSeconds));
    }

    private IEnumerator AutoHide(float seconds)
    {
        yield return new WaitForSecondsRealtime(seconds);
        Hide();
    }

    public void Hide()
    {
        if (hideRoutine != null) { StopCoroutine(hideRoutine); hideRoutine = null; }
        if (popupRoot != null) popupRoot.SetActive(false);
    }

    private string BuildTechDetails(TechData tech)
    {
        var sb = new StringBuilder();
        if (tech == null) return string.Empty;

        // Flat bonuses
        if (tech.flatFoodBonus != 0) sb.AppendLine($"+{tech.flatFoodBonus} Food / turn");
        if (tech.flatProductionBonus != 0) sb.AppendLine($"+{tech.flatProductionBonus} Production / turn");
        if (tech.flatGoldBonus != 0) sb.AppendLine($"+{tech.flatGoldBonus} Gold / turn");
        if (tech.flatScienceBonus != 0) sb.AppendLine($"+{tech.flatScienceBonus} Science / turn");
        if (tech.flatCultureBonus != 0) sb.AppendLine($"+{tech.flatCultureBonus} Culture / turn");
        if (tech.flatFaithBonus != 0) sb.AppendLine($"+{tech.flatFaithBonus} Faith / turn");

        // Percentage modifiers
        if (tech.foodModifier != 0f) sb.AppendLine($"Food: {tech.foodModifier:P0}");
        if (tech.productionModifier != 0f) sb.AppendLine($"Production: {tech.productionModifier:P0}");
        if (tech.goldModifier != 0f) sb.AppendLine($"Gold: {tech.goldModifier:P0}");
        if (tech.scienceModifier != 0f) sb.AppendLine($"Science: {tech.scienceModifier:P0}");
        if (tech.cultureModifier != 0f) sb.AppendLine($"Culture: {tech.cultureModifier:P0}");
        if (tech.faithModifier != 0f) sb.AppendLine($"Faith: {tech.faithModifier:P0}");

        // Unlocks
        int governmentUnlocks = System.Linq.Enumerable.Count(ResourceCache.GetAllGovernmentData() ?? new GovernmentData[0],
            g => g != null && g.requiredTechs != null && System.Array.IndexOf(g.requiredTechs, tech) >= 0);
        if (governmentUnlocks > 0)
            sb.AppendLine($"Unlocks Governments: {governmentUnlocks}");
        if (tech.unlockedReligions != null && tech.unlockedReligions.Length > 0)
            sb.AppendLine($"Unlocks Religions: {tech.unlockedReligions.Length}");
        if (tech.unlockedLeaders != null && tech.unlockedLeaders.Length > 0)
            sb.AppendLine($"Unlocks Leaders: {tech.unlockedLeaders.Length}");
        if (tech.unlocksReligion) sb.AppendLine("Unlocks Religion mechanics");

        // Misc
        if (tech.cityCapIncrease != 0) sb.AppendLine($"+{tech.cityCapIncrease} City Capacity");
        if (tech.pantheonCapIncrease != 0) sb.AppendLine($"+{tech.pantheonCapIncrease} Pantheon Capacity");

        var details = sb.ToString().Trim();
        if (string.IsNullOrEmpty(details)) details = "(No immediate bonuses)";
        return details;
    }

    private string BuildCultureDetails(CultureData cult)
    {
        var sb = new StringBuilder();
        if (cult == null) return string.Empty;

        if (cult.flatFoodBonus != 0) sb.AppendLine($"+{cult.flatFoodBonus} Food / turn");
        if (cult.flatProductionBonus != 0) sb.AppendLine($"+{cult.flatProductionBonus} Production / turn");
        if (cult.flatGoldBonus != 0) sb.AppendLine($"+{cult.flatGoldBonus} Gold / turn");
        if (cult.flatScienceBonus != 0) sb.AppendLine($"+{cult.flatScienceBonus} Science / turn");
        if (cult.flatCultureBonus != 0) sb.AppendLine($"+{cult.flatCultureBonus} Culture / turn");
        if (cult.flatFaithBonus != 0) sb.AppendLine($"+{cult.flatFaithBonus} Faith / turn");

        if (cult.foodModifier != 0f) sb.AppendLine($"Food: {cult.foodModifier:P0}");
        if (cult.productionModifier != 0f) sb.AppendLine($"Production: {cult.productionModifier:P0}");
        if (cult.goldModifier != 0f) sb.AppendLine($"Gold: {cult.goldModifier:P0}");
        if (cult.scienceModifier != 0f) sb.AppendLine($"Science: {cult.scienceModifier:P0}");
        if (cult.cultureModifier != 0f) sb.AppendLine($"Culture: {cult.cultureModifier:P0}");
        if (cult.faithModifier != 0f) sb.AppendLine($"Faith: {cult.faithModifier:P0}");

        if (cult.unlocksPantheon) sb.AppendLine("Unlocks Pantheon mechanics");
        if (cult.unlocksReligion) sb.AppendLine("Unlocks Religion mechanics");
        if (cult.enablesGovernors) sb.AppendLine("Enables Governors");

        if (cult.additionalGovernorSlots != 0) sb.AppendLine($"+{cult.additionalGovernorSlots} Governor Slots");
        if (cult.grantedBandCap > 0) sb.AppendLine($"Band cap: {Mathf.Clamp(cult.grantedBandCap, 1, 3)}");

        var details = sb.ToString().Trim();
        if (string.IsNullOrEmpty(details)) details = "(No immediate bonuses)";
        return details;
    }

    private bool IsPlayerCivilization(Civilization civ)
    {
        if (civ == null) return false;
        if (CivilizationManager.Instance != null && CivilizationManager.Instance.playerCiv != null)
            return civ == CivilizationManager.Instance.playerCiv;
        if (TurnManager.Instance != null && TurnManager.Instance.playerCiv != null)
            return civ == TurnManager.Instance.playerCiv;
        return false;
    }
}
