using System.Collections.Generic;

public sealed class BattleAIEvaluator
{
    private readonly BattleMovementService movement;
    private readonly BattleLineOfSight lineOfSight = new();
    private readonly List<BattleUnitState> advanceTargets = new();

    public BattleAIEvaluator(BattleMovementService movement)
    {
        this.movement = movement ?? throw new System.ArgumentNullException(nameof(movement));
    }

    public BattleCommand PickBestCommand(BattleSession session, BattleUnitState unit, BattleOccupancy occupancy, BattleDetectionService detection = null)
    {
        var candidates = BuildCandidates(session, unit, occupancy, detection);
        return candidates.Count > 0 ? candidates[0].Command : null;
    }

    public List<BattleAICandidate> BuildCandidates(BattleSession session, BattleUnitState unit, BattleOccupancy occupancy, BattleDetectionService detection = null)
        => BuildCandidates(session, unit, occupancy, detection, null);

    /// <param name="buffer">
    /// Optional list to fill instead of allocating one. Pass it only when the result is consumed
    /// before the next call, as the AI controller does for each activation.
    /// </param>
    public List<BattleAICandidate> BuildCandidates(BattleSession session, BattleUnitState unit, BattleOccupancy occupancy, BattleDetectionService detection, BattleTacticalPlan plan, BattleCommandExecutor executor = null, List<BattleAICandidate> buffer = null)
    {
        buffer?.Clear();
        bool embarkedActivation = unit != null && unit.Side == session?.ActiveSide && unit.IsEmbarked
            && !unit.IsDead && unit.CurrentActionPoints > 0;
        if (session == null || unit == null || (!unit.CanAct(session.ActiveSide) && !embarkedActivation))
            return buffer ?? new List<BattleAICandidate>();

        var candidates = buffer ?? new List<BattleAICandidate>(16);

        if (unit.Snapshot?.TacticalProfile != null && unit.Snapshot.TacticalProfile.sensorRange > 0)
            candidates.Add(new BattleAICandidate(new BattleActiveDetectionCommand
            { UnitId = unit.UnitId, CommandType = BattleCommandType.ActiveDetection }, 6f));

        if (unit.IsEmbarked)
        {
            BattleUnitState host = null;
            for (int i = 0; i < session.Units.Count; i++)
                if (session.Units[i]?.UnitId == unit.CarrierOrTransportBattleUnitId) { host = session.Units[i]; break; }
            var hostCell = host != null ? session.Map.GetCell(host.CellIndex) : null;
            if (hostCell?.NeighborIndices != null)
                for (int i = 0; i < hostCell.NeighborIndices.Length; i++)
                {
                    var destination = session.Map.GetCell(hostCell.NeighborIndices[i]);
                    if (destination == null || !destination.Supports(unit.Domain)
                        || occupancy.IsOccupied(destination.BattleIndex, unit.Domain, unit.OccupancyBand)) continue;
                    BattleCommand command = unit.Domain == BattleDomain.Air || unit.Domain == BattleDomain.Space
                        ? new BattleLaunchAircraftCommand { UnitId = host.UnitId, CommandType = BattleCommandType.LaunchAircraft, AircraftUnitId = unit.UnitId, LaunchCell = destination.BattleIndex }
                        : new BattleDisembarkCommand { UnitId = unit.UnitId, CommandType = BattleCommandType.Disembark, DestinationCell = destination.BattleIndex };
                    candidates.Add(new BattleAICandidate(command, destination.IsObjective ? 30f : 14f));
                }
            candidates.Sort((a, b) => b.Score.CompareTo(a.Score));
            return candidates;
        }

        // Land and air units can board a compatible adjacent transport.
        for (int i = 0; i < session.Units.Count; i++)
        {
            var transport = session.Units[i];
            if (transport == null || transport.Side != unit.Side || transport.IsDead || transport.IsEmbarked) continue;
            if (session.MapDistance(unit.CellIndex, transport.CellIndex) > 1) continue;
            var data = transport.Snapshot?.UnitData;
            if (data == null || !data.isTransport || unit.Snapshot?.UnitData == null || !data.CanCarryUnitCategory(unit.Snapshot.UnitData.unitType)) continue;
            candidates.Add(new BattleAICandidate(new BattleEmbarkCommand
            { UnitId = unit.UnitId, CommandType = BattleCommandType.Embark, TransportUnitId = transport.UnitId }, 4f));
        }

        // Damaged units prefer a real friendly edge exit when one is adjacent.
        if (unit.CurrentHealth * 4 <= unit.Snapshot.MaximumHealth)
        {
            var current = session.Map.GetCell(unit.CellIndex);
            if (current?.NeighborIndices != null)
                for (int i = 0; i < current.NeighborIndices.Length; i++)
                {
                    var exit = session.Map.GetCell(current.NeighborIndices[i]);
                    if (exit?.RetreatExitForSide != unit.Side || !exit.Supports(unit.Domain))
                        continue;
                    candidates.Add(new BattleAICandidate(new BattleRetreatCommand
                    {
                        UnitId = unit.UnitId,
                        CommandType = BattleCommandType.Retreat,
                        ExitCell = exit.BattleIndex,
                        Route = new[] { unit.CellIndex, exit.BattleIndex },
                    }, 40f));
                }
        }

        // Submarines use the depth layer tactically: dive when exposed and
        // surface to shallow water when deep weapons have no detected target.
        if (session.Theater == BattleTheater.Underwater && unit.Domain == BattleDomain.Underwater)
        {
            var current = session.Map.GetCell(unit.CellIndex);
            if (unit.DepthBand == BattleDepthBand.Shallow && current != null && current.WaterDepthLevel >= 2)
                candidates.Add(new BattleAICandidate(new BattleChangeDepthCommand
                {
                    UnitId = unit.UnitId, CommandType = BattleCommandType.ChangeDepth, Depth = BattleDepthBand.Deep,
                }, unit.RevealedByAttack ? 18f : 3f));
            else if (unit.DepthBand == BattleDepthBand.Deep)
                candidates.Add(new BattleAICandidate(new BattleChangeDepthCommand
                {
                    UnitId = unit.UnitId, CommandType = BattleCommandType.ChangeDepth, Depth = BattleDepthBand.Shallow,
                }, 2f));
        }

        // Attack candidates first
        if (unit.Side == BattleSide.Attacker)
            foreach (var structure in session.Fortifications)
            {
                if (structure == null || structure.IsBreached || !structure.BlocksMovement) continue;
                int distance = session.MapDistance(unit.CellIndex, structure.CellIndex);
                for (int weaponIndex = 0; weaponIndex < (unit.Snapshot?.Weapons?.Count ?? 0); weaponIndex++)
                {
                    var weapon = BattleTargetingService.GetWeapon(unit, weaponIndex);
                    if (weapon == null || distance < weapon.minimumRange || distance > weapon.maximumRange) continue;
                    float siegeBonus = unit.Snapshot.TacticalProfile?.role == BattleRole.Siege ? 28f : 8f;
                    candidates.Add(new BattleAICandidate(new BattleFortificationAttackCommand
                    { UnitId=unit.UnitId, CommandType=BattleCommandType.AttackFortification, TargetStructureId=structure.StructureId,
                      AttackFromCell=unit.CellIndex, WeaponIndex=weaponIndex }, siegeBonus));
                    break;
                }
            }

        for (int i = 0; i < session.Units.Count; i++)
        {
            var enemy = session.Units[i];
            if (enemy == null || !enemy.IsAliveAndActive || enemy.Side == unit.Side)
                continue;
            if (detection != null && !detection.CanDirectlyTarget(unit.Side, enemy))
                continue;

            int dist = session.MapDistance(unit.CellIndex, enemy.CellIndex);
            int weaponIndex = BattleTargetingService.FindWeaponIndex(unit, enemy, dist);
            if (weaponIndex < 0)
                continue;
            var weapon = BattleTargetingService.GetWeapon(unit, weaponIndex);
            // Scoring uses the same preview the player sees, so AI and real damage never disagree.
            int expectedDamage = CombatDamageFormula.Calculate(
                weapon.usesRangedAttack ? unit.Snapshot.RangedAttack : unit.Snapshot.MeleeAttack, enemy.Snapshot.Defense);
            if (executor != null)
            {
                var preview = executor.PreviewAttack(session, unit, enemy, weaponIndex);
                if (!preview.CanAttack) continue;
                expectedDamage = preview.PredictedDamage;
            }
            if (!weapon.usesRangedAttack)
            {
                var attack = new BattleAttackCommand
                {
                    UnitId = unit.UnitId,
                    CommandType = BattleCommandType.MeleeAttack,
                    TargetUnitId = enemy.UnitId,
                    AttackFromCell = unit.CellIndex,
                    IsRanged = false,
                    WeaponIndex = weaponIndex,
                };
                float score = 20f + (enemy.CurrentHealth <= expectedDamage ? 10f : 0f)
                    + (plan != null && enemy.UnitId == plan.FocusTargetUnitId ? 15f : 0f);
                candidates.Add(new BattleAICandidate(attack, score));
                continue;
            }

            else
            {
                var attack = new BattleAttackCommand
                {
                    UnitId = unit.UnitId,
                    CommandType = BattleCommandType.RangedAttack,
                    TargetUnitId = enemy.UnitId,
                    AttackFromCell = unit.CellIndex,
                    IsRanged = true,
                    WeaponIndex = weaponIndex,
                };
                float score = 15f + (enemy.CurrentHealth <= expectedDamage ? 10f : 0f)
                    + (plan != null && enemy.UnitId == plan.FocusTargetUnitId ? 15f : 0f);
                candidates.Add(new BattleAICandidate(attack, score));
            }
        }

        if (unit.CurrentMovePoints > 0)
        {
            var path = FindAdvancePath(session, unit, occupancy, detection, plan);
            if (path != null && path.Count > 1)
            {
                candidates.Add(new BattleAICandidate(new BattleMoveCommand
                { UnitId = unit.UnitId, CommandType = BattleCommandType.Move, Path = path }, 8f + path.Count * .1f));
            }
        }

        // Wait preserves a delayed activation; defend remains the guaranteed
        // legal fallback if every theater-specific command fails.
        candidates.Add(new BattleAICandidate(new BattleWaitCommand
        {
            UnitId = unit.UnitId,
            CommandType = BattleCommandType.Wait,
        }, 2f));

        candidates.Add(new BattleAICandidate(new BattleDefendCommand
        {
            UnitId = unit.UnitId,
            CommandType = BattleCommandType.Defend,
        }, 1f));

        candidates.Sort((a, b) => b.Score.CompareTo(a.Score));
        return candidates;
    }

    private List<int> FindAdvancePath(BattleSession session, BattleUnitState unit, BattleOccupancy occupancy,
        BattleDetectionService detection, BattleTacticalPlan plan)
    {
        advanceTargets.Clear();
        foreach (var enemy in session.Units)
        {
            if (enemy != null && enemy.IsAliveAndActive && enemy.Side != unit.Side
                && (detection == null || detection.CanDirectlyTarget(unit.Side, enemy)))
                advanceTargets.Add(enemy);
        }
        advanceTargets.Sort((a, b) =>
        {
            int distance = session.MapDistance(unit.CellIndex, a.CellIndex)
                .CompareTo(session.MapDistance(unit.CellIndex, b.CellIndex));
            if (distance != 0) return distance;
            bool aFocus = a.UnitId == plan?.FocusTargetUnitId, bFocus = b.UnitId == plan?.FocusTargetUnitId;
            return aFocus != bFocus ? (aFocus ? -1 : 1) : a.UnitId.CompareTo(b.UnitId);
        });

        List<int> fallbackPath = null;
        foreach (var enemy in advanceTargets)
        {
            List<int> bestPath = null;
            int bestCost = int.MaxValue;
            bool hasFiringPosition = false;
            foreach (var cell in session.Map.Cells)
            {
                if (!occupancy.CanEnter(unit, cell.BattleIndex, session.Map))
                    continue;
                int distance = session.MapDistance(cell.BattleIndex, enemy.CellIndex);
                int weaponIndex = BattleTargetingService.FindWeaponIndex(unit, enemy, distance);
                if (weaponIndex < 0) continue;
                var weapon = BattleTargetingService.GetWeapon(unit, weaponIndex);
                if (weapon.usesRangedAttack && !weapon.usesIndirectFire
                    && !lineOfSight.HasLineOfSight(session, cell.BattleIndex, enemy.CellIndex, out _))
                    continue;
                if (cell.BattleIndex == unit.CellIndex) return null;
                hasFiringPosition = true;
                if (movement.TryGetAdvancePath(session, unit, cell.BattleIndex, occupancy, out var path, out int cost)
                    && cost < bestCost)
                {
                    bestPath = path;
                    bestCost = cost;
                }
            }
            if (bestPath != null) return bestPath;
            if (fallbackPath == null && hasFiringPosition)
                fallbackPath = FindReachableAdvancePath(session, unit, occupancy, enemy.CellIndex);
        }
        // An intact wall can prevent a complete route; still approach it to use siege attacks.
        if (fallbackPath != null) return fallbackPath;

        if (session.Objective.CellIndex >= 0 && occupancy.CanEnter(unit, session.Objective.CellIndex, session.Map)
            && movement.TryGetAdvancePath(session, unit, session.Objective.CellIndex, occupancy, out var objectivePath, out _))
            return objectivePath;
        return null;
    }

    private List<int> FindReachableAdvancePath(BattleSession session, BattleUnitState unit, BattleOccupancy occupancy, int target)
    {
        int best = unit.CellIndex, bestDistance = session.MapDistance(best, target);
        foreach (var cell in session.Map.Cells)
        {
            int distance = session.MapDistance(cell.BattleIndex, target);
            if (distance < bestDistance && occupancy.CanEnter(unit, cell.BattleIndex, session.Map)
                && movement.IsReachable(session, unit, cell.BattleIndex, occupancy))
            {
                best = cell.BattleIndex;
                bestDistance = distance;
            }
        }
        return best != unit.CellIndex && movement.TryGetPath(session, unit, best, occupancy, out var path) ? path : null;
    }
}
