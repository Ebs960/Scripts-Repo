using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public class CampaignTerrainTests
{
    static HexGrid Grid()
    {
        var g = new HexGrid();
        g.GenerateFlatGrid(24, 16, 240, 200);
        return g;
    }

    static Dictionary<int, HexTileData> Plains(HexGrid g) => Enumerable.Range(0, g.TileCount)
        .ToDictionary(i => i, i => new HexTileData { isLand = true, isPassable = true, biome = Biome.Plains, elevation = 1f });

    [Test]
    public void CliffGenerationIsDeterministicAndPreservesRoutes()
    {
        var g = Grid();
        var data = Plains(g);
        foreach (var p in data)
        {
            if (p.Key % 3 != 0) continue;
            p.Value.isHill = true;
            p.Value.elevation = 3f;
            p.Value.elevationTier = ElevationTier.Hill;
        }
        data[2].isRiver = true;
        void Generate() => CampaignCliffGenerator.Generate(g, data, 43891, .3f, .3f, .65f, 2, .25f, 0);
        Generate();
        int[] masks = data.Values.Select(t => (int)t.cliffEdgeMask).ToArray();
        float share = data.Values.Count(t => t.isHill && t.cliffEdgeMask != 0) / (float)data.Values.Count(t => t.isHill);
        Assert.That(share, Is.InRange(.25f, .35f));
        Assert.That(data[2].cliffEdgeMask, Is.Zero);
        Generate();
        CollectionAssert.AreEqual(masks, data.Values.Select(t => (int)t.cliffEdgeMask));
        var open = new Queue<int>();
        var seen = new HashSet<int> { 0 };
        open.Enqueue(0);
        while (open.Count > 0)
        {
            int i = open.Dequeue();
            int blocked = 0;
            foreach (int n in g.neighbors[i])
            {
                int dir = HexEdgeTraversal.GetDirection(g.tileCenters[i], g.tileCenters[n], g.HorizontalPeriod);
                bool cliff = HexEdgeTraversal.HasCliff(data[i], dir);
                Assert.That(HexEdgeTraversal.HasCliff(data[n], (dir + 3) % 6), Is.EqualTo(cliff));
                if (cliff)
                {
                    blocked++;
                    Assert.That(HexEdgeTraversal.IsHigherSide(data[i], dir), Is.EqualTo(data[i].elevation > data[n].elevation));
                }
                else if (seen.Add(n)) open.Enqueue(n);
            }
            Assert.That(blocked, Is.LessThanOrEqualTo(2));
        }
        Assert.That(seen.Count, Is.EqualTo(g.TileCount));
    }

    [Test]
    public void NoCliffsOnLandBridgesOrSoleLanding()
    {
        var g = Grid();
        var data = Plains(g);
        foreach (var t in data.Values) t.isMountain = true;
        int a = 24, b = 25;
        data[a].isMountain = data[b].isMountain = false;
        data[a].isHill = true;
        data[a].elevation = 3;
        CampaignCliffGenerator.Generate(g, data, 10, 1, .1f, 1, 6, 1, 1);
        Assert.That(data[a].cliffEdgeMask, Is.Zero);
        data[b].isLand = false;
        data[b].waterType = TileWaterType.Ocean;
        CampaignCliffGenerator.Generate(g, data, 10, 1, .1f, 1, 6, 1, 1);
        Assert.That(data[a].cliffEdgeMask, Is.Zero);
    }

    [Test]
    public void WrappedSaveRepairAndLegacyLoading()
    {
        var g = Grid();
        var data = Plains(g);
        int a = 47, b = 24;
        int[] masks = new int[g.TileCount];
        masks[a] = 1;
        data[a].elevation = 4;
        HexEdgeTraversal.RestoreMasks(g, data, masks, null);
        Assert.That(HexEdgeTraversal.IsHigherSide(data[a], 0), Is.True);
        Assert.That(HexEdgeTraversal.HasCliff(data[b], 3), Is.True);
        Assert.That(HexEdgeTraversal.IsHigherSide(data[b], 3), Is.False);
        HexEdgeTraversal.RestoreMasks(g, data, null, null);
        Assert.That(data[a].cliffEdgeMask | data[b].cliffEdgeMask, Is.Zero);
    }

    [Test]
    public void WrappedControlUpdateMatchesRebuild()
    {
        var g = Grid();
        var values = new Vector4[g.TileCount];
        using var env = new EnvironmentControlMap(g, 4, true, i => values[i]);
        env.Build();
        values[48] = Vector4.one;
        env.UpdateTile(48);
        var center = g.tileCenters[48];
        var sample = env.Sample(center.x, center.z);
        Assert.That(sample.y, Is.GreaterThan(.6f));
        Assert.That(env.Sample(center.x + g.HorizontalPeriod, center.z).y, Is.EqualTo(sample.y).Within(.0001f));
        var pixels = env.Texture.GetPixels32();
        env.Build();
        CollectionAssert.AreEqual(pixels, env.Texture.GetPixels32());
    }

    [Test]
    public void WrappedCliffFacesMeetTerrainAndUseRockVertices()
    {
        var g = Grid();
        var host = new GameObject("Cliff test");
        host.SetActive(false);
        var style = ScriptableObject.CreateInstance<CampaignTerrainStyleProfile>();
        try
        {
            var generator = host.AddComponent<PlanetGenerator>();
            generator.data = Plains(g);
            int a = 119, b = 96;
            generator.data[a].elevation = 4;
            generator.data[a].isHill = true;
            generator.data[a].elevationTier = ElevationTier.Hill;
            Assert.That(HexEdgeTraversal.SetCliffBetween(g, generator.data, a, b), Is.True);
            var manager = host.AddComponent<HexMapChunkManager>();
            void Set(string name, object value) => typeof(HexMapChunkManager).GetField(name,
                BindingFlags.NonPublic | BindingFlags.Instance).SetValue(manager, value);
            Set("grid", g); Set("planetGenerator", generator); Set("mapWidth", g.HorizontalPeriod);
            Set("mapHeight", g.MapHeight); Set("campaignTerrainStyle", style);
            var p = g.tileCenters[a] + Vector3.right * g.GetLookupData().s * 0.8660254f;
            float top = manager.SampleRenderedTerrainSurfaceY(a, p.x, p.z);
            float bottom = manager.SampleRenderedTerrainSurfaceY(b, p.x - g.HorizontalPeriod, p.z);
            Assert.That(top - bottom, Is.GreaterThan(0.4f));
            var chunk = host.AddComponent<HexMapChunk>();
            chunk.Initialize(manager, 0, 0, 0);
            chunk.SetTileIndices(new List<int>{a});
            chunk.ForceRefresh();
            var mesh = host.GetComponent<MeshFilter>().sharedMesh;
            var info = new List<Vector4>();
            mesh.GetUVs(1, info);
            Assert.That(info.Any(v => v.x > .95f), Is.True);
            Assert.That(mesh.vertices.All(v => float.IsFinite(v.y)), Is.True);
        }
        finally
        {
            Object.DestroyImmediate(host);
            Object.DestroyImmediate(style);
        }
    }
}
