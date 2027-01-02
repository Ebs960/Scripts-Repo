using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public sealed class BattleParticipantCollector
{
    private readonly BattleRuleset ruleset;

    public BattleParticipantCollector(BattleRuleset ruleset)
    {
        this.ruleset = ruleset;
    }

    /// <param name="anchorTile">Where the battle is fought when the defender lives in a camp and has no tile of its own.</param>
    public bool TryBuildPreview(CombatUnit attacker, CombatUnit defender, out EngagementPreview preview, int anchorTile = -1)
    {
        preview = new EngagementPreview
        {
            Attacker = attacker,
            Defender = defender,
            Mode = EngagementModeResolver.ResolveEngagementMode(attacker, defender),
            IsValid = false,
        };

        if (attacker == null || defender == null)
        {
            preview.RejectionReason = "missing attacker or defender";
            return false;
        }

        if (preview.Mode != EngagementMode.TacticalBattle)
        {
            preview.RejectionReason = "engagement mode not tactical";
            return false;
        }

        var decision = BattleTheaterResolver.ResolveBattleTheater(attacker, defender);
        if (!decision.IsValid)
        {
            preview.RejectionReason = decision.RejectionReason;
            return false;
        }
        preview.Theater = decision.Theater;
        preview.SpaceRegionId = decision.SpaceRegionId;
        preview.AllowsManualBattle = decision.AllowsManualBattle;
        preview.AllowsRetreat = decision.AllowsRetreat;
        preview.AllowsCancel = decision.AllowsCancel;

        // A single planetary battle space cannot mix tile indices from different
        // planets. Interplanetary scripted attacks use the documented fallback
        // until the campaign exposes a shared deep-space region identifier.
        if (decision.Theater != BattleTheater.DeepSpace && attacker.planetIndex != defender.planetIndex)
        {
            preview.RejectionReason = "different battle-space regions";
            return false;
        }

        preview.PlanetIndex = decision.PlanetIndex;
        preview.AnchorTile = decision.Theater == BattleTheater.DeepSpace ? defender.currentSpaceTileIndex : anchorTile >= 0 ? anchorTile : defender.currentTileIndex;
        preview.RandomSeed = BattleSeedBuilder.Build(attacker, defender, decision, GameManager.Instance != null ? GameManager.Instance.currentTurn : 0);

        var attackerUnits = CollectArmyCombatUnits(attacker);
        var defenderUnits = CollectArmyCombatUnits(defender);
        if (attackerUnits == null || defenderUnits == null)
        {
            preview.RejectionReason = "packed fleet membership is invalid";
            return false;
        }

        AddSnapshots(attackerUnits, preview.AttackerUnits, preview.Theater);
        AddSnapshots(defenderUnits, preview.DefenderUnits, preview.Theater);

        if (preview.AttackerUnits.Count == 0 || preview.DefenderUnits.Count == 0)
        {
            preview.RejectionReason = "empty participant side";
            return false;
        }

        // Reinforcement support: find nearby allied armies and queue them as reserve groups.
        BuildReinforcements(preview, attacker.owner, defender.owner);
        JoinAtOnce(preview, attacker.currentTileIndex);

        preview.IsValid = true;
        return true;
    }

    public bool TryBuildPreview(CampaignBattleParty attacker, CampaignBattleParty defender, out EngagementPreview preview)
    {
        var attackerUnit = attacker?.CombatUnits?.FirstOrDefault(x => x != null && x.currentHealth > 0);
        var defenderUnit = defender?.CombatUnits?.FirstOrDefault(x => x != null && x.currentHealth > 0);
        if (!TryBuildPreview(attackerUnit, defenderUnit, out preview, defender != null ? defender.CampaignTileIndex : -1)) return false;
        preview.AttackerParty = attacker;
        preview.DefenderParty = defender;
        preview.PlanetIndex = defender.PlanetIndex;
        preview.AnchorTile = preview.Theater == BattleTheater.DeepSpace ? defenderUnit.currentSpaceTileIndex : defender.CampaignTileIndex;
        preview.AttackerUnits.Clear();
        preview.DefenderUnits.Clear();
        if (!TryCollectPartySnapshots(attacker, defender, preview.AttackerUnits, preview.DefenderUnits,
            preview.Theater, out string reason))
        {
            preview.IsValid = false;
            preview.RejectionReason = reason;
            return false;
        }
        // Found anew: whoever fights from a camp from the start is not one of the reserves as well.
        preview.Reinforcements.Clear();
        BuildReinforcements(preview, attacker.Owner, defender.Owner);
        JoinAtOnce(preview, attacker.CampaignTileIndex);
        preview.IsValid = true;
        return true;
    }

    // An army that stands on the same tile as its side does not have to march up first.
    private void JoinAtOnce(EngagementPreview preview, int attackerTile)
    {
        if (preview.Theater == BattleTheater.DeepSpace) return;
        for (int i = preview.Reinforcements.Count - 1; i >= 0; i--)
        {
            var group = preview.Reinforcements[i];
            var side = group.Side == BattleSide.Attacker ? preview.AttackerUnits : preview.DefenderUnits;
            int home = group.Side == BattleSide.Attacker ? attackerTile : preview.AnchorTile;
            if (home < 0 || group.OriginCampaignTile != home || group.Domain != BattleDomain.Land && group.Domain != BattleDomain.NavalSurface) continue;
            if (side.Count + group.Units.Count > Mathf.Max(ruleset.maxInitialUnitsPerSide, 10)) continue;
            side.AddRange(group.Units);
            preview.Reinforcements.RemoveAt(i);
        }
    }

    /// <summary>
    /// Party-based participant collection for Band engagements. It only snapshots the parties'
    /// real CombatUnits; Band and civilian objects cannot enter tactical state.
    /// </summary>
    public bool TryCollectPartySnapshots(CampaignBattleParty attacker, CampaignBattleParty defender,
        List<BattleUnitSnapshot> attackerSnapshots, List<BattleUnitSnapshot> defenderSnapshots,
        BattleTheater theater, out string rejectionReason)
    {
        rejectionReason = string.Empty;
        if (attacker == null || defender == null || attackerSnapshots == null || defenderSnapshots == null)
        { rejectionReason = "missing battle party or snapshot destination"; return false; }
        if (theater != BattleTheater.DeepSpace && attacker.PlanetIndex != defender.PlanetIndex)
        { rejectionReason = "different planets"; return false; }
        AddSnapshots(new List<CombatUnit>(attacker.CombatUnits), attackerSnapshots, theater);
        AddSnapshots(new List<CombatUnit>(defender.CombatUnits), defenderSnapshots, theater);
        if (attackerSnapshots.Count == 0 || defenderSnapshots.Count == 0)
        { rejectionReason = "empty participant side"; return false; }
        return true;
    }

    private void AddSnapshots(List<CombatUnit> sourceUnits, List<BattleUnitSnapshot> snapshots, BattleTheater theater)
    {
        for (int i = 0; i < sourceUnits.Count; i++)
        {
            var cu = sourceUnits[i];
            if (cu == null || cu.currentHealth <= 0)
                continue;
            BattleDomain domain = BattleDomainResolver.Resolve(cu);
            bool assignedNavalAircraft = domain == BattleDomain.Air && cu.IsTransported
                && cu.TransportingUnit != null
                && BattleDomainResolver.Resolve(cu.TransportingUnit) == BattleDomain.NavalSurface;
            if (!BattleTheaterResolver.AllowsDomain(theater, domain, assignedNavalAircraft))
                continue;

            var profile = BattleProfileInference.Resolve(cu.data);
            int move = profile != null ? Mathf.Max(1, profile.tacticalMovePoints) : 3;
            int actions = profile != null ? Mathf.Max(1, profile.tacticalActionPoints) : 1;
            snapshots.Add(new BattleUnitSnapshot(cu, profile, move, actions));
        }
    }

    private static List<CombatUnit> CollectArmyCombatUnits(CombatUnit root)
    {
        var list = new List<CombatUnit>();
        var seen = new HashSet<CombatUnit>();
        List<CombatUnit> members;
        if (root.isPackedInSpaceFleet)
        {
            if (!SpaceFleetManager.TryGetPackedBattleMembers(root, out members)) return null;
        }
        else members = CampaignArmyService.GetMembers(root);
        for (int i = 0; i < members.Count; i++)
            AddUnitAndCargo(members[i], list, seen);

        return list;
    }

    private static void AddUnitAndCargo(CombatUnit unit, List<CombatUnit> result, HashSet<CombatUnit> seen)
    {
        if (unit == null || !seen.Add(unit))
            return;
        result.Add(unit);
        var cargo = unit.GetTransportedUnits();
        for (int i = 0; i < cargo.Count; i++)
            AddUnitAndCargo(cargo[i], result, seen);
    }

    private void BuildReinforcements(EngagementPreview preview, Civilization attackerCiv, Civilization defenderCiv)
    {
        if (preview.Theater == BattleTheater.DeepSpace)
        {
            BuildSpaceReinforcements(preview, attackerCiv, defenderCiv);
            return;
        }
        var ts = TileSystem.GetForPlanet(preview.PlanetIndex) ?? TileSystem.Instance;
        if (ts == null)
            return;

        var queue = new Queue<(int tile, int depth)>();
        var participants = new HashSet<int>();
        AddRuntimeIds(preview.AttackerUnits, participants);
        AddRuntimeIds(preview.DefenderUnits, participants);
        var seen = new HashSet<int> { preview.AnchorTile };
        queue.Enqueue((preview.AnchorTile, 0));

        while (queue.Count > 0)
        {
            var (tile, depth) = queue.Dequeue();
            if (depth > ruleset.reinforcementRadius)
                continue;

            var occ = TileOccupancyManager.GetForPlanet(preview.PlanetIndex) ?? TileOccupancyManager.Instance;
            foreach (TileLayer layer in System.Enum.GetValues(typeof(TileLayer)))
            {
                var units = occ != null ? occ.GetAllOccupantObjects(tile, layer) : null;
                if (units == null) continue;
                var domain = DomainForLayer(layer);

                // On the map one soldier stands for his army; all of them come.
                foreach (var cu in ArmiesOf(units))
                {
                    if (cu == null || cu.currentHealth <= 0)
                        continue;

                    if (cu == preview.Attacker || cu == preview.Defender)
                        continue;

                    BattleDomain candidateDomain = BattleDomainResolver.Resolve(cu);
                    // Underwater air support requires an explicit carrier/naval assignment;
                    // transported aircraft satisfy that relationship, arbitrary nearby air does not.
                    bool assignedNavalAircraft = candidateDomain == BattleDomain.Air && cu.IsTransported
                        && cu.TransportingUnit != null
                        && BattleDomainResolver.Resolve(cu.TransportingUnit) == BattleDomain.NavalSurface;
                    if (!BattleTheaterResolver.AllowsDomain(preview.Theater, candidateDomain, assignedNavalAircraft))
                        continue;

                    int runtimeId = cu.gameObject != null ? cu.gameObject.GetRuntimeId() : 0;
                    if (runtimeId != 0 && !participants.Add(runtimeId))
                        continue;
                    if (!CanReinforce(cu, out _)) continue;

                    // Wild animals never summon unrelated nearby wildlife as reinforcements.
                    if (cu.owner == null)
                        continue;

                    if (cu.owner == attackerCiv)
                    {
                        if (!HasStrategicAccess(preview, cu, tile, ts)) continue;
                        var profile = BattleProfileInference.Resolve(cu.data);
                        var snapshot = new BattleUnitSnapshot(cu, profile, profile != null ? profile.tacticalMovePoints : 3, profile != null ? profile.tacticalActionPoints : 1);
                        var group = GetOrCreateReserve(preview, BattleSide.Attacker, tile, BattleDomainResolver.Resolve(cu), preview.Theater, snapshot.FormationId);
                        ConfigureArrival(group, depth, cu); group.Units.Add(snapshot);
                    }
                    else if (cu.owner == defenderCiv)
                    {
                        if (!HasStrategicAccess(preview, cu, tile, ts)) continue;
                        var profile = BattleProfileInference.Resolve(cu.data);
                        var snapshot = new BattleUnitSnapshot(cu, profile, profile != null ? profile.tacticalMovePoints : 3, profile != null ? profile.tacticalActionPoints : 1);
                        var group = GetOrCreateReserve(preview, BattleSide.Defender, tile, BattleDomainResolver.Resolve(cu), preview.Theater, snapshot.FormationId);
                        ConfigureArrival(group, depth, cu); group.Units.Add(snapshot);
                    }
                }
            }

            var neigh = ts.GetNeighbors(tile);
            for (int i = 0; i < neigh.Length; i++)
            {
                if (seen.Add(neigh[i]))
                    queue.Enqueue((neigh[i], depth + 1));
            }
        }
    }

    private static List<CombatUnit> ArmiesOf(List<GameObject> occupants)
    {
        var all = new List<CombatUnit>();
        foreach (var occupant in occupants)
        {
            var unit = occupant != null ? occupant.GetComponent<CombatUnit>() : null;
            if (unit == null) continue;
            if (!CampaignArmyService.IsLandArmy(unit)) { if (!all.Contains(unit)) all.Add(unit); continue; }
            foreach (var member in CampaignArmyService.GetMembers(unit)) if (member != null && !all.Contains(member)) all.Add(member);
        }
        return all;
    }

    private bool HasStrategicAccess(EngagementPreview preview, CombatUnit unit, int origin, TileSystem tileSystem)
    {
        BattleDomain domain = BattleDomainResolver.Resolve(unit);
        if (domain == BattleDomain.Orbit)
            return unit.planetIndex == preview.PlanetIndex;
        if (domain == BattleDomain.Air)
        {
            bool carrierAssigned = unit.IsTransported && unit.TransportingUnit != null;
            int range = Mathf.Max(1, unit.data != null ? unit.data.baseMovePoints : 1);
            return carrierAssigned || tileSystem.GetWrappedHexDistance(origin, preview.AnchorTile) <= range;
        }

        var seen = new HashSet<int> { origin };
        var queue = new Queue<(int tile, int distance)>();
        queue.Enqueue((origin, 0));
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (current.tile == preview.AnchorTile) return true;
            if (current.distance >= ruleset.reinforcementRadius) continue;
            var neighbors = tileSystem.GetNeighbors(current.tile);
            for (int i = 0; i < neighbors.Length; i++)
            {
                int next = neighbors[i];
                if (!HexEdgeTraversal.CanCross(tileSystem, current.tile, next, unit) || !seen.Add(next)) continue;
                var data = tileSystem.GetTileData(next);
                if (data == null || !UnitLayerRules.CanUnitUseTileOnLayer(unit, data, unit.currentLayer)) continue;
                queue.Enqueue((next, current.distance + 1));
            }
        }
        return false;
    }

    private BattleReinforcementGroup GetOrCreateReserve(
        EngagementPreview preview,
        BattleSide side,
        int tile,
        BattleDomain domain,
        BattleTheater theater,
        string formationId)
    {
        for (int i = 0; i < preview.Reinforcements.Count; i++)
        {
            var group = preview.Reinforcements[i];
            if (group.Side == side
                && group.OriginCampaignTile == tile
                && group.Domain == domain
                && group.Theater == theater
                && group.FormationId == formationId)
                return group;
        }

        var reserve = NewReserve(side, tile, domain, theater, formationId);
        preview.Reinforcements.Add(reserve);
        return reserve;
    }

    private void BuildSpaceReinforcements(EngagementPreview preview, Civilization attackerCiv, Civilization defenderCiv)
    {
        var grid = SpaceWorldManager.Instance != null ? SpaceWorldManager.Instance.Grid
            : (SpaceCombatManager.Instance != null ? SpaceCombatManager.Instance.spaceGrid : null);
        if (grid == null)
            return;

        var participants = new HashSet<int>();
        AddRuntimeIds(preview.AttackerUnits, participants);
        AddRuntimeIds(preview.DefenderUnits, participants);

        foreach (var unit in UnitRegistry.GetCombatUnits())
        {
            if (unit == null || unit.currentHealth <= 0 || !BattleTheaterResolver.IsOnSpaceMap(unit))
                continue;

            int runtimeId = unit.gameObject != null ? unit.gameObject.GetRuntimeId() : 0;
            if (runtimeId == 0 || participants.Contains(runtimeId))
                continue;
            var route = new SpaceHexPathfinder(grid).FindPath(unit.currentSpaceTileIndex, preview.AnchorTile);
            if (route == null || route.Count == 0 || route.Count - 1 > ruleset.reinforcementRadius)
                continue;
            if (unit.owner == null || (unit.owner != attackerCiv && unit.owner != defenderCiv))
                continue;
            if (!BattleTheaterResolver.AllowsDomain(BattleTheater.DeepSpace, BattleDomainResolver.Resolve(unit)))
                continue;
            if (!CanReinforce(unit, out _)) continue;

            participants.Add(runtimeId);
            unit.EnsureMilitaryFormationIdentity();
            var profile = BattleProfileInference.Resolve(unit.data);
            var snapshot = new BattleUnitSnapshot(unit, profile, profile != null ? profile.tacticalMovePoints : 3, profile != null ? profile.tacticalActionPoints : 1);
            BattleSide side = unit.owner == attackerCiv ? BattleSide.Attacker : BattleSide.Defender;
            var group = GetOrCreateReserve(preview, side, unit.currentSpaceTileIndex, BattleDomain.Space, BattleTheater.DeepSpace, snapshot.FormationId);
            group.OriginSpaceRegion = unit.currentSpaceTileIndex;
            ConfigureArrival(group, route.Count - 1, unit);
            group.Units.Add(snapshot);
        }
    }

    private BattleReinforcementGroup NewReserve(BattleSide side, int tile, BattleDomain domain, BattleTheater theater, string formationId) => new()
    {
        ReinforcementGroupId = StableReserveGroupId(side, tile, domain, formationId),
        FormationId = formationId,
        Side = side,
        Theater = theater,
        OriginCampaignTile = tile,
        AvailableFromRound = ruleset.reinforcementStartRound,
        Domain = domain,
        EntryMethod = domain switch
        {
            BattleDomain.NavalSurface => BattleEntryMethod.NavalEdge,
            BattleDomain.Underwater => BattleEntryMethod.UnderwaterEdge,
            BattleDomain.Air => BattleEntryMethod.AirArrival,
            BattleDomain.Orbit => BattleEntryMethod.OrbitalArrival,
            BattleDomain.Space => BattleEntryMethod.SpaceArrival,
            _ => BattleEntryMethod.LandEdge,
        },
    };

    private void ConfigureArrival(BattleReinforcementGroup group, int distance, CombatUnit unit)
    {
        int speed = Mathf.Max(1, unit != null && unit.data != null ? unit.data.baseMovePoints : 1);
        int travelRounds = Mathf.Max(1, Mathf.CeilToInt(distance / (float)speed));
        group.StrategicDistance = Mathf.Max(group.StrategicDistance, distance);
        group.AvailableFromRound = Mathf.Max(ruleset.reinforcementStartRound, 1 + travelRounds);
        group.DelayReason = travelRounds > 1 ? $"strategic route requires {travelRounds} rounds at speed {speed}" : string.Empty;
        group.IsEligible = true; group.EligibilityReason = "eligible strategic route";
    }

    private static bool CanReinforce(CombatUnit unit, out string reason)
    {
        if (unit == null || unit.currentHealth <= 0) { reason = "destroyed or unavailable"; return false; }
        if (!unit.HasInitiatedArmyBattleThisTurn &&
            (unit.hasActedThisTurn || unit.currentMovePoints <= 0 && unit.CurrentAttackPoints <= 0))
        { reason = "no strategic action or movement remaining"; return false; }
        if (unit.IsTransported && (unit.TransportingUnit == null || unit.TransportingUnit.currentHealth <= 0))
        { reason = "transport relationship is invalid"; return false; }
        if (string.IsNullOrEmpty(unit.EnsureMilitaryFormationIdentity()))
        { reason = "formation identity is invalid"; return false; }
        reason = string.Empty; return true;
    }

    private static BattleDomain DomainForLayer(TileLayer layer) => layer switch
    {
        TileLayer.Underwater => BattleDomain.Underwater,
        TileLayer.Atmosphere => BattleDomain.Air,
        TileLayer.Orbit => BattleDomain.Orbit,
        _ => BattleDomain.Land,
    };

    private static int StableReserveGroupId(BattleSide side, int tile, BattleDomain domain, string formationId)
    {
        unchecked
        {
            int hash = ((tile + 1) * 397) ^ ((int)side * 31) ^ (int)domain;
            if (!string.IsNullOrEmpty(formationId))
            {
                for (int i = 0; i < formationId.Length; i++)
                    hash = (hash * 31) ^ formationId[i];
            }
            return hash;
        }
    }

    private static void AddRuntimeIds(List<BattleUnitSnapshot> snapshots, HashSet<int> ids)
    {
        for (int i = 0; i < snapshots.Count; i++)
            if (snapshots[i].CampaignRuntimeId != 0)
                ids.Add(snapshots[i].CampaignRuntimeId);
    }
}

public static class BattleProfileInference
{
    public static TacticalUnitProfile Resolve(CombatUnitData data)
    {
        if (data == null)
            return null;

        return data.tacticalUnitProfile;
    }
}
