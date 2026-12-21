// Assets/Scripts Repo/AircraftMissionManager.cs
using System;
using UnityEngine;

public enum StrategicMissionResult
{
    Invalid = 0,
    Launched = 1,
    Intercepted = 2,
    Aborted = 3,
    Completed = 4
}

public delegate bool StrategicMissionValidator<TMission>(CombatUnit unit, TMission mission, int targetTile, out string reason);
public delegate bool StrategicMissionEffect(out string reason);

/// <summary>
/// Domain-neutral launch pipeline shared by aircraft and space missions. Missions never deal damage on the
/// campaign map: interception, local defense and strikes all open tactical battles.
/// </summary>
public static class StrategicMissionResolver
{
    public static StrategicMissionResult Execute<TMission>(
        CombatUnit unit,
        TMission mission,
        int targetTile,
        StrategicMissionValidator<TMission> validate,
        Action launched,
        Func<CombatUnit> findInterceptor,
        Action<CombatUnit> intercepted,
        Func<CombatUnit> findLocalDefender,
        Action<CombatUnit> locallyDefended,
        StrategicMissionEffect resolveEffect,
        string logPrefix)
    {
        if (!validate(unit, mission, targetTile, out string reason))
        {
            Debug.LogWarning($"[{logPrefix}] Mission rejected: {reason}");
            return StrategicMissionResult.Invalid;
        }

        CombatUnit interceptor = findInterceptor?.Invoke();
        if (interceptor != null)
            return StartDefensiveBattle(interceptor, unit, launched, intercepted, StrategicMissionResult.Intercepted, logPrefix);

        CombatUnit localDefender = findLocalDefender?.Invoke();
        if (localDefender != null)
            return StartDefensiveBattle(localDefender, unit, launched, locallyDefended, StrategicMissionResult.Aborted, logPrefix);

        if (resolveEffect == null || !resolveEffect(out reason))
        {
            Debug.LogWarning($"[{logPrefix}] Mission rejected: {reason}");
            return StrategicMissionResult.Invalid;
        }

        launched?.Invoke();
        return StrategicMissionResult.Completed;
    }

    /// <summary>The defender engages the mission unit in a tactical battle, which ends the mission.</summary>
    private static StrategicMissionResult StartDefensiveBattle(CombatUnit defender, CombatUnit missionUnit, Action launched,
        Action<CombatUnit> engaged, StrategicMissionResult result, string logPrefix)
    {
        if (!defender.TryRequestBattle(missionUnit, out string reason))
        {
            Debug.LogWarning($"[{logPrefix}] Mission held: {defender.UnitName} could not start a battle against {missionUnit.UnitName}: {reason}");
            return StrategicMissionResult.Invalid;
        }

        launched?.Invoke();
        engaged?.Invoke(defender);
        return result;
    }

    /// <summary>Picks the hostile combat unit on the tile that the mission unit can fight in a tactical battle.</summary>
    public static CombatUnit FindBattleTarget(CombatUnit unit, int tileIndex, TileLayer[] layers)
    {
        if (unit == null || tileIndex < 0 || layers == null) return null;
        var occ = TileOccupancyManager.GetForPlanet(unit.planetIndex) ?? TileOccupancyManager.Instance;
        if (occ == null) return null;

        foreach (TileLayer layer in layers)
        {
            foreach (GameObject go in occ.GetAllOccupantObjects(tileIndex, layer))
            {
                var target = go != null ? go.GetComponent<CombatUnit>() : null;
                if (target != null && target != unit
                    && EngagementModeResolver.ResolveEngagementMode(unit, target) == EngagementMode.TacticalBattle)
                    return target;
            }
        }
        return null;
    }

    /// <summary>Strike missions open a tactical battle against a defender on the target tile.</summary>
    public static bool TryStartStrikeBattle(CombatUnit unit, int tileIndex, TileLayer[] layers, out string reason)
    {
        CombatUnit target = FindBattleTarget(unit, tileIndex, layers);
        if (target == null)
        {
            reason = "no hostile combat unit on the target tile to battle";
            return false;
        }
        return unit.TryRequestBattle(target, out reason);
    }

    /// <summary>Recon has no fight; it only spends the unit's action.</summary>
    public static bool CompleteRecon(CombatUnit unit, string notification, out string reason)
    {
        reason = null;
        unit.TryConsumeAttackPoint();
        UIManager.Instance?.ShowNotification(notification);
        return true;
    }

    /// <summary>Whether a defender manages to engage the mission unit at all; evasion can avoid the engagement.</summary>
    public static bool RollDefensiveFire(int attack, int defense, float baseChance, float evasionChance)
    {
        float safeAttack = Mathf.Max(1f, attack);
        float safeDefense = Mathf.Max(1f, defense);
        float hitChance = Mathf.Clamp01(baseChance + (safeAttack / (safeAttack + safeDefense) - 0.5f));
        if (UnityEngine.Random.value > hitChance) return false;
        return evasionChance <= 0f || UnityEngine.Random.value > Mathf.Clamp01(evasionChance);
    }

    public static int CalculateDamage(int attack, int defense)
    {
        return CombatDamageFormula.Calculate(attack, Mathf.Max(0, defense));
    }
}

public enum AircraftMissionKind
{
    AirStrike,
    CityBombardment,
    Recon
}

public enum AircraftMissionResult
{
    Invalid,
    Launched,
    Intercepted,
    Aborted,
    Completed
}

/// <summary>
/// Runtime coordinator for aircraft missions. Interceptors, local anti-air and strike targets all fight the
/// aircraft in tactical battles; designers enable capabilities on CombatUnitData and UI/AI call LaunchMission.
/// </summary>
public class AircraftMissionManager : MonoBehaviour
{
    public static AircraftMissionManager Instance { get; private set; }

    public event Action<CombatUnit, AircraftMissionKind, int, int> OnAircraftMissionLaunched;
    public event Action<CombatUnit, AircraftMissionKind, int, AircraftMissionResult> OnAircraftMissionResolved;
    /// <summary>Fired when an interceptor engages an aircraft; the fight is resolved as a tactical battle.</summary>
    public event Action<CombatUnit, CombatUnit, int> OnAircraftIntercepted;
    /// <summary>Fired when local anti-air engages an aircraft; the fight is resolved as a tactical battle.</summary>
    public event Action<CombatUnit, CombatUnit, int> OnAntiAirEngaged;

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public AircraftMissionResult LaunchMission(CombatUnit aircraft, AircraftMissionKind missionKind, int targetTileIndex)
    {
        int planetIndex = aircraft != null ? aircraft.planetIndex : -1;
        StrategicMissionResult outcome = StrategicMissionResolver.Execute(
            aircraft,
            missionKind,
            targetTileIndex,
            CanLaunchMission,
            () => OnAircraftMissionLaunched?.Invoke(aircraft, missionKind, targetTileIndex, planetIndex),
            () => FindEngagingInterceptor(aircraft, targetTileIndex),
            interceptor =>
            {
                OnAircraftIntercepted?.Invoke(interceptor, aircraft, targetTileIndex);
                NotifyAirEvent(interceptor, aircraft, "intercepted");
            },
            () => FindEngagingAntiAir(aircraft, targetTileIndex),
            defender =>
            {
                OnAntiAirEngaged?.Invoke(defender, aircraft, targetTileIndex);
                NotifyAirEvent(defender, aircraft, "engaged");
            },
            (out string reason) => TryResolveMissionEffect(aircraft, missionKind, targetTileIndex, out reason),
            nameof(AircraftMissionManager));

        AircraftMissionResult result = (AircraftMissionResult)(int)outcome;
        if (result != AircraftMissionResult.Invalid)
            OnAircraftMissionResolved?.Invoke(aircraft, missionKind, targetTileIndex, result);
        return result;
    }

    public bool CanLaunchMission(CombatUnit aircraft, AircraftMissionKind missionKind, int targetTileIndex, out string reason)
    {
        reason = null;
        if (aircraft == null || aircraft.data == null) { reason = "missing aircraft or unit data"; return false; }
        if (!CombatUnitData.IsAirCategory(aircraft.data.unitType) && !aircraft.data.canLaunchAirMissions)
        {
            reason = $"{aircraft.UnitName} is not an aircraft mission platform";
            return false;
        }
        if (!aircraft.HasAttackPoints()) { reason = $"{aircraft.UnitName} has no action points"; return false; }
        if (targetTileIndex < 0) { reason = "invalid target tile"; return false; }
        if (!SupportsMission(aircraft.data, missionKind)) { reason = $"{aircraft.UnitName} does not support {missionKind}"; return false; }

        var ts = TileSystem.GetForPlanet(aircraft.planetIndex) ?? TileSystem.Instance;
        if (ts == null) { reason = "no tile system"; return false; }

        int range = GetAircraftMissionRange(aircraft);
        int distance = Mathf.RoundToInt(ts.GetTileDistance(aircraft.currentTileIndex, targetTileIndex));
        if (distance > range) { reason = $"target is out of aircraft mission range ({distance}>{range})"; return false; }
        return HasStrikeTarget(aircraft, missionKind, targetTileIndex, out reason);
    }

    public CombatUnit FindBestInterceptor(Civilization attackerOwner, int planetIndex, int sourceTile, int targetTile)
    {
        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        if (ts == null) return null;

        CombatUnit best = null;
        float bestScore = float.MinValue;

        foreach (CombatUnit candidate in UnitRegistry.GetCombatUnits())
        {
            if (!IsValidInterceptor(candidate) || candidate.planetIndex != planetIndex) continue;
            if (!IsHostile(candidate.owner, attackerOwner)) continue;

            int range = Mathf.Max(0, candidate.data.interceptionRange);
            int targetDistance = Mathf.RoundToInt(ts.GetTileDistance(candidate.currentTileIndex, targetTile));
            int sourceDistance = sourceTile >= 0 ? Mathf.RoundToInt(ts.GetTileDistance(candidate.currentTileIndex, sourceTile)) : int.MaxValue;
            if (targetDistance > range && sourceDistance > range) continue;

            float score = candidate.CurrentAirAttack + candidate.CurrentRange - Mathf.Min(targetDistance, sourceDistance);
            if (score > bestScore) { best = candidate; bestScore = score; }
        }

        return best;
    }

    public CombatUnit FindBestAntiAirDefender(Civilization attackerOwner, int planetIndex, int targetTile)
    {
        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        if (ts == null) return null;

        CombatUnit best = null;
        float bestScore = float.MinValue;
        foreach (CombatUnit candidate in UnitRegistry.GetCombatUnits())
        {
            if (!IsValidAntiAir(candidate) || candidate.planetIndex != planetIndex) continue;
            if (!IsHostile(candidate.owner, attackerOwner)) continue;

            int range = Mathf.Max(0, candidate.data.antiAirRange);
            int distance = Mathf.RoundToInt(ts.GetTileDistance(candidate.currentTileIndex, targetTile));
            if (distance > range) continue;

            float score = candidate.CurrentAirAttack + candidate.CurrentDefense - distance;
            if (score > bestScore) { best = candidate; bestScore = score; }
        }
        return best;
    }

    /// <summary>Returns the interceptor that engages the aircraft in a tactical battle, or null when none gets through.</summary>
    private CombatUnit FindEngagingInterceptor(CombatUnit aircraft, int targetTile)
    {
        CombatUnit interceptor = FindBestInterceptor(aircraft.owner, aircraft.planetIndex, aircraft.currentTileIndex, targetTile);
        if (interceptor == null || !CanBattle(interceptor, aircraft)) return null;
        if (RollDefensiveFire(interceptor, aircraft, interceptor.data.interceptionChance)) return interceptor;

        interceptor.TryConsumeAttackPoint();
        NotifyAirEvent(interceptor, aircraft, "failed to intercept");
        return null;
    }

    /// <summary>Returns the local anti-air defender that engages the aircraft in a tactical battle, or null.</summary>
    private CombatUnit FindEngagingAntiAir(CombatUnit aircraft, int targetTile)
    {
        CombatUnit defender = FindBestAntiAirDefender(aircraft.owner, aircraft.planetIndex, targetTile);
        if (defender == null || !CanBattle(defender, aircraft)) return null;
        if (RollDefensiveFire(defender, aircraft, defender.data.antiAirInterceptionChance)) return defender;

        NotifyAirEvent(defender, aircraft, "failed to engage");
        return null;
    }

    private static bool CanBattle(CombatUnit defender, CombatUnit aircraft)
    {
        return EngagementModeResolver.ResolveEngagementMode(defender, aircraft) == EngagementMode.TacticalBattle;
    }
    public static bool IsHostile(Civilization defender, Civilization attacker)
    {
        if (defender == null || attacker == null || defender == attacker) return false;
        if (DiplomacyManager.Instance != null)
            return DiplomacyManager.Instance.GetRelationship(defender, attacker) == DiplomaticState.War;
        return defender.relations != null
               && defender.relations.TryGetValue(attacker, out DiplomaticState state)
               && state == DiplomaticState.War;
    }

    public static int GetAircraftMissionRange(CombatUnit aircraft)
    {
        if (aircraft == null || aircraft.data == null) return 0;
        if (aircraft.data.airMissionRange > 0) return aircraft.data.airMissionRange;
        return Mathf.Max(1, Mathf.FloorToInt(aircraft.CurrentRange));
    }

    public static bool IsValidAntiAir(CombatUnit unit)
    {
        return unit != null && unit.data != null && unit.currentHealth > 0
               && unit.data.canAttackAir && unit.data.canProvideAntiAir;
    }

    public static bool IsValidInterceptor(CombatUnit unit)
    {
        return unit != null && unit.data != null && unit.currentHealth > 0 && unit.HasAttackPoints()
               && unit.data.canAttackAir
               && unit.data.canInterceptAirMissions;
    }

    private static bool SupportsMission(CombatUnitData data, AircraftMissionKind missionKind)
    {
        bool isAir = CombatUnitData.IsAirCategory(data.unitType);
        switch (missionKind)
        {
            case AircraftMissionKind.AirStrike: return data.canAirStrike || isAir;
            case AircraftMissionKind.CityBombardment: return data.canBombardCitiesFromAir || data.unitType == CombatCategory.Bomber;
            case AircraftMissionKind.Recon: return data.canReconAirMission || isAir;
            default: return false;
        }
    }

    private static bool RollDefensiveFire(CombatUnit defender, CombatUnit target, float baseChance)
    {
        float evasion = target?.data != null ? target.data.interceptionEvasion : 0f;
        return StrategicMissionResolver.RollDefensiveFire(defender.CurrentAirAttack, target.CurrentDefense, baseChance, evasion);
    }

    private static readonly TileLayer[] AirStrikeLayers = { TileLayer.Surface, TileLayer.Underwater, TileLayer.Atmosphere };

    private static bool TryResolveMissionEffect(CombatUnit aircraft, AircraftMissionKind missionKind, int targetTile, out string reason)
    {
        switch (missionKind)
        {
            case AircraftMissionKind.AirStrike:
            case AircraftMissionKind.CityBombardment:
                return StrategicMissionResolver.TryStartStrikeBattle(aircraft, targetTile, AirStrikeLayers, out reason);
            case AircraftMissionKind.Recon:
                return StrategicMissionResolver.CompleteRecon(aircraft, $"{aircraft.UnitName} completed an aerial reconnaissance mission.", out reason);
            default:
                reason = $"unsupported mission {missionKind}";
                return false;
        }
    }

    /// <summary>Strikes are tactical battles, so they need a defender; bombardment also needs a hostile city.</summary>
    private static bool HasStrikeTarget(CombatUnit aircraft, AircraftMissionKind missionKind, int targetTile, out string reason)
    {
        reason = null;
        if (missionKind == AircraftMissionKind.Recon) return true;

        if (missionKind == AircraftMissionKind.CityBombardment)
        {
            var ts = TileSystem.GetForPlanet(aircraft.planetIndex) ?? TileSystem.Instance;
            var tile = ts != null ? ts.GetTileData(targetTile) : null;
            var city = tile != null ? tile.controllingCity : null;
            if (city == null || city.centerTileIndex != targetTile || !IsHostile(city.owner, aircraft.owner))
            {
                reason = "no hostile city on the target tile";
                return false;
            }
        }

        if (StrategicMissionResolver.FindBattleTarget(aircraft, targetTile, AirStrikeLayers) == null)
        {
            reason = "no hostile combat unit on the target tile to battle";
            return false;
        }
        return true;
    }

    private static void NotifyAirEvent(CombatUnit defender, CombatUnit aircraft, string verb)
    {
        if (defender == null || aircraft == null) return;
        if ((defender.owner != null && defender.owner.isPlayerControlled) || (aircraft.owner != null && aircraft.owner.isPlayerControlled))
            UIManager.Instance?.ShowNotification($"{defender.UnitName} {verb} {aircraft.UnitName}.");
    }
}
