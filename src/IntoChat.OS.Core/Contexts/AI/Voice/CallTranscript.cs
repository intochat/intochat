namespace IntoChat.OS.Modules.AI.Voice;

/// <summary>
/// One spoken line in a call transcript. <see cref="TurnId"/> is the identity the live
/// UI uses to replace an interim line with its final version; it is never the display id.
/// </summary>
internal sealed record CallTranscriptLine(
    string TurnId,
    string SpeakerId,
    string SpeakerName,
    string Text,
    DateTimeOffset At,
    bool IsFinal);

/// <summary>
/// The transcript of one call: an ordered, bounded, thread-safe list of lines keyed by turn.
/// Pure domain model with no transport, AI provider or UI dependency. A live caption arrives
/// as an interim line and is replaced in place by the final line with the same turn id, so the
/// transcript the call summary reads is exactly the transcript the participants saw.
/// </summary>
internal sealed class CallTranscript
{
    public const int MaxLines = 2_000;

    private readonly List<CallTranscriptLine> _lines = [];
    private readonly Dictionary<string, int> _indexByTurn = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    public int Count
    {
        get
        {
            lock (_gate) { return _lines.Count; }
        }
    }

    public void Append(
        string? speakerId,
        string? speakerName,
        string? text,
        string? turnId,
        DateTimeOffset at,
        bool isFinal = true)
    {
        if (string.IsNullOrWhiteSpace(text)) { return; }

        var id = string.IsNullOrWhiteSpace(speakerId) ? "you" : speakerId.Trim();
        var name = string.IsNullOrWhiteSpace(speakerName) ? id : speakerName.Trim();
        var turn = string.IsNullOrWhiteSpace(turnId) ? $"turn-{Guid.NewGuid():N}" : turnId.Trim();
        var line = new CallTranscriptLine(turn, id, name, text.Trim(), at, isFinal);

        lock (_gate)
        {
            if (_indexByTurn.TryGetValue(turn, out var index))
            {
                var existing = _lines[index];
                // A final line always wins; an interim line never overwrites a final one.
                if (existing.IsFinal && !isFinal) { return; }
                _lines[index] = line;
                return;
            }

            if (_lines.Count >= MaxLines) { return; }
            _indexByTurn[turn] = _lines.Count;
            _lines.Add(line);
        }
    }

    public CallTranscriptLine[] Snapshot()
    {
        lock (_gate) { return [.. _lines]; }
    }

    /// <summary>Distinct speaker ids in first-spoken order (the stable identity of each voice).</summary>
    public string[] SpeakerIds()
    {
        lock (_gate)
        {
            return [.. _lines
                .Select(static line => line.SpeakerId)
                .Where(static id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.OrdinalIgnoreCase)];
        }
    }
}
