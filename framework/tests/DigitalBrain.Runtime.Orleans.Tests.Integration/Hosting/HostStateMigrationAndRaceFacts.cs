using DigitalBrain.Cryptography;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration.Hosting;

public sealed class HostStateMigrationAndRaceFacts(StatefulSilo silo) : IClassFixture<StatefulSilo>
{
    [Fact]
    public async Task Per_neuron_state_writes_stay_out_of_brain_outbox_and_legacy_embedded_records_migrate_on_load()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        for (var i = 0; i < 25; i++)
        {
            Assert.Equal(100 + i, await silo.Get<ICounter>($"b-lean/probe.counter/item-{i}").StoreQuiet(100 + i));
        }

        var coordinator = silo.Services.GetRequiredService<OrleansBrainCoordinator>();
        var durable = coordinator.ResolveDurableStore();
        await AssertOutboxExcludesAsync(coordinator, durable, "b-lean", "probe.counter/item-24", ct);
        await SeedLegacyOutboxAsync(durable);

        await silo.Restart(ct);
        Assert.Equal(124, await silo.Get<ICounter>("b-lean/probe.counter/item-24").Value());
        Assert.Equal(777, await silo.Get<ICounter>("b-legacy/probe.counter/migrated").Value());
        await AssertLegacyRecordsClearedAsync(silo.Services.GetRequiredService<OrleansBrainCoordinator>(), ct);
    }

    private static async Task AssertOutboxExcludesAsync(OrleansBrainCoordinator coordinator, global::Orleans.Storage.IGrainStorage durable, string brain, string forbidden, CancellationToken ct)
    {
        var outboxProbe = new global::Orleans.GrainState<StoredNeuronRecord>(new());
        await durable.ReadStateAsync("db._outbox", GrainId.Create("brain.journal", brain), outboxProbe);
        if (outboxProbe.RecordExists && outboxProbe.State is { Bytes.Length: > 0 } outboxState)
        {
            var leanKey = await coordinator.TryGetEncryptionKeyAsync(brain, durable, ct);
            var rawLean = leanKey is not null && Aead.IsVersioned(outboxState.Bytes)
                ? Aead.Open(leanKey, $"brain-outbox|{brain}", outboxState.Bytes)
                : outboxState.Bytes;
            Assert.DoesNotContain(forbidden, System.Text.Encoding.UTF8.GetString(rawLean), StringComparison.Ordinal);
        }
    }

    private static Task SeedLegacyOutboxAsync(global::Orleans.Storage.IGrainStorage durable)
    {
        var legacyRecordBytes = JournalPayloads.EncodeState(new CounterState { Value = 777 });
        var legacyOutbox = new PersistedBrainOutbox(
            Sequence: 3,
            Position: 0,
            Marks: [],
            Trimmed: [],
            Held: [],
            SubscriptionOwners: [],
            Records: [new PersistedOwnerRecords("neuron.host/b-legacy/probe.counter/migrated", [new PersistedNeuronRecord("count", legacyRecordBytes, 3, typeof(CounterState).FullName)])]);
        var legacyBytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(legacyOutbox, BrainOutboxJsonContext.Default.PersistedBrainOutbox);
        var legacyState = new global::Orleans.GrainState<StoredNeuronRecord>(new StoredNeuronRecord { Bytes = legacyBytes, Version = 3, StateType = "brain.outbox" });
        return durable.WriteStateAsync("db._outbox", GrainId.Create("brain.journal", "b-legacy"), legacyState);
    }

    private static async Task AssertLegacyRecordsClearedAsync(OrleansBrainCoordinator coordinator, CancellationToken ct)
    {
        var store = coordinator.ResolveDurableStore();
        var migratedOutbox = new global::Orleans.GrainState<StoredNeuronRecord>(new());
        await store.ReadStateAsync("db._outbox", GrainId.Create("brain.journal", "b-legacy"), migratedOutbox);
        Assert.True(migratedOutbox.RecordExists);
        Assert.NotNull(migratedOutbox.State);
        var legacyKey = await coordinator.TryGetEncryptionKeyAsync("b-legacy", store, ct);
        var rawMigrated = legacyKey is not null && Aead.IsVersioned(migratedOutbox.State!.Bytes)
            ? Aead.Open(legacyKey, "brain-outbox|b-legacy", migratedOutbox.State.Bytes)
            : migratedOutbox.State!.Bytes;
        var parsed = System.Text.Json.JsonSerializer.Deserialize(rawMigrated, BrainOutboxJsonContext.Default.PersistedBrainOutbox);
        Assert.NotNull(parsed);
        Assert.Null(parsed!.Records);
    }

    [Fact]
    public async Task Concurrent_state_only_writes_and_signal_emitting_saves_with_live_subscribers_never_corrupt_contiguity_or_etags()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        const string Brain = "b-race";

        await RunConcurrentStateAndSignalWavesAsync(Brain);
        await AssertRaceResultsAsync(Brain, ct);
    }

    private async Task RunConcurrentStateAndSignalWavesAsync(string brain)
    {
        var stateWave = Enumerable.Range(0, 48).Select(async idx =>
        {
            var counter = silo.Get<ICounter>($"{brain}/probe.counter/entry-{idx}");
            Assert.Equal(idx + 1, await counter.StoreQuiet(idx + 1));
            Assert.Equal(idx + 101, await counter.StoreQuiet(idx + 101));
        });

        var signalWave = Enumerable.Range(0, 8).Select(async pubIdx =>
        {
            var publisher = silo.Get<ICounter>($"{brain}/probe.counter/chat-{pubIdx}");
            for (var turn = 1; turn <= 6; turn++)
            {
                Assert.Equal(turn, await publisher.Add(1));
            }
        });

        await Task.WhenAll([.. stateWave, .. signalWave]);
    }

    private async Task AssertRaceResultsAsync(string brain, CancellationToken ct)
    {
        for (var idx = 0; idx < 48; idx++)
        {
            Assert.Equal(idx + 101, await silo.Get<ICounter>($"{brain}/probe.counter/entry-{idx}").Value());
        }

        var brainSignals = await silo.History(brain).Read(0, 200, ct);
        Assert.Equal((48, 48), (brainSignals.Last, brainSignals.Signals.Count));
        Assert.Equal(Enumerable.Range(1, 48).Select(static i => (long)i), brainSignals.Signals.Select(static s => s.Sequence));

        await silo.Restart(ct);
        Assert.Equal(148, await silo.Get<ICounter>($"{brain}/probe.counter/entry-47").Value());
        Assert.Equal(6, await silo.Get<ICounter>($"{brain}/probe.counter/chat-7").Value());
        var reloaded = await silo.History(brain).Read(0, 200, ct);
        Assert.Equal((48, 48), (reloaded.Last, reloaded.Signals.Count));
    }
}
