Shader "Battle/Tactical Terrain Array"
{
    Properties
    {
        _BaseColor("Tint",Color)=(1,1,1,1)
        _AlbedoArray("Albedo",2DArray)=""{}
        _NormalArray("Normal",2DArray)=""{}
        _MaskArray("Mask",2DArray)=""{}
        _HeightArray("Height",2DArray)=""{}
        _EmissiveArray("Emissive",2DArray)=""{}
        _Slice("Slice",Float)=0
        _Tiling("Tiling",Float)=1
        _NormalStrength("Normal Strength",Float)=1
        _HasSurface("Has Surface",Float)=0
        _HasNormal("Has Normal",Float)=0
        _HasMask("Has Mask",Float)=0
        _HasHeight("Has Height",Float)=0
        _HasEmissive("Has Emissive",Float)=0
        [HideInInspector] _SrcBlend("Source Blend",Float)=1
        [HideInInspector] _DstBlend("Destination Blend",Float)=0
        [HideInInspector] _ZWrite("Depth Write",Float)=1
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="HDRenderPipeline" }
        Pass
        {
            Name "DepthForwardOnly" Tags { "LightMode"="DepthForwardOnly" }
            ColorMask 0
            ZWrite [_ZWrite]
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex DepthVertex
            #pragma fragment DepthFragment
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
            float4 DepthVertex(float3 position : POSITION) : SV_POSITION
            {
                return TransformWorldToHClip(TransformObjectToWorld(position));
            }
            float4 DepthFragment() : SV_Target { return 0; }
            ENDHLSL
        }
        Pass
        {
            Name "ForwardOnly" Tags { "LightMode"="ForwardOnly" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
            TEXTURE2D_ARRAY(_AlbedoArray); TEXTURE2D_ARRAY(_NormalArray); TEXTURE2D_ARRAY(_MaskArray);
            TEXTURE2D_ARRAY(_HeightArray); TEXTURE2D_ARRAY(_EmissiveArray);
            SAMPLER(sampler_AlbedoArray);
            float4 _BaseColor;float _Slice;float _Tiling;float _NormalStrength;float _HasSurface;float _HasNormal;float _HasMask;float _HasHeight;float _HasEmissive;
            struct appdata{float4 vertex:POSITION;float3 normal:NORMAL;float2 uv:TEXCOORD0;};struct v2f{float4 position:SV_POSITION;float2 uv:TEXCOORD0;float3 normal:TEXCOORD1;};
            v2f vert(appdata v){v2f o;o.position=TransformWorldToHClip(TransformObjectToWorld(v.vertex.xyz));o.uv=v.uv*_Tiling;o.normal=TransformObjectToWorldNormal(v.normal);return o;}
            float4 frag(v2f i):SV_Target
            {
                if (_HasSurface < .5) return _BaseColor;
                float3 albedo = SAMPLE_TEXTURE2D_ARRAY(_AlbedoArray, sampler_AlbedoArray, i.uv, _Slice).rgb;
                float3 packedNormal = _HasNormal > .5 ? SAMPLE_TEXTURE2D_ARRAY(_NormalArray, sampler_AlbedoArray, i.uv, _Slice).xyz * 2 - 1 : float3(0,0,1);
                float mask = _HasMask > .5 ? SAMPLE_TEXTURE2D_ARRAY(_MaskArray, sampler_AlbedoArray, i.uv, _Slice).r : 1;
                float height = _HasHeight > .5 ? SAMPLE_TEXTURE2D_ARRAY(_HeightArray, sampler_AlbedoArray, i.uv, _Slice).r : 0;
                float3 emission = _HasEmissive > .5 ? SAMPLE_TEXTURE2D_ARRAY(_EmissiveArray, sampler_AlbedoArray, i.uv, _Slice).rgb : 0;
                float light = .55 + .45 * saturate(dot(normalize(i.normal + packedNormal * _NormalStrength * .15), normalize(float3(.35,.85,.25))));
                return float4(albedo * _BaseColor.rgb * light * (.9 + .1 * mask) + emission + height * .015, 1);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
