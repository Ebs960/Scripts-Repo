using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>One building that a city can be made of.</summary>
public sealed class CityPiece
{
    public Mesh near, far;
    public Matrix4x4 nearPose, farPose;
    public Material material;
    public CityVisualSize source;       // the model it was cut from
    public Vector2 size;        // width along the street and depth, an average house is 1
    public float height;

    /// <summary>Reads a part by name, with its simple version for a distant camera next to it.</summary>
    internal static CityPiece From(GameObject file, string name, Material material)
    {
        MeshFilter part = null, simple = null;
        foreach (var found in file.GetComponentsInChildren<MeshFilter>(true))
        {
            if (found.name == name) part = found;
            else if (found.name == name + " far") simple = found;
        }
        return part != null && part.sharedMesh != null ? new CityPiece(file, part, simple != null && simple.sharedMesh != null ? simple : part, material) : null;
    }

    internal CityPiece() { }

    internal CityPiece(GameObject file, MeshFilter part, MeshFilter simple, Material material)
    {
        var root = file.transform.worldToLocalMatrix;
        near = part.sharedMesh;
        nearPose = root * part.transform.localToWorldMatrix;
        far = simple.sharedMesh;
        farPose = root * simple.transform.localToWorldMatrix;
        this.material = material;
        var all = nearPose.MultiplyVector(near.bounds.size);
        size = new Vector2(Mathf.Abs(all.x), Mathf.Abs(all.z));
        height = Mathf.Abs(all.y);
    }

    internal void Resize(float by)
    {
        nearPose = Matrix4x4.Scale(Vector3.one * by) * nearPose;
        farPose = Matrix4x4.Scale(Vector3.one * by) * farPose;
        size *= by;
        height *= by;
    }
}

/// <summary>
/// The separate houses and great buildings of one era and culture. They were cut out of the village, town and city models, and
/// still use the materials of those models. The files are in Resources/City Kits and are named after the models without their size.
/// </summary>
public sealed class CityKit
{
    private static readonly Dictionary<string, CityKit> loaded = new Dictionary<string, CityKit>();

    public readonly List<CityPiece> houses = new List<CityPiece>();
    public readonly CityVisualPeriod period;
    public readonly string culture;
    private readonly Dictionary<CityLandmark, List<CityPiece>> landmarks = new Dictionary<CityLandmark, List<CityPiece>>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Forget() => loaded.Clear();

    /// <summary>The kit for the newest era up to this one that has models, or null if the civilization has none.</summary>
    public static CityKit For(CivData civ, CityVisualPeriod period)
    {
        if (civ == null || civ.cityVisuals == null) return null;
        for (int era = (int)period; era >= 0; era--)
        {
            foreach (var set in civ.cityVisuals)
            {
                if (set == null || (int)set.period != era) continue;
                var kit = For(set);
                if (kit != null) return kit;
            }
        }
        return null;
    }

    public static CityKit For(CityVisualSet set)
    {
        var model = set.townPrefab != null ? set.townPrefab : set.villagePrefab != null ? set.villagePrefab : set.cityPrefab;
        if (model == null) return null;
        string name = NameFor(model.name);
        if (loaded.TryGetValue(name, out var kit)) return kit;
        var file = Resources.Load<GameObject>("City Kits/" + name);
        kit = file != null ? new CityKit(file, set, name) : null;
        if (kit != null && kit.houses.Count == 0) kit = null;
        return loaded[name] = kit;
    }

    /// <summary>"Medieval Town (Western)" belongs to the kit "Medieval Western".</summary>
    internal static string NameFor(string model)
    {
        var words = model.Split(new[] { ' ', '(', ')', '_' }, StringSplitOptions.RemoveEmptyEntries);
        return string.Join(" ", Array.FindAll(words, word => !Enum.IsDefined(typeof(CityVisualSize), word)));
    }

    private CityKit(GameObject file, CityVisualSet set, string name)
    {
        // The name starts with the era of the models, which can be older than the era of the set.
        int space = name.IndexOf(' ');
        if (space < 0 || !Enum.TryParse(name.Substring(0, space), out period)) period = set.period;
        culture = name.Substring(space + 1);
        var far = new Dictionary<string, MeshFilter>();
        var parts = file.GetComponentsInChildren<MeshFilter>(true);
        foreach (var part in parts)
        {
            if (part.name.EndsWith(" far", StringComparison.Ordinal)) far[part.name.Substring(0, part.name.Length - 4)] = part;
        }
        foreach (var part in parts)
        {
            // The name of a part says what it is and which model it was cut from: "House 03 Town", "Temple 00 City".
            var words = part.name.Split(' ');
            if (words.Length != 3 || part.sharedMesh == null || !Enum.TryParse(words[2], out CityVisualSize source)) continue;
            var material = MaterialOf(set.GetPrefab(source));
            if (material == null) continue;
            var simple = far.TryGetValue(part.name, out var found) && found.sharedMesh != null ? found : part;
            var piece = new CityPiece(file, part, simple, material) { source = source };
            if (Enum.TryParse(words[0], out CityLandmark kind))
            {
                if (!landmarks.TryGetValue(kind, out var all)) landmarks[kind] = all = new List<CityPiece>();
                all.Add(piece);
            }
            else houses.Add(piece);
        }
        Measure();
    }

    /// <summary>Makes an average house one unit wide, in whatever units the file was imported.</summary>
    private void Measure()
    {
        if (houses.Count == 0) return;
        float side = 0f;
        foreach (var house in houses) side += Mathf.Sqrt(Mathf.Max(1e-9f, house.size.x * house.size.y)) / houses.Count;
        var all = new List<CityPiece>(houses);
        foreach (var kind in landmarks.Values) all.AddRange(kind);
        foreach (var piece in all) piece.Resize(1f / side);
    }

    private static Material MaterialOf(GameObject model)
    {
        var renderer = model != null ? model.GetComponentInChildren<MeshRenderer>(true) : null;
        return renderer != null ? renderer.sharedMaterial : null;
    }

    /// <summary>
    /// The house that fits this plot, and the scale it needs to fill it. The same roll always gives the same house. Houses from a
    /// village, town or city model go first where that style is asked for.
    /// </summary>
    public CityPiece HouseFor(float width, float depth, CityVisualSize style, int roll, out float scale)
    {
        CityPiece best = null;
        float bestScale = 1f, bestScore = float.MaxValue;
        for (int i = 0; i < houses.Count; i++)
        {
            var house = houses[i];
            float fit = Mathf.Min(width / house.size.x, depth / house.size.y);
            float empty = 1f - house.size.x * fit / width + Mathf.Abs(Mathf.Log(fit));
            float luck = Mathf.Repeat(Mathf.Sin(roll * 12.9898f + i * 78.233f) * 437.585f, 1f);
            float score = empty * 1.2f + luck + (house.source == style ? 0f : 1.6f);
            if (score >= bestScore) continue;
            bestScore = score;
            bestScale = Mathf.Clamp(fit, .7f, 1.25f);
            best = house;
        }
        scale = bestScale;
        return best;
    }

    /// <summary>The model for the n-th great building of a kind. A culture without one of its own kind uses another great building.</summary>
    public CityPiece Landmark(CityLandmark kind, int number, out bool again)
    {
        if (!landmarks.TryGetValue(kind, out var all))
        {
            foreach (var other in landmarks.Values) { all = other; break; }
        }
        again = false;
        if (all == null || all.Count == 0) return null;
        again = number >= all.Count;
        return all[number % all.Count];
    }
}
