using System.Runtime.InteropServices;
using System.Security.Cryptography;
using DigitalBrain.Engine;
using DigitalBrain.Engine.Serialization;
using DigitalBrain.Engine.Synapses;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed class ConfigAndSerializationFacts
{
    private sealed record ProbeSignal(string Value) : Signal;

    private sealed record ArrayProbeSignal(float[] Values) : Signal, ICanonicalSignal
    {
        public void WriteCanonical(IncrementalHash hasher)
            => hasher.AppendData(MemoryMarshal.AsBytes(Values.AsSpan()));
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
    public void BrainOptionsIsImmutableWhenSettingNeuronThreshold()
    {
        var id = new NeuronId(new BrainId("opt-brain"), "sensor", "alpha");
        var opt1 = new BrainOptions();
        var opt2 = opt1.WithNeuronThreshold(id, 0.7f);

        Assert.Empty(opt1.NeuronThresholds);
        Assert.Equal(opt1.DefaultThreshold, opt1.GetThreshold(id));
        Assert.Equal(0.7f, opt2.GetThreshold(id));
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
    public void CauseHasherFromSignalIsDeterministicAndSupportsICanonicalSignal()
    {
        var c1 = CauseHasher.FromSignal(new ProbeSignal("alpha"));
        var c2 = CauseHasher.FromSignal(new ProbeSignal("alpha"));
        var c3 = CauseHasher.FromSignal(new ProbeSignal("beta"));

        Assert.Equal(c1, c2);
        Assert.NotEqual(c1, c3);

        var a1 = CauseHasher.FromSignal(new ArrayProbeSignal([1f, 2f, 3f]));
        var a2 = CauseHasher.FromSignal(new ArrayProbeSignal([1f, 2f, 3f]));
        var a3 = CauseHasher.FromSignal(new ArrayProbeSignal([4f, 5f, 6f]));

        Assert.Equal(a1, a2);
        Assert.NotEqual(a1, a3);
    }
}
