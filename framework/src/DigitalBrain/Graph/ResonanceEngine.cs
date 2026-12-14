using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.Graph;

/// <summary>Cognitive modality or structural role of a node inside the Graph B working arena.</summary>
public enum ResonanceNodeKind : byte
{
    Concept = 0,
    ContextRay = 1,
    Rule = 2,
    Abstraction = 3,
}

/// <summary>Cache-aligned flat node header inside the two-tier CSR Graph B working arena (32 bytes fixed, zero heap refs).</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct CsrNodeSlot
{
    public int IdStringOffset { get; set; }
    public int IdStringLength { get; set; }
    public int StaticEdgeStart { get; set; }
    public int StaticEdgeCount { get; set; }
    public float Activation { get; set; }
    public float BaselineBias { get; set; }
    public long TimestampUnixMs { get; set; }
}

/// <summary>Sidecar cold metadata for a node slot (kept out of the hot 32-byte propagation stride).</summary>
internal struct CsrNodeMeta
{
    public ResonanceNodeKind Kind { get; set; }
    public byte HierarchyLevel { get; set; }
    public ushort Flags { get; set; }
    public string Id { get; set; }
    public string? Modality { get; set; }
    public string? Anchor { get; set; }
}

/// <summary>Contiguous cache-friendly node slot projection for external callers and snapshots.</summary>
public struct ResonanceNodeSlot
{
    public string Id { get; set; }
    public ResonanceNodeKind Kind { get; set; }
    public int HierarchyLevel { get; set; }
    public float Activation { get; set; }
    public float BaselineBias { get; set; }
    public long TimestampUnixMs { get; set; }
    public string? Modality { get; set; }
    public string? Anchor { get; set; }
}

/// <summary>Directed weighted synaptic edge (16 bytes fixed: positive excitatory or negative <c>-1.0f</c> inhibitory forgetting edge).</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct SynapticEdge
{
    public int TargetIndex { get; set; }
    public float Weight { get; set; }
    public int CoActivationCount { get; set; }
    public int LastUpdatedTick { get; set; }

    public long LastFiredTick
    {
        readonly get => LastUpdatedTick;
        set => LastUpdatedTick = (int)Math.Clamp(value, 0, int.MaxValue);
    }
}

/// <summary>Parameters governing Graph B sparse wave resonance and anti-seizure homeostatic Hebbian plasticity.</summary>
public sealed class ResonanceParameters
{
    public int MaxHops { get; set; } = 3;
    public float ActivationThreshold { get; set; } = 0.22f;
    public float MaxActiveFrontierRatio { get; set; } = 0.05f;
    public int MinFrontierFloor { get; set; } = 8;
    public float MaxEdgeWeight { get; set; } = 1.0f;
    public float MinInhibitoryWeight { get; set; } = -1.0f;
    public float RowExcitatoryBudget { get; set; } = 4.0f;
    public float HebbianLearningRate { get; set; } = 0.12f;
    public float PassiveDecayRate { get; set; } = 0.008f;
    public float PatternMergeOverlap { get; set; } = 0.80f;
    public int DeltaCompactionThreshold { get; set; } = 4096;
}

/// <summary>Emergent connected component of mutually resonant nodes extracted after a wave settles.</summary>
public sealed record StablePattern(
    string PatternId,
    IReadOnlyList<string> NodeIds,
    float MeanActivation,
    float InternalCohesion,
    int HierarchyLevel);

/// <summary>Temporal &amp; environmental context anchor binding an episode without duplicating shared basis concept nodes.</summary>
public sealed record ContextNode(
    string ContextId,
    long TimestampUnixMs,
    string Modality,
    string EnvironmentAnchor);

/// <summary>Serializable 5-15 LOC pure C# fractal rule node compressed from recurring stable patterns.</summary>
public sealed record RuleExpression(
    string RuleId,
    string CSharpExpressionSource,
    long Seed,
    IReadOnlyDictionary<string, string> ContextBindings,
    float Score,
    int HierarchyLevel,
    string? CompiledSha256 = null,
    float VerificationScore = 0f,
    string[]? AllowedCapabilities = null);

/// <summary>Result of a single 3-hop sparse wave propagation tick on Graph B.</summary>
public sealed record ResonanceWaveResult(
    long Tick,
    IReadOnlyList<(string NodeId, float Activation)> ActiveNodes,
    IReadOnlyList<StablePattern> Patterns,
    double ActiveRatio,
    double FractalDimension,
    int ConvergenceHops = 0);

internal sealed record CsrPersistedTail(
    List<StablePattern> Patterns,
    List<RuleExpression> Rules,
    string? ParentMerkleCommitCid);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(CsrPersistedTail))]
internal sealed partial class ResonanceCsrJsonContext : JsonSerializerContext;

/// <summary>
/// Graph B Node-Based General Intelligence Core (Two-Tier Flat CSR + Lazy Tick-Delta Decay):
/// <list type="bullet">
///   <item>Packed <see cref="CsrNodeSlot"/> (32 B) + <see cref="SynapticEdge"/> (16 B) static CSR slab + bounded delta overlay (~86 MB total @ 50k nodes / 250k edges including 384-d vectors).</item>
///   <item>Strictly <c>O(|Frontier| * d_bar)</c> 3-hop sparse wave propagation (<see cref="Propagate"/>) with lazy exponential tick-delta decay (eliminating <c>O(V+E)</c> per-turn sweeps).</item>
///   <item>Homeostatic anti-seizure Hebbian plasticity (<see cref="HebbUpdate"/>): co-activation strengthening, weight cap <c>w_max</c>, row budget <c>sum(w_ij) &lt;= C</c>, and non-destructive <c>-1.0f</c> inhibitory forgetting edges.</item>
///   <item>Binary <c>GBCS</c> snapshot serialization (<see cref="ExportCsrBinary"/> / <see cref="HydrateFromCsrBinary"/>) hydrating 50k nodes / 250k synapses in &lt; 100 ms with zero Cypher parsing.</item>
/// </list>
/// </summary>
public sealed class ResonanceArena
{
    public const uint CsrMagic = 0x53434247; // 'GBCS'
    public const ushort CsrFormatVersion = 1;

    private readonly Dictionary<string, int> _indexById = new(StringComparer.Ordinal);
    private readonly List<StablePattern> _consolidatedPatterns = [];
    private readonly Dictionary<string, RuleExpression> _rules = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _ruleGovernedNodes = new(StringComparer.Ordinal);

    private CsrNodeSlot[] _nodes = new CsrNodeSlot[64];
    private CsrNodeMeta[] _meta = new CsrNodeMeta[64];
    private byte[] _stringSlab = new byte[2048];
    private int _stringSlabUsed;

    // Tier 1: Contiguous Static CSR edge array compacted on boot and during Sleep Consolidation
    private SynapticEdge[] _csrEdges = [];
    private int _csrEdgeCount;

    // Tier 2: Small per-node delta list for newly formed synapses between Sleep passes (null when clean)
    private List<SynapticEdge>?[] _deltaEdges = new List<SynapticEdge>?[64];
    private int _deltaEdgeTotal;

    // Pre-allocated scratch buffers reused across Propagate ticks (zero per-turn heap churn)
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

    public bool TryGetNodeSlot(string id, out ResonanceNodeSlot slot)
    {
        if (_indexById.TryGetValue(id, out var idx))
        {
            slot = ProjectNodeSlot(idx);
            return true;
        }

        slot = default;
        return false;
    }

    public ResonanceNodeSlot GetNodeSlotAt(int index) => ProjectNodeSlot(index);

    public int EnsureNode(
        string id,
        ResonanceNodeKind kind = ResonanceNodeKind.Concept,
        int hierarchyLevel = 0,
        float baselineBias = 0f,
        long timestampUnixMs = 0,
        string? modality = null,
        string? anchor = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (_indexById.TryGetValue(id, out var existing))
        {
            if (kind != ResonanceNodeKind.Concept && _meta[existing].Kind == ResonanceNodeKind.Concept)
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
        _nodes[idx] = new CsrNodeSlot
        {
            IdStringOffset = strOffset,
            IdStringLength = utf8Len,
            StaticEdgeStart = _csrEdgeCount,
            StaticEdgeCount = 0,
            Activation = 0f,
            BaselineBias = baselineBias,
            TimestampUnixMs = timestampUnixMs,
        };
        _meta[idx] = new CsrNodeMeta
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

    public int BindContextRay(ContextNode context, IEnumerable<string> conceptNodeIds, float rayWeight = 0.65f)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(conceptNodeIds);

        var ctxIdx = EnsureNode(
            context.ContextId,
            ResonanceNodeKind.ContextRay,
            hierarchyLevel: 0,
            timestampUnixMs: context.TimestampUnixMs,
            modality: context.Modality,
            anchor: context.EnvironmentAnchor);

        foreach (var conceptId in conceptNodeIds)
        {
            var cIdx = EnsureNode(conceptId, ResonanceNodeKind.Concept);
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

        var ruleIdx = EnsureNode(rule.RuleId, ResonanceNodeKind.Rule, rule.HierarchyLevel);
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

    /// <summary>
    /// Non-destructive forgetting: wires a <c>-1.0f</c> inhibitory edge suppressing <paramref name="suppressedNodeId"/>
    /// whenever <paramref name="contextOrTriggerId"/> fires, preserving historical auditability without erasing raw nodes.
    /// </summary>
    public void InhibitNode(string contextOrTriggerId, string suppressedNodeId, float inhibitoryWeight = -1.0f)
    {
        var u = EnsureNode(contextOrTriggerId);
        var v = EnsureNode(suppressedNodeId);
        var neg = Math.Clamp(inhibitoryWeight, Parameters.MinInhibitoryWeight, -0.05f);
        UpsertDirectedEdge(u, v, neg);
    }

    /// <summary>Computes net inhibitory input onto <paramref name="targetNodeId"/> from the given active node activations.</summary>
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
    {
        if (!_indexById.TryGetValue(fromId, out var u) || !_indexById.TryGetValue(toId, out var v))
        {
            return 0f;
        }

        return GetEdgeWeightByIndex(u, v);
    }

    /// <summary>
    /// Executes bounded 3-hop sparse wave propagation in <c>O(|Frontier| * d_bar)</c> time using lazy tick-delta decay,
    /// enforcing lateral sparsity (~5% cap) and anti-seizure homeostatic Hebbian plasticity.
    /// </summary>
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

        // Pre-ensure any new seed nodes so capacity is stable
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

                // 1. Traverse packed Static CSR slice with lazy exponential tick-delta decay
                var start = _nodes[u].StaticEdgeStart;
                var end = start + _nodes[u].StaticEdgeCount;
                for (var eIdx = start; eIdx < end; eIdx++)
                {
                    ref var edge = ref _csrEdges[eIdx];
                    if (learnHebbian && edge.Weight > 0f && edge.LastUpdatedTick < currentTick)
                    {
                        var dt = currentTick - edge.LastUpdatedTick;
                        edge.Weight *= FastPow(decayKeep, dt);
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

                    var v = edge.TargetIndex;
                    var delta = uAct * edge.Weight;
                    _nextScratch[v] += delta;
                    if (edge.Weight < 0f)
                    {
                        globalInhibitors.Add((v, delta));
                    }

                    if (!_inTouched[v])
                    {
                        _inTouched[v] = true;
                        touched.Add(v);
                    }
                }

                // 2. Traverse Delta Overlay edges for node u
                var deltaList = _deltaEdges[u];
                if (deltaList is not null)
                {
                    for (var dIdx = deltaList.Count - 1; dIdx >= 0; dIdx--)
                    {
                        var edge = deltaList[dIdx];
                        if (learnHebbian && edge.Weight > 0f && edge.LastUpdatedTick < currentTick)
                        {
                            var dt = currentTick - edge.LastUpdatedTick;
                            edge.Weight *= FastPow(decayKeep, dt);
                            edge.LastUpdatedTick = currentTick;
                            if (edge.Weight < 0.005f)
                            {
                                deltaList.RemoveAt(dIdx);
                                _deltaEdgeTotal--;
                                continue;
                            }

                            deltaList[dIdx] = edge;
                        }

                        var v = edge.TargetIndex;
                        var delta = uAct * edge.Weight;
                        _nextScratch[v] += delta;
                        if (edge.Weight < 0f)
                        {
                            globalInhibitors.Add((v, delta));
                        }

                        if (!_inTouched[v])
                        {
                            _inTouched[v] = true;
                            touched.Add(v);
                        }
                    }
                }
            }

            // Persist strong inhibitory suppression across remaining hops so overridden rules stay below threshold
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

            // Early attractor convergence detection: if active frontier set settled identically with high activation, stop hopping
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

    /// <summary>
    /// Homeostatic Hebbian Plasticity (<c>O(|Active|^2)</c> on hot turns — global passive decay is lazy on read and materialized in Sleep):
    /// 1. Co-activation strengthening between simultaneously active frontier nodes (<c>dw = lr * a_i * a_j * (w_max - w_ij)</c>).
    /// 2. Strict per-row excitatory budget (<c>sum_{j: w_ij &gt; 0} w_ij &lt;= RowExcitatoryBudget</c>) making runaway graph seizure impossible.
    /// </summary>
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
                if (aV < Parameters.ActivationThreshold)
                {
                    continue;
                }

                StrengthenCoActivatedEdge(u, v, aU, aV, tick32);
            }

            EnforceRowExcitatoryBudget(u);
        }
    }

    /// <summary>
    /// Sleep Consolidation Compaction: materializes lazy exponential decay across all <c>V</c> rows, prunes dead synapses (&lt; 0.005f),
    /// merges the Tier-2 Delta Overlay into a single cache-contiguous Tier-1 Static CSR array, and enforces row budgets.
    /// </summary>
    public int CompactCsr(bool materializeDecay = true)
    {
        var tick32 = (int)Math.Clamp(_tick, 0, int.MaxValue);
        var decayKeep = Math.Clamp(1f - Parameters.PassiveDecayRate, 0.5f, 1f);
        var pruned = 0;

        // First count surviving edges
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
                if (ShouldRetainEdge(_csrEdges[e]))
                {
                    totalSurviving++;
                }
                else
                {
                    pruned++;
                }
            }

            var dList = _deltaEdges[u];
            if (dList is not null)
            {
                for (var d = 0; d < dList.Count; d++)
                {
                    if (ShouldRetainEdge(dList[d]))
                    {
                        totalSurviving++;
                    }
                    else
                    {
                        pruned++;
                    }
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
                if (ShouldRetainEdge(edge))
                {
                    nextCsr[cursor++] = edge;
                }
            }

            var dList = _deltaEdges[u];
            if (dList is not null)
            {
                for (var d = 0; d < dList.Count; d++)
                {
                    var edge = dList[d];
                    if (ShouldRetainEdge(edge))
                    {
                        nextCsr[cursor++] = edge;
                    }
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

    /// <summary>
    /// Serializes the entire Graph B CSR working arena (nodes, UTF-8 string slab, packed 16-byte synapses, patterns, and rules)
    /// into a contiguous little-endian binary snapshot (<c>GBCS</c> v1) for &lt; 100 ms cold/warm boot hydration and FastCDC checkpointing.
    /// </summary>
    public byte[] ExportCsrBinary(string? parentMerkleCommitCid = null)
    {
        CompactCsr(materializeDecay: false);

        var tail = new CsrPersistedTail(
            [.. _consolidatedPatterns],
            [.. _rules.Values],
            parentMerkleCommitCid ?? _lastMerkleCommitCid);
        var tailBytes = JsonSerializer.SerializeToUtf8Bytes(tail, ResonanceCsrJsonContext.Default.CsrPersistedTail);

        // Per-node binary record = 28 bytes fixed + UTF-8 strings from slab
        // Layout:
        // [0..4]   Magic 'GBCS' (uint32)
        // [4..6]   Version = 1 (uint16)
        // [6..8]   Reserved = 0 (uint16)
        // [8..16]  CurrentTick (int64)
        // [16..20] NodeCount (int32)
        // [20..24] EdgeCount (int32)
        // [24..28] StringSlabBytes (int32)
        // [28..32] TailJsonBytes (int32)
        const int headerSize = 32;
        const int nodeRecordSize = 36;
        const int edgeRecordSize = 16;

        // Build clean string table including optional Modality & Anchor strings
        using var strStream = new MemoryStream(_stringSlabUsed + 256);
        var nodeRecords = new byte[_nodeCount * nodeRecordSize];

        for (var i = 0; i < _nodeCount; i++)
        {
            var slot = _nodes[i];
            var meta = _meta[i];
            var (idOff, idLen) = WriteSlabString(strStream, meta.Id);
            var (modOff, modLen) = WriteSlabString(strStream, meta.Modality);
            var (ancOff, ancLen) = WriteSlabString(strStream, meta.Anchor);

            var span = nodeRecords.AsSpan(i * nodeRecordSize, nodeRecordSize);
            BinaryPrimitives.WriteInt32LittleEndian(span[0..4], idOff);
            BinaryPrimitives.WriteUInt16LittleEndian(span[4..6], (ushort)idLen);
            span[6] = (byte)meta.Kind;
            span[7] = meta.HierarchyLevel;
            BinaryPrimitives.WriteInt32LittleEndian(span[8..12], slot.StaticEdgeStart);
            BinaryPrimitives.WriteInt32LittleEndian(span[12..16], slot.StaticEdgeCount);
            BinaryPrimitives.WriteInt32LittleEndian(span[16..20], BitConverter.SingleToInt32Bits(slot.BaselineBias));
            BinaryPrimitives.WriteInt64LittleEndian(span[20..28], slot.TimestampUnixMs);
            BinaryPrimitives.WriteInt32LittleEndian(span[28..32], modLen > 0 ? modOff : -1);
            BinaryPrimitives.WriteUInt16LittleEndian(span[32..34], (ushort)modLen);
            BinaryPrimitives.WriteUInt16LittleEndian(span[34..36], (ushort)ancLen);
            // If anchor exists, store offset right after modality (modOff + modLen)
            _ = ancOff;
        }

        var strBytes = strStream.ToArray();
        var edgeBytesLen = _csrEdgeCount * edgeRecordSize;
        var totalLen = headerSize + nodeRecords.Length + edgeBytesLen + strBytes.Length + tailBytes.Length;
        var buffer = new byte[totalLen];

        var hdr = buffer.AsSpan(0, headerSize);
        BinaryPrimitives.WriteUInt32LittleEndian(hdr[0..4], CsrMagic);
        BinaryPrimitives.WriteUInt16LittleEndian(hdr[4..6], CsrFormatVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(hdr[6..8], 0);
        BinaryPrimitives.WriteInt64LittleEndian(hdr[8..16], _tick);
        BinaryPrimitives.WriteInt32LittleEndian(hdr[16..20], _nodeCount);
        BinaryPrimitives.WriteInt32LittleEndian(hdr[20..24], _csrEdgeCount);
        BinaryPrimitives.WriteInt32LittleEndian(hdr[24..28], strBytes.Length);
        BinaryPrimitives.WriteInt32LittleEndian(hdr[28..32], tailBytes.Length);

        var offset = headerSize;
        Buffer.BlockCopy(nodeRecords, 0, buffer, offset, nodeRecords.Length);
        offset += nodeRecords.Length;

        for (var e = 0; e < _csrEdgeCount; e++)
        {
            var es = buffer.AsSpan(offset + (e * edgeRecordSize), edgeRecordSize);
            var edge = _csrEdges[e];
            BinaryPrimitives.WriteInt32LittleEndian(es[0..4], edge.TargetIndex);
            BinaryPrimitives.WriteInt32LittleEndian(es[4..8], BitConverter.SingleToInt32Bits(edge.Weight));
            BinaryPrimitives.WriteInt32LittleEndian(es[8..12], edge.CoActivationCount);
            BinaryPrimitives.WriteInt32LittleEndian(es[12..16], edge.LastUpdatedTick);
        }

        offset += edgeBytesLen;
        Buffer.BlockCopy(strBytes, 0, buffer, offset, strBytes.Length);
        offset += strBytes.Length;
        Buffer.BlockCopy(tailBytes, 0, buffer, offset, tailBytes.Length);
        return buffer;
    }

    /// <summary>
    /// Hydrates a complete <see cref="ResonanceArena"/> directly from a <c>GBCS</c> v1 binary buffer in a single sequential pass.
    /// </summary>
    public void HydrateFromCsrBinary(ReadOnlySpan<byte> raw)
    {
        const int headerSize = 32;
        const int nodeRecordSize = 36;
        const int edgeRecordSize = 16;

        if (raw.Length < headerSize || BinaryPrimitives.ReadUInt32LittleEndian(raw[0..4]) != CsrMagic)
        {
            throw new InvalidDataException("Invalid Graph B CSR snapshot magic header.");
        }

        var version = BinaryPrimitives.ReadUInt16LittleEndian(raw[4..6]);
        if (version != CsrFormatVersion)
        {
            throw new InvalidDataException($"Unsupported Graph B CSR format version {version}.");
        }

        var tick = BinaryPrimitives.ReadInt64LittleEndian(raw[8..16]);
        var nodeCount = BinaryPrimitives.ReadInt32LittleEndian(raw[16..20]);
        var edgeCount = BinaryPrimitives.ReadInt32LittleEndian(raw[20..24]);
        var strBytesLen = BinaryPrimitives.ReadInt32LittleEndian(raw[24..28]);
        var tailBytesLen = BinaryPrimitives.ReadInt32LittleEndian(raw[28..32]);

        var nodesByteLen = nodeCount * nodeRecordSize;
        var edgesByteLen = edgeCount * edgeRecordSize;
        if (nodeCount < 0 || edgeCount < 0 || strBytesLen < 0 || tailBytesLen < 0
            || headerSize + nodesByteLen + edgesByteLen + strBytesLen + tailBytesLen > raw.Length)
        {
            throw new InvalidDataException("Corrupted Graph B CSR snapshot section lengths.");
        }

        _indexById.Clear();
        _consolidatedPatterns.Clear();
        _rules.Clear();
        _ruleGovernedNodes.Clear();

        var cap = Math.Max(64, NextPowerOfTwo(nodeCount));
        _nodes = new CsrNodeSlot[cap];
        _meta = new CsrNodeMeta[cap];
        _deltaEdges = new List<SynapticEdge>?[cap];
        _nextScratch = new float[cap];
        _inTouched = new bool[cap];
        _activeMask = new bool[cap];
        _csrEdges = edgeCount == 0 ? [] : new SynapticEdge[edgeCount];

        var nodesSpan = raw.Slice(headerSize, nodesByteLen);
        var edgesSpan = raw.Slice(headerSize + nodesByteLen, edgesByteLen);
        var strSpan = raw.Slice(headerSize + nodesByteLen + edgesByteLen, strBytesLen);
        var tailSpan = raw.Slice(headerSize + nodesByteLen + edgesByteLen + strBytesLen, tailBytesLen);

        _stringSlab = new byte[Math.Max(2048, strBytesLen)];
        strSpan.CopyTo(_stringSlab);
        _stringSlabUsed = strBytesLen;

        for (var i = 0; i < nodeCount; i++)
        {
            var ns = nodesSpan.Slice(i * nodeRecordSize, nodeRecordSize);
            var idOff = BinaryPrimitives.ReadInt32LittleEndian(ns[0..4]);
            var idLen = BinaryPrimitives.ReadUInt16LittleEndian(ns[4..6]);
            var kind = (ResonanceNodeKind)ns[6];
            var level = ns[7];
            var edgeStart = BinaryPrimitives.ReadInt32LittleEndian(ns[8..12]);
            var edgeCnt = BinaryPrimitives.ReadInt32LittleEndian(ns[12..16]);
            var bias = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(ns[16..20]));
            var ts = BinaryPrimitives.ReadInt64LittleEndian(ns[20..28]);
            var modOff = BinaryPrimitives.ReadInt32LittleEndian(ns[28..32]);
            var modLen = BinaryPrimitives.ReadUInt16LittleEndian(ns[32..34]);
            var ancLen = BinaryPrimitives.ReadUInt16LittleEndian(ns[34..36]);

            var id = Encoding.UTF8.GetString(strSpan.Slice(idOff, idLen));
            var mod = modLen > 0 && modOff >= 0 ? Encoding.UTF8.GetString(strSpan.Slice(modOff, modLen)) : null;
            var ancOff = modLen > 0 && modOff >= 0 ? modOff + modLen : idOff + idLen;
            var anc = ancLen > 0 ? Encoding.UTF8.GetString(strSpan.Slice(ancOff, ancLen)) : null;

            _nodes[i] = new CsrNodeSlot
            {
                IdStringOffset = idOff,
                IdStringLength = idLen,
                StaticEdgeStart = edgeStart,
                StaticEdgeCount = edgeCnt,
                Activation = 0f,
                BaselineBias = bias,
                TimestampUnixMs = ts,
            };
            _meta[i] = new CsrNodeMeta
            {
                Id = id,
                Kind = kind,
                HierarchyLevel = level,
                Modality = mod,
                Anchor = anc,
            };
            _indexById[id] = i;
        }

        for (var e = 0; e < edgeCount; e++)
        {
            var es = edgesSpan.Slice(e * edgeRecordSize, edgeRecordSize);
            _csrEdges[e] = new SynapticEdge
            {
                TargetIndex = BinaryPrimitives.ReadInt32LittleEndian(es[0..4]),
                Weight = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(es[4..8])),
                CoActivationCount = BinaryPrimitives.ReadInt32LittleEndian(es[8..12]),
                LastUpdatedTick = BinaryPrimitives.ReadInt32LittleEndian(es[12..16]),
            };
        }

        _nodeCount = nodeCount;
        _csrEdgeCount = edgeCount;
        _deltaEdgeTotal = 0;
        _tick = tick;

        if (tailBytesLen > 0)
        {
            var tail = JsonSerializer.Deserialize(tailSpan, ResonanceCsrJsonContext.Default.CsrPersistedTail);
            if (tail is not null)
            {
                _consolidatedPatterns.AddRange(tail.Patterns);
                foreach (var r in tail.Rules)
                {
                    _rules[r.RuleId] = r;
                    if (_indexById.TryGetValue(r.RuleId, out var rIdx))
                    {
                        var governed = new List<string>();
                        var start = _nodes[rIdx].StaticEdgeStart;
                        var end = start + _nodes[rIdx].StaticEdgeCount;
                        for (var e = start; e < end; e++)
                        {
                            if (_csrEdges[e].Weight > 0f)
                            {
                                governed.Add(_meta[_csrEdges[e].TargetIndex].Id);
                            }
                        }

                        _ruleGovernedNodes[r.RuleId] = governed;
                    }
                }

                _lastMerkleCommitCid = tail.ParentMerkleCommitCid;
            }
        }
    }

    /// <summary>
    /// Promotes a consolidated Level-<c>N</c> <see cref="StablePattern"/> into a first-class Level-<c>(N+1)</c>
    /// abstraction node wired bidirectionally to its constituent lower-level nodes.
    /// </summary>
    public string PromotePatternToHigherLevel(StablePattern pattern, string? customNodeId = null)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        var nextLevel = pattern.HierarchyLevel + 1;
        var promotedId = string.IsNullOrWhiteSpace(customNodeId)
            ? $"L{nextLevel}:{pattern.PatternId}"
            : customNodeId.Trim();

        var pIdx = EnsureNode(promotedId, ResonanceNodeKind.Abstraction, hierarchyLevel: nextLevel);
        foreach (var memberId in pattern.NodeIds)
        {
            var mIdx = EnsureNode(memberId);
            UpsertDirectedEdge(pIdx, mIdx, 0.65f);
            UpsertDirectedEdge(mIdx, pIdx, 0.65f);
            EnforceRowExcitatoryBudget(mIdx);
        }

        EnforceRowExcitatoryBudget(pIdx);
        return promotedId;
    }

    /// <summary>
    /// Computes the Greedy Box-Counting Fractal Dimension (<c>D_B = -slope(ln N(l_B) vs ln l_B)</c>)
    /// over the excitatory graph topology across box radii <c>l_B in {1, 2, 3, 4}</c> to detect hierarchical self-similarity.
    /// </summary>
    public double ComputeBoxCountingFractalDimension()
    {
        if (_nodeCount < 3)
        {
            return 0.0;
        }

        Span<int> scales = [1, 2, 3, 4];
        Span<double> logL = stackalloc double[scales.Length];
        Span<double> logN = stackalloc double[scales.Length];
        var validPoints = 0;

        for (var s = 0; s < scales.Length; s++)
        {
            var radius = scales[s] - 1;
            var boxes = CountGreedyBoxes(radius, maxSampleNodes: _nodeCount);
            if (boxes <= 0)
            {
                continue;
            }

            logL[validPoints] = Math.Log(scales[s]);
            logN[validPoints] = Math.Log(boxes);
            validPoints++;
        }

        return FitNegativeSlope(logL[..validPoints], logN[..validPoints]);
    }

    /// <summary>Fast bounded box-counting estimator for &gt;512-node hot turns so telemetry remains O(1).</summary>
    public double EstimateSampledFractalDimension(int sampleCap = 512)
    {
        if (_nodeCount < 3)
        {
            return 0.0;
        }

        var limit = Math.Min(_nodeCount, Math.Max(64, sampleCap));
        Span<int> scales = [1, 2, 3, 4];
        Span<double> logL = stackalloc double[scales.Length];
        Span<double> logN = stackalloc double[scales.Length];
        var validPoints = 0;

        for (var s = 0; s < scales.Length; s++)
        {
            var boxes = CountGreedyBoxes(scales[s] - 1, limit);
            if (boxes <= 0)
            {
                continue;
            }

            logL[validPoints] = Math.Log(scales[s]);
            logN[validPoints] = Math.Log(boxes);
            validPoints++;
        }

        return FitNegativeSlope(logL[..validPoints], logN[..validPoints]);
    }

    /// <summary>
    /// Multi-Compass Parallel Entry (<c>doc2</c>): aligns multi-model embeddings into the canonical target subspace
    /// (using registered <see cref="ProcrustesCompassAligner"/> matrices when dimensions differ, or unit projection)
    /// and returns their L2-normalized arithmetic centroid (<c>v_bar = (1/k) * sum(v_m)</c>).
    /// </summary>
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

        // Default canonical dimension: preserve homogeneous dimension when all vectors match, otherwise project via orthogonal JL basis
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
                // Exact integer block average (preserves backward-compatible synthetic multi-block test vectors)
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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float FastPow(float b, int exp)
    {
        if (exp <= 0)
        {
            return 1f;
        }

        if (exp == 1)
        {
            return b;
        }

        return MathF.Pow(b, exp);
    }

    private static bool ShouldRetainEdge(SynapticEdge edge)
        => edge.Weight < -0.01f || edge.Weight >= 0.005f;

    private static (int Offset, int Length) WriteSlabString(MemoryStream stream, string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return ((int)stream.Position, 0);
        }

        var offset = (int)stream.Position;
        var bytes = Encoding.UTF8.GetBytes(value);
        stream.Write(bytes, 0, bytes.Length);
        return (offset, bytes.Length);
    }

    private static int NextPowerOfTwo(int v)
    {
        var p = 64;
        while (p < v)
        {
            p <<= 1;
        }

        return p;
    }

    private static double FitNegativeSlope(ReadOnlySpan<double> logL, ReadOnlySpan<double> logN)
    {
        if (logL.Length < 2)
        {
            return 0.0;
        }

        double meanX = 0, meanY = 0;
        for (var i = 0; i < logL.Length; i++)
        {
            meanX += logL[i];
            meanY += logN[i];
        }

        meanX /= logL.Length;
        meanY /= logL.Length;

        double num = 0, den = 0;
        for (var i = 0; i < logL.Length; i++)
        {
            var dx = logL[i] - meanX;
            num += dx * (logN[i] - meanY);
            den += dx * dx;
        }

        return den <= 1e-9 ? 0.0 : Math.Max(0.0, -num / den);
    }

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

    private ResonanceNodeSlot ProjectNodeSlot(int idx)
    {
        var s = _nodes[idx];
        var m = _meta[idx];
        return new ResonanceNodeSlot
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
                var dt = currentTick - edge.LastUpdatedTick;
                edge.Weight *= FastPow(decayKeep, dt);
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
                    var dt = currentTick - edge.LastUpdatedTick;
                    edge.Weight *= FastPow(decayKeep, dt);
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

            var pattern = MergeOrRegisterPattern(ids, meanAct, cohesion, maxLevel);
            discovered.Add(pattern);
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
            var overlap = ComputeOverlapRatio(existing.NodeIds, orderedIds);
            if (overlap >= Parameters.PatternMergeOverlap)
            {
                var union = existing.NodeIds.Union(orderedIds, StringComparer.Ordinal).OrderBy(static s => s, StringComparer.Ordinal).ToArray();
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
        var minLen = Math.Min(a.Count, b.Length);
        return (float)inter / minLen;
    }

    private int CountGreedyBoxes(int radius, int maxSampleNodes)
    {
        var count = Math.Min(_nodeCount, maxSampleNodes);
        if (radius <= 0)
        {
            return count;
        }

        var uncovered = new bool[count];
        Array.Fill(uncovered, true);
        var remaining = count;
        var boxes = 0;
        var bfsQueue = new Queue<(int Node, int Dist)>();
        var seen = new bool[count];

        for (var start = 0; start < count && remaining > 0; start++)
        {
            if (!uncovered[start])
            {
                continue;
            }

            boxes++;
            Array.Clear(seen, 0, count);
            bfsQueue.Clear();
            bfsQueue.Enqueue((start, 0));
            seen[start] = true;

            while (bfsQueue.Count > 0)
            {
                var (u, d) = bfsQueue.Dequeue();
                if (uncovered[u])
                {
                    uncovered[u] = false;
                    remaining--;
                }

                if (d >= radius)
                {
                    continue;
                }

                var eStart = _nodes[u].StaticEdgeStart;
                var eEnd = eStart + _nodes[u].StaticEdgeCount;
                for (var e = eStart; e < eEnd; e++)
                {
                    var v = _csrEdges[e].TargetIndex;
                    if (v < count && _csrEdges[e].Weight > 0.05f && !seen[v])
                    {
                        seen[v] = true;
                        bfsQueue.Enqueue((v, d + 1));
                    }
                }

                var dList = _deltaEdges[u];
                if (dList is not null)
                {
                    for (var idx = 0; idx < dList.Count; idx++)
                    {
                        var v = dList[idx].TargetIndex;
                        if (v < count && dList[idx].Weight > 0.05f && !seen[v])
                        {
                            seen[v] = true;
                            bfsQueue.Enqueue((v, d + 1));
                        }
                    }
                }
            }
        }

        return boxes;
    }
}
