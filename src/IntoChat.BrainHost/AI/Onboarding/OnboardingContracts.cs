using DigitalBrain;
using IntoChat.Modules.AI.Models;

namespace IntoChat.Modules.AI.Onboarding;

public enum IntelligenceMode
{
    ByoCliOrKey = 0,
    LocalModel = 1,
    IntoChatCloud = 2,
}

public enum SyncTopologyMode
{
    LocalOnly = 0,
    PersonalMesh = 1,
    PrivateInfra = 2,
    IntoChatCloud = 3,
}

[GenerateSerializer]
public sealed record OnboardingState
{
    [Id(0)] public int Step { get; init; }
    [Id(1)] public bool Completed { get; init; }
    [Id(2)] public IntelligenceMode Intelligence { get; init; } = IntelligenceMode.ByoCliOrKey;
    [Id(3)] public AiProvider? SelectedProvider { get; init; }
    [Id(4)] public string? LocalModelId { get; init; }
    [Id(5)] public SyncTopologyMode Sync { get; init; } = SyncTopologyMode.LocalOnly;
    [Id(6)] public string PrivateServerUrl { get; init; } = string.Empty;
    [Id(7)] public string HardwareSummary { get; init; } = "Hardware check ready";
    [Id(8)] public bool CanRunLocal { get; init; }
    [Id(9)] public string DetectedClisSummary { get; init; } = string.Empty;
}

public sealed record OnboardingSelectIntelligence(
    IntelligenceMode Mode,
    AiProvider? Provider = null,
    string? LocalModelId = null) : Signal;

public sealed record OnboardingSelectSync(SyncTopologyMode Mode) : Signal;

public sealed record OnboardingSetPrivateServer(string Value = "") : Signal;

public sealed record OnboardingStepBack : Signal;

public sealed record OnboardingComplete : Signal;

public sealed record OnboardingCompleted(
    IntelligenceMode Intelligence,
    AiProvider? Provider,
    string? LocalModelId,
    SyncTopologyMode Sync,
    string PrivateServerUrl) : Signal;
