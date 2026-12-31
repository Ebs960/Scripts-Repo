using GameCombat;
using UnityEngine;

/// <summary>
/// Applies weapon and ammunition on-hit effects to tactical units.
/// </summary>
public static class BattleOnHitEffects
{
    public static void Apply(BattleSession session, BattleUnitState attacker, BattleUnitState defender,
        TacticalWeaponProfile weapon, bool ranged, in BattleCombatResult result)
    {
        if (session == null || attacker?.Snapshot == null || defender == null) return;

        Apply(session, attacker, defender, weapon?.equipment?.onHitEffects, ranged, result);
        ProjectileData ammunition = ranged ? attacker.Snapshot.GetAmmunition(weapon) : null;
        if (ammunition == null) return;
        Apply(session, attacker, defender, ammunition.onHitEffects, ranged, result);
        if (!defender.IsDead && ammunition.statusEffect != null)
            ApplyEffect(session, defender, ammunition.statusEffect, -1, 1f);
    }

    private static void Apply(BattleSession session, BattleUnitState attacker, BattleUnitState defender, StatusEffectApplication[] applications,
        bool ranged, in BattleCombatResult result)
    {
        if (applications == null) return;
        var defenderData = defender.Snapshot?.UnitData;
        for (int i = 0; i < applications.Length; i++)
        {
            var application = applications[i];
            if (application == null || application.effect == null || (!application.applyToTarget && !application.applyToSelf)) continue;
            if ((application.meleeOnly && ranged) || (application.rangedOnly && !ranged)) continue;
            if (application.requiresDefensePenetration && !result.Breakdown.DefensePenetrated) continue;
            if (application.useTargetCategoryFilter
                && (defenderData == null || defenderData.unitType != application.targetCategory)) continue;
            if (application.useTargetDomainFilter && !MatchesDomain(defender.Domain, application.targetDomain)) continue;
            if (!HasTacticalEquivalent(application.effect.effectType)) continue;
            if (application.Chance < 1f && session.Random.NextUnitFloat() >= application.Chance) continue;
            if (application.applyToTarget && !defender.IsDead)
                ApplyEffect(session, defender, application.effect, application.durationOverride, application.MagnitudeMultiplier);
            if (application.applyToSelf && !attacker.IsDead)
                ApplyEffect(session, attacker, application.effect, application.durationOverride, application.MagnitudeMultiplier);
        }
    }

    private static bool MatchesDomain(BattleDomain domain, CombatTargetDomain target)
    {
        switch (domain)
        {
            case BattleDomain.Land: return target == CombatTargetDomain.Ground;
            case BattleDomain.NavalSurface: return target == CombatTargetDomain.NavalSurface;
            case BattleDomain.Underwater: return target == CombatTargetDomain.Underwater;
            case BattleDomain.Air: return target == CombatTargetDomain.Air;
            case BattleDomain.Orbit:
            case BattleDomain.Space: return target == CombatTargetDomain.Space;
            default: return false;
        }
    }

    private static bool HasTacticalEquivalent(StatusEffectType type)
        => type == StatusEffectType.Expose || type == StatusEffectType.Slow
            || type == StatusEffectType.Poison || type == StatusEffectType.Burn
            || type == StatusEffectType.Suppression;

    private static void ApplyEffect(BattleSession session, BattleUnitState target, StatusEffectData effect, int durationOverride, float magnitudeMultiplier)
    {
        BattleStatusEffectType type;
        switch (effect.effectType)
        {
            case StatusEffectType.Expose: type = BattleStatusEffectType.Exposed; break;
            case StatusEffectType.Slow: type = BattleStatusEffectType.EquipmentSlow; break;
            case StatusEffectType.Poison: type = BattleStatusEffectType.Poisoned; break;
            case StatusEffectType.Burn: type = BattleStatusEffectType.Burning; break;
            case StatusEffectType.Suppression: type = BattleStatusEffectType.Suppressed; break;
            default: return;
        }

        int rounds = Mathf.Max(1, durationOverride >= 0 ? durationOverride : effect.baseDuration);
        float magnitude = effect.magnitude * Mathf.Max(0f, magnitudeMultiplier);
        // Effects applied after a unit's side started must survive until its next turn.
        bool skipRoundEnd = target.Side == session.ActiveSide
            || (session.ActiveSide == BattleSide.Defender && target.Side == BattleSide.Attacker);
        for (int i = 0; i < target.StatusEffects.Count; i++)
        {
            var status = target.StatusEffects[i];
            if (status == null || status.Type != type) continue;
            switch (effect.stacking)
            {
                case StatusEffectStacking.Ignore: return;
                case StatusEffectStacking.Refresh:
                    status.Source = effect;
                    status.RemainingRounds = rounds;
                    status.SkipNextRoundEnd = skipRoundEnd;
                    return;
                case StatusEffectStacking.Stack:
                    status.Source = effect;
                    status.Magnitude += magnitude;
                    status.RemainingRounds = Mathf.Max(status.RemainingRounds, rounds);
                    status.SkipNextRoundEnd |= skipRoundEnd;
                    return;
                case StatusEffectStacking.Replace:
                    target.StatusEffects.RemoveAt(i);
                    break;
            }
            break;
        }
        target.StatusEffects.Add(new BattleStatusEffect
        {
            Type = type,
            RemainingRounds = rounds,
            Magnitude = magnitude,
            TicksPerTurn = effect.ticksPerTurn,
            Source = effect,
            SkipNextRoundEnd = skipRoundEnd
        });
    }
}
