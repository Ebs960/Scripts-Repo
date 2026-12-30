using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;

/// <summary>Plain descriptions of the targeted bonuses of a technology or culture, for its popup.</summary>
public static class ResearchBonusText
{
    public static string Describe(TechData tech) => tech == null ? string.Empty : Build(tech.meleeAttackBonus, tech.rangedAttackBonus,
        tech.cityAttackBonus, tech.buildingBonuses, tech.cityBonuses, tech.improvementBonuses, tech.unitBonuses, tech.diseaseBonuses,
        tech.attritionBonuses, tech.unlockedGovernorTraits, tech);

    public static string Describe(CultureData culture) => culture == null ? string.Empty : Build(culture.meleeAttackBonus, culture.rangedAttackBonus,
        culture.cityAttackBonus, culture.buildingBonuses, culture.cityBonuses, culture.improvementBonuses, culture.unitBonuses, culture.diseaseBonuses,
        culture.attritionBonuses, culture.unlockedGovernorTraits, culture);

    private static string Build(float melee, float ranged, float city, BuildingYieldBonus[] buildings, CityYieldBonus[] cities,
        ImprovementYieldBonus[] improvements, UnitStatBonus[] units, DiseaseModifierBonus[] diseases, AttritionModifierBonus[] attrition,
        GovernorTrait[] traits, ScriptableObject research)
    {
        var lines = new List<string>();
        void Add(object bonus, string target)
        {
            string effects = Effects(bonus);
            if (effects.Length > 0) lines.Add(string.IsNullOrEmpty(target) ? effects : effects + " " + target);
        }
        if (melee != 0f) lines.Add($"{melee * 100f:+0.#;-0.#}% Melee Attack");
        if (ranged != 0f) lines.Add($"{ranged * 100f:+0.#;-0.#}% Ranged Attack");
        if (city != 0f) lines.Add($"{city * 100f:+0.#;-0.#}% City Attack");
        foreach (var bonus in cities ?? new CityYieldBonus[0]) if (bonus != null) Add(bonus, "in every city");
        foreach (var bonus in buildings ?? new BuildingYieldBonus[0])
            if (bonus != null) Add(bonus, bonus.building != null ? $"from every {bonus.building.buildingName} and its upgrades"
                : bonus.useBuildingCategoryFilter ? $"from every {Words(bonus.buildingCategory.ToString())} building" : "from every building");
        foreach (var bonus in improvements ?? new ImprovementYieldBonus[0])
            if (bonus != null) Add(bonus, bonus.improvement != null ? $"from every {bonus.improvement.improvementName} and its upgrades" : "from every farm");
        foreach (var bonus in units ?? new UnitStatBonus[0])
            if (bonus != null) Add(bonus, bonus.unit != null ? $"for {bonus.unit.unitName}"
                : bonus.useUnitCategoryFilter ? $"for {Words(bonus.unitCategory.ToString())} units" : "for all combat units");
        foreach (var bonus in diseases ?? new DiseaseModifierBonus[0]) if (bonus != null) Add(bonus, null);
        foreach (var bonus in attrition ?? new AttritionModifierBonus[0]) if (bonus != null) Add(bonus, null);
        AddRemaining(research, lines, Add);
        foreach (var trait in traits ?? new GovernorTrait[0]) if (trait != null) lines.Add($"Governor trait: {trait.traitName}");
        return string.Join("\n", lines);
    }

    // Plain values and the less common targeted bonuses, which technologies and cultures declare under the same names.
    private static readonly (string field, string text, bool percent)[] Values =
    {
        ("cityCapIncrease", "City Limit", false), ("additionalGovernorSlots", "Governor Slots", false),
        ("pantheonCapIncrease", "Pantheon Limit", false), ("allWorkersWorkPoints", "Work Points for every worker", false),
        ("globalWorkerWorkBonus", "Work Points for every worker", false), ("globalWorkerWorkModifier", "Worker Speed", true),
    };

    private static void AddRemaining(ScriptableObject research, List<string> lines, Action<object, string> add)
    {
        object Read(string field) => research.GetType().GetField(field)?.GetValue(research);
        float Number(string field) => Read(field) is int whole ? whole : Read(field) is float number ? number : 0f;
        foreach (var (field, text, percent) in Values)
        {
            float amount = Number(field);
            if (!Mathf.Approximately(amount, 0f)) lines.Add(percent ? $"{amount * 100f:+0.#;-0.#}% {text}" : $"{amount:+0.#;-0.#} {text}");
        }
        float starvation = Number("herdStarvationPercentReduction");
        if (starvation > 0f) lines.Add($"-{Mathf.Clamp01(starvation) * 100f:0.#}% herd losses from starvation");
        if (Read("unlocksUnitStacking") is true) lines.Add($"Units can stack, up to {Mathf.Max(2, (int)Number("unitStackSizeGranted"))} per tile");
        if (Read("enablesHerding") is true) lines.Add("Animals can be herded");
        if (Read("preventsMosquitoDamage") is true) lines.Add("Prevents mosquito damage");

        void Each(string field, Func<object, string> target)
        {
            if (Read(field) is Array bonuses) foreach (object bonus in bonuses) if (bonus != null) add(bonus, target(bonus));
        }
        Each("equipmentBonuses", bonus => "for " + (Named(bonus, "equipment") ?? "all equipment"));
        Each("equipmentYieldBonuses", bonus => "from " + (Named(bonus, "equipment") ?? "all equipment"));
        Each("workerBonuses", bonus => "for " + (Named(bonus, "worker") ?? "all workers"));
        Each("workerYieldBonuses", bonus => "from " + (Named(bonus, "worker") ?? "all workers"));
        Each("unitYieldBonuses", bonus => "from " + (Named(bonus, "unit") ?? "combat units"));
        Each("unitProductionModifiers", bonus => "when training " + (Named(bonus, "combatUnit") ?? Named(bonus, "workerUnit") ?? "units"));
        Each("herdYieldBonuses", bonus => "from herds");
        Each("genericYieldBonuses", bonus => null);
        Each("nonStateReligionUnhappinessModifiers", bonus => "from other religions");
        Each("tileYieldBonuses", bonus => bonus is TileYieldBonus tile
            ? "on every " + (tile.useImprovementFilter && tile.improvement != null ? tile.improvement.improvementName
                : tile.useResourceFilter && tile.resource != null ? tile.resource.resourceName
                : tile.useBiomeFilter ? Words(tile.biome.ToString()) : "matching") + " tile"
            : null);
    }

    // Data assets keep their display name in a string field that ends in "Name".
    private static string Named(object bonus, string field)
    {
        if (!(bonus.GetType().GetField(field)?.GetValue(bonus) is UnityEngine.Object asset) || asset == null) return null;
        foreach (var candidate in asset.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public))
            if (candidate.FieldType == typeof(string) && candidate.Name.EndsWith("Name", StringComparison.Ordinal) &&
                candidate.GetValue(asset) is string text && text.Length > 0) return text;
        return asset.name;
    }

    // Every numeric field of a bonus is named after its effect and ends in Add (flat) or Pct (fraction).
    private static string Effects(object bonus)
    {
        var parts = new List<string>();
        foreach (var field in bonus.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public))
        {
            object value = field.GetValue(bonus);
            float amount = value is int whole ? whole : value is float number ? number : 0f;
            if (Mathf.Approximately(amount, 0f)) continue;
            if (field.Name.EndsWith("Add", StringComparison.Ordinal))
                parts.Add($"{amount:+0.#;-0.#} {Words(field.Name.Substring(0, field.Name.Length - 3))}");
            else if (field.Name.EndsWith("Pct", StringComparison.Ordinal))
                parts.Add($"{amount * 100f:+0.#;-0.#}% {Words(field.Name.Substring(0, field.Name.Length - 3))}");
        }
        return string.Join(", ", parts);
    }

    private static string Words(string name)
    {
        var text = new StringBuilder();
        for (int i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]) && !char.IsUpper(name[i - 1])) text.Append(' ');
            text.Append(i == 0 ? char.ToUpperInvariant(name[i]) : name[i]);
        }
        return text.ToString();
    }
}
