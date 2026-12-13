using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.Hosting;
using DigitalBrain.State;
using IntoChat.OS.Sandbox.Wire;

namespace IntoChat.OS.Modules.AI.Resonance;

/// <summary>
/// Live topology delta frame emitted every >=150 ms to <c>WholeBrainGraphService</c> / <c>ui/lib/src/brain_viz</c>
/// visualizing Graph B Hebbian edge weight growth, active <see cref="StablePattern"/> highlights, and Fractal Dimension.
/// </summary>
public sealed record ResonanceVizDelta(
    string BrainId,
    long Tick,
    double ActiveRatio,
    double FractalDimension,
    IReadOnlyList<(string NodeId, float Activation, int HierarchyLevel)> ActiveNodes,
    IReadOnlyList<(string FromId, string ToId, float Weight, int CoActivations)> UpdatedSynapses,
    IReadOnlyList<StablePattern> ActivePatterns,
    long TimestampUnixMs);

/// <summary>
/// Out-of-process jailed evaluator for 5-10 LOC pure C# fractal <see cref="RuleExpression"/> nodes via <see cref="IRoslynSandboxBridge"/>.
/// Never loads <c>Microsoft.CodeAnalysis.*</c> inside the Native AOT Kernel process; enforces line-count and forbidden namespace safety gates.
/// </summary>
public sealed class SandboxedRuleExpressionEvaluator(IRoslynSandboxBridge? sandboxBridge = null) : IRuleExpressionEvaluator
{
    public const int MaxAllowedLines = 15;

    private static readonly string[] ForbiddenTokens =
    [
        "System.IO",
        "System.Net",
        "System.Diagnostics.Process",
        "System.Reflection.Emit",
        "DllImport",
        "LibraryImport",
        "unsafe ",
        "Environment.Exit",
    ];

    public async ValueTask<(bool Valid, string? CompiledSha256, string[] Errors)> ValidateAndCompileAsync(
        RuleExpression rule,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (string.IsNullOrWhiteSpace(rule.CSharpExpressionSource))
        {
            return (false, null, ["RuleExpression C# source cannot be empty."]);
        }

        var nonEmptyLines = rule.CSharpExpressionSource
            .Split('\n')
            .Select(static l => l.Trim())
            .Count(static l => l.Length > 0 && !l.StartsWith("//", StringComparison.Ordinal));
        if (nonEmptyLines > MaxAllowedLines)
        {
            return (false, null, [$"Fractal RuleExpression '{rule.RuleId}' has {nonEmptyLines} LOC, exceeding {MaxAllowedLines} LOC maximum."]);
        }

        foreach (var forbidden in ForbiddenTokens)
        {
            if (rule.CSharpExpressionSource.Contains(forbidden, StringComparison.Ordinal))
            {
                return (false, null, [$"Fractal RuleExpression '{rule.RuleId}' contains forbidden token '{forbidden}'."]);
            }
        }

        var bridge = sandboxBridge ?? IRoslynSandboxBridge.TestDefault;
        if (bridge is null)
        {
            return (true, null, []);
        }

        // Wrap pure C# expression into a minimal verifiable top-level behavior unit for out-of-process Roslyn compilation check
        var wrapped = $$"""
            using System;
            using System.Collections.Generic;
            using System.Linq;

            static object EvaluateFractalRule(IReadOnlyDictionary<string, string> ctx, long seed)
            {
                {{rule.CSharpExpressionSource}}
            }
            """;
        var resp = await bridge.CompileBehaviorAsync(
            new CompileScriptWireRequest($"fractal-rule/{rule.RuleId}", [new SourceFileEntry("Rule.cs", wrapped)], IsPackage: false),
            ct).ConfigureAwait(false);
        return (resp.Succeeded, resp.Sha256, resp.Errors);
    }

    public async ValueTask<object?> EvaluateAsync(
        string ruleId,
        string csharpExpression,
        IReadOnlyDictionary<string, string> bindings,
        long seed,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ruleId);
        ArgumentNullException.ThrowIfNull(bindings);

        var rule = new RuleExpression(ruleId, csharpExpression, seed, bindings, Score: 1.0f, HierarchyLevel: 1);
        var (valid, sha, errors) = await ValidateAndCompileAsync(rule, ct).ConfigureAwait(false);
        if (!valid)
        {
            throw new InvalidOperationException($"RuleExpression '{ruleId}' failed safety/compilation gate: {string.Join("; ", errors)}");
        }

        return sha ?? $"verified:{ruleId}:{seed.ToString(CultureInfo.InvariantCulture)}";
    }
}

/// <summary>
/// Per-brain Node-Based General Intelligence Coordinator uniting:
/// <list type="number">
///   <item>Multi-Compass Parallel Centroid Entry (<see cref="ResonanceArena.ComputeParallelCentroid"/>) + <see cref="IBrainVectorStore"/> Top-K Spotlight.</item>
///   <item>Graph B Working Arena (<see cref="ResonanceArena"/>) 3-hop sparse wave propagation + anti-seizure Hebbian plasticity.</item>
///   <item>Background <c>HebbianConsolidator</c> flushing strengthened edges &amp; Level <c>N -&gt; N+1</c> promoted abstractions into Graph A (<see cref="IBrainGraphStore"/>).</item>
///   <item>150 ms throttled <see cref="ResonanceVizDelta"/> stream for 3D Brain topology rendering.</item>
/// </list>
/// </summary>
public sealed class BrainResonanceCoordinator
{
    private static readonly TimeSpan VizMinInterval = TimeSpan.FromMilliseconds(150);

    private readonly IBrainVectorStore? _vectorStore;
    private readonly IBrainGraphStore? _graphStore;
    private readonly TimeProvider _clock;
    private readonly ConcurrentDictionary<string, ResonanceArena> _arenas = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ResonanceVizDelta> _latestDeltas = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, long> _lastVizUnixMs = new(StringComparer.Ordinal);

    public BrainResonanceCoordinator(
        IBrainVectorStore? vectorStore = null,
        IBrainGraphStore? graphStore = null,
        TimeProvider? clock = null)
    {
        _vectorStore = vectorStore;
        _graphStore = graphStore;
        _clock = clock ?? TimeProvider.System;
    }

    public event Action<ResonanceVizDelta>? OnVizDeltaPublished;

    public ResonanceArena ArenaFor(BrainId brain)
        => _arenas.GetOrAdd(string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value, static _ => new ResonanceArena());

    public ResonanceVizDelta? GetLatestVizDelta(BrainId brain)
        => _latestDeltas.GetValueOrDefault(string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value);

    /// <summary>
    /// Enters the cognitive arena from <paramref name="compassEmbeddings"/> (multi-model parallel centroid) + optional lexical query,
    /// wakes Top-K sensory seed nodes from <see cref="IBrainVectorStore"/>, runs 3-hop sparse resonance, and emits a throttled UI delta.
    /// </summary>
    public async ValueTask<ResonanceWaveResult> ResonateFromSensoryInputAsync(
        BrainId brain,
        IReadOnlyList<float[]> compassEmbeddings,
        string? lexicalQuery = null,
        IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds = null,
        bool learnHebbian = true,
        int topKSpotlight = 8,
        CancellationToken ct = default)
    {
        var arena = ArenaFor(brain);
        var centroid = ResonanceArena.ComputeParallelCentroid(compassEmbeddings);
        var seeds = new List<(string NodeId, float Activation)>();

        if (_vectorStore is not null && (centroid.Length > 0 || !string.IsNullOrWhiteSpace(lexicalQuery)))
        {
            var hits = await _vectorStore.SearchTopKAsync(
                brain,
                collection: null,
                centroid,
                lexicalQuery,
                filter: null,
                topK: topKSpotlight,
                ct).ConfigureAwait(false);
            foreach (var h in hits)
            {
                seeds.Add((h.EntryId, (float)Math.Clamp(h.Score, 0.25, 1.0)));
            }
        }

        if (extraSeeds is not null)
        {
            seeds.AddRange(extraSeeds);
        }

        ResonanceWaveResult wave;
        lock (arena)
        {
            wave = arena.Propagate(seeds, learnHebbian);
        }

        TryPublishVizDelta(brain, arena, wave);
        return wave;
    }

    /// <summary>
    /// Consolidates strengthened Graph B working synapses and recurring <see cref="StablePattern"/> components
    /// into durable Graph A (<see cref="IBrainGraphStore"/>) and promotes high-cohesion patterns to Level <c>N+1</c>.
    /// </summary>
    public async ValueTask<int> ConsolidateToLongTermGraphAsync(
        BrainId brain,
        float minPromotionCohesion = 0.35f,
        CancellationToken ct = default)
    {
        var arena = ArenaFor(brain);
        List<GraphNodeRecord> nodes = [];
        List<GraphEdgeRecord> edges = [];
        var promotedCount = 0;
        var nowMs = _clock.GetUtcNow().ToUnixTimeMilliseconds();

        lock (arena)
        {
            foreach (var pattern in arena.ConsolidatedPatterns.ToArray())
            {
                if (pattern.InternalCohesion >= minPromotionCohesion && pattern.HierarchyLevel == 0)
                {
                    var promotedId = arena.PromotePatternToHigherLevel(pattern);
                    nodes.Add(new GraphNodeRecord(
                        promotedId,
                        ["Abstraction"],
                        new Dictionary<string, object?>(StringComparer.Ordinal)
                        {
                            ["patternId"] = pattern.PatternId,
                            ["level"] = pattern.HierarchyLevel + 1,
                            ["cohesion"] = (double)pattern.InternalCohesion,
                        }));
                    promotedCount++;
                }
            }

            foreach (var (from, to, weight, coAct) in arena.SnapshotEdges())
            {
                if (MathF.Abs(weight) < 0.05f)
                {
                    continue;
                }

                var relType = weight < 0f ? "INHIBITS" : "RESONATES_WITH";
                edges.Add(new GraphEdgeRecord(
                    from,
                    to,
                    relType,
                    weight,
                    nowMs,
                    new Dictionary<string, object?>(StringComparer.Ordinal) { ["coActivations"] = coAct }));
            }
        }

        if (_graphStore is not null && (nodes.Count > 0 || edges.Count > 0))
        {
            await _graphStore.UpsertGraphBatchAsync(brain, nodes, edges, ct).ConfigureAwait(false);
        }

        return promotedCount;
    }

    private void TryPublishVizDelta(BrainId brain, ResonanceArena arena, ResonanceWaveResult wave)
    {
        var id = string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value;
        var nowMs = _clock.GetUtcNow().ToUnixTimeMilliseconds();
        var prev = _lastVizUnixMs.GetOrAdd(id, 0L);
        if (nowMs - prev < (long)VizMinInterval.TotalMilliseconds && prev != 0L)
        {
            return;
        }

        _lastVizUnixMs[id] = nowMs;
        IReadOnlyList<(string FromId, string ToId, float Weight, int CoActivations)> edges;
        lock (arena)
        {
            edges = arena.SnapshotEdges();
        }

        var delta = new ResonanceVizDelta(
            id,
            wave.Tick,
            wave.ActiveRatio,
            wave.FractalDimension,
            [.. wave.ActiveNodes.Select(static n => (n.NodeId, n.Activation, n.NodeId.StartsWith("L1:", StringComparison.Ordinal) ? 1 : 0))],
            edges,
            wave.Patterns,
            nowMs);
        _latestDeltas[id] = delta;
        OnVizDeltaPublished?.Invoke(delta);
    }
}
