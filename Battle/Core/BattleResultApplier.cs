using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public sealed class BattleResultApplier
{
    private readonly IBattleCampaignPlacementService placement = new BattleCampaignPlacementService();
    public void Apply(BattleResult result, EngagementPreview preview)
    {
        if (result == null || result.CampaignApplied)
            return;
        if (preview == null)
        { Debug.LogError("[BattleResultApplier] Result cannot be applied without its campaign engagement context."); return; }
        // From here on a second call must not do anything, even if something below fails.
        result.CampaignApplied = true;
        if (result.ResolutionType == BattleResolutionType.Invalid)
        {
            // Nobody won and nobody lost. Only the attack itself is spent, or the same fight would begin again and again.
            if (preview.AttackerParty?.BandHost != null) preview.AttackerParty.BandHost.SpendAttack();
            return;
        }

        var byId = BuildUnitLookup(preview);
        var deferredCargo = new List<BattleUnitOutcome>();
        var fleetPlacements = new Dictionary<SpaceFleet, int>();
        var victor = result.WinningSide == BattleSide.Attacker
            ? preview.AttackerParty?.Owner ?? preview.Attacker?.owner
            : preview.DefenderParty?.Owner ?? preview.Defender?.owner;
        var harvest = new List<(CombatUnitData prey, int food)>();
        float hunterBonus = GetHunterFoodBonus(result, byId, victor);
        var initiatingArmy = new HashSet<CombatUnit>();
        if (preview.AttackerParty == null || preview.AttackerParty.Kind == CampaignBattlePartyKind.Army)
        {
            var attacker = preview.AttackerParty?.ArmyRepresentative ?? preview.Attacker;
            if (CampaignArmyService.IsLandArmy(attacker))
                initiatingArmy.UnionWith(CampaignArmyService.GetMembers(attacker));
        }

        // First those who fell: whoever takes their place at the head of an army has to be known before the army is moved.
        // Then the losers, so that the ground is free when the winners move onto it.
        advancing = initiatingArmy;
        foreach (var outcome in result.UnitOutcomes.OrderBy(o => o.Died ? 0 : o.Side != result.WinningSide ? 1 : 2).ToList())
        {
            if (!byId.TryGetValue(outcome.CampaignRuntimeId, out var unit) || unit == null)
                continue;

            // A queued reinforcement that never crossed a tactical entry edge
            // retains its campaign orders, action, XP, health, and location.
            if (!outcome.Participated)
                continue;

            unit.ClearCampaignOrdersForBattle();
            if (preview.Theater == BattleTheater.DeepSpace)
            {
                unit.queuedSpacePath?.Clear();
                unit.queuedSpacePathCursor = 0;
                var fleet = unit.isPackedInSpaceFleet ? SpaceFleetManager.Instance?.GetFleet(unit.spaceFleetId) : null;
                if (fleet != null) { fleet.queuedPath?.Clear(); fleet.queuedPathCursor = 0; }
            }
            if (!CampaignArmyService.IsLandArmy(unit) || initiatingArmy.Contains(unit))
                unit.MarkCampaignActionConsumedByBattle();
            unit.ApplyBattleExperience(outcome.ExperienceGained);

            if (outcome.Died)
            {
                if (outcome.Side != result.WinningSide && unit.owner == null &&
                    unit.data != null && unit.data.unitType == CombatCategory.Animal)
                    harvest.Add((unit.data, HuntingRewards.GetFood(victor, unit.data, preview.PlanetIndex, preview.AnchorTile, hunterBonus)));
                unit.KillFromBattle();
                CombatUnit killer = null;
                if (outcome.HasKillerAttribution)
                    byId.TryGetValue(outcome.KillerCampaignRuntimeId, out killer);
                var killerCivilization = killer?.owner ?? FindCivilizationByMapActorSlot(outcome.KillerCivilizationMapActorSlot);
                if (outcome.HasKillerAttribution && (killer != null || killerCivilization != null))
                    GameEventManager.Instance?.RaiseMissionUnitKilledEvent(killer, unit, killerCivilization);
                continue;
            }

            // An animal that was hurt remembers it and flees or fights back on the map.
            if (outcome.FinalHealth < unit.currentHealth && unit.owner == null && unit.data != null && unit.data.unitType == CombatCategory.Animal)
                AnimalManager.Instance?.MarkAnimalAsAttacked(unit);
            unit.ApplyBattleHealth(outcome.FinalHealth);

            if (outcome.IsEmbarked)
            {
                deferredCargo.Add(outcome);
                continue;
            }

            // Whoever fought from a camp goes back into it.
            if (unit.IsBandGarrisoned) continue;
            PlaceSurvivor(result, preview, unit, outcome, fleetPlacements);
        }
        if (preview.AttackerParty?.BandHost != null) preview.AttackerParty.BandHost.SpendAttack();

        for (int i = 0; i < deferredCargo.Count; i++)
        {
            var outcome = deferredCargo[i];
            if (!byId.TryGetValue(outcome.CampaignRuntimeId, out var cargo) || cargo == null)
                continue;
            if (byId.TryGetValue(outcome.CarrierOrTransportCampaignRuntimeId, out var carrier)
                && carrier != null
                && carrier.currentHealth > 0
                && carrier.TryRestoreBattleCargo(cargo))
                continue;

            PlaceSurvivor(result, preview, cargo, outcome, fleetPlacements);
        }

        foreach (var pair in fleetPlacements)
        {
            var fleet = pair.Key;
            foreach (int id in fleet.memberUnitIds)
            {
                var member = UnitRegistry.GetObject(id)?.GetComponent<CombatUnit>();
                if (member == null || member.currentHealth <= 0) continue;
                if (SpaceShipMovementController.Instance == null || !SpaceShipMovementController.Instance.PlaceOnSpaceTile(member, pair.Value))
                    Debug.LogError($"[BattleResultApplier] Could not restore fleet {fleet.fleetId} member {id} to its formation.");
            }
            fleet.currentSpaceTileIndex = pair.Value;
            fleet.location = SpaceLocation.InSpace(pair.Value);
        }

        if (preview.Theater != BattleTheater.DeepSpace)
            foreach (var unit in byId.Values) BattleCampaignPlacementService.Settle(unit);
        foreach (var unit in byId.Values)
            if (unit != null && unit.currentHealth > 0)
            {
                CampaignArmyService.RefreshPresentation(unit);
                CivilianAttachmentService.SynchronizeFormationLocation(unit);
            }
        ApplyCivilianFormationFate(result, preview);
        ApplyBandObjectiveResult(result, preview);
        ApplyHerdObjectiveResult(result, preview);
        ApplySiegeObjectiveResult(result, preview);
        foreach (var (prey, food) in harvest) HuntingRewards.Award(victor, prey, food);
        CrisisManager.Instance?.ReportBattleResolved(result, preview, victor);
    }

    private static Civilization FindCivilizationByMapActorSlot(int mapActorSlot)
    {
        var civilizations = CivilizationManager.Instance?.civilizations;
        if (mapActorSlot < 0 || civilizations == null) return null;
        for (int i = 0; i < civilizations.Count; i++)
            if (civilizations[i] != null && civilizations[i].MapActorSlot == mapActorSlot)
                return civilizations[i];
        return null;
    }

    private static float GetHunterFoodBonus(BattleResult result, Dictionary<int, CombatUnit> units, Civilization victor)
    {
        float best = 0f;
        if (victor == null) return best;
        foreach (var outcome in result.UnitOutcomes)
            if (outcome.Participated && outcome.Side == result.WinningSide &&
                units.TryGetValue(outcome.CampaignRuntimeId, out var unit) && unit != null && unit.data != null)
                best = Mathf.Max(best, unit.data.huntingFoodBonusPct);
        return best;
    }

    private static void ApplySiegeObjectiveResult(BattleResult result, EngagementPreview preview)
    {
        if (preview.SiegeType != BattleSiegeType.Settlement && preview.SiegeType != BattleSiegeType.FortifiedSettlement) return;
        if (result.WinningSide != BattleSide.Attacker || result.ResolutionType == BattleResolutionType.AttackerRetreated) return;
        var ts=TileSystem.GetForPlanet(preview.PlanetIndex)??TileSystem.Instance;
        var city=ts?.GetTileData(preview.AnchorTile)?.controllingCity;
        Civilization attacker=preview.Attacker?.owner??preview.AttackerParty?.Owner;
        if(city==null||attacker==null||city.owner==attacker)return;
        // Reuse the authoritative City surrender/territory transfer flow rather than duplicating ownership mutation.
        city.CaptureBy(attacker);
    }

    private static void ApplyCivilianFormationFate(BattleResult result, EngagementPreview preview)
    {
        if (preview.Theater == BattleTheater.DeepSpace) return;
        var losing = result.WinningSide == BattleSide.Attacker ? preview.DefenderParty : preview.AttackerParty;
        var winning = result.WinningSide == BattleSide.Attacker ? preview.AttackerParty : preview.DefenderParty;
        if (losing == null || losing.Kind != CampaignBattlePartyKind.Army ||
            losing.CombatUnits.Any(x => x != null && x.currentHealth > 0)) return;
        var victor = winning?.CombatUnits?.FirstOrDefault(x => x != null && x.currentHealth > 0);
        CivilianAttachmentService.ResolveFormationLoss(losing.Owner, losing.ArmyFormationId, victor);
    }

    // A Band that loses a battle and its people in it is lost. If it wins, those who hid or were only hurt carry on.
    private static void ApplyBandObjectiveResult(BattleResult result, EngagementPreview preview)
    {
        var losingParty = result.WinningSide == BattleSide.Attacker ? preview.DefenderParty : preview.AttackerParty;
        var winningParty = result.WinningSide == BattleSide.Attacker ? preview.AttackerParty : preview.DefenderParty;
        foreach (var party in new[] { losingParty, winningParty })
        {
            var band = party?.Kind == CampaignBattlePartyKind.BandGarrison ? party.BandHost : null;
            if (band == null) continue;
            bool lost = party == losingParty;
            var folk = result.UnitOutcomes.FirstOrDefault(o => o != null && party.CombatUnits.Any(u => u != null && band.Data != null &&
                u.data == band.Data.peopleUnit && u.gameObject.GetRuntimeId() == o.CampaignRuntimeId));
            bool fell = folk != null ? folk.Died : lost;
            if (!fell)
            {
                // The people got away. An overrun camp loses some of them and part of the stores; whoever attacked and lost only goes home.
                if (lost && party == preview.DefenderParty) band.ApplyRaid();
                continue;
            }

            if (!lost)
            {
                band.BuryTheFallen();
                continue;
            }

            // Legitimate survivors withdraw as their old owner's real army before the objective changes hands.
            band.ReleaseSurvivingGarrisonAsArmy();
            var victor = winningParty?.CombatUnits?.FirstOrDefault(x => x != null && x.currentHealth > 0);
            if (victor != null && victor.data != null && victor.data.unitType == CombatCategory.Animal) band.DestroyBand(BandLossReason.AnimalAttack);
            else if (winningParty?.Owner != null) band.Capture(winningParty.Owner);
            else band.DestroyBand(BandLossReason.Raid);
        }
    }

    private static void ApplyHerdObjectiveResult(BattleResult result, EngagementPreview preview)
    {
        var losing = result.WinningSide == BattleSide.Attacker ? preview.DefenderParty : preview.AttackerParty;
        var winning = result.WinningSide == BattleSide.Attacker ? preview.AttackerParty : preview.DefenderParty;
        var objective = losing?.Kind == CampaignBattlePartyKind.HerdGarrison ? losing : winning?.Kind == CampaignBattlePartyKind.HerdGarrison ? winning : null;
        var herd = objective?.HerdHost; if (herd == null) return;
        if (objective == losing)
        {
            herd.ReleaseSurvivingGarrisonAsArmy();
            var victor = winning?.CombatUnits?.FirstOrDefault(x => x != null && x.currentHealth > 0);
            if (victor != null && victor.data != null && victor.data.unitType == CombatCategory.Animal) herd.ResolveLivestockRaid();
            else if (winning?.Owner != null) herd.Capture(winning.Owner);
        }
        else
        {
            foreach (var unit in herd.MilitaryGarrison.Where(x => x != null && x.currentHealth > 0).ToList())
                if (unit.storedInHerd != herd) herd.TryAddToGarrison(unit);
        }
    }

    private static Dictionary<int, CombatUnit> BuildUnitLookup(EngagementPreview preview)
    {
        var map = new Dictionary<int, CombatUnit>();

        AddSide(preview.AttackerUnits, map);
        AddSide(preview.DefenderUnits, map);
        for (int i = 0; i < preview.Reinforcements.Count; i++)
            AddSide(preview.Reinforcements[i].Units, map);

        return map;
    }

    private static void AddSide(List<BattleUnitSnapshot> snapshots, Dictionary<int, CombatUnit> map)
    {
        for (int i = 0; i < snapshots.Count; i++)
        {
            var s = snapshots[i];
            if (s?.SourceUnit == null)
                continue;

            map[s.CampaignRuntimeId] = s.SourceUnit;
        }
    }

    private void PlaceSurvivor(BattleResult result, EngagementPreview preview, CombatUnit unit,
        BattleUnitOutcome outcome, Dictionary<SpaceFleet, int> fleetPlacements)
    {
        var fleet = preview.Theater == BattleTheater.DeepSpace && unit.isPackedInSpaceFleet
            ? SpaceFleetManager.Instance?.GetFleet(unit.spaceFleetId) : null;
        int forcedTile = fleet != null && fleetPlacements.TryGetValue(fleet, out int tile) ? tile : -1;
        if (TryRepositionSurvivor(result, preview, unit, outcome, forcedTile) && fleet != null)
            fleetPlacements[fleet] = unit.currentSpaceTileIndex;
    }

    private bool TryRepositionSurvivor(BattleResult result, EngagementPreview preview, CombatUnit unit, BattleUnitOutcome outcome, int forcedSpaceTile)
    {
        if (preview.Theater == BattleTheater.DeepSpace)
        {
            int attempted=-1;
            var candidates = forcedSpaceTile >= 0 ? new[] { forcedSpaceTile } : GetSpacePlacementCandidates(result,preview,unit,outcome);
            foreach(int spaceTile in candidates)
            {
                attempted=spaceTile;
                if(placement.TryPlaceAfterBattle(unit,new BattleCampaignPlacementRequest{PlanetIndex=preview.PlanetIndex,
                    SpaceTileIndex=spaceTile,Layer=unit.currentLayer,PreferredStackSlot=outcome.SuggestedStackSlot},out _))
                { BattleRecoveryHoldingService.GetOrCreate()?.Resolve(unit); return true; }
            }
            string reason = $"Living space unit {unit.GetRuntimeId()} has no legal post-battle placement; it remains at its recoverable pre-placement location.";
            result.PlacementFailures.Add(new BattlePlacementFailure { CampaignRuntimeId=outcome.CampaignRuntimeId, Side=outcome.Side,
                Reason=reason, OriginalTile=unit.currentSpaceTileIndex, RequestedTile=attempted, IsDeepSpace=true });
            Debug.LogError($"[BattleResultApplier] {reason}");
            BattleRecoveryHoldingService.GetOrCreate()?.Hold(unit, reason, true);
            return false;
        }

        foreach (int tile in GetPlacementCandidates(result, preview, unit, outcome))
        {
            if (placement.TryPlaceAfterBattle(unit, new BattleCampaignPlacementRequest
            {
                PlanetIndex = preview.PlanetIndex,
                CampaignTileIndex = tile,
                Layer = unit.currentLayer,
                PreferredStackSlot = outcome.SuggestedStackSlot,
            }, out _))
            { BattleRecoveryHoldingService.GetOrCreate()?.Resolve(unit); return true; }
        }
        string failure = $"Living unit {unit.GetRuntimeId()} has no legal post-battle placement; it remains at its recoverable pre-placement location.";
        result.PlacementFailures.Add(new BattlePlacementFailure { CampaignRuntimeId=outcome.CampaignRuntimeId, Side=outcome.Side,
            Reason=failure, OriginalTile=unit.currentTileIndex, RequestedTile=outcome.WithdrawalCampaignTile, IsDeepSpace=false });
        Debug.LogError($"[BattleResultApplier] {failure}");
        BattleRecoveryHoldingService.GetOrCreate()?.Hold(unit, failure, false);
        return false;
    }

    // The army that attacked moves onto the tile it has won. Whoever came to help goes back to where he was.
    private HashSet<CombatUnit> advancing;

    private IEnumerable<int> GetPlacementCandidates(BattleResult result, EngagementPreview preview, CombatUnit unit, BattleUnitOutcome outcome)
    {
        int startingTile = outcome.SuggestedCampaignTile >= 0 ? outcome.SuggestedCampaignTile : unit.currentTileIndex;
        int origin = unit.currentTileIndex >= 0 ? unit.currentTileIndex : startingTile;
        bool winner = outcome.Side == result.WinningSide;
        // Defenders who lost the heart of their town but not their lives have to leave it.
        bool drivenOut = !winner && result.ResolutionType == BattleResolutionType.ObjectiveCaptured && origin == preview.AnchorTile;
        int preferredTile = outcome.Retreated && outcome.WithdrawalCampaignTile >= 0
            ? outcome.WithdrawalCampaignTile
            : winner
            ? (outcome.Side == BattleSide.Attacker ? preview.AnchorTile : startingTile)
            : startingTile;

        if (!outcome.Retreated && winner && outcome.Side == BattleSide.Defender)
            preferredTile = preview.AnchorTile;
        if (!outcome.Retreated && winner && CampaignArmyService.IsLandArmy(unit) && (advancing == null || !advancing.Contains(unit)))
            preferredTile = origin;

        var tileSystem = TileSystem.GetForPlanet(preview.PlanetIndex) ?? TileSystem.Instance;
        if (tileSystem == null || origin < 0) yield break;

        // Even a suggested withdrawal cell or a victorious advance must have a legal route.
        var seen = new HashSet<int> { origin };
        var queue = new Queue<(int tile, int depth)>();
        var alternatives = new List<int>();
        queue.Enqueue((origin, 0));
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (current.depth >= 3) continue;
            int[] neighbors = (int[])tileSystem.GetNeighbors(current.tile).Clone();
            System.Array.Sort(neighbors);
            foreach (int candidate in neighbors)
            {
                if (!HexEdgeTraversal.CanCross(tileSystem, current.tile, candidate, unit) || !seen.Add(candidate)) continue;
                var tile = tileSystem.GetTileData(candidate);
                if (tile == null || !UnitLayerRules.CanUnitUseTileOnLayer(unit, tile, unit.currentLayer)) continue;
                if (candidate == preferredTile) yield return candidate;
                if (tile.owner != null && tile.owner != unit.owner) continue;
                if (candidate != preferredTile) alternatives.Add(candidate);
                queue.Enqueue((candidate, current.depth + 1));
            }
        }
        if (!drivenOut && (preferredTile == origin || (winner && !outcome.Retreated))) yield return origin;
        foreach (int candidate in alternatives) yield return candidate;
        if (drivenOut) yield return origin;
    }

    private static IEnumerable<int> GetSpacePlacementCandidates(BattleResult result, EngagementPreview preview, CombatUnit unit, BattleUnitOutcome outcome)
    {
        var grid=SpaceWorldManager.Instance!=null?SpaceWorldManager.Instance.Grid:SpaceCombatManager.Instance?.spaceGrid;
        if(grid==null)yield break;
        var starts=new List<int>();
        if(outcome.Retreated&&outcome.WithdrawalCampaignTile>=0)starts.Add(outcome.WithdrawalCampaignTile);
        if(unit.currentSpaceTileIndex>=0)starts.Add(unit.currentSpaceTileIndex);
        if(preview.AnchorTile>=0)starts.Add(preview.AnchorTile);
        var seen=new HashSet<int>(); var candidates=new List<int>();
        foreach(int start in starts) if(seen.Add(start))candidates.Add(start);
        for(int cursor=0;cursor<candidates.Count&&cursor<64;cursor++)
        {
            int current=candidates[cursor]; var tile=grid.GetTile(current);
            int ownerId=unit.owner!=null&&CivilizationManager.Instance!=null?CivilizationManager.Instance.GetCivIndex(unit.owner):-1;
            if(tile!=null&&!tile.blocksMovement&&(tile.controllingCivilizationId<0||tile.controllingCivilizationId==ownerId))yield return current;
            var neighbors=new List<int>(grid.GetNeighbors(current)); neighbors.Sort();
            foreach(int next in neighbors)if(seen.Add(next))candidates.Add(next);
        }
    }
}
