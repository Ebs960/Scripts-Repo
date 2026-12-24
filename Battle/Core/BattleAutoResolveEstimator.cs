using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public sealed class BattleAutoResolveForecast
{
    public float AttackerWinProbability;
    public float DefenderWinProbability;
    public int AttackerSimulatedWins;
    public int DefenderSimulatedWins;
    public int SimulationCount;
    public int DefenderHeldCount;
    public int InvalidSimulationCount;
    public bool IsProvisional;
    public float ExpectedAttackerCasualtyFraction;
    public float ExpectedDefenderCasualtyFraction;
    public int EstimatedAttackerSoldierLosses;
    public int EstimatedDefenderSoldierLosses;
    public string AdvantageLabel;
    public readonly List<string> AttackerFactors = new();
    public readonly List<string> DefenderFactors = new();
}

/// <summary>Non-destructive Monte Carlo forecast over the production tactical simulation.</summary>
public sealed class BattleAutoResolveEstimator
{
    private WeakReference<EngagementPreview> cachedPreview;
    private int cachedSignature;
    private BattleAutoResolveForecast cachedForecast;

    public IEnumerator Estimate(BattleManager manager, EngagementPreview preview, Action<BattleAutoResolveForecast> completed)
    {
        yield return null;
        if (manager == null || !manager.IsForecastCurrent(preview)) yield break;
        int requested = manager.ForecastSampleCount;
        int signature = unchecked((BuildSignature(preview) * 31 + requested) * 31 + manager.ForecastRulesSignature);
        if (cachedPreview != null && cachedPreview.TryGetTarget(out var previous) &&
            ReferenceEquals(preview, previous) && signature == cachedSignature)
        {
            completed?.Invoke(cachedForecast);
            yield break;
        }

        int attackerWins=0, defenderWins=0, samples=0, defenderHeld=0, invalidSamples=0;
        long attackerLosses=0, defenderLosses=0;
        var snapshots = BuildSnapshotIndex(preview);
        int attackerTotal=TotalSoldiers(preview.AttackerUnits, preview.Reinforcements, BattleSide.Attacker);
        int defenderTotal=TotalSoldiers(preview.DefenderUnits, preview.Reinforcements, BattleSide.Defender);
        bool publishedProvisional = false;
        BattleResult result = null;
        void SetResult(BattleResult value) => result = value;
        Action<BattleResult> acceptResult = SetResult;
        for (int i=0;i<requested;i++)
        {
            if (manager == null || !manager.IsForecastCurrent(preview)) yield break;
            int seed = ForecastSeed(preview.RandomSeed, i);
            result = null;
            yield return manager.SimulateForecastSample(preview, seed, acceptResult);
            if (manager == null || !manager.IsForecastCurrent(preview)) yield break;
            if (result != null && result.ResolutionType != BattleResolutionType.Invalid)
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                PerformanceBenchmarkRunner.RecordForecastSample();
#endif
                samples++; if(result.WinningSide==BattleSide.Attacker)attackerWins++;else defenderWins++;
                if (result.ResolutionType == BattleResolutionType.DefenderHeld) defenderHeld++;
                AccumulateLosses(result, snapshots, ref attackerLosses, ref defenderLosses);
            }
            else invalidSamples++;
            if (!publishedProvisional && samples >= 8 && i + 1 < requested)
            {
                completed?.Invoke(BuildForecast(true));
                publishedProvisional = true;
            }
            if (i + 1 < requested) yield return null;
        }
        if (samples == 0)
        {
            Debug.LogError($"[BattleForecast] seed={preview.RandomSeed}: all {invalidSamples} simulation samples failed; no forecast is available.");
            yield break;
        }
        cachedForecast = BuildForecast(false);
        cachedPreview = new WeakReference<EngagementPreview>(preview);
        cachedSignature = signature;
        manager.LogForecastDiagnostics(preview, cachedForecast);
        completed?.Invoke(cachedForecast);

        BattleAutoResolveForecast BuildForecast(bool provisional)
        {
            var forecast = new BattleAutoResolveForecast {
                IsProvisional = provisional,
                AttackerSimulatedWins=attackerWins, DefenderSimulatedWins=defenderWins, SimulationCount=samples,
                DefenderHeldCount=defenderHeld, InvalidSimulationCount=invalidSamples,
                AttackerWinProbability=attackerWins/(float)samples, DefenderWinProbability=defenderWins/(float)samples,
                EstimatedAttackerSoldierLosses=Mathf.RoundToInt(attackerLosses/(float)samples),
                EstimatedDefenderSoldierLosses=Mathf.RoundToInt(defenderLosses/(float)samples)
            };
            forecast.ExpectedAttackerCasualtyFraction=attackerTotal>0?forecast.EstimatedAttackerSoldierLosses/(float)attackerTotal:0;
            forecast.ExpectedDefenderCasualtyFraction=defenderTotal>0?forecast.EstimatedDefenderSoldierLosses/(float)defenderTotal:0;
            forecast.AdvantageLabel=AdvantageLabel(forecast.AttackerWinProbability);
            AddFactors(preview, forecast, attackerTotal, defenderTotal);
            return forecast;
        }
    }

    public static int BuildSignature(EngagementPreview preview)
    {
        unchecked
        {
            int h = 17;
            if (preview == null) return h;
            h = h * 31 + preview.RandomSeed;
            h = h * 31 + preview.PlanetIndex;
            h = h * 31 + preview.AnchorTile;
            h = h * 31 + (int)preview.Mode;
            h = h * 31 + (int)preview.Theater;
            h = h * 31 + (int)preview.PlanetaryEnvironment;
            h = h * 31 + preview.SpaceRegionId;
            h = h * 31 + (preview.AllowsManualBattle ? 1 : 0);
            h = h * 31 + (preview.AllowsRetreat ? 1 : 0);
            h = h * 31 + (preview.AllowsCancel ? 1 : 0);
            h = h * 31 + preview.Objective.CellIndex;
            h = h * 31 + (int)preview.Objective.Owner;
            h = h * 31 + (int)preview.Objective.Type;
            h = h * 31 + (int)preview.SiegeType;
            if (preview.FortificationProfile != null)
            {
                var fort = preview.FortificationProfile;
                h=h*31+fort.GetRuntimeId();h=h*31+fort.fortificationTier;h=h*31+(int)fort.material;
                h=h*31+fort.wallHitPoints;h=h*31+fort.gateHitPoints;h=h*31+fort.strongpointHitPoints;
                h=h*31+fort.defense;h=h*31+fort.siegeDamageTakenMultiplier.GetHashCode();
                h=h*31+fort.autoResolveDefenseMultiplier.GetHashCode();
            }
            HashMap(preview.Map, ref h);
            var commanderService = MilitaryCommanderAssignmentService.Instance;
            HashUnits(preview.AttackerUnits,ref h, commanderService);
            HashUnits(preview.DefenderUnits,ref h, commanderService);
            foreach(var g in preview.Reinforcements)
            {
                if(g==null){h=h*31;continue;}
                h=h*31+g.ReinforcementGroupId;h=h*31+g.AvailableFromRound;h=h*31+(int)g.Side;
                h=h*31+(int)g.Theater;h=h*31+g.OriginCampaignTile;h=h*31+g.EntryCellIndex;
                h=h*31+g.OriginSpaceRegion;h=h*31+(int)g.Domain;h=h*31+(int)g.EntryMethod;
                h=h*31+(g.IsEligible?1:0);h=h*31+g.StrategicDistance;
                h=h*31+g.LastEntryAttemptRound;h=h*31+StableStringHash(g.LastEntryDelayReason);
                for(int e=0;e<g.EntryCellIndices.Count;e++) h=h*31+g.EntryCellIndices[e];
                h=h*31+StableStringHash(g.FormationId);
                HashUnits(g.Units,ref h, commanderService);
            }
            foreach(var f in preview.Fortifications)
            {
                if(f==null){h=h*31;continue;}
                h=h*31+f.StructureId;h=h*31+(int)f.Kind;h=h*31+f.CellIndex;
                h=h*31+f.CellA;h=h*31+f.CellB;h=h*31+f.CurrentHitPoints;
                h=h*31+f.MaxHitPoints;h=h*31+f.Defense;h=h*31+(f.IsBreached?1:0);
            }
            var service=MilitaryCommanderAssignmentService.Instance; if(service!=null)foreach(var a in service.Assignments)
                if(a.IsActive)
                {
                    h=h*31+StableStringHash(a.FormationId);h=h*31+(int)a.Role;h=h*31+a.CharacterId;h=h*31+(int)a.Status;
                    h=h*31+(int)a.CharacterKind;h=h*31+a.OwnerCivilizationId;h=h*31+a.WoundedUntilTurn;
                }
            return h;
        }
    }

    private static void HashUnits(IReadOnlyList<BattleUnitSnapshot> units,ref int h,
        MilitaryCommanderAssignmentService commanderService)
    {
        for(int i=0;i<units.Count;i++)
        {
            var u=units[i];
            h=h*31+u.CampaignRuntimeId;h=h*31+u.StartingHealth;h=h*31+u.MaximumHealth;h=h*31+u.SoldierCount;
            h=h*31+u.MeleeAttack;h=h*31+u.RangedAttack;h=h*31+u.Defense;h=h*31+u.Range.GetHashCode();
            h=h*31+u.TacticalMovePoints;h=h*31+u.TacticalActionPoints;h=h*31+(int)u.Domain;
            if (commanderService != null)
                h=h*31+commanderService.GetAttackMultiplierReadOnly(u.FormationId,u.Domain).GetHashCode();
            h=h*31+(u.UnitData != null ? u.UnitData.GetRuntimeId() : 0);
            if (u.TacticalProfile != null)
            {
                var profile = u.TacticalProfile;
                h=h*31+profile.GetRuntimeId();h=h*31+(int)profile.role;
                h=h*31+(profile.exertsZoneOfControl?1:0);h=h*31+(profile.ignoresZoneOfControl?1:0);
                h=h*31+(profile.canMoveAfterAttacking?1:0);h=h*31+(profile.canAttackAfterMoving?1:0);
                h=h*31+(profile.canCrossCliffs?1:0);h=h*31+(profile.ignoresRiverPenalty?1:0);
                h=h*31+(profile.ignoresForestMovementPenalty?1:0);h=h*31+(profile.usesDirectFire?1:0);
                h=h*31+(profile.usesIndirectFire?1:0);h=h*31+profile.minimumRange;
                h=h*31+(int)profile.targetDomains;h=h*31+profile.sensorRange;
                h=h*31+profile.activeSensorRangeBonus;h=h*31+(int)profile.sensorDomains;
                h=h*31+profile.stealth;h=h*31+(profile.isTransport?1:0);
                h=h*31+(profile.isCarrier?1:0);h=h*31+profile.transportCapacity;
            }
            h=h*31+(u.SpecialAttackProfile != null ? u.SpecialAttackProfile.GetRuntimeId() : 0);
            h=h*31+u.MeleeAttackBreakdown.GetHashCode();h=h*31+u.RangedAttackBreakdown.GetHashCode();
            h=h*31+u.DefenseBreakdown.GetHashCode();
            for(int w=0;w<u.Weapons.Count;w++)
            {
                var weapon=u.Weapons[w];
                h=h*31+(weapon?.equipment != null ? weapon.equipment.GetRuntimeId() : 0);
                if(weapon==null) continue;
                h=h*31+(int)weapon.targetDomains;h=h*31+weapon.minimumRange;h=h*31+weapon.maximumRange;
                h=h*31+(weapon.usesRangedAttack?1:0);h=h*31+weapon.attackMultiplier.GetHashCode();
                h=h*31+weapon.fortificationDamageMultiplier.GetHashCode();h=h*31+(weapon.usesIndirectFire?1:0);
                h=h*31+weapon.ammunition;h=h*31+weapon.cooldownRounds;
                h=h*31+(w<u.WeaponAmmunition.Count && u.WeaponAmmunition[w]!=null
                    ? u.WeaponAmmunition[w].GetRuntimeId() : 0);
            }
            if (u.TacticalSoldierVariants != null)
                for (int v = 0; v < u.TacticalSoldierVariants.Length; v++)
                {
                    h=h*31+(u.TacticalSoldierVariants[v].modelPrefab != null
                        ? u.TacticalSoldierVariants[v].modelPrefab.GetRuntimeId() : 0);
                    h=h*31+u.TacticalSoldierVariants[v].weight.GetHashCode();
                }
        }
    }
    private static void HashMap(BattleMap map, ref int h)
    {
        if (map == null) { h = h * 31; return; }
        h = h * 31 + map.Cells.Count;
        for (int i = 0; i < map.Cells.Count; i++)
        {
            var c = map.Cells[i];
            if (c == null) { h = h * 31; continue; }
            h=h*31+c.BattleIndex;h=h*31+c.CampaignTileIndex;h=h*31+c.LocalQ;h=h*31+c.LocalR;
            h=h*31+(c.IsBoundary?1:0);h=h*31+c.BoundaryDirection;h=h*31+c.StrategicExitTile;
            h=h*31+(int)c.Features;h=h*31+(int)c.Biome;h=h*31+c.ElevationLevel;
            h=h*31+(c.IsPassable?1:0);h=h*31+(c.IsWater?1:0);h=h*31+(c.SupportsLand?1:0);
            h=h*31+(c.SupportsNavalSurface?1:0);h=h*31+(c.SupportsUnderwater?1:0);
            h=h*31+(c.SupportsAir?1:0);h=h*31+(c.SupportsOrbit?1:0);h=h*31+(c.SupportsSpace?1:0);
            h=h*31+c.WaterDepthLevel;h=h*31+(c.HasPort?1:0);h=h*31+(c.HasBeach?1:0);
            h=h*31+(c.IsForest?1:0);h=h*31+(c.HasRiver?1:0);h=h*31+(c.HasHardCover?1:0);
            h=h*31+(c.HasSoftCover?1:0);h=h*31+(c.DeploymentOwner.HasValue?(int)c.DeploymentOwner.Value+1:0);
            h=h*31+(c.RetreatExitForSide.HasValue?(int)c.RetreatExitForSide.Value+1:0);
            h=h*31+(c.IsObjective?1:0);h=h*31+(c.IsReinforcementEntry?1:0);h=h*31+(c.IsFortifiedInterior?1:0);
            if(c.NeighborIndices!=null)
                for(int n=0;n<c.NeighborIndices.Length;n++)
                { h=h*31+c.NeighborIndices[n];h=h*31+(c.IsCliffTowardNeighbor(c.NeighborIndices[n])?1:0); }
        }
    }
    private static int StableStringHash(string value){unchecked{int h=23;if(value!=null)for(int i=0;i<value.Length;i++)h=h*31+value[i];return h;}}
    private static int ForecastSeed(int seed,int sample){unchecked{uint x=(uint)seed+0x9E3779B9u*(uint)(sample+1);x^=x>>16;x*=0x7FEB352Du;x^=x>>15;return(int)x;}}
    private static Dictionary<int,BattleUnitSnapshot> BuildSnapshotIndex(EngagementPreview p){var d=new Dictionary<int,BattleUnitSnapshot>();Add(p.AttackerUnits,d);Add(p.DefenderUnits,d);foreach(var g in p.Reinforcements)Add(g.Units,d);return d;}
    private static void Add(IReadOnlyList<BattleUnitSnapshot> units,Dictionary<int,BattleUnitSnapshot>d){foreach(var u in units)d[u.CampaignRuntimeId]=u;}
    private static void AccumulateLosses(BattleResult result,Dictionary<int,BattleUnitSnapshot> units,ref long a,ref long d){foreach(var o in result.UnitOutcomes)if(units.TryGetValue(o.CampaignRuntimeId,out var u)){float lost=1f-Mathf.Clamp01(o.FinalHealth/(float)Mathf.Max(1,u.MaximumHealth));int soldiers=Mathf.RoundToInt(u.SoldierCount*lost);if(o.Side==BattleSide.Attacker)a+=soldiers;else d+=soldiers;}}
    private static int TotalSoldiers(IReadOnlyList<BattleUnitSnapshot> immediate,IReadOnlyList<BattleReinforcementGroup> groups,BattleSide side){int n=0;foreach(var u in immediate)n+=u.SoldierCount;foreach(var g in groups)if(g.Side==side)foreach(var u in g.Units)n+=u.SoldierCount;return n;}
    public static string AdvantageLabel(float p)=>p>=.9f?"Overwhelming Advantage":p>=.75f?"Strong Advantage":p>=.6f?"Advantage":p>=.45f?"Even Battle":p>=.3f?"Disadvantage":p>=.15f?"Strong Disadvantage":"Desperate Battle";
    private static void AddFactors(EngagementPreview p,BattleAutoResolveForecast f,int a,int d){if(a>d)f.AttackerFactors.Add("Superior numbers");if(d>a)f.DefenderFactors.Add("Superior numbers");if(p.Fortifications.Count>0)f.DefenderFactors.Add("Fortified position");if(HasReinforcements(p,BattleSide.Attacker))f.AttackerFactors.Add("Reinforcements approaching");if(HasReinforcements(p,BattleSide.Defender))f.DefenderFactors.Add("Reinforcements approaching");}
    private static bool HasReinforcements(EngagementPreview p,BattleSide side){foreach(var g in p.Reinforcements)if(g.Side==side&&g.IsEligible&&g.Units.Count>0)return true;return false;}
}
