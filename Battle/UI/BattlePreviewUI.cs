using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>Non-destructive pre-battle confrontation controller. The screen itself is an authored prefab.</summary>
public sealed partial class BattlePreviewUI : MonoBehaviour
{
    private const string PlanetaryResource = BattleUIUtil.ResourceFolder + "BattleConfrontationPanel";
    private const string SpaceResource = BattleUIUtil.ResourceFolder + "BattleSpaceConfrontationPanel";

    private BattleManager manager;
    private EngagementPreview preview;
    private BattlePreviewPanel panel, planetaryPanel, spacePanel;
    private Coroutine forecastRoutine;
    private readonly BattleAutoResolveEstimator estimator = new();
    private readonly List<CommanderChoice> commanderChoices = new();
    private int commanderChoiceIndex, commandRoleIndex;
    private Civilization previewMusicCiv;
    private struct CommanderChoice { public BattleSide Side; public CommanderCharacterKind Kind; public int Id; public string Name; }

    public static BattlePreviewUI GetOrCreate(BattleManager manager)
    { var existing=manager.GetComponent<BattlePreviewUI>(); return existing!=null?existing:manager.gameObject.AddComponent<BattlePreviewUI>(); }

    public void Bind(BattleManager battleManager)
    {
        if(manager==battleManager)return;
        if(manager!=null){manager.BattlePreviewOpened-=Show;manager.BattlePreviewClosed-=Hide;}
        manager=battleManager;manager.BattlePreviewOpened+=Show;manager.BattlePreviewClosed+=Hide;planetaryPanel=Build(PlanetaryResource);spacePanel=Build(SpaceResource);panel=planetaryPanel;
    }
    private void OnDestroy(){RestorePreviewMusic();if(manager!=null){manager.BattlePreviewOpened-=Show;manager.BattlePreviewClosed-=Hide;}}

    private BattlePreviewPanel Build(string resource)
    {
        var prefab=Resources.Load<BattlePreviewPanel>(resource);
        if(prefab==null){Debug.LogError($"[BattlePreviewUI] Resources/{resource}.prefab is missing. Run Tools > Battle UI > Build Tactical Battle Prefabs.");return null;}
        var view=Instantiate(prefab,transform,false);view.name=prefab.name;
        view.PreviousCommanderButton.onClick.AddListener(PreviousCommander);view.NextCommanderButton.onClick.AddListener(NextCommander);
        view.RoleButton.onClick.AddListener(NextRole);view.AssignButton.onClick.AddListener(AssignSelectedCommander);
        view.RetreatButton.onClick.AddListener(Retreat);view.AutoResolveButton.onClick.AddListener(AutoResolve);
        view.FightButton.onClick.AddListener(BeginManual);view.CancelButton.onClick.AddListener(Cancel);
        SetTooltip(view.PreviousCommanderButton, "Previous Commander: Select the previous available commander.");
        SetTooltip(view.NextCommanderButton, "Next Commander: Select the next available commander.");
        SetTooltip(view.RoleButton, "Commander Role: Change the selected command role.");
        view.gameObject.SetActive(false);
        return view;
    }

    private void Show(EngagementPreview value)
    {
        if(value==null)return;
        if(RoyalStyleOn){preview=value;royalForecast=null;BeginPreviewMusic(value);PopulateCommanderChoices(value);ShowRoyal();RefreshForecast();return;}
        var next=value.Theater==BattleTheater.DeepSpace&&spacePanel!=null?spacePanel:planetaryPanel;
        if(next==null)return;
        if(panel!=null&&panel!=next)panel.gameObject.SetActive(false);
        panel=next;preview=value;
        BeginPreviewMusic(value);
        panel.gameObject.SetActive(true);
        ShowSide(panel.AttackerSide,value,BattleSide.Attacker);ShowSide(panel.DefenderSide,value,BattleSide.Defender);
        panel.SetBattlefield(BuildBattlefield(value));panel.SetButtons(value.AllowsManualBattle,value.AllowsRetreat,value.AllowsCancel);
        PopulateCommanderChoices(value);RefreshForecast();
    }
    public void PresentRestored(EngagementPreview value)=>Show(value);
    private void Hide()
    {
        if (forecastRoutine != null) StopCoroutine(forecastRoutine);
        forecastRoutine = null;
        if (manager != null && manager.IsBattleActive) previewMusicCiv = null;
        else RestorePreviewMusic();
        preview = null;
        HideRoyal();
        if (panel != null) panel.gameObject.SetActive(false);
    }

    private void BeginPreviewMusic(EngagementPreview value)
    {
        var playerCiv = value.Attacker?.owner != null && value.Attacker.owner.isPlayerControlled
            ? value.Attacker.owner
            : value.Defender?.owner != null && value.Defender.owner.isPlayerControlled
                ? value.Defender.owner
                : null;
        if (playerCiv == null || MusicManager.Instance == null) return;
        previewMusicCiv = playerCiv;
        MusicManager.Instance.PlayWarPlaylist(playerCiv);
    }

    private void RestorePreviewMusic()
    {
        if (previewMusicCiv == null || MusicManager.Instance == null) return;
        MusicManager.Instance.RestoreCampaignMusic(previewMusicCiv);
        previewMusicCiv = null;
    }

    private void RefreshForecast()
    {
        if(forecastRoutine!=null)StopCoroutine(forecastRoutine);
        if(!RoyalStyleOn)panel.SetForecastPending();
        forecastRoutine=StartCoroutine(estimator.Estimate(manager,preview,ShowForecast));
    }
    private void ShowForecast(BattleAutoResolveForecast f)
    {
        if(RoyalStyleOn){if(f!=null&&preview!=null){royalForecast=f;DrawRoyal();if(!f.IsProvisional)forecastRoutine=null;}return;}
        if(f==null||preview==null||panel==null)return;int a=Mathf.RoundToInt(f.AttackerWinProbability*100);
        string advantage = f.IsProvisional ? $"Provisional ({f.SimulationCount} samples): {f.AdvantageLabel}" : f.AdvantageLabel;
        panel.SetForecast(a,advantage,$"Expected soldier losses:  Attacker {f.EstimatedAttackerSoldierLosses:N0}   Defender {f.EstimatedDefenderSoldierLosses:N0}",JoinFactors(f.AttackerFactors,f.DefenderFactors));
        if (!f.IsProvisional) forecastRoutine=null;
    }
    private static string JoinFactors(List<string>a,List<string>d){var s=new StringBuilder();foreach(var x in a)s.Append("Attacker: + ").Append(x).Append('\n');foreach(var x in d)s.Append("Defender: + ").Append(x).Append('\n');return s.ToString().TrimEnd();}

    private static void ShowSide(BattleConfrontationSideView view,EngagementPreview p,BattleSide side)
    {
        var units=side==BattleSide.Attacker?p.AttackerUnits:p.DefenderUnits;var owner=BattleUIUtil.SideOwner(p,side);
        var b=new StringBuilder();bool any=false;foreach(var g in p.Reinforcements)if(g.Side==side&&g.IsEligible){any=true;b.Append(Soldiers(g.Units).ToString("N0")).Append(" soldiers - expected Round ").Append(Mathf.Max(2,g.AvailableFromRound)).Append('\n');}
        view.Set(side.ToString().ToUpperInvariant(),BattleUIUtil.SideName(p,side),BattleUIUtil.CivEmblem(owner),CommanderSummary(units),$"{Soldiers(units):N0} soldiers, {units.Count} {(units.Count==1?"unit":"units")}",units,any?b.ToString().TrimEnd():string.Empty);
    }
    private static int Soldiers(IReadOnlyList<BattleUnitSnapshot> units){int n=0;for(int i=0;i<units.Count;i++)n+=Mathf.Max(0,units[i].SoldierCount);return n;}
    private static string BuildBattlefield(EngagementPreview p)
    {
        string place=p.Theater==BattleTheater.PlanetaryJoint?$"{BattleUIUtil.Humanize(p.PlanetaryEnvironment.ToString())} battlefield":BattleUIUtil.Humanize(p.Theater.ToString());
        if(p.SiegeType==BattleSiegeType.None)return place;
        return $"{place}  -  {(p.FortificationProfile!=null?p.FortificationProfile.displayName:"Fortified position")}, {p.Fortifications.Count} defenses";
    }

    private static string CommanderSummary(IReadOnlyList<BattleUnitSnapshot> units)
    {
        var service=MilitaryCommanderAssignmentService.Instance;if(service==null)return string.Empty;MilitaryCommanderAssignment best=null;BattleUnitSnapshot unit=null;
        foreach(var u in units)foreach(var a in service.PeekAssignments(u.FormationId))if(best==null||(a.Role==CommandRole.OverallCommander&&best.Role!=CommandRole.OverallCommander)){best=a;unit=u;}
        if(best==null)return string.Empty;string name="Commander",detail="";int level=1;
        if(best.CharacterKind==CommanderCharacterKind.Governor&&unit?.Owner!=null){var g=unit.Owner.governors.Find(x=>x!=null&&x.Id==best.CharacterId);if(g!=null){name=g.Name;level=g.Level;var traits=new List<string>();if(g.specialization==Governor.Specialization.Military)traits.Add("Military specialist");foreach(var t in g.Traits)if(t!=null&&t.combatBonusModifier!=0&&traits.Count<4)traits.Add(t.traitName);detail=string.Join(", ",traits);}}
        else {var a=AdmiralManager.Instance?.GetAdmiral(best.CharacterId);if(a!=null){name=a.admiralName;level=a.level;detail=$"Tactics {a.tactics}, Command {a.command}";}}
        float attack=service.GetAttackMultiplierReadOnly(unit.FormationId,unit.Domain),defense=service.GetDefenseMultiplierReadOnly(unit.FormationId,unit.Domain);
        return $"<b>{name}</b>, Level {level} {BattleUIUtil.Humanize(best.Role.ToString())}"+(best.Status==BattleCommanderStatus.Active?"":$" ({best.Status})")+$"\nAttack {(attack-1f):+0%;-0%;0%} / Defense {(defense-1f):+0%;-0%;0%}"+(string.IsNullOrEmpty(detail)?"":"\n"+detail);
    }

    private void PopulateCommanderChoices(EngagementPreview p){commanderChoices.Clear();AddChoices(p.Attacker?.owner,BattleSide.Attacker);AddChoices(p.Defender?.owner,BattleSide.Defender);commanderChoiceIndex=Mathf.Clamp(commanderChoiceIndex,0,Mathf.Max(0,commanderChoices.Count-1));RefreshCommanderSelection();}
    private void AddChoices(Civilization owner,BattleSide side){if(owner==null||!owner.isPlayerControlled)return;foreach(var g in owner.governors)if(g!=null)commanderChoices.Add(new CommanderChoice{Side=side,Kind=CommanderCharacterKind.Governor,Id=g.Id,Name=$"{g.Name}, Level {g.Level} {g.specialization}"});int ownerId=CivilizationManager.Instance!=null?CivilizationManager.Instance.GetCivIndex(owner):-1;if(AdmiralManager.Instance!=null)foreach(var a in AdmiralManager.Instance.admirals)if(a!=null&&a.ownerCivilizationId==ownerId&&a.status==AdmiralStatus.Active)commanderChoices.Add(new CommanderChoice{Side=side,Kind=CommanderCharacterKind.Admiral,Id=a.admiralId,Name=$"{a.admiralName}, Level {a.level}, Tactics {a.tactics}"});}
    private void PreviousCommander(){if(commanderChoices.Count>0)commanderChoiceIndex=(commanderChoiceIndex-1+commanderChoices.Count)%commanderChoices.Count;RefreshCommanderSelection();}
    private void NextCommander(){if(commanderChoices.Count>0)commanderChoiceIndex=(commanderChoiceIndex+1)%commanderChoices.Count;RefreshCommanderSelection();}
    private void NextRole(){commandRoleIndex=(commandRoleIndex+1)%System.Enum.GetValues(typeof(CommandRole)).Length;RefreshCommanderSelection();}
    private void RefreshCommanderSelection()
    {
        if(RoyalStyleOn){DrawRoyal();return;}
        panel.SetCommanderSectionVisible(commanderChoices.Count>0);
        if(commanderChoices.Count==0)return;
        var c=commanderChoices[commanderChoiceIndex];var role=(CommandRole)commandRoleIndex;
        bool several=commanderChoices.Count>1;panel.PreviousCommanderButton.gameObject.SetActive(several);panel.NextCommanderButton.gameObject.SetActive(several);
        panel.SetCommanderSelector($"{c.Name}\n<color=#C9B98A>{BattleUIUtil.Humanize(role.ToString())}</color>");
        SetTooltip(panel.AssignButton,$"Assign Commander: Assign {c.Name} as {BattleUIUtil.Humanize(role.ToString())}.");
    }
    private void AssignSelectedCommander(){if(manager==null||commanderChoices.Count==0)return;var c=commanderChoices[commanderChoiceIndex];string reason;bool ok=c.Kind==CommanderCharacterKind.Governor?manager.TryAssignGovernorCommander(c.Side,c.Id,(CommandRole)commandRoleIndex,out reason):manager.TryAssignAdmiralCommander(c.Side,c.Id,(CommandRole)commandRoleIndex,out reason);if(!ok)UIManager.Instance?.ShowNotification(reason);else{UIManager.Instance?.ShowNotification($"Assigned {c.Name}.");Show(preview);}}

    private void BeginManual()=>manager?.BeginPendingManualBattle();private void AutoResolve(){manager?.BeginAutoResolvePendingPreview();}private void Cancel()=>manager?.CancelPreview();
    private void Retreat(){if(manager!=null&&!manager.RetreatPendingPreview(out string reason))UIManager.Instance?.ShowNotification(reason);}

    private static void SetTooltip(UnityEngine.UI.Button button, string text)
    { var tip=button!=null?button.GetComponent<BattleHoverTip>():null;if(tip!=null)tip.SetText(text); }
}
