// All control fields share one period with the wrapped hex grid. Use the substrate
// sampler for the three arrays to stay under the DX11 sampler limit.
TEXTURE2D_ARRAY(_GroundAlbedo);
TEXTURE2D_ARRAY(_GroundNormal);
TEXTURE2D_ARRAY(_GroundMask);
TEXTURE2D(_EnvironmentMap);
TEXTURE2D(_ShoreKinds);
TEXTURE2D(_MovementEdges);
float4 _EnvironmentArea, _GroundScales, _GroundMix, _GroundResponse, _GroundOptional;
float4 _ShoreMix, _PeakMix, _ReliefMix, _Haze, _HazeColor, _LedgeColor;
float4 _GroundLayers[64];
float4 _ShorePalette[7], _ShoreSlices[7];
float _GroundSeed, _CloudShade;
float4 _GroundFinish; // x=crevice darkening, y=hide texture repeats
float4 _RangeGrid;
float _RangeRadius;

// Each patch of ground reads another part of its texture, so the repeats never line up into a grid.
static float2 ScatterA = 0, ScatterB = 0;
static float ScatterMix = 0;

void ScatterGround(float2 mapUV, float2 mapSize)
{
    if (_GroundFinish.y < 0.5) return;
    float2 cells = mapSize / max(0.01, _GroundScales.w * 5.0);
    float level = (CampaignMacroNoise(mapUV, cells, 211.0 + _GroundSeed) + 0.5) * 8.0;
    float i = floor(level);
    ScatterA = float2(CampaignHash21(float2(i, 3.7)), CampaignHash21(float2(i, 9.1)));
    ScatterB = float2(CampaignHash21(float2(i + 1.0, 3.7)), CampaignHash21(float2(i + 1.0, 9.1)));
    // A narrow blend: a wide one would average the two samples into a smear.
    ScatterMix = smoothstep(0.42, 0.58, level - i);
}

float4 SampleGround(TEXTURE2D_ARRAY_PARAM(tex, samp), float2 st, float slice, float2 dx, float2 dy)
{
    float4 color = 0;
    [branch] if (ScatterMix < 1.0) color = SAMPLE_TEXTURE2D_ARRAY_GRAD(tex, samp, st + ScatterA, slice, dx, dy);
    [branch] if (ScatterMix > 0.0) color = lerp(color, SAMPLE_TEXTURE2D_ARRAY_GRAD(tex, samp, st + ScatterB, slice, dx, dy), ScatterMix);
    return color;
}

// The same ground without its fine grain. Comparing against it finds small crevices and skips broad hollows.
float4 SampleGroundSoft(TEXTURE2D_ARRAY_PARAM(tex, samp), float2 st, float slice)
{
    return lerp(SAMPLE_TEXTURE2D_ARRAY_LOD(tex, samp, st + ScatterA, slice, 7),
        SAMPLE_TEXTURE2D_ARRAY_LOD(tex, samp, st + ScatterB, slice, 7), ScatterMix);
}

struct GroundSample
{
    float3 rgb;
    float3 bump;
    float4 mask;
};

GroundSample ReadGround(float slice, float2 uv, float2 dx, float2 dy)
{
    GroundSample s;
    s.rgb = SAMPLE_TEXTURE2D_ARRAY_GRAD(_GroundAlbedo, sampler_BiomeAlbedoArray, uv, slice, dx, dy).rgb;
    s.mask = SAMPLE_TEXTURE2D_ARRAY_GRAD(_GroundMask, sampler_BiomeAlbedoArray, uv, slice, dx, dy);
    float2 xy = SAMPLE_TEXTURE2D_ARRAY_GRAD(_GroundNormal, sampler_BiomeAlbedoArray, uv, slice, dx, dy).rg * 2.0 - 1.0;
    s.bump = float3(xy.x, 0, xy.y);
    return s;
}

void ApplyGround(GroundSample s, float weight, float strength, float3 meshN,
    inout float3 rgb, inout float3 normal, inout float4 mask)
{
    rgb = lerp(rgb, s.rgb, weight);
    float3 tangentDetail = s.bump - meshN * dot(meshN, s.bump);
    normal = normalize(lerp(normal, normalize(meshN + tangentDetail * strength), weight));
    mask = lerp(mask, s.mask, weight);
}

float2 PeriodicTiling(float size)
{
    float f = rcp(max(size, 0.001));
    return float2(max(1, round(f / max(1e-6, _EnvironmentArea.z))) * _EnvironmentArea.z, f);
}

void ContinuousGround(float2 areaUV, float3 pos, float2 dx, float2 dy, int4 ids, float4 weights, float4 env,
    float fade, float3 meshN, float3 palette, float strength, inout float3 rgb, inout float3 normal, inout float4 mask, inout float height)
{
    float2 cells = rcp(max(_EnvironmentArea.zw, 1e-6));
    float broad = CampaignMacroNoise(areaUV, cells / _GroundScales.x, _GroundSeed);
    float patches = CampaignMacroNoise(areaUV, cells / _GroundScales.y, 34.0 + _GroundSeed);
    float flecks = 0.0;
    [branch] if (fade > 0.1)
        flecks = CampaignMacroNoise(areaUV, cells / _GroundScales.z, 79.0 + _GroundSeed) * fade;
    float soft = max(0.02, _GroundMix.y);
    float secondary = smoothstep(-soft, soft, broad + patches * 0.75 + flecks * 0.25 + env.b * _GroundResponse.z - env.r * 0.22);
    float detail = smoothstep(0.18 - soft, 0.18 + soft, patches * 0.52 + flecks * 0.7 + env.b * 0.29) * fade;
    // Accumulate shared slices before sampling. Slot nine is the biome substrate.
    float shares[10];
    [unroll] for (int i = 0; i < 10; ++i) shares[i] = 0;
    float forest = _GroundOptional.x >= 0 ? smoothstep(0.10, 0.84, env.g) : 0;
    float rock = _GroundOptional.y >= 0 ? saturate(smoothstep(0.35, 0.95, env.a) * _GroundResponse.w) * (1 - forest) : 0;
    float3 split = float3((1-secondary)*(1-detail), secondary*(1-detail), detail) * (1-forest-rock);
    [unroll] for (int j = 0; j < 4; ++j)
    {
        int3 layers = (int3)_GroundLayers[ids[j]].xyz;
        [unroll] for (int k = 0; k < 3; ++k)
            shares[layers[k] < 0 ? 9 : layers[k]] += weights[j] * split[k];
    }
    shares[max(0, (int)_GroundOptional.x)] += forest;
    shares[max(0, (int)_GroundOptional.y)] += rock;
    // Keep the strongest layers and return discarded weight to the substrate.
    int limit = fade > 0.75 ? 3 : 2;
    [unroll] for (int rank = 0; rank < 3; rank++)
    {
        if (rank >= limit) continue;
        float best = 0;
        int index = -1;
        [unroll] for (int candidate = 0; candidate < 9; candidate++)
            if (shares[candidate] > best) { best = shares[candidate]; index = candidate; }
        if (index >= 0)
        {
            float fraction = rank == 2 ? smoothstep(0.75, 0.96, fade) : 1;
            shares[9] += best * (1.0 - fraction);
            shares[index] = -best * fraction;
        }
    }
    [unroll] for (int slot = 0; slot < 9; slot++)
    {
        if (shares[slot] < 0) { shares[slot] = -shares[slot]; }
        else { shares[9] += shares[slot]; shares[slot] = 0; }
    }
    float2 scale = PeriodicTiling(_GroundScales.w);
    float total = shares[9];
    float3 colorSum = rgb * total, normalSum = normal * total;
    float4 maskSum = mask * total;
    float heightSum = height * total;
    [loop] for (int layer = 0; layer < 9; ++layer)
    {
        [branch] if (shares[layer] < 0.002) continue;
        GroundSample s;
        float2 st = pos.xz * scale;
        s.rgb = SampleGround(TEXTURE2D_ARRAY_ARGS(_GroundAlbedo, sampler_BiomeAlbedoArray), st, layer, dx * scale, dy * scale).rgb;
        s.mask = mask;
        s.bump = 0;
        float layerHeight = 0;
        [branch] if (fade > 0.32)
        {
            float4 own = SampleGround(TEXTURE2D_ARRAY_ARGS(_GroundMask, sampler_BiomeAlbedoArray), st, layer, dx * scale, dy * scale);
            float share = smoothstep(0.32, 0.54, fade);
            s.mask = lerp(mask, own, share);
            layerHeight = (own.b - SampleGroundSoft(TEXTURE2D_ARRAY_ARGS(_GroundMask, sampler_BiomeAlbedoArray), st, layer).b) * share;
        }
        [branch] if (fade > 0.08)
        {
            float2 xy = SampleGround(TEXTURE2D_ARRAY_ARGS(_GroundNormal, sampler_BiomeAlbedoArray), st, layer, dx * scale, dy * scale).rg * 2 - 1;
            s.bump = float3(xy.x,0,xy.y) * smoothstep(0.08,0.2,fade);
        }
        float grain = dot(s.rgb, float3(0.3,0.59,0.11));
        float w = shares[layer] * exp2(clamp((s.mask.b - mask.b) * _GroundMix.z * 3, -4, 4));
        colorSum += w * lerp(s.rgb, palette * (0.52 + 1.75 * grain), _GroundOptional.w);
        float3 bump = s.bump - meshN * dot(meshN, s.bump);
        normalSum += w * normalize(meshN + bump * fade * _GroundMix.w);
        maskSum += w * s.mask;
        heightSum += w * layerHeight;
        total += w;
    }
    float inv = rcp(max(total, 1e-5));
    rgb = lerp(rgb, colorSum * inv, strength);
    normal = normalize(lerp(normal, normalSum * inv, strength));
    mask = lerp(mask, maskSum * inv, strength);
    height = lerp(height, heightSum * inv, strength);
}

void RockFace(float3 pos, float3 dx, float3 dy, float3 meshN, float3 weights, float amount,
    float fade, inout float3 rgb, inout float3 normal, inout float4 mask)
{
    float strata = sin(pos.y * 8 + 0.6 * sin(pos.z * 2 + pos.y) + 0.35 * sin(pos.x * _EnvironmentArea.z * 6.283185 * 31));
    float3 scale = PeriodicTiling(_ReliefMix.x).xyy;
    pos *= scale;
    dx *= scale;
    dy *= scale;
    float slice = _GroundOptional.z;
    GroundSample x = (GroundSample)0, y = (GroundSample)0, z = (GroundSample)0;
    [branch] if (weights.x > 0.005) x = ReadGround(slice, pos.zy, dx.zy, dy.zy);
    [branch] if (weights.y > 0.005) y = ReadGround(slice, pos.xz, dx.xz, dy.xz);
    [branch] if (weights.z > 0.005) z = ReadGround(slice, pos.xy, dx.xy, dy.xy);
    GroundSample s;
    s.rgb = (x.rgb * weights.x + y.rgb * weights.y + z.rgb * weights.z) * lerp(1.0, _LedgeColor.rgb * 2.0, 0.35);
    s.mask = x.mask * weights.x + y.mask * weights.y + z.mask * weights.z;
    s.bump = x.bump.yzx * weights.x + y.bump * weights.y + z.bump.xzy * weights.z;
    s.rgb *= 1 + strata * 0.065;
    ApplyGround(s, amount, fade, meshN, rgb, normal, mask);
}

void PaintBank(float2 uv, float distanceToBank, float3 pos, float2 dx, float2 dy,
    float3 meshN, float fade, inout float3 rgb, inout float3 normal, inout float4 mask)
{
    int kind = clamp((int)round(SAMPLE_TEXTURE2D_LOD(_ShoreKinds, sampler_BiomeIndexMap, uv, 0).r * 255.0), 0, 6);
    float4 shore = _ShorePalette[kind];
    float2 cells = rcp(_LandBankArea.zw * max(0.01, _ShoreMix.w));
    float drift = CampaignMacroNoise(uv, cells, 19.0);
    float grain = CampaignMacroNoise(uv, cells * 7.0, 37.0);
    float width = _LandBankWidth * shore.a * max(0.42, 1 + _ShoreMix.x * (drift + grain * 0.5));
    if (width < 0.001) return;
    float submerged = max(0.08, _ShoreMix.y * _LandBankWidth);
    float wet = 1.0 - smoothstep(0.0, width * 0.65, distanceToBank);
    float amount = smoothstep(-submerged, -submerged * 0.35, distanceToBank)
                 * (1.0 - smoothstep(width * 0.53, width, distanceToBank)) * _LandBankStrength;
    float slice = _ShoreSlices[kind].x;
    [branch] if (slice >= 0.0 && amount > 0.001)
    {
        float2 scale = PeriodicTiling(_GroundScales.w);
        GroundSample s = ReadGround(slice, pos.xz * scale, dx * scale, dy * scale);
        if (kind == 1 && _GroundOptional.y >= 0.0)
        {
            GroundSample gravel = ReadGround(_GroundOptional.y, pos.xz * scale, dx * scale, dy * scale);
            float m = smoothstep(0.0, 0.42, grain + drift * 0.3) * 0.55;
            s.rgb = lerp(s.rgb, gravel.rgb, m);
            s.mask = lerp(s.mask, gravel.mask, m);
            s.bump = lerp(s.bump, gravel.bump, m);
        }
        s.rgb *= shore.rgb;
        if (kind != 6) s.rgb *= 1 - wet * _ShoreMix.z;
        s.mask.a = lerp(s.mask.a, 0.37, wet * 0.55);
        ApplyGround(s, amount, fade * _GroundMix.w, meshN, rgb, normal, mask);
    }
    else if (amount > 0.001)
    {
        float3 sand = _LandBankColor.rgb;
        if (_LandBankSand.x >= 0 && _LandBankSand.x < _TotalSlices)
        {
            float2 scale = PeriodicTiling(rcp(max(_LandBankSand.y, 0.001)));
            sand = SAMPLE_TEXTURE2D_ARRAY_GRAD(_BiomeAlbedoArray, sampler_BiomeAlbedoArray,
                pos.xz * scale, _LandBankSand.x, dx * scale, dy * scale).rgb;
        }
        rgb = lerp(rgb, (kind == 6 ? _LedgeColor.rgb : sand * shore.rgb) * (1 - wet * _ShoreMix.z), amount);
    }
}
