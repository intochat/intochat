using DigitalBrain.Engine;
using DigitalBrain.Engine.Serialization;
using DigitalBrain.Engine.Synapses;
using DigitalBrain.Engine.Thinking;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed class ConfigAndSerializationFacts
{
    private sealed record ProbeSignal(string Value) : Signal;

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

        var weighted = new WeightedSynapse(
            new SynapseId("w:1"),
            NeuronTarget.Of(src),
            NeuronTarget.Of(dst),
            baseWeight: 0.7f,
            personalDelta: 0.15f,
            isPlastic: true,
            signalType: SignalTypes.Of<ProbeSignal>(),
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
            .Select(_ => new VennTrainingCase(NeuronTarget.Of(dst), vec, 1f))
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
    public void CauseIdFromSignalIsDeterministicForEqualSignals()
    {
        var c1 = CauseId.FromSignal(new ProbeSignal("alpha"));
        var c2 = CauseId.FromSignal(new ProbeSignal("alpha"));
        var c3 = CauseId.FromSignal(new ProbeSignal("beta"));

        Assert.Equal(c1, c2);
        Assert.NotEqual(c1, c3);
    }
}
