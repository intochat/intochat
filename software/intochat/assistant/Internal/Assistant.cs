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

[StatelessWorker]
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
            var gate = TryGetPeer<IDecisionGate>(IDecisionGate.DefaultKey);
            var memory = TryGetPeer<IMemory>(IMemory.DefaultKey);
            var models = TryGetPeer<IModelRegistry>(IModelRegistry.DefaultKey);
            return await pipeline.ExecuteTurnAsync(
                Id.Brain,
                () => gate ?? throw new ArgumentException("IDecisionGate is not hosted in this silo."),
                () => memory ?? throw new ArgumentException("IMemory is not hosted in this silo."),
                request,
                history ?? [],
                sink,
                onReplyStarted: runId => _activeRunId = runId,
                getModels: models is not null ? () => models : null,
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
    {
        var gate = TryGetPeer<IDecisionGate>(IDecisionGate.DefaultKey);
        var memory = TryGetPeer<IMemory>(IMemory.DefaultKey);
        return pipeline.AskDirectAsync(
            Id.Brain,
            () => gate ?? throw new ArgumentException("IDecisionGate is not hosted in this silo."),
            () => memory ?? throw new ArgumentException("IMemory is not hosted in this silo."),
            systemPrompt,
            userPrompt,
            role,
            explicitModel,
            ct);
    }

    private T? TryGetPeer<T>(string key) where T : class, INeuron
    {
        try { return Get<T>(this.PeerId<T>(key)); }
        catch (ArgumentException) { return null; }
    }
}
