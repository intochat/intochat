using DigitalBrain.Contracts;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;

namespace DigitalBrain.Tests.Unit;

public sealed class CoreVocabularyFacts
{
    public static TheoryData<string> PublicVocabularyTypes => new()
    {
        "DigitalBrain.Signal",
        "DigitalBrain.Kernel.Wire",
        "DigitalBrain.Neurons.Neuron",
        "DigitalBrain.Neurons.Neuron`1",
        "DigitalBrain.BrainId",
        "DigitalBrain.NeuronId",
        "DigitalBrain.Neurons.DeactivationCause",
        "DigitalBrain.Neurons.NeuronAttribute",
        "DigitalBrain.SignalAttribute",
        "DigitalBrain.Neurons.OnAttribute",
        "DigitalBrain.IScreen",
        "DigitalBrain.Screen`1",
        "DigitalBrain.CapabilityAttribute",
        "DigitalBrain.Contracts.InterleavesAttribute",
        "DigitalBrain.Neurons.InterleavesWhenAttribute",
        "DigitalBrain.Contracts.ReadOnlyCallAttribute",
        "DigitalBrain.Contracts.OneWayCallAttribute",
        "DigitalBrain.Contracts.CallTimeoutAttribute",
        "DigitalBrain.Neurons.ReentrantAttribute",
        "DigitalBrain.Neurons.INeuronContext",
        "DigitalBrain.Neurons.ITimers",
        "DigitalBrain.Neurons.IReminders",
        "DigitalBrain.Operations.IOperations",
        "DigitalBrain.Kernel.IWires",
        "DigitalBrain.Neurons.INeuronProxies",
    };

    [Theory]
    [MemberData(nameof(PublicVocabularyTypes))]
    public void Core_exports_the_vocabulary(string name)
    {
        var type = typeof(Signal).Assembly.GetType(name);

        Assert.NotNull(type);
        Assert.True(type.IsPublic, name);
    }

    [Fact]
    public void Synapse_carries_from_signal_and_to()
    {
        var from = NeuronId.Parse("b1/files/a");
        var to = NeuronId.Parse("b1/index/main");

        var wire = new Wire(from, typeof(Changed), to);

        Assert.Equal(from, wire.From);
        Assert.Equal(typeof(Changed), wire.Signal);
        Assert.Equal(to, wire.To);
    }

    [Fact]
    public void Attach_runs_once()
    {
        var neuron = new Counter();
        var context = new NullContext();

        NeuronAttachment.Attach(neuron, context);

        Assert.Throws<InvalidOperationException>(() => NeuronAttachment.Attach(neuron, context));
        Assert.Equal(0, neuron.Value);
        Assert.Equal(context.Id, neuron.Identity);
    }

    [Fact]
    public void Attach_rejects_null()
    {
        Assert.Throws<ArgumentNullException>(() => NeuronAttachment.Attach(new Counter(), null!));
    }

    [Fact]
    public void Scheduling_attributes_carry_their_values()
    {
        Assert.Equal(1500, new CallTimeoutAttribute(1500).Milliseconds);
        Assert.Throws<ArgumentOutOfRangeException>(() => new CallTimeoutAttribute(0));
        Assert.Equal("CanInterleave", new InterleavesWhenAttribute("CanInterleave").Predicate);
        Assert.Equal(("storage", 1), (new CapabilityAttribute("storage", 1).Name, new CapabilityAttribute("storage", 1).Version));
    }

    private sealed record Changed : Signal;

    private sealed class CounterState
    {
        public int Value { get; set; }
    }

    private sealed class Counter : Neuron<CounterState>
    {
        public int Value => State.Value;

        public NeuronId Identity => Id;
    }

    private sealed class NullContext : INeuronContext, INeuronSeat
    {
        public NeuronId Id => NeuronId.Parse("b1/counter/a");
        public DigitalBrain.Access.Caller? Caller => null;
        public TimeProvider Time => TimeProvider.System;
        public ITimers Timers => throw new NotSupportedException();
        public IReminders Reminders => throw new NotSupportedException();
        public IWires Wires => throw new NotSupportedException();

        public string? TraceId => null;
        public Task Publish(Signal signal) => Task.CompletedTask;
        public T Get<T>(NeuronId id) where T : class => throw new NotSupportedException();
        public void Defer(Func<Task> work) => throw new NotSupportedException();

        public IServiceProvider Services => throw new NotSupportedException();
        public Task<T?> Load<T>() where T : class => Task.FromResult<T?>(null);
        public Task Save<T>(T next, IReadOnlyList<Signal> signals) where T : class => Task.CompletedTask;
        public Task Clear() => Task.CompletedTask;
    }
}
