using IntoChat.Modules.AI.Calls.Domain;
using IntoChat.UI;
using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;

namespace IntoChat.Modules.AI.Calls.Infrastructure;

[GenerateSerializer, Alias("calls.transcript-state")]
internal sealed record CallTranscriptState
{
    [Id(0)] public CallTranscriptLine[] Lines { get; init; } = [];
}

internal interface ICallTranscriptGrain : ICallTranscript, IGrainWithStringKey
{
    [ReadOnly]
    new Task<CallTranscriptLine[]> Read(int skip = 0, int take = 500, CancellationToken ct = default);
}

[GrainType(ICallTranscript.Type)]
internal sealed class CallTranscriptNeuron(
    [PersistentState("call-transcript", "brain-state")] IPersistentState<CallTranscriptState> state)
    : AggregateGrainBase<CallTranscriptState>(state), ICallTranscriptGrain
{
    public async Task<int> Append(CallTranscriptLine[] lines, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Length == 0) { return 0; }

        var next = CallTranscriptLedger.Apply(State.Lines, lines, ICallTranscript.MaxLines);
        if (next.AsSpan().SequenceEqual(State.Lines)) { return 0; }

        await Store(State with { Lines = next }).ConfigureAwait(true);
        return lines.Length;
    }

    public Task<CallTranscriptLine[]> Read(int skip = 0, int take = 500, CancellationToken ct = default)
    {
        RequireSameBrain();
        var start = Math.Clamp(skip, 0, State.Lines.Length);
        var count = Math.Min(Math.Clamp(take, 1, 500), State.Lines.Length - start);
        return Task.FromResult(State.Lines.AsSpan(start, count).ToArray());
    }
}
