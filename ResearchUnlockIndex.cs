using System.Collections.Generic;
using UnityEngine;

/// <summary>What each technology or culture unlocks, with icons. Built once per tree, not per node.</summary>
public sealed class ResearchUnlockIndex
{
    public struct Entry
    {
        public string name;
        public Sprite icon;
    }

    public enum Kind { Other, Equipment, Government, Policy, Resource }

    private readonly Dictionary<(Object research, Kind kind), List<string>> names = new Dictionary<(Object, Kind), List<string>>();

    /// <summary>Every unlock of one kind by name. Unlike the node's icons, variants that share artwork are all listed.</summary>
    public IReadOnlyList<string> Names(Object research, Kind kind) =>
        research != null && names.TryGetValue((research, kind), out var list) ? list : System.Array.Empty<string>();

    private static readonly List<Entry> Nothing = new List<Entry>();
    private readonly Dictionary<Object, List<Entry>> entries = new Dictionary<Object, List<Entry>>();

    private const int NodeSlots = 5;
    private readonly HashSet<Object> withStats = new HashSet<Object>();

    /// <summary>Unlocks first, then icons for the stats it improves while the node still has free slots.</summary>
    public IReadOnlyList<Entry> For(Object research)
    {
        if (research == null) return Nothing;
        entries.TryGetValue(research, out var list);
        if (!withStats.Add(research) || !(research is ScriptableObject data)) return list ?? Nothing;
        if (list == null) entries[research] = list = new List<Entry>();
        foreach (string stat in ResearchStatIcons.StatsOf(data))
        {
            if (list.Count >= NodeSlots) break;
            list.Add(new Entry { name = stat, icon = ResearchStatIcons.Find(stat) });
        }
        PicturedFirst(list);
        return list;
    }

    public ResearchUnlockIndex()
    {
        foreach (var item in ResourceCache.GetAllCombatUnits() ?? new CombatUnitData[0])
            if (item != null) Add(item.unitName, item.icon, item.requiredTechs, item.requiredCultures);
        foreach (var item in ResourceCache.GetAllWorkerUnits() ?? new WorkerUnitData[0])
            if (item != null) Add(item.unitName, item.icon, item.requiredTechs, item.requiredCultures);
        foreach (var item in ResourceCache.GetAllBuildings() ?? new BuildingData[0])
            if (item != null) Add(item.buildingName, item.icon, item.requiredTechs, item.requiredCultures);
        foreach (var item in ResourceCache.GetAllImprovements() ?? new ImprovementData[0])
            if (item != null && !item.retiredFromConstruction) Add(item.improvementName, item.icon, item.requiredTechs, item.requiredCultures);
        foreach (var item in ResourceCache.GetAllEquipment() ?? new EquipmentData[0])
            if (item != null) Add(item.equipmentName, item.icon, item.requiredTechs, item.requiredCultures, Kind.Equipment);
        foreach (var item in ResourceCache.GetAllGovernmentData() ?? new GovernmentData[0])
            if (item != null) Add(item.governmentName, item.icon, item.requiredTechs, item.requiredCultures, Kind.Government);
        foreach (var item in ResourceCache.GetAllPolicyData() ?? new PolicyData[0])
            if (item != null) Add(item.policyName, item.icon, item.requiredTechs, item.requiredCultures, Kind.Policy);
        foreach (var item in ResourceCache.GetAllResourceData() ?? new ResourceData[0])
            if (item != null) Add(item.resourceName, item.icon, item.requiredTechsToReveal, item.requiredCulturesToReveal, Kind.Resource);
        foreach (var item in ResourceCache.GetAllImprovements() ?? new ImprovementData[0])
            if (item != null && !item.retiredFromConstruction && item.availableUpgrades != null)
                foreach (var upgrade in item.availableUpgrades)
                {
                    if (upgrade == null || string.IsNullOrWhiteSpace(upgrade.upgradeName)) continue;
                    Add(upgrade.requiredTech, upgrade.upgradeName, upgrade.icon);
                    Add(upgrade.requiredCulture, upgrade.upgradeName, upgrade.icon);
                }
        foreach (var tech in ResourceCache.GetAllTechData() ?? new TechData[0])
            if (tech != null) AddFeatures(tech, tech.unlockedReligions, tech.unlockedLeaders, tech.unlockedGovernorTraits, null, null);
        foreach (var culture in ResourceCache.GetAllCultureData() ?? new CultureData[0])
            if (culture != null) AddFeatures(culture, culture.unlockedReligions, culture.unlockedLeaders, culture.unlockedGovernorTraits,
                culture.unlocksPantheons, culture.unlocksBeliefs);
        foreach (var list in entries.Values) PicturedFirst(list);
    }

    private void AddFeatures(Object research, ReligionData[] religions, LeaderData[] leaders, GovernorTrait[] traits, PantheonData[] pantheons, BeliefData[] beliefs)
    {
        if (religions != null) foreach (var item in religions) if (item != null) Add(research, item.religionName, item.icon);
        if (leaders != null) foreach (var item in leaders) if (item != null) Add(research, item.leaderName, item.portrait);
        if (traits != null) foreach (var item in traits) if (item != null) Add(research, item.traitName, item.icon);
        if (pantheons != null) foreach (var item in pantheons) if (item != null) Add(research, item.pantheonName, item.icon);
        if (beliefs != null) foreach (var item in beliefs) if (item != null) Add(research, item.beliefName, item.icon);
    }

    // Entries with artwork come first, so a node's few slots show pictures.
    private static void PicturedFirst(List<Entry> list)
    {
        var pictured = list.FindAll(entry => entry.icon != null);
        pictured.AddRange(list.FindAll(entry => entry.icon == null));
        list.Clear();
        list.AddRange(pictured);
    }

    private void Add(string name, Sprite icon, TechData[] techs, CultureData[] cultures, Kind kind = Kind.Other)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        if (techs != null) foreach (var tech in techs) Add(tech, name, icon, kind);
        if (cultures != null) foreach (var culture in cultures) Add(culture, name, icon, kind);
    }

    private void Add(Object research, string name, Sprite icon, Kind kind = Kind.Other)
    {
        if (research == null) return;
        if (!names.TryGetValue((research, kind), out var known)) names[(research, kind)] = known = new List<string>();
        if (!known.Contains(name)) known.Add(name);
        if (!entries.TryGetValue(research, out var list)) entries[research] = list = new List<Entry>();
        // Regional variants share a name or artwork; one of them is enough.
        foreach (var entry in list) if (entry.name == name || icon != null && entry.icon == icon) return;
        list.Add(new Entry { name = name, icon = icon });
    }
}
