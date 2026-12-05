using IntoChat.OS.Modules.Plugins.Connectors;
using IntoChat.OS.Modules.Plugins.Plaud;

namespace IntoChat.OS.Tests.Unit.Modules.Plugins;

public sealed class PostCallSynthesizerFacts
{
    [Fact]
    public void Synthesize_LinksOverlappingMeeting_StagesDraftWithoutAutoSending_AndDeduplicates()
    {
        var service = new PostCallSynthesizerService();
        var start = new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

        var meetings = new[]
        {
            new CalendarEventRecord(
                EventId: "evt-product-sync",
                CalendarId: "primary",
                Title: "Product Sync",
                Description: "Weekly sync with Petra",
                StartedAt: start,
                EndedAt: start.AddMinutes(45),
                Attendees: ["petra@company.com", "vlad@company.com"]),
        };

        var recording = new CallRecordingReady(
            RecordingId: "plaud-rec-001",
            Title: "Morning call",
            StartedAt: start.AddMinutes(4),
            EndedAt: start.AddMinutes(42),
            Transcript: "Petra: Let's ship M8 by Friday.",
            Summary: "Agreed to ship M8 by Friday.",
            Participants: ["Petra", "Vlad"],
            ActionItems: ["Ship M8 connectors", "Send recap to Petra"],
            Decisions: ["Use Opus-over-WebSocket for huddles"]);

        Assert.True(service.TryMarkProcessed(recording.RecordingId));
        Assert.False(service.TryMarkProcessed(recording.RecordingId));

        var result = service.Synthesize(recording, meetings);
        Assert.Equal("evt-product-sync", result.MatchedMeetingEventId);
        Assert.Equal("Product Sync", result.MatchedMeetingTitle);
        Assert.Equal(2, result.StagedActionItems.Length);
        Assert.Equal("Follow-up: Product Sync", result.DraftEmailSubject);
        Assert.Contains("petra@company.com", result.DraftEmailRecipients);
        Assert.False(result.EmailAutoSent);
        Assert.Contains("Product Sync", result.ApprovalPromptText);
        Assert.Contains("2 action items", result.ApprovalPromptText);
    }
}
