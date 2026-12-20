using System;
using UnityEngine;

public enum SpaceMissionKind
{
    SpaceStrike,
    CityBombardment,
    Recon
}

public enum SpaceMissionResult
{
    Invalid,
    Launched,
    Intercepted,
    Aborted,
    Completed
}

/// <summary>
/// Runtime coordinator for space/orbital missions. Interceptors, local anti-space defenses and strike targets all
/// fight the spacecraft in tactical battles; designers enable capabilities on CombatUnitData and UI/AI call LaunchMission.
/// </summary>
public class SpaceMissionManager : MonoBehaviour
{
    public static SpaceMissionManager Instance { get; private set; }

    public event Action<CombatUnit, SpaceMissionKind, int, int> OnSpaceMissionLaunched;
    public event Action<CombatUnit, SpaceMissionKind, int, SpaceMissionResult> OnSpaceMissionResolved;
    /// <summary>Fired when an interceptor engages a spacecraft; the fight is resolved as a tactical battle.</summary>
    public event Action<CombatUnit, CombatUnit, int> OnSpaceIntercepted;
    /// <summary>Fired when local anti-space defense engages a spacecraft; the fight is resolved as a tactical battle.</summary>
    public event Action<CombatUnit, CombatUnit, int> OnAntiSpaceEngaged;

    private static readonly TileLayer[] SpaceStrikeLayers = { TileLayer.Surface, TileLayer.Underwater, TileLayer.Atmosphere, TileLayer.Orbit };

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public SpaceMissionResult LaunchMission(CombatUnit spacecraft, SpaceMissionKind missionKind, int targetTileIndex)
    {
        int planetIndex = spacecraft != null ? spacecraft.planetIndex : -1;
        StrategicMissionResult outcome = StrategicMissionResolver.Execute(
            spacecraft,
            missionKind,
            targetTileIndex,
            CanLaunchMission,
            () => OnSpaceMissionLaunched?.Invoke(spacecraft, missionKind, targetTileIndex, planetIndex),
            () => FindEngagingInterceptor(spacecraft, targetTileIndex),
            interceptor =>
            {
                OnSpaceIntercepted?.Invoke(interceptor, spacecraft, targetTileIndex);
                NotifySpaceEvent(interceptor, spacecraft, "intercepted");
            },
            () => FindEngagingAntiSpace(spacecraft, targetTileIndex),
            defender =>
            {
                OnAntiSpaceEngaged?.Invoke(defender, spacecraft, targetTileIndex);
                NotifySpaceEvent(defender, spacecraft, "engaged");
            },
            (out string reason) => TryResolveMissionEffect(spacecraft, missionKind, targetTileIndex, out reason),
            nameof(SpaceMissionManager));

        SpaceMissionResult result = (SpaceMissionResult)(int)outcome;
        if (result != SpaceMissionResult.Invalid)
            OnSpaceMissionResolved?.Invoke(spacecraft, missionKind, targetTileIndex, result);
        return result;
    }

    public bool CanLaunchMission(CombatUnit spacecraft, SpaceMissionKind missionKind, int targetTileIndex, out string reason)
    {
        reason = null;
        if (spacecraft == null || spacecraft.data == null) { reason = "missing spacecraft or unit data"; return false; }
        bool isSpacePlatform = CombatUnitData.IsSpaceCategory(spacecraft.data.unitType) || spacecraft.IsInOrbit || spacecraft.data.canLaunchSpaceMissions;
        if (!isSpacePlatform)
        {
            reason = $"{spacecraft.UnitName} is not a space mission platform";
            return false;
        }
        if (!spacecraft.HasAttackPoints()) { reason = $"{spacecraft.UnitName} has no action points"; return false; }
        if (targetTileIndex < 0) { reason = "invalid target tile"; return false; }
        if (!SupportsMission(spacecraft.data, spacecraft.IsInOrbit, missionKind)) { reason = $"{spacecraft.UnitName} does not support {missionKind}"; return false; }

        var ts = TileSystem.GetForPlanet(spacecraft.planetIndex) ?? TileSystem.Instance;
        if (ts == null) { reason = "no tile system"; return false; }

        int range = GetSpaceMissionRange(spacecraft);
        int distance = Mathf.RoundToInt(ts.GetTileDistance(spacecraft.currentTileIndex, targetTileIndex));
        if (distance > range) { reason = $"target is out of space mission range ({distance}>{range})"; return false; }
        return HasStrikeTarget(spacecraft, missionKind, targetTileIndex, out reason);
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
            if (!AircraftMissionManager.IsHostile(candidate.owner, attackerOwner)) continue;

            int range = Mathf.Max(0, candidate.data.spaceInterceptionRange);
            int targetDistance = Mathf.RoundToInt(ts.GetTileDistance(candidate.currentTileIndex, targetTile));
            int sourceDistance = sourceTile >= 0 ? Mathf.RoundToInt(ts.GetTileDistance(candidate.currentTileIndex, sourceTile)) : int.MaxValue;
            if (targetDistance > range && sourceDistance > range) continue;

            float score = candidate.CurrentSpaceAttack + candidate.CurrentRange - Mathf.Min(targetDistance, sourceDistance);
            if (score > bestScore) { best = candidate; bestScore = score; }
        }

        return best;
    }

    public CombatUnit FindBestAntiSpaceDefender(Civilization attackerOwner, int planetIndex, int targetTile)
    {
        var ts = TileSystem.GetForPlanet(planetIndex) ?? TileSystem.Instance;
        if (ts == null) return null;

        CombatUnit best = null;
        float bestScore = float.MinValue;
        foreach (CombatUnit candidate in UnitRegistry.GetCombatUnits())
        {
            if (!IsValidAntiSpace(candidate) || candidate.planetIndex != planetIndex) continue;
            if (!AircraftMissionManager.IsHostile(candidate.owner, attackerOwner)) continue;

            int range = Mathf.Max(0, candidate.data.antiSpaceRange);
            int distance = Mathf.RoundToInt(ts.GetTileDistance(candidate.currentTileIndex, targetTile));
            if (distance > range) continue;

            float score = candidate.CurrentSpaceAttack + candidate.CurrentDefense - distance;
            if (score > bestScore) { best = candidate; bestScore = score; }
        }
        return best;
    }

    /// <summary>Returns the interceptor that engages the spacecraft in a tactical battle, or null when none gets through.</summary>
    private CombatUnit FindEngagingInterceptor(CombatUnit spacecraft, int targetTile)
    {
        CombatUnit interceptor = FindBestInterceptor(spacecraft.owner, spacecraft.planetIndex, spacecraft.currentTileIndex, targetTile);
        if (interceptor == null || !CanBattle(interceptor, spacecraft)) return null;
        if (RollDefensiveFire(interceptor, spacecraft, interceptor.data.spaceInterceptionChance)) return interceptor;

        interceptor.TryConsumeAttackPoint();
        NotifySpaceEvent(interceptor, spacecraft, "failed to intercept");
        return null;
    }

    /// <summary>Returns the local anti-space defender that engages the spacecraft in a tactical battle, or null.</summary>
    private CombatUnit FindEngagingAntiSpace(CombatUnit spacecraft, int targetTile)
    {
        CombatUnit defender = FindBestAntiSpaceDefender(spacecraft.owner, spacecraft.planetIndex, targetTile);
        if (defender == null || !CanBattle(defender, spacecraft)) return null;
        if (RollDefensiveFire(defender, spacecraft, defender.data.antiSpaceInterceptionChance)) return defender;

        NotifySpaceEvent(defender, spacecraft, "failed to engage");
        return null;
    }

    private static bool CanBattle(CombatUnit defender, CombatUnit spacecraft)
    {
        return EngagementModeResolver.ResolveEngagementMode(defender, spacecraft) == EngagementMode.TacticalBattle;
    }

    public static int GetSpaceMissionRange(CombatUnit spacecraft)
    {
        if (spacecraft == null || spacecraft.data == null) return 0;
        if (spacecraft.data.spaceMissionRange > 0) return spacecraft.data.spaceMissionRange;
        return Mathf.Max(1, Mathf.FloorToInt(spacecraft.CurrentRange));
    }

    public static bool IsValidAntiSpace(CombatUnit unit)
    {
        return unit != null && unit.data != null && unit.currentHealth > 0
               && unit.data.canAttackSpace && unit.data.canProvideAntiSpace;
    }

    public static bool IsValidInterceptor(CombatUnit unit)
    {
        return unit != null && unit.data != null && unit.currentHealth > 0 && unit.HasAttackPoints()
               && unit.data.canAttackSpace
               && unit.data.canInterceptSpaceMissions;
    }

    public static bool SupportsMission(CombatUnitData data, bool isInOrbit, SpaceMissionKind missionKind)
    {
        bool isSpace = CombatUnitData.IsSpaceCategory(data.unitType) || isInOrbit;
        switch (missionKind)
        {
            case SpaceMissionKind.SpaceStrike: return data.canSpaceStrike || isSpace;
            case SpaceMissionKind.CityBombardment: return data.canBombardCitiesFromSpace || data.canBombardSurface || isInOrbit;
            case SpaceMissionKind.Recon: return data.canReconSpaceMission || isSpace;
            default: return false;
        }
    }

    private static bool RollDefensiveFire(CombatUnit defender, CombatUnit target, float baseChance)
    {
        float evasion = target?.data != null ? target.data.spaceInterceptionEvasion : 0f;
        return StrategicMissionResolver.RollDefensiveFire(defender.CurrentSpaceAttack, target.CurrentDefense, baseChance, evasion);
    }

    private static bool TryResolveMissionEffect(CombatUnit spacecraft, SpaceMissionKind missionKind, int targetTile, out string reason)
    {
        switch (missionKind)
        {
            case SpaceMissionKind.SpaceStrike:
            case SpaceMissionKind.CityBombardment:
                return StrategicMissionResolver.TryStartStrikeBattle(spacecraft, targetTile, SpaceStrikeLayers, out reason);
            case SpaceMissionKind.Recon:
                return StrategicMissionResolver.CompleteRecon(spacecraft, $"{spacecraft.UnitName} completed a space reconnaissance mission.", out reason);
            default:
                reason = $"unsupported mission {missionKind}";
                return false;
        }
    }

    /// <summary>Strikes are tactical battles, so they need a defender; bombardment also needs a hostile city.</summary>
    private static bool HasStrikeTarget(CombatUnit spacecraft, SpaceMissionKind missionKind, int targetTile, out string reason)
    {
        reason = null;
        if (missionKind == SpaceMissionKind.Recon) return true;

        if (missionKind == SpaceMissionKind.CityBombardment)
        {
            var ts = TileSystem.GetForPlanet(spacecraft.planetIndex) ?? TileSystem.Instance;
            var tile = ts != null ? ts.GetTileData(targetTile) : null;
            var city = tile != null ? tile.controllingCity : null;
            if (city == null || city.centerTileIndex != targetTile || !AircraftMissionManager.IsHostile(city.owner, spacecraft.owner))
            {
                reason = "no hostile city on the target tile";
                return false;
            }
        }

        if (StrategicMissionResolver.FindBattleTarget(spacecraft, targetTile, SpaceStrikeLayers) == null)
        {
            reason = "no hostile combat unit on the target tile to battle";
            return false;
        }
        return true;
    }

    private static void NotifySpaceEvent(CombatUnit defender, CombatUnit spacecraft, string verb)
    {
        if (defender == null || spacecraft == null) return;
        if ((defender.owner != null && defender.owner.isPlayerControlled) || (spacecraft.owner != null && spacecraft.owner.isPlayerControlled))
            UIManager.Instance?.ShowNotification($"{defender.UnitName} {verb} {spacecraft.UnitName}.");
    }
}