#ifndef MENU_PLANET_GLOBE_INCLUDED
#define MENU_PLANET_GLOBE_INCLUDED

// Pictures that are wrapped around the planet in the menu: longitude to the right, the south pole at the bottom.

float2 GlobeUV(float3 direction)
{
    return float2(atan2(direction.z, direction.x) / (2.0 * PI) + 0.5, asin(clamp(direction.y, -1.0, 1.0)) / PI + 0.5);
}

// The step from one pixel to the next must not jump across the seam, or a line of wrong mip levels shows up there.
float2 GlobeStep(float2 change)
{
    change.x -= round(change.x);
    return change;
}

#define SAMPLE_GLOBE(tex, samp, uv) SAMPLE_TEXTURE2D_GRAD(tex, samp, uv, GlobeStep(ddx(uv)), GlobeStep(ddy(uv)))

// How much daylight reaches a place: full at noon, soft at the edge of the night.
float GlobeDay(float3 direction, float3 sun)
{
    return smoothstep(-0.10, 0.22, dot(direction, sun));
}

#endif
