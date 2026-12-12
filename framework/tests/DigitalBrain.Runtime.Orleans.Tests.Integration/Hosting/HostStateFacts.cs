using DigitalBrain.Neurons;
using System.Collections.Concurrent;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Synapses;
using DigitalBrain.Runtime.Orleans.Testing;
using DigitalBrain.Hosting;
using DigitalBrain.Kernel;
using DigitalBrain.Testing;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Configuration;
using Orleans.Hosting;
using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration.Hosting;

/// <summary>A local silo on a kept Home with BrainLog as the <c>cluster</c> store and the hosting module composed.</summary>
public sealed class StatefulSilo : IAsyncLifetime
{
    private readonly TempHome _home = new();
    private IInProcessHost? _host;

    public IServiceProvider Services => (_host ?? throw new InvalidOperationException("Not started.")).Services;

    public T Get<T>(string id) where T : class => NeuronHosting.Get<T>(Services, NeuronId.Parse(id));

    public ISignalHistory History(string brain) => Services.GetRequiredService<DigitalBrain.Runtime.Orleans.Storage.OrleansBrainCoordinator>().For(NeuronId.Parse(brain + "/x/y").Brain.Value);

    public Task Restart(CancellationToken ct) => _host!.Restart(ct);

    public async ValueTask InitializeAsync()
        => _host = await new LocalSiloHostFactory(new Stores()).Start(new InProcessHostOptions { Home = _home.Path, Modules = [typeof(HostingModule)] }, CancellationToken.None);

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_host is not null) { await _host.DisposeAsync(); }
        }
        finally
        {
            _home.Dispose();
        }
    }

    private sealed class Stores : IClusterStoreRegistration
    {
        public void Register(ISiloBuilder silo)
        {
            silo.AddBrainStorage(typeof(HostingModule).Assembly);
            silo.Configure<ReminderOptions>(options => options.MinimumReminderPeriod = TimeSpan.FromSeconds(1));
        }
    }
}

// 04 D-01, 06 D-02, D-14: the host neuron context over BrainLog.
public sealed class HostStateFacts(StatefulSilo silo) : IClassFixture<StatefulSilo>
{
    [Fact]
    public async Task Save_writes_json_state_under_the_class_state_name_with_its_signals_in_one_entry_and_state_reloads_after_restart()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var counter = silo.Get<ICounter>("b1/probe.counter/save");
        Assert.Equal(2, await counter.Add(2));
        Assert.Equal(5, await counter.Add(3));

        var coordinator = silo.Services.GetRequiredService<DigitalBrain.Runtime.Orleans.Storage.OrleansBrainCoordinator>();
        var record = await coordinator.For("b1").ReadRawRecordAsync("neuron.host/b1/probe.counter/save", "count", ct);
        Assert.NotNull(record);
        Assert.Equal(5, JournalPayloads.DecodeState<CounterState>(record.Bytes)!.Value);
        var page = await silo.History("b1").Read(NeuronId.Parse("b1/probe.counter/save"), 0, 10, ct);
        Assert.Equal([2, 5], page.Signals.Select(signal => ((Counted)signal.Signal).Value));
        Assert.Equal([1L, 2L], page.Signals.Select(signal => signal.Sequence));

        await silo.Restart(ct);
        Assert.Equal(5, await silo.Get<ICounter>("b1/probe.counter/save").Value());
    }

    [Fact]
    public async Task Publish_without_state_appends_a_signal_only_entry_then_announces_it()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var received = new ConcurrentQueue<(NeuronId Pub, Noted Signal)>();
        var clusterListeners = silo.Services.GetRequiredService<IClusterListeners>();
        await using var sub = await clusterListeners.Listen<Noted>("test.watcher", (pub, s, token) =>
        {
            received.Enqueue((pub, s));
            return Task.CompletedTask;
        });
        var counter = silo.Get<ICounter>("b1/probe.counter/note");
        await counter.Note("hi");

        var page = await silo.History("b1").Read(NeuronId.Parse("b1/probe.counter/note"), 0, 10, ct);
        Assert.Equal("hi", ((Noted)Assert.Single(page.Signals).Signal).Text);
        await AsyncWait.EventuallyAsync(() => !received.IsEmpty, ct: ct);
        var (itemPub, itemSignal) = Assert.Single(received);
        Assert.Equal(NeuronId.Parse("b1/probe.counter/note"), itemPub);
        Assert.Equal("hi", itemSignal.Text);
        Assert.Equal(0, await counter.Value());
    }

    [Fact]
    public async Task Publish_ephemeral_delivers_to_listeners_without_journal_append()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var clusterListeners = silo.Services.GetRequiredService<DigitalBrain.Kernel.IClusterListeners>();
        var heard = new ConcurrentQueue<string>();
        await using var reg = await clusterListeners.Listen<EphemeralPing>("test-ephemeral", (_, signal, _) =>
        {
            heard.Enqueue(signal.Message);
            return Task.CompletedTask;
        });

        var counter = silo.Get<ICounter>("b1/probe.counter/ephemeral");
        await counter.PingEphemeral("ping-fast");

        await AsyncWait.EventuallyAsync(() => !heard.IsEmpty, TimeSpan.FromSeconds(5), ct: ct);

        Assert.Equal(["ping-fast"], heard);
        var page = await silo.History("b1").Read(NeuronId.Parse("b1/probe.counter/ephemeral"), 0, 10, ct);
        Assert.Empty(page.Signals);
        Assert.Equal(0, page.Last);
    }

    [Fact]
    public async Task A_timer_runs_as_a_turn_and_a_reminder_fires_after_a_silo_restart()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var counter = silo.Get<ICounter>("b1/probe.counter/timed");
        await counter.Tick("timer", 50);
        await ProbeLog.Until(() => CounterLog.Ticks.ContainsKey("b1/probe.counter/timed:timer"), ct);

        await counter.Remind("once-restart", 8000, 1000);
        await silo.Restart(ct);
        await AsyncWait.EventuallyAsync(() => CounterLog.Ticks.ContainsKey("b1/probe.counter/timed:once-restart"), TimeSpan.FromSeconds(60), ct: ct);
    }

    [Fact]
    public async Task Caller_is_the_stamped_neuron_History_is_limited_to_the_brain_and_a_stateless_Save_is_refused()
    {
        using var platform = TestStamp.Kernel();
        var a = silo.Get<ICounter>("b1/probe.counter/caller-a");
        Assert.Equal("", await a.Caller());
        Assert.Equal("b1/probe.counter/caller-a", await a.AskCaller("caller-b"));
        Assert.Equal("read", await a.ReadForeign("b1/probe.counter/caller-b"));
        Assert.Equal("refused", await a.ReadForeign("b2/probe.counter/caller-b"));
        Assert.Equal(0, await a.HistoryLast());

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => silo.Get<IStatelessSaver>("b1/probe.stateless.saver/x").Save());
        Assert.Contains("StatelessNeuron", error.Message);
    }

    [Fact]
    public async Task Per_neuron_state_writes_stay_out_of_brain_outbox_and_legacy_embedded_records_migrate_on_load()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;

        for (var i = 0; i < 25; i++)
        {
            Assert.Equal(100 + i, await silo.Get<ICounter>($"b-lean/probe.counter/item-{i}").StoreQuiet(100 + i));
        }

        var coordinator = silo.Services.GetRequiredService<DigitalBrain.Runtime.Orleans.Storage.OrleansBrainCoordinator>();
        var durable = coordinator.ResolveDurableStore();
        var outboxProbe = new global::Orleans.GrainState<DigitalBrain.Runtime.Orleans.Storage.StoredNeuronRecord>(new());
        await durable.ReadStateAsync("db._outbox", GrainId.Create("brain.journal", "b-lean"), outboxProbe);
        if (outboxProbe.RecordExists && outboxProbe.State is { Bytes.Length: > 0 } outboxState)
        {
            var leanKey = await coordinator.TryGetEncryptionKeyAsync("b-lean", durable, ct);
            var rawLean = leanKey is not null && DigitalBrain.Cryptography.Aead.IsVersioned(outboxState.Bytes)
                ? DigitalBrain.Cryptography.Aead.Open(leanKey, "brain-outbox|b-lean", outboxState.Bytes)
                : outboxState.Bytes;
            var outboxText = System.Text.Encoding.UTF8.GetString(rawLean);
            Assert.DoesNotContain("probe.counter/item-24", outboxText, StringComparison.Ordinal);
        }

        // Seed a legacy brain outbox with embedded Records[] and no per-grain IGrainStorage file yet.
        var legacyRecordBytes = JournalPayloads.EncodeState(new CounterState { Value = 777 });
        var legacyOutbox = new DigitalBrain.Runtime.Orleans.Storage.PersistedBrainOutbox(
            Sequence: 3,
            Position: 0,
            Marks: [],
            Trimmed: [],
            Held: [],
            SubscriptionOwners: [],
            Records:
            [
                new DigitalBrain.Runtime.Orleans.Storage.PersistedOwnerRecords(
                    "neuron.host/b-legacy/probe.counter/migrated",
                    [new DigitalBrain.Runtime.Orleans.Storage.PersistedNeuronRecord("count", legacyRecordBytes, 3, typeof(CounterState).FullName)]),
            ]);
        var legacyBytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
            legacyOutbox,
            DigitalBrain.Runtime.Orleans.Storage.BrainOutboxJsonContext.Default.PersistedBrainOutbox);
        var legacyState = new global::Orleans.GrainState<DigitalBrain.Runtime.Orleans.Storage.StoredNeuronRecord>(
            new DigitalBrain.Runtime.Orleans.Storage.StoredNeuronRecord { Bytes = legacyBytes, Version = 3, StateType = "brain.outbox" });
        await durable.WriteStateAsync("db._outbox", GrainId.Create("brain.journal", "b-legacy"), legacyState);

        await silo.Restart(ct);

        Assert.Equal(124, await silo.Get<ICounter>("b-lean/probe.counter/item-24").Value());
        Assert.Equal(777, await silo.Get<ICounter>("b-legacy/probe.counter/migrated").Value());

        var afterCoordinator = silo.Services.GetRequiredService<DigitalBrain.Runtime.Orleans.Storage.OrleansBrainCoordinator>();
        var afterStore = afterCoordinator.ResolveDurableStore();
        var migratedOutbox = new global::Orleans.GrainState<DigitalBrain.Runtime.Orleans.Storage.StoredNeuronRecord>(new());
        await afterStore.ReadStateAsync("db._outbox", GrainId.Create("brain.journal", "b-legacy"), migratedOutbox);
        Assert.True(migratedOutbox.RecordExists);
        Assert.NotNull(migratedOutbox.State);
        var legacyKey = await afterCoordinator.TryGetEncryptionKeyAsync("b-legacy", afterStore, ct);
        var rawMigrated = legacyKey is not null && DigitalBrain.Cryptography.Aead.IsVersioned(migratedOutbox.State!.Bytes)
            ? DigitalBrain.Cryptography.Aead.Open(legacyKey, "brain-outbox|b-legacy", migratedOutbox.State.Bytes)
            : migratedOutbox.State!.Bytes;
        var parsedMigrated = System.Text.Json.JsonSerializer.Deserialize(
            rawMigrated,
            DigitalBrain.Runtime.Orleans.Storage.BrainOutboxJsonContext.Default.PersistedBrainOutbox);
        Assert.NotNull(parsedMigrated);
        Assert.Null(parsedMigrated!.Records);
    }

    [Fact]
    public async Task Concurrent_state_only_writes_and_signal_emitting_saves_with_live_subscribers_never_corrupt_contiguity_or_etags()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        const string Brain = "b-race";

        // 48 concurrent state-only StoreQuiet writers (simulating MemoryBatchWriter parallel memory-entry blobs)
        // racing simultaneously against 8 signal-emitting Counter.Add streams and repeated updates to the same state blobs!
        var stateWave = Enumerable.Range(0, 48).Select(async idx =>
        {
            var counter = silo.Get<ICounter>($"{Brain}/probe.counter/entry-{idx}");
            Assert.Equal(idx + 1, await counter.StoreQuiet(idx + 1));
            Assert.Equal(idx + 101, await counter.StoreQuiet(idx + 101));
        });

        var signalWave = Enumerable.Range(0, 8).Select(async pubIdx =>
        {
            var publisher = silo.Get<ICounter>($"{Brain}/probe.counter/chat-{pubIdx}");
            for (var turn = 1; turn <= 6; turn++)
            {
                var next = await publisher.Add(1);
                Assert.Equal(turn, next);
            }
        });

        await Task.WhenAll([.. stateWave, .. signalWave]);

        // Verify all 48 state-only records and all 8*6 = 48 signals persisted contiguously with zero InvalidDataException or 412 errors.
        for (var idx = 0; idx < 48; idx++)
        {
            Assert.Equal(idx + 101, await silo.Get<ICounter>($"{Brain}/probe.counter/entry-{idx}").Value());
        }

        var brainSignals = await silo.History(Brain).Read(0, 200, ct);
        Assert.Equal(48, brainSignals.Last);
        Assert.Equal(48, brainSignals.Signals.Count);
        Assert.Equal(Enumerable.Range(1, 48).Select(static i => (long)i), brainSignals.Signals.Select(static s => s.Sequence));

        await silo.Restart(ct);

        Assert.Equal(148, await silo.Get<ICounter>($"{Brain}/probe.counter/entry-47").Value());
        Assert.Equal(6, await silo.Get<ICounter>($"{Brain}/probe.counter/chat-7").Value());
        var reloadedSignals = await silo.History(Brain).Read(0, 200, ct);
        Assert.Equal(48, reloadedSignals.Last);
        Assert.Equal(48, reloadedSignals.Signals.Count);
    }
}
