Shader "Campaign/Rain"
{
    // Drops or driven snow that fall through a box around the view (see SpringRainEffect). They stay where they are in the world when the
    // camera moves, and take the light of the scene like snow does.
    Properties
    {
        _RainColor ("Color", Color) = (0.72, 0.8, 0.9, 0.3)
        _RainShape ("Width and length", Vector) = (1, 1, 0, 0)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+50" }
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

            float4 _RainColor, _RainBox, _RainEye, _RainFall, _RainShape; // box: lower corner and width; fall: speed along x, down and z, time
            float _RainHeight;

            struct Attributes { float3 positionOS : POSITION; float4 corner : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 uv : TEXCOORD0; };

            Varyings vert(Attributes input)
            {
                float3 size = float3(_RainBox.w, _RainHeight, _RainBox.w);
                float3 fall = float3(_RainFall.x, -_RainFall.y, _RainFall.z) * input.corner.w;
                float3 at = input.positionOS * size + fall * _RainFall.w;
                float3 inBox = frac((at - _RainBox.xyz) / size);
                float3 world = _RainBox.xyz + inBox * size;
                float3 toEye = _RainEye.xyz - world;
                float away = length(toEye);
                float3 along = -normalize(fall), across = normalize(cross(along, toEye));
                // About as wide on the screen near and far, or distant drops would flicker.
                float wide = (0.0011 * away * input.corner.z + 0.004) * _RainShape.x;
                world += across * (input.corner.x * wide) + along * (input.corner.y * (0.55 + 0.013 * away) * input.corner.z * _RainShape.y);
                Varyings o;
                o.positionCS = TransformWorldToHClip(TransformObjectToWorld(world));
                float2 rim = saturate((0.5 - abs(inBox.xz - 0.5)) * 8.0);
                float near = saturate((away - 5.0) / 6.0);
                o.uv = float3(input.corner.xy, rim.x * rim.y * near * saturate(inBox.y * 12.0) * saturate((1.0 - inBox.y) * 6.0));
                return o;
            }

            float4 frag(Varyings input) : SV_Target
            {
                float side = 1.0 - input.uv.x * input.uv.x;
                float tail = input.uv.y < 0.15 ? input.uv.y / 0.15 : 1.0 - (input.uv.y - 0.15) / 0.85;
                float alpha = side * tail * input.uv.z * _RainColor.a;
                float3 light = min(SceneSky(float3(0.0, 1.0, 0.0)) + 0.4 * SceneSunColor(), 1.4);
                return float4(_RainColor.rgb * light * alpha, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
