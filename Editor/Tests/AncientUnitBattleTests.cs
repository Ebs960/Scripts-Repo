using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class AncientUnitBattleTests
{
    private readonly List<Object> objects = new();
    private BattleRuleset rules;
    private BattleCombatResolver resolver;
    private GameEventManager previousGameEventManager;

    [SetUp]
    public void SetUp()
    {
        previousGameEventManager = GameEventManager.Instance;
        rules = ScriptableObject.CreateInstance<BattleRuleset>();
        objects.Add(rules);
        resolver = new BattleCombatResolver(rules);
    }

    [TearDown]
    public void TearDown()
    {
        typeof(GameEventManager).GetProperty(nameof(GameEventManager.Instance))
            .SetValue(null, previousGameEventManager);
        foreach (var obj in objects) Object.DestroyImmediate(obj);
        objects.Clear();
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void EagleWarriorRequiresASecondCommandAndNeverGetsAThird(bool switchTarget, bool killFirstTarget)
    {
        var attacker = CreateUnit("Classical Age Units/Eagle Warrior", BattleSide.Attacker, 1, 100);
        var first = CreateUnit("Bronze Age Units/Heavy Infantry", BattleSide.Defender, 2, killFirstTarget ? 1 : 100);
        var second = CreateUnit("Bronze Age Units/Heavy Infantry", BattleSide.Defender, 3, 100);
        var (session, occupancy, executor) = CreateBattle(attacker, first, second);

        Assert.That(executor.Execute(session, occupancy, Attack(attacker, first), out var reason), Is.True, reason);
        Assert.That(first.IsDead, Is.EqualTo(killFirstTarget));
        Assert.That(first.KillerCampaignRuntimeId,
            Is.EqualTo(killFirstTarget ? attacker.Snapshot.CampaignRuntimeId : 0));
        Assert.That(second.CurrentHealth, Is.EqualTo(100));
        Assert.That(attacker.CurrentMovePoints, Is.Zero);
        Assert.That(attacker.CurrentActionPoints, Is.EqualTo(1));

        var target = switchTarget ? second : first;
        var preview = executor.PreviewAttack(session, attacker, target, 0);
        Assert.That(preview.CanAttack, Is.True, preview.RejectionReason);
        // (14 attack - 4 defense) x 0.65 follow-up multiplier.
        Assert.That(preview.PredictedDamage, Is.EqualTo(6));
        Assert.That(preview.CounterattackPossible, Is.True);
        int healthBefore = target.CurrentHealth;
        Assert.That(executor.Execute(session, occupancy, Attack(attacker, target), out reason), Is.True, reason);
        Assert.That(healthBefore - target.CurrentHealth, Is.EqualTo(6));
        Assert.That(executor.Execute(session, occupancy, Attack(attacker, target), out _), Is.False);

        new BattleTurnController(rules).BeginRound(session);
        Assert.That(attacker.CurrentActionPoints, Is.EqualTo(2));
        Assert.That(attacker.HasAttackedThisTurn, Is.False);
    }

    [Test]
    public void CounterattackCanKillEagleWarriorBeforeItsSecondStrike()
    {
        var attacker = CreateUnit("Classical Age Units/Eagle Warrior", BattleSide.Attacker, 1, 1);
        var defender = CreateUnit("Bronze Age Units/Heavy Infantry", BattleSide.Defender, 2, 100);
        var (session, occupancy, executor) = CreateBattle(attacker, defender);

        Assert.That(executor.Execute(session, occupancy, Attack(attacker, defender), out var reason), Is.True, reason);
        Assert.That(attacker.IsDead, Is.True);
        Assert.That(executor.Execute(session, occupancy, Attack(attacker, defender), out _), Is.False);
    }

    // (8 ranged - 4 defense) x 1.3 while stationary.
    [TestCase(false, 5)]
    [TestCase(true, 4)]
    public void ChuKoNuUsesOneActionAndRoundsTheAggregateDamage(bool moved, int expectedDamage)
    {
        var attacker = CreateUnit("Iron Age Units/Chu Ko Nu", BattleSide.Attacker, 1, 100);
        var defender = CreateUnit("Bronze Age Units/Heavy Infantry", BattleSide.Defender, 2, 100);
        var (session, occupancy, executor) = CreateBattle(attacker, defender);
        attacker.HasMoved = moved;
        attacker.WeaponAmmo[0] = 2;

        var preview = executor.PreviewAttack(session, attacker, defender, 0);
        Assert.That(preview.CanAttack, Is.True, preview.RejectionReason);
        Assert.That(preview.PredictedDamage, Is.EqualTo(expectedDamage));
        Assert.That(executor.Execute(session, occupancy, Attack(attacker, defender, true), out var reason), Is.True, reason);
        Assert.That(100 - defender.CurrentHealth, Is.EqualTo(expectedDamage));
        Assert.That(attacker.WeaponAmmo[0], Is.EqualTo(1));
        Assert.That(attacker.CurrentActionPoints, Is.Zero);
    }

    [Test]
    public void GaesataeFirstStrikeBonusIsConsumedByTheFirstInitiatedMelee()
    {
        var attacker = CreateUnit("Iron Age Units/Gaesatae", BattleSide.Attacker, 1, 100);
        var defender = CreateUnit("Bronze Age Units/Heavy Infantry", BattleSide.Defender, 2, 100);
        var (session, occupancy, executor) = CreateBattle(attacker, defender);

        Assert.That(BattleUniqueAbilityRules.GetAttackMultiplier(Melee(attacker, defender, session)), Is.EqualTo(1.35f).Within(.001f));
        Assert.That(executor.Execute(session, occupancy, Attack(attacker, defender), out var reason), Is.True, reason);
        Assert.That(attacker.FirstMeleeBonusUsed, Is.True);
        Assert.That(BattleUniqueAbilityRules.GetAttackMultiplier(Melee(attacker, defender, session)), Is.EqualTo(1f).Within(.001f));
    }

    [Test]
    public void HopliteGainsAttackAgainstMountedTargetsOnly()
    {
        var hoplite = CreateUnit("Iron Age Units/Hoplite", BattleSide.Attacker, 1, 100);
        var cavalry = CreateUnit("Classical Age Units/Companion Cavalry", BattleSide.Defender, 2, 100);
        var infantry = CreateUnit("Bronze Age Units/Heavy Infantry", BattleSide.Defender, 3, 100);
        var (session, _, _) = CreateBattle(hoplite, cavalry, infantry);

        Assert.That(BattleUniqueAbilityRules.GetAttackMultiplier(Melee(hoplite, cavalry, session)), Is.EqualTo(1.25f).Within(.001f));
        Assert.That(BattleUniqueAbilityRules.GetAttackMultiplier(Melee(hoplite, infantry, session)), Is.EqualTo(1f).Within(.001f));
    }

    [Test]
    public void WoundedMauryanElephantLosesAttackAndChargeBonus()
    {
        var elephant = CreateUnit("Iron Age Units/Mauryan War Elephant", BattleSide.Attacker, 1, 100);
        var infantry = CreateUnit("Bronze Age Units/Heavy Infantry", BattleSide.Defender, 2, 100);
        var (session, _, _) = CreateBattle(elephant, infantry);
        elephant.CurrentHealth = elephant.Snapshot.MaximumHealth;

        Assert.That(BattleUniqueAbilityRules.GetAttackMultiplier(Melee(elephant, infantry, session)), Is.EqualTo(1.2f).Within(.001f));
        Assert.That(BattleUniqueAbilityRules.SuppressesCharge(Melee(elephant, infantry, session)), Is.False);

        elephant.CurrentHealth = Mathf.FloorToInt(elephant.Snapshot.MaximumHealth * .2f);
        Assert.That(BattleUniqueAbilityRules.GetAttackMultiplier(Melee(elephant, infantry, session)), Is.EqualTo(.95f).Within(.001f));
        Assert.That(BattleUniqueAbilityRules.SuppressesCharge(Melee(elephant, infantry, session)), Is.True);
    }

    [Test]
    public void SprintAddsMovementAndRespectsCooldown()
    {
        var unit = CreateUnit("Iron Age Units/Nguni Shieldbearer", BattleSide.Attacker, 1, 100);
        var enemy = CreateUnit("Bronze Age Units/Heavy Infantry", BattleSide.Defender, 2, 100);
        var (session, occupancy, executor) = CreateBattle(unit, enemy);
        var sprint = new BattleSprintCommand { UnitId = unit.UnitId, CommandType = BattleCommandType.Sprint };

        Assert.That(executor.Execute(session, occupancy, sprint, out var reason), Is.True, reason);
        Assert.That(unit.CurrentMovePoints, Is.EqualTo(3));
        Assert.That(executor.Execute(session, occupancy, sprint, out _), Is.False);

        for (int i = 0; i < 3; i++) BattleUniqueAbilityRules.OnSideTurnStarted(session, BattleSide.Attacker);
        Assert.That(BattleUniqueAbilityRules.CanSprint(unit, BattleSide.Attacker, out reason), Is.True, reason);
    }

    [Test]
    public void SlowReducesNextTurnMovementOnceAndDoesNotStack()
    {
        var unit = CreateUnit("Bronze Age Units/Heavy Infantry", BattleSide.Defender, 1, 100);
        var (session, _, _) = CreateBattle(unit);

        BattleUniqueAbilityRules.ApplySlow(session, unit);
        BattleUniqueAbilityRules.ApplySlow(session, unit);
        Assert.That(unit.StatusEffects.FindAll(s => s.Type == BattleStatusEffectType.Slowed).Count, Is.EqualTo(1));

        BattleUniqueAbilityRules.OnSideTurnStarted(session, BattleSide.Defender);
        Assert.That(unit.CurrentMovePoints, Is.EqualTo(1));
        BattleUniqueAbilityRules.OnSideTurnStarted(session, BattleSide.Defender);
        Assert.That(unit.CurrentMovePoints, Is.EqualTo(1));
    }

    [Test]
    public void ForestConcealmentHidesUntilAnEnemyIsAdjacent()
    {
        var stalker = CreateUnit("Neolithic Units/Woodland Stalker", BattleSide.Attacker, 1, 100);
        var enemy = CreateUnit("Bronze Age Units/Heavy Infantry", BattleSide.Defender, 2, 100);
        var (session, _, _) = CreateBattle(stalker, enemy);
        session.Map.GetCell(0).IsForest = true;
        session.Map.GetCell(1).LocalQ = 4;
        var detection = new BattleDetectionService();

        detection.Update(session, BattleSide.Defender);
        Assert.That(stalker.IsConcealed, Is.True);
        Assert.That(detection.GetLevel(BattleSide.Defender, stalker), Is.EqualTo(BattleDetectionLevel.Undetected));

        session.Map.GetCell(1).LocalQ = 1;
        detection.Update(session, BattleSide.Defender);
        Assert.That(stalker.IsConcealed, Is.False);
        Assert.That(detection.GetLevel(BattleSide.Defender, stalker), Is.Not.EqualTo(BattleDetectionLevel.Undetected));
    }

    [Test]
    public void BalearicSlingerGetsRangeOnlyWhileStationary()
    {
        var slinger = CreateUnit("Iron Age Units/Balearic Slinger", BattleSide.Attacker, 1, 100);
        var enemy = CreateUnit("Bronze Age Units/Heavy Infantry", BattleSide.Defender, 2, 100);
        var (session, _, _) = CreateBattle(slinger, enemy);

        Assert.That(BattleUniqueAbilityRules.GetRangeBonus(slinger, enemy, session), Is.EqualTo(1));
        slinger.HasMoved = true;
        Assert.That(BattleUniqueAbilityRules.GetRangeBonus(slinger, enemy, session), Is.Zero);
    }

    [TestCase(true, 42)]
    [TestCase(true, 7919)]
    [TestCase(false, 42)]
    public void HealthyClubmenDefeatSheepInProductionEliminationSimulation(bool clubsAttack, int seed)
    {
        var (manager, preview) = CreateClubmenSheepPreview(clubsAttack);

        Assert.That(manager.TrySimulateForecastSample(preview, seed, out var result), Is.True);
        Assert.That(result.WinningSide, Is.EqualTo(clubsAttack ? BattleSide.Attacker : BattleSide.Defender));
        Assert.That(result.ResolutionType, Is.EqualTo(BattleResolutionType.Elimination));
        Assert.That(result.UnitOutcomes.FindAll(o => o.Died).Count, Is.EqualTo(1));
        Assert.That(result.UnitOutcomes.Find(o => o.Died).CampaignRuntimeId,
            Is.EqualTo((clubsAttack ? preview.DefenderUnits : preview.AttackerUnits)[0].CampaignRuntimeId));
        var casualty = result.UnitOutcomes.Find(o => o.Died);
        Assert.That(casualty.HasKillerAttribution, Is.True);
        Assert.That(result.UnitOutcomes.Find(o => o.CampaignRuntimeId == casualty.KillerCampaignRuntimeId)?.Side,
            Is.EqualTo(clubsAttack ? BattleSide.Attacker : BattleSide.Defender));
        foreach (var snapshot in preview.AttackerUnits)
            Assert.That(snapshot.SourceUnit.currentHealth, Is.EqualTo(snapshot.StartingHealth), "Forecasts must not damage campaign units.");
        foreach (var snapshot in preview.DefenderUnits)
            Assert.That(snapshot.SourceUnit.currentHealth, Is.EqualTo(snapshot.StartingHealth), "Forecasts must not damage campaign units.");
    }

    [UnityTest]
    public IEnumerator ClubmenForecastCountsWinsInsteadOfRoundLimitLosses()
    {
        var (manager, preview) = CreateClubmenSheepPreview(true);
        rules.autoResolveForecastSamples = 10;
        BattleAutoResolveForecast forecast = null;
        yield return new BattleAutoResolveEstimator().Estimate(manager, preview, value => forecast = value);

        Assert.That(forecast, Is.Not.Null);
        Assert.That(forecast.IsProvisional, Is.False);
        Assert.That(forecast.AttackerSimulatedWins, Is.EqualTo(forecast.SimulationCount));
        Assert.That(forecast.AttackerWinProbability, Is.EqualTo(1f));
        Assert.That(forecast.DefenderHeldCount, Is.Zero);
        Assert.That(forecast.InvalidSimulationCount, Is.Zero);
    }

    [UnityTest]
    public IEnumerator StalemateForecastIdentifiesRoundLimitDefenderHolds()
    {
        var (manager, preview) = CreateClubmenSheepPreview(true);
        rules.autoResolveForecastSamples = 10;
        foreach (var snapshot in preview.AttackerUnits) snapshot.Weapons.Clear();
        foreach (var snapshot in preview.DefenderUnits) snapshot.Weapons.Clear();
        BattleAutoResolveForecast forecast = null;
        yield return new BattleAutoResolveEstimator().Estimate(manager, preview, value => forecast = value);

        Assert.That(forecast, Is.Not.Null);
        Assert.That(forecast.DefenderSimulatedWins, Is.EqualTo(forecast.SimulationCount));
        Assert.That(forecast.DefenderHeldCount, Is.EqualTo(forecast.SimulationCount));
        Assert.That(forecast.EstimatedAttackerSoldierLosses, Is.Zero);
        Assert.That(forecast.EstimatedDefenderSoldierLosses, Is.Zero);
    }

    [Test]
    public void TacticalDiagnosticsReportRuntimeHealthAndRoundLimitWithoutCombat()
    {
        var (manager, preview) = CreateClubmenSheepPreview(true);
        var source = preview.AttackerUnits[0].SourceUnit;
        source.SetGoldMaintenanceState(false);
        typeof(BaseUnit).GetProperty(nameof(BaseUnit.currentHealth)).SetValue(source, source.MaxHealth / 2);
        var damaged = new BattleUnitSnapshot(source, null, 3, 1);
        preview.AttackerUnits[0] = damaged;
        LogAssert.Expect(LogType.Log, new Regex(
            $@"(?s)\[BattlePreview\].*HP={damaged.StartingHealth}/{damaged.MaximumHealth}.*melee={damaged.MeleeAttack}.*goldUpkeepOK=False"));
        typeof(BattleManager).GetMethod("LogPreviewDiagnostics", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(manager, new object[] { preview });

        foreach (var snapshot in preview.AttackerUnits) snapshot.Weapons.Clear();
        foreach (var snapshot in preview.DefenderUnits) snapshot.Weapons.Clear();
        var state = (BattleState)typeof(BattleManager).GetMethod("BuildBattleState", BindingFlags.Instance | BindingFlags.NonPublic,
            null, new[] { typeof(EngagementPreview), typeof(int), typeof(bool) }, null)
            .Invoke(manager, new object[] { preview, preview.RandomSeed, false });
        state.ReplayLog = new BattleReplayLog();
        var result = (BattleResult)typeof(BattleManager).GetMethod("SimulateBattle", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(manager, new object[] { state, true, true });
        typeof(BattleManager).GetProperty(nameof(BattleManager.ActiveBattleState)).SetValue(manager, state);

        LogAssert.Expect(LogType.Log, new Regex(
            $@"(?s)\[BattleResult\].*reason=DefenderHeld.*Round limit reached.*commands Attacker Wait=.*HP={damaged.StartingHealth}->{damaged.StartingHealth}/{damaged.MaximumHealth}"));
        typeof(BattleManager).GetMethod("LogResultDiagnostics", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(manager, new object[] { result });
    }

    [Test]
    public void ProductionRiverBoardsNeverSeparateTheArmies(
        [Values(ElevationTier.Flat, ElevationTier.Hill, ElevationTier.Mountain)] ElevationTier tier,
        [Values(0f, 60f, 90f, 180f)] float approachDegrees,
        [Values(42, -1451212606)] int seed)
    {
        var (manager, preview) = CreateClubmenSheepPreview(true);
        var anchor = new HexTileData { biome = Biome.Plains, isRiver = true, isPassable = true, elevationTier = tier };
        preview.RandomSeed = seed;
        preview.ApproachDirectionXZ = new Vector2(Mathf.Cos(approachDegrees * Mathf.Deg2Rad), Mathf.Sin(approachDegrees * Mathf.Deg2Rad));
        preview.Map = (BattleMap)typeof(BattleMapBuilder).GetMethod("BuildLocalMap", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(new BattleMapBuilder(rules), new object[] { preview, 3, anchor });
        BattleElevationResolver.GenerateLocalElevations(preview.Map, anchor, seed);
        BattleDeploymentBuilder.BuildDeploymentZones(preview.Map, preview, rules.deploymentDepthCells);

        Assert.That(manager.TrySimulateForecastSample(preview, seed, out var result), Is.True);
        Assert.That(result.ResolutionType, Is.EqualTo(BattleResolutionType.Elimination));
        Assert.That(result.WinningSide, Is.EqualTo(BattleSide.Attacker));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ResultCleanupRequiresContinueOnlyForPlayerBattles(bool playerInvolved)
    {
        var (manager, preview) = CreateClubmenSheepPreview(true);
        var ownerObject = new GameObject("Battle owner");
        objects.Add(ownerObject);
        ownerObject.SetActive(false);
        var owner = ownerObject.AddComponent<Civilization>();
        owner.isPlayerControlled = playerInvolved;
        preview.Attacker = preview.AttackerUnits[0].SourceUnit;
        typeof(BaseUnit).GetProperty(nameof(BaseUnit.owner)).SetValue(preview.Attacker, owner);
        var state = (BattleState)typeof(BattleManager).GetMethod("BuildBattleState",
            BindingFlags.Instance | BindingFlags.NonPublic, null,
            new[] { typeof(EngagementPreview), typeof(int), typeof(bool) }, null)
            .Invoke(manager, new object[] { preview, preview.RandomSeed, false });
        typeof(BattleManager).GetProperty(nameof(BattleManager.ActiveBattleState)).SetValue(manager, state);
        typeof(BattleManager).GetField("logBattleDiagnostics", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(manager, false);
        var interaction = GameInteractionStateService.GetOrCreate();
        objects.Add(interaction.gameObject);
        interaction.SetMode(GameInteractionMode.BattlePreview);
        var result = new BattleResult
        {
            BattleId = state.Session.BattleId, WasAutoResolved = true,
            WinningSide = BattleSide.Attacker, ResolutionType = BattleResolutionType.DefenderHeld
        };

        manager.FinishActiveBattle(result);

        Assert.That(result.CampaignApplied, Is.True);
        Assert.That(result.WasPlayerInvolved, Is.EqualTo(playerInvolved));
        Assert.That(manager.IsBattleActive, Is.False);
        Assert.That(manager.PendingResult, Is.SameAs(playerInvolved ? result : null));
        Assert.That(manager.PendingPreview, Is.SameAs(playerInvolved ? preview : null));
        Assert.That(interaction.Mode, Is.EqualTo(playerInvolved
            ? GameInteractionMode.BattleResult : GameInteractionMode.Campaign));
        if (playerInvolved)
        {
            manager.ContinueAfterBattleResult();
            Assert.That(interaction.IsCampaignInteractive, Is.True);
            Assert.That(manager.PendingPreview, Is.Null);
            Assert.That(manager.PendingResult, Is.Null);
        }
    }

    [Test]
    public void InitiatedBattleFollowsFormationAndResetsEachTurn()
    {
        var host = new GameObject("Army battle owner");
        objects.Add(host);
        host.SetActive(false);
        var owner = host.AddComponent<Civilization>();
        var first = CreateUnit("Paleolithic Units/Clubman", BattleSide.Attacker, 1).Snapshot.SourceUnit;
        var second = CreateUnit("Paleolithic Units/Clubman", BattleSide.Attacker, 2).Snapshot.SourceUnit;
        foreach (var unit in new[] { first, second })
        {
            typeof(BaseUnit).GetProperty(nameof(BaseUnit.owner)).SetValue(unit, owner);
            unit.AssignMilitaryFormation("test-army", MilitaryFormationType.Army);
            owner.combatUnits.Add(unit);
        }

        CampaignArmyService.MarkBattleInitiated(first);
        Assert.That(CampaignArmyService.HasInitiatedBattleThisTurn(second), Is.True);
        var battleHost = new GameObject("Army battle manager");
        objects.Add(battleHost);
        battleHost.SetActive(false);
        var manager = battleHost.AddComponent<BattleManager>();
        var enemy = CreateUnit("Animals/Sheep", BattleSide.Defender, 3).Snapshot.SourceUnit;
        var direct = manager.RequestEngagement(second, enemy);
        var parties = manager.RequestEngagement(CampaignBattleParty.FromArmy(second), CampaignBattleParty.FromArmy(enemy));
        Assert.That(direct.IsValid, Is.False);
        Assert.That(parties.IsValid, Is.False);
        Assert.That(direct.RejectionReason, Does.Contain("already initiated"));
        Assert.That(parties.RejectionReason, Does.Contain("already initiated"));
        second.AssignMilitaryFormation("detached-army", MilitaryFormationType.Army);
        Assert.That(CampaignArmyService.HasInitiatedBattleThisTurn(second), Is.True);

        second.RestoreState(second.currentHealth, 0, 1, true, TileLayer.Surface, true);
        Assert.That(CampaignArmyService.HasInitiatedBattleThisTurn(second), Is.True);
        var canReinforce = typeof(BattleParticipantCollector).GetMethod("CanReinforce", BindingFlags.Static | BindingFlags.NonPublic);
        var arguments = new object[] { second, null };
        Assert.That((bool)canReinforce.Invoke(null, arguments), Is.True, (string)arguments[1]);
        second.ResetForNewTurn();
        Assert.That(CampaignArmyService.HasInitiatedBattleThisTurn(second), Is.False);
        Assert.That(CampaignArmyService.HasInitiatedBattleThisTurn(first), Is.True);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void AiAdvanceUsesAffordableTerrainCostsAndCliffDetours(bool cliff)
    {
        var attacker = CreateUnit("Paleolithic Units/Clubman", BattleSide.Attacker, 1);
        var enemy = CreateUnit("Animals/Sheep", BattleSide.Defender, 2);
        var map = cliff ? CreateMap((0, 0), (1, 0), (2, 0), (0, 1), (1, 1))
            : CreateMap((0, 0), (1, 0), (2, 0), (3, 0), (4, 0), (5, 0), (6, 0));
        int enemyCell = cliff ? 2 : 6;
        if (cliff)
        {
            map.GetCell(1).ElevationLevel = 3;
            map.GetCell(2).ElevationLevel = 3;
            map.GetCell(4).ElevationLevel = 2;
        }
        else
            for (int i = 1; i < enemyCell; i++) map.GetCell(i).IsForest = true;
        var occupancy = new BattleOccupancy();
        Assert.That(occupancy.TryMove(attacker, 0, map), Is.True);
        Assert.That(occupancy.TryMove(enemy, enemyCell, map), Is.True);
        // A legacy objective also exercises replacement of the old hop-count movement planner.
        var objective = new BattleObjective { CellIndex = enemyCell, Type = BattleObjectiveType.Elimination };
        var session = new BattleSession(1, 0, 0, rules.maxRounds, 42, map, new() { attacker, enemy }, objective, new());
        session.StartSide(BattleSide.Attacker);
        var movement = new BattleMovementService(new BattlePathfinder(rules));
        var executor = new BattleCommandExecutor(movement, resolver, new BattleLineOfSight());
        var command = new BattleAIEvaluator(movement).PickBestCommand(session, attacker, occupancy);

        Assert.That(command, Is.TypeOf<BattleMoveCommand>());
        var move = (BattleMoveCommand)command;
        Assert.That(move.Path, Is.EqualTo(cliff ? new[] { 0, 3, 4 } : new[] { 0, 1 }));
        Assert.That(executor.Execute(session, occupancy, move, out string reason), Is.True, reason);
        Assert.That(attacker.CurrentMovePoints, Is.EqualTo(cliff ? 0 : 1));
    }

    [TestCase(BattleResolutionType.Elimination, true, true, 10)]
    [TestCase(BattleResolutionType.AutoResolved, true, true, 10)]
    [TestCase(BattleResolutionType.AutoResolved, false, false, 0)]
    [TestCase(BattleResolutionType.AutoResolved, true, false, 10)]
    public void BattleResultsHarvestAndDispatchOnlyAttributedParticipatingKillsOnce(
        BattleResolutionType resolution, bool participated, bool attributed, int expectedFood)
    {
        var host = new GameObject("Wildlife harvest test");
        objects.Add(host);
        host.SetActive(false);
        var victor = host.AddComponent<Civilization>();
        var hunter = host.AddComponent<BattleResultTestUnit>();
        hunter.SetOwner(victor);

        var deerObject = new GameObject("Deer");
        objects.Add(deerObject);
        deerObject.SetActive(false);
        var deer = deerObject.AddComponent<BattleResultTestUnit>();
        typeof(CombatUnit).GetField("<data>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(deer, AssetDatabase.LoadAssetAtPath<CombatUnitData>("Assets/Scripts Repo/Units/Animals/Deer.asset"));
        var hunterSnapshot = new BattleUnitSnapshot(hunter, null, 2, 1);
        var snapshot = new BattleUnitSnapshot(deer, null, 2, 1);
        var preview = new EngagementPreview { Attacker = hunter };
        preview.AttackerUnits.Add(hunterSnapshot);
        preview.DefenderUnits.Add(snapshot);
        var result = new BattleResult { WinningSide = BattleSide.Attacker, ResolutionType = resolution };
        var eventManager = CreateGameEventManager();
        int missionKillCount = 0;
        eventManager.OnMissionUnitKilled += args =>
        {
            missionKillCount++;
            Assert.That(args.Attacker, Is.SameAs(hunter));
            Assert.That(args.AttackerCivilization, Is.SameAs(victor));
            Assert.That(args.Defender, Is.SameAs(deer));
            Assert.That(args.IsLethal, Is.True);
        };
        var missionObject = ScriptableObject.CreateInstance<MissionData>();
        objects.Add(missionObject);
        missionObject.objectives.Add(new MissionData.Objective
        {
            objectiveName = "Defeat animals",
            type = MissionData.ObjectiveType.DefeatAnimals,
            targetValue = 10,
        });
        typeof(Civilization).GetProperty(nameof(Civilization.MapActorSlot))
            .SetValue(victor, 123);
        var crisisHost = new GameObject("Mission progress test");
        crisisHost.SetActive(false);
        objects.Add(crisisHost);
        var crisisManager = crisisHost.AddComponent<CrisisManager>();
        var missionState = new CrisisManager.MissionState
        {
            mission = missionObject,
            objectiveProgress = new[] { 0 },
            objectiveCompleted = new[] { false },
            resolvedTargets = new[] { 10 },
            consecutiveTurnProgress = new[] { 0 },
        };
        ((Dictionary<int, CrisisManager.MissionState>)typeof(CrisisManager)
            .GetField("activeMissions", BindingFlags.Instance | BindingFlags.NonPublic)
            .GetValue(crisisManager))[victor.MapActorSlot] = missionState;
        typeof(CrisisManager).GetMethod("TrySubscribeToGameEvents", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(crisisManager, null);
        result.UnitOutcomes.Add(new BattleUnitOutcome
        {
            CampaignRuntimeId = snapshot.CampaignRuntimeId, Side = BattleSide.Defender,
            Participated = participated, Died = true,
            HasKillerAttribution = participated && attributed,
            KillerCampaignRuntimeId = participated && attributed ? hunterSnapshot.CampaignRuntimeId : 0,
            KillerCivilizationMapActorSlot = participated && attributed ? victor.MapActorSlot : -1,
        });

        var applier = new BattleResultApplier();
        applier.Apply(result, preview);
        applier.Apply(result, preview);
        Assert.That(victor.food, Is.EqualTo(expectedFood));
        Assert.That(deer.Deaths, Is.EqualTo(participated ? 1 : 0));
        Assert.That(missionKillCount, Is.EqualTo(participated && attributed ? 1 : 0));
        Assert.That(missionState.objectiveProgress[0], Is.EqualTo(participated && attributed ? 1 : 0));
    }

    private sealed class BattleResultTestUnit : CombatUnit
    {
        public int Deaths { get; private set; }
        public void SetOwner(Civilization civilization) => owner = civilization;
        public override void KillFromBattle(BaseUnit killer = null) => Deaths++;
    }

    private GameEventManager CreateGameEventManager()
    {
        var host = new GameObject("Mission kill event test");
        host.SetActive(false);
        objects.Add(host);
        var manager = host.AddComponent<GameEventManager>();
        typeof(GameEventManager).GetProperty(nameof(GameEventManager.Instance)).SetValue(null, manager);
        return manager;
    }

    private (BattleManager manager, EngagementPreview preview) CreateClubmenSheepPreview(bool clubsAttack)
    {
        var clubSide = clubsAttack ? BattleSide.Attacker : BattleSide.Defender;
        var first = CreateUnit("Paleolithic Units/Clubman", clubSide, 1);
        var second = CreateUnit("Paleolithic Units/Clubman", clubSide, 2);
        var sheep = CreateUnit("Animals/Sheep", clubsAttack ? BattleSide.Defender : BattleSide.Attacker, 3);
        var coordinates = new List<(int q, int r)>();
        for (int q = -3; q <= 3; q++)
            for (int r = -3; r <= 3; r++)
                if (Mathf.Abs(q + r) <= 3) coordinates.Add((q, r));
        var map = CreateMap(coordinates.ToArray());
        foreach (var cell in map.Cells)
        {
            if (cell.LocalQ <= -2) cell.DeploymentOwner = BattleSide.Attacker;
            else if (cell.LocalQ >= 2) cell.DeploymentOwner = BattleSide.Defender;
        }
        var preview = new EngagementPreview
        {
            IsValid = true, Map = map, RandomSeed = 42, Objective = BattleObjectiveBuilder.BuildObjective(map)
        };
        foreach (var unit in new[] { first, second, sheep })
            (unit.Side == BattleSide.Attacker ? preview.AttackerUnits : preview.DefenderUnits).Add(unit.Snapshot);
        var obj = new GameObject("Battle Simulation Test");
        objects.Add(obj);
        obj.SetActive(false);
        var manager = obj.AddComponent<BattleManager>();
        typeof(BattleManager).GetField("ruleset", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(manager, rules);
        typeof(BattleManager).GetField("pendingPreview", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(manager, preview);
        return (manager, preview);
    }

    private static BattleMap CreateMap(params (int q, int r)[] coordinates)
    {
        var map = new BattleMap();
        foreach (var coordinate in coordinates)
            map.AddCell(new BattleCell
            {
                BattleIndex = map.CellCount, LocalQ = coordinate.q, LocalR = coordinate.r,
                ElevationLevel = 1, IsPassable = true, SupportsLand = true
            });
        foreach (var cell in map.Cells)
        {
            var neighbors = new List<int>();
            foreach (var other in map.Cells)
                if (BattleMap.AxialDistance(cell, other) == 1) neighbors.Add(other.BattleIndex);
            cell.NeighborIndices = neighbors.ToArray();
        }
        return map;
    }

    private static BattleCombatContext Melee(BattleUnitState attacker, BattleUnitState defender, BattleSession session)
        => new BattleCombatContext(attacker, defender, true, false, false, 1, 1, false, false, false, false, 0, 0, null, null, session);

    private BattleUnitState CreateUnit(string asset, BattleSide side, int id, int? health = null)
    {
        var data = AssetDatabase.LoadAssetAtPath<CombatUnitData>($"Assets/Scripts Repo/Units/{asset}.asset");
        Assert.That(data, Is.Not.Null, asset);
        var obj = new GameObject(data.unitName);
        objects.Add(obj);
        obj.SetActive(false);
        var source = obj.AddComponent<CombatUnit>();
        typeof(CombatUnit).GetField("<data>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(source, data);
        if (!health.HasValue)
        {
            typeof(BaseUnit).GetField("_equippedWeapon", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(source, data.defaultWeapon);
            typeof(BaseUnit).GetProperty(nameof(BaseUnit.currentHealth)).SetValue(source, source.MaxHealth);
        }
        var profile = health.HasValue ? null : BattleProfileInference.Resolve(data);
        int move = health.HasValue ? 2 : profile != null ? Mathf.Max(1, profile.tacticalMovePoints) : 3;
        var snapshot = new BattleUnitSnapshot(source, profile, move, profile != null ? Mathf.Max(1, profile.tacticalActionPoints) : 1);
        var state = new BattleUnitState
        {
            UnitId = id, Side = side, Snapshot = snapshot, CellIndex = -1,
            CurrentHealth = health ?? snapshot.StartingHealth, CurrentMovePoints = move, CurrentActionPoints = snapshot.TacticalActionPoints
        };
        foreach (var weapon in snapshot.Weapons)
        {
            state.WeaponAmmo.Add(weapon.ammunition);
            state.WeaponCooldowns.Add(0);
        }
        return state;
    }

    private (BattleSession session, BattleOccupancy occupancy, BattleCommandExecutor executor)
        CreateBattle(params BattleUnitState[] units)
    {
        var map = new BattleMap();
        var occupancy = new BattleOccupancy();
        for (int i = 0; i < units.Length; i++)
        {
            map.AddCell(new BattleCell
            {
                BattleIndex = i, LocalQ = i == 1 ? 1 : 0, LocalR = i == 2 ? 1 : 0,
                ElevationLevel = 1, IsPassable = true, SupportsLand = true,
                NeighborIndices = System.Array.FindAll(new[] { 0, 1, 2 }, cell => cell != i && cell < units.Length)
            });
            Assert.That(occupancy.TryMove(units[i], i, map), Is.True);
        }
        var session = new BattleSession(1, 0, 0, 5, 42, map, new List<BattleUnitState>(units), default, new());
        session.StartSide(BattleSide.Attacker);
        return (session, occupancy, new BattleCommandExecutor(new BattleMovementService(new BattlePathfinder(rules)),
            resolver, new BattleLineOfSight()));
    }

    private static BattleAttackCommand Attack(BattleUnitState attacker, BattleUnitState defender, bool ranged = false)
        => new BattleAttackCommand
        {
            UnitId = attacker.UnitId, TargetUnitId = defender.UnitId, AttackFromCell = attacker.CellIndex,
            WeaponIndex = 0, IsRanged = ranged,
            CommandType = ranged ? BattleCommandType.RangedAttack : BattleCommandType.MeleeAttack
        };
}
