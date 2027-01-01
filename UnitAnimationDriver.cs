using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Shared semantic driver. Each entry owns its parameter cache and legacy controller.</summary>
public sealed class UnitAnimationDriver
{
    public static readonly int Walking = Animator.StringToHash("IsWalking");
    public static readonly int Idle = Animator.StringToHash("IsIdle");
    public static readonly int Fortified = Animator.StringToHash("IsFortified");
    private static readonly int LegacyRouting = Animator.StringToHash("IsRouting");
    private static readonly int LegacyIdle = Animator.StringToHash("IdleYoung");
    private static readonly int[] ActionHashes = Array.ConvertAll(
        (UnitAnimationAction[])Enum.GetValues(typeof(UnitAnimationAction)), value => Animator.StringToHash(value.ToString()));

    private sealed class Entry
    {
        public Animator animator;
        public RuntimeAnimatorController legacy, current;
        public readonly HashSet<int> bools = new(), triggers = new();
        public float appliedSpeed = 1f;
        public RuntimeAnimatorController managed;
        public UnitAnimationRig rig;
        public bool keepsController;

        public void Refresh()
        {
            if (current == animator.runtimeAnimatorController) return;
            current = animator.runtimeAnimatorController;
            bools.Clear();
            triggers.Clear();
            if (current == null) return;
            foreach (var parameter in animator.parameters)
            {
                if (parameter.type == AnimatorControllerParameterType.Bool) bools.Add(parameter.nameHash);
                if (parameter.type == AnimatorControllerParameterType.Trigger) triggers.Add(parameter.nameHash);
            }
        }
    }

    private readonly List<Entry> entries = new();
    private readonly Dictionary<int, bool> boolValues = new();
    private readonly UnitAnimationRigBinding binding;
    private readonly UnitAnimationRegistry registry;
    private readonly bool unscaled;
    private readonly UnitAnimationRig resolvedRig;
    private bool configured;
    /// <summary>How this figure stands and moves when its unit brings its own way of fighting.</summary>
    public UnitAnimationProfile OwnProfile;
    private EquipmentData standardWeapon;
    private bool shielded, refreshPending, dead;
    private float busyUntil, attackStartedAt;
    private bool overlappingAttack;
    private UnitAnimationProfile activeProfile;
    public Animator Lead { get; }
    /// <summary>After a blow it stays in the stance of the weapon it used instead of changing back at once (tactical battles).</summary>
    public bool KeepsStance;
    private float attackSeconds;
    /// <summary>Whether an attack is still being played.</summary>
    public bool Busy => !dead && Now < busyUntil;
    public float SecondsLeft => Mathf.Max(0f, busyUntil - Now);
    /// <summary>Seconds from the start of an attack until the blow lands.</summary>
    public float BlowDelay => Mathf.Clamp(attackSeconds * .4f, .25f, 1.1f);
    public bool CanFlee => Knows(LegacyRouting);
    public bool Knows(int parameter)
    {
        foreach (var entry in entries)
        {
            if (entry.animator == null) continue;
            entry.Refresh();
            if (entry.bools.Contains(parameter)) return true;
        }
        return false;
    }
    // Models with a controller of their own, such as animals, name their motions.
    private AnimationClip OwnAttack()
    {
        var controller = Lead != null ? Lead.runtimeAnimatorController : null;
        if (controller == null) return null;
        foreach (var clip in controller.animationClips)
            if (clip != null && clip.name.IndexOf("attack", StringComparison.OrdinalIgnoreCase) >= 0) return clip;
        return null;
    }
    public int Revision { get; private set; }
    public float ReleaseDelay => Mathf.Max(.01f, activeProfile?.projectileReleaseSeconds ?? .35f) /
        Mathf.Max(.1f, Lead != null ? Lead.speed : activeProfile?.speed ?? 1f);

    private float Now => unscaled ? Time.unscaledTime : Time.time;
    public bool CanAcceptReleaseEvent => !dead && !overlappingAttack && Now <= busyUntil;
    public bool AcceptsReleaseClip(AnimationEvent animationEvent)
    {
        if (!CanAcceptReleaseEvent || animationEvent == null || !animationEvent.isFiredByAnimator) return false;
        var expected = activeProfile?.rangedAttack;
        if (expected != null && animationEvent.animatorClipInfo.clip != expected) return false;
        // A transition out of a prior attack may still emit events. Events from an earlier
        // playback cannot advance a new shot before its own authored release frame.
        float speed = Mathf.Max(.1f, Lead != null ? Lead.speed : 1f);
        return Now - attackStartedAt + .12f >= animationEvent.time / speed;
    }

    public UnitAnimationDriver(
        GameObject root,
        Animator fallback = null,
        bool allLegacy = false,
        bool unscaled = false,
        bool allowInference = true,
        UnitAnimationRigBinding bindingOverride = null,
        bool useBindingOverride = false)
    {
        this.unscaled = unscaled;
        binding = useBindingOverride ? bindingOverride : UnitAnimationRigBinding.Find(root);
        if (binding != null)
        {
            registry = binding.registry != null ? binding.registry : UnitAnimationRegistry.Default;
            resolvedRig = binding.rig;
            var seat = binding.seat != null ? binding.seat : binding.saddle;
            if (seat != null && binding.riderSeatRoot != null && !seat.IsChildOf(binding.riderSeatRoot) &&
                binding.riderSeatRoot != seat && !binding.riderSeatRoot.IsChildOf(seat))
                binding.riderSeatRoot.SetParent(seat, true);
            Lead = binding.humanoidOrRider != null ? binding.humanoidOrRider : fallback;
            Add(Lead, binding.rig);
            Add(binding.mount, UnitAnimationRig.Mount);
            // A mount prefab may carry its Animator on the model inside it.
            if (binding.mount != null)
                foreach (var animator in binding.mount.GetComponentsInChildren<Animator>(true))
                    if (Lead == null || !animator.transform.IsChildOf(Lead.transform)) Add(animator, UnitAnimationRig.Mount);
            foreach (var animator in binding.team ?? Array.Empty<Animator>()) Add(animator, UnitAnimationRig.Mount);
            foreach (var animator in binding.crew ?? Array.Empty<Animator>()) Add(animator, binding.rig, keepsController: true);
            Add(binding.mechanical, UnitAnimationRig.Mechanical);
        }
        else
        {
            Lead = fallback != null && fallback.runtimeAnimatorController != null ? fallback : FindLegacyAnimator(root) ?? fallback;
            registry = allowInference ? UnitAnimationRegistry.Default : null;
            bool composite = false;
            if (Lead != null && root != null)
                foreach (var candidate in root.GetComponentsInChildren<Animator>(true))
                {
                    if (candidate != Lead && candidate.runtimeAnimatorController != null)
                    {
                        composite = true;
                        break;
                    }
                }
            resolvedRig = registry != null && !composite ? registry.InferRig(Lead) : UnitAnimationRig.Any;
            Add(Lead, resolvedRig);
            if (allLegacy)
                foreach (var animator in root.GetComponentsInChildren<Animator>(true)) Add(animator, UnitAnimationRig.Any);
        }
    }

    public static Animator FindLegacyAnimator(GameObject root)
    {
        if (root == null) return null;
        Animator fallback = null;
        foreach (var candidate in root.GetComponentsInChildren<Animator>(true))
        {
            if (fallback == null) fallback = candidate;
            if (candidate.runtimeAnimatorController != null) return candidate;
        }
        return fallback;
    }

    private void Add(Animator animator, UnitAnimationRig rig, bool keepsController = false)
    {
        if (animator == null || entries.Exists(item => item.animator == animator)) return;
        if (rig != UnitAnimationRig.Any)
        {
            animator.applyRootMotion = false;
            if (!unscaled) animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
        }
        entries.Add(new Entry { animator = animator, legacy = animator.runtimeAnimatorController, managed = animator.runtimeAnimatorController, rig = rig, keepsController = keepsController });
    }

    public UnitAnimationProfile Resolve(EquipmentData weapon, bool shield) => resolvedRig != UnitAnimationRig.Any
        ? registry?.Resolve(weapon, shield, resolvedRig, binding != null ? binding.mountSpecies : UnitMountSpecies.Any) ?? ResolveOverride(weapon)
        : ResolveOverride(weapon);

    private UnitAnimationProfile ResolveOverride(EquipmentData weapon)
    {
        var profile = weapon != null ? weapon.animationProfileOverride : null;
        if (profile == null) return null;
        var rig = resolvedRig;
        var mount = binding != null ? binding.mountSpecies : UnitMountSpecies.Any;
        return (profile.rig == UnitAnimationRig.Any || profile.rig == rig) &&
            (profile.mount == UnitMountSpecies.Any || profile.mount == mount) ? profile : null;
    }

    public void Configure(EquipmentData weapon, bool shield)
    {
        if (configured && standardWeapon == weapon && shielded == shield) return;
        configured = true;
        Revision++;
        standardWeapon = weapon;
        shielded = shield;
        refreshPending = true;
        Tick();
    }

    public void Tick()
    {
        if (!refreshPending || dead || Now < busyUntil) return;
        refreshPending = false;
        Apply(OwnProfile != null ? OwnProfile : Resolve(standardWeapon, shielded));
    }

    private void Apply(UnitAnimationProfile profile)
    {
        activeProfile = profile;
        foreach (var entry in entries)
        {
            if (entry.animator == null) continue;
            var selected = entry.rig == UnitAnimationRig.Mount ? binding.mountLocomotion :
                entry.rig == UnitAnimationRig.Mechanical ? binding.mechanicalLocomotion : profile;
            if (entry.animator.runtimeAnimatorController != entry.managed)
                entry.legacy = entry.animator.runtimeAnimatorController;
            // The crew does its own work: a driver does not draw the archer's bow.
            var controller = registry != null && !entry.keepsController ? registry.GetController(entry.rig, binding != null ? binding.mountSpecies : UnitMountSpecies.Any, selected, entry.legacy) : entry.legacy;
            if (entry.animator.runtimeAnimatorController != controller)
                entry.animator.runtimeAnimatorController = controller;
            entry.managed = controller;
            entry.Refresh();
            float speed = Mathf.Max(.1f, selected?.speed ?? 1f);
            if (speed != entry.appliedSpeed)
            {
                entry.animator.speed *= speed / entry.appliedSpeed;
                entry.appliedSpeed = speed;
            }
            foreach (var pair in boolValues)
                if (entry.bools.Contains(pair.Key)) entry.animator.SetBool(pair.Key, pair.Value);
        }
    }

    public void SetBool(int hash, bool value)
    {
        Tick();
        WriteBool(hash, value);
        // Default Unit.controller only returns to Idle on its older "IdleYoung" bool.
        if (hash == Idle) WriteBool(LegacyIdle, value);
    }

    private void WriteBool(int hash, bool value)
    {
        boolValues[hash] = value;
        if (dead) return; // the dead do not go back to standing around
        foreach (var entry in entries)
        {
            if (entry.animator == null) continue;
            entry.Refresh();
            if (entry.bools.Contains(hash)) entry.animator.SetBool(hash, value);
        }
    }

    public void SetMovement(bool walking)
    {
        SetBool(Walking, walking);
        SetBool(Idle, !walking);
    }

    public void SetFortified(bool fortified) => SetBool(Fortified, fortified);
    public void ClearRout() => SetBool(LegacyRouting, false);

    public void Attack(EquipmentData weapon, bool ranged, UnitAnimationProfile snapshot = null, bool useSnapshot = false)
    {
        if (dead) return;
        overlappingAttack = Now < busyUntil;
        attackStartedAt = Now;
        if (!overlappingAttack) Apply(useSnapshot ? snapshot : Resolve(weapon, shielded));
        var clip = ranged ? activeProfile?.rangedAttack : activeProfile?.meleeAttack;
        if (clip == null && KeepsStance) clip = OwnAttack();
        float duration = clip != null ? clip.length / Mathf.Max(.1f, Lead != null ? Lead.speed : 1f) : KeepsStance ? .9f : .55f;
        attackSeconds = duration;
        busyUntil = Now + Mathf.Max(ranged ? ReleaseDelay : 0f, duration);
        refreshPending = !KeepsStance;
        Play(ranged ? UnitAnimationAction.RangedAttack : UnitAnimationAction.Attack);
    }

    public void Revive()
    {
        dead = false;
        busyUntil = 0;
        overlappingAttack = false;
        refreshPending = true;
        // Back to the first pose: not every controller has a way out of dying.
        foreach (var entry in entries)
        {
            if (entry.animator == null || !entry.animator.isActiveAndEnabled || entry.animator.runtimeAnimatorController == null) continue;
            entry.animator.Rebind();
            entry.Refresh();
            foreach (var pair in boolValues) if (entry.bools.Contains(pair.Key)) entry.animator.SetBool(pair.Key, pair.Value);
        }
        Tick();
    }

    public void Play(UnitAnimationAction action)
    {
        if (dead) return;
        if (action == UnitAnimationAction.Death && BattleAftermath.Holding) { BattleAftermath.WhenSeen(() => Play(UnitAnimationAction.Death)); return; }
        if (action == UnitAnimationAction.Death)
        {
            dead = true;
            Revision++;
            LetGo();
        }
        if (action == UnitAnimationAction.Rout) SetBool(LegacyRouting, true);
        Trigger(ActionHashes[(int)action], action);
    }

    // Controllers leave the dying pose at once while they are told to stand, walk or hold a shield up, and a blow that was
    // still waiting would interrupt it. So nothing of that is left when somebody falls.
    private void LetGo()
    {
        foreach (var entry in entries)
        {
            if (entry.animator == null || entry.animator.runtimeAnimatorController == null) continue;
            entry.Refresh();
            foreach (int hash in entry.bools) entry.animator.SetBool(hash, false);
            foreach (int hash in entry.triggers) entry.animator.ResetTrigger(hash);
        }
    }

    public void TriggerLegacy(int hash)
    {
        int index = Array.IndexOf(ActionHashes, hash);
        if (index >= 0) Play((UnitAnimationAction)index);
        else if (!dead) Trigger(hash, null);
    }

    private void Trigger(int hash, UnitAnimationAction? action, bool secondaryOnly = false)
    {
        foreach (var entry in entries)
        {
            if (entry.animator == null || (secondaryOnly && entry.animator == Lead)) continue;
            if ((entry.rig == UnitAnimationRig.Mount || entry.rig == UnitAnimationRig.Mechanical) &&
                (action == UnitAnimationAction.Attack || action == UnitAnimationAction.RangedAttack || action == UnitAnimationAction.Reload))
                continue;
            entry.Refresh();
            if (entry.triggers.Contains(hash)) entry.animator.SetTrigger(hash);
            else if (action == UnitAnimationAction.RangedAttack && entry.triggers.Contains(ActionHashes[0]))
                entry.animator.SetTrigger(ActionHashes[0]);
        }
    }
}
