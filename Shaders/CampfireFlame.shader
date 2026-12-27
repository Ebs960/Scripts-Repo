Shader "Custom/CampfireFlame"
{
    // Unlit particle surface for HDRP, whose own Unlit shader ignores particle vertex colors.
    Properties
    {
        _MainTex ("Particle Texture", 2D) = "white" {}
        _Color ("Flame Color", Color) = (1, 0.25, 0, 1)
        _EmissionColor ("Glow Color", Color) = (0.92, 0.31, 0.12, 1)
        _GlowStrength ("Glow Strength", Range(0, 2)) = 0.35
        _SoftEdge ("Round Soft Edge", Range(0, 1)) = 1
        [Toggle] _FlameShape ("Animated Flame Shape", Float) = 0
        _FlameBrightness ("Flame Brightness", Range(0, 6)) = 2
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "HDRenderPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
        }

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }

            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

            struct Attributes
            {
                float3 positionOS : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
            };

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            float4 _MainTex_ST;
            float4 _Color;
            float4 _EmissionColor;
            float _GlowStrength;
            float _SoftEdge;
            float _FlameShape;
            float _FlameBrightness;

            float Hash(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float Noise(float2 p)
            {
                float2 cell = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash(cell), Hash(cell + float2(1, 0)), f.x),
                    lerp(Hash(cell + float2(0, 1)), Hash(cell + float2(1, 1)), f.x), f.y);
            }

            // A tapering tongue of fire that needs no texture: rising noise bends it and eats into the tip.
            float4 FlameTongue(float2 uv, float3 positionWS, float opacity)
            {
                float2 drift = positionWS.xz * 2.0;
                float noise = 0.65 * Noise(uv * float2(3.0, 2.0) + drift - float2(0.0, _Time.y * 1.8))
                    + 0.35 * Noise(uv * float2(7.0, 5.0) + drift - float2(0.0, _Time.y * 3.1));
                float sway = (noise - 0.5) * 0.9 * uv.y;
                float width = lerp(0.7, 0.05, pow(saturate(uv.y), 1.3)) * smoothstep(0.0, 0.15, uv.y);
                float body = 1.0 - smoothstep(0.3, 1.0, abs(uv.x * 2.0 - 1.0 + sway) / max(width, 0.001));
                body *= smoothstep(0.02, 0.22, uv.y) * (1.0 - smoothstep(0.55, 0.95, uv.y + (noise - 0.5) * 0.6));

                float heat = body * (1.0 - 0.7 * uv.y);
                float3 color = lerp(float3(0.75, 0.07, 0.01), float3(1.0, 0.36, 0.04), smoothstep(0.05, 0.45, heat));
                color = lerp(color, float3(1.0, 0.82, 0.35), smoothstep(0.45, 0.9, heat));
                float alpha = saturate(body * opacity);
                return float4(color * _FlameBrightness * alpha, alpha);
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                float3 positionRWS = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(positionRWS);
                output.positionWS = GetAbsolutePositionWS(positionRWS);
                output.color = input.color;
                output.uv = input.uv;
                return output;
            }

            float4 frag(Varyings input) : SV_Target
            {
                if (_FlameShape > 0.5)
                    return FlameTongue(input.uv, input.positionWS, input.color.a * _Color.a);

                float4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv * _MainTex_ST.xy + _MainTex_ST.zw);
                float edge = 1.0 - smoothstep(0.35, 1.0, length(input.uv * 2.0 - 1.0));
                float alpha = tex.a * _Color.a * input.color.a * lerp(1.0, edge, _SoftEdge);
                float3 color = saturate(_Color.rgb + input.color.rgb) * tex.rgb + _EmissionColor.rgb * _GlowStrength;
                return float4(color * alpha, alpha);
            }
            ENDHLSL
        }
    }

    FallBack Off
}