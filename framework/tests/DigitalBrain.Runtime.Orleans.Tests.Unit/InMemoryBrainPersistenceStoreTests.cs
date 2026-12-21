using DigitalBrain.Runtime.Orleans.Persistence;
using DigitalBrain.Streams;
using Xunit;

namespace DigitalBrain.Runtime.Orleans.Tests.Unit;

public sealed class InMemoryBrainPersistenceStoreTests
{
    [Fact]
    public async Task UpsertNeuronStateAsync_EnforcesOptimisticETagConcurrency()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryBrainPersistenceStore();
        var neuronId = new NeuronId(new BrainId("b1"), new NeuronType("mem"), new NeuronKey("n1"));

        var etag1 = await store.UpsertNeuronStateAsync(neuronId, new byte[] { 1, 2, 3 }, null, ct);
        var state = await store.ReadNeuronStateAsync(neuronId, ct);
        Assert.True(state.HasValue);
        Assert.Equal(etag1, state.Value.ETag);

        var etag2 = await store.UpsertNeuronStateAsync(neuronId, new byte[] { 4, 5 }, etag1, ct);
        Assert.NotEqual(etag1, etag2);

        _ = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => _ = await store.UpsertNeuronStateAsync(neuronId, new byte[] { 6 }, etag1, ct));
    }

    [Fact]
    public async Task SignalWalAndCursors_AppendReplayAndCommit()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryBrainPersistenceStore();
        var topic = new SignalStreamTopic(new BrainId("b1"), new SignalTypeId("test.sig@1"));
        var sub = new SubscriptionId("sub-1");

        var seq1 = await store.AppendSignalWalAsync(topic, new byte[] { 10 }, DateTimeOffset.UnixEpoch, ct);
        var seq2 = await store.AppendSignalWalAsync(topic, new byte[] { 20 }, DateTimeOffset.UnixEpoch, ct);

        Assert.Equal(1L, seq1);
        Assert.Equal(2L, seq2);

        var replayed = await store.ReadSignalWalAsync(topic, 1L, ct: ct);
        var single = Assert.Single(replayed);
        Assert.Equal(2L, single.Sequence);

        await store.CommitStreamCursorAsync(topic, sub, new StreamCursor(2L), ct);
        var committed = await store.GetStreamCursorAsync(topic, sub, ct);
        Assert.Equal(new StreamCursor(2L), committed);
    }

    [Fact]
    public void SqlBrainPersistenceSchema_ContainsAllFourTables()
    {
        Assert.Contains("brain_neuron_state", SqlBrainPersistenceSchema.SqliteWalDdl, StringComparison.Ordinal);
        Assert.Contains("brain_signal_wal", SqlBrainPersistenceSchema.SqliteWalDdl, StringComparison.Ordinal);
        Assert.Contains("brain_synapses", SqlBrainPersistenceSchema.SqliteWalDdl, StringComparison.Ordinal);
        Assert.Contains("brain_stream_cursors", SqlBrainPersistenceSchema.SqliteWalDdl, StringComparison.Ordinal);
        Assert.Contains("pg_notify", SqlBrainPersistenceSchema.PostgresDdl, StringComparison.Ordinal);
    }
}
