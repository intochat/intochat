using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Calls.Domain;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

internal sealed record CallTranscriptState
{
    public CallTranscriptLine[] Lines { get; init; } = [];
}

/// <summary>
/// Durable, bounded, append-only transcript of one call, keyed by the call's room id in the brain
/// that hosts the call. Finals are appended and interims replace the line with the same turn id.
/// </summary>
[Neuron(ICallTranscript.Type)]
internal sealed class CallTranscriptNeuron : Neuron<CallTranscriptState>, ICallTranscript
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
