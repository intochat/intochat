using IntoChat.OS.Modules.AI.Voice;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Voice;

// The Ino line posted into the thread when a voice call ends.
public sealed class CallRecordFacts
{
    [Fact]
    public void ASilentCallPostsNothing()
        => Assert.Null(new CallRecord().Summary(TimeSpan.FromSeconds(30)));

    [Fact]
    public void TheSummarySaysHowLongTheToolsUsedAndTheTranscript()
    {
        var call = new CallRecord();
        call.Heard("Which of my leads are still open?");
        call.UsedTools(["muncly.list_records", "muncly.list_records", " "]);
        call.Replied("You have four open leads.");

        var summary = call.Summary(TimeSpan.FromSeconds(124), "Ino");

        Assert.NotNull(summary);
        Assert.StartsWith("Voice call · 2 min 04 s", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("📞", summary, StringComparison.Ordinal);
        Assert.Contains("Used muncly.list_records", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("muncly.list_records, muncly.list_records", summary, StringComparison.Ordinal);
        Assert.Contains("Transcript (2 lines)", summary, StringComparison.Ordinal);
        Assert.Contains("- **You**: Which of my leads are still open?", summary, StringComparison.Ordinal);
        Assert.Contains("- **Ino**: You have four open leads.", summary, StringComparison.Ordinal);

        var endedAt = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
        var dto = call.BuildSummary("call-1", TimeSpan.FromSeconds(124), endedAt, assistantName: "Ino", mode: "audio");
        Assert.NotNull(dto);
        Assert.Equal("call-1", dto!.RoomId);
        Assert.Equal("audio", dto.Mode);
        Assert.Equal(124, dto.DurationSeconds);
        Assert.Equal(endedAt, dto.EndedAt);
        Assert.Equal(["muncly.list_records"], dto.ToolsUsed);
        Assert.Equal(2, dto.Transcript.Length);
        Assert.Equal("You", dto.Transcript[0].Speaker);
        Assert.Equal("Ino", dto.Transcript[1].Speaker);
    }
}
