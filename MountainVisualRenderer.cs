using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(HexMapChunkManager))]
public sealed class MountainVisualRenderer : MonoBehaviour
{
    private sealed class Placement
    {
        public int tileIndex;
        public int mask;
        public int rotationSteps;
        public MountainModelDatabase.MountainModelEntry entry;
        public GameObject instance;
        public Collider[] colliders;
        public int columnIndex;
    }

    private static readonly Vector3[] ClockwiseEdgeNormals =
    {
        new Vector3(1f, 0f, 0f),
        new Vector3(0.5f, 0f, -0.8660254f),
        new Vector3(-0.5f, 0f, -0.8660254f),
        new Vector3(-1f, 0f, 0f),
        new Vector3(-0.5f, 0f, 0.8660254f),
        new Vector3(0.5f, 0f, 0.8660254f)
    };

    private static RaycastHit[] raycastHits = new RaycastHit[128];
    private readonly MaterialPropertyBlock materialProperties = new MaterialPropertyBlock();
    private readonly Dictionary<int, Placement> placementsByTile = new Dictionary<int, Placement>();
    private readonly Dictionary<Collider, int> colliderToTile = new Dictionary<Collider, int>();
    private readonly List<Placement> placements = new List<Placement>();
    private readonly Dictionary<GameObject, Placement> ghostPlacements = new Dictionary<GameObject, Placement>();
    private HexMapChunkManager terrain;
    private PlanetGenerator planet;
    private HexGrid grid;
    private MountainModelDatabase database;
    private float openEdgeBurialDepth;
    private float summitVariationStrength;
    private float rockTextureContribution;
    private float normalMapContribution;
    private float biomeMaterialBlending;
    private bool dynamicSnow;
    private int[] tileMasks;
    private bool planBuilt;

    public bool HasPlacement(int tileIndex) => placementsByTile.ContainsKey(tileIndex);

    public void BuildPlacementPlan(
        HexMapChunkManager terrainRenderer,
        PlanetGenerator sourcePlanet,
        MountainModelDatabase modelDatabase,
        float edgeBurialDepth,
        float interiorVariationStrength,
        float rockTexture,
        float normalMap,
        float biomeBlend,
        bool snowEnabled)
    {
        ClearVisuals();
        terrain = terrainRenderer;
        planet = sourcePlanet;
        grid = sourcePlanet != null ? sourcePlanet.Grid : null;
        database = modelDatabase;
        openEdgeBurialDepth = Mathf.Max(0f, edgeBurialDepth);
        summitVariationStrength = Mathf.Max(0f, interiorVariationStrength);
        rockTextureContribution = Mathf.Clamp01(rockTexture);
        normalMapContribution = Mathf.Clamp01(normalMap);
        biomeMaterialBlending = Mathf.Clamp01(biomeBlend);
        dynamicSnow = snowEnabled;
        planBuilt = false;

        if (terrain == null || planet == null || grid == null || !grid.IsBuilt ||
            planet.data == null || database == null)
            return;

        int tileCount = grid.TileCount;
        bool[] eligible = new bool[tileCount];
        tileMasks = new int[tileCount];

        for (int i = 0; i < tileCount; i++)
        {
            eligible[i] = planet.data.TryGetValue(i, out HexTileData tile) &&
                          tile.isLand && !tile.isRiver && !tile.isLake &&
                          tile.elevationTier == ElevationTier.Mountain;
        }

        for (int tileIndex = 0; tileIndex < tileCount; tileIndex++)
        {
            if (!eligible[tileIndex] || grid.neighbors[tileIndex] == null) continue;
            foreach (int neighborIndex in grid.neighbors[tileIndex])
            {
                if (neighborIndex <= tileIndex || neighborIndex < 0 || neighborIndex >= tileCount ||
                    !eligible[neighborIndex])
                    continue;

                int direction = GetDirection(tileIndex, neighborIndex);
                if (direction < 0 || !HasReciprocalNeighbor(neighborIndex, tileIndex, (direction + 3) % 6))
                    continue;

                tileMasks[tileIndex] |= 1 << direction;
                tileMasks[neighborIndex] |= 1 << ((direction + 3) % 6);
            }
        }

        bool[] visited = new bool[tileCount];
        Queue<int> queue = new Queue<int>();
        var component = new List<int>();
        var unsupportedMasks = new HashSet<int>();
        int fallbackTileCount = 0;
        for (int start = 0; start < tileCount; start++)
        {
            if (!eligible[start] || visited[start]) continue;
            component.Clear();
            bool completeCoverage = true;
            visited[start] = true;
            queue.Enqueue(start);

            while (queue.Count > 0)
            {
                int current = queue.Dequeue();
                component.Add(current);
                if (database.GetModelsForMask(tileMasks[current]).Count == 0)
                {
                    completeCoverage = false;
                    unsupportedMasks.Add(tileMasks[current]);
                }
                for (int edge = 0; edge < 6; edge++)
                {
                    if ((tileMasks[current] & (1 << edge)) == 0) continue;
                    int neighbor = FindNeighborInDirection(current, edge);
                    if (neighbor >= 0 && !visited[neighbor])
                    {
                        visited[neighbor] = true;
                        queue.Enqueue(neighbor);
                    }
                }
            }

            if (!completeCoverage)
            {
                fallbackTileCount += component.Count;
                continue;
            }
            foreach (int tileIndex in component)
            {
                if (!TryChooseModel(tileIndex, tileMasks[tileIndex], out var model))
                    continue;
                var placement = new Placement
                {
                    tileIndex = tileIndex,
                    mask = tileMasks[tileIndex],
                    rotationSteps = model.RotationSteps,
                    entry = model.Entry,
                    columnIndex = GetColumnIndex(tileIndex)
                };
                placements.Add(placement);
                placementsByTile.Add(tileIndex, placement);
            }
        }
        planBuilt = true;
        tileMasks = null;
        if (fallbackTileCount > 0)
            Debug.LogWarning(
                $"[MountainVisualRenderer] Procedural fallback retained for {fallbackTileCount} mountain tiles; the database has no compatible entries for masks {string.Join(", ", unsupportedMasks)}.",
                this);
    }

    public void BuildVisuals()
    {
        if (!planBuilt || terrain == null || grid == null) return;
        float hexWidth = Mathf.Sqrt(3f) * grid.GetLookupData().s;

        foreach (Placement placement in placements)
            BuildVisual(placement, hexWidth);
        SetVisible(terrain.CurrentTerrainLayer != GameManager.PlanetLayerType.Orbit);
        Physics.SyncTransforms();
    }

    public IEnumerator BuildVisualsCoroutine(int batchSize)
    {
        if (!planBuilt || terrain == null || grid == null) yield break;
        float hexWidth = Mathf.Sqrt(3f) * grid.GetLookupData().s;
        int batch = 0;
        foreach (Placement placement in placements)
        {
            BuildVisual(placement, hexWidth);
            batch++;
            if (batch < Mathf.Max(1, batchSize)) continue;
            batch = 0;
            yield return null;
        }
        SetVisible(terrain.CurrentTerrainLayer != GameManager.PlanetLayerType.Orbit);
        Physics.SyncTransforms();
    }

    private void BuildVisual(Placement placement, float hexWidth)
    {
        Transform column = terrain.GetColumnParentForTile(placement.tileIndex);
        if (column == null) return;

        GameObject instance = Instantiate(placement.entry.prefab, column, false);
        placement.instance = instance;
        instance.name = $"Mountain_{placement.tileIndex}_{placement.entry.assetId}";
        instance.layer = gameObject.layer;
        Vector3 center = grid.tileCenters[placement.tileIndex];
        float scale = hexWidth / placement.entry.authoredReferenceHexWidth;
        instance.transform.localPosition = new Vector3(
            center.x - column.localPosition.x,
            terrain.GetModularMountainFoundationY(placement.tileIndex) - terrain.FlatY -
            placement.entry.authoredReferenceBaseElevation * scale,
            center.z);
        instance.transform.localScale = Vector3.one * scale;
        instance.transform.localRotation = Quaternion.Euler(0f, placement.rotationSteps * 60f, 0f);

        ApplyMaterialOverrides(instance, placement.entry.materialOverrides);
        EnsurePickableMeshes(placement);
        ApplyMaterialParameters(placement);
        foreach (Collider collider in placement.colliders)
            if (collider != null) colliderToTile[collider] = placement.tileIndex;
    }

    public void SetVisible(bool visible)
    {
        foreach (Placement placement in placements)
        {
            if (placement.instance == null) continue;
            foreach (Renderer renderer in placement.instance.GetComponentsInChildren<Renderer>(true))
                renderer.enabled = visible;
            if (placement.colliders == null) continue;
            foreach (Collider collider in placement.colliders)
                if (collider != null) collider.enabled = visible;
        }
        foreach (GameObject ghost in ghostPlacements.Keys)
            if (ghost != null)
                foreach (Renderer renderer in ghost.GetComponentsInChildren<Renderer>(true))
                    renderer.enabled = visible;
    }

    public void CopyColumnToGhost(int sourceColumn, Transform ghostColumn)
    {
        if (ghostColumn == null) return;
        foreach (Placement placement in placements)
        {
            if (placement.columnIndex != sourceColumn || placement.instance == null) continue;
            GameObject ghost = Instantiate(placement.instance, ghostColumn, false);
            ghost.name = placement.instance.name + "_Ghost";
            ghostPlacements[ghost] = placement;
            foreach (Collider collider in ghost.GetComponentsInChildren<Collider>(true))
                collider.enabled = false;
        }
    }

    public bool TrySampleSurfaceY(int tileIndex, float worldX, float worldZ, out float surfaceY)
    {
        surfaceY = 0f;
        if (!placementsByTile.TryGetValue(tileIndex, out Placement placement) ||
            placement.colliders == null)
            return false;

        float sampleX = worldX;
        if (terrain.WrapEnabled)
        {
            float period = grid.MapWidth;
            float centerX = grid.tileCenters[tileIndex].x;
            sampleX = centerX + (worldX - centerX) - period * Mathf.Round((worldX - centerX) / period);
        }
        float topY = terrain.GetModularMountainFoundationY(tileIndex) + 1000f;
        Ray ray = new Ray(new Vector3(sampleX, topY, worldZ), Vector3.down);
        float nearest = float.PositiveInfinity;
        bool found = false;
        foreach (Collider collider in placement.colliders)
        {
            if (collider == null || !collider.enabled) continue;
            if (!collider.Raycast(ray, out RaycastHit hit, 2000f) || hit.distance >= nearest) continue;
            nearest = hit.distance;
            surfaceY = hit.point.y;
            found = true;
        }
        return found;
    }

    public bool TryRaycast(Ray ray, out int tileIndex, out RaycastHit nearestHit)
    {
        tileIndex = -1;
        nearestHit = default;
        if (colliderToTile.Count == 0) return false;
        int hitCount;
        while (true)
        {
            int capacity = raycastHits.Length;
            hitCount = Physics.RaycastNonAlloc(ray, raycastHits, 100000f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (hitCount < capacity) break;
            Array.Resize(ref raycastHits, capacity * 2);
        }

        float nearestDistance = float.PositiveInfinity;
        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit hit = raycastHits[i];
            if (hit.collider == null || !colliderToTile.TryGetValue(hit.collider, out int hitTile) ||
                hit.distance >= nearestDistance)
                continue;
            nearestDistance = hit.distance;
            nearestHit = hit;
            tileIndex = hitTile;
        }
        return tileIndex >= 0;
    }

    public void RefreshMaterialParameters(List<int> changedTiles = null)
    {
        foreach (Placement placement in placements)
        {
            if (changedTiles != null && !changedTiles.Contains(placement.tileIndex)) continue;
            if (placement.instance != null) ApplyMaterialParameters(placement, placement.instance);
        }
        foreach (var pair in ghostPlacements)
            if (pair.Key != null &&
                (changedTiles == null || changedTiles.Contains(pair.Value.tileIndex)))
                ApplyMaterialParameters(pair.Value, pair.Key);
    }

    public void ClearVisuals()
    {
        foreach (Placement placement in placements)
            if (placement.instance != null) DestroyImmediate(placement.instance);
        foreach (GameObject ghost in ghostPlacements.Keys)
            if (ghost != null) DestroyImmediate(ghost);
        ghostPlacements.Clear();
        placements.Clear();
        placementsByTile.Clear();
        colliderToTile.Clear();
        tileMasks = null;
        planBuilt = false;
    }

    private bool TryChooseModel(int tileIndex, int mask, out MountainModelDatabase.RotatedModel chosen)
    {
        chosen = default;
        IReadOnlyList<MountainModelDatabase.RotatedModel> candidates = database.GetModelsForMask(mask);
        float totalWeight = 0f;
        for (int i = 0; i < candidates.Count; i++)
        {
            bool firstOccurrence = true;
            for (int previous = 0; previous < i; previous++)
                if (candidates[previous].Entry == candidates[i].Entry) { firstOccurrence = false; break; }
            if (firstOccurrence) totalWeight += candidates[i].Entry.placementWeight;
        }
        if (totalWeight <= 0f) return false;

        uint variantHash = StableHash(planet.Seed, tileIndex, "variant");
        for (int i = 0; i < candidates.Count; i++)
        {
            bool firstOccurrence = true;
            for (int previous = 0; previous < i; previous++)
                if (candidates[previous].Entry == candidates[i].Entry) { firstOccurrence = false; break; }
            if (firstOccurrence) variantHash = AddStringHash(variantHash, candidates[i].Entry.assetId);
        }
        double target = (variantHash / 4294967296d) * totalWeight;
        MountainModelDatabase.MountainModelEntry selected = null;
        for (int i = 0; i < candidates.Count; i++)
        {
            bool firstOccurrence = true;
            for (int previous = 0; previous < i; previous++)
                if (candidates[previous].Entry == candidates[i].Entry) { firstOccurrence = false; break; }
            if (!firstOccurrence) continue;
            target -= candidates[i].Entry.placementWeight;
            if (target < 0d) { selected = candidates[i].Entry; break; }
        }
        if (selected == null) return false;

        float ridgeAngle = 0f;
        if (planet.data.TryGetValue(tileIndex, out HexTileData tile) &&
            tile.mountainRidgeDirectionXZ.sqrMagnitude > 0.001f)
            ridgeAngle = Mathf.Atan2(tile.mountainRidgeDirectionXZ.y, tile.mountainRidgeDirectionXZ.x);

        float bestScore = float.NegativeInfinity;
        int matchingRotations = 0;
        for (int i = 0; i < candidates.Count; i++)
        {
            if (candidates[i].Entry != selected) continue;
            float yaw = candidates[i].RotationSteps * 60f * Mathf.Deg2Rad;
            float score = Mathf.Cos(2f * (ridgeAngle + yaw));
            if (score > bestScore + 0.0001f)
            {
                bestScore = score;
                matchingRotations = 0;
            }
            if (Mathf.Abs(score - bestScore) <= 0.0001f) matchingRotations++;
        }
        if (matchingRotations == 0) return false;
        int rotationIndex = (int)(StableHash(planet.Seed, tileIndex, selected.assetId) % (uint)matchingRotations);
        for (int i = 0; i < candidates.Count; i++)
        {
            if (candidates[i].Entry != selected) continue;
            float yaw = candidates[i].RotationSteps * 60f * Mathf.Deg2Rad;
            float score = Mathf.Cos(2f * (ridgeAngle + yaw));
            if (Mathf.Abs(score - bestScore) > 0.0001f) continue;
            if (rotationIndex-- == 0) { chosen = candidates[i]; break; }
        }
        return true;
    }

    private int GetDirection(int from, int to)
    {
        Vector3 delta = grid.tileCenters[to] - grid.tileCenters[from];
        if (!terrain.WrapEnabled && Mathf.Abs(delta.x) > grid.MapWidth * 0.5f)
            return -1;
        if (terrain.WrapEnabled)
        {
            float period = grid.MapWidth;
            delta.x -= period * Mathf.Round(delta.x / period);
        }
        delta.y = 0f;
        if (delta.sqrMagnitude < 0.000001f) return -1;
        delta.Normalize();
        int best = -1;
        float bestDot = 0.5f;
        for (int edge = 0; edge < 6; edge++)
        {
            float dot = Vector3.Dot(delta, ClockwiseEdgeNormals[edge]);
            if (dot > bestDot) { bestDot = dot; best = edge; }
        }
        return best;
    }

    private bool HasReciprocalNeighbor(int from, int to, int expectedDirection)
    {
        if (grid.neighbors[from] == null) return false;
        foreach (int candidate in grid.neighbors[from])
            if (candidate == to && GetDirection(from, to) == expectedDirection)
                return true;
        return false;
    }

    private int FindNeighborInDirection(int tileIndex, int direction)
    {
        if (grid.neighbors[tileIndex] == null) return -1;
        foreach (int neighbor in grid.neighbors[tileIndex])
            if (neighbor >= 0 && neighbor < grid.TileCount &&
                GetDirection(tileIndex, neighbor) == direction &&
                placementsContainEligibleNeighbor(neighbor) &&
                (tileMasks[neighbor] & (1 << ((direction + 3) % 6))) != 0)
                return neighbor;
        return -1;
    }

    private bool placementsContainEligibleNeighbor(int tileIndex)
    {
        return planet.data.TryGetValue(tileIndex, out HexTileData tile) &&
               tile.isLand && !tile.isRiver && !tile.isLake &&
               tile.elevationTier == ElevationTier.Mountain;
    }

    private int GetColumnIndex(int tileIndex)
    {
        Vector3 center = grid.tileCenters[tileIndex];
        return Mathf.Clamp(Mathf.FloorToInt((center.x + terrain.MapWidth * 0.5f) / terrain.ColumnWidth), 0, terrain.ChunkColumnCount - 1);
    }

    private void EnsurePickableMeshes(Placement placement)
    {
        var colliders = new List<Collider>();
        foreach (MeshFilter filter in placement.instance.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null) continue;
            MeshCollider meshCollider = filter.GetComponent<MeshCollider>();
            if (meshCollider == null) meshCollider = filter.gameObject.AddComponent<MeshCollider>();
            meshCollider.sharedMesh = filter.sharedMesh;
            colliders.Add(meshCollider);
        }
        placement.colliders = colliders.ToArray();
    }

    private static void ApplyMaterialOverrides(GameObject instance, Material[] overrides)
    {
        if (overrides == null || overrides.Length == 0) return;
        foreach (Renderer renderer in instance.GetComponentsInChildren<Renderer>(true))
        {
            Material[] current = renderer.sharedMaterials;
            for (int i = 0; i < current.Length && i < overrides.Length; i++)
                if (overrides[i] != null) current[i] = overrides[i];
            renderer.sharedMaterials = current;
        }
    }

    private void ApplyMaterialParameters(Placement placement)
    {
        ApplyMaterialParameters(placement, placement.instance);
    }

    private void ApplyMaterialParameters(Placement placement, GameObject target)
    {
        if (target == null || planet == null || !planet.data.TryGetValue(placement.tileIndex, out HexTileData tile)) return;
        float snow = dynamicSnow ? 1f - Mathf.InverseLerp(0.20f, 0.55f, tile.temperature) : 0f;
        float prominence = tile.mountainRangeId >= 0 ? tile.mountainRangeProfile01 : tile.visualRelief01;
        float summitVariation = summitVariationStrength * placement.entry.interiorHeightVariation * prominence;
        Color mountainColor = terrain.GetMountainMaterialColor(tile.biome);
        mountainColor = Color.Lerp(mountainColor, Color.white, snow * 0.25f);
        TileSystem tileSystem = TileSystem.GetForPlanet(planet.planetIndex);
        byte[] fog = tileSystem != null ? tileSystem.GetMergedFogArray() : null;
        float fogVisibility = fog != null && placement.tileIndex < fog.Length ? fog[placement.tileIndex] : 2f;
        foreach (Renderer renderer in target.GetComponentsInChildren<Renderer>(true))
        {
            Material[] materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                Material material = materials[i];
                if (material == null) continue;
                materialProperties.Clear();
                renderer.GetPropertyBlock(materialProperties, i);
                if (material.HasProperty("_MountainTextureContribution"))
                    materialProperties.SetFloat("_MountainTextureContribution", rockTextureContribution);
                if (material.HasProperty("_MountainNormalContribution"))
                    materialProperties.SetFloat("_MountainNormalContribution", normalMapContribution);
                if (material.HasProperty("_MountainBiomeBlend"))
                    materialProperties.SetFloat("_MountainBiomeBlend", biomeMaterialBlending);
                if (material.HasProperty("_MountainSnowAmount"))
                    materialProperties.SetFloat("_MountainSnowAmount", snow);
                if (material.HasProperty("_SnowAmount"))
                    materialProperties.SetFloat("_SnowAmount", snow);
                if (material.HasProperty("_MountainRockColor"))
                    materialProperties.SetColor("_MountainRockColor", mountainColor);
                if (material.HasProperty("_BaseColor"))
                    materialProperties.SetColor("_BaseColor", mountainColor);
                if (material.HasProperty("_Color"))
                    materialProperties.SetColor("_Color", mountainColor);
                if (material.HasProperty("_MountainSummitVariation"))
                    materialProperties.SetFloat("_MountainSummitVariation", summitVariation);
                if (material.HasProperty("_MountainOpenEdgeBurialDepth"))
                    materialProperties.SetFloat("_MountainOpenEdgeBurialDepth", openEdgeBurialDepth);
                if (material.HasProperty("_MountainFogVisibility"))
                    materialProperties.SetFloat("_MountainFogVisibility", fogVisibility);
                if (material.HasProperty("_MountainBiomeIndex"))
                    materialProperties.SetFloat("_MountainBiomeIndex", (int)tile.biome);
                renderer.SetPropertyBlock(materialProperties, i);
            }
        }
    }

    private static uint StableHash(int seed, int tileIndex, string value)
    {
        unchecked
        {
            uint hash = 2166136261;
            hash = (hash ^ (uint)seed) * 16777619;
            hash = (hash ^ (uint)tileIndex) * 16777619;
            if (value != null)
                for (int i = 0; i < value.Length; i++)
                {
                    hash = (hash ^ value[i]) * 16777619;
                }
            return hash;
        }
    }

    private static uint AddStringHash(uint hash, string value)
    {
        unchecked
        {
            if (value != null)
                for (int i = 0; i < value.Length; i++)
                    hash = (hash ^ value[i]) * 16777619;
            return hash;
        }
    }
}
