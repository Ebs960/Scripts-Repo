using UnityEngine;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.InputSystem;
using UnityEngine.Serialization;
using HD = UnityEngine.Rendering.HighDefinition;

/// <summary>
/// Burst job that fills a BiomeIndexMap texture (RGBAFloat) from pre-computed tile data.
/// R = surface slice, G = biome, B = Mountain mask, A = Mountain prominence.
/// Storing the biome index directly avoids the lossy SliceToBiomeMap reverse lookup
/// which fails when multiple biomes share the same surface family/slice.
/// </summary>
[BurstCompile]
struct FillBiomeIndexMapJob : IJobParallelFor
{
    [ReadOnly] public NativeArray<int> lut;
    [ReadOnly] public NativeArray<int> tileSliceIndex;
    [ReadOnly] public NativeArray<int> tileBiomeIndex;
    [ReadOnly] public NativeArray<float2> tileMountainData;
    public NativeArray<float4> pixels;
    [ReadOnly] public NativeArray<float> tileHillMask;
    public NativeArray<float> hillMaskPixels;

    public void Execute(int i)
    {
        int tileIndex = lut[i];
        if (tileIndex >= 0 && tileIndex < tileSliceIndex.Length)
        {
            pixels[i] = new float4(
                tileSliceIndex[tileIndex], tileBiomeIndex[tileIndex],
                tileMountainData[tileIndex].x, tileMountainData[tileIndex].y);
            hillMaskPixels[i] = tileHillMask[tileIndex];
        }
        else
        {
            pixels[i] = new float4(0f, 0f, 0f, 0f);
            hillMaskPixels[i] = 0f;
        }
    }
}

/// <summary>
/// Burst job that encodes a tile-index LUT into an RGB24 texture (3 bytes per pixel).
/// </summary>
[BurstCompile]
struct EncodeLUTTextureJob : IJobParallelFor
{
    [ReadOnly] public NativeArray<int> lut;
    [NativeDisableParallelForRestriction]
    public NativeArray<byte> pixels;

    public void Execute(int i)
    {
        int tileIndex = lut[i];
        int offset = i * 3;
        pixels[offset]     = (byte)(tileIndex & 0xFF);
        pixels[offset + 1] = (byte)((tileIndex >> 8) & 0xFF);
        pixels[offset + 2] = (byte)((tileIndex >> 16) & 0xFF);
    }
}

public enum TerrainDebugMode
{
    [InspectorName("Off - Normal Terrain Rendering")] Off = 0,
    [InspectorName("1 - Raw Surface Albedo")] RawSurfaceAlbedo = 1,
    [InspectorName("2 - Substrate Albedo")] SubstrateAlbedo = 2,
    [InspectorName("3 - Final Unlit Albedo")] FinalUnlitAlbedo = 3,
    [InspectorName("4 - Simple Campaign Lit")] SimpleCampaignLit = 4,
    [InspectorName("5 - Surface Slice / Biome Index")] SliceAndBiomeIndex = 5,
    [InspectorName("6 - World Normal")] WorldNormal = 6,
    [InspectorName("7 - Mask Map RGB")] MaskMap = 7,
    [InspectorName("8 - Raw Metallic Channel")] RawMetallic = 8,
    [InspectorName("9 - Raw AO Channel")] RawAO = 9,
    [InspectorName("10 - Raw Smoothness Channel")] RawSmoothness = 10,
    [InspectorName("11 - Computed PBR Values")] ComputedPBR = 11,
    [InspectorName("12 - Macro Surface Normal")] MacroSurfaceNormal = 12,
    [InspectorName("13 - Mountain Profile")] MountainProfile = 13,
    [InspectorName("14 - Mountain Rock Blend")] MountainRockBlend = 14
}

/// <summary>
/// Chunk-based stepped-hex campaign terrain renderer with SurfaceFamily texture-array
/// materials, world wrapping, water integration, season masks, and exact mesh picking.
/// PlanetTextureBaker remains responsible for minimap and tile lookup data only.
/// </summary>
public partial class HexMapChunkManager : MonoBehaviour
{


    [Header("References")]
    // Minimap/flat-map coloring is fixed to default biome colors (BiomeColorHelper).
    // Keep visuals deterministic and avoid multiple competing "color provider" assets.
    [SerializeField] private ComputeShader textureBakerComputeShader;
    [SerializeField]
    [Tooltip("Production stepped terrain shader. Must support _BiomeIndexMap, biome texture arrays, and _BiomeCount.")]
    private Shader terrainShader;
    [SerializeField] private BiomeVisualDatabase biomeVisualDatabase;
    public BiomeVisualDatabase BiomeVisuals=>biomeVisualDatabase;
    [Header("Vegetation")]
    [SerializeField] private VegetationDatabase vegetationDatabase;
    [SerializeField] private VegetationQualityProfile vegetationQualityProfile;
    private CampaignVegetationRenderer vegetationRenderer;
    private VegetationLighting _vegetationLighting = VegetationLighting.Default;
    [SerializeField]
    [Tooltip("Clear cached SurfaceFamily texture arrays before rebuilding terrain materials.")]
    private bool clearSurfaceLibraryCacheBeforeBuild = true;
    [SerializeField]
    [Tooltip("Ice surface texture database (albedos, normals, tints, tiling) for lake and river freeze visuals. " +
             "Must match the IceSurfaceDatabase assigned to ClimateManager.")]
    private IceSurfaceDatabase iceSurfaceDatabase;

    [Header("Campaign Terrain Style")]
    [SerializeField]
    [Tooltip("Optional presentation profile. While it is assigned and lists the current planet type, its values replace the " +
             "matching legacy settings on this component (heights, hill shape, hex geometry, lighting, seasonal strength). " +
             "Leave empty to keep the legacy terrain look everywhere.")]
    private CampaignTerrainStyleProfile campaignTerrainStyle;
    [SerializeField]
    [Tooltip("Setting groups for which this component's own values win over the active profile. " +
             "Nothing by default, so serialized prefab values never silently override the profile.")]
    private CampaignTerrainStyleOverride managerOverrides = CampaignTerrainStyleOverride.None;

    [Header("Modular Mountains (manager override)")]
    [SerializeField] private bool enableAdjacencyBasedMountains;
    [SerializeField] private MountainModelDatabase mountainModelDatabase;
    [SerializeField, Min(0f)] private float modularMountainFoundationOffset = 0.20f;
    [SerializeField, Min(0f)] private float openEdgeBurialDepth = 0.03f;
    [SerializeField, Min(0f)] private float interiorSummitVariationStrength = 0.15f;
    [SerializeField, Range(0f, 1f)] private float mountainRockTextureContribution = 0.40f;
    [SerializeField, Range(0f, 1f)] private float mountainNormalMapContribution = 0.50f;
    [SerializeField, Range(0f, 1f)] private float mountainBiomeMaterialBlending = 0.30f;
    [SerializeField] private bool dynamicMountainSnow = true;
    [SerializeField] private MountainVisualRenderer mountainVisualRenderer;

    [Header("Orbit Overlay")]
    [Tooltip("Shader used for the transparent orbit highlight overlay mesh (auto-found if null).")]
    [SerializeField] private Shader orbitOverlayShader;

    [Header("Texture Settings")]
    [Tooltip("Width of biome texture arrays (used for shader arrays and baking).")]
    [SerializeField] private int textureWidth = 2048;
    [Tooltip("Height of biome texture arrays (used for shader arrays and baking). Use 2048 for 2048x2048 RGBA32 arrays.")]
    [SerializeField] private int textureHeight = 2048;
    [Header("Chunk Settings")]
    [Tooltip("Number of chunk columns (X axis). More columns = finer wrap granularity.")]
    [SerializeField] private int chunksX = 8;
    [Tooltip("Number of chunk rows (Z axis).")]
    [SerializeField] private int chunksZ = 4;
    [Header("Hex Terrain Geometry (legacy / manager override)")]
    [Range(0.90f, 1f)]
    [SerializeField]
    [FormerlySerializedAs("steppedHexTopScale")]
    [Tooltip("Hex Geometry group. Superseded by an active Campaign Terrain Style profile unless Manager Overrides lists Hex Geometry.")]
    private float hexTopScale = 1f;

    [Range(0f, 0.15f)]
    [SerializeField]
    [Tooltip("Width of the visual hex-top bevel as a fraction of the full gameplay hex radius.")]
    [FormerlySerializedAs("steppedBevelWidth")]
    private float bevelWidth = 0.035f;

    [Min(0f)]
    [SerializeField]
    [Tooltip("Vertical drop from the flat top to the outer edge of the hex-top bevel.")]
    [FormerlySerializedAs("steppedBevelDrop")]
    private float bevelDrop = 0.025f;

    [Header("Elevation Heights (legacy / manager override)")]
    [FormerlySerializedAs("steppedFlatHeightAboveSea")]
    [Tooltip("Elevation Heights group. Superseded by an active Campaign Terrain Style profile unless Manager Overrides lists Elevation Heights.")]
    [SerializeField] private float flatHeightAboveSea = 0.75f;
    [FormerlySerializedAs("steppedHillHeightAboveSea")]
    [SerializeField] private float hillHeightAboveSea = 1.2f;
    [FormerlySerializedAs("steppedMountainHeightAboveSea")]
    [SerializeField] private float mountainHeightAboveSea = 1.5f;

    [Header("Hill Height Variation (legacy / manager override)")]
    [SerializeField] private bool enableHillHeightVariation = true;
    [Tooltip("Elevation Heights group.")]
    [SerializeField, Range(0f, 2f)] private float hillHeightVariation = 0.4f;
    [Tooltip("Hill Shape group. Superseded by an active Campaign Terrain Style profile unless Manager Overrides lists Hill Shape.")]
    [SerializeField, Min(1f)] private float hillHeightVariationWorldScale = 24f;
    [SerializeField, Range(0f, 1f)] private float hillHeightVariationSecondaryStrength = 0.05f;
    [SerializeField, Min(1f)] private float hillHeightVariationSecondaryScale = 8f;
    [SerializeField] private int hillHeightVariationSeed = 7331;
    [Tooltip("Elevation Heights group.")]
    [SerializeField, Min(0.1f)] private float minimumFlatToHillStep = 1.5f;
    [Tooltip("Elevation Heights group.")]
    [SerializeField, Min(0.1f)] private float minimumHillToMountainStep = 1.5f;

    [Header("Mountain Height Variation")]
    [SerializeField] private bool enableMountainHeightVariation = true;
    [Tooltip("Elevation Heights group. Superseded by an active Campaign Terrain Style profile unless Manager Overrides lists Elevation Heights.")]
    [SerializeField, Range(0f, 3f)] private float mountainHeightVariation = 1.75f;
    [SerializeField, Min(1f)] private float mountainHeightVariationWorldScale = 14f;
    [SerializeField, Range(0f, 1f)] private float mountainHeightVariationSecondaryStrength = 0.25f;
    [SerializeField, Min(1f)] private float mountainHeightVariationSecondaryScale = 6f;
    [SerializeField] private int mountainHeightVariationSeed = 19081;

    [Header("Terrain Top Shape")]
    [SerializeField] private bool enableSurfaceUndulation = true;
    [SerializeField, Range(0f, 1f)]
    [Tooltip("Small vertical relief applied to the top surface of each terrain tier. Does not change gameplay elevation tier. " +
             "Hill Shape group: superseded by an active Campaign Terrain Style profile unless Manager Overrides lists Hill Shape.")]
    private float surfaceUndulationStrength = 0.32f;
    [SerializeField, Min(0.1f)]
    [Tooltip("Larger value = broader/slower rolling terrain.")]
    private float surfaceUndulationWorldScale = 18f;
    [SerializeField, Range(0f, 1f)]
    [Tooltip("Adds subtle smaller-scale macro variation. Hill Shape group.")]
    private float surfaceUndulationSecondaryStrength = 0.06f;
    [SerializeField, Min(0.1f)]
    [Tooltip("Larger value = broader/slower rolling terrain.")]
    private float surfaceUndulationSecondaryWorldScale = 7f;
    [SerializeField, Range(0f, 1f)]
    [Tooltip("Reduces curvature near the bevel to preserve clean stepped edges.")]
    private float surfaceEdgeFalloff = 0.25f;
    [SerializeField] private int surfaceUndulationSeed = 1337;
    [SerializeField, Range(1, 4)]
    [Tooltip("Geometry density used only for curved tile tops. Hex Geometry group.")]
    private int topSubdivision = 2;
    [SerializeField, Range(2, 8)]
    [Tooltip("Geometry density used only for Mountain tile tops. Hex Geometry group.")]
    private int mountainTopSubdivision = 3;

    [Header("Mountain Shape")]
    [SerializeField] private bool enableMountainShape = true;
    [SerializeField, Range(0f, 6f)] private float mountainPeakHeightShoulder = 0.85f;
    [SerializeField, Range(0f, 8f)] private float mountainPeakHeightSummit = 2.2f;
    [SerializeField, Range(0.2f, 1f)] private float mountainRidgeLengthShoulder = 0.95f;
    [SerializeField, Range(0.2f, 1f)] private float mountainRidgeLengthSummit = 0.90f;
    [SerializeField, Range(0.1f, 1f)] private float mountainRidgeWidthShoulder = 0.78f;
    [SerializeField, Range(0.1f, 1f)] private float mountainRidgeWidthSummit = 0.60f;
    [SerializeField, Range(0.3f, 3f)] private float mountainPeakSharpnessShoulder = 0.9f;
    [SerializeField, Range(0.3f, 3f)] private float mountainPeakSharpnessSummit = 1.2f;
    [SerializeField, Range(0f, 0.25f)] private float mountainShapeAsymmetry = 0.16f;
    [SerializeField, Range(0.4f, 0.95f)] private float mountainBoundaryFalloffStart = 0.65f;

#if UNITY_EDITOR
    private void OnValidate()
    {
        hillHeightVariationWorldScale = Mathf.Max(1f, hillHeightVariationWorldScale);
        hillHeightVariationSecondaryScale = Mathf.Max(1f, hillHeightVariationSecondaryScale);
        mountainHeightVariationWorldScale = Mathf.Max(1f, mountainHeightVariationWorldScale);
        mountainHeightVariationSecondaryScale = Mathf.Max(1f, mountainHeightVariationSecondaryScale);
        minimumFlatToHillStep = Mathf.Max(0.1f, minimumFlatToHillStep);
        minimumHillToMountainStep = Mathf.Max(0.1f, minimumHillToMountainStep);
        surfaceUndulationWorldScale = Mathf.Max(0.1f, surfaceUndulationWorldScale);
        surfaceUndulationSecondaryWorldScale = Mathf.Max(0.1f, surfaceUndulationSecondaryWorldScale);
        topSubdivision = Mathf.Clamp(topSubdivision, 1, 4);
        mountainTopSubdivision = Mathf.Clamp(mountainTopSubdivision, 2, 8);
        if (!Application.isPlaying || chunks == null || grid == null || !grid.IsBuilt)
            return;

        RefreshTerrainPresentation();
    }
#endif

    [Header("Seafloor Heights")]
    [FormerlySerializedAs("steppedOceanDepthBelowSea")]
    [Min(0f)] [SerializeField] private float oceanFloorDepthBelowSea = 2f;
    [FormerlySerializedAs("steppedAbyssalDepthBelowSea")]
    [Min(0f)] [SerializeField] private float abyssalDepthBelowSea = 3.5f;
    [FormerlySerializedAs("steppedTrenchDepthBelowSea")]
    [Min(0f)] [SerializeField] private float trenchDepthBelowSea = 5.5f;

    [Min(0f)]
    [SerializeField]
    [FormerlySerializedAs("steppedSeamDepth")]
    private float seamDepth = 0.08f;

    [Header("Terrain Placement")]
    [Tooltip("Chunk-parent Y baseline in terrain-manager space. Mesh vertices store rendered world Y minus this value, so the baseline is applied exactly once.")]
    [SerializeField] private float flatY = 0f;

    [Header("Biome Visual Modifiers")]
    [Range(0f, 1f)]
    [SerializeField] private float globalSnowAmount = 0f;
    [Min(0.01f)]
    [SerializeField] private float globalSnowTransitionDuration = 3f;

    [Header("Terrain Appearance Layers")]
    [SerializeField] private bool enableSeasonalSnow = true;
    [SerializeField] private bool enableWetnessVisuals = true;
    [SerializeField] private bool enableFreezeVisuals = true;
    [SerializeField] private bool enableSeasonalColorVariation = true;
    [SerializeField] private bool enableTerrainFogVisuals = true;
    [SerializeField] private bool enableMapModeOverlay = true;
    [SerializeField] private bool enableTerrainHighlights = true;
    [Range(0f, 0.10f)]
    [Tooltip("Seasonal Response group. Superseded by an active Campaign Terrain Style profile unless Manager Overrides lists Seasonal Response.")]
    [SerializeField] private float wetAlbedoDarkenMaximum = 0.10f;
    [Range(0f, 0.25f)]
    [Tooltip("Seasonal Response group.")]
    [SerializeField] private float seasonalColorStrength = 0.08f;
    [Tooltip("Development-only: display the owning SurfaceFamily albedo slice without lighting or overlays.")]
    [SerializeField] private bool forceRawTerrainAlbedo = false;
    [Header("Campaign Terrain Lighting (legacy / manager override)")]
    [Tooltip("Campaign Lighting group. Superseded by an active Campaign Terrain Style profile unless Manager Overrides lists Campaign Lighting.")]
    [Range(0f, 1f)] [SerializeField] private float campaignAmbientFloor = 0.29f;
    [Range(0f, 1f)] [SerializeField] private float campaignDirectionalStrength = 0.36f;
    [Range(0f, 1f)] [SerializeField] private float campaignAOStrength = 0.30f;
    [Tooltip("Optional campaign sun. RenderSettings.sun, then the brightest enabled directional light, are used when this is unset.")]
    [SerializeField] private Light campaignDirectionalLight;
    private bool terrainLightingAuditLogged;
    [Header("Material Channel Multipliers")]
    [Range(0f, 2f)]
    [SerializeField]
    [Tooltip("Multiplier applied to metallic channel from biome mask")]
    private float metallicMultiplier = 1.0f;
    [Range(0f, 2f)]
    [SerializeField]
    [Tooltip("Multiplier applied to AO channel from biome mask")]
    private float aoIntensity = 1.0f;
    [Range(0f, 2f)]
    [SerializeField]
    [Tooltip("Multiplier applied to smoothness channel from biome mask")]
    private float smoothnessMultiplier = 1.0f;

    [Header("Triplanar Settings")]
    [Tooltip("Triplanar tiling scale — controls how large biome textures appear on terrain. Lower = larger textures.")]
    [Range(0.01f, 5f)]
    [SerializeField] private float triplanarTiling = 2f;
    [Tooltip("Triplanar blend sharpness — higher values make the blend between projection axes sharper. Lower = smoother.")]
    [Range(1f, 20f)]
    [SerializeField] private float triplanarBlend = 6f;
    [SerializeField]
    [Tooltip("When true, use triplanar/hex-tiled sampling; when false, use simple Y-planar sampling.")]
    private bool useTriplanar = true;

    [Header("Normals & Biome Blending")]
    [Tooltip("Strength multiplier for biome normal maps (surface bump detail). Higher = more visible texture bumps.")]
    [Range(0f, 5f)]
    [SerializeField] private float biomeNormalStrength = 1.0f;
    [Tooltip("Radius (in texels) used for biome blending between neighboring biome slices")]
    [Range(0f, 16f)]
    [SerializeField] private float biomeBlendRadius = 4f;

    [Header("Wrap Settings")]
    [SerializeField] private bool enableWrap = true;
    [Tooltip("Buffer zone before wrap triggers (fraction of column width).")]
    [SerializeField] private float wrapBuffer = 0.5f;

    [Header("Debug")]
    [Tooltip("Logs wrap teleport events and key positions. Enable only when diagnosing wrap issues.")]
    [SerializeField] private bool debugWrap = false;
    [Tooltip("Logs additional per-column state when wrapping. Can be noisy.")]
    [SerializeField] private bool debugWrapVerbose = false;
    [Tooltip("Minimum seconds between non-teleport debug logs.")]
    [SerializeField] private float debugLogCooldownSeconds = 0.5f;
    private float _lastDebugLogTime = -999f;
    private int _wrapTeleportEvents = 0;

    [Header("Terrain Shader Debug")]
    [SerializeField]
    [Tooltip(
        "Selects a texture-authoritative production diagnostic. Raw Surface, Substrate, and Final Unlit " +
        "show successive albedo stages; Simple Campaign Lit adds the bounded production lighting. " +
        "The remaining modes inspect surface indices, normals, mask channels, and computed PBR values."
    )]
    private TerrainDebugMode terrainDebugMode = TerrainDebugMode.Off;

    [Header("Terrain Surface Probe")]
    [SerializeField]
    [Tooltip("When enabled, pressing the probe key logs the terrain tile under the cursor, its resolved surface family/slice, material multipliers, computed PBR values, and an AsyncGPUReadback sample of the runtime mask array slice at the exact rendered UV.")]
    private bool enableTerrainSurfaceProbe = false;
    [SerializeField]
    [Tooltip("Key used when Terrain Surface Probe is enabled to log the currently hovered terrain tile.")]
    private Key terrainSurfaceProbeKey = Key.P;

    private TerrainDebugMode _lastTerrainDebugMode = (TerrainDebugMode)(-999);

    private float _targetGlobalSnowAmount = 0f;
    private float _currentGlobalSnowAmount = 0f;
    private static readonly int _GlobalSnowAmountID = Shader.PropertyToID("_GlobalSnowAmount");

    [Header("Diagnostics")]
    [Tooltip("Logs the full transform parent chain when building chunks (helps find unexpected rotation/offset).")]
    [SerializeField] private bool logTransformChainOnBuild = true;
    [Tooltip("Logs whenever this manager's transform changes at runtime (position/rotation/scale).")]
    [SerializeField] private bool debugTransformChanges = false;
    [Tooltip("When enabled, logs detailed water/SDF diagnostics: pre-build tile counts, SDF seed counts, per-chunk mesh stats, post-build summary. Helps diagnose gaps or missing water.")]
    [SerializeField] private bool debugWaterVerbose = false;
    [Tooltip("Logs actual rendered center-height and visual-relief distributions after a build.")]
    [SerializeField] private bool debugTerrainRelief = false;
    private Vector3 _lastTransformPos;
    private Quaternion _lastTransformRot;
    private Vector3 _lastTransformScale;

    // NOTE: Hex grid overlay was removed - shader graph doesn't support it.
    // To add hex grid, create a separate HexGridOverlay script using line renderers or decals.

    [Header("Water Mesh System")]
    [Tooltip("Material for chunk-based water tiles (lakes, ocean, rivers). Assign SG_WaterTile material.")]
    [SerializeField] private Material waterMaterial;
    [Tooltip("Small Y offset above the computed water surface to prevent z-fighting with terrain.")]
    [SerializeField] private float waterYOffset = 0.01f;
    [Tooltip("Additional offset applied only to ocean/coast/seas water. Use a small negative value to keep shoreline water slightly below the coast mesh.")]
    [SerializeField] private float shorelineWaterOffset = 0.15f;
    [Tooltip("Manual world-space Y position for ocean water surface. Set this to sit just below your coastline terrain. Overrides the computed SeaLevelWorldY.")]
    [SerializeField] private float manualOceanWaterY = 4.5f;
    [Tooltip("When true, use manualOceanWaterY for ocean water height instead of PlanetGenerator.SeaLevelWorldY.")]
    [SerializeField] private bool useManualOceanWaterY = false;

    [Header("Ocean Plane (Fast, Water Everywhere)")]
    [Tooltip("When enabled, renders the ocean as one cheap plane mesh at sea level (low memory). Disable this if you want SDF-only water.")]
    [SerializeField] private bool enableOceanPlane = true;
    [Tooltip("Extra padding (in hex radii) beyond the grid extents for the ocean plane.")]
    [SerializeField] private float oceanPlanePaddingHex = 2f;

    [Header("Water Volume Columns (Minecraft-like)")]
    [Tooltip("When enabled, chunk water meshes include vertical side walls so water occupies visible 3D volume (like Minecraft columns).")]
    [SerializeField] private bool enableWaterVolumeColumns = true;
    [Tooltip("How far downward (world units) to extend water walls when bordering land (or missing neighbor).")]
    [SerializeField] private float waterVolumeDepth = 10f;
    [Tooltip("When false, only inland water (rivers/lakes) gets volume walls. Ocean remains a surface only (cheaper).")]
    [SerializeField] private bool waterVolumeIncludeOcean = false;
    [Tooltip("Minimum water height difference before we build a step wall between two water tiles.")]
    [SerializeField] private float waterVolumeStepEpsilon = 0.02f;

    [Header("Unified SDF Water Surface (All Water Types)")]
    [Tooltip("When enabled, ALL water (ocean, rivers, lakes) is rendered as one gap-free SDF/marching-squares mesh.\nThis replaces per-tile hex fan water entirely.")]
    [SerializeField] private bool enableContinuousRiverSurface = true;
    [Tooltip("Legacy toggle — kept for compatibility. When false, lakes fall back to per-tile hex fans.")]
    [SerializeField] private bool continuousWaterIncludesLakes = true;
    [Tooltip("When enabled, ocean tiles are also included in the unified SDF water mesh (gap-free ocean).\nWARNING: This can create a massive mesh (and memory spikes) on big maps. Prefer OceanPlane unless you explicitly want SDF-only water.")]
    [SerializeField] private bool continuousWaterIncludesOcean = false;
    [Tooltip("Resolution of the SDF field (higher = smoother edges, more CPU time).")]
    [SerializeField] private int riverSdfWidth = 512;
    [Tooltip("Resolution of the SDF field (higher = smoother edges, more CPU time).")]
    [SerializeField] private int riverSdfHeight = 256;
    [Tooltip("River half-width in hex radii. The visible water is slightly wider or narrower depending on its depth below the bank.")]
    [SerializeField] private float riverHalfWidthMultiplier = 0.36f;
    [Tooltip("Extra Y lift above sampled terrain height to avoid z-fighting.")]
    [SerializeField] private float riverSurfaceLift = 0.02f;
    [Min(0f)]
    [Tooltip("Small lift applied to every river and lake surface. Bank depth itself comes from the terrain style.")]
    [SerializeField] private float steppedInlandWaterSurfaceOffset = 0.04f;

    [Header("Inland Water Volume (3D Fill)")]
    [Tooltip("When enabled, the continuous inland water surface is extruded downward into a closed 3D mesh (top + walls + bottom) so rivers/lakes look filled in 3D space.")]
    [SerializeField] private bool extrudeInlandWaterToVolume = false;
    [Header("River Terrain Channel")]
    [SerializeField, Min(0f)] private float riverChannelCarveDepth = 0.45f;
    [SerializeField, Min(1f)] private float riverBankWidthMultiplier = 1.5f;
    [SerializeField, Range(0.05f, 1f)] private float riverBankSoftness = 0.55f;
    [Tooltip("How far downward (world units) to extrude the inland water mesh to create a filled volume.")]
    [SerializeField] private float inlandWaterVolumeDepth = 12f;

    // Continuous river mesh instance (lives under this manager)
    private GameObject _riverSurfaceObj;
    private Mesh _riverSurfaceMesh;
    private readonly HashSet<int> _solidFrozenWaterTiles = new HashSet<int>();

    [Header("Auto-Build")]
    [SerializeField] private bool preBuildOnPlanetReady = true;
    [Tooltip("Chunks processed per frame during batched build (higher = faster total time but more frame spikes).")]
    [SerializeField] private int chunksPerBatch = 4;
    [Tooltip("Tiles processed per frame when assigning tiles to chunks (higher = faster but more frame spikes).")]
    [SerializeField] private int tilesPerBatch = 2048;
    [Header("Profiling")]
    [Tooltip("When true, logs timing breakdowns for chunk build phases (useful for identifying hotspots).")]
    [SerializeField] private bool enableBuildProfiling = false;

    [Header("Season Masks")]
    [SerializeField] private bool enableSeasonMasks = false;

    // Chunk storage
    private HexMapChunk[,] chunks;
    private GameManager.PlanetLayerType currentViewLayer = GameManager.PlanetLayerType.Surface;
    private Transform[] columnParents;

    // Shared minimap/LUT and terrain material data.
    private PlanetTextureBaker.BakeResult bakeResult;
    private Material sharedMaterial;
    private Texture2D biomeIndexMap;
    private Texture2D hillMaskMap;
    // Cached inspector-backed runtime values for change detection
    private bool _lastUseTriplanar = true;
    private float _lastCliffTiling = -1f;
    private float _lastCliffStrength = -1f;
    private float _lastCliffSlopeThreshold = -1f;
    private float _lastCliffSlopeBlend = -1f;
    private Texture2D sliceToBiomeMap; // 1D texture: pixel[sliceIndex].r = biome index for dynamic parameters.
    private Texture2DArray biomeAlbedoArray;
    private Texture2DArray biomeNormalArray;
    private Texture2DArray biomeMaskArray;
    private Texture2DArray biomeEmissiveArray;
    private Texture2DArray biomeHeightArray;
    [SerializeField]
    [Tooltip("Optional texture array used for cliff/alpine surfaces. Assign a Texture2DArray with multiple cliff variants.")]
    private Texture2DArray cliffAlbedoArray;
    [SerializeField]
    [Tooltip("Optional detail normal array for cliffs. Assign a Texture2DArray matching `cliffAlbedoArray` depth.")]
    private Texture2DArray cliffNormalArray;

    [Header("Mountain Surface")]
    [SerializeField] private bool enableMountainRockBlend = true;
    [SerializeField, Range(0f, 1f)] private float mountainRockSlopeThreshold = 0.62f;
    [SerializeField, Range(0f, 0.4f)] private float mountainRockSlopeBlend = 0.14f;
    [SerializeField, Range(0f, 1f)] private float mountainRockStrength = 0.90f;
    [SerializeField, Range(0.01f, 30f)] private float mountainRockTiling = 12f;
    [SerializeField, Range(0f, 2f)] private float mountainNormalStrength = 1f;
    [SerializeField] private bool useMountainTriplanar = true;

    [Header("Cliff Settings")]
    [SerializeField]
    [Range(0.1f, 200f)]
    private float cliffTiling = 12f;
    [SerializeField]
    [Range(0f, 1f)]
    private float cliffStrength = 1f;
    [SerializeField]
    [Range(0f, 1f)]
    private float cliffSlopeThreshold = 0.5f;
    [SerializeField]
    [Range(0f, 1f)]
    private float cliffSlopeBlend = 0.2f;
    // Base surface mapping: x=startSlice, y=variantCount, z=surfaceIndex, w=forcedVariant
    private Vector4[] biomeSurfaceMapArray;
    // Mountain override mapping: x=startSlice, y=variantCount, z=surfaceIndex, w=forcedVariant
    private Vector4[] biomeMountainSurfaceMapArray;
    private Texture2D biomeSurfaceMapTexture;
    private Texture2D biomeEmissiveMapTexture;
    private Vector4[] biomeParamsArray;
    private Vector4[] biomeRoughnessOffsetsArray;
    private Dictionary<Biome, int> biomeIndexLookup;

    // Map dimensions
    private float mapWidth;
    private float mapHeight;
    private float columnWidth;

    // References
    private HexGrid grid;
    private PlanetGenerator planetGenerator;
    private Transform cameraTransform;
    private TerrainOverlayGPU terrainOverlayGPU;
    private TileSystem overlayTileSystem;

    private bool ShouldRunDiagnostics()
    {
        if (GameManager.Instance == null) return true;
        if (!GameManager.Instance.restrictDiagnosticsToFirstPlanet) return true;
        return planetGenerator != null && planetGenerator.planetIndex == 0;
    }

    // Tile to chunk mapping
    private Dictionary<int, HexMapChunk> tileToChunk = new Dictionary<int, HexMapChunk>();

    // Wrap registry: columnIndex -> GameObjects that need teleport when a column moves
    private Dictionary<int, HashSet<GameObject>> _wrapRegistryByColumn = new Dictionary<int, HashSet<GameObject>>();
    // Reverse lookup: GameObject -> columnIndex
    private Dictionary<GameObject, int> _objectToColumn = new Dictionary<GameObject, int>();

    // Ghost object system: lightweight renderer-only clones of registered objects at wrap edges
    private readonly Dictionary<GameObject, WrappedGhostVisual[]> _ghostObjects = new();
    private readonly Plane[] wrapPlanes = new Plane[6];
    private Camera wrapCamera;
    private Matrix4x4 wrapView;
    private readonly List<GameObject> expiredWrapObjects = new();
    internal int WrapRevision { get; private set; }
    private readonly HashSet<GameObject> _dynamicGhostSources = new HashSet<GameObject>();
    private readonly HashSet<GameObject> _staticGhostSources = new HashSet<GameObject>();
    private readonly HashSet<GameObject> _dirtyStaticGhostSources = new HashSet<GameObject>();
    // Static copies currently shown. Their transforms are written only when the source is dirty;
    // camera- and fog-dependent state (LOD level, renderer visibility) is refreshed separately.
    private readonly HashSet<WrappedGhostVisual> _activeStaticGhosts = new HashSet<WrappedGhostVisual>();
    private readonly HashSet<WrappedGhostVisual> _lodStaticGhosts = new HashSet<WrappedGhostVisual>();
    private bool _staticGhostStateDirty;
    // Canonical tile of every tile-registered object. Survives terrain rebuilds, which discard
    // the column registry, so registrations are restored from tile indices rather than positions.
    private readonly Dictionary<GameObject, (int planet, int tile)> _wrapTileRegistry = new Dictionary<GameObject, (int planet, int tile)>();
    private readonly List<GameObject> _wrapRegistryScratch = new List<GameObject>();
    public static long GhostTransformWrites;
    public void NotifyWrapObjectMoved(GameObject source) { if (source != null && _staticGhostSources.Contains(source)) _dirtyStaticGhostSources.Add(source); }
    private readonly HashSet<int> _ghostLeftSourceCols = new HashSet<int>();
    private readonly HashSet<int> _ghostRightSourceCols = new HashSet<int>();
    private Transform _ghostObjectContainer;

    // Seasonal mask sizing
    private int seasonMaskWidth;
    private int seasonMaskHeight;

    // Event subscriptions
    private PlanetGenerator _surfaceEventSource;
    private bool _subscribedToPlanetReady;

    // Coroutine tracking for async chunk building
    private Coroutine _buildCoroutine;
    private bool _geographicalRefreshPending;
    private NativeArray<int> pendingLut;
    private JobHandle pendingLutJob;

    // Public accessors (API compatible with FlatMapTextureRenderer)
        public float MapWidth => mapWidth;
    public HexGrid Grid => grid;
    public PlanetGenerator PlanetGenerator => planetGenerator;
    internal int GridChunkCountX => chunksX;
    internal int GridChunkCountZ => chunksZ;
    internal int ForestChunkCountX => chunks != null ? chunks.GetLength(0) : 0;
    internal int ForestChunkCountZ => chunks != null ? chunks.GetLength(1) : 0;
    internal bool IsForestLayerVisible => currentViewLayer != GameManager.PlanetLayerType.Orbit;
    internal HexMapChunk GetForestChunk(int x, int z)
    {
        if (chunks == null || x < 0 || z < 0 || x >= chunks.GetLength(0) || z >= chunks.GetLength(1))
            return null;
        return chunks[x, z];
    }

    internal HexMapChunk GetForestChunkForTile(int tileIndex)
    {
        return tileToChunk.TryGetValue(tileIndex, out HexMapChunk chunk) ? chunk : null;
    }

    internal void GetForestRenderTransforms(int chunkX, int chunkZ, List<Transform> transforms)
    {
        transforms.Clear();
        HexMapChunk chunk = GetForestChunk(chunkX, chunkZ);
        if (chunk != null) transforms.Add(chunk.transform);

        if (!ghostColumnsCreated || chunkZ < 0 || chunkZ >= chunksZ)
            return;

        var left = ghostColumnsLeft[chunkX];
        var right = ghostColumnsRight[chunkX];
        if (left && left.gameObject.activeSelf && chunkZ < left.childCount) transforms.Add(left.GetChild(chunkZ));
        if (right && right.gameObject.activeSelf && chunkZ < right.childCount) transforms.Add(right.GetChild(chunkZ));
    }
    internal float HexTopScale => Style.hexTopScale;
    internal float BevelWidth => Style.bevelWidth;
    internal float BevelDrop => Style.bevelDrop;
    internal float SeamDepth => seamDepth;
    internal int TopSubdivision => Mathf.Clamp(Style.topSubdivision, 1, 4);
    internal Transform GetColumnParentForTile(int tileIndex)
    {
        if (columnParents == null || grid == null || tileIndex < 0 || tileIndex >= grid.TileCount ||
            columnWidth <= 0.001f)
            return null;
        int column = Mathf.Clamp(
            Mathf.FloorToInt((grid.tileCenters[tileIndex].x + mapWidth * 0.5f) / columnWidth),
            0, columnParents.Length - 1);
        return columnParents[column];
    }

    /// <summary>Finer tops around rivers, so the carved channel and its waterline are smooth curves.</summary>
    private const int RiverTopSubdivision = 6;

    internal int GetTopSubdivision(int tileIndex, int lod = 0)
    {
        int subdivision = TopSubdivision;
        var profile = Style.profileActive ? _activeStyle : null;
        if (profile && TryGetTile(tileIndex, out var land))
        {
            Vector3Int detail = land.elevationTier == ElevationTier.Mountain ? profile.mountainDetail :
                !land.isLand || land.isLake ? profile.oceanDetail : land.isHill ? profile.hillDetail :
                land.biome == Biome.Plains ? profile.plainsDetail : profile.flatlandDetail;
            if (land.isLand && !land.isMountain && UsesGeographicalElevation && EnsureGeographicalElevation())
            {
                float elevation = _geographicalCenters[tileIndex] - GetOceanWaterSurfaceY();
                if (elevation >= profile.regionalHighlandHeight) detail = elevation >= profile.regionalPlateauHeight ? profile.foothillDetail : profile.highlandDetail;
                if (_geographicalCoastDistance[tileIndex] == 1 || _geographicalLakeDistance[tileIndex] == 1)
                    detail = Vector3Int.Max(detail, profile.coastDetail);
            }
            // The waterline wanders into the first water tile, so both sides carry the coastal budget.
            else if (UsesGeographicalElevation && Shoreline != null && Shoreline.IsBoundary(tileIndex)) detail = Vector3Int.Max(detail, profile.coastDetail);
            if (RiverCourses != null && RiverCourses.IsNearRiver(tileIndex)) detail = Vector3Int.Max(detail, profile.riverDetail);
            if (land.cliffEdgeMask != 0) detail = Vector3Int.Max(detail, profile.cliffHorizontalDetail);
            return CampaignTerrainStyleProfile.Subdivision(detail,lod);
        }
        if (planetGenerator != null && planetGenerator.data != null &&
            planetGenerator.data.TryGetValue(tileIndex, out HexTileData tile))
        {
            if (Style.profileActive && tile.cliffEdgeMask != 0) subdivision = Mathf.Max(6, subdivision);
            if (UsesGeographicalElevation && _geographicalCoastDistance != null &&
                (_geographicalCoastDistance[tileIndex] == 1 || _geographicalLakeDistance[tileIndex] == 1))
                subdivision = Mathf.Max(6, subdivision);
            if (tile.elevationTier == ElevationTier.Mountain)
                subdivision = Mathf.Clamp(Style.mountainTopSubdivision, 2, 8);
            else if (UsesSoftTerraceForTile(tileIndex, tile))
                subdivision = Mathf.Max(subdivision, 4);
        }
        return RiverCourses != null && RiverCourses.IsNearRiver(tileIndex)
            ? Mathf.Max(subdivision, RiverTopSubdivision)
            : subdivision;
    }
    public float MapHeight => mapHeight;
    public bool IsBuilt => chunks != null;
    public Texture MapTexture => bakeResult.texture;
    public int[] LUT => bakeResult.lut;
    public int LUTWidth => bakeResult.width;
    public int LUTHeight => bakeResult.height;
    public Material SharedMaterial => sharedMaterial;
    public float FlatY => flatY;
    public bool WrapEnabled => enableWrap;

    // Collider for WorldPicker (uses MeshCollider for proper UV support)
    bool terrainPickingReady;

    // Per-layer picking colliders (flat meshes at the correct Y for parallax-free picking)
    private Collider waterPickingCollider;
    public Collider WaterPickingCollider => waterPickingCollider;
    private Collider orbitPickingCollider;
    public Collider OrbitPickingCollider => orbitPickingCollider;

    // Orbit highlight overlay (flat transparent mesh at orbit height)
    private GameObject orbitOverlayObj;
    private Material orbitOverlayMaterial;
    public Material OrbitOverlayMaterial => orbitOverlayMaterial;

    // Water surface highlight overlay (flat transparent mesh at water level)
    private GameObject waterSurfaceOverlayObj;
    private Material waterSurfaceOverlayMaterial;
    public Material WaterSurfaceOverlayMaterial => waterSurfaceOverlayMaterial;

    #region Campaign Terrain Style

    /// <summary>
    /// Effective presentation values for the current planet. Legacy fields are copied
    /// verbatim when no profile applies, so readers never need to know which is active.
    /// </summary>
    private struct TerrainStyleValues
    {
        public bool profileActive, regionalHills, hillCrown, smoothTopNormals, modularMountains, dynamicMountainSnow;
        public float hillCrownHeight, hillCrownSharpness, hillLocalReliefInfluence;
        public float flatHeightAboveSea, hillHeightAboveSea, mountainHeightAboveSea;
        public float modularMountainFoundationOffset, openEdgeBurialDepth, interiorSummitVariationStrength;
        public float mountainRockTextureContribution, mountainNormalMapContribution, mountainBiomeMaterialBlending;
        public MountainModelDatabase mountainModelDatabase;
        public float hillHeightVariation, mountainHeightVariation;
        public float minimumFlatToHillStep, minimumHillToMountainStep;
        public float regionalLandRelief, regionalLandReliefScaleHexes, smoothLandTransitionLimit;
        public float riverMinimumDepth, riverMaximumDepth;
        public float hillVariationWorldScale, hillVariationSecondaryStrength, hillVariationSecondaryScale;
        public float surfaceUndulationStrength, surfaceUndulationSecondaryStrength;
        public float hexTopScale, bevelWidth, bevelDrop, softTerraceTransitionStart;
        public int topSubdivision, mountainTopSubdivision;
        public float ambientFloor, directionalStrength, aoStrength;
        public Color skyAmbientColor, groundAmbientColor;
        public float wrapLighting, specularStrength, heightShadingStrength;
        public float sunShadowStrength, minimumSunElevation;
        public float macroBrightnessVariation, macroSaturationVariation, macroVariationScaleHexes;
        public float seasonalColorStrength, wetAlbedoDarkenMaximum;
    }

    private TerrainStyleValues _style;
    private bool _styleResolved;
    private CampaignTerrainStyleProfile _activeStyle;
    private float _hexRadius = 1f;
    private float _gridPeriodX;
    private RiverCourseMap _riverCourses;
    private float[] _regionalReliefCache;
    private bool[] _regionalReliefCached;
    private float[] _geographicalCenters, _geographicalWater, _geographicalFoundations, _geographicalCorners;
    private float[] _geographicalGenerated, _geographicalContinental, _geographicalRegional, _geographicalLocal;
    private int[] _geographicalCoastDistance, _geographicalRiverDistance, _geographicalLakeDistance;

    /// <summary>River centerlines shared by terrain carving and the water mesh. Reset to null when tiles change.</summary>
    private RiverCourseMap RiverCourses
    {
        get
        {
            if (_riverCourses == null && grid != null && grid.IsBuilt && planetGenerator != null && planetGenerator.data != null)
                _riverCourses = new RiverCourseMap(grid, planetGenerator.data, (index, tile) => GetTileWaterSurfaceY(index, tile), enableWrap, RiverChannelRadius * 0.72f);
            return _riverCourses;
        }
    }

    /// <summary>Distance from a river centerline at which its channel meets undisturbed ground.</summary>
    private float RiverChannelRadius =>
        grid.GetLookupData().s * Mathf.Min(0.8f, Mathf.Max(0.01f, riverHalfWidthMultiplier) * riverBankWidthMultiplier);

    // Per-biome style data pushed through dedicated uniforms (never through _BiomeParams).
    private Vector4[] campaignBiomeBaseColors;
    private Vector4[] campaignBiomeMountainColors;
    private Vector4[] campaignBiomeDetailScales;
    private Texture2D campaignSliceAverageTex;
    private Color[] campaignSliceAverages;
    private Vector4 campaignRockAverage;
    private int campaignStyleGeneration;

    private ref readonly TerrainStyleValues Style
    {
        get
        {
            if (!_styleResolved) ResolveTerrainStyle();
            return ref _style;
        }
    }

    /// <summary>True while a style profile owns surface sampling, mesh generation and material styling.</summary>
    internal bool SupportsCliffs(PlanetType type) =>
        campaignTerrainStyle != null && campaignTerrainStyle.AppliesTo(type) &&
        terrainShader != null && terrainShader.name == "Custom/BiomeTerrainHDRP";

    internal bool UsesCampaignTerrainStyle => Style.profileActive;
    /// <summary>The style the land is painted with, for battles that show the same land up close. Null without one.</summary>
    internal CampaignTerrainStyleProfile TerrainStyle => _activeStyle;
    internal bool SmoothTopNormals => Style.smoothTopNormals;
    public MountainVisualRenderer MountainRenderer => mountainVisualRenderer;
    internal GameManager.PlanetLayerType CurrentTerrainLayer => currentViewLayer;
    internal float ColumnWidth => columnWidth;
    internal int ChunkColumnCount => chunksX;

    /// <summary>
    /// Precedence: manager groups listed in Manager Overrides, then the applicable profile,
    /// then (no profile) the manager's legacy values.
    /// </summary>
    private void ResolveTerrainStyle()
    {
        CampaignTerrainStyleProfile p =
            campaignTerrainStyle != null && planetGenerator != null && campaignTerrainStyle.AppliesTo(planetGenerator.planetType)
                ? campaignTerrainStyle
                : null;
        _activeStyle = p;
        bool heights = p != null && (managerOverrides & CampaignTerrainStyleOverride.ElevationHeights) == 0;
        bool hills = p != null && (managerOverrides & CampaignTerrainStyleOverride.HillShape) == 0;
        bool geometry = p != null && (managerOverrides & CampaignTerrainStyleOverride.HexGeometry) == 0;
        bool lighting = p != null && (managerOverrides & CampaignTerrainStyleOverride.CampaignLighting) == 0;
        bool seasonal = p != null && (managerOverrides & CampaignTerrainStyleOverride.SeasonalResponse) == 0;
        bool modular = p != null && (managerOverrides & CampaignTerrainStyleOverride.ModularMountains) == 0;

        _style = new TerrainStyleValues
        {
            profileActive = p != null,
            regionalHills = hills,
            hillCrown = hills && p.enableHillCrown && p.hillCrownHeight > 0f,
            smoothTopNormals = p != null && p.smoothTopNormals,
            hillCrownHeight = hills ? p.hillCrownHeight : 0f,
            hillCrownSharpness = hills ? Mathf.Max(0.1f, p.hillCrownSharpness) : 1f,
            hillLocalReliefInfluence = hills ? p.hillLocalReliefInfluence : 1f,
            flatHeightAboveSea = heights ? p.flatHeightAboveSea : flatHeightAboveSea,
            hillHeightAboveSea = heights ? p.hillHeightAboveSea : hillHeightAboveSea,
            mountainHeightAboveSea = heights ? p.mountainHeightAboveSea : mountainHeightAboveSea,
            modularMountains = modular ? p.enableAdjacencyBasedMountains : enableAdjacencyBasedMountains,
            mountainModelDatabase = modular ? p.mountainModelDatabase : mountainModelDatabase,
            modularMountainFoundationOffset = modular ? p.modularMountainFoundationOffset : modularMountainFoundationOffset,
            openEdgeBurialDepth = modular ? p.openEdgeBurialDepth : openEdgeBurialDepth,
            interiorSummitVariationStrength = modular ? p.interiorSummitVariationStrength : interiorSummitVariationStrength,
            mountainRockTextureContribution = modular ? p.mountainRockTextureContribution : mountainRockTextureContribution,
            mountainNormalMapContribution = modular ? p.mountainNormalMapContribution : mountainNormalMapContribution,
            mountainBiomeMaterialBlending = modular ? p.mountainBiomeMaterialBlending : mountainBiomeMaterialBlending,
            dynamicMountainSnow = modular ? p.dynamicMountainSnow : dynamicMountainSnow,
            hillHeightVariation = heights ? p.hillHeightVariation : hillHeightVariation,
            mountainHeightVariation = heights ? p.mountainHeightVariation : mountainHeightVariation,
            minimumFlatToHillStep = heights ? Mathf.Max(0.1f, p.minimumFlatToHillStep) : minimumFlatToHillStep,
            minimumHillToMountainStep = heights ? Mathf.Max(0.1f, p.minimumHillToMountainStep) : minimumHillToMountainStep,
            regionalLandRelief = heights ? Mathf.Max(0f, p.regionalLandRelief) : 0f,
            regionalLandReliefScaleHexes = heights ? Mathf.Max(1f, p.regionalLandReliefScaleHexes) : 4f,
            smoothLandTransitionLimit = heights ? Mathf.Max(0f, p.smoothLandTransitionLimit) : 0f,
            riverMinimumDepth = p != null ? p.riverMinimumDepthBelowBank : 0.18f,
            riverMaximumDepth = p != null ? Mathf.Max(p.riverMaximumDepthBelowBank, p.riverMinimumDepthBelowBank) : 0.3f,
            hillVariationWorldScale = hills ? Mathf.Max(1f, p.hillHeightVariationWorldScale) : hillHeightVariationWorldScale,
            hillVariationSecondaryStrength = hills ? p.hillHeightVariationSecondaryStrength : hillHeightVariationSecondaryStrength,
            hillVariationSecondaryScale = hills ? Mathf.Max(1f, p.hillHeightVariationSecondaryScale) : hillHeightVariationSecondaryScale,
            surfaceUndulationStrength = hills ? p.surfaceUndulationStrength : surfaceUndulationStrength,
            surfaceUndulationSecondaryStrength = hills ? p.surfaceUndulationSecondaryStrength : surfaceUndulationSecondaryStrength,
            hexTopScale = geometry ? p.hexTopScale : hexTopScale,
            bevelWidth = geometry ? p.bevelWidth : bevelWidth,
            bevelDrop = geometry ? p.bevelDrop : bevelDrop,
            softTerraceTransitionStart = geometry ? Mathf.Clamp(p.softTerraceTransitionStart, 0f, 0.95f) : 0f,
            topSubdivision = geometry ? p.topSubdivision : topSubdivision,
            mountainTopSubdivision = geometry ? p.mountainTopSubdivision : mountainTopSubdivision,
            ambientFloor = lighting ? p.campaignAmbientFloor : campaignAmbientFloor,
            directionalStrength = lighting ? p.campaignDirectionalStrength : campaignDirectionalStrength,
            aoStrength = lighting ? p.campaignAOStrength : campaignAOStrength,
            // Without a profile these stay neutral, preserving the legacy campaign look.
            skyAmbientColor = lighting ? p.skyAmbientColor : Color.white,
            groundAmbientColor = lighting ? p.groundAmbientColor : Color.white,
            wrapLighting = lighting ? p.wrapLighting : 0f,
            specularStrength = lighting ? p.specularStrength : 0f,
            heightShadingStrength = lighting ? p.heightShadingStrength : 0f,
            sunShadowStrength = lighting ? p.sunShadowStrength : 0f,
            minimumSunElevation = lighting ? p.minimumSunElevation : 0f,
            macroBrightnessVariation = lighting ? p.macroBrightnessVariation : 0f,
            macroSaturationVariation = lighting ? p.macroSaturationVariation : 0f,
            macroVariationScaleHexes = lighting ? Mathf.Max(1f, p.macroVariationScaleHexes) : 7f,
            seasonalColorStrength = seasonal ? p.seasonalColorStrength : seasonalColorStrength,
            wetAlbedoDarkenMaximum = seasonal ? p.maximumWetnessDarkening : wetAlbedoDarkenMaximum,
        };
        _styleResolved = true;
        WaitForGroundWorkers();
        _riverCourses = null;
        _regionalReliefCache = null;
        _regionalReliefCached = null;
        InvalidateGeographicalElevation();
        if (grid != null && grid.IsBuilt)
        {
            _hexRadius = grid.GetLookupData().s;
            _gridPeriodX = grid.HorizontalPeriod;
        }
    }

    private void PrepareModularMountainPlan()
    {
        ref readonly TerrainStyleValues style = ref Style;
        if (!style.modularMountains || style.mountainModelDatabase == null)
        {
            mountainVisualRenderer?.ClearVisuals();
            if (style.modularMountains && style.mountainModelDatabase == null)
                Debug.LogWarning("[HexMapChunkManager] Modular mountains are enabled but no MountainModelDatabase is assigned; procedural mountains remain active.", this);
            return;
        }

        if (mountainVisualRenderer == null)
            mountainVisualRenderer = GetComponent<MountainVisualRenderer>();
        if (mountainVisualRenderer == null)
            mountainVisualRenderer = gameObject.AddComponent<MountainVisualRenderer>();

        mountainVisualRenderer.BuildPlacementPlan(
            this,
            planetGenerator,
            style.mountainModelDatabase,
            style.openEdgeBurialDepth,
            style.interiorSummitVariationStrength,
            style.mountainRockTextureContribution,
            style.mountainNormalMapContribution,
            style.mountainBiomeMaterialBlending,
            style.dynamicMountainSnow);
    }

    /// <summary>Wraps a tile-relative X offset onto the nearest copy of the horizontally periodic grid.</summary>
    private float WrapLocalX(float localX)
    {
        return enableWrap && _gridPeriodX > 0.001f ? localX - _gridPeriodX * Mathf.Round(localX / _gridPeriodX) : localX;
    }

    /// <summary>Distance from the nearest river centerline (and the channel radius) at a world XZ point.</summary>
    internal bool TrySampleRiverDistance(int tileIndex, float worldX, float worldZ, out float distance, out float channelRadius)
    {
        distance = float.MaxValue;
        channelRadius = 0f;
        if (grid == null || tileIndex < 0 || tileIndex >= grid.TileCount || RiverCourses == null)
            return false;
        Vector3 center = grid.tileCenters[tileIndex];
        var local = new Vector2(WrapLocalX(worldX - center.x), worldZ - center.z);
        if (!RiverCourses.TrySample(tileIndex, local, out RiverCourseMap.Sample river))
            return false;
        distance = river.distance;
        if (RiverCourses.TrySampleBrook(tileIndex, local, out RiverCourseMap.Sample brook)) distance = Mathf.Min(distance, brook.distance);
        channelRadius = RiverChannelRadius;
        return true;
    }

    /// <summary>Grid-space XZ offset from one tile center to the nearest wrapped copy of another.</summary>
    internal Vector2 GetWrappedTileOffset(int fromTile, int toTile)
    {
        if (grid == null || fromTile < 0 || toTile < 0 || fromTile >= grid.TileCount || toTile >= grid.TileCount)
            return Vector2.zero;
        Vector3 delta = grid.tileCenters[toTile] - grid.tileCenters[fromTile];
        return new Vector2(WrapLocalX(delta.x), delta.z);
    }

    internal float VegetationHexRadius => grid != null && grid.IsBuilt ? grid.GetLookupData().s : _hexRadius;

    private static readonly float[] EdgeNormalX = { 1f, 0.5f, -0.5f, -1f, -0.5f, 0.5f };
    private static readonly float[] EdgeNormalZ = { 0f, 0.8660254f, 0.8660254f, 0f, -0.8660254f, -0.8660254f };

    private bool TryGetTile(int tileIndex, out HexTileData tile)
    {
        tile = null;
        return planetGenerator != null && planetGenerator.data != null && planetGenerator.data.TryGetValue(tileIndex, out tile);
    }

    private bool UsesSoftTerraceForTile(int tileIndex, HexTileData tile)
    {
        if (Style.softTerraceTransitionStart <= 0f || tile == null || !tile.isLand ||
            tile.elevationTier == ElevationTier.Mountain || tile.isRiver || tile.isLake)
            return false;

        if (UsesGeographicalElevation)
        {
            if (!EnsureGeographicalElevation() || _geographicalCoastDistance == null ||
                _geographicalRiverDistance == null || _geographicalLakeDistance == null ||
                tileIndex < 0 || tileIndex >= _geographicalCoastDistance.Length ||
                tileIndex >= _geographicalRiverDistance.Length || tileIndex >= _geographicalLakeDistance.Length)
                return false;
            return Mathf.Min(_geographicalCoastDistance[tileIndex],
                Mathf.Min(_geographicalRiverDistance[tileIndex], _geographicalLakeDistance[tileIndex])) > 1;
        }
        return true;
    }

    /// <summary>
    /// Profile surface contract. One function describes tops, bevels and rims, so the mesh,
    /// picking and every placed object read the same height. Edge heights interpolate along
    /// the actual hex edge between shared corner heights, which both tiles of an edge agree on.
    /// </summary>
    private float SampleStyledSurfaceY(int tileIndex, float worldX, float worldZ, float baseY)
    {
        ref readonly TerrainStyleValues s = ref Style;
        Vector3 center = grid.tileCenters[tileIndex];
        float localX = WrapLocalX(worldX - center.x);
        float localZ = worldZ - center.z;
        float outerRadius = _hexRadius * s.hexTopScale;
        float innerRadius = Mathf.Max(0.0001f, outerRadius - _hexRadius * s.bevelWidth);

        int edge = 0;
        float edgeDistance = float.MinValue;
        for (int e = 0; e < 6; e++)
        {
            float d = localX * EdgeNormalX[e] + localZ * EdgeNormalZ[e];
            if (d > edgeDistance) { edgeDistance = d; edge = e; }
        }
        float radial = edgeDistance / (innerRadius * 0.8660254f);
        float radial01 = Mathf.Clamp01(radial);
        // The edge tangent runs from corner `edge` to corner `edge + 1`.
        float along = -localX * EdgeNormalZ[edge] + localZ * EdgeNormalX[edge];
        float edgeT = edgeDistance > 0.0001f ? Mathf.Clamp01(0.5f + 0.5f * along / (edgeDistance * 0.5773503f)) : 0.5f;
        bool hasTile = TryGetTile(tileIndex, out HexTileData tile);
        // Ground rises in rounded slopes. Straight lines from the center to each hex edge would turn a hill into a
        // pyramid of six flat triangles. Everything meets the exact shared edge again at the rim.
        bool rounded = hasTile && tile.isLand && tile.elevationTier != ElevationTier.Mountain && !tile.isRiver && !tile.isLake;
        float slope01 = radial01;
        if (rounded)
        {
            float circle = Mathf.Sqrt(localX * localX + localZ * localZ) / (innerRadius * 0.93f);
            slope01 = Mathf.Clamp01(Mathf.Lerp(circle, radial01, SmoothStep(0.4f, 1f, radial01)));
        }
        float edgeY = Mathf.Lerp(GetSharedCornerWorldY(tileIndex, edge), GetSharedCornerWorldY(tileIndex, (edge + 1) % 6), SmoothStep(0f, 1f, edgeT));
        if (hasTile && UsesGeographicalElevation && Shoreline != null && Shoreline.IsBridge(tileIndex, edge) && !HexEdgeTraversal.HasCliff(tile, edge))
        {
            // Both ends of this edge lie at the water. The ground between two tiles of a land bridge stays up all the
            // same, or every tile of it would be a separate hump.
            int across = NeighborAtEdge(tileIndex, edge);
            float saddle = 0.5f * (GetRenderedTerrainWorldY(tileIndex) + GetRenderedTerrainWorldY(across));
            edgeY = Mathf.Lerp(edgeY, Mathf.Max(edgeY, saddle), SmoothStep(0.04f, 0.4f, Mathf.Min(edgeT, 1f - edgeT)));
        }
        if (hasTile && HexEdgeTraversal.HasCliff(tile, edge))
        {
            // Both sides compute the same datum. Isolated ends taper to their shared corner.
            bool upper = HexEdgeTraversal.IsHigherSide(tile, edge);
            int other = NeighborAtEdge(tileIndex, edge);
            float otherY = GetRenderedTerrainWorldY(other);
            float high = upper ? baseY : otherY;
            float low = upper ? otherY : baseY;
            float ramp = Mathf.Max(0.01f, _activeStyle.cliffEndRampFraction);
            float lip = SmoothStep(0f, ramp, Mathf.Min(edgeT, 1f - edgeT));
            float crag = PeriodicRollingNoise(worldX, worldZ, _hexRadius * 0.1f, planetGenerator.seed ^ 11437);
            float talus = Mathf.Clamp01(_activeStyle.cliffTalusFraction * (0.5f + 0.4f * crag));
            float ledge = Mathf.Max(high, low + _activeStyle.cliffMinimumVisualDrop / Mathf.Max(0.1f, 1f - talus));
            float target = upper ? ledge + _activeStyle.cliffLipHeight * (1f + crag)
                : low + talus * (ledge - low);
            edgeY = Mathf.Lerp(edgeY, target, lip);
        }
        float edgeBlend = hasTile && UsesSoftTerraceForTile(tileIndex, tile)
            ? SmoothStep(s.softTerraceTransitionStart, 1f, slope01)
            : rounded ? SmoothStep(0.12f, 1f, slope01) : radial01;
        float landY = Mathf.Lerp(baseY, edgeY, edgeBlend);

        if (hasTile && tile.isLand && UsesGeographicalElevation && RiverCourses != null &&
            RiverCourses.TrySample(tileIndex, new Vector2(localX, localZ), out var nearbyRiver))
        {
            float riverBlend = SmoothStep(RiverChannelRadius * 0.08f, RiverChannelRadius * 1.28f, nearbyRiver.edge);
            float bank = nearbyRiver.waterY + Mathf.Lerp(0.25f, 0.6f, riverBlend);
            float unbanked = landY;
            // The banks end before the first tile that knows nothing of this river, or a step would mark that border.
            landY = Mathf.Lerp(Mathf.Lerp(bank, Mathf.Max(landY, bank), riverBlend), landY,
                SmoothStep(_hexRadius * 0.9f, _hexRadius * 1.34f, nearbyRiver.actualDistance));
            landY = Mathf.Lerp(landY, unbanked, CliffFootAtSea(tileIndex, tile, localX, localZ));
            // A brook lies level with the ground it wets. The ground dips gently toward it.
            if (RiverCourses.TrySampleBrook(tileIndex, new Vector2(localX, localZ), out var brook))
            {
                float dip = (1f - brook.trickle) * (1f - SmoothStep(0f, RiverChannelRadius, brook.edge));
                // The river it joins has a bed of its own.
                dip *= SmoothStep(RiverChannelRadius * 0.55f, RiverChannelRadius * 1.1f, nearbyRiver.distance);
                landY = Mathf.Lerp(landY, Mathf.Min(landY, brook.waterY + 0.07f), dip);
            }
        }
        if (s.hillCrown && hasTile && tile.isLand && tile.elevationTier == ElevationTier.Hill && !tile.isRiver && !tile.isLake)
            landY += Mathf.Pow(1f - SmoothStep(0.12f, 1f, slope01), s.hillCrownSharpness)
                * s.hillCrownHeight * (0.52f + 0.35f * GetHillMacroSignal(tileIndex));

        float bevelSpan = outerRadius / innerRadius - 1f;
        if (radial > 1f && bevelSpan > 0.0001f)
            landY -= s.bevelDrop * Mathf.Clamp01((radial - 1f) / bevelSpan);

        float edgeMask = 1f - SmoothStep(1f - Mathf.Clamp01(surfaceEdgeFalloff), 1f, radial01);
        float micro = enableSurfaceUndulation ? SampleSurfaceUndulation(center.x + localX, worldZ) * edgeMask : 0f;
        if (hasTile && tile.isLand && tile.elevationTier == ElevationTier.Flat && !tile.isRiver && !tile.isLake)
            micro -= SampleSurfaceUndulation(center.x, center.z) * edgeMask;
        if (UsesGeographicalElevation && _geographicalCoastDistance != null && tileIndex >= 0 && tileIndex < _geographicalCoastDistance.Length)
        {
            int waterDistance = Mathf.Min(_geographicalCoastDistance[tileIndex],
                Mathf.Min(_geographicalRiverDistance[tileIndex], _geographicalLakeDistance[tileIndex]));
            micro *= Mathf.Clamp01(waterDistance * 0.5f);
        }
        if (hasTile && UsesGeographicalElevation && radial01 > 0.45f && !tile.isRiver && !HexEdgeTraversal.HasCliff(tile, edge))
        {
            int other = NeighborAtEdge(tileIndex, edge);
            if (TryGetTile(other, out var adjacent) && adjacent.elevationTier == ElevationTier.Mountain && tile.isLand &&
                tile.elevationTier != ElevationTier.Mountain && !tile.IsWaterTile)
                landY += _activeStyle.mountainFoothillHeight * Mathf.Sin(Mathf.PI * edgeT) * SmoothStep(0.45f, 0.7f, radial01) * (1f - SmoothStep(0.7f, 1f, radial01));
        }
        if (hasTile && UsesGeographicalElevation) landY = ApplyShoreline(tileIndex, tile, edge, edgeT, localX, localZ, landY);
        float carve = SampleRiverCarve(tileIndex, localX, localZ, landY, out float riverInfluence);
        // Undulation must never lift a river bed back above its water surface.
        micro *= 1f - riverInfluence;
        float mountainPeak = hasTile
            ? SampleMountainPeak(tile, tileIndex, new Vector2(localX, localZ), innerRadius, radial01) * (1f - riverInfluence)
            : 0f;
        return landY + micro + mountainPeak - carve;
    }

    /// <summary>
    /// Depth of the river channel at a tile-relative position. It is always deep enough to put the
    /// bed below the water. Purely position-based, so both tiles of an edge compute the same depth.
    /// </summary>
    private float SampleRiverCarve(int tileIndex, float localX, float localZ, float landY, out float influence)
    {
        influence = 0f;
        if (RiverCourses == null || !RiverCourses.TrySample(tileIndex, new Vector2(localX, localZ), out RiverCourseMap.Sample river))
            return 0f;
        float radius = RiverChannelRadius;
        influence = 1f - SmoothStep(radius * (1f - riverBankSoftness), radius, river.distance);
        float carve = influence > 0f ? Mathf.Max(riverChannelCarveDepth, landY - river.waterY + 0.08f) * influence : 0f;
        if (RiverCourses.TrySampleBrook(tileIndex, new Vector2(localX, localZ), out RiverCourseMap.Sample brook))
        {
            // Its bed rises out of the water toward the source.
            float wet = 1f - SmoothStep(radius * (1f - riverBankSoftness), radius, brook.distance);
            carve = Mathf.Max(carve, Mathf.Max(0f, landY - brook.waterY + 0.17f) * wet * (1f - brook.trickle));
            influence = Mathf.Max(influence, wet);
        }
        return carve;
    }

    /// <summary>
    /// Shading normal for a tile-top boundary vertex, built only from data both tiles of an
    /// edge share. Same-tier neighbors therefore shade as one continuous surface.
    /// </summary>
    internal Vector3 GetStyledBoundaryNormal(int tileIndex, int edge, float edgeT)
    {
        float cornerA = GetSharedCornerWorldY(tileIndex, edge);
        float cornerB = GetSharedCornerWorldY(tileIndex, (edge + 1) % 6);
        float baseY = GetRenderedTerrainWorldY(tileIndex);
        Vector3 center = grid.tileCenters[tileIndex];
        var outward = new Vector3(EdgeNormalX[edge], 0f, EdgeNormalZ[edge]);
        var tangent = new Vector3(-EdgeNormalZ[edge], 0f, EdgeNormalX[edge]);
        int neighbor = NeighborAtEdge(tileIndex, edge);
        float acrossSlope;
        if (TryGetTile(tileIndex, out HexTileData tile) && !HexEdgeTraversal.HasCliff(tile, edge) && TryGetTile(neighbor, out var across) &&
            neighbor != tileIndex && (UsesMountainField(tileIndex, tile) || UsesMountainField(neighbor, across) ||
            UsesGeographicalElevation && Shoreline != null && Shoreline.IsBoundary(tileIndex) && Shoreline.IsBoundary(neighbor)))
        {
            // Ranges and shorelines are continuous surfaces: both tiles difference the same four points.
            float half = 0.5f * _hexRadius * Style.hexTopScale, reach = 0.07f * _hexRadius;
            Vector3 point = center + outward * (_hexRadius * Style.hexTopScale * 0.8660254f) + tangent * Mathf.Lerp(-half, half, edgeT);
            Vector3 inside = point - outward * reach, outside = point + outward * reach;
            Vector3 left = point - tangent * reach, right = point + tangent * reach;
            float acrossRise = (MeshY(neighbor, outside.x, outside.z) - MeshY(tileIndex, inside.x, inside.z)) / (2f * reach);
            float alongRise = (MeshY(tileIndex, right.x, right.z) - MeshY(tileIndex, left.x, left.z)) / (2f * reach);
            return (Vector3.up - outward * acrossRise - tangent * alongRise).normalized;
        }
        if (tile != null && HexEdgeTraversal.HasCliff(tile, edge))
            acrossSlope = 0f;
        else if (UsesGeographicalElevation && TryGetTile(neighbor, out var opposite) && tile.isLand && opposite.isLand)
            acrossSlope = (GetRenderedTerrainWorldY(neighbor) - baseY) / (_hexRadius * 1.7320508f);
        else if (UsesSoftTerraceForTile(tileIndex, tile))
            acrossSlope = 0f;
        else if (neighbor >= 0 && neighbor != tileIndex && IsSameTerrainTier(tileIndex, neighbor))
            acrossSlope = (GetRenderedTerrainWorldY(neighbor) - baseY) / (_hexRadius * 1.7320508f);
        else
            acrossSlope = (Mathf.Lerp(cornerA, cornerB, SmoothStep(0f, 1f, edgeT)) - baseY) / (_hexRadius * 0.8660254f);
        float alongSlope = (cornerB - cornerA) * 6f * edgeT * (1f - edgeT) / Mathf.Max(0.0001f, _hexRadius);
        alongSlope += MountainCornerConnection(tileIndex, neighbor) * 0.4f * Mathf.PI *
            Mathf.Sin(2f * Mathf.PI * edgeT) / Mathf.Max(0.0001f, _hexRadius * Style.hexTopScale);
        return (Vector3.up - outward * acrossSlope - tangent * alongSlope).normalized;
    }

    private int ChooseStyledSurfaceVariant(HexTileData tile, int stableSeed, int variantCount, int surfaceIndex, bool mountainSlices)
    {
        CampaignSurfaceVariantMode mode = mountainSlices ? _activeStyle.mountainVariantMode : _activeStyle.groundVariantMode;
        if (mode == CampaignSurfaceVariantMode.SingleVariant || mode == CampaignSurfaceVariantMode.ContinuousBlend)
            return Mathf.Clamp(_activeStyle.singleVariantIndex, 0, variantCount - 1);
        if (mode == CampaignSurfaceVariantMode.PerTile)
            return ChooseSurfaceVariant(stableSeed, variantCount, -1);
        int region = tile.isMountain && tile.mountainRangeId >= 0
            ? 7919 * (tile.mountainRangeId + 1)
            : Mathf.Max(0, tile.continentId + 1);
        return ChooseSurfaceVariant(region * 31 + surfaceIndex, variantCount, -1);
    }

    /// <summary>Builds per-biome base colors and requests the average color of every albedo slice.</summary>
    private void BuildCampaignStyleData()
    {
        campaignStyleGeneration++;
        campaignBiomeBaseColors = null;
        if (!Style.profileActive || biomeVisualDatabase == null || !biomeAlbedoArray ||
            biomeSurfaceMapArray == null || biomeMountainSurfaceMapArray == null) return;

        var visuals = biomeVisualDatabase.biomes;
        campaignBiomeBaseColors = new Vector4[64];
        campaignBiomeMountainColors = new Vector4[64];
        campaignBiomeDetailScales = new Vector4[64];
        int totalSlices = biomeAlbedoArray.depth;
        campaignSliceAverages = new Color[totalSlices];
        Color rock = _activeStyle.mountainRockColor.linear;

        for (int i = 0; i < 64; i++)
        {
            campaignBiomeMountainColors[i] = new Vector4(rock.r, rock.g, rock.b, 1f);
            campaignBiomeDetailScales[i] = new Vector4(1f, 1f, 0f, 0f);
            BiomeVisualData visual = i < visuals.Count ? visuals[i] : null;
            if (visual == null) continue;

            // Alpha 1 marks an explicit color; alpha 0 lets the shader use the slice average.
            bool hasEntry = _activeStyle.TryGetBiomeColor(visual.biome, out CampaignBiomeColor entry);
            bool hasBase = hasEntry || visual.useCampaignBaseColor;
            Color baseColor = (hasEntry ? entry.baseColor : visual.campaignBaseColor).linear;
            if (hasBase) campaignBiomeBaseColors[i] = new Vector4(baseColor.r, baseColor.g, baseColor.b, 1f);

            Color mountain = hasBase ? Color.Lerp(rock, baseColor, _activeStyle.mountainBiomeColorInfluence) : rock;
            if (hasEntry && entry.overrideMountainColor) mountain = entry.mountainColor.linear;
            else if (visual.useCampaignMountainColor) mountain = visual.campaignMountainColor.linear;
            campaignBiomeMountainColors[i] = new Vector4(mountain.r, mountain.g, mountain.b, 1f);

            SurfaceFamilyData family = visual.surfaceFamily;
            if (family == null) continue;
            campaignBiomeDetailScales[i] = new Vector4(family.campaignTextureContributionScale, family.campaignNormalContributionScale, 0f, 0f);
            if (!family.useAuthoredAverageAlbedo || biomeSurfaceMapArray == null || i >= biomeSurfaceMapArray.Length) continue;
            FillAuthoredAverage(biomeSurfaceMapArray[i], family.authoredAverageAlbedo.linear);
            FillAuthoredAverage(biomeMountainSurfaceMapArray[i], family.authoredMountainAverageAlbedo.linear);
        }

        if (campaignSliceAverageTex != null) DestroyImmediate(campaignSliceAverageTex);
        campaignSliceAverageTex = new Texture2D(totalSlices, 1, TextureFormat.RGBAFloat, false, true)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            name = "CampaignSliceAverage"
        };
        campaignSliceAverageTex.SetPixels(campaignSliceAverages);
        campaignSliceAverageTex.Apply(false, false);

        int generation = campaignStyleGeneration;
        for (int slice = 0; slice < totalSlices; slice++)
        {
            if (campaignSliceAverages[slice].a > 0.5f) continue;
            int target = slice;
            RequestAverageColor(biomeAlbedoArray, slice, average =>
            {
                if (generation != campaignStyleGeneration || campaignSliceAverageTex == null) return;
                campaignSliceAverages[target] = average;
                campaignSliceAverageTex.SetPixels(campaignSliceAverages);
                campaignSliceAverageTex.Apply(false, false);
            });
        }

        campaignRockAverage = Vector4.zero;
        if (cliffAlbedoArray != null)
        {
            int rockSlice = Mathf.Clamp(_activeStyle.rockVariantIndex, 0, cliffAlbedoArray.depth - 1);
            RequestAverageColor(cliffAlbedoArray, rockSlice, average =>
            {
                if (generation != campaignStyleGeneration) return;
                campaignRockAverage = average;
                if (sharedMaterial != null) sharedMaterial.SetVector("_CampaignRockAverageColor", campaignRockAverage);
            });
        }
    }

    private void FillAuthoredAverage(Vector4 surfaceMap, Color average)
    {
        int start = Mathf.RoundToInt(surfaceMap.x);
        int count = Mathf.RoundToInt(surfaceMap.y);
        for (int v = 0; v < count; v++)
            if (start + v >= 0 && start + v < campaignSliceAverages.Length)
                campaignSliceAverages[start + v] = new Color(average.r, average.g, average.b, 1f);
    }

    /// <summary>
    /// Averages one array slice as linear float color. The slice is first drawn into a small
    /// uncompressed render texture, because compressed arrays cannot be read back directly.
    /// </summary>
    private static void RequestAverageColor(Texture2DArray array, int slice, System.Action<Color> onAverage)
    {
        RenderTexture rt = RenderTexture.GetTemporary(16, 16, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        Graphics.Blit(array, rt, slice, 0);
        AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBAFloat, request =>
        {
            RenderTexture.ReleaseTemporary(rt);
            if (request.hasError) return;
            var data = request.GetData<Color>();
            if (data.Length == 0) return;
            Color sum = Color.clear;
            for (int i = 0; i < data.Length; i++) sum += data[i];
            sum /= data.Length;
            onAverage(new Color(sum.r, sum.g, sum.b, 1f));
        });
    }

    private void ApplyCampaignStyleToMaterial(Material material)
    {
        bool active = Style.profileActive && campaignBiomeBaseColors != null && campaignSliceAverageTex != null;
        material.SetFloat("_CampaignStyleEnabled", active ? 1f : 0f);
        material.SetTexture("_HillMaskTex", hillMaskMap);
        CampaignTerrainStyleProfile hillProfile = _activeStyle;
        bool hillPatches = active && hillProfile != null && hillProfile.enableHillRockPatches &&
                           hillMaskMap != null;
        material.SetFloat("_EnableHillRockPatches", hillPatches ? 1f : 0f);
        material.SetFloat("_HillRockCoverage", hillPatches ? hillProfile.hillRockCoverage : 0f);
        material.SetFloat("_HillRockBlend", hillPatches ? hillProfile.hillRockBlend : 0f);
        material.SetFloat("_HillRockNormal", hillPatches ? hillProfile.hillRockNormal : 0f);
        material.SetFloat("_HillRockPatchScale", hillPatches ? Mathf.Max(0.1f, hillProfile.hillRockPatchScale) : 10f);
        material.SetFloat("_HillRockNoise", hillPatches ? hillProfile.hillRockNoise : 0f);
        material.SetFloat("_HillRockSlope", hillPatches ? hillProfile.hillRockSlope : 1f);
        material.SetFloat("_HillRockSoftness", hillPatches ? Mathf.Max(0.01f, hillProfile.hillRockSoftness) : 0.18f);
        material.SetFloat("_HillRockSeed", hillPatches ? hillProfile.hillRockSeed : 0);
        material.SetFloat("_HillRockWrapPeriod", hillPatches && enableWrap ? Mathf.Max(0f, _gridPeriodX) : 0f);
        if (!active) return;

        CampaignTerrainStyleProfile p = _activeStyle;
        BindGround(material, p);
        material.SetVectorArray("_CampaignBiomeBaseColor", campaignBiomeBaseColors);
        material.SetVectorArray("_CampaignBiomeMountainColor", campaignBiomeMountainColors);
        material.SetVectorArray("_CampaignBiomeDetailScale", campaignBiomeDetailScales);
        material.SetTexture("_CampaignSliceAverageTex", campaignSliceAverageTex);
        material.SetVector("_CampaignGroundDetail", new Vector4(p.groundTextureContribution, p.groundNormalContribution, p.groundSmoothness, p.groundMetallic));
        material.SetVector("_CampaignMountainDetail", new Vector4(p.mountainTextureContribution, p.mountainNormalContribution, 0f, 0f));
        material.SetVector("_CampaignDetailRatioRange", new Vector4(p.detailRatioMin, Mathf.Max(1f, p.detailRatioMax), 0f, 0f));
        float fadeStart = p.detailFadeStartHexes * _hexRadius * p.qualityMaterialDistances[(int)p.ActiveTerrainQuality];
        material.SetFloat("_DetailFadeStart", fadeStart);
        material.SetFloat("_DetailFadeEnd", Mathf.Max(fadeStart + 0.01f, p.detailFadeEndHexes * _hexRadius * p.qualityMaterialDistances[(int)p.ActiveTerrainQuality]));
        material.SetFloat("_FarDetailMultiplier", p.farDetailMultiplier);
        material.SetColor("_CampaignMountainRockColor", p.mountainRockColor);
        material.SetColor("_CampaignCliffColor", p.cliffRockColor);
        material.SetFloat("_CampaignCliffBiomeInfluence", p.cliffBiomeColorInfluence);
        material.SetVector("_CampaignRockAverageColor", campaignRockAverage);
        material.SetFloat("_CampaignRockSlice", Mathf.Max(0, p.rockVariantIndex));
    }

#if UNITY_EDITOR
    /// <summary>Re-reads inspector values on a built map. Water is rebuilt only by a full rebuild.</summary>
    private void RefreshTerrainPresentation()
    {
        bool wasStyled = _styleResolved && _style.profileActive;
        ResolveTerrainStyle();
        BuildEnvironment();
        PrepareModularMountainPlan();
        if ((wasStyled || _style.profileActive) && biomeIndexLookup != null && bakeResult.lut != null)
        {
            BuildCampaignStyleData();
            BuildBiomeIndexMapBurst(bakeResult.width > 0 ? bakeResult.width : textureWidth, bakeResult.height > 0 ? bakeResult.height : textureHeight);
        }
        for (int x = 0; x < chunks.GetLength(0); x++)
        for (int z = 0; z < chunks.GetLength(1); z++)
            chunks[x, z]?.ForceRefresh();
        mountainVisualRenderer?.BuildVisuals();
        RefreshGhostMountainCopies();
        ApplyBiomeMaterialSettings();
        CreatePickingCollider();
        ReconcileTerrainBoundObjects();
    }

    private void HandleStyleProfileEdited(CampaignTerrainStyleProfile profile)
    {
        if (profile != campaignTerrainStyle || !Application.isPlaying || chunks == null || grid == null || !grid.IsBuilt) return;
        RefreshTerrainPresentation();
    }
#endif

    #endregion

    /// <summary>
    /// Applies the active view's inexpensive terrain/water presentation and picking state.
    /// This never rebuilds geometry or changes map/gameplay data.
    /// </summary>
    public void ApplyViewLayer(GameManager.PlanetLayerType layer)
    {
        currentViewLayer = layer;

        bool terrainVisible = layer != GameManager.PlanetLayerType.Orbit;
        bool surfaceWaterVisible = layer == GameManager.PlanetLayerType.Surface;
        bool orbitPickingEnabled = layer == GameManager.PlanetLayerType.Orbit;

        if (chunks != null)
        {
            for (int x = 0; x < chunks.GetLength(0); x++)
            {
                for (int z = 0; z < chunks.GetLength(1); z++)
                {
                    var chunk = chunks[x, z];
                    if (chunk == null) continue;
                    chunk.SetTerrainVisible(terrainVisible);
                    chunk.SetWaterVisible(surfaceWaterVisible);
                }
            }
        }

        SetGhostColumnVisibility(ghostColumnsLeft, terrainVisible, surfaceWaterVisible);
        SetGhostColumnVisibility(ghostColumnsRight, terrainVisible, surfaceWaterVisible);
        mountainVisualRenderer?.SetVisible(terrainVisible);

        SetRendererEnabled(_riverSurfaceObj, surfaceWaterVisible);
        SetRendererEnabled(_riverSurfaceGhostL, surfaceWaterVisible);
        SetRendererEnabled(_riverSurfaceGhostR, surfaceWaterVisible);
        SetRendererEnabled(_oceanPlaneObj, surfaceWaterVisible);
        SetRendererEnabled(_oceanPlaneGhostL, surfaceWaterVisible);
        SetRendererEnabled(_oceanPlaneGhostR, surfaceWaterVisible);
        SetRendererEnabled(waterSurfaceOverlayObj, surfaceWaterVisible);

        if (terrainPickingReady && chunks != null)
            foreach (var chunk in chunks) if (chunk) chunk.SetPickingEnabled(!orbitPickingEnabled);
        if (waterPickingCollider != null)
            waterPickingCollider.enabled = surfaceWaterVisible;
        if (orbitPickingCollider != null)
            orbitPickingCollider.enabled = orbitPickingEnabled;
    }

    private static void SetRendererEnabled(GameObject obj, bool visible)
    {
        if (obj == null) return;
        var renderer = obj.GetComponent<MeshRenderer>();
        if (renderer != null)
            renderer.enabled = visible;
    }

    private static void SetGhostColumnVisibility(Transform[] columns, bool terrainVisible, bool waterVisible)
    {
        if (columns == null) return;
        foreach (var column in columns)
        {
            if (column == null) continue;
            for (int i = 0; i < column.childCount; i++)
            {
                Transform ghostChunk = column.GetChild(i);
                var terrainRenderer = ghostChunk.GetComponent<MeshRenderer>();
                if (terrainRenderer != null)
                    terrainRenderer.enabled = terrainVisible;

                Transform water = ghostChunk.Find("Water");
                if (water == null) continue;
                var waterRenderer = water.GetComponent<MeshRenderer>();
                if (waterRenderer != null)
                    waterRenderer.enabled = waterVisible;
            }
        }
    }

    /// <summary>
    /// API-compatible method matching FlatMapTextureRenderer.Rebuild().
    /// </summary>
    public void Rebuild(PlanetGenerator planetGen)
    {
        BuildChunks(planetGen);
    }

    private void OnEnable()
    {
        if (vegetationRenderer != null)
        {
            vegetationRenderer.enabled = true;
            if (chunks != null && planetGenerator != null)
            {
                vegetationRenderer.Configure(this, vegetationDatabase, vegetationQualityProfile, planetGenerator);
                vegetationRenderer.Rebuild();
            }
        }
        _subscribedToPlanetReady = false;
        if (preBuildOnPlanetReady && GameManager.Instance != null)
        {
            GameManager.Instance.OnPlanetReady += HandlePlanetReady;
            _subscribedToPlanetReady = true;
        }

        VegetationQualitySettings.Changed += HandleCampaignQualityChanged;
        ClimateManager.OnPlanetSeasonChanged         += HandlePlanetSeasonChanged;
        ClimateManager.OnPlanetFreezeTargetsReady     += HandleFreezeTargetsReady;
        ClimateManager.OnPlanetFreezeProgressChanged  += HandleFreezeProgressChanged;
#if UNITY_EDITOR
        CampaignTerrainStyleProfile.EditedInInspector += HandleStyleProfileEdited;
#endif
    }

    private void HandleCampaignQualityChanged(VegetationQualityLevel level)
    {
        wrapView = default;
        if (sharedMaterial && _activeStyle) ApplyBiomeMaterialSettings();
    }

    private void OnDisable()
    {
        ShowSceneLighting(false);
        VegetationQualitySettings.Changed -= HandleCampaignQualityChanged;
        if (vegetationRenderer != null)
            vegetationRenderer.enabled = false;
        if (!gameObject.activeInHierarchy)
        {
            CancelPendingLutBuild();
            _buildCoroutine = null;
        }
#if UNITY_EDITOR
        CampaignTerrainStyleProfile.EditedInInspector -= HandleStyleProfileEdited;
#endif
        _subscribedToPlanetReady = false;
        if (GameManager.Instance != null)
            GameManager.Instance.OnPlanetReady -= HandlePlanetReady;

        if (_surfaceEventSource != null)
        {
            _surfaceEventSource.OnSurfaceGenerated -= HandleSurfaceGenerated;
            _surfaceEventSource = null;
        }

        ClimateManager.OnPlanetSeasonChanged         -= HandlePlanetSeasonChanged;
        ClimateManager.OnPlanetFreezeTargetsReady     -= HandleFreezeTargetsReady;
        ClimateManager.OnPlanetFreezeProgressChanged  -= HandleFreezeProgressChanged;
    }

    private void Start()
    {
        if (vegetationRenderer != null)
            vegetationRenderer.enabled = true;
        if (cameraTransform == null)
        {
            var cam = Camera.main;
            if (cam != null) cameraTransform = cam.transform;
        }

        // If GameManager wasn't available during OnEnable, try subscribing now.
        // Guard: only subscribe if OnEnable didn't already (avoids double-fire of BuildChunks).
        if (preBuildOnPlanetReady && GameManager.Instance != null && !_subscribedToPlanetReady)
            GameManager.Instance.OnPlanetReady += HandlePlanetReady;

        _lastTransformPos = transform.position;
        _lastTransformRot = transform.rotation;
        _lastTransformScale = transform.lossyScale;
    }

    private void LateUpdate()
    {
        if (_sceneLighting != null)
        {
            // The space map blanks the main camera instead of disabling it.
            var view = Camera.main;
            ShowSceneLighting(view == null || view.cullingMask != 0);
            if (_lightCheckAt > 0f && Time.unscaledTime >= _lightCheckAt && _sceneLighting.enabled) LogSceneLighting(view);
        }
        _environment?.Flush();
        bool applied = false;

        if (_geographicalRefreshPending && _buildCoroutine == null && chunks != null)
        {
            _geographicalRefreshPending = false;
            if (Style.modularMountains)
            {
                PrepareModularMountainPlan();
                mountainVisualRenderer?.BuildVisuals();
                RefreshGhostMountainCopies();
            }
            int remainingBudget = Mathf.Max(1,chunksPerBatch);
            foreach (var chunk in chunks)
            {
                if (!chunk || !chunk.IsDirty) continue;
                if (remainingBudget-- <= 0) { _geographicalRefreshPending = true; break; }
                chunk.Refresh();
            }
            if (!_geographicalRefreshPending)
            {
                wrapView = default;
                ReconcileTerrainBoundObjects();
            }
        }

        if (debugTransformChanges)
        {
            if (transform.position != _lastTransformPos || transform.rotation != _lastTransformRot || transform.lossyScale != _lastTransformScale)
            {
                if (ShouldRunDiagnostics())
                {
                    Debug.LogWarning($"[HexMapChunkManager][TRANSFORM] Changed: path={GetTransformPath(transform)} pos={transform.position.ToString("F3")} rot={transform.rotation.eulerAngles.ToString("F1")} scale={transform.lossyScale.ToString("F3")}");
                }
                _lastTransformPos = transform.position;
                _lastTransformRot = transform.rotation;
                _lastTransformScale = transform.lossyScale;
            }
        }

        // Only update column wrapping when the camera has actually moved
        if (enableWrap && cameraTransform == null && Camera.main) cameraTransform = Camera.main.transform;
        if (enableWrap && cameraTransform != null && chunks != null && _buildCoroutine == null)
        {
            if (!wrapCamera || wrapCamera.transform != cameraTransform) wrapCamera = cameraTransform.GetComponent<Camera>() ?? Camera.main;
            var view = wrapCamera ? wrapCamera.nonJitteredProjectionMatrix * wrapCamera.worldToCameraMatrix * transform.localToWorldMatrix : Matrix4x4.identity;
            if (!ghostColumnsCreated || view != wrapView || !wrapCamera)
            {
                wrapView = view;
                if (wrapCamera) GeometryUtility.CalculateFrustumPlanes(wrapCamera, wrapPlanes);
                UpdateColumnWrapping();
                // Only copies with LOD groups depend on the camera; the rest are culled natively.
                RefreshStaticGhostState(_lodStaticGhosts);
            }
        }

        // Sync ghost object positions every frame (sources may move via teleport or gameplay)
        if (enableWrap && ghostColumnsCreated && (_dynamicGhostSources.Count + _dirtyStaticGhostSources.Count > 0))
        {
            UpdateGhostObjects();
        }
        if (_staticGhostStateDirty)
        {
            _staticGhostStateDirty = false;
            RefreshStaticGhostState(_activeStaticGhosts);
        }

        UpdateSnow();
        UpdateTerrainSurfaceProbe();

        if (_lastUseTriplanar != useTriplanar)
        {
            _lastUseTriplanar = useTriplanar;
            applied = true;
        }

        if (_lastTerrainDebugMode != terrainDebugMode)
        {
            _lastTerrainDebugMode = terrainDebugMode;
            applied = true;
        }

        if (_lastCliffTiling != cliffTiling || _lastCliffStrength != cliffStrength || _lastCliffSlopeThreshold != cliffSlopeThreshold || _lastCliffSlopeBlend != cliffSlopeBlend)
        {
            _lastCliffTiling = cliffTiling;
            _lastCliffStrength = cliffStrength;
            _lastCliffSlopeThreshold = cliffSlopeThreshold;
            _lastCliffSlopeBlend = cliffSlopeBlend;
            applied = true;
        }

        if (applied)
            ApplyBiomeMaterialSettings();
    }

    private void UpdateTerrainSurfaceProbe()
    {
        if (!enableTerrainSurfaceProbe) return;
        if (!Application.isPlaying) return;
        if (Keyboard.current == null || !Keyboard.current[terrainSurfaceProbeKey].wasPressedThisFrame) return;

        LogTerrainSurfaceProbeUnderCursor();
    }

    private void LogTerrainSurfaceProbeUnderCursor()
    {
        if (Camera.main == null)
        {
            Debug.LogWarning("[Terrain Probe] Cannot probe terrain: Camera.main is NULL.");
            return;
        }

        if (!terrainPickingReady)
        {
            Debug.LogWarning("[Terrain Probe] Cannot probe terrain: picking collider is NULL.");
            return;
        }

        Vector2 pointerPosition = Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
        Ray ray = Camera.main.ScreenPointToRay(pointerPosition);
        if (!RaycastTerrain(ray, out RaycastHit hit, 10000f))
        {
            Debug.LogWarning($"[Terrain Probe] No terrain hit under cursor at screen={pointerPosition}.");
            return;
        }

        float u = Mathf.Repeat(hit.textureCoord.x, 1f);
        float v = Mathf.Clamp01(hit.textureCoord.y);
        int tileIndex = GetTileIndexAtUV(u, v);
        if (tileIndex < 0 || planetGenerator == null || planetGenerator.data == null || !planetGenerator.data.TryGetValue(tileIndex, out var tile))
        {
            Debug.LogWarning($"[Terrain Probe] No tile data for uv=({u:F5},{v:F5}) tile={tileIndex}.");
            return;
        }

        BiomeVisualData visual = ResolveRenderedVisual(tile);
        int biomeIndex = ResolveRenderedBiomeIndex(tile);
        int sliceIndex = ResolveSurfaceSliceIndex(tile, tileIndex, biomeIndex);
        SurfaceFamilyData surfaceFamily = visual != null ? visual.surfaceFamily : null;
        float roughnessOffset = surfaceFamily != null ? surfaceFamily.roughnessOffset : 0f;
        float metallicMultiplierValue = GetMaterialFloat(sharedMaterial, "_MetallicMultiplier", metallicMultiplier);
        float aoIntensityValue = GetMaterialFloat(sharedMaterial, "_AOIntensity", aoIntensity);
        float smoothnessMultiplierValue = GetMaterialFloat(sharedMaterial, "_SmoothnessMultiplier", smoothnessMultiplier);
        var climate = GameManager.Instance != null ? GameManager.Instance.GetClimateManager(planetGenerator.planetIndex) : ClimateManager.Instance;
        string season = climate != null ? climate.GetSeasonForPlanet(planetGenerator.planetIndex).ToString() : "Unknown";

        float nominalTierY = GetNominalTerrainWorldY(tileIndex, tile);
        float renderedBaseY = GetRenderedTerrainWorldY(tileIndex);
        float surfaceY = SampleRenderedTerrainSurfaceY(tileIndex, hit.point.x, hit.point.z);
        Debug.Log(
            $"[Terrain Probe] tile={tileIndex} " +
            $"uv=({u:F5},{v:F5}) " +
            $"biome={tile.biome} " +
            $"visual={(visual != null ? visual.name : "NULL")} " +
            $"visual.biome={(visual != null ? visual.biome.ToString() : "NULL")} " +
            $"surfaceFamily={(surfaceFamily != null ? surfaceFamily.name : "NULL")} " +
            $"slice={sliceIndex} " +
            $"selection={(tile.isMountain ? "mountain" : "base")} " +
            $"tiling={(visual != null ? visual.tiling.ToString("F3") : "NULL")} " +
            $"season={season} " +
            $"renderedY={renderedBaseY:F3} " +
            $"[TerrainSurfaceProbe] tier={tile.elevationTier} nominalTierY={nominalTierY:F3} " +
            $"hillMacroOffset={(renderedBaseY - nominalTierY):+0.000;-0.000;0.000} " +
            $"renderedBaseY={renderedBaseY:F3} " +
            $"surfaceUndulationOffset={(surfaceY - renderedBaseY):+0.000;-0.000;0.000} " +
            $"finalSurfaceY={surfaceY:F3} " +
            $"worldX={hit.point.x:F3} worldZ={hit.point.z:F3} " +
            $"generatedElevation={tile.elevation:F3} elevationTier={tile.elevationTier} " +
            $"isRiver={tile.isRiver} isLake={tile.isLake} " +
            $"waterType={tile.waterType} " +
            $"globalSnow={GetMaterialFloat(sharedMaterial, "_GlobalSnowAmount", globalSnowAmount):F3} " +
            $"AOIntensity={aoIntensityValue:F3} " +
            $"MetallicMult={metallicMultiplierValue:F3} " +
            $"SmoothnessMult={smoothnessMultiplierValue:F3} " +
            $"roughnessOffset={roughnessOffset:F3}"
        );

        RequestTerrainMaskProbe(u, v, tileIndex, sliceIndex, metallicMultiplierValue, aoIntensityValue, smoothnessMultiplierValue, roughnessOffset);
    }

    private static float GetMaterialFloat(Material material, string propertyName, float fallback)
    {
        if (material == null) return fallback;
        if (!material.HasProperty(propertyName)) return fallback;
        return material.GetFloat(propertyName);
    }

    private void RequestTerrainMaskProbe(
        float u,
        float v,
        int tileIndex,
        int sliceIndex,
        float metallicMultiplierValue,
        float aoIntensityValue,
        float smoothnessMultiplierValue,
        float roughnessOffset)
    {
        if (biomeMaskArray == null)
        {
            Debug.LogWarning($"[Terrain Probe] Cannot sample mask array: biomeMaskArray is NULL for tile={tileIndex} slice={sliceIndex}.");
            return;
        }

        if (sliceIndex < 0 || sliceIndex >= biomeMaskArray.depth)
        {
            Debug.LogWarning($"[Terrain Probe] Cannot sample mask array: slice={sliceIndex} outside depth={biomeMaskArray.depth} for tile={tileIndex}.");
            return;
        }

        int maskWidth = Mathf.Max(1, biomeMaskArray.width);
        int maskHeight = Mathf.Max(1, biomeMaskArray.height);
        int x = Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat(u, 1f) * maskWidth), 0, maskWidth - 1);
        int y = Mathf.Clamp(Mathf.FloorToInt(Mathf.Clamp01(v) * maskHeight), 0, maskHeight - 1);

        AsyncGPUReadback.Request(
            biomeMaskArray,
            0,
            x,
            1,
            y,
            1,
            sliceIndex,
            1,
            TextureFormat.RGBAFloat,
            request =>
            {
                if (request.hasError)
                {
                    Debug.LogWarning($"[Terrain Probe] AsyncGPUReadback failed for tile={tileIndex} slice={sliceIndex} pixel=({x},{y}).");
                    return;
                }

                var data = request.GetData<Color>();
                if (data.Length <= 0)
                {
                    Debug.LogWarning($"[Terrain Probe] AsyncGPUReadback returned no data for tile={tileIndex} slice={sliceIndex} pixel=({x},{y}).");
                    return;
                }

                Color maskSample = data[0];
                float metallicValue = Mathf.Clamp01(maskSample.r * metallicMultiplierValue);
                float aoValue = Mathf.Clamp01(maskSample.g * aoIntensityValue);
                float smoothnessValue = Mathf.Clamp01(maskSample.a * smoothnessMultiplierValue - roughnessOffset);

                Debug.Log(
                    $"[Terrain Probe] maskSample tile={tileIndex} slice={sliceIndex} " +
                    $"uv=({u:F5},{v:F5}) pixel=({x},{y}) " +
                    $"rawRGBA=({maskSample.r:F4},{maskSample.g:F4},{maskSample.b:F4},{maskSample.a:F4}) " +
                    $"computedPBR=(metallic={metallicValue:F4}, ao={aoValue:F4}, smoothness={smoothnessValue:F4})"
                );
            });
    }

    #region Event Handlers

    private void HandlePlanetReady(int planetIndex)
    {
        if (GameManager.Instance == null) return;

        var gen = GameManager.Instance.GetCurrentPlanetGenerator();
        if (gen == null) return;

        if (GameManager.Instance.currentPlanetIndex != planetIndex) return;

        if (gen.HasGeneratedSurface)
        {
            BuildChunks(gen);
        }
        else
        {
            // Subscribe to surface generation completion
            if (_surfaceEventSource != null)
                _surfaceEventSource.OnSurfaceGenerated -= HandleSurfaceGenerated;

            _surfaceEventSource = gen;
            gen.OnSurfaceGenerated += HandleSurfaceGenerated;
        }
    }

    private void HandleSurfaceGenerated()
    {
        var gen = _surfaceEventSource ?? GameManager.Instance?.GetCurrentPlanetGenerator();

        // Unsubscribe from surface event
        if (_surfaceEventSource != null)
        {
            _surfaceEventSource.OnSurfaceGenerated -= HandleSurfaceGenerated;
            _surfaceEventSource = null;
        }

        if (gen == null) return;
        BuildChunks(gen);
    }

    #endregion

    #region Chunk Building

    /// <summary>
    /// Build all chunks for the given planet generator.
    /// Uses the same texture baking pipeline as FlatMapTextureRenderer.
    /// Heavy work (LUT building, biome index map) is spread across multiple frames via coroutine.
    /// </summary>
    public void BuildChunks(PlanetGenerator planetGen)
    {
        if (planetGen == null || planetGen.Grid == null || planetGen.Grid.TileCount <= 0)
        {
            Debug.LogWarning("[HexMapChunkManager] Cannot build: missing planet generator or grid.");
            return;
        }

        // Enforce layer gate: do not build chunks if planet has no Surface layer
        if (!planetGen.HasLayer(GameManager.PlanetLayerType.Surface))
        {
            Debug.Log("[HexMapChunkManager] Surface layer not present on planet; skipping chunk build.");
            return;
        }

        // Stop any in-progress build coroutine to avoid overlapping builds
        if (_buildCoroutine != null)
        {
            StopCoroutine(_buildCoroutine);
            _buildCoroutine = null;
        }
        CancelPendingLutBuild();

        _mapUnfinished = true;
        _buildCoroutine = StartCoroutine(BuildChunksCoroutine(planetGen));
    }

    private bool _mapUnfinished;
    private float _stageSince;
    private readonly System.Text.StringBuilder _stageTimes = new System.Text.StringBuilder();

    /// <summary>False until the land, the water and every plant of the current map stand.</summary>
    public bool IsMapFinished => !_mapUnfinished && (vegetationRenderer == null || !vegetationRenderer.IsBuilding);
    /// <summary>How far the drawing of the map has come, from 0 to 1.</summary>
    public float MapProgress => _mapUnfinished ? _mapProgress : vegetationRenderer != null ? 0.7f + 0.3f * vegetationRenderer.Progress : 1f;
    /// <summary>What is being drawn right now, in words for the loading screen.</summary>
    public string MapStage => _mapUnfinished ? _mapStage : "Growing forests and grass...";
    private float _mapProgress;
    private string _mapStage = "Drawing the land...";

    private void BeginStage(string stage, float progress)
    {
        _mapStage = stage;
        _mapProgress = progress;
    }

    private void EndStage(string what)
    {
        float now = Time.realtimeSinceStartup;
        _stageTimes.Append(what).Append(' ').Append((now - _stageSince).ToString("F1")).Append(" s, ");
        _stageSince = now;
    }

    /// <summary>
    /// Coroutine version of BuildChunks that spreads heavy work (LUT building, biome index map)
    /// across multiple frames to avoid blocking the main thread during planet generation.
    /// </summary>
    private void CancelPendingLutBuild()
    {
        if (!pendingLut.IsCreated) return;
        pendingLutJob.Complete();
        pendingLut.Dispose();
        pendingLut = default;
        pendingLutJob = default;
    }

    private System.Collections.IEnumerator BuildChunksCoroutine(PlanetGenerator planetGen)
    {
        // Clean up existing chunks
        DestroyAllChunks();
        _stageTimes.Clear();
        _stageSince = Time.realtimeSinceStartup;
        BeginStage("Painting the ground...", 0f);

        this.planetGenerator = planetGen;
        this.grid = planetGen.Grid;
        ResolveTerrainStyle();
        if (campaignTerrainStyle != null)
            Debug.Log(_style.profileActive
                ? $"[TerrainStyle] Profile '{campaignTerrainStyle.name}' is active for {planetGen.planetType}. Manager overrides: {managerOverrides}."
                : $"[TerrainStyle] Profile '{campaignTerrainStyle.name}' does not list {planetGen.planetType}; using legacy terrain settings.", this);

        // Get map dimensions — prefer the grid's own dimensions (authoritative source)
        // since the grid knows exactly how large it was built. GameManager preset values
        // can be stale/mismatched if the grid was built with different dimensions.
        float gridW = grid.HorizontalPeriod;
        float gridH = grid.MapHeight;

        if (gridW > 0.001f && gridH > 0.001f)
        {
            mapWidth = gridW;
            mapHeight = gridH;
        }

        else if (GameManager.Instance != null)
        {
            // Fallback to GameManager if grid dimensions aren't set yet
            float gmW = GameManager.Instance.GetFlatMapWidth();
            float gmH = GameManager.Instance.GetFlatMapHeight();
            if (gmW > 0.001f && gmH > 0.001f)
            {
                mapWidth = gmW;
                mapHeight = gmH;
            }
        }

        if (mapWidth <= 0.001f || mapHeight <= 0.001f)
        {
            Debug.LogError($"[HexMapChunkManager] Map dimensions are invalid! gridW={gridW}, gridH={gridH}, mapWidth={mapWidth}, mapHeight={mapHeight}");
        }
        else
        {
            // Debug.Log — Map dimensions (disabled to reduce console noise)
        }

        columnWidth = mapWidth / chunksX;
        PrepareModularMountainPlan();

        // --- BURST: Build LUT using Burst-compiled parallel job (all CPU cores) ---
        float buildStartTime = enableBuildProfiling ? Time.realtimeSinceStartup : 0f;
        float lastPhaseTime = buildStartTime;
        if (!EquirectLUTBuilder.TryScheduleLUT(grid, textureWidth, textureHeight, Allocator.Persistent,
            out pendingLut, out pendingLutJob))
        {
            Debug.LogError("[HexMapChunkManager] Failed to build LUT via Burst!");
            _mapUnfinished = false;
            _buildCoroutine = null;
            yield break;
        }

        JobHandle.ScheduleBatchedJobs();
        int[] preBuiltLUT;
        try
        {
            while (!pendingLutJob.IsCompleted) yield return null;
            pendingLutJob.Complete();
            preBuiltLUT = pendingLut.ToArray();
        }
        finally
        {
            CancelPendingLutBuild();
        }

        if (enableBuildProfiling)
        {
            float now = Time.realtimeSinceStartup;
            Debug.Log($"[HexMapChunkManager][Profile] LUT build (Burst): {(now - lastPhaseTime) * 1000f:F2} ms");
            lastPhaseTime = now;
        }

        // Bake texture using PlanetTextureBaker with pre-built LUT (GPU bake is fast; LUT was the bottleneck)
        BakeTexture(preBuiltLUT);

        // --- BATCHED: Build biome visual maps with yielding for heavy texture operations ---
        yield return StartCoroutine(BuildBiomeVisualMapsCoroutine());

        if (enableBuildProfiling)
        {
            float now = Time.realtimeSinceStartup;
            Debug.Log($"[HexMapChunkManager][Profile] Biome visuals: {(now - lastPhaseTime) * 1000f:F2} ms");
            lastPhaseTime = now;
        }

        int lutWidth = bakeResult.width > 0 ? bakeResult.width : textureWidth;
        int lutHeight = bakeResult.height > 0 ? bakeResult.height : textureHeight;
        seasonMaskWidth = Mathf.Max(1, lutWidth / chunksX);
        seasonMaskHeight = Mathf.Max(1, lutHeight / chunksZ);

        if (bakeResult.texture == null)
        {
            Debug.LogError("[HexMapChunkManager] Failed to bake texture!");
            _mapUnfinished = false;
            _buildCoroutine = null;
            yield break;
        }

        BuildEnvironment();
        CreateSharedMaterial();

        if (logTransformChainOnBuild && ShouldRunDiagnostics())
        {
            LogTransformDiagnostics();
        }

        // Create column parents for wrap teleportation
        CreateColumnParents();

        // Create chunks (batched)
        yield return StartCoroutine(CreateChunksCoroutine());

        // Assign tiles to chunks (batched)
        yield return StartCoroutine(AssignTilesToChunksCoroutine());

        if (enableBuildProfiling)
        {
            float now = Time.realtimeSinceStartup;
            Debug.Log($"[HexMapChunkManager][Profile] Create+Assign chunks: {(now - lastPhaseTime) * 1000f:F2} ms");
            lastPhaseTime = now;
        }

        // Initialize per-chunk season masks
        UpdateSeasonMasksForCurrentSeason();

        // Build all chunk meshes (batched)
        EndStage("ground textures");
        BeginStage("Raising hills and mountains...", 0.15f);
        yield return StartCoroutine(RefreshAllChunksCoroutine());
        EndStage("land");

        // Modular pieces sit on top of the continuous procedural foundation.
        if (mountainVisualRenderer != null)
        {
            yield return StartCoroutine(mountainVisualRenderer.BuildVisualsCoroutine(Mathf.Max(1, chunksPerBatch * 16)));
            RefreshGhostMountainCopies();
        }

        if (vegetationRenderer == null)
            vegetationRenderer = GetComponent<CampaignVegetationRenderer>() ?? gameObject.AddComponent<CampaignVegetationRenderer>();
        vegetationRenderer.Configure(this, vegetationDatabase, vegetationQualityProfile, planetGen);
        vegetationRenderer.SetLighting(_vegetationLighting);
        vegetationRenderer.Rebuild();

        // Build chunk-based water and foam meshes (batched)
        BeginStage("Filling rivers, lakes and seas...", 0.55f);
        yield return StartCoroutine(BuildAllWaterMeshesCoroutine());

        // Build continuous SDF water mesh (batched)
        yield return StartCoroutine(BuildContinuousRiverSurfaceMeshCoroutine());

        // Build cheap ocean plane last (ensures "water everywhere" even if SDF is inland-only)
        BuildOceanPlane();
        BuildShoreDistanceField();

        // Create picking collider for WorldPicker
        CreatePickingCollider();

        // Create per-layer picking colliders for water surface and orbit
        CreateLayerPickingColliders();

        // Update WorldPicker with our LUT and collider
        UpdateWorldPicker();

        if (debugTerrainRelief || ShouldRunDiagnostics())
            LogTerrainReliefDiagnostics();

        // Create orbit highlight overlay (flat transparent mesh at orbit height)
        CreateOrbitOverlayMesh();

        // Create water surface highlight overlay (flat transparent mesh at water level)
        CreateWaterSurfaceOverlayMesh();

        // Initialize terrain overlays
        InitializeTerrainOverlays();

        // (FlatMapTextureRenderer removed — HexMapChunkManager is the sole renderer)

        if (enableBuildProfiling)
        {
            float now = Time.realtimeSinceStartup;
            Debug.Log($"[HexMapChunkManager][Profile] Total BuildChunks: {(now - buildStartTime) * 1000f:F2} ms");
        }

        // A layer switch can happen while the batched build is running. Reapply the
        // last requested state after every terrain/water/picking helper now exists.
        ApplyViewLayer(currentViewLayer);
        CaptureGeometryStamps();
        ReconcileTerrainBoundObjects();
        EndStage("water");
        Debug.Log($"[Loading] Map drawn: {_stageTimes}plants are at {(vegetationRenderer != null ? vegetationRenderer.Progress : 1f):P0}.");
        _mapUnfinished = false;
        _buildCoroutine = null;
    }

    /// <summary>One-shot correction for presentation objects that may have spawned before terrain finished.</summary>
    private void ReconcileTerrainBoundObjects()
    {
        if (planetGenerator == null) return;
        int planetIndex = planetGenerator.planetIndex;
        TileSystem tiles = TileSystem.GetForPlanet(planetIndex);
        if (tiles == null) return;

        foreach (var band in FindObjectsByType<Band>(FindObjectsInactive.Include))
            if (band.PlanetIndex == planetIndex && band.CurrentTileIndex >= 0)
            {
                band.transform.position = ReconcileObjectPosition(tiles, band.CurrentTileIndex, band.transform.position);
                RegisterObjectForWrapAtTile(band.CurrentTileIndex, band.gameObject);
            }

        foreach (var unit in FindObjectsByType<BaseUnit>(FindObjectsInactive.Include))
            if (unit.planetIndex == planetIndex && unit.currentLayer == TileLayer.Surface && unit.currentTileIndex >= 0)
            {
                unit.transform.position = ReconcileObjectPosition(tiles, unit.currentTileIndex, unit.transform.position);
                RegisterObjectForWrapAtTile(unit.currentTileIndex, unit.gameObject);
            }

        foreach (var herd in FindObjectsByType<Herd>(FindObjectsInactive.Include))
            if (herd.planetIndex == planetIndex && herd.currentTileIndex >= 0)
            {
                herd.transform.position = ReconcileObjectPosition(tiles, herd.currentTileIndex, herd.transform.position);
                RegisterObjectForWrapAtTile(herd.currentTileIndex, herd.gameObject);
            }

        foreach (var resource in FindObjectsByType<ResourceInstance>(FindObjectsInactive.Include))
            if (resource.planetIndex == planetIndex && resource.tileIndex >= 0 && resource.data != null && !resource.data.isOrbitalResource)
            {
                var local = transform.InverseTransformPoint(resource.transform.position);
                local.y = SampleRenderedTerrainSurfaceY(resource.tileIndex, local.x, local.z);
                resource.GroundToSurface(transform.TransformPoint(local).y, resource.data.visualGroundOffset);
                RegisterObjectForWrapAtTile(resource.tileIndex,resource.gameObject);
            }

        foreach (var improvement in FindObjectsByType<ImprovementInstance>(FindObjectsInactive.Include))
            if (improvement.PlanetIndex == planetIndex && improvement.tileIndex >= 0 && improvement.spaceTileIndex < 0)
            {
                improvement.transform.position = ReconcileObjectPosition(tiles, improvement.tileIndex, improvement.transform.position);
                RegisterObjectForWrapAtTile(improvement.tileIndex, improvement.gameObject);
            }

        foreach (var city in FindObjectsByType<City>(FindObjectsInactive.Include))
            if (city.planetIndex == planetIndex && city.centerTileIndex >= 0)
            {
                city.transform.position = ReconcileObjectPosition(tiles, city.centerTileIndex, city.transform.position);
                RegisterObjectForWrapAtTile(city.centerTileIndex, city.gameObject);
                city.RefreshCityVisual(force: true); // its houses stand on the ground as it is now
            }

        AncientRuinsManager.Instance?.ReconcileTerrainPositions(planetGenerator, tiles, this);
        RestoreWrapRegistrations();
    }

    /// <summary>
    /// A terrain rebuild discards the column registry. Every object that registered through a
    /// tile index is put back from that canonical index, whatever wrapped image it sits on.
    /// </summary>
    private void RestoreWrapRegistrations()
    {
        if (_wrapTileRegistry.Count == 0 || planetGenerator == null) return;
        int planet = planetGenerator.planetIndex;
        _wrapRegistryScratch.Clear();
        foreach (var pair in _wrapTileRegistry)
            if (!pair.Key || (pair.Value.planet == planet && !_objectToColumn.ContainsKey(pair.Key)))
                _wrapRegistryScratch.Add(pair.Key);
        foreach (var go in _wrapRegistryScratch)
        {
            if (!go) _wrapTileRegistry.Remove(go);
            else RegisterObjectForWrapAtTile(_wrapTileRegistry[go].tile, go);
        }
        _wrapRegistryScratch.Clear();
    }

    private Vector3 ReconcileObjectPosition(TileSystem tiles, int tile, Vector3 position)
    {
        var local = transform.InverseTransformPoint(position);
        return grid != null && grid.GetTileAtPosition(local) == tile
            ? transform.TransformPoint(tiles.GetTileSurfacePosition(tile, local))
            : tiles.GetTileSurfacePosition(tile);
    }

    private void BakeTexture(int[] preBuiltLUT = null)
    {
        // GPU-only baking (CPU path removed). Requires a compute shader.
        if (textureBakerComputeShader == null)
        {
            Debug.LogError("[HexMapChunkManager] textureBakerComputeShader is NULL. PlanetTextureBaker is GPU-only now, so baking cannot proceed.");
            bakeResult = new PlanetTextureBaker.BakeResult { width = textureWidth, height = textureHeight };
            return;
        }

        // Note: GPU baker uses per-tile colors; for non-BiomeColors render modes this is an approximation.
        // Pass pre-built LUT when available to avoid redundant synchronous LUT rebuild.
        bakeResult = PlanetTextureBaker.BakeGPU(planetGenerator, null, textureBakerComputeShader, textureWidth, textureHeight, false, preBuiltLUT);
    }

    private void BuildBiomeVisualMaps()
    {
        if (planetGenerator == null || grid == null || !grid.IsBuilt)
        {
            Debug.LogWarning("[HexMapChunkManager] Cannot build biome visuals: missing grid.");
            return;
        }

        if (biomeVisualDatabase == null || biomeVisualDatabase.biomes == null || biomeVisualDatabase.biomes.Count == 0)
        {
            Debug.LogWarning("[HexMapChunkManager] Missing biome visual database. Terrain visuals will be incomplete.");
            return;
        }

        int width = textureWidth;
        int height = textureHeight;

        // Reuse the LUT already built by BakeTexture() / PlanetTextureBaker.BakeGPU() —
        // don't rebuild it here (previously allocated another 16 MB duplicate).
        if (bakeResult.lut == null || bakeResult.lut.Length != width * height)
        {
            // Fallback: only build if BakeTexture didn't produce one (shouldn't happen)
            bakeResult.lut = EquirectLUTBuilder.BuildLUT(grid, width, height);
            bakeResult.width = width;
            bakeResult.height = height;
        }

        BuildBiomeLookup();
        BuildBiomeTextureArrays();
        BuildBiomeIndexMap(width, height);
    }

    /// <summary>
    /// Coroutine version of BuildBiomeVisualMaps that uses a Burst job for BiomeIndexMap generation
    /// instead of per-pixel coroutine strips.
    /// </summary>
    private System.Collections.IEnumerator BuildBiomeVisualMapsCoroutine()
    {
        if (planetGenerator == null || grid == null || !grid.IsBuilt)
        {
            Debug.LogWarning("[HexMapChunkManager] Cannot build biome visuals: missing grid.");
            yield break;
        }

        if (biomeVisualDatabase == null || biomeVisualDatabase.biomes == null || biomeVisualDatabase.biomes.Count == 0)
        {
            Debug.LogWarning("[HexMapChunkManager] Missing biome visual database. Terrain visuals will be incomplete.");
            yield break;
        }

        int width = textureWidth;
        int height = textureHeight;

        if (bakeResult.lut == null || bakeResult.lut.Length != width * height)
        {
            bakeResult.lut = EquirectLUTBuilder.BuildLUT(grid, width, height);
            bakeResult.width = width;
            bakeResult.height = height;
        }

        BuildBiomeLookup();
        BuildBiomeTextureArrays();
        yield return null;

        // BURST: Build biome index map via parallel job
        BuildBiomeIndexMapBurst(width, height);
        yield return null;

    }

    private void BuildBiomeLookup()
    {
        biomeIndexLookup = new Dictionary<Biome, int>();
        int index = 0;
        foreach (var entry in biomeVisualDatabase.biomes)
        {
            if (entry == null) continue;
            biomeIndexLookup[entry.biome] = index++;
        }
    }

    private void BuildBiomeTextureArrays()
    {
        // Build flattened surface library (families + variants) via BiomeVisualDatabase
        var visuals = biomeVisualDatabase?.biomes;
        int count = visuals?.Count ?? 0;
        if (count == 0) return;

        if (clearSurfaceLibraryCacheBeforeBuild)
            BiomeVisualDatabase.ClearAllCachedSurfaceLibraries();

        const int surfaceSize = BiomeVisualDatabase.CampaignSurfaceResolution;
        var lib = biomeVisualDatabase.BuildSurfaceLibrary(surfaceSize, surfaceSize);
        if (lib != null)
        {
            // Use flattened arrays as the texture sources
            biomeAlbedoArray = lib.albedoArray;
            biomeNormalArray = lib.normalArray;
            biomeMaskArray = lib.maskArray;
            biomeEmissiveArray = lib.emissiveArray;
            biomeHeightArray = lib.heightArray;

            // Build per-biome mapping vectors for base and optional mountain overrides.
            biomeSurfaceMapArray = new Vector4[count];
            biomeMountainSurfaceMapArray = new Vector4[count];
            for (int i = 0; i < count; i++)
            {
                int surfaceIndex = (lib.biomeToSurfaceIndex != null && i < lib.biomeToSurfaceIndex.Length) ? lib.biomeToSurfaceIndex[i] : -1;
                if (surfaceIndex >= 0 && surfaceIndex < lib.surfaceStartSlice.Length)
                {
                    int start = lib.surfaceStartSlice[surfaceIndex];
                    int variants = lib.surfaceVariantCounts[surfaceIndex];
                    int mountainStart = (lib.surfaceMountainStartSlice != null && surfaceIndex < lib.surfaceMountainStartSlice.Length) ? lib.surfaceMountainStartSlice[surfaceIndex] : start;
                    int mountainVariants = (lib.surfaceMountainVariantCounts != null && surfaceIndex < lib.surfaceMountainVariantCounts.Length) ? lib.surfaceMountainVariantCounts[surfaceIndex] : 0;
                    int forced = (lib.biomeForcedVariant != null && i < lib.biomeForcedVariant.Length) ? lib.biomeForcedVariant[i] : -1;
                    biomeSurfaceMapArray[i] = new Vector4(start, variants, surfaceIndex, forced);
                    biomeMountainSurfaceMapArray[i] = new Vector4(mountainStart, mountainVariants, surfaceIndex, forced);
                }
                else
                {
                    biomeSurfaceMapArray[i] = new Vector4(0, 1, 0, -1);
                    biomeMountainSurfaceMapArray[i] = new Vector4(0, 0, 0, -1);
                }
            }

            // Build a 1D RGBAFloat texture for shader lookup (width = biome count)
            try
            {
                biomeSurfaceMapTexture = new Texture2D(count, 1, TextureFormat.RGBAFloat, false, true);
                biomeSurfaceMapTexture.wrapMode = TextureWrapMode.Repeat;
                biomeSurfaceMapTexture.filterMode = FilterMode.Point;
                var cols = new Color[count];
                for (int i = 0; i < count; i++)
                {
                    var v = biomeSurfaceMapArray[i];
                    cols[i] = new Color(v.x, v.y, v.z, v.w);
                }
                biomeSurfaceMapTexture.SetPixels(cols);
                biomeSurfaceMapTexture.Apply(false, false);
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[HexMapChunkManager] Failed to create biome surface map texture: {ex.Message}");
                biomeSurfaceMapTexture = null;
            }

            // Build per-biome emissive param texture (RGB = tint, A = intensity)
            try
            {
                biomeEmissiveMapTexture = new Texture2D(count, 1, TextureFormat.RGBAFloat, false, true);
                biomeEmissiveMapTexture.wrapMode = TextureWrapMode.Repeat;
                biomeEmissiveMapTexture.filterMode = FilterMode.Point;
                var ecols = new Color[count];
                for (int i = 0; i < count; i++)
                {
                    var entry = visuals[i];
                    if (entry != null)
                    {
                        ecols[i] = new Color(entry.emissiveTint.r, entry.emissiveTint.g, entry.emissiveTint.b, entry.emissiveIntensity);
                    }
                    else
                    {
                        ecols[i] = new Color(0f, 0f, 0f, 0f);
                    }
                }
                biomeEmissiveMapTexture.SetPixels(ecols);
                biomeEmissiveMapTexture.Apply(false, false);
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[HexMapChunkManager] Failed to create biome emissive map texture: {ex.Message}");
                biomeEmissiveMapTexture = null;
            }

            // Populate dynamic per-biome material parameters
            biomeParamsArray = new Vector4[count];
            for (int i = 0; i < count; i++)
            {
                var entry = visuals[i];
                    if (entry != null)
                    {
                        // Tiling fallback: if biome.tiling is <= 0, use the SurfaceFamily defaultTiling (explicit fallback).
                        float tiling = entry.tiling;
                        if (tiling <= 0f && entry.surfaceFamily != null)
                            tiling = entry.surfaceFamily.defaultTiling;
                        // Consolidation: use the seasonal winter response's snow value as the
                        // per-biome shader parameter. This makes the seasonal response the
                        // authoritative source for biome snow intensity.
                        float retentionFromSeason = entry.winterResponse.snow;
                        biomeParamsArray[i] = new Vector4(tiling, retentionFromSeason, entry.inherentWetness, entry.isWaterBiome ? 1f : 0f);
                    }
                else
                {
                    biomeParamsArray[i] = new Vector4(1f, 0f, 0f, 0f);
                }
            }

            // Build per-biome roughness offset array (packed: 4 biomes per Vector4, 16 Vector4s = 64 biomes max)
            biomeRoughnessOffsetsArray = new Vector4[16];
            for (int i = 0; i < count; i++)
            {
                var entry = visuals[i];
                float ro = (entry != null && entry.surfaceFamily != null) ? entry.surfaceFamily.roughnessOffset : 0f;
                int vecIdx = i / 4;
                int comp = i % 4;
                var v = biomeRoughnessOffsetsArray[vecIdx];
                v[comp] = ro;
                biomeRoughnessOffsetsArray[vecIdx] = v;
            }

            biomeAlbedoArray.wrapMode = TextureWrapMode.Repeat;
            biomeNormalArray.wrapMode = TextureWrapMode.Repeat;
            biomeMaskArray.wrapMode = TextureWrapMode.Repeat;

            // Build slice-to-biome reverse map: for each texture array slice, store which biome index owns it.
            // This lets the shader look up per-biome dynamic parameters from each surface slice.
            int totalSlices = biomeAlbedoArray != null ? biomeAlbedoArray.depth : 0;
            if (sliceToBiomeMap != null) DestroyImmediate(sliceToBiomeMap);
            sliceToBiomeMap = new Texture2D(totalSlices, 1, TextureFormat.RFloat, false, true)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                name = "SliceToBiomeMap"
            };
            var slicePixels = new Color[totalSlices];
            for (int bi = 0; bi < count; bi++)
            {
                if (biomeSurfaceMapArray == null || bi >= biomeSurfaceMapArray.Length) continue;
                var map = biomeSurfaceMapArray[bi];
                int startSlice = Mathf.Max(0, Mathf.RoundToInt(map.x));
                int variantCount = Mathf.Max(1, Mathf.RoundToInt(map.y));
                for (int v = 0; v < variantCount; v++)
                {
                    int si = startSlice + v;
                    if (si >= 0 && si < totalSlices)
                        slicePixels[si] = new Color(bi, 0, 0, 1);
                }

                if (biomeMountainSurfaceMapArray == null || bi >= biomeMountainSurfaceMapArray.Length) continue;
                var mountainMap = biomeMountainSurfaceMapArray[bi];
                int mountainStart = Mathf.Max(0, Mathf.RoundToInt(mountainMap.x));
                int mountainVariantCount = Mathf.Max(0, Mathf.RoundToInt(mountainMap.y));
                for (int v = 0; v < mountainVariantCount; v++)
                {
                    int si = mountainStart + v;
                    if (si >= 0 && si < totalSlices)
                        slicePixels[si] = new Color(bi, 0, 0, 1);
                }
            }
            sliceToBiomeMap.SetPixels(slicePixels);
            sliceToBiomeMap.Apply(false, false);

            ValidateAuthoredEarthSurfaceMappings(visuals);
            BuildCampaignStyleData();

            return;
        }

        // STRICT MODE:
        // No per-biome RGBA32 fallback arrays. If the surface library failed to build, fix the SurfaceFamilyData assets
        // (size/format/mip consistency) rather than silently allocating uncompressed arrays at runtime.
        // The database reports the specific invalid source once. Leave the terrain in its neutral fallback.
        biomeAlbedoArray = null;
        biomeNormalArray = null;
        biomeMaskArray = null;
        biomeHeightArray = null;
        biomeEmissiveArray = null;
        biomeParamsArray = null;
        biomeSurfaceMapArray = null;
        biomeMountainSurfaceMapArray = null;
        biomeSurfaceMapTexture = null;
        biomeEmissiveMapTexture = null;
        return;
    }

    /// <summary>
    /// Development validation only. It documents authored Earth mappings without ever
    /// remapping a biome or substituting a fallback family.
    /// </summary>
    private static void ValidateAuthoredEarthSurfaceMappings(IList<BiomeVisualData> visuals)
    {
        var expected = new Dictionary<string, string>
        {
            { "Temperate", "Temperate Family" },
            { "Plains", "Savannah and Plains Family" },
            { "Savannah", "Savannah and Plains Family" },
            { "Desert", "Desert Family" },
            { "Tropical", "Tropical Family" },
            { "Tundra", "Snow Family" },
        };

        foreach (var visual in visuals)
        {
            if (visual == null || !expected.TryGetValue(visual.biome.ToString(), out string expectedFamily))
                continue;

            string actualFamily = visual.surfaceFamily != null ? visual.surfaceFamily.name : "NULL";
            string message = $"[TerrainSurfaceValidation] {visual.biome} -> {actualFamily}";
            if (actualFamily == expectedFamily)
                Debug.Log(message + (visual.biome.ToString() == "Tundra" ? " (authored pale mapping; not a shader fallback)" : string.Empty));
            else
                Debug.LogWarning($"{message}; expected authored mapping '{expectedFamily}'. Mapping was not changed.");
        }
    }

    private static int ChooseSurfaceVariant(int stableSeed, int variantCount, int forcedVariant)
    {
        if (variantCount <= 1) return 0;
        if (forcedVariant >= 0 && forcedVariant < variantCount)
            return forcedVariant;

        unchecked
        {
            int h = stableSeed * 1103515245 + 12345;
            return Mathf.Abs(h) % variantCount;
        }
    }

    private float GetOceanWaterSurfaceY(float additionalOffset = 0f)
    {
        float baseOceanY = useManualOceanWaterY
            ? manualOceanWaterY
            : (planetGenerator != null ? planetGenerator.SeaLevelWorldY : 0f);
        return baseOceanY + waterYOffset + shorelineWaterOffset + additionalOffset;
    }

    private float GetTileWaterSurfaceY(int tileIndex, HexTileData tile, float additionalOffset = 0f)
    {
        if (tile.waterType == TileWaterType.Ocean)
            return GetOceanWaterSurfaceY(additionalOffset);

        if (UsesGeographicalElevation && EnsureGeographicalElevation() && tileIndex >= 0 && tileIndex < _geographicalWater.Length)
            return _geographicalWater[tileIndex] + additionalOffset;

        // Inland water lies in a cut below flat ground: lakes at the top of the allowed depth range,
        // rivers falling from there toward the sea. Neither may drop under the ocean plane.
        ref readonly TerrainStyleValues s = ref Style;
        float inlandY;
        if (tile.isRiver)
            inlandY = GetRenderedTerrainWorldY(tileIndex) - Mathf.Lerp(s.riverMaximumDepth, s.riverMinimumDepth, tile.renderedRiverSurface01);
        else
            inlandY = (planetGenerator != null ? planetGenerator.SeaLevelWorldY : 0f) + s.flatHeightAboveSea - s.riverMinimumDepth;
        return Mathf.Max(inlandY + steppedInlandWaterSurfaceOffset + riverSurfaceLift, GetOceanWaterSurfaceY()) + additionalOffset;
    }

    /// <summary>
    /// CAMPAIGN TERRAIN CONTRACT: HexTileData elevation is simulation data; this manager owns
    /// rendered Y. Visible Surface objects use TileSystem.GetTileSurfacePosition.
    /// Oceans use SeaLevelWorldY, inland water uses its rendered owner tile, and picking uses
    /// the exact mesh. Never use simulation elevation directly as visible campaign Y.
    /// </summary>
    public float GetRenderedTerrainWorldY(int tileIndex)
    {
        float seaLevelWorldY = planetGenerator != null ? planetGenerator.SeaLevelWorldY : 0f;
        if (planetGenerator == null || planetGenerator.data == null ||
            !planetGenerator.data.TryGetValue(tileIndex, out HexTileData tile))
        {
            return seaLevelWorldY - oceanFloorDepthBelowSea;
        }

        if (!tile.isLand)
        {
            switch (tile.underwaterBiome)
            {
                case Biome.Trench:
                    return seaLevelWorldY - trenchDepthBelowSea;
                case Biome.AbyssalPlains:
                    return seaLevelWorldY - abyssalDepthBelowSea;
                default:
                    return seaLevelWorldY - oceanFloorDepthBelowSea;
            }
        }

        ref readonly TerrainStyleValues s = ref Style;
        if (s.modularMountains && mountainVisualRenderer != null && mountainVisualRenderer.HasPlacement(tileIndex))
            return GetModularMountainFoundationY(tileIndex);
        if (UsesGeographicalElevation && EnsureGeographicalElevation() && tileIndex >= 0 && tileIndex < _geographicalCenters.Length)
            return _geographicalCenters[tileIndex];
        float regionalRelief = GetRegionalLandRelief(tileIndex, tile);
        switch (tile.elevationTier)
        {
            case ElevationTier.Mountain:
                float nominalMountainY = seaLevelWorldY + s.mountainHeightAboveSea;
                float highestPossibleHillY = seaLevelWorldY + s.mountainHeightAboveSea - s.minimumHillToMountainStep;
                float minimumMountainY = highestPossibleHillY + 0.01f;
                // Generated ranges are governed by their coherent macro envelope. Per-tile relief
                // and broad noise remain deliberately secondary; isolated peaks retain the old signal.
                float mountainSignal = tile.mountainRangeId >= 0
                    ? Mathf.Clamp01(tile.mountainRangeProfile01 + (tile.visualRelief01 - 0.5f) * 0.16f + GetMountainMacroHeightOffset(tileIndex) * 0.45f)
                    : Mathf.Clamp01(tile.visualRelief01 + GetMountainMacroHeightOffset(tileIndex));
                float mountainLow = Mathf.Max(minimumMountainY, nominalMountainY - s.mountainHeightVariation);
                float mountainHigh = nominalMountainY + s.mountainHeightVariation;
                return (enableMountainHeightVariation ? Mathf.Lerp(mountainLow, mountainHigh, mountainSignal) : nominalMountainY) + regionalRelief;
            case ElevationTier.Hill:
                float nominalHillY = seaLevelWorldY + s.hillHeightAboveSea;
                float minimumHillY = seaLevelWorldY + s.flatHeightAboveSea + s.minimumFlatToHillStep;
                float maximumHillY = seaLevelWorldY + s.mountainHeightAboveSea - s.minimumHillToMountainStep;
                // Misconfigured nominal tier distances collapse safely to their midpoint.
                if (minimumHillY > maximumHillY)
                    return (minimumHillY + maximumHillY) * 0.5f + regionalRelief;
                if (!enableHillHeightVariation) return Mathf.Clamp(nominalHillY, minimumHillY, maximumHillY) + regionalRelief;
                // Shrink the requested interval before mapping into it. Unlike a final hard
                // clamp, this keeps the whole relief distribution rather than making plateaus.
                float hillLow = Mathf.Max(minimumHillY, nominalHillY - s.hillHeightVariation);
                float hillHigh = Mathf.Min(maximumHillY, nominalHillY + s.hillHeightVariation);
                // Regional mode takes most of the height from the broad wrap-periodic signal, so
                // neighboring hills form one upland instead of individual pillars.
                float hillSignal = s.regionalHills
                    ? Mathf.Clamp01(Mathf.Lerp(0.5f + 0.75f * GetHillMacroSignal(tileIndex), tile.visualRelief01, s.hillLocalReliefInfluence))
                    : Mathf.Clamp01(tile.visualRelief01 + GetHillMacroHeightOffset(tileIndex));
                return Mathf.Lerp(hillLow, hillHigh, hillSignal) + regionalRelief;
            default:
                float flatY = seaLevelWorldY + s.flatHeightAboveSea;
                if (grid != null && tileIndex >= 0 && tileIndex < grid.TileCount && !tile.isRiver && !tile.isLake)
                {
                    Vector3 center = grid.tileCenters[tileIndex];
                    flatY += SampleSurfaceUndulation(center.x, center.z);
                }
                return Mathf.Max(seaLevelWorldY + 0.05f, flatY) + regionalRelief;
        }
    }

    private float GetRegionalLandRelief(int tileIndex, HexTileData tile)
    {
        ref readonly TerrainStyleValues s = ref Style;
        if (s.regionalLandRelief <= 0f || tile.IsWaterTile || grid == null ||
            tileIndex < 0 || tileIndex >= grid.TileCount || mapWidth <= 0.0001f)
            return 0f;

        if (_regionalReliefCache == null || _regionalReliefCache.Length != grid.TileCount)
        {
            _regionalReliefCache = new float[grid.TileCount];
            _regionalReliefCached = new bool[grid.TileCount];
        }
        if (_regionalReliefCached[tileIndex])
            return _regionalReliefCache[tileIndex];

        Vector3 center = grid.tileCenters[tileIndex];
        int seed = unchecked(planetGenerator.Seed * 486187739 + surfaceUndulationSeed);
        float signal = PeriodicRollingNoise(center.x, center.z, _hexRadius * s.regionalLandReliefScaleHexes, seed ^ 0x174e5a1);
        float generatedRelief = tile.elevationTier == ElevationTier.Flat
            ? Mathf.InverseLerp(planetGenerator.flatElevationMin, planetGenerator.flatElevationMax, tile.elevation)
            : Mathf.Clamp01(tile.visualRelief01);
        float relief = s.regionalLandRelief * (0.5f + signal * 0.44f + (generatedRelief - 0.5f) * 0.1f);
        _regionalReliefCache[tileIndex] = relief;
        _regionalReliefCached[tileIndex] = true;
        return relief;
    }

    private bool UsesGeographicalElevation =>
        Style.profileActive && _activeStyle != null && _activeStyle.enableGeographicalElevation &&
        (managerOverrides & CampaignTerrainStyleOverride.ElevationHeights) == 0;

    private void InvalidateGeographicalElevation()
    {
        WaitForGroundWorkers();
        _geographicalCenters = null;
        _geographicalWater = null;
        _geographicalFoundations = null;
        _geographicalCorners = null;
        _geographicalGenerated = null;
        _geographicalContinental = null;
        _geographicalRegional = null;
        _geographicalLocal = null;
        _geographicalCoastDistance = null;
        _geographicalRiverDistance = null;
        _geographicalLakeDistance = null;
        _shoreline = null;
        _mountainField = null;
    }

    private bool EnsureGeographicalElevation()
    {
        if (grid == null || !grid.IsBuilt || planetGenerator == null || planetGenerator.data == null || mapWidth <= 0.0001f)
            return false;
        if (_geographicalCenters != null && _geographicalCenters.Length == grid.TileCount) return true;

        int count = grid.TileCount;
        var profile = _activeStyle;
        float sea = GetOceanWaterSurfaceY();
        float radius = grid.GetLookupData().s;
        int seed = unchecked(planetGenerator.Seed * 486187739 + surfaceUndulationSeed);
        var centers = BuildCampaignHeights(planetGenerator,grid,sea,out var water,out var coast,out var river,out var lake);
        var foundations = new float[count];
        var generatedLayer = new float[count];
        var continentalLayer = new float[count];
        var regionalLayer = new float[count];
        var localLayer = new float[count];
        for (int i=0;i<count;++i)
        {
            if (!TryGetTile(i,out var tile) || !tile.isLand) continue;
            var pos = grid.tileCenters[i];
            float scale = radius * 1.7320508f / (2f * Mathf.PI);
            continentalLayer[i] = 0.5f + 0.5f * PeriodicRollingNoise(pos.x,pos.z,scale*profile.continentalScaleHexes,seed ^ 0x174e5a1);
            regionalLayer[i] = 0.5f + 0.5f * PeriodicRollingNoise(pos.x,pos.z,scale*profile.regionalScaleHexes,seed ^ 0x2357ab);
            localLayer[i] = 0.5f + 0.5f * PeriodicRollingNoise(pos.x,pos.z,scale*profile.localScaleHexes,seed ^ 0x6d2b79f5);
            generatedLayer[i] = planetGenerator.NormalizeGeneratedLandElevation(tile.isRiver && tile.originalElevation > 0 ? tile.originalElevation : tile.elevation);
        }


        // A blocked edge raises the upper land, including the crown, not just the lip.
        var beforeCliffs = (float[])centers.Clone();
        for (int i = 0; i < count; ++i)
        {
            if (!TryGetTile(i, out var t) || t.cliffHigherSideMask == 0 || t.isRiver) continue;
            foreach (var n in grid.neighbors[i])
            {
                int d = HexEdgeTraversal.GetDirection(grid.tileCenters[i], grid.tileCenters[n], grid.HorizontalPeriod);
                if (!HexEdgeTraversal.IsHigherSide(t, d) || !TryGetTile(n, out var lower)) continue;
                float bottom = IsStillWater(lower) ? water[n] : centers[n];
                centers[i] = Mathf.Max(centers[i], bottom + profile.cliffMinimumVisualDrop);
            }
        }
        // The open ground behind a cliff line rises with it, so the line edges a plateau instead of a lone rim.
        for (int i = 0; i < count; ++i)
        {
            if (!TryGetTile(i, out var t) || !t.isLand || t.isLake || t.isRiver || t.cliffEdgeMask != 0 ||
                t.elevationTier == ElevationTier.Mountain) continue;
            float lift = 0f;
            foreach (var n in grid.neighbors[i])
                if (TryGetTile(n, out var rim) && rim.cliffHigherSideMask != 0) lift = Mathf.Max(lift, centers[n] - beforeCliffs[n]);
            centers[i] += lift * 0.45f;
        }

        // Interlocking mountain pieces share one base per connected range.
        var visited = new bool[count];
        var component = new List<int>();
        var queue = new Queue<int>();
        for (int i = 0; i < count; i++)
        {
            if (visited[i] || !TryGetTile(i, out var tile) || tile.elevationTier != ElevationTier.Mountain || !tile.isLand) continue;
            visited[i] = true;
            queue.Enqueue(i);
            component.Clear();
            float sum = 0f;
            while (queue.Count > 0)
            {
                int current = queue.Dequeue();
                component.Add(current);
                sum += centers[current] - Mathf.Max(0f, Style.mountainHeightAboveSea - Style.hillHeightAboveSea);
                foreach (int neighbor in grid.neighbors[current])
                    if (neighbor >= 0 && neighbor < count && !visited[neighbor] &&
                        TryGetTile(neighbor, out var adjacent) && adjacent.isLand && adjacent.elevationTier == ElevationTier.Mountain)
                    {
                        visited[neighbor] = true;
                        queue.Enqueue(neighbor);
                    }
            }
            float foundation = sum / component.Count;
            foreach (int member in component) foundations[member] = foundation;
        }
        _geographicalWater = water;
        _geographicalFoundations = foundations;
        _geographicalGenerated = generatedLayer;
        _geographicalContinental = continentalLayer;
        _geographicalRegional = regionalLayer;
        _geographicalLocal = localLayer;
        _geographicalCoastDistance = coast;
        _geographicalRiverDistance = river;
        _geographicalLakeDistance = lake;
        _surfaceAO = new float[count];
        for (int i = 0; i < count; ++i)
        {
            float basin = 0;
            foreach (var n in grid.neighbors[i]) basin += Mathf.Clamp01((centers[n] - centers[i]) * 0.65f);
            _surfaceAO[i] = profile.valleyShade * basin * 0.45f;
        }
        _geographicalCenters = centers;
        _geographicalCorners = new float[count * 6];
        for (int i = 0; i < _geographicalCorners.Length; i++) _geographicalCorners[i] = float.NaN;
        return true;
    }


    private static float DistanceFalloff(int distance, Vector4 falloff)
    {
        switch (distance)
        {
            case 0: return 0f;
            case 1: return Mathf.Clamp01(falloff.x);
            case 2: return Mathf.Clamp01(falloff.y);
            case 3: return Mathf.Clamp01(falloff.z);
            case 4: return Mathf.Clamp01(falloff.w);
            default: return 1f;
        }
    }

    internal float GetModularMountainFoundationY(int tileIndex)
    {
        float sea = planetGenerator != null ? planetGenerator.SeaLevelWorldY : 0f;
        if (UsesGeographicalElevation && EnsureGeographicalElevation() && tileIndex >= 0 && tileIndex < _geographicalFoundations.Length)
            return _geographicalFoundations[tileIndex] + Style.modularMountainFoundationOffset;
        return sea + Style.hillHeightAboveSea + Style.modularMountainFoundationOffset;
    }

    internal Color GetMountainMaterialColor(Biome biome)
    {
        int biomeIndex = (int)biome;
        if (campaignBiomeMountainColors != null &&
            biomeIndex >= 0 && biomeIndex < campaignBiomeMountainColors.Length)
        {
            Vector4 color = campaignBiomeMountainColors[biomeIndex];
            return new Color(color.x, color.y, color.z, color.w);
        }
        return _activeStyle != null
            ? _activeStyle.mountainRockColor.linear
            : new Color(0.56f, 0.53f, 0.48f, 1f);
    }

    private float GetNominalTerrainWorldY(int tileIndex, HexTileData tile)
    {
        float sea = planetGenerator != null ? planetGenerator.SeaLevelWorldY : 0f;
        if (!tile.isLand)
        {
            if (tile.underwaterBiome == Biome.Trench) return sea - trenchDepthBelowSea;
            if (tile.underwaterBiome == Biome.AbyssalPlains) return sea - abyssalDepthBelowSea;
            return sea - oceanFloorDepthBelowSea;
        }

        if (tile.elevationTier == ElevationTier.Mountain)
            return mountainVisualRenderer != null && mountainVisualRenderer.HasPlacement(tileIndex)
                ? GetModularMountainFoundationY(tileIndex)
                : sea + Style.mountainHeightAboveSea;
        if (tile.elevationTier == ElevationTier.Hill) return sea + Style.hillHeightAboveSea;
        return sea + Style.flatHeightAboveSea;
    }

    private void LogTerrainReliefDiagnostics()
    {
        if (planetGenerator == null || planetGenerator.data == null) return;
        var groups = new Dictionary<ElevationTier, List<Vector2>>();
        groups[ElevationTier.Flat] = new List<Vector2>();
        groups[ElevationTier.Hill] = new List<Vector2>();
        groups[ElevationTier.Mountain] = new List<Vector2>();
        foreach (var pair in planetGenerator.data)
        {
            HexTileData tile = pair.Value;
            if (!tile.isLand || !groups.TryGetValue(tile.elevationTier, out var samples)) continue;
            samples.Add(new Vector2(GetRenderedTerrainWorldY(pair.Key), Mathf.Clamp01(tile.visualRelief01)));
        }
        foreach (var pair in groups)
        {
            List<Vector2> values = pair.Value;
            if (values.Count == 0) { Debug.Log($"[TerrainRelief] {pair.Key} count=0"); continue; }
            float minY = float.MaxValue, maxY = float.MinValue, sumY = 0f, sumSq = 0f;
            float minR = 1f, maxR = 0f, sumR = 0f;
            foreach (Vector2 value in values)
            {
                minY = Mathf.Min(minY, value.x); maxY = Mathf.Max(maxY, value.x);
                sumY += value.x; sumSq += value.x * value.x;
                minR = Mathf.Min(minR, value.y); maxR = Mathf.Max(maxR, value.y); sumR += value.y;
            }
            float mean = sumY / values.Count;
            float stdDev = Mathf.Sqrt(Mathf.Max(0f, sumSq / values.Count - mean * mean));
            string heightLabel = pair.Key == ElevationTier.Mountain ? "renderedCenterY" : "renderedY";
            Debug.Log($"[TerrainRelief] {pair.Key} count={values.Count} {heightLabel}={minY:F2}..{maxY:F2} mean={mean:F2} stdDev={stdDev:F2} visualRelief={minR:F2}..{maxR:F2} mean={sumR / values.Count:F2}");
        }
    }

    /// <summary>
    /// 1 near a corner where cliffs come down to the sea. No beach joins land and seabed there, so a river bank must
    /// not lift the land above the height both sides agreed on.
    /// </summary>
    private float CliffFootAtSea(int tileIndex, HexTileData tile, float localX, float localZ)
    {
        if (!UsesGeographicalElevation || _geographicalCoastDistance == null || _geographicalCoastDistance[tileIndex] != 1) return 0f;
        float nearest = float.MaxValue;
        for (int corner = 0; corner < 6; corner++)
        {
            bool sea = TryGetTile(NeighborAtEdge(tileIndex, corner), out var after) && IsStillWater(after) ||
                TryGetTile(NeighborAtEdge(tileIndex, (corner + 5) % 6), out var before) && IsStillWater(before);
            if (!sea || ShoreReachesCorner(tileIndex, tile, corner)) continue;
            float angle = Mathf.Deg2Rad * (corner * 60f - 30f);
            float x = localX - Mathf.Cos(angle) * _hexRadius, z = localZ - Mathf.Sin(angle) * _hexRadius;
            nearest = Mathf.Min(nearest, x * x + z * z);
        }
        return nearest < float.MaxValue ? 1f - SmoothStep(_hexRadius * 0.5f, _hexRadius, Mathf.Sqrt(nearest)) : 0f;
    }

    /// <summary>
    /// Samples one deterministic, wrap-periodic macro offset at the Hill tile center. It is
    /// deliberately tile-stable: top vertices only receive the separate surface undulation.
    /// </summary>
    private float GetHillMacroHeightOffset(int tileIndex)
    {
        return GetHillMacroSignal(tileIndex) * 0.10f;
    }

    /// <summary>Broad regional hill signal in [-1, 1], sampled once at the tile center.</summary>
    private float GetHillMacroSignal(int tileIndex)
    {
        ref readonly TerrainStyleValues s = ref Style;
        if (!enableHillHeightVariation || s.hillHeightVariation <= 0f || grid == null ||
            tileIndex < 0 || tileIndex >= grid.TileCount || mapWidth <= 0.0001f)
            return 0f;

        Vector3 center = grid.tileCenters[tileIndex];
        int planetSeed = planetGenerator != null ? planetGenerator.Seed : 0;
        int seed = unchecked(planetSeed * 486187739 + hillHeightVariationSeed);
        // World-authored wavelengths follow the physical tile scale, so relief stays tile-relative.
        float worldScale = GameManager.MapPhysicalScale;
        float primary = PeriodicRollingNoise(center.x, center.z, s.hillVariationWorldScale * worldScale, seed);
        float secondary = PeriodicRollingNoise(center.x, center.z, s.hillVariationSecondaryScale * worldScale, seed ^ 0x6d2b79f5);
        return (primary + secondary * s.hillVariationSecondaryStrength) /
               (1f + s.hillVariationSecondaryStrength);
    }

    /// <summary>
    /// Samples broad, deterministic and wrap-periodic visual relief for Mountain tiles.
    /// This is rendering-only macro geometry; it never changes simulation elevation or tier.
    /// </summary>
    private float GetMountainMacroHeightOffset(int tileIndex)
    {
        if (!enableMountainHeightVariation || Style.mountainHeightVariation <= 0f || grid == null ||
            tileIndex < 0 || tileIndex >= grid.TileCount || mapWidth <= 0.0001f)
            return 0f;

        Vector3 center = grid.tileCenters[tileIndex];
        int planetSeed = planetGenerator != null ? planetGenerator.Seed : 0;
        int seed = unchecked(planetSeed * 486187739 + mountainHeightVariationSeed);
        float worldScale = GameManager.MapPhysicalScale;
        float primary = PeriodicRollingNoise(center.x, center.z, mountainHeightVariationWorldScale * worldScale, seed);
        float secondary = PeriodicRollingNoise(center.x, center.z, mountainHeightVariationSecondaryScale * worldScale, seed ^ 0x27d4eb2d);
        float signal = (primary + secondary * mountainHeightVariationSecondaryStrength) /
                       (1f + mountainHeightVariationSecondaryStrength);
        return signal * 0.10f;
    }

    /// <summary>
    /// Returns the authoritative rendered surface at an XZ position, including the center
    /// height, shared slopes, river carving and mountain shape.
    /// </summary>
    public float SampleRenderedTerrainSurfaceY(int tileIndex, float worldX, float worldZ)
    {
        if (mountainVisualRenderer != null &&
            mountainVisualRenderer.TrySampleSurfaceY(tileIndex, worldX, worldZ, out float mountainSurfaceY))
            return mountainSurfaceY;

        float baseY = GetRenderedTerrainWorldY(tileIndex);
        if (grid == null || tileIndex < 0 || tileIndex >= grid.TileCount)
            return baseY;
        if (Style.profileActive)
        {
            Vector3 c = grid.tileCenters[tileIndex];
            float dx = WrapLocalX(worldX-c.x), dz = worldZ-c.z;
            float best = 0;
            int side = 0;
            for (int d=0; d<6; ++d)
            {
                float v = dx * EdgeNormalX[d] + dz * EdgeNormalZ[d];
                if (v > best) { best = v; side = d; }
            }
            if (best > _hexRadius * 0.38f)
            {
                float f = 0.5f + 0.8660254f * (-dx * EdgeNormalZ[side] + dz * EdgeNormalX[side]) / best;
                var drift = EdgeDrift(tileIndex,side,f,best/(_hexRadius*0.8660254f));
                worldX -= drift.x;
                worldZ -= drift.z;
            }
            return SampleStyledSurfaceY(tileIndex, worldX, worldZ, baseY);
        }

        float radius = grid.GetLookupData().s * Style.hexTopScale;
        float innerRadius = Mathf.Max(0.0001f, radius - grid.GetLookupData().s * Style.bevelWidth);
        Vector3 center = grid.tileCenters[tileIndex];
        Vector2 local = new Vector2(WrapLocalX(worldX - center.x), worldZ - center.z);
        // Exact regular-hex boundary coordinate: 1 on every side (not just at corners).
        float apothem = innerRadius * 0.8660254f;
        float radial01 = 0f;
        for (int axis = 0; axis < 3; axis++)
        {
            float axisAngle = axis * 60f * Mathf.Deg2Rad;
            radial01 = Mathf.Max(radial01, Mathf.Abs(Vector2.Dot(local, new Vector2(Mathf.Cos(axisAngle), Mathf.Sin(axisAngle)))) / apothem);
        }
        float edgeStart = 1f - Mathf.Clamp01(surfaceEdgeFalloff);
        float edgeMask = 1f - SmoothStep(edgeStart, 1f, radial01);
        // Blend the center toward deterministic shared corner heights. Along an edge both
        // tiles interpolate the same two corners, so same-tier land is watertight and sloped.
        float angle = Mathf.Atan2(local.y, local.x) * Mathf.Rad2Deg + 30f;
        if (angle < 0f) angle += 360f;
        int sector = Mathf.FloorToInt(angle / 60f) % 6;
        float edgeT = (angle - sector * 60f) / 60f;
        float cornerA = GetSharedCornerWorldY(tileIndex, sector);
        float cornerB = GetSharedCornerWorldY(tileIndex, (sector + 1) % 6);
        float stitchedY = Mathf.Lerp(baseY, Mathf.Lerp(cornerA, cornerB, edgeT), Mathf.Clamp01(radial01));
        float micro = enableSurfaceUndulation ? SampleSurfaceUndulation(worldX, worldZ) * edgeMask : 0f;
        float mountainPeak = 0f;
        if (planetGenerator != null && planetGenerator.data != null &&
            planetGenerator.data.TryGetValue(tileIndex, out HexTileData tile))
        {
            if (tile.isLand && tile.elevationTier == ElevationTier.Flat && !tile.isRiver && !tile.isLake)
                micro -= SampleSurfaceUndulation(center.x, center.z) * edgeMask;
            mountainPeak = SampleMountainPeak(tile, tileIndex, local, innerRadius, radial01);
        }
        return stitchedY + micro + mountainPeak - SampleRiverCarve(tileIndex, WrapLocalX(local.x), local.y, stitchedY, out _);
    }

    private float LocalSummitRelief(int tileIndex, HexTileData tile)
    {
        var profile = _activeStyle;
        float prominence = Mathf.Clamp01(tile.mountainRangeId >= 0 ? tile.mountainRangeProfile01 : tile.visualRelief01);
        if (!profile) return Mathf.Lerp(mountainPeakHeightShoulder,mountainPeakHeightSummit,prominence);
        int seed = unchecked(tileIndex*19349663 ^ planetGenerator.seed ^ 869);
        float variation = Mathf.Lerp(HashToUnitFloat(seed),prominence,profile.summitProminenceInfluence);
        float relief = Mathf.Clamp(Mathf.Lerp(profile.summitLow,profile.summitHigh,variation) - profile.foothillHeight,
            profile.summitReliefRange.x,Mathf.Max(profile.summitReliefRange.x,profile.summitReliefRange.y));
        if (IsAlpineSummit(tile,seed)) relief += profile.alpineSummitBonus * prominence;
        // The only place mountain prominence is applied; the footprint grows with the hex radius alone.
        return relief * profile.mountainProminence;
    }

    private static bool IsAlpineSummit(HexTileData tile, int seed) =>
        tile.temperature < 0.3f && HashToUnitFloat(seed ^ 4267) > 0.73f;

    private bool UsesMountainField(int tileIndex, HexTileData tile) =>
        _activeStyle != null && enableMountainShape && tile.elevationTier == ElevationTier.Mountain &&
        (mountainVisualRenderer == null || !mountainVisualRenderer.HasPlacement(tileIndex)) &&
        MountainField != null && MountainField.Contains(tileIndex);

    private float SampleMountainPeak(HexTileData tile, int tileIndex, Vector2 local, float innerRadius, float radial01)
    {
        if (mountainVisualRenderer != null && mountainVisualRenderer.HasPlacement(tileIndex)) return 0f;
        if (!enableMountainShape || tile.IsWaterTile || tile.elevationTier != ElevationTier.Mountain) return 0f;
        // Styled planets sample the shared range design. The dome below only serves planets without a profile.
        if (_activeStyle != null) return UsesMountainField(tileIndex, tile) ? _mountainField.Sample(tileIndex, local.x, local.y) : 0f;
        float prominence = tile.mountainRangeId >= 0 ? Mathf.Clamp01(tile.mountainRangeProfile01) : Mathf.Clamp01(tile.visualRelief01);
        Vector2 ridge = tile.mountainRidgeDirectionXZ.sqrMagnitude > 0.001f ? tile.mountainRidgeDirectionXZ.normalized : Vector2.right;
        Vector2 across = new Vector2(-ridge.y, ridge.x);
        float along = Vector2.Dot(local, ridge) / innerRadius;
        float perpendicular = Vector2.Dot(local, across) / innerRadius;
        int shapeSeed = unchecked(tileIndex * 19349663 ^ (planetGenerator != null ? planetGenerator.seed : 0));
        float phase = HashAngle(shapeSeed);
        float ridgeLength = Mathf.Lerp(mountainRidgeLengthShoulder, mountainRidgeLengthSummit, prominence);
        float ridgeWidth = Mathf.Lerp(mountainRidgeWidthShoulder, mountainRidgeWidthSummit, prominence);
        float xRidge = along / Mathf.Max(0.1f,ridgeLength);
        float zRidge = perpendicular / Mathf.Max(0.1f,ridgeWidth);
        float ridgeCrest = Mathf.Sqrt(Mathf.Max(0f,1f-xRidge*xRidge*0.68f-zRidge*zRidge));
        float shoulder = 1f-SmoothStep(0.08f,1f,radial01);
        float crest = 0.51f*shoulder+0.49f*ridgeCrest;
        float asymmetry = 1f+mountainShapeAsymmetry*0.45f*Mathf.Sin(along*2f+perpendicular*3.5f+phase);
        float boundaryFalloff = 1f-SmoothStep(Mathf.Max(0.48f,mountainBoundaryFalloffStart),1f,radial01);
        float peak = Mathf.Clamp01(crest*asymmetry) * boundaryFalloff * LocalSummitRelief(tileIndex,tile);
        if (radial01 <= 0.15f) return peak;

        int edge = 0;
        float edgeDistance = float.MinValue;
        for (int i = 0; i < 6; i++)
        {
            float distance = local.x * EdgeNormalX[i] + local.y * EdgeNormalZ[i];
            if (distance > edgeDistance) { edgeDistance = distance; edge = i; }
        }
        if (edgeDistance <= 0.0001f) return peak;

        Vector3 outward = new Vector3(EdgeNormalX[edge], 0f, EdgeNormalZ[edge]);
        int neighbor = grid.GetTileAtPosition(grid.tileCenters[tileIndex] + outward * (grid.GetLookupData().s * 1.05f));
        float connection = MountainCornerConnection(tileIndex, neighbor);
        if (connection <= 0f) return peak;
        float tangent = -local.x * EdgeNormalZ[edge] + local.y * EdgeNormalX[edge];
        float edgeT = Mathf.Clamp01(0.5f + 0.5f * tangent / (edgeDistance * 0.5773503f));
        float saddle = Mathf.Sin(Mathf.PI * edgeT);
        const float continuity = 0.4f;
        float arm = Mathf.Lerp(Mathf.Abs(Vector2.Dot(ridge, new Vector2(outward.x, outward.z))), 1f, radial01);
        return peak + connection * continuity * arm * saddle * Mathf.Lerp(0.35f, 1f, saddle) * SmoothStep(0.15f, 0.85f, radial01);
    }

    internal bool IsSameTerrainTier(int a, int b)
    {
        return planetGenerator != null && planetGenerator.data != null &&
               planetGenerator.data.TryGetValue(a, out HexTileData ta) &&
               planetGenerator.data.TryGetValue(b, out HexTileData tb) && ta.isLand && tb.isLand &&
               ta.elevationTier == tb.elevationTier;
    }

    internal float GetSharedCornerWorldY(int tileIndex, int corner)
    {
        int cacheIndex = tileIndex * 6 + corner;
        if (UsesGeographicalElevation && EnsureGeographicalElevation() &&
            cacheIndex >= 0 && cacheIndex < _geographicalCorners.Length &&
            !float.IsNaN(_geographicalCorners[cacheIndex]))
            return _geographicalCorners[cacheIndex];
        float sum = GetRenderedTerrainWorldY(tileIndex);
        int count = 1;
        int firstNeighbor = -1;
        int secondNeighbor = -1;
        Vector3 center = grid.tileCenters[tileIndex];
        float radius = grid.GetLookupData().s;
        for (int side = 0; side < 2; side++)
        {
            int edge = (corner - 1 + side + 6) % 6;
            float angle = Mathf.Deg2Rad * (edge * 60f);
            int neighbor = grid.GetTileAtPosition(center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius * 1.05f);
            if (neighbor >= 0 && neighbor != tileIndex)
            {
                if (firstNeighbor < 0) firstNeighbor = neighbor;
                else if (neighbor != firstNeighbor) secondNeighbor = neighbor;
            }
        }

        if (_activeStyle != null && TryFormationCorner(tileIndex, firstNeighbor, secondNeighbor, out float ledge))
        {
            if (_geographicalCorners != null) _geographicalCorners[cacheIndex] = ledge;
            return ledge;
        }
        float firstY = firstNeighbor >= 0 ? GetRenderedTerrainWorldY(firstNeighbor) : sum;
        float secondY = secondNeighbor >= 0 ? GetRenderedTerrainWorldY(secondNeighbor) : sum;
        bool mountainBoundary = TryGetMountainBoundaryHeight(tileIndex, firstNeighbor, secondNeighbor,
            sum, firstY, secondY, out float mountainBoundaryY);
        bool smoothLand = !mountainBoundary && CanSmoothLandCorner(tileIndex, firstNeighbor, secondNeighbor, sum, firstY, secondY);
        if (mountainBoundary)
        {
            sum = mountainBoundaryY;
            firstNeighbor = secondNeighbor = -1;
        }
        else if (firstNeighbor >= 0 && (smoothLand || IsSameTerrainTier(tileIndex, firstNeighbor)))
        {
            sum += firstY;
            count++;
        }
        else firstNeighbor = -1;
        if (!mountainBoundary && secondNeighbor >= 0 && (smoothLand || IsSameTerrainTier(tileIndex, secondNeighbor)))
        {
            sum += secondY;
            count++;
        }
        else secondNeighbor = -1;

        float connection = 0f;
        if (count > 1 && TryGetTile(tileIndex, out HexTileData cornerTile) &&
            cornerTile.elevationTier == ElevationTier.Mountain)
        {
            // Every tile touching a corner considers the same pairs, keeping ridges watertight.
            connection = Mathf.Max(MountainCornerConnection(tileIndex, firstNeighbor),
                Mathf.Max(MountainCornerConnection(tileIndex, secondNeighbor),
                    MountainCornerConnection(firstNeighbor, secondNeighbor)));
        }
        float result = sum / count + connection;
        if (UsesGeographicalElevation && TryGetTile(tileIndex, out var currentTile) && currentTile.isLand &&
            (mountainVisualRenderer == null || !mountainVisualRenderer.HasPlacement(tileIndex)))
        {
            float shore = float.PositiveInfinity;
            for (int side = 0; side < 2; side++)
            {
                int edge = (corner - 1 + side + 6) % 6;
                float angle = Mathf.Deg2Rad * edge * 60f;
                int neighbor = grid.GetTileAtPosition(center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius * 1.05f);
                if (TryGetTile(neighbor, out var other) && !other.isLand &&
                    (other.waterType == TileWaterType.Ocean || other.isLake))
                    shore = Mathf.Min(shore, GetTileWaterSurfaceY(neighbor, other) + 0.1f);
            }
            if (!float.IsInfinity(shore)) result = shore;
        }
        if (UsesGeographicalElevation && _geographicalCorners != null && cacheIndex >= 0 && cacheIndex < _geographicalCorners.Length)
            _geographicalCorners[cacheIndex] = result;
        return result;
    }

    private bool TryGetMountainBoundaryHeight(int tileIndex, int firstNeighbor, int secondNeighbor,
        float ownY, float firstY, float secondY, out float height)
    {
        height = 0f;
        // One missing tile is the top or bottom of the map; the two remaining tiles still share the corner.
        if (!UsesGeographicalElevation || firstNeighbor < 0 && secondNeighbor < 0)
            return false;

        int mountainCount = 0, lowlandCount = 0;
        float lowlandSum = 0f;
        for (int i = 0; i < 3; i++)
        {
            int index = i == 0 ? tileIndex : i == 1 ? firstNeighbor : secondNeighbor;
            if (index < 0) continue;
            // Rivers run along the foot of a range like any other low ground.
            if (!TryGetTile(index, out var tile) || !tile.isLand || tile.IsWaterTile && !tile.isRiver ||
                (mountainVisualRenderer != null && mountainVisualRenderer.HasPlacement(index)))
                return false;
            if (tile.elevationTier == ElevationTier.Mountain)
                mountainCount++;
            else
            {
                lowlandSum += i == 0 ? ownY : i == 1 ? firstY : secondY;
                lowlandCount++;
            }
        }
        if (mountainCount == 0 || lowlandCount == 0) return false;
        height = lowlandSum / lowlandCount;
        return true;
    }

    private bool CanSmoothLandCorner(int tileIndex, int firstNeighbor, int secondNeighbor,
        float ownY, float firstY, float secondY)
    {
        ref readonly TerrainStyleValues s = ref Style;
        if (s.regionalLandRelief <= 0f || s.smoothLandTransitionLimit <= 0f ||
            !TryGetTile(tileIndex, out HexTileData tile) || !tile.isLand || (!UsesGeographicalElevation && tile.IsWaterTile) ||
            (mountainVisualRenderer != null && mountainVisualRenderer.HasPlacement(tileIndex)))
            return false;

        float minimum = ownY;
        float maximum = minimum;
        for (int i = 0; i < 2; i++)
        {
            int neighbor = i == 0 ? firstNeighbor : secondNeighbor;
            if (neighbor < 0) continue;
            if (!TryGetTile(neighbor, out HexTileData other) || !other.isLand || (!UsesGeographicalElevation && other.IsWaterTile) ||
                (mountainVisualRenderer != null && mountainVisualRenderer.HasPlacement(neighbor)))
                return false;
            if ((tile.elevationTier == ElevationTier.Mountain) != (other.elevationTier == ElevationTier.Mountain))
                return false;
            float height = i == 0 ? firstY : secondY;
            minimum = Mathf.Min(minimum, height);
            maximum = Mathf.Max(maximum, height);
        }
        return UsesGeographicalElevation || maximum - minimum <= s.smoothLandTransitionLimit;
    }

    private float MountainCornerConnection(int first, int second)
    {
        // Styled ranges carry their own ridgelines, so their corners stay at the average ground height.
        if (_activeStyle != null || !enableMountainShape || first < 0 || second < 0 || first == second ||
            !TryGetTile(first, out HexTileData a) || !TryGetTile(second, out HexTileData b) ||
            a.IsWaterTile || b.IsWaterTile ||
            a.elevationTier != ElevationTier.Mountain || b.elevationTier != ElevationTier.Mountain ||
            (mountainVisualRenderer != null &&
                (mountainVisualRenderer.HasPlacement(first) || mountainVisualRenderer.HasPlacement(second))))
            return 0f;
        float aRelief = LocalSummitRelief(first,a);
        float bRelief = LocalSummitRelief(second,b);
        float saddle = Mathf.Lerp(0.33f,0.61f,HashToUnitFloat(unchecked(Mathf.Min(first,second)*397 ^ Mathf.Max(first,second))));
        return Mathf.Min(aRelief,bRelief) * saddle;
    }

    internal float GetRenderedCornerSurfaceY(int tileIndex, int corner)
    {
        float shared = GetSharedCornerWorldY(tileIndex, corner);
        Vector3 center = grid.tileCenters[tileIndex];
        float radius = grid.GetLookupData().s;
        float angle = Mathf.Deg2Rad * (corner * 60f - 30f);
        Vector3 p = center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * (radius * Style.hexTopScale);
        return shared - SampleRiverCarve(tileIndex, p.x - center.x, p.z - center.z, shared, out _);
    }

    public Vector3 GetRenderedSurfacePosition(int tileIndex, Vector3 worldPosition, float verticalOffset = 0f)
    {
        worldPosition.y = SampleRenderedTerrainSurfaceY(tileIndex, worldPosition.x, worldPosition.z) + verticalOffset;
        return worldPosition;
    }

    /// <summary>Height of the ground below any point of the map, in any of its wrapped copies.</summary>
    internal bool TryGetGround(Vector3 world, out float height)
    {
        height = 0f;
        if (grid == null || !grid.IsBuilt) return false;
        Vector3 local = transform.InverseTransformPoint(world);
        local.x -= Mathf.Round(local.x / grid.HorizontalPeriod) * grid.HorizontalPeriod;
        int tile = grid.GetTileAtPosition(local);
        if (tile < 0) return false;
        local.y = SampleRenderedTerrainSurfaceY(tile, local.x, local.z);
        height = transform.TransformPoint(local).y;
        return true;
    }

    // Periodic in map X by construction: only integer harmonics of the wrapped angle are used.
    // Z is deliberately not wrapped. This avoids global Random state and is stable per planet.
    private float SampleSurfaceUndulation(float worldX, float worldZ)
    {
        if (!enableSurfaceUndulation || mapWidth <= 0.0001f)
            return 0f;

        int planetSeed = planetGenerator != null ? planetGenerator.Seed : 0;
        int seed = unchecked(planetSeed * 486187739 + surfaceUndulationSeed);
        if (UsesGeographicalElevation)
            return PeriodicRollingNoise(worldX, worldZ, _hexRadius * 1.7320508f * _activeStyle.surfaceScaleHexes / (2f * Mathf.PI), seed)
                * _activeStyle.surfaceElevationStrength;
        float worldScale = GameManager.MapPhysicalScale;
        return PeriodicRollingNoise(worldX, worldZ, surfaceUndulationWorldScale * worldScale, seed) * Style.surfaceUndulationStrength
             + PeriodicRollingNoise(worldX, worldZ, surfaceUndulationSecondaryWorldScale * worldScale, seed ^ 0x5bd1e995) * Style.surfaceUndulationSecondaryStrength;
    }

    private float PeriodicRollingNoise(float x, float z, float scale, int seed) =>
        PeriodicRollingNoise(x,z,scale,seed,mapWidth);

    /// <summary>Slow variation from -1 to 1 that lets grass grow in visible patches. Repeats with the map.</summary>
    internal float MeadowNoise(float x, float z) => PeriodicRollingNoise(x, z, _hexRadius * 0.42f, surfaceUndulationSeed ^ 0x3a71);

    private static float PeriodicRollingNoise(float x, float z, float scale, int seed, float mapWidth)
    {
        scale = Mathf.Max(0.1f, scale);
        float angle = (x / mapWidth) * Mathf.PI * 2f;
        int baseHarmonic = Mathf.Max(1, Mathf.RoundToInt(mapWidth / (Mathf.PI * 2f * scale)));
        float sum = 0f;
        float weight = 0f;
        for (int octave = 0; octave < 3; octave++)
        {
            int h = baseHarmonic * (1 << octave);
            float amplitude = 1f / (1 << octave);
            float phaseX = HashAngle(seed + octave * 1013);
            float phaseZ = HashAngle(seed + octave * 1619);
            float zFrequency = (1 << octave) / scale;
            sum += Mathf.Sin(angle * h + phaseX + Mathf.Sin(z * zFrequency + phaseZ) * 0.65f)
                 * Mathf.Cos(z * zFrequency * 0.73f + phaseZ) * amplitude;
            weight += amplitude;
        }
        return weight > 0f ? sum / weight : 0f;
    }

    private static float HashAngle(int value)
    {
        unchecked
        {
            uint h = (uint)value;
            h ^= h >> 16; h *= 0x7feb352d; h ^= h >> 15; h *= 0x846ca68b; h ^= h >> 16;
            return (h / (float)uint.MaxValue) * Mathf.PI * 2f;
        }
    }

    private static float SmoothStep(float from, float to, float value)
    {
        float t = Mathf.Clamp01((value - from) / Mathf.Max(0.0001f, to - from));
        return t * t * (3f - 2f * t);
    }

    private static float GetMountainProminence(HexTileData tile)
    {
        if (tile == null || !tile.isMountain) return 0f;
        return tile.mountainRangeId >= 0
            ? Mathf.Clamp01(tile.mountainRangeProfile01)
            : Mathf.Clamp01(tile.visualRelief01);
    }

    private int ResolveSurfaceSliceIndex(HexTileData tile, int stableSeed, int biomeIndex)
    {
        int arrayDepth = biomeAlbedoArray != null ? biomeAlbedoArray.depth : 0;
        int sliceIndex = 0;

        Vector4[] sourceMapArray = biomeSurfaceMapArray;
        if (tile.isMountain && biomeMountainSurfaceMapArray != null && biomeIndex >= 0 && biomeIndex < biomeMountainSurfaceMapArray.Length)
        {
            var mountainMap = biomeMountainSurfaceMapArray[biomeIndex];
            if (Mathf.RoundToInt(mountainMap.y) > 0)
                sourceMapArray = biomeMountainSurfaceMapArray;
        }

        if (sourceMapArray != null && biomeIndex >= 0 && biomeIndex < sourceMapArray.Length)
        {
            var map = sourceMapArray[biomeIndex];
            int startSlice = Mathf.Max(0, Mathf.RoundToInt(map.x));
            int variantCount = Mathf.Max(1, Mathf.RoundToInt(map.y));
            int forcedVariant = Mathf.RoundToInt(map.w);
            int chosenVariant = ChooseSurfaceVariant(stableSeed, variantCount, forcedVariant);
            // Authored forced variants always win; the profile only replaces automatic selection.
            bool forced = forcedVariant >= 0 && forcedVariant < variantCount;
            if (Style.profileActive && !forced && variantCount > 1)
                chosenVariant = ChooseStyledSurfaceVariant(tile, stableSeed, variantCount, Mathf.RoundToInt(map.z),
                    sourceMapArray == biomeMountainSurfaceMapArray);
            sliceIndex = startSlice + chosenVariant;
        }

        if (sliceIndex < 0 || sliceIndex >= arrayDepth)
        {
            BiomeVisualData visual = ResolveRenderedVisual(tile);
            SurfaceFamilyData family = visual != null ? visual.surfaceFamily : null;
            Debug.LogError(
                $"[TerrainSurfaceError] planet={(planetGenerator != null ? planetGenerator.planetIndex : -1)} " +
                $"tile={stableSeed} biome={(tile != null ? tile.biome.ToString() : "NULL")} " +
                $"visual={(visual != null ? visual.name : "NULL")} " +
                $"surfaceFamily={(family != null ? family.name : "NULL")} " +
                $"requestedSlice={sliceIndex} arrayDepth={arrayDepth}");
            // Preserve the invalid value. The shader rejects it with diagnostic magenta;
            // silently clamping it would disguise a broken authored mapping as another surface.
        }
        return sliceIndex;
    }

    private float GetSolidIceThreshold()
    {
        return iceSurfaceDatabase != null
            ? Mathf.Clamp01(iceSurfaceDatabase.freezeOpaqueThreshold)
            : HexTileData.FreezeSolidThreshold;
    }

    private bool IsFreezableWater(HexTileData tile)
    {
        return tile != null
               && tile.waterType != TileWaterType.None
               && tile.waterType != TileWaterType.Ocean
               && tile.biome != Biome.Lava;
    }

    private bool IsSolidFrozenWater(HexTileData tile)
    {
        return IsFreezableWater(tile) && tile.freezeAmount >= GetSolidIceThreshold();
    }

    private bool HasWaterFreezeVisuals(HexTileData tile)
    {
        if (!IsFreezableWater(tile) || iceSurfaceDatabase == null)
            return false;

        return iceSurfaceDatabase.iceAlbedoArray != null;
    }

    private static float HashToUnitFloat(int value)
    {
        unchecked
        {
            uint hash = (uint)value;
            hash ^= hash >> 16;
            hash *= 0x7feb352dU;
            hash ^= hash >> 15;
            hash *= 0x846ca68bU;
            hash ^= hash >> 16;
            return (hash & 0x00FFFFFFu) / 16777215f;
        }
    }

    private Vector4 GetWaterFreezeVertexData(HexTileData tile, int tileIndex)
    {
        if (!IsFreezableWater(tile))
            return Vector4.zero;

        float freezeTarget = Mathf.Clamp01(Mathf.Max(tile.freezeTarget, tile.freezeAmount));
        float freezeAmount = Mathf.Clamp01(tile.freezeAmount);
        float variantSeed = HashToUnitFloat(tileIndex + 1);
        return new Vector4(freezeTarget, freezeAmount, variantSeed, 0f);
    }

    private Biome ResolveFrozenWaterSurfaceBiome()
    {
        if (planetGenerator == null)
            return Biome.Glacier;

        Biome preferred = planetGenerator.planetType switch
        {
            PlanetType.Mars => Biome.MartianPolarIce,
            PlanetType.Mercury => Biome.MercurianIce,
            PlanetType.Titan => Biome.TitanIce,
            PlanetType.Europa => Biome.EuropaIce,
            PlanetType.Pluto => Biome.PlutoCryo,
            _ => planetGenerator.mapType == MapType.IceWorld ? Biome.IcicleField : Biome.Glacier,
        };

        return biomeVisualDatabase != null && biomeVisualDatabase.Get(preferred) != null
            ? preferred
            : Biome.Glacier;
    }

    private BiomeVisualData ResolveRenderedVisual(HexTileData tile)
    {
        if (tile == null || biomeVisualDatabase == null)
            return null;

        if (IsSolidFrozenWater(tile))
        {
            var frozenVisual = biomeVisualDatabase.Get(ResolveFrozenWaterSurfaceBiome());
            if (frozenVisual != null && frozenVisual.surfaceFamily != null)
                return frozenVisual;
        }

        var visual = biomeVisualDatabase.Get(tile.isRiver ? tile.riverBankBiome : tile.biome);

        if (tile.underwaterBiome != Biome.Ocean && tile.underwaterBiome != tile.biome)
        {
            var underwaterVisual = biomeVisualDatabase.Get(tile.underwaterBiome);
            if (underwaterVisual != null && underwaterVisual.surfaceFamily != null)
                visual = underwaterVisual;
        }

        return visual;
    }

    private int ResolveRenderedBiomeIndex(HexTileData tile)
    {
        var visual = ResolveRenderedVisual(tile);
        return visual != null && biomeIndexLookup.TryGetValue(visual.biome, out var idx) ? idx : 0;
    }

    private static bool IsHillRockEligible(HexTileData tile)
    {
        return tile != null && tile.isLand && !tile.isRiver && !tile.isLake &&
               tile.elevationTier == ElevationTier.Hill;
    }

    private void EnsureHillMaskMap(int width, int height)
    {
        if (hillMaskMap != null && hillMaskMap.width == width && hillMaskMap.height == height &&
            hillMaskMap.format == TextureFormat.RFloat)
            return;

        if (hillMaskMap != null) DestroyImmediate(hillMaskMap);
        hillMaskMap = new Texture2D(width, height, TextureFormat.RFloat, false, true)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Repeat,
            name = "HillMask"
        };
    }

    private void BuildBiomeIndexMap(int width, int height)
    {
        if (bakeResult.lut == null || bakeResult.lut.Length == 0) return;

        if (biomeIndexMap == null || biomeIndexMap.width != width || biomeIndexMap.height != height || biomeIndexMap.format != TextureFormat.RGBAFloat)
        {
            // RGBAFloat: R = surface slice, G = biome, B = Mountain mask, A = prominence.
            // Storing biome index directly avoids the lossy SliceToBiomeMap reverse lookup
            // which fails when multiple biomes share the same surface family/slice.
            biomeIndexMap = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
                name = "BiomeIndexMap"
            };
        }
        EnsureHillMaskMap(width, height);

        int minVal = int.MaxValue;
        int maxVal = 0;

        int rowsPerStrip = 64;
        var stripPixels = new Color[width * rowsPerStrip];
        var hillPixels = new float[width * height];

        for (int startRow = 0; startRow < height; startRow += rowsPerStrip)
        {
            int rowsThisStrip = Mathf.Min(rowsPerStrip, height - startRow);
            int stripLen = width * rowsThisStrip;

            for (int localIdx = 0; localIdx < stripLen; localIdx++)
            {
                int globalIdx = startRow * width + localIdx;
                int tileIndex = bakeResult.lut[globalIdx];
                if (tileIndex < 0)
                {
                    stripPixels[localIdx] = new Color(0f, 0f, 0f, 1f);
                    hillPixels[globalIdx] = 0f;
                    continue;
                }

                if (!planetGenerator.data.TryGetValue(tileIndex, out var tile))
                {
                    stripPixels[localIdx] = new Color(0f, 0f, 0f, 1f);
                    hillPixels[globalIdx] = 0f;
                    continue;
                }

                int biomeIndex = ResolveRenderedBiomeIndex(tile);
                int sliceIndex = ResolveSurfaceSliceIndex(tile, tileIndex, biomeIndex);

                if (sliceIndex < minVal) minVal = sliceIndex;
                if (sliceIndex > maxVal) maxVal = sliceIndex;

                stripPixels[localIdx] = new Color(sliceIndex, biomeIndex, tile.isMountain ? 1f : 0f, GetMountainProminence(tile));
                hillPixels[globalIdx] = IsHillRockEligible(tile) ? 1f : 0f;
            }

            biomeIndexMap.SetPixels(0, startRow, width, rowsThisStrip, stripPixels);
        }

        biomeIndexMap.Apply(false, false);
        hillMaskMap.SetPixelData(hillPixels, 0);
        hillMaskMap.Apply(false, false);

        if (ShouldRunDiagnostics())
        {
            if (minVal == int.MaxValue) minVal = 0;
            Debug.Log($"[HexMapChunkManager][Diag] BiomeIndexMap(slice) range: {minVal}..{maxVal} (RGBAFloat).");
        }
    }

    /// <summary>
    /// Coroutine version of BuildBiomeIndexMap that yields between row strips to avoid blocking.
    /// Each strip processes 64 rows then yields a frame, spreading ~4M pixel iterations across ~32 frames.
    /// The synchronous BuildBiomeIndexMap() is kept for RebakeTexture() and other immediate-use paths.
    /// </summary>
    private System.Collections.IEnumerator BuildBiomeIndexMapCoroutine(int width, int height)
    {
        if (bakeResult.lut == null || bakeResult.lut.Length == 0) yield break;

        if (biomeIndexMap == null || biomeIndexMap.width != width || biomeIndexMap.height != height || biomeIndexMap.format != TextureFormat.RGBAFloat)
        {
            biomeIndexMap = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
                name = "BiomeIndexMap"
            };
        }
        EnsureHillMaskMap(width, height);

        int minVal = int.MaxValue;
        int maxVal = 0;

        int rowsPerStrip = 64;
        var stripPixels = new Color[width * rowsPerStrip];
        var hillPixels = new float[width * height];

        for (int startRow = 0; startRow < height; startRow += rowsPerStrip)
        {
            int rowsThisStrip = Mathf.Min(rowsPerStrip, height - startRow);
            int stripLen = width * rowsThisStrip;

            for (int localIdx = 0; localIdx < stripLen; localIdx++)
            {
                int globalIdx = startRow * width + localIdx;
                int tileIndex = bakeResult.lut[globalIdx];
                if (tileIndex < 0)
                {
                    stripPixels[localIdx] = new Color(0f, 0f, 0f, 1f);
                    hillPixels[globalIdx] = 0f;
                    continue;
                }

                if (!planetGenerator.data.TryGetValue(tileIndex, out var tile))
                {
                    stripPixels[localIdx] = new Color(0f, 0f, 0f, 1f);
                    hillPixels[globalIdx] = 0f;
                    continue;
                }

                int biomeIndex = ResolveRenderedBiomeIndex(tile);
                int sliceIndex = ResolveSurfaceSliceIndex(tile, tileIndex, biomeIndex);

                if (sliceIndex < minVal) minVal = sliceIndex;
                if (sliceIndex > maxVal) maxVal = sliceIndex;

                stripPixels[localIdx] = new Color(sliceIndex, biomeIndex, tile.isMountain ? 1f : 0f, GetMountainProminence(tile));
                hillPixels[globalIdx] = IsHillRockEligible(tile) ? 1f : 0f;
            }

            biomeIndexMap.SetPixels(0, startRow, width, rowsThisStrip, stripPixels);

            yield return null;
        }

        biomeIndexMap.Apply(false, false);
        hillMaskMap.SetPixelData(hillPixels, 0);
        hillMaskMap.Apply(false, false);

        if (ShouldRunDiagnostics())
        {
            if (minVal == int.MaxValue) minVal = 0;
            Debug.Log($"[HexMapChunkManager][Diag] BiomeIndexMap(slice) range: {minVal}..{maxVal} (RGBAFloat) [batched].");
        }
    }

    /// <summary>
    /// Pre-compute a flat array mapping tileIndex -> surface slice index.
    /// Doing this once over ~tens of thousands of tiles eliminates millions of
    /// Dictionary.TryGetValue + biome resolution calls in the per-pixel loop.
    /// </summary>
    private void PrecomputeTileSliceAndBiomeIndices(out int[] sliceIndices, out int[] biomeIndices,
        out float2[] mountainData, out float[] hillMaskData)
    {
        int tileCount = grid.TileCount;
        sliceIndices = ArrayPoolUtils.RentInt(tileCount);
        biomeIndices = ArrayPoolUtils.RentInt(tileCount);
        mountainData = new float2[tileCount];
        hillMaskData = new float[tileCount];

        for (int ti = 0; ti < tileCount; ti++)
        {
            if (!planetGenerator.data.TryGetValue(ti, out var tile))
            {
                sliceIndices[ti] = 0;
                biomeIndices[ti] = 0;
                mountainData[ti] = float2.zero;
                hillMaskData[ti] = 0f;
                continue;
            }

            int biomeIndex = ResolveRenderedBiomeIndex(tile);
            biomeIndices[ti] = biomeIndex;
            sliceIndices[ti] = ResolveSurfaceSliceIndex(tile, ti, biomeIndex);
            mountainData[ti] = new float2(tile.isMountain ? 1f : 0f, GetMountainProminence(tile));
            hillMaskData[ti] = IsHillRockEligible(tile) ? 1f : 0f;
        }
    }

    /// <summary>Updates current biome and surface-slice pixels touched by the supplied tiles.</summary>
    public void UpdateTerrainDataTexturesForTiles(IEnumerable<int> tileIndices)
    {
        if (planetGenerator == null || grid == null || biomeIndexMap == null ||
            bakeResult.lut == null || bakeResult.lut.Length == 0)
            return;

        var biomeTiles = new HashSet<int>();
        foreach (int tileIndex in tileIndices)
            if (tileIndex >= 0 && tileIndex < grid.TileCount)
                biomeTiles.Add(tileIndex);

        if (biomeTiles.Count == 0) return;

        int width = bakeResult.width > 0 ? bakeResult.width : textureWidth;
        bool updated = false;
        for (int pixelIndex = 0; pixelIndex < bakeResult.lut.Length; pixelIndex++)
        {
            int tileIndex = bakeResult.lut[pixelIndex];
            if (!biomeTiles.Contains(tileIndex) ||
                !planetGenerator.data.TryGetValue(tileIndex, out var tile))
                continue;

            int biomeIndex = ResolveRenderedBiomeIndex(tile);
            int sliceIndex = ResolveSurfaceSliceIndex(tile, tileIndex, biomeIndex);
            biomeIndexMap.SetPixel(pixelIndex % width, pixelIndex / width,
                new Color(sliceIndex, biomeIndex, tile.isMountain ? 1f : 0f, GetMountainProminence(tile)));
            if (hillMaskMap != null)
                hillMaskMap.SetPixel(pixelIndex % width, pixelIndex / width,
                    new Color(IsHillRockEligible(tile) ? 1f : 0f, 0f, 0f, 1f));
            updated = true;
        }

        if (updated)
        {
            biomeIndexMap.Apply(false, false);
            if (hillMaskMap != null) hillMaskMap.Apply(false, false);
        }
    }

    public void UpdateTerrainDataTexturesForTile(int tileIndex)
    {
        UpdateTerrainDataTexturesForTiles(new[] { tileIndex });
    }

    /// <summary>
    /// Build the BiomeIndexMap texture using a Burst-compiled parallel job.
    /// Replaces the strip-based coroutine with a single parallel pass over all pixels.
    /// </summary>
    private void BuildBiomeIndexMapBurst(int width, int height)
    {
        if (bakeResult.lut == null || bakeResult.lut.Length == 0) return;

        if (biomeIndexMap == null || biomeIndexMap.width != width || biomeIndexMap.height != height || biomeIndexMap.format != TextureFormat.RGBAFloat)
        {
            biomeIndexMap = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
                name = "BiomeIndexMap"
            };
        }

        int pixelCount = width * height;
        EnsureHillMaskMap(width, height);
        PrecomputeTileSliceAndBiomeIndices(out var tileSlice, out var tileBiome,
            out var tileMountain, out var tileHillMask);

        var lutNative = new NativeArray<int>(bakeResult.lut, Allocator.TempJob);
        var sliceNative = new NativeArray<int>(tileSlice, Allocator.TempJob);
        var biomeNative = new NativeArray<int>(tileBiome, Allocator.TempJob);
        var mountainNative = new NativeArray<float2>(tileMountain, Allocator.TempJob);
        var hillNative = new NativeArray<float>(tileHillMask, Allocator.TempJob);
        ArrayPoolUtils.ReturnInt(tileSlice);
        ArrayPoolUtils.ReturnInt(tileBiome);
        var pixelsNative = new NativeArray<float4>(pixelCount, Allocator.TempJob);
        var hillPixelsNative = new NativeArray<float>(pixelCount, Allocator.TempJob);

        new FillBiomeIndexMapJob
        {
            lut = lutNative,
            tileSliceIndex = sliceNative,
            tileBiomeIndex = biomeNative,
            tileMountainData = mountainNative,
            pixels = pixelsNative,
            tileHillMask = hillNative,
            hillMaskPixels = hillPixelsNative,
        }.Schedule(pixelCount, 4096).Complete();

        biomeIndexMap.SetPixelData(pixelsNative, 0);
        biomeIndexMap.Apply(false, false);
        hillMaskMap.SetPixelData(hillPixelsNative, 0);
        hillMaskMap.Apply(false, false);

        hillPixelsNative.Dispose();
        pixelsNative.Dispose();
        hillNative.Dispose();
        mountainNative.Dispose();
        biomeNative.Dispose();
        sliceNative.Dispose();
        lutNative.Dispose();
    }

    private static Texture2D CreateFlatNormal()
    {
        var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false, true);
        tex.SetPixel(0, 0, new Color(0.5f, 0.5f, 1f, 1f));
        tex.Apply();
        return tex;
    }

    private static Texture2D CreateDefaultMask()
    {
        var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false, true);
        tex.SetPixel(0, 0, new Color(0f, 1f, 0f, 0.5f));
        tex.Apply();
        return tex;
    }

    private void ApplyActiveBiomeTerrainMaterialSettings()
    {
        ApplyBiomeMaterialSettings();
    }

    public void ApplyBiomeMaterialSettings()
    {
        if (sharedMaterial == null) return;

        if (biomeIndexMap != null)
        {
            sharedMaterial.SetTexture("_BiomeIndexMap", biomeIndexMap);
        }
        if (hillMaskMap != null)
        {
            sharedMaterial.SetTexture("_HillMaskTex", hillMaskMap);
        }

        if (biomeAlbedoArray != null)
        {
            sharedMaterial.SetTexture("_BiomeAlbedoArray", biomeAlbedoArray);
        }
        if (biomeNormalArray != null)
        {
            sharedMaterial.SetTexture("_BiomeNormalArray", biomeNormalArray);
        }
        if (biomeMaskArray != null)
        {
            sharedMaterial.SetTexture("_BiomeMaskArray", biomeMaskArray);
        }
        bool hasValidCliffArrays = cliffAlbedoArray != null && cliffNormalArray != null;

        if (hasValidCliffArrays)
        {
            sharedMaterial.SetTexture("_CliffAlbedoArray", cliffAlbedoArray);
            sharedMaterial.SetTexture("_CliffNormalArray", cliffNormalArray);
        }
        else
        {
            sharedMaterial.SetFloat("_CliffSliceCount", 0f);
        }

        if (biomeParamsArray != null)
        {
            sharedMaterial.SetVectorArray("_BiomeParams", biomeParamsArray);
            if (debugTransformChanges)
            {
                try { Debug.Log($"[HexMapChunkManager] Pushed _BiomeParams count={biomeParamsArray.Length} first={biomeParamsArray[0]}"); } catch { }
            }
        }

        if (biomeRoughnessOffsetsArray != null)
        {
            sharedMaterial.SetVectorArray("_BiomeRoughnessOffsets", biomeRoughnessOffsetsArray);
        }

        if (biomeSurfaceMapArray != null)
        {
            sharedMaterial.SetVectorArray("_BiomeSurfaceMap", biomeSurfaceMapArray);
        }

        if (biomeSurfaceMapTexture != null)
        {
            sharedMaterial.SetTexture("_BiomeSurfaceMapTex", biomeSurfaceMapTexture);
        }

        if (biomeEmissiveArray != null)
        {
            sharedMaterial.SetTexture("_SurfaceEmissiveArray", biomeEmissiveArray);
        }

        if (biomeHeightArray != null)
        {
            sharedMaterial.SetTexture("_BiomeHeightArray", biomeHeightArray);
        }

        if (biomeEmissiveMapTexture != null)
        {
            sharedMaterial.SetTexture("_BiomeEmissiveMapTex", biomeEmissiveMapTexture);
        }

        sharedMaterial.SetFloat("_GlobalSnowAmount", globalSnowAmount);
        sharedMaterial.SetFloat("_EnableSeasonalSnow", enableSeasonalSnow ? 1f : 0f);
        sharedMaterial.SetFloat("_EnableWetnessVisuals", enableWetnessVisuals ? 1f : 0f);
        sharedMaterial.SetFloat("_EnableFreezeVisuals", enableFreezeVisuals ? 1f : 0f);
        sharedMaterial.SetFloat("_EnableSeasonalColorVariation", enableSeasonalColorVariation ? 1f : 0f);
        sharedMaterial.SetFloat("_EnableTerrainHighlights", enableTerrainHighlights ? 1f : 0f);
        sharedMaterial.SetFloat("_WetAlbedoDarkenMaximum", Style.wetAlbedoDarkenMaximum);
        sharedMaterial.SetFloat("_SeasonalColorStrength", Style.seasonalColorStrength);
        sharedMaterial.SetFloat("_ForceRawTerrainAlbedo", forceRawTerrainAlbedo ? 1f : 0f);
        ApplyCampaignStyleToMaterial(sharedMaterial);
        ApplyLandBankProperties();
        BindCampaignLighting(sharedMaterial);
        if (!enableMapModeOverlay) sharedMaterial.SetFloat("_EnableMapMode", 0f);
        sharedMaterial.SetFloat("_TerrainDebugMode", (float)terrainDebugMode);
        sharedMaterial.SetFloat("_MetallicMultiplier", metallicMultiplier);
        sharedMaterial.SetFloat("_AOIntensity", aoIntensity);
        sharedMaterial.SetFloat("_SmoothnessMultiplier", smoothnessMultiplier);
        sharedMaterial.SetFloat("_MapWidth", mapWidth);
        sharedMaterial.SetFloat("_MapHeight", mapHeight);

        // Mountain rock is independent from the generic cliff/wall treatment.
        sharedMaterial.SetFloat("_EnableMountainRockBlend", enableMountainRockBlend ? 1f : 0f);
        sharedMaterial.SetFloat("_MountainRockSlopeThreshold", mountainRockSlopeThreshold);
        sharedMaterial.SetFloat("_MountainRockSlopeBlend", mountainRockSlopeBlend);
        sharedMaterial.SetFloat("_MountainRockStrength", mountainRockStrength);
        sharedMaterial.SetFloat("_MountainRockTiling", mountainRockTiling);
        sharedMaterial.SetFloat("_MountainNormalStrength", mountainNormalStrength);
        sharedMaterial.SetFloat("_UseMountainTriplanar", useMountainTriplanar ? 1f : 0f);

        // Cliff params
        sharedMaterial.SetFloat("_CliffTiling", cliffTiling);
        sharedMaterial.SetFloat("_CliffStrength", cliffStrength);
        sharedMaterial.SetFloat("_CliffSlopeThreshold", cliffSlopeThreshold);
        sharedMaterial.SetFloat("_CliffSlopeBlend", cliffSlopeBlend);
        float cliffSlices = hasValidCliffArrays ? Mathf.Max(1, cliffAlbedoArray.depth) : 0f;
        sharedMaterial.SetFloat("_CliffSliceCount", cliffSlices);

        // Normal sampling and biome blending parameters
        sharedMaterial.SetFloat("_BiomeNormalStrength", biomeNormalStrength);
        sharedMaterial.SetFloat("_BiomeBlendRadius", biomeBlendRadius);
        sharedMaterial.SetFloat("_BiomeBlendWrap", enableWrap ? 1f : 0f);

        // Triplanar parameters
        sharedMaterial.SetFloat("_TriTiling", triplanarTiling);
        sharedMaterial.SetFloat("_TriBlend", triplanarBlend);
        sharedMaterial.SetFloat("_UseTriplanar", useTriplanar ? 1f : 0f);
        // Slice-to-biome reverse map for per-biome dynamic parameter lookup
        if (sliceToBiomeMap != null)
        {
            sharedMaterial.SetTexture("_SliceToBiomeMap", sliceToBiomeMap);
        }

        // Provide biome count and total slice count for shader UV-based lookups.
        // _BiomeCount = number of biomes (indexes into _BiomeParams[] / _BiomeEmissiveMapTex).
        // _TotalSlices = number of texture array slices (indexes into _SliceToBiomeMap).
        // These differ when multiple biomes share the same surface family.
        int biomeCount = (biomeParamsArray != null) ? biomeParamsArray.Length : 0;
        sharedMaterial.SetFloat("_BiomeCount", (float)biomeCount);
        int totalSlices = (biomeAlbedoArray != null) ? biomeAlbedoArray.depth : 0;
        sharedMaterial.SetFloat("_TotalSlices", (float)totalSlices);

        ApplyIceSurfaceSettingsToMaterial(sharedMaterial);
        ApplyIceSurfaceSettingsToMaterial(waterMaterial);
    }

    private Light ResolveCampaignSun()
    {
        Light sun = campaignDirectionalLight != null && campaignDirectionalLight.isActiveAndEnabled
            ? campaignDirectionalLight
            : RenderSettings.sun;
        if (sun == null || sun.type != LightType.Directional || !sun.isActiveAndEnabled)
        {
            float bestIntensity = -1f;
            foreach (var candidate in FindObjectsByType<Light>(FindObjectsInactive.Exclude))
            {
                if (candidate == null || candidate.type != LightType.Directional || !candidate.isActiveAndEnabled)
                    continue;
                if (candidate.intensity <= bestIntensity) continue;
                sun = candidate;
                bestIntensity = candidate.intensity;
            }
        }
        return sun;
    }

    /// <summary>Raises a surface-to-light direction to at least the given angle above the horizon, keeping its heading.</summary>
    internal static Vector3 ClampSunElevation(Vector3 direction, float minimumElevationDegrees)
    {
        if (direction.sqrMagnitude < 1e-6f) return Vector3.up;
        direction.Normalize();
        if (minimumElevationDegrees <= 0f) return direction;
        float minimumSin = Mathf.Sin(Mathf.Min(minimumElevationDegrees, 89f) * Mathf.Deg2Rad);
        if (direction.y >= minimumSin) return direction;
        Vector3 heading = new Vector3(direction.x, 0f, direction.z);
        if (heading.sqrMagnitude < 1e-6f) return Vector3.up;
        heading.Normalize();
        float minimumCos = Mathf.Sqrt(1f - minimumSin * minimumSin);
        return new Vector3(heading.x * minimumCos, minimumSin, heading.z * minimumCos);
    }

    private void BindCampaignLighting(Material material)
    {
        if (material == null) return;

        Light sun = ResolveCampaignSun();

        // Direction is surface-to-light. With no sun, a straight-up neutral light leaves
        // authored albedo intact and can never produce the old white-terrain failure.
        Vector3 direction = sun != null ? -sun.transform.forward : Vector3.up;
        ref readonly TerrainStyleValues s = ref Style;
        direction = ClampSunElevation(direction, s.minimumSunElevation);
        Color color = sun != null ? sun.color : Color.white;
        if (s.profileActive && _activeStyle.overrideSunColor &&
            (managerOverrides & CampaignTerrainStyleOverride.CampaignLighting) == 0)
            color = _activeStyle.sunColor;
        material.SetVector("_CampaignLightDirectionWS", new Vector4(direction.x, direction.y, direction.z, 0f));
        material.SetColor("_CampaignLightColor", color);
        material.SetFloat("_CampaignAmbientFloor", s.ambientFloor);
        material.SetFloat("_CampaignDirectionalStrength", s.directionalStrength);
        material.SetFloat("_CampaignAOStrength", s.aoStrength);
        material.SetColor("_CampaignSkyAmbientColor", s.skyAmbientColor);
        material.SetColor("_CampaignGroundAmbientColor", s.groundAmbientColor);
        material.SetFloat("_CampaignWrapLighting", s.wrapLighting);
        material.SetFloat("_CampaignSpecularStrength", s.specularStrength);
        float shadowStrength = sun != null && sun.shadows != LightShadows.None ? s.sunShadowStrength : 0f;
        material.SetFloat("_CampaignShadowStrength", shadowStrength);

        if (s.profileActive) MatchSceneLighting(sun, color);

        VegetationLighting vegetationLighting = VegetationLighting.Default;
        vegetationLighting.lightDirection = direction;
        vegetationLighting.lightColor = color;
        vegetationLighting.directionalStrength = s.directionalStrength;
        vegetationLighting.ambientFloor = s.ambientFloor;
        vegetationLighting.skyAmbient = s.skyAmbientColor;
        vegetationLighting.groundAmbient = s.groundAmbientColor;
        vegetationLighting.wrap = s.wrapLighting;
        vegetationLighting.shadowStrength = shadowStrength;
        vegetationLighting.contactStrength = _activeStyle != null ? _activeStyle.vegetationContactStrength : 0f;
        _vegetationLighting = vegetationLighting;
        if (vegetationRenderer != null)
            vegetationRenderer.SetLighting(_vegetationLighting);
        float seaY = planetGenerator != null ? planetGenerator.SeaLevelWorldY : 0f;
        float mountainSpan = Mathf.Max(0.001f, s.mountainHeightAboveSea);
        material.SetVector("_CampaignHeightRange", new Vector4(
            seaY, seaY + mountainSpan, s.heightShadingStrength, Mathf.Clamp01(s.flatHeightAboveSea / mountainSpan)));

        float hexRadius = grid != null && grid.IsBuilt ? grid.GetLookupData().s : _hexRadius;
        float macroCell = Mathf.Max(0.001f, hexRadius * s.macroVariationScaleHexes);
        float periodX = _gridPeriodX > 0.001f ? _gridPeriodX : mapWidth;
        material.SetVector("_CampaignMacroVariation", new Vector4(
            s.macroBrightnessVariation,
            s.macroSaturationVariation,
            Mathf.Max(1f, Mathf.Round(periodX / macroCell)),
            Mathf.Max(1f, mapHeight / macroCell)));

        if (!terrainLightingAuditLogged)
        {
            terrainLightingAuditLogged = true;
            Debug.Log($"[TerrainLightingAudit]\nrawSurface=Debug1\nsubstrate=Debug2\n" +
                      $"finalUnlit=Debug3\nsimpleCampaignLit=Debug4\nproductionMode=SimpleCampaign\n" +
                      $"sun={(sun != null ? sun.name : "neutral-fallback")}", this);
        }
    }

    // Land, plants, units and cities all read the scene's own sun, sky and exposure (Shaders/SceneLight.hlsl).
    // The terrain style decides how strong that one light is while the surface map is shown.
    private const float MapExposure = 7.55f; // fixed camera exposure (EV100) of the surface map, same as the Game Volume
    private const float SkyBrightness = 0.9f; // brightness of the visible sky behind the map
    private Volume _sceneLighting;
    private VolumeProfile _sceneLightingProfile;
    private Light _matchedSun;
    private float _matchedIntensity, _authoredIntensity;
    private Color _matchedColor, _authoredColor;
    private bool _authoredTemperature;
    private float _lightCheckAt = -1f;
    private float _gloom = -1f; // 0 in ordinary times, 1 in the darkest days of a crisis
    private static readonly Color GloomySun = new Color(0.72f, 0.82f, 1f);
    private bool _lightChecked;

    private void MatchSceneLighting(Light sun, Color sunColor)
    {
        if (!Application.isPlaying) return;
        if (_matchedSun != sun)
        {
            ShowSceneLighting(false);
            _matchedSun = sun;
            if (sun != null)
            {
                _authoredIntensity = sun.intensity;
                _authoredColor = sun.color;
                _authoredTemperature = sun.useColorTemperature;
            }
        }

        // Scene light that the camera exposure turns into a displayed brightness of one.
        float white = 1f / ColorUtils.ConvertEV100ToExposure(MapExposure);
        ref readonly TerrainStyleValues s = ref Style;
        _matchedIntensity = Mathf.Max(0f, s.directionalStrength) * Mathf.PI * white;
        _matchedColor = sunColor;

        if (_sceneLighting == null)
        {
            var holder = new GameObject("Campaign Scene Lighting") { hideFlags = HideFlags.DontSave };
            holder.transform.SetParent(transform, false);
            _sceneLighting = holder.AddComponent<Volume>();
            _sceneLighting.isGlobal = true;
            _sceneLighting.priority = 1f; // above the game volume, below the space and battle volumes
            _sceneLightingProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            _sceneLightingProfile.hideFlags = HideFlags.DontSave;
            _sceneLightingProfile.Add<HD.Exposure>();
            _sceneLightingProfile.Add<HD.VisualEnvironment>();
            _sceneLightingProfile.Add<HD.GradientSky>();
            _sceneLightingProfile.Add<HD.IndirectLightingController>();
            _sceneLighting.sharedProfile = _sceneLightingProfile;
            _sceneLighting.enabled = false;
        }
        // The light below is scaled for exactly this exposure, so the two are always set together.
        if (_sceneLightingProfile.TryGet(out HD.Exposure camera))
        {
            camera.mode.Override(HD.ExposureMode.Fixed);
            camera.fixedExposure.Override(MapExposure);
            camera.compensation.Override(0f);
        }
        if (_sceneLightingProfile.TryGet(out HD.VisualEnvironment environment))
        {
            environment.skyType.Override((int)HD.SkyType.Gradient);
            environment.skyAmbientMode.Override(HD.SkyAmbientMode.Dynamic);
        }
        if (_sceneLightingProfile.TryGet(out HD.GradientSky sky))
        {
            sky.top.Override(s.skyAmbientColor);
            sky.middle.Override(s.skyAmbientColor);
            sky.bottom.Override(s.groundAmbientColor);
            sky.gradientDiffusion.Override(8f);
            sky.skyIntensityMode.Override(HD.SkyIntensityMode.Multiplier);
            sky.multiplier.Override(SkyBrightness * white);
        }
        if (_sceneLightingProfile.TryGet(out HD.IndirectLightingController indirect))
        {
            indirect.indirectDiffuseLightingMultiplier.Override(SkyShare());
            indirect.reflectionLightingMultiplier.Override(0.5f);
        }
    }

    private float SkyShare() => Mathf.Max(0f, Style.ambientFloor) / SkyBrightness * Mathf.Lerp(1f, 0.74f, _gloom);

    // Dark times come and go slowly.
    private void UpdateGloom()
    {
        float crisis = CrisisManager.Instance != null ? CrisisManager.Instance.WorldDarkness : 0f;
        float storm = planetGenerator != null ? Weather.Darkness(planetGenerator.planetIndex) : 0f;
        float wanted = Mathf.Max(crisis, storm);
        if (_gloom == wanted) return;
        // A blizzard draws in and clears up within seconds.
        float pace = storm > 0f || _gloom > crisis ? 0.3f : 0.08f;
        _gloom = _gloom < 0f ? wanted : Mathf.MoveTowards(_gloom, wanted, Time.unscaledDeltaTime * pace);
        if (_sceneLightingProfile != null && _sceneLightingProfile.TryGet(out HD.IndirectLightingController indirect))
            indirect.indirectDiffuseLightingMultiplier.Override(SkyShare());
    }

    /// <summary>Writes the exposure, sun and sky the renderer really used to the Console once. Changes nothing.</summary>
    private void LogSceneLighting(Camera view)
    {
        _lightCheckAt = -1f;
        var exposureTexture = Shader.GetGlobalTexture("_ExposureTexture");
        if (exposureTexture == null || view == null || !SystemInfo.supportsAsyncGPUReadback) return;
        _lightChecked = true;
        AsyncGPUReadback.Request(exposureTexture, 0, TextureFormat.RGBAFloat, request =>
        {
            if (this == null || request.hasError || view == null) return;
            float exposure = request.GetData<Vector4>()[0].x;
            var stack = HD.HDCamera.GetOrCreate(view).volumeStack;
            var indirect = stack?.GetComponent<HD.IndirectLightingController>();
            var grading = stack?.GetComponent<HD.ColorAdjustments>();
            float multiplier = indirect != null ? indirect.indirectDiffuseLightingMultiplier.value : 1f;
            var up = new Color[1];
            RenderSettings.ambientProbe.Evaluate(new[] { Vector3.up }, up);
            float sky = (0.2126f * up[0].r + 0.7152f * up[0].g + 0.0722f * up[0].b) * exposure * multiplier;
            float sun = _matchedSun != null ? _matchedSun.intensity * exposure / Mathf.PI : 0f;
            Debug.Log($"[Campaign light] exposure {exposure:G4} (expected {ColorUtils.ConvertEV100ToExposure(MapExposure):G4}), " +
                      $"sun {sun:F2} (wanted {Style.directionalStrength:F2}), sky {sky:F2}, " +
                      $"post exposure {(grading != null ? grading.postExposure.value : 0f):F2}", this);
        });
    }

    private void ShowSceneLighting(bool show)
    {
        if (_sceneLighting == null) return;
        if (show && !_sceneLighting.enabled && !_lightChecked) _lightCheckAt = Time.unscaledTime + 5f;
        if (_sceneLighting.enabled != show) _sceneLighting.enabled = show;
        if (show) UpdateGloom();
        if (_matchedSun == null) return;
        float gloom = Mathf.Max(0f, _gloom);
        float intensity = show ? _matchedIntensity * Mathf.Lerp(1f, 0.56f, gloom) : _authoredIntensity;
        Color color = show ? Color.Lerp(_matchedColor, _matchedColor * GloomySun, gloom) : _authoredColor;
        bool temperature = !show && _authoredTemperature;
        if (_matchedSun.intensity != intensity) _matchedSun.intensity = intensity;
        if (_matchedSun.color != color) _matchedSun.color = color;
        if (_matchedSun.useColorTemperature != temperature) _matchedSun.useColorTemperature = temperature;
    }

    private void ApplyIceSurfaceSettingsToMaterial(Material material)
    {
        if (material == null)
            return;

        if (iceSurfaceDatabase != null)
        {
            if (material == sharedMaterial)
            {
                Debug.Log($"[HexMapChunkManager] Binding shared ice textures. Albedo={iceSurfaceDatabase.iceAlbedoArray != null}");
            }

            if (iceSurfaceDatabase.iceAlbedoArray != null) material.SetTexture("_IceAlbedoArray", iceSurfaceDatabase.iceAlbedoArray);
            if (iceSurfaceDatabase.iceNormalArray != null) material.SetTexture("_IceNormalArray", iceSurfaceDatabase.iceNormalArray);
            if (iceSurfaceDatabase.iceMaskArray != null) material.SetTexture("_IceMaskArray", iceSurfaceDatabase.iceMaskArray);
            if (iceSurfaceDatabase.iceHeightArray != null) material.SetTexture("_IceHeightArray", iceSurfaceDatabase.iceHeightArray);
            material.SetFloat("_IceSliceCount", iceSurfaceDatabase.iceAlbedoArray != null ? iceSurfaceDatabase.iceAlbedoArray.depth : 0f);
            material.SetColor("_LakeIceTint",    iceSurfaceDatabase.lakeIceTint);
            material.SetFloat("_LakeIceTiling",  iceSurfaceDatabase.lakeIceTiling);
            material.SetColor("_RiverIceTint",   iceSurfaceDatabase.riverIceTint);
            material.SetFloat("_RiverIceTiling", iceSurfaceDatabase.riverIceTiling);
            material.SetFloat("_IceNormalStrength", iceSurfaceDatabase.iceNormalStrength);
            material.SetFloat("_IceSmoothness",     iceSurfaceDatabase.iceSmoothness);
            material.SetFloat("_IceMetallic",       iceSurfaceDatabase.iceMetallic);
            material.SetFloat("_FreezeOpaqueThreshold", iceSurfaceDatabase.freezeOpaqueThreshold);
        }
        else
        {
            if (material == sharedMaterial)
                Debug.LogWarning("[HexMapChunkManager] iceSurfaceDatabase is NULL — no ice textures bound! Assign it in the Inspector.");

            material.SetFloat("_IceSliceCount", 0f);
        }

        if (material.HasProperty("_EnableFreezeVisuals"))
            material.SetFloat("_EnableFreezeVisuals", enableFreezeVisuals ? 1f : 0f);

        float freezeProgress = 0f;
        if (planetGenerator != null && ClimateManager.Instance != null)
            freezeProgress = ClimateManager.Instance.GetFreezeProgressForPlanet(planetGenerator.planetIndex);
        material.SetFloat("_FreezeProgress", enableFreezeVisuals ? freezeProgress : 0f);
    }


    private void CreateSharedMaterial()
    {
        bool ShaderSupportsBiomeTerrain(Shader s)
        {
            if (s == null) return false;
            // We require these to be present; missing any usually means the assigned shader graph
            // doesn't match our runtime binding and will render with default values (often "all blue").
            // Note: Shader.HasProperty does not exist; check via a temporary Material instead.
            var tmp = new Material(s);
            try
            {
                bool ok =
                    tmp.HasProperty("_BiomeIndexMap") &&
                    tmp.HasProperty("_BiomeAlbedoArray") &&
                    tmp.HasProperty("_BiomeNormalArray") &&
                    tmp.HasProperty("_BiomeMaskArray") &&
                    // Shader Graph can either sample surface slices directly from _BiomeIndexMap (slice map mode),
                    // or it can use _BiomeSurfaceMapTex (biome->slice mapping mode). We still set _BiomeSurfaceMapTex,
                    // but do not require it for shader compatibility checks.
                    tmp.HasProperty("_BiomeCount");
                return ok;
            }
            finally
            {
                Destroy(tmp);
            }
        }

        // Single inspector-assigned shader (no fallbacks).
        Shader shader = terrainShader;
        if (shader == null)
        {
            Debug.LogError("[HexMapChunkManager] Terrain shader is not assigned. Assign exactly one terrain shader on HexMapChunkManager.");
            return;
        }

        // Final guard: if we still don't support the required properties, log loudly so we can fix the assignment.
        if (!ShaderSupportsBiomeTerrain(shader))
        {
            Debug.LogError($"[HexMapChunkManager] Selected terrain shader '{shader.name}' is missing required properties. " +
                           "Expected: _BiomeIndexMap, _BiomeAlbedoArray, _BiomeNormalArray, _BiomeMaskArray, _BiomeCount. " +
                           "This will render incorrectly (often solid blue).");
            return;
        }

        sharedMaterial = new Material(shader);
        sharedMaterial.name = "ChunkTerrainMaterial";

        // One-time diagnostic: confirms which shader we actually bound at runtime.
        ApplyBiomeMaterialSettings();

        // Create and apply LUT texture for tile highlighting
        CreateAndApplyLUTTexture();

        Debug.Log($"[HexMapChunkManager] Shared material shader={sharedMaterial?.shader?.name}");
    }

    /// <summary>
    /// Create a texture from the LUT array for shader-based tile highlighting.
    /// Uses a Burst job to encode tile indices as RGB24 bytes, then SetPixelData.
    /// </summary>
    private Texture2D lutTexture;
    private void CreateAndApplyLUTTexture()
    {
        if (bakeResult.lut == null || bakeResult.lut.Length == 0) return;

        int width = bakeResult.width > 0 ? bakeResult.width : textureWidth;
        int height = bakeResult.height > 0 ? bakeResult.height : textureHeight;

        lutTexture = new Texture2D(width, height, TextureFormat.RGB24, false, true);
        lutTexture.filterMode = FilterMode.Point;
        lutTexture.wrapMode = TextureWrapMode.Repeat;
        lutTexture.name = "TileIndexLUT";
        lutTexture.anisoLevel = 0;

        int pixelCount = width * height;
        var lutNative = new NativeArray<int>(bakeResult.lut, Allocator.TempJob);
        var pixelsNative = new NativeArray<byte>(pixelCount * 3, Allocator.TempJob);

        new EncodeLUTTextureJob
        {
            lut = lutNative,
            pixels = pixelsNative,
        }.Schedule(pixelCount, 4096).Complete();

        lutTexture.SetPixelData(pixelsNative, 0);
        lutTexture.Apply(false, false);

        pixelsNative.Dispose();
        lutNative.Dispose();

        if (sharedMaterial != null)
        {
            sharedMaterial.SetTexture("_LUT", lutTexture);
        }
    }

    // Hex grid methods removed - shader graph doesn't support these properties.
    // To implement hex grid, create a separate HexGridOverlay component.

    private void CreateColumnParents()
    {
        columnParents = new Transform[chunksX];

        // Columns are positioned across the map width in LOCAL SPACE.
        // This ensures columnParents[x].localPosition.x truly represents the column's location,
        // which makes wrapping/ghosting stable and debuggable.
        for (int x = 0; x < chunksX; x++)
        {
            GameObject columnObj = new GameObject($"Column_{x}");
            columnObj.transform.SetParent(transform, false);
            columnObj.transform.localRotation = Quaternion.identity;
            columnObj.transform.localScale = Vector3.one;

            float colLocalX = (-mapWidth * 0.5f) + (x * columnWidth);
            columnObj.transform.localPosition = new Vector3(colLocalX, flatY, 0f);
            columnParents[x] = columnObj.transform;
        }
    }

    private void CreateChunks()
    {
        chunks = new HexMapChunk[chunksX, chunksZ];

        float chunkWidth = mapWidth / chunksX;
        float chunkHeight = mapHeight / chunksZ;

        for (int x = 0; x < chunksX; x++)
        {
            for (int z = 0; z < chunksZ; z++)
            {
                // Calculate chunk bounds in world space
                float minX = -mapWidth * 0.5f + x * chunkWidth;
                float maxX = minX + chunkWidth;
                float minZ = -mapHeight * 0.5f + z * chunkHeight;
                float maxZ = minZ + chunkHeight;

                // Calculate UV region for this chunk
                float uMin = (float)x / chunksX;
                float uMax = (float)(x + 1) / chunksX;
                float vMin = (float)z / chunksZ;
                float vMax = (float)(z + 1) / chunksZ;

                // Create chunk
                GameObject chunkObj = new GameObject($"Chunk_{x}_{z}");
                chunkObj.transform.SetParent(columnParents[x]);
                chunkObj.transform.localPosition = new Vector3(0f, 0f, (-mapHeight * 0.5f) + (z * chunkHeight));
                chunkObj.transform.localRotation = Quaternion.identity;
                chunkObj.transform.localScale = Vector3.one;

                HexMapChunk chunk = chunkObj.AddComponent<HexMapChunk>();
                chunk.Initialize(this, x, z, x);

                // Bounds are in the CHUNK'S LOCAL MESH SPACE.
                // The chunk transform handles placement in the map.
                chunk.SetBounds(0f, chunkWidth, 0f, chunkHeight);
                chunk.SetUVRegion(new Vector2(uMin, vMin), new Vector2(uMax, vMax));
                chunk.SetMaterial(sharedMaterial);
                chunk.SetTerrainVisible(currentViewLayer != GameManager.PlanetLayerType.Orbit);

                chunks[x, z] = chunk;
            }
        }
    }

    /// <summary>
    /// Batched version of CreateChunks to spread GameObject/Component creation across frames.
    /// </summary>
    private System.Collections.IEnumerator CreateChunksCoroutine()
    {
        chunks = new HexMapChunk[chunksX, chunksZ];

        float chunkWidth = mapWidth / chunksX;
        float chunkHeight = mapHeight / chunksZ;
        int batchSize = Mathf.Max(1, chunksPerBatch);
        int count = 0;

        for (int x = 0; x < chunksX; x++)
        {
            for (int z = 0; z < chunksZ; z++)
            {
                // Calculate chunk bounds in world space
                float minX = -mapWidth * 0.5f + x * chunkWidth;
                float maxX = minX + chunkWidth;
                float minZ = -mapHeight * 0.5f + z * chunkHeight;
                float maxZ = minZ + chunkHeight;

                // Calculate UV region for this chunk
                float uMin = (float)x / chunksX;
                float uMax = (float)(x + 1) / chunksX;
                float vMin = (float)z / chunksZ;
                float vMax = (float)(z + 1) / chunksZ;

                // Create chunk
                GameObject chunkObj = new GameObject($"Chunk_{x}_{z}");
                chunkObj.transform.SetParent(columnParents[x]);
                chunkObj.transform.localPosition = new Vector3(0f, 0f, (-mapHeight * 0.5f) + (z * chunkHeight));
                chunkObj.transform.localRotation = Quaternion.identity;
                chunkObj.transform.localScale = Vector3.one;

                HexMapChunk chunk = chunkObj.AddComponent<HexMapChunk>();
                chunk.Initialize(this, x, z, x);

                // Bounds are in the CHUNK'S LOCAL MESH SPACE.
                // The chunk transform handles placement in the map.
                chunk.SetBounds(0f, chunkWidth, 0f, chunkHeight);
                chunk.SetUVRegion(new Vector2(uMin, vMin), new Vector2(uMax, vMax));
                chunk.SetMaterial(sharedMaterial);
                chunk.SetTerrainVisible(currentViewLayer != GameManager.PlanetLayerType.Orbit);

                chunks[x, z] = chunk;

                if (MapWork.Pause(ref count, batchSize)) yield return null;
            }
        }
    }

    private void AssignTilesToChunks()
    {
        tileToChunk.Clear();

        if (grid == null) return;

        float chunkWidth = mapWidth / chunksX;
        float chunkHeight = mapHeight / chunksZ;

        // Group tiles by chunk
        var chunkTiles = new Dictionary<(int, int), List<int>>();

        for (int i = 0; i < grid.TileCount; i++)
        {
            Vector3 tilePos = grid.tileCenters[i];

            // Calculate which chunk this tile belongs to
            float normalizedX = (tilePos.x + mapWidth * 0.5f) / mapWidth;
            float normalizedZ = (tilePos.z + mapHeight * 0.5f) / mapHeight;

            int chunkX = Mathf.Clamp(Mathf.FloorToInt(normalizedX * chunksX), 0, chunksX - 1);
            int chunkZ = Mathf.Clamp(Mathf.FloorToInt(normalizedZ * chunksZ), 0, chunksZ - 1);

            var key = (chunkX, chunkZ);
            if (!chunkTiles.ContainsKey(key))
            {
                chunkTiles[key] = new List<int>();
            }
            chunkTiles[key].Add(i);

            tileToChunk[i] = chunks[chunkX, chunkZ];
        }

        // Assign to chunks
        foreach (var kvp in chunkTiles)
        {
            chunks[kvp.Key.Item1, kvp.Key.Item2].SetTileIndices(kvp.Value);
        }
    }

    /// <summary>
    /// Batched version of AssignTilesToChunks that yields every N tiles to avoid frame hiccups on large maps.
    /// </summary>
    private System.Collections.IEnumerator AssignTilesToChunksCoroutine()
    {
        tileToChunk.Clear();

        if (grid == null) yield break;

        float chunkWidth = mapWidth / chunksX;
        float chunkHeight = mapHeight / chunksZ;

        // Group tiles by chunk
        var chunkTiles = new Dictionary<(int, int), List<int>>();
        int batchSize = Mathf.Max(1, tilesPerBatch);
        int count = 0;

        for (int i = 0; i < grid.TileCount; i++)
        {
            Vector3 tilePos = grid.tileCenters[i];

            // Calculate which chunk this tile belongs to
            float normalizedX = (tilePos.x + mapWidth * 0.5f) / mapWidth;
            float normalizedZ = (tilePos.z + mapHeight * 0.5f) / mapHeight;

            int chunkX = Mathf.Clamp(Mathf.FloorToInt(normalizedX * chunksX), 0, chunksX - 1);
            int chunkZ = Mathf.Clamp(Mathf.FloorToInt(normalizedZ * chunksZ), 0, chunksZ - 1);

            var key = (chunkX, chunkZ);
            if (!chunkTiles.ContainsKey(key))
            {
                chunkTiles[key] = new List<int>();
            }
            chunkTiles[key].Add(i);

            tileToChunk[i] = chunks[chunkX, chunkZ];

            if (MapWork.Pause(ref count, batchSize)) yield return null;
        }

        foreach (var kvp in chunkTiles)
            chunks[kvp.Key.Item1, kvp.Key.Item2].SetTileIndices(kvp.Value);
    }

    private void InitializeTerrainOverlays()
    {
        terrainOverlayGPU = FindAnyObjectByType<TerrainOverlayGPU>();
        if (terrainOverlayGPU != null && bakeResult.lut != null)
        {
            terrainOverlayGPU.OnMapModeOverlayChanged -= ApplyOverlayTexturesToMaterial;
            terrainOverlayGPU.OnMapModeOverlayChanged += ApplyOverlayTexturesToMaterial;
            if (overlayTileSystem != null)
            {
                overlayTileSystem.OnFogChanged -= HandleFogChanged;
                overlayTileSystem.OnMergedFogRebuilt -= HandleMergedFogRebuilt;
            }
            int pIndex = planetGenerator != null ? planetGenerator.planetIndex : (GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : 0);
            overlayTileSystem = TileSystem.GetForPlanet(pIndex);
            terrainOverlayGPU.Initialize(bakeResult.lut, bakeResult.width, bakeResult.height, textureWidth, textureHeight, overlayTileSystem);
            if (overlayTileSystem != null)
            {
                overlayTileSystem.OnFogChanged += HandleFogChanged;
                overlayTileSystem.OnMergedFogRebuilt += HandleMergedFogRebuilt;
            }

            // Apply overlay textures to material
            ApplyOverlayTexturesToMaterial();
        }
        if (Application.isPlaying)
        {
            if (!TryGetComponent(out FogOfWarClouds clouds)) clouds = gameObject.AddComponent<FogOfWarClouds>();
            clouds.enabled = enableTerrainFogVisuals;
            if (!TryGetComponent(out TerritoryBorders _)) gameObject.AddComponent<TerritoryBorders>();
            if (!TryGetComponent(out AmbientBirds _)) gameObject.AddComponent<AmbientBirds>();
            if (!TryGetComponent(out DesertAmbience _)) gameObject.AddComponent<DesertAmbience>();
            if (!TryGetComponent(out SpringRainEffect _)) gameObject.AddComponent<SpringRainEffect>();
        }
    }

    /// <summary>
    /// Applies the single reusable campaign thematic overlay to the shared material.
    /// FogOfWarClouds covers unexplored land.
    /// </summary>
    private void ApplyOverlayTexturesToMaterial()
    {
        if (sharedMaterial == null || terrainOverlayGPU == null) return;

        var mapModeTex = terrainOverlayGPU.GetMapModeOverlayTexture();
        if (mapModeTex != null)
        {
            sharedMaterial.SetTexture("_MapModeOverlay", mapModeTex);
            sharedMaterial.SetFloat("_EnableMapMode", enableMapModeOverlay && terrainOverlayGPU.IsMapModeOverlayActive ? 1f : 0f);
        }
    }

    private void HandleFogChanged(int civId, List<int> changedTiles)
    {
        _staticGhostStateDirty = true;
        mountainVisualRenderer?.RefreshMaterialParameters(changedTiles);
        if (overlayTileSystem.enableFogOfWar &&
            (civId == overlayTileSystem.localPlayerCivId || overlayTileSystem.alliedCivs.Contains(civId)))
            terrainOverlayGPU?.MarkFogDirty(overlayTileSystem, changedTiles);
    }

    private void HandleMergedFogRebuilt()
    {
        _staticGhostStateDirty = true;
        terrainOverlayGPU?.MarkFogDirty(overlayTileSystem);
    }


    /// <summary>
    /// Creates the WorldPicker collider by combining the generated terrain chunk meshes.
    /// Picking therefore uses the exact visible stepped geometry at every camera angle.
    /// </summary>
    private void CreatePickingCollider()
    {
        terrainPickingReady = chunks != null;
        if (!terrainPickingReady) return;
        foreach (var chunk in chunks)
            if (chunk) chunk.UpdatePickingMesh(currentViewLayer != GameManager.PlanetLayerType.Orbit);
    }

    internal bool RaycastTerrain(Ray ray, out RaycastHit hit, float range)
    {
        hit = default;
        if (!terrainPickingReady || chunks == null) return false;
        bool found = false;
        foreach (var chunk in chunks)
        {
            if (!chunk || !chunk.TryPick(ray,range,out var candidate)) continue;
            range = candidate.distance;
            hit = candidate;
            found = true;
        }
        return found;
    }




    private void LogTerrainHeightSync(string pickingMode)
    {
        ref readonly TerrainStyleValues s = ref Style;
        float sea = planetGenerator != null ? planetGenerator.SeaLevelWorldY : 0f;
        float water = GetOceanWaterSurfaceY();
        float flat = sea + s.flatHeightAboveSea;
        float hillNominal = sea + s.hillHeightAboveSea;
        float mountain = sea + s.mountainHeightAboveSea;
        float hillSafetyMinimum = flat + s.minimumFlatToHillStep;
        float hillSafetyMaximum = mountain - s.minimumHillToMountainStep;
        float configuredVariation = enableHillHeightVariation ? s.hillHeightVariation : 0f;
        float hillMinimum = Mathf.Max(hillNominal - configuredVariation, hillSafetyMinimum);
        float hillMaximum = Mathf.Min(hillNominal + configuredVariation, hillSafetyMaximum);
        float ocean = sea - oceanFloorDepthBelowSea;
        float abyssal = sea - abyssalDepthBelowSea;
        float trench = sea - trenchDepthBelowSea;
        Debug.Log($"[TerrainHeightSync]\nMode=SteppedHex\nSea={sea:F3}\nWater={water:F3}\nFlat={flat:F3}\nHillNominal={hillNominal:F3}\nHillAllowedRange={hillMinimum:F3}..{hillMaximum:F3}\nMountain={mountain:F3}\nOceanFloor={ocean:F3}\nAbyssal={abyssal:F3}\nTrench={trench:F3}\nPicking={pickingMode}");

        if (flat <= water || hillSafetyMinimum <= flat || hillSafetyMaximum >= mountain || hillMinimum > hillMaximum || ocean >= water || abyssal >= ocean || trench >= abyssal)
            Debug.LogWarning($"[TerrainHeightSync] Invalid stepped terrain/water ordering. Mode=SteppedHex, Picking={pickingMode}");
    }

    /// <summary>
    /// Create flat picking colliders at the water-surface and orbit heights.
    /// These use the same dense subdivision + UV mapping as the terrain collider
    /// so that hit.textureCoord→LUT lookup is accurate, but at the correct Y
    /// for each layer — eliminating parallax at oblique camera angles.
    /// </summary>
    private void CreateLayerPickingColliders()
    {
        float halfW = mapWidth * 0.5f;
        float halfH = mapHeight * 0.5f;
        int terrainLayer = LayerMask.NameToLayer("Terrain");
        int unityLayer = terrainLayer >= 0 ? terrainLayer : 0;

        // --- Water surface picking collider ---
        if (waterPickingCollider != null)
            DestroyImmediate(waterPickingCollider.gameObject);

        {
            Mesh mesh = BuildFlatSubdividedMesh("WaterPickingMesh", halfW, halfH);
            var obj = new GameObject("WaterPickingCollider");
            obj.transform.SetParent(transform, false);
            float waterY = GetOceanWaterSurfaceY();
            obj.transform.localPosition = new Vector3(0f, waterY, 0f);
            obj.transform.localRotation = Quaternion.identity;
            obj.layer = unityLayer;

            var mf = obj.AddComponent<MeshFilter>();
            mf.mesh = mesh;
            var mr = obj.AddComponent<MeshRenderer>();
            mr.enabled = false;
            var mc = obj.AddComponent<MeshCollider>();
            mc.sharedMesh = mesh;
            waterPickingCollider = mc;
            waterPickingCollider.enabled = currentViewLayer == GameManager.PlanetLayerType.Surface;
        }

        // --- Orbit picking collider ---
        if (orbitPickingCollider != null)
            DestroyImmediate(orbitPickingCollider.gameObject);

        if (planetGenerator != null && planetGenerator.orbitRoot != null)
        {
            // Orbit overlay mesh uses normalised verts (-0.5..0.5) because orbitRoot
            // has localScale = (mapWidth, 1, mapHeight).  The picking collider must
            // match, so we use the same normalised half-extents.
            Mesh mesh = BuildFlatSubdividedMesh("OrbitPickingMesh", 0.5f, 0.5f);
            var obj = new GameObject("OrbitPickingCollider");
            obj.transform.SetParent(planetGenerator.orbitRoot.transform, false);
            float localY = planetGenerator.orbitHeight + flatY - planetGenerator.orbitYOffset;
            obj.transform.localPosition = new Vector3(0f, localY, 0f);
            obj.transform.localRotation = Quaternion.identity;
            obj.transform.localScale = Vector3.one;
            obj.layer = unityLayer;

            var mf = obj.AddComponent<MeshFilter>();
            mf.mesh = mesh;
            var mr = obj.AddComponent<MeshRenderer>();
            mr.enabled = false;
            var mc = obj.AddComponent<MeshCollider>();
            mc.sharedMesh = mesh;
            orbitPickingCollider = mc;
            orbitPickingCollider.enabled = currentViewLayer == GameManager.PlanetLayerType.Orbit;
        }
    }

    /// <summary>
    /// Update WorldPicker with our LUT and collider.
    /// </summary>
    private void UpdateWorldPicker()
    {
        var worldPicker = FindAnyObjectByType<WorldPicker>();
        if (worldPicker != null && bakeResult.lut != null)
        {
            worldPicker.lut = bakeResult.lut;
            worldPicker.lutWidth = bakeResult.width > 0 ? bakeResult.width : textureWidth;
            worldPicker.lutHeight = bakeResult.height > 0 ? bakeResult.height : textureHeight;

            // Set the picking layer mask to match the picking collider's actual layer
            int layer = LayerMask.NameToLayer("Terrain");
            worldPicker.pickingLayerMask = 1 << layer;

            // Ensure a camera is assigned for picking. If the scene doesn't tag MainCamera (common in HDRP setups),
            // WorldPicker will still fall back to any available camera, but assigning here reduces ambiguity.
            if (worldPicker.targetCamera == null) worldPicker.targetCamera = Camera.main != null ? Camera.main : FindAnyObjectByType<Camera>();
            Debug.Log($"[HexMapChunkManager] Updated WorldPicker: LUT={bakeResult.lut.Length}, pickingLayer={layer}, displaced collider={(terrainPickingReady ? "assigned" : "null")}");
        }
        else
        {
            Debug.LogWarning($"[HexMapChunkManager] Could not update WorldPicker: picker={(worldPicker != null ? "found" : "null")}, lut={(bakeResult.lut != null ? "exists" : "null")}");
        }
    }

    /// <summary>
    /// Create a flat transparent mesh at orbit height for tile highlighting in orbit view.
    /// Parents to PlanetGenerator.orbitRoot so it auto-hides with the orbit layer.
    /// Uses OrbitHighlightOverlay shader which is fully transparent except for the highlighted tile.
    /// </summary>
    private void CreateOrbitOverlayMesh()
    {
        if (planetGenerator == null) return;
        var orbitRoot = planetGenerator.orbitRoot;
        if (orbitRoot == null) return;

        // Clean up previous overlay
        if (orbitOverlayObj != null)
            DestroyImmediate(orbitOverlayObj);

        // Resolve shader
        if (orbitOverlayShader == null)
            orbitOverlayShader = Shader.Find("Custom/OrbitHighlightOverlay");
        if (orbitOverlayShader == null)
        {
            Debug.LogWarning("[HexMapChunkManager] OrbitHighlightOverlay shader not found; orbit highlight disabled.");
            return;
        }

        // Build a densely subdivided flat mesh with correct per-vertex UVs —
        // identical grid to the terrain mesh so LUT sampling is pixel-accurate.
        // Uses normalised coordinates (-0.5 to 0.5) because orbitRoot.localScale
        // is set to (mapWidth, 1, mapHeight) by LayerManager.
        Mesh mesh = BuildFlatSubdividedMesh("OrbitHighlightOverlay", 0.5f, 0.5f);

        orbitOverlayObj = new GameObject("OrbitHighlightOverlay");
        orbitOverlayObj.transform.SetParent(orbitRoot.transform, false);
        // Position at orbitHeight relative to orbit root (orbit root is at orbitYOffset)
        float localY = planetGenerator.orbitHeight + flatY - planetGenerator.orbitYOffset;
        orbitOverlayObj.transform.localPosition = new Vector3(0f, localY, 0f);
        orbitOverlayObj.transform.localRotation = Quaternion.identity;
        orbitOverlayObj.transform.localScale = Vector3.one;

        var mf = orbitOverlayObj.AddComponent<MeshFilter>();
        mf.mesh = mesh;

        orbitOverlayMaterial = new Material(orbitOverlayShader);
        orbitOverlayMaterial.name = "OrbitHighlightOverlay_Mat";
        BindTileGrid(orbitOverlayMaterial);
        orbitOverlayMaterial.SetFloat("_HighlightTileIndex", -1f);

        var mr = orbitOverlayObj.AddComponent<MeshRenderer>();
        mr.sharedMaterial = orbitOverlayMaterial;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
    }

    /// <summary>
    /// Create a flat transparent mesh at the water surface level for tile highlighting
    /// when hovering over water tiles in surface view.
    /// Always active under the HexMapChunkManager transform (visible whenever terrain is).
    /// The material highlight index defaults to -1 (fully transparent / no highlight).
    /// </summary>
    private void CreateWaterSurfaceOverlayMesh()
    {
        // Clean up previous overlay
        if (waterSurfaceOverlayObj != null)
            DestroyImmediate(waterSurfaceOverlayObj);

        // Reuse the same shader as the orbit overlay
        var shader = orbitOverlayShader;
        if (shader == null)
            shader = Shader.Find("Custom/OrbitHighlightOverlay");
        if (shader == null)
        {
            Debug.LogWarning("[HexMapChunkManager] OrbitHighlightOverlay shader not found; water surface highlight disabled.");
            return;
        }

        float halfW = mapWidth * 0.5f;
        float halfH = mapHeight * 0.5f;

        // Build a densely subdivided flat mesh — same grid as the terrain for
        // pixel-accurate LUT sampling.  Uses map-space half-extents directly
        // because this overlay's parent transform has scale = 1.
        Mesh mesh = BuildFlatSubdividedMesh("WaterSurfaceHighlightOverlay", halfW, halfH);

        waterSurfaceOverlayObj = new GameObject("WaterSurfaceHighlightOverlay");
        waterSurfaceOverlayObj.transform.SetParent(transform, false);
        // Position at the ocean water surface Y (slightly above to avoid z-fighting with water plane)
        float waterY = GetOceanWaterSurfaceY(0.02f);
        waterSurfaceOverlayObj.transform.localPosition = new Vector3(0f, waterY, 0f);
        waterSurfaceOverlayObj.transform.localRotation = Quaternion.identity;
        waterSurfaceOverlayObj.transform.localScale = Vector3.one;

        var mf = waterSurfaceOverlayObj.AddComponent<MeshFilter>();
        mf.mesh = mesh;

        waterSurfaceOverlayMaterial = new Material(shader);
        waterSurfaceOverlayMaterial.name = "WaterSurfaceHighlightOverlay_Mat";
        BindTileGrid(waterSurfaceOverlayMaterial);
        waterSurfaceOverlayMaterial.SetFloat("_HighlightTileIndex", -1f);

        var mr = waterSurfaceOverlayObj.AddComponent<MeshRenderer>();
        mr.sharedMaterial = waterSurfaceOverlayMaterial;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.enabled = currentViewLayer == GameManager.PlanetLayerType.Surface;
    }

    private void BindTileGrid(Material material)
    {
        var lattice = grid.GetLookupData();
        material.SetVector("_HexLattice", new Vector4(lattice.offsetX, lattice.offsetZ, lattice.s, grid.Width));
        material.SetVector("_MapSize", new Vector4(mapWidth, mapHeight, 0f, 0f));
    }

    /// <summary>World height of the sheet that carries tile marks over open water.</summary>
    public float WaterMarkHeight => transform.position.y + GetOceanWaterSurfaceY(0.02f);

    /// <summary>
    /// Build a flat, densely subdivided mesh with per-vertex UVs (0..1) matching
    /// the terrain grid density.  Vertices span (-halfW..halfW, 0, -halfH..halfH).
    /// This is the same subdivision the terrain/picking mesh uses, so the GPU
    /// interpolation of UVs within each small triangle is accurate at any camera angle.
    /// </summary>
    private Mesh BuildFlatSubdividedMesh(string meshName, float halfW, float halfH)
    {
        int subX = Mathf.Min(chunksX * 32, 512);
        int subZ = Mathf.Min(chunksZ * 32, 256);
        int vX = subX + 1;
        int vZ = subZ + 1;
        int vertCount = vX * vZ;

        var vertices = new Vector3[vertCount];
        var uvs = new Vector2[vertCount];

        for (int z = 0; z < vZ; z++)
        {
            for (int x = 0; x < vX; x++)
            {
                int idx = z * vX + x;
                float u = (float)x / subX;
                float v = (float)z / subZ;

                vertices[idx] = new Vector3(
                    -halfW + u * (halfW * 2f),
                    0f,
                    -halfH + v * (halfH * 2f));
                uvs[idx] = new Vector2(u, v);
            }
        }

        int triCount = subX * subZ * 6;
        var triangles = new int[triCount];
        int triIdx = 0;
        for (int z = 0; z < subZ; z++)
        {
            for (int x = 0; x < subX; x++)
            {
                int bl = z * vX + x;
                int br = bl + 1;
                int tl = bl + vX;
                int tr = tl + 1;

                triangles[triIdx++] = bl;
                triangles[triIdx++] = tl;
                triangles[triIdx++] = tr;

                triangles[triIdx++] = bl;
                triangles[triIdx++] = tr;
                triangles[triIdx++] = br;
            }
        }

        var mesh = new Mesh();
        mesh.name = meshName;
        if (vertCount > 65535)
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    #endregion

    #region Utility Methods (API compatible with FlatMapTextureRenderer)

    /// <summary>
    /// Get world position from UV coordinates.
    /// </summary>
    public Vector3 GetWorldPositionFromUV(float u, float v)
    {
        float x = (u - 0.5f) * mapWidth;
        float z = (v - 0.5f) * mapHeight;
        return transform.TransformPoint(new Vector3(x, flatY, z));
    }

    /// <summary>
    /// Get UV coordinate from world position.
    /// </summary>
    public Vector2 GetUVFromWorldPosition(Vector3 worldPos)
    {
        Vector3 localPos = transform.InverseTransformPoint(worldPos);
        float u = (localPos.x / mapWidth) + 0.5f;
        float v = (localPos.z / mapHeight) + 0.5f;
        return new Vector2(u, v);
    }

    /// <summary>
    /// Get tile index at a given UV coordinate using the LUT.
    /// </summary>
    public int GetTileIndexAtUV(float u, float v)
    {
        if (bakeResult.lut == null || bakeResult.lut.Length == 0)
            return -1;

        // Clamp and wrap U (horizontal wrapping)
        u = Mathf.Repeat(u, 1f);
        v = Mathf.Clamp01(v);

        int x = Mathf.FloorToInt(u * textureWidth);
        int y = Mathf.FloorToInt(v * textureHeight);

        x = Mathf.Clamp(x, 0, textureWidth - 1);
        y = Mathf.Clamp(y, 0, textureHeight - 1);

        int pixelIndex = y * textureWidth + x;
        if (pixelIndex >= 0 && pixelIndex < bakeResult.lut.Length)
            return bakeResult.lut[pixelIndex];

        return -1;
    }

    /// <summary>
    /// Get a downscaled version of the map texture for minimap use (GPU-accelerated).
    /// </summary>
    public Texture GetDownscaledTexture(int targetWidth, int targetHeight, bool returnTexture2D = false)
    {
        if (bakeResult.texture == null)
            return null;

        // GPU-accelerated downscaling using Graphics.Blit
        RenderTexture rt = RenderTexture.GetTemporary(targetWidth, targetHeight, 0, RenderTextureFormat.ARGB32);
        rt.filterMode = FilterMode.Bilinear;
        // IMPORTANT:
        // This texture is displayed in UI as a minimap. We do NOT want vertical wrapping bleed at the top/bottom edges,
        // which can appear as a distorted band (especially after bilinear downscaling).
        // Clamp the destination and temporarily clamp the source during the blit so edge samples don't wrap.
        rt.wrapMode = TextureWrapMode.Clamp;
        var prevWrap = bakeResult.texture.wrapMode;
        bakeResult.texture.wrapMode = TextureWrapMode.Clamp;
        Graphics.Blit(bakeResult.texture, rt);
        bakeResult.texture.wrapMode = prevWrap;

        if (!returnTexture2D)
            return rt;

        // Convert to Texture2D if explicitly requested
        RenderTexture previous = RenderTexture.active;
        RenderTexture.active = rt;

        Texture2D downscaled = new Texture2D(targetWidth, targetHeight, TextureFormat.RGBA32, false);
        downscaled.ReadPixels(new Rect(0, 0, targetWidth, targetHeight), 0, 0);
        downscaled.Apply();

        RenderTexture.active = previous;
        RenderTexture.ReleaseTemporary(rt);

        downscaled.wrapMode = TextureWrapMode.Clamp;
        downscaled.filterMode = FilterMode.Bilinear;

        return downscaled;
    }

    /// <summary>
    /// Get the bake result for external systems.
    /// </summary>
    public PlanetTextureBaker.BakeResult GetBakeResult()
    {
        return bakeResult;
    }

    #endregion

    #region Water Mesh System

    /// <summary>
    /// Compute hex circumradius (center-to-corner) matching HexGrid.GenerateFlatGrid().
    /// </summary>
    private float ComputeHexSize()
    {
        if (grid == null) return 1f;
        return grid.GetLookupData().s;
    }

    // Pre-computed hex corner unit offsets (pointy-top, angles -30 + 60k degrees)
    private static readonly float[] HexCornerCos = new float[6];
    private static readonly float[] HexCornerSin = new float[6];
    private static bool _hexCornersInitialized = false;

    private static void EnsureHexCorners()
    {
        if (_hexCornersInitialized) return;
        for (int k = 0; k < 6; k++)
        {
            float angle = Mathf.Deg2Rad * (60f * k - 30f);
            HexCornerCos[k] = Mathf.Cos(angle);
            HexCornerSin[k] = Mathf.Sin(angle);
        }
        _hexCornersInitialized = true;
    }

    /// <summary>
    /// Build a single combined water mesh for all water tiles in a chunk.
    /// Creates a child GameObject "Water" under the chunk with MeshFilter + MeshRenderer.
    /// Vertex colors encode flow direction (rg) and water type (a).
    /// </summary>
    public void BuildWaterMeshForChunk(HexMapChunk chunk, out int lakes, out int rivers, out int oceans)
    {
        lakes = rivers = oceans = 0;
        if (chunk == null || planetGenerator == null || grid == null) return;
        if (waterMaterial == null) return;

        // Destroy existing water child if present
        Transform existingWater = chunk.transform.Find("Water");
        if (existingWater != null) DestroyImmediate(existingWater.gameObject);

        EnsureHexCorners();
        float s = ComputeHexSize();

        var tileIndices = chunk.TileIndices;
        if (tileIndices == null || tileIndices.Count == 0) return;

        // Collect water tiles in this chunk
        var waterTiles = new List<int>();
        foreach (int ti in tileIndices)
        {
            if (!planetGenerator.data.TryGetValue(ti, out var td)) continue;
            if (td.waterType == TileWaterType.None) continue;
            if (ShouldHideLiquidWater(td)) continue;
            // When the unified SDF water mesh handles a water type, skip it here to avoid double-rendering.
            if (enableContinuousRiverSurface && td.waterType == TileWaterType.River) continue;
            if (enableContinuousRiverSurface && continuousWaterIncludesLakes && td.waterType == TileWaterType.Lake) continue;
            // When we render ocean via the cheap ocean plane, skip per-tile ocean to avoid double-rendering.
            if (enableOceanPlane && td.waterType == TileWaterType.Ocean) continue;
            if (enableContinuousRiverSurface && continuousWaterIncludesOcean && td.waterType == TileWaterType.Ocean) continue;
            waterTiles.Add(ti);
        }
        if (waterTiles.Count == 0) return;

        foreach (int ti in waterTiles)
        {
            var wt = planetGenerator.data[ti].waterType;
            if (wt == TileWaterType.Lake) lakes++;
            else if (wt == TileWaterType.River) rivers++;
            else if (wt == TileWaterType.Ocean) oceans++;
        }

        // Build hex-fan top surface + optional volume side walls.
        // Use Lists because wall verts/indices depend on neighbor relationships.
        var vertices = new List<Vector3>(waterTiles.Count * 12);
        var uvs = new List<Vector2>(waterTiles.Count * 12);
        var colors = new List<Color>(waterTiles.Count * 12);
        var freezeData = new List<Vector4>(waterTiles.Count * 12);
        var normals = new List<Vector3>(waterTiles.Count * 12);
        var triangles = new List<int>(waterTiles.Count * 24);

        // Chunk transform places the mesh; vertices are in chunk-local space.
        Vector3 chunkWorldPos = chunk.transform.position;

        // Cache per-tile top vertex base index + water height so we can build walls in a second pass.
        var baseVertByTile = new Dictionary<int, int>(waterTiles.Count);
        var waterYByTile = new Dictionary<int, float>(waterTiles.Count);

        int AddVert(Vector3 v, Vector2 uv, Color c, Vector4 freeze)
        {
            int idx = vertices.Count;
            vertices.Add(v);
            uvs.Add(uv);
            colors.Add(c);
            freezeData.Add(freeze);
            normals.Add(Vector3.up); // will be recalculated; placeholder keeps array lengths consistent
            return idx;
        }

        void AddTri(int a, int b, int c)
        {
            triangles.Add(a);
            triangles.Add(b);
            triangles.Add(c);
        }

        foreach (int tileIdx in waterTiles)
        {
            var td = planetGenerator.data[tileIdx];
            Vector3 tileCenter = grid.tileCenters[tileIdx];

            float waterWorldY = GetTileWaterSurfaceY(tileIdx, td);

            // Convert to chunk-local
            Vector3 localCenter = new Vector3(
                tileCenter.x - chunkWorldPos.x,
                waterWorldY - chunkWorldPos.y,
                tileCenter.z - chunkWorldPos.z
            );

            // Encode flow into vertex color
            // Encode flow into vertex color. Still water uses a tint hint so lava lakes
            // and demonic oceans can render differently without a separate water system.
            Color flowColor;
            if (td.waterType == TileWaterType.River)
            {
                flowColor = new Color(
                    td.riverFlowDirXZ.x * 0.5f + 0.5f,
                    td.riverFlowDirXZ.y * 0.5f + 0.5f,
                    0f,
                    1f
                );
            }
            else if (td.biome == Biome.Lava)
            {
                flowColor = new Color(0.92f, 0.24f, 0.04f, 2f / 3f);
            }
            else if (td.waterType == TileWaterType.Ocean && planetGenerator != null && planetGenerator.mapType == MapType.Demonic)
            {
                flowColor = new Color(0.38f, 0.43f, 0.47f, 1f / 3f);
            }
            else
            {
                flowColor = td.waterType == TileWaterType.Ocean
                    ? new Color(0.10f, 0.40f, 0.72f, 1f / 3f)
                    : new Color(0.20f, 0.56f, 0.86f, 2f / 3f);
            }

            int baseVert = vertices.Count;
            baseVertByTile[tileIdx] = baseVert;
            waterYByTile[tileIdx] = waterWorldY;
            Vector4 tileFreezeData = GetWaterFreezeVertexData(td, tileIdx);

            // Center vertex
            AddVert(localCenter, new Vector2(0.5f, 0.5f), flowColor, tileFreezeData);

            // 6 corner vertices
            for (int k = 0; k < 6; k++)
            {
                AddVert(
                    localCenter + new Vector3(s * HexCornerCos[k], 0f, s * HexCornerSin[k]),
                    new Vector2(HexCornerCos[k] * 0.5f + 0.5f, HexCornerSin[k] * 0.5f + 0.5f),
                    flowColor,
                    tileFreezeData
                );
            }

            // 6 triangles (fan from center) — clockwise winding so faces point UP (toward camera)
            for (int k = 0; k < 6; k++)
            {
                AddTri(
                    baseVert,                    // center
                    baseVert + 1 + (k + 1) % 6,  // corner k+1
                    baseVert + 1 + k             // corner k
                );
            }
        }

        // Optional: build vertical side walls for a voxel-like filled look.
        if (enableWaterVolumeColumns)
        {
            float depth = Mathf.Max(0.01f, waterVolumeDepth);

            foreach (int tileIdx in waterTiles)
            {
                var td = planetGenerator.data[tileIdx];
                if (!waterVolumeIncludeOcean && td.waterType == TileWaterType.Ocean) continue;

                float waterWorldY = waterYByTile[tileIdx];
                int baseVert = baseVertByTile[tileIdx];
                var neighbors = grid.neighbors[tileIdx];

                for (int edge = 0; edge < 6; edge++)
                {
                    int nbrIdx = -1;
                    if (neighbors != null && edge < neighbors.Count) nbrIdx = neighbors[edge];

                    bool nbrIsWater = false;
                    float nbrWaterY = waterWorldY;

                    if (nbrIdx >= 0 && nbrIdx < grid.TileCount && planetGenerator.data.TryGetValue(nbrIdx, out var nbrTd))
                    {
                        nbrIsWater = nbrTd.waterType != TileWaterType.None;
                        if (nbrIsWater)
                            nbrWaterY = GetTileWaterSurfaceY(nbrIdx, nbrTd);
                    }

                    // Build wall if bordering land/empty, or if neighbor water is significantly lower (step).
                    bool needWall = !nbrIsWater || (nbrWaterY < waterWorldY - waterVolumeStepEpsilon);
                    if (!needWall) continue;

                    float bottomWorldY = nbrIsWater ? nbrWaterY : (waterWorldY - depth);

                    // Edge endpoints are corner edge and (edge+1)%6.
                    int topA = baseVert + 1 + edge;
                    int topB = baseVert + 1 + ((edge + 1) % 6);

                    Vector3 vTopA = vertices[topA];
                    Vector3 vTopB = vertices[topB];

                    // Bottom verts (same XZ as top; lower Y)
                    Vector3 vBotA = new Vector3(vTopA.x, bottomWorldY - chunkWorldPos.y, vTopA.z);
                    Vector3 vBotB = new Vector3(vTopB.x, bottomWorldY - chunkWorldPos.y, vTopB.z);

                    Color c = colors[topA];
                    Vector4 freeze = freezeData[topA];
                    int botA = AddVert(vBotA, new Vector2(0f, 0f), c, freeze);
                    int botB = AddVert(vBotB, new Vector2(1f, 0f), c, freeze);

                    // Two triangles for the quad. Winding isn't critical with Cull Off, but keep consistent.
                    AddTri(topA, topB, botB);
                    AddTri(topA, botB, botA);
                }
            }
        }

        // Build mesh
        var waterMesh = new Mesh();
        waterMesh.name = $"Water_{chunk.ChunkX}_{chunk.ChunkZ}";
        waterMesh.SetVertices(vertices);
        waterMesh.SetUVs(0, uvs);
        waterMesh.SetUVs(1, freezeData);
        waterMesh.SetUVs(2, new Vector2[vertices.Count]);
        waterMesh.SetColors(colors);
        // We'll recalc normals after triangles to ensure correctness even under mirrored parents
        // (and because volume walls need proper normals).
        // If this chunk's parent transform has a negative scale (mirroring),
        // reverse triangle winding so faces remain front-facing after transform.
        var triArr = triangles.ToArray();
        float det = chunk.transform.lossyScale.x * chunk.transform.lossyScale.y * chunk.transform.lossyScale.z;
        if (det < 0f)
        {
            for (int i = 0; i < triArr.Length; i += 3)
            {
                int tmp = triArr[i + 1];
                triArr[i + 1] = triArr[i + 2];
                triArr[i + 2] = tmp;
            }
        }

        waterMesh.SetTriangles(triArr, 0);
        waterMesh.RecalculateNormals();
        waterMesh.RecalculateBounds();

        // Expand bounds vertically for safety
        var b = waterMesh.bounds;
        b.Expand(new Vector3(0f, 10f, 0f));
        waterMesh.bounds = b;

        // Create child GameObject
        GameObject waterObj = new GameObject("Water");
        waterObj.transform.SetParent(chunk.transform, false);
        waterObj.transform.localPosition = Vector3.zero;
        waterObj.transform.localRotation = Quaternion.identity;
        waterObj.transform.localScale = Vector3.one;
        waterObj.layer = chunk.gameObject.layer;

        var mf = waterObj.AddComponent<MeshFilter>();
        mf.sharedMesh = waterMesh;

        var mr = waterObj.AddComponent<MeshRenderer>();
        mr.sharedMaterial = waterMaterial;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.allowOcclusionWhenDynamic = false;
        mr.enabled = currentViewLayer == GameManager.PlanetLayerType.Surface;
    }

    /// <summary>
    /// Build water and foam meshes for ALL chunks (batched).
    /// Called once during BuildChunks after terrain is ready.
    /// </summary>
    private System.Collections.IEnumerator BuildAllWaterMeshesCoroutine()
    {
        if (chunks == null || planetGenerator == null) yield break;

        // Pre-build: count water tiles by type (helps diagnose mismatches)
        int lakeTiles = 0, riverTiles = 0, oceanTiles = 0, totalWater = 0;
        if (planetGenerator.data != null)
        {
            foreach (var kvp in planetGenerator.data)
            {
                var wt = kvp.Value.waterType;
                if (wt == TileWaterType.None) continue;
                totalWater++;
                if (wt == TileWaterType.Lake) lakeTiles++;
                else if (wt == TileWaterType.River) riverTiles++;
                else if (wt == TileWaterType.Ocean) oceanTiles++;
            }
        }


        int batchSize = Mathf.Max(1, chunksPerBatch);
        int count = 0;
        for (int x = 0; x < chunksX; x++)
        {
            for (int z = 0; z < chunksZ; z++)
            {
                if (chunks[x, z] != null)
                {
                    BuildWaterMeshForChunk(chunks[x, z], out int lakes, out int rivers, out int oceans);
                    if (debugWaterVerbose && (lakes + rivers + oceans) > 0)
                        Debug.Log($"[HexMapChunkManager][WaterDiag] Chunk({x},{z}) per-tile mesh: lakes={lakes}, rivers={rivers}, oceans={oceans}");
                    if (MapWork.Pause(ref count, batchSize)) yield return null;
                }
            }
        }



        // Diagnostic: detect coast/seas/ocean tiles missing waterType (common cause of missing coast water)
        if (ShouldRunDiagnostics() && planetGenerator != null && planetGenerator.data != null)
        {
            int coastBiome = 0, coastMissingWaterType = 0;
            foreach (var kvp in planetGenerator.data)
            {
                var td = kvp.Value;
                if (td.biome == Biome.Coast)
                {
                    coastBiome++;
                    if (td.waterType == TileWaterType.None) coastMissingWaterType++;
                }
            }
            if (coastMissingWaterType > 0)
            {
                Debug.LogWarning($"[HexMapChunkManager][WaterDiag] Coast tiles missing waterType: {coastMissingWaterType}/{coastBiome}. These will not get coast water meshes.");
            }
        }
    }


    // =====================================================================================
    //  Continuous River Surface Mesh (SDF + Marching Squares) — batched coroutine
    // =====================================================================================
    /// <summary>One grid sample of the unified water field. The water covers the area where field is at or below zero.</summary>
    private struct WaterFieldPoint
    {
        public float field;
        public float waterY;
        /// <summary>Distance to the visible shoreline in hex radii, the measure all water is shaded by.</summary>
        public float shoreDistance;
        public float mouthFade;
        public Vector2 flow;
        public int tileIndex;
        public TileWaterType type;
    }

    private const float OutsideWaterField = 1000f;

    /// <summary>
    /// Water type of every tile that shows liquid water in the unified mesh, plus which tiles
    /// have such water on or beside them.
    /// </summary>
    private void CollectUnifiedWater(out TileWaterType[] visibleWater, out bool[] nearWater)
    {
        visibleWater = new TileWaterType[grid.TileCount];
        nearWater = new bool[grid.TileCount];
        for (int i = 0; i < grid.TileCount; i++)
        {
            if (!TryGetTile(i, out HexTileData tile) || ShouldHideLiquidWater(tile)) continue;
            if (tile.waterType == TileWaterType.None ||
                (tile.waterType == TileWaterType.Lake && !continuousWaterIncludesLakes) ||
                (tile.waterType == TileWaterType.Ocean && !continuousWaterIncludesOcean)) continue;
            visibleWater[i] = tile.waterType;
            nearWater[i] = true;
            foreach (int neighbor in grid.neighbors[i]) nearWater[neighbor] = true;
        }
    }

    /// <summary>Distance from the centerline at which the carved bank rises through the water surface.</summary>
    private float GetRiverWaterlineRadius(float waterY)
    {
        float bankY = (planetGenerator != null ? planetGenerator.SeaLevelWorldY : 0f) + Style.flatHeightAboveSea;
        float depth = UsesGeographicalElevation ? 0.25f : Mathf.Max(0f, bankY - waterY);
        float submerged = Mathf.Clamp01(depth / Mathf.Max(0.001f, Mathf.Max(riverChannelCarveDepth, depth + 0.08f)));
        // Inverse of the smoothstep that shapes the bank in SampleRiverCarve.
        float along = 0.5f - Mathf.Sin(Mathf.Asin(1f - 2f * (1f - submerged)) / 3f);
        return RiverChannelRadius * Mathf.Lerp(1f - riverBankSoftness, 1f, along);
    }

    /// <summary>
    /// Rivers follow the same centerlines as the carved channel. Their mesh reaches the outer edge of
    /// the channel, so the bank itself cuts the visible waterline. Lakes and seas fill whole hexes.
    /// </summary>
    private WaterFieldPoint SampleWaterField(float worldX, float worldZ, float riverRadius, TileWaterType[] visibleWater, bool[] nearWater)
    {
        var result = new WaterFieldPoint { field = OutsideWaterField, tileIndex = -1 };
        int tileIndex = grid.GetTileAtPosition(new Vector3(worldX, 0f, worldZ));
        if (tileIndex < 0 || !nearWater[tileIndex]) return result;

        Vector3 center = grid.tileCenters[tileIndex];
        var local = new Vector2(WrapLocalX(worldX - center.x), worldZ - center.z);
        if (RiverCourses.TrySample(tileIndex, local, out RiverCourseMap.Sample river) && visibleWater[river.riverTile] == TileWaterType.River)
        {
            float across = river.distance / riverRadius;
            result.field = river.distance - riverRadius;
            result.waterY = river.waterY;
            // Small rivers are shallow and clear, great ones deep.
            float waterline = GetRiverWaterlineRadius(river.waterY), scale = grid.GetLookupData().s;
            result.shoreDistance = Mathf.Max(0f, waterline - river.distance) * river.width / scale;
            // No foam across the mouth of a brook.
            if (RiverCourses.TrySampleBrook(tileIndex, local, out RiverCourseMap.Sample brook))
                result.shoreDistance = Mathf.Max(result.shoreDistance, (waterline - brook.distance) * brook.width / scale);
            result.flow = river.flow;
            result.tileIndex = river.riverTile;
            result.type = TileWaterType.River;
            // Nothing hides the edge of the mesh once it has left the banks, so it fades out instead.
            if (TryGetTile(tileIndex, out HexTileData ground) && ground.waterType == TileWaterType.Ocean)
                result.mouthFade = Mathf.Max(river.mouthFade, SmoothStep(0.5f, 1f, across));
        }

        // Signed distance to the boundary of the still-water hexes, which is exact inside this tile.
        float apothem = grid.GetLookupData().s * 0.8660254f;
        TileWaterType ownType = visibleWater[tileIndex] == TileWaterType.River ? TileWaterType.None : visibleWater[tileIndex];
        float boundary = apothem, shore = apothem;
        int stillTile = ownType != TileWaterType.None ? tileIndex : -1;
        int shoreBank = ownType == TileWaterType.None ? tileIndex : -1;
        float bankDistance = apothem;
        foreach (int neighbor in grid.neighbors[tileIndex])
        {
            Vector3 neighborCenter = grid.tileCenters[neighbor];
            var outward = new Vector2(WrapLocalX(neighborCenter.x - center.x), neighborCenter.z - center.z).normalized;
            float edgeDistance = apothem - Vector2.Dot(local, outward);
            TileWaterType type = visibleWater[neighbor];
            bool isStill = type == TileWaterType.Lake || type == TileWaterType.Ocean;
            if (ownType != TileWaterType.None)
            {
                if (type != ownType) boundary = Mathf.Min(boundary, edgeDistance);
                if (edgeDistance < bankDistance && TryGetTile(neighbor,out var beside) && beside.isLand && !IsStillWater(beside))
                {
                    shoreBank = neighbor;
                    bankDistance = edgeDistance;
                    shore = edgeDistance;
                }
            }
            else if (isStill && (stillTile < 0 || edgeDistance < boundary))
            {
                boundary = edgeDistance;
                stillTile = neighbor;
            }
        }
        if (stillTile < 0) return result;

        // Tuck the edge slightly under the surrounding land so no gap shows along the shore.
        float overlap = grid.GetLookupData().s * 0.12f;
        float stillField = (ownType != TileWaterType.None ? -boundary : boundary) - overlap;
        if (_activeStyle && boundary < apothem * 0.65f && TryGetTile(shoreBank, out var bank) &&
            !HexEdgeTraversal.HasCliffBetween(grid,planetGenerator.data,shoreBank,stillTile))
        {
            // Lakes end on the same waterline the terrain is shaped to, corners included.
            if (Shoreline != null && Shoreline.TrySample(tileIndex, local.x, local.y, out var line) && line.Influence > 0f)
            {
                stillField = Mathf.Lerp(stillField, line.distance * grid.GetLookupData().s - overlap, line.Influence);
                shore = Mathf.Max(0f, Mathf.Lerp(shore, -line.distance * grid.GetLookupData().s, line.Influence));
            }
        }
        if (stillField >= result.field)
        {
            // Where a river meets a lake, take on the lake's depth so no pale rim outlines the mouth.
            if (ownType == TileWaterType.Lake) result.shoreDistance = Mathf.Max(result.shoreDistance, shore / grid.GetLookupData().s);
            return result;
        }
        return new WaterFieldPoint
        {
            field = stillField,
            waterY = GetTileWaterSurfaceY(stillTile, planetGenerator.data[stillTile]),
            shoreDistance = ownType != TileWaterType.None ? shore / grid.GetLookupData().s : 0f,
            tileIndex = stillTile,
            type = visibleWater[stillTile]
        };
    }

    private System.Collections.IEnumerator BuildContinuousRiverSurfaceMeshCoroutine()
    {
        if (!enableContinuousRiverSurface) { DestroyRiverSurface(); if (debugWaterVerbose) Debug.Log("[HexMapChunkManager][SDF] Skipped: enableContinuousRiverSurface=false"); yield break; }
        if (planetGenerator == null || planetGenerator.data == null || grid == null || !grid.IsBuilt) { DestroyRiverSurface(); Debug.LogWarning("[HexMapChunkManager][SDF] Skipped: missing planetGenerator, grid, or grid not built"); yield break; }
        if (waterMaterial == null) { DestroyRiverSurface(); Debug.LogWarning("[HexMapChunkManager][SDF] Skipped: missing waterMaterial"); yield break; }

        int wCells = Mathf.Clamp(riverSdfWidth, 64, 4096);
        int hCells = Mathf.Clamp(riverSdfHeight, 32, 4096);
        int wPts = wCells + 1;
        int hPts = hCells + 1;

        // Use actual grid extents (world space) instead of assuming the map is centered at origin.
        // This prevents the unified mesh from collapsing into a strip when the grid/manager is offset.
        float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
        float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
        for (int i = 0; i < grid.TileCount; i++)
        {
            Vector3 c = grid.tileCenters[i];
            if (c.x < minX) minX = c.x;
            if (c.x > maxX) maxX = c.x;
            if (c.z < minZ) minZ = c.z;
            if (c.z > maxZ) maxZ = c.z;
        }

        float hexSize = ComputeHexSize();
        minX -= hexSize * 0.8660254f; maxX += hexSize * 0.8660254f;
        minZ -= hexSize; maxZ += hexSize;
        // A wrapped map is covered exactly once, otherwise water would be drawn twice along the seam.
        float worldW = enableWrap ? grid.HorizontalPeriod : Mathf.Max(0.001f, maxX - minX);
        float worldH = Mathf.Max(0.001f, maxZ - minZ);
        Vector3 mgrPos = transform.position;

        float dx = worldW / wCells;
        float dz = worldH / hCells;
        // Never narrower than the grid can represent.
        float riverRadius = Mathf.Max(RiverChannelRadius, Mathf.Max(dx, dz) * 0.75f);

        CollectUnifiedWater(out TileWaterType[] visibleWater, out bool[] nearWater);

        const int rowsPerBatch = 32;
        var points = ArrayPoolUtils.Rent<WaterFieldPoint>(wPts * hPts, false);
        int riverPoints = 0, lakePoints = 0, oceanPoints = 0, rows = 0;
        for (int y = 0; y < hPts; y++)
        {
            if (y > 0 && MapWork.Pause(ref rows, rowsPerBatch)) yield return null;
            for (int x = 0; x < wPts; x++)
            {
                WaterFieldPoint point = SampleWaterField(minX + x * dx, minZ + y * dz, riverRadius, visibleWater, nearWater);
                points[y * wPts + x] = point;
                if (point.field > 0f) continue;
                if (point.type == TileWaterType.River) riverPoints++;
                else if (point.type == TileWaterType.Lake) lakePoints++;
                else oceanPoints++;
            }
        }

        if (riverPoints + lakePoints + oceanPoints == 0)
        {
            ArrayPoolUtils.Return(points);
            DestroyRiverSurface();
            if (ShouldRunDiagnostics() || debugWaterVerbose)
                Debug.Log("[HexMapChunkManager][SDF] No visible inland water; unified water mesh not built.");
            yield break;
        }

        // --- Marching squares filled mesh for the inside region (field <= 0) ---
        var verts = new System.Collections.Generic.List<Vector3>(65536);
        var cols = new System.Collections.Generic.List<Color>(65536);
        var freezeVerts = new System.Collections.Generic.List<Vector4>(65536);
        var fadeVerts = new System.Collections.Generic.List<Vector2>(65536);
        var norms = new System.Collections.Generic.List<Vector3>(65536);
        var tris = new System.Collections.Generic.List<int>(131072);

        int[] cornerVert = ArrayPoolUtils.RentInt(wPts * hPts);
        for (int i = 0; i < wPts * hPts; i++) cornerVert[i] = -1;

        int[] horizEdge = ArrayPoolUtils.RentInt(wCells * (hCells + 1));        // edge between (x,y) and (x+1,y)
        int[] vertEdge = ArrayPoolUtils.RentInt((wCells + 1) * hCells);         // edge between (x,y) and (x,y+1)
        for (int i = 0; i < wCells * (hCells + 1); i++) horizEdge[i] = -1;
        for (int i = 0; i < (wCells + 1) * hCells; i++) vertEdge[i] = -1;

        float FAt(int ix, int iy) => points[iy * wPts + ix].field;

        // Alpha encodes the water type: 1/3 ocean, 2/3 lake, 1 river.
        Color GetWaterColor(WaterFieldPoint point)
        {
            if (point.type == TileWaterType.River)
                return new Color(point.flow.x * 0.5f + 0.5f, point.flow.y * 0.5f + 0.5f, 0f, 1f);
            if (point.type == TileWaterType.Lake)
                return planetGenerator.data[point.tileIndex].biome == Biome.Lava
                    ? new Color(0.92f, 0.24f, 0.04f, 2f / 3f)
                    : new Color(0.20f, 0.56f, 0.86f, 2f / 3f);
            return planetGenerator.mapType == MapType.Demonic
                ? new Color(0.38f, 0.43f, 0.47f, 1f / 3f)
                : new Color(0.10f, 0.40f, 0.72f, 1f / 3f);
        }

        int AddWaterVertex(WaterFieldPoint point, float wx, float wz)
        {
            Vector4 freeze = point.type == TileWaterType.Ocean
                ? Vector4.zero
                : GetWaterFreezeVertexData(planetGenerator.data[point.tileIndex], point.tileIndex);
            freeze.w = point.shoreDistance;
            verts.Add(new Vector3(wx - mgrPos.x, point.waterY - mgrPos.y, wz - mgrPos.z));
            cols.Add(GetWaterColor(point));
            freezeVerts.Add(freeze);
            fadeVerts.Add(new Vector2(point.mouthFade, 0f));
            norms.Add(Vector3.up);
            return verts.Count - 1;
        }

        int GetCorner(int x, int y)
        {
            int idx = y * wPts + x;
            if (cornerVert[idx] < 0)
                cornerVert[idx] = AddWaterVertex(points[idx], minX + x * dx, minZ + y * dz);
            return cornerVert[idx];
        }

        // Boundary vertex between two grid points, exactly one of which is inside the water.
        int AddBoundaryVertex(int x0, int y0, int x1, int y1)
        {
            WaterFieldPoint a = points[y0 * wPts + x0], b = points[y1 * wPts + x1];
            float t = Mathf.Clamp01(a.field / (a.field - b.field));
            bool aInside = a.field <= 0f;
            WaterFieldPoint point = aInside ? a : b;
            WaterFieldPoint outside = aInside ? b : a;
            if (outside.tileIndex >= 0 && outside.type == point.type)
            {
                point.waterY = Mathf.Lerp(a.waterY, b.waterY, t);
                point.shoreDistance = Mathf.Lerp(a.shoreDistance, b.shoreDistance, t);
                point.mouthFade = Mathf.Lerp(a.mouthFade, b.mouthFade, t);
            }
            return AddWaterVertex(point, minX + Mathf.Lerp(x0, x1, t) * dx, minZ + Mathf.Lerp(y0, y1, t) * dz);
        }

        int GetHoriz(int x, int y) // between (x,y) and (x+1,y), x in [0..wCells-1], y in [0..hCells]
        {
            int ei = y * wCells + x;
            if (horizEdge[ei] < 0) horizEdge[ei] = AddBoundaryVertex(x, y, x + 1, y);
            return horizEdge[ei];
        }

        int GetVert(int x, int y) // between (x,y) and (x,y+1), x in [0..wCells], y in [0..hCells-1]
        {
            int ei = y * (wCells + 1) + x;
            if (vertEdge[ei] < 0) vertEdge[ei] = AddBoundaryVertex(x, y, x, y + 1);
            return vertEdge[ei];
        }

        void AddTri(int a, int b, int c3)
        {
            tris.Add(a);
            tris.Add(b);
            tris.Add(c3);
        }

        void AddPoly(params int[] poly)
        {
            if (poly == null || poly.Length < 3) return;
            int a = poly[0];
            for (int i = 1; i < poly.Length - 1; i++)
            {
                AddTri(a, poly[i], poly[i + 1]);
            }
        }

        // Only needed for ambiguous cases (5/10) to avoid concave fan triangles.
        int GetCenter(int x, int y)
        {
            float wx = minX + (x + 0.5f) * dx, wz = minZ + (y + 0.5f) * dz;
            WaterFieldPoint point = SampleWaterField(wx, wz, riverRadius, visibleWater, nearWater);
            if (point.tileIndex < 0)
            {
                WaterFieldPoint corner = points[y * wPts + x];
                point = corner.field <= 0f ? corner : points[y * wPts + x + 1];
            }
            return AddWaterVertex(point, wx, wz);
        }
        for (int y = 0; y < hCells; y++)
        {
            if (y > 0 && MapWork.Pause(ref rows, rowsPerBatch))
                yield return null; // Batch marching squares to avoid frame freeze

            for (int x = 0; x < wCells; x++)
            {
                // Corners: BL, BR, TR, TL
                float fBL = FAt(x, y);
                float fBR = FAt(x + 1, y);
                float fTR = FAt(x + 1, y + 1);
                float fTL = FAt(x, y + 1);

                bool inBL = fBL <= 0f;
                bool inBR = fBR <= 0f;
                bool inTR = fTR <= 0f;
                bool inTL = fTL <= 0f;

                int c = (inBL ? 1 : 0) | (inBR ? 2 : 0) | (inTR ? 4 : 0) | (inTL ? 8 : 0);
                if (c == 0) continue;

                int vBL = -1, vBR = -1, vTR = -1, vTL = -1;
                if (inBL) vBL = GetCorner(x, y);
                if (inBR) vBR = GetCorner(x + 1, y);
                if (inTR) vTR = GetCorner(x + 1, y + 1);
                if (inTL) vTL = GetCorner(x, y + 1);

                int eB = -1, eR = -1, eT = -1, eL = -1;
                if (inBL != inBR) eB = GetHoriz(x, y);
                if (inBR != inTR) eR = GetVert(x + 1, y);
                if (inTL != inTR) eT = GetHoriz(x, y + 1);
                if (inBL != inTL) eL = GetVert(x, y);

                // Saddle disambiguation (cases 5 and 10)
                bool centerInside = false;
                if (c == 5 || c == 10)
                {
                    float fC = (fBL + fBR + fTR + fTL) * 0.25f;
                    centerInside = fC <= 0f;
                }

                switch (c)
                {
                    case 1:  AddPoly(vBL, eB, eL); break;
                    case 2:  AddPoly(vBR, eR, eB); break;
                    case 3:  AddPoly(vBL, vBR, eR, eL); break;
                    case 4:  AddPoly(vTR, eT, eR); break;
                    case 5:
                        if (centerInside)
                        {
                            // Fill the connected hourglass using a center vertex to avoid concave fan triangles.
                            int vC = GetCenter(x, y);
                            AddTri(vBL, eB, vC);
                            AddTri(vBL, vC, eL);
                            AddTri(vC, eB, eR);
                            AddTri(vC, eR, vTR);
                            AddTri(vC, vTR, eT);
                            AddTri(vC, eT, eL);
                        }
                        else { AddPoly(vBL, eB, eL); AddPoly(vTR, eT, eR); }
                        break;
                    case 6:  AddPoly(vBR, vTR, eT, eB); break;
                    case 7:  AddPoly(vBL, vBR, vTR, eT, eL); break;
                    case 8:  AddPoly(vTL, eL, eT); break;
                    case 9:  AddPoly(vBL, eB, eT, vTL); break;
                    case 10:
                        if (centerInside)
                        {
                            int vC = GetCenter(x, y);
                            AddTri(vBR, eR, vC);
                            AddTri(vBR, vC, eB);
                            AddTri(vC, eR, eT);
                            AddTri(vC, eT, vTL);
                            AddTri(vC, vTL, eL);
                            AddTri(vC, eL, eB);
                        }
                        else { AddPoly(vBR, eR, eB); AddPoly(vTL, eL, eT); }
                        break;
                    case 11: AddPoly(vBL, vBR, eR, eT, vTL); break;
                    case 12: AddPoly(vTL, vTR, eR, eL); break;
                    case 13: AddPoly(vBL, eB, eR, vTR, vTL); break;
                    case 14: AddPoly(vBR, vTR, vTL, eL, eB); break;
                    case 15: AddPoly(GetCorner(x, y), GetCorner(x + 1, y), GetCorner(x + 1, y + 1), GetCorner(x, y + 1)); break;
                }
            }
        }

        ArrayPoolUtils.Return(points);
        ArrayPoolUtils.ReturnInt(cornerVert);
        ArrayPoolUtils.ReturnInt(horizEdge);
        ArrayPoolUtils.ReturnInt(vertEdge);

        if (tris.Count < 3)
        {
            DestroyRiverSurface();
            Debug.LogWarning($"[HexMapChunkManager][SDF] Marching squares produced no triangles; unified water mesh not built. riverRadius={riverRadius:F3}, cells={wCells}x{hCells}, points: river={riverPoints}, lake={lakePoints}, ocean={oceanPoints}");
            yield break;
        }

        yield return null;

        if (!extrudeInlandWaterToVolume)
        {
            AddBrooks(verts, cols, freezeVerts, fadeVerts, norms, tris, mgrPos, visibleWater, riverRadius);
            AddCliffSpray(verts, cols, freezeVerts, fadeVerts, norms, tris, mgrPos);
        }

        // Optionally extrude the top surface into a closed 3D volume (walls + bottom).
        if (extrudeInlandWaterToVolume)
        {
            float depth = Mathf.Max(0.01f, inlandWaterVolumeDepth);

            int nTop = verts.Count;
            var v2 = new System.Collections.Generic.List<Vector3>(nTop * 2);
            var c2 = new System.Collections.Generic.List<Color>(nTop * 2);
            var f2 = new System.Collections.Generic.List<Vector4>(nTop * 2);
            var t2 = new System.Collections.Generic.List<int>(tris.Count * 2 + 65536);

            v2.AddRange(verts);
            c2.AddRange(cols);
            f2.AddRange(freezeVerts);
            fadeVerts.AddRange(fadeVerts.GetRange(0, nTop));

            for (int i = 0; i < nTop; i++)
            {
                Vector3 p = verts[i];
                v2.Add(new Vector3(p.x, p.y - depth, p.z));
                c2.Add(cols[i]);
                f2.Add(freezeVerts[i]);
            }

            // Top faces
            t2.AddRange(tris);

            // Bottom faces (reverse winding)
            for (int i = 0; i < tris.Count; i += 3)
            {
                int a = tris[i] + nTop;
                int b = tris[i + 1] + nTop;
                int c = tris[i + 2] + nTop;
                t2.Add(a);
                t2.Add(c);
                t2.Add(b);
            }

            // Boundary edges -> side walls
            ulong Key(int a, int b)
            {
                uint aa = (uint)Mathf.Min(a, b);
                uint bb = (uint)Mathf.Max(a, b);
                return ((ulong)aa << 32) | (ulong)bb;
            }

            var edgeCount = new System.Collections.Generic.Dictionary<ulong, int>(tris.Count);
            var edgeDir = new System.Collections.Generic.Dictionary<ulong, Vector2Int>(tris.Count);

            void AccEdge(int a, int b)
            {
                ulong k = Key(a, b);
                if (edgeCount.TryGetValue(k, out int cnt)) edgeCount[k] = cnt + 1;
                else edgeCount[k] = 1;
                if (!edgeDir.ContainsKey(k)) edgeDir[k] = new Vector2Int(a, b); // keep one direction for wall build
            }

            for (int i = 0; i < tris.Count; i += 3)
            {
                int a = tris[i];
                int b = tris[i + 1];
                int c = tris[i + 2];
                AccEdge(a, b);
                AccEdge(b, c);
                AccEdge(c, a);
            }

            foreach (var kvp in edgeCount)
            {
                if (kvp.Value != 1) continue; // interior edge
                Vector2Int e = edgeDir[kvp.Key];
                int a = e.x;
                int b = e.y;
                int a2 = a + nTop;
                int b2 = b + nTop;

                // Quad as two triangles. Cull is off on the water shader, so exact winding isn't critical,
                // but we keep a consistent ordering for normal calculation.
                t2.Add(a);
                t2.Add(b);
                t2.Add(b2);
                t2.Add(a);
                t2.Add(b2);
                t2.Add(a2);
            }

            verts = v2;
            cols = c2;
            freezeVerts = f2;
            tris = t2;
            norms = null; // we'll recalc for volume
        }

        EnsureRiverSurfaceObject();
        if (_riverSurfaceMesh == null) _riverSurfaceMesh = new Mesh();
        _riverSurfaceMesh.Clear();
        _riverSurfaceMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32; // SDF grid can exceed 65k verts
        _riverSurfaceMesh.name = extrudeInlandWaterToVolume ? "UnifiedWaterVolume" : "UnifiedWaterSurface";
        _riverSurfaceMesh.SetVertices(verts);
        _riverSurfaceMesh.SetColors(cols);
        _riverSurfaceMesh.SetUVs(1, freezeVerts);
        _riverSurfaceMesh.SetUVs(2, fadeVerts);
        _riverSurfaceMesh.SetTriangles(tris, 0);
        if (norms != null && norms.Count == verts.Count) _riverSurfaceMesh.SetNormals(norms);
        else _riverSurfaceMesh.RecalculateNormals();
        _riverSurfaceMesh.RecalculateBounds();

        var mf = _riverSurfaceObj.GetComponent<MeshFilter>();
        mf.sharedMesh = _riverSurfaceMesh;

        if (ShouldRunDiagnostics() || debugWaterVerbose)
            Debug.Log($"[WaterBuild] OceanMode={(enableOceanPlane ? "Plane" : (continuousWaterIncludesOcean ? "SDF" : "Tile"))} InlandMode=SDF InlandVerts={verts.Count} InlandTris={tris.Count / 3} RiverPoints={riverPoints} LakePoints={lakePoints} OceanPoints={oceanPoints} extruded={extrudeInlandWaterToVolume} cells={wCells}x{hCells}");

        // Ensure ghosts are updated immediately after rebuild.
        if (enableWrap)
            UpdateGlobalWaterGhostPositions(_riverSurfaceObj.transform.localPosition.x);
        ApplyWaterProperties();

        ApplyViewLayer(currentViewLayer);
    }

    private void EnsureRiverSurfaceObject()
    {
        string objName = extrudeInlandWaterToVolume ? "UnifiedWaterVolume" : "UnifiedWaterSurface";

        if (_riverSurfaceObj == null)
        {
            _riverSurfaceObj = new GameObject(objName);
            _riverSurfaceObj.transform.SetParent(transform, false);
            _riverSurfaceObj.transform.localPosition = Vector3.zero;
            _riverSurfaceObj.transform.localRotation = Quaternion.identity;
            _riverSurfaceObj.transform.localScale = Vector3.one;
            _riverSurfaceObj.layer = gameObject.layer;

            var mf = _riverSurfaceObj.AddComponent<MeshFilter>();
            var mr = _riverSurfaceObj.AddComponent<MeshRenderer>();
            mr.sharedMaterial = waterMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.allowOcclusionWhenDynamic = false;
            // Both surfaces are transparent and overlap in every channel, so fix their order.
            mr.rendererPriority = 1;
            mr.enabled = currentViewLayer == GameManager.PlanetLayerType.Surface;
        }
        else
        {
            if (_riverSurfaceObj.name != objName) _riverSurfaceObj.name = objName;
            var mr = _riverSurfaceObj.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.sharedMaterial = waterMaterial;
                mr.enabled = currentViewLayer == GameManager.PlanetLayerType.Surface;
            }
        }
    }

    private void DestroyRiverSurface()
    {
        if (_riverSurfaceObj != null)
        {
            DestroyImmediate(_riverSurfaceObj);
            _riverSurfaceObj = null;
        }
        if (_riverSurfaceGhostL != null) { DestroyImmediate(_riverSurfaceGhostL); _riverSurfaceGhostL = null; }
        if (_riverSurfaceGhostR != null) { DestroyImmediate(_riverSurfaceGhostR); _riverSurfaceGhostR = null; }
        if (_riverSurfaceMesh != null)
        {
            DestroyImmediate(_riverSurfaceMesh);
            _riverSurfaceMesh = null;
        }
    }

    // =====================================================================================
    //  Ocean Plane (fast, low-memory, always present)
    // =====================================================================================
    private GameObject _oceanPlaneObj;
    private Mesh _oceanPlaneMesh;
    private GameObject _oceanPlaneGhostL;
    private GameObject _oceanPlaneGhostR;

    private GameObject _riverSurfaceGhostL;
    private GameObject _riverSurfaceGhostR;

    private Texture2D _shoreDistanceTex;
    private Texture2D _landBankDistanceTex;
    private Texture2D _openOceanTex;
    private Texture2D _seaCliffTex;
    private MaterialPropertyBlock _waterProperties;
    private static readonly int ShoreDistanceTexId = Shader.PropertyToID("_ShoreDistanceTex");
    private static readonly int ShoreDistanceAreaId = Shader.PropertyToID("_ShoreDistanceArea");
    private static readonly int OpenOceanTexId = Shader.PropertyToID("_OpenOceanTex");
    private static readonly int SeaCliffTexId = Shader.PropertyToID("_SeaCliffTex");
    private static readonly int WaterOceanColorId = Shader.PropertyToID("_OceanColor");
    private static readonly int WaterSunDirectionId = Shader.PropertyToID("_SunDirection");
    private static readonly int WaterShallowColorId = Shader.PropertyToID("_ShallowColor");
    private static readonly int WaterDeepColorId = Shader.PropertyToID("_DeepColor");

    /// <summary>Bakes the coastline distance that colors every sea and lake of this planet.</summary>
    private void BuildShoreDistanceField()
    {
        DestroyShoreDistanceField();
        if (grid == null || !grid.IsBuilt || planetGenerator == null || planetGenerator.data == null) return;

        int width = Mathf.Clamp(grid.Width * 8, 256, 2048);
        int height = Mathf.Clamp(grid.Height * 7, 128, 2048);
        float seaRiverHalfWidth = GetRiverWaterlineRadius(GetOceanWaterSurfaceY());
        float[] distances = WaterShoreField.Build(grid, planetGenerator.data, RiverCourses, seaRiverHalfWidth, width, height);

        var shores = new byte[width * height];
        var signed = WaterShoreField.BuildLandBank(grid, planetGenerator.data, RiverCourses, GetRiverWaterlineRadius, width, height, shores, _activeStyle, Shoreline);
        for (int i = 0; i < signed.Length; i++)
            if (Mathf.Abs(signed[i]) < 0.5f) distances[i] = Mathf.Max(0f, -signed[i]);
        _shoreDistanceTex = CreateField("WaterShoreDistance", distances, width, height);
        _landBankDistanceTex = CreateField("LandBankDistance", signed, width, height);
        _shoreKinds = new Texture2D(width, height, TextureFormat.R8, false, true)
        {
            name = "Bank environments", filterMode = FilterMode.Point,
            wrapModeU = enableWrap ? TextureWrapMode.Repeat : TextureWrapMode.Clamp, wrapModeV = TextureWrapMode.Clamp
        };
        _shoreKinds.SetPixelData(shores, 0);
        _shoreKinds.Apply(false, true);
        int oceanWidth = Mathf.Max(64, width / 4), oceanHeight = Mathf.Max(32, height / 4);
        _openOceanTex = CreateField("WaterOpenOcean",
            WaterShoreField.BuildOpenOcean(grid, planetGenerator.data, oceanWidth, oceanHeight), oceanWidth, oceanHeight);
        _seaCliffTex = CreateField("WaterSeaCliffs", BuildSeaCliffField(width / 2, height / 2), width / 2, height / 2);
        ApplyWaterProperties();
        ApplyLandBankProperties();

        Texture2D CreateField(string fieldName, float[] values, int fieldWidth, int fieldHeight)
        {
            var texture = new Texture2D(fieldWidth, fieldHeight, TextureFormat.RFloat, false, true)
            {
                name = fieldName,
                filterMode = FilterMode.Bilinear,
                wrapModeU = enableWrap ? TextureWrapMode.Repeat : TextureWrapMode.Clamp,
                wrapModeV = TextureWrapMode.Clamp
            };
            texture.SetPixelData(values, 0);
            texture.Apply(false, true);
            return texture;
        }
    }

    /// <summary>True when a tile stands above the sea in a cliff on this edge.</summary>
    private bool IsSeaCliff(int tile, int edge) =>
        IsCliffTop(tile, edge) && TryGetTile(NeighborAtEdge(tile, edge), out var below) && below.waterType == TileWaterType.Ocean;

    private const float SurfReach = 1.15f; // hex radii from a cliff over which its surf replaces the gentle beach swell

    /// <summary>1 at the foot of every sea cliff, fading to 0 out at sea. Covers the same area as the shore distance.</summary>
    private float[] BuildSeaCliffField(int width, int height)
    {
        var field = new float[width * height];
        if (!_activeStyle) return field;
        HexGridLookupData lookup = grid.GetLookupData();
        float radius = lookup.s, reach = radius * SurfReach;
        float left = lookup.offsetX - radius * 0.8660254f, bottom = lookup.minZCorner;
        float stepX = grid.HorizontalPeriod / width, stepZ = (lookup.maxZCorner - lookup.minZCorner) / height;
        for (int tile = 0; tile < grid.TileCount; tile++)
        {
            if (!TryGetTile(tile, out var data) || data.cliffHigherSideMask == 0) continue;
            for (int edge = 0; edge < 6; edge++)
            {
                if (!IsSeaCliff(tile, edge)) continue;
                Vector3 center = grid.tileCenters[tile];
                var middle = new Vector2(center.x + EdgeNormalX[edge] * radius * 0.8660254f, center.z + EdgeNormalZ[edge] * radius * 0.8660254f);
                var along = new Vector2(-EdgeNormalZ[edge], EdgeNormalX[edge]);
                float span = reach + radius * 0.5f;
                int fromX = Mathf.FloorToInt((middle.x - span - left) / stepX), toX = Mathf.CeilToInt((middle.x + span - left) / stepX);
                int fromY = Mathf.Max(0, Mathf.FloorToInt((middle.y - span - bottom) / stepZ)), toY = Mathf.Min(height - 1, Mathf.CeilToInt((middle.y + span - bottom) / stepZ));
                for (int y = fromY; y <= toY; y++)
                for (int x = fromX; x <= toX; x++)
                {
                    var offset = new Vector2(left + (x + 0.5f) * stepX, bottom + (y + 0.5f) * stepZ) - middle;
                    float side = Mathf.Clamp(Vector2.Dot(offset, along), -radius * 0.5f, radius * 0.5f);
                    float near = 1f - (offset - along * side).magnitude / reach;
                    if (near <= 0f) continue;
                    int index = y * width + (x % width + width) % width;
                    field[index] = Mathf.Max(field[index], near);
                }
            }
        }
        return field;
    }

    /// <summary>Ribbons of water for the brooks, which are too narrow for the grid of the water mesh.</summary>
    private void AddBrooks(System.Collections.Generic.List<Vector3> verts, System.Collections.Generic.List<Color> cols,
        System.Collections.Generic.List<Vector4> data, System.Collections.Generic.List<Vector2> fade,
        System.Collections.Generic.List<Vector3> norms, System.Collections.Generic.List<int> tris, Vector3 origin,
        TileWaterType[] visibleWater, float riverRadius)
    {
        float hexRadius = grid.GetLookupData().s;
        for (int tile = 0; tile < grid.TileCount; tile++)
        {
            if (visibleWater[tile] != TileWaterType.River) continue;
            Vector3 center = grid.tileCenters[tile];
            foreach (RiverCourseMap.Brook brook in RiverCourses.BrooksOf(tile))
            {
                int first = verts.Count, last = brook.points.Length - 1;
                for (int i = 0; i <= last; i++)
                {
                    Vector2 point = brook.points[i], flow = (brook.points[Mathf.Min(last, i + 1)] - brook.points[Mathf.Max(0, i - 1)]).normalized;
                    Vector2 side = new Vector2(-flow.y, flow.x) * (RiverChannelRadius * brook.widths[i]);
                    // It ends where the river takes over, so the two never cover each other.
                    float joined = RiverCourses.TrySample(tile, point, out RiverCourseMap.Sample river)
                        ? 1f - SmoothStep(0.5f, 0.78f, river.distance / riverRadius) : 0f;
                    Vector4 vertex = GetWaterFreezeVertexData(planetGenerator.data[tile], tile);
                    for (int across = -1; across <= 1; across++)
                    {
                        Vector2 at = point + side * across;
                        vertex.w = across == 0 ? GetRiverWaterlineRadius(brook.waterY[i]) * brook.widths[i] / hexRadius : 0f;
                        verts.Add(new Vector3(center.x + at.x - origin.x, brook.waterY[i] - origin.y, center.z + at.y - origin.z));
                        cols.Add(new Color(flow.x * 0.5f + 0.5f, flow.y * 0.5f + 0.5f, 0f, 1f));
                        data.Add(vertex);
                        fade.Add(new Vector2(Mathf.Max(joined, SmoothStep(0.1f, 0.9f, brook.trickle[i])), 0f));
                        norms.Add(Vector3.up);
                    }
                }
                for (int i = 0; i < last; i++)
                    for (int k = 0; k < 2; k++)
                    {
                        int a = first + i * 3 + k, b = a + 3;
                        tris.Add(a); tris.Add(a + 1); tris.Add(b + 1);
                        tris.Add(a); tris.Add(b + 1); tris.Add(b);
                    }
            }
        }
    }

    /// <summary>
    /// Upright strips at the foot of every sea cliff, part of the same mesh as rivers and lakes. The water shader throws
    /// spray up along them whenever a swell breaks. Color alpha 0 marks them.
    /// </summary>
    private void AddCliffSpray(System.Collections.Generic.List<Vector3> verts, System.Collections.Generic.List<Color> cols,
        System.Collections.Generic.List<Vector4> data, System.Collections.Generic.List<Vector2> fade,
        System.Collections.Generic.List<Vector3> norms, System.Collections.Generic.List<int> tris, Vector3 origin)
    {
        if (!_activeStyle) return;
        const int Columns = 8, Rows = 2;
        float radius = _hexRadius * Style.hexTopScale, waterY = GetOceanWaterSurfaceY();
        for (int tile = 0; tile < grid.TileCount; tile++)
        {
            if (!TryGetTile(tile, out var tileData) || tileData.cliffHigherSideMask == 0) continue;
            for (int edge = 0; edge < 6; edge++)
            {
                if (!IsSeaCliff(tile, edge)) continue;
                Vector3 center = grid.tileCenters[tile];
                var outward = new Vector3(EdgeNormalX[edge], 0f, EdgeNormalZ[edge]);
                var along = new Vector3(-EdgeNormalZ[edge], 0f, EdgeNormalX[edge]);
                int first = verts.Count;
                for (int column = 0; column <= Columns; column++)
                {
                    float t = column / (float)Columns;
                    Vector3 foot = center + outward * (radius * 0.8660254f) + along * ((t - 0.5f) * radius) + EdgeDrift(tile, edge, t, 1f);
                    for (int row = 0; row <= Rows; row++)
                    {
                        float up = row / (float)Rows;
                        Vector3 point = foot + outward * (_hexRadius * (0.09f + 0.07f * up));
                        verts.Add(new Vector3(point.x - origin.x, waterY - origin.y, point.z - origin.z));
                        cols.Add(new Color(1f, 1f, 1f, 0f));
                        // x: height in the strip.
                        data.Add(new Vector4(up, 0f, 0f, 0f));
                        fade.Add(Vector2.zero);
                        norms.Add(Vector3.up);
                    }
                }
                for (int column = 0; column < Columns; column++)
                for (int row = 0; row < Rows; row++)
                {
                    int a = first + column * (Rows + 1) + row, b = a + Rows + 1;
                    tris.Add(a); tris.Add(a + 1); tris.Add(b + 1);
                    tris.Add(a); tris.Add(b + 1); tris.Add(b);
                }
            }
        }
    }

    private Texture2D _shoreKinds;
    private void DestroyShoreDistanceField()
    {
        if (_shoreKinds != null) DestroyImmediate(_shoreKinds);
        _shoreKinds = null;
        if (_shoreDistanceTex != null) DestroyImmediate(_shoreDistanceTex);
        if (_landBankDistanceTex != null) DestroyImmediate(_landBankDistanceTex);
        if (_openOceanTex != null) DestroyImmediate(_openOceanTex);
        if (_seaCliffTex != null) DestroyImmediate(_seaCliffTex);
        _shoreDistanceTex = null;
        _landBankDistanceTex = null;
        _openOceanTex = null;
        _seaCliffTex = null;
    }

    private void ApplyLandBankProperties()
    {
        if (sharedMaterial == null) return;
        bool enabled = _landBankDistanceTex != null && Style.profileActive && _activeStyle != null;
        sharedMaterial.SetFloat("_LandBankWidth", enabled ? _activeStyle.shorelineGroundWidth : 0f);
        if (!enabled) return;
        HexGridLookupData lookup = grid.GetLookupData();
        sharedMaterial.SetTexture("_LandBankDistanceTex", _landBankDistanceTex);
        sharedMaterial.SetTexture("_ShoreKinds", _shoreKinds);
        sharedMaterial.SetVector("_LandBankArea", new Vector4(
            lookup.offsetX - lookup.s * 0.8660254f, lookup.minZCorner,
            1f / grid.HorizontalPeriod, 1f / (lookup.maxZCorner - lookup.minZCorner)));
        sharedMaterial.SetColor("_LandBankColor", _activeStyle.shorelineGroundColor);
        sharedMaterial.SetFloat("_LandBankStrength", _activeStyle.shorelineGroundStrength);
        // Coast's surface family contains SeaSand. Use the same texture array as the terrain.
        var sand = new Vector4(-1f, 1f, 0f, 0f);
        if (biomeIndexLookup != null && biomeIndexLookup.TryGetValue(Biome.Coast, out int coast) &&
            biomeSurfaceMapArray != null && coast < biomeSurfaceMapArray.Length &&
            biomeParamsArray != null && coast < biomeParamsArray.Length)
        {
            Vector4 surface = biomeSurfaceMapArray[coast];
            sand.x = surface.x + Mathf.Clamp(surface.w, 0f, Mathf.Max(0f, surface.y - 1f));
            sand.y = triplanarTiling * Mathf.Max(0.01f, biomeParamsArray[coast].x);
        }
        sharedMaterial.SetVector("_LandBankSand", sand);
    }

    /// <summary>
    /// Per-planet water inputs. They go through a property block because the material asset is shared
    /// by every planet and by tactical battles.
    /// </summary>
    private void ApplyWaterProperties()
    {
        _waterProperties ??= new MaterialPropertyBlock();
        _waterProperties.Clear();
        if (_shoreDistanceTex != null)
        {
            HexGridLookupData lookup = grid.GetLookupData();
            _waterProperties.SetTexture(ShoreDistanceTexId, _shoreDistanceTex);
            if (_openOceanTex != null) _waterProperties.SetTexture(OpenOceanTexId, _openOceanTex);
            if (_seaCliffTex != null) _waterProperties.SetTexture(SeaCliffTexId, _seaCliffTex);
            _waterProperties.SetVector(ShoreDistanceAreaId, new Vector4(
                lookup.offsetX - lookup.s * 0.8660254f, lookup.minZCorner,
                1f / grid.HorizontalPeriod, 1f / (lookup.maxZCorner - lookup.minZCorner)));
        }
        Light sun = ResolveCampaignSun();
        if (sun != null) _waterProperties.SetVector(WaterSunDirectionId, -sun.transform.forward);
        if (planetGenerator != null && planetGenerator.mapType == MapType.Demonic)
        {
            _waterProperties.SetColor(WaterShallowColorId, new Color(0.46f, 0.47f, 0.47f));
            _waterProperties.SetColor(WaterDeepColorId, new Color(0.20f, 0.22f, 0.25f));
            _waterProperties.SetColor(WaterOceanColorId, new Color(0.10f, 0.11f, 0.13f));
        }

        ApplyTo(_oceanPlaneObj); ApplyTo(_oceanPlaneGhostL); ApplyTo(_oceanPlaneGhostR);
        ApplyTo(_riverSurfaceObj); ApplyTo(_riverSurfaceGhostL); ApplyTo(_riverSurfaceGhostR);

        void ApplyTo(GameObject target)
        {
            if (target != null && target.TryGetComponent(out MeshRenderer renderer))
                renderer.SetPropertyBlock(_waterProperties);
        }
    }

    private GameObject EnsureGhostMeshObject(GameObject source, ref GameObject ghostObj, string ghostName, Transform parent, int layer)
    {
        if (source == null) return null;
        if (ghostObj == null)
        {
            ghostObj = new GameObject(ghostName);
            ghostObj.transform.SetParent(parent, false);
            ghostObj.transform.localPosition = Vector3.zero;
            ghostObj.transform.localRotation = Quaternion.identity;
            ghostObj.transform.localScale = Vector3.one;
            ghostObj.layer = layer;

            ghostObj.AddComponent<MeshFilter>();
            ghostObj.AddComponent<MeshRenderer>();
        }

        var srcMF = source.GetComponent<MeshFilter>();
        var srcMR = source.GetComponent<MeshRenderer>();
        var dstMF = ghostObj.GetComponent<MeshFilter>();
        var dstMR = ghostObj.GetComponent<MeshRenderer>();
        if (srcMF != null && dstMF != null) dstMF.sharedMesh = srcMF.sharedMesh;
        if (srcMR != null && dstMR != null)
        {
            dstMR.sharedMaterial = srcMR.sharedMaterial;
            dstMR.shadowCastingMode = srcMR.shadowCastingMode;
            dstMR.receiveShadows = srcMR.receiveShadows;
            dstMR.allowOcclusionWhenDynamic = srcMR.allowOcclusionWhenDynamic;
            dstMR.rendererPriority = srcMR.rendererPriority;
            dstMR.enabled = currentViewLayer == GameManager.PlanetLayerType.Surface;
        }

        return ghostObj;
    }

    private void UpdateGlobalWaterGhostPositions(float baseOffsetX)
    {
        if (!enableWrap) return;
        if (mapWidth <= 0.001f) return;

        float leftX = baseOffsetX - mapWidth;
        float rightX = baseOffsetX + mapWidth;

        if (_oceanPlaneObj != null)
        {
            EnsureGhostMeshObject(_oceanPlaneObj, ref _oceanPlaneGhostL, "OceanPlane_GhostL", transform, gameObject.layer);
            EnsureGhostMeshObject(_oceanPlaneObj, ref _oceanPlaneGhostR, "OceanPlane_GhostR", transform, gameObject.layer);
            if (_oceanPlaneGhostL != null)
            {
                var lp = _oceanPlaneGhostL.transform.localPosition;
                _oceanPlaneGhostL.transform.localPosition = new Vector3(leftX, lp.y, lp.z);
            }
            if (_oceanPlaneGhostR != null)
            {
                var lp = _oceanPlaneGhostR.transform.localPosition;
                _oceanPlaneGhostR.transform.localPosition = new Vector3(rightX, lp.y, lp.z);
            }
        }

        if (_riverSurfaceObj != null)
        {
            EnsureGhostMeshObject(_riverSurfaceObj, ref _riverSurfaceGhostL, _riverSurfaceObj.name + "_GhostL", transform, gameObject.layer);
            EnsureGhostMeshObject(_riverSurfaceObj, ref _riverSurfaceGhostR, _riverSurfaceObj.name + "_GhostR", transform, gameObject.layer);
            if (_riverSurfaceGhostL != null)
            {
                var lp = _riverSurfaceGhostL.transform.localPosition;
                _riverSurfaceGhostL.transform.localPosition = new Vector3(leftX, lp.y, lp.z);
            }
            if (_riverSurfaceGhostR != null)
            {
                var lp = _riverSurfaceGhostR.transform.localPosition;
                _riverSurfaceGhostR.transform.localPosition = new Vector3(rightX, lp.y, lp.z);
            }
        }
    }

    private void BuildOceanPlane()
    {
        if (!enableOceanPlane || waterMaterial == null || grid == null || !grid.IsBuilt)
        {
            DestroyOceanPlane();
            return;
        }

        // Compute extents from tile centers
        float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
        float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
        for (int i = 0; i < grid.TileCount; i++)
        {
            Vector3 c = grid.tileCenters[i];
            if (c.x < minX) minX = c.x;
            if (c.x > maxX) maxX = c.x;
            if (c.z < minZ) minZ = c.z;
            if (c.z > maxZ) maxZ = c.z;
        }

        float hexSize = ComputeHexSize();
        float pad = Mathf.Max(0f, oceanPlanePaddingHex) * hexSize;
        minX -= pad; maxX += pad;
        minZ -= pad; maxZ += pad;
        if (enableWrap)
        {
            // The copies on either side must meet edge to edge, otherwise water is drawn twice at the seam.
            HexGridLookupData lookup = grid.GetLookupData();
            minX = lookup.offsetX - hexSize * 0.8660254f;
            maxX = minX + grid.HorizontalPeriod;
        }

        float y = GetOceanWaterSurfaceY();
        Vector3 mgrPos = transform.position;

        // Ensure object
        if (_oceanPlaneObj == null)
        {
            _oceanPlaneObj = new GameObject("OceanPlane");
            _oceanPlaneObj.transform.SetParent(transform, false);
            _oceanPlaneObj.transform.localPosition = Vector3.zero;
            _oceanPlaneObj.transform.localRotation = Quaternion.identity;
            _oceanPlaneObj.transform.localScale = Vector3.one;
            _oceanPlaneObj.layer = gameObject.layer;

            _oceanPlaneObj.AddComponent<MeshFilter>();
            var mr = _oceanPlaneObj.AddComponent<MeshRenderer>();
            mr.sharedMaterial = waterMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.allowOcclusionWhenDynamic = false;
            mr.enabled = currentViewLayer == GameManager.PlanetLayerType.Surface;
        }

        if (_oceanPlaneMesh == null) _oceanPlaneMesh = new Mesh();
        _oceanPlaneMesh.name = "OceanPlane";
        _oceanPlaneMesh.Clear();

        // 4 verts, 2 tris
        Vector3 v0 = new Vector3(minX - mgrPos.x, y - mgrPos.y, minZ - mgrPos.z);
        Vector3 v1 = new Vector3(maxX - mgrPos.x, y - mgrPos.y, minZ - mgrPos.z);
        Vector3 v2 = new Vector3(maxX - mgrPos.x, y - mgrPos.y, maxZ - mgrPos.z);
        Vector3 v3 = new Vector3(minX - mgrPos.x, y - mgrPos.y, maxZ - mgrPos.z);

        _oceanPlaneMesh.SetVertices(new System.Collections.Generic.List<Vector3> { v0, v1, v2, v3 });
        _oceanPlaneMesh.SetUVs(0, new System.Collections.Generic.List<Vector2> {
            new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f)
        });
        // Encode as Ocean in vertexColor.a (1/3)
        Color cOcean = planetGenerator != null && planetGenerator.mapType == MapType.Demonic
            ? new Color(0.38f, 0.43f, 0.47f, 1f / 3f)
            : new Color(0.10f, 0.40f, 0.72f, 1f / 3f);
        _oceanPlaneMesh.SetColors(new System.Collections.Generic.List<Color> { cOcean, cOcean, cOcean, cOcean });
        // Unity feeds UV0 to any UV channel a mesh lacks, and the water shader reads channel 2 as the
        // fade of a river mouth. Without explicit zeros the sea dissolves from west to east.
        _oceanPlaneMesh.SetUVs(1, new Vector4[4]);
        _oceanPlaneMesh.SetUVs(2, new Vector2[4]);
        _oceanPlaneMesh.SetTriangles(new[] { 0, 2, 1, 0, 3, 2 }, 0);
        _oceanPlaneMesh.SetNormals(new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up });
        _oceanPlaneMesh.RecalculateBounds();

        var mf = _oceanPlaneObj.GetComponent<MeshFilter>();
        mf.sharedMesh = _oceanPlaneMesh;

        // Ensure ghosts are updated immediately after build.
        if (enableWrap)
            UpdateGlobalWaterGhostPositions(_oceanPlaneObj.transform.localPosition.x);
        ApplyWaterProperties();

        ApplyViewLayer(currentViewLayer);
    }

    private void DestroyOceanPlane()
    {
        if (_oceanPlaneObj != null)
        {
            DestroyImmediate(_oceanPlaneObj);
            _oceanPlaneObj = null;
        }
        if (_oceanPlaneGhostL != null) { DestroyImmediate(_oceanPlaneGhostL); _oceanPlaneGhostL = null; }
        if (_oceanPlaneGhostR != null) { DestroyImmediate(_oceanPlaneGhostR); _oceanPlaneGhostR = null; }
        if (_oceanPlaneMesh != null)
        {
            DestroyImmediate(_oceanPlaneMesh);
            _oceanPlaneMesh = null;
        }
    }

    /// <summary>
    /// Copy a named child mesh (Water or Foam) from a source chunk to a ghost chunk.
    /// Used by CreateGhostColumn to duplicate water surfaces for seamless wrap.
    /// </summary>
    private void CopyChildMeshToGhost(Transform sourceChunk, Transform ghostChunk, string childName, Material mat)
    {
        if (mat == null) return;
        Transform sourceChild = sourceChunk.Find(childName);
        if (sourceChild == null) return;

        MeshFilter srcMF = sourceChild.GetComponent<MeshFilter>();
        if (srcMF == null || srcMF.sharedMesh == null) return;

        GameObject ghostChild = new GameObject(childName);
        ghostChild.transform.SetParent(ghostChunk, false);
        ghostChild.transform.localPosition = sourceChild.localPosition;
        ghostChild.transform.localRotation = sourceChild.localRotation;
        ghostChild.transform.localScale = sourceChild.localScale;
        ghostChild.layer = sourceChild.gameObject.layer;

        var mf = ghostChild.AddComponent<MeshFilter>();
        mf.sharedMesh = srcMF.sharedMesh;

        var mr = ghostChild.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.allowOcclusionWhenDynamic = false;
        mr.enabled = currentViewLayer == GameManager.PlanetLayerType.Surface;
    }

    #endregion

    #region Column Wrapping

    // Ghost columns for seamless edge rendering
    private Transform[] ghostColumnsLeft;
    private Transform[] ghostColumnsRight;
    private int[] ghostColumnsLeftSourceIndices;
    private int[] ghostColumnsRightSourceIndices;
    private bool ghostColumnsCreated = false;

    /// <summary>
    /// Create ghost columns that mirror the edges for seamless wrapping.
    /// This ensures there's always visible terrain at the map edges.
    /// </summary>
    private void CreateGhostColumns()
    {
        if (ghostColumnsCreated || chunks == null || columnParents == null) return;

        ghostColumnsLeft = new Transform[chunksX];
        ghostColumnsRight = new Transform[chunksX];
        ghostColumnsLeftSourceIndices = new int[chunksX];
        ghostColumnsRightSourceIndices = new int[chunksX];
        for (int i = 0; i < chunksX; i++)
            ghostColumnsLeftSourceIndices[i] = ghostColumnsRightSourceIndices[i] = i;
        ghostColumnsCreated = true;

        UpdateGhostSeasonMasks();
        ApplyViewLayer(currentViewLayer);

        if (debugWrap)
        {
            Debug.Log($"[HexMapChunkManager][WRAP] Created ghost columns: capacity={chunksX}, mapWidth={mapWidth:F3}, chunksX={chunksX}, columnWidth={columnWidth:F3}, ghostObjects={_ghostObjects.Count}");
        }
}

    private Transform CreateGhostColumn(int sourceColumnIndex, float xOffset, string name)
    {
        GameObject ghostObj = new GameObject(name);
        ghostObj.transform.SetParent(transform, false);
        ghostObj.transform.localRotation = Quaternion.identity;
        ghostObj.transform.localScale = Vector3.one;

        // Position the entire ghost column relative to its source column.
        // Use LOCAL SPACE so it remains correct even if the map hierarchy is rotated.
        if (columnParents != null && sourceColumnIndex >= 0 && sourceColumnIndex < columnParents.Length)
        {
            ghostObj.transform.localPosition = columnParents[sourceColumnIndex].localPosition + new Vector3(xOffset, 0f, 0f);
        }

        // Copy all chunks from source column
        for (int z = 0; z < chunksZ; z++)
        {
            HexMapChunk sourceChunk = chunks[sourceColumnIndex, z];
            if (sourceChunk == null) continue;

            // Create ghost chunk as simple mesh copy
            GameObject ghostChunk = new GameObject($"{name}_Chunk_{z}");
            ghostChunk.transform.SetParent(ghostObj.transform, false);

            // Copy mesh filter
            MeshFilter sourceMF = sourceChunk.GetComponent<MeshFilter>();
            if (sourceMF != null && sourceMF.sharedMesh != null)
            {
                MeshFilter ghostMF = ghostChunk.AddComponent<MeshFilter>();
                ghostMF.sharedMesh = sourceChunk.DisplayMesh;
            }

            // Copy mesh renderer with shared material
            MeshRenderer sourceMR = sourceChunk.GetComponent<MeshRenderer>();
            if (sourceMR != null)
            {
                MeshRenderer ghostMR = ghostChunk.AddComponent<MeshRenderer>();
                ghostMR.sharedMaterial = sharedMaterial;
                ghostMR.allowOcclusionWhenDynamic = false;
                var lod = ghostChunk.AddComponent<WrappedTerrainLod>();
                lod.Bind(sourceChunk, ghostChunk.GetComponent<MeshFilter>(), ghostMR);
                ghostMR.shadowCastingMode = sourceMR.shadowCastingMode;
                ghostMR.receiveShadows = sourceMR.receiveShadows;
                ghostMR.enabled = currentViewLayer != GameManager.PlanetLayerType.Orbit;
            }

            // Match the source chunk's LOCAL offset within the column (typically Z placement)
            ghostChunk.transform.localPosition = sourceChunk.transform.localPosition;
            ghostChunk.transform.localRotation = Quaternion.identity;
            ghostChunk.transform.localScale = Vector3.one;
            ghostChunk.layer = sourceChunk.gameObject.layer;

            // Copy Water child mesh for seamless water wrap
            CopyChildMeshToGhost(sourceChunk.transform, ghostChunk.transform, "Water", waterMaterial);
        }

        mountainVisualRenderer?.CopyColumnToGhost(sourceColumnIndex, ghostObj.transform);

        if (debugWrapVerbose)
        {
            Debug.Log($"[HexMapChunkManager][WRAP] Created ghost column '{name}' from sourceCol={sourceColumnIndex} xOffset={xOffset:F3} ghostPos={ghostObj.transform.position}");
        }

        return ghostObj.transform;
    }

    private void RefreshGhostMountainCopies()
    {
        if (mountainVisualRenderer == null) return;
        for (int i = 0; ghostColumnsLeft != null && i < ghostColumnsLeft.Length; i++)
            if (ghostColumnsLeft[i] != null && ghostColumnsLeftSourceIndices != null)
                mountainVisualRenderer.CopyColumnToGhost(ghostColumnsLeftSourceIndices[i], ghostColumnsLeft[i]);
        for (int i = 0; ghostColumnsRight != null && i < ghostColumnsRight.Length; i++)
            if (ghostColumnsRight[i] != null && ghostColumnsRightSourceIndices != null)
                mountainVisualRenderer.CopyColumnToGhost(ghostColumnsRightSourceIndices[i], ghostColumnsRight[i]);
    }

    /// <summary>
    /// Update ghost column positions to always stay at the edges relative to camera.
    /// </summary>
    private void UpdateGhostColumns()
    {
        if (!ghostColumnsCreated || ghostColumnsLeft == null || ghostColumnsRight == null) return;

        for (int i = 0; i < chunksX; ++i)
        {
            UpdateMirror(i, -1, ghostColumnsLeft, _ghostLeftSourceCols);
            UpdateMirror(i, 1, ghostColumnsRight, _ghostRightSourceCols);
        }

        if (debugWrapVerbose && Time.unscaledTime - _lastDebugLogTime >= debugLogCooldownSeconds)
        {
            _lastDebugLogTime = Time.unscaledTime;
            string left0 = ghostColumnsLeft.Length > 0 && ghostColumnsLeft[0] != null ? ghostColumnsLeft[0].position.ToString("F3") : "(none)";
            string right0 = ghostColumnsRight.Length > 0 && ghostColumnsRight[0] != null ? ghostColumnsRight[0].position.ToString("F3") : "(none)";
            Debug.Log($"[HexMapChunkManager][WRAP] Ghost update: left0={left0}, right0={right0}");
        }
    }

    /// <summary>
    /// Update column positions for seamless world wrapping.
    /// Teleports columns when camera crosses threshold.
    /// </summary>
    private void UpdateColumnWrapping()
    {
        if (columnParents == null || cameraTransform == null) return;

        // Create ghost columns on first update if not yet created
        if (!ghostColumnsCreated)
        {
            CreateGhostColumns();
        }

        // Work in MAP-LOCAL space for stability even if the map is rotated/offset in the scene.
        float cameraX = transform.InverseTransformPoint(cameraTransform.position).x;
        float halfMap = mapWidth * 0.5f;
        float leftEdge = cameraX - halfMap;
        float rightEdge = cameraX + halfMap;
        float buffer = 0f;

        int teleportsThisFrame = 0;

        for (int i = 0; i < columnParents.Length; i++)
        {
            Transform col = columnParents[i];
            float colX = col.localPosition.x + columnWidth * 0.5f;

            // Column is too far left - teleport to right
            if (colX < leftEdge - buffer)
            {
                float oldX = col.localPosition.x;
                float newX = oldX + mapWidth * Mathf.Ceil((leftEdge - buffer - colX) / mapWidth);
                // compute world-space delta for registered objects
                Vector3 oldLocal = new Vector3(oldX, col.localPosition.y, col.localPosition.z);
                Vector3 newLocal = new Vector3(newX, col.localPosition.y, col.localPosition.z);
                Vector3 oldWorld = transform.TransformPoint(oldLocal);
                Vector3 newWorld = transform.TransformPoint(newLocal);
                Vector3 deltaWorld = newWorld - oldWorld;

                col.localPosition = new Vector3(newX, col.localPosition.y, col.localPosition.z);
                // Move registered objects with this column
                TeleportRegisteredObjectsForColumn(i, deltaWorld);
                teleportsThisFrame++;
                _wrapTeleportEvents++;
                if (debugWrap)
                {
                    Debug.Log($"[HexMapChunkManager][WRAP] Teleport col[{i}] LEFT->RIGHT oldX={oldX:F3} newX={newX:F3} camX={cameraX:F3} leftEdge={leftEdge:F3} rightEdge={rightEdge:F3} buffer={buffer:F3} mapW={mapWidth:F3} events={_wrapTeleportEvents}");
                }
            }
            // Column is too far right - teleport to left
            else if (colX > rightEdge + buffer)
            {
                float oldX = col.localPosition.x;
                float newX = oldX - mapWidth * Mathf.Ceil((colX - rightEdge - buffer) / mapWidth);
                Vector3 oldLocal = new Vector3(oldX, col.localPosition.y, col.localPosition.z);
                Vector3 newLocal = new Vector3(newX, col.localPosition.y, col.localPosition.z);
                Vector3 oldWorld = transform.TransformPoint(oldLocal);
                Vector3 newWorld = transform.TransformPoint(newLocal);
                Vector3 deltaWorld = newWorld - oldWorld;

                col.localPosition = new Vector3(newX, col.localPosition.y, col.localPosition.z);
                TeleportRegisteredObjectsForColumn(i, deltaWorld);
                teleportsThisFrame++;
                _wrapTeleportEvents++;
                if (debugWrap)
                {
                    Debug.Log($"[HexMapChunkManager][WRAP] Teleport col[{i}] RIGHT->LEFT oldX={oldX:F3} newX={newX:F3} camX={cameraX:F3} leftEdge={leftEdge:F3} rightEdge={rightEdge:F3} buffer={buffer:F3} mapW={mapWidth:F3} events={_wrapTeleportEvents}");
                }
            }

            if (debugWrapVerbose && Time.unscaledTime - _lastDebugLogTime >= debugLogCooldownSeconds)
            {
                _lastDebugLogTime = Time.unscaledTime;
                Debug.Log($"[HexMapChunkManager][WRAP] State col[{i}] x={col.localPosition.x:F3} camX={cameraX:F3} edges=[{leftEdge:F3},{rightEdge:F3}] buffer={buffer:F3} mapW={mapWidth:F3} mgrPos={transform.position.ToString("F3")} mgrRot={transform.rotation.eulerAngles.ToString("F1")}");
            }
        }

        if (debugWrap && teleportsThisFrame > 0)
        {
            Debug.Log($"[HexMapChunkManager][WRAP] Teleports this frame={teleportsThisFrame} camX={cameraX:F3} mapW={mapWidth:F3}");
        }

        if (teleportsThisFrame > 0) WrapRevision++;
        if (_activeStyle && _activeStyle.distantReliefDistance > 0)
        {
            float scale = _hexRadius * Mathf.Abs(transform.lossyScale.x) * _activeStyle.qualityLodDistances[(int)_activeStyle.ActiveTerrainQuality];
            int baseline = _activeStyle.ActiveTerrainQuality == VegetationQualityLevel.Low ? 2 : _activeStyle.ActiveTerrainQuality == VegetationQualityLevel.Medium ? 1 : 0;
            float zoom = wrapCamera && wrapCamera.orthographic ? wrapCamera.orthographicSize * 0.5f : 0f;
            foreach (var chunk in chunks)
                if (chunk) chunk.SelectDetail(cameraTransform.position, _activeStyle.mediumReliefDistance * scale, _activeStyle.distantReliefDistance * scale, baseline, zoom);
        }
        // Update ghost columns to match
        UpdateGhostColumns();

        // Keep global (non-chunk) water meshes aligned with wrap period
        UpdateGlobalWaterWrap(cameraX);
    }

    // Global water meshes (UnifiedWaterVolume/Surface, OceanPlane) are not parented to columns,
    // so they must be shifted by whole map widths to stay aligned with the teleported columns.
    private int _globalWaterWrapOffset = int.MinValue;

    // ------------------------- Wrap registry API -------------------------
    /// <summary>
    /// Register a GameObject for wrap teleportation using a tile index (manager will find which column it belongs to).
    /// Safe to call multiple times for same object.
    /// </summary>
    public void RegisterObjectForWrapAtTile(int tileIndex, GameObject go)
    {
        if (go == null) return;
        if (planetGenerator != null && tileIndex >= 0)
            _wrapTileRegistry[go] = (planetGenerator.planetIndex, tileIndex);

        if (tileToChunk.TryGetValue(tileIndex, out var chunk) && chunk != null)
        {
            RegisterObjectForWrapColumn(chunk.ColumnIndex, go);
            return;
        }

        // Fallback when tileToChunk not yet populated (e.g. registration during/right after OnPlanetReady
        // before AssignTilesToChunksCoroutine has run). Derive column from tile index and grid layout
        // so units/resources/improvements don't silently fail to wrap and "disappear" at the boundary.
        if (grid != null && grid.Width > 0 && chunksX > 0 && tileIndex >= 0 && tileIndex < grid.TileCount)
        {
            int tileCol = tileIndex % grid.Width;
            float normalizedX = (tileCol + 0.5f) / (float)grid.Width;
            int columnIndex = Mathf.Clamp(Mathf.FloorToInt(normalizedX * chunksX), 0, chunksX - 1);
            RegisterObjectForWrapColumn(columnIndex, go);
        }
    }

    /// <summary>
    /// Register a GameObject to be teleported whenever the given column index is teleported.
    /// </summary>
    public void RegisterObjectForWrapColumn(int columnIndex, GameObject go)
    {
        if (go == null) return;
        if (columnIndex < 0 || columnIndex >= chunksX) return;
        if (_objectToColumn.TryGetValue(go, out var previousColumn))
        {
            if (previousColumn == columnIndex)
            {
                if (_wrapRegistryByColumn.TryGetValue(previousColumn, out var existingSet) && !existingSet.Contains(go))
                    existingSet.Add(go);
            }
            else
            {
                if (_wrapRegistryByColumn.TryGetValue(previousColumn, out var previousSet))
                    previousSet.Remove(go);
                NotifyWrapObjectMoved(go);
            }
        }

        if (!_wrapRegistryByColumn.TryGetValue(columnIndex, out var set))
        {
            set = new HashSet<GameObject>();
            _wrapRegistryByColumn[columnIndex] = set;
        }

        if (_objectToColumn.ContainsKey(go) && previousColumn == columnIndex) { AlignRegistered(go, columnIndex); NotifyWrapObjectMoved(go); return; }
        bool addedToSet = set.Add(go);
        _objectToColumn[go] = columnIndex;

        if (addedToSet || previousColumn != columnIndex)
        {
            if (!_dynamicGhostSources.Contains(go) && !_staticGhostSources.Contains(go))
            {
                if (go.TryGetComponent<BaseUnit>(out _) || go.TryGetComponent<Band>(out _) || go.TryGetComponent<Herd>(out _) ||
                    go.GetComponentInChildren<Animator>(true)) _dynamicGhostSources.Add(go);
                else
                {
                    _staticGhostSources.Add(go);
                    _dirtyStaticGhostSources.Add(go);
                    var observer = go.GetComponent<WrapSourceEvents>() ?? go.AddComponent<WrapSourceEvents>();
                    observer.owner = this;
                }
            }
            AlignRegistered(go, columnIndex);
            if (previousColumn != columnIndex && _ghostObjects.ContainsKey(go)) return;
            // Prevent dynamic occlusion culling from hiding registered objects near wrap seams.
            // Many decoration/instance prefabs are dynamic and can be incorrectly occlusion-culled
            // when columns teleport. Force their renderers to stay visible when dynamic.
            try
            {
                var rends = go.GetComponentsInChildren<Renderer>(true);
                foreach (var r in rends)
                {
                    if (r == null) continue;
                    r.allowOcclusionWhenDynamic = false;
                }
            }
            catch { }
        }
    }

    /// <summary>
    /// Unregister a previously registered GameObject.
    /// </summary>
    public void UnregisterObjectForWrap(GameObject go)
    {
        if (ReferenceEquals(go, null)) return;
        _wrapTileRegistry.Remove(go);
        if (_objectToColumn.TryGetValue(go, out var col))
        {
            if (_wrapRegistryByColumn.TryGetValue(col, out var set)) set.Remove(go);
            _objectToColumn.Remove(go);
        }
        DestroyGhostObjectsFor(go);
    }

    private void TeleportRegisteredObjectsForColumn(int columnIndex, Vector3 deltaWorld)
    {
        if (deltaWorld == Vector3.zero) return;
        if (!_wrapRegistryByColumn.TryGetValue(columnIndex, out var set) || set == null) return;

        set.RemoveWhere(item => !item);
        foreach (var go in set)
        {
            NotifyWrapObjectMoved(go);
            AlignRegistered(go, columnIndex);
        }
    }

    // -------------------- Ghost object system --------------------

    private Transform GetGhostObjectContainer()
    {
        if (_ghostObjectContainer == null)
        {
            var go = new GameObject("_GhostObjects");
            go.transform.SetParent(transform, false);
            _ghostObjectContainer = go.transform;
        }
        return _ghostObjectContainer;
    }

    internal Vector3 NearestImage(Vector3 position, Vector3 reference)
    {
        if (!enableWrap || mapWidth <= 0.001f) return position;
        float dx = transform.InverseTransformVector(reference - position).x;
        return position + transform.TransformVector(Vector3.right * (mapWidth * Mathf.Round(dx / mapWidth)));
    }

    private void AlignRegistered(GameObject go, int column)
    {
        if (!enableWrap || columnParents == null || column >= columnParents.Length || !columnParents[column]) return;
        Transform root = go.transform;
        if (root.IsChildOf(columnParents[column])) return;
        if (root.parent && _objectToColumn.ContainsKey(root.parent.gameObject)) return;
        if (root.parent && root.parent.parent == transform && System.Array.IndexOf(columnParents, root.parent) >= 0)
            root.SetParent(columnParents[column], true);
        var anchor = _dynamicGhostSources.Contains(go) && cameraTransform ? cameraTransform.position : columnParents[column].TransformPoint(Vector3.right * (columnWidth * 0.5f));
        var position = NearestImage(root.position, anchor);
        if ((root.position - position).sqrMagnitude < 0.0001f) return;
        if (go.TryGetComponent<UnityEngine.AI.NavMeshAgent>(out var agent) && agent.isOnNavMesh && agent.Warp(position)) return;
        if (go.TryGetComponent<Rigidbody>(out var body)) body.position = position;
        else root.position = position;
    }

    void UpdateMirror(int column, int side, Transform[] pool, HashSet<int> active)
    {
        var local = columnParents[column].localPosition + Vector3.right * (side * mapWidth);
        var center = transform.TransformPoint(local + Vector3.right * (columnWidth * 0.5f));
        var extent = new Vector3(columnWidth * 0.5f + _hexRadius * 2, Mathf.Max(20, _hexRadius * 4), mapHeight * 0.5f + _hexRadius);
        var x = transform.TransformVector(Vector3.right * extent.x);
        var y = transform.TransformVector(Vector3.up * extent.y);
        var z = transform.TransformVector(Vector3.forward * extent.z);
        bool visible = wrapCamera != null;
        foreach (var plane in wrapPlanes)
        {
            var n = plane.normal;
            if (plane.GetDistanceToPoint(center) < -Mathf.Abs(Vector3.Dot(x,n)) - Mathf.Abs(Vector3.Dot(y,n)) - Mathf.Abs(Vector3.Dot(z,n)))
            { visible = false; break; }
        }
        if (visible && !pool[column])
        {
            pool[column] = CreateGhostColumn(column, side * mapWidth, $"Mirror_{column}_{side}");
            CopySeasonMaskToGhostColumn(pool[column], column);
        }
        if (pool[column])
        {
            pool[column].localPosition = local;
            if (visible)
            {
                for (int childIndex = 0; childIndex < pool[column].childCount; childIndex++)
                {
                    var child = pool[column].GetChild(childIndex);
                    if (child.TryGetComponent<WrappedTerrainLod>(out var mirror))
                        mirror.Refresh(wrapCamera, wrapPlanes, _activeStyle, _hexRadius * Mathf.Abs(transform.lossyScale.x));
                }
            }
            if (pool[column].gameObject.activeSelf != visible) pool[column].gameObject.SetActive(visible);
        }
        if (!(visible ? active.Add(column) : active.Remove(column))) return;
        WrapRevision++;
        if (_wrapRegistryByColumn.TryGetValue(column, out var sources))
            foreach (var source in sources) NotifyWrapObjectMoved(source);
    }

    void UpdateGhostObjects()
    {
        foreach (var go in _dynamicGhostSources) SyncMirrors(go, true);
        foreach (var go in _dirtyStaticGhostSources) SyncMirrors(go, false);
        _dirtyStaticGhostSources.Clear();
        foreach (var go in expiredWrapObjects) UnregisterObjectForWrap(go);
        expiredWrapObjects.Clear();
    }

    void SyncMirrors(GameObject go, bool mobile)
    {
        if (!go) { expiredWrapObjects.Add(go); return; }
        if (!_objectToColumn.TryGetValue(go, out int column)) return;
        if (mobile) AlignRegistered(go, column);
        var colCenter = columnParents[column].TransformPoint(Vector3.right * (columnWidth * 0.5f));
        var sourcePosition = go.transform.position;
        var toColumn = NearestImage(sourcePosition, colCenter) - sourcePosition;
        _ghostObjects.TryGetValue(go, out var copies);
        for (int i = 0; i < 2; ++i)
        {
            bool shifted = toColumn.sqrMagnitude > 0.0001f;
            var shift = shifted ? toColumn : transform.TransformVector(Vector3.right * (i == 0 ? -mapWidth : mapWidth));
            bool visible = (shifted ? i == 0 : (i == 0 ? _ghostLeftSourceCols : _ghostRightSourceCols).Contains(column)) && go.activeInHierarchy;
            if (!visible)
            {
                if (copies != null && copies[i] && copies[i].gameObject.activeSelf)
                {
                    copies[i].HideMirror();
                    _activeStaticGhosts.Remove(copies[i]);
                    _lodStaticGhosts.Remove(copies[i]);
                }
                continue;
            }
            if (copies == null) _ghostObjects[go] = copies = new WrappedGhostVisual[2];
            if (!copies[i])
            {
                var root = new GameObject(go.name + "_WrapGhost");
                root.transform.SetParent(GetGhostObjectContainer(), false);
                copies[i] = root.AddComponent<WrappedGhostVisual>();
                copies[i].Bind(go.transform);
            }
            if (!copies[i].gameObject.activeSelf) copies[i].gameObject.SetActive(true);
            if (mobile)
            {
                copies[i].Sync(shift, wrapPlanes);
                continue;
            }
            // Static copies are never frustum-tested here: the renderer stays enabled and Unity
            // culls it, so it appears the moment it enters view without another sync.
            copies[i].SyncStatic(shift, wrapCamera);
            _activeStaticGhosts.Add(copies[i]);
            if (copies[i].HasLevelsOfDetail) _lodStaticGhosts.Add(copies[i]);
            else _lodStaticGhosts.Remove(copies[i]);
        }
    }

    private void RefreshStaticGhostState(HashSet<WrappedGhostVisual> ghosts)
    {
        if (ghosts.Count == 0) return;
        foreach (var ghost in ghosts)
            if (ghost) ghost.RefreshVisibility(wrapCamera);
    }

    private void LogObjectDiagnostics(GameObject go, string stage)
    {
        if (go == null)
        {
            Debug.Log($"[HexMapChunkManager][WRAP][{stage}] GameObject is null");
            return;
        }

        try
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendFormat("[HexMapChunkManager][WRAP][{0}] ", stage);
            sb.AppendFormat("name={0} ", go.name);
            sb.AppendFormat("active={0} ", go.activeInHierarchy);
            sb.AppendFormat("layer={0} ", go.layer);
            sb.AppendFormat("pos={0} ", go.transform.position.ToString("F3"));
            sb.AppendFormat("parent={0} ", GetTransformPath(go.transform.parent));

            var rends = go.GetComponentsInChildren<Renderer>(true);
            sb.AppendFormat("renderers={0} ", rends.Length);
            Bounds? combined = null;
            foreach (var r in rends)
            {
                if (r == null) continue;
                try
                {
                    var b = r.bounds;
                    if (combined == null) combined = b;
                    else { var c = combined.Value; c.Encapsulate(b); combined = c; }
                }
                catch { }
            }
            if (combined != null) sb.AppendFormat("boundsCenter={0} boundsSize={1} ", combined.Value.center.ToString("F3"), combined.Value.size.ToString("F3"));

            int skinned = go.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length;
            int anims = go.GetComponentsInChildren<Animator>(true).Length;
            int agents = go.GetComponentsInChildren<UnityEngine.AI.NavMeshAgent>(true).Length;
            int rbs = go.GetComponentsInChildren<Rigidbody>(true).Length;
            int lods = go.GetComponentsInChildren<LODGroup>(true).Length;

            sb.AppendFormat("skinned={0} animators={1} navAgents={2} rigidbodies={3} lods={4}", skinned, anims, agents, rbs, lods);

            Debug.Log(sb.ToString());
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning($"[HexMapChunkManager][WRAP] Failed to log diagnostics for {go?.name}: {ex.Message}");
        }
    }

    private void DestroyGhostObjectsFor(GameObject source)
    {
        _staticGhostSources.Remove(source);
        _dynamicGhostSources.Remove(source);
        _dirtyStaticGhostSources.Remove(source);
        if (_ghostObjects.TryGetValue(source, out var entries))
            foreach (var entry in entries)
            {
                if (ReferenceEquals(entry, null)) continue;
                _activeStaticGhosts.Remove(entry);
                _lodStaticGhosts.Remove(entry);
                if (entry) Destroy(entry.gameObject);
            }
        _ghostObjects.Remove(source);
    }

    private void DestroyAllGhostObjects()
    {
        _staticGhostSources.Clear();
        _dynamicGhostSources.Clear();
        _activeStaticGhosts.Clear();
        _lodStaticGhosts.Clear();
        _globalWaterWrapOffset = int.MinValue;
        _dirtyStaticGhostSources.Clear();
        _ghostObjects.Clear();

        if (_ghostObjectContainer != null)
        {
            DestroyImmediate(_ghostObjectContainer.gameObject);
            _ghostObjectContainer = null;
        }
    }

    // -------------------- End ghost object system --------------------

    public bool RegisteredAt(GameObject source, int tile) =>
        _objectToColumn.TryGetValue(source, out var col) && tileToChunk.TryGetValue(tile, out var chunk) && chunk && chunk.ColumnIndex == col;
    internal Vector3 VisibleImage(Vector3 world) => cameraTransform ? NearestImage(world,cameraTransform.position) : world;

    internal Vector3 VisibleCenter(int index, Vector3 canonical)
    {
        var world = transform.TransformPoint(canonical);
        if (!enableWrap || !cameraTransform) return world;
        return NearestImage(world, cameraTransform.position);
    }
    private void UpdateGlobalWaterWrap(float cameraXLocal)
    {
        if (!enableWrap) return;
        if (mapWidth <= 0.001f) return;

        float halfMap = mapWidth * 0.5f;
        int desired = Mathf.FloorToInt((cameraXLocal + halfMap) / mapWidth);
        if (desired == _globalWaterWrapOffset) return;
        _globalWaterWrapOffset = desired;

        float offsetX = desired * mapWidth;

        if (_oceanPlaneObj != null)
        {
            var lp = _oceanPlaneObj.transform.localPosition;
            _oceanPlaneObj.transform.localPosition = new Vector3(offsetX, lp.y, lp.z);
        }

        if (_riverSurfaceObj != null)
        {
            var lp = _riverSurfaceObj.transform.localPosition;
            _riverSurfaceObj.transform.localPosition = new Vector3(offsetX, lp.y, lp.z);
        }

        // Maintain ±mapWidth ghost copies so water stays visible across seam.
        UpdateGlobalWaterGhostPositions(offsetX);

        if (debugWrap)
            Debug.Log($"[HexMapChunkManager][WRAP] GlobalWater offset={offsetX:F3} (period={desired}) camX={cameraXLocal:F3} mapW={mapWidth:F3}");
    }

    private void LogTransformDiagnostics()
    {
        var t = transform;
        Debug.LogWarning($"[HexMapChunkManager][TRANSFORM] BuildChunks: selfPath={GetTransformPath(t)} localPos={t.localPosition.ToString("F3")} localRot={t.localRotation.eulerAngles.ToString("F1")} localScale={t.localScale.ToString("F3")} worldPos={t.position.ToString("F3")} worldRot={t.rotation.eulerAngles.ToString("F1")} worldScale={t.lossyScale.ToString("F3")}");

        Transform p = t.parent;
        int depth = 0;
        while (p != null && depth < 12)
        {
            Debug.LogWarning($"[HexMapChunkManager][TRANSFORM] Parent[{depth}]: path={GetTransformPath(p)} localPos={p.localPosition.ToString("F3")} localRot={p.localRotation.eulerAngles.ToString("F1")} localScale={p.localScale.ToString("F3")} worldPos={p.position.ToString("F3")} worldRot={p.rotation.eulerAngles.ToString("F1")} worldScale={p.lossyScale.ToString("F3")}");
            p = p.parent;
            depth++;
        }
    }

    private static string GetTransformPath(Transform t)
    {
        if (t == null) return "(null)";
        var names = new List<string>(16);
        Transform cur = t;
        int guard = 0;
        while (cur != null && guard++ < 64)
        {
            names.Add(cur.name);
            cur = cur.parent;
        }
        names.Reverse();
        return string.Join("/", names);
    }

    /// <summary>
    /// Destroy ghost columns during cleanup.
    /// </summary>
    private void DestroyGhostColumns()
    {
        DestroyAllGhostObjects();
        _ghostLeftSourceCols.Clear();
        _ghostRightSourceCols.Clear();

        if (ghostColumnsLeft != null)
        {
            foreach (var col in ghostColumnsLeft)
            {
                if (col != null) DestroyImmediate(col.gameObject);
            }
            ghostColumnsLeft = null;
        }

        if (ghostColumnsRight != null)
        {
            foreach (var col in ghostColumnsRight)
            {
                if (col != null) DestroyImmediate(col.gameObject);
            }
            ghostColumnsRight = null;
        }

        ghostColumnsCreated = false;
    }

    private void UpdateGhostSeasonMasks()
    {
        if (!enableSeasonMasks) return;
        if (!ghostColumnsCreated || chunks == null) return;

        if (ghostColumnsLeft != null)
        {
            for (int i = 0; i < ghostColumnsLeft.Length; i++)
            {
                int sourceCol = ghostColumnsLeftSourceIndices != null && i < ghostColumnsLeftSourceIndices.Length
                    ? ghostColumnsLeftSourceIndices[i]
                    : -1;
                CopySeasonMaskToGhostColumn(ghostColumnsLeft[i], sourceCol);
            }
        }

        if (ghostColumnsRight != null)
        {
            for (int i = 0; i < ghostColumnsRight.Length; i++)
            {
                int sourceCol = ghostColumnsRightSourceIndices != null && i < ghostColumnsRightSourceIndices.Length
                    ? ghostColumnsRightSourceIndices[i]
                    : -1;
                CopySeasonMaskToGhostColumn(ghostColumnsRight[i], sourceCol);
            }
        }
    }

    private void CopySeasonMaskToGhostColumn(Transform ghostColumn, int sourceColumnIndex)
    {
        if (ghostColumn == null || sourceColumnIndex < 0 || sourceColumnIndex >= chunksX) return;

        for (int z = 0; z < chunksZ; z++)
        {
            var sourceChunk = chunks[sourceColumnIndex, z];
            if (sourceChunk == null) continue;

            var sourceRenderer = sourceChunk.GetComponent<MeshRenderer>();
            if (sourceRenderer == null) continue;

            if (z >= ghostColumn.childCount) continue;
            var ghostChunk = ghostColumn.GetChild(z);
            var ghostRenderer = ghostChunk.GetComponent<MeshRenderer>();
            if (ghostRenderer == null) continue;

            var block = new MaterialPropertyBlock();
            sourceRenderer.GetPropertyBlock(block);
            ghostRenderer.SetPropertyBlock(block);
        }
    }

    #endregion

    #region Public API

    /// <summary>
    /// Refresh all chunks that have been marked dirty.
    /// </summary>
    public void RefreshDirtyChunks()
    {
        if (chunks == null) return;

        for (int x = 0; x < chunksX; x++)
        {
            for (int z = 0; z < chunksZ; z++)
            {
                if (chunks[x, z] != null && chunks[x, z].IsDirty)
                {
                    chunks[x, z].Refresh();
                }
            }
        }
    }

    /// <summary>
    /// Force refresh all chunks immediately.
    /// </summary>
    public void RefreshAllChunks()
    {
        if (chunks == null) return;
        for (int x = 0; x < chunksX; x++)
        {
            for (int z = 0; z < chunksZ; z++)
            {
                if (chunks[x, z] != null)
                    chunks[x, z].ForceRefresh();
            }
        }
    }

    /// <summary>
    /// Batched version: refresh chunks with yield every N chunks to avoid frame freeze.
    /// </summary>
    private System.Collections.IEnumerator RefreshAllChunksCoroutine()
    {
        if (chunks == null) yield break;
        int batchSize = Mathf.Max(1, chunksPerBatch);
        int count = 0;
        if (UsesCampaignTerrainStyle && SystemInfo.processorCount > 2)
        {
            yield return StartCoroutine(RefreshAllChunksTogether(batchSize));
            yield break;
        }
        for (int x = 0; x < chunksX; x++)
        {
            for (int z = 0; z < chunksZ; z++)
            {
                if (chunks[x, z] != null)
                {
                    chunks[x, z].ForceRefresh();
                    if (MapWork.Pause(ref count, batchSize)) yield return null;
                }
            }
        }
    }

    /// <summary>Chunks whose ground other processor cores are calculating right now.</summary>
    private readonly List<System.Threading.Tasks.Task> _groundWorkers = new List<System.Threading.Tasks.Task>();

    /// <summary>The workers read the same height tables the main thread is about to replace, so those have to wait for them.</summary>
    private void WaitForGroundWorkers()
    {
        if (_groundWorkers.Count == 0) return;
        try { System.Threading.Tasks.Task.WaitAll(_groundWorkers.ToArray()); }
        catch (System.AggregateException) { } // reported where the result is used
        _groundWorkers.Clear();
    }

    /// <summary>
    /// Builds the ground of all chunks on every processor core at once. The main thread only hands the finished
    /// shapes to the graphics card.
    /// </summary>
    private System.Collections.IEnumerator RefreshAllChunksTogether(int batchSize)
    {
        // Every table that is filled on first use gets filled here, so the workers only ever read.
        int count = 0;
        for (int tile = 0; tile < grid.TileCount; tile++)
        {
            GetRenderedTerrainWorldY(tile);
            GetTopSubdivision(tile);
            for (int corner = 0; corner < 6; corner++) GetSharedCornerWorldY(tile, corner);
            if (RiverCourses != null)
            {
                RiverCourses.TrySample(tile, Vector2.zero, out _);
                RiverCourses.TrySampleBrook(tile, Vector2.zero, out _);
            }
            ReliefData(tile, grid.tileCenters[tile].x, grid.tileCenters[tile].z);
            if (MapWork.Pause(ref count, 400)) yield return null;
        }

        var all = new List<HexMapChunk>();
        foreach (HexMapChunk chunk in chunks)
            if (chunk != null) all.Add(chunk);
        int cores = Mathf.Max(1, SystemInfo.processorCount - 1), next = 0, finished = 0;
        var running = new Queue<(HexMapChunk chunk, System.Threading.Tasks.Task<HexMapChunk.TerrainBuffers[]> work)>();
        var cooking = new List<System.Threading.Tasks.Task>();
        bool warned = false;
        while (!warned && next < all.Count || running.Count > 0)
        {
            while (!warned && next < all.Count && running.Count < cores + 2)
            {
                HexMapChunk chunk = all[next++];
                var work = System.Threading.Tasks.Task.Run(chunk.CalculateGround);
                running.Enqueue((chunk, work));
                _groundWorkers.Add(work);
            }
            var first = running.Peek();
            if (!first.work.IsCompleted) { yield return null; continue; }
            running.Dequeue();
            _groundWorkers.Remove(first.work);
            _mapProgress = Mathf.Lerp(0.15f, 0.55f, ++finished / (float)all.Count);
            if (first.chunk == null) continue;
            if (first.work.IsFaulted)
            {
                if (!warned) Debug.LogWarning($"[HexMapChunkManager] A chunk had to be built the slow way: {first.work.Exception.GetBaseException()}", this);
                warned = true;
                first.chunk.ForceRefresh();
            }
            else
            {
                first.chunk.ApplyGround(first.work.Result);
                // Preparing the shape for mouse picking is slow too and needs no main thread either.
                Mesh shape = first.chunk.CollisionMesh;
                if (shape && shape.vertexCount > 0)
                {
                    var id = shape.GetEntityId();
                    cooking.Add(System.Threading.Tasks.Task.Run(() => Physics.BakeMesh(id, false)));
                }
            }
            if (MapWork.Pause(ref count, batchSize)) yield return null;
        }
        for (; next < all.Count; next++) // only if the other cores could not do it
        {
            if (all[next] != null) all[next].ForceRefresh();
            if (MapWork.Pause(ref count, batchSize)) yield return null;
        }
        foreach (var cook in cooking)
            while (!cook.IsCompleted) yield return null;
        foreach (HexMapChunk chunk in all)
        {
            if (chunk == null) continue;
            chunk.UpdatePickingMesh(currentViewLayer != GameManager.PlanetLayerType.Orbit);
            if (MapWork.Pause(ref count, batchSize)) yield return null;
        }
        HexMapChunk.ForgetSpareBuffers();
    }

    private void HandlePlanetSeasonChanged(int planetIndex, Season season)
    {
        if (planetGenerator == null || planetGenerator.planetIndex != planetIndex) return;
        ApplyBiomeMaterialSettings();
        mountainVisualRenderer?.RefreshMaterialParameters();
        if (season == Season.Winter && !enableSeasonMasks)
            enableSeasonMasks = true;
        UpdateSeasonMasksBatched(season, chunksPerBatch);

        SyncFrozenWaterTerrainOverrides();

        if (season != Season.Winter)
            RebuildSeasonalWaterVisuals();
    }

    // ─────────────────────────────────────────────────────────────
    // Freeze mask event handlers
    // ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Called once per freeze season start after ClimateManager has written
    /// <c>tile.freezeTarget</c>.  Triggers a batched bake of the per-chunk
    /// _FreezeMaskTex.  Only acts on the planet this manager is tracking.
    /// </summary>
    private void HandleFreezeTargetsReady(int planetIndex)
    {
        if (planetGenerator == null || planetGenerator.planetIndex != planetIndex) return;
        Debug.Log($"[HexMapChunkManager] HandleFreezeTargetsReady received for planet {planetIndex}. Chunks exist={chunks != null}. SharedMaterial={sharedMaterial != null}");
        UpdateFreezeTargetMasksBatched();
        SyncFrozenWaterTerrainOverrides();
        RebuildSeasonalWaterVisuals();
    }

    /// <summary>
    /// Called every frame during a freeze or thaw animation.
    /// Updates the _FreezeProgress property on the shared material so the shader
    /// blends between water and ice in real time — no per-chunk texture updates needed.
    /// </summary>
    private void HandleFreezeProgressChanged(int planetIndex, float progress, bool isFreeze)
    {
        if (planetGenerator == null || planetGenerator.planetIndex != planetIndex) return;
        if (sharedMaterial == null)
        {
            Debug.LogWarning($"[HexMapChunkManager] HandleFreezeProgressChanged: sharedMaterial is NULL! progress={progress:F3}");
            return;
        }
        float visualProgress = enableFreezeVisuals ? progress : 0f;
        sharedMaterial.SetFloat("_FreezeProgress", visualProgress);
        if (waterMaterial != null)
            waterMaterial.SetFloat("_FreezeProgress", visualProgress);
        SyncFrozenWaterTerrainOverrides();
        // Log periodically (every ~0.25 progress increment) to avoid spam
        if (Mathf.Abs(progress % 0.25f) < Time.deltaTime / Mathf.Max(0.01f, 1f))
            Debug.Log($"[HexMapChunkManager] _FreezeProgress set to {progress:F3} (isFreeze={isFreeze})");
    }

    // Coroutine handle so we can cancel a mid-flight bake if a new season starts
    private Coroutine _freezeMaskCoroutine = null;

    /// <summary>
    /// Kick off a batched coroutine to bake the per-chunk freeze target mask textures.
    /// Safe to call from event handlers.
    /// </summary>
    private void UpdateFreezeTargetMasksBatched()
    {
        if (planetGenerator == null || chunks == null || bakeResult.lut == null) return;

        if (_freezeMaskCoroutine != null)
        {
            StopCoroutine(_freezeMaskCoroutine);
            _freezeMaskCoroutine = null;
        }
        _freezeMaskCoroutine = StartCoroutine(UpdateFreezeTargetMasksCoroutine());
    }

    private bool ShouldHideLiquidWater(HexTileData tile)
    {
        if (tile == null || tile.waterType == TileWaterType.None) return false;
        if (!IsFreezableWater(tile)) return false;
        if ((tile.freezeTarget <= 0.001f && tile.freezeAmount <= 0.001f) || HasWaterFreezeVisuals(tile)) return false;
        if (ClimateManager.Instance == null || planetGenerator == null) return false;
        if (ClimateManager.Instance.GetSeasonForPlanet(planetGenerator.planetIndex) != Season.Winter) return false;
        return true;
    }

    private void SyncFrozenWaterTerrainOverrides()
    {
        if (planetGenerator == null || planetGenerator.data == null)
            return;

        var solidNow = new HashSet<int>();
        var changedTiles = new List<int>();

        foreach (var kvp in planetGenerator.data)
        {
            if (!IsSolidFrozenWater(kvp.Value))
                continue;

            solidNow.Add(kvp.Key);
            if (!_solidFrozenWaterTiles.Contains(kvp.Key))
                changedTiles.Add(kvp.Key);
        }

        foreach (int tileIndex in _solidFrozenWaterTiles)
        {
            if (!solidNow.Contains(tileIndex))
                changedTiles.Add(tileIndex);
        }

        if (changedTiles.Count > 0)
            UpdateTerrainDataTexturesForTiles(changedTiles);

        _solidFrozenWaterTiles.Clear();
        foreach (int tileIndex in solidNow)
            _solidFrozenWaterTiles.Add(tileIndex);
    }

    private void RebuildSeasonalWaterVisuals()
    {
        if (chunks != null)
            StartCoroutine(BuildAllWaterMeshesCoroutine());

        if (enableContinuousRiverSurface)
            StartCoroutine(BuildContinuousRiverSurfaceMeshCoroutine());
    }

    private System.Collections.IEnumerator UpdateFreezeTargetMasksCoroutine()
    {
        if (chunks == null) yield break;

        int lutWidth  = bakeResult.width  > 0 ? bakeResult.width  : textureWidth;
        int lutHeight = bakeResult.height > 0 ? bakeResult.height : textureHeight;

        Debug.Log($"[HexMapChunkManager] UpdateFreezeTargetMasksCoroutine started. LUT={lutWidth}x{lutHeight}, chunks={chunksX}x{chunksZ}, seasonMask={seasonMaskWidth}x{seasonMaskHeight}");

        int processed = 0;
        int chunksUpdated = 0;
        for (int x = 0; x < chunksX; x++)
        {
            for (int z = 0; z < chunksZ; z++)
            {
                var chunk = chunks[x, z];
                if (chunk == null) continue;

                chunk.UpdateFreezeTargetMask(
                    lutWidth,
                    lutHeight,
                    seasonMaskWidth,
                    seasonMaskHeight,
                    bakeResult.lut,
                    planetGenerator);

                chunksUpdated++;
                processed++;
                if (processed >= chunksPerBatch)
                {
                    processed = 0;
                    yield return null;
                }
            }
        }

        Debug.Log($"[HexMapChunkManager] UpdateFreezeTargetMasksCoroutine finished. {chunksUpdated} chunks updated.");

        // Ghost column property blocks inherit the freeze mask automatically because
        // UpdateFreezeTargetMask writes to the same MaterialPropertyBlock that
        // CopySeasonMaskToGhostColumn (called from UpdateGhostSeasonMasks) copies.
        UpdateGhostSeasonMasks();
        _freezeMaskCoroutine = null;
    }


    private float _iceAge;
    private Vector4[] _paramsPushed;

    /// <summary>The ice age whitens the warm biomes over a few seconds and gives them back their color afterwards.</summary>
    private void UpdateIceAge(bool on)
    {
        float target = on ? 1f : 0f;
        if (biomeParamsArray == null || biomeVisualDatabase?.biomes == null || sharedMaterial == null) return;
        bool rebuilt = !ReferenceEquals(_paramsPushed, biomeParamsArray); // the surfaces were built again, with the usual snow
        if (Mathf.Approximately(_iceAge, target) && (!rebuilt || target == 0f)) { _paramsPushed = biomeParamsArray; return; }
        _iceAge = Mathf.MoveTowards(_iceAge, target, Time.deltaTime / Mathf.Max(globalSnowTransitionDuration, 0.01f));
        _paramsPushed = biomeParamsArray;
        for (int i = 0; i < biomeParamsArray.Length && i < biomeVisualDatabase.biomes.Count; i++)
        {
            var entry = biomeVisualDatabase.biomes[i];
            if (entry == null || entry.isWaterBiome) continue;
            float usual = entry.winterResponse.snow;
            biomeParamsArray[i].y = Mathf.Lerp(usual, Mathf.Max(usual, ClimateManager.IceAgeSnow(entry.biome)), _iceAge);
        }
        sharedMaterial.SetVectorArray("_BiomeParams", biomeParamsArray);
    }

    private void UpdateSnow()
    {
        Season season = Season.Spring;
        var cm = ClimateManager.Instance;
        if (cm != null)
        {
            int pIndex = planetGenerator != null ? planetGenerator.planetIndex
                : (GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : 0);
            season = cm.GetSeasonForPlanet(pIndex);
        }

        UpdateIceAge(cm != null && cm.IsWinterForced);

        float newTarget = season == Season.Winter ? 1f : 0f;
        bool targetChanged = !Mathf.Approximately(newTarget, _targetGlobalSnowAmount);
        _targetGlobalSnowAmount = newTarget;

        if (targetChanged && newTarget > 0f && !enableSeasonMasks)
        {
            enableSeasonMasks = true;
            UpdateSeasonMasksBatched(season, chunksPerBatch);
        }

        // Unity keeps global shader values between games, so the plants would still wear the snow of the last one.
        Shader.SetGlobalFloat(_GlobalSnowAmountID, _currentGlobalSnowAmount);
        if (!targetChanged && Mathf.Approximately(_currentGlobalSnowAmount, _targetGlobalSnowAmount))
            return;

        _currentGlobalSnowAmount = Mathf.MoveTowards(
            _currentGlobalSnowAmount,
            _targetGlobalSnowAmount,
            Time.deltaTime / Mathf.Max(globalSnowTransitionDuration, 0.01f));

        globalSnowAmount = _currentGlobalSnowAmount;

        if (sharedMaterial != null)
        {
            sharedMaterial.SetFloat(_GlobalSnowAmountID, _currentGlobalSnowAmount);
        }

        Shader.SetGlobalFloat(_GlobalSnowAmountID, _currentGlobalSnowAmount);
    }

    private void UpdateSeasonMasksForCurrentSeason()
    {
        if (!enableSeasonMasks) return;
        if (planetGenerator == null) return;
        var climateManager = GameManager.Instance != null
            ? GameManager.Instance.GetClimateManager(planetGenerator.planetIndex)
            : ClimateManager.Instance;
        if (climateManager == null) return;

        UpdateSeasonMasksBatched(climateManager.GetSeasonForPlanet(planetGenerator.planetIndex), chunksPerBatch);
    }

    private void UpdateSeasonMasksForSeason(Season season)
    {
        if (!enableSeasonMasks) return;
        if (planetGenerator == null || chunks == null || bakeResult.lut == null) return;
        if (seasonMaskWidth <= 0 || seasonMaskHeight <= 0) return;

        int lutWidth = bakeResult.width > 0 ? bakeResult.width : textureWidth;
        int lutHeight = bakeResult.height > 0 ? bakeResult.height : textureHeight;

        var climateManager = GameManager.Instance != null
            ? GameManager.Instance.GetClimateManager(planetGenerator.planetIndex)
            : ClimateManager.Instance;
        if (climateManager == null) return;

        for (int x = 0; x < chunksX; x++)
        {
            for (int z = 0; z < chunksZ; z++)
            {
                var chunk = chunks[x, z];
                if (chunk == null) continue;

                chunk.UpdateSeasonMask(
                    lutWidth,
                    lutHeight,
                    seasonMaskWidth,
                    seasonMaskHeight,
                    bakeResult.lut,
                    planetGenerator,
                    climateManager,
                    season);
            }
        }

        UpdateGhostSeasonMasks();
    }

    // Batched coroutine for updating season masks to avoid frame spikes.
    private Coroutine _seasonMaskCoroutine = null;

    public void UpdateSeasonMasksBatched(Season season, int chunksPerFrame = 2)
    {
        if (!enableSeasonMasks) return;
        if (planetGenerator == null || chunks == null || bakeResult.lut == null) return;

        if (_seasonMaskCoroutine != null)
        {
            StopCoroutine(_seasonMaskCoroutine);
            _seasonMaskCoroutine = null;
        }
        _seasonMaskCoroutine = StartCoroutine(UpdateSeasonMasksForSeasonCoroutine(season, chunksPerFrame));
    }

    private System.Collections.IEnumerator UpdateSeasonMasksForSeasonCoroutine(Season season, int chunksPerFrame)
    {
        if (chunks == null) yield break;
        if (chunksPerFrame <= 0) chunksPerFrame = 1;

        int lutWidth = bakeResult.width > 0 ? bakeResult.width : textureWidth;
        int lutHeight = bakeResult.height > 0 ? bakeResult.height : textureHeight;

        var climateManager = GameManager.Instance != null
            ? GameManager.Instance.GetClimateManager(planetGenerator.planetIndex)
            : ClimateManager.Instance;
        if (climateManager == null) yield break;

        int processed = 0;
        for (int x = 0; x < chunksX; x++)
        {
            for (int z = 0; z < chunksZ; z++)
            {
                var chunk = chunks[x, z];
                if (chunk == null) continue;

                chunk.UpdateSeasonMask(
                    lutWidth,
                    lutHeight,
                    seasonMaskWidth,
                    seasonMaskHeight,
                    bakeResult.lut,
                    planetGenerator,
                    climateManager,
                    season);

                processed++;
                if (processed >= chunksPerFrame)
                {
                    processed = 0;
                    yield return null;
                }
            }
        }

        UpdateGhostSeasonMasks();
        _seasonMaskCoroutine = null;
    }

    /// <summary>
    /// Mark a specific tile as changed and refresh its chunk.
    /// Call this when tile data changes (biome, elevation, etc.)
    /// </summary>
    (int shape, int water, int range)[] geometryStamps;
    (int shape, int water, int range) GeometryStamp(int index)
    {
        if (!TryGetTile(index,out var t)) return default;
        return (System.HashCode.Combine(t.isLand,t.elevation,t.elevationTier,t.isHill,t.visualRelief01,t.cliffEdgeMask,t.cliffHigherSideMask,
                    t.isMountain ? t.biome : Biome.Plains),
                System.HashCode.Combine(t.waterType,t.isRiver,t.isLake,t.waterElevation,t.renderedRiverSurface01,t.riverDownstreamTile,t.riverFlowDirXZ,t.originalElevation),
                System.HashCode.Combine(t.mountainRangeProfile01,t.mountainRangeId,t.mountainRidgeDirectionXZ));
    }

    void CaptureGeometryStamps()
    {
        geometryStamps = new (int,int,int)[grid.TileCount];
        for (int i=0;i<geometryStamps.Length;++i) geometryStamps[i] = GeometryStamp(i);
    }

    bool GeometryChanged(int index)
    {
        if (geometryStamps == null || (uint)index >= (uint)geometryStamps.Length) return true;
        var next = GeometryStamp(index);
        if (next == geometryStamps[index]) return false;
        geometryStamps[index] = next;
        return true;
    }

    public void MarkTileDirty(int tileIndex)
    {
        UpdateTerrainDataTexturesForTile(tileIndex);
        RefreshEnvironment(tileIndex,true);
        HexEdgeTraversal.InvalidateAccessibility();
        if (!GeometryChanged(tileIndex)) return;
        WaitForGroundWorkers();
        _geographicalRefreshPending = true;
        _riverCourses = null;
        bool geographical = UsesGeographicalElevation;
        InvalidateGeographicalElevation();
        if (_regionalReliefCached != null && tileIndex >= 0 && tileIndex < _regionalReliefCached.Length)
            _regionalReliefCached[tileIndex] = false;


        if (tileToChunk.TryGetValue(tileIndex, out HexMapChunk chunk))
        {
            chunk.MarkTileDirty(tileIndex);
            MarkNeighborTerrainChunksDirty(tileIndex);
            if (geographical) MarkGeographicalChunksDirty(new[] { tileIndex });
            // Also update the chunk's season mask so seasonal visuals stay in sync
            try
            {
                if (planetGenerator != null && bakeResult.lut != null && seasonMaskWidth > 0 && seasonMaskHeight > 0)
                {
                    var climateManager = GameManager.Instance != null
                        ? GameManager.Instance.GetClimateManager(planetGenerator.planetIndex)
                        : ClimateManager.Instance;
                    if (climateManager != null)
                    {
                        Season s = climateManager.GetSeasonForPlanet(planetGenerator.planetIndex);
                        int lutWidth = bakeResult.width > 0 ? bakeResult.width : textureWidth;
                        int lutHeight = bakeResult.height > 0 ? bakeResult.height : textureHeight;
                        chunk.UpdateSeasonMask(lutWidth, lutHeight, seasonMaskWidth, seasonMaskHeight, bakeResult.lut, planetGenerator, climateManager, s);
                        UpdateGhostSeasonMasks();
                    }
                }
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[HexMapChunkManager] Failed to update season mask for chunk after tile dirty: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Compatibility entry point for callers that need to refresh baked terrain after tile data changes.
    /// </summary>
    public void RebakeBakedTerrainForTile(int tileIndex)
    {
        MarkTileDirty(tileIndex);
    }

    /// <summary>
    /// Rebuild water + foam meshes for the chunk containing <paramref name="tileIndex"/>.
    /// Use this when a tile's water-ness changes (e.g. becomes Coast/Seas/Ocean/Lake/River) after the initial build.
    /// </summary>
    public void RebuildWaterForTile(int tileIndex)
    {
        if (chunks == null || planetGenerator == null) return;
        if (!tileToChunk.TryGetValue(tileIndex, out HexMapChunk chunk) || chunk == null) return;

        BuildWaterMeshForChunk(chunk, out _, out _, out _);
        BuildShoreDistanceField();
        // Foam removed
        // Rivers are rendered as a single continuous mesh when enabled.
        // Rebuild the whole river surface if a river tile changed (cheap at low SDF resolution).
        if (enableContinuousRiverSurface)
        {
            try
            {
                if (planetGenerator.data.TryGetValue(tileIndex, out var td) &&
                    (td.waterType == TileWaterType.River
                     || (continuousWaterIncludesLakes && td.waterType == TileWaterType.Lake)
                     || (continuousWaterIncludesOcean && td.waterType == TileWaterType.Ocean)))
                    StartCoroutine(BuildContinuousRiverSurfaceMeshCoroutine());
            }
            catch { /* ignore */ }
        }
        if (ghostColumnsCreated)
        {
            RefreshWaterCopy(ghostColumnsLeft[chunk.ColumnIndex]);
            RefreshWaterCopy(ghostColumnsRight[chunk.ColumnIndex]);
        }
        void RefreshWaterCopy(Transform column)
        {
            if (!column || chunk.ChunkZ >= column.childCount) return;
            var copy = column.GetChild(chunk.ChunkZ);
            var water = copy.Find("Water");
            if (water) { water.gameObject.SetActive(false); water.name = "Retired water"; Destroy(water.gameObject); }
            CopyChildMeshToGhost(chunk.transform,copy,"Water",waterMaterial);
        }
    }

    /// <summary>
    /// Mark multiple tiles as changed.
    /// </summary>
    public void MarkTilesDirty(IEnumerable<int> tileIndices)
    {
        var changed = tileIndices as IList<int> ?? tileIndices.ToList();
        UpdateTerrainDataTexturesForTiles(changed);
        foreach (int index in changed) RefreshEnvironment(index,true);
        HexEdgeTraversal.InvalidateAccessibility();
        var tileList = changed.Where(GeometryChanged).ToList();
        if (tileList.Count == 0) return;
        WaitForGroundWorkers();
        _geographicalRefreshPending = true;
        _riverCourses = null;
        bool geographical = UsesGeographicalElevation;
        InvalidateGeographicalElevation();
        if (_regionalReliefCached != null)
            foreach (int index in tileList)
                if (index >= 0 && index < _regionalReliefCached.Length)
                    _regionalReliefCached[index] = false;


        HashSet<HexMapChunk> affectedChunks = new HashSet<HexMapChunk>();

        foreach (int idx in tileList)
        {
            if (tileToChunk.TryGetValue(idx, out HexMapChunk chunk))
            {
                affectedChunks.Add(chunk);
                if (grid != null && idx >= 0 && idx < grid.TileCount)
                    foreach (int neighbor in grid.neighbors[idx])
                        if (tileToChunk.TryGetValue(neighbor, out HexMapChunk neighborChunk))
                            affectedChunks.Add(neighborChunk);
            }
        }

        foreach (var chunk in affectedChunks)
        {
            chunk.MarkDirty();
        }
        if (geographical) MarkGeographicalChunksDirty(tileList);

        if (enableSeasonMasks)
        {
            // Update season masks for affected chunks so seasonal overlays reflect tile changes
            try
            {
                if (planetGenerator != null && bakeResult.lut != null && seasonMaskWidth > 0 && seasonMaskHeight > 0)
                {
                    var climateManager = GameManager.Instance != null
                        ? GameManager.Instance.GetClimateManager(planetGenerator.planetIndex)
                        : ClimateManager.Instance;
                    if (climateManager != null)
                    {
                        Season s = climateManager.GetSeasonForPlanet(planetGenerator.planetIndex);
                        int lutWidth = bakeResult.width > 0 ? bakeResult.width : textureWidth;
                        int lutHeight = bakeResult.height > 0 ? bakeResult.height : textureHeight;
                        foreach (var chunk in affectedChunks)
                        {
                            if (chunk == null) continue;
                            chunk.UpdateSeasonMask(lutWidth, lutHeight, seasonMaskWidth, seasonMaskHeight, bakeResult.lut, planetGenerator, climateManager, s);
                        }
                        UpdateGhostSeasonMasks();
                    }
                }
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[HexMapChunkManager] Failed to update season masks for affected chunks: {ex.Message}");
            }
        }
    }

    private void MarkGeographicalChunksDirty(IEnumerable<int> tiles)
    {
        if (grid == null) return;
        _geographicalRefreshPending = true;
        var visited = new HashSet<int>();
        var mountains = new HashSet<int>();
        var queue = new Queue<(int tile, int distance)>();
        var mountainQueue = new Queue<int>();
        foreach (int tile in tiles)
            if (tile >= 0 && tile < grid.TileCount && visited.Add(tile)) queue.Enqueue((tile, 0));
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (tileToChunk.TryGetValue(current.tile, out var chunk) && chunk != null) chunk.MarkDirty();
            if (TryGetTile(current.tile, out var tile) && Style.modularMountains && tile.isLand &&
                tile.elevationTier == ElevationTier.Mountain && mountains.Add(current.tile))
                mountainQueue.Enqueue(current.tile);
            if (current.distance >= 5) continue;
            foreach (int neighbor in grid.neighbors[current.tile])
                if (neighbor >= 0 && neighbor < grid.TileCount && visited.Add(neighbor))
                    queue.Enqueue((neighbor, current.distance + 1));
        }
        while (mountainQueue.Count > 0)
        {
            int current = mountainQueue.Dequeue();
            if (tileToChunk.TryGetValue(current, out var chunk) && chunk != null) chunk.MarkDirty();
            foreach (int neighbor in grid.neighbors[current])
            {
                if (tileToChunk.TryGetValue(neighbor, out var adjacentChunk) && adjacentChunk != null) adjacentChunk.MarkDirty();
                if (neighbor >= 0 && neighbor < grid.TileCount && TryGetTile(neighbor, out var tile) &&
                    tile.isLand && tile.elevationTier == ElevationTier.Mountain && mountains.Add(neighbor))
                    mountainQueue.Enqueue(neighbor);
            }
        }
    }

    private void MarkNeighborTerrainChunksDirty(int tileIndex)
    {
        if (grid == null || tileIndex < 0 || tileIndex >= grid.TileCount) return;
        foreach (int neighbor in grid.neighbors[tileIndex])
            if (tileToChunk.TryGetValue(neighbor, out HexMapChunk chunk))
                chunk.MarkDirty();
    }

    /// <summary>
    /// Rebuild the baked texture (e.g., after terrain changes).
    /// </summary>
    public void RebakeTexture()
    {
        if (planetGenerator == null) return;

        BakeTexture();
        BuildBiomeVisualMaps();

        ApplyActiveBiomeTerrainMaterialSettings();
    }

    /// <summary>
    /// Get the chunk containing a specific tile.
    /// </summary>
    public HexMapChunk GetChunkForTile(int tileIndex)
    {
        tileToChunk.TryGetValue(tileIndex, out HexMapChunk chunk);
        return chunk;
    }

    /// <summary>
    /// Clean up all chunks.
    /// </summary>
    public void DestroyAllChunks()
    {
        ReleaseEnvironment();
        if (vegetationRenderer != null)
            vegetationRenderer.ClearVegetation();
        mountainVisualRenderer?.ClearVisuals();

        // Release GPU resources allocated by this manager (textures, arrays, RTs, buffers)
        ReleaseGpuResources();

        // Destroy ghost columns first
        DestroyGhostColumns();

        if (chunks != null)
        {
            for (int x = 0; x < chunks.GetLength(0); x++)
            {
                for (int z = 0; z < chunks.GetLength(1); z++)
                {
                    if (chunks[x, z] != null)
                    {
                        DestroyImmediate(chunks[x, z].gameObject);
                    }
                }
            }
            chunks = null;
        }

        if (columnParents != null)
        {
            foreach (var col in columnParents)
            {
                if (col != null) DestroyImmediate(col.gameObject);
            }
            columnParents = null;
        }

        terrainPickingReady = false;

        if (waterPickingCollider != null)
        {
            DestroyImmediate(waterPickingCollider.gameObject);
            waterPickingCollider = null;
        }

        if (orbitPickingCollider != null)
        {
            DestroyImmediate(orbitPickingCollider.gameObject);
            orbitPickingCollider = null;
        }

        if (sharedMaterial != null)
        {
            DestroyImmediate(sharedMaterial);
            sharedMaterial = null;
        }

        tileToChunk.Clear();
        // Clear wrap registry
        _wrapRegistryByColumn?.Clear();
        _objectToColumn?.Clear();
        _ghostObjects?.Clear();
        _ghostLeftSourceCols?.Clear();
        _ghostRightSourceCols?.Clear();
    }

    /// <summary>
    /// Explicitly release GPU/native resources held by this manager.
    /// Call this before unloading or switching planets to free VRAM and native memory.
    /// </summary>
    public void ReleaseGpuResources()
    {
        // Clear textures from material so shader doesn't hold native refs
        if (sharedMaterial != null)
        {
            sharedMaterial.SetTexture("_BiomeAlbedoArray", null);
            sharedMaterial.SetTexture("_BiomeNormalArray", null);
            sharedMaterial.SetTexture("_BiomeMaskArray", null);
            sharedMaterial.SetTexture("_SurfaceEmissiveArray", null);
            sharedMaterial.SetTexture("_BiomeHeightArray", null);
            sharedMaterial.SetTexture("_BiomeIndexMap", null);
            sharedMaterial.SetTexture("_HillMaskTex", null);
            sharedMaterial.SetFloat("_EnableHillRockPatches", 0f);
            sharedMaterial.SetTexture("_BiomeSurfaceMapTex", null);
            sharedMaterial.SetTexture("_BiomeEmissiveMapTex", null);
            sharedMaterial.SetTexture("_LUT", null);
            sharedMaterial.SetTexture("_SliceToBiomeMap", null);
            sharedMaterial.SetFloat("_CliffSliceCount", 0f);
        }

        // Destroy Texture2DArray / Texture2D resources
        if (biomeAlbedoArray != null) { UnityEngine.Object.DestroyImmediate(biomeAlbedoArray); biomeAlbedoArray = null; }
        if (biomeNormalArray != null) { UnityEngine.Object.DestroyImmediate(biomeNormalArray); biomeNormalArray = null; }
        if (biomeMaskArray != null) { UnityEngine.Object.DestroyImmediate(biomeMaskArray); biomeMaskArray = null; }
        if (biomeEmissiveArray != null) { UnityEngine.Object.DestroyImmediate(biomeEmissiveArray); biomeEmissiveArray = null; }

        // IMPORTANT:
        // Cliff arrays are typically assigned in the inspector as project assets (serialized fields).
        // Destroying them here breaks cliffs at runtime after any rebuild/unload cycle.
        // We only clear the material bindings above; we do NOT destroy or null the serialized refs.

        if (biomeIndexMap != null) { UnityEngine.Object.DestroyImmediate(biomeIndexMap); biomeIndexMap = null; }
        if (hillMaskMap != null) { UnityEngine.Object.DestroyImmediate(hillMaskMap); hillMaskMap = null; }
        if (biomeSurfaceMapTexture != null) { UnityEngine.Object.DestroyImmediate(biomeSurfaceMapTexture); biomeSurfaceMapTexture = null; }
        if (biomeEmissiveMapTexture != null) { UnityEngine.Object.DestroyImmediate(biomeEmissiveMapTexture); biomeEmissiveMapTexture = null; }
        if (lutTexture != null) { UnityEngine.Object.DestroyImmediate(lutTexture); lutTexture = null; }
        if (sliceToBiomeMap != null) { UnityEngine.Object.DestroyImmediate(sliceToBiomeMap); sliceToBiomeMap = null; }
        campaignStyleGeneration++;
        if (campaignSliceAverageTex != null) { UnityEngine.Object.DestroyImmediate(campaignSliceAverageTex); campaignSliceAverageTex = null; }
        if (orbitOverlayMaterial != null) { UnityEngine.Object.DestroyImmediate(orbitOverlayMaterial); orbitOverlayMaterial = null; }
        if (orbitOverlayObj != null) { UnityEngine.Object.DestroyImmediate(orbitOverlayObj); orbitOverlayObj = null; }
        if (waterSurfaceOverlayMaterial != null) { UnityEngine.Object.DestroyImmediate(waterSurfaceOverlayMaterial); waterSurfaceOverlayMaterial = null; }
        if (waterSurfaceOverlayObj != null) { UnityEngine.Object.DestroyImmediate(waterSurfaceOverlayObj); waterSurfaceOverlayObj = null; }

        // Release RenderTextures from bakeResult (if present)
        try
        {
            if (bakeResult.texture != null) { bakeResult.texture.Release(); UnityEngine.Object.DestroyImmediate(bakeResult.texture); bakeResult.texture = null; }
        }
        catch { }
        try
        {
            if (bakeResult.heightmap != null) { bakeResult.heightmap.Release(); UnityEngine.Object.DestroyImmediate(bakeResult.heightmap); bakeResult.heightmap = null; }
        }
        catch { }
        try
        {
            if (bakeResult.normalmap != null) { bakeResult.normalmap.Release(); UnityEngine.Object.DestroyImmediate(bakeResult.normalmap); bakeResult.normalmap = null; }
        }
        catch { }

        // Clear cached GPU resources in the baker (compute buffers, cached arrays)
        try { PlanetTextureBaker.ClearAllCaches(); } catch { }
    }

    #endregion

    private void OnDestroy()
    {
        ShowSceneLighting(false);
        if (_sceneLightingProfile != null)
        {
            foreach (var component in _sceneLightingProfile.components) CoreUtils.Destroy(component);
            CoreUtils.Destroy(_sceneLightingProfile);
        }
        CancelPendingLutBuild();
        // OnDisable handles event unsubscription; clean up overlay and chunks here
        if (overlayTileSystem != null)
        {
            overlayTileSystem.OnFogChanged -= HandleFogChanged;
            overlayTileSystem.OnMergedFogRebuilt -= HandleMergedFogRebuilt;
            overlayTileSystem = null;
        }

        DestroyAllChunks();
        DestroyShoreDistanceField();
    }

#if UNITY_EDITOR
    [ContextMenu("Force Rebuild Chunks")]
    private void ForceRebuild()
    {
        var gen = GameManager.Instance?.GetCurrentPlanetGenerator();
        if (gen != null)
        {
            BuildChunks(gen);
        }
    }
#endif
}
