using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public sealed class VegetationPart
{
    public Mesh mesh;
    public int submesh;
    public Material material;
    /// <summary>Model space (bottom-centered pivot) from the mesh's own space.</summary>
    public Matrix4x4 partMatrix;
}

public sealed class VegetationLod
{
    public readonly List<VegetationPart> parts = new List<VegetationPart>();
    public bool isBillboard;
}

/// <summary>A renderable model: mesh LODs (plus optional billboard) normalized to a bottom-centered pivot.</summary>
public sealed class VegetationModel
{
    public string name;
    public VegetationCategory category;
    public readonly List<VegetationLod> lods = new List<VegetationLod>();
    public float nativeHeight = 1f;
    public float nativeFootprint = 1f;
    public Vector2 heightRange = new Vector2(0.1f, 0.15f);
    public float groundOffset;
    public float windResponse;
    public Color tint = Color.white;
    public float weight = 1f;
    public Biome[] biomes = Array.Empty<Biome>();
    public bool isFallback;
    /// <summary>Grown by <see cref="ProceduralTreeMeshes"/>.</summary>
    public bool codeMade;
    /// <summary>Trunk thickness in model units. Sizes the stump that is left when the tree is felled.</summary>
    public float trunkRadius = 0.05f;
    /// <summary>Distances (hex radii) at which this model changes to its second and third level of detail. Zero: the quality profile decides.</summary>
    public Vector2 lodDistances;
    /// <summary>Dense, stable index assigned by the GPU renderer.</summary>
    public int runtimeIndex = -1;

    public int MeshLodCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < lods.Count; i++)
                if (!lods[i].isBillboard) count++;
            return count;
        }
    }

    public bool HasBillboard => lods.Count > 0 && lods[lods.Count - 1].isBillboard;

    public bool AllowsBiome(Biome biome)
    {
        if (biomes == null || biomes.Length == 0) return true;
        for (int i = 0; i < biomes.Length; i++)
            if (biomes[i] == biome || biomes[i] == Biome.Any)
                return true;
        return false;
    }

    /// <summary>Uniform instance scale that makes the model the requested height (world units).</summary>
    public float ScaleForHeight(float worldHeight) => worldHeight / Mathf.Max(0.0001f, nativeHeight);
}

/// <summary>
/// Builds <see cref="VegetationModel"/>s from the database: authored prefabs (with LODGroups, extra LOD
/// prefabs and billboards), generated grass, and procedural stand-ins for unassigned categories.
/// Owns every runtime mesh and material it creates.
/// </summary>
public sealed class VegetationModelLibrary : IDisposable
{
    public const string ShaderName = "Custom/VegetationInstancedHDRP";

    private readonly List<VegetationModel> _models = new List<VegetationModel>();
    private readonly Dictionary<Material, Material> _convertedMaterials = new Dictionary<Material, Material>();
    private readonly Dictionary<GameObject, VegetationModel> _prefabModels = new Dictionary<GameObject, VegetationModel>();
    private readonly List<UnityEngine.Object> _owned = new List<UnityEngine.Object>();
    private readonly List<VegetationModel>[] _byCategory = new List<VegetationModel>[VegetationCategories.Count];
    private Shader _shader;
    private Material _vertexColorMaterial;
    private Material _plainMaterial;
    private VegetationDatabase _database;

    public IReadOnlyList<VegetationModel> Models => _models;
    /// <summary>What a felled tree leaves behind. Null when the trees are authored models.</summary>
    public VegetationModel Stump { get; private set; }
    public Shader Shader => _shader;
    public bool IsValid => _shader != null && _shader.isSupported;

    readonly bool campaignOnly;

    public VegetationModelLibrary(VegetationDatabase database, bool campaignOnly = false)
    {
        this.campaignOnly = campaignOnly;
        _database = database;
        _shader = database != null && database.vegetationShader != null ? database.vegetationShader : Shader.Find(ShaderName);
        for (int i = 0; i < _byCategory.Length; i++) _byCategory[i] = new List<VegetationModel>();
        if (!IsValid)
        {
            Debug.LogWarning($"[Vegetation] Shader '{ShaderName}' is missing or unsupported; vegetation is disabled.");
            return;
        }
        Build();
    }

    public IReadOnlyList<VegetationModel> GetCategory(VegetationCategory category) => _byCategory[(int)category];

    /// <summary>Picks a weighted model of the category allowed in the biome. Returns null when none fits.</summary>
    public VegetationModel Pick(VegetationCategory category, Biome biome, float random01)
    {
        List<VegetationModel> list = _byCategory[(int)category];
        float total = 0f;
        bool authored = false;
        for (int i = 0; i < list.Count; i++)
            if (!list[i].isFallback && list[i].AllowsBiome(biome)) { authored = true; break; }
        for (int i = 0; i < list.Count; i++)
        {
            VegetationModel model = list[i];
            if (model.isFallback == authored || !model.AllowsBiome(biome)) continue;
            total += model.weight;
        }
        if (total <= 0f) return null;
        float target = random01 * total;
        VegetationModel last = null;
        for (int i = 0; i < list.Count; i++)
        {
            VegetationModel model = list[i];
            if (model.isFallback == authored || !model.AllowsBiome(biome)) continue;
            last = model;
            target -= model.weight;
            if (target <= 0f) return model;
        }
        return last;
    }

    /// <summary>Wraps an arbitrary prefab (for example a tactical biome profile prefab) as a model.</summary>
    public VegetationModel GetOrCreatePrefabModel(GameObject prefab, VegetationCategory category)
    {
        if (prefab == null || !IsValid) return null;
        if (_prefabModels.TryGetValue(prefab, out VegetationModel existing)) return existing;
        VegetationModel model = BuildFromPrefab(prefab, null, null, category, prefab.name);
        _prefabModels[prefab] = model;
        if (model != null)
        {
            model.windResponse = DefaultWind(category);
            Register(model, false);
        }
        return model;
    }

    private void Build()
    {
        bool codeMade = campaignOnly && _database != null && _database.codeMadeTrees;
        if (codeMade) BuildCodeMadeTrees();
        if (_database != null)
        {
            foreach (VegetationModelEntry entry in _database.models)
            {
                if (codeMade && entry != null && (entry.category == VegetationCategory.Tree || entry.category == VegetationCategory.DeadTree)) continue;
                if (entry == null || !entry.IsAssigned || (campaignOnly && entry.category != VegetationCategory.Tree && entry.category != VegetationCategory.DeadTree)) continue;
                VegetationModel model = BuildFromPrefab(entry.prefab, entry.lodPrefabs, entry.billboardTexture,
                    entry.category, entry.id);
                if (model == null) continue;
                model.heightRange = entry.heightRange;
                model.groundOffset = entry.groundOffset;
                model.windResponse = entry.windResponse;
                model.tint = entry.tint;
                model.weight = entry.weight;
                model.biomes = entry.biomes ?? Array.Empty<Biome>();
                _prefabModels[entry.prefab] = model;
                Register(model, true);
            }

            foreach (ProceduralGrassEntry entry in _database.grass)
                if (entry != null)
                    Register(BuildGrass(entry), true);
        }
        else
        {
            for (int t = 0; t < 3; t++)
                Register(BuildGrass(VegetationDatabase.CreateDefaultGrass((ProceduralGrassType)t)), true);
        }

        if (_database == null || _database.useProceduralFallbacks)
            BuildFallbacks();
    }

    private void Register(VegetationModel model, bool categorize)
    {
        if (model == null) return;
        model.runtimeIndex = _models.Count;
        _models.Add(model);
        if (categorize) _byCategory[(int)model.category].Add(model);
    }

    private static float DefaultWind(VegetationCategory category) => category switch
    {
        VegetationCategory.Grass => 1f,
        VegetationCategory.Reed => 0.85f,
        VegetationCategory.Fern => 0.55f,
        VegetationCategory.Undergrowth => 0.45f,
        VegetationCategory.Bush => 0.3f,
        VegetationCategory.Tree => 0.16f,
        VegetationCategory.DeadTree => 0.05f,
        _ => 0f,
    };

    // ------------------------------------------------------------------ prefab extraction

    private VegetationModel BuildFromPrefab(GameObject prefab, GameObject[] lodPrefabs, Texture2D billboard,
        VegetationCategory category, string name)
    {
        var lodRenderers = new List<(Transform root, List<MeshRenderer> renderers)>();
        LODGroup group = prefab.GetComponentInChildren<LODGroup>(true);
        if (group != null)
        {
            foreach (LOD lod in group.GetLODs())
            {
                var list = new List<MeshRenderer>();
                if (lod.renderers != null)
                    foreach (Renderer renderer in lod.renderers)
                        if (renderer is MeshRenderer meshRenderer && !list.Contains(meshRenderer))
                            list.Add(meshRenderer);
                if (list.Count > 0) lodRenderers.Add((prefab.transform, list));
            }
        }

        if (lodRenderers.Count == 0)
        {
            var list = new List<MeshRenderer>();
            foreach (MeshRenderer renderer in prefab.GetComponentsInChildren<MeshRenderer>(true))
                if (renderer.enabled) list.Add(renderer);
            if (list.Count > 0) lodRenderers.Add((prefab.transform, list));
            if (lodPrefabs != null)
                foreach (GameObject lodPrefab in lodPrefabs)
                {
                    if (lodPrefab == null) continue;
                    var lodList = new List<MeshRenderer>();
                    foreach (MeshRenderer renderer in lodPrefab.GetComponentsInChildren<MeshRenderer>(true))
                        if (renderer.enabled) lodList.Add(renderer);
                    if (lodList.Count > 0) lodRenderers.Add((lodPrefab.transform, lodList));
                }
        }

        if (lodRenderers.Count == 0)
        {
            Debug.LogWarning($"[Vegetation] '{name}' ({prefab.name}) has no MeshRenderers; skinned meshes are not supported.");
            return null;
        }

        var model = new VegetationModel { name = name, category = category };
        Bounds aligned = default;
        Matrix4x4 alignment = Matrix4x4.identity;
        for (int l = 0; l < lodRenderers.Count; l++)
        {
            Transform root = lodRenderers[l].root;
            // Absorb the prefab root rotation and scale, drop its position.
            Matrix4x4 toRoot = Matrix4x4.TRS(Vector3.zero, root.localRotation, root.localScale) * root.worldToLocalMatrix;
            if (l == 0)
            {
                bool any = false;
                Bounds bounds = default;
                foreach (MeshRenderer renderer in lodRenderers[l].renderers)
                {
                    MeshFilter filter = renderer.GetComponent<MeshFilter>();
                    if (filter == null || filter.sharedMesh == null) continue;
                    Matrix4x4 local = toRoot * renderer.transform.localToWorldMatrix;
                    Encapsulate(ref bounds, ref any, local, filter.sharedMesh.bounds);
                }
                if (!any || bounds.size.y <= 1e-5f)
                {
                    Debug.LogWarning($"[Vegetation] '{name}' ({prefab.name}) has empty bounds.");
                    return null;
                }
                alignment = Matrix4x4.Translate(new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z));
                aligned = new Bounds(new Vector3(0f, bounds.size.y * 0.5f, 0f), bounds.size);
            }

            var lod = new VegetationLod();
            foreach (MeshRenderer renderer in lodRenderers[l].renderers)
            {
                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                Mesh mesh = filter.sharedMesh;
                Material[] materials = renderer.sharedMaterials;
                Matrix4x4 partMatrix = alignment * toRoot * renderer.transform.localToWorldMatrix;
                for (int sub = 0; sub < mesh.subMeshCount; sub++)
                {
                    Material source = materials.Length == 0 ? null : materials[Mathf.Min(sub, materials.Length - 1)];
                    lod.parts.Add(new VegetationPart
                    {
                        mesh = mesh,
                        submesh = sub,
                        material = ConvertMaterial(source, category),
                        partMatrix = partMatrix,
                    });
                }
            }
            if (lod.parts.Count > 0) model.lods.Add(lod);
        }

        model.nativeHeight = aligned.size.y;
        model.nativeFootprint = Mathf.Max(aligned.size.x, aligned.size.z);
        if (billboard != null && model.lods.Count > 0)
        {
            if (campaignOnly)
            {
                // Use the atlas when an authored distant mesh is too costly for its screen size.
                for (int index=model.lods.Count-1;index>0;--index)
                {
                    long triangles = 0;
                    foreach (var part in model.lods[index].parts)
                        triangles += part.mesh.GetIndexCount(part.submesh)/3;
                    if (triangles > (index == 1 ? 2200 : 800)) model.lods.RemoveAt(index);
                }
            }
            model.lods.Add(CreateBillboardLod(billboard, model.nativeHeight, model.nativeFootprint));
        }
        return model.lods.Count > 0 ? model : null;
    }

    private static void Encapsulate(ref Bounds total, ref bool any, Matrix4x4 matrix, Bounds local)
    {
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = local.center + Vector3.Scale(local.extents,
                new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            Vector3 point = matrix.MultiplyPoint3x4(corner);
            if (!any) { total = new Bounds(point, Vector3.zero); any = true; }
            else total.Encapsulate(point);
        }
    }

    private Material ConvertMaterial(Material source, VegetationCategory category)
    {
        if (source == null) return GetPlainMaterial();
        if (source.shader == _shader) return source;
        if (_convertedMaterials.TryGetValue(source, out Material converted)) return converted;

        converted = new Material(_shader) { name = $"{source.name} (Vegetation)" };
        Texture texture = null;
        foreach (string property in new[] { "_BaseColorMap", "_BaseMap", "_MainTex", "_Albedo" })
            if (source.HasProperty(property) && (texture = source.GetTexture(property)) != null)
                break;
        Color color = source.HasProperty("_BaseColor") ? source.GetColor("_BaseColor")
            : source.HasProperty("_Color") ? source.GetColor("_Color") : Color.white;
        bool clip = source.IsKeywordEnabled("_ALPHATEST_ON") ||
                    (source.HasProperty("_AlphaCutoffEnable") && source.GetFloat("_AlphaCutoffEnable") > 0.5f) ||
                    source.renderQueue == (int)RenderQueue.AlphaTest;
        float cutoff = source.HasProperty("_AlphaCutoff") ? source.GetFloat("_AlphaCutoff")
            : source.HasProperty("_Cutoff") ? source.GetFloat("_Cutoff") : 0.5f;
        bool doubleSided = clip ||
                           (source.HasProperty("_DoubleSidedEnable") && source.GetFloat("_DoubleSidedEnable") > 0.5f) ||
                           category == VegetationCategory.Grass || category == VegetationCategory.Reed ||
                           category == VegetationCategory.Fern || category == VegetationCategory.Undergrowth;

        if (texture != null) converted.SetTexture("_BaseColorMap", texture);
        converted.SetColor("_BaseColor", color);
        converted.SetFloat("_AlphaClip", clip ? 1f : 0f);
        converted.SetFloat("_AlphaCutoff", Mathf.Clamp01(cutoff));
        converted.SetFloat("_Cull", doubleSided ? (float)CullMode.Off : (float)CullMode.Back);
        converted.SetFloat("_UseVertexColor", 0f);
        converted.SetFloat("_Translucency", VegetationCategories.IsFoliage(category) ? (clip ? 0.35f : 0.15f) : 0f);
        _convertedMaterials.Add(source, converted);
        _owned.Add(converted);
        return converted;
    }

    private Material GetVertexColorMaterial()
    {
        if (_vertexColorMaterial != null) return _vertexColorMaterial;
        _vertexColorMaterial = new Material(_shader) { name = "Vegetation Vertex Color (Runtime)" };
        _vertexColorMaterial.SetFloat("_UseVertexColor", 1f);
        _vertexColorMaterial.SetFloat("_Cull", (float)CullMode.Off);
        _vertexColorMaterial.SetFloat("_Translucency", 0.2f);
        _owned.Add(_vertexColorMaterial);
        return _vertexColorMaterial;
    }

    private Material GetPlainMaterial()
    {
        if (_plainMaterial != null) return _plainMaterial;
        _plainMaterial = new Material(_shader) { name = "Vegetation Plain (Runtime)" };
        _plainMaterial.SetFloat("_UseVertexColor", 0f);
        _plainMaterial.SetFloat("_Cull", (float)CullMode.Back);
        _owned.Add(_plainMaterial);
        return _plainMaterial;
    }

    private VegetationLod CreateBillboardLod(Texture2D texture, float height, float footprint)
    {
        float halfWidth = Mathf.Max(0.05f, footprint / Mathf.Max(0.0001f, height)) * 0.5f;
        var mesh = new Mesh { name = $"{texture.name} Billboard" };
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var triangles = new List<int>();
        for (int q = 0; q < 2; q++)
        {
            Vector3 side = q == 0 ? Vector3.right : Vector3.forward;
            Vector3 normal = q == 0 ? Vector3.forward : Vector3.right;
            int start = vertices.Count;
            vertices.Add(-side * halfWidth); vertices.Add(side * halfWidth);
            vertices.Add(side * halfWidth + Vector3.up); vertices.Add(-side * halfWidth + Vector3.up);
            for (int i = 0; i < 4; i++) normals.Add(Vector3.Lerp(normal, Vector3.up, 0.5f).normalized);
            uvs.Add(new Vector2(0f, 0f)); uvs.Add(new Vector2(1f, 0f)); uvs.Add(new Vector2(1f, 1f)); uvs.Add(new Vector2(0f, 1f));
            triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 1);
            triangles.Add(start); triangles.Add(start + 3); triangles.Add(start + 2);
        }
        mesh.SetVertices(vertices); mesh.SetNormals(normals); mesh.SetUVs(0, uvs); mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        _owned.Add(mesh);

        var material = new Material(_shader) { name = $"{texture.name} Billboard (Vegetation)" };
        material.SetTexture("_BaseColorMap", texture);
        material.SetFloat("_AlphaClip", 1f);
        material.SetFloat("_AlphaCutoff", 0.5f);
        material.SetFloat("_Cull", (float)CullMode.Off);
        material.SetFloat("_Translucency", 0.25f);
        _owned.Add(material);

        var lod = new VegetationLod { isBillboard = true };
        lod.parts.Add(new VegetationPart { mesh = mesh, material = material, partMatrix = Matrix4x4.Scale(Vector3.one * height) });
        return lod;
    }

    // ------------------------------------------------------------------ trees grown in code

    private const int TreeVariants = 3;

    private void BuildCodeMadeTrees()
    {
        const int size = 512;
        var surface = new Texture2D(size, size, TextureFormat.RGBA32, true, false)
        {
            name = "Leaves and Bark (Runtime)",
            wrapModeU = TextureWrapMode.Clamp,
            wrapModeV = TextureWrapMode.Repeat,
            filterMode = FilterMode.Trilinear,
            anisoLevel = 4,
        };
        surface.SetPixels(ProceduralTreeMeshes.PaintSurface(size));
        surface.Apply(true, true);
        _owned.Add(surface);

        Material Skin(string name, float translucency)
        {
            var material = new Material(_shader) { name = name };
            material.SetTexture("_BaseColorMap", surface);
            material.SetFloat("_UseVertexColor", 1f);
            material.SetFloat("_Cull", (float)CullMode.Back);
            material.SetFloat("_Translucency", translucency);
            _owned.Add(material);
            return material;
        }

        Material leafy = Skin("Code Made Trees (Runtime)", 0.15f), bare = Skin("Code Made Dead Wood (Runtime)", 0f);
        var temperate = new[] { Biome.Temperate, Biome.Plains };
        var cold = new[] { Biome.Tundra, Biome.Glacier, Biome.Arctic, Biome.IcicleField };
        var tropical = new[] { Biome.Tropical };
        var dry = new[] { Biome.Savannah, Biome.Desert };
        var wet = new[] { Biome.Swamp };
        var burnt = new[] { Biome.Ashlands };

        void Plant(TreeSpecies species, VegetationCategory category, Biome[] biomes, float weight, float wind, float trunk)
        {
            for (int v = 0; v < TreeVariants; v++)
            {
                VegetationModel model = GrowModel(species, v + 1, category, category == VegetationCategory.DeadTree || category == VegetationCategory.Cactus ? bare : leafy);
                model.biomes = biomes;
                model.weight = weight / TreeVariants;
                model.windResponse = wind;
                model.trunkRadius = trunk;
                Register(model, true);
            }
        }

        Plant(TreeSpecies.Oak, VegetationCategory.Tree, temperate, 1f, 0.18f, 0.052f);
        Plant(TreeSpecies.Birch, VegetationCategory.Tree, temperate, 0.8f, 0.2f, 0.027f);
        Plant(TreeSpecies.Linden, VegetationCategory.Tree, temperate, 0.8f, 0.18f, 0.04f);
        Plant(TreeSpecies.Spruce, VegetationCategory.Tree, cold, 1f, 0.12f, 0.026f);
        Plant(TreeSpecies.Pine, VegetationCategory.Tree, cold, 0.7f, 0.13f, 0.028f);
        Plant(TreeSpecies.Kapok, VegetationCategory.Tree, tropical, 1f, 0.15f, 0.052f);
        Plant(TreeSpecies.Palm, VegetationCategory.Tree, tropical, 0.35f, 0.28f, 0.03f);
        Plant(TreeSpecies.Acacia, VegetationCategory.Tree, dry, 1f, 0.15f, 0.034f);
        Plant(TreeSpecies.Baobab, VegetationCategory.Tree, dry, 0.45f, 0.1f, 0.15f);
        Plant(TreeSpecies.Mangrove, VegetationCategory.Tree, wet, 1f, 0.15f, 0.03f);
        Plant(TreeSpecies.DeadSpire, VegetationCategory.DeadTree, burnt, 1f, 0.05f, 0.034f);
        Plant(TreeSpecies.DeadOak, VegetationCategory.DeadTree, burnt, 1f, 0.05f, 0.06f);

        // Cactuses stand on their own in the desert and never in a wood.
        var desert = new[] { Biome.Desert };
        Plant(TreeSpecies.Saguaro, VegetationCategory.Cactus, desert, 1f, 0.02f, 0.034f);
        Plant(TreeSpecies.OrganPipe, VegetationCategory.Cactus, desert, 0.45f, 0.02f, 0.06f);
        Plant(TreeSpecies.PricklyPear, VegetationCategory.Cactus, desert, 1.1f, 0.03f, 0.05f);
        Plant(TreeSpecies.BarrelCactus, VegetationCategory.Cactus, desert, 0.7f, 0f, 0.05f);

        Stump = GrowModel(TreeSpecies.Stump, 1, VegetationCategory.DeadTree, bare);
        Stump.trunkRadius = 0.05f;
        Register(Stump, false);
    }

    private VegetationModel GrowModel(TreeSpecies species, int seed, VegetationCategory category, Material material)
    {
        var model = new VegetationModel
        {
            name = $"{species} {seed}",
            category = category,
            codeMade = true,
            groundOffset = -0.004f,
            lodDistances = new Vector2(7f, 22f),
        };
        for (int level = 0; level < ProceduralTreeMeshes.Levels; level++)
        {
            ProceduralTreeMeshes.MeshData data = ProceduralTreeMeshes.Grow(species, seed, level);
            var mesh = new Mesh { name = $"{species} {seed} LOD{level}" };
            mesh.SetVertices(data.vertices);
            mesh.SetNormals(data.normals);
            mesh.SetColors(data.colors);
            mesh.SetUVs(0, data.uvs);
            mesh.SetTriangles(data.triangles, 0);
            mesh.RecalculateBounds();
            if (level == 0)
            {
                Bounds bounds = mesh.bounds;
                model.nativeHeight = Mathf.Max(0.01f, bounds.max.y);
                model.nativeFootprint = Mathf.Max(bounds.size.x, bounds.size.z);
            }
            mesh.UploadMeshData(true);
            _owned.Add(mesh);
            AddSingleMeshLod(model, mesh, material);
        }
        return model;
    }

    // ------------------------------------------------------------------ grass

    private VegetationModel BuildGrass(ProceduralGrassEntry entry)
    {
        Mesh mesh = entry.mesh;
        Mesh lodMesh = entry.lodMesh;
        ProceduralGrassSettings settings = entry.generator.bladeCount.y > 0
            ? entry.generator
            : ProceduralGrassSettings.Default(entry.type);
        if (campaignOnly)
        {
            // The campaign plants clumps: one instance covers a patch of ground, which keeps thick grass affordable.
            settings.bladeCount = new Vector2Int(3,4);
            settings.tufts = 8;
            settings.clumpRadius = 2.4f * settings.height.y;
            mesh = null;
            lodMesh = null;
        }
        if (mesh == null)
        {
            mesh = ProceduralGrassMeshGenerator.Generate(settings, $"Procedural {entry.type} Grass");
            _owned.Add(mesh);
        }
        if (lodMesh == null)
        {
            lodMesh = ProceduralGrassMeshGenerator.Generate(settings, $"Procedural {entry.type} Grass LOD1", true);
            _owned.Add(lodMesh);
        }

        Material material = entry.material != null && entry.material.shader == _shader
            ? entry.material
            : GetVertexColorMaterial();
        if (campaignOnly)
        {
            // Thousands of blades are not worth a second, depth-only draw. Grass still receives contact shading.
            material = new Material(material) { name = $"{entry.type} Grass (Campaign)" };
            material.SetShaderPassEnabled("DepthForwardOnly", false);
            _owned.Add(material);
        }
        var model = new VegetationModel
        {
            name = $"{entry.type} Grass",
            category = VegetationCategory.Grass,
            heightRange = entry.heightRange,
            windResponse = 1f,
            weight = entry.weight,
            biomes = entry.biomes ?? Array.Empty<Biome>(),
            groundOffset = -0.002f,
        };
        AddSingleMeshLod(model, mesh, material);
        AddSingleMeshLod(model, lodMesh, material);
        model.nativeHeight = Mathf.Max(0.0001f, mesh.bounds.max.y);
        model.nativeFootprint = Mathf.Max(mesh.bounds.size.x, mesh.bounds.size.z);
        return model;
    }

    private static void AddSingleMeshLod(VegetationModel model, Mesh mesh, Material material)
    {
        var lod = new VegetationLod();
        lod.parts.Add(new VegetationPart { mesh = mesh, material = material, partMatrix = Matrix4x4.identity });
        model.lods.Add(lod);
    }

    // ------------------------------------------------------------------ procedural stand-ins

    private void BuildFallbacks()
    {
        Material material = GetVertexColorMaterial();
        VegetationModel Fallback(string name, VegetationCategory category, Biome[] biomes, Vector2 height,
            float wind, Mesh lod0, Mesh lod1)
        {
            var model = new VegetationModel
            {
                name = name, category = category, biomes = biomes, heightRange = height,
                windResponse = wind, isFallback = true, groundOffset = -0.003f,
            };
            _owned.Add(lod0);
            AddSingleMeshLod(model, lod0, material);
            if (lod1 != null) { _owned.Add(lod1); AddSingleMeshLod(model, lod1, material); }
            model.nativeHeight = Mathf.Max(0.0001f, lod0.bounds.max.y);
            model.nativeFootprint = Mathf.Max(lod0.bounds.size.x, lod0.bounds.size.z);
            return model;
        }

        var cold = new[] { Biome.Tundra, Biome.Glacier, Biome.Arctic, Biome.IcicleField };
        var broad = new[] { Biome.Temperate, Biome.Plains, Biome.Tropical, Biome.Swamp };
        var dry = new[] { Biome.Savannah, Biome.Desert };
        Register(Fallback("Procedural Conifer", VegetationCategory.Tree, cold, new Vector2(0.34f, 0.46f), 0.12f,
            VegetationFallbackMeshes.Conifer(false), VegetationFallbackMeshes.Conifer(true)), true);
        Register(Fallback("Procedural Broadleaf", VegetationCategory.Tree, broad, new Vector2(0.3f, 0.42f), 0.16f,
            VegetationFallbackMeshes.Broadleaf(false, 11), VegetationFallbackMeshes.Broadleaf(true, 11)), true);
        Register(Fallback("Procedural Broadleaf B", VegetationCategory.Tree, broad, new Vector2(0.3f, 0.42f), 0.16f,
            VegetationFallbackMeshes.Broadleaf(false, 29), VegetationFallbackMeshes.Broadleaf(true, 29)), true);
        Register(Fallback("Procedural Acacia", VegetationCategory.Tree, dry, new Vector2(0.24f, 0.32f), 0.14f,
            VegetationFallbackMeshes.Umbrella(false), VegetationFallbackMeshes.Umbrella(true)), true);
        Register(Fallback("Procedural Dead Tree", VegetationCategory.DeadTree, new[] { Biome.Any },
            new Vector2(0.2f, 0.3f), 0.04f, VegetationFallbackMeshes.DeadTree(), null), true);
        if (campaignOnly) return;
        Register(Fallback("Procedural Bush", VegetationCategory.Bush, new[] { Biome.Any },
            new Vector2(0.06f, 0.1f), 0.3f, VegetationFallbackMeshes.Bush(false), VegetationFallbackMeshes.Bush(true)), true);
        Register(Fallback("Procedural Rock", VegetationCategory.Rock, new[] { Biome.Any },
            new Vector2(0.025f, 0.08f), 0f, VegetationFallbackMeshes.Rock(false, 3), VegetationFallbackMeshes.Rock(true, 3)), true);
        Register(Fallback("Procedural Rock B", VegetationCategory.Rock, new[] { Biome.Any },
            new Vector2(0.025f, 0.07f), 0f, VegetationFallbackMeshes.Rock(false, 17), VegetationFallbackMeshes.Rock(true, 17)), true);
        Register(Fallback("Procedural Reeds", VegetationCategory.Reed, new[] { Biome.Any }, new Vector2(0.08f, 0.12f), 0.85f,
            ProceduralGrassMeshGenerator.Generate(ProceduralGrassSettings.Reed(), "Procedural Reeds"),
            ProceduralGrassMeshGenerator.Generate(ProceduralGrassSettings.Reed(), "Procedural Reeds LOD1", true)), true);
        Register(Fallback("Procedural Fern", VegetationCategory.Fern, new[] { Biome.Any }, new Vector2(0.04f, 0.065f), 0.55f,
            ProceduralGrassMeshGenerator.Generate(ProceduralGrassSettings.Fern(), "Procedural Fern"),
            ProceduralGrassMeshGenerator.Generate(ProceduralGrassSettings.Fern(), "Procedural Fern LOD1", true)), true);
        Register(Fallback("Procedural Undergrowth", VegetationCategory.Undergrowth, new[] { Biome.Any },
            new Vector2(0.045f, 0.07f), 0.45f, VegetationFallbackMeshes.Bush(true), null), true);
    }

    public void Dispose()
    {
        foreach (UnityEngine.Object owned in _owned)
        {
            if (owned == null) continue;
            if (Application.isPlaying) UnityEngine.Object.Destroy(owned);
            else UnityEngine.Object.DestroyImmediate(owned);
        }
        _owned.Clear();
        _convertedMaterials.Clear();
        _prefabModels.Clear();
        _models.Clear();
        foreach (List<VegetationModel> list in _byCategory) list?.Clear();
        _vertexColorMaterial = null;
        _plainMaterial = null;
        Stump = null;
    }
}
