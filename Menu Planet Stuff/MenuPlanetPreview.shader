// The surface of the planet in the main menu. MenuPlanetGlobe paints it; this shader only wraps the pictures around
// the sphere and lights them.
Shader "Custom/MenuPlanetPreview"
{
    Properties
    {
        _SurfaceTex("Surface: color, shine of water", 2D) = "black" {}
        _ReliefTex("Relief: slopes, height, glow", 2D) = "gray" {}
        _CloudTex("Clouds", 2D) = "black" {}
        _SunDirection("Direction to the sun", Vector) = (-0.52, 0.42, -0.744, 0)
        _SunColor("Sun", Color) = (1, 0.97, 0.91, 1)
        _Brightness("Brightness", Range(0, 3)) = 1.34
        _ReliefStrength("Relief Strength", Range(0, 2)) = 1
        _CloudDensity("Cloud Density", Range(0, 1)) = 0.4
        _CloudShadowStrength("Cloud Shadow Strength", Range(0, 1)) = 0.3
        _GlowStrength("Lava Glow", Range(0, 5)) = 1.2
        _AtmosphereColor("Atmosphere Color", Color) = (0.30, 0.55, 1.0, 1)
        _Painted("Painted", Float) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }

        HLSLINCLUDE
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/SpaceTransforms.hlsl"
            #include "MenuPlanetGlobe.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _SurfaceTex_ST, _ReliefTex_ST, _CloudTex_ST;
                float4 _SunDirection, _SunColor, _AtmosphereColor;
                float4x4 _WorldToClouds;
                float _Brightness, _ReliefStrength, _CloudDensity, _CloudShadowStrength, _GlowStrength, _Painted;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0; // relative to the camera
                float3 positionOS : TEXCOORD1;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.positionOS = input.positionOS.xyz;
                return output;
            }
        ENDHLSL

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }
            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            TEXTURE2D(_SurfaceTex); SAMPLER(sampler_SurfaceTex);
            TEXTURE2D(_ReliefTex); SAMPLER(sampler_ReliefTex);
            TEXTURE2D(_CloudTex); SAMPLER(sampler_CloudTex);

            float4 frag(Varyings input) : SV_Target
            {
                float3 up = normalize(input.positionOS);
                float2 uv = GlobeUV(up);
                float4 surface = SAMPLE_GLOBE(_SurfaceTex, sampler_SurfaceTex, uv);
                float4 relief = SAMPLE_GLOBE(_ReliefTex, sampler_ReliefTex, uv);

                float3 east = normalize(float3(-up.z, 0.0, up.x) + float3(1e-5, 0.0, 0.0)), north = cross(east, up);
                float2 slope = relief.xy * 2.0 - 1.0;
                slope = slope / (1.0 - 0.75 * abs(slope)) * _ReliefStrength;
                float3 globeWS = normalize(TransformObjectToWorldDir(up));
                float3 normalWS = normalize(TransformObjectToWorldDir(up - east * slope.x - north * slope.y));

                float3 sun = normalize(_SunDirection.xyz), view = normalize(-input.positionWS);
                float day = GlobeDay(globeWS, sun);
                float light = saturate(dot(normalWS, sun)) * day;

                float3 overhead = normalize(mul((float3x3)_WorldToClouds, globeWS + sun * 0.02));
                float cloud = SAMPLE_GLOBE(_CloudTex, sampler_CloudTex, GlobeUV(overhead)).r;
                light *= 1.0 - _CloudShadowStrength * smoothstep(1.0 - _CloudDensity, 1.25 - _CloudDensity, cloud);

                float3 color = surface.rgb * (light * _Brightness * _SunColor.rgb + float3(0.030, 0.040, 0.062) + day * float3(0.030, 0.040, 0.050));

                // The sun glitters on the water
                float glint = saturate(dot(normalWS, normalize(sun + view)));
                color += (pow(glint, 170.0) * 0.26 + pow(glint, 24.0) * 0.030) * surface.a * day * _SunColor.rgb;

                // Air in front of the rim
                float rim = saturate(1.0 - dot(globeWS, view));
                color += _AtmosphereColor.rgb * (rim * rim * rim * 0.34 + 0.012) * (0.12 + day);

                float pulse = 0.86 + 0.14 * sin(_Time.y * 0.9 + up.x * 9.0 + up.z * 7.0);
                color += pow(relief.a, 1.5) * pulse * _GlowStrength * lerp(float3(1.0, 0.27, 0.05), surface.rgb, 0.35);
                return float4(color * _Painted, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthForwardOnly"
            Tags { "LightMode" = "DepthForwardOnly" }
            Cull Back
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment fragDepth
            #pragma multi_compile_instancing
            float4 fragDepth(Varyings input) : SV_Target { return 0.0; }
            ENDHLSL
        }
    }
    Fallback Off
}
