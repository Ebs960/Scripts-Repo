using System;
using System.Collections.Generic;
using UnityEngine;

public enum WeatherKind
{
    Clear,
    SpringRain,
    Blizzard,
}

/// <summary>
/// Weather that lies over a whole world for some turns. Each turn of spring may bring rain: the ground turns soft, so everyone on
/// foot loses a point of movement, and more grows to be gathered. Each turn of winter may bring a blizzard: where snow falls
/// everything that makes winter hard gets worse, and the world turns dark.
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

    /// <summary>For every turn of spring anew.</summary>
    public const float RainChance = 0.35f;
    private const int RainMovementLoss = 1, RainForageFood = 1;
    /// <summary>For every turn of winter anew.</summary>
    public const float BlizzardChance = 0.10f;
    private const int BlizzardMovementLoss = 1, BlizzardAttrition = 2, BlizzardCold = 2;
    private const float BlizzardFoodLoss = 0.25f, BlizzardDarkness = 0.9f;

    private static readonly List<Spell> spells = new List<Spell>();
    private static readonly Dictionary<int, int> plannedSprings = new Dictionary<int, int>();
    private static int round;

    /// <summary>Planet and kind, whenever the weather of a planet turns.</summary>
    public static event Action<int, WeatherKind> Changed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Forget()
    {
        spells.Clear();
        plannedSprings.Clear();
        round = 0;
        Changed = null;
    }

    public static void Clear()
    {
        spells.Clear();
        plannedSprings.Clear();
        round = 0;
    }

    // ---- what the weather is ----

    public static WeatherKind On(int planet) => Find(planet, round, out Spell spell) ? (WeatherKind)spell.kind : WeatherKind.Clear;

    /// <summary>Turns the weather goes on, this one included.</summary>
    public static int TurnsLeft(int planet) => Find(planet, round, out Spell spell) ? spell.from + spell.turns - round : 0;

    private static bool Find(int planet, int at, out Spell found)
    {
        found = default;
        bool any = false;
        foreach (var spell in spells)
        {
            // A blizzard hides the rain of a spring that a crisis has turned into winter.
            if (spell.planet != planet || !spell.Covers(at) || (any && spell.kind <= found.kind)) continue;
            found = spell;
            any = true;
        }
        return any;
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

    /// <summary>Whether enough snow falls on a kind of land for a blizzard to be felt there.</summary>
    public static bool SnowsIn(Biome biome) => WinterSnowEffect.GetBiomeSnowMultiplier(biome) >= 0.3f;

    private static bool BlizzardOn(int planet, HexTileData tile) =>
        tile != null && tile.isLand && On(planet) == WeatherKind.Blizzard && SnowsIn(tile.biome);

    // ---- what it does ----

    /// <summary>Movement points everyone on this ground goes without this turn.</summary>
    public static int MovementLoss(int planet, HexTileData tile) => BlizzardOn(planet, tile) ? BlizzardMovementLoss :
        tile != null && tile.isLand && On(planet) == WeatherKind.SpringRain && RainsIn(tile.biome) ? RainMovementLoss : 0;

    /// <summary>Food a Band finds on top when it forages here.</summary>
    public static int ForageBonus(int planet, HexTileData tile) =>
        tile != null && tile.isLand && On(planet) == WeatherKind.SpringRain && RainsIn(tile.biome) ? RainForageFood : 0;

    /// <summary>Damage of the winter on top, for those without shelter.</summary>
    public static int ExtraAttrition(int planet, HexTileData tile) => BlizzardOn(planet, tile) ? BlizzardAttrition : 0;

    /// <summary>Warmth a Band needs on top.</summary>
    public static int ExtraCold(int planet, HexTileData tile) => BlizzardOn(planet, tile) ? BlizzardCold : 0;

    /// <summary>0..1 share of what a Band forages or fishes that is lost on top of the season.</summary>
    public static float FoodLoss(int planet, HexTileData tile) => BlizzardOn(planet, tile) ? BlizzardFoodLoss : 0f;

    /// <summary>How dark the weather makes the world, 0 to 1. Like the darkness of a crisis.</summary>
    public static float Darkness(int planet) => On(planet) == WeatherKind.Blizzard ? BlizzardDarkness : 0f;

    // ---- when it comes ----

    public static void Plan(int planet, WeatherKind kind, int from, int turns)
    {
        if (turns <= 0) return;
        spells.RemoveAll(s => s.from + s.turns < round); // long over
        spells.Add(new Spell { planet = planet, kind = (int)kind, from = from, turns = turns });
    }

    /// <summary>Called when spring begins on a planet. Every turn of it has its own chance of rain, only the first of a game stays dry.</summary>
    public static void PlanSpring(int planet, int springStart, int springTurns)
    {
        foreach (var spell in spells)
            if (spell.planet == planet && spell.kind == (int)WeatherKind.SpringRain && spell.from + spell.turns > springStart) return; // this spring has its rain
        if (plannedSprings.TryGetValue(planet, out int known) && known == springStart) return; // the dice are only thrown once
        plannedSprings[planet] = springStart;
        for (int turn = Mathf.Max(springStart, 2); turn < springStart + Mathf.Max(1, springTurns); turn++)
            if (UnityEngine.Random.value < RainChance) Plan(planet, WeatherKind.SpringRain, turn, 1);
    }

    /// <summary>Called for every turn of winter as it begins.</summary>
    public static void RollBlizzard(int planet, int turn)
    {
        foreach (var spell in spells)
            if (spell.planet == planet && spell.kind == (int)WeatherKind.Blizzard && spell.Covers(turn)) return;
        if (UnityEngine.Random.value < BlizzardChance) Plan(planet, WeatherKind.Blizzard, turn, 1);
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
            Changed?.Invoke(spell.planet, On(spell.planet));
            if (begins) Announce(spell);
        }
    }

    private static void Announce(Spell spell)
    {
        if (GameManager.Instance == null || GameManager.Instance.currentPlanetIndex != spell.planet || UIManager.Instance == null) return;
        if ((WeatherKind)spell.kind == WeatherKind.SpringRain)
            UIManager.Instance.ShowNotification(
                $"Spring rain. {(spell.turns == 1 ? "This turn" : $"For {spell.turns} turns")} everyone on land has {RainMovementLoss} less movement, and Bands forage {RainForageFood} more food.");
        else if ((WeatherKind)spell.kind == WeatherKind.Blizzard)
            UIManager.Instance.ShowNotification(
                $"A blizzard! Where it snows, everyone has {BlizzardMovementLoss} less movement, the cold hurts more, and Bands need {BlizzardCold} more warmth and find less food this turn.");
    }

    // ---- saved games ----

    public static List<Spell> Capture() => new List<Spell>(spells);

    public static void Restore(List<Spell> saved, int savedRound)
    {
        spells.Clear();
        if (saved != null) spells.AddRange(saved);
        round = savedRound;
        foreach (var spell in spells)
            if (spell.Covers(round)) Changed?.Invoke(spell.planet, On(spell.planet));
    }
}
