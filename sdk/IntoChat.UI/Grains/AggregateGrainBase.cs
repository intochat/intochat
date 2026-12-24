using System.Globalization;
using IntoChat.Access;
using IntoChat.Invocation;
using IntoChat.Neurons;
using IntoChat.Rules;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.UI;

public abstract class AggregateGrainBase : Neuron, IInMemoryGrainAttachable
{
    private NeuronId? _inMemoryId;
    private IServiceProvider? _inMemoryServices;
    private NeuronId? _parsedId;
    private IBrain? _brain;

    protected new bool IsAttached => _inMemoryServices is not null || GrainContext is not null;

    protected new IServiceProvider Services => _inMemoryServices ?? base.Services;

    protected new NeuronId Id
    {
        get
        {
            if (_inMemoryId is { } inMem) { return inMem; }
            if (_parsedId is { } parsed) { return parsed; }
            if (GrainContext is null)
            {
                return new NeuronId(new BrainId("preview"), "preview", "preview");
            }

            _parsedId = ParseGrainKey(this.GetPrimaryKeyString());
            return _parsedId.Value;
        }
    }

    protected IBrain Brain
    {
        get
        {
            if (_brain is not null) { return _brain; }
            var resolver = Services.GetService<IGrainBrainResolver>()
                ?? throw new InvalidOperationException($"No {nameof(IGrainBrainResolver)} is registered in DI for grain '{Id}'.");
            _brain = resolver.ResolveBrain(Id.Brain);
            ContractGrainBridge.BindBrain(_brain, Services);
            return _brain;
        }
    }

    protected Caller? Caller => Services.GetService<ICallerAmbient>()?.Current;

    protected new TimeProvider Clock => Services.GetService<TimeProvider>() ?? TimeProvider.System;

    void IInMemoryGrainAttachable.AttachInMemory(NeuronId id, IServiceProvider services)
    {
        _inMemoryId = id;
        _inMemoryServices = services ?? throw new ArgumentNullException(nameof(services));
    }

    Task IInMemoryGrainAttachable.ActivateInMemoryAsync(CancellationToken ct)
        => OnActivate(ct);

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken).ConfigureAwait(true);
        await OnActivate(cancellationToken).ConfigureAwait(true);
    }

    protected virtual Task OnActivate(CancellationToken cancellationToken) => Task.CompletedTask;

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

    protected bool HasContract<TContract>(string alias) where TContract : class => ContractGrainBridge.IsRegistered<TContract>(alias);

    protected bool Implements<TContract>(NeuronId id) where TContract : class
        => id.Brain == Id.Brain && ContractGrainBridge.IsRegistered<TContract>(id.Type);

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

    protected static NeuronId ParseGrainKey(string rawKey)
    {
        if (NeuronId.TryParse(rawKey, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        var colon = rawKey.IndexOf(':');
        if (colon > 0 && colon < rawKey.Length - 1)
        {
            return new NeuronId(new BrainId(rawKey[..colon]), "grain", rawKey[(colon + 1)..]);
        }

        return new NeuronId(new BrainId("owner"), "grain", string.IsNullOrWhiteSpace(rawKey) ? "default" : rawKey);
    }
}

public abstract class AggregateGrainBase<TState> : AggregateGrainBase
    where TState : class, new()
{
    protected IPersistentState<TState> PersistentState { get; }

    protected AggregateGrainBase(IPersistentState<TState> state)
    {
        PersistentState = state ?? throw new ArgumentNullException(nameof(state));
        PersistentState.State ??= new TState();
    }

    protected AggregateGrainBase()
        : this(new InMemoryPersistentState<TState>())
    {
    }

    protected TState State => PersistentState.State;

    protected virtual async Task Store(TState next)
    {
        ArgumentNullException.ThrowIfNull(next);
        PersistentState.State = next;
        await PersistentState.WriteStateAsync().ConfigureAwait(true);
        OnCommitted();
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
        if (signals.Count == 0) { throw new ArgumentException("A state change publishes at least one signal.", nameof(signals)); }
        if (signals.Any(static signal => signal is null)) { throw new ArgumentException("A signal is null.", nameof(signals)); }

        var previous = PersistentState.State;
        PersistentState.State = next;
        try
        {
            await PersistentState.WriteStateAsync().ConfigureAwait(true);
        }
        catch
        {
            PersistentState.State = previous;
            throw;
        }

        for (var i = 0; i < signals.Count; i++)
        {
            await Publish(signals[i]).ConfigureAwait(true);
        }

        OnCommitted();
    }

    protected virtual void OnCommitted() { }
}
