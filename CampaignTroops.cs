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
    private const int LargestArmy = 10;       // figures of one army, however many units it has
    private const float CheckSeconds = 0.45f;

    private static readonly Dictionary<string, int> Herds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        { "Deer", 6 }, { "Rabbit", 5 }, { "Sheep", 6 }, { "Horse Animal", 5 }, { "Camel (Wild)", 4 }, { "Mammoth", 3 },
        { "Wolf", 4 }, { "Dire Wolf", 3 }, { "Sabretooth", 2 }, { "Brown Bear", 1 }, { "Tiger", 1 },
        { "Wild Boar", 4 }, { "Bison", 5 }, { "Woolly Rhino", 2 }, { "Aurochs", 4 }, { "Wild Goat", 5 }, { "Reindeer", 6 }, { "Gazelle", 6 },
        { "Crocodile", 2 }, { "Hyena", 4 }, { "Lion", 4 }, { "Cave Lion", 2 },
    };

    private static readonly Dictionary<string, int> HerdsInBattle = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        { "Mammoth", 5 }, { "Sabretooth", 3 }, { "Brown Bear", 1 }, { "Tiger", 1 }, { "Woolly Rhino", 3 }, { "Crocodile", 2 }, { "Cave Lion", 3 },
    };

    /// <summary>Figures of a unit on the battlefield, where it has a large tile for itself: always more than on the map.</summary>
    internal static int FiguresInBattle(CombatUnitData data, int authored)
    {
        if (data == null) return Mathf.Max(1, authored);
        int map = FiguresOf(data);
        if (data.unitType == CombatCategory.Animal)
            return HerdsInBattle.TryGetValue(data.unitName ?? string.Empty, out int herd) ? herd : map > 1 ? map + (map + 1) / 2 : Mathf.Max(1, authored);
        if (CombatUnitData.IsNavalCategory(data.unitType) || CombatUnitData.IsAirCategory(data.unitType) || CombatUnitData.IsSpaceCategory(data.unitType)) return Mathf.Max(map, authored);
        return map >= 4 ? 12 : map == 3 ? 6 : map == 2 ? 3 : Mathf.Max(1, authored);
    }

    /// <summary>Figures of one unit that is alone on its tile.</summary>
    private static int FiguresOf(BaseUnit unit)
    {
        if (unit is WorkerUnit) return 3;
        return FiguresOf((unit as CombatUnit)?.data);
    }

    private static int FiguresOf(CombatUnitData data)
    {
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
                return name.Contains("Chariot") || name.Contains("Elephant") ? 2 : 3;
            case CombatCategory.Artillery:
            case CombatCategory.MachineGun:
            case CombatCategory.AntiAircraft:
            case CombatCategory.Bomber:
            case CombatCategory.HeavyShip:
            case CombatCategory.Submarine:
            case CombatCategory.SeaCrawler:
            case CombatCategory.Mech:
            case CombatCategory.Tank:
            case CombatCategory.FightingVehicle:
                return 2;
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
                return authored > 1 ? 5 : 2;
            default:
                return data.looseCrowd ? 4 : 5;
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

    /// <summary>Whether a unit stands about as a mob: only the early fighters marked as a loose crowd. Trained soldiers and riders keep their ranks.</summary>
    internal static bool IsCrowd(BaseUnit unit) => IsCrowd((unit as CombatUnit)?.data);
    internal static bool IsCrowd(CombatUnitData data) => data != null && data.looseCrowd;

    /// <summary>
    /// Places for a round mob around the origin. Everybody wants to be in the middle and nobody gives way: friends stand
    /// shoulder to shoulder, others keep apart, a few straggle. Bodies hold the width and length of each, leanings where in
    /// the mob he would like to be (front, back or side; zero for anywhere).
    /// </summary>
    internal static List<Vector3> Mob(IReadOnlyList<Vector2> bodies, IReadOnlyList<Vector2> leanings, System.Random random)
    {
        int count = bodies.Count;
        var places = new List<Vector3>(count);
        var wanted = new float[count];
        float Any() => (float)random.NextDouble();
        float area = 0f;
        for (int i = 0; i < count; i++)
        {
            wanted[i] = (bodies[i].x + bodies[i].y) * 0.25f * (0.66f + 0.62f * Any() + (Any() < 0.12f ? 0.5f : 0f));
            area += wanted[i] * wanted[i];
        }
        float radius = Mathf.Sqrt(area) * 1.15f;
        Vector3 Home(int i) => leanings == null ? Vector3.zero : new Vector3(leanings[i].x, 0f, leanings[i].y) * radius;
        for (int i = 0; i < count; i++)
        {
            float angle = Any() * Mathf.PI * 2f, reach = Mathf.Sqrt(Any()) * radius;
            places.Add(new Vector3(Mathf.Cos(angle) * reach, 0f, Mathf.Sin(angle) * reach) + Home(i));
        }
        for (int step = 0; step < 70; step++)
        {
            if (step < 50)
                for (int i = 0; i < count; i++) places[i] = Vector3.Lerp(places[i], Home(i) * 0.7f, 0.035f);
            for (int i = 1; i < count; i++)
                for (int j = 0; j < i; j++)
                {
                    bool friends = (i * 7 + j * 3) % 5 < 2;
                    float gap = (wanted[i] + wanted[j]) * (friends ? 0.78f : 1.12f);
                    Vector3 way = places[i] - places[j];
                    float distance = way.magnitude;
                    if (distance >= gap) continue;
                    if (distance < 1e-4f) { way = new Vector3(0.01f, 0f, 0.01f * (i - j)); distance = way.magnitude; }
                    way *= (gap - distance) / distance * 0.4f;
                    places[i] += way;
                    places[j] -= way;
                }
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

    /// <summary>The model of one more animal of a herd: bulls and cows, lions and lionesses belong to the same kind. The leader keeps its own.</summary>
    internal static GameObject HerdMember(BaseUnit unit, GameObject leader, System.Random random)
    {
        var data = (unit as CombatUnit)?.data;
        if (data == null || data.unitType != CombatCategory.Animal) return leader;
        return BattleUnitVisualFactory.FindLeadVisualSource(BattleUnitVisualFactory.PickVariant(data.soldierVariants, random)) ?? leader;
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
            bool mob = squads.TrueForAll(squad => IsCrowd(squad.unit));
            if (mob)
            {
                // An army of early fighters only is one round mob: those who fight hand to hand rather in front, archers behind them.
                bool mixed = squads.Exists(squad => PostOf(squad.unit) != PostOf(squads[0].unit));
                var bodies = new List<Vector2>();
                var leanings = new List<Vector2>();
                for (int i = 0; i < squads.Count; i++)
                    for (int f = 0; f < squads[i].figures; f++)
                    {
                        bodies.Add(sizes[i]);
                        leanings.Add(!mixed ? Vector2.zero : PostOf(squads[i].unit) switch
                        {
                            Post.Behind => new Vector2(0f, -0.45f),
                            _ => new Vector2(0f, 0.45f),
                        });
                    }
                places = Mob(bodies, leanings, random);
            }
            else
                for (int i = 0; i < squads.Count; i++)
                    for (int f = 0; f < squads[i].figures; f++) places.Add(Vector3.zero);
            float depth = 0f, half = 0f;
            if (!mob) { Rank(Post.Front); Rank(Post.Behind); Rank(Post.Rear); }
            float side = half + 0.12f, right = 0f, left = 0f;
            bool alone = half <= 0f;
            if (mob) { }
            else if (alone) Rank(Post.Wing);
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
                ForEach(post, (index, size, number) => { count++; width = Mathf.Max(width, size.x); length = Mathf.Max(length, size.y); });
                if (count == 0) return;
                // Wider than deep, and at least as wide as the ranks in front.
                int columns = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(count * 1.5f * length / width)), 1, count);
                if (half > 0f) columns = Mathf.Clamp(Mathf.RoundToInt(half * 2f / width), columns, Mathf.Max(columns, count));
                float start = depth;
                if (squads.TrueForAll(squad => PostOf(squad.unit) != post || IsCrowd(squad.unit)))
                {   // early fighters beside trained soldiers: a mob of their own in front of the ranks or behind them
                    var bodies = new List<Vector2>();
                    for (int i = 0; i < count; i++) bodies.Add(new Vector2(width, length));
                    var free = Mob(bodies, null, random);
                    float front = 0f, back = 0f, wide = 0f;
                    foreach (var place in free) { front = Mathf.Max(front, place.z); back = Mathf.Min(back, place.z); wide = Mathf.Max(wide, Mathf.Abs(place.x)); }
                    ForEach(post, (index, size, number) => places[index] = free[number] + Vector3.back * (start + front + length * 0.5f));
                    depth = start + front - back + length;
                    half = Mathf.Max(half, wide + width * 0.5f);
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
        bool people = data == null || (PostOf(unit) is Post.Front or Post.Behind && data.unitType != CombatCategory.Animal && Walks(unit) && FiguresOf(unit) >= 3);
        if (people) return new Vector2(0.6f, 0.68f) * map;
        if (figure == null || !BattleUnitVisualFactory.TryGetBodyBounds(figure, figure.transform.parent, out Bounds bounds)) return Vector2.one * map;
        Vector3 scale = figure.transform.parent != null ? figure.transform.parent.lossyScale : Vector3.one;
        return new Vector2(Mathf.Clamp(bounds.size.x * Mathf.Abs(scale.x) * 0.95f + 0.1f, 0.3f, 2f), Mathf.Clamp(bounds.size.z * Mathf.Abs(scale.z) * 0.95f + 0.1f, 0.3f, 2.8f));
    }

    /// <summary>Doubles the people of a travelling band and brings them to the size of everybody else on the map.</summary>
    /// <returns>Everybody, or null when these people cannot be told apart.</returns>
    internal static List<Transform> Crowd(GameObject visual)
    {
        if (!Application.isPlaying || visual == null) return null;
        var people = new List<Transform>();
        foreach (var animator in visual.GetComponentsInChildren<Animator>(true))
        {
            var person = animator.transform;
            if (person == visual.transform || people.Exists(p => person.IsChildOf(p))) continue;
            people.Add(person);
        }
        if (people.Count == 0 || people.Count > 12) return null;
        var everybody = new List<Transform>(people);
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
            everybody.Add(other);
        }
        return everybody;
    }
}
