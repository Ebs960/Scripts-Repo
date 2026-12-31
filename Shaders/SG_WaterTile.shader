Shader "Custom/SG_WaterTile"
{
    // One surface for every sea, lake and river. Appearance depends on the distance to the nearest shore
    // in hex radii, so all water bodies share one palette and blend where they meet. Coastal water keeps
    // the look of a river; only open ocean turns darker and more opaque.
    Properties
    {
        [Header(Water Color)]
        _ShallowColor ("Shallow Color", Color) = (0.21, 0.57, 0.63, 1)
        _DeepColor ("Deep Color", Color) = (0.06, 0.31, 0.48, 1)
        _DepthFalloff ("Depth Falloff (per hex radius)", Range(0.2, 6)) = 2.6
        _ShallowAlpha ("Shallow Alpha", Range(0, 1)) = 0.72
        _DeepAlpha ("Deep Alpha", Range(0, 1)) = 0.95
        _CoastalDepth ("Coastal Depth Limit", Range(0, 1)) = 0.5
        _OceanColor ("Open Ocean Color", Color) = (0.025, 0.15, 0.29, 1)
        _OceanAlpha ("Open Ocean Alpha", Range(0, 1)) = 0.99
        _ColorVariation ("Large Scale Color Variation", Range(0, 0.4)) = 0.12

        [Header(Lighting)]
        _FresnelPower ("Fresnel Power", Range(0.5, 10)) = 4.0
        _ReflectionTint ("Sky Reflection Tint", Color) = (0.55, 0.74, 0.86, 1)
        _ReflectionStrength ("Reflection Strength", Range(0, 1)) = 0.35
        _RippleShading ("Ripple Shading", Range(0, 1)) = 0.55
        _Smoothness ("Smoothness", Range(0, 1)) = 0.9
        _SunGlint ("Sun Glint", Range(0, 1)) = 0.05
        _SunDirection ("Sun Direction", Vector) = (0.35, 0.8, 0.25, 0)
        _SunSpecularColor ("Sun Specular Color", Color) = (1, 0.94, 0.78, 1)

        [Header(Shoreline)]
        _ShoreColor ("Foam Color", Color) = (0.86, 0.95, 0.95, 1)
        _ShoreWidth ("Foam Width (hex radii)", Range(0.01, 0.5)) = 0.11
        _ShoreStrength ("Foam Strength", Range(0, 1)) = 0.55
        _SwellStrength ("Shore Waves", Range(0, 1)) = 0.6
        _SurfStrength ("Surf Against Cliffs", Range(0, 1)) = 0.85
        _SprayHeight ("Cliff Spray Height (world units)", Range(0, 4)) = 1.5
        _Caustics ("Light On The Shallow Bed", Range(0, 1)) = 0.35
        [Toggle] _DebugWaterDepth ("Debug Shore Distance", Float) = 0

        [Header(Ripples)]
        _NormalMapA ("Ripple Normal Map", 2D) = "bump" {}
        _NormalStrength ("Ripple Strength", Range(0, 2)) = 0.55
        _RippleScale ("Ripple Size (world units)", Range(1, 60)) = 9
        _ScrollSpeedA ("Drift A (world units per second)", Vector) = (0.30, 0.18, 0, 0)
        _ScrollSpeedB ("Drift B (world units per second)", Vector) = (-0.20, 0.27, 0, 0)
        _FlowSpeed ("River Flow (world units per second)", Range(0, 6)) = 1.6
        _WaveAmplitude ("Vertex Wave Amplitude", Range(0, 0.1)) = 0.0
        _WaveFrequency ("Vertex Wave Frequency", Range(0.5, 10)) = 2.0
        [HideInInspector] _LocalWaterOrigin ("Local Water Origin (w enables)", Vector) = (0, 0, 0, 0)

        [Header(Freeze)]
        _FreezeProgress ("Freeze Progress", Range(0, 1)) = 0
        _FreezeOpaqueThreshold ("Freeze Opaque Threshold", Range(0.5, 1)) = 0.9
        _IceAlbedoArray ("Ice Albedo Array", 2DArray) = "" {}
        _IceNormalArray ("Ice Normal Array", 2DArray) = "" {}
        _IceSliceCount ("Ice Slice Count", Float) = 0
        _LakeIceTint ("Lake Ice Tint", Color) = (1, 1, 1, 1)
        _RiverIceTint ("River Ice Tint", Color) = (1, 1, 1, 1)
        _LakeIceTiling ("Lake Ice Tiling", Float) = 8
        _RiverIceTiling ("River Ice Tiling", Float) = 12
        _IceNormalStrength ("Ice Normal Strength", Range(0, 3)) = 1

        // Bound per renderer by HexMapChunkManager.
        [HideInInspector] _ShoreDistanceTex ("Shore Distance", 2D) = "black" {}
        [HideInInspector] _OpenOceanTex ("Open Ocean", 2D) = "black" {}
        [HideInInspector] _SeaCliffTex ("Sea Cliffs", 2D) = "black" {}
        [HideInInspector] _ShoreDistanceArea ("Shore Area (left, bottom, 1/width, 1/height)", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "HDRenderPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent-40"
        }

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            // Continuous inland-water mesh can have mixed winding from marching squares.
            // Cull Off ensures the surface renders even when triangle winding flips.
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

            // Same sun, sky, exposure and shadows as the land, plants, units and cities.
            #define SHADERPASS SHADERPASS_FORWARD
            #define SHADEROPTIONS_SHADOW_ALGORITHM SHADOW_ALGORITHM_CLASSIC
            #define PUNCTUAL_SHADOW_MEDIUM
            #define DIRECTIONAL_SHADOW_MEDIUM
            #define AREA_SHADOW_MEDIUM
            #include "Packages/com.unity.render-pipelines.high-definition-config/Runtime/ShaderConfig.cs.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Material.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Lighting/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Lighting/LightLoop/LightLoopDef.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Lit/Lit.hlsl"
            #include "SceneLight.hlsl"

            struct Attributes
            {
                float3 positionOS : POSITION;
                // x: target freeze, y: current freeze, z: ice variant, w: distance to shore in hex radii.
                float4 freezeData : TEXCOORD1;
                // x: how far a river mouth has dissolved into the sea. Meshes without it read zero.
                float2 mouthFade : TEXCOORD2;
                // a: water type, 0 spray at a sea cliff, 1/3 ocean, 2/3 lake, 1 river. rg: river flow direction. rgb: lava color.
                float4 color : COLOR;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float4 vertexColor : TEXCOORD2;
                float4 freezeData : TEXCOORD3;
                float mouthFade : TEXCOORD4;
            };

            TEXTURE2D(_NormalMapA);
            SAMPLER(sampler_NormalMapA);
            TEXTURE2D(_ShoreDistanceTex);
            SAMPLER(sampler_ShoreDistanceTex);
            TEXTURE2D(_OpenOceanTex);
            SAMPLER(sampler_OpenOceanTex);
            TEXTURE2D(_SeaCliffTex);
            TEXTURE2D_ARRAY(_IceAlbedoArray);
            SAMPLER(sampler_IceAlbedoArray);
            TEXTURE2D_ARRAY(_IceNormalArray);
            SAMPLER(sampler_IceNormalArray);

            float4 _ShallowColor;
            float4 _DeepColor;
            float _DepthFalloff;
            float _ShallowAlpha;
            float _DeepAlpha;
            float _CoastalDepth;
            float4 _OceanColor;
            float _OceanAlpha;
            float _ColorVariation;
            float _FresnelPower;
            float4 _ReflectionTint;
            float _ReflectionStrength;
            float _RippleShading;
            float _Smoothness;
            float _SunGlint;
            float4 _SunDirection;
            float4 _SunSpecularColor;
            float4 _ShoreColor;
            float _ShoreWidth;
            float _ShoreStrength;
            float _DebugWaterDepth;
            float _SwellStrength;
            float _SurfStrength;
            float _SprayHeight;
            float _Caustics;
            float _NormalStrength;
            float _RippleScale;
            float4 _ScrollSpeedA;
            float4 _ScrollSpeedB;
            float _FlowSpeed;
            float _WaveAmplitude;
            float _WaveFrequency;
            float4 _LocalWaterOrigin;
            float _FreezeProgress;
            float _FreezeOpaqueThreshold;
            float _IceSliceCount;
            float4 _LakeIceTint;
            float4 _RiverIceTint;
            float _LakeIceTiling;
            float _RiverIceTiling;
            float _IceNormalStrength;
            float4 _ShoreDistanceArea;
            float4 _LandHaze;
            float4 _LandHazeColor;
            float _VegShadowStrength; // shared shadow strength of the campaign map

            // Camera-relative positions would make every pattern slide along with the camera.
            // Tactical boards are offset far from the campaign, so they subtract a local origin.
            float3 WaterPatternPosition(float3 positionRWS)
            {
                float3 origin = _LocalWaterOrigin.w > 0.5 ? _LocalWaterOrigin.xyz : float3(0.0, 0.0, 0.0);
                return GetAbsolutePositionWS(positionRWS) - origin;
            }

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ValueNoise(float2 p)
            {
                float2 cell = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash21(cell), Hash21(cell + float2(1, 0)), f.x),
                            lerp(Hash21(cell + float2(0, 1)), Hash21(cell + float2(1, 1)), f.x), f.y);
            }

            // Swells against a sea cliff, 0 to 1: a wave strikes at 0 and the next one rolls in until 1. Neighboring
            // stretches are struck at different moments, and some waves are larger than others.
            float SurfBeat(float2 position, out float size)
            {
                float time = _Time.y * 0.16 + ValueNoise(position * 0.06) * 1.1 + ValueNoise(position * 0.31 + 9.0) * 0.14;
                size = lerp(0.45, 1.0, Hash21(float2(floor(time), 7.0)));
                return frac(time);
            }

            // Slope of two drifting ripple layers. The second is finer and turned, which hides the tiling.
            float2 RippleSlope(float2 position, float2 flow, float2 dx, float2 dy)
            {
                float2 a = (position - _ScrollSpeedA.xy * _Time.y - flow) / _RippleScale;
                float2 b = (position - _ScrollSpeedB.xy * _Time.y - flow) / (_RippleScale * 0.43);
                b = float2(b.x * 0.8 - b.y * 0.6, b.x * 0.6 + b.y * 0.8);
                float scaleB = 1.0 / (_RippleScale * 0.43);
                float2 slopeA = UnpackNormal(SAMPLE_TEXTURE2D_GRAD(_NormalMapA, sampler_NormalMapA, a, dx / _RippleScale, dy / _RippleScale)).xy;
                float2 slopeB = UnpackNormal(SAMPLE_TEXTURE2D_GRAD(_NormalMapA, sampler_NormalMapA, b, dx * scaleB, dy * scaleB)).xy;
                slopeB = float2(slopeB.x * 0.8 + slopeB.y * 0.6, -slopeB.x * 0.6 + slopeB.y * 0.8);
                return slopeA + slopeB * 0.7;
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                float3 posOS = input.positionOS;
                if (_WaveAmplitude > 0.0)
                {
                    float3 pattern = WaterPatternPosition(TransformObjectToWorld(posOS));
                    float wave = sin(pattern.x * _WaveFrequency + _Time.y * 2.0)
                               * cos(pattern.z * _WaveFrequency * 0.7 + _Time.y * 1.5);
                    float freeze = saturate(max(input.freezeData.x * _FreezeProgress, input.freezeData.y));
                    posOS.y += wave * _WaveAmplitude * (1.0 - freeze);
                }

                if (input.color.a < 0.1)
                {
                    // Spray leaps up when the wave strikes and falls back more slowly.
                    float size;
                    float2 foot = WaterPatternPosition(TransformObjectToWorld(posOS)).xz;
                    float beat = SurfBeat(foot, size);
                    float leap = smoothstep(0.0, 0.05, beat) * exp(-beat * 7.0) * 1.35;
                    leap *= size * lerp(0.35, 1.0, ValueNoise(foot * 1.4 + 3.0));
                    posOS.y += input.freezeData.x * _SprayHeight * leap;
                }

                output.positionWS = TransformObjectToWorld(posOS);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.vertexColor = input.color;
                output.freezeData = input.freezeData;
                output.mouthFade = input.mouthFade.x;
                return output;
            }

            float4 frag(Varyings input) : SV_Target
            {
                float2 position = WaterPatternPosition(input.positionWS).xz;
                float2 positionDx = ddx(position);
                float2 positionDy = ddy(position);
                float waterType = round(saturate(input.vertexColor.a) * 3.0);
                bool isRiver = waterType >= 2.5;
                bool isLava = !isRiver && input.vertexColor.r > 0.75 && input.vertexColor.g < 0.4 && input.vertexColor.b < 0.2;

                if (isLava)
                {
                    float crust = ValueNoise(position * 0.6 + _Time.y * 0.05) * 0.6 + ValueNoise(position * 1.7 - _Time.y * 0.08) * 0.4;
                    return float4(input.vertexColor.rgb * lerp(0.25, 1.5, smoothstep(0.3, 0.75, crust)), 1.0);
                }

                if (waterType < 0.5)
                {
                    // Torn sheets of spray: dense at the foot, breaking into drops toward the top.
                    float size;
                    float beat = SurfBeat(position, size);
                    float up = input.freezeData.x;
                    float drops = ValueNoise(float2(position.x + position.y, input.positionWS.y) * 3.1 + float2(0.0, -_Time.y * 1.7)) * 0.6
                                + ValueNoise(float2(position.x - position.y, input.positionWS.y) * 7.3 + float2(3.0, -_Time.y * 2.6)) * 0.4;
                    float spray = smoothstep(up * 0.75 + 0.12, up * 0.75 + 0.42, drops) * (1.0 - smoothstep(0.7, 1.0, up));
                    spray *= smoothstep(0.0, 0.04, beat) * (1.0 - smoothstep(0.18, 0.5, beat)) * _SurfStrength * size;
                    float3 sprayLight = 1.0;
                    if (_DirectionalLightCount > 0)
                    {
                        float3 skyward = float3(0.0, 1.0, 0.0);
                        sprayLight = min(SceneSky(skyward) + SceneSunColor() * saturate(SceneSunDirection().y)
                            * SceneSunShadow(input.positionCS, input.positionWS, skyward, _VegShadowStrength), 2.5);
                    }
                    return float4(_ShoreColor.rgb * sprayLight, saturate(spray) * 0.9);
                }

                // Rivers and tactical boards carry their shore distance in the mesh. Campaign seas and
                // lakes read the baked field.
                float shoreDistance = max(input.freezeData.w, 0.0);
                bool isCampaignSea = waterType < 1.5 && _ShoreDistanceArea.z > 0.0;
                float openOcean = 0.0, cliff = 0.0;
                if (!isRiver && _ShoreDistanceArea.z > 0.0)
                {
                    float2 shoreUV = (position - _ShoreDistanceArea.xy) * _ShoreDistanceArea.zw;
                    shoreDistance = SAMPLE_TEXTURE2D_LOD(_ShoreDistanceTex, sampler_ShoreDistanceTex, shoreUV, 0).r;
                    if (isCampaignSea)
                    {
                        openOcean = saturate(SAMPLE_TEXTURE2D_LOD(_OpenOceanTex, sampler_OpenOceanTex, shoreUV, 0).r);
                        cliff = smoothstep(0.0, 0.45, SAMPLE_TEXTURE2D_LOD(_SeaCliffTex, sampler_OpenOceanTex, shoreUV, 0).r);
                    }
                }
                if (_DebugWaterDepth > 0.5)
                    return float4(saturate(shoreDistance / 2.5).xxx, 1.0);

                // Ripples. The flow direction varies along a river, so an ever-growing offset would shear
                // the pattern apart. Two short offsets are cross-faded, each resetting while invisible.
                float2 flowDirection = isRiver ? input.vertexColor.rg * 2.0 - 1.0 : float2(0.0, 0.0);
                float2 slope;
                if (dot(flowDirection, flowDirection) > 0.01)
                {
                    const float period = 2.5;
                    float2 travel = normalize(flowDirection) * _FlowSpeed * period;
                    float phase = frac(_Time.y / period);
                    float otherPhase = frac(phase + 0.5);
                    float2 current = RippleSlope(position, travel * (phase - 0.5), positionDx, positionDy);
                    float2 other = RippleSlope(position + _RippleScale * 0.37, travel * (otherPhase - 0.5), positionDx, positionDy);
                    slope = lerp(current, other, abs(phase * 2.0 - 1.0));
                }
                else
                    slope = RippleSlope(position, float2(0.0, 0.0), positionDx, positionDy);
                slope *= _NormalStrength;
                float3 normal = normalize(input.normalWS + float3(slope.x, 0.0, slope.y));

                // Color and opacity follow the distance to shore. Along the coast the sea levels off at the
                // depth of a river, then deepens toward open ocean.
                float depth = 1.0 - exp(-shoreDistance * _DepthFalloff);
                if (isCampaignSea)
                {
                    float limit = max(_CoastalDepth, 0.01);
                    depth = lerp(limit * (1.0 - exp(-depth / limit)), depth, openOcean);
                }
                float3 color = lerp(_ShallowColor.rgb, _DeepColor.rgb, depth);
                color = lerp(color, _OceanColor.rgb, openOcean);
                float broad = ValueNoise(position * 0.035) * 0.65 + ValueNoise(position * 0.11 + 7.3) * 0.35;
                color *= 1.0 + (broad - 0.5) * 2.0 * _ColorVariation * depth;
                float alpha = lerp(lerp(_ShallowAlpha, _DeepAlpha, depth), _OceanAlpha, openOcean);

                // Light on the water. Without a sun in the scene the authored colors show unchanged.
                bool hasSun = _DirectionalLightCount > 0;
                float3 lightDirection = hasSun ? normalize(SceneSunDirection()) : normalize(_SunDirection.xyz);
                float3 sunLight = 1.0, light = 1.0;
                if (hasSun)
                {
                    float3 up = float3(0.0, 1.0, 0.0);
                    sunLight = SceneSunColor() * SceneSunShadow(input.positionCS, input.positionWS, up, _VegShadowStrength);
                    light = min(SceneSky(up) + sunLight * saturate(lightDirection.y), 2.5);
                }
                float3 viewDirection = GetWorldSpaceNormalizeViewDir(input.positionWS);
                color *= 1.0 + dot(slope, lightDirection.xz) * _RippleShading;

                // Foam hugs the shore and breaks up into drifting patches. Narrow water gets less of it.
                float breakup = ValueNoise(position * 1.3 + _Time.y * float2(0.22, -0.17)) * 0.6
                              + ValueNoise(position * 3.1 - _Time.y * float2(0.13, 0.25)) * 0.4;
                float surge = 1.0 + 0.25 * sin(_Time.y * 0.9 + broad * 12.0);
                float foamWidth = _ShoreWidth * surge * (isRiver ? 0.5 : 1.0);
                float foam = 1.0 - smoothstep(foamWidth * 0.35, foamWidth, shoreDistance + (breakup - 0.5) * foamWidth);
                foam *= _ShoreStrength * lerp(0.45, 1.0, breakup) * (isRiver ? 0.6 : 1.0);

                if (!isRiver)
                {
                    // Long swells roll in along the coastline and break close to land. Noise bends the lines and
                    // opens gaps in them, and they die out toward open water.
                    float wander = ValueNoise(position * 0.32) + 0.5 * ValueNoise(position * 0.9 + 11.0);
                    float crest = pow(0.5 + 0.5 * cos(6.2831853 * (shoreDistance * 2.6 + wander * 0.8 + _Time.y * 0.13)), 9.0);
                    crest *= (1.0 - smoothstep(0.2, 1.2, shoreDistance)) * smoothstep(0.02, 0.12, shoreDistance);
                    crest *= smoothstep(0.38, 0.68, ValueNoise(position * 0.2 + _Time.y * float2(0.03, 0.02)));
                    crest *= _SwellStrength * (isCampaignSea ? 1.0 : 0.4) * (1.0 - 0.8 * cliff);
                    color *= 1.0 + crest * 0.45;
                    foam = max(foam, crest * smoothstep(0.7, 0.1, shoreDistance) * smoothstep(0.25, 0.7, breakup));

                    if (cliff > 0.001 && _SurfStrength > 0.0)
                    {
                        // Against a cliff the swell does not spill, it strikes: a steep roller runs in, bursts into
                        // white water at the wall, and the foam slides back out in streaks before the next one.
                        float size;
                        float beat = SurfBeat(position, size);
                        float bend = (ValueNoise(position * 0.8 + 21.0) - 0.5) * 0.16;
                        float offset = (shoreDistance + bend - (1.0 - beat) * 0.95) / 0.075;
                        float roller = exp(-offset * offset) * smoothstep(0.05, 0.45, beat);
                        float burst = smoothstep(0.0, 0.04, beat) * exp(-beat * 4.5);
                        float spread = lerp(0.07, 0.62 * size, smoothstep(0.0, 0.22, beat) * (1.0 - smoothstep(0.35, 0.9, beat)));
                        float wash = 1.0 - smoothstep(spread * 0.35, spread, shoreDistance + (breakup - 0.5) * 0.22);
                        float streaks = smoothstep(0.32, 0.72, breakup * 0.6 + ValueNoise(position * 4.6 + float2(0.0, _Time.y * 0.2)) * 0.4 + burst * 0.5);
                        float surf = max(wash * streaks * lerp(0.4, 1.0, burst), roller * 0.75 * smoothstep(0.2, 0.6, breakup)) * size;
                        color *= 1.0 + cliff * roller * 0.5;
                        foam = max(foam, saturate(surf * cliff * _SurfStrength));
                    }
                }

                // Clear shallows: the bed shows through at the edge, crossed by drifting threads of light.
                float shallow = exp(-shoreDistance * 6.0);
                float threads = 1.0 - abs(ValueNoise(position * 2.3 + _Time.y * float2(0.34, 0.21)) - ValueNoise(position * 2.9 - _Time.y * float2(0.27, 0.31)));
                color += _SunSpecularColor.rgb * (pow(saturate(threads), 12.0) * shallow * _Caustics * 0.3);
                alpha *= lerp(1.0, 0.62, shallow);

                float fresnel = pow(1.0 - saturate(dot(viewDirection, normal)), _FresnelPower);
                color = lerp(color, _ReflectionTint.rgb, fresnel * _ReflectionStrength);
                float3 halfDirection = normalize(lightDirection + viewDirection);
                float glint = pow(saturate(dot(normal, halfDirection)), lerp(32.0, 400.0, _Smoothness));
                // Sun glitter: fine ripples flash as they tilt toward the sun.
                float2 fine = RippleSlope(position * 3.3 + 5.0, float2(0.0, 0.0), positionDx * 3.3, positionDy * 3.3) * _NormalStrength;
                float3 fineNormal = normalize(normal + float3(fine.x, 0.0, fine.y) * 0.7);
                glint = glint * 0.35 + pow(saturate(dot(fineNormal, halfDirection)), 260.0) * 1.6;
                color = lerp(color, _ShoreColor.rgb, foam);
                alpha = max(alpha, foam);

                float freezeAmount = saturate(max(input.freezeData.x * _FreezeProgress, input.freezeData.y));
                if (waterType >= 1.5 && freezeAmount > 0.001 && _IceSliceCount > 0.5)
                {
                    float slice = min(floor(frac(input.freezeData.z) * _IceSliceCount), _IceSliceCount - 1.0);
                    float2 iceUV = position * max(isRiver ? _RiverIceTiling : _LakeIceTiling, 0.01);
                    float3 tint = isRiver ? _RiverIceTint.rgb : _LakeIceTint.rgb;
                    float3 ice = SAMPLE_TEXTURE2D_ARRAY(_IceAlbedoArray, sampler_IceAlbedoArray, iceUV, slice).rgb * tint;
                    float2 iceSlope = UnpackNormal(SAMPLE_TEXTURE2D_ARRAY(_IceNormalArray, sampler_IceNormalArray, iceUV, slice)).xy * _IceNormalStrength;
                    ice *= 1.0 + dot(iceSlope, lightDirection.xz) * 0.5;
                    color = lerp(color, ice, freezeAmount);
                    // Frozen water turns opaque as it solidifies.
                    alpha = lerp(alpha, 1.0, saturate((freezeAmount - _FreezeOpaqueThreshold) / max(1.0 - _FreezeOpaqueThreshold, 0.001)));
                }

                // Water, foam and ice take the light of the scene. Sparkles come straight from the sun.
                color *= light;
                color += _SunSpecularColor.rgb * sunLight * (glint * _SunGlint * (1.0 - foam) * (1.0 - freezeAmount));

                // Same distance haze as the land, so coast and sea fade into the horizon together.
                if (_LandHaze.z > 0.0)
                {
                    float3 hazePosition = GetAbsolutePositionWS(input.positionWS);
                    float hazeDistance = max(0.0, distance(_WorldSpaceCameraPos, hazePosition) - 1.15 * abs(_WorldSpaceCameraPos.y - hazePosition.y));
                    float haze = smoothstep(_LandHaze.x, max(_LandHaze.x + 0.01, _LandHaze.y), hazeDistance);
                    color = lerp(color, _LandHazeColor.rgb, haze * _LandHaze.z);
                }

                return float4(color, alpha * (1.0 - saturate(input.mouthFade)));
            }
            ENDHLSL
        }
    }

    FallBack "Hidden/InternalErrorShader"
}