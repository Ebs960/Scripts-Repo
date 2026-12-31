/// <summary>
/// How much of a world is land, by land preset. The planet in the menu and the real map both follow this.
/// </summary>
public static class WorldLandShare
{
    // In the order of the menu: Archipelago, Islands, Standard, Large Continents, Pangaea, Terrestrial.
    // Pangaea is what the map generator makes on average. The others are set on purpose, and the generator grows land
    // or lays out islands until they are reached.
    private static readonly float[] Shares = { 0.15f, 0.20f, 0.30f, 0.45f, 0.61f, 0.70f };
    private const int Standard = 2, LargeContinents = 3, Terrestrial = 5;

    public static float Of(int landPreset) => Shares[System.Math.Max(0, System.Math.Min(Shares.Length - 1, landPreset))];

    /// <summary>The planet in the menu shows Terrestrial worlds with even less sea, because a globe hides half of its land.</summary>
    public static float OnMenuPlanet(int landPreset) => landPreset == Terrestrial ? 0.88f : Of(landPreset);

    /// <summary>Whether the map generator has to grow its land until the share is reached.</summary>
    public static bool IsEnforced(int landPreset) => landPreset == Standard || landPreset == LargeContinents || landPreset == Terrestrial;

    /// <summary>Tiles of water that stay between two continents when land is grown. One leaves narrow straits with land bridges.</summary>
    public static int Strait(int landPreset) => landPreset == Terrestrial ? 1 : 5;

    /// <summary>How slowly the land of a world grows. The second New World stays small.</summary>
    public static float Reluctance(int world) => world == 2 ? 2.4f : 1f;

    /// <summary>Tiles of open water that stay between the Old World and a New World when land is grown.</summary>
    public static int Ocean(int landPreset) => landPreset == Terrestrial ? 3 : 7;
}
