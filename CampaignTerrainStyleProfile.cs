using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>How a tile picks one texture variant from its surface family.</summary>
public enum CampaignSurfaceVariantMode
{
    [Tooltip("Legacy behavior: every tile hashes its own variant.")]
    PerTile,
    [Tooltip("One variant per stable region (mountain range, then continent).")]
    PerRegion,
    [Tooltip("Every tile of a surface family uses the same variant.")]
    SingleVariant
}

/// <summary>
/// Setting groups for which HexMapChunkManager's own serialized values win over the
/// active profile. Nothing is overridden unless a flag is set explicitly.
/// </summary>
[Flags]
public enum CampaignTerrainStyleOverride
{
    None = 0,
    ElevationHeights = 1 << 0,
    HillShape = 1 << 1,
    HexGeometry = 1 << 2,
    CampaignLighting = 1 << 3,
    SeasonalResponse = 1 << 4,
    ModularMountains = 1 << 5
}

[Serializable]
public struct CampaignBiomeColor
{
    public Biome biome;
    [Tooltip("Dominant ground color of this biome. Authored in sRGB like any inspector color.")]
    public Color baseColor;
    [Tooltip("When off, Mountain tiles of this biome blend the profile's mountain rock color with the base color.")]
    public bool overrideMountainColor;
    public Color mountainColor;
}

/// <summary>
/// Presentation-only description of the campaign terrain look: color-first materials,
/// softened tier heights, hill shape and exposed-rock patches, optional adjacency-based
/// mountain visuals, hex geometry and lighting. It never changes simulation elevation, terrain
/// classification, movement or combat data.
///
/// Precedence while a profile is active on HexMapChunkManager:
///   1. Manager groups listed in its "Manager Overrides" mask.
///   2. This profile.
/// With no applicable profile the manager's legacy settings are used unchanged.
/// </summary>
[CreateAssetMenu(menuName = "Terrain/Campaign Terrain Style Profile", fileName = "CampaignTerrainStyleProfile")]
public class CampaignTerrainStyleProfile : ScriptableObject
{
    [Header("Campaign Terrain Style")]
    [Tooltip("Planet bodies this profile is applied to. Any other planet keeps the legacy terrain look.")]
    public List<PlanetType> planetTypes = new List<PlanetType> { PlanetType.Earth };

    [Header("Biome Colors")]
    [Tooltip("Base color per biome. Biomes without an entry use BiomeVisualData.campaignBaseColor when enabled, " +
             "otherwise the average color of their own texture.")]
    public List<CampaignBiomeColor> biomeColors = new List<CampaignBiomeColor>();
    [Tooltip("Rock color for Mountain tiles and the steep-slope rock overlay.")]
    public Color mountainRockColor = new Color(0.56f, 0.53f, 0.48f, 1f);
    [Range(0f, 1f)]
    [Tooltip("How much of the biome base color shows through on Mountain tiles.")]
    public float mountainBiomeColorInfluence = 0.30f;
    [Tooltip("Color of elevation walls between tiers.")]
    public Color cliffRockColor = new Color(0.50f, 0.46f, 0.40f, 1f);
    [Range(0f, 1f)]
    [Tooltip("How much of the owning tile's base color shows through on elevation walls.")]
    public float cliffBiomeColorInfluence = 0.35f;

    [Header("Ground Texture Detail")]
    [Range(0f, 1f)]
    [Tooltip("0 = solid biome color, 1 = full texture variation around the biome color.")]
    public float groundTextureContribution = 0.20f;
    [Range(0f, 1f)]
    [Tooltip("0 = mesh normals only, 1 = full normal-map detail.")]
    public float groundNormalContribution = 0.20f;
    [Range(0f, 1f)] public float mountainTextureContribution = 0.40f;
    [Range(0f, 1f)] public float mountainNormalContribution = 0.50f;
    [Range(0f, 1f)]
    [Tooltip("Lower bound of texture color divided by its average color.")]
    public float detailRatioMin = 0.5f;
    [Range(1f, 3f)]
    [Tooltip("Upper bound of texture color divided by its average color.")]
    public float detailRatioMax = 1.5f;
    [Range(0f, 1f)] public float groundSmoothness = 0.15f;
    [Range(0f, 1f)] public float groundMetallic = 0f;
    [Range(0f, 0.25f)] public float seasonalColorStrength = 0.04f;
    [Range(0f, 0.10f)] public float maximumWetnessDarkening = 0.04f;
    [Min(0f)]
    [Tooltip("Camera distance, in hex radii, up to which texture and normal detail keep their full contribution.")]
    public float detailFadeStartHexes = 14f;
    [Min(0f)]
    [Tooltip("Camera distance, in hex radii, beyond which only the far multiplier of the detail remains.")]
    public float detailFadeEndHexes = 45f;
    [Range(0f, 1f)]
    [Tooltip("Share of texture and normal detail kept at distant zoom.")]
    public float farDetailMultiplier = 0.15f;

    [Header("Elevation Heights")]
    public float flatHeightAboveSea = 0.45f;
    public float hillHeightAboveSea = 1.75f;
    public float mountainHeightAboveSea = 2.50f;
    [Range(0f, 2f)] public float hillHeightVariation = 0.45f;
    [Range(0f, 3f)] public float mountainHeightVariation = 0.90f;
    [Min(0.1f)] public float minimumFlatToHillStep = 0.60f;
    [Min(0.1f)] public float minimumHillToMountainStep = 0.60f;
    [Min(0f)]
    [Tooltip("Additional broad land elevation, in world units. Zero retains the original tier-based terrain.")]
    public float regionalLandRelief;
    [Min(1f)]
    [Tooltip("Scale of regional land elevation in hex radii.")]
    public float regionalLandReliefScaleHexes = 4f;
    [Min(0f)]
    [Tooltip("Largest difference between land centers that can share a sloping corner. Larger differences retain tier cliffs.")]
    public float smoothLandTransitionLimit = 3.5f;
    [Min(0f)]
    [Tooltip("Depth of lake surfaces, and of rivers at their source, below flat ground. Keep above the bevel drop so water never overtops its bank.")]
    public float riverMinimumDepthBelowBank = 0.18f;
    [Min(0f)]
    [Tooltip("Depth of river surfaces below flat ground where they reach the sea.")]
    public float riverMaximumDepthBelowBank = 0.30f;

    [Header("Geographical Elevation")]
    public bool enableGeographicalElevation;
    [Min(1f)] public float continentalScaleHexes = 36f;
    [Min(0f)] public float continentalElevationStrength = 2f;
    [Min(1f)] public float regionalScaleHexes = 12f;
    [Min(0f)] public float regionalElevationStrength = 1.2f;
    [Min(1f)] public float localScaleHexes = 3f;
    [Min(0f)] public float localElevationStrength = 0.45f;
    [Min(0.1f)] public float surfaceScaleHexes = 0.8f;
    [Min(0f)] public float surfaceElevationStrength = 0.10f;
    [Min(0f)] public float generatedElevationInfluence = 1.2f;
    [Min(0f)] public float inlandWaterElevationRange = 2.5f;
    [Tooltip("Relief retained one, two, three and four tiles from coastal water.")]
    public Vector4 coastalReliefFalloff = new Vector4(0.15f, 0.4f, 0.7f, 0.9f);
    [Tooltip("Relief retained one, two, three and four tiles from a river.")]
    public Vector4 riverReliefFalloff = new Vector4(0.2f, 0.55f, 0.85f, 1f);
    [Tooltip("Relief retained one, two, three and four tiles from a lake.")]
    public Vector4 lakeReliefFalloff = new Vector4(0.2f, 0.55f, 0.85f, 1f);
    [Min(0f)] public float riverBankHeight = 0.35f;
    [Min(0f)] public float lakeBankHeight = 0.3f;
    [Range(0f, 1f)] public float rockyCoastStrength = 0.15f;
    [Header("Shoreline Ground")]
    [Tooltip("Width of sandy or silty land along water, in hex radii.")]
    [Range(0f, 1f)] public float shorelineGroundWidth = 0.3f;
    [Range(0f, 1f)] public float shorelineGroundStrength = 0.75f;
    public Color shorelineGroundColor = new Color(0.69f, 0.62f, 0.46f, 1f);

    [Header("Hill Shape")]
    public bool enableHillCrown = true;
    [Min(0f)] public float hillCrownHeight = 0.45f;
    [Min(0.1f)] public float hillCrownSharpness = 1.25f;
    [Min(1f)] public float hillHeightVariationWorldScale = 24f;
    [Range(0f, 1f)] public float hillHeightVariationSecondaryStrength = 0.05f;
    [Min(1f)] public float hillHeightVariationSecondaryScale = 8f;
    [Range(0f, 1f)]
    [Tooltip("Share of a Hill tile's height taken from its own relief instead of the broad regional signal. " +
             "Low values make neighboring hills form one coherent upland.")]
    public float hillLocalReliefInfluence = 0.20f;
    [Range(0f, 1f)] public float surfaceUndulationStrength = 0.32f;
    [Range(0f, 1f)] public float surfaceUndulationSecondaryStrength = 0.06f;

    [Header("Hill Exposed Rock")]
    public bool enableHillRockPatches;
    [Range(0f, 1f)] public float hillRockCoverage = 0.38f;
    [Range(0f, 1f)] public float hillRockBlend = 0.60f;
    [Range(0f, 1f)] public float hillRockNormal = 0.55f;
    [Min(0.1f)] public float hillRockPatchScale = 10f;
    [Range(0f, 1f)] public float hillRockNoise = 0.55f;
    [Range(0f, 1f)] public float hillRockSlope = 0.16f;
    [Range(0.01f, 1f)] public float hillRockSoftness = 0.22f;
    public int hillRockSeed = 2718;

    [Header("Surface Variation")]
    public CampaignSurfaceVariantMode groundVariantMode = CampaignSurfaceVariantMode.SingleVariant;
    public CampaignSurfaceVariantMode mountainVariantMode = CampaignSurfaceVariantMode.SingleVariant;
    [Min(0)]
    [Tooltip("Variant used by Single Variant mode. Clamped to the variants each surface family actually has.")]
    public int singleVariantIndex = 0;
    [Min(0)]
    [Tooltip("Rock texture variant used for every cliff and mountain rock overlay.")]
    public int rockVariantIndex = 0;

    [Header("Hex Geometry")]
    [Range(0.90f, 1f)] public float hexTopScale = 1.00f;
    [Range(0f, 0.15f)] public float bevelWidth = 0.06f;
    [Min(0f)] public float bevelDrop = 0.05f;
    [Range(0f, 0.95f)]
    [Tooltip("For inland land tiles, the fraction of the top radius that stays level before a smooth edge transition begins.")]
    public float softTerraceTransitionStart = 0.68f;
    [Range(1, 4)] public int topSubdivision = 2;
    [Range(2, 4)] public int mountainTopSubdivision = 3;
    [Tooltip("Shade tile tops continuously across same-tier neighbors. Bevels and elevation walls keep their own hard normals.")]
    public bool smoothTopNormals = true;

    [Header("Modular Mountains")]
    [Tooltip("Use authored interlocking mountain prefabs when the assigned database covers each connected mountain region.")]
    public bool enableAdjacencyBasedMountains;
    public MountainModelDatabase mountainModelDatabase;
    [Min(0f)] public float modularMountainFoundationOffset = 0.20f;
    [Min(0f), Tooltip("Open-edge skirt burial as a fraction of the full hex width.")]
    public float openEdgeBurialDepth = 0.03f;
    [Min(0f)] public float interiorSummitVariationStrength = 0.15f;
    [Range(0f, 1f)] public float mountainRockTextureContribution = 0.40f;
    [Range(0f, 1f)] public float mountainNormalMapContribution = 0.50f;
    [Range(0f, 1f)] public float mountainBiomeMaterialBlending = 0.30f;
    public bool dynamicMountainSnow = true;

    [Header("Campaign Lighting")]
    [Range(0f, 1f)] public float campaignAmbientFloor = 0.40f;
    [Range(0f, 1f)] public float campaignDirectionalStrength = 0.60f;
    [Range(0f, 1f)]
    [Tooltip("Terrain AO strength.")]
    public float campaignAOStrength = 0.55f;
    [Tooltip("Ambient tint for upward-facing surfaces.")]
    public Color skyAmbientColor = new Color(0.93f, 0.97f, 1f, 1f);
    [Tooltip("Ambient tint for walls and shaded slopes (warm ground bounce). Darker values deepen cliffs.")]
    public Color groundAmbientColor = new Color(0.66f, 0.58f, 0.50f, 1f);
    [Range(0f, 1f)]
    [Tooltip("Softens the light/shadow terminator so relief reads as rounded volume.")]
    public float wrapLighting = 0.30f;
    [Range(0f, 1f)]
    [Tooltip("Sun highlight on smooth surfaces such as snow, wet ground and ice.")]
    public float specularStrength = 0.35f;
    [Range(0f, 0.4f)]
    [Tooltip("Darkens river channels and low coasts and lifts uplands, relative to flat land.")]
    public float heightShadingStrength = 0.12f;
    [Range(0f, 0.3f)]
    [Tooltip("Large-scale brightness variation that breaks up uniform biome color fields.")]
    public float macroBrightnessVariation = 0.09f;
    [Range(0f, 0.5f)]
    [Tooltip("Large-scale saturation variation that breaks up uniform biome color fields.")]
    public float macroSaturationVariation = 0.12f;
    [Min(1f)]
    [Tooltip("Size of one macro variation cell, in hex radii.")]
    public float macroVariationScaleHexes = 7f;
    [Tooltip("When off, the campaign sun keeps its own color.")]
    public bool overrideSunColor = true;
    [Tooltip("Neutral, slightly warm sunlight used while Override Sun Color is on.")]
    public Color sunColor = new Color(1f, 0.97f, 0.91f, 1f);
    [Range(0f, 1f)]
    [Tooltip("How strongly hills, trees, units and buildings shadow the ground. Requires shadows on the campaign sun.")]
    public float sunShadowStrength = 0.65f;
    [Range(5f, 80f)]
    [Tooltip("The terrain sun is raised to at least this angle above the horizon, so a low or below-horizon scene light never leaves flat ground unlit.")]
    public float minimumSunElevation = 25f;

#if UNITY_EDITOR
    /// <summary>Raised after an inspector edit so a running terrain can re-read the profile.</summary>
    public static event Action<CampaignTerrainStyleProfile> EditedInInspector;
#endif

    public bool AppliesTo(PlanetType planetType)
    {
        return planetTypes != null && planetTypes.Contains(planetType);
    }

    public bool TryGetBiomeColor(Biome biome, out CampaignBiomeColor entry)
    {
        if (biomeColors != null)
        {
            for (int i = 0; i < biomeColors.Count; i++)
            {
                if (biomeColors[i].biome != biome) continue;
                entry = biomeColors[i];
                return true;
            }
        }
        entry = default;
        return false;
    }

    private void OnValidate()
    {
        detailRatioMax = Mathf.Max(detailRatioMax, 1f);
        detailRatioMin = Mathf.Clamp(detailRatioMin, 0f, 1f);
        detailFadeEndHexes = Mathf.Max(detailFadeEndHexes, detailFadeStartHexes + 0.01f);
        riverMaximumDepthBelowBank = Mathf.Max(riverMaximumDepthBelowBank, riverMinimumDepthBelowBank);
        topSubdivision = Mathf.Clamp(topSubdivision, 1, 4);
        mountainTopSubdivision = Mathf.Clamp(mountainTopSubdivision, 2, 4);
        modularMountainFoundationOffset = Mathf.Max(0f, modularMountainFoundationOffset);
        openEdgeBurialDepth = Mathf.Max(0f, openEdgeBurialDepth);
        interiorSummitVariationStrength = Mathf.Max(0f, interiorSummitVariationStrength);
        hillRockCoverage = Mathf.Clamp01(hillRockCoverage);
        hillRockBlend = Mathf.Clamp01(hillRockBlend);
        hillRockNormal = Mathf.Clamp01(hillRockNormal);
        hillRockPatchScale = Mathf.Max(0.1f, hillRockPatchScale);
        hillRockNoise = Mathf.Clamp01(hillRockNoise);
        hillRockSlope = Mathf.Clamp01(hillRockSlope);
        hillRockSoftness = Mathf.Clamp(hillRockSoftness, 0.01f, 1f);
#if UNITY_EDITOR
        EditedInInspector?.Invoke(this);
#endif
    }
}
