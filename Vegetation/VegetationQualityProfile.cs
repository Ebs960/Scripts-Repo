using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Per-category render settings. Distances are in hex radii of the map being rendered.</summary>
[Serializable]
public sealed class VegetationCategoryQuality
{
    public VegetationCategory category;
    [Tooltip("Multiplies the number of instances generated for this category.")]
    [Min(0f)] public float densityMultiplier = 1f;
    [Tooltip("Instances fade out completely at this distance (hex radii).")]
    [Min(0f)] public float maxDistance = 40f;
    [Tooltip("Length of the final dithered fade before Max Distance (hex radii).")]
    [Min(0f)] public float fadeLength = 6f;
    [Tooltip("Distance where density thinning begins (hex radii).")]
    [Min(0f)] public float thinningStart = 15f;
    [Tooltip("Fraction of instances still drawn just before Max Distance.")]
    [Range(0f, 1f)] public float minimumDensity = 0.35f;
    [Tooltip("Switch to the model's second LOD at this distance. 0 disables.")]
    [Min(0f)] public float lod1Distance;
    [Tooltip("Switch to the model's third LOD at this distance. 0 disables.")]
    [Min(0f)] public float lod2Distance;
    [Tooltip("Switch to the optional billboard at this distance. 0 disables billboards.")]
    [Min(0f)] public float billboardDistance;
    [Min(0f)] public float shadowDistance = 20f;
    public bool castShadows;
    [Tooltip("Highest mesh LOD that still casts shadows. Billboards never cast shadows.")]
    [Range(0, 3)] public int maxShadowLod;

    public VegetationCategoryQuality Clone() => (VegetationCategoryQuality)MemberwiseClone();
}

[Serializable]
public sealed class VegetationQualityPreset
{
    public VegetationQualityLevel level;
    public bool enabled = true;
    [Tooltip("Vertex wind animation.")]
    public bool wind = true;
    [Tooltip("Width of the dithered LOD crossfade band (hex radii).")]
    [Min(0f)] public float crossfadeBand = 3f;
    [Tooltip("Hard cap on decorative instances generated for one campaign tile.")]
    [Range(1, 256)] public int maximumInstancesPerTile = 48;
    public List<VegetationCategoryQuality> categories = new List<VegetationCategoryQuality>();

    public VegetationCategoryQuality Get(VegetationCategory category)
    {
        for (int i = 0; i < categories.Count; i++)
            if (categories[i] != null && categories[i].category == category)
                return categories[i];
        return null;
    }
}

[CreateAssetMenu(menuName = "Terrain/Vegetation Quality Profile", fileName = "Vegetation Quality Profile")]
public sealed class VegetationQualityProfile : ScriptableObject
{
    [Tooltip("Level used until the player chooses one (VegetationQualitySettings).")]
    public VegetationQualityLevel defaultLevel = VegetationQualityLevel.Medium;
    [Tooltip("Tactical boards are viewed closer; their distances are multiplied by this value.")]
    [Min(0.1f)] public float battleDistanceScale = 1.5f;
    public List<VegetationQualityPreset> presets = new List<VegetationQualityPreset>();

    public VegetationQualityLevel ActiveLevel => VegetationQualitySettings.GetLevel(defaultLevel);

    public VegetationQualityPreset ActivePreset => GetPreset(ActiveLevel);

    public VegetationQualityPreset GetPreset(VegetationQualityLevel level)
    {
        EnsurePresets();
        for (int i = 0; i < presets.Count; i++)
            if (presets[i] != null && presets[i].level == level)
                return presets[i];
        return presets.Count > 0 ? presets[0] : null;
    }

    private void OnEnable() => EnsurePresets();

    private void OnValidate() => EnsurePresets();

    [ContextMenu("Reset Presets To Defaults")]
    private void ResetPresets()
    {
        presets.Clear();
        EnsurePresets();
    }

    /// <summary>Adds any missing level or category so assets authored before a field existed stay valid.</summary>
    public void EnsurePresets()
    {
        presets ??= new List<VegetationQualityPreset>();
        bool changed = false;
        for (int level = 0; level < 4; level++)
        {
            var qualityLevel = (VegetationQualityLevel)level;
            VegetationQualityPreset preset = null;
            for (int i = 0; i < presets.Count; i++)
                if (presets[i] != null && presets[i].level == qualityLevel) { preset = presets[i]; break; }

            VegetationQualityPreset defaults = CreateDefaultPreset(qualityLevel);
            if (preset == null)
            {
                presets.Add(defaults);
                changed = true;
                continue;
            }

            preset.categories ??= new List<VegetationCategoryQuality>();
            for (int c = 0; c < VegetationCategories.Count; c++)
                if (preset.Get((VegetationCategory)c) == null)
                {
                    preset.categories.Add(defaults.Get((VegetationCategory)c));
                    changed = true;
                }
        }

        if (changed)
        {
            presets.Sort((a, b) => a == null || b == null ? 0 : a.level.CompareTo(b.level));
#if UNITY_EDITOR
            if (!Application.isPlaying) UnityEditor.EditorUtility.SetDirty(this);
#endif
        }
    }

    public static VegetationQualityPreset CreateDefaultPreset(VegetationQualityLevel level)
    {
        float distance = level switch
        {
            VegetationQualityLevel.Low => 0.65f,
            VegetationQualityLevel.High => 1.3f,
            VegetationQualityLevel.Ultra => 1.7f,
            _ => 1f,
        };
        float density = level switch
        {
            VegetationQualityLevel.Low => 0.5f,
            VegetationQualityLevel.High => 1.3f,
            VegetationQualityLevel.Ultra => 1.7f,
            _ => 1f,
        };
        bool low = level == VegetationQualityLevel.Low;
        bool rich = level >= VegetationQualityLevel.High;

        var preset = new VegetationQualityPreset
        {
            level = level,
            wind = !low,
            crossfadeBand = 3f,
            maximumInstancesPerTile = level switch
            {
                VegetationQualityLevel.Low => 20,
                VegetationQualityLevel.High => 72,
                VegetationQualityLevel.Ultra => 110,
                _ => 44,
            },
        };

        VegetationCategoryQuality Make(VegetationCategory category, float densityScale, float maxDistance,
            float thinStart, float minimumDensity, float lod1, float lod2, float billboard,
            bool shadows, int shadowLod)
        {
            return new VegetationCategoryQuality
            {
                category = category,
                densityMultiplier = densityScale,
                maxDistance = maxDistance * distance,
                fadeLength = Mathf.Max(2f, maxDistance * distance * 0.15f),
                thinningStart = thinStart * distance,
                minimumDensity = minimumDensity,
                lod1Distance = lod1 * distance,
                lod2Distance = lod2 * distance,
                billboardDistance = billboard * distance,
                castShadows = shadows,
                maxShadowLod = shadowLod,
            };
        }

        float treeDensity = low ? 0.75f : rich ? 1.1f : 1f;
        preset.categories.Add(Make(VegetationCategory.Tree, treeDensity, 80f, 45f, 0.75f, 22f, 42f, 60f, true, low ? 0 : 1));
        preset.categories.Add(Make(VegetationCategory.DeadTree, treeDensity, 70f, 40f, 0.7f, 22f, 42f, 55f, true, 0));
        preset.categories.Add(Make(VegetationCategory.Cactus, treeDensity, 80f, 45f, 0.75f, 22f, 42f, 60f, true, low ? 0 : 1));
        preset.categories.Add(Make(VegetationCategory.Bush, density, 34f, 14f, 0.35f, 16f, 0f, 0f, !low, 0));
        preset.categories.Add(Make(VegetationCategory.Grass, density, 20f, 7f, 0.2f, 10f, 0f, 0f, false, 0));
        preset.categories.Add(Make(VegetationCategory.Reed, density, 26f, 10f, 0.3f, 13f, 0f, 0f, false, 0));
        preset.categories.Add(Make(VegetationCategory.Rock, low ? 0.6f : 1f, 40f, 12f, 0.25f, 18f, 0f, 0f, !low, 0));
        preset.categories.Add(Make(VegetationCategory.Fern, density, 22f, 8f, 0.25f, 12f, 0f, 0f, false, 0));
        preset.categories.Add(Make(VegetationCategory.Undergrowth, density, 28f, 10f, 0.3f, 14f, 0f, 0f, rich, 0));
        return preset;
    }
}

/// <summary>Runtime-selected vegetation quality. Persisted in PlayerPrefs; Medium until chosen.</summary>
public static class VegetationQualitySettings
{
    private const string PrefKey = "VegetationQuality";
    private static bool _loaded;
    private static bool _hasOverride;
    private static VegetationQualityLevel _level = VegetationQualityLevel.Medium;

    public static event Action<VegetationQualityLevel> Changed;

    public static VegetationQualityLevel GetLevel(VegetationQualityLevel fallback)
    {
        Load();
        return _hasOverride ? _level : fallback;
    }

    public static void SetLevel(VegetationQualityLevel level)
    {
        Load();
        if (_hasOverride && _level == level) return;
        _hasOverride = true;
        _level = level;
        PlayerPrefs.SetInt(PrefKey, (int)level);
        Changed?.Invoke(level);
    }

    private static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        if (!PlayerPrefs.HasKey(PrefKey)) return;
        int value = PlayerPrefs.GetInt(PrefKey, (int)VegetationQualityLevel.Medium);
        if (value < 0 || value > 3) return;
        _level = (VegetationQualityLevel)value;
        _hasOverride = true;
    }
}
