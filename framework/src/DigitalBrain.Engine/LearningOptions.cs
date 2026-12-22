namespace DigitalBrain.Engine;

public sealed record LearningOptions
{
    public float Rate { get; init; } = 0.08f;
    public float HopDecay { get; init; } = 0.7f;
    public float RowExcitatoryBudget { get; init; } = 3.0f;
    public bool EnableCausalShortcuts { get; init; }
    public int ShortcutWindow { get; init; } = 3;
    public float ShortcutGain { get; init; } = 4.0f;
    public float ShortcutThreshold { get; init; } = 0.25f;
    public float DetourDecayMultiplier { get; init; } = 1.5f;
    public int MaxRetainedCauses { get; init; } = 4096;

    public void Validate()
    {
        if (!float.IsFinite(Rate) || Rate <= 0f || Rate > 1f) { throw new ArgumentOutOfRangeException(nameof(Rate)); }
        if (!float.IsFinite(HopDecay) || HopDecay <= 0f || HopDecay > 1f) { throw new ArgumentOutOfRangeException(nameof(HopDecay)); }
        if (!float.IsFinite(RowExcitatoryBudget) || RowExcitatoryBudget <= 0f) { throw new ArgumentOutOfRangeException(nameof(RowExcitatoryBudget)); }
        if (ShortcutWindow < 2 || ShortcutWindow > 16) { throw new ArgumentOutOfRangeException(nameof(ShortcutWindow)); }
        if (!float.IsFinite(ShortcutGain) || ShortcutGain <= 0f) { throw new ArgumentOutOfRangeException(nameof(ShortcutGain)); }
        if (!float.IsFinite(ShortcutThreshold) || ShortcutThreshold <= 0f || ShortcutThreshold > 1f) { throw new ArgumentOutOfRangeException(nameof(ShortcutThreshold)); }
        if (!float.IsFinite(DetourDecayMultiplier) || DetourDecayMultiplier < 0f) { throw new ArgumentOutOfRangeException(nameof(DetourDecayMultiplier)); }
        if (MaxRetainedCauses <= 0) { throw new ArgumentOutOfRangeException(nameof(MaxRetainedCauses)); }
    }
}
