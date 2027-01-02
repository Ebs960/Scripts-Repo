using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>What the tooltips of the top bar say: where every yield comes from, what is in the stores and what it is good for.</summary>
public static class TopBarTips
{
    private enum Kind { Food, Gold, Science, Culture, Policy, Faith }

    // ---------------------------------------------------------------- yields

    public static TipPage Yield(Civilization civ, string name, Sprite icon)
    {
        if (civ == null) return null;
        Kind kind = name switch { "Food" => Kind.Food, "Gold" => Kind.Gold, "Science" => Kind.Science, "Culture" => Kind.Culture, "Faith" => Kind.Faith, _ => Kind.Policy };
        var page = new TipPage(name, icon);
        int change = PerTurn(civ, kind), store = Store(civ, kind);
        switch (kind)
        {
            case Kind.Food: page.Say("Everybody eats every turn. New people cost food too. When the stores are empty, people starve."); break;
            case Kind.Gold: page.Say("Pays your soldiers and buys buildings, units and deals."); break;
            case Kind.Science: page.Say("Goes into the technology you are researching."); break;
            case Kind.Culture: page.Say("Goes into the culture your people are adopting."); break;
            case Kind.Policy: page.Say("Spent on policies and governments."); break;
            case Kind.Faith: page.Say("Spent on a pantheon, a religion and holy works."); break;
        }
        if (kind != Kind.Science && kind != Kind.Culture) page.Line("In your stores", store.ToString("N0"), store < 0 ? RoyalTone.Bad : RoyalTone.Gold);
        page.Line("Change per turn", RoyalUi.Signed(change, "N0"), change < 0 ? RoyalTone.Bad : change > 0 ? RoyalTone.Good : RoyalTone.Muted);
        if (change < 0 && store > 0) page.Line("Lasts for", Turns(store / -change), store / -change < 5 ? RoyalTone.Bad : RoyalTone.Plain);
        if (kind == Kind.Science) Research(page, civ.currentTech != null ? civ.currentTech.techName : null, civ.currentTech, civ.currentTechProgress, civ.currentTech != null ? civ.currentTech.scienceCost : 0, change, civ.currentTech != null ? civ.currentTech.techIcon : null);
        if (kind == Kind.Culture) Research(page, civ.currentCulture != null ? civ.currentCulture.cultureName : null, civ.currentCulture, civ.currentCultureProgress, civ.currentCulture != null ? civ.currentCulture.cultureCost : 0, change, civ.currentCulture != null ? civ.currentCulture.cultureIcon : null);

        List<TipLine> gains = Income(civ, kind), costs = Costs(civ, kind);
        int known = 0;
        foreach (var (line, amount) in gains.Concat(costs).Select(x => (x, int.Parse(x.value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.CurrentCulture)))) known += amount;
        int rest = change - known;
        if (rest != 0) (rest > 0 ? gains : costs).Add(Entry("Bonuses and other effects", rest));
        if (gains.Count > 0) { page.Head("Comes from"); page.lines.AddRange(gains); }
        if (costs.Count > 0) { page.Head("Goes to"); page.lines.AddRange(costs); }
        if (kind == Kind.Food && civ.bands != null)
        {
            var hungry = civ.bands.Where(x => x != null && x.Data != null).ToList();
            if (hungry.Count > 0 || civ.EdibleGoods != null) page.Head("You can also get");
            foreach (Band band in hungry)
                page.Line(NameOf(civ, band) + ", foraging", band.CanForage(out _) ? "+" + band.ForageTotal : "not now", band.CanForage(out _) ? RoyalTone.Good : RoyalTone.Muted, () => Foraging(civ, band));
            if (civ.EdibleGoods is ResourceData goods)
                page.Line("Eating " + goods.resourceName, "+" + civ.GetResourceCount(goods) * goods.foodWhenEaten, RoyalTone.Good, () => Resource(civ, goods), goods.icon);
        }
        return page;
    }

    private static int Store(Civilization civ, Kind kind) => kind switch { Kind.Food => civ.food, Kind.Gold => civ.gold, Kind.Policy => civ.policyPoints, Kind.Faith => civ.faith, _ => 0 };

    private static int PerTurn(Civilization civ, Kind kind) => kind switch
    {
        Kind.Food => civ.cachedFoodPerTurn - civ.cachedFoodConsumption, Kind.Gold => civ.cachedGoldPerTurn, Kind.Science => civ.cachedSciencePerTurn,
        Kind.Culture => civ.cachedCulturePerTurn, Kind.Faith => civ.cachedFaithPerTurn, _ => civ.cachedPolicyPerTurn
    };

    private static float Modifier(Civilization civ, Kind kind) => 1f + kind switch
    {
        Kind.Food => civ.foodModifier, Kind.Gold => civ.goldModifier, Kind.Science => civ.scienceModifier, Kind.Culture => civ.cultureModifier, Kind.Faith => civ.faithModifier,
        _ => civ.CalculateTotalBonuses(civ.researchedTechs, civ.researchedCultures).policyPointsModifier
    };

    private static int Of(BandYieldSet y, Kind kind) => kind switch { Kind.Food => y.food, Kind.Gold => y.gold, Kind.Science => y.science, Kind.Culture => y.culture, Kind.Faith => y.faith, _ => y.policyPoints };

    private static int Of(City city, Kind kind) => kind switch
    {
        Kind.Food => city.GetFoodPerTurn(), Kind.Gold => city.GetGoldPerTurn(), Kind.Science => city.GetSciencePerTurn(), Kind.Culture => city.GetCulturePerTurn(),
        Kind.Faith => city.GetFaithPerTurn(), _ => city.GetPolicyPointPerTurn()
    };

    private static int Of((int food, int gold, int science, int culture, int faith, int policy) y, Kind kind) =>
        kind switch { Kind.Food => y.food, Kind.Gold => y.gold, Kind.Science => y.science, Kind.Culture => y.culture, Kind.Faith => y.faith, _ => y.policy };

    private static TipLine Entry(string text, int amount, Func<TipPage> more = null, Sprite icon = null) =>
        new TipLine { text = text, value = RoyalUi.Signed(amount, "N0"), valueTone = amount >= 0 ? RoyalTone.Good : RoyalTone.Bad, more = more, icon = icon };

    private static List<TipLine> Income(Civilization civ, Kind kind)
    {
        var lines = new List<TipLine>();
        float modifier = Modifier(civ, kind);
        int Scaled(float amount) => Mathf.RoundToInt(amount * modifier);
        if (civ.cities != null)
            foreach (City city in civ.cities)
                if (city != null && Scaled(Of(city, kind)) is int a && a != 0) lines.Add(Entry(city.cityName, a, () => CityPage(civ, city), RoyalUi.Art("City")));
        if (civ.bands != null)
            foreach (Band band in civ.bands)
                if (band != null && band.Data != null && Scaled(Of(band.GetCurrentYields(), kind)) is int a && a != 0) lines.Add(Entry(NameOf(civ, band), a, () => BandPage(civ, band), band.Data.icon));
        if (civ.herds != null)
            foreach (Herd herd in civ.herds)
                if (herd != null)
                {
                    var y = herd.GetAnimalYields();
                    int a = Scaled(Of((y.Food, y.Gold, y.Science, y.Culture, y.Faith, y.Policy), kind));
                    if (a != 0) lines.Add(Entry("Herd", a, null, RoyalUi.Art("Herd")));
                }
        var units = new Dictionary<CombatUnitData, int>();
        if (civ.combatUnits != null)
            foreach (CombatUnit unit in civ.combatUnits)
                if (unit != null && unit.data != null && Of(BreakdownProviderHelpers.ComputeCombatUnitYield(civ, unit), kind) is int a && a != 0)
                    units[unit.data] = (units.TryGetValue(unit.data, out int before) ? before : 0) + a;
        foreach (var pair in units) lines.Add(Entry(pair.Key.unitName, Scaled(pair.Value), () => UnitPage(civ, pair.Key), pair.Key.GetIcon(civ)));
        int workers = 0;
        if (civ.workerUnits != null)
            foreach (WorkerUnit unit in civ.workerUnits)
                if (unit != null && unit.data != null) workers += Of(civ.ComputeWorkerPerTurnYield(unit.data, unit.planetIndex), kind);
        if (workers != 0) lines.Add(Entry("Workers", Scaled(workers)));
        if (kind == Kind.Gold && TradeNetworkManager.Instance != null)
            foreach (var route in TradeNetworkManager.Instance.GetProcessedBreakdown(civ))
                if (route != null && route.yields != null && !route.suspended && route.yields.goldPerTurn != 0) lines.Add(Entry(route.label, route.yields.goldPerTurn, null, RoyalUi.Art("Trade")));
        var flat = civ.CalculateTotalBonuses(civ.researchedTechs, civ.researchedCultures);
        int known = kind switch { Kind.Food => flat.flatFoodBonus, Kind.Gold => flat.flatGoldBonus, Kind.Science => flat.flatScienceBonus, Kind.Culture => flat.flatCultureBonus, Kind.Faith => flat.flatFaithBonus, _ => flat.flatPolicyPointsBonus };
        if (known != 0) lines.Add(Entry("What your people know", known));
        return lines.OrderByDescending(x => x.icon != null).ToList();
    }

    private static List<TipLine> Costs(Civilization civ, Kind kind)
    {
        var lines = new List<TipLine>();
        if (kind == Kind.Food)
        {
            if (civ.cities != null)
                foreach (City city in civ.cities)
                    if (city != null && city.GetFoodConsumptionPerTurn() is int a && a != 0) lines.Add(Entry("People of " + city.cityName, -a, () => CityPage(civ, city), RoyalUi.Art("City")));
            if (civ.bands != null)
                foreach (Band band in civ.bands)
                    if (band != null && band.FoodRequiredPerTurn is int a && a != 0) lines.Add(Entry("People of " + NameOf(civ, band), -a, () => Hunger(civ, band), band.Data != null ? band.Data.icon : null));
        }
        if (kind != Kind.Food && kind != Kind.Gold || civ.combatUnits == null) return lines;
        foreach (var group in civ.combatUnits.Where(x => x != null && x.data != null).GroupBy(x => x.data))
        {
            int each = kind == Kind.Food ? group.Key.foodConsumptionPerTurn : Mathf.Max(0, group.Key.goldMaintenancePerTurn), count = group.Count();
            if (each != 0) lines.Add(Entry(count > 1 ? $"{count} {group.Key.unitName}s" : group.Key.unitName, -each * count, () => UnitPage(civ, group.Key), group.Key.GetIcon(civ)));
        }
        return lines;
    }

    private static string Turns(float turns) => turns < 1f ? "less than a turn" : Mathf.FloorToInt(turns) == 1 ? "1 turn" : $"{Mathf.FloorToInt(turns)} turns";

    // ---------------------------------------------------------------- what is being learned

    private static ResearchUnlockIndex unlocks;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Forget() => unlocks = null;

    private static void Research(TipPage page, string name, ScriptableObject what, float done, float cost, int perTurn, Sprite icon)
    {
        page.Head("Now");
        if (what == null) { page.Say("Nothing chosen. Click the card in the upper left corner to choose.", RoyalTone.Bad); return; }
        float left = Mathf.Max(0f, cost - done);
        page.Line(name, perTurn > 0 ? Turns(Mathf.Ceil(left / perTurn)) : "no progress", perTurn > 0 ? RoyalTone.Gold : RoyalTone.Bad, () => Learned(name, what, done, cost, icon), icon);
    }

    private static TipPage Learned(string name, ScriptableObject what, float done, float cost, Sprite icon)
    {
        var page = new TipPage(name, icon, $"{Mathf.FloorToInt(done)} of {cost:0}");
        unlocks ??= new ResearchUnlockIndex();
        var known = new HashSet<string>();
        page.Head("Unlocks");
        foreach (var entry in unlocks.For(what)) if (known.Add(entry.name)) page.Line(entry.name, null, RoyalTone.Plain, null, entry.icon);
        foreach (var building in Resources.FindObjectsOfTypeAll<BandStructureData>())
            if (building != null && (building.requiredTech == what || building.requiredCulture == what) && known.Add(building.structureName)) page.Line(building.structureName, null, RoyalTone.Plain, () => Building(building), building.icon);
        if (known.Count == 0) page.lines.RemoveAt(page.lines.Count - 1);
        string bonus = what is TechData tech ? ResearchBonusText.Describe(tech) : what is CultureData culture ? ResearchBonusText.Describe(culture) : string.Empty;
        return page.Say(bonus, RoyalTone.Plain);
    }

    // ---------------------------------------------------------------- bands, cities and units

    private static string NameOf(Civilization civ, Band band)
    {
        int number = civ.bands.IndexOf(band) + 1;
        return civ.bands.Count > 1 ? $"Band {number}" : "Your Band";
    }

    private static TipPage BandPage(Civilization civ, Band band)
    {
        if (band == null) return null;
        var page = new TipPage(NameOf(civ, band), band.Data.icon, band.State == BandState.Encamped ? "In camp" : "On the move");
        page.Line("People", $"{band.Population} of {band.MaximumPopulation}", RoyalTone.Plain, () => Growth(civ, band));
        page.Line("Food needed", band.FoodRequiredPerTurn.ToString(), RoyalTone.Plain, () => Hunger(civ, band));
        if (band.Fire != CampfireState.None) page.Line("Fire", band.Fire == CampfireState.Burning ? $"Wood for {band.FireTurnsLeft} more" : band.Fire == CampfireState.Embers ? "embers" : "out", band.Fire == CampfireState.Burning ? RoyalTone.Plain : RoyalTone.Bad);
        if (band.WarmthNeeded > 0) page.Line("Warmth", $"{band.Warmth} of {band.WarmthNeeded}", band.ColdDeficit > 0 ? RoyalTone.Bad : RoyalTone.Good);
        page.Head("Gives every turn");
        BandYieldSet all = band.GetCurrentYields(), own = band.State == BandState.Encamped ? band.Data.encampedYields : band.Data.packedYields;
        page.Line(band.State == BandState.Encamped ? "The camp itself" : "The people themselves", InWords(own));
        foreach (BandStructureData building in band.BuiltStructures)
            if (building != null && InWords(building.yields).Length > 0 && (band.State == BandState.Encamped || building.activeWhilePacked))
                page.Line(building.structureName, InWords(building.yields), RoyalTone.Plain, () => Building(building), building.icon);
        return page.Line("Together", InWords(all), RoyalTone.Gold);
    }

    private static string InWords(BandYieldSet y)
    {
        var parts = new List<string>();
        void Add(int amount, string word) { if (amount != 0) parts.Add($"{amount} {word}"); }
        Add(y.food, "food"); Add(y.production, "work"); Add(y.gold, "gold"); Add(y.science, "science"); Add(y.culture, "culture"); Add(y.faith, "faith"); Add(y.policyPoints, "policy");
        return string.Join(", ", parts);
    }

    private static TipPage Growth(Civilization civ, Band band)
    {
        var page = new TipPage("Growth", ResearchStatIcons.Find("Population"), $"{band.PopulationGrowthProgress} of {band.PopulationGrowthPointsRequired} toward the next person");
        string why = band.PopulationGrowthSuspensionReason;
        if (!string.IsNullOrEmpty(why)) page.Say("Not growing: " + why + ".", RoyalTone.Bad);
        else page.Line("Growth per turn", band.PopulationGrowthRate.ToString("0.#"), RoyalTone.Good);
        page.Line("Food for each new person", band.Data.foodCostPerPopulation.ToString());
        return page.Line("Room for", band.MaximumPopulation.ToString());
    }

    private static TipPage Hunger(Civilization civ, Band band)
    {
        var page = new TipPage("What they eat", ResearchStatIcons.Find("Food"), NameOf(civ, band));
        int camp = Mathf.Max(0, band.Data.baseFoodConsumptionPerTurn), people = Mathf.CeilToInt(band.Population / (float)Mathf.Max(1, band.Data.populationPerFoodUnit));
        page.Line("Every Band", camp.ToString());
        page.Line($"{band.Population} people", people.ToString());
        int more = band.FoodRequiredPerTurn - camp - people;
        if (more != 0) page.Line(more > 0 ? "Cold" : "Saved by the camp", RoyalUi.Signed(more), more > 0 ? RoyalTone.Bad : RoyalTone.Good);
        page.Line("Every turn", band.FoodRequiredPerTurn.ToString(), RoyalTone.Gold);
        return page.Say("Who freezes eats more. A fire and a good shelter save food in winter.");
    }

    private static TipPage Foraging(Civilization civ, Band band)
    {
        var page = new TipPage("Foraging", ResearchStatIcons.Find("Food"), NameOf(civ, band));
        if (!band.CanForage(out string why)) page.Say(why, RoyalTone.Bad);
        page.Line("From the land here", band.ForageFood.ToString());
        if (band.WildFood != null) page.Line(band.WildFood.resourceName, "+" + band.WildFoodAmount, RoyalTone.Good, null, band.WildFood.icon);
        if (band.ForageLandBonus != 0) page.Line("  of it, because of the land", RoyalUi.Signed(band.ForageLandBonus), band.ForageLandBonus > 0 ? RoyalTone.Good : RoyalTone.Bad);
        if (band.ForageWeatherBonus > 0) page.Line("  of it, because of the rain", "+" + band.ForageWeatherBonus, RoyalTone.Good);
        if (band.SeasonalForagePenalty > 0f) page.Line("Lost to the season", $"-{band.SeasonalForagePenalty:P0}", RoyalTone.Bad);
        if (band.ForageClimatePenalty > 0f) page.Line("Lost to the climate", $"-{band.ForageClimatePenalty:P0}", RoyalTone.Bad);
        return page.Line("This tile still feeds you", band.ForagesLeft == 1 ? "once" : $"{band.ForagesLeft} times");
    }

    private static TipPage Building(BandStructureData building)
    {
        var page = new TipPage(building.structureName, building.icon, "Camp building");
        page.Say(building.description);
        string costs = building.DescribeCosts(), gives = InWords(building.yields);
        if (gives.Length > 0) page.Line("Gives", gives, RoyalTone.Good);
        if (costs.Length > 0) page.Line("Costs", costs);
        return building.productionCost > 0 ? page.Line("Work", building.productionCost.ToString()) : page;
    }

    private static TipPage CityPage(Civilization civ, City city)
    {
        if (city == null) return null;
        var page = new TipPage(city.cityName, RoyalUi.Art("City"), city.isCapital ? "Your capital" : null);
        page.Line("Population", city.level.ToString());
        page.Line("Food toward growth", $"{city.foodStorage} of {city.foodGrowthRequirement}");
        page.Line("Loyalty", $"{city.loyalty:0}", city.loyalty < 50f ? RoyalTone.Bad : RoyalTone.Plain);
        page.Head("Gives every turn");
        page.Line("Production", city.GetProductionPerTurn().ToString(), RoyalTone.Plain, null, ResearchStatIcons.Find("Production"));
        foreach (Kind kind in new[] { Kind.Food, Kind.Gold, Kind.Science, Kind.Culture, Kind.Policy, Kind.Faith })
        {
            string name = kind == Kind.Policy ? "Policy points" : kind.ToString();
            page.Sum(name, Of(city, kind), null, ResearchStatIcons.Find(name));
        }
        page.Sum("Eaten by its people", -city.GetFoodConsumptionPerTurn());
        if (city.productionQueue != null && city.productionQueue.Count > 0 && city.productionQueue[0]?.data != null)
            page.Head("Builds").Line(city.productionQueue[0].data.name, $"{Mathf.Max(0, city.productionQueue[0].remainingPts)} left");
        return page;
    }

    private static TipPage UnitPage(Civilization civ, CombatUnitData unit)
    {
        var page = new TipPage(unit.unitName, unit.GetIcon(civ), $"You have {civ.combatUnits.Count(x => x != null && x.data == unit)}");
        page.Say(unit.description);
        page.Line("Health", unit.baseHealth.ToString()).Line("Attack", Mathf.Max(unit.baseMeleeAttack, unit.baseRangedAttack).ToString("0.#")).Line("Defense", unit.baseDefense.ToString("0.#"));
        page.Head("Each costs every turn");
        page.Line("Food", unit.foodConsumptionPerTurn.ToString(), RoyalTone.Plain, null, ResearchStatIcons.Find("Food"));
        return page.Line("Gold", Mathf.Max(0, unit.goldMaintenancePerTurn).ToString(), RoyalTone.Plain, null, ResearchStatIcons.Find("Gold"));
    }

    // ---------------------------------------------------------------- stores

    public static TipPage Stores(Civilization civ, ResourceCategory category, Sprite icon)
    {
        if (civ == null) return null;
        var page = new TipPage(category.ToString(), icon);
        page.Say(category switch
        {
            ResourceCategory.Metals => "Ores and metals for tools, weapons and armor.",
            ResourceCategory.Livestock => "Animals to ride, to eat and to work with.",
            ResourceCategory.Fuel => "What keeps engines and furnaces going.",
            ResourceCategory.Materials => "What buildings, tools and weapons are made of. Gathered, hunted or from your land.",
            ResourceCategory.Luxuries => "Fine things that make your cities happy.",
            _ => "Special goods for your soldiers."
        });
        var here = ResourceCategoryProviderUtility.GetMergedInventory(civ, category).Where(x => x.Value > 0).OrderByDescending(x => x.Value).ToList();
        page.Head("You have");
        foreach (var pair in here) page.Line(pair.Key.resourceName, pair.Value.ToString("N0"), RoyalTone.Gold, () => Resource(civ, pair.Key), pair.Key.icon);
        if (here.Count == 0) page.Line("Nothing yet", null, RoyalTone.Plain, null, null, RoyalTone.Muted);
        var other = ResourceCache.GetAllResourceData().Where(x => x != null && x.category == category && !here.Exists(y => y.Key == x) && IsKnown(civ, x)).OrderBy(x => x.resourceName).ToList();
        if (other.Count == 0) return page;
        page.Head("Not yet");
        foreach (ResourceData resource in other) page.Line(resource.resourceName, null, RoyalTone.Plain, () => Resource(civ, resource), resource.icon, RoyalTone.Muted);
        return page;
    }

    private static bool IsKnown(Civilization civ, ResourceData resource) =>
        (resource.requiredTech == null || civ.researchedTechs.Contains(resource.requiredTech)) &&
        (resource.requiredTechsToReveal == null || resource.requiredTechsToReveal.Length == 0 || resource.requiredTechsToReveal.Any(x => x == null || civ.researchedTechs.Contains(x))) &&
        (resource.requiredCulturesToReveal == null || resource.requiredCulturesToReveal.Length == 0 || resource.requiredCulturesToReveal.Any(x => x == null || civ.researchedCultures.Contains(x)));

    private static TipPage Resource(Civilization civ, ResourceData resource)
    {
        var page = new TipPage(resource.resourceName, resource.icon, resource.category.ToString());
        page.Line("In your stores", civ.GetResourceCount(resource).ToString("N0"), RoyalTone.Gold);
        var land = ResourceManager.Instance != null ? ResourceManager.Instance.GetInventory(civ) : null;
        if (land != null && land.TryGetValue(resource, out int nodes) && nodes > 0) page.Line("On your land", nodes.ToString("N0"), RoyalTone.Good);
        if (resource.foodWhenEaten > 0) page.Line("Can be eaten", $"+{resource.foodWhenEaten} food each", RoyalTone.Good);

        bool Uses(ResourceCost[] costs) => costs != null && costs.Any(x => x != null && x.resource == resource);
        bool UsesOne(SubstituteResourceGroup[] groups) => groups != null && groups.Any(x => x != null && Uses(x.alternatives));
        var uses = new List<TipLine>();
        var data = civ.bands?.FirstOrDefault(x => x != null && x.Data != null)?.Data;
        if (data != null)
        {
            if (data.gatheringWood == resource) uses.Add(new TipLine { text = "The campfire", value = "1 burns for 2 turns", valueTone = RoyalTone.Muted });
            foreach (BandStructureData building in data.allowedStructures)
                if (building != null && (Uses(building.resourceCosts) || UsesOne(building.substituteResourceGroups)))
                    uses.Add(new TipLine { text = building.structureName, icon = building.icon, more = () => Building(building), tone = building.requiredTech == null || civ.researchedTechs.Contains(building.requiredTech) ? RoyalTone.Plain : RoyalTone.Muted });
        }
        foreach (EquipmentData item in ResourceCache.GetAllEquipment())
            if (item != null && item.equipmentAge <= civ.GetCurrentAge() && (Uses(item.requiredResourceCosts) || UsesOne(item.substituteResourceGroups)))
                uses.Add(new TipLine { text = item.equipmentName, icon = item.icon, more = () => Item(item), tone = item.requiredTechs == null || item.requiredTechs.All(x => x == null || civ.researchedTechs.Contains(x)) ? RoyalTone.Plain : RoyalTone.Muted });
        foreach (CombatUnitData unit in ResourceCache.GetAllCombatUnits())
            if (unit != null && Uses(unit.requiredResourceCosts) && unit.IsBuildableFor(civ)) uses.Add(new TipLine { text = unit.unitName, icon = unit.GetIcon(civ), more = () => UnitPage(civ, unit) });
        if (uses.Count > 0) { page.Head("Used for"); page.lines.AddRange(uses); }
        if (resource.goldPerTurn + resource.foodPerTurn + resource.productionPerTurn + resource.sciencePerTurn + resource.culturePerTurn + resource.faithPerTurn > 0)
        {
            page.Head("Every one on your land gives");
            page.Sum("Food", resource.foodPerTurn).Sum("Production", resource.productionPerTurn).Sum("Gold", resource.goldPerTurn).Sum("Science", resource.sciencePerTurn).Sum("Culture", resource.culturePerTurn).Sum("Faith", resource.faithPerTurn);
        }
        return page;
    }

    private static TipPage Item(EquipmentData item)
    {
        var page = new TipPage(item.equipmentName, item.icon, "Equipment");
        foreach (string line in item.GetStatLines()) page.Line(line);
        string costs = ResourceCost.FormatCosts(item.requiredResourceCosts);
        if (costs.Length > 0) page.Line("Costs", costs);
        if (item.substituteResourceGroups != null)
            foreach (SubstituteResourceGroup group in item.substituteResourceGroups)
                if (group != null) page.Say("One of: " + ResourceCost.FormatCosts(group.alternatives, true).Replace(" OR ", " or "), RoyalTone.Plain);
        return page;
    }
}
