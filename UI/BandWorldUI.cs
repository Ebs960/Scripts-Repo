using System.Collections.Generic;
using UnityEngine;

/// <summary>Banner above a Band on the campaign map.</summary>
public sealed class BandWorldUI : MonoBehaviour
{
    private Band band;
    private Camera worldCamera;
    private Canvas labelCanvas;
    private MapBanner banner;
    private bool presentationSuppressed;
    private bool restoreCanvas;
    private static readonly HashSet<int> MissingIconWarnings = new HashSet<int>();

    private void OnEnable()
    {
        if (band == null) band = GetComponentInParent<Band>();
        Refresh();
    }

    public void Initialize(Band value)
    {
        band = value;
        Refresh();
    }

    private void LateUpdate()
    {
        if (labelCanvas == null) labelCanvas = GetComponent<Canvas>();
        UIManager.ApplyCampaignLabelVisibility(labelCanvas, ref presentationSuppressed, ref restoreCanvas);
        if (band == null || banner == null || presentationSuppressed || FogOfWarSight.IsConcealed(band)) return;
        if (worldCamera == null) worldCamera = Camera.main;
        if (worldCamera != null) banner.Face(worldCamera);
    }

    public void Refresh()
    {
        if (band == null) return;
        if (banner == null) banner = MapBanner.On(gameObject);
        Sprite icon = band.Data != null ? band.Data.icon : null;
        if (band.Data != null && icon == null && MissingIconWarnings.Add(band.Data.GetRuntimeId()))
            Debug.LogWarning($"[BandWorldUI] BandData '{band.Data.name}' has no icon assigned.", band.Data);
        banner.SetIcon(icon);

        string kind = band.Data != null && !string.IsNullOrEmpty(band.Data.displayName) ? band.Data.displayName : "Band";
        string civ = band.Owner != null && band.Owner.civData != null ? band.Owner.civData.civName : null;
        string info = band.IsStarving ? "Starving" : band.State == BandState.Packed ? "Packed" : "Camp";
        if (band.Garrison.Count > 0) info += $" • {band.Garrison.Count} {(band.Garrison.Count == 1 ? "unit" : "units")}";
        banner.Set(string.IsNullOrEmpty(civ) ? kind : $"{civ} {kind}", info, MapUi.ColorOf(band.Owner), -1f, band.IsStarving);
    }

    public static BandWorldUI CreateRuntime(Band owner)
    {
        var marker = new GameObject("Band World Marker", typeof(RectTransform), typeof(Canvas));
        marker.transform.SetParent(owner.transform, false);
        marker.transform.localPosition = new Vector3(0f, 2.6f, 0f);
        var canvas = marker.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 20;
        canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;
        return marker.AddComponent<BandWorldUI>();
    }
}
