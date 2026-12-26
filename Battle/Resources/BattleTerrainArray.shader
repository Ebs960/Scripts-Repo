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
        _SliceCount("Slice Count",Float)=1
        _Tiling("Tiling",Float)=1
        _WorldTileSize("World Tile Size",Float)=8
        _BoardOrigin("Board Origin",Vector)=(0,0,0,0)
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
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Packing.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
            TEXTURE2D_ARRAY(_AlbedoArray); TEXTURE2D_ARRAY(_NormalArray); TEXTURE2D_ARRAY(_MaskArray);
            TEXTURE2D_ARRAY(_HeightArray); TEXTURE2D_ARRAY(_EmissiveArray);
            SAMPLER(sampler_AlbedoArray);
            float4 _BaseColor;float _Slice;float _SliceCount;float _Tiling;float _NormalStrength;float _HasSurface;float _HasNormal;float _HasMask;float _HasHeight;float _HasEmissive;
            float4 _BoardOrigin;float _WorldTileSize;
            struct appdata{float4 vertex:POSITION;float3 normal:NORMAL;float2 uv:TEXCOORD0;};struct v2f{float4 position:SV_POSITION;float3 boardPos:TEXCOORD0;float3 normal:TEXCOORD1;};
            v2f vert(appdata v)
            {
                v2f o;float3 positionRWS=TransformObjectToWorld(v.vertex.xyz);o.position=TransformWorldToHClip(positionRWS);
                // Board-relative world position keeps texturing continuous across hexes and precise far from the origin.
                o.boardPos=GetAbsolutePositionWS(positionRWS)-_BoardOrigin.xyz;o.normal=TransformObjectToWorldNormal(v.normal);return o;
            }
            float Hash21(float2 p){p=frac(p*float2(123.34,456.21));p+=dot(p,p+45.32);return frac(p.x*p.y);}
            float ValueNoise(float2 p){float2 i=floor(p);float2 f=frac(p);f=f*f*(3-2*f);return lerp(lerp(Hash21(i),Hash21(i+float2(1,0)),f.x),lerp(Hash21(i+float2(0,1)),Hash21(i+float2(1,1)),f.x),f.y);}
            float4 SampleTriplanar(TEXTURE2D_ARRAY_PARAM(tex,samp),float3 p,float3 w,float slice)
            {
                return SAMPLE_TEXTURE2D_ARRAY(tex,samp,p.xz,slice)*w.y+SAMPLE_TEXTURE2D_ARRAY(tex,samp,p.xy,slice)*w.z+SAMPLE_TEXTURE2D_ARRAY(tex,samp,p.zy,slice)*w.x;
            }
            float3 SampleGroundNormal(float3 p,float3 n,float3 w,float slice)
            {
                float3 x=UnpackNormal(SAMPLE_TEXTURE2D_ARRAY(_NormalArray,sampler_AlbedoArray,p.zy,slice));
                float3 y=UnpackNormal(SAMPLE_TEXTURE2D_ARRAY(_NormalArray,sampler_AlbedoArray,p.xz,slice));
                float3 z=UnpackNormal(SAMPLE_TEXTURE2D_ARRAY(_NormalArray,sampler_AlbedoArray,p.xy,slice));
                x.xy*=_NormalStrength;y.xy*=_NormalStrength;z.xy*=_NormalStrength;
                x=float3(x.xy+n.zy,x.z*n.x);
                y=float3(y.xy+n.xz,y.z*n.y);
                z=float3(z.xy+n.xy,z.z*n.z);
                return normalize(x.zyx*w.x+y.xzy*w.y+z.xyz*w.z);
            }
            float4 frag(v2f i):SV_Target
            {
                if (_HasSurface < .5) return _BaseColor;
                float3 n=normalize(i.normal);float3 w=pow(abs(n),4);w/=max(w.x+w.y+w.z,1e-4);
                float3 p=i.boardPos*(_Tiling/max(_WorldTileSize,.01));
                // A second, offset sample at a different scale from a neighbouring variant, blended by low-frequency
                // noise, hides texture repetition without reintroducing per-hex seams.
                float count=max(_SliceCount,1);float sliceB=fmod(_Slice+1,count);
                float3 q=p*.73+float3(17.3,0,5.1);
                float blend=smoothstep(.35,.65,ValueNoise(i.boardPos.xz*.035));
                if(_HasHeight>.5)
                {
                    float heightA=SampleTriplanar(TEXTURE2D_ARRAY_ARGS(_HeightArray,sampler_AlbedoArray),p,w,_Slice).r;
                    float heightB=SampleTriplanar(TEXTURE2D_ARRAY_ARGS(_HeightArray,sampler_AlbedoArray),q,w,sliceB).r;
                    blend=saturate(blend+(heightB-heightA)*blend*(1-blend)*1.5);
                }
                float3 albedo=lerp(SampleTriplanar(TEXTURE2D_ARRAY_ARGS(_AlbedoArray,sampler_AlbedoArray),p,w,_Slice).rgb,SampleTriplanar(TEXTURE2D_ARRAY_ARGS(_AlbedoArray,sampler_AlbedoArray),q,w,sliceB).rgb,blend);
                float mask = _HasMask > .5 ? lerp(SampleTriplanar(TEXTURE2D_ARRAY_ARGS(_MaskArray,sampler_AlbedoArray),p,w,_Slice).g,SampleTriplanar(TEXTURE2D_ARRAY_ARGS(_MaskArray,sampler_AlbedoArray),q,w,sliceB).g,blend) : 1;
                float3 emission = _HasEmissive > .5 ? lerp(SampleTriplanar(TEXTURE2D_ARRAY_ARGS(_EmissiveArray,sampler_AlbedoArray),p,w,_Slice).rgb,SampleTriplanar(TEXTURE2D_ARRAY_ARGS(_EmissiveArray,sampler_AlbedoArray),q,w,sliceB).rgb,blend) : 0;
                float3 bumped=_HasNormal>.5?normalize(lerp(SampleGroundNormal(p,n,w,_Slice),SampleGroundNormal(q,n,w,sliceB),blend)):n;
                float light = .5 + .5 * saturate(dot(bumped, normalize(float3(.35,.85,.25))));
                float macro=lerp(.88,1.08,ValueNoise(i.boardPos.xz*.012+31.7));
                // Cliff faces read slightly darker so elevation steps stay legible.
                float side=lerp(.78,1,saturate(n.y));
                return float4(albedo * _BaseColor.rgb * light * macro * side * lerp(.75,1,saturate(mask)) + emission, 1);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
