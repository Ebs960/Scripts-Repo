Shader "Battle/Battlefield Ground"
{
    // The land of a tactical battle and what is built on it. It is painted with the same ground materials as the campaign
    // map and takes the same sun, sky and shadows as units, plants and water.
    Properties
    {
        _BiomeAlbedo ("Biome Albedo", 2DArray) = "" {}
        _BiomeNormal ("Biome Normal", 2DArray) = "" {}
        _BiomeHeight ("Biome Height", 2DArray) = "" {}
        _GroundAlbedo ("Ground Albedo", 2DArray) = "" {}
        _GroundNormal ("Ground Normal XY", 2DArray) = "" {}
        _GroundMask ("Ground Mask", 2DArray) = "" {}
        _BiomeEmissive ("Biome Emissive", 2DArray) = "" {}
        _Tint ("Biome Tint", Color) = (1,1,1,1)
        _Glow ("Glow", Color) = (0,0,0,0)
        _Slices ("Biome Slices (first, second, tile size)", Vector) = (0,0,5,0)
        _Layers ("Ground Layers (second, detail, shore, bank)", Vector) = (-1,-1,-1,-1)
        _Amounts ("Layer Amounts (second, detail, forest, ground tile size)", Vector) = (1,1,1,3.6)
        _Has ("Has (biome, normal, height, ground)", Vector) = (0,0,0,0)
        _ShoreTint ("Shore Tint", Color) = (1,1,1,1)
        _BoardOrigin ("Board Origin", Vector) = (0,0,0,0)
        _Board ("Board (radius in cells, hex radius, grid strength, water level)", Vector) = (9,4.05,0.2,0.1)
        _Snow ("Snow", Range(0,1)) = 0
        _ShadowStrength ("Shadow Strength", Range(0,1)) = 0.9
        _Built ("Built", Float) = 0
    }

    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Packing.hlsl"
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

    TEXTURE2D_ARRAY(_BiomeAlbedo); SAMPLER(sampler_BiomeAlbedo);
    TEXTURE2D_ARRAY(_BiomeNormal);
    TEXTURE2D_ARRAY(_BiomeHeight);
    TEXTURE2D_ARRAY(_BiomeEmissive);
    TEXTURE2D_ARRAY(_GroundAlbedo);
    TEXTURE2D_ARRAY(_GroundNormal);
    TEXTURE2D_ARRAY(_GroundMask);
    float4 _Tint, _Glow, _Slices, _Layers, _Amounts, _Has, _ShoreTint, _BoardOrigin, _Board;
    float _Snow, _ShadowStrength, _Built;

    struct Attributes
    {
        float3 positionOS : POSITION;
        float3 normalOS : NORMAL;
        float4 color : COLOR;
        float2 place : TEXCOORD0;  // distance beyond the board, damp ground
        float2 kind : TEXCOORD1;   // stony ground, river bank
    };

    struct Varyings
    {
        float4 positionCS : SV_POSITION;
        float3 positionRWS : TEXCOORD0;
        float3 normalWS : TEXCOORD1;
        float4 color : TEXCOORD2;  // shore, road, forest floor, light in hollows. Color of things that are built.
        float4 place : TEXCOORD3;
    };

    Varyings vert(Attributes input)
    {
        Varyings o;
        o.positionRWS = TransformObjectToWorld(input.positionOS);
        o.positionCS = TransformWorldToHClip(o.positionRWS);
        o.normalWS = TransformObjectToWorldNormal(input.normalOS);
        o.color = input.color;
        o.place = float4(input.place, input.kind);
        return o;
    }

    float Hash21(float2 p)
    {
        p = frac(p * float2(0.1031, 0.1030));
        p += dot(p, p.yx + 33.33);
        return frac((p.x + p.y) * p.x);
    }

    float Noise(float2 p)
    {
        p += 512.0;
        float2 i = floor(p);
        float2 f = frac(p);
        f = f * f * (3.0 - 2.0 * f);
        return lerp(lerp(Hash21(i), Hash21(i + float2(1, 0)), f.x), lerp(Hash21(i + float2(0, 1)), Hash21(i + float2(1, 1)), f.x), f.y);
    }

    // Turned layers of noise, so patches have ragged outlines instead of squares.
    float Patchy(float2 p)
    {
        float sum = Noise(p) * 0.5;
        p = float2(p.x * 0.8 - p.y * 0.6, p.x * 0.6 + p.y * 0.8) * 2.13;
        sum += Noise(p) * 0.29;
        p = float2(p.x * 0.6 - p.y * 0.8, p.x * 0.8 + p.y * 0.6) * 2.27;
        return sum + Noise(p) * 0.21;
    }

    struct Ground
    {
        float3 color;
        float2 bump;
        float height;
        float smoothness;
    };

    // Each patch reads another part of the texture, so repeats never line up.
    struct Scatter { float2 a, b; float mix; };

    Scatter ScatterAt(float2 st)
    {
        Scatter s;
        float level = Patchy(st * 0.08 + 40.0) * 9.0;
        float i = floor(level);
        s.a = float2(Hash21(float2(i, 3.7)), Hash21(float2(i, 9.1)));
        s.b = float2(Hash21(float2(i + 1.0, 3.7)), Hash21(float2(i + 1.0, 9.1)));
        s.mix = smoothstep(0.38, 0.62, level - i);
        return s;
    }

    #define PATCHED(tex, uv, slice, dx, dy, s) lerp(SAMPLE_TEXTURE2D_ARRAY_GRAD(tex, sampler_BiomeAlbedo, uv + s.a, slice, dx, dy), SAMPLE_TEXTURE2D_ARRAY_GRAD(tex, sampler_BiomeAlbedo, uv + s.b, slice, dx, dy), s.mix)

    Ground ReadLayer(float layer, float2 st, float2 dx, float2 dy, Scatter s)
    {
        Ground g;
        float size = rcp(max(_Amounts.w, 0.01));
        g.color = PATCHED(_GroundAlbedo, st * size, layer, dx * size, dy * size, s).rgb;
        g.bump = PATCHED(_GroundNormal, st * size, layer, dx * size, dy * size, s).rg * 2.0 - 1.0;
        float4 mask = PATCHED(_GroundMask, st * size, layer, dx * size, dy * size, s);
        g.height = mask.b;
        g.smoothness = mask.a * 0.5;
        return g;
    }

    // The higher stones and tufts of a layer come through first.
    void Lay(inout Ground g, Ground top, float amount)
    {
        float w = saturate(amount + (top.height - g.height) * amount * (1.0 - amount) * 3.2);
        g.color = lerp(g.color, top.color, w);
        g.bump = lerp(g.bump, top.bump, w);
        g.height = lerp(g.height, top.height, w);
        g.smoothness = lerp(g.smoothness, top.smoothness, w);
    }

    float3 InPalette(float3 color, float3 palette, float amount)
    {
        float grain = dot(color, float3(0.3, 0.59, 0.11));
        return lerp(color, palette * (0.5 + 1.8 * grain), amount);
    }

    Ground RockFace(float3 p, float3 dx, float3 dy, float3 n)
    {
        const float size = 0.21;
        p *= size; dx *= size; dy *= size;
        float3 w = pow(abs(n), 5.0);
        w /= max(w.x + w.y + w.z, 1e-4);
        Ground g = (Ground)0;
        float3 x = SAMPLE_TEXTURE2D_ARRAY_GRAD(_GroundAlbedo, sampler_BiomeAlbedo, p.zy, 8, dx.zy, dy.zy).rgb;
        float3 y = SAMPLE_TEXTURE2D_ARRAY_GRAD(_GroundAlbedo, sampler_BiomeAlbedo, p.xz, 8, dx.xz, dy.xz).rgb;
        float3 z = SAMPLE_TEXTURE2D_ARRAY_GRAD(_GroundAlbedo, sampler_BiomeAlbedo, p.xy, 8, dx.xy, dy.xy).rgb;
        g.color = x * w.x + y * w.y + z * w.z;
        float2 bx = SAMPLE_TEXTURE2D_ARRAY_GRAD(_GroundNormal, sampler_BiomeAlbedo, p.zy, 8, dx.zy, dy.zy).rg * 2.0 - 1.0;
        float2 by = SAMPLE_TEXTURE2D_ARRAY_GRAD(_GroundNormal, sampler_BiomeAlbedo, p.xz, 8, dx.xz, dy.xz).rg * 2.0 - 1.0;
        float2 bz = SAMPLE_TEXTURE2D_ARRAY_GRAD(_GroundNormal, sampler_BiomeAlbedo, p.xy, 8, dx.xy, dy.xy).rg * 2.0 - 1.0;
        g.bump = float2(0.0, bx.x) * w.x + by * w.y + float2(bz.x, 0.0) * w.z;
        g.height = 0.5;
        g.smoothness = 0.12;
        return g;
    }

    // Distance to the edge of the own hexagon: 0 in the middle, 1 on the edge. z = how many cells from the middle of the board.
    float3 HexAt(float2 st)
    {
        float hex = _Board.y;
        float r = st.y / (hex * 1.5), q = st.x / (hex * 1.7320508) - r * 0.5;
        float3 cube = float3(q, r, -q - r), cell = round(cube), off = abs(cell - cube);
        if (off.x > off.y && off.x > off.z) cell.x = -cell.y - cell.z;
        else if (off.y > off.z) cell.y = -cell.x - cell.z;
        else cell.z = -cell.x - cell.y;
        float2 local = st - float2(hex * 1.7320508 * (cell.x + cell.y * 0.5), hex * 1.5 * cell.y);
        local = abs(local) / (hex * 0.8660254);
        float edge = max(local.x, local.x * 0.5 + local.y * 0.8660254);
        return float3(edge, 0.0, max(abs(cell.x), max(abs(cell.y), abs(cell.z))));
    }

    void Paint(Varyings input, out float3 albedo, out float3 normal, out float smoothness, out float3 glow)
    {
        float3 p = GetAbsolutePositionWS(input.positionRWS) - _BoardOrigin.xyz;
        float3 dx3 = ddx(p), dy3 = ddy(p);
        float3 n = normalize(input.normalWS);
        glow = 0.0;

        if (_Built > 0.5)
        {
            // Timber, stone and earthworks: their own color, with grain and wear from the ground materials.
            float3 grain = 0.5;
            float2 bump = 0.0;
            if (_Has.w > 0.5)
            {
                Ground face = RockFace(p * 1.9, dx3 * 1.9, dy3 * 1.9, n);
                grain = dot(face.color, float3(0.3, 0.59, 0.11)) * 2.4;
                bump = face.bump;
            }
            albedo = input.color.rgb * lerp(1.0, grain, 0.55);
            normal = normalize(n + float3(bump.x, 0.0, bump.y) * 0.5);
            smoothness = 0.12;
            float cover = saturate(_Snow * 1.4 - 0.2) * smoothstep(0.55, 0.85, normal.y);
            albedo = lerp(albedo, float3(0.78, 0.81, 0.86), cover);
            return;
        }

        float2 st = p.xz, dx = dx3.xz, dy = dy3.xz;
        float shore = input.color.r, road = input.color.g, forest = input.color.b;
        float beyond = input.place.x, damp = input.place.y, stony = input.place.z, bank = input.place.w;
        float broad = Patchy(st * 0.034), patches = Patchy(st * 0.13 + 7.0), flecks = Patchy(st * 0.57 + 3.0);
        Scatter scatter = ScatterAt(st);

        // The ground of the biome.
        Ground g;
        float size = rcp(max(_Slices.z, 0.01));
        g.color = 0.35;
        g.bump = 0.0;
        g.height = 0.5;
        g.smoothness = 0.08;
        if (_Has.x > 0.5) g.color = PATCHED(_BiomeAlbedo, st * size, _Slices.x, dx * size, dy * size, scatter).rgb;
        if (_Has.y > 0.5) g.bump = UnpackNormal(PATCHED(_BiomeNormal, st * size, _Slices.x, dx * size, dy * size, scatter)).xy;
        if (_Has.z > 0.5) g.height = PATCHED(_BiomeHeight, st * size, _Slices.x, dx * size, dy * size, scatter).r;
        g.color *= _Tint.rgb;
        float3 palette = _Has.x > 0.5 ? SAMPLE_TEXTURE2D_ARRAY_LOD(_BiomeAlbedo, sampler_BiomeAlbedo, st * 0.02, _Slices.x, 7).rgb * _Tint.rgb : _Tint.rgb;
        if (_Glow.a > 0.0) glow = PATCHED(_BiomeEmissive, st * size, _Slices.x, dx * size, dy * size, scatter).rgb * _Glow.rgb * _Glow.a;

        float rock = 0.0;
        if (_Has.w > 0.5)
        {
            float second = smoothstep(0.47, 0.6, broad * 0.6 + patches * 0.4) * _Amounts.x;
            [branch] if (second > 0.01 && _Layers.x >= 0.0)
            {
                Ground layer = ReadLayer(_Layers.x, st, dx, dy, scatter);
                layer.color = InPalette(layer.color, palette, 0.55);
                Lay(g, layer, second * 0.85);
            }
            float detail = smoothstep(0.53, 0.66, patches * 0.6 + flecks * 0.4) * _Amounts.y;
            [branch] if (detail > 0.01 && _Layers.y >= 0.0)
            {
                Ground layer = ReadLayer(_Layers.y, st + 3.1, dx, dy, scatter);
                layer.color = InPalette(layer.color, palette, 0.4);
                Lay(g, layer, detail * 0.7);
            }
            float litter = smoothstep(0.16, 0.5, forest + (patches - 0.5) * 0.35) * _Amounts.z;
            [branch] if (litter > 0.01)
            {
                Ground layer = ReadLayer(3.0, st, dx, dy, scatter);
                layer.color = InPalette(layer.color, palette, 0.45) * 0.92;
                Lay(g, layer, litter * 0.9);
            }
            float gravel = smoothstep(0.36, 0.7, stony * 0.75 + (flecks - 0.5) * 0.9 + (patches - 0.5) * 0.9) * 0.75;
            [branch] if (gravel > 0.01)
            {
                Ground layer = ReadLayer(4.0, st, dx, dy, scatter);
                layer.color = InPalette(layer.color, palette, 0.55);
                Lay(g, layer, gravel);
            }

            // Wheels and feet wear a track into the ground.
            float track = smoothstep(0.22, 0.75, road + (flecks - 0.5) * 0.45);
            [branch] if (track > 0.01)
            {
                Ground layer = ReadLayer(1.0, st, dx, dy, scatter);
                layer.color *= 1.18;
                Lay(g, layer, track * 0.94);
            }
            [branch] if (shore > 0.005)
            {
                float ragged = smoothstep(0.12, 0.6, shore + (patches - 0.5) * 0.4);
                float layerIndex = bank > 0.05 ? _Layers.w : _Layers.z;
                [branch] if (layerIndex >= 0.0 && ragged > 0.01)
                {
                    Ground layer = ReadLayer(layerIndex, st, dx, dy, scatter);
                    layer.color *= _ShoreTint.rgb;
                    Lay(g, layer, ragged);
                }
            }
            // Nothing grows on steep faces.
            rock = smoothstep(0.86, 0.70, n.y + (patches - 0.5) * 0.14 + (flecks - 0.5) * 0.06);
            [branch] if (rock > 0.005)
            {
                Ground face = RockFace(p, dx3, dy3, n);
                face.color = lerp(face.color, InPalette(face.color, palette, 1.0), 0.22) * (1.0 + 0.09 * sin(p.y * 5.2 + patches * 5.0));
                Lay(g, face, rock);
            }
        }

        // Wet ground is darker and shines.
        float wet = shore * (1.0 - smoothstep(0.02, 0.42, p.y - _Board.w));
        g.color *= 1.0 - 0.42 * wet;
        g.smoothness = lerp(g.smoothness, 0.62, wet * 0.8);
        float mud = smoothstep(0.35, 0.8, damp) * (1.0 - bank);
        g.color *= 1.0 - 0.22 * mud;
        g.smoothness = lerp(g.smoothness, 0.5, mud * 0.6);

        // Slow variation, so large meadows never look like one flat color.
        float macro = Noise(st * 0.017 + 19.0) * 0.6 + broad * 0.4;
        g.color *= 1.0 + (macro - 0.5) * 0.34;
        float gray = dot(g.color, float3(0.2126, 0.7152, 0.0722));
        g.color = lerp(gray.xxx, g.color, 1.0 + (Noise(st * 0.024 + 63.0) - 0.5) * 0.3);

        normal = normalize(n + float3(g.bump.x, 0.0, g.bump.y) * 1.05);
        float snow = saturate(_Snow * 1.5 - 0.25 + (g.height - 0.5) * -0.6 + (patches - 0.5) * 0.4) * smoothstep(0.62, 0.86, normal.y) * (1.0 - wet) * (1.0 - 0.5 * road);
        g.color = lerp(g.color, float3(0.80, 0.83, 0.88), snow);
        normal = normalize(lerp(normal, n, snow * 0.6));
        glow *= (1.0 - rock) * (1.0 - snow);
        albedo = g.color;
        smoothness = g.smoothness;
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }
            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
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
            #include "../../Shaders/SceneLight.hlsl"

            float4 _LandHaze;
            float4 _LandHazeColor;

            float4 frag(Varyings input) : SV_Target
            {
                float3 albedo, normal, glow;
                float smoothness;
                Paint(input, albedo, normal, smoothness, glow);
                float3 meshNormal = normalize(input.normalWS);
                float3 position = GetAbsolutePositionWS(input.positionRWS);
                float3 V = normalize(_WorldSpaceCameraPos - position);

                float3 toSun = normalize(SceneSunDirection());
                float3 sun = SceneSunColor() * SceneSunShadow(input.positionCS, input.positionRWS, meshNormal, _ShadowStrength);
                float hollow = _Built > 0.5 ? 1.0 : lerp(0.62, 1.0, input.color.a);
                float contact = 1.0 - LOAD_TEXTURE2D_X(_AmbientOcclusionTexture, uint2(input.positionCS.xy)).x;
                float facing = saturate((dot(normal, toSun) + 0.08) / 1.08);
                float3 light = SceneSky(normal) * hollow * contact + facing * sun * lerp(1.0, hollow * contact, 0.4);
                float3 color = albedo * min(light, 2.5);

                // Damp ground and wet sand catch the light.
                float roughness = max(1.0 - smoothness, 0.1);
                roughness *= roughness;
                float3 h = normalize(toSun + V);
                float nl = saturate(dot(normal, toSun)), nv = max(dot(normal, V), 0.05);
                float shine = DV_SmithJointGGX(saturate(dot(normal, h)), nl, nv, max(roughness, 0.09)) * (0.04 + 0.96 * pow(1.0 - saturate(dot(toSun, h)), 5.0)) * PI * nl;
                color += min(shine, 2.0) * sun * hollow * 0.8;
                color += (0.04 + max(smoothness - 0.04, 0.0) * pow(1.0 - saturate(nv), 5.0)) * smoothness * 1.6 * SceneSky(float3(0.0, 1.0, 0.0)) * hollow * contact;
                color += glow;

                if (_Built < 0.5)
                {
                    // A thin grid on the board. Beyond it the land is a little paler, so the field of battle stands out.
                    float3 hex = HexAt(position.xz - _BoardOrigin.xz);
                    float onBoard = step(hex.z, _Board.x + 0.5);
                    float width = max(fwidth(hex.x), 0.0001);
                    float lineAt = smoothstep(0.985 - width * 1.4, 0.985, hex.x);
                    color *= 1.0 - lineAt * _Board.z * onBoard;
                    float far = saturate(input.place.x / 26.0);
                    float gray = dot(color, float3(0.2126, 0.7152, 0.0722));
                    color = lerp(color, lerp(gray.xxx, color, 0.8) * 0.93, far);
                }

                if (_LandHaze.z > 0.0)
                {
                    float distanceToEye = max(0.0, distance(_WorldSpaceCameraPos, position) - 1.15 * abs(_WorldSpaceCameraPos.y - position.y));
                    float haze = smoothstep(_LandHaze.x, max(_LandHaze.x + 0.01, _LandHaze.y), distanceToEye);
                    float gray = dot(color, float3(0.2126, 0.7152, 0.0722));
                    color = lerp(lerp(color, gray.xxx, haze * _LandHaze.w), _LandHazeColor.rgb, haze * _LandHaze.z);
                }
                return float4(color, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            Cull Back
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.high-definition-config/Runtime/ShaderConfig.cs.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Material.hlsl"
            float4 frag(Varyings input) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthForwardOnly"
            Tags { "LightMode" = "DepthForwardOnly" }
            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #define SHADERPASS SHADERPASS_DEPTHNORMALS_ONLY
            #define SHADEROPTIONS_SHADOW_ALGORITHM SHADOW_ALGORITHM_CLASSIC
            #define PUNCTUAL_SHADOW_MEDIUM
            #define DIRECTIONAL_SHADOW_MEDIUM
            #define AREA_SHADOW_MEDIUM
            #include "Packages/com.unity.render-pipelines.high-definition-config/Runtime/ShaderConfig.cs.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Material.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Lighting/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Lighting/LightLoop/LightLoopDef.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Lit/Lit.hlsl"

            float4 frag(Varyings input) : SV_Target0
            {
                NormalData normalData;
                normalData.normalWS = normalize(input.normalWS);
                normalData.perceptualRoughness = 0.9;
                float4 normalBuffer;
                EncodeIntoNormalBuffer(normalData, normalBuffer);
                return normalBuffer;
            }
            ENDHLSL
        }
        // No MotionVectors pass, for the same reason as in BiomeTerrainHDRP.
    }
    Fallback Off
}
