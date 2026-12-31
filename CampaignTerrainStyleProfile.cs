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
    SingleVariant,
    [Tooltip("Single variant substrate plus world-space blending of primary, secondary and detail ground materials.")]
    ContinuousBlend
}

/// <summary>
/// Slices of the campaign ground material arrays, in the order the editor array builder writes them.
/// BiomeBase uses the biome's own surface texture and is the fallback whenever a slice is missing.
/// </summary>
public enum CampaignGroundMaterial
{
    BiomeBase = -1,
    DryGrass = 0,
    ExposedBrownSoil = 1,
    MoistSoil = 2,
    ForestFloor = 3,
    Gravel = 4,
    WetSand = 5,
    FrozenEarth = 6,
    RiverMud = 7,
    CliffRock = 8
}

public enum CampaignShoreEnvironment
{
    Tropical,
    Temperate,
    Desert,
    Arctic,
    Marsh,
    River,
    CoastalCliff
}

[Serializable]
public struct CampaignBiomeGroundMaterials
{
    public Biome biome;
    public CampaignGroundMaterial primary;
    public CampaignGroundMaterial secondary;
    public CampaignGroundMaterial detail;
}

[Serializable]
public struct CampaignShoreMaterial
{
    public CampaignShoreEnvironment environment;
    public CampaignGroundMaterial material;
    [Tooltip("Linear multiplier applied to the material color; warms, pales or mutes the bank.")]
    public Color tint;
    [Min(0f), Tooltip("Multiplier on Shoreline Ground width for this environment.")]
    public float widthMultiplier;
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
    public float hillHeightAboveSea = 1.20f;
    public float mountainHeightAboveSea = 1.50f;
    [Range(0f, 2f)] public float hillHeightVariation = 0.40f;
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
    [Min(0f)] public float localElevationStrength = 0.35f;
    [Min(0.1f)] public float surfaceScaleHexes = 0.8f;
    [Min(0f)] public float surfaceElevationStrength = 0.055f;
    [Header("Terrain quality")]
    public VegetationQualityLevel terrainQuality = VegetationQualityLevel.High;
    public VegetationQualityLevel ActiveTerrainQuality => VegetationQualitySettings.GetLevel(terrainQuality);
    [Tooltip("Subdivision counts in High, Medium, Low order.")]
    public Vector3Int flatlandDetail = new(4,2,1), plainsDetail = new(4,2,1), hillDetail = new(6,4,2),
        highlandDetail = new(6,4,2), foothillDetail = new(6,4,2), mountainDetail = new(10,6,3),
        coastDetail = new(8,4,2), riverDetail = new(8,4,2), oceanDetail = new(2,1,1),
        cliffHorizontalDetail = new(8,4,2), cliffVerticalDetail = new(6,4,2);
    [Min(1)] public float mediumReliefDistance = 18f;
    [Tooltip("Distance multipliers for Low, Medium, High and Ultra.")]
    public Vector4 qualityLodDistances = new(0.55f,0.8f,1f,1.45f);
    public Vector4 qualityMaterialDistances = new(0.6f,0.8f,1f,1.35f);
    public static int Subdivision(Vector3Int settings,int lod) => Mathf.Clamp(settings[Mathf.Clamp(lod,0,2)],1,12);
    [Header("Geology and relief")]
    [Min(0f), Tooltip("Distance in hex radii to simplify interior mountain and cliff geometry. Zero disables this LOD.")]
    public float distantReliefDistance = 36f;
    [Min(0f)] public float foothillHeight = 2.5f;
    [Min(0f)] public float summitLow = 3.3f, summitHigh = 4.5f;
    [Range(0.5f, 3f), Tooltip("Rendered height of mountains above the surrounding ground, relative to their original design.")]
    public float mountainProminence = 1.485f;
    [Tooltip("Smallest and largest ordinary summit relief before Mountain Prominence, in world units. 1.6 renders as 2.38 at 1.485.")]
    public Vector2 summitReliefRange = new Vector2(0.7f, 1.6f);
    [Range(0f, 1f), Tooltip("Extra relief of cold alpine summits before Mountain Prominence.")]
    public float alpineSummitBonus = 0.32f;
    [Range(0f, 1f)] public float fractureStrength = 0.14f;
    [Range(0f, 1f)] public float ridgeWarp = 0.16f;
    [Range(0f, 1f)] public float summitProminenceInfluence = 0.68f;
    [Range(0f, 1f)] public float sandstoneTerracing = 0.5f;
    [Range(0f, 1f)] public float tropicalShoulder = 0.28f;
    [Range(0f, 1f)] public float volcanicConicity = 0.48f;
    [Range(0f, 1f)] public float alpineRidgeStrength = 0.45f;
    [Range(0f, 0.03f)] public float edgeDrift = 0.016f;
    [Range(0f, 0.09f)] public float cliffDrift = 0.058f;
    [Range(0f, 0.12f)] public float beachDrift = 0.085f;
    [Range(0f, 0.15f)] public float rockyBeachDrift = 0.125f;
    [Range(0f, 0.3f)] public float cloudShade = 0.06f;
    [Range(0f, 1f)] public float valleyShade = 0.18f;
    [Header("Regional elevation")]
    [Min(0f)] public float regionalLowlandHeight = 0.25f;
    [Min(0f)] public float regionalPlainsHeight = 0.65f;
    [Min(0f)] public float regionalUplandHeight = 1.25f;
    [Min(0f)] public float regionalHighlandHeight = 2.1f;
    [Min(0f)] public float regionalPlateauHeight = 3.1f;
    [Range(0f, 1f)] public float regionalGeographyStrength = 0.65f;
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
    [Range(0f, 1f)] public float shorelineGroundWidth = 0.35f;
    [Range(0f, 1f)] public float shorelineGroundStrength = 0.75f;
    public Color shorelineGroundColor = new Color(0.69f, 0.62f, 0.46f, 1f);
    [Range(0f, 1f), Tooltip("Variation of beach width along the coast.")]
    public float shorelineWidthVariation = 0.6f;
    [Range(0f, 0.5f), Tooltip("How far wet sand continues beneath the water, as a fraction of the beach width.")]
    public float shorelineUnderwaterExtent = 0.2f;
    [Range(0f, 1f), Tooltip("Darkening of sand right at the waterline.")]
    public float shorelineWetDarkening = 0.3f;
    [Tooltip("Material per shoreline environment. Missing environments use the built-in defaults.")]
    public List<CampaignShoreMaterial> shoreMaterials = new List<CampaignShoreMaterial>();

    [Header("Hill Shape")]
    public bool enableHillCrown = true;
    [Min(0f)] public float hillCrownHeight = 0.20f;
    [Min(0.1f)] public float hillCrownSharpness = 1.00f;
    [Min(1f)] public float hillHeightVariationWorldScale = 24f;
    [Range(0f, 1f)] public float hillHeightVariationSecondaryStrength = 0.05f;
    [Min(1f)] public float hillHeightVariationSecondaryScale = 8f;
    [Range(0f, 1f)]
    [Tooltip("Share of a Hill tile's height taken from its own relief instead of the broad regional signal. " +
             "Low values make neighboring hills form one coherent upland.")]
    public float hillLocalReliefInfluence = 0.25f;
    [Range(0f, 1f)] public float surfaceUndulationStrength = 0.32f;
    [Range(0f, 1f)] public float surfaceUndulationSecondaryStrength = 0.06f;

    [Header("Hill Exposed Rock")]
    public bool enableHillRockPatches;
    [Range(0f, 1f)] public float hillRockCoverage = 0.18f;
    [Range(0f, 1f)] public float hillRockBlend = 0.40f;
    [Range(0f, 1f)] public float hillRockNormal = 0.35f;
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

    [Header("Ground Material Arrays")]
    [Tooltip("Built by Tools > Campaign Terrain > Build Ground Material Arrays from Terrain_Materials_PBR_Pack.")]
    public Texture2DArray groundAlbedoArray;
    public Texture2DArray groundNormalArray;
    [Tooltip("R metallic, G AO, B height, A smoothness.")]
    public Texture2DArray groundMaskArray;
    [HideInInspector] public int groundAvailableMask = 0x1ff;

    [Header("Continuous Ground Blending")]
    [Tooltip("Per-biome primary, secondary and detail ground. Biomes without an entry use built-in defaults.")]
    public List<CampaignBiomeGroundMaterials> biomeGroundMaterials = new List<CampaignBiomeGroundMaterials>();
    [Range(5f, 15f), Tooltip("Large-scale variation, in hexes.")]
    public float groundLargeScaleHexes = 9f;
    [Range(0.3f, 2f), Tooltip("Medium-scale patches, in hexes.")]
    public float groundMediumScaleHexes = 0.9f;
    [Range(0.02f, 0.15f), Tooltip("Small-scale detail, in hexes.")]
    public float groundSmallScaleHexes = 0.06f;
    [Range(0f, 1f)] public float groundBlendStrength = 0.7f;
    [Range(0.02f, 1f), Tooltip("Width of transitions between ground materials.")]
    public float groundTransitionSoftness = 0.25f;
    [Range(0f, 1f), Tooltip("Use material height maps to sharpen transitions into natural, height-driven edges.")]
    public float groundHeightBlendContrast = 0.5f;
    [Range(0f, 1f), Tooltip("How far ground materials are pulled toward the biome color. 0 keeps the raw material color.")]
    public float groundMaterialColorInfluence = 0.45f;
    [Min(0.05f), Tooltip("World size of one ground texture repeat, in hexes.")]
    public float groundTextureSizeHexes = 0.55f;
    [Range(0f, 2f)] public float groundNormalStrength = 0.6f;
    [Range(0f, 1f), Tooltip("Darkens the low spots of ground textures.")]
    public float groundCreviceDarkening = 0.5f;
    [Tooltip("Shifts ground textures from patch to patch so their repeats do not show as a grid.")]
    public bool hideGroundRepeats = true;

    [Header("Environmental Control Map")]
    [Range(2, 8), Tooltip("Control texels per hex. R moisture, G forest, B exposed earth, A rock.")]
    public int environmentTexelsPerHex = 4;
    [Range(0f, 0.5f), Tooltip("Darkening of forest floors beneath tree cover.")]
    public float forestFloorDarkening = 0.2f;
    [Range(0f, 0.3f)] public float moistureDarkening = 0.08f;
    [Range(0f, 1f)] public float exposedEarthStrength = 0.5f;
    [Range(0f, 1f)] public float rockExposureStrength = 0.55f;

    [Header("Gameplay Cliffs")]
    [Min(0f), Tooltip("Smallest rendered height of a gameplay cliff, in world units.")]
    public float cliffMinimumVisualDrop = 2.2f;
    [Range(0f, 0.5f), Tooltip("Fraction of an edge over which an isolated cliff ramps down into an accessible slope.")]
    public float cliffEndRampFraction = 0.3f;
    [Range(0f, 0.3f), Tooltip("Height of the irregular rocky lip along the top of a cliff.")]
    public float cliffLipHeight = 0.07f;
    [Range(0f, 2f), Tooltip("Average height of the rock outcrops along the top of a cliff, in world units. They mark the edge when it is seen from behind. Zero disables them.")]
    public float cliffOutcropHeight = 0.7f;
    [Range(0.05f, 0.45f), Tooltip("Depth of the outcrops behind the cliff edge, as a fraction of the hex radius.")]
    public float cliffOutcropWidth = 0.3f;
    [Range(0f, 3f), Tooltip("Average number of loose boulders along one cliff edge, on top and again at its foot. Skipped in the far distance.")]
    public float cliffBoulders = 1.3f;
    [Range(0f, 0.3f), Tooltip("Depth of recesses in a cliff face, as a fraction of the hex radius.")]
    public float cliffRecessDepth = 0.09f;
    [Range(0f, 0.4f), Tooltip("Scree slope at the cliff base, as a fraction of the drop.")]
    public float cliffTalusFraction = 0.12f;
    [Range(2, 8)] public int cliffFaceRows = 4;
    [Min(0.05f), Tooltip("World size of one cliff rock texture repeat, in hexes.")]
    public float cliffTextureSizeHexes = 0.45f;
    public Color gameplayCliffColor = new Color(0.47f, 0.43f, 0.38f, 1f);
    [Range(0f, 1f), Tooltip("Ambient occlusion at cliff bases and in recesses.")]
    public float cliffBaseOcclusion = 0.4f;

    [Header("Mountain Formation")]
    [Tooltip("Starting weights before the surrounding geography adjusts them: primary summit, secondary summit, twin summit, connecting ridge, broad massif, shoulder, exceptional peak.")]
    public float[] mountainRoleWeights = { 0.15f, 0.15f, 0.10f, 0.25f, 0.10f, 0.20f, 0.05f };
    [Range(0f, 1f), Tooltip("0 = straight faces, 1 = concave faces that sharpen toward pointed crests.")]
    public float mountainFaceSharpness = 0.45f;
    [Range(0f, 1f), Tooltip("How differently the two faces of a ridge fall away.")]
    public float mountainFaceAsymmetry = 0.7f;
    [Range(0f, 1.5f), Tooltip("Width of the rocky spurs that run down open faces. 0 removes them.")]
    public float mountainSpurStrength = 1f;
    [Range(0f, 0.4f), Tooltip("Depth of erosion channels, as a share of the local ridge height.")]
    public float mountainErosionStrength = 0.13f;
    [Range(0.1f, 0.8f), Tooltip("Distance over which a range eases into the surrounding ground, in hex radii.")]
    public float mountainFoothillBlend = 0.46f;
    [Range(0f, 0.6f), Tooltip("Offset of the main summit from the tile center, as a fraction of the hex radius.")]
    public float mountainSummitOffset = 0.12f;
    [Range(0f, 1f), Tooltip("Height of the irregular secondary peak relative to the summit.")]
    public float mountainSecondaryPeakStrength = 0.15f;
    [Range(0f, 1f), Tooltip("Ridge arm strength toward connected mountain neighbors.")]
    public float mountainRidgeContinuity = 0.8f;
    [Min(0f), Tooltip("Height of foothills rising from adjacent lowland and hill tiles, in world units.")]
    public float mountainFoothillHeight = 0.38f;
    [Range(0.25f, 0.35f), Tooltip("Lower share of mountain surfaces that blends into surrounding ground.")]
    public float mountainFoundationFraction = 0.3f;
    [Range(0f, 1f), Tooltip("Additional exposed rock with elevation on mountains.")]
    public float mountainElevationRockExposure = 0.55f;
    [Range(0f, 1f), Tooltip("Normalized mountain height where permanent snow starts in temperate climates.")]
    public float mountainSnowLine = 0.68f;
    [Range(0.01f, 0.3f)] public float mountainSnowSoftness = 0.08f;

    [Header("Forest and contact shading")]
    [Range(0f, 0.3f)] public float leafTintVariation = 0.09f;
    [Range(0f, 0.5f)] public float vegetationContactStrength = 0.17f;

    [Header("Atmosphere")]
    public Color atmosphereColor = new Color(0.72f, 0.79f, 0.88f, 1f);
    [Min(0f), Tooltip("Haze distances count from the ground below the camera toward the horizon, so zooming out does not add haze.")]
    public float atmosphereStartHexes = 30f;
    [Min(0f)] public float atmosphereEndHexes = 140f;
    [Range(0f, 0.6f)] public float atmosphereStrength = 0.18f;
    [Range(0f, 1f)] public float distantDesaturation = 0.2f;
    [Range(0f, 1f), Tooltip("Extra directional shading from macro terrain shape on hills and mountains.")]
    public float reliefShadingStrength = 0.3f;

    [Header("Hex Geometry")]
    [Range(0.90f, 1f)] public float hexTopScale = 1.00f;
    [Range(0f, 0.15f)] public float bevelWidth = 0.035f;
    [Min(0f)] public float bevelDrop = 0.025f;
    [Range(0f, 0.95f)]
    [Tooltip("For inland land tiles, the fraction of the top radius that stays level before a smooth edge transition begins.")]
    public float softTerraceTransitionStart = 0.45f;
    [Range(1, 4)] public int topSubdivision = 2;
    [Range(2, 8)] public int mountainTopSubdivision = 6;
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
    [Range(0f, 1f)] public float campaignAmbientFloor = 0.29f;
    [Range(0f, 2.5f), Tooltip("Sunlight on the ground. Above 1, slopes facing the sun shine brighter than their texture.")]
    public float campaignDirectionalStrength = 0.60f;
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

    /// <summary>Tallest ordinary summit above its base, after prominence.</summary>
    public float MaximumSummitRelief => Mathf.Max(0.1f, summitReliefRange.y * mountainProminence);

    public MountainShapeSettings MountainShape() => new MountainShapeSettings
    {
        fractureStrength = fractureStrength, ridgeWarp = ridgeWarp, ridgeContinuity = mountainRidgeContinuity,
        secondaryPeakStrength = mountainSecondaryPeakStrength, summitOffset = mountainSummitOffset,
        faceSharpness = mountainFaceSharpness, faceAsymmetry = mountainFaceAsymmetry, spurStrength = mountainSpurStrength,
        erosionStrength = mountainErosionStrength, foothillBlend = mountainFoothillBlend,
        sandstoneTerracing = sandstoneTerracing, tropicalShoulder = tropicalShoulder,
        volcanicConicity = volcanicConicity, alpineRidgeStrength = alpineRidgeStrength, roleWeights = mountainRoleWeights
    };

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

    public bool HasGroundMaterialArrays =>
        groundAlbedoArray != null && groundNormalArray != null && groundMaskArray != null &&
        groundNormalArray.depth == groundAlbedoArray.depth && groundMaskArray.depth == groundAlbedoArray.depth;

    public CampaignBiomeGroundMaterials ResolveGroundMaterials(Biome biome)
    {
        if (biomeGroundMaterials != null)
            for (int i = 0; i < biomeGroundMaterials.Count; i++)
                if (biomeGroundMaterials[i].biome == biome) return biomeGroundMaterials[i];
        return DefaultGroundMaterials(biome);
    }

    public CampaignShoreMaterial ResolveShoreMaterial(CampaignShoreEnvironment environment)
    {
        if (shoreMaterials != null)
            for (int i = 0; i < shoreMaterials.Count; i++)
                if (shoreMaterials[i].environment == environment) return shoreMaterials[i];
        return DefaultShoreMaterial(environment);
    }

    /// <summary>Natural ground layering used when a biome has no explicit entry.</summary>
    public static CampaignBiomeGroundMaterials DefaultGroundMaterials(Biome biome)
    {
        CampaignGroundMaterial p = CampaignGroundMaterial.BiomeBase, s, d;
        switch (biome)
        {
            case Biome.Plains: s = CampaignGroundMaterial.DryGrass; d = CampaignGroundMaterial.ExposedBrownSoil; break;
            case Biome.Savannah: p = CampaignGroundMaterial.DryGrass; s = CampaignGroundMaterial.ExposedBrownSoil; d = CampaignGroundMaterial.BiomeBase; break;
            case Biome.Tropical: s = CampaignGroundMaterial.MoistSoil; d = CampaignGroundMaterial.ForestFloor; break;
            case Biome.Temperate: s = CampaignGroundMaterial.DryGrass; d = CampaignGroundMaterial.ForestFloor; break;
            case Biome.Desert:
            case Biome.MoonDunes:
            case Biome.MartianDunes:
            case Biome.TitanDunes: s = CampaignGroundMaterial.ExposedBrownSoil; d = CampaignGroundMaterial.Gravel; break;
            case Biome.Tundra: s = CampaignGroundMaterial.FrozenEarth; d = CampaignGroundMaterial.Gravel; break;
            case Biome.Arctic:
            case Biome.Glacier:
            case Biome.IcicleField: s = CampaignGroundMaterial.FrozenEarth; d = CampaignGroundMaterial.CliffRock; break;
            case Biome.Swamp: p = CampaignGroundMaterial.MoistSoil; s = CampaignGroundMaterial.RiverMud; d = CampaignGroundMaterial.BiomeBase; break;
            case Biome.Volcanic:
            case Biome.Ashlands:
            case Biome.Scorched: s = CampaignGroundMaterial.Gravel; d = CampaignGroundMaterial.CliffRock; break;
            default: s = CampaignGroundMaterial.BiomeBase; d = CampaignGroundMaterial.BiomeBase; break;
        }
        return new CampaignBiomeGroundMaterials { biome = biome, primary = p, secondary = s, detail = d };
    }

    public static CampaignShoreMaterial DefaultShoreMaterial(CampaignShoreEnvironment environment)
    {
        switch (environment)
        {
            case CampaignShoreEnvironment.Tropical:
                return new CampaignShoreMaterial { environment = environment, material = CampaignGroundMaterial.WetSand, tint = new Color(1.12f, 1.05f, 0.92f, 1f), widthMultiplier = 1.15f };
            case CampaignShoreEnvironment.Desert:
                return new CampaignShoreMaterial { environment = environment, material = CampaignGroundMaterial.WetSand, tint = new Color(1.18f, 1.14f, 1.04f, 1f), widthMultiplier = 1.25f };
            case CampaignShoreEnvironment.Arctic:
                return new CampaignShoreMaterial { environment = environment, material = CampaignGroundMaterial.FrozenEarth, tint = Color.white, widthMultiplier = 0.8f };
            case CampaignShoreEnvironment.Marsh:
                return new CampaignShoreMaterial { environment = environment, material = CampaignGroundMaterial.RiverMud, tint = Color.white, widthMultiplier = 0.9f };
            case CampaignShoreEnvironment.River:
                return new CampaignShoreMaterial { environment = environment, material = CampaignGroundMaterial.RiverMud, tint = new Color(1.05f, 1.02f, 0.97f, 1f), widthMultiplier = 0.45f };
            case CampaignShoreEnvironment.CoastalCliff:
                return new CampaignShoreMaterial { environment = environment, material = CampaignGroundMaterial.CliffRock, tint = Color.white, widthMultiplier = 0.5f };
            default:
                return new CampaignShoreMaterial { environment = environment, material = CampaignGroundMaterial.WetSand, tint = new Color(0.92f, 0.9f, 0.86f, 1f), widthMultiplier = 1f };
        }
    }

    public static CampaignShoreEnvironment ShoreEnvironmentFor(Biome biome)
    {
        switch (biome)
        {
            case Biome.Tropical:
            case Biome.Savannah: return CampaignShoreEnvironment.Tropical;
            case Biome.Desert:
            case Biome.Scorched:
            case Biome.MoonDunes:
            case Biome.MartianDunes:
            case Biome.TitanDunes: return CampaignShoreEnvironment.Desert;
            case Biome.Tundra:
            case Biome.Arctic:
            case Biome.Glacier:
            case Biome.IcicleField: return CampaignShoreEnvironment.Arctic;
            case Biome.Swamp: return CampaignShoreEnvironment.Marsh;
            default: return CampaignShoreEnvironment.Temperate;
        }
    }

    private void OnValidate()
    {
        detailRatioMax = Mathf.Max(detailRatioMax, 1f);
        detailRatioMin = Mathf.Clamp(detailRatioMin, 0f, 1f);
        detailFadeEndHexes = Mathf.Max(detailFadeEndHexes, detailFadeStartHexes + 0.01f);
        riverMaximumDepthBelowBank = Mathf.Max(riverMaximumDepthBelowBank, riverMinimumDepthBelowBank);
        topSubdivision = Mathf.Clamp(topSubdivision, 1, 4);
        mountainTopSubdivision = Mathf.Clamp(mountainTopSubdivision, 2, 8);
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
        atmosphereEndHexes = Mathf.Max(atmosphereEndHexes, atmosphereStartHexes + 0.01f);
        environmentTexelsPerHex = Mathf.Clamp(environmentTexelsPerHex, 2, 8);
        cliffFaceRows = Mathf.Clamp(cliffFaceRows, 2, 8);
#if UNITY_EDITOR
        EditedInInspector?.Invoke(this);
#endif
    }
}
