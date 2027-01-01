using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class MissionNarrativePopupUI : MonoBehaviour
{
    [Header("UI References")]
    [SerializeField] private GameObject popupRoot;
    [SerializeField] private TextMeshProUGUI titleText;
    [SerializeField] private Image splashImage;
    [SerializeField] private TextMeshProUGUI bodyText;
    [SerializeField] private Button okButton;
    [Tooltip("Optional short category label, e.g. WARNING or MISSION.")]
    [SerializeField] private TextMeshProUGUI tagText;

    [Header("Optional Reward Section")]
    [SerializeField] private GameObject rewardSection;
    [SerializeField] private Image rewardImage;
    [SerializeField] private TextMeshProUGUI rewardTitleText;
    [SerializeField] private TextMeshProUGUI rewardBodyText;

    private Action closeCallback;

    public bool IsVisible => popupRoot != null && popupRoot.activeSelf;

    private void Awake()
    {
        if (okButton != null)
            okButton.onClick.AddListener(HandleOkClicked);
        Hide();
    }

    public void Show(
        string title,
        string body,
        Sprite splash,
        string rewardTitle,
        string rewardBody,
        Sprite rewardSprite,
        Action onClosed,
        string buttonLabel = "OK",
        string tag = null)
    {
        closeCallback = onClosed;

        if (tagText != null)
            tagText.text = string.IsNullOrWhiteSpace(tag) ? string.Empty : tag;

        if (titleText != null)
            titleText.text = string.IsNullOrWhiteSpace(title) ? string.Empty : title;

        if (bodyText != null)
            bodyText.text = string.IsNullOrWhiteSpace(body) ? string.Empty : body;

        if (splashImage != null)
        {
            splashImage.sprite = splash;
            splashImage.gameObject.SetActive(splash != null);
            var fitter = splashImage.GetComponent<AspectRatioFitter>();
            if (fitter != null && splash != null && splash.rect.height > 0f)
                fitter.aspectRatio = splash.rect.width / splash.rect.height;
        }

        // Intentionally do not override the OK button's text here so designers
        // can set it manually on the prefab in the editor.

        bool hasReward = !string.IsNullOrWhiteSpace(rewardTitle)
            || !string.IsNullOrWhiteSpace(rewardBody)
            || rewardSprite != null;

        if (rewardSection != null)
            rewardSection.SetActive(hasReward);

        if (rewardImage != null)
        {
            rewardImage.sprite = rewardSprite;
            rewardImage.gameObject.SetActive(rewardSprite != null);
        }

        if (rewardTitleText != null)
            rewardTitleText.text = string.IsNullOrWhiteSpace(rewardTitle) ? string.Empty : rewardTitle;

        if (rewardBodyText != null)
            rewardBodyText.text = string.IsNullOrWhiteSpace(rewardBody) ? string.Empty : rewardBody;

        if (popupRoot != null)
            popupRoot.SetActive(true);

        RoyalScreen screen = OpenRoyal();
        if (screen == null) return;
        string kind = string.IsNullOrWhiteSpace(tag) ? null : tag.Trim().ToUpperInvariant();
        string heading = title ?? string.Empty;
        foreach (string prefix in new[] { "Mission Complete: ", "Mission Failed: " }) if (heading.StartsWith(prefix)) heading = heading.Substring(prefix.Length);
        RoyalCrisisPages.News(screen, new RoyalNews
        {
            title = heading, words = (body ?? string.Empty).Trim(), picture = splash, button = kind == "WARNING" || kind == "CRISIS" ? "Understood" : "Continue", close = HandleOkClicked,
            kind = kind switch { "WARNING" => "A warning", "CRISIS" => "A crisis begins", "MISSION" => "Your mission", "COMPLETE" => "Mission complete", "FAILED" => "Mission failed",
                "ESCALATION" => "The crisis grows worse", "CLIMAX" => "The worst is here", "RESOLUTION" => "The crisis is over", null => null, _ => char.ToUpper(kind[0]) + kind.Substring(1).ToLowerInvariant() },
            tone = kind switch { "COMPLETE" or "RESOLUTION" => RoyalTone.Good, "CRISIS" or "FAILED" or "CLIMAX" or "ESCALATION" => RoyalTone.Bad, "WARNING" => RoyalTone.Gold, _ => RoyalTone.Muted },
            emblem = RoyalUi.Art(kind switch { "COMPLETE" or "RESOLUTION" => "Victory", "MISSION" => "Star", "WARNING" => "Alert", "CRISIS" or "FAILED" or "CLIMAX" or "ESCALATION" => "Crisis", _ => "Events" }),
            rewardName = rewardTitle, rewardWords = rewardBody, rewardIcon = rewardSprite
        });
        UIManager.Instance?.WireUIInteractions(screen.Host.gameObject);
    }

    // ---- navy and gold ----

    private RoyalScreen royalScreen;

    private void OnDestroy()
    {
        if (royalScreen != null && royalScreen.Host != null) Destroy(royalScreen.Host.parent.gameObject);
    }

    // The authored window stays open behind it, out of sight, and goes on telling whether there is one.
    private RoyalScreen OpenRoyal()
    {
        if (!Application.isPlaying || popupRoot == null) return null;
        if (!popupRoot.TryGetComponent(out CanvasGroup looks)) looks = popupRoot.AddComponent<CanvasGroup>();
        looks.alpha = 0f;
        looks.blocksRaycasts = false;
        if (royalScreen == null || royalScreen.Host == null) royalScreen = RoyalScreen.Above(name + " (royal)", 601, 0.66f);
        royalScreen.Visible = true;
        return royalScreen;
    }

    public void Hide()
    {
        closeCallback = null;
        if (rewardSection != null)
            rewardSection.SetActive(false);
        if (rewardImage != null)
            rewardImage.gameObject.SetActive(false);
        if (splashImage != null)
            splashImage.gameObject.SetActive(false);
        if (popupRoot != null)
            popupRoot.SetActive(false);
        if (royalScreen != null && royalScreen.Host != null) royalScreen.Visible = false;
    }

    private void HandleOkClicked()
    {
        var callback = closeCallback;
        closeCallback = null;

        if (popupRoot != null)
            popupRoot.SetActive(false);
        if (royalScreen != null && royalScreen.Host != null) royalScreen.Visible = false;

        callback?.Invoke();
    }
}