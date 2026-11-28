using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Visual-only adapter between tactical presentation and the shared unit driver.</summary>
public sealed class BattleUnitAnimator : MonoBehaviour
{
    private readonly List<UnitAnimationDriver> drivers = new();
    private bool released;
    public Vector3 ProjectileOrigin(Vector3 fallback) => projectileSpawn != null ? projectileSpawn.position : fallback;
    private Transform projectileSpawn;

    public void Rebuild(IReadOnlyList<GameObject> figures, BattleUnitSnapshot snapshot)
    {
        drivers.Clear();
        foreach (var figure in figures)
        {
            var driver = new UnitAnimationDriver(figure, allLegacy: true, unscaled: true);
            driver.Configure(snapshot?.VisualProjectileWeapon ?? snapshot?.VisualWeapon, snapshot?.VisualShield != null);
            drivers.Add(driver);
            if (drivers.Count != 1) continue;
            projectileSpawn = UnitAnimationRigBinding.Find(figure)?.projectileSpawn;
            if (driver.Lead == null) continue;
            var host = driver.Lead.gameObject;
            var relay = host.GetComponent<UnitAnimationEventRelay>() ?? host.AddComponent<UnitAnimationEventRelay>();
            relay.CampaignOwner = null;
            relay.enabled = true;
            relay.VisualRelease = animationEvent => { if (driver.AcceptsReleaseClip(animationEvent)) released = true; };
        }
    }

    public void SetWalking(bool value)
    {
        foreach (var driver in drivers)
        {
            driver.SetMovement(value);
            if (!value) driver.ClearRout();
        }
    }
    public void SetFortified(bool value) { foreach (var driver in drivers) driver.SetFortified(value); }
    public void Play(UnitAnimationAction action) { foreach (var driver in drivers) driver.Play(action); }

    public void PlayAttack(BattleUnitSnapshot snapshot, int weaponIndex, bool ranged)
    {
        released = false;
        bool indexed = snapshot != null && weaponIndex >= 0 && weaponIndex < snapshot.Weapons.Count;
        var weapon = indexed ? snapshot.Weapons[weaponIndex].equipment : ranged ? snapshot?.VisualProjectileWeapon : snapshot?.VisualWeapon;
        var profile = indexed ? snapshot.WeaponAnimations[weaponIndex] : snapshot?.DefaultAnimation;
        foreach (var driver in drivers) driver.Attack(weapon, ranged, profile, useSnapshot: true);
    }

    public IEnumerator WaitForRelease()
    {
        float limit = Time.unscaledTime + (drivers.Count > 0 ? drivers[0].ReleaseDelay : .35f);
        while (!released && Time.unscaledTime < limit) yield return null;
    }

    private void LateUpdate() { foreach (var driver in drivers) driver.Tick(); }
}
