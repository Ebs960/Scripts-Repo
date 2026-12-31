Shader "Custom/OrbitHighlightOverlay"
{
    Properties
    {
        _LUT ("Tile Index LUT", 2D) = "black" {}
        _HighlightTileIndex ("Highlight Tile Index", Float) = -1
        _HighlightColor ("Highlight Color", Color) = (1, 1, 0, 0.3)
        // Set for the water overlay: an exact outline like the one on land instead of a stepped fill.
        [HideInInspector] _HexLattice ("Tile 0 Center, Hex Radius, Tiles Per Row", Vector) = (0, 0, 0, 0)
        [HideInInspector] _MapSize ("Map Size", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" }

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

            TEXTURE2D(_LUT);
            SAMPLER(sampler_LUT);
            float _HighlightTileIndex;
            float4 _HighlightColor;
            float4 _HexLattice;
            float4 _MapSize;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            int DecodeTileIndex(float2 uv)
            {
                float4 lutSample = SAMPLE_TEXTURE2D_LOD(_LUT, sampler_LUT, uv, 0);
                int r = (int)(lutSample.r * 255.0 + 0.5);
                int g = (int)(lutSample.g * 255.0 + 0.5);
                int b = (int)(lutSample.b * 255.0 + 0.5);
                return r + g * 256 + b * 65536;
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.uv = input.uv;
                return output;
            }

            float4 frag(Varyings input) : SV_Target
            {
                if (_HighlightTileIndex < 0)
                    discard;

                if (_HexLattice.z > 0.0)
                {
                    int index = (int)(_HighlightTileIndex + 0.5), width = (int)(_HexLattice.w + 0.5);
                    int row = index / width, column = index - row * width;
                    float2 center = _HexLattice.xy + float2((column + 0.5 * (row & 1)) * 1.7320508, row * 1.5) * _HexLattice.z;
                    float2 offset = ((input.uv - 0.5) * _MapSize.xy - center) / _HexLattice.z;
                    float period = width * 1.7320508;
                    offset.x = abs(offset.x - round(offset.x / period) * period);
                    // 1 on every edge of the hex.
                    float edge = max(offset.x, 0.5 * offset.x + 0.8660254 * abs(offset.y)) / 0.8660254;
                    float soft = max(0.022, 1.5 * fwidth(edge));
                    float rim = smoothstep(0.93 - soft, 0.98, edge);
                    float4 marked = float4(lerp(_HighlightColor.rgb, float3(0.86, 0.58, 0.19), rim), lerp(min(0.12, _HighlightColor.a * 0.55), 0.8, rim));
                    marked.a *= 1.0 - smoothstep(1.0, 1.0 + soft, edge);
                    clip(marked.a - 0.001);
                    return marked;
                }

                int currentTile = DecodeTileIndex(input.uv);
                if (currentTile != (int)_HighlightTileIndex)
                    discard;

                return _HighlightColor;
            }
            ENDHLSL
        }
    }
}
