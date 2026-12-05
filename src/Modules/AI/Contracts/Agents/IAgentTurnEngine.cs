using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Agents;

/// <summary>
/// Kernel Substrate contract for executing an agent turn (Option D Two-Plane OS).
/// Hot-swappable C# Cortex router behavior scripts and the 2s Safe-Mode Watchdog
/// invoke this contract so every turn enforces <c>security.posture</c>, assembles all 10 contexts,
/// streams to <c>IConversation</c>, and publishes <c>TurnSettled</c>.
/// </summary>
[NeuronAlias("ai.turn-engine"), DefaultNeuronType("ai.turn-engine"), DefaultNeuronKey(DefaultKey)]
public interface IAgentTurnEngine
{
    const string DefaultKey = "default";
    static string Key(string brainId) => $"{brainId}/main";

    [Interleaves]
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
