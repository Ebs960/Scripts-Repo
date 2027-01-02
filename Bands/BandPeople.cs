using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>What a Band's people carry and how hurt they are; stored with the Band.</summary>
[Serializable]
public sealed class BandPeopleSaveData
{
    public bool exists;
    public int health, experience, level;
    public List<string> equipmentIds = new List<string>();
}

/// <summary>
/// The people of the Band themselves. In a battle they stand beside their fighters as one more unit: no soldiers, but there are
/// many of them. They fight with bare hands until they are given clubs, spears or throwing spears. If they fall, the Band is gone.
/// </summary>
public sealed partial class Band
{
    private CombatUnit people;
    private bool attackedThisTurn;
    private BandPeopleSaveData savedPeople;

    /// <summary>The Band's people as a unit, or null when this Band has none. Made the first time somebody needs them.</summary>
    public CombatUnit People
    {
        get
        {
            if (people == null && !lifecycleCleanedUp && population > 0) people = MakePeople();
            return people;
        }
    }

    /// <summary>Everybody who fights when this Band is in a battle: the garrison and the people.</summary>
    public List<CombatUnit> Fighters
    {
        get
        {
            var all = garrison.Where(x => x != null && x.currentHealth > 0).ToList();
            CombatUnit folk = People;
            if (folk != null && folk.currentHealth > 0) all.Add(folk);
            return all;
        }
    }

    private CombatUnit MakePeople()
    {
        CombatUnitData kind = data != null ? data.peopleUnit : null;
        if (kind == null || owner == null || !Application.isPlaying) return null;
        GameObject prefab = kind.GetPrefab(owner);
        if (prefab == null || prefab.GetComponent<CombatUnit>() == null) { Debug.LogWarning($"[Band] No model for the people of {name}; they stay out of battles.", this); return null; }
        GameObject body = Instantiate(prefab, transform.position, Quaternion.identity, transform.parent);
        body.name = "People of the Band";
        var unit = body.GetComponent<CombatUnit>();
        // They are not on the civilization's roster: they need no upkeep of their own and cannot march off as an army.
        unit.Initialize(kind, owner);
        unit.planetIndex = planetIndex;
        unit.StoreInBand(this);
        if (savedPeople != null && savedPeople.exists)
        {
            EquipmentData[] known = ResourceCache.GetAllEquipment();
            foreach (string id in savedPeople.equipmentIds)
            {
                EquipmentData item = Array.Find(known, e => e != null && IdOf(e) == id);
                if (item != null) unit.EquipItem(item);
            }
            unit.RestoreState(Mathf.Max(1, savedPeople.health), savedPeople.experience, savedPeople.level, false, TileLayer.Surface);
        }
        savedPeople = null;
        return unit;
    }

    private static string IdOf(EquipmentData item) => string.IsNullOrEmpty(item.stableId) ? item.equipmentName : item.stableId;

    public BandPeopleSaveData CapturePeople()
    {
        if (people == null) return savedPeople ?? new BandPeopleSaveData();
        return new BandPeopleSaveData
        {
            exists = true, health = people.currentHealth, experience = people.experience, level = people.level,
            equipmentIds = new[] { people.equippedWeapon, people.equippedProjectileWeapon, people.equippedShield, people.equippedArmor, people.equippedMiscellaneous }.Where(e => e != null).Select(IdOf).ToList()
        };
    }

    public void RestorePeople(BandPeopleSaveData saved, bool attacked)
    {
        attackedThisTurn = attacked;
        savedPeople = saved != null && saved.exists ? saved : null;
    }

    private void DropPeople()
    {
        if (people != null) { if (Application.isPlaying) Destroy(people.gameObject); else DestroyImmediate(people.gameObject); }
        people = null;
    }

    // A few wounds heal every turn, more of them in a camp.
    private void RestPeople()
    {
        attackedThisTurn = false;
        if (people == null || people.currentHealth <= 0 || people.currentHealth >= people.MaxHealth) return;
        people.ApplyBattleHealth(people.currentHealth + Mathf.Max(1, Mathf.CeilToInt(people.MaxHealth * (state == BandState.Encamped ? 0.15f : 0.08f))));
    }

    private const float FallenShare = .25f, SurvivorHealth = .4f;

    /// <summary>The Band won, but its people were beaten on the way. A quarter of them are dead, the others are hurt.</summary>
    public void BuryTheFallen()
    {
        if (population <= 0) return;
        var left = CapturePeople();
        left.exists = true;
        if (people != null) left.health = Mathf.Max(1, Mathf.CeilToInt(people.MaxHealth * SurvivorHealth));
        DropPeople();
        savedPeople = left;
        int before = population;
        population = Mathf.Max(1, population - Mathf.Max(1, Mathf.CeilToInt(population * FallenShare)));
        if (population != before)
        {
            BandPopulationChanged?.Invoke(this, before, population);
            BandPopulationLost?.Invoke(this, before - population, BandLossReason.Raid);
            owner?.RecalculateCachedYieldRates();
        }
        NotifyChanged();
    }

    // ---------------------------------------------------------------- attacking

    public bool HasAttackedThisTurn => attackedThisTurn;

    /// <summary>Whether this Band can attack somebody on a tile next to it.</summary>
    public bool CanAttackTile(int targetTile, Civilization enemy, out string reason)
    {
        reason = string.Empty;
        TileSystem tiles = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        if (owner == null || tiles == null || targetTile < 0) { reason = "There is nobody to attack."; return false; }
        if (enemy == owner) { reason = "These are your own people."; return false; }
        if (enemy != null && !AircraftMissionManager.IsHostile(enemy, owner)) { reason = $"You are not at war with {enemy.civData?.civName ?? "them"}."; return false; }
        if (tiles.GetWrappedHexDistance(currentTileIndex, targetTile) != 1) { reason = "Too far away. Move the Band next to them first."; return false; }
        if (Fighters.Count == 0) { reason = "Nobody in this Band can fight."; return false; }
        if (!HexEdgeTraversal.CanCross(tiles, currentTileIndex, targetTile)) { reason = "A cliff is in the way."; return false; }
        if (attackedThisTurn) { reason = "This Band has already attacked this turn."; return false; }
        if (currentMovePoints <= 0) { reason = "The Band has no movement left this turn."; return false; }
        return true;
    }

    /// <summary>A battle this Band began has been fought: that was its turn.</summary>
    public void SpendAttack()
    {
        attackedThisTurn = true;
        currentMovePoints = 0;
        UnitMovementController.Instance?.CancelBandMove(this, true);
        NotifyChanged();
    }

    /// <summary>Turns the figures toward another tile.</summary>
    public void FaceTile(int tile)
    {
        TileSystem tiles = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        if (tiles == null || tile < 0 || state != BandState.Packed || tiles.GetWrappedHexDistance(currentTileIndex, tile) != 1) return;
        Vector3 way = tiles.GetTileSurfacePosition(tile) - tiles.GetTileSurfacePosition(currentTileIndex);
        way.y = 0f;
        // Across the seam of the world the short way is the other one.
        if (way.sqrMagnitude > 1e-4f && HexEdgeTraversal.TryGetDirection(tiles, currentTileIndex, tile, out int direction) && way.magnitude < 40f)
        {
            packedTargetFacing = Quaternion.LookRotation(way, Vector3.up);
            SmoothTurn.Toward(transform, way);
        }
    }
}
