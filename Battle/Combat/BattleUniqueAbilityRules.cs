using UnityEngine;

/// <summary>
/// Evaluates the conditional abilities in <see cref="UniqueUnitAbilityProfile"/> for tactical battles.
/// Combat multipliers are read by <see cref="BattleCombatResolver"/> so previews, AI estimates and real
/// attacks stay identical; the state hooks are driven by the command executor and turn controller.
/// </summary>
public static class BattleUniqueAbilityRules
{
    /// <summary>Tactical elevation level that counts as a hill (see BattleElevationResolver).</summary>
    public const int HillElevationLevel = 2;
    public const float MinimumAttackMultiplier = 0.1f;

    // ------------------------------------------------------------------ classification

    public static bool IsMounted(CombatUnitData data)
    {
        if (data == null) return false;
        if (data.uniqueAbilities != null && data.uniqueAbilities.isElephant) return true;
        return data.unitType == CombatCategory.LightCavalry || data.unitType == CombatCategory.HeavyCavalry
            || data.unitType == CombatCategory.RangedCavalry || data.unitType == CombatCategory.Dragoon;
    }

    public static bool IsInfantry(CombatUnitData data)
    {
        if (data == null) return false;
        switch (data.unitType)
        {
            case CombatCategory.Spearman:
            case CombatCategory.Swordsman:
            case CombatCategory.Axeman:
            case CombatCategory.Clubman:
            case CombatCategory.Archer:
            case CombatCategory.Crossbowman:
            case CombatCategory.SpearThrower:
            case CombatCategory.Gunman:
            case CombatCategory.MachineGun:
                return true;
            default:
                return false;
        }
    }

    private static bool IsSpearUnit(BattleUnitState unit)
    {
        var data = unit?.Snapshot?.UnitData;
        return data != null && (data.unitType == CombatCategory.Spearman
            || unit.Snapshot.TacticalProfile?.role == BattleRole.AntiCavalry);
    }

    private static bool IsArcher(BattleUnitState unit)
    {
        var data = unit?.Snapshot?.UnitData;
        return data != null && (data.unitType == CombatCategory.Archer || data.unitType == CombatCategory.Crossbowman);
    }

    private static bool IsHeavyInfantry(BattleUnitState unit)
    {
        var data = unit?.Snapshot?.UnitData;
        return data != null && (unit.Snapshot.TacticalProfile?.role == BattleRole.HeavyInfantry
            || data.unitType == CombatCategory.Swordsman);
    }

    private static bool IsElephant(BattleUnitState unit) => unit?.Abilities != null && unit.Abilities.isElephant;

    public static bool IsForestCell(BattleCell cell)
        => cell != null && (cell.IsForest || cell.HasFeature(BattleTerrainFeature.Forest));

    private static bool IsOpenGround(BattleCell cell)
        => cell != null && !IsForestCell(cell)
            && (cell.Biome == Biome.Plains || cell.Biome == Biome.Savannah || cell.Biome == Biome.Temperate);

    private static bool IsRetreating(BattleUnitState unit) => unit != null && !unit.HasRetreated && unit.RetreatPath.Count > 0;

    private static BattleCell CellOf(BattleSession session, BattleUnitState unit)
        => session?.Map != null && unit != null && unit.CellIndex >= 0 ? session.Map.GetCell(unit.CellIndex) : null;

    private static bool HasAdjacentAlly(BattleSession session, BattleUnitState unit, System.Func<BattleUnitState, bool> predicate)
    {
        if (session == null || unit == null || unit.CellIndex < 0) return false;
        for (int i = 0; i < session.Units.Count; i++)
        {
            var other = session.Units[i];
            if (other == null || other == unit || other.Side != unit.Side || !other.IsAliveAndActive || other.CellIndex < 0) continue;
            if (session.MapDistance(unit.CellIndex, other.CellIndex) == 1 && predicate(other)) return true;
        }
        return false;
    }

    private static bool HasAdjacentEnemy(BattleSession session, BattleUnitState unit)
    {
        if (session == null || unit == null || unit.CellIndex < 0) return false;
        for (int i = 0; i < session.Units.Count; i++)
        {
            var other = session.Units[i];
            if (other == null || other.Side == unit.Side || !other.IsAliveAndActive || other.CellIndex < 0) continue;
            if (session.MapDistance(unit.CellIndex, other.CellIndex) <= 1) return true;
        }
        return false;
    }

    private static bool IsBelowLowHealth(BattleUnitState unit)
    {
        var a = unit?.Abilities;
        if (a == null || a.lowHealthThreshold <= 0f || unit.Snapshot == null) return false;
        return unit.CurrentHealth < unit.Snapshot.MaximumHealth * a.lowHealthThreshold;
    }

    // ------------------------------------------------------------------ combat modifiers

    /// <summary>Combined additive attack bonus as a multiplier for the attacker in <paramref name="ctx"/>.</summary>
    public static float GetAttackMultiplier(in BattleCombatContext ctx)
    {
        var attacker = ctx.Attacker;
        var defender = ctx.Defender;
        var a = attacker?.Abilities;
        if (a == null) return 1f;

        var defenderData = defender?.Snapshot?.UnitData;
        var session = ctx.Session;
        var attackerCell = CellOf(session, attacker);
        var defenderCell = CellOf(session, defender);
        float bonus = 0f;

        if (ctx.IsMelee && !ctx.IsCounterAttack && !attacker.FirstMeleeBonusUsed)
            bonus += a.firstInitiatedMeleeAttackBonus;
        if (IsForestCell(attackerCell)) bonus += a.attackFromForestBonus;
        if (IsForestCell(defenderCell)) bonus += a.attackVsForestTargetBonus;
        if (IsMounted(defenderData)) bonus += a.attackVsMountedBonus;
        if (IsElephant(defender)) bonus += a.attackVsElephantBonus;
        if (defenderData != null && defenderData.unitType == CombatCategory.Animal) bonus += a.attackVsAnimalBonus;
        if (IsInfantry(defenderData) && defenderData.unitType != CombatCategory.Spearman) bonus += a.attackVsNonSpearInfantryBonus;
        if (IsRetreating(defender)) bonus += a.attackVsRetreatingBonus;
        if (ctx.AttackerElevation > ctx.DefenderElevation) bonus += a.downhillAttackBonus;
        if (attackerCell != null && attackerCell.HasFeature(BattleTerrainFeature.Farmland)) bonus += a.attackFromFarmlandBonus;

        if (ctx.IsRanged)
        {
            if (IsInfantry(defenderData)) bonus += a.rangedAttackVsInfantryBonus;
            if (ctx.AttackerElevation > ctx.DefenderElevation) bonus += a.rangedAttackVsLowerTargetBonus;
            if (a.rangedAttackBesideAlliedArcherBonus > 0f && HasAdjacentAlly(session, attacker, IsArcher))
                bonus += a.rangedAttackBesideAlliedArcherBonus;
        }

        if (IsBelowLowHealth(attacker)) bonus -= a.lowHealthAttackPenalty;
        return Mathf.Max(MinimumAttackMultiplier, 1f + bonus);
    }

    /// <summary>Base defense after the attacker's defense-ignoring abilities.</summary>
    public static float GetEffectiveBaseDefense(in BattleCombatContext ctx, int defense)
    {
        var a = ctx.Attacker?.Abilities;
        float value = defense;
        if (a == null) return value;
        var shield = ctx.Defender?.Snapshot?.VisualShield;
        if (a.ignoredShieldDefensePercent > 0f && shield != null && shield.defenseBonus > 0f)
            value -= Mathf.Min(shield.defenseBonus, value) * a.ignoredShieldDefensePercent;
        value *= 1f - Mathf.Clamp01(a.ignoredTargetDefensePercent);
        return Mathf.Max(0f, value);
    }

    /// <summary>Combined additive defense bonus as a multiplier for the defender in <paramref name="ctx"/>.</summary>
    public static float GetDefenseMultiplier(in BattleCombatContext ctx)
    {
        var defender = ctx.Defender;
        var d = defender?.Abilities;
        if (d == null) return 1f;

        var session = ctx.Session;
        var defenderCell = CellOf(session, defender);
        var attackerCell = CellOf(session, ctx.Attacker);
        float bonus = 0f;

        if (d.shieldWallDefenseBonus > 0f && HasAdjacentAlly(session, defender, IsSpearUnit))
            bonus += d.shieldWallDefenseBonus;

        float terrain = 0f;
        if (ctx.DefenderElevation >= HillElevationLevel) terrain += d.hillDefenseBonus;
        if (defender.Snapshot != null && defender.Snapshot.NearFriendlyCity) terrain += d.nearFriendlyCityDefenseBonus;
        if (d.terrainDefenseBonusCap > 0f) terrain = Mathf.Min(terrain, d.terrainDefenseBonusCap);
        bonus += terrain;

        if (IsOpenGround(defenderCell)) bonus += d.openGroundDefenseBonus;
        if (attackerCell != null && (attackerCell.HasRiver || attackerCell.HasFeature(BattleTerrainFeature.River)))
            bonus += d.defenseVsRiverAttackerBonus;
        return Mathf.Max(0.1f, 1f + bonus);
    }

    /// <summary>True when the attacker's normal charge bonus must not apply.</summary>
    public static bool SuppressesCharge(in BattleCombatContext ctx)
    {
        if (IsBelowLowHealth(ctx.Attacker)) return true;
        var d = ctx.Defender?.Abilities;
        return d != null && d.negatesMountedChargeWhenDefending && ctx.DefenderIsDefending
            && IsMounted(ctx.Attacker?.Snapshot?.UnitData);
    }

    /// <summary>Multiplier applied to final damage after the normal damage curve.</summary>
    public static float GetFinalDamageMultiplier(in BattleCombatContext ctx)
    {
        float multiplier = 1f;
        var defender = ctx.Defender;
        var d = defender?.Abilities;
        if (d != null && ctx.FlankingCount > 0 && d.incomingFlankingDamageMultiplier > 0f)
            multiplier *= d.incomingFlankingDamageMultiplier;

        if (ctx.IsRanged && ctx.Session != null && IsHeavyInfantry(defender))
        {
            float reduction = 0f;
            var session = ctx.Session;
            for (int i = 0; i < session.Units.Count; i++)
            {
                var ally = session.Units[i];
                var allyAbilities = ally?.Abilities;
                if (ally == null || ally == defender || ally.Side != defender.Side || !ally.IsAliveAndActive
                    || allyAbilities == null || allyAbilities.adjacentHeavyInfantryRangedDamageReduction <= 0f) continue;
                if (session.MapDistance(ally.CellIndex, defender.CellIndex) == 1)
                    reduction = Mathf.Max(reduction, allyAbilities.adjacentHeavyInfantryRangedDamageReduction);
            }
            multiplier *= 1f - Mathf.Clamp01(reduction);
        }
        return multiplier;
    }

    /// <summary>Extra ranged-attack range from unique abilities. Line of sight is still required by callers.</summary>
    public static int GetRangeBonus(BattleUnitState attacker, BattleUnitState defender, BattleSession session)
    {
        var a = attacker?.Abilities;
        if (a == null) return 0;
        int bonus = 0;
        if (!attacker.HasMoved) bonus += Mathf.Max(0, a.stationaryRangeBonus);
        if (a.aimedReadinessRangeBonus && attacker.IsAimReady) bonus += 1;
        if (a.rangeBonusVsLowerTarget > 0)
        {
            var from = CellOf(session, attacker);
            var to = CellOf(session, defender);
            if (from != null && to != null && from.ElevationLevel > to.ElevationLevel)
                bonus += a.rangeBonusVsLowerTarget;
        }
        return bonus;
    }

    // ------------------------------------------------------------------ state hooks

    /// <summary>Applies state changes after an initiated attack has resolved (counterattacks excluded).</summary>
    public static void OnAttackResolved(BattleSession session, BattleUnitState attacker, BattleUnitState defender, bool ranged, bool special, int damage)
    {
        var a = attacker?.Abilities;
        if (a == null) return;
        if (!ranged) attacker.FirstMeleeBonusUsed = true;
        if (ranged) attacker.IsAimReady = false;
        attacker.ConcealmentBroken = true;

        if (ranged && !special && damage > 0 && a.rangedHitSlowsTarget && defender != null && !defender.IsDead)
            ApplySlow(session, defender);

        if (a.breakthroughOnKill && defender != null && defender.IsDead && !attacker.BreakthroughUsedThisTurn && !attacker.IsDead)
        {
            attacker.BreakthroughUsedThisTurn = true;
            attacker.PostAttackMoveGranted = true;
            int cap = attacker.Snapshot != null ? attacker.Snapshot.TacticalMovePoints : attacker.CurrentMovePoints + 1;
            attacker.CurrentMovePoints = Mathf.Min(cap, attacker.CurrentMovePoints + 1);
        }
        else if (a.canMoveAfterRangedAttack && ranged && !attacker.IsDead)
        {
            attacker.PostAttackMoveGranted = true;
        }
    }

    public static void ApplySlow(BattleSession session, BattleUnitState target)
    {
        if (target == null) return;
        for (int i = 0; i < target.StatusEffects.Count; i++)
            if (target.StatusEffects[i]?.Type == BattleStatusEffectType.Slowed) return;
        target.StatusEffects.Add(new BattleStatusEffect { Type = BattleStatusEffectType.Slowed, RemainingRounds = 2, Magnitude = 1f });
    }

    /// <summary>True when the unit may spend remaining movement after attacking this turn.</summary>
    public static bool AllowsPostAttackMove(BattleUnitState unit)
    {
        if (unit == null || !unit.HasAttackedThisTurn || unit.CanUseFollowUpMelee) return false;
        if (unit.PostAttackMoveGranted) return true;
        return (unit.Snapshot?.TacticalProfile?.canMoveAfterAttacking ?? false) && !unit.HasMoved;
    }

    public static void OnMoved(BattleUnitState unit)
    {
        if (unit == null) return;
        unit.IsAimReady = false;
    }

    /// <summary>Called when <paramref name="side"/> finishes its turn.</summary>
    public static void OnSideTurnEnded(BattleSession session, BattleSide side)
    {
        if (session == null) return;
        for (int i = 0; i < session.Units.Count; i++)
        {
            var unit = session.Units[i];
            if (unit == null || unit.Side != side || !unit.IsAliveAndActive) continue;
            if (unit.Abilities != null && unit.Abilities.aimedReadinessRangeBonus && !unit.HasMoved && !unit.HasAttackedThisTurn)
                unit.IsAimReady = true;
        }
    }

    /// <summary>Called when <paramref name="side"/> starts its turn, after round actions were refreshed.</summary>
    public static void OnSideTurnStarted(BattleSession session, BattleSide side)
    {
        if (session == null) return;
        for (int i = 0; i < session.Units.Count; i++)
        {
            var unit = session.Units[i];
            if (unit == null || unit.Side != side || !unit.IsAliveAndActive) continue;
            unit.BreakthroughUsedThisTurn = false;
            unit.PostAttackMoveGranted = false;
            unit.ConcealmentBroken = false;
            if (unit.SprintCooldownRemaining > 0) unit.SprintCooldownRemaining--;
            for (int s = 0; s < unit.StatusEffects.Count; s++)
            {
                var status = unit.StatusEffects[s];
                if (status != null && status.Type == BattleStatusEffectType.EquipmentSlow)
                {
                    unit.CurrentMovePoints = Mathf.Max(0, unit.CurrentMovePoints - Mathf.RoundToInt(status.Magnitude));
                    continue;
                }
                if (status == null || status.Type != BattleStatusEffectType.Slowed || status.Magnitude <= 0f) continue;
                unit.CurrentMovePoints = Mathf.Max(0, unit.CurrentMovePoints - Mathf.RoundToInt(status.Magnitude));
                status.Magnitude = 0f;
                status.RemainingRounds = 1;
            }
        }
        RefreshConcealment(session);
    }

    /// <summary>Recomputes forest concealment for every unit from the current battlefield state.</summary>
    public static void RefreshConcealment(BattleSession session)
    {
        if (session == null) return;
        for (int i = 0; i < session.Units.Count; i++)
        {
            var unit = session.Units[i];
            if (unit == null) continue;
            var a = unit.Abilities;
            if (a == null || !a.forestConcealment || !unit.IsAliveAndActive)
            {
                unit.IsConcealed = false;
                continue;
            }
            if (HasAdjacentEnemy(session, unit)) unit.ConcealmentBroken = true;
            unit.IsConcealed = !unit.ConcealmentBroken && !unit.RevealedByAttack && IsForestCell(CellOf(session, unit));
        }
    }

    public static bool CanSprint(BattleUnitState unit, BattleSide activeSide, out string reason)
    {
        reason = string.Empty;
        var a = unit?.Abilities;
        if (a == null || a.sprintCooldownTurns <= 0) { reason = "unit cannot sprint"; return false; }
        if (!unit.CanAct(activeSide)) { reason = "unit cannot act"; return false; }
        if (unit.SprintCooldownRemaining > 0) { reason = $"sprint ready in {unit.SprintCooldownRemaining} turn(s)"; return false; }
        return true;
    }

    public static void Sprint(BattleUnitState unit)
    {
        unit.CurrentMovePoints += 1;
        unit.SprintCooldownRemaining = unit.Abilities.sprintCooldownTurns;
    }
}
