using UnityEngine;

public sealed class BattleCombatResolver
{
    private readonly BattleRuleset ruleset;

    public BattleCombatResolver(BattleRuleset ruleset)
    {
        this.ruleset = ruleset;
    }

    public BattleCombatResult Resolve(in BattleCombatContext ctx)
    {
        return Resolve(ctx, new BattleDeterministicRandom(ctx.RandomSeed));
    }

    public BattleCombatResult Resolve(in BattleCombatContext ctx, BattleDeterministicRandom random)
    {
        float jitter = 0.95f + ((random ?? new BattleDeterministicRandom(ctx.RandomSeed)).NextUnitFloat() * 0.1f);
        return Calculate(ctx, jitter);
    }

    /// <summary>Deterministic midpoint estimate; consumes no battle random state.</summary>
    public BattleCombatResult Estimate(in BattleCombatContext ctx) => Calculate(ctx, 1f);

    private BattleCombatResult Calculate(in BattleCombatContext ctx, float jitter)
    {
        int attackStrength = ctx.IsRanged ? ctx.Attacker.Snapshot.RangedAttack : ctx.Attacker.Snapshot.MeleeAttack;
        attackStrength = Mathf.Max(0, Mathf.RoundToInt((attackStrength + GetDomainWeaponBonus(ctx.Weapon, ctx.Defender.Domain))
            * (ctx.Weapon != null ? Mathf.Max(0.01f, ctx.Weapon.attackMultiplier) : 1f)));
        float defenseStrength = BattleUniqueAbilityRules.GetEffectiveBaseDefense(ctx, ctx.Defender.Snapshot.Defense);

        float highGroundAttack = ctx.AttackerElevation > ctx.DefenderElevation ? ruleset.highGroundAttackMultiplier : 1f;
        float highGroundDefense = ctx.DefenderElevation > ctx.AttackerElevation ? ruleset.highGroundDefenseMultiplier : 1f;

        float coverMul = 1f;
        if (ctx.DefenderHasHardCover)
            coverMul *= ruleset.hardCoverDefenseMultiplier;
        else if (ctx.DefenderHasSoftCover)
            coverMul *= ruleset.softCoverDefenseMultiplier;

        float defendMul = ctx.DefenderIsDefending ? ruleset.defendMultiplier : 1f;
        float exposedMul = ctx.DefenderIsExposed ? ruleset.exposedDefenseMultiplier : 1f;

        CombatUnitData attackerData = ctx.Attacker.Snapshot.UnitData;
        float extraFlankingBonus = attackerData != null ? attackerData.flankingBonusPercent : 0f;
        float flankMul = 1f + ((0.05f + extraFlankingBonus) * Mathf.Max(0, ctx.FlankingCount));
        float chargeMul = ctx.IsMelee && !ctx.IsCounterAttack && ctx.Attacker.HasMoved && attackerData != null
            && !BattleUniqueAbilityRules.SuppressesCharge(ctx)
            ? 1f + Mathf.Max(0f, attackerData.chargeBonusPercent) : 1f;

        float effectiveAttack = attackStrength * highGroundAttack * flankMul * chargeMul * ctx.Attacker.CommanderAttackMultiplier
            * BattleUniqueAbilityRules.GetAttackMultiplier(ctx);
        float effectiveDefense = defenseStrength * highGroundDefense * coverMul * defendMul * exposedMul * ctx.Defender.CommanderDefenseMultiplier
            * BattleUniqueAbilityRules.GetDefenseMultiplier(ctx);

        float scale = Mathf.Max(1f, Mathf.Max(effectiveAttack, effectiveDefense));
        float normalizedAdvantage = (effectiveAttack - effectiveDefense) / scale;

        float t = Mathf.InverseLerp(ruleset.minAdvantage, ruleset.maxAdvantage, normalizedAdvantage);
        float damagePct = Mathf.Lerp(ruleset.minDamagePercent, ruleset.maxDamagePercent, t);
        float profileMultiplier = ctx.AttackProfile != null ? Mathf.Max(0f, ctx.AttackProfile.damageMultiplier) : 1f;
        float rawDamage = ctx.Defender.Snapshot.MaximumHealth * damagePct * profileMultiplier;
        float finalMultiplier = 1f;
        if (!ctx.IsCounterAttack)
        {
            if (ctx.Attacker.UsesStationaryVolley(ctx.IsRanged, ctx.AttackProfile != null))
                finalMultiplier *= attackerData.stationaryVolleyDamageMultiplier;
            if (ctx.IsMelee && ctx.Attacker.CanUseFollowUpMelee)
                finalMultiplier *= attackerData.followUpMeleeDamageMultiplier;
        }
        var defenderData = ctx.Defender.Snapshot.UnitData;
        if (ctx.IsRanged && defenderData != null)
        {
            finalMultiplier *= defenderData.incomingRangedDamageMultiplier;
            if (ctx.DefenderIsDefending) finalMultiplier *= defenderData.defendingRangedDamageMultiplier;
        }
        finalMultiplier *= BattleUniqueAbilityRules.GetFinalDamageMultiplier(ctx);
        int damage = finalMultiplier == 1f
            ? Mathf.Max(1, Mathf.RoundToInt(Mathf.RoundToInt(rawDamage) * jitter))
            : Mathf.Max(1, Mathf.RoundToInt(rawDamage * jitter * finalMultiplier));

        bool dead = ctx.Defender.CurrentHealth - damage <= 0;
        return new BattleCombatResult(damage, dead, effectiveAttack, effectiveDefense);
    }

    private static float GetDomainWeaponBonus(TacticalWeaponProfile weapon, BattleDomain target)
    {
        var equipment = weapon?.equipment;
        if (equipment == null) return 0f;
        float bonus = equipment.attackBonus + (weapon.usesRangedAttack ? equipment.rangedAttackBonus : equipment.meleeAttackBonus);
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
