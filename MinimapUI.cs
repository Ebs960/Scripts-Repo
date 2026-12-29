using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;

/// <summary>
/// Runtime minimap for multi-planet support.
/// - Pre-generates all planet minimaps during game initialization.
/// - Shows loading progress via LoadingPanelController.
/// - Switch between planets instantly via dropdown.
/// - Scroll wheel or buttons to zoom; click to move the camera to that spot.
/// - TextMeshPro support for dropdown and zoom level display.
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
    [Tooltip("Optional text display showing current zoom level")]
    public TextMeshProUGUI zoomLevelText;
    [Tooltip("Position indicator (shows where camera is looking on minimap)")]
    public RectTransform positionIndicator;

    [Header("Minimap Settings")]
    [Tooltip("Resolution for minimap texture. Higher = better quality but more memory. Recommended: 1024x512 to 4096x2048")]
    [SerializeField] private Vector2Int minimapResolution = new Vector2Int(1024, 512);
    
    [Tooltip("Number of rows to process per frame during LUT generation (higher = faster but more frame time)")]
    [SerializeField] private int lutRowsPerFrame = 50; // Process 50 rows per frame for smooth generation
    // Color source for minimap is intentionally fixed to default biome colors (BiomeColorHelper).
    // This field was removed to avoid multiple "color mode" knobs fighting each other.
    [SerializeField] private float maxZoom = 4f;
    [SerializeField] private float minZoom = 0.5f;
    [SerializeField] private float defaultZoom = 1.5f;
    [SerializeField] private float zoomSpeed = 1f;
    [SerializeField] private float buttonZoomStep = 0.5f;
    [SerializeField] private int baseTileOutlineWidthPixels = 4;

    // Pre-generation is always on.
    [Header("Atlas Settings")]
    [Tooltip("When enabled, build a per-tile color atlas (array) and use it as a fast lookup during minimap generation.")]
    [SerializeField] private bool useTileColorAtlas = true;
    [Tooltip("Optional compute shader to accelerate minimap generation on GPU (uses LUT + tile atlas texture).")]
    [SerializeField] private ComputeShader minimapComputeShader;
    [Tooltip("When true, require a compute shader for atlas-only generation; minimap is GPU-only.")]
    

    // Private fields
    // Planet minimap caches (moons are treated as separate planets)
    private readonly Dictionary<int, Texture> _minimapTextures = new();
    // Fast path: per-body (planet or moon) LUT cache mapping pixel -> tile index
    // Key: P{planetIndex}_M{0|1}_W{w}_H{h}
    private static readonly Dictionary<string, int[]> _bodyIndexLUT = new();
    // Optional per-body tile color atlas cache. Key format matches LUT keys but without resolution.
    private static readonly Dictionary<string, Color32[]> _tileAtlasCache = new();
    // GPU resources cache (per-resolution key)
    private static readonly Dictionary<string, ComputeBuffer> _lutComputeBufferCache = new();
    private static readonly Dictionary<string, RenderTexture> _gpuResultCache = new();
    private static readonly Dictionary<string, Texture2D> _gpuAtlasTextureCache = new();
    // Removed CPU pixel/texture caches (GPU-only path)
    private float _currentZoom = 1f;
    private Vector2 _panOffset = Vector2.zero; // For panning around the zoomed minimap
    private bool _isDragging = false;
    private Vector2 _lastDragPosition;
    private GameManager _gameManager;
    private bool _minimapsPreGenerated = false;
    private TileLayer currentMinimapLayer = TileLayer.Surface;
    private readonly List<TileLayer> layerDropdownMapping = new();
    private LoadingPanelController _loadingPanel;
    // Moons are separate planets now; no "onMoon" camera mode tracking.
    private PlanetaryCameraManager _cachedCameraManager; // Cached reference to avoid repeated FindAnyObjectByType calls
    private HexMapChunkManager _cachedChunkManager; // Cached reference
    private Vector3 _lastMinimapCamPos; // Track camera position to skip redundant indicator updates
    
    // UI mirroring cache
    [SerializeField] private Camera uiCamera; // leave null for Screen Space - Overlay
    private bool _isHorizontallyMirrored;
    private bool _isVerticallyMirrored;
    private bool isSubscribedToWorldView;
    private bool suppressLayerDropdownCallback;

    // Public property for GameManager to check
    public bool MinimapsPreGenerated => _minimapsPreGenerated;
    // Backward compatibility: external code can still query this; always true
    public bool PreGenerateAll => true;

    // Expose LUT + atlas (planet-only accessors for overlay system)
    public int[] GetPlanetLUT(int planetIndex, out int width, out int height)
    {
        width = minimapResolution.x; height = minimapResolution.y;
        string key = $"P{planetIndex}_M0_W{width}_H{height}";
        if (_bodyIndexLUT.TryGetValue(key, out var lut))
        {
            Debug.Log($"[MinimapUI] LUT cache hit for planet {planetIndex} key={key}");
            return lut;
        }
        // Attempt to build if planet exists
            var planetGenRef = _gameManager != null ? _gameManager.GetPlanetGenerator(planetIndex) : null;
        var grid = planetGenRef?.Grid;
        if (grid == null) return null;
        return EnsureIndexLUTForBody(planetIndex, false, grid, width, height);
    }

    public Color32[] GetTileAtlasColors(int planetIndex, bool isMoon)
    {
        return GetTileAtlasColors(planetIndex, isMoon, TileLayer.Surface);
    }

    // New overload: request atlas colors for a specific occupancy layer (Surface/Underwater/Atmosphere/Orbit)
    public Color32[] GetTileAtlasColors(int planetIndex, bool isMoon, TileLayer layer)
    {
        string key = $"P{planetIndex}_M{(isMoon?1:0)}_L{(int)layer}";
        if (_tileAtlasCache.TryGetValue(key, out var atlas)) return atlas;
        // Moons are treated as separate planets now; ignore isMoon and use the planet generator for the given index.
        PlanetGenerator planetGen = _gameManager != null ? _gameManager.GetPlanetGenerator(planetIndex) : null;
        HexGrid grid = planetGen?.Grid;
        if (grid == null) return null;
        Debug.Log($"[MinimapUI] Requesting tile atlas for planet {planetIndex} layer={layer} (tileCount={grid.TileCount})");
        return EnsureTileColorAtlas(planetIndex, isMoon, grid, layer);
    }

    public Texture GetPlanetMinimapTexture(int planetIndex)
    {
        _minimapTextures.TryGetValue(planetIndex, out var tex);
        return tex;
    }

    // Removed CPU helpers (UploadPixels, GetOrCreatePixelBuffer, CreateCpuTexture)

    // Build or fetch a LUT mapping each minimap pixel to a tile index for a specific body
    // PERFORMANCE: Now uses batched coroutine generation to avoid blocking
    private int[] EnsureIndexLUTForBody(int planetIndex, bool isMoon, HexGrid grid, int width, int height)
    {
        if (grid == null) return null;
        string key = $"P{planetIndex}_M{(isMoon ? 1 : 0)}_W{width}_H{height}";
        if (_bodyIndexLUT.TryGetValue(key, out var cached)) return cached;

        Debug.Log($"[MinimapUI] Starting LUT generation for planet {planetIndex} isMoon={isMoon} key={key} ({width}x{height})");
        // Start batched generation coroutine
        StartCoroutine(GenerateLUTBatched(planetIndex, isMoon, grid, width, height, key));
        
        // Return null for now - caller should wait for coroutine to complete
        // For immediate use, we'll need to wait for the coroutine
        return null;
    }
    
    // Batched LUT generation - processes rows per frame to avoid blocking
    private IEnumerator GenerateLUTBatched(int planetIndex, bool isMoon, HexGrid grid, int width, int height, string key)
    {
        Debug.Log($"[MinimapUI] GenerateLUTBatched begin for planet {planetIndex} key={key}");
        var lut = new int[width * height];
        float mapWidth = grid.MapWidth;
        float mapHeight = grid.MapHeight;

        // Process rows in batches to avoid blocking
        int rowsProcessed = 0;
        while (rowsProcessed < height)
        {
            int rowsThisFrame = Mathf.Min(lutRowsPerFrame, height - rowsProcessed);
            
            for (int y = rowsProcessed; y < rowsProcessed + rowsThisFrame; y++)
            {
                int yBase = y * width;
                float v = (y + 0.5f) / height;
                float worldZ = (v - 0.5f) * mapHeight;
                for (int x = 0; x < width; x++)
                {
                    float u = (x + 0.5f) / width;
                    float worldX = (u - 0.5f) * mapWidth;
                    int tileIndex = grid.GetTileAtPosition(new Vector3(worldX, 0f, worldZ));
                    lut[yBase + x] = tileIndex;
                }
            }
            
            rowsProcessed += rowsThisFrame;
            yield return null; // Yield after processing batch
        }

        _bodyIndexLUT[key] = lut;
        Debug.Log($"[MinimapUI] GenerateLUTBatched complete for planet {planetIndex} key={key}");
    }
    
    // Synchronous version for immediate use (fallback)
    private int[] EnsureIndexLUTForBodySync(int planetIndex, bool isMoon, HexGrid grid, int width, int height)
    {
        if (grid == null) return null;
        string key = $"P{planetIndex}_M{(isMoon ? 1 : 0)}_W{width}_H{height}";
        if (_bodyIndexLUT.TryGetValue(key, out var cached)) return cached;

        Debug.Log($"[MinimapUI] Synchronous LUT generation START for planet={planetIndex} key={key} ({width}x{height})");

        var lut = new int[width * height];
        float mapWidth = grid.MapWidth;
        float mapHeight = grid.MapHeight;

        // Process all rows (for immediate use cases)
        for (int y = 0; y < height; y++)
        {
            int yBase = y * width;
            float v = (y + 0.5f) / height;
            float worldZ = (v - 0.5f) * mapHeight;
            for (int x = 0; x < width; x++)
            {
                float u = (x + 0.5f) / width;
                float worldX = (u - 0.5f) * mapWidth;
                int tileIndex = grid.GetTileAtPosition(new Vector3(worldX, 0f, worldZ));
                lut[yBase + x] = tileIndex;
            }
        }

    _bodyIndexLUT[key] = lut;
    Debug.Log($"[MinimapUI] Synchronous LUT generation COMPLETE for planet={planetIndex} key={key}");
    return lut;
    }

    // Flip a Color32 pixel buffer vertically in-place (row swap) to convert from
    // bottom-left origin (Texture2D) to a top-left display orientation.
    private static void FlipPixelsVertically(Color32[] pixels, int width, int height)
    {
        if (pixels == null || pixels.Length != width * height) return;
        int half = height / 2;
        var rowBuffer = new Color32[width];
        for (int y = 0; y < half; y++)
        {
            int topRowStart = (height - 1 - y) * width;
            int bottomRowStart = y * width;

            // Swap rows using a small buffer
            System.Array.Copy(pixels, bottomRowStart, rowBuffer, 0, width);
            System.Array.Copy(pixels, topRowStart, pixels, bottomRowStart, width);
            System.Array.Copy(rowBuffer, 0, pixels, topRowStart, width);
        }
    }

    // Flip a Color32 pixel buffer horizontally in-place (column swap) to fix horizontal orientation
    private static void FlipPixelsHorizontally(Color32[] pixels, int width, int height)
    {
        if (pixels == null || pixels.Length != width * height) return;
        int half = width / 2;
        for (int y = 0; y < height; y++)
        {
            int rowStart = y * width;
            for (int x = 0; x < half; x++)
            {
                int leftIndex = rowStart + x;
                int rightIndex = rowStart + (width - 1 - x);
                
                // Swap pixels
                Color32 temp = pixels[leftIndex];
                pixels[leftIndex] = pixels[rightIndex];
                pixels[rightIndex] = temp;
            }
        }
    }

    // Cached tile data arrays to avoid repeated lookups
    private static readonly Dictionary<string, HexTileData[]> _cachedTileDataArrays = new();

    // Build or fetch a compact per-tile color atlas for a body (planet or moon).
    // PERFORMANCE: Pre-caches all tile data to avoid per-tile lookups
    // Atlas layout: square texture array flattened to Color32[] where index -> tileIndex mapping is stored in parallel by tile order.
    private Color32[] EnsureTileColorAtlas(int planetIndex, bool isMoon, HexGrid grid, TileLayer layer = TileLayer.Surface)
    {
        if (!useTileColorAtlas || grid == null) return null;
        string key = $"P{planetIndex}_M{(isMoon ? 1 : 0)}_L{(int)layer}";
        if (_tileAtlasCache.TryGetValue(key, out var cached))
        {
            Debug.Log($"[MinimapUI] Tile atlas cache hit for planet {planetIndex} key={key} layer={layer}");
            return cached;
        }

        int tileCount = grid.TileCount;
        var atlas = new Color32[tileCount];
        
        // PERFORMANCE: Pre-cache all tile data once to avoid repeated lookups
        string tileDataKey = $"TILEDATA_P{planetIndex}_M{(isMoon ? 1 : 0)}";
        HexTileData[] tileDataArray;
        
        if (!_cachedTileDataArrays.TryGetValue(tileDataKey, out tileDataArray))
        {
            // Pre-fetch all tile data in one pass
            tileDataArray = new HexTileData[tileCount];
            // Moons are treated as separate planets now; prefer per-index generator and fall back to legacy single generator.
                PlanetGenerator planetGen = _gameManager != null ? (_gameManager.GetPlanetGenerator(planetIndex) ?? _gameManager.planetGenerator) : null;

        for (int i = 0; i < tileCount; i++)
                {
                    tileDataArray[i] = planetGen?.GetHexTileData(i);
                
                // Fallback to TileSystem if needed
                if (tileDataArray[i] == null && TileSystem.Instance != null && TileSystem.Instance.IsReady())
            {
                    tileDataArray[i] = TileSystem.Instance.GetTileDataFromPlanet(i, planetIndex);
            }
            }
            
            _cachedTileDataArrays[tileDataKey] = tileDataArray;
        }

        // Now build atlas using pre-cached tile data (much faster)
        for (int i = 0; i < tileCount; i++)
        {
            var tileData = tileDataArray[i];
            Color baseColor;

            if (tileData == null)
            {
                baseColor = new Color(0.35f, 0.35f, 0.35f);
            }
            else
            {
                // When viewing the Underwater layer, show underwaterBiome colors for ocean tiles
                if (layer == TileLayer.Underwater && tileData.IsUnderwaterTile)
                    baseColor = GetDefaultBiomeColour(tileData.underwaterBiome);
                else
                    baseColor = GetDefaultBiomeColour(tileData.biome);

                baseColor = GetReadableMinimapColor(tileData, layer, baseColor);
            }

            // If there is an occupant on this layer, tint/highlight the tile so the minimap shows units/resources/improvements
            // Centralized, multi-planet-aware occupancy lookup (returns null when no occupant)
            GameObject occupant = TileOccupancyManager.GetOccupantObjectForTileWithFallback(i, layer, planetIndex);

            Color final = baseColor;
            if (occupant != null)
            {
                // Choose overlay color by type
                Color overlay = new Color(0.98f, 0.86f, 0.20f);
                if (occupant.GetComponent<BaseUnit>() != null) overlay = new Color(0.90f, 0.28f, 0.20f);
                else if (occupant.GetComponent<ResourceInstance>() != null) overlay = new Color(0.98f, 0.86f, 0.20f);
                else if (occupant.GetComponent<ImprovementInstance>() != null) overlay = new Color(0.24f, 0.86f, 0.94f);
                else overlay = Color.white;

                // Blend overlay over base so biome still reads through
                final = Color.Lerp(baseColor, overlay, 0.58f);
            }

            atlas[i] = (Color32)final;
        }

        _tileAtlasCache[key] = atlas;
        Debug.Log($"[MinimapUI] Built tile atlas for planet {planetIndex} key={key} layer={layer} tiles={atlas.Length}");
        return atlas;
    }

    // Convert a Color32[] atlas into a GPU Texture2D for the compute shader.
    // Packs the atlas into 2D to avoid exceeding max texture width for large planets.
    private Texture2D BuildAtlasTextureForGPU(Color32[] atlas, string cacheKey)
    {
        if (atlas == null || atlas.Length == 0) return null;
        int maxSupported = Mathf.Max(1, SystemInfo.maxTextureSize);
        int atlasWidth = Mathf.Min(atlas.Length, Mathf.Min(maxSupported, 8192));
        int atlasHeight = 1 + (atlas.Length - 1) / atlasWidth;
        if (_gpuAtlasTextureCache.TryGetValue(cacheKey, out var existing))
        {
            // Guard against destroyed Unity objects surviving in the static cache
            // (e.g. after scene reload — the C# reference persists but the native object is gone)
            if (existing == null)
            {
                _gpuAtlasTextureCache.Remove(cacheKey);
            }
            else if (existing.width == atlasWidth && existing.height == atlasHeight)
            {
                return existing;
            }
            else
            {
                Destroy(existing);
                _gpuAtlasTextureCache.Remove(cacheKey);
            }
        }
        var tex = new Texture2D(atlasWidth, atlasHeight, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Point
        };
        // Safe upload: pad final row so SetPixels32 receives width*height pixels.
        int pixelCount = atlasWidth * atlasHeight;
        if (pixelCount == atlas.Length)
            tex.SetPixels32(atlas);
        else
        {
            var pixels = tex.GetRawTextureData<Color32>();
            Unity.Collections.NativeArray<Color32>.Copy(atlas, 0, pixels, 0, atlas.Length);
        }
        tex.Apply(false, true);
        _gpuAtlasTextureCache[cacheKey] = tex;
        return tex;
    }

    // Create or fetch a compute buffer for a LUT array for given key
    private ComputeBuffer EnsureLUTComputeBuffer(string key, int[] lut)
    {
        if (lut == null) return null;
        if (_lutComputeBufferCache.TryGetValue(key, out var buf))
        {
            if (buf.count == lut.Length) return buf;
            buf.Release();
            _lutComputeBufferCache.Remove(key);
        }
        var newBuf = new ComputeBuffer(lut.Length, sizeof(int));
        newBuf.SetData(lut);
        _lutComputeBufferCache[key] = newBuf;
        return newBuf;
    }

    // Dispatch compute shader to fill a RenderTexture result. Returns a Texture2D (CPU) ready to be used by UI.
    // Run compute shader and return the RenderTexture result (no CPU readback).
    private RenderTexture RunComputeMinimap(int planetIndex, bool isMoon, int width, int height, int[] lut, Color32[] atlas)
    {
        if (minimapComputeShader == null || lut == null || atlas == null) return null;

        string key = $"P{planetIndex}_M{(isMoon?1:0)}_W{width}_H{height}";

        // Ensure LUT compute buffer
        var lutBuf = EnsureLUTComputeBuffer(key, lut);
        if (lutBuf == null) return null;

        // Build atlas texture (cached)
        string atlasKey = $"P{planetIndex}_M{(isMoon?1:0)}_L{(int)currentMinimapLayer}_ATLAS_{atlas.Length}";
        var atlasTex = BuildAtlasTextureForGPU(atlas, atlasKey);
        if (atlasTex == null) return null;

        // Ensure result render texture
        RenderTexture rt;
        if (!_gpuResultCache.TryGetValue(key, out rt) || rt == null || rt.width != width || rt.height != height)
        {
            if (rt != null) { rt.Release(); Destroy(rt); }
            rt = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32)
            {
                enableRandomWrite = true,
                filterMode = FilterMode.Point
            };
            rt.Create();
            _gpuResultCache[key] = rt;
        }

        int kernel = minimapComputeShader.FindKernel("CSMain");
        minimapComputeShader.SetBuffer(kernel, "_LUT", lutBuf);
        minimapComputeShader.SetTexture(kernel, "_TileAtlas", atlasTex);
        minimapComputeShader.SetTexture(kernel, "_Result", rt);
        minimapComputeShader.SetInt("_Width", width);
        minimapComputeShader.SetInt("_Height", height);
        minimapComputeShader.SetInt("_TileCount", atlas.Length);
        minimapComputeShader.SetInt("_TileAtlasWidth", atlasTex.width);

        // Gridlines (tile borders) overlay.
        minimapComputeShader.SetInt("_DrawGridLines", 1);
        minimapComputeShader.SetInt("_GridLineWidthPixels", Mathf.Clamp(baseTileOutlineWidthPixels, 1, 4));
        // Slightly cool border tint with restrained alpha so borders stay crisp without muddying fills.
        minimapComputeShader.SetVector("_GridLineColor", new Vector4(0.06f, 0.10f, 0.15f, 0.28f));

        int tx = Mathf.CeilToInt(width / 8f);
        int ty = Mathf.CeilToInt(height / 8f);
        minimapComputeShader.Dispatch(kernel, tx, ty, 1);

        

        return rt;
    }

    void Awake()
    {
        ConfigureCampaignMapPanel();
        // Flush all static caches on scene load. These survive scene transitions because
        // they are static, but the Unity objects they reference (Texture2D, RenderTexture,
        // ComputeBuffer) get destroyed when the scene unloads. Accessing a destroyed
        // native object via a stale C# reference causes MissingReferenceException and
        // kills the generation coroutine, freezing the game.
        ClearAllStaticCaches();

        // Minimap color mode is centralized in MinimapColorProvider.
        // BiomeColorHelper is now a pure default palette helper (no provider lookup / no global mode).
        BiomeColorHelper.ClearCache();
        _gameManager = GameManager.Instance;
        _loadingPanel = FindAnyObjectByType<LoadingPanelController>();
        _cachedCameraManager = FindAnyObjectByType<PlanetaryCameraManager>(); // Cache camera manager reference

    // if (minimapImage == null) { /* optional: assign via inspector */ }

        // Hide individual UI elements during loading, but keep GameObject active for coroutines
        // Hide UI while we generate minimaps (always pre-generation now)
        RefreshUIVisibility();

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
        if (positionIndicator != null) 
        {
            var canvasGroup = positionIndicator.GetComponent<CanvasGroup>();
            if (canvasGroup == null) canvasGroup = positionIndicator.gameObject.AddComponent<CanvasGroup>();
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
        if (positionIndicator != null) 
        {
            var canvasGroup = positionIndicator.GetComponent<CanvasGroup>();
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
        float scale = Mathf.Clamp(Mathf.Min(canvasRect.rect.width / 1366f, canvasRect.rect.height / 768f), .55f, 1f);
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
        if (!CanDisplayUIElements()) return;

        // Only update position indicator when the camera has actually moved
        var cam = Camera.main;
        if (cam != null)
        {
            Vector3 camPos = cam.transform.position;
            if ((camPos - _lastMinimapCamPos).sqrMagnitude > 0.01f)
            {
                _lastMinimapCamPos = camPos;
                UpdatePositionIndicator();
            }
        }
    }

    private void OnEnable()
    {
        RefreshMirrorFlags();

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

        UnsubscribeWorldViewContext();
    }

    /// <summary>
    /// Called when a planet becomes the active planet (including switches).
    /// Automatically refreshes the minimap to show the new current planet.
    /// </summary>
    private void HandlePlanetSwitched(int planetIndex)
    {
        // Only update if the minimap is actually visible and ready
        if (!gameObject.activeInHierarchy) return;
        if (_gameManager == null) return;

        // Don't trigger sync minimap generation during loading — PreGenerateAllMinimaps handles it.
        // Without this guard, OnPlanetReady fires during planet generation, which calls
        // ShowMinimapForPlanet → GenerateBodyMinimapImmediate → EnsureIndexLUTForBodySync,
        // causing a full synchronous LUT build (500K+ calls) that stalls the main thread.
        if (!_minimapsPreGenerated) return;

        // Ensure we show the CURRENT planet (the one the player is on)
        ShowMinimapForPlanet(GetViewedPlanetIndex());
    }

    /// <summary>
    /// Called when the game has finished startup. Initializes minimap UI and starts pre-generation if needed.
    /// </summary>
    private void HandleGameStarted()
    {
        _gameManager = GameManager.Instance ?? _gameManager;
        _loadingPanel = LoadingPanelController.Instance ?? _loadingPanel;

        // If minimaps were already generated, just show UI and display current planet
        if (_minimapsPreGenerated)
        {
            // Planet dropdown removed — minimap always tracks current planet
            ShowMinimapForPlanet(GetViewedPlanetIndex());
            SyncMinimapLayerFromWorldView();
            BuildLayerDropdown();
            RefreshUIVisibility();
            return;
        }

        // Otherwise start pre-generation
        StartCoroutine(PreGenerateAllMinimaps());
    }

    void Start()
    {
        // Don't initialize minimap display until game is ready
        // ShowMinimapForPlanet() will be called in HandleGameStarted()
    }

    // Keep flags fresh if layout / anchors / scaling changes
    protected void OnRectTransformDimensionsChange()
    {
        FitCampaignMapPanel();
        if (isActiveAndEnabled) RefreshMirrorFlags();
    }

    /// <summary>
    /// Trigger minimap pre-generation (called by GameManager when planets are ready)
    /// </summary>
    public void StartMinimapGeneration()
    {
        // Ensure the GameObject is active before starting coroutines
        if (!gameObject.activeSelf)
        {
            gameObject.SetActive(true);
        }
        
        StartCoroutine(PreGenerateAllMinimaps());
    }

    /// <summary>
    /// Pre-generate all minimaps with performance optimizations
    /// </summary>
    public IEnumerator PreGenerateAllMinimaps()
    {
        if (_minimapsPreGenerated) yield break; // guard if called twice
        _minimapsPreGenerated = false;
        RefreshUIVisibility();

        // Clear existing textures
        ClearMinimapCache();

        

        int totalPlanets = 0;
        if (_gameManager != null)
        {
            var planetData = _gameManager.GetPlanetData();
            totalPlanets = planetData?.Count ?? 0;
            if (totalPlanets == 0)
            {
                int generatorCount = 0;
                for (int i = 0; i < 20; i++)
                {
                    var gen = _gameManager.GetPlanetGenerator(i);
                    if (gen != null)
                    {
                        generatorCount = i + 1;
                    }
                }
                totalPlanets = generatorCount;
            }
            if (totalPlanets == 0 && _gameManager.planetGenerator != null) totalPlanets = 1;
        }

        if (totalPlanets == 0)
        {
            _minimapsPreGenerated = false;
            yield break;
        }


        // Only generate the minimap for the CURRENT planet to save memory.
        // Other planets' minimaps are generated on-demand when the player switches to them.
        // Previously this loop ran for ALL planets (up to 13), consuming ~78MB+ of LUTs,
        // atlases, GPU buffers, and textures — causing out-of-memory on smaller systems.
        int currentIdx = GetViewedPlanetIndex();
        if (currentIdx < totalPlanets)
        {
            string planetName = GetPlanetName(currentIdx);
            if (_loadingPanel != null)
            {
                _loadingPanel.SetProgress(0.9f);
                _loadingPanel.SetStatus($"Generating minimap for {planetName}...");
            }
            yield return StartCoroutine(GenerateBodyMinimapCoroutine(currentIdx, false, minimapResolution));
        }
        
        _minimapsPreGenerated = true;

        // Signal LoadingPanelController that minimap generation is complete
        if (LoadingPanelController.Instance != null)
        {
            LoadingPanelController.Instance.OnMinimapGenerationComplete();
        }

        SyncMinimapLayerFromWorldView();
        BuildLayerDropdown();
        // Show the current planet's minimap
        ShowMinimapForPlanet(currentIdx);
        RefreshUIVisibility();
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

    // Unified coroutine (GPU-only) for planet or moon
    // PERFORMANCE: Batched generation with reduced yields
    private IEnumerator GenerateBodyMinimapCoroutine(int planetIndex, bool isMoon, Vector2Int resolution)
    {
        PlanetGenerator planetGenRef = null;
        // Moons are treated as separate planets now; ignore isMoon and use the planet generator for the given index.
            planetGenRef = _gameManager != null ? (_gameManager.GetPlanetGenerator(planetIndex) ?? _gameManager.planetGenerator) : null;

        var grid = planetGenRef?.Grid;
        if (grid == null || grid.TileCount == 0) yield break;

        int width = resolution.x;
        int height = resolution.y;
        
        // PERFORMANCE: Generate LUT in batched coroutine and wait for it
        string lutKey = $"P{planetIndex}_M{(isMoon ? 1 : 0)}_W{width}_H{height}";
        int[] lut = null;
        
        // Check if already cached
        if (!_bodyIndexLUT.TryGetValue(lutKey, out lut))
        {
            // Start batched generation
            yield return StartCoroutine(GenerateLUTBatched(planetIndex, isMoon, grid, width, height, lutKey));
            
            // Retrieve the generated LUT
            if (!_bodyIndexLUT.TryGetValue(lutKey, out lut) || lut == null)
            {
                Debug.LogWarning($"[MinimapUI] Failed to generate LUT for {(isMoon ? "Moon" : "Planet")} {planetIndex}");
                yield break;
            }
        }

        // PERFORMANCE: Pre-cache tile data and build atlas (batched) for selected layer
        Color32[] tileAtlas = EnsureTileColorAtlas(planetIndex, isMoon, grid, currentMinimapLayer);
        if (tileAtlas == null)
        {
            Debug.LogWarning($"[MinimapUI] Failed to generate tile atlas for {(isMoon ? "Moon" : "Planet")} {planetIndex}");
            yield break;
        }
        
        // Yield once after atlas generation to allow frame update
        yield return null;

        // Try GPU path
        if (minimapComputeShader != null && tileAtlas != null)
        {
            var gpuRT = RunComputeMinimap(planetIndex, isMoon, width, height, lut, tileAtlas);
            if (gpuRT != null)
            {
                _minimapTextures[planetIndex] = gpuRT;
                yield break;
            }
        }

        // GPU unavailable or atlas missing: skip (no CPU fallback)
        Debug.LogWarning($"[MinimapUI] {(isMoon ? "Moon" : "Planet")} {planetIndex} minimap skipped (GPU path unavailable).");
    }

    // Immediate generation (no yielding) used only if something missing at display time
    // PERFORMANCE: Uses synchronous LUT generation for immediate use
    private Texture GenerateBodyMinimapImmediate(int planetIndex, bool isMoon)
    {
        PlanetGenerator planetGenRef = _gameManager != null ? (_gameManager.GetPlanetGenerator(planetIndex) ?? _gameManager.planetGenerator) : null;
        var grid = planetGenRef?.Grid;
        if (grid == null || grid.TileCount == 0) return null;
        int width = minimapResolution.x; int height = minimapResolution.y;
        
        // Use synchronous LUT generation for immediate use
        var lut = EnsureIndexLUTForBodySync(planetIndex, isMoon, grid, width, height);
        if (lut == null) return null;
        
        var atlas = EnsureTileColorAtlas(planetIndex, isMoon, grid, currentMinimapLayer);
        if (minimapComputeShader != null && atlas != null)
        {
            var gpuRT = RunComputeMinimap(planetIndex, isMoon, width, height, lut, atlas);
            if (gpuRT != null)
            {
                _minimapTextures[planetIndex] = gpuRT;
                return gpuRT;
            }
        }
        return null; // no CPU fallback
    }


    /// <summary>
    /// Clear the minimap cache (useful for debugging and forcing regeneration)
    /// </summary>
    [ContextMenu("Clear Minimap Cache")]
    public void ClearMinimapCache()
    {
        // Release and destroy CPU and GPU textures safely
        foreach (var tex in _minimapTextures.Values)
        {
            if (tex == null) continue;
            if (tex is RenderTexture rt)
            {
                rt.Release();
                Destroy(rt);
            }
            else
            {
                Destroy(tex);
            }
        }
        _minimapTextures.Clear();
        _minimapsPreGenerated = false;
    // Clear per-body tile atlas cache as it depends on tile data
    _tileAtlasCache.Clear();
        // Release GPU resources
        foreach (var kv in _lutComputeBufferCache)
        {
            kv.Value?.Release();
            kv.Value?.Dispose(); // CRITICAL: Dispose ComputeBuffers to prevent GPU memory leaks
        }
        _lutComputeBufferCache.Clear();
        foreach (var kv in _gpuResultCache)
        {
            if (kv.Value != null)
            {
                kv.Value.Release();
                Destroy(kv.Value);
            }
        }
        _gpuResultCache.Clear();
        foreach (var kv in _gpuAtlasTextureCache)
        {
            if (kv.Value != null) Destroy(kv.Value);
        }
        _gpuAtlasTextureCache.Clear();
    }

    /// <summary>
    /// Flush every static cache unconditionally. Called in Awake() so that stale
    /// references from a previous scene/game session can never survive into a new one.
    /// Unlike ClearMinimapCache, this also wipes LUT and tile-data caches.
    /// </summary>
    private void ClearAllStaticCaches()
    {
        // Safely destroy any surviving Unity objects before clearing
        foreach (var kv in _gpuAtlasTextureCache)
        {
            if (kv.Value != null) Destroy(kv.Value);
        }
        _gpuAtlasTextureCache.Clear();

        foreach (var kv in _gpuResultCache)
        {
            if (kv.Value != null)
            {
                kv.Value.Release();
                Destroy(kv.Value);
            }
        }
        _gpuResultCache.Clear();

        foreach (var kv in _lutComputeBufferCache)
        {
            try { kv.Value?.Release(); kv.Value?.Dispose(); } catch { /* already disposed */ }
        }
        _lutComputeBufferCache.Clear();

        foreach (var tex in _minimapTextures.Values)
        {
            if (tex == null) continue;
            if (tex is RenderTexture rt) { rt.Release(); Destroy(rt); }
            else Destroy(tex);
        }
        _minimapTextures.Clear();

        _tileAtlasCache.Clear();
        _bodyIndexLUT.Clear();
        _cachedTileDataArrays.Clear();
        _minimapsPreGenerated = false;
    }

    // ...existing code...
    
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
    
    /// <summary>
    /// Public method to trigger deferred initialization (called by LoadingPanelController)
    /// </summary>
    public void TriggerDeferredInitialization()
    {
        RefreshUIVisibility();

        if (CanDisplayUIElements())
        {
            ShowMinimapForPlanet(GetViewedPlanetIndex());
        }
    }

    // Remove the old planet-specific event handlers - no longer needed
    // Minimaps will be generated when OnGameStarted fires

    /// <summary>
    /// Detect if the RawImage is mirrored by the UI transform stack.
    /// </summary>
    private void RefreshMirrorFlags()
    {
        if (minimapImage == null) return;

        // Auto-pick UI camera when not set
        if (uiCamera == null)
        {
            var canvas = minimapImage.canvas;
            if (canvas && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
                uiCamera = canvas.worldCamera;
        }

        var rt = minimapImage.rectTransform;

        // Get four world corners (bl, tl, tr, br)
        Vector3[] wc = new Vector3[4];
        rt.GetWorldCorners(wc);

        // Project to screen space (camera can be null for Overlay)
        Vector2 bl = RectTransformUtility.WorldToScreenPoint(uiCamera, wc[0]);
        Vector2 tl = RectTransformUtility.WorldToScreenPoint(uiCamera, wc[1]);
        Vector2 tr = RectTransformUtility.WorldToScreenPoint(uiCamera, wc[2]);
        Vector2 br = RectTransformUtility.WorldToScreenPoint(uiCamera, wc[3]);

        // If the right edge is to the left of the left edge, it's mirrored on X
        _isHorizontallyMirrored = (br.x < bl.x) || (tr.x < tl.x);
        // If the top edge is below the bottom edge, it's mirrored on Y
        _isVerticallyMirrored   = (tl.y < bl.y) || (tr.y < br.y);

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

        // Clear cached atlases and textures so the minimap regenerates for new layer
        _tileAtlasCache.Clear();
        _minimapTextures.Clear();
        _minimapsPreGenerated = false;
        // Show currently selected planet minimap (regenerates on demand)
        int planetIndex = GetViewedPlanetIndex();
        ShowMinimapForPlanet(planetIndex);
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

        if (state.PlanetLayer.HasValue)
            currentMinimapLayer = ToTileLayer(state.PlanetLayer.Value);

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
        // Single minimap generation path:
        // - Default biome colors only (BiomeColorHelper)
        // - GPU compute path (with gridlines) when available
        // - No reuse of chunk-manager map textures (prevents duplicated caches & divergent outputs)
        if (_minimapsPreGenerated)
        {
            // Use pre-generated texture when present; otherwise, generate on-demand
                if (_minimapTextures.TryGetValue(planetIndex, out var tex) && tex != null)
                {
                    if (minimapImage != null)
                    {
                        // If the cached texture is a GPU RenderTexture, assign it directly to the RawImage
                        if (tex is RenderTexture rt)
                            minimapImage.texture = rt;
                        else
                            minimapImage.texture = tex;
                    }
                    ResetZoom();
                }
                else
                {
                    var generated = GenerateBodyMinimapImmediate(planetIndex, false);
                    if (generated != null && minimapImage != null) minimapImage.texture = generated;
                    ResetZoom();
            }
        }
        else
        {
            // Fallback to on-demand generation
                if (!_minimapTextures.TryGetValue(planetIndex, out var tex) || tex == null)
                    tex = GenerateBodyMinimapImmediate(planetIndex, false) as Texture;
                if (minimapImage != null && tex != null) minimapImage.texture = tex;
                ResetZoom();
        }
    }


    private Color GetDefaultBiomeColour(Biome biome)
    {
        return BiomeColorHelper.GetMinimapColor(biome);
    }

    private Color GetReadableMinimapColor(HexTileData tileData, TileLayer layer, Color baseColor)
    {
        if (tileData == null)
            return baseColor;

        Biome displayBiome = layer == TileLayer.Underwater && tileData.IsUnderwaterTile
            ? tileData.underwaterBiome
            : tileData.biome;

        bool isWaterLike = layer == TileLayer.Underwater || !tileData.isLand || IsFluidBiome(displayBiome);

        Color.RGBToHSV(baseColor, out float hue, out float saturation, out float value);

        if (isWaterLike)
        {
            saturation = Mathf.Clamp01(Mathf.Lerp(saturation, 0.82f, 0.20f));
            value = Mathf.Clamp01(Mathf.Lerp(value, 0.72f, 0.18f));
        }
        else
        {
            saturation = Mathf.Clamp01(Mathf.Lerp(saturation, 0.78f, 0.14f));
            value = Mathf.Clamp01(Mathf.Lerp(value, 0.84f, 0.20f));
        }

        return Color.HSVToRGB(hue, saturation, value);
    }

    private bool IsFluidBiome(Biome biome)
    {
        switch (biome)
        {
            case Biome.Ocean:
            case Biome.Seas:
            case Biome.River:
            case Biome.Lake:
            case Biome.Lava:
            case Biome.TitanLakes:
                return true;
            default:
                return false;
        }
    }
    
    // Legacy method kept for backward compatibility (now delegates to BiomeColorHelper)
    private Color GetDefaultBiomeColourLegacy(Biome biome)
    {
        return biome switch
        {
            Biome.Ocean => new Color(0.2f, 0.4f, 0.8f, 1f),
            Biome.Temperate => new Color(0.2f, 0.6f, 0.2f, 1f),
            Biome.Desert => new Color(0.8f, 0.7f, 0.3f, 1f),
            Biome.Plains => new Color(0.4f, 0.7f, 0.3f, 1f),
            Biome.Arctic => new Color(0.9f, 0.9f, 0.9f, 1f),
            Biome.Tundra => new Color(0.6f, 0.7f, 0.8f, 1f),
            Biome.Tropical => new Color(0.1f, 0.5f, 0.1f, 1f),
            Biome.Swamp => new Color(0.3f, 0.5f, 0.4f, 1f),
            Biome.Savannah => new Color(0.7f, 0.6f, 0.3f, 1f),
            Biome.Coast => new Color(0.4f, 0.6f, 0.8f, 1f),
            Biome.Volcanic => new Color(0.8f, 0.3f, 0.2f, 1f),
            Biome.Steamlands => new Color(0.7f, 0.7f, 0.8f, 1f),
            
            // Real Solar System Planet Biomes
            Biome.MartianRegolith => new Color(0.6f, 0.3f, 0.2f, 1f),
            Biome.MartianPolarIce => new Color(0.8f, 0.8f, 0.9f, 1f),
            Biome.MartianDunes => new Color(0.7f, 0.4f, 0.2f, 1f),
            
            Biome.VenusLava => new Color(1.0f, 0.4f, 0.1f, 1f),
            Biome.VenusianPlains => new Color(0.7f, 0.5f, 0.3f, 1f),
            
            Biome.MercuryPlains => new Color(0.5f, 0.5f, 0.5f, 1f),
            Biome.MercurianIce => new Color(0.7f, 0.7f, 0.8f, 1f),
            
            Biome.JovianClouds => new Color(0.8f, 0.7f, 0.5f, 1f),
            Biome.SaturnSurface => new Color(0.8f, 0.7f, 0.5f, 1f),
            
            Biome.UranusSurface => new Color(0.7f, 0.8f, 0.9f, 1f),
            Biome.NeptuneSurface => new Color(0.5f, 0.6f, 0.8f, 1f),
            
            Biome.PlutoCryo => new Color(0.8f, 0.8f, 0.9f, 1f),
            
            Biome.TitanLakes => new Color(0.3f, 0.4f, 0.6f, 1f),
            Biome.TitanDunes => new Color(0.6f, 0.5f, 0.4f, 1f),
            Biome.TitanIce => new Color(0.8f, 0.8f, 0.9f, 1f),
            
            Biome.EuropaIce => new Color(0.9f, 0.9f, 1.0f, 1f),
            Biome.EuropaRidges => new Color(0.8f, 0.8f, 0.9f, 1f),
            
            Biome.MoonDunes => new Color(0.7f, 0.7f, 0.7f, 1f),
            
            _ => new Color(0.5f, 0.5f, 0.5f, 1f)
        };
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (!InputManager.CampaignInputAllowed) { eventData.Use(); return; }
        if (!IsPointerOnMinimapImage(eventData)) return;
        if (minimapImage == null || minimapImage.texture == null) return;

        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                minimapImage.rectTransform, eventData.position, eventData.pressEventCamera, out var local))
            return;

        // Start drag tracking
        _isDragging = true;
        _lastDragPosition = eventData.position;

        eventData.Use();

        // If not zoomed in, this will be a click-to-move
        if (_currentZoom <= 1.1f)
        {
            HandleClickToMove(local);
        }
        // If zoomed in, prepare for drag-to-pan
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (!InputManager.CampaignInputAllowed) { _isDragging = false; eventData.Use(); return; }
        if (!IsPointerOnMinimapImage(eventData))
        {
            _isDragging = false;
            return;
        }

        if (_isDragging)
        {
            _isDragging = false;
            eventData.Use();

            // If it was a short click (not much dragging), treat as click-to-move even when zoomed
            float dragDistance = Vector2.Distance(eventData.position, eventData.pressPosition);
            if (dragDistance < 10f && _currentZoom > 1.1f) // 10 pixels threshold
            {
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                        minimapImage.rectTransform, eventData.position, eventData.pressEventCamera, out var local))
                {
                    HandleClickToMove(local);
                }
            }
        }
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (!InputManager.CampaignInputAllowed) { _isDragging = false; eventData.Use(); return; }
        if (!IsPointerOnMinimapImage(eventData)) return;
        if (!_isDragging || minimapImage == null || _currentZoom <= 1.1f) return;
        eventData.Use();

        // Calculate drag delta in screen space
        RectTransformUtility.ScreenPointToLocalPointInRectangle(minimapImage.rectTransform, eventData.position, eventData.pressEventCamera, out var now);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(minimapImage.rectTransform, _lastDragPosition, eventData.pressEventCamera, out var before);
        Vector2 dragDelta = now - before;
        if (_isHorizontallyMirrored) dragDelta.x *= -1;
        if (_isVerticallyMirrored) dragDelta.y *= -1;
        _lastDragPosition = eventData.position;

        // Convert drag delta to UV space
        Vector2 size = minimapImage.rectTransform.rect.size;
        Vector2 uvDelta = new Vector2(
            -dragDelta.x / size.x * minimapImage.uvRect.width,
            -dragDelta.y / size.y * minimapImage.uvRect.height
        );

        // Apply drag to pan offset
        _panOffset += uvDelta;
        _panOffset.x = Mathf.Repeat(_panOffset.x, 1f);
        _panOffset.y = Mathf.Clamp01(_panOffset.y);

        Navigate(_panOffset.x, _panOffset.y);
        SetZoom(_currentZoom);
    }

    private void HandleClickToMove(Vector2 localPoint)
    {
        if (!InputManager.CampaignInputAllowed) return;
        // RawImage pixel size in local space
        var rawSize = minimapImage.rectTransform.rect.size;

        // Local (0,0) is rect center -> convert to 0..1
        float normX = (localPoint.x + rawSize.x * 0.5f) / rawSize.x;
        float normY = (localPoint.y + rawSize.y * 0.5f) / rawSize.y;

        // Un-mirror the click to match what is actually drawn
        if (_isHorizontallyMirrored) normX = 1f - normX;
        if (_isVerticallyMirrored)   normY = 1f - normY;

        normX = Mathf.Clamp01(normX);
        normY = Mathf.Clamp01(normY);

        // Apply current zoom/pan window
        var uvRect = minimapImage.uvRect;           // (x,y,width,height) in 0..1
        float worldU = uvRect.x + normX * uvRect.width;
        float worldV = uvRect.y + normY * uvRect.height;

        Navigate(worldU, worldV);
    }

    Transform MapFrame(PlanetGenerator planet)
    {
        if (!_cachedChunkManager || _cachedChunkManager.PlanetGenerator != planet)
            _cachedChunkManager = TileSystem.GetForPlanet(planet.planetIndex)?.ResolveTerrainRenderer();
        return _cachedChunkManager ? _cachedChunkManager.transform : planet.transform;
    }

    void Navigate(float worldU, float worldV)
    {
        var currentPlanetGen = _gameManager?.GetCurrentPlanetGenerator();
        var grid = currentPlanetGen != null ? currentPlanetGen.Grid : null;
        if (grid == null) return;

        float worldX = (worldU - 0.5f) * grid.HorizontalPeriod;
        float worldZ = (worldV - 0.5f) * grid.MapHeight;
        var frame = MapFrame(currentPlanetGen);
        Vector3 worldTarget = frame.TransformPoint(new Vector3(worldX, 0f, worldZ));

        // Use cached reference to avoid expensive FindAnyObjectByType call
        if (_cachedCameraManager == null)
            _cachedCameraManager = FindAnyObjectByType<PlanetaryCameraManager>();
        if (_cachedCameraManager != null)
        {
            Vector3 localFocus = frame.InverseTransformPoint(_cachedCameraManager.FocusPoint);
            Vector3 localTarget = frame.InverseTransformPoint(worldTarget);
            localTarget.x += Mathf.Round((localFocus.x - localTarget.x) / grid.HorizontalPeriod) * grid.HorizontalPeriod;
            worldTarget = frame.TransformPoint(localTarget);
            _cachedCameraManager.JumpToWorldPoint(worldTarget);
        }
    }

    public void OnScroll(PointerEventData eventData)
    {
        if (!InputManager.CampaignInputAllowed) { eventData.Use(); return; }
        if (!IsPointerOnMinimapImage(eventData)) return;
        eventData.Use();
        float delta = eventData.scrollDelta.y;
        if (Mathf.Approximately(delta, 0f)) return;
        SetZoom(Mathf.Clamp(_currentZoom + delta * zoomSpeed, minZoom, maxZoom));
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

    private void SetZoom(float zoom)
    {
        _currentZoom = Mathf.Clamp(zoom, minZoom, maxZoom);
        
        // Use UV rect to zoom into specific areas instead of scaling the whole image
        if (minimapImage != null)
        {
            float uvSize = 1f / Mathf.Max(1f,_currentZoom);
            
            // Center the UV rect around the pan offset, clamped to valid bounds
            float uvX = _panOffset.x - uvSize * 0.5f;
            float uvY = Mathf.Clamp(_panOffset.y - uvSize * 0.5f, 0f, 1f - uvSize);
            
            minimapImage.uvRect = new Rect(uvX, uvY, uvSize, uvSize); // Fixed typo: was uvY instead of uvSize
        }
        
        UpdateZoomLevelText();
        UpdateZoomButtonStates();
        UpdatePositionIndicator();
    }
    
    /// <summary>
    /// Zoom in using button click
    /// </summary>
    public void ZoomIn()
    {
        SetZoom(_currentZoom + buttonZoomStep);
    }
    
    /// <summary>
    /// Zoom out using button click
    /// </summary>
    public void ZoomOut()
    {
        SetZoom(_currentZoom - buttonZoomStep);
    }
    
    /// <summary>
    /// Reset zoom to the default minimap framing.
    /// </summary>
    public void ResetZoom()
    {
        _panOffset = new Vector2(0.5f, 0.5f); // Center the view
        SetZoom(defaultZoom);
    }
    
    /// <summary>
    /// Update the zoom level text display
    /// </summary>
    private void UpdateZoomLevelText()
    {
        if (zoomLevelText != null)
        {
            zoomLevelText.text = $"{(_currentZoom * 100):F0}%";
        }
    }
    
    /// <summary>
    /// Update zoom button interactability based on current zoom level
    /// </summary>
    private void UpdateZoomButtonStates()
    {
        if (styledZoomIn != null) styledZoomIn.interactable = _currentZoom < maxZoom;
        if (styledZoomOut != null) styledZoomOut.interactable = _currentZoom > minZoom;
        if (zoomInHitArea != null)
        {
            bool canZoomIn = _currentZoom < maxZoom;
            var cg = zoomInHitArea.GetComponent<CanvasGroup>();
            if (cg != null) cg.interactable = canZoomIn;
        }
        if (zoomOutHitArea != null)
        {
            bool canZoomOut = _currentZoom > minZoom;
            var cg = zoomOutHitArea.GetComponent<CanvasGroup>();
            if (cg != null) cg.interactable = canZoomOut;
        }
    }

    /// <summary>
    /// Update the position indicator to show where the camera is positioned on the planet,
    /// and auto-scroll the minimap viewport to keep the camera centred.
    /// </summary>
    private void UpdatePositionIndicator()
    {
        if (minimapImage == null) return;
        if (minimapImage.texture != null && (minimapImage.texture.wrapModeU != TextureWrapMode.Repeat || minimapImage.texture.wrapModeV != TextureWrapMode.Clamp))
        {
            minimapImage.texture.wrapModeU = TextureWrapMode.Repeat;
            minimapImage.texture.wrapModeV = TextureWrapMode.Clamp;
        }

        var camera = Camera.main;
        if (camera == null) return;

        // Moons are separate planets now; indicator always tracks the current planet.
        var currentPlanetGen = _gameManager?.GetCurrentPlanetGenerator();
        if (currentPlanetGen == null) return;
        var frame = MapFrame(currentPlanetGen);
        var grid = currentPlanetGen.Grid;
        if (grid == null) return;

        // Camera UV position in 0-1 minimap space
        if (_cachedCameraManager == null) _cachedCameraManager = FindAnyObjectByType<PlanetaryCameraManager>();
        Vector3 relativePos = frame.InverseTransformPoint(_cachedCameraManager != null ? _cachedCameraManager.FocusPoint : camera.transform.position);
        float u = Mathf.Repeat((relativePos.x / grid.HorizontalPeriod) + 0.5f, 1f);
        float v = Mathf.Clamp01((relativePos.z / grid.MapHeight) + 0.5f);

        // Auto-scroll the viewport so the camera stays centred (skip when the player is manually dragging)
        if (!_isDragging)
        {
            _panOffset = new Vector2(u, v);
            float uvSize = 1f / Mathf.Max(1f,_currentZoom);
            float uvX = _panOffset.x - uvSize * 0.5f;
            float uvY = Mathf.Clamp(_panOffset.y - uvSize * 0.5f, 0f, 1f - uvSize);
            minimapImage.uvRect = new Rect(uvX, uvY, uvSize, uvSize);
        }

        if (!positionIndicator) return;
        // Place the dot relative to the currently visible UV window (respects zoom & pan)
        var uvRect = minimapImage.uvRect;
        float localU = 0.5f;
        float localV = (v - uvRect.y) / Mathf.Max(uvRect.height, 0.001f);
        if (_isVerticallyMirrored) localV = 1f - localV;

        var rect = minimapImage.rectTransform.rect;
        Vector2 localPos = new Vector2(
            (localU - 0.5f) * rect.width,
            (localV - 0.5f) * rect.height
        );
        localPos.x = Mathf.Clamp(localPos.x, -rect.width  * 0.5f, rect.width  * 0.5f);
        localPos.y = Mathf.Clamp(localPos.y, -rect.height * 0.5f, rect.height * 0.5f);

        positionIndicator.anchoredPosition = localPos;
        positionIndicator.gameObject.SetActive(true);
    }
}
