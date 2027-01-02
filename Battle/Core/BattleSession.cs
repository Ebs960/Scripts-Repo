using System.Collections.Generic;

public sealed class BattleSession
{
    public int BattleId { get; }
    public int PlanetIndex { get; }
    public BattleTheater Theater { get; }
    public int SpaceRegionId { get; }
    public int StrategicAnchorTile { get; }

    public BattlePhase Phase { get; private set; }
    public BattleSide ActiveSide { get; private set; }

    public int CurrentRound { get; private set; }
    public int MaximumRounds { get; }

    public BattleMap Map { get; }
    public IReadOnlyList<BattleUnitState> Units => units;
    public BattleSiegeType SiegeType { get; private set; }
    public BattleFortificationProfile FortificationProfile { get; private set; }
    public IReadOnlyList<BattleFortificationState> Fortifications => fortifications;

    public BattleObjective Objective;
    /// <summary>Ends of a round in a row at which the attackers stood on the objective with nobody left around it to stop them.</summary>
    public int ObjectiveHeldRounds;
    public IReadOnlyList<BattleReinforcementGroup> Reinforcements => reinforcements;

    public int RandomSeed { get; }
    public BattleDeterministicRandom Random { get; }

    /// <summary>
    /// Changes whenever the battle's simulation state may have changed (a command ran, the turn
    /// advanced, units deployed). Derived data such as reachable cells, line of sight and damage
    /// previews is cached against it.
    /// </summary>
    public int StateVersion { get; private set; }
    public void MarkStateChanged() { unchecked { StateVersion++; } }

    private readonly List<BattleUnitState> units;
    private readonly List<BattleFortificationState> fortifications = new();
    private readonly List<BattleReinforcementGroup> reinforcements;
    private readonly HashSet<BattleSide> deploymentConfirmed = new();

    public bool IsDeploymentConfirmed(BattleSide side) => deploymentConfirmed.Contains(side);
    public void SetDeploymentConfirmed(BattleSide side, bool confirmed)
    { if (confirmed) deploymentConfirmed.Add(side); else deploymentConfirmed.Remove(side); MarkStateChanged(); }
    public void SetDeploymentSide(BattleSide side)
    { if (Phase == BattlePhase.Deployment) ActiveSide = side; MarkStateChanged(); }

    public void RestoreProgress(BattlePhase phase, BattleSide activeSide, int round)
    { Phase = phase; ActiveSide = activeSide; CurrentRound = System.Math.Max(1, System.Math.Min(MaximumRounds, round)); MarkStateChanged(); }

    public void ConfigureSiege(BattleSiegeType type, BattleFortificationProfile profile, IEnumerable<BattleFortificationState> structures)
    {
        SiegeType = type; FortificationProfile = profile; fortifications.Clear();
        if (structures != null) fortifications.AddRange(structures);
        MarkStateChanged();
    }

    public BattleFortificationState GetFortification(int structureId)
        => fortifications.Find(x => x.StructureId == structureId);

    public BattleFortificationState GetBlockingFortification(int cellIndex, BattleSide mover)
        => mover != BattleSide.Attacker ? null : fortifications.Find(x => x.CellIndex == cellIndex && x.BlocksMovement);

    public BattleFortificationState GetBlockingFortification(int fromCell, int toCell, BattleSide mover)
        => mover != BattleSide.Attacker ? null : fortifications.Find(x => x.ProtectsEdge(fromCell, toCell));

    // Preserve the original planetary-battle API for callers that do not need to
    // select a theater explicitly, including existing battle tests.
    public BattleSession(
        int battleId,
        int planetIndex,
        int strategicAnchorTile,
        int maxRounds,
        int randomSeed,
        BattleMap map,
        List<BattleUnitState> unitStates,
        BattleObjective objective,
        List<BattleReinforcementGroup> reinforcementGroups)
        : this(
            battleId,
            BattleTheater.PlanetaryJoint,
            planetIndex,
            -1,
            strategicAnchorTile,
            maxRounds,
            randomSeed,
            map,
            unitStates,
            objective,
            reinforcementGroups)
    {
    }

    public BattleSession(
        int battleId,
        BattleTheater theater,
        int planetIndex,
        int spaceRegionId,
        int strategicAnchorTile,
        int maxRounds,
        int randomSeed,
        BattleMap map,
        List<BattleUnitState> unitStates,
        BattleObjective objective,
        List<BattleReinforcementGroup> reinforcementGroups)
    {
        BattleId = battleId;
        Theater = theater;
        PlanetIndex = planetIndex;
        SpaceRegionId = spaceRegionId;
        StrategicAnchorTile = strategicAnchorTile;
        MaximumRounds = maxRounds;
        RandomSeed = randomSeed;
        Random = new BattleDeterministicRandom(randomSeed);
        Map = map;
        units = unitStates;
        Objective = objective;
        reinforcements = reinforcementGroups;

        Phase = BattlePhase.Deployment;
        ActiveSide = BattleSide.Attacker;
        CurrentRound = 1;
    }

    public void SetPhase(BattlePhase phase)
    {
        Phase = phase;
        MarkStateChanged();
    }

    public void StartSide(BattleSide side)
    {
        ActiveSide = side;
        Phase = side == BattleSide.Attacker ? BattlePhase.AttackerTurn : BattlePhase.DefenderTurn;
        MarkStateChanged();
    }

    public void MoveToRoundEnd()
    {
        Phase = BattlePhase.RoundEnd;
        MarkStateChanged();
    }

    public bool TryAdvanceRound()
    {
        MarkStateChanged();
        if (CurrentRound >= MaximumRounds)
            return false;

        CurrentRound++;
        Phase = BattlePhase.AttackerTurn;
        ActiveSide = BattleSide.Attacker;
        return true;
    }

    public int MapDistance(int fromCell, int toCell)
    {
        return BattleMap.AxialDistance(Map.GetCell(fromCell), Map.GetCell(toCell));
    }
}
