using UnityEngine;

/// <summary>
/// Keeps a tool in the hands of somebody in the camp. The cultures have differently built skeletons, whose hands all point another
/// way, so the tool follows the arms: the forearm for what is held in one hand, the line from hand to hand for what takes both.
/// </summary>
public sealed class BandCampTool : MonoBehaviour
{
    private const float Palm = 0.32f; // from the wrist to the middle of the hand, in lengths of the forearm
    private const float PokerLength = 0.95f; // in metres of the camp

    private Animator holder;
    private Transform camp, rightHand, rightElbow, leftHand, leftElbow;
    private BandToolGrip grip;

    internal void Give(Animator person, BandToolGrip how, Transform inCamp)
    {
        holder = person;
        grip = how;
        camp = inCamp;
        if (person == null || !person.isHuman) { enabled = false; gameObject.SetActive(false); return; }
        rightHand = person.GetBoneTransform(HumanBodyBones.RightHand);
        rightElbow = person.GetBoneTransform(HumanBodyBones.RightLowerArm);
        leftHand = person.GetBoneTransform(HumanBodyBones.LeftHand);
        leftElbow = person.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        LateUpdate();
    }

    private void LateUpdate()
    {
        if (holder == null || rightHand == null || rightElbow == null) return;
        Vector3 arm = rightHand.position - rightElbow.position, place = rightHand.position + arm * Palm, along = arm.normalized;
        if (grip == BandToolGrip.LikeAPoker)
        {
            // Its tip stays just above the ground, in the embers.
            Vector3 up = camp.forward, flat = Vector3.ProjectOnPlane(arm, up).normalized;
            float height = Vector3.Dot(place - holder.transform.position, up), length = PokerLength * transform.lossyScale.y;
            float down = Mathf.Clamp(0.9f * height / Mathf.Max(0.0001f, length), 0f, 0.95f);
            along = flat * Mathf.Sqrt(1f - down * down) - up * down;
        }
        else if (grip == BandToolGrip.WithBothHands && leftHand != null && leftElbow != null)
        {
            Vector3 left = leftHand.position + (leftHand.position - leftElbow.position) * Palm;
            if ((place - left).sqrMagnitude > arm.sqrMagnitude * 0.01f) along = (place - left).normalized;
            place = left;
        }
        // The edge of the tool leads when it comes down in front of the body.
        Vector3 edge = Vector3.Cross(holder.transform.right, along);
        if (edge.sqrMagnitude < 0.0001f) return;
        transform.SetPositionAndRotation(place, Quaternion.LookRotation(edge, along));
    }
}
