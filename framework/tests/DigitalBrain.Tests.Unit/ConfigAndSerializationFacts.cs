using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Configuration;
using DigitalBrain.Serialization;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed record CustomTestSignal(string Text, int Value) : Signal;

[JsonSerializable(typeof(CustomTestSignal))]
public sealed partial class CustomTestSignalJsonContext : JsonSerializerContext;

public sealed class ConfigAndSerializationFacts
{
    [Fact]
    public void DefaultBrainConfigIsValid()
    {
        BrainConfig.Default.EnsureValid();
        Assert.InRange(BrainConfig.Default.DefaultThreshold, 0.01f, 0.99f);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    [InlineData(float.NaN)]
    public void BrainConfigRejectsOutOfRangeThreshold(float threshold)
    {
        var config = BrainConfig.Default with { DefaultThreshold = threshold };
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => config.EnsureValid());
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(1.5f)]
    public void BrainConfigRejectsInvalidLearningRate(float learningRate)
    {
        var config = BrainConfig.Default with { LearningRate = learningRate };
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => config.EnsureValid());
    }

    [Fact]
    public void BrainConfigRejectsInvalidBufferCapacity()
    {
        var config = BrainConfig.Default with { SubscriberBufferCapacity = 0 };
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => config.EnsureValid());
    }

    [Fact]
    public void JsonRegistryRoundTripsCustomSignal()
    {
        var registry = new DigitalBrainJsonRegistry()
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
    public void JsonRegistryRoundTripsPlasticSynapseWithSemanticSelector()
    {
        var embedding = new Embedding("default", [1f, 0f, 0f]);
        ISynapse synapse = new Synapse(
            new SynapseId("syn:1"),
            NeuronSelector.Any,
            NeuronSelector.Near(embedding, 0.8f),
            0.75f,
            plastic: true,
            signalType: SignalTypes.Of<CustomTestSignal>());

        var json = JsonSerializer.Serialize(synapse, DigitalBrainJsonRegistry.DefaultOptions);
        var restored = JsonSerializer.Deserialize<ISynapse>(json, DigitalBrainJsonRegistry.DefaultOptions);

        var plastic = Assert.IsType<Synapse>(restored);
        Assert.Equal(new SynapseId("syn:1"), plastic.Id);
        Assert.Equal(0.75f, plastic.BaseWeight);
        Assert.True(plastic.Plastic);
        Assert.Equal(embedding, plastic.Target.NearMeaning);
    }
}
