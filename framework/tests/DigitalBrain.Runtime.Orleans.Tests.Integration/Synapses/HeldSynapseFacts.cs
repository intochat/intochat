using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans.Hosting;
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
}

/// <summary>A history window of two signals with live cursors pinning it (the default stale-cursor age).</summary>
public sealed class HeldRetentionSilo : SynapseSilo
{
    protected override IReadOnlyDictionary<string, string?> Configuration { get; } = new Dictionary<string, string?>
    {
        [RuntimeOptions.Default.RetentionSection + ":HistoryWindowSignals"] = "2",
        [RuntimeOptions.Default.RetentionSection + ":HistoryWindowAge"] = "00:00:00",
    };
}
