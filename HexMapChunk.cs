using UnityEngine;
using System.Collections.Generic;
using UnityEngine.Rendering;

/// <summary>
/// Represents one CPU-generated stepped-hex campaign terrain chunk.
/// Chunks share the SurfaceFamily terrain material provided by `HexMapChunkManager`.
/// Chunks can be teleported for seamless world wrapping.
/// </summary>
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class HexMapChunk : MonoBehaviour
{
    [Header("Chunk Info (Read-Only)")]
    [SerializeField] private int chunkX;
    [SerializeField] private int chunkZ;
    [SerializeField] private int columnIndex;
    
    private MeshFilter meshFilter;
    private MeshRenderer meshRenderer;
    private MeshCollider meshCollider;
    private Mesh mesh;
    private Material material;
    private Texture2D seasonMaskTexture;
    private MaterialPropertyBlock propertyBlock;
    private int seasonMaskWidth;
    private int seasonMaskHeight;

    // Per-chunk freeze target mask — baked once per season (not animated).
    // Stores tile.freezeTarget in the R channel; the shader multiplies by _FreezeProgress.
    private Texture2D freezeTargetMaskTexture;
    private int freezeMaskWidth;
    private int freezeMaskHeight;
    
    // Reference to manager
    private HexMapChunkManager manager;
    
    // Chunk mesh bounds in local mesh space (the chunk transform places it in the map)
    private float localMinX, localMaxX, localMinZ, localMaxZ;
    
    // UV region this chunk samples from the baked texture
    private Vector2 uvMin;
    private Vector2 uvMax;
    
    // Tile indices contained in this chunk (for dirty tracking)
    private List<int> tileIndices = new List<int>();
    private bool isDirty = true;
    
    public int ChunkX => chunkX;
    public int ChunkZ => chunkZ;
    public int ColumnIndex => columnIndex;
    public List<int> TileIndices => tileIndices;
    public bool IsDirty => isDirty;
    public Vector2 UVMin => uvMin;
    public Vector2 UVMax => uvMax;
    internal Mesh GeneratedMesh => mesh;
    readonly Mesh[] lodMeshes = new Mesh[3];
    int activeLod;
    internal Mesh DisplayMesh => lodMeshes[activeLod] ? lodMeshes[activeLod] : mesh;
    internal Mesh CollisionMesh => lodMeshes[1] ? lodMeshes[1] : mesh;

    internal Mesh MeshAtDistance(float distance, float medium, float low, int baseline, ref int previous)
    {
        int level = distance > low * (previous == 2 ? 0.93f : 1.07f) ? 2 :
            distance > medium * (previous >= 1 ? 0.93f : 1.07f) ? 1 : 0;
        previous = Mathf.Max(baseline,level);
        return lodMeshes[previous] ? lodMeshes[previous] : mesh;
    }

    internal void SelectDetail(Vector3 cameraPosition, float medium, float low, int baseline, float zoom)
    {
        if (!lodMeshes[1] || !meshRenderer) return;
        var selected = MeshAtDistance(Mathf.Max(zoom,Mathf.Sqrt(meshRenderer.bounds.SqrDistance(cameraPosition))),medium,low,baseline,ref activeLod);
        if (meshFilter.sharedMesh != selected) meshFilter.sharedMesh = selected;
    }

    public void Initialize(HexMapChunkManager manager, int chunkX, int chunkZ, int columnIndex)
    {
        this.manager = manager;
        this.chunkX = chunkX;
        this.chunkZ = chunkZ;
        this.columnIndex = columnIndex;
        
        meshFilter = GetComponent<MeshFilter>();
        meshRenderer = GetComponent<MeshRenderer>();

        // Terrain chunks should never be occlusion-culled. Occlusion data is typically baked for static level geometry,
        // and can incorrectly cull large/dynamic surfaces at grazing angles, which looks like "terrain disappearing".
        // This is a targeted fix that avoids relying on camera-wide Occlusion Culling toggles.
        if (meshRenderer != null)
        {
            meshRenderer.allowOcclusionWhenDynamic = false;
            // Wrapping shifts whole columns. That is not motion, and HDRP skips moving objects in its depth prepass.
            meshRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.Camera;
        }
        
        meshCollider = GetComponent<MeshCollider>();
        if (meshCollider) meshCollider.enabled = false;
        mesh = new Mesh();
        mesh.name = $"Chunk_{chunkX}_{chunkZ}";
        meshFilter.mesh = mesh;
        
        // IMPORTANT:
        // These chunks are the *visible* terrain renderers.
        // Do NOT force them onto a "Terrain" layer, because many cameras exclude that layer (common setup),
        // which makes the entire map invisible.
        //
        // Raycasting is handled by `HexMapChunkManager`'s dedicated `ChunkMapCollider` instead.
        gameObject.layer = manager != null ? manager.gameObject.layer : 0;
    }
    
    /// <summary>
    /// Set the material for this chunk. Should be the shared terrain material created by `HexMapChunkManager`.
    /// </summary>
    public void SetMaterial(Material mat)
    {
        material = mat;
        if (meshRenderer != null)
        {
            // IMPORTANT: Use sharedMaterial so all chunks truly share the same instance.
            // Using .material would silently instantiate a per-renderer copy, which breaks
            // later runtime updates and causes main vs ghost columns to diverge.
            meshRenderer.sharedMaterial = material;

            // Ensure this remains disabled even if renderer got recreated.
            meshRenderer.allowOcclusionWhenDynamic = false;
        }
    }

    /// <summary>
    /// Controls only the visible terrain surface. The chunk object and its collider,
    /// data, children, and wrapping references remain available.
    /// </summary>
    public void SetTerrainVisible(bool visible)
    {
        if (meshRenderer != null)
            meshRenderer.enabled = visible;
    }

    /// <summary>
    /// Controls the existing per-chunk liquid-water renderer without rebuilding it.
    /// </summary>
    public void SetWaterVisible(bool visible)
    {
        Transform water = transform.Find("Water");
        if (water == null) return;

        var renderer = water.GetComponent<MeshRenderer>();
        if (renderer != null)
            renderer.enabled = visible;
    }
    
    /// <summary>
    /// Set the mesh-local bounds this chunk covers.
    /// The chunk's transform controls where this mesh sits in the overall map.
    /// </summary>
    public void SetBounds(float minX, float maxX, float minZ, float maxZ)
    {
        this.localMinX = minX;
        this.localMaxX = maxX;
        this.localMinZ = minZ;
        this.localMaxZ = maxZ;
        isDirty = true;
    }
    
    /// <summary>
    /// Set the UV region this chunk samples from the main baked texture.
    /// Applies small epsilon inset to prevent UV seam artifacts at chunk boundaries from texture interpolation.
    /// </summary>
    public void SetUVRegion(Vector2 uvMin, Vector2 uvMax)
    {
        // Tiny epsilon inset prevents texture sampling from bleeding across chunk boundaries when
        // bilinear/trilinear filtering interpolates across seams. Typical atlas padding is 1-2 texels.
        const float uvEpsilon = 0.0005f; // ~1 texel for 2048x2048 texture
        this.uvMin = new Vector2(
            Mathf.Lerp(uvMin.x, uvMax.x, uvEpsilon),
            Mathf.Lerp(uvMin.y, uvMax.y, uvEpsilon)
        );
        this.uvMax = new Vector2(
            Mathf.Lerp(uvMin.x, uvMax.x, 1f - uvEpsilon),
            Mathf.Lerp(uvMin.y, uvMax.y, 1f - uvEpsilon)
        );
        isDirty = true;
    }

    public void UpdateSeasonMask(
        int lutWidth,
        int lutHeight,
        int chunkPixelWidth,
        int chunkPixelHeight,
        int[] lut,
        PlanetGenerator planetGenerator,
        ClimateManager climateManager,
        Season season)
    {
        if (meshRenderer == null || lut == null || planetGenerator == null || climateManager == null)
        {
            return;
        }

        if (chunkPixelWidth <= 0 || chunkPixelHeight <= 0 || lutWidth <= 0 || lutHeight <= 0)
        {
            return;
        }

        if (seasonMaskTexture == null || seasonMaskWidth != chunkPixelWidth || seasonMaskHeight != chunkPixelHeight)
        {
            seasonMaskTexture = new Texture2D(chunkPixelWidth, chunkPixelHeight, TextureFormat.RGBA32, false);
            seasonMaskTexture.filterMode = FilterMode.Point;
            seasonMaskTexture.wrapMode = TextureWrapMode.Clamp;
            seasonMaskTexture.name = $"SeasonMask_{chunkX}_{chunkZ}";
            seasonMaskWidth = chunkPixelWidth;
            seasonMaskHeight = chunkPixelHeight;
        }

        int pixelCount = chunkPixelWidth * chunkPixelHeight;
        var pixels = ArrayPoolUtils.Rent<Color>(pixelCount, true);

        int chunkOffsetX = chunkX * chunkPixelWidth;
        int chunkOffsetY = chunkZ * chunkPixelHeight;

        for (int y = 0; y < chunkPixelHeight; y++)
        {
            int globalY = chunkOffsetY + y;
            if (globalY < 0 || globalY >= lutHeight) continue;

            int rowBase = y * chunkPixelWidth;
            int lutRowBase = globalY * lutWidth;
            for (int x = 0; x < chunkPixelWidth; x++)
            {
                int globalX = chunkOffsetX + x;
                if (globalX < 0 || globalX >= lutWidth) continue;

                int lutIndex = lutRowBase + globalX;
                if (lutIndex < 0 || lutIndex >= lut.Length) continue;

                int tileIndex = lut[lutIndex];
                if (tileIndex < 0) continue;

                if (!planetGenerator.data.TryGetValue(tileIndex, out var tile))
                {
                    continue;
                }

                var response = climateManager.GetSeasonResponse(tile.biome, season);
                pixels[rowBase + x] = new Color(response.snow, 0f, response.dry, 0f);
            }
        }

        seasonMaskTexture.SetPixels(pixels);
        seasonMaskTexture.Apply();

        ArrayPoolUtils.Return<Color>(pixels);

        if (propertyBlock == null)
        {
            propertyBlock = new MaterialPropertyBlock();
        }

        Vector2 uvScale = new Vector2(
            1f / Mathf.Max(uvMax.x - uvMin.x, 0.0001f),
            1f / Mathf.Max(uvMax.y - uvMin.y, 0.0001f));
        Vector2 uvOffset = new Vector2(-uvMin.x * uvScale.x, -uvMin.y * uvScale.y);

        propertyBlock.SetTexture("_TileSeasonMask", seasonMaskTexture);
        propertyBlock.SetVector("_TileSeasonMask_TexSize", new Vector2(chunkPixelWidth, chunkPixelHeight));
        propertyBlock.SetVector("_TileSeasonMask_ST", new Vector4(uvScale.x, uvScale.y, uvOffset.x, uvOffset.y));
        meshRenderer.SetPropertyBlock(propertyBlock);
    }

    /// <summary>
    /// Bake the per-chunk freeze target mask texture.
    /// Must be called once after <see cref="ClimateManager"/> fires
    /// <c>OnPlanetFreezeTargetsReady</c> (i.e. after <c>tile.freezeTarget</c> values have
    /// been written for the season).
    /// <para>
    /// The texture stores <c>tile.freezeTarget</c> in the <b>R channel</b>, a lake flag in
    /// <b>G</b>, and a river flag in <b>B</b> for every LUT pixel. Non-water tiles write 0.
    /// The shader computes actual freeze as <c>R * _FreezeProgress</c> and uses G/B to pick
    /// the correct ice texture arrays without needing a second lookup texture.
    /// </para>
    /// </summary>
    public void UpdateFreezeTargetMask(
        int lutWidth,
        int lutHeight,
        int chunkPixelWidth,
        int chunkPixelHeight,
        int[] lut,
        PlanetGenerator planetGenerator)
    {
        if (meshRenderer == null || lut == null || planetGenerator == null)
            return;

        if (chunkPixelWidth <= 0 || chunkPixelHeight <= 0 || lutWidth <= 0 || lutHeight <= 0)
            return;

        // Create or recreate the texture if dimensions changed
        if (freezeTargetMaskTexture == null
            || freezeMaskWidth  != chunkPixelWidth
            || freezeMaskHeight != chunkPixelHeight)
        {
            freezeTargetMaskTexture = new Texture2D(chunkPixelWidth, chunkPixelHeight, TextureFormat.RGBA32, false);
            freezeTargetMaskTexture.filterMode = FilterMode.Point;
            freezeTargetMaskTexture.wrapMode   = TextureWrapMode.Clamp;
            freezeTargetMaskTexture.name       = $"FreezeMask_{chunkX}_{chunkZ}";
            freezeMaskWidth  = chunkPixelWidth;
            freezeMaskHeight = chunkPixelHeight;
        }

        int pixelCount = chunkPixelWidth * chunkPixelHeight;
        var pixels = ArrayPoolUtils.Rent<Color>(pixelCount, true);

        int chunkOffsetX = chunkX * chunkPixelWidth;
        int chunkOffsetY = chunkZ * chunkPixelHeight;
        int freezePixelCount = 0;

        for (int y = 0; y < chunkPixelHeight; y++)
        {
            int globalY = chunkOffsetY + y;
            if (globalY < 0 || globalY >= lutHeight) continue;

            int rowBase    = y * chunkPixelWidth;
            int lutRowBase = globalY * lutWidth;

            for (int x = 0; x < chunkPixelWidth; x++)
            {
                int globalX = chunkOffsetX + x;
                if (globalX < 0 || globalX >= lutWidth) continue;

                int lutIndex = lutRowBase + globalX;
                if (lutIndex < 0 || lutIndex >= lut.Length) continue;

                int tileIndex = lut[lutIndex];
                if (tileIndex < 0) continue;

                float freezeTarget = 0f;
                float isLake = 0f;
                float isRiver = 0f;
                if (planetGenerator.data.TryGetValue(tileIndex, out var tile)
                    && tile.waterType != TileWaterType.None)
                {
                    freezeTarget = tile.freezeTarget;
                    isLake = tile.waterType == TileWaterType.Lake ? 1f : 0f;
                    isRiver = tile.waterType == TileWaterType.River ? 1f : 0f;
                    if (freezeTarget > 0f) freezePixelCount++;
                }

                pixels[rowBase + x] = new Color(freezeTarget, isLake, isRiver, 0f);
            }
        }

        if (freezePixelCount > 0)
            Debug.Log($"[HexMapChunk] Chunk({chunkX},{chunkZ}) freeze mask: {freezePixelCount} pixels with non-zero freezeTarget out of {pixelCount} total");

        freezeTargetMaskTexture.SetPixels(pixels);
        freezeTargetMaskTexture.Apply();
        ArrayPoolUtils.Return<Color>(pixels);

        if (propertyBlock == null)
            propertyBlock = new MaterialPropertyBlock();

        // Re-read the existing property block so we don't overwrite season mask values
        meshRenderer.GetPropertyBlock(propertyBlock);

        Vector2 uvScale  = new Vector2(
            1f / Mathf.Max(uvMax.x - uvMin.x, 0.0001f),
            1f / Mathf.Max(uvMax.y - uvMin.y, 0.0001f));
        Vector2 uvOffset = new Vector2(-uvMin.x * uvScale.x, -uvMin.y * uvScale.y);

        propertyBlock.SetTexture("_FreezeMaskTex", freezeTargetMaskTexture);
        propertyBlock.SetVector("_FreezeMask_ST", new Vector4(uvScale.x, uvScale.y, uvOffset.x, uvOffset.y));
        meshRenderer.SetPropertyBlock(propertyBlock);
    }


    /// </summary>
    public void SetTileIndices(List<int> indices)
    {
        tileIndices.Clear();
        tileIndices.AddRange(indices);
    }
    
    /// <summary>
    /// Mark a specific tile as needing update.
    /// </summary>
    public void MarkTileDirty(int tileIndex)
    {
        if (tileIndices.Contains(tileIndex))
        {
            isDirty = true;
        }
    }
    
    /// <summary>
    /// Mark the chunk as needing mesh rebuild.
    /// </summary>
    public void MarkDirty()
    {
        isDirty = true;
    }
    
    /// <summary>
    /// Rebuild the chunk mesh if dirty.
    /// </summary>
    public void Refresh()
    {
        if (!isDirty) return;

        GenerateTerrainMesh();
        geometryVersion++;
        UpdatePickingMesh(manager.CurrentTerrainLayer != GameManager.PlanetLayerType.Orbit);
        isDirty = false;
    }

    /// <summary>
    /// Works out the ground of every detail level without touching a Unity object, so several chunks can be
    /// calculated at the same time on other processor cores. Hand the result to ApplyGround on the main thread.
    /// </summary>
    internal TerrainBuffers[] CalculateGround()
    {
        var heights = (scratch ??= new TerrainBuffers()).heights;
        heights.Clear();
        var levels = new TerrainBuffers[manager.BevelWidth > 0.0001f ? 3 : 1];
        for (int level = 0; level < levels.Length; level++)
        {
            if (!spare.TryTake(out var buffers)) buffers = new TerrainBuffers();
            levels[level] = BuildStyledGeometry(level, buffers, heights);
        }
        return levels;
    }

    internal void ApplyGround(TerrainBuffers[] levels)
    {
        lodMeshes[0] = mesh;
        for (int level = 0; level < levels.Length; level++)
        {
            if (!lodMeshes[level]) lodMeshes[level] = new Mesh { name = $"Terrain LOD {level}" };
            FillMesh(lodMeshes[level], levels[level]);
            spare.Add(levels[level]);
        }
        meshFilter.sharedMesh = DisplayMesh;
        geometryVersion++;
        isDirty = false;
    }

    /// <summary>Lets go of the memory that was needed to build many chunks at once.</summary>
    internal static void ForgetSpareBuffers() => spare.Clear();
    
    /// <summary>
    /// Force immediate mesh regeneration.
    /// </summary>
    public void ForceRefresh()
    {
        isDirty = true;
        Refresh();
    }
    
    /// <summary>
    /// Builds the production faceted terrain mesh for all stepped hexes assigned to this chunk.
    /// Terrain elevation is authored directly into the CPU mesh and is never shader-displaced.
    /// </summary>
    private void GenerateTerrainMesh()
    {
        if (manager == null || manager.Grid == null || !manager.Grid.IsBuilt || mesh == null)
            return;
        if (manager.UsesCampaignTerrainStyle)
        {
            scratch ??= new TerrainBuffers();
            scratch.heights.Clear();
            lodMeshes[0] = mesh;
            GenerateStyledTerrainMesh(mesh,0);
            if (manager.BevelWidth > 0.0001f)
                for (int level=1; level<=2; ++level)
                {
                    if (!lodMeshes[level]) lodMeshes[level] = new Mesh { name = $"Terrain LOD {level}" };
                    GenerateStyledTerrainMesh(lodMeshes[level],level);
                }
            meshFilter.sharedMesh = DisplayMesh;
            return;
        }

        HexGrid grid = manager.Grid;
        float fullRadius = grid.GetLookupData().s;
        float outerRadius = fullRadius * manager.HexTopScale;
        float bevelWidthWorld = Mathf.Clamp(fullRadius * manager.BevelWidth, 0f, outerRadius);
        float innerRadius = outerRadius - bevelWidthWorld;
        // A zero-width bevel keeps the top and wall meeting at the same height.
        float bevelDrop = bevelWidthWorld > 0.0001f ? Mathf.Max(0f, manager.BevelDrop) : 0f;
        float seamDepth = manager.SeamDepth;
        float chunkOriginX = -manager.MapWidth * 0.5f + chunkX * (manager.MapWidth / Mathf.Max(1, manager.GridChunkCountX));
        float chunkOriginZ = -manager.MapHeight * 0.5f + chunkZ * (manager.MapHeight / Mathf.Max(1, manager.GridChunkCountZ));

        int maximumSubdivision = 1;
        foreach (int tileIndex in tileIndices)
            maximumSubdivision = Mathf.Max(maximumSubdivision, manager.GetTopSubdivision(tileIndex));
        int topVertexEstimate = 1 + 3 * maximumSubdivision * (maximumSubdivision + 1);
        var vertices = new List<Vector3>(tileIndices.Count * (topVertexEstimate + 48));
        var uvs = new List<Vector2>(tileIndices.Count * (topVertexEstimate + 48));
        var normals = new List<Vector3>(tileIndices.Count * (topVertexEstimate + 48));
        var tangents = new List<Vector4>(tileIndices.Count * (topVertexEstimate + 48));
        var triangles = new List<int>(tileIndices.Count * (18 * maximumSubdivision * maximumSubdivision + 72));

        foreach (int tileIndex in tileIndices)
        {
            if (tileIndex < 0 || tileIndex >= grid.TileCount)
                continue;

            Vector3 mapCenter = grid.tileCenters[tileIndex];
            // Chunk parents already contribute flatY. Convert the authoritative world Y
            // exactly once to local mesh space rather than adding either baseline twice.
            float topY = manager.GetRenderedTerrainWorldY(tileIndex) - manager.FlatY;
            float shoulderY = topY - bevelDrop;
            Vector3 localCenter = new Vector3(mapCenter.x - chunkOriginX, topY, mapCenter.z - chunkOriginZ);
            Vector2 centerUV = MapPositionToUV(mapCenter);

            int topStart = vertices.Count;
            var topLookup = new Dictionary<Vector2Int, int>();
            int subdivisions = manager.GetTopSubdivision(tileIndex);
            var sectorVertices = new int[subdivisions + 1, subdivisions + 1];
            for (int sector = 0; sector < 6; sector++)
            {
                float angleA = Mathf.Deg2Rad * (60f * sector - 30f);
                float angleB = Mathf.Deg2Rad * (60f * ((sector + 1) % 6) - 30f);
                Vector3 cornerA = new Vector3(innerRadius * Mathf.Cos(angleA), 0f, innerRadius * Mathf.Sin(angleA));
                Vector3 cornerB = new Vector3(innerRadius * Mathf.Cos(angleB), 0f, innerRadius * Mathf.Sin(angleB));
                for (int a = 0; a <= subdivisions; a++)
                for (int b = 0; b <= subdivisions - a; b++)
                {
                    Vector3 offset = (cornerA * a + cornerB * b) / subdivisions;
                    Vector2Int key = new Vector2Int(Mathf.RoundToInt(offset.x * 100000f), Mathf.RoundToInt(offset.z * 100000f));
                    if (!topLookup.TryGetValue(key, out int index))
                    {
                        Vector3 mapPosition = mapCenter + offset;
                        float curvedY = manager.SampleRenderedTerrainSurfaceY(tileIndex, mapPosition.x, mapPosition.z) - manager.FlatY;
                        index = vertices.Count;
                        topLookup.Add(key, index);
                        AddVertex(new Vector3(localCenter.x + offset.x, curvedY, localCenter.z + offset.z),
                            MapPositionToUV(mapPosition), Vector3.zero, Vector3.right, vertices, uvs, normals, tangents);
                    }
                    sectorVertices[a, b] = index;
                }

                for (int a = 0; a < subdivisions; a++)
                for (int b = 0; b < subdivisions - a; b++)
                {
                    AddTopTriangle(sectorVertices[a, b], sectorVertices[a + 1, b], sectorVertices[a, b + 1], vertices, normals, triangles);
                    if (a + b < subdivisions - 1)
                        AddTopTriangle(sectorVertices[a + 1, b], sectorVertices[a + 1, b + 1], sectorVertices[a, b + 1], vertices, normals, triangles);
                }
            }
            for (int i = topStart; i < vertices.Count; i++)
                normals[i] = normals[i].sqrMagnitude > 0.000001f ? normals[i].normalized : Vector3.up;

            // Give each bevel edge its own vertices so its angled normal remains faceted.
            if (bevelWidthWorld > 0.0001f)
            {
                for (int edge = 0; edge < 6; edge++)
                {
                    float angleA = Mathf.Deg2Rad * (60f * edge - 30f);
                    float angleB = Mathf.Deg2Rad * (60f * ((edge + 1) % 6) - 30f);
                    float cornerAY = manager.GetRenderedCornerSurfaceY(tileIndex, edge) - manager.FlatY;
                    float cornerBY = manager.GetRenderedCornerSurfaceY(tileIndex, (edge + 1) % 6) - manager.FlatY;
                    Vector3 innerA = new Vector3(localCenter.x + innerRadius * Mathf.Cos(angleA), cornerAY, localCenter.z + innerRadius * Mathf.Sin(angleA));
                    Vector3 innerB = new Vector3(localCenter.x + innerRadius * Mathf.Cos(angleB), cornerBY, localCenter.z + innerRadius * Mathf.Sin(angleB));
                    Vector3 outerA = new Vector3(localCenter.x + outerRadius * Mathf.Cos(angleA), cornerAY - bevelDrop, localCenter.z + outerRadius * Mathf.Sin(angleA));
                    Vector3 outerB = new Vector3(localCenter.x + outerRadius * Mathf.Cos(angleB), cornerBY - bevelDrop, localCenter.z + outerRadius * Mathf.Sin(angleB));
                    Vector3 outward = new Vector3(
                        outerA.x + outerB.x - localCenter.x * 2f, 0f,
                        outerA.z + outerB.z - localCenter.z * 2f).normalized;
                    Vector3 bevelNormal = (Vector3.up * bevelWidthWorld + outward * bevelDrop).normalized;
                    Vector3 edgeTangent = (innerB - innerA).normalized;
                    int bevelStart = vertices.Count;

                    // Center UV ownership prevents the rim from sampling an adjacent biome.
                    AddVertex(innerA, centerUV, bevelNormal, edgeTangent, vertices, uvs, normals, tangents);
                    AddVertex(innerB, centerUV, bevelNormal, edgeTangent, vertices, uvs, normals, tangents);
                    AddVertex(outerA, centerUV, bevelNormal, edgeTangent, vertices, uvs, normals, tangents);
                    AddVertex(outerB, centerUV, bevelNormal, edgeTangent, vertices, uvs, normals, tangents);

                    triangles.Add(bevelStart);
                    triangles.Add(bevelStart + 3);
                    triangles.Add(bevelStart + 2);
                    triangles.Add(bevelStart);
                    triangles.Add(bevelStart + 1);
                    triangles.Add(bevelStart + 3);
                }
            }

            for (int edge = 0; edge < 6; edge++)
            {
                float angleA = Mathf.Deg2Rad * (60f * edge - 30f);
                float angleB = Mathf.Deg2Rad * (60f * ((edge + 1) % 6) - 30f);
                Vector3 offsetA = new Vector3(outerRadius * Mathf.Cos(angleA), 0f, outerRadius * Mathf.Sin(angleA));
                Vector3 offsetB = new Vector3(outerRadius * Mathf.Cos(angleB), 0f, outerRadius * Mathf.Sin(angleB));
                Vector3 outward = new Vector3(offsetA.x + offsetB.x, 0f, offsetA.z + offsetB.z).normalized;

                int neighborIndex = grid.GetTileAtPosition(mapCenter + outward * (fullRadius * 1.05f));
                bool hasNeighbor = neighborIndex >= 0 && neighborIndex != tileIndex;
                if (hasNeighbor && manager.IsSameTerrainTier(tileIndex, neighborIndex))
                    continue;
                float bottomY;
                if (!hasNeighbor)
                {
                    bottomY = topY - Mathf.Max(10f, seamDepth);
                }
                else
                {
                    float neighborY = manager.GetRenderedTerrainWorldY(neighborIndex) - manager.FlatY;
                    if (topY > neighborY + 0.0001f)
                        bottomY = neighborY - bevelDrop;
                    else if (manager.HexTopScale < 0.9999f && Mathf.Abs(topY - neighborY) <= 0.0001f && seamDepth > 0f)
                        bottomY = topY - Mathf.Max(seamDepth, bevelDrop);
                    else
                        continue;
                }

                Vector3 upperA = new Vector3(localCenter.x + offsetA.x, shoulderY, localCenter.z + offsetA.z);
                Vector3 upperB = new Vector3(localCenter.x + offsetB.x, shoulderY, localCenter.z + offsetB.z);
                Vector3 lowerA = new Vector3(upperA.x, bottomY, upperA.z);
                Vector3 lowerB = new Vector3(upperB.x, bottomY, upperB.z);
                Vector3 edgeTangent = (upperB - upperA).normalized;
                int wallStart = vertices.Count;
                Vector3 wallNormal = outward;

                // Wall UVs deliberately use the owning (upper) tile center for stable biome selection.
                AddVertex(upperA, centerUV, wallNormal, edgeTangent, vertices, uvs, normals, tangents);
                AddVertex(upperB, centerUV, wallNormal, edgeTangent, vertices, uvs, normals, tangents);
                AddVertex(lowerA, centerUV, wallNormal, edgeTangent, vertices, uvs, normals, tangents);
                AddVertex(lowerB, centerUV, wallNormal, edgeTangent, vertices, uvs, normals, tangents);

                triangles.Add(wallStart);
                triangles.Add(wallStart + 3);
                triangles.Add(wallStart + 2);
                triangles.Add(wallStart);
                triangles.Add(wallStart + 1);
                triangles.Add(wallStart + 3);
            }
        }

        mesh.Clear();
        mesh.indexFormat = IndexFormat.UInt32;
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uvs);
        mesh.SetNormals(normals);
        mesh.SetTangents(tangents);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();

        if (meshCollider != null)
        {
            meshCollider.sharedMesh = null;
            meshCollider.sharedMesh = mesh;
        }
    }

    /// <summary>
    /// Style-profile mesh. Every top, bevel-rim and wall vertex takes its height from
    /// SampleRenderedTerrainSurfaceY, so same-tier neighbors share identical rim heights and
    /// walls join the real upper rim to the real lower rim instead of nominal tile heights.
    /// </summary>
    // Chunk builds are synchronous. Share one scratch set per thread and cache sector connectivity.
    internal sealed class TerrainBuffers
    {
        public readonly Dictionary<(int,int,int),float> heights = new();
        public readonly List<Vector3> positions = new(), normals = new();
        public readonly List<Vector2> uv = new(), selection = new();
        public readonly List<Vector4> tangents = new(), relief = new();
        public readonly List<int> indices = new();
        public readonly Dictionary<Vector2Int,int> lookup = new();
        public readonly int[,] edge = new int[6,13];
        public readonly int[] sector = new int[169];
        public readonly Vector3[] rim = new Vector3[13];
        public readonly float[] lower = new float[13];
        readonly int[][] topology = new int[13][];
        public int[] Triangles(int n)
        {
            if (topology[n] != null) return topology[n];
            int[] pattern = new int[3*n*n];
            int k=0;
            for (int a=0; a<n; a++)
            for (int b=0; b<n-a; b++)
            {
                int v=a*13+b;
                pattern[k++]=v; pattern[k++]=v+13; pattern[k++]=v+1;
                if (a+b<n-1) { pattern[k++]=v+13; pattern[k++]=v+14; pattern[k++]=v+1; }
            }
            return topology[n]=pattern;
        }
    }
    [System.ThreadStatic] static TerrainBuffers scratch;
    static readonly System.Collections.Concurrent.ConcurrentBag<TerrainBuffers> spare = new();

    private void GenerateStyledTerrainMesh(Mesh output,int lod)
    {
        scratch ??= new TerrainBuffers();
        FillMesh(output, BuildStyledGeometry(lod, scratch, scratch.heights));
    }

    private static void FillMesh(Mesh output, TerrainBuffers buffers)
    {
        output.Clear();
        output.indexFormat = buffers.positions.Count <= 65535 ? IndexFormat.UInt16 : IndexFormat.UInt32;
        output.SetVertices(buffers.positions);
        output.SetUVs(0, buffers.uv);
        output.SetUVs(1, buffers.relief);
        output.SetUVs(2, buffers.selection);
        output.SetNormals(buffers.normals);
        output.SetTangents(buffers.tangents);
        output.SetTriangles(buffers.indices, 0);
        output.RecalculateBounds();
    }

    private TerrainBuffers BuildStyledGeometry(int lod, TerrainBuffers buffers, Dictionary<(int,int,int),float> heights)
    {
        HexGrid grid = manager.Grid;
        float fullRadius = grid.GetLookupData().s;
        float outerRadius = fullRadius * manager.HexTopScale;
        float bevelWidthWorld = Mathf.Clamp(fullRadius * manager.BevelWidth, 0f, outerRadius);
        float innerRadius = outerRadius - bevelWidthWorld;
        bool hasBevel = bevelWidthWorld > 0.0001f;
        bool separatedHexes = manager.HexTopScale < 0.9999f && manager.SeamDepth > 0f;
        bool smoothNormals = manager.SmoothTopNormals;
        float flatY = manager.FlatY;
        float chunkOriginX = -manager.MapWidth * 0.5f + chunkX * (manager.MapWidth / Mathf.Max(1, manager.GridChunkCountX));
        float chunkOriginZ = -manager.MapHeight * 0.5f + chunkZ * (manager.MapHeight / Mathf.Max(1, manager.GridChunkCountZ));

        var vertices = buffers.positions; vertices.Clear();
        var uvs = buffers.uv; uvs.Clear();
        var normals = buffers.normals; normals.Clear();
        var tangents = buffers.tangents; tangents.Clear();
        var relief = buffers.relief; relief.Clear();
        var selection = buffers.selection; selection.Clear();
        var triangles = buffers.indices; triangles.Clear();
        var topLookup = buffers.lookup;
        var edgeTop = buffers.edge;
        var rim = buffers.rim;
        var lowerY = buffers.lower;
        var sectorVertices = buffers.sector;
        float Sample(int tile,float x,float z)
        {
            var key = (tile,Mathf.RoundToInt(x*10000f),Mathf.RoundToInt(z*10000f));
            if (!heights.TryGetValue(key,out float height))
                heights[key] = height = manager.MeshY(tile,x,z);
            return height;
        }
        void FillSelection(int tile,Vector3 center)
        {
            while (selection.Count < vertices.Count)
            {
                var point = vertices[selection.Count] - center;
                float x = Mathf.Abs(point.x), z = Mathf.Abs(point.z);
                float radial = Mathf.Max(x,0.5f*x+0.8660254f*z) / Mathf.Max(0.001f,outerRadius*0.8660254f);
                selection.Add(new Vector2(tile+1,radial));
            }
        }
        void FillRelief(int tile)
        {
            while (relief.Count < vertices.Count)
            {
                Vector3 vertex = vertices[relief.Count];
                relief.Add(manager.ReliefData(tile, vertex.x + chunkOriginX, vertex.z + chunkOriginZ));
            }
        }

        // Broken rock standing along the top of a cliff, so the edge is visible from the high side too. Each knot
        // of the rim carries a front lip, a crest and a foot buried behind it.
        void AddRock(int tile, Vector3 a, Vector3 b, Vector3 c, Vector3 facing, Vector3 tangent, float shadeA, float shadeB, float shadeC, float warmth)
        {
            Vector3 face = Vector3.Cross(b - a, c - a);
            if (face.sqrMagnitude < 1e-9f) return;
            bool flip = Vector3.Dot(face, facing) < 0f;
            if (flip) { face = -face; (b, c) = (c, b); (shadeB, shadeC) = (shadeC, shadeB); }
            face.Normalize();
            int first = vertices.Count;
            void Corner(Vector3 v, float shade)
            {
                AddVertex(v, MapPositionToUV(new Vector3(v.x + chunkOriginX, 0f, v.z + chunkOriginZ)), face, tangent, vertices, uvs, normals, tangents);
                relief.Add(new Vector4(0.92f, shade, 0f, warmth));
            }
            Corner(a, shadeA); Corner(b, shadeB); Corner(c, shadeC);
            triangles.Add(first); triangles.Add(first + 1); triangles.Add(first + 2);
        }

        void AddOutcropRow(int tile, int edge, int cuts, Vector3 outward, Vector3 tangent)
        {
            var style = manager.ActiveTerrainStyle;
            FillRelief(tile);
            float warmth = manager.ReliefData(tile, grid.tileCenters[tile].x, grid.tileCenters[tile].z).w;
            float start = manager.OutcropAtCorner(tile, edge, false, out Vector3 startIn);
            float finish = manager.OutcropAtCorner(tile, edge, true, out Vector3 finishIn);
            Vector3 lip0 = default, crest0 = default, foot0 = default;
            float rise0 = 0f;
            for (int k = 0; k <= cuts; k++)
            {
                float t = k / (float)cuts, middle = Mathf.Sin(Mathf.PI * t), joined = Mathf.Lerp(start, finish, t);
                // Neighboring knots share a block, so rocks read as chunks instead of teeth.
                float block = ForestDistribution.UnitValue(tile * 31 + edge, (k + 1) / 2, 211), grain = ForestDistribution.UnitValue(tile * 31 + edge, k, 223);
                float tall = joined * (1f - 0.7f * middle) + middle * (0.12f + 1.45f * block * block + 0.3f * grain);
                float rise = rim[k].y - lowerY[k] < 0.05f ? 0f : style.cliffOutcropHeight * Mathf.Max(0f, tall);
                Vector3 lean = Vector3.Lerp(t < 0.5f ? startIn : finishIn, -outward, Mathf.SmoothStep(0f, 1f, 2f * Mathf.Min(t, 1f - t))).normalized;
                float depth = fullRadius * style.cliffOutcropWidth * Mathf.Clamp(0.4f + 0.55f * tall + middle * (0.7f * grain - 0.3f), 0.3f, 1.25f);
                Vector3 lip = rim[k] + lean * (depth * (0.16f - 0.3f * middle * (block - 0.4f))) + Vector3.up * (rise * (0.82f - 0.25f * middle * grain));
                Vector3 crest = rim[k] + lean * (depth * (0.5f + 0.3f * middle * (grain - 0.5f))) + Vector3.up * (rise * (1f - 0.3f * middle * (1f - grain)));
                Vector3 foot = rim[k] + lean * depth;
                foot.y = Mathf.Min(rim[k].y + rise, Sample(tile, foot.x + chunkOriginX, foot.z + chunkOriginZ) - flatY) - 0.08f;
                if (k > 0 && (rise > 0.02f || rise0 > 0.02f))
                {
                    Vector3 front = outward + Vector3.up * 0.25f, back = Vector3.up * 0.4f - outward;
                    AddRock(tile, rim[k - 1], rim[k], lip0, front, tangent, 0.35f, 0.35f, 0.05f, warmth);
                    AddRock(tile, rim[k], lip, lip0, front, tangent, 0.35f, 0.05f, 0.05f, warmth);
                    AddRock(tile, lip0, lip, crest0, Vector3.up, tangent, 0.05f, 0.05f, 0f, warmth);
                    AddRock(tile, lip, crest, crest0, Vector3.up, tangent, 0.05f, 0f, 0f, warmth);
                    AddRock(tile, crest0, crest, foot0, back, tangent, 0f, 0f, 0.6f, warmth);
                    AddRock(tile, crest, foot, foot0, back, tangent, 0f, 0.6f, 0.6f, warmth);
                }
                (lip0, crest0, foot0, rise0) = (lip, crest, foot, rise);
            }
            if (lod > 1 || style.cliffBoulders <= 0f) return;
            int seed = tile * 31 + edge, lower = manager.TileAcross(tile, edge);
            for (int side = 0; side < 2; side++)
            {
                int count = Mathf.FloorToInt(style.cliffBoulders * 2f * ForestDistribution.UnitValue(seed, side, 241) + 0.5f);
                for (int n = 0; n < count; n++)
                {
                    float Pick(int salt) => ForestDistribution.UnitValue(seed, n * 7 + side, salt);
                    int knot = Mathf.Clamp(Mathf.RoundToInt(cuts * Mathf.Lerp(0.12f, 0.88f, Pick(251))), 1, cuts - 1);
                    if (rim[knot].y - lowerY[knot] < 1f || side == 1 && lower < 0) continue;
                    float size = Mathf.Lerp(0.05f, 0.13f, Pick(257) * Pick(263)) * fullRadius;
                    Vector3 at = rim[knot] + outward * (side == 0 ? -fullRadius * Mathf.Lerp(0.2f, 0.62f, Pick(269)) : fullRadius * Mathf.Lerp(0.07f, 0.34f, Pick(269)));
                    AddBoulder(side == 0 ? tile : lower, at, size, seed * 5 + n * 2 + side, tangent, warmth);
                }
            }
        }

        void AddBoulder(int tile, Vector3 at, float size, int seed, Vector3 tangent, float warmth)
        {
            const int Sides = 5;
            Vector3 heart = at;
            heart.y = Sample(tile, at.x + chunkOriginX, at.z + chunkOriginZ) - flatY;
            float turn = 6.283185f * ForestDistribution.UnitValue(seed, 1, 271), squash = Mathf.Lerp(0.55f, 0.95f, ForestDistribution.UnitValue(seed, 2, 271));
            // Three uneven rings: buried base, widest shoulder and a tilted top.
            Vector3 Ring(int ring, int side)
            {
                side %= Sides;
                float wild = ForestDistribution.UnitValue(seed, ring * 11 + side, 277);
                float angle = turn + (side + 0.5f * (wild - 0.5f) + ring * 0.35f) * 6.283185f / Sides;
                float radius = size * (ring == 0 ? 0.95f : ring == 1 ? 1f : 0.55f) * Mathf.Lerp(0.75f, 1.2f, wild);
                float up = size * squash * (ring == 0 ? -0.45f : ring == 1 ? 0.3f + 0.4f * wild : 0.85f + 0.4f * wild);
                return heart + new Vector3(Mathf.Cos(angle) * radius, up, Mathf.Sin(angle) * radius);
            }
            Vector3 top = heart + Vector3.up * (size * squash * 1.05f);
            for (int side = 0; side < Sides; side++)
            {
                for (int ring = 0; ring < 2; ring++)
                {
                    Vector3 a = Ring(ring, side), b = Ring(ring, side + 1), c = Ring(ring + 1, side), d = Ring(ring + 1, side + 1);
                    Vector3 away = (a + b) * 0.5f - heart;
                    away.y = 0.2f * size;
                    float low = ring == 0 ? 0.7f : 0.15f, high = ring == 0 ? 0.15f : 0f;
                    AddRock(tile, a, b, c, away, tangent, low, low, high, warmth);
                    AddRock(tile, b, d, c, away, tangent, low, high, high, warmth);
                }
                AddRock(tile, Ring(2, side), Ring(2, side + 1), top, Vector3.up, tangent, 0f, 0f, 0f, warmth);
            }
        }

        foreach (int tileIndex in tileIndices)
        {
            if (tileIndex < 0 || tileIndex >= grid.TileCount)
                continue;

            Vector3 mapCenter = grid.tileCenters[tileIndex];
            Vector3 localCenter = new Vector3(mapCenter.x - chunkOriginX, 0f, mapCenter.z - chunkOriginZ);
            Vector2 centerUV = MapPositionToUV(mapCenter);
            int subdivisions = manager.GetTopSubdivision(tileIndex,lod);
            var pattern = buffers.Triangles(subdivisions);

            int topStart = vertices.Count;
            topLookup.Clear();
            for (int sector = 0; sector < 6; sector++)
            {
                float angleA = Mathf.Deg2Rad * (60f * sector - 30f);
                float angleB = Mathf.Deg2Rad * (60f * ((sector + 1) % 6) - 30f);
                Vector3 cornerA = new Vector3(innerRadius * Mathf.Cos(angleA), 0f, innerRadius * Mathf.Sin(angleA));
                Vector3 cornerB = new Vector3(innerRadius * Mathf.Cos(angleB), 0f, innerRadius * Mathf.Sin(angleB));
                for (int a = 0; a <= subdivisions; a++)
                for (int b = 0; b <= subdivisions - a; b++)
                {
                    Vector3 offset = (cornerA * a + cornerB * b) / subdivisions;
                    Vector2Int key = new Vector2Int(Mathf.RoundToInt(offset.x * 100000f), Mathf.RoundToInt(offset.z * 100000f));
                    if (!topLookup.TryGetValue(key, out int index))
                    {
                        Vector3 mapPosition = mapCenter + offset;
                        float y = Sample(tileIndex, mapPosition.x, mapPosition.z) - flatY;
                        if (a+b > 0) offset += manager.EdgeDrift(tileIndex, sector, b/(float)(a+b), (a+b)/(float)subdivisions);
                        index = vertices.Count;
                        topLookup.Add(key, index);
                        AddVertex(new Vector3(localCenter.x + offset.x, y, localCenter.z + offset.z),
                            MapPositionToUV(mapPosition), Vector3.zero, Vector3.right, vertices, uvs, normals, tangents);
                    }
                    sectorVertices[a*13+b] = index;
                    // a + b == subdivisions lies on the tile-top boundary, b steps from corner A to corner B.
                    if (a + b == subdivisions) edgeTop[sector, b] = index;
                }

                for (int p=0; p<pattern.Length; p+=3)
                    AddTopTriangle(sectorVertices[pattern[p]], sectorVertices[pattern[p+1]], sectorVertices[pattern[p+2]], vertices, normals, triangles);
            }

            if (smoothNormals)
            {
                for (int edge = 0; edge < 6; edge++)
                for (int k = 0; k <= subdivisions; k++)
                    normals[edgeTop[edge, k]] = Vector3.zero;
                for (int edge = 0; edge < 6; edge++)
                for (int k = 0; k <= subdivisions; k++)
                    normals[edgeTop[edge, k]] += manager.GetStyledBoundaryNormal(tileIndex, edge, k / (float)subdivisions);
            }
            for (int i = topStart; i < vertices.Count; i++)
                normals[i] = normals[i].sqrMagnitude > 0.000001f ? normals[i].normalized : Vector3.up;

            for (int edge = 0; edge < 6; edge++)
            {
                float angleA = Mathf.Deg2Rad * (60f * edge - 30f);
                float angleB = Mathf.Deg2Rad * (60f * ((edge + 1) % 6) - 30f);
                Vector3 outerA = new Vector3(outerRadius * Mathf.Cos(angleA), 0f, outerRadius * Mathf.Sin(angleA));
                Vector3 outerB = new Vector3(outerRadius * Mathf.Cos(angleB), 0f, outerRadius * Mathf.Sin(angleB));
                Vector3 outward = new Vector3(outerA.x + outerB.x, 0f, outerA.z + outerB.z).normalized;
                Vector3 edgeTangent = (outerB - outerA).normalized;
                int neighborIndex = grid.GetTileAtPosition(mapCenter + outward * (fullRadius * 1.05f));
                bool hasNeighbor = neighborIndex >= 0 && neighborIndex != tileIndex;

                bool cliff = manager.IsCliff(tileIndex, edge);
                // Use the same knot sequence on both rims even across different chunk LODs.
                int cuts = hasBevel ? Mathf.Max(manager.GetTopSubdivision(tileIndex), hasNeighbor ? manager.GetTopSubdivision(neighborIndex) : 1) : subdivisions;
                int cliffDetail = CampaignTerrainStyleProfile.Subdivision(manager.ActiveTerrainStyle.cliffHorizontalDetail,lod);
                for (int k = 0; k <= cuts; k++)
                {
                    Vector3 offset = Vector3.Lerp(outerA, outerB, k / (float)cuts);
                    float worldX = mapCenter.x + offset.x;
                    float worldZ = mapCenter.z + offset.z;
                    offset += manager.EdgeDrift(tileIndex,edge,k/(float)cuts,1f);
                    float rimY = hasBevel
                        ? Sample(tileIndex, worldX, worldZ) - flatY
                        : vertices[edgeTop[edge, k]].y;
                    rim[k] = new Vector3(localCenter.x + offset.x, rimY, localCenter.z + offset.z);
                    lowerY[k] = hasNeighbor ? Sample(neighborIndex, worldX, worldZ) - flatY
                        : rimY - Mathf.Max(10f, manager.SeamDepth);
                    if (separatedHexes) lowerY[k] = Mathf.Min(lowerY[k], rimY - manager.SeamDepth);
                }

                Vector2 SurfaceUV(Vector3 v) => MapPositionToUV(new Vector3(v.x + chunkOriginX, 0f, v.z + chunkOriginZ));
                if (hasBevel)
                {
                    int start = vertices.Count;
                    for (int k = 0; k <= subdivisions; k++)
                    {
                        int top = edgeTop[edge, k];
                        AddVertex(vertices[top], uvs[top], Vector3.zero, edgeTangent, vertices, uvs, normals, tangents);
                    }
                    int outer = vertices.Count;
                    for (int k = 0; k <= cuts; k++)
                        AddVertex(rim[k], SurfaceUV(rim[k]), Vector3.zero, edgeTangent, vertices, uvs, normals, tangents);
                    int a = 0, b = 0;
                    while (a < subdivisions || b < cuts)
                    {
                        int inside = start + a, outside = outer + b;
                        bool advanceRim = b < cuts && (a == subdivisions || (b + 1) * subdivisions <= (a + 1) * cuts);
                        int next = advanceRim ? outer + (++b) : start + (++a);
                        AddTopTriangle(inside, next, outside, vertices, normals, triangles);
                    }
                    for (int i = start; i < vertices.Count; i++)
                    {
                        Vector3 face = normals[i].sqrMagnitude > 1e-8f ? normals[i].normalized : Vector3.up;
                        if (smoothNormals && !cliff)
                        {
                            float fraction = i < outer ? (i - start) / (float)subdivisions : (i - outer) / (float)cuts;
                            face = Vector3.Lerp(manager.GetStyledBoundaryNormal(tileIndex, edge, fraction), face, 0.23f).normalized;
                        }
                        normals[i] = face;
                    }
                }

                if (cliff && manager.ActiveTerrainStyle.cliffOutcropHeight > 0.001f && manager.IsCliffTop(tileIndex, edge))
                    AddOutcropRow(tileIndex, edge, cuts, outward, edgeTangent);

                // Wall: only where this tile's rim is above the neighbor's surface. The lower tile
                // adds nothing, and a crossing is split exactly where both rims meet.
                const float epsilon = 0.0005f;
                for (int k = 0; k < cuts; k++)
                {
                    float dropA = rim[k].y - lowerY[k];
                    float dropB = rim[k + 1].y - lowerY[k + 1];
                    if (dropA <= epsilon && dropB <= epsilon) continue;

                    Vector3 upperA = rim[k], upperB = rim[k + 1];
                    Vector3 lowerA = new Vector3(upperA.x, lowerY[k], upperA.z);
                    Vector3 lowerB = new Vector3(upperB.x, lowerY[k + 1], upperB.z);
                    if (dropA <= epsilon)
                        upperA = lowerA = Vector3.Lerp(upperA, upperB, Mathf.Clamp01(dropA / (dropA - dropB)));
                    else if (dropB <= epsilon)
                        upperB = lowerB = Vector3.Lerp(upperA, upperB, Mathf.Clamp01(dropA / (dropA - dropB)));

                    var style = manager.ActiveTerrainStyle;
                    int rows = cliff ? CampaignTerrainStyleProfile.Subdivision(style.cliffVerticalDetail,lod) : 1;
                    if (cliff) FillRelief(tileIndex);
                    Vector3 FacePoint(Vector3 top, Vector3 foot, int column, int row)
                    {
                        float t = row / (float)rows;
                        Vector3 point = Vector3.Lerp(top, foot, t);
                        if (!cliff || column == 0 || column == cuts || row == 0 || row == rows) return point;
                        // Shared sample at each knot. End columns stay on the exact vertical seam.
                        float along = column * cliffDetail / (float)cuts;
                        int segment = Mathf.FloorToInt(along);
                        float rough = Mathf.Lerp(ForestDistribution.UnitValue(tileIndex*31+edge,segment,row),
                            ForestDistribution.UnitValue(tileIndex*31+edge,segment+1,row),along-segment);
                        float span = Mathf.Min(fullRadius * style.cliffRecessDepth, (top.y - foot.y) * 0.32f);
                        float fault = ForestDistribution.UnitValue(tileIndex,edge,column);
                        float ledge = Mathf.Sin(5f * Mathf.PI * t + tileIndex + fault * 0.6f);
                        float fissure = Mathf.Pow(Mathf.Clamp01((0.58f-fault)*2.6f),2f);
                        float terrace = Mathf.SmoothStep(0f,1f,(t-0.66f)*3.4f);
                        float rock = 0.46f * ledge - 0.35f * rough - 0.63f * fissure + terrace;
                        return point + outward * (span * rock * Mathf.Sin(Mathf.PI * t));
                    }
                    for (int row = 0; row < rows; row++)
                    {
                        Vector3 p = FacePoint(upperA, lowerA, k, row);
                        Vector3 q = FacePoint(upperB, lowerB, k + 1, row);
                        Vector3 u = FacePoint(upperA, lowerA, k, row + 1);
                        Vector3 v = FacePoint(upperB, lowerB, k + 1, row + 1);
                        Vector3 normal = Vector3.Cross(q - u, v - p).normalized;
                        if (Vector3.Dot(normal, outward) < 0f) normal = -normal;
                        int wallStart = vertices.Count;
                        AddVertex(p, SurfaceUV(p), normal, edgeTangent, vertices, uvs, normals, tangents);
                        AddVertex(q, SurfaceUV(q), normal, edgeTangent, vertices, uvs, normals, tangents);
                        AddVertex(u, SurfaceUV(u), normal, edgeTangent, vertices, uvs, normals, tangents);
                        AddVertex(v, SurfaceUV(v), normal, edgeTangent, vertices, uvs, normals, tangents);
                        if (cliff)
                        {
                            for (int corner = 0; corner < 4; corner++)
                            {
                                float t = (row + (corner >> 1)) / (float)rows;
                                relief.Add(new Vector4(0.84f + 0.16f * Mathf.Sin(Mathf.PI * t),
                                    t * t + 0.15f * (1f - Vector3.Dot(normal, outward)), 0, manager.ReliefData(tileIndex, mapCenter.x, mapCenter.z).w));
                            }
                        }
                        if (dropA > epsilon)
                        {
                            triangles.Add(wallStart); triangles.Add(wallStart + 3); triangles.Add(wallStart + 2);
                        }
                        if (dropB > epsilon)
                        {
                            triangles.Add(wallStart); triangles.Add(wallStart + 1); triangles.Add(wallStart + 3);
                        }
                    }
                }
            }
            FillRelief(tileIndex);
            FillSelection(tileIndex,localCenter);
        }

        return buffers;
    }

    private Vector2 MapPositionToUV(Vector3 mapPosition)
    {
        return new Vector2(
            (mapPosition.x + manager.MapWidth * 0.5f) / manager.MapWidth,
            Mathf.Clamp01((mapPosition.z + manager.MapHeight * 0.5f) / manager.MapHeight));
    }

    private static void AddVertex(
        Vector3 position, Vector2 uv, Vector3 normal, Vector3 tangent,
        List<Vector3> vertices, List<Vector2> uvs, List<Vector3> normals, List<Vector4> tangents)
    {
        vertices.Add(position);
        uvs.Add(uv);
        normals.Add(normal);
        tangents.Add(new Vector4(tangent.x, tangent.y, tangent.z, 1f));
    }

    private static void AddTopTriangle(int a, int b, int c, List<Vector3> vertices,
        List<Vector3> normals, List<int> triangles)
    {
        Vector3 face = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
        if (face.y < 0f)
        {
            int swap = b;
            b = c;
            c = swap;
            face = -face;
        }
        triangles.Add(a);
        triangles.Add(b);
        triangles.Add(c);
        normals[a] += face;
        normals[b] += face;
        normals[c] += face;
    }
    
    /// <summary>
    /// Get the world-space bounds of this chunk.
    /// </summary>
    public Bounds GetBounds()
    {
        if (mesh != null && meshRenderer != null)
        {
            return meshRenderer.bounds;
        }
        Vector3 center = transform.TransformPoint(new Vector3(
            (localMinX + localMaxX) * 0.5f, 
            0f, 
            (localMinZ + localMaxZ) * 0.5f));
        Vector3 size = new Vector3(localMaxX - localMinX, 10f, localMaxZ - localMinZ);
        return new Bounds(center, size);
    }
    
    MeshCollider pick;
    int geometryVersion, cookedVersion = -1;

    internal void UpdatePickingMesh(bool enabled)
    {
        if (!CollisionMesh || CollisionMesh.vertexCount == 0 || !manager) return;
        if (!pick)
        {
            var node = new GameObject($"Terrain picking {chunkX},{chunkZ}");
            node.transform.SetParent(manager.transform,false);
            node.transform.localPosition = new Vector3(-manager.MapWidth*0.5f + chunkX*manager.ColumnWidth,
                manager.FlatY, transform.localPosition.z);
            int layer = LayerMask.NameToLayer("Terrain");
            if (layer >= 0) node.layer = layer;
            pick = node.AddComponent<MeshCollider>();
        }
        if (geometryVersion != cookedVersion)
        {
            pick.sharedMesh = null;
            pick.sharedMesh = CollisionMesh;
            cookedVersion = geometryVersion;
        }
        SetPickingEnabled(enabled);
    }

    internal void SetPickingEnabled(bool value)
    {
        if (pick) pick.enabled = value;
    }

    internal bool TryPick(Ray ray, float range, out RaycastHit hit)
    {
        hit = default;
        return pick && pick.enabled && pick.bounds.IntersectRay(ray,out float near) &&
            near <= range && pick.Raycast(ray,out hit,range);
    }

    private void OnDestroy()
    {
        if (pick) { if (Application.isPlaying) Destroy(pick.gameObject); else DestroyImmediate(pick.gameObject); }
        for (int i=1;i<lodMeshes.Length;++i)
            if (lodMeshes[i]) { if (Application.isPlaying) Destroy(lodMeshes[i]); else DestroyImmediate(lodMeshes[i]); }
        if (mesh != null)
        {
            if (Application.isPlaying) Destroy(mesh);
            else DestroyImmediate(mesh);
        }
        // Don't destroy material - it's shared/managed by ChunkManager
    }
}
