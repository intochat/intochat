using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI.Calls;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Calls;

public sealed class CallTranscriptLedgerFacts
{
    private static readonly BrainId Brain = new("owner");
    private static readonly DateTimeOffset At = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void AFinalLineReplacesItsInterimAndAnInterimNeverOverwritesAFinal()
    {
        var interim = new CallTranscriptLine("t-1", "alice", "Alice", "Hello", At, IsFinal: false);
        var final = new CallTranscriptLine("t-1", "alice", "Alice", "Hello there", At, IsFinal: true);

        var afterFinal = CallTranscriptLedger.Apply([interim], [final], maxLines: 10);
        Assert.Single(afterFinal);
        Assert.Equal("Hello there", afterFinal[0].Text);
        Assert.True(afterFinal[0].IsFinal);

        var afterLateInterim = CallTranscriptLedger.Apply(afterFinal, [interim], maxLines: 10);
        Assert.Single(afterLateInterim);
        Assert.Equal("Hello there", afterLateInterim[0].Text);
    }

    [Fact]
    public void RedeliveredTurnsAreIdempotentAndBlankLinesAreDropped()
    {
        var line = new CallTranscriptLine("t-1", "bob", "Bob", "Same words", At);
        var once = CallTranscriptLedger.Apply([], [line], maxLines: 10);
        var twice = CallTranscriptLedger.Apply(once, [line], maxLines: 10);

        Assert.Single(twice);
        Assert.Equal(once[0], twice[0]);

        var blanks = CallTranscriptLedger.Apply(twice, [
            new CallTranscriptLine("", "bob", "Bob", "no turn", At),
            new CallTranscriptLine("t-2", "bob", "Bob", "   ", At),
        ], maxLines: 10);
        Assert.Single(blanks);
    }

    [Fact]
    public void TheLedgerKeepsTheMostRecentLinesWithinItsBound()
    {
        var lines = Enumerable.Range(0, 5)
            .Select(i => new CallTranscriptLine($"t-{i}", "alice", "Alice", $"line {i}", At.AddSeconds(i)))
            .ToArray();

        var bounded = CallTranscriptLedger.Apply([], lines, maxLines: 3);

        Assert.Equal(["t-2", "t-3", "t-4"], bounded.Select(static l => l.TurnId));
    }

    [Fact]
    public async Task TheNeuronAppendsReadsAndIsIdempotentPerTurn()
    {
        await using var os = TestOS.Local(o => o.DefaultBrain = Brain);
        os.Register<CallTranscriptNeuron>();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", Brain));

        var transcript = os.Brain.Get<ICallTranscript>(ICallTranscript.IdOf(Brain, "call-1"));
        await transcript.Append([new CallTranscriptLine("t-1", Brain.Value, "You", "first", At, IsFinal: false)], Ct);
        await transcript.Append([new CallTranscriptLine("t-1", Brain.Value, "You", "first, final", At, IsFinal: true)], Ct);
        await transcript.Append([new CallTranscriptLine("t-2", ICallTranscript.AssistantSpeakerId, "Ino", "reply", At.AddSeconds(2))], Ct);

        var stored = await transcript.Read(0, 50, Ct);
        Assert.Equal(2, stored.Length);
        Assert.Equal("first, final", stored[0].Text);
        Assert.Equal(ICallTranscript.AssistantSpeakerId, stored[1].SpeakerId);

        await transcript.Append([new CallTranscriptLine("t-2", ICallTranscript.AssistantSpeakerId, "Ino", "reply", At.AddSeconds(2))], Ct);
        Assert.Equal(2, (await transcript.Read(0, 50, Ct)).Length);
    }
}
