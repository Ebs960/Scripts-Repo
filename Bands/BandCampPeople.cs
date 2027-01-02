using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public enum BandToolGrip { InTheHand, LikeAPoker, WithBothHands }

/// <summary>Somebody who is busy at a building of the camp. Distances are in metres, next to people of normal height.</summary>
[Serializable]
public sealed class BandCampWorker
{
    [Tooltip("Its default state is what this person does.")]
    public RuntimeAnimatorController activity;
    [Tooltip("From the middle of the building: sideways, and toward the fire. At the fire itself only the second value counts, and a free place is looked for.")]
    public Vector2 place;
    [Tooltip("Degrees. 0 looks away from the fire, 180 at the fire. People at the fire always look into it.")]
    public float look;
    [Tooltip("For work at a certain spot of the model: place and look are then given in the frame and the units of the building's own model.")]
    public bool atModel;
    [Min(0f)] public float raised;
    [Tooltip("Something that stands on the ground in front of this person, such as a chopping block.")]
    public GameObject workplace;
    public float workplaceAhead = 0.6f;
    [Tooltip("Its long side is its Y axis, and the grip is at the origin.")]
    public GameObject tool;
    public BandToolGrip grip;
}

/// <summary>
/// The people at work in an encamped Band: one or more for each building that stands, next to the four who always sit at the fire.
/// They are copies of those four, so they look like their culture without any further setup. Decoration only, never saved.
/// </summary>
[DisallowMultipleComponent]
public sealed class BandCampPeople : MonoBehaviour
{
    public struct Post
    {
        public BandCampWorker worker;
        public Vector3 place; // the middle of the building in the frame of the camp
        public Transform model; // how its model stands there, if it has one
        public bool atFire;
    }

    private sealed class Person
    {
        public BandCampWorker worker;
        public GameObject body, workplace, tool;
        public bool atFire;
    }

    private readonly List<Person> people = new List<Person>();
    private readonly List<Animator> sitters = new List<Animator>();
    private Vector3 fire;
    private float metre = 1f;
    private bool burning;
    private int planet;

    private void OnEnable() => Weather.Changed += WeatherTurned;
    private void OnDisable() => Weather.Changed -= WeatherTurned;

    private void WeatherTurned(int onPlanet, WeatherKind kind)
    {
        if (onPlanet == planet) ShowWhoIsOut();
    }

    /// <summary>Puts one person at each post, as long as the Band has that many people.</summary>
    public void Show(List<Post> posts, Vector3 firePlace, float metreInCamp, int population, int onPlanet)
    {
        fire = firePlace;
        metre = metreInCamp;
        planet = onPlanet;
        if (sitters.Count == 0)
            sitters.AddRange(GetComponentsInChildren<Animator>(true).Where(x => x.GetComponentInChildren<SkinnedMeshRenderer>(true) != null));
        if (sitters.Count == 0) return;
        int most = Mathf.Max(0, population - sitters.Count);
        if (posts.Count > most) posts.RemoveRange(most, posts.Count - most);
        if (posts.Count == people.Count && posts.Zip(people, (post, person) => post.worker == person.worker).All(same => same)) { ShowWhoIsOut(); return; }

        foreach (var person in people)
        {
            // Switched off at once: what is destroyed still counts as part of the camp until the end of the frame.
            foreach (var thing in new[] { person.body, person.workplace, person.tool })
                if (thing != null) { thing.SetActive(false); Destroy(thing); }
        }
        people.Clear();
        List<float> taken = sitters.Select(x => AngleAtFire(transform.InverseTransformPoint(x.transform.position))).ToList();
        foreach (var post in posts) people.Add(Place(post, taken));
        ShowWhoIsOut();
    }

    /// <summary>Nobody tends a fire that is out.</summary>
    public void SetFire(bool isBurning)
    {
        burning = isBurning;
        ShowWhoIsOut();
    }

    // In a blizzard only those at the fire stay outside.
    private void ShowWhoIsOut()
    {
        bool storm = Weather.On(planet) == WeatherKind.Blizzard;
        foreach (var person in people)
        {
            bool tendsFire = person.atFire && person.worker.grip == BandToolGrip.LikeAPoker;
            bool isOut = person.atFire ? burning || !tendsFire : !storm;
            if (person.body != null && person.body.activeSelf != isOut) person.body.SetActive(isOut);
            if (person.tool != null && person.tool.activeSelf != isOut) person.tool.SetActive(isOut);
        }
    }

    private float AngleAtFire(Vector3 place) => Mathf.Repeat(Mathf.Atan2(place.y - fire.y, place.x - fire.x) * Mathf.Rad2Deg, 360f);

    /// <summary>The middle of the widest gap between those who are at the fire already.</summary>
    private static float FreeAngle(List<float> taken)
    {
        if (taken.Count == 0) return 0f;
        taken.Sort();
        float best = 0f, widest = -1f;
        for (int i = 0; i < taken.Count; i++)
        {
            float gap = i + 1 < taken.Count ? taken[i + 1] - taken[i] : taken[0] + 360f - taken[i];
            if (gap <= widest) continue;
            widest = gap;
            best = taken[i] + gap * 0.5f;
        }
        best = Mathf.Repeat(best, 360f);
        taken.Add(best);
        return best;
    }

    private Person Place(Post post, List<float> taken)
    {
        var worker = post.worker;
        Vector3 place, ahead;
        if (post.atFire)
        {
            float angle = FreeAngle(taken) * Mathf.Deg2Rad;
            Vector3 outward = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle));
            place = fire + outward * (worker.place.y * metre);
            ahead = -outward;
        }
        else if (worker.atModel && post.model != null)
        {
            Quaternion turn = post.model.localRotation;
            place = post.place + turn * Vector3.Scale(post.model.localScale, new Vector3(worker.place.x, worker.place.y));
            ahead = turn * new Vector3(Mathf.Cos(worker.look * Mathf.Deg2Rad), Mathf.Sin(worker.look * Mathf.Deg2Rad));
        }
        else
        {
            // The camp lies on its side: its own forward axis points to the sky, and the ground is X and Y.
            Vector3 outward = post.place - fire;
            outward.z = 0f;
            outward = outward.sqrMagnitude > 0.0001f ? outward.normalized : Vector3.up;
            Vector3 sideways = new Vector3(-outward.y, outward.x);
            place = post.place - outward * (worker.place.y * metre) + sideways * (worker.place.x * metre);
            float look = worker.look * Mathf.Deg2Rad;
            ahead = outward * Mathf.Cos(look) + sideways * Mathf.Sin(look);
        }
        place.z = post.place.z + worker.raised * metre;
        Quaternion facing = Quaternion.LookRotation(ahead, Vector3.forward);

        var like = sitters[people.Count % sitters.Count];
        var body = Instantiate(like.gameObject, like.transform.parent, false);
        body.name = worker.activity != null ? worker.activity.name : "Camp Worker";
        body.transform.SetParent(transform, true);
        body.transform.localPosition = place;
        body.transform.localRotation = facing;
        var animator = body.GetComponent<Animator>();
        animator.runtimeAnimatorController = worker.activity;
        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
        var actor = body.GetComponent<BandCampAmbientActor>();
        if (actor == null) body.AddComponent<BandCampAmbientActor>(); // begins by itself
        else actor.Begin();

        var person = new Person { worker = worker, body = body, atFire = post.atFire };
        if (worker.workplace != null)
        {
            person.workplace = Thing(worker.workplace, place + ahead * (worker.workplaceAhead * metre) - Vector3.forward * (worker.raised * metre));
            person.workplace.transform.localRotation = Quaternion.LookRotation(-ahead, Vector3.forward);
        }
        if (worker.tool != null)
        {
            person.tool = Thing(worker.tool, place);
            person.tool.AddComponent<BandCampTool>().Give(animator, worker.grip, transform);
        }
        return person;
    }

    private GameObject Thing(GameObject model, Vector3 place)
    {
        var thing = Instantiate(model, transform, false);
        thing.transform.localPosition = place;
        thing.transform.localScale = Vector3.one * metre;
        return thing;
    }
}
