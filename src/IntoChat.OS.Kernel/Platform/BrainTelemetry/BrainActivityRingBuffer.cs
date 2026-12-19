using DigitalBrain;
using DigitalBrain.Kernel;

namespace IntoChat.OS.Kernel.Platform.BrainTelemetry;

internal sealed class BrainActivityRingBuffer
{
    private const int RingCapacity = 8192;
    private const int MaxObservedEdges = 1024;
    private const int MaxObservedNeurons = 1024;

    private readonly record struct ObservedCallEdgeKey(NeuronId Source, NeuronId Target, string Contract);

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
            if (_count < RingCapacity) { _count++; }
            RecordTargetNeuron(activity, nowMs);
            RecordSourceAndEdge(activity, nowMs);
        }
    }

    private void RecordTargetNeuron(in BrainActivityEvent activity, long nowMs)
    {
        if (!_neurons.ContainsKey(activity.TargetNeuron) && _neurons.Count < MaxObservedNeurons)
        {
            _topologyVersion++;
        }

        if (_neurons.Count < MaxObservedNeurons || _neurons.ContainsKey(activity.TargetNeuron))
        {
            _neurons[activity.TargetNeuron] = (activity.ContractOrSignal, nowMs);
        }
    }

    private void RecordSourceAndEdge(in BrainActivityEvent activity, long nowMs)
    {
        if (activity.SourceNeuron is not { } src)
        {
            return;
        }

        if (!_neurons.ContainsKey(src) && _neurons.Count < MaxObservedNeurons)
        {
            _topologyVersion++;
            _neurons[src] = (src.Type, nowMs);
        }

        if (activity.Kind != BrainActivityKind.NeuronInvoke || src == activity.TargetNeuron)
        {
            return;
        }

        var edgeKey = new ObservedCallEdgeKey(src, activity.TargetNeuron, activity.ContractOrSignal);
        if (_edges.ContainsKey(edgeKey))
        {
            _edges[edgeKey] = nowMs;
        }
        else if (_edges.Count < MaxObservedEdges)
        {
            _edges[edgeKey] = nowMs;
            _topologyVersion++;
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
            var result = CollectTraceEntries(cutoff, traceId, elementId, hasTrace, hasElement);
            if (!hasTrace && result.Count > 64)
            {
                result.RemoveRange(0, result.Count - 64);
            }

            return result;
        }
    }

    private List<BrainActivityEvent> CollectTraceEntries(
        DateTimeOffset cutoff,
        string? traceId,
        string? elementId,
        bool hasTrace,
        bool hasElement)
    {
        var result = new List<BrainActivityEvent>(64);
        var start = _count < RingCapacity ? 0 : _head;
        for (var i = 0; i < _count; i++)
        {
            var item = _ring[(start + i) % RingCapacity];
            if (item.Timestamp < cutoff) { continue; }
            if (MatchesTraceFilter(in item, traceId, elementId, hasTrace, hasElement))
            {
                result.Add(item);
            }
        }

        return result;
    }

    private static bool MatchesTraceFilter(
        in BrainActivityEvent item,
        string? traceId,
        string? elementId,
        bool hasTrace,
        bool hasElement)
    {
        if (hasTrace)
        {
            return string.Equals(item.TraceId, traceId, StringComparison.Ordinal);
        }

        return hasElement && (string.Equals(item.TargetNeuron.ToString(), elementId, StringComparison.Ordinal)
            || (item.SourceNeuron is { } src && string.Equals(src.ToString(), elementId, StringComparison.Ordinal)));
    }

    public ObservedCallEdge[] SnapshotObservedEdges()
    {
        lock (_gate)
        {
            if (_edges.Count == 0) { return []; }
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
            if (_neurons.Count == 0) { return []; }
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
                if (item.Timestamp < cutoff) { continue; }
                _ = active.Add(item.TargetNeuron.ToString());
                if (item.SourceNeuron is { } src)
                {
                    _ = active.Add(src.ToString());
                }
            }
        }

        return active;
    }
}
