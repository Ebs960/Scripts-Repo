using UnityEngine;

public static class GameSetupData
{
    public enum SystemPreset { Random, RealSolarSystem }
    public static SystemPreset systemPreset = SystemPreset.Random; // set from Main Menu

    // Civilization Settings
    public static CivData selectedPlayerCivilizationData;
    public static LeaderData selectedLeaderData;
    public static int numberOfCivilizations;
    public static int numberOfCityStates;
    public static int numberOfTribes;
    
    // Basic Map Settings
    public static int animalPrevalence;
    public static GameManager.MapSize mapSize = GameManager.MapSize.Standard;
    public static bool generateMoon = true;
    
    // Map Generation Settings
    public static int selectedClimatePreset;     // index into MapTypeNameGenerator.Climates
    public static int selectedMoisturePreset;    // index into MapTypeNameGenerator.Moistures
    public static int selectedLandPreset;        // 0=Archipelago, 1=Islands, 2=Standard, etc.
    public static int selectedTerrainPreset;     // 0=Smooth, 1=Rolling, 2=Rocky, etc.
    public static int selectedWaterwaysPreset;   // 0=Sparse, 1=Standard, 2=Abundant
    public static int selectedResourcesPreset;   // 0=Scarce, 1=Standard, 2=Rich, 3=Legendary
    public static int selectedStartingSpread;    // 0=Close, 1=Balanced, 2=Distant
    public static bool useRandomWorldSeed = true;
    public static int worldSeed = 839201;
    
    // Special World Types
    public static string mapTypeName;            // Full name of the map type (e.g., "Infernal Highlands")
    public static bool isInfernalWorld;          // For Steamlands/Volcanic biomes
    public static bool isDemonicWorld;           // For Hellscape biomes
    public static bool isScorchedWorld;          // For Ashlands/CharredForest biomes
    public static bool isRainforestWorld;        // For enhanced rainforest generation
    public static bool isIceWorld;               // For Ice World biomes
    
    // Continent Settings
    public static int numberOfContinents;
    
    // Island Settings (new)
    public static int numberOfIslands = 0;
    public static bool generateIslands = false;
    
    // River Settings
    public static bool enableRivers;
    public static int riverCount;
    
    // Lake Settings (influenced by moisture preset)
    public static bool enableLakes = true;
    public static int numberOfLakes = 8;
    // Lake stamping (tile radius) - authoritative representation
    // radius in tiles
    
    // Climate Thresholds
    public static float polarLatitudeThreshold;
    public static float subPolarLatitudeThreshold;
    public static float equatorLatitudeThreshold;
    
    // Moisture Settings
    public static float moistureBias;
    public static float temperatureBias = 0f;
    public static float resourceSpawnMultiplier = 1f;
    
    // Tile-based continent size ranges for Small/Standard/Large
    public static int minContinentWidthTilesSmall;
    public static int maxContinentWidthTilesSmall;
    public static int minContinentHeightTilesSmall;
    public static int maxContinentHeightTilesSmall;

    public static int minContinentWidthTilesStandard;
    public static int maxContinentWidthTilesStandard;
    public static int minContinentHeightTilesStandard;
    public static int maxContinentHeightTilesStandard;

    public static int minContinentWidthTilesLarge;
    public static int maxContinentWidthTilesLarge;
    public static int minContinentHeightTilesLarge;
    public static int maxContinentHeightTilesLarge;
    // Tile-based island size ranges for Small/Standard/Large
    public static int minIslandWidthTilesSmall;
    public static int maxIslandWidthTilesSmall;
    public static int minIslandHeightTilesSmall;
    public static int maxIslandHeightTilesSmall;

    public static int minIslandWidthTilesStandard;
    public static int maxIslandWidthTilesStandard;
    public static int minIslandHeightTilesStandard;
    public static int maxIslandHeightTilesStandard;

    public static int minIslandWidthTilesLarge;
    public static int maxIslandWidthTilesLarge;
    public static int minIslandHeightTilesLarge;
    public static int maxIslandHeightTilesLarge;

    // Stamp-based continent sizing (resolved for the active map size)
    public static int continentMinWidthTiles;
    public static int continentMaxWidthTiles;
    public static int continentMinHeightTiles;
    public static int continentMaxHeightTiles;
    public static int continentMinDistanceTiles;
    public static float continentConnectionChance = 0.1f;
    public static float continentSizeMultiplier = 1.0f; // Applied to continent width/height from land preset

    // Stamp-based island sizing (radius in tiles)
    public static int islandMinRadiusTiles;
    public static int islandMaxRadiusTiles;
    public static int islandMinDistanceFromContinents = 6;

    // Stamp-based lake sizing (radius in tiles)
    public static int lakeMinRadiusTiles;
    public static int lakeMaxRadiusTiles;
    public static int lakeMinDistanceFromCoast = 3;
    // River tuning
    public static int minRiversPerContinent = 1;
    public static int maxRiversPerContinent = 2;
    
    /// <summary>
    /// Initialize GameSetupData with default values to prevent null/empty errors
    /// </summary>
    public static void InitializeDefaults()
    {
        // Civilization settings
        selectedPlayerCivilizationData = null;
        numberOfCivilizations = 4;
        numberOfCityStates = 2;
        numberOfTribes = 2;
        
        // Map settings
        mapSize = GameManager.MapSize.Standard;
        animalPrevalence = 3;
        generateMoon = true;
        
        // Set default generation settings
        selectedClimatePreset = MapTypeNameGenerator.Temperate;
        selectedMoisturePreset = MapTypeNameGenerator.StandardMoisture;
        selectedLandPreset = 2; // Standard
        selectedTerrainPreset = 2; // Rocky
        selectedWaterwaysPreset = 1; // Standard
        selectedResourcesPreset = 1; // Standard
        selectedStartingSpread = 1; // Balanced
        useRandomWorldSeed = true;
        worldSeed = 839201;
        
        // Set default map type
        mapTypeName = "Temperate Plains";
        isInfernalWorld = false;
        isDemonicWorld = false;
        isScorchedWorld = false;
        isRainforestWorld = false;
        isIceWorld = false;
        
        // Set default continent and island settings (Standard preset)
        numberOfContinents = 2;
        numberOfIslands = 2;
        generateIslands = true;
        
        // Set default river settings
        enableRivers = true;
        riverCount = 10;
        
        // Set default lake settings (radius-based)
        enableLakes = true;
        numberOfLakes = 8;
        
        // Set default climate thresholds (temperate)
        polarLatitudeThreshold = 0.8f;
        subPolarLatitudeThreshold = 0.6f;
        equatorLatitudeThreshold = 0.2f;
        
        // Set default moisture settings
        moistureBias = 0f;
        temperatureBias = 0f;
        resourceSpawnMultiplier = 1f;
        
        // Tile-based continent sizing defaults
        minContinentWidthTilesSmall = 80; maxContinentWidthTilesSmall = 200;
        minContinentHeightTilesSmall = 40; maxContinentHeightTilesSmall = 100;

        minContinentWidthTilesStandard = 18; maxContinentWidthTilesStandard = 20;
        minContinentHeightTilesStandard = 18; maxContinentHeightTilesStandard = 21;

        minContinentWidthTilesLarge = 20; maxContinentWidthTilesLarge = 35;
        minContinentHeightTilesLarge = 22; maxContinentHeightTilesLarge = 40;

        // Tile-based island sizing defaults (smaller than continents)
        minIslandWidthTilesSmall = 8; maxIslandWidthTilesSmall = 24;
        minIslandHeightTilesSmall = 4; maxIslandHeightTilesSmall = 12;

        minIslandWidthTilesStandard = 7; maxIslandWidthTilesStandard = 8;
        minIslandHeightTilesStandard = 6; maxIslandHeightTilesStandard = 7;

        minIslandWidthTilesLarge = 5; maxIslandWidthTilesLarge = 6;
        minIslandHeightTilesLarge = 2; maxIslandHeightTilesLarge = 3;

        // River defaults
        minRiversPerContinent = 1;
        maxRiversPerContinent = 2;

        // Stamp-based defaults (Standard map size)
        continentMinWidthTiles = minContinentWidthTilesStandard;
        continentMaxWidthTiles = maxContinentWidthTilesStandard;
        continentMinHeightTiles = minContinentHeightTilesStandard;
        continentMaxHeightTiles = maxContinentHeightTilesStandard;
        continentMinDistanceTiles = 15;
        continentConnectionChance = 0.1f;
        continentSizeMultiplier = 1.0f;

        islandMinRadiusTiles = Mathf.Max(1, minIslandWidthTilesStandard / 2);
        islandMaxRadiusTiles = Mathf.Max(islandMinRadiusTiles, maxIslandWidthTilesStandard / 2);
        islandMinDistanceFromContinents = 4;

        lakeMinRadiusTiles = 1;
        lakeMaxRadiusTiles = 2;
        lakeMinDistanceFromCoast = 4;

        // New World settings
        enableNewWorld = true;
        newWorldContinentCount = 2;
        newWorldBufferTiles = 15;
        enableSecondNewWorld = true;
        secondNewWorldBufferTiles = 30;
        carveNewWorldOnTerrestrial = true;
    }

    // New World UI settings (controlled from Main Menu)
    public static bool enableNewWorld;
    public static int newWorldContinentCount;
    public static int newWorldBufferTiles;
    public static bool enableSecondNewWorld;
    public static int secondNewWorldBufferTiles;
    public static bool carveNewWorldOnTerrestrial;
}
