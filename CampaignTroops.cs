using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What a unit looks like on the campaign map: many small figures instead of one large one. An army marches as a block
/// with the soldiers of all of its units in it, animals roam in herds, and beasts that live alone stay alone.
/// Presentation only. Tactical battles build figures of their own at full size.
/// </summary>
[DisallowMultipleComponent]
public sealed class CampaignTroops : MonoBehaviour
{
    // ---- how large and how many ----

    private const float PeopleSize = 0.6f;    // figures on the map compared to the size their models were made at
    private const float LonerSize = 0.85f;
    private const int LargestArmy = 18;       // figures of one army, however many units it has
    private const float CheckSeconds = 0.45f;

    private static readonly Dictionary<string, int> Herds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        { "Deer", 11 }, { "Rabbit", 9 }, { "Sheep", 12 }, { "Horse Animal", 9 }, { "Camel (Wild)", 7 }, { "Mammoth", 6 },
        { "Wolf", 8 }, { "Dire Wolf", 5 }, { "Sabretooth", 3 }, { "Brown Bear", 1 }, { "Tiger", 1 },
    };

    /// <summary>Figures of one unit that is alone on its tile.</summary>
    private static int FiguresOf(BaseUnit unit)
    {
        if (unit is WorkerUnit) return 5;
        var data = (unit as CombatUnit)?.data;
        if (data == null) return 1;
        int authored = Mathf.Max(1, data.soldierCount);
        string name = data.unitName ?? string.Empty;
        switch (data.unitType)
        {
            case CombatCategory.Animal:
                return Herds.TryGetValue(name, out int herd) ? herd : authored > 1 ? authored * 2 : 1;
            case CombatCategory.LightCavalry:
            case CombatCategory.HeavyCavalry:
            case CombatCategory.RangedCavalry:
            case CombatCategory.Dragoon:
                return name.Contains("Chariot") || name.Contains("Elephant") ? 3 : 6;
            case CombatCategory.Artillery:
            case CombatCategory.MachineGun:
            case CombatCategory.AntiAircraft:
            case CombatCategory.Bomber:
            case CombatCategory.HeavyShip:
            case CombatCategory.Submarine:
            case CombatCategory.SeaCrawler:
            case CombatCategory.Mech:
                return 2;
            case CombatCategory.Tank:
            case CombatCategory.FightingVehicle:
            case CombatCategory.Helicopter:
            case CombatCategory.Fighter:
            case CombatCategory.GroundAttack:
            case CombatCategory.LightShip:
            case CombatCategory.TorpedoShip:
            case CombatCategory.Boat:
                return 3;
            case CombatCategory.Spaceship:
            case CombatCategory.Aircraft:
            case CombatCategory.AircraftCarrier:
            case CombatCategory.SpaceCarrier:
            case CombatCategory.SeaPlane:
            case CombatCategory.Driller:
            case CombatCategory.LavaSwimmer:
                return 1;
            case CombatCategory.Robot:
            case CombatCategory.Mutant:
            case CombatCategory.Cyborg:
                return authored > 1 ? 8 : 2;
            default:
                return data.looseCrowd ? 11 : 9;
        }
    }

    private static float SizeOf(BaseUnit unit)
    {
        var data = (unit as CombatUnit)?.data;
        if (data == null) return PeopleSize;
        if (CombatUnitData.IsSpaceCategory(data.unitType) || data.unitType == CombatCategory.AircraftCarrier) return 1f;
        return FiguresOf(unit) > 1 ? PeopleSize : LonerSize;
    }

    private enum Post { Front, Wing, Behind, Rear }

    private static Post PostOf(BaseUnit unit) => (unit as CombatUnit)?.data?.unitType switch
    {
        CombatCategory.LightCavalry or CombatCategory.HeavyCavalry or CombatCategory.RangedCavalry or CombatCategory.Dragoon
            or CombatCategory.Tank or CombatCategory.FightingVehicle => Post.Wing,
        CombatCategory.Archer or CombatCategory.Crossbowman or CombatCategory.SpearThrower => Post.Behind,
        CombatCategory.Artillery or CombatCategory.MachineGun or CombatCategory.AntiAircraft => Post.Rear,
        _ => Post.Front,
    };

    /// <summary>Whether its people know no rows and ranks.</summary>
    internal static bool IsCrowd(BaseUnit unit) => unit is CombatUnit fighter && fighter.data != null && fighter.data.looseCrowd;

    /// <summary>
    /// Places for a crowd: nobody stands in another, some stand close together, others apart. The crowd fills an oval of
    /// this width and length around the origin.
    /// </summary>
    internal static List<Vector3> CrowdPlaces(int count, float space, float width, float length, System.Random random)
    {
        var places = new List<Vector3>(count);
        for (int i = 0; i < count; i++)
        {
            Vector3 best = Vector3.zero;
            float bestGap = -1f, wanted = space * Mathf.Lerp(0.72f, 1.25f, (float)random.NextDouble());
            for (int attempt = 0; attempt < 40 && bestGap < wanted; attempt++)
            {
                // Denser in the middle, with a few stragglers.
                float angle = (float)random.NextDouble() * Mathf.PI * 2f, reach = Mathf.Pow((float)random.NextDouble(), 0.62f) * 0.5f;
                if (attempt > 24) reach *= 1.2f;
                var place = new Vector3(Mathf.Cos(angle) * reach * width, 0f, Mathf.Sin(angle) * reach * length);
                float gap = float.MaxValue;
                foreach (var other in places) gap = Mathf.Min(gap, Vector3.Distance(place, other));
                if (gap > bestGap) { bestGap = gap; best = place; }
            }
            places.Add(best);
        }
        return places;
    }

    // ---- the unit this belongs to ----

    private static readonly List<CombatUnit> members = new List<CombatUnit>();
    private readonly List<SoldierGroup.Squad> squads = new List<SoldierGroup.Squad>();
    private BaseUnit unit;
    private SoldierGroup group;
    private float nextCheck, unseenSince = -1f;
    private static int mustered, musteredFrame;
    private int shown;

    public static void Attach(BaseUnit unit)
    {
        if (!Application.isPlaying || unit == null || unit.GetComponent<CampaignTroops>() != null) return;
        unit.gameObject.AddComponent<CampaignTroops>().unit = unit;
        unit.ShrinkForCampaign(SizeOf(unit));
    }

    private void OnEnable() => nextCheck = 0f;

    private void LateUpdate()
    {
        if (Time.unscaledTime < nextCheck || unit == null || unit.currentHealth <= 0) return;
        nextCheck = Time.unscaledTime + CheckSeconds + (unit.gameObject.GetRuntimeId() & 15) * 0.01f;
        Check();
    }

    // Figures cost time and memory, so only units in view have them. They leave again after a while out of sight.
    private bool InView()
    {
        bool unseen = FogOfWarSight.IsConcealed(unit) || unit.VisualLevel == UnitVisualLodLevel.Suspended;
        if (!unseen) { unseenSince = -1f; return true; }
        if (unseenSince < 0f) unseenSince = Time.unscaledTime;
        else if (group != null && Time.unscaledTime - unseenSince > 60f) { group.Cleanup(); group = null; }
        return false;
    }

    private void Check()
    {
        if (!InView() && group == null) return;
        if (group == null)
        {   // a whole screen of armies comes into view over a few frames
            if (musteredFrame != Time.frameCount) { musteredFrame = Time.frameCount; mustered = 0; }
            if (++mustered > 3) { nextCheck = 0f; return; }
        }
        members.Clear();
        if (unit is CombatUnit fighter && fighter.owner != null)
        {
            CampaignArmyService.GetMembers(fighter, members);
            if (members.Count == 0 || members[0] != fighter) { members.Clear(); return; } // somebody else leads this army
        }

        int signature = 17;
        squads.Clear();
        squads.Add(new SoldierGroup.Squad { unit = unit });
        foreach (var member in members)
            if (member != null && member != unit && member.currentHealth > 0) squads.Add(new SoldierGroup.Squad { unit = member });
        members.Clear();
        foreach (var squad in squads) signature = unchecked(signature * 31 + squad.unit.gameObject.GetRuntimeId());

        bool fresh = false;
        if (group == null || signature != shown)
        {
            shown = signature;
            int total = 0;
            for (int i = 0; i < squads.Count; i++) total += FiguresOf(squads[i].unit);
            // In a large army every unit sends fewer, but each is there to be seen.
            float share = Mathf.Min(1f, LargestArmy / (float)Mathf.Max(1, total));
            for (int i = 0; i < squads.Count; i++)
            {
                var squad = squads[i];
                squad.figures = Mathf.Max(1, Mathf.RoundToInt(FiguresOf(squad.unit) * share));
                squad.size = SizeOf(squad.unit);
                squads[i] = squad;
            }
            group = unit.OpenSoldierGroup();
            group.Muster(unit, squads);
            fresh = true;
        }
        foreach (var squad in squads)
        {
            squad.unit.DressSoldiers(group);
            group.UpdateAttrition(squad.unit.currentHealth, squad.unit.MaxHealth, squad.unit);
        }
        if (fresh && FogOfWarSight.IsConcealed(unit))
            foreach (var part in GetComponentsInChildren<Renderer>(true)) part.forceRenderingOff = true;
    }

    // ---- models and places ----

    /// <summary>The model of a unit without anything it carries.</summary>
    internal static GameObject ModelOf(BaseUnit unit)
    {
        GameObject prefab = null;
        if (unit is CombatUnit fighter && fighter.data != null && !string.IsNullOrWhiteSpace(fighter.data.GetAddressableKey(fighter.owner)))
            prefab = fighter.data.GetPrefab(fighter.owner);
        else if (unit is WorkerUnit worker && worker.data != null)
            prefab = worker.data.GetPrefab(worker.owner);
        return BattleUnitVisualFactory.FindLeadVisualSource(prefab);
    }

    internal static bool IsHerd(BaseUnit unit) => unit is CombatUnit fighter && fighter.data != null && fighter.data.unitType == CombatCategory.Animal;

    /// <summary>Whether the figures of a unit stand on the ground, each at its own height.</summary>
    internal static bool Walks(BaseUnit unit)
    {
        var data = (unit as CombatUnit)?.data;
        return data == null || !(CombatUnitData.IsNavalCategory(data.unitType) || CombatUnitData.IsAirCategory(data.unitType) || CombatUnitData.IsSpaceCategory(data.unitType));
    }

    /// <summary>
    /// Places for every figure around the unit, the first of each unit's figures first. The leader's place is the origin.
    /// Sizes hold the width and length of one figure of each unit.
    /// </summary>
    internal static List<Vector3> Places(List<SoldierGroup.Squad> squads, List<Vector2> sizes, float room, System.Random random)
    {
        var places = new List<Vector3>();
        float Any() => (float)random.NextDouble() * 2f - 1f;
        if (squads.Count == 1 && IsHerd(squads[0].unit))
        {
            // Animals spread out around their leader, closer together in the middle.
            float step = Mathf.Max(sizes[0].x, sizes[0].y) * 0.55f + 0.16f, turn = (float)random.NextDouble() * Mathf.PI * 2f;
            for (int i = 0; i < squads[0].figures; i++)
            {
                float angle = turn + i * 2.399963f + Any() * 0.25f, reach = i == 0 ? 0f : step * (Mathf.Sqrt(i) + 0.22f * Any());
                places.Add(new Vector3(Mathf.Cos(angle) * reach, 0f, Mathf.Sin(angle) * reach * 0.86f));
            }
        }
        else
        {
            for (int i = 0; i < squads.Count; i++)
                for (int f = 0; f < squads[i].figures; f++) places.Add(Vector3.zero);
            float depth = 0f, half = 0f;
            Rank(Post.Front);
            Rank(Post.Behind);
            Rank(Post.Rear);
            float side = half + 0.12f, right = 0f, left = 0f;
            bool alone = half <= 0f;
            if (alone) Rank(Post.Wing);
            else
                ForEach(Post.Wing, (index, size, number) =>
                {
                    bool east = number % 2 == 0;
                    places[index] = new Vector3((side + size.x * 0.5f) * (east ? 1f : -1f), 0f, -(east ? right : left) - size.y * 0.5f);
                    if (east) right += size.y; else left += size.y;
                });

            void ForEach(Post post, Action<int, Vector2, int> put)
            {
                int index = 0, number = 0;
                for (int i = 0; i < squads.Count; i++)
                    for (int f = 0; f < squads[i].figures; f++, index++)
                        if (PostOf(squads[i].unit) == post) put(index, sizes[i], number++);
            }

            void Rank(Post post)
            {
                int count = 0;
                float width = 0f, length = 0f;
                bool crowd = squads.TrueForAll(squad => PostOf(squad.unit) != post || IsCrowd(squad.unit));
                ForEach(post, (index, size, number) => { count++; width = Mathf.Max(width, size.x); length = Mathf.Max(length, size.y); });
                if (count == 0) return;
                // Wider than deep, and at least as wide as the ranks in front.
                int columns = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(count * 1.5f * length / width)), 1, count);
                if (half > 0f) columns = Mathf.Clamp(Mathf.RoundToInt(half * 2f / width), columns, Mathf.Max(columns, count));
                float start = depth;
                if (crowd)
                {
                    int rows = Mathf.CeilToInt(count / (float)columns);
                    float wide = (columns + 0.6f) * width * 1.12f, deep = (rows + 0.6f) * length * 1.12f;
                    var free = CrowdPlaces(count, Mathf.Min(width, length), wide, deep, random);
                    ForEach(post, (index, size, number) => places[index] = free[number] + Vector3.back * (start + deep * 0.5f));
                    depth = start + deep;
                    half = Mathf.Max(half, wide * 0.5f);
                    return;
                }
                ForEach(post, (index, size, number) =>
                {
                    int row = number / columns, column = number % columns, inRow = Mathf.Min(columns, count - row * columns);
                    places[index] = new Vector3((column - (inRow - 1) * 0.5f) * width + Any() * width * 0.06f, 0f, -start - (row + 0.5f) * length + Any() * length * 0.05f);
                });
                depth = start + Mathf.CeilToInt(count / (float)columns) * length;
                half = Mathf.Max(half, columns * width * 0.5f);
            }

            // The leader takes the place nearest to the middle among the soldiers of his own kind, and the army stands around him.
            Vector3 middle = Vector3.zero;
            foreach (var place in places) middle += place / places.Count;
            int best = 0;
            for (int f = 1; f < squads[0].figures; f++)
                if ((places[f] - middle).sqrMagnitude < (places[best] - middle).sqrMagnitude) best = f;
            (places[0], places[best]) = (places[best], places[0]);
            Vector3 origin = places[0];
            for (int i = 0; i < places.Count; i++) places[i] -= origin;
        }

        float widest = 0f;
        foreach (var place in places) widest = Mathf.Max(widest, place.magnitude);
        if (widest > room)
            for (int i = 0; i < places.Count; i++) places[i] *= room / widest;
        return places;
    }

    /// <summary>Width and length one figure needs, in world units.</summary>
    internal static Vector2 SpaceOf(BaseUnit unit, GameObject figure)
    {
        var data = (unit as CombatUnit)?.data;
        float map = GameManager.MapPhysicalScale / GameManager.DefaultMapPhysicalScale;
        bool people = data == null || (PostOf(unit) is Post.Front or Post.Behind && data.unitType != CombatCategory.Animal && Walks(unit) && FiguresOf(unit) > 3);
        if (people) return new Vector2(0.6f, 0.68f) * map;
        if (figure == null || !BattleUnitVisualFactory.TryGetBodyBounds(figure, figure.transform.parent, out Bounds bounds)) return Vector2.one * map;
        Vector3 scale = figure.transform.parent != null ? figure.transform.parent.lossyScale : Vector3.one;
        return new Vector2(Mathf.Clamp(bounds.size.x * Mathf.Abs(scale.x) * 0.95f + 0.1f, 0.3f, 2f), Mathf.Clamp(bounds.size.z * Mathf.Abs(scale.z) * 0.95f + 0.1f, 0.3f, 2.8f));
    }

    /// <summary>Doubles the people of a travelling band and brings them to the size of everybody else on the map.</summary>
    internal static void Crowd(GameObject visual)
    {
        if (!Application.isPlaying || visual == null) return;
        var people = new List<Transform>();
        foreach (var animator in visual.GetComponentsInChildren<Animator>(true))
        {
            var person = animator.transform;
            if (person == visual.transform || people.Exists(p => person.IsChildOf(p))) continue;
            people.Add(person);
        }
        if (people.Count == 0 || people.Count > 12) return;
        Vector3 middle = Vector3.zero;
        foreach (var person in people) middle += person.localPosition / people.Count;
        const float Smaller = 0.72f;
        for (int i = 0; i < people.Count; i++)
        {
            var person = people[i];
            person.localPosition = middle + (person.localPosition - middle) * 0.85f;
            person.localScale *= Smaller;
            var other = Instantiate(people[(i + 1) % people.Count].gameObject, person.parent).transform;
            float angle = i * 2.399963f + 0.6f, reach = 0.55f + 0.32f * Mathf.Sqrt(i);
            other.localPosition = middle + new Vector3(Mathf.Cos(angle) * reach, 0f, Mathf.Sin(angle) * reach) + Vector3.up * (person.localPosition.y - middle.y);
            other.localRotation = person.localRotation * Quaternion.Euler(0f, 14f * Mathf.Sin(i * 5.1f), 0f);
            other.localScale = person.localScale * (0.92f + 0.05f * Mathf.Sin(i * 3.7f));
        }
    }
}
