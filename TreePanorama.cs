using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

[Serializable]
public class TreePanoramaSegment
{
    public Sprite sprite;
    public TechAge startAge;
    public TechAge endAge;
    [Tooltip("Unscaled display width. Zero derives width from the shared display height and sprite aspect ratio.")]
    [Min(0)] public float displayWidth;
}

[Serializable]
public class TreeAgeRegion
{
    public TechAge startAge;
    public TechAge endAge;
    [Tooltip("Left edge as a fraction of the full panorama width.")]
    [Range(0, 1)] public float xStart;
    [Tooltip("Right edge as a fraction of the full panorama width.")]
    [Range(0, 1)] public float xEnd = 1;

    public bool Contains(TechAge age) => age >= startAge && age <= endAge;
}

public struct TreePanoramaPlacement
{
    public Sprite sprite;
    public TechAge startAge;
    public TechAge endAge;
    public Rect rect;
}

public static class TreePanorama
{
    public const float LogicalHeight = 1360f;

    [Serializable] sealed class TileLayout
    {
        public int layoutWidth, layoutHeight;
        public Tile[] tiles;
    }

    [Serializable] sealed class Tile
    {
        public string file;
        public int x, width, height;
        /// <summary>Encoded image size when it differs from the displayed width and height; zero means the same.</summary>
        public int textureWidth, textureHeight;
    }

    private static List<TreePanoramaPlacement> ResolveTiled(IEnumerable<TreePanoramaSegment> segments, TextAsset json)
    {
        var result = new List<TreePanoramaPlacement>();
        var layout = JsonUtility.FromJson<TileLayout>(json.text);
        if (layout?.tiles == null || layout.layoutWidth < 1 || layout.layoutHeight < 1 || segments == null)
            return result;
        var sprites = new Dictionary<string,Sprite>(StringComparer.OrdinalIgnoreCase);
        foreach (var segment in segments)
            if (segment != null && segment.sprite) sprites[segment.sprite.name] = segment.sprite;
        int nextX = 0;
        float scale = LogicalHeight / layout.layoutHeight;
        foreach (var tile in layout.tiles.Where(item => item != null).OrderBy(item => item.x))
        {
            int pixelWidth = tile.textureWidth > 0 ? tile.textureWidth : tile.width;
            int pixelHeight = tile.textureHeight > 0 ? tile.textureHeight : tile.height;
            if (tile.x != nextX || tile.width < 1 || tile.height != layout.layoutHeight ||
                !sprites.TryGetValue(System.IO.Path.GetFileNameWithoutExtension(tile.file ?? ""), out var sprite) ||
                Mathf.RoundToInt(sprite.rect.width) != pixelWidth || Mathf.RoundToInt(sprite.rect.height) != pixelHeight)
            {
                Debug.LogError($"[TreePanorama] Invalid or missing tile {tile.file} in {json.name}.",json);
                return new List<TreePanoramaPlacement>();
            }
            result.Add(new TreePanoramaPlacement { sprite = sprite,
                rect = new Rect(tile.x * scale, 0, tile.width * scale, LogicalHeight) });
            nextX += tile.width;
        }
        if (nextX == layout.layoutWidth) return result;
        Debug.LogError($"[TreePanorama] {json.name} tiles cover {nextX} of {layout.layoutWidth} pixels.",json);
        return new List<TreePanoramaPlacement>();
    }

    public static Sprite SpriteForAge(IList<TreePanoramaPlacement> placements, IList<TreeAgeRegion> regions, TechAge age)
    {
        float x = AgeStart(placements,age,regions) + AgeWidth(placements,age,regions) * 0.5f;
        foreach (var placement in placements)
            if (x >= placement.rect.xMin && x < placement.rect.xMax) return placement.sprite;
        return null;
    }
    public static List<TreePanoramaPlacement> Resolve(IEnumerable<TreePanoramaSegment> segments,
        float scale, float height, float spacing, TextAsset layout = null)
    {
        if (layout) return ResolveTiled(segments,layout);
        var result = new List<TreePanoramaPlacement>();
        float currentX = 0;
        scale = Mathf.Max(0.01f, scale);
        if (segments == null) return result;
        foreach (var segment in segments.Where(item => item != null && item.sprite != null)
                     .OrderBy(item => (int)item.startAge))
        {
            float aspect = segment.sprite.rect.width / Mathf.Max(1, segment.sprite.rect.height);
            float width = segment.displayWidth > 0 ? segment.displayWidth : Mathf.Max(1, height) * aspect;
            result.Add(new TreePanoramaPlacement
            {
                sprite = segment.sprite, startAge = segment.startAge,
                endAge = (TechAge)Mathf.Max((int)segment.startAge, (int)segment.endAge),
                rect = new Rect(currentX, 0, width * scale, width / aspect * scale)
            });
            currentX += width * scale;
        }
        return result;
    }

    // Murals taller than the tree are cropped equally at the top and bottom instead of being stretched.
    private static float CropOffset(TreePanoramaPlacement placement) => Mathf.Max(0f, (placement.rect.height - LogicalHeight) * 0.5f);

    public static Vector2 Size(IList<TreePanoramaPlacement> placements)
    {
        Vector2 size = Vector2.zero;
        foreach (var placement in placements)
        {
            size.x = Mathf.Max(size.x, placement.rect.xMax);
            size.y = Mathf.Max(size.y, placement.rect.height);
        }
        return size;
    }

    public static TreeAgeRegion FindRegion(IList<TreeAgeRegion> regions, TechAge age)
    {
        if (regions == null) return null;
        foreach (var region in regions)
            if (region != null && region.Contains(age) && region.xEnd > region.xStart) return region;
        return null;
    }

    public static float AgeStart(IList<TreePanoramaPlacement> placements, TechAge age, IList<TreeAgeRegion> regions = null)
    {
        var region = FindRegion(regions, age);
        if (region != null && placements.Count > 0)
        {
            float width = Size(placements).x;
            float ageFraction = (float)TechAges.IndexInRange(region.startAge, age) / TechAges.CountInRange(region.startAge, region.endAge);
            return width * Mathf.Lerp(region.xStart, region.xEnd, ageFraction);
        }
        foreach (var placement in placements)
        {
            if (age < placement.startAge) return placement.rect.x;
            if (age <= placement.endAge)
                return placement.rect.x + placement.rect.width * TechAges.IndexInRange(placement.startAge, age) /
                    TechAges.CountInRange(placement.startAge, placement.endAge);
        }
        return Size(placements).x;
    }

    public static float AgeWidth(IList<TreePanoramaPlacement> placements, TechAge age, IList<TreeAgeRegion> regions = null)
    {
        var region = FindRegion(regions, age);
        if (region != null && placements.Count > 0)
            return Size(placements).x * (region.xEnd - region.xStart) / TechAges.CountInRange(region.startAge, region.endAge);
        foreach (var placement in placements)
            if (age >= placement.startAge && age <= placement.endAge)
                return placement.rect.width / TechAges.CountInRange(placement.startAge, placement.endAge);
        return 300;
    }

    public static RectTransform Render(RectTransform content, IList<TreePanoramaPlacement> placements, bool showEraMarkers = false, Image savedImage = null)
    {
        if (content == null) return null;
        if (placements == null) placements = new List<TreePanoramaPlacement>();
        if (placements.Count == 0)
            Debug.LogError($"[TreePanorama] No panoramic sprite configured for '{content.name}'. Research nodes remain available.", content);
        bool useSavedImage = savedImage != null && placements.Count == 1;
        if (savedImage != null)
        {
            savedImage.gameObject.SetActive(useSavedImage);
            if (useSavedImage)
            {
                var placement = placements[0];
                var rect = savedImage.rectTransform;
                rect.SetParent(content, false);
                rect.SetAsFirstSibling();
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
                rect.localScale = Vector3.one;
                rect.anchoredPosition = new Vector2(placement.rect.x, CropOffset(placement));
                rect.sizeDelta = placement.rect.size;
                savedImage.sprite = placement.sprite;
                savedImage.material = null;
                savedImage.color = Color.white;
                savedImage.type = Image.Type.Simple;
                savedImage.preserveAspect = true;
                savedImage.raycastTarget = false;
            }
        }
        RectTransform container = useSavedImage
            ? savedImage.rectTransform : RenderSegments(content, placements);
        return container;
    }

    private static RectTransform RenderSegments(RectTransform content, IList<TreePanoramaPlacement> placements)
    {
        var container = new GameObject("BackgroundContainer", typeof(RectTransform)).GetComponent<RectTransform>();
        container.SetParent(content, false);
        container.anchorMin = container.anchorMax = container.pivot = new Vector2(0, 1);
        container.sizeDelta = Size(placements);
        container.SetAsFirstSibling();
        foreach (var placement in placements)
        {
            var image = new GameObject("Background_" + placement.startAge + "_" + placement.endAge,
                typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            var rect = image.rectTransform;
            rect.SetParent(container, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(placement.rect.x, CropOffset(placement));
            rect.sizeDelta = placement.rect.size;
            image.sprite = placement.sprite;
            image.type = Image.Type.Simple;
            // Tiles may be encoded at another aspect ratio than they are displayed at; those must fill their rect.
            Rect source = placement.sprite.rect;
            image.preserveAspect = Mathf.Abs(source.width * placement.rect.height - source.height * placement.rect.width)
                <= 0.01f * source.height * placement.rect.width;
            image.raycastTarget = false;
        }
        return container;
    }

}