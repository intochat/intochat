using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Modules.AI.Agents;

public sealed record AgentDefinition
{
    public string DisplayName { get; init; } = "Assistant";
    public string Description { get; init; } = "";
    public string Instructions { get; init; } = "";
    public ModelSelection? Model { get; init; }
    public int MaxModelCalls { get; init; } = 16;
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(2);
    public int MaxHistoryMessages { get; init; } = 256;
    public int CompactionThreshold { get; init; } = 40;
    public int CompactionRecentWindow { get; init; } = 20;
    public bool UseModelSummarizer { get; init; }
    public InferenceOptions? Options { get; init; }
    public string[] Contexts { get; init; } = [];
    public bool IncludeComponentOperations { get; init; }
    public string[]? ToolSources { get; init; }
    public string? MemoryScopeKey { get; init; }
    public string? Handle { get; init; }
    public string? Responder { get; init; }
}
