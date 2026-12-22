using DigitalBrain.Runtime.Orleans.Persistence;
using DigitalBrain.Runtime.Orleans.Serialization;
using DigitalBrain.Serialization;
using DigitalBrain.Streams;
using Xunit;

namespace DigitalBrain.Runtime.Orleans.Tests.Unit;

public sealed class InMemoryBrainPersistenceStoreTests
{
    [Fact]
    public async Task Neurons_UpsertLoadAndDelete()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryBrainPersistenceStore();
        var brainId = new BrainId("b-neurons");
        var neuronId = new NeuronId(brainId, "worker", "n1");

        await store.UpsertNeuronAsync(brainId, new NeuronDescriptor(neuronId, 0.25f), ct);
        await store.UpsertNeuronAsync(brainId, new NeuronDescriptor(neuronId, 0.45f), ct);

        var loaded = Assert.Single(await store.LoadNeuronsAsync(brainId, ct));
        Assert.Equal(neuronId, loaded.Id);
        Assert.Equal(0.45f, loaded.EffectiveThreshold);

        Assert.True(await store.DeleteNeuronAsync(brainId, neuronId, ct));
        Assert.Empty(await store.LoadNeuronsAsync(brainId, ct));
        Assert.False(await store.DeleteNeuronAsync(brainId, neuronId, ct));
    }

    [Fact]
    public async Task Synapses_UpsertLoadAndDelete()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryBrainPersistenceStore();
        var codec = new OrleansJsonCodec(DigitalBrainJsonRegistry.DefaultOptions);
        var brainId = new BrainId("b-syn");
        var target = new NeuronId(brainId, "motor", "m1");
        const string synapseId = "s-1";

        var adapted = (Synapse)new Synapse(synapseId, NeuronTarget.All, NeuronTarget.Of(target), 0.5f, canLearn: true)
            .Adapt(0.8f, 1.0f, 0.2f);
        await store.UpsertSynapseAsync(brainId, new PersistedSynapseRecord(synapseId, codec.Encode<ISynapse>(adapted).Utf8Json), ct);

        var record = Assert.Single(await store.LoadSynapsesAsync(brainId, ct));
        Assert.Equal(synapseId, record.SynapseId);
        var loaded = Assert.IsType<Synapse>(codec.Deserialize<ISynapse>(record.SynapseUtf8));
        Assert.True(loaded.LearnedDelta > 0f);

        Assert.True(await store.DeleteSynapseAsync(brainId, synapseId, ct));
        Assert.Empty(await store.LoadSynapsesAsync(brainId, ct));
        Assert.False(await store.DeleteSynapseAsync(brainId, synapseId, ct));
    }

    [Fact]
    public async Task StreamCursors_ValidateNonNegativeAndAdvanceMonotonically()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryBrainPersistenceStore();
        var topic = new SignalStreamTopic(new BrainId("b1"), "test.sig@1");
        const string sub = "sub-1";

        _ = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await store.CommitStreamCursorAsync(topic, sub, -1L, ct));

        await store.CommitStreamCursorAsync(topic, sub, 5L, ct);
        Assert.Equal(5L, await store.GetStreamCursorAsync(topic, sub, ct));

        await store.CommitStreamCursorAsync(topic, sub, 3L, ct);
        Assert.Equal(5L, await store.GetStreamCursorAsync(topic, sub, ct));

        await store.CommitStreamCursorAsync(topic, sub, 8L, ct);
        Assert.Equal(8L, await store.GetStreamCursorAsync(topic, sub, ct));
    }
}
