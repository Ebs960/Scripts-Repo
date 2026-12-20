public static class EngagementModeResolver
{
    public static EngagementMode ResolveEngagementMode(BaseUnit attacker, BaseUnit defender)
    {
        if (attacker == null || defender == null)
            return EngagementMode.Unsupported;

        if (attacker is not CombatUnit atkCombat || defender is not CombatUnit defCombat)
            return EngagementMode.LegacyDirectAttack;

        if (atkCombat.currentHealth <= 0 || defCombat.currentHealth <= 0)
            return EngagementMode.Unsupported;

        if (!AreHostile(atkCombat, defCombat))
            return EngagementMode.Unsupported;

        return BattleTheaterResolver.ResolveBattleTheater(atkCombat, defCombat).IsValid
            ? EngagementMode.TacticalBattle : EngagementMode.Unsupported;
    }

    /// <summary>Wild (ownerless) units are hostile to every civilization but not to each other.</summary>
    public static bool AreHostile(CombatUnit a, CombatUnit b)
    {
        if (a == null || b == null) return false;
        bool aWild = a.owner == null;
        bool bWild = b.owner == null;
        if (aWild || bWild) return aWild != bWild;
        return AircraftMissionManager.IsHostile(b.owner, a.owner);
    }
}
