using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Neurons;
using IntoChat.Rules;
using IntoChat.Sdk.Sandbox.Rules;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Host;

public abstract class OsServiceBase
{
    protected OsServiceBase(NeuronId id, IServiceProvider services)
    {
        Id = id;
        Services = services ?? throw new ArgumentNullException(nameof(services));
    }

    public NeuronId Id { get; }

    protected IServiceProvider Services { get; }

    protected TimeProvider Clock => Services.GetService<TimeProvider>() ?? TimeProvider.System;

    protected Caller? Caller => Services.GetService<ICallerAmbient>()?.Current;

    protected Task Publish(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return Services.GetService<IGrainSignalSink>()?.PublishAsync(Id, signal, ephemeral: false) ?? Task.CompletedTask;
    }

    protected Task PublishEphemeral(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return Services.GetService<IGrainSignalSink>()?.PublishAsync(Id, signal, ephemeral: true) ?? Task.CompletedTask;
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

    protected T Get<T>(NeuronId id) where T : class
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

public abstract class OsStateServiceBase<TState> : OsServiceBase
    where TState : class, new()
{
    private TState _state = new();

    protected OsStateServiceBase(NeuronId id, IServiceProvider services, string? stateName = null)
        : base(id, services)
    {
        StateName = string.IsNullOrWhiteSpace(stateName) ? id.Type : stateName;
    }

    protected string StateName { get; }

    protected TState State => _state;

    protected virtual Task Store(TState next)
    {
        ArgumentNullException.ThrowIfNull(next);
        _state = next;
        OnCommitted();
        return Task.CompletedTask;
    }

    protected Task Save(TState next, Signal changed, Signal? acted = null)
    {
        ArgumentNullException.ThrowIfNull(changed);
        return Save(next, acted is null ? [changed] : [changed, acted]);
    }

    protected virtual async Task Save(TState next, IReadOnlyList<Signal> signals)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(signals);
        _state = next;
        for (var i = 0; i < signals.Count; i++)
        {
            await Publish(signals[i]).ConfigureAwait(true);
        }

        OnCommitted();
    }

    protected virtual void OnCommitted() { }
}
