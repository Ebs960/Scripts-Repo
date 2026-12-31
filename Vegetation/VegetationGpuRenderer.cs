using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Per-frame inputs for <see cref="VegetationGpuRenderer.Render"/>.</summary>
public struct VegetationRenderContext
{
    public Camera camera;
    public int wrapRevision;
    public Matrix4x4 mapTransform;
    public VegetationQualityPreset preset;
    /// <summary>World size of one hex radius; profile distances are multiplied by it.</summary>
    public float distanceUnit;
    /// <summary>Extra multiplier on profile distances (tactical boards are viewed closer).</summary>
    public float distanceScale;
    /// <summary>Fills the root matrices a chunk is drawn with (the chunk plus horizontal wrap copies).</summary>
    public Action<int, List<Matrix4x4>> getRoots;
    public Color seasonTint;
    public VegetationLighting lighting;
    public VegetationDatabase database;
    public int layer;
}

/// <summary>
/// GPU-instanced renderer for decorative vegetation shared by the campaign map and tactical boards.
/// Instances are stored per model and chunk in lightweight lists, concatenated into one structured
/// buffer per model when they change, and drawn with <see cref="Graphics.RenderMeshPrimitives"/>:
/// one draw per model LOD part covering every visible chunk copy, with chunk frustum/distance
/// culling on the CPU and per-instance distance thinning, LOD crossfade and fog of war on the GPU.
/// Trees are heavier and fewer, so they are picked one by one: only those in view are drawn, each at the one
/// level of detail that fits its distance, and their shadows come from the simpler levels.
/// No GameObjects, MonoBehaviours or colliders are created for decorative instances.
/// </summary>
public sealed class VegetationGpuRenderer : IDisposable
{
    private struct RangeData
    {
        public const int Stride = 80;
        public uint start;
        public uint count;
        public uint end;
        public uint copy;
        public Matrix4x4 root;
    }

    private struct VisibleCopy
    {
        public int chunk;
        public Matrix4x4 root;
        public Bounds bounds;
        public float minDistance;
        public float maxDistance;
    }

    private struct Plant
    {
        public const int Stride = 8;
        public uint instance;
        public uint copy;
    }

    /// <summary>The trees picked for one draw call.</summary>
    private sealed class PlantList
    {
        public Plant[] items = new Plant[64];
        public int count;
        public GraphicsBuffer buffer;
        public Vector3 min, max;

        public void Clear()
        {
            count = 0;
            min = Vector3.positiveInfinity;
            max = Vector3.negativeInfinity;
        }

        public void Add(int instance, int copy, Vector3 position)
        {
            if (count == items.Length) Array.Resize(ref items, count * 2);
            items[count++] = new Plant { instance = (uint)instance, copy = (uint)copy };
            min = Vector3.Min(min, position);
            max = Vector3.Max(max, position);
        }

        public void Upload()
        {
            if (count == 0) return;
            if (buffer == null || buffer.count < count)
            {
                buffer?.Release();
                buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Mathf.NextPowerOfTwo(count), Plant.Stride);
            }
            buffer.SetData(items, 0, 0, count);
        }
    }

    private sealed class ModelBatch
    {
        public VegetationModel model;
        /// <summary>Trees: picked one by one. Everything else is drawn by the chunk.</summary>
        public bool picked;
        public VegetationInstance[] all = Array.Empty<VegetationInstance>();
        public readonly List<PlantList> plants = new(); // one list per level of detail in use
        public readonly PlantList[] shadows = { new PlantList(), new PlantList() }; // near, far
        public List<VegetationInstance>[] chunks = Array.Empty<List<VegetationInstance>>();
        public int[] chunkStart = Array.Empty<int>();
        public int total;
        public float largest; // biggest instance scale, to keep the draw bounds safe
        public bool dirty;
        public readonly HashSet<int> dirtyChunks = new();
        public GraphicsBuffer instances;
        public GraphicsBuffer[] ranges;
        public readonly Dictionary<int, RangeData[]> previous = new();
        public readonly Dictionary<int, int> lengths = new();
        public RangeData[] staging = new RangeData[16];
    }

    private static readonly int InstancesId = Shader.PropertyToID("_VegInstances");
    private static readonly int RangesId = Shader.PropertyToID("_VegRanges");
    private static readonly int RangeCountId = Shader.PropertyToID("_VegRangeCount");
    private static readonly int TileStatesId = Shader.PropertyToID("_VegTileStates");
    private static readonly int TileStateCountId = Shader.PropertyToID("_VegTileStateCount");
    private static readonly int PartMatrixId = Shader.PropertyToID("_VegPartMatrix");
    private static readonly int ShadowStrengthId = Shader.PropertyToID("_VegShadowStrength");
    private static readonly int ShadowDistanceId = Shader.PropertyToID("_VegShadowDistance");
    private static readonly int LodRangeId = Shader.PropertyToID("_VegLodRange");
    private static readonly int ThinningId = Shader.PropertyToID("_VegThinning");
    private static readonly int ModelId = Shader.PropertyToID("_VegModel");
    private static readonly int SeasonTintId = Shader.PropertyToID("_VegSeasonTint");
    private static readonly int CameraPositionId = Shader.PropertyToID("_VegCameraPositionWS");
    private static readonly int WindId = Shader.PropertyToID("_VegWind");
    private static readonly int WindParamsId = Shader.PropertyToID("_VegWindParams");
    private static readonly int LightDirId = Shader.PropertyToID("_VegLightDirWS");
    private static readonly int LightColorId = Shader.PropertyToID("_VegLightColor");
    private static readonly int SkyAmbientId = Shader.PropertyToID("_VegSkyAmbient");
    private static readonly int GroundAmbientId = Shader.PropertyToID("_VegGroundAmbient");
    private static readonly int PlantsId = Shader.PropertyToID("_VegPlants");
    private static readonly int PickedId = Shader.PropertyToID("_VegPicked");
    private static readonly int ClockId = Shader.PropertyToID("_VegClock");
    private static readonly int SunDirId = Shader.PropertyToID("_VegSunDirWS");

    private readonly List<ModelBatch> _batches = new List<ModelBatch>();
    private readonly Dictionary<VegetationModel, ModelBatch> _batchByModel = new Dictionary<VegetationModel, ModelBatch>();
    private readonly List<Matrix4x4> _roots = new List<Matrix4x4>(4);
    private readonly List<VisibleCopy> _visible = new List<VisibleCopy>(256);
    private readonly Plane[] _planes = new Plane[6];
    private readonly Vector4[] _sides = new Vector4[6]; // the same planes, quicker to test thousands of trees against
    private readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();
    private readonly List<int> _lodIndices = new List<int>(4);
    private readonly List<float> _lodStarts = new List<float>(4);
    private Bounds[] _chunkBounds = Array.Empty<Bounds>();
    private bool[] _chunkHasBounds = Array.Empty<bool>();
    private GraphicsBuffer _tileStates;
    private int _tileStateCount;
    private uint[] _tileStateValues = Array.Empty<uint>();
    private GraphicsBuffer _roots80, _noPlants;
    private RangeData[] _rootValues = new RangeData[64];
    private bool _disposed;

    public VegetationModelLibrary Library { get; }
    public int ChunkCount => _chunkBounds.Length;
    public bool IsValid => Library != null && Library.IsValid && SystemInfo.supportsComputeShaders;

    public int InstanceCount
    {
        get
        {
            int total = 0;
            for (int i = 0; i < _batches.Count; i++)
                foreach (List<VegetationInstance> list in _batches[i].chunks)
                    if (list != null) total += list.Count;
            return total;
        }
    }

    public VegetationGpuRenderer(VegetationModelLibrary library)
    {
        Library = library;
        _tileStates = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, sizeof(uint));
        _tileStates.SetData(new[] { VegetationTileState.Visible });
        // Some platforms skip a draw when any buffer of the shader is unset.
        _noPlants = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, Plant.Stride);
        _noPlants.SetData(new[] { new Plant() });
    }

    /// <summary>Clears every instance and resizes the chunk table.</summary>
    public void Reset(int chunkCount)
    {
        visibilityDirty = true;
        chunkCount = Mathf.Max(1, chunkCount);
        _chunkBounds = new Bounds[chunkCount];
        _chunkHasBounds = new bool[chunkCount];
        foreach (ModelBatch batch in _batches)
        {
            batch.chunks = new List<VegetationInstance>[chunkCount];
            batch.chunkStart = new int[chunkCount + 1];
            batch.total = 0;
            batch.dirtyChunks.Clear();
            batch.dirty = true;
        }
    }

    public void ClearChunk(int chunk)
    {
        visibilityDirty = true;
        if ((uint)chunk >= (uint)_chunkBounds.Length) return;
        _chunkHasBounds[chunk] = false;
        foreach (ModelBatch batch in _batches)
        {
            List<VegetationInstance> list = batch.chunks[chunk];
            if (list == null || list.Count == 0) continue;
            list.Clear();
            batch.dirtyChunks.Add(chunk);
            batch.dirty = true;
        }
    }

    /// <summary>Adds an instance whose position is in the space of the chunk's root matrices.</summary>
    public void Add(int chunk, VegetationModel model, in VegetationInstance instance)
    {
        visibilityDirty = true;
        if (model == null || (uint)chunk >= (uint)_chunkBounds.Length) return;
        ModelBatch batch = GetBatch(model);
        List<VegetationInstance> list = batch.chunks[chunk] ??= new List<VegetationInstance>(32);
        list.Add(instance);
        batch.dirtyChunks.Add(chunk);
        batch.dirty = true;

        float height = Mathf.Max(0.001f, model.nativeHeight * instance.scale);
        float radius = Mathf.Max(height * 0.6f, model.nativeFootprint * instance.scale * 0.6f);
        var bounds = new Bounds(instance.position + Vector3.up * (height * 0.5f), new Vector3(radius * 2f, height * 1.3f, radius * 2f));
        if (_chunkHasBounds[chunk]) _chunkBounds[chunk].Encapsulate(bounds);
        else { _chunkBounds[chunk] = bounds; _chunkHasBounds[chunk] = true; }
    }

    public int CountInChunk(int chunk)
    {
        int total = 0;
        if ((uint)chunk >= (uint)_chunkBounds.Length) return 0;
        foreach (ModelBatch batch in _batches)
            if (batch.chunks[chunk] != null) total += batch.chunks[chunk].Count;
        return total;
    }

    /// <summary>Copies the trees standing on one tile into <paramref name="found"/>.</summary>
    public void GetTrees(int chunk, uint tile, List<(VegetationModel model, VegetationInstance instance)> found)
    {
        if ((uint)chunk >= (uint)_chunkBounds.Length) return;
        foreach (ModelBatch batch in _batches)
        {
            if (!batch.picked || batch.model == Library.Stump || batch.chunks[chunk] == null) continue;
            foreach (VegetationInstance instance in batch.chunks[chunk])
                if (instance.tile == tile) found.Add((batch.model, instance));
        }
    }

    /// <summary>Iterates stored instances (tests and debugging).</summary>
    public IEnumerable<(VegetationModel model, int chunk, VegetationInstance instance)> EnumerateInstances()
    {
        foreach (ModelBatch batch in _batches)
            for (int c = 0; c < batch.chunks.Length; c++)
                if (batch.chunks[c] != null)
                    foreach (VegetationInstance instance in batch.chunks[c])
                        yield return (batch.model, c, instance);
    }

    /// <summary>Uploads per-tile fog/snow state (see <see cref="VegetationTileState"/>).</summary>
    public void SetTileStates(uint[] states, int count)
    {
        if (_disposed) return;
        visibilityDirty = true; // trees in the dark are not even picked
        count = states == null ? 0 : Mathf.Min(count, states.Length);
        if (count <= 0)
        {
            _tileStateCount = 0;
            return;
        }
        if (_tileStates == null || _tileStates.count < count)
        {
            _tileStates?.Release();
            _tileStates = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Mathf.NextPowerOfTwo(count), sizeof(uint));
        }
        _tileStates.SetData(states, 0, 0, count);
        _tileStateCount = count;
        _tileStateValues = states;
    }

    public static void SetGlobals(Camera camera, VegetationDatabase database, VegetationQualityPreset preset,
        in VegetationLighting lighting, float distanceUnit)
    {
        if (camera != null) Shader.SetGlobalVector(CameraPositionId, camera.transform.position);
        Vector2 direction = database != null ? database.windDirection : new Vector2(0.8f, 0.6f);
        if (direction.sqrMagnitude < 1e-6f) direction = Vector2.right;
        direction.Normalize();
        float speed = database != null ? database.windSpeed : 1.2f;
        float intensity = database != null ? database.windIntensity : 0.35f;
        float gustScale = database != null ? database.windGustScale : 0.08f;
        bool wind = preset == null || preset.wind;
        Shader.SetGlobalVector(WindId, new Vector4(direction.x, direction.y, speed, intensity));
        Shader.SetGlobalVector(WindParamsId, new Vector4(gustScale / Mathf.Max(0.0001f, distanceUnit), wind ? 1f : 0f, lighting.contactStrength, 0f));

        Vector3 light = lighting.lightDirection.sqrMagnitude > 1e-6f ? lighting.lightDirection.normalized : Vector3.up;
        Shader.SetGlobalVector(LightDirId, light);
        // The terrain material receives these as colors, which Unity converts to linear. Match it here.
        Color lightColor = lighting.lightColor.linear, sky = lighting.skyAmbient.linear, bounce = lighting.groundAmbient.linear;
        Shader.SetGlobalVector(LightColorId, new Vector4(lightColor.r, lightColor.g, lightColor.b, lighting.directionalStrength));
        Shader.SetGlobalVector(SkyAmbientId, new Vector4(sky.r, sky.g, sky.b, lighting.ambientFloor));
        Shader.SetGlobalVector(GroundAmbientId, new Vector4(bounce.r, bounce.g, bounce.b, lighting.wrap));
        Shader.SetGlobalFloat(ShadowStrengthId, lighting.shadowStrength);
        Shader.SetGlobalFloat(ClockId, Time.time);
        Light sun = RenderSettings.sun;
        Vector3 toSun = sun != null ? -sun.transform.forward : light;
        Shader.SetGlobalVector(SunDirId, new Vector4(toSun.x, toSun.y, toSun.z, 0.09f * distanceUnit));
    }

    Matrix4x4 lastView, lastMap;
    int lastRevision;
    float lastDistance;
    VegetationQualityPreset lastPreset;
    bool visibilityDirty = true;
    public void Render(in VegetationRenderContext context)
    {
        if (_disposed || !IsValid || context.camera == null || context.preset == null || !context.preset.enabled)
            return;

        float unit = Mathf.Max(0.0001f, context.distanceUnit) * Mathf.Max(0.01f, context.distanceScale <= 0f ? 1f : context.distanceScale);
        SetGlobals(context.camera, context.database, context.preset, context.lighting, context.distanceUnit);

        foreach (ModelBatch batch in _batches)
            if (batch.dirty) Upload(batch);

        var view = context.camera.nonJitteredProjectionMatrix * context.camera.worldToCameraMatrix;
        float distance = 0;
        foreach (var quality in context.preset.categories)
            if (quality != null) distance = Mathf.Max(distance, quality.maxDistance);
        distance = (distance + context.preset.crossfadeBand) * unit;
        bool pick = false;
        if (visibilityDirty || context.wrapRevision != lastRevision || lastView != view ||
            context.mapTransform != lastMap || context.preset != lastPreset || lastDistance != distance || context.mapTransform == default(Matrix4x4))
        {
            CollectVisibleCopies(context);
            UploadRoots();
            pick = true;
            visibilityDirty = false;
            lastDistance = distance;
            lastView = view;
            lastRevision = context.wrapRevision;
            lastMap = context.mapTransform;
            lastPreset = context.preset;
        }
        if (_visible.Count == 0) return;

        float band = Mathf.Max(0.001f, context.preset.crossfadeBand * unit);
        foreach (ModelBatch batch in _batches)
        {
            if (batch.total == 0 || batch.instances == null) continue;
            VegetationModel model = batch.model;
            VegetationCategoryQuality quality = context.preset.Get(model.category);
            if (quality == null || quality.maxDistance <= 0f) continue;

            bool grass = model.category == VegetationCategory.Grass;
            bool campaignGrass = grass && context.mapTransform != default(Matrix4x4);
            float zoom = context.camera.orthographic ? context.camera.orthographicSize :
                Mathf.Abs(context.camera.transform.position.y - context.mapTransform.GetColumn(3).y);
            float grassFade = campaignGrass ? 1f - Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(10f,32f,zoom / unit)) : 1f;
            if (grassFade <= 0.005f) continue;
            float maxDistance = quality.maxDistance * unit * Mathf.Lerp(0.45f,1f,grassFade);
            float fade = Mathf.Max(0.001f, quality.fadeLength * unit);
            BuildLodSchedule(model, quality, unit, maxDistance);
            var thinning = new Vector4(Mathf.Min(quality.thinningStart * unit, maxDistance * 0.98f), maxDistance, quality.minimumDensity, grassFade);
            var modelParams = new Vector4(model.nativeHeight, model.windResponse, grass ? 1f : 0f, VegetationCategories.IsFoliage(model.category) ? 1f : 0f);
            if (batch.picked)
            {
                float shadowDistance = quality.castShadows ? quality.shadowDistance * unit : 0f;
                if (pick) PickPlants(batch, context.camera.transform.position, thinning, band, fade, shadowDistance);
                DrawPlants(batch, context, thinning, modelParams, band, fade, shadowDistance);
                continue;
            }

            for (int l = 0; l < _lodIndices.Count; l++)
            {
                float near = _lodStarts[l];
                bool last = l == _lodIndices.Count - 1;
                float far = last ? maxDistance - fade * 0.5f : _lodStarts[l + 1];
                float farBand = last ? fade : band;
                if (far <= near) continue;

                int rangeCount = FillRanges(batch, near - band * 0.5f, far + farBand * 0.5f, out Bounds bounds, out int instanceCount);
                if (rangeCount == 0 || instanceCount == 0) continue;

                int lodIndex = _lodIndices[l];
                GraphicsBuffer ranges = GetRangeBuffer(batch, lodIndex, rangeCount);
                bool changed = !batch.lengths.TryGetValue(lodIndex, out int length) || length != rangeCount;
                if (!batch.previous.TryGetValue(lodIndex,out var previous) || previous.Length < rangeCount)
                {
                    previous = batch.previous[lodIndex] = new RangeData[ranges.count];
                    changed = true;
                }
                for (int j=0; !changed && j<rangeCount; j++)
                {
                    var a = previous[j]; var b = batch.staging[j];
                    changed = a.start != b.start || a.count != b.count || a.end != b.end || a.copy != b.copy || a.root != b.root;
                }
                if (changed)
                {
                    ranges.SetData(batch.staging, 0, 0, rangeCount);
                    Array.Copy(batch.staging, previous, rangeCount);
                    batch.lengths[lodIndex] = rangeCount;
                }

                VegetationLod lod = model.lods[lodIndex];
                int meshLod = lod.isBillboard ? int.MaxValue : CountMeshLodsBefore(model, lodIndex);
                bool shadows = !grass && quality.castShadows && near < quality.shadowDistance * unit && bounds.SqrDistance(context.camera.transform.position) < Mathf.Pow(quality.shadowDistance * unit, 2f) && !lod.isBillboard && meshLod <= quality.maxShadowLod;

                _block.Clear();
                _block.SetBuffer(InstancesId, batch.instances);
                _block.SetBuffer(RangesId, ranges);
                _block.SetInteger(RangeCountId, rangeCount);
                _block.SetInteger(PickedId, 0);
                _block.SetBuffer(PlantsId, _noPlants);
                _block.SetBuffer(TileStatesId, _tileStates);
                _block.SetInteger(TileStateCountId, _tileStateCount);
                _block.SetFloat(ShadowDistanceId,quality.shadowDistance*unit);
                _block.SetVector(LodRangeId, new Vector4(l == 0 ? -1e9f : near, far, band, farBand));
                _block.SetVector(ThinningId, thinning);
                _block.SetVector(ModelId, modelParams);
                _block.SetVector(SeasonTintId, context.seasonTint);

                foreach (VegetationPart part in lod.parts)
                {
                    if (part.mesh == null || part.material == null) continue;
                    _block.SetMatrix(PartMatrixId, part.partMatrix);
                    var renderParams = new RenderParams(part.material)
                    {
                        worldBounds = bounds,
                        shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off,
                        receiveShadows = true,
                        layer = context.layer,
                        camera = context.camera,
                        matProps = _block,
                    };
                    Graphics.RenderMeshPrimitives(renderParams, part.mesh, part.submesh, instanceCount);
                }
            }
        }
    }

    /// <summary>The placement of every visible chunk copy, for trees that are picked one by one.</summary>
    private void UploadRoots()
    {
        int count = _visible.Count;
        if (count == 0) return;
        if (_rootValues.Length < count) _rootValues = new RangeData[Mathf.NextPowerOfTwo(count)];
        for (int i = 0; i < count; i++) _rootValues[i].root = _visible[i].root;
        if (_roots80 == null || _roots80.count < count)
        {
            _roots80?.Release();
            _roots80 = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Mathf.NextPowerOfTwo(count), RangeData.Stride);
        }
        _roots80.SetData(_rootValues, 0, 0, count);
    }

    /// <summary>
    /// Sorts the trees of a model into the levels of detail by the distances of <see cref="BuildLodSchedule"/>, leaving out
    /// what is outside the view, hidden by fog of war, too far away or thinned out. Matches the tests in the shader.
    /// </summary>
    private void PickPlants(ModelBatch batch, Vector3 eye, Vector4 thinning, float band, float fade, float shadowDistance)
    {
        int levels = _lodIndices.Count;
        while (batch.plants.Count < levels) batch.plants.Add(new PlantList());
        foreach (PlantList list in batch.plants) list.Clear();
        batch.shadows[0].Clear();
        batch.shadows[1].Clear();

        float maxDistance = thinning.y;
        // Halfway through the change to the second level its shape casts the shadow as well.
        float nearShadow = levels > 1 ? _lodStarts[1] : float.MaxValue;
        uint states = (uint)Mathf.Min(_tileStateCount, _tileStateValues.Length);
        VegetationInstance[] all = batch.all;
        for (int v = 0; v < _visible.Count; v++)
        {
            VisibleCopy copy = _visible[v];
            if (copy.minDistance > maxDistance) continue;
            int start = batch.chunkStart[copy.chunk], end = batch.chunkStart[copy.chunk + 1];
            if (start == end) continue;
            Matrix4x4 m = copy.root;
            float size = Mathf.Max(0.0001f, Mathf.Sqrt(m.m01 * m.m01 + m.m11 * m.m11 + m.m21 * m.m21));
            float halfHeight = batch.model.nativeHeight * 0.5f * size, reach = Mathf.Max(batch.model.nativeHeight, batch.model.nativeFootprint) * 0.72f * size;
            for (int i = start; i < end; i++)
            {
                ref VegetationInstance plant = ref all[i];
                if (plant.tile < states && (_tileStateValues[plant.tile] & VegetationTileState.FogMask) == 0u) continue;
                Vector3 p = plant.position;
                var foot = new Vector3(
                    m.m00 * p.x + m.m01 * p.y + m.m02 * p.z + m.m03,
                    m.m10 * p.x + m.m11 * p.y + m.m12 * p.z + m.m13,
                    m.m20 * p.x + m.m21 * p.y + m.m22 * p.z + m.m23);
                float dx = foot.x - eye.x, dy = foot.y - eye.y, dz = foot.z - eye.z;
                float distance = Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
                if (distance > maxDistance) continue;
                float thin = Mathf.Clamp01((distance - thinning.x) / Mathf.Max(0.001f, thinning.y - thinning.x));
                if (Mathf.Lerp(1f, thinning.z, thin) * thinning.w <= plant.random) continue;

                float radius = reach * plant.scale;
                // A felled tree reaches a full height to the side.
                if (plant.life.y > 0f) radius *= 2f;
                // Shadows reach into the picture from trees that stand just outside of it.
                float outside = -radius - 3f * halfHeight * plant.scale;
                float inside = Inside(foot.x, foot.y + halfHeight * plant.scale, foot.z, outside);
                if (inside <= outside) continue;
                if (inside > -radius)
                    for (int l = 0; l < levels; l++)
                    {
                        float near = _lodStarts[l];
                        bool last = l == levels - 1;
                        float far = last ? maxDistance - fade * 0.5f : _lodStarts[l + 1];
                        if (distance >= near - band * 0.5f && distance < far + (last ? fade : band) * 0.5f) batch.plants[l].Add(i, v, foot);
                    }
                if (distance < shadowDistance)
                    batch.shadows[distance < nearShadow ? 0 : 1].Add(i, v, foot);
            }
        }
        foreach (PlantList list in batch.plants) list.Upload();
        batch.shadows[0].Upload();
        batch.shadows[1].Upload();
    }

    /// <summary>Distance to the nearest side of the view, negative outside. Stops looking once it falls below the limit.</summary>
    private float Inside(float x, float y, float z, float limit)
    {
        float nearest = float.MaxValue;
        for (int i = 0; i < _sides.Length; i++)
        {
            ref Vector4 side = ref _sides[i];
            float d = side.x * x + side.y * y + side.z * z + side.w;
            if (d >= nearest) continue;
            nearest = d;
            if (d <= limit) break;
        }
        return nearest;
    }

    private void DrawPlants(ModelBatch batch, in VegetationRenderContext context, Vector4 thinning, Vector4 modelParams, float band, float fade, float shadowDistance)
    {
        int levels = Mathf.Min(_lodIndices.Count, batch.plants.Count);
        for (int l = 0; l < levels; l++)
        {
            bool last = l == levels - 1;
            var range = new Vector4(l == 0 ? -1e9f : _lodStarts[l], last ? thinning.y - fade * 0.5f : _lodStarts[l + 1], band, last ? fade : band);
            DrawPlants(batch, batch.plants[l], _lodIndices[l], ShadowCastingMode.Off, range, context, thinning, modelParams, shadowDistance);
        }
        int simplest = batch.model.MeshLodCount - 1;
        var whole = new Vector4(-1e9f, 1e9f, band, band);
        DrawPlants(batch, batch.shadows[0], Mathf.Min(1, simplest), ShadowCastingMode.ShadowsOnly, whole, context, thinning, modelParams, shadowDistance);
        DrawPlants(batch, batch.shadows[1], simplest, ShadowCastingMode.ShadowsOnly, whole, context, thinning, modelParams, shadowDistance);
    }

    private void DrawPlants(ModelBatch batch, PlantList list, int lodIndex, ShadowCastingMode shadows, Vector4 lodRange,
        in VegetationRenderContext context, Vector4 thinning, Vector4 modelParams, float shadowDistance)
    {
        if (list.count == 0 || list.buffer == null || _roots80 == null || lodIndex < 0) return;
        float room = Mathf.Max(batch.model.nativeHeight, batch.model.nativeFootprint) * 2f * Mathf.Max(1f, batch.largest);
        var bounds = new Bounds((list.min + list.max) * 0.5f, list.max - list.min + Vector3.one * (room * 2f));

        _block.Clear();
        _block.SetBuffer(InstancesId, batch.instances);
        _block.SetBuffer(RangesId, _roots80);
        _block.SetInteger(RangeCountId, _visible.Count);
        _block.SetInteger(PickedId, 1);
        _block.SetBuffer(PlantsId, list.buffer);
        _block.SetBuffer(TileStatesId, _tileStates);
        _block.SetInteger(TileStateCountId, _tileStateCount);
        _block.SetFloat(ShadowDistanceId, shadowDistance);
        _block.SetVector(LodRangeId, lodRange);
        _block.SetVector(ThinningId, thinning);
        _block.SetVector(ModelId, modelParams);
        _block.SetVector(SeasonTintId, context.seasonTint);
        foreach (VegetationPart part in batch.model.lods[lodIndex].parts)
        {
            if (part.mesh == null || part.material == null) continue;
            _block.SetMatrix(PartMatrixId, part.partMatrix);
            var renderParams = new RenderParams(part.material)
            {
                worldBounds = bounds,
                shadowCastingMode = shadows,
                receiveShadows = true,
                layer = context.layer,
                camera = context.camera,
                matProps = _block,
            };
            Graphics.RenderMeshPrimitives(renderParams, part.mesh, part.submesh, list.count);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (ModelBatch batch in _batches) ReleaseBatch(batch);
        _batches.Clear();
        _batchByModel.Clear();
        _tileStates?.Release();
        _tileStates = null;
        _roots80?.Release();
        _roots80 = null;
        _noPlants?.Release();
        _noPlants = null;
    }

    private ModelBatch GetBatch(VegetationModel model)
    {
        if (_batchByModel.TryGetValue(model, out ModelBatch batch)) return batch;
        batch = new ModelBatch
        {
            model = model,
            picked = model.category == VegetationCategory.Tree || model.category == VegetationCategory.DeadTree || model.category == VegetationCategory.Cactus,
            chunks = new List<VegetationInstance>[_chunkBounds.Length],
            chunkStart = new int[_chunkBounds.Length + 1],
            ranges = new GraphicsBuffer[Mathf.Max(1, model.lods.Count)],
        };
        _batchByModel[model] = batch;
        _batches.Add(batch);
        return batch;
    }

    internal void AddMemoryStats(ref long instances,ref long bytes)
    {
        if (_tileStates != null) bytes += (long)_tileStates.count * _tileStates.stride;
        foreach (var batch in _batches)
        {
            instances += batch.total;
            if (batch.instances != null) bytes += (long)batch.instances.count * batch.instances.stride;
            foreach (var list in batch.plants)
                if (list.buffer != null) bytes += (long)list.buffer.count * Plant.Stride;
            if (batch.ranges == null) continue;
            foreach (var range in batch.ranges)
                if (range != null) bytes += (long)range.count * range.stride;
        }
    }

    private void Upload(ModelBatch batch)
    {
        batch.dirty = false;
        int total = 0;
        int changedOffset = batch.chunks.Length;
        for (int c = 0; c < batch.chunks.Length; c++)
        {
            if (batch.chunkStart[c] != total) changedOffset = Mathf.Min(changedOffset,c);
            batch.chunkStart[c] = total;
            total += batch.chunks[c]?.Count ?? 0;
        }
        batch.chunkStart[batch.chunks.Length] = total;
        batch.total = total;
        if (total == 0) { batch.dirtyChunks.Clear(); return; }

        if (batch.instances == null || batch.instances.count < total)
        {
            changedOffset = 0;
            batch.instances?.Release();
            batch.instances = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Mathf.NextPowerOfTwo(total), VegetationInstance.Stride);
        }
        if (batch.picked && batch.all.Length < total)
        {
            batch.all = new VegetationInstance[Mathf.NextPowerOfTwo(total)];
            changedOffset = 0;
        }
        for (int c = 0; c < batch.chunks.Length; c++)
        {
            List<VegetationInstance> list = batch.chunks[c];
            if (list != null && list.Count > 0 && (c >= changedOffset || batch.dirtyChunks.Contains(c)))
            {
                batch.instances.SetData(list, 0, batch.chunkStart[c], list.Count);
                if (!batch.picked) continue;
                list.CopyTo(0, batch.all, batch.chunkStart[c], list.Count);
                foreach (VegetationInstance instance in list) batch.largest = Mathf.Max(batch.largest, instance.scale);
            }
        }
        batch.dirtyChunks.Clear();
    }

    private void CollectVisibleCopies(in VegetationRenderContext context)
    {
        _visible.Clear();
        GeometryUtility.CalculateFrustumPlanes(context.camera, _planes);
        for (int i = 0; i < 6; i++)
        {
            Vector3 normal = _planes[i].normal;
            _sides[i] = new Vector4(normal.x, normal.y, normal.z, _planes[i].distance);
        }
        Vector3 cameraPosition = context.camera.transform.position;
        float maxCategory = 0f;
        foreach (VegetationCategoryQuality quality in context.preset.categories)
            if (quality != null) maxCategory = Mathf.Max(maxCategory, quality.maxDistance);
        float unit = Mathf.Max(0.0001f, context.distanceUnit) * Mathf.Max(0.01f, context.distanceScale <= 0f ? 1f : context.distanceScale);
        float maxDistance = (maxCategory + context.preset.crossfadeBand) * unit;

        for (int chunk = 0; chunk < _chunkBounds.Length; chunk++)
        {
            if (!_chunkHasBounds[chunk]) continue;
            _roots.Clear();
            if (context.getRoots != null) context.getRoots(chunk, _roots);
            else _roots.Add(Matrix4x4.identity);

            for (int r = 0; r < _roots.Count; r++)
            {
                Matrix4x4 root = _roots[r];
                Bounds world = TransformBounds(root, _chunkBounds[chunk]);
                float minDistance = Mathf.Sqrt(world.SqrDistance(cameraPosition));
                if (minDistance > maxDistance) continue;
                // Expanded by the bounds height so off-screen trees still cast shadows into view.
                Bounds test = world;
                test.Expand(new Vector3(world.size.y, 0f, world.size.y));
                if (!GeometryUtility.TestPlanesAABB(_planes, test)) continue;

                _visible.Add(new VisibleCopy
                {
                    chunk = chunk,
                    root = root,
                    bounds = world,
                    minDistance = minDistance,
                    maxDistance = FarthestDistance(world, cameraPosition),
                });
            }
        }
    }

    private int FillRanges(ModelBatch batch, float near, float far, out Bounds bounds, out int instanceCount)
    {
        bounds = default;
        instanceCount = 0;
        int count = 0;
        for (int i = 0; i < _visible.Count; i++)
        {
            VisibleCopy copy = _visible[i];
            int chunkCount = batch.chunkStart[copy.chunk + 1] - batch.chunkStart[copy.chunk];
            if (chunkCount == 0 || copy.maxDistance < near || copy.minDistance > far) continue;
            if (count == batch.staging.Length) Array.Resize(ref batch.staging, count * 2);
            instanceCount += chunkCount;
            batch.staging[count++] = new RangeData
            {
                start = (uint)batch.chunkStart[copy.chunk],
                count = (uint)chunkCount,
                end = (uint)instanceCount,
                copy = (uint)i,
                root = copy.root,
            };
            if (count == 1) bounds = copy.bounds;
            else bounds.Encapsulate(copy.bounds);
        }
        return count;
    }

    private GraphicsBuffer GetRangeBuffer(ModelBatch batch, int lodIndex, int count)
    {
        if (lodIndex >= batch.ranges.Length) Array.Resize(ref batch.ranges, lodIndex + 1);
        GraphicsBuffer buffer = batch.ranges[lodIndex];
        if (buffer == null || buffer.count < count)
        {
            buffer?.Release();
            batch.lengths.Remove(lodIndex);
            buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Mathf.NextPowerOfTwo(Mathf.Max(8, count)), RangeData.Stride);
            batch.ranges[lodIndex] = buffer;
        }
        return buffer;
    }

    /// <summary>Active LODs (model lod index, start distance) for this category's quality settings.</summary>
    private void BuildLodSchedule(VegetationModel model, VegetationCategoryQuality quality, float unit, float maxDistance)
    {
        _lodIndices.Clear();
        _lodStarts.Clear();
        if (model.lods.Count == 0) return;
        _lodIndices.Add(0);
        _lodStarts.Add(float.NegativeInfinity);

        int meshLods = model.MeshLodCount;
        float lastStart = 0f;
        void TryAdd(int index, float distance)
        {
            float start = distance * unit;
            if (distance <= 0f || start <= lastStart || start >= maxDistance) return;
            _lodIndices.Add(index);
            _lodStarts.Add(start);
            lastStart = start;
        }

        // Models may bring distances of their own; better quality settings push them out in the same proportion.
        float first = quality.lod1Distance, second = quality.lod2Distance;
        if (model.lodDistances.x > 0f)
        {
            float richness = first > 0f ? first / 22f : 1f;
            first = model.lodDistances.x * richness;
            second = model.lodDistances.y * richness;
        }
        if (meshLods > 1) TryAdd(1, first);
        if (meshLods > 2) TryAdd(2, second);
        if (model.HasBillboard) TryAdd(model.lods.Count - 1, quality.billboardDistance);
    }

    private static int CountMeshLodsBefore(VegetationModel model, int lodIndex)
    {
        int count = 0;
        for (int i = 0; i < lodIndex; i++)
            if (!model.lods[i].isBillboard) count++;
        return count;
    }

    private static Bounds TransformBounds(Matrix4x4 matrix, Bounds bounds)
    {
        Vector3 center = matrix.MultiplyPoint3x4(bounds.center);
        Vector3 extents = bounds.extents;
        var axisX = matrix.MultiplyVector(new Vector3(extents.x, 0f, 0f));
        var axisY = matrix.MultiplyVector(new Vector3(0f, extents.y, 0f));
        var axisZ = matrix.MultiplyVector(new Vector3(0f, 0f, extents.z));
        var worldExtents = new Vector3(
            Mathf.Abs(axisX.x) + Mathf.Abs(axisY.x) + Mathf.Abs(axisZ.x),
            Mathf.Abs(axisX.y) + Mathf.Abs(axisY.y) + Mathf.Abs(axisZ.y),
            Mathf.Abs(axisX.z) + Mathf.Abs(axisY.z) + Mathf.Abs(axisZ.z));
        return new Bounds(center, worldExtents * 2f);
    }

    private static float FarthestDistance(Bounds bounds, Vector3 point)
    {
        Vector3 min = bounds.min, max = bounds.max;
        float dx = Mathf.Max(Mathf.Abs(point.x - min.x), Mathf.Abs(point.x - max.x));
        float dy = Mathf.Max(Mathf.Abs(point.y - min.y), Mathf.Abs(point.y - max.y));
        float dz = Mathf.Max(Mathf.Abs(point.z - min.z), Mathf.Abs(point.z - max.z));
        return Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    private static void ReleaseBatch(ModelBatch batch)
    {
        batch.instances?.Release();
        batch.instances = null;
        batch.plants.AddRange(batch.shadows);
        foreach (PlantList list in batch.plants)
        {
            list.buffer?.Release();
            list.buffer = null;
        }
        batch.plants.Clear();
        if (batch.ranges == null) return;
        for (int i = 0; i < batch.ranges.Length; i++)
        {
            batch.ranges[i]?.Release();
            batch.ranges[i] = null;
        }
    }
}
