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

    public void Initialize(BattleUnitState state,Camera camera=null)
    {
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
        selectionRing = BattleUnitVisualFactory.CreateSelectionRing(transform, state?.Side ?? BattleSide.Attacker);
        selectionRing.SetActive(true);
        CreateHealthBar(BattleUnitVisualFactory.MeasureFigureHeight(figures, transform));
    }

    public void Face(Vector3 target)=>FaceDirection(target-transform.position);
    public void FaceDirection(Vector3 direction){direction.y=0f;if(direction.sqrMagnitude>.001f&&figureRoot!=null){desiredFacing=Quaternion.LookRotation(direction,Vector3.up);hasDesiredFacing=true;figureRoot.rotation=desiredFacing;}}
    public void PlayAttack(int weaponIndex, bool ranged) => animationAdapter?.PlayAttack(Snapshot, weaponIndex, ranged);
    public void PlayHit() => animationAdapter?.Play(UnitAnimationAction.Hit);
    public void PlayDeath() => animationAdapter?.Play(UnitAnimationAction.Death);
    public void PlayRout() => animationAdapter?.Play(UnitAnimationAction.Rout);
    public Vector3 ProjectileOrigin => animationAdapter != null
        ? animationAdapter.ProjectileOrigin(transform.position + Vector3.up * (.35f * BattleBoardLayout.Scale)) : transform.position + Vector3.up * (.35f * BattleBoardLayout.Scale);
    public System.Collections.IEnumerator WaitForProjectileRelease()
    {
        if (animationAdapter != null) yield return animationAdapter.WaitForRelease();
    }
    public void BeginPresentation(bool dying=false,bool retreating=false)
    { Lifecycle=dying?VisualLifecycle.Dying:retreating?VisualLifecycle.Retreating:VisualLifecycle.PresentingAction; gameObject.SetActive(true); }
    public void FinishPresentation(bool hide=false)
    {
        Lifecycle=hide?VisualLifecycle.Hidden:VisualLifecycle.Normal;
        if(deferredFigureCount>=0){SetFigureCount(deferredFigureCount);deferredFigureCount=-1;}
        if(hide)gameObject.SetActive(false);
    }
    public System.Collections.IEnumerator Lunge(Vector3 target, int weaponIndex = -1, float distance = .28f * BattleBoardLayout.Scale)
    {
        if(figureRoot==null)yield break;Vector3 start=figureRoot.localPosition;Vector3 direction=transform.InverseTransformDirection(target-transform.position);direction.y=0f;direction=direction.sqrMagnitude>.001f?direction.normalized:Vector3.forward;
        float t=0f;while(t<1f){t+=Time.unscaledDeltaTime*7f;figureRoot.localPosition=Vector3.Lerp(start,start+direction*distance,Mathf.Clamp01(t));yield return null;}
        PlayAttack(weaponIndex, false);yield return new WaitForSecondsRealtime(.16f);t=0f;while(t<1f){t+=Time.unscaledDeltaTime*8f;figureRoot.localPosition=Vector3.Lerp(start+direction*distance,start,Mathf.Clamp01(t));yield return null;}figureRoot.localPosition=start;
    }
    public void SetFortified(bool value)=>animationAdapter?.SetFortified(value);
    /// <summary>
    /// Walks a smoothed version of the cell path at constant speed with eased start and stop,
    /// turning gradually to follow the curve.
    /// </summary>
    public System.Collections.IEnumerator Traverse(IReadOnlyList<Vector3> path,float speed)
    {
        presenting=true;
        hasDesiredFacing=false;
        var route=BuildSmoothRoute(transform.position,path);
        float length=0f;var distances=new float[route.Count];
        for(int i=1;i<route.Count;i++){length+=Vector3.Distance(route[i-1],route[i]);distances[i]=length;}
        if(length>.001f)
        {
            animationAdapter?.SetWalking(true);
            float cruise=Mathf.Max(.1f,speed)*BattleBoardLayout.Scale*.8f;
            float ramp=Mathf.Min(.3f,length/cruise);
            float duration=length/cruise+ramp;
            float elapsed=0f;int segment=1;
            while(elapsed<duration)
            {
                elapsed=Mathf.Min(duration,elapsed+Mathf.Min(Time.unscaledDeltaTime,.05f));
                // Trapezoidal speed profile: accelerate over 'ramp', cruise, then decelerate over 'ramp'.
                float travelled,velocity;
                if(elapsed<ramp){travelled=.5f*cruise*elapsed*elapsed/ramp;velocity=cruise*elapsed/ramp;}
                else if(elapsed<duration-ramp){travelled=cruise*ramp*.5f+cruise*(elapsed-ramp);velocity=cruise;}
                else{float left=duration-elapsed;travelled=length-.5f*cruise*left*left/ramp;velocity=cruise*left/ramp;}
                travelled=Mathf.Clamp(travelled,0f,length);
                while(segment<route.Count-1&&distances[segment]<travelled)segment++;
                float span=Mathf.Max(.0001f,distances[segment]-distances[segment-1]);
                Vector3 position=Vector3.Lerp(route[segment-1],route[segment],(travelled-distances[segment-1])/span);
                Vector3 heading=route[segment]-route[segment-1];heading.y=0f;
                transform.position=position;
                if(heading.sqrMagnitude>.0001f&&figureRoot!=null)
                    figureRoot.rotation=Quaternion.Slerp(figureRoot.rotation,Quaternion.LookRotation(heading,Vector3.up),1f-Mathf.Exp(-9f*Time.unscaledDeltaTime));
                animationAdapter?.SetLocomotionScale(Mathf.Lerp(.55f,1f,velocity/cruise));
                yield return null;
            }
            animationAdapter?.SetLocomotionScale(1f);
            animationAdapter?.SetWalking(false);
        }
        if(path!=null&&path.Count>0)transform.position=path[path.Count-1];
        targetPosition=transform.position;
        presenting=false;
    }

    // Corner-cut (Chaikin) smoothing turns hex-centre zigzags into gentle curves while keeping both endpoints.
    private static List<Vector3> BuildSmoothRoute(Vector3 start,IReadOnlyList<Vector3> path)
    {
        var points=new List<Vector3>{start};
        if(path!=null)foreach(var p in path)if((p-points[points.Count-1]).sqrMagnitude>.0004f)points.Add(p);
        for(int iteration=0;iteration<2&&points.Count>2;iteration++)
        {
            var smoothed=new List<Vector3>(points.Count*2){points[0]};
            for(int i=0;i<points.Count-1;i++)
            {
                Vector3 a=points[i],b=points[i+1];
                if(i>0)smoothed.Add(Vector3.Lerp(a,b,.25f));
                if(i<points.Count-2)smoothed.Add(Vector3.Lerp(a,b,.75f));
            }
            smoothed.Add(points[points.Count-1]);
            points=smoothed;
        }
        return points;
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

        if(!presenting) targetPosition = worldPosition;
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

        if (selectionRing != null)
            selectionRing.transform.localScale = (selected
                ? new Vector3(0.62f, 0.014f, 0.62f)
                : new Vector3(0.48f, 0.01f, 0.48f)) * BattleBoardLayout.Scale;
        if(healthBar!=null){float ratio=Mathf.Clamp01(state.CurrentHealth/(float)Mathf.Max(1,state.Snapshot?.MaximumHealth??1));healthFill.localScale=new Vector3(.6f*ratio,.045f,.018f);healthFill.localPosition=new Vector3((ratio-1f)*.3f,0f,-.012f);healthBar.gameObject.SetActive(visible);}
    }

    private void CreateHealthBar(float figureHeight)
    {
        const float s=BattleBoardLayout.Scale;
        // Floats just above the tallest figure, so it suits both people and large creatures or vehicles.
        healthBar=new GameObject("Compact HP Bar").transform;healthBar.SetParent(transform,false);healthBar.localPosition=new Vector3(0f,figureHeight>.01f?figureHeight+.25f*s:.9f*s,0f);healthBar.localScale=Vector3.one*s;
        var background=GameObject.CreatePrimitive(PrimitiveType.Cube);background.name="Background";background.transform.SetParent(healthBar,false);background.transform.localScale=new Vector3(.64f,.075f,.025f);Destroy(background.GetComponent<Collider>());SetColor(background,new Color(.04f,.04f,.04f,.9f));
        var fill=GameObject.CreatePrimitive(PrimitiveType.Cube);fill.name="Health";fill.transform.SetParent(healthBar,false);fill.transform.localScale=new Vector3(.6f,.045f,.018f);fill.transform.localPosition=new Vector3(0f,0f,-.006f);Destroy(fill.GetComponent<Collider>());SetColor(fill,new Color(.18f,.8f,.25f));healthFill=fill.transform;
    }
    private static void SetColor(GameObject go,Color color){var renderer=go.GetComponent<Renderer>();var block=new MaterialPropertyBlock();block.SetColor("_BaseColor",color);block.SetColor("_Color",color);renderer.SetPropertyBlock(block);}

    private void SetFigureCount(int count){for(int i=0;i<figures.Count;i++)if(figures[i]!=null)figures[i].SetActive(i<count);}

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
        if (hasDesiredFacing)
            figureRoot.rotation = Quaternion.Slerp(figureRoot.rotation, desiredFacing, 1f - Mathf.Exp(-8f * Time.unscaledDeltaTime));
    }
    private void LateUpdate(){if(healthBar!=null&&tacticalCamera!=null)healthBar.rotation=tacticalCamera.transform.rotation;}
}
