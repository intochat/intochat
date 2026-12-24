using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using IntoChat.Access;
using IntoChat.Invocation;
using IntoChat.Neurons;
using IntoChat.Rules;
using IntoChat.State;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Host;

public abstract class OsServiceBase(NeuronId id, IServiceProvider services) : INeuron
{
    public NeuronId Id { get; } = id;
    protected IServiceProvider Services { get; } = services ?? throw new ArgumentNullException(nameof(services));
    protected Caller? Caller => Services.GetService<ICallerAmbient>()?.Current;
    protected TimeProvider Clock => Services.GetService<TimeProvider>() ?? TimeProvider.System;

    public IAsyncEnumerable<Signal> ProcessAsync(ReadOnlyMemory<Signal> signals, CancellationToken ct = default)
        => EmptySignals();

    private static async IAsyncEnumerable<Signal> EmptySignals()
    {
        await Task.CompletedTask;
        yield break;
    }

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
    private const string StoreName = "os-custody";
    private static readonly ConditionalWeakTable<IServiceProvider, ConcurrentDictionary<(BrainId, string, string), string>> FallbackStores = new();
    private TState _state = new();
    private BrainRecordStamp _stamp;
    private bool _loaded;

    protected OsStateServiceBase(NeuronId id, IServiceProvider services, string? stateName = null)
        : base(id, services)
    {
        StateName = string.IsNullOrWhiteSpace(stateName) ? id.Type : stateName;
    }

    protected string StateName { get; }

    protected TState State
    {
        get
        {
            EnsureLoaded();
            return _state;
        }
    }

    protected void EnsureLoaded()
    {
        if (_loaded) { return; }
        _loaded = true;
        var store = Services.GetService<IBrainStateStore>();
        if (store is not null)
        {
            var record = store.ReadRecordAsync(Id.Brain, StoreName, Id.FullKey(), StateName).AsTask().GetAwaiter().GetResult();
            if (record is { Bytes.Length: > 0 })
            {
                _stamp = record.Stamp;
                _state = Deserialize(record.Bytes);
            }

            return;
        }

        var fallback = FallbackStores.GetOrCreateValue(Services);
        if (fallback.TryGetValue((Id.Brain, Id.FullKey(), StateName), out var json) && !string.IsNullOrEmpty(json))
        {
            _state = Deserialize(Encoding.UTF8.GetBytes(json));
        }
    }

    protected async Task Store(TState next)
    {
        ArgumentNullException.ThrowIfNull(next);
        EnsureLoaded();
        await WriteStateAsync(next).ConfigureAwait(true);
    }

    protected Task Save(TState next, Signal changed, Signal? acted = null)
    {
        ArgumentNullException.ThrowIfNull(changed);
        return Save(next, acted is null ? [changed] : [changed, acted]);
    }

    protected async Task Save(TState next, IReadOnlyList<Signal> signals)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(signals);
        if (signals.Count == 0) { throw new ArgumentException("A state change publishes at least one signal.", nameof(signals)); }
        EnsureLoaded();

        await WriteStateAsync(next).ConfigureAwait(true);
        for (var i = 0; i < signals.Count; i++)
        {
            await Publish(signals[i]).ConfigureAwait(true);
        }
    }

    private async Task WriteStateAsync(TState next)
    {
        var bytes = RuntimeProtocol.SerializeToUtf8Bytes(next, typeof(TState));
        var store = Services.GetService<IBrainStateStore>();
        if (store is not null)
        {
            _stamp = await store.WriteRecordAsync(Id.Brain, StoreName, Id.FullKey(), StateName, bytes, typeof(TState).FullName, _stamp).ConfigureAwait(true);
        }
        else
        {
            var fallback = FallbackStores.GetOrCreateValue(Services);
            fallback[(Id.Brain, Id.FullKey(), StateName)] = Encoding.UTF8.GetString(bytes);
        }

        _state = next;
    }

    private static TState Deserialize(ReadOnlyMemory<byte> payload)
    {
        try
        {
            return RuntimeProtocol.Deserialize(payload.Span, typeof(TState)) as TState ?? new TState();
        }
        catch
        {
            return new TState();
        }
    }
}
