using System.Collections.Generic;
using UnityEngine;

public sealed class BattlePathfinder
{
    private readonly BattleRuleset ruleset;

    public BattlePathfinder(BattleRuleset ruleset)
    {
        this.ruleset = ruleset;
    }

    // Search buffers are reused between calls. A generation stamp marks which entries belong to
    // the current search, so nothing has to be cleared and no per-call dictionaries are built.
    private int[] distance = System.Array.Empty<int>();
    private int[] previous = System.Array.Empty<int>();
    private int[] visitStamp = System.Array.Empty<int>();
    private int[] openStamp = System.Array.Empty<int>();
    private readonly List<int> open = new List<int>(32);
    private int generation;

    /// <summary>Diagnostics for the benchmark report.</summary>
    public static long PathSearches, ReachabilityFloods;

    private int BeginSearch(int cellCount)
    {
        if (distance.Length < cellCount)
        {
            distance = new int[cellCount];
            previous = new int[cellCount];
            visitStamp = new int[cellCount];
            openStamp = new int[cellCount];
            generation = 0;
        }
        if (generation == int.MaxValue)
        {
            System.Array.Clear(visitStamp, 0, visitStamp.Length);
            System.Array.Clear(openStamp, 0, openStamp.Length);
            generation = 0;
        }
        open.Clear();
        return ++generation;
    }

    public bool TryFindPath(BattleSession session, BattleUnitState unit, int destination, BattleOccupancy occupancy, out List<int> path, out int totalCost)
    {
        path = null;
        totalCost = 0;

        if (session == null || unit == null || occupancy == null)
            return false;

        if (unit.CellIndex < 0 || destination < 0)
            return false;

        if (unit.CellIndex == destination)
        {
            path = new List<int> { destination };
            return true;
        }

        int cellCount = session.Map.CellCount;
        if (unit.CellIndex >= cellCount || destination >= cellCount)
            return false;

        PathSearches++;
        int gen = BeginSearch(cellCount);
        int start = unit.CellIndex;
        open.Add(start);
        openStamp[start] = gen;
        visitStamp[start] = gen;
        distance[start] = 0;

        while (open.Count > 0)
        {
            int current = ExtractLowest(session, destination);
            if (current == destination)
                break;

            var cell = session.Map.GetCell(current);
            if (cell?.NeighborIndices == null)
                continue;

            // Entering hostile land ZOC is legal, but a unit that entered it cannot
            // use that cell to continue its movement during the same activation.
            if (current != start
                && unit.Domain == BattleDomain.Land
                && !BattleZoneOfControl.IgnoresZoc(unit)
                && BattleZoneOfControl.IsEnemyZocCell(session, unit, current))
                continue;

            for (int i = 0; i < cell.NeighborIndices.Length; i++)
            {
                int n = cell.NeighborIndices[i];
                var targetCell = session.Map.GetCell(n);
                if (targetCell == null || n < 0 || n >= cellCount || !targetCell.Supports(unit.Domain))
                    continue;
                if (unit.Domain == BattleDomain.Land && session.GetBlockingFortification(current, n, unit.Side) != null)
                    continue;

                if (occupancy.IsOccupied(n, unit.Domain, unit.OccupancyBand) && n != destination)
                    continue;

                int stepCost = ComputeStepCost(cell, targetCell, unit, session);
                if (stepCost >= 99)
                    continue;

                int cand = distance[current] + stepCost;
                bool improves = visitStamp[n] != gen || cand < distance[n];
                // Among equally cheap routes, prefer the predecessor nearest the straight start-to-goal line,
                // so paths read as a direct march rather than an axis-aligned staircase.
                if (!improves && cand == distance[n] && n != start
                    && LineDeviation(session, current, start, destination) + .001f < LineDeviation(session, previous[n], start, destination))
                    previous[n] = current;
                if (improves)
                {
                    visitStamp[n] = gen;
                    distance[n] = cand;
                    previous[n] = current;
                    if (openStamp[n] != gen)
                    {
                        openStamp[n] = gen;
                        open.Add(n);
                    }
                }
            }
        }

        if (visitStamp[destination] != gen)
            return false;

        totalCost = distance[destination];
        var reverse = new List<int>();
        int cursor = destination;
        reverse.Add(cursor);

        while (cursor != start)
        {
            cursor = previous[cursor];
            reverse.Add(cursor);
        }

        reverse.Reverse();
        path = reverse;
        return true;
    }

    /// <summary>
    /// Finds every cell the unit could name as a move destination for at most
    /// <paramref name="maxCost"/> movement points, in one search. A cell is in the result exactly
    /// when <see cref="TryFindPath"/> would succeed for it with a total cost within the limit:
    /// occupied cells and hostile zone-of-control cells can be entered but not passed through.
    /// </summary>
    public void CollectReachableCells(BattleSession session, BattleUnitState unit, BattleOccupancy occupancy, int maxCost, HashSet<int> reachable)
    {
        reachable.Clear();
        if (session == null || unit == null || occupancy == null || unit.CellIndex < 0)
            return;

        int cellCount = session.Map.CellCount;
        int start = unit.CellIndex;
        if (start >= cellCount)
            return;

        ReachabilityFloods++;
        int gen = BeginSearch(cellCount);
        open.Add(start);
        openStamp[start] = gen;
        visitStamp[start] = gen;
        distance[start] = 0;
        bool ignoresZoc = unit.Domain != BattleDomain.Land || BattleZoneOfControl.IgnoresZoc(unit);

        while (open.Count > 0)
        {
            // Cheapest open cell first; every step costs at least one, so a cell's cost is final here.
            int bestSlot = 0;
            for (int i = 1; i < open.Count; i++)
                if (distance[open[i]] < distance[open[bestSlot]]) bestSlot = i;
            int current = open[bestSlot];
            open[bestSlot] = open[open.Count - 1];
            open.RemoveAt(open.Count - 1);
            openStamp[current] = 0;

            int currentCost = distance[current];
            if (currentCost > maxCost)
                continue;
            reachable.Add(current);

            if (current != start)
            {
                if (occupancy.IsOccupied(current, unit.Domain, unit.OccupancyBand))
                    continue;
                if (!ignoresZoc && BattleZoneOfControl.IsEnemyZocCell(session, unit, current))
                    continue;
            }

            var cell = session.Map.GetCell(current);
            if (cell?.NeighborIndices == null)
                continue;

            for (int i = 0; i < cell.NeighborIndices.Length; i++)
            {
                int n = cell.NeighborIndices[i];
                var targetCell = session.Map.GetCell(n);
                if (targetCell == null || n < 0 || n >= cellCount || !targetCell.Supports(unit.Domain))
                    continue;
                if (unit.Domain == BattleDomain.Land && session.GetBlockingFortification(current, n, unit.Side) != null)
                    continue;

                int stepCost = ComputeStepCost(cell, targetCell, unit, session);
                if (stepCost >= 99)
                    continue;

                int cand = currentCost + stepCost;
                if (cand > maxCost)
                    continue;
                if (visitStamp[n] == gen && cand >= distance[n])
                    continue;

                visitStamp[n] = gen;
                distance[n] = cand;
                if (openStamp[n] != gen)
                {
                    openStamp[n] = gen;
                    open.Add(n);
                }
            }
        }
    }

    internal int ComputeStepCost(BattleCell from, BattleCell to, BattleUnitState unit, BattleSession session)
    {
        int cost = 1;

        // Terrain modifiers are deliberately land-only. Other domains share the
        // command/path interface without inheriting forests, rivers, or cliffs.
        if (unit.Domain != BattleDomain.Land)
            return cost;

        int delta = to.ElevationLevel - from.ElevationLevel;
        if (delta >= ruleset.cliffDeltaThreshold && !(unit.Snapshot?.TacticalProfile?.canCrossCliffs ?? false))
            return 999;

        var unitData = unit.Snapshot?.UnitData;
        if (delta > 0 && unitData?.ignoresTacticalUphillMovementPenalty != true)
            cost += ruleset.uphillCost;

        if (to.HasRiver && !(unit.Snapshot?.TacticalProfile?.ignoresRiverPenalty ?? false))
            cost += ruleset.riverEnterCost;

        if (to.IsForest && !(unit.Snapshot?.TacticalProfile?.ignoresForestMovementPenalty ?? false)
            && unitData?.ignoresTacticalForestMovementPenalty != true)
        {
            var role = unit.Snapshot?.TacticalProfile != null ? unit.Snapshot.TacticalProfile.role : BattleRole.LineInfantry;
            cost += role == BattleRole.HeavyInfantry || role == BattleRole.Cavalry ? ruleset.forestMoveCostHeavy : ruleset.forestMoveCostDefault;
        }

        return cost;
    }

    private int ExtractLowest(BattleSession session, int destination)
    {
        int bestIdx = 0;
        int bestTile = open[0];
        int bestScore = distance[bestTile] + HexDistanceHeuristic(session, bestTile, destination);

        for (int i = 1; i < open.Count; i++)
        {
            int tile = open[i];
            int score = distance[tile] + HexDistanceHeuristic(session, tile, destination);
            if (score < bestScore || (score == bestScore && tile < bestTile))
            {
                bestIdx = i;
                bestTile = tile;
                bestScore = score;
            }
        }

        // The pick depends only on score and cell index, so the list order is free to change.
        open[bestIdx] = open[open.Count - 1];
        open.RemoveAt(open.Count - 1);
        openStamp[bestTile] = 0;
        return bestTile;
    }

    private static float LineDeviation(BattleSession session, int cell, int start, int destination)
    {
        var map = session.Map;
        var c = map.GetCell(cell); var s = map.GetCell(start); var d = map.GetCell(destination);
        if (c == null || s == null || d == null) return 0f;
        Vector2 p = Planar(c), a = Planar(s), b = Planar(d);
        Vector2 line = b - a;
        float length = line.magnitude;
        if (length < .0001f) return (p - a).magnitude;
        Vector2 offset = p - a;
        return Mathf.Abs(line.x * offset.y - line.y * offset.x) / length;
    }

    private static Vector2 Planar(BattleCell c) => new Vector2(1.7320508f * (c.LocalQ + c.LocalR * .5f), 1.5f * c.LocalR);

    private static int HexDistanceHeuristic(BattleSession session, int a, int b)
    {
        var map = session?.Map;
        var from = map?.GetCell(a);
        var to = map?.GetCell(b);
        if (from == null || to == null)
            return Mathf.Abs(a - b);

        return BattleMap.AxialDistance(from, to);
    }
}
