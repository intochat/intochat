using IntoChat.Access;
using IntoChat.Invocation;
using IntoChat.Neurons;
using IntoChat.Rules;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Runtime;

namespace IntoChat.Host;

public abstract class OsServiceBase : Neuron
{
    protected OsServiceBase(NeuronId id, IServiceProvider services)
    {
        AttachTestContext(id, services ?? throw new ArgumentNullException(nameof(services)));
    }

    protected OsServiceBase()
    {
    }

    protected Caller? Caller => Services.GetService<ICallerAmbient>()?.Current;

    protected Task Publish(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return Services.GetService<IGrainSignalSink>()?.PublishAsync(Id, signal, ephemeral: false) ?? Emit(signal);
    }

    protected Task PublishEphemeral(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return Services.GetService<IGrainSignalSink>()?.PublishAsync(Id, signal, ephemeral: true) ?? EmitEphemeral(signal);
    }

    protected async Task Check(string operation, params Rule[] rules)
    {
        if (IntoChat.Rules.Rules.Judge(operation, rules) is not { } rejected) { return; }
        await PublishEphemeral(rejected).ConfigureAwait(true);
        throw new RuleViolationException(rejected);
    }

    protected Caller RequireCaller()
        => Caller ?? throw new UnauthorizedAccessException($"{Id}: the call carries no caller.");

    protected Caller RequireSameBrain(Func<UnauthorizedAccessException>? refused = null)
    {
        if (Caller is not { } caller)
        {
            throw refused?.Invoke() ?? new UnauthorizedAccessException($"{Id}: the call carries no caller.");
        }

        return caller.Brain == Id.Brain
            ? caller
            : throw refused?.Invoke() ?? new UnauthorizedAccessException($"{Id}: a caller of brain {caller.Brain} may not call this.");
    }

    protected bool IsSameBrainCaller() => Caller is { } caller && caller.Brain == Id.Brain;

    protected bool HasContract(string alias) => ContractGrainBridge.IsRegistered(alias);

    protected new T Get<T>(NeuronId id) where T : class
    {
        if (id.Brain != Id.Brain)
        {
            throw new ArgumentException($"Neuron {id} belongs to another brain than {Id}.", nameof(id));
        }

        return GetAnyBrain<T>(id);
    }

    protected T GetAnyBrain<T>(NeuronId id) where T : class
    {
        if (ContractGrainBridge.TryResolve(Services, typeof(T), id, out var resolved) && resolved is T typed)
        {
            return typed;
        }

        return Services.GetRequiredService<INeuronProxies>().Get<T>(id);
    }
}

public abstract class OsStateServiceBase<TState> : Neuron<TState>
    where TState : class, new()
{
    protected OsStateServiceBase(
        [PersistentState("state", BrainStorage.Store)] IPersistentState<TState> state,
        [PersistentState("synapses", BrainStorage.Store)] IPersistentState<SynapseTable>? synapses = null)
        : base(state, synapses)
    {
        StateName = typeof(TState).Name;
    }

    protected OsStateServiceBase(NeuronId id, IServiceProvider services, string? stateName = null)
        : base(new InMemoryNeuronState<TState>())
    {
        AttachTestContext(id, services ?? throw new ArgumentNullException(nameof(services)));
        StateName = string.IsNullOrWhiteSpace(stateName) ? id.Type : stateName;
    }

    protected string StateName { get; }

    protected Caller? Caller => Services.GetService<ICallerAmbient>()?.Current;

    protected Task Publish(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return Services.GetService<IGrainSignalSink>()?.PublishAsync(Id, signal, ephemeral: false) ?? Emit(signal);
    }

    protected Task PublishEphemeral(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return Services.GetService<IGrainSignalSink>()?.PublishAsync(Id, signal, ephemeral: true) ?? EmitEphemeral(signal);
    }

    protected async Task Check(string operation, params Rule[] rules)
    {
        if (IntoChat.Rules.Rules.Judge(operation, rules) is not { } rejected) { return; }
        await PublishEphemeral(rejected).ConfigureAwait(true);
        throw new RuleViolationException(rejected);
    }

    protected Caller RequireCaller()
        => Caller ?? throw new UnauthorizedAccessException($"{Id}: the call carries no caller.");

    protected Caller RequireSameBrain(Func<UnauthorizedAccessException>? refused = null)
    {
        if (Caller is not { } caller)
        {
            throw refused?.Invoke() ?? new UnauthorizedAccessException($"{Id}: the call carries no caller.");
        }

        return caller.Brain == Id.Brain
            ? caller
            : throw refused?.Invoke() ?? new UnauthorizedAccessException($"{Id}: a caller of brain {caller.Brain} may not call this.");
    }

    protected bool IsSameBrainCaller() => Caller is { } caller && caller.Brain == Id.Brain;

    protected bool HasContract(string alias) => ContractGrainBridge.IsRegistered(alias);

    protected new T Get<T>(NeuronId id) where T : class
    {
        if (id.Brain != Id.Brain)
        {
            throw new ArgumentException($"Neuron {id} belongs to another brain than {Id}.", nameof(id));
        }

        return GetAnyBrain<T>(id);
    }

    protected T GetAnyBrain<T>(NeuronId id) where T : class
    {
        if (ContractGrainBridge.TryResolve(Services, typeof(T), id, out var resolved) && resolved is T typed)
        {
            return typed;
        }

        return Services.GetRequiredService<INeuronProxies>().Get<T>(id);
    }
}
