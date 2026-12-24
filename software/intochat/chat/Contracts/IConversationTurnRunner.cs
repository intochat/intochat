namespace IntoChat.Chat;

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

[Signal("chat.agent.turn-requested")]
public sealed record AgentTurnRequested(
    NeuronId Thread,
    string AgentHandle,
    string UserMessage,
    string? MessageId = null,
    string? ModelId = null,
    string? OriginPersonAccount = null) : Signal;

[Signal("chat.agent.turn-cancelled")]
public sealed record AgentTurnCancelled(
    NeuronId Thread,
    string RunId) : Signal;

public interface IConversationTurnRunner
{
    Task<AgentTurnOutcome> ExecuteTurnAsync(
        IBrain brain,
        INeuronContext context,
        NeuronId threadNeuronId,
        AgentTurnRequest request,
        CancellationToken ct = default);

    void CancelTurn(NeuronId threadNeuronId, string runId);
}
