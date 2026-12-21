using System.Text.Json.Serialization;
using DigitalBrain.Decisions;
using DigitalBrain.Information;
using DigitalBrain.Runtime.Orleans.Serialization;
using DigitalBrain.Serialization;
using DigitalBrain.Specifications;
using DigitalBrain.Synapses;
using DigitalBrain.Vectors;
using Xunit;

namespace DigitalBrain.Runtime.Orleans.Tests.Unit;

[SignalContract("test.unit.probe@1")]
public sealed record UnitProbeSignal(string Text) : Signal, ITextSignal
{
    public static SignalTypeId ContractId { get; } = new("test.unit.probe@1");

    public override SignalTypeId TypeId => ContractId;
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
    public void EncodeDecode_RoundTripsPolymorphicSignalEnvelopeWithSpanAndEmbedding()
    {
        var codec = CreateCodec();
        var brain = new BrainId("brain-codec");
        var neuron = new NeuronId(brain, new NeuronType("sensor"), new NeuronKey("s1"));
        var span = new InformationSpan(Cid.Compute("hello world!"u8), 0, 12);
        var meaning = new EmbeddingVector(VectorSpaceId.Canonical384, [0.6f, 0.8f, 0.0f]);
        var envelope = new SignalEnvelope(
            new SignalId("sig-1"),
            new CausalTraceId("trace-1"),
            null,
            DateTimeOffset.UnixEpoch,
            neuron,
            new UnitProbeSignal("hello"),
            span,
            meaning);

        var payload = codec.Encode(envelope);
        var roundTripped = codec.Decode<SignalEnvelope>(payload);

        Assert.Equal(envelope.Id, roundTripped.Id);
        Assert.Equal(envelope.TraceId, roundTripped.TraceId);
        Assert.Equal(envelope.Publisher, roundTripped.Publisher);
        var typed = Assert.IsType<UnitProbeSignal>(roundTripped.Payload);
        Assert.Equal("hello", typed.Text);
        Assert.Equal(span, roundTripped.Information);
        Assert.NotNull(roundTripped.Meaning);
        Assert.Equal(3, roundTripped.Meaning.Dimensions);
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
            new PlasticWeightedSynapse(new SynapseId("s-p"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(target), SignalSpecifications.Any(), new SynapseWeight(0.5f)),
            new VetoSynapse(new SynapseId("s-v"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(target), SignalSpecifications.Any(), "safety-veto", AuthorityRing.Owner),
            new DecisionHeadSynapse(new SynapseId("s-d"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(target), SignalSpecifications.Any(), new CalibratedDecisionHead("h1", VectorSpaceId.Canonical384, 2, ["a", "b"], [0.5f, 0.5f, 0.2f, 0.8f], [0f, 0f])),
        ];

        var payload = codec.Encode(synapses);
        var decoded = codec.Decode<ISynapse[]>(payload);

        Assert.Equal(4, decoded.Length);
        _ = Assert.IsType<WeightedSynapse>(decoded[0]);
        _ = Assert.IsType<PlasticWeightedSynapse>(decoded[1]);
        _ = Assert.IsType<VetoSynapse>(decoded[2]);
        _ = Assert.IsType<DecisionHeadSynapse>(decoded[3]);
    }
}
