using CallTranscriptLine = IntoChat.Software.Calls.Contracts.CallTranscriptLine;
using IntoChat.Software.Calls.Contracts;
using IntoChat.Software.Calls.Infrastructure.Voice;
namespace IntoChat.Software.Calls.Domain;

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
        AddExisting(existing, lines, index);
        MergeIncoming(incoming, lines, index);

        var overflow = lines.Count - Math.Max(1, maxLines);
        if (overflow > 0) { lines.RemoveRange(0, overflow); }
        return [.. lines];
    }

    private static void AddExisting(
        IReadOnlyList<CallTranscriptLine> existing,
        List<CallTranscriptLine> lines,
        Dictionary<string, int> index)
    {
        foreach (var line in existing)
        {
            if (IsUsable(line) && index.TryAdd(line.TurnId, lines.Count))
            {
                lines.Add(line);
            }
        }
    }

    private static void MergeIncoming(
        IReadOnlyList<CallTranscriptLine> incoming,
        List<CallTranscriptLine> lines,
        Dictionary<string, int> index)
    {
        foreach (var line in incoming)
        {
            if (!IsUsable(line)) { continue; }
            if (index.TryGetValue(line.TurnId, out var at))
            {
                if (!lines[at].IsFinal || line.IsFinal)
                {
                    lines[at] = line;
                }
                continue;
            }

            index[line.TurnId] = lines.Count;
            lines.Add(line);
        }
    }

    private static bool IsUsable(CallTranscriptLine line)
        => !string.IsNullOrWhiteSpace(line.TurnId) && !string.IsNullOrWhiteSpace(line.Text);
}
