using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Configuration;
using DigitalBrain.Serialization;
using DigitalBrain.Specifications;
using DigitalBrain.Synapses;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed record CustomTestSignal(string Text, int Value) : Signal, ITextSignal;

[JsonSerializable(typeof(CustomTestSignal))]
public sealed partial class CustomTestSignalJsonContext : JsonSerializerContext;

public sealed class ConfigAndSerializationFacts
{
    [Fact]
    public void DefaultBrainConfigIsValid()
    {
        BrainConfig.Default.EnsureValid();
        Assert.InRange(BrainConfig.Default.Propagation.DefaultActivationThreshold, 0.01f, 0.99f);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    [InlineData(float.NaN)]
    public void PropagationConfigRejectsOutOfRangeThreshold(float threshold)
    {
        var config = new BrainPropagationConfig(DefaultActivationThreshold: threshold);
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => config.EnsureValid());
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(1.5f)]
    public void PlasticityConfigRejectsInvalidLearningRate(float learningRate)
    {
        var config = new BrainPlasticityConfig(LearningRate: learningRate);
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => config.EnsureValid());
    }

    [Fact]
    public void StreamConfigRejectsSmallBuffer()
    {
        var config = new BrainStreamConfig(SubscriberBufferCapacity: 4);
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => config.EnsureValid());
    }

    [Fact]
    public void PolymorphicRegistryRoundTripsCustomSignalAndSynapse()
    {
        var registry = new DigitalBrainPolymorphicRegistry()
            .RegisterSignal<CustomTestSignal>("test.custom@1", CustomTestSignalJsonContext.Default);
        var options = registry.CreateJsonSerializerOptions();

        Signal original = new CustomTestSignal("hello", 42);
        var json = JsonSerializer.Serialize(original, options);
        var restored = JsonSerializer.Deserialize<Signal>(json, options);

        var typed = Assert.IsType<CustomTestSignal>(restored);
        Assert.Equal("hello", typed.Text);
        Assert.Equal(42, typed.Value);
    }

    [Fact]
    public void PolymorphicRegistryRoundTripsSynapseAndSpecifications()
    {
        ISynapse synapse = new PlasticWeightedSynapse(
            new SynapseId("syn:1"),
            NeuronSpecifications.Any(),
            NeuronSpecifications.ForType(new NeuronType("worker")),
            0.75f,
            SignalSpecifications.TextContains("go"));

        var json = JsonSerializer.Serialize(synapse, DigitalBrainPolymorphicRegistry.DefaultOptions);
        var restored = JsonSerializer.Deserialize<ISynapse>(json, DigitalBrainPolymorphicRegistry.DefaultOptions);

        var plastic = Assert.IsType<PlasticWeightedSynapse>(restored);
        Assert.Equal(new SynapseId("syn:1"), plastic.Id);
        Assert.Equal(0.75f, plastic.Weight.BaseWeight);
    }
}
