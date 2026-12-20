using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Agents;

internal sealed record TurnPlan(
    string ScopeId,
    string Conversation,
    string RunId,
    AiMessage[] Transcript,
    string? Summary,
    AiMessage Input,
    string Instructions,
    string[] Contexts,
    ModelSelection? Model,
    InferenceOptions? Options,
    int MaxModelCalls,
    bool Streaming)
{
    public string? AgentName { get; init; }
    public ThreadTrustPosture TrustPosture { get; init; } = ThreadTrustPosture.OwnerTrusted;
    public bool IncludeComponentOperations { get; init; }
    public string[]? AlwaysOnOperationApps { get; init; }
    public string[]? OpenedOperationApps { get; init; }
    public string[]? ToolSources { get; init; }
    public string? MemoryScopeKey { get; init; }
    public string[]? PreferredToolNames { get; init; }
    public SystemOneHint? FastPath { get; init; }
    public string? ResonantPlaybookInstructions { get; init; }
    public bool RequireApprovalForWrites { get; init; }
    public Func<string, CancellationToken, Task>? OnCompactionSummary { get; init; }
    public Func<string, EntryId?, CancellationToken, Task>? OnCompactionCheckpoint { get; init; }
    public EntryId[]? TranscriptSources { get; init; }
    public bool ArchitecturePlanVerified { get; init; } = true;
    public string? ArchitecturePlanGateAction { get; init; }
    public string[]? PreflightDocUrls { get; init; }
    public string? PerceptionRepresentation { get; init; }
    public string[]? RequestedContracts { get; init; }
    public IReadOnlyList<AIFunction>? OnlyTools { get; init; }
}

internal sealed record SystemOneHint(string Tool, double Confidence)
{
    public string Instruction =>
        $"System-1 precedent: requests like this one were resolved by calling `{Tool}` (confidence {Confidence:0.00}). " +
        "If it fits this request, call it directly; otherwise ignore this hint and proceed normally.";
}
