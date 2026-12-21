using UnityEngine;

/// <summary>
/// Gathers tactical modifiers for one attack and hands them to <see cref="CombatDamageFormula"/>.
/// Real attacks, previews, AI estimates and auto-resolve all call the same deterministic path.
/// </summary>
public sealed class BattleCombatResolver
{
    private readonly BattleRuleset ruleset;

    public BattleCombatResolver(BattleRuleset ruleset)
    {
        this.ruleset = ruleset;
    }

    public BattleCombatResult Resolve(in BattleCombatContext ctx) => Calculate(ctx);

    /// <summary>Damage is deterministic; the battle random stream is not consumed.</summary>
    public BattleCombatResult Resolve(in BattleCombatContext ctx, BattleDeterministicRandom random) => Calculate(ctx);

    public BattleCombatResult Estimate(in BattleCombatContext ctx) => Calculate(ctx);

    private BattleCombatResult Calculate(in BattleCombatContext ctx)
    {
        CombatDamageInput input = BuildInput(ctx);
        CombatDamageBreakdown breakdown = CombatDamageFormula.Calculate(input);
        bool dead = ctx.Defender.CurrentHealth - breakdown.FinalDamage <= 0;
        return new BattleCombatResult(dead, input, breakdown);
    }

    public CombatDamageInput BuildInput(in BattleCombatContext ctx)
    {
        var attacker = ctx.Attacker.Snapshot;
        var defender = ctx.Defender.Snapshot;
        CombatUnitData attackerData = attacker.UnitData;
        CombatUnitData defenderData = defender.UnitData;
        var abilities = ctx.Attacker.Abilities;

        // Special attacks carry no weapon of their own; they are delivered with the unit's weapon of that mode.
        TacticalWeaponProfile weapon = ctx.Weapon ?? attacker.FindWeapon(ctx.IsRanged);
        EquipmentData equipment = weapon?.equipment;
        var ammunition = ctx.IsRanged ? attacker.GetAmmunition(weapon) : null;
        UnitAttackBreakdown attack = ctx.IsRanged ? attacker.RangedAttackBreakdown : attacker.MeleeAttackBreakdown;
        UnitDefenseBreakdown defense = defender.DefenseBreakdown;

        GetTargetedModifiers(ctx, equipment, out float attackAdd, out float attackPct, out float defenseAdd, out float defensePct);

        var input = CombatDamageInput.Create();
        input.BaseAttack = attack.BaseAttack;
        input.WeaponAttack = GetWeaponAttack(equipment, ctx.IsRanged, ctx.Defender.Domain);
        input.AmmunitionDamage = ammunition != null ? ammunition.damage : 0f;
        input.FlatAttackModifiers = attack.FlatModifiers + attackAdd;
        foreach (var status in ctx.Attacker.StatusEffects)
            if (status != null && status.Type == BattleStatusEffectType.Suppressed)
                input.FlatAttackModifiers -= status.Magnitude;

        float extraFlankingBonus = attackerData != null ? attackerData.flankingBonusPercent : 0f;
        float flankMul = 1f + ((0.05f + extraFlankingBonus) * Mathf.Max(0, ctx.FlankingCount));
        float chargeMul = ctx.IsMelee && !ctx.IsCounterAttack && ctx.Attacker.HasMoved && attackerData != null
            && !BattleUniqueAbilityRules.SuppressesCharge(ctx)
            ? 1f + Mathf.Max(0f, attackerData.chargeBonusPercent) : 1f;
        input.AttackMultiplier = attack.Multiplier
            * Mathf.Max(0f, 1f + attackPct)
            * (weapon != null ? Mathf.Max(0.01f, weapon.attackMultiplier) : 1f)
            * (ctx.AttackerElevation > ctx.DefenderElevation ? ruleset.highGroundAttackMultiplier : 1f)
            * flankMul * chargeMul * ctx.Attacker.CommanderAttackMultiplier
            * BattleUniqueAbilityRules.GetAttackMultiplier(ctx);

        input.WeaponArmorPenetration = equipment != null ? equipment.armorPenetration : 0f;
        input.AmmunitionArmorPenetration = ammunition != null ? ammunition.armorPenetration : 0f;
        input.BonusArmorPenetration = attackerData == null ? 0f
            : ctx.IsRanged ? attackerData.baseRangedArmorPenetration : attackerData.baseMeleeArmorPenetration;

        input.InnateDefense = defense.Innate;
        input.BodyArmorDefense = defense.BodyArmor;
        input.ShieldDefense = defense.Shield;
        input.OtherFlatDefense = defense.OtherFlat + defenseAdd;
        foreach (var status in ctx.Defender.StatusEffects)
            if (status != null && status.Type == BattleStatusEffectType.Suppressed)
                input.OtherFlatDefense -= status.Magnitude * 0.5f;

        float coverMul = ctx.DefenderHasHardCover ? ruleset.hardCoverDefenseMultiplier
            : ctx.DefenderHasSoftCover ? ruleset.softCoverDefenseMultiplier : 1f;
        input.DefenseMultiplier = defense.Multiplier
            * Mathf.Max(0f, 1f + defensePct)
            * (ctx.DefenderElevation > ctx.AttackerElevation ? ruleset.highGroundDefenseMultiplier : 1f)
            * coverMul
            * (ctx.DefenderIsDefending ? ruleset.defendMultiplier : 1f)
            * (ctx.DefenderIsExposed ? ruleset.exposedDefenseMultiplier : 1f)
            * ctx.Defender.CommanderDefenseMultiplier
            * BattleUniqueAbilityRules.GetDefenseMultiplier(ctx);

        // Unique abilities ignore shields or total defense on their own terms, separately from armor penetration.
        if (abilities != null)
        {
            input.IgnoredShieldDefenseFraction = abilities.ignoredShieldDefensePercent;
            input.IgnoredTotalDefenseFraction = abilities.ignoredTargetDefensePercent;
        }

        float finalMultiplier = ctx.AttackProfile != null ? Mathf.Max(0f, ctx.AttackProfile.damageMultiplier) : 1f;
        if (!ctx.IsCounterAttack && attackerData != null)
        {
            if (ctx.Attacker.UsesStationaryVolley(ctx.IsRanged, ctx.AttackProfile != null))
                finalMultiplier *= attackerData.stationaryVolleyDamageMultiplier;
            if (ctx.IsMelee && ctx.Attacker.CanUseFollowUpMelee)
                finalMultiplier *= attackerData.followUpMeleeDamageMultiplier;
        }
        if (ctx.IsRanged && defenderData != null)
        {
            finalMultiplier *= defenderData.incomingRangedDamageMultiplier;
            if (ctx.DefenderIsDefending) finalMultiplier *= defenderData.defendingRangedDamageMultiplier;
        }
        input.FinalDamageMultiplier = finalMultiplier * BattleUniqueAbilityRules.GetFinalDamageMultiplier(ctx);
        return input;
    }

    // Bonuses that only apply against this opponent: the unit's "Bonuses Against" lists, plus
    // technology, ability and weapon modifiers filtered by target.
    private static void GetTargetedModifiers(in BattleCombatContext ctx, EquipmentData equipment,
        out float attackAdd, out float attackPct, out float defenseAdd, out float defensePct)
    {
        attackAdd = attackPct = defenseAdd = defensePct = 0f;
        var attacker = ctx.Attacker.Snapshot;
        var defender = ctx.Defender.Snapshot;
        if (attacker.UnitData != null && defender.UnitData != null)
        {
            attackAdd += attacker.UnitData.GetFlatAttackBonusAgainst(defender.UnitData);
            attackPct += attacker.UnitData.GetPercentAttackBonusAgainst(defender.UnitData);
            defenseAdd += defender.UnitData.GetFlatDefenseBonusAgainst(attacker.UnitData);
            defensePct += defender.UnitData.GetPercentDefenseBonusAgainst(attacker.UnitData);
        }

        if (attacker.SourceUnit == null || defender.SourceUnit == null) return;
        attacker.SourceUnit.GetTargetedAttackModifiers(defender.SourceUnit, equipment, ctx.IsRanged,
            ToTargetDomain(ctx.Defender.Domain), out float sourceAdd, out float sourcePct);
        attackAdd += sourceAdd;
        attackPct += sourcePct;
        defenseAdd += defender.SourceUnit.GetSituationalDefenseAddAgainst(attacker.SourceUnit);
        defensePct += defender.SourceUnit.GetSituationalDefensePctAgainst(attacker.SourceUnit);
    }

    private static CombatTargetDomain ToTargetDomain(BattleDomain domain) => domain switch
    {
        BattleDomain.NavalSurface => CombatTargetDomain.NavalSurface,
        BattleDomain.Underwater => CombatTargetDomain.Underwater,
        BattleDomain.Air => CombatTargetDomain.Air,
        BattleDomain.Orbit => CombatTargetDomain.Space,
        BattleDomain.Space => CombatTargetDomain.Space,
        _ => CombatTargetDomain.Ground,
    };

    /// <summary>Attack contributed by the weapon making this attack. Held but unused weapons add nothing.</summary>
    public static float GetWeaponAttack(EquipmentData equipment, bool ranged, BattleDomain target)
    {
        if (equipment == null) return 0f;
        float bonus = equipment.attackBonus + (ranged ? equipment.rangedAttackBonus : equipment.meleeAttackBonus);
        bonus += target switch
        {
            BattleDomain.Underwater => equipment.underwaterAttackBonus,
            BattleDomain.Air => equipment.airAttackBonus,
            BattleDomain.Orbit => equipment.spaceAttackBonus,
            BattleDomain.Space => equipment.spaceAttackBonus,
            _ => equipment.groundAttackBonus,
        };
        return bonus;
    }
}
