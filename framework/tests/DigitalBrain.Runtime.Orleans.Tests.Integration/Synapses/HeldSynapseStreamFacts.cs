using System.Text;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans.Storage;
using DigitalBrain.Runtime.Orleans.Synapses;
using DigitalBrain.Runtime.Orleans.Tests.Integration.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration.Synapses;

public sealed class HeldSynapseStreamFacts(HeldRetentionSilo silo) : IClassFixture<HeldRetentionSilo>
{
    private IHeldSynapses Held => silo.Services.GetRequiredService<IHeldSynapses>();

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

        await AssertStreamBResumesAndListsCursorAsync(script, a, b, ct);
    }

    private async Task AssertStreamBResumesAndListsCursorAsync(NeuronId script, HeldStream a, HeldStream b, CancellationToken ct)
    {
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

    [Fact]
    public async Task A_new_stream_starts_at_the_cursor_of_the_subscribers_record_from_before_streams()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var script = NeuronId.Parse("b13/held.reader/legacy");
        const string source = "b13/probe.counter/legacy";
        await silo.Get<ICounter>(source).Add(1);
        var journal = silo.Services.GetRequiredService<OrleansBrainCoordinator>().For("b13");
        var before = Subscriptions.None(script).AddBrainWide(["probe.counted", "probe.held.base"], journal.Last, DateTimeOffset.UtcNow, exact: true);
        await journal.AppendRawAsync(HeldSynapses.OwnerPrefix + script,
            new RecordWrite(Subscriptions.RecordName, StateChange.Write, before.Encode(), null), null, "", [], ct);
        await silo.Get<ICounter>(source).Add(1);

        var stream = new HeldStream(script, ["probe.counted"]);
        await Held.Hold(stream, 0, ct);

        Assert.Single((await Held.Read(stream, 0, 100, ct)).Signals);
    }

    [Fact]
    public async Task A_subscribers_record_from_before_streams_is_not_listed_and_is_cleared_on_release()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var script = NeuronId.Parse("b42/held.reader/legacy");
        await silo.Get<ICounter>("b42/probe.counter/legacy").Add(1);
        var journal = silo.Services.GetRequiredService<OrleansBrainCoordinator>().For("b42");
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
        using var settle = new PeriodicTimer(TimeSpan.FromSeconds(2));
        await settle.WaitForNextTickAsync(ct);
        Assert.False(waiting.IsCompleted);
        var journal = silo.Services.GetRequiredService<IBrainJournalWriter>();
        await journal.Append("b16", null, Source, [new JournalSignalWrite("probe.held.base", Encoding.UTF8.GetBytes("""{"value":42}"""))], ct);
        await waiting.WaitAsync(TimeSpan.FromSeconds(10), ct);

        var page = await Held.Read(based, read, 100, ct);
        Assert.Equal(["probe.held.base"], page.Signals.Select(signal => signal.Alias).ToArray());
    }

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
