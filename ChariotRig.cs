using System;
using UnityEngine;

/// <summary>
/// Everything on a chariot that has to move by itself: the wheels roll with the ground, the yoke rests on
/// the horses' withers and lifts the pole, and the reins run from the driver's hands to the bits.
/// </summary>
[DefaultExecutionOrder(200)]
public sealed class ChariotRig : MonoBehaviour, IUnitVisualPart
{
    private const int ReinPoints = 13;

    [Serializable]
    private struct Horse
    {
        [Tooltip("Root of the horse model; its size gives the offsets their scale.")]
        public Transform root;
        [Tooltip("Bone below the withers and bone of the lower jaw.")]
        public Transform withers, jaw;
    }

    [Header("Car")]
    [SerializeField] private Transform body;
    [SerializeField] private Transform yoke, leftWheel, rightWheel;
    [SerializeField, Min(.01f)] private float wheelRadius = .3f;
    [Tooltip("How much the car shakes on rough ground, in the chariot's own units.")]
    [SerializeField, Min(0f)] private float shake = .007f;

    [Header("Team")]
    [SerializeField] private Horse[] team = Array.Empty<Horse>();
    [Tooltip("Where the yoke lies on a standing horse, above the ground.")]
    [SerializeField] private float padHeight = .78f;
    [SerializeField] private Vector3 padOffset;
    [Tooltip("Rein ring on the pad and end of the bit, on the horse's left side; the right side is mirrored.")]
    [SerializeField] private Vector3 leftRing, rightRing, leftBit, rightBit;

    [Header("Reins")]
    [SerializeField] private Transform leftHand;
    [SerializeField] private Transform rightHand;
    [SerializeField] private Material reinMaterial;
    [SerializeField, Min(.001f)] private float reinWidth = .011f;
    [SerializeField] private float reinSag = .05f;
    [SerializeField, HideInInspector] private LineRenderer[] reins = Array.Empty<LineRenderer>();

    private readonly Vector3[] points = new Vector3[ReinPoints];
    private Renderer bodyRenderer;
    private Vector3 bodyRest, yokeRest, lastPosition;
    private float rolled, moving, shakeTime;
    private bool ready;

    private void Awake()
    {
        if (body != null)
        {
            bodyRest = body.localPosition;
            bodyRenderer = body.GetComponent<Renderer>();
        }
        if (yoke != null) yokeRest = yoke.localPosition;
        CreateReins();
    }

    private void OnEnable() => ready = false;

    private void CreateReins()
    {
        int count = team.Length * 2;
        if (reins != null && reins.Length == count && Array.TrueForAll(reins, rein => rein != null)) return;
        if (leftHand == null || rightHand == null || reinMaterial == null) return;
        reins = new LineRenderer[count];
        for (int i = 0; i < count; i++)
        {
            var line = new GameObject("Rein").AddComponent<LineRenderer>();
            line.transform.SetParent(transform, false);
            line.gameObject.layer = gameObject.layer;
            line.sharedMaterial = reinMaterial;
            line.useWorldSpace = true;
            line.positionCount = ReinPoints;
            line.generateLightingData = true;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (bodyRenderer != null) line.renderingLayerMask = bodyRenderer.renderingLayerMask;
            reins[i] = line;
        }
    }

    private void LateUpdate()
    {
        float scale = Mathf.Max(.0001f, Mathf.Abs(transform.lossyScale.z));
        Vector3 position = transform.position;
        if (!ready)
        {
            ready = true;
            lastPosition = position;
        }
        Vector3 step = position - lastPosition;
        lastPosition = position;
        float forward = Vector3.Dot(step, transform.forward) / scale;
        // Jumps (placing the unit, the map wrapping round) do not turn the wheels.
        if (Mathf.Abs(forward) > 1.5f) forward = 0f;
        rolled = Mathf.Repeat(rolled + forward / wheelRadius * Mathf.Rad2Deg, 360f);
        float dt = Time.unscaledDeltaTime;
        moving = Mathf.MoveTowards(moving, Mathf.Abs(forward) > .0005f ? 1f : 0f, 4f * dt);
        shakeTime += dt * moving;

        bool visible = bodyRenderer == null || bodyRenderer.isVisible;
        if (visible)
        {
            Roll(leftWheel, 0f);
            Roll(rightWheel, 11f);
            PlaceYoke();
        }
        DrawReins(visible, scale);
    }

    private void Roll(Transform wheel, float offset)
    {
        if (wheel != null) wheel.localRotation = Quaternion.Euler(rolled + offset, 0f, 0f);
    }

    private static Vector3 At(Transform bone, Vector3 offset, Transform root) =>
        bone.position + bone.rotation * (offset * Mathf.Abs(root.lossyScale.y));

    private void PlaceYoke()
    {
        float lift = 0f, tilt = 0f;
        if (team.Length == 2 && team[0].withers != null && team[1].withers != null)
        {
            Vector3 a = transform.InverseTransformPoint(At(team[0].withers, padOffset, team[0].root));
            Vector3 b = transform.InverseTransformPoint(At(team[1].withers, padOffset, team[1].root));
            // A fallen horse does not pull the pole into the ground.
            float first = Mathf.Clamp(a.y - padHeight, -.12f, .12f), second = Mathf.Clamp(b.y - padHeight, -.12f, .12f);
            lift = (first + second) * .5f;
            tilt = Mathf.Atan2(second - first, Mathf.Max(.05f, b.x - a.x)) * Mathf.Rad2Deg;
        }
        if (yoke != null)
        {
            yoke.localPosition = yokeRest + Vector3.up * lift;
            yoke.localRotation = Quaternion.Euler(0f, 0f, tilt);
        }
        if (body == null) return;
        float jolt = (Mathf.PerlinNoise(shakeTime * 9f, .3f) - .5f) * 2f * shake * moving;
        float sway = (Mathf.PerlinNoise(shakeTime * 5f, 7.1f) - .5f) * 140f * shake * moving;
        float reach = yoke != null ? Mathf.Max(.1f, yokeRest.z - bodyRest.z) : 1f;
        body.localPosition = bodyRest + Vector3.up * jolt;
        body.localRotation = Quaternion.Euler(-Mathf.Atan2(lift, reach) * Mathf.Rad2Deg, 0f, sway);
    }

    private void DrawReins(bool visible, float scale)
    {
        if (reins == null || reins.Length != team.Length * 2 || leftHand == null || rightHand == null) return;
        for (int i = 0; i < team.Length; i++)
        {
            var horse = team[i];
            for (int side = 0; side < 2; side++)
            {
                var line = reins[i * 2 + side];
                if (line == null) continue;
                bool show = visible && horse.root != null && horse.withers != null && horse.jaw != null;
                if (line.enabled != show) line.enabled = show;
                if (!show) continue;
                Vector3 hand = (side == 0 ? leftHand : rightHand).position;
                Vector3 ring = At(horse.withers, side == 0 ? leftRing : rightRing, horse.root);
                Vector3 bit = At(horse.jaw, side == 0 ? leftBit : rightBit, horse.root);
                const int split = 8;
                for (int p = 0; p < ReinPoints; p++)
                {
                    bool front = p >= split;
                    float t = front ? (p - split) / (float)(ReinPoints - 1 - split) : p / (float)split;
                    Vector3 point = front ? Vector3.Lerp(ring, bit, t) : Vector3.Lerp(hand, ring, t);
                    point.y -= 4f * t * (1f - t) * reinSag * scale * (front ? .5f : 1f);
                    points[p] = point;
                }
                line.widthMultiplier = reinWidth * scale;
                line.SetPositions(points);
            }
        }
    }
}
