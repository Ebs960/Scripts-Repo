using System.Collections.Generic;
using UnityEngine;

/// <summary>Shared visual path sampling, acceleration, and facing for campaign and tactical movement.</summary>
internal static class UnitVisualMotion
{
    public const float CornerCut = .35f;
    public const int SamplesPerTile = 8;
    public const float RampSeconds = .3f;
    public const float Lookahead = .75f;
    public const float TurnSpeed = 10f;

    public static void AppendCurve(List<Vector3> points, List<float> distances,
        Vector3 start, Vector3 control, Vector3 end, int samples)
    {
        for (int i = 1; i <= samples; i++)
        {
            float t = i / (float)samples;
            float rest = 1f - t;
            Vector3 point = i == samples ? end : rest * rest * start + 2f * rest * t * control + t * t * end;
            float distance = Vector3.Distance(points[points.Count - 1], point);
            if (distance <= .0001f) continue;
            distances.Add(distances[distances.Count - 1] + distance);
            points.Add(point);
        }
    }

    public static float Acceleration(float cruise, float length, float rampSeconds)
    {
        float ramp = Mathf.Min(rampSeconds, length / Mathf.Max(cruise, .01f) * .5f);
        return ramp > .0001f ? cruise / ramp : float.PositiveInfinity;
    }

    public static void Advance(float cruise, float acceleration, float length, float deltaTime,
        ref float speed, ref float travelled)
    {
        float targetSpeed = float.IsInfinity(acceleration)
            ? cruise : Mathf.Min(cruise, Mathf.Sqrt(2f * acceleration * (length - travelled)));
        speed = float.IsInfinity(acceleration) ? targetSpeed : Mathf.MoveTowards(speed, targetSpeed, acceleration * deltaTime);
        travelled = Mathf.Min(length, travelled + Mathf.Max(speed, cruise * .15f) * deltaTime);
    }

    public static Vector3 Sample(List<Vector3> points, List<float> distances, float travelled)
    {
        travelled = Mathf.Clamp(travelled, 0f, distances[distances.Count - 1]);
        for (int i = 1; i < distances.Count; i++)
            if (travelled <= distances[i])
                return Vector3.Lerp(points[i - 1], points[i],
                    Mathf.InverseLerp(distances[i - 1], distances[i], travelled));
        return points[points.Count - 1];
    }

    public static void Turn(Transform visual, List<Vector3> points, List<float> distances,
        float travelled, float lookahead, float turnSpeed, float deltaTime)
    {
        if (visual == null || points.Count < 2) return;
        Vector3 heading = Sample(points, distances, travelled + lookahead) - Sample(points, distances, travelled);
        heading.y = 0f;
        if (heading.sqrMagnitude > .001f)
            visual.rotation = Quaternion.Slerp(visual.rotation, Quaternion.LookRotation(heading, Vector3.up),
                1f - Mathf.Exp(-turnSpeed * deltaTime));
    }
}
