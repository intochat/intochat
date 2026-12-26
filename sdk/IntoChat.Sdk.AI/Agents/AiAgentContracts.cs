using IntoChat.AI.Models;
using IntoChat.Contracts;
using Orleans.Concurrency;

namespace IntoChat.Sdk.AI;

[GenerateSerializer, Immutable, Alias("os.ai.ui-card-payload")]
public sealed record UiCardPayload(
    [property: Id(0)] string Kind,
    [property: Id(1)] string Title,
    [property: Id(2)] string JsonPayload);

[GenerateSerializer, Immutable, Alias("os.ai.ask-result")]
public sealed record AiAskResult(
    [property: Id(0)] string Text,
    [property: Id(1)] string? ModelId = null,
    [property: Id(2)] UiCardPayload[]? Cards = null,
    [property: Id(3)] string? Error = null)
{
    public bool Succeeded => Error is null;
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface IAiAsk : INeuron
{
    public const string TypeName = "os.ai.ask";

    Task<AiAskResult> AskAsync(
        string systemPrompt,
        string userPrompt,
        ModelRole role = ModelRole.Chat,
        ModelId? explicitModel = null,
        string[]? toolSources = null,
        CancellationToken ct = default);
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface IAgentTurnSink : INeuron
{
    public const string TypeName = "os.ai.turn-sink";

    Task<string> BeginReplyAsync(string agentHandle, string? inReplyToEntryId = null, CancellationToken ct = default);

    Task StreamDeltaAsync(string replyId, string chunk, CancellationToken ct = default);

    Task CompleteReplyAsync(string replyId, UiCardPayload[]? cards = null, string? modelId = null, CancellationToken ct = default);

    Task FailReplyAsync(string replyId, string error, CancellationToken ct = default);
}

[GenerateSerializer, Immutable, Alias("os.ai.turn-authority")]
public sealed record AgentTurnAuthority(
    [property: Id(0)] bool IsOwnerTrusted,
    [property: Id(1)] string MemoryScopeKey,
    [property: Id(2)] string? SharedRoomId = null)
{
    public static AgentTurnAuthority OwnerTrusted(string scopeKey = "owner") => new(true, scopeKey);

    public static AgentTurnAuthority SharedRoomOnly(string roomId) => new(false, $"shared-room:{roomId}", roomId);
}

[GenerateSerializer, Signal("os.ai.turn.requested")]
public sealed record AgentTurnRequested(
    [property: Id(0)] string ConversationId,
    [property: Id(1)] string UserEntryId,
    [property: Id(2)] string AgentHandle,
    [property: Id(3)] string Prompt,
    [property: Id(4)] AgentTurnAuthority Authority,
    [property: Id(5)] NeuronId? ReplySink = null,
    [property: Id(6)] ModelRole Role = ModelRole.Chat,
    [property: Id(7)] ModelId? ExplicitModel = null,
    [property: Id(8)] string[]? AttachmentPaths = null) : Signal;
