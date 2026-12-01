using System.Text;
using DigitalBrain.Access;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Synapses;
using DigitalBrain.Runtime.Orleans.Testing;
using DigitalBrain.Runtime.Orleans.Tests.Integration.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration.Synapses;

// A held synapse is a durable subscriber read from outside the brain: its cursor pins retention like any subscriber's, and it
// hears by the publisher's AdmitSynapse. Each fact keeps its own brain: a brain-wide cursor pins every publisher of its brain.
public sealed class HeldSynapseFacts(HeldRetentionSilo silo) : IClassFixture<HeldRetentionSilo>
{
    private IHeldSynapses Held => silo.Services.GetRequiredService<IHeldSynapses>();

    [Fact]
    public async Task A_held_cursor_keeps_the_signals_it_has_not_read_past_the_history_window_and_releases_them_once_advanced()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        const string Source = "b1/probe.counter/held";
        var reader = NeuronId.Parse("b1/held.reader/pin");
        await silo.Get<ICounter>(Source).Add(1);
        await Held.Hold(reader, ["probe.counted"], 0, ct);
        for (var i = 0; i < 6; i++) { await silo.Get<ICounter>(Source).Add(1); }
        await RuntimeTestHooks.ForceCheckpoint(silo.Services, "b1", ct);

        var unread = await Held.Read(reader, 0, 100, ct);
        Assert.False(unread.Trimmed);
        Assert.Equal(6, unread.Signals.Count);
        Assert.All(unread.Signals, signal => Assert.Equal(Source, signal.Publisher.ToString()));

        await Held.Advance(reader, unread.Read, ct);
        for (var i = 0; i < 3; i++) { await silo.Get<ICounter>(Source).Add(1); }
        await RuntimeTestHooks.ForceCheckpoint(silo.Services, "b1", ct);
        var next = await Held.Read(reader, 0, 100, ct);
        var journal = silo.Services.GetRequiredService<IBrainJournalWriter>();
        Assert.False(next.Trimmed);
        Assert.Equal(3, next.Signals.Count);
        Assert.Equal(7, (await journal.ReadSince("b1", Source, 0, 1, ct)).Floor);
    }

    // A reader that keeps reading renews its cursor, so a quiet but live subscriber pins past the stale-cursor age; one that
    // stopped reading for longer stops pinning, and its next read reports the trim.
    [Fact]
    public async Task A_quiet_live_reader_keeps_pinning_past_the_stale_cursor_age_and_a_stopped_one_finds_its_history_trimmed()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var live = NeuronId.Parse("b6/held.reader/live");
        var stopped = NeuronId.Parse("b7/held.reader/stopped");
        await silo.Get<ICounter>("b6/probe.counter/quiet").Add(1);
        await silo.Get<ICounter>("b7/probe.counter/quiet").Add(1);
        await Held.Hold(live, ["probe.counted"], 0, ct);
        await Held.Hold(stopped, ["probe.counted"], 0, ct);
        var until = DateTime.UtcNow + HeldRetentionSilo.StaleCursorAfter * 1.5;
        while (DateTime.UtcNow < until)
        {
            Assert.Empty((await Held.Read(live, 0, 100, ct)).Signals);
            await Task.Delay(250, ct);
        }

        foreach (var brain in new[] { "b6", "b7" })
        {
            for (var i = 0; i < 6; i++) { await silo.Get<ICounter>($"{brain}/probe.counter/quiet").Add(1); }
            await RuntimeTestHooks.ForceCheckpoint(silo.Services, brain, ct);
        }
        var kept = await Held.Read(live, 0, 100, ct);
        var lost = await Held.Read(stopped, 0, 100, ct);
        Assert.False(kept.Trimmed);
        Assert.Equal(6, kept.Signals.Count);
        Assert.True(lost.Trimmed);
        Assert.True(lost.Floor > lost.From);
    }

    [Fact]
    public async Task A_held_synapse_hears_a_publisher_only_when_its_AdmitSynapse_admits_the_subscriber()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var admitted = NeuronId.Parse("b2/held.reader/ok-guarded");
        var refused = NeuronId.Parse("b2/held.reader/no-guarded");
        await Held.Hold(admitted, ["probe.counted"], 0, ct);
        await Held.Hold(refused, ["probe.counted"], 0, ct);
        await silo.Get<IGuarded>("b2/probe.guarded/held").Add(1);

        Assert.Single((await Held.Read(admitted, 0, 100, ct)).Signals);
        Assert.Empty((await Held.Read(refused, 0, 100, ct)).Signals);
    }

    // The access gate is asked whether the reading caller may hear each publisher; a refused one is passed over and the page
    // still reads past it, so the reader does not stall on it.
    [Fact]
    public async Task A_publisher_the_gate_refuses_hearing_is_passed_over_and_read_past()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var reader = NeuronId.Parse("b5/held.reader/gate");
        await Held.Hold(reader, ["probe.counted"], 0, ct);
        await silo.Get<ICounter>($"b5/probe.counter/{RefuseHearing.Key}").Add(1);
        await silo.Get<ICounter>("b5/probe.counter/loud").Add(1);
        await silo.Get<ICounter>($"b5/probe.counter/{RefuseHearing.Key}").Add(1);

        var page = await Held.Read(reader, 0, 100, ct);
        var heard = Assert.Single(page.Signals);
        Assert.Equal("b5/probe.counter/loud", heard.Publisher.ToString());
        Assert.True(page.Read > heard.Position);
        Assert.Empty((await Held.Read(reader, page.Read, 100, ct)).Signals);
    }

    // A synapse on a signal type hears its subtypes too: the one alias rule of every subscription (Subscription.Wants).
    [Fact]
    public async Task A_held_synapse_on_a_signal_type_hears_the_signals_of_its_subtypes()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var reader = NeuronId.Parse("b8/held.reader/types");
        await silo.Get<ICounter>("b8/probe.counter/types").Add(1);
        await Held.Hold(reader, ["probe.held.base"], 0, ct);
        var journal = silo.Services.GetRequiredService<IBrainJournalWriter>();
        await journal.Append("b8", null, "b8/probe.counter/types", [new JournalSignalWrite("probe.held.derived", Encoding.UTF8.GetBytes("""{"value":7}"""))], ct);
        await silo.Get<ICounter>("b8/probe.counter/types").Add(1);

        var heard = Assert.Single((await Held.Read(reader, 0, 100, ct)).Signals);
        Assert.Equal("probe.held.derived", heard.Alias);
    }

    // Two writers of one cursor: the write that finds the record changed since it read it reads again, and the cursor keeps the
    // later position.
    [Fact]
    public async Task A_cursor_write_that_lost_the_race_reads_again_and_keeps_the_later_position()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var reader = NeuronId.Parse("b9/held.reader/race");
        var held = silo.Services.GetRequiredService<HeldSynapses>();
        await Held.Hold(reader, ["probe.counted"], 0, ct);
        for (var i = 0; i < 4; i++) { await silo.Get<ICounter>("b9/probe.counter/race").Add(1); }
        var positions = (await Held.Read(reader, 0, 100, ct)).Signals.Select(signal => signal.Position).ToArray();
        var retries = held.Retries;
        var raced = false;
        held.BeforeWrite = async subscriber =>
        {
            if (subscriber != reader || raced) { return; }
            raced = true;
            await Held.Advance(reader, positions[3], ct);
        };
        try { await Held.Advance(reader, positions[1], ct); }
        finally { held.BeforeWrite = null; }

        Assert.True(raced);
        Assert.Equal(retries + 1, held.Retries);
        Assert.Equal(positions[3], (await Held.Read(reader, 0, 100, ct)).Cursor);
    }

    [Fact]
    public async Task A_reader_waiting_for_arrival_wakes_on_the_append_its_synapse_hears()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var reader = NeuronId.Parse("b3/held.reader/wake");
        await Held.Hold(reader, ["probe.counted"], 0, ct);
        var read = (await Held.Read(reader, 0, 100, ct)).Read;
        var waiting = Held.Arrival(reader, read, TimeSpan.FromMinutes(1), ct);
        await silo.Get<ICounter>("b3/probe.counter/wake").Add(1);
        await waiting.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Single((await Held.Read(reader, read, 100, ct)).Signals);
    }

    [Fact]
    public async Task Holding_a_second_alias_on_the_same_subscriber_unions_instead_of_overwriting_and_preserves_causal_order()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var reader = NeuronId.Parse("b10/held.reader/multi");
        const string source = "b10/probe.counter/multi";
        await silo.Get<ICounter>(source).Add(1);

        await Held.Hold(reader, ["probe.counted"], 0, ct);
        await Held.Hold(reader, ["probe.held.base"], 0, ct);

        var journal = silo.Services.GetRequiredService<IBrainJournalWriter>();
        await silo.Get<ICounter>(source).Add(1);
        await journal.Append("b10", null, source, [new JournalSignalWrite("probe.held.base", Encoding.UTF8.GetBytes("""{"value":42}"""))], ct);
        await silo.Get<ICounter>(source).Add(1);

        var all = await Held.Read(reader, 0, 100, ct);
        Assert.Equal(["probe.counted", "probe.held.base", "probe.counted"], all.Signals.Select(s => s.Alias).ToArray());

        var onlyBase = await Held.Read(reader, 0, 100, source: null, aliases: ["probe.held.base"], ct);
        Assert.Equal(["probe.held.base"], onlyBase.Signals.Select(s => s.Alias).ToArray());
    }

    [Fact]
    public async Task Publisher_filtered_held_synapse_delivers_only_matching_publisher_signals()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var reader = NeuronId.Parse("b11/held.reader/filtered");
        var wanted = NeuronId.Parse("b11/probe.counter/wanted");
        var other = NeuronId.Parse("b11/probe.counter/other");
        await silo.Get<ICounter>(wanted.ToString()).Add(1);
        await silo.Get<ICounter>(other.ToString()).Add(1);

        await Held.Hold(reader, ["probe.counted"], 0, source: wanted, ct);

        await silo.Get<ICounter>(other.ToString()).Add(1);
        await silo.Get<ICounter>(wanted.ToString()).Add(1);
        await silo.Get<ICounter>(other.ToString()).Add(1);

        var page = await Held.Read(reader, 0, 100, source: wanted, aliases: ["probe.counted"], ct);
        var signal = Assert.Single(page.Signals);
        Assert.Equal(wanted, signal.Publisher);
    }

    // One script follows a signal type brain-wide and from one publisher. The filtered follower acknowledging its signals must not
    // move the unfiltered follower past signals it has not handled: after a reconnect each still receives every signal it follows.
    [Fact]
    public async Task A_brain_wide_and_a_source_filtered_follower_of_one_script_each_receive_every_signal_across_a_reconnect()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var script = NeuronId.Parse("b12/script/both");
        var wanted = NeuronId.Parse("b12/probe.counter/wanted");
        var other = NeuronId.Parse("b12/probe.counter/other");
        await silo.Get<ICounter>(wanted.ToString()).Add(1);
        await silo.Get<ICounter>(other.ToString()).Add(1);
        await Held.Hold(script, ["probe.counted"], 0, source: null, ct);
        await Held.Hold(script, ["probe.counted"], 0, source: wanted, ct);

        await silo.Get<ICounter>(wanted.ToString()).Add(1);
        await silo.Get<ICounter>(other.ToString()).Add(1);
        await silo.Get<ICounter>(wanted.ToString()).Add(1);

        var filtered = await Held.Read(script, 0, 100, source: wanted, aliases: null, ct);
        Assert.Equal(2, filtered.Signals.Count);
        await Held.Advance(script, filtered.Signals[^1].Position, source: wanted, ct);

        // Reconnect: each follower reads again from the cursor the brain kept for it.
        var wide = await Held.Read(script, 0, 100, source: null, aliases: null, ct);
        Assert.Equal(3, wide.Signals.Count);
        var again = await Held.Read(script, 0, 100, source: wanted, aliases: null, ct);
        Assert.Empty(again.Signals);
    }
}

[Signal("probe.held.base")]
public record HeldBase(int Value) : Signal;

[Signal("probe.held.derived")]
public sealed record HeldDerived(int Value) : HeldBase(Value);

/// <summary>An admission stage that refuses hearing <see cref="Key"/>-keyed publishers and admits every other operation.</summary>
public sealed class RefuseHearing : IAccessAdmissionStage
{
    public const string Key = "deaf";

    public ValueTask AdmitAsync(NeuronId target, AccessCall call, CancellationToken cancellationToken = default)
        => call.Method == "Hear" && target.Key == Key ? throw new UnauthorizedAccessException($"{target} may not be heard.") : ValueTask.CompletedTask;
}

/// <summary>A history window of two signals, cursors that go stale after a few seconds, and a stage that refuses some hearing.</summary>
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
