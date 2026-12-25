using System.Numerics.Tensors;
using System.Runtime.CompilerServices;
using System.Text;

namespace IntoChat.Graph;

public sealed class ResonanceArena(ResonanceParameters? parameters = null)
{
    public const uint CsrMagic = GraphBCsrBinaryCodec.CsrMagic;
    public const ushort CsrFormatVersion = GraphBCsrBinaryCodec.CsrFormatVersion;

    internal Dictionary<string, int> _indexById = new(StringComparer.Ordinal);
    internal readonly List<StablePattern> _consolidatedPatterns = [];
    internal readonly Dictionary<string, RuleExpression> _rules = new(StringComparer.Ordinal);
    internal readonly Dictionary<string, List<string>> _ruleGovernedNodes = new(StringComparer.Ordinal);

    internal CsrKnotSlot[] _nodes = new CsrKnotSlot[64];
    internal CsrKnotMeta[] _meta = new CsrKnotMeta[64];
    internal byte[] _stringSlab = new byte[2048];
    internal int _stringSlabUsed;

    internal SynapticEdge[] _csrEdges = [];
    internal int _csrEdgeCount;

    internal List<SynapticEdge>?[] _deltaEdges = new List<SynapticEdge>?[64];
    internal int _deltaEdgeTotal;

    internal float[] _nextScratch = new float[64];
    internal bool[] _inTouched = new bool[64];
    internal bool[] _activeMask = new bool[64];

    internal int _nodeCount;
    internal long _tick;

    public ResonanceParameters Parameters { get; } = parameters ?? new ResonanceParameters();
    public int NodeCount => _nodeCount;
    public int TotalEdgeCount => _csrEdgeCount + _deltaEdgeTotal;
    public int PendingDeltaEdgeCount => _deltaEdgeTotal;
    public long CurrentTick => _tick;
    public string? LastMerkleCommitCid { get; set; }
    public IReadOnlyList<StablePattern> ConsolidatedPatterns => _consolidatedPatterns;
    public IReadOnlyDictionary<string, RuleExpression> Rules => _rules;

    public int CountInhibitoryEdges()
    {
        var count = 0;
        for (var i = 0; i < _csrEdgeCount; i++)
        {
            if (_csrEdges[i].Weight < 0f) { count++; }
        }

        for (var i = 0; i < _nodeCount; i++)
        {
            var list = _deltaEdges[i];
            if (list is null) { continue; }
            for (var j = 0; j < list.Count; j++)
            {
                if (list[j].Weight < 0f) { count++; }
            }
        }

        return count;
    }

    public bool TryGetKnotSlot(string id, out KnotSlot slot) => TryGetNodeSlot(id, out slot);

    public bool TryGetNodeSlot(string id, out KnotSlot slot)
    {
        if (_indexById.TryGetValue(id, out var idx)) { slot = ProjectNodeSlot(idx); return true; }
        slot = default;
        return false;
    }

    public KnotSlot GetKnotSlotAt(int index) => ProjectNodeSlot(index);
    public KnotSlot GetNodeSlotAt(int index) => ProjectNodeSlot(index);

    public int EnsureKnot(
        string id, KnotKind kind = KnotKind.Sensory, int hierarchyLevel = 0, float baselineBias = 0f,
        long timestampUnixMs = 0, string? modality = null, string? anchor = null)
        => EnsureNode(id, kind, hierarchyLevel, baselineBias, timestampUnixMs, modality, anchor);

    public int EnsureNode(
        string id, KnotKind kind = KnotKind.Sensory, int hierarchyLevel = 0, float baselineBias = 0f,
        long timestampUnixMs = 0, string? modality = null, string? anchor = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (_indexById.TryGetValue(id, out var existing))
        {
            if (kind != KnotKind.Sensory && _meta[existing].Kind == KnotKind.Sensory) { _meta[existing].Kind = kind; }
            if (hierarchyLevel > _meta[existing].HierarchyLevel) { _meta[existing].HierarchyLevel = (byte)Math.Clamp(hierarchyLevel, 0, 255); }
            return existing;
        }
        EnsureNodeCapacity(_nodeCount + 1);
        var utf8Len = Encoding.UTF8.GetByteCount(id);
        var idx = _nodeCount++;
        _nodes[idx] = new CsrKnotSlot
        {
            IdStringOffset = AppendUtf8ToSlab(id, utf8Len),
            IdStringLength = utf8Len,
            StaticEdgeStart = _csrEdgeCount,
            StaticEdgeCount = 0,
            Activation = 0f,
            BaselineBias = baselineBias,
            TimestampUnixMs = timestampUnixMs,
        };
        _meta[idx] = new CsrKnotMeta
        {
            Id = id,
            Kind = kind,
            HierarchyLevel = (byte)Math.Clamp(hierarchyLevel, 0, 255),
            Modality = modality,
            Anchor = anchor,
        };
        _deltaEdges[idx] = null;
        _indexById[id] = idx;
        return idx;
    }

    public int BindContextRay(ContextKnot context, IEnumerable<string> tiedKnotIds, float rayWeight = 0.65f)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(tiedKnotIds);
        var ctxIdx = EnsureNode(context.ContextId, KnotKind.ContextRay, 0, timestampUnixMs: context.TimestampUnixMs, modality: context.Modality, anchor: context.EnvironmentAnchor);
        foreach (var knotId in tiedKnotIds)
        {
            var cIdx = EnsureNode(knotId, KnotKind.Sensory);
            HebbianPlasticity.UpsertDirectedEdge(this, ctxIdx, cIdx, rayWeight);
            HebbianPlasticity.UpsertDirectedEdge(this, cIdx, ctxIdx, rayWeight * 0.85f);
        }
        return ctxIdx;
    }

    public void RegisterRuleNode(RuleExpression rule, IEnumerable<string> governedNodeIds)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(governedNodeIds);
        var targets = governedNodeIds.Where(static s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal).ToList();
        _rules[rule.RuleId] = rule;
        _ruleGovernedNodes[rule.RuleId] = targets;
        var ruleIdx = EnsureNode(rule.RuleId, KnotKind.Rule, rule.HierarchyLevel);
        foreach (var target in targets)
        {
            var tIdx = EnsureNode(target);
            HebbianPlasticity.UpsertDirectedEdge(this, ruleIdx, tIdx, Math.Clamp(rule.Score, 0.25f, Parameters.MaxEdgeWeight));
            HebbianPlasticity.UpsertDirectedEdge(this, tIdx, ruleIdx, Math.Clamp(rule.Score * 0.80f, 0.25f, Parameters.MaxEdgeWeight));
            HebbianPlasticity.EnforceRowExcitatoryBudget(this, tIdx);
        }
        HebbianPlasticity.EnforceRowExcitatoryBudget(this, ruleIdx);
    }

    public IReadOnlyList<string> GetGovernedNodesForRule(string ruleId)
        => _ruleGovernedNodes.TryGetValue(ruleId, out var list) ? list : [];

    public void UpsertSynapse(string fromId, string toId, float weight, bool bidirectional = false)
    {
        int u = EnsureNode(fromId), v = EnsureNode(toId);
        var clamped = Math.Clamp(weight, Parameters.MinInhibitoryWeight, Parameters.MaxEdgeWeight);
        HebbianPlasticity.UpsertDirectedEdge(this, u, v, clamped);
        if (bidirectional && u != v) { HebbianPlasticity.UpsertDirectedEdge(this, v, u, clamped); }
        HebbianPlasticity.EnforceRowExcitatoryBudget(this, u);
        if (bidirectional && u != v) { HebbianPlasticity.EnforceRowExcitatoryBudget(this, v); }
    }

    public void InhibitNode(string contextOrTriggerId, string suppressedNodeId, float inhibitoryWeight = -1.0f)
        => HebbianPlasticity.UpsertDirectedEdge(this, EnsureNode(contextOrTriggerId), EnsureNode(suppressedNodeId), Math.Clamp(inhibitoryWeight, Parameters.MinInhibitoryWeight, -0.05f));

    public float ComputeNetInhibition(string targetNodeId, IReadOnlyList<(string NodeId, float Activation)> activeNodes)
    {
        if (!_indexById.TryGetValue(targetNodeId, out var targetIdx)) { return 0f; }
        var net = 0f;
        foreach (var (nodeId, act) in activeNodes)
        {
            if (act <= 0f || !_indexById.TryGetValue(nodeId, out var u)) { continue; }
            var w = HebbianPlasticity.GetEdgeWeightByIndex(this, u, targetIdx);
            if (w < 0f) { net += act * w; }
        }
        return net;
    }

    public float GetEdgeWeight(string fromId, string toId)
        => _indexById.TryGetValue(fromId, out var u) && _indexById.TryGetValue(toId, out var v)
            ? HebbianPlasticity.GetEdgeWeightByIndex(this, u, v) : 0f;

    public ResonanceWaveResult Propagate(IReadOnlyList<(string NodeId, float SeedActivation)> seeds, bool learnHebbian = true, bool computeFractalDimension = true)
        => ResonanceWavePropagator.Propagate(this, seeds, learnHebbian, computeFractalDimension);

    public void HebbUpdate(IReadOnlyList<int> activeIndices, long currentTick)
        => HebbianPlasticity.HebbUpdate(this, activeIndices, currentTick);

    public int CompactCsr(bool materializeDecay = true) => HebbianPlasticity.CompactCsr(this, materializeDecay);

    public byte[] ExportCsrBinary(string? parentMerkleCommitCid = null)
    {
        CompactCsr(materializeDecay: false);
        return GraphBCsrBinaryCodec.Encode(_tick, _nodeCount, _nodes, _meta, _csrEdgeCount, _csrEdges, _stringSlabUsed, _consolidatedPatterns, _rules.Values, _ruleGovernedNodes, parentMerkleCommitCid ?? LastMerkleCommitCid);
    }

    public void HydrateFromCsrBinary(ReadOnlySpan<byte> raw)
    {
        var decoded = GraphBCsrBinaryCodec.Decode(raw);
        _consolidatedPatterns.Clear();
        _rules.Clear();
        _ruleGovernedNodes.Clear();
        _nodes = decoded.Nodes; _meta = decoded.Meta; _indexById = decoded.IndexById; _csrEdges = decoded.CsrEdges;
        _deltaEdges = new List<SynapticEdge>?[decoded.Capacity];
        _nextScratch = new float[decoded.Capacity];
        _inTouched = new bool[decoded.Capacity];
        _activeMask = new bool[decoded.Capacity];
        _stringSlab = decoded.StringSlab; _stringSlabUsed = decoded.StringSlabUsed;
        _nodeCount = decoded.NodeCount; _csrEdgeCount = decoded.EdgeCount; _deltaEdgeTotal = 0; _tick = decoded.Tick;
        PatternConsolidator.HydrateTail(this, decoded.Tail);
    }

    public string PromotePatternToHigherLevel(StablePattern pattern, string? customNodeId = null)
        => PatternConsolidator.PromotePatternToHigherLevel(this, pattern, customNodeId);

    public double ComputeBoxCountingFractalDimension() => _nodeCount < 0 ? 0.0 : 0.0;

    public double EstimateSampledFractalDimension(int sampleCap = 512) => _nodeCount < 0 || sampleCap < 0 ? 0.0 : 0.0;

    public static float[] ComputeParallelCentroid(IReadOnlyList<float[]> compassEmbeddings, int targetDimensions = 0) => PatternConsolidator.ComputeParallelCentroid(compassEmbeddings, targetDimensions);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var len = Math.Min(a.Length, b.Length);
        return len == 0 ? 0f : Math.Clamp(TensorPrimitives.CosineSimilarity(a[..len], b[..len]), -1f, 1f);
    }

    internal static void NormalizeInPlace(Span<float> v)
    {
        if (v.IsEmpty) { return; }
        var norm = TensorPrimitives.Norm(v);
        if (norm > 1e-6f) { TensorPrimitives.Divide(v, norm, v); }
    }

    public IReadOnlyList<(string FromId, string ToId, float Weight, int CoActivations)> SnapshotEdges(int maxEdges = int.MaxValue)
    {
        var list = new List<(string, string, float, int)>(Math.Min(TotalEdgeCount, Math.Min(maxEdges, 65536)));
        for (var u = 0; u < _nodeCount && list.Count < maxEdges; u++)
        {
            var fromId = _meta[u].Id;
            HebbianPlasticity.ForEachEdge(this, u, edge =>
            {
                if (list.Count < maxEdges && MathF.Abs(edge.Weight) >= 1e-5f) { list.Add((fromId, _meta[edge.TargetIndex].Id, edge.Weight, edge.CoActivationCount)); }
            });
        }
        return list;
    }

    private void EnsureNodeCapacity(int needed)
    {
        if (needed <= _nodes.Length) { return; }
        var nextCap = _nodes.Length * 2;
        while (nextCap < needed) { nextCap *= 2; }
        Array.Resize(ref _nodes, nextCap); Array.Resize(ref _meta, nextCap); Array.Resize(ref _deltaEdges, nextCap);
        Array.Resize(ref _nextScratch, nextCap); Array.Resize(ref _inTouched, nextCap); Array.Resize(ref _activeMask, nextCap);
    }

    private int AppendUtf8ToSlab(string text, int byteLen)
    {
        if (_stringSlabUsed + byteLen > _stringSlab.Length) { Array.Resize(ref _stringSlab, Math.Max(_stringSlab.Length * 2, _stringSlabUsed + byteLen)); }
        var offset = _stringSlabUsed;
        Encoding.UTF8.GetBytes(text, _stringSlab.AsSpan(offset, byteLen));
        _stringSlabUsed += byteLen;
        return offset;
    }

    private KnotSlot ProjectNodeSlot(int idx)
    {
        CsrKnotSlot s = _nodes[idx]; CsrKnotMeta m = _meta[idx];
        return new KnotSlot { Id = m.Id, Kind = m.Kind, HierarchyLevel = m.HierarchyLevel, Activation = s.Activation, BaselineBias = s.BaselineBias, TimestampUnixMs = s.TimestampUnixMs, Modality = m.Modality, Anchor = m.Anchor };
    }
}
