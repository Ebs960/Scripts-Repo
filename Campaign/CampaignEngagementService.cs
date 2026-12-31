using System.Linq;

/// <summary>Central campaign entry point for engagements whose objective is a Band.</summary>
public static class CampaignEngagementService
{
    public static EngagementPreview AttackBand(CombatUnit attacker, Band defender, out string reason)
    {
        reason = string.Empty;
        if (attacker == null || defender == null) { reason = "Missing attacker or Band."; return null; }
        if (defender.Fighters.Count == 0)
        {
            if (!attacker.TryConsumeAttackPoint()) { reason = "Attacker has no actions remaining."; return null; }
            if (attacker.data != null && attacker.data.unitType == CombatCategory.Animal) defender.DestroyBand(BandLossReason.AnimalAttack);
            else if (attacker.owner == null) defender.ApplyRaid();
            else defender.Capture(attacker.owner);
            return null;
        }
        var manager = BattleManager.Instance;
        if (manager == null) { reason = "Battle manager unavailable."; return null; }
        var preview = manager.RequestEngagement(CampaignBattleParty.FromArmy(attacker), CampaignBattleParty.FromBand(defender));
        if (!preview.IsValid) reason = preview.RejectionReason;
        return preview;
    }

    public static EngagementPreview AttackArmy(Band attacker, CombatUnit defender, out string reason)
    {
        reason = string.Empty;
        if (attacker == null || defender == null) { reason = "Nobody to attack."; return null; }
        if (!attacker.CanAttackTile(defender.currentTileIndex, defender.owner, out reason)) return null;
        attacker.FaceTile(defender.currentTileIndex);
        defender.FaceTile(attacker.CurrentTileIndex);
        var preview = BattleManager.GetOrCreate().RequestEngagement(CampaignBattleParty.FromBand(attacker), CampaignBattleParty.FromArmy(defender));
        if (!preview.IsValid) reason = preview.RejectionReason;
        return preview;
    }

    /// <summary>One Band falls upon the camp of another.</summary>
    public static EngagementPreview AttackBand(Band attacker, Band defender, out string reason)
    {
        reason = string.Empty;
        if (attacker == null || defender == null) { reason = "Nobody to attack."; return null; }
        if (!attacker.CanAttackTile(defender.CurrentTileIndex, defender.Owner, out reason)) return null;
        attacker.FaceTile(defender.CurrentTileIndex);
        defender.FaceTile(attacker.CurrentTileIndex);
        if (defender.Fighters.Count == 0) { attacker.SpendAttack(); defender.Capture(attacker.Owner); return null; }
        var preview = BattleManager.GetOrCreate().RequestEngagement(CampaignBattleParty.FromBand(attacker), CampaignBattleParty.FromBand(defender));
        if (!preview.IsValid) reason = preview.RejectionReason;
        return preview;
    }

    // ---------------------------------------------------------------- cities

    /// <summary>The city standing on this tile when it belongs to somebody the attacker is at war with, otherwise null.</summary>
    public static City HostileCityAt(int planet, int tile, Civilization attacker)
    {
        if (tile < 0 || attacker == null) return null;
        City city = (TileSystem.GetForPlanet(planet) ?? TileSystem.Instance)?.GetTileData(tile)?.controllingCity;
        return city != null && city.centerTileIndex == tile && city.planetIndex == planet && AircraftMissionManager.IsHostile(city.owner, attacker) ? city : null;
    }

    /// <summary>Whoever defends a city: the army standing in it, or else any soldier inside. Null when nobody does.</summary>
    public static CombatUnit DefenderOf(City city)
    {
        if (city == null || city.owner?.combatUnits == null) return null;
        CombatUnit inside = null;
        foreach (CombatUnit unit in city.owner.combatUnits)
        {
            if (unit == null || unit.currentHealth <= 0 || unit.planetIndex != city.planetIndex || unit.currentTileIndex != city.centerTileIndex ||
                unit.isStored || unit.IsTransported || unit.IsBandGarrisoned || unit.storedInHerd != null || unit.currentLayer != TileLayer.Surface ||
                unit.data == null || CombatUnitData.IsAirCategory(unit.data.unitType)) continue;
            if (CampaignArmyService.IsRepresentative(unit)) return unit;
            if (inside == null) inside = unit;
        }
        return inside;
    }

    /// <summary>Soldiers on foot, on horses and on wheels take cities; ships, aircraft and animals do not.</summary>
    public static bool CanTakeCities(CombatUnit unit) => unit != null && unit.owner != null && unit.data != null && unit.currentLayer == TileLayer.Surface &&
        unit.data.unitType != CombatCategory.Animal && !CombatUnitData.IsAirCategory(unit.data.unitType) && !CombatUnitData.IsNavalCategory(unit.data.unitType);

    /// <summary>A battle against the garrison, or the city itself when it has none.</summary>
    public static bool AttackCity(CombatUnit attacker, City city, out string reason)
    {
        reason = string.Empty;
        if (attacker == null || city == null) { reason = "There is no city to attack."; return false; }
        CombatUnit defender = DefenderOf(city);
        if (defender != null) return attacker.TryRequestBattle(defender, out reason);
        if (!CanTakeCities(attacker)) { reason = "Only soldiers on land can take a city."; return false; }
        if (!attacker.TryConsumeAttackPoint()) { reason = "This army has no attack left this turn."; return false; }
        attacker.FaceTile(city.centerTileIndex);
        city.CaptureBy(attacker.owner);
        return true;
    }

    public static bool AttackCity(Band attacker, City city, out string reason)
    {
        reason = string.Empty;
        if (attacker == null || city == null) { reason = "There is no city to attack."; return false; }
        CombatUnit defender = DefenderOf(city);
        if (defender != null) return AttackArmy(attacker, defender, out reason)?.IsValid == true;
        if (!attacker.CanAttackTile(city.centerTileIndex, city.owner, out reason)) return false;
        attacker.FaceTile(city.centerTileIndex);
        attacker.SpendAttack();
        city.CaptureBy(attacker.Owner);
        return true;
    }

    public static EngagementPreview AttackHerd(CombatUnit attacker, Herd defender, out string reason)
    {
        reason = string.Empty;
        if (attacker == null || defender == null || attacker.owner == defender.owner) { reason = "Missing or friendly target."; return null; }
        if (!defender.HasMilitaryDefenders)
        {
            if (!attacker.TryConsumeAttackPoint()) { reason = "Attacker has no actions remaining."; return null; }
            if (attacker.data != null && attacker.data.unitType == CombatCategory.Animal) defender.ResolveLivestockRaid(); else defender.Capture(attacker.owner);
            return null;
        }
        if (BattleManager.Instance == null) { reason = "Battle manager unavailable."; return null; }
        var preview = BattleManager.Instance.RequestEngagement(CampaignBattleParty.FromArmy(attacker), CampaignBattleParty.FromHerd(defender));
        if (!preview.IsValid) reason = preview.RejectionReason; return preview;
    }

    public static EngagementPreview AttackArmy(Herd attacker, CombatUnit defender, out string reason)
    {
        reason = string.Empty;
        if (attacker == null || !attacker.isPacked) { reason = "Cannot attack: Herd must be Packed."; return null; }
        if (!attacker.HasMilitaryDefenders) { reason = "Cannot attack: Herd has no combat units."; return null; }
        if (defender == null || BattleManager.Instance == null) { reason = "Missing defender or battle manager."; return null; }
        var preview = BattleManager.Instance.RequestEngagement(CampaignBattleParty.FromHerd(attacker), CampaignBattleParty.FromArmy(defender));
        if (!preview.IsValid) reason = preview.RejectionReason; return preview;
    }
}
