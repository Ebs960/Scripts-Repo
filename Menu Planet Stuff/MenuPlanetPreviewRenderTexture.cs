using UnityEngine;
using UnityEngine.UI;

public class MenuPlanetPreviewRenderTexture : MonoBehaviour
{
    [SerializeField] private Camera previewCamera;
    [SerializeField] private RawImage targetRawImage;
    [SerializeField] private int textureWidth = 2048;
    [SerializeField] private int textureHeight = 2048;
    [SerializeField] private int antiAliasing = 4;
    [SerializeField] private bool useHDR = true;
    [SerializeField] private FilterMode filterMode = FilterMode.Bilinear;
    [SerializeField] private bool useMipMap = false;
    [SerializeField] private Color cameraBackgroundColor = new Color(0.005f, 0.008f, 0.018f, 1f);
    [SerializeField] private CameraClearFlags clearFlags = CameraClearFlags.SolidColor;

    private RenderTexture previewTexture;

    private void OnEnable() => RebuildRenderTexture();

    private void OnValidate()
    {
        if (!isActiveAndEnabled) return;
        RebuildRenderTexture();
    }

    /// <summary>Lets the camera see only the middle of its view, in a square picture of the given size, so that the planet fills it sharply.</summary>
    public void ShowMiddle(float part, int size)
    {
        if (previewCamera == null || (textureWidth == size && textureHeight == size)) return;
        previewCamera.fieldOfView = 2f * Mathf.Rad2Deg * Mathf.Atan(Mathf.Tan(previewCamera.fieldOfView * 0.5f * Mathf.Deg2Rad) * part);
        textureWidth = textureHeight = size;
        RebuildRenderTexture();
    }

    public void RebuildRenderTexture()
    {
        ReleaseTexture();
        if (previewCamera == null || targetRawImage == null) return;

        var format = useHDR ? RenderTextureFormat.DefaultHDR : RenderTextureFormat.ARGB32;
        previewTexture = new RenderTexture(textureWidth, textureHeight, 24, format)
        {
            name = "MenuPlanetPreview_RT",
            antiAliasing = Mathf.Clamp(antiAliasing, 1, 8),
            filterMode = filterMode,
            useMipMap = useMipMap,
            autoGenerateMips = useMipMap
        };
        previewTexture.Create();

        previewCamera.clearFlags = clearFlags;
        previewCamera.backgroundColor = cameraBackgroundColor;
        previewCamera.targetTexture = previewTexture;
        targetRawImage.texture = previewTexture;
    }

    private void ReleaseTexture()
    {
        if (previewCamera != null && previewCamera.targetTexture == previewTexture)
            previewCamera.targetTexture = null;

        if (previewTexture != null)
        {
            previewTexture.Release();

            if (Application.isPlaying)
                Destroy(previewTexture);
            else
                DestroyImmediate(previewTexture);

            previewTexture = null;
        }
    }

    private void OnDestroy() => ReleaseTexture();
}
