#ifndef CAMPAIGN_SCENE_LIGHT_INCLUDED
#define CAMPAIGN_SCENE_LIGHT_INCLUDED

// The scene's own sun, sky and camera exposure, read exactly as HDRP/Lit reads them. Land, plants, units and
// cities therefore always share one light. Include after HDRP's Lighting.hlsl and Lit.hlsl.

// Sky light arriving at a surface, already exposed. White ground under it shows this color.
float3 SceneSky(float3 normalWS)
{
    return max(0.0, EvaluateAmbientProbe(normalWS)) * _IndirectDiffuseLightingMultiplier * GetCurrentExposureMultiplier();
}

int SceneSunIndex()
{
    return _DirectionalShadowIndex >= 0 ? _DirectionalShadowIndex : 0;
}

float3 SceneSunDirection()
{
    return _DirectionalLightCount > 0 ? -_DirectionalLightDatas[SceneSunIndex()].forward : float3(0.0, 1.0, 0.0);
}

// Color of a white surface that faces the sun, already exposed.
float3 SceneSunColor()
{
    if (_DirectionalLightCount == 0) return 0.0;
    DirectionalLightData sun = _DirectionalLightDatas[SceneSunIndex()];
    return sun.color * sun.diffuseDimmer * INV_PI * GetCurrentExposureMultiplier();
}

float SceneSunShadow(float4 positionCS, float3 positionRWS, float3 normalWS, float strength)
{
    if (strength <= 0.0001 || _DirectionalShadowIndex < 0) return 1.0;
    DirectionalLightData sun = _DirectionalLightDatas[_DirectionalShadowIndex];
    HDShadowContext shadowContext = InitShadowContext();
    float shadow = GetDirectionalShadowAttenuation(shadowContext, positionCS.xy, positionRWS, normalWS, sun.shadowIndex, -sun.forward);
    return lerp(1.0, shadow, saturate(strength));
}

#endif
