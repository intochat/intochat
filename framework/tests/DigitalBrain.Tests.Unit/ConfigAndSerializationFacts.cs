using System.Text.Json.Serialization;
using DigitalBrain.Engine;
using DigitalBrain.Engine.Serialization;
using DigitalBrain.Engine.Synapses;
using DigitalBrain.Engine.Thinking;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed record ArrayProbeSignal(float[] Values) : Signal;

[JsonSerializable(typeof(ArrayProbeSignal))]
internal sealed partial class TestSignalJsonContext : JsonSerializerContext;

public sealed class ConfigAndSerializationFacts
{
    private sealed record ProbeSignal(string Value) : Signal;

    private sealed record VectorProbeSignal(float[] Embedding) : Signal, IVectorSignal
    {
        public ReadOnlyMemory<float> Vector384 => Embedding;
    }

    [Fact]
    public void BrainOptionsValidatesBoundsAndAcceptsDefaults()
    {
        var defaults = new BrainOptions();
        defaults.Validate();

        _ = Assert.Throws<ArgumentOutOfRangeException>(() => new BrainOptions { MaxHops = 0 }.Validate());
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => new BrainOptions { MaxFrontier = 0 }.Validate());
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => new BrainOptions { DefaultThreshold = -0.1f }.Validate());
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => new BrainOptions { Learning = new LearningOptions { Rate = 0f } }.Validate());
    }

    [Fact]
    public void EngineJsonCodecRoundTripsWeightedSynapse()
    {
        var codec = new EngineJsonCodec();
        var brain = new BrainId("ser-brain");
        var src = new NeuronId(brain, "sensor", "a");
        var dst = new NeuronId(brain, "motor", "b");

        var weighted = WeightedSynapse.For<ProbeSignal>(
            new SynapseId("w:1"),
            src,
            dst,
            baseWeight: 0.7f,
            personalDelta: 0.15f,
            isPlastic: true,
            knowledge: new KnowledgeId("k:test"));

        var wBack = codec.Deserialize<WeightedSynapse>(codec.Serialize(weighted));
        Assert.Equal(weighted, wBack);
    }

    [Fact]
    public void EngineJsonCodecRoundTripsVennSynapse()
    {
        var codec = new EngineJsonCodec();
        var dst = new NeuronId(new BrainId("ser-brain"), "motor", "b");
        var vec = new float[VennSynapse.Dimensions];
        vec[0] = 1f;
        var cases = Enumerable.Range(0, 12)
            .Select(_ => new VennTrainingCase(dst, vec, 1f))
            .ToArray();
        var venn = VennVdmBrainEngine.CompileHead(
            new SynapseId("v:1"),
            NeuronTarget.All,
            VennHeadKind.CosineAbstention,
            cases,
            abstentionThreshold: 0.5f);

        var vBack = codec.Deserialize<VennSynapse>(codec.Serialize(venn));
        Assert.NotNull(vBack);
        Assert.Equal(venn.Id, vBack.Id);
        Assert.Equal(venn.WeightsSha256, vBack.WeightsSha256);
    }

    [Fact]
    public void CauseHasherFromSignalIsDeterministicForEqualSignals()
    {
        var c1 = CauseHasher.FromSignal(new ProbeSignal("alpha"));
        var c2 = CauseHasher.FromSignal(new ProbeSignal("alpha"));
        var c3 = CauseHasher.FromSignal(new ProbeSignal("beta"));

        Assert.Equal(c1, c2);
        Assert.NotEqual(c1, c3);
    }

    [Fact]
    public void CauseHasherDistinguishesDifferentFloatArrayContents()
    {
        var vecA = new float[VennSynapse.Dimensions];
        var vecB = new float[VennSynapse.Dimensions];
        vecA[0] = 1f;
        vecB[1] = 1f;

        var v1 = CauseHasher.FromSignal(new VectorProbeSignal(vecA));
        var v2 = CauseHasher.FromSignal(new VectorProbeSignal(vecB));
        Assert.NotEqual(v1, v2);

        var codec = new EngineJsonCodec(TestSignalJsonContext.Default);
        var a1 = CauseHasher.FromSignal(new ArrayProbeSignal([1f, 2f, 3f]), codec);
        var a2 = CauseHasher.FromSignal(new ArrayProbeSignal([4f, 5f, 6f]), codec);
        Assert.NotEqual(a1, a2);
    }
}
