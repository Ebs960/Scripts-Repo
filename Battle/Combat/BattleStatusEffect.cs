public enum BattleStatusEffectType
{
    Exposed,
    /// <summary>Loses Magnitude movement at the start of its next turn (Magnitude becomes 0 once applied).</summary>
    Slowed,
}

public sealed class BattleStatusEffect
{
    public BattleStatusEffectType Type;
    public int RemainingRounds;
    public float Magnitude = 1f;
}
