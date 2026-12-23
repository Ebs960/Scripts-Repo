using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Version counters shared by the gameplay caches (aura totals, persistent combat modifiers).
/// A cached value records the epoch it was built in and is rebuilt when the epoch has moved on.
/// World-level changes that can alter many units at once bump the epoch; changes local to one
/// unit invalidate that unit directly.
/// </summary>
public static class SimulationCacheEpoch
{
    /// <summary>Master switch for the persistent combat-modifier caches.</summary>
    public static bool CombatCachingEnabled = true;

    public static int World { get; private set; } = 1;

    public static long CombatCacheHits;
    public static long CombatCacheMisses;

    /// <summary>
    /// Call when anything outside a single unit changes that combat modifiers or auras can depend
    /// on: diplomacy, tile ownership or terrain, seasons, buildings, turn boundaries.
    /// </summary>
    public static void BumpWorld()
    {
        unchecked { World++; }
    }

    /// <summary>Turn boundaries also re-check which units and improvements emit auras.</summary>
    public static void NotifyTurnBoundary()
    {
        BumpWorld();
        AuraSystem.RequestEmitterRevalidation();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        World = 1;
        CombatCacheHits = 0;
        CombatCacheMisses = 0;
    }
}

/// <summary>
/// Central aura bookkeeping. Only units and improvements that can actually emit an aura are
/// registered, indexed by planet and tile. Each recipient caches its aggregated totals and is
/// invalidated when a nearby emitter appears, moves, changes or disappears, so an ordinary aura
/// read is a cached lookup rather than a scan of every civilization's roster.
/// </summary>
public static class AuraSystem
{
    private static readonly PlanetTileIndex<BaseUnit> unitEmitters = new PlanetTileIndex<BaseUnit>();
    private static readonly PlanetTileIndex<ImprovementInstance> improvementEmitters = new PlanetTileIndex<ImprovementInstance>();

    // Largest registered radius per planet; bounds the emitter search around a recipient.
    private static readonly Dictionary<int, int> maxUnitRadius = new Dictionary<int, int>();
    private static readonly Dictionary<int, int> maxImprovementRadius = new Dictionary<int, int>();

    private static readonly List<BaseUnit> unitScratch = new List<BaseUnit>(16);
    private static readonly List<ImprovementInstance> improvementScratch = new List<ImprovementInstance>(16);
    private static readonly List<BaseUnit> recipientScratch = new List<BaseUnit>(32);
    private static readonly List<BaseUnit> revalidationScratch = new List<BaseUnit>(256);

    private static bool emittersNeedRevalidation;

    public static long RecipientRecomputes;
    public static long RecipientCacheHits;
    public static int UnitEmitterCount => unitEmitters.Count;
    public static int ImprovementEmitterCount => improvementEmitters.Count;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void ResetAll()
    {
        unitEmitters.Clear();
        improvementEmitters.Clear();
        maxUnitRadius.Clear();
        maxImprovementRadius.Clear();
        emittersNeedRevalidation = false;
        RecipientRecomputes = 0;
        RecipientCacheHits = 0;
    }

    public static void RequestEmitterRevalidation() => emittersNeedRevalidation = true;

    /// <summary>Largest radius in a set of aura definitions, or the running value if none are valid.</summary>
    public static void AccumulateMaxRadius(UnitAuraBonus[] auras, ref int radius)
    {
        if (auras == null) return;
        for (int i = 0; i < auras.Length; i++)
        {
            var aura = auras[i];
            if (aura != null && aura.radius >= 0 && aura.radius > radius) radius = aura.radius;
        }
    }

    /// <summary>
    /// Re-evaluates whether a unit emits auras and where. Pass <paramref name="contentChanged"/>
    /// when the aura values themselves may differ even though the unit has not moved.
    /// </summary>
    public static void RefreshUnitEmitter(BaseUnit unit, bool contentChanged)
    {
        if (ReferenceEquals(unit, null)) return;

        bool wasEmitter = unitEmitters.TryGetLocation(unit, out int oldPlanet, out int oldTile);
        int oldRadius = unit.auraEmitterRadius;

        int newRadius = -1;
        int newPlanet = -1, newTile = -1;
        bool isEmitter = unit.IsSpatiallyIndexed
            && WorldSpatialIndex.Units.TryGetLocation(unit, out newPlanet, out newTile)
            && (newRadius = unit.ComputePotentialAuraRadius()) >= 0;

        if (!wasEmitter && !isEmitter) return;

        bool moved = wasEmitter != isEmitter || oldPlanet != newPlanet || oldTile != newTile || oldRadius != newRadius;
        if (!moved && !contentChanged) return;

        if (wasEmitter) InvalidateRecipientsAround(oldPlanet, oldTile, oldRadius);

        if (isEmitter)
        {
            unitEmitters.Set(unit, newPlanet, newTile);
            unit.auraEmitterRadius = newRadius;
            if (!maxUnitRadius.TryGetValue(newPlanet, out int max) || newRadius > max)
                maxUnitRadius[newPlanet] = newRadius;
            InvalidateRecipientsAround(newPlanet, newTile, newRadius);
        }
        else
        {
            unitEmitters.Remove(unit);
            unit.auraEmitterRadius = -1;
        }
    }

    public static void RemoveUnit(BaseUnit unit)
    {
        if (ReferenceEquals(unit, null)) return;
        if (!unitEmitters.TryGetLocation(unit, out int planet, out int tile)) return;
        int radius = unit.auraEmitterRadius;
        unitEmitters.Remove(unit);
        unit.auraEmitterRadius = -1;
        InvalidateRecipientsAround(planet, tile, radius);
    }

    public static void RefreshImprovementEmitter(ImprovementInstance improvement, bool registered, bool contentChanged)
    {
        if (ReferenceEquals(improvement, null)) return;

        bool wasEmitter = improvementEmitters.TryGetLocation(improvement, out int oldPlanet, out int oldTile);
        int oldRadius = improvement.auraEmitterRadius;

        int newRadius = registered ? improvement.ComputePotentialAuraRadius() : -1;
        int newPlanet = improvement.PlanetIndex;
        int newTile = improvement.tileIndex;
        bool isEmitter = registered && newRadius >= 0 && newPlanet >= 0 && newTile >= 0;

        if (!wasEmitter && !isEmitter) return;

        bool moved = wasEmitter != isEmitter || oldPlanet != newPlanet || oldTile != newTile || oldRadius != newRadius;
        if (!moved && !contentChanged) return;

        if (wasEmitter) InvalidateRecipientsAround(oldPlanet, oldTile, oldRadius);

        if (isEmitter)
        {
            improvementEmitters.Set(improvement, newPlanet, newTile);
            improvement.auraEmitterRadius = newRadius;
            if (!maxImprovementRadius.TryGetValue(newPlanet, out int max) || newRadius > max)
                maxImprovementRadius[newPlanet] = newRadius;
            InvalidateRecipientsAround(newPlanet, newTile, newRadius);
        }
        else
        {
            improvementEmitters.Remove(improvement);
            improvement.auraEmitterRadius = -1;
        }

        // City yield auras read emitters directly and are cached per city.
        SimulationCacheEpoch.BumpWorld();
    }

    /// <summary>Marks every indexed unit within range as needing a fresh aura total.</summary>
    public static void InvalidateRecipientsAround(int planet, int tile, int radius)
    {
        if (planet < 0 || tile < 0 || radius < 0) return;
        WorldSpatialIndex.Units.Query(planet, tile, radius, recipientScratch);
        for (int i = 0; i < recipientScratch.Count; i++)
        {
            var recipient = recipientScratch[i];
            if (!ReferenceEquals(recipient, null)) recipient.InvalidateAuraCache();
        }
        recipientScratch.Clear();
    }

    /// <summary>Unit emitters that could reach the tile. Callers still apply each aura's own radius.</summary>
    public static void CollectUnitEmittersNear(int planet, int tile, List<BaseUnit> results, TileSystem tiles = null)
    {
        results.Clear();
        EnsureEmittersValidated();
        if (!maxUnitRadius.TryGetValue(planet, out int radius)) return;
        unitEmitters.Query(planet, tile, radius, results, tiles);
        for (int i = results.Count - 1; i >= 0; i--)
            if (!IsLiveUnitEmitter(results[i], planet)) results.RemoveAt(i);
    }

    /// <summary>Improvement emitters that could reach the tile.</summary>
    public static void CollectImprovementEmittersNear(int planet, int tile, List<ImprovementInstance> results, TileSystem tiles = null)
    {
        results.Clear();
        if (!maxImprovementRadius.TryGetValue(planet, out int radius)) return;
        improvementEmitters.Query(planet, tile, radius, results, tiles);
        for (int i = results.Count - 1; i >= 0; i--)
        {
            var improvement = results[i];
            if (improvement == null || improvement.PlanetIndex != planet || improvement.tileIndex < 0)
                results.RemoveAt(i);
        }
    }

    private static bool IsLiveUnitEmitter(BaseUnit source, int planet)
    {
        return source != null
            && source.planetIndex == planet
            && source.currentTileIndex >= 0
            && source.owner != null
            && source.owner.gameObject.activeInHierarchy;
    }

    /// <summary>Builds a recipient's aura totals from the emitters near it.</summary>
    internal static BaseUnit.UnitAuraAgg Compute(BaseUnit recipient)
    {
        var total = new BaseUnit.UnitAuraAgg();
        if (recipient == null || recipient.currentTileIndex < 0 || recipient.owner == null) return total;

        int planet = recipient.planetIndex;
        int tile = recipient.currentTileIndex;
        var tiles = TileSystem.GetForPlanet(planet) ?? TileSystem.Instance;
        if (tiles == null) return total;

        RecipientRecomputes++;

        CollectUnitEmittersNear(planet, tile, unitScratch, tiles);
        for (int i = 0; i < unitScratch.Count; i++)
        {
            var source = unitScratch[i];
            int distance = -2;
            foreach (var aura in source.EnumerateOwnedAuraBonuses())
            {
                if (aura == null || aura.radius < 0 || !source.AuraCanAffect(recipient, aura)) continue;
                if (!BaseUnit.IsWithinAuraRange(tiles, source.currentTileIndex, tile, aura.radius, ref distance)) continue;
                Accumulate(ref total, aura);
            }
        }
        unitScratch.Clear();

        CollectImprovementEmittersNear(planet, tile, improvementScratch, tiles);
        for (int i = 0; i < improvementScratch.Count; i++)
        {
            var improvement = improvementScratch[i];
            int distance = -2;
            foreach (var aura in improvement.EnumerateOwnedAuraBonuses())
            {
                if (aura == null || aura.radius < 0 || !improvement.AuraCanAffect(recipient, aura)) continue;
                if (!BaseUnit.IsWithinAuraRange(tiles, improvement.tileIndex, tile, aura.radius, ref distance)) continue;
                Accumulate(ref total, aura);
            }
        }
        improvementScratch.Clear();

        return total;
    }

    private static void Accumulate(ref BaseUnit.UnitAuraAgg total, UnitAuraBonus aura)
    {
        total.attackAdd += aura.attackAdd;
        total.meleeAttackAdd += aura.meleeAttackAdd; total.rangedAttackAdd += aura.rangedAttackAdd; total.cityAttackAdd += aura.cityAttackAdd;
        total.groundAttackAdd += aura.groundAttackAdd; total.underwaterAttackAdd += aura.underwaterAttackAdd; total.airAttackAdd += aura.airAttackAdd; total.spaceAttackAdd += aura.spaceAttackAdd;
        total.defenseAdd += aura.defenseAdd; total.healthAdd += aura.healthAdd; total.rangeAdd += aura.rangeAdd;
        total.attackPct += aura.attackPct;
        total.meleeAttackPct += aura.meleeAttackPct; total.rangedAttackPct += aura.rangedAttackPct; total.cityAttackPct += aura.cityAttackPct;
        total.groundAttackPct += aura.groundAttackPct; total.underwaterAttackPct += aura.underwaterAttackPct; total.airAttackPct += aura.airAttackPct; total.spaceAttackPct += aura.spaceAttackPct;
        total.defensePct += aura.defensePct; total.healthPct += aura.healthPct; total.rangePct += aura.rangePct;
        total.healingRatePct += aura.healingRatePct;
    }

    // Safety net for aura sources changed through data the hooks cannot see (for example a
    // civilization effect set swapped at runtime): once per turn boundary every indexed unit is
    // re-checked for emitter status.
    private static void EnsureEmittersValidated()
    {
        if (!emittersNeedRevalidation) return;
        emittersNeedRevalidation = false;

        revalidationScratch.Clear();
        WorldSpatialIndex.Units.CopyAllTo(revalidationScratch);
        for (int i = 0; i < revalidationScratch.Count; i++)
        {
            var unit = revalidationScratch[i];
            if (unit != null) RefreshUnitEmitter(unit, false);
        }
        revalidationScratch.Clear();

        improvementScratch.Clear();
        WorldSpatialIndex.Improvements.CopyAllTo(improvementScratch);
        for (int i = 0; i < improvementScratch.Count; i++)
        {
            var improvement = improvementScratch[i];
            if (improvement != null) RefreshImprovementEmitter(improvement, true, false);
        }
        improvementScratch.Clear();
    }
}
