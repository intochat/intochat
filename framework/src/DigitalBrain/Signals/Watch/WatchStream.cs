using DigitalBrain.Neurons;
using System.Diagnostics.CodeAnalysis;

namespace DigitalBrain.Signals.Watch;

[SuppressMessage("Design", "CA1068", Justification = "The constructor takes two cancellation tokens by contract; the surface is kept as is.")]
public sealed class WatchStream<T>(Func<CancellationToken, Task<(IAsyncEnumerable<T> Signals, IAsyncDisposable Handle)>> open,
    CancellationToken subscriptionCancellation, CancellationToken behaviorCancellation, Func<Task> onSubscribed) : IAsyncEnumerable<T>
{
    public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        => new Enumerator(open, cancellationToken, subscriptionCancellation, behaviorCancellation, onSubscribed);

    private sealed class Enumerator(Func<CancellationToken, Task<(IAsyncEnumerable<T> Signals, IAsyncDisposable Handle)>> open,
        CancellationToken cancellationToken, CancellationToken subscriptionCancellation, CancellationToken behaviorCancellation, Func<Task> onSubscribed) : IAsyncEnumerator<T>
    {
        private readonly CancellationTokenSource _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, subscriptionCancellation, behaviorCancellation);
        private IAsyncEnumerator<T>? _signals;
        private IAsyncDisposable? _handle;
        private Task<bool>? _inFlight;
        private volatile bool _disposing;

        public T Current => _signals is { } signals ? signals.Current : default!;

        public ValueTask<bool> MoveNextAsync()
        {
            ObjectDisposedException.ThrowIf(_disposing, this);
            var move = MoveCoreAsync();
            _inFlight = move;
            return new(move);
        }

        private async Task<bool> MoveCoreAsync()
        {
            try
            {
                if (_signals is null)
                {
                    var (signals, handle) = await open(_lifetime.Token).ConfigureAwait(false);
                    _handle = handle;
                    _signals = signals.GetAsyncEnumerator(_lifetime.Token);
                    await onSubscribed().ConfigureAwait(false);
                }
                return await _signals.MoveNextAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_disposing)
            {
                return false;
            }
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
            if (_signals is { } signals)
            {
                await Task.WhenAny(signals.DisposeAsync().AsTask()).ConfigureAwait(false);
            }
            if (_handle is { } handle) { await handle.DisposeAsync().ConfigureAwait(false); }
            _lifetime.Dispose();
        }
    }
}
