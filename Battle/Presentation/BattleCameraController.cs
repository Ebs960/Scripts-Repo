using UnityEngine;
using System.Collections.Generic;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/// <summary>Owns the world-space camera while a manual tactical battle is open.</summary>
public sealed class BattleCameraController : MonoBehaviour
{
    [Header("Movement")]
    [Tooltip("Pan speed at a camera height of 40; it scales with height so large boards stay responsive.")]
    [SerializeField] private float panSpeed = 30f;
    [SerializeField] private float rotationSpeed = 90f;
    [Tooltip("Share of the camera height covered by one mouse wheel notch.")]
    [SerializeField, Range(.05f, .5f)] private float zoomStep = .2f;
    [Tooltip("Seconds the camera takes to settle after a zoom step.")]
    [SerializeField, Range(0f, .5f)] private float zoomSmoothTime = .1f;
    [SerializeField] private float minimumHeight = 7f;
    [SerializeField] private float maximumHeight = 170f;
    [Tooltip("Highest camera position used when a battle first opens.")]
    [SerializeField] private float initialMaximumHeight = 110f;
    [SerializeField] private Vector2 padding = new(18f, 18f);

    private Camera tacticalCamera;
    private PhysicsRaycaster pointerRaycaster;
    private Camera campaignCamera;
    private string campaignCameraTag;
    private string tacticalCameraTag;
    private AudioListener campaignListener;
    private bool campaignCameraEnabled;
    private bool campaignListenerEnabled;
    private Vector3 campaignPosition;
    private Quaternion campaignRotation;
    private float campaignFieldOfView;
    private float campaignOrthographicSize;
    private bool campaignOrthographic;
    private float campaignNear, campaignFar, campaignDepth;
    private Rect campaignRect;
    private CameraClearFlags campaignClearFlags;
    private Color campaignBackground;
    private int campaignCullingMask;
    private bool campaignHdr, campaignMsaa;
    private RenderTexture campaignTargetTexture;
    private readonly List<AudioListener> suspendedListeners=new();
    private readonly List<(Camera camera, bool enabled)> suspendedCameras=new();
    private Bounds limits;
    private float targetHeight, zoomVelocity;
    private VolumeProfile tacticalVolumeProfile;
    private Volume tacticalVolume;

    public bool IsActive { get; private set; }
    public Camera TacticalCamera => tacticalCamera;

    public void FocusBattle(BattleMap map)
    {
        if (map == null) return;
        if (!IsActive) CaptureCampaignCamera();
        EnsureTacticalCamera();
        tacticalCamera.tag = "MainCamera";

        int count = Mathf.Max(1, map.CellCount);
        const float s = BattleBoardLayout.Scale;
        float width = Mathf.Max(8f * s, Mathf.Ceil(Mathf.Sqrt(count)) * 2f * s);
        float depth = Mathf.Max(8f * s, Mathf.Ceil(count / Mathf.Max(1f, Mathf.Sqrt(count))) * 1.75f * s);
        float minY = 0f, maxY = 0f;
        for (int i = 0; i < map.CellCount; i++)
        {
            minY = Mathf.Min(minY, map.Cells[i].ElevationLevel);
            maxY = Mathf.Max(maxY, map.Cells[i].ElevationLevel);
        }
        minY *= BattleBoardLayout.ElevationStep; maxY *= BattleBoardLayout.ElevationStep;
        limits = new Bounds(new Vector3(0f, (minY + maxY) * .5f, 0f),
            new Vector3(width + padding.x * 2f, Mathf.Max(4f * s, maxY - minY + 4f * s), depth + padding.y * 2f));
        float height = Mathf.Clamp(Mathf.Max(width, depth) * .85f, minimumHeight, Mathf.Min(maximumHeight, initialMaximumHeight));
        tacticalCamera.transform.rotation = Quaternion.Euler(58f, 0f, 0f);
        PlaceCamera(limits.center, height);
        ResetZoom();
        tacticalCamera.enabled = true;
        tacticalVolume.enabled = true;
        pointerRaycaster.enabled = true;
        IsActive = true;
    }

    /// <summary>Frames generated world geometry rather than estimating a rectangular board.</summary>
    public void FocusBounds(Bounds battlefieldBounds)
    {
        if (!IsActive) CaptureCampaignCamera();
        EnsureTacticalCamera();
        tacticalCamera.tag = "MainCamera";
        limits = battlefieldBounds;
        limits.Expand(new Vector3(padding.x * 2f, 4f * BattleBoardLayout.Scale, padding.y * 2f));
        float span = Mathf.Max(limits.size.x, limits.size.z);
        float height = Mathf.Clamp(span * .42f, minimumHeight, Mathf.Min(maximumHeight, initialMaximumHeight));
        tacticalCamera.transform.rotation = Quaternion.identity;
        PlaceCamera(limits.center - Vector3.forward * (limits.size.z * .06f), height);
        ResetZoom();
        tacticalCamera.enabled=true; var listener=tacticalCamera.GetComponent<AudioListener>();if(listener!=null)listener.enabled=true;IsActive=true;
        tacticalVolume.enabled = true;
        pointerRaycaster.enabled = true;
    }

    public void RouteInput(Vector2 pan, float zoom, float rotation, float unscaledDeltaTime)
    {
        if (!IsActive || tacticalCamera == null) return;
        Transform t = tacticalCamera.transform;
        float height = t.position.y - limits.center.y;
        Vector3 focus = t.position + t.forward * (height / -t.forward.y);
        float heightFactor = Mathf.Max(.25f, height / 40f);

        t.Rotate(Vector3.up, rotation * rotationSpeed * unscaledDeltaTime, Space.World);
        Vector3 right = Vector3.ProjectOnPlane(t.right, Vector3.up).normalized;
        Vector3 forward = Vector3.ProjectOnPlane(t.forward, Vector3.up).normalized;
        focus += (right * pan.x + forward * pan.y) * panSpeed * heightFactor * unscaledDeltaTime;
        // A wheel notch is a one-frame event, so it moves a target the camera then glides to. Scaling
        // by height keeps every step feeling equal from close-ups to the full board.
        targetHeight = Mathf.Clamp(targetHeight * Mathf.Pow(1f - zoomStep, zoom), minimumHeight, maximumHeight);
        height = unscaledDeltaTime > 0f
            ? Mathf.SmoothDamp(height, targetHeight, ref zoomVelocity, zoomSmoothTime, Mathf.Infinity, unscaledDeltaTime)
            : height;
        PlaceCamera(focus, height);
    }

    /// <summary>
    /// Limits the ground point being looked at rather than the camera itself, so every edge of
    /// the board can be centered at any rotation and zoom.
    /// </summary>
    private void PlaceCamera(Vector3 focus, float height)
    {
        Transform t = tacticalCamera.transform;
        t.rotation = Quaternion.Euler(PitchAt(height), t.eulerAngles.y, 0f);
        focus.x = Mathf.Clamp(focus.x, limits.min.x, limits.max.x);
        focus.y = limits.center.y;
        focus.z = Mathf.Clamp(focus.z, limits.min.z, limits.max.z);
        height = Mathf.Clamp(height, minimumHeight, maximumHeight);
        t.position = focus - t.forward * (height / -t.forward.y);
    }

    // From high above the camera looks down on the whole field. The closer it comes, the more it looks across it.
    private static float PitchAt(float height) => Mathf.Lerp(31f, 57f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(8f, 72f, height)));

    /// <summary>One press of an on-screen zoom button. Only the sign of the direction matters.</summary>
    public void NudgeZoom(float direction) => RouteInput(Vector2.zero, System.Math.Sign(direction) * 1.5f, 0f, 0f);

    private void ResetZoom()
    {
        targetHeight = Mathf.Clamp(tacticalCamera.transform.position.y - limits.center.y, minimumHeight, maximumHeight);
        zoomVelocity = 0f;
    }

    public void RestoreCampaignCamera()
    {
        if (!IsActive) return;
        if (tacticalCamera != null)
        {
            tacticalCamera.enabled = false;
            tacticalCamera.tag = tacticalCameraTag;
        }
        if (pointerRaycaster != null) pointerRaycaster.enabled = false;
        if (tacticalVolume != null) tacticalVolume.enabled = false;
        var tacticalListener = tacticalCamera != null ? tacticalCamera.GetComponent<AudioListener>() : null;
        if (tacticalListener != null) tacticalListener.enabled = false;
        if (campaignCamera != null)
        {
            campaignCamera.tag = campaignCameraTag;
            campaignCamera.transform.SetPositionAndRotation(campaignPosition, campaignRotation);
            campaignCamera.fieldOfView = campaignFieldOfView;
            campaignCamera.orthographic = campaignOrthographic;
            campaignCamera.orthographicSize = campaignOrthographicSize;
            campaignCamera.enabled = campaignCameraEnabled;
            campaignCamera.nearClipPlane=campaignNear; campaignCamera.farClipPlane=campaignFar; campaignCamera.depth=campaignDepth;
            campaignCamera.rect=campaignRect; campaignCamera.clearFlags=campaignClearFlags; campaignCamera.backgroundColor=campaignBackground;
            campaignCamera.cullingMask=campaignCullingMask; campaignCamera.allowHDR=campaignHdr; campaignCamera.allowMSAA=campaignMsaa;
            campaignCamera.targetTexture=campaignTargetTexture;
        }
        for (int i = 0; i < suspendedCameras.Count; i++)
            if (suspendedCameras[i].camera != null)
                suspendedCameras[i].camera.enabled = suspendedCameras[i].enabled;
        suspendedCameras.Clear();
        for(int i=0;i<suspendedListeners.Count;i++)if(suspendedListeners[i]!=null)suspendedListeners[i].enabled=true;
        suspendedListeners.Clear();
        IsActive = false;
    }

    private void CaptureCampaignCamera()
    {
        campaignCamera = Camera.main;
        if (campaignCamera == tacticalCamera) campaignCamera = null;
        if (campaignCamera != null)
        {
            campaignCameraTag = campaignCamera.tag;
            campaignPosition = campaignCamera.transform.position;
            campaignRotation = campaignCamera.transform.rotation;
            campaignFieldOfView = campaignCamera.fieldOfView;
            campaignOrthographic = campaignCamera.orthographic;
            campaignOrthographicSize = campaignCamera.orthographicSize;
            campaignNear=campaignCamera.nearClipPlane; campaignFar=campaignCamera.farClipPlane; campaignDepth=campaignCamera.depth;
            campaignRect=campaignCamera.rect; campaignClearFlags=campaignCamera.clearFlags; campaignBackground=campaignCamera.backgroundColor;
            campaignCullingMask=campaignCamera.cullingMask; campaignHdr=campaignCamera.allowHDR; campaignMsaa=campaignCamera.allowMSAA;
            campaignTargetTexture=campaignCamera.targetTexture;
            campaignCameraEnabled = campaignCamera.enabled;
            campaignListener = campaignCamera.GetComponent<AudioListener>();
            campaignListenerEnabled = campaignListener != null && campaignListener.enabled;
        }

        suspendedListeners.Clear();
        var listeners = FindObjectsByType<AudioListener>(FindObjectsInactive.Include);
        for (int i = 0; i < listeners.Length; i++)
        {
            if (listeners[i] != null && listeners[i].enabled)
            {
                suspendedListeners.Add(listeners[i]);
                listeners[i].enabled = false;
            }
        }

        suspendedCameras.Clear();
        var cameras = FindObjectsByType<Camera>(FindObjectsInactive.Exclude);
        for (int i = 0; i < cameras.Length; i++)
        {
            var camera = cameras[i];
            if (camera == null || camera == tacticalCamera || !camera.enabled) continue;
            suspendedCameras.Add((camera, true));
            camera.enabled = false;
        }
        if (campaignCamera != null) campaignCamera.tag = "Untagged";
    }

    private void EnsureTacticalCamera()
    {
        if (tacticalCamera != null) return;
        int battlefieldLayer = LayerMask.NameToLayer("Battlefield");
        if (battlefieldLayer < 0)
            throw new System.InvalidOperationException("Unity layer 'Battlefield' is required for tactical battle rendering.");
        var go = new GameObject("Tactical Battle Camera");
        go.transform.SetParent(transform, false);
        tacticalCameraTag = go.tag;
        tacticalCamera = go.AddComponent<Camera>();
        tacticalCamera.cullingMask = 1 << battlefieldLayer;
        tacticalCamera.allowHDR = true;
        tacticalCamera.allowMSAA = false;
        var cameraData = go.AddComponent<HDAdditionalCameraData>();
        cameraData.antialiasing = HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        cameraData.SMAAQuality = HDAdditionalCameraData.SMAAQualityLevel.High;
        cameraData.volumeLayerMask = (1 << battlefieldLayer) | 1;
        var volumeObject = new GameObject("Tactical Image Treatment");
        volumeObject.transform.SetParent(go.transform, false);
        volumeObject.layer = battlefieldLayer;
        tacticalVolume = volumeObject.AddComponent<Volume>();
        tacticalVolume.isGlobal = true;
        tacticalVolume.priority = 100f;
        tacticalVolumeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
        tacticalVolumeProfile.name = "Runtime Tactical Image Treatment";
        // The campaign volume supplies exposure and grading. These guarantee a clear board even in a
        // scene without it: no haze, blur or hue-shifting tonemapping between the player and the units.
        tacticalVolumeProfile.Add<Tonemapping>().mode.Override(TonemappingMode.Neutral);
        tacticalVolumeProfile.Add<Fog>().enabled.Override(false);
        tacticalVolumeProfile.Add<DepthOfField>().focusMode.Override(DepthOfFieldMode.Off);
        tacticalVolumeProfile.Add<MotionBlur>().intensity.Override(0f);
        // The whole board casts shadows from any height.
        var shadows = tacticalVolumeProfile.Add<HDShadowSettings>();
        shadows.maxShadowDistance.Override(260f);
        shadows.cascadeShadowSplitCount.Override(4);
        tacticalVolume.sharedProfile = tacticalVolumeProfile;
        tacticalVolume.enabled = false;
        pointerRaycaster = go.AddComponent<PhysicsRaycaster>();
        pointerRaycaster.eventMask = 1 << battlefieldLayer;
        pointerRaycaster.enabled = false;
        tacticalCamera.fieldOfView = 48f;
        tacticalCamera.nearClipPlane = .3f;
        tacticalCamera.farClipPlane = 2000f;
        tacticalCamera.gameObject.AddComponent<AudioListener>().enabled = true;
    }

    private void OnDestroy()
    {
        RestoreCampaignCamera();
        if(tacticalVolumeProfile==null)return;
        foreach(var component in tacticalVolumeProfile.components)
            DestroyOwnedObject(component);
        DestroyOwnedObject(tacticalVolumeProfile);
    }
    private static void DestroyOwnedObject(Object value)
    {
        if(value==null)return;
        if(Application.isPlaying)Destroy(value);else DestroyImmediate(value);
    }
}
