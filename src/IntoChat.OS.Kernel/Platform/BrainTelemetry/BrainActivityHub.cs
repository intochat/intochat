using System.Globalization;
using System.Threading.Channels;
using DigitalBrain;
using DigitalBrain.Caching;
using DigitalBrain.Kernel;
using IntoChat.OS.Kernel.Platform.Proto;

namespace IntoChat.OS.Kernel.Platform.BrainTelemetry;

public readonly record struct ObservedCallEdge(
    NeuronId Source,
    NeuronId Target,
    string Contract,
    long LastSeenMs);

public readonly record struct ObservedActiveNeuron(
    NeuronId Id,
    string Contract,
    long LastSeenMs);

public sealed class BrainActivityHub(TimeProvider? time = null) : IBrainActivityTap
{
    public const int MaxReplaySeconds = 30;
    public const int WatcherChannelCapacity = 8192;
    public static readonly TimeSpan MicroBatchWindow = TimeSpan.FromMilliseconds(16);

    private const int BrainCacheCapacity = 256;
    private static readonly TimeSpan ReplayRetention = TimeSpan.FromSeconds(MaxReplaySeconds);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly BoundedCache<string, BrainActivityRingBuffer> _brains = new(BrainCacheCapacity, StringComparer.Ordinal);
    private readonly Lock _brainsGate = new();
    private readonly Lock _watcherGate = new();
    private WatcherSubscription[] _watchers = [];
    private int _activeWatchers;
    private long _flightSequence;

    public bool IsEnabled => true;

    public void Record(in BrainActivityEvent activity)
    {
        var brainId = activity.BrainId.Value;
        if (string.IsNullOrEmpty(brainId))
        {
            return;
        }

        var now = _time.GetUtcNow();
        var stored = activity.Timestamp == default ? activity with { Timestamp = now } : activity;
        GetOrCreateBuffer(brainId).Record(in stored, now);

        if (Volatile.Read(ref _activeWatchers) == 0)
        {
            return;
        }

        foreach (var watcher in Volatile.Read(ref _watchers))
        {
            if (string.Equals(watcher.BrainId, brainId, StringComparison.Ordinal))
            {
                _ = watcher.Channel.Writer.TryWrite(stored);
            }
        }
    }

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
            _ = Interlocked.Increment(ref _activeWatchers);
        }

        return subscription;
    }

    public IReadOnlyList<BrainActivityEvent> GetReplay(string brainId, int replaySeconds)
    {
        if (string.IsNullOrWhiteSpace(brainId) || replaySeconds <= 0 || !_brains.TryGet(brainId, out var buffer))
        {
            return [];
        }

        var clamped = Math.Clamp(replaySeconds, 1, MaxReplaySeconds);
        return buffer.SnapshotSince(_time.GetUtcNow() - TimeSpan.FromSeconds(clamped));
    }

    public IReadOnlyList<BrainActivityEvent> GetTraceChain(string brainId, string? traceId, string? elementId = null)
        => !string.IsNullOrWhiteSpace(brainId) && _brains.TryGet(brainId, out var buffer)
            ? buffer.SnapshotTrace(_time.GetUtcNow() - ReplayRetention, traceId, elementId)
            : [];

    public IReadOnlyList<ObservedCallEdge> GetObservedEdges(string brainId)
        => !string.IsNullOrWhiteSpace(brainId) && _brains.TryGet(brainId, out var buffer)
            ? buffer.SnapshotObservedEdges()
            : [];

    public IReadOnlyList<ObservedActiveNeuron> GetObservedNeurons(string brainId)
        => !string.IsNullOrWhiteSpace(brainId) && _brains.TryGet(brainId, out var buffer)
            ? buffer.SnapshotObservedNeurons()
            : [];

    public HashSet<string> GetRecentlyActiveNodeIds(string brainId, TimeSpan window)
        => !string.IsNullOrWhiteSpace(brainId) && _brains.TryGet(brainId, out var buffer)
            ? buffer.SnapshotActiveNodeIds(_time.GetUtcNow() - window)
            : new HashSet<string>(StringComparer.Ordinal);

    public long GetTopologyVersion(string brainId)
        => !string.IsNullOrWhiteSpace(brainId) && _brains.TryGet(brainId, out var buffer)
            ? buffer.TopologyVersion
            : 0;

    public SignalFlightBatchProto ToFlightBatchProto(IReadOnlyList<BrainActivityEvent> events)
    {
        var batch = new SignalFlightBatchProto { ServerTimeMs = _time.GetUtcNow().ToUnixTimeMilliseconds() };
        for (var i = 0; i < events.Count; i++)
        {
            batch.Flights.Add(ToFlightProto(events[i]));
        }

        return batch;
    }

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
        return dot >= 0 && dot < contractOrSignal.Length - 1 ? contractOrSignal[(dot + 1)..] : contractOrSignal;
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
            if (index < 0) { return; }

            var next = current.Length == 1 ? [] : new WatcherSubscription[current.Length - 1];
            if (index > 0) { Array.Copy(current, 0, next, 0, index); }
            if (index < current.Length - 1) { Array.Copy(current, index + 1, next, index, current.Length - index - 1); }
            Volatile.Write(ref _watchers, next);
            _ = Interlocked.Decrement(ref _activeWatchers);
        }

        _ = entry.Channel.Writer.TryComplete();
    }

    private BrainActivityRingBuffer GetOrCreateBuffer(string brainId)
    {
        if (_brains.TryGet(brainId, out var existing)) { return existing; }
        lock (_brainsGate)
        {
            if (_brains.TryGet(brainId, out existing)) { return existing; }
            var created = new BrainActivityRingBuffer();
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
            { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = false });
            Entry = new WatcherSubscription(brainId, channel);
        }

        internal WatcherSubscription Entry { get; }
        public ChannelReader<BrainActivityEvent> Reader => Entry.Channel.Reader;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) { _hub.Unsubscribe(Entry); }
        }
    }
}
