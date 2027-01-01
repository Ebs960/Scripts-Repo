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
    private static void Reset() { waiting.Clear(); victors.Clear(); Holding = false; attacker = defender = null; }

    // A battle that was not fought by hand is at least heard: a few blows from either side.
    private static BattleUnitSnapshot attacker, defender;
    private static Vector3 attackerAt, defenderAt;

    private static BattleUnitSnapshot First(List<BattleUnitSnapshot> units)
    {
        foreach (BattleUnitSnapshot unit in units) if (unit != null && unit.SourceUnit != null) return unit;
        return null;
    }

    private static void Clash()
    {
        if (attacker != null && defender != null)
        {
            int ours = Mathf.Max(0, attacker.Weapons.Count - 1), theirs = Mathf.Max(0, defender.Weapons.Count - 1);
            bool shoots = ours < attacker.Weapons.Count && attacker.Weapons[ours].usesRangedAttack, answers = theirs < defender.Weapons.Count && defender.Weapons[theirs].usesRangedAttack;
            UnitSounds.Hits(attacker, defender, ours, shoots, defenderAt, 3, false);
            UnitSounds.Hits(defender, attacker, theirs, answers, attackerAt, 3, false, 0.45f);
            UnitSounds.Hits(attacker, defender, 0, shoots && ours == 0, defenderAt, 2, false, 0.9f);
        }
        attacker = defender = null;
    }

    public static void Begin(bool hold)
    {
        Release(); // an earlier battle that was never looked at
        Holding = hold;
        victors.Clear();
        attacker = defender = null;
    }

    /// <summary>Does it now, or when the map can be seen again.</summary>
    public static void WhenSeen(Action action)
    {
        if (Holding) waiting.Add(action); else action();
    }

    public static void End(BattleResult result, EngagementPreview preview)
    {
        bool seen = !Holding;
        Holding = false;
        if (result == null || preview == null || result.ResolutionType == BattleResolutionType.Invalid) return;
        if (seen)
        {
            attacker = First(preview.AttackerUnits);
            defender = First(preview.DefenderUnits);
            if (attacker != null) attackerAt = attacker.SourceUnit.transform.position;
            if (defender != null) defenderAt = defender.SourceUnit.transform.position;
        }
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
        yield return null;
        Clash();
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
