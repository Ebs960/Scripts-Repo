using System.Runtime.InteropServices;
using UnityEngine;

public enum VegetationCategory
{
    Tree = 0,
    DeadTree = 1,
    Bush = 2,
    Grass = 3,
    Reed = 4,
    Rock = 5,
    Fern = 6,
    Undergrowth = 7,
    Cactus = 8,
}

public enum VegetationQualityLevel
{
    Low = 0,
    Medium = 1,
    High = 2,
    Ultra = 3,
}

public enum ProceduralGrassType
{
    Short = 0,
    Tall = 1,
    Dry = 2,
}

public static class VegetationCategories
{
    public const int Count = 9;

    public static bool IsFoliage(VegetationCategory category) =>
        category != VegetationCategory.Rock && category != VegetationCategory.DeadTree && category != VegetationCategory.Cactus;
}

/// <summary>GPU layout shared with VegetationInstancedHDRP.shader (48 bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct VegetationInstance
{
    public const int Stride = 48;

    /// <summary>Base position in the space of the chunk root the instance is drawn with.</summary>
    public Vector3 position;
    /// <summary>Uniform scale applied to the authored model (1 = prefab size).</summary>
    public float scale;
    /// <summary>Yaw in radians.</summary>
    public float yaw;
    /// <summary>0..1 value used for distance thinning (lower survives longer) and wind phase.</summary>
    public float random;
    /// <summary>Index into the tile-state buffer (fog of war and snow).</summary>
    public uint tile;
    /// <summary>RGBA8 tint multiplier stored at half range (0..2).</summary>
    public uint tint;
    /// <summary>Rise of the ground per unit along x and z. Lets a wide clump follow a hillside; zero for single plants.</summary>
    public Vector2 slope;
    /// <summary>
    /// x: share of the full size still to grow (0 = grown up). y: a moment on the Time.time clock, positive when the
    /// tree is felled at that moment, negative when it began to grow then. All zero for an ordinary standing plant.
    /// </summary>
    public Vector2 life;

    /// <summary>Seconds a felled tree takes to fall, lie and disappear. The shader uses the same numbers.</summary>
    public const float FellSeconds = 6.5f;
    /// <summary>Seconds a freshly planted tree takes to reach its size.</summary>
    public const float SproutSeconds = 5f;

    public static uint PackTint(Color color)
    {
        static uint Channel(float v) => (uint)Mathf.Clamp(Mathf.RoundToInt(v * 127.5f), 0, 255);
        return Channel(color.r) | (Channel(color.g) << 8) | (Channel(color.b) << 16) | (Channel(color.a) << 24);
    }
}

/// <summary>Bit layout of the per-tile state buffer read by the vegetation shader.</summary>
public static class VegetationTileState
{
    public const uint Hidden = 0u;
    public const uint Explored = 1u;
    public const uint Visible = 2u;
    public const uint FogMask = 3u;
    public const uint SeasonTintBit = 8u;
    public const int SnowShift = 4;
    public const uint SnowLevels = 15u;

    /// <param name="winterSnow">How much snow lies here in winter, 0..1. The season itself comes from _GlobalSnowAmount.</param>
    public static uint Pack(int mergedFogState, float winterSnow, bool seasonTint = false)
    {
        uint fog = mergedFogState >= 2 ? Visible : mergedFogState == 1 ? Explored : Hidden;
        return fog | ((uint)Mathf.RoundToInt(Mathf.Clamp01(winterSnow) * SnowLevels) << SnowShift) | (seasonTint ? SeasonTintBit : 0u);
    }
}

/// <summary>Lighting values copied into shader globals by whichever map is rendering.</summary>
public struct VegetationLighting
{
    public float contactStrength;
    public float shadowStrength;
    public Vector3 lightDirection;
    public Color lightColor;
    public float directionalStrength;
    public float ambientFloor;
    public Color skyAmbient;
    public Color groundAmbient;
    public float wrap;

    public static VegetationLighting Default => new VegetationLighting
    {
        lightDirection = new Vector3(0.35f, 0.85f, 0.4f).normalized,
        lightColor = Color.white,
        directionalStrength = 0.75f,
        ambientFloor = 0.55f,
        skyAmbient = new Color(0.85f, 0.9f, 1f),
        groundAmbient = new Color(0.55f, 0.5f, 0.42f),
        wrap = 0.35f,
    };

    public static VegetationLighting FromSun(Light sun)
    {
        VegetationLighting lighting = Default;
        if (sun == null) return lighting;
        lighting.lightDirection = -sun.transform.forward;
        lighting.lightColor = sun.color;
        return lighting;
    }
}
