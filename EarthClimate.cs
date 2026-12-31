using System;
using UnityEngine;

/// <summary>
/// Wind and rain of Earth-like maps. Air picks up water over the sea and loses it over land, most of all where it has
/// to climb. Trade winds blow from the east on both sides of the equator, westerlies further out. So windward coasts
/// are green, while the lee of a range and the far side of a continent run dry.
/// </summary>
public static class EarthClimate
{
    /// <summary>Average humidity over land on a map of ordinary continents.</summary>
    public const float Typical = 0.62f;
    // Forests and lakes send part of the rain up again, so the air never runs quite dry.
    private const float Recycled = 0.3f, RecycledInRainShadow = 0.12f;

    /// <summary>
    /// Humidity that reaches each tile, about 0.2 in a rain shadow to 1 on a windward coast, with the land of any map
    /// close to the same average. Relief is 0 flat, 1 hill, 2 mountain.
    /// </summary>
    public static float[] Rain(HexGrid grid, bool[] land, bool[] lake, Func<int, int> relief)
    {
        int width = grid.Width, height = grid.Height;
        float sum = 0f;
        int tiles = 0;
        float[] fromEast = Sweep(grid, land, lake, relief, -1), fromWest = Sweep(grid, land, lake, relief, 1);
        for (int i = 0; i < fromEast.Length; i++)
        {
            float latitude = Mathf.Abs(i / width / Mathf.Max(1f, height - 1f) - 0.5f) * 2f;
            float westerly = Smooth(0.28f, 0.42f, latitude) * (1f - Smooth(0.74f, 0.88f, latitude));
            fromEast[i] = Mathf.Lerp(fromEast[i], fromWest[i], westerly);
            if (land[i]) { sum += fromEast[i]; tiles++; }
        }
        // A supercontinent is drier than an island world, but not one single desert.
        float shift = tiles > 0 ? 0.75f * (Typical - sum / tiles) : 0f;
        for (int i = 0; i < fromEast.Length; i++) fromEast[i] += shift;
        return fromEast;
    }

    private static float Smooth(float from, float to, float value)
    {
        float t = Mathf.InverseLerp(from, to, value);
        return t * t * (3f - 2f * t);
    }

    private static float[] Sweep(HexGrid grid, bool[] land, bool[] lake, Func<int, int> relief, int step)
    {
        int width = grid.Width, height = grid.Height;
        var rain = new float[width * height];
        var air = new float[height];
        var mixed = new float[height];
        Array.Fill(air, 0.8f);
        // The map is a cylinder. The first lap only fills the air with the right amount of water.
        for (int k = 0; k < width * 2; k++)
        {
            int column = step > 0 ? k % width : width - 1 - k % width;
            for (int row = 0; row < height; row++)
            {
                int i = row * width + column;
                float water = air[row];
                if (!land[i])
                {
                    rain[i] = water;
                    air[row] = water + (1f - water) * (lake[i] ? 0.1f : 0.28f);
                    continue;
                }
                int here = relief(i), ahead = relief(row * width + (column + step + width) % width);
                float lift = here == 2 ? 0.1f : ahead == 2 ? 0.12f : here == 1 || ahead == 1 ? 0.04f : 0f;
                rain[i] = water + lift;
                float floor = here == 2 ? RecycledInRainShadow : Recycled;
                air[row] = floor + (water - floor) * (here == 2 ? 0.7f : here == 1 ? 0.88f : 0.93f);
            }
            for (int row = 0; row < height; row++)
                mixed[row] = 0.7f * air[row] + 0.15f * (air[Mathf.Max(0, row - 1)] + air[Mathf.Min(height - 1, row + 1)]);
            (air, mixed) = (mixed, air);
        }
        return rain;
    }

    /// <summary>
    /// Rain that falls at a latitude whatever the wind brings: wet around the equator, dry in the belts where the
    /// great deserts lie, moist again in the temperate zone.
    /// </summary>
    public static float Belt(float latitude)
    {
        if (latitude < 0.14f) return Mathf.Lerp(0.15f, 0.09f, latitude / 0.14f);
        if (latitude < 0.32f) return Mathf.Lerp(0.09f, -0.16f, Smooth(0.14f, 0.32f, latitude));
        if (latitude < 0.42f) return -0.16f;
        if (latitude < 0.62f) return Mathf.Lerp(-0.16f, 0.06f, Smooth(0.42f, 0.62f, latitude));
        return Mathf.Lerp(0.06f, -0.06f, Smooth(0.72f, 1f, latitude));
    }

    /// <summary>The wettest climates bend toward jungle and forest instead of drowning whole continents in swamp.</summary>
    public static float Soften(float moisture) => Mathf.Clamp01(moisture < 0.66f ? moisture : 0.66f + 0.45f * (moisture - 0.66f));

    /// <summary>High ground is colder than the plains around it.</summary>
    public static float Cooling(int relief) => relief == 2 ? 0.09f : relief == 1 ? 0.03f : 0f;
}
