using System.Collections.Concurrent;
using IntoChat.Access;
using IntoChat.Chat;
using IntoChat.Modules.AI.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Modules.AI.Agents;

internal sealed class InoConversationTurnRunner(
    IServiceProvider services,
    IModelInference? inference = null,
    ILoggerFactory? loggerFactory = null) : IConversationTurnRunner
{
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _activeTurns = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Task<AgentTurnOutcome>> _inFlightByMessageKey = new(StringComparer.Ordinal);
    private readonly ILogger _logger = (ILogger?)loggerFactory?.CreateLogger<InoConversationTurnRunner>() ?? NullLogger.Instance;

    public Task<AgentTurnOutcome> ExecuteTurnAsync(
        IBrain brain,
        INeuronContext context,
        NeuronId threadNeuronId,
        AgentTurnRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);

        var conversationKey = AgentTurnHelpers.NormalizeConversationKey(request.ConversationKey, threadNeuronId.Brain);
        if (string.IsNullOrWhiteSpace(request.MessageId))
        {
            return CreatePipeline(brain, context, threadNeuronId.Brain).ExecuteTurnCoreAsync(request, conversationKey, threadNeuronId, ct);
        }

        var dedupKey = $"{conversationKey}::{request.MessageId.Trim()}";
        return _inFlightByMessageKey.GetOrAdd(
            dedupKey,
            _ => RunDeduplicatedCoreAsync(dedupKey, brain, context, threadNeuronId, conversationKey, request, ct));
    }

    public void CancelTurn(NeuronId threadNeuronId, string runId)
    {
        _ = threadNeuronId;
        if (!string.IsNullOrWhiteSpace(runId) && _activeTurns.TryGetValue(runId, out var cts))
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException ex)
            {
                _logger.LogDebug(ex, "Turn cancellation source for {RunId} was already disposed.", runId);
            }
        }
    }

    private async Task<AgentTurnOutcome> RunDeduplicatedCoreAsync(
        string dedupKey,
        IBrain brain,
        INeuronContext context,
        NeuronId threadNeuronId,
        string conversationKey,
        AgentTurnRequest request,
        CancellationToken ct)
    {
        try
        {
            return await CreatePipeline(brain, context, threadNeuronId.Brain)
                .ExecuteTurnCoreAsync(request, conversationKey, threadNeuronId, ct)
                .ConfigureAwait(false);
        }
        finally
        {
            _inFlightByMessageKey.TryRemove(dedupKey, out _);
        }
    }

    private TurnExecutionPipeline CreatePipeline(IBrain brain, INeuronContext context, BrainId brainId)
        => new(brain, context, brainId, services, inference ?? services.GetService<IModelInference>(), _logger, loggerFactory, _activeTurns);
}
