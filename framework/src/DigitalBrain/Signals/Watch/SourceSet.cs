using DigitalBrain.Neurons;
using System.Threading.Channels;

namespace DigitalBrain.Signals.Watch;

internal static class SourceSet
{
    public static IAsyncEnumerable<T> Open<T>(ISignalWatch brain, Sources sources, Func<Task>? subscribed, bool coalesce,
        CancellationToken cancellationToken, Action? reselected = null) where T : DigitalBrain.Signal
        => new Stream<T>(brain, sources, static (brain, member, onSubscribed, stop) => brain.On<T>(member, onSubscribed, stop),
            subscribed, coalesce, reselected, cancellationToken);

    public static IAsyncEnumerable<T> Open<T>(ISignalWatch brain, Sources sources,
        Func<ISignalWatch, object, Func<Task>, CancellationToken, IAsyncEnumerable<T>> open, CancellationToken cancellationToken,
        Func<Task>? subscribed = null, bool coalesce = false)
        => new Stream<T>(brain, sources, open, subscribed, coalesce, null, cancellationToken);

    private sealed class Stream<T>(ISignalWatch brain, Sources sources, Func<ISignalWatch, object, Func<Task>, CancellationToken, IAsyncEnumerable<T>> open,
        Func<Task>? subscribed, bool coalesce, Action? reselected, CancellationToken streamCancellation) : IAsyncEnumerable<T>
    {
        public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
            => new Enumerator<T>(brain, sources, open, subscribed, coalesce, reselected, streamCancellation, cancellationToken);
    }

    private sealed class Enumerator<T>(ISignalWatch brain, Sources sources, Func<ISignalWatch, object, Func<Task>, CancellationToken, IAsyncEnumerable<T>> open,
        Func<Task>? subscribed, bool coalesce, Action? reselected, CancellationToken streamCancellation, CancellationToken enumeratorCancellation) : IAsyncEnumerator<T>
    {
        private readonly CancellationTokenSource _lifetime = CancellationTokenSource.CreateLinkedTokenSource(streamCancellation, enumeratorCancellation);
        private readonly Channel<T> _channel = Channel.CreateUnbounded<T>(new UnboundedChannelOptions { SingleReader = true });
        private readonly Dictionary<object, (Task Pump, CancellationTokenSource Stop)> _members = [];
        private readonly TaskCompletionSource _registered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Task? _follow;
        private T? _current;
        private Task<bool>? _inFlight;
        private volatile bool _disposing;

        public T Current => _current!;

        public ValueTask<bool> MoveNextAsync()
        {
            ObjectDisposedException.ThrowIf(_disposing, this);
            var move = MoveCoreAsync();
            _inFlight = move;
            return new(move);
        }

        private async Task<bool> MoveCoreAsync()
        {
            var ct = _lifetime.Token;
            try
            {
                await EnsureFollowedAsync(ct).ConfigureAwait(false);
                while (true)
                {
                    if (coalesce && brain is ISignalDelivery delivery) { await delivery.DeliveredAsync(ct).ConfigureAwait(false); }
                    if (!_channel.Reader.TryRead(out var signal))
                    {
                        if (!await _channel.Reader.WaitToReadAsync(ct).ConfigureAwait(false)) { return false; }
                        continue;
                    }
                    if (coalesce) { if (brain is ISignalDelivery again) { await again.DeliveredAsync(ct).ConfigureAwait(false); } while (_channel.Reader.TryRead(out _)) { } }
                    _current = signal;
                    return true;
                }
            }
            catch (OperationCanceledException) when (_disposing) { return false; }
        }

        private async Task EnsureFollowedAsync(CancellationToken ct)
        {
            if (_follow is null)
            {
                _follow = Follow(ct);
                await _registered.Task.WaitAsync(ct).ConfigureAwait(false);
                if (subscribed is not null) { await subscribed().ConfigureAwait(false); }
            }
            if (!_channel.Reader.TryPeek(out _) && brain is IInitialSignalWait readiness)
            {
                await readiness.ReachedInitialWaitAsync(ct).ConfigureAwait(false);
            }
        }

        private async Task Pump(object neuron, Func<Task> onSubscribed, CancellationToken stop)
        {
            using var nested = (brain as IInitialSignalWait)?.SuppressInitialWait();
            try
            {
                await foreach (var signal in open(brain, neuron, onSubscribed, stop).WithCancellation(stop).ConfigureAwait(false))
                { await _channel.Writer.WriteAsync(signal, stop).ConfigureAwait(false); }
            }
            catch (OperationCanceledException error) when (stop.IsCancellationRequested) { _ = error; }
            catch (Exception error) { _registered.TrySetException(error); _channel.Writer.TryComplete(error); }
        }

        private async Task Select(bool first, CancellationToken ct)
        {
            var selected = await sources.SelectAsync(ct).ConfigureAwait(false);
            var wanted = selected.ToHashSet();
            foreach (var (key, member) in _members.Where(m => !wanted.Contains(m.Key)).ToArray())
            {
                _members.Remove(key);
                await member.Stop.CancelAsync().ConfigureAwait(false);
                await member.Pump.ConfigureAwait(false);
                member.Stop.Dispose();
            }
            var joining = wanted.Where(w => !_members.ContainsKey(w)).ToArray();
            var ready = new TaskCompletionSource[joining.Length];
            for (var i = 0; i < joining.Length; i++)
            {
                var gate = ready[i] = new(TaskCreationOptions.RunContinuationsAsynchronously);
                var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
                _members[joining[i]] = (Pump(joining[i], () => { gate.TrySetResult(); return Task.CompletedTask; }, stop.Token), stop);
            }
            if (first)
            {
                await Task.WhenAll(ready.Select(r => r.Task)).WaitAsync(ct).ConfigureAwait(false);
                _registered.TrySetResult();
            }
            else if (reselected is not null) { _ = Announce(ready, ct); }
        }

        private async Task Announce(TaskCompletionSource[] joined, CancellationToken ct)
        {
            try
            {
                await Task.WhenAll(joined.Select(r => r.Task)).WaitAsync(ct).ConfigureAwait(false);
                reselected!();
            }
            catch (OperationCanceledException error) { _ = error; }
        }

        private async Task Follow(CancellationToken ct)
        {
            using var nested = (brain as IInitialSignalWait)?.SuppressInitialWait();
            try
            {
                if (sources.IsFixed) { await Select(first: true, ct).ConfigureAwait(false); return; }
                await foreach (var _ in sources.Changes(brain, () => Select(first: true, ct), ct).WithCancellation(ct).ConfigureAwait(false))
                { await Select(first: false, ct).ConfigureAwait(false); }
            }
            catch (OperationCanceledException error) when (ct.IsCancellationRequested) { _ = error; }
            catch (Exception error) { _registered.TrySetException(error); _channel.Writer.TryComplete(error); }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposing) { return; }
            _disposing = true;
            await _lifetime.CancelAsync().ConfigureAwait(false);
            if (_inFlight is { } inFlight)
            {
                await Task.WhenAny(inFlight).ConfigureAwait(false);
            }
            if (_follow is { } follow)
            {
                await Task.WhenAny(follow).ConfigureAwait(false);
            }
            foreach (var member in _members.Values)
            {
                await Task.WhenAny(member.Pump).ConfigureAwait(false);
                member.Stop.Dispose();
            }
            _members.Clear();
            _lifetime.Dispose();
        }
    }
}
