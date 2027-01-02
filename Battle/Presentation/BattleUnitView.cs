using System.Collections.Generic;
using UnityEngine;

/// <summary>Visual-only tactical representation. It never owns or mutates campaign state.</summary>
public sealed class BattleUnitView : MonoBehaviour
{
    public enum VisualLifecycle { Normal, PresentingAction, Dying, Retreating, Hidden }
    public int BattleUnitId { get; private set; }
    public BattleUnitSnapshot Snapshot { get; private set; }

    private readonly List<GameObject> figures = new();
    private Transform figureRoot;
    private GameObject selectionRing;
    private Transform healthBar;
    private Transform healthFill;
    private Camera tacticalCamera;
    private Vector3 targetPosition;
    private bool hasPosition;
    private bool presenting;
    private BattleUnitAnimator animationAdapter;
    private int deferredFigureCount = -1;
    private Vector3 settleVelocity;
    private Quaternion desiredFacing = Quaternion.identity;
    private bool hasDesiredFacing;
    public VisualLifecycle Lifecycle { get; private set; }

    // How high the ground is at any point. Null for ships, aircraft and boards of plain cells.
    private System.Func<Vector3, float> ground;
    private readonly List<Vector3> places = new();

    // Everybody walks, turns and stands for himself. The unit only says where the places are and which way to look.
    private sealed class Walker
    {
        public Vector3 at, speed;
        public float yaw, spin, lag, hold;   // lag: how closely he keeps to his place, hold: seconds until he sets off
        public float rest, beat;             // rest: seconds until he turns round after a run, beat: nobody sways with his neighbor
        public bool walking;
        public float look, wait;             // look: the way he wants to look, wait: seconds until he notices that it is another one
        public bool noticed;
        public Quaternion turn;              // how his model stands by itself
    }
    private readonly List<Walker> walkers = new();
    private Quaternion heading = Quaternion.identity; // of the formation
    private Transform compass;
    private Vector3 seenAt;
    private float seenYaw;
    private bool placed, settled;
    private List<Vector3> route;             // the way the unit marches right now, see Traverse
    private List<float> routeDistances;
    private float routeTravelled;
    private System.Random chance = new(1);
    private BattleGroundRing ring;

    public void Initialize(BattleUnitState state,Camera camera=null,System.Func<Vector3, float> groundUnder=null)
    {
        ground=groundUnder;
        tacticalCamera=camera;
        BattleUnitId = state != null ? state.UnitId : -1;
        Snapshot = state?.Snapshot;
        figureRoot = new GameObject("Figures").transform;
        figureRoot.SetParent(transform, false);
        heading = desiredFacing = Quaternion.Euler(0f, state != null && state.Side == BattleSide.Defender ? 180f : 0f, 0f);
        hasDesiredFacing = true;
        compass = new GameObject("Way").transform;
        compass.SetParent(transform, false);
        BattleUnitVisualFactory.Populate(this, state, figureRoot, figures);
        animationAdapter = gameObject.AddComponent<BattleUnitAnimator>();
        animationAdapter.Rebuild(figures, Snapshot);
        chance = new System.Random(BattleUnitId * 7919 + figures.Count);
        foreach (var figure in figures)
        {
            places.Add(figure != null ? figure.transform.localPosition : Vector3.zero);
            walkers.Add(new Walker { turn = figure != null ? figure.transform.localRotation : Quaternion.identity, lag = Mathf.Lerp(.07f, .17f, (float)chance.NextDouble()), beat = (float)chance.NextDouble() * 40f });
        }
        ring = BattleGroundRing.Create(transform, (state?.Side ?? BattleSide.Attacker) == BattleSide.Attacker
            ? new Color(.25f, .58f, 1f, .95f) : new Color(1f, .27f, .18f, .95f), 3.05f, ground);
        selectionRing = ring.gameObject;
        FigureHeight = BattleUnitVisualFactory.MeasureFigureHeight(figures, transform);
        reach = BattleUnitVisualFactory.MeasureReach(figures, transform);
        domain = state != null ? state.Domain : BattleDomain.Land;
        foreach (var figure in figures)
        {
            bool seen = BattleUnitVisualFactory.TryGetBodyBounds(figure, figureRoot, out Bounds body);
            frames.Add(seen ? new Bounds(body.center - figure.transform.localPosition, body.size) : new Bounds(Vector3.up, Vector3.one));
            var rig = UnitAnimationRigBinding.Find(figure);
            hands.Add(rig != null && rig.projectileSpawn != null ? rig.projectileSpawn : BattleUnitVisualFactory.HandOf(figure));
        }
        CreateHealthBar(FigureHeight);
    }

    /// <summary>Turns towards a point without a jerk.</summary>
    public void Face(Vector3 target){Vector3 direction=target-transform.position;direction.y=0f;if(direction.sqrMagnitude<=.001f)return;desiredFacing=Quaternion.LookRotation(direction,Vector3.up);hasDesiredFacing=true;}
    public void FaceDirection(Vector3 direction){direction.y=0f;if(direction.sqrMagnitude>.001f){heading=desiredFacing=Quaternion.LookRotation(direction,Vector3.up);hasDesiredFacing=true;placed=false;}}
    // Where the enemy is. Whoever has nothing else to do looks that way.
    private Vector3 enemyDirection;
    public void Watch(Vector3 enemy) { enemyDirection = enemy - transform.position; enemyDirection.y = 0f; }
    /// <summary>The unit it traded blows with last. It keeps an eye on that one as long as it is close.</summary>
    public int Rival { get; private set; } = -1;
    public void TurnTo(BattleUnitView enemy)
    {
        if (enemy == null) return;
        Rival = enemy.BattleUnitId;
        Watch(enemy.transform.position);
        Face(enemy.transform.position);
    }
    /// <summary>Height of the tallest figure.</summary>
    public float FigureHeight { get; private set; } = 1f;
    public void PlayAttack(int weaponIndex, bool ranged) => animationAdapter?.PlayAttack(Snapshot, weaponIndex, ranged);
    public void PlayHit()
    {
        animationAdapter?.Play(UnitAnimationAction.Hit);
        // Whoever does not survive the blow falls when it lands.
        if (deferredFigureCount >= 0) { SetFigureCount(deferredFigureCount); deferredFigureCount = -1; }
    }
    public void PlayDeath()
    {
        Lifecycle = VisualLifecycle.Dying;
        if (selectionRing != null) selectionRing.SetActive(false);
        if (healthBar != null) healthBar.gameObject.SetActive(false);
        animationAdapter?.Play(UnitAnimationAction.Death);
    }
    public void PlayVictory() => animationAdapter?.Play(UnitAnimationAction.Victory);
    public void PlayRout() => animationAdapter?.Play(UnitAnimationAction.Rout);
    public Vector3 ProjectileOrigin => animationAdapter != null
        ? animationAdapter.ProjectileOrigin(transform.position + Vector3.up * (.35f * BattleBoardLayout.Scale)) : transform.position + Vector3.up * (.35f * BattleBoardLayout.Scale);
    public System.Collections.IEnumerator WaitForProjectileRelease()
    {
        if (animationAdapter != null) yield return animationAdapter.WaitForRelease();
    }
    public void BeginPresentation(bool dying=false,bool retreating=false)
    { Lifecycle=dying?VisualLifecycle.Dying:retreating?VisualLifecycle.Retreating:VisualLifecycle.PresentingAction; gameObject.SetActive(true); }
    // ---- shooting: where the shots of every figure start and where it can be hit ----

    private readonly List<Bounds> frames = new(); // of every figure, from its place
    private readonly List<Transform> hands = new();
    private BattleDomain domain;

    public BattleShotGround Ground => domain == BattleDomain.Land ? BattleShotGround.Land
        : domain == BattleDomain.NavalSurface || domain == BattleDomain.Underwater ? BattleShotGround.Water : BattleShotGround.Nothing;
    public float Floor(Vector3 at) => ground != null ? ground(at) : transform.position.y;

    private bool Stands(int i) => figures[i] != null && figures[i].activeSelf && !fallen.Contains(i);

    public void Muzzles(BattleShots.Style style, Vector3 target, List<Vector3> into)
    {
        bool thrown = BattleShots.IsThrown(style), broadside = domain == BattleDomain.NavalSurface && style is BattleShots.Style.Cannonball or BattleShots.Style.Shell;
        for (int i = 0; i < figures.Count; i++)
        {
            if (!Stands(i)) continue;
            Transform figure = figures[i].transform;
            Quaternion stands = Quaternion.Euler(0f, walkers[i].yaw, 0f);
            Vector3 size = frames[i].size, middle = figure.position + stands * frames[i].center, towards = target - middle;
            towards.y = 0f;
            towards = towards.sqrMagnitude > 1e-4f ? towards.normalized : stands * Vector3.forward;
            if (style == BattleShots.Style.Torpedo) { into.Add(new Vector3(middle.x, transform.position.y + .05f, middle.z) + towards * (size.x * .5f)); continue; }
            if (hands[i] != null && size.y < 4f) { into.Add(hands[i].position + towards * (thrown ? 0f : size.y * .4f)); continue; }
            float height = style == BattleShots.Style.CatapultStone ? .42f : style == BattleShots.Style.Bomb ? -.45f : broadside ? -.18f : .12f;
            Vector3 at = middle + Vector3.up * (size.y * height);
            if (broadside && size.z > 2f)
                for (int gun = -1; gun <= 1; gun++) into.Add(at + stands * Vector3.forward * (size.z * .24f * gun) + towards * (size.x * .4f));
            else into.Add(at + towards * (Mathf.Max(size.x, size.z) * (style == BattleShots.Style.CatapultStone || style == BattleShots.Style.Bomb ? 0f : .42f)));
        }
    }

    public void Marks(BattleShots.Style style, List<Vector3> into)
    {
        for (int i = 0; i < figures.Count; i++)
        {
            if (!Stands(i)) continue;
            Vector3 middle = figures[i].transform.position + Quaternion.Euler(0f, walkers[i].yaw, 0f) * frames[i].center;
            if (style == BattleShots.Style.Torpedo) middle.y = transform.position.y + .05f;
            into.Add(middle);
        }
    }

    /// <summary>How many are still on their feet.</summary>
    public int Standing { get { int count = 0; for (int i = 0; i < figures.Count; i++) if (figures[i] != null && figures[i].activeSelf && !fallen.Contains(i)) count++; return Mathf.Max(1, count); } }
    private const float FallenStay = 2.4f; // seconds the fallen lie on the field
    private readonly HashSet<int> fallen = new();
    private bool counted, vanishing;

    private System.Collections.IEnumerator Vanish()
    {
        yield return new WaitForSecondsRealtime(FallenStay);
        vanishing = false;
        Lifecycle = VisualLifecycle.Hidden;
        presenting = false;
        gameObject.SetActive(false);
    }

    private System.Collections.IEnumerator HideFallen(int figure)
    {
        yield return new WaitForSecondsRealtime(FallenStay);
        if (fallen.Contains(figure) && figures[figure] != null) figures[figure].SetActive(false);
    }

    public void FinishPresentation(bool hide=false)
    {
        if (vanishing) return;
        if (hide && Lifecycle == VisualLifecycle.Dying && gameObject.activeInHierarchy)
        {   // the whole unit has fallen; the battle goes on around it
            vanishing = true;
            deferredFigureCount = -1;
            StartCoroutine(Vanish());
            return;
        }
        Lifecycle=hide?VisualLifecycle.Hidden:VisualLifecycle.Normal;
        if(deferredFigureCount>=0){SetFigureCount(deferredFigureCount);deferredFigureCount=-1;}
        if(hide)gameObject.SetActive(false);
    }
    /// <summary>Plays the melee attack animation in place and waits until the blow should land.</summary>
    public System.Collections.IEnumerator Strike(int weaponIndex)
    {
        PlayAttack(weaponIndex, false);
        yield return new WaitForSecondsRealtime(animationAdapter != null ? animationAdapter.BlowDelay : .35f);
    }
    /// <summary>Waits until the attack that is being played is over.</summary>
    public System.Collections.IEnumerator FinishAttack()
    {
        float left = animationAdapter != null ? Mathf.Min(animationAdapter.SecondsLeft, 1.8f) : 0f;
        if (left > 0f) yield return new WaitForSecondsRealtime(left);
    }

    private float reach;
    private Vector3 home;
    private bool away;

    /// <summary>Runs up to the enemy, so that the blows reach somebody.</summary>
    public System.Collections.IEnumerator CloseIn(BattleUnitView enemy)
    {
        if (ground == null || enemy == null || enemy.ground == null || away) yield break;
        Vector3 way = enemy.transform.position - transform.position;
        way.y = 0f;
        float distance = way.magnitude;
        if (distance < .01f || distance > BattleBoardLayout.HexRadius * 2.4f) yield break;
        float run = Mathf.Min(distance - reach - enemy.reach + .5f, 3.4f);
        if (run < .3f) yield break;
        home = transform.position;
        away = true;
        Face(enemy.transform.position);
        if (Quaternion.Angle(heading, desiredFacing) > 50f) Form(desiredFacing);
        yield return Run(home + way / distance * run, .14f);
    }

    /// <summary>Back to its own tile, facing the enemy again.</summary>
    public System.Collections.IEnumerator StepBack()
    {
        if (!away) yield break;
        Vector3 enemy = transform.position - home;
        enemy.y = 0f;
        if (enemy.sqrMagnitude > .001f) { desiredFacing = Quaternion.LookRotation(enemy, Vector3.up); hasDesiredFacing = true; }
        yield return Run(home, .32f);
        away = false;
        transform.position = targetPosition = home;
        settleVelocity = Vector3.zero;
        presenting = false;
    }

    // Everybody covers the ground by himself: one sets off at once, the next a moment later.
    private System.Collections.IEnumerator Run(Vector3 to, float hesitation)
    {
        presenting = true;
        Vector3 from = transform.position, way = to - from;
        way.y = 0f;
        float length = way.magnitude, seconds = Mathf.Clamp(length / 6.5f, .22f, .55f);
        float lift = ground != null ? from.y - ground(from) : 0f;
        foreach (var walker in walkers) walker.hold = (float)chance.NextDouble() * hesitation;
        animationAdapter?.March(true);
        animationAdapter?.SetLocomotionScale(1.25f);
        for (float t = 0f; t < 1f;)
        {
            t = Mathf.Min(1f, t + Mathf.Min(Time.unscaledDeltaTime, .05f) / seconds);
            Vector3 position = Vector3.Lerp(from, to, t * t * (3f - 2f * t));
            if (ground != null) position.y = ground(position) + lift;
            transform.position = position;
            yield return null;
        }
        for (float limit = Time.unscaledTime + .8f; Time.unscaledTime < limit && !Arrived();) yield return null;
        animationAdapter?.SetLocomotionScale(1f);
        animationAdapter?.March(false);
    }

    private bool Arrived()
    {
        for (int i = 0; i < walkers.Count; i++)
        {
            if (!Stands(i)) continue;
            Vector3 left = transform.position + heading * places[i] - walkers[i].at;
            if (left.x * left.x + left.z * left.z > .09f) return false;
        }
        return true;
    }
    public void SetFortified(bool value)=>animationAdapter?.SetFortified(value);
    /// <summary>
    /// Walks a smoothed version of the cell path at constant speed with eased start and stop,
    /// turning gradually to follow the curve.
    /// </summary>
    public System.Collections.IEnumerator Traverse(IReadOnlyList<Vector3> path, float speed, System.Func<Vector3, float> groundRelief = null)
    {
        presenting = true;
        settleVelocity = Vector3.zero;
        Vector3 start = transform.position;
        if (groundRelief != null) start.y -= groundRelief(start);
        var points = new List<Vector3> { start };
        var distances = new List<float> { 0f };
        for (int i = 0; i < path.Count; i++)
        {
            Vector3 center = path[i];
            if (groundRelief != null) center.y -= groundRelief(center);
            Vector3 next = i + 1 < path.Count ? path[i + 1] : center;
            if (groundRelief != null && i + 1 < path.Count) next.y -= groundRelief(next);
            Vector3 end = i + 1 < path.Count ? Vector3.Lerp(center, next, UnitVisualMotion.CornerCut) : center;
            UnitVisualMotion.AppendCurve(points, distances, points[points.Count - 1], center, end, UnitVisualMotion.SamplesPerTile);
        }

        float length = distances[distances.Count - 1];
        if (length > .0001f)
        {
            float cruise = Mathf.Max(.1f, speed) * BattleBoardLayout.Scale * .8f;
            float acceleration = UnitVisualMotion.Acceleration(cruise, length, UnitVisualMotion.RampSeconds);
            float travelled = 0f, velocity = 0f, spin = 0f;
            // They turn round where they stand; nobody runs in a circle about the middle of his unit.
            Vector3 first = UnitVisualMotion.Sample(points, distances, Mathf.Min(length, BattleBoardLayout.Scale)) - start;
            first.y = 0f;
            if (first.sqrMagnitude > .001f) Form(Quaternion.LookRotation(first, Vector3.up));
            compass.rotation = heading;
            float deep = .1f;
            foreach (Vector3 place in places) deep = Mathf.Max(deep, Mathf.Abs(place.z));
            for (int i = 0; i < walkers.Count; i++) // the front goes first, and nobody in step with his neighbor
                walkers[i].hold = (.5f - .5f * places[i].z / deep) * .14f + (float)chance.NextDouble() * .16f;
            route = points;
            routeDistances = distances;
            routeTravelled = 0f;
            animationAdapter?.March(true);
            UnitSounds.Moves(this, Snapshot?.UnitData, Snapshot?.SourceUnit != null ? Snapshot.SourceUnit.equippedArmor : null);
            while (travelled < length - .0001f)
            {
                float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
                UnitVisualMotion.Advance(cruise, acceleration, length, dt, ref velocity, ref travelled);
                Vector3 position = UnitVisualMotion.Sample(points, distances, travelled);
                if (groundRelief != null) position.y += groundRelief(position);
                transform.position = position;
                UnitVisualMotion.Turn(compass, points, distances, travelled,
                    UnitVisualMotion.Lookahead * BattleBoardLayout.Scale, ref spin, dt);
                heading = desiredFacing = compass.rotation;
                routeTravelled = travelled;
                animationAdapter?.SetLocomotionScale(Mathf.Lerp(.55f, 1f, velocity / cruise));
                if (travelled < length - .0001f) yield return null;
            }
            animationAdapter?.SetLocomotionScale(1f);
            animationAdapter?.March(false);
            route = null;
            Form(heading);
        }
        if (path.Count > 0) transform.position = path[path.Count - 1];
        targetPosition = transform.position;
        presenting = false;
    }

    /// <param name="placed">Whether the unit has a tile. The dead and those who left have none, and stay where they were seen last.</param>
    public void Sync(BattleUnitState state, Vector3 worldPosition, bool placed, bool visible, bool selected)
    {
        if (state == null)
        {
            gameObject.SetActive(false);
            return;
        }

        if (state.IsDead && !visible && hasPosition && gameObject.activeInHierarchy && Lifecycle == VisualLifecycle.Normal)
        {   // it died of something nobody swung at it
            PlayDeath();
            FinishPresentation(true);
            return;
        }

        bool preserve = Lifecycle != VisualLifecycle.Normal && Lifecycle != VisualLifecycle.Hidden;
        gameObject.SetActive(visible || preserve);
        if (!visible && !preserve)
            return;

        if (!placed && !hasPosition) return;
        if(placed && !presenting && Lifecycle != VisualLifecycle.Dying) targetPosition = worldPosition;
        if (!hasPosition)
        {
            transform.position = targetPosition;
            hasPosition = true;
        }

        int desiredFigures = state.CurrentHealth > 0 && state.Snapshot != null
            ? Mathf.Max(1, Mathf.CeilToInt(
                Mathf.Clamp01(state.CurrentHealth / (float)Mathf.Max(1, state.Snapshot.MaximumHealth))
                * Mathf.Max(1, state.Snapshot.TacticalFigureCount)))
            : 0;
        if(preserve)deferredFigureCount=desiredFigures;else { SetFigureCount(desiredFigures); animationAdapter?.SetFortified(state.IsDefending); }

        if (ring != null) ring.SetSelected(selected);
        if(healthBar!=null){float ratio=Mathf.Clamp01(state.CurrentHealth/(float)Mathf.Max(1,state.Snapshot?.MaximumHealth??1));healthFill.localScale=new Vector3(.6f*ratio,.045f,.018f);healthFill.localPosition=new Vector3((ratio-1f)*.3f,0f,-.012f);SetColor(healthFill.gameObject,ratio>.6f?new Color(.36f,.78f,.3f):ratio>.3f?new Color(.95f,.7f,.2f):new Color(.92f,.26f,.18f));healthBar.gameObject.SetActive(visible);}
    }

    private void CreateHealthBar(float figureHeight)
    {
        const float s=BattleBoardLayout.Scale;
        // Floats just above the tallest figure, so it suits both people and large creatures or vehicles.
        healthBar=new GameObject("Compact HP Bar").transform;healthBar.SetParent(transform,false);healthBar.localPosition=new Vector3(0f,figureHeight>.01f?figureHeight+.25f*s:.9f*s,0f);healthBar.localScale=Vector3.one*s;
        if(barMaterial==null)barMaterial=BattlefieldScenery.MarkMaterial("Battle Health Bar",true,20);
        if(fillMaterial==null)fillMaterial=BattlefieldScenery.MarkMaterial("Battle Health",true,21);
        var background=GameObject.CreatePrimitive(PrimitiveType.Cube);background.name="Background";background.transform.SetParent(healthBar,false);background.transform.localScale=new Vector3(.64f,.078f,.025f);Destroy(background.GetComponent<Collider>());Use(background,barMaterial);SetColor(background,new Color(.02f,.05f,.11f,.92f));
        var fill=GameObject.CreatePrimitive(PrimitiveType.Cube);fill.name="Health";fill.transform.SetParent(healthBar,false);fill.transform.localScale=new Vector3(.6f,.045f,.018f);fill.transform.localPosition=new Vector3(0f,0f,-.006f);Destroy(fill.GetComponent<Collider>());Use(fill,fillMaterial);SetColor(fill,new Color(.18f,.8f,.25f));healthFill=fill.transform;
    }
    private static Material barMaterial, fillMaterial;
    private static void Use(GameObject go,Material material){if(material==null)return;var renderer=go.GetComponent<Renderer>();renderer.sharedMaterial=material;renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;}
    private static void SetColor(GameObject go,Color color){var renderer=go.GetComponent<Renderer>();var block=new MaterialPropertyBlock();block.SetColor("_BaseColor",color);block.SetColor("_Color",color);block.SetVector("_Shape",new Vector4(1f,2f,0f,1f));renderer.SetPropertyBlock(block);}

    // As a unit loses health its soldiers fall one by one, from the last rank forward.
    private void SetFigureCount(int count)
    {
        bool first = !counted;
        settled = false;
        counted = true;
        for (int i = 0; i < figures.Count; i++)
        {
            GameObject figure = figures[i];
            if (figure == null) continue;
            if (i < count)
            {
                if (fallen.Remove(i)) animationAdapter?.Rise(i);
                figure.SetActive(true);
            }
            else if (first || !gameObject.activeInHierarchy || !figure.activeSelf) figure.SetActive(false);
            else if (fallen.Add(i))
            {
                animationAdapter?.Fall(i);
                StartCoroutine(HideFallen(i));
            }
        }
    }

    private void Update()
    {
        if (!hasPosition || !gameObject.activeInHierarchy || presenting)
            return;
        route = null; // a march that was called off

        // Snap-free settling for non-animated position changes (deployment edits, reloads).
        Vector3 previous = transform.position;
        transform.position = Vector3.SmoothDamp(previous, targetPosition, ref settleVelocity, .12f, Mathf.Infinity, Mathf.Min(Time.unscaledDeltaTime, .05f));
        if (Lifecycle != VisualLifecycle.Normal || enemyDirection.sqrMagnitude <= 0.01f) return;
        desiredFacing = Quaternion.LookRotation(enemyDirection, Vector3.up);
        // The ranks stay as they are: everybody turns on the spot, see MoveFigures.
    }

    // The formation looks another way. The places are dealt out anew, so that everybody takes the nearest one.
    private void Form(Quaternion to)
    {
        heading = to;
        settled = false;
        float Way(Walker walker, Vector3 place)
        {
            Vector3 way = transform.position + heading * place - walker.at;
            return way.x * way.x + way.z * way.z;
        }
        for (int round = 0; round < 4; round++)
        {
            bool changed = false;
            for (int i = 0; i < walkers.Count; i++)
                for (int j = i + 1; j < walkers.Count; j++)
                {
                    Vector3 a = places[i], b = places[j];
                    if (Way(walkers[i], b) + Way(walkers[j], a) >= Way(walkers[i], a) + Way(walkers[j], b) - .01f) continue;
                    places[i] = new Vector3(b.x, a.y, b.z);
                    places[j] = new Vector3(a.x, b.y, a.z);
                    changed = true;
                }
            if (!changed) break;
        }
    }

    // His place on the march: as far behind the front as in the formation, measured along the way. So the ranks go round a
    // corner one after the other instead of swinging round all at once.
    private Vector3 OnTheWay(int i)
    {
        Vector3 place = places[i], spot = At(routeTravelled + place.z), along = At(routeTravelled + place.z + .5f) - At(routeTravelled + place.z - .5f);
        along.y = 0f;
        if (along.sqrMagnitude < 1e-4f) along = heading * Vector3.forward;
        along.Normalize();
        float time = Time.unscaledTime * 1.2f + walkers[i].beat, free = Mathf.Min(.22f, elbow * .2f);
        return spot + new Vector3(along.z, 0f, -along.x) * (place.x + free * (Mathf.Sin(time * 1.3f) + .5f * Mathf.Sin(time * 2.9f)))
            + along * (free * Mathf.Sin(time * .9f + 2f));

        Vector3 At(float travelled)
        {
            float length = routeDistances[routeDistances.Count - 1];
            if (travelled >= 0f && travelled <= length) return UnitVisualMotion.Sample(route, routeDistances, travelled);
            Vector3 end = travelled < 0f ? route[0] : route[route.Count - 1];
            Vector3 way = travelled < 0f ? UnitVisualMotion.Sample(route, routeDistances, Mathf.Min(length, .6f)) - end : end - UnitVisualMotion.Sample(route, routeDistances, Mathf.Max(0f, length - .6f));
            way.y = 0f;
            return end + way.normalized * (travelled < 0f ? travelled : travelled - length);
        }
    }

    // Running soldiers make room for each other.
    private Vector3 Room(int i)
    {
        Vector3 push = Vector3.zero;
        for (int j = 0; j < walkers.Count; j++)
        {
            if (j == i || fallen.Contains(j) || figures[j] == null || !figures[j].activeSelf) continue;
            Vector3 away = walkers[i].at - walkers[j].at;
            away.y = 0f;
            float gap = away.magnitude;
            if (gap < elbow && gap > 1e-3f) push += away * ((1f - gap / elbow) / gap);
        }
        return Vector3.ClampMagnitude(push, 1f);
    }

    private float elbow;

    private void MeasureElbow()
    {
        elbow = 2f;
        for (int i = 0; i < places.Count; i++)
            for (int j = 0; j < i; j++)
            {
                Vector3 way = places[i] - places[j];
                way.y = 0f;
                elbow = Mathf.Min(elbow, way.magnitude);
            }
        elbow = Mathf.Max(.2f, elbow * .75f);
    }

    private void MoveFigures()
    {
        if (elbow <= 0f) MeasureElbow();
        float dt = Mathf.Min(Time.unscaledDeltaTime, .05f), look = desiredFacing.eulerAngles.y;
        Vector3 step = transform.position - seenAt;
        bool there = !placed || step.sqrMagnitude > 16f; // set down somewhere else: they are all there at once
        if (there || step.sqrMagnitude > 1e-7f || Mathf.Abs(Mathf.DeltaAngle(look, seenYaw)) > .05f || presenting) settled = false;
        if (settled || dt <= 0f && !there) return;
        placed = true;
        seenAt = transform.position;
        seenYaw = look;
        bool still = true, dying = Lifecycle == VisualLifecycle.Dying;
        for (int i = 0; i < figures.Count; i++)
        {
            if (figures[i] == null) continue;
            Walker walker = walkers[i];
            Vector3 target = route != null ? OnTheWay(i) : transform.position + heading * new Vector3(places[i].x, 0f, places[i].z);
            if (there || !figures[i].activeSelf)
            {
                walker.at = target;
                walker.speed = Vector3.zero;
                walker.yaw = walker.look = look;
                walker.spin = walker.hold = walker.wait = 0f;
                walker.noticed = false;
                if (walker.walking) { walker.walking = false; animationAdapter?.Walk(i, false); }
            }
            else if (dying || fallen.Contains(i)) walker.speed = Vector3.zero; // he lies where he fell
            else
            {
                bool swings = animationAdapter != null && animationAdapter.Swings(i);
                if (walker.hold > 0f) walker.hold -= dt;
                if (swings || walker.hold > 0f) { target = walker.at; if (swings) walker.speed = Vector3.zero; }
                walker.at.y = target.y;
                walker.at = Vector3.SmoothDamp(walker.at, target, ref walker.speed, walker.lag, 26f, dt);
                walker.speed.y = 0f;
                float pace = walker.speed.magnitude;
                if (walker.walking && !swings) walker.at += Room(i) * (Mathf.Min(pace, 9f) * .45f * dt);
                bool walking = !swings && pace > (walker.walking ? .8f : 1.4f);
                if (walking != walker.walking) { walker.walking = walking; if (!walking) walker.rest = (float)chance.NextDouble() * .28f; if (!swings) animationAdapter?.Walk(i, walking); }
                if (walker.rest > 0f) walker.rest -= dt;
                // Not everybody turns round in the same moment. Whoever strikes looks at his enemy at once.
                if (walking || swings || Mathf.Abs(Mathf.DeltaAngle(look, walker.look)) < 12f && !walker.noticed) { walker.look = look; walker.noticed = false; }
                else if (!walker.noticed) { walker.noticed = true; walker.wait = (float)chance.NextDouble() * .4f; }
                else if ((walker.wait -= dt) <= 0f) { walker.look = look; walker.noticed = false; }
                float wanted = walking ? Mathf.Atan2(walker.speed.x, walker.speed.z) * Mathf.Rad2Deg : walker.rest > 0f && !swings ? walker.yaw : walker.look;
                float slow = frames[i].size.z > 4f ? .3f : walking ? .08f : .1f + walker.lag; // ships and machines take their time
                walker.yaw = Mathf.SmoothDampAngle(walker.yaw, wanted, ref walker.spin, slow, 900f, dt);
                if (walking || swings || walker.hold > 0f || walker.rest > 0f || walker.noticed || pace > .05f || Mathf.Abs(Mathf.DeltaAngle(walker.yaw, wanted)) > .2f) still = false;
            }
            float floor = ground != null ? ground(walker.at) : transform.position.y;
            figures[i].transform.SetPositionAndRotation(new Vector3(walker.at.x, floor + places[i].y, walker.at.z), Quaternion.Euler(0f, walker.yaw, 0f) * walker.turn);
        }
        settled = still && !presenting;
    }

    private void LateUpdate(){MoveFigures();if(healthBar!=null&&tacticalCamera!=null){healthBar.rotation=tacticalCamera.transform.rotation;healthBar.localScale=Vector3.one*(BattleBoardLayout.Scale*Mathf.Clamp(Vector3.Distance(tacticalCamera.transform.position,healthBar.position)/34f,1f,1.9f));}}
}
