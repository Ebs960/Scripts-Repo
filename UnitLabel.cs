using UnityEngine;
using TMPro;
using UnityEngine.UI;
using UnityEngine.EventSystems;

// World-space unit badge and nameplate.
public class UnitLabel : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    [Header("Icon")]
    [Tooltip("Icon image shown above the unit")]
    [SerializeField] private Image iconImage;

    [Header("Tooltip (optional)")]
    [Tooltip("Root GameObject for the tooltip UI. If provided, it will be enabled on hover and populated with text.")]
    [SerializeField] private GameObject tooltipRoot;
    [SerializeField] private TextMeshProUGUI tooltipText;
    [SerializeField] private bool alwaysShowText;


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
    private string displayedFormationName;
    private MilitaryFormationType displayedFormationType;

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
        if (tooltipRoot != null) tooltipRoot.SetActive(alwaysShowText);
    }

    public void UpdateLabel(string unitName, string ownerName, int currentHP, int maxHP)
    {
        cachedUnitName = unitName;
        cachedOwnerName = ownerName;
        RefreshText();
    }

    private void RefreshText()
    {
        if (tooltipText == null) return;
        tooltipText.text = GetTooltipString();
        if (combatUnit != null)
        {
            displayedFormationName = combatUnit.MilitaryFormationName;
            displayedFormationType = combatUnit.MilitaryFormationType;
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
        // Wild animals belong to nobody and march in no army.
        if (combatUnit != null && combatUnit.owner == null) return unitName;
        string owner = string.IsNullOrEmpty(cachedOwnerName) ? string.Empty : $" • {cachedOwnerName}";
        string unitInfo = $"{unitName}{owner}";
        if (combatUnit == null)
            return unitInfo;

        string armyName = string.IsNullOrWhiteSpace(combatUnit.MilitaryFormationName)
            ? combatUnit.MilitaryFormationType.ToString()
            : combatUnit.MilitaryFormationName;
        return $"{armyName}\n{unitInfo}";
    }

    Vector3 authoredScale;
    // smallest and largest: pixels one unit of the label may cover on screen. The defaults suit canvases laid out in
    // hundreds of units, such as the Band marker.
    internal static void FaceCamera(Transform label, Camera cam, ref Vector3 basis, float smallest = 0.42f, float largest = 1.25f)
    {
        if (basis == Vector3.zero) basis = label.localScale;
        label.rotation = cam.transform.rotation;
        float depth = Mathf.Max(0.1f, Vector3.Dot(label.position - cam.transform.position, cam.transform.forward));
        float height = 2f * (cam.orthographic ? cam.orthographicSize : depth * Mathf.Tan(cam.fieldOfView * Mathf.Deg2Rad * 0.5f));
        float pixels = cam.pixelHeight / Mathf.Max(height, 0.001f);
        float scale = Mathf.Abs(basis.y * (label.parent ? label.parent.lossyScale.y : 1f));
        float px = Mathf.Max(0.0001f, pixels * scale);
        label.localScale = basis * (Mathf.Clamp(px, smallest, largest) / px);
    }

    void LateUpdate()
    {
        if (labelCanvas == null) labelCanvas = GetComponent<Canvas>();
        UIManager.ApplyCampaignLabelVisibility(labelCanvas, ref presentationSuppressed, ref restoreCanvas);
        if (target == null || presentationSuppressed || (labelCanvas != null && !labelCanvas.enabled)) return;

        if (mainCam == null) mainCam = Camera.main;
        if (mainCam == null) return;

        transform.position = target.position + offset;
        // This label is laid out in world units, so its limits follow from readable text heights in pixels.
        float font = tooltipText != null ? Mathf.Max(0.01f, tooltipText.fontSize) : 0.19f;
        FaceCamera(transform, mainCam, ref authoredScale, 14f / font, 30f / font);
        if (alwaysShowText && combatUnit != null
            && (displayedFormationName != combatUnit.MilitaryFormationName || displayedFormationType != combatUnit.MilitaryFormationType))
            RefreshText();
    }

    // Pointer events for tooltip
    public void OnPointerEnter(PointerEventData eventData)
    {
        if (tooltipRoot != null)
        {
            tooltipRoot.SetActive(true);
            if (!alwaysShowText) RefreshText();
        }
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (!alwaysShowText && tooltipRoot != null)
            tooltipRoot.SetActive(false);
    }
}
