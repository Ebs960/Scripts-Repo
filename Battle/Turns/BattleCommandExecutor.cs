using System.Collections.Generic;
using UnityEngine;

public sealed class BattleCommandExecutor
{
    private readonly BattleMovementService movementService;
    private readonly BattleCombatResolver combatResolver;
    private readonly BattleLineOfSight los;
    private readonly BattleDetectionService detection;
    private readonly BattleTargetingService targeting;

    public BattleCommandExecutor(
        BattleMovementService movementService,
        BattleCombatResolver combatResolver,
        BattleLineOfSight los,
        BattleDetectionService detection = null)
    {
        this.movementService = movementService;
        this.combatResolver = combatResolver;
        this.los = los;
        this.detection = detection ?? new BattleDetectionService();
        targeting = new BattleTargetingService(this.detection);
    }

    public bool Execute(BattleSession session, BattleOccupancy occupancy, BattleCommand command, out string reason)
    {
        bool ok = ExecuteCommand(session, occupancy, command, out reason);
        if (ok) BattleUniqueAbilityRules.RefreshConcealment(session);
        // Even a rejected command may have touched unit state before failing.
        session?.MarkStateChanged();
        return ok;
    }

    private bool ExecuteCommand(BattleSession session, BattleOccupancy occupancy, BattleCommand command, out string reason)
    {
        reason = string.Empty;
        if (session == null || occupancy == null || command == null)
        {
            reason = "invalid command context";
            return false;
        }

        var unit = FindUnit(session, command.UnitId);
        if (unit == null)
        {
            reason = "unit not found";
            return false;
        }

        bool isEmbarkedAction = command is BattleDisembarkCommand && unit.IsEmbarked && unit.Side == session.ActiveSide;
        bool allowPostAttackMove = command is BattleMoveCommand && CanUsePostAttackMove(unit, session.ActiveSide);
        if (!unit.CanAct(session.ActiveSide) && !allowPostAttackMove && !isEmbarkedAction)
        {
            reason = "unit cannot act";
            return false;
        }

        switch (command)
        {
            case BattleMoveCommand move:
                return ExecuteMove(session, occupancy, unit, move, out reason);
            case BattleAttackCommand attack:
                return ExecuteAttack(session, occupancy, unit, attack, out reason);
            case BattleFortificationAttackCommand structureAttack:
                return ExecuteFortificationAttack(session, unit, structureAttack, out reason);
            case BattleDefendCommand:
                unit.IsDefending = true;
                unit.HasActed = true;
                unit.CurrentActionPoints = 0;
                return true;
            case BattleWaitCommand:
                if (!unit.HasWaitedThisTurn)
                {
                    unit.IsWaiting = true;
                    unit.HasWaitedThisTurn = true;
                }
                else
                {
                    unit.IsDefending = true;
                    unit.HasActed = true;
                    unit.CurrentActionPoints = 0;
                }
                return true;
            case BattleRetreatCommand retreat:
                return ExecuteRetreat(session, occupancy, unit, retreat, out reason);
            case BattleEmbarkCommand embark:
                return ExecuteEmbark(session, occupancy, unit, embark, out reason);
            case BattleDisembarkCommand disembark:
                return ExecuteDisembark(session, occupancy, unit, disembark, out reason);
            case BattleLaunchAircraftCommand launch:
                return ExecuteLaunchAircraft(session, occupancy, unit, launch, out reason);
            case BattleRecoverAircraftCommand recover:
                return ExecuteRecoverAircraft(session, occupancy, unit, recover, out reason);
            case BattleChangeDepthCommand changeDepth:
                return ExecuteChangeDepth(session, occupancy, unit, changeDepth, out reason);
            case BattleActiveDetectionCommand:
                if (unit.Snapshot?.TacticalProfile == null || unit.Snapshot.TacticalProfile.sensorRange <= 0)
                { reason = "unit has no active sensor"; return false; }
                detection.ActiveScan(session, unit);
                unit.HasActed = true; unit.CurrentActionPoints = 0;
                return true;
            case BattleSprintCommand:
                if (!BattleUniqueAbilityRules.CanSprint(unit, session.ActiveSide, out reason)) return false;
                BattleUniqueAbilityRules.Sprint(unit);
                return true;
            default:
                reason = "unsupported command";
                return false;
        }
    }

    public int PreviewFortificationDamage(BattleUnitState attacker, BattleFortificationState target, TacticalWeaponProfile weapon, BattleFortificationProfile profile)
    {
        if (attacker?.Snapshot == null || target == null || target.IsBreached) return 0;
        int attack = weapon != null && weapon.usesRangedAttack ? attacker.Snapshot.RangedAttack : attacker.Snapshot.MeleeAttack;
        float role = attacker.Snapshot.TacticalProfile?.role == BattleRole.Siege ? 2.5f : 1f;
        float weaponMultiplier = weapon != null ? weapon.fortificationDamageMultiplier : 1f;
        float taken = profile != null ? profile.siegeDamageTakenMultiplier : 1f;
        return Mathf.Max(1, Mathf.RoundToInt(Mathf.Max(1, attack - target.Defense) * role * weaponMultiplier * taken));
    }

    private bool ExecuteFortificationAttack(BattleSession session, BattleUnitState attacker, BattleFortificationAttackCommand command, out string reason)
    {
        reason = string.Empty;
        var target = session.GetFortification(command.TargetStructureId);
        var weapon = BattleTargetingService.GetWeapon(attacker, command.WeaponIndex);
        if (target == null || target.IsBreached) { reason = "invalid structure target"; return false; }
        if (command.AttackFromCell != attacker.CellIndex) { reason = "attacker position mismatch"; return false; }
        if (weapon == null || !IsWeaponReady(attacker, command.WeaponIndex, out reason)) return false;
        int distance = session.MapDistance(attacker.CellIndex, target.CellIndex);
        if (distance < weapon.minimumRange || distance > weapon.maximumRange) { reason = "target out of range"; return false; }
        target.ApplyDamage(PreviewFortificationDamage(attacker, target, weapon, session.FortificationProfile));
        attacker.HasActed = attacker.HasAttackedThisTurn = true; attacker.CurrentActionPoints = 0; attacker.RevealedByAttack = true;
        ConsumeWeapon(attacker, command.WeaponIndex, weapon);
        return true;
    }

    public BattleDamagePreview PreviewAttack(BattleSession session,BattleUnitState attacker,BattleUnitState defender,int weaponIndex,BattleAttackProfile profile=null)
    {
        bool special=profile!=null;TacticalWeaponProfile weapon=special?null:BattleTargetingService.GetWeapon(attacker,weaponIndex);bool ranged=special?profile.isRanged:weapon?.usesRangedAttack??false;
        int distance=session?.MapDistance(attacker?.CellIndex??-1,defender?.CellIndex??-1)??0,min=special?profile.minimumRange:weapon?.minimumRange??0,max=special?profile.maximumRange:weapon?.maximumRange??0;
        int ammo=!special&&attacker!=null&&weaponIndex>=0&&weaponIndex<attacker.WeaponAmmo.Count?attacker.WeaponAmmo[weaponIndex]:-1;
        int cooldown=special?attacker?.SpecialAttackCooldownRemaining??0:attacker!=null&&weaponIndex>=0&&weaponIndex<attacker.WeaponCooldowns.Count?attacker.WeaponCooldowns[weaponIndex]:0;
        string name=special?profile.attackName:weapon?.equipment?.equipmentName??"Built-in weapon";BattleLosBlockReason losReason=BattleLosBlockReason.None;
        TargetingResult check=targeting.CanTarget(session,attacker,defender,ranged,weaponIndex,profile);string reason=check.Reason;
        if(check.Allowed&&(attacker==null||!attacker.CanAct(session.ActiveSide))){reason="unit cannot act";check=new TargetingResult(false,reason);}
        if(check.Allowed&&attacker.HasAttackedThisTurn&&(!attacker.CanUseFollowUpMelee||ranged||special)){reason="only a follow-up melee strike is available";check=new TargetingResult(false,reason);}
        if(check.Allowed&&attacker.HasMoved&&!(attacker.Snapshot?.TacticalProfile?.canAttackAfterMoving??true)){reason="cannot attack after moving";check=new TargetingResult(false,reason);}
        if(check.Allowed&&special&&attacker.SpecialAttackCooldownRemaining>0){reason="special attack is cooling down";check=new TargetingResult(false,reason);}
        if(check.Allowed&&special&&attacker.SpecialAttackUsesRemaining==0){reason="special attack is out of uses";check=new TargetingResult(false,reason);}
        if(check.Allowed&&!special&&!IsWeaponReady(attacker,weaponIndex,out reason))check=new TargetingResult(false,reason);
        if(check.Allowed&&ranged&&!(weapon?.usesIndirectFire??false)&&!los.HasLineOfSight(session,attacker,defender,out losReason)){reason=losReason.ToString();check=new TargetingResult(false,reason);}
        var ac=session?.Map.GetCell(attacker?.CellIndex??-1);var dc=session?.Map.GetCell(defender?.CellIndex??-1);BattleCoverResolver.GetCover(dc,out bool soft,out bool hard);int damage=0;BattleCombatResult combat=default;
        if(check.Allowed){var ctx=new BattleCombatContext(attacker,defender,!ranged,ranged,false,ac?.ElevationLevel??1,dc?.ElevationLevel??1,soft,hard,defender.IsDefending,HasExposed(defender),BattleFlankingResolver.CountSupportingDirections(session,attacker,defender),0,weapon,profile,session);combat=combatResolver.Estimate(ctx);damage=combat.Damage;}
        int counterDamage=0;bool counter=false;int counterIndex=BattleTargetingService.FindWeaponIndex(defender,attacker,distance);var counterWeapon=BattleTargetingService.GetWeapon(defender,counterIndex);if(check.Allowed&&damage<defender.CurrentHealth&&counterWeapon!=null&&CanCounterAttack(defender,counterIndex,attacker.CanUseFollowUpMelee)&&targeting.CanTarget(session,defender,attacker,counterWeapon.usesRangedAttack,counterIndex).Allowed&&HasRequiredLineOfSight(session,defender,attacker,counterWeapon)){counter=true;var cc=new BattleCombatContext(defender,attacker,!counterWeapon.usesRangedAttack,counterWeapon.usesRangedAttack,true,dc?.ElevationLevel??1,ac?.ElevationLevel??1,false,false,attacker.IsDefending,HasExposed(attacker),BattleFlankingResolver.CountSupportingDirections(session,defender,attacker),0,counterWeapon,null,session);counterDamage=combatResolver.Estimate(cc).Damage;}
        return new BattleDamagePreview(name,check.Allowed,reason,damage,losReason,ranged,special,distance,min,max,ammo,cooldown,soft,hard,(ac?.ElevationLevel??1)-(dc?.ElevationLevel??1),counter,counterDamage,combat);
    }

    private bool ExecuteMove(BattleSession session, BattleOccupancy occupancy, BattleUnitState unit, BattleMoveCommand move, out string reason)
    {
        reason = string.Empty;
        if (move.Path == null || move.Path.Count == 0)
        {
            reason = "empty path";
            return false;
        }

        if (unit.HasAttackedThisTurn && !BattleUniqueAbilityRules.AllowsPostAttackMove(unit))
        {
            reason = unit.CanUseFollowUpMelee || !(unit.Snapshot?.TacticalProfile?.canMoveAfterAttacking ?? false)
                ? "cannot move after attacking" : "already moved";
            return false;
        }

        if (unit.CurrentMovePoints <= 0)
        {
            reason = "no move points";
            return false;
        }

        int destination = move.Path[move.Path.Count - 1];
        if (!movementService.TryMove(session, unit, destination, occupancy, out _))
        {
            reason = "invalid move";
            return false;
        }

        BattleUniqueAbilityRules.OnMoved(unit);
        return true;
    }

    private bool ExecuteAttack(BattleSession session, BattleOccupancy occupancy, BattleUnitState attacker, BattleAttackCommand attack, out string reason)
    {
        reason = string.Empty;
        var defender = FindUnit(session, attack.TargetUnitId);
        if (defender == null || !defender.IsAliveAndActive || defender.Side == attacker.Side)
        {
            reason = "invalid target";
            return false;
        }

        if (attack.AttackFromCell != attacker.CellIndex)
        {
            reason = "attacker position mismatch";
            return false;
        }

        bool followUp = attacker.CanUseFollowUpMelee && !attack.IsRanged && !attack.IsSpecialAttack;
        if (attacker.HasAttackedThisTurn && !followUp)
        {
            reason = "already attacked";
            return false;
        }

        if (attacker.HasMoved && !(attacker.Snapshot?.TacticalProfile?.canAttackAfterMoving ?? true))
        {
            reason = "cannot attack after moving";
            return false;
        }


        var targetCheck = targeting.CanTarget(session, attacker, defender, attack.IsRanged, attack.WeaponIndex, attack.IsSpecialAttack ? attack.AttackProfile : null);
        if (!targetCheck.Allowed)
        {
            reason = !attack.IsRanged && targetCheck.Reason == "target out of range" ? "melee out of range" : targetCheck.Reason;
            return false;
        }

        TacticalWeaponProfile selectedWeapon = attack.IsSpecialAttack ? null : BattleTargetingService.GetWeapon(attacker, attack.WeaponIndex);
        if (!attack.IsSpecialAttack)
        {
            if (!IsWeaponReady(attacker, attack.WeaponIndex, out reason))
                return false;
        }
        else
        {
            if (attacker.SpecialAttackCooldownRemaining > 0)
            { reason = "special attack is cooling down"; return false; }
            if (attacker.SpecialAttackUsesRemaining == 0)
            { reason = "special attack is out of uses"; return false; }
            if (attack.AttackProfile == null)
            { reason = "special attack profile missing"; return false; }
        }
        if (attack.IsRanged && !(selectedWeapon?.usesIndirectFire ?? false))
        {
            if (!los.HasLineOfSight(session, attacker, defender, out var losReason))
            {
                reason = losReason.ToString();
                return false;
            }
        }

        var attackerCell = session.Map.GetCell(attacker.CellIndex);
        var defenderCell = session.Map.GetCell(defender.CellIndex);
        BattleCoverResolver.GetCover(defenderCell, out bool soft, out bool hard);

        BattleCombatContext context = new BattleCombatContext(
            attacker,
            defender,
            !attack.IsRanged,
            attack.IsRanged,
            false,
            attackerCell != null ? attackerCell.ElevationLevel : 1,
            defenderCell != null ? defenderCell.ElevationLevel : 1,
            soft,
            hard,
            defender.IsDefending,
            HasExposed(defender),
            BattleFlankingResolver.CountSupportingDirections(session, attacker, defender),
            session.RandomSeed + session.CurrentRound + attacker.UnitId + defender.UnitId,
            selectedWeapon,
            attack.IsSpecialAttack ? attack.AttackProfile : null,
            session);

        var result = combatResolver.Resolve(context, session.Random);
        ApplyDamage(session, occupancy, defender, result.Damage, attacker);
        if (!attack.IsSpecialAttack)
            BattleOnHitEffects.Apply(session, attacker, defender, selectedWeapon, attack.IsRanged, result);
        if (attack.IsSpecialAttack && attack.AttackProfile != null && attack.AttackProfile.hasSplashDamage)
            ApplySplashDamage(session, occupancy, attacker, defender, attack.AttackProfile, result.Damage);

        bool hasFollowUpRemaining = !attacker.HasAttackedThisTurn && !attack.IsRanged && !attack.IsSpecialAttack
            && attacker.CurrentActionPoints == 2 && attacker.Snapshot.UnitData != null
            && attacker.Snapshot.UnitData.followUpMeleeDamageMultiplier > 0f;
        attacker.HasActed = !hasFollowUpRemaining;
        attacker.HasAttackedThisTurn = true;
        attacker.CurrentActionPoints = hasFollowUpRemaining ? 1 : 0;
        if (hasFollowUpRemaining) attacker.CurrentMovePoints = 0;
        attacker.IsDefending = false;
        attacker.RevealedByAttack = true;
        if (attack.IsSpecialAttack)
        {
            attacker.SpecialAttackCooldownRemaining = attack.AttackProfile != null ? Mathf.Max(0, attack.AttackProfile.cooldownRounds) : 0;
            if (attacker.SpecialAttackUsesRemaining > 0)
                attacker.SpecialAttackUsesRemaining--;
        }
        else
        {
            ConsumeWeapon(attacker, attack.WeaponIndex, selectedWeapon);
        }
        BattleUniqueAbilityRules.OnAttackResolved(session, attacker, defender, attack.IsRanged, attack.IsSpecialAttack, result.Damage);

        int counterDistance = session.MapDistance(defender.CellIndex, attacker.CellIndex);
        int counterWeaponIndex = BattleTargetingService.FindWeaponIndex(defender, attacker, counterDistance);
        var counterWeapon = BattleTargetingService.GetWeapon(defender, counterWeaponIndex);
        var counterTargetCheck = counterWeaponIndex >= 0
            ? targeting.CanTarget(session, defender, attacker, counterWeapon.usesRangedAttack, counterWeaponIndex)
            : new TargetingResult(false, "no compatible counterattack weapon");
        if (!defender.IsDead && CanCounterAttack(defender, counterWeaponIndex, followUp) && counterTargetCheck.Allowed
            && HasRequiredLineOfSight(session, defender, attacker, counterWeapon))
        {
            var counterContext = new BattleCombatContext(
                defender,
                attacker,
                !counterWeapon.usesRangedAttack,
                counterWeapon.usesRangedAttack,
                true,
                defenderCell != null ? defenderCell.ElevationLevel : 1,
                attackerCell != null ? attackerCell.ElevationLevel : 1,
                false,
                false,
                attacker.IsDefending,
                HasExposed(attacker),
                BattleFlankingResolver.CountSupportingDirections(session, defender, attacker),
                session.RandomSeed + session.CurrentRound + defender.UnitId + attacker.UnitId + 31,
                counterWeapon,
                null,
                session);

            var counter = combatResolver.Resolve(counterContext, session.Random);
            ApplyDamage(session, occupancy, attacker, counter.Damage, defender);
            BattleOnHitEffects.Apply(session, defender, attacker, counterWeapon, counterWeapon.usesRangedAttack, counter);
            if (counterWeapon.usesRangedAttack && counter.Damage > 0 && !attacker.IsDead
                && defender.Abilities != null && defender.Abilities.rangedHitSlowsTarget)
                BattleUniqueAbilityRules.ApplySlow(session, attacker);
            defender.CounterAttackedThisActivation = true;
            ConsumeWeapon(defender, counterWeaponIndex, counterWeapon);
        }

        return true;
    }

    private bool HasRequiredLineOfSight(BattleSession session,BattleUnitState attacker,BattleUnitState defender,TacticalWeaponProfile weapon)
        => weapon==null||!weapon.usesRangedAttack||weapon.usesIndirectFire||los.HasLineOfSight(session,attacker,defender,out _);

    private bool ExecuteRetreat(BattleSession session, BattleOccupancy occupancy, BattleUnitState unit, BattleRetreatCommand retreat, out string reason)
    {
        reason = string.Empty;
        var cell = session.Map.GetCell(retreat.ExitCell);
        if (cell == null || !cell.Supports(unit.Domain))
        {
            reason = "invalid retreat exit";
            return false;
        }

        if (cell.RetreatExitForSide != unit.Side)
        {
            reason = "not a valid retreat exit";
            return false;
        }

        if (retreat.Route == null || retreat.Route.Count < 2 || retreat.Route[0] != unit.CellIndex
            || retreat.Route[retreat.Route.Count - 1] != retreat.ExitCell)
        {
            reason = "retreat route is missing or stale";
            unit.RetreatFailureReason = reason;
            return false;
        }
        int start = unit.CellIndex, reached = start;
        for (int i = retreat.Route.Count - 1; i > 0; i--)
        {
            if (!movementService.TryMove(session, unit, retreat.Route[i], occupancy, out _)) continue;
            reached = retreat.Route[i]; break;
        }
        if (reached == start)
        {
            reason = unit.CurrentMovePoints <= 0 ? "no movement left to retreat" : "the way out is blocked";
            unit.RetreatFailureReason = reason;
            return false;
        }
        unit.RetreatPath.Clear();
        for (int i = 0; i < retreat.Route.Count; i++) unit.RetreatPath.Add(retreat.Route[i]);
        if (reached != retreat.ExitCell)
        {
            unit.RetreatFailureReason = "retreat in progress";
            reason = string.Empty;
            return true;
        }

        occupancy.Remove(unit);
        unit.HasRetreated = true;
        unit.WithdrawalTacticalExit = retreat.ExitCell;
        unit.WithdrawalCampaignTile = cell.StrategicExitTile >= 0 ? cell.StrategicExitTile : session.StrategicAnchorTile;
        unit.RetreatFailureReason = string.Empty;
        unit.HasActed = true;
        unit.CurrentActionPoints = 0;
        unit.CurrentMovePoints = 0;
        return true;
    }

    private static bool ExecuteEmbark(BattleSession session, BattleOccupancy occupancy, BattleUnitState passenger, BattleEmbarkCommand command, out string reason)
    {
        reason = string.Empty;
        var transport = FindUnit(session, command.TransportUnitId);
        if (!CanCarry(passenger, transport, out reason))
            return false;
        if (!AreSameOrAdjacent(session, passenger.CellIndex, transport.CellIndex))
        {
            reason = "transport is not adjacent";
            return false;
        }

        occupancy.Remove(passenger);
        passenger.IsEmbarked = true;
        passenger.CarrierOrTransportBattleUnitId = transport.UnitId;
        passenger.CellIndex = -1;
        transport.EmbarkedBattleUnitIds.Add(passenger.UnitId);
        passenger.HasActed = true;
        passenger.CurrentActionPoints = 0;
        passenger.CurrentMovePoints = 0;
        return true;
    }

    private static bool ExecuteDisembark(BattleSession session, BattleOccupancy occupancy, BattleUnitState passenger, BattleDisembarkCommand command, out string reason)
    {
        reason = string.Empty;
        var transport = FindUnit(session, passenger.CarrierOrTransportBattleUnitId);
        if (transport == null || !passenger.IsEmbarked || !transport.EmbarkedBattleUnitIds.Contains(passenger.UnitId))
        {
            reason = "unit is not embarked";
            return false;
        }

        var destination = session.Map.GetCell(command.DestinationCell);
        if (destination == null || !destination.Supports(passenger.Domain))
        {
            reason = "invalid disembark destination";
            return false;
        }
        if (!AreSameOrAdjacent(session, transport.CellIndex, command.DestinationCell))
        {
            reason = "disembark destination is not adjacent";
            return false;
        }
        if (passenger.Domain == BattleDomain.Land && !destination.HasBeach && !destination.HasPort && !session.Map.GetCell(transport.CellIndex).SupportsLand)
        {
            reason = "land disembark requires a beach or port";
            return false;
        }
        passenger.IsEmbarked = false;
        if (!occupancy.TryMove(passenger, command.DestinationCell, session.Map))
        {
            passenger.IsEmbarked = true;
            reason = "disembark destination is blocked";
            return false;
        }

        passenger.CarrierOrTransportBattleUnitId = -1;
        transport.EmbarkedBattleUnitIds.Remove(passenger.UnitId);
        passenger.HasActed = true;
        passenger.CurrentActionPoints = 0;
        passenger.CurrentMovePoints = 0;
        return true;
    }

    private static bool ExecuteLaunchAircraft(BattleSession session, BattleOccupancy occupancy, BattleUnitState carrier, BattleLaunchAircraftCommand command, out string reason)
    {
        reason = string.Empty;
        var aircraft = FindUnit(session, command.AircraftUnitId);
        if (aircraft == null || !aircraft.IsEmbarked || aircraft.CarrierOrTransportBattleUnitId != carrier.UnitId)
        {
            reason = "aircraft is not assigned to this carrier";
            return false;
        }
        if (aircraft.Domain != BattleDomain.Air && aircraft.Domain != BattleDomain.Space)
        {
            reason = "only aircraft or space craft can launch";
            return false;
        }
        var launchCell = session.Map.GetCell(command.LaunchCell);
        if (launchCell == null || !launchCell.Supports(aircraft.Domain) || !AreSameOrAdjacent(session, carrier.CellIndex, command.LaunchCell))
        {
            reason = "invalid launch cell";
            return false;
        }
        aircraft.IsEmbarked = false;
        if (!occupancy.TryMove(aircraft, command.LaunchCell, session.Map))
        {
            aircraft.IsEmbarked = true;
            reason = "launch cell is blocked";
            return false;
        }

        aircraft.CarrierOrTransportBattleUnitId = -1;
        carrier.EmbarkedBattleUnitIds.Remove(aircraft.UnitId);
        carrier.HasActed = true;
        carrier.CurrentActionPoints = 0;
        return true;
    }

    private static bool ExecuteRecoverAircraft(BattleSession session, BattleOccupancy occupancy, BattleUnitState aircraft, BattleRecoverAircraftCommand command, out string reason)
    {
        reason = string.Empty;
        var carrier = FindUnit(session, command.CarrierUnitId);
        if (aircraft.Domain != BattleDomain.Air && aircraft.Domain != BattleDomain.Space)
        {
            reason = "only aircraft or space craft can recover";
            return false;
        }
        if (!CanCarry(aircraft, carrier, out reason))
            return false;
        if (!AreSameOrAdjacent(session, aircraft.CellIndex, carrier.CellIndex))
        {
            reason = "carrier is not in recovery range";
            return false;
        }

        occupancy.Remove(aircraft);
        aircraft.IsEmbarked = true;
        aircraft.CarrierOrTransportBattleUnitId = carrier.UnitId;
        aircraft.CellIndex = -1;
        carrier.EmbarkedBattleUnitIds.Add(aircraft.UnitId);
        aircraft.HasActed = true;
        aircraft.CurrentActionPoints = 0;
        aircraft.CurrentMovePoints = 0;
        return true;
    }

    private static bool ExecuteChangeDepth(BattleSession session, BattleOccupancy occupancy, BattleUnitState unit, BattleChangeDepthCommand command, out string reason)
    {
        reason = string.Empty;
        if (session.Theater != BattleTheater.Underwater || unit.Domain != BattleDomain.Underwater)
        {
            reason = "unit cannot change underwater depth";
            return false;
        }
        var cell = session.Map.GetCell(unit.CellIndex);
        if (cell == null || !cell.SupportsUnderwater)
        {
            reason = "invalid underwater location";
            return false;
        }
        if (command.Depth == BattleDepthBand.Surface)
        {
            reason = "underwater units must surface through a separate transition";
            return false;
        }
        if (command.Depth == BattleDepthBand.Deep && cell.WaterDepthLevel < 2)
        {
            reason = "water is too shallow to dive deep";
            return false;
        }
        if (unit.DepthBand == command.Depth)
        {
            reason = "unit is already at that depth";
            return false;
        }

        int oldBand = unit.OccupancyBand;
        int newBand = command.Depth == BattleDepthBand.Deep ? 2 : 1;
        if (occupancy.IsOccupied(unit.CellIndex, unit.Domain, newBand))
        {
            reason = "requested depth is occupied";
            return false;
        }

        int cellIndex = unit.CellIndex;
        occupancy.Remove(unit);
        unit.DepthBand = command.Depth;
        unit.OccupancyBand = newBand;
        if (!occupancy.TryMove(unit, cellIndex, session.Map))
        {
            // This should only be reachable if map state changed between the
            // validation and move. Restore the previous depth atomically.
            unit.OccupancyBand = oldBand;
            unit.DepthBand = oldBand >= 2 ? BattleDepthBand.Deep : BattleDepthBand.Shallow;
            occupancy.TryMove(unit, cellIndex, session.Map);
            reason = "unable to change depth";
            return false;
        }
        unit.HasActed = true;
        unit.CurrentActionPoints = 0;
        unit.CurrentMovePoints = 0;
        return true;
    }

    private static bool CanCarry(BattleUnitState passenger, BattleUnitState transport, out string reason)
    {
        reason = string.Empty;
        if (passenger == null || transport == null || passenger.Side != transport.Side || transport.IsEmbarked)
        {
            reason = "invalid transport";
            return false;
        }
        var data = transport.Snapshot?.UnitData;
        var passengerData = passenger.Snapshot?.UnitData;
        if (data == null || passengerData == null || !data.isTransport || !data.CanCarryUnitCategory(passengerData.unitType))
        {
            reason = "transport cannot carry this unit";
            return false;
        }
        if (transport.EmbarkedBattleUnitIds.Count >= data.transportCapacity)
        {
            reason = "transport capacity is full";
            return false;
        }
        return true;
    }

    private static bool AreSameOrAdjacent(BattleSession session, int fromCell, int toCell)
    {
        if (fromCell == toCell)
            return true;
        var from = session.Map.GetCell(fromCell);
        if (from?.NeighborIndices == null)
            return false;
        for (int i = 0; i < from.NeighborIndices.Length; i++)
            if (from.NeighborIndices[i] == toCell)
                return true;
        return false;
    }

    private static BattleUnitState FindUnit(BattleSession session, int unitId)
    {
        for (int i = 0; i < session.Units.Count; i++)
        {
            if (session.Units[i].UnitId == unitId)
                return session.Units[i];
        }

        return null;
    }

    private static bool HasExposed(BattleUnitState unit)
    {
        for (int i = 0; i < unit.StatusEffects.Count; i++)
        {
            if (unit.StatusEffects[i].Type == BattleStatusEffectType.Exposed)
                return true;
        }

        return false;
    }

    private static bool CanCounterAttack(BattleUnitState unit, int weaponIndex, bool followUp)
        => (!unit.CounterAttackedThisActivation || followUp) && IsWeaponReady(unit, weaponIndex, out _);

    private static bool IsWeaponReady(BattleUnitState unit, int index, out string reason)
    {
        reason = string.Empty;
        if (unit == null || index < 0 || index >= unit.WeaponAmmo.Count || index >= unit.WeaponCooldowns.Count)
        { reason = "weapon state unavailable"; return false; }
        if (unit.WeaponAmmo[index] == 0) { reason = "weapon is out of ammunition"; return false; }
        if (unit.WeaponCooldowns[index] > 0) { reason = "weapon is cooling down"; return false; }
        return true;
    }

    private static void ConsumeWeapon(BattleUnitState unit, int index, TacticalWeaponProfile weapon)
    {
        if (unit == null || index < 0 || index >= unit.WeaponAmmo.Count) return;
        if (unit.WeaponAmmo[index] > 0) unit.WeaponAmmo[index]--;
        unit.WeaponCooldowns[index] = weapon != null ? Mathf.Max(0, weapon.cooldownRounds) : 0;
    }

    private static void ApplySplashDamage(BattleSession session, BattleOccupancy occupancy, BattleUnitState attacker, BattleUnitState primaryTarget, BattleAttackProfile attackProfile, int primaryDamage)
    {
        if (attackProfile == null || !attackProfile.hasSplashDamage || attackProfile.splashRadius <= 0)
            return;

        for (int i = 0; i < session.Units.Count; i++)
        {
            var candidate = session.Units[i];
            if (candidate == null || candidate == attacker || candidate == primaryTarget || !candidate.IsAliveAndActive || candidate.Side == attacker.Side)
                continue;
            if (session.MapDistance(primaryTarget.CellIndex, candidate.CellIndex) > attackProfile.splashRadius)
                continue;
            int splashDamage = Mathf.Max(CombatDamageFormula.MinimumDamage, Mathf.RoundToInt(primaryDamage * attackProfile.splashDamageMultiplier));
            ApplyDamage(session, occupancy, candidate, splashDamage, attacker);
        }
    }

    private static bool CanUsePostAttackMove(BattleUnitState unit, BattleSide activeSide)
    {
        if (unit == null)
            return false;

        return unit.Side == activeSide
            && unit.IsAliveAndActive
            && unit.CurrentMovePoints > 0
            && BattleUniqueAbilityRules.AllowsPostAttackMove(unit);
    }

    internal static void ApplyDamage(BattleSession session, BattleOccupancy occupancy, BattleUnitState target, int damage, BattleUnitState attacker = null)
    {
        target.CurrentHealth -= damage;
        if (target.CurrentHealth <= 0)
        {
            target.CurrentHealth = 0;
            target.IsDead = true;
            target.HasKillerAttribution = damage > 0 && attacker?.Snapshot != null;
            target.KillerCampaignRuntimeId = target.HasKillerAttribution ? attacker.Snapshot.CampaignRuntimeId : 0;
            target.KillerCivilizationMapActorSlot = target.HasKillerAttribution ? attacker.Snapshot.Owner?.MapActorSlot ?? -1 : -1;
            // Preserve the host's battlefield position before occupancy.Remove
            // resets CellIndex. Cargo survival and carrier recovery are resolved
            // from the destruction location, not from the sentinel cell -1.
            int destroyedAtCell = target.CellIndex;
            occupancy.Remove(target);
            ResolveCargoOnHostDestroyed(session, occupancy, target, destroyedAtCell);
        }
    }

    private static void ResolveCargoOnHostDestroyed(BattleSession session, BattleOccupancy occupancy, BattleUnitState host, int destroyedAtCell)
    {
        if (host.EmbarkedBattleUnitIds.Count == 0)
            return;

        var cargoIds = new List<int>(host.EmbarkedBattleUnitIds);
        host.EmbarkedBattleUnitIds.Clear();
        for (int i = 0; i < cargoIds.Count; i++)
        {
            var cargo = FindUnit(session, cargoIds[i]);
            if (cargo == null || cargo.IsDead)
                continue;

            cargo.IsEmbarked = false;
            cargo.CarrierOrTransportBattleUnitId = -1;
            bool rescuedByCarrier = TryRecoverToFriendlyCarrier(session, cargo, host.Side, destroyedAtCell);
            bool canDeploy = !rescuedByCarrier
                && session.Map.GetCell(destroyedAtCell)?.Supports(cargo.Domain) == true
                && session.Random.NextUnitFloat() < 0.35f
                && occupancy.TryMove(cargo, destroyedAtCell, session.Map);

            if (rescuedByCarrier)
                continue;

            if (canDeploy)
            {
                cargo.CurrentHealth = System.Math.Max(1, cargo.CurrentHealth / 2);
                cargo.StatusEffects.Add(new BattleStatusEffect { Type = BattleStatusEffectType.Exposed, RemainingRounds = 1 });
                cargo.HasActed = true;
                cargo.CurrentActionPoints = 0;
                cargo.CurrentMovePoints = 0;
                continue;
            }

            cargo.CurrentHealth = 0;
            cargo.IsDead = true;
            cargo.HasKillerAttribution = host.HasKillerAttribution;
            cargo.KillerCampaignRuntimeId = host.KillerCampaignRuntimeId;
            cargo.KillerCivilizationMapActorSlot = host.KillerCivilizationMapActorSlot;
            occupancy.Remove(cargo);
        }
    }

    private static bool TryRecoverToFriendlyCarrier(BattleSession session, BattleUnitState cargo, BattleSide side, int hostCell)
    {
        if (cargo.Domain != BattleDomain.Air && cargo.Domain != BattleDomain.Space)
            return false;

        for (int i = 0; i < session.Units.Count; i++)
        {
            var carrier = session.Units[i];
            if (carrier == null || carrier.IsDead || carrier.Side != side || carrier.IsEmbarked)
                continue;
            if (!AreSameOrAdjacent(session, hostCell, carrier.CellIndex))
                continue;
            if (!CanCarry(cargo, carrier, out _))
                continue;

            cargo.IsEmbarked = true;
            cargo.CarrierOrTransportBattleUnitId = carrier.UnitId;
            cargo.CellIndex = -1;
            carrier.EmbarkedBattleUnitIds.Add(cargo.UnitId);
            return true;
        }
        return false;
    }
}
