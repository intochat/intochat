using System.Collections.Concurrent;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Kernel;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox;

namespace IntoChat.Host.Runtime;

public sealed class HostInMemoryHeldSynapses(TimeProvider? clock = null) : IHeldSynapses, IHeldSynapseRecorder
{
    private const int MaxBufferedSignals = 4096;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ConcurrentDictionary<BrainId, BrainHeldBuffer> _buffers = new();

    public void Record(BrainId brainId, Impulse<Signal> impulse)
    {
        var publisher = impulse.Source ?? new NeuronId(brainId, "brain", "engine");
        var alias = SignalAliases.Of(impulse.Signal.GetType());
        var json = RuntimeProtocol.SerializeToUtf8Bytes(impulse.Signal, impulse.Signal.GetType());
        _buffers.GetOrAdd(brainId, _ => new BrainHeldBuffer(_clock)).Append(publisher, alias, json);
    }

    public Task Hold(HeldStream stream, long from, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ct.ThrowIfCancellationRequested();
        _buffers.GetOrAdd(stream.Subscriber.Brain, _ => new BrainHeldBuffer(_clock)).Hold(stream, from);
        return Task.CompletedTask;
    }

    public Task<HeldPage> Read(HeldStream stream, long after, int limit, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ct.ThrowIfCancellationRequested();
        var buf = _buffers.GetOrAdd(stream.Subscriber.Brain, _ => new BrainHeldBuffer(_clock));
        return Task.FromResult(buf.Read(stream, after, limit));
    }

    public Task Advance(HeldStream stream, long position, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ct.ThrowIfCancellationRequested();
        _buffers.GetOrAdd(stream.Subscriber.Brain, _ => new BrainHeldBuffer(_clock)).Advance(stream.Subscriber, position);
        return Task.CompletedTask;
    }

    public Task Arrival(HeldStream stream, long after, TimeSpan wait, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var buf = _buffers.GetOrAdd(stream.Subscriber.Brain, _ => new BrainHeldBuffer(_clock));
        return buf.WaitForArrivalAsync(after, wait, ct);
    }

    public Task<IReadOnlyList<HeldSynapseSummary>> List(BrainId brain, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(_buffers.TryGetValue(brain, out var buf) ? buf.List() : []);
    }

    public Task Release(NeuronId subscriber, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (_buffers.TryGetValue(subscriber.Brain, out var buf)) { buf.Release(subscriber); }
        return Task.CompletedTask;
    }

    private sealed class BrainHeldBuffer(TimeProvider clock)
    {
        private readonly Lock _gate = new();
        private readonly List<HeldSignal> _signals = [];
        private readonly Dictionary<NeuronId, SubscriberEntry> _subscribers = [];
        private TaskCompletionSource _arrival = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private long _head;

        public void Append(NeuronId publisher, string alias, byte[] json)
        {
            TaskCompletionSource wake;
            lock (_gate)
            {
                var pos = ++_head;
                _signals.Add(new HeldSignal(pos, publisher, alias, json));
                if (_signals.Count > MaxBufferedSignals)
                {
                    _signals.RemoveRange(0, _signals.Count - MaxBufferedSignals);
                }

                wake = _arrival;
                _arrival = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            _ = wake.TrySetResult();
        }

        public void Hold(HeldStream stream, long from)
        {
            lock (_gate)
            {
                var now = clock.GetUtcNow();
                _subscribers[stream.Subscriber] = _subscribers.TryGetValue(stream.Subscriber, out var entry)
                    ? entry with { Stream = stream, LastActiveAt = now }
                    : new SubscriberEntry(stream, Math.Max(0, from), now);
            }
        }

        public HeldPage Read(HeldStream stream, long after, int limit)
        {
            lock (_gate)
            {
                var cursor = _subscribers.TryGetValue(stream.Subscriber, out var sub) ? sub.Cursor : 0;
                var start = Math.Max(after, cursor);
                var floor = _signals.Count > 0 ? _signals[0].Position - 1 : _head;
                var clamp = Math.Clamp(limit, 1, 256);
                var aliasSet = stream.Aliases.Count > 0 ? new HashSet<string>(stream.Aliases, StringComparer.OrdinalIgnoreCase) : null;
                var matched = new List<HeldSignal>();
                var readPos = start;
                var more = false;

                for (var i = 0; i < _signals.Count; i++)
                {
                    var item = _signals[i];
                    if (item.Position <= start) { continue; }
                    if (stream.Source is { } src && item.Publisher != src) { readPos = item.Position; continue; }
                    if (aliasSet is not null && !aliasSet.Contains("*") && !aliasSet.Contains(item.Alias)) { readPos = item.Position; continue; }

                    if (matched.Count >= clamp)
                    {
                        more = true;
                        break;
                    }

                    matched.Add(item);
                    readPos = item.Position;
                }

                if (!more && _head > readPos && matched.Count == 0)
                {
                    readPos = _head;
                }

                return new HeldPage(cursor, start, Math.Min(floor, start), readPos, more, matched);
            }
        }

        public void Advance(NeuronId subscriber, long position)
        {
            lock (_gate)
            {
                if (_subscribers.TryGetValue(subscriber, out var entry) && position > entry.Cursor)
                {
                    _subscribers[subscriber] = entry with { Cursor = position, LastActiveAt = clock.GetUtcNow() };
                }
            }
        }

        public async Task WaitForArrivalAsync(long after, TimeSpan wait, CancellationToken ct)
        {
            Task waitTask;
            lock (_gate)
            {
                if (_head > after) { return; }
                waitTask = _arrival.Task;
            }

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var delay = Task.Delay(wait > TimeSpan.Zero ? wait : TimeSpan.FromMilliseconds(250), linked.Token);
            var completed = await Task.WhenAny(waitTask, delay).ConfigureAwait(false);
            if (completed == waitTask) { await linked.CancelAsync().ConfigureAwait(false); }
            ct.ThrowIfCancellationRequested();
        }

        public IReadOnlyList<HeldSynapseSummary> List()
        {
            lock (_gate)
            {
                return [.. _subscribers.Values.Select(e => new HeldSynapseSummary(
                    e.Stream.Subscriber,
                    e.Stream.Source,
                    [.. e.Stream.Aliases],
                    e.Cursor,
                    _head,
                    e.LastActiveAt,
                    "active"))];
            }
        }

        public void Release(NeuronId subscriber)
        {
            lock (_gate) { _ = _subscribers.Remove(subscriber); }
        }

        private sealed record SubscriberEntry(HeldStream Stream, long Cursor, DateTimeOffset LastActiveAt);
    }
}
