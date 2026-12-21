using System;

/// <summary>Every input of one ordinary unit-versus-unit attack. Multipliers default to 1.</summary>
public struct CombatDamageInput
{
    public float BaseAttack;
    public float WeaponAttack;
    public float AmmunitionDamage;
    public float FlatAttackModifiers;
    public float AttackMultiplier;

    public float WeaponArmorPenetration;
    public float AmmunitionArmorPenetration;
    public float BonusArmorPenetration;

    public float InnateDefense;
    public float BodyArmorDefense;
    public float ShieldDefense;
    /// <summary>Non-armor equipment, abilities, technology, terrain and other flat defense.</summary>
    public float OtherFlatDefense;
    public float DefenseMultiplier;

    /// <summary>Fraction of shield defense ignored by a unique ability. Independent of armor penetration.</summary>
    public float IgnoredShieldDefenseFraction;
    /// <summary>Fraction of the target's total defense ignored by a unique ability.</summary>
    public float IgnoredTotalDefenseFraction;

    public float FinalDamageMultiplier;

    public static CombatDamageInput Create() => new CombatDamageInput
    {
        AttackMultiplier = 1f,
        DefenseMultiplier = 1f,
        FinalDamageMultiplier = 1f,
    };
}

public readonly struct CombatDamageBreakdown
{
    public readonly float EffectiveAttack;
    public readonly float TotalArmorPenetration;
    public readonly float ArmorDefenseIgnored;
    public readonly float RemainingArmorDefense;
    public readonly float ShieldDefenseIgnored;
    public readonly float EffectiveDefense;
    /// <summary>Attack minus defense before final multipliers; never negative.</summary>
    public readonly float RawDamage;
    /// <summary>Rounded damage before the minimum is enforced. Zero means the minimum was needed.</summary>
    public readonly int UnclampedDamage;
    public readonly int FinalDamage;
    /// <summary>True when the attack beat the target's defense on its own merits.</summary>
    public readonly bool DefensePenetrated;
    public readonly bool MinimumDamageApplied;

    public CombatDamageBreakdown(float effectiveAttack, float totalArmorPenetration, float armorDefenseIgnored,
        float remainingArmorDefense, float shieldDefenseIgnored, float effectiveDefense, float rawDamage,
        int unclampedDamage, int finalDamage)
    {
        EffectiveAttack = effectiveAttack;
        TotalArmorPenetration = totalArmorPenetration;
        ArmorDefenseIgnored = armorDefenseIgnored;
        RemainingArmorDefense = remainingArmorDefense;
        ShieldDefenseIgnored = shieldDefenseIgnored;
        EffectiveDefense = effectiveDefense;
        RawDamage = rawDamage;
        UnclampedDamage = unclampedDamage;
        FinalDamage = finalDamage;
        DefensePenetrated = rawDamage > 0f;
        MinimumDamageApplied = unclampedDamage < CombatDamageFormula.MinimumDamage;
    }
}

/// <summary>
/// The single authoritative damage calculation for ordinary unit-versus-unit attacks: straight
/// subtraction, flat armor penetration against body armor only, and a minimum of 1 damage applied
/// once per executed attack. Callers decide whether an attack executes at all; missed, cancelled
/// and invalid attacks never reach this method. Has no Unity dependency so the tactical resolver,
/// previews, AI, auto-resolve and the balance audit all share it.
/// </summary>
public static class CombatDamageFormula
{
    public const int MinimumDamage = 1;

    public static CombatDamageBreakdown Calculate(in CombatDamageInput input)
    {
        float attack = (input.BaseAttack + input.WeaponAttack + input.AmmunitionDamage + input.FlatAttackModifiers)
            * Math.Max(0f, input.AttackMultiplier);
        attack = Math.Max(0f, attack);

        float penetration = Math.Max(0f, input.WeaponArmorPenetration)
            + Math.Max(0f, input.AmmunitionArmorPenetration)
            + Math.Max(0f, input.BonusArmorPenetration);

        // Penetration can only remove armor that exists; it never turns into bonus damage.
        float armor = Math.Max(0f, input.BodyArmorDefense);
        float armorIgnored = Math.Min(armor, penetration);
        float remainingArmor = armor - armorIgnored;

        float shield = Math.Max(0f, input.ShieldDefense);
        float shieldIgnored = shield * Clamp01(input.IgnoredShieldDefenseFraction);

        float defense = input.InnateDefense + remainingArmor + (shield - shieldIgnored) + input.OtherFlatDefense;
        defense = Math.Max(0f, defense) * Math.Max(0f, input.DefenseMultiplier)
            * (1f - Clamp01(input.IgnoredTotalDefenseFraction));

        float raw = Math.Max(0f, attack - defense);
        int unclamped = RoundToInt(raw * Math.Max(0f, input.FinalDamageMultiplier));
        int final = Math.Max(MinimumDamage, unclamped);
        return new CombatDamageBreakdown(attack, penetration, armorIgnored, remainingArmor, shieldIgnored,
            defense, raw, unclamped, final);
    }

    /// <summary>Convenience overload for callers that only have aggregate attack and defense.</summary>
    public static int Calculate(float attack, float defense)
    {
        var input = CombatDamageInput.Create();
        input.BaseAttack = attack;
        input.InnateDefense = defense;
        return Calculate(input).FinalDamage;
    }

    /// <summary>Successful attacks needed to bring a full-health target to zero.</summary>
    public static int AttacksToDefeat(int damagePerAttack, int targetHealth)
    {
        if (targetHealth <= 0) return 0;
        int damage = Math.Max(MinimumDamage, damagePerAttack);
        return (targetHealth + damage - 1) / damage;
    }

    // Matches UnityEngine.Mathf.RoundToInt (round half to even).
    private static int RoundToInt(float value) => (int)Math.Round((double)value);

    private static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;
}
