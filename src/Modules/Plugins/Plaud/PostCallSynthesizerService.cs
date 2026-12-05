using IntoChat.OS.Modules.Plugins.Connectors;

namespace IntoChat.OS.Modules.Plugins.Plaud;

internal sealed record PostCallSynthesisResult(
    string RecordingId,
    string? MatchedMeetingEventId,
    string? MatchedMeetingTitle,
    string[] StagedActionItems,
    string? DraftEmailSubject,
    string[] DraftEmailRecipients,
    bool EmailAutoSent,
    string ApprovalPromptText);

/// <summary>
/// Proactive post-call synthesizer backing <c>skills/ino/post-call-synthesizer.cs</c>.
/// Matches incoming <see cref="CallRecordingReady"/> events against Calendar meetings within ±30 min,
/// extracts follow-up tasks and Gmail draft previews (never auto-sending external email),
/// and builds the proactive Ino approval prompt.
/// </summary>
internal sealed class PostCallSynthesizerService
{
    private static readonly TimeSpan OverlapTolerance = TimeSpan.FromMinutes(30);
    private readonly HashSet<string> _processedRecordingIds = new(StringComparer.OrdinalIgnoreCase);

    public bool TryMarkProcessed(string recordingId)
        => !string.IsNullOrWhiteSpace(recordingId) && _processedRecordingIds.Add(recordingId.Trim());

    public PostCallSynthesisResult Synthesize(
        CallRecordingReady recording,
        IReadOnlyList<CalendarEventRecord> recentMeetings)
    {
        ArgumentNullException.ThrowIfNull(recording);
        ArgumentNullException.ThrowIfNull(recentMeetings);

        CalendarEventRecord? bestMatch = null;
        var bestDelta = TimeSpan.MaxValue;

        foreach (var meeting in recentMeetings)
        {
            var delta = (recording.StartedAt - meeting.StartedAt).Duration();
            if (delta <= OverlapTolerance && delta < bestDelta)
            {
                bestDelta = delta;
                bestMatch = meeting;
            }
        }

        var recipients = bestMatch is not null && bestMatch.Attendees.Length > 0
            ? bestMatch.Attendees
            : recording.Participants;

        var title = bestMatch?.Title ?? recording.Title;
        var subject = $"Follow-up: {title}";
        var attendeeDisplay = recipients.Length > 0 ? string.Join(", ", recipients.Take(3)) : "participants";
        var prompt = bestMatch is not null
            ? $"Call synced & linked to '{bestMatch.Title}' with {attendeeDisplay}. I extracted {recording.ActionItems.Length} action items — want me to create the Gmail follow-up draft / tasks?"
            : $"Call '{recording.Title}' synced with {recording.ActionItems.Length} action items — want me to create follow-up tasks?";

        return new PostCallSynthesisResult(
            RecordingId: recording.RecordingId,
            MatchedMeetingEventId: bestMatch?.EventId,
            MatchedMeetingTitle: bestMatch?.Title,
            StagedActionItems: recording.ActionItems,
            DraftEmailSubject: subject,
            DraftEmailRecipients: recipients,
            EmailAutoSent: false,
            ApprovalPromptText: prompt);
    }
}
