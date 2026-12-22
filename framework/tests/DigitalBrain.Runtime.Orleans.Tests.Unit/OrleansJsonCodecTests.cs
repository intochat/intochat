using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using DigitalBrain.Runtime.Orleans.Neurons;
using DigitalBrain.Runtime.Orleans.Serialization;
using DigitalBrain.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DigitalBrain.Runtime.Orleans.Tests.Unit;

public sealed record UnitProbeSignal(string Text) : Signal;

public sealed record UnitBlockSynapse(string Id, NeuronTarget Source, NeuronTarget Target) : ISynapse
{
    public SynapseEffect Evaluate(in SynapseContext context) => SynapseEffect.Block;
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(UnitProbeSignal))]
[JsonSerializable(typeof(UnitBlockSynapse))]
public sealed partial class UnitTestSignalJsonContext : JsonSerializerContext;

public sealed class OrleansJsonCodecTests
{
    private static OrleansJsonCodec CreateCodec()
    {
        var registry = new DigitalBrainJsonRegistry()
            .RegisterSignal<UnitProbeSignal>("test.unit.probe@1", UnitTestSignalJsonContext.Default)
            .RegisterSynapse<UnitBlockSynapse>("test.unit.block@1", UnitTestSignalJsonContext.Default);
        return new OrleansJsonCodec(registry.CreateJsonSerializerOptions());
    }

    [Fact]
    public void EncodeDecode_RoundTripsPolymorphicSignalEnvelope()
    {
        var codec = CreateCodec();
        var brain = new BrainId("brain-codec");
        var neuron = new NeuronId(brain, "sensor", "s1");
        var envelope = new SignalEnvelope(
            "sig-1",
            "trace-1",
            null,
            DateTimeOffset.UnixEpoch,
            neuron,
            new UnitProbeSignal("hello"));

        var payload = codec.Encode(envelope);
        var roundTripped = codec.Decode<SignalEnvelope>(payload);

        Assert.Equal(envelope.Id, roundTripped.Id);
        Assert.Equal(envelope.TraceId, roundTripped.TraceId);
        Assert.Equal(envelope.Publisher, roundTripped.Publisher);
        var typed = Assert.IsType<UnitProbeSignal>(roundTripped.Payload);
        Assert.Equal("hello", typed.Text);
    }

    [Fact]
    public void EncodeDecode_RoundTripsPolymorphicSynapsesAndNeuronTargetStruct()
    {
        var codec = CreateCodec();
        var brain = new BrainId("brain-codec");
        var target = new NeuronId(brain, "motor", "m1");
        ISynapse[] synapses =
        [
            new Synapse("s-w", NeuronTarget.All, NeuronTarget.Of(target), 0.75f),
            new Synapse("s-p", NeuronTarget.OfType("sensor"), NeuronTarget.OfAddress("motor", "m1"), 0.5f, 0.12f, canLearn: true),
            new UnitBlockSynapse("s-v", NeuronTarget.All, NeuronTarget.Of(target)),
        ];

        var payload = codec.Encode(synapses);
        var decoded = codec.Decode<ISynapse[]>(payload);

        Assert.Equal(3, decoded.Length);
        _ = Assert.IsType<Synapse>(decoded[0]);
        var learning = Assert.IsType<Synapse>(decoded[1]);
        Assert.True(learning.CanLearn);
        Assert.Equal(0.12f, learning.LearnedDelta);
        Assert.Equal(NeuronTarget.OfType("sensor"), learning.Source);
        Assert.Equal(NeuronTarget.OfAddress("motor", "m1"), learning.Target);
        _ = Assert.IsType<UnitBlockSynapse>(decoded[2]);
    }

    [Fact]
    public void OrleansNeuronRegistry_TracksFactoriesAndAdHocInstances()
    {
        using var sp = new ServiceCollection().BuildServiceProvider();
        var registry = new OrleansNeuronRegistry([new NeuronFactoryRegistration("echo", static (_, id) => new ProbeNeuron(id))]);
        var echoId = new NeuronId(new BrainId("b1"), "echo", "e1");
        var adhoc = new ProbeNeuron(new NeuronId(new BrainId("b1"), "adhoc", "a1"));

        Assert.True(registry.HasFactory("echo"));
        Assert.False(registry.HasFactory("adhoc"));
        Assert.True(registry.TryResolve(echoId, sp, out var factoryResolved));
        Assert.Equal(echoId, factoryResolved.Id);

        Assert.False(registry.TryResolve(adhoc.Id, sp, out _));
        registry.Register(adhoc);
        Assert.True(registry.TryResolve(adhoc.Id, sp, out var instanceResolved));
        Assert.Same(adhoc, instanceResolved);
        Assert.Contains(adhoc.Id, registry.GetRegisteredIds());
        Assert.True(registry.Unregister(adhoc.Id));
        Assert.False(registry.TryResolve(adhoc.Id, sp, out _));
    }

    private sealed class ProbeNeuron(NeuronId id) : NeuronBase(id)
    {
        public override async IAsyncEnumerable<Signal> ReactAsync(
            IReadOnlyList<SignalEnvelope> stimuli,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            yield break;
        }
    }
}
