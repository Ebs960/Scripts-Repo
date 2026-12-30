using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class CampaignGroundArrayBuilder
{
    const string Root = "Assets/Scripts Repo/";
    const string Pack = Root + "Terrain and Planet Generators/Terrain_Materials_PBR_Pack/";
    const string Output = Root + "Terrain Styles/";
    static readonly string[] Names = { "Dry_Grass", "Exposed_Brown_Soil", "Moist_Soil", "Forest_Floor",
        "Gravel", "Wet_Sand", "Frozen_Earth", "River_Mud", "Cliff_Rock" };

    [MenuItem("Tools/Campaign Terrain/Reimport Surface Family Arrays")]
    public static void ReimportSurfaceFamilies()
    {
        foreach (string guid in AssetDatabase.FindAssets("t:SurfaceFamilyData"))
        {
            var family = AssetDatabase.LoadAssetAtPath<SurfaceFamilyData>(AssetDatabase.GUIDToAssetPath(guid));
            ConfigureSurfaceArray(family.albedoArray, TextureImporterFormat.BC7, true);
            ConfigureSurfaceArray(family.mountainAlbedoArray, TextureImporterFormat.BC7, true);
            ConfigureSurfaceArray(family.normalArray, TextureImporterFormat.BC5, false);
            ConfigureSurfaceArray(family.mountainNormalArray, TextureImporterFormat.BC5, false);
            ConfigureSurfaceArray(family.maskArray, TextureImporterFormat.BC7, false);
            ConfigureSurfaceArray(family.mountainMaskArray, TextureImporterFormat.BC7, false);
            ConfigureSurfaceArray(family.heightArray, TextureImporterFormat.RFloat, false);
            ConfigureSurfaceArray(family.mountainHeightArray, TextureImporterFormat.RFloat, false);
            ConfigureSurfaceArray(family.emissiveArray, TextureImporterFormat.BC7, false);
            ConfigureSurfaceArray(family.mountainEmissiveArray, TextureImporterFormat.BC7, false);
        }
    }

    static void ConfigureSurfaceArray(Texture2DArray array, TextureImporterFormat format, bool srgb)
    {
        if (!array) return;
        string path = AssetDatabase.GetAssetPath(array);
        if (!(AssetImporter.GetAtPath(path) is TextureImporter importer))
            throw new InvalidDataException("Missing texture importer for surface array " + path);
        importer.mipmapEnabled = true;
        importer.ignoreMipmapLimit = true;
        importer.streamingMipmaps = false;
        importer.sRGBTexture = srgb;
        var settings = new TextureImporterSettings();
        importer.ReadTextureSettings(settings);
        importer.maxTextureSize = BiomeVisualDatabase.CampaignSurfaceResolution *
            Mathf.Max(1, Mathf.Max(settings.flipbookColumns, settings.flipbookRows));
        var platform = importer.GetPlatformTextureSettings("Standalone");
        platform.overridden = true;
        platform.maxTextureSize = importer.maxTextureSize;
        platform.format = format;
        importer.SetPlatformTextureSettings(platform);
        if (AssetDatabase.WriteImportSettingsIfDirty(path)) AssetDatabase.ImportAsset(path);
    }

    // Rebuilds the arrays on its own when a source texture is newer than them.
    [InitializeOnLoadMethod]
    static void BuildWhenSourcesChange() => EditorApplication.delayCall += () =>
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || Application.isBatchMode) return;
        DateTime oldest = DateTime.MaxValue, newest = DateTime.MinValue;
        foreach (string kind in new[] { "Albedo", "Normal", "Mask" })
        {
            string built = Output + "CampaignGround" + kind + ".asset";
            if (!File.Exists(built)) return;
            DateTime time = File.GetLastWriteTimeUtc(built);
            if (time < oldest) oldest = time;
            foreach (string name in Names)
            {
                string source = Pack + name + "_" + kind + ".png";
                if (!File.Exists(source)) return;
                time = File.GetLastWriteTimeUtc(source);
                if (time > newest) newest = time;
            }
        }
        if (newest <= oldest) return;
        Debug.Log("Ground textures changed. Rebuilding the campaign ground arrays; this takes a moment.");
        Build();
    };

    [MenuItem("Tools/Campaign Terrain/Build Ground Material Arrays")]
    public static void Build() => BuildArrays(1024);

    [MenuItem("Tools/Campaign Terrain/Build Ground Material Arrays (512)")]
    public static void BuildLow() => BuildArrays(512);

    static void BuildArrays(int size)
    {
        var profile = AssetDatabase.LoadAssetAtPath<CampaignTerrainStyleProfile>(Output + "HistoricalMiniatureTerrain.asset");
        if (!profile) throw new InvalidOperationException("Campaign terrain profile not found.");
        int available = 0;
        for (int i = 0; i < Names.Length; i++)
        {
            bool valid = true;
            foreach (var kind in new[] { "Albedo", "Normal", "Mask" })
            {
                string path = Pack + Names[i] + "_" + kind + ".png";
                if (!File.Exists(path))
                {
                    Debug.LogWarning("Optional terrain map missing. Using biome fallback for " + path);
                    valid = false;
                    continue;
                }
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (!importer) throw new InvalidDataException(path);
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = kind == "Albedo";
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.alphaIsTransparency = false;
                importer.mipmapEnabled = true;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Trilinear;
                if (AssetDatabase.WriteImportSettingsIfDirty(path)) AssetDatabase.ImportAsset(path);
            }
            if (valid) available |= 1 << i;
        }
        if (available == 0) return;
        profile.groundAlbedoArray = MakeArray("Albedo", available, size);
        profile.groundNormalArray = MakeArray("Normal", available, size);
        profile.groundMaskArray = MakeArray("Mask", available, size);
        profile.groundAvailableMask = available;
        profile.groundVariantMode = CampaignSurfaceVariantMode.ContinuousBlend;
        foreach (Biome biome in Enum.GetValues(typeof(Biome)))
            if (!profile.biomeGroundMaterials.Exists(entry => entry.biome == biome))
                profile.biomeGroundMaterials.Add(CampaignTerrainStyleProfile.DefaultGroundMaterials(biome));
        foreach (CampaignShoreEnvironment shore in Enum.GetValues(typeof(CampaignShoreEnvironment)))
            if (!profile.shoreMaterials.Exists(entry => entry.environment == shore))
                profile.shoreMaterials.Add(CampaignTerrainStyleProfile.DefaultShoreMaterial(shore));
        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssetIfDirty(profile);
        Debug.Log("Built campaign terrain arrays. Available slice mask " + available, profile);
    }

    // Read the supplied tangent-space XY directly. This avoids platform-dependent
    // normal swizzling.
    static Texture2DArray MakeArray(string kind, int available, int size)
    {
        bool linear = kind != "Albedo";
        TextureFormat format = kind == "Normal" ? TextureFormat.BC5 : TextureFormat.BC7;
        var array = new Texture2DArray(size, size, Names.Length, format, true, linear)
        {
            name = "CampaignGround" + kind, wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Trilinear, anisoLevel = 2
        };
        for (int slice = 0; slice < Names.Length; slice++)
        {
            if ((available & (1 << slice)) == 0) continue;
            string path = Pack + Names[slice] + "_" + kind + ".png";
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear);
            try
            {
                if (!ImageConversion.LoadImage(tex, File.ReadAllBytes(path)) || tex.width < size || tex.height != tex.width || !Mathf.IsPowerOfTwo(tex.width))
                    throw new InvalidDataException("Expected a square power-of-two PNG at least as large as the array at " + path);
                int firstMip = Mathf.RoundToInt(Mathf.Log(tex.width / size, 2f));
                tex.Apply(true, false);
                EditorUtility.CompressTexture(tex, format, TextureCompressionQuality.Normal);
                for (int mip = 0; mip < array.mipmapCount; mip++)
                    array.SetPixelData(tex.GetPixelData<byte>(mip + firstMip), mip, slice);
            }
            finally { UnityEngine.Object.DestroyImmediate(tex); }
        }
        array.Apply(false, false);
        string asset = Output + array.name + ".asset";
        var previous = AssetDatabase.LoadAssetAtPath<Texture2DArray>(asset);
        if (previous == null) AssetDatabase.CreateAsset(array, asset);
        else
        {
            EditorUtility.CopySerialized(array, previous);
            UnityEngine.Object.DestroyImmediate(array);
            array = previous;
        }
        EditorUtility.SetDirty(array);
        AssetDatabase.SaveAssetIfDirty(array);
        return array;
    }
}
