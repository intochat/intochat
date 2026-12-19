using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;

namespace DigitalBrain.Testing.Tests.Unit.Hosting;

[DefaultNeuronType("test.activation-caller")]
public interface IActivationCallerProbe
{
    Task<string> Seen();

    Task DeferFromCall();

    Task<string> Deferred();
}

[Neuron("test.activation-caller")]
public sealed class ActivationCallerProbeNeuron : Neuron, IActivationCallerProbe
{
    private string _activatedAs = "never";
    private string _deferredOnActivate = "never";
    private string _deferredFromCall = "never";

    protected override Task OnActivate(CancellationToken cancellationToken)
    {
        _activatedAs = Format(Context.Caller);
        Defer(() => { _deferredOnActivate = Format(Context.Caller); return Task.CompletedTask; });
        return Task.CompletedTask;
    }

    public Task<string> Seen() => Task.FromResult($"{_activatedAs}|{Format(Context.Caller)}");

    public Task DeferFromCall()
    {
        Defer(() => { _deferredFromCall = Format(Context.Caller); return Task.CompletedTask; });
        return Task.CompletedTask;
    }

    public Task<string> Deferred() => Task.FromResult($"{_deferredOnActivate}|{_deferredFromCall}");

    private static string Format(Caller? caller) => caller is null ? "null" : $"{caller.Actor.GetType().Name}:{caller.Brain.Value}";
}

public sealed class ActivationCallerFacts
{
    private static readonly BrainId Brain = new("testos-activation");

    [Fact]
    public async Task ActivationRunsAsTheSchedulerEvenWhenAPersonWakesTheNeuron()
    {
        await using var os = global::DigitalBrain.Testing.TestOS.Local().Register<ActivationCallerProbeNeuron>();
        var id = new NeuronId(Brain, "test.activation-caller", "default");

        using (os.Edge.Enter(os.Edge.Person("alice", "acct-1", Brain)))
        {
            Assert.Equal($"Scheduler:{Brain.Value}|Person:{Brain.Value}", await os.Get<IActivationCallerProbe>(id).Seen());
        }

        await os.Deactivate(id);
        using (os.Edge.Enter(os.Edge.Person("alice", "acct-1", Brain)))
        {
            Assert.Equal($"Scheduler:{Brain.Value}|Person:{Brain.Value}", await os.Get<IActivationCallerProbe>(id).Seen());
        }
    }

    [Fact]
    public async Task DeferredWorkRunsAsTheCallerThatDeferredIt()
    {
        await using var os = global::DigitalBrain.Testing.TestOS.Local().Register<ActivationCallerProbeNeuron>();
        var id = new NeuronId(Brain, "test.activation-caller", "deferred");

        using (os.Edge.Enter(os.Edge.Person("alice", "acct-1", Brain)))
        {
            await os.Get<IActivationCallerProbe>(id).DeferFromCall();
        }
        await os.Idle();
        using (os.Edge.Enter(os.Edge.Person("alice", "acct-1", Brain)))
        {
            Assert.Equal($"Scheduler:{Brain.Value}|Person:{Brain.Value}", await os.Get<IActivationCallerProbe>(id).Deferred());
        }
    }
}
