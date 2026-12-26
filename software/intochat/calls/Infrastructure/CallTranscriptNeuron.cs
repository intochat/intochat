using CallTranscriptLine = IntoChat.Software.Calls.Contracts.CallTranscriptLine;
using IntoChat.Software.Calls.Contracts;
using IntoChat.Software.Calls.Infrastructure.Voice;
using IntoChat.Sdk.Orleans;
using IntoChat.Software.Calls.Domain;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;

namespace IntoChat.Software.Calls.Infrastructure;

[GenerateSerializer, Alias("calls.transcript-state")]
internal sealed record CallTranscriptState
{
    [Id(0)] public CallTranscriptLine[] Lines { get; init; } = [];
}

[GrainType(ICallTranscript.Type)]
internal sealed class CallTranscriptNeuron(
    [PersistentState("call-transcript", "brain-state")] IPersistentState<CallTranscriptState> state)
    : Neuron<CallTranscriptState>(state), ICallTranscript
{
    public async Task<int> Append(CallTranscriptLine[] lines, CancellationToken ct = default)
    {
        this.RequireSameBrain();
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Length == 0) { return 0; }

        var next = CallTranscriptLedger.Apply(State.Lines, lines, ICallTranscript.MaxLines);
        if (next.AsSpan().SequenceEqual(State.Lines)) { return 0; }

        await Store(State with { Lines = next }).ConfigureAwait(true);
        return lines.Length;
    }

    public Task<CallTranscriptLine[]> Read(int skip = 0, int take = 500, CancellationToken ct = default)
    {
        this.RequireSameBrain();
        var start = Math.Clamp(skip, 0, State.Lines.Length);
        var count = Math.Min(Math.Clamp(take, 1, 500), State.Lines.Length - start);
        return Task.FromResult(State.Lines.AsSpan(start, count).ToArray());
    }
}
