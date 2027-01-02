using System.Runtime.CompilerServices;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.Orleans;
using IntoChat.Software.Assistant.Contracts;
using Orleans;
using Orleans.Concurrency;

namespace IntoChat.Software.Assistant.Internal;

[StatelessWorker]
[GrainType(IAiAsk.TypeName)]
internal sealed class Assistant(TurnPipeline pipeline) : Neuron, IAiAsk
{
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
            getModels: models is not null ? () => models : null,
            ct: ct);
    }

    public Task CancelTurnAsync(string runId, CancellationToken ct = default)
    {
        var colon = Id.Key.IndexOf(':', StringComparison.Ordinal);
        var conversationId = colon >= 0 && colon + 1 < Id.Key.Length
            ? Id.Key[(colon + 1)..]
            : Id.Key;
        if (string.IsNullOrWhiteSpace(conversationId))
        {
            return Task.CompletedTask;
        }

        return Get<IAgentTurnCoordinator>(this.PeerId<IAgentTurnCoordinator>(conversationId)).CancelAsync(runId, ct);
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
        var models = TryGetPeer<IModelRegistry>(IModelRegistry.DefaultKey);
        return pipeline.AskDirectAsync(
            Id.Brain,
            () => gate ?? throw new ArgumentException("IDecisionGate is not hosted in this silo."),
            () => memory ?? throw new ArgumentException("IMemory is not hosted in this silo."),
            systemPrompt,
            userPrompt,
            role,
            explicitModel,
            getModels: models is not null ? () => models : null,
            ct);
    }

    private T? TryGetPeer<T>(string key) where T : class, INeuron
    {
        try { return Get<T>(this.PeerId<T>(key)); }
        catch (ArgumentException) { return null; }
    }
}
