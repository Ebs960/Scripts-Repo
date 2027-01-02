using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;

/// <summary>
/// The minimap of the current planet.
/// - MinimapPainter draws the ground once while the game loads. Exploration, territory and map modes sit on a second
///   layer that only repaints the tiles that changed. Cities, units and the camera view are drawn on top.
/// - Click or drag moves the camera there. Scroll wheel and buttons zoom. At 1x the whole world stays put, closer in the
///   map follows the camera.
/// </summary>
public class MinimapUI : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IDragHandler, IScrollHandler, IPointerClickHandler
{
    [Header("UI References")]
    [Tooltip("RawImage used to display the generated minimap texture")]
    public RawImage minimapImage;
    [Tooltip("Dropdown to choose which occupancy layer the minimap displays")]
    public TMP_Dropdown layerDropdown;
    [Tooltip("Optional container for the minimap – used for scaling")]
    public RectTransform minimapContainer;
    [SerializeField] private RectTransform styledPanel;
    [SerializeField] private CanvasGroup styledPanelGroup;
    [SerializeField] private Button styledZoomIn;
    [SerializeField] private Button styledZoomOut;
    [SerializeField] private Button resetZoomButton;
    [SerializeField] private TMP_Dropdown mapModeDropdown;
    [Tooltip("Clickable zoom-in region (RectTransform). This replaces legacy Button wiring.")]
    public RectTransform zoomInHitArea;
    [Tooltip("Clickable zoom-out region (RectTransform). This replaces legacy Button wiring.")]
    public RectTransform zoomOutHitArea;
    [Tooltip("Optional text display showing the planet and the current zoom level")]
    public TextMeshProUGUI zoomLevelText;
    [Tooltip("Old position dot. Hidden: the camera view is outlined on the map instead.")]
    public RectTransform positionIndicator;

    [Header("Minimap Settings")]
    [Tooltip("Width of the minimap picture in pixels. The height follows the shape of the map.")]
    [SerializeField, Range(512, 2048)] private int pictureWidth = 1024;
    [SerializeField] private float maxZoom = 4f;
    [SerializeField] private float minZoom = 1f;
    [SerializeField] private float defaultZoom = 1f;
    [SerializeField] private float zoomSpeed = 1f;
    [SerializeField] private float buttonZoomStep = 0.5f;

    [Header("Exploration")]
    [Tooltip("How dark land you have never seen is. 1 hides it completely.")]
    [SerializeField, Range(0f, 1f)] private float unexploredDarkness = 0.6f;
    [Tooltip("How dark explored land is while nobody is watching it.")]
    [SerializeField, Range(0f, 1f)] private float unwatchedDarkness = 0.18f;

    private const float MarkerInterval = 0.25f, OverlayInterval = 0.15f, MapModeInterval = 2f;

    private readonly Dictionary<int, Texture2D> _pictures = new();
    private Texture2D _overlayTexture;
    private RawImage _overlayImage;
    private MinimapMarkers _markers;
    private MinimapPainter _painter;
    private int _painterPlanet = -1;
    private Color32[] _overlayPixels;
    private MinimapPainter.TileState[] _states;
    private readonly HashSet<int> _changedTiles = new();
    private readonly HashSet<int> _repaintTiles = new();
    private readonly HashSet<int> _markedTiles = new();
    private bool _overlayStale;
    private float _nextOverlay, _nextMarkers, _nextMapMode;
    private TileSystem _tiles;
    private CampaignMapModeController _mapModes;
    private Coroutine _painting;

    private float _currentZoom = 1f;
    private Vector2 _windowCenter = new Vector2(0.5f, 0.5f);
    private bool _pressed;
    private GameManager _gameManager;
    private bool _minimapsPreGenerated = false;
    private TileLayer currentMinimapLayer = TileLayer.Surface;
    private readonly List<TileLayer> layerDropdownMapping = new();
    private LoadingPanelController _loadingPanel;
    private PlanetaryCameraManager _cachedCameraManager;
    private HexMapChunkManager _cachedChunkManager;
    [SerializeField] private Camera uiCamera; // leave null for Screen Space - Overlay
    private bool isSubscribedToWorldView;
    private bool suppressLayerDropdownCallback;

    // Public property for GameManager to check
    public bool MinimapsPreGenerated => _minimapsPreGenerated;
    // Backward compatibility: external code can still query this; always true
    public bool PreGenerateAll => true;

    /// <summary>The painted ground of a planet, or null while it has none.</summary>
    public Texture GetPlanetMinimapTexture(int planetIndex) => _pictures.TryGetValue(planetIndex, out var picture) ? picture : null;

    void Awake()
    {
        ConfigureCampaignMapPanel();
        BiomeColorHelper.ClearCache();
        _gameManager = GameManager.Instance;
        _loadingPanel = FindAnyObjectByType<LoadingPanelController>();
        _cachedCameraManager = FindAnyObjectByType<PlanetaryCameraManager>();
        if (positionIndicator != null) positionIndicator.gameObject.SetActive(false);
        BuildLayers();
        // Hidden while loading. The object itself stays active for coroutines and so GameManager can find it.
        RefreshUIVisibility();
    }

    public RectTransform Panel => styledPanelGroup != null ? styledPanelGroup.transform as RectTransform : null;
    public TMP_Dropdown ModeDropdown => mapModeDropdown;

    private void BuildLayers()
    {
        if (minimapImage == null || _markers != null) return;
        if (minimapImage.GetComponent<RectMask2D>() == null) minimapImage.gameObject.AddComponent<RectMask2D>();
        T Layer<T>(string layerName) where T : Graphic
        {
            var layer = new GameObject(layerName, typeof(RectTransform)).AddComponent<T>();
            var rect = layer.rectTransform;
            rect.SetParent(minimapImage.transform, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            layer.raycastTarget = false;
            return layer;
        }
        _overlayImage = Layer<RawImage>("Territory and Exploration");
        _overlayImage.enabled = false;
        _markers = Layer<MinimapMarkers>("Markers");
    }

    /// <summary>
    /// Hide the visual UI elements while keeping the GameObject active for coroutines
    /// </summary>
    private void HideUIElements()
    {
        if (styledPanelGroup != null)
        {
            if (mapModeDropdown != null) mapModeDropdown.Hide();
            if (layerDropdown != null) layerDropdown.Hide();
            styledPanelGroup.alpha = 0f;
            styledPanelGroup.interactable = false;
            styledPanelGroup.blocksRaycasts = false;
        }
        // Instead of deactivating GameObjects, make them invisible but keep them active
        // This ensures the MinimapUI component remains discoverable by GameManager
        if (minimapImage != null) 
        {
            minimapImage.color = new Color(1, 1, 1, 0); // Transparent
            minimapImage.raycastTarget = false; // Disable interaction
        }
        if (zoomInHitArea != null) 
        {
            var canvasGroup = zoomInHitArea.GetComponent<CanvasGroup>();
            if (canvasGroup == null) canvasGroup = zoomInHitArea.gameObject.AddComponent<CanvasGroup>();
            canvasGroup.alpha = 0;
            canvasGroup.interactable = false;
            canvasGroup.blocksRaycasts = false;
        }
        if (zoomOutHitArea != null) 
        {
            var canvasGroup = zoomOutHitArea.GetComponent<CanvasGroup>();
            if (canvasGroup == null) canvasGroup = zoomOutHitArea.gameObject.AddComponent<CanvasGroup>();
            canvasGroup.alpha = 0;
            canvasGroup.interactable = false;
            canvasGroup.blocksRaycasts = false;
        }
        if (zoomLevelText != null) 
        {
            var canvasGroup = zoomLevelText.GetComponent<CanvasGroup>();
            if (canvasGroup == null) canvasGroup = zoomLevelText.gameObject.AddComponent<CanvasGroup>();
            canvasGroup.alpha = 0;
            canvasGroup.interactable = false;
            canvasGroup.blocksRaycasts = false;
        }
    }

    /// <summary>
    /// Show the visual UI elements
    /// </summary>
    private void ShowUIElements()
    {
        if (styledPanelGroup != null)
        {
            styledPanelGroup.alpha = 1f;
            styledPanelGroup.interactable = true;
            styledPanelGroup.blocksRaycasts = true;
        }
        // Restore visibility and interaction for UI elements
        if (minimapImage != null) 
        {
            minimapImage.color = Color.white; // Visible
            minimapImage.raycastTarget = true; // Enable interaction
        }
        if (zoomInHitArea != null) 
        {
            var canvasGroup = zoomInHitArea.GetComponent<CanvasGroup>();
            if (canvasGroup != null)
            {
                canvasGroup.alpha = 1;
                canvasGroup.interactable = true;
                canvasGroup.blocksRaycasts = true;
            }
        }
        if (zoomOutHitArea != null) 
        {
            var canvasGroup = zoomOutHitArea.GetComponent<CanvasGroup>();
            if (canvasGroup != null)
            {
                canvasGroup.alpha = 1;
                canvasGroup.interactable = true;
                canvasGroup.blocksRaycasts = true;
            }
        }
        if (zoomLevelText != null) 
        {
            var canvasGroup = zoomLevelText.GetComponent<CanvasGroup>();
            if (canvasGroup != null)
            {
                canvasGroup.alpha = 1;
                canvasGroup.interactable = true;
                canvasGroup.blocksRaycasts = true;
            }
        }
    }

    private void ConfigureCampaignMapPanel()
    {
        if (styledZoomIn != null) styledZoomIn.onClick.AddListener(ZoomIn);
        if (styledZoomOut != null) styledZoomOut.onClick.AddListener(ZoomOut);
        if (resetZoomButton != null) resetZoomButton.onClick.AddListener(ResetZoom);
        FitCampaignMapPanel();
    }

    private void FitCampaignMapPanel()
    {
        if (styledPanel == null || !(transform is RectTransform canvasRect) || canvasRect.rect.width <= 0f) return;
        float scale = Mathf.Clamp(Mathf.Min(canvasRect.rect.width / 1366f, canvasRect.rect.height / 768f), .55f, 1.15f);
        styledPanel.localScale = new Vector3(scale, scale, 1f);
    }


    private bool CanDisplayUIElements()
    {
        return _minimapsPreGenerated && !_suppressedByUi && !IsLoadingActive();
    }

    private bool _suppressedByUi;

    /// <summary>Hides the minimap visuals while another interface owns the screen, without deactivating this object.</summary>
    public void SetSuppressedByUI(bool suppressed)
    {
        if (_suppressedByUi == suppressed) return;
        _suppressedByUi = suppressed;
        RefreshUIVisibility();
    }

    private void RefreshUIVisibility()
    {
        if (CanDisplayUIElements())
            ShowUIElements();
        else
            HideUIElements();
    }

    public void HideVisualsForBlockingUI()
    {
        HideUIElements();
    }

    public void ShowVisualsAfterBlockingUI()
    {
        RefreshUIVisibility();
    }

    void Update()
    {
        if (!CanDisplayUIElements() || _painter == null) return;
        MoveWindow(false);
        UpdateView();
        float now = Time.unscaledTime;
        if (_mapModes != null && _mapModes.CurrentMode != CampaignMapMode.Normal && now >= _nextMapMode) _overlayStale = true;
        if (now >= _nextOverlay && (_overlayStale || _changedTiles.Count > 0)) UpdateOverlay();
        if (now >= _nextMarkers) UpdateMarkers();
    }

    private void OnEnable()
    {
        // Subscribe to game completion event instead of individual planet events
        _gameManager = GameManager.Instance ?? _gameManager;
        if (_gameManager != null)
        {
            _gameManager.OnGameStarted -= HandleGameStarted;
            _gameManager.OnGameStarted += HandleGameStarted;

            // Auto-update minimap when the active planet changes
            _gameManager.OnPlanetReady -= HandlePlanetSwitched;
            _gameManager.OnPlanetReady += HandlePlanetSwitched;
        }

        SubscribeWorldViewContext();
    }

    private void OnDisable()
    {
        if (_gameManager != null)
        {
            _gameManager.OnGameStarted -= HandleGameStarted;
            _gameManager.OnPlanetReady -= HandlePlanetSwitched;
        }

        _painting = null;
        _pressed = false;
        BindTiles(null);
        UnsubscribeWorldViewContext();
    }

    private void OnDestroy()
    {
        ForgetPictures();
        if (_overlayTexture != null) Destroy(_overlayTexture);
    }

    /// <summary>Called when a planet becomes the active planet (including switches).</summary>
    private void HandlePlanetSwitched(int planetIndex)
    {
        // During loading PreGenerateAllMinimaps does the work.
        if (!gameObject.activeInHierarchy || _gameManager == null || !_minimapsPreGenerated) return;
        ShowMinimapForPlanet(GetViewedPlanetIndex());
    }

    /// <summary>Called when the game has finished startup.</summary>
    private void HandleGameStarted()
    {
        _gameManager = GameManager.Instance ?? _gameManager;
        _loadingPanel = LoadingPanelController.Instance ?? _loadingPanel;
        if (!_minimapsPreGenerated)
        {
            StartCoroutine(PreGenerateAllMinimaps());
            return;
        }
        SyncMinimapLayerFromWorldView();
        ShowMinimapForPlanet(GetViewedPlanetIndex());
        BuildLayerDropdown();
        RefreshUIVisibility();
    }

    protected void OnRectTransformDimensionsChange()
    {
        FitCampaignMapPanel();
    }

    /// <summary>Trigger minimap pre-generation (called by GameManager when planets are ready).</summary>
    public void StartMinimapGeneration()
    {
        if (!gameObject.activeSelf) gameObject.SetActive(true);
        StartCoroutine(PreGenerateAllMinimaps());
    }

    /// <summary>Paints the current planet. The others are painted when the player first switches to them.</summary>
    public IEnumerator PreGenerateAllMinimaps()
    {
        if (_minimapsPreGenerated) yield break;
        RefreshUIVisibility();
        ForgetPictures();
        SyncMinimapLayerFromWorldView();
        int planetIndex = GetViewedPlanetIndex();
        if (Planet(planetIndex) == null) yield break;
        if (_loadingPanel != null)
        {
            _loadingPanel.SetProgress(0.73f);
            _loadingPanel.SetStatus($"Drawing the map of {GetPlanetName(planetIndex)}...");
        }
        yield return PaintPlanet(planetIndex);
        _minimapsPreGenerated = true;

        if (LoadingPanelController.Instance != null) LoadingPanelController.Instance.OnMinimapGenerationComplete();
        BuildLayerDropdown();
        ShowMinimapForPlanet(planetIndex);
        RefreshUIVisibility();
    }

    private PlanetGenerator Planet(int planetIndex)
    {
        PlanetGenerator planet = _gameManager != null ? _gameManager.GetPlanetGenerator(planetIndex) ?? _gameManager.planetGenerator : null;
        return planet != null && planet.Grid != null && planet.Grid.IsBuilt ? planet : null;
    }

    private string GetPlanetName(int planetIndex)
    {
        var planetData = _gameManager?.GetPlanetData();
        if (planetData != null && planetData.TryGetValue(planetIndex, out var pd))
        {
            return pd.planetName;
        }
        var planetGen = _gameManager?.GetPlanetGenerator(planetIndex);
        if (planetGen != null)
        {
            return planetGen.name.Replace("_Generator", "").Replace("Planet_", "");
        }
        return "Planet";
    }

    private IEnumerator PaintPlanet(int planetIndex)
    {
        PlanetGenerator planet = Planet(planetIndex);
        if (planet == null) yield break;
        var painter = new MinimapPainter(planet.Grid, pictureWidth);
        var pixels = new Color32[painter.width * painter.height];
        foreach (float _ in painter.Paint(planet.GetHexTileData, currentMinimapLayer == TileLayer.Underwater, pixels)) yield return null;
        var picture = new Texture2D(painter.width, painter.height, TextureFormat.RGBA32, true)
        {
            name = "Minimap " + planetIndex, wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear, mipMapBias = -0.6f, hideFlags = HideFlags.DontSave
        };
        picture.SetPixels32(pixels);
        picture.Apply(true, true);
        if (_pictures.TryGetValue(planetIndex, out var old) && old != null) Destroy(old);
        _pictures[planetIndex] = picture;

        _painter = painter;
        _painterPlanet = planetIndex;
        _states = new MinimapPainter.TileState[planet.Grid.TileCount];
        _overlayPixels = new Color32[pixels.Length];
        if (_overlayTexture != null) Destroy(_overlayTexture);
        _overlayTexture = new Texture2D(painter.width, painter.height, TextureFormat.RGBA32, true)
        {
            name = "Minimap Overlay", wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear, mipMapBias = -0.6f, hideFlags = HideFlags.DontSave
        };
        _overlayStale = true;
    }

    private void ForgetPictures()
    {
        foreach (var picture in _pictures.Values) if (picture != null) Destroy(picture);
        _pictures.Clear();
        _painter = null;
        _painterPlanet = -1;
    }

    [ContextMenu("Clear Minimap Cache")]
    public void ClearMinimapCache()
    {
        ForgetPictures();
        if (_minimapsPreGenerated && isActiveAndEnabled) ShowMinimapForPlanet(GetViewedPlanetIndex());
    }

    /// <summary>
    /// Check if any loading panel is currently active
    /// </summary>
    private bool IsLoadingActive()
    {
        if (LoadingPanelController.Instance != null)
        {
            return LoadingPanelController.Instance.IsUiBlocked;
        }
        return false;
    }
    
    /// <summary>Public method to trigger deferred initialization (called by LoadingPanelController).</summary>
    public void TriggerDeferredInitialization()
    {
        RefreshUIVisibility();
        if (CanDisplayUIElements()) ShowMinimapForPlanet(GetViewedPlanetIndex());
    }

    private void BuildLayerDropdown()
    {
        if (layerDropdown == null) return;
        layerDropdownMapping.Clear();
        layerDropdown.ClearOptions();
        var opts = new System.Collections.Generic.List<TMP_Dropdown.OptionData>();

        var layerManager = GetActiveLayerManager();
        AddLayerOption(layerManager, GameManager.PlanetLayerType.Surface, "Surface", TileLayer.Surface, opts);
        AddLayerOption(layerManager, GameManager.PlanetLayerType.Underwater, "Underwater", TileLayer.Underwater, opts);
        AddLayerOption(layerManager, GameManager.PlanetLayerType.Atmosphere, "Atmosphere", TileLayer.Atmosphere, opts);
        AddLayerOption(layerManager, GameManager.PlanetLayerType.Orbit, "Orbit", TileLayer.Orbit, opts);

        if (opts.Count == 0)
        {
            layerDropdownMapping.Add(TileLayer.Surface);
            opts.Add(new TMP_Dropdown.OptionData("Surface"));
        }

        layerDropdown.AddOptions(opts);
        int selectedIndex = Mathf.Max(0, layerDropdownMapping.IndexOf(currentMinimapLayer));
        suppressLayerDropdownCallback = true;
        layerDropdown.SetValueWithoutNotify(selectedIndex);
        suppressLayerDropdownCallback = false;
        layerDropdown.onValueChanged.RemoveAllListeners();
        layerDropdown.onValueChanged.AddListener(OnLayerDropdownChanged);
        layerDropdown.RefreshShownValue();
    }

    private void OnLayerDropdownChanged(int idx)
    {
        if (suppressLayerDropdownCallback)
            return;

        if (idx < 0 || idx >= layerDropdownMapping.Count)
            return;

        currentMinimapLayer = layerDropdownMapping[idx];

        var layerManager = GetActiveLayerManager();
        if (layerManager != null)
            layerManager.SetOnlyLayerVisible(ToPlanetLayer(currentMinimapLayer));

        ForgetPictures();
        ShowMinimapForPlanet(GetViewedPlanetIndex());
    }

    private void AddLayerOption(LayerManager layerManager, GameManager.PlanetLayerType planetLayer, string label, TileLayer tileLayer, List<TMP_Dropdown.OptionData> options)
    {
        if (layerManager != null && !layerManager.IsLayerSupported(planetLayer))
            return;

        layerDropdownMapping.Add(tileLayer);
        options.Add(new TMP_Dropdown.OptionData(label));
    }

    private int GetViewedPlanetIndex()
    {
        var context = WorldViewContext.GetOrCreate().Current;
        if (context.PlanetIndex.HasValue)
            return context.PlanetIndex.Value;

        return _gameManager != null ? _gameManager.currentPlanetIndex : 0;
    }

    private void SyncMinimapLayerFromWorldView()
    {
        var context = WorldViewContext.GetOrCreate().Current;
        if (context.PlanetLayer.HasValue)
            currentMinimapLayer = ToTileLayer(context.PlanetLayer.Value);
    }

    private void SubscribeWorldViewContext()
    {
        if (isSubscribedToWorldView)
            return;

        var context = WorldViewContext.GetOrCreate();
        context.OnViewChanged += HandleWorldViewChanged;
        isSubscribedToWorldView = true;
    }

    private void UnsubscribeWorldViewContext()
    {
        if (!isSubscribedToWorldView)
            return;

        if (WorldViewContext.Instance != null)
            WorldViewContext.Instance.OnViewChanged -= HandleWorldViewChanged;

        isSubscribedToWorldView = false;
    }

    private void HandleWorldViewChanged(WorldViewState state)
    {
        if (!gameObject.activeInHierarchy)
            return;

        if (state.PlanetLayer.HasValue && currentMinimapLayer != ToTileLayer(state.PlanetLayer.Value))
        {
            // Only the seabed looks different from above.
            bool repaint = currentMinimapLayer == TileLayer.Underwater || state.PlanetLayer.Value == GameManager.PlanetLayerType.Underwater;
            currentMinimapLayer = ToTileLayer(state.PlanetLayer.Value);
            if (repaint) ForgetPictures();
        }

        BuildLayerDropdown();

        if (state.Mode == WorldViewMode.Planet && state.PlanetIndex.HasValue)
            ShowMinimapForPlanet(state.PlanetIndex.Value);
    }

    private static TileLayer ToTileLayer(GameManager.PlanetLayerType layer)
    {
        return layer switch
        {
            GameManager.PlanetLayerType.Underwater => TileLayer.Underwater,
            GameManager.PlanetLayerType.Atmosphere => TileLayer.Atmosphere,
            GameManager.PlanetLayerType.Orbit => TileLayer.Orbit,
            _ => TileLayer.Surface,
        };
    }

    private static GameManager.PlanetLayerType ToPlanetLayer(TileLayer layer)
    {
        return layer switch
        {
            TileLayer.Underwater => GameManager.PlanetLayerType.Underwater,
            TileLayer.Atmosphere => GameManager.PlanetLayerType.Atmosphere,
            TileLayer.Orbit => GameManager.PlanetLayerType.Orbit,
            _ => GameManager.PlanetLayerType.Surface,
        };
    }

    private LayerManager GetActiveLayerManager()
    {
        var generator = _gameManager != null
            ? _gameManager.GetCurrentPlanetGenerator()
            : FindAnyObjectByType<PlanetGenerator>();

        if (generator == null)
            return FindAnyObjectByType<LayerManager>();

        var layerManager = generator.GetComponent<LayerManager>();
        return layerManager != null ? layerManager : FindAnyObjectByType<LayerManager>();
    }

    private void ShowMinimapForPlanet(int planetIndex)
    {
        if (minimapImage == null || !isActiveAndEnabled) return;
        if (_painterPlanet != planetIndex || _painter == null || !_pictures.ContainsKey(planetIndex))
        {
            if (_painting != null) StopCoroutine(_painting);
            _painting = StartCoroutine(PaintAndShow(planetIndex));
            return;
        }
        minimapImage.texture = _pictures[planetIndex];
        _overlayImage.texture = _overlayTexture;
        _overlayImage.enabled = true;
        BindTiles(TileSystem.GetForPlanet(planetIndex));
        ResetZoom();
        MoveWindow(true);
        UpdateOverlay();
        UpdateMarkers();
    }

    private IEnumerator PaintAndShow(int planetIndex)
    {
        yield return PaintPlanet(planetIndex);
        _painting = null;
        if (_painterPlanet == planetIndex) ShowMinimapForPlanet(planetIndex);
    }

    // ---------------------------------------------------------------- territory and exploration

    private void BindTiles(TileSystem tiles)
    {
        if (_tiles != null)
        {
            _tiles.OnTileOwnerChanged -= HandleOwnerChanged;
            _tiles.OnFogChanged -= HandleFogChanged;
            _tiles.OnMergedFogRebuilt -= HandleEverythingChanged;
        }
        if (_mapModes != null)
        {
            _mapModes.MapModeChanged -= HandleMapModeChanged;
            _mapModes.LegendChanged -= HandleEverythingChanged;
        }
        _tiles = tiles;
        _mapModes = tiles != null ? CampaignMapModeController.Instance : null;
        if (_tiles != null)
        {
            _tiles.OnTileOwnerChanged += HandleOwnerChanged;
            _tiles.OnFogChanged += HandleFogChanged;
            _tiles.OnMergedFogRebuilt += HandleEverythingChanged;
        }
        if (_mapModes != null)
        {
            _mapModes.MapModeChanged += HandleMapModeChanged;
            _mapModes.LegendChanged += HandleEverythingChanged;
        }
        _overlayStale = true;
    }

    private void HandleOwnerChanged(int tile, int oldOwner, int newOwner) => _changedTiles.Add(tile);
    private void HandleFogChanged(int civ, List<int> tiles)
    {
        if (civ == _tiles.localPlayerCivId || _tiles.alliedCivs.Contains(civ)) _changedTiles.UnionWith(tiles);
    }
    private void HandleEverythingChanged() => _overlayStale = true;
    private void HandleMapModeChanged(CampaignMapMode mode) => _overlayStale = true;

    private void UpdateOverlay()
    {
        _nextOverlay = Time.unscaledTime + OverlayInterval;
        _nextMapMode = Time.unscaledTime + MapModeInterval;
        if (_tiles == null || !_tiles.IsReady() || _painter == null || _overlayTexture == null) return;
        byte[] fog = _tiles.enableFogOfWar ? _tiles.GetMergedFogArray() : null;
        var grid = Planet(_painterPlanet)?.Grid;
        if (grid == null || grid.TileCount != _states.Length) return;
        if (_overlayStale)
        {
            for (int i = 0; i < _states.Length; i++) _states[i] = Look(i, fog);
            _painter.PaintOverlay(_states, _overlayPixels);
        }
        else
        {
            _repaintTiles.Clear();
            foreach (int tile in _changedTiles)
            {
                if (tile < 0 || tile >= _states.Length) continue;
                _states[tile] = Look(tile, fog);
                _repaintTiles.Add(tile);
                foreach (int n in grid.neighbors[tile]) _repaintTiles.Add(n);
            }
            _painter.PaintOverlay(_states, _overlayPixels, _repaintTiles);
        }
        _overlayStale = false;
        _changedTiles.Clear();
        _overlayTexture.SetPixels32(_overlayPixels);
        _overlayTexture.Apply(true);
    }

    private MinimapPainter.TileState Look(int tile, byte[] fog)
    {
        int seen = fog != null && tile < fog.Length ? fog[tile] : 2;
        var state = new MinimapPainter.TileState
        {
            group = -1,
            veil = seen == 0 ? unexploredDarkness : seen == 1 ? unwatchedDarkness : 0f
        };
        if (seen == 0) return state;
        if (_mapModes != null && _mapModes.CurrentMode != CampaignMapMode.Normal && _mapModes.ActivePlanetIndex == _painterPlanet)
        {
            MapModeTileVisual visual = _mapModes.GetTileVisual(tile);
            if (visual.Strength <= 0f) return state;
            Color tint = visual.Color;
            tint.a = 0.72f * Mathf.Clamp01(visual.Strength);
            state.color = tint;
            state.group = visual.CategoryId;
            return state;
        }
        int owner = _tiles.GetOwner(tile);
        if (owner < 0) return state;
        Color color = OwnerColor(owner);
        color.a = 0.34f;
        state.color = color;
        state.group = owner;
        return state;
    }

    private Color OwnerColor(int slot)
    {
        Color[] colors = _tiles != null ? _tiles.GetOwnerColors() : null;
        return colors != null && slot >= 0 && slot < colors.Length ? colors[slot] : Color.white;
    }

    // ---------------------------------------------------------------- cities, units and the camera view

    private void UpdateMarkers()
    {
        _nextMarkers = Time.unscaledTime + MarkerInterval;
        PlanetGenerator planet = Planet(_painterPlanet);
        var civs = CivilizationManager.Instance != null ? CivilizationManager.Instance.GetAllCivs() : null;
        if (_markers == null || planet == null || civs == null) return;
        HexGrid grid = planet.Grid;
        byte[] fog = _tiles != null && _tiles.enableFogOfWar ? _tiles.GetMergedFogArray() : null;
        int Seen(int tile) => fog != null && tile < fog.Length ? fog[tile] : 2;
        Civilization player = CivilizationManager.Instance.playerCiv;
        var selection = UnitSelectionManager.Instance;
        BaseUnit selectedUnit = selection != null ? selection.GetSelectedUnit() : null;
        Band selectedBand = selection != null ? selection.GetSelectedBand() : null;
        _markers.markers.Clear();
        _markedTiles.Clear();

        void Mark(int tile, int planetIndex, MinimapMarkers.Shape shape, Civilization civ, int neededSight, bool selected)
        {
            if (planetIndex != _painterPlanet || tile < 0 || tile >= grid.TileCount || civ != player && Seen(tile) < neededSight) return;
            // One marker per tile. The selected unit comes first.
            if (!_markedTiles.Add(tile)) return;
            Vector3 at = grid.tileCenters[tile];
            _markers.markers.Add(new MinimapMarkers.Marker
            {
                at = new Vector2(at.x / grid.HorizontalPeriod + 0.5f, at.z / grid.MapHeight + 0.5f),
                shape = shape, color = OwnerColor(civ.MapActorSlot), selected = selected,
                rim = civ == player ? new Color32(255, 255, 255, 255) : new Color32(38, 42, 54, 255)
            });
        }

        // Cities stay on the map once found. Units only show while somebody sees them.
        foreach (var civ in civs)
            if (civ != null)
                foreach (var city in civ.cities)
                    if (city != null) Mark(city.centerTileIndex, city.planetIndex, city.isCapital ? MinimapMarkers.Shape.Capital : MinimapMarkers.Shape.City, civ, 1, false);
        foreach (var civ in civs)
        {
            if (civ == null) continue;
            foreach (var band in civ.bands)
                if (band != null) Mark(band.CurrentTileIndex, band.PlanetIndex, MinimapMarkers.Shape.Band, civ, 2, band == selectedBand);
        }
        if (selectedUnit != null && player != null && IsOwnUnit(player, selectedUnit))
            Mark(selectedUnit.currentTileIndex, selectedUnit.planetIndex, MinimapMarkers.Shape.Unit, player, 2, true);
        foreach (var civ in civs)
        {
            if (civ == null) continue;
            foreach (var unit in civ.combatUnits) if (unit != null) Mark(unit.currentTileIndex, unit.planetIndex, MinimapMarkers.Shape.Unit, civ, 2, false);
            foreach (var unit in civ.workerUnits) if (unit != null) Mark(unit.currentTileIndex, unit.planetIndex, MinimapMarkers.Shape.Unit, civ, 2, false);
        }
        _markers.SetVerticesDirty();
    }

    private static bool IsOwnUnit(Civilization civ, BaseUnit unit) =>
        unit is CombatUnit combat && civ.combatUnits.Contains(combat) || unit is WorkerUnit worker && civ.workerUnits.Contains(worker);

    /// <summary>Outlines the ground that the main camera shows.</summary>
    private void UpdateView()
    {
        var camera = Camera.main;
        PlanetGenerator planet = Planet(_painterPlanet);
        if (_markers == null || camera == null || planet == null || !TryGetCameraSpot(planet, out Vector2 spot)) return;
        HexGrid grid = planet.Grid;
        Transform frame = MapFrame(planet);
        float ground = planet.SeaLevelWorldY + 1f;
        bool changed = !_markers.showView;
        for (int i = 0; i < 4; i++)
        {
            Ray ray = camera.ViewportPointToRay(new Vector3(i == 0 || i == 3 ? 0f : 1f, i < 2 ? 0f : 1f, 0f));
            // A view over the horizon ends somewhere in the distance.
            float down = Mathf.Min(ray.direction.y, -0.12f);
            Vector3 point = ray.origin + ray.direction * Mathf.Max(0f, (ground - ray.origin.y) / down);
            point = frame.InverseTransformPoint(point);
            var at = new Vector2(point.x / grid.HorizontalPeriod + 0.5f, point.z / grid.MapHeight + 0.5f);
            at.x += Mathf.Round(spot.x - at.x);
            changed |= (at - _markers.view[i]).sqrMagnitude > 1e-9f;
            _markers.view[i] = at;
        }
        _markers.showView = true;
        if (changed) _markers.SetVerticesDirty();
    }

    /// <summary>Where the camera looks, as a map position from 0 to 1.</summary>
    private bool TryGetCameraSpot(PlanetGenerator planet, out Vector2 spot)
    {
        spot = default;
        if (_cachedCameraManager == null) _cachedCameraManager = FindAnyObjectByType<PlanetaryCameraManager>();
        if (_cachedCameraManager == null) return false;
        Vector3 local = MapFrame(planet).InverseTransformPoint(_cachedCameraManager.ViewCenter);
        spot = new Vector2(Mathf.Repeat(local.x / planet.Grid.HorizontalPeriod + 0.5f, 1f), Mathf.Clamp01(local.z / planet.Grid.MapHeight + 0.5f));
        return true;
    }

    private Transform MapFrame(PlanetGenerator planet)
    {
        if (!_cachedChunkManager || _cachedChunkManager.PlanetGenerator != planet)
            _cachedChunkManager = TileSystem.GetForPlanet(planet.planetIndex)?.ResolveTerrainRenderer();
        return _cachedChunkManager ? _cachedChunkManager.transform : planet.transform;
    }

    // ---------------------------------------------------------------- moving the camera

    public void OnPointerDown(PointerEventData eventData)
    {
        if (!InputManager.CampaignInputAllowed) { eventData.Use(); return; }
        if (eventData.button != PointerEventData.InputButton.Left || !IsPointerOnMinimapImage(eventData)) return;
        _pressed = true;
        eventData.Use();
        GoTo(eventData);
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (!_pressed) return;
        eventData.Use();
        if (InputManager.CampaignInputAllowed) GoTo(eventData);
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (!_pressed) return;
        _pressed = false;
        eventData.Use();
    }

    private void GoTo(PointerEventData eventData)
    {
        PlanetGenerator planet = Planet(_painterPlanet);
        if (planet == null || minimapImage == null || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                minimapImage.rectTransform, eventData.position, eventData.pressEventCamera, out var local)) return;
        if (_cachedCameraManager == null) _cachedCameraManager = FindAnyObjectByType<PlanetaryCameraManager>();
        if (_cachedCameraManager == null) return;
        Vector2 at = MapPosition(local, minimapImage.rectTransform.rect, minimapImage.uvRect);
        HexGrid grid = planet.Grid;
        Transform frame = MapFrame(planet);
        var target = new Vector3((at.x - 0.5f) * grid.HorizontalPeriod, 0f, (at.y - 0.5f) * grid.MapHeight);
        // Take the short way round the world.
        float current = frame.InverseTransformPoint(_cachedCameraManager.ViewCenter).x;
        target.x += Mathf.Round((current - target.x) / grid.HorizontalPeriod) * grid.HorizontalPeriod;
        _cachedCameraManager.LookAtWorldPoint(frame.TransformPoint(target));
    }

    /// <summary>Map position under a point of the minimap. The point is relative to the pivot of the image, wherever that is.</summary>
    public static Vector2 MapPosition(Vector2 local, Rect image, Rect window)
    {
        float x = Mathf.Clamp01((local.x - image.xMin) / image.width), y = Mathf.Clamp01((local.y - image.yMin) / image.height);
        return new Vector2(window.x + x * window.width, window.y + y * window.height);
    }

    public void OnScroll(PointerEventData eventData)
    {
        if (!InputManager.CampaignInputAllowed) { eventData.Use(); return; }
        if (!IsPointerOnMinimapImage(eventData)) return;
        eventData.Use();
        if (!Mathf.Approximately(eventData.scrollDelta.y, 0f)) SetZoom(_currentZoom + Mathf.Sign(eventData.scrollDelta.y) * zoomSpeed);
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData == null) return;
        if (!InputManager.CampaignInputAllowed) { eventData.Use(); return; }
        if (TryHandleZoomHitAreaClick(eventData)) eventData.Use();
    }

    private bool IsPointerOnMinimapImage(PointerEventData eventData)
    {
        if (minimapImage == null) return false;

        GameObject currentTarget = eventData.pointerCurrentRaycast.gameObject;
        if (currentTarget != null && currentTarget.transform.IsChildOf(minimapImage.transform))
            return true;

        GameObject pressTarget = eventData.pointerPressRaycast.gameObject;
        if (pressTarget != null && pressTarget.transform.IsChildOf(minimapImage.transform))
            return true;

        return currentTarget == minimapImage.gameObject || pressTarget == minimapImage.gameObject;
    }

    private bool TryHandleZoomHitAreaClick(PointerEventData eventData)
    {
        if (!CanDisplayUIElements()) return false;

        if (styledZoomIn == null && IsPointerInsideRect(eventData, zoomInHitArea))
        {
            ZoomIn();
            return true;
        }

        if (styledZoomOut == null && IsPointerInsideRect(eventData, zoomOutHitArea))
        {
            ZoomOut();
            return true;
        }

        return false;
    }

    private bool IsPointerInsideRect(PointerEventData eventData, RectTransform rect)
    {
        if (eventData == null || rect == null) return false;
        var cam = eventData.pressEventCamera != null ? eventData.pressEventCamera : eventData.enterEventCamera;
        return RectTransformUtility.RectangleContainsScreenPoint(rect, eventData.position, cam);
    }

    // ---------------------------------------------------------------- zoom

    private void SetZoom(float zoom)
    {
        _currentZoom = Mathf.Clamp(zoom, Mathf.Max(1f, minZoom), Mathf.Max(1f, maxZoom));
        UpdateZoomLevelText();
        UpdateZoomButtonStates();
        MoveWindow(false);
    }

    /// <summary>At 1x the whole world is on display and never moves. Closer in, the map follows the camera.</summary>
    private void MoveWindow(bool atOnce)
    {
        if (minimapImage == null) return;
        float size = 1f / Mathf.Max(1f, _currentZoom);
        Vector2 target = new Vector2(0.5f, 0.5f);
        PlanetGenerator planet = Planet(_painterPlanet);
        if (size < 0.999f && planet != null && TryGetCameraSpot(planet, out Vector2 spot)) target = spot;
        // The map holds still under the pointer until the button is released.
        if (!_pressed)
        {
            float step = atOnce ? 1f : 1f - Mathf.Exp(-9f * Time.unscaledDeltaTime);
            float across = target.x - _windowCenter.x;
            across -= Mathf.Round(across);
            if (Mathf.Abs(across) + Mathf.Abs(target.y - _windowCenter.y) < 0.0005f) step = 1f;
            _windowCenter.x = Mathf.Repeat(_windowCenter.x + across * step, 1f);
            _windowCenter.y = Mathf.Lerp(_windowCenter.y, target.y, step);
        }
        var window = new Rect(size < 0.999f ? _windowCenter.x - size * 0.5f : 0f, Mathf.Clamp(_windowCenter.y - size * 0.5f, 0f, 1f - size), size, size);
        if (minimapImage.uvRect == window) return;
        minimapImage.uvRect = window;
        if (_overlayImage != null) _overlayImage.uvRect = window;
        if (_markers == null) return;
        _markers.window = window;
        _markers.SetVerticesDirty();
    }

    public void ZoomIn() => SetZoom(_currentZoom + buttonZoomStep);
    public void ZoomOut() => SetZoom(_currentZoom - buttonZoomStep);
    public void ResetZoom() => SetZoom(defaultZoom);

    private void UpdateZoomLevelText()
    {
        if (zoomLevelText == null) return;
        string planetName = GetPlanetName(_painterPlanet >= 0 ? _painterPlanet : GetViewedPlanetIndex());
        zoomLevelText.text = _currentZoom > 1.01f ? $"{planetName}  {_currentZoom:0.#}x" : planetName;
    }

    /// <summary>
    /// Update zoom button interactability based on current zoom level
    /// </summary>
    private void UpdateZoomButtonStates()
    {
        if (styledZoomIn != null) styledZoomIn.interactable = _currentZoom < maxZoom;
        if (styledZoomOut != null) styledZoomOut.interactable = _currentZoom > Mathf.Max(1f, minZoom);
        if (zoomInHitArea != null)
        {
            bool canZoomIn = _currentZoom < maxZoom;
            var cg = zoomInHitArea.GetComponent<CanvasGroup>();
            if (cg != null) cg.interactable = canZoomIn;
        }
        if (zoomOutHitArea != null)
        {
            bool canZoomOut = _currentZoom > Mathf.Max(1f, minZoom);
            var cg = zoomOutHitArea.GetComponent<CanvasGroup>();
            if (cg != null) cg.interactable = canZoomOut;
        }
    }
}
