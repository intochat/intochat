using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace DigitalBrain.Engine.Runtime;

public sealed class InMemorySignalStream : ISignalStream
{
    private readonly ConcurrentDictionary<TopicKey, ConcurrentDictionary<long, Subscription>> _byType = new();
    private readonly ConcurrentDictionary<ScopedKey, ConcurrentDictionary<long, Subscription>> _byTypeAndSource = new();
    private long _nextId;
    private int _disposed;

    public ValueTask PublishAsync(BrainId brainId, Impulse<Signal> impulse, CancellationToken ct = default)
    {
        if (Volatile.Read(ref _disposed) != 0) { return ValueTask.CompletedTask; }

        var signalType = SignalTypes.Of(impulse.Signal);
        if (_byType.TryGetValue(new TopicKey(brainId, signalType), out var broad))
        {
            Dispatch(broad, impulse);
        }

        if (impulse.Source is { IsEmpty: false } source
            && _byTypeAndSource.TryGetValue(new ScopedKey(brainId, signalType, source.Type, source.Key), out var exact))
        {
            Dispatch(exact, impulse);
        }

        return ValueTask.CompletedTask;
    }

    public async IAsyncEnumerable<Impulse<TSignal>> SubscribeAsync<TSignal>(
        BrainId brainId,
        NeuronTarget source,
        [EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal
    {
        var id = Interlocked.Increment(ref _nextId);
        var channel = Channel.CreateUnbounded<Impulse<Signal>>(
            new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
        var sub = new Subscription(source, channel);
        var signalType = SignalTypes.Of<TSignal>();
        var exact = source.Type is not null && source.Key is not null;
        var bucket = Register(brainId, signalType, source, exact, id, sub);

        try
        {
            await foreach (var item in channel.Reader.ReadAllAsync(ct))
            {
                if (item.Signal is TSignal typed)
                {
                    yield return new Impulse<TSignal>(item.Cause, item.Source, typed);
                }
            }
        }
        finally
        {
            _ = bucket.TryRemove(id, out _);
            _ = channel.Writer.TryComplete();
        }
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) { return ValueTask.CompletedTask; }
        CompleteAll(_byType.Values);
        CompleteAll(_byTypeAndSource.Values);
        _byType.Clear();
        _byTypeAndSource.Clear();
        return ValueTask.CompletedTask;
    }

    private ConcurrentDictionary<long, Subscription> Register(
        BrainId brainId,
        string signalType,
        NeuronTarget source,
        bool exact,
        long id,
        Subscription sub)
    {
        var bucket = exact
            ? _byTypeAndSource.GetOrAdd(new ScopedKey(brainId, signalType, source.Type!, source.Key!), static _ => new())
            : _byType.GetOrAdd(new TopicKey(brainId, signalType), static _ => new());
        bucket[id] = sub;
        return bucket;
    }

    private static void Dispatch(ConcurrentDictionary<long, Subscription> subs, Impulse<Signal> impulse)
    {
        foreach (var pair in subs)
        {
            var sub = pair.Value;
            if (Matches(sub.Filter, impulse.Source))
            {
                _ = sub.Channel.Writer.TryWrite(impulse);
            }
        }
    }

    private static bool Matches(NeuronTarget filter, NeuronId? source)
    {
        if (filter == NeuronTarget.All) { return true; }
        return source is { IsEmpty: false } id && filter.Matches(id);
    }

    private static void CompleteAll(IEnumerable<ConcurrentDictionary<long, Subscription>> buckets)
    {
        foreach (var bucket in buckets)
        {
            foreach (var pair in bucket)
            {
                _ = pair.Value.Channel.Writer.TryComplete();
            }
        }
    }

    private readonly record struct TopicKey(BrainId BrainId, string SignalType);
    private readonly record struct ScopedKey(BrainId BrainId, string SignalType, string SourceType, string SourceKey);
    private sealed record Subscription(NeuronTarget Filter, Channel<Impulse<Signal>> Channel);
}
