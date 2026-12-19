using System.Collections.Concurrent;
using System.Threading.Channels;
using DigitalBrain.Access;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans.Access;
using DigitalBrain.Runtime.Orleans.Storage;
using DigitalBrain.Runtime.Orleans.Synapses;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DigitalBrain.Runtime.Orleans.Signalling;

internal sealed partial class ClusterListeners(IServiceProvider services, ILogger<ClusterListeners> logger) : IClusterListeners, IAsyncDisposable
{
    private readonly ConcurrentDictionary<(string Listener, Type Signal), Handler> _handlers = new();
    private readonly Channel<(NeuronId Publisher, Signal Signal, Caller? Caller)> _queue = Channel.CreateBounded<(NeuronId, Signal, Caller?)>(new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = false });
    private readonly CancellationTokenSource _stopping = new();
    private readonly ILogger _log = logger ?? throw new ArgumentNullException(nameof(logger));
    private Task? _pump;
    private long _failures;

    internal long Failures => Interlocked.Read(ref _failures);
    internal int Count => _handlers.Count;

    public Task<IAsyncDisposable> Listen<TSignal>(string listener, Func<NeuronId, TSignal, CancellationToken, Task> handler) where TSignal : Signal
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(listener);
        ArgumentNullException.ThrowIfNull(handler);
        if (!services.GetRequiredService<JournalPayloads>().Types.TryAliasOf(typeof(TSignal), out _))
        {
            throw new ArgumentException($"{typeof(TSignal).Name} is not a registered [Signal] type.", nameof(handler));
        }
        var key = (listener, typeof(TSignal));
        var entry = new Handler(typeof(TSignal), (publisher, signal, ct) => handler(publisher, (TSignal)signal, ct));
        _handlers[key] = entry;
        lock (_handlers)
        {
            _pump ??= Task.Factory.StartNew(Pump, CancellationToken.None, TaskCreationOptions.LongRunning | TaskCreationOptions.DenyChildAttach, TaskScheduler.Default).Unwrap();
        }
        return Task.FromResult<IAsyncDisposable>(new Registration(this, key, entry));
    }

    internal void Offer(NeuronId publisher, IReadOnlyList<Signal> signals)
    {
        if (_handlers.IsEmpty) { return; }
        var caller = OrleansCallerAmbient.Instance.Current;
        foreach (var signal in signals)
        {
            if (_handlers.Values.Any(item => item.Type.IsInstanceOfType(signal))) { _ = _queue.Writer.TryWrite((publisher, signal, caller)); }
        }
    }

    private async Task Pump()
    {
        try
        {
            await foreach (var (publisher, signal, caller) in _queue.Reader.ReadAllAsync(_stopping.Token).ConfigureAwait(false))
            {
                await DispatchToHandlersAsync(publisher, signal, caller).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException error) when (_stopping.IsCancellationRequested) { _ = error; }
    }

    private async Task DispatchToHandlersAsync(NeuronId publisher, Signal signal, Caller? caller)
    {
        using var scope = caller is null ? null : OrleansCallerAmbient.Instance.Enter(caller);
        foreach (var handler in _handlers.Values.Where(item => item.Type.IsInstanceOfType(signal)).ToArray())
        {
            try { await handler.Run(publisher, signal, _stopping.Token).ConfigureAwait(false); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                _ = Interlocked.Increment(ref _failures);
                LogListenerFailed(_log, error, publisher.ToString(), signal.GetType().Name);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _ = _queue.Writer.TryComplete();
        await _stopping.CancelAsync().ConfigureAwait(false);
        if (_pump is { } pump) { await pump.ConfigureAwait(false); }
        _stopping.Dispose();
    }

    [LoggerMessage(EventId = 4139, EventName = "ClusterListenerFailed", Level = LogLevel.Warning, Message = "A cluster listener failed on {Signal} of {Publisher}; the other listeners still run.")]
    private static partial void LogListenerFailed(ILogger logger, Exception error, string publisher, string signal);

    private sealed record Handler(Type Type, Func<NeuronId, Signal, CancellationToken, Task> Run);

    private sealed class Registration(ClusterListeners owner, (string, Type) key, Handler handler) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            _ = owner._handlers.TryRemove(new KeyValuePair<(string, Type), Handler>(key, handler));
            return ValueTask.CompletedTask;
        }
    }
}
