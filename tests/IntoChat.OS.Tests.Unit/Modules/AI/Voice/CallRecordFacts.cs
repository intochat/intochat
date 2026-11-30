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
        Assert.StartsWith("📞 Voice call · 2 min 04 s", summary, StringComparison.Ordinal);
        Assert.Contains("Used muncly.list_records", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("muncly.list_records, muncly.list_records", summary, StringComparison.Ordinal);
        Assert.Contains("Transcript (2 lines)", summary, StringComparison.Ordinal);
        Assert.Contains("- **You**: Which of my leads are still open?", summary, StringComparison.Ordinal);
        Assert.Contains("- **Ino**: You have four open leads.", summary, StringComparison.Ordinal);
    }
}
