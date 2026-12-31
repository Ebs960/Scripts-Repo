using UnityEngine;
using UnityEngine.InputSystem;

public class PlanetaryCameraManager : MonoBehaviour
{
    [Header("Camera Basics")]
    // Globe-related skybox and sun billboard removed

    [Header("Flat Camera Settings")]
    public float panSpeed = 60f;
    public float zoomSpeed = 40f;
    public float minHeight = 20f;
    public float maxHeight = 200f;
    [Tooltip("Camera height whenever a map opens: a new game, a loaded game or another planet.")]
    public float defaultHeight = 35f;
    
    [Header("Rotation (Q/E)")]
    [Tooltip("Yaw rotation speed in degrees per second when pressing Q or E.")]
    public float rotateSpeed = 60f;

    [Header("Pitch Settings")]
    [Tooltip("Pitch angle when fully zoomed in (looking more forward).")]
    public float minPitchAngle = 30f;
    [Tooltip("Pitch angle when fully zoomed out (looking more down).")]
    public float maxPitchAngle = 75f;
    
    public bool allowMouseDrag = true;
    public float mouseSensitivity = 0.2f;
    [Tooltip("Which mouse button to use for dragging: 0=Left, 1=Right, 2=Middle")]
    public int dragMouseButton = 1; // Default to right mouse button

    [Header("Horizontal Wrap")]
    [Tooltip("Enable horizontal wrap (Civ-style infinite scroll).")]
    public bool wrapEnabled = true;
    [Tooltip("Reference to chunk-based map manager.")]
    public HexMapChunkManager chunkManager;
    [Tooltip("Center X for wrap bounds. 0 means map centered at world X=0.")]
    public float wrapCenterX = 0f;

    private Vector3 _focusPoint = Vector3.zero;
    private float _cameraHeight = 80f;

    /// <summary>
    /// Current camera height (read-only). Used by OrbitSkyboxController for space transition.
    /// </summary>
    public float CameraHeight => _cameraHeight;
    private Vector3? _lastMousePos = null;
    private int _openedPlanet = int.MinValue;

    [Header("Underwater Transition")]
    [Tooltip("Target camera height when fully in underwater mode.")]
    public float underwaterTargetHeight = 30f;
    [Tooltip("Target pitch angle (degrees) when underwater.")]
    public float underwaterTargetPitchAngle = 40f;
    [Tooltip("Pitch angle when fully zoomed in while underwater.")]
    public float underwaterMinPitchAngle = 35f;
    [Tooltip("Pitch angle when fully zoomed out while underwater.")]
    public float underwaterMaxPitchAngle = 55f;
    [Tooltip("Speed (units/sec) the camera moves when swooping to the ocean.")]
    public float underwaterMoveSpeed = 40f;
    [Tooltip("Minimum allowed camera height while underwater.")]
    public float underwaterMinHeight = 10f;
    [Tooltip("Maximum allowed camera height while underwater.")]
    public float underwaterMaxHeight = 80f;

    [Header("Orbit Transition")]
    [Tooltip("Target pitch angle (degrees) when viewing orbit layer (looking more downward).")]
    public float orbitTargetPitchAngle = 60f;
    [Tooltip("Pitch angle when fully zoomed in while in orbit.")]
    public float orbitMinPitchAngle = 55f;
    [Tooltip("Pitch angle when fully zoomed out while in orbit.")]
    public float orbitMaxPitchAngle = 75f;
    [Tooltip("Speed (units/sec) the camera moves when swooping up to orbit.")]
    public float orbitMoveSpeed = 50f;
    [Tooltip("Extra height above orbit altitude for a good overview.")]
    public float orbitHeightPadding = 30f;
    [Tooltip("Minimum allowed camera height while in orbit view.")]
    public float orbitMinHeight = 40f;
    [Tooltip("Maximum allowed camera height while in orbit view.")]
    public float orbitMaxHeight = 300f;

    // Runtime state
    private Coroutine _transitionCoroutine = null;
    private bool _isInUnderwaterMode = false;
    private bool _isInOrbitMode = false;
    private float _savedSurfaceHeight;
    private float _savedSurfacePitchMin;
    private float _savedSurfacePitchMax;
    private float _savedSurfaceMinHeight;
    private float _savedSurfaceMaxHeight;

    // Player-adjustable multipliers from the Options menu. Applied where player input is read so the
    // serialized panSpeed/zoomSpeed stay untouched and scripted transitions are unaffected.
    private float _optionsPanMultiplier = 1f;
    private float _optionsZoomMultiplier = 1f;
    private float _appliedMapScale = 1f;

    // Serialized speeds and zoom-out limits are authored for the original tile radius.
    private void ApplyMapScale()
    {
        float scale = GameManager.MapPhysicalScale;
        if (scale <= 0f || Mathf.Approximately(scale, _appliedMapScale)) return;
        float ratio = scale / _appliedMapScale;
        _appliedMapScale = scale;
        panSpeed *= ratio;
        maxHeight *= ratio;
        _savedSurfaceMaxHeight *= ratio;
        underwaterMaxHeight *= ratio;
        orbitMaxHeight *= ratio;
    }

    private void RefreshOptionsMultipliers()
    {
        _optionsPanMultiplier = GameOptionsSettings.CameraPanMultiplier;
        _optionsZoomMultiplier = GameOptionsSettings.CameraZoomMultiplier;
    }

    void OnEnable()
    {
        GameOptionsSettings.CameraSettingsChanged += RefreshOptionsMultipliers;
        RefreshOptionsMultipliers();
    }

    void OnDisable()
    {
        GameOptionsSettings.CameraSettingsChanged -= RefreshOptionsMultipliers;
    }

    void Awake()
    {
        if (transform.position.y > 0.001f)
            _cameraHeight = transform.position.y;
        _cameraHeight = Mathf.Clamp(_cameraHeight, minHeight, maxHeight);
        _focusPoint = new Vector3(transform.position.x, 0f, transform.position.z);
    }

    /// <summary>Back to the height a map opens at. The underwater and orbit views return to it when they end.</summary>
    public void ResetHeight()
    {
        _savedSurfaceHeight = defaultHeight;
        if (_isInUnderwaterMode || _isInOrbitMode) return;
        _cameraHeight = Mathf.Clamp(defaultHeight, minHeight, maxHeight);
    }

    /// <summary>Looks at the spot a saved camera looked at, from the default height.</summary>
    public void RestoreView(Vector3 position, Vector3 rotation)
    {
        transform.eulerAngles = rotation;
        FocusPoint = position;
        if (!_isInUnderwaterMode && !_isInOrbitMode) _cameraHeight = Mathf.Clamp(position.y, minHeight, maxHeight);
        Vector3 spot = ViewCenter;
        ResetHeight();
        LookAtWorldPoint(spot);
    }

    public bool IsInUnderwaterMode => _isInUnderwaterMode;
    public bool IsInOrbitMode => _isInOrbitMode;

    // Expose focus point for helpers like FlatMapWrapCamera
    public Vector3 FocusPoint
    {
        get => _focusPoint;
        set => _focusPoint = new Vector3(value.x, 0f, value.z);
    }

    /// <summary>
    /// Smoothly move the camera to focus on a world point (XZ) and adjust height/pitch to underwater presets.
    /// This physically moves the single camera; there is no camera switching.
    /// </summary>
    public void TransitionToUnderwater(Vector3 oceanWorldPoint, float maxMoveSpeed = -1f)
    {
        if (GameManager.Instance != null)
            WorldViewContext.GetOrCreate().NotifyPlanetLayerChanged(GameManager.Instance.currentPlanetIndex, GameManager.PlanetLayerType.Underwater);

        if (_transitionCoroutine != null) StopCoroutine(_transitionCoroutine);
        _savedSurfaceHeight = _cameraHeight;
        _savedSurfacePitchMin = minPitchAngle;
        _savedSurfacePitchMax = maxPitchAngle;
        _savedSurfaceMinHeight = minHeight;
        _savedSurfaceMaxHeight = maxHeight;

        if (maxMoveSpeed <= 0f) maxMoveSpeed = underwaterMoveSpeed;
        _transitionCoroutine = StartCoroutine(UnderwaterTransitionCoroutine(oceanWorldPoint, maxMoveSpeed));
    }

    /// <summary>
    /// Return camera to saved surface presets.
    /// </summary>
    public void TransitionToSurface(float duration = 0.6f)
    {
        if (GameManager.Instance != null)
            WorldViewContext.GetOrCreate().NotifyPlanetLayerChanged(GameManager.Instance.currentPlanetIndex, GameManager.PlanetLayerType.Surface);

        if (_transitionCoroutine != null) StopCoroutine(_transitionCoroutine);
        _transitionCoroutine = StartCoroutine(SurfaceTransitionCoroutine(duration));
    }

    /// <summary>
    /// Smoothly move the camera up to orbit altitude for a birds-eye overview of orbit-layer objects.
    /// </summary>
    public void TransitionToOrbit(Vector3 focusPoint, float orbitLayerHeight)
    {
        if (GameManager.Instance != null)
            WorldViewContext.GetOrCreate().NotifyPlanetLayerChanged(GameManager.Instance.currentPlanetIndex, GameManager.PlanetLayerType.Orbit);

        if (_transitionCoroutine != null) StopCoroutine(_transitionCoroutine);

        // Only save surface settings if we aren't already in a special mode
        if (!_isInUnderwaterMode && !_isInOrbitMode)
        {
            _savedSurfaceHeight = _cameraHeight;
            _savedSurfacePitchMin = minPitchAngle;
            _savedSurfacePitchMax = maxPitchAngle;
            _savedSurfaceMinHeight = minHeight;
            _savedSurfaceMaxHeight = maxHeight;
        }

        _transitionCoroutine = StartCoroutine(OrbitTransitionCoroutine(focusPoint, orbitLayerHeight));
    }

    private System.Collections.IEnumerator UnderwaterTransitionCoroutine(Vector3 oceanWorldPoint, float moveSpeed)
    {
        _isInUnderwaterMode = true;

        Vector3 startFocus = _focusPoint;
        Vector3 targetFocus = new Vector3(oceanWorldPoint.x, 0f, oceanWorldPoint.z);

        float startHeight = _cameraHeight;
        // Constrain target height to underwater-specific limits and switch min/max constraints
        float targetHeight = Mathf.Clamp(underwaterTargetHeight, underwaterMinHeight, underwaterMaxHeight);
        // Temporarily apply underwater min/max so UpdateCameraPosition uses them
        minHeight = underwaterMinHeight;
        maxHeight = underwaterMaxHeight;

        float maxDist = Vector3.Distance(startFocus, targetFocus);
        // move until focus nearly at target and height close
        while (Vector3.Distance(_focusPoint, targetFocus) > 0.1f || Mathf.Abs(_cameraHeight - targetHeight) > 0.1f)
        {
            // Move focus toward target at constant speed
            Vector3 dir = (targetFocus - _focusPoint);
            float step = moveSpeed * Time.deltaTime;
            if (dir.sqrMagnitude <= step * step)
                _focusPoint = targetFocus;
            else
                _focusPoint += dir.normalized * step;

            // Smooth height lerp
            _cameraHeight = Mathf.MoveTowards(_cameraHeight, targetHeight, moveSpeed * Time.deltaTime);

            // Adjust pitch range to underwater presets gradually
            minPitchAngle = Mathf.MoveTowards(minPitchAngle, underwaterMinPitchAngle, 30f * Time.deltaTime);
            maxPitchAngle = Mathf.MoveTowards(maxPitchAngle, underwaterMaxPitchAngle, 30f * Time.deltaTime);

            UpdateCameraPosition();
            yield return null;
        }

        // ensure final values
        _focusPoint = targetFocus;
        _cameraHeight = targetHeight;
        minPitchAngle = underwaterMinPitchAngle;
        maxPitchAngle = underwaterMaxPitchAngle;
        UpdateCameraPosition();

        _transitionCoroutine = null;
    }

    private System.Collections.IEnumerator SurfaceTransitionCoroutine(float duration)
    {
        float startHeight = _cameraHeight;
        // Read every frame: another planet may open meanwhile.
        float TargetHeight() => Mathf.Clamp(_savedSurfaceHeight, _savedSurfaceMinHeight, _savedSurfaceMaxHeight);
        float startMinPitch = minPitchAngle;
        float startMaxPitch = maxPitchAngle;
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            _cameraHeight = Mathf.Lerp(startHeight, TargetHeight(), t);
            minPitchAngle = Mathf.Lerp(startMinPitch, _savedSurfacePitchMin, t);
            maxPitchAngle = Mathf.Lerp(startMaxPitch, _savedSurfacePitchMax, t);
            UpdateCameraPosition();
            yield return null;
        }

        _cameraHeight = TargetHeight();
        minPitchAngle = _savedSurfacePitchMin;
        maxPitchAngle = _savedSurfacePitchMax;
        // Restore saved surface min/max height constraints
        minHeight = _savedSurfaceMinHeight;
        maxHeight = _savedSurfaceMaxHeight;
        _isInUnderwaterMode = false;
        _isInOrbitMode = false;
        _transitionCoroutine = null;
    }

    private System.Collections.IEnumerator OrbitTransitionCoroutine(Vector3 focusPoint, float orbitLayerHeight)
    {
        _isInOrbitMode = true;
        _isInUnderwaterMode = false;

        Vector3 targetFocus = new Vector3(focusPoint.x, 0f, focusPoint.z);
        float targetHeight = Mathf.Clamp(orbitLayerHeight + orbitHeightPadding, orbitMinHeight, orbitMaxHeight);

        // Apply orbit height constraints immediately
        minHeight = orbitMinHeight;
        maxHeight = orbitMaxHeight;

        float speed = orbitMoveSpeed;

        while (Mathf.Abs(_cameraHeight - targetHeight) > 0.2f ||
               Vector3.Distance(_focusPoint, targetFocus) > 0.1f)
        {
            // Move focus toward target
            Vector3 dir = targetFocus - _focusPoint;
            if (dir.sqrMagnitude > 0.01f)
            {
                float step = speed * Time.deltaTime;
                if (dir.sqrMagnitude <= step * step)
                    _focusPoint = targetFocus;
                else
                    _focusPoint += dir.normalized * step;
            }

            // Smooth height ramp
            _cameraHeight = Mathf.MoveTowards(_cameraHeight, targetHeight, speed * Time.deltaTime);

            // Gradually adjust pitch range to orbit presets
            minPitchAngle = Mathf.MoveTowards(minPitchAngle, orbitMinPitchAngle, 40f * Time.deltaTime);
            maxPitchAngle = Mathf.MoveTowards(maxPitchAngle, orbitMaxPitchAngle, 40f * Time.deltaTime);

            UpdateCameraPosition();
            yield return null;
        }

        // Snap final values
        _focusPoint = targetFocus;
        _cameraHeight = targetHeight;
        minPitchAngle = orbitMinPitchAngle;
        maxPitchAngle = orbitMaxPitchAngle;
        UpdateCameraPosition();

        _transitionCoroutine = null;
    }


    void HandleInput()
    {
        if (!InputManager.CampaignInputAllowed || InputManager.PointerOverUI()) return;
        // MIGRATED: Check InputManager priority (Background priority for camera)
        if (InputManager.Instance != null && !InputManager.Instance.CanProcessInput(InputManager.InputPriority.Background))
            return;

        float dt = Mathf.Min(Time.deltaTime, 1f / 15f);
        Vector3 panDirection = Vector3.zero;

        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb[Key.A].isPressed || kb[Key.LeftArrow].isPressed) panDirection.x -= 1f;
            if (kb[Key.D].isPressed || kb[Key.RightArrow].isPressed) panDirection.x += 1f;
            if (kb[Key.W].isPressed || kb[Key.UpArrow].isPressed) panDirection.z += 1f;
            if (kb[Key.S].isPressed || kb[Key.DownArrow].isPressed) panDirection.z -= 1f;

            // Q/E rotate camera in place (Y axis)
            if (kb[Key.Q].isPressed) transform.Rotate(Vector3.up, -rotateSpeed * dt, Space.World);
            if (kb[Key.E].isPressed) transform.Rotate(Vector3.up, rotateSpeed * dt, Space.World);
        }

        if (panDirection.sqrMagnitude > 0f)
        {
            panDirection.Normalize();
            // Move relative to the camera's current view direction (projected onto XZ).
            Vector3 fwd = transform.forward;
            fwd.y = 0f;
            fwd = fwd.sqrMagnitude > 1e-6f ? fwd.normalized : Vector3.forward;
            Vector3 right = transform.right;
            right.y = 0f;
            right = right.sqrMagnitude > 1e-6f ? right.normalized : Vector3.right;

            Vector3 worldMove = right * panDirection.x + fwd * panDirection.z;
            _focusPoint += new Vector3(worldMove.x, 0f, worldMove.z) * (panSpeed * _optionsPanMultiplier * dt);
        }

        if (allowMouseDrag)
        {
            // MIGRATED: Check UI blocking before mouse drag
            if (InputManager.Instance != null && InputManager.Instance.IsPointerOverUI())
            {
                _lastMousePos = null; // Cancel drag if over UI
            }
            else
            {
                // Get the configured mouse button state
                bool buttonPressed = false;
                bool buttonHeld = false;
                bool buttonReleased = false;
                
                if (Mouse.current != null)
                {
                    var button = dragMouseButton switch
                    {
                        0 => Mouse.current.leftButton,
                        1 => Mouse.current.rightButton,
                        _ => Mouse.current.middleButton
                    };
                    buttonPressed = button.wasPressedThisFrame;
                    buttonHeld = button.isPressed;
                    buttonReleased = button.wasReleasedThisFrame;
                }
                
                if (buttonPressed)
                    _lastMousePos = Mouse.current.position.ReadValue();
                else if (buttonHeld && _lastMousePos.HasValue)
                {
                    Vector3 delta = (Vector3)Mouse.current.position.ReadValue() - _lastMousePos.Value;
                    Vector3 camRelative = new Vector3(-delta.x, 0f, -delta.y) * (mouseSensitivity * _optionsPanMultiplier);
                    Vector3 fwd = transform.forward;
                    fwd.y = 0f;
                    fwd = fwd.sqrMagnitude > 1e-6f ? fwd.normalized : Vector3.forward;
                    Vector3 right = transform.right;
                    right.y = 0f;
                    right = right.sqrMagnitude > 1e-6f ? right.normalized : Vector3.right;

                    Vector3 worldMove = right * camRelative.x + fwd * camRelative.z;
                    _focusPoint += new Vector3(worldMove.x, 0f, worldMove.z);
                    _lastMousePos = Mouse.current.position.ReadValue();
                }
                else if (buttonReleased)
                    _lastMousePos = null;
            }
        }

        bool pointerOverUi = InputManager.Instance != null && InputManager.Instance.IsPointerOverUI();
        float scroll = Mouse.current != null ? Mouse.current.scroll.ReadValue().y / 120f : 0f;
        if (!pointerOverUi && Mathf.Abs(scroll) > 0.001f)
            _cameraHeight = Mathf.Clamp(_cameraHeight - scroll * zoomSpeed * _optionsZoomMultiplier, minHeight, maxHeight);
    }

    // The pitch follows the zoom level.
    private float PitchAngle => Mathf.Clamp(Mathf.Lerp(minPitchAngle, maxPitchAngle,
        Mathf.InverseLerp(minHeight, maxHeight, _cameraHeight)), 10f, 85f);

    /// <summary>The spot on the ground in the middle of the view. The camera stands behind it, above FocusPoint.</summary>
    public Vector3 ViewCenter => _focusPoint + ViewOffset();

    private Vector3 ViewOffset()
    {
        PlanetGenerator planet = GameManager.Instance != null ? GameManager.Instance.GetCurrentPlanetGenerator() : null;
        float ground = planet != null ? planet.SeaLevelWorldY : 0f;
        Vector3 forward = Quaternion.Euler(0f, transform.eulerAngles.y, 0f) * Vector3.forward;
        return forward * (Mathf.Max(0f, _cameraHeight - ground) / Mathf.Tan(PitchAngle * Mathf.Deg2Rad));
    }

    /// <summary>Moves the camera so that a spot on the ground lies in the middle of the view.</summary>
    public void LookAtWorldPoint(Vector3 worldPoint)
    {
        _focusPoint = new Vector3(worldPoint.x, 0f, worldPoint.z) - ViewOffset();
        ApplyWrap();
        UpdateCameraPosition();
    }

    void UpdateCameraPosition()
    {
        // Only update height (zoom) and pitch (look up/down), not yaw or orbit
        float pitchAngle = PitchAngle;
        Vector3 euler = transform.eulerAngles;
        euler.x = pitchAngle;
        transform.eulerAngles = euler;
        Vector3 pos = transform.position;
        pos.x = _focusPoint.x;
        pos.y = _cameraHeight;
        pos.z = _focusPoint.z;
        transform.position = pos;
    }

    void LateUpdate()
    {
        // Camera panning stays available after a match concludes so the final map can be reviewed.
        var mode = GameInteractionStateService.GetOrCreate().Mode;
        if (mode != GameInteractionMode.Campaign && mode != GameInteractionMode.MatchConcluded)
            return;
        ApplyMapScale();
        int planet = GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : 0;
        if (planet != _openedPlanet)
        {
            _openedPlanet = planet;
            ResetHeight();
        }
        HandleInput();
        ApplyWrap();
        UpdateCameraPosition();
    }

    void ApplyWrap()
    {
        if (!wrapEnabled) return;
        
        // Get map width from chunk manager (preferred) or flat map (fallback)
        float mapWidth = 0f;
        float mapHeight = 0f;
        bool isBuilt = false;
        
        if (chunkManager != null && chunkManager.IsBuilt)
        {
            mapWidth = chunkManager.MapWidth;
            mapHeight = chunkManager.MapHeight;
            isBuilt = true;
        }
        // FlatMapTextureRenderer fallback removed - HexMapChunkManager is now the sole renderer
        
        if (!isBuilt || mapWidth <= 0.0001f) return;

        // Horizontal wrapping (X axis - infinite scroll)
        var local = chunkManager.transform.InverseTransformPoint(_focusPoint);
        local.x = Mathf.Repeat(local.x + mapWidth * 0.5f, mapWidth) - mapWidth * 0.5f;
        
        // Vertical clamping (Z axis - no wrap, just clamp to map bounds)
        if (mapHeight > 0.0001f)
        {
            float halfH = mapHeight * 0.5f;
            // The middle of the view stays on the map. Padding by zoom level keeps most of what lies past the edge out of sight.
            float ahead = chunkManager.transform.InverseTransformVector(ViewOffset()).z;
            float viewPadding = Mathf.Min(halfH, _cameraHeight * 0.12f);
            local.z = Mathf.Clamp(local.z + ahead, -halfH + viewPadding, halfH - viewPadding) - ahead;
        }
        _focusPoint = chunkManager.transform.TransformPoint(local);
    }

    // Globe/skybox features removed

    public void ZoomBy(float delta)
    {
        _cameraHeight = Mathf.Clamp(_cameraHeight + delta, minHeight, maxHeight);
    }

    public void JumpToWorldPoint(Vector3 worldPoint)
    {
        _focusPoint = new Vector3(worldPoint.x, 0f, worldPoint.z);
        UpdateCameraPosition();
    }
}
