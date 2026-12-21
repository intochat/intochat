using System.Runtime.CompilerServices;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Streams;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration;

public sealed class OrleansBrainClusterTests(OrleansClusterFixture fixture) : IClassFixture<OrleansClusterFixture>
{
    private OrleansBrainFactory Factory => fixture.SiloServices.GetRequiredService<OrleansBrainFactory>();

    private ISignalStream SignalStream => fixture.SiloServices.GetRequiredService<ISignalStream>();

    [Fact]
    public async Task AskAsync_MultiHopPropagation_RunsThroughNeuronActivationGrains()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = new BrainId($"brain-hop-{Guid.NewGuid():N}");
        await using var brain = Factory.CreateBrain(brainId);
        var sensorId = new NeuronId(brainId, "sensor", "s1");
        var motorId = new NeuronId(brainId, "motor", "m1");

        await brain.MountAsync(new RelayNeuron(sensorId, static s => new IntegrationMidSignal($"{((IntegrationAskSignal)s.Payload).Text}->mid")), ct);
        await brain.MountAsync(new RelayNeuron(motorId, static s => new IntegrationReplySignal($"{((IntegrationMidSignal)s.Payload).Text}->reply")), ct);
        await brain.ConnectAsync(new Synapse(new SynapseId("ext-sensor"), NeuronTarget.All, NeuronTarget.Of(sensorId), 0.9f, signalType: SignalTypes.Of<IntegrationAskSignal>()), ct);
        await brain.ConnectAsync(new Synapse(new SynapseId("sensor-motor"), NeuronTarget.Of(sensorId), NeuronTarget.Of(motorId), 0.9f, signalType: SignalTypes.Of<IntegrationMidSignal>()), ct);

        var reply = await brain.AskAsync<IntegrationReplySignal>(new IntegrationAskSignal("ping"), ct: ct);
        Assert.Equal("ping->mid->reply", reply.Text);
    }

    [Fact]
    public async Task VetoSynapse_BlocksTargetNeuron()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = new BrainId($"brain-veto-{Guid.NewGuid():N}");
        await using var brain = Factory.CreateBrain(brainId);
        var importedId = new NeuronId(brainId, "imported", "m1");
        var fired = false;

        await brain.MountAsync(new ImportedNeuron(importedId, () => fired = true), ct);
        await brain.ConnectAsync(new Synapse(new SynapseId("ext-imp"), NeuronTarget.All, NeuronTarget.Of(importedId), 0.9f, signalType: SignalTypes.Of<IntegrationAskSignal>()), ct);
        await brain.ConnectAsync(new VetoSynapse(new SynapseId("owner-veto"), NeuronTarget.All, NeuronTarget.Of(importedId), SignalTypes.Of<IntegrationAskSignal>()), ct);

        await foreach (var _ in brain.StimulateAsync(new IntegrationAskSignal("blocked"), ct: ct)) { }

        Assert.False(fired);
    }

    [Fact]
    public async Task OnStream_StreamsDurableSignalsAndResumesFromCommittedCursor()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = new BrainId($"brain-stream-{Guid.NewGuid():N}");
        await using var brain = Factory.CreateBrain(brainId);
        const string sub = "durable-sub-1";

        await brain.PublishAsync(new IntegrationNoteSignal("first"), ct);
        await brain.PublishAsync(new IntegrationNoteSignal("second"), ct);

        var firstBatch = await ReadCountAsync(brain.On<IntegrationNoteSignal>(subscriptionId: sub, ct: ct), 2, ct);
        Assert.Equal(["first", "second"], [.. firstBatch.Select(static e => e.Signal.Text)]);
        await SignalStream.CommitCursorAsync(new SignalStreamTopic(brainId, SignalTypes.Of<IntegrationNoteSignal>()), sub, firstBatch[1].Cursor, ct);

        await brain.PublishAsync(new IntegrationNoteSignal("third"), ct);
        var resumed = await ReadCountAsync(brain.On<IntegrationNoteSignal>(subscriptionId: sub, ct: ct), 1, ct);
        Assert.Equal("third", resumed[0].Signal.Text);
        Assert.True(resumed[0].Cursor > firstBatch[1].Cursor);
    }

    [Fact]
    public async Task OpenBrainAsync_HydratesPersistedSynapsesAndLearnedDeltasAcrossInstances()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = new BrainId($"brain-persist-{Guid.NewGuid():N}");
        var motorId = new NeuronId(brainId, "motor", "m1");
        var synapseId = new SynapseId("plastic-1");
        float expectedDelta;

        await using (var brain1 = Factory.CreateBrain(brainId))
        {
            await brain1.MountAsync(new RelayNeuron(motorId, static _ => new IntegrationReplySignal("ok")), ct);
            await brain1.ConnectAsync(new Synapse(synapseId, NeuronTarget.All, NeuronTarget.Of(motorId), 0.5f, canLearn: true, signalType: SignalTypes.Of<IntegrationAskSignal>()), ct);

            const string traceId = "trace-plastic-1";
            await foreach (var _ in brain1.StimulateAsync(new IntegrationAskSignal("go"), new StimulusOptions(TraceId: traceId), ct)) { }

            await brain1.LearnAsync(traceId, 0.8f, ct);
            var learned = Assert.IsType<Synapse>(Assert.Single(brain1.GetSynapses(), s => s.Id == synapseId));
            Assert.True(learned.LearnedDelta > 0f);
            expectedDelta = learned.LearnedDelta;
        }

        await using var brain2 = await Factory.OpenBrainAsync(brainId, ct: ct);
        var reloaded = Assert.IsType<Synapse>(Assert.Single(brain2.GetSynapses(), s => s.Id == synapseId));
        Assert.Equal(expectedDelta, reloaded.LearnedDelta);
    }

    [Fact]
    public async Task DisposingOneBrain_DoesNotUnmountNeuronsInAnotherBrain()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainIdA = new BrainId($"brain-iso-a-{Guid.NewGuid():N}");
        var brainIdB = new BrainId($"brain-iso-b-{Guid.NewGuid():N}");
        var brainA = Factory.CreateBrain(brainIdA);
        await using var brainB = Factory.CreateBrain(brainIdB);

        var neuronB = new NeuronId(brainIdB, "motor", "b1");
        await brainB.MountAsync(new RelayNeuron(neuronB, static s => new IntegrationReplySignal($"b:{((IntegrationAskSignal)s.Payload).Text}")), ct);
        await brainB.ConnectAsync(new Synapse(new SynapseId("s-b"), NeuronTarget.All, NeuronTarget.Of(neuronB), 0.9f, signalType: SignalTypes.Of<IntegrationAskSignal>()), ct);

        await brainA.DisposeAsync();

        var reply = await brainB.AskAsync<IntegrationReplySignal>(new IntegrationAskSignal("alive"), ct: ct);
        Assert.Equal("b:alive", reply.Text);
    }

    [Fact]
    public async Task FactoryNeuron_ConstructsInstanceAtMostOncePerGrainActivation()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = new BrainId($"brain-factory-once-{Guid.NewGuid():N}");
        await using var brain = Factory.CreateBrain(brainId);
        var neuronId = new NeuronId(brainId, "counted", "c1");
        var counter = fixture.SiloServices.GetRequiredService<FactoryConstructionCounter>();

        var grain = fixture.SiloServices.GetRequiredService<IGrainFactory>().GetGrain<Neurons.INeuronActivationGrain>(neuronId.ToString());
        var codec = fixture.SiloServices.GetRequiredService<Serialization.OrleansJsonCodec>();
        var env = new SignalEnvelope("e1", "t1", null, DateTimeOffset.UtcNow, null, new IntegrationAskSignal("hi"));
        _ = await grain.ReactAsync(codec.Encode(new[] { env }));

        Assert.Equal(1, counter.GetCount(neuronId));
        _ = ct;
    }

    [Fact]
    public void SiloServices_RegistersBrainOptionsViaIOptions()
    {
        var options = fixture.SiloServices.GetRequiredService<IOptions<BrainOptions>>().Value;
        _ = options.Validate();
        Assert.Equal(0.25f, options.DefaultThreshold);
    }

    private static async Task<List<BrainEvent<TSignal>>> ReadCountAsync<TSignal>(
        IAsyncEnumerable<BrainEvent<TSignal>> stream,
        int count,
        CancellationToken ct) where TSignal : Signal
    {
        var list = new List<BrainEvent<TSignal>>(count);
        await foreach (var item in stream.WithCancellation(ct))
        {
            list.Add(item);
            if (list.Count >= count) { break; }
        }

        return list;
    }

    private sealed class RelayNeuron(NeuronId id, Func<SignalEnvelope, Signal> map) : NeuronBase(id)
    {
        public override async IAsyncEnumerable<Signal> ReactAsync(
            IReadOnlyList<SignalEnvelope> stimuli,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            foreach (var stimulus in stimuli)
            {
                yield return map(stimulus);
            }
        }
    }

    private sealed class ImportedNeuron(NeuronId id, Action onFire) : INeuron
    {
        public NeuronId Id { get; } = id;

        public async IAsyncEnumerable<Signal> ReactAsync(
            IReadOnlyList<SignalEnvelope> stimuli,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            onFire();
            yield return new IntegrationReplySignal("should-not-fire");
        }
    }
}
