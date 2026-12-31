#ifndef CAMPAIGN_MAP_TILES_INCLUDED
#define CAMPAIGN_MAP_TILES_INCLUDED

// Marks drawn from the exact hex grid, shared by the land and the water overlay so both look the same.
// map = position measured from the middle of the map.
// lattice: xy = center of tile 0, z = hex radius, w = tiles per row.

TEXTURE2D(_TerritoryMap); // one texel per tile: rgb = color of its owner, a = which of its six edges are borders
float4 _TerritorySize;    // xy = tiles per row and rows; zero while nobody owns land
float _WaterMarkHeight;   // world height of the sheet that carries the marks over water

// 0 in the middle of the tile, 1 on every edge.
float TileEdge(float2 map, int index, float4 lattice)
{
    int width = max(1, (int)(lattice.w + 0.5));
    int row = index / width, column = index - row * width;
    float2 center = lattice.xy + float2((column + 0.5 * (row & 1)) * 1.7320508, row * 1.5) * lattice.z;
    float2 offset = (map - center) / lattice.z;
    float period = width * 1.7320508;
    offset.x = abs(offset.x - round(offset.x / period) * period);
    return max(offset.x, 0.5 * offset.x + 0.8660254 * abs(offset.y)) / 0.8660254;
}

// A fine line on the edge and a soft glow that fades toward the middle. color.a sets the glow.
float4 MarkedTile(float edge, float4 color)
{
    float pixel = max(fwidth(edge), 1e-4);
    float width = max(0.018, 1.7 * pixel);
    float rim = smoothstep(1.0 - width - pixel, 1.0 - width, edge);
    float glow = saturate((edge - 0.5) * 2.0);
    float alpha = max(rim * 0.8, glow * glow * color.a);
    return float4(color.rgb, alpha * (1.0 - smoothstep(1.0, 1.0 + pixel, edge)));
}

// A ribbon along the inside of a civilization's border, with a glow that fades into its land.
float4 TerritoryBorder(float2 map, float4 lattice)
{
    float2 p = (map - lattice.xy) / max(lattice.z, 1e-4);
    float pixel = max(length(ddx(p)), length(ddy(p)));
    int width = (int)_TerritorySize.x, height = (int)_TerritorySize.y;
    if (width < 1 || lattice.z <= 0.0) return 0.0;

    float3 cube;
    cube.xy = float2(p.x / 1.7320508 - p.y / 3.0, p.y / 1.5);
    cube.z = -cube.x - cube.y;
    float3 cell = round(cube), off = abs(cell - cube);
    if (off.x > off.y && off.x > off.z) cell.x = -cell.y - cell.z;
    else if (off.y > off.z) cell.y = -cell.x - cell.z;
    int row = (int)cell.y;
    if (row < 0 || row >= height) return 0.0;
    int column = (int)cell.x + (row - (row & 1)) / 2;
    column -= (int)floor((float)column / width) * width;

    float4 owner = LOAD_TEXTURE2D(_TerritoryMap, int2(column, row));
    int edges = (int)round(owner.a * 255.0);
    if (edges == 0) return 0.0;

    float2 offset = p - float2((cell.x + 0.5 * cell.y) * 1.7320508, cell.y * 1.5);
    float inward = 1.0;
    [unroll]
    for (int d = 0; d < 6; d++)
    {
        float angle = d * 1.04719755;
        if ((edges & (1 << d)) != 0)
            inward = min(inward, 0.8660254 - dot(offset, float2(cos(angle), sin(angle))));
    }
    float ribbon = max(0.06, 2.2 * pixel);
    float soft = max(0.012, pixel);
    float rim = smoothstep(0.0, soft, inward - 0.012) * (1.0 - smoothstep(ribbon, ribbon + soft * 2.0, inward));
    float glow = saturate(1.0 - inward / 0.55);
    return float4(owner.rgb, max(rim * 0.92, glow * glow * 0.38));
}

#endif
