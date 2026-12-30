using Orleans;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.Sandbox.Apps;

[GenerateSerializer]
public sealed record CompanionConfig
{
    [Id(0)] public bool Enabled { get; init; } = true;
    [Id(1)] public string MascotId { get; init; } = "ino";
    [Id(2)] public bool MatchThemeFlavor { get; init; } = true;
    [Id(3)] public bool StartAtLogin { get; init; }
}

[GenerateSerializer, Alias("companion.changed")]
[Signal("companion.changed")]
public sealed record CompanionChanged([property: Id(0)] CompanionConfig Config) : DigitalBrain.Signal;

[NeuronAlias("os.companion"), DefaultNeuronType("os.companion"), DefaultNeuronKey(DefaultKey)]
public interface ICompanion : IGrainWithStringKey
{
    const string DefaultKey = "companion";

    Task<CompanionConfig> Read();
    Task<CompanionConfig> SetEnabled(bool enabled);
    Task<CompanionConfig> SelectMascot(string mascotId);
    Task<CompanionConfig> Configure(string mascotId, bool enabled);
    Task<CompanionConfig> SetMatchThemeFlavor(bool enabled);
}
