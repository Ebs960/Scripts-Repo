// Clouds over the land a player has not explored, and a shade over explored land nobody watches right now.
// Drawn once over the whole view after the water: the depth buffer tells where each pixel lies on the map, so
// land, water, trees and models are all covered the same way.
Shader "Hidden/Campaign/Clouds"
{
    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" "Queue" = "Transparent-20" "RenderType" = "Transparent" }

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }

            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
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
            #include "../Shaders/MapTiles.hlsl"

            TEXTURE2D(_CloudMask);  // r = unexplored, g = out of sight
            SAMPLER(sampler_CloudMask);
            TEXTURE2D(_CloudNoise); // repeats
            SAMPLER(sampler_CloudNoise);
            float4x4 _WorldToMap;
            float4 _MapArea;     // xy = map size, z = bottom and w = top of the cloud layer
            float4 _CloudScales; // noise repeats per unit for the three layers, w = time
            float4 _CloudColor;  // a = strength of the shade on explored land
            float4 _HexLattice;
            float _HighlightTileIndex; // set for all shaders by TileHighlighter
            float4 _HighlightColor;

            struct Attributes { float3 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings vert(Attributes input)
            {
                Varyings o;
                o.positionCS = float4(input.positionOS.xy, UNITY_NEAR_CLIP_VALUE, 1.0);
                return o;
            }

            float Noise(float2 at, float lod) { return SAMPLE_TEXTURE2D_LOD(_CloudNoise, sampler_CloudNoise, at, lod).r; }

            float2 Mask(float2 map)
            {
                float2 mask = SAMPLE_TEXTURE2D_LOD(_CloudMask, sampler_CloudMask, map / _MapArea.xy + 0.5, 0).rg;
                // The world ends in clouds.
                mask.r = max(mask.r, smoothstep(0.0, 7.0, abs(map.y) - 0.5 * _MapArea.y));
                return mask;
            }

            // Height of the clouds at a spot, as a share of the layer. n = how billowed they are there.
            float Cover(float2 map, float2 bend, float lod, out float n)
            {
                float drift = _CloudScales.w;
                n = 0.66 * Noise(map * _CloudScales.x + float2(drift * 0.004, 0.0), lod)
                  + 0.34 * Noise(map * _CloudScales.y + float2(-drift * 0.007, 0.3), lod + 1.4);
                float edge = saturate((Mask(map + bend).r - 0.36 - (1.0 - n) * 0.42) * 2.0);
                return edge * edge * (3.0 - 2.0 * edge) * (0.6 + 0.4 * n);
            }

            float4 frag(Varyings input) : SV_Target
            {
                uint2 pixel = (uint2)input.positionCS.xy;
                float depth = LoadCameraDepth(pixel);
                float3 ground = GetAbsolutePositionWS(ComputeWorldSpacePosition(input.positionCS.xy * _ScreenSize.zw, depth, UNITY_MATRIX_I_VP));
                float3 eye = _WorldSpaceCameraPos;
                float3 from = mul(_WorldToMap, float4(eye, 1.0)).xyz, to = mul(_WorldToMap, float4(ground, 1.0)).xyz;
                float3 ray = to - from;
                float reach = length(ray);
                ray /= max(reach, 1e-4);
                if (ray.y < -1e-3) reach = min(reach, (_MapArea.z - from.y) / ray.y);
                to = from + ray * reach;

                float2 surface = Mask(to.xz);
                float shade = surface.g * surface.g * (3.0 - 2.0 * surface.g) * _CloudColor.a;

                // The stretch of the view ray inside the cloud layer.
                float start = from.y > _MapArea.w ? (ray.y < -1e-3 ? (_MapArea.w - from.y) / ray.y : reach) : 0.0;
                start = min(start, reach);
                float2 middle = (from + ray * lerp(start, reach, 0.5)).xz;
                float seen = max(surface.r, max(Mask((from + ray * start).xz).r, Mask(middle).r));

                float alpha = 0.0, weight = 0.0;
                float3 color = 0.0, center = 0.0;
                [branch]
                if (seen > 0.02)
                {
                    float lod = clamp(log2(max(1.0, reach * 0.011)), 0.0, 4.0);
                    float2 bend = 7.0 * (float2(Noise(middle * _CloudScales.z + float2(0.0, 0.6), 0.0), Noise(middle * _CloudScales.z + float2(0.4, 0.0), 0.0)) - 0.5);
                    float grain = frac(52.9829189 * frac(dot((float2)pixel, float2(0.06711056, 0.00583715)))) - 0.5;
                    const int STEPS = 14;
                    float stride = (reach - start) / STEPS, layer = _MapArea.w - _MapArea.z, n;
                    [loop]
                    for (int i = 0; i < STEPS && alpha < 0.985; i++)
                    {
                        float along = start + stride * (i + 0.5 + grain * 0.8);
                        float3 at = from + ray * along;
                        float cover = Cover(at.xz, bend, lod, n);
                        float density = saturate((cover - (at.y - _MapArea.z) / layer) * 3.2) * (0.25 + 0.75 * saturate(cover * 1.8));
                        // Clouds right in front of the camera would hide what it looks at.
                        density *= saturate((along - 2.5) / 8.0);
                        float gain = (1.0 - alpha) * (1.0 - exp(-density * stride * 1.05));
                        alpha += gain;
                        center += at * gain;
                        weight += gain;
                    }
                    // Whatever stands on unexplored ground stays hidden, however tall it is.
                    float under = Cover(to.xz, bend, lod, n);
                    float rest = (1.0 - alpha) * saturate(under * 4.0 - 0.6);
                    alpha += rest;
                    center += to * rest;
                    weight += rest;

                    [branch]
                    if (weight > 0.001)
                    {
                        center /= weight;
                        const float STEP = 1.1;
                        float billow, unused;
                        float here = Cover(center.xz, bend, lod, billow);
                        float slopeX = Cover(center.xz + float2(STEP, 0.0), bend, lod, unused) - here;
                        float slopeZ = Cover(center.xz + float2(0.0, STEP), bend, lod, unused) - here;
                        float3 normal = normalize(float3(-slopeX * layer * 0.62 / STEP, 1.0, -slopeZ * layer * 0.62 / STEP));
                        float light = saturate(dot(normal, SceneSunDirection()) * 0.6 + 0.4);
                        float crease = saturate((billow - 0.25) * 2.0);
                        color = _CloudColor.rgb * (SceneSunColor() * pow(light, 1.3) * (0.5 + 0.5 * crease) * 0.95
                            + SceneSky(float3(0.0, 1.0, 0.0)) * (0.75 + 0.25 * crease));
                    }
                }
                // The shade lies on the ground, the clouds above it.
                float3 result = color * alpha + float3(0.035, 0.045, 0.065) * shade * (1.0 - alpha);
                float opacity = 1.0 - (1.0 - alpha) * (1.0 - shade);
                // The hovered tile stays marked under the clouds, or nobody could aim there.
                if (_HighlightTileIndex >= 0.0)
                {
                    float4 mark = MarkedTile(TileEdge(to.xz, (int)(_HighlightTileIndex + 0.5), _HexLattice), _HighlightColor);
                    mark.a *= alpha;
                    result = lerp(result, mark.rgb, mark.a);
                    opacity = lerp(opacity, 1.0, mark.a);
                }
                return float4(result, opacity);
            }
            ENDHLSL
        }

        // Turns the per-tile states into a smooth map. Runs only while something changes.
        Pass
        {
            Name "Soften"
            // Without a tag of its own HDRP would draw this pass over the screen as well.
            Tags { "LightMode" = "CampaignFogMask" }
            Blend Off
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"

            TEXTURE2D(_TileStates);
            float4 _TileCount;   // xy = tiles per row and rows, zw = size of the target
            float4 _HexLattice;  // xy = center of tile 0, z = hex radius
            float4 _MapArea;

            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings vert(uint id : SV_VertexID)
            {
                Varyings o;
                o.positionCS = float4(id == 1u ? 3.0 : -1.0, id == 2u ? 3.0 : -1.0, 0.5, 1.0);
                return o;
            }

            float2 Smooth(float2 map)
            {
                static const int2 ring[7] = { int2(0, 0), int2(1, 0), int2(0, 1), int2(-1, 1), int2(-1, 0), int2(0, -1), int2(1, -1) };
                float2 p = (map - _HexLattice.xy) / _HexLattice.z;
                float3 cube;
                cube.xy = float2(p.x / 1.7320508 - p.y / 3.0, p.y / 1.5);
                cube.z = -cube.x - cube.y;
                float3 cell = round(cube), off = abs(cell - cube);
                if (off.x > off.y && off.x > off.z) cell.x = -cell.y - cell.z;
                else if (off.y > off.z) cell.y = -cell.x - cell.z;
                float2 sum = 0.0;
                float total = 1e-5;
                int width = (int)_TileCount.x, height = (int)_TileCount.y;
                [unroll]
                for (int i = 0; i < 7; i++)
                {
                    int q = (int)cell.x + ring[i].x, r = (int)cell.y + ring[i].y;
                    float2 away = p - float2((q + 0.5 * r) * 1.7320508, r * 1.5);
                    float share = saturate(1.0 - dot(away, away) / 3.2);
                    int row = clamp(r, 0, height - 1), column = q + (r - (r & 1)) / 2;
                    column -= (int)floor((float)column / width) * width;
                    sum += share * share * LOAD_TEXTURE2D(_TileStates, int2(column, row)).rg;
                    total += share * share;
                }
                return sum / total;
            }

            float4 frag(Varyings input) : SV_Target
            {
                float2 map = (input.positionCS.xy / _TileCount.zw - 0.5) * _MapArea.xy;
                float2 here = Smooth(map);
                float hidden = here.r * 0.2;
                [unroll]
                for (int i = 0; i < 8; i++)
                    hidden += 0.1 * Smooth(map + 1.18 * _HexLattice.z * float2(cos(i * 0.7853982), sin(i * 0.7853982))).r;
                return float4(hidden, here.g, 0.0, 1.0);
            }
            ENDHLSL
        }
    }
}
