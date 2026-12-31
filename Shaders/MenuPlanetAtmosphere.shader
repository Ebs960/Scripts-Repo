// The glow of the air around the planet in the main menu: strongest right above the ground, gone at the edge of the shell.
Shader "Custom/MenuPlanetAtmosphere"
{
    Properties
    {
        _AtmosphereColor("Atmosphere Color", Color) = (0.30, 0.55, 1.0, 1)
        _AtmosphereIntensity("Atmosphere Intensity", Range(0, 3)) = 1
        _AtmosphereNightRimStrength("Glow at Night", Range(0, 1)) = 0.1
        _ShellScale("Size of the Shell", Float) = 1.06
        _SunDirection("Direction to the sun", Vector) = (-0.52, 0.42, -0.744, 0)
    }

    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+1" }

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }
            Cull Back
            ZWrite Off
            ZTest LEqual
            Blend One One

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/SpaceTransforms.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _AtmosphereColor, _SunDirection;
                float _AtmosphereIntensity, _AtmosphereNightRimStrength, _ShellScale;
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
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.positionOS = input.positionOS.xyz;
                return output;
            }

            float4 frag(Varyings input) : SV_Target
            {
                float3 upWS = normalize(TransformObjectToWorldDir(normalize(input.positionOS))), view = normalize(-input.positionWS);
                float facing = saturate(dot(upWS, view));
                // How far from the middle of the planet the line of sight passes, in radii of the planet
                float passes = sqrt(max(0.0, 1.0 - facing * facing)) * _ShellScale;
                float outside = saturate((_ShellScale - passes) / (_ShellScale - 1.0));
                float glow = pow(outside, 2.2) * smoothstep(0.985, 1.0, passes);
                float day = smoothstep(-0.55, 0.65, dot(upWS, normalize(_SunDirection.xyz)));
                return float4(_AtmosphereColor.rgb * glow * lerp(_AtmosphereNightRimStrength, 1.0, day) * _AtmosphereIntensity, 0.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
