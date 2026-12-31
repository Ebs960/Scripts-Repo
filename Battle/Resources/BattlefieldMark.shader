Shader "Battle/Battlefield Mark"
{
    // Marks on the ground of a battle: cells that can be reached or attacked, rings below units, health bars. They glow the
    // same by day and night. uv.x runs from the middle of a shape (0) to its edge (1).
    Properties
    {
        _BaseColor ("Color", Color) = (1,1,1,0.5)
        _Shape ("Fill, edge start, edge strength, softness", Vector) = (0.22, 0.8, 0.9, 0.05)
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("Depth Test", Float) = 4
    }
    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+20" }
        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest [_ZTest]
            Cull Off
            Offset -1, -1

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
            float4 _BaseColor, _Shape;

            struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings vert(Attributes input)
            {
                Varyings o;
                o.positionCS = TransformWorldToHClip(TransformObjectToWorld(input.positionOS));
                o.uv = input.uv;
                return o;
            }

            float4 frag(Varyings input) : SV_Target
            {
                float at = input.uv.x;
                float edge = smoothstep(_Shape.y, _Shape.y + _Shape.w, at);
                float glow = pow(saturate(at), 3.0) * 0.35;
                float alpha = saturate(_Shape.x + (glow + edge) * _Shape.z) * _BaseColor.a;
                return float4(_BaseColor.rgb, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
