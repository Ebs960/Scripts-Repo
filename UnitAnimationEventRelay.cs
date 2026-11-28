using UnityEngine;

/// <summary>Accepts animation events only from the explicitly assigned lead visual.</summary>
public sealed class UnitAnimationEventRelay : MonoBehaviour
{
    public BaseUnit CampaignOwner { get; set; }
    public System.Action<AnimationEvent> VisualRelease { get; set; }

    public void Anim_LoadProjectile() => CampaignOwner?.Anim_LoadProjectile();
    public void Anim_NockProjectile() => CampaignOwner?.Anim_NockProjectile();
    public void Anim_ClearLoadedProjectile() => CampaignOwner?.Anim_ClearLoadedProjectile();
    public void Anim_ReleaseProjectile(AnimationEvent animationEvent)
    {
        CampaignOwner?.Anim_ReleaseProjectile(animationEvent);
        VisualRelease?.Invoke(animationEvent);
    }
}
