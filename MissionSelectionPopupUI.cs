using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class MissionSelectionPopupUI : MonoBehaviour
{
    [Serializable]
    public class OptionData
    {
        public string title;
        public string body;
        public Sprite splash;
        public bool interactable = true;
        [Tooltip("What has to be known before choosing it: why it is hard, or why it cannot be chosen.")]
        public string remark;
        public string description, buttonLabel, rewardName, rewardWords;
        public Sprite rewardIcon;
        public List<string> goals, conditions;
    }

    [Serializable]
    private class OptionSlot
    {
        public GameObject root;
        public TextMeshProUGUI titleText;
        public Image splashImage;
        public TextMeshProUGUI bodyText;
        public Button chooseButton;
    }

    [Header("UI References")]
    [SerializeField] private GameObject popupRoot;
    [SerializeField] private TextMeshProUGUI titleText;
    [SerializeField] private TextMeshProUGUI subtitleText;
    [SerializeField] private OptionSlot[] optionSlots = new OptionSlot[4];

    private Action<int> selectCallback;

    public bool IsVisible => popupRoot != null && popupRoot.activeSelf;

    private void Awake()
    {
        Hide();
    }

    public void Show(
        string title,
        string subtitle,
        IReadOnlyList<OptionData> options,
        Action<int> onSelected)
    {
        selectCallback = onSelected;

        if (titleText != null)
            titleText.text = string.IsNullOrWhiteSpace(title) ? string.Empty : title;

        if (subtitleText != null)
            subtitleText.text = string.IsNullOrWhiteSpace(subtitle) ? string.Empty : subtitle;

        // Defer/close option removed; player must choose one of the options.

        for (int i = 0; i < optionSlots.Length; i++)
        {
            var slot = optionSlots[i];
            var data = options != null && i < options.Count ? options[i] : null;
            ConfigureSlot(slot, data, i);
        }

        if (popupRoot != null)
            popupRoot.SetActive(true);

        RoyalScreen screen = OpenRoyal();
        if (screen == null) return;
        var choices = new List<RoyalChoice>();
        for (int i = 0; options != null && i < options.Count; i++)
        {
            OptionData option = options[i];
            if (option == null) continue;
            int index = i;
            choices.Add(new RoyalChoice
            {
                name = Calm(option.title), words = option.description ?? option.body, picture = option.splash, remark = option.remark, open = option.interactable,
                goals = option.goals ?? new List<string>(), rules = option.conditions ?? new List<string>(), button = string.IsNullOrEmpty(option.buttonLabel) ? "Choose" : option.buttonLabel,
                rewardName = option.rewardName, rewardWords = option.rewardWords, rewardIcon = option.rewardIcon, choose = () => HandleSelected(index)
            });
        }
        RoyalCrisisPages.Choose(screen, title, subtitle, RoyalUi.Art("Crisis"), choices);
        UIManager.Instance?.WireUIInteractions(screen.Host.gameObject);
    }

    // The lettering has capitals of its own, so nobody needs to shout.
    private static string Calm(string words)
    {
        if (string.IsNullOrEmpty(words) || words != words.ToUpperInvariant()) return words;
        return System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(words.ToLowerInvariant());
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
        selectCallback = null;
        

        foreach (var slot in optionSlots)
        {
            if (slot?.chooseButton != null)
                slot.chooseButton.onClick.RemoveAllListeners();
        }

        if (popupRoot != null)
            popupRoot.SetActive(false);
        if (royalScreen != null && royalScreen.Host != null) royalScreen.Visible = false;
    }

    private void ConfigureSlot(OptionSlot slot, OptionData data, int index)
    {
        if (slot == null || slot.root == null) return;

        bool visible = data != null;
        slot.root.SetActive(visible);
        if (!visible) return;

        if (slot.titleText != null)
            slot.titleText.text = string.IsNullOrWhiteSpace(data.title) ? string.Empty : data.title;

        if (slot.bodyText != null)
            slot.bodyText.text = string.IsNullOrWhiteSpace(data.body) ? string.Empty : data.body;

        if (slot.splashImage != null)
        {
            slot.splashImage.sprite = data.splash;
            slot.splashImage.gameObject.SetActive(data.splash != null);
            var fitter = slot.splashImage.GetComponent<AspectRatioFitter>();
            if (fitter != null && data.splash != null && data.splash.rect.height > 0f)
                fitter.aspectRatio = data.splash.rect.width / data.splash.rect.height;
        }

        // Do not override per-option choose button text here; set it manually on the prefab.

        if (slot.chooseButton != null)
        {
            slot.chooseButton.interactable = data.interactable;
            slot.chooseButton.onClick.RemoveAllListeners();
            slot.chooseButton.onClick.AddListener(() => HandleSelected(index));
        }
    }

    private void HandleSelected(int index)
    {
        var callback = selectCallback;
        callback?.Invoke(index);
    }
}