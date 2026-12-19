using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using OS = DigitalBrain.Testing.TestOS;

namespace DigitalBrain.Testing.Tests.Unit.Hosting;

[Signal("test.number")]
public sealed record Number(int Value) : Signal;

[Signal("test.other")]
public sealed record Other : Signal;

public interface INumberSource
{
    Task Emit(int value);
    Task EmitOther();
}

public interface INumberSink
{
    Task Subscribe(NeuronId source);
}

[Neuron("rx.source")]
public sealed class NumberSource : Neuron<Tally>, INumberSource
{
    public Task Emit(int value) => Save(State with { Total = value }, new Number(value));
    public Task EmitOther() => Save(State, new Other());
}

[Neuron("rx.closed")]
public sealed class ClosedSource : Neuron<Tally>, INumberSource
{
    public Task Emit(int value) => Save(State with { Total = value }, new Number(value));
    public Task EmitOther() => Save(State, new Other());

    protected override Task AdmitSynapse(NeuronId subscriber, IReadOnlyList<Type> signals)
        => throw new UnauthorizedAccessException($"{subscriber} is not admitted.");
}

public abstract class SinkBase(Probe probe) : Neuron, INumberSink
{
    public Task Subscribe(NeuronId source) => Context.Wires.Ensure<Number>(source);

    [On]
    public Task On(Number number) { probe.Write($"n:{number.Value}"); return Task.CompletedTask; }

    [On]
    public Task On(Other other) { probe.Write("other"); return Task.CompletedTask; }

    [On]
    public Task On(Gap gap) { probe.Write($"gap:{gap.Source.Key}:{gap.From}-{gap.To}"); return Task.CompletedTask; }
}

[Neuron("rx.sink")]
public sealed class NumberSink(Probe probe) : SinkBase(probe);

[Neuron("rx.stateless")]
[StatelessNeuron]
public sealed class StatelessSink(Probe probe) : SinkBase(probe);

public sealed class ReactionDeliveryFacts
{
    internal static readonly BrainId Brain = new("ada");
    internal static readonly NeuronId Source = new(Brain, "rx.source", "s");
    internal static readonly NeuronId Sink = new(Brain, "rx.sink", "k");
    private readonly Probe _probe = new();

    private OS Start(Action<TestOSOptions>? configure = null)
        => OS.Local(options => { options.Services = _probe; configure?.Invoke(options); }).Register(typeof(NumberSink).Assembly);

    private static async Task Emit(OS os, params int[] values)
    {
        foreach (var value in values) { await os.Get<INumberSource>(Source).Emit(value); }
        await os.Idle();
    }

    [Fact]
    public async Task Every_signal_the_source_saves_reaches_the_reaction_once_in_sequence_order()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        await os.Get<INumberSink>(Sink).Subscribe(Source);

        await Emit(os, 1, 2, 3);

        Assert.Equal(["n:1", "n:2", "n:3"], _probe.Log);
        Assert.Equal(3, os.Cursor(Sink, Source));
        Assert.Equal([new Wire(Source, typeof(Number), Sink)], os.SynapsesOf(Sink));
        Assert.Empty(os.Failures);
    }

    [Fact]
    public async Task Signals_of_other_types_and_sources_without_a_synapse_are_not_delivered()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        await os.Get<INumberSink>(Sink).Subscribe(Source);

        await os.Get<INumberSource>(Source).EmitOther();
        await os.Get<INumberSource>(new NeuronId(Brain, "rx.source", "elsewhere")).Emit(7);
        await Emit(os, 1);

        Assert.Equal(["n:1"], _probe.Log);
        Assert.Equal(2, os.Cursor(Sink, Source));
    }

    [Fact]
    public async Task Duplicate_references_reach_the_reaction_once()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start(options => options.DuplicateDelivery = true);
        await os.Get<INumberSink>(Sink).Subscribe(Source);

        await Emit(os, 1, 2, 3);

        Assert.Equal(["n:1", "n:2", "n:3"], _probe.Log);
        Assert.True(os.DuplicatesDropped >= 3, $"dropped {os.DuplicatesDropped}");
    }

    [Fact]
    public async Task A_reactivated_subscriber_catches_up_once_in_order()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        await os.Get<INumberSink>(Sink).Subscribe(Source);
        await os.Deactivate(Sink);

        await Emit(os, 1, 2, 3);
        Assert.Empty(_probe.Log);

        await os.Activate(Sink);
        await os.Idle();
        await os.Activate(Sink);
        await os.Idle();

        Assert.Equal(["n:1", "n:2", "n:3"], _probe.Log);
        Assert.Equal(3, os.Cursor(Sink, Source));
    }
}
