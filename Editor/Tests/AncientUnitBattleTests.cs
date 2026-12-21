using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

public sealed class AncientUnitBattleTests
{
    private readonly List<Object> objects = new();
    private BattleRuleset rules;
    private BattleCombatResolver resolver;

    [SetUp]
    public void SetUp()
    {
        rules = ScriptableObject.CreateInstance<BattleRuleset>();
        objects.Add(rules);
        resolver = new BattleCombatResolver(rules);
    }

    [TearDown]
    public void TearDown()
    {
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

    private static BattleCombatContext Melee(BattleUnitState attacker, BattleUnitState defender, BattleSession session)
        => new BattleCombatContext(attacker, defender, true, false, false, 1, 1, false, false, false, false, 0, 0, null, null, session);

    private BattleUnitState CreateUnit(string asset, BattleSide side, int id, int health)
    {
        var data = AssetDatabase.LoadAssetAtPath<CombatUnitData>($"Assets/Scripts Repo/Units/{asset}.asset");
        Assert.That(data, Is.Not.Null, asset);
        var obj = new GameObject(data.unitName);
        objects.Add(obj);
        obj.SetActive(false);
        var source = obj.AddComponent<CombatUnit>();
        typeof(CombatUnit).GetField("<data>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(source, data);
        var snapshot = new BattleUnitSnapshot(source, null, 2, 1);
        var state = new BattleUnitState
        {
            UnitId = id, Side = side, Snapshot = snapshot, CellIndex = -1,
            CurrentHealth = health, CurrentMovePoints = 2, CurrentActionPoints = snapshot.TacticalActionPoints
        };
        state.WeaponAmmo.Add(-1);
        state.WeaponCooldowns.Add(0);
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
