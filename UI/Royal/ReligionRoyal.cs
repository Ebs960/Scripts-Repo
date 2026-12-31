using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>The religion screen in navy and gold: things to choose from on the left, the chosen one in the middle, the faith of the civilization on the right.</summary>
public partial class ReligionUI
{
    private enum RoyalTab { Pantheons, Religions, Beliefs, Cities }

    [Header("Style")]
    [Tooltip("Navy and gold window with lists. Off: the authored panel with dropdowns.")]
    [SerializeField] private bool royalStyle = true;

    private RoyalScreen royalScreen;
    private RoyalTab royalTab;
    private PantheonData royalPantheon;
    private ReligionData royalReligion;
    private BeliefData royalBelief;
    private City royalSite;
    private string royalMessage;
    private readonly List<GameObject> authoredParts = new List<GameObject>();

    private void DrawRoyal()
    {
        if (playerCiv == null || religionPanel == null) return;
        if (_cachedReligionManager == null) _cachedReligionManager = ReligionManager.Instance;
        if (royalScreen == null)
        {
            foreach (Transform child in religionPanel.transform) if (child.gameObject.activeSelf) authoredParts.Add(child.gameObject);
            foreach (UnityEngine.UI.Graphic own in religionPanel.GetComponents<UnityEngine.UI.Graphic>()) own.enabled = false;
            royalScreen = new RoyalScreen("Royal Religion", religionPanel.transform, RoyalReligionPages.Width, RoyalReligionPages.Height);
        }
        foreach (GameObject part in authoredParts) if (part != null) part.SetActive(false);
        royalScreen.Visible = true;
        RoyalReligionPages.Draw(royalScreen, RoyalModel());
        UIManager.Instance?.WireUIInteractions(royalScreen.Host.gameObject);
    }

    private RoyalReligionModel RoyalModel()
    {
        int perTurn = 0;
        if (playerCiv.cities != null) foreach (City city in playerCiv.cities) if (city != null) perTurn += city.GetFaithPerTurn();
        List<PantheonData> own = (playerCiv.foundedPantheons ?? new List<PantheonData>()).Where(p => p != null).ToList();
        ReligionData faith = playerCiv.StateReligion != null ? playerCiv.StateReligion : playerCiv.foundedReligion;
        var model = new RoyalReligionModel
        {
            close = Hide, message = royalMessage,
            chips = new[] { new RoyalFact("Faith", playerCiv.faith.ToString(), RoyalTone.Gold), new RoyalFact("Per turn", RoyalUi.Signed(perTurn), perTurn > 0 ? RoyalTone.Good : RoyalTone.Plain), new RoyalFact("Pantheons", $"{own.Count} / {playerCiv.CurrentPantheonCap}") },
            faithIcon = faith != null ? faith.icon : null, faithName = faith != null ? faith.religionName : "No religion yet",
            faithState = playerCiv.StateReligion != null ? playerCiv.StateReligion == playerCiv.foundedReligion ? "Your own creation and the state religion" : "State religion" : faith != null ? "Founded by your people" : own.Count > 0 ? "Your people honor " + own[0].pantheonName : "Your people have not settled on any beliefs"
        };
        foreach (RoyalTab tab in Enum.GetValues(typeof(RoyalTab)))
        {
            RoyalTab t = tab;
            model.tabs.Add(new RoyalItem { title = t.ToString(), selected = t == royalTab, click = () => { royalTab = t; royalMessage = null; DrawRoyal(); } });
        }

        model.pantheons.remark = $"{own.Count} of {playerCiv.CurrentPantheonCap}";
        model.pantheons.emptyTitle = "None yet";
        model.pantheons.emptyWords = "A pantheon is the first step toward a religion.";
        foreach (PantheonData pantheon in own)
        {
            bool grows = pantheon.IsSpirit && pantheon.canUpgradeToGod && pantheon.upgradedPantheon != null;
            model.pantheons.items.Add(new RoyalItem
            {
                icon = pantheon.icon != null ? pantheon.icon : RoyalUi.Art("Star"), title = pantheon.pantheonName, detail = BuildPantheonEffectSummary(pantheon, true).Replace(" \u2022 ", ", "), selected = royalTab == RoyalTab.Pantheons && royalPantheon == pantheon,
                note = grows ? "Can grow" : null, noteTone = playerCiv.CanUpgradePantheon(pantheon, out _) ? RoyalTone.Good : RoyalTone.Muted, click = () => { royalTab = RoyalTab.Pantheons; royalPantheon = pantheon; royalMessage = null; DrawRoyal(); }
            });
        }
        BeliefSlots(model);

        switch (royalTab)
        {
            case RoyalTab.Pantheons: Pantheons(model, own); break;
            case RoyalTab.Religions: Religions(model); break;
            case RoyalTab.Beliefs: Beliefs(model); break;
            default: Cities(model); break;
        }
        return model;
    }

    /// <summary>The lines of a summary as facts: "+5% Production" becomes Production, +5%.</summary>
    private static List<RoyalFact> Effects(string summary, string without)
    {
        var facts = new List<RoyalFact>();
        foreach (string raw in (summary ?? string.Empty).Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || (without != null && without.Trim().Contains(line))) continue;
            int cut = line.IndexOf(' ');
            bool signed = cut > 1 && (line[0] == '+' || line[0] == '-');
            facts.Add(signed ? new RoyalFact(line.Substring(cut + 1), line.Substring(0, cut), line[0] == '+' || line.Contains("attrition") || line.Contains("starvation") || line.Contains("damage") ? RoyalTone.Good : RoyalTone.Bad) : new RoyalFact(line, null));
        }
        return facts;
    }

    private static RoyalFact Need(string what, bool met) => new RoyalFact(what, met ? "Met" : "Missing", met ? RoyalTone.Good : RoyalTone.Bad);

    private void Pantheons(RoyalReligionModel model, List<PantheonData> own)
    {
        List<PantheonData> free = _cachedReligionManager != null ? _cachedReligionManager.GetAvailablePantheons() : new List<PantheonData>();
        if (playerCiv.cultureUnlockedPantheons != null)
            foreach (PantheonData pantheon in playerCiv.cultureUnlockedPantheons)
                if (pantheon != null && pantheon.IsSpirit && !free.Contains(pantheon) && (_cachedReligionManager == null || !_cachedReligionManager.IsPantheonClaimed(pantheon))) free.Add(pantheon);
        free.RemoveAll(p => p == null || own.Contains(p));
        if (royalPantheon == null || !(free.Contains(royalPantheon) || own.Contains(royalPantheon))) royalPantheon = free.Count > 0 ? free[0] : own.FirstOrDefault();

        model.choicesTitle = "Pantheons"; model.choicesIcon = RoyalUi.Art("Star"); model.choices.remark = $"{free.Count} free";
        model.choices.emptyTitle = "All taken"; model.choices.emptyWords = "Other peoples have claimed the rest.";
        model.emptyTitle = "Choose a pantheon"; model.emptyWords = "Spirits come first. Some of them can later grow into gods.";
        foreach (PantheonData pantheon in free)
        {
            bool can = playerCiv.CanFoundPantheon(pantheon, out _);
            model.choices.items.Add(new RoyalItem
            {
                icon = pantheon.icon != null ? pantheon.icon : RoyalUi.Art("Star"), title = pantheon.pantheonName, detail = BuildPantheonEffectSummary(pantheon, true).Replace(" \u2022 ", ", "),
                note = $"{playerCiv.GetPantheonCost(pantheon)} faith", noteTone = can ? RoyalTone.Gold : RoyalTone.Muted, selected = pantheon == royalPantheon, click = () => { royalPantheon = pantheon; royalMessage = null; DrawRoyal(); }
            });
        }
        if (royalPantheon == null) return;
        PantheonData shown = royalPantheon;
        bool owned = own.Contains(shown);
        int cost = playerCiv.GetPantheonCost(shown);
        var thing = new RoyalProfile { icon = shown.icon != null ? shown.icon : RoyalUi.Art("Star"), name = shown.pantheonName, description = shown.description, state = owned ? $"{shown.tier}, honored by your people" : $"{shown.tier}, costs {cost} faith", stateTone = owned ? RoyalTone.Good : RoyalTone.Gold };
        thing.effects = Effects(BuildPantheonEffectSummary(shown), shown.description);
        if (!owned)
        {
            bool can = playerCiv.CanFoundPantheon(shown, out string reason);
            thing.requirements.Add(Need($"{cost} faith", playerCiv.faith >= cost));
            thing.requirements.Add(Need("Room for another pantheon", playerCiv.CanFoundMorePantheons()));
            if (!can && playerCiv.faith >= cost && playerCiv.CanFoundMorePantheons()) thing.requirements.Add(new RoyalFact(reason, null, RoyalTone.Bad));
            if (!can && string.IsNullOrEmpty(model.message)) model.message = reason;
            thing.actions.Add(new RoyalAction("Found Pantheon", () => Act(playerCiv.CanFoundPantheon(shown, out string why) ? playerCiv.FoundPantheon(shown) ? null : "The pantheon could not be founded." : why), RoyalStyle.Gold, can, reason));
        }
        if (shown.IsSpirit && shown.canUpgradeToGod && shown.upgradedPantheon != null)
        {
            PantheonData god = shown.upgradedPantheon;
            string gains = BuildPantheonEffectSummary(god, true).Replace(" \u2022 ", ", ");
            thing.notes.Add(new KeyValuePair<string, string>("Can grow into a god", $"{god.pantheonName}, for {god.faithCost} faith: {gains}"));
            if (owned)
            {
                bool can = playerCiv.CanUpgradePantheon(shown, out string reason);
                if (!can && string.IsNullOrEmpty(model.message)) model.message = reason;
                thing.actions.Add(new RoyalAction($"Raise to {god.pantheonName}", () => { royalPantheon = god; Act(playerCiv.CanUpgradePantheon(shown, out string why) ? playerCiv.UpgradePantheon(shown) ? null : "The spirit could not be raised." : why); }, RoyalStyle.Gold, can, reason));
            }
        }
        model.thing = thing;
    }

    private void Act(string problem)
    {
        royalMessage = problem;
        DrawRoyal();
    }

    private void Religions(RoyalReligionModel model)
    {
        model.choicesTitle = "Religions"; model.choicesIcon = RoyalUi.Art("Religion"); model.asksForSite = !playerCiv.hasFoundedReligion;
        model.emptyTitle = "Choose a religion"; model.emptyWords = "Every religion can be founded once in the world.";
        model.choices.emptyTitle = "No religions";
        List<City> sites = (playerCiv.cities ?? new List<City>()).Where(c => c != null && c.owner == playerCiv && c.HasHolySite()).ToList();
        if (!sites.Contains(royalSite)) royalSite = sites.FirstOrDefault();
        model.sites = sites.Count; model.site = Mathf.Max(0, sites.IndexOf(royalSite)); model.siteName = royalSite != null ? royalSite.cityName : null;
        model.chooseSite = i => { royalSite = sites[Mathf.Clamp(i, 0, sites.Count - 1)]; DrawRoyal(); };

        var infos = (ResourceCache.GetAllReligionData() ?? new ReligionData[0]).Where(r => r != null).Distinct().Select(r => new ReligionFoundingInfo(playerCiv, r, royalSite, _cachedReligionManager)).ToList();
        infos = infos.OrderBy(i => i.Religion == playerCiv.foundedReligion ? 0 : i.Availability.CanFound ? 1 : i.IsFounded ? 3 : 2).ThenBy(i => i.FaithCost).ThenBy(i => i.Name).ToList();
        if (royalReligion == null || !infos.Any(i => i.Religion == royalReligion)) royalReligion = infos.Count > 0 ? infos[0].Religion : null;
        model.choices.remark = infos.Count.ToString();
        foreach (ReligionFoundingInfo info in infos)
        {
            ReligionData religion = info.Religion;
            bool mine = religion == playerCiv.foundedReligion;
            model.choices.items.Add(new RoyalItem
            {
                icon = info.Icon != null ? info.Icon : RoyalUi.Art("Religion"), title = info.Name, detail = mine ? "Founded by you" : info.IsFounded ? "Founded by another people" : info.Availability.CanFound ? "Can be founded now" : info.Availability.FailureReason,
                note = info.IsFounded ? null : $"{info.FaithCost} faith", noteTone = info.Availability.CanFound ? RoyalTone.Gold : RoyalTone.Muted, locked = info.IsFounded && !mine, selected = religion == royalReligion, click = () => { royalReligion = religion; royalMessage = null; DrawRoyal(); }
            });
        }
        if (royalReligion == null) return;
        ReligionFoundingInfo shown = infos.First(i => i.Religion == royalReligion);
        ReligionData r2 = shown.Religion;
        var thing = new RoyalProfile { icon = shown.Icon != null ? shown.Icon : RoyalUi.Art("Religion"), name = shown.Name, description = r2.description, state = shown.IsFounded ? "Already founded" : $"Costs {shown.FaithCost} faith", stateTone = shown.IsFounded ? RoyalTone.Muted : RoyalTone.Gold };
        if (!shown.IsFounded)
        {
            thing.requirements.Add(Need($"{shown.FaithCost} faith", playerCiv.faith >= shown.FaithCost));
            List<PantheonData> own = (playerCiv.foundedPantheons ?? new List<PantheonData>()).Where(p => p != null).ToList();
            switch (r2.pantheonRequirementMode)
            {
                case PantheonRequirementMode.Any: thing.requirements.Add(Need("Any pantheon", own.Count > 0)); break;
                case PantheonRequirementMode.MinimumTier: thing.requirements.Add(Need(r2.minimumPantheonTier == PantheonTier.God ? "A god" : "A spirit or a god", own.Any(p => p.tier >= r2.minimumPantheonTier))); break;
                case PantheonRequirementMode.Specific:
                    var fitting = (r2.compatiblePantheons ?? new PantheonData[0]).Where(p => p != null).ToList();
                    thing.requirements.Add(Need(string.Join(" or ", fitting.Select(p => p.pantheonName)), own.Any(fitting.Contains))); break;
            }
            foreach (CultureData culture in (r2.requiredCultures ?? new CultureData[0]).Where(c => c != null)) thing.requirements.Add(Need("Culture: " + GovernmentPresentation.NameOf(culture), playerCiv.researchedCultures != null && playerCiv.researchedCultures.Contains(culture)));
            if (r2.useMinimumAge) thing.requirements.Add(Need(BattleUIUtil.Humanize(r2.minimumAge.ToString()), playerCiv.HasReachedTechAge(r2.minimumAge)));
            thing.requirements.Add(Need("A city with a holy site", sites.Count > 0));
            bool can = shown.Availability.CanFound && !playerCiv.hasFoundedReligion;
            if (!can && string.IsNullOrEmpty(model.message) && sites.Count > 0) model.message = shown.Availability.FailureReason;
            thing.actions.Add(new RoyalAction("Found Religion", () => Act(playerCiv.FoundReligion(r2, royalSite) ? null : "The religion could not be founded."), RoyalStyle.Gold, can, shown.Availability.FailureReason));
        }
        var enhancers = (r2.enhancerBeliefs ?? new BeliefData[0]).Where(b => b != null).Select(b => $"{b.beliefName}: {BuildBeliefEffectSummary(b, true).Replace(" \u2022 ", ", ")}").ToList();
        if (enhancers.Count > 0) thing.notes.Add(new KeyValuePair<string, string>("Beliefs it can bring", string.Join("\n", enhancers)));
        model.thing = thing;
    }

    private void BeliefSlots(RoyalReligionModel model)
    {
        long cost = 0;
        bool changed = false;
        foreach (BeliefCategory category in Enum.GetValues(typeof(BeliefCategory)))
        {
            BeliefCategory c = category;
            _assignedBeliefs.TryGetValue(c, out BeliefData belief);
            BeliefData current = playerCiv.GetCustomBeliefInCategory(c);
            bool pending = belief != current;
            changed |= pending;
            if (pending && belief != null) cost += playerCiv.GetBeliefFaithCost(belief);
            model.beliefs.items.Add(new RoyalItem
            {
                icon = belief != null && belief.icon != null ? belief.icon : RoyalUi.Art("Star"), title = belief != null ? belief.beliefName : c.ToString(), detail = belief != null ? BuildBeliefEffectSummary(belief, true).Replace(" \u2022 ", ", ") : "No belief chosen",
                note = pending ? "Not yet applied" : belief != null ? c.ToString() : "Choose", noteTone = pending ? RoyalTone.Gold : RoyalTone.Muted, locked = false,
                click = () => { royalTab = RoyalTab.Beliefs; royalBelief = belief != null ? belief : BeliefChoices().FirstOrDefault(b => b.category == c); royalMessage = null; DrawRoyal(); }
            });
        }
        if (!changed) return;
        model.dropBeliefs = new RoyalAction("Undo", () => { OnCancelBeliefsClicked(); DrawRoyal(); });
        model.applyBeliefs = new RoyalAction(cost > 0 ? $"Apply ({cost} faith)" : "Apply", () => { OnApplyBeliefsClicked(); DrawRoyal(); }, RoyalStyle.Gold, cost <= playerCiv.faith, "Not enough faith.");
    }

    private List<BeliefData> BeliefChoices() =>
        (ResourceCache.GetAllBeliefData() ?? new BeliefData[0]).Where(b => b != null && playerCiv.CanUseBelief(b)).Distinct().OrderBy(b => b.category).ThenBy(b => b.beliefName).ToList();

    private void Beliefs(RoyalReligionModel model)
    {
        List<BeliefData> beliefs = BeliefChoices();
        model.choicesTitle = "Beliefs"; model.choicesIcon = RoyalUi.Art("Star"); model.choices.remark = beliefs.Count.ToString();
        model.choices.emptyTitle = "No beliefs yet"; model.choices.emptyWords = "Pantheons and religions bring them.";
        model.emptyTitle = "Choose a belief"; model.emptyWords = "You can hold one of every kind.";
        if (royalBelief == null || !beliefs.Contains(royalBelief)) royalBelief = beliefs.FirstOrDefault();
        BeliefCategory? heading = null;
        foreach (BeliefData belief in beliefs)
        {
            if (heading != belief.category) { heading = belief.category; model.choices.items.Add(new RoyalItem { header = true, title = belief.category.ToString() }); }
            bool held = _assignedBeliefs.TryGetValue(belief.category, out BeliefData current) && current == belief;
            model.choices.items.Add(new RoyalItem
            {
                icon = belief.icon != null ? belief.icon : RoyalUi.Art("Star"), title = belief.beliefName, detail = BuildBeliefEffectSummary(belief, true).Replace(" \u2022 ", ", "), note = held ? "Held" : $"{playerCiv.GetBeliefFaithCost(belief)} faith", noteTone = held ? RoyalTone.Good : RoyalTone.Gold,
                selected = belief == royalBelief, click = () => { royalBelief = belief; royalMessage = null; DrawRoyal(); }
            });
        }
        if (royalBelief == null) return;
        BeliefData shown = royalBelief;
        _assignedBeliefs.TryGetValue(shown.category, out BeliefData assigned);
        bool mine = assigned == shown;
        var thing = new RoyalProfile { icon = shown.icon != null ? shown.icon : RoyalUi.Art("Star"), name = shown.beliefName, description = shown.description, state = $"{shown.category}, " + (mine ? "held by your people" : $"costs {playerCiv.GetBeliefFaithCost(shown)} faith"), stateTone = mine ? RoyalTone.Good : RoyalTone.Gold };
        thing.effects = Effects(BuildBeliefEffectSummary(shown), shown.description).Where(f => f.label == null || !f.label.EndsWith(" Faith") || f.value != null).ToList();
        if (assigned != null && !mine) thing.notes.Add(new KeyValuePair<string, string>("Takes the place of", $"{assigned.beliefName}: {BuildBeliefEffectSummary(assigned, true).Replace(" \u2022 ", ", ")}"));
        if (mine) thing.actions.Add(new RoyalAction("Give Up", () => { ClearBeliefCategory(shown.category); DrawRoyal(); }, RoyalStyle.Red));
        else thing.actions.Add(new RoyalAction("Choose", () => { AssignBeliefToCategory(shown.category, shown); DrawRoyal(); }, RoyalStyle.Gold));
        model.thing = thing;
    }

    private void Cities(RoyalReligionModel model)
    {
        model.cities = new RoyalList { emptyTitle = "No cities", emptyWords = "What your cities believe appears here." };
        foreach (CityReligionInfo city in ReligionPresentation.BuildCityOverview(playerCiv, _cachedReligionManager))
            model.cities.items.Add(new RoyalItem
            {
                icon = city.MajorityReligion != null && city.MajorityReligion.icon != null ? city.MajorityReligion.icon : RoyalUi.Art("City"), title = city.Name,
                detail = (city.MajorityReligion != null ? "Mostly " + city.MajorityReligion.religionName : "No main religion") + (city.HasHolySite ? ", has a holy site" : string.Empty),
                note = playerCiv.StateReligion == null ? null : city.MatchesStateReligion ? "Shares the state religion" : city.MajorityReligion != null ? "Another faith" : null, noteTone = city.MatchesStateReligion ? RoyalTone.Good : RoyalTone.Bad
            });
        model.cities.remark = model.cities.items.Count.ToString();
    }
}
