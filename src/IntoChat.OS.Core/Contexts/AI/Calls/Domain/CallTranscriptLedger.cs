namespace IntoChat.OS.Modules.AI.Calls.Domain;

/// <summary>
/// The only merge rule for a call transcript: keyed by turn id, a final line always wins, an interim
/// line never overwrites a final one, blank turns are ignored and the list stays bounded. Both the
/// durable <c>ai.call-transcript</c> neuron and any in-memory transcript use this rule.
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
