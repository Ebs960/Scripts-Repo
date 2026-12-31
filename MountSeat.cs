using System;
using UnityEngine;

/// <summary>
/// The saddle of a riding horse. It moves with the horse's back so that the rider seated on it moves too,
/// draws the reins from the rider's hand to the bit, and gives each horse one of several coats.
/// </summary>
[DefaultExecutionOrder(150)]
public sealed class MountSeat : MonoBehaviour, IUnitVisualPart
{
    private const int NeckPoint = 5, ReinPoints = 10;

    [Tooltip("Root of the horse model; its size gives the offsets their scale.")]
    [SerializeField] private Transform horse;
    [Tooltip("The rider is placed under this transform.")]
    [SerializeField] private Transform seat;
    [Tooltip("Bones under the withers, in the middle of the neck, and of the lower jaw.")]
    [SerializeField] private Transform withers, neck, jaw;
    [SerializeField] private Vector3 seatOffset, pommelOffset;
    [SerializeField] private Quaternion withersRest = Quaternion.identity;
    [Tooltip("How much a rider leans with the horse while it moves. He goes down with it when it falls.")]
    [SerializeField, Range(0f, 1f)] private float lean = .5f;

    [Header("Reins")]
    [SerializeField] private Vector3 leftNeck;
    [SerializeField] private Vector3 rightNeck, leftBit, rightBit;
    [SerializeField] private Material reinMaterial;
    [SerializeField, Min(.001f)] private float reinWidth = .006f;
    [SerializeField, HideInInspector] private LineRenderer[] reins = Array.Empty<LineRenderer>();

    [Header("Coat")]
    [SerializeField] private Renderer body;
    [Tooltip("One of these is picked for the first material of the body.")]
    [SerializeField] private Material[] coats = Array.Empty<Material>();
    [SerializeField, HideInInspector] private bool coatChosen;

    private static System.Random random;
    private readonly Vector3[] points = new Vector3[ReinPoints];
    private Transform hand;
    private Animator rider;

    private void Awake()
    {
        if (!coatChosen && body != null && coats.Length > 0)
        {
            coatChosen = true; // copies of this figure keep the coat
            random ??= new System.Random(Environment.TickCount);
            var materials = body.sharedMaterials;
            var coat = coats[random.Next(coats.Length)];
            if (materials.Length > 0 && coat != null)
            {
                materials[0] = coat;
                body.sharedMaterials = materials;
            }
        }
        if (reins.Length == 2 && reins[0] != null && reins[1] != null || reinMaterial == null) return;
        reins = new LineRenderer[2];
        for (int i = 0; i < 2; i++)
        {
            var line = new GameObject("Rein").AddComponent<LineRenderer>();
            line.transform.SetParent(transform, false);
            line.gameObject.layer = gameObject.layer;
            line.sharedMaterial = reinMaterial;
            line.useWorldSpace = true;
            line.positionCount = ReinPoints;
            line.generateLightingData = true;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.enabled = false;
            if (body != null) line.renderingLayerMask = body.renderingLayerMask;
            reins[i] = line;
        }
    }

    private Vector3 At(Transform bone, Vector3 offset) => bone.position + bone.rotation * (offset * Mathf.Abs(horse.lossyScale.y));

    private void LateUpdate()
    {
        if (horse == null || seat == null || withers == null) return;
        // Until the rider sits here the seat has to stay where the prefab puts it.
        bool mounted = seat.childCount > 0;
        if (mounted)
        {
            Quaternion turn = withers.rotation * Quaternion.Inverse(horse.rotation * withersRest);
            float follow = Mathf.Lerp(lean, 1f, Mathf.InverseLerp(30f, 65f, Quaternion.Angle(Quaternion.identity, turn)));
            seat.SetPositionAndRotation(At(withers, seatOffset), Quaternion.Slerp(Quaternion.identity, turn, follow) * transform.rotation);
        }
        DrawReins(mounted && (body == null || body.isVisible));
    }

    /// <summary>An archer needs both hands, so his reins are tied to the saddle.</summary>
    private Transform FindHand()
    {
        var rig = GetComponentInParent<UnitAnimationRigBinding>();
        var animator = rig != null ? rig.humanoidOrRider : null;
        if (animator == rider && (hand != null || animator == null)) return hand;
        rider = animator;
        hand = animator != null && animator.isHuman && rig.projectileWeaponHolder == null
            ? animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal) ?? animator.GetBoneTransform(HumanBodyBones.LeftHand)
            : null;
        return hand;
    }

    private void DrawReins(bool show)
    {
        if (reins.Length != 2 || neck == null || jaw == null) return;
        Vector3 start = default;
        if (show)
        {
            var holding = FindHand();
            start = holding != null ? holding.position : At(withers, pommelOffset);
        }
        float scale = Mathf.Abs(transform.lossyScale.y);
        for (int side = 0; side < 2; side++)
        {
            var line = reins[side];
            if (line == null) continue;
            if (line.enabled != show) line.enabled = show;
            if (!show) continue;
            Vector3 middle = At(neck, side == 0 ? leftNeck : rightNeck), bit = At(jaw, side == 0 ? leftBit : rightBit);
            for (int i = 0; i < ReinPoints; i++)
            {
                bool front = i >= NeckPoint;
                float t = front ? (i - NeckPoint) / (float)(ReinPoints - 1 - NeckPoint) : i / (float)NeckPoint;
                Vector3 point = front ? Vector3.Lerp(middle, bit, t) : Vector3.Lerp(start, middle, t);
                point.y -= 4f * t * (1f - t) * .02f * scale;
                points[i] = point;
            }
            line.widthMultiplier = reinWidth * scale;
            line.SetPositions(points);
        }
    }
}
