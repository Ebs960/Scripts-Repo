using System.Collections.Generic;
using UnityEngine;

/// <summary>What stands around a city, from the weakest to the strongest.</summary>
public enum CityWall
{
    None,
    Palisade,
    Earth,
    Stone,
    GreatStone
}

/// <summary>
/// The wall, tower and gate of one kind of city wall. The files are in Resources/City Walls and are named kind, era and culture:
/// "GreatStone Medieval Western". A file without an era is for every era that has none of its own.
/// </summary>
public sealed class CityWallKit
{
    /// <summary>Length of one piece of wall on the map, when an average house is 1 wide. Smaller is also lower and thinner.</summary>
    public const float Length = 1.25f;

    private static readonly Dictionary<string, CityWallKit> loaded = new Dictionary<string, CityWallKit>();

    public readonly CityPiece wall, tower, gate;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Forget() => loaded.Clear();

    /// <summary>The newest walls a culture had in this era, or null when there is no model for them.</summary>
    public static CityWallKit For(CityWall kind, CityKit houses)
    {
        if (kind == CityWall.None || houses == null) return null;
        for (int era = (int)houses.period; era >= 0; era--)
        {
            var kit = Load(kind + " " + (CityVisualPeriod)era + " " + houses.culture);
            if (kit != null) return kit;
        }
        return Load(kind + " " + houses.culture);
    }

    private static CityWallKit Load(string name)
    {
        if (loaded.TryGetValue(name, out var kit)) return kit;
        var file = Resources.Load<GameObject>("City Walls/" + name);
        var material = file != null ? Resources.Load<Material>("City Walls/City Walls") : null;
        kit = material != null ? new CityWallKit(file, material) : null;
        if (kit != null && (kit.wall == null || kit.tower == null || kit.gate == null)) kit = null;
        return loaded[name] = kit;
    }

    private CityWallKit(GameObject file, Material material)
    {
        wall = CityPiece.From(file, "Wall", material);
        tower = CityPiece.From(file, "Tower", material);
        gate = CityPiece.From(file, "Gate", material);
        if (wall == null || tower == null || gate == null) return;
        float scale = Length / wall.size.x;
        wall.Resize(scale);
        tower.Resize(scale);
        gate.Resize(scale);
    }
}
