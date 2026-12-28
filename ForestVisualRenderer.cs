using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

[DisallowMultipleComponent]
public sealed class ForestVisualRenderer : MonoBehaviour
{
    private sealed class ProfileBatch
    {
        public ForestVisualProfile profile;
        public readonly List<Matrix4x4> localMatrices = new List<Matrix4x4>();
        public readonly Dictionary<Transform, TransformBatch> transformBatches =
            new Dictionary<Transform, TransformBatch>();
    }

    private sealed class TransformBatch
    {
        public Matrix4x4 lastLocalToWorld;
        public Matrix4x4[] worldMatrices;
        public bool initialized;
    }

    private sealed class ChunkBatch
    {
        public HexMapChunk chunk;
        public readonly List<ProfileBatch> profiles = new List<ProfileBatch>();
        public readonly List<Matrix4x4> groundVegetationMatrices = new List<Matrix4x4>();
        public readonly Dictionary<Transform, TransformBatch> groundTransformBatches =
            new Dictionary<Transform, TransformBatch>();
    }

    private readonly List<ChunkBatch> _chunks = new List<ChunkBatch>();
    private readonly List<Transform> _renderTransforms = new List<Transform>(8);
    private readonly Dictionary<ForestVisualProfile, Material[]> _materials =
        new Dictionary<ForestVisualProfile, Material[]>();
    private readonly Dictionary<int, ResourceInstance> _hiddenFallbacks =
        new Dictionary<int, ResourceInstance>();
    private readonly Matrix4x4[] _drawMatrices = new Matrix4x4[1023];
    private readonly List<Vector3> _groundVertices = new List<Vector3>(12);
    private readonly List<int> _groundTriangles = new List<int>(18);

    private HexMapChunkManager _manager;
    private ForestVisualDatabase _database;
    private ForestVisualQualityProfile _quality;
    private PlanetGenerator _planet;
    private TileSystem _tileSystem;
    private Mesh _treeMesh;
    private Mesh _groundVegetationMesh;
    private Material _groundVegetationMaterial;
    private Transform _cameraTransform;
    private bool _pendingInitialBuild;
    private float _baseHexRadius;

    private void OnEnable()
    {
        ResourceManager.OnManagedTileResourceChanged += HandleResourceChanged;
    }

    private void OnDisable()
    {
        ResourceManager.OnManagedTileResourceChanged -= HandleResourceChanged;
        ClearForest();
    }

    private void OnDestroy()
    {
        DestroyRuntimeAssets();
    }

    public void Configure(
        HexMapChunkManager manager,
        ForestVisualDatabase database,
        ForestVisualQualityProfile quality,
        PlanetGenerator planet)
    {
        _manager = manager;
        _database = database;
        _quality = quality;
        _planet = planet;
        _tileSystem = planet != null ? TileSystem.GetForPlanet(planet.planetIndex) : null;
        Camera camera = Camera.main;
        _cameraTransform = camera != null ? camera.transform : null;
    }

    public void Rebuild()
    {
        ClearForest();
        _pendingInitialBuild = false;
        if (_manager == null || _planet == null || _planet.Grid == null ||
            _database == null || _quality == null || !_quality.enabled ||
            _quality.treeDensityMultiplier <= 0f)
            return;

        _tileSystem = TileSystem.GetForPlanet(_planet.planetIndex);
        if (_tileSystem == null || !_tileSystem.IsReady())
        {
            _pendingInitialBuild = true;
            return;
        }

        EnsureTreeMesh();
        EnsureGroundVegetationAssets();
        if (_treeMesh == null) return;
        _baseHexRadius = _planet.Grid.GetLookupData().s;

        int chunksX = _manager.ForestChunkCountX;
        int chunksZ = _manager.ForestChunkCountZ;
        for (int x = 0; x < chunksX; x++)
        {
            for (int z = 0; z < chunksZ; z++)
            {
                HexMapChunk chunk = _manager.GetForestChunk(x, z);
                if (chunk == null) continue;

                ChunkBatch batch = new ChunkBatch { chunk = chunk };
                var profileLookup = new Dictionary<ForestVisualProfile, ProfileBatch>();
                foreach (int tileIndex in chunk.TileIndices)
                    AddTileTrees(tileIndex, chunk, batch, profileLookup);

                if (batch.profiles.Count > 0 || batch.groundVegetationMatrices.Count > 0)
                    _chunks.Add(batch);
            }
        }
    }

    public void ClearForest()
    {
        foreach (ResourceInstance instance in _hiddenFallbacks.Values)
            if (instance != null)
                instance.SetFallbackVisualVisible(true);
        _hiddenFallbacks.Clear();
        _chunks.Clear();
        _renderTransforms.Clear();
    }

    private void HandleResourceChanged(int tileIndex, ResourceData oldResource, ResourceData newResource, int planetIndex)
    {
        if (_manager == null || _planet == null || planetIndex != _planet.planetIndex ||
            _quality == null || !_quality.enabled)
            return;

        _tileSystem = TileSystem.GetForPlanet(_planet.planetIndex);
        if (_tileSystem == null || !_tileSystem.IsReady())
        {
            _pendingInitialBuild = true;
            return;
        }

        HexMapChunk chunk = _manager.GetForestChunkForTile(tileIndex);
        if (chunk == null) return;

        RestoreFallbacksForChunk(chunk);
        for (int i = _chunks.Count - 1; i >= 0; i--)
            if (_chunks[i].chunk == chunk)
                _chunks.RemoveAt(i);

        ChunkBatch batch = new ChunkBatch { chunk = chunk };
        var profileLookup = new Dictionary<ForestVisualProfile, ProfileBatch>();
        foreach (int index in chunk.TileIndices)
            AddTileTrees(index, chunk, batch, profileLookup);

        if (batch.profiles.Count > 0 || batch.groundVegetationMatrices.Count > 0)
            _chunks.Add(batch);
    }

    private void AddTileTrees(
        int tileIndex,
        HexMapChunk chunk,
        ChunkBatch chunkBatch,
        Dictionary<ForestVisualProfile, ProfileBatch> profileLookup)
    {
        HexTileData tile = _tileSystem.GetTileDataFromPlanet(tileIndex, _planet.planetIndex);
        if (tile == null || !tile.isLand || !tile.isPassable) return;
        AddGroundVegetation(tileIndex, tile, chunkBatch);
        if (tile.resource == null) return;

        ForestVisualProfile profile = _database.FindProfile(tile.resource);
        if (profile == null) return;

        if (!profileLookup.TryGetValue(profile, out ProfileBatch profileBatch))
        {
            profileBatch = new ProfileBatch { profile = profile };
            profileLookup.Add(profile, profileBatch);
            chunkBatch.profiles.Add(profileBatch);
        }

        int minTrees = Mathf.Min(profile.treesPerTileMinimum, profile.treesPerTileMaximum);
        int maxTrees = Mathf.Max(profile.treesPerTileMinimum, profile.treesPerTileMaximum);
        int seed = unchecked(_planet.Seed * 486187739 ^ profile.seedSalt);
        int count = ForestDistribution.TreeCount(minTrees, maxTrees, seed, tileIndex);
        int qualityLimit = Mathf.Max(0, _quality.maximumTreesPerTile);
        count = Mathf.Min(qualityLimit, Mathf.RoundToInt(Mathf.Min(count, qualityLimit) * _quality.treeDensityMultiplier));
        if (count <= 0 || GetMaterials(profile) == null)
            return;

        Vector3 center = _tileSystem.GetTileSurfacePosition(tileIndex);
        float hexRadius = _baseHexRadius * profile.spreadRadius;
        int previousCount = profileBatch.localMatrices.Count;
        for (int tree = 0; tree < count; tree++)
        {
            float radius = Mathf.Sqrt(ForestDistribution.UnitValue(seed, tileIndex, tree * 3)) * hexRadius;
            float angle = ForestDistribution.UnitValue(seed, tileIndex, tree * 3 + 1) * Mathf.PI * 2f;
            Vector3 localOffset = new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
            Vector3 worldPosition = center + _manager.transform.TransformVector(localOffset);
            worldPosition.y = _manager.SampleRenderedTerrainSurfaceY(tileIndex, worldPosition.x, worldPosition.z) +
                              profile.groundOffset;

            float yaw = ForestDistribution.UnitValue(seed, tileIndex, tree * 3 + 2) * 360f;
            float scale = Mathf.Lerp(profile.minimumScale, profile.maximumScale,
                ForestDistribution.UnitValue(seed ^ 0x2A65C3D1, tileIndex, tree));
            Quaternion rotation = _manager.transform.rotation * Quaternion.Euler(0f, yaw, 0f);
            Matrix4x4 worldMatrix = Matrix4x4.TRS(worldPosition, rotation, Vector3.one * scale);
            profileBatch.localMatrices.Add(chunk.transform.worldToLocalMatrix * worldMatrix);
        }

        if (profileBatch.localMatrices.Count > previousCount && ResourceManager.Instance != null)
        {
            ResourceInstance fallback = ResourceManager.Instance.GetResourceInstanceAtTile(tileIndex, _planet.planetIndex);
            if (fallback != null)
            {
                fallback.SetFallbackVisualVisible(false);
                _hiddenFallbacks[tileIndex] = fallback;
            }
        }
    }

    private void AddGroundVegetation(int tileIndex, HexTileData tile, ChunkBatch chunkBatch)
    {
        if (!_quality.groundVegetationEnabled || tile.isMountain || _groundVegetationMesh == null ||
            _groundVegetationMaterial == null || _quality.groundVegetationBiomes == null ||
            System.Array.IndexOf(_quality.groundVegetationBiomes, tile.biome) < 0)
            return;

        int minimum = Mathf.Max(0, _quality.groundPlantsPerTileMinimum);
        int maximum = Mathf.Max(minimum, _quality.groundPlantsPerTileMaximum);
        int seed = unchecked(_planet.Seed * 486187739 ^ 0x4F1BBCDC);
        int count = ForestDistribution.TreeCount(minimum, maximum, seed, tileIndex);
        count = Mathf.RoundToInt(count * _quality.treeDensityMultiplier);
        if (count <= 0) return;

        Vector3 center = _tileSystem.GetTileSurfacePosition(tileIndex);
        float radius = _baseHexRadius * _quality.groundVegetationSpreadRadius;
        for (int i = 0; i < count; i++)
        {
            float distance = Mathf.Sqrt(ForestDistribution.UnitValue(seed, tileIndex, i * 3)) * radius;
            float angle = ForestDistribution.UnitValue(seed, tileIndex, i * 3 + 1) * Mathf.PI * 2f;
            Vector3 localOffset = new Vector3(Mathf.Cos(angle) * distance, 0f, Mathf.Sin(angle) * distance);
            Vector3 worldPosition = center + _manager.transform.TransformVector(localOffset);
            worldPosition.y = _manager.SampleRenderedTerrainSurfaceY(tileIndex, worldPosition.x, worldPosition.z) +
                              _quality.groundVegetationOffset;
            float yaw = ForestDistribution.UnitValue(seed, tileIndex, i * 3 + 2) * 360f;
            float scale = Mathf.Lerp(_quality.minimumGroundPlantScale, _quality.maximumGroundPlantScale,
                ForestDistribution.UnitValue(seed ^ 0x2A65C3D1, tileIndex, i));
            Quaternion rotation = _manager.transform.rotation * Quaternion.Euler(0f, yaw, 0f);
            Matrix4x4 worldMatrix = Matrix4x4.TRS(worldPosition, rotation, Vector3.one * scale);
            chunkBatch.groundVegetationMatrices.Add(chunk.transform.worldToLocalMatrix * worldMatrix);
        }
    }

    private void RestoreFallbacksForChunk(HexMapChunk chunk)
    {
        foreach (int tileIndex in chunk.TileIndices)
        {
            if (!_hiddenFallbacks.TryGetValue(tileIndex, out ResourceInstance fallback))
                continue;
            if (fallback != null)
                fallback.SetFallbackVisualVisible(true);
            _hiddenFallbacks.Remove(tileIndex);
        }
    }

    private void LateUpdate()
    {
        if (_manager == null)
            return;

        if (_quality == null || !_quality.enabled || _quality.treeDensityMultiplier <= 0f)
        {
            if (_chunks.Count > 0 || _hiddenFallbacks.Count > 0)
                ClearForest();
            _pendingInitialBuild = true;
            return;
        }

        if (_pendingInitialBuild)
            Rebuild();

        if (!_manager.IsForestLayerVisible || _chunks.Count == 0)
            return;

        if (_cameraTransform == null)
        {
            Camera camera = Camera.main;
            if (camera != null) _cameraTransform = camera.transform;
        }

        int batchLimit = Mathf.Clamp(_quality.maximumInstancesPerBatch, 1, _drawMatrices.Length);
        float maxDistance = Mathf.Max(0f, _quality.maximumDrawDistance);
        float maxDistanceSquared = maxDistance * maxDistance;
        for (int c = 0; c < _chunks.Count; c++)
        {
            ChunkBatch chunkBatch = _chunks[c];
            if (chunkBatch.chunk == null) continue;

            _manager.GetForestRenderTransforms(chunkBatch.chunk.ChunkX, chunkBatch.chunk.ChunkZ, _renderTransforms);
            for (int t = 0; t < _renderTransforms.Count; t++)
            {
                Transform renderTransform = _renderTransforms[t];
                if (renderTransform == null || IsBeyondDrawDistance(renderTransform.position, maxDistanceSquared, maxDistance))
                    continue;

                Matrix4x4 localToWorld = renderTransform.localToWorldMatrix;
                if (chunkBatch.groundVegetationMatrices.Count > 0 && _groundVegetationMesh != null &&
                    _groundVegetationMaterial != null)
                {
                    TransformBatch groundBatch = GetTransformBatch(chunkBatch.groundTransformBatches, renderTransform);
                    if (!groundBatch.initialized || groundBatch.lastLocalToWorld != localToWorld)
                        UpdateWorldMatrices(chunkBatch.groundVegetationMatrices, groundBatch, localToWorld);
                    DrawGroundBatches(groundBatch.worldMatrices, chunkBatch.groundVegetationMatrices.Count,
                        batchLimit, _quality.castShadows, _manager.gameObject.layer);
                }

                for (int p = 0; p < chunkBatch.profiles.Count; p++)
                {
                    ProfileBatch profileBatch = chunkBatch.profiles[p];
                    if (profileBatch.localMatrices.Count == 0) continue;

                    TransformBatch transformBatch = GetTransformBatch(profileBatch.transformBatches, renderTransform);
                    if (!transformBatch.initialized || transformBatch.lastLocalToWorld != localToWorld)
                        UpdateWorldMatrices(profileBatch, transformBatch, localToWorld);

                    Material[] materials = GetMaterials(profileBatch.profile);
                    if (materials == null || materials.Length < 2) continue;
                    DrawBatches(materials, transformBatch.worldMatrices, profileBatch.localMatrices.Count,
                        batchLimit, _quality.castShadows, _manager.gameObject.layer);
                }
            }
        }
    }

    private bool IsBeyondDrawDistance(Vector3 position, float maxDistanceSquared, float maxDistance)
    {
        if (_cameraTransform == null || maxDistance <= 0f) return false;
        return (_cameraTransform.position - position).sqrMagnitude > maxDistanceSquared;
    }

    private static TransformBatch GetTransformBatch(Dictionary<Transform, TransformBatch> batches, Transform transform)
    {
        if (!batches.TryGetValue(transform, out TransformBatch transformBatch))
        {
            transformBatch = new TransformBatch();
            batches.Add(transform, transformBatch);
        }
        return transformBatch;
    }

    private static void UpdateWorldMatrices(ProfileBatch profileBatch, TransformBatch transformBatch, Matrix4x4 localToWorld)
    {
        UpdateWorldMatrices(profileBatch.localMatrices, transformBatch, localToWorld);
    }

    private static void UpdateWorldMatrices(List<Matrix4x4> localMatrices, TransformBatch transformBatch, Matrix4x4 localToWorld)
    {
        int count = localMatrices.Count;
        if (transformBatch.worldMatrices == null || transformBatch.worldMatrices.Length != count)
            transformBatch.worldMatrices = new Matrix4x4[count];

        for (int i = 0; i < count; i++)
            transformBatch.worldMatrices[i] = localToWorld * localMatrices[i];

        transformBatch.lastLocalToWorld = localToWorld;
        transformBatch.initialized = true;
    }

    private void DrawBatches(Material[] materials, Matrix4x4[] matrices, int count, int batchLimit, bool castShadows, int layer)
    {
        ShadowCastingMode shadowMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        for (int start = 0; start < count; start += batchLimit)
        {
            int batchCount = Mathf.Min(batchLimit, count - start);
            System.Array.Copy(matrices, start, _drawMatrices, 0, batchCount);
            Graphics.DrawMeshInstanced(_treeMesh, 0, materials[0], _drawMatrices, batchCount, null,
                shadowMode, false, layer);
            Graphics.DrawMeshInstanced(_treeMesh, 1, materials[1], _drawMatrices, batchCount, null,
                shadowMode, false, layer);
        }

    }

    private void DrawGroundBatches(Matrix4x4[] matrices, int count, int batchLimit, bool castShadows, int layer)
    {
        ShadowCastingMode shadowMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        for (int start = 0; start < count; start += batchLimit)
        {
            int batchCount = Mathf.Min(batchLimit, count - start);
            System.Array.Copy(matrices, start, _drawMatrices, 0, batchCount);
            Graphics.DrawMeshInstanced(_groundVegetationMesh, 0, _groundVegetationMaterial,
                _drawMatrices, batchCount, null, shadowMode, false, layer);
        }
    }

    private Material[] GetMaterials(ForestVisualProfile profile)
    {
        if (_materials.TryGetValue(profile, out Material[] materials))
            return materials;

        Shader shader = Shader.Find("HDRP/Lit");
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        if (shader == null) return null;

        Material bark = CreateInstancedMaterial(profile.barkMaterial, shader, profile.barkTint);
        Material foliage = CreateInstancedMaterial(profile.foliageMaterial, shader, profile.foliageTint);
        materials = new[] { bark, foliage };
        _materials.Add(profile, materials);
        return materials;
    }

    private static Material CreateInstancedMaterial(Material source, Shader fallbackShader, Color tint)
    {
        Material material = source != null ? new Material(source) : new Material(fallbackShader);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", tint);
        if (material.HasProperty("_Color")) material.SetColor("_Color", tint);
        material.enableInstancing = true;
        return material;
    }

    private void EnsureTreeMesh()
    {
        if (_treeMesh != null) return;

        var vertices = new List<Vector3>(96);
        var barkTriangles = new List<int>(48);
        var foliageTriangles = new List<int>(144);
        AddTrunk(vertices, barkTriangles);
        AddCanopyTier(vertices, foliageTriangles, 0.68f, 1.48f, 0.60f, 0.015f, 7);
        AddCanopyTier(vertices, foliageTriangles, 1.14f, 1.98f, 0.43f, 0.01f, 7);
        AddCanopyTier(vertices, foliageTriangles, 1.55f, 2.45f, 0.27f, 0f, 7);

        _treeMesh = new Mesh { name = "Procedural Low-Poly Tree" };
        _treeMesh.SetVertices(vertices);
        _treeMesh.subMeshCount = 2;
        _treeMesh.SetTriangles(barkTriangles, 0);
        _treeMesh.SetTriangles(foliageTriangles, 1);
        _treeMesh.RecalculateNormals();
        _treeMesh.RecalculateBounds();
    }

    private void EnsureGroundVegetationAssets()
    {
        if (_groundVegetationMesh == null)
        {
            _groundVertices.Clear();
            _groundTriangles.Clear();
            for (int blade = 0; blade < 3; blade++)
            {
                float angle = blade * Mathf.PI / 3f;
                Vector3 side = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 0.075f;
                int start = _groundVertices.Count;
                _groundVertices.Add(-side);
                _groundVertices.Add(side);
                _groundVertices.Add(new Vector3(0f, 0.32f, 0f));
                _groundTriangles.Add(start);
                _groundTriangles.Add(start + 1);
                _groundTriangles.Add(start + 2);
            }

            _groundVegetationMesh = new Mesh { name = "Procedural Ground Grass Clump" };
            _groundVegetationMesh.SetVertices(_groundVertices);
            _groundVegetationMesh.SetTriangles(_groundTriangles, 0);
            _groundVegetationMesh.RecalculateNormals();
            _groundVegetationMesh.RecalculateBounds();
        }

        if (_groundVegetationMaterial == null)
        {
            Shader shader = Shader.Find("HDRP/Lit");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (shader == null) return;
            _groundVegetationMaterial = CreateInstancedMaterial(null, shader, _quality.groundVegetationTint);
        }
    }

    private static void AddTrunk(List<Vector3> vertices, List<int> triangles)
    {
        const int sides = 7;
        const float radius = 0.095f;
        const float height = 0.88f;
        int start = vertices.Count;
        for (int i = 0; i < sides; i++)
        {
            float a0 = i * Mathf.PI * 2f / sides;
            float a1 = (i + 1) * Mathf.PI * 2f / sides;
            vertices.Add(new Vector3(Mathf.Cos(a0) * radius, 0f, Mathf.Sin(a0) * radius));
            vertices.Add(new Vector3(Mathf.Cos(a1) * radius, 0f, Mathf.Sin(a1) * radius));
            vertices.Add(new Vector3(Mathf.Cos(a1) * radius * 0.78f, height, Mathf.Sin(a1) * radius * 0.78f));
            vertices.Add(new Vector3(Mathf.Cos(a0) * radius * 0.78f, height, Mathf.Sin(a0) * radius * 0.78f));
            int v = start + i * 4;
            triangles.Add(v); triangles.Add(v + 1); triangles.Add(v + 2);
            triangles.Add(v); triangles.Add(v + 2); triangles.Add(v + 3);
        }
    }

    private static void AddCanopyTier(
        List<Vector3> vertices,
        List<int> triangles,
        float baseY,
        float topY,
        float baseRadius,
        float topRadius,
        int sides)
    {
        int start = vertices.Count;
        for (int i = 0; i < sides; i++)
        {
            float a0 = i * Mathf.PI * 2f / sides;
            float a1 = (i + 1) * Mathf.PI * 2f / sides;
            vertices.Add(new Vector3(Mathf.Cos(a0) * baseRadius, baseY, Mathf.Sin(a0) * baseRadius));
            vertices.Add(new Vector3(Mathf.Cos(a1) * baseRadius, baseY, Mathf.Sin(a1) * baseRadius));
            vertices.Add(new Vector3(Mathf.Cos(a1) * topRadius, topY, Mathf.Sin(a1) * topRadius));
            vertices.Add(new Vector3(Mathf.Cos(a0) * topRadius, topY, Mathf.Sin(a0) * topRadius));
            int v = start + i * 4;
            triangles.Add(v); triangles.Add(v + 1); triangles.Add(v + 2);
            triangles.Add(v); triangles.Add(v + 2); triangles.Add(v + 3);
        }
    }

    private static void DestroyRuntimeAsset(Object asset)
    {
        if (asset == null) return;
        if (Application.isPlaying) Destroy(asset);
        else DestroyImmediate(asset);
    }

    private void DestroyRuntimeAssets()
    {
        DestroyRuntimeAsset(_treeMesh);
        _treeMesh = null;
        DestroyRuntimeAsset(_groundVegetationMesh);
        _groundVegetationMesh = null;
        DestroyRuntimeAsset(_groundVegetationMaterial);
        _groundVegetationMaterial = null;
        foreach (Material[] pair in _materials.Values)
        {
            if (pair == null) continue;
            for (int i = 0; i < pair.Length; i++)
                DestroyRuntimeAsset(pair[i]);
        }
        _materials.Clear();
    }
}
