using System.Runtime.CompilerServices;

namespace DigitalBrain.Graph;

/// <summary>Cognitive modality or structural role of a node inside the Graph B working arena.</summary>
public enum ResonanceNodeKind : byte
{
    Concept = 0,
    ContextRay = 1,
    Rule = 2,
    Abstraction = 3,
}

/// <summary>Contiguous cache-friendly node slot inside the Graph B synaptic working arena.</summary>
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

/// <summary>Directed weighted synaptic edge (positive excitatory or negative <c>-1.0f</c> inhibitory forgetting edge).</summary>
public struct SynapticEdge
{
    public int TargetIndex { get; set; }
    public float Weight { get; set; }
    public int CoActivationCount { get; set; }
    public long LastFiredTick { get; set; }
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

/// <summary>Serializable 5-10 LOC pure C# fractal rule node compressed from recurring stable patterns.</summary>
public sealed record RuleExpression(
    string RuleId,
    string CSharpExpressionSource,
    long Seed,
    IReadOnlyDictionary<string, string> ContextBindings,
    float Score,
    int HierarchyLevel);

/// <summary>Result of a single 3-hop sparse wave propagation tick on Graph B.</summary>
public sealed record ResonanceWaveResult(
    long Tick,
    IReadOnlyList<(string NodeId, float Activation)> ActiveNodes,
    IReadOnlyList<StablePattern> Patterns,
    double ActiveRatio,
    double FractalDimension);

/// <summary>
/// Graph B Node-Based General Intelligence Core:
/// <list type="bullet">
///   <item>Contiguous <see cref="ResonanceNodeSlot"/> + adjacency <see cref="SynapticEdge"/> arena (~48 B/node working footprint).</item>
///   <item>3-hop sparse wave propagation (<see cref="Propagate"/>) enforcing top-frontier sparsity (~5% active nodes) and lateral inhibition.</item>
///   <item>Homeostatic anti-seizure Hebbian plasticity (<see cref="HebbUpdate"/>): co-activation strengthening, passive decay, weight cap <c>w_max</c>, row budget <c>sum(w_ij) &lt;= C</c>, and non-destructive <c>-1.0f</c> inhibitory forgetting edges.</item>
///   <item>Multi-compass arithmetic centroid (<see cref="ComputeParallelCentroid"/>) + batched cosine similarity spotlight.</item>
///   <item>Connected-component <see cref="StablePattern"/> extraction with <c>&gt;80%</c> Jaccard/overlap deduplication, Level <c>N -&gt; N+1</c> hierarchical promotion, and Box-Counting Fractal Dimension meter.</item>
/// </list>
/// </summary>
public sealed class ResonanceArena
{
    private readonly Dictionary<string, int> _indexById = new(StringComparer.Ordinal);
    private readonly List<StablePattern> _consolidatedPatterns = [];
    private readonly Dictionary<string, RuleExpression> _rules = new(StringComparer.Ordinal);
    private ResonanceNodeSlot[] _nodes = new ResonanceNodeSlot[64];
    private List<SynapticEdge>[] _outEdges = new List<SynapticEdge>[64];
    private int _nodeCount;
    private long _tick;

    public ResonanceArena(ResonanceParameters? parameters = null)
    {
        Parameters = parameters ?? new ResonanceParameters();
    }

    public ResonanceParameters Parameters { get; }

    public int NodeCount => _nodeCount;

    public long CurrentTick => _tick;

    public IReadOnlyList<StablePattern> ConsolidatedPatterns => _consolidatedPatterns;

    public IReadOnlyDictionary<string, RuleExpression> Rules => _rules;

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
            return existing;
        }

        if (_nodeCount == _nodes.Length)
        {
            var nextCap = _nodes.Length * 2;
            Array.Resize(ref _nodes, nextCap);
            Array.Resize(ref _outEdges, nextCap);
        }

        var idx = _nodeCount++;
        _nodes[idx] = new ResonanceNodeSlot
        {
            Id = id,
            Kind = kind,
            HierarchyLevel = hierarchyLevel,
            Activation = 0f,
            BaselineBias = baselineBias,
            TimestampUnixMs = timestampUnixMs,
            Modality = modality,
            Anchor = anchor,
        };
        _outEdges[idx] = [];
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

        _rules[rule.RuleId] = rule;
        var ruleIdx = EnsureNode(rule.RuleId, ResonanceNodeKind.Rule, rule.HierarchyLevel);
        foreach (var target in governedNodeIds)
        {
            var tIdx = EnsureNode(target);
            UpsertDirectedEdge(ruleIdx, tIdx, Math.Clamp(rule.Score, 0.25f, Parameters.MaxEdgeWeight));
            UpsertDirectedEdge(tIdx, ruleIdx, Math.Clamp(rule.Score * 0.75f, 0.2f, Parameters.MaxEdgeWeight));
        }
    }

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

    public float GetEdgeWeight(string fromId, string toId)
    {
        if (!_indexById.TryGetValue(fromId, out var u) || !_indexById.TryGetValue(toId, out var v))
        {
            return 0f;
        }

        var list = _outEdges[u];
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].TargetIndex == v)
            {
                return list[i].Weight;
            }
        }

        return 0f;
    }

    /// <summary>
    /// Executes bounded 3-hop sparse wave propagation from sensory seed activations, enforcing lateral sparsity (~5% cap)
    /// and optionally applying anti-seizure homeostatic Hebbian plasticity.
    /// </summary>
    public ResonanceWaveResult Propagate(
        IReadOnlyList<(string NodeId, float SeedActivation)> seeds,
        bool learnHebbian = true)
    {
        ArgumentNullException.ThrowIfNull(seeds);
        var currentTick = ++_tick;

        if (_nodeCount == 0 && seeds.Count == 0)
        {
            return new ResonanceWaveResult(currentTick, [], [], 0, 0);
        }

        // Reset working activations
        for (var i = 0; i < _nodeCount; i++)
        {
            _nodes[i].Activation = 0f;
        }

        var frontier = new List<int>(seeds.Count);
        foreach (var (id, act) in seeds)
        {
            if (act <= 0f)
            {
                continue;
            }

            var idx = EnsureNode(id);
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

        var nextScratch = new float[Math.Max(1, _nodeCount)];
        var touched = new List<int>(maxAllowedActive * 2);
        var inTouched = new bool[Math.Max(1, _nodeCount)];

        for (var hop = 0; hop < Parameters.MaxHops && frontier.Count > 0; hop++)
        {
            touched.Clear();
            Array.Clear(inTouched, 0, _nodeCount);
            Array.Clear(nextScratch, 0, _nodeCount);

            // Carry damped self-activation from current wave
            foreach (var u in frontier)
            {
                nextScratch[u] += _nodes[u].Activation * 0.72f;
                if (!inTouched[u])
                {
                    inTouched[u] = true;
                    touched.Add(u);
                }

                var edges = _outEdges[u];
                var uAct = _nodes[u].Activation;
                for (var e = 0; e < edges.Count; e++)
                {
                    var edge = edges[e];
                    var delta = uAct * edge.Weight;
                    var v = edge.TargetIndex;
                    nextScratch[v] += delta;
                    if (!inTouched[v])
                    {
                        inTouched[v] = true;
                        touched.Add(v);
                    }
                }
            }

            // Apply non-linear threshold + [0, 1] saturation + lateral top-K sparsity cap
            frontier.Clear();
            for (var i = 0; i < _nodeCount; i++)
            {
                _nodes[i].Activation = 0f;
            }

            foreach (var v in touched)
            {
                var raw = nextScratch[v] + _nodes[v].BaselineBias;
                // Fast bounded soft-saturation: x / (1 + |x|) scaled into [0, 1] for positive inputs
                var squashed = raw <= 0f ? 0f : MathF.Min(1f, raw / (0.65f + 0.35f * raw));
                if (squashed >= Parameters.ActivationThreshold)
                {
                    _nodes[v].Activation = squashed;
                    frontier.Add(v);
                }
            }

            TrimFrontierToTopK(frontier, maxAllowedActive);
            // Zero out nodes pruned by lateral inhibition so active ratio never breaches the anti-seizure ceiling!
            var activeMask = new bool[_nodeCount];
            foreach (var keep in frontier)
            {
                activeMask[keep] = true;
            }

            for (var i = 0; i < _nodeCount; i++)
            {
                if (!activeMask[i])
                {
                    _nodes[i].Activation = 0f;
                }
            }
        }

        if (learnHebbian)
        {
            HebbUpdate(frontier, currentTick);
        }

        var activeList = frontier
            .OrderByDescending(i => _nodes[i].Activation)
            .Select(i => (_nodes[i].Id, _nodes[i].Activation))
            .ToArray();

        var wavePatterns = ExtractAndMergePatterns(frontier);
        var activeRatio = _nodeCount == 0 ? 0.0 : (double)activeList.Length / _nodeCount;
        var fractalDim = ComputeBoxCountingFractalDimension();

        return new ResonanceWaveResult(currentTick, activeList, wavePatterns, activeRatio, fractalDim);
    }

    /// <summary>
    /// Homeostatic Hebbian Plasticity:
    /// 1. Passive decay across excitatory edges so stale associations fade naturally.
    /// 2. Co-activation strengthening between simultaneously active frontier nodes (<c>dw = lr * a_i * a_j * (w_max - w_ij)</c>).
    /// 3. Strict per-row excitatory budget (<c>sum_{j: w_ij &gt; 0} w_ij &lt;= RowExcitatoryBudget</c>) making runaway graph seizure mathematically impossible.
    /// </summary>
    public void HebbUpdate(IReadOnlyList<int> activeIndices, long currentTick)
    {
        ArgumentNullException.ThrowIfNull(activeIndices);

        // 1. Passive decay on existing excitatory edges
        var decayKeep = Math.Clamp(1f - Parameters.PassiveDecayRate, 0.5f, 1f);
        for (var u = 0; u < _nodeCount; u++)
        {
            var edges = _outEdges[u];
            for (var e = edges.Count - 1; e >= 0; e--)
            {
                var edge = edges[e];
                if (edge.Weight > 0f)
                {
                    edge.Weight *= decayKeep;
                    if (edge.Weight < 0.005f)
                    {
                        edges.RemoveAt(e);
                        continue;
                    }

                    edges[e] = edge;
                }
            }
        }

        // 2. Co-activation strengthening among simultaneously active nodes
        for (var i = 0; i < activeIndices.Count; i++)
        {
            var u = activeIndices[i];
            var aU = _nodes[u].Activation;
            if (aU < Parameters.ActivationThreshold)
            {
                continue;
            }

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

                StrengthenCoActivatedEdge(u, v, aU, aV, currentTick);
            }

            // 3. Enforce per-node outgoing excitatory weight budget
            EnforceRowExcitatoryBudget(u);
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
            var radius = scales[s] - 1; // l_B = 1 => radius 0 => N = _nodeCount; l_B = 2 => 1-hop boxes, etc.
            var boxes = CountGreedyBoxes(radius);
            if (boxes <= 0)
            {
                continue;
            }

            logL[validPoints] = Math.Log(scales[s]);
            logN[validPoints] = Math.Log(boxes);
            validPoints++;
        }

        if (validPoints < 2)
        {
            return 0.0;
        }

        double meanX = 0, meanY = 0;
        for (var i = 0; i < validPoints; i++)
        {
            meanX += logL[i];
            meanY += logN[i];
        }

        meanX /= validPoints;
        meanY /= validPoints;

        double num = 0, den = 0;
        for (var i = 0; i < validPoints; i++)
        {
            var dx = logL[i] - meanX;
            num += dx * (logN[i] - meanY);
            den += dx * dx;
        }

        if (den <= 1e-9)
        {
            return 0.0;
        }

        return Math.Max(0.0, -num / den);
    }

    /// <summary>
    /// Multi-Compass Parallel Entry (<c>doc2</c>): projects heterogeneous or multi-model embeddings into a common target
    /// dimension and returns their L2-normalized arithmetic centroid (<c>v_bar = (1/k) * sum(v_m)</c>) so single-model
    /// anisotropies cancel out before waking Graph B seed nodes.
    /// </summary>
    public static float[] ComputeParallelCentroid(IReadOnlyList<float[]> compassEmbeddings, int targetDimensions = 0)
    {
        ArgumentNullException.ThrowIfNull(compassEmbeddings);
        var valid = compassEmbeddings.Where(static v => v is { Length: > 0 }).ToArray();
        if (valid.Length == 0)
        {
            return [];
        }

        var dim = targetDimensions > 0 ? targetDimensions : valid.Max(static v => v.Length);
        var sum = new float[dim];

        foreach (var vec in valid)
        {
            // Normalize each compass vector onto the unit hypersphere first, folding/projecting if dimensions differ
            var projected = new float[dim];
            for (var i = 0; i < vec.Length; i++)
            {
                projected[i % dim] += vec[i];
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

    public IReadOnlyList<(string FromId, string ToId, float Weight, int CoActivations)> SnapshotEdges()
    {
        var list = new List<(string, string, float, int)>();
        for (var u = 0; u < _nodeCount; u++)
        {
            var edges = _outEdges[u];
            for (var e = 0; e < edges.Count; e++)
            {
                var edge = edges[e];
                list.Add((_nodes[u].Id, _nodes[edge.TargetIndex].Id, edge.Weight, edge.CoActivationCount));
            }
        }

        return list;
    }

    private static void NormalizeInPlace(Span<float> v)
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

        var list = _outEdges[u];
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].TargetIndex == v)
            {
                var existing = list[i];
                existing.Weight = weight;
                list[i] = existing;
                return;
            }
        }

        list.Add(new SynapticEdge
        {
            TargetIndex = v,
            Weight = weight,
            CoActivationCount = 0,
            LastFiredTick = _tick,
        });
    }

    private void StrengthenCoActivatedEdge(int u, int v, float aU, float aV, long tick)
    {
        var list = _outEdges[u];
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].TargetIndex == v)
            {
                var edge = list[i];
                // Never overwrite explicit negative inhibitory forgetting edges via excitatory Hebbian learning!
                if (edge.Weight < 0f)
                {
                    return;
                }

                var headroom = Math.Max(0f, Parameters.MaxEdgeWeight - edge.Weight);
                edge.Weight = Math.Min(Parameters.MaxEdgeWeight, edge.Weight + Parameters.HebbianLearningRate * aU * aV * headroom);
                edge.CoActivationCount++;
                edge.LastFiredTick = tick;
                list[i] = edge;
                return;
            }
        }

        var initialWeight = Math.Min(Parameters.MaxEdgeWeight, Parameters.HebbianLearningRate * aU * aV);
        if (initialWeight >= 0.01f)
        {
            list.Add(new SynapticEdge
            {
                TargetIndex = v,
                Weight = initialWeight,
                CoActivationCount = 1,
                LastFiredTick = tick,
            });
        }
    }

    private void EnforceRowExcitatoryBudget(int u)
    {
        var list = _outEdges[u];
        var sum = 0f;
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].Weight > 0f)
            {
                sum += list[i].Weight;
            }
        }

        if (sum <= Parameters.RowExcitatoryBudget || sum <= 1e-6f)
        {
            return;
        }

        var scale = Parameters.RowExcitatoryBudget / sum;
        for (var i = 0; i < list.Count; i++)
        {
            var e = list[i];
            if (e.Weight > 0f)
            {
                e.Weight *= scale;
                list[i] = e;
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
                foreach (var edge in _outEdges[curr])
                {
                    if (edge.Weight >= 0.08f && activeSet.Contains(edge.TargetIndex) && visited.Add(edge.TargetIndex))
                    {
                        component.Add(edge.TargetIndex);
                        queue.Enqueue(edge.TargetIndex);
                    }
                }
            }

            if (component.Count < 2)
            {
                continue;
            }

            var ids = component.Select(i => _nodes[i].Id).OrderBy(static s => s, StringComparer.Ordinal).ToArray();
            var meanAct = component.Average(i => _nodes[i].Activation);
            var maxLevel = component.Max(i => _nodes[i].HierarchyLevel);
            var cohesion = ComputeComponentCohesion(component);

            var pattern = MergeOrRegisterPattern(ids, meanAct, cohesion, maxLevel);
            discovered.Add(pattern);
        }

        return discovered;
    }

    private float ComputeComponentCohesion(List<int> component)
    {
        var set = component.ToHashSet();
        float weightSum = 0f;
        var pairs = 0;
        foreach (var u in component)
        {
            foreach (var e in _outEdges[u])
            {
                if (e.Weight > 0f && set.Contains(e.TargetIndex))
                {
                    weightSum += e.Weight;
                    pairs++;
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

    private int CountGreedyBoxes(int radius)
    {
        if (radius <= 0)
        {
            return _nodeCount;
        }

        var uncovered = new bool[_nodeCount];
        Array.Fill(uncovered, true);
        var remaining = _nodeCount;
        var boxes = 0;
        var bfsQueue = new Queue<(int Node, int Dist)>();
        var seen = new bool[_nodeCount];

        for (var start = 0; start < _nodeCount && remaining > 0; start++)
        {
            if (!uncovered[start])
            {
                continue;
            }

            boxes++;
            Array.Clear(seen, 0, _nodeCount);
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

                var edges = _outEdges[u];
                for (var e = 0; e < edges.Count; e++)
                {
                    var v = edges[e].TargetIndex;
                    if (edges[e].Weight > 0.05f && !seen[v])
                    {
                        seen[v] = true;
                        bfsQueue.Enqueue((v, d + 1));
                    }
                }
            }
        }

        return boxes;
    }
}
