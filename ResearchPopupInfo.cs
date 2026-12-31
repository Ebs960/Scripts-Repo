using System.Collections.Generic;
using System.Text;
using UnityEngine;

public enum ResearchPopupStatus { Locked, Available, Active, Completed }

public class ResearchPopupInfo
{
    public string name;
    public Sprite icon;
    /// <summary>Shown above the status when the popup is not about research, for example "Band structure".</summary>
    public string kind;
    public ResearchPopupStatus status;
    public string description;
    public string costs;
    public float cost;
    public float progress;
    public string currency;
    public string progressLabelOverride;
    public int? turnsRemaining;
    public bool canStart;
    public string actionLabel;
    public string prerequisites;
    public string leadsTo;
    public string buildings;
    public string improvements;
    public string units;
    public string equipment;
    public string governments;
    public string policies;
    public string reveals;
    public string otherUnlocks;
    public string yields;
    public string bonuses;
    public string economicEffects;
    public string upgrades;

    public static ResearchPopupInfo Create(string name, Sprite icon, ResearchPopupStatus status,
        float cost, float progress, int perTurn, string currency)
    {
        cost = Mathf.Max(0, cost);
        progress = status == ResearchPopupStatus.Completed ? cost : Mathf.Clamp(progress, 0, cost);
        return new ResearchPopupInfo
        {
            name = name, icon = icon, status = status,
            cost = cost, progress = progress, currency = currency,
            turnsRemaining = status == ResearchPopupStatus.Completed ? 0 : perTurn > 0
                ? (int?)Mathf.CeilToInt(Mathf.Max(0, cost - progress) / perTurn) : null
        };
    }

    public float ProgressFraction => status == ResearchPopupStatus.Completed ? 1f : cost > 0 ? Mathf.Clamp01(progress / cost) : 0f;

    public string BuildProgressLabel()
    {
        if (!string.IsNullOrEmpty(progressLabelOverride)) return progressLabelOverride;
        string amount = $"{progress:0} / {cost:0} {currency}";
        if (status == ResearchPopupStatus.Completed) return amount;
        if (!turnsRemaining.HasValue) return amount + "  |  No income";
        return $"{amount}  |  {turnsRemaining.Value} {(turnsRemaining.Value == 1 ? "turn" : "turns")}";
    }

    public string BuildBody()
    {
        var body = new StringBuilder();
        Append(body, null, string.IsNullOrWhiteSpace(description) ? null : "<i>" + description.Trim() + "</i>");
        Append(body, "Cost", costs);
        Append(body, "Prerequisites", prerequisites);
        Append(body, "Buildings", buildings);
        Append(body, "Improvements", improvements);
        Append(body, "Units", units);
        Append(body, "Equipment", equipment);
        Append(body, "Governments", governments);
        Append(body, "Policies", policies);
        Append(body, "Reveals", reveals);
        Append(body, "Other Unlocks", otherUnlocks);
        Append(body, null, yields);
        Append(body, "Bonuses", bonuses);
        Append(body, "Economic Effects", economicEffects);
        Append(body, "Upgrade", upgrades);
        Append(body, "Leads To", leadsTo);
        return body.ToString();
    }

    private const string Gold = "#EBBE55", Muted = "#A5B6CB", Parchment = "#F0E2BC";

    /// <summary>The same details laid out for the hover popup: quote, unlocks in two columns, then effects one per line.</summary>
    public string BuildPopupBody()
    {
        var body = new StringBuilder();
        Paragraph(body, FormatDescription(description));
        Section(body, "Cost", Lines(costs));
        Section(body, status == ResearchPopupStatus.Locked ? "Still needs" : "Requires", Lines(prerequisites));

        var unlocks = new StringBuilder();
        Row(unlocks, "Units", units);
        Row(unlocks, "Equipment", equipment);
        Row(unlocks, "Buildings", buildings);
        Row(unlocks, "Improvements", improvements);
        Row(unlocks, "Government", governments);
        Row(unlocks, "Policies", policies);
        Row(unlocks, "Reveals", reveals);
        Row(unlocks, "Also", otherUnlocks);
        Section(body, "Unlocks", unlocks.ToString());

        var effects = new StringBuilder();
        AppendYields(effects);
        AppendLine(effects, Lines(bonuses));
        Section(body, "Effects", effects.ToString());
        Section(body, "Upgrade", Lines(upgrades));
        Section(body, "Leads to", Lines(leadsTo));
        return body.ToString();
    }

    private static string FormatDescription(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();
        int line = text.LastIndexOf('\n');
        string source = line >= 0 ? text.Substring(line + 1).Trim() : string.Empty;
        bool quoted = source.Length > 1 && (source[0] == '-' || source[0] == '\u2013' || source[0] == '\u2014');
        if (quoted) text = text.Substring(0, line).Trim();
        string result = $"<size=108%><color={Parchment}><i>{text}</i></color></size>";
        return quoted ? $"{result}\n<size=88%><color={Muted}>- {source.Substring(1).Trim()}</color></size>" : result;
    }

    // "+1 Culture" with what it does to the income of the player, which used to be a second list of the same bonuses.
    private void AppendYields(StringBuilder effects)
    {
        if (string.IsNullOrWhiteSpace(yields)) return;
        string list = yields.StartsWith("Yields:") ? yields.Substring(7) : yields;
        foreach (string part in list.Split(new[] { ", " }, System.StringSplitOptions.RemoveEmptyEntries))
        {
            string text = part.Trim();
            int space = text.IndexOf(' ');
            string label = space > 0 ? text.Substring(space + 1) : text;
            string line = $"<color={YieldColor(label)}><b>{text}</b></color>";
            foreach (string impact in (economicEffects ?? string.Empty).Split('\n'))
            {
                int colon = impact.IndexOf(':'), arrow = impact.IndexOf("->"), change = impact.LastIndexOf('(');
                if (colon <= 0 || arrow < colon || change < arrow || !label.StartsWith(impact.Substring(0, colon).Trim())) continue;
                line += $"   <color={Muted}>{impact.Substring(colon + 1, arrow - colon - 1).Trim()} to {impact.Substring(arrow + 2, change - arrow - 2).Trim()} per turn</color>";
                break;
            }
            AppendLine(effects, line);
        }
    }

    private static string YieldColor(string label)
    {
        if (label.StartsWith("Food")) return "#9FD67A";
        if (label.StartsWith("Production")) return "#E39A5C";
        if (label.StartsWith("Gold")) return "#F5CF5A";
        if (label.StartsWith("Science")) return "#7CC4F5";
        if (label.StartsWith("Culture")) return "#CE9BF0";
        if (label.StartsWith("Faith")) return "#F4F0D8";
        return "#8FE0CF";
    }

    private static string Lines(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static void Row(StringBuilder rows, string label, string value)
    {
        if (!string.IsNullOrWhiteSpace(value)) AppendLine(rows, $"<color={Muted}>{label}</color><indent=30%>{value.Trim()}</indent>");
    }

    private static void AppendLine(StringBuilder lines, string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        if (lines.Length > 0) lines.Append('\n');
        lines.Append(line);
    }

    private static void Section(StringBuilder body, string title, string content)
    {
        if (!string.IsNullOrWhiteSpace(content)) Paragraph(body, $"<color={Gold}><b>{title.ToUpperInvariant()}</b></color>\n{content}");
    }

    private static void Paragraph(StringBuilder body, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (body.Length > 0) body.Append("\n<size=55%> \n</size>");
        body.Append(text);
    }

    /// <summary>Lists the unlocks the node shows as icons, each under its own heading.</summary>
    public void SetIndexedUnlocks(ResearchUnlockIndex index, UnityEngine.Object research, List<string> remaining)
    {
        if (index == null) return;
        string Take(ResearchUnlockIndex.Kind kind)
        {
            var found = new List<string>(index.Names(research, kind));
            remaining.RemoveAll(found.Contains);
            return JoinRelevant(found);
        }
        equipment = Take(ResearchUnlockIndex.Kind.Equipment);
        governments = Take(ResearchUnlockIndex.Kind.Government);
        policies = Take(ResearchUnlockIndex.Kind.Policy);
        reveals = Take(ResearchUnlockIndex.Kind.Resource);
        otherUnlocks = JoinRelevant(remaining);
    }

    private static void Append(StringBuilder body, string label, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        if (body.Length > 0) body.Append("\n\n");
        if (!string.IsNullOrEmpty(label)) body.Append("<b>").Append(label).Append(":</b> ");
        body.Append(value);
    }

    public static string JoinRelevant(List<string> values) { return values == null ? string.Empty : string.Join(", ", values); }

    public static string FormatBonuses(float attack, float defense, float movement)
    {
        var values = new List<string>();
        if (attack != 0) values.Add($"{(attack > 0 ? "+" : "")}{attack * 100f:0.#}% Attack");
        if (defense != 0) values.Add($"{(defense > 0 ? "+" : "")}{defense * 100f:0.#}% Defense");
        if (movement != 0) values.Add($"{(movement > 0 ? "+" : "")}{movement:0.#} Movement");
        return JoinRelevant(values);
    }
}