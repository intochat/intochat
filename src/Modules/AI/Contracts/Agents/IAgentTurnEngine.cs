using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Agents;

[NeuronAlias("ai.turn-engine"), DefaultNeuronType("ai.turn-engine"), DefaultNeuronKey(DefaultKey)]
public interface IAgentTurnEngine
{
    const string DefaultKey = "default";

    [Interleaves, CallTimeout(900_000)]
    Task<AgentTurnOutcome> ExecuteTurnAsync(AgentTurnRequest request, CancellationToken ct = default);

    [Interleaves, OneWayCall]
    Task TriggerWatchdogTurnAsync(AgentTurnRequest request)
        => ExecuteTurnAsync(request);

    [Interleaves, OneWayCall]
    Task CancelTurnAsync(string replyId) => Task.CompletedTask;
}

public sealed record AgentTurnRequest(
    string AgentHandle,
    string ConversationKey,
    string UserMessage,
    string? MessageId = null,
    bool IsWatchdogFallback = false,
    string? ModelId = null,
    string? OriginPersonAccount = null);

public sealed record AgentTurnOutcome(
    bool Succeeded,
    string? ReplyMessageId = null,
    string? Error = null);
