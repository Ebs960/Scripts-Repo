using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

/// <summary>The stats a technology or culture can improve, and the icon that stands for each on its tree node.</summary>
[CreateAssetMenu(menuName = "Research/Research Stat Icons")]
public sealed class ResearchStatIcons : ScriptableObject
{
    [Serializable]
    public struct Icon
    {
        public string stat;
        public Sprite sprite;
    }

    [Tooltip("One entry per stat. A stat without an icon is written out by name on the node.")]
    public Icon[] icons = new Icon[0];

    private static ResearchStatIcons instance;

    // First match wins, so specific names come before the general ones they contain.
    private static readonly (string part, string stat)[] Rules =
    {
        ("cost", null), ("citycap", "Cities"), ("pantheon", "Faith"), ("religion", "Faith"), ("bandcap", "Bands"), ("governor", "Governors"),
        ("policypoint", "Policy"), ("herd", "Herds"), ("starvation", "Herds"),
        ("disease", "Resilience"), ("infection", "Resilience"), ("spread", "Resilience"), ("duration", "Resilience"),
        ("winter", "Resilience"), ("damagereduction", "Resilience"), ("chancereduction", "Resilience"),
        ("penalty", "Resilience"), ("loss", "Resilience"), ("mosquito", "Resilience"), ("immunity", "Resilience"),
        ("sight", "Range"), ("happiness", "Happiness"), ("order", "Order"), ("population", "Population"),
        ("work", "Labor"), ("level", "Experience"), ("experience", "Experience"),
        ("food", "Food"), ("hunting", "Food"), ("foraging", "Food"), ("gathering", "Food"),
        ("production", "Production"), ("gold", "Gold"), ("trade", "Gold"), ("science", "Science"), ("culture", "Culture"), ("faith", "Faith"),
        ("attack", "Attack"), ("defense", "Defense"), ("heal", "Health"), ("move", "Movement"), ("range", "Range"), ("stacking", "Attack"),
    };

    public static List<string> StatsOf(ScriptableObject research)
    {
        var stats = new List<string>();
        if (research != null) Collect(research, stats, 0);
        return stats;
    }

    /// <summary>The stat a described effect is about, or null: "+5% Melee Attack for Clubman" is about Attack.</summary>
    public static string StatOf(string effect)
    {
        string words = (effect ?? string.Empty).Replace(" ", string.Empty).ToLowerInvariant();
        string best = null;
        int first = int.MaxValue;
        // What is named first counts, not what it is for.
        foreach (var rule in Rules)
        {
            int at = rule.stat != null ? words.IndexOf(rule.part, StringComparison.Ordinal) : -1;
            if (at >= 0 && at < first) { first = at; best = rule.stat; }
        }
        return best;
    }

    public static Sprite Find(string stat)
    {
        if (instance == null) instance = Resources.Load<ResearchStatIcons>("Research Stat Icons");
        if (instance != null)
            foreach (var icon in instance.icons) if (icon.stat == stat) return icon.sprite;
        return null;
    }

    private static void Collect(object source, List<string> stats, int depth)
    {
        foreach (var field in source.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public))
        {
            object value = field.GetValue(source);
            if (value is Array array && depth == 0)
            {
                foreach (object entry in array)
                    if (entry != null && !(entry is UnityEngine.Object) && !entry.GetType().IsPrimitive && !entry.GetType().IsEnum && !(entry is string))
                        Collect(entry, stats, 1);
                continue;
            }
            bool set = value is int whole ? whole != 0 : value is float number ? !Mathf.Approximately(number, 0f) :
                value is bool flag && flag && depth == 0;
            if (!set) continue;
            string name = field.Name.ToLowerInvariant();
            if (depth > 0 && name.StartsWith("required")) continue;
            foreach (var rule in Rules)
            {
                if (!name.Contains(rule.part)) continue;
                if (rule.stat != null && !stats.Contains(rule.stat)) stats.Add(rule.stat);
                break;
            }
        }
    }
}
