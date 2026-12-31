public enum BattleStatusEffectType
{
    Exposed,
    /// <summary>Loses Magnitude movement at the start of its next turn (Magnitude becomes 0 once applied).</summary>
    Slowed,
    Poisoned,
    Burning,
    Suppressed,
    EquipmentSlow,
}

public sealed class BattleStatusEffect
{
    public BattleStatusEffectType Type;
    public int RemainingRounds;
    public float Magnitude = 1f;
    public bool TicksPerTurn;
    public bool SkipNextRoundEnd;
    /// <summary>The campaign effect this one came from, if any. Only for its name and icon.</summary>
    public StatusEffectData Source;
}
