using UnityEngine;
using TMPro;
using UnityEngine.UI;
using UnityEngine.EventSystems;

// World-space herd label: simple camera-facing label with optional tooltip and icon
public class HerdLabel : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, ICanvasRaycastFilter
{
    [Header("Parts (optional)")]
    [SerializeField] private TextMeshProUGUI herdNameText;
    [SerializeField] private TextMeshProUGUI ownerNameText;
    [SerializeField] private Image ownerIconImage;
    [SerializeField] private GameObject tooltipRoot;
    [SerializeField] private TextMeshProUGUI tooltipText;

    [SerializeField] private Vector3 offset = new Vector3(0f, 1.2f, 0f);

    private Transform target;
    private Camera mainCam;
    private Canvas labelCanvas;
    private bool presentationSuppressed;
    private bool restoreCanvas;

    private string cachedHerdName;
    private string cachedOwnerName;

    public void Initialize(Transform targetTransform, string herdName, string ownerName, Sprite ownerIcon = null, string tooltip = null)
    {
        target = targetTransform;
        mainCam = Camera.main;
        labelCanvas = GetComponentInParent<Canvas>();
        if (labelCanvas != null)
        {
            labelCanvas.renderMode = RenderMode.WorldSpace;
            labelCanvas.worldCamera = mainCam;
        }
        foreach (var graphic in GetComponentsInChildren<Graphic>(true))
            graphic.raycastTarget = graphic == herdNameText || graphic == ownerIconImage;
        cachedHerdName = herdName;
        cachedOwnerName = ownerName;

        if (herdNameText != null) herdNameText.text = herdName;
        if (ownerNameText != null) ownerNameText.text = ownerName;
        if (ownerIconImage != null) ownerIconImage.sprite = ownerIcon;
        if (tooltipRoot != null) tooltipRoot.SetActive(false);
        if (tooltipText != null && tooltip != null) tooltipText.text = tooltip;
    }

    public void UpdateLabel(string herdName, string ownerName, Sprite ownerIcon = null, string tooltip = null)
    {
        cachedHerdName = herdName;
        cachedOwnerName = ownerName;
        if (herdNameText != null) herdNameText.text = herdName;
        if (ownerNameText != null) ownerNameText.text = ownerName;
        if (ownerIconImage != null) ownerIconImage.sprite = ownerIcon;
        if (tooltipText != null && tooltip != null) tooltipText.text = tooltip;
    }

    void LateUpdate()
    {
        if (labelCanvas == null) labelCanvas = GetComponent<Canvas>();
        UIManager.ApplyCampaignLabelVisibility(labelCanvas, ref presentationSuppressed, ref restoreCanvas);
        if (target == null) return;
        if (mainCam == null) mainCam = Camera.main;
        if (mainCam == null) return;
        transform.position = target.position + offset;
        transform.rotation = mainCam.transform.rotation;
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (tooltipRoot != null)
        {
            tooltipRoot.SetActive(true);
        }
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (tooltipRoot != null)
            tooltipRoot.SetActive(false);
    }

    public bool IsRaycastLocationValid(Vector2 screenPoint, Camera eventCamera)
    {
        var camera = eventCamera != null ? eventCamera : mainCam;
        if (target == null || camera == null || camera.WorldToScreenPoint(transform.position).z <= 0f)
            return false;
        return (herdNameText != null && RectTransformUtility.RectangleContainsScreenPoint(
            herdNameText.rectTransform, screenPoint, camera)) ||
            (ownerIconImage != null && RectTransformUtility.RectangleContainsScreenPoint(
                ownerIconImage.rectTransform, screenPoint, camera));
    }

    /// <summary>
    /// Explicitly set icon sprite at runtime.
    /// </summary>
    public void SetIcon(Sprite s)
    {
        if (ownerIconImage == null) return;
        ownerIconImage.sprite = s;
    }
}
