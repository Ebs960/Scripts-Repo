using UnityEngine;

/// <summary>
/// Marks small helpers that belong to a model (turning wheels, reins, matching hooves to the ground).
/// They stay on the figures that are copied into a tactical battle.
/// </summary>
public interface IUnitVisualPart { }

/// <summary>
/// Picks walk, trot, canter or gallop from how fast the animal really moves and plays it at the pace
/// at which the feet do not slide over the ground. Other animals bring their own list of gaits.
/// </summary>
public sealed class HorseGait : MonoBehaviour, IUnitVisualPart
{
    private static readonly int GaitId = Animator.StringToHash("Gait");
    private static readonly int PaceId = Animator.StringToHash("Pace");
    private static readonly int OffsetId = Animator.StringToHash("Offset");

    private static readonly int WalkingId = Animator.StringToHash("IsWalking");
    private static readonly int ForageId = Animator.StringToHash("Forage");

    [SerializeField] private Animator animator;
    [Tooltip("Speed of each gait at normal playback, slowest first, in heights of the animal's back per second.")]
    [SerializeField] private float[] gaitSpeeds = { .727f, 1.806f, 2.75f, 5.22f };
    [Tooltip("Height of the animal's back above the ground in this object's own units.")]
    [SerializeField, Min(.01f)] private float backHeight = 1.35f;
    [Tooltip("Gait shown when the unit is told to move but has not covered any ground yet (1 walk - 4 gallop).")]
    [SerializeField, Range(1, 4)] private int startingGait = 2;
    [Tooltip("Shifts this horse's stride so that a pair does not move in lockstep.")]
    [SerializeField, Range(0f, 1f)] private float strideOffset;

    [Tooltip("A free animal starts its idle motion at a moment of its own and eats now and then while it stands.")]
    [SerializeField] private bool freeAnimal;
    [Tooltip("Starts walking when it is moved. For animals that no unit script drives.")]
    [SerializeField] private bool walksByItself;

    private Vector3 lastPosition;
    private float speed, shownGait, nextMeal, chance;
    private bool ready;

    /// <summary>The gait on show: 1 walk, 2 trot, 3 canter, 4 gallop.</summary>
    public float Gait => shownGait;

    private void OnEnable()
    {
        ready = false;
        shownGait = startingGait;
        if (!freeAnimal) return;
        // Not UnityEngine.Random: the world generator depends on its sequence.
        chance = unchecked((uint)GetInstanceID() * 2654435769u) / 4294967296f;
        strideOffset = chance;
        nextMeal = Time.time + 4f + 22f * chance;
    }

    private void Update()
    {
        if (animator == null || animator.runtimeAnimatorController == null) return;
        float dt = animator.updateMode == AnimatorUpdateMode.UnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime;
        Vector3 position = transform.position;
        float height = Mathf.Max(.01f, backHeight * Mathf.Abs(transform.lossyScale.y));
        if (!ready)
        {
            ready = true;
            lastPosition = position;
            speed = 0f;
        }
        if (dt <= 0f) return;

        Vector3 step = position - lastPosition;
        step.y = 0f;
        lastPosition = position;
        // Jumps (placing a unit, the map wrapping round) are not strides.
        if (step.sqrMagnitude < 4f * height * height)
            speed = Mathf.Lerp(speed, step.magnitude / dt, 1f - Mathf.Exp(-10f * dt));

        float relative = speed / height;
        int gait = startingGait;
        float pace = 1f;
        if (relative > .2f)
        {
            gait = 1;
            // A little slack keeps the horse from switching back and forth between two gaits.
            while (gait < gaitSpeeds.Length && relative > Mathf.Sqrt(gaitSpeeds[gait - 1] * gaitSpeeds[gait]) * (shownGait > gait + .5f ? .92f : 1.04f)) gait++;
            pace = Mathf.Clamp(relative / Mathf.Max(.01f, gaitSpeeds[gait - 1]), .55f, 1.6f) / Mathf.Max(.1f, animator.speed);
        }
        if (walksByItself) animator.SetBool(WalkingId, relative > .2f);
        if (freeAnimal && Time.time > nextMeal)
        {
            chance = Mathf.Repeat(chance * 7.13f + .317f, 1f);
            nextMeal = Time.time + 9f + 24f * chance;
            if (relative < .05f && !animator.GetBool(WalkingId)) animator.SetTrigger(ForageId);
        }
        shownGait = Mathf.MoveTowards(shownGait, gait, 5f * dt);
        animator.SetFloat(GaitId, shownGait);
        animator.SetFloat(PaceId, pace);
        animator.SetFloat(OffsetId, strideOffset);
    }
}
