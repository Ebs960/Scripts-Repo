using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TMPro;
using GameCombat;

/// <summary>
/// Base abstract class for all units (CombatUnit, WorkerUnit).
/// Contains shared functionality: equipment, movement, health, animations, projectiles.
/// 
/// Architecture:
/// - BaseUnit handles common systems (equipment, movement, damage, animations)
/// - CombatUnit adds: fatigue, formations, battle system
/// - WorkerUnit adds: work points, building, foraging, city founding
/// </summary>
[RequireComponent(typeof(Animator))]
public abstract class BaseUnit : MonoBehaviour
{
    [Header("UI Anchors")]
    [Tooltip("Optional: Assign a child transform to control where the unit label appears. If not set, defaults to the unit root.")]
    [SerializeField] protected Transform labelAnchor;
    #region Equipment Fields
    
    [Header("Equipment Attachment Points")]
    [Tooltip("Transform where weapons will be attached")]
    public Transform weaponHolder;
    [Tooltip("Transform where projectile/ranged weapon visuals will be attached")]
    public Transform projectileWeaponHolder;
    [Header("Projectile Holders")]
    [Tooltip("Off-hand holder for temporary arrow/ammo visuals before they are nocked/loaded.")]
    [SerializeField] protected Transform projectileHandHolder;
    [Tooltip("Transform where shields will be attached")]
    public Transform shieldHolder;
    [Tooltip("Transform where miscellaneous items will be attached")]
    public Transform miscHolder;

    [Header("Equipped Items")]
    [SerializeField] protected EquipmentData _equippedWeapon;
    [SerializeField] protected EquipmentData _equippedProjectileWeapon;
    [SerializeField] protected EquipmentData _equippedShield;
    [SerializeField] protected EquipmentData _equippedArmor;
    [SerializeField] protected EquipmentData _equippedMiscellaneous;
    [SerializeField] protected EquipmentData _equippedTool;

    [Header("Editor Equipment")]
    [Tooltip("If true, changing equipment in the Inspector will update visuals immediately in Edit mode.")]
    [SerializeField] protected bool updateEquipmentInEditor = true;
    [Tooltip("Culture used to preview equipment when this unit has no owner in Edit mode.")]
    [SerializeField] private CultureGroup equipmentPreviewCulture;

    protected CultureGroup? EquipmentVisualCulture =>
        owner != null && owner.civData != null ? owner.civData.cultureGroup :
        Application.isPlaying ? (CultureGroup?)null : equipmentPreviewCulture;

    [Header("Active Projectile")]
    [Tooltip("The projectile type this unit will use when firing ranged weapons")]
    [SerializeField] protected ProjectileData _activeProjectile;

    protected GameObject currentProjectileWeaponVisual;
    protected GameObject currentLoadedProjectileVisual;
    protected EquipmentData currentLoadedProjectileWeapon;
    protected ProjectileData currentLoadedProjectileData;

    // Track instantiated equipment GameObjects
    protected Dictionary<EquipmentType, GameObject> equippedItemObjects = new Dictionary<EquipmentType, GameObject>();

    // Multi-soldier group (populated at runtime when soldierCount > 1)
    protected SoldierGroup soldierGroup;

    // Backwards-compatible equipped reference and abilities
    public EquipmentData equipped { get; protected set; }
    public List<Ability> unlockedAbilities { get; protected set; } = new List<Ability>();
    [System.NonSerialized] private readonly List<Ability> equipmentGrantedAbilities = new List<Ability>();
    public IReadOnlyList<Ability> EquipmentGrantedAbilities => equipmentGrantedAbilities;

    protected IEnumerable<Ability> EffectiveAbilities
    {
        get
        {
            if (unlockedAbilities != null)
                foreach (var ability in unlockedAbilities) if (ability != null) yield return ability;
            foreach (var ability in equipmentGrantedAbilities) if (ability != null) yield return ability;
        }
    }
    
    public event System.Action OnEquipmentChanged;

    /// <summary>
    /// Invoke the OnEquipmentChanged event (protected so subclasses can call it)
    /// </summary>
    protected void RaiseEquipmentChanged()
    {
        NotifyCombatModifierSourcesChanged();
        OnEquipmentChanged?.Invoke();
        RefreshVisionAfterEquipmentChanged();
    }

    #endregion

    /// <summary>
    /// Unified attack entry point for all unit types. Subclasses should override
    /// to route to their specialized attack implementations (melee/ranged, worker/combat).
    /// External callers can call this method without needing to know the concrete unit type.
    /// </summary>
    public virtual void Attack(BaseUnit target)
    {
        Debug.LogWarning($"[BaseUnit] Attack(BaseUnit) not overridden on {GetType().Name} (target={target?.GetType().Name})");
    }

    public virtual void ApplyBattleHealth(int finalHealth)
    {
        int oldHealth = currentHealth;
        currentHealth = Mathf.Clamp(finalHealth, 0, MaxHealth);
        try { GameEventManager.Instance?.RaiseHealthChanged(this, oldHealth, currentHealth, MaxHealth); } catch { }
        UpdateUnitLabel();
    }

    private bool battleDeathHandled;

    /// <summary>Runs normal campaign death cleanup exactly once for a tactical casualty.</summary>
    public virtual void KillFromBattle(BaseUnit killer = null)
    {
        if (battleDeathHandled) return;
        battleDeathHandled = true;
        if (currentHealth <= 0) currentHealth = 1;
        ApplyDamage(currentHealth, killer, false);
    }

    public virtual void ApplyBattleExperience(int experience)
    {
    }

    public virtual void MarkCampaignActionConsumedByBattle()
    {
        TryConsumeAttackPoint();
    }

    public virtual void ClearCampaignOrdersForBattle()
    {
        moveOrderPath = null;
        moveOrderNextStep = 0;
        try { UnitMovementController.Instance?.StopMoveForUnit(this); } catch { }
        UpdateWalkingState(false);
    }

    #region Core Unit Fields

    [Header("Unit UI")]
    [SerializeField] protected GameObject unitLabelPrefab;
    protected UnitLabel unitLabelInstance;
    [Header("Popup Settings")]
    [SerializeField]
    [Tooltip("Vertical offset above unit for popup")]
    private float healthPopupVerticalOffset = 1.5f;
    [SerializeField]
    [Tooltip("Rise distance for popup animation")]
    private float healthPopupRiseDistance = 1.5f;
    [SerializeField]
    [Tooltip("Duration of popup animation in seconds")]
    private float healthPopupDuration = 0.7f;
    [SerializeField]
    [Tooltip("Scale applied to floating health/damage popups")]
    private float healthPopupScale = 1.2f;
    [SerializeField]
    [Tooltip("Font size used for floating health/damage popups")]
    private float healthPopupFontSize = 7f;
    private static readonly Color DamagePopupColor = new Color(0.9f, 0.2f, 0.2f, 1f);
    private static readonly Color HealPopupColor = new Color(0.2f, 0.9f, 0.2f, 1f);
    private static readonly Color HealthPopupOutlineColor = new Color(0f, 0f, 0f, 0.9f);

    [Header("Weather")]
    [Tooltip("If true, this unit takes weather attrition in severe seasons")]
    public bool takesWeatherDamage = true;

    protected const float MosquitoDamagePercent = 0.33f;

    [Header("Action Points")]
    [Tooltip("How many attacks/actions this unit can perform per turn.")]
    [SerializeField]
    protected int attackPointsPerTurn = 1;

    [System.NonSerialized]
    protected int currentAttackPoints = 0;

    public int CurrentAttackPoints => currentAttackPoints;

    public bool HasAttackPoints() => currentAttackPoints > 0;

    public bool TryConsumeAttackPoint()
    {
        int oldAttackPoints = currentAttackPoints;
        if (currentAttackPoints <= 0) return false;
        currentAttackPoints = Mathf.Max(0, currentAttackPoints - 1);
        var cu = this as CombatUnit;
        if (cu != null)
        {
            cu.RecordTurnAction();
            if (currentAttackPoints <= 0) cu.ConsumeAction();
        }
        try { GameEventManager.Instance?.RaiseAttackPointsChanged(this, oldAttackPoints, currentAttackPoints, MaxAttackPoints); } catch { }
        return true;
    }

    public virtual void ResetAttackPointsForNewTurn()
    {
        int oldAttackPoints = currentAttackPoints;
        currentAttackPoints = ApplyResourceUpkeepToTurnPoints(attackPointsPerTurn);
        hasUsedSpaceReactionThisTurn = false;
        try { GameEventManager.Instance?.RaiseAttackPointsChanged(this, oldAttackPoints, currentAttackPoints, MaxAttackPoints); } catch { }
    }

    // Public accessor for the per-turn max AP (configurable per-unit via data assets)
    public int MaxAttackPoints => attackPointsPerTurn;

    // Core references
    protected HexGrid grid;
    protected PlanetGenerator planet;
    protected Animator animator;

    // Runtime state
    private Civilization _owner;
    public Civilization owner
    {
        get => _owner;
        protected set
        {
            if (ReferenceEquals(_owner, value)) return;
            var previousOwner = _owner;
            _owner = value;
            if (!ReferenceEquals(previousOwner, null)) CampaignArmyService.MarkMembershipChanged(previousOwner);
            if (!ReferenceEquals(value, null)) CampaignArmyService.MarkMembershipChanged(value);
            NotifyCombatModifierSourcesChanged();
        }
    }
    [Tooltip("Runtime/saveable provenance for units spawned or defected during a crisis.")]
    public CrisisActorTag crisisActorTags;
    [Tooltip("Original owner before a crisis defection; -1 when not applicable.")]
    public int crisisOriginalOwnerCivIndex = -1;

    /// <summary>Transfers an existing unit without reinitialising its data or erasing crisis identity.</summary>
    public void TransferOwnership(Civilization newOwner)
    {
        if (owner == newOwner) return;
        if (this is CombatUnit combat)
        {
            owner?.combatUnits?.Remove(combat);
            if (newOwner != null && !newOwner.combatUnits.Contains(combat)) newOwner.combatUnits.Add(combat);
        }
        owner = newOwner;
        UpdateEquipmentVisuals();
    }
    // Single source of truth for queued movement: full path and cursor.
    [System.NonSerialized] public System.Collections.Generic.List<int> moveOrderPath = null;
    [System.NonSerialized] public int moveOrderNextStep = 0;
    [System.NonSerialized] private bool isFortified = false;
    public int currentHealth { get; protected set; }

    [SerializeField, UnityEngine.Serialization.FormerlySerializedAs("currentTileIndex")]
    private int _currentTileIndex = -1;

    /// <summary>
    /// Tile this unit stands on, or -1 when off-map. Assigning it keeps the world spatial index,
    /// aura registry and cached modifiers in step, so callers never update those by hand.
    /// </summary>
    public int currentTileIndex
    {
        get => _currentTileIndex;
        set
        {
            if (_currentTileIndex == value && spatialTileAssigned) return;
            _currentTileIndex = value;
            spatialTileAssigned = true;
            OnSpatialLocationChanged();
        }
    }
    public TileLayer currentLayer = TileLayer.Surface;

    [Header("Space Hex Location")]
    public SpaceLocation spaceLocation = SpaceLocation.OnSurface(-1, -1);
    public int spaceMovementPointsPerTurn = 3;
    public int currentSpaceMovementPoints = 3;
    public int currentSpaceTileIndex = -1;
    public List<int> queuedSpacePath = new List<int>();
    public int queuedSpacePathCursor = 0;
    public int spaceVisionRange = 2;
    public int spaceReconRange = 5;
    public bool canPerformSpaceRecon = false;
    public int reconActionCost = 1;
    public int spaceFleetId = -1;
    public bool isPackedInSpaceFleet = false;
    public bool hasUsedSpaceReactionThisTurn = false;

    [Tooltip("Which planet this unit belongs to (multi-planet gameplay).")]
    [SerializeField, UnityEngine.Serialization.FormerlySerializedAs("planetIndex")]
    private int _planetIndex = -1;

    public int planetIndex
    {
        get => _planetIndex;
        set
        {
            if (_planetIndex == value) return;
            _planetIndex = value;
            OnSpatialLocationChanged();
        }
    }

    #region World Index And Cache Maintenance

    // A prefab can carry a stale serialized tile, so a unit is only indexed once runtime code
    // has assigned its tile.
    [System.NonSerialized] private bool spatialTileAssigned;
    [System.NonSerialized] private bool spatialRetired;
    [System.NonSerialized] private int combatModifierLocalVersion = 1;
    [System.NonSerialized] internal int auraEmitterRadius = -1;

    /// <summary>True while this unit is present in <see cref="WorldSpatialIndex.Units"/>.</summary>
    internal bool IsSpatiallyIndexed => spatialTileAssigned && !spatialRetired;

    /// <summary>Changes whenever this unit's own combat-modifier inputs change.</summary>
    protected int CombatModifierLocalVersion => combatModifierLocalVersion;

    /// <summary>Raised when the unit's tile or planet changes (after indexes are updated).</summary>
    public static event System.Action<BaseUnit> OnUnitLocationChanged;

    /// <summary>
    /// Changes whenever any unit's combat-relevant state changes (position, equipment, abilities,
    /// status effects, fatigue, fortification, upkeep, level). Aggregates built from several units,
    /// such as army or civilization strength, compare it to know when to rebuild.
    /// </summary>
    public static int CombatStateVersion { get; private set; }

    public static void MarkCombatStateChanged()
    {
        unchecked { CombatStateVersion++; }
    }

    private void OnSpatialLocationChanged()
    {
        MarkCombatStateChanged();
        unchecked { combatModifierLocalVersion++; }
        auraCacheValid = false;
        if (!spatialTileAssigned || spatialRetired || !Application.isPlaying) return;

        WorldSpatialIndex.Units.Set(this, _planetIndex, _currentTileIndex);
        // Ability location filters depend on the tile, so the emitted auras may differ too.
        AuraSystem.RefreshUnitEmitter(this, true);
        OnUnitLocationChanged?.Invoke(this);
    }

    /// <summary>
    /// Call after anything that feeds this unit's persistent combat modifiers or auras changes:
    /// equipment, abilities, status effects, unit data, formation or owner.
    /// </summary>
    protected internal void NotifyCombatModifierSourcesChanged()
    {
        MarkCombatStateChanged();
        unchecked { combatModifierLocalVersion++; }
        auraCacheValid = false;
        AuraSystem.RefreshUnitEmitter(this, true);
    }

    /// <summary>Removes the unit from world indexes permanently (death or destruction).</summary>
    protected void RetireFromWorldIndexes()
    {
        if (spatialRetired) return;
        spatialRetired = true;
        AuraSystem.RemoveUnit(this);
        WorldSpatialIndex.Units.Remove(this);
        if (!ReferenceEquals(_owner, null)) CampaignArmyService.MarkMembershipChanged(_owner);
        OnUnitLocationChanged?.Invoke(this);
    }

    /// <summary>Stamp identifying the inputs a cached modifier aggregate was built from.</summary>
    protected struct CombatCacheStamp
    {
        public bool valid;
        public int local;
        public int world;
        public int civ;
    }

    protected bool IsCombatCacheCurrent(in CombatCacheStamp stamp)
    {
        if (!stamp.valid || !SimulationCacheEpoch.CombatCachingEnabled
            || stamp.local != combatModifierLocalVersion
            || stamp.world != SimulationCacheEpoch.World
            || stamp.civ != (_owner != null ? _owner.CombatModifierVersion : 0))
        {
            SimulationCacheEpoch.CombatCacheMisses++;
            return false;
        }
        SimulationCacheEpoch.CombatCacheHits++;
        return true;
    }

    [System.NonSerialized] private int cachedSightRange;
    [System.NonSerialized] private bool cachedSightRangeInOrbit;
    [System.NonSerialized] private CombatCacheStamp cachedSightRangeStamp;

    /// <summary>Sight range remembered by the vision system, valid while this unit's inputs are unchanged.</summary>
    internal bool TryGetCachedSightRange(out int range)
    {
        range = cachedSightRange;
        return cachedSightRangeInOrbit == IsInOrbit && IsCombatCacheCurrent(cachedSightRangeStamp);
    }

    internal void StoreCachedSightRange(int range)
    {
        cachedSightRange = range;
        cachedSightRangeInOrbit = IsInOrbit;
        StampCombatCache(ref cachedSightRangeStamp);
    }

    protected void StampCombatCache(ref CombatCacheStamp stamp)
    {
        stamp.valid = true;
        stamp.local = combatModifierLocalVersion;
        stamp.world = SimulationCacheEpoch.World;
        stamp.civ = _owner != null ? _owner.CombatModifierVersion : 0;
    }

    #endregion

    /// <summary>
    /// Combat units use this as their army roster order (0 is the campaign representative).
    /// Non-combat units retain the legacy tile-slot meaning.
    /// </summary>
    [System.NonSerialized] private int _stackSlot = -1;
    public int stackSlot
    {
        get => _stackSlot;
        set
        {
            if (_stackSlot == value) return;
            _stackSlot = value;
            // Roster order decides a formation's representative. Ownerless units are on no roster.
            if (this is CombatUnit && !ReferenceEquals(_owner, null)) CampaignArmyService.MarkMembershipChanged(_owner);
        }
    }

    /// <summary>
    /// World-space offset distance per stack slot (units behind the front get offset backward).
    /// </summary>
    private const float STACK_OFFSET_DISTANCE = 1.2f;

    /// <summary>
    /// Apply a positional offset based on this unit's stack slot so stacked units
    /// appear in distinct rows. Slot 0 = tile center, slot 1 = offset back, slot 2 = further back.
    /// The "back" direction is away from the unit's forward facing (or a default direction if none).
    /// </summary>
    public void ApplyStackOffset()
    {
        if (stackSlot <= 0) return; // slot 0 or unassigned = no offset needed

        // Offset along the unit's local backward direction (so rear ranks are behind front)
        Vector3 backDir = -transform.forward;
        // Fallback if forward is zero
        if (backDir.sqrMagnitude < 0.01f) backDir = Vector3.back;

        transform.position += backDir * (stackSlot * STACK_OFFSET_DISTANCE);
    }

    /// <summary>
    /// Snap this unit's world position to its tile center, then re-apply the current stack slot
    /// offset. Call this after stackSlot is changed externally (e.g., stack reorder via UI).
    /// </summary>
    public void SnapToSlotPosition()
    {
        if (currentTileIndex < 0) return;
        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        if (ts == null) return;
        transform.position = ts.GetTileSurfacePosition(currentTileIndex);
        ApplyStackOffset();
    }

    /// <summary>
    /// Register this unit on a tile with stack-aware occupancy.
    /// Finds an available slot, assigns stackSlot, and applies visual offset.
    /// Returns true if successful.
    /// </summary>
    public bool RegisterOnTileStack(int tileIndex, TileLayer layer)
    {
        var occ = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;
        if (occ == null) return false;

        int slot = occ.TryAddToStack(tileIndex, layer, gameObject, 1);
        if (slot < 0) return false;

        stackSlot = slot;
        return true;
    }

    /// <summary>
    /// Unregister this unit from its current tile stack.
    /// </summary>
    public void UnregisterFromTileStack()
    {
        if (currentTileIndex < 0) return;
        var occ = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;
        if (occ != null)
            occ.ClearOccupantById(currentTileIndex, currentLayer, gameObject.GetRuntimeId());
        stackSlot = -1;
    }

    /// <summary>
    /// Get all other members of this unit's campaign group. Combat units resolve through
    /// their army identity; non-combat units retain legacy occupancy lookup behavior.
    /// </summary>
    public List<BaseUnit> GetStackedUnits()
    {
        var result = new List<BaseUnit>();
        if (this is CombatUnit combatUnit)
        {
            var members = CampaignArmyService.GetMembers(combatUnit);
            for (int i = 0; i < members.Count; i++)
                if (members[i] != null && members[i] != combatUnit)
                    result.Add(members[i]);
            return result;
        }

        if (currentTileIndex < 0) return result;
        var occ = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;
        if (occ == null) return result;

        var objects = occ.GetAllOccupantObjects(currentTileIndex, currentLayer);
        int selfId = gameObject.GetRuntimeId();
        foreach (var obj in objects)
        {
            if (obj.GetRuntimeId() == selfId) continue;
            var unit = obj.GetComponent<BaseUnit>();
            if (unit != null) result.Add(unit);
        }
        return result;
    }

    /// <summary>
    /// Returns the front-most (slot 0) unit on this tile, or this unit if alone/front.
    /// Used for damage routing: melee damage hits the front unit first.
    /// </summary>
    public BaseUnit GetFrontUnit()
    {
        if (this is CombatUnit combatUnit)
            return CampaignArmyService.GetRepresentative(combatUnit);

        if (currentTileIndex < 0) return this;
        var occ = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;
        if (occ == null) return this;

        int frontId = occ.GetOccupantIdAtSlot(currentTileIndex, currentLayer, 0);
        if (frontId == 0 || frontId == gameObject.GetRuntimeId()) return this;

        var frontObj = UnitRegistry.GetObject(frontId);
        if (frontObj == null) return this;
        var frontUnit = frontObj.GetComponent<BaseUnit>();
        return frontUnit != null ? frontUnit : this;
    }

    /// <summary>
    /// Split this member from its army onto an adjacent empty tile.
    /// Costs the unit's full turn. The legacy method name is retained for prefab bindings.
    /// </summary>
    public bool Unstack()
    {
        CombatUnit combatUnit = this as CombatUnit;
        CombatUnit formerRepresentative = null;
        if (combatUnit != null)
        {
            if (CampaignArmyService.GetMembers(combatUnit).Count <= 1 || combatUnit.stackSlot <= 0)
                return false;
            formerRepresentative = CampaignArmyService.GetRepresentative(combatUnit);
        }
        else if (stackSlot <= 0)
        {
            return false;
        }
        if (currentTileIndex < 0) return false;

        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        if (ts == null) return false;

        // Find an adjacent empty tile to move to
        int destTile = -1;
        foreach (int neighbor in ts.GetNeighbors(currentTileIndex))
        {
            if (CanMoveTo(neighbor))
            {
                var occ = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;
                if (occ != null && occ.GetOccupantCount(neighbor, currentLayer) == 0)
                {
                    destTile = neighbor;
                    break;
                }
            }
        }

        if (destTile < 0)
        {
            Debug.LogWarning($"[BaseUnit] {name} cannot unstack: no adjacent empty tile.");
            return false;
        }

        // Detach combat units into a new singleton army before claiming their own tile.
        UnregisterFromTileStack();
        if (combatUnit != null)
            CampaignArmyService.CreateSingletonArmy(combatUnit);

        // Register on the new tile
        var occNew = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;
        if (occNew != null)
        {
            int slot = occNew.TryAddToStack(destTile, currentLayer, gameObject, 1);
            stackSlot = slot >= 0 ? slot : 0;
        }

        currentTileIndex = destTile;
        PositionUnitOnSurface(destTile);

        // Consume full turn
        currentMovePoints = 0;
        currentAttackPoints = 0;

        if (formerRepresentative != null)
            CampaignArmyService.RefreshPresentation(formerRepresentative);

        Debug.Log($"[BaseUnit] {name} split into a new army on tile {destTile}");
        return true;
    }
    public float moveSpeed = 2f;
    public bool isMoving { get; set; }
    public bool IsFortified => isFortified;

    // Projectile queueing
    [Header("Projectiles")]
    [Tooltip("If true, projectiles fire via animation event; if false, fire immediately")]
    public bool useAnimationEventForProjectiles = true;
    protected EquipmentData queuedProjectileEquipment;
    protected BaseUnit queuedProjectileTargetUnit;
    protected Vector3 queuedProjectileTargetPosition;
    protected int queuedProjectileDamage = -1;
    protected bool hasQueuedProjectile = false;
    protected bool engagedInMelee = false;

    // Trap immobilization
    [SerializeField, Min(0)] protected int trappedTurnsRemaining = 0;
    public bool IsTrapped => trappedTurnsRemaining > 0;
    public int TrappedTurnsRemaining => trappedTurnsRemaining;
    
    // Winter penalty flag
    public bool hasWinterPenalty { get; set; }

    // Stored state when a unit is placed inside a shelter improvement
    [System.NonSerialized]
    public bool isStored = false;
    [System.NonSerialized]
    public ImprovementInstance storedInImprovement = null;
    [System.NonSerialized]
    public Herd storedInHerd = null;
    [System.NonSerialized]
    public Band StoredInBand = null;
    public bool IsBandGarrisoned => StoredInBand != null;
    #endregion

    #region Status Effects & Fatigue

    [System.NonSerialized]
    protected List<StatusEffect> activeStatusEffects = new List<StatusEffect>();

    /// <summary>Current fatigue (0–100). Rises from actions, reduces attack and defense.</summary>
    [System.NonSerialized]
    public float currentFatigue = 0f;
    public const float MaxFatigue = 100f;

    public IReadOnlyList<StatusEffect> ActiveStatusEffects => activeStatusEffects;

    // ── Status Effect API ──

    public void ApplyStatusEffect(StatusEffectData data, BaseUnit source = null, int durationOverride = -1, float magnitudeMultiplier = 1f)
    {
        if (data == null) return;

        var existing = activeStatusEffects.Find(e => e.data == data);
        if (existing != null)
        {
            switch (data.stacking)
            {
                case StatusEffectStacking.Replace:
                    existing.Cleanup();
                    activeStatusEffects.Remove(existing);
                    break;
                case StatusEffectStacking.Refresh:
                    existing.remainingTurns = durationOverride >= 0 ? durationOverride : data.baseDuration;
                    return;
                case StatusEffectStacking.Stack:
                    existing.magnitude += data.magnitude * Mathf.Max(0f, magnitudeMultiplier);
                    existing.remainingTurns = Mathf.Max(existing.remainingTurns, durationOverride >= 0 ? durationOverride : data.baseDuration);
                    MarkCombatStateChanged();
                    return;
                case StatusEffectStacking.Ignore:
                    return;
            }
        }

        var effect = new StatusEffect(data, source);
        if (durationOverride >= 0) effect.remainingTurns = durationOverride;
        effect.magnitude *= Mathf.Max(0f, magnitudeMultiplier);
        activeStatusEffects.Add(effect);
        NotifyCombatModifierSourcesChanged();

        // Spawn VFX
        if (data.applyVFX != null)
            Instantiate(data.applyVFX, transform.position, Quaternion.identity);
        if (data.persistentVFX != null)
            effect.persistentVFXInstance = Instantiate(data.persistentVFX, transform);
        if (data.applySound != null)
            AudioSource.PlayClipAtPoint(data.applySound, transform.position);
    }

    public void RemoveStatusEffect(StatusEffectData data)
    {
        bool removed = false;
        for (int i = activeStatusEffects.Count - 1; i >= 0; i--)
        {
            if (activeStatusEffects[i].data == data)
            {
                activeStatusEffects[i].Cleanup();
                activeStatusEffects.RemoveAt(i);
                removed = true;
            }
        }
        if (removed) NotifyCombatModifierSourcesChanged();
    }

    public bool HasStatusEffect(StatusEffectType type)
    {
        foreach (var e in activeStatusEffects)
            if (e.data.effectType == type) return true;
        return false;
    }

    /// <summary>
    /// Tick all status effects. Called at start of turn. Returns net HP change (positive = damage, negative = healing).
    /// </summary>
    public int TickStatusEffects()
    {
        int netHpChange = 0;
        bool expired = false;
        for (int i = activeStatusEffects.Count - 1; i >= 0; i--)
        {
            int tick = activeStatusEffects[i].Tick();
            netHpChange += tick;

            if (activeStatusEffects[i].IsExpired)
            {
                activeStatusEffects[i].Cleanup();
                activeStatusEffects.RemoveAt(i);
                expired = true;
            }
        }
        if (expired) NotifyCombatModifierSourcesChanged();
        return netHpChange;
    }

    /// <summary>Sum of all status effect attack modifiers.</summary>
    public float GetStatusEffectAttackModifier()
    {
        float total = 0f;
        foreach (var e in activeStatusEffects)
            total += e.GetAttackModifier();
        return total;
    }

    /// <summary>Sum of all status effect defense modifiers.</summary>
    public float GetStatusEffectDefenseModifier()
    {
        float total = 0f;
        foreach (var e in activeStatusEffects)
            total += e.GetDefenseModifier();
        return total;
    }

    /// <summary>Sum of all status effect range modifiers.</summary>
    public float GetStatusEffectRangeModifier()
    {
        float total = 0f;
        foreach (var e in activeStatusEffects)
            total += e.GetRangeModifier();
        return total;
    }

    /// <summary>Sum of all status effect movement modifiers.</summary>
    public int GetStatusEffectMovementModifier()
    {
        int total = 0;
        foreach (var e in activeStatusEffects)
            total += e.GetMovementModifier();
        return total;
    }

    /// <summary>
    /// Fatigue multiplier for combat stats. 1.0 at 0 fatigue, drops to 0.7 at max fatigue.
    /// </summary>
    public float FatigueMultiplier => Mathf.Lerp(1f, 0.7f, currentFatigue / MaxFatigue);

    /// <summary>Add fatigue from an action (attack, long move, etc.).</summary>
    public void AddFatigue(float amount)
    {
        currentFatigue = Mathf.Clamp(currentFatigue + amount, 0f, MaxFatigue);
        MarkCombatStateChanged();
    }

    /// <summary>Recover fatigue at start of turn. Fortified units recover faster.</summary>
    public void RecoverFatigueForNewTurn()
    {
        float recovery = IsFortified ? 20f : 10f;
        currentFatigue = Mathf.Max(0f, currentFatigue - recovery);
        MarkCombatStateChanged();
    }

    /// <summary>
    /// Process fatigue/status effects at start of turn.
    /// Call from subclass ResetForNewTurn after base resets.
    /// </summary>
    public void ProcessWarfareSystems()
    {
        RecoverFatigueForNewTurn();

        // Tick status effects (DoT, HoT, expiry)
        // Tick() contract: positive = damage (Poison/Burn), negative = healing (Regeneration)
        int hpChange = TickStatusEffects();
        if (hpChange > 0)
        {
            // Status effect damage (poison, burn)
            ApplyDamage(hpChange, null, false);
        }
        else if (hpChange < 0)
        {
            // Status effect healing (regeneration)
            Heal(-hpChange);
        }

        ApplyPassiveAuraHealingForNewTurn();
    }

    private void ApplyPassiveAuraHealingForNewTurn()
    {
        if (currentHealth <= 0 || currentHealth >= MaxHealth) return;

        float healingPct = AggregateIncomingAuraBonuses().healingRatePct;
        if (healingPct <= 0f) return;

        int healAmount = Mathf.RoundToInt(MaxHealth * healingPct);
        if (healAmount > 0)
            Heal(healAmount);
    }

    /// <summary>Clean up all status effects (called on death).</summary>
    protected void CleanupAllStatusEffects()
    {
        foreach (var e in activeStatusEffects)
            e.Cleanup();
        activeStatusEffects.Clear();
    }

    #endregion

    #region Animation Hashes

    // Animation parameter hashes for efficiency
    protected static readonly int isWalkingHash = Animator.StringToHash("IsWalking");
    protected static readonly int attackHash = Animator.StringToHash("Attack");
    protected static readonly int hitHash = Animator.StringToHash("Hit");
    protected static readonly int deathHash = Animator.StringToHash("Death");
    protected static readonly int routHash = Animator.StringToHash("Rout");
    protected static readonly int victoryHash = Animator.StringToHash("Victory");
    protected static readonly int isFortifiedHash = Animator.StringToHash("IsFortified");


    #endregion

    #region Soldier Group

    /// <summary>
    /// Initialize the multi-soldier visual group from data fields.
    /// Call once after the unit is fully initialized and positioned.
    /// </summary>
    protected void InitializeSoldierGroup(int count, SoldierVariant[] variants, FormationType formationType, float formationSpacing)
    {
        if (count <= 1) return;

        soldierGroup = gameObject.GetComponent<SoldierGroup>();
        if (soldierGroup == null)
            soldierGroup = gameObject.AddComponent<SoldierGroup>();

        // Soldiers may be cloned from this unit's own visuals; clone them at authored quality.
        visualLodState?.RestoreAndInvalidate();
        // Campaign formations spread with the physical tile size; battle spacing is authored separately.
        soldierGroup.Initialize(count, variants, formationType, formationSpacing * GameManager.MapPhysicalScale, gameObject.GetRuntimeId());
        DistributeEquipmentToSoldiers();
        if (animator != null)
            soldierGroup.SyncBoolParametersFrom(animator);
    }

    /// <summary>Size of this unit's figures on the campaign map compared to the size of its prefab.</summary>
    internal float CampaignScale { get; private set; } = 1f;

    internal void ShrinkForCampaign(float size)
    {
        if (size <= 0f || Mathf.Approximately(size, CampaignScale)) return;
        float change = size / CampaignScale;
        CampaignScale = size;
        transform.localScale *= change;
        // It stays as easy to click as before.
        foreach (var collider in GetComponents<Collider>())
            switch (collider)
            {
                case BoxCollider box: box.size /= change; box.center /= change; break;
                case SphereCollider ball: ball.radius /= change; ball.center /= change; break;
                case CapsuleCollider capsule: capsule.radius /= change; capsule.height /= change; capsule.center /= change; break;
            }
        visualLodState?.RestoreAndInvalidate();
    }

    internal UnitVisualLodLevel VisualLevel => visualLodState != null ? visualLodState.Level : UnitVisualLodLevel.Full;

    internal SoldierGroup OpenSoldierGroup()
    {
        if (soldierGroup == null) soldierGroup = GetComponent<SoldierGroup>();
        if (soldierGroup == null) soldierGroup = gameObject.AddComponent<SoldierGroup>();
        visualLodState?.RestoreAndInvalidate();
        return soldierGroup;
    }

    internal void SyncSoldiers(SoldierGroup group)
    {
        if (animator != null) group.SyncBoolParametersFrom(animator);
    }

    private UnitAnimationDriver animationDriver;
    private UnitAnimationEventRelay animationRelay;
    private UnitAnimationRigBinding animationRig;
    private UnitAnimationRigBinding baseAnimationRig;
    private Animator baseLeadAnimator;
    private UnitVisualModelController armorVisualModelController;
    private Animator animationSource;
    private bool animationAllowsInference;
    private int projectileAttackId;
    private Coroutine projectileReleaseFallback;
    private ProjectileData queuedProjectileData;

    protected void BindLeadAnimator()
    {
        var binding = GetActiveAnimationRigBinding();
        if (binding != animationRig) animationDriver = null;
        animationRig = binding;
        bool armorModelIsActive = armorVisualModelController != null && armorVisualModelController.ActiveBinding != null;
        animator = armorModelIsActive
            ? binding != null ? binding.humanoidOrRider : null
            : binding != null && binding.humanoidOrRider != null
                ? binding.humanoidOrRider
                : baseLeadAnimator != null ? baseLeadAnimator : UnitAnimationDriver.FindLegacyAnimator(gameObject);
        if (!armorModelIsActive && baseLeadAnimator == null)
            baseLeadAnimator = animator;
    }

    private UnitAnimationRigBinding GetActiveAnimationRigBinding()
    {
        if (armorVisualModelController != null && armorVisualModelController.ActiveBinding != null)
            return armorVisualModelController.ActiveBinding;
        return baseAnimationRig != null ? baseAnimationRig : UnitAnimationRigBinding.Find(gameObject);
    }

    internal virtual void CollectEquipmentVisuals(List<GameObject> destination)
    {
        foreach (var visual in equippedItemObjects.Values)
            if (visual != null) destination.Add(visual);
    }

    private UnitAnimationDriver GetAnimationDriver()
    {
        bool allowInference = this is CombatUnit combat && combat.data != null && combat.data.unitType != CombatCategory.Animal;
        var binding = GetActiveAnimationRigBinding();
        if (animationDriver != null && animationSource == animator && animationAllowsInference == allowInference &&
            animationRig == binding) return animationDriver;
        animationAllowsInference = allowInference;
        if (animationRelay != null) animationRelay.CampaignOwner = null;
        animationSource = animator;
        animationRig = binding;
        animationDriver = new UnitAnimationDriver(
            gameObject,
            animator,
            allowInference: allowInference,
            bindingOverride: binding,
            useBindingOverride: true);
        if (animationDriver.Lead != null && animationDriver.Lead.gameObject != gameObject)
        {
            var lead = animationDriver.Lead.gameObject;
            animationRelay = lead.GetComponent<UnitAnimationEventRelay>() ?? lead.AddComponent<UnitAnimationEventRelay>();
            animationRelay.CampaignOwner = this;
        }
        animationDriver.Configure(_equippedProjectileWeapon ?? _equippedWeapon, _equippedShield != null);
        return animationDriver;
    }

    public UnitAnimationProfile ResolveWeaponAnimation(EquipmentData weapon) =>
        (UnitDataAsset is CombatUnitData kind ? kind.AnimationFor(weapon) : null) ?? GetAnimationDriver().Resolve(weapon, _equippedShield != null);

    protected void PlayWeaponAnimation(EquipmentData weapon, bool ranged)
    {
        EnsureEquipmentVisualsCurrent();
        GetAnimationDriver().Attack(weapon, ranged);
        soldierGroup?.ForwardAttack(weapon, ranged);
    }

    protected void SetAnimatorBoolForFormation(int hash, bool value)
    {
        GetAnimationDriver().SetBool(hash, value);
        soldierGroup?.ForwardBool(hash, value);
    }

    /// <summary>The whole formation cheers after a battle it has won.</summary>
    public void CelebrateBattle() { if (currentHealth > 0 && gameObject.activeInHierarchy) SetAnimatorTriggerForFormation(victoryHash); }

    protected void SetAnimatorTriggerForFormation(int hash)
    {
        GetAnimationDriver().TriggerLegacy(hash);
        soldierGroup?.ForwardTrigger(hash);
    }

    protected UnitAnimationRigBinding RefreshAnimationEquipment()
    {
        if (!Application.isPlaying)
            return GetActiveAnimationRigBinding();
        GetAnimationDriver().Configure(_equippedProjectileWeapon ?? _equippedWeapon, _equippedShield != null);
        return animationRig;
    }

    /// <summary>
    /// Push current equipment state to all soldiers in the group.
    /// </summary>
    protected void DistributeEquipmentToSoldiers()
    {
        if (soldierGroup != null) DressSoldiers(soldierGroup);
    }

    /// <summary>Gives this unit's equipment to its people in a formation, which may be that of the army it belongs to.</summary>
    internal void DressSoldiers(SoldierGroup group)
    {
        group.DistributeEquipment(
            _equippedWeapon,
            _equippedProjectileWeapon,
            _equippedShield,
            _equippedArmor,
            _equippedMiscellaneous,
            ResolveArmorModelVisualPrefab(),
            EquipmentVisualCulture,
            this);
    }

    #endregion

    #region Abstract Properties (must be implemented by subclasses)

    /// <summary>Unit's display name from data asset</summary>
    public abstract string UnitName { get; }
    
    /// <summary>Base attack stat from data asset</summary>
    public abstract int BaseAttack { get; }
    
    /// <summary>Base defense stat from data asset</summary>
    public abstract int BaseDefense { get; }
    
    /// <summary>Base health stat from data asset</summary>
    public abstract int BaseHealth { get; }
    
    /// <summary>Base range stat from data asset</summary>
    public abstract float BaseRange { get; }
    
    /// <summary>Maximum health including all bonuses</summary>
    public abstract int MaxHealth { get; }

    public abstract ScriptableObject UnitDataAsset { get; }

    private void RefreshVisionAfterEquipmentChanged()
    {
        if (UnitVisionManager.Instance == null || owner == null)
            return;

        UnitVisionManager.Instance.UpdateVisionForCiv(UnitVisionManager.GetCivIndex(owner));
    }

    #endregion

    #region Equipment Properties

    public ProjectileData ActiveProjectile
    {
        get => _activeProjectile;
        set => TrySetActiveProjectile(value);
    }

    public EquipmentData CurrentProjectileWeapon => _equippedProjectileWeapon;

    public EquipmentData equippedWeapon
    {
        get => _equippedWeapon;
        set
        {
            if (_equippedWeapon == value) return;
            if (value != null && !IsEquipmentCompatible(value)) return;
            _equippedWeapon = value;
            RebuildEquipmentGrantedAbilities();
            if (Application.isPlaying || updateEquipmentInEditor)
                UpdateEquipmentVisuals();
        }
    }

    public EquipmentData equippedProjectileWeapon
    {
        get => _equippedProjectileWeapon;
        protected set
        {
            if (_equippedProjectileWeapon == value) return;
            if (value != null && !IsEquipmentCompatible(value)) return;
            _equippedProjectileWeapon = value;
            RebuildEquipmentGrantedAbilities();
            if (Application.isPlaying || updateEquipmentInEditor)
                UpdateEquipmentVisuals();
        }
    }

    public EquipmentData equippedShield
    {
        get => _equippedShield;
        set
        {
            if (_equippedShield == value) return;
            if (value != null && (!IsEquipmentCompatible(value) || HasTwoHandedWeaponEquipped())) return;
            _equippedShield = value;
            RebuildEquipmentGrantedAbilities();
            if (Application.isPlaying || updateEquipmentInEditor)
                UpdateEquipmentVisuals();
        }
    }

    public EquipmentData equippedArmor
    {
        get => _equippedArmor;
        set
        {
            if (_equippedArmor == value) return;
            if (value != null && !IsEquipmentCompatible(value)) return;
            _equippedArmor = value;
            RebuildEquipmentGrantedAbilities();
            if (Application.isPlaying || updateEquipmentInEditor)
                UpdateEquipmentVisuals();
        }
    }

    public EquipmentData equippedMiscellaneous
    {
        get => _equippedMiscellaneous;
        set
        {
            if (_equippedMiscellaneous == value) return;
            if (value != null && !IsEquipmentCompatible(value)) return;
            _equippedMiscellaneous = value;
            RebuildEquipmentGrantedAbilities();
            if (Application.isPlaying || updateEquipmentInEditor)
                UpdateEquipmentVisuals();
        }
    }

    public EquipmentData equippedTool { get => _equippedTool; set { if (value != null && !IsEquipmentCompatible(value)) return; _equippedTool = value; RebuildEquipmentGrantedAbilities(); if (Application.isPlaying || updateEquipmentInEditor) UpdateEquipmentVisuals(); } }

    protected void RebuildEquipmentGrantedAbilities()
    {
        equipmentGrantedAbilities.Clear();
        foreach (var item in EnumerateEquippedItems())
        {
            if (item.grantedAbilities == null) continue;
            foreach (var data in item.grantedAbilities)
                if (data != null) equipmentGrantedAbilities.Add(data.CreateAbility());
        }
        // Every equipment change passes through here.
        NotifyCombatModifierSourcesChanged();
    }

    public void RefreshEquipmentGrantedAbilities() => RebuildEquipmentGrantedAbilities();

    protected bool HasTwoHandedWeaponEquipped() =>
        (_equippedWeapon?.isTwoHanded ?? false) || (_equippedProjectileWeapon?.isTwoHanded ?? false);

    /// <summary>Check if equipment is compatible with this unit type</summary>
    protected bool IsEquipmentCompatible(EquipmentData equipment)
    {
        if (equipment == null || equipment.IsAllowedForArchetype(UnitDataAsset)) return true;
        Debug.LogWarning($"[{GetType().Name}] {equipment.name} is not allowed for {UnitDataAsset?.name ?? gameObject.name}.", this);
        return false;
    }

    #endregion

    #region Equipment Stat Bonuses

    private float SumEquipment(System.Func<EquipmentData, float> selector)
    {
        float sum = 0f;
        if (_equippedWeapon != null) sum += selector(_equippedWeapon);
        if (_equippedProjectileWeapon != null) sum += selector(_equippedProjectileWeapon);
        if (_equippedShield != null) sum += selector(_equippedShield);
        if (_equippedArmor != null) sum += selector(_equippedArmor);
        if (_equippedMiscellaneous != null) sum += selector(_equippedMiscellaneous);
        if (_equippedTool != null) sum += selector(_equippedTool);
        return sum;
    }

    public float EquipmentAttackBonus => SumEquipment(item => item.attackBonus);

    public float EquipmentMeleeAttackBonus =>
        SumEquipment(item => item.meleeAttackBonus);

    public float EquipmentRangedAttackBonus =>
        SumEquipment(item => item.rangedAttackBonus);

    public float EquipmentCityAttackBonus =>
        SumEquipment(item => item.cityAttackBonus);

    public float EquipmentGroundAttackBonus =>
        SumEquipment(item => item.groundAttackBonus);

    public float EquipmentUnderwaterAttackBonus =>
        SumEquipment(item => item.underwaterAttackBonus);

    public float EquipmentAirAttackBonus =>
        SumEquipment(item => item.airAttackBonus);

    public float EquipmentSpaceAttackBonus =>
        SumEquipment(item => item.spaceAttackBonus);

    public float EquipmentDefenseBonus =>
        SumEquipment(item => item.defenseBonus);

    public float EquipmentHealthBonus =>
        SumEquipment(item => item.healthBonus);

    public float EquipmentMoveBonus =>
        SumEquipment(item => item.movementBonus);

    public float EquipmentRangeBonus =>
        SumEquipment(item => item.rangeBonus);

    #endregion

    #region Ability Modifiers

    protected struct TargetedCombatAgg
    {
        public float attackAdd;
        public float defenseAdd;
        public float attackPct;
        public float defensePct;
    }

    protected IEnumerable<EquipmentData> EnumerateEquippedItems()
    {
        if (_equippedWeapon != null)
            yield return _equippedWeapon;
        if (_equippedProjectileWeapon != null)
            yield return _equippedProjectileWeapon;
        if (_equippedShield != null)
            yield return _equippedShield;
        if (_equippedArmor != null)
            yield return _equippedArmor;
        if (_equippedMiscellaneous != null)
            yield return _equippedMiscellaneous;
        if (_equippedTool != null)
            yield return _equippedTool;
    }

    public IEnumerable<EquipmentData> EnumerateEquippedItemsForVision()
    {
        return EnumerateEquippedItems();
    }

    public float GetEquipmentWeatherDamageReduction()
    {
        float reduction = 0f;
        if (_equippedWeapon != null && _equippedWeapon.reducesWeatherDamage)
            reduction += _equippedWeapon.weatherDamageReduction;
        if (_equippedProjectileWeapon != null && _equippedProjectileWeapon.reducesWeatherDamage)
            reduction += _equippedProjectileWeapon.weatherDamageReduction;
        if (_equippedShield != null && _equippedShield.reducesWeatherDamage)
            reduction += _equippedShield.weatherDamageReduction;
        if (_equippedArmor != null && _equippedArmor.reducesWeatherDamage)
            reduction += _equippedArmor.weatherDamageReduction;
        if (_equippedMiscellaneous != null && _equippedMiscellaneous.reducesWeatherDamage)
            reduction += _equippedMiscellaneous.weatherDamageReduction;
        if (_equippedTool != null && _equippedTool.reducesWeatherDamage)
            reduction += _equippedTool.weatherDamageReduction;
        return Mathf.Clamp01(reduction);
    }

    protected static bool AbilityHasCombatTargetFilter(Ability ability)
    {
        return ability != null
            && Civilization.HasCombatBonusOpponentFilter(ability.targetUnit, ability.targetWorker, ability.useTargetUnitCategoryFilter);
    }

    protected TargetedCombatAgg AggregateEquippedItemTargetedModifiers(BaseUnit opponent)
    {
        TargetedCombatAgg total = new TargetedCombatAgg();
        if (opponent == null)
            return total;

        foreach (var item in EnumerateEquippedItems())
        {
            if (item == null)
                continue;

            if (opponent is CombatUnit combatOpponent && combatOpponent.data != null)
            {
                if (item.attackBonusAgainst != null)
                {
                    foreach (var entry in item.attackBonusAgainst)
                    {
                        if (entry.unitType == combatOpponent.data.unitType)
                            total.attackAdd += entry.value;
                    }
                }

                if (item.defenseBonusAgainst != null)
                {
                    foreach (var entry in item.defenseBonusAgainst)
                    {
                        if (entry.unitType == combatOpponent.data.unitType)
                            total.defenseAdd += entry.value;
                    }
                }
            }

            if (item.combatModifiersAgainst == null)
                continue;

            foreach (var modifier in item.combatModifiersAgainst)
            {
                if (!Civilization.MatchesCombatBonusOpponent(opponent, modifier.targetUnit, modifier.targetWorker, modifier.useTargetUnitCategoryFilter, modifier.targetUnitCategory))
                    continue;

                total.attackAdd += modifier.attackAdd;
                total.defenseAdd += modifier.defenseAdd;
                total.attackPct += modifier.attackPct;
                total.defensePct += modifier.defensePct;
            }
        }

        return total;
    }

    public struct UnitAuraAgg
    {
        public float attackAdd, meleeAttackAdd, rangedAttackAdd, cityAttackAdd, groundAttackAdd, underwaterAttackAdd, airAttackAdd, spaceAttackAdd;
        public float defenseAdd, healthAdd, rangeAdd;
        public float attackPct, meleeAttackPct, rangedAttackPct, cityAttackPct, groundAttackPct, underwaterAttackPct, airAttackPct, spaceAttackPct;
        public float defensePct, healthPct, rangePct;
        public float healingRatePct;
    }

    protected static bool MatchesRequirement(BoolRequirement requirement, bool value)
    {
        return requirement == BoolRequirement.Any
            || (requirement == BoolRequirement.MustBeTrue && value)
            || (requirement == BoolRequirement.MustBeFalse && !value);
    }

    protected HexTileData GetCurrentTileData()
    {
        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        return ts != null && currentTileIndex >= 0 ? ts.GetTileData(currentTileIndex) : null;
    }

    protected bool MatchesLayerRequirement(UnitLayerRequirement requirement, HexTileData tile)
    {
        bool isOrbit = tile != null && tile.isSpace;
        bool isUnderwater = tile != null && tile.IsUnderwaterTile;
        switch (requirement)
        {
            case UnitLayerRequirement.Surface:
                return !isOrbit && !isUnderwater;
            case UnitLayerRequirement.Underwater:
                return isUnderwater;
            case UnitLayerRequirement.Orbit:
                return isOrbit;
            default:
                return true;
        }
    }

    protected bool MatchesAbilityLocation(Ability ability)
    {
        if (ability == null) return false;
        var tile = GetCurrentTileData();
        bool isCityTile = tile?.controllingCity != null;
        bool isUnderwater = tile != null && tile.IsUnderwaterTile;
        bool isOrbit = tile != null && tile.isSpace;

        if (!MatchesRequirement(ability.cityRequirement, isCityTile)) return false;
        if (ability.useBiomeFilter && (tile == null || tile.biome != ability.biome)) return false;
        if (!MatchesRequirement(ability.hillRequirement, tile != null && tile.isHill)) return false;
        if (!MatchesRequirement(ability.mountainRequirement, tile != null && tile.isMountain)) return false;
        if (!MatchesLayerRequirement(ability.layerRequirement, tile)) return false;
        if (!MatchesRequirement(ability.underwaterRequirement, isUnderwater)) return false;
        if (!MatchesRequirement(ability.orbitRequirement, isOrbit)) return false;
        if (ability.useResourceFilter && (tile == null || tile.resource != ability.resource)) return false;
        return true;
    }

    protected bool MatchesEquipmentBonusLocation(EquipmentStatBonus bonus)
    {
        if (bonus == null) return false;
        var tile = GetCurrentTileData();
        bool isCityTile = tile?.controllingCity != null;
        bool isUnderwater = tile != null && tile.IsUnderwaterTile;
        bool isOrbit = tile != null && tile.isSpace;

        if (!MatchesRequirement(bonus.cityRequirement, isCityTile)) return false;
        if (bonus.useBiomeFilter && (tile == null || tile.biome != bonus.biome)) return false;
        if (!MatchesRequirement(bonus.hillRequirement, tile != null && tile.isHill)) return false;
        if (!MatchesRequirement(bonus.mountainRequirement, tile != null && tile.isMountain)) return false;
        if (!MatchesLayerRequirement(bonus.layerRequirement, tile)) return false;
        if (!MatchesRequirement(bonus.underwaterRequirement, isUnderwater)) return false;
        if (!MatchesRequirement(bonus.orbitRequirement, isOrbit)) return false;
        if (bonus.useResourceFilter && (tile == null || tile.resource != bonus.resource)) return false;
        if (!PlanetBonusFilterUtility.MatchesPlanetFilter(bonus.earthWorldScope, bonus.usePlanetFilter, bonus.planets, bonus.planetTypes, planetIndex)) return false;
        return true;
    }

    public virtual IEnumerable<UnitAuraBonus> EnumerateOwnedAuraBonuses()
    {
        if (unlockedAbilities != null)
            foreach (var ability in EffectiveAbilities)
                if (ability != null && MatchesAbilityLocation(ability) && ability.auraBonuses != null)
                    foreach (var aura in ability.auraBonuses)
                        if (aura != null) yield return aura;

        foreach (var equipment in EnumerateEquippedItems())
            if (equipment?.auraBonuses != null)
                foreach (var aura in equipment.auraBonuses)
                    if (aura != null) yield return aura;
    }

    public bool AuraCanAffect(BaseUnit target, UnitAuraBonus aura)
    {
        if (target == null || aura == null) return false;
        if (target == this && !aura.includeSelf) return false;
        switch (aura.targetRelationship)
        {
            case UnitAuraTargetRelationship.SameCivilization:
                if (owner == null || target.owner != owner) return false;
                break;
            case UnitAuraTargetRelationship.Friendly:
                if (owner == null || target.owner == null) return false;
                if (target.owner != owner)
                {
                    var state = DiplomacyManager.Instance != null
                        ? DiplomacyManager.Instance.GetRelationship(owner, target.owner)
                        : (owner.relations != null && owner.relations.TryGetValue(target.owner, out var rel) ? rel : DiplomaticState.Peace);
                    if (state == DiplomaticState.War) return false;
                }
                break;
            case UnitAuraTargetRelationship.Enemy:
                if (owner == null || target.owner == null || target.owner == owner) return false;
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

    [System.NonSerialized] private UnitAuraAgg cachedAuraTotals;
    [System.NonSerialized] private bool auraCacheValid;
    [System.NonSerialized] private int auraCacheEpoch;

    /// <summary>Forces the next aura read to rebuild this unit's totals.</summary>
    internal void InvalidateAuraCache() => auraCacheValid = false;

    /// <summary>
    /// Largest radius among every aura this unit could emit, ignoring location filters, or -1
    /// when it has none. Units that return -1 are never registered as aura emitters.
    /// </summary>
    internal virtual int ComputePotentialAuraRadius()
    {
        int radius = -1;
        if (unlockedAbilities != null)
        {
            for (int i = 0; i < unlockedAbilities.Count; i++)
                AuraSystem.AccumulateMaxRadius(unlockedAbilities[i]?.auraBonuses, ref radius);
            for (int i = 0; i < equipmentGrantedAbilities.Count; i++)
                AuraSystem.AccumulateMaxRadius(equipmentGrantedAbilities[i]?.auraBonuses, ref radius);
        }
        AuraSystem.AccumulateMaxRadius(_equippedWeapon?.auraBonuses, ref radius);
        AuraSystem.AccumulateMaxRadius(_equippedProjectileWeapon?.auraBonuses, ref radius);
        AuraSystem.AccumulateMaxRadius(_equippedShield?.auraBonuses, ref radius);
        AuraSystem.AccumulateMaxRadius(_equippedArmor?.auraBonuses, ref radius);
        AuraSystem.AccumulateMaxRadius(_equippedMiscellaneous?.auraBonuses, ref radius);
        AuraSystem.AccumulateMaxRadius(_equippedTool?.auraBonuses, ref radius);
        return radius;
    }

    /// <summary>
    /// Aura totals currently affecting this unit. Served from a per-unit cache that the
    /// <see cref="AuraSystem"/> invalidates when a relevant emitter or this unit changes.
    /// </summary>
    protected UnitAuraAgg AggregateIncomingAuraBonuses()
    {
        int epoch = SimulationCacheEpoch.World;
        if (auraCacheValid && auraCacheEpoch == epoch)
        {
            AuraSystem.RecipientCacheHits++;
            return cachedAuraTotals;
        }

        cachedAuraTotals = AuraSystem.Compute(this);
        auraCacheEpoch = epoch;
        auraCacheValid = true;
        return cachedAuraTotals;
    }

    internal static bool IsWithinAuraRange(TileSystem tiles, int source, int target, int radius, ref int distance)
    {
        if (source == target) return true;
        if (radius == 0) return false;
        if (distance == -2) distance = tiles.GetTileDistance(source, target);
        return distance >= 0 && distance <= radius;
    }

    protected int GetTargetedAbilityAttackModifierAgainst(BaseUnit target)
    {
        int total = 0;
        if (unlockedAbilities == null || target == null) return total;
        foreach (var ability in EffectiveAbilities)
        {
            if (!AbilityHasCombatTargetFilter(ability) || !MatchesAbilityLocation(ability))
                continue;
            if (!Civilization.MatchesCombatBonusOpponent(target, ability.targetUnit, ability.targetWorker, ability.useTargetUnitCategoryFilter, ability.targetUnitCategory))
                continue;
            total += ability.attackModifier;
        }
        return total;
    }

    protected int GetTargetedAbilityDefenseModifierAgainst(BaseUnit attacker)
    {
        int total = 0;
        if (unlockedAbilities == null || attacker == null) return total;
        foreach (var ability in EffectiveAbilities)
        {
            if (!AbilityHasCombatTargetFilter(ability) || !MatchesAbilityLocation(ability))
                continue;
            if (!Civilization.MatchesCombatBonusOpponent(attacker, ability.targetUnit, ability.targetWorker, ability.useTargetUnitCategoryFilter, ability.targetUnitCategory))
                continue;
            total += ability.defenseModifier;
        }
        return total;
    }

    private struct AbilityModifierTotals
    {
        public int attack, defense, health, range, sightRange;
        public float accuracy, damageMultiplier;
    }

    [System.NonSerialized] private AbilityModifierTotals cachedAbilityTotals;
    [System.NonSerialized] private CombatCacheStamp cachedAbilityTotalsStamp;

    /// <summary>
    /// Untargeted ability modifiers for the unit's current tile, summed in one pass and reused
    /// until the unit's abilities, equipment, location or the world state change.
    /// </summary>
    private AbilityModifierTotals GetAbilityModifierTotals()
    {
        if (IsCombatCacheCurrent(cachedAbilityTotalsStamp))
            return cachedAbilityTotals;

        var totals = new AbilityModifierTotals { damageMultiplier = 1f };
        if (unlockedAbilities != null)
        {
            for (int i = 0; i < unlockedAbilities.Count; i++)
                AccumulateAbilityModifiers(unlockedAbilities[i], ref totals);
            for (int i = 0; i < equipmentGrantedAbilities.Count; i++)
                AccumulateAbilityModifiers(equipmentGrantedAbilities[i], ref totals);
        }

        cachedAbilityTotals = totals;
        StampCombatCache(ref cachedAbilityTotalsStamp);
        return totals;
    }

    private void AccumulateAbilityModifiers(Ability ability, ref AbilityModifierTotals totals)
    {
        if (ability == null || !MatchesAbilityLocation(ability)) return;

        totals.health += ability.healthModifier;
        totals.range += ability.rangeModifier;
        totals.sightRange += ability.sightRangeModifier;

        // Abilities with an opponent filter only apply against that opponent.
        if (AbilityHasCombatTargetFilter(ability)) return;
        totals.attack += ability.attackModifier;
        totals.defense += ability.defenseModifier;
        totals.accuracy += ability.accuracyModifier;
        totals.damageMultiplier *= ability.damageMultiplier <= 0f ? 1f : ability.damageMultiplier;
    }

    public int GetAbilityAttackModifier() => GetAbilityModifierTotals().attack;

    public int GetAbilityDefenseModifier() => GetAbilityModifierTotals().defense;

    public int GetAbilityHealthModifier() => GetAbilityModifierTotals().health;

    public int GetAbilityRangeModifier() => GetAbilityModifierTotals().range;

    public int GetAbilitySightRangeModifier() => GetAbilityModifierTotals().sightRange;

    public float GetAbilityAccuracyModifier() => GetAbilityModifierTotals().accuracy;

    public float GetAbilitySpaceMovementEfficiencyModifier()
    {
        float total = 0f;
        if (unlockedAbilities == null) return total;
        foreach (var ability in EffectiveAbilities)
            if (MatchesAbilityLocation(ability))
                total += ability.spaceMovementEfficiencyModifier;
        return Mathf.Clamp(total, 0f, 0.75f);
    }

    public float GetAbilityRepairResistanceModifier()
    {
        float total = 0f;
        if (unlockedAbilities == null) return total;
        foreach (var ability in EffectiveAbilities)
            if (MatchesAbilityLocation(ability))
                total += ability.repairResistanceModifier;
        return total;
    }

    public float GetAbilityCarrierLaunchEfficiencyModifier()
    {
        float total = 0f;
        if (unlockedAbilities == null) return total;
        foreach (var ability in EffectiveAbilities)
            if (MatchesAbilityLocation(ability))
                total += ability.carrierLaunchEfficiencyModifier;
        return total;
    }

    public int GetAbilityFighterCapacityModifier()
    {
        int total = 0;
        if (unlockedAbilities == null) return total;
        foreach (var ability in EffectiveAbilities)
            if (MatchesAbilityLocation(ability))
                total += ability.fighterCapacityModifier;
        return total;
    }

    public float GetAbilityFleetSupportModifier()
    {
        float total = 0f;
        if (unlockedAbilities == null) return total;
        foreach (var ability in EffectiveAbilities)
            if (MatchesAbilityLocation(ability))
                total += ability.fleetSupportModifier;
        return total;
    }

    public float GetAbilityDamageMultiplier() => GetAbilityModifierTotals().damageMultiplier;

    protected float GetTargetedAbilityDamageMultiplierAgainst(BaseUnit target)
    {
        float total = 1f;
        if (unlockedAbilities == null || target == null) return total;
        foreach (var ability in EffectiveAbilities)
        {
            if (!AbilityHasCombatTargetFilter(ability) || !MatchesAbilityLocation(ability))
                continue;
            if (!Civilization.MatchesCombatBonusOpponent(target, ability.targetUnit, ability.targetWorker, ability.useTargetUnitCategoryFilter, ability.targetUnitCategory))
                continue;
            total *= ability.damageMultiplier <= 0f ? 1f : ability.damageMultiplier;
        }
        return total;
    }

    #endregion

    #region Current Stats (virtual - can be overridden for additional bonuses)

    public virtual int BaseMeleeAttack => BaseAttack;
    public virtual int BaseRangedAttack => BaseAttack;
    public virtual int BaseCityAttack => BaseAttack;
    public virtual int BaseGroundAttack => BaseAttack;
    public virtual int BaseUnderwaterAttack => BaseAttack;
    public virtual int BaseAirAttack => BaseAttack;
    public virtual int BaseSpaceAttack => BaseAttack;

    public virtual int CurrentMeleeAttack => CurrentAttack;
    public virtual int CurrentRangedAttack => CurrentAttack;
    public virtual int CurrentCityAttack => CurrentAttack;
    public virtual int CurrentGroundAttack => CurrentAttack;
    public virtual int CurrentUnderwaterAttack => CurrentAttack;
    public virtual int CurrentAirAttack => CurrentAttack;
    public virtual int CurrentSpaceAttack => CurrentAttack;

    public virtual int CurrentAttack
    {
        get
        {
            float valF = BaseAttack + EquipmentAttackBonus + GetAbilityAttackModifier();
            valF += GetStatusEffectAttackModifier();
            valF *= FatigueMultiplier;
            valF = ApplyResourceUpkeepToStat(valF);
            return Mathf.Max(0, Mathf.RoundToInt(valF));
        }
    }

    public virtual int CurrentDefense
    {
        get
        {
            return Mathf.RoundToInt(GetCurrentDefenseValueFloat());
        }
    }

    protected virtual float GetCurrentDefenseValueFloat()
    {
        float valF = BaseDefense + EquipmentDefenseBonus + GetAbilityDefenseModifier();
        valF += GetStatusEffectDefenseModifier();
        valF *= FatigueMultiplier;
        valF = ApplyOwnerDefenseBonuses(valF);
        valF = ApplyTileDefenseBonuses(valF);
        valF = ApplyFortifyDefenseBonus(valF);
        valF = ApplyResourceUpkeepToStat(valF);
        return valF;
    }

    /// <summary>
    /// The same defense as <see cref="CurrentDefense"/>, split by source so armor penetration can
    /// target body armor alone. Must mirror <see cref="GetCurrentDefenseValueFloat"/>.
    /// </summary>
    public virtual UnitDefenseBreakdown GetDefenseBreakdown()
    {
        var breakdown = UnitDefenseBreakdown.Empty;
        breakdown.Innate = BaseDefense;
        breakdown.BodyArmor = _equippedArmor != null ? _equippedArmor.ProtectiveArmorDefense : 0f;
        breakdown.Shield = _equippedShield != null ? Mathf.Max(0f, _equippedShield.defenseBonus) : 0f;
        breakdown.OtherEquipment = EquipmentDefenseBonus - breakdown.BodyArmor - breakdown.Shield;
        breakdown.Ability = GetAbilityDefenseModifier() + GetStatusEffectDefenseModifier();

        float running = FatigueMultiplier;
        breakdown.StrategicMultiplier = running;
        AbsorbDefenseStage(ApplyOwnerDefenseBonuses, ref running,
            ref breakdown.TechnologyAndCivilization, ref breakdown.StrategicMultiplier);
        AbsorbDefenseStage(ApplyTileDefenseBonuses, ref running,
            ref breakdown.Terrain, ref breakdown.TerrainMultiplier);
        breakdown.FortificationMultiplier = ApplyFortifyDefenseBonus(1f);
        breakdown.StrategicMultiplier *= ApplyResourceUpkeepToStat(1f);
        return breakdown;
    }

    // Each defense stage is "add, then multiply", so two samples recover both parts. The flat part is
    // converted to its value before any multiplier so it can sit beside the other flat sources.
    private static void AbsorbDefenseStage(System.Func<float, float> stage, ref float running,
        ref float flatEquivalent, ref float stageMultiplier)
    {
        float offset = stage(0f);
        float multiplier = stage(1f) - offset;
        if (running * multiplier > 0.0001f)
            flatEquivalent += offset / (running * multiplier);
        running *= multiplier;
        stageMultiplier *= multiplier;
    }

    protected virtual float ApplyOwnerDefenseBonuses(float defenseValue)
    {
        return defenseValue;
    }

    protected virtual float ApplyTileDefenseBonuses(float defenseValue)
    {
        if (currentTileIndex < 0) return defenseValue;

        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        var tileData = ts != null ? ts.GetTileData(currentTileIndex) : null;
        if (tileData == null) return defenseValue;

        defenseValue += tileData.improvementDefenseAdd;
        defenseValue *= (1f + tileData.improvementDefensePct);
        return defenseValue;
    }

    public virtual float CurrentRange
    {
        get
        {
            float valF = BaseRange + EquipmentRangeBonus + GetAbilityRangeModifier();
            valF += GetStatusEffectRangeModifier();
            valF = ApplyResourceUpkeepToStat(valF);
            return IsDeactivatedByResourceUpkeep ? 0f : Mathf.Max(1f, valF);
        }
    }

    #endregion

    #region Unity Lifecycle

    protected virtual void Awake()
    {
        ValidateEquipmentCompatibility();

        // Find animator (check children first, like CombatUnit does)
        armorVisualModelController = GetComponent<UnitVisualModelController>();
        baseAnimationRig = UnitAnimationRigBinding.Find(gameObject);
        BindLeadAnimator();
        baseLeadAnimator = animator;

        if (animator != null)
        {
            animator.applyRootMotion = false;
        }

        // Bind to the correct planet/grid for multi-planet gameplay.
        // Priority:
        // 1) Explicitly set planetIndex (spawners/transport should set this)
        // 2) Parent PlanetGenerator (if unit is parented under a planet)
        // 3) Current planet in GameManager
        // 4) Earth (0) fallback
        if (planetIndex < 0)
        {
            var pg = GetComponentInParent<PlanetGenerator>();
            if (pg != null) planetIndex = pg.planetIndex;
        }
        if (planetIndex < 0 && GameManager.Instance != null) planetIndex = GameManager.Instance.currentPlanetIndex;
        if (planetIndex < 0) planetIndex = 0;

        // Resolve planet generator with diagnostics so we can detect when fallbacks are used.
        PlanetGenerator resolved = null;
        if (owner != null)
        {
            try { resolved = owner.GetPlanetGeneratorForIndex(planetIndex); } catch { resolved = null; }
            if (resolved == null)
            {
                Debug.LogWarning($"[BaseUnit] Owner '{owner.civData?.civName ?? owner.name}' returned null for GetPlanetGeneratorForIndex({planetIndex}); falling back to GameManager.");
            }
        }

        if (resolved == null)
        {
            var gm = GameManager.Instance;
            if (gm != null)
            {
                resolved = gm.GetPlanetGenerator(planetIndex);
                if (resolved == null)
                {
                    Debug.LogWarning($"[BaseUnit] GameManager has no generator for planetIndex {planetIndex}; falling back to current planet generator.");
                    resolved = gm.GetCurrentPlanetGenerator();
                }
            }
            else
            {
                Debug.LogWarning("[BaseUnit] GameManager.Instance is null; cannot resolve PlanetGenerator.");
            }
        }

        planet = resolved;
        if (planet != null) grid = planet.Grid;

        // NOTE: registration with the global UnitRegistry must now be performed
        // explicitly by spawn/placement code after the unit has been properly
        // initialized and positioned. This avoids claiming tile occupancy using
        // prefab-serialized values during Awake/registration time.
    }

    /// <summary>
    /// Register this unit with the global `UnitRegistry`.
    /// Spawners and placement code should call this after initialization and
    /// before assigning tile occupancy.
    /// </summary>
    public void RegisterToRegistry()
    {
        UnitRegistry.Register(gameObject);
    }

    protected virtual void Start()
    {
        if (Application.isPlaying)
        {
            UpdateEquipmentVisuals();
        }
    }

    protected virtual void OnDestroy()
    {
        // DIAGNOSTIC (animal-only): animals are currently being destroyed immediately after spawn.
        // Log a stack trace so we can identify the true destroy caller.
        try
        {
            var cu = this as CombatUnit;
            if (cu != null &&
                cu.data != null &&
                cu.data.unitType == CombatCategory.Animal &&
                AnimalManager.Instance != null &&
                AnimalManager.Instance.debugSpawning)
            {
                string sceneName = gameObject != null && gameObject.scene.IsValid() ? gameObject.scene.name : "<invalid>";
                string parentName = transform != null && transform.parent != null ? transform.parent.name : "<none>";
                string compDump = "";
                try
                {
                    int id = gameObject != null ? gameObject.GetRuntimeId() : 0;
                    if (id != 0 && AnimalManager.Instance.TryGetSpawnComponentDump(id, out var dump))
                    {
                        compDump = "\n" + dump;
                        AnimalManager.Instance.ClearSpawnComponentDump(id);
                    }
                }
                catch { }
                Debug.LogWarning(
                    $"[BaseUnit][AnimalDestroyDiag] Animal OnDestroy: name='{name}' id={(gameObject!=null?gameObject.GetRuntimeId():0)} " +
                    $"scene={sceneName} frame={Time.frameCount} time={Time.time:F3} " +
                    $"planetIndex={planetIndex} tile={currentTileIndex} layer={currentLayer} ownerNull={(owner==null)} parent={parentName}\n" +
                    $"StackTrace:\n{System.Environment.StackTrace}" +
                    compDump
                );
            }
        }
        catch { }

        // Clean up equipment GameObjects
        foreach (var item in equippedItemObjects.Values)
        {
            if (item != null)
                Destroy(item);
        }
        equippedItemObjects.Clear();

        // Unregister
        UnitVisualLodSystem.Unregister(this);
        RetireFromWorldIndexes();
        SpaceWorldManager.Instance?.Entities.RemoveShip(gameObject.GetRuntimeId());
        UnitRegistry.Unregister(gameObject);
    }

#if UNITY_EDITOR
    protected virtual void OnValidate()
    {
        if (!Application.isPlaying && updateEquipmentInEditor)
        {
            UnityEditor.EditorApplication.delayCall += () =>
            {
                if (this != null && !Application.isPlaying && updateEquipmentInEditor)
                {
                    ValidateEquipmentCompatibility();
                    UpdateEquipmentVisuals();
                    UnityEditor.EditorUtility.SetDirty(this);
                }
            };
        }
    }
#endif

    protected virtual void ValidateEquipmentCompatibility()
    {
        if (UnitDataAsset == null) return;
        bool changed = false;
        RemoveUnlisted(ref _equippedWeapon);
        RemoveUnlisted(ref _equippedProjectileWeapon);
        RemoveUnlisted(ref _equippedShield);
        RemoveUnlisted(ref _equippedArmor);
        RemoveUnlisted(ref _equippedMiscellaneous);
        RemoveUnlisted(ref _equippedTool);
        if (changed) RebuildEquipmentGrantedAbilities();

        void RemoveUnlisted(ref EquipmentData item)
        {
            if (item == null || IsEquipmentCompatible(item)) return;
            item = null;
            changed = true;
        }
    }

    #endregion

    #region Equipment Visual Management

    /// <summary>
    /// Updates all equipment visuals. Override in subclasses for custom behavior.
    /// </summary>
    public virtual void UpdateEquipmentVisuals()
    {
        if (TryDeferEquipmentVisuals()) return;
        RefreshArmorModelVisual();
        ClearLoadedProjectileVisual();
        var rig = RefreshAnimationEquipment();
        if (EquipmentVisualsAreCurrent(rig))
        {
            DistributeEquipmentToSoldiers();
            return;
        }
        BeginEquipmentVisualRebuild();
        currentProjectileWeaponVisual = null;

        // Remove existing equipment objects
        foreach (var item in equippedItemObjects.Values)
        {
            if (item != null)
            {
#if UNITY_EDITOR
                if (!Application.isPlaying)
                    DestroyImmediate(item);
                else
#endif
                {
                    // Pool equipment visuals in play mode to reduce Instantiate/Destroy churn.
                    EquipmentVisualPool.Release(item);
                }
            }
        }
        equippedItemObjects.Clear();

        // Process all equipment slots
        ProcessEquipmentSlot(EquipmentType.Weapon, _equippedWeapon, ResolveEquipmentHolder(EquipmentType.Weapon, rig));
        ProcessEquipmentSlot(EquipmentType.Weapon, _equippedProjectileWeapon, ResolveEquipmentHolder(EquipmentType.Weapon, rig, true));
        ProcessEquipmentSlot(EquipmentType.Shield, _equippedShield, ResolveEquipmentHolder(EquipmentType.Shield, rig));
        ProcessEquipmentSlot(EquipmentType.Tool, _equippedTool, ResolveEquipmentHolder(EquipmentType.Tool, rig));
        ProcessEquipmentSlot(EquipmentType.Miscellaneous, _equippedMiscellaneous, ResolveEquipmentHolder(EquipmentType.Miscellaneous, rig));
        RecordEquipmentVisualsApplied(rig);

        // Distribute equipment to additional soldiers in the group
        DistributeEquipmentToSoldiers();
    }

    #region Equipment Visual Change Tracking And Visual LOD

    // What the equipment visuals were last built from. A rebuild is only needed when one of
    // these differs or a tracked visual has gone missing.
    private struct EquipmentVisualSignature
    {
        public EquipmentData weapon, projectile, shield, armor, misc, tool;
        public UnitAnimationRigBinding rig;
        public Civilization owner;
        public Transform meleeHolder, rangedHolder, shieldHolder, miscHolder, toolHolder;

        public bool Matches(in EquipmentVisualSignature other)
        {
            return ReferenceEquals(weapon, other.weapon) && ReferenceEquals(projectile, other.projectile)
                && ReferenceEquals(shield, other.shield) && ReferenceEquals(armor, other.armor)
                && ReferenceEquals(misc, other.misc) && ReferenceEquals(tool, other.tool)
                && ReferenceEquals(rig, other.rig) && ReferenceEquals(owner, other.owner)
                && ReferenceEquals(meleeHolder, other.meleeHolder) && ReferenceEquals(rangedHolder, other.rangedHolder)
                && ReferenceEquals(shieldHolder, other.shieldHolder) && ReferenceEquals(miscHolder, other.miscHolder)
                && ReferenceEquals(toolHolder, other.toolHolder);
        }
    }

    [System.NonSerialized] private EquipmentVisualSignature appliedEquipmentSignature;
    [System.NonSerialized] private bool equipmentSignatureValid;
    [System.NonSerialized] private bool equipmentVisualsDeferred;
    [System.NonSerialized] private bool flushingDeferredEquipmentVisuals;
    [System.NonSerialized] private UnitVisualLodState visualLodState;
    [System.NonSerialized] internal int visualLodSlot = -1;

    /// <summary>Diagnostics for the benchmark report.</summary>
    public static long EquipmentVisualRebuilds, EquipmentVisualSkips, EquipmentVisualDeferrals;

    public UnitVisualLodLevel VisualLodLevel => visualLodState != null ? visualLodState.Level : UnitVisualLodLevel.Full;
    internal float VisualLodBoundsRadius => visualLodState != null ? visualLodState.BoundsRadius : 2f;

    private EquipmentVisualSignature BuildEquipmentVisualSignature(UnitAnimationRigBinding rig)
    {
        return new EquipmentVisualSignature
        {
            weapon = _equippedWeapon,
            projectile = _equippedProjectileWeapon,
            shield = _equippedShield,
            armor = _equippedArmor,
            misc = _equippedMiscellaneous,
            tool = _equippedTool,
            rig = rig,
            owner = _owner,
            meleeHolder = ResolveEquipmentHolder(EquipmentType.Weapon, rig),
            rangedHolder = ResolveEquipmentHolder(EquipmentType.Weapon, rig, true),
            shieldHolder = ResolveEquipmentHolder(EquipmentType.Shield, rig),
            miscHolder = ResolveEquipmentHolder(EquipmentType.Miscellaneous, rig),
            toolHolder = ResolveEquipmentHolder(EquipmentType.Tool, rig),
        };
    }

    /// <summary>
    /// A hidden unit (inactive, off screen or on a planet that is not shown) postpones rebuilding
    /// its equipment visuals until it can be seen again. Gameplay equipment state is unaffected.
    /// </summary>
    protected bool TryDeferEquipmentVisuals()
    {
        if (!Application.isPlaying || flushingDeferredEquipmentVisuals) return false;
        bool hidden = !gameObject.activeInHierarchy
            || (visualLodState != null && visualLodState.Level == UnitVisualLodLevel.Suspended);
        if (!hidden)
        {
            equipmentVisualsDeferred = false;
            return false;
        }
        if (!equipmentVisualsDeferred) EquipmentVisualDeferrals++;
        equipmentVisualsDeferred = true;
        return true;
    }

    /// <summary>Runs an equipment visual rebuild that was postponed while the unit was hidden.</summary>
    public void EnsureEquipmentVisualsCurrent()
    {
        if (!equipmentVisualsDeferred) return;
        equipmentVisualsDeferred = false;
        flushingDeferredEquipmentVisuals = true;
        try { UpdateEquipmentVisuals(); }
        finally { flushingDeferredEquipmentVisuals = false; }
    }

    /// <summary>True when the visuals already match the equipment and nothing needs rebuilding.</summary>
    protected bool EquipmentVisualsAreCurrent(UnitAnimationRigBinding rig)
    {
        if (!Application.isPlaying || !equipmentSignatureValid) return false;
        if (!BuildEquipmentVisualSignature(rig).Matches(appliedEquipmentSignature)) return false;
        if (!AreTrackedEquipmentVisualsIntact()) return false;
        EquipmentVisualSkips++;
        return true;
    }

    /// <summary>Call immediately before equipment visuals are released and rebuilt.</summary>
    protected void BeginEquipmentVisualRebuild()
    {
        equipmentSignatureValid = false;
        // Renderers are about to return to the shared pool; hand them back as authored.
        visualLodState?.RestoreAndInvalidate();
    }

    /// <summary>Call after a rebuild so the next identical request can be skipped.</summary>
    protected void RecordEquipmentVisualsApplied(UnitAnimationRigBinding rig)
    {
        appliedEquipmentSignature = BuildEquipmentVisualSignature(rig);
        equipmentSignatureValid = Application.isPlaying;
        EquipmentVisualRebuilds++;
    }

    protected virtual bool AreTrackedEquipmentVisualsIntact()
    {
        foreach (var visual in equippedItemObjects.Values)
            if (!IsEquipmentVisualIntact(visual)) return false;
        return true;
    }

    protected bool IsEquipmentVisualIntact(GameObject visual)
    {
        return visual != null && visual.activeSelf && visual.transform.IsChildOf(transform);
    }

    /// <summary>
    /// Brings this unit's visuals to their authored, up-to-date state. Call before cloning them
    /// (for example to build tactical battle figures).
    /// </summary>
    public void PrepareVisualsForCloning()
    {
        EnsureEquipmentVisualsCurrent();
        visualLodState?.RestoreAndInvalidate();
    }

    /// <summary>Applies a visual level chosen by <see cref="UnitVisualLodSystem"/>. Returns true if it changed.</summary>
    internal bool ApplyVisualLod(UnitVisualLodLevel level)
    {
        var state = visualLodState ??= new UnitVisualLodState();
        if (state.Level == level && !state.NeedsApply) return false;

        bool changed = state.Level != level;
        state.Apply(transform, level);
        if (soldierGroup != null) soldierGroup.SetVisualSuspended(level == UnitVisualLodLevel.Suspended);
        if (level != UnitVisualLodLevel.Suspended) EnsureEquipmentVisualsCurrent();
        return changed;
    }

    #endregion

    protected Transform ResolveEquipmentHolder(EquipmentType type, UnitAnimationRigBinding rig = null, bool projectileWeapon = false)
    {
        rig = rig ?? GetActiveAnimationRigBinding();
        bool armorModelIsActive = armorVisualModelController != null && armorVisualModelController.ActiveBinding != null;
        switch (type)
        {
            case EquipmentType.Weapon:
                if (armorModelIsActive)
                    return rig == null ? null : (projectileWeapon ? rig.projectileWeaponHolder : rig.weaponHolder);
                if (projectileWeapon)
                    return rig != null && rig.projectileWeaponHolder != null ? rig.projectileWeaponHolder : projectileWeaponHolder;
                return rig != null && rig.weaponHolder != null ? rig.weaponHolder : weaponHolder;
            case EquipmentType.Shield:
                if (armorModelIsActive)
                    return rig != null ? rig.shieldHolder : null;
                return rig != null && rig.shieldHolder != null ? rig.shieldHolder : shieldHolder;
            case EquipmentType.Tool:
            case EquipmentType.Miscellaneous:
                if (armorModelIsActive)
                    return rig != null ? rig.miscHolder : null;
                return rig != null && rig.miscHolder != null ? rig.miscHolder : miscHolder;
            default:
                return null;
        }
    }

    protected Transform ResolveProjectileHandHolder()
    {
        if (armorVisualModelController != null && armorVisualModelController.ActiveBinding != null)
            return animationRig != null ? animationRig.projectileHandHolder : null;
        if (animationRig != null && animationRig.projectileHandHolder != null)
            return animationRig.projectileHandHolder;
        return projectileHandHolder;
    }

    private GameObject ResolveArmorModelVisualPrefab()
    {
        if (_equippedArmor == null || owner == null ||
            !_equippedArmor.TryGetArmorModelVisual(this, owner, out var modelPrefab))
            return null;

        if (modelPrefab == null)
            Debug.LogError($"Armor '{_equippedArmor.equipmentName}' has a matching unit/civilization visual override with no model prefab.", _equippedArmor);

        return modelPrefab;
    }

    private Transform[] GetArmorModelAttachmentRoots()
    {
        var rig = GetActiveAnimationRigBinding();
        return new[]
        {
            weaponHolder,
            projectileWeaponHolder,
            projectileHandHolder,
            shieldHolder,
            miscHolder,
            rig != null ? rig.weaponHolder : null,
            rig != null ? rig.projectileWeaponHolder : null,
            rig != null ? rig.projectileHandHolder : null,
            rig != null ? rig.shieldHolder : null,
            rig != null ? rig.miscHolder : null,
            rig != null ? rig.backEquipmentHolder : null
        };
    }

    protected void RefreshArmorModelVisual()
    {
        var modelPrefab = ResolveArmorModelVisualPrefab();
        if (armorVisualModelController == null && modelPrefab == null)
            return;

        if (armorVisualModelController == null)
            armorVisualModelController = GetComponent<UnitVisualModelController>() ??
                gameObject.AddComponent<UnitVisualModelController>();

        // The usual case: the model is already the right one, so nothing is gathered or rebuilt.
        if (armorVisualModelController.IsShowing(modelPrefab))
            return;

        Transform visualRoot = baseAnimationRig != null && baseAnimationRig.visualRoot != null
            ? baseAnimationRig.visualRoot.transform
            : transform;
        // The body model is about to be swapped; the LOD record must not outlive its renderers.
        visualLodState?.RestoreAndInvalidate();
        equipmentSignatureValid = false;
        if (!armorVisualModelController.SetVisualPrefab(modelPrefab, visualRoot, GetArmorModelAttachmentRoots()))
            return;

        BindLeadAnimator();
        if (animator != null)
            animator.applyRootMotion = false;
        OnUnitVisualModelChanged();
    }

    protected virtual void OnUnitVisualModelChanged()
    {
    }

    protected virtual void ProcessEquipmentSlot(EquipmentType type, EquipmentData itemData, Transform holder)
    {
        if (holder == null) return;

        // Clear existing children under holder
        for (int i = holder.childCount - 1; i >= 0; i--)
        {
            var child = holder.GetChild(i);
            if (child != null)
            {
#if UNITY_EDITOR
                if (!Application.isPlaying)
                    DestroyImmediate(child.gameObject);
                else
#endif
                {
                    // If this was an equipment visual we created, return it to pool; otherwise destroy.
                    if (EquipmentVisualPool.IsPooledInstance(child.gameObject))
                        EquipmentVisualPool.Release(child.gameObject);
                    else
                        Destroy(child.gameObject);
                }
            }
        }

        if (itemData == null) return;

        UpdateEquipmentSlot(type, itemData, holder);
    }

    protected virtual void UpdateEquipmentSlot(EquipmentType type, EquipmentData itemData, Transform holder)
    {
        if (holder == null || itemData == null) return;
        var prefab = itemData.ResolveEquipmentPrefab(EquipmentVisualCulture);
        if (prefab == null) return;

        // Acquire equipment visual (pooled in play mode, instantiated in edit mode).
        GameObject equipObj =
#if UNITY_EDITOR
            (!Application.isPlaying) ? Instantiate(prefab) :
#endif
            EquipmentVisualPool.Acquire(prefab);

        EquipmentVisualAttachment.Attach(equipObj.transform, holder, type);

        // Enable renderers if disabled
        EquipmentVisualPool.EnableRenderers(equipObj);

        equippedItemObjects[type] = equipObj;
        if (holder == ResolveEquipmentHolder(EquipmentType.Weapon, animationRig, true))
            currentProjectileWeaponVisual = equipObj;
    }

    /// <summary>
    /// Equips an item in the appropriate slot based on its type
    /// </summary>
    public virtual void EquipItem(EquipmentData equipmentData)
    {
        if (equipmentData == null) return;
        if (!IsEquipmentCompatible(equipmentData)) return;

        bool changed = false;
        switch (equipmentData.equipmentType)
        {
            case EquipmentType.Weapon:
                if (equipmentData.isTwoHanded && _equippedShield != null)
                    equippedShield = null;
                if (IsProjectileWeapon(equipmentData))
                {
                    if (_equippedProjectileWeapon != equipmentData)
                    {
                        equippedProjectileWeapon = equipmentData;
                        changed = true;
                    }
                }
                else
                {
                    if (_equippedWeapon != equipmentData)
                    {
                        equippedWeapon = equipmentData;
                        changed = true;
                    }
                }
                break;
            case EquipmentType.Shield:
                if (_equippedShield != equipmentData)
                {
                    equippedShield = equipmentData;
                    changed = true;
                }
                break;
            case EquipmentType.Armor:
                if (_equippedArmor != equipmentData)
                {
                    equippedArmor = equipmentData;
                    changed = true;
                }
                break;
            case EquipmentType.Miscellaneous:
                if (_equippedMiscellaneous != equipmentData)
                {
                    equippedMiscellaneous = equipmentData;
                    changed = true;
                }
                break;
            case EquipmentType.Tool:
                if (_equippedTool != equipmentData) { equippedTool = equipmentData; changed = true; }
                break;
        }

        equipped = equipmentData;
        if (changed)
        {
            UpdateEquipmentVisuals();
            RaiseEquipmentChanged();
        }
    }

    /// <summary>Returns the item occupying a logical equipment slot.</summary>
    public EquipmentData GetEquippedItem(EquipmentType type)
    {
        switch (type)
        {
            case EquipmentType.Weapon:
                return _equippedProjectileWeapon != null ? _equippedProjectileWeapon : _equippedWeapon;
            case EquipmentType.Shield: return _equippedShield;
            case EquipmentType.Body: return _equippedArmor;
            case EquipmentType.Tool: return _equippedTool;
            case EquipmentType.Miscellaneous: return _equippedMiscellaneous;
            default: return null;
        }
    }

    public EquipmentData GetEquippedWeapon(bool projectile) =>
        projectile ? _equippedProjectileWeapon : _equippedWeapon;

    public EquipmentData GetEquippedItemFor(EquipmentData item) =>
        item == null ? null : item.equipmentType == EquipmentType.Weapon
            ? GetEquippedWeapon(IsProjectileWeapon(item)) : GetEquippedItem(item.equipmentType);

    public virtual void UnequipWeapon(bool projectile)
    {
        if (GetEquippedWeapon(projectile) == null) return;
        if (projectile) equippedProjectileWeapon = null;
        else equippedWeapon = null;
        RaiseEquipmentChanged();
    }

    /// <summary>Clears a logical slot. Inventory ownership is deliberately handled by Civilization.</summary>
    public virtual void UnequipItem(EquipmentType type)
    {
        bool changed = GetEquippedItem(type) != null;
        switch (type)
        {
            case EquipmentType.Weapon: equippedWeapon = null; equippedProjectileWeapon = null; break;
            case EquipmentType.Shield: equippedShield = null; break;
            case EquipmentType.Body: equippedArmor = null; break;
            case EquipmentType.Tool: equippedTool = null; break;
            case EquipmentType.Miscellaneous: equippedMiscellaneous = null; break;
        }
        if (changed) RaiseEquipmentChanged();
    }

    #endregion

    #region Projectile System

    public static bool IsProjectileWeapon(EquipmentData equipment)
    {
        if (equipment == null)
            return false;

        return equipment.usesProjectiles ||
               equipment.projectileData != null;
    }

    protected ProjectileData ResolveProjectileForWeapon(EquipmentData weapon)
    {
        if (weapon == null)
            return null;

        if (!IsProjectileWeapon(weapon))
            return null;

        if (_activeProjectile != null)
        {
            if (IsProjectileCompatibleWithWeapon(weapon, _activeProjectile))
                return _activeProjectile;

            Debug.LogWarning($"{name}: Projectile {_activeProjectile.name} category {_activeProjectile.category} is not compatible with weapon {weapon.name} category {weapon.projectileCategory}.");
        }

        if (weapon.projectileData != null)
            return weapon.projectileData;

        return null;
    }

    protected bool IsProjectileCompatibleWithWeapon(EquipmentData weapon, ProjectileData projectile)
    {
        if (weapon == null || projectile == null)
            return false;

        if (!IsProjectileWeapon(weapon))
            return false;

        if (weapon.projectileCategory == projectile.category)
            return true;

        return weapon.projectileData == projectile;
    }

    public bool TrySetActiveProjectile(ProjectileData projectile)
    {
        EquipmentData weapon = CurrentProjectileWeapon;

        if (projectile == null)
        {
            _activeProjectile = null;
            ClearLoadedProjectileVisual();
            return true;
        }

        if (weapon != null && !IsProjectileCompatibleWithWeapon(weapon, projectile))
        {
            Debug.LogWarning($"{name}: Projectile {projectile.name} is not compatible with weapon {weapon.name}.");
            return false;
        }

        _activeProjectile = projectile;
        ClearLoadedProjectileVisual();
        return true;
    }

    protected Transform FindChildRecursive(Transform root, string childName)
    {
        if (root == null || string.IsNullOrWhiteSpace(childName))
            return null;

        foreach (Transform child in root)
        {
            if (child.name == childName)
                return child;

            Transform found = FindChildRecursive(child, childName);
            if (found != null)
                return found;
        }

        return null;
    }

    protected Transform GetProjectileNockTransform(EquipmentData weapon)
    {
        if (animationRig != null && animationRig.projectileNock != null) return animationRig.projectileNock;
        if (weapon == null)
            return null;

        if (currentProjectileWeaponVisual != null)
        {
            Transform found = FindChildRecursive(currentProjectileWeaponVisual.transform, weapon.projectileNockName);
            if (found != null)
                return found;
        }

        Debug.LogWarning($"{name}: No {weapon.projectileNockName} found on {weapon.name}.");
        return null;
    }

    protected Transform GetProjectileSpawnTransform(EquipmentData weapon)
    {
        if (weapon == null)
            return transform;

        if (weapon.useEquipmentProjectileSpawn && currentProjectileWeaponVisual != null)
        {
            Transform found = FindChildRecursive(currentProjectileWeaponVisual.transform, weapon.projectileSpawnName);
            if (found != null)
                return found;

            if (animationRig == null || animationRig.projectileSpawn == null)
                Debug.LogWarning($"{name}: Bow/projectile weapon {weapon.name} is missing {weapon.projectileSpawnName}; falling back to unit holders.");
        }

        if (animationRig != null && animationRig.projectileSpawn != null) return animationRig.projectileSpawn;
        Transform unitSpawn = FindChildRecursive(transform, weapon.projectileSpawnName);
        if (unitSpawn != null)
            return unitSpawn;

        var holder = ResolveEquipmentHolder(EquipmentType.Weapon, animationRig, true);
        if (holder != null)
            return holder;

        return transform;
    }

    protected Transform GetProjectileHandHolder()
    {
        var holder = ResolveProjectileHandHolder();
        if (holder != null)
            return holder;

        Debug.LogWarning($"{name}: ProjectileHandHolder is missing; falling back to shield/weapon/unit holder.");
        var activeShieldHolder = ResolveEquipmentHolder(EquipmentType.Shield, animationRig);
        if (activeShieldHolder != null)
            return activeShieldHolder;
        var activeWeaponHolder = ResolveEquipmentHolder(EquipmentType.Weapon, animationRig);
        if (activeWeaponHolder != null)
            return activeWeaponHolder;
        return transform;
    }

    protected bool ShouldUseHeldProjectileVisual(ProjectileData projectile)
    {
        return projectile != null && projectile.category == ProjectileCategory.Arrow;
    }

    protected void ClearLoadedProjectileVisual()
    {
        if (currentLoadedProjectileVisual != null)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying)
                DestroyImmediate(currentLoadedProjectileVisual);
            else
#endif
                Destroy(currentLoadedProjectileVisual);
            currentLoadedProjectileVisual = null;
        }

        currentLoadedProjectileWeapon = null;
        currentLoadedProjectileData = null;
    }

    public void Anim_LoadProjectile()
    {
        EquipmentData weapon = queuedProjectileEquipment != null ? queuedProjectileEquipment : CurrentProjectileWeapon;
        ProjectileData projectile = hasQueuedProjectile ? queuedProjectileData : ResolveProjectileForWeapon(weapon);

        if (projectile == null)
        {
            Debug.LogWarning($"{name}: Tried to load projectile but no compatible projectile was found.");
            return;
        }

        if (!ShouldUseHeldProjectileVisual(projectile))
            return;

        ClearLoadedProjectileVisual();

        GameObject prefab = projectile.heldProjectilePrefab != null ? projectile.heldProjectilePrefab : projectile.projectilePrefab;
        if (prefab == null)
        {
            Debug.LogWarning($"{name}: Projectile {projectile.name} has no projectilePrefab or heldProjectilePrefab.");
            return;
        }

        Transform holder = GetProjectileHandHolder();
        currentLoadedProjectileVisual = Instantiate(prefab, holder);
        currentLoadedProjectileVisual.transform.localPosition = projectile.heldLocalPosition;
        currentLoadedProjectileVisual.transform.localRotation = Quaternion.Euler(projectile.heldLocalEulerAngles);
        currentLoadedProjectileVisual.transform.localScale = projectile.heldLocalScale;

        currentLoadedProjectileWeapon = weapon;
        currentLoadedProjectileData = projectile;
    }

    public void Anim_NockProjectile()
    {
        if (currentLoadedProjectileVisual == null)
            Anim_LoadProjectile();

        if (currentLoadedProjectileVisual == null)
            return;

        if (!ShouldUseHeldProjectileVisual(currentLoadedProjectileData))
            return;

        Transform nock = GetProjectileNockTransform(currentLoadedProjectileWeapon);
        if (nock == null)
            return;

        currentLoadedProjectileVisual.transform.SetParent(nock, false);
        currentLoadedProjectileVisual.transform.localPosition = currentLoadedProjectileData.nockedLocalPosition;
        currentLoadedProjectileVisual.transform.localRotation = Quaternion.Euler(currentLoadedProjectileData.nockedLocalEulerAngles);
        currentLoadedProjectileVisual.transform.localScale = currentLoadedProjectileData.nockedLocalScale;
    }

    public void Anim_ReleaseProjectile(AnimationEvent animationEvent)
    {
        if (animationDriver == null || !animationDriver.AcceptsReleaseClip(animationEvent)) return;
        FireQueuedProjectile();
        ClearLoadedProjectileVisual();
    }

    public void Anim_ClearLoadedProjectile()
    {
        ClearLoadedProjectileVisual();
    }

    protected virtual bool CanConsumeProjectile(ProjectileData projectile)
    {
        return owner != null && owner.GetProjectileCount(projectile) > 0;
    }

    protected virtual bool TryConsumeProjectile(ProjectileData projectile)
    {
        return owner != null && owner.ConsumeProjectile(projectile, 1);
    }

    public virtual void SpawnProjectileFromEquipment(EquipmentData equipment, Vector3 targetPosition,
        BaseUnit targetUnit = null, int overrideDamage = -1)
    {
        SpawnResolvedProjectile(equipment, ResolveProjectileForWeapon(equipment), targetPosition, targetUnit, overrideDamage);
    }

    private void SpawnResolvedProjectile(EquipmentData equipment, ProjectileData projectile, Vector3 targetPosition,
        BaseUnit targetUnit, int overrideDamage)
    {
        if (projectile == null)
        {
            Debug.LogWarning($"{name}: No projectile resolved for weapon {equipment?.name}.");
            return;
        }

        if (projectile.projectilePrefab == null)
        {
            Debug.LogWarning($"{name}: Projectile {projectile.name} has no projectilePrefab.");
            return;
        }

        if (!CanConsumeProjectile(projectile))
        {
            Debug.LogWarning($"{name}: Cannot fire {projectile.name}; no ammo available.");
            return;
        }

        if (!TryConsumeProjectile(projectile))
        {
            Debug.LogWarning($"{name}: Failed to consume projectile {projectile.name}.");
            return;
        }

        Transform spawn = GetProjectileSpawnTransform(equipment);
        if (projectile.launchSound != null)
            AudioSource.PlayClipAtPoint(projectile.launchSound, spawn.position);

        GameObject obj = Instantiate(projectile.projectilePrefab, spawn.position, spawn.rotation);
        LaunchedProjectile launched = obj.GetComponent<LaunchedProjectile>();
        if (launched == null)
            launched = obj.AddComponent<LaunchedProjectile>();

        Vector3 finalTargetPosition = targetUnit != null ? targetUnit.transform.position : targetPosition;
        // The combat calculation supplies the unit/weapon portion. Ammunition contributes its
        // own flat damage here so projectile assets are mechanically meaningful.
        int finalDamage = Mathf.Max(0, overrideDamage) + Mathf.RoundToInt(projectile.damage);
        launched.Initialize(projectile, this, targetUnit, finalTargetPosition, finalDamage, spawn.forward, OnProjectileImpact);
    }

    public void QueueProjectileForAnimation(EquipmentData equipment, Vector3 targetPosition,
        BaseUnit targetUnit, int damage)
    {
        // Finish the previous committed shot before accepting another action.
        FireQueuedProjectile();
        var projectile = ResolveProjectileForWeapon(equipment);
        if (equipment == null || projectile == null) return;
        int id = ++projectileAttackId;
        queuedProjectileEquipment = equipment;
        queuedProjectileData = projectile;
        queuedProjectileTargetUnit = targetUnit;
        queuedProjectileTargetPosition = targetPosition;
        queuedProjectileDamage = damage;
        hasQueuedProjectile = true;
        PlayWeaponAnimation(equipment, true);
        if (isActiveAndEnabled)
            projectileReleaseFallback = StartCoroutine(ReleaseProjectileAfter(id, GetAnimationDriver().ReleaseDelay));
        else
            FireQueuedProjectile();
    }

    private System.Collections.IEnumerator ReleaseProjectileAfter(int id, float delay)
    {
        yield return new WaitForSeconds(delay);
        if (id != projectileAttackId) yield break;
        projectileReleaseFallback = null;
        FireQueuedProjectile();
    }

    public void FireQueuedProjectile()
    {
        if (!hasQueuedProjectile || queuedProjectileEquipment == null) return;
        var equipment = queuedProjectileEquipment;
        var projectile = queuedProjectileData;
        var target = queuedProjectileTargetUnit;
        var position = queuedProjectileTargetPosition;
        int damage = queuedProjectileDamage;
        CancelQueuedProjectile();
        SpawnResolvedProjectile(equipment, projectile, position, target, damage);
    }

    public void CancelQueuedProjectile()
    {
        projectileAttackId++;
        if (projectileReleaseFallback != null)
        {
            StopCoroutine(projectileReleaseFallback);
            projectileReleaseFallback = null;
        }
        hasQueuedProjectile = false;
        queuedProjectileEquipment = null;
        queuedProjectileData = null;
        queuedProjectileTargetUnit = null;
        queuedProjectileDamage = -1;
        ClearLoadedProjectileVisual();
    }

    protected virtual void OnEnable()
    {
        if (!Application.isPlaying) return;
        UnitVisualLodSystem.Register(this);
        // Equipment changed while this unit was hidden is rebuilt now that it can be seen.
        EnsureEquipmentVisualsCurrent();
    }

    protected virtual void OnDisable()
    {
        // Disabled visuals cannot deliver animation events or advance coroutines.
        FireQueuedProjectile();
        ClearLoadedProjectileVisual();
        UnitVisualLodSystem.Unregister(this);
    }

    protected virtual void OnProjectileImpact(LaunchedProjectile projectile)
    {
        if (projectile == null || projectile.TargetUnit == null || projectile.Damage <= 0)
            return;

        bool died = projectile.TargetUnit.ApplyDamage(projectile.Damage, this, false);
        if (projectile.TargetUnit.currentHealth > 0 && projectile.ProjectileData != null)
        {
            // Kept as a guaranteed application for every pre-existing projectile asset.
            if (projectile.ProjectileData.statusEffect != null)
                projectile.TargetUnit.ApplyStatusEffect(projectile.ProjectileData.statusEffect, this);
            ApplyStatusEffectApplications(projectile.ProjectileData.onHitEffects, projectile.TargetUnit, false);
            ApplyStatusEffectApplications(CurrentProjectileWeapon?.onHitEffects, projectile.TargetUnit, false);
        }

        if (this is CombatUnit combatUnit)
        {
            combatUnit.GainExperience(projectile.Damage);
            if (died)
                combatUnit.GainExperience(projectile.Damage);
        }
    }

    public void ApplyStatusEffectApplications(StatusEffectApplication[] applications, BaseUnit target, bool isMelee)
    {
        if (applications == null || target == null) return;
        foreach (var application in applications)
        {
            if (application == null) continue;
            if (application.effect == null || (application.meleeOnly && !isMelee) || (application.rangedOnly && isMelee)) continue;
            if (application.useTargetCategoryFilter && (!(target is CombatUnit combatTarget) || combatTarget.data == null || combatTarget.data.unitType != application.targetCategory)) continue;
            if (application.useTargetDomainFilter && !MatchesStatusDomain(application.targetDomain, target)) continue;
            if (Random.value > application.Chance) continue;
            if (application.applyToTarget)
                target.ApplyStatusEffect(application.effect, this, application.durationOverride, application.MagnitudeMultiplier);
            if (application.applyToSelf)
                ApplyStatusEffect(application.effect, this, application.durationOverride, application.MagnitudeMultiplier);
        }
    }

    private static bool MatchesStatusDomain(CombatTargetDomain filter, BaseUnit target)
    {
        if (!(target is CombatUnit unit) || unit.data == null) return filter == CombatTargetDomain.Ground;
        switch (unit.data.unitType)
        {
            case CombatCategory.Submarine: return filter == CombatTargetDomain.Underwater;
            case CombatCategory.HeavyShip:
            case CombatCategory.LightShip:
            case CombatCategory.TorpedoShip:
            case CombatCategory.Boat:
            case CombatCategory.SeaCrawler: return filter == CombatTargetDomain.NavalSurface;
            case CombatCategory.Aircraft:
            case CombatCategory.Fighter:
            case CombatCategory.Bomber:
            case CombatCategory.GroundAttack:
            case CombatCategory.Helicopter:
            case CombatCategory.SeaPlane: return filter == CombatTargetDomain.Air;
            case CombatCategory.Spaceship:
            case CombatCategory.SpaceCarrier: return filter == CombatTargetDomain.Space;
            default: return filter == CombatTargetDomain.Ground;
        }
    }

    #endregion

    #region Damage System

    /// <summary>
    /// Apply damage to this unit. Override in subclasses for additional behavior.
    /// </summary>
    public virtual bool ApplyDamage(int damageAmount)
    {
        return ApplyDamage(damageAmount, null, false);
    }

    /// <summary>
    /// Apply damage with attacker context for melee engagement tracking
    /// </summary>
    public virtual bool ApplyDamage(int damageAmount, BaseUnit attacker, bool attackerIsMelee)
    {
        int previousHealth = currentHealth;
        if (attackerIsMelee)
        {
            engagedInMelee = true;
        }

        // Inline damage application so we can raise the damage event with attacker context (avoid double events)
        try
        {
            var cu = this as CombatUnit;
            if (cu != null && cu.data != null && cu.data.unitType == CombatCategory.Animal && AnimalManager.Instance != null && AnimalManager.Instance.debugSpawning)
            {
                Debug.LogWarning($"[BaseUnit][AnimalDamageDiag] ApplyDamage called: name='{name}' id={(gameObject!=null?gameObject.GetRuntimeId():0)} damage={damageAmount} hpBefore={currentHealth} maxHP={MaxHealth} frame={Time.frameCount} time={Time.time:F3}\nStackTrace:\n{System.Environment.StackTrace}");
            }
        }
        catch { }

        // If attacker exists, rotate to face attacker before playing hit animation
        try
        {
            if (attacker != null && attacker.transform != null && transform != null)
            {
                var toAttacker = attacker.transform.position - transform.position;
                toAttacker.y = 0f;
                if (toAttacker.sqrMagnitude > 0.0001f)
                    transform.rotation = Quaternion.LookRotation(toAttacker.normalized, Vector3.up);
            }
        }
        catch { }

        SetAnimatorTriggerForFormation(hitHash);

        currentHealth -= damageAmount;
        if (attackerIsMelee && attacker != null && currentHealth > 0)
            attacker.ApplyStatusEffectApplications(attacker.equippedWeapon?.onHitEffects, this, true);
        ShowHealthChangePopup(-Mathf.Abs(damageAmount));
        // Update multi-soldier attrition visuals
        if (soldierGroup != null) soldierGroup.UpdateAttrition(currentHealth, MaxHealth);
        try { GameEventManager.Instance?.RaiseHealthChanged(this, previousHealth, currentHealth, MaxHealth); } catch { }

        // Animals remember recent attacks for predator/prey behavior.
        try
        {
            var combatUnit = this as CombatUnit;
            if (combatUnit != null &&
                combatUnit.data != null &&
                combatUnit.data.unitType == CombatCategory.Animal &&
                AnimalManager.Instance != null)
            {
                AnimalManager.Instance.MarkAnimalAsAttacked(combatUnit);
            }
        }
        catch { }

        // Update label
        UpdateUnitLabel();

        // Raise damage event with attacker context
        try { GameEventManager.Instance?.RaiseDamageAppliedEvent(attacker, this, damageAmount); } catch { }

        if (currentHealth <= 0)
        {
            // Centralized kill handling: award foodOnKill to attacker civ and raise killed event
            try
            {
                if (attacker != null)
                {
                    var deadCombat = this as CombatUnit;
                    var deadWorker = this as WorkerUnit;

                    // Dead animals/workers are NOT automatically captured anymore.
                    // Award foodOnKill as before (if configured).
                    int food = 0;
                    if (deadCombat != null && deadCombat.data != null)
                        food = deadCombat.data.foodOnKill;
                    else if (deadWorker != null && deadWorker.data != null)
                        food = deadWorker.data.foodOnKill;

                    if (deadCombat != null && HuntingRewards.IsAnimal(deadCombat.data))
                        HuntingRewards.Award(attacker.owner, deadCombat.data, HuntingRewards.GetFood(attacker.owner, deadCombat.data,
                            planetIndex, currentTileIndex, (attacker as CombatUnit)?.data?.huntingFoodBonusPct ?? 0f));
                    else if (food > 0 && attacker.owner != null)
                        attacker.owner.AddFood(food);
                }

                GameEventManager.Instance?.RaiseUnitKilledEvent(attacker, this, damageAmount);
            }
            catch { }

            Die();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Heal this unit by the specified amount, capped at MaxHealth.
    /// </summary>
    public virtual void Heal(int amount)
    {
        if (amount <= 0) return;
        int previousHealth = currentHealth;
        currentHealth = Mathf.Min(currentHealth + amount, MaxHealth);
        int actualHealed = currentHealth - previousHealth;
        if (actualHealed <= 0) return;

        ShowHealthChangePopup(actualHealed);
        // Revive soldiers when healed
        if (soldierGroup != null) soldierGroup.UpdateAttrition(currentHealth, MaxHealth);
        try { GameEventManager.Instance?.RaiseHealthChanged(this, previousHealth, currentHealth, MaxHealth); } catch { }
        UpdateUnitLabel();
    }

    /// <summary>
    /// Handle unit death. Override in subclasses for additional cleanup.
    /// </summary>
    protected virtual void Die()
    {
        ClearLoadedProjectileVisual();
        try { GameEventManager.Instance?.RaiseUnitLostEvent(this, null, currentTileIndex, planetIndex); } catch { }
        SpaceShipMovementController.Instance?.RemoveDestroyedUnit(this);
        SpaceFleetManager.Instance?.HandleUnitDestroyed(this);

        // DIAGNOSTIC (animal-only): if animals are dying, this stack trace will include the real caller chain.
        try
        {
            var cu = this as CombatUnit;
            if (cu != null &&
                cu.data != null &&
                cu.data.unitType == CombatCategory.Animal &&
                AnimalManager.Instance != null &&
                AnimalManager.Instance.debugSpawning)
            {
                Debug.LogWarning(
                    $"[BaseUnit][AnimalDieDiag] Die called: name='{name}' id={(gameObject!=null?gameObject.GetRuntimeId():0)} " +
                    $"hp={currentHealth}/{MaxHealth} frame={Time.frameCount} time={Time.time:F3}\n" +
                    $"StackTrace:\n{System.Environment.StackTrace}"
                );
            }
        }
        catch { }

        FireQueuedProjectile();
        SetAnimatorTriggerForFormation(deathHash);

        RetireFromWorldIndexes();

        // Clear tile occupancy (layer-aware, stack-aware)
        if (currentTileIndex >= 0)
        {
            try
            {
                var occ = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;
                if (occ != null)
                {
                    occ.ClearOccupantById(currentTileIndex, currentLayer, gameObject.GetRuntimeId());
                }
                else
                {
                    var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
                    ts?.ClearTileOccupant(currentTileIndex);
                }
            }
            catch { }
        }

        // Destroy label
        if (unitLabelInstance != null)
        {
            Destroy(unitLabelInstance.gameObject);
        }

        // Clean up status effects
        CleanupAllStatusEffects();

        // Destroy with delay for death animation
        BattleAftermath.WhenSeen(() => { if (this != null) Destroy(gameObject, 2.5f); });
    }

    /// <summary>
    /// Apply trap immobilization effect
    /// </summary>
    public void ApplyTrap(int turns)
    {
        if (turns <= 0 || currentHealth <= 0) return;
        trappedTurnsRemaining = Mathf.Max(trappedTurnsRemaining, turns);
        if (currentMovePoints > 0)
            DeductMovePoints(currentMovePoints);
    }

    public void RestoreTrapState(int turns)
    {
        trappedTurnsRemaining = Mathf.Max(0, turns);
        if (IsTrapped && currentMovePoints > 0)
            DeductMovePoints(currentMovePoints);
    }

    protected void TickTrapDurationForNewTurn()
    {
        if (trappedTurnsRemaining > 0)
            trappedTurnsRemaining--;
    }

    #endregion

    #region Movement

    /// <summary>
    /// Whether this unit can enter orbit around its current planet.
    /// Minimal rule: only CombatUnit Spaceships may enter orbit (no travel changes).
    /// </summary>
    public virtual bool CanEnterOrbit()
    {
        // Prefer an explicit data-driven flag when available.
        var cu = this as CombatUnit;
        if (cu != null && cu.data != null)
        {
            if (cu.data.canEnterOrbit) return true;
            // Backwards-compat: treat Spaceship category as allowed if explicit flag not set.
            return cu.data.unitType == CombatCategory.Spaceship;
        }

        var wu = this as WorkerUnit;
        if (wu != null && wu.data != null)
        {
            return wu.data.canEnterOrbit;
        }

        return false;
    }

    /// <summary>
    /// Place this unit into orbit over a specific tile index.
    /// This updates occupancy (Orbit layer) and the unit's current layer.
    /// No interplanetary travel is performed here.
    /// </summary>
    public virtual void EnterOrbit(int tileIndex)
    {
        if (!CanEnterOrbit())
        {
            Debug.LogWarning($"[BaseUnit] {name} cannot enter orbit (unit not permitted).");
            return;
        }

        if (tileIndex < 0)
        {
            Debug.LogWarning($"[BaseUnit] {name} EnterOrbit called with invalid tileIndex={tileIndex}.");
            return;
        }

        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        if (ts == null)
        {
            Debug.LogWarning($"[BaseUnit] {name} cannot enter orbit: TileSystem missing for planetIndex={planetIndex}.");
            return;
        }

        var occ = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;
        if (occ == null)
        {
            Debug.LogWarning($"[BaseUnit] {name} cannot enter orbit: TileOccupancyManager missing for planetIndex={planetIndex}.");
            return;
        }

        // Check if orbit slot is already occupied by another unit
        var existingOccupant = occ.GetOccupantObject(tileIndex, TileLayer.Orbit);
        if (existingOccupant != null && existingOccupant.GetRuntimeId() != gameObject.GetRuntimeId())
        {
            Debug.LogWarning($"[BaseUnit] {name} cannot enter orbit on tile {tileIndex}: already occupied by {existingOccupant.name}.");
            return;
        }

        if (!occ.TrySetOccupant(tileIndex, gameObject, TileLayer.Orbit))
        {
            Debug.LogWarning($"[BaseUnit] {name} could not claim orbit occupancy on tile {tileIndex}.");
            return;
        }

        // Claim the destination first so orbit entry fails closed if another unit won the race.
        try
        {
            if (currentTileIndex >= 0)
            {
                occ.ClearOccupantById(currentTileIndex, currentLayer, gameObject.GetRuntimeId());
            }
        }
        catch { }

        currentTileIndex = tileIndex;
        currentLayer = TileLayer.Orbit;
        stackSlot = 0; // Orbit entries are single-unit, always slot 0

        // Position above the tile surface at the configured orbit height.
        Vector3 surface = ts.GetTileSurfacePosition(tileIndex);
        transform.position = surface + Vector3.up * PlanetGenerator.GetOrbitHeight(planetIndex);

        UpdateWalkingState(false);

        // Entering orbit consumes the unit's turn
        var cu2 = this as CombatUnit;
        if (cu2 != null) cu2.ConsumeAction();
    }

    /// <summary>
    /// Land this unit from orbit back to the surface layer.
    /// Lands from orbit through the centralized space transition flow.
    /// If requiresSpaceportToLand is true, the target tile must have a spaceport improvement.
    /// </summary>
    public virtual void ExitOrbit(int landingTileIndex = -1)
    {
        if (currentLayer != TileLayer.Orbit)
        {
            Debug.LogWarning($"[BaseUnit] {name} is not in orbit — cannot exit orbit.");
            return;
        }

        // Default: land on the tile we're currently orbiting
        if (landingTileIndex < 0) landingTileIndex = currentTileIndex;

        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        if (ts == null)
        {
            Debug.LogWarning($"[BaseUnit] {name} ExitOrbit: TileSystem missing.");
            return;
        }

        // Spaceport requirement check
        var cu = this as CombatUnit;
        if (cu != null && cu.data != null && cu.data.requiresSpaceportToLand)
        {
            var tile = ts.GetTileData(landingTileIndex);
            bool hasSpaceport = tile != null && tile.improvement != null
                && tile.improvement.improvementName.Contains("Spaceport");
            if (!hasSpaceport)
            {
                Debug.LogWarning($"[BaseUnit] {name} requires a Spaceport to land. Tile {landingTileIndex} has none.");
                return;
            }
        }

        var occ = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;
        if (occ == null)
        {
            Debug.LogWarning($"[BaseUnit] {name} ExitOrbit: TileOccupancyManager missing.");
            return;
        }

        // Check that the surface tile is not already occupied by another unit
        var surfaceOccupant = occ.GetOccupantObject(landingTileIndex, TileLayer.Surface);
        if (surfaceOccupant != null && surfaceOccupant.GetRuntimeId() != gameObject.GetRuntimeId())
        {
            Debug.LogWarning($"[BaseUnit] {name} cannot land: surface tile {landingTileIndex} is occupied by {surfaceOccupant.name}.");
            return;
        }

        if (!occ.TrySetOccupant(landingTileIndex, gameObject, TileLayer.Surface))
        {
            Debug.LogWarning($"[BaseUnit] {name} could not claim surface occupancy on tile {landingTileIndex} while exiting orbit.");
            return;
        }

        // Claim the surface first so landing cannot clear orbit occupancy and then fail the destination write.
        try
        {
            occ.ClearOccupantById(currentTileIndex, TileLayer.Orbit, gameObject.GetRuntimeId());
        }
        catch { }

        currentTileIndex = landingTileIndex;
        currentLayer = TileLayer.Surface;
        stackSlot = 0; // Landing units take slot 0

        // Position back on terrain surface
        PositionUnitOnSurface(landingTileIndex);
        UpdateWalkingState(false);

        // Exiting orbit consumes the unit's turn
        var cu2 = this as CombatUnit;
        if (cu2 != null) cu2.ConsumeAction();

        Debug.Log($"[BaseUnit] {name} has landed from orbit on tile {landingTileIndex}.");
    }

    /// <summary>
    /// Whether this unit is currently in orbit.
    /// </summary>
    public bool IsInOrbit => currentLayer == TileLayer.Orbit;

    /// <summary>
    /// Request movement to target tile. Delegates entirely to UnitMovementController.
    /// </summary>
    public virtual void MoveTo(int targetTileIndex)
    {
        if (UnitMovementController.Instance == null) return;
        if (this is CombatUnit combatUnit)
        {
            var representative = CampaignArmyService.GetRepresentative(combatUnit);
            if (representative != null && representative != combatUnit)
            {
                representative.MoveTo(targetTileIndex);
                return;
            }
            // Army movement always leaves Defense Mode as a group. Keeping this here makes
            // every UI, AI, and queued-order call site obey the same rule.
            CampaignArmyService.ExitDefenseMode(representative ?? combatUnit);
        }
        else ClearFortify();
        UnitMovementController.Instance.IssueMove(this, targetTileIndex);
    }

    public virtual void Fortify()
    {
        moveOrderPath = null;
        moveOrderNextStep = 0;
        try { UnitMovementController.Instance?.StopMoveForUnit(this); } catch { }
        UpdateWalkingState(false);
        SetFortified(true);
    }

    public virtual void ClearFortify()
    {
        SetFortified(false);
    }

    protected void SetFortified(bool fortified)
    {
        if (isFortified == fortified) return;
        isFortified = fortified;
        MarkCombatStateChanged();
        SetAnimatorBoolForFormation(isFortifiedHash, fortified);

        try { GameEventManager.Instance?.RaiseMovePointsChanged(this, currentMovePoints, currentMovePoints); } catch { }
    }

    protected float ApplyFortifyDefenseBonus(float defenseValue)
    {
        return isFortified ? defenseValue * 1.10f : defenseValue;
    }

    /// <summary>
    /// Movement legality checks run thousands of times per AI turn. Their rejection reasons are
    /// only logged when this is switched on for debugging.
    /// </summary>
    public static bool LogMovementRejections = false;

    /// <summary>
    /// Whether the tile is a valid destination in principle for this unit (passable,
    /// correct terrain type, not impassable cost). Does NOT check movement points or
    /// current occupancy, so it is safe to use for multi-turn move orders where the
    /// unit will not enter the tile this turn.
    /// </summary>
    public bool CanReachTile(int tileIndex)
    {
        var cu = this as CombatUnit;
        if (cu != null && cu.hasActedThisTurn)
        {
            if (LogMovementRejections) Debug.LogWarning($"[BaseUnit] CanReachTile false: hasActedThisTurn unit={name} tile={tileIndex}");
            return false;
        }

        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        var td = ts != null ? ts.GetTileData(tileIndex) : null;
        if (td == null || !td.isPassable)
        {
            if (LogMovementRejections) Debug.LogWarning($"[BaseUnit] CanReachTile false: tileData null or not passable unit={name} tile={tileIndex}");
            return false;
        }

        if (!UnitLayerRules.CanUnitUseTileOnCurrentLayer(this, td))
        {
            if (LogMovementRejections) Debug.LogWarning($"[BaseUnit] CanReachTile false: unit={name} cannot use layer={currentLayer} on tile={tileIndex}");
            return false;
        }

        if (currentLayer == TileLayer.Orbit) return true;

        if (HexEdgeTraversal.TryGetDirection(ts, currentTileIndex, tileIndex, out _)
            && !HexEdgeTraversal.CanCross(ts, currentTileIndex, tileIndex, this))
        {
            if (LogMovementRejections) Debug.LogWarning($"[BaseUnit] CanReachTile false: impassable cliff unit={name} from={currentTileIndex} to={tileIndex}");
            return false;
        }

        int moveCost = BiomeHelper.GetMovementCost(td, this);
        if (moveCost >= 99)
        {
            if (LogMovementRejections) Debug.LogWarning($"[BaseUnit] CanReachTile false: impassable cost={moveCost} unit={name} tile={tileIndex}");
            return false;
        }

        if (currentLayer == TileLayer.Surface && !td.isLand)
        {
            bool isNaval = cu != null && cu.data != null &&
                (CombatUnitData.IsNavalCategory(cu.data.unitType) || cu.data.unitType == CombatCategory.SeaPlane);
            if (!isNaval)
            {
                if (LogMovementRejections) Debug.LogWarning($"[BaseUnit] CanReachTile false: requires naval unit unit={name} tile={tileIndex}");
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Single source of truth for whether this unit can move to a tile.
    /// Handles all unit types: orbit, naval, land, worker, move-point checks.
    /// Uses the same movement-cost threshold (>= 99) as FindPath so the two
    /// never disagree on passability.
    /// </summary>
    public bool CanMoveTo(int tileIndex) => CanMoveToFrom(currentTileIndex, tileIndex);

    // Path validation must use the predecessor of this step, even on a detour back
    // to a tile adjacent to the unit's original position.
    internal bool CanMoveToFrom(int fromTile, int tileIndex)
    {
        // CombatUnit: turn-consuming actions (orbit entry/exit) block further movement
        var cu = this as CombatUnit;
        if (cu != null && cu.hasActedThisTurn)
        {
            if (LogMovementRejections) Debug.LogWarning($"[BaseUnit] CanMoveTo false: hasActedThisTurn unit={name} tile={tileIndex}");
            return false;
        }

        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        var td = ts != null ? ts.GetTileData(tileIndex) : null;
        if (td == null || !td.isPassable)
        {
            if (LogMovementRejections) Debug.LogWarning($"[BaseUnit] CanMoveTo false: tileData null or not passable unit={name} tile={tileIndex}");
            return false;
        }

        if (!UnitLayerRules.CanUnitUseTileOnCurrentLayer(this, td))
        {
            if (LogMovementRejections) Debug.LogWarning($"[BaseUnit] CanMoveTo false: unit={name} cannot use layer={currentLayer} on tile={tileIndex}");
            return false;
        }

        // Orbit units: skip terrain rules, only check orbit-layer occupancy
        if (currentLayer == TileLayer.Orbit)
        {
            try
            {
                var occ = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;
                var occObj = occ != null ? occ.GetOccupantObjectWithFallback(tileIndex, TileLayer.Orbit) : null;
                if (occObj != null && occObj.GetRuntimeId() != gameObject.GetRuntimeId()) return false;
            }
            catch { }
            return true;
        }

        if (HexEdgeTraversal.TryGetDirection(ts, fromTile, tileIndex, out _)
            && !HexEdgeTraversal.CanCross(ts, fromTile, tileIndex, this))
        {
            if (LogMovementRejections) Debug.LogWarning($"[BaseUnit] CanMoveTo false: impassable cliff unit={name} from={currentTileIndex} to={tileIndex}");
            return false;
        }

        // Movement cost — single source of truth shared with FindPath
        int moveCost = BiomeHelper.GetMovementCost(td, this);
        if (moveCost >= 99)
        {
            if (LogMovementRejections) Debug.LogWarning($"[BaseUnit] CanMoveTo false: impassable cost={moveCost} unit={name} tile={tileIndex}");
            return false;
        }

        // Land / water rules
        bool canTraverseLava = td.biome == Biome.Lava && BiomeHelper.CanUnitTraverseLava(this);
        if (currentLayer == TileLayer.Surface && !td.isLand && !canTraverseLava)
        {
            // Only specific naval CombatUnit types may enter water
            bool isNaval = cu != null && cu.data != null &&
                (CombatUnitData.IsNavalCategory(cu.data.unitType) || cu.data.unitType == CombatCategory.SeaPlane);
            if (!isNaval)
            {
                if (LogMovementRejections) Debug.LogWarning($"[BaseUnit] CanMoveTo false: requires naval unit unit={name} tile={tileIndex}");
                return false;
            }
        }

        // Move-point check for units with turn-based movement. Any unit with at
        // least 1 MP can enter the next tile, even when the full movement cost
        // is higher than its remaining MP; DeductMovePoints clamps the result
        // to zero after the move is committed.
        if (GetStartingMovePoints() > 0 && currentMovePoints < 1)
        {
            if (LogMovementRejections) Debug.LogWarning($"[BaseUnit] CanMoveTo false: no MP remaining current={currentMovePoints} requiredAtLeast=1 fullCost={moveCost} unit={name} tile={tileIndex}");
            return false;
        }

        // Campaign occupancy is army-token based. A friendly army is a legal destination
        // only when both armies can merge within the receiving army's capacity.
        try
        {
            var occ = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;
            if (occ != null)
            {
                var allIds = occ.GetAllOccupantIds(tileIndex, currentLayer);
                if (allIds.Count > 0)
                {
                    int selfId = gameObject.GetRuntimeId();
                    bool hasCity = false;
                    bool hasEnemyOrNonUnit = false;
                    Civilization myOwner = this.owner;

                    foreach (int id in allIds)
                    {
                        if (id == selfId) continue;
                        var obj = UnitRegistry.GetObject(id);
                        if (obj == null) continue;
                        if (obj.GetComponent<City>() != null) { hasCity = true; break; }
                        var otherUnit = obj.GetComponent<BaseUnit>();
                        if (otherUnit != null)
                        {
                            if (otherUnit.owner != myOwner) { hasEnemyOrNonUnit = true; break; }
                            if (cu == null || otherUnit is not CombatUnit otherCombat)
                            {
                                hasEnemyOrNonUnit = true;
                                break;
                            }

                            int combined = CampaignArmyService.GetMembers(cu).Count
                                + CampaignArmyService.GetMembers(otherCombat).Count;
                            if (cu.MilitaryFormationId == otherCombat.MilitaryFormationId
                                || combined <= myOwner.GetMaxArmySize())
                                continue;

                            hasEnemyOrNonUnit = true;
                            break;
                        }
                        else
                        {
                            // An army may stand at its own civilization's Band or Herd camp.
                            if (cu != null && TileOccupancyManager.IsFriendlyCamp(obj, myOwner)) continue;
                            hasEnemyOrNonUnit = true; break;
                        }
                    }

                    if (hasCity)
                    {
                        if (LogMovementRejections) Debug.LogWarning($"[BaseUnit] CanMoveTo false: tile occupied by city unit={name} tile={tileIndex}");
                        return false;
                    }
                    if (hasEnemyOrNonUnit)
                    {
                        if (LogMovementRejections) Debug.LogWarning($"[BaseUnit] CanMoveTo false: tile has enemy/non-stackable occupant unit={name} tile={tileIndex}");
                        return false;
                    }

                }
            }
        }
        catch { }

        return true;
    }

    /// <summary>
    /// Update the walking animation state
    /// </summary>
    public virtual void UpdateWalkingState(bool walking)
    {
        bool wasMoving = isMoving;
        SetAnimatorBoolForFormation(isWalkingHash, walking);
        SetAnimatorBoolForFormation(UnitAnimationDriver.Idle, !walking);
        isMoving = walking;
        if (walking) UnitSounds.Moves(this);
        _walkingStuckFrames = 0; // reset failsafe counter on any explicit state change
        if (!walking)
        {
            // Ensure any controller-side movement coroutine is stopped so the unit truly becomes idle.
            try { UnitMovementController.Instance?.StopMoveForUnit(this); } catch { }
        }
        
    }

    // Failsafe: detect stuck walking animation
    private int _walkingStuckFrames = 0;
    private Vector3 _lastFailsafePos;

    HexMapChunkManager wrapOwner;
    internal HexMapChunkManager WrapOwner => wrapOwner;
    int wrapTile = -1, wrapPlanet = -1;
    void TrackWrappedTile()
    {
        if (currentTileIndex < 0 || currentLayer != TileLayer.Surface)
        {
            if (wrapOwner) wrapOwner.UnregisterObjectForWrap(gameObject);
            wrapOwner = null;
            return;
        }
        if (isMoving) return;
        if (wrapOwner && wrapOwner.IsBuilt && wrapTile == currentTileIndex && wrapPlanet == planetIndex &&
            wrapOwner.PlanetGenerator && wrapOwner.PlanetGenerator.planetIndex == planetIndex && wrapOwner.RegisteredAt(gameObject, currentTileIndex)) return;
        var map = TileSystem.GetForPlanet(planetIndex)?.ResolveTerrainRenderer();
        if (wrapOwner && map != wrapOwner) wrapOwner.UnregisterObjectForWrap(gameObject);
        wrapOwner = map;
        if (!map || !map.IsBuilt) return;
        wrapPlanet = planetIndex;
        wrapTile = currentTileIndex;
        map.RegisterObjectForWrapAtTile(currentTileIndex, gameObject);
    }

    protected virtual void LateUpdate()
    {
        TrackWrappedTile();
        animationDriver?.Tick();
        // If the unit says it's moving but hasn't actually changed position for 30+ frames,
        // force-clear the walking state. This catches coroutine interruption edge cases.
        if (isMoving)
        {
            bool hasActiveMove = false;
            try { hasActiveMove = UnitMovementController.Instance != null && UnitMovementController.Instance.HasActiveMove(this); } catch { }

            if (hasActiveMove)
            {
                _walkingStuckFrames = 0;
            }
            else if (Vector3.SqrMagnitude(transform.position - _lastFailsafePos) < 0.0001f)
            {
                _walkingStuckFrames++;
                if (_walkingStuckFrames > 30) // ~0.5s at 60fps
                {
                    Debug.LogWarning($"[BaseUnit] {gameObject.name} FAILSAFE: Walking stuck for {_walkingStuckFrames} frames at {transform.position}. Forcing idle.");
                    UpdateWalkingState(false);
                }
            }
            else
            {
                _walkingStuckFrames = 0;
            }
        }
        _lastFailsafePos = transform.position;
    }

    /// <summary>
    /// Position unit on surface (flat-only). Places unit at terrain surface with proper height.
    /// </summary>
    protected virtual void PositionUnitOnSurface(int tileIndex)
    {
        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        if (ts == null) return;
        Vector3 flatCenter = ts.GetTileSurfacePosition(tileIndex);
        transform.position = flatCenter;

        Vector3 forward = transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
        transform.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
        currentTileIndex = tileIndex;

        // Register with tile occupancy so tile-based selection (WorldPicker → GetUnitOnTile) works
        RegisterOccupancy(tileIndex);
    }

    /// <summary>
    /// Register this unit with the TileOccupancyManager for the given tile.
    /// Called after currentTileIndex is set so tile-click selection can find us.
    /// </summary>
    protected void RegisterOccupancy(int tileIndex)
    {
        if (tileIndex < 0) return;
        if (this is CombatUnit combatUnit && !CampaignArmyService.IsRepresentative(combatUnit))
            return;
        try
        {
            var occ = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;
            if (occ != null)
            {
                // Clear old tile occupancy if moving to a different tile
                if (currentTileIndex >= 0 && currentTileIndex != tileIndex)
                {
                    occ.ClearOccupantById(currentTileIndex, currentLayer, gameObject.GetRuntimeId());
                }
                int slot = occ.TryAddToStack(tileIndex, currentLayer, gameObject, 1);
                if (slot < 0)
                {
                    // Fallback to slot 0 for backward compat (non-stacking units)
                    if (!occ.TrySetOccupant(tileIndex, gameObject, currentLayer))
                        Debug.LogWarning($"[BaseUnit] RegisterOccupancy could not claim tile {tileIndex} for {name} on layer {currentLayer}.");
                    else
                        stackSlot = 0;
                }
                else
                {
                    stackSlot = slot;
                }
            }
        }
        catch (System.Exception ex) { Debug.LogWarning($"[BaseUnit] RegisterOccupancy failed for {name}: {ex.Message}"); }
    }


    public bool CanTransitionToLayer(TileLayer targetLayer, out string reason)
    {
        reason = string.Empty;
        if (currentTileIndex < 0) { reason = "unit is not on a tile"; return false; }
        if (targetLayer == currentLayer) return true;
        if (!UnitLayerRules.CanUnitTransitionBetweenLayers(this, currentLayer, targetLayer))
        {
            reason = $"{UnitName} cannot transition from {currentLayer} to {targetLayer}";
            return false;
        }

        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        var tileData = ts != null ? ts.GetTileData(currentTileIndex) : null;
        if (!UnitLayerRules.CanUnitUseTileOnLayer(this, tileData, targetLayer))
        {
            reason = $"target layer {targetLayer} is not valid on this tile";
            return false;
        }

        var occ = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;
        if (occ != null)
        {
            if (!occ.CanJoinStack(currentTileIndex, targetLayer, 1))
            {
                reason = $"no available {targetLayer} stack slot";
                return false;
            }
        }

        return true;
    }

    public bool TryTransitionToLayer(TileLayer targetLayer)
    {
        if (!CanTransitionToLayer(targetLayer, out var reason))
        {
            if (Application.isEditor || Debug.isDebugBuild) Debug.LogWarning($"[BaseUnit] Layer transition failed for {name}: {reason}");
            return false;
        }

        if (targetLayer == currentLayer) return true;

        var occ = TileOccupancyManager.GetForPlanet(planetIndex) ?? TileOccupancyManager.Instance;
        TileLayer oldLayer = currentLayer;
        int newSlot = -1;
        if (occ != null)
        {
            newSlot = occ.TryAddToStack(currentTileIndex, targetLayer, gameObject, 1);
            if (newSlot < 0) return false;
            try { occ.ClearOccupantById(currentTileIndex, oldLayer, gameObject.GetRuntimeId()); } catch { }
        }

        currentLayer = targetLayer;
        if (newSlot >= 0) stackSlot = newSlot;

        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        if (ts != null)
        {
            Vector3 pos = ts.GetTileSurfacePosition(currentTileIndex);
            if (targetLayer == TileLayer.Orbit) pos += Vector3.up * PlanetGenerator.GetOrbitHeight(planetIndex);
            transform.position = pos;
            ApplyStackOffset();
        }

        return true;
    }

    #endregion

    #region UI Label

    /// <summary>
    /// Initialize the unit label UI
    /// </summary>
    protected virtual void InitializeUnitLabel()
    {
        if (unitLabelPrefab != null && unitLabelInstance == null)
        {
            Transform anchor = labelAnchor != null ? labelAnchor : transform;
            var labelGO = Instantiate(unitLabelPrefab, anchor);
            unitLabelInstance = labelGO.GetComponent<UnitLabel>();
            if (unitLabelInstance != null)
            {
                string ownerName = owner != null && owner.civData != null 
                    ? owner.civData.civName : "Unknown";
                unitLabelInstance.Initialize(anchor, UnitName, ownerName, currentHealth, MaxHealth);

                // Disable raycast on label text
                var textComponents = unitLabelInstance.GetComponentsInChildren<TextMeshProUGUI>();
                foreach (var txt in textComponents)
                {
                    if (txt != null) txt.raycastTarget = false;
                }
            }
        }
    }

    /// <summary>
    /// Update the unit label with current health
    /// </summary>
    protected virtual void UpdateUnitLabel()
    {
        if (unitLabelInstance != null)
        {
            string ownerName = owner != null && owner.civData != null 
                ? owner.civData.civName : "Unknown";
            unitLabelInstance.UpdateLabel(UnitName, ownerName, currentHealth, MaxHealth);
        }
    }

    protected void ShowHealthChangePopup(int amount)
    {
        if (amount == 0 || !gameObject.activeInHierarchy) return;

        Transform anchor = labelAnchor != null ? labelAnchor : transform;
        GameObject popupGO = new GameObject("HealthChangePopup");
        popupGO.transform.SetParent(anchor, false);
        popupGO.transform.localPosition = new Vector3(0f, healthPopupVerticalOffset, 0f);
        popupGO.transform.localRotation = Quaternion.identity;
        popupGO.transform.localScale = Vector3.one * healthPopupScale;

        var popupText = popupGO.AddComponent<TextMeshPro>();
        if (TMP_Settings.defaultFontAsset != null)
            popupText.font = TMP_Settings.defaultFontAsset;
        popupText.text = amount > 0 ? $"+{amount}" : amount.ToString();
        // Font size configurable via Inspector
        popupText.fontSize = healthPopupFontSize;
        popupText.alignment = TextAlignmentOptions.Center;
        popupText.textWrappingMode = TextWrappingModes.NoWrap;
        popupText.color = amount > 0 ? HealPopupColor : DamagePopupColor;
        popupText.outlineWidth = 0.18f;
        popupText.outlineColor = HealthPopupOutlineColor;
        popupText.raycastTarget = false;

        var popupRenderer = popupGO.GetComponent<MeshRenderer>();
        if (popupRenderer != null)
        {
            popupRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            popupRenderer.receiveShadows = false;
            popupRenderer.sortingOrder = 100;
        }

        StartCoroutine(AnimateHealthChangePopup(popupGO.transform, popupText));
    }

    private System.Collections.IEnumerator AnimateHealthChangePopup(Transform popupTransform, TextMeshPro popupText)
    {
        if (popupTransform == null || popupText == null)
            yield break;

        Camera worldCamera = Camera.main;
        Vector3 startLocalPosition = popupTransform.localPosition;
        Vector3 endLocalPosition = startLocalPosition + Vector3.up * healthPopupRiseDistance;
        Color baseColor = popupText.color;
        float elapsed = 0f;

        while (elapsed < healthPopupDuration)
        {
            if (popupTransform == null || popupText == null)
                yield break;

            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / healthPopupDuration);
            popupTransform.localPosition = Vector3.Lerp(startLocalPosition, endLocalPosition, t);

            if (worldCamera == null)
                worldCamera = Camera.main;
            if (worldCamera != null)
                popupTransform.rotation = worldCamera.transform.rotation;

            Color fadedColor = baseColor;
            fadedColor.a = 1f - t;
            popupText.color = fadedColor;
            yield return null;
        }

        if (popupTransform != null)
            Destroy(popupTransform.gameObject);
    }

    #endregion

    #region Utility Methods

    /// <summary>
    /// Check if animator has a specific parameter
    /// </summary>
    protected bool HasParameter(Animator anim, int paramHash)
    {
        if (anim == null) return false;
        foreach (var param in anim.parameters)
        {
            if (param.nameHash == paramHash)
                return true;
        }
        return false;
    }

    public virtual int GetSituationalAttackAddAgainst(BaseUnit target) => 0;
    public virtual float GetSituationalAttackPctAgainst(BaseUnit target) => 0f;
    public virtual int GetSituationalDefenseAddAgainst(BaseUnit attacker) => 0;
    public virtual float GetSituationalDefensePctAgainst(BaseUnit attacker) => 0f;

    #endregion

    #region Abstract Methods (must be implemented by subclasses)

    /// <summary>
    /// Reset unit for new turn (restore points, check hazards, etc.)
    /// </summary>
    public abstract void ResetForNewTurn();

    // -------------------------
    // Movement point APIs (unified for all unit types)
    // -------------------------
    /// <summary>
    /// Current move points remaining this turn. Managed by BaseUnit so all units share the same API.
    /// </summary>
    public int currentMovePoints { get; protected set; }

    [System.NonSerialized] private bool resourceUpkeepSatisfied = true;
    [System.NonSerialized] private ResourceUpkeepFailureBehavior resourceUpkeepFailureBehavior = ResourceUpkeepFailureBehavior.Deactivate;
    [System.NonSerialized] private float resourceUpkeepFailureDebuffMultiplier = 1f;

    public bool IsResourceUpkeepSatisfied => resourceUpkeepSatisfied;
    public bool IsDeactivatedByResourceUpkeep => !resourceUpkeepSatisfied && resourceUpkeepFailureBehavior == ResourceUpkeepFailureBehavior.Deactivate;
    public bool IsDebuffedByResourceUpkeep => !resourceUpkeepSatisfied && resourceUpkeepFailureBehavior == ResourceUpkeepFailureBehavior.Debuff;
    public float ResourceUpkeepDebuffMultiplier => IsDebuffedByResourceUpkeep ? Mathf.Clamp01(resourceUpkeepFailureDebuffMultiplier) : 1f;

    public void SetResourceUpkeepState(bool satisfied, ResourceUpkeepFailureBehavior failureBehavior, float debuffMultiplier)
    {
        resourceUpkeepSatisfied = satisfied;
        resourceUpkeepFailureBehavior = failureBehavior;
        resourceUpkeepFailureDebuffMultiplier = Mathf.Clamp01(debuffMultiplier);
        MarkCombatStateChanged();
        ApplyResourceUpkeepToCurrentActionPools();
    }

    protected int ApplyResourceUpkeepToTurnPoints(int amount)
    {
        if (IsDeactivatedByResourceUpkeep)
            return 0;

        if (IsDebuffedByResourceUpkeep)
            return Mathf.Max(0, Mathf.FloorToInt(amount * ResourceUpkeepDebuffMultiplier));

        return amount;
    }

    protected float ApplyResourceUpkeepToStat(float value)
    {
        if (IsDeactivatedByResourceUpkeep)
            return 0f;

        if (IsDebuffedByResourceUpkeep)
            return value * ResourceUpkeepDebuffMultiplier;

        return value;
    }

    private void ApplyResourceUpkeepToCurrentActionPools()
    {
        int oldMove = currentMovePoints;
        int moveCap = ApplyResourceUpkeepToTurnPoints(currentMovePoints);
        currentMovePoints = Mathf.Min(currentMovePoints, moveCap);
        if (oldMove != currentMovePoints)
            try { GameEventManager.Instance?.RaiseMovePointsChanged(this, oldMove, currentMovePoints); } catch { }

        int oldAttackPoints = currentAttackPoints;
        int attackCap = ApplyResourceUpkeepToTurnPoints(currentAttackPoints);
        currentAttackPoints = Mathf.Min(currentAttackPoints, attackCap);
        if (oldAttackPoints != currentAttackPoints)
            try { GameEventManager.Instance?.RaiseAttackPointsChanged(this, oldAttackPoints, currentAttackPoints, MaxAttackPoints); } catch { }
    }

    /// <summary>
    /// Returns the starting movement points this unit would have at the beginning of a turn.
    /// Default implementation delegates to known unit types (WorkerUnit, CombatUnit animals).
    /// </summary>
    public virtual int GetStartingMovePoints()
    {
        // WorkerUnit has its own detailed calculation; delegate to it when available.
        var w = this as WorkerUnit;
        if (w != null) return w.GetStartingMovePoints();

        // CombatUnit may have animalMovePoints for animal-type units.
        var c = this as CombatUnit;
        if (c != null && c.data != null)
        {
            // Prefer a dedicated baseMovePoints if present (backwards-compatible), else fallback to animalMovePoints
            var fld = typeof(CombatUnitData).GetField("baseMovePoints");
            if (fld != null)
            {
                try { return (int)fld.GetValue(c.data); } catch { }
            }
            return c.data.animalMovePoints;
        }

        // Default: 0 (no turn-based movement by default unless data provides it)
        return 0;
    }

    /// <summary>Read-only turn movement budget using the same modifiers as movement restoration.</summary>
    public int GetTurnMovementBudget()
    {
        if (IsTrapped) return 0;
        int move = GetStartingMovePoints() + GetStatusEffectMovementModifier();
        if (hasWinterPenalty && IsWinterOnUnitPlanet())
            move = Mathf.Max(1, move - 1);
        move = InWeather(move);
        return ApplyResourceUpkeepToTurnPoints(Mathf.Max(0, move));
    }

    /// <summary>
    /// Deduct move points (safe to call for any unit). Clamps at zero.
    /// </summary>
    public virtual void DeductMovePoints(int amount)
    {
        int oldPts = currentMovePoints;
        currentMovePoints = Mathf.Max(0, currentMovePoints - amount);
        try { GameEventManager.Instance?.RaiseMovePointsChanged(this, oldPts, currentMovePoints); } catch { }
    }

    /// <summary>
    /// Restore movement points for a new turn using `GetStartingMovePoints` and applying global penalties (e.g., winter).
    /// Call this from subclass `ResetForNewTurn` implementations (recommended at start).
    /// </summary>
    public virtual void RestoreMovePointsForNewTurn()
    {
        int start = GetStartingMovePoints();
        if (IsTrapped)
        {
            currentMovePoints = 0;
            return;
        }

        int move = start;

        // Status effect movement modifiers
        move += GetStatusEffectMovementModifier();

        if (hasWinterPenalty && IsWinterOnUnitPlanet())
        {
            move = Mathf.Max(1, move - 1);
        }
        move = InWeather(move);
        move = Mathf.Max(0, move);
        move = ApplyResourceUpkeepToTurnPoints(move);
        int old = currentMovePoints;
        currentMovePoints = move;
        try { GameEventManager.Instance?.RaiseMovePointsChanged(this, old, currentMovePoints); } catch { }
    }

    // Rain softens the ground for everyone who walks or drives on it.
    private int InWeather(int move)
    {
        if (move <= 1 || currentLayer != TileLayer.Surface || Weather.On(Mathf.Max(0, planetIndex)) == WeatherKind.Clear) return move;
        var tile = (TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance)?.GetTileData(currentTileIndex);
        return Mathf.Max(1, move - Weather.MovementLoss(Mathf.Max(0, planetIndex), tile));
    }

    private bool IsWinterOnUnitPlanet()
    {
        var climate = ClimateManager.Instance;
        if (climate == null) return false;
        int climatePlanetIndex = planetIndex >= 0
            ? planetIndex
            : GameManager.Instance != null ? GameManager.Instance.currentPlanetIndex : 0;
        return climate.GetSeasonForPlanet(climatePlanetIndex) == Season.Winter;
    }

    protected bool IsImmuneToMosquitoes()
    {
        if (this is CombatUnit combatUnit)
        {
            if (combatUnit.data != null)
            {
                var ut = combatUnit.data.unitType;
                if (ut == CombatCategory.Animal || CombatUnitData.IsAirCategory(ut) || CombatUnitData.IsNavalCategory(ut))
                    return true;
            }

            return combatUnit.data != null && combatUnit.data.immuneToMosquitoes;
        }

        if (this is WorkerUnit workerUnit)
            return workerUnit.data != null && workerUnit.data.immuneToMosquitoes;

        return true;
    }

    protected bool IsImmuneToLava()
    {
        if (this is CombatUnit combatUnit)
        {
            if (combatUnit.data == null)
                return false;

            if (combatUnit.data.immuneToLava || combatUnit.data.unitType == CombatCategory.LavaSwimmer)
                return true;

            if (combatUnit.data is DemonUnitData demonData)
                return demonData.canCrossLava;

            return false;
        }

        if (this is WorkerUnit workerUnit)
            return workerUnit.data != null && workerUnit.data.immuneToLava;

        return false;
    }

    protected bool TryGetEnvironmentalDamagePercent(HexTileData tileData, out float damagePercent)
    {
        damagePercent = 0f;

        if (tileData == null || currentLayer != TileLayer.Surface)
            return false;

        if (isStored || storedInImprovement != null || storedInHerd != null)
            return false;

        if (this is CombatUnit combatUnit && combatUnit.IsTransported)
            return false;

        if (!BiomeHelper.IsDamagingBiome(tileData.biome))
            return false;

        if (tileData.biome == Biome.Lava && IsImmuneToLava())
            return false;

        if (tileData.biome == Biome.Desert && this is CombatUnit desertUnit
            && desertUnit.data != null && desertUnit.data.uniqueAbilities != null
            && desertUnit.data.uniqueAbilities.immuneToDesertAttrition)
            return false;

        damagePercent = BiomeHelper.GetBiomeDamage(tileData.biome);
        if (damagePercent <= 0f)
            return false;

        if (owner != null)
        {
            try
            {
                damagePercent *= owner.GetAttritionModifierTotals(null, null).BiomeDamageMultiplier;
            }
            catch
            {
            }
        }

        return damagePercent > 0f;
    }

    protected void ApplyMosquitoDamageIfNeeded(string unitDisplayName)
    {
        if (owner == null || owner.civData == null)
            return;

        if (owner.IsImmuneToMosquitoDamage())
            return;

        // Stored/sheltered units, transported units, and any non-surface unit are immune.
        if (isStored || storedInImprovement != null || storedInHerd != null)
            return;

        if (this is CombatUnit combatUnit && combatUnit.IsTransported)
            return;

        if (currentTileIndex < 0 || currentLayer != TileLayer.Surface)
            return;

        if (IsImmuneToMosquitoes())
            return;

        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        var tileData = ts != null ? ts.GetTileData(currentTileIndex) : null;
        if (tileData == null || !tileData.hasMosquitoes)
            return;

        int damageAmount = Mathf.Max(1, Mathf.CeilToInt(MaxHealth * MosquitoDamagePercent));
        ApplyDamage(damageAmount);

        if (owner.isPlayerControlled)
        {
            string tileLabel = !string.IsNullOrWhiteSpace(tileData.continentName) ? tileData.continentName : "mosquito-infested territory";
            UIManager.Instance?.ShowNotification($"{unitDisplayName} took {damageAmount} mosquito damage in {tileLabel}!");
        }
    }

    #endregion
}
