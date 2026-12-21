/// <summary>A unit's attack of one type, split so the active weapon can be added exactly once.</summary>
public struct UnitAttackBreakdown
{
    /// <summary>The unit's innate attack stat.</summary>
    public float BaseAttack;
    /// <summary>Abilities, non-weapon equipment and flat technology/civilization bonuses. Excludes held weapons.</summary>
    public float FlatModifiers;
    /// <summary>Percentage bonuses, fatigue and upkeep penalties combined.</summary>
    public float Multiplier;

    public float Total => (BaseAttack + FlatModifiers) * Multiplier;

    public static UnitAttackBreakdown Empty => new UnitAttackBreakdown { Multiplier = 1f };
}

/// <summary>
/// A unit's defense split by source. Only <see cref="BodyArmor"/> can be reduced by armor
/// penetration; every flat value is expressed before the multipliers are applied.
/// </summary>
public struct UnitDefenseBreakdown
{
    public float Innate;
    public float BodyArmor;
    public float Shield;
    public float OtherEquipment;
    /// <summary>Abilities and active status effects.</summary>
    public float Ability;
    public float TechnologyAndCivilization;
    public float Terrain;

    /// <summary>Technology, civilization and aura percentages, fatigue and upkeep penalties.</summary>
    public float StrategicMultiplier;
    public float TerrainMultiplier;
    public float FortificationMultiplier;

    public float OtherFlat => OtherEquipment + Ability + TechnologyAndCivilization + Terrain;
    public float Multiplier => StrategicMultiplier * TerrainMultiplier * FortificationMultiplier;
    public float Total => System.Math.Max(0f, Innate + BodyArmor + Shield + OtherFlat) * Multiplier;

    public static UnitDefenseBreakdown Empty => new UnitDefenseBreakdown
    {
        StrategicMultiplier = 1f,
        TerrainMultiplier = 1f,
        FortificationMultiplier = 1f,
    };
}
