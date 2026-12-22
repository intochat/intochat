using DigitalBrain.Kernel;
using DigitalBrain.Rules;
using Microsoft.Extensions.Logging;

namespace DigitalBrain.Neurons;

public abstract class Neuron : INeuron
{
    private INeuronContext? _context;
    private INeuronSeat? _seat;
    private IBrain? _brain;

    public static INeuronTurnDispatcher? TurnDispatcher { get; set; }

    protected NeuronId Id => Context.Id;

    NeuronId INeuron.Id => Id;

    ValueTask INeuron.OnActivatedAsync(CancellationToken ct) => new(Activate(ct));

    ValueTask INeuron.OnDeactivatedAsync(CancellationToken ct) => new(Deactivate(DeactivationCause.Shutdown, ct));

    IAsyncEnumerable<Signal> INeuron.ProcessAsync(ReadOnlyMemory<Signal> signals, CancellationToken ct)
    {
        var dispatcher = (_context as INeuronTurnDispatcher) ?? TurnDispatcher;
        return dispatcher is not null
            ? dispatcher.ProcessAsync(this, signals, ct)
            : EmptySignals();
    }

    private static async IAsyncEnumerable<Signal> EmptySignals()
    {
        await Task.CompletedTask;
        yield break;
    }

    protected INeuronContext Context => _context ?? throw new InvalidOperationException("The neuron is not attached to a runtime.");

    protected IBrain Brain => _brain ??= new ContextBrain(Context);

    protected internal bool IsAttached => _context is not null;

    private protected INeuronSeat Seat => _seat ?? throw new InvalidOperationException("This context carries no seat: attach through a runtime, TestOS or FakeNeuronContext.");

    internal void Attach(INeuronContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_context is not null) { throw new InvalidOperationException("The neuron is already attached."); }
        _context = context;
        _seat = context as INeuronSeat;
    }

    internal virtual Task Load() => Task.CompletedTask;

    internal Task Activate(CancellationToken cancellationToken)
    {
        NeuronActivationScope.Notify(this);
        return OnActivate(cancellationToken);
    }

    internal Task Deactivate(DeactivationCause cause, CancellationToken cancellationToken) => OnDeactivate(cause, cancellationToken);

    protected Task Publish(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return Context.Publish(signal);
    }

    protected Task PublishEphemeral(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return Context.PublishEphemeral(signal);
    }

    protected async Task Check(string operation, params Rule[] rules)
    {
        if (DigitalBrain.Rules.Rules.Judge(operation, rules) is not { } rejected) { return; }
        await PublishEphemeral(rejected).ConfigureAwait(true);
        throw new RuleViolationException(rejected);
    }

    protected Access.Caller RequireCaller()
        => Context.Caller ?? throw new UnauthorizedAccessException($"{Id}: the call carries no caller.");

    protected Access.Caller RequireSameBrain(Func<UnauthorizedAccessException>? refused = null)
    {
        if (Context.Caller is not { } caller)
        {
            throw refused?.Invoke() ?? new UnauthorizedAccessException($"{Id}: the call carries no caller.");
        }
        return caller.Brain == Id.Brain
            ? caller
            : throw refused?.Invoke() ?? new UnauthorizedAccessException($"{Id}: a caller of brain {caller.Brain} may not call this.");
    }

    protected bool IsSameBrainCaller() => Context.Caller is { } caller && caller.Brain == Id.Brain;

    protected bool Implements<TContract>(NeuronId id) where TContract : class
        => id.Brain == Id.Brain && Context.ClassOf(id.Type) is { } type && typeof(TContract).IsAssignableFrom(type);

    protected T Get<T>(NeuronId id) where T : class
    {
        if (id.Brain != Id.Brain) { throw new ArgumentException($"Neuron {id} belongs to another brain than {Id}.", nameof(id)); }
        return Context.Get<T>(id);
    }

    protected void Defer(Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        Context.Defer(work);
    }

    protected virtual Task AdmitSynapse(NeuronId subscriber, IReadOnlyList<Type> signals)
    {
        if (subscriber.Brain != Id.Brain) { throw new UnauthorizedAccessException($"Neuron {subscriber} of another brain may not subscribe to {Id}."); }
        return Task.CompletedTask;
    }

    protected virtual Task AdmitSynapse(SynapseRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return AdmitSynapse(request.Subscriber, request.Signals);
    }

    internal Task Admit(SynapseRequest request) => AdmitSynapse(request);

    protected virtual Task OnActivate(CancellationToken cancellationToken) => Task.CompletedTask;

    protected virtual Task OnDeactivate(DeactivationCause cause, CancellationToken cancellationToken) => Task.CompletedTask;

    protected virtual Task OnReminder(string name, CancellationToken cancellationToken) => Task.CompletedTask;

    internal Task Remind(string name, CancellationToken cancellationToken) => OnReminder(name, cancellationToken);
}
