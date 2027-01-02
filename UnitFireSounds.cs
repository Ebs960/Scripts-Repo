using GameCombat;
using UnityEngine;

/// <summary>The moment a shot leaves: bowstrings, slings, muskets, cannons, engines of war and the weapons of the future.</summary>
public sealed partial class UnitSounds
{
    private AudioClip[] FiringOf(BattleShots.Style style) => style switch
    {
        BattleShots.Style.Arrow or BattleShots.Style.FlamingArrow => set.fireBow,
        BattleShots.Style.Bolt => set.fireCrossbow,
        BattleShots.Style.GreatBolt => set.fireBallista,
        BattleShots.Style.Javelin => set.fireThrow,
        BattleShots.Style.SlingStone => set.fireSling,
        BattleShots.Style.CatapultStone => set.fireCatapult,
        BattleShots.Style.Cannonball => set.fireCannon,
        BattleShots.Style.MusketBall => set.fireMusket,
        BattleShots.Style.Bullet => set.fireRifle,
        BattleShots.Style.Shell => set.fireGun,
        BattleShots.Style.LobbedShell => set.fireMortar,
        BattleShots.Style.Rocket or BattleShots.Style.Missile => set.fireRocket,
        BattleShots.Style.Bomb => set.fireBomb,
        BattleShots.Style.Torpedo => set.fireTorpedo,
        BattleShots.Style.Laser => set.fireLaser,
        BattleShots.Style.HeavyLaser => set.fireHeavyLaser,
        BattleShots.Style.Plasma => set.firePlasma,
        BattleShots.Style.HeavyPlasma => set.fireHeavyPlasma,
        BattleShots.Style.Railgun => set.fireRailgun,
        BattleShots.Style.DarkEnergy => set.fireDarkEnergy,
        _ => null,
    };

    /// <summary>How many shots of one volley are heard. The rest would only blur them.</summary>
    internal static int HeardOf(BattleShots.Style style) => style switch
    {
        BattleShots.Style.MusketBall => 9,
        BattleShots.Style.Bullet => 7,
        BattleShots.Style.Cannonball or BattleShots.Style.Laser or BattleShots.Style.Plasma or BattleShots.Style.Rocket => 5,
        BattleShots.Style.SlingStone or BattleShots.Style.Javelin => 4,
        BattleShots.Style.Bomb or BattleShots.Style.Torpedo => 2,
        _ => 6,
    };

    /// <summary>A soldier or a gun fires in a tactical battle.</summary>
    /// <param name="number">Which shot of the volley this is. The first one is the loudest.</param>
    internal static void Launches(BattleShots.Style style, Vector3 at, int number)
    {
        if (Instance != null && number < HeardOf(style)) Instance.Launch(Instance.FiringOf(style), null, at, true, number, 1f);
    }

    /// <summary>A machine gun opens up: one recording for the whole burst.</summary>
    internal static void Rattles(Vector3 at)
    {
        if (Instance != null) Instance.Launch(Instance.set.fireMachineGun, null, at, true, 0, 1f);
    }

    /// <summary>A projectile sets off on the campaign map.</summary>
    internal static void Launches(BaseUnit shooter, ProjectileData projectile, Vector3 at)
    {
        // A projectile with a sound of its own has already played it.
        if (Instance == null || shooter == null || projectile != null && projectile.launchSound != null) return;
        CombatUnitData data = (shooter as CombatUnit)?.data;
        BattleShots.Style style = BattleShots.StyleOf(data, null, projectile);
        Instance.Launch(Instance.FiringOf(style), shooter, at, false, 0, 1f);
    }

    private void Launch(AudioClip[] clips, Component who, Vector3 at, bool battle, int number, float size)
    {
        if (clips == null || clips.Length == 0) return;
        float loudness = Loudness(who, at, battle, out float side);
        if (loudness <= 0.01f) return;
        int count = turn++; // not UnityEngine.Random: the world generator depends on its sequence
        float any = Mathf.Repeat(count * 0.618f, 1f);
        AudioClip clip = clips[count % clips.Length];
        if (clip == null) return;
        blows.Add(new Blow
        {
            clip = clip,
            at = Time.unscaledTime,
            loudness = loudness * size * (number == 0 ? 1f : Mathf.Lerp(0.45f, 0.8f, any)) * set.firingVolume,
            side = Mathf.Clamp(side + (any - 0.5f) * 0.3f, -0.8f, 0.8f),
            pitch = Mathf.Lerp(0.94f, 1.07f, any),
        });
    }
}
