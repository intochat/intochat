using System.Text;
using DigitalBrain.Access;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Synapses;
using DigitalBrain.Runtime.Orleans.Testing;
using DigitalBrain.Runtime.Orleans.Tests.Integration.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration.Synapses;

public sealed class HeldSynapseFacts(HeldRetentionSilo silo) : IClassFixture<HeldRetentionSilo>
{
    private IHeldSynapses Held => silo.Services.GetRequiredService<IHeldSynapses>();

    internal static HeldStream Counted(NeuronId reader) => new(reader, ["probe.counted"]);

    [Fact]
    public async Task A_held_cursor_keeps_the_signals_it_has_not_read_past_the_history_window_and_releases_them_once_advanced()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        const string Source = "b1/probe.counter/held";
        var reader = NeuronId.Parse("b1/held.reader/pin");
        await silo.Get<ICounter>(Source).Add(1);
        await Held.Hold(Counted(reader), 0, ct);
        for (var i = 0; i < 6; i++) { await silo.Get<ICounter>(Source).Add(1); }
        await RuntimeTestHooks.ForceCheckpoint(silo.Services, "b1", ct);

        var unread = await Held.Read(Counted(reader), 0, 100, ct);
        Assert.False(unread.Trimmed);
        Assert.Equal(6, unread.Signals.Count);
        Assert.All(unread.Signals, signal => Assert.Equal(Source, signal.Publisher.ToString()));

        await Held.Advance(Counted(reader), unread.Read, ct);
        for (var i = 0; i < 3; i++) { await silo.Get<ICounter>(Source).Add(1); }
        await RuntimeTestHooks.ForceCheckpoint(silo.Services, "b1", ct);
        var next = await Held.Read(Counted(reader), 0, 100, ct);
        var journal = silo.Services.GetRequiredService<IBrainJournalWriter>();
        Assert.False(next.Trimmed);
        Assert.Equal(3, next.Signals.Count);
        Assert.Equal(7, (await journal.ReadSince("b1", Source, 0, 1, ct)).Floor);
    }

    [Fact]
    public async Task A_quiet_live_reader_keeps_pinning_past_the_stale_cursor_age_and_a_stopped_one_finds_its_history_trimmed()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var live = NeuronId.Parse("b6/held.reader/live");
        var stopped = NeuronId.Parse("b7/held.reader/stopped");
        await silo.Get<ICounter>("b6/probe.counter/quiet").Add(1);
        await silo.Get<ICounter>("b7/probe.counter/quiet").Add(1);
        await Held.Hold(Counted(live), 0, ct);
        await Held.Hold(Counted(stopped), 0, ct);
        await PollLiveWhileIdleAsync(live, ct);

        foreach (var brain in new[] { "b6", "b7" })
        {
            for (var i = 0; i < 6; i++) { await silo.Get<ICounter>($"{brain}/probe.counter/quiet").Add(1); }
            await RuntimeTestHooks.ForceCheckpoint(silo.Services, brain, ct);
        }
        var kept = await Held.Read(Counted(live), 0, 100, ct);
        var lost = await Held.Read(Counted(stopped), 0, 100, ct);
        Assert.False(kept.Trimmed);
        Assert.Equal(6, kept.Signals.Count);
        Assert.True(lost.Trimmed);
        Assert.True(lost.Floor > lost.From);
    }

    private async Task PollLiveWhileIdleAsync(NeuronId live, CancellationToken ct)
    {
        var until = DateTime.UtcNow + HeldRetentionSilo.StaleCursorAfter * 1.5;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        while (DateTime.UtcNow < until && await timer.WaitForNextTickAsync(ct))
        {
            Assert.Empty((await Held.Read(Counted(live), 0, 100, ct)).Signals);
        }
    }

    [Fact]
    public async Task A_held_synapse_hears_a_publisher_only_when_its_AdmitSynapse_admits_the_subscriber()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var admitted = NeuronId.Parse("b2/held.reader/ok-guarded");
        var refused = NeuronId.Parse("b2/held.reader/no-guarded");
        await Held.Hold(Counted(admitted), 0, ct);
        await Held.Hold(Counted(refused), 0, ct);
        await silo.Get<IGuarded>("b2/probe.guarded/held").Add(1);

        Assert.Single((await Held.Read(Counted(admitted), 0, 100, ct)).Signals);
        Assert.Empty((await Held.Read(Counted(refused), 0, 100, ct)).Signals);
    }

    [Fact]
    public async Task A_publisher_the_gate_refuses_hearing_is_passed_over_and_read_past()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var reader = NeuronId.Parse("b5/held.reader/gate");
        await Held.Hold(Counted(reader), 0, ct);
        await silo.Get<ICounter>($"b5/probe.counter/{RefuseHearing.Key}").Add(1);
        await silo.Get<ICounter>("b5/probe.counter/loud").Add(1);
        await silo.Get<ICounter>($"b5/probe.counter/{RefuseHearing.Key}").Add(1);

        var page = await Held.Read(Counted(reader), 0, 100, ct);
        var heard = Assert.Single(page.Signals);
        Assert.Equal("b5/probe.counter/loud", heard.Publisher.ToString());
        Assert.True(page.Read > heard.Position);
        Assert.Empty((await Held.Read(Counted(reader), page.Read, 100, ct)).Signals);
    }

    [Fact]
    public async Task A_held_synapse_on_a_signal_type_hears_the_signals_of_its_subtypes()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var reader = NeuronId.Parse("b8/held.reader/types");
        await silo.Get<ICounter>("b8/probe.counter/types").Add(1);
        await Held.Hold(new HeldStream(reader, ["probe.held.base"]), 0, ct);
        var journal = silo.Services.GetRequiredService<IBrainJournalWriter>();
        await journal.Append("b8", null, "b8/probe.counter/types", [new JournalSignalWrite("probe.held.derived", Encoding.UTF8.GetBytes("""{"value":7}"""))], ct);
        await silo.Get<ICounter>("b8/probe.counter/types").Add(1);

        var heard = Assert.Single((await Held.Read(new HeldStream(reader, ["probe.held.base"]), 0, 100, ct)).Signals);
        Assert.Equal("probe.held.derived", heard.Alias);
    }

    [Fact]
    public async Task A_cursor_write_that_lost_the_race_reads_again_and_keeps_the_later_position()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var reader = NeuronId.Parse("b9/held.reader/race");
        var held = silo.Services.GetRequiredService<HeldSynapses>();
        await Held.Hold(Counted(reader), 0, ct);
        for (var i = 0; i < 4; i++) { await silo.Get<ICounter>("b9/probe.counter/race").Add(1); }
        var positions = (await Held.Read(Counted(reader), 0, 100, ct)).Signals.Select(signal => signal.Position).ToArray();
        var retries = held.Retries;
        var raced = false;
        held.BeforeWrite = async subscriber =>
        {
            if (subscriber != reader || raced) { return; }
            raced = true;
            await Held.Advance(Counted(reader), positions[3], ct);
        };
        try { await Held.Advance(Counted(reader), positions[1], ct); }
        finally { held.BeforeWrite = null; }

        Assert.True(raced);
        Assert.Equal(retries + 1, held.Retries);
        Assert.Equal(positions[3], (await Held.Read(Counted(reader), 0, 100, ct)).Cursor);
    }

    [Fact]
    public async Task A_held_subscriber_is_listed_by_a_HeldSynapses_that_never_saw_it_hold()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var reader = NeuronId.Parse("b40/held.reader/restart");
        await Held.Hold(Counted(reader), 0, ct);
        var fresh = ActivatorUtilities.CreateInstance<HeldSynapses>(silo.Services);

        var listed = Assert.Single(await fresh.List(reader.Brain, ct));
        Assert.Equal(reader, listed.Subscriber);
        Assert.Equal(["probe.counted"], listed.Aliases);
        Assert.Empty(await fresh.List(new BrainId("b41"), ct));
    }

    [Fact]
    public async Task A_reader_waiting_for_arrival_wakes_on_the_append_its_synapse_hears()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var reader = NeuronId.Parse("b3/held.reader/wake");
        await Held.Hold(Counted(reader), 0, ct);
        var read = (await Held.Read(Counted(reader), 0, 100, ct)).Read;
        var waiting = Held.Arrival(Counted(reader), read, TimeSpan.FromMinutes(1), ct);
        await silo.Get<ICounter>("b3/probe.counter/wake").Add(1);
        await waiting.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Single((await Held.Read(Counted(reader), read, 100, ct)).Signals);
    }
}

[Signal("probe.held.base")]
public record HeldBase(int Value) : Signal;

[Signal("probe.held.derived")]
public sealed record HeldDerived(int Value) : HeldBase(Value);

public sealed class RefuseHearing : IAccessAdmissionStage
{
    public const string Key = "deaf";

    public ValueTask AdmitAsync(NeuronId target, AccessCall call, CancellationToken cancellationToken = default)
        => call.Method == "Hear" && target.Key == Key ? throw new UnauthorizedAccessException($"{target} may not be heard.") : ValueTask.CompletedTask;
}

public sealed class HeldRetentionSilo : SynapseSilo
{
    public static readonly TimeSpan StaleCursorAfter = TimeSpan.FromSeconds(10);

    protected override IReadOnlyDictionary<string, string?> Configuration { get; } = new Dictionary<string, string?>
    {
        [RuntimeOptions.Default.RetentionSection + ":HistoryWindowSignals"] = "2",
        [RuntimeOptions.Default.RetentionSection + ":HistoryWindowAge"] = "00:00:00",
        [RuntimeOptions.Default.RetentionSection + ":StaleCursorAfter"] = "00:00:10",
    };

    protected override Action<IServiceCollection>? ConfigureServices
        => services => services.AddSingleton<IAccessAdmissionStage, RefuseHearing>();
}
