using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Climate rules of Earth-like maps. Biomes follow one dryness scale per temperature zone, so neighbors on the map
/// are also neighbors in climate: desert fades through savannah into jungle and never borders it directly.
/// </summary>
public static class EarthBiomes
{
    // Temperature where each zone begins.
    public const float Cold = 0.23f, Mild = 0.42f, Warm = 0.70f, Hot = 0.84f;
    // Moisture where hot land stops being desert, and where savannah turns into jungle.
    public const float DesertMoisture = 0.37f, JungleMoisture = 0.50f, SwampMoisture = 0.82f;
    // Moisture a river mouth needs to turn into marsh.
    public const float DeltaMoisture = 0.52f;
    // Biome regions smaller than this take on their surroundings.
    public const int SmallestRegion = 8;

    public static Biome Classify(float temperature, float moisture)
    {
        if (temperature <= Cold) return Biome.Arctic;
        if (temperature <= Mild) return Biome.Tundra;
        if (temperature <= Warm)
            return moisture < 0.34f ? Biome.Plains : moisture < SwampMoisture ? Biome.Temperate : Biome.Swamp;
        if (temperature <= Hot)
            return moisture < 0.24f ? Biome.Desert : moisture < 0.34f ? Biome.Savannah : moisture < 0.48f ? Biome.Plains
                : moisture < SwampMoisture ? Biome.Temperate : Biome.Swamp;
        return moisture < DesertMoisture ? Biome.Desert : moisture < JungleMoisture ? Biome.Savannah
            : moisture < SwampMoisture ? Biome.Tropical : Biome.Swamp;
    }

    // What the climates of the main menu (Frozen, Cold, Cool, Temperate, Warm, Hot, Scorching) do to the whole planet.
    private static readonly float[] MenuBias = { -0.30f, -0.15f, -0.02f, 0.10f, 0.15f, 0.20f, 0.25f };
    private static readonly float[] Warming = { -0.47f, -0.30f, -0.11f, 0.075f, 0.18f, 0.32f, 0.52f };

    private static float WarmingOf(float bias)
    {
        int k = 0;
        while (k < MenuBias.Length - 2 && bias > MenuBias[k + 1]) k++;
        return Mathf.Lerp(Warming[k], Warming[k + 1], Mathf.InverseLerp(MenuBias[k], MenuBias[k + 1], bias));
    }

    /// <summary>
    /// Temperature from pole (latitude 1) to equator (0). The tropics are broad and evenly warm, and it gets colder
    /// faster toward the poles. The sea of a cold planet stays milder than its land, so ships can still get around.
    /// </summary>
    public static float Temperature(float latitude, float noise, float latitudeInfluence, float bias, bool isLand = true)
    {
        float warming = WarmingOf(bias);
        if (!isLand && warming < 0f) warming *= 0.6f;
        return Mathf.Clamp01(0.925f - 1.17f * latitudeInfluence * Mathf.Pow(latitude, 1.7f) + (noise - 0.5f) * 0.5f + warming);
    }

    /// <summary>Hot planets lose water from the ground to the air, and the air of cold ones carries less rain.</summary>
    public static float Parching(float temperature, float bias)
    {
        float warming = WarmingOf(bias);
        return Mathf.Max(0f, warming - 0.18f) * 0.45f * Mathf.InverseLerp(Mild, Hot, temperature) + Mathf.Max(0f, -warming) * 0.25f;
    }

    /// <summary>Sea air waters land that is already fairly moist. Dry coasts stay dry, so deserts can reach the sea.</summary>
    public static float CoastalMoisture(float moisture, float boost)
    {
        float t = Mathf.InverseLerp(0.30f, 0.52f, moisture);
        return Mathf.Clamp01(moisture + boost * t * t * (3f - 2f * t));
    }

    /// <summary>Share of the hot land that is desert on every map, however the climate noise turned out.</summary>
    public static float DesertShare(float moistureBias) => Mathf.Clamp(0.24f - 0.45f * moistureBias, 0.04f, 0.45f);

    /// <summary>
    /// When a map would have too little desert, its driest hot land dries out further. The effect fades with
    /// moisture, so savannah still rings the desert and the jungle keeps its place.
    /// </summary>
    public static void KeepDeserts(float[] temperature, float[] moisture, bool[] land, int count, float moistureBias)
    {
        var hot = new List<float>();
        for (int i = 0; i < count; i++)
            if (land[i] && temperature[i] > Hot) hot.Add(moisture[i]);
        if (hot.Count < SmallestRegion * 3) return;
        hot.Sort();
        float driest = hot[Mathf.Clamp(Mathf.RoundToInt(hot.Count * DesertShare(moistureBias)), 0, hot.Count - 1)];
        float shift = driest - DesertMoisture;
        if (shift <= 0f) return;
        float fade = Mathf.Max(0.22f, shift * 1.5f);
        for (int i = 0; i < count; i++)
        {
            if (!land[i] || temperature[i] <= Warm) continue;
            float zone = Mathf.InverseLerp(Warm, Hot, temperature[i]);
            moisture[i] = Mathf.Clamp01(moisture[i] - shift * zone * (1f - Mathf.Clamp01((moisture[i] - driest) / fade)));
        }
    }

    /// <summary>Biome of every land tile, without stray tiles. Islands of a single biome keep it whatever their size.</summary>
    public static Biome[] Assign(float[] temperature, float[] moisture, bool[] land, int count, Func<int, IEnumerable<int>> neighbors)
    {
        var biomes = new Biome[count];
        for (int i = 0; i < count; i++)
            if (land[i]) biomes[i] = Classify(temperature[i], moisture[i]);

        var region = new List<int>();
        var borders = new Dictionary<Biome, int>();
        var seen = new int[count];
        // Smallest first: strays merge into each other before a larger region swallows them.
        int stamp = 0;
        for (int size = 1; size < SmallestRegion; size++)
        {
            stamp++;
            for (int start = 0; start < count; start++)
            {
                if (!land[start] || seen[start] == stamp) continue;
                Biome own = biomes[start];
                region.Clear();
                borders.Clear();
                region.Add(start);
                seen[start] = stamp;
                for (int k = 0; k < region.Count; k++)
                    foreach (int n in neighbors(region[k]))
                    {
                        if (n < 0 || n >= count || !land[n]) continue;
                        if (biomes[n] != own)
                        {
                            if (region.Count > size) continue;
                            borders.TryGetValue(biomes[n], out int shared);
                            borders[biomes[n]] = shared + 1;
                        }
                        else if (seen[n] != stamp)
                        {
                            seen[n] = stamp;
                            region.Add(n);
                        }
                    }
                if (region.Count > size || borders.Count == 0) continue;
                // A thin strip that keeps desert and lush land apart is doing its job.
                if ((own == Biome.Savannah || own == Biome.Plains) && borders.ContainsKey(Biome.Desert) &&
                    (borders.ContainsKey(Biome.Tropical) || borders.ContainsKey(Biome.Temperate) || borders.ContainsKey(Biome.Swamp))) continue;
                Biome into = own;
                int best = 0;
                foreach (var border in borders)
                    if (border.Value > best || border.Value == best && border.Key < into) (into, best) = (border.Key, border.Value);
                foreach (int tile in region) biomes[tile] = into;
            }
        }
        return biomes;
    }
}
