using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What is seen of a battle once it is decided: the beaten fall and the winners celebrate. The campaign knows the outcome at once,
/// but after a battle fought by hand the player is still looking at the battlefield, so the falling waits until the map is back.
/// </summary>
public static class BattleAftermath
{
    private static readonly List<Action> waiting = new List<Action>();
    private static readonly List<CombatUnit> victors = new List<CombatUnit>();

    /// <summary>True while an outcome is applied that nobody can see on the map yet.</summary>
    public static bool Holding { get; private set; }
    /// <summary>True as long as somebody still has to fall.</summary>
    public static bool Waiting => Holding || waiting.Count > 0;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset() { waiting.Clear(); victors.Clear(); Holding = false; }

    public static void Begin(bool hold)
    {
        Release(); // an earlier battle that was never looked at
        Holding = hold;
        victors.Clear();
    }

    /// <summary>Does it now, or when the map can be seen again.</summary>
    public static void WhenSeen(Action action)
    {
        if (Holding) waiting.Add(action); else action();
    }

    public static void End(BattleResult result, EngagementPreview preview)
    {
        Holding = false;
        if (result == null || preview == null || result.ResolutionType == BattleResolutionType.Invalid) return;
        foreach (BattleUnitOutcome outcome in result.UnitOutcomes)
        {
            if (outcome.Side != result.WinningSide || outcome.Died || outcome.Retreated || !outcome.Participated || outcome.IsEmbarked) continue;
            CombatUnit unit = Find(outcome.Side == BattleSide.Attacker ? preview.AttackerUnits : preview.DefenderUnits, outcome.CampaignRuntimeId);
            for (int i = 0; unit == null && i < preview.Reinforcements.Count; i++) unit = Find(preview.Reinforcements[i].Units, outcome.CampaignRuntimeId);
            if (unit != null) victors.Add(unit);
        }
    }

    private static CombatUnit Find(List<BattleUnitSnapshot> units, int runtimeId)
    {
        foreach (BattleUnitSnapshot unit in units) if (unit != null && unit.CampaignRuntimeId == runtimeId) return unit.SourceUnit;
        return null;
    }

    /// <summary>The map is in view: the beaten fall, and a moment later the winners cheer.</summary>
    public static IEnumerator Show(float delay)
    {
        if (delay > 0f) yield return new WaitForSecondsRealtime(delay);
        Release();
        yield return new WaitForSecondsRealtime(0.7f);
        foreach (CombatUnit unit in victors) if (unit != null && unit.currentHealth > 0) unit.CelebrateBattle();
        victors.Clear();
    }

    private static void Release()
    {
        Holding = false;
        if (waiting.Count == 0) return;
        var due = new List<Action>(waiting);
        waiting.Clear();
        foreach (Action action in due)
        {
            try { action(); }
            catch (Exception exception) { Debug.LogException(exception); }
        }
    }
}
