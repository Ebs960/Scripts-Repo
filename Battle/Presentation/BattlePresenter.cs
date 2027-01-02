using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>World-space tactical presentation. It observes authority and never mutates it.</summary>
public sealed class BattlePresenter : MonoBehaviour
{
    [Flags] public enum CellOverlay { None=0, Move=1, Attack=2, Invalid=4, Objective=8, Reinforcement=16, RetreatExit=32, RetreatPath=64, Suspected=128, Detected=256, Identified=512 }
    private BattleManager manager;
    private GameObject root;
    private BattleBoardView board;
    private Transform unitsRoot;
    private const string BattlefieldLayerName = "Battlefield";
    private int battlefieldLayer = -1;
    private readonly Dictionary<int,BattleUnitView> unitViews=new();
    private readonly HashSet<int> moves=new(), attacks=new();
    private readonly Dictionary<int,CellOverlay> overlays=new();
    private int selected=-1, battleId=-1;
    private readonly Queue<BattlePresentationEvent> presentationQueue=new();
    private readonly List<GameObject> temporaryEffects=new();
    private Coroutine queueRoutine;
    public bool IsPresenting=>queueRoutine!=null||presentationQueue.Count>0;
    public event Action PresentationQueueDrained;
    /// <summary>Whether a battlefield with units on it is in view.</summary>
    public bool ShowsBattle=>root!=null&&root.activeInHierarchy&&unitViews.Count>0;
    /// <summary>The winners still on the field cheer.</summary>
    public System.Collections.IEnumerator Celebrate(BattleSide winner)
    {
        var session=manager?.ActiveBattle;if(session==null)yield break;
        foreach(var unit in session.Units)if(unit!=null&&unit.Side==winner&&unit.IsAliveAndActive&&unitViews.TryGetValue(unit.UnitId,out var view)&&view!=null&&view.gameObject.activeInHierarchy)view.PlayVictory();
        yield return new WaitForSecondsRealtime(3f);
    }
    private BattleDomain? visibleDomain;
    public event Action<int, UnityEngine.EventSystems.PointerEventData.InputButton> CellClicked;
    public event Action<int> CellPointerEntered;
    public event Action<int> CellPointerExited;
    public string VisibleLayerName=>visibleDomain?.ToString()??"All";
    public BattleBoardLayout Layout=>board!=null?board.Layout:null;
    public void ResetTransientPresentation()=>ClearUnits();

    public static BattlePresenter GetOrCreate(BattleManager manager){var p=manager.GetComponent<BattlePresenter>();return p!=null?p:manager.gameObject.AddComponent<BattlePresenter>();}
    public void Bind(BattleManager battleManager){if(manager==battleManager)return;manager=battleManager;manager.BattleStarted+=Present;manager.BattleStateChanged+=Present;manager.BattlePreviewClosed+=Hide;manager.BattleActionPresented+=PresentAction;Build();}
    private void OnDestroy(){ClearUnits();if(manager!=null){manager.BattleStarted-=Present;manager.BattleStateChanged-=Present;manager.BattlePreviewClosed-=Hide;manager.BattleActionPresented-=PresentAction;}}
    public void CycleLayer(){visibleDomain=visibleDomain switch{null=>BattleDomain.Land,BattleDomain.Land=>BattleDomain.NavalSurface,BattleDomain.NavalSurface=>BattleDomain.Underwater,BattleDomain.Underwater=>BattleDomain.Air,BattleDomain.Air=>BattleDomain.Orbit,BattleDomain.Orbit=>BattleDomain.Space,_=>null};Refresh();}
    public void AdjustZoom(float delta)=>manager?.AdjustTacticalCameraZoom(delta);
    public BattleUnitState GetDisplayedUnitAtCell(int cell){var u=manager?.GetUnitAtCell(cell);return u!=null&&(!visibleDomain.HasValue||u.Domain==visibleDomain)?u:null;}
    public Vector3 GetBattleCellWorldPosition(int cellIndex,BattleDomain domain,BattleDepthBand depth=BattleDepthBand.Surface){if(Layout==null)return Vector3.zero;Vector3 p=Layout.GetCellCenter(cellIndex);p.y+=BattleBoardLayout.DomainHeight(domain,depth);if(domain==BattleDomain.Land)p.y=Layout.Ground!=null?Layout.Ground.Footing(p.x,p.z):p.y+Layout.GetGroundRelief(cellIndex,p);return root!=null?root.transform.TransformPoint(p):p;}
    public void SetOverlays(int selectedCell,IEnumerable<int> moveCells,IEnumerable<int> attackCells){selected=selectedCell;moves.Clear();attacks.Clear();if(moveCells!=null)foreach(int i in moveCells)moves.Add(i);if(attackCells!=null)foreach(int i in attackCells)attacks.Add(i);RefreshOverlays();}
    public void SetRichOverlays(Dictionary<int,CellOverlay> states){overlays.Clear();if(states!=null)foreach(var p in states)overlays[p.Key]=p.Value;RefreshOverlays();}

    public void Present(BattleSession session)
    {
        Build();if(session==null){Hide();return;}root.SetActive(true);
        if(battleId!=session.BattleId)
        {
            ClearUnits();
            PositionBattlefieldAwayFromCampaign(session);
            board.Build(session,manager?.ResolveCampaignBiomeVisuals(),manager?.TacticalBiomeVisuals);
            SetLayerRecursively(root.transform, ResolveBattlefieldLayer());
            battleId=session.BattleId;
            manager?.FrameTacticalBattlefield(TransformBounds(root.transform, board.Layout.Bounds));
        }
        Refresh();
    }
    private void Refresh(){var session=manager?.ActiveBattle;if(session==null||Layout==null)return;RefreshOverlays();var live=liveUnitIds;live.Clear();createdViews.Clear();
        foreach(var unit in session.Units){if(unit==null)continue;live.Add(unit.UnitId);if(!unitViews.TryGetValue(unit.UnitId,out var view)||view==null){var go=new GameObject($"Tactical Unit {unit.UnitId}");go.transform.SetParent(unitsRoot,false);view=go.AddComponent<BattleUnitView>();view.Initialize(unit,manager?.TacticalCamera,Layout.Ground!=null&&unit.Domain==BattleDomain.Land?GroundUnder:null);unitViews[unit.UnitId]=view;createdViews.Add(unit);}
            bool inCell=unit.CellIndex>=0&&unit.CellIndex<session.Map.CellCount;var detection=inCell?manager.GetDetectionLevel(session.ActiveSide,unit):BattleDetectionLevel.Undetected;bool visible=inCell&&unit.IsAliveAndActive&&(unit.Side==session.ActiveSide||detection>=BattleDetectionLevel.Detected)&&(!visibleDomain.HasValue||unit.Domain==visibleDomain);Vector3 local=inCell?Layout.GetUnitPosition(session,unit):Vector3.zero;view.Sync(unit,root.transform.TransformPoint(local),inCell,visible,selected==unit.CellIndex);SetLayerRecursively(view.transform, ResolveBattlefieldLayer());}
        FaceNewViewsTowardEnemy(session);
        WatchNearestEnemies(session);
        board.RefreshFortifications(session);
        var stale=staleUnitIds;stale.Clear();foreach(var p in unitViews)if(!live.Contains(p.Key))stale.Add(p.Key);foreach(int id in stale){if(unitViews[id]!=null)Destroy(unitViews[id].gameObject);unitViews.Remove(id);}}
    private readonly List<BattleUnitState> createdViews=new();
    private void WatchNearestEnemies(BattleSession session)
    {
        foreach(var unit in session.Units)
        {
            if(unit==null||!unit.IsAliveAndActive||unit.CellIndex<0||unit.CellIndex>=session.Map.CellCount||!unitViews.TryGetValue(unit.UnitId,out var view)||view==null)continue;
            Vector3 here=Layout.GetCellCenter(unit.CellIndex),nearest=Vector3.zero;float best=float.MaxValue;
            foreach(var other in session.Units)
            {
                if(other==null||other.Side==unit.Side||!other.IsAliveAndActive||other.CellIndex<0||other.CellIndex>=session.Map.CellCount)continue;
                Vector3 there=Layout.GetCellCenter(other.CellIndex);float distance=(there-here).sqrMagnitude;
                if(other.UnitId==view.Rival)distance*=.3f; // the one it is fighting with matters more than a closer one
                if(distance<best){best=distance;nearest=there;}
            }
            if(best<float.MaxValue)view.Watch(view.transform.position+root.transform.TransformVector(nearest-here));
        }
    }
    // New units look at the centre of the opposing force instead of a fixed board direction.
    private void FaceNewViewsTowardEnemy(BattleSession session)
    {
        if(createdViews.Count==0)return;
        foreach(var unit in createdViews)
        {
            if(unit.CellIndex<0||!unitViews.TryGetValue(unit.UnitId,out var view)||view==null)continue;
            Vector3 sum=Vector3.zero;int count=0;
            foreach(var other in session.Units)
                if(other!=null&&other.Side!=unit.Side&&other.CellIndex>=0&&other.CellIndex<session.Map.CellCount){sum+=Layout.GetCellCenter(other.CellIndex);count++;}
            if(count>0)view.FaceDirection(root.transform.TransformVector(sum/count-Layout.GetCellCenter(unit.CellIndex)));
        }
        createdViews.Clear();
    }
    private void RefreshOverlays(){var session=manager?.ActiveBattle;if(session==null||board==null)return;for(int i=0;i<session.Map.CellCount;i++){overlays.TryGetValue(i,out var state);if(moves.Contains(i))state|=CellOverlay.Move;if(attacks.Contains(i))state|=CellOverlay.Attack;board.SetOverlay(i,state,i==selected);}}
    private void PresentAction(BattlePresentationEvent action)
    {
        if(action==null||Layout==null)return;
        PreserveAffectedViews(action);
        presentationQueue.Enqueue(action);
        manager?.TacticalInput?.SetCommandInputLocked(true);
        if(queueRoutine==null)queueRoutine=StartCoroutine(DrainPresentationQueue());
    }
    private void PreserveAffectedViews(BattlePresentationEvent action)
    {
        if(unitViews.TryGetValue(action.UnitId,out var actor))actor.BeginPresentation(retreating:action.Type==BattlePresentationEventType.Retreat||action.Type==BattlePresentationEventType.Embark||action.Type==BattlePresentationEventType.Recover);
        if(unitViews.TryGetValue(action.TargetUnitId,out var target))target.BeginPresentation(action.Died);
        foreach(var damage in action.SplashDamage)if(unitViews.TryGetValue(damage.TargetUnitId,out var splash))splash.BeginPresentation(damage.Died);
    }
    private System.Collections.IEnumerator DrainPresentationQueue()
    {
        while(presentationQueue.Count>0)yield return StartCoroutine(PlaySequence(presentationQueue.Dequeue()));
        queueRoutine=null;manager?.TacticalInput?.SetCommandInputLocked(false);PresentationQueueDrained?.Invoke();
    }
    private System.Collections.IEnumerator PlaySequence(BattlePresentationEvent action)
    {
        switch(action.Type)
        {
            case BattlePresentationEventType.Move:case BattlePresentationEventType.Retreat:
                if(unitViews.TryGetValue(action.UnitId,out var moving)){if(action.Type==BattlePresentationEventType.Retreat)moving.PlayRout();var points=BuildPath(action);System.Func<Vector3,float> relief=manager.GetBattleUnit(action.UnitId)?.Domain==BattleDomain.Land?SampleWorldGroundRelief:null;yield return StartCoroutine(moving.Traverse(points,6f,relief));yield return new WaitForSecondsRealtime(.12f);moving.FinishPresentation(action.Type==BattlePresentationEventType.Retreat&&manager?.GetBattleUnit(action.UnitId)?.HasRetreated==true);}break;
            case BattlePresentationEventType.Attack:yield return StartCoroutine(PlayAttack(action));break;
            case BattlePresentationEventType.Defend:if(unitViews.TryGetValue(action.UnitId,out var defending)){defending.SetFortified(true);defending.FinishPresentation();}yield return new WaitForSecondsRealtime(.15f);break;
            case BattlePresentationEventType.Embark:case BattlePresentationEventType.Recover:yield return StartCoroutine(PlayTransfer(action,true));break;
            case BattlePresentationEventType.Disembark:case BattlePresentationEventType.Launch:yield return StartCoroutine(PlayTransfer(action,false));break;
            default:if(unitViews.TryGetValue(action.UnitId,out var unit))unit.FinishPresentation();yield return new WaitForSecondsRealtime(.12f);break;
        }
    }
    private List<Vector3> BuildPath(BattlePresentationEvent action)
    {
        var points = new List<Vector3>(action.Path.Count);
        var state = manager.GetBattleUnit(action.UnitId);
        int first = action.Path.Count > 0 && action.Path[0] == action.SourceCell ? 1 : 0;
        for (int i = first; i < action.Path.Count; i++)
            points.Add(GetBattleCellWorldPosition(action.Path[i], state?.Domain ?? BattleDomain.Land,
                state?.DepthBand ?? BattleDepthBand.Surface));
        return points;
    }
    private float SampleWorldGroundRelief(Vector3 position)
    {
        Vector3 local = root.transform.InverseTransformPoint(position);
        return root.transform.TransformVector(Vector3.up * Layout.GetPathHeight(local)).y;
    }
    private float GroundUnder(Vector3 position)
    {
        Vector3 local = root.transform.InverseTransformPoint(position);
        local.y = Layout.GetPathHeight(local);
        return root.transform.TransformPoint(local).y;
    }
    private System.Collections.IEnumerator PlayTransfer(BattlePresentationEvent action,bool hide)
    {if(!unitViews.TryGetValue(action.UnitId,out var unit))yield break;Vector3 destination=action.TargetCell>=0?GetBattleCellWorldPosition(action.TargetCell,manager.GetBattleUnit(action.UnitId)?.Domain??BattleDomain.Land,manager.GetBattleUnit(action.UnitId)?.DepthBand??BattleDepthBand.Surface):unit.transform.position;if(action.TargetUnitId>=0&&unitViews.TryGetValue(action.TargetUnitId,out var host))destination=host.transform.position;unit.gameObject.SetActive(true);unit.Face(destination);yield return StartCoroutine(unit.Traverse(new[]{destination},5f));yield return new WaitForSecondsRealtime(.15f);unit.FinishPresentation(hide);}

    private System.Collections.IEnumerator PlayAttack(BattlePresentationEvent action)
    {
        if(!unitViews.TryGetValue(action.UnitId,out var attacker))yield break;
        unitViews.TryGetValue(action.TargetUnitId,out var defender);
        var attackerState=manager.GetBattleUnit(action.UnitId);
        Vector3 target=defender!=null?defender.transform.position:GetBattleCellWorldPosition(action.TargetCell,attackerState?.Domain??BattleDomain.Land,attackerState?.DepthBand??BattleDepthBand.Surface);
        if(defender!=null){attacker.TurnTo(defender);if(!action.Died)defender.TurnTo(attacker);}else attacker.Face(target);
        if(action.IsRanged||UnitSounds.Fires(attacker.Snapshot,action.WeaponIndex))yield return StartCoroutine(Shoot(attacker,defender,action.WeaponIndex,action.AttackProfile,action.ProjectileCount,target));
        else
        {
            yield return StartCoroutine(attacker.CloseIn(defender));
            UnitSounds.Roars(attacker.Snapshot,attacker.transform.position,attacker.Standing);
            yield return StartCoroutine(attacker.Strike(action.WeaponIndex));
        }

        UnitSounds.Hits(attacker.Snapshot,defender!=null?defender.Snapshot:null,action.WeaponIndex,action.IsRanged,target,attacker.Standing,true);
        if(defender!=null){UnitSounds.Wails(defender.Snapshot,defender.transform.position,defender.Standing,action.Died);if(action.Died)defender.PlayDeath();else defender.PlayHit();}
        foreach(var damage in action.SplashDamage)if(unitViews.TryGetValue(damage.TargetUnitId,out var splash)){if(damage.Died)splash.PlayDeath();else splash.PlayHit();}
        yield return new WaitForSecondsRealtime(action.Died ? .8f : .3f);
        if(defender!=null)defender.FinishPresentation(action.Died);
        foreach(var damage in action.SplashDamage)if(unitViews.TryGetValue(damage.TargetUnitId,out var splash))splash.FinishPresentation(damage.Died);
        // Everybody finishes his blow before the answer comes.
        yield return StartCoroutine(attacker.FinishAttack());

        var counter=action.CounterAttack;
        bool attackerDied=counter?.Damage?.Died??false;
        if(counter!=null&&unitViews.TryGetValue(counter.AttackerUnitId,out var counterView)&&unitViews.TryGetValue(counter.TargetUnitId,out var counterTarget))
        {
            Vector3 counterPoint=counterTarget.transform.position;
            counterView.BeginPresentation();
            counterView.TurnTo(counterTarget);
            if(counter.IsRanged||UnitSounds.Fires(counterView.Snapshot,counter.WeaponIndex))yield return StartCoroutine(Shoot(counterView,counterTarget,counter.WeaponIndex,null,1,counterPoint));
            else
            {
                UnitSounds.Roars(counterView.Snapshot,counterView.transform.position,counterView.Standing);
                yield return StartCoroutine(counterView.Strike(counter.WeaponIndex));
            }
            UnitSounds.Hits(counterView.Snapshot,counterTarget.Snapshot,counter.WeaponIndex,counter.IsRanged,counterPoint,counterView.Standing,true);
            UnitSounds.Wails(counterTarget.Snapshot,counterTarget.transform.position,counterTarget.Standing,attackerDied);if(attackerDied)counterTarget.PlayDeath();else counterTarget.PlayHit();
            yield return new WaitForSecondsRealtime(attackerDied ? .8f : .3f);
            yield return StartCoroutine(counterView.FinishAttack());
            counterView.FinishPresentation();
        }
        if(!attackerDied)yield return StartCoroutine(attacker.StepBack());
        attacker.FinishPresentation(attackerDied);
    }

    private BattleShots shots;
    private readonly List<Vector3> muzzles=new(), marks=new();

    /// <summary>Everybody of a unit fires. Returns when the first shot comes down.</summary>
    private System.Collections.IEnumerator Shoot(BattleUnitView from,BattleUnitView to,int weaponIndex,BattleAttackProfile special,int projectiles,Vector3 target)
    {
        from.PlayAttack(weaponIndex,true);
        yield return from.WaitForProjectileRelease();
        var style=special!=null&&special.projectilePrefab!=null?BattleShots.Style.None:BattleShots.StyleOf(from.Snapshot,weaponIndex);
        if(style==BattleShots.Style.None||shots==null)
        {
            Vector3 impactPoint=target+Vector3.up*(.3f*BattleBoardLayout.Scale);
            if(projectiles>1){StartCoroutine(PlayProjectile(from.Snapshot,weaponIndex,special,from.ProjectileOrigin,impactPoint,false));yield return new WaitForSecondsRealtime(.12f);}
            yield return StartCoroutine(PlayProjectile(from.Snapshot,weaponIndex,special,from.ProjectileOrigin,impactPoint));
            yield break;
        }
        muzzles.Clear();marks.Clear();
        from.Muzzles(style,target,muzzles);
        if(to!=null)to.Marks(style,marks);
        if(muzzles.Count==0)muzzles.Add(from.ProjectileOrigin);
        if(marks.Count==0)marks.Add(target+Vector3.up*(.3f*BattleBoardLayout.Scale));
        // Ammunition with a model of its own is fired as it is.
        if(BattleShots.IsThrown(style)&&BattleProjectileVisualResolver.Resolve(from.Snapshot,weaponIndex,special).Prefab!=null)
        {
            int count=Mathf.Min(muzzles.Count,12);
            for(int i=1;i<count;i++)StartCoroutine(FireLater(.28f*i/count,from.Snapshot,weaponIndex,muzzles[i],marks[i*5%marks.Count],style,i));
            UnitSounds.Launches(style,muzzles[0],0);
            yield return StartCoroutine(PlayProjectile(from.Snapshot,weaponIndex,special,muzzles[0],marks[0]));
            yield break;
        }
        bool burst=from.Snapshot?.UnitData!=null&&from.Snapshot.UnitData.unitType==CombatCategory.MachineGun;
        yield return shots.Fire(style,manager.TacticalCamera,muzzles,marks,to!=null?to.Floor:null,to!=null?to.Ground:BattleShotGround.Land,to!=null&&UnitSounds.Rings(to.Snapshot),burst);
    }
    private System.Collections.IEnumerator FireLater(float delay,BattleUnitSnapshot snapshot,int weaponIndex,Vector3 from,Vector3 to,BattleShots.Style style,int number)
    {yield return new WaitForSecondsRealtime(delay);UnitSounds.Launches(style,from,number);yield return StartCoroutine(PlayProjectile(snapshot,weaponIndex,null,from,to,false));}

    private System.Collections.IEnumerator PlayProjectile(BattleUnitSnapshot snapshot,int weaponIndex,BattleAttackProfile specialProfile,Vector3 from,Vector3 to,bool showImpact=true)
    {
        BattleProjectileVisual visual=BattleProjectileVisualResolver.Resolve(snapshot,weaponIndex,specialProfile);
        if(visual.TravelType==BattleProjectileTravelType.Beam){var beam=RentEffect(null,PrimitiveType.Cube,(from+to)*.5f,"Presentation-only beam");Vector3 delta=to-from;beam.transform.SetPositionAndRotation((from+to)*.5f,Quaternion.LookRotation(delta));float beamWidth=(specialProfile!=null?.08f:.035f)*BattleBoardLayout.Scale;beam.transform.localScale=new Vector3(beamWidth,beamWidth,delta.magnitude);yield return new WaitForSecondsRealtime(specialProfile!=null?.18f:.1f);ReleaseEffect(beam);}
        else {GameObject projectile=RentEffect(visual.Prefab,PrimitiveType.Sphere,from,visual.Prefab!=null?"Tactical projectile":"Presentation-only projectile fallback");projectile.transform.localScale=Vector3.Scale(projectile.transform.localScale,visual.Prefab!=null?visual.Scale:visual.Scale*(.12f*BattleBoardLayout.Scale));float distance=Vector3.Distance(from,to),duration=Mathf.Clamp(distance/(visual.Speed*BattleBoardLayout.Scale),.08f,2f),elapsed=0f;Vector3 previous=from;Quaternion lie=AlignThrown(projectile,snapshot,weaponIndex);while(elapsed<duration){elapsed+=Time.unscaledDeltaTime;float t=Mathf.Clamp01(elapsed/duration);Vector3 p=Vector3.Lerp(from,to,t);if(visual.TravelType==BattleProjectileTravelType.BallisticArc||visual.TravelType==BattleProjectileTravelType.Tracer)p.y+=Mathf.Sin(t*Mathf.PI)*visual.ArcHeight*BattleBoardLayout.Scale;Vector3 velocity=p-previous;if(velocity.sqrMagnitude>.00001f)projectile.transform.rotation=Quaternion.LookRotation(velocity)*lie;projectile.transform.position=p;previous=p;yield return null;}ReleaseEffect(projectile);}
        if(showImpact&&visual.ImpactPrefab!=null){var impact=Instantiate(visual.ImpactPrefab,to,Quaternion.identity);Track(impact,$"Tactical impact ({visual.ImpactPrefab.name})");impact.transform.localScale*=specialProfile!=null?1.5f:1f;yield return new WaitForSecondsRealtime(specialProfile!=null?.35f:.2f);DestroyEffect(impact);}
    }
    // A thrown spear is the model that is held in the hand. It is turned so that it flies point first, and made as long as its thrower is tall.
    private Quaternion AlignThrown(GameObject projectile,BattleUnitSnapshot snapshot,int weaponIndex)
    {
        var data=snapshot!=null&&weaponIndex>=0&&weaponIndex<snapshot.WeaponProjectiles.Count?snapshot.WeaponProjectiles[weaponIndex]:null;
        if(data==null||data.category!=GameCombat.ProjectileCategory.Javelin||data.projectilePrefab==null)return Quaternion.identity;
        Quaternion held=projectile.transform.rotation;Bounds bounds=default;bool found=false;
        foreach(var part in projectile.GetComponentsInChildren<Renderer>()){if(found)bounds.Encapsulate(part.bounds);else{bounds=part.bounds;found=true;}}
        if(!found)return Quaternion.identity;
        Vector3 size=bounds.size;Vector3 along=size.y>=size.x&&size.y>=size.z?Vector3.up:size.z>=size.x?Vector3.forward:Vector3.right;
        float length=Mathf.Max(size.x,Mathf.Max(size.y,size.z)),tall=BattleBoardLayout.Scale*.6f;
        foreach(var view in unitViews.Values)if(view!=null&&view.Snapshot==snapshot){tall=view.FigureHeight;break;}
        if(length>.0001f)projectile.transform.localScale*=tall/length;
        return Quaternion.FromToRotation(along,Vector3.forward)*held;
    }
    private void Track(GameObject effect,string effectName){effect.name=effectName;SetLayerRecursively(effect.transform,ResolveBattlefieldLayer());temporaryEffects.Add(effect);foreach(var collider in effect.GetComponentsInChildren<Collider>(true))collider.enabled=false;foreach(var flight in effect.GetComponentsInChildren<LaunchedProjectile>(true))flight.enabled=false;foreach(var body in effect.GetComponentsInChildren<Rigidbody>(true)){body.isKinematic=true;body.detectCollisions=false;body.linearVelocity=Vector3.zero;body.angularVelocity=Vector3.zero;}}
    private void DestroyEffect(GameObject effect){temporaryEffects.Remove(effect);if(effect!=null)Destroy(effect);}

    // ── Pooled projectile and beam visuals ──
    // Projectile bodies are driven entirely by this presenter, so the same object can serve one
    // shot after another. Impact effects stay instantiate-and-destroy: they play themselves.
    private sealed class PooledEffect{public Stack<GameObject> Pool;public Vector3 Scale;public Quaternion Rotation;public TrailRenderer[] Trails;}
    private const int MaxPooledEffectsPerKind=12;
    private readonly Dictionary<GameObject,Stack<GameObject>> prefabEffectPools=new();
    private readonly Stack<GameObject> beamPool=new(), spherePool=new();
    private readonly Dictionary<GameObject,PooledEffect> pooledEffects=new();
    private readonly HashSet<int> liveUnitIds=new();
    private readonly List<int> staleUnitIds=new();

    private GameObject RentEffect(GameObject prefab,PrimitiveType fallback,Vector3 position,string effectName)
    {
        Stack<GameObject> pool;
        if(prefab==null)pool=fallback==PrimitiveType.Cube?beamPool:spherePool;
        else if(!prefabEffectPools.TryGetValue(prefab,out pool)){pool=new Stack<GameObject>();prefabEffectPools.Add(prefab,pool);}

        GameObject effect=null;
        while(pool.Count>0&&effect==null)effect=pool.Pop();
        if(effect==null)
        {
            effect=prefab!=null?Instantiate(prefab):GameObject.CreatePrimitive(fallback);
            pooledEffects[effect]=new PooledEffect{Pool=pool,Scale=effect.transform.localScale,Rotation=effect.transform.rotation,Trails=effect.GetComponentsInChildren<TrailRenderer>(true)};
            Track(effect,effectName);
            effect.transform.position=position;
            return effect;
        }

        var info=pooledEffects[effect];
        effect.transform.localScale=info.Scale;
        effect.transform.SetPositionAndRotation(position,info.Rotation);
        temporaryEffects.Add(effect);
        effect.SetActive(true);
        // A reused trail would otherwise streak from where the previous shot ended.
        for(int i=0;i<info.Trails.Length;i++)if(info.Trails[i]!=null)info.Trails[i].Clear();
        return effect;
    }

    private void ReleaseEffect(GameObject effect)
    {
        temporaryEffects.Remove(effect);
        if(effect==null)return;
        if(pooledEffects.TryGetValue(effect,out var info)&&info.Pool.Count<MaxPooledEffectsPerKind){effect.SetActive(false);info.Pool.Push(effect);return;}
        pooledEffects.Remove(effect);Destroy(effect);
    }

    private void ClearEffectPools()
    {
        foreach(var effect in pooledEffects.Keys)if(effect!=null)Destroy(effect);
        pooledEffects.Clear();prefabEffectPools.Clear();beamPool.Clear();spherePool.Clear();
    }
    private void PositionBattlefieldAwayFromCampaign(BattleSession session)
    {
        Bounds campaignBounds = new Bounds(Vector3.zero, Vector3.zero);
        bool found = false;
        var planets = FindObjectsByType<PlanetGenerator>(FindObjectsInactive.Include);
        for (int p = 0; p < planets.Length; p++)
        {
            var grid = planets[p] != null ? planets[p].Grid : null;
            if (grid == null || grid.tileCenters == null) continue;
            for (int i = 0; i < grid.tileCenters.Length; i++)
            {
                Vector3 center = planets[p].transform.TransformPoint(grid.tileCenters[i]);
                if (!found) { campaignBounds = new Bounds(center, Vector3.zero); found = true; }
                else campaignBounds.Encapsulate(center);
            }
        }

        if (!found)
        {
            var tiles = TileSystem.GetForPlanet(session.PlanetIndex);
            for (int i = 0; tiles != null && i < tiles.TileCount; i++)
            {
                Vector3 center = tiles.GetTileCenterFlat(i);
                if (!found) { campaignBounds = new Bounds(center, Vector3.zero); found = true; }
                else campaignBounds.Encapsulate(center);
            }
        }

        if (!found)
        {
            root.transform.position = new Vector3(10000f, 0f, 10000f);
            return;
        }

        float gap = Mathf.Max(1000f, Mathf.Max(campaignBounds.size.x, campaignBounds.size.z) * 2f + 500f);
        root.transform.position = new Vector3(campaignBounds.max.x + gap, 0f, campaignBounds.max.z + gap);
    }

    private int ResolveBattlefieldLayer()
    {
        if (battlefieldLayer >= 0) return battlefieldLayer;
        battlefieldLayer = LayerMask.NameToLayer(BattlefieldLayerName);
        if (battlefieldLayer < 0)
            throw new System.InvalidOperationException($"Unity layer '{BattlefieldLayerName}' is required for tactical battle rendering.");
        return battlefieldLayer;
    }

    private static void SetLayerRecursively(Transform current, int layer)
    {
        current.gameObject.layer = layer;
        for (int i = 0; i < current.childCount; i++) SetLayerRecursively(current.GetChild(i), layer);
    }

    private static Bounds TransformBounds(Transform transform, Bounds localBounds)
    {
        Vector3 min = localBounds.min, max = localBounds.max;
        Bounds world = new Bounds(transform.TransformPoint(min), Vector3.zero);
        for (int x = 0; x < 2; x++)
        for (int y = 0; y < 2; y++)
        for (int z = 0; z < 2; z++)
            world.Encapsulate(transform.TransformPoint(new Vector3(x == 0 ? min.x : max.x, y == 0 ? min.y : max.y, z == 0 ? min.z : max.z)));
        return world;
    }

    private void Build(){if(root!=null)return;root=new GameObject("Tactical Battlefield");root.transform.SetParent(transform,false);board=new GameObject("Hex Board").AddComponent<BattleBoardView>();board.transform.SetParent(root.transform,false);board.CellClicked+=(i,button)=>CellClicked?.Invoke(i,button);board.CellPointerEntered+=i=>CellPointerEntered?.Invoke(i);board.CellPointerExited+=i=>CellPointerExited?.Invoke(i);unitsRoot=new GameObject("Tactical Unit Visuals").transform;unitsRoot.SetParent(root.transform,false);shots=BattleShots.Create(root.transform,ResolveBattlefieldLayer());root.SetActive(false);}
    private void ClearUnits(){StopAllCoroutines();queueRoutine=null;presentationQueue.Clear();manager?.TacticalInput?.SetCommandInputLocked(false);foreach(var effect in temporaryEffects)if(effect!=null)Destroy(effect);temporaryEffects.Clear();ClearEffectPools();if(shots!=null)shots.Clear();foreach(var p in unitViews)if(p.Value!=null)Destroy(p.Value.gameObject);unitViews.Clear();}
    private void Hide(){ClearUnits();if(board!=null)board.Clear();battleId=-1;if(root!=null)root.SetActive(false);}
}
