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

    // Cached info for tooltip
    private string cachedUnitName;
    private string cachedOwnerName;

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
        if (tooltipRoot != null) tooltipRoot.SetActive(false);
    }

    public void UpdateLabel(string unitName, string ownerName, int currentHP, int maxHP)
    {
        cachedUnitName = unitName;
        cachedOwnerName = ownerName;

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
        string unitInfo = $"{unitName}{owner}";
        if (combatUnit == null)
            return unitInfo;

        string armyName = string.IsNullOrWhiteSpace(combatUnit.MilitaryFormationName)
            ? combatUnit.MilitaryFormationType.ToString()
            : combatUnit.MilitaryFormationName;
        return $"{armyName}\n{unitInfo}";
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
