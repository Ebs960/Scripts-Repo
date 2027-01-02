using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>Semantic attachment points supplied by every culture-specific camp prefab.</summary>
public enum BandStructureVisualSlot
{
    Generic = 0,
    ForagingTent = 1,
    StoryCircle = 2,
    BurialPit = 3,
    StonePile = 4,
    ToolMaker = 5,
    FishingTent = 6,
    Shelter = 7, // not a single place: the homes of the camp
    TrappersHut = 8,
    WoodStockpile = 9
}

[Serializable]
public sealed class BandStructureVisualSocket
{
    public BandStructureVisualSlot slot;
    public Transform anchor;
    [Tooltip("Lower values are used first when a camp has multiple sockets of the same type.")]
    public int priority;
}

/// <summary>
/// Prefab-facing contract for a Band's encamped visual. It contains presentation only;
/// completed structures remain owned by Band.builtStructures.
/// </summary>
public sealed class BandCampVisual : MonoBehaviour
{
    [SerializeField] private List<BandStructureVisualSocket> structureSockets = new List<BandStructureVisualSocket>();
    [Header("Technology visuals")]
    [SerializeField, Tooltip("The complete campfire hierarchy. It must include every fire-only prop and start inactive.")]
    private Transform fireRoot;

    /// <summary>One place where people sleep: on furs, in a hut (the Lean-To of every culture) or in an advanced tent.</summary>
    private sealed class Home
    {
        public GameObject hut; // stands in the camp prefab of the culture
        public Vector3 place;
        public GameObject other; // the furs or the tent, whichever is shown instead of the hut
    }

    private const int PeoplePerHome = 15, MostHomes = 5;
    private const float ModelScale = .165f; // the camp models made in metres, next to people of about 60 centimetres
    private const float DesignedTileRadius = 3.88f; // the tiles of a standard map, from the middle to a corner

    // Seen from the fire, which stands in the middle of the tile: degrees and distance. A camp with everything in it fills the tile
    // almost to its edge, so whoever adds something here has to check that it still fits for every culture.
    private static readonly (float angle, float distance)[] HomePlaces = { (25f, .88f), (172f, .88f), (-40f, .90f), (98f, .90f), (-112f, .92f) };
    private static readonly (BandStructureVisualSlot slot, float angle, float distance)[] BuildingPlaces =
    {
        (BandStructureVisualSlot.ForagingTent, -76f, 1.33f),
        (BandStructureVisualSlot.FishingTent, 210f, 1.33f),
        (BandStructureVisualSlot.ToolMaker, 61f, 1.34f),
        (BandStructureVisualSlot.StonePile, 61f, .74f),
        (BandStructureVisualSlot.BurialPit, 134f, 1.33f),
        (BandStructureVisualSlot.TrappersHut, -8f, 1.31f),
        (BandStructureVisualSlot.WoodStockpile, 134f, .85f),
    };

    private readonly Dictionary<Transform, Vector3> flames = new Dictionary<Transform, Vector3>();
    private List<Home> homes;
    private GameObject shownHome;
    private int shownHomes = -1;
    private bool missingFireRootWarningLogged;

    private Vector3 FirePlace
    {
        get
        {
            var socket = structureSockets.FirstOrDefault(x => x != null && x.slot == BandStructureVisualSlot.StoryCircle && x.anchor != null);
            return socket != null ? socket.anchor.localPosition : Vector3.zero;
        }
    }

    private Vector3 Around(float angle, float distance) =>
        FirePlace + new Vector3(Mathf.Cos(angle * Mathf.Deg2Rad), Mathf.Sin(angle * Mathf.Deg2Rad)) * distance;

    /// <summary>Puts the camp on its tile: the fire in the middle, its corners toward those of the tile, and smaller where the tiles are smaller.</summary>
    public void FitToTile(float tileRadius)
    {
        if (tileRadius > .01f) transform.localScale *= Mathf.Min(1f, tileRadius / DesignedTileRadius);
        // The camp lies on its side, so its own forward axis points to the sky. It takes over the way the Band faced in steps of a sixth of a turn.
        float turned = transform.parent != null ? transform.parent.eulerAngles.y : 0f;
        transform.RotateAround(transform.position, Vector3.up, Mathf.Round(turned / 60f) * 60f - turned);
        transform.position -= transform.TransformVector(FirePlace);
    }

    /// <summary>The camp models stand upright although the camp itself lies on its side, and look at the fire.</summary>
    private Quaternion FacingTheFire(Vector3 place)
    {
        Vector3 way = FirePlace - place;
        way.z = 0f;
        return Quaternion.LookRotation(way.sqrMagnitude > .0001f ? way.normalized : Vector3.up, Vector3.forward);
    }

    /// <summary>How far something has to turn to keep looking at the fire when it goes from one place to another.</summary>
    private float TurnBetween(Vector3 from, Vector3 to)
    {
        from -= FirePlace;
        to -= FirePlace;
        return Mathf.DeltaAngle(Mathf.Atan2(from.y, from.x) * Mathf.Rad2Deg, Mathf.Atan2(to.y, to.x) * Mathf.Rad2Deg);
    }

    private void ArrangeCamp()
    {
        if (homes != null) return;
        homes = HomePlaces.Select(x => new Home { place = Around(x.angle, x.distance) }).ToList();
        foreach (Transform child in transform)
        {
            // What stands in a camp and is neither its fire nor its people nor a place for a building is a hut.
            if (!child.gameObject.activeSelf || child == fireRoot || structureSockets.Any(x => x != null && x.anchor == child) ||
                child.GetComponentInChildren<MeshRenderer>() == null || child.GetComponentInChildren<Animator>() != null ||
                child.GetComponentInChildren<SkinnedMeshRenderer>() != null || child.GetComponentInChildren<ParticleSystem>() != null) continue;
            // The first three places lie in the directions in which the huts stand in the prefabs.
            Vector3 from = CentreOf(child.gameObject);
            var home = homes.Take(3).Where(x => x.hut == null).OrderBy(x => (x.place - from).sqrMagnitude).FirstOrDefault();
            if (home == null) { child.gameObject.SetActive(false); continue; }
            home.hut = child.gameObject;
            MoveHut(child.gameObject, home.place);
        }
        foreach (var place in BuildingPlaces)
        {
            Vector3 to = Around(place.angle, place.distance);
            var anchor = structureSockets.FirstOrDefault(x => x != null && x.slot == place.slot && x.anchor != null)?.anchor;
            if (anchor != null)
            {
                // Which way a model looks is set in the prefab. It stays the same seen from the fire.
                anchor.localRotation = Quaternion.AngleAxis(TurnBetween(anchor.localPosition, to), Vector3.forward) * anchor.localRotation;
                anchor.localPosition = to;
                continue;
            }
            anchor = new GameObject(place.slot + " Anchor").transform;
            anchor.SetParent(transform, false);
            anchor.localPosition = to;
            anchor.localRotation = FacingTheFire(to);
            anchor.localScale = Vector3.one * ModelScale;
            structureSockets.Add(new BandStructureVisualSocket { slot = place.slot, anchor = anchor });
        }
    }

    private void MoveHut(GameObject hut, Vector3 to)
    {
        Vector3 from = CentreOf(hut);
        hut.transform.localRotation = Quaternion.AngleAxis(TurnBetween(from, to), Vector3.forward) * hut.transform.localRotation;
        hut.transform.localPosition += to - CentreOf(hut);
    }

    private Vector3 CentreOf(GameObject thing)
    {
        // Measured in the frame of the camp, which may itself stand turned in the world.
        Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
        foreach (var filter in thing.GetComponentsInChildren<MeshFilter>())
        {
            if (filter.sharedMesh == null) continue;
            var bounds = filter.sharedMesh.bounds;
            var toCamp = transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            for (int i = 0; i < 8; i++)
            {
                var corner = bounds.center + Vector3.Scale(bounds.extents, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                corner = toCamp.MultiplyPoint3x4(corner);
                min = Vector3.Min(min, corner);
                max = Vector3.Max(max, corner);
            }
        }
        if (min.x > max.x) return new Vector3(thing.transform.localPosition.x, thing.transform.localPosition.y, 0f);
        var centre = (min + max) * .5f;
        centre.z = 0f;
        return centre;
    }

    /// <summary>Shows one home for every fifteen people. Without a model they live in the huts of their culture, which are its Lean-Tos.</summary>
    public void ShowHomes(int people, GameObject model)
    {
        int count = Mathf.Clamp(Mathf.CeilToInt(people / (float)PeoplePerHome), 1, MostHomes);
        if (count == shownHomes && shownHome == model) return;
        ArrangeCamp();
        bool changed = shownHome != model;
        shownHomes = count;
        shownHome = model;
        for (int i = 0; i < homes.Count; i++)
        {
            var home = homes[i];
            bool lived = i < count;
            if (changed && home.other != null) { Destroy(home.other); home.other = null; }
            if (lived && model != null && home.other == null)
            {
                home.other = Instantiate(model, transform, false);
                home.other.transform.localPosition = home.place;
                home.other.transform.localRotation = FacingTheFire(home.place);
                home.other.transform.localScale = Vector3.one * ModelScale;
            }
            if (lived && model == null && home.hut == null) home.hut = AnotherHut(home.place);
            if (home.other != null) home.other.SetActive(lived);
            if (home.hut != null) home.hut.SetActive(lived && model == null);
        }
    }

    /// <summary>A big Band puts up more of the same huts.</summary>
    private GameObject AnotherHut(Vector3 place)
    {
        var first = homes.FirstOrDefault(x => x.hut != null)?.hut;
        if (first == null) return null;
        var hut = Instantiate(first, transform, false);
        hut.SetActive(true);
        MoveHut(hut, place);
        return hut;
    }

    /// <summary>The fire place is there once Fire is known. The flames are as big as the wood allows.</summary>
    public void SetFire(CampfireState state)
    {
        if (people != null) people.SetFire(state == CampfireState.Burning || state == CampfireState.Embers);
        if (fireRoot == null)
        {
            if (!missingFireRootWarningLogged)
            {
                Debug.LogWarning($"[BandCampVisual] '{name}' has no Fire Root assigned; the Band campfire cannot be displayed.", this);
                missingFireRootWarningLogged = true;
            }
            return;
        }

        if (flames.Count == 0)
            foreach (var part in fireRoot.GetComponentsInChildren<ParticleSystem>(true))
                if (part.transform.parent == null || part.transform.parent.GetComponentInParent<ParticleSystem>(true) == null) flames[part.transform] = part.transform.localScale;
        foreach (var flame in flames)
        {
            flame.Key.localScale = flame.Value * (state == CampfireState.Embers ? .38f : 1f);
            flame.Key.gameObject.SetActive(state == CampfireState.Burning || state == CampfireState.Embers);
        }
        fireRoot.gameObject.SetActive(state != CampfireState.None);
    }

    /// <summary>Shows who is at work: at the fire, at the buildings and in front of the first home, or asleep on the furs without a shelter.</summary>
    public void ShowPeople(IEnumerable<BandStructureData> built, BandStructureData campfire, BandCampWorker[] sleepers, int population, int planet)
    {
        ArrangeCamp();
        var posts = new List<BandCampPeople.Post>();
        void Add(BandCampWorker[] workers, Vector3 place, bool atFire = false, Transform model = null)
        {
            foreach (var worker in workers ?? Array.Empty<BandCampWorker>())
                if (worker != null && worker.activity != null) posts.Add(new BandCampPeople.Post { worker = worker, place = place, atFire = atFire, model = model });
        }
        var standing = built.Where(x => x != null).ToList();
        // Those at the fire first: a small Band rather has nobody at the buildings.
        foreach (var structure in standing.Where(x => x == campfire)) Add(structure.workers, FirePlace, true);
        foreach (var structure in standing.Where(x => x != campfire && x.visualSlot == BandStructureVisualSlot.StoryCircle)) Add(structure.workers, FirePlace, true);
        var shelter = standing.LastOrDefault(x => x.isShelterStructure);
        if (shelter != null) Add(shelter.workers, homes[0].place);
        else for (int i = 0; i < (sleepers?.Length ?? 0) && i < Mathf.Max(1, shownHomes); i++) Add(new[] { sleepers[i] }, homes[i].place);
        foreach (var structure in standing)
        {
            if (structure == campfire || structure.isShelterStructure || structure.visualSlot == BandStructureVisualSlot.StoryCircle) continue;
            var anchor = structureSockets.FirstOrDefault(x => x != null && x.slot == structure.visualSlot && x.anchor != null)?.anchor;
            if (anchor != null) Add(structure.workers, new Vector3(anchor.localPosition.x, anchor.localPosition.y), false, anchor);
        }
        if (people == null) people = gameObject.AddComponent<BandCampPeople>();
        people.Show(posts, FirePlace, ModelScale, population, planet);
    }

    private BandCampPeople people;

    public bool TryGetSocket(BandStructureVisualSlot slot, ISet<Transform> occupied, out Transform anchor)
    {
        ArrangeCamp();
        anchor = structureSockets
            .Where(x => x != null && x.slot == slot && x.anchor != null && (occupied == null || !occupied.Contains(x.anchor)))
            .OrderBy(x => x.priority)
            .Select(x => x.anchor)
            .FirstOrDefault();
        return anchor != null;
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        if (fireRoot == null)
            Debug.LogWarning($"[BandCampVisual] '{name}' has no Fire Root assigned. Assign the complete, initially-disabled campfire hierarchy.", this);
        else if (fireRoot.gameObject.activeSelf)
            Debug.LogWarning($"[BandCampVisual] Fire Root on '{name}' should start disabled; its state is derived from research at runtime.", this);

        foreach (var socket in structureSockets)
            if (socket != null && socket.anchor == null)
                Debug.LogWarning($"[BandCampVisual] A {socket.slot} socket on '{name}' has no anchor.", this);
    }
#endif
}
