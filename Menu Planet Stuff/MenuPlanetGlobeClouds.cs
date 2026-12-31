using System;
using System.Collections.Generic;
using System.Threading.Tasks;

/// <summary>The clouds over the planet in the menu: rain belts along the equator and storms that wind up in the middle latitudes.</summary>
public sealed partial class MenuPlanetGlobe
{
    public const int CloudWidth = 1024, CloudHeight = 512;

    /// <summary>Thickness of the clouds, one byte per pixel, from the south pole up.</summary>
    public byte[] clouds;

    private struct Storm { public Vec center; public float reach, twist; }

    private void GatherClouds()
    {
        Reseed(5);
        var storms = new List<Storm>();
        for (int t = 0; t < 60 && storms.Count < 9; t++)
        {
            Vec at = AnyDirection(0.88f);
            if (MathF.Abs(at.y) < 0.40f) continue;
            var storm = new Storm { center = at, reach = Between(0.10f, 0.21f), twist = Between(1.3f, 2.6f) * (at.y > 0f ? -1f : 1f) };
            if (!storms.Exists(s => (s.center - at).Length < (s.reach + storm.reach) * 2.1f)) storms.Add(storm);
        }
        var made = new byte[CloudWidth * CloudHeight];
        Parallel.For(0, CloudHeight, y =>
        {
            float lat = ((y + 0.5f) / CloudHeight - 0.5f) * MathF.PI, c = MathF.Cos(lat), sine = MathF.Sin(lat), away = MathF.Abs(lat);
            for (int x = 0; x < CloudWidth; x++)
            {
                float lon = (x + 0.5f) / CloudWidth * 2f * MathF.PI - MathF.PI;
                Vec d = new Vec(c * MathF.Cos(lon), sine, c * MathF.Sin(lon));
                float stormy = 0f;
                foreach (Storm s in storms)
                {
                    float r = (d - s.center).Length / s.reach;
                    if (r > 2.2f) continue;
                    float pull = MathF.Exp(-r * r * 1.3f);
                    d = Turned(d, s.center, s.twist * pull);
                    stormy = MathF.Max(stormy, pull * (1f - 0.8f * Smooth(0.16f, 0.0f, r)));
                }
                var wind = new Vec(Fbm(d, 2.3f, 2, 90), Fbm(d, 2.3f, 2, 91) * 0.6f, Fbm(d, 2.3f, 2, 92));
                Vec blown = d + wind * 0.13f;
                float bands = 0.34f * Bell((away - 0.08f) / 0.13f) - 0.26f * Bell((away - 0.42f) / 0.16f) + 0.22f * Bell((away - 0.95f) / 0.24f);
                float thick = Fbm(new Vec(blown.x, blown.y * 1.7f, blown.z), 4.2f, 6, 93) + 0.30f * Fbm(blown, 15f, 3, 94) + bands + stormy * 0.38f;
                made[y * CloudWidth + x] = Byte(0.5f + thick * 0.42f);
            }
        });
        clouds = made;
    }

    private static Vec Turned(Vec d, Vec axis, float angle)
    {
        float c = MathF.Cos(angle), s = MathF.Sin(angle);
        return d * c + axis.Cross(d) * s + axis * (axis.Dot(d) * (1f - c));
    }
}
