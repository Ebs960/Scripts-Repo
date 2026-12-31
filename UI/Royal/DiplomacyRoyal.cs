using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>The diplomacy screen in navy and gold: the peoples we know, a stage for their leader, and relations, deals and subjects beside it.</summary>
public partial class DiplomacyUI
{
    [Header("Style")]
    [Tooltip("Navy and gold window with a stage for the leader. Off: the authored panel.")]
    [SerializeField] private bool royalStyle = true;

    /// <summary>A leader in motion for the stage, when one is there: a picture drawn by a camera. Asked for the civilization and its mood.</summary>
    public static Func<Civilization, LeaderMood, Texture> LiveLeader;

    private enum RoyalPick { None, Gold, Resource, Amount, Technology, City }

    private RoyalScreen royalScreen;
    private RoyalPick royalPick;
    private bool royalPickOurs, royalDirty;
    private string royalAmount = string.Empty, royalWords = string.Empty, royalProblem;

    private void LateUpdate()
    {
        if (!royalStyle || !royalDirty) return;
        royalDirty = false;
        DrawRoyal();
    }

    private void DrawRoyal()
    {
        if (playerCiv == null) return;
        if (royalScreen == null)
        {
            if (mainPanel != null) mainPanel.SetActive(false);
            royalScreen = new RoyalScreen("Royal Diplomacy", mainPanel != null ? mainPanel.transform.parent : transform, RoyalDiplomacyPages.Width, RoyalDiplomacyPages.Height);
            if (mainPanel != null) royalScreen.Host.SetSiblingIndex(mainPanel.transform.GetSiblingIndex() + 1); // below the question before a war
        }
        if (mainPanel != null && mainPanel.activeSelf) mainPanel.SetActive(false);
        RoyalDiplomacyPages.Draw(royalScreen, RoyalModel());
        UIManager.Instance?.WireUIInteractions(royalScreen.Host.gameObject);
    }

    private static string Words(Enum value) => BattleUIUtil.Humanize(value.ToString());

    private static RoyalTone ToneOf(DiplomaticState state) => state switch
    {
        DiplomaticState.War => RoyalTone.Bad, DiplomaticState.Alliance => RoyalTone.Good, DiplomaticState.Trade => RoyalTone.Gold, DiplomaticState.Peace => RoyalTone.Plain, _ => RoyalTone.Gold
    };

    private RoyalDiplomacyModel RoyalModel()
    {
        DiplomacyManager diplomacy = DiplomacyManager.Instance;
        var model = new RoyalDiplomacyModel { close = Hide, chosen = selectedCiv != null, tab = (int)activeTab, words = royalWords };
        int income = 0;
        if (playerCiv.cities != null) foreach (City city in playerCiv.cities) if (city != null) income += city.GetGoldPerTurn();
        model.chips = new[] { new RoyalFact("Gold", playerCiv.gold.ToString(), RoyalTone.Gold), new RoyalFact("Per turn", RoyalUi.Signed(income), income >= 0 ? RoyalTone.Good : RoyalTone.Bad) };
        var known = CivilizationManager.Instance != null ? CivilizationManager.Instance.GetAllCivs().Where(IsKnownContact).ToList() : new List<Civilization>();
        model.peoples.remark = known.Count.ToString();
        foreach (Civilization civ in known)
        {
            DiplomaticState relation = diplomacy != null ? diplomacy.GetRelationship(civ, playerCiv) : DiplomaticState.Peace;
            Civilization c = civ;
            model.peoples.items.Add(new RoyalItem { icon = c.civData != null && c.civData.icon != null ? c.civData.icon : RoyalUi.Art("World"), title = GovernmentPresentation.NameOf(c), detail = ElectionManager.GetCurrentRulerName(c), note = Words(relation), noteTone = ToneOf(relation), selected = c == selectedCiv, click = () => OnCivSelected(c) });
        }
        if (selectedCiv == null || diplomacy == null) { model.chosen = false; return model; }

        DiplomaticState state = diplomacy.GetRelationship(playerCiv, selectedCiv);
        LeaderData leader = selectedCiv.leader;
        bool elected = selectedCiv.electionState?.currentOffice?.governorId >= 0;
        model.leader = ElectionManager.GetCurrentRulerName(selectedCiv);
        model.people = GovernmentPresentation.NameOf(selectedCiv);
        model.state = Words(state); model.stateTone = ToneOf(state);
        model.color = MapUi.ColorOf(selectedCiv);
        model.emblem = selectedCiv.civData != null && selectedCiv.civData.icon != null ? selectedCiv.civData.icon : RoyalUi.Art("World");
        if (!elected) model.live = LiveLeader?.Invoke(selectedCiv, currentMood);
        if (elected) model.portrait = ElectionManager.GetCurrentRulerPortrait(selectedCiv);
        else if (leader != null) { model.portrait = leader.GetMoodSprite(currentMood); model.painting = model.portrait == null ? leader.background : null; }

        float reputation = diplomacy.GetEffectiveReputation(selectedCiv, playerCiv);
        int trust = diplomacy.GetEffectiveTrustLevel(selectedCiv, playerCiv);
        model.trust = trust / 10f; model.trustWords = $"{trust} of 10";
        model.reputation = (reputation + 100f) / 200f; model.reputationWords = RoyalUi.Signed(reputation, "0");
        if (diplomacy.GetDiplomaticMemory(selectedCiv).events.TryGetValue(playerCiv, out var past))
            foreach (var record in past.Where(e => e != null).Reverse().Take(8))
            {
                bool kind = record.eventType == DiplomaticEventType.AcceptedAlliance || record.eventType == DiplomaticEventType.HonoredTreaty || record.eventType == DiplomaticEventType.SharedInformation || record.eventType == DiplomaticEventType.ProvidedAid;
                model.memory.Add(new RoyalFact(PastEvent(record.eventType), $"turn {record.turnOccurred}", kind ? RoyalTone.Good : RoyalTone.Bad));
            }

        model.tabs.Add(new RoyalItem { title = "Relations", selected = activeTab == LedgerTab.Overview, click = ShowOverviewTab });
        model.tabs.Add(new RoyalItem { title = "Negotiate", selected = activeTab == LedgerTab.Negotiate, click = ShowNegotiateTab, warning = isIncomingProposal });
        if (HasRelevantSubjectContract()) model.tabs.Add(new RoyalItem { title = "Subject", selected = activeTab == LedgerTab.Subjects, click = ShowSubjectsTab });
        model.message = royalProblem;
        if (activeTab == LedgerTab.Overview) Relations(model, leader, state);
        else if (activeTab == LedgerTab.Negotiate) Deal(model);
        else Contract(model);
        if (royalPick != RoyalPick.None) model.picker = PickerModel();
        return model;
    }

    private static string PastEvent(DiplomaticEventType type) => type switch
    {
        DiplomaticEventType.BrokePeace => "You broke the peace", DiplomaticEventType.DeclaredWar => "You declared war on them", DiplomaticEventType.Denounced => "You denounced them",
        DiplomaticEventType.RefusedTrade => "You turned down a deal", DiplomaticEventType.AcceptedAlliance => "You became allies", DiplomaticEventType.HonoredTreaty => "You kept an agreement",
        DiplomaticEventType.SharedInformation => "You shared what you knew", DiplomaticEventType.ProvidedAid => "You sent help", DiplomaticEventType.AttackedAlly => "You attacked their ally",
        DiplomaticEventType.SpiedOn => "You spied on them", DiplomaticEventType.TradedWithEnemy => "You traded with their enemy", _ => Words(type)
    };

    private void Relations(RoyalDiplomacyModel model, LeaderData leader, DiplomaticState state)
    {
        float Strength(Civilization civ) { float sum = 0f; foreach (CombatUnit unit in civ.combatUnits) if (unit != null) sum += unit.CurrentAttack + unit.CurrentDefense; return sum; }
        float Gold(Civilization civ) { float sum = 0f; foreach (City city in civ.cities) if (city != null) sum += city.GetGoldPerTurn(); return Mathf.Round(sum * (1f + civ.goldModifier)); }
        float ours = Gold(playerCiv), theirs = Gold(selectedCiv);
        model.contests.Add(new RoyalContest("Military strength", Strength(playerCiv), Strength(selectedCiv)));
        model.contests.Add(new RoyalContest("Gold per turn", Mathf.Max(0f, ours), Mathf.Max(0f, theirs), RoyalUi.Signed(ours, "0"), RoyalUi.Signed(theirs, "0")));
        model.contests.Add(new RoyalContest("Cities", playerCiv.cities.Count(c => c != null), selectedCiv.cities.Count(c => c != null)));
        model.contests.Add(new RoyalContest("Technologies", playerCiv.researchedTechs?.Count ?? 0, selectedCiv.researchedTechs?.Count ?? 0));
        model.contests.Add(new RoyalContest("Cultures", playerCiv.researchedCultures?.Count ?? 0, selectedCiv.researchedCultures?.Count ?? 0));
        model.facts.Add(new RoyalFact("Government", selectedCiv.currentGovernment != null ? GovernmentPresentation.NameOf(selectedCiv.currentGovernment) : "None"));
        model.facts.Add(new RoyalFact("State religion", selectedCiv.StateReligion != null ? selectedCiv.StateReligion.religionName : "None"));
        model.facts.Add(new RoyalFact("Learning now", selectedCiv.currentTech != null ? selectedCiv.currentTech.techName : "Nothing"));
        if (leader != null)
        {
            if (leader.primaryAgenda != LeaderAgenda.None) model.character.Add(new RoyalFact("Cares most about", Agenda(leader.primaryAgenda)));
            if (leader.secondaryAgenda != LeaderAgenda.None) model.character.Add(new RoyalFact("And also", Agenda(leader.secondaryAgenda)));
            if (leader.likesTraits != null && leader.likesTraits.Length > 0) model.character.Add(new RoyalFact("Respects", string.Join(", ", leader.likesTraits.Select(t => Words(t))), RoyalTone.Good));
            if (leader.dislikesTraits != null && leader.dislikesTraits.Length > 0) model.character.Add(new RoyalFact("Dislikes", string.Join(", ", leader.dislikesTraits.Select(t => Words(t))), RoyalTone.Bad));
            model.character.Add(new RoyalFact("Temper", leader.aggressiveness >= 7 ? "Quick to go to war" : leader.aggressiveness >= 4 ? "Measured" : "Peaceful", leader.aggressiveness >= 7 ? RoyalTone.Bad : RoyalTone.Plain));
        }
        if (isIncomingProposal) return;
        if (state == DiplomaticState.War) model.actions.Add(new RoyalAction("Ask for Peace", OnMakePeaceClicked, RoyalStyle.Green));
        else
        {
            if (state != DiplomaticState.Vassal) model.actions.Add(new RoyalAction("Demand Submission", OnOfferVassalageClicked, RoyalStyle.Navy, true, "Ask them to become your subject. The weaker they are next to you, the likelier they are to agree."));
            model.actions.Add(new RoyalAction("Declare War", OnDeclareWarClicked, RoyalStyle.Red));
        }
    }

    private static string Agenda(LeaderAgenda agenda) => agenda switch
    {
        LeaderAgenda.Militaristic => "Conquest", LeaderAgenda.Expansionist => "New land", LeaderAgenda.Scientific => "Science", LeaderAgenda.Cultural => "Culture", LeaderAgenda.Religious => "Faith", LeaderAgenda.Economic => "Trade and gold",
        LeaderAgenda.Diplomatic => "Alliances", LeaderAgenda.Isolationist => "Being left alone", LeaderAgenda.CityState => "City states", LeaderAgenda.Wonder => "Wonders", LeaderAgenda.Naval => "The sea", LeaderAgenda.Environmental => "Nature", _ => "A bit of everything"
    };

    private void Deal(RoyalDiplomacyModel model)
    {
        string people = GovernmentPresentation.NameOf(selectedCiv);
        model.give.emptyTitle = model.receive.emptyTitle = "Nothing";
        model.give.emptyWords = isIncomingProposal ? "They ask for nothing." : "Add what you are ready to give.";
        model.receive.emptyWords = isIncomingProposal ? "They offer nothing." : "Add what you want in return.";
        Fill(model.give, GetPlayerGiveItems());
        Fill(model.receive, GetPlayerReceiveItems());
        if (isIncomingProposal)
        {
            model.message ??= $"{people} waits for your answer.";
            model.actions.Add(new RoyalAction("Accept", OnAcceptDealClicked, RoyalStyle.Green));
            model.actions.Add(new RoyalAction("Refuse", OnRejectDealClicked, RoyalStyle.Red));
            return;
        }
        foreach (bool side in new[] { true, false })
        {
            bool ours = side;
            List<RoyalAction> add = ours ? model.addGive : model.addReceive;
            add.Add(new RoyalAction("Gold", () => Pick(RoyalPick.Gold, ours)));
            add.Add(new RoyalAction("Resource", () => Pick(RoyalPick.Resource, ours)));
            add.Add(new RoyalAction("Technology", () => Pick(RoyalPick.Technology, ours)));
            add.Add(new RoyalAction("City", () => Pick(RoyalPick.City, ours)));
        }
        string reason = null;
        bool valid = currentOffer != null && DiplomacyManager.Instance.TryValidateComplexDeal(currentOffer, out reason);
        model.actions.Add(new RoyalAction("Propose Deal", OnProposeDealClicked, RoyalStyle.Gold, valid, reason ?? "Add something to the deal first."));
    }

    private void Fill(RoyalList list, List<DealItem> items)
    {
        if (items == null) return;
        foreach (DealItem item in items)
        {
            DealItem captured = item;
            list.items.Add(new RoyalItem
            {
                icon = GetDealItemIcon(item) ?? RoyalUi.Art(item.itemType == DealItemType.City ? "City" : item.itemType == DealItemType.MakePeace ? "Diplomacy" : "Trade"), title = item.GetDisplayText(),
                note = isIncomingProposal ? null : "Remove", noteTone = RoyalTone.Bad, click = isIncomingProposal ? (Action)null : () => { items.Remove(captured); royalProblem = null; royalDirty = true; }
            });
        }
    }

    private void Contract(RoyalDiplomacyModel model)
    {
        SubjectManager manager = SubjectManager.Instance;
        VassalContract contract = manager.GetContract(playerCiv, selectedCiv);
        bool overlord = contract != null;
        contract ??= manager.GetContract(selectedCiv, playerCiv);
        if (contract == null) { model.subjectWords = "There is no contract between you."; return; }
        model.subjectWords = overlord ? $"{model.people} answers to you." : $"You answer to {model.people}.";
        model.subject.Add(new RoyalFact("Contract", contract.isCapitulated ? "Forced on them in war" : "Agreed freely"));
        model.subject.Add(new RoyalFact("Gold tribute", contract.goldTributePct.ToString("P0"), RoyalTone.Gold));
        if (overlord) model.subject.Add(new RoyalFact("Their opinion of you", manager.GetEffectiveSubjectOpinion(contract).ToString("+0;-0;0")));
        model.subject.Add(new RoyalFact("Wish for freedom", $"{contract.libertyDesire:0} of {contract.EffectiveBreakawayThreshold:0}", contract.libertyDesire > contract.EffectiveBreakawayThreshold * 0.7f ? RoyalTone.Bad : RoyalTone.Plain));
        if (!overlord) return;
        SubjectActionResult check = manager.CanInterfere(playerCiv, selectedCiv, TurnManager.Instance?.round ?? 0);
        if (!check.success) model.message ??= check.reason;
        model.actions.Add(new RoyalAction("Raise Tribute", OnRaiseTributeClicked, RoyalStyle.Navy, check.success, check.reason));
        model.actions.Add(new RoyalAction("Lower Tribute", OnLowerTributeClicked, RoyalStyle.Navy, check.success, check.reason));
        model.actions.Add(new RoyalAction("Press Your Faith", OnForceReligionClicked, RoyalStyle.Navy, check.success, check.reason));
        model.actions.Add(new RoyalAction("Replace Governor", OnReplaceGovernorClicked, RoyalStyle.Navy, check.success, check.reason));
        model.actions.Add(new RoyalAction("Release Them", OnBreakVassalageClicked, RoyalStyle.Red));
    }

    // ---------------------------------------------------------------- what to put into the deal

    private void Pick(RoyalPick what, bool ours)
    {
        if (selectedCiv == null || isIncomingProposal) return;
        royalPick = what; royalPickOurs = ours; royalProblem = null; royalAmount = string.Empty;
        DrawRoyal();
    }

    private bool ClosePick()
    {
        if (royalPick == RoyalPick.None) return false;
        royalPick = RoyalPick.None; royalProblem = null; pendingResource = null;
        royalDirty = true;
        return true;
    }

    private bool InDeal(Func<DealItem, bool> test) => currentOffer.proposerItems.Concat(currentOffer.recipientItems).Any(item => item != null && test(item));

    private RoyalPickerModel PickerModel()
    {
        Civilization giver = royalPickOurs ? playerCiv : selectedCiv, taker = royalPickOurs ? selectedCiv : playerCiv;
        string verb = royalPickOurs ? "Offer " : "Ask for ";
        var model = new RoyalPickerModel { close = () => ClosePick(), problem = royalProblem };
        void Take(DealItem item) { AddDealItem(item, royalPickOurs); ClosePick(); }
        if (royalPick == RoyalPick.Gold || royalPick == RoyalPick.Amount)
        {
            bool gold = royalPick == RoyalPick.Gold;
            int most = gold ? Mathf.Max(0, giver.gold - GetCommittedGold(royalPickOurs)) : pendingResourceMaximum;
            ResourceData resource = pendingResource;
            model.title = verb + (gold ? "Gold" : resource.resourceName);
            model.words = $"{GovernmentPresentation.NameOf(giver)} can spare {most}";
            model.amount = royalAmount;
            model.setAmount = words => royalAmount = words;
            model.confirm = new RoyalAction("Add", () =>
            {
                if (!int.TryParse(royalAmount, out int amount) || amount < 1 || amount > most) { royalProblem = most > 0 ? $"Type a number from 1 to {most}" : "There is nothing to give"; royalDirty = true; return; }
                Take(gold ? new DealItem { itemType = DealItemType.Gold, goldAmount = amount } : new DealItem { itemType = DealItemType.Resource, resource = resource, resourceAmount = amount });
            }, RoyalStyle.Gold);
            return model;
        }
        model.items = new RoyalList { emptyTitle = "Nothing to choose from" };
        if (royalPick == RoyalPick.Resource)
        {
            model.title = verb + "Resources"; model.items.emptyWords = $"{GovernmentPresentation.NameOf(giver)} has none in store.";
            if (giver.resourceStockpile != null)
                foreach (var pair in giver.resourceStockpile)
                {
                    int spare = pair.Value - GetCommittedResourceAmount(royalPickOurs, pair.Key);
                    ResourceData resource = pair.Key;
                    if (spare > 0 && resource != null) model.items.items.Add(new RoyalItem { icon = resource.icon != null ? resource.icon : RoyalUi.Art("Trade"), title = resource.resourceName, note = $"{spare} in store", click = () => { pendingResource = resource; pendingResourceMaximum = spare; royalAmount = "1"; royalPick = RoyalPick.Amount; DrawRoyal(); } });
                }
        }
        else if (royalPick == RoyalPick.Technology)
        {
            model.title = verb + "a Technology"; model.items.emptyWords = royalPickOurs ? "They already know everything you know." : "You already know everything they know.";
            if (giver.researchedTechs != null && taker.researchedTechs != null)
                foreach (TechData tech in giver.researchedTechs)
                {
                    TechData t = tech;
                    if (t == null || taker.researchedTechs.Contains(t) || InDeal(i => i.itemType == DealItemType.Technology && i.tech == t)) continue;
                    model.items.items.Add(new RoyalItem { icon = t.techIcon != null ? t.techIcon : RoyalUi.Art("Star"), title = t.techName, detail = BattleUIUtil.Humanize(t.techAge.ToString()), click = () => Take(new DealItem { itemType = DealItemType.Technology, tech = t }) });
                }
        }
        else
        {
            model.title = verb + "a City"; model.items.emptyWords = "A capital cannot be traded, and there are no other cities.";
            foreach (City city in giver.cities)
            {
                City c = city;
                if (c == null || c.owner != giver || c.isCapital || InDeal(i => i.itemType == DealItemType.City && i.city == c)) continue;
                model.items.items.Add(new RoyalItem { icon = RoyalUi.Art("City"), title = c.cityName, detail = $"Population {c.Population}", click = () => Take(new DealItem { itemType = DealItemType.City, city = c }) });
            }
        }
        return model;
    }
}
