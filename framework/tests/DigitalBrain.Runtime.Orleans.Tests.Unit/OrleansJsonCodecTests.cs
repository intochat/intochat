using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using DigitalBrain.Engine.Synapses;
using DigitalBrain.Runtime.Orleans.Neurons;
using DigitalBrain.Runtime.Orleans.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DigitalBrain.Runtime.Orleans.Tests.Unit;

public sealed record UnitProbeSignal(string Text) : Signal;

public sealed record UnitBlockSynapse(SynapseId Id, NeuronTarget Source, NeuronTarget Target) : IResonanceSynapse
{
    public ResonanceSynapseEffect Evaluate(in ResonanceSynapseContext context) => ResonanceSynapseEffect.Block;
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(UnitProbeSignal))]
[JsonSerializable(typeof(UnitBlockSynapse))]
public sealed partial class UnitTestSignalJsonContext : JsonSerializerContext;

public sealed class OrleansJsonCodecTests
{
    private static OrleansJsonCodec CreateCodec()
    {
        var registry = new OrleansJsonRegistry()
            .AddResolver(UnitTestSignalJsonContext.Default)
            .RegisterSignal<UnitProbeSignal>()
            .RegisterSynapse<UnitBlockSynapse>();
        return new OrleansJsonCodec(registry);
    }

    [Fact]
    public void EncodeDecode_RoundTripsPolymorphicSignal()
    {
        var codec = CreateCodec();
        var signal = new UnitProbeSignal("hello");

        var payload = codec.EncodeSignal(signal);
        var decoded = codec.DecodeSignal(payload);

        var typed = Assert.IsType<UnitProbeSignal>(decoded);
        Assert.Equal("hello", typed.Text);
        Assert.Equal("hello", codec.DecodeSignal<UnitProbeSignal>(payload.Utf8Json).Text);
    }

    [Fact]
    public void EncodeDecode_RoundTripsPolymorphicSynapsesAndNeuronTargetStruct()
    {
        var codec = CreateCodec();
        var brain = new BrainId("brain-codec");
        var target = new NeuronId(brain, "motor", "m1");
        ISynapse[] synapses =
        [
            new WeightedSynapse(new SynapseId("s-w"), NeuronTarget.All, NeuronTarget.Of(target), 0.75f),
            new WeightedSynapse(new SynapseId("s-p"), NeuronTarget.OfType("sensor"), NeuronTarget.OfAddress("motor", "m1"), 0.5f, 0.12f, isPlastic: true),
            new UnitBlockSynapse(new SynapseId("s-v"), NeuronTarget.All, NeuronTarget.Of(target)),
        ];

        var decoded = synapses.Select(s => codec.DecodeSynapse(codec.EncodeSynapse(s))).ToArray();

        Assert.Equal(3, decoded.Length);
        _ = Assert.IsType<WeightedSynapse>(decoded[0]);
        var learning = Assert.IsType<WeightedSynapse>(decoded[1]);
        Assert.True(learning.IsPlastic);
        Assert.Equal(0.12f, learning.PersonalDelta);
        Assert.Equal(NeuronTarget.OfType("sensor"), learning.Source);
        Assert.Equal(NeuronTarget.OfAddress("motor", "m1"), learning.Target);
        _ = Assert.IsType<UnitBlockSynapse>(decoded[2]);
    }

    [Fact]
    public void OrleansNeuronRegistry_TracksFactoriesAndAdHocInstances()
    {
        using var sp = new ServiceCollection().BuildServiceProvider();
        var registry = new OrleansNeuronRegistry([new NeuronFactoryRegistration("echo", static (_, id) => new ProbeNeuron(id))]);
        var echoId = new NeuronId(new BrainId("b1"), "echo", "e1");
        var adhoc = new ProbeNeuron(new NeuronId(new BrainId("b1"), "adhoc", "a1"));

        Assert.True(registry.HasFactory("echo"));
        Assert.False(registry.HasFactory("adhoc"));
        Assert.True(registry.TryResolve(echoId, sp, out var factoryResolved));
        Assert.Equal(echoId, factoryResolved.Id);

        Assert.False(registry.TryResolve(adhoc.Id, sp, out _));
        registry.Register(adhoc);
        Assert.True(registry.TryResolve(adhoc.Id, sp, out var instanceResolved));
        Assert.Same(adhoc, instanceResolved);
        Assert.Contains(adhoc.Id, registry.GetRegisteredIds());
        Assert.True(registry.Unregister(adhoc.Id));
        Assert.False(registry.TryResolve(adhoc.Id, sp, out _));
    }

    private sealed class ProbeNeuron(NeuronId id) : NeuronBase(id)
    {
        public override async IAsyncEnumerable<Signal> ProcessAsync(
            ReadOnlyMemory<Signal> signals,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            yield break;
        }
    }
}
