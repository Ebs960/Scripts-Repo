using System.Collections.Generic;
using UnityEngine;

/// <summary>Shared visual path sampling, acceleration, and facing for campaign and tactical movement.</summary>
internal static class UnitVisualMotion
{
    public const float CornerCut = .35f;
    public const int SamplesPerTile = 8;
    /// <summary>Time to get up to speed on a long way; a short one uses half of its length for it.</summary>
    public const float RampSeconds = .65f;
    public const float Lookahead = 1.3f;
    /// <summary>How long a body takes to swing round, and the fastest it does so in degrees a second.</summary>
    public const float TurnSeconds = .2f, FastestTurn = 300f;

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

    /// <summary>One step along the way. Setting off begins gently and grows; at the end a few steps are enough to stop.</summary>
    public static void Advance(float cruise, float acceleration, float length, float deltaTime,
        ref float speed, ref float travelled)
    {
        if (float.IsInfinity(acceleration)) speed = cruise;
        else
        {
            float reached = Mathf.Clamp01(speed / Mathf.Max(cruise, .01f));
            speed = Mathf.MoveTowards(speed, cruise, acceleration * (.35f + 2.6f * reached * (1f - reached)) * deltaTime);
            float braking = cruise * cruise / (2f * acceleration) * .4f, left = length - travelled;
            if (left < braking) speed = Mathf.Min(speed, cruise * Mathf.Max(.25f, Mathf.Sqrt(Mathf.Max(0f, left) / braking)));
        }
        travelled = Mathf.Min(length, travelled + Mathf.Max(speed, cruise * .04f) * deltaTime);
    }

    /// <summary>Nobody runs at full speed while still looking the other way.</summary>
    public static float WhileTurning(float cruise, float degreesAway) => cruise * Mathf.Lerp(1f, .3f, Mathf.InverseLerp(35f, 130f, degreesAway));

    public static Vector3 Sample(List<Vector3> points, List<float> distances, float travelled)
    {
        travelled = Mathf.Clamp(travelled, 0f, distances[distances.Count - 1]);
        for (int i = 1; i < distances.Count; i++)
            if (travelled <= distances[i])
                return Vector3.Lerp(points[i - 1], points[i],
                    Mathf.InverseLerp(distances[i - 1], distances[i], travelled));
        return points[points.Count - 1];
    }

    /// <summary>Turns toward where the way leads; the swing itself starts and ends softly. Returns the degrees still missing.</summary>
    public static float Turn(Transform visual, List<Vector3> points, List<float> distances,
        float travelled, float lookahead, ref float spin, float deltaTime)
    {
        if (visual == null || points.Count < 2) return 0f;
        Vector3 heading = Sample(points, distances, travelled + lookahead) - Sample(points, distances, travelled);
        heading.y = 0f;
        if (heading.sqrMagnitude <= .001f) return 0f;
        float wanted = Mathf.Atan2(heading.x, heading.z) * Mathf.Rad2Deg, yaw = visual.eulerAngles.y;
        if (deltaTime > 0f) yaw = Mathf.SmoothDampAngle(yaw, wanted, ref spin, TurnSeconds, FastestTurn, deltaTime);
        visual.rotation = Quaternion.Euler(0f, yaw, 0f);
        return Mathf.Abs(Mathf.DeltaAngle(yaw, wanted));
    }
}
