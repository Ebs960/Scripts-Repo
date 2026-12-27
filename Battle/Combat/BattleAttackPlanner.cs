using UnityEngine;

/// <summary>How a unit can strike a target this activation, moving first when it has to.</summary>
public readonly struct BattleAttackPlan
{
    public readonly int WeaponIndex;
    public readonly BattleAttackProfile Profile;
    /// <summary>Cell to move to before attacking, or -1 when the attack is possible from here.</summary>
    public readonly int ApproachCell;
    public bool RequiresMove => ApproachCell >= 0;

    public BattleAttackPlan(int weaponIndex, BattleAttackProfile profile, int approachCell)
    { WeaponIndex = weaponIndex; Profile = profile; ApproachCell = approachCell; }
}

/// <summary>Turns "attack that unit" into a weapon choice and, if needed, a reachable attack position.</summary>
public static class BattleAttackPlanner
{
    /// <param name="preferredWeapon">Weapon to use when it works, or -1 to use whichever does the most damage.</param>
    /// <param name="special">When set, only this special attack is considered.</param>
    /// <param name="cheapestApproach">False stops at the first usable cell, for callers that only need a yes or no.</param>
    public static bool TryPlan(BattleSession session, BattleUnitState attacker, BattleUnitState target,
        BattleCommandExecutor executor, BattleMovementService movement, BattleOccupancy occupancy, BattleLineOfSight lineOfSight,
        int preferredWeapon, BattleAttackProfile special, bool cheapestApproach, out BattleAttackPlan plan, out string reason)
    {
        plan = default;
        reason = "invalid target";
        if (session == null || attacker?.Snapshot == null || target == null) return false;

        int weaponCount = special != null ? 1 : attacker.Snapshot.Weapons?.Count ?? 0;
        if (weaponCount == 0) { reason = "this unit has no available attack"; return false; }

        if (special != null && attacker.SpecialAttackUsesRemaining == 0)
        { reason = "special attack is out of uses"; return false; }

        int bestWeapon = -1, bestDamage = -1;
        bool canApproach = false;
        var usableAfterMoving = new bool[weaponCount];
        for (int i = 0; i < weaponCount; i++)
        {
            var preview = executor.PreviewAttack(session, attacker, target, i, special);
            if (preview.CanAttack)
            {
                int damage = i == preferredWeapon ? int.MaxValue : preview.PredictedDamage;
                if (damage > bestDamage) { bestDamage = damage; bestWeapon = i; }
            }
            else if (IsPositionProblem(preview)) usableAfterMoving[i] = canApproach = true;
            else reason = preview.RejectionReason;
        }
        if (bestWeapon >= 0)
        {
            plan = new BattleAttackPlan(bestWeapon, special, -1);
            reason = string.Empty;
            return true;
        }
        if (!canApproach) return false;

        if (!attacker.CanAct(session.ActiveSide)) { reason = "unit cannot act"; return false; }
        if (attacker.HasAttackedThisTurn) { reason = "this unit has already attacked"; return false; }
        if (!(attacker.Snapshot.TacticalProfile?.canAttackAfterMoving ?? true))
        { reason = "target out of range, and this unit cannot attack after moving"; return false; }

        int bestCell = -1, bestCost = int.MaxValue, bestDistance = -1;
        foreach (var cell in session.Map.Cells)
        {
            int index = cell.BattleIndex;
            if (index == attacker.CellIndex) continue;
            int distance = session.MapDistance(index, target.CellIndex);
            int weapon = FindWeaponFrom(session, attacker, target, lineOfSight, index, distance, usableAfterMoving, preferredWeapon, special);
            if (weapon < 0 || !occupancy.CanEnter(attacker, index, session.Map)
                || !movement.IsReachable(session, attacker, index, occupancy)) continue;
            int cost = 0;
            if (cheapestApproach && !movement.TryGetAdvancePath(session, attacker, index, occupancy, out _, out cost)) continue;
            // Among equally cheap cells keep the most distance, so ranged units do not walk into melee.
            if (cost > bestCost || cost == bestCost && distance <= bestDistance) continue;
            bestCell = index; bestCost = cost; bestDistance = distance; bestWeapon = weapon;
            if (!cheapestApproach) break;
        }
        if (bestCell < 0) { reason = "no position to attack that unit from is within reach this turn"; return false; }

        plan = new BattleAttackPlan(bestWeapon, special, bestCell);
        reason = string.Empty;
        return true;
    }

    private static bool IsPositionProblem(BattleDamagePreview preview)
        => preview.AmmoRemaining != 0 && preview.CooldownRemaining <= 0
            && (preview.LosReason != BattleLosBlockReason.None || preview.RejectionReason == "target out of range");

    private static int FindWeaponFrom(BattleSession session, BattleUnitState attacker, BattleUnitState target,
        BattleLineOfSight lineOfSight, int cell, int distance, bool[] usable, int preferredWeapon, BattleAttackProfile special)
    {
        int found = -1;
        for (int i = 0; i < usable.Length; i++)
        {
            if (!usable[i] || found >= 0 && i != preferredWeapon) continue;
            var weapon = special != null ? null : BattleTargetingService.GetWeapon(attacker, i);
            if (special == null && weapon == null) continue;
            bool ranged = special != null ? special.isRanged : weapon.usesRangedAttack;
            int minimum = special != null ? special.minimumRange : weapon.minimumRange;
            float maximum = special != null ? special.maximumRange : weapon.maximumRange;
            if (ranged)
            {
                float unitRange = attacker.Snapshot.Range;
                maximum = Mathf.Max(maximum, special != null ? Mathf.Ceil(unitRange) : unitRange);
            }
            if (distance < minimum || distance > maximum) continue;
            // Same distance limit the line-of-sight rule applies to direct fire.
            if (ranged && !(weapon?.usesIndirectFire ?? false)
                && (distance > Mathf.FloorToInt(Mathf.Max(3f, attacker.Snapshot.Range))
                    || !lineOfSight.HasLineOfSight(session, cell, target.CellIndex, out _))) continue;
            found = i;
        }
        return found;
    }
}
