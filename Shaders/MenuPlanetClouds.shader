// Clouds over the planet in the main menu. Their pattern comes from MenuPlanetGlobe.
Shader "Custom/MenuPlanetClouds"
{
    Properties
    {
        _CloudTex("Clouds", 2D) = "black" {}
        _CloudDensity("Cloud Density", Range(0, 1)) = 0.4
        _CloudAltitude("Cloud Altitude", Float) = 0.012
        _CloudColor("Cloud Color", Color) = (1, 1, 1, 1)
        _SunDirection("Direction to the sun", Vector) = (-0.52, 0.42, -0.744, 0)
        _SunColor("Sun", Color) = (1, 0.97, 0.91, 1)
        _EmberStrength("Embers", Range(0, 2)) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" "RenderType" = "Transparent" "Queue" = "Transparent" }

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }
            Cull Back
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/SpaceTransforms.hlsl"
            #include "../Menu Planet Stuff/MenuPlanetGlobe.hlsl"

            TEXTURE2D(_CloudTex); SAMPLER(sampler_CloudTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _CloudTex_ST;
                float4 _CloudColor, _SunDirection, _SunColor;
                float _CloudDensity, _CloudAltitude, _EmberStrength;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 positionOS : TEXCOORD1;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz * (1.0 + _CloudAltitude));
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.positionOS = input.positionOS.xyz;
                return output;
            }

            float4 frag(Varyings input) : SV_Target
            {
                float3 up = normalize(input.positionOS), upWS = normalize(TransformObjectToWorldDir(up)), sun = normalize(_SunDirection.xyz);
                float2 uv = GlobeUV(up);
                float thick = SAMPLE_GLOBE(_CloudTex, sampler_CloudTex, uv).r;
                float cover = smoothstep(1.0 - _CloudDensity, 1.30 - _CloudDensity, thick);

                // The side that faces the sun is brighter: compare with the clouds a little farther toward it.
                float3 sunOS = normalize(TransformWorldToObjectDir(sun));
                float toward = SAMPLE_TEXTURE2D_LOD(_CloudTex, sampler_CloudTex, GlobeUV(normalize(up + sunOS * 0.012)), 1.0).r;
                float shape = saturate(0.80 + (thick - toward) * 3.2);

                float day = GlobeDay(upWS, sun), light = saturate(dot(upWS, sun) * 0.75 + 0.25) * day;
                float3 color = _CloudColor.rgb * _SunColor.rgb * (0.040 + 1.04 * light * shape);
                float ember = smoothstep(0.0, 0.10, cover) * smoothstep(0.45, 0.12, cover);
                color += float3(1.0, 0.30, 0.06) * ember * _EmberStrength * (0.8 + 0.2 * sin(_Time.y * 2.0 + thick * 30.0));
                return float4(color, cover * _CloudColor.a * lerp(0.45, 1.0, day));
            }
            ENDHLSL
        }
    }
    Fallback Off
}
