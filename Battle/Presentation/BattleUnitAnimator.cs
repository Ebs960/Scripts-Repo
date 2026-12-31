using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Visual-only adapter between tactical presentation and the shared unit driver.</summary>
public sealed class BattleUnitAnimator : MonoBehaviour
{
    private readonly List<UnitAnimationDriver> drivers = new();
    private readonly List<Animator> figureAnimators = new();
    private bool released;
    private float locomotionScale = 1f;
    public Vector3 ProjectileOrigin(Vector3 fallback) => projectileSpawn != null ? projectileSpawn.position : fallback;
    private Transform projectileSpawn;

    public void Rebuild(IReadOnlyList<GameObject> figures, BattleUnitSnapshot snapshot)
    {
        drivers.Clear();
        figureAnimators.Clear();
        locomotionScale = 1f;
        var random = new System.Random(snapshot != null ? snapshot.CampaignRuntimeId ^ figures.Count : figures.Count);
        foreach (var figure in figures)
        {
            var driver = new UnitAnimationDriver(figure, allLegacy: true, unscaled: true);
            if (snapshot?.UnitData != null) driver.OwnProfile = snapshot.UnitData.AnimationFor(snapshot.VisualProjectileWeapon ?? snapshot.VisualWeapon);
            driver.Configure(snapshot?.VisualProjectileWeapon ?? snapshot?.VisualWeapon, snapshot?.VisualShield != null);
            drivers.Add(driver);
            foreach (var animator in figure.GetComponentsInChildren<Animator>(true))
            {
                figureAnimators.Add(animator);
                // Small per-soldier tempo differences keep a formation from moving in perfect lockstep.
                if (drivers.Count > 1) animator.speed *= .93f + (float)random.NextDouble() * .14f;
            }
            if (drivers.Count != 1) continue;
            var rig = UnitAnimationRigBinding.Find(figure);
            projectileSpawn = rig?.projectileSpawn;
            // Most rigs have no authored spawn point; release from the hand that holds the weapon instead.
            if (projectileSpawn == null) projectileSpawn = rig?.projectileWeaponHolder != null ? rig.projectileWeaponHolder : rig?.weaponHolder;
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
        StopAllCoroutines();
        for (int i = 0; i < drivers.Count; i++)
        {
            // Followers react a moment after the leader instead of all stepping off on the same frame.
            if (value && i > 0) StartCoroutine(StartWalkingAfter(drivers[i], .03f + .05f * (i % 4)));
            else
            {
                drivers[i].SetMovement(value);
                if (!value) drivers[i].ClearRout();
            }
        }
    }

    private IEnumerator StartWalkingAfter(UnitAnimationDriver driver, float delay)
    {
        yield return new WaitForSecondsRealtime(delay);
        driver.SetMovement(true);
    }

    /// <summary>Scales locomotion playback so feet keep pace with the unit while it accelerates and slows.</summary>
    public void SetLocomotionScale(float value)
    {
        value = Mathf.Clamp(value, .35f, 1.5f);
        if (Mathf.Abs(value - locomotionScale) < .01f) return;
        float ratio = value / locomotionScale;
        foreach (var animator in figureAnimators)
            if (animator != null) animator.speed *= ratio;
        locomotionScale = value;
    }
    public void SetFortified(bool value) { foreach (var driver in drivers) driver.SetFortified(value); }
    public void Play(UnitAnimationAction action) { foreach (var driver in drivers) driver.Play(action); }
    /// <summary>One soldier of the formation falls, or gets up again.</summary>
    public void Fall(int figure) { if (figure >= 0 && figure < drivers.Count) drivers[figure].Play(UnitAnimationAction.Death); }
    public void Rise(int figure) { if (figure >= 0 && figure < drivers.Count) drivers[figure].Revive(); }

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
