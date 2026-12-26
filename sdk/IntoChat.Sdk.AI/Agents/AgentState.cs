using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;

namespace IntoChat.Sdk.AI.Agents;

public enum AgentRunStatus { Running, Completed, Failed, Cancelled, Interrupted }

public sealed record AgentUsage(long? InputTokens, long? OutputTokens, long? TotalTokens);

public sealed record AgentToolCall(
    string CallId,
    string Name,
    string Arguments,
    string? Result = null,
    string? Code = null,
    string? Error = null);

public sealed record AgentRun(
    string RunId,
    AgentRunStatus Status,
    string UserText,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt = null,
    string? Reply = null,
    ResolvedModel? Model = null,
    AgentUsage? Usage = null,
    string? Error = null)
{
    public AgentToolCall[] ToolCalls { get; init; } = [];
    public bool Posted { get; init; }
    public string? FlowId { get; init; }
    public string? TraceId { get; init; }
    public AgentFailure Failure { get; init; }
}
