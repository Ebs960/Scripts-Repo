using System.Collections.Generic;
using UnityEngine;

public static class MapTypeNameGenerator
{
    /// <summary>Terrain roughness options: Flat, Smooth, Standard, Mountainous, Alpine.</summary>
    public const int ElevationLevels = 5;

    private static readonly string[][] baseNames = {
        new[] { "Polar", "Arctic", "Frozen", "Glacial", "Ice", "Frost", "Permafrost", "White" },
        new[] { "Northern", "Boreal", "Taiga", "Pine", "Snow", "Rime", "Evergreen", "Fir" },
        new[] { "Dry", "Grassy", "Temperate", "Lush", "Misty", "Emerald", "Verdant", "Meadow" },
        new[] { "Savanna", "Sunlit", "Tropical", "Fertile", "Rainforest", "Monsoon", "Verdure", "Canopy" },
        new[] { "Desert", "Arid", "Sweltering", "Oasis", "Tropical", "Steamlands", "Sahara", "Sandsea" },
        new[] { "Scorched", "Barren", "Burning", "Mirage", "Infernal", "Demonic", "Charred", "Ashen" }
    };

    private static readonly string[] oceanTerrain = { "Shards", "Atoll", "Isles", "Archipelago", "Seas", "Chain", "Cays", "Banks" };
    
    private static readonly string[] waterTerrain = { "Ponds", "Waters", "Lagoons", "Rivers", "Lakes", "Coves", "Bights", "Estuaries" };

    // Island maps have no relief noun, so roughness is carried by a leading word. Standard keeps the plain name.
    private static readonly string[] archipelagoRelief = { "Low", "Gentle", "", "Craggy", "Soaring" };
    private static readonly string[] islandRelief = { "Lowland", "Rolling", "", "Highland", "Alpine" };

    // The tables below have one row per terrain roughness option, in dropdown order.
    private static readonly string[][] elevationTerrain = {
        new[] { "Basin", "Plains", "Lowlands", "Valley", "Flats", "Coasts", "Meadow", "Fen" },
        new[] { "Downs", "Prairie", "Dales", "Vales", "Glades", "Shores", "Heath", "Moor" },
        new[] { "Hills", "Highlands", "Ridges", "Heights", "Uplands", "Cliffs", "Bluffs", "Escarpment" },
        new[] { "Peaks", "Range", "Mountains", "Summit", "Crags", "Alps", "Spire", "Highland" },
        new[] { "Pinnacles", "Massif", "Sierra", "Horns", "Aiguilles", "Tors", "Needles", "Crown" }
    };

    private static readonly string[][] elevationTerrainContinents = {
        new[] { "Tablelands", "Great Plains", "Low Plateaus", "Country", "Steppes", "Coastal Plain", "Heartland", "Lowlands" },
        new[] { "Grasslands", "Prairies", "Low Rises", "Countryside", "Rangelands", "Coastal Downs", "Midlands", "Flatlands" },
        new[] { "Plateaus", "Uplands", "Escarpments", "Highlands", "Continental Rise", "Shield", "Buttes", "Badlands" },
        new[] { "Massif", "Peaks", "Continental Divide", "Great Range", "Crest", "Summits", "High Range", "Pinnacles" },
        new[] { "High Massif", "Sky Peaks", "Cordillera", "Titan Range", "Cloud Crest", "Stormhorns", "Skyreach", "Thrones" }
    };

    private static readonly string[] pangaeaTypes = { "Expanse", "Vastness", "Frontier", "Wilderness", "Dominion", "Heartland", "Realm", "Union" };

    private static readonly string[] terrestrialTypes = { "Supercontinent", "Mainland", "Overworld", "Crownlands", "Breadth", "Greatland", "Worldland", "Marches" };

    private static readonly string[][] pangaeaMods = {
        new[] { "Great", "Endless", "Vast", "Boundless", "Sweeping", "Ancient", "Primal", "Primeval" },
        new[] { "Gentle", "Quiet", "Open", "Soft", "Drifting", "Mellow", "Calm", "Fair" },
        new[] { "Rolling", "Rugged", "Forested", "Windswept", "Untamed", "Wild", "Verdant", "Broad" },
        new[] { "Towering", "Majestic", "Colossal", "Mighty", "Stony", "Sheer", "Monolithic", "Skyborne" },
        new[] { "Cloudpiercing", "Skybound", "Titanic", "Jagged", "Stormcrowned", "Sundering", "Frostcrowned", "Zenith" }
    };

    /// <summary>
    /// Names a world from its dropdown indices. <paramref name="elevation"/> is the terrain roughness option
    /// (0 Flat .. 4 Alpine), so each climate/moisture/land/roughness combination has its own name.
    /// </summary>
    public static string GetMapTypeName(int climate, int moisture, int land, int elevation)
    {
        // Clamp indices to prevent out of range errors
        climate = Mathf.Clamp(climate, 0, baseNames.Length - 1);
        moisture = Mathf.Clamp(moisture, 0, waterTerrain.Length - 1);
        elevation = Mathf.Clamp(elevation, 0, ElevationLevels - 1);

        if (land == 0) // Archipelago
            return WithRelief(archipelagoRelief[elevation], $"{baseNames[climate][moisture]} {oceanTerrain[moisture]}");
        if (land == 1) // Islands
            return WithRelief(islandRelief[elevation], $"{baseNames[climate][moisture]} {waterTerrain[moisture]}");
        if (land == 2) // Standard/classic
            return $"{baseNames[climate][moisture]} {elevationTerrain[elevation][moisture]}";
        if (land == 3) // Continents
            return $"{baseNames[climate][moisture]} {elevationTerrainContinents[elevation][moisture]}";
        if (land == 4) // Pangaea
            return $"{pangaeaMods[elevation][moisture]} {baseNames[climate][moisture]} {pangaeaTypes[moisture]}";
        if (land == 5) // Terrestrial
            return $"{pangaeaMods[elevation][moisture]} {baseNames[climate][moisture]} {terrestrialTypes[moisture]}";
        // Default to standard/classic if out of range
        return $"{baseNames[climate][moisture]} {elevationTerrain[elevation][moisture]}";
    }

    private static string WithRelief(string relief, string name)
    {
        return string.IsNullOrEmpty(relief) ? name : relief + " " + name;
    }

    public static List<string> BuildAllNames()
    {
        var names = new List<string>();
        var seen = new HashSet<string>();

        for (int climate = 0; climate < baseNames.Length; climate++)
            for (int moisture = 0; moisture < waterTerrain.Length; moisture++)
                for (int land = 0; land <= 5; land++)
                    for (int elev = 0; elev < ElevationLevels; elev++)
                    {
                        try
                        {
                            string name = GetMapTypeName(climate, moisture, land, elev);
                            if (seen.Add(name)) names.Add(name);
                        }
                        catch (System.Exception e)
                        {
                            UnityEngine.Debug.LogError($"Error generating name for climate={climate}, moisture={moisture}, land={land}, elev={elev}: {e.Message}");
                        }
                    }

        names.Sort();
        return names;
    }
} 