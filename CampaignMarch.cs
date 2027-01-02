using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The people of an army, a Band or a herd on their way across the campaign map. Everybody walks by himself: he sets off when
/// it is his turn, follows the trail the leader has made instead of swinging round with him, has a pace of his own, makes room
/// for the others and looks where he goes. At the end everybody takes the nearest free place and turns round there.
/// Only numbers in here: whoever uses it puts the figures where their walkers are.
/// </summary>
internal sealed class CampaignMarch
{
    internal sealed class Walker
    {
        /// <summary>His place in the formation: x to the right of the leader, z ahead of him.</summary>
        public Vector3 place;
        /// <summary>How far he looks past the direction of the others while he stands and while he marches.</summary>
        public float restYaw, marchYaw;
        /// <summary>0 for a drilled soldier, 1 for an animal that strolls along.</summary>
        public float ease;
        /// <summary>Only walkers of the same kind change places with each other.</summary>
        public object kind;
        /// <summary>He has fallen and stays where he lies.</summary>
        public bool gone;

        public Vector3 at, speed;
        public float yaw;
        public bool walking;

        internal float spin, hold, rest, pace, beat;
        internal bool busy;
    }

    private const float TrailStep = 0.14f;
    private const int TrailLength = 60;

    public readonly List<Walker> walkers = new List<Walker>();
    /// <summary>The usual speed of an army on this map.</summary>
    public float cruise = 6.75f;
    /// <summary>Somebody set down further away than this did not walk there.</summary>
    public float reach = 3.9f;
    /// <summary>Ships and aircraft do not turn on the spot.</summary>
    public bool onFoot = true;
    /// <summary>Whether somebody stands in the middle himself who is not one of the walkers.</summary>
    public bool led = true;

    private readonly List<Vector3> trail = new List<Vector3>(); // where the leader has been, the newest last
    private readonly System.Random random;
    private Vector3 center, stoodAt, firstWay;
    private float heading, headingSpin, seenYaw, leaderSpeed, sinceStep, clock, elbow;
    private bool marching, settled, wasAlert;

    public CampaignMarch(int seed) => random = new System.Random(seed);

    public void Clear() => walkers.Clear();

    private float Any() => (float)random.NextDouble();

    private static Vector3 Ahead(float yaw) => new Vector3(Mathf.Sin(yaw * Mathf.Deg2Rad), 0f, Mathf.Cos(yaw * Mathf.Deg2Rad));
    private static Vector3 Right(Vector3 ahead) => new Vector3(ahead.z, 0f, -ahead.x);
    private static float YawOf(Vector3 way) => Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg;

    private Vector3 Spot(Walker walker)
    {
        Vector3 ahead = Ahead(heading);
        return center + ahead * walker.place.z + Right(ahead) * walker.place.x;
    }

    /// <summary>
    /// How high somebody stands: on the ground under his own feet, never far above or below the ground under the leader, because
    /// whoever walks at the edge of the group can come past a cliff. He climbs a step instead of popping up on it.
    /// </summary>
    public static float Foothold(float now, float underLeader, float underHim, float seconds)
    {
        float wanted = underLeader + Mathf.Clamp(underHim - underLeader, -2.2f, 2.2f);
        return seconds <= 0f || Mathf.Abs(wanted - now) > 6f ? wanted : Mathf.Lerp(now, wanted, 1f - Mathf.Exp(-13f * seconds));
    }

    /// <summary>Everybody is on his place at once.</summary>
    public void Place(Vector3 at, float yaw)
    {
        center = stoodAt = at;
        heading = seenYaw = yaw;
        headingSpin = leaderSpeed = 0f;
        marching = settled = false;
        trail.Clear();
        float nearest = 1.1f;
        for (int i = 0; i < walkers.Count; i++)
        {
            Walker walker = walkers[i];
            walker.pace = Mathf.Lerp(0.95f, 1.07f, Any());
            walker.beat = Any() * 60f;
            Join(walker);
            if (led) nearest = Mathf.Min(nearest, Flat(walker.place).magnitude);
            for (int j = 0; j < i; j++) nearest = Mathf.Min(nearest, Flat(walker.place - walkers[j].place).magnitude);
        }
        elbow = Mathf.Max(0.12f, nearest * 0.8f);
    }

    /// <summary>He stands on his place as if he had always been there.</summary>
    public void Join(Walker walker)
    {
        walker.at = Spot(walker);
        walker.speed = Vector3.zero;
        walker.yaw = seenYaw + walker.restYaw;
        walker.spin = walker.hold = walker.rest = 0f;
        walker.busy = false;
        settled = false;
    }

    /// <summary>Looks at everybody again, even if nobody has moved.</summary>
    public void Wake() => settled = false;

    private static Vector3 Flat(Vector3 way) => new Vector3(way.x, 0f, way.z);

    /// <summary>
    /// Moves everybody on. The leader is at a place and looks in a direction. False when nobody had anything to do.
    /// </summary>
    public bool Step(Vector3 now, float yaw, float seconds, bool alert)
    {
        Vector3 step = Flat(now - center);
        float way = step.magnitude;
        if (way > reach * 0.9f)
        {   // set down elsewhere, or seen on the other side of the round world
            for (int i = 0; i < walkers.Count; i++) walkers[i].at += step;
            for (int i = 0; i < trail.Count; i++) trail[i] += step;
            stoodAt += step;
            way = 0f;
            settled = false;
        }
        center = now;
        if (way > 1e-4f || Mathf.Abs(Mathf.DeltaAngle(yaw, seenYaw)) > 0.05f || alert != wasAlert) settled = false;
        seenYaw = yaw;
        wasAlert = alert;
        if (settled) return false;

        clock += seconds;
        leaderSpeed = Mathf.Lerp(leaderSpeed, way / seconds, 1f - Mathf.Exp(-16f * seconds));
        sinceStep = way > cruise * 0.012f * seconds ? 0f : sinceStep + seconds;
        if (!marching)
        {
            Vector3 left = Flat(now - stoodAt);
            if (left.magnitude > 0.16f) SetOff(YawOf(left));
        }
        else if (sinceStep > 0.08f) Halt(yaw);
        else if (way > 1e-4f)
        {   // a new order on the way can lead straight back
            PointOnTrail(0.3f * reach, yaw, out Vector3 came);
            if (Mathf.Abs(Mathf.DeltaAngle(YawOf(step), YawOf(came))) > 95f) SetOff(YawOf(step));
        }
        if (marching)
        {
            if (trail.Count == 0 || Flat(center - trail[trail.Count - 1]).sqrMagnitude > TrailStep * TrailStep) trail.Add(center);
            if (trail.Count > TrailLength) trail.RemoveAt(0);
        }
        else if (Mathf.Abs(Mathf.DeltaAngle(heading, yaw)) > 32f)
        {
            heading = yaw;
            headingSpin = 0f;
            Deal();
            foreach (Walker walker in walkers) walker.hold = Any() * (0.08f + 0.3f * walker.ease);
        }
        else heading = Mathf.SmoothDampAngle(heading, yaw, ref headingSpin, 0.35f, 220f, seconds);

        bool still = !marching && Mathf.Abs(Mathf.DeltaAngle(heading, yaw)) < 0.2f;
        for (int i = 0; i < walkers.Count; i++)
            if (!walkers[i].gone && !Move(walkers[i], yaw, seconds, alert)) still = false;
        if (still)
        {
            settled = true;
            stoodAt = center;
        }
        return true;
    }

    // True when he stands where he wants to stand and looks where he wants to look.
    private bool Move(Walker walker, float yaw, float seconds, bool alert)
    {
        Vector3 along = Vector3.zero, target = marching ? OnTheWay(walker, yaw, out along) : Spot(walker);
        Vector3 miss = Flat(target - walker.at), want = Vector3.zero;
        float far = miss.magnitude;
        if (walker.hold > 0f)
        {
            walker.hold -= seconds;
            if (marching && led) want = StepAside(walker) * cruise; // the leader comes through
        }
        else if (marching)
            want = Vector3.ClampMagnitude(along * leaderSpeed + miss * ((3.4f - 1.2f * walker.ease) * walker.pace), cruise * (far > 1.3f ? 1.65f : 1.35f) * walker.pace);
        else
        {
            // Nobody shuffles about for the width of a hand.
            if (!walker.busy) walker.busy = far > 0.13f;
            if (walker.busy)
            {
                float fast = Mathf.Min(cruise * walker.pace, Mathf.Max(cruise * 0.16f, Mathf.Sqrt(far * cruise * 4.5f)));
                if (far <= fast * seconds + 0.01f)
                {
                    walker.at = new Vector3(target.x, walker.at.y, target.z);
                    walker.speed = Vector3.zero;
                    walker.busy = false;
                }
                else want = miss * (fast / far);
            }
        }

        float wished = want.magnitude;
        if (wished > cruise * 0.05f)
        {
            // Nobody runs at full speed while he still looks the other way.
            if (onFoot) want *= Mathf.Lerp(1f, 0.2f, Mathf.InverseLerp(40f, 140f, Mathf.Abs(Mathf.DeltaAngle(walker.yaw, YawOf(want)))));
            want += Room(walker) * wished;
            if (marching && led) want += StepAside(walker) * cruise;
        }
        float change = cruise * seconds / (want.sqrMagnitude > walker.speed.sqrMagnitude ? 0.2f + 0.14f * walker.ease : 0.13f);
        walker.speed = Vector3.MoveTowards(walker.speed, want, change);
        walker.at += walker.speed * seconds;

        float pace = walker.speed.magnitude;
        bool walking = pace > cruise * (walker.walking ? 0.1f : 0.17f);
        if (walker.walking && !walking) walker.rest = Any() * (0.1f + 0.45f * walker.ease); // he catches his breath before he turns round
        walker.walking = walking;
        if (walker.rest > 0f) walker.rest -= seconds;

        float wanted, slow;
        if (walking && (onFoot || pace > cruise * 0.35f))
        {
            wanted = YawOf(walker.speed) + walker.marchYaw * 0.4f;
            slow = onFoot ? 0.1f + 0.06f * walker.ease : 0.3f;
        }
        else if (marching && walker.hold > 0f)
        {
            wanted = walker.hold < 0.12f ? heading : walker.yaw; // he looks up and sees the others leave
            slow = 0.12f;
        }
        else
        {
            wanted = walker.rest > 0f ? walker.yaw : yaw + (alert || marching ? walker.marchYaw : walker.restYaw);
            slow = onFoot ? alert ? 0.16f + 0.1f * walker.ease : 0.17f + 0.22f * walker.ease : 0.4f;
        }
        walker.yaw = Mathf.SmoothDampAngle(walker.yaw, wanted, ref walker.spin, slow, 620f, seconds);
        return !walking && !walker.busy && walker.hold <= 0f && walker.rest <= 0f && pace < 0.01f && Mathf.Abs(Mathf.DeltaAngle(walker.yaw, wanted)) < 0.4f;
    }

    // His place in the column: as far behind the leader as in the formation, measured along the way the leader took.
    private Vector3 OnTheWay(Walker walker, float yaw, out Vector3 along)
    {
        float free = 0.05f + 0.2f * walker.ease, time = clock * (0.8f + 0.5f * walker.pace) + walker.beat;
        float side = walker.place.x + free * (Mathf.Sin(time * 1.3f) + 0.5f * Mathf.Sin(time * 2.9f + 1f));
        float back = -walker.place.z + free * (Mathf.Sin(time * 0.9f + 2f) + 0.4f * Mathf.Sin(time * 2.3f));
        Vector3 spot = Trail(back, yaw, out Vector3 here, out along);
        return spot + Right(along.sqrMagnitude > 0f ? along : here) * side;
    }

    private Vector3 Trail(float back, float yaw, out Vector3 here, out Vector3 along)
    {
        Vector3 spot = PointOnTrail(back, yaw, out here);
        along = Flat(PointOnTrail(back - 0.35f, yaw, out _) - PointOnTrail(back + 0.35f, yaw, out _));
        along = along.sqrMagnitude > 1e-4f ? along.normalized : here;
        return spot;
    }

    private Vector3 PointOnTrail(float back, float yaw, out Vector3 direction)
    {
        direction = Ahead(yaw);
        if (back <= 0f) return center - direction * back;
        Vector3 from = center;
        for (int i = trail.Count - 1; i >= 0; i--)
        {
            Vector3 piece = Flat(from - trail[i]);
            float length = piece.magnitude;
            if (length > 1e-4f)
            {
                direction = piece / length;
                if (length >= back) return from - direction * back;
                back -= length;
            }
            from = trail[i];
        }
        direction = firstWay;
        return from - firstWay * back;
    }

    // Everybody near him pushes him aside a little.
    private Vector3 Room(Walker walker)
    {
        Vector3 push = Vector3.zero;
        if (led && !marching) Add(center);
        for (int i = 0; i < walkers.Count; i++)
            if (walkers[i] != walker && !walkers[i].gone) Add(walkers[i].at);
        return Vector3.ClampMagnitude(push, 0.95f);

        void Add(Vector3 other)
        {
            Vector3 away = Flat(walker.at - other);
            float gap = away.magnitude;
            if (gap < elbow && gap > 1e-4f) push += away * ((1f - gap / elbow) * 1.6f / gap);
        }
    }

    // Out of the way of the leader, to the side on which he belongs.
    private Vector3 StepAside(Walker walker)
    {
        Vector3 way = Ahead(heading), right = Right(way), from = Flat(walker.at - center);
        float ahead = Vector3.Dot(from, way), side = Vector3.Dot(from, right), wide = elbow * 1.15f;
        if (ahead < -elbow || ahead > elbow * 3f || Mathf.Abs(side) >= wide) return Vector3.zero;
        float to = Mathf.Abs(side) > 0.06f ? Mathf.Sign(side) : walker.place.x < 0f ? -1f : 1f;
        return right * (to * 0.75f * (1f - Mathf.Abs(side) / wide));
    }

    private void SetOff(float direction)
    {
        trail.Clear();
        trail.Add(stoodAt = marching ? center : stoodAt);
        firstWay = Ahead(direction);
        bool turns = Mathf.Abs(Mathf.DeltaAngle(heading, direction)) > 22f;
        heading = direction;
        if (turns) Deal();
        float deep = 0.3f;
        foreach (Walker walker in walkers) deep = Mathf.Max(deep, Mathf.Abs(walker.place.z));
        if (!marching)
            foreach (Walker walker in walkers) // the front goes first, and nobody in step with his neighbor
                walker.hold = (0.5f - 0.5f * walker.place.z / deep) * 0.2f + Any() * (0.07f + 0.22f * walker.ease);
        marching = true;
        sinceStep = 0f;
    }

    private void Halt(float yaw)
    {
        marching = false;
        heading = yaw;
        headingSpin = leaderSpeed = 0f;
        stoodAt = center;
        trail.Clear();
        Deal();
        foreach (Walker walker in walkers) walker.busy = true;
    }

    // Walkers of one kind are alike, so whoever is nearest takes a place. Changing pairs until nobody gains is enough for so few.
    private void Deal()
    {
        Vector3 ahead = Ahead(heading), right = Right(ahead);
        float Way(Walker walker, Vector3 place) => Flat(center + ahead * place.z + right * place.x - walker.at).sqrMagnitude;
        for (int round = 0; round < 4; round++)
        {
            bool changed = false;
            for (int i = 0; i < walkers.Count; i++)
                for (int j = i + 1; j < walkers.Count; j++)
                {
                    Walker a = walkers[i], b = walkers[j];
                    if (!Equals(a.kind, b.kind) || Way(a, b.place) + Way(b, a.place) >= Way(a, a.place) + Way(b, b.place) - 0.01f) continue;
                    (a.place, b.place) = (b.place, a.place);
                    changed = true;
                }
            if (!changed) break;
        }
    }
}
