using UnityEngine;
using TMPro;
using UnityEngine.UI;
using UnityEngine.EventSystems;

// World-space unit label: shows only an icon by default and displays a tooltip when hovered.
public class UnitLabel : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    [Header("Icon")]
    [Tooltip("Icon image shown above the unit")]
    [SerializeField] private Image iconImage;

    [Header("Tooltip (optional)")]
    [Tooltip("Root GameObject for the tooltip UI. If provided, it will be enabled on hover and populated with text.")]
    [SerializeField] private GameObject tooltipRoot;
    [SerializeField] private TextMeshProUGUI tooltipText;


    [SerializeField] private Vector3 offset = new Vector3(0, 8f, 0); // Offset above unit - increased for better visibility

    private Transform target;
    private Camera mainCam;
    private Canvas labelCanvas;
    private bool presentationSuppressed;
    private bool restoreCanvas;
    private CombatUnit combatUnit;
    private GameObject armyBadge;
    private Image armyBadgeBackground;
    private TextMeshProUGUI armyBadgeText;
    private int displayedArmyCount = -1;
    private int displayedArmyCapacity = -1;

    // The badge is refreshed when its civilization's formations change, not on a timer.
    private bool armyBadgeDirty = true;
    private float nextBadgeSafetyRefresh;
    private const float BadgeSafetyRefreshInterval = 2f;

    private void OnEnable()
    {
        CampaignArmyService.FormationsChanged += HandleFormationsChanged;
        armyBadgeDirty = true;
    }

    private void OnDisable()
    {
        CampaignArmyService.FormationsChanged -= HandleFormationsChanged;
    }

    private void HandleFormationsChanged(Civilization owner)
    {
        if (combatUnit == null) return;
        if (ReferenceEquals(owner, null) || ReferenceEquals(combatUnit.owner, owner)) armyBadgeDirty = true;
    }

    // Cached info for tooltip
    private string cachedUnitName;
    private string cachedOwnerName;
    private int cachedCurrentHP;
    private int cachedMaxHP;

    public void Initialize(Transform targetTransform, string unitName, string ownerName, int currentHP, int maxHP)
    {
        target = targetTransform;
        mainCam = Camera.main;

        // Try to auto-detect the unit icon from the parent CombatUnit/WorkerUnit data
        Sprite icon = null;
        if (target != null)
        {
            combatUnit = target.GetComponentInParent<CombatUnit>();
            if (combatUnit != null && combatUnit.data != null) icon = combatUnit.data.GetIcon(combatUnit.owner);
            else
            {
                var worker = target.GetComponentInParent<WorkerUnit>();
                if (worker != null && worker.data != null) icon = worker.data.GetIcon(worker.owner);
            }
        }

        if (iconImage != null)
        {
            if (icon != null) iconImage.sprite = icon;
            iconImage.enabled = icon != null;
        }

        // Initialize cached tooltip data and set tooltip inactive by default
        UpdateLabel(unitName, ownerName, currentHP, maxHP);
        EnsureArmyBadge();
        RefreshArmyBadge();
        if (tooltipRoot != null) tooltipRoot.SetActive(false);
    }

    public void UpdateLabel(string unitName, string ownerName, int currentHP, int maxHP)
    {
        cachedUnitName = unitName;
        cachedOwnerName = ownerName;
        cachedCurrentHP = currentHP;
        cachedMaxHP = maxHP;
        RefreshArmyBadge();


        // Also update tooltip text if present
        if (tooltipText != null && tooltipRoot != null && tooltipRoot.activeInHierarchy)
        {
            tooltipText.text = GetTooltipString();
        }
    }

    /// <summary>
    /// Explicitly set the icon sprite (useful for non-unit targets like improvements)
    /// </summary>
    public void SetIcon(Sprite icon)
    {
        if (iconImage == null) return;
        iconImage.sprite = icon;
        iconImage.enabled = icon != null;
    }

    private string GetTooltipString()
    {
        string unitName = string.IsNullOrEmpty(cachedUnitName) ? "Unknown Unit" : cachedUnitName;
        string owner = string.IsNullOrEmpty(cachedOwnerName) ? string.Empty : $" • {cachedOwnerName}";
        string unitInfo = $"{unitName}{owner} • HP {cachedCurrentHP}/{cachedMaxHP}";
        if (combatUnit == null)
            return unitInfo;

        var formation = CampaignArmyService.GetFormationSummary(combatUnit);
        int count = formation.MemberCount;
        int capacity = combatUnit.owner != null ? formation.Capacity : count;
        string armyName = string.IsNullOrWhiteSpace(combatUnit.MilitaryFormationName)
            ? combatUnit.MilitaryFormationType.ToString()
            : combatUnit.MilitaryFormationName;
        return $"{armyName} • {count}/{capacity} units\n{unitInfo}";
    }

    void LateUpdate()
    {
        if (labelCanvas == null) labelCanvas = GetComponent<Canvas>();
        UIManager.ApplyCampaignLabelVisibility(labelCanvas, ref presentationSuppressed, ref restoreCanvas);
        if (target == null || presentationSuppressed || (labelCanvas != null && !labelCanvas.enabled)) return;
        // Throttle to every 3rd frame, staggered per instance
        if ((Time.frameCount + (this.GetRuntimeId() & 0x7FFFFFFF)) % 3 != 0) return;

        if (mainCam == null) mainCam = Camera.main;
        if (mainCam == null) return;

        transform.position = target.position + offset;
        transform.rotation = mainCam.transform.rotation;

        // A slow fallback refresh covers ownership moves made without a formation event.
        if (!armyBadgeDirty && Time.unscaledTime < nextBadgeSafetyRefresh) return;
        RefreshArmyBadge();
    }

    private void EnsureArmyBadge()
    {
        if (combatUnit == null || armyBadge != null)
            return;

        // The label is a world-space canvas, so size the badge relative to the authored icon (designed against a 64px icon).
        float unit = iconImage != null && iconImage.rectTransform.rect.height > 0f
            ? iconImage.rectTransform.rect.height / 64f
            : 1f;

        armyBadge = new GameObject("Army Capacity Badge", typeof(RectTransform), typeof(Image));
        armyBadge.transform.SetParent(transform, false);
        var rect = armyBadge.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(54f, 24f) * unit;
        rect.anchoredPosition = new Vector2(38f, -26f) * unit;
        armyBadgeBackground = armyBadge.GetComponent<Image>();

        var textObject = new GameObject("Count", typeof(RectTransform), typeof(TextMeshProUGUI));
        textObject.transform.SetParent(armyBadge.transform, false);
        var textRect = textObject.GetComponent<RectTransform>();
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = textRect.offsetMax = Vector2.zero;
        armyBadgeText = textObject.GetComponent<TextMeshProUGUI>();
        armyBadgeText.font = TMP_Settings.defaultFontAsset;
        armyBadgeText.fontSize = 14f * unit;
        armyBadgeText.fontStyle = FontStyles.Bold;
        armyBadgeText.alignment = TextAlignmentOptions.Center;
        armyBadgeText.color = Color.white;
        armyBadgeText.raycastTarget = false;
    }

    private void RefreshArmyBadge()
    {
        if (combatUnit == null)
            return;
        armyBadgeDirty = false;
        nextBadgeSafetyRefresh = Time.unscaledTime + BadgeSafetyRefreshInterval + (this.GetRuntimeId() & 0x3F) * 0.03f;
        EnsureArmyBadge();
        if (armyBadge == null)
            return;

        // Only real armies get a badge: wild animals and lone units are not formations.
        int count = 0;
        int capacity = 0;
        if (combatUnit.owner != null)
        {
            var formation = CampaignArmyService.GetFormationSummary(combatUnit);
            if (formation.Representative == combatUnit) count = formation.MemberCount;
            capacity = formation.Capacity;
        }
        bool showBadge = count > 1;
        if (armyBadge.activeSelf != showBadge) armyBadge.SetActive(showBadge);
        if (!showBadge)
            return;
        if (count == displayedArmyCount && capacity == displayedArmyCapacity) return;
        displayedArmyCount = count;
        displayedArmyCapacity = capacity;
        armyBadgeText.text = $"{count}/{capacity}";
        armyBadgeBackground.color = count >= capacity
            ? new Color(0.78f, 0.27f, 0.15f, 0.96f)
            : new Color(0.08f, 0.42f, 0.36f, 0.96f);
    }

    // Pointer events for tooltip
    public void OnPointerEnter(PointerEventData eventData)
    {
        if (tooltipRoot != null)
        {
            tooltipRoot.SetActive(true);
            if (tooltipText != null) tooltipText.text = GetTooltipString();
        }
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (tooltipRoot != null)
            tooltipRoot.SetActive(false);
    }
}
