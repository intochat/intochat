using IntoChat.Sdk.AI.Inference;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;

namespace IntoChat.Sdk.AI.Agents;

[GenerateSerializer, Alias("ai.agent-definition")]
public sealed record AgentDefinition
{
    [Id(0)] public string DisplayName { get; init; } = "Ino";
    [Id(1)] public string Description { get; init; } = "";
    [Id(2)] public string Instructions { get; init; } = "";
    [Id(3)] public ModelSelection? Model { get; init; }
    [Id(4)] public int MaxModelCalls { get; init; } = 16;
    [Id(5)] public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(2);
    [Id(6)] public int MaxHistoryMessages { get; init; } = 256;
    [Id(7)] public int CompactionThreshold { get; init; } = 40;
    [Id(8)] public int CompactionRecentWindow { get; init; } = 20;
    [Id(9)] public bool UseModelSummarizer { get; init; }
    [Id(10)] public InferenceOptions? Options { get; init; }
    [Id(11)] public string[] Contexts { get; init; } = [];
    [Id(12)] public bool IncludeComponentOperations { get; init; }
    [Id(13)] public string[]? ToolSources { get; init; }
    [Id(14)] public string? MemoryScopeKey { get; init; }
    [Id(15)] public string? Handle { get; init; }
    [Id(16)] public string? Responder { get; init; }
    [Id(17)] public string Tone { get; init; } = "warm, clear, and concise";
}
