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
        _ = Assert.Throws<ArgumentException>(() => new NeuronTarget(null, "k1"));
        _ = Assert.Throws<ArgumentException>(() => NeuronTarget.OfAddress("bad/type", "k1"));
        _ = Assert.Throws<ArgumentException>(() => NeuronTarget.OfAddress("worker", "/bad"));
        _ = Assert.Throws<ArgumentException>(() => NeuronTarget.OfType(" "));
        _ = Assert.Throws<ArgumentException>(() => NeuronTarget.Of(default));
    }

    [Fact]
    public void NeuronTargetDefaultAndConstructorsMatchExpectedValues()
    {
        var byType = new NeuronTarget("worker", null);
        var exact = new NeuronTarget("worker", "n1");
        var matching = new NeuronId(new BrainId("b1"), "worker", "n1");
        var otherKey = new NeuronId(new BrainId("b1"), "worker", "n2");

        Assert.Equal(NeuronTarget.All, default);
        Assert.Null(NeuronTarget.All.Type);
        Assert.Null(NeuronTarget.All.Key);
        Assert.Equal(NeuronTarget.OfType("worker"), byType);
        Assert.Equal(NeuronTarget.OfAddress("worker", "n1"), exact);
        Assert.True(NeuronTarget.All.Matches(matching));
        Assert.True(byType.Matches(otherKey));
        Assert.False(exact.Matches(otherKey));
    }

    [Fact]
    public void JsonRegistryRoundTripsAllNeuronTargets()
    {
        NeuronTarget[] targets =
        [
            NeuronTarget.All,
            NeuronTarget.OfAddress("worker", "n1"),
            NeuronTarget.OfType("worker"),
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
    public void JsonRegistryRoundTripsLearningSynapse()
    {
        ISynapse synapse = new Synapse(
            "syn:1",
            NeuronTarget.All,
            NeuronTarget.OfType("worker"),
            0.75f,
            canLearn: true,
            signalType: SignalTypes.Of<PingSignal>());

        var json = JsonSerializer.Serialize(synapse, DigitalBrainJsonRegistry.DefaultOptions);
        var restored = JsonSerializer.Deserialize<ISynapse>(json, DigitalBrainJsonRegistry.DefaultOptions);

        var learning = Assert.IsType<Synapse>(restored);
        Assert.Equal("syn:1", learning.Id);
        Assert.Equal(0.75f, learning.BaseWeight);
        Assert.True(learning.CanLearn);
        Assert.Equal(NeuronTarget.OfType("worker"), learning.Target);
    }

    [Fact]
    public void TwoJsonRegistriesDoNotPolluteSignalTypesOrEachOther()
    {
        var before = SignalTypes.Of<CustomTestSignal>();
        var first = new DigitalBrainJsonRegistry()
            .RegisterSignal<CustomTestSignal>("test.custom@1", CustomTestSignalJsonContext.Default);
        var second = new DigitalBrainJsonRegistry();

        Assert.Equal(before, SignalTypes.Of<CustomTestSignal>());
        Assert.Equal(before, SignalTypes.Of(new CustomTestSignal("a", 1)));
        _ = Assert.Throws<InvalidOperationException>(() =>
            JsonSerializer.Serialize<Signal>(new CustomTestSignal("a", 1), second.CreateJsonSerializerOptions()));

        var json = JsonSerializer.Serialize<Signal>(new CustomTestSignal("b", 2), first.CreateJsonSerializerOptions());
        var roundTripped = JsonSerializer.Deserialize<Signal>(json, first.CreateJsonSerializerOptions());
        Assert.Equal(new CustomTestSignal("b", 2), roundTripped);
    }

    [Fact]
    public void RegisterDerivedTypeIsIdempotentAndDeduplicatesResolvers()
    {
        var registry = new DigitalBrainJsonRegistry()
            .RegisterSignal<CustomTestSignal>("test.custom@1", CustomTestSignalJsonContext.Default)
            .AddTypeInfoResolver(CustomTestSignalJsonContext.Default)
            .RegisterSignal<CustomTestSignal>("test.custom@2", CustomTestSignalJsonContext.Default);
        var options = registry.CreateJsonSerializerOptions();

        var json = JsonSerializer.Serialize<Signal>(new CustomTestSignal("idempotent", 7), options);
        var restored = JsonSerializer.Deserialize<Signal>(json, options);

        Assert.Contains("test.custom@2", json, StringComparison.Ordinal);
        Assert.Equal(new CustomTestSignal("idempotent", 7), restored);
    }
}
