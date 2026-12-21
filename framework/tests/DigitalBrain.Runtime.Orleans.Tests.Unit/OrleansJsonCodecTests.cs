using System.Text.Json.Serialization;
using DigitalBrain.Runtime.Orleans.Serialization;
using DigitalBrain.Serialization;
using DigitalBrain.Specifications;
using DigitalBrain.Synapses;
using Xunit;

namespace DigitalBrain.Runtime.Orleans.Tests.Unit;

[SignalContract("test.unit.probe@1")]
public sealed record UnitProbeSignal(string Text) : Signal, ITextSignal
{
    public static SignalTypeId ContractId { get; } = new("test.unit.probe@1");
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(UnitProbeSignal))]
public sealed partial class UnitTestSignalJsonContext : JsonSerializerContext;

public sealed class OrleansJsonCodecTests
{
    private static OrleansJsonCodec CreateCodec()
    {
        var registry = new DigitalBrainPolymorphicRegistry()
            .RegisterSignal<UnitProbeSignal>(UnitProbeSignal.ContractId.Value, UnitTestSignalJsonContext.Default);
        return new OrleansJsonCodec(registry.CreateJsonSerializerOptions());
    }

    [Fact]
    public void EncodeDecode_RoundTripsPolymorphicSignalEnvelope()
    {
        var codec = CreateCodec();
        var brain = new BrainId("brain-codec");
        var neuron = new NeuronId(brain, new NeuronType("sensor"), new NeuronKey("s1"));
        var envelope = new SignalEnvelope(
            new SignalId("sig-1"),
            new CausalTraceId("trace-1"),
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
        var target = new NeuronId(brain, new NeuronType("motor"), new NeuronKey("m1"));
        ISynapse[] synapses =
        [
            new WeightedSynapse(new SynapseId("s-w"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(target), SignalSpecifications.Any(), new SynapseWeight(0.75f)),
            new PlasticWeightedSynapse(new SynapseId("s-p"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(target), SignalSpecifications.Any(), new SynapseWeight(0.5f, 0.12f)),
            new VetoSynapse(new SynapseId("s-v"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(target), SignalSpecifications.Any(), "safety-veto"),
        ];

        var payload = codec.Encode(synapses);
        var decoded = codec.Decode<ISynapse[]>(payload);

        Assert.Equal(3, decoded.Length);
        _ = Assert.IsType<WeightedSynapse>(decoded[0]);
        var plastic = Assert.IsType<PlasticWeightedSynapse>(decoded[1]);
        Assert.Equal(0.12f, plastic.Weight.LearnedDelta);
        _ = Assert.IsType<VetoSynapse>(decoded[2]);
    }
}
