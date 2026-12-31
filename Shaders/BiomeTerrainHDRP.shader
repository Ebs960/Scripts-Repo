Shader "Custom/BiomeTerrainHDRP"
{
    Properties
    {
        [Header(Biome Texture Arrays)]
        _BiomeAlbedoArray ("Biome Albedo Array", 2DArray) = "" {}
        _BiomeNormalArray ("Biome Normal Array", 2DArray) = "" {}
        _BiomeMaskArray ("Biome Mask Array", 2DArray) = "" {}
        _SurfaceEmissiveArray ("Surface Emissive Array", 2DArray) = "" {}
        _BiomeHeightArray ("Biome Height Array", 2DArray) = "" {}

        [Header(Index and Height Maps)]
        _BiomeIndexMap ("Biome Index Map (RFloat slice index)", 2D) = "black" {}
        [HideInInspector] _HillMaskTex ("Hill Mask", 2D) = "black" {}
        _LUT ("Tile Index LUT", 2D) = "black" {}

        [Header(Biome Data Textures)]
        _BiomeSurfaceMapTex ("Biome Surface Map (start,count,surface,forced)", 2D) = "black" {}
        _BiomeEmissiveMapTex ("Biome Emissive Map (RGB=tint, A=intensity)", 2D) = "black" {}
        _TileSeasonMask ("Tile Season Mask (R=snow,G=wet,B=dry)", 2D) = "white" {}
        _TileSeasonMask_TexSize ("Tile Season Mask TexSize", Vector) = (0,0,0,0)
        _TileSeasonMask_ST ("Tile Season Mask ST", Vector) = (1,1,0,0)
        [HideInInspector] _GroundAlbedo ("Campaign ground", 2DArray) = "" {}
        [HideInInspector] _GroundNormal ("Ground XY", 2DArray) = "" {}
        [HideInInspector] _GroundMask ("Ground MAHS", 2DArray) = "" {}
        [HideInInspector] _EnvironmentMap ("Environment", 2D) = "black" {}
        [HideInInspector] _ShoreKinds ("Shore environment", 2D) = "black" {}
        [HideInInspector] _MovementEdges ("Movement edges", 2D) = "black" {}
        [HideInInspector] _LandBankDistanceTex ("Land Bank Distance", 2D) = "white" {}
        [HideInInspector] _LandBankArea ("Land Bank Area", Vector) = (0,0,0,0)
        [HideInInspector] _LandBankWidth ("Land Bank Width", Float) = 0
        [HideInInspector] _LandBankStrength ("Land Bank Strength", Float) = 0
        [HideInInspector] _LandBankColor ("Land Bank Color", Color) = (0.69,0.62,0.46,1)
        [HideInInspector] _LandBankSand ("Land Bank Sand (slice, tiling)", Vector) = (-1,1,0,0)

        [Header(Frozen Water)]
        _FreezeMaskTex ("Freeze Mask (R=freeze,G=lake,B=river)", 2D) = "black" {}
        _FreezeMask_ST ("Freeze Mask ST", Vector) = (1,1,0,0)
        _FreezeProgress ("Freeze Progress", Range(0, 1)) = 0
        _IceAlbedoArray ("Ice Albedo Array", 2DArray) = "" {}
        _IceNormalArray ("Ice Normal Array", 2DArray) = "" {}
        _IceMaskArray ("Ice Mask Array", 2DArray) = "" {}
        _IceHeightArray ("Ice Height Array", 2DArray) = "" {}
        _LakeIceTint ("Lake Ice Tint", Color) = (1,1,1,1)
        _RiverIceTint ("River Ice Tint", Color) = (1,1,1,1)
        _LakeIceTiling ("Lake Ice Tiling", Range(0.01, 200)) = 8.0
        _RiverIceTiling ("River Ice Tiling", Range(0.01, 200)) = 12.0
        _IceSliceCount ("Ice Slice Count", Float) = 0
        _IceNormalStrength ("Ice Normal Strength", Range(0, 3)) = 1.0
        _IceSmoothness ("Ice Smoothness", Range(0, 1)) = 0.85
        _IceMetallic ("Ice Metallic", Range(0, 1)) = 0.0
        _FreezeOpaqueThreshold ("Freeze Opaque Threshold", Range(0.5, 1)) = 0.9

        [Header(Displacement)]
        _BiomeNormalStrength ("Biome Normal Strength", Range(0, 5)) = 1.0

        [Header(Triplanar)]
        _TriTiling ("Triplanar Tiling", Range(0.01, 5)) = 1.15
        _TriBlend ("Triplanar Blend Sharpness", Range(1, 50)) = 5.0
        _UseTriplanar ("Use Triplanar", Float) = 1

        [Header(Map Dimensions)]
        _MapWidth ("Map Width", Float) = 100
        _MapHeight ("Map Height", Float) = 100
        _BiomeCount ("Biome Count", Float) = 32
        _TotalSlices ("Total Texture Slices", Float) = 32

        [Header(Global Modifiers)]
        _GlobalSnowAmount ("Global Snow Amount", Range(0, 1)) = 0
        [Toggle] _EnableSeasonalSnow ("Enable Seasonal Snow", Float) = 1
        [Toggle] _EnableWetnessVisuals ("Enable Wetness Visuals", Float) = 1
        [Toggle] _EnableFreezeVisuals ("Enable Freeze Visuals", Float) = 1
        [Toggle] _EnableSeasonalColorVariation ("Enable Seasonal Color Variation", Float) = 1
        [Toggle] _EnableTerrainHighlights ("Enable Terrain Highlights", Float) = 1
        [Toggle] _ForceRawTerrainAlbedo ("Force Raw Terrain Albedo (Development)", Float) = 0
        _SeasonalColorStrength ("Seasonal Color Strength", Range(0, 0.25)) = 0.08
        _WetAlbedoDarkenMaximum ("Maximum Wet Albedo Darkening", Range(0, 0.10)) = 0.10
        _GlobalWetness ("Global Wetness (legacy, unused)", Range(0, 1)) = 0
        _MetallicMultiplier ("Global Metallic Multiplier", Range(0, 2)) = 1.0
        _AOIntensity ("Global AO Intensity", Range(0, 2)) = 1.0
        _SmoothnessMultiplier ("Global Smoothness Multiplier", Range(0, 2)) = 1.0
        _SnowColor ("Snow Color", Color) = (0.92, 0.93, 0.96, 1)
        _SnowSmoothness ("Snow Smoothness", Range(0, 1)) = 0.3

        [Header(Overlays)]
        _MapModeOverlay ("Campaign Map Mode Overlay", 2D) = "black" {}
        _EnableMapMode ("Enable Campaign Map Mode", Float) = 0

        [Header(Per Biome Lookup)]
        _SliceToBiomeMap ("Slice To Biome Map", 2D) = "black" {}

        [Header(Hex Grid Overlay)]
        _ShowHexGrid ("Show Hex Grid", Float) = 0
        _HexGridColor ("Hex Grid Color", Color) = (0, 0, 0, 1)
        _HexGridWidth ("Hex Grid Width (texels)", Range(0.1, 8)) = 1.0
        _HexGridFadeDistance ("Hex Grid Fade Distance", Range(0, 1000)) = 200

        [Header(Tile Highlight)]
        _HighlightTileIndex ("Highlight Tile Index", Float) = -1
        _HighlightColor ("Highlight Color", Color) = (1, 1, 0, 1)

        // ============== NEW PROPERTIES ==============

        [Header(Deserts)]
        _DesertSand ("Biome Number, Ripples, Drifting Sand", Vector) = (2, 1, 1, 0)

        _SurfaceHeightScale ("Surface Height Scale", Range(0, 2)) = 0.05

        

        [Header(Biome Blending)]
        _BiomeBlendRadius ("Biome Blend Radius (texels)", Range(0, 16)) = 4.0
        [HideInInspector] _BiomeBlendWrap ("Wrap Biome Blend", Float) = 0

        [Header(Snow Detail)]
        _SnowNormalStrength ("Snow Normal Strength", Range(0, 2)) = 0.5
        _SnowNormalTiling ("Snow Normal Tiling", Range(0.1, 20)) = 5.0
        _SnowSparkleStrength ("Snow Sparkle Strength", Range(0, 1)) = 0.3
        
        [Header(Wetness)]
        _WetNormalStrength ("Wet Normal Strength", Range(0, 2)) = 0.35
        _WetNormalTiling ("Wet Normal Tiling", Range(0.1, 20)) = 8.0
        _WetSmoothnessBoost ("Wet Smoothness Boost", Range(0, 1)) = 0.5
        _WetAlbedoDarken ("Wet Albedo Darken", Range(0, 1)) = 0.5

        [Header(Distance LOD)]
        _TriplanarLODStart ("Triplanar LOD Start Distance", Range(0, 200)) = 50.0
        _TriplanarLODEnd ("Triplanar LOD End Distance", Range(0, 500)) = 150.0

        [Header(Tessellation)]
        [Toggle(_TESSELLATION_ON)] _EnableTessellation ("Enable Tessellation", Float) = 0
        _TessellationFactor ("Tessellation Factor", Range(1, 64)) = 8.0
        _TessellationFadeStart ("Tessellation Fade Start", Range(0, 200)) = 10.0
        _TessellationFadeEnd ("Tessellation Fade End", Range(0, 500)) = 100.0
        
        [Header(Cliff Overlay)]
        _CliffAlbedoArray ("Cliff Albedo Array", 2DArray) = "" {}
        _CliffNormalArray ("Cliff Normal Array", 2DArray) = "" {}
        // Preview fallbacks (regular 2D textures) - visible in older Unity inspectors
        _CliffAlbedoPreview ("Cliff Albedo Preview (fallback)", 2D) = "white" {}
        _CliffNormalPreview ("Cliff Normal Preview (fallback)", 2D) = "bump" {}
        _CliffTiling ("Cliff Tiling", Range(0.1, 200)) = 12.0
        _CliffStrength ("Cliff Strength", Range(0,10)) = 1.0
        _CliffSlopeThreshold ("Cliff Slope Threshold", Range(0,1)) = 0.5
        _CliffSlopeBlend ("Cliff Slope Blend", Range(0,10)) = 0.2
        _CliffSliceCount ("Cliff Slice Count", Float) = 1

        [Header(Hill Exposed Rock)]
        _EnableHillRockPatches ("Enable Hill Rock Patches", Float) = 0
        _HillRockCoverage ("Hill Rock Coverage", Range(0,1)) = 0.2
        _HillRockBlend ("Hill Rock Blend", Range(0,1)) = 0.35
        _HillRockNormal ("Hill Rock Normal", Range(0,1)) = 0.35
        _HillRockPatchScale ("Hill Rock Patch Scale", Float) = 10
        _HillRockNoise ("Hill Rock Noise", Range(0,1)) = 0.55
        _HillRockSlope ("Hill Rock Slope", Range(0,1)) = 0.3
        _HillRockSoftness ("Hill Rock Softness", Range(0.01,1)) = 0.18
        _HillRockSeed ("Hill Rock Seed", Float) = 2718
        _HillRockWrapPeriod ("Hill Rock Wrap Period", Float) = 0

        [Header(Mountain Surface)]
        _EnableMountainRockBlend ("Enable Mountain Rock Blend", Float) = 1
        _MountainRockSlopeThreshold ("Mountain Rock Slope Threshold", Range(0,1)) = 0.62
        _MountainRockSlopeBlend ("Mountain Rock Slope Blend", Range(0,0.4)) = 0.14
        _MountainRockStrength ("Mountain Rock Strength", Range(0,1)) = 0.9
        _MountainRockTiling ("Mountain Rock Tiling", Range(0.01,30)) = 12
        _MountainNormalStrength ("Mountain Normal Strength", Range(0,2)) = 1
        _UseMountainTriplanar ("Use Mountain Triplanar", Float) = 1

        [Header(Fallback Lighting)]
        _FallbackSunDirectionWS ("Fallback Sun Direction WS", Vector) = (0.35, 0.85, 0.25, 0)
        _FallbackSunColor ("Fallback Sun Color", Color) = (1, 1, 1, 1)
        _FallbackSunIntensity ("Fallback Sun Intensity", Float) = 1
        _FallbackAmbient ("Fallback Ambient", Range(0, 1)) = 0.35

        [Header(Campaign Lighting)]
        _CampaignLightDirectionWS ("Campaign Light Direction WS", Vector) = (0,1,0,0)
        _CampaignLightColor ("Campaign Light Color", Color) = (1,1,1,1)
        _CampaignAmbientFloor ("Campaign Ambient Floor", Range(0,1)) = 0.64
        _CampaignDirectionalStrength ("Campaign Directional Strength", Range(0,2.5)) = 0.36
        _CampaignAOStrength ("Campaign AO Strength", Range(0,1)) = 0.30
        _CampaignSkyAmbientColor ("Campaign Sky Ambient", Color) = (1,1,1,1)
        _CampaignGroundAmbientColor ("Campaign Ground Bounce Ambient", Color) = (1,1,1,1)
        _CampaignWrapLighting ("Campaign Wrap Lighting", Range(0,1)) = 0
        _CampaignSpecularStrength ("Campaign Specular Strength", Range(0,1)) = 0
        _CampaignShadowStrength ("Campaign Sun Shadow Strength", Range(0,1)) = 0
        _CampaignHeightRange ("Height Shading (seaY, mountainY, strength, flat01)", Vector) = (0, 1, 0, 0)
        _CampaignMacroVariation ("Macro Variation (brightness, saturation, cellsX, cellsY)", Vector) = (0, 0, 16, 8)

        [Header(Campaign Terrain Style)]
        _CampaignStyleEnabled ("Campaign Style Enabled", Float) = 0
        _CampaignSliceAverageTex ("Slice Average Albedo (RGB linear, A = valid)", 2D) = "black" {}
        _CampaignGroundDetail ("Ground Detail (texture, normal, smoothness, metallic)", Vector) = (0.2, 0.2, 0.15, 0)
        _CampaignMountainDetail ("Mountain Detail (texture, normal)", Vector) = (0.4, 0.5, 0, 0)
        _CampaignDetailRatioRange ("Detail Ratio Range (min, max)", Vector) = (0.5, 1.5, 0, 0)
        _DetailFadeStart ("Detail Fade Start Distance", Float) = 40
        _DetailFadeEnd ("Detail Fade End Distance", Float) = 130
        _FarDetailMultiplier ("Far Detail Multiplier", Range(0,1)) = 0.15
        _CampaignMountainRockColor ("Mountain Rock Color", Color) = (0.56, 0.53, 0.48, 1)
        _CampaignCliffColor ("Cliff Color", Color) = (0.50, 0.46, 0.40, 1)
        _CampaignCliffBiomeInfluence ("Cliff Biome Color Influence", Range(0,1)) = 0.35
        _CampaignRockAverageColor ("Rock Average Albedo (RGB linear, A = valid)", Vector) = (0, 0, 0, 0)
        _CampaignRockSlice ("Rock Variant Slice", Float) = 0

        [Header(Debug)]
        _TerrainDebugMode ("Terrain Debug Mode", Float) = 0
    }

    HLSLINCLUDE

    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Packing.hlsl"
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

    // ===================== Texture & Sampler Declarations =====================

    TEXTURE2D_ARRAY(_BiomeAlbedoArray);    SAMPLER(sampler_BiomeAlbedoArray);
        TEXTURE2D_ARRAY(_BiomeNormalArray);    SAMPLER(sampler_BiomeNormalArray);
        TEXTURE2D_ARRAY(_BiomeMaskArray);      SAMPLER(sampler_BiomeMaskArray);
        TEXTURE2D_ARRAY(_SurfaceEmissiveArray); SAMPLER(sampler_SurfaceEmissiveArray);
        TEXTURE2D_ARRAY(_BiomeHeightArray);    SAMPLER(sampler_BiomeHeightArray);
        TEXTURE2D_ARRAY(_CliffAlbedoArray);    SAMPLER(sampler_CliffAlbedoArray);
        TEXTURE2D_ARRAY(_CliffNormalArray);    SAMPLER(sampler_CliffNormalArray);
        TEXTURE2D_ARRAY(_IceAlbedoArray);      SAMPLER(sampler_IceAlbedoArray);
        TEXTURE2D_ARRAY(_IceNormalArray);      SAMPLER(sampler_IceNormalArray);
        TEXTURE2D_ARRAY(_IceMaskArray);        SAMPLER(sampler_IceMaskArray);
        TEXTURE2D_ARRAY(_IceHeightArray);      SAMPLER(sampler_IceHeightArray);
    TEXTURE2D(_CliffAlbedoPreview);
    TEXTURE2D(_CliffNormalPreview);

    TEXTURE2D(_BiomeIndexMap);       SAMPLER(sampler_BiomeIndexMap);
    TEXTURE2D(_HillMaskTex);
    TEXTURE2D(_LUT);
    TEXTURE2D(_BiomeSurfaceMapTex);
    TEXTURE2D(_BiomeEmissiveMapTex);
    TEXTURE2D(_TileSeasonMask);
    TEXTURE2D(_FreezeMaskTex);
    TEXTURE2D(_MapModeOverlay);
    TEXTURE2D(_SliceToBiomeMap);
    TEXTURE2D(_CampaignSliceAverageTex);
    TEXTURE2D(_LandBankDistanceTex); SAMPLER(sampler_LandBankDistanceTex);

    // ===================== Uniforms =====================
    float _BiomeNormalStrength;
    float4 _BiomeIndexMap_TexelSize;
    float _TriTiling;
    float _TriBlend;
    float _UseTriplanar;
    float4 _DesertSand; // x = number of the desert biome, y = ripples, z = sand in the wind
    float _MapWidth;
    float _MapHeight;
    float _BiomeCount;
    float _TotalSlices;
    float _GlobalSnowAmount;
    float _EnableSeasonalSnow;
    float _EnableWetnessVisuals;
    float _EnableFreezeVisuals;
    float _EnableSeasonalColorVariation;
    float _EnableTerrainHighlights;
    float _ForceRawTerrainAlbedo;
    float _SeasonalColorStrength;
    float _WetAlbedoDarkenMaximum;
    float _GlobalWetness;
    float _MetallicMultiplier;
    float _AOIntensity;
    float _SmoothnessMultiplier;
    float4 _SnowColor;
    float _SnowSmoothness;
    float _EnableMapMode;
    float _HighlightTileIndex;
    float4 _HighlightColor;

    // New uniforms
    float4 _TileSeasonMask_TexSize;
    float4 _TileSeasonMask_ST;
    float4 _LandBankArea;
    float4 _LandBankColor;
    float4 _LandBankSand;
    float _LandBankWidth;
    float _LandBankStrength;
    float4 _FreezeMask_ST;
    float _FreezeProgress;
    float4 _LakeIceTint;
    float4 _RiverIceTint;
    float _LakeIceTiling;
    float _RiverIceTiling;
    float _IceSliceCount;
    float _IceNormalStrength;
    float _IceSmoothness;
    float _IceMetallic;
    float _FreezeOpaqueThreshold;
    
    float _BiomeBlendRadius;
    float _BiomeBlendWrap;
    float _SnowNormalStrength;
    float _SnowNormalTiling;
    float _SnowSparkleStrength;
    float _WetNormalStrength;
    float _WetNormalTiling;
    float _WetSmoothnessBoost;
    float _WetAlbedoDarken;
    float _TriplanarLODStart;
    float _TriplanarLODEnd;
    float _CliffTiling;
    float _CliffStrength;
    float _CliffSlopeThreshold;
    float _CliffSlopeBlend;
    float _CliffSliceCount;
    float _EnableHillRockPatches;
    float _HillRockCoverage;
    float _HillRockBlend;
    float _HillRockNormal;
    float _HillRockPatchScale;
    float _HillRockNoise;
    float _HillRockSlope;
    float _HillRockSoftness;
    float _HillRockSeed;
    float _HillRockWrapPeriod;
    float _EnableMountainRockBlend;
    float _MountainRockSlopeThreshold;
    float _MountainRockSlopeBlend;
    float _MountainRockStrength;
    float _MountainRockTiling;
    float _MountainNormalStrength;
    float _UseMountainTriplanar;
    float _TerrainDebugMode;
    float _SurfaceHeightScale;
    float _TessellationFactor;
    float _TessellationFadeStart;
    float _TessellationFadeEnd;
    float _ShowHexGrid;
    float4 _HexGridColor;
    float _HexGridWidth;
    float _HexGridFadeDistance;
    float4 _FallbackSunDirectionWS;
    float4 _FallbackSunColor;
    float _FallbackSunIntensity;
    float _FallbackAmbient;
    float4 _CampaignLightDirectionWS;
    float4 _CampaignLightColor;
    float _CampaignAmbientFloor;
    float _CampaignDirectionalStrength;
    float _CampaignAOStrength;
    float4 _CampaignSkyAmbientColor;
    float4 _CampaignGroundAmbientColor;
    float _CampaignWrapLighting;
    float _CampaignSpecularStrength;
    float _CampaignShadowStrength;
    float4 _CampaignHeightRange;     // x=sea Y, y=mountain Y, z=strength, w=flat height as 0-1
    float4 _CampaignMacroVariation;  // x=brightness, y=saturation, z/w=noise cells across map UV

    // Value noise over map UV with an integer X period, so it tiles across the wrapped map seam.
    float CampaignHash21(float2 p)
    {
        p = frac(p * float2(0.1031, 0.1030));
        p += dot(p, p.yx + 33.33);
        return frac((p.x + p.y) * p.x);
    }

    float CampaignWrappedValueNoise(float2 p, float periodX)
    {
        float2 i = floor(p);
        float2 f = frac(p);
        float2 u = f * f * (3.0 - 2.0 * f);
        float x0 = i.x - periodX * floor(i.x / periodX);
        float x1 = x0 + 1.0 >= periodX ? 0.0 : x0 + 1.0;
        float a = CampaignHash21(float2(x0, i.y));
        float b = CampaignHash21(float2(x1, i.y));
        float c = CampaignHash21(float2(x0, i.y + 1.0));
        float d = CampaignHash21(float2(x1, i.y + 1.0));
        return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
    }

    // Two octaves in [-0.5, 0.5]; seed offsets Y only so the X period is preserved.
    float CampaignMacroNoise(float2 uv, float2 cells, float seed)
    {
        float periodX = max(round(cells.x), 1.0);
        float2 p = uv * float2(periodX, max(cells.y, 1.0)) + float2(0.0, seed);
        float n = CampaignWrappedValueNoise(p, periodX) * 0.65
                + CampaignWrappedValueNoise(p * 3.0, periodX * 3.0) * 0.35;
        return n - 0.5;
    }

    #include "CampaignGround.hlsl"
    #include "MapTiles.hlsl"

    // Per-biome arrays (set via SetVectorArray from C#, max 64 biomes)
    float4 _BiomeParams[64];
    float4 _BiomeSurfaceMap[64]; // start, count, surface, forced variant
    float4 _BiomeRoughnessOffsets[16]; // packed: each float4 holds 4 biome offsets (max 64 biomes)
    // per-slice height will be read from _BiomeHeightArray if present

    // Campaign terrain style. Dedicated uniforms; _BiomeParams keeps its legacy layout.
    float _CampaignStyleEnabled;
    float4 _CampaignGroundDetail;      // x=texture, y=normal, z=smoothness, w=metallic
    float4 _CampaignMountainDetail;    // x=texture, y=normal
    float4 _HexLattice;                // xy=center of tile 0, z=hex radius, w=tiles per row
    float4 _CampaignDetailRatioRange;  // x=min, y=max
    float _DetailFadeStart;
    float _DetailFadeEnd;
    float _FarDetailMultiplier;
    float4 _CampaignMountainRockColor;
    float4 _CampaignCliffColor;
    float _CampaignCliffBiomeInfluence;
    float4 _CampaignRockAverageColor;  // rgb linear, a=valid
    float _CampaignRockSlice;
    float4 _CampaignBiomeBaseColor[64];     // rgb linear, a=1 when authored
    float4 _CampaignBiomeMountainColor[64]; // rgb linear
    float4 _CampaignBiomeDetailScale[64];   // x=texture scale, y=normal scale

    // ===================== Hash Functions for Hex Tiling (#4) =====================

    // Hash-without-sine for cross-platform reliability
    float2 HexHash(float2 p)
    {
        float2 q = float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3)));
        return frac(sin(q) * 43758.5453);
    }

    // Compute triangle grid for hex tiling
    // Based on "Practical Real-Time Hex-Tiling" (Mikkelsen 2022)
    void HexTriangleGrid(float2 uv,
        out float w1, out float w2, out float w3,
        out float2 v1, out float2 v2, out float2 v3)
    {
        float2x2 gridToSkewed = float2x2(1.0, -0.57735027, 0.0, 1.15470054);
        float2 skewed = mul(gridToSkewed, uv * 3.46410162); // 2 * sqrt(3)

        float2 baseId = floor(skewed);
        float3 temp = float3(frac(skewed), 0.0);
        temp.z = 1.0 - temp.x - temp.y;

        float s = step(0.0, -temp.z);
        float s2 = 2.0 * s - 1.0;

        w1 = -temp.z * s2;
        w2 = s - temp.y * s2;
        w3 = s - temp.x * s2;

        v1 = baseId + float2(s, s);
        v2 = baseId + float2(s, 1.0 - s);
        v3 = baseId + float2(1.0 - s, s);
    }

    // Sample texture array with hex tiling to break visible repetition
    float4 SampleHexTiled(TEXTURE2D_ARRAY_PARAM(tex, samp), float2 uv, float sliceIndex)
    {
        float w1, w2, w3;
        float2 v1, v2, v3;
        HexTriangleGrid(uv, w1, w2, w3, v1, v2, v3);

        float2 uv1 = uv + HexHash(v1);
        float2 uv2 = uv + HexHash(v2);
        float2 uv3 = uv + HexHash(v3);

        // Use raw triangle weights (anti-tiling removed).
        float wSum = w1 + w2 + w3;

        // Use gradient-aware sampling to provide correct LOD selection and avoid swimming/seams
        float2 ddx1 = ddx(uv1); float2 ddy1 = ddy(uv1);
        float2 ddx2 = ddx(uv2); float2 ddy2 = ddy(uv2);
        float2 ddx3 = ddx(uv3); float2 ddy3 = ddy(uv3);

        float4 s1 = tex.SampleGrad(samp, float3(uv1, sliceIndex), ddx1, ddy1) * w1;
        float4 s2 = tex.SampleGrad(samp, float3(uv2, sliceIndex), ddx2, ddy2) * w2;
        float4 s3 = tex.SampleGrad(samp, float3(uv3, sliceIndex), ddx3, ddy3) * w3;

        return (s1 + s2 + s3) / wSum;
    }

    // Hex-tiled normal sampling (returns tangent-space normal)
    float3 SampleNormalHexTiled(TEXTURE2D_ARRAY_PARAM(tex, samp), float2 uv, float sliceIndex)
    {
        float w1, w2, w3;
        float2 v1, v2, v3;
        HexTriangleGrid(uv, w1, w2, w3, v1, v2, v3);

        float2 uv1 = uv + HexHash(v1);
        float2 uv2 = uv + HexHash(v2);
        float2 uv3 = uv + HexHash(v3);

        // Use raw triangle weights (anti-tiling removed).
        float wSum = w1 + w2 + w3;

        // Gradient-aware sampling for normals too
        float2 ddx1 = ddx(uv1); float2 ddy1 = ddy(uv1);
        float2 ddx2 = ddx(uv2); float2 ddy2 = ddy(uv2);
        float2 ddx3 = ddx(uv3); float2 ddy3 = ddy(uv3);

        float3 n1 = UnpackNormal(tex.SampleGrad(samp, float3(uv1, sliceIndex), ddx1, ddy1));
        float3 n2 = UnpackNormal(tex.SampleGrad(samp, float3(uv2, sliceIndex), ddx2, ddy2));
        float3 n3 = UnpackNormal(tex.SampleGrad(samp, float3(uv3, sliceIndex), ddx3, ddy3));

        float3 blended = (n1 * w1 + n2 * w2 + n3 * w3) / wSum;
        // Scale tangent-space XY by _BiomeNormalStrength before normalization.
        // >1 amplifies surface bumps, <1 flattens them, 0 = flat normal.
        blended.xy *= _BiomeNormalStrength;
        return normalize(blended);
    }

    // ===================== Triplanar Helpers =====================

    float3 TriplanarWeights(float3 normalWS)
    {
        float3 w = abs(normalWS);
        w = pow(w, _TriBlend);
        w /= max(dot(w, float3(1, 1, 1)), 1e-5);
        return w;
    }

    // Original triplanar sample (non-hex fallback)
    float4 SampleArrayTriplanar(TEXTURE2D_ARRAY_PARAM(tex, samp),
        float3 worldPos, float3 weights, float sliceIndex, float tiling)
    {
        // Use gradient-aware sampling for each projection to avoid incorrect LOD selection
        float2 ux = worldPos.zy * tiling;
        float2 uy = worldPos.xz * tiling;
        float2 uz = worldPos.xy * tiling;

        float2 ddxUx = ddx(ux); float2 ddyUx = ddy(ux);
        float2 ddxUy = ddx(uy); float2 ddyUy = ddy(uy);
        float2 ddxUz = ddx(uz); float2 ddyUz = ddy(uz);

        float4 sX = tex.SampleGrad(samp, float3(ux, sliceIndex), ddxUx, ddyUx);
        float4 sY = tex.SampleGrad(samp, float3(uy, sliceIndex), ddxUy, ddyUy);
        float4 sZ = tex.SampleGrad(samp, float3(uz, sliceIndex), ddxUz, ddyUz);

        return sX * weights.x + sY * weights.y + sZ * weights.z;
    }

    // Original triplanar normal with whiteout blending (non-hex fallback)
    float3 SampleNormalTriplanar(TEXTURE2D_ARRAY_PARAM(tex, samp),
        float3 worldPos, float3 worldNormal, float3 weights, float sliceIndex, float tiling)
    {
        // Compute projected UVs and their derivatives
        float2 ux = worldPos.zy * tiling;
        float2 uy = worldPos.xz * tiling;
        float2 uz = worldPos.xy * tiling;

        float2 ddxUx = ddx(ux); float2 ddyUx = ddy(ux);
        float2 ddxUy = ddx(uy); float2 ddyUy = ddy(uy);
        float2 ddxUz = ddx(uz); float2 ddyUz = ddy(uz);

        float3 tnX = UnpackNormal(tex.SampleGrad(samp, float3(ux, sliceIndex), ddxUx, ddyUx));
        float3 tnY = UnpackNormal(tex.SampleGrad(samp, float3(uy, sliceIndex), ddxUy, ddyUy));
        float3 tnZ = UnpackNormal(tex.SampleGrad(samp, float3(uz, sliceIndex), ddxUz, ddyUz));

        // Scale tangent-space XY by biome normal strength before whiteout reorientation
        tnX.xy *= _BiomeNormalStrength;
        tnY.xy *= _BiomeNormalStrength;
        tnZ.xy *= _BiomeNormalStrength;

        // Whiteout-reorient each projection around the signed geometric normal.
        // Keeping the projected axis signed is essential: abs(worldNormal.axis)
        // folds negative-facing walls onto the opposite hemisphere and makes their
        // sampled normals shade as if they were upward/right-facing surfaces.
        float3 nX = float3(tnX.xy + worldNormal.zy, tnX.z * worldNormal.x);
        float3 nY = float3(tnY.xy + worldNormal.xz, tnY.z * worldNormal.y);
        float3 nZ = float3(tnZ.xy + worldNormal.xy, tnZ.z * worldNormal.z);

        // Blend and renormalize
        float3 blended = nX.zyx * weights.x + nY.xzy * weights.y + nZ.xyz * weights.z;
        return normalize(blended);
    }

    // ===================== Distance-Adaptive Sampling (#4 + #6) =====================
    // Blends between hex-tiled triplanar (close) and single Y-planar (far)

    float4 SampleBiomeTexture(TEXTURE2D_ARRAY_PARAM(tex, samp),
        float3 worldPos, float3 triWeights, float sliceIndex, float tiling, float camDist, float2 mapUV)
    {
        float denom = _TriplanarLODEnd - _TriplanarLODStart;
        float lodBlend = (denom <= 0.001) ? 0.0 : saturate((camDist - _TriplanarLODStart) / max(denom, 0.01));
        float2 uvY = worldPos.xz * tiling;

        float4 result = SAMPLE_TEXTURE2D_ARRAY(tex, samp, uvY, sliceIndex);

        if (_UseTriplanar < 0.5)
            return result;

        // Far distance: single Y-axis planar sample (1 sample)
        if (lodBlend >= 0.999)
            return result;

        // Compute a per-tile hash (using the biome index map UV) so large hex-cells
        // don't end up repeating identically across neighboring map tiles when
        // triplanar tiling is small. This biases the per-axis sample UVs by a
        // deterministic tile-local offset.
        float2 tileIdx = floor(mapUV / max(_BiomeIndexMap_TexelSize.xy, 1e-6));
        float2 tileHash = _CampaignStyleEnabled > 0.5 ? float2(0,0) : HexHash(tileIdx);

        // Hex-tiled triplanar (9 samples: 3 axes x 3 hex cells)
        float4 sX = SampleHexTiled(TEXTURE2D_ARRAY_ARGS(tex, samp), worldPos.zy * tiling + tileHash, sliceIndex);
        float4 sY = SampleHexTiled(TEXTURE2D_ARRAY_ARGS(tex, samp), uvY + tileHash, sliceIndex);
        float4 sZ = SampleHexTiled(TEXTURE2D_ARRAY_ARGS(tex, samp), worldPos.xy * tiling + tileHash, sliceIndex);
        float4 fullResult = sX * triWeights.x + sY * triWeights.y + sZ * triWeights.z;

        result = fullResult;

        if (lodBlend > 0.001)
        {
            float4 yOnly = SAMPLE_TEXTURE2D_ARRAY(tex, samp, uvY + tileHash, sliceIndex);
            result = lerp(fullResult, yOnly, lodBlend);
        }

        return result;
    }

    // Distance-adaptive normal sampling with hex tiling and whiteout blending
    float3 SampleBiomeNormal(TEXTURE2D_ARRAY_PARAM(tex, samp),
        float3 worldPos, float3 worldNormal, float3 triWeights,
        float sliceIndex, float tiling, float camDist, float2 mapUV)
    {
        float denom = _TriplanarLODEnd - _TriplanarLODStart;
        float lodBlend = (denom <= 0.001) ? 0.0 : saturate((camDist - _TriplanarLODStart) / max(denom, 0.01));
        float2 uvY = worldPos.xz * tiling;
        float3 tnYBase = UnpackNormal(SAMPLE_TEXTURE2D_ARRAY(tex, samp, uvY, sliceIndex));
        tnYBase.xy *= _BiomeNormalStrength;
        float3 nYBase = float3(tnYBase.xy + worldNormal.xz, tnYBase.z * worldNormal.y);
        float3 result = normalize(nYBase.xzy);

        // If triplanar disabled, always use Y-only planar normal
        if (_UseTriplanar < 0.5)
            return result;

        // Far distance: single Y-axis normal
        if (lodBlend >= 0.999)
            return result;

        // Per-tile hash to offset hex sampling similarly to albedo sampling.
        float2 tileIdx = floor(mapUV / max(_BiomeIndexMap_TexelSize.xy, 1e-6));
        float2 tileHash = _CampaignStyleEnabled > 0.5 ? float2(0,0) : HexHash(tileIdx);

        // Hex-tiled triplanar normals with whiteout reorientation
        float3 tnX = SampleNormalHexTiled(TEXTURE2D_ARRAY_ARGS(tex, samp), worldPos.zy * tiling + tileHash, sliceIndex);
        float3 tnY = SampleNormalHexTiled(TEXTURE2D_ARRAY_ARGS(tex, samp), uvY + tileHash, sliceIndex);
        float3 tnZ = SampleNormalHexTiled(TEXTURE2D_ARRAY_ARGS(tex, samp), worldPos.xy * tiling + tileHash, sliceIndex);

        // Preserve the sign of every projection axis so the result remains in the
        // same hemisphere as the authored top, bevel, or wall normal.
        float3 nX = float3(tnX.xy + worldNormal.zy, tnX.z * worldNormal.x);
        float3 nY = float3(tnY.xy + worldNormal.xz, tnY.z * worldNormal.y);
        float3 nZ = float3(tnZ.xy + worldNormal.xy, tnZ.z * worldNormal.z);
        float3 fullResult = normalize(nX.zyx * triWeights.x + nY.xzy * triWeights.y + nZ.xyz * triWeights.z);

        result = fullResult;

        if (lodBlend > 0.001)
        {
            float3 tnYFar = UnpackNormal(SAMPLE_TEXTURE2D_ARRAY(tex, samp, uvY, sliceIndex));
            tnYFar.xy *= _BiomeNormalStrength;
            float3 nYFar = float3(tnYFar.xy + worldNormal.xz, tnYFar.z * worldNormal.y);
            float3 yResult = normalize(nYFar.xzy);
            result = normalize(lerp(fullResult, yResult, lodBlend));
        }
        return result;
    }

    // ===================== Shared Helpers =====================

    // Legacy fallback: only used if biomeIdx was not stored directly in the index map.
    int GetBiomeIndexFromSlice(float sliceIndex)
    {
        float u = (sliceIndex + 0.5) / max(_TotalSlices, 1.0);
        return (int)(SAMPLE_TEXTURE2D_LOD(_SliceToBiomeMap, sampler_BiomeIndexMap, float2(u, 0.5), 0).r + 0.5);
    }

    int DecodeTileIndex(float2 uv)
    {
        float4 lutSample = SAMPLE_TEXTURE2D_LOD(_LUT, sampler_BiomeIndexMap, uv, 0);
        int r = (int)(lutSample.r * 255.0 + 0.5);
        int g = (int)(lutSample.g * 255.0 + 0.5);
        int b = (int)(lutSample.b * 255.0 + 0.5);
        return r + g * 256 + b * 65536;
    }

    // ===================== Campaign Terrain Style =====================

    // Share of texture and micro-normal detail left at this camera distance.
    float CampaignDetailFade(float cameraDistance)
    {
        float detailFade = 1.0 - smoothstep(_DetailFadeStart, _DetailFadeEnd, cameraDistance);
        return lerp(_FarDetailMultiplier, 1.0, detailFade);
    }

    // x = texture strength, y = normal strength for the owning tile, distance fade included.
    // ForwardOnly and DepthNormalOnly both use this so their normal strength always matches.
    float2 CampaignDetailStrength(int biomeIdx, float mountainMask, float cameraDistance)
    {
        float2 tierDetail = mountainMask > 0.5 ? _CampaignMountainDetail.xy : _CampaignGroundDetail.xy;
        return saturate(tierDetail * _CampaignBiomeDetailScale[biomeIdx].xy) * CampaignDetailFade(cameraDistance);
    }

    // Bump of flat ground laid over the mesh. Ground bumps use the style's ground normal strength.
    float3 GroundNormal(float2 bump, float3 meshNormal)
    {
        float up = sqrt(saturate(1.0 - dot(bump, bump)));
        bump *= _GroundMix.w;
        return normalize(float3(meshNormal.x + bump.x, meshNormal.y * up, meshNormal.z + bump.y));
    }

    // The base color carries the biome; the texture only contributes bounded variation
    // around its own average color. All values are linear.
    float3 CampaignStylizeAlbedo(float3 sampledAlbedo, float3 baseColor, float4 averageColor, float textureStrength)
    {
        float3 detailRatio = float3(1.0, 1.0, 1.0);
        if (averageColor.a > 0.5)
            detailRatio = sampledAlbedo / max(averageColor.rgb, 0.01);
        detailRatio = clamp(detailRatio, _CampaignDetailRatioRange.x, _CampaignDetailRatioRange.y);
        return saturate(baseColor * lerp(float3(1.0, 1.0, 1.0), detailRatio, textureStrength));
    }

    float4 CampaignSliceAverage(float sliceIndex)
    {
        return SAMPLE_TEXTURE2D_LOD(_CampaignSliceAverageTex, sampler_BiomeIndexMap,
            float2((sliceIndex + 0.5) / max(_TotalSlices, 1.0), 0.5), 0);
    }

    // Authored color when present, otherwise the texture's own average, otherwise the sample.
    float3 CampaignBiomeColor(int biomeIdx, float mountainMask, float4 averageColor, float3 sampledAlbedo)
    {
        float4 styleColor = mountainMask > 0.5 ? _CampaignBiomeMountainColor[biomeIdx] : _CampaignBiomeBaseColor[biomeIdx];
        if (styleColor.a > 0.5)
            return styleColor.rgb;
        return averageColor.a > 0.5 ? averageColor.rgb : sampledAlbedo;
    }

    ENDHLSL

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "HDRenderPipeline"
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
        }

        // =============================================================
        // PASS 1: FORWARD ONLY — Main lit rendering (all improvements)
        // =============================================================
        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }

            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5

            #pragma vertex vert
            #pragma fragment frag

            // HDRP multi_compile keywords
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED
            #pragma multi_compile _ DYNAMICLIGHTMAP_ON
            #pragma multi_compile_fragment _ SHADOWS_SHADOWMASK
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ SHADOW_LOW SHADOW_MEDIUM SHADOW_HIGH SHADOW_VERY_HIGH
            #pragma multi_compile _ LIGHT_LAYERS

            #define SHADERPASS SHADERPASS_FORWARD
            #define SHADEROPTIONS_SHADOW_ALGORITHM SHADOW_ALGORITHM_CLASSIC
            #define PUNCTUAL_SHADOW_MEDIUM
            #define DIRECTIONAL_SHADOW_MEDIUM
            #define AREA_SHADOW_MEDIUM
            #include "Packages/com.unity.render-pipelines.high-definition-config/Runtime/ShaderConfig.cs.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Material.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Lighting/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Lighting/LightLoop/LightLoopDef.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Lit/Lit.hlsl"
            #include "SceneLight.hlsl"



            // Distance-adaptive tessellation factor
            float CalcTessellationFactor(float3 positionWS)
            {
                // HDRP often uses camera-relative rendering for "world space" positions.
                // For world-anchored texturing / distances we must operate in absolute WS,
                // otherwise textures appear to "swim" as the camera moves.
                float3 absPosWS = GetAbsolutePositionWS(positionWS);
                float dist = distance(absPosWS, _WorldSpaceCameraPos);
                float f = 1.0 - saturate((dist - _TessellationFadeStart) /
                    max(_TessellationFadeEnd - _TessellationFadeStart, 0.01));
                return max(f * _TessellationFactor, 1.0);
            }

            // ===================== Structures =====================

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float4 relief : TEXCOORD1;
                float2 selection : TEXCOORD2;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 relief : TEXCOORD6;
                float2 selection : TEXCOORD7;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float3 tangentWS : TEXCOORD3;
                float3 bitangentWS : TEXCOORD4;
                float3 viewDirWS : TEXCOORD5;
            };

            // ===================== Tessellation (#9) =====================
            #ifdef _TESSELLATION_ON

            struct FwdHullCP
            {
                float3 positionOS : INTERNALTESSPOS;
                float2 uv : TEXCOORD0;
                float4 relief : TEXCOORD6;
                float2 selection : TEXCOORD7;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
            };

            struct FwdTessFactors
            {
                float edge[3] : SV_TessFactor;
                float inside : SV_InsideTessFactor;
            };

            // Vertex shader passes through to hull shader (no displacement yet)
            FwdHullCP vert(Attributes input)
            {
                FwdHullCP o;
                o.positionOS = input.positionOS;
                o.uv = input.uv;
                o.relief = input.relief;
                o.selection = input.selection;
                o.normalOS = input.normalOS;
                o.tangentOS = input.tangentOS;
                return o;
            }

            FwdTessFactors FwdPatchConstant(InputPatch<FwdHullCP, 3> patch)
            {
                FwdTessFactors f;
                float3 p0 = TransformObjectToWorld(patch[0].positionOS);
                float3 p1 = TransformObjectToWorld(patch[1].positionOS);
                float3 p2 = TransformObjectToWorld(patch[2].positionOS);
                f.edge[0] = CalcTessellationFactor((p1 + p2) * 0.5);
                f.edge[1] = CalcTessellationFactor((p2 + p0) * 0.5);
                f.edge[2] = CalcTessellationFactor((p0 + p1) * 0.5);
                f.inside = (f.edge[0] + f.edge[1] + f.edge[2]) / 3.0;
                return f;
            }

            [domain("tri")]
            [partitioning("fractional_odd")]
            [outputtopology("triangle_cw")]
            [outputcontrolpoints(3)]
            [patchconstantfunc("FwdPatchConstant")]
            [maxtessfactor(64.0)]
            FwdHullCP hull(InputPatch<FwdHullCP, 3> patch, uint id : SV_OutputControlPointID)
            {
                return patch[id];
            }

            [domain("tri")]
            Varyings domain(FwdTessFactors factors, OutputPatch<FwdHullCP, 3> patch, float3 bary : SV_DomainLocation)
            {
                float3 posOS = bary.x * patch[0].positionOS + bary.y * patch[1].positionOS + bary.z * patch[2].positionOS;
                float2 uv = bary.x * patch[0].uv + bary.y * patch[1].uv + bary.z * patch[2].uv;
                float3 normalOS = normalize(bary.x * patch[0].normalOS + bary.y * patch[1].normalOS + bary.z * patch[2].normalOS);
                float4 tangentOS = bary.x * patch[0].tangentOS + bary.y * patch[1].tangentOS + bary.z * patch[2].tangentOS;
                tangentOS.xyz = normalize(tangentOS.xyz);

                Varyings o;
                o.positionWS = TransformObjectToWorld(posOS);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(normalOS);
                o.tangentWS = TransformObjectToWorldDir(tangentOS.xyz);
                o.bitangentWS = cross(o.normalWS, o.tangentWS) * tangentOS.w;
                o.viewDirWS = GetWorldSpaceNormalizeViewDir(o.positionWS);
                o.uv = uv;
                o.selection = bary.x * patch[0].selection + bary.y * patch[1].selection + bary.z * patch[2].selection;
                o.relief = bary.x * patch[0].relief + bary.y * patch[1].relief + bary.z * patch[2].relief;
                return o;
            }

            #else // !_TESSELLATION_ON

            Varyings vert(Attributes input)
            {
                Varyings o;
                float3 posOS = input.positionOS;

                o.positionWS = TransformObjectToWorld(posOS);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.tangentWS = TransformObjectToWorldDir(input.tangentOS.xyz);
                o.bitangentWS = cross(o.normalWS, o.tangentWS) * input.tangentOS.w;
                o.viewDirWS = GetWorldSpaceNormalizeViewDir(o.positionWS);
                o.uv = input.uv;
                o.relief = input.relief;
                o.selection = input.selection;
                return o;
            }

            #endif // _TESSELLATION_ON

            // ===================== Biome Sampling Helper =====================

            struct BiomeSample
            {
                float3 rawAlbedo;
                float3 albedo;
                float3 normalWS;
                float4 mask; // R=metallic, G=AO, B=height, A=smoothness
                float3 emission;
                float4 biomeParams; // x=tiling, y=winterSnow, z=inherentWetness (0-1), w=isWaterBiome
                float height;
            };

            float SelectIceSlice(float3 worldPos, float sliceCount)
            {
                if (sliceCount <= 1.0)
                    return 0.0;

                float h = frac(sin(dot(floor(worldPos.xz * 0.125), float2(12.9898, 78.233))) * 43758.5453);
                return floor(h * sliceCount);
            }

            BiomeSample SampleIceSurface(
                bool isRiver,
                float3 worldPos,
                float3 displacedNormal,
                float3 triWeights,
                float camDist,
                float2 mapUV)
            {
                BiomeSample s;
                ZERO_INITIALIZE(BiomeSample, s);
                s.normalWS = displacedNormal;
                s.mask = float4(0, 1, 0, _IceSmoothness);

                if (_IceSliceCount <= 0.0)
                    return s;

                float4 tint = isRiver ? _RiverIceTint : _LakeIceTint;
                float tiling = isRiver ? _RiverIceTiling : _LakeIceTiling;
                float sliceIndex = SelectIceSlice(worldPos, _IceSliceCount);
                float effectiveTiling = max(tiling, 0.01);

                float4 albedoRaw = SampleBiomeTexture(
                    TEXTURE2D_ARRAY_ARGS(_IceAlbedoArray, sampler_IceAlbedoArray),
                    worldPos, triWeights, sliceIndex, effectiveTiling, camDist, mapUV);
                float3 normalRaw = SampleBiomeNormal(
                    TEXTURE2D_ARRAY_ARGS(_IceNormalArray, sampler_IceNormalArray),
                    worldPos, displacedNormal, triWeights, sliceIndex, effectiveTiling, camDist, mapUV);
                float4 maskRaw = SampleBiomeTexture(
                    TEXTURE2D_ARRAY_ARGS(_IceMaskArray, sampler_IceMaskArray),
                    worldPos, triWeights, sliceIndex, effectiveTiling, camDist, mapUV);
                float4 heightRaw = SampleBiomeTexture(
                    TEXTURE2D_ARRAY_ARGS(_IceHeightArray, sampler_IceHeightArray),
                    worldPos, triWeights, sliceIndex, effectiveTiling, camDist, mapUV);

                s.rawAlbedo = albedoRaw.rgb;
                s.albedo = albedoRaw.rgb * tint.rgb;
                s.normalWS = normalize(lerp(displacedNormal, normalRaw, saturate(_IceNormalStrength)));
                s.mask = maskRaw;
                s.mask.r = _IceMetallic;
                s.mask.a = _IceSmoothness;
                s.height = heightRaw.r;
                return s;
            }

            BiomeSample SampleFullBiome(float sliceIndex, int biomeIdx, float3 worldPos,
                float3 displacedNormal, float3 triWeights, float camDist, float2 mapUV)
            {
                BiomeSample s;
                biomeIdx = clamp(biomeIdx, 0, 63);

                s.biomeParams = _BiomeParams[biomeIdx];
                float biomeTiling = max(s.biomeParams.x, 0.01);
                float effectiveTiling = _TriTiling * biomeTiling;

                // Distance-adaptive hex-tiled triplanar sampling (#4, #6)
                float4 albedoRaw = SampleBiomeTexture(
                    TEXTURE2D_ARRAY_ARGS(_BiomeAlbedoArray, sampler_BiomeAlbedoArray),
                    worldPos, triWeights, sliceIndex, effectiveTiling, camDist, mapUV);
                s.normalWS = SampleBiomeNormal(
                    TEXTURE2D_ARRAY_ARGS(_BiomeNormalArray, sampler_BiomeNormalArray),
                    worldPos, displacedNormal, triWeights, sliceIndex, effectiveTiling, camDist, mapUV);
                s.mask = SampleBiomeTexture(
                    TEXTURE2D_ARRAY_ARGS(_BiomeMaskArray, sampler_BiomeMaskArray),
                    worldPos, triWeights, sliceIndex, effectiveTiling, camDist, mapUV);

                s.rawAlbedo = albedoRaw.rgb;
                s.albedo = albedoRaw.rgb;

                // Emissive
                float4 emissiveParams = SAMPLE_TEXTURE2D_LOD(_BiomeEmissiveMapTex, sampler_BiomeIndexMap,
                    float2((biomeIdx + 0.5) / max(_BiomeCount, 1.0), 0.5), 0);
                float4 emissiveTex = SampleBiomeTexture(
                    TEXTURE2D_ARRAY_ARGS(_SurfaceEmissiveArray, sampler_SurfaceEmissiveArray),
                    worldPos, triWeights, sliceIndex, effectiveTiling, camDist, mapUV);
                s.emission = emissiveTex.rgb * emissiveParams.rgb * emissiveParams.a;

                // Optional per-surface height (single-channel in R). If the family provided
                // a height Texture2DArray, sample it the same way as other surface textures.
                float4 heightTex = SampleBiomeTexture(TEXTURE2D_ARRAY_ARGS(_BiomeHeightArray, sampler_BiomeHeightArray),
                    worldPos, triWeights, sliceIndex, effectiveTiling, camDist, mapUV);
                s.height = heightTex.r;
                // Most biome masks leave their height channel empty. Ground blending compares heights, so fill it in.
                if (s.mask.b < 0.004) s.mask.b = s.height > 0.004 ? s.height : 0.5;

                return s;
            }

            // xy = bump, z = height above the ground right around it.
            float3 GroundRelief(float slice, float2 st, float2 dx, float2 dy, out float height)
            {
                float2 bump = UnpackNormal(SampleGround(TEXTURE2D_ARRAY_ARGS(_BiomeNormalArray, sampler_BiomeNormalArray), st, slice, dx, dy)).xy;
                height = SampleGround(TEXTURE2D_ARRAY_ARGS(_BiomeHeightArray, sampler_BiomeHeightArray), st, slice, dx, dy).r;
                return float3(bump, height - SampleGroundSoft(TEXTURE2D_ARRAY_ARGS(_BiomeHeightArray, sampler_BiomeHeightArray), st, slice).r);
            }

            // Land seen from above. The caller lays the relief over the mesh, together with that of nearby biomes.
            BiomeSample SampleGroundBiome(float slice, int biomeIdx, float2 worldXZ, float2 worldDx, float2 worldDy, out float3 relief)
            {
                BiomeSample s = (BiomeSample)0;
                float tiling = _TriTiling * max(_BiomeParams[biomeIdx].x, 0.01);
                float2 st = worldXZ * tiling, dx = worldDx * tiling, dy = worldDy * tiling;
                relief = GroundRelief(slice, st, dx, dy, s.height);
                s.mask = SampleGround(TEXTURE2D_ARRAY_ARGS(_BiomeMaskArray, sampler_BiomeMaskArray), st, slice, dx, dy);
                if (s.mask.b < 0.004) s.mask.b = s.height > 0.004 ? s.height : 0.5;
                float4 glow = SAMPLE_TEXTURE2D_LOD(_BiomeEmissiveMapTex, sampler_BiomeIndexMap,
                    float2((biomeIdx + 0.5) / max(_BiomeCount, 1.0), 0.5), 0);
                [branch] if (glow.a > 0.0)
                    s.emission = SampleGround(TEXTURE2D_ARRAY_ARGS(_SurfaceEmissiveArray, sampler_SurfaceEmissiveArray), st, slice, dx, dy).rgb * glow.rgb * glow.a;
                return s;
            }

            // Blend the visible color, and return the share of the bumps that nearby biomes add. Tile identity,
            // cliffs, and overlays still come from the owning tile.
            float3 BlendGroundBiomes(float3 baseAlbedo, int centerBiome, float2 uv, float2 worldXZ,
                float2 worldDx, float2 worldDy, float camDist, out int4 ids, out float4 weights, out float3 nearbyRelief)
            {
                nearbyRelief = 0;
                ids = centerBiome;
                weights = float4(1, 0, 0, 0);
                float radius = _HexLattice.z;
                if (radius <= 0.0) return baseAlbedo;
                // Every biome fades over about two hexes: the nearest hex and its ring all add to the ground here, less
                // with distance. Noise bends the borders, so they wander like natural edges and never show the hexes.
                float2 mapSize = float2(_MapWidth, _MapHeight);
                float2 hexes = float2(_HexLattice.w, _MapHeight / (1.5 * radius));
                float2 warp = 0.62 * float2(CampaignMacroNoise(uv, hexes * 0.9, 13.0), CampaignMacroNoise(uv, hexes * 0.9, 37.0))
                            + 0.30 * float2(CampaignMacroNoise(uv, hexes * 3.1, 61.0), CampaignMacroNoise(uv, hexes * 3.1, 89.0));
                float2 p = ((uv - 0.5) * mapSize - _HexLattice.xy) / radius + warp;
                float2 axial = float2(p.x / 1.7320508 - p.y / 3.0, p.y / 1.5);
                float3 cube = float3(axial, -axial.x - axial.y);
                float3 cell = round(cube);
                float3 off = abs(cell - cube);
                if (off.x > off.y && off.x > off.z) cell.x = -cell.y - cell.z;
                else if (off.y > off.z) cell.y = -cell.x - cell.z;
                static const float2 ring[7] = { float2(0, 0), float2(1, 0), float2(0, 1), float2(-1, 1), float2(-1, 0), float2(0, -1), float2(1, -1) };
                ids = int4(centerBiome, -1, -1, -1);
                weights = 0.0;
                float4 slices = 0.0;
                [unroll]
                for (int i = 0; i < 7; i++)
                {
                    float2 tile = cell.xy + ring[i];
                    float2 center = float2((tile.x + 0.5 * tile.y) * 1.7320508, tile.y * 1.5);
                    float2 away = p - center;
                    // Reaches zero before the second ring could matter, so nothing jumps between hexes.
                    float share = saturate(1.0 - dot(away, away) / 4.0);
                    share *= share;
                    float2 sampleUV = (_HexLattice.xy + center * radius) / mapSize + 0.5;
                    sampleUV.x = _BiomeBlendWrap > 0.5 ? frac(sampleUV.x) : clamp(
                        sampleUV.x, 0.5 * _BiomeIndexMap_TexelSize.x, 1.0 - 0.5 * _BiomeIndexMap_TexelSize.x);
                    sampleUV.y = clamp(sampleUV.y, 0.5 * _BiomeIndexMap_TexelSize.y, 1.0 - 0.5 * _BiomeIndexMap_TexelSize.y);
                    float4 neighbor = SAMPLE_TEXTURE2D_LOD(_BiomeIndexMap, sampler_BiomeIndexMap, sampleUV, 0);
                    int biome = clamp((int)(neighbor.g + 0.5), 0, 63);
                    // Mountains take part with the ground that covers their foot, so their hexes blend like the rest.
                    float4 family = _BiomeSurfaceMap[biome];
                    float slice = neighbor.b > 0.5
                        ? family.x + clamp(family.w, 0.0, max(0.0, family.y - 1.0)) : round(neighbor.r);
                    // Water has no ground of its own: the shore keeps the color of its land.
                    if (_BiomeParams[biome].w >= 0.5 || slice < 0.0 || slice >= _TotalSlices) biome = centerBiome;
                    if (biome == ids.x) weights.x += share;
                    else if (biome == ids.y || ids.y < 0) { ids.y = biome; slices.y = weights.y > 0.0 ? slices.y : slice; weights.y += share; }
                    else if (biome == ids.z || ids.z < 0) { ids.z = biome; slices.z = weights.z > 0.0 ? slices.z : slice; weights.z += share; }
                    else if (biome == ids.w || ids.w < 0) { ids.w = biome; slices.w = weights.w > 0.0 ? slices.w : slice; weights.w += share; }
                }
                weights /= max(dot(weights, 1.0), 1e-5);
                const float3 luma = float3(0.2126, 0.7152, 0.0722);
                float ownGrain = dot(baseAlbedo, luma);
                float3 colors[4];
                float4 grains = ownGrain;
                float3 reliefs[4];
                reliefs[0] = 0;
                colors[0] = baseAlbedo;
                [unroll]
                for (int k = 1; k < 4; k++)
                {
                    colors[k] = baseAlbedo;
                    reliefs[k] = 0;
                    [branch]
                    if (ids[k] >= 0 && weights[k] > 0.002)
                    {
                        float tiling = _TriTiling * max(_BiomeParams[ids[k]].x, 0.01);
                        float3 sampled = SampleGround(TEXTURE2D_ARRAY_ARGS(_BiomeAlbedoArray, sampler_BiomeAlbedoArray),
                            worldXZ * tiling, slices[k], worldDx * tiling, worldDy * tiling).rgb;
                        float unused;
                        reliefs[k] = GroundRelief(slices[k], worldXZ * tiling, worldDx * tiling, worldDy * tiling, unused);
                        float4 average = CampaignSliceAverage(slices[k]);
                        float3 color = CampaignBiomeColor(ids[k], 0.0, average, sampled);
                        colors[k] = average.a > 0.5
                            ? CampaignStylizeAlbedo(sampled, color, average, CampaignDetailStrength(ids[k], 0.0, camDist).x)
                            : sampled;
                        // Compare grain, not brightness: a pale ground must not push over a dark one.
                        grains[k] = ownGrain * dot(colors[k], luma) / max(dot(color, luma), 0.02);
                    }
                    ids[k] = ids[k] < 0 ? centerBiome : ids[k];
                }
                // A little texture grain breaks up the edge itself: sand settles between stones and grass
                // thins out over dirt. Distant mips have no grain left, so far borders stay smooth.
                float mean = max(0.02, dot(weights, grains));
                weights *= exp2(clamp((grains / mean - 1.0) * 3.0, -1.2, 1.2));
                float total = dot(weights, 1.0);
                float3 result = colors[0] * weights.x + colors[1] * weights.y + colors[2] * weights.z + colors[3] * weights.w;
                weights /= max(total, 1e-5);
                nearbyRelief = reliefs[1] * weights.y + reliefs[2] * weights.z + reliefs[3] * weights.w;
                return saturate(result / max(total, 1e-5));
            }

            // ===================== Swamps =====================

            // How deep the water of a swamp stands at a place, in no particular unit. Below zero the ground is dry.
            // HexMapChunkManager.SwampDepth works out the same on the CPU, so that grass keeps out of the pools.
            float SwampDepth(float2 uv, float marsh, float lowSpot)
            {
                float2 perRadius = _HexLattice.z / float2(_MapWidth, _MapHeight);
                float2 cells = 1.0 / perRadius;
                float2 bend = 0.48 * float2(CampaignMacroNoise(uv, cells * 1.7, 71.0), CampaignMacroNoise(uv, cells * 1.7, 113.0))
                            + 0.144 * float2(CampaignMacroNoise(uv, cells * 6.1, 19.0), CampaignMacroNoise(uv, cells * 6.1, 47.0));
                float2 at = uv + bend * perRadius;
                float ground = CampaignMacroNoise(at, cells * 1.05, 11.0) + 0.34 * CampaignMacroNoise(at, cells * 3.3, 29.0) + 0.10 * lowSpot;
                return -0.62 + 0.66 * smoothstep(0.30, 0.80, marsh) - ground;
            }

            // Dark, still water that mirrors the sky, with duckweed drifting on it. Already lit.
            float3 SwampWater(float2 uv, float3 worldPos, float3 V, float depth, float3 sunDirection, float3 sun, float3 shade, float ice)
            {
                float2 cells = float2(_MapWidth, _MapHeight) / _HexLattice.z;
                float2 ripple = worldPos.xz * (9.0 / _HexLattice.z);
                float drift = _Time.y * 0.35;
                float3 N = normalize(float3(
                    0.020 * (CampaignWrappedValueNoise(ripple + float2(drift, 3.0), 8192.0) - 0.5) + 0.012 * (CampaignWrappedValueNoise(ripple * 2.6 - drift, 8192.0) - 0.5), 1.0,
                    0.020 * (CampaignWrappedValueNoise(ripple + float2(17.0, -drift), 8192.0) - 0.5)));
                float facing = max(dot(N, V), 0.03);
                float3 R = reflect(-V, N);
                float3 body = lerp(float3(0.105, 0.088, 0.040), float3(0.020, 0.026, 0.013), smoothstep(0.0, 0.22, depth));

                // Clouds in the mirror slide as the camera moves, which is what makes it read as water.
                float2 sky = worldPos.xz * (0.10 / _HexLattice.z) + R.xz / max(R.y, 0.15) * 0.9 + _Time.y * 0.01 + 40.0;
                float cloud = smoothstep(0.42, 0.72, 0.6 * CampaignWrappedValueNoise(sky * 2.1, 8192.0) + 0.4 * CampaignWrappedValueNoise(sky * 5.3, 8192.0));
                float3 mirrored = SceneSky(float3(0.0, 1.0, 0.0)) * lerp(1.0, 2.2, cloud * 0.75) + cloud * 0.18 * sun;
                float mirror = 0.095 + 0.905 * pow(1.0 - saturate(facing), 5.0);
                float glint = min(pow(saturate(dot(N, normalize(sunDirection + V))), 700.0) * 2.5, 1.4);

                float weed = smoothstep(0.13, 0.21, CampaignMacroNoise(uv, cells * 2.3, 91.0) + 0.35 * CampaignMacroNoise(uv, cells * 9.0, 7.0))
                    * smoothstep(0.0, 0.03, depth) * (1.0 - 0.5 * smoothstep(0.16, 0.30, depth)) * 0.82;
                float3 leaves = float3(0.133, 0.164, 0.020) * (0.75 + 0.5 * CampaignWrappedValueNoise(worldPos.xz * (30.0 / _HexLattice.z), 8192.0));

                // In winter the pools freeze over and carry a dusting of snow.
                float3 frozen = lerp(float3(0.30, 0.37, 0.40), _SnowColor.rgb, 0.25 + 0.6 * smoothstep(-0.1, 0.25, CampaignMacroNoise(uv, cells * 2.9, 5.0)));
                body = lerp(lerp(body, leaves, weed), frozen, ice);
                float open = (1.0 - weed) * (1.0 - 0.75 * ice);
                return body * shade * (1.0 - mirror * open) + (mirrored * mirror + glint * sun) * open;
            }

            // ===================== Deserts =====================

            // A row of sand ridges: a long slope that faces the wind and a short, steep one behind the crest.
            float SandRidge(float phase)
            {
                float t = frac(phase);
                return smoothstep(0.0, 0.72, t) * (1.0 - smoothstep(0.72, 1.0, t));
            }

            // Dunes, and the ripples the wind draws on them once they are large enough to be seen.
            // xy = slope toward x and z, z = height around zero. pixel = size of a pixel in hex radii.
            float3 DesertSand(float2 uv, float pixel)
            {
                const float DUNES = 1.55, RIPPLES = 12.0; // ridges per hex radius
                const float2 WIND = float2(0.94, 0.34);
                float2 cells = float2(_MapWidth, _MapHeight) / _HexLattice.z, p = uv * cells;
                float broad = CampaignMacroNoise(uv, cells * 0.42, 23.0), middle = CampaignMacroNoise(uv, cells * 1.6, 59.0);
                // A whole number of ridges goes around the world, so that it closes on itself.
                float dune = p.x * round(DUNES * WIND.x * cells.x) / cells.x + p.y * DUNES * WIND.y + 2.6 * broad + 0.75 * middle;
                float ripple = p.x * round(RIPPLES * WIND.x * cells.x) / cells.x + p.y * RIPPLES * WIND.y + 8.0 * broad + 3.6 * middle
                    + 0.9 * CampaignMacroNoise(uv, cells * 5.0, 91.0);
                // Flat sheets of sand lie between the dunes.
                float2 shown = float2(1.0 - smoothstep(0.20, 0.45, pixel * DUNES), 1.0 - smoothstep(0.22, 0.50, pixel * RIPPLES));
                shown.x *= smoothstep(-0.24, 0.10, CampaignMacroNoise(uv, cells * 0.8, 7.0));
                shown.y *= 0.35 + 0.65 * smoothstep(-0.2, 0.2, CampaignMacroNoise(uv, cells * 1.1, 41.0));
                const float STEP = 0.04;
                float2 slope = float2(SandRidge(dune + STEP) - SandRidge(dune - STEP), SandRidge(ripple + STEP) - SandRidge(ripple - STEP)) / (2.0 * STEP);
                float2 height = float2(SandRidge(dune), SandRidge(ripple)) - 0.45;
                return float3(WIND * dot(slope * float2(0.075, 0.052), shown), dot(height * float2(1.0, 0.4), shown));
            }

            // Sand that the wind drives over the ground in thin, long streaks; gusts come and go.
            float DriftingSand(float2 uv)
            {
                float2 cells = float2(_MapWidth, _MapHeight) / _HexLattice.z;
                float time = _Time.y, bend = 0.8 * CampaignMacroNoise(uv, cells * 0.6, 3.0), row = uv.y * cells.y - 0.36 * uv.x + bend;
                float longStreaks = max(1.0, round(cells.x * 0.55)), shortStreaks = max(1.0, round(cells.x * 1.3)), gusts = max(1.0, round(cells.x * 0.16));
                float streak = 0.6 * CampaignWrappedValueNoise(float2(uv.x * longStreaks - time * 0.62, row * 7.0), longStreaks)
                             + 0.4 * CampaignWrappedValueNoise(float2(uv.x * shortStreaks - time * 1.5, row * 17.0 + 30.0), shortStreaks);
                float gust = CampaignWrappedValueNoise(float2(uv.x * gusts - time * 0.13, row * 0.30 + time * 0.03), gusts);
                return smoothstep(0.52, 0.84, streak) * smoothstep(0.38, 0.72, gust);
            }

            // ===================== Fragment Shader =====================

            float4 frag(Varyings input) : SV_Target
            {
                float2 uv = input.uv;
                // Treat the material's float debug property as an integer mode so
                // values 8-15 selected from HexMapChunkManager reliably hit the
                // custom forward path branches below.
                int terrainDebugMode = (int)round(_TerrainDebugMode);
                // Convert to absolute WS so triplanar UVs are world-anchored (no camera swimming).
                float3 worldPos = GetAbsolutePositionWS(input.positionWS);
                float3 groundDDX = ddx(worldPos), groundDDY = ddy(worldPos);
                float2 groundDx = groundDDX.xz;
                float2 groundDy = groundDDY.xz;
                float3 V = normalize(_WorldSpaceCameraPos - worldPos);
                // Use camera-forward distance: how far the sampled world point
                // lies along the camera view ray. This ties fades strictly to
                // the camera position/direction rather than any map-center or
                // other artifacts.
                float camDist = distance(_WorldSpaceCameraPos, worldPos);

                // Mesh-authored normals are authoritative for stepped tops, bevels, and walls.
                float3 meshNormal = normalize(input.normalWS);
                float3 triWeights = TriplanarWeights(meshNormal);

                // ==========================================================
                // AUTHORITATIVE BASE SUBSTRATE
                // Biome -> BiomeVisualData -> SurfaceFamilyData -> centerSlice.
                // The owning tile supplies the base material. The campaign can soften
                // color boundaries between adjacent dry land surfaces.
                // ==========================================================
                float4 centerSample = SAMPLE_TEXTURE2D_LOD(_BiomeIndexMap, sampler_BiomeIndexMap, uv, 0);
                float centerSlice = round(centerSample.r);
                int centerBiome = clamp((int)(centerSample.g + 0.5), 0, 63);
                bool validCenterSlice = centerSlice >= 0.0 && centerSlice < _TotalSlices;
                if (!validCenterSlice)
                    return float4(1.0, 0.0, 1.0, 1.0); // conspicuous error; never silently white

                float4 biomeParams = _BiomeParams[centerBiome];
                float effectiveTiling = _TriTiling * max(biomeParams.x, 0.01);
                bool isTopFace = meshNormal.y >= 0.70;
                // Canonicalize ghost columns without quantizing the sampling position.
                if (_CampaignStyleEnabled > 0.5 && _EnvironmentArea.z > 0)
                    worldPos.x -= round((worldPos.x - (uv.x - 0.5) * _MapWidth) * _EnvironmentArea.z) / _EnvironmentArea.z;

                bool planarGround = _CampaignStyleEnabled > 0.5 && _UseTriplanar < 0.5;
                if (planarGround) ScatterGround(uv, float2(_MapWidth, _MapHeight));
                bool ownGround = planarGround && centerSample.b < 0.5 && biomeParams.w < 0.5;

                // Flat stepped tops use one predictable XZ planar lookup. Bevels/walls retain
                // triplanar sampling for projection continuity, always from centerSlice.
                float3 baseAlbedo = isTopFace
                    ? SAMPLE_TEXTURE2D_ARRAY(_BiomeAlbedoArray, sampler_BiomeAlbedoArray,
                        worldPos.xz * effectiveTiling, centerSlice).rgb
                    : SampleBiomeTexture(TEXTURE2D_ARRAY_ARGS(_BiomeAlbedoArray, sampler_BiomeAlbedoArray),
                        worldPos, triWeights, centerSlice, effectiveTiling, camDist, uv).rgb;
                [branch] if (ownGround)
                    baseAlbedo = SampleGround(TEXTURE2D_ARRAY_ARGS(_BiomeAlbedoArray, sampler_BiomeAlbedoArray),
                        worldPos.xz * effectiveTiling, centerSlice, groundDx * effectiveTiling, groundDy * effectiveTiling).rgb;
                float3 rawBiomeAlbedo = baseAlbedo;

                // This switch proves the array content and selected slice without any other
                // material, geometry-side, lighting, or gameplay contribution.
                if (_ForceRawTerrainAlbedo > 0.5)
                    return float4(saturate(baseAlbedo), 1.0);

                // Campaign style: the configured biome color becomes the substrate before any
                // geometry material, seasonal response or gameplay overlay. The legacy path
                // keeps the sampled texture untouched.
                bool campaignStyle = _CampaignStyleEnabled > 0.5;
                float2 styleDetail = float2(0.0, 1.0); // x=texture strength, y=normal strength
                float styleFade = 1.0;
                int4 groundIds = centerBiome;
                float4 groundWeights = float4(1,0,0,0);
                float3 styleBiomeColor = baseAlbedo;
                float3 nearbyRelief = 0.0;
                float groundSlice = centerSlice;
                float groundShare = ownGround ? 1.0 : 0.0; // how much of this pixel is land rather than mountain rock, cliff or water
                float mountainFoot = 0.0; // 1 where the surrounding biome covers a mountain's lower slopes
                if (campaignStyle)
                {
                    float styleMountainMask = saturate(centerSample.b);
                    float4 sliceAverage = CampaignSliceAverage(centerSlice);
                    styleDetail = CampaignDetailStrength(centerBiome, styleMountainMask, camDist);
                    styleFade = CampaignDetailFade(camDist);
                    styleBiomeColor = CampaignBiomeColor(centerBiome, styleMountainMask, sliceAverage, baseAlbedo);
                    if (sliceAverage.a > 0.5)
                        baseAlbedo = CampaignStylizeAlbedo(baseAlbedo, styleBiomeColor, sliceAverage, styleDetail.x);
                    [branch]
                    if (_BiomeBlendRadius > 0.0 && styleMountainMask < 0.5 && biomeParams.w < 0.5 && meshNormal.y > 0.1 && input.relief.x < 0.01)
                        baseAlbedo = BlendGroundBiomes(baseAlbedo, centerBiome, uv, worldPos.xz, groundDx, groundDy, camDist, groundIds, groundWeights, nearbyRelief);
                    [branch]
                    if (styleMountainMask > 0.5 && input.relief.x < 0.01)
                    {
                        // Ragged edge: ground climbs gentle slopes and gullies, rock starts lower on steep faces.
                        // Ground covers the very foot everywhere, so it meets the neighboring tiles without a seam.
                        float ragged = CampaignMacroNoise(uv, max(1.0, round(float2(_MapWidth, _MapHeight) / 1.7)), 53.0);
                        float climb = input.relief.z + (0.14 * ragged + 0.16 * (1.0 - saturate(meshNormal.y))) * saturate(input.relief.z * 12.0);
                        mountainFoot = 1.0 - smoothstep(_PeakMix.x * 0.25, _PeakMix.x * 0.75, climb);
                        float4 family = _BiomeSurfaceMap[centerBiome];
                        groundSlice = family.x + clamp(family.w, 0.0, max(0.0, family.y - 1.0));
                        [branch]
                        if (mountainFoot > 0.001 && groundSlice >= 0.0 && groundSlice < _TotalSlices)
                        {
                            groundShare = planarGround && biomeParams.w < 0.5 ? mountainFoot : 0.0;
                            float3 ground = SampleGround(TEXTURE2D_ARRAY_ARGS(_BiomeAlbedoArray, sampler_BiomeAlbedoArray),
                                worldPos.xz * effectiveTiling, groundSlice, groundDx * effectiveTiling, groundDy * effectiveTiling).rgb;
                            float4 groundAverage = CampaignSliceAverage(groundSlice);
                            float3 groundColor = CampaignBiomeColor(centerBiome, 0.0, groundAverage, ground);
                            if (groundAverage.a > 0.5)
                                ground = CampaignStylizeAlbedo(ground, groundColor, groundAverage, CampaignDetailStrength(centerBiome, 0.0, camDist).x);
                            if (_BiomeBlendRadius > 0.0 && meshNormal.y > 0.1)
                                ground = BlendGroundBiomes(ground, centerBiome, uv, worldPos.xz, groundDx, groundDy, camDist, groundIds, groundWeights, nearbyRelief);
                            baseAlbedo = lerp(baseAlbedo, ground, mountainFoot);
                        }
                    }
                }
                float microNormalScale = campaignStyle ? styleDetail.y : 1.0;
                float3 substrateAlbedo = baseAlbedo;

                BiomeSample owningSurface = (BiomeSample)0;
                owningSurface.normalWS = meshNormal;
                owningSurface.mask = float4(0, 1, 0.5, _CampaignGroundDetail.z);
                groundShare *= saturate(1.0 - 5.0 * input.relief.x);
                [branch] if (groundShare < 0.999)
                    owningSurface = SampleFullBiome(centerSlice, centerBiome, worldPos, meshNormal, triWeights, camDist, uv);
                float3 normalWS = owningSurface.normalWS;
                if (campaignStyle)
                    normalWS = normalize(lerp(meshNormal, normalWS, styleDetail.y));
                float4 mask = owningSurface.mask;
                float3 emission = owningSurface.emission;
                float blendedHeight = owningSurface.height;
                float crevice = 0.0; // height above the ground right around it
                [branch] if (groundShare > 0.001)
                {
                    float3 relief;
                    BiomeSample ground = SampleGroundBiome(groundSlice, centerBiome, worldPos.xz, groundDx, groundDy, relief);
                    relief = relief * groundWeights.x + nearbyRelief;
                    float3 groundNormal = lerp(meshNormal, GroundNormal(relief.xy, meshNormal),
                        CampaignDetailStrength(centerBiome, 0.0, camDist).y);
                    normalWS = normalize(lerp(normalWS, groundNormal, groundShare));
                    mask = lerp(mask, ground.mask, groundShare);
                    emission = lerp(emission, ground.emission, groundShare);
                    blendedHeight = lerp(blendedHeight, ground.height, groundShare);
                    crevice = relief.z;
                }

                // ==========================================================
                // GEOMETRY LAYER: cliffs belong only to mesh-authored sides.
                // Use the configured geometric slope band (never the perturbed normal),
                // so vertical walls and bevels keep their intended cliff material.
                // ==========================================================
                float cliffBlendWidth = max(_CliffSlopeBlend, 0.001);
                float sideBlend = 1.0 - smoothstep(
                    _CliffSlopeThreshold - cliffBlendWidth,
                    _CliffSlopeThreshold + cliffBlendWidth,
                    meshNormal.y);
                float3 materialAlbedo = baseAlbedo;
                float4 env = 0;
                float face = campaignStyle ? saturate(input.relief.x) : 0.0;
                float lod = 1.0 - smoothstep(_DetailFadeStart, max(_DetailFadeStart + 0.01, _DetailFadeEnd), camDist);
                if (campaignStyle && _EnvironmentArea.z > 0 && (biomeParams.w < 0.5 || face > 0.01))
                {
                    float2 controlUV = (worldPos.xz - _EnvironmentArea.xy) * _EnvironmentArea.zw;
                    env = SAMPLE_TEXTURE2D_LOD(_EnvironmentMap, sampler_LandBankDistanceTex, controlUV, 0);
                    float mixAmount = (face < 0.01 ? _GroundMix.x : 0.0) * lod * lerp(1.0, mountainFoot, saturate(centerSample.b));
                    [branch] if (mixAmount > 0.001)
                        ContinuousGround(controlUV, worldPos, groundDx, groundDy, groundIds, groundWeights, env, lod, meshNormal, baseAlbedo,
                            mixAmount, materialAlbedo, normalWS, mask, crevice);
                    materialAlbedo *= (1.0 - env.g * _GroundResponse.x) * (1.0 - env.r * _GroundResponse.y);
                }
                // Low spots in the ground catch less light than the grains and tufts around them.
                materialAlbedo *= 1.0 + _GroundFinish.x * clamp(crevice, -0.4, 0.2) * groundShare * styleFade;
                if (campaignStyle) sideBlend *= face > 0.01 ? 1.0 : 0.18;

                // Mountain rock is an independent, Mountain-only slope response. The
                // selected mountain override slice remains the substrate, preserving the
                // owning biome; rock overlays only where the authored mesh becomes steep.
                float mountainMask = saturate(centerSample.b);
                float mountainProminence = saturate(centerSample.a);
                float mountainSlope = 1.0 - saturate(meshNormal.y);
                float mountainBlendWidth = max(_MountainRockSlopeBlend, 0.001);
                float mountainRockBlend = smoothstep(
                    _MountainRockSlopeThreshold - mountainBlendWidth,
                    _MountainRockSlopeThreshold + mountainBlendWidth,
                    mountainSlope);
                mountainRockBlend *= mountainMask * saturate(_MountainRockStrength) * _EnableMountainRockBlend;

                if (campaignStyle && mountainMask > 0.5)
                {
                    float rise = smoothstep(0, max(0.01, _PeakMix.x), input.relief.z) * (1.0 - mountainFoot);
                    mountainRockBlend = rise * saturate(mountainRockBlend + _PeakMix.y * input.relief.z + mountainSlope * 0.42);
                }
                if (mountainRockBlend > 0.001 && _CliffSliceCount > 0.5 && (!campaignStyle || styleFade > 0.001))
                {
                    float mountainHash = frac(sin(dot(worldPos.xz, float2(12.9898, 78.233))) * 43758.5453);
                    float mountainRockSlice = min(floor(mountainHash * _CliffSliceCount), _CliffSliceCount - 1.0);
                    // The style profile uses one stable rock variant instead of a per-fragment hash.
                    if (campaignStyle)
                        mountainRockSlice = clamp(_CampaignRockSlice, 0.0, _CliffSliceCount - 1.0);
                    float3 mountainRockAlbedo;
                    float3 mountainRockNormal;
                    if (_UseMountainTriplanar > 0.5)
                    {
                        mountainRockAlbedo = SampleArrayTriplanar(
                            TEXTURE2D_ARRAY_ARGS(_CliffAlbedoArray, sampler_CliffAlbedoArray),
                            worldPos, triWeights, mountainRockSlice, _MountainRockTiling).rgb;
                        mountainRockNormal = SampleNormalTriplanar(
                            TEXTURE2D_ARRAY_ARGS(_CliffNormalArray, sampler_CliffNormalArray),
                            worldPos, meshNormal, triWeights, mountainRockSlice, _MountainRockTiling);
                    }
                    else
                    {
                        mountainRockAlbedo = SAMPLE_TEXTURE2D_ARRAY(
                            _CliffAlbedoArray, sampler_CliffAlbedoArray,
                            worldPos.xz * _MountainRockTiling, mountainRockSlice).rgb;
                        mountainRockNormal = SampleBiomeNormal(
                            TEXTURE2D_ARRAY_ARGS(_CliffNormalArray, sampler_CliffNormalArray),
                            worldPos, meshNormal, triWeights, mountainRockSlice,
                            _MountainRockTiling, camDist, uv);
                    }
                    if (campaignStyle)
                    {
                        float2 rockDetail = saturate(_CampaignMountainDetail.xy) * styleFade;
                        mountainRockAlbedo = CampaignStylizeAlbedo(mountainRockAlbedo, _CampaignMountainRockColor.rgb,
                            _CampaignRockAverageColor, rockDetail.x);
                        mountainRockNormal = normalize(lerp(meshNormal, mountainRockNormal, rockDetail.y));
                    }
                    materialAlbedo = lerp(materialAlbedo, mountainRockAlbedo, mountainRockBlend);
                    normalWS = normalize(lerp(normalWS, mountainRockNormal,
                        saturate(mountainRockBlend * _MountainNormalStrength)));
                    mask.a = lerp(mask.a, max(0.05, mask.a * 0.3), mountainRockBlend);
                }

                float3 stoneTint = lerp(float3(0.94,0.98,1.04),float3(1.22,0.84,0.60),smoothstep(0.55,0.84,input.relief.w)*(1-smoothstep(0.18,0.48,env.r)));
                stoneTint = lerp(stoneTint, float3(0.74,0.82,0.74), smoothstep(0.48,0.84,env.r) * input.relief.w);
                [branch] if (face > 0.01 && _GroundOptional.z >= 0)
                {
                    materialAlbedo = lerp(materialAlbedo, _LedgeColor.rgb, face * (1-styleFade));
                    [branch] if (styleFade > 0.001)
                        RockFace(worldPos, groundDDX, groundDDY, meshNormal, triWeights, face * styleFade, styleFade, materialAlbedo, normalWS, mask);
                }
                else if (sideBlend > 0.001 && _CliffStrength > 0.001 && _CliffSliceCount > 0.5)
                {
                    float hash = frac(sin(dot(worldPos.xz, float2(12.9898, 78.233))) * 43758.5453);
                    // floor(hash * count) covers [0, count-1] and remains valid for
                    // a one-slice array (the previous rounding could select slice 1).
                    float cliffSlice = min(floor(hash * _CliffSliceCount), _CliffSliceCount - 1.0);
                    if (campaignStyle)
                        cliffSlice = clamp(_CampaignRockSlice, 0.0, _CliffSliceCount - 1.0);
                    float cliffAmount = saturate(sideBlend * _CliffStrength);
                    float3 cliffAlbedo = SampleBiomeTexture(
                        TEXTURE2D_ARRAY_ARGS(_CliffAlbedoArray, sampler_CliffAlbedoArray),
                        worldPos, triWeights, cliffSlice, _CliffTiling, camDist, uv).rgb;
                    float3 cliffNormal = SampleBiomeNormal(
                        TEXTURE2D_ARRAY_ARGS(_CliffNormalArray, sampler_CliffNormalArray),
                        worldPos, meshNormal, triWeights, cliffSlice, _CliffTiling, camDist, uv);
                    if (campaignStyle)
                    {
                        float2 cliffDetail = saturate(_CampaignMountainDetail.xy) * styleFade;
                        float3 cliffColor = lerp(_CampaignCliffColor.rgb, styleBiomeColor, saturate(_CampaignCliffBiomeInfluence));
                        cliffAlbedo = CampaignStylizeAlbedo(cliffAlbedo, cliffColor, _CampaignRockAverageColor, cliffDetail.x);
                        cliffNormal = normalize(lerp(meshNormal, cliffNormal, cliffDetail.y));
                    }
                    materialAlbedo = lerp(materialAlbedo, cliffAlbedo, cliffAmount);
                    normalWS = normalize(lerp(normalWS, cliffNormal, cliffAmount));
                    mask.a = lerp(mask.a, max(0.05, mask.a * 0.3), cliffAmount);
                }

                if (face < 0.01 && lod > 0.01 && _EnableHillRockPatches > 0.5 && _CliffSliceCount > 0.5)
                {
                    float hillMask = SAMPLE_TEXTURE2D_LOD(_HillMaskTex, sampler_BiomeIndexMap, uv, 0).r;
                    if (hillMask > 0.5 && _HillRockCoverage > 0.001 && _HillRockBlend > 0.001)
                    {
                        float patchScale = max(_HillRockPatchScale, 0.1);
                        float wrapPeriod = _HillRockWrapPeriod;
                        float wrapCycles = wrapPeriod > 0.001
                            ? max(1.0, floor(wrapPeriod / patchScale + 0.5))
                            : 0.0;
                        float3 patchWorldPos = worldPos;
                        if (wrapCycles > 0.0)
                            patchWorldPos.x *= wrapCycles * patchScale / wrapPeriod;

                        float seed = _HillRockSeed;
                        float patchPhaseX = patchWorldPos.x * (6.2831853 / patchScale);
                        float patchPhaseZ = patchWorldPos.z * (6.2831853 / patchScale);
                        float broadNoise = sin(patchPhaseX + seed * 0.017) *
                                           sin(patchPhaseZ + seed * 0.031);
                        float fineNoise = sin(patchPhaseX * 1.83 + seed * 0.047) *
                                          cos(patchPhaseZ * 1.61 - seed * 0.023);
                        float noiseSignal = saturate(0.5 + (broadNoise * 0.32 + fineNoise * 0.18) *
                            (0.35 + 0.65 * saturate(_HillRockNoise)));
                        float softness = max(_HillRockSoftness, 0.01);
                        float coverage = smoothstep(
                            1.0 - saturate(_HillRockCoverage) - softness,
                            1.0 - saturate(_HillRockCoverage) + softness,
                            noiseSignal);
                        float hillSlope = 1.0 - saturate(meshNormal.y);
                        float slopeMask = smoothstep(
                            _HillRockSlope,
                            _HillRockSlope + softness,
                            hillSlope);
                        slopeMask *= smoothstep(0.35, 0.55, meshNormal.y);
                        float patchAmount = saturate(hillMask * coverage * slopeMask * _HillRockBlend);

                        if (patchAmount > 0.001)
                        {
                            float patchSlice = clamp(_CampaignRockSlice, 0.0, _CliffSliceCount - 1.0);
                            float patchTiling = 1.0 / patchScale;
                            float3 patchAlbedo = SampleBiomeTexture(
                                TEXTURE2D_ARRAY_ARGS(_CliffAlbedoArray, sampler_CliffAlbedoArray),
                                patchWorldPos, triWeights, patchSlice, patchTiling, camDist, uv).rgb;
                            float3 patchNormal = SampleBiomeNormal(
                                TEXTURE2D_ARRAY_ARGS(_CliffNormalArray, sampler_CliffNormalArray),
                                patchWorldPos, meshNormal, triWeights, patchSlice, patchTiling, camDist, uv);
                            float2 patchDetail = saturate(_CampaignMountainDetail.xy) * styleFade;
                            patchAlbedo = CampaignStylizeAlbedo(
                                patchAlbedo, _CampaignCliffColor.rgb, _CampaignRockAverageColor, patchDetail.x);
                            patchNormal = normalize(lerp(meshNormal, patchNormal, patchDetail.y));
                            materialAlbedo = lerp(materialAlbedo, patchAlbedo, patchAmount);
                            normalWS = normalize(lerp(normalWS, patchNormal,
                                saturate(patchAmount * _HillRockNormal)));
                            mask.a = lerp(mask.a, max(0.05, mask.a * 0.45), patchAmount);
                        }
                    }
                }

                if (campaignStyle)
                    materialAlbedo *= lerp(1.0,stoneTint,max(face,mountainRockBlend));
                if (_LandBankWidth > 0.001 && _LandBankArea.z > 0.0 && face < 0.01)
                {
                    float2 bankUV = (worldPos.xz - _LandBankArea.xy) * _LandBankArea.zw;
                    float bankDistance = SAMPLE_TEXTURE2D_LOD(_LandBankDistanceTex, sampler_LandBankDistanceTex, bankUV, 0).r;
                    [branch] if (bankDistance < _LandBankWidth * 2.5 && bankDistance >= -max(0.08, _LandBankWidth * _ShoreMix.y))
                        PaintBank(bankUV, bankDistance, worldPos, groundDx, groundDy, meshNormal, styleFade, materialAlbedo, normalWS, mask);
                }

                // Mask convention: R=metallic, G=AO, B=height, A=smoothness.
                // It controls response only; no mask channel participates in substrate color.
                float rawMetallicChannel = saturate(mask.r);
                float rawAOChannel = saturate(mask.g);
                float rawSmoothnessChannel = saturate(mask.a);
                float metallic = 0.0; // campaign earth is non-metallic; explicit ice may override
                float ao = saturate(rawAOChannel * _AOIntensity);
                int roIdxP = centerBiome >> 2;
                int roCompP = centerBiome & 3;
                float roughnessOffset = _BiomeRoughnessOffsets[roIdxP][roCompP];
                float smoothness = min(saturate(rawSmoothnessChannel * _SmoothnessMultiplier - roughnessOffset), campaignStyle ? 0.8 : 0.45);
                if (campaignStyle)
                {
                    metallic = lerp(saturate(_CampaignGroundDetail.w), rawMetallicChannel, max(face, _GroundMix.x * lod));
                    smoothness = lerp(saturate(_CampaignGroundDetail.z), smoothness, max(face, lod));
                    // Texture AO is micro-detail, so it fades with distance like the albedo detail.
                    ao = lerp(1.0, ao, styleFade);
                }

                // Seasonal material stage begins as an exact copy of the geometry material.
                float3 seasonalAlbedo = materialAlbedo;
                // ==========================================================
                // SNOW OVERLAY WITH NORMAL PERTURBATION (#8)
                // ==========================================================
                float biomeWinterSnow = biomeParams.y;
                float isWaterBiome = biomeParams.w;

                float2 freezeUV = uv * _FreezeMask_ST.xy + _FreezeMask_ST.zw;
                float4 freezeMaskSample = SAMPLE_TEXTURE2D(_FreezeMaskTex, sampler_BiomeIndexMap, freezeUV);
                float freezeAmount = saturate(freezeMaskSample.r * _FreezeProgress);
                float lakeMask = saturate(freezeMaskSample.g);
                float riverMask = saturate(freezeMaskSample.b);

                // Allow zero retention (no forced baseline). Previously used a hard 0.3 minimum
                // which prevented per-biome zero-snow behavior. Use 0.0 -> 1.0 mapping so
                // biome value of 0 produces no snow when other factors are zero.
                float snowRetention = biomeWinterSnow;
                if (campaignStyle)
                {   // Snow fades out over the border to a biome that keeps less of it, like the ground itself.
                    int4 near = max(groundIds, 0);
                    float4 kept = float4(_BiomeParams[near.x].y, _BiomeParams[near.y].y, _BiomeParams[near.z].y, _BiomeParams[near.w].y);
                    snowRetention = saturate(dot(kept, groundWeights));
                }
                // Base snow mask based on slope/normal and global amount
                float snowMask = _EnableSeasonalSnow * saturate(meshNormal.y) * _GlobalSnowAmount * snowRetention * snowRetention;
                snowMask *= smoothstep(0.4, 0.7, meshNormal.y);
                snowMask *= (1.0 - isWaterBiome);

                // Sample per-chunk season mask (if provided) to modulate snow/wet/dry per-tile.
                float2 seasonUV = uv * _TileSeasonMask_ST.xy + _TileSeasonMask_ST.zw;
                float4 seasonMaskSample = SAMPLE_TEXTURE2D(_TileSeasonMask, sampler_BiomeIndexMap, seasonUV);
                // .g = wet, .b = dry. Its snow (.r) is not used: the hexes at a chunk's rim reach beyond the texture of their
                // chunk and would stay green there. _GlobalSnowAmount says whether it is winter, the biome how much snow stays.
                if (campaignStyle && mountainMask > 0.5)
                {
                    float lineHeight = _PeakMix.z + (input.relief.w - 0.5) * 0.68;
                    float alpine = smoothstep(lineHeight - _PeakMix.w, lineHeight + _PeakMix.w, input.relief.z);
                    snowMask = max(snowMask, alpine * smoothstep(0.42, 0.84, meshNormal.y));
                }

                if (snowMask > 0.01)
                {
                    seasonalAlbedo = lerp(seasonalAlbedo, _SnowColor.rgb, snowMask);
                    smoothness = lerp(smoothness, _SnowSmoothness, snowMask);

                    // Procedural snow normal perturbation (soft bumps)
                    float2 snowUV = worldPos.xz * _SnowNormalTiling;
                    float snowNx = sin(snowUV.x * 6.2831 + snowUV.y * 3.14) * 0.5
                                 + sin(snowUV.x * 12.566 - snowUV.y * 7.85) * 0.25;
                    float snowNy = cos(snowUV.y * 6.2831 - snowUV.x * 2.71) * 0.5
                                 + cos(snowUV.y * 15.707 + snowUV.x * 4.33) * 0.25;
                    float3 snowPerturb = normalize(float3(
                        snowNx * _SnowNormalStrength * snowMask,
                        1.0,
                        snowNy * _SnowNormalStrength * snowMask));
                    normalWS = normalize(lerp(normalWS, snowPerturb, snowMask * 0.5 * microNormalScale));

                    // View-dependent snow sparkle (glinting highlights)
                    float sparkleHash = frac(sin(dot(floor(worldPos.xz * 50.0 + V.xz * 10.0),
                        float2(12.9898, 78.233))) * 43758.5453);
                    float sparkle = pow(saturate(dot(reflect(-V, normalWS), float3(0, 1, 0))), 32.0)
                                  * sparkleHash;
                    emission += sparkle * _SnowSparkleStrength * snowMask;
                }

                // ==========================================================
                // PER-BIOME INHERENT WETNESS
                // Driven by biomeParams.z (inherentWetness from BiomeVisualData).
                // Wet biomes (swamps, marshes) get darkened albedo + boosted smoothness.
                // No seasonal gating — this is the texture's natural look.
                // ==========================================================
                float inherentWet = saturate(max(biomeParams.z, seasonMaskSample.g)) * _EnableWetnessVisuals;
                if (inherentWet > 0.01)
                {
                    // Darken albedo (wet surfaces absorb more light)
                    seasonalAlbedo *= 1.0 - inherentWet * min(_WetAlbedoDarkenMaximum, 0.10);

                    // Boost smoothness (wet surfaces are glossier)
                    // The campaign style keeps wet ground matte-damp; full puddle gloss reads as plastic from above.
                    float wetSmoothnessCap = campaignStyle ? 0.3 : 0.99;
                    smoothness = lerp(smoothness, min(smoothness + _WetSmoothnessBoost, wetSmoothnessCap), inherentWet);

                    // Subtle normal perturbation for puddles/wetness feel
                    float2 wetUV = worldPos.xz * _WetNormalTiling;
                    float wetNx = sin(wetUV.x * 6.2831 + wetUV.y * 3.14) * 0.25
                                + sin(wetUV.x * 12.566 - wetUV.y * 7.85) * 0.125;
                    float wetNy = cos(wetUV.y * 6.2831 - wetUV.x * 2.71) * 0.25
                                + cos(wetUV.y * 15.707 + wetUV.x * 4.33) * 0.125;
                    float3 wetPerturb = normalize(float3(
                        wetNx * _WetNormalStrength * inherentWet,
                        1.0,
                        wetNy * _WetNormalStrength * inherentWet));

                    normalWS = normalize(lerp(normalWS, wetPerturb, inherentWet * 0.5 * microNormalScale));
                }

                // ==========================================================
                // SWAMP
                // Pools between hummocks of moss. Biomes with a wetness of 1 stand under water like this.
                // ==========================================================
                float swampWater = 0.0, swampDepth = 0.0;
                [branch] if (campaignStyle && groundShare > 0.5 && _HexLattice.z > 0.0)
                {
                    float marsh = dot(groundWeights, step(0.9, float4(_BiomeParams[groundIds.x].z, _BiomeParams[groundIds.y].z,
                        _BiomeParams[groundIds.z].z, _BiomeParams[groundIds.w].z)));
                    [branch] if (marsh > 0.2)
                    {
                        swampDepth = SwampDepth(uv, marsh, clamp(crevice, -0.5, 0.5));
                        float level = smoothstep(0.93, 0.98, meshNormal.y); // water does not stand on slopes
                        float mud = smoothstep(-0.17, -0.01, swampDepth) * smoothstep(0.2, 0.6, marsh) * lerp(0.35, 1.0, level);
                        seasonalAlbedo = lerp(seasonalAlbedo, seasonalAlbedo * 0.22 + float3(0.065, 0.052, 0.031), mud * 0.92 * (1.0 - 0.8 * snowMask));
                        smoothness = lerp(smoothness, 0.62, mud * (1.0 - snowMask));
                        swampWater = smoothstep(0.0, 0.022 + 1.2 * (length(groundDx) + length(groundDy)) / _HexLattice.z, swampDepth) * level;
                    }
                }

                // ==========================================================
                // DESERT
                // ==========================================================
                [branch] if (campaignStyle && groundShare > 0.3 && _HexLattice.z > 0.0 && _DesertSand.y + _DesertSand.z > 0.0)
                {
                    float desert = dot(groundWeights, step(abs(float4(groundIds) - _DesertSand.x), 0.5)) * groundShare * (1.0 - snowMask);
                    desert = smoothstep(0.2, 0.8, desert) * smoothstep(0.72, 0.93, meshNormal.y);
                    [branch] if (desert > 0.01)
                    {
                        float3 sand = DesertSand(uv, 0.5 * (length(groundDx) + length(groundDy)) / _HexLattice.z);
                        float amount = desert * _DesertSand.y;
                        normalWS = normalize(normalWS + float3(-sand.x, 0.0, -sand.y) * amount);
                        // Coarse, red grains stay in the troughs, fine and pale ones gather on the crests.
                        seasonalAlbedo *= lerp(1.0, (1.0 + 0.15 * sand.z) * lerp(float3(1.03, 0.95, 0.85), float3(1.02, 1.03, 1.05), saturate(sand.z * 0.5 + 0.5)), amount);
                        float drift = DriftingSand(uv) * desert * _DesertSand.z;
                        seasonalAlbedo = lerp(seasonalAlbedo, seasonalAlbedo * 0.45 + float3(0.44, 0.35, 0.24), drift * 0.55);
                        normalWS = normalize(lerp(normalWS, meshNormal, drift * 0.5));
                    }
                }

                // ==========================================================
                // FROZEN WATER BLEND
                // ==========================================================
                if (_EnableFreezeVisuals > 0.5 && freezeAmount > 0.001 && (lakeMask > 0.001 || riverMask > 0.001))
                {
                    BiomeSample lakeIce = SampleIceSurface(
                        false,
                        worldPos,
                        meshNormal,
                        triWeights,
                        camDist,
                        uv);

                    BiomeSample riverIce = SampleIceSurface(
                        true,
                        worldPos,
                        meshNormal,
                        triWeights,
                        camDist,
                        uv);

                    float waterTypeWeight = max(lakeMask, riverMask);
                    float totalWater = max(lakeMask + riverMask, 1e-5);
                    float lakeWeight = lakeMask / totalWater;
                    float riverWeight = riverMask / totalWater;

                    float3 iceAlbedo = lakeIce.albedo * lakeWeight + riverIce.albedo * riverWeight;
                    float3 iceNormal = normalize(lakeIce.normalWS * lakeWeight + riverIce.normalWS * riverWeight);
                    float4 iceMask = lakeIce.mask * lakeWeight + riverIce.mask * riverWeight;
                    float iceHeight = lakeIce.height * lakeWeight + riverIce.height * riverWeight;

                    float solidIceBlend = saturate((freezeAmount - _FreezeOpaqueThreshold) / max(1.0 - _FreezeOpaqueThreshold, 0.001));
                    float finalFreezeBlend = saturate(max(freezeAmount, solidIceBlend) * waterTypeWeight);

                    seasonalAlbedo = lerp(seasonalAlbedo, iceAlbedo, finalFreezeBlend);
                    normalWS = normalize(lerp(normalWS, iceNormal, finalFreezeBlend));
                    metallic = lerp(metallic, saturate(iceMask.r), finalFreezeBlend);
                    ao = lerp(ao, saturate(iceMask.g), finalFreezeBlend);
                    smoothness = lerp(smoothness, saturate(iceMask.a), finalFreezeBlend);
                    blendedHeight = lerp(blendedHeight, iceHeight, finalFreezeBlend);
                }

                // Optional authored dry/autumn response is isolated from biome identity.
                // It is deliberately restrained and never moves the substrate toward white.
                if (_EnableSeasonalColorVariation > 0.5 && seasonMaskSample.b > 0.001)
                {
                    float dryAmount = saturate(seasonMaskSample.b * _SeasonalColorStrength);
                    float luminance = dot(seasonalAlbedo, float3(0.2126, 0.7152, 0.0722));
                    float3 dryColor = lerp(seasonalAlbedo, luminance.xxx, 0.25) * 0.96;
                    seasonalAlbedo = lerp(seasonalAlbedo, dryColor, dryAmount);
                }

                float3 materialColor = seasonalAlbedo;

                // Large-scale tonal variation breaks up uniform biome fields at strategic zoom.
                float macroLandMask = 1.0 - saturate(isWaterBiome);
                if (macroLandMask > 0.001 && (_CampaignMacroVariation.x > 0.0001 || _CampaignMacroVariation.y > 0.0001))
                {
                    float2 macroCells = _CampaignMacroVariation.zw;
                    float macroBrightness = CampaignMacroNoise(uv, macroCells, 0.0);
                    float macroSaturation = CampaignMacroNoise(uv, macroCells, 57.0);
                    materialColor *= 1.0 + macroBrightness * 2.0 * _CampaignMacroVariation.x * macroLandMask;
                    float macroLuma = dot(materialColor, float3(0.2126, 0.7152, 0.0722));
                    materialColor = max(0.0, lerp(macroLuma.xxx, materialColor,
                        1.0 + macroSaturation * 2.0 * _CampaignMacroVariation.y * macroLandMask));
                }

                // Debug 8-11 are intentionally evaluated after the full custom
                // surface path above so those modes are visibly connected to the
                // runtime shader branch rather than bypassing it early.
                // Debug 8: raw metallic mask channel.
                if (terrainDebugMode == 13)
                    return float4((mountainMask * mountainProminence).xxx, 1.0);
                if (terrainDebugMode == 14)
                    return float4(saturate(mountainRockBlend).xxx, 1.0);

                if (terrainDebugMode == 8)
                {
                    return float4(rawMetallicChannel.xxx, 1.0);
                }

                // Debug 9: raw ambient-occlusion mask channel.
                if (terrainDebugMode == 9)
                {
                    return float4(rawAOChannel.xxx, 1.0);
                }

                // Debug 10: raw smoothness mask channel.
                if (terrainDebugMode == 10)
                {
                    return float4(rawSmoothnessChannel.xxx, 1.0);
                }

                // Debug 11: final computed PBR values after custom overlays.
                // R = metallic, G = AO/spec occlusion, B = smoothness.
                if (terrainDebugMode == 11)
                {
                    return float4(metallic, ao, smoothness, 1.0);
                }

                // Debug 1-3 show raw surface, substrate, and final unlit albedo.
                // These return before production lighting.
                if (terrainDebugMode == 1)
                    return float4(saturate(rawBiomeAlbedo), 1.0);
                if (terrainDebugMode == 2)
                    return float4(saturate(substrateAlbedo), 1.0);
                if (terrainDebugMode == 3)
                    return float4(saturate(materialColor), 1.0);
                if (terrainDebugMode == 5)
                {
                    float sliceDebug = centerSlice / max(_TotalSlices, 1.0);
                    float biomeDebug = centerBiome / max(_BiomeCount, 1.0);
                    return float4(sliceDebug, biomeDebug, 0.0, 1.0);
                }
                if (terrainDebugMode == 6)
                    return float4(normalize(normalWS) * 0.5 + 0.5, 1.0);
                // Macro geometry only, before any SurfaceFamily normal-map detail.
                if (terrainDebugMode == 12)
                    return float4(normalize(meshNormal) * 0.5 + 0.5, 1.0);
                if (terrainDebugMode == 7)
                    return float4(saturate(mask.rgb), 1.0);

                // All biome, cliff, snow, wetness, and ice perturbations are complete.
                // Simple Campaign must use this final surface normal; meshNormal remains
                // reserved for geometry/material classification such as the cliff overlay.
                float3 finalSurfaceNormalWS = normalize(normalWS);

                // The land takes the same sun, sky and exposure as units and cities (see SceneLight.hlsl).
                float3 campaignLightDir = normalize(SceneSunDirection());
                // Wrapped diffuse softens the terminator so relief reads as rounded volume.
                float campaignWrap = saturate(_CampaignWrapLighting);
                float campaignNdotL = saturate((dot(finalSurfaceNormalWS, campaignLightDir) + campaignWrap)
                    / (1.0 + campaignWrap));
                if (campaignStyle) campaignNdotL = lerp(campaignNdotL, saturate(dot(meshNormal, campaignLightDir)), _ReliefMix.z * (1.0 - groundShare));
                float3 campaignAmbient = SceneSky(finalSurfaceNormalWS);
                // Real HDRP cascaded sun shadows: hills, trees, units and buildings shade the ground.
                // Only the direct term is shadowed, so shaded ground keeps the sky/bounce fill.
                float campaignShadow = SceneSunShadow(input.positionCS, input.positionWS, normalize(meshNormal), _CampaignShadowStrength);
                [branch] if (campaignStyle && _CloudShade > 0.001)
                {
                    float cloud = CampaignWrappedValueNoise(float2(uv.x * 9.0 + _Time.y * 0.014,uv.y * 6.0 + _Time.y * 0.005),9);
                    campaignShadow *= 1 - _CloudShade * smoothstep(0.32,0.76,cloud);
                }
                float3 sceneSun = SceneSunColor();
                float3 campaignDirect = campaignNdotL * campaignShadow * sceneSun;
                // Slopes that face the sun may exceed the texture brightness; the tonemapper rolls them off.
                // Add restrained geometry occlusion to the authored AO. This makes stepped
                // bevels and walls readable even when a surface family's AO map is white.
                float geometryAO = lerp(0.62, 1.0, saturate(meshNormal.y));
                if (campaignStyle)
                    geometryAO *= (1.0 - _ReliefMix.y * saturate(input.relief.y)) * (1.0 - _ReliefMix.w * env.g);
                float campaignAO = lerp(1.0, min(saturate(ao), geometryAO),
                    saturate(_CampaignAOStrength));
                // Height shading: channels and low coasts sink, uplands lift slightly.
                float heightSpan = max(_CampaignHeightRange.y - _CampaignHeightRange.x, 0.001);
                float height01 = (worldPos.y - _CampaignHeightRange.x) / heightSpan;
                float heightStrength = saturate(_CampaignHeightRange.z);
                float heightShade = clamp(1.0 + (height01 - _CampaignHeightRange.w) * heightStrength * 1.5,
                    1.0 - heightStrength, 1.0 + heightStrength * 0.6);
                // Contact shading from the screen: ground darkens under trees, cliffs, units and buildings.
                float contactAO = 1.0 - LOAD_TEXTURE2D_X(_AmbientOcclusionTexture, uint2(input.positionCS.xy)).x;
                float3 campaignShade = campaignAmbient * campaignAO * contactAO
                    + campaignDirect * lerp(1.0, campaignAO, 0.4) * lerp(1.0, contactAO, 0.4);
                campaignShade = min(campaignShade, 2.5);
                float3 simpleCampaignLit = materialColor * campaignShade * heightShade;

                // Bumps smaller than a pixel widen the highlight instead of making it sparkle.
                float3 bumpDx = ddx(finalSurfaceNormalWS), bumpDy = ddy(finalSurfaceNormalWS);
                // Physically based highlight: wet mud, ice and beaches catch the sun while dry soil stays matte.
                if (_CampaignSpecularStrength > 0.0001)
                {
                    float roughness = max(1.0 - smoothness, 0.08);
                    roughness *= roughness;
                    roughness = sqrt(saturate(roughness * roughness + min(0.5 * (dot(bumpDx, bumpDx) + dot(bumpDy, bumpDy)), 0.18)));
                    float3 campaignH = normalize(campaignLightDir + V);
                    float specNdotL = saturate(dot(finalSurfaceNormalWS, campaignLightDir));
                    float specNdotV = max(dot(finalSurfaceNormalWS, V), 0.05);
                    float highlight = DV_SmithJointGGX(saturate(dot(finalSurfaceNormalWS, campaignH)), specNdotL, specNdotV, roughness)
                        * (0.04 + 0.96 * pow(1.0 - saturate(dot(campaignLightDir, campaignH)), 5.0)) * PI * specNdotL;
                    float skyShine = (0.04 + max(smoothness - 0.04, 0.0) * pow(1.0 - saturate(specNdotV), 5.0)) * smoothness;
                    simpleCampaignLit += saturate(_CampaignSpecularStrength) * campaignAO * contactAO *
                        (min(highlight, 2.0) * campaignShadow * sceneSun
                         + skyShine * 2.0 * SceneSky(float3(0.0, 1.0, 0.0)));
                }

                [branch] if (swampWater > 0.001)
                {
                    float3 pool = SwampWater(uv, worldPos, V, swampDepth, campaignLightDir, sceneSun * campaignShadow,
                        (campaignAmbient + saturate(campaignLightDir.y) * campaignShadow * sceneSun) * contactAO,
                        saturate(_GlobalSnowAmount * biomeWinterSnow * 1.5));
                    simpleCampaignLit = lerp(simpleCampaignLit, pool * heightShade, swampWater);
                }

                if (terrainDebugMode == 4)
                {
                    return float4(saturate(simpleCampaignLit), 1.0);
                }

                // Simple Campaign is the sole production lighting model. Seasonal material
                // treatment is complete before this point; gameplay overlays follow below.
                float3 finalColor = simpleCampaignLit;
                if (campaignStyle)
                {
                    // Only the distance beyond the ground below the camera counts, so zooming out stays clear
                    // and the land pales toward the horizon.
                    float hazeDistance = max(0.0, camDist - 1.15 * abs(_WorldSpaceCameraPos.y - worldPos.y));
                    float haze = smoothstep(_Haze.x, max(_Haze.x + 0.01, _Haze.y), hazeDistance);
                    float luma = dot(finalColor, float3(0.2126, 0.7152, 0.0722));
                    finalColor = lerp(lerp(finalColor, luma.xxx, haze * _Haze.w), _HazeColor.rgb, haze * _Haze.z);
                }

                // Movement range is fogged with the ground. Work in canonical map space
                // so copies in wrapped columns reference the same six edge bits.
                if (_RangeGrid.z > 0)
                {
                    int index = DecodeTileIndex(uv);
                    int width = (int)_RangeGrid.z;
                    int2 cell = int2(index % width, index / width);
                    int bits = (int)round(LOAD_TEXTURE2D(_MovementEdges, cell).r * 255);
                    if ((bits & 64) != 0)
                    {
                        float2 center = _RangeGrid.xy + float2((cell.x + 0.5 * (cell.y & 1)) * 1.7320508, cell.y * 1.5) * _RangeRadius;
                        float2 offset = ((uv - 0.5) * float2(_MapWidth, _MapHeight) - center) / _RangeRadius;
                        float period = width * 1.7320508;
                        offset.x -= round(offset.x / period) * period;
                        float edgeDist = max(abs(offset.x), 0.5 * abs(offset.x) + 0.8660254 * abs(offset.y));
                        if ((bits & 128) != 0)
                        {
                            float border = smoothstep(0.795,0.842,edgeDist);
                            finalColor = lerp(finalColor,float3(0.84,0.57,0.19),0.055+0.72*border);
                        }
                        finalColor = lerp(finalColor, float3(0.12, 0.65, 0.8), 0.08 * smoothstep(0.56, 0.83, edgeDist));
                        if ((bits & 63) != 0)
                        {
                            [unroll] for (int d = 0; d < 6; d++)
                            {
                                float angle = d * 1.04719755;
                                float dist = dot(offset, float2(cos(angle), sin(angle)));
                                if ((bits & (1 << d)) != 0)
                                    finalColor = lerp(finalColor, float3(1.0, 0.25, 0.055), 0.85 * smoothstep(0.74, 0.80, dist));
                            }
                        }
                    }
                }

                // Gameplay presentation is applied after the terrain material and lighting.
                if (_EnableMapMode > 0.5)
                {
                    float4 mapModeColor = SAMPLE_TEXTURE2D(_MapModeOverlay, sampler_BiomeIndexMap, uv);
                    finalColor = lerp(finalColor, mapModeColor.rgb, saturate(mapModeColor.a));
                }
                // Borders and the hovered tile. Below the water line the sheet on the water carries them instead.
                float2 onMap = (uv - 0.5) * float2(_MapWidth, _MapHeight);
                float dry = step(_WaterMarkHeight, worldPos.y);
                float4 border = TerritoryBorder(onMap, _HexLattice);
                finalColor = lerp(finalColor, border.rgb, border.a * dry);
                if (_EnableTerrainHighlights > 0.5 && _HighlightTileIndex >= 0.0)
                {
                    float4 mark = MarkedTile(TileEdge(onMap, (int)(_HighlightTileIndex + 0.5), _HexLattice), _HighlightColor);
                    finalColor = lerp(finalColor, mark.rgb, mark.a * dry);
                }

                // ==========================================================
                // HEX GRID OVERLAY (simple biome-edge detection)
                // Samples the biome index map and darkens/tints edges between
                // neighboring biome slices. Controlled by material properties.
                // ==========================================================
                if (_ShowHexGrid > 0.5)
                {
                    // center and 4-neighbors
                    float center = DecodeTileIndex(uv);
                    float2 bstep = _BiomeIndexMap_TexelSize.xy;
                    float r = DecodeTileIndex(uv + float2(bstep.x, 0));
                    float l = DecodeTileIndex(uv - float2(bstep.x, 0));
                    float u = DecodeTileIndex(uv + float2(0, bstep.y));
                    float d = DecodeTileIndex(uv - float2(0, bstep.y));

                    float edgeCount = 0.0;
                    edgeCount += (abs(center - r) > 0.5) ? 1.0 : 0.0;
                    edgeCount += (abs(center - l) > 0.5) ? 1.0 : 0.0;
                    edgeCount += (abs(center - u) > 0.5) ? 1.0 : 0.0;
                    edgeCount += (abs(center - d) > 0.5) ? 1.0 : 0.0;

                    // fade by camera distance
                    float fade = 1.0;
                    if (_HexGridFadeDistance > 0.01)
                        fade = saturate(1.0 - camDist / _HexGridFadeDistance);

                    float mask = saturate(edgeCount) * fade * _ShowHexGrid;

                    // apply color tint where edges found
                    finalColor = lerp(finalColor, _HexGridColor.rgb, mask * _HexGridColor.a);
                }

                return float4(finalColor, 1.0);
            }
            ENDHLSL
        }

        // =============================================================
        // PASS 2: SHADOW CASTER
        // =============================================================
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            Cull Back
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma target 4.5

            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.high-definition-config/Runtime/ShaderConfig.cs.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Material.hlsl"

            // Distance-adaptive tessellation factor
            float CalcTessellationFactor(float3 positionWS)
            {
                // HDRP often uses camera-relative rendering for "world space" positions.
                // For world-anchored texturing / distances we must operate in absolute WS,
                // otherwise textures appear to "swim" as the camera moves.
                float3 absPosWS = GetAbsolutePositionWS(positionWS);
                float dist = distance(absPosWS, _WorldSpaceCameraPos);
                float f = 1.0 - saturate((dist - _TessellationFadeStart) /
                    max(_TessellationFadeEnd - _TessellationFadeStart, 0.01));
                return max(f * _TessellationFactor, 1.0);
            }

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            #ifdef _TESSELLATION_ON

            struct HullCP
            {
                float3 positionOS : INTERNALTESSPOS;
                float2 uv : TEXCOORD0;
            };

            struct TessFactors
            {
                float edge[3] : SV_TessFactor;
                float inside : SV_InsideTessFactor;
            };

            HullCP vert(Attributes input)
            {
                HullCP o;
                o.positionOS = input.positionOS;
                o.uv = input.uv;
                return o;
            }

            TessFactors PatchConst(InputPatch<HullCP, 3> patch)
            {
                TessFactors f;
                float3 p0 = TransformObjectToWorld(patch[0].positionOS);
                float3 p1 = TransformObjectToWorld(patch[1].positionOS);
                float3 p2 = TransformObjectToWorld(patch[2].positionOS);
                f.edge[0] = CalcTessellationFactor((p1 + p2) * 0.5);
                f.edge[1] = CalcTessellationFactor((p2 + p0) * 0.5);
                f.edge[2] = CalcTessellationFactor((p0 + p1) * 0.5);
                f.inside = (f.edge[0] + f.edge[1] + f.edge[2]) / 3.0;
                return f;
            }

            [domain("tri")]
            [partitioning("fractional_odd")]
            [outputtopology("triangle_cw")]
            [outputcontrolpoints(3)]
            [patchconstantfunc("PatchConst")]
            [maxtessfactor(64.0)]
            HullCP hull(InputPatch<HullCP, 3> patch, uint id : SV_OutputControlPointID)
            {
                return patch[id];
            }

            [domain("tri")]
            Varyings domain(TessFactors factors, OutputPatch<HullCP, 3> patch, float3 bary : SV_DomainLocation)
            {
                float3 posOS = bary.x * patch[0].positionOS + bary.y * patch[1].positionOS + bary.z * patch[2].positionOS;
                float2 uv = bary.x * patch[0].uv + bary.y * patch[1].uv + bary.z * patch[2].uv;

                Varyings o;
                o.positionCS = TransformWorldToHClip(TransformObjectToWorld(posOS));
                return o;
            }

            #else

            Varyings vert(Attributes input)
            {
                Varyings o;
                float3 posOS = input.positionOS;
                o.positionCS = TransformWorldToHClip(TransformObjectToWorld(posOS));
                return o;
            }

            #endif

            float4 frag(Varyings input) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }

        // =============================================================
        // PASS 3: DEPTH ONLY
        // =============================================================
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "TerrainDepthOnly" } // unused by HDRP: forward-only shaders go through DepthForwardOnly

            Cull Back
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma target 4.5

            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.high-definition-config/Runtime/ShaderConfig.cs.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Material.hlsl"

            // Distance-adaptive tessellation factor
            float CalcTessellationFactor(float3 positionWS)
            {
                // HDRP often uses camera-relative rendering for "world space" positions.
                // For world-anchored texturing / distances we must operate in absolute WS,
                // otherwise textures appear to "swim" as the camera moves.
                float3 absPosWS = GetAbsolutePositionWS(positionWS);
                float dist = distance(absPosWS, _WorldSpaceCameraPos);
                float f = 1.0 - saturate((dist - _TessellationFadeStart) /
                    max(_TessellationFadeEnd - _TessellationFadeStart, 0.01));
                return max(f * _TessellationFactor, 1.0);
            }

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            #ifdef _TESSELLATION_ON

            struct HullCP
            {
                float3 positionOS : INTERNALTESSPOS;
                float2 uv : TEXCOORD0;
            };

            struct TessFactors
            {
                float edge[3] : SV_TessFactor;
                float inside : SV_InsideTessFactor;
            };

            HullCP vert(Attributes input)
            {
                HullCP o;
                o.positionOS = input.positionOS;
                o.uv = input.uv;
                return o;
            }

            TessFactors PatchConst(InputPatch<HullCP, 3> patch)
            {
                TessFactors f;
                float3 p0 = TransformObjectToWorld(patch[0].positionOS);
                float3 p1 = TransformObjectToWorld(patch[1].positionOS);
                float3 p2 = TransformObjectToWorld(patch[2].positionOS);
                f.edge[0] = CalcTessellationFactor((p1 + p2) * 0.5);
                f.edge[1] = CalcTessellationFactor((p2 + p0) * 0.5);
                f.edge[2] = CalcTessellationFactor((p0 + p1) * 0.5);
                f.inside = (f.edge[0] + f.edge[1] + f.edge[2]) / 3.0;
                return f;
            }

            [domain("tri")]
            [partitioning("fractional_odd")]
            [outputtopology("triangle_cw")]
            [outputcontrolpoints(3)]
            [patchconstantfunc("PatchConst")]
            [maxtessfactor(64.0)]
            HullCP hull(InputPatch<HullCP, 3> patch, uint id : SV_OutputControlPointID)
            {
                return patch[id];
            }

            [domain("tri")]
            Varyings domain(TessFactors factors, OutputPatch<HullCP, 3> patch, float3 bary : SV_DomainLocation)
            {
                float3 posOS = bary.x * patch[0].positionOS + bary.y * patch[1].positionOS + bary.z * patch[2].positionOS;
                float2 uv = bary.x * patch[0].uv + bary.y * patch[1].uv + bary.z * patch[2].uv;

                Varyings o;
                o.positionCS = TransformWorldToHClip(TransformObjectToWorld(posOS));
                return o;
            }

            #else

            Varyings vert(Attributes input)
            {
                Varyings o;
                float3 posOS = input.positionOS;
                o.positionCS = TransformWorldToHClip(TransformObjectToWorld(posOS));
                return o;
            }

            #endif

            float4 frag(Varyings input) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }

        // =============================================================
        // PASS 4: DEPTH NORMAL ONLY (NEW — #1)
        // Enables SSAO, SSR, and contact shadows by writing displaced
        // normals to HDRP's normal buffer during the prepass.
        // =============================================================
        Pass
        {
            Name "DepthForwardOnly"
            Tags { "LightMode" = "DepthForwardOnly" }

            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5

            #pragma vertex vert
            #pragma fragment frag

            #define SHADERPASS SHADERPASS_DEPTHNORMALS_ONLY
            #define SHADEROPTIONS_SHADOW_ALGORITHM SHADOW_ALGORITHM_CLASSIC
            #define PUNCTUAL_SHADOW_MEDIUM
            #define DIRECTIONAL_SHADOW_MEDIUM
            #define AREA_SHADOW_MEDIUM
            #include "Packages/com.unity.render-pipelines.high-definition-config/Runtime/ShaderConfig.cs.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Material.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Lighting/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Lighting/LightLoop/LightLoopDef.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Lit/Lit.hlsl"

            // Distance-adaptive tessellation factor
            float CalcTessellationFactor(float3 positionWS)
            {
                // HDRP often uses camera-relative rendering for "world space" positions.
                // For world-anchored texturing / distances we must operate in absolute WS,
                // otherwise textures appear to "swim" as the camera moves.
                float3 absPosWS = GetAbsolutePositionWS(positionWS);
                float dist = distance(absPosWS, _WorldSpaceCameraPos);
                float f = 1.0 - saturate((dist - _TessellationFadeStart) /
                    max(_TessellationFadeEnd - _TessellationFadeStart, 0.01));
                return max(f * _TessellationFactor, 1.0);
            }

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
            };

            #ifdef _TESSELLATION_ON

            struct HullCP
            {
                float3 positionOS : INTERNALTESSPOS;
                float2 uv : TEXCOORD0;
                float3 normalOS : NORMAL;
            };

            struct TessFactors
            {
                float edge[3] : SV_TessFactor;
                float inside : SV_InsideTessFactor;
            };

            HullCP vert(Attributes input)
            {
                HullCP o;
                o.positionOS = input.positionOS;
                o.uv = input.uv;
                o.normalOS = input.normalOS;
                return o;
            }

            TessFactors PatchConst(InputPatch<HullCP, 3> patch)
            {
                TessFactors f;
                float3 p0 = TransformObjectToWorld(patch[0].positionOS);
                float3 p1 = TransformObjectToWorld(patch[1].positionOS);
                float3 p2 = TransformObjectToWorld(patch[2].positionOS);
                f.edge[0] = CalcTessellationFactor((p1 + p2) * 0.5);
                f.edge[1] = CalcTessellationFactor((p2 + p0) * 0.5);
                f.edge[2] = CalcTessellationFactor((p0 + p1) * 0.5);
                f.inside = (f.edge[0] + f.edge[1] + f.edge[2]) / 3.0;
                return f;
            }

            [domain("tri")]
            [partitioning("fractional_odd")]
            [outputtopology("triangle_cw")]
            [outputcontrolpoints(3)]
            [patchconstantfunc("PatchConst")]
            [maxtessfactor(64.0)]
            HullCP hull(InputPatch<HullCP, 3> patch, uint id : SV_OutputControlPointID)
            {
                return patch[id];
            }

            [domain("tri")]
            Varyings domain(TessFactors factors, OutputPatch<HullCP, 3> patch, float3 bary : SV_DomainLocation)
            {
                float3 posOS = bary.x * patch[0].positionOS + bary.y * patch[1].positionOS + bary.z * patch[2].positionOS;
                float2 uv = bary.x * patch[0].uv + bary.y * patch[1].uv + bary.z * patch[2].uv;
                float3 normalOS = normalize(
                    bary.x * patch[0].normalOS + bary.y * patch[1].normalOS + bary.z * patch[2].normalOS);

                Varyings o;
                float3 worldPos = TransformObjectToWorld(posOS);
                o.positionCS = TransformWorldToHClip(worldPos);
                o.normalWS = TransformObjectToWorldNormal(normalOS);
                o.positionWS = worldPos;
                o.uv = uv;
                return o;
            }

            #else

            Varyings vert(Attributes input)
            {
                Varyings o;
                float3 posOS = input.positionOS;
                float3 worldPos = TransformObjectToWorld(posOS);
                o.positionCS = TransformWorldToHClip(worldPos);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.positionWS = worldPos;
                o.uv = input.uv;
                return o;
            }

            #endif

            // Write combined mesh + biome normal to the HDRP normal buffer for screen-space effects
            float4 frag(Varyings input) : SV_Target0
            {
                float2 uv = input.uv;
                float3 worldPos = GetAbsolutePositionWS(input.positionWS);
                float camDist = distance(_WorldSpaceCameraPos, worldPos);

                // Exact mesh normal for the rendered stepped terrain
                float3 meshNormal = normalize(input.normalWS);
                float3 triWeights = TriplanarWeights(meshNormal);

                // Look up biome slice and index from the biome index map
                float4 centerSample = SAMPLE_TEXTURE2D_LOD(_BiomeIndexMap, sampler_BiomeIndexMap, uv, 0);
                float centerSlice = round(centerSample.r);
                int centerBiome = (int)(centerSample.g + 0.5);
                centerBiome = clamp(centerBiome, 0, 63);

                // Per-biome tiling
                float4 biomeParams = _BiomeParams[centerBiome];
                float biomeTiling = max(biomeParams.x, 0.01);
                float effectiveTiling = _TriTiling * biomeTiling;
                float2 groundDx = ddx(worldPos.xz) * effectiveTiling, groundDy = ddy(worldPos.xz) * effectiveTiling;

                // Sample biome normal (same path as ForwardOnly)
                float3 biomeNormal = SampleBiomeNormal(
                    TEXTURE2D_ARRAY_ARGS(_BiomeNormalArray, sampler_BiomeNormalArray),
                    worldPos, meshNormal, triWeights, centerSlice, effectiveTiling, camDist, uv);

                // Blend mesh-authored macro normal with biome micro normal.
                // Use biome normal as primary, falling back to mesh normal where
                // biome normal strength is zero.
                float3 finalNormal = normalize(biomeNormal);

                // Unpack smoothness from mask for perceptual roughness
                float4 maskSample = SampleBiomeTexture(
                    TEXTURE2D_ARRAY_ARGS(_BiomeMaskArray, sampler_BiomeMaskArray),
                    worldPos, triWeights, centerSlice, effectiveTiling, camDist, uv);
                float smoothness = saturate(maskSample.a * _SmoothnessMultiplier);
                float perceptualRoughness = 1.0 - smoothness;

                // Style profile: same normal strength, distance fade and roughness as ForwardOnly.
                if (_CampaignStyleEnabled > 0.5)
                {
                    float2 styleDetail = CampaignDetailStrength(centerBiome, saturate(centerSample.b), camDist);
                    [branch] if (_UseTriplanar < 0.5 && centerSample.b < 0.5 && biomeParams.w < 0.5)
                    {
                        ScatterGround(uv, float2(_MapWidth, _MapHeight));
                        finalNormal = GroundNormal(UnpackNormal(SampleGround(TEXTURE2D_ARRAY_ARGS(_BiomeNormalArray, sampler_BiomeNormalArray),
                            worldPos.xz * effectiveTiling, centerSlice, groundDx, groundDy)).xy, meshNormal);
                    }
                    finalNormal = normalize(lerp(meshNormal, finalNormal, styleDetail.y));
                    perceptualRoughness = 1.0 - saturate(_CampaignGroundDetail.z);
                }

                NormalData normalData;
                normalData.normalWS = finalNormal;
                normalData.perceptualRoughness = perceptualRoughness;
                float4 normalBuffer;
                EncodeIntoNormalBuffer(normalData, normalBuffer);
                return normalBuffer;
            }
            ENDHLSL
        }

        // No MotionVectors pass: HDRP would then leave the land out of DepthForwardOnly, and the normals of
        // whatever stood there in earlier frames would stay in the normal buffer and show in the contact shading.
    }

    FallBack "Hidden/InternalErrorShader"
    CustomEditor "BiomeTerrainHDRPShaderGUI"
}
