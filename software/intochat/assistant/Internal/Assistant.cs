using System.Runtime.CompilerServices;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.Orleans;
using IntoChat.Software.Assistant.Internal.Work;
using Orleans;
using Orleans.Concurrency;

namespace IntoChat.Software.Assistant.Internal;

[GrainType(IAiAsk.TypeName)]
internal sealed class Assistant(TurnPipeline pipeline, AgentTurnWorkQueue? workQueue = null) : Neuron, IAiAsk
{
    private string? _activeRunId;
    private CancellationTokenSource? _activeCts;

    public static string KeyFor(string agentHandle, string conversationId)
        => $"{(string.IsNullOrWhiteSpace(agentHandle) ? ChatDefaults.DefaultAgentId : agentHandle.Trim())}:{conversationId}";

    protected override async IAsyncEnumerable<Signal> OnSignal(
        Impulse<Signal> impulse,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (impulse.Signal is not AgentTurnRequested req)
        {
            yield break;
        }

        await StartTurnAsync(req, [], ct);
    }

    public async Task<AiAskResult> StartTurnAsync(
        AgentTurnRequested request,
        ChatTurnMessage[] history,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _activeCts = linked;
        _activeRunId = request.UserEntryId;

        try
        {
            var sink = request.ReplySink is { } sinkId ? Get<IAgentTurnSink>(sinkId) : null;
            return await pipeline.ExecuteTurnAsync(
                Id.Brain,
                () => Get<IDecisionGate>(this.PeerId<IDecisionGate>(IDecisionGate.DefaultKey)),
                () => Get<IMemory>(this.PeerId<IMemory>(IMemory.DefaultKey)),
                request,
                history ?? [],
                sink,
                onReplyStarted: runId => _activeRunId = runId,
                getModels: () => Get<IModelRegistry>(this.PeerId<IModelRegistry>(IModelRegistry.DefaultKey)),
                ct: linked.Token);
        }
        finally
        {
            if (ReferenceEquals(_activeCts, linked))
            {
                _activeCts = null;
                _activeRunId = null;
            }
        }
    }

    public Task CancelTurnAsync(string runId, CancellationToken ct = default)
    {
        _ = workQueue?.TryCancel(Id.Brain, string.Empty, runId);
        if (_activeCts is { } cts
            && (string.IsNullOrWhiteSpace(runId) || string.Equals(_activeRunId, runId, StringComparison.Ordinal)))
        {
            cts.Cancel();
        }

        return Task.CompletedTask;
    }

    public Task<AiAskResult> AskAsync(
        string systemPrompt,
        string userPrompt,
        ModelRole role = ModelRole.Medium,
        ModelId? explicitModel = null,
        string[]? toolSources = null,
        CancellationToken ct = default)
        => pipeline.AskDirectAsync(
            Id.Brain,
            () => Get<IDecisionGate>(this.PeerId<IDecisionGate>(IDecisionGate.DefaultKey)),
            () => Get<IMemory>(this.PeerId<IMemory>(IMemory.DefaultKey)),
            systemPrompt,
            userPrompt,
            role,
            explicitModel,
            ct);
}
