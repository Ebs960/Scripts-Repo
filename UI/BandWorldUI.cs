using TMPro;
using UnityEngine;
using UnityEngine.UI;
using System.Collections.Generic;

/// <summary>Persistent, non-interactive world marker for a gameplay Band root.</summary>
public sealed class BandWorldUI : MonoBehaviour
{
    [SerializeField] private Image icon;
    [SerializeField] private TMP_Text label;
    [SerializeField] private Color packedColor = Color.white;
    [SerializeField] private Color encampedColor = new Color(.8f, .65f, .4f);
    [SerializeField] private Color starvingColor = Color.red;

    private Band band;
    private Camera worldCamera;
    private Canvas labelCanvas;
    private bool presentationSuppressed;
    private bool restoreCanvas;
    private static readonly HashSet<int> MissingIconWarnings = new HashSet<int>();

    private void OnEnable()
    {
        if (band == null) band = GetComponentInParent<Band>();
        DisableRaycasts();
        Refresh();
    }

    public void Initialize(Band value)
    {
        band = value;
        worldCamera = Camera.main;
        DisableRaycasts();
        Refresh();
    }

    Vector3 authoredScale;
    private void LateUpdate()
    {
        if (labelCanvas == null) labelCanvas = GetComponent<Canvas>();
        UIManager.ApplyCampaignLabelVisibility(labelCanvas, ref presentationSuppressed, ref restoreCanvas);
        if (band == null) return;
        Camera mainCamera = Camera.main;
        if (worldCamera != mainCamera) worldCamera = mainCamera;
        if (worldCamera != null)
            UnitLabel.FaceCamera(transform, worldCamera, ref authoredScale);
    }

    public void Refresh()
    {
        if (band == null) return;
        Sprite bandIcon = band.Data != null ? band.Data.icon : null;
        if (band.Data != null && bandIcon == null && MissingIconWarnings.Add(band.Data.GetRuntimeId()))
            Debug.LogWarning($"[BandWorldUI] BandData '{band.Data.name}' has no icon assigned.", band.Data);
        if (icon != null)
        {
            icon.sprite = bandIcon;
            icon.enabled = bandIcon != null;
        }
        if (label != null)
        {
            string civName = band.Owner != null && band.Owner.civData != null ? band.Owner.civData.civName : null;
            string bandName = band.Data != null && !string.IsNullOrEmpty(band.Data.displayName) ? band.Data.displayName : "Band";
            string title = string.IsNullOrEmpty(civName) ? bandName : $"{civName} {bandName}";
            string status = $"{(band.State == BandState.Packed ? "PACKED" : "CAMP")}  •  {band.Garrison.Count}";
            Color statusColor = band.IsStarving ? starvingColor :
                (band.State == BandState.Packed ? packedColor : encampedColor);
            label.color = new Color(1f, 0.91f, 0.70f);
            label.text = $"<b>{title}</b>\n<size=80%><color=#{ColorUtility.ToHtmlStringRGB(statusColor)}>{status}</color></size>";
        }
        DisableRaycasts();
    }

    private void DisableRaycasts()
    {
        foreach (var graphic in GetComponentsInChildren<Graphic>(true))
            graphic.raycastTarget = false;
    }

    /// <summary>Creates a persistent shell-level fallback when a Band prefab has no authored marker.</summary>
    public static BandWorldUI CreateRuntime(Band owner)
    {
        var markerObject = new GameObject("Band World Marker", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(BandWorldUI));
        markerObject.transform.SetParent(owner.transform, false);
        markerObject.transform.localPosition = new Vector3(0f, 3.2f, 0f);
        markerObject.transform.localScale = Vector3.one * 0.01f;

        var canvas = markerObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 20;
        var rect = markerObject.GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(440f, 240f);

        var iconObject = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        iconObject.transform.SetParent(markerObject.transform, false);
        var iconRect = iconObject.GetComponent<RectTransform>();
        iconRect.anchorMin = iconRect.anchorMax = new Vector2(.5f, 1f);
        iconRect.pivot = new Vector2(.5f, 1f);
        iconRect.anchoredPosition = Vector2.zero;
        iconRect.sizeDelta = new Vector2(130f, 130f);
        iconObject.GetComponent<Image>().preserveAspect = true;

        var backing = new GameObject("Navy banner", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        backing.transform.SetParent(markerObject.transform, false);
        var panel = backing.GetComponent<RectTransform>();
        panel.anchorMin = Vector2.zero;
        panel.anchorMax = Vector2.right;
        panel.pivot = new Vector2(0.5f,0);
        panel.sizeDelta = new Vector2(0,106);
        panel.anchoredPosition = Vector2.zero;
        backing.GetComponent<Image>().color = new Color(0.028f,0.078f,0.146f,0.88f);

        var labelObject = new GameObject("State", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        labelObject.transform.SetParent(markerObject.transform, false);
        var labelRect = labelObject.GetComponent<RectTransform>();
        labelRect.anchorMin = new Vector2(0f, 0f);
        labelRect.anchorMax = new Vector2(1f, 0f);
        labelRect.pivot = new Vector2(.5f, 0f);
        labelRect.anchoredPosition = Vector2.zero;
        labelRect.sizeDelta = new Vector2(0f, 104f);

        var marker = markerObject.GetComponent<BandWorldUI>();
        marker.icon = iconObject.GetComponent<Image>();
        marker.label = labelObject.GetComponent<TextMeshProUGUI>();
        marker.label.alignment = TextAlignmentOptions.Center;
        marker.label.fontSize = 42f;
        marker.label.enableAutoSizing = true;
        marker.label.fontSizeMin = 24f;
        marker.label.fontSizeMax = 42f;
        marker.label.textWrappingMode = TextWrappingModes.NoWrap;
        // Dark outline keeps the label legible over bright terrain.
        if (marker.label.fontSharedMaterial) marker.label.outlineWidth = 0.22f;
        marker.label.outlineColor = new Color32(0, 0, 0, 220);
        marker.Initialize(owner);
        return marker;
    }
}
