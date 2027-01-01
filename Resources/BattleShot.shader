// Smoke, fire, sparks, water and beams of light in a tactical battle. BattleShotEffects places them, this paints them.
Shader "Hidden/Battle/Shot"
{
    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" }

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }

            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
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

            struct Attributes { float3 positionOS : POSITION; float4 place : TEXCOORD0; float4 color : TEXCOORD1; float2 state : TEXCOORD2; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 place : TEXCOORD0;
                float4 color : TEXCOORD1;
                float2 state : TEXCOORD2;
            };

            Varyings vert(Attributes input)
            {
                Varyings o;
                o.positionCS = TransformWorldToHClip(TransformObjectToWorld(input.positionOS));
                o.place = input.place;
                o.color = input.color;
                o.state = input.state;
                return o;
            }

            float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
            float Noise(float2 p)
            {
                float2 i = floor(p), f = p - i, u = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), u.x), lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), u.x), u.y);
            }
            float Cloud(float2 p) { return Noise(p) * 0.5 + Noise(p * 2.1 + 7.3) * 0.3 + Noise(p * 4.3 + 19.1) * 0.2; }

            float4 frag(Varyings input) : SV_Target
            {
                float2 p = input.place.xy;
                float look = round(input.place.z), seed = input.place.w, part = input.state.x, shines = input.state.y;
                float r = length(p), alpha = 0.0, covers = 1.0 - shines;
                float3 color = input.color.rgb;
                float turn = frac(seed) * 6.2831853;
                float above = p.x * sin(turn) + p.y * cos(turn); // where the sky is, seen from this picture

                if (look < 0.5) alpha = pow(saturate(1.0 - r), 2.2);                          // glow
                else if (look < 1.5)                                                          // smoke, dust, spray
                {
                    float n = Cloud(p * 1.7 + floor(seed) * 3.7);
                    alpha = smoothstep(0.05, 0.62, (1.0 - r) * 1.25 + (n - 0.55) * (0.9 + 0.9 * part));
                    color *= 0.62 + 0.30 * above + 0.55 * n;
                    covers = 1.0;
                }
                else if (look < 2.5)                                                          // spark or drop, head first
                {
                    float along = p.y * 0.5 + 0.5;
                    alpha = pow(saturate(1.0 - abs(p.x)), 1.5) * smoothstep(0.0, 0.85, along) * smoothstep(1.0, 0.9, along);
                }
                else if (look < 3.5)                                                          // fire
                {
                    float n = Cloud(p * 2.1 + floor(seed) * 5.1 - float2(0.0, part * 1.4));
                    float heat = saturate((1.0 - r) * 1.35 + (n - 0.55) * 1.5 - part * 0.35);
                    alpha = smoothstep(0.05, 0.4, heat);
                    color *= lerp(float3(0.55, 0.22, 0.12), float3(1.0, 1.0, 1.0), smoothstep(0.1, 0.75, heat));
                    covers = 0.55;
                }
                else if (look < 4.5) { float d = (r - 0.82) / 0.13; alpha = exp(-d * d) * step(r, 1.0); } // ring
                else if (look < 5.5)                                                          // beam, brighter in the middle
                {
                    float across = saturate(1.0 - abs(p.x)), along = p.y * 0.5 + 0.5;
                    float core = smoothstep(0.62, 0.9, across);
                    color = lerp(color, max(color, 0.75 * max(color.r, max(color.g, color.b))), core);
                    alpha = saturate(pow(across, 2.6) * 0.7 + core);
                    alpha *= seed < 0.0 ? along * along : 1.0;                                  // a tracer fades towards its tail
                }
                else                                                                          // clod of earth
                {
                    float n = Noise(p * 2.3 + floor(seed) * 2.9);
                    alpha = smoothstep(0.02, 0.10, 0.72 - r + (n - 0.5) * 0.5);
                    color *= 0.75 + 0.5 * above;
                }

                alpha = saturate(alpha) * input.color.a;
                float depth = LoadCameraDepth((uint2)input.positionCS.xy);
                float room = LinearEyeDepth(depth, _ZBufferParams) - input.positionCS.w;
                alpha *= look > 1.5 && look < 2.5 || look > 5.5 ? 1.0 : saturate(room * 2.2 + 0.15);  // no hard edge where it meets the ground
                float3 lit = color * (SceneSunColor() * 0.72 + SceneSky(float3(0.0, 1.0, 0.0)));
                return float4(lerp(lit, color, shines) * alpha, alpha * covers);
            }
            ENDHLSL
        }
    }
}
