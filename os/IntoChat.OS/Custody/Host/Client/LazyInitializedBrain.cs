using System.Runtime.CompilerServices;
using IntoChat.Contracts;
using IntoChat.Neurons;

namespace IntoChat.Host.Client;

internal sealed class LazyInitializedBrain(
    BrainId id,
    Func<ValueTask<IBrain>> openAsync,
    INeuronProxies proxies) : IBrain, IBrainContractBridge
{
    private IBrain? _resolved;
    private Task<IBrain>? _resolving;
    private bool _disposed;
    private readonly Lock _resolveLock = new();

    public BrainId Id => id;

    public T Get<T>() where T : class => proxies.Get<T>(id);

    public T Get<T>(string key) where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return key.Contains('/')
            ? proxies.Get<T>(PlainNeuronContracts.IdOf(typeof(T), key))
            : proxies.Get<T>(id, key);
    }

    public T Get<T>(NeuronId target) where T : class => proxies.Get<T>(target);

    public async ValueTask MountAsync(INeuron neuron, CancellationToken ct = default)
        => await (await ResolveAsync(ct)).MountAsync(neuron, ct);

    public async ValueTask UnmountAsync(NeuronId target, CancellationToken ct = default)
        => await (await ResolveAsync(ct)).UnmountAsync(target, ct);

    public async ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default)
        => await (await ResolveAsync(ct)).ConnectAsync(synapse, ct);

    public async ValueTask DisconnectAsync(SynapseId synapseId, CancellationToken ct = default)
        => await (await ResolveAsync(ct)).DisconnectAsync(synapseId, ct);

    public async ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default)
        => await (await ResolveAsync(ct)).GetSynapsesAsync(ct);

    public async ValueTask<CauseId> SendAsync(Signal signal, CancellationToken ct = default)
        => await (await ResolveAsync(ct)).SendAsync(signal, ct);

    public async ValueTask<Impulse<TReply>> AskAsync<TReply>(Signal request, CancellationToken ct = default) where TReply : Signal
        => await (await ResolveAsync(ct)).AskAsync<TReply>(request, ct);

    public async IAsyncEnumerable<Impulse<Signal>> PropagateAsync(
        Signal signal,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var brain = await ResolveAsync(ct);
        await foreach (var item in brain.PropagateAsync(signal, ct))
        {
            yield return item;
        }
    }

    public async IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(
        [EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal
    {
        var brain = await ResolveAsync(ct);
        await foreach (var item in brain.On<TSignal>(ct))
        {
            yield return item;
        }
    }

    public async IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(
        NeuronTarget source,
        [EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal
    {
        var brain = await ResolveAsync(ct);
        await foreach (var item in brain.On<TSignal>(source, ct))
        {
            yield return item;
        }
    }

    public async IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(
        INeuron source,
        [EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal
    {
        var brain = await ResolveAsync(ct);
        await foreach (var item in brain.On<TSignal>(source, ct))
        {
            yield return item;
        }
    }

    public async ValueTask LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct = default)
        => await (await ResolveAsync(ct)).LearnAsync(cause, outcome, ct);

    public ValueTask DisposeAsync()
    {
        IBrain? toDispose;
        lock (_resolveLock)
        {
            if (_disposed) { return ValueTask.CompletedTask; }
            _disposed = true;
            toDispose = _resolved;
            _resolved = null;
        }

        return toDispose is not null ? toDispose.DisposeAsync() : ValueTask.CompletedTask;
    }

    private async ValueTask<IBrain> ResolveAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);
        if (_resolved is { } ready) { return ready; }

        Task<IBrain> task;
        TaskCompletionSource<IBrain>? ownerTcs = null;
        lock (_resolveLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_resolved is { } lockedReady) { return lockedReady; }
            if (_resolving is { } existing)
            {
                task = existing;
            }
            else
            {
                ownerTcs = new TaskCompletionSource<IBrain>(TaskCreationOptions.RunContinuationsAsynchronously);
                _resolving = task = ownerTcs.Task;
                _ = task.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }

        if (ownerTcs is not null)
        {
            _ = DriveOpenAsync(ownerTcs);
        }

        return await task.WaitAsync(ct).ConfigureAwait(false);
    }

    private async Task DriveOpenAsync(TaskCompletionSource<IBrain> ownerTcs)
    {
        IBrain opened;
        try
        {
            opened = await openAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            lock (_resolveLock)
            {
                if (ReferenceEquals(_resolving, ownerTcs.Task)) { _resolving = null; }
            }

            ownerTcs.TrySetException(ex);
            return;
        }

        bool disposeNow;
        lock (_resolveLock)
        {
            disposeNow = _disposed;
            if (!disposeNow)
            {
                _resolved = opened;
            }

            if (ReferenceEquals(_resolving, ownerTcs.Task))
            {
                _resolving = null;
            }
        }

        if (disposeNow)
        {
            try
            {
                await opened.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                ownerTcs.TrySetException(new ObjectDisposedException(nameof(LazyInitializedBrain)));
            }

            return;
        }

        ownerTcs.TrySetResult(opened);
    }
}
