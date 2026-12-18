using System.Collections.Concurrent;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Agents;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI;

/// <summary>
/// Kernel Substrate turn engine neuron (<c>ai.turn-engine</c>, Two-Plane DDD OS).
/// Thin Orleans grain shell delegating turn coordination to <see cref="AgentTurnCoordinator"/>.
/// </summary>
[Neuron("ai.turn-engine")]
internal sealed class AgentTurnEngineNeuron(
    IServiceProvider? services = null,
    IModelInference? inference = null,
    ILogger<AgentTurnEngineNeuron>? logger = null,
    ILoggerFactory? loggerFactory = null)
    : DigitalBrain.Neurons.Neuron, IAgentTurnEngine
{
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _activeTurns = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Task<AgentTurnOutcome>> _inFlightByMessageKey = new(StringComparer.Ordinal);
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<AgentTurnEngineNeuron>.Instance;

    public Task CancelTurnAsync(string replyId)
    {
        if (!string.IsNullOrWhiteSpace(replyId) && _activeTurns.TryGetValue(replyId, out var cts))
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException ex) { _logger.LogDebug(ex, "Turn cancellation source for {ReplyId} was already disposed.", replyId); }
        }
        return Task.CompletedTask;
    }

    [On]
    public Task On(AgentRequestRouted routed)
    {
        ArgumentNullException.ThrowIfNull(routed);
        var conversationKey = AgentTurnHelpers.NormalizeConversationKey($"conversations/{routed.ConversationId}", Id.Brain);
        return ExecuteTurnAsync(new AgentTurnRequest(
            routed.TargetHandle,
            conversationKey,
            routed.Text,
            routed.EntryId,
            ModelId: routed.ModelId,
            OriginPersonAccount: routed.OriginPersonAccount));
    }

    public Task<AgentTurnOutcome> ExecuteTurnAsync(AgentTurnRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var conversationKey = AgentTurnHelpers.NormalizeConversationKey(request.ConversationKey, Id.Brain);
        if (string.IsNullOrWhiteSpace(request.MessageId))
        {
            return CreateCoordinator().ExecuteTurnCoreAsync(request, conversationKey, ct);
        }

        var dedupKey = $"{conversationKey}::{request.MessageId.Trim()}";
        return _inFlightByMessageKey.GetOrAdd(dedupKey, _ => RunDeduplicatedAsync(dedupKey, request, conversationKey, ct));
    }

    private async Task<AgentTurnOutcome> RunDeduplicatedAsync(
        string dedupKey,
        AgentTurnRequest request,
        string conversationKey,
        CancellationToken ct)
    {
        try
        {
            return await CreateCoordinator().ExecuteTurnCoreAsync(request, conversationKey, ct).ConfigureAwait(true);
        }
        finally
        {
            _inFlightByMessageKey.TryRemove(dedupKey, out _);
        }
    }

    private AgentTurnCoordinator CreateCoordinator() =>
        new(Brain, Context, Id.Brain, services, inference, _logger, loggerFactory, _activeTurns);

    internal static bool IsCallerStopMessage(string? message) => AgentTurnHelpers.IsCallerStopMessage(message);

    internal static string SanitizeTurnError(string? raw) => AgentTurnHelpers.SanitizeTurnError(raw);

    internal static string BuildInstructions(
        string handle,
        AgentDefinition? seated,
        string ownerRulesBlock,
        string codebaseBlock,
        ResponseModality modality = ResponseModality.Text)
        => AgentTurnHelpers.BuildInstructions(handle, seated, ownerRulesBlock, codebaseBlock, modality);
}
