using UnityEngine;

public partial class HexMapChunkManager
{
    EnvironmentControlMap _environment;
    internal EnvironmentControlMap EnvironmentMap => _environment;

    void BuildEnvironment()
    {
        ReleaseEnvironment();
        if (!UsesCampaignTerrainStyle || grid == null || !grid.IsBuilt) return;
        _environment = new EnvironmentControlMap(grid, _activeStyle.environmentTexelsPerHex, enableWrap, EvaluateEnvironment);
        _environment.Build();
        ResourceManager.OnManagedTileResourceChanged += OnGroundResourceChanged;
    }

    void ReleaseEnvironment()
    {
        ResourceManager.OnManagedTileResourceChanged -= OnGroundResourceChanged;
        _environment?.Dispose();
        _environment = null;
    }

    void OnGroundResourceChanged(int tile, ResourceData oldData, ResourceData newData, int planet)
    {
        if (planetGenerator != null && planet == planetGenerator.planetIndex) RefreshEnvironment(tile);
    }

    internal void RefreshEnvironment(int tile, bool includeSlopes = false)
    {
        if (_environment == null || tile < 0 || tile >= grid.TileCount) return;
        _environment.UpdateTile(tile, true);
        if (includeSlopes)
            foreach (int n in grid.neighbors[tile]) _environment.UpdateTile(n, true);
    }

    Vector4 EvaluateEnvironment(int index)
    {
        if (!TryGetTile(index, out var t)) return default;
        if (!t.isLand || t.isLake) return new Vector4(1f, 0f, 0f, 0f);
        bool wood = vegetationDatabase != null && vegetationDatabase.IsWoodResource(t.resource);
        float steepness = 0, moisture = t.moisture, stone = t.isMountain ? 1f : t.isHill ? 0.13f : 0f;
        foreach (int n in grid.neighbors[index])
        {
            if (!TryGetTile(n, out var other)) continue;
            if (other.IsWaterTile) moisture += 0.07f;
            if (other.isMountain) stone += 0.12f;
            if (other.isLand) steepness = Mathf.Max(steepness, Mathf.Abs(t.elevation - other.elevation));
        }
        if (t.isRiver || t.biome == Biome.Swamp) moisture = Mathf.Max(moisture, 0.88f);
        if (t.cliffEdgeMask != 0) stone = Mathf.Max(stone, 0.74f);
        stone += 0.26f * steepness / (steepness + 2f);
        float earth = (1f - Mathf.Clamp01(moisture)) * 0.42f + t.temperature * 0.10f;
        if (t.improvement != null || t.district != null) earth += 0.43f;
        if (t.resource != null && !wood) earth += 0.19f;
        float cover = wood ? 0.84f + 0.16f * ForestDistribution.UnitValue(planetGenerator.seed, index, 67) : 0f;
        return new Vector4(moisture, cover, earth, stone);
    }

    /// <summary>
    /// How deep the water of a swamp stands in the middle of it. Below zero the ground is dry. The same sum as
    /// SwampDepth in BiomeTerrainHDRP.shader, where the pools are painted.
    /// </summary>
    internal float SwampDepth(float x, float z)
    {
        float radius = VegetationHexRadius;
        if (radius <= 0f || mapWidth <= 0f || mapHeight <= 0f) return -1f;
        float across = mapWidth / radius, along = mapHeight / radius;
        float u = x / mapWidth + 0.5f, v = z / mapHeight + 0.5f;
        float Noise(float atU, float atV, float cells, float seed)
        {
            float period = Mathf.Max(1f, Mathf.Round(across * cells)), px = atU * period, py = atV * Mathf.Max(along * cells, 1f) + seed;
            return 0.65f * WrappedNoise(px, py, period) + 0.35f * WrappedNoise(px * 3f, py * 3f, period * 3f) - 0.5f;
        }
        float bendU = 0.48f * Noise(u, v, 1.7f, 71f) + 0.144f * Noise(u, v, 6.1f, 19f), bendV = 0.48f * Noise(u, v, 1.7f, 113f) + 0.144f * Noise(u, v, 6.1f, 47f);
        u += bendU / across;
        v += bendV / along;
        return 0.04f - Noise(u, v, 1.05f, 11f) - 0.34f * Noise(u, v, 3.3f, 29f);
    }

    // CampaignWrappedValueNoise and CampaignHash21 of the shader
    static float WrappedNoise(float x, float y, float period)
    {
        float ix = Mathf.Floor(x), iy = Mathf.Floor(y), fx = x - ix, fy = y - iy;
        fx *= fx * (3f - 2f * fx);
        fy *= fy * (3f - 2f * fy);
        float x0 = ix - period * Mathf.Floor(ix / period), x1 = x0 + 1f >= period ? 0f : x0 + 1f;
        return Mathf.Lerp(Mathf.Lerp(NoiseHash(x0, iy), NoiseHash(x1, iy), fx), Mathf.Lerp(NoiseHash(x0, iy + 1f), NoiseHash(x1, iy + 1f), fx), fy);
    }

    static float NoiseHash(float x, float y)
    {
        x *= 0.1031f; x -= Mathf.Floor(x);
        y *= 0.1030f; y -= Mathf.Floor(y);
        float add = x * (y + 33.33f) + y * (x + 33.33f);
        x += add; y += add;
        float h = (x + y) * x;
        return h - Mathf.Floor(h);
    }

    void BindGround(Material material, CampaignTerrainStyleProfile p)
    {
        if (grid != null && grid.IsBuilt)
        {
            var lattice = grid.GetLookupData();
            material.SetVector("_HexLattice", new Vector4(lattice.offsetX, lattice.offsetZ, lattice.s, grid.Width));
        }
        if (_environment == null) return;
        material.SetTexture("_EnvironmentMap", _environment.Texture);
        material.SetVector("_EnvironmentArea", _environment.Area);
        bool ready = p.HasGroundMaterialArrays;
        int available = ready ? p.groundAvailableMask & ((1 << Mathf.Min(9, p.groundAlbedoArray.depth)) - 1) : 0;
        if (ready)
        {
            material.SetTexture("_GroundAlbedo", p.groundAlbedoArray);
            material.SetTexture("_GroundNormal", p.groundNormalArray);
            material.SetTexture("_GroundMask", p.groundMaskArray);
        }
        int Slice(CampaignGroundMaterial value) => (int)value >= 0 && (int)value <= 8 &&
            (available & (1 << (int)value)) != 0 ? (int)value : -1;
        var layers = new Vector4[64];
        for (int i = 0; i < layers.Length; i++) layers[i] = new Vector4(-1, -1, -1, 0);
        foreach (var entry in biomeIndexLookup)
        {
            if ((uint)entry.Value >= layers.Length) continue;
            var layer = p.ResolveGroundMaterials(entry.Key);
            layers[entry.Value] = new Vector4(Slice(layer.primary), Slice(layer.secondary), Slice(layer.detail), 0);
        }
        material.SetVectorArray("_GroundLayers", layers);
        var shore = new Vector4[7];
        var shoreIds = new Vector4[7];
        for (int i = 0; i < shore.Length; i++)
        {
            var s = p.ResolveShoreMaterial((CampaignShoreEnvironment)i);
            shore[i] = new Vector4(s.tint.r, s.tint.g, s.tint.b, s.widthMultiplier);
            shoreIds[i].x = Slice(s.material);
        }
        material.SetVectorArray("_ShorePalette", shore);
        material.SetVectorArray("_ShoreSlices", shoreIds);
        float hex = _hexRadius * 1.7320508f;
        // Blend patterns follow the tiles; texture repeats keep the world density they were authored at.
        float textureHex = hex / Mathf.Max(0.0001f, GameManager.MapPhysicalScale);
        material.SetVector("_GroundScales", new Vector4(p.groundLargeScaleHexes * hex,
            p.groundMediumScaleHexes * hex, p.groundSmallScaleHexes * hex, p.groundTextureSizeHexes * textureHex));
        material.SetVector("_GroundMix", new Vector4(p.groundVariantMode == CampaignSurfaceVariantMode.ContinuousBlend &&
            available != 0 ? p.groundBlendStrength : 0, p.groundTransitionSoftness, p.groundHeightBlendContrast, p.groundNormalStrength));
        material.SetVector("_GroundFinish", new Vector4(p.groundCreviceDarkening, p.hideGroundRepeats ? 1f : 0f, 0f, 0f));
        material.SetVector("_GroundResponse", new Vector4(p.forestFloorDarkening, p.moistureDarkening, p.exposedEarthStrength, p.rockExposureStrength));
        material.SetVector("_GroundOptional", new Vector4(Slice(CampaignGroundMaterial.ForestFloor), Slice(CampaignGroundMaterial.Gravel),
            Slice(CampaignGroundMaterial.CliffRock), p.groundMaterialColorInfluence));
        material.SetVector("_ShoreMix", new Vector4(p.shorelineWidthVariation, p.shorelineUnderwaterExtent, p.shorelineWetDarkening, hex));
        material.SetVector("_ReliefMix", new Vector4(p.cliffTextureSizeHexes * textureHex, p.cliffBaseOcclusion, p.reliefShadingStrength, p.vegetationContactStrength));
        material.SetVector("_PeakMix", new Vector4(p.mountainFoundationFraction, p.mountainElevationRockExposure,
            p.dynamicMountainSnow ? p.mountainSnowLine : 2f, p.mountainSnowSoftness));
        var haze = new Vector4(p.atmosphereStartHexes * hex, p.atmosphereEndHexes * hex,
            p.atmosphereStrength, p.distantDesaturation);
        material.SetVector("_Haze", haze);
        material.SetColor("_HazeColor", p.atmosphereColor);
        // Plants and water fade with the ground they stand on.
        Shader.SetGlobalVector("_LandHaze", haze);
        Shader.SetGlobalVector("_LandHazeColor", p.atmosphereColor.linear);
        material.SetColor("_LedgeColor", p.gameplayCliffColor);
        material.SetFloat("_CloudShade", p.cloudShade);
        material.SetFloat("_GroundSeed", (planetGenerator.seed & 65535) * 0.0137f);
    }
}
