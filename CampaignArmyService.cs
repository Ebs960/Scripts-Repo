using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Resolves persistent campaign armies from CombatUnits that share a military formation ID.
/// CombatUnits remain the authoritative member state; one representative occupies and renders
/// on the campaign map while tactical battles expand the members into separate battle units.
/// </summary>
public static class CampaignArmyService
{
    public const int DefaultArmySize = 4;

    /// <summary>
    /// Resolves the civilization-authored campaign army prefab for the army's current age.
    /// Army membership remains CombatUnit-only; this prefab is presentation, not a unit.
    /// </summary>
    public static GameObject GetPresentationPrefab(CombatUnit unit)
    {
        return unit != null && unit.owner != null ? unit.owner.GetCampaignArmyPrefab() : null;
    }

    public static string EnsureArmyIdentity(CombatUnit unit)
    {
        if (unit == null)
            return string.Empty;

        string armyId = unit.EnsureMilitaryFormationIdentity();
        if (unit.stackSlot < 0)
            unit.stackSlot = 0;
        return armyId;
    }

    public static bool IsLandArmy(CombatUnit unit) =>
        unit != null && unit.owner != null && !unit.isPackedInSpaceFleet && !unit.isStored
        && !unit.IsBandGarrisoned && unit.storedInHerd == null
        && ResolveFormationType(unit) == MilitaryFormationType.Army;

    public static bool HasInitiatedBattleThisTurn(CombatUnit unit)
    {
        if (!IsLandArmy(unit)) return false;
        return GetMembers(unit).Any(member => member != null && member.HasInitiatedArmyBattleThisTurn);
    }

    public static void MarkBattleInitiated(CombatUnit unit)
    {
        if (!IsLandArmy(unit)) return;
        foreach (var member in GetMembers(unit))
            if (member != null) member.MarkArmyBattleInitiated();
    }

    // ── Formation index ──
    // Membership is derived state: a formation is every roster unit sharing a formation ID.
    // Scanning the roster for each query made army lookups O(roster); the index groups each
    // civilization's roster once and is rebuilt only after something that defines membership
    // changes (formation ID, roster order slot, ownership, death, attachments, roster size).

    /// <summary>Everything a UI badge or rule check needs to know about one formation.</summary>
    public readonly struct FormationSummary
    {
        public readonly CombatUnit Representative;
        public readonly int MemberCount;
        public readonly int Capacity;
        public readonly int AttachedCivilianCount;

        public FormationSummary(CombatUnit representative, int memberCount, int capacity, int attachedCivilianCount)
        {
            Representative = representative;
            MemberCount = memberCount;
            Capacity = capacity;
            AttachedCivilianCount = attachedCivilianCount;
        }
    }

    private sealed class Formation
    {
        public readonly List<CombatUnit> members = new List<CombatUnit>(4);
        public readonly List<WorkerUnit> civilians = new List<WorkerUnit>(0);
    }

    private sealed class OwnerIndex
    {
        public bool dirty = true;
        public int combatCount = -1;
        public int workerCount = -1;
        public int techCount = -1;
        public int capacity = DefaultArmySize;
        public readonly Dictionary<string, Formation> byId = new Dictionary<string, Formation>(StringComparer.Ordinal);
    }

    private sealed class OwnerComparer : IEqualityComparer<Civilization>
    {
        public bool Equals(Civilization x, Civilization y) => ReferenceEquals(x, y);
        public int GetHashCode(Civilization obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
    }

    private static readonly Dictionary<Civilization, OwnerIndex> ownerIndexes =
        new Dictionary<Civilization, OwnerIndex>(new OwnerComparer());
    private static readonly Stack<Formation> formationPool = new Stack<Formation>();
    private static readonly List<Civilization> deadOwnerScratch = new List<Civilization>();

    /// <summary>
    /// Raised when a civilization's formations may have changed (null means every civilization).
    /// Raised once per change burst: again only after the index has been read and rebuilt.
    /// </summary>
    public static event Action<Civilization> FormationsChanged;

    /// <summary>Diagnostics for the benchmark report.</summary>
    public static long IndexRebuilds, IndexedQueries;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void ResetIndex()
    {
        ownerIndexes.Clear();
        formationPool.Clear();
        IndexRebuilds = 0;
        IndexedQueries = 0;
    }

    /// <summary>
    /// Call when something that defines formation membership changed for a civilization's units.
    /// Units call this themselves for formation ID, roster slot, ownership and death.
    /// </summary>
    public static void MarkMembershipChanged(Civilization owner)
    {
        if (ReferenceEquals(owner, null))
        {
            bool any = false;
            foreach (var index in ownerIndexes.Values)
            {
                any |= !index.dirty;
                index.dirty = true;
            }
            if (any || ownerIndexes.Count == 0) FormationsChanged?.Invoke(null);
            return;
        }

        if (!ownerIndexes.TryGetValue(owner, out var ownerIndex))
            ownerIndexes.Add(owner, ownerIndex = new OwnerIndex { dirty = false });
        if (ownerIndex.dirty) return;
        ownerIndex.dirty = true;
        FormationsChanged?.Invoke(owner);
    }

    private static OwnerIndex GetIndex(Civilization owner)
    {
        if (!ownerIndexes.TryGetValue(owner, out var index))
        {
            PruneDestroyedOwners();
            ownerIndexes.Add(owner, index = new OwnerIndex());
        }

        int combatCount = owner.combatUnits != null ? owner.combatUnits.Count : 0;
        int workerCount = owner.workerUnits != null ? owner.workerUnits.Count : 0;
        int techCount = owner.researchedTechs != null ? owner.researchedTechs.Count : 0;
        if (!index.dirty && index.combatCount == combatCount && index.workerCount == workerCount && index.techCount == techCount)
            return index;

        foreach (var formation in index.byId.Values)
        {
            formation.members.Clear();
            formation.civilians.Clear();
            if (formationPool.Count < 256) formationPool.Push(formation);
        }
        index.byId.Clear();

        var roster = owner.combatUnits;
        if (roster != null)
        {
            for (int i = 0; i < roster.Count; i++)
            {
                var candidate = roster[i];
                if (candidate == null) continue;
                string id = candidate.MilitaryFormationId;
                if (string.IsNullOrEmpty(id)) continue;
                if (!index.byId.TryGetValue(id, out var formation))
                {
                    formation = formationPool.Count > 0 ? formationPool.Pop() : new Formation();
                    index.byId.Add(id, formation);
                }
                formation.members.Add(candidate);
            }
        }
        foreach (var formation in index.byId.Values)
            if (formation.members.Count > 1) formation.members.Sort(CompareArmyOrder);

        var workers = owner.workerUnits;
        if (workers != null)
        {
            for (int i = 0; i < workers.Count; i++)
            {
                var worker = workers[i];
                if (worker == null) continue;
                string id = worker.AttachedArmyFormationId;
                if (string.IsNullOrEmpty(id) || !index.byId.TryGetValue(id, out var formation)) continue;
                formation.civilians.Add(worker);
            }
        }

        index.capacity = owner.GetMaxArmySize();
        index.combatCount = combatCount;
        index.workerCount = workerCount;
        index.techCount = techCount;
        index.dirty = false;
        IndexRebuilds++;
        return index;
    }

    private static void PruneDestroyedOwners()
    {
        deadOwnerScratch.Clear();
        foreach (var owner in ownerIndexes.Keys)
            if (owner == null) deadOwnerScratch.Add(owner);
        for (int i = 0; i < deadOwnerScratch.Count; i++) ownerIndexes.Remove(deadOwnerScratch[i]);
        deadOwnerScratch.Clear();
    }

    // The formation a unit belongs to, or null when the unit is not a roster member of one.
    private static Formation FindFormation(CombatUnit unit, string armyId, out OwnerIndex index)
    {
        index = null;
        var owner = unit.owner;
        if (owner == null || owner.combatUnits == null) return null;
        index = GetIndex(owner);
        if (!index.byId.TryGetValue(armyId, out var formation)) return null;

        // A member destroyed without passing through the normal death path leaves a dead
        // reference behind; rebuild once so callers never see it.
        var members = formation.members;
        for (int i = 0; i < members.Count; i++)
        {
            if (members[i] != null) continue;
            index.dirty = true;
            index = GetIndex(owner);
            index.byId.TryGetValue(armyId, out formation);
            break;
        }
        return formation;
    }

    public static List<CombatUnit> GetMembers(CombatUnit unit)
    {
        var members = new List<CombatUnit>();
        GetMembers(unit, members);
        return members;
    }

    /// <summary>Fills <paramref name="members"/> with the unit's formation in roster order.</summary>
    public static void GetMembers(CombatUnit unit, List<CombatUnit> members)
    {
        members.Clear();
        if (unit == null)
            return;

        string armyId = EnsureArmyIdentity(unit);
        if (unit.owner == null || unit.owner.combatUnits == null)
        {
            members.Add(unit);
            return;
        }

        IndexedQueries++;
        var formation = FindFormation(unit, armyId, out _);
        if (formation != null) members.AddRange(formation.members);

        // A unit not (yet) on its owner's roster still counts as part of its own formation.
        if (!members.Contains(unit))
        {
            members.Add(unit);
            members.Sort(CompareArmyOrder);
        }
    }

    public static CombatUnit GetRepresentative(CombatUnit unit)
    {
        GetSummary(unit, out var representative);
        return representative;
    }

    public static int GetSummary(CombatUnit unit, out CombatUnit representative)
    {
        representative = unit;
        if (unit == null) return 0;

        string armyId = EnsureArmyIdentity(unit);
        if (unit.owner == null || unit.owner.combatUnits == null) return 1;

        IndexedQueries++;
        var formation = FindFormation(unit, armyId, out _);
        if (formation == null || formation.members.Count == 0) return 1;

        var members = formation.members;
        var first = members[0];
        bool includesUnit = ReferenceEquals(first, unit) || members.Contains(unit);
        if (includesUnit || CompareArmyOrder(first, unit) < 0) representative = first;
        return includesUnit ? members.Count : members.Count + 1;
    }

    /// <summary>
    /// Member count, representative, capacity and attached civilians for a unit's formation,
    /// answered from the index without touching the roster.
    /// </summary>
    public static FormationSummary GetFormationSummary(CombatUnit unit)
    {
        if (unit == null) return default;
        int count = GetSummary(unit, out var representative);
        var owner = unit.owner;
        if (owner == null || owner.combatUnits == null)
            return new FormationSummary(representative, count, count, 0);

        var formation = FindFormation(unit, unit.MilitaryFormationId, out var index);
        return new FormationSummary(representative, count, index.capacity,
            formation != null ? formation.civilians.Count : 0);
    }

    /// <summary>
    /// Civilians attached to the unit's formation, in roster order. False when the formation is
    /// not indexed (the army is not on its owner's roster). The list is live; copy before
    /// changing attachments while iterating.
    /// </summary>
    internal static bool TryGetIndexedCivilians(CombatUnit army, out IReadOnlyList<WorkerUnit> civilians)
    {
        civilians = null;
        if (army == null || army.owner == null || army.owner.combatUnits == null) return false;
        string id = army.MilitaryFormationId;
        if (string.IsNullOrEmpty(id)) return false;
        var formation = FindFormation(army, id, out _);
        if (formation == null) return false;
        civilians = formation.civilians;
        return true;
    }

    public static bool IsRepresentative(CombatUnit unit)
    {
        return unit != null && GetRepresentative(unit) == unit;
    }

    public static void RefreshPresentation(CombatUnit unit)
    {
        if (unit == null)
            return;

        var members = GetMembers(unit);
        // Hidden members do not follow the representative, so a newly shown one starts where it stood.
        Transform shown = null;
        for (int i = 0; i < members.Count; i++)
            if (members[i] != null && members[i].gameObject.activeSelf) { shown = members[i].transform; break; }
        for (int i = 0; i < members.Count; i++)
        {
            var member = members[i];
            if (member == null || member.gameObject == null || member.IsTransported || member.isStored)
                continue;

            if (member.isPackedInSpaceFleet)
            {
                if (member.gameObject.activeSelf) member.gameObject.SetActive(false);
                continue;
            }
            bool shouldBeVisible = i == 0;
            if (shouldBeVisible && !member.gameObject.activeSelf && shown != null && shown != member.transform)
                member.transform.SetPositionAndRotation(shown.position, shown.rotation);
            if (member.gameObject.activeSelf != shouldBeVisible)
                member.gameObject.SetActive(shouldBeVisible);
        }
    }

    /// <summary>
    /// Folds a detachment that never left its source tile back into the army it came from.
    /// A detachment only claims a tile by moving, so one left behind would be unreachable.
    /// </summary>
    public static bool ReturnDetachment(CombatUnit sourceArmy, CombatUnit detachment)
    {
        var receiving = GetRepresentative(sourceArmy);
        if (receiving == null || detachment == null) return false;
        foreach (var member in GetMembers(detachment))
        {
            member.moveOrderPath = null;
            member.moveOrderNextStep = 0;
        }
        return TryMerge(receiving, detachment, out _);
    }

    public static bool TryMerge(CombatUnit receivingArmy, CombatUnit joiningArmy, out string reason)
    {
        reason = string.Empty;
        if (receivingArmy == null || joiningArmy == null)
        {
            reason = "missing army";
            return false;
        }
        if (receivingArmy.owner == null || receivingArmy.owner != joiningArmy.owner)
        {
            reason = "armies must have the same owner";
            return false;
        }
        if (receivingArmy.planetIndex != joiningArmy.planetIndex
            || receivingArmy.currentTileIndex != joiningArmy.currentTileIndex
            || receivingArmy.currentLayer != joiningArmy.currentLayer)
        {
            reason = "armies must occupy the same campaign location";
            return false;
        }

        var receivingMembers = GetMembers(receivingArmy);
        var joiningMembers = GetMembers(joiningArmy);
        if (receivingMembers.Count == 0 || joiningMembers.Count == 0)
        {
            reason = "army has no members";
            return false;
        }
        if (receivingMembers[0].MilitaryFormationId == joiningMembers[0].MilitaryFormationId)
            return true;

        int capacity = receivingArmy.owner.GetMaxArmySize();
        if (!CanMergeMemberCounts(receivingMembers.Count, joiningMembers.Count, capacity))
        {
            reason = $"army capacity exceeded ({receivingMembers.Count + joiningMembers.Count}/{capacity})";
            return false;
        }

        bool battleInitiated = IsLandArmy(receivingArmy) &&
            (receivingMembers.Any(member => member.HasInitiatedArmyBattleThisTurn)
             || joiningMembers.Any(member => member.HasInitiatedArmyBattleThisTurn));
        if (battleInitiated)
        {
            foreach (var member in receivingMembers) member.MarkArmyBattleInitiated();
            foreach (var member in joiningMembers) member.MarkArmyBattleInitiated();
        }

        string armyId = receivingMembers[0].EnsureMilitaryFormationIdentity();
        string joiningArmyId = joiningMembers[0].MilitaryFormationId;
        string armyName = receivingMembers[0].MilitaryFormationName;
        MilitaryFormationType armyType = receivingMembers[0].MilitaryFormationType;
        for (int i = 0; i < receivingMembers.Count; i++)
            receivingMembers[i].stackSlot = i;
        for (int i = 0; i < joiningMembers.Count; i++)
        {
            joiningMembers[i].AssignMilitaryFormation(armyId, armyType, armyName);
            joiningMembers[i].stackSlot = receivingMembers.Count + i;
        }

        RefreshPresentation(receivingMembers[0]);
        CivilianAttachmentService.TransferOnMerge(receivingArmy.owner, joiningArmyId, armyId);
        return true;
    }

    public static void CreateSingletonArmy(CombatUnit unit)
    {
        if (unit == null)
            return;

        unit.AssignMilitaryFormation(Guid.NewGuid().ToString("N"), ResolveFormationType(unit));
        unit.stackSlot = 0;
        if (unit.gameObject != null && !unit.gameObject.activeSelf)
            unit.gameObject.SetActive(true);
    }

    public static bool CanMergeMemberCounts(int receivingCount, int joiningCount, int capacity)
    {
        return receivingCount > 0
            && joiningCount > 0
            && capacity > 0
            && receivingCount + joiningCount <= capacity;
    }

    public static IReadOnlyList<WorkerUnit> GetArmyWorkers(CombatUnit army) => CivilianAttachmentService.GetAttachments(army);
    public static bool HasAttachedWorker(CombatUnit army) => GetArmyWorkers(army).Count > 0;

    public static void EnterDefenseMode(CombatUnit army)
    {
        foreach (var member in GetMembers(army))
            if (member != null) member.Fortify();
    }

    public static void ExitDefenseMode(CombatUnit army)
    {
        foreach (var member in GetMembers(army))
            if (member != null) member.ClearFortify();
    }

    public static bool IsInDefenseMode(CombatUnit army)
    {
        var members = GetMembers(army);
        return members.Count > 0 && members.TrueForAll(x => x != null && x.IsFortified);
    }

    /// <summary>
    /// Applies roster selection before a movement order. This changes no movement points and
    /// never uses BaseUnit.Unstack. A null result with worker selections means worker-only movement.
    /// </summary>
    public static bool TryCreateMovingDetachment(CombatUnit sourceArmy,
        IReadOnlyList<CombatUnit> selectedCombatUnits, IReadOnlyList<WorkerUnit> selectedWorkers,
        out CombatUnit resultingRepresentative, out string reason)
    {
        resultingRepresentative = null;
        reason = string.Empty;
        var source = GetRepresentative(sourceArmy);
        if (source == null) { reason = "The source army no longer exists."; return false; }
        var members = GetMembers(source);
        var workers = CivilianAttachmentService.GetAttachments(source);
        var selectedCombat = selectedCombatUnits?.Where(x => x != null).Distinct().ToList() ?? new List<CombatUnit>();
        var selectedWorkerList = selectedWorkers?.Where(x => x != null).Distinct().ToList() ?? new List<WorkerUnit>();
        if (selectedCombat.Any(x => !members.Contains(x)) || selectedWorkerList.Any(x => !workers.Contains(x)))
        { reason = "The roster selection is stale."; return false; }

        if (selectedCombat.Count == 0)
        {
            if (selectedWorkerList.Count == 0) { resultingRepresentative = source; return true; }
            // Workers remain civilians and acquire ordinary occupancy before independent moves.
            return TryDetachWorkersAtomically(selectedWorkerList, source, out reason);
        }

        if (selectedCombat.Count == members.Count)
        {
            if (!TryDetachWorkersAtomically(workers.Where(x => !selectedWorkerList.Contains(x)).ToList(), source, out reason))
                return false;
            NormalizeSlots(members);
            resultingRepresentative = members[0];
            RefreshPresentation(resultingRepresentative);
            return true;
        }

        string newId = Guid.NewGuid().ToString("N");
        string sourceName = source.MilitaryFormationName;
        MilitaryFormationType type = source.MilitaryFormationType;
        for (int i = 0; i < selectedCombat.Count; i++)
        {
            selectedCombat[i].AssignMilitaryFormation(newId, type, sourceName);
            selectedCombat[i].stackSlot = i;
            if (selectedCombat[i] != source)
                selectedCombat[i].transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
        }
        var remaining = members.Where(x => !selectedCombat.Contains(x)).ToList();
        NormalizeSlots(remaining);
        resultingRepresentative = selectedCombat[0];
        foreach (var worker in selectedWorkerList)
            worker.SetCivilianAttachment(newId);
        // The source tile remains claimed by the surviving formation. The detachment claims
        // its first destination through UnitMovementController rather than co-occupying here.
        var occupancy = TileOccupancyManager.GetForPlanet(source.planetIndex) ?? TileOccupancyManager.Instance;
        occupancy?.ClearOccupantById(source.currentTileIndex, source.currentLayer, source.gameObject.GetRuntimeId());
        occupancy?.TryAddAlongsideCamp(remaining[0].currentTileIndex, remaining[0].currentLayer, remaining[0].gameObject);
        RefreshPresentation(remaining[0]);
        RefreshPresentation(resultingRepresentative);
        return true;
    }

    private static void NormalizeSlots(IReadOnlyList<CombatUnit> members)
    {
        for (int i = 0; i < members.Count; i++) members[i].stackSlot = i;
    }

    private static bool TryDetachWorkersAtomically(IEnumerable<WorkerUnit> workers, CombatUnit source, out string reason)
    {
        var detached = new List<WorkerUnit>();
        foreach (var worker in workers)
        {
            if (CivilianAttachmentService.TryDetach(worker, source, out reason)) { detached.Add(worker); continue; }
            // Roll back occupancy and attachment IDs if any member cannot be legally placed.
            foreach (var rollback in detached)
                CivilianAttachmentService.TransferAttachment(rollback, source, out _);
            return false;
        }
        reason = string.Empty;
        return true;
    }

    public static void RenameArmy(CombatUnit unit, string armyName)
    {
        if (unit == null)
            return;

        string normalizedName = string.IsNullOrWhiteSpace(armyName)
            ? unit.MilitaryFormationType.ToString()
            : armyName.Trim();
        var members = GetMembers(unit);
        for (int i = 0; i < members.Count; i++)
        {
            var member = members[i];
            if (member != null)
                member.AssignMilitaryFormation(member.MilitaryFormationId,
                    member.MilitaryFormationType, normalizedName);
        }
    }

    public static bool SetRepresentative(CombatUnit unit)
    {
        if (unit == null)
            return false;

        var members = GetMembers(unit);
        if (members.Count == 0)
            return false;

        int requestedIndex = members.IndexOf(unit);
        if (requestedIndex < 0)
            return false;

        members.RemoveAt(requestedIndex);
        members.Insert(0, unit);
        for (int i = 0; i < members.Count; i++)
            members[i].stackSlot = i;

        var occupancy = TileOccupancyManager.GetForPlanet(unit.planetIndex) ?? TileOccupancyManager.Instance;
        if (occupancy != null)
        {
            for (int i = 0; i < members.Count; i++)
            {
                var member = members[i];
                occupancy.ClearOccupantById(member.currentTileIndex, member.currentLayer,
                    member.gameObject.GetRuntimeId());
            }
            if (occupancy.TryAddAlongsideCamp(unit.currentTileIndex, unit.currentLayer, unit.gameObject) < 0)
                return false;
        }

        RefreshPresentation(unit);
        return true;
    }

    private static int CompareArmyOrder(CombatUnit left, CombatUnit right)
    {
        if (ReferenceEquals(left, right)) return 0;
        if (left == null) return 1;
        if (right == null) return -1;

        int slotComparison = left.stackSlot.CompareTo(right.stackSlot);
        if (slotComparison != 0)
            return slotComparison;

        return left.gameObject.GetRuntimeId().CompareTo(right.gameObject.GetRuntimeId());
    }

    private static MilitaryFormationType ResolveFormationType(CombatUnit unit)
    {
        if (unit?.data == null)
            return MilitaryFormationType.Army;
        if (CombatUnitData.IsSpaceCategory(unit.data.unitType)) return MilitaryFormationType.SpaceFleet;
        if (CombatUnitData.IsAirCategory(unit.data.unitType)) return MilitaryFormationType.AirWing;
        if (CombatUnitData.IsUnderwaterCategory(unit.data.unitType)) return MilitaryFormationType.UnderwaterGroup;
        if (CombatUnitData.IsNavalSurfaceCategory(unit.data.unitType)) return MilitaryFormationType.SurfaceFleet;
        return MilitaryFormationType.Army;
    }
}
