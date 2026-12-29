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

    [MenuItem("Tools/Campaign Terrain/Build Ground Material Arrays")]
    public static void Build()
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
                }
            }
            if (valid) available |= 1 << i;
        }
        if (available == 0) return;
        profile.groundAlbedoArray = MakeArray("Albedo", available);
        profile.groundNormalArray = MakeArray("Normal", available);
        profile.groundMaskArray = MakeArray("Mask", available);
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
    // normal swizzling. Use the 512 mip to keep all three arrays together under 10 MiB.
    static Texture2DArray MakeArray(string kind, int available)
    {
        bool linear = kind != "Albedo";
        TextureFormat format = kind == "Normal" ? TextureFormat.BC5 : TextureFormat.BC7;
        var array = new Texture2DArray(512, 512, Names.Length, format, true, linear)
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
                if (!ImageConversion.LoadImage(tex, File.ReadAllBytes(path)) || tex.width != 1024 || tex.height != 1024)
                    throw new InvalidDataException("Expected a 1024x1024 PNG at " + path);
                tex.Apply(true, false);
                EditorUtility.CompressTexture(tex, format, TextureCompressionQuality.Normal);
                for (int mip = 0; mip < array.mipmapCount; mip++)
                    array.SetPixelData(tex.GetPixelData<byte>(mip + 1), mip, slice);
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
