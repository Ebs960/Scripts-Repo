using UnityEngine;

[CreateAssetMenu(menuName = "Terrain/Forest Quality Profile", fileName = "Forest Quality Profile")]
public sealed class ForestVisualQualityProfile : ScriptableObject
{
    public bool enabled = true;
    [Min(0f)] public float treeDensityMultiplier = 1f;
    [Range(0, 64)] public int maximumTreesPerTile = 8;
    public bool groundVegetationEnabled = true;
    public Biome[] groundVegetationBiomes =
    {
        Biome.Savannah, Biome.Plains, Biome.Temperate, Biome.Tropical, Biome.Swamp
    };
    [Range(0, 12)] public int groundPlantsPerTileMinimum = 1;
    [Range(0, 12)] public int groundPlantsPerTileMaximum = 3;
    [Range(0.1f, 0.9f)] public float groundVegetationSpreadRadius = 0.78f;
    [Min(0f)] public float groundVegetationOffset = 0.01f;
    [Min(0.01f)] public float minimumGroundPlantScale = 0.55f;
    [Min(0.01f)] public float maximumGroundPlantScale = 0.9f;
    public Color groundVegetationTint = new Color(0.27f, 0.38f, 0.16f, 1f);
    [Range(1, 1023)] public int maximumInstancesPerBatch = 1023;
    [Min(0f)] public float maximumDrawDistance = 500f;
    public bool castShadows;
}
