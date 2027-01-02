using System;
using System.Collections.Generic;
using UnityEngine;
using GameCombat;

/// <summary>What somebody is hit by, as far as the ear can tell.</summary>
public enum UnitImpactSound { None, Blunt, Blade, Claws, Arrow, SlingStone, CatapultStone, Cannonball, Bullet, Shell, Missile, Torpedo, Laser, Plasma, Railgun, DarkEnergy, EnergyBlade }

/// <summary>The blow that lands: from clubs and claws to shells, missiles and beams.</summary>
public sealed partial class UnitSounds
{
    private struct Blow { public AudioClip clip; public float at, loudness, side, pitch; }

    private const int MostBlows = 24; // heard at once
    private readonly List<Blow> blows = new List<Blow>();
    private readonly List<AudioSource> landing = new List<AudioSource>();

    // ---------------------------------------------------------------- who hits with what

    public static UnitImpactSound ImpactOf(CombatUnitData data, EquipmentData weapon, ProjectileData projectile, bool ranged)
    {
        string name = data == null ? string.Empty : string.IsNullOrEmpty(data.unitName) ? data.name : data.unitName;
        if (data != null && data.unitType == CombatCategory.Animal)
            return Has(name, "bear", "tiger", "sabretooth", "wolf", "lion", "leopard", "jaguar", "panther", "hyena", "crocodile") ? UnitImpactSound.Claws : UnitImpactSound.Blunt;
        // Whoever carries a gun and nothing else shoots at his neighbor too.
        return ranged || weapon == null && Shoots(data) ? Shot(data, name, weapon, projectile) : Strike(data, name, weapon);
    }

    /// <summary>Whether it shoots with this although the enemy stands right beside it.</summary>
    internal static bool Fires(BattleUnitSnapshot unit, int weaponIndex) => unit != null && Shoots(unit.UnitData) && unit.UnitData.unitType != CombatCategory.Animal &&
        (weaponIndex >= 0 && weaponIndex < unit.Weapons.Count ? unit.Weapons[weaponIndex].equipment : unit.VisualWeapon) == null;

    /// <summary>Whether metal rings when it is hit.</summary>
    internal static bool Rings(BattleUnitSnapshot unit) => unit != null && IsArmored(unit.UnitData, unit.SourceUnit != null ? unit.SourceUnit.equippedArmor : null, unit.VisualShield);

    internal static TechAge AgeOf(CombatUnitData data)
    {
        if (data == null) return TechAge.PaleolithicAge;
        TechAge age = data.minimumRecruitmentAge;
        if (data.requiredTechs != null) foreach (TechData tech in data.requiredTechs) if (tech != null && tech.techAge > age) age = tech.techAge;
        return age;
    }

    private static bool Shoots(CombatUnitData data)
    {
        if (data == null) return false;
        if (CombatUnitData.IsNavalCategory(data.unitType)) return AgeOf(data) >= TechAge.RenaissanceAge;
        if (CombatUnitData.IsAirCategory(data.unitType) || CombatUnitData.IsSpaceCategory(data.unitType)) return true;
        return data.unitType is CombatCategory.Gunman or CombatCategory.MachineGun or CombatCategory.Dragoon or CombatCategory.Artillery or CombatCategory.AntiAircraft
            or CombatCategory.Tank or CombatCategory.FightingVehicle or CombatCategory.Mech or CombatCategory.Robot or CombatCategory.Cyborg;
    }

    private static UnitImpactSound Strike(CombatUnitData data, string name, EquipmentData weapon)
    {
        string held = weapon == null ? string.Empty : string.IsNullOrEmpty(weapon.equipmentName) ? weapon.name : weapon.equipmentName;
        if (Has(held, "laser", "plasma", "energy", "photon", "dark matter") || weapon == null && Has(name, "laser", "plasma", "dark matter")) return UnitImpactSound.EnergyBlade;
        if (weapon == null) // fists, hooves and rams; some soldiers carry their weapon as part of the model
            return data != null && data.unitType is CombatCategory.Swordsman or CombatCategory.Spearman or CombatCategory.Axeman or CombatCategory.LightCavalry or CombatCategory.HeavyCavalry
                ? UnitImpactSound.Blade : UnitImpactSound.Blunt;
        return UnitAnimationProfile.FamilyOf(weapon) == UnitWeaponFamily.Club || Has(held, "club", "mace", "hammer", "flail", "maul", "morning star", "staff", "stick", "cudgel", "baton")
            ? UnitImpactSound.Blunt : UnitImpactSound.Blade;
    }

    // What small and large guns fire goes by the age, unless the unit or its weapon says otherwise.
    private static UnitImpactSound SmallGun(TechAge age) => age >= TechAge.InterstellarAge ? UnitImpactSound.Plasma : age >= TechAge.SolarAge ? UnitImpactSound.Laser : UnitImpactSound.Bullet;
    private static UnitImpactSound LargeGun(TechAge age) => age >= TechAge.SolarAge ? UnitImpactSound.Plasma : age >= TechAge.SteamAge ? UnitImpactSound.Shell : UnitImpactSound.Cannonball;

    private static UnitImpactSound Shot(CombatUnitData data, string name, EquipmentData weapon, ProjectileData projectile)
    {
        string shot = projectile != null ? string.IsNullOrEmpty(projectile.projectileName) ? projectile.name : projectile.projectileName : string.Empty;
        string all = name + "|" + (weapon != null ? weapon.equipmentName : string.Empty) + "|" + shot;
        TechAge age = AgeOf(data);
        bool guns = data != null && data.unitType == CombatCategory.Artillery;
        if (guns && Has(name, "catapult", "trebuchet", "onager", "mangonel")) return UnitImpactSound.CatapultStone;
        if (guns && Has(name, "ballista", "scorpion", "siege tower")) return UnitImpactSound.Arrow;
        if (Has(all, "dark energy", "dark matter", "tachyon", "quantum", "void")) return UnitImpactSound.DarkEnergy;
        if (Has(all, "railgun", "gauss", "coilgun")) return UnitImpactSound.Railgun;
        if (Has(all, "plasma", "starfire", "star killer", "starship killer")) return UnitImpactSound.Plasma;
        if (Has(all, "laser", "photon", "particle beam")) return UnitImpactSound.Laser;
        if (Has(all, "missile", "rocket", "tyrant killer")) return UnitImpactSound.Missile;
        if (Has(all, "torpedo")) return UnitImpactSound.Torpedo;
        if (Has(shot, "canister", "grape")) return UnitImpactSound.Bullet;
        if (Has(shot, "explosive", "shrapnel", "grenade")) return UnitImpactSound.Shell;
        if (Has(name, "sling") || weapon != null && UnitAnimationProfile.FamilyOf(weapon) == UnitWeaponFamily.Sling) return UnitImpactSound.SlingStone;

        ProjectileCategory? category = projectile != null ? projectile.category : weapon != null && weapon.usesProjectiles ? weapon.projectileCategory : (ProjectileCategory?)null;
        if (category.HasValue)
            return category.Value switch
            {
                ProjectileCategory.Arrow or ProjectileCategory.Bolt or ProjectileCategory.Javelin => UnitImpactSound.Arrow,
                ProjectileCategory.Stone => UnitImpactSound.SlingStone,
                ProjectileCategory.Bullet => UnitImpactSound.Bullet,
                ProjectileCategory.Rocket => UnitImpactSound.Missile,
                ProjectileCategory.Laser => UnitImpactSound.Laser,
                ProjectileCategory.Plasma => UnitImpactSound.Plasma,
                ProjectileCategory.Magic => UnitImpactSound.DarkEnergy,
                _ => LargeGun(age),
            };
        if (data == null) return UnitImpactSound.None;
        switch (data.unitType)
        {
            case CombatCategory.Archer:
            case CombatCategory.Crossbowman:
            case CombatCategory.SpearThrower: return UnitImpactSound.Arrow;
            case CombatCategory.LightCavalry:
            case CombatCategory.HeavyCavalry:
            case CombatCategory.RangedCavalry: return age < TechAge.ColonialAge ? UnitImpactSound.Arrow : SmallGun(age);
            case CombatCategory.Artillery: return Has(name, "mortar", "howitzer") ? UnitImpactSound.Shell : LargeGun(age);
            case CombatCategory.Tank: return LargeGun(age);
            case CombatCategory.AntiAircraft: return Has(name, "flak") ? UnitImpactSound.Shell : age >= TechAge.SolarAge ? UnitImpactSound.Plasma : UnitImpactSound.Missile;
            case CombatCategory.Submarine:
            case CombatCategory.TorpedoShip: return UnitImpactSound.Torpedo;
            case CombatCategory.HeavyShip:
            case CombatCategory.LightShip:
            case CombatCategory.Boat: return age < TechAge.RenaissanceAge ? UnitImpactSound.Arrow : LargeGun(age);
            case CombatCategory.Bomber:
            case CombatCategory.AircraftCarrier: return age >= TechAge.SolarAge ? UnitImpactSound.Plasma : UnitImpactSound.Missile;
            case CombatCategory.Fighter: return age is TechAge.InformationAge or TechAge.NanoAge ? UnitImpactSound.Missile : SmallGun(age);
            case CombatCategory.GroundAttack: return age >= TechAge.SolarAge ? SmallGun(age) : UnitImpactSound.Missile;
            case CombatCategory.Helicopter: return Has(name, "attack", "war") ? UnitImpactSound.Missile : SmallGun(age);
            case CombatCategory.Spaceship:
            case CombatCategory.SpaceCarrier: return age >= TechAge.InterstellarAge ? UnitImpactSound.Plasma : UnitImpactSound.Laser;
            default: return age < TechAge.ColonialAge ? UnitImpactSound.None : SmallGun(age);
        }
    }

    private static bool IsMachine(CombatUnitData data) => data != null && (data.unitType is CombatCategory.Tank or CombatCategory.FightingVehicle or CombatCategory.Mech
        or CombatCategory.Robot or CombatCategory.Cyborg or CombatCategory.AntiAircraft or CombatCategory.Driller
        || AgeOf(data) >= TechAge.SteamAge && (CombatUnitData.IsNavalCategory(data.unitType) || CombatUnitData.IsAirCategory(data.unitType) || CombatUnitData.IsSpaceCategory(data.unitType)));

    private static bool IsMetal(EquipmentData armor) => armor != null &&
        Has(armor.equipmentName, "plate", "cuirass", "mail", "scale", "lamellar", "bronze", "iron", "steel", "copper");

    private static bool IsArmored(CombatUnitData data, EquipmentData armor, EquipmentData shield)
    {
        if (data != null && data.unitType == CombatCategory.Animal) return false;
        if (IsMachine(data)) return true;
        return IsMetal(armor) || IsMetal(shield) || armor == null && data != null && IsMetal(data.defaultArmor);
    }

    // ---------------------------------------------------------------- called when a blow lands

    /// <summary>One unit hits another, in a tactical battle or on the map.</summary>
    /// <param name="figures">How many take part. Their blows land shortly after one another.</param>
    public static void Hits(BattleUnitSnapshot attacker, BattleUnitSnapshot victim, int weaponIndex, bool ranged, Vector3 at, int figures, bool battle, float delay = 0f)
    {
        if (attacker == null) return;
        bool indexed = weaponIndex >= 0 && weaponIndex < attacker.Weapons.Count;
        EquipmentData weapon = indexed ? attacker.Weapons[weaponIndex].equipment : ranged ? attacker.VisualProjectileWeapon : attacker.VisualWeapon;
        ProjectileData projectile = ranged && weaponIndex >= 0 && weaponIndex < attacker.WeaponProjectiles.Count ? attacker.WeaponProjectiles[weaponIndex] : null;
        CombatUnit source = victim != null ? victim.SourceUnit : null;
        Land(source, at, ImpactOf(attacker.UnitData, weapon, projectile, ranged), projectile != null ? projectile.impactSound : null,
            IsArmored(victim?.UnitData, source != null ? source.equippedArmor : null, victim?.VisualShield), IsMachine(victim?.UnitData),
            attacker.UnitData != null && attacker.UnitData.unitType == CombatCategory.MachineGun, figures, battle, delay);
    }

    /// <summary>A projectile comes down on the map.</summary>
    public static void Hits(BaseUnit shooter, BaseUnit victim, ProjectileData projectile, Vector3 at)
    {
        CombatUnit from = shooter as CombatUnit;
        Land(victim != null ? victim : shooter, at, ImpactOf(from != null ? from.data : null, null, projectile, true), projectile != null ? projectile.impactSound : null, false, IsMachine((victim as CombatUnit)?.data), false, 1, false, 0f);
    }

    /// <summary>A missile fired across the map goes off. It is heard from far away, a nuclear one from everywhere.</summary>
    public static void Explodes(Vector3 at, int planetIndex, bool nuclear)
    {
        if (GameManager.Instance != null && planetIndex >= 0 && planetIndex != GameManager.Instance.currentPlanetIndex) return;
        UnitSounds me = Instance;
        AudioClip[] clips = me == null ? null : nuclear ? me.set.nuclear : me.set.missile;
        if (clips == null || clips.Length == 0) return;
        float loudness = Mathf.Max(nuclear ? 0.7f : 0.25f, me.Loudness(null, at, true, out float side));
        me.blows.Add(new Blow { clip = clips[me.turn++ % clips.Length], at = Time.unscaledTime, loudness = loudness * me.set.impactVolume, side = side, pitch = 1f });
    }

    private static void Land(Component who, Vector3 at, UnitImpactSound kind, AudioClip own, bool armored, bool machine, bool burst, int figures, bool battle, float delay)
    {
        UnitSounds me = Instance;
        if (me == null || !battle && who == null) return;
        AudioClip[] clips = kind switch
        {
            UnitImpactSound.Blunt => me.set.hitBlunt,
            UnitImpactSound.Blade => me.set.hitBlade,
            UnitImpactSound.Claws => me.set.hitClaws,
            UnitImpactSound.Arrow => me.set.hitArrow,
            UnitImpactSound.SlingStone => me.set.hitSlingStone,
            UnitImpactSound.CatapultStone => me.set.catapultStone,
            UnitImpactSound.Cannonball => me.set.cannonball,
            UnitImpactSound.Bullet => me.set.hitBullet,
            UnitImpactSound.Shell => me.set.shell,
            UnitImpactSound.Missile => me.set.missile,
            UnitImpactSound.Torpedo => me.set.torpedo,
            UnitImpactSound.Laser => me.set.hitLaser,
            UnitImpactSound.Plasma => me.set.hitPlasma,
            UnitImpactSound.Railgun => me.set.hitRailgun,
            UnitImpactSound.DarkEnergy => me.set.hitDarkEnergy,
            UnitImpactSound.EnergyBlade => me.set.hitEnergyBlade,
            _ => null,
        };
        bool silent = clips == null || clips.Length == 0;
        // A projectile with a sound of its own keeps it.
        if (own != null && (silent || Array.IndexOf(clips, own) < 0)) { clips = new[] { own }; silent = false; }
        if (silent) return;
        float loudness = me.Loudness(who, at, battle, out float side);
        if (loudness <= 0.01f) return;
        bool bullets = kind == UnitImpactSound.Bullet;
        bool heavy = kind is UnitImpactSound.CatapultStone or UnitImpactSound.Cannonball or UnitImpactSound.Shell or UnitImpactSound.Missile
            or UnitImpactSound.Torpedo or UnitImpactSound.Railgun or UnitImpactSound.DarkEnergy;
        // Metal rings under a blade or a bullet, and machines under everything that strikes them.
        AudioClip[] ringing = bullets ? me.set.hitBulletMetal : me.set.hitArmor;
        bool metal = armored && (bullets || kind == UnitImpactSound.Blade || machine && kind == UnitImpactSound.Blunt) && ringing != null && ringing.Length > 0;
        int most = kind switch
        {
            UnitImpactSound.Torpedo or UnitImpactSound.DarkEnergy => 1,
            UnitImpactSound.CatapultStone or UnitImpactSound.Cannonball or UnitImpactSound.Missile or UnitImpactSound.Railgun => 2,
            UnitImpactSound.Shell or UnitImpactSound.Plasma => 3,
            UnitImpactSound.Arrow => 5,
            UnitImpactSound.Bullet => 7,
            _ => 4,
        };
        int count = burst && (bullets || kind is UnitImpactSound.Laser or UnitImpactSound.Plasma) ? bullets ? 9 : 5 : Mathf.Clamp(figures, 1, most);
        float spread = burst ? 0.8f : bullets ? 0.5f : 0.38f;
        for (int i = 0; i < count; i++)
        {
            int number = me.turn++; // not UnityEngine.Random: the world generator depends on its sequence
            float any = Mathf.Repeat(number * 0.618f, 1f);
            AudioClip[] from = metal && (bullets && !machine ? number % 3 == 0 : number % 3 != 0) ? ringing : clips;
            AudioClip clip = from[number % from.Length];
            if (clip == null) continue;
            me.blows.Add(new Blow
            {
                clip = clip,
                at = Time.unscaledTime + delay + (i == 0 ? 0f : heavy ? 0.3f * i + 0.2f * any : spread * (i + any - 0.5f) / count),
                loudness = loudness * (i == 0 ? 1f : Mathf.Lerp(0.4f, 0.75f, any)) * me.set.impactVolume,
                side = Mathf.Clamp(side + (any - 0.5f) * 0.25f, -0.8f, 0.8f),
                pitch = (heavy ? 0.95f : 0.92f) + (heavy ? 0.1f : 0.16f) * any,
            });
        }
    }

    private void UpdateBlows()
    {
        for (int i = landing.Count - 1; i >= 0; i--)
        {
            AudioSource source = landing[i];
            if (source != null && source.isPlaying) continue;
            landing.RemoveAt(i);
            Free(ref source);
        }
        for (int i = blows.Count - 1; i >= 0; i--)
        {
            Blow blow = blows[i];
            if (Time.unscaledTime < blow.at) continue;
            blows.RemoveAt(i);
            if (landing.Count >= MostBlows) continue;
            AudioSource source = spare.Count > 0 ? spare.Pop() : Source();
            source.clip = blow.clip;
            source.loop = false;
            source.time = 0f;
            Set(source, blow.loudness * GameOptionsSettings.EffectsVolume, blow.side, blow.pitch);
            source.Play();
            landing.Add(source);
        }
    }
}
