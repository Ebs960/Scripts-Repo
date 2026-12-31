using System;
using System.Collections.Generic;
using UnityEngine;

public sealed class RoyalReligionModel
{
    public RoyalFact[] chips = Array.Empty<RoyalFact>();
    public List<RoyalItem> tabs = new List<RoyalItem>();
    public Action close;
    public RoyalList choices = new RoyalList();
    public string choicesTitle = "Pantheons", message;
    public Sprite choicesIcon;
    public RoyalProfile thing;
    public string emptyTitle, emptyWords;
    // founding a religion needs a city with a holy site
    public string siteName;
    public int site, sites;
    public Action<int> chooseSite;
    public bool asksForSite;
    // the faith of the civilization
    public Sprite faithIcon;
    public string faithName, faithState;
    public RoyalList pantheons = new RoyalList(), beliefs = new RoyalList();
    public RoyalAction applyBeliefs, dropBeliefs;
    // cities
    public RoyalList cities;
}

/// <summary>Draws the religion screen: a list to choose from, the chosen thing at length, and the faith of the civilization.</summary>
public static class RoyalReligionPages
{
    public const float Width = 1800f, Height = 984f;
    private const float Gap = 16f;

    public static void Draw(RoyalScreen screen, RoyalReligionModel m)
    {
        RoyalArea body = screen.Window(RoyalUi.Art("Religion"), "Religion", m.faithState, m.close, m.chips);
        body.Tabs(m.tabs, 0f);
        RoyalArea page = body.Area(0f, 66f, body.W, body.H - 66f, "Page");
        const float left = 430f, right = 500f;
        float middle = page.W - left - right - Gap * 2f;

        Faith(page, m, left + middle + Gap * 2f, right);
        if (m.cities != null)
        {
            RoyalArea all = page.Card(0f, 0f, left + middle + Gap, page.H, "Faith in your cities", RoyalUi.Art("City"), m.cities.remark);
            if (m.cities.items.Count == 0) all.Empty(RoyalUi.Art("City"), m.cities.emptyTitle, m.cities.emptyWords); else all.List("cities", m.cities.items, 0f, 0f, all.W, all.H, 66f);
            return;
        }
        RoyalArea list = page.Card(0f, 0f, left, page.H, m.choicesTitle, m.choicesIcon, m.choices.remark);
        if (m.choices.items.Count == 0) list.Empty(m.choicesIcon, m.choices.emptyTitle, m.choices.emptyWords); else list.List(m.choicesTitle, m.choices.items, 0f, 0f, list.W, list.H, 66f);

        RoyalArea about = page.Card(left + Gap, 0f, middle, page.H);
        if (m.thing == null) { about.Empty(m.choicesIcon, m.emptyTitle, m.emptyWords); return; }
        m.thing.message = m.message;
        if (!m.asksForSite) { RoyalGovernmentPages.Profile(about, "faith", m.thing, 0f, 2); return; }
        RoyalArea upper = about.Area(0f, 0f, about.W, about.H - 150f);
        var actions = m.thing.actions; m.thing.actions = new List<RoyalAction>(); m.thing.message = null;
        RoyalGovernmentPages.Profile(upper, "faith", m.thing, 0f, 2);
        m.thing.actions = actions;
        float y = about.H - 142f;
        if (m.sites > 0) about.Selector("Founded in", m.siteName, m.site, m.sites, m.chooseSite, 0f, y, about.W);
        else about.Paragraph("A religion is founded in a city with a holy site. Build one first.", 0f, y + 8f, about.W, 18f, RoyalTone.Muted, 0f, null, TMPro.TextAlignmentOptions.Top);
        if (!string.IsNullOrEmpty(m.message)) about.Text(m.message, 0f, y - 30f, about.W, 26f, 17f, RoyalUi.Bad, RoyalUi.Strong, TMPro.TextAlignmentOptions.Center);
        about.Buttons(actions, 0f, about.H - 58f, about.W, 58f, 0, 20f);
    }

    private static void Faith(RoyalArea page, RoyalReligionModel m, float x, float w)
    {
        RoyalArea faith = page.Card(x, 0f, w, page.H, "Your Faith", RoyalUi.Art("Star"));
        faith.Medallion(m.faithIcon != null ? m.faithIcon : RoyalUi.Art("Religion"), 0f, 0f, 104f, m.faithIcon != null ? 1f : 0.55f);
        faith.Text(m.faithName, 120f, 20f, faith.W - 120f, 36f, 24f, RoyalUi.Parchment, RoyalUi.Title);
        faith.Text(m.faithState, 121f, 56f, faith.W - 121f, 26f, 17f, RoyalUi.Soft, RoyalUi.Strong);
        float y = RoyalGovernmentPages.Section(faith, "Pantheons   " + m.pantheons.remark, 118f);
        float room = 206f;
        if (m.pantheons.items.Count == 0) faith.Empty(RoyalUi.Art("Star"), m.pantheons.emptyTitle, m.pantheons.emptyWords, 0f, y, faith.W, room); else faith.List("own pantheons", m.pantheons.items, 0f, y, faith.W, room, 62f);
        y = RoyalGovernmentPages.Section(faith, "Beliefs", y + room + 10f);
        float foot = m.applyBeliefs != null ? 62f : 0f;
        faith.List("beliefs", m.beliefs.items, 0f, y, faith.W, faith.H - y - foot, 56f, 5f);
        if (m.applyBeliefs != null) faith.Buttons(new[] { m.dropBeliefs, m.applyBeliefs }, 0f, faith.H - 52f, faith.W, 52f, 2, 17f);
    }
}
