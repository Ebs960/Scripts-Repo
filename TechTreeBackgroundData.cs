using UnityEngine;
using System.Collections.Generic;

[CreateAssetMenu(fileName = "TechTreeBackgroundData", menuName = "Data/Tech Tree Background Data")]
public class TechTreeBackgroundData : ScriptableObject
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
    
    /// <summary>
    /// Get the background sprite for a specific age
    /// </summary>
    public Sprite GetBackgroundForAge(TechAge age)
    {
        return TreePanorama.SpriteForAge(GetPlacements(), ageRegions, age);
    }
    
    /// <summary>
    /// Get all background images in age order
    /// </summary>
    public Sprite[] GetAllBackgroundsInOrder()
    {
        var backgrounds = new List<Sprite>();
        foreach (var placement in GetPlacements()) backgrounds.Add(placement.sprite);
        return backgrounds.ToArray();
    }
    
    /// <summary>
    /// Get the width for a specific age background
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
