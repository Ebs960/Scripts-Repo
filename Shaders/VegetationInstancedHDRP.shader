// GPU-instanced environmental vegetation for HDRP (campaign map and tactical boards).
// Instances come from structured buffers (VegetationGpuRenderer) and are drawn with
// Graphics.RenderMeshPrimitives, so this shader does not use Unity's instancing macros.
// Lighting mirrors the campaign terrain's "Simple Campaign" model so vegetation and ground match.
Shader "Custom/VegetationInstancedHDRP"
{
    Properties
    {
        _BaseColorMap ("Base Color Map", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        [Toggle] _UseVertexColor ("Use Vertex Color", Float) = 0
        [Toggle] _AlphaClip ("Alpha Clip", Float) = 0
        _AlphaCutoff ("Alpha Cutoff", Range(0, 1)) = 0.5
        _Translucency ("Translucency", Range(0, 1)) = 0.2
        _SnowStrength ("Snow Strength", Range(0, 1)) = 0.65
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 0
    }

    HLSLINCLUDE
    #pragma target 4.5
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Packing.hlsl"
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

    TEXTURE2D(_BaseColorMap);
    SAMPLER(sampler_BaseColorMap);

    CBUFFER_START(UnityPerMaterial)
        float4 _BaseColorMap_ST;
        float4 _BaseColor;
        float _UseVertexColor;
        float _AlphaClip;
        float _AlphaCutoff;
        float _Translucency;
        float _SnowStrength;
        float _Cull;
    CBUFFER_END

    struct VegInstance
    {
        float3 position;
        float scale;
        float yaw;
        float random;
        uint tile;
        uint tint;
        float2 slope; // ground rise per world unit along x and z, for clumps wider than a single plant
    };

    struct VegRange
    {
        uint start;
        uint count;
        uint end;
        uint copy;
        float4x4 root;
    };

    StructuredBuffer<VegInstance> _VegInstances;
    StructuredBuffer<VegRange> _VegRanges;
    StructuredBuffer<uint> _VegTileStates;

    // Per draw (MaterialPropertyBlock).
    int _VegRangeCount;
    int _VegTileStateCount;
    float4x4 _VegPartMatrix;
    float _VegShadowDistance;
    float4 _VegLodRange;   // x near switch, y far switch, z near band, w far band (world units)
    float4 _VegThinning;   // x thinning start, y max distance, z minimum density
    float4 _VegModel;      // x model height (model units), y wind response, z unused, w foliage (snow) flag
    float4 _VegSeasonTint;

    // Globals (Shader.SetGlobal*) written by the active vegetation renderer.
    float4 _VegCameraPositionWS;
    float4 _VegWind;        // xy direction, z speed, w intensity
    float4 _VegWindParams;  // x phase frequency (1/world), y enabled
    float4 _VegLightDirWS;
    float4 _VegLightColor;     // rgb color, a directional strength
    float4 _VegSkyAmbient;     // rgb sky, a ambient floor
    float4 _VegGroundAmbient;  // rgb ground bounce, a wrap
    float4 _VegFogColor;       // rgb, a opacity on explored-but-not-visible tiles
    float4 _LandHaze;          // x start, y end, z strength, w desaturation (shared with the campaign ground)
    float4 _LandHazeColor;
    float _VegShadowStrength;  // how strongly the sun shadow darkens plants, matching the ground

    struct Attributes
    {
        float3 positionOS : POSITION;
        float3 normalOS : NORMAL;
        float4 color : COLOR;
        float2 uv : TEXCOORD0;
        uint instanceID : SV_InstanceID;
    };

    struct Varyings
    {
        float4 positionCS : SV_POSITION;
        float3 normalWS : TEXCOORD0;
        float2 uv : TEXCOORD1;
        float4 color : TEXCOORD2;
        float shadowFade : TEXCOORD4;
        float haze : TEXCOORD5;
        float3 positionRWS : TEXCOORD6;
        float4 fade : TEXCOORD3; // x fade in, y fade out, z fog state, w snow
    };

    bool ResolveInstance(uint id, out VegInstance instance, out float4x4 root)
    {
        int lo = 0;
        int hi = _VegRangeCount - 1;
        [loop] while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (id < _VegRanges[mid].end) hi = mid;
            else lo = mid + 1;
        }
        VegRange range = _VegRanges[max(lo, 0)];
        instance = _VegInstances[range.start + (id - (range.end - range.count))];
        root = range.root;
        return _VegRangeCount > 0 && id < range.end;
    }

    float4 UnpackTint(uint packed)
    {
        // Tints are stored at half range so biome tints above 1 survive RGBA8.
        return float4(packed & 0xFF, (packed >> 8) & 0xFF, (packed >> 16) & 0xFF, (packed >> 24) & 0xFF) * (2.0 / 255.0);
    }

    Varyings Culled()
    {
        Varyings o = (Varyings)0;
        o.positionCS = float4(0.0, 0.0, 0.0, 0.0);
        return o;
    }

    float3 RotateYaw(float3 v, float s, float c)
    {
        return float3(c * v.x + s * v.z, v.y, -s * v.x + c * v.z);
    }

    Varyings VegVert(Attributes input)
    {
        VegInstance instance;
        float4x4 root;
        if (!ResolveInstance(input.instanceID, instance, root))
            return Culled();

        float3 baseWS = mul(root, float4(instance.position, 1.0)).xyz;
        float dist = distance(baseWS, _VegCameraPositionWS.xyz);

        float nearBand = max(_VegLodRange.z, 0.001);
        float farBand = max(_VegLodRange.w, 0.001);
        float fadeIn = saturate((dist - (_VegLodRange.x - 0.5 * nearBand)) / nearBand);
        float fadeOut = saturate((dist - (_VegLodRange.y - 0.5 * farBand)) / farBand);
        if (fadeIn <= 0.0 || fadeOut >= 1.0)
            return Culled();

        // Distance thinning: instances with a high random value shrink away first, smoothly.
        float thin = saturate((dist - _VegThinning.x) / max(_VegThinning.y - _VegThinning.x, 0.001));
        float density = lerp(1.0, _VegThinning.z, thin) * _VegThinning.w;
        float shrink = saturate((density - instance.random) / 0.08);
        if (shrink <= 0.0)
            return Culled();

        uint state = instance.tile < (uint)_VegTileStateCount ? _VegTileStates[instance.tile] : 2u;
        uint fog = state & 3u;
        if (fog == 0u)
            return Culled();

        float3 positionMS = mul(_VegPartMatrix, float4(input.positionOS, 1.0)).xyz;
        float3 normalMS = mul((float3x3)_VegPartMatrix, input.normalOS);
        float s, c;
        sincos(instance.yaw, s, c);
        float scale = instance.scale * shrink;
        float3 local = instance.position + RotateYaw(positionMS, s, c) * scale;
        local.y += dot(instance.slope, local.xz - instance.position.xz);
        float3 positionWS = mul(root, float4(local, 1.0)).xyz;
        float3 normalWS = normalize(mul((float3x3)root, RotateYaw(normalMS, s, c)));

        if (_VegWindParams.y > 0.5 && _VegModel.y > 0.0)
        {
            float weight = _UseVertexColor > 0.5
                ? input.color.a
                : pow(saturate(positionMS.y / max(_VegModel.x, 0.0001)), 1.6);
            float2 direction = normalize(_VegWind.xy + float2(0.00001, 0.0));
            float phase = dot(baseWS.xz, direction) * _VegWindParams.x + instance.random * 6.2831853;
            float t = _TimeParameters.x * _VegWind.z;
            // Bias toward the wind direction with layered gusts and a faster tip flutter.
            float gust = sin(t + phase) * 0.55 + sin(t * 2.37 + phase * 1.7) * 0.2 + 0.35;
            float flutter = sin(t * 5.3 + phase * 3.1 + positionMS.x * 7.0) * 0.12;
            float height = _VegModel.x * scale;
            float amount = _VegWind.w * _VegModel.y * weight * height * 0.22;
            positionWS.xz += direction * (gust + flutter) * amount;
            positionWS.y -= abs(gust) * amount * 0.3 * weight;
        }

        Varyings o;
        o.positionRWS = GetCameraRelativePositionWS(positionWS);
        o.positionCS = TransformWorldToHClip(o.positionRWS);
        o.normalWS = normalWS;
        o.uv = input.uv * _BaseColorMap_ST.xy + _BaseColorMap_ST.zw;
        // Vertex colors are authored in sRGB like the ground colors; without this grass is three times too bright.
        float3 vertexColor = _UseVertexColor > 0.5 ? SRGBToLinear(input.color.rgb) : float3(1.0, 1.0, 1.0);
        vertexColor *= 1.0 - _VegWindParams.z * (1.0 - smoothstep(0.0, 0.26, positionMS.y / max(0.0001, _VegModel.x)));
        o.color = float4(vertexColor * UnpackTint(instance.tint).rgb, saturate(positionMS.y / max(0.0001, _VegModel.x)));
        float hazeDistance = max(0.0, distance(positionWS, _VegCameraPositionWS.xyz) - 1.15 * abs(_VegCameraPositionWS.y - positionWS.y));
        o.haze = _LandHaze.z > 0.0 ? smoothstep(_LandHaze.x, max(_LandHaze.x + 0.01, _LandHaze.y), hazeDistance) : 0.0;
        o.shadowFade = saturate((_VegShadowDistance-dist)/max(0.01,_VegShadowDistance*0.17));
        o.fade = float4(fadeIn, fadeOut, (float)fog, (state & 4u) != 0u ? 1.0 : 0.0);
        return o;
    }

    float VegDither(float4 positionCS)
    {
        float2 pixel = floor(positionCS.xy);
        return frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
    }

    // Complementary dither: the outgoing LOD keeps pixels below 1 - t, the incoming one the rest.
    void VegClip(Varyings input, float alpha)
    {
        float dither = VegDither(input.positionCS);
        if (dither < 1.0 - input.fade.x || dither >= 1.0 - input.fade.y)
            discard;
        if (_AlphaClip > 0.5 && alpha < _AlphaCutoff)
            discard;
    }

    float SampleAlpha(Varyings input)
    {
        if (_AlphaClip < 0.5) return 1.0;
        return SAMPLE_TEXTURE2D(_BaseColorMap, sampler_BaseColorMap, input.uv).a * _BaseColor.a;
    }
    ENDHLSL

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "HDRenderPipeline"
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
        }

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }

            Cull [_Cull]
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex VegVert
            #pragma fragment frag

            // Same sun shadow lookup as the campaign terrain.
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

            float VegSunShadow(float4 positionCS, float3 positionRWS)
            {
                if (_VegShadowStrength <= 0.0001 || _DirectionalShadowIndex < 0) return 1.0;
                DirectionalLightData sun = _DirectionalLightDatas[_DirectionalShadowIndex];
                HDShadowContext shadowContext = InitShadowContext();
                // Biasing along up instead of the leaf normal keeps thin blades from shadowing themselves.
                float shadow = GetDirectionalShadowAttenuation(shadowContext, positionCS.xy, positionRWS, float3(0.0, 1.0, 0.0),
                    sun.shadowIndex, -sun.forward);
                return lerp(1.0, shadow, saturate(_VegShadowStrength));
            }

            float4 frag(Varyings input, bool isFrontFace : SV_IsFrontFace) : SV_Target
            {
                float4 texel = SAMPLE_TEXTURE2D(_BaseColorMap, sampler_BaseColorMap, input.uv);
                VegClip(input, texel.a * _BaseColor.a);

                float3 albedo = texel.rgb * _BaseColor.rgb * input.color.rgb * _VegSeasonTint.rgb;
                float3 n = normalize(input.normalWS);
                if (!isFrontFace) n = -n;

                float3 lightDir = normalize(_VegLightDirWS.xyz);
                float wrap = saturate(_VegGroundAmbient.a);
                float ndotl = saturate((dot(n, lightDir) + wrap) / (1.0 + wrap));
                float hemi = saturate(n.y * 0.5 + 0.5);
                float3 ambient = saturate(_VegSkyAmbient.a)
                    * lerp(saturate(_VegGroundAmbient.rgb), saturate(_VegSkyAmbient.rgb), hemi);
                float3 lightColor = saturate(_VegLightColor.rgb) * max(_VegLightColor.a, 0.0) * VegSunShadow(input.positionCS, input.positionRWS);
                float3 direct = ndotl * lightColor;
                // Leaves let light through: a soft glow on the far side, strongest when looking toward the sun.
                float leaf = saturate((albedo.g - max(albedo.r * 0.85, albedo.b)) * 14.0);
                float3 viewDir = normalize(-input.positionRWS);
                float through = saturate(dot(-n, lightDir)) * 0.6 + pow(saturate(dot(viewDir, -normalize(lightDir + n * 0.4))), 3.0);
                float3 transmitted = through * (_Translucency + 0.35 * leaf) * float3(1.15, 1.1, 0.6) * lightColor;
                // Crowns are darker inside and below, and everything darkens where it touches something.
                float crown = _UseVertexColor > 0.5 ? 1.0 : lerp(0.6, 1.0, smoothstep(0.2, 0.95, input.color.a));
                float contactAO = 1.0 - LOAD_TEXTURE2D_X(_AmbientOcclusionTexture, uint2(input.positionCS.xy)).x;
                float3 shade = ambient * crown * contactAO + (direct * lerp(1.0, crown, 0.5) + transmitted) * lerp(1.0, contactAO, 0.4);
                shade = min(shade, max(1.1, 2.0 * _VegLightColor.a));
                float3 color = albedo * shade;

                if (input.fade.w > 0.5 && _VegModel.w > 0.5)
                {
                    float snow = saturate(n.y * 1.4 - 0.2) * _SnowStrength;
                    color = lerp(color, float3(0.9, 0.92, 0.95) * shade, snow);
                }

                float luma = dot(color, float3(0.2126, 0.7152, 0.0722));
                color = lerp(lerp(color, luma.xxx, input.haze * _LandHaze.w), _LandHazeColor.rgb, input.haze * _LandHaze.z);

                // Explored but not currently visible: match the terrain's fog tint.
                if (input.fade.z < 1.5)
                    color = lerp(color, _VegFogColor.rgb, saturate(_VegFogColor.a));

                return float4(color, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            Cull [_Cull]
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex VegVert
            #pragma fragment frag

            float4 frag(Varyings input) : SV_Target
            {
                clip(input.shadowFade - max(0.001,VegDither(input.positionCS)));
                VegClip(input, SampleAlpha(input));
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "VegetationDepthOnly" } // unused by HDRP: forward-only shaders go through DepthForwardOnly

            Cull [_Cull]
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex VegVert
            #pragma fragment frag

            float4 frag(Varyings input) : SV_Target
            {
                VegClip(input, SampleAlpha(input));
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthForwardOnly"
            Tags { "LightMode" = "DepthForwardOnly" }

            Cull [_Cull]
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex VegVert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/NormalBuffer.hlsl"

            float4 frag(Varyings input, bool isFrontFace : SV_IsFrontFace) : SV_Target
            {
                VegClip(input, SampleAlpha(input));
                float3 n = normalize(input.normalWS);
                if (!isFrontFace) n = -n;
                NormalData normalData;
                normalData.normalWS = n;
                normalData.perceptualRoughness = 0.9;
                float4 normalBuffer;
                EncodeIntoNormalBuffer(normalData, normalBuffer);
                return normalBuffer;
            }
            ENDHLSL
        }
    }

    FallBack Off
}
