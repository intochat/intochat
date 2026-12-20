using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Persisted Companion Mascot configuration owned by <see cref="ICompanion"/>.
/// </summary>
[GenerateSerializer]
public sealed record CompanionConfig
{
    [Id(0)] public bool Enabled { get; init; } = true;
    [Id(1)] public string MascotId { get; init; } = "ino";
    [Id(2)] public bool MatchThemeFlavor { get; init; } = true;
    [Id(3)] public bool StartAtLogin { get; init; }
}

[Signal("companion.changed")]
public sealed record CompanionChanged(CompanionConfig Config) : DigitalBrain.Signal;

/// <summary>
/// DDD Aggregate Root contract for the Living Mascot companion bounded context.
/// </summary>
[NeuronAlias("os.companion"), DefaultNeuronType("os.companion"), DefaultNeuronKey(DefaultKey)]
public interface ICompanion
{
    const string DefaultKey = "companion";

    Task<CompanionConfig> Read();
    Task<CompanionConfig> SetEnabled(bool enabled);
    Task<CompanionConfig> SelectMascot(string mascotId);
    Task<CompanionConfig> SetMatchThemeFlavor(bool enabled);
}
