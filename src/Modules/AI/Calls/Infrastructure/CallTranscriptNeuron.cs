using DigitalBrain.Neurons;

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

/// <summary>
/// Pure merge rule for <see cref="CallTranscriptNeuron"/>: keyed by turn id, a final line always wins,
/// an interim line never overwrites a final one, blank turns are ignored and the list stays bounded.
/// </summary>
internal static class CallTranscriptLedger
{
    public static CallTranscriptLine[] Apply(
        IReadOnlyList<CallTranscriptLine> existing,
        IReadOnlyList<CallTranscriptLine> incoming,
        int maxLines)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(incoming);
        if (incoming.Count == 0) { return [.. existing]; }

        var lines = new List<CallTranscriptLine>(existing.Count + incoming.Count);
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var line in existing)
        {
            if (!IsUsable(line)) { continue; }
            if (!index.TryAdd(line.TurnId, lines.Count)) { continue; }
            lines.Add(line);
        }

        foreach (var line in incoming)
        {
            if (!IsUsable(line)) { continue; }
            if (index.TryGetValue(line.TurnId, out var at))
            {
                if (lines[at].IsFinal && !line.IsFinal) { continue; }
                lines[at] = line;
                continue;
            }

            index[line.TurnId] = lines.Count;
            lines.Add(line);
        }

        var overflow = lines.Count - Math.Max(1, maxLines);
        if (overflow > 0) { lines.RemoveRange(0, overflow); }
        return [.. lines];
    }

    private static bool IsUsable(CallTranscriptLine line)
        => !string.IsNullOrWhiteSpace(line.TurnId) && !string.IsNullOrWhiteSpace(line.Text);
}
