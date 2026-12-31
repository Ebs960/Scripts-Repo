using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public sealed class RiverNetworkTests
{
    private const int Columns = 24, Rows = 16;

    private static HexGrid BuildGrid()
    {
        var grid = new HexGrid();
        grid.GenerateFlatGrid(Columns, Rows, 240f, 200f);
        return grid;
    }

    [Test]
    public void RuinVisualGroundingWorksUnderInactivePlanetRoot()
    {
        var parent = new GameObject("Inactive planet");
        parent.SetActive(false);
        var visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
        visual.transform.SetParent(parent.transform, false);
        visual.transform.localScale = new Vector3(3f, 4f, 2f);
        visual.transform.rotation = Quaternion.Euler(0f, 0f, 20f);
        try
        {
            ResourceInstance.GroundVisual(visual.transform, null, 12f, includeInactiveRoot: true);
            parent.SetActive(true);
            Assert.That(visual.GetComponent<MeshRenderer>().bounds.min.y, Is.EqualTo(12f).Within(.001f));
        }
        finally
        {
            Object.DestroyImmediate(parent);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CampaignPlainsRollAcrossTilesWithoutDoublingTheirCenterRelief(bool styled)
    {
        var host = new GameObject("Rolling Campaign Ground"); host.SetActive(false);
        CampaignTerrainStyleProfile profile = null;
        try
        {
            var grid = BuildGrid();
            var generator = host.AddComponent<PlanetGenerator>();
            generator.data = BuildLand(grid);
            var manager = host.AddComponent<HexMapChunkManager>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            void Set(string name, object value) => typeof(HexMapChunkManager).GetField(name, flags).SetValue(manager, value);
            Set("grid", grid); Set("planetGenerator", generator); Set("mapWidth", grid.HorizontalPeriod);
            if (styled)
            {
                profile = ScriptableObject.CreateInstance<CampaignTerrainStyleProfile>();
                Set("campaignTerrainStyle", profile);
            }
            Set("enableSurfaceUndulation", false);
            int reference = Columns * 2 + 3;
            float levelHeight = manager.GetRenderedTerrainWorldY(reference);
            Set("enableSurfaceUndulation", true);
            float minimum = float.MaxValue, maximum = float.MinValue;
            for (int i = Columns; i < grid.TileCount - Columns; i++)
            {
                Vector3 center = grid.tileCenters[i];
                float height = manager.GetRenderedTerrainWorldY(i);
                minimum = Mathf.Min(minimum, height); maximum = Mathf.Max(maximum, height);
                Assert.That(manager.SampleRenderedTerrainSurfaceY(i, center.x, center.z),
                    Is.EqualTo(height).Within(.0001f));
                Assert.That(height - levelHeight, Is.InRange(-.381f, .381f));
                if (i % Columns != Columns - 1)
                    Assert.That(Mathf.Abs(height - manager.GetRenderedTerrainWorldY(i + 1)), Is.LessThan(.5f));
            }
            Assert.That(maximum - minimum, Is.GreaterThan(.08f));
            generator.data[reference].isRiver = true;
            generator.data[reference + 1].isLake = true;
            Assert.That(manager.GetRenderedTerrainWorldY(reference), Is.EqualTo(levelHeight).Within(.0001f));
            Assert.That(manager.GetRenderedTerrainWorldY(reference + 1), Is.EqualTo(levelHeight).Within(.0001f));
        }
        finally
        {
            Object.DestroyImmediate(host);
            if (profile != null) Object.DestroyImmediate(profile);
        }
    }

    [Test]
    public void RegionalReliefVariesPlainsWithoutChangingWaterOrGameplayElevation()
    {
        var host = new GameObject("Regional Campaign Ground"); host.SetActive(false);
        var profile = ScriptableObject.CreateInstance<CampaignTerrainStyleProfile>();
        try
        {
            var grid = BuildGrid();
            var generator = host.AddComponent<PlanetGenerator>();
            generator.data = BuildLand(grid);
            int river = Tile(10, 7);
            generator.data[river].isRiver = true;
            generator.data[river].waterType = TileWaterType.River;
            var manager = host.AddComponent<HexMapChunkManager>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            void Set(string name, object value) => typeof(HexMapChunkManager).GetField(name, flags).SetValue(manager, value);
            Set("grid", grid); Set("planetGenerator", generator); Set("mapWidth", grid.HorizontalPeriod);
            Set("campaignTerrainStyle", profile);
            var resolve = typeof(HexMapChunkManager).GetMethod("ResolveTerrainStyle", flags);
            var waterHeight = typeof(HexMapChunkManager).GetMethod("GetTileWaterSurfaceY", flags);
            float originalBank = manager.GetRenderedTerrainWorldY(river);
            float originalWater = (float)waterHeight.Invoke(manager, new object[] { river, generator.data[river], 0f });

            profile.regionalLandRelief = 3.2f;
            resolve.Invoke(manager, null);
            float minimum = float.MaxValue, maximum = float.MinValue;
            for (int i = Columns; i < grid.TileCount - Columns; i++)
            {
                if (i == river) continue;
                var tile = generator.data[i];
                Vector3 center = grid.tileCenters[i];
                float height = manager.GetRenderedTerrainWorldY(i);
                minimum = Mathf.Min(minimum, height);
                maximum = Mathf.Max(maximum, height);
                Assert.That(height, Is.GreaterThan(generator.SeaLevelWorldY));
                Assert.That(manager.SampleRenderedTerrainSurfaceY(i, center.x, center.z), Is.EqualTo(height).Within(.0001f));
                Assert.That(tile.elevation, Is.EqualTo(1f));
                Assert.That(tile.elevationTier, Is.EqualTo(ElevationTier.Flat));
            }
            Assert.That(maximum - minimum, Is.GreaterThan(1f));
            Assert.That(manager.GetRenderedTerrainWorldY(river), Is.EqualTo(originalBank).Within(.0001f));
            Assert.That((float)waterHeight.Invoke(manager, new object[] { river, generator.data[river], 0f }),
                Is.EqualTo(originalWater).Within(.0001f));
            float repeatHeight = manager.GetRenderedTerrainWorldY(Tile(5, 6));
            resolve.Invoke(manager, null);
            Assert.That(manager.GetRenderedTerrainWorldY(Tile(5, 6)), Is.EqualTo(repeatHeight).Within(.0001f));
        }
        finally
        {
            Object.DestroyImmediate(host);
            Object.DestroyImmediate(profile);
        }
    }

    [Test]
    public void GeographicalReliefUsesGeneratedElevationAndIndependentWaterLevels()
    {
        var host = new GameObject("Geographical terrain"); host.SetActive(false);
        var profile = ScriptableObject.CreateInstance<CampaignTerrainStyleProfile>();
        try
        {
            profile.enableGeographicalElevation = true;
            profile.continentalElevationStrength = 0f;
            profile.regionalElevationStrength = 0f;
            profile.localElevationStrength = 0f;
            profile.generatedElevationInfluence = 4f;
            var grid = BuildGrid();
            var generator = host.AddComponent<PlanetGenerator>();
            generator.data = BuildLand(grid);
            foreach (var tile in generator.data.Values) tile.elevation = 5f;
            int low = Tile(5, 5), high = Tile(10, 5);
            generator.data[high].elevation = 6.5f;
            int ocean = Tile(0, 10), coast = Tile(1, 10);
            generator.data[ocean].isLand = false;
            generator.data[ocean].waterType = TileWaterType.Ocean;
            int river = Tile(15, 10), lake = Tile(19, 10);
            generator.data[river].isRiver = true;
            generator.data[river].waterType = TileWaterType.River;
            generator.data[river].waterElevation = 8f;
            generator.data[river].renderedRiverSurface01 = .7f;
            generator.data[lake].isLand = false;
            generator.data[lake].isLake = true;
            generator.data[lake].waterType = TileWaterType.Lake;
            generator.data[lake].waterElevation = 8f;

            var manager = host.AddComponent<HexMapChunkManager>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            void Set(string name, object value) => typeof(HexMapChunkManager).GetField(name, flags).SetValue(manager, value);
            Set("grid", grid); Set("planetGenerator", generator); Set("mapWidth", grid.HorizontalPeriod);
            Set("campaignTerrainStyle", profile);
            var waterHeight = typeof(HexMapChunkManager).GetMethod("GetTileWaterSurfaceY", flags);
            float Water(int index) => (float)waterHeight.Invoke(manager, new object[] { index, generator.data[index], 0f });

            Assert.That(manager.GetRenderedTerrainWorldY(high) - manager.GetRenderedTerrainWorldY(low), Is.GreaterThan(1f));
            Assert.That(manager.GetRenderedTerrainWorldY(coast), Is.LessThan(manager.GetRenderedTerrainWorldY(low)));
            float riverWater = Water(river);
            Assert.That(Water(lake), Is.GreaterThan(riverWater));
            generator.data[river].elevation += 3f;
            typeof(HexMapChunkManager).GetMethod("ResolveTerrainStyle", flags).Invoke(manager, null);
            Assert.That(Water(river), Is.EqualTo(riverWater).Within(.0001f));
        }
        finally
        {
            Object.DestroyImmediate(host);
            Object.DestroyImmediate(profile);
        }
    }

    [TestCase(10)]
    [TestCase(Columns - 1)]
    public void ModerateTierTransitionsShareCornersIncludingAtWrap(int column)
    {
        var host = new GameObject("Sloping Campaign Ground"); host.SetActive(false);
        var profile = ScriptableObject.CreateInstance<CampaignTerrainStyleProfile>();
        try
        {
            profile.regionalLandRelief = 3.2f;
            profile.smoothLandTransitionLimit = 3.5f;
            var grid = BuildGrid();
            var generator = host.AddComponent<PlanetGenerator>();
            generator.data = BuildLand(grid);
            int left = Tile(column, 7);
            int right = Tile((column + 1) % Columns, 7);
            generator.data[right].elevationTier = ElevationTier.Hill;
            var manager = host.AddComponent<HexMapChunkManager>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            void Set(string name, object value) => typeof(HexMapChunkManager).GetField(name, flags).SetValue(manager, value);
            Set("grid", grid); Set("planetGenerator", generator); Set("mapWidth", grid.HorizontalPeriod);
            Set("campaignTerrainStyle", profile);
            var corner = typeof(HexMapChunkManager).GetMethod("GetSharedCornerWorldY", flags);
            float Height(int tile, int index) => (float)corner.Invoke(manager, new object[] { tile, index });
            Assert.That(Height(left, 0), Is.EqualTo(Height(right, 4)).Within(.0001f));
            Assert.That(Height(left, 1), Is.EqualTo(Height(right, 3)).Within(.0001f));

            profile.smoothLandTransitionLimit = .01f;
            typeof(HexMapChunkManager).GetMethod("ResolveTerrainStyle", flags).Invoke(manager, null);
            Assert.That(Mathf.Abs(Height(left, 0) - Height(right, 4)), Is.GreaterThan(.1f));
        }
        finally
        {
            Object.DestroyImmediate(host);
            Object.DestroyImmediate(profile);
        }
    }

    [TestCase(10)]
    [TestCase(Columns - 1)]
    public void InlandTilesUseBroadLevelTopsAndSoftSharedEdgeTransitions(int column)
    {
        var host = new GameObject("Soft terrace hill"); host.SetActive(false);
        var profile = ScriptableObject.CreateInstance<CampaignTerrainStyleProfile>();
        try
        {
            profile.softTerraceTransitionStart = 0.68f;
            profile.enableHillCrown = false;
            profile.regionalLandRelief = 3.2f;
            profile.smoothLandTransitionLimit = 3.5f;
            var grid = BuildGrid();
            var generator = host.AddComponent<PlanetGenerator>();
            generator.data = BuildLand(grid);
            int hill = Tile(column, 7);
            generator.data[hill].elevationTier = ElevationTier.Hill;
            Vector3 center = grid.tileCenters[hill];
            float radius = grid.GetLookupData().s;
            int neighbor = grid.GetTileAtPosition(center + Vector3.right * radius * 1.05f);
            Assert.That(neighbor, Is.GreaterThanOrEqualTo(0).And.Not.EqualTo(hill));

            var manager = host.AddComponent<HexMapChunkManager>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            void Set(string name, object value) => typeof(HexMapChunkManager).GetField(name, flags).SetValue(manager, value);
            Set("grid", grid); Set("planetGenerator", generator); Set("mapWidth", grid.HorizontalPeriod);
            Set("campaignTerrainStyle", profile); Set("enableSurfaceUndulation", false);

            float innerRadius = radius * (profile.hexTopScale - profile.bevelWidth);
            float apothem = innerRadius * 0.8660254f;
            float baseY = manager.GetRenderedTerrainWorldY(hill);
            float Sample(float fraction) => manager.SampleRenderedTerrainSurfaceY(
                hill, center.x + apothem * fraction, center.z);
            float plateau = Sample(0.5f);
            float transitionStart = Sample(profile.softTerraceTransitionStart);
            float slope = Sample(0.84f);
            float edge = Sample(1f);
            Vector3 neighborCenter = grid.tileCenters[neighbor];
            float neighborBase = manager.GetRenderedTerrainWorldY(neighbor);

            var subdivision = typeof(HexMapChunkManager).GetMethod("GetTopSubdivision", flags);
            Assert.That((int)subdivision.Invoke(manager, new object[] { hill }), Is.GreaterThanOrEqualTo(4));
            Assert.That(plateau, Is.EqualTo(baseY).Within(0.001f));
            Assert.That(transitionStart, Is.EqualTo(baseY).Within(0.001f));
            Assert.That(slope, Is.LessThan(baseY).And.GreaterThan(edge));
            Assert.That(manager.SampleRenderedTerrainSurfaceY(neighbor, neighborCenter.x, neighborCenter.z),
                Is.EqualTo(neighborBase).Within(0.001f));
            float sharedEdgeX = center.x + radius * profile.hexTopScale * 0.8660254f;
            Assert.That(Mathf.Abs(manager.SampleRenderedTerrainSurfaceY(
                neighbor, sharedEdgeX, center.z) -
                manager.SampleRenderedTerrainSurfaceY(hill, sharedEdgeX, center.z)), Is.LessThan(0.001f));
            Assert.That(manager.SampleRenderedTerrainSurfaceY(hill, center.x + grid.HorizontalPeriod, center.z),
                Is.EqualTo(baseY).Within(0.001f));
        }
        finally
        {
            Object.DestroyImmediate(host);
            Object.DestroyImmediate(profile);
        }
    }

    [TestCase(10, false)]
    [TestCase(10, true)]
    [TestCase(Columns - 1, false)]
    [TestCase(Columns - 1, true)]
    public void GeographicMountainEdgesSlopeToSharedLowlandCorners(int column, bool secondMountain)
    {
        var host = new GameObject("Mountain boundary"); host.SetActive(false);
        var profile = ScriptableObject.CreateInstance<CampaignTerrainStyleProfile>();
        try
        {
            profile.enableGeographicalElevation = true;
            var grid = BuildGrid();
            var generator = host.AddComponent<PlanetGenerator>();
            generator.data = BuildLand(grid);
            int mountain = Tile(column, 7);
            int neighbor = Tile((column + 1) % Columns, 7);
            Vector3 center = grid.tileCenters[mountain];
            float radius = grid.GetLookupData().s;
            int lowland = grid.GetTileAtPosition(center + new Vector3(.5f, 0f, -.8660254f) * radius * 1.05f);
            Assert.That(lowland, Is.GreaterThanOrEqualTo(0).And.Not.EqualTo(neighbor));
            generator.data[mountain].elevationTier = ElevationTier.Mountain;
            if (secondMountain) generator.data[neighbor].elevationTier = ElevationTier.Mountain;
            var manager = host.AddComponent<HexMapChunkManager>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            void Set(string name, object value) => typeof(HexMapChunkManager).GetField(name, flags).SetValue(manager, value);
            Set("grid", grid); Set("planetGenerator", generator); Set("mapWidth", grid.HorizontalPeriod);
            Set("campaignTerrainStyle", profile);
            var corner = typeof(HexMapChunkManager).GetMethod("GetSharedCornerWorldY", flags);
            float Height(int tile, int index) => (float)corner.Invoke(manager, new object[] { tile, index });
            float expected = manager.GetRenderedTerrainWorldY(lowland);
            if (!secondMountain) expected = (expected + manager.GetRenderedTerrainWorldY(neighbor)) * .5f;
            Assert.That(Height(mountain, 0), Is.EqualTo(expected).Within(.0001f));
            Assert.That(Height(neighbor, 4), Is.EqualTo(expected).Within(.0001f));
            Assert.That(manager.GetRenderedTerrainWorldY(mountain), Is.GreaterThan(expected));
            for (int i = 1; i < 4; i++)
            {
                float x = center.x + radius * .8660254f;
                float z = center.z + radius * (i / 4f - .5f);
                Assert.That(manager.SampleRenderedTerrainSurfaceY(mountain, x, z),
                    Is.EqualTo(manager.SampleRenderedTerrainSurfaceY(neighbor, x, z)).Within(.001f));
            }
        }
        finally
        {
            Object.DestroyImmediate(host);
            Object.DestroyImmediate(profile);
        }
    }

    [Test]
    public void ContinentsKeepTheirSizeAndMountainCrestsStayInsideThem()
    {
        var grid = BuildGrid();
        var noise = new NoiseSampler(7);
        // Wraps around the seam of the map.
        var center = new Vector2Int(0, 8);
        var stamp = new bool[grid.TileCount];
        for (int i = 0; i < stamp.Length; i++)
        {
            int dx = Mathf.Min(i % Columns, Columns - i % Columns), dy = Mathf.Abs(i / Columns - center.y);
            stamp[i] = dx * dx + dy * dy <= 36;
        }
        int Inner(bool[] land)
        {
            int count = 0;
            for (int i = 0; i < land.Length; i++)
                if (land[i] && grid.neighbors[i].Count == 6 && grid.neighbors[i].TrueForAll(n => land[n])) count++;
            return count;
        }
        bool[] shaped = EarthGeology.Reshape(grid, noise, stamp, center, 6f, 6f, new System.Random(3));
        Assert.That(Inner(shaped), Is.InRange(Inner(stamp), Inner(stamp) + 14)); // filled ponds may add a little
        Assert.That(shaped, Is.Not.EqualTo(stamp));

        var landmass = new List<int>();
        var shore = new int[grid.TileCount];
        for (int i = 0; i < shaped.Length; i++)
        {
            if (!shaped[i]) continue;
            landmass.Add(i);
            shore[i] = grid.neighbors[i].TrueForAll(n => shaped[n]) ? 2 : 1;
        }
        var leading = new float[grid.TileCount];
        var random = new System.Random(5);
        Vector2 drift = EarthGeology.Drift(grid, landmass, random, leading);
        List<int> crest = EarthGeology.Crest(grid, noise, EarthGeology.RangeKind.Leading, landmass, tile => true, shore, leading,
            new int[grid.TileCount], drift, 8, random);
        Assert.That(crest, Is.Not.Null);
        Assert.That(crest.Count, Is.LessThanOrEqualTo(8));
        for (int i = 0; i < crest.Count; i++)
        {
            Assert.That(shore[crest[i]], Is.GreaterThanOrEqualTo(2));
            if (i > 0) Assert.That(grid.neighbors[crest[i]].Contains(crest[i - 1]), Is.True);
        }
    }

    [TestCase(10, 3)]
    [TestCase(Columns - 1, -1)]
    public void AdjacentMountainsShareRidgesAcrossRangeIdsAndWrap(int column, int neighborRange)
    {
        var host = new GameObject("Connected Mountain Range");
        host.SetActive(false);
        var profile = ScriptableObject.CreateInstance<CampaignTerrainStyleProfile>();
        try
        {
            var grid = BuildGrid();
            var generator = host.AddComponent<PlanetGenerator>();
            generator.data = BuildLand(grid);
            var manager = host.AddComponent<HexMapChunkManager>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            void Set(string name, object value) => typeof(HexMapChunkManager).GetField(name, flags).SetValue(manager, value);
            Set("grid", grid); Set("planetGenerator", generator); Set("mapWidth", grid.HorizontalPeriod);
            Set("campaignTerrainStyle", profile);
            int left = Tile(column, 7);
            int right = grid.GetTileAtPosition(grid.tileCenters[left] + Vector3.right * grid.GetLookupData().s * 1.05f);
            Assert.That(right, Is.GreaterThanOrEqualTo(0).And.Not.EqualTo(left));
            foreach (int index in new[] { left, right })
            {
                generator.data[index].elevationTier = ElevationTier.Mountain;
                generator.data[index].mountainRangeId = 2;
                generator.data[index].mountainRangeProfile01 = .6f;
                generator.data[index].visualRelief01 = .6f;
            }
            var corner = typeof(HexMapChunkManager).GetMethod("GetSharedCornerWorldY", flags);
            float Height(int tile, int cornerIndex) => (float)corner.Invoke(manager, new object[] { tile, cornerIndex });
            float connected = Height(left, 0);
            Assert.That(Height(right, 4), Is.EqualTo(connected).Within(.0001f));
            generator.data[right].mountainRangeId = neighborRange;
            Assert.That(Height(left, 0), Is.EqualTo(connected).Within(.0001f));

            float radius = grid.GetLookupData().s;
            Vector3 center = grid.tileCenters[left];
            for (int i = 1; i < 4; i++)
            {
                float x = center.x + radius * .8660254f;
                float z = center.z + radius * (i / 4f - .5f);
                Assert.That(manager.SampleRenderedTerrainSurfaceY(left, x, z),
                    Is.EqualTo(manager.SampleRenderedTerrainSurfaceY(right, x, z)).Within(.001f));
            }

            var samplePeak = typeof(HexMapChunkManager).GetMethod("SampleMountainPeak", flags);
            float Peak(Vector2 local, float radial) => (float)samplePeak.Invoke(manager,
                new object[] { generator.data[left], left, local, radius, radial });
            float summit = Peak(Vector2.zero, 0f);
            Vector2 edge = new Vector2(radius * .8660254f, 0f);
            float saddle = Peak(edge, 1f);
            Assert.That(saddle, Is.GreaterThan(.1f));
            generator.data[right].elevationTier = ElevationTier.Hill;
            Assert.That(Peak(edge, 1f), Is.EqualTo(0f).Within(.0001f));
            Assert.That(Peak(Vector2.zero, 0f), Is.EqualTo(summit).Within(.0001f));
            generator.data[right].elevationTier = ElevationTier.Mountain;
            generator.data[right].isRiver = true;
            Assert.That(Peak(edge, 1f), Is.EqualTo(0f).Within(.0001f));
        }
        finally
        {
            Object.DestroyImmediate(host);
            Object.DestroyImmediate(profile);
        }
    }

    /// <summary>An island of flat land with a one-tile coast on the top and bottom rows.</summary>
    private static Dictionary<int, HexTileData> BuildLand(HexGrid grid)
    {
        var tiles = new Dictionary<int, HexTileData>();
        for (int i = 0; i < grid.TileCount; i++)
        {
            int row = i / Columns;
            bool sea = row == 0 || row == Rows - 1;
            tiles[i] = new HexTileData
            {
                biome = sea ? Biome.Coast : Biome.Plains,
                isLand = !sea,
                elevation = sea ? 0f : 1f,
                waterType = sea ? TileWaterType.Ocean : TileWaterType.None
            };
        }
        return tiles;
    }

    private static void MakeLake(Dictionary<int, HexTileData> tiles, int tile)
    {
        tiles[tile].biome = Biome.Lake;
        tiles[tile].isLand = false;
        tiles[tile].isLake = true;
        tiles[tile].waterType = TileWaterType.Lake;
    }

    private static void Stamp(Dictionary<int, HexTileData> tiles, List<int> path, int terminal, int lake = -1)
    {
        for (int i = 0; i < path.Count; i++)
        {
            HexTileData tile = tiles[path[i]];
            tile.biome = Biome.River;
            tile.isRiver = true;
            tile.waterType = TileWaterType.River;
            tile.riverDownstreamTile = i + 1 < path.Count ? path[i + 1] : terminal;
            tile.riverSourceLakeTile = i == 0 ? lake : -1;
            tile.renderedRiverSurface01 = 1f - (i + 0.5f) / path.Count;
        }
    }

    private static int Tile(int column, int row) => row * Columns + column;

    [Test]
    public void LakeDrainsToTheSeaThroughConnectedTilesWithoutTouchingTheLakeAgain()
    {
        HexGrid grid = BuildGrid();
        var tiles = BuildLand(grid);
        int[] lake = { Tile(10, 7), Tile(11, 7), Tile(10, 8) };
        foreach (int tile in lake) MakeLake(tiles, tile);

        var router = new RiverRouter(grid, tiles, tile => (tile * 7 % 5) * 0.4f);
        Assert.That(router.LakeOutlets.Count, Is.EqualTo(1));
        var path = new List<int>();
        Assert.That(router.TryTrace(router.LakeOutlets[0].riverTile, path, out int terminal), Is.True);

        Assert.That(RiverRouter.IsSea(tiles[terminal]), Is.True);
        Assert.That(grid.neighbors[path[0]], Has.Member(router.LakeOutlets[0].lakeTile));
        for (int i = 0; i < path.Count; i++)
        {
            Assert.That(tiles[path[i]].isLand, Is.True);
            Assert.That(grid.neighbors[path[i]], Has.Member(i + 1 < path.Count ? path[i + 1] : terminal));
            // Only consecutive tiles may touch, otherwise the course doubles back beside itself.
            for (int j = i + 2; j < path.Count; j++)
                Assert.That(grid.neighbors[path[i]], Has.No.Member(path[j]));
        }
    }

    [Test]
    public void RiversGoAroundMountainsAndTributariesJoinInsteadOfCrossing()
    {
        HexGrid grid = BuildGrid();
        var tiles = BuildLand(grid);
        for (int column = 4; column <= 14; column++)
        {
            tiles[Tile(column, 4)].elevationTier = ElevationTier.Mountain;
            tiles[Tile(column, 12)].elevationTier = ElevationTier.Mountain;
        }
        var router = new RiverRouter(grid, tiles, _ => 0f);
        var first = new List<int>();
        Assert.That(router.TryTrace(Tile(6, 7), first, out int mouth), Is.True);
        Assert.That(first, Has.None.Matches<int>(tile => tiles[tile].elevationTier == ElevationTier.Mountain));
        Stamp(tiles, first, mouth);

        int beside = -1;
        foreach (int neighbor in grid.neighbors[first[1]])
            if (!tiles[neighbor].isRiver && tiles[neighbor].isLand) beside = neighbor;
        var second = new List<int>();
        Assert.That(router.TryTrace(beside, second, out int junction), Is.True);
        Assert.That(second, Is.EqualTo(new[] { beside }));
        Assert.That(tiles[junction].isRiver, Is.True);
        Assert.That(router.TryTrace(first[0], second, out _), Is.False, "An existing river tile is not a new source.");
    }

    [Test]
    public void CourseIsContinuousAcrossTilesAndTheMapSeamAndNeverRisesDownstream()
    {
        HexGrid grid = BuildGrid();
        var tiles = BuildLand(grid);
        int lake = Tile(3, 7);
        MakeLake(tiles, lake);
        // Runs left across the horizontal seam, then down to the coast.
        var path = new List<int> { Tile(2, 7), Tile(1, 7), Tile(0, 7), Tile(Columns - 1, 7) };
        while (path[path.Count - 1] / Columns > 1)
        {
            int next = -1;
            foreach (int neighbor in grid.neighbors[path[path.Count - 1]])
                if (neighbor / Columns == path[path.Count - 1] / Columns - 1) next = Mathf.Max(next, neighbor);
            path.Add(next);
        }
        int sea = -1;
        foreach (int neighbor in grid.neighbors[path[path.Count - 1]])
            if (tiles[neighbor].biome == Biome.Coast) sea = neighbor;
        Stamp(tiles, path, sea, lake);

        var courses = new RiverCourseMap(grid, tiles,
            (_, tile) => tile.isRiver ? tile.renderedRiverSurface01 : tile.isLake ? 1f : 0f, true);
        float radius = grid.GetLookupData().s;
        float previousY = float.PositiveInfinity;
        for (int i = 0; i < path.Count; i++)
        {
            int next = i + 1 < path.Count ? path[i + 1] : sea;
            Vector3 raw = grid.tileCenters[next] - grid.tileCenters[path[i]];
            raw.x -= grid.HorizontalPeriod * Mathf.Round(raw.x / grid.HorizontalPeriod);
            var delta = new Vector2(raw.x, raw.z);
            Assert.That(delta.magnitude, Is.LessThan(radius * 2f));

            Assert.That(courses.TrySample(path[i], Vector2.zero, out RiverCourseMap.Sample middle), Is.True);
            Assert.That(middle.distance, Is.LessThan(radius * 0.36f));
            Assert.That(middle.waterY, Is.LessThanOrEqualTo(previousY + 0.0001f));
            previousY = middle.waterY;

            // Both tiles must describe their shared edge identically, or the channel would have a step in it.
            Vector2 tangent = new Vector2(-delta.y, delta.x).normalized;
            for (int k = -4; k <= 4; k++)
            {
                Vector2 point = delta * 0.5f + tangent * (k * 0.125f * radius);
                Assert.That(courses.TrySample(path[i], point, out RiverCourseMap.Sample here), Is.True);
                Assert.That(courses.TrySample(next, point - delta, out RiverCourseMap.Sample there), Is.True);
                Assert.That(here.distance, Is.EqualTo(there.distance).Within(0.001f));
                Assert.That(here.waterY, Is.EqualTo(there.waterY).Within(0.001f));
            }
        }
        Assert.That(previousY, Is.GreaterThanOrEqualTo(0f));
    }

    [Test]
    public void ShoreFieldMeasuresTheCoastAndLeavesRiverMouthsOpen()
    {
        HexGrid grid = BuildGrid();
        var tiles = BuildLand(grid);
        for (int i = Columns * 5; i < tiles.Count; i++)
        {
            tiles[i].isLand = false;
            tiles[i].biome = Biome.Ocean;
            tiles[i].waterType = TileWaterType.Ocean;
        }
        int mouthTile = Tile(10, 4), sea = -1;
        foreach (int neighbor in grid.neighbors[mouthTile])
            if (tiles[neighbor].waterType == TileWaterType.Ocean) sea = neighbor;
        Stamp(tiles, new List<int> { Tile(10, 3), mouthTile }, sea);
        var courses = new RiverCourseMap(grid, tiles, (_, tile) => 0f, true);
        float radius = grid.GetLookupData().s;
        const int width = 480, height = 320;
        float[] field = WaterShoreField.Build(grid, tiles, courses, radius * 0.4f, width, height);
        float left = grid.tileCenters[0].x - radius * 0.8660254f;
        float bottom = grid.GetLookupData().minZCorner, top = grid.GetLookupData().maxZCorner;
        float At(Vector3 world)
        {
            int x = Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat((world.x - left) / grid.HorizontalPeriod, 1f) * width), 0, width - 1);
            int y = Mathf.Clamp(Mathf.FloorToInt((world.z - bottom) / (top - bottom) * height), 0, height - 1);
            return field[y * width + x];
        }

        Assert.That(At(grid.tileCenters[Tile(3, 3)]), Is.Zero, "land");
        Assert.That(At(grid.tileCenters[Tile(3, 5)]), Is.EqualTo(0.8660254f).Within(0.08f), "coast");
        Assert.That(At(grid.tileCenters[Tile(3, 11)]), Is.EqualTo(WaterShoreField.MaximumDistance), "open sea");

        Vector3 gate = (grid.tileCenters[mouthTile] + grid.tileCenters[sea]) * 0.5f;
        Vector3 along = (grid.tileCenters[sea] - grid.tileCenters[mouthTile]).normalized;
        float closed = At((grid.tileCenters[Tile(3, 4)] + grid.tileCenters[Tile(3, 5)]) * 0.5f);
        Assert.That(closed, Is.LessThan(0.1f), "ordinary shoreline");
        for (float step = -0.4f; step <= 0.4f; step += 0.1f)
        {
            float best = 0f;
            for (float side = -0.2f; side <= 0.2f; side += 0.05f)
                best = Mathf.Max(best, At(gate + (along * step + new Vector3(-along.z, 0f, along.x) * side) * radius));
            Assert.That(best, Is.GreaterThan(0.25f), $"river mouth at {step}");
        }
    }

    [Test]
    public void LandBankFieldFollowsCoastsAndRiversWithoutCoveringInland()
    {
        HexGrid grid = BuildGrid();
        var tiles = BuildLand(grid);
        for (int i = Columns * 5; i < tiles.Count; i++)
        {
            tiles[i].isLand = false;
            tiles[i].biome = Biome.Ocean;
            tiles[i].waterType = TileWaterType.Ocean;
        }
        int mouth = Tile(10, 4), sea = -1;
        foreach (int neighbor in grid.neighbors[mouth])
            if (tiles[neighbor].waterType == TileWaterType.Ocean) sea = neighbor;
        Stamp(tiles, new List<int> { Tile(10, 3), mouth }, sea);
        var courses = new RiverCourseMap(grid, tiles, (_, tile) => 0f, true);
        float radius = grid.GetLookupData().s;
        const int width = 480, height = 320;
        float[] field = WaterShoreField.BuildLandBank(grid, tiles, courses, _ => radius * 0.4f, width, height);
        float left = grid.GetLookupData().offsetX - radius * 0.8660254f;
        float bottom = grid.GetLookupData().minZCorner, top = grid.GetLookupData().maxZCorner;
        float At(Vector3 world)
        {
            int x = Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat((world.x - left) / grid.HorizontalPeriod, 1f) * width), 0, width - 1);
            int y = Mathf.Clamp(Mathf.FloorToInt((world.z - bottom) / (top - bottom) * height), 0, height - 1);
            return field[y * width + x];
        }

        Vector3 land = grid.tileCenters[Tile(3, 4)], water = grid.tileCenters[Tile(3, 5)];
        Assert.That(At(Vector3.Lerp(land, water, 0.42f)), Is.LessThan(0.25f), "shore");
        Assert.That(At(water), Is.LessThan(0f), "underwater signed distance");
        Assert.That(At(grid.tileCenters[Tile(10, 3)]), Is.LessThan(0.1f), "river");
        Assert.That(At(grid.tileCenters[Tile(3, 2)]), Is.EqualTo(WaterShoreField.MaximumDistance), "inland");
    }

    [Test]
    public void OpenOceanDeepensFromCoastToOceanAndIgnoresLand()
    {
        HexGrid grid = BuildGrid();
        var tiles = BuildLand(grid);
        for (int i = Columns * 5; i < tiles.Count; i++)
        {
            int row = i / Columns;
            tiles[i].isLand = false;
            tiles[i].biome = row == 5 ? Biome.Coast : row == 6 ? Biome.Seas : Biome.Ocean;
            tiles[i].waterType = TileWaterType.Ocean;
        }
        const int width = 240, height = 160;
        float[] field = WaterShoreField.BuildOpenOcean(grid, tiles, width, height);
        HexGridLookupData lookup = grid.GetLookupData();
        float left = grid.tileCenters[0].x - lookup.s * 0.8660254f;
        float At(int column, int row)
        {
            Vector3 world = grid.tileCenters[Tile(column, row)];
            int x = Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat((world.x - left) / grid.HorizontalPeriod, 1f) * width), 0, width - 1);
            int y = Mathf.Clamp(Mathf.FloorToInt((world.z - lookup.minZCorner) / (lookup.maxZCorner - lookup.minZCorner) * height), 0, height - 1);
            return field[y * width + x];
        }

        Assert.That(At(3, 2), Is.Zero, "land");
        Assert.That(At(3, 5), Is.LessThan(0.1f), "coast looks like a river");
        Assert.That(At(3, 6), Is.InRange(0.3f, 0.6f), "seas are in between");
        Assert.That(At(3, 9), Is.EqualTo(1f).Within(0.001f), "ocean");
        Assert.That(At(0, 9), Is.EqualTo(1f).Within(0.001f), "wrap seam");
    }

    [Test]
    public void BattleBoardBoundsEncloseEveryCell()
    {
        var map = new BattleMap();
        for (int i = 0; i < 40; i++)
            map.AddCell(new BattleCell { BattleIndex = i, LocalQ = i % 8, LocalR = i / 8, NeighborIndices = new int[0] });
        BattleBoardLayout layout = BattleBoardLayout.Build(new BattleSession(
            1, 0, 0, 12, 12345, map, new List<BattleUnitState>(), default, new List<BattleReinforcementGroup>()));
        for (int i = 0; i < map.CellCount; i++)
        {
            Vector3 center = layout.GetCellCenter(i);
            Assert.That(center.x, Is.InRange(layout.Bounds.min.x, layout.Bounds.max.x), $"cell {i}");
            Assert.That(center.z, Is.InRange(layout.Bounds.min.z, layout.Bounds.max.z), $"cell {i}");
        }
    }
}
