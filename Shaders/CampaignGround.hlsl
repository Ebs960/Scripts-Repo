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
float _GroundSeed;
float4 _RangeGrid;
float _RangeRadius;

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

void GroundLayer(float slice, float share, float strength, float2 xz, float2 dx, float2 dy,
    float fade, float3 meshN, float3 palette, float3 baseRGB, float3 baseN, float4 baseMask,
    inout float3 rgb, inout float3 normal, inout float4 mask)
{
    [branch] if (share * strength < 0.003) return;
    GroundSample s;
    if (slice < 0)
    {
        rgb = lerp(rgb, baseRGB, share * strength);
        normal = normalize(lerp(normal, baseN, share * strength));
        mask = lerp(mask, baseMask, share * strength);
        return;
    }
    float2 scale = PeriodicTiling(_GroundScales.w);
    s = ReadGround(slice, xz * scale, dx * scale, dy * scale);
    float grain = dot(s.rgb, float3(0.3,0.59,0.11));
    s.rgb = lerp(s.rgb, palette * (0.52 + 1.75 * grain), _GroundOptional.w);
    float weight = saturate(share + (s.mask.b - mask.b) * _GroundMix.z * share * (1.0 - share) * 3.0);
    ApplyGround(s, weight * strength, fade * _GroundMix.w, meshN, rgb, normal, mask);
}

void ContinuousGround(float2 areaUV, float3 pos, float2 dx, float2 dy, int biome, float4 env,
    float fade, float3 meshN, float3 palette, float strength, inout float3 rgb, inout float3 normal, inout float4 mask)
{
    float3 layers = _GroundLayers[biome].xyz;
    float2 cells = rcp(max(_EnvironmentArea.zw, 1e-6));
    float broad = CampaignMacroNoise(areaUV, cells / _GroundScales.x, _GroundSeed);
    float patches = CampaignMacroNoise(areaUV, cells / _GroundScales.y, 34.0 + _GroundSeed);
    float flecks = 0.0;
    [branch] if (fade > 0.1)
        flecks = CampaignMacroNoise(areaUV, cells / _GroundScales.z, 79.0 + _GroundSeed) * fade;
    float soft = max(0.02, _GroundMix.y);
    float secondary = smoothstep(-soft, soft, broad + patches * 0.75 + flecks * 0.25 + env.b * _GroundResponse.z - env.r * 0.22);
    float detail = smoothstep(0.18 - soft, 0.18 + soft, patches * 0.52 + flecks * 0.7 + env.b * 0.29) * fade;
    if (env.g > 0.18 && _GroundOptional.x >= 0)
    {
        layers.z = _GroundOptional.x;
        detail = smoothstep(0.18, 0.84, env.g) * (0.82 + patches * 0.3);
    }
    else if (env.a > 0.4 && _GroundOptional.y >= 0)
    {
        layers.z = _GroundOptional.y;
        detail = smoothstep(0.4, 0.95, env.a) * _GroundResponse.w;
    }
    float3 baseRGB = rgb, baseN = normal;
    float4 baseMask = mask;
    if (layers.x >= 0)
        GroundLayer(layers.x, 1, strength, pos.xz, dx, dy, fade, meshN, palette, baseRGB, baseN, baseMask, rgb, normal, mask);
    if (layers.y >= 0 || layers.x >= 0)
        GroundLayer(layers.y, secondary, strength, pos.xz, dx, dy, fade, meshN, palette, baseRGB, baseN, baseMask, rgb, normal, mask);
    if (layers.z >= 0 || layers.x >= 0)
        GroundLayer(layers.z, detail, strength, pos.xz, dx, dy, fade, meshN, palette, baseRGB, baseN, baseMask, rgb, normal, mask);
}

void RockFace(float3 pos, float3 dx, float3 dy, float3 meshN, float3 weights, float amount,
    float fade, inout float3 rgb, inout float3 normal, inout float4 mask)
{
    float3 scale = PeriodicTiling(_ReliefMix.x).xyy;
    pos *= scale;
    dx *= scale;
    dy *= scale;
    float slice = _GroundOptional.z;
    GroundSample x = ReadGround(slice, pos.zy, dx.zy, dy.zy);
    GroundSample y = ReadGround(slice, pos.xz, dx.xz, dy.xz);
    GroundSample z = ReadGround(slice, pos.xy, dx.xy, dy.xy);
    GroundSample s;
    s.rgb = (x.rgb * weights.x + y.rgb * weights.y + z.rgb * weights.z) * lerp(1.0, _LedgeColor.rgb * 2.0, 0.35);
    s.mask = x.mask * weights.x + y.mask * weights.y + z.mask * weights.z;
    s.bump = x.bump.yzx * weights.x + y.bump * weights.y + z.bump.xzy * weights.z;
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
    float submerged = max(0.002, _ShoreMix.y * _LandBankWidth);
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
