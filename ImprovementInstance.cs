using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Runtime helper attached to instantiated improvement GameObjects to track applied upgrades
/// and any attached child parts spawned by upgrades.
/// </summary>
public class ImprovementInstance : MonoBehaviour
{
    private static readonly Dictionary<int, HashSet<ImprovementInstance>> activeInstancesByPlanet =
        new Dictionary<int, HashSet<ImprovementInstance>>();
    private static readonly HashSet<ImprovementInstance> noActiveInstances = new HashSet<ImprovementInstance>();
    private bool registeredAsAuraSource;

    [SerializeField, UnityEngine.Serialization.FormerlySerializedAs("tileIndex")]
    private int _tileIndex = -1;
    public int tileIndex
    {
        get => _tileIndex;
        set
        {
            if (_tileIndex == value) return;
            _tileIndex = value;
            RefreshWorldRegistration(true);
        }
    }
    [System.NonSerialized] internal int auraEmitterRadius = -1;
    [Tooltip("Authoritative space-hex location for orbital/deep-space trade improvements; -1 resolves through the planet anchor for legacy orbital improvements.")]
    public int spaceTileIndex = -1;
    public ImprovementData data;
    [Header("Placement")]
    [Tooltip("Optional child transform used as the placement root. Its world position will be snapped onto the tile surface.")]
    [SerializeField] private Transform placementRoot;
    [Tooltip("Fallback local-space placement point used when no placement root transform is assigned.")]
    [SerializeField] private Vector3 placementRootLocalPosition = Vector3.zero;
    // Civilization that built/owns this improvement instance (runtime only)
    [SerializeField, UnityEngine.Serialization.FormerlySerializedAs("owner")]
    private Civilization _owner;
    public Civilization owner
    {
        get => _owner;
        set
        {
            if (ReferenceEquals(_owner, value)) return;
            _owner = value;
            RefreshWorldRegistration(true);
        }
    }
    // Track applied upgrades by id/name
    public HashSet<string> appliedUpgrades = new HashSet<string>();
    // Currently assigned labor type for this improvement (null/default = Unskilled)
    public LaborTypeData currentLaborType;
    // Track instantiated child parts so we don't duplicate them
    public List<GameObject> attachedParts = new List<GameObject>();

    // Runtime list of units stored inside this improvement (shelter)
    public List<BaseUnit> storedUnits = new List<BaseUnit>();
    public int PlanetIndex => planetIndex;

    internal static HashSet<ImprovementInstance> GetActiveAuraSources(int planetIndex) =>
        activeInstancesByPlanet.TryGetValue(planetIndex, out var instances) ? instances : noActiveInstances;

    private void SetPlanetIndex(int value)
    {
        if (planetIndex == value) return;
        bool shouldRegister = registeredAsAuraSource || isActiveAndEnabled;
        if (registeredAsAuraSource) UnregisterAuraSource();
        planetIndex = value;
        if (shouldRegister) RegisterAuraSource();
    }

    private void RegisterAuraSource()
    {
        if (registeredAsAuraSource) return;
        if (!activeInstancesByPlanet.TryGetValue(planetIndex, out var instances))
            activeInstancesByPlanet.Add(planetIndex, instances = new HashSet<ImprovementInstance>());
        instances.Add(this);
        registeredAsAuraSource = true;
        RefreshWorldRegistration(true);
    }

    /// <summary>
    /// Keeps the spatial index and aura registry in step with this improvement's tile, planet,
    /// owner, data and upgrades. Only improvements that can emit an aura become aura emitters.
    /// </summary>
    internal void RefreshWorldRegistration(bool contentChanged)
    {
        if (!Application.isPlaying) return;
        WorldSpatialIndex.Improvements.Set(this, registeredAsAuraSource ? planetIndex : -1, _tileIndex);
        AuraSystem.RefreshImprovementEmitter(this, registeredAsAuraSource, contentChanged);
    }

    /// <summary>Largest radius among this improvement's possible auras, or -1 when it has none.</summary>
    internal int ComputePotentialAuraRadius()
    {
        int radius = -1;
        AuraSystem.AccumulateMaxRadius(data != null ? data.auraBonuses : null, ref radius);
        foreach (var upgrade in EnumerateAppliedUpgrades())
            AuraSystem.AccumulateMaxRadius(upgrade?.auraBonuses, ref radius);
        return radius;
    }

    private void UnregisterAuraSource()
    {
        if (!registeredAsAuraSource) return;
        if (activeInstancesByPlanet.TryGetValue(planetIndex, out var instances))
        {
            instances.Remove(this);
            if (instances.Count == 0) activeInstancesByPlanet.Remove(planetIndex);
        }
        registeredAsAuraSource = false;
        RefreshWorldRegistration(true);
    }

    [Header("Fort Runtime")]
    [SerializeField] private int currentFortHitPoints = -1;
    [SerializeField] private bool fortNeutralized = false;
    [SerializeField] private int fortAttacksRemainingThisTurn = -1;

    /// <summary>
    /// Returns true if this improvement (or any applied upgrade) grants Zone of Control on adjacent tiles.
    /// </summary>
    public bool GrantsZoneOfControl()
    {
        if (data != null && data.grantsZoneOfControl) return true;
        if (appliedUpgrades != null && data?.availableUpgrades != null)
        {
            foreach (var up in data.availableUpgrades)
            {
                if (up == null) continue;
                string key = !string.IsNullOrEmpty(up.upgradeId) ? up.upgradeId : up.upgradeName;
                if (appliedUpgrades.Contains(key) && up.grantsZoneOfControl) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Returns true if this improvement (or any applied upgrade) blocks enemy Zone of Control on this tile.
    /// </summary>
    public bool BlocksZoneOfControl()
    {
        if (data != null && data.blocksZoneOfControl) return true;
        if (appliedUpgrades != null && data?.availableUpgrades != null)
        {
            foreach (var up in data.availableUpgrades)
            {
                if (up == null) continue;
                string key = !string.IsNullOrEmpty(up.upgradeId) ? up.upgradeId : up.upgradeName;
                if (appliedUpgrades.Contains(key) && up.blocksZoneOfControl) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Compute current shelter capacity: base data.shelterCapacity plus any applied upgrade bonuses.
    /// </summary>
    public int GetShelterCapacity()
    {
        int cap = 0;
        if (data != null) cap += data.shelterCapacity;
        if (appliedUpgrades != null && data != null && data.availableUpgrades != null)
        {
            foreach (var up in data.availableUpgrades)
            {
                if (up == null) continue;
                string key = !string.IsNullOrEmpty(up.upgradeId) ? up.upgradeId : up.upgradeName;
                if (appliedUpgrades.Contains(key))
                {
                    cap += up.additionalShelterCapacity;
                }
            }
        }
        return Mathf.Max(0, cap);
    }

    public List<SpecialistSlotDefinition> GetActiveRuralSpecialistSlots()
    {
        List<SpecialistSlotDefinition> result = new List<SpecialistSlotDefinition>();

        if (data != null && data.ruralSpecialistSlots != null)
        {
            foreach (var slot in data.ruralSpecialistSlots)
                if (slot != null) result.Add(slot);
        }

        foreach (var upgrade in EnumerateAppliedUpgrades())
        {
            if (upgrade == null || upgrade.addedRuralSpecialistSlots == null)
                continue;

            foreach (var slot in upgrade.addedRuralSpecialistSlots)
                if (slot != null) result.Add(slot);
        }

        return result;
    }

    public bool IsFort => data != null && data.isFort;
    public bool IsFortNeutralized => IsFort && fortNeutralized;
    public int CurrentFortHitPoints => IsFort ? Mathf.Max(0, currentFortHitPoints) : 0;

    public int GetFortMaxHitPoints()
    {
        if (!IsFort) return 0;
        int hp = Mathf.Max(1, data.fortHitPoints);
        foreach (var upgrade in EnumerateAppliedUpgrades())
            hp += upgrade.additionalFortHitPoints;
        return Mathf.Max(1, hp);
    }

    public int GetFortAttack()
    {
        if (!IsFort || fortNeutralized) return 0;
        float attack = Mathf.Max(0, data.fortAttack);
        float pct = 0f;
        foreach (var upgrade in EnumerateAppliedUpgrades())
        {
            attack += upgrade.fortAttackAdd;
            pct += upgrade.fortAttackPct;
        }
        return Mathf.Max(0, Mathf.RoundToInt(attack * (1f + pct)));
    }

    public int GetFortDefense()
    {
        if (!IsFort) return 0;
        float defense = Mathf.Max(0, data.fortDefense);
        float pct = 0f;
        foreach (var upgrade in EnumerateAppliedUpgrades())
        {
            defense += upgrade.fortDefenseAdd;
            pct += upgrade.fortDefensePct;
        }
        return Mathf.Max(0, Mathf.RoundToInt(defense * (1f + pct)));
    }

    public int ApplyFortDamage(int incomingDamage)
    {
        if (!IsFort || incomingDamage <= 0 || fortNeutralized) return 0;
        EnsureFortRuntimeInitialized();
        int mitigatedDamage = Mathf.Max(1, incomingDamage - GetFortDefense());
        currentFortHitPoints = Mathf.Max(0, currentFortHitPoints - mitigatedDamage);
        if (currentFortHitPoints <= 0)
            NeutralizeFort();
        return mitigatedDamage;
    }

    public void RepairFort(int amount)
    {
        if (!IsFort || amount <= 0) return;
        EnsureFortRuntimeInitialized();
        currentFortHitPoints = Mathf.Min(GetFortMaxHitPoints(), currentFortHitPoints + amount);
        if (currentFortHitPoints > 0)
            fortNeutralized = false;
    }

    public void ResetFortAttacksForTurn()
    {
        if (!IsFort) return;
        fortAttacksRemainingThisTurn = fortNeutralized ? 0 : Mathf.Max(1, data.fortAttacksPerTurn);
    }

    private void NeutralizeFort()
    {
        fortNeutralized = true;
        fortAttacksRemainingThisTurn = 0;
        if (storedUnits == null || storedUnits.Count == 0) return;

        var unitsToUnstore = storedUnits.ToArray();
        foreach (var unit in unitsToUnstore)
            TryUnstoreUnit(unit);
    }

    private void EnsureFortRuntimeInitialized()
    {
        if (!IsFort) return;
        int maxHp = GetFortMaxHitPoints();
        if (currentFortHitPoints < 0)
            currentFortHitPoints = maxHp;
        else if (currentFortHitPoints > maxHp)
            currentFortHitPoints = maxHp;

        if (fortAttacksRemainingThisTurn < 0)
            ResetFortAttacksForTurn();
    }

    /// <summary>Output multiplier from the currently assigned labor type (1.0 if none assigned).</summary>
    public float GetLaborOutputMultiplier() => currentLaborType != null ? currentLaborType.outputMultiplier : 1f;

    /// <summary>Flat per-turn gold upkeep charged by the currently assigned labor type.</summary>
    public int GetLaborGoldUpkeepPerTurn() => currentLaborType != null ? Mathf.Max(0, currentLaborType.goldUpkeepPerTurn) : 0;

    public IEnumerable<ImprovementUpgradeData> EnumerateAppliedUpgrades()
    {
        if (appliedUpgrades == null || data?.availableUpgrades == null)
            yield break;

        foreach (var upgrade in data.availableUpgrades)
        {
            if (upgrade == null) continue;
            string key = !string.IsNullOrEmpty(upgrade.upgradeId) ? upgrade.upgradeId : upgrade.upgradeName;
            if (!string.IsNullOrEmpty(key) && appliedUpgrades.Contains(key))
                yield return upgrade;
        }
    }

    /// <summary>Combined chance-of-damage reduction (0-1) from this improvement's base data plus any applied upgrades, for the given disaster type.</summary>
    public float GetDisasterChanceReduction(NaturalDisasterType type)
    {
        float reduction = data != null ? data.GetDisasterChanceReductionPct(type) : 0f;
        foreach (var upgrade in EnumerateAppliedUpgrades())
            if (upgrade != null) reduction += upgrade.GetDisasterChanceReductionPct(type);
        return Mathf.Clamp01(reduction);
    }

    /// <summary>Combined damage reduction (0-1) from this improvement's base data plus any applied upgrades, for the given disaster type.</summary>
    public float GetDisasterDamageReduction(NaturalDisasterType type)
    {
        float reduction = data != null ? data.GetDisasterDamageReductionPct(type) : 0f;
        foreach (var upgrade in EnumerateAppliedUpgrades())
            if (upgrade != null) reduction += upgrade.GetDisasterDamageReductionPct(type);
        return Mathf.Clamp01(reduction);
    }

    public IEnumerable<UnitAuraBonus> EnumerateOwnedAuraBonuses()
    {
        if (data?.auraBonuses != null)
            foreach (var aura in data.auraBonuses)
                if (aura != null) yield return aura;

        foreach (var upgrade in EnumerateAppliedUpgrades())
            if (upgrade?.auraBonuses != null)
                foreach (var aura in upgrade.auraBonuses)
                    if (aura != null) yield return aura;
    }

    public IEnumerable<ResourceCost> EnumerateResourceProductionPerTurn()
    {
        if (data?.resourceProductionPerTurn != null)
            foreach (var resourceYield in data.resourceProductionPerTurn)
                if (resourceYield != null) yield return resourceYield;

        foreach (var upgrade in EnumerateAppliedUpgrades())
            if (upgrade?.resourceProductionPerTurn != null)
                foreach (var resourceYield in upgrade.resourceProductionPerTurn)
                    if (resourceYield != null) yield return resourceYield;
    }

    public float GetEmpireYieldModifier(EmpireYieldType yieldType)
    {
        float total = 0f;
        if (data != null)
        {
            total += yieldType switch
            {
                EmpireYieldType.Food => data.empireFoodModifier,
                EmpireYieldType.Production => data.empireProductionModifier,
                EmpireYieldType.Gold => data.empireGoldModifier,
                EmpireYieldType.Science => data.empireScienceModifier,
                EmpireYieldType.Culture => data.empireCultureModifier,
                EmpireYieldType.Faith => data.empireFaithModifier,
                EmpireYieldType.PolicyPoints => data.empirePolicyPointsModifier,
                _ => 0f,
            };
        }

        foreach (var upgrade in EnumerateAppliedUpgrades())
        {
            total += yieldType switch
            {
                EmpireYieldType.Food => upgrade?.empireFoodModifier ?? 0f,
                EmpireYieldType.Production => upgrade?.empireProductionModifier ?? 0f,
                EmpireYieldType.Gold => upgrade?.empireGoldModifier ?? 0f,
                EmpireYieldType.Science => upgrade?.empireScienceModifier ?? 0f,
                EmpireYieldType.Culture => upgrade?.empireCultureModifier ?? 0f,
                EmpireYieldType.Faith => upgrade?.empireFaithModifier ?? 0f,
                EmpireYieldType.PolicyPoints => upgrade?.empirePolicyPointsModifier ?? 0f,
                _ => 0f,
            };
        }

        return total;
    }

    public bool AuraCanAffect(BaseUnit target, UnitAuraBonus aura)
    {
        if (target == null || aura == null) return false;
        if (owner == null || target.owner == null) return false;

        switch (aura.targetRelationship)
        {
            case UnitAuraTargetRelationship.SameCivilization:
                if (target.owner != owner) return false;
                break;
            case UnitAuraTargetRelationship.Friendly:
                if (target.owner != owner)
                {
                    var state = DiplomacyManager.Instance != null
                        ? DiplomacyManager.Instance.GetRelationship(owner, target.owner)
                        : (owner.relations != null && owner.relations.TryGetValue(target.owner, out var rel) ? rel : DiplomaticState.Peace);
                    if (state == DiplomaticState.War) return false;
                }
                break;
            case UnitAuraTargetRelationship.Enemy:
                if (target.owner == null || target.owner == owner) return false;
                {
                    var state = DiplomacyManager.Instance != null
                        ? DiplomacyManager.Instance.GetRelationship(owner, target.owner)
                        : (owner.relations != null && owner.relations.TryGetValue(target.owner, out var rel) ? rel : DiplomaticState.Peace);
                    if (state != DiplomaticState.War) return false;
                }
                break;
        }

        return Civilization.MatchesCombatBonusOpponent(target, aura.targetCombatUnit, aura.targetWorkerUnit, aura.useTargetUnitCategoryFilter, aura.targetUnitCategory);
    }

    // Runtime click handling / tile awareness (consolidated from ImprovementClickHandler)
    private int planetIndex = -1;
    private TileSystem eventTileSystem;

    /// <summary>
    /// Initialize runtime state for this instantiated improvement.
    /// Also prepares the instance to receive tile-click events.
    /// </summary>
    public void Initialize(int tileIndex, ImprovementData data, int planetIndex = -1)
    {
        this.tileIndex = tileIndex;
        this.data = data;
        SetPlanetIndex(planetIndex);
        RefreshWorldRegistration(true);
        EnsureFortRuntimeInitialized();
        if (currentLaborType == null && data != null && data.usesLaborTypes)
            currentLaborType = ImprovementManager.Instance != null ? ImprovementManager.Instance.GetDefaultLaborType() : null;
        // Create a world-space label (icon) above the improvement if a prefab is configured
        try
        {
            var mgr = ImprovementManager.Instance;
            if (mgr.improvementLabelPrefab != null)
            {
                // Prefer a dedicated label anchor if the improvement prefab provides one
                Transform anchor = this.transform.Find("LabelAnchor") ?? this.transform.Find("labelAnchor") ?? this.transform;
                var labelGO = Instantiate(mgr.improvementLabelPrefab, anchor.position, anchor.rotation);
                labelGO.transform.SetParent(anchor, true);
                var ul = labelGO.GetComponent<UnitLabel>();
                if (ul != null)
                {
                    ul.Initialize(anchor, data.improvementName, owner != null && owner.civData != null ? owner.civData.civName : "", 0, 0);
                    ul.SetIcon(data != null ? data.GetIcon(owner) : null);
                }
            }
        }
        catch { }
    }

    public Vector3 GetPlacementRootWorldPosition()
    {
        if (placementRoot != null)
            return placementRoot.position;

        return transform.TransformPoint(placementRootLocalPosition);
    }

    /// <summary>
    /// Store a unit inside this improvement (shelter). The unit will be removed from tile occupancy
    /// and deactivated until unstored. Returns true on success.
    /// </summary>
    public bool StoreUnit(BaseUnit unit)
    {
        if (unit == null || data == null || !data.isShelter) return false;
        if (IsFortNeutralized) return false;
        // Only owner units may be stored
        if (this.owner != null && unit.owner != this.owner) return false;
        if (storedUnits == null) storedUnits = new List<BaseUnit>();
        if (storedUnits.Contains(unit)) return false;

        // Only allow storing units that are currently on this tile
        if (unit.currentTileIndex != tileIndex) return false;

        // Enforce capacity
        int cap = GetShelterCapacity();
        if (cap <= 0) return false;
        if (storedUnits.Count >= cap) return false;

        var occ = TileOccupancyManager.GetForPlanet(unit.planetIndex) ?? TileOccupancyManager.Instance;
        if (occ != null)
        {
            occ.ClearOccupant(tileIndex, TileLayer.Surface);
        }

        unit.isStored = true;
        unit.storedInImprovement = this;
        unit.currentTileIndex = -1;
        // Hide the unit visually while stored
        unit.gameObject.SetActive(false);

        storedUnits.Add(unit);
        return true;
    }

    /// <summary>
    /// Try to unstore the given unit back to an adjacent free tile (or the improvement tile if free).
    /// Returns true if successfully unstored.
    /// </summary>
    public bool TryUnstoreUnit(BaseUnit unit)
    {
        if (unit == null || storedUnits == null || !storedUnits.Contains(unit)) return false;
        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        var occ = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;

        // First try the improvement tile itself
        if (occ != null && occ.GetOccupantObject(tileIndex, TileLayer.Surface) == null)
        {
            return UnstoreToTile(unit, tileIndex);
        }

        // Try neighbors
        if (ts != null)
        {
            var neighbors = ts.GetNeighbors(tileIndex);
            if (neighbors != null)
            {
                foreach (var n in neighbors)
                {
                    if (n < 0) continue;
                    var td = ts.GetTileData(n);
                    if (td == null || !td.isPassable) continue;
                    if (occ != null && occ.GetOccupantObject(n, TileLayer.Surface) != null) continue;
                    return UnstoreToTile(unit, n);
                }
            }
        }

        return false; // no free tile found
    }

    private bool UnstoreToTile(BaseUnit unit, int tile)
    {
        if (unit == null) return false;
        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        var occ = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;

        // Place unit at tile center
        if (ts != null)
        {
            Vector3 pos = ts.GetTileSurfacePosition(tile);
            unit.transform.position = pos;
        }

        unit.currentTileIndex = tile;
        try { unit.RegisterToRegistry(); } catch { }
        if (occ != null)
            occ.SetOccupant(tile, unit.gameObject, TileLayer.Surface);

        unit.gameObject.SetActive(true);
        unit.isStored = false;
        unit.storedInImprovement = null;

        storedUnits.Remove(unit);
        return true;
    }

    private void OnEnable()
    {
        if (planetIndex < 0)
        {
            if (owner != null && owner.ownedTilesByPlanet != null && owner.ownedTilesByPlanet.Count > 0)
            {
                SetPlanetIndex(owner.ownedTilesByPlanet.Keys.First());
            }
            else
            {
                SetPlanetIndex(GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : 0);
            }
        }
        RegisterAuraSource();
        eventTileSystem = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        if (eventTileSystem != null)
        {
            eventTileSystem.OnTileClicked += HandleTileClicked;
        }
        TradeNetworkManager.Instance?.RegisterOrUpdateImprovementNode(this);
    }

    private void OnDisable()
    {
        if (!gameObject.activeInHierarchy)
            UnregisterAuraSource();
        if (eventTileSystem != null)
        {
            eventTileSystem.OnTileClicked -= HandleTileClicked;
        }
        TradeNetworkManager.Instance?.RebuildRegistry();
        eventTileSystem = null;
    }

    private void OnDestroy() => UnregisterAuraSource();

    private bool HandleTileClicked(int clickedTileIndex, Vector3 worldPos)
    {
        if (clickedTileIndex != tileIndex) return false;
        if (InputManager.Instance != null && InputManager.Instance.IsPointerOverUI()) return false;
        if (data == null || tileIndex < 0) return false;

        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        var tileData = ts != null ? ts.GetTileData(tileIndex) : null;
        var civOwner = this.owner ?? tileData?.improvementOwner;
        // Only the player's own improvements can be managed.
        if (civOwner == null || !civOwner.isPlayerControlled) return false;

        if (ImprovementManager.Instance == null)
        {
            Debug.LogError($"[ImprovementInstance] No ImprovementManager is active, so '{data.improvementName}' on tile {tileIndex} cannot be managed.", this);
            return false;
        }
        // The manager reports a missing panel itself.
        var upgradeUI = ImprovementManager.Instance.ResolveUpgradeUI();
        if (upgradeUI == null) return false;

        // Hide the unit info panel (if visible) so the upgrade panel is not obscured.
        if (UIManager.Instance != null)
            UIManager.Instance.HideUnitInfoPanel();
        return upgradeUI.ShowUpgradePanel(data, tileIndex, civOwner, planetIndex);
    }

    public bool HasApplied(string idOrName)
    {
        if (string.IsNullOrEmpty(idOrName)) return false;
        return appliedUpgrades.Contains(idOrName);
    }

    public void MarkApplied(string idOrName)
    {
        if (string.IsNullOrEmpty(idOrName)) return;
        appliedUpgrades.Add(idOrName);
        RefreshWorldRegistration(true);
    }

    public void MarkRemoved(string idOrName)
    {
        if (string.IsNullOrEmpty(idOrName)) return;
        appliedUpgrades.Remove(idOrName);
        RefreshWorldRegistration(true);
    }
}
