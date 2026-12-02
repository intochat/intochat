using System.Globalization;
using System.Threading.Channels;
using DigitalBrain;
using DigitalBrain.Caching;
using DigitalBrain.Kernel;
using IntoChat.OS.Kernel.Platform.Proto;

namespace IntoChat.OS.Kernel.Platform.BrainTelemetry;

/// <summary>Observed runtime <c>Brain.Get&lt;T&gt;</c> invocation edge recorded by <see cref="BrainActivityHub"/>.</summary>
public readonly record struct ObservedCallEdge(
    NeuronId Source,
    NeuronId Target,
    string Contract,
    long LastSeenMs);

/// <summary>Observed active neuron recorded from live runtime telemetry.</summary>
public readonly record struct ObservedActiveNeuron(
    NeuronId Id,
    string Contract,
    long LastSeenMs);

/// <summary>
/// High-throughput <see cref="IBrainActivityTap"/> hub that maintains a bounded 30-second per-brain
/// replay ring buffer for timeline scrubbing and causal-chain inspection while fast-gating live
/// subscriber fan-out via <see cref="Volatile.Read(ref int)"/> when no 3D brain watchers are attached.
/// </summary>
public sealed class BrainActivityHub(TimeProvider? time = null) : IBrainActivityTap
{
    public const int MaxReplaySeconds = 30;
    public const int WatcherChannelCapacity = 8192;
    public static readonly TimeSpan MicroBatchWindow = TimeSpan.FromMilliseconds(16);

    private const int BrainCacheCapacity = 256;
    private const int RingCapacity = 8192;
    private const int MaxObservedEdges = 1024;
    private const int MaxObservedNeurons = 1024;
    private static readonly TimeSpan ReplayRetention = TimeSpan.FromSeconds(MaxReplaySeconds);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly BoundedCache<string, BrainRingBuffer> _brains = new(BrainCacheCapacity, StringComparer.Ordinal);
    private readonly Lock _brainsGate = new();
    private readonly Lock _watcherGate = new();
    private WatcherSubscription[] _watchers = [];
    private int _activeWatchers;
    private long _flightSequence;

    /// <inheritdoc />
    public bool IsEnabled => true;

    /// <inheritdoc />
    public void Record(in BrainActivityEvent activity)
    {
        var brainId = activity.BrainId.Value;
        if (string.IsNullOrEmpty(brainId))
        {
            return;
        }

        var now = _time.GetUtcNow();
        var stored = activity.Timestamp == default ? activity with { Timestamp = now } : activity;
        var buffer = GetOrCreateBuffer(brainId);
        buffer.Record(in stored, now);

        if (Volatile.Read(ref _activeWatchers) == 0)
        {
            return;
        }

        var watchers = Volatile.Read(ref _watchers);
        for (var i = 0; i < watchers.Length; i++)
        {
            var watcher = watchers[i];
            if (string.Equals(watcher.BrainId, brainId, StringComparison.Ordinal))
            {
                watcher.Channel.Writer.TryWrite(stored);
            }
        }
    }

    /// <summary>Opens a bounded live activity subscription for <paramref name="brainId"/>.</summary>
    public ActivitySubscription Subscribe(string brainId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        var subscription = new ActivitySubscription(this, brainId);
        lock (_watcherGate)
        {
            var current = _watchers;
            var next = new WatcherSubscription[current.Length + 1];
            Array.Copy(current, next, current.Length);
            next[current.Length] = subscription.Entry;
            Volatile.Write(ref _watchers, next);
            Interlocked.Increment(ref _activeWatchers);
        }
        return subscription;
    }

    /// <summary>Returns chronological events from the last <paramref name="replaySeconds"/> seconds (capped at 30s).</summary>
    public IReadOnlyList<BrainActivityEvent> GetReplay(string brainId, int replaySeconds)
    {
        if (string.IsNullOrWhiteSpace(brainId) || replaySeconds <= 0)
        {
            return [];
        }

        if (!_brains.TryGet(brainId, out var buffer))
        {
            return [];
        }

        var clamped = Math.Clamp(replaySeconds, 1, MaxReplaySeconds);
        var cutoff = _time.GetUtcNow() - TimeSpan.FromSeconds(clamped);
        return buffer.SnapshotSince(cutoff);
    }

    /// <summary>Returns chronological causal hops for <paramref name="traceId"/> or matching <paramref name="elementId"/>.</summary>
    public IReadOnlyList<BrainActivityEvent> GetTraceChain(string brainId, string? traceId, string? elementId = null)
    {
        if (string.IsNullOrWhiteSpace(brainId) || !_brains.TryGet(brainId, out var buffer))
        {
            return [];
        }

        var cutoff = _time.GetUtcNow() - ReplayRetention;
        return buffer.SnapshotTrace(cutoff, traceId, elementId);
    }

    /// <summary>Returns observed runtime <c>Brain.Get&lt;T&gt;</c> call edges for <paramref name="brainId"/>.</summary>
    public IReadOnlyList<ObservedCallEdge> GetObservedEdges(string brainId)
        => !string.IsNullOrWhiteSpace(brainId) && _brains.TryGet(brainId, out var buffer)
            ? buffer.SnapshotObservedEdges()
            : [];

    /// <summary>Returns observed runtime neurons recorded for <paramref name="brainId"/>.</summary>
    public IReadOnlyList<ObservedActiveNeuron> GetObservedNeurons(string brainId)
        => !string.IsNullOrWhiteSpace(brainId) && _brains.TryGet(brainId, out var buffer)
            ? buffer.SnapshotObservedNeurons()
            : [];

    /// <summary>Returns node ids active within <paramref name="window"/>.</summary>
    public HashSet<string> GetRecentlyActiveNodeIds(string brainId, TimeSpan window)
    {
        if (string.IsNullOrWhiteSpace(brainId) || !_brains.TryGet(brainId, out var buffer))
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        return buffer.SnapshotActiveNodeIds(_time.GetUtcNow() - window);
    }

    /// <summary>Monotonic per-brain version incremented whenever dynamic edges or neurons are discovered.</summary>
    public long GetTopologyVersion(string brainId)
        => !string.IsNullOrWhiteSpace(brainId) && _brains.TryGet(brainId, out var buffer)
            ? buffer.TopologyVersion
            : 0;

    /// <summary>Converts a batch of runtime events into a <see cref="SignalFlightBatchProto"/>.</summary>
    public SignalFlightBatchProto ToFlightBatchProto(IReadOnlyList<BrainActivityEvent> events)
    {
        var nowMs = _time.GetUtcNow().ToUnixTimeMilliseconds();
        var batch = new SignalFlightBatchProto { ServerTimeMs = nowMs };
        for (var i = 0; i < events.Count; i++)
        {
            batch.Flights.Add(ToFlightProto(events[i]));
        }
        return batch;
    }

    /// <summary>Converts one <see cref="BrainActivityEvent"/> into a <see cref="SignalFlightProto"/>.</summary>
    public SignalFlightProto ToFlightProto(in BrainActivityEvent activity)
    {
        var seq = Interlocked.Increment(ref _flightSequence);
        var tsMs = activity.Timestamp.ToUnixTimeMilliseconds();
        return new SignalFlightProto
        {
            Id = string.Create(CultureInfo.InvariantCulture, $"f:{tsMs}:{seq}"),
            Kind = FormatKind(activity.Kind),
            SourceId = activity.SourceNeuron?.ToString() ?? string.Empty,
            TargetId = activity.TargetNeuron.ToString(),
            Label = FormatLabel(activity.ContractOrSignal, activity.Method),
            TraceId = activity.TraceId ?? string.Empty,
            DurationUs = activity.DurationUs,
            IsError = activity.IsError,
            TimestampMs = tsMs,
        };
    }

    internal static string FormatKind(BrainActivityKind kind) => kind switch
    {
        BrainActivityKind.NeuronInvoke => "neuron_invoke",
        BrainActivityKind.SignalPublished => "signal_published",
        BrainActivityKind.SignalDelivered => "signal_delivered",
        BrainActivityKind.MemoryRead => "memory_read",
        BrainActivityKind.MemoryWrite => "memory_write",
        BrainActivityKind.ConfirmationGate => "confirmation_gate",
        BrainActivityKind.Fault => "fault",
        _ => "unknown",
    };

    internal static string ShortContractName(string contractOrSignal)
    {
        if (string.IsNullOrEmpty(contractOrSignal))
        {
            return string.Empty;
        }

        var dot = contractOrSignal.LastIndexOf('.');
        return dot >= 0 && dot < contractOrSignal.Length - 1
            ? contractOrSignal[(dot + 1)..]
            : contractOrSignal;
    }

    internal static string FormatLabel(string contractOrSignal, string? method)
    {
        var baseName = contractOrSignal.Contains('.') && char.IsUpper(contractOrSignal[0])
            ? ShortContractName(contractOrSignal)
            : contractOrSignal;
        return string.IsNullOrWhiteSpace(method) ? baseName : $"{baseName}.{method}";
    }

    private void Unsubscribe(WatcherSubscription entry)
    {
        lock (_watcherGate)
        {
            var current = _watchers;
            var index = Array.IndexOf(current, entry);
            if (index < 0)
            {
                return;
            }

            var next = current.Length == 1 ? [] : new WatcherSubscription[current.Length - 1];
            if (index > 0)
            {
                Array.Copy(current, 0, next, 0, index);
            }
            if (index < current.Length - 1)
            {
                Array.Copy(current, index + 1, next, index, current.Length - index - 1);
            }

            Volatile.Write(ref _watchers, next);
            Interlocked.Decrement(ref _activeWatchers);
        }
        entry.Channel.Writer.TryComplete();
    }

    private BrainRingBuffer GetOrCreateBuffer(string brainId)
    {
        if (_brains.TryGet(brainId, out var existing))
        {
            return existing;
        }

        lock (_brainsGate)
        {
            if (_brains.TryGet(brainId, out existing))
            {
                return existing;
            }

            var created = new BrainRingBuffer();
            _brains.Set(brainId, created);
            return created;
        }
    }

    internal sealed class WatcherSubscription(string brainId, Channel<BrainActivityEvent> channel)
    {
        public string BrainId { get; } = brainId;
        public Channel<BrainActivityEvent> Channel { get; } = channel;
    }

    public sealed class ActivitySubscription : IDisposable
    {
        private readonly BrainActivityHub _hub;
        private int _disposed;

        internal ActivitySubscription(BrainActivityHub hub, string brainId)
        {
            _hub = hub;
            var channel = Channel.CreateBounded<BrainActivityEvent>(new BoundedChannelOptions(WatcherChannelCapacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false,
            });
            Entry = new WatcherSubscription(brainId, channel);
        }

        internal WatcherSubscription Entry { get; }

        public ChannelReader<BrainActivityEvent> Reader => Entry.Channel.Reader;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _hub.Unsubscribe(Entry);
            }
        }
    }

    private readonly record struct ObservedCallEdgeKey(NeuronId Source, NeuronId Target, string Contract);

    private sealed class BrainRingBuffer
    {
        private readonly BrainActivityEvent[] _ring = new BrainActivityEvent[RingCapacity];
        private readonly Dictionary<ObservedCallEdgeKey, long> _edges = new();
        private readonly Dictionary<NeuronId, (string Contract, long LastSeenMs)> _neurons = new();
        private readonly Lock _gate = new();
        private int _head;
        private int _count;
        private long _topologyVersion;

        public long TopologyVersion => Volatile.Read(ref _topologyVersion);

        public void Record(in BrainActivityEvent activity, DateTimeOffset now)
        {
            var nowMs = (activity.Timestamp == default ? now : activity.Timestamp).ToUnixTimeMilliseconds();
            lock (_gate)
            {
                _ring[_head] = activity;
                _head = (_head + 1) % RingCapacity;
                if (_count < RingCapacity)
                {
                    _count++;
                }

                if (!_neurons.TryGetValue(activity.TargetNeuron, out _) && _neurons.Count < MaxObservedNeurons)
                {
                    _topologyVersion++;
                }
                if (_neurons.Count < MaxObservedNeurons || _neurons.ContainsKey(activity.TargetNeuron))
                {
                    _neurons[activity.TargetNeuron] = (activity.ContractOrSignal, nowMs);
                }

                if (activity.SourceNeuron is { } src)
                {
                    if (!_neurons.ContainsKey(src) && _neurons.Count < MaxObservedNeurons)
                    {
                        _topologyVersion++;
                        _neurons[src] = (src.Type, nowMs);
                    }

                    if (activity.Kind == BrainActivityKind.NeuronInvoke && src != activity.TargetNeuron)
                    {
                        var edgeKey = new ObservedCallEdgeKey(src, activity.TargetNeuron, activity.ContractOrSignal);
                        if (!_edges.ContainsKey(edgeKey))
                        {
                            if (_edges.Count < MaxObservedEdges)
                            {
                                _edges[edgeKey] = nowMs;
                                _topologyVersion++;
                            }
                        }
                        else
                        {
                            _edges[edgeKey] = nowMs;
                        }
                    }
                }
            }
        }

        public List<BrainActivityEvent> SnapshotSince(DateTimeOffset cutoff)
        {
            lock (_gate)
            {
                var result = new List<BrainActivityEvent>(_count);
                var start = _count < RingCapacity ? 0 : _head;
                for (var i = 0; i < _count; i++)
                {
                    var item = _ring[(start + i) % RingCapacity];
                    if (item.Timestamp >= cutoff)
                    {
                        result.Add(item);
                    }
                }
                return result;
            }
        }

        public List<BrainActivityEvent> SnapshotTrace(DateTimeOffset cutoff, string? traceId, string? elementId)
        {
            var hasTrace = !string.IsNullOrWhiteSpace(traceId);
            var hasElement = !string.IsNullOrWhiteSpace(elementId);
            lock (_gate)
            {
                var result = new List<BrainActivityEvent>(64);
                var start = _count < RingCapacity ? 0 : _head;
                for (var i = 0; i < _count; i++)
                {
                    var item = _ring[(start + i) % RingCapacity];
                    if (item.Timestamp < cutoff)
                    {
                        continue;
                    }

                    if (hasTrace)
                    {
                        if (string.Equals(item.TraceId, traceId, StringComparison.Ordinal))
                        {
                            result.Add(item);
                        }
                    }
                    else if (hasElement)
                    {
                        if (string.Equals(item.TargetNeuron.ToString(), elementId, StringComparison.Ordinal)
                            || (item.SourceNeuron is { } src && string.Equals(src.ToString(), elementId, StringComparison.Ordinal)))
                        {
                            result.Add(item);
                        }
                    }
                }

                if (!hasTrace && result.Count > 64)
                {
                    result.RemoveRange(0, result.Count - 64);
                }

                return result;
            }
        }

        public ObservedCallEdge[] SnapshotObservedEdges()
        {
            lock (_gate)
            {
                if (_edges.Count == 0)
                {
                    return [];
                }

                var result = new ObservedCallEdge[_edges.Count];
                var i = 0;
                foreach (var (key, lastSeen) in _edges)
                {
                    result[i++] = new ObservedCallEdge(key.Source, key.Target, key.Contract, lastSeen);
                }
                return result;
            }
        }

        public ObservedActiveNeuron[] SnapshotObservedNeurons()
        {
            lock (_gate)
            {
                if (_neurons.Count == 0)
                {
                    return [];
                }

                var result = new ObservedActiveNeuron[_neurons.Count];
                var i = 0;
                foreach (var (id, info) in _neurons)
                {
                    result[i++] = new ObservedActiveNeuron(id, info.Contract, info.LastSeenMs);
                }
                return result;
            }
        }

        public HashSet<string> SnapshotActiveNodeIds(DateTimeOffset cutoff)
        {
            var active = new HashSet<string>(StringComparer.Ordinal);
            lock (_gate)
            {
                var start = _count < RingCapacity ? 0 : _head;
                for (var i = 0; i < _count; i++)
                {
                    var item = _ring[(start + i) % RingCapacity];
                    if (item.Timestamp < cutoff)
                    {
                        continue;
                    }

                    active.Add(item.TargetNeuron.ToString());
                    if (item.SourceNeuron is { } src)
                    {
                        active.Add(src.ToString());
                    }
                }
            }
            return active;
        }
    }
}
