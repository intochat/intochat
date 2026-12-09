using IntoChat.OS.Modules.AI.Calls;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Calls;

public sealed class LiveKitTranscriptWriterFacts
{
    private static readonly DateTimeOffset At = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FinalsAppendAndInterimsStayOnTheLiveRail()
    {
        var durable = new RecordingTranscript();
        var writer = new LiveKitTranscriptWriter(durable, room: null, NullLogger<LiveKitTranscriptWriter>.Instance);

        await writer.WriteAsync(
            new TranscriptSegment("item-1", "alice", "Alice", "hello", IsFinal: false, At, TrackSid: "TR_1"),
            Ct);
        Assert.Empty(durable.Lines);

        await writer.WriteAsync(
            new TranscriptSegment("item-1", "alice", "Alice", "hello there", IsFinal: true, At, TrackSid: "TR_1"),
            Ct);

        var line = Assert.Single(durable.Lines);
        Assert.Equal(
            ("item-1", "alice", "Alice", "hello there", true),
            (line.TurnId, line.SpeakerId, line.Speaker, line.Text, line.IsFinal));
    }

    [Fact]
    public async Task BlankSegmentsAreIgnored()
    {
        var durable = new RecordingTranscript();
        var writer = new LiveKitTranscriptWriter(durable, room: null, NullLogger<LiveKitTranscriptWriter>.Instance);

        await writer.WriteAsync(new TranscriptSegment("item-1", "alice", "Alice", "   ", IsFinal: true, At), Ct);

        Assert.Empty(durable.Lines);
    }

    private sealed class RecordingTranscript : ICallTranscript
    {
        public List<CallTranscriptLine> Lines { get; } = [];

        public Task<int> Append(CallTranscriptLine[] lines, CancellationToken ct = default)
        {
            Lines.AddRange(lines);
            return Task.FromResult(lines.Length);
        }

        public Task<CallTranscriptLine[]> Read(int skip = 0, int take = 500, CancellationToken ct = default)
            => Task.FromResult(CallTranscriptLedger.Apply([], Lines, ICallTranscript.MaxLines));
    }
}
