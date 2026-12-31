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
        _SnowStrength ("Snow Strength", Range(0, 1)) = 1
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
        float2 life;  // x share of the size still to grow, y moment of felling (positive) or planting (negative)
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
    StructuredBuffer<uint2> _VegPlants; // trees picked one by one: instance, entry of _VegRanges with its root

    // Per draw (MaterialPropertyBlock).
    int _VegRangeCount;
    int _VegPicked;        // 1 when _VegPlants lists what to draw
    int _VegTileStateCount;
    float4x4 _VegPartMatrix;
    float _VegShadowDistance;
    float4 _VegLodRange;   // x near switch, y far switch, z near band, w far band (world units)
    float4 _VegThinning;   // x thinning start, y max distance, z minimum density
    float4 _VegModel;      // x model height (model units), y wind response, z grass flag, w foliage flag
    float4 _VegSeasonTint;

    // Globals (Shader.SetGlobal*) written by the active vegetation renderer.
    float4 _VegCameraPositionWS;
    float _VegClock;        // Time.time, for falling and sprouting trees
    float4 _VegSunDirWS;    // toward the light that casts the shadows
    float4 _VegWind;        // xy direction, z speed, w intensity
    float4 _VegWindParams;  // x phase frequency (1/world), y enabled
    float4 _VegLightDirWS;
    float4 _VegLightColor;     // rgb color, a directional strength
    float4 _VegSkyAmbient;     // rgb sky, a ambient floor
    float4 _VegGroundAmbient;  // rgb ground bounce, a wrap
    float4 _LandHaze;          // x start, y end, z strength, w desaturation (shared with the campaign ground)
    float4 _LandHazeColor;
    float _GlobalSnowAmount;   // 0 outside winter, 1 in winter; fades with the snow on the ground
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
        float3 snowPosition : TEXCOORD7; // place on the plant, in plant heights
    };

    bool ResolveInstance(uint id, out VegInstance instance, out float4x4 root)
    {
        if (_VegPicked > 0)
        {
            uint2 plant = _VegPlants[id];
            instance = _VegInstances[plant.x];
            root = _VegRanges[plant.y].root;
            return true;
        }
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

    // Felled trees tip over, bounce once, lie for a while and sink away.
    void Fall(float age, inout float3 position, inout float3 normal, inout float scale)
    {
        float t = saturate(age / 1.7);
        float bounce = age > 1.7 ? 0.055 * abs(sin((age - 1.7) * 7.0)) * exp(-(age - 1.7) * 4.0) : 0.0;
        float s, c;
        sincos(1.50 * t * t * t - bounce, s, c);
        position = float3(c * position.x + s * position.y, c * position.y - s * position.x, position.z);
        normal = float3(c * normal.x + s * normal.y, c * normal.y - s * normal.x, normal.z);
        scale *= 1.0 - smoothstep(5.0, 6.5, age);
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
        uint state = instance.tile < (uint)_VegTileStateCount ? _VegTileStates[instance.tile] : 2u;
        float snow = ((state >> 4) & 15u) / 15.0 * saturate(_GlobalSnowAmount) * _SnowStrength;
        // Snow buries most of the grass; what is left stands lower.
        float buried = snow * _VegModel.z;
        density *= 1.0 - 0.55 * buried;
        float shrink = saturate((density - instance.random) / 0.08);
        if (shrink <= 0.0)
            return Culled();

        uint fog = state & 3u;
        if (fog == 0u)
            return Culled();

        float3 positionMS = mul(_VegPartMatrix, float4(input.positionOS, 1.0)).xyz;
        float3 normalMS = mul((float3x3)_VegPartMatrix, input.normalOS);
        float s, c;
        sincos(instance.yaw, s, c);
        float scale = instance.scale * shrink;
        float3 posed = positionMS;
        float stands = 1.0;
        if (instance.life.x > 0.0 || instance.life.y != 0.0)
        {
            float age = _VegClock - abs(instance.life.y);
            float grown = 1.0 - saturate(instance.life.x);
            if (instance.life.y < 0.0) grown *= smoothstep(0.0, 1.0, saturate(age / 5.0)) * 0.92 + 0.08;
            scale *= grown;
            posed.xz *= lerp(0.72, 1.0, grown); // saplings are slender
            if (instance.life.y > 0.0 && age > 0.0)
            {
                stands = 1.0 - saturate(age);
                Fall(age, posed, normalMS, scale);
            }
        }
        float3 local = instance.position + RotateYaw(posed, s, c) * scale * float3(1.0, 1.0 - 0.5 * buried, 1.0);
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
            float amount = _VegWind.w * _VegModel.y * weight * height * 0.22 * stands;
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
        if ((state & 8u) != 0u) vertexColor *= _VegSeasonTint.rgb;
        o.color = float4(vertexColor * UnpackTint(instance.tint).rgb, saturate(positionMS.y / max(0.0001, _VegModel.x)));
        float hazeDistance = max(0.0, distance(positionWS, _VegCameraPositionWS.xyz) - 1.15 * abs(_VegCameraPositionWS.y - positionWS.y));
        o.haze = _LandHaze.z > 0.0 ? smoothstep(_LandHaze.x, max(_LandHaze.x + 0.01, _LandHaze.y), hazeDistance) : 0.0;
        o.shadowFade = saturate((_VegShadowDistance-dist)/max(0.01,_VegShadowDistance*0.17));
        o.fade = float4(fadeIn, fadeOut, (float)fog, snow);
        o.snowPosition = positionMS / max(0.0001, _VegModel.x) + instance.random * 19.0;
        return o;
    }

    // Trees far from the camera cast the shadow of a simpler shape. Moved along the light it falls on the same ground
    // but does not cover the leaves it belongs to.
    Varyings VegShadowVert(Attributes input)
    {
        Varyings o = VegVert(input);
        if (_VegPicked > 0 && o.positionCS.w != 0.0)
        {
            o.positionRWS -= _VegSunDirWS.xyz * _VegSunDirWS.w;
            o.positionCS = TransformWorldToHClip(o.positionRWS);
        }
        return o;
    }

    float SnowHash(float3 p)
    {
        p = frac(p * 0.3183099 + 0.1);
        p *= 17.0;
        return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
    }

    float SnowNoise(float3 p)
    {
        float3 i = floor(p);
        float3 f = frac(p);
        f = f * f * (3.0 - 2.0 * f);
        return lerp(
            lerp(lerp(SnowHash(i), SnowHash(i + float3(1, 0, 0)), f.x), lerp(SnowHash(i + float3(0, 1, 0)), SnowHash(i + float3(1, 1, 0)), f.x), f.y),
            lerp(lerp(SnowHash(i + float3(0, 0, 1)), SnowHash(i + float3(1, 0, 1)), f.x), lerp(SnowHash(i + float3(0, 1, 1)), SnowHash(i + float3(1, 1, 1)), f.x), f.y), f.z);
    }

    // Snow lies on what faces the sky: the tops of crowns, branches and stones first, in patches, never underneath.
    float SnowCover(Varyings input, float3 normalWS)
    {
        float amount = input.fade.w;
        if (amount <= 0.004) return 0.0;
        if (_VegModel.z > 0.5) return amount * lerp(0.62, 0.95, input.color.a);
        float up = normalWS.y * 0.5 + 0.5;
        float rest = _VegModel.w > 0.5 ? up * 0.62 + input.color.a * 0.38 : up;
        float patchy = SnowNoise(input.snowPosition * 9.0) * 0.65 + SnowNoise(input.snowPosition * 23.0) * 0.35;
        float edge = 1.0 - amount * 0.62;
        return smoothstep(edge - 0.10, edge + 0.12, rest + (patchy - 0.5) * 0.34) * saturate(amount * 1.6) * 0.96;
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

            #include "SceneLight.hlsl"

            float4 frag(Varyings input, bool isFrontFace : SV_IsFrontFace) : SV_Target
            {
                float4 texel = SAMPLE_TEXTURE2D(_BaseColorMap, sampler_BaseColorMap, input.uv);
                VegClip(input, texel.a * _BaseColor.a);

                float3 albedo = texel.rgb * _BaseColor.rgb * input.color.rgb;
                float3 n = normalize(input.normalWS);
                if (!isFrontFace) n = -n;
                float snow = SnowCover(input, n);
                albedo = lerp(albedo, float3(0.82, 0.84, 0.88), snow);

                // Same sun, sky and exposure as the ground, units and cities (see SceneLight.hlsl).
                float3 lightDir = normalize(SceneSunDirection());
                float wrap = saturate(_VegGroundAmbient.a);
                float ndotl = saturate((dot(n, lightDir) + wrap) / (1.0 + wrap));
                float3 ambient = SceneSky(n);
                // Biasing along up instead of the leaf normal keeps thin blades from shadowing themselves.
                float3 lightColor = SceneSunColor() * SceneSunShadow(input.positionCS, input.positionRWS, float3(0.0, 1.0, 0.0), _VegShadowStrength);
                float3 direct = ndotl * lightColor;
                // Leaves let light through: a soft glow on the far side, strongest when looking toward the sun.
                float leaf = saturate((albedo.g - max(albedo.r * 0.85, albedo.b)) * 14.0) * (1.0 - snow);
                float3 viewDir = normalize(-input.positionRWS);
                float through = saturate(dot(-n, lightDir)) * 0.6 + pow(saturate(dot(viewDir, -normalize(lightDir + n * 0.4))), 3.0);
                float3 transmitted = through * (_Translucency * (1.0 - snow) + 0.35 * leaf) * float3(1.15, 1.1, 0.6) * lightColor;
                // Crowns are darker inside and below, and everything darkens where it touches something.
                float crown = _UseVertexColor > 0.5 ? 1.0 : lerp(0.75, 1.0, smoothstep(0.2, 0.95, input.color.a));
                float contactAO = 1.0 - LOAD_TEXTURE2D_X(_AmbientOcclusionTexture, uint2(input.positionCS.xy)).x;
                float3 shade = ambient * crown * contactAO + (direct * lerp(1.0, crown, 0.5) + transmitted) * lerp(1.0, contactAO, 0.4);
                shade = min(shade, 2.5);
                float3 color = albedo * shade;

                float luma = dot(color, float3(0.2126, 0.7152, 0.0722));
                color = lerp(lerp(color, luma.xxx, input.haze * _LandHaze.w), _LandHazeColor.rgb, input.haze * _LandHaze.z);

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
            #pragma vertex VegShadowVert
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
