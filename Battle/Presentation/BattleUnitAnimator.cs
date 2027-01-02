using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Visual-only adapter between tactical presentation and the shared unit driver.</summary>
public sealed class BattleUnitAnimator : MonoBehaviour
{
    private readonly List<UnitAnimationDriver> drivers = new();
    private readonly List<GameObject> people = new();
    private readonly List<Animator> figureAnimators = new();
    private bool released;
    private float locomotionScale = 1f;
    public Vector3 ProjectileOrigin(Vector3 fallback) => projectileSpawn != null ? projectileSpawn.position : fallback;
    private Transform projectileSpawn;

    // Nobody does anything at the same moment as his neighbors. What is still to come is kept here.
    private struct Later { public float at; public Action act; }
    private readonly List<Later> later = new();
    private System.Random random = new(1);
    private float Any(float most) => (float)random.NextDouble() * most;
    private void After(float delay, Action act) => later.Add(new Later { at = Time.unscaledTime + delay, act = act });

    public void Rebuild(IReadOnlyList<GameObject> figures, BattleUnitSnapshot snapshot)
    {
        drivers.Clear();
        people.Clear();
        figureAnimators.Clear();
        later.Clear();
        locomotionScale = 1f;
        random = new System.Random(snapshot != null ? snapshot.CampaignRuntimeId ^ figures.Count : figures.Count);
        foreach (var figure in figures)
        {
            var driver = new UnitAnimationDriver(figure, allLegacy: true, unscaled: true) { KeepsStance = true };
            if (snapshot?.UnitData != null) driver.OwnProfile = snapshot.UnitData.AnimationFor(snapshot.VisualProjectileWeapon ?? snapshot.VisualWeapon);
            driver.Configure(snapshot?.VisualProjectileWeapon ?? snapshot?.VisualWeapon, snapshot?.VisualShield != null);
            // Without this a soldier who has not walked yet never comes back from his first blow.
            driver.SetMovement(false);
            if (snapshot?.UnitData != null && snapshot.UnitData.variantsOnly && driver.OwnProfile != null && driver.OwnProfile.family is UnitWeaponFamily.Polearm or UnitWeaponFamily.Javelin)
                BattleUnitVisualFactory.HoldShaft(driver.Lead);
            drivers.Add(driver);
            people.Add(figure);
            foreach (var animator in figure.GetComponentsInChildren<Animator>(true))
            {
                figureAnimators.Add(animator);
                if (drivers.Count == 1) continue;
                // Small per-soldier tempo differences keep a formation from moving in perfect lockstep.
                animator.speed *= .93f + Any(.14f);
                if (!animator.isActiveAndEnabled || animator.runtimeAnimatorController == null) continue;
                animator.Update(0f);
                animator.Play(animator.GetCurrentAnimatorStateInfo(0).fullPathHash, 0, Any(1f));
            }
            if (drivers.Count != 1) continue;
            var rig = UnitAnimationRigBinding.Find(figure);
            projectileSpawn = rig?.projectileSpawn;
            // Most rigs have no authored spawn point; release from the hand that holds the weapon instead.
            if (projectileSpawn == null) projectileSpawn = rig?.projectileWeaponHolder != null ? rig.projectileWeaponHolder : rig?.weaponHolder;
            if (projectileSpawn == null) projectileSpawn = BattleUnitVisualFactory.HandOf(figure);
            if (driver.Lead == null) continue;
            var host = driver.Lead.gameObject;
            var relay = host.GetComponent<UnitAnimationEventRelay>() ?? host.AddComponent<UnitAnimationEventRelay>();
            relay.CampaignOwner = null;
            relay.enabled = true;
            relay.VisualRelease = animationEvent => { if (driver.AcceptsReleaseClip(animationEvent)) released = true; };
        }
    }

    // ---- walking ----

    private bool walking, fleeing;

    /// <summary>The unit sets off or has arrived. Its people begin and stop to walk one by one, see Walk.</summary>
    public void March(bool value)
    {
        walking = value;
        if (value && shown) Show(false);
        if (value) return;
        if (fleeing) foreach (var driver in drivers) driver.ClearRout();
        fleeing = false;
    }

    /// <summary>One of them begins or stops to walk.</summary>
    public void Walk(int figure, bool value)
    {
        if (figure < 0 || figure >= drivers.Count) return;
        var driver = drivers[figure];
        // Whoever runs for his life does not fall into a walk.
        if (value && fleeing && driver.CanFlee) { driver.SetBool(UnitAnimationDriver.Idle, false); return; }
        driver.SetMovement(value);
        if (!value && shown && driver.Knows(UnitAnimationDriver.Fortified)) driver.SetBool(UnitAnimationDriver.Idle, false);
    }

    /// <summary>Whether he is in the middle of a blow or a shot.</summary>
    public bool Swings(int figure) => figure >= 0 && figure < drivers.Count && drivers[figure].Busy;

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

    // ---- the defensive stance: kept while the unit defends, left for a moment whenever it does anything else ----

    private bool braced, shown;
    private float bareUntil;

    public void SetFortified(bool value) => braced = value;

    private void Drop(float seconds)
    {
        bareUntil = Mathf.Max(bareUntil, Time.unscaledTime + seconds);
        if (shown) Show(false);
    }

    private void Show(bool value)
    {
        shown = value;
        foreach (var driver in drivers)
        {
            driver.SetFortified(value);
            if (!walking && driver.Knows(UnitAnimationDriver.Fortified)) driver.SetBool(UnitAnimationDriver.Idle, !value);
        }
    }

    // ---- fighting ----

    private bool Here(int i) => people[i] != null && people[i].activeInHierarchy;

    public void Play(UnitAnimationAction action)
    {
        if (action == UnitAnimationAction.Hit) { Flinch(); return; }
        if (action == UnitAnimationAction.Rout) fleeing = true;
        if (action == UnitAnimationAction.Death) braced = shown = false; else Drop(1.5f);
        float spread = action == UnitAnimationAction.Death ? .4f : action == UnitAnimationAction.Victory ? .7f : 0f;
        for (int i = 0; i < drivers.Count; i++)
        {
            if (!Here(i)) continue;
            var driver = drivers[i];
            if (i == 0 || spread <= 0f) driver.Play(action);
            else After(Any(spread), () => driver.Play(action));
        }
    }

    // A blow does not hit everybody, and it does not stop an arm that is already swinging.
    private void Flinch()
    {
        Drop(1f);
        int first = drivers.Count > 0 ? random.Next(drivers.Count) : 0;
        for (int i = 0; i < drivers.Count; i++)
        {
            if (!Here(i) || (i != first && Any(1f) > .4f)) continue;
            var driver = drivers[i];
            After(i == first ? 0f : Any(.25f), () => { if (!driver.Busy) driver.Play(UnitAnimationAction.Hit); });
        }
    }

    /// <summary>One soldier of the formation falls, or gets up again.</summary>
    public void Fall(int figure) { if (figure >= 0 && figure < drivers.Count) { var driver = drivers[figure]; After(Any(.25f), () => driver.Play(UnitAnimationAction.Death)); } }
    public void Rise(int figure) { if (figure >= 0 && figure < drivers.Count) drivers[figure].Revive(); }

    public void PlayAttack(BattleUnitSnapshot snapshot, int weaponIndex, bool ranged)
    {
        released = false;
        bool indexed = snapshot != null && weaponIndex >= 0 && weaponIndex < snapshot.Weapons.Count;
        var weapon = indexed ? snapshot.Weapons[weaponIndex].equipment : ranged ? snapshot?.VisualProjectileWeapon : snapshot?.VisualWeapon;
        var profile = indexed ? snapshot.WeaponAnimations[weaponIndex] : snapshot?.DefaultAnimation;
        if (shown) Show(false);
        for (int i = 0; i < drivers.Count; i++)
        {
            if (i > 0 && !Here(i)) continue;
            var driver = drivers[i];
            // Nobody swings while his legs are still walking.
            if (i == 0) Swing(); else After(Any(ranged ? .22f : .38f), Swing);
            void Swing() { driver.SetMovement(false); driver.Attack(weapon, ranged, profile, useSnapshot: true); }
        }
        Drop(SecondsLeft + .5f);
    }

    /// <summary>Seconds from the start of the attack until the first blow lands.</summary>
    public float BlowDelay => drivers.Count > 0 ? drivers[0].BlowDelay : .35f;
    /// <summary>Seconds until the attack that is being played is over.</summary>
    public float SecondsLeft => drivers.Count > 0 ? drivers[0].SecondsLeft : 0f;

    public IEnumerator WaitForRelease()
    {
        float limit = Time.unscaledTime + (drivers.Count > 0 ? drivers[0].ReleaseDelay : .35f);
        while (!released && Time.unscaledTime < limit) yield return null;
    }

    private void LateUpdate()
    {
        for (int i = 0; i < later.Count; i++)
        {
            if (later[i].at > Time.unscaledTime) continue;
            var act = later[i].act;
            later.RemoveAt(i--);
            act();
        }
        bool wanted = braced && !walking && Time.unscaledTime >= bareUntil;
        if (wanted != shown) Show(wanted);
        foreach (var driver in drivers) driver.Tick();
    }
}
