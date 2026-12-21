using System;
using UnityEngine;

/// <summary>
/// Data-driven conditional abilities used by unique units. Percentages are fractions (0.25 = +25%)
/// and add together before being applied as one attack or defense multiplier.
/// Evaluated by BattleUniqueAbilityRules (tactical) and BiomeHelper/BaseUnit (campaign).
/// </summary>
[Serializable]
public class UniqueUnitAbilityProfile
{
    [Header("Identity")]
    [Tooltip("Marks this unit as a war elephant for anti-elephant abilities.")]
    public bool isElephant;

    [Header("Attack Bonuses")]
    [Tooltip("Bonus on the first melee attack this unit initiates in each battle.")]
    public float firstInitiatedMeleeAttackBonus;
    [Tooltip("Bonus when attacking from a forest or jungle cell.")]
    public float attackFromForestBonus;
    [Tooltip("Bonus when the target stands in forest or jungle.")]
    public float attackVsForestTargetBonus;
    [Tooltip("Bonus against mounted units (light, heavy and ranged cavalry, dragoons, elephants).")]
    public float attackVsMountedBonus;
    [Tooltip("Bonus against war elephants.")]
    public float attackVsElephantBonus;
    [Tooltip("Bonus against wild animals.")]
    public float attackVsAnimalBonus;
    [Tooltip("Bonus against infantry that is not spear infantry.")]
    public float attackVsNonSpearInfantryBonus;
    [Tooltip("Bonus against enemies that are retreating.")]
    public float attackVsRetreatingBonus;
    [Tooltip("Bonus when attacking a target on lower ground.")]
    public float downhillAttackBonus;
    [Tooltip("Bonus when attacking from farmland.")]
    public float attackFromFarmlandBonus;
    [Tooltip("Ranged attack bonus against infantry.")]
    public float rangedAttackVsInfantryBonus;
    [Tooltip("Ranged attack bonus against targets on lower ground.")]
    public float rangedAttackVsLowerTargetBonus;
    [Tooltip("Ranged attack bonus while adjacent to an allied archer. Triggers once regardless of ally count.")]
    public float rangedAttackBesideAlliedArcherBonus;
    [Tooltip("Fraction of the target's total defense ignored.")]
    [Range(0f, 1f)] public float ignoredTargetDefensePercent;
    [Tooltip("Fraction of the defense granted by the target's shield that is ignored.")]
    [Range(0f, 1f)] public float ignoredShieldDefensePercent;
    [Tooltip("Below this health fraction the low-health penalty applies and the unit cannot gain a charge bonus. 0 disables.")]
    [Range(0f, 1f)] public float lowHealthThreshold;
    [Tooltip("Attack penalty applied below the low-health threshold.")]
    public float lowHealthAttackPenalty;

    [Header("Defense Bonuses")]
    [Tooltip("Defense bonus while adjacent to an allied spear or anti-cavalry unit. Triggers once regardless of ally count.")]
    public float shieldWallDefenseBonus;
    [Tooltip("Defense bonus while standing on a hill or higher.")]
    public float hillDefenseBonus;
    [Tooltip("Defense bonus while the battle is within two campaign tiles of a friendly city.")]
    public float nearFriendlyCityDefenseBonus;
    [Tooltip("Cap for hill + friendly-city defense bonuses combined. 0 = uncapped.")]
    public float terrainDefenseBonusCap;
    [Tooltip("Defense bonus while standing on open grassland or savanna.")]
    public float openGroundDefenseBonus;
    [Tooltip("Defense bonus against attackers standing in a river.")]
    public float defenseVsRiverAttackerBonus;
    [Tooltip("Mounted attackers gain no charge bonus against this unit while it is in Defense Mode.")]
    public bool negatesMountedChargeWhenDefending;
    [Tooltip("Damage multiplier applied when this unit is hit by a flanking attack.")]
    public float incomingFlankingDamageMultiplier = 1f;
    [Tooltip("Adjacent allied heavy infantry take this much less ranged damage. Does not stack between sources.")]
    [Range(0f, 1f)] public float adjacentHeavyInfantryRangedDamageReduction;

    [Header("Range, Movement and Actions")]
    [Tooltip("Extra range for ranged attacks made without moving first this turn.")]
    public int stationaryRangeBonus;
    [Tooltip("Extra range against targets on lower ground.")]
    public int rangeBonusVsLowerTarget;
    [Tooltip("A full turn without moving or firing grants +1 range on the next shot. Moving cancels it.")]
    public bool aimedReadinessRangeBonus;
    [Tooltip("May spend remaining movement after a ranged attack.")]
    public bool canMoveAfterRangedAttack;
    [Tooltip("Once per turn, a kill restores 1 movement (capped at normal movement). Grants no extra attack.")]
    public bool breakthroughOnKill;
    [Tooltip("Hidden while in forest until an enemy is adjacent, it is detected, or it attacks. Stays revealed until its next turn.")]
    public bool forestConcealment;
    [Tooltip("A successful ranged hit removes 1 movement from the target on its next turn. Does not stack.")]
    public bool rangedHitSlowsTarget;
    [Tooltip("Turns between Sprint uses (+1 movement this turn). 0 = no sprint.")]
    public int sprintCooldownTurns;

    [Header("Campaign Movement")]
    [Tooltip("Swamp/marsh tiles cost normal movement on the campaign map.")]
    public bool ignoresSwampMovementCost;
    [Tooltip("Tropical/jungle tiles cost normal movement on the campaign map.")]
    public bool ignoresJungleMovementCost;
    [Tooltip("Takes no desert attrition damage on the campaign map.")]
    public bool immuneToDesertAttrition;
}
