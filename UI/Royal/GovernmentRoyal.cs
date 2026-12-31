using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

/// <summary>
/// The government screens in navy and gold. One window with a row of tabs replaces the overview and the separate screens;
/// switch "Royal Style" off on the Government panel to get the authored ones back. Vassals keep their own screen.
/// </summary>
public partial class GovernmentPanel
{
    private enum RoyalPage { Overview, Policies, Governors, Vassals, Politics, Types }

    [Header("Style")]
    [Tooltip("Navy and gold window with tabs. Off: the authored overview and detail screens.")]
    [SerializeField] private bool royalStyle = true;

    private RoyalScreen royalScreen;
    private RoyalPage royalPage;
    private PolicyArea royalArea = PolicyArea.Unassigned;
    private PolicyData royalPolicy;

    public bool UsesRoyalStyle => royalStyle;

    private void OpenRoyal(RoyalPage page)
    {
        royalPage = page;
        if (page == RoyalPage.Vassals)
        {
            if (royalScreen != null) royalScreen.Visible = false;
            SetActiveView(vassalsUI);
            RefreshController(vassalsUI);
            return;
        }
        SetActiveView((GameObject)null);
        DrawRoyal();
    }

    private RoyalScreen royalAsking;
    private PoliticalConfirmRequest royalRequest;

    /// <summary>Asks before something that cannot be taken back.</summary>
    private void AskRoyal(PoliticalConfirmRequest request)
    {
        royalRequest = request;
        if (royalAsking == null) royalAsking = new RoyalScreen("Royal Question", overviewRoot.transform.parent, 1920f, 1080f, 0.6f);
        royalAsking.Host.SetAsLastSibling();
        royalAsking.Visible = true;
        string yes = System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase((request.confirmLabel ?? "Confirm").ToLowerInvariant());
        bool grave = request.lines.Any(l => l.harmful) && !request.lines.Any(l => l.beneficial);
        RoyalQuestion.Draw(royalAsking, request.title, request.description, request.icon, Facts(request.lines), new RoyalAction(yes, () => AnswerRoyal(true), grave ? RoyalStyle.Red : RoyalStyle.Gold), new RoyalAction("Cancel", () => AnswerRoyal(false)));
        UIManager.Instance?.WireUIInteractions(royalAsking.Host.gameObject);
    }

    private void AnswerRoyal(bool yes)
    {
        PoliticalConfirmRequest request = royalRequest;
        royalRequest = null;
        if (royalAsking != null) royalAsking.Visible = false;
        if (request == null) return;
        if (yes) request.onConfirm?.Invoke(); else request.onCancel?.Invoke();
    }

    /// <summary>Draws the open page again with the next frame.</summary>
    public void RedrawRoyal() { if (IsOpen) refreshQueued = true; }

    private void DrawRoyal()
    {
        if (civ == null || overviewRoot == null) return;
        if (royalScreen == null)
        {
            royalScreen = new RoyalScreen("Royal Government", overviewRoot.transform.parent, RoyalGovernmentPages.Width, RoyalGovernmentPages.Height);
        }
        royalScreen.Visible = true;
        RoyalArea page = RoyalGovernmentPages.Open(royalScreen, RoyalHead());
        switch (royalPage)
        {
            case RoyalPage.Overview: RoyalGovernmentPages.Overview(page, RoyalOverview()); break;
            case RoyalPage.Policies: RoyalGovernmentPages.Policies(page, RoyalPolicies()); break;
            case RoyalPage.Governors: governorsUI?.Bind(civ, this); if (governorsUI != null) RoyalGovernmentPages.Governors(page, governorsUI.RoyalModel()); break;
            case RoyalPage.Politics: politicsUI?.Bind(civ, this); if (politicsUI != null) RoyalGovernmentPages.Politics(page, politicsUI.RoyalModel()); break;
            case RoyalPage.Types: governmentSelectionUI?.Bind(civ, this); if (governmentSelectionUI != null) RoyalGovernmentPages.GovernmentTypes(page, governmentSelectionUI.RoyalModel()); break;
        }
        UIManager.Instance?.WireUIInteractions(royalScreen.Host.gameObject);
    }

    private RoyalGovernmentHead RoyalHead()
    {
        GovernmentData government = civ.currentGovernment;
        string ruler = $"{GovernmentPresentation.GetLeaderTitle(civ)} {ElectionManager.GetCurrentRulerName(civ)}".Trim();
        int perTurn = 0;
        if (civ.cities != null) foreach (City city in civ.cities) if (city != null) perTurn += city.GetPolicyPointPerTurn();
        var head = new RoyalGovernmentHead
        {
            emblem = civ.civData != null && civ.civData.icon != null ? civ.civData.icon : RoyalUi.Art("Government"),
            title = GovernmentPresentation.NameOf(civ),
            subtitle = (government != null ? GovernmentPresentation.NameOf(government) : "No government") + (ruler.Length > 0 ? "  ·  " + ruler : string.Empty),
            close = Close,
            chips = new[]
            {
                new RoyalFact("Policy points", civ.policyPoints + (perTurn != 0 ? $"  <size=70%>{RoyalUi.Signed(perTurn)}</size>" : string.Empty), RoyalTone.Gold),
                new RoyalFact("Cities", (civ.cities?.Count(c => c != null) ?? 0).ToString()),
                civ.governorsEnabled ? new RoyalFact(GovernmentPresentation.GetGovernorTitlePlural(civ), $"{civ.governors.Count} / {civ.governorCount}") : default
            }
        };
        bool trouble = civ.governors != null && civ.governors.Any(Discontent);
        bool asked = PoliticalEventManager.Instance != null && PoliticalEventManager.Instance.GetActiveEventsForCiv(civ).Any(e => e != null);
        AddTab(head, RoyalPage.Overview, "Overview", "Government", ShowOverview);
        AddTab(head, RoyalPage.Policies, "Policies", "Policies", ShowPolicies);
        AddTab(head, RoyalPage.Governors, GovernmentPresentation.GetGovernorTitlePlural(civ), "Governors", ShowGovernors, trouble);
        AddTab(head, RoyalPage.Vassals, "Vassals", "Vassals", ShowVassals);
        AddTab(head, RoyalPage.Politics, "Political Affairs", "Politics", ShowPolitics, asked);
        AddTab(head, RoyalPage.Types, "Government Types", "Council", ShowGovernmentSelection);
        return head;
    }

    private void AddTab(RoyalGovernmentHead head, RoyalPage page, string title, string icon, System.Action open, bool warning = false) =>
        head.tabs.Add(new RoyalItem { title = title, icon = RoyalUi.Art(icon), selected = page == royalPage, warning = warning && page != royalPage, click = open });

    internal static bool Discontent(Governor governor) =>
        governor != null && (governor.IsInRebellion || governor.Opinion <= PoliticalWarningBuilder.GovernorDiscontentOpinion);

    // ---------------------------------------------------------------- overview

    private RoyalOverviewModel RoyalOverview()
    {
        var state = civ.electionState ?? new ElectionState();
        var model = new RoyalOverviewModel
        {
            opinion = state.publicApproval, legitimacy = state.governmentLegitimacy,
            ruler = $"{GovernmentPresentation.GetLeaderTitle(civ)} {ElectionManager.GetCurrentRulerName(civ)}".Trim(),
            manageGovernors = ShowGovernors, manageVassals = ShowVassals, managePolicies = ShowPolicies, manageGovernment = ShowGovernmentSelection
        };
        if (civ.currentGovernment != null) model.government = GovernmentProfile(civ, civ.currentGovernment, "Current government", RoyalTone.Good);
        else model.within.items = Nearest(4);
        model.within.emptyTitle = "Keep learning";
        model.within.emptyWords = "New governments come with technologies and cultures.";

        string plural = GovernmentPresentation.GetGovernorTitlePlural(civ);
        model.governors.emptyIcon = RoyalUi.Art("Governors");
        model.governors.emptyTitle = civ.governorsEnabled ? "Nobody holds office" : "Not available yet";
        model.governors.emptyWords = civ.governorsEnabled ? "Appoint one and give them a city." : GovernorsArrive(plural);
        if (civ.governorsEnabled) model.governors.remark = $"{civ.governors.Count} of {civ.governorCount}";
        foreach (Governor governor in civ.governors.Where(g => g != null)) model.governors.items.Add(GovernorItem(civ, governor, false, () => ShowGovernor(governor)));

        SubjectManager manager = SubjectManager.Instance;
        model.vassals.emptyIcon = RoyalUi.Art("Vassals");
        model.vassals.emptyTitle = "No vassals";
        model.vassals.emptyWords = "Weaker peoples can be made your subjects through diplomacy.";
        if (manager != null)
            foreach (VassalContract contract in manager.GetSubjects(civ))
            {
                if (contract == null) continue;
                float threshold = Mathf.Max(1f, contract.EffectiveBreakawayThreshold);
                bool restless = contract.libertyDesire >= threshold * PoliticalWarningBuilder.VassalLibertyWarningFraction || manager.GetPendingIndependenceDemand(civ, contract.subject) != null;
                model.vassals.items.Add(new RoyalItem
                {
                    icon = contract.subject?.civData?.icon, title = contract.subjectCivName, detail = $"Opinion {GovernmentUiUtil.Signed(manager.GetEffectiveSubjectOpinion(contract))}",
                    note = $"Liberty {contract.libertyDesire:0}/{threshold:0}", noteTone = restless ? RoyalTone.Bad : RoyalTone.Muted, warning = restless, click = () => ShowVassal(contract)
                });
            }

        model.policies.items = Areas(PolicyArea.Unassigned, out int active);
        model.policies.remark = $"{active} in force";
        model.realm.Add(new RoyalFact(GovernmentPresentation.GetInstitutionName(civ), civ.HasRoyalCouncil ? GovernmentPresentation.FormatCouncilSeats(civ) : "None"));
        model.realm.Add(new RoyalFact("Next election", civ.currentGovernment?.electionRules?.enabled == true && state.nextElectionTurn >= 0
            ? $"{Mathf.Max(0, state.nextElectionTurn - PoliticalActionRules.CurrentTurn)} turns" : "None planned"));
        model.realm.Add(new RoyalFact("Factions", (civ.nobleFactions?.Count(f => f != null) ?? 0).ToString()));
        return model;
    }

    internal static string GovernorsArrive(string plural)
    {
        CultureData first = (ResourceCache.GetAllCultureData() ?? new CultureData[0]).Where(c => c != null && c.enablesGovernors).OrderBy(c => c.cultureCost).FirstOrDefault();
        return first != null ? $"{plural} arrive with the culture {GovernmentPresentation.NameOf(first)}." : $"{plural} arrive with a later culture.";
    }

    internal static RoyalItem GovernorItem(Civilization civ, Governor governor, bool selected, System.Action click)
    {
        int cities = governor.Cities?.Count ?? 0;
        return new RoyalItem
        {
            icon = GovernorPortraitService.GetSprite(governor.PortraitId) ?? RoyalUi.Art("Assign"), title = GovernmentPresentation.FormatGovernorName(civ, governor),
            detail = governor.IsInRebellion ? "In open rebellion" : $"{governor.specialization}, {cities} {(cities == 1 ? "city" : "cities")}" + (governor.IsOnCouncil ? ", seated" : string.Empty),
            detailTone = governor.IsInRebellion ? RoyalTone.Bad : RoyalTone.Muted, note = GovernmentUiUtil.Signed(governor.Opinion),
            noteTone = governor.Opinion >= 0f ? RoyalTone.Good : RoyalTone.Bad, warning = Discontent(governor), selected = selected, click = click
        };
    }

    private List<RoyalItem> Nearest(int most)
    {
        PolicyManager manager = PolicyManager.Instance;
        if (manager == null || manager.allGovernments == null) return new List<RoyalItem>();
        return manager.allGovernments.Where(g => g != null && Known(civ, g)).Distinct()
            .Select(g => (government: g, missing: Missing(civ, g))).OrderBy(e => e.missing.Count).ThenBy(e => e.government.policyPointCost).Take(most)
            .Select(e => GovernmentItem(e.government, e.missing, false, () => { governmentSelectionUI?.Choose(e.government); ShowGovernmentSelection(); })).ToList();
    }

    /// <summary>Whether a form of government belongs to an age this civilization has reached. Its culture (or technology) says which age that is.</summary>
    internal static bool Known(Civilization civ, GovernmentData g)
    {
        if (g == civ.currentGovernment) return true;
        var age = TechAge.PaleolithicAge;
        foreach (CultureData culture in g.requiredCultures ?? System.Array.Empty<CultureData>()) if (culture != null && culture.cultureAge > age) age = culture.cultureAge;
        foreach (TechData tech in g.requiredTechs ?? System.Array.Empty<TechData>()) if (tech != null && tech.techAge > age) age = tech.techAge;
        // Whoever already has everything it takes may use it, even ahead of the age.
        return age <= civ.GetCurrentAge() || Missing(civ, g).Count == 0;
    }

    /// <summary>How governors take it: who, and by how much.</summary>
    internal static List<RoyalFact> Reactions(GovernorOpinionEffect[] effects)
    {
        var facts = new List<RoyalFact>();
        foreach (GovernorOpinionEffect effect in effects ?? System.Array.Empty<GovernorOpinionEffect>())
        {
            if (effect == null || Mathf.Approximately(effect.value, 0f)) continue;
            string who = effect.requiresAnyPersonality != null && effect.requiresAnyPersonality.Length > 0 ? string.Join(" or ", effect.requiresAnyPersonality) + " governors" : "All governors";
            if (effect.onlyIfNotOnCouncil) who += " without a seat";
            if (effect.onlyIfReligionMismatch) who += " of another faith";
            if (effect.onlyIfCultureMismatch) who += " of another culture";
            string time = effect.durationTurns < 0 ? "for good" : effect.durationTurns == 1 ? "for 1 turn" : $"for {effect.durationTurns} turns";
            facts.Add(new RoyalFact(who, $"{effect.value:+0.#;-0.#} opinion {time}", effect.value > 0f ? RoyalTone.Good : RoyalTone.Bad));
        }
        return facts;
    }

    internal static List<string> Missing(Civilization civ, GovernmentData government) =>
        PoliticalEffectSummaryBuilder.BuildGovernmentRequirements(civ, government).Where(r => !r.met).Select(r => r.label).ToList();

    internal static RoyalItem GovernmentItem(GovernmentData government, List<string> missing, bool selected, System.Action click) => new RoyalItem
    {
        icon = government.icon != null ? government.icon : RoyalUi.Art("Government"), title = GovernmentPresentation.NameOf(government),
        detail = missing.Count == 0 ? "Everything needed is there" : "Needs " + string.Join(", ", missing.Take(3)) + (missing.Count > 3 ? $" and {missing.Count - 3} more" : string.Empty),
        note = missing.Count == 0 ? "Ready" : missing.Count == 1 ? "1 step left" : $"{missing.Count} steps left",
        noteTone = missing.Count == 0 ? RoyalTone.Good : missing.Count == 1 ? RoyalTone.Gold : RoyalTone.Muted, selected = selected, click = click
    };

    internal static RoyalProfile GovernmentProfile(Civilization civ, GovernmentData g, string state, RoyalTone tone)
    {
        var profile = new RoyalProfile { icon = g.icon != null ? g.icon : RoyalUi.Art("Government"), artwork = g.governmentArtwork, name = GovernmentPresentation.NameOf(g), state = state, stateTone = tone, description = g.description };
        profile.effects = Facts(PoliticalEffectSummaryBuilder.BuildGovernmentEffects(g));
        profile.extras = Reactions(g.governorOpinionEffects);
        profile.requirements = Facts(PoliticalEffectSummaryBuilder.BuildGovernmentRequirements(civ, g));
        profile.notes.Add(new KeyValuePair<string, string>("What sets it apart", g.signatureMechanic));
        profile.notes.Add(new KeyValuePair<string, string>("What it costs you", g.majorTradeoff));
        return profile;
    }

    internal static List<RoyalFact> Facts(IEnumerable<PoliticalEffectLine> lines) =>
        lines.Select(l => new RoyalFact(l.label, l.value, l.harmful ? RoyalTone.Bad : l.beneficial ? RoyalTone.Good : RoyalTone.Plain)).ToList();

    internal static List<RoyalFact> Facts(IEnumerable<PoliticalRequirementLine> lines) =>
        lines.Select(l => new RoyalFact(l.label, l.met ? "Met" : "Missing", l.met ? RoyalTone.Good : RoyalTone.Bad)).ToList();

    // ---------------------------------------------------------------- policies

    private List<RoyalItem> Areas(PolicyArea selected, out int inForce)
    {
        var items = new List<RoyalItem>();
        inForce = 0;
        PolicyManager manager = PolicyManager.Instance;
        if (manager == null) return items;
        foreach (PolicyArea area in PolicyManager.PolicyAreaOrder)
        {
            List<PolicyData> active = manager.GetActivePoliciesInArea(civ, area);
            inForce += active.Count;
            int open = active.Count >= PolicyManager.MaxActivePoliciesPerArea ? 0 : manager.GetPoliciesInArea(area).Count(p => p != null && manager.EvaluatePolicy(civ, p).canAdopt);
            items.Add(new RoyalItem
            {
                icon = (policyAreaDropdownPrefab != null ? policyAreaDropdownPrefab.ArtworkOf(area) : null) ?? RoyalUi.Art("Policies"), title = GovernmentPresentation.PolicyAreaDisplayName(area),
                detail = active.Count > 0 ? string.Join(", ", active.Select(GovernmentPresentation.NameOf)) : open > 0 ? $"{open} to choose from" : "Nothing in force",
                detailTone = active.Count > 0 ? RoyalTone.Plain : open > 0 ? RoyalTone.Gold : RoyalTone.Muted,
                note = $"{active.Count}/{PolicyManager.MaxActivePoliciesPerArea}", noteTone = active.Count > 0 ? RoyalTone.Good : RoyalTone.Muted, selected = area == selected,
                click = () => { royalArea = area; royalPolicy = null; OpenRoyal(RoyalPage.Policies); }
            });
        }
        return items;
    }

    private RoyalPoliciesModel RoyalPolicies()
    {
        PolicyManager manager = PolicyManager.Instance;
        if (royalArea == PolicyArea.Unassigned) royalArea = PolicyManager.PolicyAreaOrder[0];
        var model = new RoyalPoliciesModel { areaName = GovernmentPresentation.PolicyAreaDisplayName(royalArea) };
        model.areas.items = Areas(royalArea, out int inForce);
        model.areas.remark = $"{inForce} in force";
        if (manager == null) return model;
        var entries = manager.GetPoliciesInArea(royalArea).Where(p => p != null).Select(p => (policy: p, evaluation: manager.EvaluatePolicy(civ, p)))
            .OrderBy(e => (int)e.evaluation.State switch { (int)PolicyListState.Active => 0, (int)PolicyListState.Available => 1, (int)PolicyListState.Replace => 2, _ => 3 })
            .ThenBy(e => e.evaluation.failureReasons.Count).ThenBy(e => GovernmentPresentation.NameOf(e.policy)).ToList();
        if (royalPolicy == null || !entries.Any(e => e.policy == royalPolicy)) royalPolicy = entries.Count > 0 ? entries[0].policy : null;
        model.policies.emptyIcon = RoyalUi.Art("Policies");
        model.policies.emptyTitle = "No policies here";
        model.policies.remark = $"{manager.GetActivePoliciesInArea(civ, royalArea).Count} of {PolicyManager.MaxActivePoliciesPerArea}";
        foreach (var entry in entries)
        {
            PolicyListState state = entry.evaluation.State;
            List<PoliticalEffectLine> effects = PoliticalEffectSummaryBuilder.BuildPolicyEffects(entry.policy);
            model.policies.items.Add(new RoyalItem
            {
                icon = entry.policy.icon != null ? entry.policy.icon : RoyalUi.Art("Policies"), title = GovernmentPresentation.NameOf(entry.policy),
                detail = state == PolicyListState.Locked && entry.evaluation.failureReasons.Count > 0 ? entry.evaluation.failureReasons[0] : string.Join(", ", effects.Take(3).Select(l => $"{l.label} {l.value}".Trim())),
                note = state == PolicyListState.Active ? "In force" : state == PolicyListState.Locked ? "Locked" : $"{entry.policy.policyPointCost} points",
                noteTone = state == PolicyListState.Active ? RoyalTone.Good : state == PolicyListState.Locked ? RoyalTone.Muted : RoyalTone.Gold,
                locked = state == PolicyListState.Locked, selected = entry.policy == royalPolicy, click = () => { royalPolicy = entry.policy; DrawRoyal(); }
            });
        }
        if (royalPolicy != null) model.policy = PolicyProfile(manager, royalPolicy);
        return model;
    }

    private RoyalProfile PolicyProfile(PolicyManager manager, PolicyData policy)
    {
        PolicyAdoptionEvaluation evaluation = manager.EvaluatePolicy(civ, policy);
        var profile = new RoyalProfile
        {
            icon = policy.icon != null ? policy.icon : RoyalUi.Art("Policies"), name = GovernmentPresentation.NameOf(policy), description = policy.description,
            state = evaluation.alreadyActive ? "In force" : $"Costs {policy.policyPointCost} policy points", stateTone = evaluation.alreadyActive ? RoyalTone.Good : evaluation.affordable ? RoyalTone.Gold : RoyalTone.Bad
        };
        var effects = PoliticalEffectSummaryBuilder.BuildPolicyEffects(policy);
        var relations = new List<PoliticalEffectLine>();
        AddPolicyRelations(relations, policy);
        profile.effects = Facts(effects);
        profile.extras = Reactions(policy.governorOpinionEffects);
        foreach (FactionBloc faction in PolicyManager.GetFactionsFavoringPolicy(civ, policy)) profile.extras.Add(new RoyalFact(faction.FactionName, "Approves", RoyalTone.Good));
        profile.requirements = Facts(PoliticalEffectSummaryBuilder.BuildPolicyRequirements(civ, policy));
        if (relations.Count > 0) profile.notes.Add(new KeyValuePair<string, string>("Other policies", string.Join("\n", relations.Select(r => $"{r.label}: {r.value}"))));
        if (evaluation.alreadyActive) profile.actions.Add(new RoyalAction("Repeal", () => RequestPolicyRepeal(policy), RoyalStyle.Red));
        else if (evaluation.canAdopt) profile.actions.Add(new RoyalAction("Adopt", () => RequestPolicyAdoption(policy, null), RoyalStyle.Gold));
        else if (evaluation.CanAdoptWithReplacement)
        {
            profile.message = "This field is full. Choose which policy it replaces.";
            foreach (PolicyData old in evaluation.replacementChoices) profile.actions.Add(new RoyalAction("Replace " + GovernmentPresentation.NameOf(old), () => RequestPolicyAdoption(policy, old), RoyalStyle.Gold));
        }
        else
        {
            string why = string.Join("\n", evaluation.failureReasons);
            profile.message = evaluation.failureReasons.FirstOrDefault();
            profile.actions.Add(new RoyalAction("Adopt", null, RoyalStyle.Gold, false, why));
        }
        return profile;
    }
}

public partial class GovernmentSelectionUI
{
    /// <summary>Selects a government before the page opens.</summary>
    public void Choose(GovernmentData government) => chosenAhead = government;
    private GovernmentData chosenAhead;

    internal RoyalGovernmentTypesModel RoyalModel()
    {
        PolicyManager manager = PolicyManager.Instance;
        var model = new RoyalGovernmentTypesModel();
        model.governments.emptyTitle = "No governments";
        model.governments.emptyIcon = RoyalUi.Art("Government");
        if (manager == null || civ == null) return model;
        var all = (manager.allGovernments ?? new List<GovernmentData>()).Where(g => g != null && GovernmentPanel.Known(civ, g)).ToList();
        if (civ.currentGovernment != null) all.Add(civ.currentGovernment);
        var entries = all.Distinct().Select(g => (government: g, missing: GovernmentPanel.Missing(civ, g)))
            .OrderBy(e => e.government == civ.currentGovernment ? -1 : e.missing.Count).ThenBy(e => GovernmentPresentation.NameOf(e.government)).ToList();
        if (chosenAhead != null) { selected = chosenAhead; chosenAhead = null; }
        if (selected == null || !entries.Any(e => e.government == selected)) selected = entries.Count > 0 ? entries[0].government : null;

        string heading = null;
        foreach (var entry in entries)
        {
            bool current = entry.government == civ.currentGovernment;
            string group = current ? "Yours" : entry.missing.Count == 0 ? "Ready to adopt" : entry.missing.Count <= 2 ? "Within reach" : "Later";
            if (group != heading) model.governments.items.Add(new RoyalItem { header = true, title = heading = group });
            GovernmentData government = entry.government;
            RoyalItem item = GovernmentPanel.GovernmentItem(government, entry.missing, government == selected, () => Select(government));
            if (current) { item.detail = "In place now"; item.note = "Current"; item.noteTone = RoyalTone.Good; }
            item.locked = !current && entry.missing.Count > 2;
            model.governments.items.Add(item);
        }
        model.governments.remark = entries.Count.ToString();
        if (selected == null) return model;

        GovernmentAdoptionEvaluation evaluation = manager.EvaluateGovernment(civ, selected);
        model.government = GovernmentPanel.GovernmentProfile(civ, selected, evaluation.isCurrentGovernment ? "Current government" : evaluation.canAdopt ? "Ready to adopt" : "Not available yet",
            evaluation.isCurrentGovernment || evaluation.canAdopt ? RoyalTone.Good : RoyalTone.Muted);
        model.costWords = evaluation.isCurrentGovernment ? $"You have {civ.policyPoints} policy points" : $"Costs {selected.policyPointCost} policy points (you have {civ.policyPoints})";
        model.affordable = evaluation.affordable || evaluation.isCurrentGovernment;
        model.council = PoliticalEffectSummaryBuilder.DescribeCouncilStructure(selected);
        model.election = PoliticalEffectSummaryBuilder.DescribeElectionStructure(selected);
        model.titles = (string.IsNullOrWhiteSpace(selected.leaderTitleSuffix) ? string.Empty : $"The ruler is styled {selected.leaderTitleSuffix}. ") + DescribeTitles(selected);
        model.unlocks = DescribeUnlocks(selected);
        model.government.message = actionStatusText != null ? actionStatusText.text : null;
        if (evaluation.isCurrentGovernment) model.government.actions.Add(new RoyalAction("In Place", null, RoyalStyle.Gold, false, "This is your current government."));
        else model.government.actions.Add(new RoyalAction("Adopt", OnAdoptClicked, RoyalStyle.Gold, evaluation.canAdopt, string.Join("\n", evaluation.failureReasons)));
        return model;
    }
}

public partial class GovernmentGovernorsUI
{
    internal RoyalGovernorsModel RoyalModel()
    {
        var model = new RoyalGovernorsModel { plural = GovernmentPresentation.GetGovernorTitlePlural(civ) };
        if (!civ.governorsEnabled) { model.lockedWords = GovernmentPanel.GovernorsArrive(model.plural); return model; }
        List<Governor> governors = civ.governors.Where(g => g != null).ToList();
        Governor chosen = governors.FirstOrDefault(g => g.Id == selectedGovernorId) ?? governors.FirstOrDefault();
        selectedGovernorId = chosen != null ? chosen.Id : -1;
        hasRequestedFocus = false;

        model.roster.remark = $"{governors.Count} of {civ.governorCount}";
        model.roster.emptyIcon = RoyalUi.Art("Governors"); model.roster.emptyTitle = "Nobody holds office"; model.roster.emptyWords = "Choose one of the candidates below.";
        foreach (Governor governor in governors) model.roster.items.Add(GovernmentPanel.GovernorItem(civ, governor, governor == chosen, () => { Clear(); SelectGovernor(governor); }));

        bool room = governors.Count < civ.governorCount;
        model.candidates.remark = room ? "" : "No free office";
        model.candidates.emptyIcon = RoyalUi.Art("Grant Seat"); model.candidates.emptyTitle = "No candidates"; model.candidates.emptyWords = "New ones come forward from time to time.";
        foreach (GovernorCandidate candidate in (civ.governorCandidates ?? new List<GovernorCandidate>()).Where(c => c != null))
        {
            string traits = candidate.personalityTraits != null && candidate.personalityTraits.Count > 0 ? string.Join(", ", candidate.personalityTraits) : "no notable traits";
            model.candidates.items.Add(new RoyalItem
            {
                icon = GovernorPortraitService.GetSprite(candidate.portraitId) ?? RoyalUi.Art("Assign"), title = candidate.name, detail = $"{candidate.specialization}, {traits}",
                note = room ? "Appoint" : null, noteTone = RoyalTone.Gold, locked = !room, click = room ? () => RequestAppointment(candidate) : (System.Action)null,
                tip = $"Loyalty {GovernmentUiUtil.Signed(candidate.StartingOpinion)}\nReligion: {(candidate.personalReligion != null ? GovernmentPresentation.NameOf(candidate.personalReligion) : "none")}\nCulture: {(candidate.personalCulture != null ? GovernmentPresentation.NameOf(candidate.personalCulture) : "none")}"
            });
        }

        model.cities.emptyIcon = RoyalUi.Art("City"); model.cities.emptyTitle = "No cities"; model.cities.emptyWords = "Found one to give your governors something to do.";
        model.herds.emptyIcon = RoyalUi.Art("Herd"); model.herds.emptyTitle = "No herds"; model.herds.emptyWords = "Tamed animals that travel with your people appear here.";
        foreach (City city in (civ.cities ?? new List<City>()).Where(c => c != null).OrderBy(c => HoldingGroup(c.governor, chosen)).ThenBy(GovernmentPresentation.NameOf))
            model.cities.items.Add(Holding(GovernmentPresentation.NameOf(city), FormatCityHoldingDetails(civ, city), FormatCityHoldingYields(city), RoyalUi.Art("City"), city.governor, chosen, () => ActOnCity(city, city.governor, chosen)));
        foreach (Herd herd in (civ.herds ?? new List<Herd>()).Where(h => h != null).OrderBy(h => HoldingGroup(h.governor, chosen)).ThenBy(GovernmentPresentation.NameOf))
            model.herds.items.Add(Holding(GovernmentPresentation.NameOf(herd), FormatHerdHoldingDetails(herd), FormatHerdHoldingYields(herd), RoyalUi.Art("Herd"), herd.governor, chosen, () => ActOnHerd(herd, herd.governor, chosen)));

        model.message = personalActionStatusText != null ? personalActionStatusText.text : null;
        if (chosen == null) return model;
        model.chosen = true;
        string institution = GovernmentPresentation.GetInstitutionName(civ);
        model.portrait = GovernorPortraitService.GetSprite(chosen.PortraitId);
        model.name = GovernmentPresentation.FormatGovernorName(civ, chosen);
        model.title = $"{GovernmentPresentation.GetGovernorTitleSingular(civ)}  ·  {chosen.specialization}  ·  Level {chosen.Level}  ·  {chosen.Experience} experience";
        model.loyalty = chosen.Opinion;
        model.status = chosen.IsInRebellion ? "In open rebellion" : chosen.IsOnCouncil ? $"Sits on the {institution}" : null;
        model.statusTone = chosen.IsInRebellion ? RoyalTone.Bad : RoyalTone.Good;
        model.person.Add(new RoyalFact("Ambition", chosen.AmbitionScore.ToString()));
        model.person.Add(new RoyalFact("Power", chosen.PowerRank.ToString()));
        model.person.Add(new RoyalFact("Holds", $"{chosen.Cities?.Count ?? 0} cities, {chosen.Herds?.Count ?? 0} herds"));
        model.person.Add(new RoyalFact("Religion", chosen.PersonalReligion != null ? GovernmentPresentation.NameOf(chosen.PersonalReligion) : "None"));
        model.person.Add(new RoyalFact("Culture", chosen.PersonalCulture != null ? GovernmentPresentation.NameOf(chosen.PersonalCulture) : "None"));
        model.person.Add(new RoyalFact("Faction", chosen.Faction != null ? chosen.Faction.FactionName : "None"));
        foreach (PersonalityTrait trait in chosen.PersonalityTraits) model.character.Add(new RoyalFact(trait.ToString(), "Personality"));
        foreach (GovernorTrait trait in chosen.Traits.Where(t => t != null)) model.character.Add(new RoyalFact(string.IsNullOrWhiteSpace(trait.traitName) ? trait.name : trait.traitName, "Learned", RoyalTone.Good));
        foreach (var grievance in chosen.Grievances.Where(g => g.Value > 0)) model.character.Add(new RoyalFact(GovernmentPresentation.GrievanceDisplayName(grievance.Key), "Grievance x" + grievance.Value, RoyalTone.Bad));
        if (model.character.Count == 0) model.character.Add(new RoyalFact("No notable traits", null, RoyalTone.Muted));
        foreach (var modifier in chosen.OpinionModifiers) model.opinions.Add(new RoyalFact(modifier.reason, GovernmentUiUtil.Signed(modifier.value), modifier.value >= 0f ? RoyalTone.Good : RoyalTone.Bad));

        bool canGrant = PoliticalActionRules.CanGrantCouncilSeat(civ, chosen, out string grantReason), canRemove = PoliticalActionRules.CanRemoveFromCouncil(civ, chosen, out string removeReason);
        model.seatTitle = institution + " seat";
        if (!civ.HasRoyalCouncil) model.seatWords = "This government has no council.";
        else if (chosen.IsOnCouncil) { model.seatWords = canRemove ? "A vote on every new law. Losing the seat would be an insult." : removeReason; model.seat = new RoyalAction("Remove", OnRemoveSeatClicked, RoyalStyle.Red, canRemove, removeReason, RoyalUi.Art("Remove Seat")); }
        else { model.seatWords = canGrant ? "A seat brings a vote on every new law, and pleases them." : grantReason; model.seat = new RoyalAction("Grant a Seat", OnGrantSeatClicked, RoyalStyle.Navy, canGrant, grantReason, RoyalUi.Art("Grant Seat")); }

        bool gift = PoliticalActionRules.CanSendGovernorGift(civ, chosen, out string giftReason), convert = PoliticalActionRules.CanRequestGovernorConversion(civ, chosen, out string convertReason),
            pressure = PoliticalActionRules.CanPressureGovernor(civ, chosen, out string pressureReason), pardon = PoliticalActionRules.CanPardonGovernor(civ, chosen, out string pardonReason), dismiss = PoliticalActionRules.CanDismissGovernor(civ, chosen, out string dismissReason);
        model.actions.Add(new RoyalAction("Gift", OnGiftClicked, RoyalStyle.Navy, gift, gift ? $"Costs {PoliticalActionRules.GovernorGiftCost} gold and raises loyalty for a while." : giftReason, RoyalUi.Art("Gift")));
        model.actions.Add(new RoyalAction("Convert", OnConvertClicked, RoyalStyle.Navy, convert, convert ? "Ask them to follow the state religion." : convertReason, RoyalUi.Art("Convert")));
        model.actions.Add(new RoyalAction("Pressure", OnPressureClicked, RoyalStyle.Navy, pressure, pressure ? "Keeps them in line for some turns, and they resent it." : pressureReason, RoyalUi.Art("Pressure")));
        model.actions.Add(new RoyalAction("Pardon", OnPardonClicked, RoyalStyle.Navy, pardon, pardon ? "Costs faith and clears their grievances." : pardonReason, RoyalUi.Art("Pardon")));
        model.actions.Add(new RoyalAction("Dismiss", OnDismissClicked, RoyalStyle.Red, dismiss, dismiss ? "Takes everything from them. They may refuse and rebel." : dismissReason, RoyalUi.Art("Dismiss")));
        return model;
    }

    private void Clear() => GovernmentUiUtil.SetText(personalActionStatusText, string.Empty);

    private RoyalItem Holding(string title, string detail, string yields, Sprite icon, Governor owner, Governor chosen, System.Action act)
    {
        GovernorHoldingAction action = GetHoldingAction(owner, chosen);
        return new RoyalItem
        {
            icon = icon, title = title, detail = owner != null && owner != chosen ? $"Held by {GovernmentPresentation.FormatGovernorName(civ, owner)}" : detail.Replace(" • ", ", "),
            note = chosen == null ? null : action == GovernorHoldingAction.Assign ? "Assign" : action == GovernorHoldingAction.Remove ? "Take away" : "Transfer",
            noteTone = action == GovernorHoldingAction.Remove ? RoyalTone.Bad : RoyalTone.Gold, selected = chosen != null && owner == chosen, tip = yields.Replace(" • ", "\n"), click = chosen == null ? null : act
        };
    }
}

public partial class GovernmentPoliticsUI
{
    internal RoyalPoliticsModel RoyalModel()
    {
        ElectionState state = civ.electionState ?? new ElectionState();
        bool elections = civ.currentGovernment?.electionRules?.enabled == true;
        var model = new RoyalPoliticsModel { opinion = state.publicApproval, legitimacy = state.governmentLegitimacy };
        if (state.opinionBreakdown != null)
            foreach (var entry in state.opinionBreakdown.Where(e => e != null && e.source != "Baseline" && Mathf.Abs(e.value) > 0.04f).OrderByDescending(e => Mathf.Abs(e.value)))
                model.causes.Add(new RoyalFact(entry.source, entry.value.ToString("+0.#;-0.#;0"), entry.value >= 0f ? RoyalTone.Good : RoyalTone.Bad));

        int turn = PoliticalActionRules.CurrentTurn;
        if (!elections) { model.electionTitle = "No elections"; model.electionWords = "This government does not ask the people."; }
        else if (state.activeElection != null && !state.activeElection.resolved) { model.electionTitle = "Election under way"; model.electionWords = $"Decided in {Mathf.Max(0, state.activeElection.resolutionTurn - turn)} turns. A ruler needs half of the people behind them."; }
        else { model.electionTitle = state.nextElectionTurn >= 0 ? $"Next election in {Mathf.Max(0, state.nextElectionTurn - turn)} turns" : "None planned"; model.electionWords = "A ruler needs half of the people behind them to stay."; }
        if (elections && state.activeElection?.candidates != null && !state.activeElection.resolved)
            foreach (var candidate in state.activeElection.candidates.Where(c => c != null)) model.electionFacts.Add(new RoyalFact(candidate.displayName, candidate.factionName ?? "Independent"));
        else if (elections && state.history != null)
            foreach (var record in state.history.Where(r => r != null).Reverse().Take(4)) model.electionFacts.Add(new RoyalFact($"Turn {record.resolutionTurn}", record.outcomeSummary));

        activeEvents = PoliticalEventManager.Instance != null ? PoliticalEventManager.Instance.GetActiveEventsForCiv(civ).Where(r => r != null).ToList() : new List<PoliticalEventRecord>();
        PoliticalEventRecord current = activeEvents.FirstOrDefault(r => r.id == selectedEventId) ?? activeEvents.FirstOrDefault();
        selectedEventId = current?.id ?? -1;
        if (current != null)
        {
            model.eventTitle = current.title; model.eventWords = current.body;
            int left = Mathf.Max(0, current.expiryTurn - turn);
            model.eventTime = left == 1 ? "Answer within 1 turn" : $"Answer within {left} turns";
            if (activeEvents.Count > 1) { model.eventCount = $"{activeEvents.IndexOf(current) + 1} of {activeEvents.Count}"; model.nextEvent = () => { CycleEvent(1); }; }
            for (int i = 0; current.options != null && i < current.options.Count; i++)
            {
                int option = i, id = current.id;
                model.eventOptions.Add(new RoyalAction(current.options[i].label, () => ResolveEventOption(id, option)));
            }
        }

        var vote = civ.HasRoyalCouncil ? CouncilVoteService.GetRecentResults(civ)?.LastOrDefault(r => r != null && r.applicable) : null;
        if (vote != null) { model.voted = true; model.councilTitle = vote.proposalDescription; model.yes = vote.yesVotes; model.no = vote.noVotes; model.needed = vote.requiredYesVotes; model.passed = vote.passed; }
        else { model.councilTitle = civ.HasRoyalCouncil ? "No votes yet" : "No council"; model.councilWords = civ.HasRoyalCouncil ? "The result of the latest vote appears here." : "This government decides without one."; }

        bool suppressed = civ.currentGovernment != null && civ.currentGovernment.suppressConventionalPolitics;
        availableFactions = suppressed || civ.nobleFactions == null ? new List<FactionBloc>() : civ.nobleFactions.Where(f => f != null).ToList();
        if (selectedFaction == null || !availableFactions.Contains(selectedFaction)) selectedFaction = availableFactions.FirstOrDefault();
        model.factions.emptyTitle = "No factions";
        model.factions.emptyWords = suppressed ? "Under this government they have no say." : "Governors who want the same things band together. Appoint a few, and factions will follow.";
        foreach (FactionBloc faction in availableFactions)
        {
            FactionBloc f = faction;
            int demands = f.ActiveDemands?.Count(d => d != null) ?? 0;
            model.factions.items.Add(new RoyalItem
            {
                icon = RoyalUi.Art("Factions"), title = f.FactionName, detail = f.IsInRebellion ? "In open rebellion" : $"Power {f.ComputePower():0}, {f.Stance.ToString().ToLowerInvariant()}", detailTone = f.IsInRebellion ? RoyalTone.Bad : RoyalTone.Muted,
                note = demands > 0 ? demands == 1 ? "1 demand" : demands + " demands" : null, noteTone = RoyalTone.Gold, selected = f == selectedFaction, click = () => { selectedFaction = f; selectedDemand = null; panel?.RefreshAllVisible(); }
            });
        }
        if (selectedFaction == null) return model;
        FactionBloc shown = selectedFaction;
        model.satisfaction = shown.Satisfaction;
        model.faction = new RoyalProfile { name = shown.FactionName, state = shown.IsInRebellion ? "In open rebellion" : "Led by " + (shown.Leader != null ? GovernmentPresentation.FormatGovernorName(civ, shown.Leader) : "nobody"), stateTone = shown.IsInRebellion ? RoyalTone.Bad : RoyalTone.Muted };
        model.faction.effects.Add(new RoyalFact("Alignment", shown.Alignment.ToString()));
        model.faction.effects.Add(new RoyalFact("Members", shown.Members.Count(m => m != null).ToString()));
        model.faction.effects.Add(new RoyalFact("Political power", shown.ComputePower().ToString("0.#")));
        if (shown.ReligiousIdentity != null) model.faction.effects.Add(new RoyalFact("Religion", GovernmentPresentation.NameOf(shown.ReligiousIdentity)));

        selectedDemand = shown.ActiveDemands?.FirstOrDefault(d => d != null);
        if (selectedDemand == null) return model;
        bool request = selectedDemand.category == FactionProposalCategory.CooperativeRequest, petition = selectedDemand.category == FactionProposalCategory.Petition, accepted = request && selectedDemand.state == FactionProposalState.Accepted;
        model.demandTitle = request ? "Request" : petition ? "Petition" : "Demand";
        model.demandWords = selectedDemand.description + (accepted ? "\n\nYou agreed to this. Keep your word before time runs out." : string.Empty) + (request ? $"\n\nIn return: +{selectedDemand.satisfactionReward:0} satisfaction" : string.Empty);
        model.demandTime = $"{Mathf.Max(0, selectedDemand.deadlineTurn - turn)} turns left";
        if (demandFailures.TryGetValue(selectedDemand, out string failure)) model.demandProblem = failure;
        if (accepted) return model;
        model.faction.actions.Add(new RoyalAction("Accept", () => ResolveSelectedDemand(true), RoyalStyle.Green));
        model.faction.actions.Add(new RoyalAction(request || petition ? "Decline" : "Refuse", RequestRefuseSelectedDemand, RoyalStyle.Red));
        return model;
    }
}
