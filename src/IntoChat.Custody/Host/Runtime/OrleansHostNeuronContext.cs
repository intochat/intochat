using System.Collections.Concurrent;
using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.Access;
using IntoChat.Host.Client;
using IntoChat.Invocation;
using IntoChat.Kernel;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Host.Runtime;

internal sealed class OrleansHostNeuronContext : INeuronContext, INeuronSeat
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
        Timers = new HostNeuronTimers();
        Reminders = new HostNeuronReminders();
        Wires = new HostNeuronWires();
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
}

internal sealed class HostNeuronTimers : ITimers
{
    public void Start(string name, TimeSpan due, TimeSpan? period) { }
    public void Start(string name, TimeSpan due, TimeSpan? period, bool keepAlive) { }
    public void Stop(string name) { }
}

internal sealed class HostNeuronReminders : IReminders
{
    private readonly ConcurrentDictionary<string, byte> _names = new(StringComparer.Ordinal);

    public Task Start(string name, TimeSpan due, TimeSpan period)
    {
        _names[name] = 0;
        return Task.CompletedTask;
    }

    public Task Stop(string name)
    {
        _ = _names.TryRemove(name, out _);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<string>> Names()
        => Task.FromResult<IReadOnlyList<string>>([.. _names.Keys]);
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

internal sealed class HostNeuronWires : IWires
{
    public Task Ensure<TSignal>(NeuronId from) where TSignal : Signal => Task.CompletedTask;
    public Task Ensure(NeuronId from, params Type[] signals) => Task.CompletedTask;
    public Task Remove(NeuronId from) => Task.CompletedTask;
    public Task EnsureBrainWide(params Type[] signals) => Task.CompletedTask;
    public Task EnsureBrainWide(IReadOnlyList<string> signalAliases) => Task.CompletedTask;
    public Task RemoveBrainWide() => Task.CompletedTask;
}
