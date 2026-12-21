using System.Text.Json.Serialization;
using DigitalBrain.Runtime.Orleans.Serialization;
using DigitalBrain.Serialization;
using Xunit;

namespace DigitalBrain.Runtime.Orleans.Tests.Unit;

public sealed record UnitProbeSignal(string Text) : Signal;

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(UnitProbeSignal))]
public sealed partial class UnitTestSignalJsonContext : JsonSerializerContext;

public sealed class OrleansJsonCodecTests
{
    private static OrleansJsonCodec CreateCodec()
    {
        var registry = new DigitalBrainJsonRegistry()
            .RegisterSignal<UnitProbeSignal>("test.unit.probe@1", UnitTestSignalJsonContext.Default);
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
    public void EncodeDecode_RoundTripsPolymorphicSynapses()
    {
        var codec = CreateCodec();
        var brain = new BrainId("brain-codec");
        var target = new NeuronId(brain, "motor", "m1");
        ISynapse[] synapses =
        [
            new Synapse(new SynapseId("s-w"), NeuronSelector.Any, NeuronSelector.For(target), 0.75f),
            new Synapse(new SynapseId("s-p"), NeuronSelector.Any, NeuronSelector.For(target), 0.5f, 0.12f, plastic: true),
            new VetoSynapse(new SynapseId("s-v"), NeuronSelector.Any, NeuronSelector.For(target)),
        ];

        var payload = codec.Encode(synapses);
        var decoded = codec.Decode<ISynapse[]>(payload);

        Assert.Equal(3, decoded.Length);
        _ = Assert.IsType<Synapse>(decoded[0]);
        var plastic = Assert.IsType<Synapse>(decoded[1]);
        Assert.True(plastic.Plastic);
        Assert.Equal(0.12f, plastic.LearnedDelta);
        _ = Assert.IsType<VetoSynapse>(decoded[2]);
    }
}
