using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// How an AI civilization runs itself: what its cities build, which research is worth the most, who governs and by which
/// laws, trade, war and peace. Units are led by <see cref="AIPlanner"/>. Everything here follows the rules the player follows.
/// </summary>
public static class AIStatecraft
{
    // ---- the state of the realm ----

    private struct Needs
    {
        public int cities, soldiers, wantedSoldiers, workers, wars;
        public bool hungry, poor, atWar;
        public float military, economic, scientific, cultural, religious;
    }

    private static Needs Look(Civilization civ)
    {
        var needs = new Needs { cities = civ.cities?.Count(c => c != null) ?? 0, workers = civ.workerUnits?.Count(w => w != null) ?? 0 };
        if (civ.combatUnits != null)
            needs.soldiers = civ.combatUnits.Count(u => u != null && u.data != null && u.currentHealth > 0 && !(u.data is ReligionUnitData));
        if (civ.relations != null) needs.wars = civ.relations.Count(r => r.Key != null && r.Value == DiplomaticState.War && !IsTribe(r.Key));
        needs.atWar = needs.wars > 0;
        needs.hungry = civ.food < 20 || civ.GetNetFoodPerTurn() < 0;
        needs.poor = civ.gold < 30 || civ.cachedGoldPerTurn < 0;
        var leader = civ.leader;
        needs.military = Focus(leader, FocusArea.Military, LeaderAgenda.Militaristic);
        needs.economic = Focus(leader, FocusArea.Economic, LeaderAgenda.Economic);
        needs.scientific = Focus(leader, FocusArea.Scientific, LeaderAgenda.Scientific);
        needs.cultural = Focus(leader, FocusArea.Cultural, LeaderAgenda.Cultural);
        needs.religious = Focus(leader, FocusArea.Religious, LeaderAgenda.Religious);
        // Two guards for the first city, and more hands for a warlike ruler or in times of war.
        needs.wantedSoldiers = Mathf.CeilToInt(1f + needs.cities * (0.8f + 0.6f * needs.military) * (needs.atWar ? 1.8f : 1f));
        return needs;
    }

    // Tribes are at war with everyone from the beginning. That is no war to plan for, or to end by treaty.
    private static bool IsTribe(Civilization civ) => civ.civData != null && civ.civData.isTribe;

    private static float Focus(LeaderData leader, FocusArea area, LeaderAgenda agenda)
    {
        if (leader == null) return 1f;
        float focus = Mathf.Clamp(leader.GetFocusPriority(area), 0.4f, 2.5f);
        return focus * (leader.primaryAgenda == agenda ? 1.4f : leader.secondaryAgenda == agenda ? 1.2f : 1f);
    }

    // ---- what the cities build ----

    /// <summary>Gives every idle city something useful to do, and spends spare gold where it helps at once.</summary>
    public static void ChooseProduction(Civilization civ, AIPlanner planner)
    {
        if (civ?.cities == null) return;
        foreach (var city in civ.cities.ToArray())
        {
            if (city == null || city.owner != civ || city.productionQueue == null || city.productionQueue.Count > 0) continue;
            var needs = Look(civ);
            foreach (var other in civ.cities)
                if (other != null && other != city)
                    foreach (var entry in other.productionQueue)
                    {
                        if (entry?.data is CombatUnitData) needs.soldiers++;
                        else if (entry?.data is WorkerUnitData) needs.workers++;
                    }
            bool bought = false;
            foreach (var choice in Choices(civ, city, needs, planner).OrderByDescending(c => c.score).Take(12))
            {
                if (choice.score <= 0f) break;
                if (!bought && MayBuy(civ, choice.item, needs) && city.BuyProduction(choice.item)) { bought = true; continue; }
                bool queued = choice.item is DistrictData district ? city.AddDistrictToQueue(district, choice.tile) : city.QueueProduction(choice.item);
                if (queued) break;
            }
        }
    }

    private struct Choice
    {
        public ScriptableObject item;
        public float score;
        public int tile;
    }

    private static List<Choice> Choices(Civilization civ, City city, Needs needs, AIPlanner planner)
    {
        var choices = new List<Choice>();
        float work = Mathf.Max(1f, city.GetProductionPerTurn());
        void Consider(ScriptableObject item, float worth, float cost, int tile = -1)
        {
            if (item == null || worth <= 0f) return;
            // Something that is ready soon beats something slightly better that takes forever.
            choices.Add(new Choice { item = item, tile = tile, score = worth * 12f / (6f + cost / work) * Random.Range(0.93f, 1.07f) });
        }

        // Soldiers: first of all where the enemy is near and nobody stands guard.
        var tiles = TileSystem.GetForPlanet(city.planetIndex) ?? TileSystem.Instance;
        float danger = planner?.Context?.GetDangerMap(city.planetIndex)?.GetDanger(city.centerTileIndex) ?? 0f;
        int guards = 0;
        if (civ.combatUnits != null && tiles != null)
            foreach (var unit in civ.combatUnits)
                if (unit != null && unit.planetIndex == city.planetIndex && unit.currentTileIndex >= 0 &&
                    tiles.GetTileDistance(unit.currentTileIndex, city.centerTileIndex) is >= 0 and <= 2) guards++;
        float call = (needs.wantedSoldiers - needs.soldiers) * 7f * needs.military + (guards == 0 ? 14f : 0f) + (danger > 0f ? guards == 0 ? 45f : 14f : 0f);
        if (needs.hungry && danger <= 0f) call *= 0.4f;
        if (call > 0f)
            foreach (var unit in city.GetAvailableCombatUnitsForProduction())
            {
                if (unit == null || unit is ReligionUnitData || unit.unitType == CombatCategory.Animal) continue;
                float fit = CombatUnitData.IsSpaceCategory(unit.unitType) || CombatUnitData.IsNavalCategory(unit.unitType) ? 0.35f
                    : CombatUnitData.IsAirCategory(unit.unitType) ? 0.6f : 1f;
                float power = Mathf.Sqrt(Mathf.Max(1f, unit.baseAttack + unit.baseDefense * 0.8f) * Mathf.Max(1f, unit.baseHealth));
                Consider(unit, call * fit * Mathf.Clamp(power / 18f, 0.5f, 3f), unit.productionCost);
            }

        // Hands that improve the land.
        int wantedWorkers = Mathf.Max(1, Mathf.CeilToInt(needs.cities * 0.9f));
        bool mayFound = civ.CanFoundMoreCities() && planner?.Context != null && planner.Context.GetCitySites(city.planetIndex) is { Count: > 0 };
        int settlers = civ.workerUnits?.Count(w => w != null && w.data != null && w.data.canFoundCity) ?? 0;
        foreach (var worker in ResourceCache.GetAvailableWorkerUnits(civ))
        {
            if (worker == null || !city.CanTrainWorkerInThisCity(worker)) continue;
            float worth = 0f;
            if (worker.canFoundCity && mayFound && settlers == 0 && danger <= 0f) worth = needs.hungry ? 16f : 34f;
            else if (worker.baseWorkPoints > 0 && needs.workers < wantedWorkers) worth = needs.workers == 0 ? 32f : 17f;
            Consider(worker, worth, worker.productionCost);
        }

        // Buildings by what they give to this city and this ruler.
        foreach (var building in city.GetAvailableBuildingsForProduction())
            Consider(building, WorthOf(building, civ, city, needs, danger), building.productionCost);

        var districts = ResourceCache.GetAllDistricts();
        if (districts != null)
            foreach (var district in districts)
            {
                if (district == null || (district.requiredTech != null && !civ.researchedTechs.Contains(district.requiredTech)) ||
                    city.builtDistricts.Exists(d => d.data == district)) continue;
                float worth = Yields(needs, city, district.baseFood, district.baseProduction, district.baseGold, district.baseScience, district.baseCulture, district.baseFaith, 0) +
                    (district.isHolySite && !civ.hasFoundedReligion ? 10f * needs.religious : 0f);
                if (worth <= 0f) continue;
                foreach (int tile in city.GetTerritoryTiles(city.TerritoryRadius))
                    if (city.IsValidDistrictTile(tile, district)) { Consider(district, worth, district.productionCost, tile); break; }
            }

        // Better arms when there are hands to carry them.
        if (needs.soldiers > 0)
        {
            EquipmentData best = null;
            float gain = 0f;
            foreach (var item in ResourceCache.GetAllEquipment() ?? System.Array.Empty<EquipmentData>())
            {
                if (item == null || civ.HasEquipment(item) || !city.CanProduceEquipment(item)) continue;
                float improvement = 0f;
                foreach (var unit in civ.combatUnits)
                {
                    if (unit?.data?.allowedEquipment == null || !unit.data.allowedEquipment.Contains(item)) continue;
                    improvement = Mathf.Max(improvement, AIPlanner.ScoreEquipment(item) - AIPlanner.ScoreEquipment(unit.GetEquippedItemFor(item)));
                }
                if (improvement > gain) { gain = improvement; best = item; }
            }
            if (best != null) Consider(best, Mathf.Min(22f, gain * (needs.atWar ? 3f : 1.6f) * needs.military), best.productionCost);
        }
        return choices;
    }

    private static float Yields(Needs needs, City city, float food, float production, float gold, float science, float culture, float faith, float policy)
    {
        bool cityHungry = city != null && city.GetFoodPerTurn() <= city.GetFoodConsumptionPerTurn();
        return food * (cityHungry ? 5f : needs.hungry ? 4f : 2.6f) + production * 3f + gold * (needs.poor ? 3f : 1.5f) * needs.economic +
            science * 2.6f * needs.scientific + culture * 2.4f * needs.cultural + faith * 1.4f * needs.religious + policy * 3f;
    }

    private static float WorthOf(BuildingData b, Civilization civ, City city, Needs needs, float danger)
    {
        float worth = 2f + Yields(needs, city, b.foodPerTurn, b.productionPerTurn, b.goldPerTurn, b.sciencePerTurn, b.culturePerTurn, b.faithPerTurn, b.policyPointsPerTurn);
        // Shares of what the city, or the whole realm, makes already.
        worth += Yields(needs, city, b.cityFoodModifier * city.GetFoodPerTurn(), b.cityProductionModifier * city.GetProductionPerTurn(), b.cityGoldModifier * city.GetGoldPerTurn(),
            b.cityScienceModifier * city.GetSciencePerTurn(), b.cityCultureModifier * city.GetCulturePerTurn(), b.cityFaithModifier * city.GetFaithPerTurn(), 0f);
        worth += Yields(needs, null, b.empireFoodModifier * civ.cachedFoodPerTurn, b.empireProductionModifier * city.GetProductionPerTurn() * needs.cities, b.empireGoldModifier * Mathf.Max(0, civ.cachedGoldPerTurn),
            b.empireScienceModifier * civ.cachedSciencePerTurn, b.empireCultureModifier * civ.cachedCulturePerTurn, b.empireFaithModifier * civ.cachedFaithPerTurn, 0f);
        if (b.happinessBonus > 0f || b.IsHappinessBuilding) worth += 4f + Mathf.Clamp(70 - city.moraleRating, 0, 70) * 0.35f;
        if (b.orderBonus > 0f || b.IsOrderBuilding) worth += 3f + Mathf.Clamp(70 - city.orderRating, 0, 70) * 0.35f;
        if (b.isHealthBuilding) worth += city.activeDiseases.Count > 0 ? 14f : 4f;
        if (b.isDefenseBuilding || b.grantsCityFortifications || b.isPerimeterWall)
            worth += (danger > 0f ? 22f : needs.atWar ? 10f : 4f) * needs.military;
        if (b.providesHarbor) worth += 7f;
        if (b.tradeNodeCapability != null && civ.tradeEnabled) worth += 1.5f * needs.economic;
        if (b.IsEquipmentProducer) worth += 5f * needs.military;
        if (b.unitProductionModifiers != null && b.unitProductionModifiers.Length > 0 || b.unitBonuses != null && b.unitBonuses.Length > 0) worth += 4f * needs.military;
        if (b.resourceProductionPerTurn != null) worth += 3f * b.resourceProductionPerTurn.Length;
        if (b.IsWonder) worth += 8f * needs.cultural * (civ.leader != null && (civ.leader.primaryAgenda == LeaderAgenda.Wonder || civ.leader.secondaryAgenda == LeaderAgenda.Wonder) ? 2.5f : 1f);
        // Upkeep that cannot be paid would only close it again.
        if (b.resourceUpkeepPerTurn != null)
            foreach (var upkeep in b.resourceUpkeepPerTurn)
                if (upkeep?.resource != null && civ.GetResourceCount(upkeep.resource) < upkeep.amount * 5) worth *= 0.35f;
        return worth;
    }

    // Gold on hand is worth nothing to a town that falls today, and little to a rich one.
    private static bool MayBuy(Civilization civ, ScriptableObject item, Needs needs)
    {
        int price = item is CombatUnitData unit ? unit.goldCost : item is WorkerUnitData worker ? worker.goldCost : item is BuildingData building ? building.goldCost : 0;
        if (price <= 0 || civ.cachedGoldPerTurn < 0) return false;
        bool urgent = item is CombatUnitData && needs.atWar && needs.soldiers < needs.wantedSoldiers;
        return civ.gold >= price + (urgent ? 25 : 60 + price * 2);
    }

    // ---- what is worth knowing ----

    private struct Gain
    {
        public float war, food, economy, science, culture, faith, rule;
        public float Sum(Needs n) => Mathf.Min(war, 14f) * n.military * (n.atWar ? 1.5f : 1f) + Mathf.Min(food, 14f) * (n.hungry ? 1.6f : 1f) + Mathf.Min(economy, 14f) * n.economic +
            Mathf.Min(science, 12f) * n.scientific + Mathf.Min(culture, 12f) * n.cultural + Mathf.Min(faith, 8f) * n.religious + Mathf.Min(rule, 10f);
    }

    private static Dictionary<ScriptableObject, Gain> gains;
    private static Dictionary<ScriptableObject, List<ScriptableObject>> leadsTo;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Forget()
    {
        gains = null;
        leadsTo = null;
        ways.Clear();
        forPlayer.Clear();
        askedPlayer.Clear();
    }

    private static void Learn()
    {
        gains = new Dictionary<ScriptableObject, Gain>();
        leadsTo = new Dictionary<ScriptableObject, List<ScriptableObject>>();
        void Give(IEnumerable<ScriptableObject> needed, System.Func<Gain, Gain> add)
        {
            if (needed == null) return;
            foreach (var research in needed)
                if (research != null) gains[research] = add(gains.TryGetValue(research, out var known) ? known : default);
        }
        void Both(TechData[] techs, CultureData[] cultures, System.Func<Gain, Gain> add) { Give(techs, add); Give(cultures, add); }

        foreach (var u in ResourceCache.GetAllCombatUnits() ?? new CombatUnitData[0])
            if (u != null) Both(u.requiredTechs, u.requiredCultures, g => { g.war += 2f + Mathf.Min(5f, (u.baseAttack + u.baseDefense) * 0.12f); return g; });
        foreach (var w in ResourceCache.GetAllWorkerUnits() ?? new WorkerUnitData[0])
            if (w != null) Both(w.requiredTechs, w.requiredCultures, g => { g.economy += 4f; return g; });
        foreach (var b in ResourceCache.GetAllBuildings() ?? new BuildingData[0])
            if (b != null) Both(b.requiredTechs, b.requiredCultures, g =>
            {
                g.food += b.foodPerTurn * 1.2f + b.cityFoodModifier * 12f + (b.isHealthBuilding ? 2f : 0f);
                g.economy += 1.5f + b.productionPerTurn * 1.3f + b.goldPerTurn * 0.7f + (b.cityProductionModifier + b.cityGoldModifier) * 12f;
                g.science += b.sciencePerTurn * 1.3f + b.cityScienceModifier * 14f;
                g.culture += b.culturePerTurn * 1.2f + b.cityCultureModifier * 14f + (b.IsWonder ? 2f : 0f);
                g.faith += b.faithPerTurn;
                g.war += b.isDefenseBuilding || b.isPerimeterWall ? 2f : 0f;
                return g;
            });
        foreach (var i in ResourceCache.GetAllImprovements() ?? new ImprovementData[0])
            if (i != null && !i.retiredFromConstruction) Both(i.requiredTechs, i.requiredCultures, g =>
            {
                g.food += i.foodPerTurn * 1.8f;
                g.economy += 1.5f + i.productionPerTurn * 1.8f + i.goldPerTurn;
                g.science += i.sciencePerTurn * 1.5f;
                g.culture += i.culturePerTurn * 1.5f;
                g.faith += i.faithPerTurn;
                return g;
            });
        foreach (var e in ResourceCache.GetAllEquipment() ?? new EquipmentData[0])
            if (e != null) Both(e.requiredTechs, e.requiredCultures, g => { g.war += 1.2f; return g; });
        foreach (var v in ResourceCache.GetAllGovernmentData() ?? new GovernmentData[0])
            if (v != null) Both(v.requiredTechs, v.requiredCultures, g => { g.rule += 5f; return g; });
        foreach (var p in ResourceCache.GetAllPolicyData() ?? new PolicyData[0])
            if (p != null) Both(p.requiredTechs, p.requiredCultures, g => { g.rule += 1.5f; return g; });
        foreach (var r in ResourceCache.GetAllResourceData() ?? new ResourceData[0])
            if (r != null) Both(r.requiredTechsToReveal, r.requiredCulturesToReveal, g => { g.economy += 1.5f; return g; });

        void Leads(ScriptableObject from, ScriptableObject to)
        {
            if (from == null) return;
            if (!leadsTo.TryGetValue(from, out var list)) leadsTo[from] = list = new List<ScriptableObject>();
            list.Add(to);
        }
        foreach (var tech in ResourceCache.GetAllTechData() ?? new TechData[0])
        {
            if (tech == null) continue;
            foreach (var from in tech.requiredTechnologies ?? new TechData[0]) Leads(from, tech);
            foreach (var from in tech.requiredCultures ?? new CultureData[0]) Leads(from, tech);
        }
        foreach (var culture in ResourceCache.GetAllCultureData() ?? new CultureData[0])
        {
            if (culture == null) continue;
            foreach (var from in culture.requiredTechnologies ?? new TechData[0]) Leads(from, culture);
            foreach (var from in culture.requiredCultures ?? new CultureData[0]) Leads(from, culture);
        }
    }

    /// <summary>
    /// Worth of a technology or culture: its own effects, what it lets the people build, a part of the best thing it leads
    /// to, and how long it takes.
    /// </summary>
    public static float ScoreResearch(Civilization civ, ScriptableObject research, float ownEffects, int cost, int perTurn)
    {
        if (gains == null) Learn();
        var needs = Look(civ);
        // Wanderers without a town want to learn how to found one before anything else; a full realm wants room for one more.
        if (!civ.CanFoundMoreCities() && WayToNextCity(civ).Contains(research)) ownEffects += needs.cities == 0 ? 32f : 9f;
        float worth = ownEffects + (gains.TryGetValue(research, out var gain) ? gain.Sum(needs) : 0f);
        if (leadsTo.TryGetValue(research, out var next))
        {
            float best = 0f;
            foreach (var later in next)
                if (gains.TryGetValue(later, out var more)) best = Mathf.Max(best, more.Sum(needs));
            worth += best * 0.35f + Mathf.Min(4, next.Count);
        }
        float turns = cost / (float)Mathf.Max(1, perTurn);
        return worth * Mathf.Pow(12f / (12f + turns), 0.8f);
    }

    private static readonly Dictionary<Civilization, (int known, HashSet<ScriptableObject> steps)> ways = new Dictionary<Civilization, (int, HashSet<ScriptableObject>)>();

    // Everything still to be learned for the technology or culture that allows one more city and can be reached the soonest.
    private static HashSet<ScriptableObject> WayToNextCity(Civilization civ)
    {
        int known = (civ.researchedTechs?.Count ?? 0) * 1000 + (civ.researchedCultures?.Count ?? 0);
        if (ways.TryGetValue(civ, out var way) && way.known == known) return way.steps;
        var best = new HashSet<ScriptableObject>();
        int least = int.MaxValue;

        void Collect(ScriptableObject research, HashSet<ScriptableObject> steps, ref int cost)
        {
            if (research == null || cost >= least) return;
            var tech = research as TechData;
            var culture = research as CultureData;
            if (tech != null ? civ.researchedTechs?.Contains(tech) == true : civ.researchedCultures?.Contains(culture) == true) return;
            if (!steps.Add(research)) return;
            cost += Mathf.Max(1, tech != null ? tech.scienceCost : culture.cultureCost);
            foreach (var from in (tech != null ? tech.requiredTechnologies : culture.requiredTechnologies) ?? System.Array.Empty<TechData>()) Collect(from, steps, ref cost);
            foreach (var from in (tech != null ? tech.requiredCultures : culture.requiredCultures) ?? System.Array.Empty<CultureData>()) Collect(from, steps, ref cost);
        }

        void Try(ScriptableObject goal, int gain, bool done)
        {
            if (gain <= 0 || done) return;
            var steps = new HashSet<ScriptableObject>();
            int cost = 0;
            Collect(goal, steps, ref cost);
            if (cost >= least) return;
            least = cost;
            best = steps;
        }

        foreach (var tech in ResourceCache.GetAllTechData() ?? System.Array.Empty<TechData>())
            if (tech != null) Try(tech, tech.cityCapIncrease, civ.researchedTechs?.Contains(tech) == true);
        foreach (var culture in ResourceCache.GetAllCultureData() ?? System.Array.Empty<CultureData>())
            if (culture != null) Try(culture, culture.cityCapIncrease, civ.researchedCultures?.Contains(culture) == true);
        ways[civ] = (known, best);
        return best;
    }

    // ---- government, laws and governors ----

    public static void Govern(Civilization civ)
    {
        if (civ == null) return;
        var needs = Look(civ);
        AppointGovernors(civ, needs);
        var manager = PolicyManager.Instance;
        if (manager == null) return;

        // Another form of government only for a clear gain, or a realm would never come to rest.
        GovernmentData best = null;
        float bestScore = civ.currentGovernment != null ? ScoreGovernment(civ.currentGovernment, civ, needs) + 6f : -1000f;
        foreach (var government in manager.GetAvailableGovernments(civ))
        {
            float score = ScoreGovernment(government, civ, needs);
            if (score > bestScore) { bestScore = score; best = government; }
        }
        if (best != null && manager.ChangeGovernment(civ, best)) return;

        PolicyData law = null, instead = null;
        float gain = 2f;
        foreach (var policy in manager.GetAvailablePolicies(civ))
        {
            var evaluation = manager.EvaluatePolicy(civ, policy);
            float score = ScorePolicy(policy, civ, needs);
            foreach (var old in evaluation.supersededActivePolicies ?? new List<PolicyData>()) score -= ScorePolicy(old, civ, needs);
            PolicyData replaced = null;
            if (!evaluation.canAdopt)
            {
                if (!evaluation.requiresReplacementSelection || evaluation.replacementChoices == null || evaluation.replacementChoices.Count == 0) continue;
                replaced = evaluation.replacementChoices.OrderBy(p => ScorePolicy(p, civ, needs)).First();
                score -= ScorePolicy(replaced, civ, needs) + 3f;
            }
            score -= policy.policyPointCost * 0.03f;
            if (score > gain) { gain = score; law = policy; instead = replaced; }
        }
        if (law != null) manager.AdoptPolicy(civ, law, instead);
    }

    private static float ScoreRule(Needs n, float attack, float defense, float movement, float food, float production, float gold, float science, float culture, float faith) =>
        ((attack + defense * 0.8f + movement * 0.3f) * 30f * (n.atWar ? 1.6f : 0.8f)) * n.military + food * (n.hungry ? 70f : 40f) + production * 55f + gold * (n.poor ? 60f : 35f) * n.economic +
        science * 50f * n.scientific + culture * 45f * n.cultural + faith * 25f * n.religious;

    private static float ScoreGovernment(GovernmentData g, Civilization civ, Needs n)
    {
        float score = ScoreRule(n, g.attackBonus + (g.meleeAttackBonus + g.rangedAttackBonus) * 0.5f, g.defenseBonus, g.movementBonus, g.foodModifier, g.productionModifier, g.goldModifier, g.scienceModifier, g.cultureModifier, g.faithModifier);
        score += g.cityCapModifier * 5f + g.publicOpinionModifier * 8f;
        if (g.institutions != null)
            score += (g.institutions.policyPointGenerationModifier + g.institutions.administrativeEfficiencyModifier + g.institutions.laborProductivityModifier) * 25f +
                g.institutions.tradeRouteCapacityBonus * 2f - (g.institutions.corruptionModifier + g.institutions.unrestModifier + g.institutions.warWearinessModifier) * 15f;
        // A form of rule of a later age brings what cannot be read from its numbers.
        int age = 0;
        foreach (var tech in g.requiredTechs ?? new TechData[0]) if (tech != null) age = Mathf.Max(age, (int)tech.techAge);
        return score + age * 2.2f - g.policyPointCost * 0.02f;
    }

    private static float ScorePolicy(PolicyData p, Civilization civ, Needs n)
    {
        float score = ScoreRule(n, p.attackBonus + (p.meleeAttackBonus + p.rangedAttackBonus) * 0.5f, p.defenseBonus, p.movementBonus, p.foodModifier, p.productionModifier, p.goldModifier, p.scienceModifier, p.cultureModifier, p.faithModifier);
        score += p.populationGrowthModifier * 30f + (p.administrativeEfficiencyModifier + p.policyPointGenerationModifier + p.laborProductivityModifier) * 25f + p.publicOpinionModifier * 8f +
            (p.domesticTradeModifier + p.foreignTradeModifier) * 14f * n.economic + p.tradeRouteCapacityBonus * 2f + p.additionalGovernorSlots * 3f + p.reinforcementSpeedModifier * 8f * n.military -
            (p.corruptionModifier + p.unrestModifier + p.unemploymentUnhappinessModifier + p.militaryUpkeepModifier) * 15f - p.warWearinessModifier * (n.atWar ? 20f : 6f);
        int extras = (p.tileYieldBonuses?.Length ?? 0) + (p.buildingBonuses?.Length ?? 0) + (p.unitYieldBonuses?.Length ?? 0) + (p.workerBonuses?.Length ?? 0) + (p.cityBonuses?.Length ?? 0) + (p.herdYieldBonuses?.Length ?? 0);
        return score + extras * 2.5f + (p.unitBonuses?.Length ?? 0) * 2f * n.military;
    }

    private static void AppointGovernors(Civilization civ, Needs needs)
    {
        if (!civ.governorsEnabled || civ.governors == null) return;
        while (civ.governors.Count < civ.governorCount && civ.governorCandidates != null && civ.governorCandidates.Count > 0)
        {
            var candidate = civ.governorCandidates.Where(c => c != null)
                .OrderByDescending(c => c.StartingOpinion * 0.05f + (c.specialization switch
                {
                    Governor.Specialization.Military => needs.military * (needs.atWar ? 1.4f : 0.8f),
                    Governor.Specialization.Scientific => needs.scientific * 1.1f,
                    Governor.Specialization.Cultural => needs.cultural,
                    Governor.Specialization.Religious => needs.religious * 0.8f,
                    Governor.Specialization.Industrial => needs.economic * 1.15f,
                    _ => needs.economic,
                })).FirstOrDefault();
            if (candidate == null || !civ.TryAppointGovernorCandidate(candidate.candidateId, out _, out _)) break;
        }
        // The largest cities first. Later ones go to whoever looks after the fewest.
        foreach (var city in civ.cities.Where(c => c != null && c.governor == null).OrderByDescending(c => c.level).ToList())
        {
            var governor = civ.governors.Where(g => g != null && !g.IsInRebellion).OrderBy(g => g.Cities.Count).FirstOrDefault();
            if (governor == null || governor.Cities.Count >= 3) break;
            civ.AssignGovernorToCity(governor, city);
        }
    }

    // ---- trade ----

    public static void Trade(Civilization civ, int round)
    {
        if (civ?.cities == null || (round + Mathf.Abs(civ.GetRuntimeId())) % 4 != 0) return; // looking for partners is slow
        foreach (var city in civ.cities.Where(c => c != null).OrderByDescending(c => c.level).Take(4))
        {
            if (!city.CanInitiateTradeRoute()) continue;
            var partner = city.GetCitiesInTradeRange().Where(c => c != null && !city.HasTradeRouteWith(c) &&
                    (c.owner == civ || DiplomacyManager.Instance == null || DiplomacyManager.Instance.GetRelationship(civ, c.owner) != DiplomaticState.War))
                .OrderByDescending(c => c.level + (c.owner != civ ? 3 : 0)).FirstOrDefault();
            if (partner != null && city.EstablishTradeRoute(partner)) return;
        }
    }

    // ---- war and peace ----

    /// <summary>Starts a war that promises something, and ends one that costs more than it brings.</summary>
    public static void ManageWars(Civilization civ, int round)
    {
        var diplomacy = DiplomacyManager.Instance;
        var all = CivilizationManager.Instance?.GetAllCivs();
        if (diplomacy == null || all == null || civ == null || IsTribe(civ)) return;
        var needs = Look(civ);
        float mine = CivilizationManager.Instance.ComputeMilitaryStrength(civ);

        foreach (var enemy in all.ToArray())
        {
            if (enemy == null || enemy == civ || IsTribe(enemy) || diplomacy.GetRelationship(civ, enemy) != DiplomaticState.War) continue;
            float ratio = (mine + 1f) / (CivilizationManager.Instance.ComputeMilitaryStrength(enemy) + 1f);
            bool young = diplomacy.GetDiplomaticMemory(civ).HasRecentEvent(enemy, DiplomaticEventType.DeclaredWar, 8);
            float wish = civ.warWeariness * 1.4f + (ratio < 0.6f ? 0.5f : ratio < 0.9f ? 0.2f : 0f) + (needs.hungry ? 0.15f : 0f) + (needs.soldiers == 0 ? 0.4f : 0f) + (needs.wars > 1 ? 0.2f : 0f)
                - (civ.leader != null && civ.leader.isWarmonger ? 0.2f : 0f) - (young && ratio > 0.5f ? 0.6f : 0f);
            if (wish > 0.45f && Random.value < 0.5f) diplomacy.ProposeDeal(civ, enemy, DealType.Peace);
        }

        if (round < 15 || needs.cities == 0 || needs.wars > (needs.military > 1.6f ? 1 : 0) || needs.hungry || needs.soldiers < 3) return;
        if (CrisisManager.Instance != null && CrisisManager.Instance.IsWinterCrisisLooming) return;
        Civilization target = null;
        float best = needs.military > 1.6f ? 9f : 16f;
        foreach (var other in all)
        {
            if (other == null || other == civ) continue;
            var relation = diplomacy.GetRelationship(civ, other);
            if (relation == DiplomaticState.War || relation == DiplomaticState.Alliance || relation == DiplomaticState.Vassal || relation == DiplomaticState.Protected) continue;
            var memory = diplomacy.GetDiplomaticMemory(civ);
            if (memory.HasRecentEvent(other, DiplomaticEventType.HonoredTreaty, 15) || memory.HasRecentEvent(other, DiplomaticEventType.DeclaredWar, 25)) continue;
            if (SubjectManager.Instance != null && !SubjectManager.Instance.CanDeclareWar(civ, other)) continue;
            if (!WithinReach(civ, other, 22)) continue;
            float ratio = (mine + 1f) / (CivilizationManager.Instance.ComputeMilitaryStrength(other) + 1f);
            if (ratio < 1.25f) continue;
            float score = AIScorer.ScoreWarDecision(civ, other);
            if (diplomacy.GetEffectiveTrustLevel(civ, other) >= 7) score -= 15f;
            if (score > best) { best = score; target = other; }
        }
        if (target == null || Random.value > 0.4f) return;
        var vote = CouncilVoteService.EvaluateAndRecord(civ, new CouncilProposalContext
        {
            domains = VetoDomain.WarDeclaration, targetCivilization = target, description = $"Declare war on {NameOf(target)}",
        });
        if (!vote.passed) return;
        diplomacy.SetState(civ, target, DiplomaticState.War);
        if (target.isPlayerControlled && UIManager.Instance != null) UIManager.Instance.ShowNotification($"{NameOf(civ)} has declared war on you!");
        if (Debug.isDebugBuild) Debug.Log($"[AIStatecraft] {NameOf(civ)} declares war on {NameOf(target)} (score {best:F1}).");
    }

    private static bool WithinReach(Civilization civ, Civilization other, int steps)
    {
        if (civ.cities == null || other.cities == null) return false;
        foreach (var from in civ.cities)
            foreach (var to in other.cities)
                if (from != null && to != null && from.planetIndex == to.planetIndex)
                {
                    int distance = (TileSystem.GetForPlanet(from.planetIndex) ?? TileSystem.Instance)?.GetTileDistance(from.centerTileIndex, to.centerTileIndex) ?? -1;
                    if (distance >= 0 && distance <= steps) return true;
                }
        return false;
    }

    private static string NameOf(Civilization civ) => civ?.civData != null ? civ.civData.civName : "Another people";

    // ---- offers to the player, shown when his turn begins ----

    private static readonly List<DiplomaticOffer> forPlayer = new List<DiplomaticOffer>();
    private static readonly Dictionary<Civilization, int> askedPlayer = new Dictionary<Civilization, int>();

    internal static void OfferToPlayer(Civilization from, Civilization player, DealType deal)
    {
        DealItemType item;
        if (deal == DealType.Peace) item = DealItemType.MakePeace;
        else if (deal == DealType.Alliance) item = DealItemType.Alliance;
        else return;
        int round = TurnManager.Instance != null ? TurnManager.Instance.round : 0;
        if (askedPlayer.TryGetValue(from, out int last) && round - last < 8) return; // no is an answer
        askedPlayer[from] = round;
        var offer = new DiplomaticOffer { proposer = from, recipient = player };
        offer.proposerItems.Add(new DealItem { itemType = item });
        forPlayer.Add(offer);
    }

    internal static void ShowOffers(Civilization player)
    {
        if (forPlayer.Count == 0 || DiplomacyManager.Instance == null) return;
        forPlayer.RemoveAll(o => o.proposer == null || o.recipient != player || !DiplomacyManager.Instance.TryValidateComplexDeal(o, out _));
        if (forPlayer.Count == 0) return;
        var screen = Object.FindAnyObjectByType<DiplomacyUI>(FindObjectsInactive.Include);
        if (screen == null || screen.RequiresProposalResponse) return;
        var offer = forPlayer[0];
        screen.ShowIncomingProposal(player, offer);
        if (screen.RequiresProposalResponse) forPlayer.RemoveAt(0); // otherwise again next turn
    }
}
