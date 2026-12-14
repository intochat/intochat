using System.Runtime.CompilerServices;
using System.Text;

namespace DigitalBrain.Graph;

/// <summary>
/// Graph B Node-Based General Intelligence Core (Two-Tier Flat CSR + Lazy Tick-Delta Decay, <c>doc2 §2–3</c>):
/// <list type="bullet">
///   <item>Packed <see cref="CsrKnotSlot"/> (32 B) + <see cref="SynapticEdge"/> (16 B) static CSR slab + bounded delta overlay.</item>
///   <item>Strictly <c>O(|Frontier| * d_bar)</c> 3-hop sparse wave propagation (<see cref="Propagate"/>) with lazy exponential tick-delta decay.</item>
///   <item>Homeostatic anti-seizure Hebbian plasticity (<see cref="HebbUpdate"/>): co-activation strengthening, weight cap <c>w_max</c>, row budget <c>sum(w_ij) &lt;= C</c>, and non-destructive <c>-1.0f</c> inhibitory forgetting edges.</item>
///   <item>Pure math &amp; topology — binary serialization delegates to <see cref="GraphBCsrBinaryCodec"/> and fractal metrics to <see cref="FractalTopologyMetrics"/>.</item>
/// </list>
/// </summary>
public sealed class ResonanceArena
{
    public const uint CsrMagic = GraphBCsrBinaryCodec.CsrMagic;
    public const ushort CsrFormatVersion = GraphBCsrBinaryCodec.CsrFormatVersion;

    private Dictionary<string, int> _indexById = new(StringComparer.Ordinal);
    private readonly List<StablePattern> _consolidatedPatterns = [];
    private readonly Dictionary<string, RuleExpression> _rules = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _ruleGovernedNodes = new(StringComparer.Ordinal);

    private CsrKnotSlot[] _nodes = new CsrKnotSlot[64];
    private CsrKnotMeta[] _meta = new CsrKnotMeta[64];
    private byte[] _stringSlab = new byte[2048];
    private int _stringSlabUsed;

    private SynapticEdge[] _csrEdges = [];
    private int _csrEdgeCount;

    private List<SynapticEdge>?[] _deltaEdges = new List<SynapticEdge>?[64];
    private int _deltaEdgeTotal;

    private float[] _nextScratch = new float[64];
    private bool[] _inTouched = new bool[64];
    private bool[] _activeMask = new bool[64];

    private int _nodeCount;
    private long _tick;
    private string? _lastMerkleCommitCid;

    public ResonanceArena(ResonanceParameters? parameters = null)
    {
        Parameters = parameters ?? new ResonanceParameters();
    }

    public ResonanceParameters Parameters { get; }
    public int NodeCount => _nodeCount;
    public int TotalEdgeCount => _csrEdgeCount + _deltaEdgeTotal;
    public int PendingDeltaEdgeCount => _deltaEdgeTotal;
    public long CurrentTick => _tick;

    public string? LastMerkleCommitCid
    {
        get => _lastMerkleCommitCid;
        set => _lastMerkleCommitCid = value;
    }

    public IReadOnlyList<StablePattern> ConsolidatedPatterns => _consolidatedPatterns;
    public IReadOnlyDictionary<string, RuleExpression> Rules => _rules;

    public bool TryGetKnotSlot(string id, out KnotSlot slot) => TryGetNodeSlot(id, out slot);

    public bool TryGetNodeSlot(string id, out KnotSlot slot)
    {
        if (_indexById.TryGetValue(id, out var idx))
        {
            slot = ProjectNodeSlot(idx);
            return true;
        }

        slot = default;
        return false;
    }

    public KnotSlot GetKnotSlotAt(int index) => ProjectNodeSlot(index);

    public KnotSlot GetNodeSlotAt(int index) => ProjectNodeSlot(index);

    public int EnsureKnot(
        string id,
        KnotKind kind = KnotKind.Sensory,
        int hierarchyLevel = 0,
        float baselineBias = 0f,
        long timestampUnixMs = 0,
        string? modality = null,
        string? anchor = null)
        => EnsureNode(id, kind, hierarchyLevel, baselineBias, timestampUnixMs, modality, anchor);

    public int EnsureNode(
        string id,
        KnotKind kind = KnotKind.Sensory,
        int hierarchyLevel = 0,
        float baselineBias = 0f,
        long timestampUnixMs = 0,
        string? modality = null,
        string? anchor = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (_indexById.TryGetValue(id, out var existing))
        {
            if (kind != KnotKind.Sensory && _meta[existing].Kind == KnotKind.Sensory)
            {
                _meta[existing].Kind = kind;
            }

            if (hierarchyLevel > _meta[existing].HierarchyLevel)
            {
                _meta[existing].HierarchyLevel = (byte)Math.Clamp(hierarchyLevel, 0, 255);
            }

            return existing;
        }

        EnsureNodeCapacity(_nodeCount + 1);

        var utf8Len = Encoding.UTF8.GetByteCount(id);
        var strOffset = AppendUtf8ToSlab(id, utf8Len);
        var idx = _nodeCount++;
        _nodes[idx] = new CsrKnotSlot
        {
            IdStringOffset = strOffset,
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

        var ctxIdx = EnsureNode(
            context.ContextId,
            KnotKind.ContextRay,
            hierarchyLevel: 0,
            timestampUnixMs: context.TimestampUnixMs,
            modality: context.Modality,
            anchor: context.EnvironmentAnchor);

        foreach (var knotId in tiedKnotIds)
        {
            var cIdx = EnsureNode(knotId, KnotKind.Sensory);
            UpsertDirectedEdge(ctxIdx, cIdx, rayWeight);
            UpsertDirectedEdge(cIdx, ctxIdx, rayWeight * 0.85f);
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
            UpsertDirectedEdge(ruleIdx, tIdx, Math.Clamp(rule.Score, 0.25f, Parameters.MaxEdgeWeight));
            UpsertDirectedEdge(tIdx, ruleIdx, Math.Clamp(rule.Score * 0.80f, 0.25f, Parameters.MaxEdgeWeight));
            EnforceRowExcitatoryBudget(tIdx);
        }

        EnforceRowExcitatoryBudget(ruleIdx);
    }

    public IReadOnlyList<string> GetGovernedNodesForRule(string ruleId)
        => _ruleGovernedNodes.TryGetValue(ruleId, out var list) ? list : [];

    public void UpsertSynapse(string fromId, string toId, float weight, bool bidirectional = false)
    {
        var u = EnsureNode(fromId);
        var v = EnsureNode(toId);
        var clamped = Math.Clamp(weight, Parameters.MinInhibitoryWeight, Parameters.MaxEdgeWeight);
        UpsertDirectedEdge(u, v, clamped);
        if (bidirectional && u != v)
        {
            UpsertDirectedEdge(v, u, clamped);
        }

        EnforceRowExcitatoryBudget(u);
        if (bidirectional && u != v)
        {
            EnforceRowExcitatoryBudget(v);
        }
    }

    public void InhibitNode(string contextOrTriggerId, string suppressedNodeId, float inhibitoryWeight = -1.0f)
    {
        var u = EnsureNode(contextOrTriggerId);
        var v = EnsureNode(suppressedNodeId);
        var neg = Math.Clamp(inhibitoryWeight, Parameters.MinInhibitoryWeight, -0.05f);
        UpsertDirectedEdge(u, v, neg);
    }

    public float ComputeNetInhibition(string targetNodeId, IReadOnlyList<(string NodeId, float Activation)> activeNodes)
    {
        if (!_indexById.TryGetValue(targetNodeId, out var targetIdx))
        {
            return 0f;
        }

        var net = 0f;
        foreach (var (nodeId, act) in activeNodes)
        {
            if (act <= 0f || !_indexById.TryGetValue(nodeId, out var u))
            {
                continue;
            }

            var w = GetEdgeWeightByIndex(u, targetIdx);
            if (w < 0f)
            {
                net += act * w;
            }
        }

        return net;
    }

    public float GetEdgeWeight(string fromId, string toId)
        => _indexById.TryGetValue(fromId, out var u) && _indexById.TryGetValue(toId, out var v)
            ? GetEdgeWeightByIndex(u, v)
            : 0f;

    public ResonanceWaveResult Propagate(
        IReadOnlyList<(string NodeId, float SeedActivation)> seeds,
        bool learnHebbian = true,
        bool computeFractalDimension = true)
    {
        ArgumentNullException.ThrowIfNull(seeds);
        var currentTick = (int)Math.Min(++_tick, int.MaxValue);

        if (_nodeCount == 0 && seeds.Count == 0)
        {
            return new ResonanceWaveResult(_tick, [], [], 0, 0, 0);
        }

        foreach (var (id, act) in seeds)
        {
            if (act > 0f && !string.IsNullOrWhiteSpace(id))
            {
                _ = EnsureNode(id);
            }
        }

        for (var i = 0; i < _nodeCount; i++)
        {
            _nodes[i].Activation = 0f;
        }

        var frontier = new List<int>(seeds.Count);
        var globalInhibitors = new List<(int TargetIndex, float Penalty)>();

        foreach (var (id, act) in seeds)
        {
            if (act <= 0f || string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            var idx = _indexById[id];
            var clamped = Math.Clamp(act + _nodes[idx].BaselineBias, 0f, 1f);
            if (clamped >= Parameters.ActivationThreshold)
            {
                if (_nodes[idx].Activation == 0f)
                {
                    frontier.Add(idx);
                }

                _nodes[idx].Activation = Math.Max(_nodes[idx].Activation, clamped);
            }
        }

        var maxAllowedActive = ComputeSparseCap(_nodeCount, Parameters);
        TrimFrontierToTopK(frontier, maxAllowedActive);

        var touched = new List<int>(Math.Max(16, maxAllowedActive * 2));
        var prevTopSet = new HashSet<int>(frontier);
        var convergenceHops = 0;
        var decayKeep = Math.Clamp(1f - Parameters.PassiveDecayRate, 0.5f, 1f);

        for (var hop = 0; hop < Parameters.MaxHops && frontier.Count > 0; hop++)
        {
            convergenceHops = hop + 1;
            touched.Clear();
            globalInhibitors.Clear();
            Array.Clear(_inTouched, 0, _nodeCount);
            Array.Clear(_nextScratch, 0, _nodeCount);

            foreach (var u in frontier)
            {
                var uAct = _nodes[u].Activation;
                _nextScratch[u] += uAct * 0.72f;
                if (!_inTouched[u])
                {
                    _inTouched[u] = true;
                    touched.Add(u);
                }

                PropagateNodeRow(u, uAct, currentTick, decayKeep, learnHebbian, touched, globalInhibitors);
            }

            foreach (var (inhTarget, penalty) in globalInhibitors)
            {
                if (penalty <= -0.15f)
                {
                    _nextScratch[inhTarget] = Math.Min(_nextScratch[inhTarget], penalty);
                }
            }

            frontier.Clear();
            for (var i = 0; i < _nodeCount; i++)
            {
                _nodes[i].Activation = 0f;
            }

            foreach (var v in touched)
            {
                var raw = _nextScratch[v] + _nodes[v].BaselineBias;
                var squashed = raw <= 0f ? 0f : MathF.Min(1f, raw / (0.65f + 0.35f * raw));
                if (squashed >= Parameters.ActivationThreshold)
                {
                    _nodes[v].Activation = squashed;
                    frontier.Add(v);
                }
            }

            TrimFrontierToTopK(frontier, maxAllowedActive);
            Array.Clear(_activeMask, 0, _nodeCount);
            foreach (var keep in frontier)
            {
                _activeMask[keep] = true;
            }

            for (var i = 0; i < _nodeCount; i++)
            {
                if (!_activeMask[i])
                {
                    _nodes[i].Activation = 0f;
                }
            }

            if (hop >= 1 && frontier.Count == prevTopSet.Count && frontier.All(prevTopSet.Contains))
            {
                var minFrontAct = frontier.Count > 0 ? frontier.Min(idx => _nodes[idx].Activation) : 0f;
                if (minFrontAct >= 0.78f)
                {
                    break;
                }
            }

            prevTopSet.Clear();
            foreach (var f in frontier)
            {
                prevTopSet.Add(f);
            }
        }

        if (learnHebbian)
        {
            HebbUpdate(frontier, currentTick);
            if (_deltaEdgeTotal >= Parameters.DeltaCompactionThreshold)
            {
                CompactCsr(materializeDecay: false);
            }
        }

        var activeList = frontier
            .OrderByDescending(i => _nodes[i].Activation)
            .Select(i => (_meta[i].Id, _nodes[i].Activation))
            .ToArray();

        var wavePatterns = ExtractAndMergePatterns(frontier);
        var activeRatio = _nodeCount == 0 ? 0.0 : (double)activeList.Length / _nodeCount;
        var fractalDim = !computeFractalDimension
            ? 0.0
            : (_nodeCount <= 512 ? ComputeBoxCountingFractalDimension() : EstimateSampledFractalDimension());

        return new ResonanceWaveResult(_tick, activeList, wavePatterns, activeRatio, fractalDim, convergenceHops);
    }

    public void HebbUpdate(IReadOnlyList<int> activeIndices, long currentTick)
    {
        ArgumentNullException.ThrowIfNull(activeIndices);
        var tick32 = (int)Math.Clamp(currentTick, 0, int.MaxValue);
        var decayKeep = Math.Clamp(1f - Parameters.PassiveDecayRate, 0.5f, 1f);

        for (var i = 0; i < activeIndices.Count; i++)
        {
            var u = activeIndices[i];
            var aU = _nodes[u].Activation;
            if (aU < Parameters.ActivationThreshold)
            {
                continue;
            }

            MaterializeRowDecay(u, tick32, decayKeep);

            for (var j = 0; j < activeIndices.Count; j++)
            {
                if (i == j)
                {
                    continue;
                }

                var v = activeIndices[j];
                var aV = _nodes[v].Activation;
                if (aV >= Parameters.ActivationThreshold)
                {
                    StrengthenCoActivatedEdge(u, v, aU, aV, tick32);
                }
            }

            EnforceRowExcitatoryBudget(u);
        }
    }

    public int CompactCsr(bool materializeDecay = true)
    {
        var tick32 = (int)Math.Clamp(_tick, 0, int.MaxValue);
        var decayKeep = Math.Clamp(1f - Parameters.PassiveDecayRate, 0.5f, 1f);
        var pruned = 0;
        var totalSurviving = 0;

        for (var u = 0; u < _nodeCount; u++)
        {
            if (materializeDecay)
            {
                MaterializeRowDecay(u, tick32, decayKeep);
            }

            EnforceRowExcitatoryBudget(u);
            var start = _nodes[u].StaticEdgeStart;
            var end = start + _nodes[u].StaticEdgeCount;
            for (var e = start; e < end; e++)
            {
                if (ShouldRetainEdge(_csrEdges[e])) { totalSurviving++; }
                else { pruned++; }
            }

            var dList = _deltaEdges[u];
            if (dList is not null)
            {
                for (var d = 0; d < dList.Count; d++)
                {
                    if (ShouldRetainEdge(dList[d])) { totalSurviving++; }
                    else { pruned++; }
                }
            }
        }

        var nextCsr = totalSurviving == 0 ? [] : new SynapticEdge[totalSurviving];
        var cursor = 0;
        for (var u = 0; u < _nodeCount; u++)
        {
            var rowStart = cursor;
            var start = _nodes[u].StaticEdgeStart;
            var end = start + _nodes[u].StaticEdgeCount;
            for (var e = start; e < end; e++)
            {
                var edge = _csrEdges[e];
                if (ShouldRetainEdge(edge)) { nextCsr[cursor++] = edge; }
            }

            var dList = _deltaEdges[u];
            if (dList is not null)
            {
                for (var d = 0; d < dList.Count; d++)
                {
                    var edge = dList[d];
                    if (ShouldRetainEdge(edge)) { nextCsr[cursor++] = edge; }
                }

                _deltaEdges[u] = null;
            }

            _nodes[u].StaticEdgeStart = rowStart;
            _nodes[u].StaticEdgeCount = cursor - rowStart;
        }

        _csrEdges = nextCsr;
        _csrEdgeCount = cursor;
        _deltaEdgeTotal = 0;
        return pruned;
    }

    public byte[] ExportCsrBinary(string? parentMerkleCommitCid = null)
    {
        CompactCsr(materializeDecay: false);
        return GraphBCsrBinaryCodec.Encode(
            _tick,
            _nodeCount,
            _nodes,
            _meta,
            _csrEdgeCount,
            _csrEdges,
            _stringSlabUsed,
            _consolidatedPatterns,
            _rules.Values,
            _ruleGovernedNodes,
            parentMerkleCommitCid ?? _lastMerkleCommitCid);
    }

    public void HydrateFromCsrBinary(ReadOnlySpan<byte> raw)
    {
        var decoded = GraphBCsrBinaryCodec.Decode(raw);

        _consolidatedPatterns.Clear();
        _rules.Clear();
        _ruleGovernedNodes.Clear();

        _nodes = decoded.Nodes;
        _meta = decoded.Meta;
        _indexById = decoded.IndexById;
        _csrEdges = decoded.CsrEdges;
        _deltaEdges = new List<SynapticEdge>?[decoded.Capacity];
        _nextScratch = new float[decoded.Capacity];
        _inTouched = new bool[decoded.Capacity];
        _activeMask = new bool[decoded.Capacity];
        _stringSlab = decoded.StringSlab;
        _stringSlabUsed = decoded.StringSlabUsed;
        _nodeCount = decoded.NodeCount;
        _csrEdgeCount = decoded.EdgeCount;
        _deltaEdgeTotal = 0;
        _tick = decoded.Tick;

        if (decoded.Tail is { } tail)
        {
            _consolidatedPatterns.AddRange(tail.Patterns);
            foreach (var r in tail.Rules)
            {
                _rules[r.RuleId] = r;
                RestoreRuleGovernanceAndSynapses(r, tail.RuleGovernedNodes);
            }

            _lastMerkleCommitCid = tail.ParentMerkleCommitCid;
        }
    }

    public string PromotePatternToHigherLevel(StablePattern pattern, string? customNodeId = null)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        var nextLevel = pattern.HierarchyLevel + 1;
        var promotedId = string.IsNullOrWhiteSpace(customNodeId)
            ? $"L{nextLevel}:{pattern.PatternId}"
            : customNodeId.Trim();

        var pIdx = EnsureNode(promotedId, KnotKind.Abstraction, hierarchyLevel: nextLevel);
        foreach (var memberId in pattern.KnotIds)
        {
            var mIdx = EnsureNode(memberId);
            UpsertDirectedEdge(pIdx, mIdx, 0.65f);
            UpsertDirectedEdge(mIdx, pIdx, 0.65f);
            EnforceRowExcitatoryBudget(mIdx);
        }

        EnforceRowExcitatoryBudget(pIdx);
        return promotedId;
    }

    public double ComputeBoxCountingFractalDimension()
        => FractalTopologyMetrics.ComputeBoxCountingDimension(_nodeCount, _nodes, _csrEdges, _deltaEdges, sampleCap: 0);

    public double EstimateSampledFractalDimension(int sampleCap = 512)
        => FractalTopologyMetrics.ComputeBoxCountingDimension(_nodeCount, _nodes, _csrEdges, _deltaEdges, sampleCap);

    public static float[] ComputeParallelCentroid(
        IReadOnlyList<float[]> compassEmbeddings,
        int targetDimensions = 0,
        ProcrustesCompassAligner? aligner = null)
    {
        ArgumentNullException.ThrowIfNull(compassEmbeddings);
        var valid = compassEmbeddings.Where(static v => v is { Length: > 0 }).ToArray();
        if (valid.Length == 0)
        {
            return [];
        }

        if (aligner is not null)
        {
            return aligner.ComputeAlignedCentroid(valid);
        }

        var firstLen = valid[0].Length;
        var homogeneous = targetDimensions <= 0 && valid.All(v => v.Length == firstLen);
        var dim = targetDimensions > 0 ? targetDimensions : (homogeneous ? firstLen : Math.Min(ProcrustesCompassAligner.CanonicalDimensions, valid.Max(static v => v.Length)));
        var sum = new float[dim];

        foreach (var vec in valid)
        {
            float[] projected;
            if (vec.Length == dim)
            {
                projected = [.. vec];
            }
            else if (vec.Length % dim == 0 && vec.Length <= dim * 4)
            {
                projected = new float[dim];
                for (var i = 0; i < vec.Length; i++)
                {
                    projected[i % dim] += vec[i];
                }
            }
            else
            {
                projected = ProcrustesCompassAligner.ProjectOrthogonalDeterministic(vec, dim);
            }

            NormalizeInPlace(projected);
            for (var d = 0; d < dim; d++)
            {
                sum[d] += projected[d];
            }
        }

        var invK = 1f / valid.Length;
        for (var d = 0; d < dim; d++)
        {
            sum[d] *= invK;
        }

        NormalizeInPlace(sum);
        return sum;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var len = Math.Min(a.Length, b.Length);
        if (len == 0)
        {
            return 0f;
        }

        float dot = 0f, normA = 0f, normB = 0f;
        for (var i = 0; i < len; i++)
        {
            dot += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }

        var denom = MathF.Sqrt(normA) * MathF.Sqrt(normB);
        return denom <= 1e-9f ? 0f : dot / denom;
    }

    public IReadOnlyList<(string FromId, string ToId, float Weight, int CoActivations)> SnapshotEdges(int maxEdges = int.MaxValue)
    {
        var list = new List<(string, string, float, int)>(Math.Min(TotalEdgeCount, Math.Min(maxEdges, 65536)));
        for (var u = 0; u < _nodeCount && list.Count < maxEdges; u++)
        {
            var fromId = _meta[u].Id;
            var start = _nodes[u].StaticEdgeStart;
            var end = start + _nodes[u].StaticEdgeCount;
            for (var e = start; e < end && list.Count < maxEdges; e++)
            {
                var edge = _csrEdges[e];
                if (MathF.Abs(edge.Weight) >= 1e-5f)
                {
                    list.Add((fromId, _meta[edge.TargetIndex].Id, edge.Weight, edge.CoActivationCount));
                }
            }

            var dList = _deltaEdges[u];
            if (dList is not null)
            {
                for (var d = 0; d < dList.Count && list.Count < maxEdges; d++)
                {
                    var edge = dList[d];
                    if (MathF.Abs(edge.Weight) >= 1e-5f)
                    {
                        list.Add((fromId, _meta[edge.TargetIndex].Id, edge.Weight, edge.CoActivationCount));
                    }
                }
            }
        }

        return list;
    }

    internal static void NormalizeInPlace(Span<float> v)
    {
        var sumSq = 0f;
        for (var i = 0; i < v.Length; i++)
        {
            sumSq += v[i] * v[i];
        }

        if (sumSq <= 1e-12f)
        {
            return;
        }

        var inv = 1f / MathF.Sqrt(sumSq);
        for (var i = 0; i < v.Length; i++)
        {
            v[i] *= inv;
        }
    }

    private void PropagateNodeRow(
        int u,
        float uAct,
        int currentTick,
        float decayKeep,
        bool learnHebbian,
        List<int> touched,
        List<(int TargetIndex, float Penalty)> globalInhibitors)
    {
        var start = _nodes[u].StaticEdgeStart;
        var end = start + _nodes[u].StaticEdgeCount;
        var deltaList = _deltaEdges[u];
        var outDegree = _nodes[u].StaticEdgeCount + (deltaList?.Count ?? 0);
        // Laplacian degree attenuation: specific patterns (<=12 ties) transmit 100%, noisy high-degree hubs attenuate by 1/sqrt(deg/12)
        var excitatoryDegreeScale = outDegree <= 12 ? 1f : 1f / MathF.Sqrt(outDegree / 12f);
        for (var eIdx = start; eIdx < end; eIdx++)
        {
            ref var edge = ref _csrEdges[eIdx];
            if (learnHebbian && edge.Weight > 0f && edge.LastUpdatedTick < currentTick)
            {
                edge.Weight *= FastPow(decayKeep, currentTick - edge.LastUpdatedTick);
                edge.LastUpdatedTick = currentTick;
                if (edge.Weight < 0.005f)
                {
                    edge.Weight = 0f;
                    continue;
                }
            }

            if (MathF.Abs(edge.Weight) < 1e-5f)
            {
                continue;
            }

            var isInh = edge.Weight < 0f;
            var signal = isInh ? uAct * edge.Weight : uAct * edge.Weight * excitatoryDegreeScale;
            AccumulateNeighbor(edge.TargetIndex, signal, isInh, touched, globalInhibitors);
        }

        if (deltaList is null)
        {
            return;
        }

        for (var dIdx = deltaList.Count - 1; dIdx >= 0; dIdx--)
        {
            var edge = deltaList[dIdx];
            if (learnHebbian && edge.Weight > 0f && edge.LastUpdatedTick < currentTick)
            {
                edge.Weight *= FastPow(decayKeep, currentTick - edge.LastUpdatedTick);
                edge.LastUpdatedTick = currentTick;
                if (edge.Weight < 0.005f)
                {
                    deltaList.RemoveAt(dIdx);
                    _deltaEdgeTotal--;
                    continue;
                }

                deltaList[dIdx] = edge;
            }

            var isInh = edge.Weight < 0f;
            var signal = isInh ? uAct * edge.Weight : uAct * edge.Weight * excitatoryDegreeScale;
            AccumulateNeighbor(edge.TargetIndex, signal, isInh, touched, globalInhibitors);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void AccumulateNeighbor(
        int v,
        float delta,
        bool isInhibitory,
        List<int> touched,
        List<(int TargetIndex, float Penalty)> globalInhibitors)
    {
        _nextScratch[v] += delta;
        if (isInhibitory)
        {
            globalInhibitors.Add((v, delta));
        }

        if (!_inTouched[v])
        {
            _inTouched[v] = true;
            touched.Add(v);
        }
    }

    private void RestoreRuleGovernanceAndSynapses(RuleExpression r, Dictionary<string, List<string>>? persistedMap)
    {
        var anchorConcepts = new List<string>();
        if (r.ContextBindings is not null
            && r.ContextBindings.TryGetValue("anchors", out var anchorCsv)
            && !string.IsNullOrWhiteSpace(anchorCsv))
        {
            foreach (var a in anchorCsv.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var conceptId = $"concept:{a.ToLowerInvariant()}";
                if (_indexById.ContainsKey(conceptId))
                {
                    anchorConcepts.Add(conceptId);
                }
            }
        }

        List<string> governed;
        if (persistedMap is not null && persistedMap.TryGetValue(r.RuleId, out var persistedGov) && persistedGov.Count > 0)
        {
            governed = [.. persistedGov];
        }
        else if (anchorConcepts.Count > 0)
        {
            // Legacy GBCS v1 fallback (200k-edge arenas before explicit RuleGovernedNodes): prefer focused intent anchors
            // over scanning every Hebbian-coactivated row target so rule cohesion is never diluted on cold reboot!
            governed = anchorConcepts;
        }
        else
        {
            governed = [];
            if (_indexById.TryGetValue(r.RuleId, out var rIdx))
            {
                var start = _nodes[rIdx].StaticEdgeStart;
                var end = start + _nodes[rIdx].StaticEdgeCount;
                for (var e = start; e < end; e++)
                {
                    var targetId = _meta[_csrEdges[e].TargetIndex].Id;
                    if (_csrEdges[e].Weight > 0f && !governed.Contains(targetId, StringComparer.Ordinal))
                    {
                        governed.Add(targetId);
                    }
                }
            }
        }

        _ruleGovernedNodes[r.RuleId] = governed;
        if (governed.Count > 0 && _indexById.TryGetValue(r.RuleId, out var ruleNodeIdx))
        {
            foreach (var target in governed)
            {
                if (_indexById.TryGetValue(target, out var tIdx))
                {
                    UpsertDirectedEdge(ruleNodeIdx, tIdx, Math.Clamp(r.Score, 0.25f, Parameters.MaxEdgeWeight));
                    UpsertDirectedEdge(tIdx, ruleNodeIdx, Math.Clamp(r.Score * 0.80f, 0.25f, Parameters.MaxEdgeWeight));
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float FastPow(float b, int exp)
    {
        if (exp <= 0)
        {
            return 1f;
        }

        return MathF.Pow(b, exp);
    }

    private static bool ShouldRetainEdge(SynapticEdge edge)
        => edge.Weight < -0.01f || edge.Weight >= 0.005f;

    private void EnsureNodeCapacity(int needed)
    {
        if (needed <= _nodes.Length)
        {
            return;
        }

        var nextCap = _nodes.Length * 2;
        while (nextCap < needed)
        {
            nextCap *= 2;
        }

        Array.Resize(ref _nodes, nextCap);
        Array.Resize(ref _meta, nextCap);
        Array.Resize(ref _deltaEdges, nextCap);
        Array.Resize(ref _nextScratch, nextCap);
        Array.Resize(ref _inTouched, nextCap);
        Array.Resize(ref _activeMask, nextCap);
    }

    private int AppendUtf8ToSlab(string text, int byteLen)
    {
        if (_stringSlabUsed + byteLen > _stringSlab.Length)
        {
            var next = Math.Max(_stringSlab.Length * 2, _stringSlabUsed + byteLen);
            Array.Resize(ref _stringSlab, next);
        }

        var offset = _stringSlabUsed;
        Encoding.UTF8.GetBytes(text, _stringSlab.AsSpan(offset, byteLen));
        _stringSlabUsed += byteLen;
        return offset;
    }

    private KnotSlot ProjectNodeSlot(int idx)
    {
        var s = _nodes[idx];
        var m = _meta[idx];
        return new KnotSlot
        {
            Id = m.Id,
            Kind = m.Kind,
            HierarchyLevel = m.HierarchyLevel,
            Activation = s.Activation,
            BaselineBias = s.BaselineBias,
            TimestampUnixMs = s.TimestampUnixMs,
            Modality = m.Modality,
            Anchor = m.Anchor,
        };
    }

    private float GetEdgeWeightByIndex(int u, int v)
    {
        var start = _nodes[u].StaticEdgeStart;
        var end = start + _nodes[u].StaticEdgeCount;
        for (var i = start; i < end; i++)
        {
            if (_csrEdges[i].TargetIndex == v)
            {
                return _csrEdges[i].Weight;
            }
        }

        var dList = _deltaEdges[u];
        if (dList is not null)
        {
            for (var i = 0; i < dList.Count; i++)
            {
                if (dList[i].TargetIndex == v)
                {
                    return dList[i].Weight;
                }
            }
        }

        return 0f;
    }

    private void MaterializeRowDecay(int u, int currentTick, float decayKeep)
    {
        var start = _nodes[u].StaticEdgeStart;
        var end = start + _nodes[u].StaticEdgeCount;
        for (var e = start; e < end; e++)
        {
            ref var edge = ref _csrEdges[e];
            if (edge.Weight > 0f && edge.LastUpdatedTick < currentTick)
            {
                edge.Weight *= FastPow(decayKeep, currentTick - edge.LastUpdatedTick);
                edge.LastUpdatedTick = currentTick;
                if (edge.Weight < 0.005f)
                {
                    edge.Weight = 0f;
                }
            }
        }

        var dList = _deltaEdges[u];
        if (dList is not null)
        {
            for (var d = dList.Count - 1; d >= 0; d--)
            {
                var edge = dList[d];
                if (edge.Weight > 0f && edge.LastUpdatedTick < currentTick)
                {
                    edge.Weight *= FastPow(decayKeep, currentTick - edge.LastUpdatedTick);
                    edge.LastUpdatedTick = currentTick;
                    if (edge.Weight < 0.005f)
                    {
                        dList.RemoveAt(d);
                        _deltaEdgeTotal--;
                        continue;
                    }

                    dList[d] = edge;
                }
            }
        }
    }

    private static int ComputeSparseCap(int totalNodes, ResonanceParameters p)
    {
        if (totalNodes <= p.MinFrontierFloor)
        {
            return Math.Max(1, totalNodes);
        }

        var pctCap = (int)Math.Ceiling(totalNodes * p.MaxActiveFrontierRatio);
        return Math.Clamp(Math.Max(p.MinFrontierFloor, pctCap), 1, totalNodes);
    }

    private void TrimFrontierToTopK(List<int> frontier, int maxAllowed)
    {
        if (frontier.Count <= maxAllowed)
        {
            return;
        }

        frontier.Sort((a, b) => _nodes[b].Activation.CompareTo(_nodes[a].Activation));
        frontier.RemoveRange(maxAllowed, frontier.Count - maxAllowed);
    }

    private void UpsertDirectedEdge(int u, int v, float weight)
    {
        if (u == v)
        {
            return;
        }

        var tick32 = (int)Math.Clamp(_tick, 0, int.MaxValue);
        var start = _nodes[u].StaticEdgeStart;
        var end = start + _nodes[u].StaticEdgeCount;
        for (var i = start; i < end; i++)
        {
            if (_csrEdges[i].TargetIndex == v)
            {
                _csrEdges[i].Weight = weight;
                _csrEdges[i].LastUpdatedTick = tick32;
                return;
            }
        }

        var list = _deltaEdges[u];
        if (list is not null)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i].TargetIndex == v)
                {
                    var existing = list[i];
                    existing.Weight = weight;
                    existing.LastUpdatedTick = tick32;
                    list[i] = existing;
                    return;
                }
            }
        }
        else
        {
            list = [];
            _deltaEdges[u] = list;
        }

        list.Add(new SynapticEdge
        {
            TargetIndex = v,
            Weight = weight,
            CoActivationCount = 0,
            LastUpdatedTick = tick32,
        });
        _deltaEdgeTotal++;
    }

    private void StrengthenCoActivatedEdge(int u, int v, float aU, float aV, int tick)
    {
        var start = _nodes[u].StaticEdgeStart;
        var end = start + _nodes[u].StaticEdgeCount;
        for (var i = start; i < end; i++)
        {
            if (_csrEdges[i].TargetIndex == v)
            {
                ref var edge = ref _csrEdges[i];
                if (edge.Weight < 0f)
                {
                    return;
                }

                var headroom = Math.Max(0f, Parameters.MaxEdgeWeight - edge.Weight);
                edge.Weight = Math.Min(Parameters.MaxEdgeWeight, edge.Weight + (Parameters.HebbianLearningRate * aU * aV * headroom));
                edge.CoActivationCount++;
                edge.LastUpdatedTick = tick;
                return;
            }
        }

        var list = _deltaEdges[u];
        if (list is not null)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i].TargetIndex == v)
                {
                    var edge = list[i];
                    if (edge.Weight < 0f)
                    {
                        return;
                    }

                    var headroom = Math.Max(0f, Parameters.MaxEdgeWeight - edge.Weight);
                    edge.Weight = Math.Min(Parameters.MaxEdgeWeight, edge.Weight + (Parameters.HebbianLearningRate * aU * aV * headroom));
                    edge.CoActivationCount++;
                    edge.LastUpdatedTick = tick;
                    list[i] = edge;
                    return;
                }
            }
        }

        var initialWeight = Math.Min(Parameters.MaxEdgeWeight, Parameters.HebbianLearningRate * aU * aV);
        if (initialWeight >= 0.01f)
        {
            list ??= _deltaEdges[u] = [];
            list.Add(new SynapticEdge
            {
                TargetIndex = v,
                Weight = initialWeight,
                CoActivationCount = 1,
                LastUpdatedTick = tick,
            });
            _deltaEdgeTotal++;
        }
    }

    private void EnforceRowExcitatoryBudget(int u)
    {
        var sum = 0f;
        var start = _nodes[u].StaticEdgeStart;
        var end = start + _nodes[u].StaticEdgeCount;
        for (var i = start; i < end; i++)
        {
            if (_csrEdges[i].Weight > 0f)
            {
                sum += _csrEdges[i].Weight;
            }
        }

        var dList = _deltaEdges[u];
        if (dList is not null)
        {
            for (var i = 0; i < dList.Count; i++)
            {
                if (dList[i].Weight > 0f)
                {
                    sum += dList[i].Weight;
                }
            }
        }

        if (sum <= Parameters.RowExcitatoryBudget || sum <= 1e-6f)
        {
            return;
        }

        var scale = Parameters.RowExcitatoryBudget / sum;
        for (var i = start; i < end; i++)
        {
            if (_csrEdges[i].Weight > 0f)
            {
                _csrEdges[i].Weight *= scale;
            }
        }

        if (dList is not null)
        {
            for (var i = 0; i < dList.Count; i++)
            {
                var e = dList[i];
                if (e.Weight > 0f)
                {
                    e.Weight *= scale;
                    dList[i] = e;
                }
            }
        }
    }

    private List<StablePattern> ExtractAndMergePatterns(List<int> activeFrontier)
    {
        if (activeFrontier.Count < 2)
        {
            return [];
        }

        var activeSet = activeFrontier.ToHashSet();
        var visited = new HashSet<int>();
        var discovered = new List<StablePattern>();

        foreach (var seed in activeFrontier)
        {
            if (!visited.Add(seed))
            {
                continue;
            }

            var component = new List<int> { seed };
            var queue = new Queue<int>();
            queue.Enqueue(seed);

            while (queue.Count > 0)
            {
                var curr = queue.Dequeue();
                var start = _nodes[curr].StaticEdgeStart;
                var end = start + _nodes[curr].StaticEdgeCount;
                for (var e = start; e < end; e++)
                {
                    var edge = _csrEdges[e];
                    if (edge.Weight >= 0.08f && activeSet.Contains(edge.TargetIndex) && visited.Add(edge.TargetIndex))
                    {
                        component.Add(edge.TargetIndex);
                        queue.Enqueue(edge.TargetIndex);
                    }
                }

                var dList = _deltaEdges[curr];
                if (dList is not null)
                {
                    for (var d = 0; d < dList.Count; d++)
                    {
                        var edge = dList[d];
                        if (edge.Weight >= 0.08f && activeSet.Contains(edge.TargetIndex) && visited.Add(edge.TargetIndex))
                        {
                            component.Add(edge.TargetIndex);
                            queue.Enqueue(edge.TargetIndex);
                        }
                    }
                }
            }

            if (component.Count < 2)
            {
                continue;
            }

            var ids = component.Select(i => _meta[i].Id).OrderBy(static s => s, StringComparer.Ordinal).ToArray();
            var meanAct = component.Average(i => _nodes[i].Activation);
            var maxLevel = component.Max(i => (int)_meta[i].HierarchyLevel);
            var cohesion = ComputeComponentCohesion(component);
            discovered.Add(MergeOrRegisterPattern(ids, meanAct, cohesion, maxLevel));
        }

        return discovered;
    }

    private float ComputeComponentCohesion(List<int> component)
    {
        var set = component.ToHashSet();
        var weightSum = 0f;
        var pairs = 0;
        foreach (var u in component)
        {
            var start = _nodes[u].StaticEdgeStart;
            var end = start + _nodes[u].StaticEdgeCount;
            for (var e = start; e < end; e++)
            {
                var edge = _csrEdges[e];
                if (edge.Weight > 0f && set.Contains(edge.TargetIndex))
                {
                    weightSum += edge.Weight;
                    pairs++;
                }
            }

            var dList = _deltaEdges[u];
            if (dList is not null)
            {
                for (var d = 0; d < dList.Count; d++)
                {
                    var edge = dList[d];
                    if (edge.Weight > 0f && set.Contains(edge.TargetIndex))
                    {
                        weightSum += edge.Weight;
                        pairs++;
                    }
                }
            }
        }

        return pairs == 0 ? 0f : weightSum / pairs;
    }

    private StablePattern MergeOrRegisterPattern(string[] orderedIds, float meanActivation, float cohesion, int level)
    {
        for (var i = 0; i < _consolidatedPatterns.Count; i++)
        {
            var existing = _consolidatedPatterns[i];
            if (ComputeOverlapRatio(existing.KnotIds, orderedIds) >= Parameters.PatternMergeOverlap)
            {
                var union = existing.KnotIds.Union(orderedIds, StringComparer.Ordinal).OrderBy(static s => s, StringComparer.Ordinal).ToArray();
                var merged = new StablePattern(
                    existing.PatternId,
                    union,
                    (existing.MeanActivation + meanActivation) * 0.5f,
                    Math.Max(existing.InternalCohesion, cohesion),
                    Math.Max(existing.HierarchyLevel, level));
                _consolidatedPatterns[i] = merged;
                return merged;
            }
        }

        var id = $"pat-{_consolidatedPatterns.Count + 1:D4}";
        var created = new StablePattern(id, orderedIds, meanActivation, cohesion, level);
        _consolidatedPatterns.Add(created);
        return created;
    }

    private static float ComputeOverlapRatio(IReadOnlyList<string> a, string[] b)
    {
        if (a.Count == 0 || b.Length == 0)
        {
            return 0f;
        }

        var setA = a.ToHashSet(StringComparer.Ordinal);
        var inter = b.Count(setA.Contains);
        return (float)inter / Math.Min(a.Count, b.Length);
    }
}
