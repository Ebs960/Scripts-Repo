public readonly struct BattleCombatContext
{
    public readonly BattleUnitState Attacker;
    public readonly BattleUnitState Defender;

    public readonly bool IsMelee;
    public readonly bool IsRanged;
    public readonly bool IsCounterAttack;

    public readonly int AttackerElevation;
    public readonly int DefenderElevation;

    public readonly bool DefenderHasSoftCover;
    public readonly bool DefenderHasHardCover;
    public readonly bool DefenderIsDefending;
    public readonly bool DefenderIsExposed;

    public readonly int FlankingCount;
    public readonly int RandomSeed;
    public readonly TacticalWeaponProfile Weapon;
    public readonly BattleAttackProfile AttackProfile;
    /// <summary>Optional battle session used by map-aware unique abilities (adjacency, terrain). Null disables them.</summary>
    public readonly BattleSession Session;

    public BattleCombatContext(
        BattleUnitState attacker,
        BattleUnitState defender,
        bool isMelee,
        bool isRanged,
        bool isCounterAttack,
        int attackerElevation,
        int defenderElevation,
        bool defenderHasSoftCover,
        bool defenderHasHardCover,
        bool defenderIsDefending,
        bool defenderIsExposed,
        int flankingCount,
        int randomSeed,
        TacticalWeaponProfile weapon = null,
        BattleAttackProfile attackProfile = null,
        BattleSession session = null)
    {
        Attacker = attacker;
        Defender = defender;
        IsMelee = isMelee;
        IsRanged = isRanged;
        IsCounterAttack = isCounterAttack;
        AttackerElevation = attackerElevation;
        DefenderElevation = defenderElevation;
        DefenderHasSoftCover = defenderHasSoftCover;
        DefenderHasHardCover = defenderHasHardCover;
        DefenderIsDefending = defenderIsDefending;
        DefenderIsExposed = defenderIsExposed;
        FlankingCount = flankingCount;
        RandomSeed = randomSeed;
        Weapon = weapon;
        AttackProfile = attackProfile;
        Session = session;
    }
}

public readonly struct BattleCombatResult
{
    public readonly int Damage;
    public readonly bool DefenderDied;
    public readonly float EffectiveAttack;
    public readonly float EffectiveDefense;
    /// <summary>The exact inputs and intermediate values that produced <see cref="Damage"/>.</summary>
    public readonly CombatDamageInput Input;
    public readonly CombatDamageBreakdown Breakdown;

    public BattleCombatResult(bool defenderDied, in CombatDamageInput input, in CombatDamageBreakdown breakdown)
    {
        Damage = breakdown.FinalDamage;
        DefenderDied = defenderDied;
        EffectiveAttack = breakdown.EffectiveAttack;
        EffectiveDefense = breakdown.EffectiveDefense;
        Input = input;
        Breakdown = breakdown;
    }
}
