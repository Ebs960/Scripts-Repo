using System.Collections.Generic;

public sealed class BattleMovementService
{
    private readonly BattlePathfinder pathfinder;

    public BattleMovementService(BattlePathfinder pathfinder)
    {
        this.pathfinder = pathfinder;
    }

    public bool TryMove(BattleSession session, BattleUnitState unit, int destination, BattleOccupancy occupancy, out List<int> path)
    {
        path = null;

        if (!pathfinder.TryFindPath(session, unit, destination, occupancy, out var computedPath, out int moveCost))
            return false;

        if (moveCost > unit.CurrentMovePoints)
            return false;

        if (!occupancy.TryMove(unit, destination, session.Map))
            return false;

        unit.CurrentMovePoints -= moveCost;
        unit.HasMoved = true;
        unit.IsDefending = false;
        if (unit.Domain == BattleDomain.Land
            && !BattleZoneOfControl.IgnoresZoc(unit)
            && BattleZoneOfControl.IsEnemyZocCell(session, unit, destination))
            unit.CurrentMovePoints = 0;
        path = computedPath;
        return true;
    }

    // Reachable destinations for the last unit asked about. The board overlay asks about every
    // cell for one selected unit, so one search answers the whole board until something changes.
    private readonly HashSet<int> reachableCells = new HashSet<int>();
    private BattleSession reachableSession;
    private BattleOccupancy reachableOccupancy;
    private int reachableUnitId = -1, reachableFromCell = -1, reachableMovePoints = -1;
    private int reachableStateVersion = -1, reachableOccupancyVersion = -1;

    /// <summary>
    /// True exactly when <see cref="TryGetPath"/> would succeed for the destination, answered
    /// from a cached set of the unit's reachable cells.
    /// </summary>
    public bool IsReachable(BattleSession session, BattleUnitState unit, int destination, BattleOccupancy occupancy)
    {
        if (session == null || unit == null || occupancy == null)
            return false;
        if (unit.CellIndex < 0 || destination < 0)
            return false;

        if (!ReferenceEquals(reachableSession, session) || !ReferenceEquals(reachableOccupancy, occupancy)
            || reachableUnitId != unit.UnitId || reachableFromCell != unit.CellIndex
            || reachableMovePoints != unit.CurrentMovePoints
            || reachableStateVersion != session.StateVersion || reachableOccupancyVersion != occupancy.Version)
        {
            pathfinder.CollectReachableCells(session, unit, occupancy, unit.CurrentMovePoints, reachableCells);
            reachableSession = session;
            reachableOccupancy = occupancy;
            reachableUnitId = unit.UnitId;
            reachableFromCell = unit.CellIndex;
            reachableMovePoints = unit.CurrentMovePoints;
            reachableStateVersion = session.StateVersion;
            reachableOccupancyVersion = occupancy.Version;
        }
        return reachableCells.Contains(destination);
    }

    public bool TryGetPath(BattleSession session, BattleUnitState unit, int destination, BattleOccupancy occupancy, out List<int> path)
    {
        path = null;
        if (session == null || unit == null || occupancy == null)
            return false;

        if (!pathfinder.TryFindPath(session, unit, destination, occupancy, out path, out int cost))
            return false;

        return cost <= unit.CurrentMovePoints;
    }

    public bool TryGetAdvancePath(BattleSession session, BattleUnitState unit, int destination,
        BattleOccupancy occupancy, out List<int> path, out int totalCost)
    {
        if (!pathfinder.TryFindPath(session, unit, destination, occupancy, out path, out totalCost))
            return false;

        // Plan the full route, but submit only the affordable part of this activation.
        int cost = 0;
        for (int i = 1; i < path.Count; i++)
        {
            cost += pathfinder.ComputeStepCost(session.Map.GetCell(path[i - 1]), session.Map.GetCell(path[i]), unit, session);
            if (cost > unit.CurrentMovePoints)
            {
                path.RemoveRange(i, path.Count - i);
                break;
            }
        }
        return path.Count > 1;
    }
}
