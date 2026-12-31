using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>What stands in the band and the tabs above every page about the government.</summary>
public sealed class RoyalGovernmentHead
{
    public Sprite emblem;
    public string title, subtitle;
    public RoyalFact[] chips = Array.Empty<RoyalFact>();
    public List<RoyalItem> tabs = new List<RoyalItem>();
    public Action close;
}

/// <summary>A pane that either lists things or says why there is nothing to list.</summary>
public sealed class RoyalList
{
    public List<RoyalItem> items = new List<RoyalItem>();
    public string emptyTitle, emptyWords, remark;
    public Sprite emptyIcon;
}

/// <summary>One thing described at length: a government, a policy, a pantheon.</summary>
public sealed class RoyalProfile
{
    public Sprite icon, artwork;
    public string name, state, description, quote;
    public RoyalTone stateTone = RoyalTone.Muted;
    public List<RoyalFact> effects = new List<RoyalFact>(), requirements = new List<RoyalFact>(), extras = new List<RoyalFact>();
    public List<KeyValuePair<string, string>> notes = new List<KeyValuePair<string, string>>();
    public List<RoyalAction> actions = new List<RoyalAction>();
    public string message;
}

public sealed class RoyalOverviewModel
{
    public RoyalProfile government;
    public string ruler;
    public RoyalList governors = new RoyalList(), vassals = new RoyalList(), policies = new RoyalList(), within = new RoyalList();
    public List<RoyalFact> realm = new List<RoyalFact>();
    public float opinion, legitimacy;
    public Action manageGovernors, manageVassals, managePolicies, manageGovernment;
}

public sealed class RoyalPoliciesModel
{
    public RoyalList areas = new RoyalList(), policies = new RoyalList();
    public string areaName;
    public RoyalProfile policy;
}

public sealed class RoyalGovernorsModel
{
    public string plural = "Governors", lockedWords;
    public RoyalList roster = new RoyalList(), candidates = new RoyalList(), cities = new RoyalList(), herds = new RoyalList();
    public bool chosen;
    public Sprite portrait;
    public string name, title, status, message, seatTitle, seatWords;
    public RoyalTone statusTone = RoyalTone.Muted;
    public float loyalty;
    public List<RoyalFact> person = new List<RoyalFact>(), character = new List<RoyalFact>(), opinions = new List<RoyalFact>();
    public RoyalAction seat;
    public List<RoyalAction> actions = new List<RoyalAction>();
}

public sealed class RoyalPoliticsModel
{
    public float opinion, legitimacy;
    public string electionTitle, electionWords;
    public List<RoyalFact> causes = new List<RoyalFact>(), electionFacts = new List<RoyalFact>();
    public string eventTitle, eventWords, eventTime, eventCount;
    public List<RoyalAction> eventOptions = new List<RoyalAction>();
    public Action nextEvent;
    public string councilTitle, councilWords;
    public int yes, no, needed;
    public bool voted, passed;
    public RoyalList factions = new RoyalList();
    public RoyalProfile faction;
    public float satisfaction;
    public string demandTitle, demandWords, demandTime, demandProblem;
}

public sealed class RoyalGovernmentTypesModel
{
    public RoyalList governments = new RoyalList();
    public RoyalProfile government;
    public string costWords;
    public bool affordable;
    public string council, election, titles, unlocks;
}

/// <summary>Draws the pages about the government: overview, policies, governors, political affairs and forms of government.</summary>
public static class RoyalGovernmentPages
{
    public const float Width = 1800f, Height = 984f;
    private const float Gap = 16f, Top = 66f;

    /// <summary>Window, band and tabs. Returns the space for the page.</summary>
    public static RoyalArea Open(RoyalScreen screen, RoyalGovernmentHead head)
    {
        RoyalArea body = screen.Window(head.emblem, head.title, head.subtitle, head.close, head.chips);
        body.Tabs(head.tabs, 0f);
        return body.Area(0f, Top, body.W, body.H - Top, "Page");
    }

    private static void Fill(RoyalArea pane, string key, RoyalList list, float each = 64f, float y = 0f, float h = 0f)
    {
        if (h <= 0f) h = pane.H - y;
        if (list.items.Count == 0) pane.Empty(list.emptyIcon, list.emptyTitle, list.emptyWords, 0f, y, pane.W, h);
        else pane.List(key, list.items, 0f, y, pane.W, h, each);
    }

    /// <summary>Picture, name and state side by side, the description below. Returns where the next thing can start.</summary>
    public static float Heading(RoyalArea pane, RoyalProfile thing, float artwork = 0f)
    {
        float y = 0f;
        if (thing.artwork != null && artwork > 0f)
        {
            RoyalArea picture = pane.Area(0f, 0f, pane.W, artwork, "Artwork");
            picture.Rect.gameObject.AddComponent<UnityEngine.UI.RectMask2D>();
            float shape = thing.artwork.rect.width / Mathf.Max(1f, thing.artwork.rect.height), wide = Mathf.Max(pane.W, artwork * shape), tall = wide / shape;
            picture.Picture("Picture", (pane.W - wide) * 0.5f, (artwork - tall) * 0.35f, wide, tall, thing.artwork, Color.white, false);
            picture.Picture("Shade", 0f, artwork - 110f, pane.W, 110f, RoyalUi.Art("Fade"), new Color(0.02f, 0.06f, 0.13f, 0.95f), false);
            y = artwork - 56f;
        }
        pane.Medallion(thing.icon, 0f, y, 92f);
        pane.Text(thing.name, 108f, y + 10f, pane.W - 108f, 42f, 31f, RoyalUi.Parchment, RoyalUi.Title);
        pane.Text(thing.state, 109f, y + 52f, pane.W - 109f, 26f, 18f, RoyalUi.Of(thing.stateTone), RoyalUi.Strong);
        y += 104f;
        if (!string.IsNullOrWhiteSpace(thing.quote)) y += pane.Paragraph("<i>" + thing.quote.Trim() + "</i>", 0f, y, pane.W, 18f, RoyalTone.Gold) + 8f;
        if (!string.IsNullOrWhiteSpace(thing.description)) y += pane.Paragraph(thing.description, 0f, y, pane.W, 19f) + 12f;
        return y;
    }

    /// <summary>A small golden heading with a line; returns where its contents start.</summary>
    public static float Section(RoyalArea pane, string title, float y, float x = 0f, float w = 0f)
    {
        if (w <= 0f) w = pane.W;
        pane.Text(title.ToUpperInvariant(), x, y, w, 26f, 16f, RoyalUi.Gold, RoyalUi.Strong);
        pane.Picture("Line", x, y + 27f, w, 1.5f, null, new Color(0.9f, 0.7f, 0.35f, 0.28f), false);
        return y + 34f;
    }

    public static float Notes(RoyalArea pane, RoyalProfile thing, float y)
    {
        foreach (var note in thing.notes)
        {
            if (string.IsNullOrWhiteSpace(note.Value)) continue;
            y = Section(pane, note.Key, y);
            y += pane.Paragraph(note.Value, 0f, y, pane.W, 18f) + 14f;
        }
        return y;
    }

    // ---------------------------------------------------------------- overview

    public static void Overview(RoyalArea page, RoyalOverviewModel m)
    {
        const float left = 430f, right = 480f;
        float middle = page.W - left - right - Gap * 2f, upper = Mathf.Round(page.H * 0.55f), lower = page.H - upper - Gap;

        RoyalArea governors = page.Card(0f, 0f, left, upper, "Governors", RoyalUi.Art("Governors"), m.governors.remark);
        Fill(governors, "governors", m.governors, 64f, 0f, governors.H - 62f);
        governors.Button(new RoyalAction("Manage Governors", m.manageGovernors), 0f, governors.H - 50f, governors.W, 50f, 18f);

        RoyalArea vassals = page.Card(0f, upper + Gap, left, lower, "Vassals", RoyalUi.Art("Vassals"), m.vassals.remark);
        Fill(vassals, "vassals", m.vassals, 64f, 0f, vassals.H - 62f);
        vassals.Button(new RoyalAction("Manage Vassals", m.manageVassals), 0f, vassals.H - 50f, vassals.W, 50f, 18f);

        RoyalArea center = page.Card(left + Gap, 0f, middle, page.H);
        float state = 150f, bottom = center.H - state;
        if (m.government != null)
        {
            float room = bottom - 78f, painting = m.government.artwork != null ? Mathf.Round((room - 18f) * 0.75f + 18f) : 0f, from = painting > 0f ? painting + 20f : 0f;
            if (painting > 0f) center.Painting(0f, 0f, painting, room, m.government.artwork);
            RoyalArea about = center.Scroll("about", from, 0f, center.W - from, room);
            float y = Heading(about, m.government);
            if (m.government.effects.Count > 0) { y = Section(about, "Effects", y); y += about.Facts(m.government.effects, 0f, y, about.W, painting > 0f ? 1 : 2) + 14f; }
            y = Notes(about, m.government, y);
            about.Fit(y);
        }
        else
        {
            center.Empty(RoyalUi.Art("Government"), "No government yet", "Your people live by custom alone. A government gives lasting bonuses, a title for your ruler and room for policies.", 0f, 0f, center.W, 250f);
            float y = Section(center, "Within reach", 262f);
            Fill(center, "within", m.within, 66f, y, bottom - 74f - y);
        }
        center.Button(new RoyalAction(m.government != null ? "Change Government" : "See All Governments", m.manageGovernment, RoyalStyle.Gold, true, null, null), (center.W - 380f) * 0.5f, bottom - 62f, 380f, 54f, 20f);
        float at = Section(center, "State of the realm", bottom);
        float half = (center.W - 30f) * 0.5f;
        center.Text("Public opinion", 0f, at, 200f, 26f, 18f, RoyalUi.Soft);
        center.Bar(150f, at + 2f, half - 150f, 22f, m.opinion / 100f, Mood(m.opinion), m.opinion.ToString("0") + "%");
        center.Text("Legitimacy", 0f, at + 34f, 200f, 26f, 18f, RoyalUi.Soft);
        center.Bar(150f, at + 36f, half - 150f, 22f, m.legitimacy / 100f, Mood(m.legitimacy), m.legitimacy.ToString("0") + "%");
        if (!string.IsNullOrEmpty(m.ruler)) { center.Text("Ruler", 0f, at + 68f, 200f, 26f, 18f, RoyalUi.Soft); center.Text(m.ruler, 150f, at + 68f, half - 150f, 26f, 18f, RoyalUi.Parchment, RoyalUi.Strong); }
        center.Facts(m.realm, half + 30f, at - 2f, half, 1, 18f, 32f);

        RoyalArea policies = page.Card(left + middle + Gap * 2f, 0f, right, page.H, "Policies", RoyalUi.Art("Policies"), m.policies.remark);
        Fill(policies, "policies", m.policies, 62f, 0f, policies.H - 62f);
        policies.Button(new RoyalAction("Choose Policies", m.managePolicies), 0f, policies.H - 50f, policies.W, 50f, 18f);
    }

    public static Color Mood(float percent) => percent >= 60f ? RoyalUi.Good : percent >= 40f ? RoyalUi.Gold : RoyalUi.Bad;

    // ---------------------------------------------------------------- policies

    public static void Policies(RoyalArea page, RoyalPoliciesModel m)
    {
        const float left = 400f, middle = 560f;
        RoyalArea areas = page.Card(0f, 0f, left, page.H, "Fields", RoyalUi.Art("Policies"), m.areas.remark);
        Fill(areas, "areas", m.areas, 60f);
        RoyalArea list = page.Card(left + Gap, 0f, middle, page.H, m.areaName, null, m.policies.remark);
        Fill(list, "policy list " + m.areaName, m.policies, 66f);
        RoyalArea about = page.Card(left + middle + Gap * 2f, 0f, page.W - left - middle - Gap * 2f, page.H);
        if (m.policy == null) { about.Empty(RoyalUi.Art("Policies"), "Choose a policy", "Two policies can be in force in every field. Adopting one costs policy points; repealing one is free but refunds nothing."); return; }
        Profile(about, "policy", m.policy);
    }

    /// <summary>A full description with its buttons at the bottom.</summary>
    public static void Profile(RoyalArea pane, string key, RoyalProfile thing, float artwork = 0f, int columns = 1)
    {
        int rows = thing.actions.Count == 0 ? 0 : (thing.actions.Count + 1) / 2;
        float foot = rows == 0 ? 0f : rows * 62f + 4f;
        if (!string.IsNullOrEmpty(thing.message)) foot += 34f;
        RoyalArea sheet = pane.Scroll(key + thing.name, 0f, 0f, pane.W, pane.H - foot);
        float y = Heading(sheet, thing, artwork);
        if (thing.effects.Count > 0) { y = Section(sheet, "Effects", y); y += sheet.Facts(thing.effects, 0f, y, sheet.W, columns) + 14f; }
        if (thing.requirements.Count > 0) { y = Section(sheet, "Requirements", y); y += sheet.Facts(thing.requirements, 0f, y, sheet.W, columns) + 14f; }
        if (thing.extras.Count > 0) { y = Section(sheet, "Reactions", y); y += sheet.Facts(thing.extras, 0f, y, sheet.W, columns) + 14f; }
        y = Notes(sheet, thing, y);
        sheet.Fit(y);
        if (!string.IsNullOrEmpty(thing.message)) pane.Text(thing.message, 0f, pane.H - foot + 2f, pane.W, 28f, 17f, RoyalUi.Bad, RoyalUi.Strong, TMPro.TextAlignmentOptions.Center);
        if (rows > 0) pane.Buttons(thing.actions, 0f, pane.H - rows * 62f + 8f, pane.W, 54f, Mathf.Min(2, thing.actions.Count), 19f);
    }

    // ---------------------------------------------------------------- governors

    public static void Governors(RoyalArea page, RoyalGovernorsModel m)
    {
        if (m.lockedWords != null)
        {
            RoyalArea only = page.Card(0f, 0f, page.W, page.H);
            only.Empty(RoyalUi.Art("Governors"), m.plural + " are not available yet", m.lockedWords, 0f, 60f, only.W, 330f);
            string[] names = { "They run your cities", "They have opinions", "They sit on councils" };
            string[] words = { "A governor gives bonuses to the cities and herds they hold, and grows better at it with experience.", "Gifts and holdings win them over. Broken promises and lost cities do not, and an angry governor may rebel.", "Some governments give governors a seat and a vote on your laws." };
            string[] icons = { "Assign", "Pressure", "Council" };
            float wide = 440f, start = (only.W - wide * 3f - 40f) * 0.5f;
            for (int i = 0; i < 3; i++)
            {
                RoyalArea card = only.Card(start + i * (wide + 20f), 430f, wide, 210f, names[i], RoyalUi.Art(icons[i]), null, true);
                card.Paragraph(words[i], 0f, 4f, card.W, 19f);
            }
            return;
        }
        const float left = 420f, right = 520f;
        float middle = page.W - left - right - Gap * 2f, upper = Mathf.Round(page.H * 0.56f);
        Fill(page.Card(0f, 0f, left, upper, m.plural, RoyalUi.Art("Governors"), m.roster.remark), "roster", m.roster, 68f);
        Fill(page.Card(0f, upper + Gap, left, page.H - upper - Gap, "Candidates", RoyalUi.Art("Grant Seat"), m.candidates.remark), "candidates", m.candidates, 68f);

        float x = left + middle + Gap * 2f;
        Fill(page.Card(x, 0f, right, upper, "Cities", RoyalUi.Art("City"), m.cities.remark), "cities", m.cities, 68f);
        Fill(page.Card(x, upper + Gap, right, page.H - upper - Gap, "Herds", RoyalUi.Art("Herd"), m.herds.remark), "herds", m.herds, 68f);

        RoyalArea center = page.Card(left + Gap, 0f, middle, page.H);
        if (!m.chosen) { center.Empty(RoyalUi.Art("Governors"), "Nobody holds office", "Appoint one of the candidates on the left. A governor can then be given cities and herds on the right."); return; }
        center.Portrait(0f, 0f, 210f, 256f, m.portrait, RoyalUi.Art("Governors"));
        center.Text(m.name, 232f, 2f, center.W - 232f, 44f, 31f, RoyalUi.Parchment, RoyalUi.Title);
        center.Text(m.title, 233f, 46f, center.W - 233f, 26f, 18f, RoyalUi.Soft, RoyalUi.Strong);
        center.Text("Loyalty", 233f, 84f, 90f, 24f, 18f, RoyalUi.Soft);
        center.Bar(316f, 84f, center.W - 316f, 24f, (m.loyalty + 100f) / 200f, Mood((m.loyalty + 100f) * 0.5f), RoyalUi.Signed(m.loyalty, "0"), 0.5f);
        center.Facts(m.person, 233f, 120f, center.W - 233f, 2, 18f, 30f);
        if (!string.IsNullOrEmpty(m.status)) center.Text(m.status, 233f, 222f, center.W - 233f, 28f, 18f, RoyalUi.Of(m.statusTone), RoyalUi.Strong);

        float half = (center.W - 28f) * 0.5f, below = 272f, foot = center.H - 236f;
        float a = Section(center, "Character", below, 0f, half);
        center.Facts(m.character, 0f, a, half, 1, 18f, 30f);
        float b = Section(center, "What moves their loyalty", below, half + 28f, half);
        if (m.opinions.Count == 0) center.Paragraph("Nothing in particular at the moment.", half + 28f, b, half, 18f, RoyalTone.Muted);
        else { RoyalArea why = center.Scroll("why", half + 28f, b, half, foot - b - 12f); why.Fit(why.Facts(m.opinions, 0f, 0f, why.W)); }

        float s = Section(center, m.seatTitle, foot);
        if (m.seat != null) center.Button(m.seat, center.W - 280f, s, 280f, 48f, 17f);
        center.Paragraph(m.seatWords, 0f, s + 4f, center.W - (m.seat != null ? 300f : 0f), 18f, RoyalTone.Muted, 56f);
        float d = Section(center, "Actions", s + 62f);
        center.Buttons(m.actions, 0f, d + 2f, center.W, 58f, m.actions.Count, 16f);
        if (!string.IsNullOrEmpty(m.message)) center.Text(m.message, 0f, d + 64f, center.W, 26f, 17f, RoyalUi.Gold, RoyalUi.Strong, TMPro.TextAlignmentOptions.Center);
    }

    // ---------------------------------------------------------------- political affairs

    public static void Politics(RoyalArea page, RoyalPoliticsModel m)
    {
        const float left = 470f, right = 560f;
        float middle = page.W - left - right - Gap * 2f, upper = Mathf.Round(page.H * 0.62f), lower = page.H - upper - Gap;

        RoyalArea mood = page.Card(0f, 0f, left, upper, "Public Opinion", RoyalUi.Art("Factions"));
        mood.Text(m.opinion.ToString("0.#") + "%", 0f, 0f, mood.W, 62f, 50f, Mood(m.opinion), RoyalUi.Title, TMPro.TextAlignmentOptions.Center);
        mood.Bar(0f, 70f, mood.W, 26f, m.opinion / 100f, Mood(m.opinion), null, 0.5f);
        mood.Text("A ruler is re-elected at 50%", 0f, 100f, mood.W, 24f, 16f, RoyalUi.Soft, null, TMPro.TextAlignmentOptions.Center);
        mood.Text("Legitimacy", 0f, 138f, 140f, 26f, 18f, RoyalUi.Soft);
        mood.Bar(120f, 140f, mood.W - 120f, 22f, m.legitimacy / 100f, Mood(m.legitimacy), m.legitimacy.ToString("0.#") + "%");
        float y = Section(mood, "What people talk about", 182f);
        if (m.causes.Count == 0) mood.Paragraph("Nothing is weighing on people at the moment.", 0f, y + 2f, mood.W, 18f, RoyalTone.Muted);
        else { RoyalArea why = mood.Scroll("causes", 0f, y, mood.W, mood.H - y); why.Fit(why.Facts(m.causes, 0f, 0f, why.W)); }

        RoyalArea election = page.Card(0f, upper + Gap, left, lower, "Elections", RoyalUi.Art("Elections"));
        election.Text(m.electionTitle, 0f, 0f, election.W, 30f, 20f, RoyalUi.Parchment, RoyalUi.Title);
        float e = 34f + election.Paragraph(m.electionWords, 0f, 34f, election.W, 18f, RoyalTone.Muted) + 8f;
        if (m.electionFacts.Count > 0) { RoyalArea sheet = election.Scroll("election", 0f, e, election.W, election.H - e); sheet.Fit(sheet.Facts(m.electionFacts, 0f, 0f, sheet.W)); }

        RoyalArea events = page.Card(left + Gap, 0f, middle, upper, "Events", RoyalUi.Art("Events"), m.eventCount);
        if (m.eventTitle == null) events.Empty(RoyalUi.Art("Events"), "All is quiet", "Requests, scandals and crises of state appear here and wait for your answer.");
        else
        {
            events.Text(m.eventTitle, 0f, 0f, events.W, 36f, 25f, RoyalUi.Parchment, RoyalUi.Title);
            events.Text(m.eventTime, 0f, 36f, events.W, 26f, 17f, RoyalUi.Gold, RoyalUi.Strong);
            float foot = m.eventOptions.Count * 60f + (m.nextEvent != null ? 0f : 0f);
            RoyalArea words = events.Scroll("event", 0f, 70f, events.W, events.H - 78f - foot);
            words.Fit(words.Paragraph(m.eventWords, 0f, 0f, words.W, 19f));
            events.Buttons(m.eventOptions, 0f, events.H - foot + 6f, events.W, 50f, 1, 18f);
            if (m.nextEvent != null) events.Button(new RoyalAction("Next", m.nextEvent), events.W - 120f, 0f, 120f, 40f, 16f);
        }

        RoyalArea council = page.Card(left + Gap, upper + Gap, middle, lower, "Council Votes", RoyalUi.Art("Council"));
        if (!m.voted) council.Empty(RoyalUi.Art("Council"), m.councilTitle, m.councilWords);
        else
        {
            council.Paragraph(m.councilTitle, 0f, 0f, council.W, 19f, RoyalTone.Plain, 54f);
            float total = Mathf.Max(1f, m.yes + m.no);
            council.Bar(0f, 62f, council.W, 30f, m.yes / total, RoyalUi.Good, $"{m.yes} for   ·   {m.no} against", m.needed / total);
            council.Text(m.passed ? "Passed" : "Rejected", 0f, 100f, council.W * 0.5f, 34f, 23f, m.passed ? RoyalUi.Good : RoyalUi.Bad, RoyalUi.Title);
            council.Text($"{m.needed} votes needed", council.W * 0.5f, 100f, council.W * 0.5f, 34f, 18f, RoyalUi.Soft, null, TMPro.TextAlignmentOptions.MidlineRight);
        }

        RoyalArea factions = page.Card(left + middle + Gap * 2f, 0f, right, page.H, "Factions", RoyalUi.Art("Factions"), m.factions.remark);
        if (m.faction == null) { factions.Empty(RoyalUi.Art("Factions"), m.factions.emptyTitle, m.factions.emptyWords); return; }
        float listed = Mathf.Min(3f, m.factions.items.Count) * 70f - 6f;
        factions.List("factions", m.factions.items, 0f, 0f, factions.W, listed, 64f);
        float f = listed + 18f;
        factions.Text(m.faction.name, 0f, f, factions.W, 36f, 24f, RoyalUi.Parchment, RoyalUi.Title);
        factions.Text(m.faction.state, 0f, f + 36f, factions.W, 26f, 17f, RoyalUi.Of(m.faction.stateTone), RoyalUi.Strong);
        factions.Text("Satisfaction", 0f, f + 70f, 130f, 24f, 18f, RoyalUi.Soft);
        factions.Bar(126f, f + 71f, factions.W - 126f, 22f, m.satisfaction / 100f, Mood(m.satisfaction), m.satisfaction.ToString("0") + "%");
        f += 104f + factions.Facts(m.faction.effects, 0f, f + 104f, factions.W) + 12f;
        f = Section(factions, m.demandTitle ?? "Demands", f);
        float room = factions.H - f - (m.faction.actions.Count > 0 ? 64f : 0f) - 30f;
        RoyalArea demand = factions.Scroll("demand", 0f, f, factions.W, room);
        demand.Fit(demand.Paragraph(m.demandWords ?? "This faction asks for nothing at the moment.", 0f, 0f, demand.W, 18f, m.demandWords == null ? RoyalTone.Muted : RoyalTone.Plain));
        factions.Text(m.demandProblem ?? m.demandTime, 0f, f + room, factions.W, 28f, 17f, m.demandProblem != null ? RoyalUi.Bad : RoyalUi.Gold, RoyalUi.Strong);
        factions.Buttons(m.faction.actions, 0f, factions.H - 54f, factions.W, 54f, 0, 19f);
    }

    // ---------------------------------------------------------------- forms of government

    public static void GovernmentTypes(RoyalArea page, RoyalGovernmentTypesModel m)
    {
        const float left = 420f;
        Fill(page.Card(0f, 0f, left, page.H, "Governments", RoyalUi.Art("Government"), m.governments.remark), "governments", m.governments, 66f);
        if (m.government == null) { page.Card(left + Gap, 0f, page.W - left - Gap, page.H).Empty(RoyalUi.Art("Government"), "Choose a government", null); return; }
        RoyalProfile g = m.government;
        // The paintings are upright, three to four. They get the full height of the page.
        float painting = Mathf.Round((page.H - 18f) * 0.75f + 18f), x = left + painting + Gap * 2f;
        page.Painting(left + Gap, 0f, painting, page.H, g.artwork, g.icon);

        RoyalArea side = page.Card(x, 0f, page.W - x, page.H);
        float foot = 58f + 40f + (string.IsNullOrEmpty(g.message) ? 0f : 30f);
        RoyalArea sheet = side.Scroll("government " + g.name, 0f, 0f, side.W, side.H - foot);
        float y = Heading(sheet, g);
        y = Section(sheet, "Effects", y);
        if (g.effects.Count > 0) y += sheet.Facts(g.effects, 0f, y, sheet.W, 2) + 14f; else y += sheet.Paragraph("No lasting bonuses.", 0f, y, sheet.W, 18f, RoyalTone.Muted) + 14f;
        if (g.requirements.Count > 0) { y = Section(sheet, "Requirements", y); y += sheet.Facts(g.requirements, 0f, y, sheet.W) + 14f; }
        y = Notes(sheet, g, y);
        foreach (var part in new[] { ("Unlocks", m.unlocks), ("Council", m.council), ("Elections", m.election), ("Titles", m.titles) })
            if (!string.IsNullOrWhiteSpace(part.Item2)) { y = Section(sheet, part.Item1, y); y += sheet.Paragraph(part.Item2, 0f, y, sheet.W, 18f) + 14f; }
        if (g.extras.Count > 0) { y = Section(sheet, "Your governors", y); y += sheet.Facts(g.extras, 0f, y, sheet.W) + 10f; }
        sheet.Fit(y);
        if (!string.IsNullOrEmpty(g.message)) side.Text(g.message, 0f, side.H - foot, side.W, 28f, 16f, RoyalUi.Bad, RoyalUi.Strong, TMPro.TextAlignmentOptions.Center);
        side.Text(m.costWords, 0f, side.H - 96f, side.W, 32f, 18f, m.affordable ? RoyalUi.Parchment : RoyalUi.Bad, RoyalUi.Strong, TMPro.TextAlignmentOptions.Center);
        side.Buttons(g.actions, 0f, side.H - 58f, side.W, 58f, 0, 21f);
    }
}
