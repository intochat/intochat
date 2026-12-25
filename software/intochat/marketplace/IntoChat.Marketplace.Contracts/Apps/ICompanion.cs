using IntoChat.Contracts;

namespace IntoChat.Modules.Apps;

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

[NeuronAlias("os.companion"), DefaultNeuronType("os.companion"), DefaultNeuronKey(DefaultKey)]
public interface ICompanion : Orleans.IGrainWithStringKey
{
    const string DefaultKey = "companion";

    Task<CompanionConfig> Read();
    Task<CompanionConfig> SetEnabled(bool enabled);
    Task<CompanionConfig> SelectMascot(string mascotId);
    Task<CompanionConfig> SetMatchThemeFlavor(bool enabled);
}
