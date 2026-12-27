using UnityEngine;

/// <summary>
/// The one place that turns a killed animal into food and resources, so battles, campaign kills and
/// traps all apply the same technology, legacy, Hunter and Band structure bonuses.
/// </summary>
public static class HuntingRewards
{
    private const int TrapSupportRange = 8;

    public static bool IsAnimal(CombatUnitData data) => data != null && data.unitType == CombatCategory.Animal;

    /// <param name="hunterBonusPct">Best <see cref="CombatUnitData.huntingFoodBonusPct"/> among the units that made the kill.</param>
    public static int GetFood(Civilization civ, CombatUnitData prey, int planetIndex, int tileIndex,
        float hunterBonusPct = 0f, bool trapped = false)
    {
        if (civ == null || !IsAnimal(prey)) return 0;
        int food = Mathf.Max(0, prey.foodOnKill);
        if (food == 0) return 0;
        if (civ.bands != null)
        {
            int trapSupport = 0;
            var tiles = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
            foreach (var band in civ.bands)
            {
                if (band == null || band.PlanetIndex != planetIndex) continue;
                if (band.CurrentTileIndex == tileIndex) food += band.HuntingYieldBonus;
                if (!trapped || band.TrappingYieldBonus <= trapSupport || tiles == null) continue;
                int distance = tiles.GetTileDistance(band.CurrentTileIndex, tileIndex);
                if (distance >= 0 && distance <= TrapSupportRange) trapSupport = band.TrappingYieldBonus;
            }
            food += trapSupport;
        }
        if (trapped && civ.researchedTechs != null)
            foreach (var tech in civ.researchedTechs)
                if (tech != null) food += Mathf.Max(0, tech.trappingFoodBonus);
        return Mathf.Max(0, Mathf.RoundToInt(food * Mathf.Max(0f, 1f + civ.HuntingYieldModifier + Mathf.Max(0f, hunterBonusPct))));
    }

    /// <summary>Pays the hides, meat and other configured resources, then reports the food to missions.</summary>
    public static void Award(Civilization civ, CombatUnitData prey, int food)
    {
        if (civ == null || !IsAnimal(prey)) return;
        if (food > 0)
        {
            civ.AddFood(food);
            CrisisManager.Instance?.ReportCrisisOutcome(civ, MissionData.ObjectiveType.GatherHuntingFood, prey, food);
        }
        if (prey.resourcesOnKill == null) return;
        foreach (var reward in prey.resourcesOnKill)
            if (reward?.resource != null && reward.amount > 0) civ.AddResource(reward.resource, reward.amount);
    }
}
