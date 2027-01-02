using UnityEngine;

/// <summary>One visual-only camp inhabitant. It initializes once whenever its camp appears.</summary>
public sealed class BandCampAmbientActor : MonoBehaviour
{
    [SerializeField] private Animator animator;
    [SerializeField] private Vector2 speedRange = new Vector2(.95f, 1.05f);

    private const float BlendSeconds = .4f;
    private int activity;
    private float length, againAt = float.PositiveInfinity;

    private void OnEnable() => Begin();

    /// <summary>Starts the default state of the controller somewhere in its middle, so that nobody moves in step.</summary>
    public void Begin()
    {
        againAt = float.PositiveInfinity;
        if (animator == null) animator = GetComponent<Animator>();
        if (animator == null)
        {
            Debug.LogWarning($"[BandCampAmbientActor] '{name}' has no Animator; the camp remains usable.", this);
            return;
        }
        if (animator.runtimeAnimatorController == null || !animator.isActiveAndEnabled) return;

        animator.speed = Random.Range(Mathf.Min(speedRange.x, speedRange.y), Mathf.Max(speedRange.x, speedRange.y));

        // Evaluate the controller's default state, then offset its loop without relying on a state name.
        animator.Update(0f);
        activity = animator.GetCurrentAnimatorStateInfo(0).fullPathHash;
        float from = Random.value;
        animator.Play(activity, 0, from);

        // Clips that were not imported as loops would stop after one time. They are started over with a soft change.
        var clips = animator.GetCurrentAnimatorClipInfo(0);
        if (clips.Length == 0 || clips[0].clip == null || clips[0].clip.isLooping) return;
        length = clips[0].clip.length / Mathf.Max(.01f, animator.speed);
        againAt = Time.time + Mathf.Max(.1f, length * (1f - from) - BlendSeconds);
    }

    private void Update()
    {
        if (Time.time < againAt) return;
        animator.CrossFadeInFixedTime(activity, BlendSeconds, 0, 0f);
        againAt = Time.time + Mathf.Max(BlendSeconds * 2f, length - BlendSeconds);
    }
}
