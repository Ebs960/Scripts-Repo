using UnityEngine;
using System.Collections.Generic;
using System.Collections;

/// <summary>
/// GPU-accelerated terrain overlays (fog of war plus one reusable thematic map-mode layer).
/// Phase 6: Moves visual-only tile state updates to GPU for dramatically faster rendering.
/// 
/// IMPORTANT:
/// - CPU remains authoritative for game state
/// - GPU is used only for visual overlays
/// - No gameplay logic changes
/// </summary>
public class TerrainOverlayGPU : MonoBehaviour
{
    public event System.Action OnMapModeOverlayChanged;
    [Header("References")]
    [Tooltip("TileSystem reference for fog and ownership data (auto-finds if null)")]
    [SerializeField] private TileSystem tileSystem;
    
    [Header("Update Settings")]
    [Tooltip("Update overlays every N frames (0 = every frame, higher = less frequent)")]
    [SerializeField] private int updateIntervalFrames = 0;
    
    [Header("Fog of War")]
    [Tooltip("Enable fog of war overlay")]
    [SerializeField] private bool enableFogOverlay = true;
    [Tooltip("Fog mask texture resolution (should match terrain texture resolution)")]
    [SerializeField] private int fogTextureWidth = 2048;
    [Tooltip("Fog mask texture resolution (should match terrain texture resolution)")]
    [SerializeField] private int fogTextureHeight = 2048;
    
    [Header("Thematic Map Mode Overlay")]
    [Tooltip("Enable the single active thematic overlay")]
    [SerializeField] private bool enableOwnershipOverlay = true;
    
    // Public properties for external access
    public bool EnableFogOverlay => enableFogOverlay;
    public bool EnableOwnershipOverlay => enableOwnershipOverlay;
    #pragma warning disable CS0414 // Retained so existing serialized overlay settings remain compatible.
    [Tooltip("Ownership blend strength (0-1)")]
    [Range(0f, 1f)]
    [SerializeField] private float ownershipBlend = 0.3f;
    [Tooltip("Ownership mode: 0 = blend with biome color, 1 = replace biome color")]
    [SerializeField] private int ownershipMode = 0;
    #pragma warning restore CS0414
    
    [Header("Compute Shader")]
    [Tooltip("Compute shader for updating overlay textures (TerrainOverlayUpdate.compute)")]
    [SerializeField] private ComputeShader overlayComputeShader;
    
    // Cached resources
    private RenderTexture _fogMaskTexture;
    private RenderTexture _mapModeOverlayTexture;
    private ComputeBuffer _fogBuffer;
    private ComputeBuffer _mapColorBuffer;
    private ComputeBuffer _lutBuffer;
    private ComputeBuffer _blockBuffer;
    // Unity ComputeBuffer stride must be a multiple of 4, so fog values (byte[]) are expanded to int[] for GPU upload.
    private int[] _fogIntCache;
    private int[] _cachedLUT;
    private Color[] _mapColorByTile;
    private TileSystem _mapColorSource;
    private bool _mapModeActive;
    
    private bool _fogDirty;
    private bool _mapModeDirty;
    private bool _fullFog;
    private bool _fullMapMode;
    private readonly HashSet<int> fogTiles = new();
    private readonly HashSet<int> mapModeTiles = new();
    private readonly HashSet<int> blockIds = new();
    private readonly List<Vector2Int> dirtyBlocks = new();
    private const int BlockSize = 16;
    private RectInt[] tileBlockBounds;
    private Coroutine buildBlockBoundsRoutine;
    
    private void Awake()
    {
        if (tileSystem == null)
        {
            int pIndex = GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : 0;
            tileSystem = TileSystem.GetForPlanet(pIndex) ?? TileSystem.Instance;
        }
    }
    
    private void Update()
    {
        if ((_fogMaskTexture != null && !_fogMaskTexture.IsCreated()) ||
            (_mapModeOverlayTexture != null && !_mapModeOverlayTexture.IsCreated()))
            MarkAllTilesDirty();

        // Update overlays periodically if there are dirty tiles
        if (_fogDirty || _mapModeDirty)
        {
            if (updateIntervalFrames <= 0 || Time.frameCount % (updateIntervalFrames + 1) == 0)
            {
                UpdateOverlays();
            }
        }
    }

    private void OnEnable() => StartBlockBoundsBuild();

    private void OnDisable() => CancelBlockBoundsBuild();

    private void OnDestroy()
    {
        ReleaseResources();
    }
    
    /// <summary>
    /// Initialize overlay system with LUT and texture resolution.
    /// Call this when planet is generated or texture resolution changes.
    /// </summary>
    public void Initialize(int[] lut, int lutWidth, int lutHeight, int textureWidth, int textureHeight)
    {
        Initialize(lut, lutWidth, lutHeight, textureWidth, textureHeight, TileSystem.Instance ?? tileSystem);
    }

    public void Initialize(int[] lut, int lutWidth, int lutHeight, int textureWidth, int textureHeight, TileSystem source)
    {
        tileSystem = source;
        _cachedLUT = lut;
        
        // IMPORTANT:
        // The overlay compute shaders index into the LUT using (_Width,_Height) and pixelIndex=y*_Width+x.
        // Therefore the overlay textures MUST match the LUT dimensions exactly, or mapping becomes incorrect
        // (and can go out-of-bounds if overlay is larger than LUT).
        //
        // To keep things robust, we treat LUT resolution as the single source of truth and ignore the
        // passed-in textureWidth/textureHeight except for a diagnostic warning.
        if (textureWidth != lutWidth || textureHeight != lutHeight)
        {
            Debug.LogWarning($"[TerrainOverlayGPU] Initialize resolution mismatch: lut={lutWidth}x{lutHeight} vs texture={textureWidth}x{textureHeight}. " +
                             $"Overlays will use LUT resolution ({lutWidth}x{lutHeight}) to stay correct.");
        }
        fogTextureWidth = lutWidth;
        fogTextureHeight = lutHeight;
        
        ReleaseResources();
        CreateOverlayTextures();
        StartBlockBoundsBuild();
        
        // Mark all tiles dirty and update overlays on initialization
        MarkAllTilesDirty();
        UpdateOverlays();
    }
    
    /// <summary>
    /// Mark tiles as dirty (need overlay update).
    /// </summary>
    public void MarkTilesDirty(IEnumerable<int> tiles) => MarkAllTilesDirty();

    public void MarkFogDirty(TileSystem source, List<int> tiles = null)
    {
        if (source != tileSystem) return;
        _fogDirty = true;
        if (tiles == null) _fullFog = true;
        else if (!_fullFog)
            for (int i = 0; i < tiles.Count; i++) fogTiles.Add(tiles[i]);
    }
    
    /// <summary>
    /// Mark all tiles as dirty (full overlay update).
    /// </summary>
    public void MarkAllTilesDirty()
    {
        _fogDirty = true;
        _mapModeDirty = true;
        _fullFog = true;
        _fullMapMode = true;
        fogTiles.Clear();
        mapModeTiles.Clear();
    }
    
    /// <summary>
    /// Update overlay textures for dirty tiles.
    /// Call this when fog or ownership changes.
    /// </summary>
    public void UpdateOverlays()
    {
        if (tileSystem == null || !tileSystem.IsReady())
            return;
        
        if (_cachedLUT == null || _cachedLUT.Length == 0)
            return;
        
        if (overlayComputeShader == null)
        {
            Debug.LogWarning("[TerrainOverlayGPU] Compute shader not assigned!");
            return;
        }
        
        if (!_fogDirty && !_mapModeDirty)
            return;

        if ((_fogMaskTexture != null && !_fogMaskTexture.IsCreated()) ||
            (_mapModeOverlayTexture != null && !_mapModeOverlayTexture.IsCreated()))
        {
            if (!EnsureTextureCreated(_fogMaskTexture, Color.white) ||
                !EnsureTextureCreated(_mapModeOverlayTexture, Color.clear))
                return;
            MarkAllTilesDirty();
        }

        var fogArray = tileSystem.GetMergedFogArray();
        if (_fogDirty && enableFogOverlay && _fogMaskTexture != null && fogArray != null && fogArray.Length > 0)
        {
            EnsureLutBuffer();
            _fullFog |= EnsureBuffer(ref _fogBuffer, fogArray.Length, sizeof(int));
            EnsureFogIntCache(fogArray.Length);
            GetUploadSpan(_fullFog ? null : fogTiles, fogArray.Length, out int start, out int count);
            for (int i = start; i < start + count; i++)
                _fogIntCache[i] = fogArray[i];
            if (count > 0)
            {
                _fogBuffer.SetData(_fogIntCache, start, start, count);
                UpdateFogMask(_fullFog ? null : fogTiles);
            }
        }

        if (_mapModeDirty && IsMapModeOverlayActive && _mapModeOverlayTexture != null &&
            _mapColorByTile != null && _mapColorByTile.Length == tileSystem.TileCount && tileSystem.TileCount > 0)
        {
            EnsureLutBuffer();
            _fullMapMode |= EnsureBuffer(ref _mapColorBuffer, _mapColorByTile.Length, sizeof(float) * 4);
            GetUploadSpan(_fullMapMode ? null : mapModeTiles, _mapColorByTile.Length, out int start, out int count);
            if (count > 0)
            {
                _mapColorBuffer.SetData(_mapColorByTile, start, start, count);
                UpdateMapModeOverlay(_fullMapMode ? null : mapModeTiles);
            }
        }

        _fogDirty = false;
        _mapModeDirty = false;
        _fullFog = false;
        _fullMapMode = false;
        fogTiles.Clear();
        mapModeTiles.Clear();
    }
    
    /// <summary>
    /// Get fog mask texture (for shader blending).
    /// </summary>
    public RenderTexture GetFogMaskTexture()
    {
        return _fogMaskTexture;
    }
    
    /// <summary>
    /// Get ownership overlay texture (for shader blending).
    /// </summary>
    public RenderTexture GetOwnershipTexture()
    {
        return _mapModeOverlayTexture;
    }

    public RenderTexture GetMapModeOverlayTexture() => _mapModeOverlayTexture;
    public bool IsMapModeOverlayActive => enableOwnershipOverlay && _mapModeActive && _mapColorSource == tileSystem;

    /// <summary>Bind the controller's reused per-tile color array. The array remains CPU presentation state.</summary>
    public void SetMapModeData(TileSystem source, Color[] colors, bool active, IEnumerable<int> dirtyTiles = null)
    {
        TileSystem newSource = source != null ? source : tileSystem;
        bool activationChanged = _mapColorSource != newSource || _mapModeActive != active;
        _fullMapMode |= activationChanged || _mapColorByTile != colors || dirtyTiles == null;
        _mapColorSource = newSource;
        _mapColorByTile = colors; _mapModeActive = active;
        _mapModeDirty = true;
        if (!_fullMapMode)
            foreach (int tile in dirtyTiles) mapModeTiles.Add(tile);
        if (activationChanged) OnMapModeOverlayChanged?.Invoke();
    }

    private void StartBlockBoundsBuild()
    {
        if (tileBlockBounds == null && buildBlockBoundsRoutine == null && isActiveAndEnabled &&
            tileSystem != null && tileSystem.TileCount > 0 && _cachedLUT != null &&
            (long)fogTextureWidth * fogTextureHeight <= _cachedLUT.Length)
            buildBlockBoundsRoutine = StartCoroutine(BuildBlockBounds(tileSystem.TileCount));
    }

    private IEnumerator BuildBlockBounds(int tileCount)
    {
        yield return null;
        var allBounds = new RectInt[tileCount * 2];
        double sliceStart = Time.realtimeSinceStartupAsDouble;
        int pixel = 0;
        for (int y = 0; y < fogTextureHeight; y++)
        {
            int blockY = y / BlockSize;
            for (int x = 0; x < fogTextureWidth; x++)
            {
                int tile = _cachedLUT[pixel++];
                if ((uint)tile >= (uint)tileCount) tile = 0;
                // Separate the two halves so a seam tile doesn't dirty the entire map width.
                int slot = tile * 2 + (x < fogTextureWidth / 2 ? 0 : 1);
                int blockX = x / BlockSize;
                RectInt bounds = allBounds[slot];
                if (bounds.width == 0)
                    bounds = new RectInt(blockX, blockY, 1, 1);
                else if (blockX < bounds.xMin || blockX >= bounds.xMax || blockY >= bounds.yMax)
                {
                    int minX = Mathf.Min(bounds.xMin, blockX);
                    bounds = new RectInt(minX, bounds.yMin, Mathf.Max(bounds.xMax, blockX + 1) - minX,
                        blockY + 1 - bounds.yMin);
                }
                allBounds[slot] = bounds;
            }
            if (Time.realtimeSinceStartupAsDouble - sliceStart >= .004)
            {
                yield return null;
                sliceStart = Time.realtimeSinceStartupAsDouble;
            }
        }
        tileBlockBounds = allBounds;
        buildBlockBoundsRoutine = null;
    }

    private void DispatchOverlay(int kernel, HashSet<int> dirtyTiles)
    {
        int blockColumns = (fogTextureWidth + BlockSize - 1) / BlockSize;
        int blockRows = (fogTextureHeight + BlockSize - 1) / BlockSize;
        int maxPartialBlocks = Mathf.Min(65535, blockColumns * blockRows / 2);
        bool partial = dirtyTiles != null && tileBlockBounds != null && maxPartialBlocks > 0;
        if (partial)
        {
            dirtyBlocks.Clear();
            blockIds.Clear();
            foreach (int tile in dirtyTiles)
            {
                if ((uint)tile >= (uint)(tileBlockBounds.Length / 2)) continue;
                for (int half = 0; half < 2 && partial; half++)
                {
                    RectInt bounds = tileBlockBounds[tile * 2 + half];
                    for (int y = bounds.yMin; y < bounds.yMax && partial; y++)
                    for (int x = bounds.xMin; x < bounds.xMax; x++)
                    {
                        if (!blockIds.Add(y * blockColumns + x)) continue;
                        if (dirtyBlocks.Count >= maxPartialBlocks)
                        {
                            partial = false;
                            break;
                        }
                        dirtyBlocks.Add(new Vector2Int(x * BlockSize, y * BlockSize));
                    }
                }
                if (!partial) break;
            }
            if (partial && dirtyBlocks.Count == 0) return;
        }

        int needed = partial ? dirtyBlocks.Count : 1;
        if (_blockBuffer == null || !_blockBuffer.IsValid() || _blockBuffer.count < needed)
            EnsureBuffer(ref _blockBuffer, Mathf.NextPowerOfTwo(needed), sizeof(int) * 2);
        if (partial) _blockBuffer.SetData(dirtyBlocks, 0, 0, needed);
        overlayComputeShader.SetBuffer(kernel, "_DirtyBlocks", _blockBuffer);
        overlayComputeShader.SetInt("_UseDirtyBlocks", partial ? 1 : 0);
        if (partial) overlayComputeShader.Dispatch(kernel, BlockSize / 8, BlockSize / 8, needed);
        else overlayComputeShader.Dispatch(kernel, (fogTextureWidth + 7) / 8, (fogTextureHeight + 7) / 8, 1);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        PerformanceBenchmarkRunner.RecordTerrainOverlayDispatch(partial);
#endif
    }
    
    private void CreateOverlayTextures()
    {
        // Create fog mask texture (R8 - single channel for visibility)
        if (_fogMaskTexture != null)
        {
            _fogMaskTexture.Release();
        }
        _fogMaskTexture = new RenderTexture(fogTextureWidth, fogTextureHeight, 0, RenderTextureFormat.R8)
        {
            enableRandomWrite = true,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Repeat,
            name = "FogMaskTexture"
        };
        EnsureTextureCreated(_fogMaskTexture, Color.white);
        
        // Create ownership overlay texture (RGBA32 - full color overlay)
        if (_mapModeOverlayTexture != null)
        {
            _mapModeOverlayTexture.Release();
        }
        _mapModeOverlayTexture = new RenderTexture(fogTextureWidth, fogTextureHeight, 0, RenderTextureFormat.ARGB32)
        {
            enableRandomWrite = true,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Repeat,
            name = "MapModeOverlayTexture"
        };
        EnsureTextureCreated(_mapModeOverlayTexture, Color.clear);
    }

    private bool EnsureTextureCreated(RenderTexture texture, Color initialColor)
    {
        if (texture == null || texture.IsCreated()) return true;
        if (!texture.Create())
        {
            Debug.LogError($"[TerrainOverlayGPU] Could not create {texture.name}.", this);
            return false;
        }
        var previousTarget = RenderTexture.active;
        RenderTexture.active = texture;
        GL.Clear(true, true, initialColor);
        RenderTexture.active = previousTarget;
        return true;
    }
    private static bool EnsureBuffer(ref ComputeBuffer buffer, int count, int stride)
    {
        if (buffer != null && buffer.IsValid() && buffer.count == count) return false;
        buffer?.Release();
        buffer = new ComputeBuffer(count, stride);
        return true;
    }

    private static void GetUploadSpan(HashSet<int> dirtyTiles, int length, out int start, out int count)
    {
        start = 0;
        count = length;
        if (dirtyTiles == null) return;
        int first = length;
        int last = -1;
        foreach (int tile in dirtyTiles)
        {
            if ((uint)tile >= (uint)length) continue;
            if (tile < first) first = tile;
            if (tile > last) last = tile;
        }
        if (last < first)
        {
            count = 0;
            return;
        }
        start = first;
        count = last - first + 1;
    }

    private void EnsureLutBuffer()
    {
        if (_lutBuffer != null && _lutBuffer.IsValid()) return;
        EnsureBuffer(ref _lutBuffer, _cachedLUT.Length, sizeof(int));
        _lutBuffer.SetData(_cachedLUT);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        PerformanceBenchmarkRunner.RecordTerrainOverlayLutUpload();
#endif
    }

    private void EnsureFogIntCache(int tileCount)
    {
        if (_fogIntCache == null || _fogIntCache.Length != tileCount)
        {
            _fogIntCache = new int[tileCount];
        }
    }
    
    private void UpdateFogMask(HashSet<int> dirtyTiles)
    {
        if (overlayComputeShader == null) return;
        
        int kernel = overlayComputeShader.FindKernel("UpdateFogMask");
        if (kernel < 0)
        {
            Debug.LogWarning("[TerrainOverlayGPU] UpdateFogMask kernel not found!");
            return;
        }
        
        // Set buffers
        overlayComputeShader.SetBuffer(kernel, "_PixelToTileLUT", _lutBuffer);
        overlayComputeShader.SetBuffer(kernel, "_FogByTile", _fogBuffer);
        
        // Set output texture
        overlayComputeShader.SetTexture(kernel, "_FogMask", _fogMaskTexture);
        
        // Set parameters
        overlayComputeShader.SetInt("_Width", fogTextureWidth);
        overlayComputeShader.SetInt("_Height", fogTextureHeight);
        overlayComputeShader.SetInt("_TileCount", _fogBuffer.count);
        
        DispatchOverlay(kernel, dirtyTiles);
    }
    
    private void UpdateMapModeOverlay(HashSet<int> dirtyTiles)
    {
        if (overlayComputeShader == null) return;
        
        int kernel = overlayComputeShader.FindKernel("UpdateMapModeOverlay");
        if (kernel < 0)
        {
            Debug.LogWarning("[TerrainOverlayGPU] UpdateMapModeOverlay kernel not found!");
            return;
        }
        
        // Set buffers
        overlayComputeShader.SetBuffer(kernel, "_PixelToTileLUT", _lutBuffer);
        overlayComputeShader.SetBuffer(kernel, "_MapColorByTile", _mapColorBuffer);
        
        // Set output texture
        overlayComputeShader.SetTexture(kernel, "_MapModeOverlay", _mapModeOverlayTexture);
        
        // Set parameters
        overlayComputeShader.SetInt("_Width", fogTextureWidth);
        overlayComputeShader.SetInt("_Height", fogTextureHeight);
        overlayComputeShader.SetInt("_TileCount", _mapColorBuffer.count);
        overlayComputeShader.SetInt("_MapModeActive", _mapModeActive ? 1 : 0);
        
        DispatchOverlay(kernel, dirtyTiles);
    }
    
    private void CancelBlockBoundsBuild()
    {
        if (buildBlockBoundsRoutine == null) return;
        StopCoroutine(buildBlockBoundsRoutine);
        buildBlockBoundsRoutine = null;
    }

    private void ReleaseResources()
    {
        CancelBlockBoundsBuild();
        tileBlockBounds = null;
        DestroyOverlayTextures();
        _fogBuffer?.Release();
        _fogBuffer = null;

        _mapColorBuffer?.Release();
        _mapColorBuffer = null;

        _lutBuffer?.Release();
        _lutBuffer = null;
        _blockBuffer?.Release();
        _blockBuffer = null;
    }

    private void DestroyOverlayTextures()
    {
        if (_fogMaskTexture != null)
        {
            _fogMaskTexture.Release();
            Destroy(_fogMaskTexture);
            _fogMaskTexture = null;
        }
        
        if (_mapModeOverlayTexture != null)
        {
            _mapModeOverlayTexture.Release();
            Destroy(_mapModeOverlayTexture);
            _mapModeOverlayTexture = null;
        }
    }
}
