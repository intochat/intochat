using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Modules.AI.Voice;

/// <summary>
/// What one call said and did. The summary is null for a call where nothing was said.
/// Owns the call's <see cref="CallTranscript"/> and the small amount of call metadata the
/// summary card needs; it is the single source of truth for post-call memory.
/// </summary>
internal sealed class CallRecord
{
    // The assistant's lines are kept under this mark until the summary names the agent that spoke them.
    private const string AssistantId = "\u0001assistant";

    private readonly CallTranscript _transcript = new();
    private readonly List<string> _tools = [];
    private readonly HashSet<string> _humanParticipantIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();
    private int _turnSequence;

    public long Started { get; set; }

    public int LineCount => _transcript.Count;

    public void Heard(string text) => HeardFrom("You", text);

    public void HeardFrom(string? speaker, string text, string? participantId = null, DateTimeOffset? at = null)
    {
        var resolvedSpeaker = string.IsNullOrWhiteSpace(speaker) ? "You" : speaker.Trim();
        if (!string.IsNullOrWhiteSpace(participantId))
        {
            lock (_gate) { _humanParticipantIds.Add(participantId.Trim()); }
        }

        _transcript.Append(
            speakerId: string.IsNullOrWhiteSpace(participantId) ? resolvedSpeaker : participantId.Trim(),
            speakerName: resolvedSpeaker,
            text: text,
            turnId: $"heard-{Interlocked.Increment(ref _turnSequence)}",
            at: at ?? DateTimeOffset.UtcNow);
    }

    public void RecordParticipant(string? participantId)
    {
        if (string.IsNullOrWhiteSpace(participantId)) { return; }
        lock (_gate) { _humanParticipantIds.Add(participantId.Trim()); }
    }

    public void Replied(string? text, DateTimeOffset? at = null)
        => _transcript.Append(
            speakerId: AssistantId,
            speakerName: "Assistant",
            text: text,
            turnId: $"reply-{Interlocked.Increment(ref _turnSequence)}",
            at: at ?? DateTimeOffset.UtcNow);

    public void UsedTools(IEnumerable<string> names)
    {
        lock (_gate)
        {
            foreach (var name in names)
            {
                if (!string.IsNullOrWhiteSpace(name) && !_tools.Contains(name, StringComparer.Ordinal)) { _tools.Add(name); }
            }
        }
    }

    public CallSummaryDto? BuildSummary(
        string roomId,
        TimeSpan duration,
        DateTimeOffset endedAt,
        string assistantName = "Assistant",
        string mode = "voice")
    {
        var lines = _transcript.Snapshot();
        if (lines.Length == 0) { return null; }

        var durationSeconds = Math.Max(1, (int)Math.Round(duration.TotalSeconds));
        var startedAt = endedAt - TimeSpan.FromSeconds(durationSeconds);
        var transcript = lines
            .Select(line => new CallTranscriptLineDto(
                line.SpeakerId == AssistantId ? assistantName : line.SpeakerName,
                line.Text,
                line.At,
                line.SpeakerId == AssistantId ? null : line.SpeakerId))
            .ToArray();

        string[] participants;
        string[] tools;
        lock (_gate)
        {
            participants = transcript
                .Select(static line => line.Speaker)
                .Concat(_humanParticipantIds)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            tools = [.. _tools];
        }

        return new CallSummaryDto(
            RoomId: roomId,
            Mode: mode,
            DurationSeconds: durationSeconds,
            Participants: participants,
            ToolsUsed: tools,
            Transcript: transcript,
            StartedAt: startedAt,
            EndedAt: endedAt);
    }

    public string? Summary(TimeSpan duration, string assistantName = "Assistant")
    {
        var lines = _transcript.Snapshot();
        if (lines.Length == 0) { return null; }

        string[] tools;
        lock (_gate) { tools = [.. _tools]; }

        var minutes = (int)duration.TotalMinutes;
        var length = minutes > 0 ? $"{minutes} min {duration.Seconds:00} s" : $"{Math.Max(1, duration.Seconds)} s";
        var text = new System.Text.StringBuilder();
        text.Append("Voice call · ").Append(length).AppendLine();
        if (tools.Length > 0) { text.Append("Used ").Append(string.Join(", ", tools)).AppendLine(); }
        text.AppendLine().Append("Transcript (").Append(lines.Length).Append(lines.Length == 1 ? " line)" : " lines)").AppendLine();
        foreach (var line in lines)
        {
            text.Append("- **").Append(line.SpeakerId == AssistantId ? assistantName : line.SpeakerName).Append("**: ").Append(line.Text).AppendLine();
        }
        return text.ToString().TrimEnd();
    }
}
