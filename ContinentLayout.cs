using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Where the continents of a Standard or Large Continents world lie. All of them are placed together: many arrangements are
/// drawn by chance, the one with the widest seas between its continents is taken, and those still too close drift apart. The map has no edge to the west and
/// east, so no part of it is preferred.
/// </summary>
public static class ContinentLayout
{
    /// <summary>World 0 is the Old World, 1 the New World and 2 the small second New World.</summary>
    public struct Spot
    {
        public int world, width, height;
        public Vector2Int center;
    }

    private const int Arrangements = 60;     // more would make all worlds alike: two neat rows of continents
    private const float SecondWorldSize = 0.58f;
    private const float RowHeight = 0.866f; // rows of hexes lie closer together than columns

    public static bool Covers(int landPreset) => landPreset == 2 || landPreset == 3;

    public static List<Spot> Plan(int seed, int mapWidth, int mapHeight, int oldWorld, int newWorld, bool secondNewWorld,
        int minWidth, int maxWidth, int minHeight, int maxHeight, float landShare)
    {
        var random = new System.Random(seed);
        float Between(float low, float high) => low + (high - low) * (float)random.NextDouble();

        var spots = new List<Spot>();
        for (int i = 0; i < oldWorld; i++) Add(0, Between(0.85f, 1.2f));
        for (int i = 0; i < newWorld; i++) Add(1, Between(0.72f, 1.05f));
        if (secondNewWorld) Add(2, SecondWorldSize);
        if (spots.Count == 0) return spots;

        void Add(int world, float size) => spots.Add(new Spot
        {
            world = world,
            width = Mathf.Clamp(Mathf.RoundToInt(random.Next(minWidth, maxWidth + 1) * size), 5, mapWidth),
            height = Mathf.Clamp(Mathf.RoundToInt(random.Next(minHeight, maxHeight + 1) * size), 5, mapHeight),
        });

        // How far each continent will reach once the land has been raised to its full share.
        float area = 0f;
        foreach (var spot in spots) area += spot.width * spot.height;
        var reach = new float[spots.Count];
        for (int i = 0; i < reach.Length; i++)
            reach[i] = Mathf.Sqrt(landShare * mapWidth * mapHeight * RowHeight * spots[i].width * spots[i].height / area / Mathf.PI);

        // What is stamped is only the core of a continent. It has to leave room for the sea around it.
        for (int i = 0; i < reach.Length; i++)
        {
            var spot = spots[i];
            float shrink = Mathf.Min(1f, 0.72f * reach[i] / (0.25f * (spot.width + spot.height * RowHeight)));
            spot.width = Mathf.Max(5, Mathf.RoundToInt(spot.width * shrink));
            spot.height = Mathf.Max(5, Mathf.RoundToInt(spot.height * shrink));
            spots[i] = spot;
        }

        float Margin(int i) => Mathf.Min(0.42f * mapHeight, reach[i] * 0.8f / RowHeight + 3f);
        // From the first to the second, the short way around the world, in columns.
        Vector2 Way(Vector2 from, Vector2 to)
        {
            float x = to.x - from.x;
            if (x > mapWidth * 0.5f) x -= mapWidth; else if (x < -mapWidth * 0.5f) x += mapWidth;
            return new Vector2(x, (to.y - from.y) * RowHeight);
        }
        float Sea(int i, int k, Vector2 way) =>
            way.magnitude - reach[i] - reach[k] - (spots[i].world != spots[k].world ? 4f : 0f); // between worlds has to lie an ocean

        var centers = new Vector2[spots.Count];
        var best = new Vector2[spots.Count];
        float bestScore = float.NegativeInfinity;
        for (int a = 0; a < Arrangements; a++)
        {
            for (int i = 0; i < centers.Length; i++)
            {
                float margin = Margin(i);
                centers[i] = new Vector2(Between(0f, mapWidth), Between(margin, mapHeight - 1 - margin));
            }
            float narrowest = float.MaxValue, seas = 0f;
            int pairs = 0;
            for (int i = 0; i < centers.Length; i++)
                for (int k = i + 1; k < centers.Length; k++)
                {
                    float sea = Sea(i, k, Way(centers[i], centers[k]));
                    narrowest = Mathf.Min(narrowest, sea);
                    seas += Mathf.Min(sea, 12f);
                    pairs++;
                }
            float score = narrowest + (pairs > 0 ? 0.35f * seas / pairs : 0f);
            if (score <= bestScore) continue;
            bestScore = score;
            centers.CopyTo(best, 0);
        }
        float wantedSea = Mathf.Max(6f, mapWidth / 15f);
        for (int step = 0; step < 80; step++)
            for (int i = 0; i < best.Length; i++)
                for (int k = i + 1; k < best.Length; k++)
                {
                    Vector2 way = Way(best[i], best[k]);
                    float missing = wantedSea - Sea(i, k, way);
                    if (missing <= 0f) continue;
                    way = (way.sqrMagnitude > 0.01f ? way.normalized : Vector2.right) * (missing * 0.12f);
                    way.y /= RowHeight;
                    best[i] = Kept(i, best[i] - way);
                    best[k] = Kept(k, best[k] + way);
                }
        Vector2 Kept(int i, Vector2 at) => new Vector2(Mathf.Repeat(at.x, mapWidth), Mathf.Clamp(at.y, Margin(i), mapHeight - 1 - Margin(i)));

        for (int i = 0; i < spots.Count; i++)
        {
            var spot = spots[i];
            spot.center = new Vector2Int((int)best[i].x % mapWidth, Mathf.Clamp(Mathf.RoundToInt(best[i].y), 0, mapHeight - 1));
            spots[i] = spot;
        }
        return spots;
    }
}
