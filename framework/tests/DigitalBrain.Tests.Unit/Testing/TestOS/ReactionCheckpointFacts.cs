using OS = DigitalBrain.Testing.TestOS;
using static DigitalBrain.Testing.Tests.Unit.Hosting.ReactionDeliveryFacts;

namespace DigitalBrain.Testing.Tests.Unit.Hosting;

public sealed class ReactionCheckpointFacts
{
    private readonly Probe _probe = new();

    private OS Start(Action<TestOSOptions>? configure = null)
        => OS.Local(options => { options.Services = _probe; configure?.Invoke(options); }).Register(typeof(NumberSink).Assembly);

    private static async Task Emit(OS os, params int[] values)
    {
        foreach (var value in values) { await os.Get<INumberSource>(Source).Emit(value); }
        await os.Idle();
    }

    [Fact]
    public async Task A_stale_cursor_behind_a_forced_checkpoint_receives_Gap_then_the_signals_after_the_floor()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start(options =>
        {
            options.HistoryWindowSignals = 2;
            options.HistoryWindowAge = TimeSpan.FromMinutes(1);
            options.StaleCursorAfter = TimeSpan.FromMinutes(1);
        });
        await os.Get<INumberSink>(Sink).Subscribe(Source);
        await Emit(os, 1);
        await os.Deactivate(Sink);

        await Emit(os, 2, 3, 4, 5, 6);
        os.Clock.Advance(TimeSpan.FromMinutes(2));
        os.ForceCheckpoint(Brain);
        Assert.Equal(4, os.Journal(Brain).Floor(Source));

        await os.Activate(Sink);
        await os.Idle();

        Assert.Equal(["n:1", "gap:s:1-4", "n:5", "n:6"], _probe.Log);
        Assert.Equal(6, os.Cursor(Sink, Source));
    }

    [Fact]
    public async Task A_live_cursor_pins_the_floor()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start(options =>
        {
            options.HistoryWindowSignals = 2;
            options.HistoryWindowAge = TimeSpan.FromMinutes(1);
            options.StaleCursorAfter = TimeSpan.FromMinutes(10);
        });
        await os.Get<INumberSink>(Sink).Subscribe(Source);
        await Emit(os, 1);
        await os.Deactivate(Sink);
        await Emit(os, 2, 3, 4, 5, 6);
        os.Clock.Advance(TimeSpan.FromMinutes(2));

        os.ForceCheckpoint(Brain);
        await os.Activate(Sink);
        await os.Idle();

        Assert.Equal(1, os.Journal(Brain).Floor(Source));
        Assert.Equal(["n:1", "n:2", "n:3", "n:4", "n:5", "n:6"], _probe.Log);
    }

    [Fact]
    public async Task History_Read_returns_journal_pages_with_Floor_and_Last()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start(options => { options.HistoryWindowSignals = 2; options.HistoryWindowAge = TimeSpan.FromMinutes(1); });
        await Emit(os, 1, 2, 3, 4);
        var history = os.Journal(Brain);
        var ct = TestContext.Current.CancellationToken;

        var first = await history.Read(Source, 0, 2, ct);
        Assert.Equal((0L, 4L), (first.Floor, first.Last));
        Assert.Equal([1L, 2L], first.Signals.Select(entry => entry.Sequence));
        Assert.Equal(new Number(1), first.Signals[0].Signal);

        os.Clock.Advance(TimeSpan.FromMinutes(2));
        os.ForceCheckpoint(Brain);
        var trimmed = await history.Read(Source, 0, 10, ct);
        Assert.Equal((2L, 4L), (trimmed.Floor, trimmed.Last));
        Assert.Equal([3L, 4L], trimmed.Signals.Select(entry => entry.Sequence));

        var brain = await history.Read(0, 10, ct);
        Assert.Equal(4L, brain.Last);
        Assert.Equal([new Number(3), new Number(4)], brain.Signals.Select(entry => entry.Signal));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => history.Read(Source, 0, 0, ct));
    }

    [Fact]
    public async Task A_source_that_refuses_the_subscriber_makes_Ensure_throw_and_creates_no_synapse()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        var closed = new NeuronId(Brain, "rx.closed", "c");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => os.Get<INumberSink>(Sink).Subscribe(closed));
        await os.Get<INumberSource>(closed).Emit(1);
        await os.Idle();

        Assert.Empty(os.SynapsesOf(Sink));
        Assert.Empty(_probe.Log);
    }

    [Fact]
    public async Task Ensure_throws_on_a_StatelessNeuron()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        var stateless = new NeuronId(Brain, "rx.stateless", "x");

        await Assert.ThrowsAsync<InvalidOperationException>(() => os.Get<INumberSink>(stateless).Subscribe(Source));
        Assert.Empty(os.SynapsesOf(stateless));
    }
}
