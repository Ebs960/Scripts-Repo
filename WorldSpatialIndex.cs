using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

/// <summary>
/// Planet-aware tile index for one kind of world entity. Entities are bucketed by planet and
/// tile, so "what is near this tile" costs the size of the neighbourhood, not the world.
/// </summary>
public sealed class PlanetTileIndex<T> where T : class
{
    private sealed class PlanetBucket
    {
        public readonly Dictionary<int, List<T>> byTile = new Dictionary<int, List<T>>();
        public readonly List<T> items = new List<T>();
        public readonly List<int> tiles = new List<int>();
    }

    private struct Location
    {
        public int planet;
        public int tile;
        public int slot;
    }

    // Unity overloads equality for destroyed objects; identity is what an index needs.
    private sealed class ReferenceComparer : IEqualityComparer<T>
    {
        public bool Equals(T x, T y) => ReferenceEquals(x, y);
        public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
    }

    private static readonly List<T> Empty = new List<T>(0);

    private readonly Dictionary<int, PlanetBucket> planets = new Dictionary<int, PlanetBucket>();
    private readonly Dictionary<T, Location> locations = new Dictionary<T, Location>(new ReferenceComparer());
    private readonly Stack<List<T>> tileListPool = new Stack<List<T>>();
    private readonly List<int> tileScratch = new List<int>(64);

    /// <summary>Incremented whenever an entity is added, moved or removed.</summary>
    public int Version { get; private set; }
    public int Count => locations.Count;

    public bool Contains(T item) => item != null && locations.ContainsKey(item);

    public bool TryGetLocation(T item, out int planet, out int tile)
    {
        if (item != null && locations.TryGetValue(item, out var location))
        {
            planet = location.planet;
            tile = location.tile;
            return true;
        }
        planet = -1;
        tile = -1;
        return false;
    }

    /// <summary>Adds the entity or moves it. A negative planet or tile removes it.</summary>
    public void Set(T item, int planet, int tile)
    {
        if (item == null) return;
        if (planet < 0 || tile < 0)
        {
            Remove(item);
            return;
        }

        if (locations.TryGetValue(item, out var location))
        {
            if (location.planet == planet && location.tile == tile) return;
            if (location.planet == planet)
            {
                var samePlanet = planets[planet];
                RemoveFromTile(samePlanet, location.tile, item);
                AddToTile(samePlanet, tile, item);
                samePlanet.tiles[location.slot] = tile;
                location.tile = tile;
                locations[item] = location;
                Version++;
                return;
            }
            Remove(item);
        }

        if (!planets.TryGetValue(planet, out var bucket))
            planets.Add(planet, bucket = new PlanetBucket());

        location = new Location { planet = planet, tile = tile, slot = bucket.items.Count };
        bucket.items.Add(item);
        bucket.tiles.Add(tile);
        AddToTile(bucket, tile, item);
        locations[item] = location;
        Version++;
    }

    public bool Remove(T item)
    {
        if (item == null || !locations.TryGetValue(item, out var location)) return false;
        locations.Remove(item);

        if (planets.TryGetValue(location.planet, out var bucket))
        {
            RemoveFromTile(bucket, location.tile, item);

            int last = bucket.items.Count - 1;
            if (location.slot != last)
            {
                T moved = bucket.items[last];
                bucket.items[location.slot] = moved;
                bucket.tiles[location.slot] = bucket.tiles[last];
                if (locations.TryGetValue(moved, out var movedLocation))
                {
                    movedLocation.slot = location.slot;
                    locations[moved] = movedLocation;
                }
            }
            bucket.items.RemoveAt(last);
            bucket.tiles.RemoveAt(last);
        }

        Version++;
        return true;
    }

    public void Clear()
    {
        planets.Clear();
        locations.Clear();
        tileListPool.Clear();
        Version++;
    }

    public IReadOnlyList<T> GetAt(int planet, int tile)
    {
        return planets.TryGetValue(planet, out var bucket) && bucket.byTile.TryGetValue(tile, out var list)
            ? list
            : Empty;
    }

    public IReadOnlyList<T> GetAll(int planet)
    {
        return planets.TryGetValue(planet, out var bucket) ? bucket.items : Empty;
    }

    public int CountOnPlanet(int planet)
    {
        return planets.TryGetValue(planet, out var bucket) ? bucket.items.Count : 0;
    }

    /// <summary>Appends every indexed entity on every planet.</summary>
    public void CopyAllTo(List<T> results)
    {
        if (results == null) return;
        foreach (var bucket in planets.Values)
            results.AddRange(bucket.items);
    }

    /// <summary>
    /// Appends every entity within <paramref name="radius"/> hex steps of the tile. Returns the
    /// number added. Results are not cleared unless <paramref name="clearResults"/> is true.
    /// </summary>
    public int Query(int planet, int centerTile, int radius, List<T> results, TileSystem tiles = null, bool clearResults = true)
    {
        if (results == null) return 0;
        if (clearResults) results.Clear();
        if (centerTile < 0 || radius < 0 || !planets.TryGetValue(planet, out var bucket) || bucket.items.Count == 0)
            return 0;

        WorldSpatialIndex.QueryCount++;
        int before = results.Count;

        if (radius == 0)
        {
            if (bucket.byTile.TryGetValue(centerTile, out var here)) results.AddRange(here);
            return results.Count - before;
        }

        if (tiles == null) tiles = TileSystem.GetForPlanet(planet);
        if (tiles == null || !tiles.IsReady())
            return 0;

        // Walking the neighbourhood costs its area; scanning the roster costs its size.
        long area = 3L * radius * (radius + 1) + 1;
        if (area <= bucket.items.Count)
        {
            tiles.GetTilesWithinSteps(centerTile, radius, tileScratch, true);
            for (int i = 0; i < tileScratch.Count; i++)
                if (bucket.byTile.TryGetValue(tileScratch[i], out var onTile))
                    results.AddRange(onTile);
        }
        else
        {
            for (int i = 0; i < bucket.items.Count; i++)
            {
                int tile = bucket.tiles[i];
                if (tile == centerTile)
                {
                    results.Add(bucket.items[i]);
                    continue;
                }
                int distance = tiles.GetTileDistance(centerTile, tile);
                if (distance >= 0 && distance <= radius) results.Add(bucket.items[i]);
            }
        }

        return results.Count - before;
    }

    private void AddToTile(PlanetBucket bucket, int tile, T item)
    {
        if (!bucket.byTile.TryGetValue(tile, out var list))
        {
            list = tileListPool.Count > 0 ? tileListPool.Pop() : new List<T>(2);
            bucket.byTile.Add(tile, list);
        }
        list.Add(item);
    }

    private void RemoveFromTile(PlanetBucket bucket, int tile, T item)
    {
        if (!bucket.byTile.TryGetValue(tile, out var list)) return;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(list[i], item)) continue;
            list.RemoveAt(i);
            break;
        }
        if (list.Count != 0) return;
        bucket.byTile.Remove(tile);
        if (tileListPool.Count < 256) tileListPool.Push(list);
    }
}

/// <summary>
/// Shared proximity indexes for campaign entities. Each entity keeps its own entry current
/// (units through their tile/planet setters, the rest through their lifecycle), so queries
/// never have to scan civilization rosters or the scene.
/// </summary>
public static class WorldSpatialIndex
{
    public static readonly PlanetTileIndex<BaseUnit> Units = new PlanetTileIndex<BaseUnit>();
    public static readonly PlanetTileIndex<City> Cities = new PlanetTileIndex<City>();
    public static readonly PlanetTileIndex<ImprovementInstance> Improvements = new PlanetTileIndex<ImprovementInstance>();
    public static readonly PlanetTileIndex<Band> Bands = new PlanetTileIndex<Band>();
    public static readonly PlanetTileIndex<Herd> Herds = new PlanetTileIndex<Herd>();

    /// <summary>Total radius queries served; read by the benchmark report.</summary>
    public static long QueryCount;

    private static readonly Stack<List<BaseUnit>> unitScratchPool = new Stack<List<BaseUnit>>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void ResetAll()
    {
        Units.Clear();
        Cities.Clear();
        Improvements.Clear();
        Bands.Clear();
        Herds.Clear();
        unitScratchPool.Clear();
        QueryCount = 0;
    }

    private static List<BaseUnit> RentUnitScratch()
    {
        return unitScratchPool.Count > 0 ? unitScratchPool.Pop() : new List<BaseUnit>(32);
    }

    private static void ReturnUnitScratch(List<BaseUnit> list)
    {
        list.Clear();
        if (unitScratchPool.Count < 8) unitScratchPool.Push(list);
    }

    /// <summary>Living units of any kind within range.</summary>
    public static int QueryUnits(int planet, int tile, int radius, List<BaseUnit> results, TileSystem tiles = null)
    {
        if (results == null) return 0;
        results.Clear();
        var scratch = RentUnitScratch();
        Units.Query(planet, tile, radius, scratch, tiles);
        for (int i = 0; i < scratch.Count; i++)
            if (scratch[i] != null) results.Add(scratch[i]);
        ReturnUnitScratch(scratch);
        return results.Count;
    }

    /// <summary>Living combat units within range, wild animals included.</summary>
    public static int QueryCombatUnits(int planet, int tile, int radius, List<CombatUnit> results, TileSystem tiles = null)
    {
        if (results == null) return 0;
        results.Clear();
        var scratch = RentUnitScratch();
        Units.Query(planet, tile, radius, scratch, tiles);
        for (int i = 0; i < scratch.Count; i++)
            if (scratch[i] is CombatUnit combat && combat != null) results.Add(combat);
        ReturnUnitScratch(scratch);
        return results.Count;
    }

    public static int QueryWorkers(int planet, int tile, int radius, List<WorkerUnit> results, TileSystem tiles = null)
    {
        if (results == null) return 0;
        results.Clear();
        var scratch = RentUnitScratch();
        Units.Query(planet, tile, radius, scratch, tiles);
        for (int i = 0; i < scratch.Count; i++)
            if (scratch[i] is WorkerUnit worker && worker != null) results.Add(worker);
        ReturnUnitScratch(scratch);
        return results.Count;
    }

    /// <summary>Living animal units within range.</summary>
    public static int QueryAnimals(int planet, int tile, int radius, List<CombatUnit> results, TileSystem tiles = null)
    {
        if (results == null) return 0;
        results.Clear();
        var scratch = RentUnitScratch();
        Units.Query(planet, tile, radius, scratch, tiles);
        for (int i = 0; i < scratch.Count; i++)
            if (scratch[i] is CombatUnit combat && combat != null && combat.data != null && combat.data.unitType == CombatCategory.Animal)
                results.Add(combat);
        ReturnUnitScratch(scratch);
        return results.Count;
    }

    /// <summary>One representative per army (formation) with at least one member in range.</summary>
    public static int QueryFormations(int planet, int tile, int radius, List<CombatUnit> representatives, TileSystem tiles = null)
    {
        if (representatives == null) return 0;
        representatives.Clear();
        var scratch = RentUnitScratch();
        Units.Query(planet, tile, radius, scratch, tiles);
        for (int i = 0; i < scratch.Count; i++)
        {
            if (!(scratch[i] is CombatUnit combat) || combat == null) continue;
            var representative = CampaignArmyService.GetRepresentative(combat);
            if (representative != null && !representatives.Contains(representative))
                representatives.Add(representative);
        }
        ReturnUnitScratch(scratch);
        return representatives.Count;
    }

    public static int QueryCities(int planet, int tile, int radius, List<City> results, TileSystem tiles = null)
    {
        int count = Cities.Query(planet, tile, radius, results, tiles);
        RemoveDestroyed(results);
        return results != null ? results.Count : count;
    }

    public static int QueryImprovements(int planet, int tile, int radius, List<ImprovementInstance> results, TileSystem tiles = null)
    {
        Improvements.Query(planet, tile, radius, results, tiles);
        RemoveDestroyed(results);
        return results != null ? results.Count : 0;
    }

    public static int QueryBands(int planet, int tile, int radius, List<Band> results, TileSystem tiles = null)
    {
        Bands.Query(planet, tile, radius, results, tiles);
        RemoveDestroyed(results);
        return results != null ? results.Count : 0;
    }

    public static int QueryHerds(int planet, int tile, int radius, List<Herd> results, TileSystem tiles = null)
    {
        Herds.Query(planet, tile, radius, results, tiles);
        RemoveDestroyed(results);
        return results != null ? results.Count : 0;
    }

    private static void RemoveDestroyed<T>(List<T> results) where T : Object
    {
        if (results == null) return;
        for (int i = results.Count - 1; i >= 0; i--)
            if (results[i] == null) results.RemoveAt(i);
    }
}
