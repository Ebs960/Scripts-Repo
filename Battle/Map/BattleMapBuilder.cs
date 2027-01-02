using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Builds a local tactical board contained wholly within one strategic anchor.</summary>
public sealed class BattleMapBuilder
{
    private static readonly (int q, int r)[] Directions =
    { (1,0), (1,-1), (0,-1), (-1,0), (-1,1), (0,1) };
    private readonly BattleRuleset ruleset;

    public BattleMapBuilder(BattleRuleset ruleset) { this.ruleset = ruleset; }

    public BattleMap Build(EngagementPreview preview)
    {
        if (preview == null) return null;
        int radius = ruleset.GetBattleRadius(preview.TotalUnits);
        if (preview.Theater == BattleTheater.DeepSpace) return BuildLocalMap(preview, radius, null);
        var ts = TileSystem.GetForPlanet(preview.PlanetIndex) ?? TileSystem.Instance;
        if (ts == null) return null;
        var anchor = ts.GetTileData(preview.AnchorTile);
        if (anchor == null) return null;
        var map = BuildLocalMap(preview, radius, anchor);
        var coast = ResolveCoast(preview, ts, anchor, radius);
        if (coast != null) ApplyCoast(map, anchor, coast, preview.RandomSeed);
        BattleElevationResolver.GenerateLocalElevations(map, anchor, preview.RandomSeed, HasTown(anchor, preview.AnchorTile));
        preview.PlanetaryEnvironment = ClassifyPlanetaryEnvironment(map);
        return map;
    }

    private BattleMap BuildLocalMap(EngagementPreview preview, int radius, HexTileData anchor)
    {
        var map = new BattleMap();
        for (int q = -radius; q <= radius; q++)
        for (int r = Mathf.Max(-radius, -q-radius); r <= Mathf.Min(radius, -q+radius); r++)
        {
            int distance = (Mathf.Abs(q)+Mathf.Abs(r)+Mathf.Abs(-q-r))/2;
            var cell = new BattleCell {
                BattleIndex=map.CellCount, CampaignTileIndex=preview.AnchorTile, LocalQ=q, LocalR=r,
                IsBoundary=distance==radius, Biome=anchor != null ? anchor.biome : Biome.Plains,
                IsPassable=anchor == null || anchor.isPassable, SupportsAir=anchor != null, SupportsOrbit=anchor != null,
                SupportsSpace=anchor == null
            };
            if (cell.IsBoundary) cell.BoundaryDirection = ClosestBoundaryDirection(q, r);
            ConfigureBaseTerrain(cell, anchor);
            map.AddCell(cell);
        }
        foreach (var cell in map.Cells)
        {
            var neighbors = new List<int>(6);
            for (int d=0; d<Directions.Length; d++)
                if (map.TryGetBattleIndex(cell.LocalQ+Directions[d].q, cell.LocalR+Directions[d].r, out int index)) neighbors.Add(index);
            cell.NeighborIndices=neighbors.ToArray();
        }
        if (anchor != null) GenerateFeatures(map, anchor, preview.RandomSeed);
        return map;
    }

    private static void ConfigureBaseTerrain(BattleCell cell, HexTileData anchor)
    {
        if (anchor == null) { cell.IsPassable=true; cell.SupportsSpace=true; return; }
        bool openWater=anchor.IsWaterTile && !anchor.isRiver && anchor.biome != Biome.River && anchor.biome != Biome.Coast;
        cell.IsWater=openWater; cell.SupportsLand=!openWater; cell.SupportsNavalSurface=openWater;
        cell.SupportsUnderwater=openWater; cell.WaterDepthLevel=openWater?2:0;
        if (openWater) cell.Features|=BattleTerrainFeature.DeepWater;
        cell.HasPort=anchor.improvement != null && anchor.improvement.isPort;
    }

    private static void GenerateFeatures(BattleMap map, HexTileData anchor, int seed)
    {
        bool road=anchor.improvement != null && anchor.improvement.isRoad;
        bool river=anchor.isRiver || anchor.biome==Biome.River;
        if (!anchor.IsWaterTile || river) Grow(map, anchor, anchor.biome, seed);
        foreach (var c in map.Cells)
        {
            // Straight axial corridors are coherent, deterministic, and always cross both board edges.
            if (road && c.LocalR==0) c.Features|=BattleTerrainFeature.Road;
            if (river && c.LocalQ==0)
            {
                c.Features|=BattleTerrainFeature.River|BattleTerrainFeature.ShallowWater; c.HasRiver=true;
                c.IsWater=true; c.WaterDepthLevel=1; c.SupportsNavalSurface=true; c.SupportsUnderwater=true;
                // The river spans the whole board, so land units must be able to wade it (at riverEnterCost).
                c.SupportsLand=true;
            }
            if (road && river && c.LocalQ==0 && c.LocalR==0)
            {
                c.Features|=BattleTerrainFeature.Bridge; c.IsWater=false;
            }
            c.HasHardCover=c.HasFeature(BattleTerrainFeature.HardCover);
        }
    }

    private static bool HasTown(HexTileData anchor, int tile) =>
        (anchor.controllingCity != null && anchor.controllingCity.centerTileIndex == tile) || BattleSiegeResolver.SelectFortProfile(anchor.improvement) != null;

    private static float ForestShare(Biome biome) => biome switch
    {
        Biome.Tropical => .42f, Biome.Temperate => .28f, Biome.Swamp => .12f, Biome.Plains => .09f,
        Biome.Savannah => .08f, Biome.Tundra => .08f, _ => 0f
    };

    // Woods, bogs and broken ground lie in patches with open lanes between them, which gives both sides something to fight over.
    private static void Grow(BattleMap map, HexTileData anchor, Biome biome, int seed)
    {
        bool road = anchor.improvement != null && anchor.improvement.isRoad, river = anchor.isRiver || anchor.biome == Biome.River;
        var open = new List<BattleCell>();
        foreach (var c in map.Cells)
            if (!c.IsWater && !c.HasBeach && !(road && c.LocalR == 0) && !(river && c.LocalQ == 0)) open.Add(c);
        foreach (int i in BattleNoise.Patches(open, ForestShare(biome), seed, 101, 2.6f))
        {
            var c = map.Cells[i];
            c.Features |= BattleTerrainFeature.Forest | BattleTerrainFeature.SoftCover;
            c.IsForest = c.HasSoftCover = true;
        }
        if (biome == Biome.Swamp)
            foreach (int i in BattleNoise.Patches(open, .5f, seed, 211, 3.2f))
            {
                map.Cells[i].Features |= BattleTerrainFeature.Marsh | BattleTerrainFeature.SoftCover;
                map.Cells[i].HasSoftCover = true;
            }
        float rough = biome == Biome.Desert ? .3f : anchor.isHill || anchor.isMountain ? .2f : 0f;
        foreach (int i in BattleNoise.Patches(open, rough, seed, 307, 2.4f))
            map.Cells[i].Features |= BattleTerrainFeature.RoughGround;
    }

    private sealed class CoastPlan
    {
        public Vector2 TowardWater;
        public float ShoreOffset;
        public Biome LandBiome, WaterBiome;
    }

    private static bool IsOpenWater(HexTileData t) =>
        t != null && (t.biome == Biome.Coast || (t.IsWaterTile && !t.isRiver && t.biome != Biome.River));

    /// <summary>A coast battle happens when the single anchor tile is coastal: land touching open water,
    /// water touching land, or a Coast tile. Returns null for ordinary all-land or all-water boards.</summary>
    private static CoastPlan ResolveCoast(EngagementPreview preview, TileSystem ts, HexTileData anchor, int radius)
    {
        bool anchorWater = IsOpenWater(anchor);
        Vector3 center = ts.GetTileCenterFlat(preview.AnchorTile);
        int[] neighbors = ts.GetNeighbors(preview.AnchorTile);
        float minDistance = float.MaxValue;
        foreach (int n in neighbors)
        {
            if (n < 0) continue;
            Vector3 d = ts.GetTileCenterFlat(n) - center;
            float m = new Vector2(d.x, d.z).magnitude;
            if (m > .0001f) minDistance = Mathf.Min(minDistance, m);
        }

        Vector2 towardWater = Vector2.zero;
        bool foundOther = false;
        Biome otherBiome = anchorWater ? Biome.Plains : Biome.Ocean;
        foreach (int n in neighbors)
        {
            var tile = n >= 0 ? ts.GetTileData(n) : null;
            if (tile == null || IsOpenWater(tile) == anchorWater) continue;
            Vector3 d = ts.GetTileCenterFlat(n) - center;
            var flat = new Vector2(d.x, d.z);
            // Skip neighbours across the map's wrap seam; their delta points the wrong way.
            if (flat.sqrMagnitude < .000001f || flat.magnitude > minDistance * 2.5f) continue;
            towardWater += anchorWater ? -flat.normalized : flat.normalized;
            if (!foundOther) { otherBiome = tile.biome; foundOther = true; }
        }
        if (!foundOther && anchor.biome != Biome.Coast) return null;

        Vector2 approach = preview.ApproachDirectionXZ.sqrMagnitude > .0001f ? preview.ApproachDirectionXZ.normalized : Vector2.right;
        bool attackerNaval = IsNavalOnly(preview.AttackerUnits), defenderNaval = IsNavalOnly(preview.DefenderUnits);
        // A ship-only side must start in the water and the land side on land, whatever the coastline geography says.
        if (attackerNaval && HasLand(preview.DefenderUnits)) towardWater = -approach;
        else if (defenderNaval && HasLand(preview.AttackerUnits)) towardWater = approach;
        else if (towardWater.sqrMagnitude < .0001f) towardWater = -approach;

        float extent = radius * Mathf.Sqrt(3f);
        return new CoastPlan
        {
            TowardWater = towardWater.normalized,
            // Land anchors are mostly land, water anchors mostly water.
            ShoreOffset = (anchorWater ? -.15f : .15f) * extent,
            LandBiome = anchorWater ? (foundOther ? otherBiome : Biome.Plains) : anchor.biome,
            WaterBiome = anchorWater ? anchor.biome : (foundOther ? otherBiome : Biome.Ocean),
        };
    }

    private static bool IsNavalOnly(List<BattleUnitSnapshot> units)
    {
        bool naval = false;
        foreach (var u in units)
        {
            if (u == null) continue;
            if (u.Domain == BattleDomain.Land) return false;
            naval |= u.Domain == BattleDomain.NavalSurface || u.Domain == BattleDomain.Underwater;
        }
        return naval;
    }

    private static bool HasLand(List<BattleUnitSnapshot> units)
    {
        foreach (var u in units) if (u != null && u.Domain == BattleDomain.Land) return true;
        return false;
    }

    private static void ApplyCoast(BattleMap map, HexTileData anchor, CoastPlan plan, int seed)
    {
        float extent = 1f;
        foreach (var c in map.Cells) extent = Mathf.Max(extent, CellPlane(c).magnitude);
        Vector2 tangent = new Vector2(-plan.TowardWater.y, plan.TowardWater.x);
        int hash = StableHash(seed, 911, 577);
        float phaseA = (hash & 1023) / 1023f * Mathf.PI * 2f;
        float phaseB = ((hash >> 10) & 1023) / 1023f * Mathf.PI * 2f;

        foreach (var c in map.Cells)
        {
            Vector2 p = CellPlane(c);
            float t = Vector2.Dot(p, tangent) / extent;
            // Two low-frequency waves give a natural bay/headland shoreline instead of a straight cut.
            float wobble = extent * .12f * (.7f * Mathf.Sin(t * 2.4f + phaseA) + .3f * Mathf.Sin(t * 5.3f + phaseB));
            bool water = Vector2.Dot(p, plan.TowardWater) > plan.ShoreOffset + wobble;
            c.Features &= ~(BattleTerrainFeature.DeepWater | BattleTerrainFeature.ShallowWater | BattleTerrainFeature.River
                | BattleTerrainFeature.Forest | BattleTerrainFeature.Marsh | BattleTerrainFeature.SoftCover | BattleTerrainFeature.RoughGround
                | BattleTerrainFeature.Road | BattleTerrainFeature.Bridge);
            c.HasRiver = false; c.IsForest = false; c.HasSoftCover = false; c.HasPort = false;
            c.IsWater = water; c.SupportsLand = !water; c.SupportsNavalSurface = water; c.SupportsUnderwater = water;
            c.WaterDepthLevel = water ? 2 : 0; c.IsPassable = true;
            c.Biome = water ? plan.WaterBiome : plan.LandBiome;
        }

        BattleCell portCell = null;
        float bestPortDistance = float.MaxValue;
        foreach (var c in map.Cells)
        {
            bool touchesOther = false;
            foreach (int n in c.NeighborIndices) touchesOther |= map.Cells[n].IsWater != c.IsWater;
            if (c.IsWater)
            {
                c.WaterDepthLevel = touchesOther ? 1 : 2;
                c.Features |= touchesOther ? BattleTerrainFeature.ShallowWater : BattleTerrainFeature.DeepWater;
            }
            else if (touchesOther)
            {
                c.HasBeach = true;
                c.Features |= BattleTerrainFeature.Beach;
                float d = CellPlane(c).sqrMagnitude;
                if (d < bestPortDistance) { bestPortDistance = d; portCell = c; }
            }
        }

        GenerateLandFeatures(map, anchor, seed);

        // A port occupies the stretch of beach nearest the board centre rather than the whole board.
        if (anchor.improvement != null && anchor.improvement.isPort && portCell != null)
        {
            portCell.HasPort = true;
            foreach (int n in portCell.NeighborIndices) if (map.Cells[n].HasBeach) map.Cells[n].HasPort = true;
        }
    }

    private static void GenerateLandFeatures(BattleMap map, HexTileData anchor, int seed)
    {
        bool road = anchor.improvement != null && anchor.improvement.isRoad;
        bool river = anchor.isRiver || anchor.biome == Biome.River;
        foreach (var c in map.Cells)
            if (!c.IsWater) { Grow(map, anchor, c.Biome, seed); break; }
        foreach (var c in map.Cells)
        {
            if (c.IsWater) continue;
            if (road && c.LocalR == 0) c.Features |= BattleTerrainFeature.Road;
            if (river && c.LocalQ == 0)
            {
                c.Features |= BattleTerrainFeature.River | BattleTerrainFeature.ShallowWater; c.HasRiver = true;
                c.IsWater = true; c.WaterDepthLevel = 1; c.SupportsNavalSurface = true; c.SupportsUnderwater = true;
                if (road && c.LocalR == 0) { c.Features |= BattleTerrainFeature.Bridge; c.IsWater = false; }
            }
            c.HasHardCover = c.HasFeature(BattleTerrainFeature.HardCover);
        }
    }

    private static Vector2 CellPlane(BattleCell c) => new Vector2(Mathf.Sqrt(3f) * (c.LocalQ + c.LocalR * .5f), 1.5f * c.LocalR);

    private static int StableHash(int seed,int q,int r) { unchecked { int h=seed; h=h*397^q; return h*397^r; } }
    private static int ClosestBoundaryDirection(int q,int r)
    {
        int best=0, score=int.MinValue;
        for(int i=0;i<Directions.Length;i++) { int s=q*Directions[i].q+r*Directions[i].r; if(s>score){score=s;best=i;} }
        return best;
    }

    private static PlanetaryBattleEnvironment ClassifyPlanetaryEnvironment(BattleMap map)
    {
        int water=0,land=0; bool port=false,beach=false;
        foreach(var c in map.Cells){if(c.IsWater)water++;else land++;port|=c.HasPort;beach|=c.HasBeach;}
        if(port)return PlanetaryBattleEnvironment.Port;
        if(beach&&water>0&&land>0)return PlanetaryBattleEnvironment.Amphibious;
        if(water==0)return PlanetaryBattleEnvironment.Inland;
        if(land==0)return PlanetaryBattleEnvironment.OpenOcean;
        return water>land*2?PlanetaryBattleEnvironment.Archipelago:land>water*2?PlanetaryBattleEnvironment.Coastal:PlanetaryBattleEnvironment.Mixed;
    }
}
