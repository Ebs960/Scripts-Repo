using System.Collections.Generic;
using UnityEngine;

public static class MapTypeNameGenerator
{
    /// <summary>Terrain roughness options: Flat, Smooth, Standard, Mountainous, Alpine.</summary>
    public const int ElevationLevels = 5;

    /// <summary>The climates and the kinds of moisture on offer, in the order of the dropdowns.</summary>
    public static readonly string[] Climates = { "Frozen", "Cold", "Cool", "Temperate", "Warm", "Hot", "Scorching" };
    public static readonly string[] Moistures = { "Withered", "Very Dry", "Dry", "Standard", "Moist", "Wet", "Monsoon" };
    public const int Temperate = 3, StandardMoisture = 3;

    // One row per climate, one column per kind of moisture. "Infernal" and "Demonic" also decide what kind of world is built.
    private static readonly string[][] baseNames = {
        new[] { "Polar", "Permafrost", "Frostbitten", "Arctic", "Glacial", "Snowbound", "Blizzard" },
        new[] { "Bleak", "Tundra", "Northern", "Boreal", "Taiga", "Snowy", "Sleetfall" },
        new[] { "Flinty", "Gorse", "Heather", "Pinewood", "Mossy", "Misty", "Rainswept" },
        new[] { "Parched", "Dusty", "Grassy", "Temperate", "Lush", "Emerald", "Evergreen" },
        new[] { "Sunbleached", "Thornbush", "Savanna", "Sunlit", "Fertile", "Rainforest", "Monsoon" },
        new[] { "Desert", "Arid", "Sweltering", "Oasis", "Tropical", "Jungle", "Steaming" },
        new[] { "Scorched", "Barren", "Burning", "Mirage", "Smoldering", "Infernal", "Demonic" }
    };

    private static readonly string[] oceanTerrain = { "Shards", "Reefs", "Atolls", "Isles", "Archipelago", "Cays", "Seas" };

    private static readonly string[] waterTerrain = { "Skerries", "Straits", "Bays", "Islands", "Sounds", "Lagoons", "Estuaries" };

    // Island maps have no relief noun, so roughness is carried by a leading word. Standard keeps the plain name.
    private static readonly string[] archipelagoRelief = { "Low", "Gentle", "", "Craggy", "Soaring" };
    private static readonly string[] islandRelief = { "Lowland", "Rolling", "", "Highland", "Alpine" };

    // The tables below have one row per terrain roughness option, in dropdown order, and one column per kind of moisture.
    // The middle row is standard terrain, a mix of everything, so its names promise neither plains nor mountains.
    private static readonly string[][] elevationTerrain = {
        new[] { "Flats", "Steppe", "Plains", "Lowlands", "Meadows", "Basin", "Floodplains" },
        new[] { "Dunes", "Downs", "Prairie", "Dales", "Glades", "Vales", "Fens" },
        new[] { "Wastes", "Reaches", "Country", "Wilds", "Lands", "Hinterland", "Wetlands" },
        new[] { "Crags", "Buttes", "Range", "Mountains", "Peaks", "Summits", "Gorges" },
        new[] { "Spires", "Needles", "Pinnacles", "Sierra", "Massif", "Horns", "Cataracts" }
    };

    private static readonly string[][] elevationTerrainContinents = {
        new[] { "Salt Flats", "Tablelands", "Great Plains", "Heartlands", "Grasslands", "Great Basin", "Deltas" },
        new[] { "Sandhills", "Rangelands", "Open Country", "Countryside", "Midlands", "Low Country", "Bottomlands" },
        new[] { "Interior", "Outlands", "Territories", "Continents", "Homelands", "Wildlands", "Backcountry" },
        new[] { "Stone Ranges", "Dividing Range", "Great Range", "Cordillera", "High Ranges", "Cloud Ranges", "Storm Ranges" },
        new[] { "Bone Horns", "Titan Range", "Skyreach", "High Massif", "Cloud Crest", "Thunder Peaks", "Stormhorns" }
    };

    private static readonly string[] pangaeaTypes = { "Emptiness", "Expanse", "Frontier", "Heartland", "Wilderness", "Dominion", "Realm" };

    private static readonly string[] terrestrialTypes = { "Breadth", "Marches", "Crownlands", "Mainland", "Supercontinent", "Greatland", "Worldland" };

    private static readonly string[][] pangaeaMods = {
        new[] { "Endless", "Vast", "Boundless", "Great", "Sweeping", "Ancient", "Primeval" },
        new[] { "Quiet", "Open", "Drifting", "Gentle", "Soft", "Calm", "Mellow" },
        new[] { "Stark", "Untamed", "Broad", "Storied", "Wild", "Tangled", "Shrouded" },
        new[] { "Sheer", "Monolithic", "Towering", "Majestic", "Mighty", "Colossal", "Brooding" },
        new[] { "Jagged", "Skybound", "Titanic", "Cloudpiercing", "Soaring", "Thundering", "Stormcrowned" }
    };

    /// <summary>
    /// Names a world from its dropdown indices. <paramref name="elevation"/> is the terrain roughness option
    /// (0 Flat .. 4 Alpine), so each climate/moisture/land/roughness combination has its own name.
    /// </summary>
    public static string GetMapTypeName(int climate, int moisture, int land, int elevation)
    {
        climate = Mathf.Clamp(climate, 0, Climates.Length - 1);
        moisture = Mathf.Clamp(moisture, 0, Moistures.Length - 1);
        elevation = Mathf.Clamp(elevation, 0, ElevationLevels - 1);
        string world = baseNames[climate][moisture];

        return land switch
        {
            0 => WithRelief(archipelagoRelief[elevation], $"{world} {oceanTerrain[moisture]}"),
            1 => WithRelief(islandRelief[elevation], $"{world} {waterTerrain[moisture]}"),
            3 => $"{world} {elevationTerrainContinents[elevation][moisture]}",
            4 => $"{pangaeaMods[elevation][moisture]} {world} {pangaeaTypes[moisture]}",
            5 => $"{pangaeaMods[elevation][moisture]} {world} {terrestrialTypes[moisture]}",
            _ => $"{world} {elevationTerrain[elevation][moisture]}",
        };
    }

    private static string WithRelief(string relief, string name)
    {
        return string.IsNullOrEmpty(relief) ? name : relief + " " + name;
    }

    public static List<string> BuildAllNames()
    {
        var names = new List<string>();
        for (int climate = 0; climate < Climates.Length; climate++)
            for (int moisture = 0; moisture < Moistures.Length; moisture++)
                for (int land = 0; land <= 5; land++)
                    for (int elev = 0; elev < ElevationLevels; elev++)
                        names.Add(GetMapTypeName(climate, moisture, land, elev));
        names.Sort();
        return names;
    }
}
