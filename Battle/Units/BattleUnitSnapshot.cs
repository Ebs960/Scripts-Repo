using System.Collections.Generic;
using UnityEngine;

public sealed class BattleUnitSnapshot
{
    public readonly int CampaignRuntimeId;
    public readonly CombatUnit SourceUnit;
    public readonly CombatUnitData UnitData;
    public readonly Civilization Owner;
    public readonly string FormationId;

    public readonly int StartingCampaignTile;
    public readonly TileLayer StartingLayer;
    public readonly int StartingStackSlot;

    public readonly int StartingHealth;
    public readonly int MaximumHealth;

    public readonly int MeleeAttack;
    public readonly int RangedAttack;
    public readonly int Defense;
    public readonly float Range;

    /// <summary>Attack without held weapons; the resolver adds the weapon that makes each attack.</summary>
    public readonly UnitAttackBreakdown MeleeAttackBreakdown;
    public readonly UnitAttackBreakdown RangedAttackBreakdown;
    public readonly UnitDefenseBreakdown DefenseBreakdown;
    /// <summary>Ammunition loaded for each entry of <see cref="Weapons"/>; null when the weapon fires none.</summary>
    public readonly List<GameCombat.ProjectileData> WeaponAmmunition = new();

    public readonly int TacticalMovePoints;
    public readonly int TacticalActionPoints;

    public readonly TacticalUnitProfile TacticalProfile;
    public readonly BattleDomain Domain;
    public readonly int TacticalFigureCount;
    /// <summary>The authoritative campaign manpower represented by this unit.</summary>
    public int SoldierCount => TacticalFigureCount;
    public readonly FormationType TacticalFormationType;
    public readonly float TacticalFormationSpacing;
    public readonly SoldierVariant[] TacticalSoldierVariants;
    public readonly List<TacticalWeaponProfile> Weapons = new();
    public readonly List<GameCombat.ProjectileData> WeaponProjectiles = new();
    public readonly BattleAttackProfile SpecialAttackProfile;
    public readonly EquipmentData VisualWeapon, VisualProjectileWeapon, VisualShield, VisualMisc;
    public readonly GameObject VisualArmorModelPrefab;
    public readonly List<UnitAnimationProfile> WeaponAnimations = new();
    public readonly UnitAnimationProfile DefaultAnimation;

    public readonly int Experience;
    public readonly int Level;

    public BattleUnitSnapshot(
        CombatUnit source,
        TacticalUnitProfile tacticalProfile,
        int tacticalMovePoints,
        int tacticalActionPoints)
    {
        SourceUnit = source;
        UnitData = source != null ? source.data : null;
        Owner = source != null ? source.owner : null;

        CampaignRuntimeId = source != null && source.gameObject != null ? source.gameObject.GetRuntimeId() : 0;
        FormationId = source != null ? source.EnsureMilitaryFormationIdentity() : string.Empty;

        StartingCampaignTile = source != null ? source.currentTileIndex : -1;
        StartingLayer = source != null ? source.currentLayer : TileLayer.Surface;
        StartingStackSlot = source != null ? source.stackSlot : -1;

        StartingHealth = source != null ? source.currentHealth : 0;
        MaximumHealth = source != null ? source.MaxHealth : 1;

        MeleeAttack = source != null ? source.CurrentMeleeAttack : 0;
        RangedAttack = source != null ? source.CurrentRangedAttack : 0;
        Defense = source != null ? source.CurrentDefense : 0;
        Range = source != null ? source.CurrentRange : 1f;
        MeleeAttackBreakdown = source != null ? source.GetAttackBreakdown(false) : UnitAttackBreakdown.Empty;
        RangedAttackBreakdown = source != null ? source.GetAttackBreakdown(true) : UnitAttackBreakdown.Empty;
        DefenseBreakdown = source != null ? source.GetDefenseBreakdown() : UnitDefenseBreakdown.Empty;

        TacticalProfile = tacticalProfile;
        Domain = BattleDomainResolver.Resolve(source);
        TacticalFigureCount = UnitData != null ? CampaignTroops.FiguresInBattle(UnitData, UnitData.GetSoldierCount(Owner)) : 1;
        TacticalFormationType = UnitData != null ? UnitData.GetFormationType(Owner) : FormationType.Square;
        TacticalFormationSpacing = UnitData != null ? UnitData.GetFormationSpacing(Owner) : 0.5f;
        TacticalSoldierVariants = UnitData != null ? UnitData.GetSoldierVariants(Owner) : null;
        TacticalMovePoints = tacticalMovePoints;
        SpecialAttackProfile = source?.data != null ? source.data.defaultSpecialAttackProfile : null;
        TacticalActionPoints = UnitData != null && UnitData.followUpMeleeDamageMultiplier > 0f
            ? UnityEngine.Mathf.Clamp(UnitData.attackPointsPerTurn, 1, 2)
            : tacticalActionPoints;

        VisualWeapon = source != null ? source.Weapon : null;
        VisualProjectileWeapon = source != null ? source.ProjectileWeapon : null;
        VisualShield = source != null ? source.Shield : null;
        VisualMisc = source != null ? source.Miscellaneous : null;
        if (source != null && source.Armor != null &&
            source.Armor.TryGetArmorModelVisual(source, source.owner, out var armorModelPrefab))
            VisualArmorModelPrefab = armorModelPrefab;
        DefaultAnimation = source != null ? source.ResolveWeaponAnimation(VisualProjectileWeapon ?? VisualWeapon) : null;
        AddWeaponProfiles(source, tacticalProfile);
        foreach (var weapon in Weapons)
            WeaponAnimations.Add(source != null ? source.ResolveWeaponAnimation(weapon.equipment) : null);
        SnapshotProjectileVisuals(source);
        SnapshotAmmunition(source);

        Experience = source != null ? source.experience : 0;
        Level = source != null ? source.level : 1;
        NearFriendlyCity = IsNearFriendlyCity(source, 2);
    }

    /// <summary>True when the unit's campaign tile is within <paramref name="maxDistance"/> tiles of an owned city.</summary>
    public readonly bool NearFriendlyCity;

    private static bool IsNearFriendlyCity(CombatUnit source, int maxDistance)
    {
        if (source == null || source.owner == null || source.owner.cities == null || source.currentTileIndex < 0)
            return false;
        var tiles = TileSystem.GetForPlanet(source.planetIndex) ?? TileSystem.Instance;
        if (tiles == null) return false;
        var nearby = new HashSet<int>(tiles.GetTilesWithinSteps(source.currentTileIndex, maxDistance) ?? new List<int>()) { source.currentTileIndex };
        foreach (var city in source.owner.cities)
        {
            if (city == null || city.centerTileIndex < 0) continue;
            if (city.planetIndex >= 0 && source.planetIndex >= 0 && city.planetIndex != source.planetIndex) continue;
            if (nearby.Contains(city.centerTileIndex))
                return true;
        }
        return false;
    }

    private void SnapshotProjectileVisuals(CombatUnit source)
    {
        for(int i=0;i<Weapons.Count;i++)
        {
            var equipment=Weapons[i]?.equipment;var projectile=equipment?.projectileData;
            if(projectile==null&&source?.ActiveProjectile!=null&&(equipment==null||!equipment.usesProjectiles||equipment.projectileCategory==source.ActiveProjectile.category))projectile=source.ActiveProjectile;
            WeaponProjectiles.Add(projectile);
        }
    }

    // Only weapons that consume ammunition gain its damage and penetration. A thrown weapon whose
    // projectile is purely visual keeps its penetration on the weapon so it is never counted twice.
    private void SnapshotAmmunition(CombatUnit source)
    {
        for (int i = 0; i < Weapons.Count; i++)
        {
            var equipment = Weapons[i]?.equipment;
            GameCombat.ProjectileData ammunition = null;
            if (equipment != null && Weapons[i].usesRangedAttack && equipment.usesProjectiles)
            {
                var active = source != null ? source.ActiveProjectile : null;
                ammunition = equipment.AcceptsAmmunition(active) ? active
                    : equipment.AcceptsAmmunition(equipment.projectileData) ? equipment.projectileData : null;
            }
            WeaponAmmunition.Add(ammunition);
        }
    }

    public GameCombat.ProjectileData GetAmmunition(TacticalWeaponProfile weapon)
    {
        int index = weapon != null ? Weapons.IndexOf(weapon) : -1;
        return index >= 0 && index < WeaponAmmunition.Count ? WeaponAmmunition[index] : null;
    }

    /// <summary>The weapon a special attack of the given mode is delivered with.</summary>
    public TacticalWeaponProfile FindWeapon(bool ranged)
    {
        for (int i = 0; i < Weapons.Count; i++)
            if (Weapons[i] != null && Weapons[i].usesRangedAttack == ranged) return Weapons[i];
        return null;
    }

    private void AddWeaponProfiles(CombatUnit source, TacticalUnitProfile profile)
    {
        if (profile?.weapons != null)
        {
            for (int i = 0; i < profile.weapons.Length; i++)
                if (profile.weapons[i] != null)
                    Weapons.Add(profile.weapons[i].CopyForBattle());
        }

        if (Weapons.Count > 0 || source == null)
            return;

        BattleDomainMask fallbackTargets = profile != null ? profile.targetDomains : BattleDomainResolver.ToMask(Domain);
        if (source.Weapon != null)
        {
            Weapons.Add(new TacticalWeaponProfile
            {
                equipment = source.Weapon,
                targetDomains = InferTargetDomains(source.Weapon, fallbackTargets),
                maximumRange = 1,
                usesRangedAttack = false,
            });
        }
        if (source.ProjectileWeapon != null)
        {
            Weapons.Add(new TacticalWeaponProfile
            {
                equipment = source.ProjectileWeapon,
                targetDomains = InferTargetDomains(source.ProjectileWeapon, fallbackTargets),
                minimumRange = profile != null ? profile.minimumRange : 0,
                // A spear that is thrown reaches at least one cell farther than a thrust.
                maximumRange = UnityEngine.Mathf.Max(source.ProjectileWeapon.usesProjectiles ? 1 : 2, UnityEngine.Mathf.FloorToInt(Range)),
                usesRangedAttack = true,
            });
        }
        if (Weapons.Count == 0)
        {
            Weapons.Add(new TacticalWeaponProfile
            {
                targetDomains = fallbackTargets,
                maximumRange = UnityEngine.Mathf.Max(1, UnityEngine.Mathf.FloorToInt(Range)),
                usesRangedAttack = Range > 1f,
            });
        }
    }

    private static BattleDomainMask InferTargetDomains(EquipmentData equipment, BattleDomainMask fallback)
    {
        if (equipment == null)
            return fallback;

        BattleDomainMask mask = BattleDomainMask.None;
        if (equipment.groundAttackBonus != 0f || equipment.attackBonus != 0f || equipment.meleeAttackBonus != 0f || equipment.rangedAttackBonus != 0f)
            mask |= BattleDomainMask.Land | BattleDomainMask.NavalSurface;
        if (equipment.underwaterAttackBonus != 0f) mask |= BattleDomainMask.Underwater;
        if (equipment.airAttackBonus != 0f) mask |= BattleDomainMask.Air;
        if (equipment.spaceAttackBonus != 0f) mask |= BattleDomainMask.Orbit | BattleDomainMask.Space;
        return mask == BattleDomainMask.None ? fallback : mask;
    }
}
