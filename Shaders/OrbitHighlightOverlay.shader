// Tile marks on a flat sheet: over the sea in the surface view and at orbit height in the orbit view.
// The land draws the same marks itself (BiomeTerrainHDRP).
Shader "Custom/OrbitHighlightOverlay"
{
    Properties
    {
        _HighlightTileIndex ("Highlight Tile Index", Float) = -1
        _HighlightColor ("Highlight Color", Color) = (1, 1, 0, 0.3)
        [HideInInspector] _HexLattice ("Tile 0 Center, Hex Radius, Tiles Per Row", Vector) = (0, 0, 0, 0)
        [HideInInspector] _MapSize ("Map Size", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        // After the water, before the clouds.
        Tags { "RenderPipeline" = "HDRenderPipeline" "Queue" = "Transparent-30" "RenderType" = "Transparent" }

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
            #include "MapTiles.hlsl"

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
                float2 onMap = (input.uv - 0.5) * _MapSize.xy;
                float4 border = TerritoryBorder(onMap, _HexLattice);
                float4 mark = 0.0;
                if (_HighlightTileIndex >= 0.0)
                    mark = MarkedTile(TileEdge(onMap, (int)(_HighlightTileIndex + 0.5), _HexLattice), _HighlightColor);
                // The mark lies over the border.
                border.a *= 1.0 - mark.a;
                float alpha = mark.a + border.a;
                clip(alpha - 0.002);
                return float4((mark.rgb * mark.a + border.rgb * border.a) / alpha, alpha);
            }
            ENDHLSL
        }
    }
}
