using System.Collections.Generic;
using UnityEngine;

public static class BattleDeploymentBuilder
{
    public static void BuildDeploymentZones(BattleMap map, EngagementPreview preview, int depth)
    {
        if (map == null || map.CellCount == 0)
            return;

        if (preview.FortificationProfile != null)
        {
            BuildSiegeDeploymentZones(map);
            AssignRetreatExits(map);
            return;
        }

        if (preview.Theater == BattleTheater.DeepSpace)
        {
            int count = Mathf.Max(1, depth * 3);
            for (int i = 0; i < map.CellCount && i < count; i++)
            {
                map.Cells[i].DeploymentOwner = BattleSide.Attacker;
                map.Cells[i].IsReinforcementEntry = true;
            }
            for (int i = map.CellCount - 1, assigned = 0; i >= 0 && assigned < count; i--)
                if (!map.Cells[i].DeploymentOwner.HasValue)
                {
                    map.Cells[i].DeploymentOwner = BattleSide.Defender;
                    map.Cells[i].IsReinforcementEntry = true;
                    assigned++;
                }
            AssignRetreatExits(map);
            return;
        }

        var scores = new List<(int cellIndex, float score)>(map.CellCount);

        for (int i = 0; i < map.Cells.Count; i++)
        {
            var c = map.Cells[i];
            Vector2 delta = new Vector2(Mathf.Sqrt(3f)*(c.LocalQ+c.LocalR*.5f), 1.5f*c.LocalR);
            float score = Vector2.Dot(delta, preview.ApproachDirectionXZ);
            scores.Add((i, score));
        }

        scores.Sort((a, b) => a.score.CompareTo(b.score));

        int maxDistance=0;
        foreach(var c in map.Cells) maxDistance=Mathf.Max(maxDistance,Mathf.Max(Mathf.Abs(c.LocalQ),Mathf.Max(Mathf.Abs(c.LocalR),Mathf.Abs(c.LocalS))));
        // Each side owns its half of the board behind a small central gap, so armies start close enough to engage
        // on large boards. Reinforcements still arrive along the back edge.
        int gapCells=Mathf.Clamp(Mathf.RoundToInt(maxDistance*.25f),1,3);
        float frontLimit=(gapCells-.5f)*Mathf.Sqrt(3f);
        int entryCount=Mathf.Max(depth*2,maxDistance);
        float edgeCutoff=scores[Mathf.Min(scores.Count-1, entryCount)].score;
        float oppositeCutoff=scores[Mathf.Max(0, scores.Count-1-entryCount)].score;

        for (int i = 0; i < scores.Count; i++)
        {
            var cell = map.Cells[scores[i].cellIndex];
            if (!SupportsAnyDomain(cell)) continue;
            float score = scores[i].score;
            if (score <= -frontLimit || score <= edgeCutoff)
            {
                cell.DeploymentOwner = BattleSide.Attacker;
                cell.IsReinforcementEntry = score <= edgeCutoff;
            }
            else if (score >= frontLimit || score >= oppositeCutoff)
            {
                cell.DeploymentOwner = BattleSide.Defender;
                cell.IsReinforcementEntry = score >= oppositeCutoff;
            }
        }

        EnsureDomainDeployment(map, scores, preview.AttackerUnits, BattleSide.Attacker);
        EnsureDomainDeployment(map, scores, preview.DefenderUnits, BattleSide.Defender);
        AssignRetreatExits(map);
    }

    // On coast boards one half can be nearly all water or all land. Give a side the nearest free cells
    // its units can actually stand on, so ships or troops are not forced into reserve.
    private static void EnsureDomainDeployment(BattleMap map, List<(int cellIndex, float score)> sortedScores,
        List<BattleUnitSnapshot> units, BattleSide side)
    {
        var needed = new Dictionary<BattleDomain, int>();
        foreach (var u in units)
            if (u != null && (u.Domain == BattleDomain.Land || u.Domain == BattleDomain.NavalSurface || u.Domain == BattleDomain.Underwater))
                needed[u.Domain] = needed.TryGetValue(u.Domain, out int n) ? n + 1 : 1;

        foreach (var pair in needed)
        {
            int owned = 0;
            foreach (var c in map.Cells) if (c.DeploymentOwner == side && c.Supports(pair.Key)) owned++;
            for (int k = 0; k < sortedScores.Count && owned < pair.Value; k++)
            {
                int i = side == BattleSide.Attacker ? k : sortedScores.Count - 1 - k;
                var cell = map.Cells[sortedScores[i].cellIndex];
                if (cell.DeploymentOwner.HasValue || !cell.Supports(pair.Key)) continue;
                cell.DeploymentOwner = side;
                owned++;
            }
        }
    }

    private static void BuildSiegeDeploymentZones(BattleMap map)
    {
        foreach (var cell in map.Cells)
        {
            cell.DeploymentOwner = cell.IsFortifiedInterior ? BattleSide.Defender : BattleSide.Attacker;
            cell.IsReinforcementEntry = !cell.IsFortifiedInterior;
        }
        // Perimeter structures are defender positions, but never attacker deployment cells.
        foreach (var cell in map.Cells)
            if (cell.HasHardCover && cell.DeploymentOwner == BattleSide.Attacker)
            { cell.DeploymentOwner = BattleSide.Defender; cell.IsReinforcementEntry = false; }
    }

    private static void AssignRetreatExits(BattleMap map)
    {
        foreach (BattleSide side in System.Enum.GetValues(typeof(BattleSide)))
        {
            var candidates = new List<BattleCell>();
            int minimumDegree = int.MaxValue;
            for (int i = 0; i < map.Cells.Count; i++)
            {
                var cell = map.Cells[i];
                if (cell.DeploymentOwner != side) continue;
                int degree = cell.NeighborIndices?.Length ?? 0;
                if (degree < minimumDegree) { candidates.Clear(); minimumDegree = degree; }
                if (degree == minimumDegree) candidates.Add(cell);
            }
            candidates.Sort((a, b) => a.BattleIndex.CompareTo(b.BattleIndex));
            int exits = Mathf.Min(3, candidates.Count);
            for (int i = 0; i < exits; i++)
            {
                candidates[i].RetreatExitForSide = side;
                candidates[i].StrategicExitTile = candidates[i].CampaignTileIndex;
            }
        }
    }

    private static bool SupportsAnyDomain(BattleCell cell) =>
        cell.SupportsLand || cell.SupportsNavalSurface || cell.SupportsUnderwater ||
        cell.SupportsAir || cell.SupportsOrbit || cell.SupportsSpace;
}
