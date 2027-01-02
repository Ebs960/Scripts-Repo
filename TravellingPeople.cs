using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The people of a Band on the move. The Band moves their common root from tile to tile; each of them walks along by himself,
/// see CampaignMarch.
/// </summary>
public sealed class TravellingPeople : MonoBehaviour
{
    private sealed class Person
    {
        public Transform body;
        public Animator[] animators;
        public Quaternion stance; // how his model stands by itself
        public float lift;        // and how high above the ground
        public readonly CampaignMarch.Walker step = new CampaignMarch.Walker();
        public bool walking;
    }

    private const float MarchSpeed = 5f; // times the scale of the map: the pace of UnitMovementController
    private readonly List<Person> people = new List<Person>();
    private CampaignMarch march;
    private Action<Animator, bool> showWalking;
    private int planet;
    private bool placed;
    private float nextGroundCheck;

    /// <summary>Lets these figures below a common root walk by themselves. Their animations are switched through the callback.</summary>
    internal static TravellingPeople Attach(GameObject root, List<Transform> bodies, int planet, Action<Animator, bool> showWalking)
    {
        if (root == null || bodies == null || bodies.Count == 0) return null;
        var group = root.AddComponent<TravellingPeople>();
        group.planet = planet;
        group.showWalking = showWalking;
        group.march = new CampaignMarch(root.GetRuntimeId()) { led = false };
        var random = new System.Random(root.GetRuntimeId());
        float yaw = root.transform.eulerAngles.y;
        Quaternion back = Quaternion.Inverse(Quaternion.Euler(0f, yaw, 0f));
        foreach (Transform body in bodies)
        {
            var person = new Person { body = body, animators = body.GetComponentsInChildren<Animator>(true) };
            Vector3 place = back * (body.position - root.transform.position);
            person.lift = place.y;
            place.y = 0f;
            // Small differences in direction are his own; a model that was made facing elsewhere stays as it is.
            Vector3 ahead = back * body.forward;
            float turned = ahead.y * ahead.y < 0.25f ? Mathf.Atan2(ahead.x, ahead.z) * Mathf.Rad2Deg : 180f;
            if (Mathf.Abs(turned) > 50f) turned = 0f;
            person.stance = Quaternion.Inverse(Quaternion.Euler(0f, yaw + turned, 0f)) * body.rotation;
            person.step.place = place;
            person.step.restYaw = turned + ((float)random.NextDouble() * 2f - 1f) * 26f;
            person.step.marchYaw = turned * 0.3f;
            person.step.ease = Mathf.Lerp(0.45f, 0.8f, (float)random.NextDouble());
            person.step.kind = group;
            group.people.Add(person);
            group.march.walkers.Add(person.step);
        }
        return group;
    }

    /// <summary>Whether the person this animator belongs to is walking right now.</summary>
    internal bool IsWalking(Animator animator)
    {
        foreach (Person person in people)
            if (Array.IndexOf(person.animators, animator) >= 0) return person.walking;
        return false;
    }

    private void LateUpdate()
    {
        float dt = Mathf.Min(Time.deltaTime, 0.05f), yaw = transform.eulerAngles.y;
        if (dt <= 0f) return;
        Vector3 center = transform.position;
        bool first = !placed;
        if (!placed)
        {
            placed = true;
            march.Place(center, yaw);
        }
        HexMapChunkManager map = null;
        if (Time.time >= nextGroundCheck)
        {
            nextGroundCheck = Time.time + 1.7f;
            map = Map();
            march.cruise = MarchSpeed * GameManager.MapPhysicalScale;
            if (map != null) march.reach = map.VegetationHexRadius;
            march.Wake();
        }
        if (!march.Step(center, yaw, dt, false)) return;

        if (map == null) map = Map();
        float under = center.y;
        bool uneven = map != null && map.TryGetGround(center, out under);
        if (!uneven) under = center.y;
        foreach (Person person in people)
        {
            if (person.body == null) continue;
            Vector3 at = person.step.at;
            float height = under;
            at.y = CampaignMarch.Foothold(at.y, under, uneven && map.TryGetGround(at, out height) ? height : under, first ? 0f : dt);
            person.step.at = at;
            person.body.SetPositionAndRotation(at + Vector3.up * person.lift, Quaternion.Euler(0f, person.step.yaw, 0f) * person.stance);
            if (person.walking == person.step.walking) continue;
            person.walking = person.step.walking;
            foreach (Animator animator in person.animators)
                if (animator != null) showWalking?.Invoke(animator, person.walking);
        }
    }

    private HexMapChunkManager Map()
    {
        TileSystem tiles = TileSystem.GetForPlanet(planet);
        if (tiles == null) tiles = TileSystem.Instance;
        return tiles != null ? tiles.ResolveTerrainRenderer() : null;
    }
}
