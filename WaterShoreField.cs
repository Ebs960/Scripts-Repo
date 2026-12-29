using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Distance from open water to the nearest shore, in hex radii. It decides the color, opacity and foam
/// of every sea and lake, so they shade exactly like the rivers, whose mesh carries the same measure.
/// River channels count as water, so no shoreline crosses a mouth. Seas additionally darken toward
/// open ocean.
/// </summary>
public static class WaterShoreField
{
    /// <summary>Distances are exact up to here, because land further than two tiles away is never closer.</summary>
    public const float MaximumDistance = 2.5f;
    private const float ApothemRatio = 0.8660254f;

    /// <summary>
    /// Samples texel centers over one horizontal period and the full map height, row by row from the
    /// lowest X and Z. Land is 0.
    /// </summary>
    public static float[] Build(HexGrid grid, IReadOnlyDictionary<int, HexTileData> tiles, RiverCourseMap courses,
        float riverHalfWidth, int width, int height)
    {
        HexGridLookupData lookup = grid.GetLookupData();
        float radius = lookup.s;
        float left = lookup.offsetX - radius * ApothemRatio;
        float stepX = grid.HorizontalPeriod / width;
        float stepZ = (lookup.maxZCorner - lookup.minZCorner) / height;

        bool[] stillWater = new bool[grid.TileCount];
        for (int i = 0; i < stillWater.Length; i++)
            stillWater[i] = tiles.TryGetValue(i, out HexTileData tile) &&
                            (tile.waterType == TileWaterType.Ocean || tile.waterType == TileWaterType.Lake);
        Vector2[][] landOffsets = CollectNearbyLand(grid, stillWater);

        var result = new float[width * height];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            var world = new Vector3(left + (x + 0.5f) * stepX, 0f, lookup.minZCorner + (y + 0.5f) * stepZ);
            int tileIndex = grid.GetTileAtPosition(world);
            float distance = MaximumDistance;
            if (tileIndex >= 0)
            {
                Vector3 center = grid.tileCenters[tileIndex];
                var local = new Vector2(world.x - center.x, world.z - center.z);
                local.x -= grid.HorizontalPeriod * Mathf.Round(local.x / grid.HorizontalPeriod);
                // Positive inside a river channel: how far its bank is.
                float channel = courses != null && courses.TrySample(tileIndex, local, out RiverCourseMap.Sample river)
                    ? riverHalfWidth - river.distance
                    : float.NegativeInfinity;
                if (!stillWater[tileIndex]) distance = Mathf.Max(0f, channel) / radius;
                else
                {
                    foreach (Vector2 land in landOffsets[tileIndex])
                        distance = Mathf.Min(distance, DistanceToHex(local - land, radius) / radius);
                    distance = Mathf.Max(distance, Mathf.Min(MaximumDistance, channel / radius));
                }
            }
            result[y * width + x] = distance;
        }
        return result;
    }

    /// <summary>
    /// How far out to sea each texel lies: 0 over the coast, 1 over open ocean, blended smoothly between
    /// tiles. Covers the same area as <see cref="Build"/>, and needs far fewer texels.
    /// </summary>
    public static float[] BuildOpenOcean(HexGrid grid, IReadOnlyDictionary<int, HexTileData> tiles, int width, int height)
    {
        HexGridLookupData lookup = grid.GetLookupData();
        float radius = lookup.s;
        float left = lookup.offsetX - radius * ApothemRatio;
        float stepX = grid.HorizontalPeriod / width;
        float stepZ = (lookup.maxZCorner - lookup.minZCorner) / height;
        // Second-ring tile centers are never closer than two radii, so the blend has no seams.
        float reach = radius * 1.9f;

        var result = new float[width * height];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            var world = new Vector3(left + (x + 0.5f) * stepX, 0f, lookup.minZCorner + (y + 0.5f) * stepZ);
            int tileIndex = grid.GetTileAtPosition(world);
            if (tileIndex < 0) continue;
            float sum = 0f, weight = 0f;
            Accumulate(tileIndex);
            foreach (int neighbor in grid.neighbors[tileIndex]) Accumulate(neighbor);
            if (weight > 0f) result[y * width + x] = sum / weight;

            void Accumulate(int index)
            {
                if (!tiles.TryGetValue(index, out HexTileData tile) || tile.waterType != TileWaterType.Ocean) return;
                float dx = world.x - grid.tileCenters[index].x, dz = world.z - grid.tileCenters[index].z;
                dx -= grid.HorizontalPeriod * Mathf.Round(dx / grid.HorizontalPeriod);
                float near = Mathf.Max(0f, 1f - Mathf.Sqrt(dx * dx + dz * dz) / reach);
                near *= near;
                weight += near;
                sum += near * (tile.biome == Biome.Ocean ? 1f : tile.biome == Biome.Seas ? 0.45f : 0f);
            }
        }
        return result;
    }

    /// <summary>Signed distance to the rendered waterline in hex radii: positive on land, negative underwater.</summary>
    public static float[] BuildLandBank(HexGrid grid, IReadOnlyDictionary<int, HexTileData> tiles,
        RiverCourseMap courses, Func<float, float> riverWaterlineRadius, int width, int height)
    {
        HexGridLookupData lookup = grid.GetLookupData();
        float radius = lookup.s;
        float left = lookup.offsetX - radius * ApothemRatio;
        float stepX = grid.HorizontalPeriod / width;
        float stepZ = (lookup.maxZCorner - lookup.minZCorner) / height;
        var result = new float[width * height];

        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            var world = new Vector3(left + (x + 0.5f) * stepX, 0f, lookup.minZCorner + (y + 0.5f) * stepZ);
            int index = grid.GetTileAtPosition(world);
            float distance = MaximumDistance;
            if (index >= 0 && tiles.TryGetValue(index, out HexTileData tile))
            {
                Vector3 center = grid.tileCenters[index];
                var local = new Vector2(world.x - center.x, world.z - center.z);
                local.x -= grid.HorizontalPeriod * Mathf.Round(local.x / grid.HorizontalPeriod);

                bool stillWater = tile.waterType == TileWaterType.Ocean || tile.waterType == TileWaterType.Lake;
                if (stillWater)
                {
                    float distanceToLand = MaximumDistance;
                    foreach (int neighbor in grid.neighbors[index])
                    {
                        if (!tiles.TryGetValue(neighbor, out HexTileData other)
                            || !other.isLand || other.isLake || other.isRiver)
                            continue;
                        Vector3 delta = grid.tileCenters[neighbor] - center;
                        delta.x -= grid.HorizontalPeriod * Mathf.Round(delta.x / grid.HorizontalPeriod);
                        distanceToLand = Mathf.Min(distanceToLand,
                            DistanceToHex(local - new Vector2(delta.x, delta.z), radius) / radius);
                    }
                    distance = -distanceToLand;
                }
                else
                {
                    if (courses != null && courses.TrySample(index, local, out RiverCourseMap.Sample river))
                        distance = Mathf.Min(distance,
                            (river.distance - riverWaterlineRadius(river.waterY)) / radius);

                    foreach (int neighbor in grid.neighbors[index])
                    {
                        if (!tiles.TryGetValue(neighbor, out HexTileData other)
                            || (other.waterType != TileWaterType.Ocean && other.waterType != TileWaterType.Lake))
                            continue;
                        Vector3 delta = grid.tileCenters[neighbor] - center;
                        delta.x -= grid.HorizontalPeriod * Mathf.Round(delta.x / grid.HorizontalPeriod);
                        distance = Mathf.Min(distance,
                            DistanceToHex(local - new Vector2(delta.x, delta.z), radius) / radius);
                    }
                }
            }
            result[y * width + x] = distance;
        }
        return result;
    }

    /// <summary>For every water tile, the offsets of all land tiles within two steps.</summary>
    private static Vector2[][] CollectNearbyLand(HexGrid grid, bool[] stillWater)
    {
        var result = new Vector2[grid.TileCount][];
        var visited = new HashSet<int>();
        var offsets = new List<Vector2>();
        for (int i = 0; i < result.Length; i++)
        {
            if (!stillWater[i]) continue;
            visited.Clear();
            offsets.Clear();
            foreach (int near in grid.neighbors[i])
            {
                visited.Add(near);
                foreach (int far in grid.neighbors[near]) visited.Add(far);
            }
            foreach (int candidate in visited)
            {
                if (stillWater[candidate]) continue;
                Vector3 delta = grid.tileCenters[candidate] - grid.tileCenters[i];
                delta.x -= grid.HorizontalPeriod * Mathf.Round(delta.x / grid.HorizontalPeriod);
                offsets.Add(new Vector2(delta.x, delta.z));
            }
            result[i] = offsets.ToArray();
        }
        return result;
    }

    /// <summary>Distance from a point to a pointy-top hex centered on the origin, 0 inside it.</summary>
    public static float DistanceToHex(Vector2 point, float radius)
    {
        // Folded into one sector, with the flat right-hand edge turned to face up.
        var p = new Vector2(Mathf.Abs(point.y), Mathf.Abs(point.x));
        float fold = 2f * Mathf.Min(-ApothemRatio * p.x + 0.5f * p.y, 0f);
        p -= new Vector2(-ApothemRatio * fold, 0.5f * fold);
        float above = p.y - radius * ApothemRatio;
        if (above <= 0f) return 0f;
        float beside = p.x - Mathf.Clamp(p.x, -radius * 0.5f, radius * 0.5f);
        return Mathf.Sqrt(beside * beside + above * above);
    }
}
