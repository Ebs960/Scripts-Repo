using UnityEngine;

public sealed class BattleStatusService
{
    public void ProcessRoundEnd(BattleSession session, BattleOccupancy occupancy)
    {
        session?.MarkStateChanged();
        if (session == null)
            return;

        for (int unitIndex = 0; unitIndex < session.Units.Count; unitIndex++)
        {
            var unit = session.Units[unitIndex];
            if (unit == null || unit.IsDead || unit.HasRetreated)
                continue;

            for (int statusIndex = unit.StatusEffects.Count - 1; statusIndex >= 0; statusIndex--)
            {
                var status = unit.StatusEffects[statusIndex];
                if (status == null)
                {
                    unit.StatusEffects.RemoveAt(statusIndex);
                    continue;
                }

                if (status.SkipNextRoundEnd)
                {
                    status.SkipNextRoundEnd = false;
                    continue;
                }

                if (status.TicksPerTurn && (status.Type == BattleStatusEffectType.Poisoned || status.Type == BattleStatusEffectType.Burning))
                {
                    int damage = Mathf.Max(0, Mathf.RoundToInt(status.Magnitude));
                    if (damage > 0)
                        BattleCommandExecutor.ApplyDamage(session, occupancy, unit, damage);
                    if (unit.IsDead)
                        break;
                }

                status.RemainingRounds--;
                if (status.RemainingRounds <= 0)
                    unit.StatusEffects.RemoveAt(statusIndex);
            }
        }
    }
}