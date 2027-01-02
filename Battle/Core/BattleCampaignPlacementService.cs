using UnityEngine;

public sealed class BattleCampaignPlacementRequest
{
    public int PlanetIndex;
    public int CampaignTileIndex;
    public int SpaceTileIndex = -1;
    public TileLayer Layer;
    public int PreferredStackSlot = -1;
}

public sealed class BattleCampaignPlacementResult
{
    public int CampaignTileIndex = -1;
    public int SpaceTileIndex = -1;
    public TileLayer Layer;
    public int StackSlot = -1;
}

public interface IBattleCampaignPlacementService
{
    bool TryPlaceAfterBattle(CombatUnit unit, BattleCampaignPlacementRequest request, out BattleCampaignPlacementResult result);
}

/// <summary>Restores survivors through authoritative occupancy systems rather than transform-only placement.</summary>
public sealed class BattleCampaignPlacementService : IBattleCampaignPlacementService
{
    public bool TryPlaceAfterBattle(CombatUnit unit, BattleCampaignPlacementRequest request, out BattleCampaignPlacementResult result)
    {
        result = null;
        if (unit == null || request == null || unit.IsTransported) return unit != null && unit.IsTransported;
        if (BattleTheaterResolver.IsOnSpaceMap(unit) || request.SpaceTileIndex >= 0)
        {
            int target = request.SpaceTileIndex >= 0 ? request.SpaceTileIndex : unit.currentSpaceTileIndex;
            var space=SpaceOccupancyManager.Instance; int previous=unit.currentSpaceTileIndex;
            if (space == null || !space.RegisterUnit(unit, target))
            {
                if(space!=null&&previous>=0) space.RegisterUnit(unit,previous);
                return false;
            }
            result = new BattleCampaignPlacementResult { SpaceTileIndex = target, Layer = unit.currentLayer }; return true;
        }

        var ts = TileSystem.GetForPlanet(request.PlanetIndex) ?? TileSystem.Instance;
        var occupancy = TileOccupancyManager.GetForPlanet(request.PlanetIndex) ?? TileOccupancyManager.Instance;
        var tile = ts != null ? ts.GetTileData(request.CampaignTileIndex) : null;
        if (ts == null || occupancy == null || tile == null || !tile.isPassable)
            return false;

        if (!UnitLayerRules.CanUnitUseTileOnLayer(unit, tile, request.Layer))
            return false;

        bool isRepresentative = CampaignArmyService.IsRepresentative(unit);

        var previousOccupancy = TileOccupancyManager.GetForPlanet(unit.planetIndex) ?? TileOccupancyManager.Instance;
        int previousPlanet = unit.planetIndex;
        int previousTile = unit.currentTileIndex;
        TileLayer previousLayer = unit.currentLayer;
        int runtimeId = unit.gameObject.GetRuntimeId();

        ClearUnitFromAllLayers(previousOccupancy, previousTile, runtimeId);
        if (occupancy != previousOccupancy || request.CampaignTileIndex != previousTile)
            ClearUnitFromAllLayers(occupancy, request.CampaignTileIndex, runtimeId);

        int stackSlot = isRepresentative
            ? Claim(occupancy, request.CampaignTileIndex, request.Layer, unit)
            : unit.stackSlot;
        if (isRepresentative && stackSlot < 0)
        {
            if (previousOccupancy != null && previousTile >= 0)
                Claim(previousOccupancy, previousTile, previousLayer, unit);
            return false;
        }

        SpaceOccupancyManager.Instance?.UnregisterUnit(unit);
        unit.planetIndex = request.PlanetIndex;
        unit.currentTileIndex = request.CampaignTileIndex;
        unit.currentLayer = request.Layer;
        unit.stackSlot = stackSlot;
        PositionUnitForLayer(unit, ts, request.CampaignTileIndex, request.Layer);
        CampaignArmyService.RefreshPresentation(unit);

        result = new BattleCampaignPlacementResult
        {
            CampaignTileIndex = request.CampaignTileIndex,
            Layer = request.Layer,
            StackSlot = stackSlot,
        };
        return true;
    }

    // An army can stand beside a camp of its own people, otherwise it needs the tile for itself.
    private static int Claim(TileOccupancyManager occupancy, int tile, TileLayer layer, CombatUnit unit) =>
        TileOccupancyManager.IsFriendlyCamp(UnitRegistry.GetObject(occupancy.GetOccupantIdAtSlot(tile, layer, 0)), unit.owner)
            ? occupancy.TryAddAlongsideCamp(tile, layer, unit.gameObject)
            : occupancy.TryAddToStack(tile, layer, unit.gameObject, 1);

    /// <summary>
    /// After a battle every army is one again: all of its members are where its first unit is, and that unit holds its tile,
    /// so that it can be found and selected.
    /// </summary>
    public static void Settle(CombatUnit unit)
    {
        if (unit == null || unit.currentHealth <= 0 || unit.IsTransported || unit.isStored || unit.isPackedInSpaceFleet || unit.IsBandGarrisoned ||
            unit.storedInHerd != null || unit.currentTileIndex < 0 || BattleTheaterResolver.IsOnSpaceMap(unit) || !CampaignArmyService.IsRepresentative(unit)) return;
        var occupancy = TileOccupancyManager.GetForPlanet(unit.planetIndex) ?? TileOccupancyManager.Instance;
        var tiles = TileSystem.GetForPlanet(unit.planetIndex) ?? TileSystem.Instance;
        if (occupancy == null || tiles == null) return;
        int id = unit.gameObject.GetRuntimeId();
        unit.RegisterToRegistry();
        if (occupancy.GetSlotForOccupant(unit.currentTileIndex, unit.currentLayer, id) < 0 && Claim(occupancy, unit.currentTileIndex, unit.currentLayer, unit) < 0)
        {   // somebody else stands there: the nearest free tile
            var seen = new System.Collections.Generic.HashSet<int> { unit.currentTileIndex };
            var queue = new System.Collections.Generic.Queue<int>();
            queue.Enqueue(unit.currentTileIndex);
            bool found = false;
            while (queue.Count > 0 && !found && seen.Count < 160)
                foreach (int next in (int[])tiles.GetNeighbors(queue.Dequeue()).Clone())
                {
                    if (!seen.Add(next)) continue;
                    queue.Enqueue(next);
                    var tile = tiles.GetTileData(next);
                    if (tile == null || !tile.isPassable || !UnitLayerRules.CanUnitUseTileOnLayer(unit, tile, unit.currentLayer) || Claim(occupancy, next, unit.currentLayer, unit) < 0) continue;
                    unit.currentTileIndex = next;
                    PositionUnitForLayer(unit, tiles, next, unit.currentLayer);
                    found = true;
                    break;
                }
        }
        var members = CampaignArmyService.GetMembers(unit);
        for (int i = 0; i < members.Count; i++)
        {
            CombatUnit member = members[i];
            if (member == null || member == unit || member.IsTransported || member.isStored) continue;
            occupancy.ClearOccupantById(member.currentTileIndex, member.currentLayer, member.gameObject.GetRuntimeId());
            member.planetIndex = unit.planetIndex;
            member.currentTileIndex = unit.currentTileIndex;
            member.currentLayer = unit.currentLayer;
            member.transform.position = unit.transform.position;
        }
        CampaignArmyService.RefreshPresentation(unit);
    }

    private static void ClearUnitFromAllLayers(TileOccupancyManager occupancy, int tileIndex, int runtimeId)
    {
        if (occupancy == null || tileIndex < 0 || runtimeId == 0)
            return;

        occupancy.ClearOccupantById(tileIndex, TileLayer.Surface, runtimeId);
        occupancy.ClearOccupantById(tileIndex, TileLayer.Underwater, runtimeId);
        occupancy.ClearOccupantById(tileIndex, TileLayer.Atmosphere, runtimeId);
        occupancy.ClearOccupantById(tileIndex, TileLayer.Orbit, runtimeId);
    }

    private static void PositionUnitForLayer(CombatUnit unit, TileSystem tileSystem, int tileIndex, TileLayer layer)
    {
        Vector3 position = tileSystem.GetTileSurfacePosition(tileIndex);
        if (layer == TileLayer.Orbit)
            position += Vector3.up * PlanetGenerator.GetOrbitHeight(unit.planetIndex);
        else if (layer == TileLayer.Atmosphere)
            position += Vector3.up * Mathf.Max(1f, PlanetGenerator.GetOrbitHeight(unit.planetIndex) * 0.5f);

        unit.transform.position = position;
        if (layer == TileLayer.Surface)
            unit.ApplyStackOffset();
    }
}
