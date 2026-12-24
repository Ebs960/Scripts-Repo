using System;
using System.Collections.Generic;

public sealed class BattleAIController
{
    private readonly BattleAIEvaluator evaluator;
    private readonly List<BattleAICandidate> candidateBuffer = new List<BattleAICandidate>(16);
    private readonly BattleDetectionService detection;
    public BattleTacticalPlan CurrentPlan { get; private set; }
    public int RejectedCommandCount { get; private set; }
    public string LastRejectedCommand { get; private set; }
    public void RestorePlan(BattleTacticalPlan plan) => CurrentPlan = plan;

    public BattleAIController(BattleMovementService movement, BattleDetectionService detection = null)
    {
        evaluator = new BattleAIEvaluator(movement);
        this.detection = detection;
    }

    public bool ExecuteSide(BattleSession session, BattleCommandExecutor executor, BattleOccupancy occupancy, int maxCommands, out int commandsExecuted, System.Action<BattleCommand> onExecuted = null, System.Action<BattleCommand> onBeforeExecute = null)
    {
        commandsExecuted = 0;
        foreach (int executed in ExecuteSideSteps(session, executor, occupancy, maxCommands, onExecuted, onBeforeExecute))
            commandsExecuted += executed;
        return commandsExecuted != 0;
    }

    internal IEnumerable<int> ExecuteSideSteps(BattleSession session, BattleCommandExecutor executor, BattleOccupancy occupancy,
        int maxCommands, Action<BattleCommand> onExecuted = null, Action<BattleCommand> onBeforeExecute = null)
    {
        int commandsExecuted = 0;
        if (session == null || executor == null)
            yield break;

        CurrentPlan = BattleTacticalPlan.Build(session, session.ActiveSide, detection);
        bool releasedDelayedUnits = false;
        while (commandsExecuted < maxCommands)
        {
            bool executedThisPass = false;
            for (int i = 0; i < CurrentPlan.ActivationOrder.Count && commandsExecuted < maxCommands; i++)
            {
                var unit = FindUnit(session, CurrentPlan.ActivationOrder[i]);
                if (unit == null || (!unit.CanAct(session.ActiveSide)
                    && !(unit.Side == session.ActiveSide && unit.IsEmbarked && !unit.IsDead && unit.CurrentActionPoints > 0)))
                    continue;

                // Candidates are ordered by tactical value. If the preferred
                // action becomes illegal (LOS, occupancy, ammo, detection), try
                // the next legal command instead of abandoning the activation.
                var candidates = evaluator.BuildCandidates(session, unit, occupancy, detection, CurrentPlan, executor, candidateBuffer);
                int executed = 0;
                for (int c = 0; c < candidates.Count; c++)
                {
                    var command = candidates[c].Command;
                    onBeforeExecute?.Invoke(command);
                    if (!executor.Execute(session, occupancy, command, out string reason))
                    {
                        RejectedCommandCount++;
                        LastRejectedCommand = $"round={session.CurrentRound} side={session.ActiveSide} unit={unit.UnitId} {command.CommandType}: {reason}";
                        continue;
                    }
                    onExecuted?.Invoke(command);
                    executedThisPass = true;
                    commandsExecuted++;
                    executed = 1;
                    break;
                }
                yield return executed;
            }

            if (executedThisPass)
                continue;

            if (!releasedDelayedUnits && ReleaseDelayedUnits(session))
            {
                releasedDelayedUnits = true;
                continue;
            }

            break;
        }

    }

    private static BattleUnitState FindUnit(BattleSession session, int id)
    { for (int i=0;i<session.Units.Count;i++) if (session.Units[i]?.UnitId == id) return session.Units[i]; return null; }

    private static bool ReleaseDelayedUnits(BattleSession session)
    {
        bool released = false;
        for (int i = 0; i < session.Units.Count; i++)
        {
            var unit = session.Units[i];
            if (unit != null && unit.Side == session.ActiveSide && unit.IsWaiting && unit.IsAliveAndActive)
            {
                unit.IsWaiting = false;
                released = true;
            }
        }
        return released;
    }
}
