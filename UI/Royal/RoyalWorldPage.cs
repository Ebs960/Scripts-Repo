using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>One setting of the new world: a choice from a row, a switch, or a number to type.</summary>
public sealed class RoyalSetting
{
    public enum Kind { Choice, Switch, Number }
    public Kind kind;
    public string label, value, tip;
    public int index, count;
    public bool on, enabled = true;
    public Action<int> choose;
    public Action<bool> turn;
    public Action<string> type;
}

public sealed class RoyalWorldModel
{
    public string name, description;
    public List<RoyalSetting> peoples = new List<RoyalSetting>(), land = new List<RoyalSetting>(), seed = new List<RoyalSetting>(), beyond = new List<RoyalSetting>();
    public Action back, begin;
}

/// <summary>Draws the screen where a new world is set up, around the turning planet.</summary>
public static class RoyalWorldPage
{
    public const float Width = 1860f, Height = 1040f;

    /// <summary>Returns the square in which the planet belongs.</summary>
    public static RoyalArea Draw(RoyalScreen screen, RoyalWorldModel m)
    {
        RoyalArea body = screen.Window(RoyalUi.Art("World"), "Create Your World", "Shape the land, the weather and the peoples who live in it", null);
        const float gap = 16f, left = 396f, right = 548f, foot = 78f;
        float middle = body.W - left - right - gap * 2f, h = body.H - foot;

        float upper = 396f;
        RoyalArea peoples = body.Card(0f, 0f, left, upper, "Peoples", RoyalUi.Art("Factions"));
        Settings(peoples, m.peoples, 1, 80f);
        RoyalArea beyond = body.Card(0f, upper + gap, left, h - upper - gap, "New Worlds", RoyalUi.Art("World"));
        Settings(beyond, m.beyond, 1, 0f);

        float x = left + middle + gap * 2f, land = 420f;
        Settings(body.Card(x, 0f, right, land, "Land and Climate", RoyalUi.Art("Terrain")), m.land, 2, 84f);
        RoyalArea about = body.Card(x, land + gap, right, h - land - gap);
        about.Text(m.name, 0f, 0f, about.W, 42f, 28f, RoyalUi.Gold, RoyalUi.Title, TextAlignmentOptions.Center);
        about.Divider(54f);
        RoyalArea sheet = about.Scroll("description", 0f, 70f, about.W, about.H - 70f);
        sheet.Fit(sheet.Paragraph(m.description, 0f, 0f, sheet.W, 18f));

        float size = Mathf.Min(middle, h - 72f);
        RoyalArea space = body.Area(left + gap + (middle - size) * 0.5f, 0f, size, size, "Planet");
        RoyalArea seed = body.Area(left + gap, size + 12f, middle, 60f, "Seed");
        foreach (RoyalSetting s in m.seed)
            if (s.kind == RoyalSetting.Kind.Switch) seed.Switch(s.label, s.on, s.turn, 0f, 8f, middle * 0.5f - 8f, s.tip);
            else seed.Input(null, s.value, s.enabled, s.type, middle * 0.5f + 8f, 7f, middle * 0.5f - 8f);

        body.Button(new RoyalAction("Back", m.back), 0f, body.H - 62f, 260f, 62f, 22f);
        body.Button(new RoyalAction("Begin", m.begin, RoyalStyle.Gold), body.W - 380f, body.H - 62f, 380f, 62f, 27f);
        return space.Area(16f, 16f, size - 32f, size - 32f, "Sky");
    }

    /// <summary>The frame over the planet; drawn after the planet has been put in its place.</summary>
    public static void Frame(RoyalArea sky) => sky.Picture("Frame", -16f, -16f, sky.W + 32f, sky.H + 32f, RoyalUi.Art("Portrait Frame"), Color.white, true).fillCenter = false;

    private static void Settings(RoyalArea pane, List<RoyalSetting> settings, int columns, float line)
    {
        float gap = 18f, each = (pane.W - gap * (columns - 1)) / columns, y = 0f;
        for (int i = 0; i < settings.Count; i++)
        {
            RoyalSetting s = settings[i];
            float x = (i % columns) * (each + gap), top = line > 0f ? (i / columns) * line : y;
            if (s.kind == RoyalSetting.Kind.Choice) pane.Selector(s.label, s.value, s.index, s.count, s.choose, x, top, each, s.tip);
            else if (s.kind == RoyalSetting.Kind.Switch) { pane.Switch(s.label, s.on, s.turn, x, top, each, s.tip); y += 52f; }
            else
            {
                // name to the left, number to the right
                pane.Text(s.label, x + 16f, top, each - 140f, 46f, 18f, s.enabled ? RoyalUi.Soft : RoyalUi.Dim, RoyalUi.Body);
                pane.Input(null, s.value, s.enabled, s.type, x + each - 116f, top, 116f);
                y += 54f;
            }
        }
    }
}
