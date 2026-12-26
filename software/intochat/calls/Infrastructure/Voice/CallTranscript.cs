namespace IntoChat.Software.Calls.Infrastructure.Voice;

internal sealed record CallTranscriptLine(
    string TurnId,
    string SpeakerId,
    string SpeakerName,
    string Text,
    DateTimeOffset At,
    bool IsFinal);

internal sealed class CallTranscript
{
    public const int MaxLines = 2_000;

    private readonly List<CallTranscriptLine> _lines = [];
    private readonly Dictionary<string, int> _indexByTurn = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    public int Count { get { lock (_gate) { return _lines.Count; } } }

    public void Append(string? speakerId, string? speakerName, string? text, string? turnId, DateTimeOffset at, bool isFinal = true)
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
                if (_lines[index].IsFinal && !isFinal) { return; }
                _lines[index] = line;
                return;
            }

            if (_lines.Count >= MaxLines) { return; }
            _indexByTurn[turn] = _lines.Count;
            _lines.Add(line);
        }
    }

    public CallTranscriptLine[] Snapshot() { lock (_gate) { return [.. _lines]; } }

    public string[] SpeakerIds()
    {
        lock (_gate)
        {
            return [.. _lines.Select(static l => l.SpeakerId).Where(static id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.OrdinalIgnoreCase)];
        }
    }
}
