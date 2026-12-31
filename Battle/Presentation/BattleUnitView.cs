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
    private Vector3 groundedAt;
    private Quaternion groundedTurn;
    private BattleGroundRing ring;

    public void Initialize(BattleUnitState state,Camera camera=null,System.Func<Vector3, float> groundUnder=null)
    {
        ground=groundUnder;
        tacticalCamera=camera;
        BattleUnitId = state != null ? state.UnitId : -1;
        Snapshot = state?.Snapshot;
        figureRoot = new GameObject("Figures").transform;
        figureRoot.SetParent(transform, false);
        figureRoot.localRotation = Quaternion.Euler(0f,
            state != null && state.Side == BattleSide.Defender ? 180f : 0f, 0f);
        BattleUnitVisualFactory.Populate(this, state, figureRoot, figures);
        animationAdapter = gameObject.AddComponent<BattleUnitAnimator>();
        animationAdapter.Rebuild(figures, Snapshot);
        foreach (var figure in figures) places.Add(figure != null ? figure.transform.localPosition : Vector3.zero);
        ring = BattleGroundRing.Create(transform, (state?.Side ?? BattleSide.Attacker) == BattleSide.Attacker
            ? new Color(.25f, .58f, 1f, .95f) : new Color(1f, .27f, .18f, .95f), 3.05f, ground);
        selectionRing = ring.gameObject;
        FigureHeight = BattleUnitVisualFactory.MeasureFigureHeight(figures, transform);
        CreateHealthBar(FigureHeight);
    }

    public void Face(Vector3 target)=>FaceDirection(target-transform.position);
    public void FaceDirection(Vector3 direction){direction.y=0f;if(direction.sqrMagnitude>.001f&&figureRoot!=null){desiredFacing=Quaternion.LookRotation(direction,Vector3.up);hasDesiredFacing=true;figureRoot.rotation=desiredFacing;}}
    // Where the enemy is. Whoever has nothing else to do looks that way.
    private Vector3 enemyDirection;
    public void Watch(Vector3 enemy) { enemyDirection = enemy - transform.position; enemyDirection.y = 0f; }
    /// <summary>Height of the tallest figure.</summary>
    public float FigureHeight { get; private set; } = 1f;
    public void PlayAttack(int weaponIndex, bool ranged) => animationAdapter?.PlayAttack(Snapshot, weaponIndex, ranged);
    public void PlayHit() => animationAdapter?.Play(UnitAnimationAction.Hit);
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
    private const float FallenStay = 2.4f; // seconds the fallen lie on the field
    private readonly HashSet<int> fallen = new();
    private bool counted, vanishing;

    private System.Collections.IEnumerator Vanish()
    {
        yield return new WaitForSecondsRealtime(FallenStay);
        vanishing = false;
        Lifecycle = VisualLifecycle.Hidden;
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
        yield return new WaitForSecondsRealtime(.35f);
    }
    public void SetFortified(bool value)=>animationAdapter?.SetFortified(value);
    /// <summary>
    /// Walks a smoothed version of the cell path at constant speed with eased start and stop,
    /// turning gradually to follow the curve.
    /// </summary>
    public System.Collections.IEnumerator Traverse(IReadOnlyList<Vector3> path, float speed, System.Func<Vector3, float> groundRelief = null)
    {
        presenting = true;
        hasDesiredFacing = false;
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
            float travelled = 0f, velocity = 0f;
            animationAdapter?.SetWalking(true);
            UnitSounds.Moves(this, Snapshot?.UnitData, Snapshot?.SourceUnit != null ? Snapshot.SourceUnit.equippedArmor : null);
            while (travelled < length - .0001f)
            {
                float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
                UnitVisualMotion.Advance(cruise, acceleration, length, dt, ref velocity, ref travelled);
                Vector3 position = UnitVisualMotion.Sample(points, distances, travelled);
                if (groundRelief != null) position.y += groundRelief(position);
                transform.position = position;
                UnitVisualMotion.Turn(figureRoot, points, distances, travelled,
                    UnitVisualMotion.Lookahead * BattleBoardLayout.Scale, UnitVisualMotion.TurnSpeed, dt);
                animationAdapter?.SetLocomotionScale(Mathf.Lerp(.55f, 1f, velocity / cruise));
                if (travelled < length - .0001f) yield return null;
            }
            animationAdapter?.SetLocomotionScale(1f);
            animationAdapter?.SetWalking(false);
        }
        if (path.Count > 0) transform.position = path[path.Count - 1];
        targetPosition = transform.position;
        presenting = false;
    }

    public void Sync(BattleUnitState state, Vector3 worldPosition, bool visible, bool selected)
    {
        if (state == null)
        {
            gameObject.SetActive(false);
            return;
        }

        bool preserve = Lifecycle != VisualLifecycle.Normal && Lifecycle != VisualLifecycle.Hidden;
        gameObject.SetActive(visible || preserve);
        if (!visible && !preserve)
            return;

        if(!presenting && Lifecycle != VisualLifecycle.Dying) targetPosition = worldPosition;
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
        if(preserve)deferredFigureCount=desiredFigures;else SetFigureCount(desiredFigures);

        if (ring != null) ring.SetSelected(selected);
        if(healthBar!=null){float ratio=Mathf.Clamp01(state.CurrentHealth/(float)Mathf.Max(1,state.Snapshot?.MaximumHealth??1));healthFill.localScale=new Vector3(.6f*ratio,.07f,.018f);healthFill.localPosition=new Vector3((ratio-1f)*.3f,0f,-.012f);SetColor(healthFill.gameObject,ratio>.6f?new Color(.36f,.78f,.3f):ratio>.3f?new Color(.95f,.7f,.2f):new Color(.92f,.26f,.18f));healthBar.gameObject.SetActive(visible);}
    }

    private void CreateHealthBar(float figureHeight)
    {
        const float s=BattleBoardLayout.Scale;
        // Floats just above the tallest figure, so it suits both people and large creatures or vehicles.
        healthBar=new GameObject("Compact HP Bar").transform;healthBar.SetParent(transform,false);healthBar.localPosition=new Vector3(0f,figureHeight>.01f?figureHeight+.25f*s:.9f*s,0f);healthBar.localScale=Vector3.one*s;
        if(barMaterial==null)barMaterial=BattlefieldScenery.MarkMaterial("Battle Health Bar",true,20);
        if(fillMaterial==null)fillMaterial=BattlefieldScenery.MarkMaterial("Battle Health",true,21);
        var background=GameObject.CreatePrimitive(PrimitiveType.Cube);background.name="Background";background.transform.SetParent(healthBar,false);background.transform.localScale=new Vector3(.66f,.11f,.025f);Destroy(background.GetComponent<Collider>());Use(background,barMaterial);SetColor(background,new Color(.04f,.04f,.04f,.9f));
        var fill=GameObject.CreatePrimitive(PrimitiveType.Cube);fill.name="Health";fill.transform.SetParent(healthBar,false);fill.transform.localScale=new Vector3(.6f,.07f,.018f);fill.transform.localPosition=new Vector3(0f,0f,-.006f);Destroy(fill.GetComponent<Collider>());Use(fill,fillMaterial);SetColor(fill,new Color(.18f,.8f,.25f));healthFill=fill.transform;
    }
    private static Material barMaterial, fillMaterial;
    private static void Use(GameObject go,Material material){if(material==null)return;var renderer=go.GetComponent<Renderer>();renderer.sharedMaterial=material;renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;}
    private static void SetColor(GameObject go,Color color){var renderer=go.GetComponent<Renderer>();var block=new MaterialPropertyBlock();block.SetColor("_BaseColor",color);block.SetColor("_Color",color);block.SetVector("_Shape",new Vector4(1f,2f,0f,1f));renderer.SetPropertyBlock(block);}

    // As a unit loses health its soldiers fall one by one, from the last rank forward.
    private void SetFigureCount(int count)
    {
        bool first = !counted;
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

        // Snap-free settling for non-animated position changes (deployment edits, reloads).
        Vector3 previous = transform.position;
        transform.position = Vector3.SmoothDamp(previous, targetPosition, ref settleVelocity, .12f, Mathf.Infinity, Mathf.Min(Time.unscaledDeltaTime, .05f));
        Vector3 movement = targetPosition - previous;
        movement.y = 0f;
        if (figureRoot == null) return;
        if (movement.sqrMagnitude > 0.01f)
        {
            desiredFacing = Quaternion.LookRotation(movement.normalized, Vector3.up);
            hasDesiredFacing = true;
        }
        else if (Lifecycle == VisualLifecycle.Normal && enemyDirection.sqrMagnitude > 0.01f)
        {
            desiredFacing = Quaternion.LookRotation(enemyDirection, Vector3.up);
            hasDesiredFacing = true;
        }
        if (hasDesiredFacing)
            figureRoot.rotation = Quaternion.Slerp(figureRoot.rotation, desiredFacing, 1f - Mathf.Exp(-8f * Time.unscaledDeltaTime));
    }
    // Everybody stands on the ground below his own feet, also on a slope.
    private void StandOnGround()
    {
        if (ground == null || figureRoot == null) return;
        if ((transform.position - groundedAt).sqrMagnitude < 1e-7f && Quaternion.Angle(figureRoot.rotation, groundedTurn) < .1f) return;
        groundedAt = transform.position;
        groundedTurn = figureRoot.rotation;
        for (int i = 0; i < figures.Count; i++)
        {
            if (figures[i] == null) continue;
            Vector3 spot = figureRoot.TransformPoint(places[i]);
            figures[i].transform.localPosition = places[i] + Vector3.up * (ground(spot) - transform.position.y);
        }
    }

    private void LateUpdate(){StandOnGround();if(healthBar!=null&&tacticalCamera!=null){healthBar.rotation=tacticalCamera.transform.rotation;healthBar.localScale=Vector3.one*(BattleBoardLayout.Scale*Mathf.Clamp(Vector3.Distance(tacticalCamera.transform.position,healthBar.position)/34f,1f,1.9f));}}
}
