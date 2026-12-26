using System.Runtime.CompilerServices;
using IntoChat.AI.Models;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.Memory;
using Orleans;
using Orleans.Concurrency;
using ModelRole = IntoChat.Sdk.AI.ModelRole;

namespace IntoChat.Assistant.Internal;

[StatelessWorker]
[GrainType(IAiAsk.TypeName)]
internal sealed class Assistant(TurnPipeline pipeline) : Neuron, IAiAsk
{
    protected override async IAsyncEnumerable<Signal> OnSignal(
        Impulse<Signal> impulse,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (impulse.Signal is not AgentTurnRequested req)
        {
            yield break;
        }

        var sink = req.ReplySink is { } sinkId ? Get<IAgentTurnSink>(sinkId.Key) : null;
        await pipeline.ExecuteTurnAsync(
            () => Get<IDecisionGate>(IDecisionGate.DefaultKey),
            () => Get<IMemory>(IMemory.DefaultKey),
            req,
            sink,
            ct);
    }

    public Task<AiAskResult> AskAsync(
        string systemPrompt,
        string userPrompt,
        ModelRole role = ModelRole.Chat,
        ModelId? explicitModel = null,
        string[]? toolSources = null,
        CancellationToken ct = default)
        => pipeline.AskDirectAsync(
            () => Get<IDecisionGate>(IDecisionGate.DefaultKey),
            () => Get<IMemory>(IMemory.DefaultKey),
            systemPrompt,
            userPrompt,
            role,
            explicitModel,
            ct);
}
