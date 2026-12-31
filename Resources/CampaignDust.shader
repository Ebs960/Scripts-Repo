// Whirls of sand over the deserts of the campaign map. DesertAmbience moves them; the turning happens here.
Shader "Hidden/Campaign/Dust"
{
    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" }

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }

            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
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
            #include "../Shaders/SceneLight.hlsl"

            float4 _Whirl;     // x = age in seconds, y = how much of it shows, z = a number of its own, w = direction of the turn
            float4 _DustColor;

            struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionRWS : TEXCOORD0;
                float3 outward : TEXCOORD1;
                float2 uv : TEXCOORD2;
            };

            float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

            // Repeats after "around" cells, so that the noise closes around the whirl.
            float Noise(float2 p, float around)
            {
                float2 i = floor(p), f = p - i, u = f * f * (3.0 - 2.0 * f);
                float x0 = i.x - around * floor(i.x / around), x1 = x0 + 1.0 >= around ? 0.0 : x0 + 1.0;
                return lerp(lerp(Hash(float2(x0, i.y)), Hash(float2(x1, i.y)), u.x), lerp(Hash(float2(x0, i.y + 1.0)), Hash(float2(x1, i.y + 1.0)), u.x), u.y);
            }

            Varyings vert(Attributes input)
            {
                Varyings o;
                float3 p = input.positionOS;
                float age = _Whirl.x, h = p.y, angle = input.uv.x * 6.2831853;
                p.xz *= 1.0 + 0.16 * sin(angle * 2.0 * _Whirl.w + h * 9.0 - age * 5.0);
                // The column bends and wanders, more so at the top.
                p.x += h * 0.34 * sin(age * 1.1 + h * 2.4 + _Whirl.z) + h * h * 0.2 * sin(age * 0.6 + _Whirl.z * 3.0);
                p.z += h * 0.30 * cos(age * 0.9 + h * 2.1 + _Whirl.z * 1.7);
                o.positionRWS = TransformObjectToWorld(p);
                o.positionCS = TransformWorldToHClip(o.positionRWS);
                o.outward = TransformObjectToWorldNormal(float3(cos(angle), 0.0, sin(angle)));
                o.uv = input.uv;
                return o;
            }

            float4 frag(Varyings input) : SV_Target
            {
                float age = _Whirl.x, h = input.uv.y, around = input.uv.x * _Whirl.w;
                float sand = 0.6 * Noise(float2(around * 6.0 - age * 1.9 + h * 5.0, h * 5.0 - age * 1.1), 6.0)
                           + 0.4 * Noise(float2(around * 14.0 - age * 3.6 + h * 9.0, h * 13.0 - age * 2.0 + 40.0), 14.0);
                float3 V = GetWorldSpaceNormalizeViewDir(input.positionRWS);
                float facing = abs(dot(normalize(input.outward), V));
                float alpha = smoothstep(0.34, 0.80, sand) * smoothstep(0.02, 0.55, facing);
                alpha *= smoothstep(0.0, 0.05, h) * (1.0 - smoothstep(0.45, 1.0, h)) * _DustColor.a * _Whirl.y;
                float3 color = _DustColor.rgb * (SceneSunColor() * (0.55 + 0.35 * sand) + SceneSky(float3(0.0, 1.0, 0.0)));
                return float4(color * alpha, alpha);
            }
            ENDHLSL
        }
    }
}
