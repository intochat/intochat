using System.Collections.Concurrent;
using System.Diagnostics;
using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Neurons;
using DigitalBrain.Runtime.Orleans.Serialization;
using IntoChat.Access;
using IntoChat.Host.Client;
using IntoChat.Invocation;
using IntoChat.Kernel;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Host.Runtime;

internal sealed class OrleansHostNeuronContext : INeuronContext, INeuronSeat, IDisposable
{
    private readonly IServiceProvider _services;
    private readonly OsNeuronTypeCatalog _catalog;
    private readonly ISignalStream? _signalStream;
    private readonly OrleansPersistentNeuronSeat _seat;
    private readonly List<Signal> _emitted = [];
    private readonly List<Func<Task>> _deferred = [];
    private bool _inTurn;

    public OrleansHostNeuronContext(
        NeuronId id,
        IServiceProvider services,
        INeuronProxies proxies,
        OsNeuronTypeCatalog catalog,
        InMemoryNeuronStateStore fallbackStore,
        IGrainFactory? grainFactory = null,
        ISignalStream? signalStream = null)
    {
        Id = id;
        _services = services;
        _catalog = catalog;
        _signalStream = signalStream;
        Time = services.GetService<TimeProvider>() ?? TimeProvider.System;
        var dispatch = CreateReminderDispatcher(id, services, grainFactory, signalStream);
        Timers = new HostNeuronTimers(Time, dispatch);
        Reminders = new HostNeuronReminders(id, Time, grainFactory, dispatch);
        _seat = new OrleansPersistentNeuronSeat(id, services, grainFactory, fallbackStore, EnqueueSignal);

        var brainFactory = services.GetService<OrleansBrainFactory>();
        if (brainFactory is not null)
        {
            Brain = new LazyInitializedBrain(id.Brain, () =>
            {
                var initializer = services.GetService<DefaultBrainTopologyInitializer>();
                return initializer is not null
                    ? initializer.OpenAndWireOrleansBrainAsync(brainFactory, id.Brain, CancellationToken.None)
                    : ValueTask.FromResult<IBrain>(new OrleansBrainContractAdapter(brainFactory.CreateBrain(id.Brain), proxies));
            }, proxies);
        }
        else if (services.GetService<Func<BrainId, IBrain>>() is { } localBrainResolver)
        {
            Brain = localBrainResolver(id.Brain);
        }

        Wires = new HostNeuronWires(id, Brain, services.GetService<HostWireRegistry>(), services);
    }

    public NeuronId Id { get; }

    public Caller? Caller => _services.GetService<ICallerAmbient>()?.Current ?? OrleansCallerAmbient.Instance.Current;

    public TimeProvider Time { get; }

    public ITimers Timers { get; }

    public IReminders Reminders { get; }

    public IWires Wires { get; }

    public IBrain? Brain { get; }

    public IServiceProvider Services => _services;

    public Task Publish(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (_inTurn)
        {
            _emitted.Add(signal);
            return Task.CompletedTask;
        }

        if (_signalStream is not null)
        {
            var impulse = new Impulse<Signal>(CauseId.New(), Id, signal);
            return _signalStream.PublishAsync(Id.Brain, impulse).AsTask();
        }

        return Task.CompletedTask;
    }

    public Task PublishEphemeral(Signal signal) => Publish(signal);

    public T Get<T>(NeuronId id) where T : class => NeuronProxy.Create<T>(id, new NeuronHopInvocationSink(_services.GetRequiredService<IInvocationSink>(), Id, _catalog.ResolveClass(Id.Type), _services.GetService<ICallerAmbient>()));

    public Type? ClassOf(string neuronType) => _catalog.ResolveClass(neuronType);

    public void Defer(Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (_inTurn)
        {
            _deferred.Add(work);
            return;
        }

        _ = Task.Run(work);
    }

    public Task<TState?> Load<TState>() where TState : class => _seat.Load<TState>();

    public Task Save<TState>(TState next, IReadOnlyList<Signal> signals) where TState : class
        => _seat.Save(next, signals);

    public Task Clear() => _seat.Clear();

    public void BeginTurn()
    {
        _inTurn = true;
        _emitted.Clear();
        _deferred.Clear();
    }

    public async Task FlushDeferredAsync()
    {
        if (_deferred.Count == 0) { return; }
        var batch = _deferred.ToArray();
        _deferred.Clear();
        for (var i = 0; i < batch.Length; i++)
        {
            await batch[i]();
        }
    }

    public Signal[] EndTurnAndDrainEmitted()
    {
        _inTurn = false;
        if (_emitted.Count == 0) { return []; }
        var drained = _emitted.ToArray();
        _emitted.Clear();
        return drained;
    }

    private void EnqueueSignal(Signal signal)
    {
        if (_inTurn)
        {
            _emitted.Add(signal);
            return;
        }

        if (_signalStream is not null)
        {
            var impulse = new Impulse<Signal>(CauseId.New(), Id, signal);
            _ = _signalStream.PublishAsync(Id.Brain, impulse);
        }
    }

    public void Dispose()
    {
        ((IDisposable)Timers).Dispose();
        ((IDisposable)Reminders).Dispose();
    }

    private static Func<string, Task> CreateReminderDispatcher(
        NeuronId id,
        IServiceProvider services,
        IGrainFactory? grainFactory,
        ISignalStream? signalStream)
    {
        if (grainFactory is not null)
        {
            var codec = services.GetRequiredService<OrleansJsonCodec>();
            var heldSynapses = services.GetService<IHeldSynapses>();
            return async name =>
            {
                var encoded = codec.EncodeSignal(new OsNeuronReminderSignal(name));
                var grain = grainFactory.GetGrain<INeuronActivationGrain>(id.ToString());
                var emitted = await grain.ExecuteAsync([encoded], CancellationToken.None).ConfigureAwait(false);
                for (var i = 0; i < emitted.Length; i++)
                {
                    var decoded = codec.DecodeSignal(emitted[i]);
                    var impulse = new Impulse<Signal>(CauseId.New(), id, decoded);
                    if (heldSynapses is HostInMemoryHeldSynapses held) { held.Record(id.Brain, impulse); }
                    if (signalStream is not null)
                    {
                        await signalStream.PublishAsync(id.Brain, impulse, CancellationToken.None).ConfigureAwait(false);
                    }
                }
            };
        }

        return async name =>
        {
            var runtime = services.GetService<InMemoryNeuronRuntime>();
            if (runtime is null) { return; }
            var returned = await runtime.ExecuteAsync(id, new Signal[] { new OsNeuronReminderSignal(name) }, CancellationToken.None).ConfigureAwait(false);
            var heldSynapses = services.GetService<IHeldSynapses>();
            for (var i = 0; i < returned.Count; i++)
            {
                var impulse = new Impulse<Signal>(CauseId.New(), id, returned[i]);
                if (heldSynapses is HostInMemoryHeldSynapses held) { held.Record(id.Brain, impulse); }
                if (signalStream is not null)
                {
                    await signalStream.PublishAsync(id.Brain, impulse, CancellationToken.None).ConfigureAwait(false);
                }
            }
        };
    }
}

internal sealed class HostNeuronTimers(
    TimeProvider time,
    Func<string, Task> dispatch) : ITimers, IDisposable
{
    private readonly ConcurrentDictionary<string, ScheduledTimer> _timers = new(StringComparer.Ordinal);
    private volatile bool _disposed;

    public void Start(string name, TimeSpan due, TimeSpan? period)
        => Start(name, due, period, keepAlive: false);

    public void Start(string name, TimeSpan due, TimeSpan? period, bool keepAlive)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _ = keepAlive;
        if (_disposed) { return; }

        var entry = new ScheduledTimer(name, dispatch);
        var interval = period ?? Timeout.InfiniteTimeSpan;
        _timers.AddOrUpdate(
            name,
            _ => { entry.Attach(time, due, interval); return entry; },
            (_, existing) =>
            {
                existing.Dispose();
                entry.Attach(time, due, interval);
                return entry;
            });
    }

    public void Stop(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) { return; }
        if (_timers.TryRemove(name, out var existing))
        {
            existing.Dispose();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        foreach (var entry in _timers.Values)
        {
            entry.Dispose();
        }
        _timers.Clear();
    }
}

internal sealed class HostNeuronReminders(
    NeuronId id,
    TimeProvider time,
    IGrainFactory? grainFactory,
    Func<string, Task> dispatch) : IReminders, IDisposable
{
    private readonly ConcurrentDictionary<string, ScheduledTimer> _timers = new(StringComparer.Ordinal);
    private volatile bool _disposed;

    public Task Start(string name, TimeSpan due, TimeSpan period)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (grainFactory is not null)
        {
            return grainFactory.GetGrain<IHostNeuronReminderGrain>(id.ToString()).StartAsync(name, due, period);
        }

        if (_disposed) { return Task.CompletedTask; }
        var entry = new ScheduledTimer(name, dispatch);
        _timers.AddOrUpdate(
            name,
            _ => { entry.Attach(time, due, period); return entry; },
            (_, existing) =>
            {
                existing.Dispose();
                entry.Attach(time, due, period);
                return entry;
            });
        return Task.CompletedTask;
    }

    public Task Stop(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) { return Task.CompletedTask; }
        if (grainFactory is not null)
        {
            return grainFactory.GetGrain<IHostNeuronReminderGrain>(id.ToString()).StopAsync(name);
        }

        if (_timers.TryRemove(name, out var existing))
        {
            existing.Dispose();
        }
        return Task.CompletedTask;
    }

    public async Task<IReadOnlyList<string>> Names()
    {
        if (grainFactory is not null)
        {
            return await grainFactory.GetGrain<IHostNeuronReminderGrain>(id.ToString()).NamesAsync().ConfigureAwait(false);
        }

        return [.. _timers.Keys];
    }

    public void Dispose()
    {
        _disposed = true;
        foreach (var entry in _timers.Values)
        {
            entry.Dispose();
        }
        _timers.Clear();
    }
}

internal sealed class ScheduledTimer(string name, Func<string, Task> dispatch) : IDisposable
{
    public static readonly TimerCallback Callback = static state => ((ScheduledTimer)state!).Trigger();

    private ITimer? _timer;
    private volatile bool _disposed;

    public void Attach(TimeProvider time, TimeSpan due, TimeSpan period)
    {
        if (_disposed) { return; }

        ITimer timer;
        using (ExecutionContext.IsFlowSuppressed() ? default : ExecutionContext.SuppressFlow())
        {
            timer = time.CreateTimer(Callback, this, due, period);
        }

        if (_disposed)
        {
            timer.Dispose();
            return;
        }

        _timer = timer;
    }

    private void Trigger()
    {
        if (_disposed) { return; }
        _ = RunAsync();
    }

    private async Task RunAsync()
    {
        try
        {
            await dispatch(name).ConfigureAwait(false);
        }
        catch
        {
            // Timer/reminder dispatch failures are handled by the neuron or dropped on host shutdown.
        }
    }

    public void Dispose()
    {
        _disposed = true;
        Interlocked.Exchange(ref _timer, null)?.Dispose();
    }
}

internal sealed class NeuronHopInvocationSink(IInvocationSink inner, NeuronId from, Type? fromClass, ICallerAmbient? ambient = null) : IInvocationSink
{
    public async Task<System.Text.Json.JsonElement?> Invoke(NeuronId target, IntoChat.Invocation.RuntimeInvocation call, CancellationToken cancellationToken)
    {
        using var scope = EnterHop();
        return await inner.Invoke(target, call, cancellationToken);
    }

    public async Task Post(NeuronId target, IntoChat.Invocation.RuntimeInvocation call)
    {
        using var scope = EnterHop();
        await inner.Post(target, call);
    }

    public async IAsyncEnumerable<System.Text.Json.JsonElement> Stream(
        NeuronId target,
        IntoChat.Invocation.RuntimeInvocation call,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var scope = EnterHop();
        await foreach (var item in inner.Stream(target, call, cancellationToken))
        {
            yield return item;
        }
    }

    private IDisposable EnterHop()
    {
        var carrier = ambient as ICallerCarrier ?? OrleansCallerAmbient.Instance;
        var current = (ambient ?? OrleansCallerAmbient.Instance).Current ?? OrleansCallerAmbient.Instance.Current;
        var next = current is not null
            ? current.Hop(via: from, inside: true, software: ResolveSoftware(from), from: from, fromClass: fromClass)
            : Caller.OfKernel(from.Brain, via: from);
        return carrier.Enter(next);
    }

    private static IntoChat.Software.SoftwareId? ResolveSoftware(NeuronId from)
        => from.Type.StartsWith("app.", StringComparison.Ordinal) && from.Type.Length > 4
            ? new IntoChat.Software.SoftwareId("intochat", from.Type["app.".Length..])
            : null;
}

internal sealed class HostNeuronWires(
    NeuronId target,
    IBrain? brain,
    HostWireRegistry? registry,
    IServiceProvider? services = null) : IWires
{
    public Task Ensure<TSignal>(NeuronId from) where TSignal : Signal
        => Ensure(from, typeof(TSignal));

    public async Task Ensure(NeuronId from, params Type[] signals)
    {
        ArgumentNullException.ThrowIfNull(signals);
        for (var i = 0; i < signals.Length; i++)
        {
            var signalType = signals[i];
            if (signalType is null) { continue; }
            var signalName = HostWireRegistry.NameOfSignalType(signalType);
            await ConnectAsync((NeuronTarget)from, signalName, $"wire:{target.Type}:{target.Key}:{from.Type}:{from.Key}:{signalName}").ConfigureAwait(false);
        }
    }

    public async Task Remove(NeuronId from)
    {
        var prefix = $"wire:{target.Type}:{target.Key}:{from.Type}:{from.Key}:";
        await DisconnectMatchingAsync(id => id.StartsWith(prefix, StringComparison.Ordinal)).ConfigureAwait(false);
    }

    public async Task EnsureBrainWide(params Type[] signals)
    {
        ArgumentNullException.ThrowIfNull(signals);
        for (var i = 0; i < signals.Length; i++)
        {
            var signalType = signals[i];
            if (signalType is null) { continue; }
            var name = HostWireRegistry.NameOfSignalType(signalType);
            await ConnectAsync(NeuronTarget.All, name, $"wire-all:{target.Type}:{target.Key}:{name}").ConfigureAwait(false);
        }
    }

    public async Task EnsureBrainWide(IReadOnlyList<string> signalAliases)
    {
        ArgumentNullException.ThrowIfNull(signalAliases);
        for (var i = 0; i < signalAliases.Count; i++)
        {
            var alias = signalAliases[i];
            if (string.IsNullOrWhiteSpace(alias)) { continue; }
            await ConnectAsync(NeuronTarget.All, alias, $"wire-all:{target.Type}:{target.Key}:{alias}").ConfigureAwait(false);
        }
    }

    public async Task RemoveBrainWide()
    {
        var prefix = $"wire-all:{target.Type}:{target.Key}:";
        await DisconnectMatchingAsync(id => id.StartsWith(prefix, StringComparison.Ordinal)).ConfigureAwait(false);
    }

    private async Task ConnectAsync(NeuronTarget source, string signalName, string wireId)
    {
        registry?.Upsert(target.Brain, wireId, source, signalName, target);
        if (brain is null) { return; }

        var synapse = new WeightedSynapse(new SynapseId(wireId), source, (NeuronTarget)target, 1f, signalType: signalName);
        if (brain is LazyInitializedBrain && HostWireRegistry.IsInActiveTurn)
        {
            ScheduleBrainMutation(() => brain.ConnectAsync(synapse, CancellationToken.None).AsTask());
            return;
        }

        await brain.ConnectAsync(synapse).ConfigureAwait(false);
    }

    private async Task DisconnectMatchingAsync(Func<string, bool> predicate)
    {
        var removed = registry?.RemoveByTarget(target.Brain, target, predicate) ?? [];
        if (brain is null || removed.Count == 0) { return; }

        if (brain is LazyInitializedBrain && HostWireRegistry.IsInActiveTurn)
        {
            ScheduleBrainMutation(async () =>
            {
                for (var i = 0; i < removed.Count; i++)
                {
                    await brain.DisconnectAsync(new SynapseId(removed[i]), CancellationToken.None).ConfigureAwait(false);
                }
            });
            return;
        }

        for (var i = 0; i < removed.Count; i++)
        {
            await brain.DisconnectAsync(new SynapseId(removed[i])).ConfigureAwait(false);
        }
    }

    private static readonly ConcurrentDictionary<BrainId, SemaphoreSlim> s_brainMutationGates = new();

    private void ScheduleBrainMutation(Func<Task> mutation)
    {
        var edge = services?.GetService<CallerAuthority>();
        var caller = (services?.GetService<ICallerAmbient>() ?? OrleansCallerAmbient.Instance).Current;
        var gate = s_brainMutationGates.GetOrAdd(target.Brain, static _ => new SemaphoreSlim(1, 1));
        using var suppressed = ExecutionContext.IsFlowSuppressed() ? default : ExecutionContext.SuppressFlow();
        _ = Task.Run(async () =>
        {
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                using var _ = edge?.Enter(caller ?? edge.Kernel(target.Brain));
                await mutation().ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Best-effort outside active grain turns.
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"[HostNeuronWires] Deferred Orleans graph mutation failed for brain '{target.Brain}': {ex}");
            }
            finally
            {
                gate.Release();
            }
        }, CancellationToken.None);
    }
}
