using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Simulation fidelity tier for a planet, used to scale down per-frame/per-turn work
/// (wildlife, climate, etc.) on planets the player is not currently interacting with.
///
/// IMPORTANT: this affects simulation FREQUENCY/DETAIL only. It must never make any
/// AI-controlled civilization/tribe/city-state weaker, slower to react, or less
/// competitive than the player - civ turn processing (AI planning, combat, economy,
/// diplomacy) always runs at full fidelity for every civ regardless of tier. Only
/// cosmetic/ambient systems (wildlife movement ticks, climate tile-color repaint,
/// etc.) are scaled by tier.
/// </summary>
public enum PlanetSimulationTier
{
    /// <summary>Currently viewed planet (WorldViewContext.Current). Full per-frame fidelity.</summary>
    Full,
    /// <summary>Generated planet with active civilization presence (cities). Reduced-frequency simulation.</summary>
    Warm,
    /// <summary>Generated planet with no civilization presence. Aggregate/statistical simulation only.</summary>
    Cold,
    /// <summary>Not yet generated / never visited. No simulation runs.</summary>
    Dormant
}

/// <summary>
/// Stateless lookup for per-planet simulation tier. Computes on demand from existing
/// authorities (WorldViewContext for "currently viewed", GameManager.PlanetData for
/// "generated", CivilizationManager for "has active civ presence") rather than
/// maintaining its own duplicated state, so it can never go stale.
///
/// Consumers (AnimalManager, ClimateManager, etc.) should call <see cref="GetTier"/>
/// ONCE per planet per update pass (not per-entity) and reuse the result for every
/// entity on that planet.
/// </summary>
public static class PlanetSimulationManager
{
    private static readonly Dictionary<int, int> CivilizationCityCountByPlanet = new Dictionary<int, int>();
    private static bool presenceInitialized;
    /// <summary>Warm-tier planets are re-simulated every N turns instead of every turn.</summary>
    public const int WarmTierTurnInterval = 3;
    /// <summary>Cold-tier planets are re-simulated every N turns instead of every turn.</summary>
    public const int ColdTierTurnInterval = 10;

    public static PlanetSimulationTier GetTier(int planetIndex)
    {
        var gm = GameManager.Instance;
        var planetData = gm != null ? gm.GetPlanetData() : null;
        if (planetData == null || !planetData.TryGetValue(planetIndex, out var data) || data == null || !data.isGenerated)
            return PlanetSimulationTier.Dormant;

        var view = WorldViewContext.Instance;
        if (view != null && view.Current.Mode == WorldViewMode.Planet && view.Current.PlanetIndex.HasValue && view.Current.PlanetIndex.Value == planetIndex)
            return PlanetSimulationTier.Full;
        // The planet being played stays live while the star map is open. Dropping it to Cold would
        // replace its wildlife with a few representatives.
        if (gm.currentPlanetIndex == planetIndex)
            return PlanetSimulationTier.Full;

        EnsurePresenceCache();
        return CivilizationCityCountByPlanet.TryGetValue(planetIndex, out int count) && count > 0
            ? PlanetSimulationTier.Warm : PlanetSimulationTier.Cold;
    }

    /// <summary>Whether a tier-scaled system should run its update this turn given its tier.</summary>
    public static bool ShouldSimulateThisTurn(int planetIndex, int currentTurn)
    {
        switch (GetTier(planetIndex))
        {
            case PlanetSimulationTier.Full:
                return true;
            case PlanetSimulationTier.Warm:
                return currentTurn % WarmTierTurnInterval == 0;
            case PlanetSimulationTier.Cold:
                return currentTurn % ColdTierTurnInterval == 0;
            default: // Dormant
                return false;
        }
    }

    public static void NotifyCityAdded(int planetIndex)
    {
        if (!presenceInitialized) { RebuildPresenceCache(); return; }
        CivilizationCityCountByPlanet.TryGetValue(planetIndex, out int count);
        CivilizationCityCountByPlanet[planetIndex] = count + 1;
        RefreshPlanetPresence(planetIndex);
    }

    public static void NotifyCityRemoved(int planetIndex)
    {
        if (!presenceInitialized) { RebuildPresenceCache(); return; }
        CivilizationCityCountByPlanet.TryGetValue(planetIndex, out int count);
        CivilizationCityCountByPlanet[planetIndex] = System.Math.Max(0, count - 1);
        RefreshPlanetPresence(planetIndex);
    }

    /// <summary>Reconstructs the derived O(1) presence cache after load/world regeneration.</summary>
    public static void RebuildPresenceCache()
    {
        CivilizationCityCountByPlanet.Clear();
        var cm = CivilizationManager.Instance;
        if (cm == null) { presenceInitialized = true; return; }
        var civs = cm.GetAllCivs();
        if (civs == null) { presenceInitialized = true; return; }
        foreach (var civ in civs)
        {
            if (civ == null || civ.cities == null) continue;
            foreach (var city in civ.cities) if (city != null)
            {
                CivilizationCityCountByPlanet.TryGetValue(city.planetIndex, out int count);
                CivilizationCityCountByPlanet[city.planetIndex] = count + 1;
            }
        }
        var planets = GameManager.Instance?.GetPlanetData();
        if (planets != null)
            foreach (int planetIndex in planets.Keys) RefreshPlanetPresence(planetIndex);
        presenceInitialized = true;
    }

    internal static void RefreshPlanetPresence(int planetIndex)
    {
        var planets = GameManager.Instance?.GetPlanetData();
        var civs = CivilizationManager.Instance?.GetAllCivs();
        if (planets == null || civs == null || !planets.TryGetValue(planetIndex, out var planet) || planet == null) return;

        var settlers = civs.Where(civ => civ != null && civ.civData != null &&
            civ.cities != null && civ.cities.Any(city => city != null && city.planetIndex == planetIndex));
        planet.civilizations = settlers.Select(civ => civ.civData).Distinct().ToList();
        planet.civilizationNames = planet.civilizations.Select(civ => civ.civName).Distinct().ToList();
        planet.isColonized = planet.civilizations.Count > 0;
    }

    private static void EnsurePresenceCache() { if (!presenceInitialized) RebuildPresenceCache(); }
}
