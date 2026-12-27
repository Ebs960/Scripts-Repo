using System.Collections.Generic;
using System.Reflection;
using GameCombat;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>Straight-subtraction damage, minimum damage and armor penetration.</summary>
public sealed class CombatDamageFormulaTests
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

    // ------------------------------------------------------------------ formula

    [TestCase(20, 8, 12)]
    [TestCase(20, 0, 20)]
    [TestCase(10, 10, 1)]
    [TestCase(5, 100, 1)]
    [TestCase(100, 5, 95)]
    public void DamageIsAttackMinusDefenseWithAMinimumOfOne(int attack, int defense, int expected)
    {
        Assert.That(CombatDamageFormula.Calculate(attack, defense), Is.EqualTo(expected));
    }

    [TestCase(4f, 0f, 4)]
    [TestCase(4f, 2f, 6)]
    [TestCase(4f, 4f, 8)]
    [TestCase(4f, 100f, 8)]
    [TestCase(0f, 100f, 8)]
    public void ArmorPenetrationOnlyRemovesBodyArmor(float armor, float penetration, int expected)
    {
        var result = CombatDamageFormula.Calculate(Armored(armor, penetration));

        Assert.That(result.FinalDamage, Is.EqualTo(expected));
        Assert.That(result.ArmorDefenseIgnored, Is.EqualTo(Mathf.Min(armor, penetration)));
        Assert.That(result.RemainingArmorDefense, Is.GreaterThanOrEqualTo(0f));
        Assert.That(result.ShieldDefenseIgnored, Is.Zero, "penetration must not touch the shield");
    }

    [Test]
    public void ArmorPenetrationLeavesTerrainAndOtherDefenseAlone()
    {
        var input = Armored(0f, 100f);
        input.OtherFlatDefense = 3f;
        input.DefenseMultiplier = 1.25f;

        var result = CombatDamageFormula.Calculate(input);

        Assert.That(result.EffectiveDefense, Is.EqualTo((6f + 2f + 3f) * 1.25f).Within(.001f));
        Assert.That(result.FinalDamage, Is.EqualTo(2));
    }

    [Test]
    public void FinalReductionsCannotPushASuccessfulAttackBelowOne()
    {
        var input = Armored(4f, 0f);
        input.FinalDamageMultiplier = 0.01f;

        var result = CombatDamageFormula.Calculate(input);

        Assert.That(result.FinalDamage, Is.EqualTo(1));
        Assert.That(result.MinimumDamageApplied, Is.True);
        Assert.That(result.DefensePenetrated, Is.True, "the attack still beat the defense before the reduction");
    }

    [Test]
    public void FractionalValuesAreOnlyRoundedAtTheEnd()
    {
        var input = CombatDamageInput.Create();
        input.BaseAttack = 10.4f;
        input.InnateDefense = 3.2f;
        input.BodyArmorDefense = 2.5f;
        input.WeaponArmorPenetration = 0.75f;
        input.AmmunitionArmorPenetration = 0.5f;

        var result = CombatDamageFormula.Calculate(input);

        Assert.That(result.RemainingArmorDefense, Is.EqualTo(1.25f).Within(.001f));
        Assert.That(result.RawDamage, Is.EqualTo(5.95f).Within(.001f));
        Assert.That(result.FinalDamage, Is.EqualTo(6));
    }

    [Test]
    public void SwordBeatsMaceUnarmoredAndMaceBeatsSwordAgainstHeavyArmor()
    {
        var sword = LoadEquipment("Bronze/Bronze Sword");
        var mace = LoadEquipment("Bronze/Bronze Mace");
        var armor = LoadEquipment("Bronze/Heavy Bronze Armor");
        Assert.That(armor.isProtectiveArmor, Is.True);

        float Raw(EquipmentData weapon, float armorDefense)
        {
            var input = CombatDamageInput.Create();
            input.BaseAttack = 14f;
            input.WeaponAttack = weapon.meleeAttackBonus;
            input.WeaponArmorPenetration = weapon.armorPenetration;
            input.InnateDefense = 4f;
            input.BodyArmorDefense = armorDefense;
            return CombatDamageFormula.Calculate(input).RawDamage;
        }

        Assert.That(Raw(sword, 0f), Is.GreaterThan(Raw(mace, 0f)));
        Assert.That(Raw(mace, armor.defenseBonus), Is.GreaterThan(Raw(sword, armor.defenseBonus)));
    }

    // ------------------------------------------------------------------ tactical resolver

    [Test]
    public void HeldWeaponBonusIsAppliedExactlyOnce()
    {
        var attacker = CreateUnit(1, BattleSide.Attacker, melee: 10, weapon: Weapon(melee: 4f));
        var defender = CreateUnit(2, BattleSide.Defender, melee: 5);
        var (session, _, executor) = CreateBattle(attacker, defender);

        var preview = executor.PreviewAttack(session, attacker, defender, 0);

        Assert.That(preview.Combat.Input.WeaponAttack, Is.EqualTo(4f));
        Assert.That(preview.PredictedDamage, Is.EqualTo(14));
    }

    [Test]
    public void WeaponAndAmmunitionPenetrationAreEachAppliedOnce()
    {
        var bow = Weapon(ranged: 3f, penetration: 1f, usesProjectiles: true);
        var arrow = Ammunition(ProjectileCategory.Arrow, damage: 2f, penetration: 1.5f);
        var attacker = CreateUnit(1, BattleSide.Attacker, melee: 2, ranged: 10, range: 2f, projectileWeapon: bow, ammunition: arrow);
        var defender = CreateUnit(2, BattleSide.Defender, melee: 5, defense: 3, armor: Armor(4f, 0f));
        var (session, _, executor) = CreateBattle(attacker, defender);

        var combat = executor.PreviewAttack(session, attacker, defender, 0).Combat;

        Assert.That(combat.Input.WeaponArmorPenetration, Is.EqualTo(1f));
        Assert.That(combat.Input.AmmunitionArmorPenetration, Is.EqualTo(1.5f));
        Assert.That(combat.Breakdown.TotalArmorPenetration, Is.EqualTo(2.5f));
        Assert.That(combat.Breakdown.RemainingArmorDefense, Is.EqualTo(1.5f));
        // 10 base + 3 bow + 2 arrow against 3 innate + 1.5 remaining armor.
        Assert.That(combat.Damage, Is.EqualTo(10));
    }

    [Test]
    public void InactiveWeaponsAndIncompatibleAmmunitionAddNothing()
    {
        var sword = Weapon(melee: 4f, penetration: 2f);
        var bow = Weapon(ranged: 3f, penetration: 1f, usesProjectiles: true);
        var bolt = Ammunition(ProjectileCategory.Bolt, damage: 5f, penetration: 5f);
        var attacker = CreateUnit(1, BattleSide.Attacker, melee: 8, ranged: 8, range: 2f, weapon: sword, projectileWeapon: bow, ammunition: bolt);
        var defender = CreateUnit(2, BattleSide.Defender, melee: 5, armor: Armor(6f, 0f));
        var (session, _, executor) = CreateBattle(attacker, defender);

        var melee = executor.PreviewAttack(session, attacker, defender, WeaponIndex(attacker, false)).Combat;
        var ranged = executor.PreviewAttack(session, attacker, defender, WeaponIndex(attacker, true)).Combat;

        Assert.That(melee.Breakdown.TotalArmorPenetration, Is.EqualTo(2f));
        Assert.That(melee.Breakdown.EffectiveAttack, Is.EqualTo(12f).Within(.001f));
        Assert.That(ranged.Breakdown.TotalArmorPenetration, Is.EqualTo(1f));
        Assert.That(ranged.Input.AmmunitionDamage, Is.Zero);
        Assert.That(ranged.Breakdown.EffectiveAttack, Is.EqualTo(11f).Within(.001f));
    }

    [Test]
    public void ArmorPenetrationDoesNotRemoveArmorHealth()
    {
        var attacker = CreateUnit(1, BattleSide.Attacker, melee: 20, weapon: Weapon(melee: 0f, penetration: 100f));
        var defender = CreateUnit(2, BattleSide.Defender, melee: 5, defense: 2, health: 40, armor: Armor(6f, 10f));
        var (session, occupancy, executor) = CreateBattle(attacker, defender);
        Assert.That(defender.Snapshot.MaximumHealth, Is.EqualTo(50));

        Assert.That(executor.Execute(session, occupancy, Attack(attacker, defender, 0, false), out var reason), Is.True, reason);

        Assert.That(defender.Snapshot.MaximumHealth, Is.EqualTo(50));
        Assert.That(defender.CurrentHealth, Is.EqualTo(50 - 18));
    }

    [Test]
    public void MaximumHealthAloneDoesNotChangeIncomingDamage()
    {
        var attacker = CreateUnit(1, BattleSide.Attacker, melee: 20);
        var small = CreateUnit(2, BattleSide.Defender, melee: 5, defense: 6, health: 50);
        var large = CreateUnit(3, BattleSide.Defender, melee: 5, defense: 6, health: 500);
        var (session, _, executor) = CreateBattle(attacker, small, large);

        Assert.That(executor.PreviewAttack(session, attacker, small, 0).PredictedDamage, Is.EqualTo(14));
        Assert.That(executor.PreviewAttack(session, attacker, large, 0).PredictedDamage, Is.EqualTo(14));
    }

    [Test]
    public void RangedDamageReductionStillLeavesOneDamage()
    {
        var attacker = CreateUnit(1, BattleSide.Attacker, melee: 2, ranged: 12, range: 2f);
        var defender = CreateUnit(2, BattleSide.Defender, melee: 5, defense: 4);
        defender.Snapshot.UnitData.incomingRangedDamageMultiplier = 0.01f;
        var (session, _, executor) = CreateBattle(attacker, defender);

        var combat = executor.PreviewAttack(session, attacker, defender, 0).Combat;

        Assert.That(combat.Damage, Is.EqualTo(1));
        Assert.That(combat.Breakdown.MinimumDamageApplied, Is.True);
    }

    [Test]
    public void RejectedAttacksDealNoDamage()
    {
        var attacker = CreateUnit(1, BattleSide.Attacker, melee: 20);
        var ally = CreateUnit(2, BattleSide.Attacker, melee: 5);
        var enemy = CreateUnit(3, BattleSide.Defender, melee: 5);
        var (session, occupancy, executor) = CreateBattle(attacker, ally, enemy);

        Assert.That(executor.Execute(session, occupancy, Attack(attacker, ally, 0, false), out _), Is.False, "illegal target");
        attacker.WeaponAmmo[0] = 0;
        Assert.That(executor.Execute(session, occupancy, Attack(attacker, enemy, 0, false), out _), Is.False, "no ammunition");
        attacker.WeaponAmmo[0] = -1;
        var stale = Attack(attacker, enemy, 0, false);
        stale.AttackFromCell = 99;
        Assert.That(executor.Execute(session, occupancy, stale, out _), Is.False, "cancelled order");

        Assert.That(ally.CurrentHealth, Is.EqualTo(ally.Snapshot.StartingHealth));
        Assert.That(enemy.CurrentHealth, Is.EqualTo(enemy.Snapshot.StartingHealth));
        Assert.That(executor.PreviewAttack(session, attacker, ally, 0).PredictedDamage, Is.Zero);
    }

    [Test]
    public void PreviewEstimateAndExecutedAttackAgree()
    {
        var attacker = CreateUnit(1, BattleSide.Attacker, melee: 17, weapon: Weapon(melee: 3f, penetration: 2f));
        var defender = CreateUnit(2, BattleSide.Defender, melee: 4, defense: 5, health: 80,
            armor: Armor(4f, 6f), shield: Shield(2f));
        var (session, occupancy, executor) = CreateBattle(attacker, defender);

        var preview = executor.PreviewAttack(session, attacker, defender, 0);
        var context = new BattleCombatContext(attacker, defender, true, false, false, 1, 1, false, false, false, false, 0, 7,
            attacker.Snapshot.Weapons[0], null, session);
        int estimate = resolver.Estimate(context).Damage;
        int resolved = resolver.Resolve(context, new BattleDeterministicRandom(123)).Damage;
        int before = defender.CurrentHealth;
        Assert.That(executor.Execute(session, occupancy, Attack(attacker, defender, 0, false), out var reason), Is.True, reason);

        // 17 + 3 against 5 innate + (4 - 2) armor + 2 shield.
        Assert.That(preview.PredictedDamage, Is.EqualTo(11));
        Assert.That(estimate, Is.EqualTo(11));
        Assert.That(resolved, Is.EqualTo(11));
        Assert.That(before - defender.CurrentHealth, Is.EqualTo(11));
    }

    [Test]
    public void EachGenuineAttackGetsItsOwnMinimumDamage()
    {
        var attacker = CreateUnit(1, BattleSide.Attacker, melee: 5, health: 500, followUp: 0.65f);
        var defender = CreateUnit(2, BattleSide.Defender, melee: 1, defense: 100, health: 50);
        var (session, occupancy, executor) = CreateBattle(attacker, defender);

        Assert.That(executor.Execute(session, occupancy, Attack(attacker, defender, 0, false), out var reason), Is.True, reason);
        Assert.That(defender.CurrentHealth, Is.EqualTo(49));
        Assert.That(executor.Execute(session, occupancy, Attack(attacker, defender, 0, false), out reason), Is.True, reason);
        Assert.That(defender.CurrentHealth, Is.EqualTo(48));
        Assert.That(executor.Execute(session, occupancy, Attack(attacker, defender, 0, false), out _), Is.False);
    }

    [Test]
    public void AStationaryVolleyIsOneAttackWithOneMinimum()
    {
        var attacker = CreateUnit(1, BattleSide.Attacker, melee: 1, ranged: 5, range: 2f, volley: 1.3f);
        var defender = CreateUnit(2, BattleSide.Defender, melee: 1, defense: 100, health: 50);
        var (session, occupancy, executor) = CreateBattle(attacker, defender);

        Assert.That(executor.Execute(session, occupancy, Attack(attacker, defender, 0, true), out var reason), Is.True, reason);

        Assert.That(defender.CurrentHealth, Is.EqualTo(49));
    }

    // ------------------------------------------------------------------ helpers

    private static CombatDamageInput Armored(float armor, float penetration)
    {
        var input = CombatDamageInput.Create();
        input.BaseAttack = 16f;
        input.InnateDefense = 6f;
        input.BodyArmorDefense = armor;
        input.ShieldDefense = 2f;
        input.WeaponArmorPenetration = penetration;
        return input;
    }

    private static EquipmentData LoadEquipment(string asset)
    {
        var item = AssetDatabase.LoadAssetAtPath<EquipmentData>($"Assets/Scripts Repo/Units/Equipment/{asset}.asset");
        Assert.That(item, Is.Not.Null, asset);
        return item;
    }

    private T Create<T>() where T : ScriptableObject
    {
        var asset = ScriptableObject.CreateInstance<T>();
        objects.Add(asset);
        return asset;
    }

    private EquipmentData Weapon(float melee = 0f, float ranged = 0f, float penetration = 0f, bool usesProjectiles = false)
    {
        var item = Create<EquipmentData>();
        item.equipmentType = EquipmentType.Weapon;
        item.meleeAttackBonus = melee;
        item.rangedAttackBonus = ranged;
        item.armorPenetration = penetration;
        item.usesProjectiles = usesProjectiles;
        item.projectileCategory = ProjectileCategory.Arrow;
        return item;
    }

    // ------------------------------------------------------------------ attack orders

    // Attacker at cell 0 of a straight line, able to move two cells.
    [TestCase(false, 1, -1)]
    [TestCase(false, 3, 2)]
    [TestCase(true, 2, -1)]
    [TestCase(true, 3, 1)]
    public void AttackOrderClosesOnlyAsFarAsTheWeaponNeeds(bool ranged, int enemyCell, int expectedApproach)
    {
        var (planned, plan, reason) = PlanAttack(ranged, enemyCell);

        Assert.That(planned, Is.True, reason);
        Assert.That(plan.ApproachCell, Is.EqualTo(expectedApproach));
    }

    [TestCase(false, 4)]
    [TestCase(true, 5)]
    public void AttackOrderIsRefusedWhenNoPositionIsWithinReach(bool ranged, int enemyCell)
    {
        var (planned, _, reason) = PlanAttack(ranged, enemyCell);

        Assert.That(planned, Is.False);
        Assert.That(reason, Is.Not.Empty);
    }

    private (bool planned, BattleAttackPlan plan, string reason) PlanAttack(bool ranged, int enemyCell)
    {
        var attacker = ranged
            ? CreateUnit(1, BattleSide.Attacker, melee: 0, ranged: 10, range: 2f)
            : CreateUnit(1, BattleSide.Attacker, melee: 10, weapon: Weapon(melee: 4f));
        var enemy = CreateUnit(2, BattleSide.Defender, melee: 5);
        var map = new BattleMap();
        const int cells = 6;
        for (int i = 0; i < cells; i++)
            map.AddCell(new BattleCell
            {
                BattleIndex = i, LocalQ = i, LocalR = 0, ElevationLevel = 1, IsPassable = true, SupportsLand = true,
                NeighborIndices = i == 0 ? new[] { 1 } : i == cells - 1 ? new[] { i - 1 } : new[] { i - 1, i + 1 }
            });
        var occupancy = new BattleOccupancy();
        Assert.That(occupancy.TryMove(attacker, 0, map), Is.True);
        Assert.That(occupancy.TryMove(enemy, enemyCell, map), Is.True);
        var session = new BattleSession(1, 0, 0, 5, 42, map, new List<BattleUnitState> { attacker, enemy }, default, new());
        session.StartSide(BattleSide.Attacker);
        attacker.CurrentMovePoints = 2;
        var movement = new BattleMovementService(new BattlePathfinder(rules));
        var lineOfSight = new BattleLineOfSight();
        bool planned = BattleAttackPlanner.TryPlan(session, attacker, enemy, new BattleCommandExecutor(movement, resolver, lineOfSight),
            movement, occupancy, lineOfSight, -1, null, true, out var plan, out string reason);
        return (planned, plan, reason);
    }

    private EquipmentData Armor(float defense, float health)
    {
        var item = Create<EquipmentData>();
        item.equipmentType = EquipmentType.Body;
        item.isProtectiveArmor = true;
        item.defenseBonus = defense;
        item.healthBonus = health;
        return item;
    }

    private EquipmentData Shield(float defense)
    {
        var item = Create<EquipmentData>();
        item.equipmentType = EquipmentType.Shield;
        item.defenseBonus = defense;
        return item;
    }

    private ProjectileData Ammunition(ProjectileCategory category, float damage, float penetration)
    {
        var round = Create<ProjectileData>();
        round.category = category;
        round.damage = damage;
        round.armorPenetration = penetration;
        return round;
    }

    private BattleUnitState CreateUnit(int id, BattleSide side, int melee, int ranged = 0, int defense = 0, int health = 100,
        float range = 1f, EquipmentData weapon = null, EquipmentData projectileWeapon = null, EquipmentData shield = null,
        EquipmentData armor = null, ProjectileData ammunition = null, float followUp = 0f, float volley = 1f)
    {
        var data = Create<CombatUnitData>();
        data.unitName = "Unit " + id;
        data.unitType = CombatCategory.Swordsman;
        data.baseMeleeAttack = melee;
        data.baseRangedAttack = ranged;
        data.baseDefense = defense;
        data.baseHealth = health;
        data.baseRange = range;
        data.followUpMeleeDamageMultiplier = followUp;
        data.attackPointsPerTurn = followUp > 0f ? 2 : 1;
        data.stationaryVolleyDamageMultiplier = volley;

        var obj = new GameObject(data.unitName);
        objects.Add(obj);
        obj.SetActive(false);
        var source = obj.AddComponent<CombatUnit>();
        typeof(CombatUnit).GetField("<data>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(source, data);
        // Fields are set directly so the test does not build equipment visuals.
        SetField(source, "_equippedWeapon", weapon);
        SetField(source, "_equippedProjectileWeapon", projectileWeapon);
        SetField(source, "_equippedShield", shield);
        SetField(source, "_equippedArmor", armor);
        SetField(source, "_activeProjectile", ammunition);

        var snapshot = new BattleUnitSnapshot(source, null, 2, 1);
        var state = new BattleUnitState
        {
            UnitId = id, Side = side, Snapshot = snapshot, CellIndex = -1,
            CurrentHealth = snapshot.MaximumHealth, CurrentMovePoints = 2, CurrentActionPoints = snapshot.TacticalActionPoints
        };
        for (int i = 0; i < snapshot.Weapons.Count; i++)
        {
            state.WeaponAmmo.Add(-1);
            state.WeaponCooldowns.Add(0);
        }
        return state;
    }

    private static void SetField(BaseUnit unit, string name, object value)
        => typeof(BaseUnit).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(unit, value);

    private static int WeaponIndex(BattleUnitState unit, bool ranged)
        => unit.Snapshot.Weapons.FindIndex(w => w.usesRangedAttack == ranged);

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

    private static BattleAttackCommand Attack(BattleUnitState attacker, BattleUnitState defender, int weaponIndex, bool ranged)
        => new BattleAttackCommand
        {
            UnitId = attacker.UnitId, TargetUnitId = defender.UnitId, AttackFromCell = attacker.CellIndex,
            WeaponIndex = weaponIndex, IsRanged = ranged,
            CommandType = ranged ? BattleCommandType.RangedAttack : BattleCommandType.MeleeAttack
        };
}
