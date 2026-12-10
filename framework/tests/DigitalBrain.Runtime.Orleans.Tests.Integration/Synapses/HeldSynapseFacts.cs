using System.Text;
using DigitalBrain.Access;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Storage;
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

    private static HeldStream Counted(NeuronId reader) => new(reader, ["probe.counted"]);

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
        await Held.Hold(Counted(live), 0, ct);
        await Held.Hold(Counted(stopped), 0, ct);
        var until = DateTime.UtcNow + HeldRetentionSilo.StaleCursorAfter * 1.5;
        while (DateTime.UtcNow < until)
        {
            Assert.Empty((await Held.Read(Counted(live), 0, 100, ct)).Signals);
            await Task.Delay(250, ct);
        }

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

    // The access gate is asked whether the reading caller may hear each publisher; a refused one is passed over and the page
    // still reads past it, so the reader does not stall on it.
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

    // A synapse on a signal type hears its subtypes too: the one alias rule of every subscription (Subscription.Wants).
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

    // Two writers of one cursor: the write that finds the record changed since it read it reads again, and the cursor keeps the
    // later position.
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

    // The log's subscription index is the list: a HeldSynapses that never held or read the subscriber (a restarted process, or
    // another silo over the same logs) still lists it.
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

    // Two On streams of one script read at the same time (#703 B1): stream A acknowledging its own signal, and skipping past what
    // it does not hear, never passes a signal stream B has not acknowledged, so B finds it again after a reconnect.
    [Fact]
    public async Task Two_concurrent_streams_of_one_subscriber_never_pass_each_others_unread_signals_across_a_reconnect()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var script = NeuronId.Parse("b15/held.reader/script");
        const string source = "b15/probe.counter/streams";
        var a = new HeldStream(script, ["probe.counted"]);
        var b = new HeldStream(script, ["probe.held.base"]);
        await silo.Get<ICounter>(source).Add(1);
        await Task.WhenAll(Held.Hold(a, 0, ct), Held.Hold(b, 0, ct));

        var journal = silo.Services.GetRequiredService<IBrainJournalWriter>();
        await journal.Append("b15", null, source, [new JournalSignalWrite("probe.held.base", Encoding.UTF8.GetBytes("""{"value":1}"""))], ct);
        await silo.Get<ICounter>(source).Add(1);

        var pages = await Task.WhenAll(Held.Read(a, 0, 100, ct), Held.Read(b, 0, 100, ct));
        var counted = Assert.Single(pages[0].Signals);
        Assert.Equal("probe.held.base", Assert.Single(pages[1].Signals).Alias);
        await Held.Advance(a, counted.Position, ct);
        await Held.Advance(a, pages[0].Read, ct);

        // B's connection dropped before it acknowledged: the reconnect reads from B's own cursor.
        var again = await Held.Read(b, 0, 100, ct);
        var based = Assert.Single(again.Signals);
        Assert.Equal("probe.held.base", based.Alias);
        Assert.True(again.Cursor < based.Position);
        await Held.Advance(b, based.Position, ct);
        Assert.Empty((await Held.Read(a, 0, 100, ct)).Signals);
        Assert.Empty((await Held.Read(b, 0, 100, ct)).Signals);
        var listed = (await Held.List(script.Brain, ct)).Where(row => row.Subscriber == script).ToArray();
        Assert.Equal(2, listed.Length);
        Assert.Equal(based.Position, Assert.Single(listed, row => row.Aliases.SequenceEqual(["probe.held.base"])).Cursor);
    }

    // A script that drops an alias holds a narrower stream: it no longer hears the dropped alias, and it continues where the script
    // stopped instead of at the brain's present.
    [Fact]
    public async Task A_stream_that_drops_an_alias_hears_only_the_aliases_it_names_and_continues_from_the_subscribers_position()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var script = NeuronId.Parse("b10/held.reader/narrow");
        const string source = "b10/probe.counter/narrow";
        var journal = silo.Services.GetRequiredService<IBrainJournalWriter>();
        var wide = new HeldStream(script, ["probe.counted", "probe.held.base"]);
        await silo.Get<ICounter>(source).Add(1);
        await Held.Hold(wide, 0, ct);
        await silo.Get<ICounter>(source).Add(1);
        await journal.Append("b10", null, source, [new JournalSignalWrite("probe.held.base", Encoding.UTF8.GetBytes("""{"value":42}"""))], ct);
        var both = await Held.Read(wide, 0, 100, ct);
        Assert.Equal(["probe.counted", "probe.held.base"], both.Signals.Select(signal => signal.Alias).ToArray());
        await Held.Advance(wide, both.Signals[^1].Position, ct);

        await journal.Append("b10", null, source, [new JournalSignalWrite("probe.held.base", Encoding.UTF8.GetBytes("""{"value":43}"""))], ct);
        await silo.Get<ICounter>(source).Add(1);
        var narrow = new HeldStream(script, ["probe.counted"]);
        await Held.Hold(narrow, 0, ct);

        var heard = Assert.Single((await Held.Read(narrow, 0, 100, ct)).Signals);
        Assert.Equal("probe.counted", heard.Alias);
        Assert.True(heard.Position > both.Signals[^1].Position);
    }

    // A script that follows another signal than before (no alias in common) still continues from the script's position: what was
    // published while it was stopped reaches it.
    [Fact]
    public async Task A_stream_on_other_aliases_starts_at_the_subscribers_position_not_at_the_present()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var script = NeuronId.Parse("b14/held.reader/switch");
        const string source = "b14/probe.counter/switch";
        await silo.Get<ICounter>(source).Add(1);
        await Held.Hold(new HeldStream(script, ["probe.held.base"]), 0, ct);
        await silo.Get<ICounter>(source).Add(1);

        var counted = new HeldStream(script, ["probe.counted"]);
        await Held.Hold(counted, 0, ct);

        Assert.Single((await Held.Read(counted, 0, 100, ct)).Signals);
    }

    // A script's record from before its streams had cursors of their own is read forward once: a new stream starts at its cursor.
    [Fact]
    public async Task A_new_stream_starts_at_the_cursor_of_the_subscribers_record_from_before_streams()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var script = NeuronId.Parse("b13/held.reader/legacy");
        const string source = "b13/probe.counter/legacy";
        await silo.Get<ICounter>(source).Add(1);
        var journal = silo.Services.GetRequiredService<DigitalBrain.Runtime.Orleans.Storage.OrleansBrainCoordinator>().For("b13");
        var before = Subscriptions.None(script).AddBrainWide(["probe.counted", "probe.held.base"], journal.Last, DateTimeOffset.UtcNow, exact: true);
        await journal.AppendRawAsync(HeldSynapses.OwnerPrefix + script,
            new RecordWrite(Subscriptions.RecordName, StateChange.Write, before.Encode(), null), null, "", [], ct);
        await silo.Get<ICounter>(source).Add(1);

        var stream = new HeldStream(script, ["probe.counted"]);
        await Held.Hold(stream, 0, ct);

        Assert.Single((await Held.Read(stream, 0, 100, ct)).Signals);
    }

    // A record from before streams had cursors of their own is no stream: List leaves it out, and Release still clears it.
    [Fact]
    public async Task A_subscribers_record_from_before_streams_is_not_listed_and_is_cleared_on_release()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var script = NeuronId.Parse("b42/held.reader/legacy");
        await silo.Get<ICounter>("b42/probe.counter/legacy").Add(1);
        var journal = silo.Services.GetRequiredService<DigitalBrain.Runtime.Orleans.Storage.OrleansBrainCoordinator>().For("b42");
        var before = Subscriptions.None(script).AddBrainWide(["probe.counted"], journal.Last, DateTimeOffset.UtcNow, exact: true);
        await journal.AppendRawAsync(HeldSynapses.OwnerPrefix + script,
            new RecordWrite(Subscriptions.RecordName, StateChange.Write, before.Encode(), null), null, "", [], ct);
        await Held.Hold(new HeldStream(script, ["probe.held.base"]), 0, ct);

        var listed = Assert.Single(await Held.List(script.Brain, ct));
        Assert.Equal(script, listed.Subscriber);
        Assert.Equal(["probe.held.base"], listed.Aliases);

        await Held.Release(script, ct);

        Assert.Empty(await Held.List(script.Brain, ct));
        Assert.True(journal.Subscriptions.Of(script)?.Entries.IsEmpty ?? true);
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

        var stream = new HeldStream(reader, ["probe.counted"], wanted);
        await Held.Hold(stream, 0, ct);

        await silo.Get<ICounter>(other.ToString()).Add(1);
        await silo.Get<ICounter>(wanted.ToString()).Add(1);
        await silo.Get<ICounter>(other.ToString()).Add(1);

        var signal = Assert.Single((await Held.Read(stream, 0, 100, ct)).Signals);
        Assert.Equal(wanted, signal.Publisher);
    }
    // Holding a narrower alias set holds a narrower stream: a dropped alias neither reads nor wakes a reader waiting on it.
    [Fact]
    public async Task A_narrower_stream_is_not_woken_or_read_by_a_dropped_alias()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var reader = NeuronId.Parse("b16/held.reader/exact");
        const string Source = "b16/probe.counter/exact";
        await silo.Get<ICounter>(Source).Add(1);
        await Held.Hold(new HeldStream(reader, ["probe.counted", "probe.held.base"]), 0, ct);
        var based = new HeldStream(reader, ["probe.held.base"]);
        await Held.Hold(based, 0, ct);
        var read = (await Held.Read(based, 0, 100, ct)).Read;

        var waiting = Held.Arrival(based, read, TimeSpan.FromMinutes(1), ct);
        await silo.Get<ICounter>(Source).Add(1);
        await Task.Delay(TimeSpan.FromSeconds(2), ct);
        Assert.False(waiting.IsCompleted);
        var journal = silo.Services.GetRequiredService<IBrainJournalWriter>();
        await journal.Append("b16", null, Source, [new JournalSignalWrite("probe.held.base", Encoding.UTF8.GetBytes("""{"value":42}"""))], ct);
        await waiting.WaitAsync(TimeSpan.FromSeconds(10), ct);

        var page = await Held.Read(based, read, 100, ct);
        Assert.Equal(["probe.held.base"], page.Signals.Select(signal => signal.Alias).ToArray());
    }

    // One script follows a signal type brain-wide and from one publisher (as IScriptCursor keys them: script/{name} and
    // script/{name}@{publisher}). The filtered follower acknowledging its signals never moves the unfiltered one past signals it has
    // not handled: after a reconnect each still receives every signal it follows.
    [Fact]
    public async Task A_brain_wide_and_a_source_filtered_follower_of_one_script_each_receive_every_signal_across_a_reconnect()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var wanted = NeuronId.Parse("b12/probe.counter/wanted");
        var other = NeuronId.Parse("b12/probe.counter/other");
        var wide = new HeldStream(NeuronId.Parse("b12/script/both"), ["probe.counted"]);
        var filtered = new HeldStream(NeuronId.Parse($"b12/script/both@{wanted}"), ["probe.counted"], wanted);
        await silo.Get<ICounter>(wanted.ToString()).Add(1);
        await silo.Get<ICounter>(other.ToString()).Add(1);
        await Held.Hold(wide, 0, ct);
        await Held.Hold(filtered, 0, ct);

        await silo.Get<ICounter>(wanted.ToString()).Add(1);
        await silo.Get<ICounter>(other.ToString()).Add(1);
        await silo.Get<ICounter>(wanted.ToString()).Add(1);

        var fromWanted = await Held.Read(filtered, 0, 100, ct);
        Assert.Equal(2, fromWanted.Signals.Count);
        Assert.All(fromWanted.Signals, signal => Assert.Equal(wanted, signal.Publisher));
        await Held.Advance(filtered, fromWanted.Signals[^1].Position, ct);

        Assert.Equal(3, (await Held.Read(wide, 0, 100, ct)).Signals.Count);
        Assert.Empty((await Held.Read(filtered, 0, 100, ct)).Signals);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Held.Read(wide with { Source = wanted }, 0, 100, ct));
    }
    // Release lets go of every stream of a subscriber: none reads, none is listed, and a stream held afterwards starts afresh.
    [Fact]
    public async Task Releasing_a_subscriber_releases_every_one_of_its_streams()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var script = NeuronId.Parse("b17/held.reader/released");
        await silo.Get<ICounter>("b17/probe.counter/released").Add(1);
        var a = new HeldStream(script, ["probe.counted"]);
        var b = new HeldStream(script, ["probe.held.base"]);
        await Held.Hold(a, 0, ct);
        await Held.Hold(b, 0, ct);

        await Held.Release(script, ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Held.Read(a, 0, 100, ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Held.Read(b, 0, 100, ct));
        Assert.DoesNotContain(await Held.List(script.Brain, ct), row => row.Subscriber == script && row.Aliases.Count > 0);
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
