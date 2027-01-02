using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Debug = UnityEngine.Debug;

/// <summary>
/// Campaign-map vegetation: deterministic, biome-driven placement of individual trees, grass, bushes,
/// reeds, rocks, ferns and undergrowth per terrain chunk, drawn through <see cref="VegetationGpuRenderer"/>.
/// Placement is regenerated from world data (seed, tiles, resources, improvements), never saved, and is
/// rebuilt incrementally and only for chunks whose tiles changed.
/// </summary>
[DisallowMultipleComponent]
public sealed class CampaignVegetationRenderer : MonoBehaviour
{
    private const int PlacementSalt = 0x5EED7E61;
    private const float BuildBudgetMilliseconds = 4f;
    private const float LoadingBudgetMilliseconds = 70f;
    // Radius of a grass clump, in hex radii of the original map.
    private const float GrassClumpReach = 0.13f;
    private const float BeachWidth = 0.38f; // bare sand along seas and lakes, in hex radii

    /// <summary>Raised for tile changes without a dedicated manager event (city founding).</summary>
    private static event Action<int, int> TilesChanged;

    public static void NotifyTilesChanged(int planetIndex, int tileIndex) => TilesChanged?.Invoke(planetIndex, tileIndex);

    private static event Action<int, int> ForestFelled;
    private static event Action<int, int, float> ForestGrowthChanged;

    /// <summary>
    /// Shows the trees of a tile being cut down: they tip over one after the other, lie for a moment and leave stumps.
    /// Only the picture. Removing the wood resource from the tile does this by itself.
    /// </summary>
    public static void FellForest(int planetIndex, int tileIndex) => ForestFelled?.Invoke(planetIndex, tileIndex);

    /// <summary>
    /// How far the trees of a tile have grown: 0 is a seedling, 1 a grown tree. Not saved; whoever tracks the growth of a
    /// forest calls this again after loading. A wood resource that appears during play sprouts by itself.
    /// </summary>
    public static void SetForestGrowth(int planetIndex, int tileIndex, float growth) => ForestGrowthChanged?.Invoke(planetIndex, tileIndex, growth);

    private const float StumpSeconds = 120f;

    /// <summary>A tree on its way down, or the stump it left.</summary>
    private struct Remains
    {
        public int chunk;
        public int tile;
        public VegetationModel model;
        public VegetationInstance instance;
        public float until;
    }

    private readonly List<Remains> _remains = new List<Remains>();
    private readonly List<(VegetationModel model, VegetationInstance instance)> _standing = new List<(VegetationModel, VegetationInstance)>();
    private readonly Dictionary<int, float> _planted = new Dictionary<int, float>();
    private readonly Dictionary<int, float> _growth = new Dictionary<int, float>();
    private float _nextRemainsCheck;
    private float _settledAt = float.MaxValue;

    private struct TileContext
    {
        public int index;
        public HexTileData tile;
        public Vector3 center;
        public float hexRadius;
        public int seed;
        public VegetationBiomeRule rule;
        public bool nearRiver;
        public float improvementClear;
        public float resourceClear;
        public bool road;
        public int roadNeighborCount;
        public Vector2[] roadDirections;
        public int waterEdgeCount;
        public Vector2[] waterDirections;
        public int fadeCount; // neighbors of another biome, whose grass mixes in toward them
        public Vector2[] fadeDirections;
        public VegetationBiomeRule[] fadeRules;
        public Biome[] fadeBiomes;
        public int placed;
        public int cap;
    }

    private readonly List<HexMapChunk> _chunks = new List<HexMapChunk>();
    private readonly Dictionary<HexMapChunk, int> _chunkIndex = new Dictionary<HexMapChunk, int>();
    private readonly Queue<int> _buildQueue = new Queue<int>();
    private readonly HashSet<int> _queued = new HashSet<int>();
    private readonly List<Transform> _renderTransforms = new List<Transform>(4);
    private readonly Vector2[] _roadDirections = new Vector2[6];
    private readonly Vector2[] _waterDirections = new Vector2[6];
    private readonly Vector2[] _fadeDirections = new Vector2[6];
    private readonly VegetationBiomeRule[] _fadeRules = new VegetationBiomeRule[6];
    private readonly Biome[] _fadeBiomes = new Biome[6];
    private readonly Stopwatch _stopwatch = new Stopwatch();

    private HexMapChunkManager _manager;
    private VegetationDatabase _database;
    private VegetationQualityProfile _quality;
    private PlanetGenerator _planet;
    private TileSystem _tileSystem;
    private TileSystem _fogSource;
    private VegetationModelLibrary _library;
    private VegetationGpuRenderer _renderer;
    private Action<int, List<Matrix4x4>> _getRoots;
    private uint[] _tileStates = Array.Empty<uint>();
    private float[] _snow = Array.Empty<float>();
    private bool[] _turnsInAutumn = Array.Empty<bool>();
    private bool _tileStatesDirty;
    private bool _snowDirty;
    private bool _rebuildPending;
    private bool _improvementsSubscribed;
    private ImprovementManager _improvementSource;
    private VegetationQualityLevel _builtLevel;
    private VegetationLighting _lighting = VegetationLighting.Default;
    private Color _seasonTint = Color.white;
    private bool _seasonResolved;

    public int InstanceCount => _renderer?.InstanceCount ?? 0;
    public bool IsBuilding => _buildQueue.Count > 0 || _rebuildPending;
    /// <summary>The share of the map whose plants stand, from 0 to 1.</summary>
    public float Progress => _rebuildPending ? 0f : 1f - _buildQueue.Count / (float)Mathf.Max(1, _chunks.Count);
    internal VegetationGpuRenderer GpuRenderer => _renderer;

    private void OnEnable()
    {
        ResourceManager.OnManagedTileResourceChanged += HandleResourceChanged;
        VegetationQualitySettings.Changed += HandleQualityChanged;
        ClimateManager.OnPlanetSeasonChanged += HandleSeasonChanged;
        ClimateManager.OnPlanetFreezeProgressChanged += HandleFreezeProgress;
        TilesChanged += HandleTilesChanged;
        ForestFelled += HandleForestFelled;
        ForestGrowthChanged += HandleForestGrowth;
    }

    private void OnDisable()
    {
        ResourceManager.OnManagedTileResourceChanged -= HandleResourceChanged;
        VegetationQualitySettings.Changed -= HandleQualityChanged;
        ClimateManager.OnPlanetSeasonChanged -= HandleSeasonChanged;
        ClimateManager.OnPlanetFreezeProgressChanged -= HandleFreezeProgress;
        TilesChanged -= HandleTilesChanged;
        ForestFelled -= HandleForestFelled;
        ForestGrowthChanged -= HandleForestGrowth;
        UnsubscribeImprovements();
        BindFog(null);
        ClearVegetation();
        _rebuildPending = true;
    }

    private void OnDestroy()
    {
        _renderer?.Dispose();
        _library?.Dispose();
        _renderer = null;
        _library = null;
    }

    public void Configure(HexMapChunkManager manager, VegetationDatabase database, VegetationQualityProfile quality, PlanetGenerator planet)
    {
        if (database != _database)
        {
            ClearVegetation();
            _renderer?.Dispose();
            _library?.Dispose();
            _renderer = null;
            _library = null;
        }
        _manager = manager;
        _database = database;
        _quality = quality;
        _planet = planet;
        _tileSystem = planet != null ? TileSystem.GetForPlanet(planet.planetIndex) : null;
        _seasonResolved = false;
        _getRoots ??= GetRoots;
    }

    /// <summary>Copies the campaign terrain lighting so vegetation shading matches the ground.</summary>
    public void SetLighting(in VegetationLighting lighting) => _lighting = lighting;

    /// <summary>Clears and regenerates every chunk incrementally over the next frames.</summary>
    public void Rebuild()
    {
        ClearVegetation();
        _rebuildPending = true;
        TryBeginRebuild();
    }

    /// <summary>Drops every cached instance batch.</summary>
    public void ClearVegetation()
    {
        _buildQueue.Clear();
        _queued.Clear();
        _chunks.Clear();
        _chunkIndex.Clear();
        _remains.Clear();
        _settledAt = float.MaxValue;
        _renderer?.Reset(1);
    }

    private bool TryBeginRebuild()
    {
        if (!isActiveAndEnabled || _manager == null || _planet == null || _planet.Grid == null || _database == null || _quality == null)
            return false;
        _tileSystem = TileSystem.GetForPlanet(_planet.planetIndex);
        if (_tileSystem == null || !_tileSystem.IsReady())
            return false;

        VegetationQualityPreset preset = _quality.ActivePreset;
        _builtLevel = _quality.ActiveLevel;
        _rebuildPending = false;
        if (preset == null || !preset.enabled)
            return true;

        if (_library == null)
        {
            _library = new VegetationModelLibrary(_database,campaignOnly: true);
            _renderer = new VegetationGpuRenderer(_library);
        }
        if (!_renderer.IsValid)
            return true;

        _chunks.Clear();
        _chunkIndex.Clear();
        for (int x = 0; x < _manager.ForestChunkCountX; x++)
            for (int z = 0; z < _manager.ForestChunkCountZ; z++)
            {
                HexMapChunk chunk = _manager.GetForestChunk(x, z);
                if (chunk == null) continue;
                _chunkIndex[chunk] = _chunks.Count;
                _chunks.Add(chunk);
            }

        _renderer.Reset(_chunks.Count);
        int tileCount = _tileSystem.TileCount;
        if (_tileStates.Length != tileCount)
        {
            _tileStates = new uint[tileCount];
            _snow = new float[tileCount];
            _turnsInAutumn = new bool[tileCount];
        }
        _snowDirty = true;
        _tileStatesDirty = true;
        BindFog(_tileSystem);
        SubscribeImprovements();

        for (int i = 0; i < _chunks.Count; i++)
            Enqueue(i);
        return true;
    }

    private void LateUpdate()
    {
        if (_manager == null || _planet == null)
            return;

        if (_rebuildPending && !TryBeginRebuild())
            return;
        if (_quality != null && _quality.ActiveLevel != _builtLevel)
        {
            Rebuild();
            return;
        }
        if (!_improvementsSubscribed || _improvementSource != ImprovementManager.Instance)
            SubscribeImprovements();

        ProcessBuildQueue();
        if (_buildQueue.Count == 0 && _settledAt == float.MaxValue) _settledAt = Time.time;
        ClearRemains();

        if (_renderer == null || !_renderer.IsValid)
            return;

        if (_snowDirty) RefreshSnow();
        if (_tileStatesDirty) RefreshTileStates();
        if (!_seasonResolved) ResolveSeason();

        if (!_manager.IsForestLayerVisible || !IsCurrentPlanet())
            return;

        Camera camera = Camera.main;
        if (camera == null) return;
        _renderer.Render(new VegetationRenderContext
        {
            camera = camera,
            preset = _quality.ActivePreset,
            distanceUnit = Mathf.Max(0.0001f, _manager.VegetationHexRadius * Mathf.Abs(_manager.transform.lossyScale.x)),
            distanceScale = 1f,
            wrapRevision = _manager.WrapRevision,
            mapTransform = _manager.transform.localToWorldMatrix,
            getRoots = _getRoots,
            seasonTint = _seasonTint,
            lighting = _lighting,
            database = _database,
            layer = _manager.gameObject.layer,
        });
    }

    private bool IsCurrentPlanet()
    {
        GameManager gameManager = GameManager.Instance;
        return gameManager == null || gameManager.currentPlanetIndex == _planet.planetIndex;
    }

    private void GetRoots(int chunk, List<Matrix4x4> roots)
    {
        if ((uint)chunk >= (uint)_chunks.Count || _chunks[chunk] == null) return;
        HexMapChunk source = _chunks[chunk];
        _manager.GetForestRenderTransforms(source.ChunkX, source.ChunkZ, _renderTransforms);
        for (int i = 0; i < _renderTransforms.Count; i++)
            if (_renderTransforms[i] != null)
                roots.Add(_renderTransforms[i].localToWorldMatrix);
    }

    private void Enqueue(int chunk)
    {
        if (_queued.Add(chunk)) _buildQueue.Enqueue(chunk);
    }

    private void MarkTileDirty(int tileIndex, bool includeNeighbors)
    {
        _manager?.RefreshEnvironment(tileIndex);
        if (_manager == null || _chunks.Count == 0) return;
        MarkChunkForTile(tileIndex);
        if ((!includeNeighbors && _manager.EnvironmentMap == null) || _tileSystem == null) return;
        foreach (int neighbor in _tileSystem.GetNeighbors(tileIndex))
            MarkChunkForTile(neighbor);
    }

    private void MarkChunkForTile(int tileIndex)
    {
        HexMapChunk chunk = _manager.GetForestChunkForTile(tileIndex);
        if (chunk != null && _chunkIndex.TryGetValue(chunk, out int index))
            Enqueue(index);
    }

    private void ProcessBuildQueue()
    {
        if (_buildQueue.Count == 0 || _renderer == null) return;
        _stopwatch.Restart();
        // Nobody sees the plants grow behind the loading screen, so most of the frame is free for them there.
        float budget = MapWork.BehindLoadingScreen ? LoadingBudgetMilliseconds : BuildBudgetMilliseconds;
        // Chunks rebuild incrementally so map generation and live edits never stall a frame.
        while (_buildQueue.Count > 0 && _stopwatch.Elapsed.TotalMilliseconds < budget)
        {
            int chunk = _buildQueue.Dequeue();
            _queued.Remove(chunk);
            BuildChunk(chunk);
        }
    }

    private void BuildChunk(int chunkIndex)
    {
        HexMapChunk chunk = _chunks[chunkIndex];
        _renderer.ClearChunk(chunkIndex);
        if (chunk == null) return;
        foreach (int tileIndex in chunk.TileIndices)
            PlaceTile(chunkIndex, chunk, tileIndex);
        foreach (Remains left in _remains)
            if (left.chunk == chunkIndex) _renderer.Add(chunkIndex, left.model, left.instance);
    }

    /// <summary>Lets the standing trees of a tile fall and puts stumps in their place.</summary>
    private void Fell(int tileIndex)
    {
        HexMapChunk chunk = _manager != null ? _manager.GetForestChunkForTile(tileIndex) : null;
        if (_renderer == null || _library == null || chunk == null || !_chunkIndex.TryGetValue(chunk, out int chunkIndex)) return;
        _standing.Clear();
        _renderer.GetTrees(chunkIndex, (uint)tileIndex, _standing);
        for (int i = 0; i < _standing.Count; i++)
        {
            (VegetationModel model, VegetationInstance instance) = _standing[i];
            if (instance.life.y > 0f) continue; // already on its way down
            float start = Time.time + 0.2f + 1.8f * ForestDistribution.UnitValue(tileIndex, 0x2F6B, i);
            VegetationInstance stump = instance;
            instance.life.y = start;
            _remains.Add(new Remains { chunk = chunkIndex, tile = tileIndex, model = model, instance = instance, until = start + VegetationInstance.FellSeconds });
            if (_library.Stump == null) continue;
            stump.scale *= model.trunkRadius / _library.Stump.trunkRadius * (1f - Mathf.Clamp01(instance.life.x));
            stump.scale = Mathf.Min(stump.scale, instance.scale * 1.6f);
            stump.life = Vector2.zero;
            _remains.Add(new Remains { chunk = chunkIndex, tile = tileIndex, model = _library.Stump, instance = stump, until = start + StumpSeconds });
        }
    }

    private void ClearRemains()
    {
        if (_remains.Count == 0 || Time.time < _nextRemainsCheck) return;
        _nextRemainsCheck = Time.time + 0.5f;
        for (int i = _remains.Count - 1; i >= 0; i--)
        {
            if (Time.time < _remains[i].until) continue;
            Enqueue(_remains[i].chunk);
            _remains.RemoveAt(i);
        }
    }

    private void PlaceTile(int chunkIndex, HexMapChunk chunk, int tileIndex)
    {
        HexTileData tile = _tileSystem.GetTileDataFromPlanet(tileIndex, _planet.planetIndex);
        if (tile == null) return;
        if ((uint)tileIndex < (uint)_snow.Length)
        {
            _snow[tileIndex] = WinterSnow(tile);
            _turnsInAutumn[tileIndex] = VegetationDatabase.TurnsInAutumn(tile.biome);
        }
        if (!tile.isLand || tile.isLake) return;
        if (!tile.isPassable && !tile.isMountain && !tile.isRiver) return;

        bool wood = _database.IsWoodResource(tile.resource);
        if (wood) HideFallback(tileIndex);
        if (tile.controllingCity != null && tile.controllingCity.centerTileIndex == tileIndex) return;
        if (tile.district != null || (tile.improvement != null && !tile.improvement.isRoad))
            for (int i = _remains.Count - 1; i >= 0; i--) // nobody builds around old stumps
                if (_remains[i].tile == tileIndex && _remains[i].model == _library.Stump) _remains.RemoveAt(i);

        VegetationQualityPreset preset = _quality.ActivePreset;
        VegetationBiomeRule rule = _database.GetRule(tile.biome);
        if (rule == null && !wood && tile.biome != Biome.Desert) return;

        var context = new TileContext
        {
            index = tileIndex,
            tile = tile,
            center = _manager.Grid.tileCenters[tileIndex],
            hexRadius = _manager.VegetationHexRadius,
            seed = unchecked(_planet.Seed * 486187739 ^ PlacementSalt),
            rule = rule,
            cap = preset.maximumInstancesPerTile,
            roadDirections = _roadDirections,
            waterDirections = _waterDirections,
            fadeDirections = _fadeDirections,
            fadeRules = _fadeRules,
            fadeBiomes = _fadeBiomes,
        };

        bool hasImprovement = tile.improvement != null && !tile.improvement.isRoad;
        if (hasImprovement || tile.district != null)
            context.improvementClear = _database.improvementClearRadius * context.hexRadius;
        if (tile.resource != null && !wood)
            context.resourceClear = _database.resourceClearRadius * context.hexRadius;
        context.road = tile.improvement != null && tile.improvement.isRoad;

        int[] neighbors = _tileSystem.GetNeighbors(tileIndex);
        int wooded = 0;
        float noise = ForestDistribution.UnitValue(context.seed ^ 0x1B873593, tileIndex, 0);
        for (int i = 0; i < neighbors.Length; i++)
        {
            int n = neighbors[i];
            HexTileData other = _tileSystem.GetTileDataFromPlanet(n, _planet.planetIndex);
            noise += ForestDistribution.UnitValue(context.seed ^ 0x1B873593, n, 0);
            if (other == null) continue;
            if (_database.IsWoodResource(other.resource)) wooded++;
            if (other.isRiver) context.nearRiver = true;
            Vector2 offset = _manager.GetWrappedTileOffset(tileIndex, n);
            if (offset.sqrMagnitude < 1e-8f) continue;
            if (context.road && other.improvement != null && other.improvement.isRoad && context.roadNeighborCount < 6 && HexEdgeTraversal.CanCross(_tileSystem, tileIndex, n))
                _roadDirections[context.roadNeighborCount++] = offset.normalized;
            if ((!other.isLand || other.isLake) && context.waterEdgeCount < 6)
                _waterDirections[context.waterEdgeCount++] = offset.normalized;
            else if (other.isLand && !other.isLake && !other.isRiver && other.biome != tile.biome && context.fadeCount < 6)
            {
                _fadeBiomes[context.fadeCount] = other.biome;
                _fadeRules[context.fadeCount] = _database.GetRule(other.biome);
                _fadeDirections[context.fadeCount++] = offset.normalized;
            }
        }
        if (tile.isRiver) context.nearRiver = true;

        // Averaging the tile's and its neighbors' noise makes patches span tile borders and map wraps.
        float patchNoise = noise / (neighbors.Length + 1);
        float patch = Mathf.Max(0.05f, 1f + (patchNoise - 0.5f) * 3.5f * _database.clusterContrast);
        var env = _manager.EnvironmentMap?.GetTileValue(tileIndex) ?? new Vector4(tile.moisture, wood ? 1 : 0, 0, 0);
        float edge = wood ? 1f - wooded / 6f : Mathf.Clamp01(wooded * 0.45f);
        float moisture = Mathf.Max(0f, _database.moistureDensity.Evaluate(env.x));
        float elevation = tile.isHill ? _database.hillDensity : 1f;
        float plants = moisture * elevation * patch;

        Biome biome = tile.biome;
        float Rule(Func<VegetationBiomeRule, float> get) => rule != null ? get(rule) : 0f;

        if (tile.isMountain) return;

        if (wood)
        {
            Vector2Int range = _database.GetForestTreeRange(biome);
            float trees = ForestDistribution.TreeCount(range.x, range.y, context.seed, tileIndex);
            // Keep resource identity and gameplay yields independent of the canopy.
            trees *= 1f - edge * 0.21f;
            // Ashlands forests are burnt out. Dead trees appear nowhere else.
            bool burnt = biome == Biome.Ashlands;
            Place(ref context, chunkIndex, chunk, burnt ? VegetationCategory.DeadTree : VegetationCategory.Tree, trees,
                burnt ? 13 : 1, biome, uncapped: true, clustered: false);
        }
        else if (biome == Biome.Desert && !tile.isRiver)
            Place(ref context, chunkIndex, chunk, VegetationCategory.Cactus, _database.cactusesPerDesertTile * elevation * patch * patch, 17, biome,
                clustered: false);

        // Sow for the lushest ground around. Place() thins the clumps to what each spot carries.
        float grass = Rule(r => r.grass);
        for (int i = 0; i < context.fadeCount; i++)
            if (_fadeRules[i] != null) grass = Mathf.Max(grass, _fadeRules[i].grass);
        Place(ref context, chunkIndex, chunk, VegetationCategory.Grass, grass * plants * (1f - 0.7f * env.y) * (1f - 0.55f * env.w), 9, biome);
    }

    /// <summary>
    /// Mixes the grass of bordering biomes in toward them, half and half at the shared edge. One roll decides both
    /// whether a sown clump grows at this spot and which neighbor it belongs to (-1 for the tile's own biome).
    /// </summary>
    private static bool GrassGrows(in TileContext context, Vector2 offset, float roll, out int from)
    {
        from = -1;
        float own = context.rule != null ? context.rule.grass : 0f, most = own, foreign = 0f, sum = 0f;
        for (int i = 0; i < context.fadeCount; i++)
            if (context.fadeRules[i] != null) most = Mathf.Max(most, context.fadeRules[i].grass);
        roll *= most;
        for (int i = 0; i < context.fadeCount; i++)
        {
            float reach = Mathf.Clamp01(Vector2.Dot(offset, context.fadeDirections[i]) / (0.8660254f * context.hexRadius));
            float share = Mathf.Min(0.5f * reach * reach * (3f - 2f * reach), 1f - foreign);
            foreign += share;
            sum += share * (context.fadeRules[i] != null ? context.fadeRules[i].grass : 0f);
            if (from < 0 && roll < sum) from = i;
        }
        return from >= 0 || roll < sum + (1f - foreign) * own;
    }

    private void Place(ref TileContext context, int chunkIndex, HexMapChunk chunk, VegetationCategory category,
        float expected, int stream, Biome biome, bool uncapped = false, bool clustered = true)
    {
        VegetationCategoryQuality quality = _quality.ActivePreset.Get(category);
        if (quality == null || expected <= 0f) return;
        expected *= _database.GetCategoryDensity(category) * quality.densityMultiplier;
        int seed = unchecked(context.seed + stream * 0x2C1B3C6D);
        int count = Mathf.FloorToInt(expected);
        if (ForestDistribution.UnitValue(seed, context.index, -7) < expected - count) count++;
        if (!uncapped) count = Mathf.Min(count, context.cap - context.placed);
        if (count <= 0) return;

        int clusters = clustered
            ? ForestDistribution.TreeCount(_database.clustersPerTile.x, _database.clustersPerTile.y, seed, context.index)
            : 0;
        float spread = _database.tileSpread * context.hexRadius;
        Vector3 chunkOrigin = new Vector3(-_manager.MapWidth * 0.5f + chunk.ChunkX * _manager.ColumnWidth, _manager.FlatY, chunk.transform.localPosition.z);
        float chunkScale = Mathf.Max(0.0001f, chunk.transform.lossyScale.y);
        float authoredRadius = context.hexRadius / Mathf.Max(0.0001f, GameManager.MapPhysicalScale);
        float seaLevel = _planet.SeaLevelWorldY;

        for (int i = 0; i < count; i++)
        {
            VegetationModel model = _library.Pick(category, biome, ForestDistribution.UnitValue(seed ^ 0x68E31DA4, context.index, i));
            if (model == null) return;

            for (int attempt = 0; attempt < 3; attempt++)
            {
                int item = i * 8 + attempt * 2;
                Vector2 offset = SampleOffset(ref context, category, seed, item, clusters, spread, i, count, attempt);
                if (category == VegetationCategory.Rock && context.tile.cliffEdgeMask != 0 && attempt <= 1)
                {
                    int face = 0;
                    for (int d = 0; d < 6; d++)
                    {
                        if (!HexEdgeTraversal.HasCliff(context.tile, d)) continue;
                        face = d;
                        if (!HexEdgeTraversal.IsHigherSide(context.tile, d)) break;
                    }
                    float angle = face * Mathf.PI / 3f;
                    offset = offset * 0.32f + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (0.68f * context.hexRadius);
                }
                if (!IsClear(ref context, category, offset, out float riverDistance, out float channel)) continue;

                VegetationBiomeRule ground = context.rule;
                if (category == VegetationCategory.Grass && context.fadeCount > 0)
                {
                    if (!GrassGrows(in context, offset, ForestDistribution.UnitValue(seed ^ 0x51ED270B, context.index, i), out int from)) break;
                    if (from >= 0)
                    {
                        ground = context.fadeRules[from];
                        model = _library.Pick(category, context.fadeBiomes[from], ForestDistribution.UnitValue(seed ^ 0x68E31DA4, context.index, i)) ?? model;
                    }
                }

                Vector3 world = context.center + new Vector3(offset.x, 0f, offset.y);
                float waterline = -1f; // depth of the swamp water at this spot
                if (category == VegetationCategory.Grass && biome == Biome.Swamp && ground == context.rule)
                {
                    waterline = _manager.SwampDepth(world.x, world.z);
                    if (waterline > 0.05f) continue; // open water; a few blades stand in the shallows
                }
                if (_manager.EnvironmentMap != null && (category == VegetationCategory.Tree || category == VegetationCategory.Grass))
                {
                    Vector4 localEnv = _manager.EnvironmentMap.Sample(world.x, world.z);
                    float chance = ForestDistribution.UnitValue(seed ^ 23173, context.index, item);
                    if (category == VegetationCategory.Tree)
                    {
                        // One persistent glade per occasional forest tile. Retries preserve coverage outside it.
                        if (ForestDistribution.UnitValue(seed, context.index, -19) < 0.14f &&
                            (offset / context.hexRadius - new Vector2(0.23f, -0.18f)).sqrMagnitude < 0.13f) continue;
                        if (chance > Mathf.Clamp01(0.15f + localEnv.y * 1.2f)) continue;
                    }
                    else if (chance < localEnv.y * 0.8f + localEnv.z * 0.22f + localEnv.w * 0.32f + Mathf.Max(0f, 0.25f - localEnv.x)) continue;
                }
                float groundY = _manager.SampleRenderedTerrainSurfaceY(context.index, world.x, world.z);
                if (groundY < seaLevel - 0.0005f) continue;
                if (category == VegetationCategory.Cactus && _manager.Shoreline != null &&
                    _manager.Shoreline.TrySample(context.index, offset.x, offset.y, out var beach) && beach.distance < BeachWidth) continue;
                Vector2 slope = Vector2.zero;
                if (category == VegetationCategory.Grass)
                {
                    // A clump follows the hillside it stands on, and stays off ground too steep or wet for its edges.
                    float reach = GrassClumpReach * authoredRadius;
                    slope = new Vector2(_manager.SampleRenderedTerrainSurfaceY(context.index, world.x + reach, world.z) - groundY,
                        _manager.SampleRenderedTerrainSurfaceY(context.index, world.x, world.z + reach) - groundY) / reach;
                    float steepness = slope.magnitude;
                    if (steepness > 0.95f || groundY - steepness * reach < seaLevel + 0.03f) continue;
                    // Beaches stay bare, and no part of a clump may hang over water: check its full width.
                    float clump = 0.61f * model.nativeFootprint * model.ScaleForHeight(model.heightRange.y * authoredRadius);
                    if (_manager.Shoreline != null && _manager.Shoreline.TrySample(context.index, offset.x, offset.y, out var shore) &&
                        (shore.distance < BeachWidth || shore.distance - clump / context.hexRadius < 0.1f)) continue;
                    if (riverDistance < channel + clump) continue;
                }
                if (context.tile.isMountain && category != VegetationCategory.Rock)
                {
                    var terrain = _manager.ActiveTerrainStyle;
                    if (terrain && groundY > seaLevel + Mathf.Lerp(terrain.foothillHeight, terrain.summitHigh, 0.3f * context.tile.temperature)) continue;
                    float probe = context.hexRadius * 0.055f;
                    if (Mathf.Abs(_manager.SampleRenderedTerrainSurfaceY(context.index, world.x + probe, world.z) - groundY) > probe ||
                        Mathf.Abs(_manager.SampleRenderedTerrainSurfaceY(context.index, world.x, world.z + probe) - groundY) > probe) continue;
                }
                if (category == VegetationCategory.Reed && context.waterEdgeCount == 0 && context.nearRiver &&
                    riverDistance > channel + 0.3f * context.hexRadius)
                    continue;

                float size = ForestDistribution.UnitValue(seed ^ 0x2A65C3D1, context.index, item);
                var style = _manager.ActiveTerrainStyle;
                bool authored = category == VegetationCategory.Tree || category == VegetationCategory.DeadTree || category == VegetationCategory.Cactus;
                // Trees keep their authored prefab dimensions. Grass sizes are authored in hex radii of the
                // original map, so neither follows the physical tile size.
                float scale = authored
                    ? _database.authoredTreeScale * (model.codeMade ? Mathf.Lerp(0.86f, 1.14f, size) : 1f)
                    : model.ScaleForHeight(Mathf.Lerp(model.heightRange.x, model.heightRange.y, size) * authoredRadius);
                world.y = groundY + model.groundOffset * authoredRadius;
                Vector3 local = world - chunkOrigin;
                float jitter = ForestDistribution.UnitValue(seed ^ 0x7F4A7C15, context.index, item);
                float random = category == VegetationCategory.Rock
                    ? Mathf.Clamp01(0.92f - size * 0.75f + jitter * 0.08f) // small rocks thin out first
                    : ForestDistribution.UnitValue(seed ^ 0x165667B1, context.index, item);

                Color tint = model.tint * (ground != null && category != VegetationCategory.Cactus ? ground.tint : Color.white) * Mathf.Lerp(0.88f, 1.1f, jitter);
                if (style != null && (category == VegetationCategory.Tree || category == VegetationCategory.Bush))
                {
                    float warmth = (jitter * 2f - 1f) * style.leafTintVariation;
                    tint *= new Color(1f + warmth, 1f + warmth * 0.3f, 1f - warmth, 1f);
                }
                if (category == VegetationCategory.Grass)
                {
                    // Patches of taller, sunburnt grass between shorter, greener ones.
                    float meadow = _manager.MeadowNoise(world.x, world.z);
                    scale *= 1f + 0.22f * meadow;
                    if (waterline > -0.12f && biome == Biome.Swamp && ground == context.rule)
                    {   // tall sedge around the pools
                        scale *= 1.45f;
                        tint *= new Color(1.12f, 0.98f, 0.72f, 1f);
                    }
                    tint *= new Color(1.05f + 0.2f * meadow, 1f + 0.06f * meadow, 0.95f - 0.12f * meadow, 1f);
                }
                if (category == VegetationCategory.Grass)
                    tint *= Color.Lerp(new Color(1.12f, 1.02f, 0.78f), Color.white, Mathf.Clamp01(context.tile.moisture * 1.6f));

                Vector2 life = Vector2.zero;
                if (authored)
                {
                    if (_growth.TryGetValue(context.index, out float grown)) life.x = 0.92f * (1f - grown);
                    if (_planted.TryGetValue(context.index, out float planted))
                    {
                        if (Time.time > planted + VegetationInstance.SproutSeconds + 2f) _planted.Remove(context.index);
                        else life.y = -(planted + 0.01f + 1.5f * jitter);
                    }
                }

                _renderer.Add(chunkIndex, model, new VegetationInstance
                {
                    position = local,
                    scale = scale / chunkScale,
                    yaw = ForestDistribution.UnitValue(seed ^ 0x3C6EF372, context.index, item) * Mathf.PI * 2f,
                    random = random,
                    tile = (uint)context.index,
                    tint = VegetationInstance.PackTint(tint),
                    slope = slope,
                    life = life,
                });
                context.placed++;
                break;
            }
        }
    }

    private Vector2 SampleOffset(ref TileContext context, VegetationCategory category, int seed, int item, int clusters, float spread,
        int slot, int count, int attempt)
    {
        float a = ForestDistribution.UnitValue(seed, context.index, item);
        float b = ForestDistribution.UnitValue(seed, context.index, item + 1);
        float c = ForestDistribution.UnitValue(seed ^ 0x51ED270B, context.index, item);

        if (category == VegetationCategory.Tree && clusters == 0 && count > 1)
        {
            // Golden-angle spiral gives each tree its own share of the tile; jitter (growing on retries) hides the pattern.
            float rotation = ForestDistribution.UnitValue(seed ^ 0x1B873593, context.index, -3) * Mathf.PI * 2f;
            float spacing = spread * 1.6f / Mathf.Sqrt(count);
            float jitter = spacing * (0.3f + 0.2f * attempt);
            float radius = Mathf.Sqrt((slot + 0.5f) / count) * spread;
            float angle = rotation + slot * 2.39996323f;
            Vector2 point = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius + new Vector2(a - 0.5f, b - 0.5f) * jitter;
            return point.sqrMagnitude > spread * spread ? point.normalized * spread : point;
        }

        if (category == VegetationCategory.Grass && c >= 0.45f)
        {
            // Most grass covers the whole hexagon, corners included, so meadows run on across tile borders.
            int corner = Mathf.Min(2, (int)((c - 0.45f) / 0.55f * 3f)) * 2;
            float first = Mathf.Deg2Rad * (60f * corner - 30f), second = first + Mathf.Deg2Rad * 120f;
            return (new Vector2(Mathf.Cos(first), Mathf.Sin(first)) * a + new Vector2(Mathf.Cos(second), Mathf.Sin(second)) * b) * (0.97f * context.hexRadius);
        }
        if (category == VegetationCategory.Grass) c *= 0.75f / 0.45f;

        if (category == VegetationCategory.Reed && context.waterEdgeCount > 0)
        {
            // Reeds line the edges that face open water.
            Vector2 toward = context.waterDirections[Mathf.Min(context.waterEdgeCount - 1, (int)(a * context.waterEdgeCount))];
            var side = new Vector2(-toward.y, toward.x);
            return toward * Mathf.Lerp(0.55f, 0.82f, b) * context.hexRadius + side * (c - 0.5f) * 0.8f * context.hexRadius;
        }

        if (clusters > 0 && c < 0.75f)
        {
            int cluster = Mathf.Min(clusters - 1, (int)(c / 0.75f * clusters));
            float clusterAngle = ForestDistribution.UnitValue(seed ^ 0x6A09E667, context.index, cluster) * Mathf.PI * 2f;
            float clusterDistance = Mathf.Sqrt(ForestDistribution.UnitValue(seed ^ 0x3C6EF372, context.index, cluster)) * spread * 0.75f;
            Vector2 clusterCenter = new Vector2(Mathf.Cos(clusterAngle), Mathf.Sin(clusterAngle)) * clusterDistance;
            float radius = (1f - Mathf.Sqrt(1f - a)) * _database.clusterRadius * context.hexRadius;
            float angle = b * Mathf.PI * 2f;
            Vector2 point = clusterCenter + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
            return point.sqrMagnitude > spread * spread ? point.normalized * spread : point;
        }

        float r = Mathf.Sqrt(a) * spread;
        float theta = b * Mathf.PI * 2f;
        return new Vector2(Mathf.Cos(theta) * r, Mathf.Sin(theta) * r);
    }

    private bool IsClear(ref TileContext context, VegetationCategory category, Vector2 offset, out float riverDistance, out float channel)
    {
        riverDistance = float.MaxValue;
        channel = 0f;
        float distance = offset.magnitude;
        if (context.tile.cliffEdgeMask != 0)
        {
            float nearest = float.MaxValue;
            for (int d = 0; d < 6; d++)
            {
                if (!HexEdgeTraversal.HasCliff(context.tile, d)) continue;
                float angle = d * Mathf.PI / 3f;
                nearest = Mathf.Min(nearest, 0.8660254f - (offset.x * Mathf.Cos(angle) + offset.y * Mathf.Sin(angle)) / context.hexRadius);
            }
            if (nearest < (category == VegetationCategory.Rock ? 0.07f : 0.19f)) return false;
        }
        if (context.improvementClear > 0f && distance < context.improvementClear) return false;
        if (context.resourceClear > 0f && distance < context.resourceClear) return false;

        if (context.road)
        {
            float halfWidth = _database.roadClearHalfWidth * context.hexRadius;
            if (distance < halfWidth * 1.5f) return false;
            for (int i = 0; i < context.roadNeighborCount; i++)
            {
                Vector2 direction = context.roadDirections[i];
                float along = Vector2.Dot(offset, direction);
                if (along < 0f) continue;
                if (Mathf.Abs(direction.x * offset.y - direction.y * offset.x) < halfWidth) return false;
            }
        }

        if (context.nearRiver)
        {
            Vector3 world = context.center + new Vector3(offset.x, 0f, offset.y);
            if (_manager.TrySampleRiverDistance(context.index, world.x, world.z, out riverDistance, out channel) &&
                riverDistance < channel + _database.riverBankClearance * context.hexRadius)
                return false;
        }
        return true;
    }

    private void HideFallback(int tileIndex)
    {
        if (ResourceManager.Instance == null) return;
        ResourceInstance fallback = ResourceManager.Instance.GetResourceInstanceAtTile(tileIndex, _planet.planetIndex);
        if (fallback == null) return;
        fallback.SetFallbackVisualVisible(false);
    }

    // The same amount that whitens the ground of the biome.
    private static float WinterSnow(HexTileData tile) => tile.isLand && ClimateManager.Instance != null
        ? ClimateManager.Instance.GetSeasonResponse(tile.biome, Season.Winter).snow : 0f;

    private void RefreshSnow()
    {
        _snowDirty = false;
        if (_tileSystem == null || _planet == null) return;
        for (int i = 0; i < _snow.Length; i++)
        {
            HexTileData tile = _tileSystem.GetTileDataFromPlanet(i, _planet.planetIndex);
            _snow[i] = tile != null ? WinterSnow(tile) : 0f;
            _turnsInAutumn[i] = tile != null && VegetationDatabase.TurnsInAutumn(tile.biome);
        }
        _tileStatesDirty = true;
    }

    private void RefreshTileStates()
    {
        _tileStatesDirty = false;
        if (_renderer == null || _tileStates.Length == 0) return;
        byte[] fog = _tileSystem != null && _tileSystem.enableFogOfWar ? _tileSystem.GetMergedFogArray() : null;
        for (int i = 0; i < _tileStates.Length; i++)
        {
            int state = fog != null && i < fog.Length ? fog[i] : 2;
            _tileStates[i] = VegetationTileState.Pack(state, _snow[i], _turnsInAutumn[i]);
        }
        _renderer.SetTileStates(_tileStates, _tileStates.Length);
    }

    private void ResolveSeason()
    {
        _seasonResolved = true;
        Season season = ClimateManager.Instance != null && _planet != null
            ? ClimateManager.Instance.GetSeasonForPlanet(_planet.planetIndex)
            : Season.Summer;
        _seasonTint = _database != null ? _database.GetSeasonTint(season) : Color.white;
    }

    private void BindFog(TileSystem source)
    {
        if (_fogSource == source) return;
        if (_fogSource != null)
        {
            _fogSource.OnFogChanged -= HandleFogChanged;
            _fogSource.OnMergedFogRebuilt -= HandleMergedFogRebuilt;
        }
        _fogSource = source;
        if (_fogSource != null)
        {
            _fogSource.OnFogChanged += HandleFogChanged;
            _fogSource.OnMergedFogRebuilt += HandleMergedFogRebuilt;
        }
    }

    private void SubscribeImprovements()
    {
        UnsubscribeImprovements();
        _improvementSource = ImprovementManager.Instance;
        if (_improvementSource == null) return;
        _improvementSource.OnImprovementBuilt += HandleImprovementBuilt;
        _improvementSource.OnImprovementRemoved += HandleImprovementRemoved;
        _improvementSource.OnImprovementStateChanged += HandleImprovementStateChanged;
        _improvementsSubscribed = true;
    }

    private void UnsubscribeImprovements()
    {
        if (_improvementSource != null)
        {
            _improvementSource.OnImprovementBuilt -= HandleImprovementBuilt;
            _improvementSource.OnImprovementRemoved -= HandleImprovementRemoved;
            _improvementSource.OnImprovementStateChanged -= HandleImprovementStateChanged;
        }
        _improvementSource = null;
        _improvementsSubscribed = false;
    }

    private bool IsOurPlanet(int planetIndex) => _planet != null && planetIndex == _planet.planetIndex;

    private void HandleResourceChanged(int tileIndex, ResourceData oldResource, ResourceData newResource, int planetIndex)
    {
        if (!IsOurPlanet(planetIndex)) return;
        bool was = _database != null && _database.IsWoodResource(oldResource), will = _database != null && _database.IsWoodResource(newResource);
        bool forestChanged = was || will;
        // Forests that change while the map is still being set up are simply there or not.
        if (was != will && Time.time > _settledAt + 2f)
        {
            if (was)
            {
                Fell(tileIndex);
                _growth.Remove(tileIndex);
                _planted.Remove(tileIndex);
            }
            else _planted[tileIndex] = Time.time;
        }
        MarkTileDirty(tileIndex, forestChanged);
    }

    private void HandleImprovementBuilt(Civilization owner, ImprovementData data, int tileIndex, int planetIndex)
    {
        if (IsOurPlanet(planetIndex)) MarkTileDirty(tileIndex, data != null && data.isRoad);
    }

    private void HandleImprovementRemoved(Civilization owner, ImprovementData data, int tileIndex, int planetIndex, ImprovementManager.ImprovementRemovalReason reason)
    {
        if (IsOurPlanet(planetIndex)) MarkTileDirty(tileIndex, data != null && data.isRoad);
    }

    private void HandleImprovementStateChanged(int tileIndex, int planetIndex)
    {
        if (IsOurPlanet(planetIndex)) MarkTileDirty(tileIndex, false);
    }

    private void HandleTilesChanged(int planetIndex, int tileIndex)
    {
        if (IsOurPlanet(planetIndex)) MarkTileDirty(tileIndex, false);
    }

    private void HandleForestFelled(int planetIndex, int tileIndex)
    {
        if (!IsOurPlanet(planetIndex)) return;
        Fell(tileIndex);
        // The wood is still on the tile, so the forest grows back as seedlings around the stumps.
        _planted[tileIndex] = Time.time + VegetationInstance.FellSeconds;
        MarkTileDirty(tileIndex, false);
    }

    private void HandleForestGrowth(int planetIndex, int tileIndex, float growth)
    {
        if (!IsOurPlanet(planetIndex)) return;
        if (growth >= 1f) _growth.Remove(tileIndex);
        else _growth[tileIndex] = Mathf.Clamp01(growth);
        MarkTileDirty(tileIndex, false);
    }

    private void HandleFogChanged(int civId, List<int> changedTiles) => _tileStatesDirty = true;

    private void HandleMergedFogRebuilt() => _tileStatesDirty = true;

    private void HandleSeasonChanged(int planetIndex, Season season)
    {
        if (!IsOurPlanet(planetIndex)) return;
        _seasonResolved = false;
        _snowDirty = true;
    }

    private void HandleFreezeProgress(int planetIndex, float progress, bool frozen)
    {
        if (IsOurPlanet(planetIndex)) _snowDirty = true;
    }

    private void HandleQualityChanged(VegetationQualityLevel level)
    {
        if (_quality != null && level != _builtLevel) Rebuild();
    }
}
