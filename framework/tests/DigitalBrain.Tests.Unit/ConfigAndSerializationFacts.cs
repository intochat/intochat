using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Serialization;
using DigitalBrain.Streams;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed record CustomTestSignal(string Text, int Value) : Signal;

[JsonSerializable(typeof(CustomTestSignal))]
public sealed partial class CustomTestSignalJsonContext : JsonSerializerContext;

public sealed class ConfigAndSerializationFacts
{
    [Fact]
    public void DefaultBrainOptionsIsValid()
    {
        _ = BrainOptions.Default.Validate();
        Assert.InRange(BrainOptions.Default.DefaultThreshold, 0.01f, 0.99f);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    [InlineData(float.NaN)]
    public void BrainOptionsRejectsOutOfRangeThreshold(float threshold)
    {
        var options = BrainOptions.Default with { DefaultThreshold = threshold };
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(1.5f)]
    public void LearningOptionsRejectsInvalidRate(float rate)
    {
        var options = BrainOptions.Default with { Learning = new LearningOptions { Rate = rate } };
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }

    [Fact]
    public void InMemorySignalStreamOptionsRejectsInvalidBufferCapacity()
    {
        var options = InMemorySignalStreamOptions.Default with { SubscriberBufferCapacity = 0 };
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }

    [Fact]
    public void NeuronTargetRejectsInvalidStates()
    {
        _ = Assert.Throws<ArgumentException>(() => NeuronTarget.OfAddress("bad/type", "k1"));
        _ = Assert.Throws<ArgumentException>(() => NeuronTarget.OfAddress("worker", "/bad"));
        _ = Assert.Throws<ArgumentException>(() => NeuronTarget.OfType(" "));
        _ = Assert.Throws<ArgumentNullException>(() => NeuronTarget.SimilarTo(null!, 0.5f));
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => NeuronTarget.SimilarTo(new Embedding("default", [1f, 0f]), float.NaN));
    }

    [Fact]
    public void JsonRegistryRoundTripsAllNeuronTargets()
    {
        var embedding = new Embedding("default", [1f, 0f, 0f]);
        NeuronTarget[] targets =
        [
            NeuronTarget.All,
            NeuronTarget.OfAddress("worker", "n1"),
            NeuronTarget.OfType("worker"),
            NeuronTarget.SimilarTo(embedding, 0.8f),
        ];

        foreach (var target in targets)
        {
            var json = JsonSerializer.Serialize(target, DigitalBrainJsonRegistry.DefaultOptions);
            var restored = JsonSerializer.Deserialize<NeuronTarget>(json, DigitalBrainJsonRegistry.DefaultOptions);
            Assert.Equal(target, restored);
        }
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
    public void JsonRegistryRoundTripsLearningSynapseWithNearTarget()
    {
        var embedding = new Embedding("default", [1f, 0f, 0f]);
        ISynapse synapse = new Synapse(
            new SynapseId("syn:1"),
            NeuronTarget.All,
            NeuronTarget.SimilarTo(embedding, 0.8f),
            0.75f,
            canLearn: true,
            signalType: SignalTypes.Of<PingSignal>());

        var json = JsonSerializer.Serialize(synapse, DigitalBrainJsonRegistry.DefaultOptions);
        var restored = JsonSerializer.Deserialize<ISynapse>(json, DigitalBrainJsonRegistry.DefaultOptions);

        var learning = Assert.IsType<Synapse>(restored);
        Assert.Equal(new SynapseId("syn:1"), learning.Id);
        Assert.Equal(0.75f, learning.BaseWeight);
        Assert.True(learning.CanLearn);
        var near = Assert.IsType<NeuronTarget.Near>(learning.Target);
        Assert.Equal(embedding, near.Meaning);
    }
}
