using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading.Channels;
using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Sandbox;

public sealed partial class IntoChatClient
{
    internal async Task<bool> EnqueueSignalEventAsync(
        string signalAlias,
        string? payloadJson,
        long sequence = 0,
        NeuronId? publisher = null,
        DateTimeOffset? timestamp = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signalAlias);
        var pendingCompletions = CollectSignalCompletions(signalAlias, payloadJson, sequence, publisher, timestamp);
        if (pendingCompletions.Count == 0)
        {
            return false;
        }

        await Task.WhenAll(pendingCompletions).WaitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    internal void MarkCompleted()
    {
        var completions = DrainTrackedCompletions(markCompleted: true, fault: null);
        _subscribedTcs.TrySetResult();
        foreach (var completion in completions)
        {
            completion.TrySetResult();
        }
    }

    internal void MarkFaulted(Exception error)
    {
        var completions = DrainTrackedCompletions(markCompleted: false, fault: error);
        _subscribedTcs.TrySetResult();
        foreach (var completion in completions)
        {
            completion.TrySetException(error);
        }
    }

    internal void MarkCanceled(CancellationToken ct)
    {
        var completions = DrainTrackedCompletions(markCompleted: true, fault: null);
        _subscribedTcs.TrySetResult();
        foreach (var completion in completions)
        {
            completion.TrySetCanceled(ct);
        }
    }

    private List<Task> CollectSignalCompletions(string signalAlias, string? payloadJson, long sequence, NeuronId? publisher, DateTimeOffset? timestamp)
    {
        lock (_signalLock)
        {
            if (_fault is { } fault)
            {
                ExceptionDispatchInfo.Throw(fault);
            }

            if (_completed)
            {
                return [];
            }

            var seq = sequence > 0 ? sequence : Interlocked.Increment(ref _nextSignalSequence);
            var pub = publisher ?? new NeuronId(_neuronBrainId, "brain", "main");
            var ts = timestamp ?? _timeProvider.GetUtcNow();
            return DispatchToSubscriptionsLocked(signalAlias, payloadJson ?? "{}", seq, pub, ts);
        }
    }

    private List<Task> DispatchToSubscriptionsLocked(string alias, string payloadJson, long seq, NeuronId pub, DateTimeOffset ts)
    {
        var pending = new List<Task>();
        foreach (var sub in _subscriptions.Where(s => s.Matches(alias, pub)))
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (sub.Writer.TryWrite(new QueuedSignalEvent(alias, payloadJson, seq, pub, ts, tcs)))
            {
                pending.Add(tcs.Task);
            }
        }

        return pending;
    }

    private TaskCompletionSource[] DrainTrackedCompletions(bool markCompleted, Exception? fault)
    {
        lock (_signalLock)
        {
            if (markCompleted)
            {
                _completed = true;
            }

            if (fault is not null)
            {
                _fault = fault;
            }

            var completions = _inFlightCompletions.ToArray();
            _inFlightCompletions.Clear();
            return completions;
        }
    }

    private async IAsyncEnumerable<BrainEvent<TSignal>> StreamTypedSignalsAsync<TSignal>(
        string? from,
        [EnumeratorCancellation] CancellationToken ct)
        where TSignal : Signal
    {
        await foreach (var ev in StreamSignalsAsync([typeof(TSignal)], from, ct).ConfigureAwait(false))
        {
            if (ev.Signal is TSignal typed)
            {
                yield return new BrainEvent<TSignal>(ev.Sequence, ev.Publisher, ev.TraceId, ev.Timestamp, typed);
            }
        }
    }

    private async IAsyncEnumerable<BrainEvent<Signal>> StreamSignalsAsync(Type[] signalTypes, string? from, [EnumeratorCancellation] CancellationToken ct)
    {
        var (typesByAlias, channel, subscription) = OpenSignalChannel(signalTypes, from);
        try
        {
            await foreach (var entry in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                if (!TryDecodeSignal(typesByAlias, entry, out var decoded))
                {
                    entry.Completion.TrySetResult();
                    continue;
                }

                foreach (var ev in YieldTracked(entry, decoded, ct))
                {
                    yield return ev;
                }
            }
        }
        finally
        {
            UnregisterAndDrain(subscription, channel, ct);
        }
    }

    private IEnumerable<BrainEvent<Signal>> YieldTracked(QueuedSignalEvent entry, Signal decoded, CancellationToken ct)
    {
        var completed = false;
        TrackInFlight(entry.Completion);
        try
        {
            yield return new BrainEvent<Signal>(entry.Sequence, entry.Publisher, string.Empty, entry.Timestamp, decoded);
            completed = true;
            CompleteInFlight(entry.Completion);
        }
        finally
        {
            if (!completed && ct.IsCancellationRequested)
            {
                CancelInFlight(entry.Completion, ct);
            }
        }
    }

    private (Dictionary<string, Type> Aliases, Channel<QueuedSignalEvent> Channel, SignalSubscription Subscription) OpenSignalChannel(
        Type[] signalTypes,
        string? from)
    {
        ArgumentNullException.ThrowIfNull(signalTypes);
        var typesByAlias = BuildAliasMap(signalTypes);
        var channel = Channel.CreateUnbounded<QueuedSignalEvent>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
        var subscription = new SignalSubscription(typesByAlias, from, channel.Writer);
        lock (_signalLock)
        {
            _subscriptions.Add(subscription);
        }

        _subscribedTcs.TrySetResult();
        return (typesByAlias, channel, subscription);
    }

    private void TrackInFlight(TaskCompletionSource completion)
    {
        lock (_signalLock)
        {
            _inFlightCompletions.Add(completion);
        }
    }

    private void CompleteInFlight(TaskCompletionSource completion)
    {
        lock (_signalLock)
        {
            _inFlightCompletions.Remove(completion);
        }

        completion.TrySetResult();
    }

    private void CancelInFlight(TaskCompletionSource completion, CancellationToken ct)
    {
        lock (_signalLock)
        {
            _inFlightCompletions.Remove(completion);
        }

        completion.TrySetCanceled(ct);
    }

    private void UnregisterAndDrain(SignalSubscription subscription, Channel<QueuedSignalEvent> channel, CancellationToken ct)
    {
        lock (_signalLock)
        {
            _subscriptions.Remove(subscription);
        }

        channel.Writer.TryComplete();
        while (channel.Reader.TryRead(out var leftover))
        {
            if (ct.IsCancellationRequested)
            {
                leftover.Completion.TrySetCanceled(ct);
            }
            else
            {
                TrackInFlight(leftover.Completion);
            }
        }
    }
}
