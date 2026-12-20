using DigitalBrain.Kernel;
using DigitalBrain.Neurons;

namespace DigitalBrain.Testing.Tests.Unit;

public sealed record Pinged(int Count) : Signal;

public sealed record Unrelated : Signal;

public sealed record ImportPlan(bool DryRun) : DigitalBrain.Operations.OperationPlan(DryRun);

public sealed class Counter
{
    public int Count { get; set; }
}

public interface IGreeter
{
    string Greet();
}

public sealed class Greeter : IGreeter
{
    public string Greet() => "hi";
}

[Neuron("sample")]
public sealed class SampleNeuron : Neuron<Counter>
{
    public List<string> Reminded { get; } = [];

    public DeactivationCause? Deactivated { get; private set; }

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        var next = new Counter { Count = State.Count + 1 };
        await Save(next, new Pinged(next.Count));
    }

    protected override Task OnDeactivate(DeactivationCause cause, CancellationToken cancellationToken)
    {
        Deactivated = cause;
        return Task.CompletedTask;
    }

    protected override Task OnReminder(string name, CancellationToken cancellationToken)
    {
        Reminded.Add(name);
        return Task.CompletedTask;
    }
}

public sealed class TestingFacts
{
    private static readonly NeuronId Id = new(new BrainId("alice"), "sample", "one");

    [Fact]
    public async Task StateTimersProxiesSynapsesAndSiloFallback()
    {
        await State_saves_loads_and_clears();
        await Reminders_fire_on_the_attached_neuron();
        await Reminders_without_a_neuron_throw();
        await Timers_fire_when_time_advances();
        await ManualTimers_record_keep_alive_until_a_one_shot_fires_or_a_timer_stops();
        Proxies_return_registered_instances();
        await Capability_broker_returns_registered_capabilities();
        await Synapses_and_operations_are_recorded();
        await SiloHost_without_the_runtime_names_the_package();
    }

    private static async Task State_saves_loads_and_clears()
    {
        var state = new InMemoryNeuronState();
        await state.Save(new Counter { Count = 3 }, [new Pinged(3)]);
        Assert.Equal([new Pinged(3)], state.Signals);
        Assert.Equal(3, (await state.Load<Counter>())!.Count);
        await state.Clear();
        Assert.Null(await state.Load<Counter>());
        Assert.False(state.Exists);
    }

    private static async Task Reminders_fire_on_the_attached_neuron()
    {
        var neuron = new SampleNeuron();
        var context = new FakeNeuronContext(Id);
        NeuronAttachment.Attach(neuron, context);
        context.Reminders.Target = neuron;
        await context.Reminders.Start("daily", TimeSpan.FromHours(1), TimeSpan.FromDays(1));

        await context.Reminders.Fire("daily", TestContext.Current.CancellationToken);

        Assert.Equal(["daily"], neuron.Reminded);
        Assert.Equal(["daily"], await context.Reminders.Names());
    }

    private static async Task Reminders_without_a_neuron_throw()
    {
        var reminders = new ManualReminders();
        await Assert.ThrowsAsync<InvalidOperationException>(() => reminders.Fire("x", TestContext.Current.CancellationToken));
    }

    private static async Task Timers_fire_when_time_advances()
    {
        var time = new ManualTime();
        var start = time.GetUtcNow();
        var timers = new ManualTimers(time);
        var seen = new List<string>();
        timers.OnFire = name => { seen.Add(name); return Task.CompletedTask; };
        timers.Start("once", TimeSpan.FromSeconds(10), null);
        timers.Start("tick", TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));

        Assert.Empty(await timers.Advance(TimeSpan.FromSeconds(4)));
        var fired = await timers.Advance(TimeSpan.FromSeconds(8));

        Assert.Equal(["tick", "once", "tick"], fired);
        Assert.Equal(fired, seen);
        Assert.Equal(start + TimeSpan.FromSeconds(12), time.GetUtcNow());
        Assert.Equal(["tick"], timers.Names);
        timers.Stop("tick");
        Assert.Empty(await timers.Advance(TimeSpan.FromMinutes(1)));
    }

    private static async Task ManualTimers_record_keep_alive_until_a_one_shot_fires_or_a_timer_stops()
    {
        var timers = new ManualTimers(new ManualTime());
        timers.Start("once", TimeSpan.FromSeconds(3), null, keepAlive: true);
        timers.Start("tick", TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5), keepAlive: true);
        timers.Start("plain", TimeSpan.FromSeconds(5), null);

        Assert.Equal(["once", "tick"], timers.KeepAliveNames.Order(StringComparer.Ordinal));
        await timers.Advance(TimeSpan.FromSeconds(4));
        Assert.Equal(["tick"], timers.KeepAliveNames);
        timers.Stop("tick");
        Assert.Empty(timers.KeepAliveNames);
    }

    private static void Proxies_return_registered_instances()
    {
        var other = new NeuronId(new BrainId("alice"), "greeter", "g");
        var proxies = new FakeNeuronProxies().Register<IGreeter>(other, new Greeter());

        Assert.Equal("hi", proxies.Get<IGreeter>(other).Greet());
        var missing = new NeuronId(new BrainId("alice"), "greeter", "nobody");
        var error = Assert.Throws<KeyNotFoundException>(() => proxies.Get<IGreeter>(missing));
        Assert.Contains(missing.ToString(), error.Message, StringComparison.Ordinal);
    }

    private static async Task Capability_broker_returns_registered_capabilities()
    {
        var broker = new FakeCapabilityBroker().Register<IGreeter>(new Greeter());
        Assert.Equal("hi", (await broker.Resolve<IGreeter>(new BrainId("alice"), TestContext.Current.CancellationToken)).Greet());
    }

    private static async Task Synapses_and_operations_are_recorded()
    {
        var to = new NeuronId(new BrainId("alice"), "sink", "s");
        var synapses = new RecordingSynapses(to);
        await synapses.Ensure<Pinged>(Id);
        await synapses.Ensure<Pinged>(Id);
        Assert.Equal([new Wire(Id, typeof(Pinged), to)], synapses.Current);
        await synapses.Remove(Id);
        Assert.Empty(synapses.Current);

        var operations = new FakeOperations();
        var op = await operations.Start(new ImportPlan(DryRun: false), TestContext.Current.CancellationToken);
        await op.Report(0.5);
        await op.Complete(new DigitalBrain.Operations.OperationResult.Succeeded());
        Assert.Equal([0.5], operations.All[op.Id].Progress);
        Assert.IsType<DigitalBrain.Operations.OperationResult.Succeeded>(operations.All[op.Id].Result);
        await operations.Cancel(op.Id, TestContext.Current.CancellationToken);
        Assert.True(op.Cancellation.IsCancellationRequested);
        operations.All[op.Id].Dispose();
    }

    private static async Task SiloHost_without_the_runtime_names_the_package()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => SiloHost.Local(ct: TestContext.Current.CancellationToken));
        Assert.Contains("DigitalBrain.Runtime.Orleans", error.Message, StringComparison.Ordinal);
    }
}
