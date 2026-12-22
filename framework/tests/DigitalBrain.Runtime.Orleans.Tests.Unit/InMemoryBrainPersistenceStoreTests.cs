using DigitalBrain.Engine.Synapses;
using DigitalBrain.Runtime.Orleans.Persistence;
using DigitalBrain.Runtime.Orleans.Serialization;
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

        await store.UpsertNeuronAsync(brainId, new PersistedNeuronRecord(neuronId, 0.25f), ct);
        await store.UpsertNeuronAsync(brainId, new PersistedNeuronRecord(neuronId, 0.45f), ct);

        var loaded = Assert.Single(await store.LoadNeuronsAsync(brainId, ct));
        Assert.Equal(neuronId, loaded.Id);
        Assert.Equal(0.45f, loaded.ThresholdOverride);

        Assert.True(await store.DeleteNeuronAsync(brainId, neuronId, ct));
        Assert.Empty(await store.LoadNeuronsAsync(brainId, ct));
        Assert.False(await store.DeleteNeuronAsync(brainId, neuronId, ct));
    }

    [Fact]
    public async Task Synapses_UpsertLoadAndDelete()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryBrainPersistenceStore();
        var codec = new OrleansJsonCodec(new OrleansJsonRegistry());
        var brainId = new BrainId("b-syn");
        var target = new NeuronId(brainId, "motor", "m1");
        var synapseId = new SynapseId("s-1");

        var adapted = new WeightedSynapse(synapseId, NeuronTarget.All, NeuronTarget.Of(target), 0.5f, isPlastic: true)
            .Adapt(Outcome.FromValence(0.8f), 1.0f, 0.2f);
        var encoded = codec.EncodeSynapse(adapted);
        await store.UpsertSynapseAsync(brainId, new PersistedSynapseRecord(synapseId, encoded.TypeName, encoded.Utf8Json), ct);

        var record = Assert.Single(await store.LoadSynapsesAsync(brainId, ct));
        Assert.Equal(synapseId, record.Id);
        var loaded = Assert.IsType<WeightedSynapse>(codec.DecodeSynapse(new OrleansTypedPayload(record.TypeName, record.SynapseUtf8)));
        Assert.True(loaded.PersonalDelta > 0f);

        Assert.True(await store.DeleteSynapseAsync(brainId, synapseId, ct));
        Assert.Empty(await store.LoadSynapsesAsync(brainId, ct));
        Assert.False(await store.DeleteSynapseAsync(brainId, synapseId, ct));
    }

    [Fact]
    public async Task StreamCursors_ValidateNonNegativeAndAdvanceMonotonically()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryBrainPersistenceStore();
        const string topicKey = "b1:test.sig";
        const string sub = "sub-1";

        _ = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await store.CommitStreamCursorAsync(topicKey, sub, -1L, ct));

        await store.CommitStreamCursorAsync(topicKey, sub, 5L, ct);
        Assert.Equal(5L, await store.GetStreamCursorAsync(topicKey, sub, ct));

        await store.CommitStreamCursorAsync(topicKey, sub, 3L, ct);
        Assert.Equal(5L, await store.GetStreamCursorAsync(topicKey, sub, ct));

        await store.CommitStreamCursorAsync(topicKey, sub, 8L, ct);
        Assert.Equal(8L, await store.GetStreamCursorAsync(topicKey, sub, ct));
    }
}
