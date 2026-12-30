
using UnityEngine;
using System.Collections.Generic;
#if UNITY_EDITOR
using UnityEditor;
#endif

[CreateAssetMenu(fileName = "CultureTreeBackgroundData", menuName = "Data/Culture Tree Background Data")]
public class CultureTreeBackgroundData : ScriptableObject
{
    [Header("Continuous Panoramic Segments")]
    public TreePanoramaSegment[] segments;
    [Tooltip("Optional pixel offsets and source dimensions for sequential panorama textures.")]
    public TextAsset tileLayout;
    [Min(1)] public float displayHeight = 1024f;
    public bool showEraMarkers;
    [Tooltip("Mural sections reserved for each age group, as fractions of the full panorama width.")]
    public TreeAgeRegion[] ageRegions;
    [Min(0), Tooltip("Space kept free above the research nodes, in mural pixels, so a painted frieze stays visible.")]
    public float nodeAreaTop = 40f;

    public List<TreePanoramaPlacement> GetPlacements()
    {
        return TreePanorama.Resolve(segments, backgroundScale, displayHeight, imageSpacing, tileLayout);
    }

    [Header("Display Settings")]
    [Tooltip("Scale factor for all background images")]
    public float backgroundScale = 1f;

    [Tooltip("Spacing between background images in pixels")]
    public float imageSpacing = 0f;

    [Header("Layout Settings")]
    public Vector2 contentSize = new Vector2(2000f, 1000f);
    public Vector2 defaultNodeSize = new Vector2(200f, 100f);

#if UNITY_EDITOR
    [MenuItem("Tools/Culture Tree/Create Background Data Asset")]
    public static void CreateBackgroundDataAsset()
    {
        CultureTreeBackgroundData asset = ScriptableObject.CreateInstance<CultureTreeBackgroundData>();
        asset.contentSize = new Vector2(2000f, 1000f);
        asset.defaultNodeSize = new Vector2(200f, 100f);

        string path = "Assets/Data/CultureTreeBackgroundData.asset";
        string directory = System.IO.Path.GetDirectoryName(path);
        if (!System.IO.Directory.Exists(directory))
        {
            System.IO.Directory.CreateDirectory(directory);
        }

        AssetDatabase.CreateAsset(asset, path);
        AssetDatabase.SaveAssets();

        EditorUtility.FocusProjectWindow();
        Selection.activeObject = asset;
}
#endif

    /// <summary>
    /// Get the background sprite for a specific age
    /// </summary>
    public Sprite GetBackgroundForAge(TechAge age)
    {
        return TreePanorama.SpriteForAge(GetPlacements(), ageRegions, age);
    }

    /// <summary>
    /// Get all background sprites in age order
    /// </summary>
    public Sprite[] GetAllBackgroundsInOrder()
    {
        var backgrounds = new List<Sprite>();
        foreach (var placement in GetPlacements()) backgrounds.Add(placement.sprite);
        return backgrounds.ToArray();
    }

    /// <summary>
    /// Get the width (in pixels) for a specific age background, scaled
    /// </summary>
    public float GetWidthForAge(TechAge age)
    {
        return TreePanorama.AgeWidth(GetPlacements(), age, ageRegions);
    }

    /// <summary>
    /// Calculate total width of all backgrounds
    /// </summary>
    public float GetTotalWidth()
    {
        return TreePanorama.Size(GetPlacements()).x;
    }

    /// <summary>
    /// Get the X position where a specific age should start
    /// </summary>
    public float GetAgeStartPosition(TechAge targetAge)
    {
        return TreePanorama.AgeStart(GetPlacements(), targetAge, ageRegions);
    }
}
