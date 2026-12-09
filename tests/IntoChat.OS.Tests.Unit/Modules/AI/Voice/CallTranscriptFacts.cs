using IntoChat.OS.Modules.AI.Voice;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Voice;

public sealed class CallTranscriptFacts
{
    private static readonly DateTimeOffset At = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AFinalLineReplacesTheInterimLineWithTheSameTurn()
    {
        var transcript = new CallTranscript();

        transcript.Append("alice", "Alice", "Hello", "turn-1", At, isFinal: false);
        transcript.Append("alice", "Alice", "Hello there", "turn-1", At, isFinal: true);

        var line = Assert.Single(transcript.Snapshot());
        Assert.Equal("Hello there", line.Text);
        Assert.True(line.IsFinal);
    }

    [Fact]
    public void AnInterimLineNeverOverwritesAFinalLine()
    {
        var transcript = new CallTranscript();

        transcript.Append("alice", "Alice", "Hello there", "turn-1", At, isFinal: true);
        transcript.Append("alice", "Alice", "Hel", "turn-1", At, isFinal: false);

        var line = Assert.Single(transcript.Snapshot());
        Assert.Equal("Hello there", line.Text);
        Assert.True(line.IsFinal);
    }

    [Fact]
    public void SpeakerIdsAreDistinctAndKeepFirstSpokenOrder()
    {
        var transcript = new CallTranscript();

        transcript.Append("bob", "Bob", "First", "turn-1", At);
        transcript.Append("alice", "Alice", "Second", "turn-2", At);
        transcript.Append("bob", "Bob", "Third", "turn-3", At);

        Assert.Equal(["bob", "alice"], transcript.SpeakerIds());
        Assert.Equal(3, transcript.Count);
    }

    [Fact]
    public void BlankTextAndBlankTurnIdsAreSafe()
    {
        var transcript = new CallTranscript();

        transcript.Append("alice", "Alice", "  ", "turn-1", At);
        transcript.Append("alice", "Alice", "Kept", null, At);

        Assert.Equal(1, transcript.Count);
        Assert.False(string.IsNullOrWhiteSpace(transcript.Snapshot()[0].TurnId));
    }
}
