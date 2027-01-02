using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// The window that opens when a technology or culture is completed: see <see cref="RoyalDiscoveryPage"/> for its looks.
/// UIManager instantiates the authored completion panel, which only stands in when there is no canvas to draw on.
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

    private const float LeastSeconds = 14f; // there is more to read than on the authored panel

    private Coroutine hideRoutine;
    private RoyalScreen royalScreen;
    private RectTransform royalFrame;
    private CanvasGroup authoredLooks;
    private TechManager subscribedTech;
    private CultureManager subscribedCulture;
    private readonly Queue<UnlockNotice> pendingNotices = new Queue<UnlockNotice>();

    private struct UnlockNotice
    {
        public Sprite icon;
        public string title, name;
        public string description;
        public Civilization civ;
        public ScriptableObject research;
    }

    void Awake()
    {
        if (popupRoot != null) popupRoot.SetActive(false);
        if (closeButton != null) closeButton.onClick.AddListener(Hide);
    }

    void Update()
    {
        Subscribe();
        if (royalScreen != null && royalScreen.Visible && !CanShowNotice()) Hide(); // another screen was opened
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
        if (royalScreen != null && royalScreen.Host != null) Destroy(royalScreen.Host.gameObject);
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
            title = $"Technology unlocked: {tech.techName}", name = tech.techName,
            description = tech.description, civ = civ, research = tech
        });
    }

    public void ShowCulturePopup(Civilization civ, CultureData cult)
    {
        if (cult == null) return;
        QueueNotice(new UnlockNotice
        {
            icon = cult.cultureIcon,
            title = $"Culture unlocked: {cult.cultureName}", name = cult.cultureName,
            description = cult.description, civ = civ, research = cult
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
        if (detailsText != null) detailsText.text = string.Empty;
        popupRoot.SetActive(true);
        bool royal = DrawRoyal(notice);
        if (autoHideSeconds > 0f) hideRoutine = StartCoroutine(AutoHide(royal ? Mathf.Max(LeastSeconds, autoHideSeconds) : autoHideSeconds));
    }

    private bool DrawRoyal(UnlockNotice notice)
    {
        Canvas canvas = Application.isPlaying ? GetComponentInParent<Canvas>(true) : null;
        if (canvas == null && Application.isPlaying) canvas = popupRoot.GetComponentInParent<Canvas>(true);
        if (canvas == null) return false;
        if (royalScreen == null || royalScreen.Host == null) royalScreen = new RoyalScreen("Royal Discovery", canvas.rootCanvas.transform, 1920f, 1080f, 0f);
        if (authoredLooks == null && !popupRoot.TryGetComponent(out authoredLooks)) authoredLooks = popupRoot.AddComponent<CanvasGroup>();
        authoredLooks.alpha = 0f;
        authoredLooks.interactable = authoredLooks.blocksRaycasts = false;
        royalFrame = RoyalDiscoveryPage.Draw(royalScreen, Describe(notice));
        royalScreen.Visible = true;
        royalScreen.Host.SetAsLastSibling();
        UIManager.Instance?.WireUIInteractions(royalScreen.Host.gameObject);
        return true;
    }

    private bool MouseOver()
    {
        if (royalScreen == null || !royalScreen.Visible || royalFrame == null || Mouse.current == null) return false;
        Canvas canvas = royalFrame.GetComponentInParent<Canvas>();
        Camera eye = canvas != null && canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.rootCanvas.worldCamera : null;
        return RectTransformUtility.RectangleContainsScreenPoint(royalFrame, Mouse.current.position.ReadValue(), eye);
    }

    private IEnumerator AutoHide(float seconds)
    {
        // Nothing disappears while somebody is reading it.
        for (float left = seconds; left > 0f; left -= MouseOver() ? 0f : Mathf.Min(0.1f, Time.unscaledDeltaTime)) yield return null;
        Hide();
    }

    public void Hide()
    {
        if (hideRoutine != null) { StopCoroutine(hideRoutine); hideRoutine = null; }
        if (royalScreen != null && royalScreen.Host != null) royalScreen.Visible = false;
        if (popupRoot != null) popupRoot.SetActive(false);
    }

    // ---- what the window shows ----

    private static ResearchUnlockIndex unlockIndex;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Forget() => unlockIndex = null;

    private RoyalDiscovery Describe(UnlockNotice notice)
    {
        var found = new RoyalDiscovery
        {
            icon = notice.icon, kind = notice.research is CultureData ? "New culture" : "New technology", name = notice.name,
            treeLabel = notice.research is CultureData ? "Culture Tree" : "Technology Tree", close = Hide
        };
        ReadWords(notice.description, out found.words, out found.source);
        Civilization civ = notice.civ;
        if (civ != null && UIManager.Instance != null)
            found.openTree = () => { Hide(); if (notice.research is CultureData) UIManager.Instance.ShowCulturePanel(civ); else UIManager.Instance.ShowTechPanel(civ); };
        AddUnlocks(notice.research, found);
        AddEffects(notice.research, found);
        return found;
    }

    // The last line of a quotation says whose it is.
    private static void ReadWords(string text, out string words, out string source)
    {
        words = (text ?? string.Empty).Trim();
        source = null;
        int line = words.LastIndexOf('\n');
        if (line < 0) return;
        string last = words.Substring(line + 1).Trim();
        if (last.Length < 2 || last[0] != '-' && last[0] != '\u2013' && last[0] != '\u2014') return;
        source = last.Substring(1).Trim();
        words = words.Substring(0, line).Trim();
    }

    private static void AddUnlocks(ScriptableObject research, RoyalDiscovery found)
    {
        void Add(string name, Sprite icon, string tip = null)
        {
            if (!string.IsNullOrWhiteSpace(name) && !found.unlocks.Exists(u => u.title == name))
                found.unlocks.Add(new RoyalItem { title = name, icon = icon, tip = tip });
        }
        if (unlockIndex == null) unlockIndex = new ResearchUnlockIndex();
        List<string> stats = ResearchStatIcons.StatsOf(research);
        foreach (var entry in unlockIndex.For(research))
            if (!stats.Contains(entry.name) || entry.icon != ResearchStatIcons.Find(entry.name)) Add(entry.name, entry.icon); // the tree fills up with stats, here they stand below

        var tech = research as TechData;
        var culture = research as CultureData;
        foreach (var structure in Resources.FindObjectsOfTypeAll<BandStructureData>())
            if (structure != null && (tech != null && structure.requiredTech == tech || culture != null && structure.requiredCulture == culture))
                Add(string.IsNullOrEmpty(structure.structureName) ? structure.name : structure.structureName, structure.icon, structure.description);
        if (tech != null)
            foreach (var band in Resources.FindObjectsOfTypeAll<BandData>())
                if (band != null && band.fishingTechnology == tech) Add("Fishing", ResearchStatIcons.Find("Food"), "Bands can fish next to open water.");
        if (tech != null && tech.unlocksReligion || culture != null && culture.unlocksReligion) Add("Religion", RoyalUi.Art("Religion"), "Your people can found a religion.");
        if (culture == null) return;
        if (culture.unlocksPantheon) Add("Pantheons", ResearchStatIcons.Find("Faith"), "Your people can choose a pantheon.");
        if (culture.enablesGovernors) Add("Governors", ResearchStatIcons.Find("Governors"), "You can appoint governors.");
        if (culture.enablesTradeSystem) Add("Trade", RoyalUi.Art("Trade"), "You can trade with other peoples.");
    }

    private static void AddEffects(ScriptableObject research, RoyalDiscovery found)
    {
        void Add(string words, string stat)
        {
            if (string.IsNullOrWhiteSpace(words) || found.effects.Contains(words)) return;
            found.effects.Add(words);
            found.effectIcons.Add(ResearchStatIcons.Find(stat));
        }
        float Of(string field) => research.GetType().GetField(field)?.GetValue(research) is object value ? value is int whole ? whole : value is float number ? number : 0f : 0f;
        foreach (string stat in new[] { "Food", "Production", "Gold", "Science", "Culture", "Faith" })
        {
            float flat = Of($"flat{stat}Bonus"), share = Of($"{stat.ToLowerInvariant()}Modifier");
            if (flat != 0f) Add($"{flat:+0.#;-0.#} {stat} per turn", stat);
            if (share != 0f) Add($"{share * 100f:+0.#;-0.#}% {stat}", stat);
        }
        void Lines(string text, string separator)
        {
            foreach (string line in (text ?? string.Empty).Split(new[] { separator }, System.StringSplitOptions.RemoveEmptyEntries))
                if (!line.StartsWith("Governor trait:")) Add(line.Trim(), ResearchStatIcons.StatOf(line));
        }
        Lines(ResearchPopupInfo.FormatBonuses(Of("attackBonus"), Of("defenseBonus"), Of("movementBonus")), ", ");
        Lines(research is TechData known ? ResearchBonusText.Describe(known) : ResearchBonusText.Describe(research as CultureData), "\n");
        if (research is TechData tech)
        {
            if (tech.bandPopulationCapacityBonus > 0) Add($"+{tech.bandPopulationCapacityBonus} people in a Band", "Population");
            if (tech.bandPopulationGrowthBonus > 0) Add($"+{tech.bandPopulationGrowthBonus} Band growth per turn", "Population");
            if (tech.bandWinterResistanceBonus > 0) Add($"+{tech.bandWinterResistanceBonus} winter protection", "Resilience");
            if (tech.bandForagingBonus > 0) Add($"+{tech.bandForagingBonus * 2} Food when foraging", "Food");
            foreach (var bands in Resources.FindObjectsOfTypeAll<BandData>())
            {
                if (bands.woodCuttingTechnology == tech) Add($"Bands gather {bands.woodAfterCutting} Wood instead of {bands.woodBeforeCutting}, and {bands.woodFromForest} in real forest", "Labor");
                if (bands.fireTechnology == tech) Add("Bands can make camp around a fire", "Warmth");
                break;
            }
            if (tech.bandGatheringBonus > 0) Add($"+{tech.bandGatheringBonus} of each gathered resource", "Labor");
        }
        if (research is CultureData culture && culture.grantedBandCap > 0) Add($"Up to {Mathf.Clamp(culture.grantedBandCap, 1, 3)} Bands", "Bands");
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
