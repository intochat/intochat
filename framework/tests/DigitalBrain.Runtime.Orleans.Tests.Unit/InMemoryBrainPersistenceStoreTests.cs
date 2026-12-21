using DigitalBrain.Runtime.Orleans.Persistence;
using DigitalBrain.Runtime.Orleans.Serialization;
using DigitalBrain.Serialization;
using DigitalBrain.Streams;
using Xunit;

namespace DigitalBrain.Runtime.Orleans.Tests.Unit;

public sealed class InMemoryBrainPersistenceStoreTests
{
    [Fact]
    public async Task SignalWalAndCursors_AppendReplayAndCommit()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryBrainPersistenceStore();
        var topic = new SignalStreamTopic(new BrainId("b1"), "test.sig@1");
        const string sub = "sub-1";

        var seq1 = await store.AppendSignalWalAsync(topic, new byte[] { 10 }, DateTimeOffset.UnixEpoch, ct);
        var seq2 = await store.AppendSignalWalAsync(topic, new byte[] { 20 }, DateTimeOffset.UnixEpoch, ct);

        Assert.Equal(1L, seq1);
        Assert.Equal(2L, seq2);

        var replayed = await store.ReadSignalWalAsync(topic, 1L, ct: ct);
        var single = Assert.Single(replayed);
        Assert.Equal(2L, single.Sequence);

        await store.CommitStreamCursorAsync(topic, sub, 2L, ct);
        var committed = await store.GetStreamCursorAsync(topic, sub, ct);
        Assert.Equal(2L, committed);
    }

    [Fact]
    public async Task PersistedSynapseGraph_PersistsAndHydratesAcrossInstances()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryBrainPersistenceStore();
        var codec = new OrleansJsonCodec(DigitalBrainJsonRegistry.DefaultOptions);
        var brainId = new BrainId("b-syn");
        var target = new NeuronId(brainId, "motor", "m1");
        var synapseId = new SynapseId("s-1");

        await using var graph1 = new PersistedSynapseGraph(brainId, store, codec);
        var initial = new Synapse(synapseId, NeuronTarget.All, NeuronTarget.Of(target), 0.5f, canLearn: true);
        await graph1.ConnectAsync(initial, ct);
        await graph1.SetAsync(initial.Adapt(0.8f, 1.0f, 0.2f), ct);

        await using var graph2 = new PersistedSynapseGraph(brainId, store, codec);
        await graph2.HydrateAsync(ct);

        var loaded = Assert.IsType<Synapse>(Assert.Single(graph2.GetSynapses()));
        Assert.Equal(synapseId, loaded.Id);
        Assert.True(loaded.LearnedDelta > 0f);
    }
}
