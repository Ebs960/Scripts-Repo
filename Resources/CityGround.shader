// Streets, market and trodden ground of a city, laid over the land as a thin cloth. CityBuildings draws the wear map.
Shader "Hidden/Campaign/City Ground"
{
    Properties
    {
        [NoScaleOffset] _Wear ("Wear (worn, street, moat)", 2D) = "black" {}
        _Paved ("Paved", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" "Queue" = "Transparent-100" "RenderType" = "Transparent" }

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }

            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Back
            Offset -2, -2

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

            TEXTURE2D(_Wear);
            SAMPLER(sampler_Wear);
            float _Paved;

            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionRWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
            };

            float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

            float Noise(float2 p)
            {
                float2 i = floor(p), f = p - i, u = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), u.x), lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), u.x), u.y);
            }

            // Distance to the edge of the nearest cobble and a shade of its own for each.
            float2 Cobbles(float2 p)
            {
                float2 i = floor(p), f = p - i;
                float nearest = 8.0, second = 8.0, shade = 0.0;
                for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                {
                    float2 cell = float2(x, y);
                    float2 at = cell + 0.5 + 0.32 * (float2(Hash(i + cell), Hash(i + cell + 17.3)) - 0.5) * 2.0 - f;
                    float d = dot(at, at);
                    if (d < nearest) { second = nearest; nearest = d; shade = Hash(i + cell + 41.7); }
                    else second = min(second, d);
                }
                return float2(sqrt(second) - sqrt(nearest), shade);
            }

            Varyings vert(Attributes input)
            {
                Varyings o;
                o.positionRWS = TransformObjectToWorld(input.positionOS);
                o.positionCS = TransformWorldToHClip(o.positionRWS);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.uv = input.uv;
                return o;
            }

            float4 frag(Varyings input) : SV_Target
            {
                float3 wear = SAMPLE_TEXTURE2D(_Wear, sampler_Wear, input.uv).rgb;
                clip(max(wear.r, wear.b) - 0.01);
                float coarse = Noise(input.uv * 34.0), fine = Noise(input.uv * 150.0);
                float worn = smoothstep(0.30, 0.62, wear.r + (coarse - 0.5) * 0.34 + (fine - 0.5) * 0.16);
                float street = smoothstep(0.35, 0.60, wear.g + (coarse - 0.5) * 0.2) * _Paved;

                float3 soil = lerp(float3(0.185, 0.130, 0.080), float3(0.285, 0.215, 0.140), 0.55 * coarse + 0.45 * fine);
                float2 cobble = Cobbles(input.uv * 190.0);
                // The joints are too fine to draw from far away.
                float detail = saturate(1.6 - 3.2 * fwidth(input.uv.x * 190.0));
                float joint = lerp(0.72, smoothstep(0.02, 0.22, cobble.x), detail);
                float3 stones = float3(0.265, 0.245, 0.215) * lerp(1.0, 0.8 + 0.4 * cobble.y, detail) * (0.55 + 0.45 * joint) * (0.85 + 0.3 * coarse);
                float3 color = lerp(soil, stones, street);

                // The moat: a dug bank, and still water in the middle of it.
                float ditch = wear.b + (coarse - 0.5) * 0.18;
                float bank = smoothstep(0.08, 0.35, ditch), water = smoothstep(0.52, 0.62, ditch);
                color = lerp(color, soil * 0.62, bank);

                float3 normal = normalize(input.normalWS);
                float sun = saturate(dot(normal, SceneSunDirection())) * SceneSunShadow(input.positionCS, input.positionRWS, normal, 1.0);
                float3 light = SceneSunColor() * sun + SceneSky(normal);
                float alpha = max(worn * lerp(0.86, 0.97, street), bank);
                float3 lit = lerp(color * light, float3(0.030, 0.052, 0.050) * light + SceneSky(float3(0.0, 1.0, 0.0)) * 0.16, water);
                return float4(lit * alpha, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
