using System;
using System.Collections.Generic;
using UnityEngine;

public enum WeatherKind
{
    Clear,
    SpringRain,
}

/// <summary>
/// Weather that lies over a whole world for some turns. For now there is one kind: in most years it rains for two turns in
/// spring. The ground turns soft, so everyone on foot loses a point of movement, and more grows to be gathered.
/// New kinds need an entry in <see cref="WeatherKind"/>, a turn that calls <see cref="Plan"/> and their effects below.
/// Kept by <see cref="ClimateManager"/>, which also saves it.
/// </summary>
public static class Weather
{
    /// <summary>One stretch of weather: it lasts from a round on for some turns.</summary>
    [Serializable]
    public struct Spell
    {
        public int planet, kind, from, turns;
        public bool Covers(int round) => round >= from && round < from + turns;
    }

    public const float RainChance = 0.8f;
    public const int RainTurns = 2;
    private const int RainMovementLoss = 1, RainForageFood = 1;

    private static readonly List<Spell> spells = new List<Spell>();
    private static int round;

    /// <summary>Planet and kind, whenever the weather of a planet turns.</summary>
    public static event Action<int, WeatherKind> Changed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Forget()
    {
        spells.Clear();
        round = 0;
        Changed = null;
    }

    public static void Clear()
    {
        spells.Clear();
        round = 0;
    }

    // ---- what the weather is ----

    public static WeatherKind On(int planet) => Find(planet, round, out Spell spell) ? (WeatherKind)spell.kind : WeatherKind.Clear;

    /// <summary>Turns the weather goes on, this one included.</summary>
    public static int TurnsLeft(int planet) => Find(planet, round, out Spell spell) ? spell.from + spell.turns - round : 0;

    private static bool Find(int planet, int at, out Spell found)
    {
        foreach (var spell in spells)
            if (spell.planet == planet && spell.Covers(at)) { found = spell; return true; }
        found = default;
        return false;
    }

    /// <summary>Whether rain reaches a kind of land. Deserts, ice and burnt land stay dry.</summary>
    public static bool RainsIn(Biome biome)
    {
        switch (biome)
        {
            case Biome.Temperate: case Biome.Plains: case Biome.Savannah: case Biome.Tropical: case Biome.Swamp: case Biome.Tundra:
            case Biome.Coast: case Biome.Seas: case Biome.Ocean: case Biome.Lake: case Biome.River:
                return true;
            default:
                return false;
        }
    }

    // ---- what it does ----

    /// <summary>Movement points everyone on this ground goes without this turn.</summary>
    public static int MovementLoss(int planet, HexTileData tile) =>
        tile != null && tile.isLand && On(planet) == WeatherKind.SpringRain && RainsIn(tile.biome) ? RainMovementLoss : 0;

    /// <summary>Food a Band finds on top when it forages here.</summary>
    public static int ForageBonus(int planet, HexTileData tile) =>
        tile != null && tile.isLand && On(planet) == WeatherKind.SpringRain && RainsIn(tile.biome) ? RainForageFood : 0;

    // ---- when it comes ----

    public static void Plan(int planet, WeatherKind kind, int from, int turns)
    {
        if (turns <= 0) return;
        spells.RemoveAll(s => s.from + s.turns < round); // long over
        spells.Add(new Spell { planet = planet, kind = (int)kind, from = from, turns = turns });
    }

    /// <summary>Called when spring begins on a planet. The rain can start in any turn of it, but not in the first of a game.</summary>
    public static void PlanSpring(int planet, int springStart, int springTurns)
    {
        foreach (var spell in spells)
            if (spell.planet == planet && spell.kind == (int)WeatherKind.SpringRain && spell.from + spell.turns > springStart) return; // this spring has its rain
        if (UnityEngine.Random.value >= RainChance) return;
        int first = Mathf.Max(springStart, 2), last = Mathf.Max(first, springStart + Mathf.Max(1, springTurns) - 1);
        Plan(planet, WeatherKind.SpringRain, UnityEngine.Random.Range(first, last + 1), RainTurns);
    }

    /// <summary>Called once at the start of every round, before anybody moves.</summary>
    public static void BeginRound(int newRound)
    {
        int before = round;
        round = newRound;
        foreach (var spell in spells.ToArray())
        {
            if (spell.Covers(before) == spell.Covers(newRound)) continue;
            bool begins = spell.Covers(newRound);
            SimulationCacheEpoch.BumpWorld();
            Changed?.Invoke(spell.planet, begins ? (WeatherKind)spell.kind : WeatherKind.Clear);
            if (begins) Announce(spell);
        }
    }

    private static void Announce(Spell spell)
    {
        if (GameManager.Instance == null || GameManager.Instance.currentPlanetIndex != spell.planet || UIManager.Instance == null) return;
        if ((WeatherKind)spell.kind == WeatherKind.SpringRain)
            UIManager.Instance.ShowNotification(
                $"Spring rain. For {spell.turns} turns everyone on land has {RainMovementLoss} less movement, and Bands forage {RainForageFood} more food.");
    }

    // ---- saved games ----

    public static List<Spell> Capture() => new List<Spell>(spells);

    public static void Restore(List<Spell> saved, int savedRound)
    {
        spells.Clear();
        if (saved != null) spells.AddRange(saved);
        round = savedRound;
        foreach (var spell in spells)
            if (spell.Covers(round)) Changed?.Invoke(spell.planet, (WeatherKind)spell.kind);
    }
}
